using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// تسوية أتعاب فواتير الشراء المسندة لبند أتعاب (فرش افتراضيًا)
    /// أيًا كان الدافع، ومنها دفع العميل للمورد مباشرة.
    ///
    /// النموذج المحاسبي: قيمة الفاتورة تكلفة مشروع موثقة على العميل، لكنها
    /// لا تدخل خزينة المكتب ولا تُنشئ مديونية مورد عليه ولا تُحمَّل على رصيد
    /// العميل كتكلفة مشتريات. الذي يدخل رصيد العميل فقط هو أتعاب نسبة
    /// الإشراف المستحقة بعد اعتماد/استلام الفاتورة وربطها بعقد نسبة.
    ///
    /// الاستحقاق نفسه Append-only في SupervisionFeeAccruals بآلية الفروق:
    /// لا يُعدَّل صف قائم ولا يُحذف، وكل تعديل قيمة أو مرتجع أو خصم ممثل في
    /// بنود الفاتورة، أو إلغاء اعتماد، أو تحويل الدافع، أو تغيير العقد/
    /// المشروع، يكتب صف Delta يجعل الصافي مساويًا للهدف الحالي. وبجانب
    /// السجل توجد مرآة Transaction واحدة فقط من نوع SupervisionFeeAccrual
    /// بمبلغ صافي الأتعاب حتى يظهر المستحق في رصيد العميل؛ تُحذف المرآة
    /// إذا أصبح الصافي صفرًا.
    ///
    /// الخدمة تعمل على AppDbContext نفسه الذي يستخدمه المستدعي ولا تبدأ
    /// Transaction خارجيًا ولا تلتزمه. لكنها تستدعي SaveChangesAsync داخلها
    /// عمدًا بعد كتابة الفروق والمرآة؛ فإن كان المستدعي قد فتح Transaction
    /// على السياق نفسه بقي الحفظ داخلها ولم يُعتمد نهائيًا إلا عند Commit
    /// المستدعي، وإن لم يفتح حفظت الخدمة تسويتها بنفسها. لذلك يجب تمرير
    /// فاتورة محفوظة أصلًا ولها ID، وأي تعديلات متعقبة أخرى على السياق
    /// نفسه قد تُحفظ مع هذا النداء كما يحدث مع أي SaveChanges مشترك.
    /// </summary>
    public class ClientDirectPurchaseService
    {
        private readonly AppDbContext _context;
        private readonly RecordSubject? _recordSubject;

        public ClientDirectPurchaseService(
            AppDbContext context, RecordSubject? recordSubject = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _recordSubject = recordSubject;
        }

        // مهمة 39: فاتورة الشراء سجل حسابات؛ تسويتها تعديل
        // وتجهيز حذفها حذف، وكلاهما بإنفاذ RecordAccessPolicy
        // في الخدمة (مديول الحسابات معطّل لهذا المكتب أو دور
        // بلا الصلاحية أو مبلغ فوق حد الفاعل = رفض عربي قبل
        // أي كتابة)، لا بحارس زر في صفحة المشتريات وحده.
        private void RequireInvoice(
            PurchaseInvoice invoice, RecordAction action) =>
            RecordAccessGate.Require(
                _recordSubject,
                RecordAccessGate.AccountRecord(
                    "purchase-invoice", invoice.ID,
                    invoice.TotalAmount),
                action);

        /// <summary>
        /// أتعاب النسبة من صافي قيمة الفاتورة المسجلة، مقربة لقرشين.
        /// مثال: 100,000 × 10% = 10,000 فقط، لا قيمة المشتريات نفسها.
        /// </summary>
        public static decimal CalculateFee(decimal totalAmount, decimal feePercentage)
            => Math.Round(totalAmount * feePercentage / 100m, 2, MidpointRounding.AwayFromZero);

        /// <summary>الصيغة نفسها من إجمالي فاتورة محددة.</summary>
        public static decimal CalculateFee(PurchaseInvoice invoice, decimal feePercentage)
        {
            if (invoice == null) throw new ArgumentNullException(nameof(invoice));
            return CalculateFee(invoice.TotalAmount, feePercentage);
        }

        /// <summary>
        /// يعيد تسوية استحقاق فاتورة محفوظة إلى هدفها الحالي ويعيد صافي
        /// الأتعاب المستحقة بعد التسوية.
        ///
        /// الهدف موجب فقط إذا كانت الفاتورة معتمدة، ودافعها العميل مباشرة
        /// (مسددة أو ستُسدد)، ومرتبطة بعقد إشراف بنسبة يخص العميل نفسه.
        /// النسبة مجمّدة: أول نسبة ظهرت في استحقاقات هذه الفاتورة، وإلا
        /// AppliedFeePercentage المحفوظة عليها، وإلا نسبة العقد الحالية ثم
        /// تُحفظ على الفاتورة. تغيير شروط العقد لاحقًا لا يعيد تسعير فاتورة
        /// سبق استحقاقها؛ وتغيير العقد أو المشروع يعكس الصافي القديم تحت
        /// إسناده الأصلي ويستحق الهدف تحت الإسناد الجديد.
        ///
        /// في حالتي الدفع المباشر تُحذف أي معاملة CostOfPurchase مرتبطة،
        /// ولا تُنشأ هنا أي حركة خزينة أو دفعة مورد. وفي حالة Office يُصفَّر
        /// استحقاق الدفع المباشر ومرآته فقط، ويترك CostOfPurchase لمسار
        /// المشتريات التاريخي الذي يملكه المستدعي.
        /// </summary>
        public async Task<decimal> ReconcileInvoiceAsync(PurchaseInvoice invoice, string? user = null)
        {
            ValidateSavedInvoice(invoice);
            RequireInvoice(invoice, RecordAction.Edit);
            if (!Enum.IsDefined(typeof(PurchaseInvoicePayer), invoice.Payer))
                throw new InvalidOperationException("حالة دافع فاتورة الشراء غير معروفة؛ اختر المكتب أو دفع العميل مباشرة.");
            if (invoice.TotalAmount < 0m)
                throw new InvalidOperationException("إجمالي فاتورة الشراء لا يمكن أن يكون بالسالب؛ سجّل المرتجع بتعديل بنود الفاتورة الأصلية.");

            var entryState = _context.Entry(invoice).State;
            if (entryState == EntityState.Added)
                throw new InvalidOperationException("احفظ فاتورة الشراء أولًا حتى يصبح لها رقم داخلي، ثم سوِّ أتعاب الدفع المباشر.");
            if (entryState == EntityState.Deleted)
                throw new InvalidOperationException("فاتورة الشراء موسومة للحذف؛ استخدم تجهيز الحذف لعكس الاستحقاق قبل حذفها.");

            bool originallyPaid = invoice.IsPaid;
            DateTime? originallyApprovedAt = invoice.ApprovedAt;
            decimal? originallyAppliedPercentage = invoice.AppliedFeePercentage;
            int? originallyFeeItemId = invoice.FeeItemId;
            int? originallyContractId = invoice.SupervisionContractId;
            SupervisionFeeItem? feeItem = null;

            var existingRows = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.PurchaseInvoicePercentage &&
                            a.SourceId == invoice.ID)
                .OrderBy(a => a.Id)
                .ToListAsync();

            decimal? frozenPercentage = existingRows
                .Where(a => a.AppliedPercentage.HasValue && a.AppliedPercentage.Value > 0m)
                .Select(a => a.AppliedPercentage)
                .FirstOrDefault();
            if (!frozenPercentage.HasValue && invoice.AppliedFeePercentage.HasValue)
            {
                if (invoice.AppliedFeePercentage.Value <= 0m)
                    throw new InvalidOperationException("النسبة المجمّدة على فاتورة الشراء يجب أن تكون أكبر من صفر؛ صحح النسبة أو امسحها لتأخذ نسبة العقد الحالية.");
                frozenPercentage = invoice.AppliedFeePercentage.Value;
            }

            decimal targetFee = 0m;
            // فاتورة مكتب بلا بند أتعاب سلوكها تاريخي بلا أتعاب؛
            // مسندة لبند (شراء نيابة عن العميل) تستحق نسبة بندها
            // فوق استرداد إجماليها. دفع العميل مباشرة يستحق دائمًا.
            bool feeBearing = invoice.Payer != PurchaseInvoicePayer.Office
                              || invoice.FeeItemId.HasValue;
            string zeroReason = !feeBearing
                ? "فاتورة مكتب بلا بند أتعاب"
                : "عدم اعتماد فاتورة الشراء بعد";

            if (feeBearing)
            {
                ProfessionalSupervisionContract? contract = null;
                SiteProject? project = null;

                if (!invoice.ClientId.HasValue)
                    throw new InvalidOperationException("فاتورة الشراء المسندة لبند أتعاب أو التي يدفعها العميل مباشرة يجب أن ترتبط بعميل محدد.");
                bool clientExists = await _context.Clients
                    .AnyAsync(c => c.ID == invoice.ClientId.Value);
                if (!clientExists)
                    throw new InvalidOperationException("العميل المرتبط بفاتورة الدفع المباشر غير موجود؛ اختر عميلًا صحيحًا قبل الحفظ.");

                if (invoice.SupervisionContractId.HasValue)
                {
                    contract = await _context.ProfessionalSupervisionContracts
                        .FirstOrDefaultAsync(c => c.ID == invoice.SupervisionContractId.Value);
                    if (contract == null)
                        throw new InvalidOperationException("عقد الإشراف المرتبط بفاتورة الدفع المباشر غير موجود؛ اختر عقد نسبة صحيحًا.");
                    if (contract.ClientId != invoice.ClientId.Value)
                        throw new InvalidOperationException("عقد الإشراف المختار لا يخص عميل فاتورة الدفع المباشر؛ اختر عقدًا من عقود العميل نفسه.");
                }

                if (invoice.FeeItemId.HasValue)
                {
                    feeItem = await _context.SupervisionFeeItems
                        .FirstOrDefaultAsync(i => i.Id == invoice.FeeItemId.Value);
                    if (feeItem == null)
                        throw new InvalidOperationException("بند الأتعاب المختار للفاتورة غير موجود؛ اختر بندًا صحيحًا.");
                    if (contract == null)
                    {
                        contract = await _context.ProfessionalSupervisionContracts
                            .FirstOrDefaultAsync(c => c.ID == feeItem.SupervisionContractId);
                        if (contract == null)
                            throw new InvalidOperationException("عقد بند الأتعاب المختار غير موجود.");
                        invoice.SupervisionContractId = contract.ID;
                        if (contract.ClientId != invoice.ClientId.Value)
                            throw new InvalidOperationException("بند الأتعاب المختار لا يخص عميل الفاتورة؛ اختر بندًا من عقود العميل نفسه.");
                    }
                    else if (feeItem.SupervisionContractId != contract.ID)
                    {
                        throw new InvalidOperationException("بند الأتعاب المختار لا يخص عقد الإشراف المختار للفاتورة.");
                    }
                }

                if (invoice.SiteProjectId.HasValue)
                {
                    project = await _context.SiteProjects
                        .FirstOrDefaultAsync(p => p.Id == invoice.SiteProjectId.Value);
                    if (project == null)
                        throw new InvalidOperationException("مشروع الموقع المرتبط بفاتورة الدفع المباشر غير موجود؛ اختر مشروعًا صحيحًا أو اتركه فارغًا.");
                    if (project.ClientId != invoice.ClientId.Value)
                        throw new InvalidOperationException("مشروع الموقع المختار لا يخص عميل فاتورة الدفع المباشر؛ اختر مشروعًا من مشاريع العميل نفسه.");
                    if (project.SupervisionContractId.HasValue &&
                        invoice.SupervisionContractId.HasValue &&
                        project.SupervisionContractId.Value != invoice.SupervisionContractId.Value)
                    {
                        throw new InvalidOperationException("مشروع الموقع مرتبط بعقد إشراف مختلف عن العقد المختار للفاتورة؛ وحّد العقد والمشروع قبل الحفظ.");
                    }
                }

                // حالة السداد في الدفع المباشر وصف لدفع العميل للمورد،
                // لا اشتقاق من دفعات مورد مكتبية لا يجوز أن توجد أصلًا.
                if (invoice.Payer != PurchaseInvoicePayer.Office)
                    invoice.IsPaid = invoice.Payer == PurchaseInvoicePayer.ClientDirectPaid;
                if (!invoice.IsApproved)
                    invoice.ApprovedAt = null;

                if (invoice.IsApproved)
                {
                    if (contract == null)
                    {
                        throw new InvalidOperationException(project?.SupervisionContractId.HasValue == true
                            ? "اعتماد فاتورة دفع مباشر يحتاج اختيار عقد الإشراف بنسبة؛ المشروع المختار مرتبط بعقد، فاختره في حقل عقد النسبة قبل الحفظ."
                            : "اعتماد فاتورة دفع مباشر يحتاج اختيار عقد إشراف بنسبة يخص العميل حتى تُحتسب الأتعاب المستحقة.");
                    }

                    if (contract.EffectiveKind != SupervisionContractKind.Percentage)
                    {
                        bool hasNetUnderContract = existingRows
                            .Where(a => a.SupervisionContractId == contract.ID)
                            .Sum(a => a.Amount) != 0m;
                        if (!hasNetUnderContract)
                            throw new InvalidOperationException("عقد الإشراف المختار ليس عقد نسبة مئوية؛ اختر عقد نسبة لاحتساب أتعاب فاتورة الدفع المباشر.");

                        // تغيّر نوع العقد بعد استحقاق قائم: لا نجمّد تعديل
                        // الفاتورة بخطأ، بل نصفّر الاستحقاق القديم بفروق
                        // عكسية لأن أساس النسبة لم يعد قائمًا.
                        zeroReason = "تغيّر نوع عقد الإشراف بعيدًا عن النسبة المئوية";
                    }
                    else
                    {
                        // افتراضيًا فاتورة الشراء على بند الفرش (أو بند
                        // العقد القائم) ما لم يُختر بند آخر صراحة.
                        if (feeItem == null)
                        {
                            var feeService = new SimpleAccountingAppNew.Services.SiteManagement.SupervisionFeeService(_context);
                            await feeService.EnsureFeeItemsAsync(contract, isNewContract: false);
                            feeItem = await feeService.ResolveDefaultFeeItemAsync(
                                contract.ID, SupervisionFeeItemKind.Furnishing);
                            invoice.FeeItemId = feeItem?.Id;
                        }
                        if (!frozenPercentage.HasValue)
                        {
                            decimal itemPercentage = feeItem?.Percentage ?? contract.FeesPercentage;
                            if (itemPercentage <= 0m)
                                throw new InvalidOperationException("نسبة بند أتعاب الفاتورة يجب أن تكون أكبر من صفر قبل اعتمادها.");
                            frozenPercentage = itemPercentage;
                        }

                        invoice.AppliedFeePercentage = frozenPercentage.Value;
                        // أساس نسبة الفرش: إجمالي الفاتورة كما هو مسجل.
                        targetFee = CalculateFee(invoice.TotalAmount, frozenPercentage.Value);
                    }
                }
            }

            bool changed = ReconcileAccrualRows(
                invoice, existingRows, targetFee, frozenPercentage, zeroReason, user);

            changed |= await ReconcileMirrorAndCostAsync(invoice, targetFee, frozenPercentage);

            bool invoiceChanged =
                invoice.IsPaid != originallyPaid ||
                invoice.ApprovedAt != originallyApprovedAt ||
                invoice.AppliedFeePercentage != originallyAppliedPercentage ||
                invoice.FeeItemId != originallyFeeItemId ||
                invoice.SupervisionContractId != originallyContractId;
            if (invoiceChanged)
            {
                invoice.UpdatedAtUtc = DateTime.UtcNow;
                PersistDetachedInvoiceFields(invoice);
                changed = true;
            }

            if (changed)
                await _context.SaveChangesAsync();

            // ضبط تقريب إجمالي العقد (والعقود السابقة عند نقل
            // الإسناد) على النسبة من إجمالي الأساس.
            var roundingService = new SimpleAccountingAppNew.Services.SiteManagement
                .SupervisionFeeService(_context);
            var affectedContracts = existingRows
                .Select(a => a.SupervisionContractId)
                .Append(invoice.SupervisionContractId ?? 0)
                .Where(id => id > 0)
                .Distinct();
            foreach (int affectedId in affectedContracts)
                await roundingService.ReconcileRoundingAdjustmentsAsync(affectedId);

            return targetFee;
        }

        /// <summary>
        /// يجهّز حذف فاتورة محفوظة: يعكس كل صافي استحقاقها بصفوف Append-only
        /// تحت العقد والمشروع الأصليين، ويحذف مرآة الأتعاب وأي CostOfPurchase
        /// مرتبط حتى لا يبقى يتيم بعد حذف الفاتورة. يقبل Snapshot منفصلة عن
        /// السياق (يكفي ID ورقم الفاتورة وإجماليها) ولا يحدّث صف الفاتورة
        /// نفسه. يُستدعى بعد تأكيد الحذف وداخل Transaction المستدعي إن وجدت،
        /// لأنه يستدعي SaveChangesAsync على السياق نفسه كما في التسوية.
        /// يعيد صافي الأتعاب بعد التجهيز، وهو صفر دائمًا عند النجاح.
        /// </summary>
        public async Task<decimal> PrepareDeleteAsync(PurchaseInvoice invoiceSnapshot, string? user = null)
        {
            ValidateSavedInvoice(invoiceSnapshot);
            RequireInvoice(invoiceSnapshot, RecordAction.Delete);

            var existingRows = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.PurchaseInvoicePercentage &&
                            a.SourceId == invoiceSnapshot.ID)
                .OrderBy(a => a.Id)
                .ToListAsync();

            decimal? frozenPercentage = existingRows
                .Where(a => a.AppliedPercentage.HasValue && a.AppliedPercentage.Value > 0m)
                .Select(a => a.AppliedPercentage)
                .FirstOrDefault();
            if (!frozenPercentage.HasValue &&
                invoiceSnapshot.AppliedFeePercentage.HasValue &&
                invoiceSnapshot.AppliedFeePercentage.Value > 0m)
            {
                frozenPercentage = invoiceSnapshot.AppliedFeePercentage.Value;
            }

            bool changed = ReconcileAccrualRows(
                invoiceSnapshot, existingRows, 0m, frozenPercentage,
                "حذف فاتورة الشراء", user);

            var linkedTransactions = await _context.Transactions
                .Where(t => t.PurchaseInvoiceId == invoiceSnapshot.ID &&
                            (t.Type == TransactionType.SupervisionFeeAccrual ||
                             t.Type == TransactionType.CostOfPurchase))
                .ToListAsync();
            if (linkedTransactions.Count > 0)
            {
                _context.Transactions.RemoveRange(linkedTransactions);
                changed = true;
            }

            if (changed)
                await _context.SaveChangesAsync();

            var roundingService = new SimpleAccountingAppNew.Services.SiteManagement
                .SupervisionFeeService(_context);
            foreach (int affectedId in existingRows
                         .Select(a => a.SupervisionContractId).Distinct())
                await roundingService.ReconcileRoundingAdjustmentsAsync(affectedId);

            return 0m;
        }

        private bool ReconcileAccrualRows(
            PurchaseInvoice invoice,
            System.Collections.Generic.List<SupervisionFeeAccrual> existingRows,
            decimal targetFee,
            decimal? frozenPercentage,
            string zeroReason,
            string? user)
        {
            bool changed = false;
            decimal matchedNet = 0m;

            foreach (var group in existingRows.GroupBy(a => new { a.SupervisionContractId, a.SiteProjectId, a.FeeItemId }))
            {
                decimal groupNet = group.Sum(a => a.Amount);
                bool isTargetAttribution = targetFee > 0m &&
                    invoice.SupervisionContractId.HasValue &&
                    group.Key.SupervisionContractId == invoice.SupervisionContractId.Value &&
                    group.Key.SiteProjectId == invoice.SiteProjectId &&
                    group.Key.FeeItemId == invoice.FeeItemId;

                if (isTargetAttribution)
                {
                    matchedNet += groupNet;
                }
                else if (groupNet != 0m)
                {
                    decimal? groupPercentage = frozenPercentage ?? group
                        .Where(a => a.AppliedPercentage.HasValue && a.AppliedPercentage.Value > 0m)
                        .Select(a => a.AppliedPercentage)
                        .FirstOrDefault();
                    string note = targetFee > 0m
                        ? $"عكس استحقاق أتعاب إشراف سابق لفاتورة شراء رقم {invoice.InvoiceNumber} بسبب تغيير العقد أو المشروع أو بند الأتعاب"
                        : $"عكس استحقاق أتعاب إشراف فاتورة شراء رقم {invoice.InvoiceNumber} بسبب {zeroReason}";
                    AddAccrualRow(invoice, group.Key.SupervisionContractId, group.Key.SiteProjectId,
                        group.Key.FeeItemId, -groupNet, groupPercentage, note, user);
                    changed = true;
                }
            }

            if (targetFee > 0m && invoice.SupervisionContractId.HasValue)
            {
                decimal delta = Math.Round(targetFee - matchedNet, 2, MidpointRounding.AwayFromZero);
                if (delta != 0m)
                {
                    AddAccrualRow(invoice, invoice.SupervisionContractId.Value, invoice.SiteProjectId,
                        invoice.FeeItemId, delta, frozenPercentage,
                        $"تسوية استحقاق أتعاب بند من فاتورة شراء رقم {invoice.InvoiceNumber}",
                        user);
                    changed = true;
                }
            }

            // لا حفظ هنا: المستدعي يحفظ الفروق والمرآة وتعديلات الفاتورة
            // في SaveChanges واحدة على السياق نفسه.
            return changed;
        }

        private void AddAccrualRow(
            PurchaseInvoice invoice,
            int supervisionContractId,
            int? siteProjectId,
            int? feeItemId,
            decimal amount,
            decimal? appliedPercentage,
            string note,
            string? user)
        {
            _context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
            {
                SupervisionContractId = supervisionContractId,
                SiteProjectId = siteProjectId,
                StageId = null,
                FeeItemId = feeItemId,
                SourceType = SupervisionAccrualSource.PurchaseInvoicePercentage,
                SourceId = invoice.ID,
                Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero),
                BasisAmount = invoice.TotalAmount,
                AppliedPercentage = appliedPercentage,
                CreatedAt = DateTime.Now,
                CreatedByUser = TrimToLength(user, 100),
                Note = TrimToLength(note, 500),
                UpdatedAtUtc = DateTime.UtcNow,
                SyncId = Guid.NewGuid().ToString()
            });
        }

        private async Task<bool> ReconcileMirrorAndCostAsync(
            PurchaseInvoice invoice,
            decimal targetFee,
            decimal? frozenPercentage)
        {
            bool changed = false;
            var linkedTransactions = await _context.Transactions
                .Where(t => t.PurchaseInvoiceId == invoice.ID &&
                            (t.Type == TransactionType.SupervisionFeeAccrual ||
                             t.Type == TransactionType.CostOfPurchase))
                .OrderBy(t => t.ID)
                .ToListAsync();

            if (invoice.Payer != PurchaseInvoicePayer.Office)
            {
                var costTransactions = linkedTransactions
                    .Where(t => t.Type == TransactionType.CostOfPurchase)
                    .ToList();
                if (costTransactions.Count > 0)
                {
                    _context.Transactions.RemoveRange(costTransactions);
                    changed = true;
                }
            }

            var mirrors = linkedTransactions
                .Where(t => t.Type == TransactionType.SupervisionFeeAccrual)
                .ToList();

            if (targetFee <= 0m)
            {
                if (mirrors.Count > 0)
                {
                    _context.Transactions.RemoveRange(mirrors);
                    changed = true;
                }
                return changed;
            }

            string? clientName = invoice.ClientId.HasValue
                ? await _context.Clients
                    .Where(c => c.ID == invoice.ClientId.Value)
                    .Select(c => c.OwnerName)
                    .FirstOrDefaultAsync()
                : null;

            var mirror = mirrors.FirstOrDefault();
            if (mirror == null)
            {
                mirror = new Transaction { Type = TransactionType.SupervisionFeeAccrual };
                _context.Transactions.Add(mirror);
                changed = true;
            }

            string percentageText = frozenPercentage.HasValue
                ? frozenPercentage.Value.ToString("0.####")
                : "—";
            string paymentCode = string.IsNullOrWhiteSpace(invoice.InvoiceNumber)
                ? $"PI-{invoice.ID}"
                : invoice.InvoiceNumber.Trim();
            DateTime mirrorDate = invoice.ApprovedAt ?? invoice.InvoiceDate;

            string desiredPaymentCode = TrimToLength(paymentCode, 50) ?? string.Empty;
            string? feeItemName = invoice.FeeItemId.HasValue
                ? await _context.SupervisionFeeItems
                    .Where(i => i.Id == invoice.FeeItemId.Value)
                    .Select(i => i.Name)
                    .FirstOrDefaultAsync()
                : null;
            string itemLabel = string.IsNullOrWhiteSpace(feeItemName)
                ? "أتعاب إشراف" : $"أتعاب {feeItemName}";
            string desiredItem = invoice.Payer == PurchaseInvoicePayer.Office
                ? $"{itemLabel} بنسبة {percentageText}% من فاتورة شراء اشتراها المكتب نيابة عن العميل رقم {invoice.InvoiceNumber}"
                : $"{itemLabel} بنسبة {percentageText}% من فاتورة شراء دفعها العميل مباشرة رقم {invoice.InvoiceNumber}";
            string desiredNotes =
                $"قاعدة النسبة: إجمالي فاتورة الشراء كما هو مسجل {invoice.TotalAmount:N2} × {percentageText}% = {targetFee:N2}. " +
                (invoice.Payer == PurchaseInvoicePayer.Office
                    ? "اشترى المكتب نيابة عن العميل: إجمالي الفاتورة مسترد منه بقيد تكلفة المشتريات، وهذا القيد أتعاب البند فقط بلا ازدواج."
                    : "دفع العميل للمورد مباشرة؛ لا يدخل مبلغ المشتريات خزينة المكتب ولا يُسجل مديونية مورد عليه، والمستحق على العميل هنا هو أتعاب الإشراف فقط.");
            string desiredFromAccount = string.IsNullOrWhiteSpace(clientName) ? "العميل" : clientName;

            bool mirrorChanged =
                mirror.Type != TransactionType.SupervisionFeeAccrual ||
                mirror.PaymentCode != desiredPaymentCode ||
                mirror.Item != desiredItem ||
                mirror.Amount != targetFee ||
                mirror.Date != mirrorDate ||
                mirror.Notes != desiredNotes ||
                mirror.FromAccount != desiredFromAccount ||
                mirror.ToAccount != "أتعاب إشراف" ||
                mirror.Operation != "استحقاق أتعاب إشراف" ||
                mirror.ClientId != invoice.ClientId ||
                mirror.PurchaseInvoiceId != invoice.ID ||
                mirror.PaymentStatus != "Unpaid" ||
                mirror.IsArchived;
            if (mirrorChanged)
            {
                mirror.Type = TransactionType.SupervisionFeeAccrual;
                mirror.PaymentCode = desiredPaymentCode;
                mirror.Item = desiredItem;
                mirror.Amount = targetFee;
                mirror.Date = mirrorDate;
                mirror.Notes = desiredNotes;
                mirror.FromAccount = desiredFromAccount;
                mirror.ToAccount = "أتعاب إشراف";
                mirror.Operation = "استحقاق أتعاب إشراف";
                mirror.ClientId = invoice.ClientId;
                mirror.PurchaseInvoiceId = invoice.ID;
                mirror.PaymentStatus = "Unpaid";
                mirror.IsArchived = false;
                mirror.UpdatedAtUtc = DateTime.UtcNow;
                changed = true;
            }

            foreach (var duplicate in mirrors.Skip(1))
            {
                _context.Transactions.Remove(duplicate);
                changed = true;
            }

            return changed;
        }

        private void PersistDetachedInvoiceFields(PurchaseInvoice invoice)
        {
            if (_context.Entry(invoice).State != EntityState.Detached)
                return;

            var tracked = _context.PurchaseInvoices.Local
                .FirstOrDefault(pi => pi.ID == invoice.ID);
            if (tracked != null && !ReferenceEquals(tracked, invoice))
            {
                tracked.IsPaid = invoice.IsPaid;
                tracked.ApprovedAt = invoice.ApprovedAt;
                tracked.AppliedFeePercentage = invoice.AppliedFeePercentage;
                tracked.FeeItemId = invoice.FeeItemId;
                tracked.SupervisionContractId = invoice.SupervisionContractId;
                tracked.UpdatedAtUtc = invoice.UpdatedAtUtc;
                return;
            }

            // Stub بالمعرف فقط بدل إرفاق Snapshot كاملة بعلاقاتها، حتى لا
            // يصطدم الإرفاق بنسخ متعقبة من العميل/العقد/المشروع/البنود
            // ولا تُكتب أي حقول أخرى من Snapshot قديمة.
            var stub = new PurchaseInvoice
            {
                ID = invoice.ID,
                IsPaid = invoice.IsPaid,
                ApprovedAt = invoice.ApprovedAt,
                AppliedFeePercentage = invoice.AppliedFeePercentage,
                FeeItemId = invoice.FeeItemId,
                SupervisionContractId = invoice.SupervisionContractId,
                UpdatedAtUtc = invoice.UpdatedAtUtc
            };
            _context.PurchaseInvoices.Attach(stub);
            var entry = _context.Entry(stub);
            entry.Property(pi => pi.IsPaid).IsModified = true;
            entry.Property(pi => pi.ApprovedAt).IsModified = true;
            entry.Property(pi => pi.AppliedFeePercentage).IsModified = true;
            entry.Property(pi => pi.FeeItemId).IsModified = true;
            entry.Property(pi => pi.SupervisionContractId).IsModified = true;
            entry.Property(pi => pi.UpdatedAtUtc).IsModified = true;
        }

        private static void ValidateSavedInvoice(PurchaseInvoice invoice)
        {
            if (invoice == null) throw new ArgumentNullException(nameof(invoice));
            if (invoice.ID <= 0)
                throw new InvalidOperationException("احفظ فاتورة الشراء أولًا حتى يصبح لها رقم داخلي، ثم سوِّ أتعاب الدفع المباشر.");
        }

        private static string? TrimToLength(string? value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string trimmed = value.Trim();
            return trimmed.Length <= maxLength ? trimmed : trimmed.Substring(0, maxLength);
        }
    }
}
