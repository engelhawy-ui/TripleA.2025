using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>فحص واحد في تقرير تجربة الاستعادة.</summary>
    public sealed class RestoreTrialCheck
    {
        public string Name { get; init; } = string.Empty;
        public bool Passed { get; init; }
        public string Detail { get; init; } = string.Empty;
    }

    /// <summary>
    /// تقرير تجربة استعادة معزولة: نتيجة صريحة وفحوص وعدّادات
    /// ومدة مقاسة (RTO فعلي للتجربة) وبصمة ملف النسخة المجرَّبة.
    /// </summary>
    public sealed class RestoreTrialReport
    {
        /// <summary>
        /// حدود التجربة مصرحة (شرط سند للنشر 2026-12-23):
        /// لا تُقرأ «الاستعادة متحققة» على أنها أكثر مما فُحص.
        /// </summary>
        public const string LimitsText =
            "حدود هذه التجربة: تتحقق من سلامة قاعدة البيانات " +
            "ومفاتيحها ومخططها وعدّاداتها وبصمات ملفات المرفقات، " +
            "لكنها لا تفتح أي مرفق ببرنامجه القارئ (لا PDF ولا " +
            "DWG ولا صورة تُفتح فعليًا)، وتجري على نفس الجهاز " +
            "في مجلد معزول لا في بيئة منفصلة أو جهاز آخر. " +
            "نجاحها يعني أن النسخة سليمة البنية وقابلة للاستعادة، " +
            "لا أن كل مرفق فيها يفتح أو أن الاستعادة على جهاز " +
            "جديد مجرَّبة.";

        public bool Success { get; init; }
        public string BackupPath { get; init; } = string.Empty;
        public string BackupFileName => Path.GetFileName(BackupPath);
        /// <summary>قاعدة فقط / شامل بالمرفقات / مشفرة منهما.</summary>
        public string KindLabel { get; init; } = string.Empty;
        public string FileSha256 { get; init; } = string.Empty;
        public long FileSizeBytes { get; init; }
        public TimeSpan Duration { get; init; }
        public DateTime TriedAtUtc { get; init; } = DateTime.UtcNow;
        public IReadOnlyList<RestoreTrialCheck> Checks { get; init; }
            = Array.Empty<RestoreTrialCheck>();
        /// <summary>عدّادات رئيسية من القاعدة المجرَّبة نفسها.</summary>
        public IReadOnlyDictionary<string, long> Counts { get; init; }
            = new Dictionary<string, long>();
        public int AttachmentFileCount { get; init; }
        public long AttachmentBytes { get; init; }
        public string? AppVersion { get; init; }
        public string? LatestMigration { get; init; }

        /// <summary>ملخص عربي بسيط للعرض على المستخدم.</summary>
        public string SummaryText
        {
            get
            {
                string counts = Counts.Count == 0
                    ? string.Empty
                    : " — " + string.Join("، ",
                        Counts.Select(kv => $"{kv.Value} {kv.Key}"));
                string attachments = AttachmentFileCount > 0
                    ? $" و{AttachmentFileCount} ملف مرفقات ببصمات سليمة"
                    : string.Empty;
                return Success
                    ? $"النسخة «{BackupFileName}» سليمة وقابلة للاستعادة" +
                      $"{counts}{attachments}. استغرقت التجربة " +
                      $"{Duration.TotalSeconds:0} ثانية، ولم تُمس بياناتك الحالية."
                    : $"النسخة «{BackupFileName}» لم تجتز تجربة الاستعادة. " +
                      "لم تُمس بياناتك الحالية — راجع تفاصيل الفحوص " +
                      "وأنشئ نسخة جديدة سليمة.";
            }
        }

        /// <summary>تقرير تفصيلي نصي قابل للحفظ/التصدير.</summary>
        public string ToDetailedText()
        {
            var lines = new List<string>
            {
                "تقرير تجربة استعادة معزولة — TRIPLE.A",
                $"النسخة: {BackupFileName} ({KindLabel})",
                $"بصمة الملف SHA-256: {FileSha256}",
                $"الحجم: {FileSizeBytes:N0} بايت",
                $"وقت التجربة (UTC): {TriedAtUtc:yyyy-MM-dd HH:mm:ss}",
                $"المدة: {Duration.TotalSeconds:0.0} ثانية",
                $"النتيجة: {(Success ? "ناجحة" : "فاشلة")}",
                string.Empty,
                LimitsText,
                string.Empty,
                "الفحوص:"
            };
            lines.AddRange(Checks.Select(c =>
                $"[{(c.Passed ? "ناجح" : "فاشل")}] {c.Name}: {c.Detail}"));
            if (Counts.Count > 0)
            {
                lines.Add(string.Empty);
                lines.Add("العدّادات:");
                lines.AddRange(Counts.Select(kv => $"{kv.Key}: {kv.Value}"));
            }
            if (!string.IsNullOrWhiteSpace(AppVersion))
                lines.Add($"إصدار البرنامج وقت النسخة: {AppVersion}");
            if (!string.IsNullOrWhiteSpace(LatestMigration))
                lines.Add($"أحدث ترحيل مخطط في النسخة: {LatestMigration}");
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>
    /// تجربة استعادة معزولة (بند 6، أولوية سند الأولى): إثبات
    /// أن نسخة تُستعاد فعلًا وتفتح سليمة ببياناتها ومرفقاتها،
    /// في مجلد مؤقت فريد لا يمس القاعدة الحية ولا جذور
    /// المرفقات الحية ولا الإعدادات ولا حالة المزامنة، ولا
    /// يفتح واجهة البرنامج على البيانات المجرَّبة.
    ///
    /// الخطوات: بصمة ملف النسخة ← فك تشفير مؤقت عند الحاجة
    /// (كلمة السر تُطلب ولا تُحفظ) ← شاملة: استخراج وتحقق
    /// بصمات كل ملفات البيان ← نسخ القاعدة المجرَّبة بواجهة
    /// SQLite Backup API إلى المعزول (لا File.Copy لقاعدة قد
    /// تكون حية المصدر) ← integrity_check كامل النتيجة +
    /// foreign_key_check ← توافق مخطط/ترحيلات (أحدث من
    /// البرنامج تُرفض صراحة، أقدم تُعلن) ← عدّادات وثوابت
    /// روابط يتيمة رخيصة وموثوقة ← تنظيف المؤقت دائمًا.
    /// فشل أي فحص جوهري = تجربة فاشلة صريحة، لا «سليمة» جزئية.
    /// </summary>
    public static class RestoreTrialService
    {
        private static readonly (string Table, string Label)[] CountTables =
        {
            ("Clients", "عميل"),
            ("Transactions", "معاملة عميل"),
            ("PurchaseInvoices", "فاتورة شراء"),
            ("SuppliersOrContractors", "مورد/مقاول"),
            ("TreasuryTransactions", "حركة خزينة"),
            ("ProfessionalLicenseContracts", "عقد ترخيص"),
            ("ProfessionalSupervisionContracts", "عقد إشراف"),
            ("SiteProjects", "مشروع موقع"),
            ("Employees", "موظف"),
            ("Users", "مستخدم"),
            ("AuditEntries", "سطر تدقيق بيانات")
        };

        // روابط يتيمة تُفحص إن وُجد الجدولان والعمودان
        private static readonly (string Table, string Column,
            string RefTable, string RefColumn, string Label)[] OrphanChecks =
        {
            ("Transactions", "ClientId", "Clients", "ID",
                "معاملات عميل بلا عميل"),
            ("PurchaseInvoices", "SupplierOrContractorId",
                "SuppliersOrContractors", "Id", "فواتير شراء بلا مورد"),
            ("SupplierPayments", "SupplierOrContractorId",
                "SuppliersOrContractors", "Id", "دفعات مورد بلا مورد"),
            ("ContractPayments", "ClientId", "Clients", "ID",
                "دفعات عقود بلا عميل"),
            ("PurchaseInvoices", "ClientId", "Clients", "ID",
                "فواتير شراء مرتبطة بعميل غير موجود")
        };

        /// <summary>
        /// تنفيذ التجربة على ملف نسخة. لا يرمي لتلف النسخة —
        /// الفشل نتيجة في التقرير؛ يرمي فقط لخطأ برمجي/مسار فارغ.
        /// <paramref name="knownMigrations"/> ترحيلات هذا
        /// الإصدار المعروفة؛ غيابها أو فراغها فشل صريح في
        /// فحص توافق المخطط (إصلاح مراجعة سند 8): فحص لم
        /// تُجرَ مقارنته لا ينجح.
        /// </summary>
        public static RestoreTrialReport TrialRestore(
            string backupPath,
            string? password = null,
            IReadOnlyCollection<string>? knownMigrations = null,
            string? stagingRoot = null)
        {
            if (string.IsNullOrWhiteSpace(backupPath))
                throw new ArgumentException(
                    "مسار النسخة المجرَّبة مفقود.", nameof(backupPath));
            var stopwatch = Stopwatch.StartNew();
            var checks = new List<RestoreTrialCheck>();
            var counts = new Dictionary<string, long>();
            string kindLabel = "غير معروف";
            string fileSha = string.Empty;
            long fileSize = 0;
            int attachmentCount = 0;
            long attachmentBytes = 0;
            string? appVersion = null;
            string? latestMigration = null;

            string stagingDir = Path.Combine(
                stagingRoot ?? AppProfile.TempRoot,
                "triplea-restore-trial-" + Guid.NewGuid().ToString("N"));
            string? decryptedTemp = null;
            bool decryptedIsTemp = false;
            try
            {
                Directory.CreateDirectory(stagingDir);
                if (!File.Exists(backupPath))
                {
                    checks.Add(Fail("وجود ملف النسخة",
                        "الملف غير موجود في مكانه."));
                    return Report(false);
                }
                fileSize = new FileInfo(backupPath).Length;
                fileSha = Sha256OfFile(backupPath);
                checks.Add(Pass("بصمة ملف النسخة",
                    $"SHA-256 محسوبة للملف كما هو ({fileSize:N0} بايت)."));

                bool encrypted = BackupFileEncryption.IsEncryptedFile(backupPath);
                string plainPath;
                string innerExtension;
                try
                {
                    (plainPath, decryptedIsTemp, innerExtension) =
                        BackupService.DecryptToTempIfEncrypted(
                            backupPath, password);
                    decryptedTemp = decryptedIsTemp ? plainPath : null;
                    if (encrypted)
                        checks.Add(Pass("فك تشفير النسخة",
                            "فُكت مؤقتًا بكلمة السر المدخلة/المحفوظة، " +
                            "وسيُحذف الصريح المؤقت بعد التجربة."));
                }
                catch (Exception ex)
                {
                    checks.Add(Fail("فك تشفير النسخة", ex.Message));
                    return Report(false);
                }

                string trialDbPath;
                if (innerExtension.Equals(".zip",
                        StringComparison.OrdinalIgnoreCase))
                {
                    kindLabel = encrypted
                        ? "شاملة بالمرفقات — مشفرة"
                        : "شاملة بالمرفقات";
                    try
                    {
                        var extraction =
                            BackupFileStore.ExtractFullBackupForTrial(
                                plainPath, stagingDir);
                        trialDbPath = extraction.DatabasePath;
                        attachmentCount = extraction.AttachmentFileCount;
                        attachmentBytes = extraction.AttachmentBytes;
                        appVersion = extraction.AppVersion;
                        checks.Add(Pass("استخراج الأرشيف وبصمات المرفقات",
                            $"{attachmentCount} ملف مرفقات طابقت بصمات " +
                            $"البيان ({attachmentBytes:N0} بايت)."));
                        var incomplete = extraction.Skipped
                            .Where(s => !s.EndsWith(" (مستثنى)",
                                StringComparison.Ordinal))
                            .ToList();
                        checks.Add(incomplete.Count == 0
                            ? Pass("اكتمال النسخة الشاملة",
                                "لا عناصر متخطاة ناقصة في البيان.")
                            : Fail("اكتمال النسخة الشاملة",
                                "عناصر تُخطيت وقت إنشاء النسخة: " +
                                string.Join("؛ ", incomplete.Take(5))));
                    }
                    catch (Exception ex)
                    {
                        checks.Add(Fail("استخراج الأرشيف وبصمات المرفقات",
                            ex.Message));
                        return Report(false);
                    }
                }
                else
                {
                    kindLabel = encrypted
                        ? "قاعدة بيانات فقط — مشفرة"
                        : "قاعدة بيانات فقط";
                    // نسخ بواجهة SQLite Backup API إلى المعزول:
                    // يثبت أن القاعدة تُقرأ وتُنسخ سليمة كما في
                    // استعادة فعلية، ولا يمس المصدر
                    trialDbPath = Path.Combine(stagingDir, "trial.db");
                    try
                    {
                        BackupFileStore.CreateSqliteBackup(
                            plainPath, trialDbPath);
                        checks.Add(Pass("نسخ القاعدة بواجهة SQLite",
                            "نُسخت القاعدة إلى بيئة معزولة بواجهة " +
                            "النسخ الرسمية واجتازت فحص سلامة النسخ."));
                    }
                    catch (Exception ex)
                    {
                        checks.Add(Fail("نسخ القاعدة بواجهة SQLite",
                            ex.Message));
                        return Report(false);
                    }
                }

                // فحوص القاعدة المجرَّبة نفسها
                using var connection = new SqliteConnection(
                    SqliteConnectionStrings.ReadOnlyNoPooling(trialDbPath));
                connection.Open();

                var integrityRows = QueryStrings(connection,
                    "PRAGMA integrity_check;");
                bool integrityOk = integrityRows.Count == 1
                    && string.Equals(integrityRows[0], "ok",
                        StringComparison.OrdinalIgnoreCase);
                checks.Add(integrityOk
                    ? Pass("سلامة بنية القاعدة (integrity_check)",
                        "النتيجة الكاملة: ok.")
                    : Fail("سلامة بنية القاعدة (integrity_check)",
                        string.Join("؛ ", integrityRows.Take(5))));

                long fkViolations = CountRows(connection,
                    "PRAGMA foreign_key_check;");
                checks.Add(fkViolations == 0
                    ? Pass("سلامة المفاتيح الخارجية",
                        "لا انتهاكات مفاتيح خارجية.")
                    : Fail("سلامة المفاتيح الخارجية",
                        $"{fkViolations} انتهاك مفتاح خارجي."));

                var tables = new HashSet<string>(
                    QueryStrings(connection,
                        "SELECT name FROM sqlite_master WHERE type='table';"),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var (table, label) in CountTables)
                {
                    if (!tables.Contains(table))
                        continue;
                    counts[label] = ScalarLong(connection,
                        $"SELECT COUNT(*) FROM \"{table}\";");
                }
                checks.Add(Pass("فتح القاعدة وعدّاداتها",
                    counts.Count == 0
                        ? "فُتحت القاعدة؛ لا جداول رئيسية معروفة فيها."
                        : string.Join("، ",
                            counts.Select(kv => $"{kv.Value} {kv.Key}"))));

                foreach (var (table, column, refTable, refColumn, label)
                         in OrphanChecks)
                {
                    if (!tables.Contains(table) || !tables.Contains(refTable))
                        continue;
                    if (!ColumnExists(connection, table, column)
                        || !ColumnExists(connection, refTable, refColumn))
                        continue;
                    long orphans = ScalarLong(connection,
                        $"SELECT COUNT(*) FROM \"{table}\" t " +
                        $"WHERE t.\"{column}\" IS NOT NULL AND NOT EXISTS " +
                        $"(SELECT 1 FROM \"{refTable}\" r " +
                        $"WHERE r.\"{refColumn}\" = t.\"{column}\");");
                    checks.Add(orphans == 0
                        ? Pass($"روابط: {label}", "لا روابط يتيمة.")
                        : Fail($"روابط: {label}",
                            $"{orphans} رابط يتيم."));
                }

                // توافق المخطط/الترحيلات
                if (tables.Contains("__EFMigrationsHistory"))
                {
                    var migrations = QueryStrings(connection,
                        "SELECT MigrationId FROM \"__EFMigrationsHistory\" " +
                        "ORDER BY MigrationId;");
                    latestMigration = migrations.LastOrDefault();
                    if (knownMigrations == null
                        || knownMigrations.Count == 0)
                    {
                        // إصلاح (8): تعذّر المقارنة فشل معلن،
                        // لا نجاح بلا حكم
                        checks.Add(Fail("توافق مخطط القاعدة",
                            $"أحدث ترحيل في النسخة: {latestMigration ?? "لا شيء"}، " +
                            "لكن تعذّرت مقارنته بترحيلات الإصدار " +
                            "الحالي فلا حكم بتوافقه — أعد التجربة " +
                            "من داخل البرنامج."));
                    }
                    else if (migrations.Count == 0)
                    {
                        checks.Add(Fail("توافق مخطط القاعدة",
                            "سجل الترحيلات في النسخة فارغ؛ ليست " +
                            "قاعدة TRIPLE.A معروفة المخطط."));
                    }
                    else
                    {
                        var unknown = migrations
                            .Where(m => !knownMigrations.Contains(m))
                            .ToList();
                        checks.Add(unknown.Count == 0
                            ? Pass("توافق مخطط القاعدة",
                                $"مخطط النسخة معروف لهذا الإصدار " +
                                $"(أحدث ترحيل: {latestMigration ?? "لا شيء"}).")
                            : Fail("توافق مخطط القاعدة",
                                "النسخة من إصدار أحدث بترحيلات لا يعرفها " +
                                "هذا البرنامج: " +
                                string.Join("، ", unknown.Take(3)) +
                                " — حدّث البرنامج قبل استعادتها."));
                    }
                }
                else
                {
                    checks.Add(Fail("توافق مخطط القاعدة",
                        "لا سجل ترحيلات في النسخة؛ ليست قاعدة " +
                        "TRIPLE.A معروفة المخطط."));
                }

                bool success = checks.All(c => c.Passed);
                return Report(success);
            }
            finally
            {
                stopwatch.Stop();
                if (decryptedIsTemp && decryptedTemp != null)
                {
                    try { File.Delete(decryptedTemp); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"RestoreTrial temp cleanup: {ex.Message}"); }
                }
                try
                {
                    if (Directory.Exists(stagingDir))
                        Directory.Delete(stagingDir, recursive: true);
                }
                catch
                {
                    // تنظيف مؤقت متعذر لا يغيّر نتيجة التجربة؛
                    // المجلد باسم فريد في مؤقت النظام
                }
            }

            RestoreTrialReport Report(bool success) => new()
            {
                Success = success,
                BackupPath = backupPath,
                KindLabel = kindLabel,
                FileSha256 = fileSha,
                FileSizeBytes = fileSize,
                Duration = stopwatch.Elapsed,
                Checks = checks,
                Counts = counts,
                AttachmentFileCount = attachmentCount,
                AttachmentBytes = attachmentBytes,
                AppVersion = appVersion,
                LatestMigration = latestMigration
            };
        }

        private static RestoreTrialCheck Pass(string name, string detail) =>
            new() { Name = name, Passed = true, Detail = detail };

        private static RestoreTrialCheck Fail(string name, string detail) =>
            new() { Name = name, Passed = false, Detail = detail };

        private static string Sha256OfFile(string path)
        {
            using var stream = new FileStream(path, FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite);
            return Convert.ToHexString(SHA256.HashData(stream))
                .ToLowerInvariant();
        }

        private static List<string> QueryStrings(
            SqliteConnection connection, string sql)
        {
            var result = new List<string>();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            while (reader.Read())
                result.Add(reader.IsDBNull(0)
                    ? string.Empty
                    : Convert.ToString(reader.GetValue(0)) ?? string.Empty);
            return result;
        }

        private static long CountRows(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            long count = 0;
            while (reader.Read())
                count++;
            return count;
        }

        private static long ScalarLong(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            object? value = command.ExecuteScalar();
            return value == null || value is DBNull
                ? 0
                : Convert.ToInt64(value);
        }

        private static bool ColumnExists(
            SqliteConnection connection, string table, string column)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA table_info(\"{table}\");";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column,
                        StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// هل تجربة الاستعادة الناجحة قديمة؟ افتراضي شهري
        /// (قرار فترة قابل للتغيير من الإعدادات لاحقًا).
        /// لا تجربة ناجحة أصلًا = قديمة/مفقودة صراحة.
        /// </summary>
        public static bool IsTrialStale(
            DateTime? lastSuccessfulTrialUtc,
            DateTime nowUtc,
            int intervalDays = 30)
        {
            if (!lastSuccessfulTrialUtc.HasValue)
                return true;
            return nowUtc - lastSuccessfulTrialUtc.Value
                   > TimeSpan.FromDays(Math.Max(1, intervalDays));
        }

        public static string TrialStalenessText(
            DateTime? lastSuccessfulTrialUtc,
            DateTime nowUtc,
            int intervalDays = 30)
        {
            if (!lastSuccessfulTrialUtc.HasValue)
                return "لم تُجرَّب استعادة أي نسخة بعد — شغّل «تجربة " +
                       "استعادة» على أحدث نسخة لإثبات أنها تُستعاد فعلًا.";
            int days = (int)(nowUtc - lastSuccessfulTrialUtc.Value)
                .TotalDays;
            return IsTrialStale(lastSuccessfulTrialUtc, nowUtc, intervalDays)
                ? $"آخر تجربة استعادة ناجحة منذ {days} يومًا " +
                  $"(الحد {intervalDays} يومًا) — جرّب أحدث نسخة."
                : $"آخر تجربة استعادة ناجحة منذ {days} يومًا.";
        }
    }

    /// <summary>
    /// حالة حماية النسخ بلغة صادقة (3-2-1 من ما يراه البرنامج
    /// فقط): نسخ على نفس قرص البيانات نقطة فشل واحدة، ومزامنة
    /// Drive ليست نسخة احتياطية، وبلا وجهة خارج المكتب/منفصلة
    /// تبقى الحماية ناقصة مهما حسّنا البرنامج — يُعلن لا يُجمَّل.
    /// لا ادعاء معرفة نسخ يدوية خارج ما يراه البرنامج.
    /// </summary>
    public static class BackupProtectionStatus
    {
        public sealed class Report
        {
            public int KnownBackupCount { get; init; }
            public int DistinctLocationCount { get; init; }
            public bool HasCopyOffLiveDisk { get; init; }
            public bool HasNetworkCopy { get; init; }
            public bool HasEncryptedCopy { get; init; }
            public IReadOnlyList<string> Warnings { get; init; }
                = Array.Empty<string>();
            public string SummaryText { get; init; } = string.Empty;
        }

        public static Report Evaluate(
            string liveDbPath,
            IEnumerable<string> knownBackupPaths,
            IEnumerable<bool>? encryptedFlags = null)
        {
            var paths = knownBackupPaths
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => Path.GetFullPath(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var encrypted = encryptedFlags?.ToList();
            string liveRoot = RootOf(liveDbPath);
            var roots = paths.Select(RootOf)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            bool offLiveDisk = roots.Any(r =>
                !string.Equals(r, liveRoot, StringComparison.OrdinalIgnoreCase));
            bool network = paths.Any(IsNetworkPath);
            bool hasEncrypted = encrypted?.Any(e => e) == true
                || paths.Any(p => p.EndsWith(".enc",
                    StringComparison.OrdinalIgnoreCase));

            var warnings = new List<string>();
            if (paths.Count == 0)
                warnings.Add("لا نسخ احتياطية معروفة للبرنامج بعد.");
            if (paths.Count > 0 && !offLiveDisk)
                warnings.Add(
                    "كل النسخ المعروفة على نفس قرص البيانات — تلف " +
                    "القرص أو سرقة الجهاز يفقدها مع الأصل.");
            if (!network)
                warnings.Add(
                    "لا نسخة معروفة خارج المكتب/على مسار شبكي؛ " +
                    "مزامنة Google Drive ليست نسخة احتياطية " +
                    "(الحذف والتلف ينتشران فيها).");
            else
                // مراجعة سند الثانية (6): مسار شبكي داخل
                // المكتب (NAS/جهاز زميل) يشارك المكتب
                // حريقه وسرقته؛ البرنامج لا يعرف مكانه
                // الفعلي فلا يدّعي به «خارج الموقع»
                warnings.Add(
                    "يوجد مسار شبكي، لكن البرنامج لا يعرف إن " +
                    "كان خارج المكتب فعلًا أم داخله (NAS أو " +
                    "جهاز آخر في المكتب نفسه يشاركه الحريق/" +
                    "السرقة)؛ لا يُحتسب وحده نسخة خارج الموقع " +
                    "ولا يُدّعى به استيفاء 3-2-1.");
            if (paths.Count > 0 && !hasEncrypted)
                warnings.Add(
                    "لا نسخة مشفرة معروفة؛ النسخ الصريحة تحمل " +
                    "بيانات العملاء كما هي أينما وُضعت.");
            if (roots.Count < 2 && paths.Count > 0)
                warnings.Add(
                    "النسخ المعروفة على موقع/قرص واحد؛ قاعدة 3-2-1 " +
                    "تطلب وسيطين مختلفين ونسخة خارج الموقع.");

            string summary = paths.Count == 0
                ? "الحماية: لا نسخ معروفة بعد."
                : $"الحماية من ما يراه البرنامج: {paths.Count} نسخة " +
                  $"على {roots.Count} موقع/قرص" +
                  (offLiveDisk ? "، منها خارج قرص البيانات" : "") +
                  (network ? "، ومنها مسار شبكي (مكانه الفعلي غير معروف للبرنامج)" : "") +
                  (hasEncrypted ? "، ومنها مشفرة" : "") + ". " +
                  // لا ادعاء استيفاء 3-2-1 أبدًا من المسارات
                  // وحدها: حرفا محرك قد يكونا قسمين على قرص
                  // واحد، ومسار شبكي قد يكون داخل المكتب
                  (warnings.Count == 0
                      ? "المواضع المعروفة لا تُظهر نقصًا ظاهرًا، " +
                        "لكن البرنامج لا يثبت بها استيفاء 3-2-1 " +
                        "(الموقع الفعلي والوسيط الحقيقي خارج " +
                        "معرفته)، وتجربة الاستعادة هي الإثبات."
                      : "ما تزال ناقصة أو غير مثبتة: " +
                        string.Join(" ", warnings));
            return new Report
            {
                KnownBackupCount = paths.Count,
                DistinctLocationCount = roots.Count,
                HasCopyOffLiveDisk = offLiveDisk,
                HasNetworkCopy = network,
                HasEncryptedCopy = hasEncrypted,
                Warnings = warnings,
                SummaryText = summary
            };
        }

        private static string RootOf(string path)
        {
            try
            {
                string full = Path.GetFullPath(path);
                if (IsNetworkPath(full))
                {
                    // \\server\share\... الجذر هو المشاركة
                    var parts = full.Split(
                        new[] { '\\', '/' },
                        StringSplitOptions.RemoveEmptyEntries);
                    return parts.Length >= 2
                        ? $@"\\{parts[0]}\{parts[1]}"
                        : full;
                }
                return Path.GetPathRoot(full) ?? full;
            }
            catch
            {
                return path;
            }
        }

        private static bool IsNetworkPath(string path) =>
            path.StartsWith(@"\\", StringComparison.Ordinal)
            || path.StartsWith("//", StringComparison.Ordinal);
    }
}
