using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// تسعير استرشادي فوري لقطعة/مرحلة من أسعار خامات يدخلها المستخدم
    /// بنفسه في دفتر الأسعار وكميات يدخلها للحساب. منطق نقي بلا واجهة
    /// وبلا قاعدة بيانات وبلا أي مصدر أسعار خارجي: لا سعر يُخترع هنا،
    /// والسطر بلا سعر مدخل يُعلَّم ناقصًا ولا يدخل الإجمالي بصفر صامت.
    /// النتيجة استرشادية للدراسة الأولية — ليست عرض سعر ولا التزامًا.
    /// </summary>
    public static class MaterialPricingLogic
    {
        /// <summary>بعد كم يوم يُنبَّه أن السعر قديم ويحتاج مراجعة.</summary>
        public const int StaleAfterDays = 30;

        public const string Disclaimer =
            "تسعير استرشادي للدراسة الأولية فقط — ليس عرض سعر ولا التزامًا بالتنفيذ، " +
            "ويعتمد على الأسعار والكميات المدخلة يدويًا وتاريخ تحديثها.";

        public sealed record LineInput(
            string Key,
            string Name,
            string Unit,
            decimal UnitPrice,
            decimal Quantity,
            DateTime? UpdatedAt,
            bool IsUnconfirmed,
            string Source);

        public sealed record ResultLine(
            LineInput Input,
            decimal LineTotal,
            IReadOnlyList<string> Warnings);

        public sealed record Result(
            IReadOnlyList<ResultLine> Lines,
            decimal Subtotal,
            decimal ContingencyPercent,
            decimal ContingencyAmount,
            decimal OtherCosts,
            decimal GrandTotal,
            decimal? AreaSqm,
            decimal? PerSqm,
            IReadOnlyList<string> Problems,
            IReadOnlyList<string> Warnings,
            bool IsComplete);

        /// <summary>
        /// حساب فوري: سطور كمية × سعر، ثم نسبة احتياطي/هالك اختيارية
        /// ومصروفات أخرى اختيارية (نقل/مصنعيات…) يدخلها المستخدم،
        /// وسعر متر استرشادي إن أُدخلت مساحة. قيم سالبة أو تاريخ سعر
        /// مستقبلي مشاكل تمنع اكتمال النتيجة؛ سطر بكمية وبلا سعر يجعلها
        /// ناقصة صراحة بدل إجمالي مضلل.
        /// </summary>
        public static Result Calculate(
            IReadOnlyList<LineInput> lines,
            decimal contingencyPercent = 0m,
            decimal otherCosts = 0m,
            decimal? areaSqm = null,
            DateTime? today = null)
        {
            DateTime day = (today ?? DateTime.Today).Date;
            var problems = new List<string>();
            var warnings = new List<string>();
            var resultLines = new List<ResultLine>();
            bool complete = true;

            if (contingencyPercent < 0m || contingencyPercent > 100m)
                problems.Add("نسبة الاحتياطي/الهالك يجب أن تكون بين 0 و100%.");
            if (otherCosts < 0m)
                problems.Add("المصروفات الأخرى لا تكون سالبة.");
            if (areaSqm.HasValue && areaSqm.Value <= 0m)
                problems.Add("المساحة إن أُدخلت يجب أن تكون أكبر من صفر.");

            foreach (var line in lines ?? Array.Empty<LineInput>())
            {
                if (line.Quantity == 0m) continue; // سطر غير مستخدم
                var lineWarnings = new List<string>();
                string name = string.IsNullOrWhiteSpace(line.Name)
                    ? line.Key : line.Name.Trim();
                if (line.Quantity < 0m)
                {
                    problems.Add($"كمية «{name}» سالبة.");
                    complete = false;
                    continue;
                }
                if (line.UnitPrice < 0m)
                {
                    problems.Add($"سعر «{name}» سالب.");
                    complete = false;
                    continue;
                }
                if (line.UnitPrice == 0m)
                {
                    lineWarnings.Add(
                        $"«{name}»: لا سعر مدخل بعد — السطر خارج الإجمالي حتى يُدخل سعره.");
                    complete = false;
                }
                else if (line.IsUnconfirmed)
                {
                    lineWarnings.Add(
                        $"«{name}»: السعر غير مؤكد (من إعدادات سابقة) — راجعه وحدّثه بمصدره.");
                }
                if (line.UpdatedAt.HasValue && line.UpdatedAt.Value != default)
                {
                    DateTime updated = line.UpdatedAt.Value.Date;
                    if (updated > day)
                    {
                        problems.Add($"تاريخ تحديث سعر «{name}» في المستقبل.");
                        complete = false;
                    }
                    else if ((day - updated).Days > StaleAfterDays)
                    {
                        lineWarnings.Add(
                            $"«{name}»: آخر تحديث للسعر {updated:yyyy/MM/dd} " +
                            $"(منذ {(day - updated).Days} يومًا) — قد يحتاج مراجعة.");
                    }
                }
                else if (line.UnitPrice > 0m && !line.IsUnconfirmed)
                {
                    lineWarnings.Add($"«{name}»: لا تاريخ تحديث مسجل للسعر.");
                }
                if (line.UnitPrice > 0m && string.IsNullOrWhiteSpace(line.Source))
                    lineWarnings.Add($"«{name}»: لا مصدر مسجل للسعر.");

                decimal total = Round2(line.Quantity * line.UnitPrice);
                resultLines.Add(new ResultLine(line, total, lineWarnings));
                warnings.AddRange(lineWarnings);
            }

            if (resultLines.Count == 0)
                problems.Add("أدخل كمية أكبر من صفر لبند واحد على الأقل.");

            decimal subtotal = Round2(resultLines.Sum(l => l.LineTotal));
            decimal contingency = problems.Count == 0
                ? Round2(subtotal * contingencyPercent / 100m) : 0m;
            decimal other = problems.Count == 0 ? Round2(otherCosts) : 0m;
            decimal grand = Round2(subtotal + contingency + other);
            decimal? perSqm = areaSqm is > 0m && problems.Count == 0
                ? Round2(grand / areaSqm.Value) : null;

            return new Result(resultLines, subtotal, contingencyPercent,
                contingency, other, grand, areaSqm, perSqm,
                problems, warnings, complete && problems.Count == 0);
        }

        /// <summary>نص ملخص قابل للنسخ، يبدأ وينتهي بتنبيه الاسترشادية.</summary>
        public static string BuildSummary(string? title, Result result,
            DateTime? date = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Disclaimer);
            sb.AppendLine(string.IsNullOrWhiteSpace(title)
                ? "تسعير استرشادي لقطعة/مرحلة"
                : $"تسعير استرشادي — {title.Trim()}");
            sb.AppendLine($"التاريخ: {(date ?? DateTime.Today):yyyy/MM/dd}");
            foreach (var line in result.Lines)
            {
                var i = line.Input;
                string updated = i.UpdatedAt.HasValue && i.UpdatedAt.Value != default
                    ? i.UpdatedAt.Value.ToString("yyyy/MM/dd") : "غير مسجل";
                string source = string.IsNullOrWhiteSpace(i.Source)
                    ? "غير مسجل" : i.Source.Trim();
                sb.AppendLine(
                    $"- {i.Name}: {Num(i.Quantity)} {i.Unit} × {Money(i.UnitPrice)} " +
                    $"= {Money(line.LineTotal)} ج.م " +
                    $"(آخر تحديث: {updated}، المصدر: {source})");
            }
            sb.AppendLine($"إجمالي الخامات: {Money(result.Subtotal)} ج.م");
            if (result.ContingencyPercent > 0m)
                sb.AppendLine(
                    $"احتياطي/هالك {Num(result.ContingencyPercent)}%: " +
                    $"{Money(result.ContingencyAmount)} ج.م");
            if (result.OtherCosts > 0m)
                sb.AppendLine(
                    $"مصروفات أخرى مدخلة: {Money(result.OtherCosts)} ج.م");
            sb.AppendLine($"الإجمالي الاسترشادي: {Money(result.GrandTotal)} ج.م");
            if (result.PerSqm.HasValue && result.AreaSqm.HasValue)
                sb.AppendLine(
                    $"للمتر المربع ({Num(result.AreaSqm.Value)} م²): " +
                    $"{Money(result.PerSqm.Value)} ج.م/م²");
            if (!result.IsComplete)
                sb.AppendLine(
                    "تنبيه: النتيجة ناقصة — توجد بنود بلا سعر أو مشاكل إدخال، " +
                    "فلا تعتمد الإجمالي قبل استكمالها.");
            foreach (string w in result.Warnings)
                sb.AppendLine("• " + w);
            foreach (string p in result.Problems)
                sb.AppendLine("• " + p);
            sb.AppendLine(Disclaimer);
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// قراءة رقم يدخله المستخدم: أرقام عربية/فارسية وفاصلة عشرية
        /// عربية أو نقطة أو فاصلة، وفواصل آلاف اختيارية. فارغ = صفر
        /// فقط إن سمح المستدعي بذلك عبر <paramref name="emptyIsZero"/>.
        /// </summary>
        public static bool TryParseDecimal(string? text, out decimal value,
            bool emptyIsZero = false)
        {
            value = 0m;
            string t = ArabicTextNormalizer.NormalizeDigits(
                (text ?? string.Empty).Trim(), arabicDecimalSeparators: true);
            if (t.Length == 0) return emptyIsZero;
            t = t.Replace(" ", string.Empty).Replace("٬", string.Empty);
            if (t.Contains(',') && t.Contains('.'))
                t = t.Replace(",", string.Empty); // فاصلة آلاف
            else if (t.Contains(','))
                t = t.Replace(',', '.');
            return decimal.TryParse(t, NumberStyles.Number,
                CultureInfo.InvariantCulture, out value);
        }

        private static decimal Round2(decimal v) =>
            Math.Round(v, 2, MidpointRounding.AwayFromZero);

        private static string Money(decimal v) =>
            v.ToString("N2", CultureInfo.InvariantCulture);

        private static string Num(decimal v) =>
            v.ToString("0.####", CultureInfo.InvariantCulture);
    }
}
