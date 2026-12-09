using System;
using System.Collections.Generic;
using System.Data;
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
    public class GeminiAIService
    {
        private const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta/";
        private const int MaxRows = 100;

        private static readonly string[] ExcludedTables = { "Users", "UserAccounts", "Logins", "Passwords" };

        // جداول حساسة ممنوع الوصول إليها في مسارَي القراءة والكتابة معاً
        // (دمج قائمة الجداول المستبعدة من المخطط مع قائمة الحظر التي كانت داخل IsSafeSelect)
        private static readonly string[] SensitiveTables = { "Users", "UserAccounts", "Logins", "Passwords", "Licenses", "Settings", "SystemLog" };

        // جداول أتعاب الإشراف (v1.3.00): القراءة بالذكاء الاصطناعي مسموحة، لكن الكتابة ممنوعة —
        // دفتر الاستحقاق Append-only ولا يُكتب إلا عبر SupervisionFeeService حتى لا تفسد
        // ثوابت الدفتر (القيود العكسية/المصالحة) بكتابة مباشرة من محادثة الذكاء الاصطناعي.
        private static readonly string[] WriteProtectedTables = { "SupervisionFeeAccruals", "SupervisionFeeCollections", "SupervisionFeeTermsHistory", "SiteProjectExpenses" };
        private const string BusinessNotes =
            "نظام محاسبة لمكتب هندسي في مصر: عملاء، موردون، عقود، موظفون، خزينة، مشاريع، فواتير ومدفوعات. " +
            "إدارة المعاملات والمشاريع الهندسية وإدارة رخص البناء والتصاريح. " +
            "الأرقام المالية قد تكون مخزنة كنص. العملة جنيه مصري (ج.م). " +
            "القوانين واللوائح المصرية للهندسة والبناء تنطبق على هذا النظام. " +
            "\n\nقواعد حسابات الخزينة: " +
            "- أرصدة الحسابات في جدول TreasuryAccounts (الاسم الحساب، الرصيد المتتبع يدوياً للإشارة فقط). " +
            "- حركات الخزينة الفعلية في TreasuryTransactions. " +
            "- قيم Type: 0=وارد، 1=مصروف، 2=تكلفة مشتريات، 3=سحب، 4=تحويل بين حسابين، 5=إصدار التزام، 6=دفع مورد، 7=دفع عميل، 8=أخرى، 9=مصروف مكتب. " +
            "- رصيد كل حساب الحقيقي = مجموع(Amount حيث ToAccount = اسم الحساب) - مجموع(Amount حيث FromAccount = اسم الحساب). " +
            "- لا تستخدم عمود Balance في أي جدول لحساب الرصيد، فقط للعرض. " +
            "\n\nجداول المصدر: " +
            "- TreasuryTransactions هو مصدر الحقيقة لحسابات الخزينة (كاش، بنك، محفظة، عهد). " +
            "- Transactions هو معاملات العملاء والموردين والعمال فقط (ديون، مستحقات، مدفوعات). " +
            "- لا تحسب رصيد الخزينة من Transactions أبدًا. " +
            "- لا تحسب رصيد العملاء من TreasuryTransactions أبدًا. " +
            "\n\nالعلاقات المهمة: " +
            "- Clients.Id ← Transactions.ClientId (معاملات العملاء). " +
            "- Suppliers.Id ← Transactions.SupplierId (معاملات الموردين). " +
            "- Projects.Id ← Transactions.ProjectId (معاملات المشاريع). " +
            "- Employees.Id ← TreasuryTransactions.EmployeeId (حركات الخزينة بالموظفين). " +
            "- Contracts قد تربط بالعملاء والمشاريع والمراحل التنفيذية.";

        private static readonly string AppFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TripleA");
        private static readonly string ModelsCacheFile = Path.Combine(AppFolder, "models_cache.json");
        private static readonly string ExamplesFile = Path.Combine(AppFolder, "examples.json");
        private static DateTime _modelsCacheTime = DateTime.MinValue;

        private static readonly HttpClient _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        private readonly string _apiKey;
        private readonly bool _hasKey;
        private string? _workingModel = null;
        private string? _schemaCache = null;
        private readonly List<(string question, string answer)> _history = new List<(string, string)>();
        private CancellationTokenSource _cancellationTokenSource = new CancellationTokenSource();
        private readonly Dictionary<string, (string answer, DataTable? table, string? sql, string? extractedJson)> _responseCache = new();
        private readonly AIOptimizationService _optimizationService = new AIOptimizationService();

        public GeminiAIService()
        {
            _apiKey = LoadApiKey();
            _hasKey = !string.IsNullOrWhiteSpace(_apiKey);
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
                var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\TripleA");
                if (key != null)
                {
                    var encrypted = key.GetValue("TripleA_GeminiAPI_Key") as byte[];
                    key.Close();
                    
                    if (encrypted != null)
                    {
                        var decrypted = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                        var apiKey = Encoding.UTF8.GetString(decrypted);
                        LogError($"API Key loaded from registry successfully");
                        return apiKey;
                    }
                }
            }
            catch (Exception ex)
            {
                LogError($"Error loading API key from registry: {ex.Message}");
            }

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
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\TripleA\TripleA_GeminiAPI_Key");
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
                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\TripleA\TripleA_GeminiAPI_Key");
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
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\TripleA\TripleA_GeminiAPI_Key");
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

        private static string FormatLocalAnswer(DataTable? data, string question)
        {
            if (data == null || data.Rows.Count == 0)
                return "لا توجد بيانات";
            var unit = ContainsFinancialKeywords(question) ? " ج.م" : "";

            if (data.Columns.Count == 1 && data.Rows.Count == 1)
                return $"{data.Columns[0].ColumnName}: {data.Rows[0][0]}{unit}";

            var sb = new System.Text.StringBuilder();
            foreach (System.Data.DataRow r in data.Rows)
            {
                var parts = data.Columns.Cast<System.Data.DataColumn>().Select(c => r[c]?.ToString() ?? "").ToArray();
                sb.AppendLine("• " + parts[0] + (parts.Length > 1 ? ": " + string.Join(" | ", parts.Skip(1)) + unit : ""));
            }
            return sb.ToString().TrimEnd();
        }

        private static bool IsSmallTalk(string q)
        {
            q = q.Trim();
            if (q.Length > 30 || q.Any(char.IsDigit)) return false;
            string[] words = { "هاي", "هلا", "مرحبا", "أهلا", "اهلا", "السلام", "صباح", "مساء", "شكرا", "شكراً", "تقدر", "تساعدني", "مين انت", "انت مين" };
            return words.Any(w => q.Contains(w, StringComparison.OrdinalIgnoreCase));
        }

        // دوال مساعدة للاستعلامات الجاهزة
        private static string AccountBalanceSql(string label, string toCond, string fromCond) =>
            $"SELECT ROUND(COALESCE(SUM(CASE WHEN {toCond} THEN CAST(Amount AS REAL) ELSE 0 END),0) " +
            $"- COALESCE(SUM(CASE WHEN {fromCond} THEN CAST(Amount AS REAL) ELSE 0 END),0),2) AS \"{label}\" " +
            "FROM TreasuryTransactions";

        private static string AccountBalanceSqlWithAlternatives(string label, string[] toAlternatives, string[] fromAlternatives)
        {
            var toCond = string.Join(" OR ", toAlternatives.Select(a => $"ToAccount = '{a}'"));
            var fromCond = string.Join(" OR ", fromAlternatives.Select(a => $"FromAccount = '{a}'"));
            return AccountBalanceSql(label, toCond, fromCond);
        }

        // رصيد كل حساب في TreasuryAccounts
        private const string AllAccountsSql =
            "SELECT a.AccountName AS \"الحساب\", ROUND(" +
            "COALESCE((SELECT SUM(CAST(Amount AS REAL)) FROM TreasuryTransactions WHERE ToAccount = a.AccountName),0) - " +
            "COALESCE((SELECT SUM(CAST(Amount AS REAL)) FROM TreasuryTransactions WHERE FromAccount = a.AccountName),0),2) AS \"الرصيد\" " +
            "FROM TreasuryAccounts a ORDER BY 2 DESC";

        // إجمالي الخزينة = مجموع أرصدة كل الحسابات
        private const string TotalTreasurySql =
            "SELECT ROUND(SUM(b),2) AS \"إجمالي الخزينة\" FROM (SELECT " +
            "COALESCE((SELECT SUM(CAST(Amount AS REAL)) FROM TreasuryTransactions WHERE ToAccount = a.AccountName),0) - " +
            "COALESCE((SELECT SUM(CAST(Amount AS REAL)) FROM TreasuryTransactions WHERE FromAccount = a.AccountName),0) AS b " +
            "FROM TreasuryAccounts a)";

        // وارد/منصرف يوم معين من خارج الخزينة (التحويلات الداخلية بين الحسابات مستبعدة)
        private static string FlowSql(string label, bool inflow, string dateExpr)
        {
            var inside = "(SELECT AccountName FROM TreasuryAccounts)";
            var cond = inflow
                ? $"ToAccount IN {inside} AND COALESCE(FromAccount,'') NOT IN {inside}"
                : $"FromAccount IN {inside} AND COALESCE(ToAccount,'') NOT IN {inside}";
            return $"SELECT ROUND(COALESCE(SUM(CAST(Amount AS REAL)),0),2) AS \"{label}\" " +
                   $"FROM TreasuryTransactions WHERE date(Date) = {dateExpr} AND {cond}";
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

        // الأسئلة الجاهزة مع SQL ثابت
        private static readonly Dictionary<string, string> ReadyQuestions = BuildReadyQuestions();

        private static Dictionary<string, string> BuildReadyQuestions()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Add(string sql, params string[] qs) { foreach (var q in qs) d[NormalizeQ(q)] = sql; }

            Add(AccountBalanceSql("رصيد الكاش", "ToAccount = 'كاش'", "FromAccount = 'كاش'"),
                "كم رصيد الكاش", "رصيد الكاش", "كم رصيد كاش", "ما رصيد كاش", "رصيد كاش");
            Add(AccountBalanceSqlWithAlternatives("رصيد البنك",
                new[] { "حساب بنكي", "رصيد البنك", "بنك" },
                new[] { "حساب بنكي", "رصيد البنك", "بنك" }),
                "كم رصيد البنك", "رصيد البنك", "ما رصيد البنك", "رصيد البنك");
            Add(AccountBalanceSql("رصيد المحفظة", "ToAccount = 'محفظة'", "FromAccount = 'محفظة'"),
                "كم رصيد المحفظة", "رصيد المحفظة", "ما رصيد المحفظة");
            Add(AccountBalanceSql("رصيد العهد", "ToAccount LIKE '%عهدة%'", "FromAccount LIKE '%عهدة%'"),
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

            // أسئلة العدّ الموجودة عندك: انقلها هنا بنفس الأسلوب
            Add("SELECT COUNT(*) AS \"عدد العملاء\" FROM Clients", "كم عدد العملاء", "عدد العملاء");
            Add("SELECT COUNT(*) AS \"عدد الموظفين\" FROM Employees", "كم عدد الموظفين", "عدد الموظفين");
            Add("SELECT COUNT(*) AS \"عدد الموردين\" FROM Suppliers", "كم عدد الموردين", "عدد الموردين");
            Add("SELECT COUNT(*) AS \"عدد العقود\" FROM Contracts", "كم عدد العقود", "عدد العقود");
            Add("SELECT COUNT(*) AS \"المشاريع النشطة\" FROM Projects WHERE Status = 'نشط'",
                "كم عدد المشاريع النشطة", "عدد المشاريع النشطة");
            return d;
        }

        public async Task<(string answer, DataTable? table, string? sql, string? extractedJson)> AskAsync(string question, List<string>? imagePaths = null)
        {
            if (!_hasKey)
                return ("لم يتم العثور على مفتاح Gemini. أضف المفتاح من نافذة إعدادات الذكاء الاصطناعي (AI) داخل البرنامج.", null, null, null);

            // التحقق من الـ Cache المحلي المحسن
            if (imagePaths == null || imagePaths.Count == 0)
            {
                if (_optimizationService.TryGetFromCache(question, out var cacheEntry))
                {
                    var table = cacheEntry.TableData != null ? _optimizationService.DeserializeTable(cacheEntry.TableData) : null;
                    _history.Add((question, cacheEntry.Answer));
                    return (cacheEntry.Answer, table, cacheEntry.Sql, null);
                }
            }

            _cancellationTokenSource = new CancellationTokenSource();

            try
            {
                // فحص الأسئلة الجاهزة (أسرع وأكثر دقة)
                if (!(imagePaths?.Count > 0) && ReadyQuestions.TryGetValue(NormalizeQ(question), out var readySql))
                {
                    string? readyData = null, readyDbError = null;
                    DataTable? readyTable = null;

                    if (IsSafeSelect(readySql, out var reason))
                    {
                        (readyData, readyDbError, readyTable) = await RunQueryAsync(readySql, question);
                    }
                    else
                    {
                        readyDbError = reason;
                    }

                    if (readyDbError != null)
                    {
                        return ($"حدث خطأ في قاعدة البيانات: {readyDbError}", null, null, null);
                    }

                    // صياغة الإجابة محلياً للنتائج البسيطة
                    var readyAnswer = FormatLocalAnswer(readyTable, question);
                    _history.Add((question, readyAnswer));
                    return (readyAnswer, readyTable, readySql, null);
                }

                // فحص الـ Cache المحلي مع صلاحية قصيرة للأسئلة المالية
                if (imagePaths == null || imagePaths.Count == 0)
                {
                    var isFinancialQuestion = ContainsFinancialKeywords(question);
                    if (_optimizationService.TryGetFromCache(question, out var cacheEntry))
                    {
                        // الأسئلة المالية: صلاحية دقيقتين فقط
                        if (isFinancialQuestion && (DateTime.Now - cacheEntry.CreatedAt).TotalMinutes > 2)
                        {
                            // Cache قديم للأسئلة المالية - تجاهله
                        }
                        else
                        {
                            var cachedTable = cacheEntry.TableData != null ? _optimizationService.DeserializeTable(cacheEntry.TableData) : null;
                            return (cacheEntry.Answer, cachedTable, cacheEntry.Sql, null);
                        }
                    }
                }

                // فحص المحادثات الصغيرة لتجنب طلب SQL غير ضروري
                if (!(imagePaths?.Count > 0) && IsSmallTalk(question))
                {
                    var chatPrompt = BuildChatPrompt(question);
                    var response = await CallGeminiAsync(chatPrompt, 0.5, _cancellationTokenSource.Token, null, 3, null, false);
                    if (response.error != null) return (response.error, null, null, null);
                    
                    // إضافة إلى الـ Cache المحسن
                    _optimizationService.AddToCache(question, response.text ?? "");
                    _history.Add((question, response.text ?? ""));

                    return (response.text ?? "", null, null, null);
                }

                // استخراج النص من الصور باستخدام PaddleOCR أولاً
                string extractedText = "";
                if (imagePaths != null && imagePaths.Count > 0)
                {
                    try
                    {
                        using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                        foreach (var imagePath in imagePaths)
                        {
                            var imageBytes = File.ReadAllBytes(imagePath);
                            
                            // ضغط الصورة قبل الإرسال
                            imageBytes = await _optimizationService.CompressImageAsync(imageBytes);
                            
                            // تحويل للرمادي لـ OCR
                            imageBytes = _optimizationService.ConvertToGrayscale(imageBytes);
                            
                            var base64Image = Convert.ToBase64String(imageBytes);

                            var requestBody = new
                            {
                                image = $"data:image/jpeg;base64,{base64Image}"
                            };

                            var jsonContent = System.Text.Json.JsonSerializer.Serialize(requestBody);
                            var content = new StringContent(jsonContent, System.Text.Encoding.UTF8, "application/json");

                            var response = await httpClient.PostAsync("http://localhost:5000/ocr", content);
                            var responseContent = await response.Content.ReadAsStringAsync();
                            var jsonDoc = System.Text.Json.JsonDocument.Parse(responseContent);

                            if (jsonDoc.RootElement.TryGetProperty("text", out var textProp))
                            {
                                extractedText += (textProp.GetString() ?? "") + "\n";
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError($"PaddleOCR error: {ex.Message}");
                    }
                }

                var schema = await GetSchemaAsync();
                var sqlPrompt = BuildSqlPrompt(schema, question);

                // إضافة النص المستخرج من PaddleOCR للسؤال
                if (!string.IsNullOrEmpty(extractedText))
                {
                    sqlPrompt += $"\n\nالنص المستخرج من الصور:\n{extractedText}";
                }

                var first = await CallGeminiAsync(sqlPrompt, 0.0, _cancellationTokenSource.Token, imagePaths, 3, null, true);
                if (first.error != null) return (first.error, null, null, null);

                var sql = CleanSql(first.text ?? string.Empty);
                string answer = string.Empty;
                DataTable? table = null;
                string? extractedJson = null;

                if (sql.Equals("NO_SQL", StringComparison.OrdinalIgnoreCase))
                {
                    var chatPrompt = BuildChatPrompt(question);
                    if (!string.IsNullOrEmpty(extractedText))
                    {
                        chatPrompt += $"\n\nالنص المستخرج من الصور:\n{extractedText}";
                    }
                    var chat = await CallGeminiAsync(chatPrompt, 0.5, _cancellationTokenSource.Token, imagePaths);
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
                            (data, dbError, table) = await RunQueryAsync(sql);
                            LogError($"SQL attempt {attempt + 1}: {sql}" + (dbError != null ? $" | ERROR: {dbError}" : ""));
                            if (dbError == null) break;
                        }

                        if (attempt == 0)
                        {
                            var fix = await CallGeminiAsync(
                                sqlPrompt + $"\n\nYour previous query failed.\nQuery: {sql}\nError: {dbError}\n" +
                                "Return a corrected single read-only SELECT query only, or NO_SQL.", 0.0, _cancellationTokenSource.Token, imagePaths, 3, null, true);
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

                    // تقليل نداءات AI: صياغة الإجابة محلياً للنتائج البسيطة
                    if (table != null && table.Rows.Count == 1 && table.Columns.Count == 1)
                    {
                        // نتيجة واحدة فقط - صياغة محلية
                        var value = table.Rows[0][0];
                        if (value != null && value != DBNull.Value)
                        {
                            if (value is decimal decimalValue)
                            {
                                answer = $"{decimalValue:N2} ج.م";
                            }
                            else if (value is int intValue)
                            {
                                answer = intValue.ToString();
                            }
                            else
                            {
                                answer = value.ToString() ?? string.Empty;
                            }
                        }
                        else
                        {
                            answer = "لا توجد بيانات";
                        }
                    }
                    else
                    {
                        // للأسئلة المالية: اعرض الجدول والاستعلام دائماً بدون الاعتماد على نص الموديل
                        if (ContainsFinancialKeywords(question))
                        {
                            answer = $"الاستعلام:\n{sql}\n\nالنتيجة:\n{data ?? string.Empty}";
                        }
                        else
                        {
                            // نتائج متعددة - استدعاء AI لصياغة الإجابة
                            var final = await CallGeminiAsync(BuildAnswerPrompt(question, sql, data ?? string.Empty), 0.2, _cancellationTokenSource.Token, imagePaths);
                            if (final.error != null) return (final.error, null, null, null);
                            answer = final.text ?? string.Empty;
                        }
                    }
                }

                // استخدام Context Window ذكي (آخر 10 رسائل فقط)
                var smartContext = _optimizationService.BuildSmartContext(_history);
                _history.Clear();
                _history.AddRange(smartContext);

                // إضافة إلى الـ Cache المحسن (فقط إذا لم تكن هناك صور)
                if (imagePaths == null || imagePaths.Count == 0)
                {
                    _optimizationService.AddToCache(question, answer, table, sql);
                }

                _history.Add((question, answer));
                return (answer, table, sql, extractedJson);
            }
            catch (TaskCanceledException)
            {
                return ("تم إلغاء العملية.", null, null, null);
            }
            catch (OperationCanceledException)
            {
                return ("تم إلغاء العملية.", null, null, null);
            }
            catch (Exception ex)
            {
                LogError(ex.ToString());
                return ("حدث خطأ أثناء معالجة طلبك. التفاصيل محفوظة في ملف السجل.", null, null, null);
            }
            finally
            {
                _cancellationTokenSource?.Dispose();
                _cancellationTokenSource = null;
            }
        }

        public void CancelRequest()
        {
            _cancellationTokenSource?.Cancel();
        }

        public bool IsConnected => _hasKey;

        private string BuildSystemInstruction()
        {
            return @"You are an expert SQLite analyst for an Egyptian engineering accounting system.

Business context: Egyptian engineering office with accounting, treasury, projects, contracts, employees, and document management.

IMPORTANT RULES:
- If the question can be answered from the database, reply with ONE read-only SQLite SELECT query and nothing else (no explanation, no markdown fences).
- Use only tables and columns that exist in the schema. Quote identifiers with double quotes.
- Money/decimal columns may be stored as TEXT: use CAST(column AS REAL) when sorting, comparing, or summing.
- For 'biggest/top/highest' questions use ORDER BY ... DESC LIMIT. Never return more than 100 rows.
- Prefer returning readable names (JOIN to get names instead of only IDs).
- If the user answers 'yes' or refers to the previous message, use the recent conversation to understand what they mean.
- If the message is a greeting, general chat, or cannot be answered from the data, reply with exactly: NO_SQL
- Be precise and accurate. If unsure, ask for clarification.
- For Arabic names and data, use LIKE with appropriate wildcards when searching text fields.";
        }

        private string BuildSqlPrompt(string schema, string question)
        {
            // تقليل الـ schema: إرسال الجداول ذات الصلة فقط
            var relevantSchema = GetRelevantSchema(schema, question);

            // أمثلة few-shot لتحسين الدقة
            var relevantExamples = GetRelevantExamples(question);
            var fewShotExamples = string.IsNullOrWhiteSpace(relevantExamples) ? @"
Examples:
Question: كم رصيد الخزينة؟
Answer: SELECT SUM(Balance) FROM Treasury WHERE Id = 1

Question: كم عدد العملاء؟
Answer: SELECT COUNT(*) FROM Clients

Question: من أكبر العملاء رصيداً؟
Answer: SELECT c.Name, c.Balance FROM Clients c ORDER BY CAST(c.Balance AS REAL) DESC LIMIT 5

Question: كم المشاريع النشطة؟
Answer: SELECT COUNT(*) FROM Projects WHERE Status = 'نشط'

Question: ما المشاريع التي تنتهي قريباً؟
Answer: SELECT Name, EndDate FROM Projects WHERE EndDate > DATE('now') AND EndDate < DATE('now', '+30 days') ORDER BY EndDate" : $@"
Examples:
{relevantExamples}";

            return $@"You are an expert SQLite analyst for an Egyptian engineering accounting system.

Business context: {BusinessNotes}

Database schema (SQLite CREATE statements):
{relevantSchema}

Recent conversation:
{HistoryText()}

{fewShotExamples}

User question (in Arabic): {question}

IMPORTANT RULES:
- If the question can be answered from the database, reply with ONE read-only SQLite SELECT query and nothing else (no explanation, no markdown fences).
- Use only tables and columns that exist in the schema. Quote identifiers with double quotes.
- Money/decimal columns may be stored as TEXT: use CAST(column AS REAL) when sorting, comparing, or summing.
- For 'biggest/top/highest' questions use ORDER BY ... DESC LIMIT. Never return more than {MaxRows} rows.
- Prefer returning readable names (JOIN to get names instead of only IDs).
- If the user answers 'yes' or refers to the previous message, use the recent conversation to understand what they mean.
- If the message is a greeting, general chat, or cannot be answered from the data, reply with exactly: NO_SQL
- Be precise and accurate. If unsure, ask for clarification.
- For Arabic names and data, use LIKE with appropriate wildcards when searching text fields.";
        }

        private string GetRelevantSchema(string fullSchema, string question)
        {
            // قاموس الكلمات المفتاحية للجداول
            var tableKeywords = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["Clients"] = new[] { "عميل", "العملاء", "عميل", "زبون", "الزبائن" },
                ["Suppliers"] = new[] { "مورد", "الموردين", "مورد", "تاجر", "التجار" },
                ["Projects"] = new[] { "مشروع", "المشاريع", "مشروع" },
                ["Treasury"] = new[] { "خزينة", "خزينة", "كاش", "كاش", "صندوق", "الصندوق" },
                ["OfficeAccounts"] = new[] { "حساب", "حسابات", "بنك", "بنك", "كاش", "كاش" },
                ["Contracts"] = new[] { "عقد", "العقود", "عقد", "اتفاق", "الاتفاقيات" },
                ["Employees"] = new[] { "موظف", "الموظفين", "موظف", "عامل", "العمال" },
                ["Transactions"] = new[] { "معاملة", "المعاملات", "معاملة", "حركة", "الحركات", "مصروف", "إيراد" },
                ["PurchaseInvoices"] = new[] { "فاتورة", "الفواتير", "فاتورة", "شراء", "مشتريات" },
                ["SalesInvoices"] = new[] { "فاتورة", "الفواتير", "فاتورة", "بيع", "مبيعات" },
                ["Tasks"] = new[] { "مهمة", "المهام", "مهمة", "وظيفة", "الوظائف" },
                ["SiteProjects"] = new[] { "موقع", "المواقع", "موقع", "مبنى", "المباني" },
                ["WorkflowSteps"] = new[] { "خطوة", "الخطوات", "خطوة", "مرحلة", "المراحل" }
            };

            // البحث عن الجداول ذات الصلة
            var relevantTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in tableKeywords)
            {
                foreach (var keyword in kvp.Value)
                {
                    if (question.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    {
                        relevantTables.Add(kvp.Key);
                        break;
                    }
                }
            }

            // إذا لم يتم العثور على جداول ذات صلة، أرسل الـ schema الكامل
            if (relevantTables.Count == 0)
                return fullSchema;

            // تصفية الـ schema للجداول ذات الصلة فقط
            // الـ schema بصيغة: Clients(Id INTEGER, Name TEXT, ...)
            var picked = fullSchema.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(l =>
                {
                    var i = l.IndexOf('(');
                    return i > 0 && relevantTables.Contains(l[..i].Trim());
                })
                .ToList();

            return picked.Count > 0 ? string.Join("\n", picked) : fullSchema;
        }

        private string BuildAnswerPrompt(string question, string sql, string data)
        {
            return $@"أنت مساعد ذكي متخصص لنظام محاسبة هندسي مصري. أجب عن سؤال المستخدم اعتماداً على نتيجة الاستعلام فقط.

السؤال: {question}

الاستعلام الذي نُفّذ:
{sql}

النتيجة:
{data}

التعليمات المهمة:
- اعرض الأرقام الموجودة في النتيجة فقط. لا تفسّر ولا تربط بإجابات سابقة ولا تذكر إجمالي سابق.
- لو النتيجة لا تكفي للإجابة، قل ذلك صراحة.
- أجب بالعربية الفصحى البسيطة ووضوح واختصار.
- اذكر الأرقام والأسماء والقيم كما وردت في النتيجة بدقة.
- لا تخترع أي بيانات غير موجودة في النتيجة. إذا كانت النتيجة فارغة فقل ذلك بوضوح.
- اكتب نصاً عادياً بدون تنسيق Markdown (بدون نجوم أو عناوين).
- إذا كانت النتيجة تحتوي أرقام مالية، اذكرها مع العملة (جنيه مصري - ج.م).
- استخدم المصطلحات الهندسية والمحاسبية المصرية الصحيحة.
- كن دقيقاً في الحسابات والتواريخ.";
        }

        private string BuildChatPrompt(string question)
        {
            return $@"أنت مساعد ذكي متخصص لنظام محاسبة هندسي مصري. {BusinessNotes}

المحادثة السابقة:
{HistoryText()}

رسالة المستخدم: {question}

التعليمات:
- أجب بالعربية الفصحى البسيطة باختصار ووضوح.
- استخدم المصطلحات الهندسية والمحاسبية المصرية الصحيحة.
- أجب بنص عادي بدون تنسيق Markdown (بدون نجوم أو عناوين).
- إذا كان السؤال يحتاج بيانات من قاعدة البيانات ولا تعرفها، اطلب منه صياغة سؤاله بشكل أدق.
- كن دقيقاً ومحترفاً في إجاباتك.

إذا كانت الصور تحتوي على مستندات مثل محضر استلام أو كارت وصف، استخرج البيانات التالية بصيغة JSON فقط:
{{
  ""اسم_العميل"": "",
  ""رقم_العميل"": "",
  ""العنوان"": "",
  ""رقم_الهاتف"": "",
  ""رقم_الباقة"": ""
}}

لا تكتب استعلامات SQL. فقط استخرج البيانات بصيغة JSON إن أمكن.";
        }

        private string HistoryText()
        {
            if (_history.Count == 0) return "(لا يوجد)";
            var sb = new StringBuilder();
            foreach (var h in _history)
            {
                sb.AppendLine("User: " + h.question);
                sb.AppendLine("Assistant: " + h.answer);
            }
            return sb.ToString();
        }

        private async Task<string> GetSchemaAsync()
        {
            if (_schemaCache != null) return _schemaCache;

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
                    if (!tables.TryGetValue(t, out var cols)) tables[t] = cols = new List<string>();
                    cols.Add($"{r.GetString(1)} {r.GetString(2)}");
                }

            _schemaCache = string.Join("\n", tables.Select(kv => $"{kv.Key}({string.Join(", ", kv.Value)})"));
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
                
                var table = new DataTable();
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    table.Columns.Add(reader.GetName(i));
                }

                var sb = new StringBuilder();
                var headers = new List<string>();
                for (int i = 0; i < reader.FieldCount; i++) headers.Add(reader.GetName(i));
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
                    for (int i = 0; i < reader.FieldCount; i++)
                    {
                        var value = reader.IsDBNull(i) ? "NULL" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture);
                        values.Add(value);
                        row[i] = FormatValue(value, question);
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
                reason = "Query must start with SELECT or WITH.";
                return false;
            }
            if (sql.Contains(";"))
            {
                reason = "Only a single statement is allowed (no semicolons).";
                return false;
            }
            if (Regex.IsMatch(sql, @"\b(INSERT|UPDATE|DELETE|DROP|ALTER|CREATE|ATTACH|DETACH|PRAGMA|VACUUM|REINDEX)\b", RegexOptions.IgnoreCase))
            {
                reason = "Only read-only queries are allowed.";
                return false;
            }

            // منع الاستعلام من جداول حساسة فعلياً
            foreach (var table in SensitiveTables)
            {
                if (Regex.IsMatch(sql, $@"\b{table}\b", RegexOptions.IgnoreCase))
                {
                    reason = $"Access to table '{table}' is not allowed.";
                    return false;
                }
            }

            return true;
        }

        private async Task<(string? text, string? error)> CallGeminiAsync(string prompt, double temperature, CancellationToken cancellationToken, List<string>? imagePaths = null, int maxRetries = 3, string? model = null, bool sqlMode = false)
        {
            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                try
                {
                    var result = await CallGeminiInternalAsync(prompt, temperature, cancellationToken, imagePaths, model);
                    if (result.error == null)
                        return result;

                    // إعادة المحاولة عند حد الاستخدام، عدم توفر الخدمة، أو أخطاء السيرفر
                    if (result.error.Contains("تجاوز حد الاستخدام") ||
                        result.error.Contains("غير متاحة مؤقتاً") ||
                        result.error.Contains("429") ||
                        result.error.Contains("503") ||
                        result.error.Contains("500"))
                    {
                        if (attempt < maxRetries - 1)
                        {
                            await Task.Delay(1500 * (attempt + 1), cancellationToken);
                            continue;
                        }
                    }

                    return result;
                }
                catch (HttpRequestException ex) when (attempt < maxRetries - 1)
                {
                    LogError($"HTTP Error (attempt {attempt + 1}): {ex.Message}");
                    await Task.Delay(1000 * (attempt + 1), cancellationToken);
                }
                catch (TaskCanceledException)
                {
                    return (null, "تم إلغاء العملية.");
                }
            }

            return (null, "فشلت جميع محاولات الاتصال.");
        }

        private async Task<(string? text, string? error)> CallGeminiInternalAsync(string prompt, double temperature, CancellationToken cancellationToken, List<string>? imagePaths = null, string? model = null, bool sqlMode = false)
        {
            var messageParts = new List<object> { new { text = prompt } };

            // إضافة الصور المتعددة إذا وجدت
            if (imagePaths != null && imagePaths.Count > 0)
            {
                foreach (var imagePath in imagePaths)
                {
                    if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
                    {
                        try
                        {
                            var imageBytes = File.ReadAllBytes(imagePath);
                            var base64Image = Convert.ToBase64String(imageBytes);
                            var mimeType = GetMimeType(imagePath);

                            messageParts.Add(new
                            {
                                inline_data = new
                                {
                                    mime_type = mimeType,
                                    data = base64Image
                                }
                            });
                        }
                        catch (Exception ex)
                        {
                            LogError($"Error loading image {imagePath}: {ex.Message}");
                        }
                    }
                }
            }

            var requestBody = new
            {
                systemInstruction = sqlMode ? new { parts = new[] { new { text = BuildSystemInstruction() } } } : null,
                contents = new[] { new { parts = messageParts.ToArray() } },
                generationConfig = new { temperature, thinkingConfig = new { thinkingBudget = 0 } }
            };
            var json = JsonSerializer.Serialize(requestBody);

            var models = _workingModel != null
                ? new List<string> { _workingModel }
                : await GetCandidateModelsAsync(cancellationToken);

            // قائمة احتياطية من النماذج الحالية (أحدث نسخة)
            if (models.Count == 0)
            {
                models = new List<string> 
                { 
                    "models/gemini-flash-latest",      // alias دايمًا بيشاور على أحدث Flash
                    "models/gemini-flash-lite-latest" // نموذج احتياطي أخف
                };
            }

            if (models.Count == 0)
                return (null, "تعذر الحصول على قائمة النماذج. تأكد من صحة المفتاح والاتصال بالإنترنت.");

            string lastError = null;
            int maxRetries = 3; // زيادة المحاولات من 2 إلى 3

            foreach (var modelName in models)
            {
                for (int attempt = 0; attempt < maxRetries; attempt++)
                {
                    using var content = new StringContent(json, Encoding.UTF8, "application/json");
                    using var request = NewRequest(HttpMethod.Post, $"{BaseUrl}{modelName}:generateContent", content);
                    using var response = await _httpClient.SendAsync(request, cancellationToken);
                    var body = await response.Content.ReadAsStringAsync();

                    if (response.IsSuccessStatusCode)
                    {
                        _workingModel = modelName;
                        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                        var result = JsonSerializer.Deserialize<GeminiResponse>(body, options);
                        var parts = result?.candidates?.FirstOrDefault()?.content?.parts;
                        var text = parts == null ? null : string.Concat(parts.Select(p => p.text));
                        return string.IsNullOrWhiteSpace(text)
                            ? (null!, "لم أتمكن من الحصول على إجابة")
                            : (text.Trim(), null!);
                    }

                    LogError($"Model={modelName} Status={(int)response.StatusCode} Body={body}");
                    lastError = FriendlyError(response.StatusCode);

                    var code = (int)response.StatusCode;
                    if (_workingModel == modelName) _workingModel = null;

                    // 503 / 429 / 5xx: استنى شوية وحاول تاني بنفس الموديل
                    if (code == 429 || code >= 500)
                    {
                        await Task.Delay(2000 * (attempt + 1), cancellationToken);
                        continue;
                    }

                    break; // 404 أو 400 أو غيرها: انتقل للموديل التالي
                }
            }

            return (null!, lastError ?? "حدث خطأ غير معروف.");
        }

        private async Task<List<string>> GetCandidateModelsAsync(CancellationToken cancellationToken)
        {
            // فحص الـ cache المحلي (صلاحية يوم واحد)
            if (File.Exists(ModelsCacheFile))
            {
                try
                {
                    var cacheJson = await File.ReadAllTextAsync(ModelsCacheFile);
                    var cacheDoc = JsonDocument.Parse(cacheJson);
                    var cacheTime = cacheDoc.RootElement.GetProperty("timestamp").GetDateTime();
                    
                    if ((DateTime.Now - cacheTime).TotalDays < 1)
                    {
                        var cachedModels = cacheDoc.RootElement.GetProperty("models");
                        var cachedResult = new List<string>();
                        foreach (var m in cachedModels.EnumerateArray())
                        {
                            var modelName = m.GetString() ?? string.Empty;
                            if (modelName.Contains("flash", StringComparison.OrdinalIgnoreCase))
                            {
                                cachedResult.Add(modelName);
                            }
                        }
                        return cachedResult;
                    }
                }
                catch
                {
                    // تجاهل أخطاء الـ cache
                }
            }

            var result = new List<string>();
            try
            {
                using var request = NewRequest(HttpMethod.Get, BaseUrl + "models?pageSize=100");
                var response = await _httpClient.SendAsync(request, cancellationToken);
                var body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    LogError($"ListModels Status={(int)response.StatusCode} Body={body}");
                    return result;
                }

                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("models", out var modelsEl)) return result;

                string[] excluded = { "image", "tts", "live", "audio", "embedding", "exp", "thinking", "robotics", "computer", "gemma" };

                foreach (var m in modelsEl.EnumerateArray())
                {
                    var name = m.GetProperty("name").GetString();
                    if (string.IsNullOrEmpty(name)) continue;
                    // قبول أي نموذج text-only أو text + image
                    if (excluded.Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase))) continue;

                    if (m.TryGetProperty("supportedGenerationMethods", out var methods) &&
                        methods.EnumerateArray().Any(x => x.GetString() == "generateContent"))
                    {
                        result.Add(name);
                    }
                }

                // حفظ النتيجة في الـ cache
                try
                {
                    var cacheData = new
                    {
                        timestamp = DateTime.Now,
                        models = result
                    };
                    var cacheJson = JsonSerializer.Serialize(cacheData);
                    await File.WriteAllTextAsync(ModelsCacheFile, cacheJson);
                }
                catch
                {
                    // تجاهل أخطاء الحفظ
                }
            }
            catch (Exception ex)
            {
                LogError("ListModels: " + ex);
            }

            // تثبيت الترتيب: Flash فقط (عادي أولاً ثم Lite ثم Preview)
            var sorted = result
                .Where(x => x.Contains("flash", StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.Contains("lite", StringComparison.OrdinalIgnoreCase))
                .ThenBy(x => x.Contains("preview", StringComparison.OrdinalIgnoreCase))
                .ThenBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .ToList();

            return sorted;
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
                case 503: return "النموذج مشغول حالياً بسبب الطلب العالي. نحاول نموذج آخر...";
                default:
                    return (int)status >= 500
                        ? "خدمة Google غير متاحة مؤقتاً. حاول لاحقاً."
                        : $"حدث خطأ ({(int)status}). التفاصيل محفوظة في ملف السجل.";
            }
        }

        private static void LogError(string message)
        {
            try
            {
                Directory.CreateDirectory(AppFolder);
                File.AppendAllText(Path.Combine(AppFolder, "ai-errors.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch (Exception ex) { App.LogException(ex, "WriteAIErrorLog"); }
        }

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

        // دالة لتنفيذ استعلام تعديل/إضافة على قاعدة البيانات
        public async Task<(bool success, string? error)> ExecuteNonQueryAsync(string sql)
        {
            if (!_hasKey)
                return (false, "لم يتم العثور على مفتاح Gemini.");

            if (!IsSafeNonQuery(sql, out var reason))
                return (false, reason);

            try
            {
                using var ctx = new AppDbContext();
                var connection = ctx.Database.GetDbConnection();
                await connection.OpenAsync();

                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.CommandTimeout = 30;

                var rowsAffected = await command.ExecuteNonQueryAsync();
                connection.Close();

                return (true, $"تم تنفيذ العملية بنجاح. تأثر {rowsAffected} صفوف.");
            }
            catch (Exception ex)
            {
                LogError($"ExecuteNonQuery error: {ex.Message}");
                return (false, $"حدث خطأ: {ex.Message}");
            }
        }

        private static bool IsSafeNonQuery(string sql, out string reason)
        {
            reason = null;

            if (string.IsNullOrWhiteSpace(sql))
            {
                reason = "الاستعلام فارغ.";
                return false;
            }

            // السماح بـ INSERT, UPDATE, DELETE
            if (!Regex.IsMatch(sql, @"^\s*(INSERT|UPDATE|DELETE)\b", RegexOptions.IgnoreCase))
            {
                reason = "يُسمح فقط بعمليات INSERT, UPDATE, DELETE.";
                return false;
            }

            // منع العمليات الخطرة
            if (Regex.IsMatch(sql, @"\b(DROP|ALTER|CREATE|TRUNCATE|VACUUM|REINDEX|ATTACH|DETACH)\b", RegexOptions.IgnoreCase))
            {
                reason = "عمليات التعديل على الهيكل غير مسموحة.";
                return false;
            }

            // منع عمليات متعددة
            if (sql.Contains(";"))
            {
                reason = "يُسمح بعملية واحدة فقط.";
                return false;
            }

            // منع التعديل على جداول حساسة (نفس قائمة الحظر المستخدمة في مسار القراءة IsSafeSelect)
            foreach (var table in SensitiveTables)
            {
                if (Regex.IsMatch(sql, $@"\b{table}\b", RegexOptions.IgnoreCase))
                {
                    reason = $"غير مسموح بالتعديل على جدول '{table}'.";
                    return false;
                }
            }

            // جداول أتعاب الإشراف: الكتابة عبر الخدمة المخصصة فقط (دفتر Append-only)
            foreach (var table in WriteProtectedTables)
            {
                if (Regex.IsMatch(sql, $@"\b{table}\b", RegexOptions.IgnoreCase))
                {
                    reason = $"غير مسموح بالتعديل على جدول '{table}' من المحادثة — تُدار أتعاب الإشراف من شاشات المشاريع والعقود فقط.";
                    return false;
                }
            }

            // إلزام وجود شرط WHERE في UPDATE و DELETE لمنع تعديل أو حذف جميع الصفوف
            if (Regex.IsMatch(sql, @"^\s*(UPDATE|DELETE)\b", RegexOptions.IgnoreCase) &&
                !Regex.IsMatch(sql, @"\bWHERE\b", RegexOptions.IgnoreCase))
            {
                reason = "عمليات UPDATE و DELETE تتطلب وجود شرط WHERE.";
                return false;
            }

            return true;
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
            var examples = LoadExamples();
            examples.Add(new ExampleEntry { Question = question, Sql = sql });
            try
            {
                var json = JsonSerializer.Serialize(examples, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(ExamplesFile, json);
            }
            catch (Exception ex) { App.LogException(ex, "SaveExamples"); }
        }

        private static string GetRelevantExamples(string question)
        {
            var examples = LoadExamples();
            if (examples.Count == 0) return string.Empty;

            var questionWords = NormalizeQ(question).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var scored = examples.Select(ex =>
            {
                var exWords = NormalizeQ(ex.Question).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var common = questionWords.Intersect(exWords).Count();
                return (ex, common);
            })
            .Where(x => x.common > 0)
            .OrderByDescending(x => x.common)
            .Take(5)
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
