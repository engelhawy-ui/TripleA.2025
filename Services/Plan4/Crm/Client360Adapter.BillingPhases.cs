// Client360Adapter.BillingPhases.cs
// [خطة 4 — مهمة 36] مراحل فوترة العقد الموحد من مصادر
// القاعدة الحقيقية وحدها (انظر رأس Client360Adapter):
// دفعة أولى وجدول سداد نصي وباقٍ مشتق موسوم لعقد
// الترخيص، واستحقاقات فعلية مجمّعة وجدول نصي وباقي
// مبلغ ثابت غير مستحق لعقد الإشراف. مدفوع مرحلة لا
// يُنسب إلا بربط صريح وإلا بقي غير مؤكد.
using System.Globalization;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Plan4.Client360;

namespace SimpleAccountingAppNew.Services.Plan4.Crm
{
    public static partial class Client360Adapter
    {
        /// <summary>
        /// مراحل فوترة عقد ترخيص من حقوله الحقيقية وحدها
        /// (انظر رأس الملف): دفعة أولى، جدول سداد نصي كما
        /// هو، وباقٍ مشتق موسوم — أو إجمالي واحد إن لا
        /// مراحل مسجلة أصلًا.
        /// </summary>
        private static IReadOnlyList<Client360BillingPhaseDto>
            LicenseBillingPhases(
                int contractId, decimal total, decimal paid,
                bool hasDownPayment, decimal downPaymentAmount,
                DateTime? downPaymentDate, decimal? downPaymentPaid,
                string? paymentSchedule)
        {
            var phases = new List<Client360BillingPhaseDto>();
            int sequence = 0;
            bool hasDown = hasDownPayment || downPaymentAmount > 0m;
            if (hasDown)
            {
                phases.Add(new Client360BillingPhaseDto
                {
                    Id = $"LIC-{contractId}-DOWN",
                    Title = "الدفعة الأولى",
                    Source = "عقد الترخيص — دفعة أولى",
                    Details = downPaymentPaid.HasValue
                        ? "مسجلة حركة وارد مرتبطة بالعقد."
                        : "غير مرتبطة بحركة وارد؛ سدادها غير "
                            + "مؤكد من الربط وحده.",
                    Sequence = ++sequence,
                    DueDate = downPaymentDate,
                    BilledDate = downPaymentDate,
                    Amount = downPaymentAmount > 0m
                        ? downPaymentAmount
                        : null,
                    PaidAmount = downPaymentPaid
                });
            }
            if (!string.IsNullOrWhiteSpace(paymentSchedule))
            {
                phases.Add(new Client360BillingPhaseDto
                {
                    Id = $"LIC-{contractId}-SCHEDULE",
                    Title = "جدول السداد المتفق عليه",
                    Source = "نص جدول السداد في العقد",
                    Details = paymentSchedule.Trim(),
                    Sequence = ++sequence
                });
            }
            if (hasDown && downPaymentAmount > 0m
                && total > downPaymentAmount)
            {
                phases.Add(new Client360BillingPhaseDto
                {
                    Id = $"LIC-{contractId}-REMAINDER",
                    Title = "باقي أتعاب العقد",
                    Source = "مشتق: الإجمالي ناقص الدفعة الأولى",
                    Details = "لا موعد مؤرخ لهذا الباقي في "
                        + "العقد؛ تخصيص السداد له غير مؤكد.",
                    Sequence = ++sequence,
                    Amount = total - downPaymentAmount
                });
            }
            if (phases.All(p => !p.Amount.HasValue) && total > 0m)
            {
                phases.Add(new Client360BillingPhaseDto
                {
                    Id = $"LIC-{contractId}-TOTAL",
                    Title = phases.Count == 0
                        ? "إجمالي العقد — لا مراحل فوترة مؤرخة مسجلة"
                        : "إجمالي العقد (المراحل النصية بلا مبالغ)",
                    Source = "إجمالي عقد الترخيص",
                    Sequence = ++sequence,
                    Amount = total,
                    PaidAmount = paid
                });
            }
            return phases;
        }

