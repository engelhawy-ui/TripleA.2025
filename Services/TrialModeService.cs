using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public static class TrialModeService
    {
        public const string MarkerFileName = "TRIAL_ROOT.marker";
        public const string ResetArgument = "--reset-trial";
        public const string TrialUsername = "trial";
        /// <summary>اسم إعداد كلمة سر التجريبي في بيئة التشغيل.</summary>
        public const string TrialPasswordEnvironmentVariable =
            "TRIPLEA_TRIAL_PASSWORD";
        private const string TrialPasswordSettingsFileName =
            "trial-password.settings";

        /// <summary>
        /// كلمة سر حساب التجريبي من الإعدادات لا من الكود:
        /// متغير البيئة TRIPLEA_TRIAL_PASSWORD أولًا، وإلا ملف
        /// إعدادات محلي داخل جذر التجربة وحده (مستبعد من Git
        /// بامتداد .settings)، ويُولَّد ويُحفظ عند أول حاجة
        /// إليه حتى تتطابق قيمة العرض في الحقيقي مع بذر
        /// التجريبي. لا قيمة افتراضية مكتوبة في الكود.
        /// </summary>
        public static string TrialPassword => ResolveTrialPassword();

        private static string ResolveTrialPassword()
        {
            string? configured = Environment.GetEnvironmentVariable(
                TrialPasswordEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(configured))
                return configured;
            string settingsPath = Path.Combine(CurrentTrialRoot,
                TrialPasswordSettingsFileName);
            if (File.Exists(settingsPath))
            {
                string saved = File.ReadAllText(settingsPath).Trim();
                if (saved.Length > 0) return saved;
            }
            string generated = Convert.ToBase64String(
                RandomNumberGenerator.GetBytes(12))
                .Replace("+", "A").Replace("/", "B").TrimEnd('=');
            Directory.CreateDirectory(CurrentTrialRoot);
            if (!File.Exists(MarkerPath))
                File.WriteAllText(MarkerPath,
                    "TRIPLE.A trial root. Safe to reset only this folder.\n");
            try
            {
                using var stream = new FileStream(settingsPath,
                    FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(stream);
                writer.Write(generated);
                return generated;
            }
            catch (IOException) when (File.Exists(settingsPath))
            {
                // عملية أخرى سبقتنا بالتوليد: قيمتها هي المعتمدة.
                string saved = File.ReadAllText(settingsPath).Trim();
                if (saved.Length > 0) return saved;
                throw;
            }
        }
        public const string Watermark = "نسخة تجريبية — بيانات وهمية";
        public const string RealSnapshotWatermark =
            "نسخة من بيانات المكتب — ممنوع مشاركة لقطات";
        public const string RealSnapshotMarkerFileName = "REAL_SNAPSHOT.marker";
        private const string TrialPasswordHashFileName = "trial-password.hash";

        /// <summary>
        /// جذر التجربة الجارية فعلًا: TrialData بجانب البرنامج
        /// للبرتابل، وTripleA_TrialData في LocalAppData لغيره.
        /// كل علامات/مسح/هاش التجربة الجارية تمرّ به؛ استعمال
        /// TrialLocalRoot مباشرة كان يجعل البرتابل يكتب في
        /// LocalAppData ويمسح جذر التجربة الأخرى عند إعادة
        /// الضبط ويقرأ علاماتها، بينما قاعدته في TrialData.
        /// استيراد اللقطة من الحقيقية وحده يستهدف TrialLocalRoot
        /// صراحة لأنه يجهّز التجربة غير البرتابل.
        /// </summary>
        public static string CurrentTrialRoot => AppProfile.IsPortableTrial
            ? AppProfile.LocalRoot
            : AppProfile.TrialLocalRoot;

        public static bool HasRealSnapshot =>
            File.Exists(Path.Combine(CurrentTrialRoot,
                RealSnapshotMarkerFileName));

        public static string CurrentWatermark => HasRealSnapshot
            ? RealSnapshotWatermark : Watermark;

        public static string BannerText => AppProfile.IsPortableTrial
            ? "🧪 نسخة تجربة معزولة — قاعدة جديدة منفصلة، لا مزامنة ولا تحديث"
            : HasRealSnapshot
            ? "🧪 " + RealSnapshotWatermark + "، لا مزامنة ولا تحديث"
            : "🧪 " + Watermark + "، لا مزامنة ولا تحديث";

        public static string MarkerPath => Path.Combine(
            CurrentTrialRoot, MarkerFileName);

        public static void EnsureTrialRoot()
        {
            if (!AppProfile.IsTrial) return;
            if (Directory.Exists(CurrentTrialRoot)
                && (File.GetAttributes(CurrentTrialRoot)
                    & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException(
                    "جذر التجريبي رابط؛ رُفض الفتح.");
            Directory.CreateDirectory(CurrentTrialRoot);
            if (!File.Exists(MarkerPath))
                File.WriteAllText(MarkerPath,
                    "TRIPLE.A trial root. Safe to reset only this folder.\n");
        }

        public static bool IsResetRequested(string[] args) =>
            AppProfile.IsTrial && args.Contains(ResetArgument);

        /// <summary>مسح آمن قبل فتح أي قاعدة: علامة + اسم جذر مضبوط + rename ثم حذف.</summary>
        public static string ResetTrialRoot(string? rootOverride = null)
        {
            string root = Path.GetFullPath(rootOverride ?? CurrentTrialRoot);
            string marker = Path.Combine(root, MarkerFileName);
            if (!Directory.Exists(root)
                && string.Equals(root, Path.GetFullPath(CurrentTrialRoot),
                    StringComparison.OrdinalIgnoreCase))
            {
                EnsureTrialRoot();
                return root;
            }
            ValidateResetRoot(root, CurrentTrialRoot,
                File.Exists(marker),
                Directory.Exists(root)
                    && (new DirectoryInfo(root).Attributes
                        & FileAttributes.ReparsePoint) != 0);
            string renamed = root + "_deleted_"
                + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            Directory.Move(root, renamed);
            try { Directory.Delete(renamed, recursive: true); }
            catch { /* يبقى المجلد المعاد تسميته نافذة رجوع صريحة */ }
            Directory.CreateDirectory(root);
            File.WriteAllText(marker,
                "TRIPLE.A trial root. Safe to reset only this folder.\n");
            return renamed;
        }

        internal static void ValidateResetRoot(
            string root, string expected, bool markerExists, bool isReparsePoint)
        {
            string rootName = Path.GetFileName(Path.GetFullPath(root));
            if (!string.Equals(Path.GetFullPath(root), Path.GetFullPath(expected),
                    StringComparison.OrdinalIgnoreCase)
                || !(string.Equals(rootName,
                        AppProfile.TrialLocalRootName, StringComparison.Ordinal)
                    || string.Equals(rootName,
                        AppProfile.PortableTrialDataFolderName,
                        StringComparison.Ordinal)))
                throw new InvalidOperationException(
                    "رفض مسح التجريبي: المسار ليس جذر التجربة المضبوط.");
            if (!markerExists)
                throw new InvalidOperationException(
                    "رفض مسح التجريبي: علامة TRIAL_ROOT.marker غير موجودة.");
            if (isReparsePoint)
                throw new InvalidOperationException(
                    "رفض مسح التجريبي: الجذر رابط/نقطة إعادة توجيه.");
        }

        /// <summary>
        /// لقطة باتجاه واحد من قاعدة المكتب إلى التجريبي فقط.
        /// لا إعدادات ولا أسرار ولا حالة مزامنة تنتقل.
        /// </summary>
        public static (string Target, string Password) ImportRealSnapshotToTrial(
            string realDbPath)
        {
            if (AppProfile.IsTrial)
                throw new InvalidOperationException(
                    "استيراد اللقطة يبدأ من النسخة الحقيقية فقط، باتجاه واحد إلى التجريبي.");
            string target = ImportSnapshotCore(realDbPath,
                AppProfile.TrialLocalRoot, out string password);
            return (target, password);
        }

        internal static string ImportSnapshotCore(string realDbPath, string trialRootPath)
            => ImportSnapshotCore(realDbPath, trialRootPath, out _);

        internal static string ImportSnapshotCore(
            string realDbPath, string trialRootPath, out string generatedPassword)
        {
            string source = Path.GetFullPath(realDbPath);
            string trialRoot = Path.GetFullPath(trialRootPath);
            string target = Path.Combine(trialRoot, AppProfile.DatabaseFileName);
            if (!File.Exists(source))
                throw new FileNotFoundException(
                    "قاعدة المكتب غير موجودة؛ لم يُستورد شيء.", source);
            if (source.StartsWith(trialRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "مصدر اللقطة داخل التجريبي؛ الاتجاه العكسي ممنوع.");
            if (Directory.Exists(trialRoot)
                && (File.GetAttributes(trialRoot)
                    & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException(
                    "جذر التجريبي رابط؛ رُفض الاستيراد.");
            Directory.CreateDirectory(trialRoot);
            File.WriteAllText(Path.Combine(trialRoot, MarkerFileName),
                "TRIPLE.A trial root. Safe to reset only this folder.\n");
            if (File.Exists(target))
            {
                string previous = Path.Combine(trialRoot,
                    "database-before-snapshot-"
                    + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".db");
                File.Move(target, previous);
            }
            string staged = target + ".snapshot-" + Guid.NewGuid().ToString("N");
            using (var src = new SqliteConnection(
                       SqliteConnectionStrings.ReadOnlyNoPooling(source)))
            using (var dst = new SqliteConnection(
                       SqliteConnectionStrings.ReadWriteNoPooling(staged)))
            {
                src.Open(); dst.Open(); src.BackupDatabase(dst);
            }
            SanitizeSnapshot(staged);
            foreach (string suffix in new[] { "-wal", "-shm" })
                if (File.Exists(target + suffix)) File.Delete(target + suffix);
            File.Move(staged, target);
            generatedPassword = Convert.ToBase64String(
                RandomNumberGenerator.GetBytes(9))
                .Replace("+", "A").Replace("/", "B").TrimEnd('=');
            File.WriteAllText(Path.Combine(trialRoot, TrialPasswordHashFileName),
                PasswordHasher.HashPassword(generatedPassword));
            string staleSettings = Path.Combine(trialRoot,
                TrialPasswordSettingsFileName);
            if (File.Exists(staleSettings)) File.Delete(staleSettings);
            File.WriteAllText(Path.Combine(trialRoot, RealSnapshotMarkerFileName),
                "Real office snapshot. Do not share screenshots.\n");
            File.WriteAllText(Path.Combine(trialRoot, "snapshot-info.txt"),
                $"لقطة من قاعدة المكتب بتاريخ {DateTime.Now:yyyy-MM-dd HH:mm}. ليست حية ولا تعود للمكتب. {RealSnapshotWatermark}. كلمة سر التجريبي تغيرت عند الاستيراد؛ صفّر التجريبي بعد الانتهاء.\n");
            return target;
        }

        private static void SanitizeSnapshot(string staged)
        {
            using var c = new SqliteConnection(
                SqliteConnectionStrings.ReadWriteNoPooling(staged));
            c.Open();
            void Exec(string sql)
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = sql;
                try { cmd.ExecuteNonQuery(); }
                catch (SqliteException ex)
                    when (ex.Message.Contains("no such table")) { }
            }
            // لا حسابات/أسرار/هوية مزامنة من المكتب داخل التجريبي
            Exec("DELETE FROM Users");
            Exec("DELETE FROM _SyncMeta");
            Exec("DELETE FROM _MergeConflicts");
            // مسارات المرفقات تشير لملفات المكتب: تُصفَّر حتى لا
            // يفتح التجريبي أو يحذف ملفًا حقيقيًا
            using var tables = c.CreateCommand();
            tables.CommandText =
                "SELECT name FROM sqlite_master WHERE type='table'";
            var names = new List<string>();
            using (var r = tables.ExecuteReader())
                while (r.Read()) names.Add(r.GetString(0));
            foreach (string table in names)
            {
                using var cols = c.CreateCommand();
                cols.CommandText = $"PRAGMA table_info([{table}])";
                var pathCols = new List<string>();
                using (var r = cols.ExecuteReader())
                    while (r.Read())
                    {
                        string col = r.GetString(1);
                        if (col.EndsWith("Path", StringComparison.OrdinalIgnoreCase)
                            || col.EndsWith("ThumbnailPath", StringComparison.OrdinalIgnoreCase))
                            pathCols.Add(col);
                    }
                foreach (string col in pathCols)
                    Exec($"UPDATE [{table}] SET [{col}]=NULL");
            }
        }

        public static void SeedTrialAccountAndSample(AppDbContext context)
        {
            if (!AppProfile.IsTrial) return;
            if (!context.Users.Any())
            {
                string hashPath = Path.Combine(CurrentTrialRoot,
                    TrialPasswordHashFileName);
                string hash = File.Exists(hashPath)
                    ? File.ReadAllText(hashPath).Trim()
                    : PasswordHasher.HashPassword(TrialPassword);
                FirstRunAdminService.ApplyFirstRunAdmin(context,
                    TrialUsername, hash);
            }
            if (context.Clients.Any()) return;
            using var scope = PermissionService.BeginSystemSaveScope(
                "بيانات تجريبية وهمية");
            context.Clients.Add(new Client
            {
                ClientCode = "TRIAL-1",
                OwnerName = "عميل تجريبي وهمي",
                PieceNumber = "999",
                DistrictNumber = "تجريبي",
                NeighborhoodNumber = "تجريبي",
                LandArea = 276
            });
            context.SuppliersOrContractors.Add(new SupplierOrContractor
            {
                Name = "مورد تجريبي وهمي",
                Type = "مورد",
                Notes = Watermark
            });
            context.SaveChanges();
        }

        public static void LaunchTrial(bool reset = false)
        {
            string exe = Environment.ProcessPath
                ?? throw new InvalidOperationException("مسار البرنامج غير معروف.");
            string args = AppProfile.TrialArgument
                + (reset ? $" {ResetArgument} --wait-pid={Environment.ProcessId}" : "");
            Process.Start(new ProcessStartInfo(exe, args)
                { UseShellExecute = true });
        }

        public static void WaitForPidIfRequested(string[] args)
        {
            string? arg = args.FirstOrDefault(a => a.StartsWith("--wait-pid="));
            if (arg == null || !int.TryParse(arg["--wait-pid=".Length..], out int pid))
                return;
            try { Process.GetProcessById(pid).WaitForExit(30000); }
            catch { /* العملية انتهت أصلًا */ }
        }
    }
}
