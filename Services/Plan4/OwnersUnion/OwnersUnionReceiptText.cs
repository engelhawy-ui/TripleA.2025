using System.Globalization;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// نص إيصال تحصيل اتحاد ملاك جاهز للعرض والطباعة: الرقم
    /// والتاريخ والوحدة والمبلغ، وتوزيعه سطرًا سطرًا على
    /// المطالبات بصناديقها، وباقيه دفعًا مقدمًا بصندوقه،
    /// وختم العكس برقمه وسببه إن عُكس. نفس أرقام اللقطة
    /// حرفيًا — لا إعادة حساب موازية عند الطباعة.
    /// </summary>
    public static class OwnersUnionReceiptText
    {
        public static string Format(
            OwnersReceiptSnapshot receipt,
            string? associationName = null, string? unitLabel = null)
        {
            if (receipt == null)
                throw new OwnersUnionFundException(
                    "إيصال للطباعة مطلوب.");
            var ci = CultureInfo.InvariantCulture;
            string Money(decimal v) => v.ToString("#,##0.00", ci);

            var sb = new StringBuilder();
            sb.AppendLine("إيصال تحصيل — اتحاد ملاك"
                + (string.IsNullOrWhiteSpace(associationName)
                    ? ""
                    : $" — {associationName.Trim()}"));
            sb.AppendLine($"رقم الإيصال: {receipt.Number}");
            sb.AppendLine(
                $"التاريخ: {receipt.Date:yyyy-MM-dd} | " +
                $"الوحدة: {unitLabel ?? receipt.UnitId}");
            sb.AppendLine($"المبلغ المحصّل: {Money(receipt.Amount)} جنيه");
            if (!string.IsNullOrWhiteSpace(receipt.Method))
                sb.AppendLine($"طريقة السداد: {receipt.Method}");
            if (!string.IsNullOrWhiteSpace(receipt.Reference))
                sb.AppendLine($"مرجع السداد: {receipt.Reference}");
            sb.AppendLine(new string('─', 64));

            if (receipt.Allocations.Count == 0)
                sb.AppendLine("لا مطالبات مفتوحة وقت التحصيل.");
            foreach (var allocation in receipt.Allocations)
            {
                string source = allocation.Source
                        == OwnersAllocationSource.Advance
                    ? " (من دفع مقدم سابق)"
                    : "";
                string reversed = allocation.IsReversed
                    ? " [معكوس]"
                    : "";
                sb.AppendLine(
                    $"{allocation.ClaimTitle} | {allocation.FundName} | " +
                    $"{Money(allocation.Amount)} جنيه{source}{reversed}");
            }

            if (receipt.AdvanceOriginalAmount > 0m)
            {
                sb.AppendLine(
                    $"دفع مقدم محفوظ للوحدة في {receipt.AdvanceFundName}: " +
                    $"{Money(receipt.AdvanceOriginalAmount)} جنيه" +
                    (receipt.IsReversed
                        ? " [أُبطل بالعكس]"
                        : $" (المتبقي منه الآن " +
                          $"{Money(receipt.AdvanceRemaining)} جنيه)"));
            }

            if (receipt.IsReversed)
            {
                sb.AppendLine(new string('─', 64));
                sb.AppendLine(
                    $"هذا الإيصال معكوس برقم {receipt.ReversalNumber} " +
                    $"بتاريخ {receipt.ReversalDate:yyyy-MM-dd} — " +
                    $"السبب: {receipt.ReversalReason}");
            }
            return sb.ToString();
        }
    }
}
