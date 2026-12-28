// أنماط التدوير التلقائي وجدولة النسخ اليومية/الإغلاق.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Globalization;
using System.IO;

namespace SimpleAccountingAppNew.Services
{
    public static partial class BackupFileStore
    {
        /// <summary>
        /// هل الملف نسخة تلقائية من البرنامج نفسه بصيغته الحرفية
        /// الكاملة (بادئة + طابع زمني + امتداد)؟ المطابقة صارمة
        /// بالاسم كله وحالة حروفه: اليدوية Backup_/FullBackup_
        /// ونسخ الأمان PreRestore* وأي ملف آخر للمستخدم في
        /// المجلد ليست تلقائية ولا تُحذف بالتدوير أبدًا.
        /// </summary>
        public static bool IsAutomaticBackupFileName(string fileName)
        {
            string name = Path.GetFileName(fileName);
            return IsStrictRotationFileName(name, AutoPrefix, ".db")
                   || IsStrictRotationFileName(name, ExitPrefix, ".db")
                   || IsStrictRotationFileName(name, DailyPrefix, ".db")
                   || IsStrictRotationFileName(name, FullAutoPrefix, ".zip")
                   || IsStrictRotationFileName(name, "backup_", ".db");
        }

        /// <summary>
        /// اسم تدوير صارم: بادئة حرفية الحالة + طابع زمني بتاريخ
        /// ووقت صالحين فعلًا (لا 99999999_999999 ولا 20260230)
        /// + امتداد حرفي و.enc اختيارية. اليومية وحدها بتاريخ
        /// بلا وقت، ونسخ أمان AI بميلي ثانية اختيارية. أي اسم
        /// آخر — ولو بدأ بالبادئة — ملف مستخدم لا يُحذف.
        /// </summary>
        internal static bool IsStrictRotationFileName(
            string fileName, string prefix, string extension)
        {
            string name = Path.GetFileName(fileName);
            if (name.EndsWith(BackupFileEncryption.EncryptedExtension,
                    StringComparison.Ordinal))
                name = name[..^BackupFileEncryption.EncryptedExtension.Length];
            if (!name.StartsWith(prefix, StringComparison.Ordinal)
                || !name.EndsWith(extension, StringComparison.Ordinal))
                return false;
            string stamp = name.Substring(
                prefix.Length, name.Length - prefix.Length - extension.Length);
            string[] formats = prefix == DailyPrefix
                ? new[] { "yyyyMMdd" }
                : new[] { "yyyyMMdd_HHmmss", "yyyyMMdd_HHmmss_fff" };
            return DateTime.TryParseExact(stamp, formats,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        }

        /// <summary>
        /// «الاحتفاظ بآخر 10 نسخ تلقائية فقط» على مجموع النسخ
        /// التلقائية كلها في المجلد (تلقائية/يومية/إغلاق/شاملة
        /// مجدولة، صريحة ومشفرة) لا على نمط واحد: كان التدوير
        /// يمس AutoBackup_ وحدها فتبقى اليومية والإغلاق فوقها
        /// ويتجاوز المجموع 10 رغم تفعيل الخيار. الأحدث زمنًا
        /// يبقى، واليدوية ونسخ الأمان وملفات المستخدم لا تُمس.
        /// يعيد عدد المحذوف فعلًا.
        /// </summary>
        public static int CleanupAutomaticBackups(
            string backupDirectory, int keep = 10)
        {
            if (!Directory.Exists(backupDirectory) || keep < 0)
                return 0;
            return DeleteBeyondKeep(
                Directory.GetFiles(backupDirectory)
                    .Where(f => IsAutomaticBackupFileName(f)),
                keep);
        }

        /// <summary>
        /// هل الملف نسخة إغلاق؟ الصيغة الجديدة ExitBackup_* أو
        /// القديمة backup_yyyyMMdd_HHmmss.db(.enc) بحروف صغيرة
        /// وتاريخ/وقت كاملين فقط — حتى لا يمس التدوير نسخة يدوية
        /// Backup_*.db (نظام ملفات ويندوز لا يفرّق حالة الحروف
        /// في أنماط البحث، فالمطابقة هنا بالاسم الكامل صراحة).
        /// </summary>
        public static bool IsExitBackupFileName(string fileName)
        {
            string name = Path.GetFileName(fileName);
            return IsStrictRotationFileName(name, ExitPrefix, ".db")
                   || IsStrictRotationFileName(name, "backup_", ".db");
        }

        /// <summary>
        /// تدوير نسخ الإغلاق وحدها (جديدة وقديمة الصيغة): يُحتفظ
        /// بأحدث <paramref name="keep"/> منها، ولا تُمس اليدوية
        /// ولا اليومية ولا نسخ الأمان أبدًا. كانت نسخة الإغلاق
        /// تُكتب باسم backup_* مباشرة بلا أي تدوير فتتراكم بلا حد.
        /// </summary>
        public static int CleanupExitBackups(string backupDirectory, int keep)
        {
            if (!Directory.Exists(backupDirectory) || keep < 0)
                return 0;
            return DeleteBeyondKeep(
                Directory.GetFiles(backupDirectory)
                    .Where(f => IsExitBackupFileName(f)),
                keep);
        }

        /// <summary>
        /// اختيار التدوير الواحد (DEDUP-05): من المرشحين الذين
        /// حدّدهم المستدعي بنمطه الصارم، يُحتفظ بأحدث
        /// <paramref name="keep"/> ويُحذف الباقي. الأحدث بوقت
        /// التعديل أولًا، وعند تساوي الوقت الاسم الأكبر تنازليًا
        /// (أسماء النسخ تحمل طابعها الزمني) — لا ترتيب نظام
        /// ملفات غير حتمي يقرر أي نسخة تُحذف. القائمة تُبنى
        /// كاملة قبل أي حذف، والملف المقفل يُترك للدورة التالية
        /// ولا يُحسب في العدد المعاد (المحذوف فعلًا).
        /// </summary>
        private static int DeleteBeyondKeep(
            IEnumerable<string> candidatePaths, int keep)
        {
            var files = candidatePaths
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.LastWriteTime)
                .ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Skip(keep)
                .ToList();
            int deleted = 0;
            foreach (FileInfo file in files)
            {
                try
                {
                    file.Delete();
                    deleted++;
                }
                catch
                {
                    // ملف مقفل يُترك للدورة التالية
                }
            }
            return deleted;
        }

