// النواة: الثوابت والحالة ومفتاح API.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    public partial class GeminiAIService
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
        // محظورة في SQL والنتائج عبر AiSensitiveDataGuard، والمخطط
        // المرسل للنموذج يُبنى من قائمة سماحه الصريحة وحدها
        // (AllowedAiTables) فلا يدخله جدول جديد صامتًا.
        private static readonly string[] SensitiveTables = AiSensitiveDataGuard.SensitiveTables;

        // جداول الحركات والمرايا (موجة مقارنة 2026-12-26 §10):
        // القراءة بالذكاء الاصطناعي مسموحة، لكن الكتابة المباشرة
        // بـSQL ممنوعة — كل جدول منها له مرآة/ثوابت تُبنى في
        // شاشته/خدمته (حركة عميل↔مرآة خزينة، دفعة مورد↔مرآة
        // وحالة فاتورة، فاتورة شراء↔تكلفة واستحقاق أتعاب،
        // مصروف مكتب↔خزينة، دفتر أتعاب إشراف Append-only،
        // مستخلص BOQ↔فاتورته واحتجازه وتخصيص دفعاته، اتحاد
        // ملاك↔مطالباته وسداداته). تعديل مبلغ حركة بالSQL وحده
        // كان يفصل رصيد العميل عن الخزينة بلا كشف تلقائي
        // ويتجاوز سجل التدقيق المركزي؛ التصحيح من الشاشة
        // المختصة حيث تُحدَّث المرايا ذريًا.
        private static readonly string[] WriteProtectedTables =
        {
            // حركات ومراياها
            "Transactions", "TreasuryTransactions",
            "SupplierPayments", "PurchaseInvoices",
            "PurchaseInvoiceItems", "OfficeExpenses",
            // أتعاب إشراف ومصروفات موقع
            "SupervisionFeeAccruals", "SupervisionFeeCollections",
            "SupervisionFeeTermsHistory", "SupervisionFeeItems",
            "SiteProjectExpenses",
            // مستخلصات مقاولين BOQ واحتجازها وتخصيص دفعاتها
            "ProgressCertificates", "CertificateLines",
            "CertificateDeductions", "ContractorCertificateInvoices",
            "RetentionEvents", "CertificatePaymentAllocations",
            "CertificateEvents",
            // اتحاد ملاك: مطالبات وسدادات ومصروفات صندوق
            "OwnersCharges", "OwnersChargeLines",
            "OwnersPayments", "OwnersExpenses",
            // سجل تدقيق البيانات نفسه إلحاقي بسلسلة تجزئة
            "AuditEntries"
        };
        // ملاحظات محاسبية مولّدة من ثوابت FinancialSummaryService
        // عبر AiAccountingNotes حتى لا تتقادم صيغ الأرصدة.
        private static readonly string BusinessNotes =
            AiAccountingNotes.BusinessNotes;

        // بيانات المساعد بجانب قاعدة البيانات (LocalAppData) حتى تدخل في النسخ الاحتياطي،
        // مع ترحيل لمرة واحدة من مجلد Roaming القديم.
        private static readonly string AppFolder = AppProfile.LocalPath("AI");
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
    }
}