        /// <summary>
        /// مراحل فوترة عقد إشراف من استحقاقاته الفعلية
        /// مجمّعة بمصدرها ومرحلة موقعها وبند أتعابها (أمر
        /// التغيير بأمره وحده)، وجدوله النصي كما هو، وباقي
        /// مبلغه الثابت غير المستحق موسومًا اشتقاقه. مدفوع
        /// مرحلة بند أتعاب وحيد من تحصيلات بنده الصريحة؛
        /// غير ذلك غير مؤكد ولا يُوزَّع مدفوع العقد اختراعًا.
        /// </summary>
        private static IReadOnlyList<Client360BillingPhaseDto>
            SupervisionBillingPhases(
                int contractId, decimal total, decimal accrued,
                decimal collected,
                IReadOnlyList<AccrualRow> accruals,
                IReadOnlyList<CollectionRow> collections,
                IReadOnlyDictionary<int, string> stageNames,
                IReadOnlyDictionary<int, string> feeItemNames,
                string? paymentSchedule)
        {
            var phases = new List<Client360BillingPhaseDto>();
            int sequence = 0;
            var groups = accruals
                .GroupBy(a => (
                    a.SourceType,
                    StageId: a.StageId,
                    FeeItemId: a.FeeItemId,
                    SourceId: a.SourceType
                        == SupervisionAccrualSource.ChangeOrder
                        ? a.SourceId
                        : null))
                .OrderBy(g => g.Min(a => a.CreatedAt))
                .ThenBy(g => g.Min(a => a.Id))
                .ToList();
            foreach (var group in groups)
            {
                var key = group.Key;
                string title = AccrualSourceLabel(key.SourceType);
                if (key.StageId is { } stageId
                    && stageNames.TryGetValue(stageId, out var stage)
                    && !string.IsNullOrWhiteSpace(stage))
                    title += " — " + stage.Trim();
                if (key.FeeItemId is { } feeItemId
                    && feeItemNames.TryGetValue(
                        feeItemId, out var feeItem)
                    && !string.IsNullOrWhiteSpace(feeItem))
                    title += " — بند " + feeItem.Trim();
                decimal? phasePaid = null;
                if (key.FeeItemId is { } paidFeeItemId
                    && groups.Count(g =>
                        g.Key.FeeItemId == paidFeeItemId) == 1)
                {
                    var feeCollections = collections
                        .Where(c => c.FeeItemId == paidFeeItemId)
                        .ToList();
                    if (feeCollections.Count > 0)
                        phasePaid = feeCollections.Sum(c => c.Amount);
                }
                phases.Add(new Client360BillingPhaseDto
                {
                    Id = $"SUP-{contractId}-ACCR-"
                        + $"{(int)key.SourceType}-"
                        + $"{key.StageId?.ToString(CultureInfo.InvariantCulture) ?? "x"}-"
                        + $"{key.FeeItemId?.ToString(CultureInfo.InvariantCulture) ?? "x"}-"
                        + $"{key.SourceId?.ToString(CultureInfo.InvariantCulture) ?? "x"}",
                    Title = title,
                    Source = "سجل استحقاق أتعاب الإشراف",
                    Details = "آخر استحقاق "
                        + group.Max(a => a.CreatedAt).ToString(
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture)
                        + (phasePaid.HasValue
                            ? "؛ السداد من تحصيلات بند الأتعاب."
                            : "؛ تخصيص السداد لهذه المرحلة "
                                + "غير مؤكد."),
                    Sequence = ++sequence,
                    BilledDate = group.Max(a => a.CreatedAt),
                    Amount = group.Sum(a => a.Amount),
                    PaidAmount = phasePaid,
                    IsAccrued = true
                });
            }
            if (!string.IsNullOrWhiteSpace(paymentSchedule))
            {
                phases.Add(new Client360BillingPhaseDto
                {
                    Id = $"SUP-{contractId}-SCHEDULE",
                    Title = "جدول السداد المتفق عليه",
                    Source = "نص جدول السداد في العقد",
                    Details = paymentSchedule.Trim(),
                    Sequence = ++sequence
                });
            }
            if (accruals.Count > 0 && total > accrued)
            {
                phases.Add(new Client360BillingPhaseDto
                {
                    Id = $"SUP-{contractId}-REMAINDER",
                    Title = "باقي العقد لم يستحق بعد",
                    Source = "مشتق: الإجمالي ناقص المستحق حتى الآن",
                    Details = "لا موعد مؤرخ لهذا الباقي؛ "
                        + "يستحق بتقدم العمل/المصروفات.",
                    Sequence = ++sequence,
                    Amount = total - accrued
                });
            }
            if (phases.All(p => !p.Amount.HasValue) && total > 0m)
            {
                phases.Add(new Client360BillingPhaseDto
                {
                    Id = $"SUP-{contractId}-TOTAL",
                    Title = phases.Count == 0
                        ? "إجمالي العقد — لا استحقاقات مسجلة بعد"
                        : "إجمالي العقد (المراحل النصية بلا مبالغ)",
                    Source = "إجمالي عقد الإشراف",
                    Sequence = ++sequence,
                    Amount = total,
                    PaidAmount = collected
                });
            }
            return phases;
        }

        private static string AccrualSourceLabel(
            SupervisionAccrualSource source) => source switch
            {
                SupervisionAccrualSource.ExpensePercentage =>
                    "أتعاب نسبة من مصروفات",
                SupervisionAccrualSource.StageProgress =>
                    "أتعاب تقدم مرحلة موقع",
                SupervisionAccrualSource.ManualAdjustment =>
                    "تسوية أتعاب يدوية موثقة",
                SupervisionAccrualSource.Reversal =>
                    "عكس/تصحيح استحقاق",
                SupervisionAccrualSource
                    .PurchaseInvoicePercentage =>
                    "أتعاب نسبة من فواتير شراء",
                SupervisionAccrualSource.RoundingAdjustment =>
                    "تسوية تقريب أتعاب",
                SupervisionAccrualSource.ChangeOrder =>
                    "أتعاب أمر تغيير معتمد",
                _ => "استحقاق أتعاب إشراف"
            };

    }
}
