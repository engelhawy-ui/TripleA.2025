// SiteReportService.Fees.cs
// جزء من SiteReportService: حساب الأتعاب على حساب العميل وتحميل أتعاب الإشراف — نُقل حرفيًا من SiteReportService.cs بلا تغيير سلوك.
using System.IO;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public partial class SiteReportService
    {
        /// <summary>
        /// أتعاب هذا المشروع المسجلة أصلًا على حساب العميل بمرايا
        /// SupervisionFeeAccrual، بلا ازدواج بين الفئات (المرآة
        /// الواحدة تُحسب مرة ولو انتمت لأكثر من فئة): مرايا
        /// فواتير داخلة في تكاليف المشروع أو مرتبطة بعقد
        /// المشروع، ومرايا مربوطة بمصروفات موقع هذا المشروع
        /// (SiteProjectExpenseId)، ومرآة تسوية مربوطة بعقد
        /// المشروع (SupervisionContractId)، ثم مرايا غير مربوطة
        /// للعميل نفسه بسقف باقي الأتعاب المستحقة — بيانات قديمة
        /// قبل الربط لا تُهمل فتُخصم أتعابها مرتين، ولا تتجاوز
        /// المستحق فتسرق مرايا مشروع آخر فوق الحاجة.
        /// </summary>
        private decimal ComputeFeesOnClientAccount(
            SiteProject project,
            List<int> includedInvoiceIds,
            List<int> projectExpenseIds,
            decimal accruedFees,
            List<string> warnings)
        {
            var linkedMirrors =
                new Dictionary<int, (decimal Amount,
                    int? ChangeOrderId, DateTime Date)>();
            void Collect(IQueryable<Transaction> query)
            {
                foreach (var mirror in query
                             .Select(t => new
                             {
                                 t.ID, t.Amount, t.ChangeOrderId,
                                 t.Date
                             })
                             .ToList())
                {
                    linkedMirrors[mirror.ID] =
                        (mirror.Amount, mirror.ChangeOrderId,
                         mirror.Date);
                }
            }

            var clientMirrors = _context.Transactions
                .Where(t => t.ClientId == project.ClientId
                            && t.Type == TransactionType.SupervisionFeeAccrual);
            if (includedInvoiceIds.Count > 0
                || project.SupervisionContractId.HasValue)
            {
                var contractId = project.SupervisionContractId;
                Collect(clientMirrors.Where(t =>
                    t.PurchaseInvoiceId.HasValue
                    && (includedInvoiceIds.Contains(t.PurchaseInvoiceId.Value)
                        || (contractId.HasValue
                            && _context.PurchaseInvoices.Any(pi =>
                                pi.ID == t.PurchaseInvoiceId.Value
                                && pi.SupervisionContractId
                                   == contractId.Value)))));
            }
            if (projectExpenseIds.Count > 0)
            {
                Collect(clientMirrors.Where(t =>
                    t.SiteProjectExpenseId.HasValue
                    && projectExpenseIds.Contains(
                        t.SiteProjectExpenseId.Value)));
            }
            if (project.SupervisionContractId.HasValue)
            {
                var contractId = project.SupervisionContractId.Value;
                Collect(clientMirrors.Where(t =>
                    t.SupervisionContractId == contractId));
            }
            // مرايا أتعاب أوامر تغيير هذا المشروع (بند 7)
            var projectChangeOrderIds = _context.ChangeOrders
                .Where(o => o.ProjectId == project.Id)
                .Select(o => o.Id).ToList();
            if (projectChangeOrderIds.Count > 0)
            {
                Collect(clientMirrors.Where(t =>
                    t.ChangeOrderId.HasValue
                    && projectChangeOrderIds.Contains(
                        t.ChangeOrderId.Value)));
            }
            // تأكيدا أتعاب أمر واحد من جهازين: مرآتان في
            // السجل والأولى زمنيًا تحكم الحساب وحدها (بند 7)
            var linkedTotal = linkedMirrors
                .GroupBy(kv => kv.Value.ChangeOrderId.HasValue
                    ? $"CO:{kv.Value.ChangeOrderId.Value}"
                    : $"M:{kv.Key}")
                .Select(g => g.OrderBy(kv => kv.Value.Date)
                    .First().Value.Amount)
                .Sum();

            var unlinkedTotal = clientMirrors
                .Where(t => t.PurchaseInvoiceId == null
                            && t.SiteProjectExpenseId == null
                            && t.SupervisionContractId == null
                            && t.ChangeOrderId == null)
                .Sum(t => (decimal?)t.Amount) ?? 0m;
            // الموجبة بسقف الباقي من المستحق؛ والسالبة (عكس
            // مسجل على الحساب) تُحتسب كما هي حتى لا يبقى أثرها
            // في رصيد الحساب بلا مقابلة في الأتعاب.
            var unlinkedApplied = unlinkedTotal > 0m
                ? Math.Min(unlinkedTotal,
                    Math.Max(0m, accruedFees - linkedTotal))
                : unlinkedTotal;
            if (unlinkedApplied != 0m)
            {
                warnings.Add(
                    $"تنبيه: أتعاب إشراف مسجلة على حساب العميل بمبلغ " +
                    $"{unlinkedApplied:N2} ج.م بلا رابط فاتورة أو " +
                    "مصروف موقع أو عقد — حُسبت ضمن أتعاب هذا " +
                    "المشروع المسجلة على حسابه" +
                    (unlinkedTotal > unlinkedApplied
                        ? $" بسقف باقي المستحق (إجمالي غير المربوط " +
                          $"{unlinkedTotal:N2} ج.م)"
                        : string.Empty) +
                    "؛ اربطها صراحة لرفع الغموض.");
            }
            return linkedTotal + unlinkedApplied;
        }

        /// <summary>
        /// نص نوع أتعاب النسبة ببنود ذات حركة فقط: بند افتراضي
        /// بلا مستحق ولا محصّل (فرش ومشتريات في مشروع هيكل
        /// خرساني مثلًا) لا يُعرض على المالك كأنه جزء من حسابه.
        /// </summary>
        internal static string PercentageKindText(
            IEnumerable<(string Name, decimal Percentage, decimal Accrued, decimal Collected)> items,
            decimal contractPercentage)
        {
            var relevant = items
                .Where(i => i.Accrued != 0m || i.Collected != 0m).ToList();
            return relevant.Count > 0
                ? "بنود أتعاب بنسب: " + string.Join("، ",
                    relevant.Select(i => $"{i.Name} {i.Percentage:0.####}%"))
                : $"نسبة مئوية ({contractPercentage:0.####}%)";
        }

        // كل أرقام الأتعاب من SupervisionFeeService (نفس مصدر ما قبل التوحيد).
        private SiteReportFees? LoadSupervisionFees(
            SiteProject project, List<SiteProjectStage> stages, out bool failed)
        {
            failed = false;
            if (!project.SupervisionContractId.HasValue)
                return null;
            try
            {
                var feeService = new SupervisionFeeService(_context);
                var summary = feeService.GetContractFeeSummaryAsync(project.SupervisionContractId.Value)
                    .GetAwaiter().GetResult();
                var contract = _context.ProfessionalSupervisionContracts
                    .FirstOrDefault(c => c.ID == project.SupervisionContractId.Value);

                var data = new SiteReportFees
                {
                    ContractNumber = contract?.ContractNumber ?? "غير محدد",
                    AccruedFees = summary.AccruedFees,
                    CollectedFees = summary.CollectedFees,
                    RemainingFees = summary.RemainingFees,
                    RecoverablePaid = summary.RecoverablePaid,
                    RecoverableCollected = summary.RecoverableCollected,
                    RecoverableRemaining = summary.RecoverableRemaining,
                    SharedContract = _context.SiteProjects.Count(sp =>
                        sp.SupervisionContractId == project.SupervisionContractId) > 1,
                    HasRecoverable = summary.Kind == SupervisionContractKind.Service
                                     || summary.RecoverablePaid != 0m
                                     || summary.RecoverableCollected != 0m,
                    KindText = summary.Kind switch
                    {
                        SupervisionContractKind.Percentage => PercentageKindText(
                            summary.Items.Select(i => (i.Name, i.Percentage,
                                i.AccruedFees, i.CollectedFees)),
                            contract?.FeesPercentage ?? 0m),
                        SupervisionContractKind.FixedAmount => "مبلغ ثابت",
                        SupervisionContractKind.Service => "عقد خدمة",
                        _ => contract?.FeesType ?? "غير محدد"
                    }
                };

                foreach (var stage in stages)
                {
                    if (summary.AccruedPerStage.TryGetValue(stage.Id, out var accrued) && accrued != 0m)
                        data.StageRows.Add((stage.StageName, accrued));
                }
                foreach (var item in summary.Items)
                {
                    data.ItemRows.Add((item.Name, item.Percentage,
                        item.AccruedFees, item.CollectedFees, item.RemainingFees));
                }
                return data;
            }
            catch
            {
                failed = true; // يُصرَّح به في المستند بدل قسم غائب صامت
                return null;
            }
        }
    }
}
