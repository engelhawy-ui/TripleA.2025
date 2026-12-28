// مزامنة الإغلاق بمهلة.
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
        /// <summary>مهلة مزامنة الإغلاق القصوى — الإغلاق لا يتعلق بالمزامنة أبداً.</summary>
        public static readonly TimeSpan ExitSyncTimeout = TimeSpan.FromSeconds(20);

        /// <summary>
        /// مزامنة عند إغلاق البرنامج بمهلة قصيرة وإلغاء آمن: لا تعمل إن لم
        /// يوجد اتصال محفوظ، أو وُجد تنزيل مرحّل بانتظار إعادة التشغيل
        /// (الإغلاق نفسه هو خطوة تطبيقه)، أو استعادة بانتظار مصالحة.
        /// عند انقضاء المهلة تُلغى المزامنة تعاونياً، وإن لم تستجب أجزاء
        /// لا تقبل الإلغاء (بصمة/دمج) يُترك العمل ويُكمل الإغلاق — أي رفع
        /// وصل درايف ولم يُحفظ أثره في الحالة تعيد المزامنة التالية
        /// تقييمه من محتوى درايف الفعلي بالحارس، فلا كتابة عمياء ممكنة.
        /// تعيد null إن تُخطيت المزامنة قصداً.
        /// </summary>
        public async Task<CloudSyncResult?> SyncOnExitAsync(
            TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("مزامنة الإغلاق");
            AppProfile.ThrowIfProduction("مزامنة الإغلاق");
            if (!IsConnected)
            {
                return null;
            }
            if (HasPendingDownload)
            {
                LogApply("exit sync skipped: staged download awaits restart");
                return null;
            }
            if (HasRestoreReconciliationPending)
            {
                LogApply("exit sync skipped: restore reconciliation pending");
                return null;
            }

            TimeSpan limit = timeout ?? ExitSyncTimeout;
            CloudSyncResult result = await RunSyncWithTimeoutAsync(
                token => SyncAsync(null, token), limit,
                gracePeriod: TimeSpan.FromSeconds(5), cancellationToken);
            LogApply($"exit sync finished: status={result.Status}, message={result.Message}");
            return result;
        }

        /// <summary>
        /// تشغيل مزامنة بمهلة صريحة: إلغاء تعاوني عند انقضائها، وفترة
        /// سماح قصيرة لاستجابة الإلغاء، ثم ترك العمل دون انتظار أبدي.
        /// قابلة للاختبار بعمليات وهمية دون درايف حقيقي.
        /// </summary>
        internal static async Task<CloudSyncResult> RunSyncWithTimeoutAsync(
            Func<CancellationToken, Task<CloudSyncResult>> operation,
            TimeSpan timeout, TimeSpan gracePeriod,
            CancellationToken externalToken = default)
        {
            using var timeoutSource =
                CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            timeoutSource.CancelAfter(timeout);

            Task<CloudSyncResult> operationTask;
            try
            {
                operationTask = operation(timeoutSource.Token);
            }
            catch (Exception ex)
            {
                LogError($"exit sync failed to start: {ex.Message}");
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.Error,
                    Message = "تعذّر بدء مزامنة الإغلاق — ستتم المزامنة عند بدء التشغيل التالي."
                };
            }

            Task completed = await Task.WhenAny(
                operationTask, Task.Delay(timeout + gracePeriod))
                .ConfigureAwait(false);

            if (completed == operationTask)
            {
                CloudSyncResult result;
                try
                {
                    result = await operationTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!externalToken.IsCancellationRequested)
                {
                    result = new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "تم إلغاء عملية المزامنة."
                    };
                }
                catch (Exception ex)
                {
                    LogError($"exit sync failed: {ex.Message}");
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "فشلت مزامنة الإغلاق — ستتم المزامنة عند بدء التشغيل التالي."
                    };
                }
                if (timeoutSource.IsCancellationRequested
                    && result.Status == CloudSyncStatus.Error
                    && !externalToken.IsCancellationRequested)
                {
                    // أُلغيت تعاونياً بسبب المهلة لا بسبب خطأ مزامنة حقيقي
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = $"انتهت مهلة مزامنة الإغلاق ({timeout.TotalSeconds:0} ثانية) " +
                                  "فأُلغيت بأمان دون تعليق الإغلاق. ستتم المزامنة عند بدء التشغيل التالي."
                    };
                }
                return result;
            }

            // العمل لم يستجب للإلغاء داخل فترة السماح: لا نعلّق الإغلاق.
            // نراقب استثناءه لاحقاً حتى لا يبقى غير ملاحظ، ونكمل الإغلاق؛
            // حالة المزامنة على القرص تبقى كما كانت قبل المحاولة أو كما
            // كتبها الحارس، والمزامنة التالية تعيد التقييم من المحتوى الفعلي.
            _ = operationTask.ContinueWith(
                t => LogError($"exit sync abandoned after timeout: {t.Exception?.GetBaseException().Message}"),
                TaskContinuationOptions.OnlyOnFaulted);
            LogError($"exit sync timed out after {timeout.TotalSeconds:0}s " +
                     $"(+{gracePeriod.TotalSeconds:0}s grace) and was abandoned to not hang shutdown.");
            return new CloudSyncResult
            {
                Status = CloudSyncStatus.Error,
                Message = $"انتهت مهلة مزامنة الإغلاق ({timeout.TotalSeconds:0} ثانية) " +
                          "فأُلغيت بأمان دون تعليق الإغلاق. ستتم المزامنة عند بدء التشغيل التالي."
            };
        }
    }
}
