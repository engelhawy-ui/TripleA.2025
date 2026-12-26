using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SimpleAccountingAppNew.Models.OwnersUnion;

namespace SimpleAccountingAppNew.Services.OwnersUnion
{
    /// <summary>خطأ اتحاد ملاك برسالة عربية جاهزة للعرض.</summary>
    public sealed class OwnersUnionException : InvalidOperationException
    {
        public OwnersUnionException(string message) : base(message) { }
    }

    /// <summary>نصيب وحدة محسوب قبل الحفظ (وزن ومبلغ).</summary>
    public sealed record OwnersShare(int UnitId, string UnitCode,
        decimal Weight, decimal AreaSqm, decimal Amount);

    /// <summary>سطر بيان وحدة لفترة: مطالب ومسدد وباقٍ ومتأخر.</summary>
    public sealed record OwnersStatementRow(
        int UnitId, string UnitCode, string? OwnerName,
        decimal AreaSqm, decimal Coefficient,
        decimal ChargedInPeriod, decimal PaidInPeriod,
        decimal TotalCharged, decimal TotalPaid, decimal Balance,
        decimal OverdueAmount, int OverdueCount);

    /// <summary>بيان اتحاد لفترة جاهز للعرض والطباعة.</summary>
    public sealed record OwnersStatement(
        string AssociationName, DateTime From, DateTime To,
        IReadOnlyList<OwnersStatementRow> Rows,
        decimal ChargedInPeriod, decimal PaidInPeriod,
        decimal TotalBalance, decimal TotalOverdue);

