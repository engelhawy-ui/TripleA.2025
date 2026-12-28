using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>نتيجة تهيئة قاعدة شركة قبل التبديل إليها.</summary>
    public sealed record CompanyDatabaseInitializationResult(
        string DatabasePath,
        bool CreatedNew,
        string DatabaseId,
        bool AdminCreated,
        bool HasUsers);

    /// <summary>
    /// تهيئة قاعدة شركة جديدة قبل التبديل إليها، حتى لا يواجه
    /// بدء التشغيل بعد التبديل حارس «القاعدة المفقودة» ولا
    /// شاشة أول تشغيل التي تعرض تنزيل قاعدة سحابية قد تخص
    /// شركة أخرى:
    /// - مجلدات الشركة كلها تُنشأ (بيانات/نسخ/عملاء/عقود/
    ///   شعار/مرفقات/مزامنة) داخل عزلها المسجل.
    /// - قاعدة غير موجودة: تُنشأ بترحيلات البرنامج نفسها،
    ///   تُدقَّق الحسابات الافتراضية المزروعة وتُبطل، تُزرع
    ///   بيانات أول تشغيل العامة وقوالب العناصر، ويُنشأ مدير
    ///   أول باسم وكلمة سر يختارهما المستخدم لهذه الشركة
    ///   وحدها — لا نسخ مستخدمين أو كلمات سر من شركة أخرى.
    /// - قاعدة موجودة: تُفحص (ترويسة SQLite + سلامة + جداول
    ///   البرنامج) وتُرحَّل إن لزم بعد نسخة أمان في مجلد نسخ
    ///   شركتها، ولا يُنشأ مدير فوق مستخدمين قائمين، وإن
    ///   خلت من المستخدمين وجب مدير أول قبل التبديل.
    /// - هوية سلالة جديدة (_SyncMeta.DatabaseId) تُختم إن
    ///   غابت، وقاعدة بهوية مربوطة بشركة أخرى تُرفض.
    /// الفشل في أي خطوة يترك ما أُنشئ مكانه لإعادة محاولة
    /// آمنة بنفس الاسم والمجلد، ولا يبدّل الشركة الحالية.
    /// </summary>
    public sealed class CompanyDatabaseInitializer
    {
        public CompanyDatabaseInitializationResult EnsureInitialized(
            CompanyProfile company,
            string? adminUsername = null,
            string? adminPasswordHash = null)
        {
            if (company == null)
                throw new ArgumentNullException(nameof(company));
            // العزل قبل أي قراءة/كتابة: تهيئة شركة تفتح
            // قاعدتها مباشرة بمسارها المسجل، فلا تمر بحارس
            // DataMigration.GetDatabasePath الذي يمنع
            // التجريبي من قاعدة المكتب الحقيقية — الحارس
            // هنا صريح على القاعدة وكل مجلداتها، وفحص
            // تداخل مجلداتها قبل إنشاء أي منها
            CompanyProfileRegistry.ValidateProfileFolders(company);
            GuardTrialIsolation(company);
            string databasePath = company.DatabasePath;
            bool exists = File.Exists(databasePath);
            bool wantsAdmin = !string.IsNullOrWhiteSpace(adminUsername)
                || !string.IsNullOrWhiteSpace(adminPasswordHash);

            if (!exists)
            {
                // تحقق المدير قبل إنشاء أي ملف: قاعدة نصف
                // مهيأة بلا مدير لا تُترك لشاشة أول تشغيل
                ValidateAdminInput(adminUsername, adminPasswordHash);
            }
            else
            {
                ValidateExistingDatabaseFile(databasePath);
                string? existingId = TryReadDatabaseIdentity(databasePath);
                if (!string.IsNullOrWhiteSpace(company.BoundDatabaseId)
                    && !string.Equals(existingId,
                        company.BoundDatabaseId, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "ملف قاعدة الشركة «" + company.Name
                        + "» الموجود لا يحمل هويتها المربوطة:\n"
                        + databasePath
                        + "\nرفض تهيئته أو التبديل إليه حتى لا تُعتمد "
                        + "قاعدة غريبة باسمها.");
            }

            foreach (string folder in CompanyDataPaths.FoldersToCreate(company))
                Directory.CreateDirectory(folder);

            bool adminCreated = false;
            bool hasUsers;
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(SqliteConnectionStrings.ForPath(
                    databasePath, pooling: false))
                .Options;
            using (var context = new AppDbContext(options))
            {
                if (exists
                    && context.Database.GetPendingMigrations().Any())
                    BackupBeforeMigration(company, databasePath);

                DatabaseMigrationService.Migrate(context);
                DatabaseSeeder.SeedDefaultUsers(context);
                if (!exists)
                {
                    DefaultDataSeeder.EnsureFirstRunDefaults(
                        context, isNewDatabase: true);
                    TemplatePlaceholderCatalog.EnsureSeeded(context);
                }

                hasUsers = context.Users.Any();
                if (hasUsers && wantsAdmin)
                    throw new InvalidOperationException(
                        "قاعدة الشركة «" + company.Name
                        + "» تحمل مستخدمين قائمين أصلًا؛ لن يُنشأ "
                        + "مدير أول فوقهم ولا تُستبدل كلمات سرهم. "
                        + "ادخل بحساب قائم فيها بعد التبديل.");
                if (!hasUsers)
                {
                    ValidateAdminInput(adminUsername, adminPasswordHash);
                    FirstRunAdminResult applied =
                        FirstRunAdminService.ApplyFirstRunAdmin(
                            context, adminUsername, adminPasswordHash);
                    if (applied != FirstRunAdminResult.Created)
                        throw new InvalidOperationException(
                            "تعذر إنشاء مدير الشركة «" + company.Name
                            + "» الأول (" + applied + ")؛ لم تُبدَّل "
                            + "الشركة الحالية، وأعد المحاولة باسم أو "
                            + "كلمة سر صالحين.");
                    adminCreated = true;
                    hasUsers = true;
                }
            }

            string databaseId = EnsureDatabaseIdentity(databasePath);
            if (!string.IsNullOrWhiteSpace(company.BoundDatabaseId)
                && !string.Equals(databaseId, company.BoundDatabaseId,
                    StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "هوية قاعدة الشركة «" + company.Name
                    + "» بعد التهيئة لا تطابق هويتها المربوطة؛ "
                    + "رفض التبديل إليها.");

            return new CompanyDatabaseInitializationResult(
                databasePath, CreatedNew: !exists, databaseId,
                adminCreated, hasUsers);
        }

        /// <summary>
        /// نسخ شعار مختار إلى مجلد شعار الشركة وحدها
        /// (Logo/logo.&lt;ext&gt;) بدل مجلد الشعارات العالمي
        /// الذي تتصادم فيه أسماء ملفات الشركات. لا يحذف
        /// المصدر ولا شعارًا سابقًا في مكان آخر.
        /// </summary>
        /// <summary>
        /// وجهة شعار الشركة لملف مختار، بلا إنشاء مجلد ولا
        /// نسخ: منسّق الشركات يفحص عزل الوجهة ضد الشركات
        /// الأخرى قبل أن تُكتب أي بايتة فوق شعار غيرها.
        /// </summary>
        internal static string LogoDestinationFor(
            CompanyProfile company, string sourceLogoPath)
        {
            if (company == null)
                throw new ArgumentNullException(nameof(company));
            if (string.IsNullOrWhiteSpace(sourceLogoPath)
                || !File.Exists(sourceLogoPath.Trim()))
                throw new ArgumentException(
                    "ملف الشعار المختار غير موجود:\n" + sourceLogoPath,
                    nameof(sourceLogoPath));
            string source = Path.GetFullPath(sourceLogoPath.Trim());
            string extension = Path.GetExtension(source)
                .ToLowerInvariant();
            if (extension is not (".png" or ".jpg" or ".jpeg" or ".bmp"))
                throw new ArgumentException(
                    "شعار الشركة يجب أن يكون صورة PNG أو JPG أو BMP:\n"
                    + source, nameof(sourceLogoPath));
            return Path.Combine(
                company.LogoFolderPath, "logo" + extension);
        }

        public static string CopyLogoIntoCompany(
            CompanyProfile company, string sourceLogoPath)
        {
            string destination = LogoDestinationFor(
                company, sourceLogoPath);
            // عزل التجريبي قبل إنشاء مجلد الشعار: وجهة
            // داخل بيانات المكتب الحقيقي (ولو عبر رابط)
            // تُرفض بلا أي كتابة
            GuardTrialIsolation(company);
            string source = Path.GetFullPath(sourceLogoPath.Trim());
            Directory.CreateDirectory(company.LogoFolderPath);
            if (DataMigration.PathsEqualActual(source, destination))
                return destination;

            string temp = destination + "."
                + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(source, temp, overwrite: false);
                File.Move(temp, destination, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch { /* بقايا مؤقتة لا تفسد الشعار */ }
            }
            return destination;
        }

        /// <summary>
        /// في النسخة التجريبية: قاعدة الشركة وكل مجلداتها
        /// (نسخ/عملاء/عقود/شعار/مزامنة/مرفقات) خارج جذور
        /// بيانات المكتب الحقيقي ومساريه القديمين بالمكان
        /// الفعلي بعد حل الروابط، وإلا رفض قبل أي إنشاء
        /// أو فتح — تهيئة شركة لا تتجاوز حارس قاعدة المكتب
        /// لمجرد أنها لا تمر بـGetDatabasePath.
        /// </summary>
        private static void GuardTrialIsolation(CompanyProfile company)
        {
            if (!AppProfile.IsTrial)
                return;
            foreach (string path in
                     CompanyDataPaths.FoldersToCreate(company)
                         .Append(company.DatabasePath))
            {
                if (DataMigration.IsRealOfficeDatabasePath(path))
                    throw new InvalidOperationException(
                        "النسخة التجريبية معزولة ولا تهيّئ شركة "
                        + "داخل بيانات المكتب الحقيقية:\n" + path
                        + "\nلم يُنشأ مجلد ولم تُفتح قاعدة. اختر "
                        + "للشركة مجلدًا جديدًا خارج مجلد بيانات "
                        + "المكتب، أو شغّل النسخة الحقيقية.");
            }
        }

        private static void ValidateAdminInput(
            string? adminUsername, string? adminPasswordHash)
        {
            if (!UsernameRules.IsValidNew(adminUsername))
                throw new ArgumentException(
                    "مدير الشركة الجديدة الأول يحتاج اسم مستخدم صالحًا: "
                    + UsernameRules.InvalidNewMessage,
                    nameof(adminUsername));
            if (string.IsNullOrWhiteSpace(adminPasswordHash)
                || DefaultAccountGuard.IsKnownDefaultHash(adminPasswordHash))
                throw new ArgumentException(
                    "مدير الشركة الجديدة الأول يحتاج كلمة سر خاصة "
                    + "بها لا كلمة افتراضية معروفة.",
                    nameof(adminPasswordHash));
        }

        private static void BackupBeforeMigration(
            CompanyProfile company, string databasePath)
        {
            // نفس خدمة بدء التشغيل: نسخة سليمة مفحوصة ومشفرة
            // بسياسة النسخ وباسم فريد، وفشلها يرمي فيوقف
            // التهيئة/الترحيل قبل أي تغيير (fail-closed).
            PreMigrationBackup.CreateVerified(
                databasePath,
                company.EffectiveBackupFolderPath,
                "pre-company-migration_");
        }

        /// <summary>
        /// فحص ملف قاعدة موجود قبل اعتمادها لشركة: ترويسة
        /// SQLite وسلامة وجداول البرنامج الأساسية، قراءة فقط.
        /// </summary>
        public static void ValidateExistingDatabaseFile(string path)
        {
            if (!File.Exists(path) || new FileInfo(path).Length < 100)
                throw new InvalidOperationException(
                    "ملف قاعدة الشركة غير موجود أو أصغر من أن يكون "
                    + "قاعدة بيانات:\n" + path);
            byte[] header = new byte[16];
            using (var stream = new FileStream(path, FileMode.Open,
                       FileAccess.Read, FileShare.ReadWrite))
            {
                if (stream.Read(header, 0, header.Length) < header.Length
                    || System.Text.Encoding.ASCII.GetString(header, 0, 15)
                        != "SQLite format 3"
                    || header[15] != 0)
                    throw new InvalidOperationException(
                        "ملف قاعدة الشركة ليس قاعدة SQLite:\n" + path);
            }

            using var connection = new SqliteConnection(
                SqliteConnectionStrings.ReadOnlyNoPooling(path));
            connection.Open();
            using (var integrity = connection.CreateCommand())
            {
                integrity.CommandText = "PRAGMA integrity_check;";
                string? result = integrity.ExecuteScalar() as string;
                if (!string.Equals(result, "ok",
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "فشل فحص سلامة قاعدة الشركة (" + result + "):\n"
                        + path);
            }
            foreach (string table in new[]
                     { "Users", "Clients", "__EFMigrationsHistory" })
            {
                using var check = connection.CreateCommand();
                check.CommandText =
                    "SELECT COUNT(*) FROM sqlite_master "
                    + "WHERE type='table' AND name=@name";
                check.Parameters.AddWithValue("@name", table);
                if (Convert.ToInt64(check.ExecuteScalar()) == 0)
                    throw new InvalidOperationException(
                        "ملف القاعدة لا يحمل جداول TRIPLE.A (ينقصه "
                        + table + ") فلا يُعتمد قاعدة شركة:\n" + path);
            }
        }

        /// <summary>قراءة هوية سلالة قاعدة (null إن غابت).</summary>
        public static string? TryReadDatabaseIdentity(string databasePath)
        {
            if (!File.Exists(databasePath))
                return null;
            using var connection = new SqliteConnection(
                SqliteConnectionStrings.ReadOnlyNoPooling(databasePath));
            connection.Open();
            using (var check = connection.CreateCommand())
            {
                check.CommandText =
                    "SELECT COUNT(*) FROM sqlite_master "
                    + "WHERE type='table' AND name='_SyncMeta'";
                if (Convert.ToInt64(check.ExecuteScalar()) == 0)
                    return null;
            }
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT \"Value\" FROM \"_SyncMeta\" "
                + "WHERE \"Key\" = 'DatabaseId'";
            string? value = command.ExecuteScalar() as string;
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        private static string EnsureDatabaseIdentity(string databasePath)
        {
            string? existing = TryReadDatabaseIdentity(databasePath);
            if (existing != null)
                return existing;

            using var connection = new SqliteConnection(
                SqliteConnectionStrings.ReadWriteNoPooling(databasePath));
            connection.Open();
            using (var create = connection.CreateCommand())
            {
                create.CommandText =
                    "CREATE TABLE IF NOT EXISTS \"_SyncMeta\" "
                    + "(\"Key\" TEXT PRIMARY KEY, \"Value\" TEXT)";
                create.ExecuteNonQuery();
            }
            string id = Guid.NewGuid().ToString("D");
            using (var insert = connection.CreateCommand())
            {
                insert.CommandText =
                    "INSERT OR IGNORE INTO \"_SyncMeta\" "
                    + "(\"Key\", \"Value\") VALUES ('DatabaseId', @value)";
                insert.Parameters.AddWithValue("@value", id);
                insert.ExecuteNonQuery();
            }
            return TryReadDatabaseIdentity(databasePath) ?? id;
        }
    }
}
