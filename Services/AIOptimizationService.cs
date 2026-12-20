using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خدمة تحسينات الأداء للمساعد الذكي
    /// </summary>
    public class AIOptimizationService
    {
        private const int MaxHistoryMessages = 10;
        private const int MaxCacheSize = 100;
        private const int CacheExpiryHours = 24;

        private readonly string _cacheFilePath;
        private readonly Dictionary<string, CacheEntry> _memoryCache;
        private readonly Dictionary<string, DateTime> _questionTimestamps;

        public AIOptimizationService()
            : this(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TripleA", "ai_cache.json"))
        {
        }

        internal AIOptimizationService(string cacheFilePath)
        {
            _cacheFilePath = cacheFilePath;
            _memoryCache = new Dictionary<string, CacheEntry>();
            _questionTimestamps = new Dictionary<string, DateTime>();

            LoadCacheFromFile();
        }

        // مفتاح الكاش مربوط بالدور: إجابة خُزّنت في جلسة مدير
        // لا تُخدم أبدًا لدور آخر على الجهاز نفسه، ولو تشابه
        // السؤال حرفيًا. غياب الجلسة مفتاحه مستقل أيضًا.
        // وسؤال الفترة النسبية (اليوم/أمس/هذا الشهر/القادمة)
        // مفتاحه يحمل تاريخ اليوم، فإجابة أمس لا تُخدم اليوم
        // ولو لم تنتهِ صلاحيتها الزمنية بعد.
        private static string CacheKey(string question, UserRole? role) =>
            CacheKey(question, role, DateTime.Today);

        internal static string CacheKey(string question, UserRole? role, DateTime today) =>
            $"{role?.ToString() ?? "NoSession"}|" +
            (IsRelativePeriodQuestion(question)
                ? today.ToString("yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture) + "|"
                : string.Empty) +
            NormalizeQuestion(question);

        /// <summary>سؤال فترة نسبية تتغير إجابته بتغير اليوم/الشهر.</summary>
        internal static bool IsRelativePeriodQuestion(string? question)
        {
            if (string.IsNullOrWhiteSpace(question)) return false;
            string q = ArabicTextNormalizer.NormalizeForSearch(question);
            string[] markers =
            {
                "اليوم", "امس", "بالامس", "هذا الشهر", "الشهر ده",
                "الشهر الحالي", "هذا الاسبوع", "الاسبوع ده",
                "القادمه", "القادم", "الجايه", "الجاي", "قريبا",
                "حاليا", "الان", "دلوقتي", "هذا العام", "السنه دي"
            };
            return markers.Any(m => q.Contains(
                ArabicTextNormalizer.NormalizeForSearch(m),
                StringComparison.Ordinal));
        }

        /// <summary>
        /// سؤال متقلب الإجابة: مالي أو عدد أو فترة نسبية —
        /// صلاحية كاشه دقيقتان فقط لا 24 ساعة، فلا يخدم عدد
        /// عملاء أو إجمالي شهر قديمًا بعد تغير البيانات.
        /// </summary>
        internal static bool IsVolatileQuestion(string? question)
        {
            if (string.IsNullOrWhiteSpace(question)) return false;
            if (IsRelativePeriodQuestion(question)) return true;
            string q = ArabicTextNormalizer.NormalizeForSearch(question);
            string[] markers =
            {
                "كم", "عدد", "اجمالي", "مجموع", "رصيد", "مبلغ",
                "مصروف", "مصاريف", "ايراد", "دفع", "سداد", "فلوس",
                "جنيه", "كاش", "بنك", "حساب", "فاتوره", "مستحقات",
                "ديون", "خزين", "وارد", "منصرف", "مدين", "مستحق"
            };
            return markers.Any(m => q.Contains(
                ArabicTextNormalizer.NormalizeForSearch(m),
                StringComparison.Ordinal));
        }

        /// <summary>صلاحية الكاش بالدقائق: دقيقتان للمتقلب.</summary>
        internal const int VolatileCacheMinutes = 2;

        private static UserRole? EffectiveRole(UserRole? role) =>
            role ?? PermissionService.CurrentRole;

        /// <summary>
        /// تصنيف نوع السؤال
        /// </summary>
        public QuestionClass ClassifyQuestion(string question)
        {
            var q = question.ToLower().Trim();

            // أسئلة الأرقام البسيطة (رصيد، عدد، إجمالي)
            if (Regex.IsMatch(q, @"كم|عدد|إجمالي|مجموع|الرصيد|النسبة|النسبة المئوية"))
            {
                if (Regex.IsMatch(q, @"العملاء|الموظفين|المشاريع|الموردين|العقود"))
                    return QuestionClass.SimpleCount;
                return QuestionClass.SimpleQuery;
            }

            // أسئلة SQL معقدة
            if (Regex.IsMatch(q, @"حيث|الذين|المتأخرة|المنتهية|المعلقة|النشطة|متوقفة"))
                return QuestionClass.ComplexQuery;

            // إضافة/تعديل
            if (Regex.IsMatch(q, @"أضف|إضافة|عدل|تعديل|حذف|تحديث|إنشاء"))
                return QuestionClass.Mutation;

            // تحليل وتقارير
            if (Regex.IsMatch(q, @"تحليل|تقرير|مقارنة|فرق|تقييم|أداء"))
                return QuestionClass.Analysis;

            // محادثة عامة
            if (Regex.IsMatch(q, @"هاي|هلا|مرحبا|أهلا|شكرا|مساعدة|مين انت"))
                return QuestionClass.SmallTalk;

            // OCR/صور
            if (Regex.IsMatch(q, @"صورة|مرفق|فاتورة|إيصال|عقد"))
                return QuestionClass.OCR;

            return QuestionClass.General;
        }

        /// <summary>
        /// بناء Context Window ذكي (آخر N رسائل فقط)
        /// </summary>
        public List<(string question, string answer)> BuildSmartContext(
            List<(string question, string answer)> fullHistory,
            int maxMessages = MaxHistoryMessages)
        {
            if (fullHistory == null || fullHistory.Count == 0)
                return new List<(string, string)>();

            // أخذ آخر N رسائل فقط
            var recentMessages = fullHistory
                .TakeLast(maxMessages)
                .ToList();

            // إنشاء ملخص للرسائل القديمة إذا كانت المحادثة طويلة
            if (fullHistory.Count > maxMessages * 2)
            {
                var oldMessages = fullHistory
                    .Take(fullHistory.Count - maxMessages)
                    .ToList();

                var summary = SummarizeHistory(oldMessages);
                var result = new List<(string, string)>();
                result.Add(("ملخص المحادثة السابقة", summary));
                result.AddRange(recentMessages);
                return result;
            }

            return recentMessages;
        }

        /// <summary>
        /// ملخص سجل المحادثة
        /// </summary>
        private string SummarizeHistory(List<(string question, string answer)> history)
        {
            if (history.Count == 0) return "";

            var summary = new StringBuilder();
            summary.AppendLine($"السجل يحتوي على {history.Count} رسالة.");

            // استخراج المواضيع الرئيسية
            var topics = history
                .Select(h => ClassifyQuestion(h.question))
                .GroupBy(t => t)
                .Select(g => $"{g.Key}: {g.Count()}")
                .ToList();

            if (topics.Count > 0)
                summary.AppendLine($"المواضيع: {string.Join(", ", topics)}");

            // آخر سؤال مهم
            var lastImportant = history
                .LastOrDefault(h => ClassifyQuestion(h.question) != QuestionClass.SmallTalk);

            if (lastImportant.question != null)
            {
                summary.AppendLine($"آخر موضوع: {lastImportant.question.Substring(0, Math.Min(50, lastImportant.question.Length))}...");
            }

            return summary.ToString();
        }

        /// <summary>
        /// التحقق من الـ Cache المحلي
        /// </summary>
        public bool TryGetFromCache(string question, out CacheEntry entry,
            UserRole? role = null)
        {
            var effectiveRole = EffectiveRole(role);
            // سؤال رواتب لا يُخدم من الكاش لغير المدير أبدًا، حتى
            // لو خُزّنت إجابته قبل هذا الحارس أو بـSQL لا يذكر
            // جدول الموظفين (راتب من مصروفات المكتب مثلًا)
            if (!AiSensitiveDataGuard.CanSeeEmployeePayroll(effectiveRole)
                && AiSensitiveDataGuard.QuestionMayExposePayroll(question))
            {
                entry = null;
                return false;
            }
            var key = CacheKey(question, effectiveRole);

            // التحقق من الذاكرة أولاً
            if (_memoryCache.TryGetValue(key, out var memoryEntry))
            {
                if (!IsCacheExpired(memoryEntry))
                {
                    entry = memoryEntry;
                    return true;
                }
                _memoryCache.Remove(key);
            }

            entry = null;
            return false;
        }

        /// <summary>
        /// إضافة إلى الـ Cache
        /// </summary>
        public void AddToCache(string question, string answer, DataTable? table = null,
            string? sql = null, UserRole? role = null)
        {
            // كاش الحساس معطَّل لأي دور: سؤال/إجابة/‏SQL/جدول قد
            // يحمل رواتب لا يُخزَّن أصلًا، فلا يبقى على القرص
            // ليُخدم لاحقًا لدور آخر. فحص SQL بدور موظف يجعله
            // يلتقط ذكر جدول الموظفين وأعمدة الرواتب معًا.
            if (AiSensitiveDataGuard.QuestionMayExposePayroll(question)
                || AiSensitiveDataGuard.TextMayExposePayroll(answer)
                || AiSensitiveDataGuard.SqlMayExposePayroll(sql, UserRole.Employee)
                || (table != null && table.Columns.Cast<DataColumn>()
                    .Any(c => AiSensitiveDataGuard.IsPayrollColumn(c.ColumnName))))
            {
                return;
            }
            var effectiveRole = EffectiveRole(role);
            var key = CacheKey(question, effectiveRole);
            var entry = new CacheEntry
            {
                Question = question,
                Answer = answer,
                TableData = table != null ? SerializeTable(table) : null,
                Sql = sql,
                CreatedAt = DateTime.Now,
                QuestionClass = ClassifyQuestion(question),
                RoleBucket = effectiveRole?.ToString() ?? "NoSession"
            };

            _memoryCache[key] = entry;

            // إبقاء الـ Cache محدوداً
            if (_memoryCache.Count > MaxCacheSize)
            {
                var oldest = _memoryCache
                    .OrderBy(kvp => kvp.Value.CreatedAt)
                    .First();
                _memoryCache.Remove(oldest.Key);
            }

            SaveCacheToFile();
        }

        /// <summary>
        /// تطبيع السؤال (للمقارنة في الـ Cache)
        /// </summary>
        private static string NormalizeQuestion(string question) =>
            ArabicTextNormalizer.Normalize(question,
                ArabicNormalizeOptions.Trim
                | ArabicNormalizeOptions.LowerCurrentCulture
                | ArabicNormalizeOptions.RemoveSpacesAndQuestionMarks);

        /// <summary>
        /// التحقق من انتهاء صلاحية الـ Cache
        /// </summary>
        private bool IsCacheExpired(CacheEntry entry) =>
            IsCacheExpired(entry, DateTime.Now);

        internal static bool IsCacheExpired(CacheEntry entry, DateTime now)
        {
            double ageMinutes = (now - entry.CreatedAt).TotalMinutes;
            if (ageMinutes < 0) return true; // ساعة رجعت للخلف: لا ثقة
            return IsVolatileQuestion(entry.Question)
                ? ageMinutes > VolatileCacheMinutes
                : ageMinutes > CacheExpiryHours * 60;
        }

        /// <summary>
        /// ضغط الصورة قبل الإرسال
        /// </summary>
        public async Task<byte[]> CompressImageAsync(byte[] imageBytes, int maxWidth = 1024, int quality = 85)
        {
            try
            {
                // استخدام System.Drawing.Windows.Media.Imaging لضغط الصور
                await Task.CompletedTask;

                // تحويل bytes إلى BitmapImage
                var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                using (var stream = new System.IO.MemoryStream(imageBytes))
                {
                    bitmap.BeginInit();
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                }

                // الحساب لضغط الحجم
                if (bitmap.PixelWidth > maxWidth)
                {
                    var scale = (double)maxWidth / bitmap.PixelWidth;
                    var newHeight = (int)(bitmap.PixelHeight * scale);

                    var resized = new System.Windows.Media.Imaging.TransformedBitmap(
                        bitmap,
                        new System.Windows.Media.ScaleTransform(scale, scale));

                    using (var outStream = new System.IO.MemoryStream())
                    {
                        var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder();
                        encoder.QualityLevel = quality;
                        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(resized));
                        encoder.Save(outStream);
                        return outStream.ToArray();
                    }
                }

                return imageBytes;
            }
            catch
            {
                // في حالة الفشل، نرجع الصورة الأصلية
                return imageBytes;
            }
        }

        /// <summary>
        /// تحويل الصورة للرمادي لـ OCR (Text-only)
        /// </summary>
        public byte[] ConvertToGrayscale(byte[] imageBytes)
        {
            try
            {
                var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                using (var stream = new System.IO.MemoryStream(imageBytes))
                {
                    bitmap.BeginInit();
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                }

                // تحويل إلى رمادي
                var grayscale = new System.Windows.Media.Imaging.FormatConvertedBitmap();
                grayscale.BeginInit();
                grayscale.Source = bitmap;
                grayscale.DestinationFormat = System.Windows.Media.PixelFormats.Gray8;
                grayscale.EndInit();

                using (var outStream = new System.IO.MemoryStream())
                {
                    var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder();
                    encoder.QualityLevel = 75;
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(grayscale));
                    encoder.Save(outStream);
                    return outStream.ToArray();
                }
            }
            catch
            {
                return imageBytes;
            }
        }

        /// <summary>
        /// تقدير عدد التوكنز للنص
        /// </summary>
        public int EstimateTokens(string text)
        {
            // تقدير تقريبي: 1 token ≈ 4 أحرف للعربية
            return (int)Math.Ceiling(text.Length / 4.0);
        }

        /// <summary>
        /// تقسيم النص إذا كان طويلاً جداً
        /// </summary>
        public List<string> SplitTextIfTooLong(string text, int maxTokens = 8000)
        {
            if (EstimateTokens(text) <= maxTokens)
                return new List<string> { text };

            // تقسيم النص إلى أجزاء
            var parts = new List<string>();
            var words = text.Split(' ');
            var currentPart = new StringBuilder();
            var currentTokens = 0;

            foreach (var word in words)
            {
                var wordTokens = EstimateTokens(word);
                if (currentTokens + wordTokens > maxTokens && currentPart.Length > 0)
                {
                    parts.Add(currentPart.ToString());
                    currentPart.Clear();
                    currentTokens = 0;
                }
                currentPart.Append(word).Append(' ');
                currentTokens += wordTokens;
            }

            if (currentPart.Length > 0)
                parts.Add(currentPart.ToString());

            return parts;
        }

        // اختيار النموذج لم يعد هنا: توجيه حسب التعقيد كان كودًا
        // ميتًا بنماذج قديمة، والنماذج الآن مثبتة في AiSpeedPolicy
        // (Flash كامل للـSQL وFlash-Lite للصياغة) بلا اكتشاف.

        /// <summary>
        /// حفظ الـ Cache في ملف
        /// </summary>
        private void SaveCacheToFile()
        {
            try
            {
                var json = JsonSerializer.Serialize(_memoryCache);
                string? folder = Path.GetDirectoryName(_cacheFilePath);
                if (!string.IsNullOrEmpty(folder))
                    Directory.CreateDirectory(folder);
                File.WriteAllText(_cacheFilePath, json);
            }
            catch { }
        }

        /// <summary>
        /// تحميل الـ Cache من ملف
        /// </summary>
        private void LoadCacheFromFile()
        {
            try
            {
                if (File.Exists(_cacheFilePath))
                {
                    var json = File.ReadAllText(_cacheFilePath);
                    var cache = JsonSerializer.Deserialize<Dictionary<string, CacheEntry>>(json);
                    if (cache != null)
                    {
                        bool purged = false;
                        foreach (var kvp in cache.ToList())
                        {
                            // تنقية عند التحميل: إدخالات ما قبل مفتاح
                            // الدور، وأي إدخال قد يحمل رواتب سؤالًا أو
                            // إجابة أو SQL، تُحذف ولا تُخدم لأحد
                            bool legacyKey = !kvp.Key.Contains('|')
                                || string.IsNullOrEmpty(kvp.Value.RoleBucket)
                                // مفتاح فترة نسبية بتاريخ غير اليوم
                                // (أو بلا تاريخ من نسخة أقدم): لا يُخدم
                                || (IsRelativePeriodQuestion(kvp.Value.Question)
                                    && !kvp.Key.Contains(
                                        "|" + DateTime.Today.ToString(
                                            "yyyy-MM-dd",
                                            System.Globalization.CultureInfo.InvariantCulture)
                                        + "|"));
                            bool sensitive =
                                AiSensitiveDataGuard.QuestionMayExposePayroll(kvp.Value.Question)
                                || AiSensitiveDataGuard.TextMayExposePayroll(kvp.Value.Answer)
                                || AiSensitiveDataGuard.SqlMayExposePayroll(
                                    kvp.Value.Sql, UserRole.Employee);
                            if (legacyKey || sensitive || IsCacheExpired(kvp.Value))
                            {
                                purged = true;
                                continue;
                            }
                            _memoryCache[kvp.Key] = kvp.Value;
                        }
                        // إعادة كتابة الملف منقّى حتى لا تبقى
                        // الإجابات الحساسة على القرص
                        if (purged)
                            SaveCacheToFile();
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// تسلسل DataTable
        /// </summary>
        private string SerializeTable(DataTable table)
        {
            try
            {
                var rows = new List<Dictionary<string, object>>();
                foreach (DataRow row in table.Rows)
                {
                    var rowData = new Dictionary<string, object>();
                    foreach (DataColumn col in table.Columns)
                    {
                        rowData[col.ColumnName] = row[col];
                    }
                    rows.Add(rowData);
                }
                return JsonSerializer.Serialize(rows);
            }
            catch
            {
                return "[]";
            }
        }

        /// <summary>
        /// إلغاء تسلسل DataTable
        /// </summary>
        public DataTable? DeserializeTable(string json)
        {
            try
            {
                var rows = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(json);
                if (rows == null || rows.Count == 0) return null;

                var table = new DataTable();
                foreach (var colName in rows[0].Keys)
                {
                    table.Columns.Add(colName);
                }

                foreach (var row in rows)
                {
                    var dataRow = table.NewRow();
                    foreach (var kvp in row)
                    {
                        dataRow[kvp.Key] = kvp.Value?.ToString() ?? "";
                    }
                    table.Rows.Add(dataRow);
                }

                return table;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// مسح الـ Cache
        /// </summary>
        public void ClearCache()
        {
            _memoryCache.Clear();
            if (File.Exists(_cacheFilePath))
                File.Delete(_cacheFilePath);
        }
    }

    /// <summary>
    /// تصنيف أنواع الأسئلة
    /// </summary>
    public enum QuestionClass
    {
        SimpleQuery,      // استعلام بسيط (كم رصيد؟)
        SimpleCount,      // عد بسيط (كم عدد؟)
        ComplexQuery,     // استعلام معقد (حيث/الذين)
        Mutation,         // إضافة/تعديل/حذف
        Analysis,         // تحليل وتقارير
        SmallTalk,        // محادثة عامة
        OCR,              // صور و OCR
        General           // عام
    }

    /// <summary>
    /// إدخال الـ Cache
    /// </summary>
    public class CacheEntry
    {
        public string Question { get; set; } = string.Empty;
        public string Answer { get; set; } = string.Empty;
        public string? TableData { get; set; }
        public string? Sql { get; set; }
        public DateTime CreatedAt { get; set; }
        public QuestionClass QuestionClass { get; set; }
        /// <summary>الدور الذي خُزّنت الإجابة في جلسته — لا تُخدم لغيره.</summary>
        public string RoleBucket { get; set; } = string.Empty;
    }
}