        // ================================================================
        // بوابة فترة النسخ التلقائي (BackupIntervalIndex)
        //
        // الفهارس كما في قائمة نافذة النسخ الاحتياطي حرفيًا
        // (Views/BackupRestoreWindow.xaml):
        //   0 = كل يوم، 1 = كل أسبوع، 2 = كل شهر،
        //   3 = عند الخروج من البرنامج.
        // كانت الفترة ميتة: النسخة اليومية تعمل عند كل بدء تشغيل
        // ونسخة الإغلاق عند كل إغلاق مهما اختار المستخدم، فلا
        // أسبوعي/شهري/عند-الخروج يغيّر شيئًا فعليًا.
        // ================================================================

        /// <summary>
        /// نسخة الإغلاق لاختيار «عند الخروج» (3) وحده؛ أي فترة
        /// أخرى تعتمد على نسخها المجدولة لا على نسخة كل إغلاق.
        /// </summary>
        public static bool ShouldRunExitBackup(int backupIntervalIndex) =>
            Math.Clamp(backupIntervalIndex, 0, 3) == 3;

        /// <summary>
        /// هل تُنشأ النسخة المجدولة (DailyBackup_yyyyMMdd.db) الآن؟
        /// «عند الخروج» (3) لا نسخة مجدولة له أبدًا، واليومي (0)
        /// دائمًا (ومنع التكرار في اليوم نفسه داخل
        /// EnsureDailyBackupAsync)، والأسبوعي/الشهري (1/2) فقط إن
        /// غابت نسخة مجدولة صالحة أو بلغ عمر أحدثها 7/30 يومًا
        /// فأكثر — العمر من تاريخ الاسم نفسه لا من وقت تعديل
        /// الملف، فنسخ المجلد أو نقله لا يصفّر الفترة.
        /// </summary>
        public static bool ShouldRunDailyBackup(
            int backupIntervalIndex, string backupDirectory, DateTime now)
        {
            int interval = Math.Clamp(backupIntervalIndex, 0, 3);
            if (interval == 3)
                return false;
            if (interval == 0)
                return true;
            int periodDays = interval == 1 ? 7 : 30;
            DateTime? newest = NewestUsableDailyBackupDate(backupDirectory);
            return newest == null
                || (now.Date - newest.Value.Date).TotalDays >= periodDays;
        }

        /// <summary>
        /// تاريخ أحدث نسخة مجدولة صالحة فعلًا في المجلد
        /// (DailyBackup_yyyyMMdd.db أو مشفرتها .db.enc)، أو null
        /// إن غابت. التالفة ليست نسخة: لا تحجب فترة كاملة بلا
        /// نسخة صالحة، فيُبحث عن الأحدث الصالحة قبلها.
        /// </summary>
        private static DateTime? NewestUsableDailyBackupDate(string backupDirectory)
        {
            if (string.IsNullOrWhiteSpace(backupDirectory)
                || !Directory.Exists(backupDirectory))
                return null;
            var candidates = Directory.GetFiles(backupDirectory, DailyPrefix + "*")
                .Select(path => (Path: path, Date: TryParseDailyBackupDate(path)))
                .Where(c => c.Date != null)
                .OrderByDescending(c => c.Date!.Value)
                .ThenByDescending(c => c.Path, StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in candidates)
            {
                bool usable = BackupFileEncryption.IsEncryptedFile(candidate.Path)
                    || ValidateSqliteFile(candidate.Path, out _);
                if (usable)
                    return candidate.Date;
            }
            return null;
        }

        private static DateTime? TryParseDailyBackupDate(string path)
        {
            string name = Path.GetFileName(path);
            if (name.EndsWith(".db" + BackupFileEncryption.EncryptedExtension,
                    StringComparison.OrdinalIgnoreCase))
                name = name[..^BackupFileEncryption.EncryptedExtension.Length];
            if (name.Length != DailyPrefix.Length + 8 + ".db".Length
                || !name.StartsWith(DailyPrefix, StringComparison.Ordinal)
                || !name.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                return null;
            string stamp = name.Substring(DailyPrefix.Length, 8);
            return DateTime.TryParseExact(stamp, "yyyyMMdd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None,
                    out DateTime date)
                ? date
                : null;
        }

        private static void DeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // تنظيف مؤقت لا يجب أن يفشل العملية الأصلية
            }
        }
    }
}
