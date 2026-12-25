using System;
using System.IO;
using System.Text;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// سجل تشخيصي واحد للبرنامج كله (بند 20): ملف نشط واحد
    /// <c>app.log</c> في مجلد بيانات المستخدم، يُدوَّر عند تجاوز
    /// الحجم الأقصى إلى <c>app.1.log</c> ... <c>app.5.log</c>
    /// ويُحذف الأقدم، فلا تتراكم ملفات لكل تشغيل/يوم/مكوّن.
    ///
    /// هذا سجل تشخيص فقط: سجلات التدقيق الوظيفية (تصدير/طباعة،
    /// كتابة AI) ليست هنا عمدًا — لها سلسلة بصمات وصلاحية عرض
    /// مستقلة، وخلطها بسجل قابل للتدوير/الحذف يكسر قيمتها.
    /// الكتابة لا ترمي أبدًا: فشل التسجيل لا يعطّل العمل.
    /// </summary>
    public sealed class RotatingLogService
    {
        public const long DefaultMaxBytes = 5L * 1024 * 1024;
        public const int DefaultKeepArchives = 5;

        private readonly object _gate = new();
        private readonly long _maxBytes;
        private readonly int _keepArchives;

        public string FilePath { get; }

        public RotatingLogService(
            string filePath,
            long maxBytes = DefaultMaxBytes,
            int keepArchives = DefaultKeepArchives)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("مسار ملف السجل مفقود.", nameof(filePath));
            FilePath = filePath;
            _maxBytes = Math.Max(1024, maxBytes);
            _keepArchives = Math.Max(0, keepArchives);
        }

        /// <summary>
        /// المسار الافتراضي الوحيد لسجل البرنامج التشخيصي. متغير
        /// البيئة TRIPLEA_LOG_PATH يعزله (الاختبارات توجّهه لمجلد
        /// مؤقت حتى لا تكتب في سجل البرنامج الحقيقي).
        /// </summary>
        public static string DefaultFilePath
        {
            get
            {
                string? overridePath = AppProfile.IsTrial ? null
                    : Environment.GetEnvironmentVariable("TRIPLEA_LOG_PATH");
                if (!string.IsNullOrWhiteSpace(overridePath))
                    return overridePath;
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppProfile.LocalRootName, "Logs", "app.log");
            }
        }

        private static readonly Lazy<RotatingLogService> DefaultInstance =
            new(() => new RotatingLogService(DefaultFilePath));

        public static RotatingLogService Default => DefaultInstance.Value;

        /// <summary>تهيئة مبكرة: إنشاء المجلد وتدوير ملف متضخم من تشغيل سابق.</summary>
        public static void InitializeDefault()
        {
            try { Default.EnsureReady(); }
            catch { /* التسجيل لا يعطّل بدء التشغيل */ }
        }

        public void EnsureReady()
        {
            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
                RotateIfNeededLocked(0);
            }
        }

        public void Write(string level, string source, string message, Exception? exception = null)
        {
            try
            {
                var text = Format(level, source, message, exception, DateTime.Now);
                lock (_gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
                    RotateIfNeededLocked(Encoding.UTF8.GetByteCount(text));
                    File.AppendAllText(FilePath, text, Encoding.UTF8);
                }
            }
            catch
            {
                // فشل السجل يُبتلع دائمًا — لا يعطّل العمل ولا يخفي خطأه الأصلي.
            }
        }

        public void Info(string source, string message) => Write("INFO", source, message);
        public void Warning(string source, string message) => Write("WARNING", source, message);
        public void Error(string source, string message, Exception? exception = null) =>
            Write("ERROR", source, message, exception);

        // واجهات ثابتة مختصرة للمستدعين القائمين.
        public static void WriteInfo(string source, string message) => Default.Info(source, message);
        public static void WriteWarning(string source, string message) => Default.Warning(source, message);
        public static void WriteError(string source, string message, Exception? exception = null) =>
            Default.Error(source, message, exception);

        /// <summary>صيغة سطر/كتلة السجل — نقية للاختبار.</summary>
        public static string Format(
            string level, string source, string message, Exception? exception, DateTime at)
        {
            var builder = new StringBuilder();
            builder.Append('[')
                .Append(at.ToString("yyyy-MM-dd HH:mm:ss"))
                .Append("] [").Append(string.IsNullOrWhiteSpace(level) ? "INFO" : level.Trim())
                .Append("] [").Append(string.IsNullOrWhiteSpace(source) ? "App" : source.Trim())
                .Append("] ").Append(message ?? string.Empty).AppendLine();
            if (exception != null)
            {
                builder.Append("Exception: ").Append(exception.GetType().FullName).AppendLine();
                builder.Append("Message: ").Append(exception.Message).AppendLine();
                if (!string.IsNullOrWhiteSpace(exception.StackTrace))
                    builder.Append("StackTrace: ").Append(exception.StackTrace).AppendLine();
                if (exception.InnerException != null)
                    builder.Append("Inner Exception: ")
                        .Append(exception.InnerException.GetType().FullName)
                        .Append(": ").Append(exception.InnerException.Message).AppendLine();
            }
            return builder.ToString();
        }

        /// <summary>اسم أرشيف التدوير رقم n بجوار الملف النشط.</summary>
        public string ArchivePath(int index)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(FilePath))!;
            string name = Path.GetFileNameWithoutExtension(FilePath);
            string extension = Path.GetExtension(FilePath);
            return Path.Combine(directory, $"{name}.{index}{extension}");
        }

        private void RotateIfNeededLocked(long incomingBytes)
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists || info.Length == 0)
                return;
            if (info.Length + incomingBytes <= _maxBytes)
                return;

            if (_keepArchives == 0)
            {
                File.Delete(FilePath);
                return;
            }

            string oldest = ArchivePath(_keepArchives);
            if (File.Exists(oldest))
                File.Delete(oldest);
            for (int i = _keepArchives - 1; i >= 1; i--)
            {
                string source = ArchivePath(i);
                if (File.Exists(source))
                    File.Move(source, ArchivePath(i + 1), overwrite: true);
            }
            File.Move(FilePath, ArchivePath(1), overwrite: true);
        }
    }
}
