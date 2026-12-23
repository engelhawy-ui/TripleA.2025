using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>درجة ثقة اقتراح مستخرج من قراءة صورة فاتورة مورد.</summary>
    public enum OcrConfidence
    {
        None = 0,
        /// <summary>مقترح لكنه يحتاج تأكيدًا صريحًا من المستخدم.</summary>
        Uncertain = 1,
        /// <summary>مقترح قوي، وما زال لا يُحفظ إلا بمراجعة المستخدم.</summary>
        Likely = 2
    }

    /// <summary>بند مقترح من سطر في نص الفاتورة المقروء.</summary>
    public sealed class OcrItemSuggestion
    {
        public string Description { get; set; } = string.Empty;
        public string? Unit { get; set; }
        public decimal? Quantity { get; set; }
        public decimal? UnitPrice { get; set; }
        public decimal? LineTotal { get; set; }
        public bool Uncertain { get; set; }
    }

    /// <summary>
    /// نتيجة تحليل نص فاتورة مورد مقروء محليًا (OCR): اقتراحات فقط.
    /// لا شيء هنا يُحفظ؛ صفحة فواتير الشراء تعبّئ النموذج الحالي بها
    /// وتعرض التحذيرات، والحفظ بيد المستخدم وحده بعد المراجعة.
    /// </summary>
    public sealed class OcrInvoiceSuggestion
    {
        public int? MatchedSupplierId { get; set; }
        public string? MatchedSupplierName { get; set; }
        public OcrConfidence SupplierConfidence { get; set; }
        /// <summary>اسم محتمل من رأس الفاتورة إن لم يطابق موردًا مسجلًا.</summary>
        public string? SupplierNameHint { get; set; }
        /// <summary>رقم فاتورة المورد كما قُرئ (لا يحل محل رقم PI الداخلي).</summary>
        public string? SupplierInvoiceNumber { get; set; }
        public DateTime? InvoiceDate { get; set; }
        public bool DateAmbiguous { get; set; }
        public decimal? TotalAmount { get; set; }
        public List<OcrItemSuggestion> Items { get; set; } = new();
        /// <summary>تحذيرات عربية تُعرض للمستخدم قبل أي حفظ.</summary>
        public List<string> Warnings { get; set; } = new();
        public string RawText { get; set; } = string.Empty;

        public decimal ItemsSum => Items.Sum(i =>
            (i.Quantity ?? 0m) * (i.UnitPrice ?? 0m));
    }

    /// <summary>
    /// تحليل نص OCR لفاتورة مورد (منطق نقي بلا واجهة وبلا شبكة):
    /// يستخرج المورد المطابق من المسجلين، والتاريخ، والإجمالي،
    /// والبنود قدر الإمكان، ويُبرز عدم اليقين بدل إخفائه.
    /// </summary>
    public static class SupplierInvoiceOcrLogic
    {
        private static readonly Regex NumberRegex = new(
            @"(?<!\d)(?:\d{1,3}(?:,\d{3})+(?:\.\d{1,3})?|\d+(?:\.\d{1,3})?)(?!\d)",
            RegexOptions.Compiled);

        private static readonly Regex DateDmyRegex = new(
            @"(?<!\d)(\d{1,2})[/\-.](\d{1,2})[/\-.](\d{2,4})(?!\d)",
            RegexOptions.Compiled);

        private static readonly Regex DateYmdRegex = new(
            @"(?<!\d)(\d{4})[/\-.](\d{1,2})[/\-.](\d{1,2})(?!\d)",
            RegexOptions.Compiled);

        private static readonly string[] UnitWords =
        {
            "شيكارة", "شيكاره", "شكارة", "طن", "كجم", "كيلو", "متر", "م٢", "م2",
            "م٣", "م3", "عدد", "لفة", "لفه", "علبة", "علبه", "كرتونة", "كرتونه",
            "لوح", "قطعة", "قطعه", "جالون", "برميل", "حزمة", "حزمه", "رابطة",
            "مسمار", "كيس", "عبوة", "عبوه", "وحدة", "وحده", "يومية", "يوميه",
            "مقطورة", "مقطوره", "نقلة", "نقله"
        };

        private static readonly Dictionary<string, int> ArabicMonths = new()
        {
            ["يناير"] = 1, ["فبراير"] = 2, ["مارس"] = 3, ["أبريل"] = 4,
            ["ابريل"] = 4, ["مايو"] = 5, ["يونيو"] = 6, ["يوليو"] = 7,
            ["أغسطس"] = 8, ["اغسطس"] = 8, ["سبتمبر"] = 9, ["أكتوبر"] = 10,
            ["اكتوبر"] = 10, ["نوفمبر"] = 11, ["ديسمبر"] = 12
        };

        public static OcrInvoiceSuggestion Parse(
            string? rawText,
            IReadOnlyList<(int Id, string Name)> suppliers,
            DateTime? today = null)
        {
            var result = new OcrInvoiceSuggestion { RawText = rawText ?? string.Empty };
            if (string.IsNullOrWhiteSpace(rawText))
            {
                result.Warnings.Add("لم يُقرأ أي نص من الصورة. جرّب صورة أوضح وإضاءة أفضل، أو أدخل الفاتورة يدويًا.");
                return result;
            }

            DateTime todayDate = (today ?? DateTime.Today).Date;
            string normalizedDigits = NormalizeDigits(rawText);
            string[] lines = normalizedDigits
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToArray();

            ParseSupplier(result, normalizedDigits, lines, suppliers);
            ParseInvoiceNumber(result, lines);
            ParseDate(result, lines, todayDate);
            ParseTotal(result, lines);
            ParseItems(result, lines);
            CrossCheck(result);
            return result;
        }

        // ── تطبيع أرقام ──────────────────────────────────────────

        /// <summary>أرقام عربية مشرقية/فارسية وفواصلها ← لاتينية.</summary>
        public static string NormalizeDigits(string text)
        {
            return ArabicTextNormalizer.Normalize(text,
                ArabicNormalizeOptions.ArabicDigits
                | ArabicNormalizeOptions.ArabicDecimalSeparators
                | ArabicNormalizeOptions.DropBidiMarks);
        }

        private static string NormalizeForMatch(string? text) =>
            ArabicTextNormalizer.Normalize(text,
                ArabicNormalizeOptions.Search
                | ArabicNormalizeOptions.PunctuationToSpace
                | ArabicNormalizeOptions.CollapseWhitespace);

        private static List<decimal> ExtractNumbers(string line)
        {
            var numbers = new List<decimal>();
            foreach (Match m in NumberRegex.Matches(line))
            {
                string token = m.Value.Replace(",", string.Empty);
                if (!decimal.TryParse(token, NumberStyles.Number,
                        CultureInfo.InvariantCulture, out decimal value))
                    continue;
                // أرقام هاتف/ضريبي طويلة ليست مبالغ ولا كميات
                string digitsOnly = token.Replace(".", string.Empty);
                if (digitsOnly.Length >= 10 && value == Math.Truncate(value))
                    continue;
                numbers.Add(value);
            }
            return numbers;
        }

        // ── المورد ───────────────────────────────────────────────

        // كلمات مهنة/شكل قانوني لا تصنع مطابقة وحدها: «محل الأمانة
        // للدهانات» لا يطابق «محل السلام للدهانات» لمجرد اشتراك المهنة.
        private static readonly HashSet<string> GenericSupplierTokens = new()
        {
            "شركه", "مؤسسه", "محل", "مكتب", "للتجاره", "والمقاولات",
            "للمقاولات", "لتوريدات", "لتوريد", "مواد", "لمواد", "البناء",
            "الحديثه", "للدهانات", "للحديد", "للاسمنت", "للسيراميك",
            "للرخام", "للاخشاب", "للكهرباء", "للسباكه", "للادوات",
            "الصحيه", "للتشطيبات", "للمواد", "الغذائيه", "العامه"
        };

        private static void ParseSupplier(
            OcrInvoiceSuggestion result, string text, string[] lines,
            IReadOnlyList<(int Id, string Name)> suppliers)
        {
            string normalizedText = " " + NormalizeForMatch(text) + " ";
            var scored = new List<(int Id, string Name, double Score)>();
            foreach (var (id, name) in suppliers)
            {
                string[] tokens = NormalizeForMatch(name)
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Where(t => t.Length >= 3)
                    .ToArray();
                if (tokens.Length == 0) continue;
                double totalWeight = tokens.Sum(t =>
                    GenericSupplierTokens.Contains(t) ? 1.0 : t.Length);
                var matchedTokens = tokens
                    .Where(t => normalizedText.Contains(" " + t + " ")
                                || normalizedText.Contains(" " + t))
                    .ToList();
                // لا مطابقة بلا كلمة مميزة واحدة على الأقل من الاسم
                if (!matchedTokens.Any(t => !GenericSupplierTokens.Contains(t)))
                    continue;
                double matchedWeight = matchedTokens
                    .Sum(t => GenericSupplierTokens.Contains(t) ? 1.0 : t.Length);
                double score = totalWeight == 0 ? 0 : matchedWeight / totalWeight;
                if (score >= 0.6)
                    scored.Add((id, name, score));
            }

            scored = scored.OrderByDescending(s => s.Score).ToList();
            if (scored.Count > 0)
            {
                bool ambiguous = scored.Count > 1
                    && scored[0].Score - scored[1].Score < 0.05;
                if (ambiguous)
                {
                    result.SupplierConfidence = OcrConfidence.Uncertain;
                    result.Warnings.Add(
                        $"المورد غير مؤكد: النص يطابق «{scored[0].Name}» و«{scored[1].Name}» معًا، فلم يُختَر أيٌّ منهما. اختر المورد بنفسك.");
                }
                else
                {
                    result.MatchedSupplierId = scored[0].Id;
                    result.MatchedSupplierName = scored[0].Name;
                    result.SupplierConfidence = scored[0].Score >= 0.99
                        ? OcrConfidence.Likely
                        : OcrConfidence.Uncertain;
                    if (result.SupplierConfidence == OcrConfidence.Uncertain)
                        result.Warnings.Add(
                            $"المورد المقترح «{scored[0].Name}» مطابقة جزئية فقط — تأكد أنه المورد الصحيح.");
                }
            }

            // تلميح اسم من رأس الفاتورة عند غياب مطابقة مؤكدة
            if (result.MatchedSupplierId == null)
            {
                foreach (string line in lines.Take(4))
                {
                    string norm = NormalizeForMatch(line);
                    if (norm.Length < 3 || line.Length > 70) continue;
                    if (norm.Contains("فاتوره") || norm.Contains("تاريخ")
                        || norm.Contains("invoice"))
                        continue;
                    if (line.Count(char.IsLetter) < 3) continue;
                    result.SupplierNameHint = line.Trim(' ', ':', '-', '|');
                    break;
                }
                result.Warnings.Add(result.SupplierNameHint != null
                    ? $"لم يُطابَق المورد مع مورد مسجل. الاسم الظاهر في رأس الفاتورة: «{result.SupplierNameHint}» — اختر المورد أو سجّله أولًا."
                    : "لم يُعرَف المورد من الصورة — اختره بنفسك.");
            }
        }

        // ── رقم فاتورة المورد ────────────────────────────────────

        private static void ParseInvoiceNumber(
            OcrInvoiceSuggestion result, string[] lines)
        {
            var patterns = new[]
            {
                new Regex(@"(?:رقم\s*(?:ال)?فاتوره|فاتوره\s*رقم|invoice\s*(?:no\.?|number|#)?)\s*[:\-#]?\s*([A-Za-z0-9][A-Za-z0-9\-/]{0,19})",
                    RegexOptions.IgnoreCase),
                new Regex(@"(?:فاتوره|invoice)\s*[:\-#]\s*([A-Za-z0-9][A-Za-z0-9\-/]{0,19})",
                    RegexOptions.IgnoreCase)
            };
            foreach (string line in lines)
            {
                string normLine = ArabicTextNormalizer.Normalize(line,
                    ArabicNormalizeOptions.HamzaAlef
                    | ArabicNormalizeOptions.TehMarbouta);
                foreach (var pattern in patterns)
                {
                    var m = pattern.Match(normLine);
                    if (!m.Success) continue;
                    string token = m.Groups[1].Value.Trim('-', '/');
                    // لا بد أن يحمل رقمًا وألا يكون تاريخًا
                    if (!token.Any(char.IsDigit)) continue;
                    if (DateDmyRegex.IsMatch(token) || DateYmdRegex.IsMatch(token))
                        continue;
                    result.SupplierInvoiceNumber = token;
                    return;
                }
            }
        }

        // ── التاريخ ──────────────────────────────────────────────

        private static void ParseDate(
            OcrInvoiceSuggestion result, string[] lines, DateTime today)
        {
            var candidates = new List<(DateTime Date, bool Ambiguous, bool NearKeyword)>();
            foreach (string line in lines)
            {
                string norm = NormalizeForMatch(line);
                bool nearKeyword = norm.Contains("تاريخ") || norm.Contains("date");

                foreach (Match m in DateYmdRegex.Matches(line))
                {
                    if (TryMakeDate(int.Parse(m.Groups[1].Value),
                            int.Parse(m.Groups[2].Value),
                            int.Parse(m.Groups[3].Value), today, out var d))
                        candidates.Add((d, false, nearKeyword));
                }
                foreach (Match m in DateDmyRegex.Matches(line))
                {
                    int first = int.Parse(m.Groups[1].Value);
                    int second = int.Parse(m.Groups[2].Value);
                    int year = int.Parse(m.Groups[3].Value);
                    if (year < 100) year += 2000;
                    // التاريخ بصيغة سنة أولًا عولج أعلاه؛ لا تكرره معكوسًا
                    if (m.Groups[1].Value.Length == 4) continue;
                    bool ambiguous = first <= 12 && second <= 12 && first != second;
                    // الافتراض المصري: يوم/شهر
                    if (TryMakeDate(year, second, first, today, out var d))
                        candidates.Add((d, ambiguous, nearKeyword));
                    else if (TryMakeDate(year, first, second, today, out var swapped))
                        candidates.Add((swapped, true, nearKeyword));
                }
                // 5 يناير 2026
                foreach (var (monthName, month) in ArabicMonths)
                {
                    var m = Regex.Match(line,
                        $@"(?<!\d)(\d{{1,2}})\s+{monthName}\s+(\d{{4}})(?!\d)");
                    if (m.Success && TryMakeDate(int.Parse(m.Groups[2].Value),
                            month, int.Parse(m.Groups[1].Value), today, out var d))
                        candidates.Add((d, false, nearKeyword));
                }
            }

            if (candidates.Count == 0)
            {
                result.Warnings.Add("لم يُقرأ تاريخ الفاتورة — راجع خانة التاريخ.");
                return;
            }
            var chosen = candidates
                .OrderByDescending(c => c.NearKeyword)
                .First();
            result.InvoiceDate = chosen.Date;
            result.DateAmbiguous = chosen.Ambiguous;
            if (chosen.Ambiguous)
                result.Warnings.Add(
                    $"التاريخ المقروء {chosen.Date:yyyy-MM-dd} يحتمل تبديل اليوم والشهر — تأكد منه.");
            if (chosen.Date > today)
                result.Warnings.Add(
                    $"التاريخ المقروء {chosen.Date:yyyy-MM-dd} في المستقبل — تأكد منه.");
            var distinct = candidates.Select(c => c.Date).Distinct().ToList();
            if (distinct.Count > 1)
                result.Warnings.Add(
                    "وُجد أكثر من تاريخ في الصورة (" +
                    string.Join("، ", distinct.Select(d => d.ToString("yyyy-MM-dd"))) +
                    ") — اخترنا الأقرب لكلمة «تاريخ»، فراجعه.");
        }

        private static bool TryMakeDate(
            int year, int month, int day, DateTime today, out DateTime date)
        {
            date = default;
            if (year < 2010 || year > today.Year + 1) return false;
            if (month < 1 || month > 12 || day < 1 || day > 31) return false;
            try { date = new DateTime(year, month, day); }
            catch { return false; }
            return true;
        }

        // ── الإجمالي ─────────────────────────────────────────────

        private static void ParseTotal(OcrInvoiceSuggestion result, string[] lines)
        {
            // أولوية: إجمالي/المطلوب/المستحق، ثم صافي، ثم قيمة الفاتورة.
            // «قبل الضريبة» إجمالي فرعي لا يُختار إن وُجد غيره.
            var groups = new List<(int Priority, decimal Amount)>();
            foreach (string line in lines)
            {
                string norm = NormalizeForMatch(line);
                int priority;
                if (norm.Contains("اجمالي") || norm.Contains("المطلوب")
                    || norm.Contains("المستحق") || norm.Contains("grand total"))
                    priority = 3;
                else if (norm.Contains("صافي") || norm.Contains("total"))
                    priority = 2;
                else if (norm.Contains("قيمه الفاتوره") || norm.Contains("قيمه"))
                    priority = 1;
                else
                    continue;
                if (norm.Contains("قبل الضريبه") || norm.Contains("subtotal"))
                    priority = 0;

                var amounts = ExtractNumbers(line)
                    .Where(a => a > 0)
                    .ToList();
                // استبعد أجزاء تاريخ قد يشارك السطر نفسه فقط
                if (DateDmyRegex.IsMatch(line) || DateYmdRegex.IsMatch(line))
                    amounts = amounts.Where(a =>
                        !(a == Math.Truncate(a) && a >= 2010 && a <= 2100)).ToList();
                if (amounts.Count == 0) continue;
                groups.Add((priority, amounts.Max()));
            }

            if (groups.Count == 0)
            {
                result.Warnings.Add("لم يُقرأ إجمالي الفاتورة من الصورة — سيُحسب من البنود المقترحة إن وُجدت، فراجعه.");
                return;
            }
            int bestPriority = groups.Max(g => g.Priority);
            var best = groups.Where(g => g.Priority == bestPriority)
                .Select(g => g.Amount).Distinct().ToList();
            result.TotalAmount = best.Max();
            if (best.Count > 1)
                result.Warnings.Add(
                    "وُجد أكثر من مبلغ مرشح للإجمالي (" +
                    string.Join("، ", best.Select(a => a.ToString("N2"))) +
                    $") — اخترنا الأكبر {result.TotalAmount:N2}، فتأكد منه.");
        }

        // ── البنود ───────────────────────────────────────────────

        private static readonly string[] NonItemKeywords =
        {
            "اجمالي", "المطلوب", "المستحق", "صافي", "تاريخ", "ضريبي",
            "سجل تجاري", "تليفون", "هاتف", "موبايل", "خصم", "ضريبه",
            "فاتوره", "invoice", "total", "subtotal", "الكميه", "سعر الوحده"
        };

        private static void ParseItems(OcrInvoiceSuggestion result, string[] lines)
        {
            bool anyTwoNumberItem = false;
            foreach (string line in lines)
            {
                string norm = NormalizeForMatch(line);
                if (NonItemKeywords.Any(k => norm.Contains(k)))
                {
                    if (norm.Contains("خصم") && ExtractNumbers(line).Any(a => a > 0))
                        result.Warnings.Add("يوجد خصم في الفاتورة المقروءة — راجع أثره على الإجمالي قبل الحفظ.");
                    if ((norm.Contains("ضريبه") || norm.Contains("ضريبة"))
                        && ExtractNumbers(line).Any(a => a > 0)
                        && !norm.Contains("ضريبي"))
                        result.Warnings.Add("توجد ضريبة في الفاتورة المقروءة — تأكد أن البنود والإجمالي يشملانها كما تريد تسجيلها.");
                    continue;
                }
                if (DateDmyRegex.IsMatch(line) || DateYmdRegex.IsMatch(line))
                    continue;

                var numbers = ExtractNumbers(line)
                    .Where(n => n > 0)
                    .ToList();
                if (numbers.Count < 2) continue;

                string description = CleanDescription(line);
                if (description.Count(char.IsLetter) < 2) continue;

                var item = new OcrItemSuggestion
                {
                    Description = description,
                    Unit = DetectUnit(line)
                };

                if (numbers.Count >= 3
                    && TryConsistentTriple(numbers, out var qty, out var price, out var lineTotal))
                {
                    item.Quantity = qty;
                    item.UnitPrice = price;
                    item.LineTotal = lineTotal;
                }
                else if (numbers.Count >= 3)
                {
                    // آخر ثلاثة أرقام: كمية، سعر، إجمالي — بلا اتساق حسابي
                    item.Quantity = numbers[^3];
                    item.UnitPrice = numbers[^2];
                    item.LineTotal = numbers[^1];
                    item.Uncertain = true;
                }
                else
                {
                    // رقمان فقط: نفترض كمية × سعر، وهو افتراض يُبرَز
                    item.Quantity = numbers[0];
                    item.UnitPrice = numbers[1];
                    item.LineTotal = numbers[0] * numbers[1];
                    item.Uncertain = true;
                    anyTwoNumberItem = true;
                }
                result.Items.Add(item);
            }

            if (result.Items.Any(i => i.Uncertain))
                result.Warnings.Add(anyTwoNumberItem
                    ? "بعض البنود قُرئت برقمين فقط فافترضنا أنهما الكمية والسعر — راجع كل بند."
                    : "بعض البنود لم تتسق حسابيًا (الكمية × السعر ≠ إجمالي السطر) — راجعها بندًا بندًا.");
            if (result.Items.Count == 0)
                result.Warnings.Add("لم تُقرأ بنود من الصورة — أدخل البنود يدويًا أو راجع الصورة.");
        }

        private static bool TryConsistentTriple(
            List<decimal> numbers, out decimal qty, out decimal price, out decimal total)
        {
            qty = price = total = 0m;
            // جرّب آخر ثلاثة أرقام أولًا بترتيبها، ثم أي ثلاثية متسقة
            var triples = new List<(int I, int J, int K)>();
            int n = numbers.Count;
            triples.Add((n - 3, n - 2, n - 1));
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    for (int k = 0; k < n; k++)
                        if (i != j && j != k && i != k)
                            triples.Add((i, j, k));

            foreach (var (i, j, k) in triples.Distinct())
            {
                decimal product = numbers[i] * numbers[j];
                decimal candidate = numbers[k];
                decimal tolerance = Math.Max(0.5m, candidate * 0.01m);
                if (Math.Abs(product - candidate) <= tolerance)
                {
                    qty = numbers[i];
                    price = numbers[j];
                    total = candidate;
                    return true;
                }
            }
            return false;
        }

        private static string CleanDescription(string line)
        {
            string withoutNumbers = NumberRegex.Replace(line, " ");
            withoutNumbers = Regex.Replace(withoutNumbers, @"[|:؛،,.\-_/\\()\[\]{}#*+=×]+", " ");
            withoutNumbers = Regex.Replace(withoutNumbers, @"(?<=\s)[xX](?=\s)", " ");
            return string.Join(" ", withoutNumbers
                .Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                .Trim();
        }

        private static string? DetectUnit(string line)
        {
            string norm = NormalizeForMatch(line);
            foreach (string unit in UnitWords)
            {
                string normUnit = NormalizeForMatch(unit);
                if ((" " + norm + " ").Contains(" " + normUnit + " "))
                    return unit;
            }
            return null;
        }

        // ── مراجعة متقاطعة ───────────────────────────────────────

        private static void CrossCheck(OcrInvoiceSuggestion result)
        {
            if (result.TotalAmount.HasValue && result.Items.Count > 0)
            {
                decimal sum = result.ItemsSum;
                decimal total = result.TotalAmount.Value;
                decimal tolerance = Math.Max(1m, total * 0.01m);
                if (Math.Abs(sum - total) > tolerance)
                    result.Warnings.Add(
                        $"مجموع البنود المقترحة {sum:N2} لا يطابق إجمالي الفاتورة المقروء {total:N2} — راجع البنود والخصم والضريبة قبل الحفظ.");
            }
        }
    }
}
