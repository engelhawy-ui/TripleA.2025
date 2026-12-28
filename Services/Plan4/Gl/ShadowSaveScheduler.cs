using System;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهمتا 48/49: جدولة الحفظ الظلي. منفّذ فعلي
    /// فوق <see cref="ShadowAutoSaveService.RunAsync"/>
    /// (حفظ Idempotent فإعادة التشغيل بلا ازدواج): مؤقّت
    /// دوري + فحص استحقاق بالمهلة، وحارس تداخل فلا تشغيلان
    /// معًا، وفشل مسجل يعيد المحاولة بعد المهلة لا في حلقة.
    ///
    /// معطّل افتراضيًا ولا يُربط ببدء التطبيق هنا: تفعيله
    /// على قاعدة المكتب قرار (معرّف الشركة الرقمي، نافذة
    /// القراءة، المهلة، والمصادر المحظورة بقرار غير موقّع
    /// تبقى محظورة داخل التشغيل نفسه). الحكم بالبصمة
    /// (<see cref="ShadowAutoSaveService.ScheduleDecision"/>)
    /// يحتاج قراءة المصادر، فالجدولة بالمهلة والتشغيل نفسه
    /// رخيص الأثر بلا ازدواج؛ البصمة تُحفظ من كل تشغيل
    /// لعرض «تغيّر/لم يتغيّر» لا لمنع تشغيل مستحق.
    /// </summary>
    public enum ShadowScheduleTickState
    {
        Disabled,
        NotDue,
        Ran,
        AlreadyRunning,
        Failed
    }

    public sealed record ShadowScheduleTickResult(
        ShadowScheduleTickState State,
        string Reason,
        ShadowAutoSaveResult? Run,
        DateTime? NextDueUtc);

    public sealed class ShadowSaveScheduler : IDisposable
    {
        private readonly Func<CancellationToken,
            Task<ShadowAutoSaveResult>> _run;
        private readonly TimeSpan _interval;
        private readonly Func<DateTime> _utcNow;
        private readonly Action<Exception>? _onError;
        private Timer? _timer;
        private int _running;
        private int _started;

        public ShadowSaveScheduler(
            bool enabled,
            TimeSpan interval,
            Func<CancellationToken, Task<ShadowAutoSaveResult>> run,
            Func<DateTime>? utcNow = null,
            Action<Exception>? onError = null)
        {
            if (interval <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(
                    nameof(interval), interval,
                    "مهلة جدولة الحفظ الظلي يجب أن تكون موجبة.");
            Enabled = enabled;
            _interval = interval;
            _run = run ?? throw new ArgumentNullException(
                nameof(run));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
            _onError = onError;
        }

        public bool Enabled { get; }
        public DateTime? LastAttemptUtc { get; private set; }
        public DateTime? LastSuccessUtc { get; private set; }
        public string? LastFingerprint { get; private set; }
        public string? LastError { get; private set; }
        public ShadowAutoSaveResult? LastRun { get; private set; }

        /// <summary>
        /// مجدول جاهز فوق الحفظ الظلي التلقائي؛ خيارات كل
        /// تشغيل من المصنع (نافذة متدحرجة بتاريخ التشغيل).
        /// </summary>
        public static ShadowSaveScheduler ForAutoSave(
            bool enabled,
            TimeSpan interval,
            Func<AppDbContext> dbFactory,
            Persistence.GlRepository repository,
            Func<DateTime, ShadowAutoSaveOptions> optionsFactory,
            Func<DateTime>? utcNow = null,
            Action<Exception>? onError = null)
        {
            if (optionsFactory is null)
                throw new ArgumentNullException(
                    nameof(optionsFactory));
            var now = utcNow ?? (() => DateTime.UtcNow);
            return new ShadowSaveScheduler(
                enabled, interval,
                ct => ShadowAutoSaveService.RunAsync(
                    dbFactory, repository,
                    optionsFactory(now()),
                    cancellationToken: ct),
                now, onError);
        }

        /// <summary>
        /// نبضة واحدة حتمية (للاختبار وللمؤقّت معًا). معطّل =
        /// لا تشغيل إطلاقًا؛ غير مستحق = لا تشغيل؛ متداخل =
        /// يُتخطى معلنًا؛ فشل = مسجل والاستحقاق التالي بعد
        /// مهلة من المحاولة.
        /// </summary>
        public async Task<ShadowScheduleTickResult> TickAsync(
            DateTime nowUtc,
            CancellationToken cancellationToken = default)
        {
            if (!Enabled)
                return new ShadowScheduleTickResult(
                    ShadowScheduleTickState.Disabled,
                    "جدولة الحفظ الظلي معطّلة بقرار؛ لا تشغيل.",
                    null, null);
            if (LastAttemptUtc is { } last
                && nowUtc - last < _interval)
                return new ShadowScheduleTickResult(
                    ShadowScheduleTickState.NotDue,
                    "مهلة الحفظ الظلي لم تنقضِ.",
                    null, last + _interval);
            if (Interlocked.Exchange(ref _running, 1) == 1)
                return new ShadowScheduleTickResult(
                    ShadowScheduleTickState.AlreadyRunning,
                    "حفظ ظلي يعمل الآن؛ النبضة المتداخلة تُتخطى.",
                    null, nowUtc + _interval);
            try
            {
                // إعادة فحص بعد أخذ الحارس: نبضتان متزامنتان
                // لا تمرّان معًا بفحص المهلة.
                if (LastAttemptUtc is { } attempt
                    && nowUtc - attempt < _interval)
                    return new ShadowScheduleTickResult(
                        ShadowScheduleTickState.NotDue,
                        "مهلة الحفظ الظلي لم تنقضِ.",
                        null, attempt + _interval);
                LastAttemptUtc = nowUtc;
                var run = await _run(cancellationToken);
                LastRun = run;
                LastFingerprint = run.Fingerprint;
                if (run.FatalErrors.Count > 0)
                {
                    LastError = string.Join(
                        "؛ ", run.FatalErrors);
                    return new ShadowScheduleTickResult(
                        ShadowScheduleTickState.Failed,
                        "تشغيل ظلي بأخطاء قاتلة: " + LastError,
                        run, nowUtc + _interval);
                }
                LastSuccessUtc = nowUtc;
                LastError = run.SaveErrors.Count > 0
                    ? $"{run.SaveErrors.Count} قيدًا لم يُحفظ " +
                      "ومعلن بمرجعه؛ إعادة التشغيل تكمله."
                    : null;
                return new ShadowScheduleTickResult(
                    ShadowScheduleTickState.Ran,
                    run.IsComplete
                        ? "حفظ ظلي مكتمل."
                        : "حفظ ظلي غير مكتمل (محظور/أخطاء " +
                          "معلنة)؛ لا ادعاء اكتمال.",
                    run, nowUtc + _interval);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                _onError?.Invoke(ex);
                return new ShadowScheduleTickResult(
                    ShadowScheduleTickState.Failed,
                    "فشل الحفظ الظلي المجدول: " + ex.Message,
                    null, nowUtc + _interval);
            }
            finally
            {
                Interlocked.Exchange(ref _running, 0);
            }
        }

        /// <summary>
        /// بدء المؤقّت: نبضة أولى بعد تأخير البدء ثم كل مهلة.
        /// معطّل = لا مؤقّت أصلًا. البدء مرتين بلا أثر ثانٍ.
        /// </summary>
        public void Start(TimeSpan? initialDelay = null)
        {
            if (!Enabled) return;
            if (Interlocked.Exchange(ref _started, 1) == 1)
                return;
            var delay = initialDelay ?? TimeSpan.FromMinutes(1);
            if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
            _timer = new Timer(
                _ => _ = TickAsync(_utcNow()),
                null, delay, _interval);
        }

        public void Stop()
        {
            _timer?.Dispose();
            _timer = null;
            Interlocked.Exchange(ref _started, 0);
        }

        public void Dispose() => Stop();
    }
}
