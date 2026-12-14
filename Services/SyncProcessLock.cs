using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// مقبض قفل مزامنة محتجز حاليًا. تحريره بـ <see cref="Dispose"/> (يفضَّل using).
    /// ملف القفل نفسه لا يُحذف أبدًا — لا أثناء الاحتجاز ولا بعده — لأن الحذف يفتح سباقًا
    /// كلاسيكيًا: عملية تحذف ملفًا فتحته عملية أخرى للتو فينشأ ملفان وقفلان متوازيان.
    /// القفل هو احتجاز نظام التشغيل للملف المفتوح، لا وجود الملف على القرص.
    /// </summary>
    public sealed class SyncProcessLockHandle : IDisposable
    {
        private FileStream? _stream;

        internal SyncProcessLockHandle(string lockFilePath, FileStream stream)
        {
            LockFilePath = lockFilePath;
            _stream = stream;
        }

        /// <summary>مسار ملف القفل المحتجَز.</summary>
        public string LockFilePath { get; }

        /// <summary>يحرر القفل. آمن عند التكرار (idempotent) ولا يحذف ملف القفل.</summary>
        public void Dispose()
        {
            FileStream? stream = Interlocked.Exchange(ref _stream, null);
            stream?.Dispose();
        }
    }

    /// <summary>
    /// قفل عبر العمليات (cross-process) لعمليات المزامنة، بملف قفل يُفتح بـ
    /// <see cref="FileShare.None"/> فيحتكره نظام التشغيل لعملية واحدة فقط.
    /// </summary>
    /// <remarks>
    /// <para>الغرض: منع عمليتين (نسختا برنامج، أو مزامنة يدوية وأخرى مجدولة) من الرفع/التنزيل
    /// في اللحظة نفسها — أحد مسارات حادثة 2026-12-13 المحتملة. على المستدعي احتجاز القفل
    /// طوال دورة المزامنة كاملة (فحص الحارس ثم الرفع/التنزيل ثم تحديث الحالة)، لا لحظة الرفع فقط،
    /// وإلا بقي سباق «فحصتُ ثم تغيّر كل شيء قبل أن أرفع» (TOCTOU) مفتوحًا بين العمليات المحلية.</para>
    /// <para>انهيار العملية المحتجزة: نظام التشغيل يغلق مقابضها فيتحرر القفل تلقائيًا على
    /// ويندوز ولينكس معًا، بلا ملفات قفل يتيمة تحتاج تنظيفًا يدويًا وبلا مهلات انتهاء مصطنعة.</para>
    /// <para>يُكتب داخل ملف القفل رقم العملية ووقت الاحتجاز للتشخيص فقط؛ لا يُقرأ لاتخاذ قرار،
    /// وفشل الكتابة لا يفشل الاحتجاز.</para>
    /// </remarks>
    public static class SyncProcessLock
    {
        private static readonly TimeSpan RetryInterval = TimeSpan.FromMilliseconds(50);

        /// <summary>
        /// يحاول احتجاز قفل المزامنة فورًا دون انتظار.
        /// يعيد المقبض عند النجاح، أو null إن كانت عملية أخرى تحتجز القفل.
        /// </summary>
        public static SyncProcessLockHandle? TryAcquire(string lockFilePath) =>
            TryAcquire(lockFilePath, TimeSpan.Zero);

        /// <summary>
        /// يحاول احتجاز قفل المزامنة منتظرًا حتى <paramref name="timeout"/>
        /// (<see cref="Timeout.InfiniteTimeSpan"/> للانتظار بلا حد).
        /// يعيد المقبض عند النجاح، أو null إن انقضت المهلة والقفل ما زال مشغولًا.
        /// يُنشأ مجلد ملف القفل إن لم يكن موجودًا.
        /// </summary>
        /// <exception cref="ArgumentException">المسار فارغ.</exception>
        /// <exception cref="ArgumentOutOfRangeException">مهلة سالبة غير InfiniteTimeSpan.</exception>
        /// <exception cref="UnauthorizedAccessException">لا صلاحية على المسار — خطأ إعداد لا انشغال، فيُرمى ولا يُبتلع.</exception>
        public static SyncProcessLockHandle? TryAcquire(string lockFilePath, TimeSpan timeout)
        {
            if (string.IsNullOrWhiteSpace(lockFilePath))
                throw new ArgumentException("مسار ملف القفل فارغ.", nameof(lockFilePath));
            if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
                throw new ArgumentOutOfRangeException(nameof(timeout), timeout,
                    "المهلة لا تكون سالبة إلا Timeout.InfiniteTimeSpan للانتظار بلا حد.");

            string fullPath = Path.GetFullPath(lockFilePath);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            bool infinite = timeout == Timeout.InfiniteTimeSpan;
            var stopwatch = Stopwatch.StartNew();

            while (true)
            {
                try
                {
                    // FileShare.None: أي فتح ثانٍ (من عملية أخرى أو من نفس العملية) يفشل
                    // بـ IOException ما دام هذا المقبض مفتوحًا، على ويندوز ولينكس.
                    var stream = new FileStream(
                        fullPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    WriteDiagnostics(stream);
                    return new SyncProcessLockHandle(fullPath, stream);
                }
                catch (IOException)
                {
                    // انشغال القفل (sharing violation) هو الحالة المتوقعة هنا.
                    // أخطاء إعداد حقيقية (صلاحيات/مسار) تخرج بأنواع أخرى ولا تُبتلع.
                    if (!infinite && stopwatch.Elapsed >= timeout)
                        return null;

                    TimeSpan remaining = infinite
                        ? RetryInterval
                        : timeout - stopwatch.Elapsed;
                    if (remaining <= TimeSpan.Zero)
                        return null;
                    Thread.Sleep(remaining < RetryInterval ? remaining : RetryInterval);
                }
            }
        }

        private static void WriteDiagnostics(FileStream stream)
        {
            try
            {
                string text = string.Format(
                    CultureInfo.InvariantCulture,
                    "pid={0}; acquiredUtc={1:O}; machine={2}\n",
                    Environment.ProcessId, DateTime.UtcNow, Environment.MachineName);
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                stream.Seek(0, SeekOrigin.Begin);
                stream.Write(bytes, 0, bytes.Length);
                stream.SetLength(bytes.Length);
                stream.Flush();
            }
            catch
            {
                // التشخيص اختياري؛ فشله لا يلغي قفلًا محتجزًا بنجاح.
            }
        }
    }
}