    /// <summary>
    /// منطق اتحاد الملاك النقي: توزيع مطالبة بأساس مساحة×معامل أو
    /// ثابت لكل وحدة، وبناء بيان فترة. بلا قاعدة بيانات ولا واجهة —
    /// قابل للاختبار وحده، والخدمة تطبّقه وتحفظ لقطاته.
    ///
    /// قاعدة التقريب: كل نصيب يُقرَّب لقرشين (AwayFromZero)، وفرق
    /// التقريب كله يذهب لأكبر وزن (وعند التساوي أول وحدة بترتيب
    /// الكود) حتى يساوي مجموع الأسطر إجمالي المطالبة تمامًا —
    /// لا قرش يضيع ولا يزيد صامتًا.
    /// </summary>
    public static class OwnersUnionLogic
    {
        public static decimal RoundMoney(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        /// <summary>وزن وحدة بحسب الأساس: مساحة×معامل، أو 1 للثابت.</summary>
        public static decimal WeightOf(OwnersUnit unit, string basis) =>
            basis == OwnersUnionConstants.BasisFixed
                ? 1m
                : unit.AreaSqm * unit.Coefficient;

        /// <summary>
        /// توزيع إجمالي على وحدات مشاركة. يرمي برسالة عربية عند
        /// إجمالي غير موجب، أو لا وحدات، أو أوزان صفرية في أساس
        /// المساحة (مساحة/معامل صفر لوحدة مشاركة = خطأ بيانات
        /// يُصحَّح لا نصيب صفري صامت).
        /// </summary>
        public static IReadOnlyList<OwnersShare> Distribute(
            decimal totalAmount, string basis,
            IReadOnlyList<OwnersUnit> units)
        {
            if (totalAmount <= 0)
                throw new OwnersUnionException(
                    "إجمالي المطالبة يجب أن يكون أكبر من صفر.");
            if (basis != OwnersUnionConstants.BasisAreaCoefficient
                && basis != OwnersUnionConstants.BasisFixed)
                throw new OwnersUnionException(
                    $"أساس توزيع غير معروف: {basis}.");
            var participating = units
                .Where(u => u.ParticipatesInCharges)
                .OrderBy(u => u.UnitCode, StringComparer.Ordinal)
                .ToList();
            if (participating.Count == 0)
                throw new OwnersUnionException(
                    "لا توجد وحدات مشاركة في المطالبات في هذا الاتحاد — " +
                    "أضف وحدة أو فعّل مشاركتها أولًا.");

            var weights = participating
                .Select(u => WeightOf(u, basis)).ToList();
            if (basis == OwnersUnionConstants.BasisAreaCoefficient)
            {
                var zero = participating
                    .Where((u, i) => weights[i] <= 0)
                    .Select(u => u.UnitCode).ToList();
                if (zero.Count > 0)
                    throw new OwnersUnionException(
                        "وحدات مشاركة بمساحة أو معامل صفر لا يمكن " +
                        "توزيع أساس المساحة عليها: " +
                        string.Join("، ", zero) +
                        ". صحّح المساحة/المعامل أو استثنِ الوحدة من المشاركة.");
            }
            decimal totalWeight = weights.Sum();
            if (totalWeight <= 0)
                throw new OwnersUnionException(
                    "مجموع أوزان التوزيع صفر — راجع مساحات الوحدات ومعاملاتها.");

            decimal total = RoundMoney(totalAmount);
            var amounts = weights
                .Select(w => RoundMoney(total * w / totalWeight))
                .ToList();
            decimal diff = total - amounts.Sum();
            if (diff != 0m)
            {
                int biggest = 0;
                for (int i = 1; i < weights.Count; i++)
                    if (weights[i] > weights[biggest]) biggest = i;
                amounts[biggest] = RoundMoney(amounts[biggest] + diff);
                if (amounts[biggest] < 0)
                    throw new OwnersUnionException(
                        "إجمالي المطالبة أصغر من أن يُوزَّع على هذا العدد من الوحدات.");
            }

            return participating.Select((u, i) => new OwnersShare(
                u.Id, u.UnitCode, weights[i], u.AreaSqm, amounts[i]))
                .ToList();
        }

        /// <summary>المتبقي على سطر مطالبة بعد سداداته.</summary>
        public static decimal Remaining(decimal lineAmount,
            IEnumerable<decimal> payments) =>
            RoundMoney(lineAmount - payments.Sum());

        /// <summary>حالة سطر: مسدد كليًا/جزئيًا/غير مسدد/متأخر.</summary>
        public static string LineStatus(decimal lineAmount,
            decimal paid, DateTime dueDate, DateTime today)
        {
            decimal remaining = RoundMoney(lineAmount - paid);
            if (remaining <= 0) return "مسدد";
            if (dueDate.Date < today.Date)
                return paid > 0 ? "متأخر (سداد جزئي)" : "متأخر";
            return paid > 0 ? "سداد جزئي" : "غير مسدد";
        }

        /// <summary>
        /// بيان فترة: لكل وحدة ما طُولبت به وما سددته داخل الفترة
        /// (المطالبة بتاريخ استحقاقها، والسداد بتاريخه)، وإجمالي
        /// مطالباتها وسدادها ورصيدها الكلي والمتأخر حتى اليوم.
        /// المطالبات الملغاة لا تدخل أصلًا (تُستبعد قبل الاستدعاء
        /// أو هنا بحالتها).
        /// </summary>
        public static OwnersStatement BuildStatement(
            OwnersAssociation association,
            IReadOnlyList<OwnersUnit> units,
            IReadOnlyList<OwnersCharge> charges,
            DateTime from, DateTime to, DateTime today)
        {
            if (to.Date < from.Date)
                throw new OwnersUnionException(
                    "نهاية فترة البيان قبل بدايتها — صحّح التاريخين.");
            var issued = charges
                .Where(c => c.Status == OwnersUnionConstants.ChargeIssued)
                .ToList();

            var rows = new List<OwnersStatementRow>();
            foreach (var unit in units
                         .OrderBy(u => u.UnitCode, StringComparer.Ordinal))
            {
                var lines = issued
                    .SelectMany(c => c.Lines
                        .Where(l => l.UnitId == unit.Id)
                        .Select(l => (Charge: c, Line: l)))
                    .ToList();
                decimal chargedInPeriod = lines
                    .Where(x => x.Charge.DueDate.Date >= from.Date
                                && x.Charge.DueDate.Date <= to.Date)
                    .Sum(x => x.Line.Amount);
                var payments = lines
                    .SelectMany(x => x.Line.Payments).ToList();
                decimal paidInPeriod = payments
                    .Where(p => p.PaidAt.Date >= from.Date
                                && p.PaidAt.Date <= to.Date)
                    .Sum(p => p.Amount);
                decimal totalCharged = lines.Sum(x => x.Line.Amount);
                decimal totalPaid = payments.Sum(p => p.Amount);
                var overdue = lines
                    .Where(x => x.Charge.DueDate.Date < today.Date)
                    .Select(x => Remaining(x.Line.Amount,
                        x.Line.Payments.Select(p => p.Amount)))
                    .Where(r => r > 0).ToList();
                rows.Add(new OwnersStatementRow(
                    unit.Id, unit.UnitCode, unit.OwnerName,
                    unit.AreaSqm, unit.Coefficient,
                    RoundMoney(chargedInPeriod), RoundMoney(paidInPeriod),
                    RoundMoney(totalCharged), RoundMoney(totalPaid),
                    RoundMoney(totalCharged - totalPaid),
                    RoundMoney(overdue.Sum()), overdue.Count));
            }

            return new OwnersStatement(
                association.Name, from.Date, to.Date, rows,
                RoundMoney(rows.Sum(r => r.ChargedInPeriod)),
                RoundMoney(rows.Sum(r => r.PaidInPeriod)),
                RoundMoney(rows.Sum(r => r.Balance)),
                RoundMoney(rows.Sum(r => r.OverdueAmount)));
        }

        /// <summary>
        /// نص بيان مطبوع (A4) — نفس أرقام الشاشة حرفيًا، بلا
        /// إعادة حساب موازية. يُطبع عبر FlowDocument في الشاشة.
        /// </summary>
        public static string StatementText(OwnersStatement statement)
        {
            var ci = CultureInfo.InvariantCulture;
            string Money(decimal v) => v.ToString("#,##0.00", ci);
            var sb = new StringBuilder();
            sb.AppendLine($"بيان اتحاد الملاك — {statement.AssociationName}");
            sb.AppendLine(
                $"الفترة: من {statement.From:yyyy-MM-dd} إلى {statement.To:yyyy-MM-dd}");
            sb.AppendLine(new string('─', 72));
            sb.AppendLine(
                "الوحدة | المالك | المساحة | مطالب الفترة | مسدد الفترة | " +
                "إجمالي المطالبات | إجمالي المسدد | الرصيد | المتأخر");
            foreach (var r in statement.Rows)
            {
                sb.AppendLine(
                    $"{r.UnitCode} | {r.OwnerName ?? "—"} | " +
                    $"{r.AreaSqm.ToString("#,##0.00", ci)} م² | " +
                    $"{Money(r.ChargedInPeriod)} | {Money(r.PaidInPeriod)} | " +
                    $"{Money(r.TotalCharged)} | {Money(r.TotalPaid)} | " +
                    $"{Money(r.Balance)} | {Money(r.OverdueAmount)}" +
                    (r.OverdueCount > 0 ? $" ({r.OverdueCount} قسط)" : ""));
            }
            sb.AppendLine(new string('─', 72));
            sb.AppendLine(
                $"الإجمالي: مطالب الفترة {Money(statement.ChargedInPeriod)} جنيه، " +
                $"مسدد الفترة {Money(statement.PaidInPeriod)} جنيه، " +
                $"الرصيد الكلي {Money(statement.TotalBalance)} جنيه، " +
                $"المتأخر {Money(statement.TotalOverdue)} جنيه.");
            return sb.ToString();
        }
    }
}
