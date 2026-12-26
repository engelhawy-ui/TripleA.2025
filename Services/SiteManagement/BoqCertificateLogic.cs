using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>سطر قياس مدخل للمنطق النقي: سابق مقفل وتراكمي مقاس.</summary>
    public sealed record BoqMeasureLine(
        int BoqLineId,
        decimal ContractQuantity,
        decimal UnitPrice,
        decimal PreviousQuantity,
        decimal CumulativeQuantity);

    /// <summary>نتيجة حساب سطر مستخلص واحد.</summary>
    public sealed record BoqLineCalculation(
        int BoqLineId,
        decimal PeriodQuantity,
        decimal PreviousAmount,
        decimal CumulativeAmount,
        decimal PeriodAmount,
        bool ExceedsContractQuantity,
        decimal? CompletionPercentage);

    /// <summary>تسوية مستخلص كاملة من المنطق النقي.</summary>
    public sealed record BoqCertificateCalculation(
        IReadOnlyList<BoqLineCalculation> Lines,
        decimal GrossPeriodAmount,
        decimal CumulativeGrossAmount,
        decimal RetentionAmount,
        decimal AdvanceRecoveryAmount,
        decimal DeductionsAmount,
        decimal NetPayableAmount,
        bool HasOverContractQuantity);

    /// <summary>
    /// منطق مستخلص BOQ النقي (بند 8): تراكمي دائمًا —
    /// السابق من آخر معتمد، والفترة مشتقة، وتصحيح قياس
    /// سابق بكمية تراكمية أقل يظهر قيمة فترة سالبة صريحة.
    /// تقريب قروش واحد موثق: قيمة تراكمية وسابقة كلٌّ
    /// مقربة لقرشين (AwayFromZero)، وقيمة الفترة فرقهما
    /// حتى تبقى هوية التراكمي دقيقة بلا كسور قروش ضائعة.
    /// الاحتجاز واسترداد الدفعة من قيمة الفترة الموجبة
    /// فقط وبسقوفهما؛ فترة سالبة لا احتجاز ولا استرداد
    /// عليها (تصحيحها يمر بقيمتها الإجمالية). لا أسعار
    /// ولا نسب مخترعة: كلها مدخلات اتفاق صريحة.
    /// </summary>
    public static class BoqCertificateLogic
    {
        public static decimal RoundMoney(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        public static BoqLineCalculation CalculateLine(BoqMeasureLine line)
        {
            decimal previousAmount =
                RoundMoney(line.PreviousQuantity * line.UnitPrice);
            decimal cumulativeAmount =
                RoundMoney(line.CumulativeQuantity * line.UnitPrice);
            return new BoqLineCalculation(
                line.BoqLineId,
                line.CumulativeQuantity - line.PreviousQuantity,
                previousAmount,
                cumulativeAmount,
                cumulativeAmount - previousAmount,
                line.CumulativeQuantity > line.ContractQuantity,
                line.ContractQuantity > 0m
                    ? Math.Round(
                        line.CumulativeQuantity / line.ContractQuantity
                            * 100m,
                        2, MidpointRounding.AwayFromZero)
                    : null);
        }

        /// <param name="retentionAlreadyWithheld">
        /// إجمالي ما احتُجز تراكميًا قبل هذا المستخلص
        /// (قبل أي إفراج: الإفراج لا يعيد فتح سقف الاحتجاز).
        /// </param>
        /// <param name="advanceAlreadyRecovered">
        /// ما استُرد من الدفعة المقدمة في مستخلصات معتمدة
        /// غير معكوسة سابقة.
        /// </param>
        public static BoqCertificateCalculation Calculate(
            IReadOnlyList<BoqMeasureLine> lines,
            decimal retentionPercentage,
            decimal? retentionCapAmount,
            decimal retentionAlreadyWithheld,
            decimal advanceAmount,
            decimal advanceRecoveryPercentage,
            decimal advanceAlreadyRecovered,
            IReadOnlyList<decimal> deductionAmounts)
        {
            var calculated = lines.Select(CalculateLine).ToList();
            decimal gross = calculated.Sum(l => l.PeriodAmount);
            decimal cumulative = calculated.Sum(l => l.CumulativeAmount);
            decimal deductions =
                RoundMoney(deductionAmounts.Sum());

            decimal retention = 0m;
            decimal advanceRecovery = 0m;
            if (gross > 0m)
            {
                retention = RoundMoney(
                    gross * retentionPercentage / 100m);
                if (retentionCapAmount.HasValue)
                {
                    decimal capRemaining = Math.Max(
                        0m,
                        retentionCapAmount.Value
                            - retentionAlreadyWithheld);
                    retention = Math.Min(retention, capRemaining);
                }
                retention = Math.Max(0m, retention);

                decimal advanceRemaining = Math.Max(
                    0m, advanceAmount - advanceAlreadyRecovered);
                advanceRecovery = Math.Min(
                    RoundMoney(
                        gross * advanceRecoveryPercentage / 100m),
                    advanceRemaining);
                advanceRecovery = Math.Max(0m, advanceRecovery);
            }

            decimal net = gross - retention - advanceRecovery
                - deductions;
            return new BoqCertificateCalculation(
                calculated, gross, cumulative, retention,
                advanceRecovery, deductions, net,
                calculated.Any(l => l.ExceedsContractQuantity));
        }

        /// <summary>
        /// قاعدة الاعتماد الذاتي المحسومة (2026-12-26):
        /// الأصل منع اعتماد الذات، والاستثناء عند غياب
        /// معتمِد آخر فقط — والغياب يتحقق منه النظام من
        /// حسابات المستخدمين لا ادعاء المستخدم — وبسبب
        /// مكتوب وقيد تدقيق. لو وُجد معتمِد آخر يُرفض.
        /// </summary>
        public static string? SelfApprovalRejection(
            bool isSelfApproval,
            bool anotherApproverExists,
            string? reason)
        {
            if (!isSelfApproval)
                return null;
            if (anotherApproverExists)
                return "لا يجوز اعتماد مستخلص أنشأته بنفسك ما دام " +
                    "يوجد معتمِد آخر (مسؤول/مدير) متاح — يعتمده هو.";
            if (string.IsNullOrWhiteSpace(reason))
                return "الاعتماد الذاتي عند غياب معتمِد آخر يتطلب " +
                    "سببًا مكتوبًا يظهر في السجل «اعتماد ذاتي».";
            return null;
        }
    }
}
