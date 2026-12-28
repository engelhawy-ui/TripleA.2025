// Plan4 — مهمة 43: حصر CAD حتى مسودة BOQ مربوطة بدفتر
// الأسعار والرسم المضبوط. سطر الحصر يحمل مفتاح سعره في
// دفتر الأسعار (EstimateLine.PriceKey) فلا يُخمَّن مصدر
// السعر من الوصف، والمسودة تحمل كودًا حتميًا ومصدر سعر
// مكتوبًا (مفتاح الدفتر + مصدره وتاريخه + الرسم وإصداره)
// ليحفظها ContractorBoqService القائم بتحققاته.
// حدود صريحة: لا حفظ ولا قاعدة بيانات ولا تعديل رقم —
// كمية/سعر المسودة هما كمية/سعر سطر الحصر كما هما، وسعر
// دفتر تغيّر بعد الحساب يُعلَن «قديم» ولا يُستبدل صامتًا،
// وبند موجود بكوده الحتمي يُتخطى فلا يتكرر عند إعادة
// البناء. مصدر المسودة «حصر CAD» المخصص
// (BoqLineSources.Cad في عمود SourceKind النصي القائم،
// بلا Migration) وأثر CAD الكامل في Code/PriceSource؛
// البنود المحفوظة قبل المصدر المخصص بمصدر «عقد/اتفاق
// أصلي» تُصحَّح تسميتها عند إعادة الحفظ عبر خدمة BOQ
// القائمة نفسها بلا تغيير كمية أو سعر (SiteChainBoqService).
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew.Services.Plan4.Drawings
{
    /// <summary>نتيجة بناء مسودات BOQ من حصر CAD.</summary>
    public sealed record CadBoqDrafts(
        IReadOnlyList<BoqLineInput> Drafts,
        IReadOnlyList<string> SkippedCodes,
        IReadOnlyList<string> Issues,
        decimal DraftsTotal)
    {
        /// <summary>كل مسودة مربوطة برسم حالي معتمد ومفتاح دفتر أسعار، بلا مشاكل.</summary>
        public bool IsFullyTraceable =>
            Issues.Count == 0 && Drafts.Count > 0;
    }

    public static class CadBoqDraftLink
    {
        /// <summary>
        /// كود حتمي لمسودة BOQ من سطر حصر: مفتاح السعر وبصمة
        /// قصيرة للبيان والوحدة، فإعادة بناء الحصر نفسه تنتج
        /// الأكواد نفسها وتُتخطى بدل أن تتكرر.
        /// </summary>
        public static string BoqCodeFor(
            string priceKey, string description, string unit)
        {
            var seed = (priceKey ?? string.Empty).Trim().ToLowerInvariant()
                + "|" + (description ?? string.Empty).Trim()
                + "|" + (unit ?? string.Empty).Trim();
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
            return "CAD-" + (priceKey ?? string.Empty).Trim()
                + "-" + Convert.ToHexString(hash)[..8]
                    .ToLowerInvariant();
        }

        /// <summary>
        /// مسودات BOQ من سطور حصر CAD. سطر بلا مفتاح سعر أو
        /// مفتاحه غير موجود في الدفتر أو كميته غير صالحة
        /// يُتخطى بمشكلة معلنة؛ اختلاف وحدة السطر عن وحدة
        /// الدفتر أو سعره عن آخر سعر دفتر يُعلَن ويبقى رقم
        /// الحصر كما هو. رسم غير حالي/غير معتمد يوقف البناء
        /// كله، وغياب الرسم يبني مسودات موسومة غير مكتملة
        /// الأثر حتى يُربط رسم مضبوط.
        /// </summary>
        public static CadBoqDrafts Build(
            IEnumerable<QuantityCalculatorService.EstimateLine>? estimateLines,
            IEnumerable<PriceBookService.PriceBookItem>? priceBookItems,
            IEnumerable<BoqLine>? existingBoqLines,
            ControlledRevisionSnapshot? drawing = null)
        {
            var issues = new List<string>();
            var skipped = new List<string>();
            var drafts = new List<BoqLineInput>();

            if (drawing is not null
                && (drawing.Status != ControlledRevisionStatus.Approved
                    || !drawing.IsCurrent))
            {
                issues.Add(
                    $"الرسم {drawing.DocumentCode} إصدار "
                    + $"{drawing.RevisionLabel} ليس الحالي المعتمد؛ "
                    + "لا يُبنى BOQ على رسم مستبدَل/غير معتمد.");
                return Result(drafts, skipped, issues);
            }
            if (drawing is null)
                issues.Add(
                    "مسودات بلا رسم مضبوط الإصدار؛ اربط الرسم "
                    + "الحالي المعتمد قبل اعتمادها في اتفاق.");

            var book = (priceBookItems
                    ?? Enumerable.Empty<PriceBookService.PriceBookItem>())
                .Where(i => !string.IsNullOrWhiteSpace(i.Key))
                .GroupBy(i => i.Key.Trim(),
                    StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(),
                    StringComparer.OrdinalIgnoreCase);
            var existingCodes = (existingBoqLines
                    ?? Enumerable.Empty<BoqLine>())
                .Select(b => (b.Code ?? string.Empty).Trim())
                .Where(c => c.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var seenCodes = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var line in estimateLines
                         ?? Enumerable.Empty<
                             QuantityCalculatorService.EstimateLine>())
            {
                var description = (line.Description ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(line.PriceKey))
                {
                    issues.Add(
                        $"سطر حصر «{description}» بلا مفتاح دفتر "
                        + "أسعار؛ تُخطي حتى يُربط سعره بمصدره.");
                    continue;
                }
                var key = line.PriceKey.Trim();
                var code = BoqCodeFor(key, description, line.Unit);
                if (!book.TryGetValue(key, out var item))
                {
                    skipped.Add(code);
                    issues.Add(
                        $"مفتاح السعر «{key}» غير موجود في دفتر "
                        + "الأسعار؛ تُخطي السطر.");
                    continue;
                }
                if (double.IsNaN(line.Quantity)
                    || double.IsInfinity(line.Quantity)
                    || line.Quantity <= 0
                    || double.IsNaN(line.UnitPrice)
                    || double.IsInfinity(line.UnitPrice)
                    || line.UnitPrice < 0)
                {
                    skipped.Add(code);
                    issues.Add(
                        $"سطر «{description}» كميته/سعره غير "
                        + "صالحين؛ تُخطي بلا تعديل رقم.");
                    continue;
                }
                if (!seenCodes.Add(code) || existingCodes.Contains(code))
                {
                    skipped.Add(code);
                    continue;
                }
                if (!string.Equals(
                        (line.Unit ?? string.Empty).Trim(),
                        (item.UnitAr ?? string.Empty).Trim(),
                        StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(item.UnitAr))
                    issues.Add(
                        $"وحدة سطر «{description}» ({line.Unit}) تختلف "
                        + $"عن وحدة دفتر الأسعار ({item.UnitAr})؛ "
                        + "بقيت وحدة الحصر كما هي للمراجعة.");
                if (Math.Abs(line.UnitPrice - item.LastPrice) > 0.005)
                    issues.Add(
                        $"سعر سطر «{description}» ({line.UnitPrice:N2}) "
                        + $"يختلف عن آخر سعر دفتر «{key}» "
                        + $"({item.LastPrice:N2})؛ بقي سعر الحصر كما "
                        + "هو — أعد الحساب إن أردت السعر الأحدث.");

                drafts.Add(new BoqLineInput
                {
                    Code = code,
                    Description = description,
                    Unit = string.IsNullOrWhiteSpace(line.Unit)
                        ? item.UnitAr
                        : line.Unit.Trim(),
                    ContractQuantity = (decimal)line.Quantity,
                    UnitPrice = (decimal)line.UnitPrice,
                    SourceKind = BoqLineSources.Cad,
                    ChangeOrderId = null,
                    PriceSource = PriceSourceText(item, drawing),
                });
            }
            return Result(drafts, skipped, issues);
        }

        private static string PriceSourceText(
            PriceBookService.PriceBookItem item,
            ControlledRevisionSnapshot? drawing)
        {
            var parts = new List<string>
            {
                "حصر CAD — دفتر أسعار " + item.Key.Trim(),
            };
            if (!string.IsNullOrWhiteSpace(item.Source))
                parts.Add("مصدر السعر: " + item.Source.Trim());
            if (item.UpdatedAt != default)
                parts.Add("آخر تحديث سعر "
                    + item.UpdatedAt.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture));
            if (drawing is not null)
                parts.Add(
                    $"رسم {drawing.DocumentCode} إصدار "
                    + $"{drawing.RevisionLabel} "
                    + $"(بصمة {ShortHash(drawing.Sha256)})");
            return string.Join(" — ", parts);
        }

        private static string ShortHash(string? sha256) =>
            string.IsNullOrWhiteSpace(sha256)
                ? "—"
                : sha256.Trim()[..Math.Min(12, sha256.Trim().Length)];

        private static CadBoqDrafts Result(
            List<BoqLineInput> drafts,
            List<string> skipped,
            List<string> issues) => new(
                drafts.AsReadOnly(), skipped.AsReadOnly(),
                issues.AsReadOnly(),
                Math.Round(
                    drafts.Sum(d => d.ContractQuantity * d.UnitPrice),
                    2, MidpointRounding.AwayFromZero));
    }
}
