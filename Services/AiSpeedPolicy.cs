// AiSpeedPolicy.cs
// سياسة سرعة المساعد الذكي (بند 7) في مكان واحد قابل للاختبار
// بلا شبكة ولا قاعدة بيانات: النماذج المثبتة، المهلة الإجمالية،
// طبقة إعادة المحاولة الواحدة، الصياغة المحلية بدل طلب ثانٍ،
// رسائل المراحل، وتقليص السياق المرسل (مخطط/ملاحظات/أمثلة/سجل).
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services
{
    internal static class AiSpeedPolicy
    {
        // ---------- النماذج المثبتة (لا اكتشاف ولا ListModels) ----------
        // الاختيار من النماذج التي كان الكود يستخدمها أصلًا:
        // توليد SQL على Flash الكامل (alias أحدث Flash) حفاظًا على
        // دقة الاستعلام، والصياغة/المحادثة على Flash-Lite الأسرع
        // لأنها إعادة صياغة عربية بسيطة لا تحتاج قوة Flash الكامل.
        // النماذج القديمة في توجيه AIOptimizationService الميت
        // (gemini-1.5-*) لم تعد تُستخدم ولا تُكتشف قائمة نماذج عند
        // كل سؤال. الاحتياطي الوحيد: إن ردّ النموذج المثبت بـ404
        // (غير متاح للحساب) تُستخدم المحاولة الثانية على النموذج
        // المثبت الآخر بدل الفشل — بلا أي اكتشاف.
        public const string SqlModel = "models/gemini-flash-latest";
        public const string AnswerModel = "models/gemini-flash-lite-latest";

        public static string AlternateModel(string model) =>
            model == SqlModel ? AnswerModel : SqlModel;

        // ---------- المهلة وإعادة المحاولة ----------
        // مهلة إجمالية واحدة للسؤال كله (SQL + تصحيح + صياغة معًا)
        // بدل 120 ثانية لكل محاولة متداخلة. كل محاولة شبكة واحدة
        // سقفها 30 ثانية حتى تبقى فرصة لمحاولة ثانية داخل المهلة،
        // وإعادة المحاولة طبقة واحدة: محاولتان كحد أقصى لكل نداء
        // وللأخطاء العابرة فقط (429/5xx/شبكة/مهلة محاولة/404
        // للنموذج البديل)، لا لخطأ مفتاح أو طلب غير صالح.
        public static readonly TimeSpan OverallDeadline = TimeSpan.FromSeconds(60);
        public static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(30);
        public const int MaxAttemptsPerCall = 2;
        private static readonly TimeSpan MinRemainingToRetry = TimeSpan.FromSeconds(3);

        public static string TimeoutMessage =>
            $"استغرق المساعد أكثر من {OverallDeadline.TotalSeconds:0} ثانية فأوقفت الطلب حتى لا تنتظر أكثر. " +
            "جرّب مرة أخرى، وإن تكرر البطء بسّط السؤال أو صغّر المرفق.";

        public const string CancelledMessage = "تم إلغاء العملية.";
        public const string SlowServiceMessage =
            "تأخر رد خدمة الذكاء الاصطناعي ولم يصل في الوقت المناسب. جرّب مرة أخرى بعد قليل.";

        public static bool IsTransientStatus(int statusCode) =>
            statusCode == 429 || statusCode >= 500;

        /// <summary>
        /// هل تستحق المحاولة الفاشلة إعادة واحدة؟ attempt صفرية
        /// الأساس؛ statusCode null يعني خطأ شبكة/مهلة محاولة/رد
        /// فارغ. 404 وحده يبدّل للنموذج المثبت الآخر.
        /// </summary>
        public static bool ShouldRetry(int attempt, int? statusCode, TimeSpan remaining)
        {
            if (attempt >= MaxAttemptsPerCall - 1) return false;
            if (remaining <= MinRemainingToRetry) return false;
            if (statusCode == null) return true;
            return IsTransientStatus(statusCode.Value) || statusCode.Value == 404;
        }

        /// <summary>انتظار قصير قبل الإعادة، يحترم Retry-After بسقف 5 ثوانٍ.</summary>
        public static TimeSpan RetryDelay(int? statusCode, TimeSpan? retryAfter)
        {
            if (statusCode == 429 && retryAfter.HasValue && retryAfter.Value > TimeSpan.Zero)
                return retryAfter.Value > TimeSpan.FromSeconds(5)
                    ? TimeSpan.FromSeconds(5) : retryAfter.Value;
            return TimeSpan.FromMilliseconds(800);
        }

        /// <summary>سقف المحاولة الواحدة: الأصغر من سقف المحاولة والمتبقي من المهلة.</summary>
        public static TimeSpan AttemptBudget(TimeSpan remaining) =>
            remaining < AttemptTimeout ? remaining : AttemptTimeout;

        // ---------- رسائل المراحل الحقيقية ----------
        public const string StagePreparingSchema = "أجهّز مخطط قاعدة البيانات لأول مرة";
        public const string StageBuildingQuery = "أحوّل سؤالك إلى استعلام على قاعدة البيانات";
        public const string StageRunningQuery = "أنفّذ الاستعلام على قاعدة البيانات";
        public const string StageFixingQuery = "الاستعلام لم يعمل، أصحّحه وأعيد التنفيذ";
        public const string StagePhrasing = "أصيغ الإجابة من النتيجة";
        public const string StageChatting = "أجهّز الرد";
        public const string StageRetrying = "الخدمة بطيئة أو مشغولة، أعيد المحاولة مرة واحدة";

        // ---------- الصياغة المحلية بدل طلب ثانٍ ----------
        private static readonly string[] AnalysisMarkers =
        {
            "حلل", "تحليل", "اشرح", "فسّر", "فسر", "لماذا",
            "استنتج", "رأيك", "توصية", "ماذا يعني", "دلالة"
        };

        /// <summary>
        /// طلب الصياغة الثاني لا يُرسل إلا لتحليل صريح طلبه
        /// المستخدم؛ في غيره يكفي الجدول المعروض وسطر محلي.
        /// </summary>
        public static bool NeedsAiPhrasing(string question, DataTable? table)
        {
            if (table == null || table.Rows.Count == 0) return false;
            var q = question ?? string.Empty;
            return AnalysisMarkers.Any(m =>
                q.Contains(m, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>سطر إجابة محلي من الجدول نفسه — بلا أي طلب شبكة.</summary>
        public static string LocalAnswer(DataTable? table, bool isFinancial,
            bool possiblyTruncated = false)
        {
            if (table == null || table.Rows.Count == 0)
                return "لا توجد نتائج مطابقة لسؤالك.";

            // الخلية المالية تصل منسقة أصلًا بلاحقة «ج.م»
            // (GeminiAIService.FormatValue)، فلا تُضاف ثانية:
            // كانت الإجابة تخرج «1,250.50 ج.م ج.م».
            string Unit(string value) =>
                isFinancial && LooksNumeric(value) &&
                !value.TrimEnd().EndsWith("ج.م", StringComparison.Ordinal)
                    ? " ج.م" : string.Empty;

            if (table.Rows.Count == 1)
            {
                var parts = table.Columns.Cast<DataColumn>()
                    .Select(c =>
                    {
                        var v = table.Rows[0][c]?.ToString() ?? string.Empty;
                        return $"{c.ColumnName}: {v}{Unit(v)}";
                    })
                    .ToArray();
                var line = string.Join(" | ", parts);
                return line.Length <= 400 ? line : line.Substring(0, 400) + "…";
            }

            return possiblyTruncated
                ? $"وجدت نتائج كثيرة، وأعرض أول {table.Rows.Count} نتيجة في الجدول التالي."
                : $"وجدت {table.Rows.Count} نتيجة، والتفاصيل في الجدول التالي.";
        }

        private static bool LooksNumeric(string value)
        {
            var v = (value ?? string.Empty).Replace(",", string.Empty)
                .Replace("ج.م", string.Empty).Trim();
            return decimal.TryParse(v,
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out _);
        }

        /// <summary>سقف بيانات النتيجة المرسلة لطلب تحليل صريح فقط.</summary>
        public static string CapDataForPrompt(string data, int maxLines = 30,
            int maxChars = 4000)
        {
            if (string.IsNullOrEmpty(data)) return string.Empty;
            var lines = data.Split('\n');
            var capped = lines.Length <= maxLines
                ? data
                : string.Join("\n", lines.Take(maxLines)) +
                  $"\n… (باقي {lines.Length - maxLines} سطرًا في الجدول المعروض)";
            return capped.Length <= maxChars
                ? capped
                : capped.Substring(0, maxChars) + "\n… (اقتُطع باقي البيانات من الطلب)";
        }

        // ---------- تقليص السياق: المخطط ----------
        // كلمات السؤال ← جداول ذات صلة، ثم جداول مصاحبة تلزم
        // للربط (عميل بلا معاملاته لا يجيب عن رصيده). إن لم يطابق
        // السؤال شيئًا يُرسل المخطط الكامل مضغوطًا بدل إرساله
        // بأنواعه كاملة أو المخاطرة بأعمدة مخترعة.
        private static readonly Dictionary<string, string[]> TableKeywords =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["Clients"] = new[] { "عميل", "العملاء", "زبون" },
                ["Transactions"] = new[] { "عميل", "العملاء", "معاملة", "المعاملات", "رصيد", "دفعة", "مدفوعات", "إيراد", "ايراد", "دخل", "مستحق", "مديونية", "ديون" },
                ["SuppliersOrContractors"] = new[] { "مورد", "الموردين", "مقاول", "المقاولين", "تاجر" },
                ["SupplierPayments"] = new[] { "مورد", "الموردين", "دفعة مورد", "مدفوعات الموردين", "مستحق", "مديونية" },
                ["PurchaseInvoices"] = new[] { "فاتورة", "الفواتير", "مشتريات", "مورد", "الموردين", "مستحق", "مديونية" },
                ["PurchaseInvoiceItems"] = new[] { "بنود الفاتورة", "أصناف الفاتورة", "اصناف الفاتورة" },
                ["SiteProjects"] = new[] { "مشروع", "المشاريع", "موقع", "المواقع" },
                ["SiteProjectStages"] = new[] { "مرحلة", "المراحل", "مشروع" },
                ["TreasuryTransactions"] = new[] { "خزينة", "كاش", "بنك", "محفظة", "عهدة", "العهد", "وارد", "منصرف", "رصيد", "مصروف", "مصاريف" },
                ["TreasuryAccounts"] = new[] { "خزينة", "حساب", "الحسابات", "كاش", "بنك", "محفظة" },
                ["LicenseContracts"] = new[] { "عقد", "العقود", "ترخيص", "التراخيص" },
                ["SupervisionContracts"] = new[] { "عقد", "العقود", "إشراف", "الاشراف" },
                ["ProfessionalLicenseContracts"] = new[] { "عقد", "العقود", "ترخيص", "التراخيص" },
                ["ProfessionalSupervisionContracts"] = new[] { "عقد", "العقود", "إشراف", "الاشراف" },
                ["ContractPayments"] = new[] { "دفعات العقود", "مدفوعات العقود", "أقساط العقود", "اقساط العقود" },
                ["Employees"] = new[] { "موظف", "الموظفين", "عامل", "راتب", "رواتب" },
                ["OfficeExpenses"] = new[] { "مصروف", "المصاريف", "مصروفات المكتب", "مصاريف المكتب" },
                ["Workflows"] = new[] { "معاملة ترخيص", "تصالح", "تصريح", "جواب", "كهرباء", "مياه" },
                ["WorkflowStages"] = new[] { "خطوة", "الخطوات" },
                ["Partners"] = new[] { "شريك", "الشركاء", "أرباح الشركاء", "ارباح الشركاء" },
                ["TodoItems"] = new[] { "مهمة", "المهام", "تذكير" },
                ["Notifications"] = new[] { "إشعار", "الإشعارات", "تنبيه", "التنبيهات" },
                ["Engineers"] = new[] { "مهندس", "المهندسين" },
                ["LicenseCostItems"] = new[] { "تكلفة الترخيص", "تكاليف الترخيص", "رسوم الترخيص" },
            };

        private static readonly Dictionary<string, string[]> Companions =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["Clients"] = new[] { "Transactions" },
                ["Transactions"] = new[] { "Clients" },
                ["SuppliersOrContractors"] = new[] { "PurchaseInvoices", "SupplierPayments" },
                ["PurchaseInvoices"] = new[] { "SuppliersOrContractors", "Clients" },
                ["SupplierPayments"] = new[] { "SuppliersOrContractors", "PurchaseInvoices" },
                ["TreasuryTransactions"] = new[] { "TreasuryAccounts" },
                ["LicenseContracts"] = new[] { "Clients" },
                ["SupervisionContracts"] = new[] { "Clients" },
                ["ProfessionalLicenseContracts"] = new[] { "Clients" },
                ["ProfessionalSupervisionContracts"] = new[] { "Clients" },
                ["ContractPayments"] = new[] { "LicenseContracts", "SupervisionContracts" },
                ["SiteProjects"] = new[] { "SiteProjectStages" },
                ["SiteProjectStages"] = new[] { "SiteProjects" },
                ["Workflows"] = new[] { "WorkflowStages" },
                ["Partners"] = new[] { "PartnerSharePeriods", "PartnerDistributions", "PartnerCurrentEntries" },
            };

        /// <summary>
        /// مخطط الجداول ذات الصلة فقط، مضغوطًا: أسماء الأعمدة
        /// وحدها إلا أعمدة الحالة/النوع/التاريخ/الدافع حيث النوع
        /// يحسم صيغة الشرط (رقم تعداد أم نص). عند غياب أي مطابقة
        /// يرجع المخطط الكامل المضغوط — فهم المخطط لا يُكسر.
        /// </summary>
        public static string SelectSchema(string fullSchema, string question)
        {
            if (string.IsNullOrWhiteSpace(fullSchema)) return string.Empty;
            var lines = fullSchema.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var byTable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines)
            {
                int i = line.IndexOf('(');
                if (i > 0) byTable[line.Substring(0, i).Trim()] = line;
            }

            var q = question ?? string.Empty;
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in TableKeywords)
            {
                if (kvp.Value.Any(k => q.Contains(k, StringComparison.OrdinalIgnoreCase)))
                    wanted.Add(kvp.Key);
            }
            // ذكر اسم جدول صراحة في السؤال يكفي لاختياره
            foreach (var table in byTable.Keys)
            {
                if (q.Contains(table, StringComparison.OrdinalIgnoreCase))
                    wanted.Add(table);
            }
            foreach (var table in wanted.ToList())
            {
                if (Companions.TryGetValue(table, out var companions))
                    foreach (var c in companions) wanted.Add(c);
            }

            var picked = lines.Where(l =>
            {
                int i = l.IndexOf('(');
                return i > 0 && wanted.Contains(l.Substring(0, i).Trim());
            }).ToList();

            var chosen = picked.Count > 0 ? picked : lines;
            return string.Join("\n", chosen.Select(CompactSchemaLine));
        }

        internal static string CompactSchemaLine(string line)
        {
            int open = line.IndexOf('(');
            int close = line.LastIndexOf(')');
            if (open <= 0 || close <= open) return line;
            var table = line.Substring(0, open).Trim();
            var columns = line.Substring(open + 1, close - open - 1)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(c => c.Trim())
                .Select(c =>
                {
                    var parts = c.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2) return c;
                    var name = parts[0];
                    bool keepType = Regex.IsMatch(name,
                        @"(Status|Type|Payer|Date|Is[A-Z])",
                        RegexOptions.IgnoreCase);
                    return keepType ? $"{name} {parts[1]}" : name;
                });
            return $"{table}({string.Join(", ", columns)})";
        }

        // ---------- تقليص السياق: ملاحظات العمل ----------
        /// <summary>
        /// من ملاحظات العمل الكاملة يُرسل ما يخص موضوع السؤال
        /// فقط (قواعد مصدر البيانات دائمًا لأنها قصيرة وتحسم
        /// الخلط بين الجداول). إن تغيّرت صياغة الملاحظات ولم
        /// تُعرف أجزاؤها ترجع كاملة — التوفير لا يكسر الفهم.
        /// </summary>
        public static string SelectBusinessNotes(string fullNotes, string question)
        {
            if (string.IsNullOrWhiteSpace(fullNotes)) return string.Empty;
            var q = question ?? string.Empty;
            bool Has(params string[] words) => words.Any(w =>
                q.Contains(w, StringComparison.OrdinalIgnoreCase));

            bool treasury = Has("خزينة", "كاش", "بنك", "محفظة", "عهدة", "العهد", "وارد", "منصرف");
            bool client = Has("عميل", "العملاء", "زبون");
            bool supplier = Has("مورد", "الموردين", "مقاول", "فاتورة", "مشتريات");
            bool incomeExpense = Has("إيراد", "ايراد", "دخل", "مصروف", "مصاريف", "ربح", "أرباح", "ارباح");
            bool balance = Has("رصيد", "مستحق", "مديونية", "ديون", "باقي", "المتبقي");
            bool employee = Has("موظف", "الموظفين", "راتب", "رواتب");
            bool financial = treasury || client || supplier || incomeExpense || balance;

            var fragments = fullNotes.Split(new[] { " - " }, StringSplitOptions.None)
                .Select(f => f.Trim()).Where(f => f.Length > 0).ToList();
            if (fragments.Count < 3) return fullNotes;

            bool recognized = false;
            var kept = new List<string>();
            foreach (var f in fragments)
            {
                bool keep;
                if (f.Contains("مصدر الحقيقة") || f.Contains("معاملات العملاء والموردين")
                    || f.Contains("لا تحسب رصيد الخزينة من Transactions")
                    || f.Contains("لا تحسب رصيد العملاء من TreasuryTransactions"))
                {
                    keep = true; recognized = true;
                }
                else if (f.Contains("رصيد العميل")) { keep = client || (balance && !supplier && !treasury); recognized = true; }
                else if (f.Contains("رصيد المورد") || f.Contains("PurchaseInvoices.Payer"))
                { keep = supplier || (balance && !client && !treasury); recognized = true; }
                else if (f.Contains("الدخل الموحّد") || f.Contains("مصروفات الأساس"))
                { keep = incomeExpense; recognized = true; }
                else if (f.Contains("رصيد الخزينة الرسمي") || f.Contains("رصيد كل حساب")
                    || f.Contains("أرصدة الحسابات في جدول") || f.Contains("حركات الخزينة الفعلية")
                    || f.Contains("لا تستخدم عمود Balance"))
                { keep = treasury || (balance && !client && !supplier); recognized = true; }
                else if (f.Contains("قيم Type")) { keep = financial; recognized = true; }
                else if (f.Contains("Employees.Status") || f.Contains("Employees.Id"))
                { keep = employee; recognized = true; }
                else if (f.Contains("Clients.ID")) { keep = client; recognized = true; }
                else if (f.Contains("SuppliersOrContractors.ID")) { keep = supplier; recognized = true; }
                else if (f.Contains("PurchaseInvoices.ID")) { keep = supplier; recognized = true; }
                else if (f.Contains("نظام محاسبة لمكتب هندسي"))
                {
                    // المقدمة العامة وحدها، بلا عناوين أقسام لاحقة
                    keep = true; recognized = true;
                    kept.Add(TrimIntro(f));
                    continue;
                }
                else
                {
                    // جزء غير معروف: يبقى للأسئلة المالية فقط
                    keep = financial;
                }
                if (keep) kept.Add(f);
            }

            if (!recognized || kept.Count == 0) return fullNotes;
            return string.Join("\n- ", kept);
        }

        private static string TrimIntro(string fragment)
        {
            int cut = fragment.IndexOf("\n\n", StringComparison.Ordinal);
            return cut > 0 ? fragment.Substring(0, cut).Trim() : fragment;
        }

        // ---------- تقليص السياق: أمثلة few-shot ----------
        /// <summary>أقرب مثالين لموضوع السؤال بدل الأمثلة كلها.</summary>
        public static string SelectFewShotExamples(string examples, string question,
            int maxExamples = 2)
        {
            if (string.IsNullOrWhiteSpace(examples)) return string.Empty;
            var blocks = Regex.Split(examples.Trim(), @"\n\s*\n")
                .Select(b => b.Trim())
                .Where(b => b.Contains("Question:"))
                .ToList();
            if (blocks.Count == 0) return examples;
            if (blocks.Count <= maxExamples)
                return "Examples:\n" + string.Join("\n\n", blocks);

            var qWords = Words(question);
            var scored = blocks
                .Select((b, i) => (block: b, index: i,
                    score: Words(b).Intersect(qWords).Count()))
                .OrderByDescending(x => x.score).ThenBy(x => x.index)
                .ToList();
            var picked = scored.Where(x => x.score > 0)
                .Take(maxExamples).Select(x => x.block).ToList();
            if (picked.Count == 0) picked.Add(blocks[0]);
            return "Examples:\n" + string.Join("\n\n", picked);
        }

        private static HashSet<string> Words(string text)
        {
            var normalized = (text ?? string.Empty)
                .Replace('أ', 'ا').Replace('إ', 'ا').Replace('آ', 'ا')
                .Replace('ة', 'ه').Replace('ى', 'ي');
            return Regex.Split(normalized, @"[^\p{L}\p{N}]+")
                .Where(w => w.Length > 2)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        // ---------- تقليص السياق: سجل المحادثة ----------
        private static readonly string[] FollowUpMarkers =
        {
            "السابق", "قبله", "نفس", "كمان", "أيضًا", "ايضا", "طيب",
            "نعم", "أيوه", "ايوه", "بالنسبة", "دول", "التفاصيل",
            "وضح", "أكمل", "اكمل", "لماذا", "ليه"
        };

        /// <summary>
        /// السجل يُرسل فقط إن بدا السؤال متابعة؛ السؤال المستقل
        /// الطويل لا يحمل معه محادثة سابقة كاملة.
        /// </summary>
        public static bool NeedsHistory(string question)
        {
            var q = (question ?? string.Empty).Trim();
            if (q.Length == 0) return false;
            if (q.Length <= 70) return true;
            return FollowUpMarkers.Any(m =>
                q.Contains(m, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>آخر 3 تبادلات بسقوف قصيرة، أو فارغ إن لم يلزم.</summary>
        public static string FormatHistory(
            IReadOnlyList<(string question, string answer)> history, string question)
        {
            if (history == null || history.Count == 0 || !NeedsHistory(question))
                return string.Empty;
            var lines = new List<string>();
            foreach (var h in history.Skip(Math.Max(0, history.Count - 3)))
            {
                lines.Add("User: " + Truncate(h.question, 200));
                lines.Add("Assistant: " + Truncate(h.answer, 250));
            }
            return string.Join("\n", lines);
        }

        private static string Truncate(string value, int max)
        {
            value = value ?? string.Empty;
            return value.Length <= max ? value : value.Substring(0, max) + "…";
        }
    }
}
