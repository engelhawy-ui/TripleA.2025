using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>مرفق يُرسل مع رسالة المستخدم: صورة أو PDF (inline_data) أو مستند نصي مستخرج.</summary>
    public class AiAttachment
    {
        public string FilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string MimeType { get; set; } = string.Empty;
        public bool IsImage { get; set; }
        public bool IsPdf { get; set; }
    }

    /// <summary>سطر واحد في سجل تدقيق كتابة الذكاء الاصطناعي (JSON Lines محلي).</summary>
    public sealed class AiWriteAuditEntry
    {
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
        public string Username { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        /// <summary>INSERT/UPDATE/DELETE أو ADD_CLIENT لكتابة EF من استخراج صورة.</summary>
        public string Operation { get; set; } = string.Empty;
        public string Sql { get; set; } = string.Empty;
        /// <summary>Started/Committed/RolledBack/Rejected/BackupFailed/Failed.</summary>
        public string Outcome { get; set; } = string.Empty;
        public int? RowsAffected { get; set; }
        public string? SafetyBackupPath { get; set; }
        public string? Detail { get; set; }
    }

    /// <summary>نتيجة تنفيذ كتابة AI بعد كل الحراس (صلاحية/شرط/نسخة أمان/معاملة).</summary>
    public sealed class AiWriteResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public int RowsAffected { get; set; }
        public string? SafetyBackupPath { get; set; }
    }

    public class GeminiAIService
    {
        private const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta/";
        private const int MaxRows = 100;

        /// <summary>
        /// حد الصفوف المتأثرة بكتابة AI واحدة. تجاوزه يلغي المعاملة
        /// (Rollback) كاملة: الكتابة الجماعية الواسعة مكانها شاشات
        /// البرنامج لا محادثة تولّد SQL، ومن يحتاج أكثر ينفّذ على دفعات
        /// صريحة أو من الشاشة المختصة.
        /// </summary>
        public const int MaxAiWriteRows = 100;

        /// <summary>بادئة نسخ الأمان التلقائية قبل أي كتابة AI (تظهر في قائمة النسخ وقابلة للاستعادة).</summary>
        public const string AiWriteBackupPrefix = "AiWriteBackup_";

        // يُحتفظ بأحدث 20 نسخة أمان لكتابة AI؛ الأقدم تُدوَّر حتى لا
        // يمتلئ مجلد النسخ بنسخة كاملة قبل كل تعديل صغير.
        private const int AiWriteBackupsToKeep = 20;

        // جداول/أعمدة حساسة (حسابات، كلمات مرور، رقم قومي، أسرار القاعدة)
        // مستبعدة من المخطط ومحظورة في SQL والنتائج عبر AiSensitiveDataGuard.
        private static readonly string[] ExcludedTables = AiSensitiveDataGuard.SensitiveTables;
        private static readonly string[] SensitiveTables = AiSensitiveDataGuard.SensitiveTables;

        // جداول أتعاب الإشراف (v1.3.00): القراءة بالذكاء الاصطناعي مسموحة، لكن الكتابة ممنوعة —
        // دفتر الاستحقاق Append-only ولا يُكتب إلا عبر SupervisionFeeService حتى لا تفسد
        // ثوابت الدفتر (القيود العكسية/المصالحة) بكتابة مباشرة من محادثة الذكاء الاصطناعي.
        private static readonly string[] WriteProtectedTables = { "SupervisionFeeAccruals", "SupervisionFeeCollections", "SupervisionFeeTermsHistory", "SupervisionFeeItems", "SiteProjectExpenses" };
        // ملاحظات محاسبية مولّدة من ثوابت FinancialSummaryService
        // عبر AiAccountingNotes حتى لا تتقادم صيغ الأرصدة.
        private static readonly string BusinessNotes =
            AiAccountingNotes.BusinessNotes;

        // بيانات المساعد بجانب قاعدة البيانات (LocalAppData) حتى تدخل في النسخ الاحتياطي،
        // مع ترحيل لمرة واحدة من مجلد Roaming القديم.
        private static readonly string AppFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppProfile.LocalRootName, "AI");
        private static readonly string LegacyAppFolder = AppProfile.RoamingPath("TripleA");

        private static string MigrateLegacyFile(string fileName)
        {
            var target = Path.Combine(AppFolder, fileName);
            try
            {
                var legacy = Path.Combine(LegacyAppFolder, fileName);
                if (!File.Exists(target) && File.Exists(legacy))
                {
                    Directory.CreateDirectory(AppFolder);
                    File.Copy(legacy, target);
                }
            }
            catch { /* الترحيل تحسيني — الفشل لا يوقف الخدمة */ }
            return target;
        }
        private static readonly string ExamplesFile = MigrateLegacyFile("examples.json");

        private static readonly HttpClient _httpClient = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer = 4
        })
        { Timeout = Timeout.InfiniteTimeSpan }; // المهلة تُدار لكل طلب عبر CancellationToken
        private string _apiKey;
        private bool _hasKey;
        private string? _schemaCache = null;
        // مخطط المدير يحمل أعمدة الرواتب/البنكية ومخطط غيره لا:
        // الكاش مقيد بفئة الدور حتى لا يتسرب مخطط مدير لمحاسب
        // في نفس نسخة الخدمة بعد تبدل الجلسة.
        private bool? _schemaCacheCanSeePayroll = null;
        private readonly List<(string question, string answer)> _history = new List<(string, string)>();
        private CancellationTokenSource _cancellationTokenSource = new CancellationTokenSource();
        private readonly AIOptimizationService _optimizationService = new AIOptimizationService();

        public GeminiAIService()
        {
            _apiKey = LoadApiKey();
            _hasKey = !string.IsNullOrWhiteSpace(_apiKey);
        }

        /// <summary>
        /// محادثة جديدة على نفس نسخة الخدمة: يُمسح سجل المحادثة
        /// فقط، وتبقى نسخة الصفحة الواحدة بمخططها المخزن وكاش
        /// إجاباتها (المقيد بالدور) فلا يُعاد بناؤها كل مرة.
        /// </summary>
        public void ClearConversation() => _history.Clear();

        /// <summary>إعادة قراءة المفتاح بعد تعديله في الإعدادات دون تصفير الخدمة.</summary>
        public void ReloadApiKey()
        {
            _apiKey = LoadApiKey();
            _hasKey = !string.IsNullOrWhiteSpace(_apiKey);
        }

        /// <summary>سياق نداء واحد: إلغاء المستخدم، مهلة السؤال الإجمالية، ورسائل المراحل.</summary>
        private sealed class AiCallContext
        {
            public required CancellationToken UserToken { get; init; }
            public required CancellationToken DeadlineToken { get; init; }
            public required DateTimeOffset DeadlineUtc { get; init; }
            public Action<string>? OnStage { get; init; }
            public TimeSpan Remaining => DeadlineUtc - DateTimeOffset.UtcNow;
            public bool DeadlineExceeded =>
                DeadlineToken.IsCancellationRequested && !UserToken.IsCancellationRequested;
            public void Stage(string stage) => OnStage?.Invoke(stage);
        }

        private HttpRequestMessage NewRequest(HttpMethod method, string url, HttpContent? content = null)
        {
            var req = new HttpRequestMessage(method, url) { Content = content };
            req.Headers.Add("x-goog-api-key", _apiKey);
            return req;
        }

        public static string LoadApiKey()
        {
            // أولاً: قراءة من الإعدادات المشفرة (الأفضل للعملاء)
            try
            {
                var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(AppProfile.RegistryRoot);
                if (key != null)
                {
                    var encrypted = key.GetValue("TripleA_GeminiAPI_Key") as byte[];
                    key.Close();

                    if (encrypted != null)
                    {
                        var decrypted = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                        var apiKey = Encoding.UTF8.GetString(decrypted);
                        return apiKey;
                    }
                }
            }
            catch (Exception ex)
            {
                LogError($"Error loading API key from registry: {ex.Message}");
            }

            // التجريبي لا يقرأ مفتاحًا حقيقيًا من البيئة ولا يرحّل/يحذف ملفًا
            if (AppProfile.IsTrial) return string.Empty;
            // ثانياً: متغير البيئة
            var envKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
            if (!string.IsNullOrWhiteSpace(envKey)) return envKey.Trim();

            // ثالثاً: ترحيل gemini.key القديم للـ Registry (مرة واحدة)
            try
            {
                var oldKeyPaths = new[]
                {
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gemini.key"),
                    Path.Combine(AppFolder, "gemini.key")
                };

                foreach (var path in oldKeyPaths)
                {
                    if (File.Exists(path))
                    {
                        var keyText = File.ReadAllText(path).Trim();
                        if (!string.IsNullOrWhiteSpace(keyText))
                        {
                            // حفظ في Registry
                            SaveKeyToRegistry(keyText);
                            // التحقق من المفتاح في Registry قبل حذف الملف
                            string registryKey = GetKeyFromRegistry();
                            if (registryKey == keyText)
                            {
                                // المفتاح مطابق - حذف الملف القديم
                                try { File.Delete(path); } catch (Exception ex) { App.LogException(ex, "DeleteOldKeyFile"); }
                            }
                            return keyText;
                        }
                    }
                }
            }
            catch (Exception ex) { App.LogException(ex, "GetKeyFromFile"); }

            // رابعاً: Registry (DPAPI) - الطريقة الآمنة الوحيدة
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(AppProfile.RegistryRoot + @"\TripleA_GeminiAPI_Key");
                if (key != null)
                {
                    var encrypted = key.GetValue("") as byte[];
                    if (encrypted != null && encrypted.Length > 0)
                    {
                        var decrypted = System.Security.Cryptography.ProtectedData.Unprotect(encrypted, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
                        return System.Text.Encoding.UTF8.GetString(decrypted).Trim();
                    }
                }
            }
            catch (Exception ex) { App.LogException(ex, "GetKeyFromRegistry"); }

            return string.Empty;
        }

        private static void SaveKeyToRegistry(string keyText)
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(AppProfile.RegistryRoot + @"\TripleA_GeminiAPI_Key");
                if (key != null)
                {
                    var bytes = System.Text.Encoding.UTF8.GetBytes(keyText);
                    var encrypted = System.Security.Cryptography.ProtectedData.Protect(bytes, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
                    key.SetValue("", encrypted);
                }
            }
            catch (Exception ex) { App.LogException(ex, "SaveKeyToRegistry"); }
        }

        private static string? GetKeyFromRegistry()
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(AppProfile.RegistryRoot + @"\TripleA_GeminiAPI_Key");
                if (key != null)
                {
                    var encrypted = key.GetValue("") as byte[];
                    if (encrypted != null && encrypted.Length > 0)
                    {
                        var decrypted = System.Security.Cryptography.ProtectedData.Unprotect(encrypted, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
                        return System.Text.Encoding.UTF8.GetString(decrypted).Trim();
                    }
                }
            }
            catch (Exception ex) { App.LogException(ex, "GetKeyFromRegistry"); }
            return null;
        }

        private static bool ContainsFinancialKeywords(string question)
        {
            var financialKeywords = new[] { "رصيد", "مبلغ", "مصروف", "إيراد", "دفع", "سداد", "فلوس", "جنيه", "ج.م", "دولار", "عملة", "كاش", "بنك", "حساب", "فاتورة", "مستحقات", "ديون", "خزين", "دخلت", "خرجت", "وارد", "منصرف" };
            return financialKeywords.Any(k => question.Contains(k, StringComparison.OrdinalIgnoreCase));
        }

        private static string FormatLocalAnswer(DataTable? data, string question) =>
            AiSpeedPolicy.LocalAnswer(data, ContainsFinancialKeywords(question),
                possiblyTruncated: data != null && data.Rows.Count >= MaxRows);

        private static bool IsSmallTalk(string q)
        {
            q = q.Trim();
            if (q.Length > 30 || q.Any(char.IsDigit)) return false;
            string[] words = { "هاي", "هلا", "مرحبا", "أهلا", "اهلا", "السلام", "صباح", "مساء", "شكرا", "شكراً", "تقدر", "تساعدني", "مين انت", "انت مين" };
            return words.Any(w => q.Contains(w, StringComparison.OrdinalIgnoreCase));
        }

        // دوال مساعدة للاستعلامات الجاهزة — كلها بتعريف الخزينة
        // الرسمي (TreasuryBalanceService): كاش + حساب بنكي +
        // محفظة + عهد (أي حساب يحمل «عهدة»)، ومرآة أتعاب
        // الإشراف مستبعدة دائمًا. لا مجموع كل حسابات
        // TreasuryAccounts (قد تحمل حسابات غير رسمية) ولا
        // أسماء بديلة للبنك («بنك»/«رصيد البنك» ليست حسابات
        // رسمية فلا تُجمع في رصيده).
        private static string SqlQuote(string value) =>
            "'" + value.Replace("'", "''") + "'";

        private static string MirrorExclusionSql =>
            "Type NOT IN (" + string.Join(",",
                FinancialSummaryService.NonCashMirrorTypes
                    .Select(t => ((int)t).ToString(
                        System.Globalization.CultureInfo.InvariantCulture)))
            + ")";

        private static string OfficialAccountCondSql(string column) =>
            $"({column} IN ({SqlQuote(TreasuryBalanceService.CashAccount)}," +
            $"{SqlQuote(TreasuryBalanceService.BankAccount)}," +
            $"{SqlQuote(TreasuryBalanceService.WalletAccount)}) " +
            $"OR {column} LIKE '%{TreasuryBalanceService.CustodyMarker}%')";

        private static string AccountBalanceSql(string label, string toCond, string fromCond) =>
            $"SELECT ROUND(COALESCE(SUM(CASE WHEN {toCond} THEN CAST(Amount AS REAL) ELSE 0 END),0) " +
            $"- COALESCE(SUM(CASE WHEN {fromCond} THEN CAST(Amount AS REAL) ELSE 0 END),0),2) AS \"{label}\" " +
            $"FROM TreasuryTransactions WHERE {MirrorExclusionSql}";


        // أرصدة الخزينة الرسمية بتفصيلها: كاش/بنك/محفظة/عهد
        internal static string AllAccountsSql =>
            "SELECT \"الحساب\", \"الرصيد\" FROM (" +
            string.Join(" UNION ALL ", new[]
            {
                (TreasuryBalanceService.CashAccount,
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.CashAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.CashAccount)}"),
                (TreasuryBalanceService.BankAccount,
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.BankAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.BankAccount)}"),
                (TreasuryBalanceService.WalletAccount,
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.WalletAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.WalletAccount)}"),
                ("عهد لدى الأفراد",
                    $"ToAccount LIKE '%{TreasuryBalanceService.CustodyMarker}%'",
                    $"FromAccount LIKE '%{TreasuryBalanceService.CustodyMarker}%'")
            }.Select(x =>
                $"SELECT {SqlQuote(x.Item1)} AS \"الحساب\", ROUND(" +
                $"COALESCE(SUM(CASE WHEN {x.Item2} THEN CAST(Amount AS REAL) ELSE 0 END),0) - " +
                $"COALESCE(SUM(CASE WHEN {x.Item3} THEN CAST(Amount AS REAL) ELSE 0 END),0),2) AS \"الرصيد\" " +
                $"FROM TreasuryTransactions WHERE {MirrorExclusionSql}"))
            + ")";

        // إجمالي الخزينة الرسمي = كاش+بنك+محفظة+عهد (داخل − خارج
        // الحسابات الرسمية) — لا مجموع كل حسابات TreasuryAccounts.
        internal static string TotalTreasurySql =>
            "SELECT ROUND(COALESCE(SUM(CASE WHEN " +
            OfficialAccountCondSql("ToAccount") +
            " THEN CAST(Amount AS REAL) ELSE 0 END),0) - " +
            "COALESCE(SUM(CASE WHEN " +
            OfficialAccountCondSql("FromAccount") +
            " THEN CAST(Amount AS REAL) ELSE 0 END),0),2) " +
            $"AS \"رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد)\" " +
            $"FROM TreasuryTransactions WHERE {MirrorExclusionSql}";

        // وارد/منصرف يوم معين من خارج الخزينة الرسمية (التحويلات
        // الداخلية بين الحسابات الرسمية — ومنها صرف العهدة
        // وتصفيتها — مستبعدة، والمرآة مستبعدة)
        private static string FlowSql(string label, bool inflow, string dateExpr)
        {
            var cond = inflow
                ? $"{OfficialAccountCondSql("ToAccount")} AND NOT {OfficialAccountCondSql("COALESCE(FromAccount,'')")}"
                : $"{OfficialAccountCondSql("FromAccount")} AND NOT {OfficialAccountCondSql("COALESCE(ToAccount,'')")}";
            return $"SELECT ROUND(COALESCE(SUM(CAST(Amount AS REAL)),0),2) AS \"{label}\" " +
                   $"FROM TreasuryTransactions WHERE date(Date) = {dateExpr} " +
                   $"AND {MirrorExclusionSql} AND {cond}";
        }

        // توحيد صيغة السؤال: يشيل ؟ والمسافات، ويوحّد ة/ه وأ/إ/آ/ا وى/ي
        private static string NormalizeQ(string q)
        {
            q = (q ?? "").Trim().TrimEnd('؟', '?', '.', '!', ' ');
            var sb = new System.Text.StringBuilder(q.Length);
            foreach (var ch in q)
                sb.Append(ch switch { 'أ' or 'إ' or 'آ' => 'ا', 'ة' => 'ه', 'ى' => 'ي', _ => ch });
            return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ");
        }

        private static string TypeList(IEnumerable<TransactionType> types) =>
            string.Join(",", types.Select(t => ((int)t).ToString(CultureInfo.InvariantCulture)));

        // عدد العقود من جداولها الثلاثة الحقيقية (المؤرشف خارج).
        internal static string ContractsCountSql =>
            "SELECT (SELECT COUNT(*) FROM ProfessionalLicenseContracts WHERE IsArchived = 0) " +
            "+ (SELECT COUNT(*) FROM ProfessionalSupervisionContracts WHERE IsArchived = 0) " +
            "+ (SELECT COUNT(*) FROM NewContracts) AS \"عدد العقود غير المؤرشفة\"";

        // مستحقات العملاء بتعريف ملخص الأرصدة/لوحة الصباح:
        // رصيد سالب لكل عميل (وارد − (مصروف + تكلفة مشتريات +
        // مرآة أتعاب إشراف))، يُجمع سالب كل عميل على حدة.
        internal static string ClientReceivablesSql =>
            "SELECT COUNT(*) AS \"عدد العملاء برصيد سالب (مستحق عليهم)\", " +
            "ROUND(COALESCE(SUM(-Balance),0),2) AS \"إجمالي مستحقات العملاء\" FROM (" +
            "SELECT ClientId, SUM(CASE WHEN Type IN (" +
            TypeList(FinancialSummaryService.ClientBalanceCreditTypes) +
            ") THEN CAST(Amount AS REAL) ELSE -CAST(Amount AS REAL) END) AS Balance " +
            "FROM Transactions WHERE ClientId IS NOT NULL AND Type IN (" +
            TypeList(FinancialSummaryService.ClientBalanceCreditTypes
                .Concat(FinancialSummaryService.ClientBalanceDebitTypes)) +
            ") AND NOT (Type = " +
            ((int)TransactionType.SupervisionFeeAccrual)
                .ToString(CultureInfo.InvariantCulture) +
            " AND ChangeOrderId IS NOT NULL AND EXISTS (" +
            "SELECT 1 FROM Transactions d " +
            "WHERE d.ChangeOrderId = Transactions.ChangeOrderId " +
            "AND d.Type = Transactions.Type " +
            "AND (d.Date < Transactions.Date " +
            "OR (d.Date = Transactions.Date " +
            "AND d.ID < Transactions.ID)))) " +
            "GROUP BY ClientId HAVING Balance < 0)";

        // المستحق للموردين بتعريف كشف المورد/لوحة الصباح:
        // فواتير دافعها المكتب فقط ناقص دفعات رصيد المورد
        // (بلا فاتورة أو مرتبطة بفاتورة مكتب)، موجب كل مورد.
        internal static string SuppliersDueSql =>
            "SELECT s.Name AS \"المورد\", ROUND(" +
            "COALESCE((SELECT SUM(CAST(i.TotalAmount AS REAL)) FROM PurchaseInvoices i " +
            "WHERE i.SupplierOrContractorId = s.ID AND i.Payer = " +
            ((int)FinancialSummaryService.SupplierDebtPayer).ToString(CultureInfo.InvariantCulture) +
            "),0) - COALESCE((SELECT SUM(CAST(p.Amount AS REAL)) FROM SupplierPayments p " +
            "LEFT JOIN PurchaseInvoices pi ON pi.ID = p.PurchaseInvoiceId " +
            "WHERE p.SupplierOrContractorId = s.ID AND (p.PurchaseInvoiceId IS NULL OR pi.Payer = " +
            ((int)FinancialSummaryService.SupplierDebtPayer).ToString(CultureInfo.InvariantCulture) +
            ")),0),2) AS \"المستحق للمورد\" " +
            "FROM SuppliersOrContractors s WHERE \"المستحق للمورد\" > 0 " +
            "ORDER BY \"المستحق للمورد\" DESC";

        // عقود تنتهي خلال 3 أشهر من تاريخ نهاية حقيقي في
        // جداولها الثلاثة، والمؤرشف خارج.
        internal static string ContractsExpiringSql =>
            "SELECT \"النوع\", \"رقم العقد\", \"العميل\", \"تاريخ الانتهاء\" FROM (" +
            "SELECT 'عقد ترخيص' AS \"النوع\", c.ContractNumber AS \"رقم العقد\", " +
            "cl.OwnerName AS \"العميل\", date(c.EndDate) AS \"تاريخ الانتهاء\" " +
            "FROM ProfessionalLicenseContracts c LEFT JOIN Clients cl ON cl.ID = c.ClientId " +
            "WHERE c.IsArchived = 0 AND c.EndDate IS NOT NULL " +
            "AND date(c.EndDate) BETWEEN date('now','localtime') AND date('now','localtime','+3 months') " +
            "UNION ALL " +
            "SELECT 'عقد إشراف', c.ContractNumber, cl.OwnerName, date(c.EndDate) " +
            "FROM ProfessionalSupervisionContracts c LEFT JOIN Clients cl ON cl.ID = c.ClientId " +
            "WHERE c.IsArchived = 0 AND c.EndDate IS NOT NULL " +
            "AND date(c.EndDate) BETWEEN date('now','localtime') AND date('now','localtime','+3 months') " +
            "UNION ALL " +
            "SELECT 'عقد قديم', c.ContractNumber, cl.OwnerName, date(c.EndDate) " +
            "FROM NewContracts c LEFT JOIN Clients cl ON cl.ID = c.ClientId " +
            "WHERE c.EndDate IS NOT NULL " +
            "AND date(c.EndDate) BETWEEN date('now','localtime') AND date('now','localtime','+3 months')" +
            ") ORDER BY \"تاريخ الانتهاء\"";

        // إيرادات/مصروفات الشهر من حركات الخزينة بتعريف
        // التقارير المتقدمة: دخل موحّد، ومصروفات تشغيلية
        // بلا شخصي/مسحوبات شركاء (غير التشغيلي خارج).
        private static string MonthFlowSql(bool income)
        {
            string types = TypeList(income
                ? FinancialSummaryService.IncomeTypes
                : FinancialSummaryService.OperatingExpenseTypes);
            string nonOperating = income ? string.Empty :
                " AND NOT ((Type = " +
                ((int)TransactionType.OfficeExpense).ToString(CultureInfo.InvariantCulture) +
                " AND RelatedAccountId IN (SELECT ID FROM OfficeExpenses WHERE ExpenseType = 'شخصي')) " +
                "OR (Type = " +
                ((int)TransactionType.Withdrawal).ToString(CultureInfo.InvariantCulture) +
                " AND (ToAccount LIKE '" +
                FinancialSummaryService.PartnerWithdrawalAccountPrefix + "%' " +
                "OR Id IN (SELECT TreasuryTransactionId FROM PartnerCurrentEntries " +
                "WHERE Kind = " +
                ((int)PartnerCurrentEntryKind.Withdrawal).ToString(CultureInfo.InvariantCulture) +
                " AND TreasuryTransactionId IS NOT NULL))))";
            string label = income
                ? "إجمالي إيرادات هذا الشهر (حركات الخزينة)"
                : "إجمالي المصروفات التشغيلية هذا الشهر (حركات الخزينة، بلا شخصي/مسحوبات شركاء)";
            return $"SELECT ROUND(COALESCE(SUM(CAST(Amount AS REAL)),0),2) AS \"{label}\" " +
                   "FROM TreasuryTransactions " +
                   "WHERE strftime('%Y-%m', Date) = strftime('%Y-%m','now','localtime') " +
                   $"AND Type IN ({types}){nonOperating}";
        }

        internal static string ClientsFirstMovementThisMonthSql =>
            "SELECT COUNT(*) AS \"عملاء أول حركة مسجلة لهم هذا الشهر (لا تاريخ إنشاء للعميل)\" " +
            "FROM (SELECT ClientId, MIN(date(Date)) AS FirstDate FROM Transactions " +
            "WHERE ClientId IS NOT NULL GROUP BY ClientId) " +
            "WHERE strftime('%Y-%m', FirstDate) = strftime('%Y-%m','now','localtime')";

        /// <summary>SQL السؤال الجاهز إن وُجد — للاختبار والواجهة.</summary>
        internal static string? ReadySqlFor(string? question) =>
            question != null && ReadyQuestions.TryGetValue(NormalizeQ(question), out var sql)
                ? sql : null;

        /// <summary>كل الأسئلة الجاهزة بمفاتيحها المطبّعة — للاختبار.</summary>
        internal static IReadOnlyDictionary<string, string> ReadyQuestionSql => ReadyQuestions;

        /// <summary>
        /// رسالة خطأ عربية موحدة لتنفيذ سؤال جاهز: التفاصيل
        /// التقنية (إنجليزية SQLite) للسجل فقط لا للمستخدم.
        /// </summary>
        internal const string ReadyQuestionErrorMessage =
            "تعذّر تنفيذ هذا السؤال الجاهز على قاعدة البيانات الآن. " +
            "ما تفعل: حدّث الشاشة وحاول مرة أخرى، وإن تكرر الخطأ أعد تشغيل البرنامج.";

        // الأسئلة الجاهزة مع SQL ثابت
        private static readonly Dictionary<string, string> ReadyQuestions = BuildReadyQuestions();

        private static Dictionary<string, string> BuildReadyQuestions()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Add(string sql, params string[] qs) { foreach (var q in qs) d[NormalizeQ(q)] = sql; }

            Add(AccountBalanceSql("رصيد الكاش",
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.CashAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.CashAccount)}"),
                "كم رصيد الكاش", "رصيد الكاش", "كم رصيد كاش", "ما رصيد كاش", "رصيد كاش");
            // البنك حسابه الرسمي «حساب بنكي» وحده — «بنك» و«رصيد
            // البنك» أسماء غير رسمية لا تُجمع في رصيده.
            Add(AccountBalanceSql("رصيد الحساب البنكي",
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.BankAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.BankAccount)}"),
                "كم رصيد البنك", "رصيد البنك", "ما رصيد البنك", "رصيد البنك");
            Add(AccountBalanceSql("رصيد المحفظة",
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.WalletAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.WalletAccount)}"),
                "كم رصيد المحفظة", "رصيد المحفظة", "ما رصيد المحفظة");
            Add(AccountBalanceSql("رصيد العهد لدى الأفراد",
                    $"ToAccount LIKE '%{TreasuryBalanceService.CustodyMarker}%'",
                    $"FromAccount LIKE '%{TreasuryBalanceService.CustodyMarker}%'"),
                "كم رصيد العهدة", "رصيد العهدة", "ما رصيد العهدة");

            Add(TotalTreasurySql, "كم في الخزينة الآن", "كم في الخزينة", "رصيد الخزينة", "كم رصيد الخزينة");
            Add(AllAccountsSql, "ارصدة الخزينة", "أرصدة الخزينة", "ارصدة الحسابات", "كم ارصدة الخزينة");

            Add(FlowSql("وارد اليوم", true,  "date('now','localtime')"),
                "هل دخلت فلوس اليوم", "كم دخل اليوم", "وارد اليوم", "في فلوس دخلت اليوم");
            Add(FlowSql("منصرف اليوم", false, "date('now','localtime')"),
                "هل خرجت فلوس اليوم", "كم خرج اليوم", "منصرف اليوم", "في فلوس خرجت اليوم");
            Add(FlowSql("وارد امس", true,  "date('now','localtime','-1 day')"),
                "في فلوس دخلت بالامس", "كم دخل امس", "وارد امس");
            Add(FlowSql("منصرف امس", false, "date('now','localtime','-1 day')"),
                "في فلوس خرجت بالامس", "كم خرج امس", "منصرف امس");

            // أسئلة العدّ والأزرار السريعة: جداول حقيقية فقط
            // (SuppliersOrContractors لا Suppliers، وعقود
            // Professional*/NewContracts لا Contracts، ومشاريع
            // SiteProjects بحالة «قيد التنفيذ» لا Projects/«نشط»).
            Add("SELECT COUNT(*) AS \"عدد العملاء\" FROM Clients", "كم عدد العملاء", "عدد العملاء");
            Add("SELECT COUNT(*) AS \"عدد الموظفين النشطين\" FROM Employees WHERE Status IN (0, 1)",
                "كم عدد الموظفين", "عدد الموظفين النشطين", "كم عدد الموظفين في المكتب");
            Add("SELECT COUNT(*) AS \"عدد الموردين\" FROM SuppliersOrContractors",
                "كم عدد الموردين", "عدد الموردين");
            Add(ContractsCountSql, "كم عدد العقود", "عدد العقود");
            Add("SELECT COUNT(*) AS \"المشاريع قيد التنفيذ\" FROM SiteProjects " +
                "WHERE Status = 'قيد التنفيذ'",
                "كم عدد المشاريع النشطة", "عدد المشاريع النشطة",
                "كم عدد المشاريع النشطة حالياً", "كم عدد المشاريع قيد التنفيذ");

            // أزرار الأسئلة السريعة في الواجهة — كل زر له SQL جاهز
            // بتعريف الشاشات نفسها، لا يذهب للنموذج ليخمّن جدولًا.
            Add(ClientReceivablesSql, "كم رصيد العملاء", "رصيد العملاء",
                "كم مستحقات العملاء", "مستحقات العملاء");
            Add(SuppliersDueSql, "من هم الموردين الذين لهم حسابات مدينة",
                "من هم الموردين المدينين", "الموردين المدينين",
                "من هم الموردون المستحق لهم");
            Add(ContractsExpiringSql, "كم العقد المنتهية في الـ 3 أشهر القادمة",
                "كم العقد المنتهية", "العقود المنتهية قريباً",
                "العقود المنتهية في 3 أشهر القادمة");
            Add(MonthFlowSql(income: true), "ما إجمالي الإيرادات هذا الشهر",
                "إجمالي الإيرادات هذا الشهر", "إيرادات هذا الشهر");
            Add(MonthFlowSql(income: false), "ما إجمالي المصاريف هذا الشهر",
                "إجمالي المصاريف هذا الشهر", "مصاريف هذا الشهر",
                "ما إجمالي المصروفات هذا الشهر");
            // لا تاريخ إنشاء للعميل في Clients (UpdatedAtUtc للمزامنة
            // فقط) فلا «عملاء جدد» صادقة؛ السؤال الجاهز بأول حركة
            // مسجلة للعميل في الشهر ومسمّى بذلك صراحة.
            Add(ClientsFirstMovementThisMonthSql,
                "كم عدد العملاء الجدد هذا الشهر", "كم عدد العملاء الجدد",
                "عملاء بدأت حركتهم هذا الشهر");
            return d;
        }

        public Task<(string answer, DataTable? table, string? sql, string? extractedJson)> AskAsync(string question, List<string>? imagePaths = null)
        {
            var attachments = imagePaths?
                .Where(p => !string.IsNullOrEmpty(p))
                .Select(p => new AiAttachment
                {
                    FilePath = p,
                    FileName = Path.GetFileName(p),
                    MimeType = GetMimeType(p),
                    IsImage = true
                }).ToList();
            return AskAsync(question, attachments, null, null);
        }

        /// <summary>
        /// السؤال مع مرفقات: الصور وPDF تُرسل inline_data لرؤية Gemini،
        /// وattachmentTextContext نص مستخرج محليًا من Excel/Word/نص.
        /// onPartialAnswer يستقبل الإجابة تدريجيًا (streaming) في مسارات المحادثة،
        /// وonStage رسائل مرحلية حقيقية (بناء الاستعلام/تنفيذه/الصياغة/إعادة المحاولة).
        /// للسؤال كله مهلة إجمالية واحدة (AiSpeedPolicy.OverallDeadline)
        /// تشمل توليد SQL وتصحيحه والصياغة معًا.
        /// </summary>
        public async Task<(string answer, DataTable? table, string? sql, string? extractedJson)> AskAsync(
            string question,
            List<AiAttachment>? attachments,
            string? attachmentTextContext,
            Action<string>? onPartialAnswer,
            Action<string>? onStage = null)
        {
            bool hasAttachments = (attachments?.Count > 0) || !string.IsNullOrWhiteSpace(attachmentTextContext);
            if (!_hasKey)
                return ("لم يتم العثور على مفتاح Gemini. أضف المفتاح من نافذة إعدادات الذكاء الاصطناعي (AI) داخل البرنامج.", null, null, null);

            _cancellationTokenSource = new CancellationTokenSource();
            using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(
                _cancellationTokenSource.Token);
            deadlineCts.CancelAfter(AiSpeedPolicy.OverallDeadline);
            var ctx = new AiCallContext
            {
                UserToken = _cancellationTokenSource.Token,
                DeadlineToken = deadlineCts.Token,
                DeadlineUtc = DateTimeOffset.UtcNow + AiSpeedPolicy.OverallDeadline,
                OnStage = onStage
            };

            try
            {
                // فحص الأسئلة الجاهزة (أسرع وأكثر دقة)
                if (!hasAttachments && ReadyQuestions.TryGetValue(NormalizeQ(question), out var readySql))
                {
                    string? readyDbError = null;
                    DataTable? readyTable = null;

                    if (IsSafeSelect(readySql, out var reason))
                    {
                        ctx.Stage(AiSpeedPolicy.StageRunningQuery);
                        (_, readyDbError, readyTable) = await RunQueryAsync(readySql, question);
                    }
                    else
                    {
                        readyDbError = reason;
                    }

                    if (readyDbError != null)
                    {
                        LogError($"Ready question failed: {question} | {readyDbError}");
                        return (ReadyQuestionErrorMessage, null, null, null);
                    }

                    // صياغة الإجابة محلياً للنتائج البسيطة
                    var readyAnswer = FormatLocalAnswer(readyTable, question);
                    _history.Add((question, readyAnswer));
                    return (readyAnswer, readyTable, readySql, null);
                }

                // فحص الـ Cache المحلي: صلاحية الأسئلة المالية
                // والعدد والفترة النسبية دقيقتان ومفتاحها بالتاريخ
                // — كلها في AIOptimizationService مصدرًا واحدًا.
                if (!hasAttachments)
                {
                    if (_optimizationService.TryGetFromCache(question, out var cacheEntry))
                    {
                        if (AiSensitiveDataGuard.SqlMayExposePayroll(
                                     cacheEntry.Sql, PermissionService.CurrentRole))
                        {
                            // إجابة مخزنة من جلسة مدير قد تحمل رواتب
                            // الموظفين: لا تُخدم لغير المدير أبدًا،
                            // ويُعاد تنفيذ السؤال بحراس دوره
                        }
                        else
                        {
                            var cachedTable = cacheEntry.TableData != null ? _optimizationService.DeserializeTable(cacheEntry.TableData) : null;
                            // نتائج مخزنة قبل حارس البيانات الحساسة تُنقّى قبل العرض
                            cachedTable = AiSensitiveDataGuard.SanitizeTable(
                                cachedTable, PermissionService.CurrentRole);
                            return (AiSensitiveDataGuard.SanitizeResultText(
                                cacheEntry.Answer, PermissionService.CurrentRole),
                                cachedTable, cacheEntry.Sql, null);
                        }
                    }
                }

                // فحص المحادثات الصغيرة لتجنب طلب SQL غير ضروري
                if (!hasAttachments && IsSmallTalk(question))
                {
                    ctx.Stage(AiSpeedPolicy.StageChatting);
                    var chatPrompt = BuildChatPrompt(question, includeExtraction: false);
                    var response = await CallGeminiAsync(chatPrompt, 0.5, ctx, null,
                        AiSpeedPolicy.AnswerModel, sqlMode: false, onPartialAnswer);
                    if (response.error != null) return (response.error, null, null, null);

                    // إضافة إلى الـ Cache المحسن
                    _optimizationService.AddToCache(question, response.text ?? "");
                    _history.Add((question, response.text ?? ""));

                    return (response.text ?? "", null, null, null);
                }

                // نص المرفقات المستخرج محليًا (Excel/Word/نص) — الصور وPDF تذهب لرؤية Gemini مباشرة
                string extractedText = attachmentTextContext ?? string.Empty;

                bool schemaCached = _schemaCache != null
                    && _schemaCacheCanSeePayroll == AiSensitiveDataGuard
                        .CanSeeEmployeePayroll(PermissionService.CurrentRole);
                if (!schemaCached) ctx.Stage(AiSpeedPolicy.StagePreparingSchema);
                var schema = await GetSchemaAsync();
                var relevantSchema = AiSpeedPolicy.SelectSchema(schema, question);
                var sqlPrompt = BuildSqlPrompt(relevantSchema, question);

                if (!string.IsNullOrEmpty(extractedText))
                {
                    sqlPrompt += $"\n\nمحتوى المرفقات المستخرج:\n{extractedText}";
                }
                if (hasAttachments)
                {
                    sqlPrompt += "\n\nملحوظة: توجد مرفقات (صور/مستندات) مع الرسالة. إن كان السؤال عن محتوى المرفقات نفسه وليس عن قاعدة البيانات، أجب بـ NO_SQL فقط.";
                }

                ctx.Stage(AiSpeedPolicy.StageBuildingQuery);
                var first = await CallGeminiAsync(sqlPrompt, 0.0, ctx, attachments,
                    AiSpeedPolicy.SqlModel, sqlMode: true);
                if (first.error != null) return (first.error, null, null, null);

                var sql = CleanSql(first.text ?? string.Empty);
                string answer = string.Empty;
                DataTable? table = null;
                string? extractedJson = null;

                if (sql.Equals("NO_SQL", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Stage(AiSpeedPolicy.StageChatting);
                    var chatPrompt = BuildChatPrompt(question, includeExtraction: hasAttachments);
                    if (!string.IsNullOrEmpty(extractedText))
                    {
                        chatPrompt += $"\n\nمحتوى المرفقات المستخرج:\n{extractedText}";
                    }
                    // محادثة بمرفقات واستخراج بيانات على Flash الكامل
                    // لدقة الرؤية، والمحادثة النصية على Lite الأسرع
                    var chat = await CallGeminiAsync(chatPrompt, 0.5, ctx, attachments,
                        hasAttachments ? AiSpeedPolicy.SqlModel : AiSpeedPolicy.AnswerModel,
                        sqlMode: false, onPartialAnswer);
                    if (chat.error != null) return (chat.error, null, null, null);
                    answer = chat.text ?? string.Empty;

                    // محاولة استخراج JSON من الرد
                    extractedJson = ExtractJsonFromText(answer);
                }
                else
                {
                    string? data = null, dbError = null;

                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        if (!IsSafeSelect(sql, out var reason))
                        {
                            dbError = reason;
                        }
                        else
                        {
                            ctx.Stage(AiSpeedPolicy.StageRunningQuery);
                            (data, dbError, table) = await RunQueryAsync(sql);
                            LogError($"SQL attempt {attempt + 1}: {sql}" + (dbError != null ? $" | ERROR: {dbError}" : ""));
                            if (dbError == null) break;
                        }

                        if (attempt == 0)
                        {
                            if (ctx.DeadlineExceeded)
                                return (AiSpeedPolicy.TimeoutMessage, null, null, null);
                            ctx.Stage(AiSpeedPolicy.StageFixingQuery);
                            // طلب التصحيح مضغوط: المخطط ذو الصلة والسؤال
                            // والخطأ فقط، بلا إعادة إرسال السياق كله
                            var fixPrompt =
                                $"Database schema:\n{relevantSchema}\n\n" +
                                $"User question (in Arabic): {question}\n\n" +
                                $"Your previous query failed.\nQuery: {sql}\nError: {dbError}\n" +
                                "Return a corrected single read-only SELECT query only, or NO_SQL.";
                            var fix = await CallGeminiAsync(fixPrompt, 0.0, ctx, attachments,
                                AiSpeedPolicy.SqlModel, sqlMode: true);
                            if (fix.error != null) return (fix.error, null, null, null);
                            sql = CleanSql(fix.text ?? string.Empty);
                            if (sql.Equals("NO_SQL", StringComparison.OrdinalIgnoreCase))
                            {
                                dbError = "no sql";
                                break;
                            }
                        }
                    }

                    if (dbError != null)
                        return ("لم أستطع تحويل سؤالك إلى استعلام صحيح على قاعدة البيانات. حاول صياغته بشكل أوضح.", null, null, null);

                    // لا طلب صياغة ثانٍ في الحالة العادية: الجدول
                    // معروض أصلًا وسطر محلي يكفي. الصياغة بالنموذج
                    // لتحليل صريح فقط، وفشلها أو تجاوزها المهلة لا
                    // يخفي نتيجة جاهزة — نرجع للسطر المحلي.
                    answer = AiSpeedPolicy.LocalAnswer(table,
                        ContainsFinancialKeywords(question),
                        possiblyTruncated: table != null && table.Rows.Count >= MaxRows);
                    if (AiSpeedPolicy.NeedsAiPhrasing(question, table)
                        && !ctx.DeadlineExceeded)
                    {
                        ctx.Stage(AiSpeedPolicy.StagePhrasing);
                        var final = await CallGeminiAsync(
                            BuildAnswerPrompt(question, sql, data ?? string.Empty),
                            0.2, ctx, null, AiSpeedPolicy.AnswerModel,
                            sqlMode: false, onPartialAnswer);
                        if (final.error == null
                            && !string.IsNullOrWhiteSpace(final.text))
                        {
                            answer = final.text;
                        }
                        else
                        {
                            LogError("Answer phrasing fell back to local summary: "
                                + (final.error ?? "empty"));
                        }
                    }
                }

                // استخدام Context Window ذكي (آخر 10 رسائل فقط)
                var smartContext = _optimizationService.BuildSmartContext(_history);
                _history.Clear();
                _history.AddRange(smartContext);

                // إضافة إلى الـ Cache المحسن (فقط إذا لم تكن هناك صور)
                if (!hasAttachments)
                {
                    _optimizationService.AddToCache(question, answer, table, sql);
                }

                _history.Add((question, answer));
                return (answer, table, sql, extractedJson);
            }
            catch (OperationCanceledException) when (ctx.UserToken.IsCancellationRequested)
            {
                return (AiSpeedPolicy.CancelledMessage, null, null, null);
            }
            catch (OperationCanceledException) when (ctx.DeadlineExceeded)
            {
                return (AiSpeedPolicy.TimeoutMessage, null, null, null);
            }
            catch (Exception ex)
            {
                LogError(ex.ToString());
                return ("حدث خطأ أثناء معالجة طلبك. التفاصيل محفوظة في ملف السجل.", null, null, null);
            }
        }

        public void CancelRequest()
        {
            try { _cancellationTokenSource?.Cancel(); }
            catch (ObjectDisposedException) { /* انتهى الطلب بالفعل */ }
        }

        public bool IsConnected => _hasKey;

        private string BuildSystemInstruction()
        {
            // القواعد هنا مرة واحدة فقط — لا تُكرر في نص الطلب
            return @"You are an expert SQLite analyst for an Egyptian engineering accounting system.
- If the question can be answered from the database, reply with ONE read-only SQLite SELECT query and nothing else (no explanation, no markdown fences).
- Use only tables and columns in the schema provided. Quote identifiers with double quotes.
- Money/decimal and date columns may be stored as TEXT: use CAST(column AS REAL) when sorting, comparing, or summing.
- For 'biggest/top/highest' use ORDER BY ... DESC LIMIT. Never return more than 100 rows.
- Prefer readable names (JOIN) over bare IDs.
- Sensitive credential and national-identity columns are unavailable and must never be requested; reply NO_SQL for such requests.
- If the message is a greeting, general chat, or cannot be answered from the data, reply with exactly: NO_SQL
- For Arabic names use LIKE with wildcards when searching text fields.";
        }

        private string BuildSqlPrompt(string relevantSchema, string question)
        {
            // سياق مقلص: ملاحظات وأمثلة وسجل حسب موضوع السؤال فقط
            var notes = AiSpeedPolicy.SelectBusinessNotes(BusinessNotes, question);
            var learned = GetRelevantExamples(question);
            var fewShot = AiSpeedPolicy.SelectFewShotExamples(
                AiAccountingNotes.FewShotExamples, question);
            // الأمثلة المولّدة من الثوابت نفسها (AiAccountingNotes)
            // تُلحق دائمًا حتى لو وُجدت أمثلة متعلمة: مثال متعلم
            // قديم بصيغة رصيد متقادمة لا يجوز أن يحل محل التعريف
            // الحالي أو يناقضه؛ عند التعارض المولّدة هي المرجع.
            var examples = string.IsNullOrWhiteSpace(learned)
                ? fewShot
                : $"Learned examples:\n{learned}\n" +
                  $"Authoritative accounting examples (override any conflicting learned example above):\n{fewShot}";
            var history = AiSpeedPolicy.FormatHistory(_history, question);

            var sb = new StringBuilder();
            sb.AppendLine("Business context: " + notes);
            sb.AppendLine();
            sb.AppendLine("Database schema (SQLite tables and columns):");
            sb.AppendLine(relevantSchema);
            if (history.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Recent conversation:");
                sb.AppendLine(history);
            }
            sb.AppendLine();
            sb.AppendLine(examples);
            sb.AppendLine();
            sb.AppendLine("User question (in Arabic): " + question);
            sb.Append("Reply with one SELECT query only, or exactly NO_SQL.");
            return sb.ToString();
        }

        private string BuildAnswerPrompt(string question, string sql, string data)
        {
            return $@"أنت مساعد ذكي متخصص لنظام محاسبة هندسي مصري. حلّل نتيجة الاستعلام التالية إجابةً عن سؤال المستخدم.

السؤال: {question}

النتيجة:
{AiSpeedPolicy.CapDataForPrompt(data)}

التعليمات:
- اعتمد على أرقام النتيجة فقط ولا تخترع بيانات غير موجودة فيها، وإن لم تكفِ للإجابة قل ذلك صراحة.
- أجب بالعربية الفصحى البسيطة باختصار، بنص عادي بدون Markdown، والأرقام المالية مع «ج.م».";
        }

        private string BuildChatPrompt(string question, bool includeExtraction)
        {
            var sb = new StringBuilder();
            sb.AppendLine("أنت مساعد ذكي متخصص لنظام محاسبة هندسي مصري. أجب بالعربية الفصحى البسيطة باختصار ووضوح، بنص عادي بدون Markdown، ولا تكتب استعلامات SQL.");
            // المحادثة الصغيرة لا تحمل ملاحظات المحاسبة كلها؛
            // ما يخص موضوع السؤال فقط عند الحاجة
            if (!IsSmallTalk(question))
                sb.AppendLine(AiSpeedPolicy.SelectBusinessNotes(BusinessNotes, question));
            var history = AiSpeedPolicy.FormatHistory(_history, question);
            if (history.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("المحادثة السابقة:");
                sb.AppendLine(history);
            }
            sb.AppendLine();
            sb.AppendLine("رسالة المستخدم: " + question);
            if (includeExtraction)
            {
                sb.AppendLine(@"
إذا كانت المرفقات تحتوي على مستندات مثل محضر استلام أو كارت وصف أو بطاقة، استخرج البيانات التالية بصيغة JSON فقط بعد إجابتك:
{
  ""اسم_العميل"": """",
  ""رقم_العميل"": """",
  ""العنوان"": """",
  ""رقم_الهاتف"": """",
  ""رقم_البطاقة"": """"
}");
            }
            return sb.ToString();
        }

        private async Task<string> GetSchemaAsync()
        {
            bool canSeePayroll = AiSensitiveDataGuard.CanSeeEmployeePayroll(
                PermissionService.CurrentRole);
            if (_schemaCache != null && _schemaCacheCanSeePayroll == canSeePayroll)
                return _schemaCache;

            using var ctx = new AppDbContext();
            var conn = ctx.Database.GetDbConnection();
            await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"SELECT m.name, p.name, p.type
                                FROM sqlite_master m, pragma_table_info(m.name) p
                                WHERE m.type='table' AND m.name NOT LIKE 'sqlite_%' AND m.name NOT LIKE '\_\_EF%' ESCAPE '\'
                                ORDER BY m.name, p.cid";
            var tables = new Dictionary<string, List<string>>();
            using (var r = await cmd.ExecuteReaderAsync())
                while (await r.ReadAsync())
                {
                    var t = r.GetString(0);
                    if (ExcludedTables.Contains(t, StringComparer.OrdinalIgnoreCase)) continue;
                    // أعمدة كلمات المرور/الرقم القومي لا تظهر في المخطط أصلاً،
                    // وأعمدة الرواتب/البنكية لا تظهر لغير المدير
                    if (AiSensitiveDataGuard.IsSensitiveColumnForRole(
                            r.GetString(1), PermissionService.CurrentRole)) continue;
                    if (!tables.TryGetValue(t, out var cols)) tables[t] = cols = new List<string>();
                    cols.Add($"{r.GetString(1)} {r.GetString(2)}");
                }

            _schemaCache = string.Join("\n", tables.Select(kv => $"{kv.Key}({string.Join(", ", kv.Value)})"));
            _schemaCacheCanSeePayroll = canSeePayroll;
            return _schemaCache;
        }

        private async Task<(string data, string? error, DataTable? table)> RunQueryAsync(string sql, string question = "")
        {
            try
            {
                using var ctx = new AppDbContext();
                var connection = ctx.Database.GetDbConnection();
                await connection.OpenAsync();

                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.CommandTimeout = 15;

                using var reader = await command.ExecuteReaderAsync();

                // حارس النتائج: أعمدة حساسة (مثلاً من SELECT *) تُحذف قبل
                // بناء الجدول أو النص المرسل للنموذج.
                var keptIndexes = Enumerable.Range(0, reader.FieldCount)
                    .Where(i => !AiSensitiveDataGuard.IsSensitiveColumnForRole(
                        reader.GetName(i), PermissionService.CurrentRole))
                    .ToList();

                var table = new DataTable();
                foreach (int i in keptIndexes)
                {
                    table.Columns.Add(reader.GetName(i));
                }

                var sb = new StringBuilder();
                var headers = keptIndexes.Select(i => reader.GetName(i)).ToList();
                sb.AppendLine(string.Join(" | ", headers));

                int rows = 0;
                while (await reader.ReadAsync())
                {
                    if (rows >= MaxRows)
                    {
                        sb.AppendLine("... (تم اقتطاع باقي النتائج)");
                        break;
                    }

                    var row = table.NewRow();
                    var values = new List<string>();
                    for (int k = 0; k < keptIndexes.Count; k++)
                    {
                        int i = keptIndexes[k];
                        var value = reader.IsDBNull(i) ? "NULL" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture);
                        values.Add(value);
                        row[k] = FormatValue(value, question);
                    }
                    table.Rows.Add(row);
                    sb.AppendLine(string.Join(" | ", values));
                    rows++;
                }

                if (rows == 0) return ("(لا توجد نتائج)", null, table);
                return (sb.ToString(), null, table);
            }
            catch (Exception ex)
            {
                return (null!, ex.Message, null);
            }
        }

        private static string FormatValue(string value, string question)
        {
            if (value == "NULL") return value;

            var isFinancial = ContainsFinancialKeywords(question);

            // الأعداد الصحيحة والأكواد زي ما هي
            if (value.Contains('.') && decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var d))
                return d.ToString("N2", CultureInfo.InvariantCulture) + (isFinancial ? " ج.م" : "");

            return value;
        }

        private static string CleanSql(string raw)
        {
            var s = (raw ?? "").Trim();
            s = Regex.Replace(s, @"^```(?:sql)?\s*", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*```$", "");
            return s.Trim().TrimEnd(';').Trim();
        }

        private static bool IsSafeSelect(string sql, out string reason)
        {
            reason = null;

            if (string.IsNullOrWhiteSpace(sql) || !Regex.IsMatch(sql, @"^\s*(SELECT|WITH)\b", RegexOptions.IgnoreCase))
            {
                reason = "الاستعلام يجب أن يبدأ بـ SELECT أو WITH.";
                return false;
            }
            if (sql.Contains(";"))
            {
                reason = "يُسمح باستعلام واحد فقط بلا فواصل منقوطة.";
                return false;
            }
            if (Regex.IsMatch(sql, @"\b(INSERT|UPDATE|DELETE|DROP|ALTER|CREATE|ATTACH|DETACH|PRAGMA|VACUUM|REINDEX)\b", RegexOptions.IgnoreCase))
            {
                reason = "يُسمح بالاستعلامات للقراءة فقط.";
                return false;
            }

            // منع الاستعلام من جداول حساسة فعلياً
            foreach (var table in SensitiveTables)
            {
                if (Regex.IsMatch(sql, $@"\b{table}\b", RegexOptions.IgnoreCase))
                {
                    reason = $"الوصول إلى جدول '{table}' غير مسموح من المساعد.";
                    return false;
                }
            }

            // أعمدة كلمات المرور/الرقم القومي وبنية القاعدة الداخلية محظورة
            // حتى لو طُلبت صراحة أو باسم مستعار أو داخل دالة،
            // ورواتب الموظفين وبنكيتهم محظورة لغير المدير.
            if (AiSensitiveDataGuard.SqlReferencesSensitiveForRole(
                    sql, PermissionService.CurrentRole, out var sensitiveReason))
            {
                reason = sensitiveReason;
                return false;
            }

            return true;
        }

        /// <summary>
        /// طبقة إعادة المحاولة الوحيدة: محاولتان كحد أقصى على نموذج
        /// مثبت (AiSpeedPolicy)، للأخطاء العابرة فقط، وكلها داخل
        /// مهلة السؤال الإجمالية. البثّ محاولة أولى عند وجود
        /// onPartialAnswer وفشله قبل أي نص يجعل المحاولة الثانية
        /// طلبًا عاديًا — لا بثّ ثم طلب عادي ثم إعادة فوقهما.
        /// </summary>
        private async Task<(string? text, string? error)> CallGeminiAsync(
            string prompt, double temperature, AiCallContext ctx,
            List<AiAttachment>? attachments, string model, bool sqlMode,
            Action<string>? onPartialAnswer = null)
        {
            var json = await BuildRequestJsonAsync(prompt, temperature, ctx, attachments, sqlMode);
            if (json == null)
                return (null, ctx.UserToken.IsCancellationRequested
                    ? AiSpeedPolicy.CancelledMessage : AiSpeedPolicy.TimeoutMessage);

            string currentModel = model;
            string lastError = AiSpeedPolicy.SlowServiceMessage;

            for (int attempt = 0; attempt < AiSpeedPolicy.MaxAttemptsPerCall; attempt++)
            {
                if (ctx.UserToken.IsCancellationRequested)
                    return (null, AiSpeedPolicy.CancelledMessage);
                if (ctx.DeadlineExceeded || ctx.Remaining <= TimeSpan.Zero)
                    return (null, AiSpeedPolicy.TimeoutMessage);

                var result = onPartialAnswer != null && attempt == 0
                    ? await TryStreamAsync(currentModel, json, ctx, onPartialAnswer)
                    : await SendGenerateContentAsync(currentModel, json, ctx);

                if (result.text != null)
                    return (result.text, null);
                if (result.error != null && !result.transient)
                    return (null, result.error);
                lastError = result.error ?? lastError;

                if (!AiSpeedPolicy.ShouldRetry(attempt, result.statusCode, ctx.Remaining))
                    break;

                if (result.statusCode == 404)
                    currentModel = AiSpeedPolicy.AlternateModel(currentModel);
                ctx.Stage(AiSpeedPolicy.StageRetrying);
                try
                {
                    await Task.Delay(
                        AiSpeedPolicy.RetryDelay(result.statusCode, result.retryAfter),
                        ctx.DeadlineToken);
                }
                catch (OperationCanceledException)
                {
                    return (null, ctx.UserToken.IsCancellationRequested
                        ? AiSpeedPolicy.CancelledMessage
                        : AiSpeedPolicy.TimeoutMessage);
                }
            }

            if (ctx.UserToken.IsCancellationRequested)
                return (null, AiSpeedPolicy.CancelledMessage);
            if (ctx.DeadlineExceeded)
                return (null, AiSpeedPolicy.TimeoutMessage);
            return (null, lastError);
        }

        private sealed class GeminiAttemptResult
        {
            public string? text;
            public string? error;
            public int? statusCode;
            public bool transient;
            public TimeSpan? retryAfter;
        }

        private static GeminiAttemptResult AttemptError(string error,
            int? statusCode = null, bool transient = true, TimeSpan? retryAfter = null) =>
            new GeminiAttemptResult
            {
                error = error,
                statusCode = statusCode,
                transient = transient,
                retryAfter = retryAfter
            };

        /// <summary>بناء جسم الطلب مرة واحدة وإعادة استخدامه في المحاولة الثانية.</summary>
        private async Task<string?> BuildRequestJsonAsync(string prompt, double temperature,
            AiCallContext ctx, List<AiAttachment>? attachments, bool sqlMode)
        {
            var messageParts = new List<object> { new { text = prompt } };

            // المرفقات البصرية: صور وPDF تذهب inline_data لرؤية Gemini.
            // الصور الكبيرة تُصغَّر قبل الإرسال (سرعة + تكلفة) مع بقاء النص مقروءًا.
            if (attachments != null)
            {
                foreach (var att in attachments.Where(a => a.IsImage || a.IsPdf))
                {
                    if (string.IsNullOrEmpty(att.FilePath) || !File.Exists(att.FilePath)) continue;
                    try
                    {
                        var bytes = await File.ReadAllBytesAsync(att.FilePath, ctx.DeadlineToken);
                        var mime = att.IsPdf ? "application/pdf" : att.MimeType;
                        if (att.IsImage && bytes.Length > 400_000)
                        {
                            var compressed = await _optimizationService.CompressImageAsync(bytes, 1600, 82);
                            if (compressed.Length < bytes.Length)
                            {
                                bytes = compressed;
                                mime = "image/jpeg";
                            }
                        }
                        messageParts.Add(new
                        {
                            inline_data = new
                            {
                                mime_type = mime,
                                data = Convert.ToBase64String(bytes)
                            }
                        });
                    }
                    catch (OperationCanceledException) { return null; }
                    catch (Exception ex)
                    {
                        LogError($"Error loading attachment {att.FileName}: {ex.Message}");
                    }
                }
            }

            var requestBody = new
            {
                systemInstruction = sqlMode ? new { parts = new[] { new { text = BuildSystemInstruction() } } } : null,
                contents = new[] { new { parts = messageParts.ToArray() } },
                generationConfig = new { temperature, thinkingConfig = new { thinkingBudget = 0 } }
            };
            return JsonSerializer.Serialize(requestBody);
        }

        private async Task<GeminiAttemptResult> SendGenerateContentAsync(
            string modelName, string json, AiCallContext ctx)
        {
            try
            {
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.DeadlineToken);
                attemptCts.CancelAfter(AiSpeedPolicy.AttemptBudget(ctx.Remaining));
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var request = NewRequest(HttpMethod.Post, $"{BaseUrl}{modelName}:generateContent", content);
                using var response = await _httpClient.SendAsync(request, attemptCts.Token);
                var body = await response.Content.ReadAsStringAsync(attemptCts.Token);

                if (response.IsSuccessStatusCode)
                {
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    var result = JsonSerializer.Deserialize<GeminiResponse>(body, options);
                    var parts = result?.candidates?.FirstOrDefault()?.content?.parts;
                    var text = parts == null ? null : string.Concat(parts.Select(p => p.text));
                    return string.IsNullOrWhiteSpace(text)
                        ? AttemptError("لم أتمكن من الحصول على إجابة. جرّب مرة أخرى.")
                        : new GeminiAttemptResult { text = text.Trim() };
                }

                LogError($"Model={modelName} Status={(int)response.StatusCode} Body={Truncate(body, 500)}");
                int code = (int)response.StatusCode;
                return AttemptError(FriendlyError(response.StatusCode), code,
                    transient: AiSpeedPolicy.IsTransientStatus(code) || code == 404,
                    retryAfter: response.Headers.RetryAfter?.Delta);
            }
            catch (OperationCanceledException) when (ctx.UserToken.IsCancellationRequested)
            {
                return AttemptError(AiSpeedPolicy.CancelledMessage, transient: false);
            }
            catch (OperationCanceledException) when (ctx.DeadlineExceeded)
            {
                return AttemptError(AiSpeedPolicy.TimeoutMessage, transient: false);
            }
            catch (OperationCanceledException)
            {
                // مهلة المحاولة وحدها: خطأ عابر يستحق المحاولة الثانية
                return AttemptError(AiSpeedPolicy.SlowServiceMessage);
            }
            catch (HttpRequestException ex)
            {
                LogError($"HTTP error Model={modelName}: {ex.Message}");
                return AttemptError("تعذر الاتصال بخدمة الذكاء الاصطناعي. تحقق من الإنترنت ثم حاول مرة أخرى.");
            }
        }

        /// <summary>
        /// بثّ الإجابة عبر streamGenerateContent (SSE): كل جزء يصل يُمرَّر فورًا
        /// إلى onPartialAnswer بالنص المتراكم. فشل قبل أي نص خطأ عابر
        /// يجعل المحاولة الثانية طلبًا عاديًا، ونص جزئي وصل فعلًا
        /// يُعتمد كما هو بدل إعادة توليده من الصفر.
        /// </summary>
        private async Task<GeminiAttemptResult> TryStreamAsync(
            string modelName, string json, AiCallContext ctx, Action<string> onPartialAnswer)
        {
            var accumulated = new StringBuilder();
            try
            {
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.DeadlineToken);
                attemptCts.CancelAfter(AiSpeedPolicy.AttemptBudget(ctx.Remaining));
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var request = NewRequest(HttpMethod.Post,
                    $"{BaseUrl}{modelName}:streamGenerateContent?alt=sse", content);
                using var response = await _httpClient.SendAsync(request,
                    HttpCompletionOption.ResponseHeadersRead, attemptCts.Token);

                if (!response.IsSuccessStatusCode)
                {
                    var errBody = await response.Content.ReadAsStringAsync(attemptCts.Token);
                    LogError($"Stream Model={modelName} Status={(int)response.StatusCode} Body={Truncate(errBody, 500)}");
                    int code = (int)response.StatusCode;
                    return AttemptError(FriendlyError(response.StatusCode), code,
                        transient: AiSpeedPolicy.IsTransientStatus(code) || code == 404,
                        retryAfter: response.Headers.RetryAfter?.Delta);
                }

                using var stream = await response.Content.ReadAsStreamAsync(attemptCts.Token);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                string? line;
                while ((line = await reader.ReadLineAsync(attemptCts.Token)) != null)
                {
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    var payload = line.Substring(5).Trim();
                    if (payload.Length == 0 || payload == "[DONE]") continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(payload);
                        if (doc.RootElement.TryGetProperty("candidates", out var cands) &&
                            cands.GetArrayLength() > 0 &&
                            cands[0].TryGetProperty("content", out var contentEl) &&
                            contentEl.TryGetProperty("parts", out var parts))
                        {
                            foreach (var part in parts.EnumerateArray())
                            {
                                if (part.TryGetProperty("text", out var textEl))
                                {
                                    accumulated.Append(textEl.GetString());
                                }
                            }
                            if (accumulated.Length > 0)
                                onPartialAnswer(accumulated.ToString());
                        }
                    }
                    catch (JsonException) { /* جزء غير مكتمل — نتجاهله */ }
                }

                var finalText = accumulated.ToString().Trim();
                return finalText.Length > 0
                    ? new GeminiAttemptResult { text = finalText }
                    : AttemptError("لم أتمكن من الحصول على إجابة. جرّب مرة أخرى.");
            }
            catch (OperationCanceledException) when (ctx.UserToken.IsCancellationRequested)
            {
                return AttemptError(AiSpeedPolicy.CancelledMessage, transient: false);
            }
            catch (OperationCanceledException) when (ctx.DeadlineExceeded)
            {
                var partial = accumulated.ToString().Trim();
                return partial.Length > 0
                    ? new GeminiAttemptResult { text = partial }
                    : AttemptError(AiSpeedPolicy.TimeoutMessage, transient: false);
            }
            catch (Exception ex)
            {
                LogError($"Stream error: {ex.Message}");
                var partial = accumulated.ToString().Trim();
                return partial.Length > 0
                    ? new GeminiAttemptResult { text = partial }
                    : AttemptError(AiSpeedPolicy.SlowServiceMessage);
            }
        }

        private static string Truncate(string value, int max) =>
            value.Length <= max ? value : value.Substring(0, max) + "...";

        /// <summary>استخراج نص صورة برؤية Gemini (بديل OCR المحلي الميت).</summary>
        public async Task<string> ExtractImageTextAsync(string imagePath)
        {
            if (!_hasKey || !File.Exists(imagePath)) return string.Empty;
            _cancellationTokenSource = new CancellationTokenSource();
            using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(
                _cancellationTokenSource.Token);
            deadlineCts.CancelAfter(AiSpeedPolicy.OverallDeadline);
            var ctx = new AiCallContext
            {
                UserToken = _cancellationTokenSource.Token,
                DeadlineToken = deadlineCts.Token,
                DeadlineUtc = DateTimeOffset.UtcNow + AiSpeedPolicy.OverallDeadline
            };
            try
            {
                var attachments = new List<AiAttachment>
                {
                    new AiAttachment
                    {
                        FilePath = imagePath,
                        FileName = Path.GetFileName(imagePath),
                        MimeType = GetMimeType(imagePath),
                        IsImage = true
                    }
                };
                // استخراج نص صورة على Flash الكامل لدقة الرؤية،
                // وبنفس مهلة وطبقة إعادة محاولة السؤال الواحد
                var (text, error) = await CallGeminiAsync(
                    "استخرج كل النص المكتوب في هذه الصورة حرفيًا كما هو، سطرًا بسطر، دون أي شرح أو تعليق. إن لم يوجد نص أجب بـ: لا يوجد نص.",
                    0.0, ctx, attachments, AiSpeedPolicy.SqlModel, sqlMode: false);
                return error == null ? (text ?? string.Empty) : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string FriendlyError(HttpStatusCode status)
        {
            switch ((int)status)
            {
                case 400: return "الطلب غير صالح أو المفتاح غير صحيح. تحقق من المفتاح.";
                case 401:
                case 403: return "المفتاح غير مصرح له باستخدام هذه الخدمة. تحقق من المفتاح وإعداداته.";
                case 404: return "لم يتم العثور على نموذج متاح لحسابك.";
                case 429: return "تم تجاوز حد الاستخدام. انتظر قليلاً ثم حاول مرة أخرى.";
                case 503: return "النموذج مشغول حالياً بسبب الطلب العالي. حاول مرة أخرى بعد قليل.";
                default:
                    return (int)status >= 500
                        ? "خدمة Google غير متاحة مؤقتاً. حاول لاحقاً."
                        : $"حدث خطأ ({(int)status}). التفاصيل محفوظة في ملف السجل.";
            }
        }

        private static void LogError(string message) =>
            // سجل تشخيصي واحد مدوّر (بند 20) بدل ai-errors.log منفصل؛
            // سجل تدقيق كتابة AI يبقى مستقلًا عمدًا.
            RotatingLogService.WriteError("AI", Truncate(message, 2000));

        private static string GetMimeType(string filePath)
        {
            var extension = Path.GetExtension(filePath).ToLowerInvariant();
            return extension switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                ".webp" => "image/webp",
                _ => "image/jpeg"
            };
        }

        private static string? ExtractJsonFromText(string text)
        {
            try
            {
                // البحث عن JSON بين علامات { و }
                var startIdx = text.IndexOf('{');
                var endIdx = text.LastIndexOf('}');

                if (startIdx >= 0 && endIdx > startIdx)
                {
                    var jsonText = text.Substring(startIdx, endIdx - startIdx + 1);
                    return jsonText;
                }
            }
            catch (Exception ex) { App.LogException(ex, "ReadExamplesFile"); }

            return null;
        }

        // ================= كتابة AI: صلاحية ونسخة أمان ومعاملة وتدقيق =================

        /// <summary>
        /// كتابة قاعدة البيانات عبر محادثة الذكاء الاصطناعي محصورة
        /// بالمسؤول والمدير (Admin/Manager) — نفس من يملكون النسخ
        /// والاستعادة والإعدادات في مصفوفة v02.15.01. المحاسب والموظف
        /// والمشاهد يقرأون بالمساعد ولا يكتبون به، وغياب الجلسة مرفوض
        /// هنا صراحة لأن الكتابة إجراء مستخدم مباشر لا مسار داخلي.
        /// </summary>
        internal static bool CanRoleWriteViaAi(UserRole? role)
            => role is UserRole.Admin or UserRole.Manager;

        /// <summary>هل يستطيع المستخدم الحالي تنفيذ كتابة AI؟ (لإظهار/تعطيل زر التنفيذ)</summary>
        public static bool CurrentUserCanWriteViaAi
            => CanRoleWriteViaAi(PermissionService.CurrentRole);

        internal static string AiWriteDeniedMessage(UserRole? role)
            => "كتابة قاعدة البيانات عبر المساعد الذكي محصورة بالمسؤول والمدير فقط" +
               (role.HasValue
                   ? $"، ودورك الحالي ({PermissionService.RoleDisplayName(role)}) لا يملكها. اطلب التنفيذ من المدير أو نفّذ التعديل من شاشة البرنامج المختصة."
                   : "، ويلزم تسجيل الدخول أولًا.");

        /// <summary>مسار سجل تدقيق كتابة AI (JSON Lines بجانب بيانات المساعد).</summary>
        internal static string AiWriteAuditLogPath
            => Path.Combine(AppFolder, "ai-write-audit.log");

        private static readonly object AiWriteAuditLock = new object();

        /// <summary>
        /// إلحاق سطر تدقيق واحد. يرمي عند الفشل عمدًا: المستدعي قبل
        /// التنفيذ يوقف الكتابة إن تعذّر التسجيل، وبعد التنفيذ يحذّر.
        /// لا تُسجَّل أي مفاتيح أو أسرار — SQL كما وافق عليه المدير فقط.
        /// </summary>
        internal static void AppendAiWriteAudit(AiWriteAuditEntry entry)
        {
            Directory.CreateDirectory(AppFolder);
            var line = JsonSerializer.Serialize(entry);
            lock (AiWriteAuditLock)
            {
                File.AppendAllText(AiWriteAuditLogPath,
                    line + Environment.NewLine, Encoding.UTF8);
            }
        }

        /// <summary>
        /// نسخة أمان تلقائية كاملة قبل أي كتابة AI، في مجلد النسخ
        /// الاحتياطي نفسه وببادئة معروفة فتظهر في قائمة النسخ وقابلة
        /// للاستعادة كأي نسخة. تُفحص سلامتها قبل اعتمادها، ويُحتفظ
        /// بأحدث <see cref="AiWriteBackupsToKeep"/> منها فقط.
        /// </summary>
        internal static async Task<(string? path, string? error)> CreateAiWriteSafetyBackupAsync()
        {
            try
            {
                var backupService = new BackupService(null);
                string backupDir = backupService.GetBackupPath();
                Directory.CreateDirectory(backupDir);
                string destination = Path.Combine(backupDir,
                    AiWriteBackupPrefix + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".db");

                // المسار الفعلي قد يلحق .enc عند تفعيل التشفير،
                // والفحص يفك المشفرة مؤقتًا بكلمة السر المحفوظة.
                string? actual = await backupService.CreateDirectBackupWithPathAsync(destination);
                if (actual == null || !File.Exists(actual)
                    || new FileInfo(actual).Length == 0)
                {
                    return (null, "تعذّر إنشاء نسخة الأمان قبل الكتابة. " +
                                  (backupService.LastError ?? string.Empty));
                }
                if (!backupService.ValidateBackupFile(actual, null, out string validationError))
                {
                    return (null, "نسخة الأمان المنشأة لم تجتز فحص السلامة: " + validationError);
                }

                BackupFileStore.CleanupPattern(backupDir, AiWriteBackupPrefix,
                    AiWriteBackupsToKeep);
                return (actual, null);
            }
            catch (Exception ex)
            {
                return (null, "تعذّر إنشاء نسخة الأمان قبل الكتابة: " + ex.Message);
            }
        }

        // دالة لتنفيذ استعلام تعديل/إضافة على قاعدة البيانات.
        // لا تنفيذ إلا بكل الحراس معًا: دور مدير، SQL آمن بشرط غير
        // تافه، سطر تدقيق يُكتب قبل التنفيذ، نسخة أمان سليمة، ومعاملة
        // واحدة تُلغى كاملة إن تجاوزت الصفوف المتأثرة الحد.
        public async Task<(bool success, string? error)> ExecuteNonQueryAsync(string sql)
        {
            if (!_hasKey)
                return (false, "لم يتم العثور على مفتاح Gemini.");

            var user = CurrentUser.LoggedInUser;
            var result = await ExecuteWriteCoreAsync(
                sql,
                user?.Username ?? string.Empty,
                user?.Role,
                async () =>
                {
                    var (path, error) = await CreateAiWriteSafetyBackupAsync();
                    if (path == null)
                        throw new InvalidOperationException(
                            error ?? "تعذّر إنشاء نسخة الأمان قبل الكتابة.");
                    return path;
                },
                () => new SqliteConnection(
                    SqliteConnectionStrings.ForPath(DataMigration.GetDatabasePath())),
                AppendAiWriteAudit);
            return (result.Success, result.Message);
        }

        /// <summary>
        /// قلب تنفيذ كتابة AI القابل للاختبار بقاعدة مؤقتة: لا يلمس
        /// قاعدة حقيقية ولا Drive؛ النسخة والاتصال والتدقيق تُحقن.
        /// ترتيب الحراس مقصود: صلاحية ← سلامة SQL ← تدقيق «بدأ» (شرط
        /// لا يقبل الفشل) ← نسخة أمان سليمة ← معاملة بحد صفوف.
        /// </summary>
        internal static async Task<AiWriteResult> ExecuteWriteCoreAsync(
            string sql,
            string username,
            UserRole? role,
            Func<Task<string?>> createSafetyBackupAsync,
            Func<DbConnection> connectionFactory,
            Action<AiWriteAuditEntry> appendAudit,
            int maxRows = MaxAiWriteRows)
        {
            string operation = FirstSqlKeyword(sql);
            AiWriteAuditEntry Entry(string outcome, int? rows = null,
                string? backup = null, string? detail = null) => new AiWriteAuditEntry
                {
                    Username = username ?? string.Empty,
                    Role = role?.ToString() ?? string.Empty,
                    Operation = operation,
                    Sql = sql ?? string.Empty,
                    Outcome = outcome,
                    RowsAffected = rows,
                    SafetyBackupPath = backup,
                    Detail = detail
                };
            void AuditBestEffort(AiWriteAuditEntry entry)
            {
                try { appendAudit(entry); } catch { /* الرفض/الفشل نفسه هو الرسالة */ }
            }
            AiWriteResult Fail(string message, string? backup = null, int rows = 0)
                => new AiWriteResult
                {
                    Success = false,
                    Message = message,
                    RowsAffected = rows,
                    SafetyBackupPath = backup
                };

            if (!CanRoleWriteViaAi(role))
            {
                string message = AiWriteDeniedMessage(role);
                AuditBestEffort(Entry("Rejected", detail: message));
                return Fail(message);
            }

            if (!IsSafeNonQuery(sql, out string reason))
            {
                AuditBestEffort(Entry("Rejected", detail: reason));
                return Fail(reason);
            }

            // سجل التدقيق شرط قبل التنفيذ لا توثيق بعده: إن تعذّرت
            // كتابته لا تُنفَّذ كتابة بلا أثر.
            try
            {
                appendAudit(Entry("Started"));
            }
            catch (Exception ex)
            {
                return Fail("تعذّرت كتابة سجل تدقيق كتابة الذكاء الاصطناعي، فلم يُنفَّذ شيء: "
                    + ex.Message);
            }

            string? backupPath;
            try
            {
                backupPath = await createSafetyBackupAsync();
            }
            catch (Exception ex)
            {
                AuditBestEffort(Entry("BackupFailed", detail: ex.Message));
                return Fail("تعذّر إنشاء نسخة الأمان قبل الكتابة، فلم يُنفَّذ شيء: "
                    + ex.Message);
            }
            if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath)
                || new FileInfo(backupPath).Length == 0)
            {
                const string message = "تعذّر إنشاء نسخة الأمان السليمة قبل الكتابة، فلم يُنفَّذ شيء.";
                AuditBestEffort(Entry("BackupFailed", backup: backupPath, detail: message));
                return Fail(message);
            }

            try
            {
                using var connection = connectionFactory();
                await connection.OpenAsync();
                using var transaction = connection.BeginTransaction();

                int rowsAffected;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = sql;
                    command.CommandTimeout = 30;
                    rowsAffected = await command.ExecuteNonQueryAsync();
                }

                if (rowsAffected < 0 || rowsAffected > maxRows)
                {
                    transaction.Rollback();
                    string message = rowsAffected < 0
                        ? "تعذّر معرفة عدد الصفوف المتأثرة، فأُلغيت العملية كاملة ولم يتغير شيء."
                        : $"العملية تؤثر في {rowsAffected} صفًا، فوق الحد المسموح لكتابة الذكاء الاصطناعي ({maxRows} صفًا)، فأُلغيت كاملة ولم يتغير شيء. نفّذها على دفعات أصغر بشرط أدق أو من شاشة البرنامج المختصة.";
                    AuditBestEffort(Entry("RolledBack", rowsAffected, backupPath, message));
                    return Fail(message, backupPath, rowsAffected);
                }

                transaction.Commit();

                string message2 = $"تم تنفيذ العملية بنجاح. تأثر {rowsAffected} صفوف. " +
                    $"نسخة الأمان قبل التنفيذ: {Path.GetFileName(backupPath)}";
                try
                {
                    appendAudit(Entry("Committed", rowsAffected, backupPath));
                }
                catch (Exception ex)
                {
                    // التنفيذ تمّ وحُفظ؛ لا نكذب بفشله، لكن غياب سطر
                    // الإتمام يُعلن صراحة (سطر «بدأ» موجود أصلًا).
                    message2 += $"\nتحذير: تعذّرت كتابة سطر إتمام سجل التدقيق: {ex.Message}";
                }

                return new AiWriteResult
                {
                    Success = true,
                    Message = message2,
                    RowsAffected = rowsAffected,
                    SafetyBackupPath = backupPath
                };
            }
            catch (Exception ex)
            {
                // التخلص من المعاملة دون Commit يلغيها في SQLite.
                LogError($"ExecuteNonQuery error: {ex.Message}");
                AuditBestEffort(Entry("Failed", backup: backupPath, detail: ex.Message));
                return Fail($"حدث خطأ ولم تُحفظ أي تغييرات (أُلغيت المعاملة): {ex.Message}",
                    backupPath);
            }
        }

        private static string FirstSqlKeyword(string? sql)
        {
            var match = Regex.Match(sql ?? string.Empty, @"^\s*([A-Za-z]+)");
            return match.Success ? match.Groups[1].Value.ToUpperInvariant() : string.Empty;
        }

        /// <summary>
        /// فحص SQL الكتابة قبل أي تنفيذ. الفحوص البنيوية تجري على نص
        /// مُنقّى (بلا تعليقات وبلا محتوى نصوص حرفية) حتى لا يختبئ
        /// WHERE داخل تعليق أو قيمة، ولا تُرفض قيمة تحتوي فاصلة
        /// منقوطة أو كلمة محظورة. UPDATE/DELETE بلا WHERE علوي أو
        /// بشرط تافه (1=1 وأمثاله أو فرع OR تافه) مرفوضان؛ وحد
        /// الصفوف في المعاملة هو الشبكة الأخيرة لأي شرط واسع آخر.
        /// </summary>
        internal static bool IsSafeNonQuery(string sql, out string reason)
        {
            reason = null;

            if (string.IsNullOrWhiteSpace(sql))
            {
                reason = "الاستعلام فارغ.";
                return false;
            }

            string stripped = StripSqlNoise(sql);

            // السماح بـ INSERT, UPDATE, DELETE
            if (!Regex.IsMatch(stripped, @"^\s*(INSERT|UPDATE|DELETE)\b", RegexOptions.IgnoreCase))
            {
                reason = "يُسمح فقط بعمليات INSERT, UPDATE, DELETE.";
                return false;
            }

            // منع عمليات متعددة (الفاصلة داخل قيمة نصية لا تُحسب)
            if (stripped.Contains(";"))
            {
                reason = "يُسمح بعملية واحدة فقط.";
                return false;
            }

            // منع العمليات الخطرة وبنية القاعدة الداخلية
            if (Regex.IsMatch(stripped, @"\b(DROP|ALTER|CREATE|TRUNCATE|VACUUM|REINDEX|ATTACH|DETACH|PRAGMA)\b", RegexOptions.IgnoreCase))
            {
                reason = "عمليات التعديل على الهيكل غير مسموحة.";
                return false;
            }

            // INSERT OR REPLACE يحذف الصف المتعارض ويعيد إدخاله (خطر
            // حذف متسلسل صامت)؛ الإضافة العادية أو التعديل الصريح فقط.
            if (Regex.IsMatch(stripped, @"^\s*INSERT\s+OR\s+REPLACE\b", RegexOptions.IgnoreCase))
            {
                reason = "عملية INSERT OR REPLACE غير مسموحة من المساعد الذكي.";
                return false;
            }

            // RETURNING يجعل عدد الصفوف المتأثرة غير معروف لحدّ المعاملة
            if (Regex.IsMatch(stripped, @"\bRETURNING\b", RegexOptions.IgnoreCase))
            {
                reason = "عبارة RETURNING غير مسموحة في كتابة المساعد الذكي.";
                return false;
            }

            // منع التعديل على جداول حساسة (نفس قائمة الحظر المستخدمة في مسار القراءة IsSafeSelect)
            foreach (var table in SensitiveTables)
            {
                if (Regex.IsMatch(stripped, $@"\b{table}\b", RegexOptions.IgnoreCase))
                {
                    reason = $"غير مسموح بالتعديل على جدول '{table}'.";
                    return false;
                }
            }

            // جداول أتعاب الإشراف: الكتابة عبر الخدمة المخصصة فقط (دفتر Append-only)
            foreach (var table in WriteProtectedTables)
            {
                if (Regex.IsMatch(stripped, $@"\b{table}\b", RegexOptions.IgnoreCase))
                {
                    reason = $"غير مسموح بالتعديل على جدول '{table}' من المحادثة — تُدار أتعاب الإشراف من شاشات المشاريع والعقود فقط.";
                    return false;
                }
            }

            // لا كتابة ولا قراءة ضمنية لأعمدة كلمات المرور/الرقم القومي عبر AI،
            // ولا رواتب/بنكية لغير المدير
            if (AiSensitiveDataGuard.SqlReferencesSensitiveForRole(
                    stripped, PermissionService.CurrentRole, out var sensitiveReason))
            {
                reason = sensitiveReason;
                return false;
            }

            // UPDATE وDELETE: شرط WHERE علوي حقيقي غير تافه إلزامي.
            // WHERE داخل استعلام فرعي أو تعليق أو قيمة لا يكفي.
            if (Regex.IsMatch(stripped, @"^\s*(UPDATE|DELETE)\b", RegexOptions.IgnoreCase))
            {
                string? whereClause = ExtractTopLevelWhereClause(stripped);
                if (whereClause == null)
                {
                    reason = "عمليات UPDATE و DELETE تتطلب وجود شرط WHERE يحدد الصفوف المقصودة.";
                    return false;
                }
                if (IsTrivialWhereClause(whereClause))
                {
                    reason = "شرط WHERE تافه (يطابق كل الصفوف تقريبًا مثل 1=1) غير مسموح في كتابة المساعد الذكي؛ حدّد الصفوف بشرط انتقائي صريح.";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// تنقية SQL للفحص البنيوي: حذف التعليقات، إفراغ النصوص
        /// الحرفية إلى '' (مع إبقاء نمط LIKE البري كله %/_ كما هو
        /// حتى يُكشف كشرط تافه)، وفك اقتباس أسماء الجداول/الأعمدة
        /// حتى لا يختبئ اسم محظور داخل "…" أو […] أو `…`.
        /// </summary>
        internal static string StripSqlNoise(string sql)
        {
            var sb = new StringBuilder(sql.Length);
            int i = 0;
            while (i < sql.Length)
            {
                char c = sql[i];

                // تعليق سطر -- حتى نهاية السطر
                if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
                {
                    while (i < sql.Length && sql[i] != '\n') i++;
                    sb.Append(' ');
                    continue;
                }
                // تعليق كتلة /* ... */
                if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/')) i++;
                    i = Math.Min(sql.Length, i + 2);
                    sb.Append(' ');
                    continue;
                }
                // نص حرفي '...' (مع '' مهربّة)
                if (c == '\'')
                {
                    int start = i;
                    i++;
                    var content = new StringBuilder();
                    while (i < sql.Length)
                    {
                        if (sql[i] == '\'')
                        {
                            if (i + 1 < sql.Length && sql[i + 1] == '\'')
                            {
                                content.Append('\'');
                                i += 2;
                                continue;
                            }
                            i++;
                            break;
                        }
                        content.Append(sql[i]);
                        i++;
                    }
                    string literal = content.ToString();
                    bool wildcardOnly = literal.Length > 0
                        && literal.All(ch => ch == '%' || ch == '_');
                    sb.Append(wildcardOnly ? sql.Substring(start, i - start) : "''");
                    continue;
                }
                // اسم مقتبس "..." أو `...` أو [...]: يبقى الاسم مكشوفًا
                if (c == '"' || c == '`' || c == '[')
                {
                    char close = c == '[' ? ']' : c;
                    i++;
                    sb.Append(' ');
                    while (i < sql.Length && sql[i] != close)
                    {
                        sb.Append(sql[i]);
                        i++;
                    }
                    if (i < sql.Length) i++;
                    sb.Append(' ');
                    continue;
                }

                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>
        /// نص شرط WHERE العلوي (عمق أقواس صفر) أو null إن غاب.
        /// يُقتطع ما بعد ORDER BY/LIMIT العلويين حتى لا يفسدا فحص
        /// التفاهة (WHERE 1=1 LIMIT 5 ما زال تافهًا).
        /// </summary>
        internal static string? ExtractTopLevelWhereClause(string strippedSql)
        {
            int whereEnd = FindTopLevelKeywordEnd(strippedSql, "WHERE", 0);
            if (whereEnd < 0) return null;

            string clause = strippedSql.Substring(whereEnd);
            foreach (string tail in new[] { "ORDER", "LIMIT" })
            {
                int tailStart = FindTopLevelKeywordStart(clause, tail, 0);
                if (tailStart >= 0)
                    clause = clause.Substring(0, tailStart);
            }
            return clause.Trim();
        }

        private static int FindTopLevelKeywordStart(string text, string keyword, int from)
        {
            int depth = 0;
            for (int i = from; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(') depth++;
                else if (c == ')') depth = Math.Max(0, depth - 1);
                else if (depth == 0 && IsKeywordAt(text, i, keyword))
                    return i;
            }
            return -1;
        }

        private static int FindTopLevelKeywordEnd(string text, string keyword, int from)
        {
            int start = FindTopLevelKeywordStart(text, keyword, from);
            return start < 0 ? -1 : start + keyword.Length;
        }

        private static bool IsKeywordAt(string text, int index, string keyword)
        {
            if (index + keyword.Length > text.Length) return false;
            if (string.Compare(text, index, keyword, 0, keyword.Length,
                    StringComparison.OrdinalIgnoreCase) != 0)
                return false;
            bool beforeOk = index == 0
                || !(char.IsLetterOrDigit(text[index - 1]) || text[index - 1] == '_');
            int after = index + keyword.Length;
            bool afterOk = after >= text.Length
                || !(char.IsLetterOrDigit(text[after]) || text[after] == '_');
            return beforeOk && afterOk;
        }

        /// <summary>تقسيم شرط على كلمة ربط علوية (OR/AND) دون ما داخل الأقواس.</summary>
        private static List<string> SplitTopLevel(string text, string keyword)
        {
            var parts = new List<string>();
            int depth = 0;
            int partStart = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(') depth++;
                else if (c == ')') depth = Math.Max(0, depth - 1);
                else if (depth == 0 && IsKeywordAt(text, i, keyword))
                {
                    parts.Add(text.Substring(partStart, i - partStart));
                    i += keyword.Length - 1;
                    partStart = i + 1;
                }
            }
            parts.Add(text.Substring(partStart));
            return parts;
        }

        private static string StripOuterParens(string text)
        {
            string t = text.Trim();
            while (t.Length >= 2 && t[0] == '(' && t[t.Length - 1] == ')')
            {
                int depth = 0;
                bool wrapsAll = true;
                for (int i = 0; i < t.Length; i++)
                {
                    if (t[i] == '(') depth++;
                    else if (t[i] == ')')
                    {
                        depth--;
                        if (depth == 0 && i < t.Length - 1)
                        {
                            wrapsAll = false;
                            break;
                        }
                    }
                }
                if (!wrapsAll) break;
                t = t.Substring(1, t.Length - 2).Trim();
            }
            return t;
        }

        /// <summary>
        /// هل شرط WHERE تافه انتقائيًا؟ أي فرع OR علوي تافه يجعل
        /// الشرط كله يطابق كل الصفوف. ما لا يُكشف هنا (شرط واسع
        /// بصيغة غير معروفة) يمسكه حد الصفوف مع التراجع في المعاملة.
        /// </summary>
        internal static bool IsTrivialWhereClause(string whereClause)
        {
            string clause = StripOuterParens(whereClause ?? string.Empty);
            if (clause.Length == 0) return true;
            return SplitTopLevel(clause, "OR").Any(IsTrivialCondition);
        }

        private static bool IsTrivialCondition(string condition)
        {
            string c = StripOuterParens(condition ?? string.Empty);
            if (c.Length == 0) return true;

            // AND علوي: تافه فقط إن كانت كل أجزائه تافهة
            // (Id=5 AND 1=1 يبقى انتقائيًا ومسموحًا).
            var andParts = SplitTopLevel(c, "AND");
            if (andParts.Count > 1)
                return andParts.All(IsTrivialCondition);

            string compact = Regex.Replace(c, @"\s+", string.Empty)
                .ToUpperInvariant();

            if (compact is "1" or "TRUE" or "NOTFALSE" or "NOT0")
                return true;

            // مقارنة ثابت بثابت: 1=1، 2>1، 1<>0، ''='' (النصوص مُفرغة)
            var constant = Regex.Match(compact,
                @"^(\d+(?:\.\d+)?|'')(=|<>|!=|>=|<=|>|<)(\d+(?:\.\d+)?|'')$");
            if (constant.Success)
                return EvaluateConstantComparison(
                    constant.Groups[1].Value, constant.Groups[2].Value,
                    constant.Groups[3].Value);

            // العمود بنفسه: Id=Id أو Id>=Id أو Id<=Id
            if (Regex.IsMatch(compact,
                    @"^([A-Z_][A-Z0-9_]*(?:\.[A-Z_][A-Z0-9_]*)?)(=|>=|<=)\1$"))
                return true;

            // عمود IS NOT NULL وحده: المفتاح لا يكون NULL أصلًا
            if (Regex.IsMatch(compact,
                    @"^[A-Z_][A-Z0-9_]*(?:\.[A-Z_][A-Z0-9_]*)?ISNOTNULL$"))
                return true;

            // LIKE بنمط بري فيه % يطابق كل قيمة غير NULL
            var like = Regex.Match(compact,
                @"^[A-Z_][A-Z0-9_]*(?:\.[A-Z_][A-Z0-9_]*)?LIKE'([%_]+)'$");
            if (like.Success && like.Groups[1].Value.Contains('%'))
                return true;

            return false;
        }

        private static bool EvaluateConstantComparison(string left, string op, string right)
        {
            int comparison;
            if (left == "''" && right == "''")
            {
                comparison = 0;
            }
            else if (decimal.TryParse(left, NumberStyles.Number,
                         CultureInfo.InvariantCulture, out decimal l)
                     && decimal.TryParse(right, NumberStyles.Number,
                         CultureInfo.InvariantCulture, out decimal r))
            {
                comparison = l.CompareTo(r);
            }
            else
            {
                return false;
            }

            return op switch
            {
                "=" => comparison == 0,
                "<>" or "!=" => comparison != 0,
                ">" => comparison > 0,
                "<" => comparison < 0,
                ">=" => comparison >= 0,
                "<=" => comparison <= 0,
                _ => false
            };
        }

        private class GeminiResponse { public Candidate[]? candidates { get; set; } }
        private class Candidate { public Content? content { get; set; } }
        private class Content { public Part[]? parts { get; set; } }
        private class Part { public string? text { get; set; } }

        // مكتبة الأمثلة التلقائية
        private class ExampleEntry
        {
            public string Question { get; set; } = string.Empty;
            public string Sql { get; set; } = string.Empty;
            public DateTime CreatedAt { get; set; } = DateTime.Now;
        }

        private static List<ExampleEntry> LoadExamples()
        {
            try
            {
                if (File.Exists(ExamplesFile))
                {
                    var json = File.ReadAllText(ExamplesFile);
                    return JsonSerializer.Deserialize<List<ExampleEntry>>(json) ?? new List<ExampleEntry>();
                }
            }
            catch (Exception ex) { App.LogException(ex, "ParseExamples"); }
            return new List<ExampleEntry>();
        }

        private static void SaveExample(string question, string sql)
        {
            if (AiSensitiveDataGuard.SqlReferencesSensitiveForRole(
                    sql, PermissionService.CurrentRole, out _)) return;
            var examples = LoadExamples();
            examples.Add(new ExampleEntry { Question = question, Sql = sql });
            try
            {
                var json = JsonSerializer.Serialize(examples, new JsonSerializerOptions { WriteIndented = true });
                Directory.CreateDirectory(AppFolder);
                File.WriteAllText(ExamplesFile, json);
            }
            catch (Exception ex) { App.LogException(ex, "SaveExamples"); }
        }

        private static string GetRelevantExamples(string question)
        {
            var examples = LoadExamples();
            if (examples.Count == 0) return string.Empty;

            var questionWords = NormalizeQ(question).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var scored = examples
                // مثال مدير عن الرواتب لا يُعرض في موجه محاسب
                .Where(ex => !AiSensitiveDataGuard.SqlMayExposePayroll(
                    ex.Sql, PermissionService.CurrentRole))
                .Select(ex =>
            {
                var exWords = NormalizeQ(ex.Question).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var common = questionWords.Intersect(exWords).Count();
                return (ex, common);
            })
            .Where(x => x.common > 0)
            .OrderByDescending(x => x.common)
            .Take(2) // مثالان متعلمان كحد أقصى — السياق لا يتضخم
            .Select(x => x.ex)
            .ToList();

            if (scored.Count == 0) return string.Empty;

            var sb = new System.Text.StringBuilder();
            foreach (var ex in scored)
            {
                sb.AppendLine($"Question: {ex.Question}");
                sb.AppendLine($"Answer: {ex.Sql}");
                sb.AppendLine();
            }
            return sb.ToString();
        }

        // دالة عامة لحفظ مثال من خارج الخدمة (للاستخدام من الصفحة)
        public static void SaveExamplePublic(string question, string sql)
        {
            SaveExample(question, sql);
        }
    }
}
