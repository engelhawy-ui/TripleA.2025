// SiteReportService.Costs.cs
// جزء من SiteReportService: تحميل تكاليف المشروع وحساب ما على حساب العميل وتفصيلها وحارس مجاميعها — نُقل حرفيًا من SiteReportService.cs بلا تغيير سلوك.
using System.IO;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public partial class SiteReportService
    {
        private SiteReportProjectCosts LoadProjectCosts(
            SiteProject project, SiteReportFees? fees, bool feesLoadFailed)
        {
            var costs = new SiteReportProjectCosts
            {
                HasSupervisionContract = project.SupervisionContractId.HasValue,
                FeesLoadFailed = feesLoadFailed,
                AccruedFees = fees?.AccruedFees ?? 0m
                // FeesOnClientAccount وCostsOnClientAccount يُحسبان
                // بعد حسم الفواتير الداخلة في تكاليف المشروع، لأن
                // مرايا الفواتير وقيود تكلفتها تتبع الداخل فعلًا.
            };

            var expenses = _context.SiteProjectExpenses
                .Where(e => e.SiteProjectId == project.Id
                            && e.ExpenseKind == SiteExpenseKind.ProjectCost)
                .OrderBy(e => e.Date).ThenBy(e => e.Id)
                .ToList();
            costs.ProjectCosts = expenses.Sum(e => e.Amount);
            costs.ClientDirectCosts = expenses
                .Where(e => e.PaidBy == SiteExpensePaidBy.ClientDirect)
                .Sum(e => e.Amount);
            var passThroughExpenses = _context.SiteProjectExpenses
                .Where(e => e.SiteProjectId == project.Id
                            && e.ExpenseKind == SiteExpenseKind.PassThrough
                            && e.PaidBy == SiteExpensePaidBy.Office)
                .OrderBy(e => e.Date).ThenBy(e => e.Id)
                .ToList();
            costs.PassThroughPaidByOffice =
                passThroughExpenses.Sum(e => e.Amount);

            // تفصيل بالفئة وبالمرحلة من مصروفات الموقع كلها الداخلة
            // في إجمالي التكاليف المعروض: تكاليف المشروع ومصروفات
            // النيابة التي دفعها المكتب (PassThrough) بفئتها
            // ومرحلتها كما هي مسجلة — استبعاد النيابة من التفصيل
            // كان يجعل مجموعه أقل من الإجمالي بمقدارها (عيب تقرير
            // 278: فرق 67,517.22). فواتير العميل المباشرة المضافة
            // لاحقًا تُلحق بفئة «خامات دفعها العميل مباشرة» أو
            // «خامات سيدفعها… (غير مسددة بعد)» بحسب حالتها، فلا
            // تختلط المدفوعة بغير المسددة.
            var breakdownExpenses = expenses
                .Concat(passThroughExpenses).ToList();
            costs.ByCategory = breakdownExpenses
                // الفئة الفارغة «غير مصنفة» بصراحة، لا «أخرى» توحي
                // بتصنيف مقصود؛ والفئة المسجلة فعلًا تظهر كما هي.
                .GroupBy(e => string.IsNullOrWhiteSpace(e.Category)
                    ? "غير مصنفة" : e.Category.Trim())
                .Select(g => (g.Key, g.Sum(e => e.Amount)))
                .OrderByDescending(x => x.Item2)
                .ToList();
            var stageNames = _context.SiteProjectStages
                .Where(s => s.ProjectId == project.Id)
                .ToDictionary(s => s.Id, s => s.StageName);
            costs.ByStage = breakdownExpenses
                .GroupBy(e => e.StageId.HasValue
                              && stageNames.TryGetValue(e.StageId.Value, out var stageName)
                    ? stageName : "غير مرتبطة بمرحلة")
                .Select(g => (g.Key, g.Sum(e => e.Amount)))
                .OrderByDescending(x => x.Item2)
                .ToList();

            // منذ آخر إصدار تقرير: مصروفات بتاريخها بعد الإصدار،
            // وفواتير مباشرة معتمدة بعده تُضاف في حلقتها أدناه.
            var since = project.LastClientReportIssuedAt;
            if (since.HasValue)
            {
                costs.CostsSinceLastReport = expenses
                    .Where(e => e.Date > since.Value)
                    .Sum(e => e.Amount);
                costs.FeesAccruedSinceLastReport = project.SupervisionContractId.HasValue
                    ? _context.SupervisionFeeAccruals
                        .Where(a => a.SupervisionContractId == project.SupervisionContractId.Value
                                    && a.CreatedAt > since.Value)
                        .Sum(a => (decimal?)a.Amount) ?? 0m
                    : 0m;
            }

            // ربط بالعقد عند غياب المشروع حذر: عقد يشاركه مشروع آخر
            // لا يُنسب إليه مبلغ بلا SiteProjectId (ازدواج عبر مشاريع).
            bool contractIsExclusive = false;
            if (project.SupervisionContractId.HasValue)
            {
                contractIsExclusive = _context.SiteProjects
                    .Count(p => p.SupervisionContractId
                                == project.SupervisionContractId.Value) == 1;
            }

            // المرشحة: فواتير العميل المباشرة، وفواتير المكتب
            // المسندة لبند أتعاب (شراء نيابةً عن العميل يتحمل
            // إجماليه + أتعاب البند) — فاتورة مكتب بلا بند شراءُ
            // مكتبٍ خاص لا يدخل تحمل العميل أبدًا. الربط بالمشروع
            // نفسه، أو بلا مشروع لكن بعقد المشروع (وحصرية العقد
            // تُفحص في الحلقة بتحذير عند المشاركة).
            var candidateInvoices = _context.PurchaseInvoices
                .Where(pi => (pi.Payer != PurchaseInvoicePayer.Office
                              || pi.FeeItemId.HasValue)
                             && (pi.SiteProjectId == project.Id
                                 || (pi.SiteProjectId == null
                                     && project.SupervisionContractId.HasValue
                                     && pi.SupervisionContractId
                                        == project.SupervisionContractId.Value)))
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID)
                .ToList();
            var includedOfficeInvoices = new List<PurchaseInvoice>();
            var includedInvoiceIds = new List<int>();

            // توزيع الفواتير على المراحل من تخصيصات موجودة أصلًا:
            // أساس استحقاقات أتعاب كل فاتورة (BasisAmount) مربوط
            // بمرحلته، فالفاتورة الواحدة قد تتوزع على أكثر من
            // مرحلة. لا إعادة تصنيف ولا تغيير حسابات — قراءة
            // التخصيص المسجل كما هو لعرض التفصيل بالمرحلة.
            var candidateInvoiceIds = candidateInvoices
                .Select(pi => pi.ID).ToList();
            var invoiceStageAllocations = candidateInvoiceIds.Count == 0
                ? new Dictionary<int, List<(int StageId, decimal Basis)>>()
                : _context.SupervisionFeeAccruals
                    .Where(a => a.SourceType
                                    == SupervisionAccrualSource
                                        .PurchaseInvoicePercentage
                                && a.SourceId.HasValue
                                && candidateInvoiceIds.Contains(a.SourceId.Value)
                                && a.StageId.HasValue
                                && a.BasisAmount.HasValue)
                    .ToList()
                    .GroupBy(a => a.SourceId!.Value)
                    .ToDictionary(
                        g => g.Key,
                        g => g.GroupBy(a => a.StageId!.Value)
                            .Select(sg => (sg.Key,
                                sg.Sum(a => a.BasisAmount!.Value)))
                            .Where(x => x.Item2 != 0m)
                            .ToList());

            // مصروفات ClientDirect القابلة للمطابقة، تُستهلك واحدة لواحدة
            var matchableExpenses = expenses
                .Where(e => e.PaidBy == SiteExpensePaidBy.ClientDirect)
                .ToList();

            foreach (var invoice in candidateInvoices)
            {
                string label = $"فاتورة {invoice.InvoiceNumber} " +
                               $"بتاريخ {invoice.InvoiceDate:yyyy-MM-dd} " +
                               $"بمبلغ {invoice.TotalAmount:N2} ج.م";

                if (invoice.SiteProjectId == null && !contractIsExclusive)
                {
                    costs.Warnings.Add(
                        $"تنبيه: {label} مرتبطة بعقد إشراف يشاركه أكثر من " +
                        "مشروع وبلا مشروع محدد — لم تُحسب في تكاليف هذا " +
                        "المشروع منعًا للازدواج؛ اربطها بمشروعها صراحة.");
                    continue;
                }
                bool officePurchase =
                    invoice.Payer == PurchaseInvoicePayer.Office;
                // فاتورة المكتب نيابةً لا تُنسب إلا لعميل المشروع
                // صراحة: عميل مختلف أو غير مسندة لعميل أصلًا تُستبعد
                // بتحذير، فلا يتحمل عميلٌ مشتريات غيره. المباشرة
                // يبقى غياب عميلها مقبولًا كما كان (ربطها بالمشروع
                // أو عقده الحصري يكفي) واختلافه مستبعدًا.
                if (officePurchase
                        ? invoice.ClientId != project.ClientId
                        : invoice.ClientId.HasValue
                          && invoice.ClientId.Value != project.ClientId)
                {
                    costs.Warnings.Add(
                        $"تنبيه: {label} عميلها مختلف عن عميل المشروع — " +
                        "لم تُحسب في تكاليف هذا المشروع؛ راجع ربطها.");
                    continue;
                }
                if (!officePurchase && !invoice.IsApproved)
                {
                    costs.Warnings.Add(
                        $"تنبيه: {label} " +
                        (invoice.Payer == PurchaseInvoicePayer.ClientDirectPayable
                            ? "سيدفعها العميل مباشرة وهي غير مسددة بعد"
                            : "دفعها العميل مباشرة") +
                        " ولم تُعتمد بعد — لم تُحسب في تكاليف المشروع " +
                        "حتى اعتمادها.");
                    continue;
                }

                if (!officePurchase)
                {
                    var duplicateExpense = matchableExpenses.FirstOrDefault(e =>
                        e.Date.Date == invoice.InvoiceDate.Date
                        && e.Amount == invoice.TotalAmount);
                    if (duplicateExpense != null)
                    {
                        matchableExpenses.Remove(duplicateExpense);
                        costs.Warnings.Add(
                            $"تنبيه ازدواج محتمل: {label} تطابق مصروف موقع " +
                            $"«{duplicateExpense.Description}» مسجلًا مدفوعًا " +
                            "من العميل مباشرة بنفس التاريخ والمبلغ — حُسبت " +
                            "مرة واحدة فقط في تكاليف المشروع (ضمن مصروفات " +
                            "الموقع)، ولم تُضف الفاتورة مرة ثانية.");
                        continue;
                    }
                }

                // الداخلة بقيمتها الصافية TotalAmount كما هي: بنود
                // التسوية السالبة داخل الإجمالي أصلًا فلا تُخصم
                // ثانية. غير المسددة (سيدفعها العميل) تدخل تكاليف
                // المشروع وتحمّله وأتعابها كما هي، لكنها منفصلة
                // عن المدفوعة فعلًا في كل عرض — لا «دفعها» لما
                // لم يُدفع بعد؛ ومشتريات المكتب نيابةً منفصلة
                // بسطرها وفئتها فلا تختلط بما دفعه العميل بنفسه.
                bool payable =
                    invoice.Payer == PurchaseInvoicePayer.ClientDirectPayable;
                costs.ProjectCosts += invoice.TotalAmount;
                includedInvoiceIds.Add(invoice.ID);
                string categoryLabel;
                if (officePurchase)
                {
                    costs.OfficePurchaseCosts += invoice.TotalAmount;
                    includedOfficeInvoices.Add(invoice);
                    categoryLabel = "مشتريات مكتب نيابةً عن العميل";
                }
                else
                {
                    if (payable)
                        costs.ClientDirectPayableCosts += invoice.TotalAmount;
                    else
                        costs.ClientDirectCosts += invoice.TotalAmount;
                    categoryLabel = payable
                        ? "خامات سيدفعها العميل مباشرة (غير مسددة بعد)"
                        : "خامات دفعها العميل مباشرة";
                }
                AddToBreakdown(costs.ByCategory, categoryLabel, invoice.TotalAmount);
                AddInvoiceToStageBreakdown(
                    costs.ByStage, invoice, invoiceStageAllocations,
                    stageNames);
                if (costs.CostsSinceLastReport.HasValue
                    && project.LastClientReportIssuedAt.HasValue
                    && invoice.InvoiceDate > project.LastClientReportIssuedAt.Value)
                {
                    costs.CostsSinceLastReport += invoice.TotalAmount;
                }
            }

            // ما سُجل أصلًا على حساب العميل من تكاليف هذا المشروع
            // وأتعابه: يقابل خصمهما في الصافي حتى لا يُخصما مرتين.
            var officePaidSiteExpenses = expenses
                .Where(e => e.PaidBy == SiteExpensePaidBy.Office)
                .Concat(passThroughExpenses)
                .ToList();
            costs.CostsOnClientAccount = ComputeCostsOnClientAccount(
                project, includedOfficeInvoices, officePaidSiteExpenses,
                costs.Warnings);
            var projectExpenseIds = _context.SiteProjectExpenses
                .Where(e => e.SiteProjectId == project.Id)
                .Select(e => e.Id)
                .ToList();
            costs.FeesOnClientAccount = ComputeFeesOnClientAccount(
                project, includedInvoiceIds, projectExpenseIds,
                costs.AccruedFees, costs.Warnings);

            costs.ByCategory = costs.ByCategory.OrderByDescending(x => x.Amount).ToList();
            costs.ByStage = costs.ByStage.OrderByDescending(x => x.Amount).ToList();
            ValidateCostBreakdownTotals(costs);
            return costs;
        }

        /// <summary>
        /// تكاليف هذا المشروع المسجلة أصلًا على حساب العميل:
        /// قيود CostOfPurchase المرتبطة بفواتير المكتب الداخلة
        /// في تكاليف المشروع، وقيود Expense للعميل المطابقة
        /// واحدًا لواحد لمصروفات موقع هذا المشروع المدفوعة من
        /// المكتب (ProjectCost وPassThrough) — برابط
        /// SiteProjectExpenseId الصريح إن وُجد، وإلا بالتاريخ
        /// والمبلغ بآلية استهلاك فلا يقابل القيد الواحد مصروفين
        /// ولا المصروف الواحد قيدين. مطابقة غامضة (أعداد غير
        /// متساوية لتاريخ ومبلغ واحد) يُحتسب منها المقابل
        /// المؤكد العدد فقط مع تحذير، وما لا قيد له يبقى مخصومًا
        /// في الصافي كما كان.
        /// </summary>
        private decimal ComputeCostsOnClientAccount(
            SiteProject project,
            List<PurchaseInvoice> includedOfficeInvoices,
            List<SiteProjectExpense> officePaidSiteExpenses,
            List<string> warnings)
        {
            var total = 0m;

            if (includedOfficeInvoices.Count > 0)
            {
                var officeInvoiceIds =
                    includedOfficeInvoices.Select(pi => pi.ID).ToList();
                var costEntries = _context.Transactions
                    .Where(t => t.ClientId == project.ClientId
                                && t.Type == TransactionType.CostOfPurchase
                                && t.PurchaseInvoiceId.HasValue
                                && officeInvoiceIds.Contains(
                                    t.PurchaseInvoiceId.Value))
                    .ToList();
                total += costEntries.Sum(t => t.Amount);
                // قيد تكلفة يزيد عن إجمالي فاتورته الصافي ائتمانٌ
                // زائد في الصافي: يُحتسب كما هو مسجل (رصيد الحساب
                // خصمه فعلًا) مع تحذير صريح لمراجعة القيد.
                foreach (var group in costEntries
                             .GroupBy(t => t.PurchaseInvoiceId!.Value))
                {
                    var invoice = includedOfficeInvoices
                        .First(pi => pi.ID == group.Key);
                    var charged = group.Sum(t => t.Amount);
                    if (charged > invoice.TotalAmount)
                    {
                        warnings.Add(
                            $"تنبيه: قيود تكلفة المشتريات على حساب العميل " +
                            $"للفاتورة {invoice.InvoiceNumber} بمبلغ " +
                            $"{charged:N2} ج.م تزيد عن إجماليها الصافي " +
                            $"{invoice.TotalAmount:N2} ج.م — راجع قيودها.");
                    }
                }
            }

            if (officePaidSiteExpenses.Count == 0)
                return total;

            var matchableIds =
                officePaidSiteExpenses.Select(e => e.Id).ToList();
            // قيد Expense مربوط صراحة بمصروف خارج هذا المشروع لا
            // يدخل المطابقة أصلًا ولو تطابق تاريخه ومبلغه.
            var expenseEntries = _context.Transactions
                .Where(t => t.ClientId == project.ClientId
                            && t.Type == TransactionType.Expense
                            && (t.SiteProjectExpenseId == null
                                || matchableIds.Contains(
                                    t.SiteProjectExpenseId.Value)))
                .OrderBy(t => t.Date).ThenBy(t => t.ID)
                .ToList();
            var remainingExpenses = officePaidSiteExpenses.ToList();

            // الربط الصريح أولًا: يقابل مصروفه بعينه ويستهلكه،
            // وبمبلغ القيد المسجل فعلًا على الحساب.
            foreach (var entry in expenseEntries
                         .Where(t => t.SiteProjectExpenseId.HasValue))
            {
                var expense = remainingExpenses.FirstOrDefault(
                    e => e.Id == entry.SiteProjectExpenseId!.Value);
                if (expense != null)
                    remainingExpenses.Remove(expense);
                total += entry.Amount;
            }

            // ثم المطابقة بالتاريخ والمبلغ باستهلاك واحد لواحد.
            var unlinkedEntries = expenseEntries
                .Where(t => !t.SiteProjectExpenseId.HasValue)
                .ToList();

            // مطابقة غامضة: لتاريخ ومبلغ واحد أعداد مصروفات
            // الموقع المتبقية وقيود Expense غير المربوطة غير
            // متساوية (وكلاهما موجود) — المقابل المؤكد العدد
            // وحده يُحتسب بالمطابقة أدناه، والفارق يُحذَّر منه
            // صراحة بدل صمت يوهم بمقابلة كاملة أو غياب كامل.
            var expenseGroups = remainingExpenses
                .GroupBy(e => (e.Date.Date, e.Amount))
                .ToDictionary(g => g.Key, g => g.Count());
            foreach (var entryGroup in unlinkedEntries
                         .GroupBy(t => (t.Date.Date, t.Amount)))
            {
                if (!expenseGroups.TryGetValue(
                        entryGroup.Key, out var expenseCount))
                    continue;
                var entryCount = entryGroup.Count();
                if (expenseCount == entryCount)
                    continue;
                warnings.Add(
                    $"تنبيه مطابقة غامضة: مصروفات موقع مدفوعة من " +
                    $"المكتب بتاريخ {entryGroup.Key.Date:yyyy-MM-dd} " +
                    $"وبمبلغ {entryGroup.Key.Amount:N2} ج.م عددها " +
                    $"{expenseCount}، وقيود Expense على حساب العميل " +
                    $"المطابقة لها بالتاريخ والمبلغ عددها {entryCount} " +
                    $"— حُسب المقابل المؤكد العدد فقط " +
                    $"({Math.Min(expenseCount, entryCount)}) في " +
                    "تكاليف هذا المشروع المسجلة على حساب العميل، " +
                    "واربط الباقي صراحة بالمصروف لرفع الغموض.");
            }
            foreach (var expense in remainingExpenses.ToList())
            {
                var entry = unlinkedEntries.FirstOrDefault(t =>
                    t.Date.Date == expense.Date.Date && t.Amount == expense.Amount);
                if (entry == null) continue;
                unlinkedEntries.Remove(entry);
                remainingExpenses.Remove(expense);
                total += entry.Amount;
            }

            // مصروف واحد قد يقابله أكثر من قيد على حساب العميل
            // بتاريخ مختلف (جواب التعدين 4,000 = 2,500+500+1,000).
            // لا نطابق إلا مجموعة جزئية وحيدة بمجموع المصروف تمامًا
            // من القيود المتبقية، فلا نخترع مقابلة غامضة.
            foreach (var expense in remainingExpenses.ToList())
            {
                var subset = UniqueSubsetSum(unlinkedEntries, expense.Amount);
                if (subset == null) continue;
                foreach (var entry in subset)
                    unlinkedEntries.Remove(entry);
                remainingExpenses.Remove(expense);
                total += expense.Amount;
            }
            return total;
        }

        /// <summary>
        /// مجموعة جزئية وحيدة من قيود موجبة مجموعها الهدف تمامًا،
        /// أو null عند الغياب/الغموض. بحث محدود العدد حتى لا
        /// يتحول تقرير كبير لبحث أسي.
        /// </summary>
        internal static List<Transaction>? UniqueSubsetSum(
            List<Transaction> entries, decimal target)
        {
            var candidates = entries.Where(t => t.Amount > 0m && t.Amount <= target)
                .Take(28).ToList();
            List<Transaction>? found = null;
            var current = new List<Transaction>();
            bool Search(int index, decimal sum)
            {
                if (sum == target && current.Count > 1)
                {
                    if (found != null) return true; // غامض
                    found = current.ToList();
                    return false;
                }
                if (index >= candidates.Count || sum >= target)
                    return false;
                current.Add(candidates[index]);
                if (Search(index + 1, sum + candidates[index].Amount))
                    return true;
                current.RemoveAt(current.Count - 1);
                return Search(index + 1, sum);
            }
            return Search(0, 0m) ? null : found;
        }

        private static void AddToBreakdown(
            List<(string Label, decimal Amount)> breakdown, string label, decimal amount)
        {
            var index = breakdown.FindIndex(x => x.Label == label);
            if (index >= 0)
                breakdown[index] = (label, breakdown[index].Amount + amount);
            else
                breakdown.Add((label, amount));
        }

        /// <summary>
        /// توزيع فاتورة شراء على المراحل في تفصيل التكاليف من
        /// تخصيصات استحقاقات أتعابها المسجلة (أساس كل مرحلة):
        /// الأساس الكامل يوزَّع كما هو، والأساس الجزئي يوزَّع
        /// وباقي الفاتورة «غير مرتبطة بمرحلة» بصراحة، والأساس
        /// الزائد عن قيمة الفاتورة (تخصيص قديم) يوزَّع بنفس
        /// نسب مراحله على قيمة الفاتورة. بلا تخصيص مسجل تبقى
        /// الفاتورة كلها «غير مرتبطة بمرحلة» — لا مرحلة مخترعة.
        /// مجموع ما يُضاف يساوي قيمة الفاتورة دائمًا.
        /// </summary>
        private static void AddInvoiceToStageBreakdown(
            List<(string Label, decimal Amount)> byStage,
            PurchaseInvoice invoice,
            Dictionary<int, List<(int StageId, decimal Basis)>> allocations,
            Dictionary<int, string> stageNames)
        {
            const string unlinked = "غير مرتبطة بمرحلة";
            if (!allocations.TryGetValue(invoice.ID, out var parts)
                || parts.Count == 0)
            {
                AddToBreakdown(byStage, unlinked, invoice.TotalAmount);
                return;
            }

            var basisTotal = parts.Sum(p => p.Basis);
            if (basisTotal <= 0m)
            {
                AddToBreakdown(byStage, unlinked, invoice.TotalAmount);
                return;
            }

            // أساس زائد عن الفاتورة: نفس نسب المراحل على قيمتها.
            var scale = basisTotal > invoice.TotalAmount
                ? invoice.TotalAmount / basisTotal : 1m;
            var allocated = 0m;
            foreach (var (stageId, basis) in parts)
            {
                var amount = basis * scale;
                allocated += amount;
                var label = stageNames.TryGetValue(stageId, out var name)
                    ? name : unlinked;
                AddToBreakdown(byStage, label, amount);
            }
            var remainder = invoice.TotalAmount - allocated;
            if (Math.Abs(remainder) > 0.005m)
                AddToBreakdown(byStage, unlinked, remainder);
        }

        /// <summary>
        /// حارس تساوي المجاميع قبل إصدار التقرير: مجموع تفصيل
        /// التكاليف بالفئة ومجموعه بالمرحلة يجب أن يساوي كلٌّ
        /// منهما إجمالي التكاليف المعروض (تكاليف المشروع + ما
        /// دفعه المكتب نيابةً عن العميل في هذا المشروع). عدم
        /// التساوي عيب عرض يوقف الإصدار برسالة عربية بسيطة بدل
        /// تقرير يصل العميل بأرقام متناقضة.
        /// </summary>
        internal static void ValidateCostBreakdownTotals(
            SiteReportProjectCosts costs)
        {
            var total = costs.ProjectCosts + costs.PassThroughPaidByOffice;
            var byCategory = costs.ByCategory.Sum(x => x.Amount);
            var byStage = costs.ByStage.Sum(x => x.Amount);
            if (Math.Abs(byCategory - total) > 0.01m
                || Math.Abs(byStage - total) > 0.01m)
            {
                throw new InvalidOperationException(
                    "تعذّر إصدار التقرير: مجموع تفصيل التكاليف " +
                    "لا يساوي إجمالي تكاليف المشروع. " +
                    "راجع تكاليف المشروع ثم حاول مرة أخرى.");
            }
        }
    }
}
