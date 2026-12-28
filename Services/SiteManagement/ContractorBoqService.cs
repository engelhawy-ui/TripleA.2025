using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>رفض قاعدة عمل في مستخلص BOQ برسالة عربية جاهزة للعرض.</summary>
    public class ContractorBoqException : InvalidOperationException
    {
        public ContractorBoqException(string message) : base(message) { }
    }

    /// <summary>فاعل إجراء مستخلص BOQ من جلسة المستخدم — بالمفتاح لا بالاسم.</summary>
    public sealed record BoqActor(
        int? UserKey, string? Username, UserRole? Role)
    {
        public static BoqActor FromSession()
        {
            var user = CurrentUser.LoggedInUser;
            return new BoqActor(user?.Id, user?.Username, user?.Role);
        }
    }

    /// <summary>سطر جدول كميات مدخل.</summary>
    public sealed class BoqLineInput
    {
        public string? Code { get; set; }
        public string Description { get; set; } = string.Empty;
        public string? Unit { get; set; }
        public decimal ContractQuantity { get; set; }
        public decimal UnitPrice { get; set; }
        public string SourceKind { get; set; } = BoqLineSources.Contract;
        public int? ChangeOrderId { get; set; }
        public string? PriceSource { get; set; }
    }

    /// <summary>مدخلات إنشاء اتفاق مقاول بجدول كميات وشروط صريحة.</summary>
    public sealed class ContractorAgreementInput
    {
        public int ProjectId { get; set; }
        public int? StageId { get; set; }
        public int SupplierOrContractorId { get; set; }
        public string Title { get; set; } = string.Empty;
        public SiteExpensePaidBy PaidBy { get; set; } =
            SiteExpensePaidBy.Office;
        /// <summary>نسبة احتجاز صريحة من الاتفاق — صفر = لا احتجاز، لا افتراضي.</summary>
        public decimal RetentionPercentage { get; set; }
        public decimal? RetentionCapAmount { get; set; }
        public decimal AdvanceAmount { get; set; }
        public decimal AdvanceRecoveryPercentage { get; set; }
        public string? TermsText { get; set; }
        public List<BoqLineInput> Lines { get; set; } = new();
    }

    /// <summary>خصم مفصل مدخل على مستخلص.</summary>
    public sealed class CertificateDeductionInput
    {
        public string Description { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string? DocumentReference { get; set; }
    }

    /// <summary>
    /// مدخلات مسودة مستخلص: كمية تراكمية مقاسة لكل سطر
    /// (سطر غائب = لا تقدم عن السابق)، وخصومات مفصلة.
    /// </summary>
    public sealed class ProgressCertificateInput
    {
        public DateTime MeasurementDate { get; set; } = DateTime.Today;
        public DateTime? PeriodFrom { get; set; }
        public DateTime? PeriodTo { get; set; }
        public bool IsFinal { get; set; }
        public string? Notes { get; set; }
        public Dictionary<int, decimal> CumulativeQuantities { get; set; }
            = new();
        public List<CertificateDeductionInput> Deductions { get; set; }
            = new();
    }

    /// <summary>
    /// ملخص اتفاق مقاول تراكمي — مصدر الالتزام الواحد:
    /// فواتير مستخلص وإشعاراتها الدائنة بقيمتها الإجمالية،
    /// والاحتجاز تصنيف محتجَز منها بسجل إفراج لا مبلغ
    /// إضافي فوقها، فلا عدّ مزدوج. ربط الدفعات تصنيف
    /// إلحاقي لدفعات مورد قائمة (لا مال جديد): دفعات
    /// المستخلص تسدد المستحق الآن، والدفعة المقدمة
    /// المدفوعة منفصلة حتى لا تُخصم مرتين مع استردادها.
    /// تعريفات رصيد المورد وفواتير الشراء والخزينة القائمة
    /// لا تُمس هنا ولا تتغير بالتخصيص.
    /// </summary>
    public sealed record ContractorAgreementSummary(
        int AgreementId,
        decimal ContractValue,
        decimal CumulativeGrossAmount,
        decimal InvoicedGrossAmount,
        decimal RetentionHeldAmount,
        decimal RetentionReleasedAmount,
        decimal AdvanceAmount,
        decimal AdvanceRecoveredAmount,
        decimal AdvanceRemainingAmount,
        decimal DeductionsAmount,
        decimal NetPayableApprovedAmount,
        decimal TotalOwedBeforePayments,
        decimal PayableNowBeforePayments,
        int ApprovedCertificateCount,
        decimal CertificatePaymentsAllocatedAmount = 0m,
        decimal RemainingPayableNowAmount = 0m,
        decimal AdvancePaidAmount = 0m,
        decimal AdvanceRemainingToPayAmount = 0m);

    /// <summary>صف اتفاق في قائمة مشروع مع ملخصه التراكمي.</summary>
    public sealed record BoqAgreementListItem(
        ContractorAgreement Agreement,
        string ContractorName,
        string? StageName,
        ContractorAgreementSummary Summary,
        int CertificateCount)
    {
        public string SummaryLine =>
            $"{Agreement.Title} — {ContractorName}" +
            (StageName == null ? string.Empty : $" — {StageName}") +
            $" | {Agreement.State} | مستخلصات {CertificateCount}" +
            $" (معتمد {Summary.ApprovedCertificateCount})" +
            $" | قيمة الاتفاق {Summary.ContractValue:N2} ج.م" +
            $" | مستحق الآن {Summary.PayableNowBeforePayments:N2}" +
            $" | مسدد مربوط {Summary.CertificatePaymentsAllocatedAmount:N2}" +
            $" | متبقٍّ الآن {Summary.RemainingPayableNowAmount:N2}" +
            $" | محتجَز باقٍ {Summary.RetentionHeldAmount:N2} ج.م";
    }

    /// <summary>تفاصيل اتفاق كاملة لشاشة واحدة وطباعة مستخلص.</summary>
    public sealed record BoqAgreementDetail(
        ContractorAgreement Agreement,
        string ProjectName,
        string? ProjectCode,
        string ContractorName,
        string? StageName,
        IReadOnlyList<BoqLine> Lines,
        IReadOnlyList<ProgressCertificate> Certificates,
        IReadOnlyList<ContractorCertificateInvoice> Invoices,
        IReadOnlyList<RetentionEvent> RetentionEvents,
        IReadOnlyList<CertificatePaymentAllocation> Allocations,
        IReadOnlyList<CertificateEvent> Events,
        ContractorAgreementSummary Summary);

    /// <summary>دفعة مورد قائمة قابلة للربط وباقيها غير المخصص.</summary>
    public sealed record BoqAllocatablePayment(
        SupplierPayment Payment,
        decimal AllocatedAmount,
        decimal RemainingAmount)
    {
        public string DisplayLine =>
            $"{Payment.TransactionNumber} — " +
            $"{Payment.PaymentDate:yyyy-MM-dd} — " +
            $"{Payment.PaymentMethod} — الدفعة {Payment.Amount:N2}" +
            $" ج.م | مربوط منها {AllocatedAmount:N2}" +
            $" | متاح للربط {RemainingAmount:N2} ج.م";
    }

    /// <summary>
    /// خدمة مستخلصات مقاولين BOQ (بند 8، قرارات المستخدم
    /// ومراجعة سند 2026-12-26 الملزمة): اتفاق وجدول كميات،
    /// قياس تراكمي بسابق مقفل، اعتماد أدمن/مدير فقط ينشئ
    /// فاتورة مستخلص مستقلة واحدة بقيمة الفترة الإجمالية
    /// (قيد فريد يمنع الازدواج) واحتجازًا منفصلًا بسجل
    /// إفراج، وعكس بإشعار دائن لا تعديل ولا حذف، واعتماد
    /// ذاتي بسبب وقيد تدقيق عند غياب معتمِد آخر يتحقق منه
    /// النظام ويُرفض إن وُجد. لا دلالة مالية قائمة تتغير:
    /// فواتير الشراء وأرصدة الموردين والخزينة كما هي.
    /// </summary>
    public sealed class ContractorBoqService
    {
        private readonly AppDbContext _context;

        public ContractorBoqService(AppDbContext context) =>
            _context = context;

        // ---------- الاتفاق وجدول الكميات ----------

        public async Task<ContractorAgreement> CreateAgreementAsync(
            ContractorAgreementInput input, BoqActor actor)
        {
            Require(actor, AppPermission.Create);
            ValidateAgreementInput(input);
            await ValidateAgreementReferencesAsync(input);

            var agreement = new ContractorAgreement
            {
                ProjectId = input.ProjectId,
                StageId = input.StageId,
                SupplierOrContractorId = input.SupplierOrContractorId,
                Title = input.Title.Trim(),
                PaidBy = input.PaidBy,
                RetentionPercentage = input.RetentionPercentage,
                RetentionCapAmount = input.RetentionCapAmount,
                AdvanceAmount = input.AdvanceAmount,
                AdvanceRecoveryPercentage =
                    input.AdvanceRecoveryPercentage,
                TermsText = TrimOrNull(input.TermsText),
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username
            };
            int sort = 0;
            foreach (var line in input.Lines)
                agreement.Lines.Add(ToBoqLine(line, ++sort));
            _context.ContractorAgreements.Add(agreement);
            await _context.SaveChangesAsync();
            return agreement;
        }

        public async Task<BoqLine> AddBoqLineAsync(
            int agreementId, BoqLineInput input, BoqActor actor)
        {
            Require(actor, AppPermission.Edit);
            ValidateBoqLineInput(input);
            var agreement = await LoadAgreementAsync(agreementId);
            RequireActiveAgreement(agreement);
            await ValidateChangeOrderSourceAsync(
                agreement.ProjectId, input);
            int sort = (await _context.BoqLines
                    .Where(l => l.AgreementId == agreementId)
                    .Select(l => (int?)l.SortOrder)
                    .ToListAsync())
                .DefaultIfEmpty(0).Max()!.Value + 1;
            var line = ToBoqLine(input, sort);
            line.AgreementId = agreementId;
            _context.BoqLines.Add(line);
            await _context.SaveChangesAsync();
            return line;
        }

        /// <summary>
        /// تعديل سطر BOQ قبل أي مستخلص معتمد عليه فقط؛ بعد
        /// الاعتماد يجمّد، والزيادة بسطر جديد (أمر تغيير).
        /// مسودة قائمة تحتفظ بلقطتها كما قِيست.
        /// </summary>
        public async Task<BoqLine> UpdateBoqLineAsync(
            int boqLineId, BoqLineInput input, BoqActor actor)
        {
            Require(actor, AppPermission.Edit);
            ValidateBoqLineInput(input);
            var line = await _context.BoqLines
                .FirstOrDefaultAsync(l => l.Id == boqLineId)
                ?? throw new ContractorBoqException(
                    "سطر جدول الكميات غير موجود.");
            var agreement = await LoadAgreementAsync(line.AgreementId);
            RequireActiveAgreement(agreement);
            bool frozen = await _context.CertificateLines
                .Join(_context.ProgressCertificates,
                    cl => cl.CertificateId, c => c.Id,
                    (cl, c) => new { cl.BoqLineId, c.State })
                .AnyAsync(x => x.BoqLineId == boqLineId
                    && x.State != ProgressCertificateStates.Draft);
            if (frozen)
                throw new ContractorBoqException(
                    "سطر جدول كميات دخل مستخلصًا معتمدًا لا يُعدَّل " +
                    "بأثر رجعي؛ أضف سطرًا جديدًا بأمر تغيير معتمد.");
            await ValidateChangeOrderSourceAsync(
                agreement.ProjectId, input);
            line.Code = TrimOrNull(input.Code);
            line.Description = input.Description.Trim();
            line.Unit = TrimOrNull(input.Unit);
            line.ContractQuantity = input.ContractQuantity;
            line.UnitPrice = input.UnitPrice;
            line.SourceKind = input.SourceKind;
            line.ChangeOrderId = input.ChangeOrderId;
            line.PriceSource = TrimOrNull(input.PriceSource);
            line.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return line;
        }

        // ---------- مسودة المستخلص ----------

        public async Task<ProgressCertificate> CreateDraftAsync(
            int agreementId, ProgressCertificateInput input,
            BoqActor actor)
        {
            Require(actor, AppPermission.Create);
            var agreement = await LoadAgreementAsync(agreementId);
            RequireActiveAgreement(agreement);
            var previous = await LatestApprovedAsync(agreementId);
            var certificate = new ProgressCertificate
            {
                AgreementId = agreementId,
                Number = await NextCertificateNumberAsync(agreementId),
                PreviousCertificateId = previous?.Id,
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username
            };
            await FillDraftAsync(
                agreement, certificate, previous, input);
            _context.ProgressCertificates.Add(certificate);
            _context.CertificateEvents.Add(NewEvent(
                certificate, actor, CertificateEventTypes.Created,
                null, false));
            await _context.SaveChangesAsync();
            return certificate;
        }

        public async Task<ProgressCertificate> UpdateDraftAsync(
            int certificateId, ProgressCertificateInput input,
            BoqActor actor)
        {
            Require(actor, AppPermission.Edit);
            var certificate = await LoadCertificateAsync(certificateId);
            if (certificate.State != ProgressCertificateStates.Draft)
                throw new ContractorBoqException(
                    "المستخلص المعتمد أو المعكوس لا يُعدَّل؛ التصحيح " +
                    "بمستخلص لاحق أو عكس بإشعار دائن.");
            var agreement =
                await LoadAgreementAsync(certificate.AgreementId);
            RequireActiveAgreement(agreement);
            var previous = certificate.PreviousCertificateId.HasValue
                ? await _context.ProgressCertificates
                    .FirstOrDefaultAsync(c =>
                        c.Id == certificate.PreviousCertificateId.Value)
                : null;
            var oldLines = await _context.CertificateLines
                .Where(l => l.CertificateId == certificateId)
                .ToListAsync();
            var oldDeductions = await _context.CertificateDeductions
                .Where(d => d.CertificateId == certificateId)
                .ToListAsync();
            _context.CertificateLines.RemoveRange(oldLines);
            _context.CertificateDeductions.RemoveRange(oldDeductions);
            certificate.Lines.Clear();
            certificate.Deductions.Clear();
            await FillDraftAsync(
                agreement, certificate, previous, input);
            certificate.UpdatedAtUtc = DateTime.UtcNow;
            _context.CertificateEvents.Add(NewEvent(
                certificate, actor,
                CertificateEventTypes.DraftEdited, null, false));
            await _context.SaveChangesAsync();
            return certificate;
        }

        // ---------- الاعتماد والعكس والإفراج ----------

        /// <summary>
        /// اعتماد مستخلص: التزام واحد بفاتورة مستخلص
        /// مستقلة بقيمة الفترة الإجمالية، واحتجاز منفصل
        /// بسجل إفراج. اعتماد مكرر يُرفض ولا يضاعف.
        /// </summary>
        public async Task<ContractorCertificateInvoice> ApproveAsync(
            int certificateId, BoqActor actor,
            string? selfApprovalReason = null)
        {
            Require(actor, AppPermission.ApproveCertificates);
            var certificate = await LoadCertificateAsync(certificateId);
            if (certificate.State == ProgressCertificateStates.Approved)
                throw new ContractorBoqException(
                    "المستخلص معتمد أصلًا وفاتورته صادرة مرة واحدة؛ " +
                    "الاعتماد المكرر لا ينشئ التزامًا ثانيًا.");
            if (certificate.State != ProgressCertificateStates.Draft)
                throw new ContractorBoqException(
                    "لا يُعتمد إلا مستخلص مسودة.");
            var agreement =
                await LoadAgreementAsync(certificate.AgreementId);
            RequireActiveAgreement(agreement);

            var latest = await LatestApprovedAsync(agreement.Id);
            if (latest?.Id != certificate.PreviousCertificateId)
                throw new ContractorBoqException(
                    "تغيّر آخر مستخلص معتمد منذ إنشاء هذه المسودة " +
                    "(اعتماد متزامن على جهاز آخر على الأرجح)؛ " +
                    "راجع السابق وأعد القياس على آخر معتمد.");

            var lines = await _context.CertificateLines
                .Where(l => l.CertificateId == certificateId)
                .ToListAsync();
            var over = lines.FirstOrDefault(
                l => l.CumulativeQuantity > l.ContractQuantity);
            if (over != null)
                throw new ContractorBoqException(
                    $"الكمية التراكمية لبند «{over.Description}» " +
                    "تتجاوز كمية العقد؛ الاعتماد موقوف حتى يُربط " +
                    "التجاوز بأمر تغيير معتمد بسطر جديد.");
            if (certificate.GrossPeriodAmount >= 0m
                && certificate.NetPayableAmount < 0m)
                throw new ContractorBoqException(
                    "الاحتجاز واسترداد الدفعة والخصومات تتجاوز قيمة " +
                    "الفترة فيصير صافي المستحق سالبًا؛ راجع الخصومات " +
                    "قبل الاعتماد.");

            bool isSelf = actor.UserKey.HasValue
                && certificate.CreatedByUserKey.HasValue
                && actor.UserKey.Value
                    == certificate.CreatedByUserKey.Value;
            bool anotherApprover = isSelf
                && await AnotherApproverExistsAsync(
                    certificate.CreatedByUserKey!.Value);
            string? rejection = BoqCertificateLogic
                .SelfApprovalRejection(
                    isSelf, anotherApprover, selfApprovalReason);
            if (rejection != null)
                throw new ContractorBoqException(rejection);

            bool invoiceExists = await _context
                .ContractorCertificateInvoices
                .AnyAsync(i => i.CertificateId == certificateId
                    && i.Kind
                        == CertificateInvoiceKinds.CertificateInvoice);
            if (invoiceExists)
                throw new ContractorBoqException(
                    "لهذا المستخلص فاتورة مستخلص صادرة أصلًا؛ " +
                    "لا التزام ثانيًا لنفس الأعمال والفترة.");

            var invoice = new ContractorCertificateInvoice
            {
                CertificateId = certificate.Id,
                AgreementId = agreement.Id,
                ProjectId = agreement.ProjectId,
                SupplierOrContractorId =
                    agreement.SupplierOrContractorId,
                Kind = CertificateInvoiceKinds.CertificateInvoice,
                DocumentNumber =
                    $"CERT-{agreement.Id}-{certificate.Number:000}",
                IssueDate = certificate.MeasurementDate,
                GrossAmount = certificate.GrossPeriodAmount,
                PaidBy = agreement.PaidBy,
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username
            };
            _context.ContractorCertificateInvoices.Add(invoice);

            if (certificate.RetentionAmount > 0m)
                _context.RetentionEvents.Add(new RetentionEvent
                {
                    AgreementId = agreement.Id,
                    CertificateId = certificate.Id,
                    Kind = RetentionEventKinds.Withheld,
                    Amount = certificate.RetentionAmount,
                    ActorUserKey = actor.UserKey,
                    ActorUsername = actor.Username,
                    ActorRole = actor.Role?.ToString()
                });

            certificate.State = ProgressCertificateStates.Approved;
            certificate.ApprovedAtUtc = DateTime.UtcNow;
            certificate.ApprovedByUserKey = actor.UserKey;
            certificate.ApprovedByUsername = actor.Username;
            certificate.IsSelfApproval = isSelf;
            certificate.SelfApprovalReason = isSelf
                ? selfApprovalReason!.Trim() : null;
            certificate.UpdatedAtUtc = DateTime.UtcNow;
            if (certificate.IsFinal)
            {
                agreement.State =
                    ContractorAgreementStates.ClosedFinal;
                agreement.UpdatedAtUtc = DateTime.UtcNow;
            }
            _context.CertificateEvents.Add(NewEvent(
                certificate, actor,
                isSelf
                    ? CertificateEventTypes.SelfApproved
                    : CertificateEventTypes.Approved,
                isSelf ? selfApprovalReason!.Trim() : null,
                isSelf));
            await _context.SaveChangesAsync();
            return invoice;
        }

        /// <summary>
        /// عكس مستخلص معتمد بإشعار دائن كامل القيمة
        /// الإجمالية وعكس احتجازه بسقف المحتجَز الباقي — لا
        /// تعديل ولا حذف للأصل. يُعكس الأحدث أولًا حتى لا
        /// تنكسر سلسلة السابق التراكمية، ويُمنع إن بقي سداد
        /// مربوط به أو فوق المستحق الآن بعده.
        /// </summary>
        public async Task<ContractorCertificateInvoice> ReverseAsync(
            int certificateId, BoqActor actor, string reason)
        {
            Require(actor, AppPermission.ApproveCertificates);
            if (string.IsNullOrWhiteSpace(reason))
                throw new ContractorBoqException(
                    "عكس المستخلص بإشعار دائن يتطلب سببًا مكتوبًا.");
            var certificate = await LoadCertificateAsync(certificateId);
            if (certificate.State != ProgressCertificateStates.Approved)
                throw new ContractorBoqException(
                    "لا يُعكس إلا مستخلص معتمد؛ المعكوس لا يُعكس ثانية.");
            bool laterApproved = await _context.ProgressCertificates
                .AnyAsync(c => c.AgreementId == certificate.AgreementId
                    && c.Number > certificate.Number
                    && c.State == ProgressCertificateStates.Approved);
            if (laterApproved)
                throw new ContractorBoqException(
                    "يوجد مستخلص معتمد أحدث بُني على هذا المستخلص؛ " +
                    "اعكس الأحدث أولًا حتى تبقى سلسلة السابق سليمة.");
            var agreement =
                await LoadAgreementAsync(certificate.AgreementId);
            var original = await _context
                .ContractorCertificateInvoices
                .FirstOrDefaultAsync(i =>
                    i.CertificateId == certificateId
                    && i.Kind
                        == CertificateInvoiceKinds.CertificateInvoice)
                ?? throw new ContractorBoqException(
                    "فاتورة المستخلص الأصلية غير موجودة؛ لا عكس " +
                    "بلا أصل موثق.");
            bool creditExists = await _context
                .ContractorCertificateInvoices
                .AnyAsync(i => i.CertificateId == certificateId
                    && i.Kind == CertificateInvoiceKinds.CreditNote);
            if (creditExists)
                throw new ContractorBoqException(
                    "لهذا المستخلص إشعار دائن صادر أصلًا؛ " +
                    "لا عكس مكررًا.");

            // حارس العكس بعد سداد/إفراج (موجة مقارنة
            // 2026-12-26 §10): سداد مربوط بهذا المستخلص
            // بعينه يمنع العكس حتى يُعكس الربط أولًا بسبب
            // مكتوب، وسداد على مستوى الاتفاق يمنعه إن صار
            // المربوط فوق المستحق الآن بعد العكس — وإلا صار
            // «المتبقي الآن» سالبًا بلا قرار موثق. الدفعة
            // المقدمة لا تمنع: استردادها ينعكس مع المستخلص
            // ويعود متبقيها كما كان.
            var allocations = await _context
                .CertificatePaymentAllocations
                .Where(a => a.AgreementId == agreement.Id)
                .ToListAsync();
            decimal allocatedToCertificate = allocations
                .Where(a => a.CertificateId == certificate.Id
                    && BucketKind(a)
                        == CertificatePaymentAllocationKinds
                            .CertificatePayment)
                .Sum(a => a.Amount);
            if (allocatedToCertificate > 0m)
                throw new ContractorBoqException(
                    $"على هذا المستخلص سداد مربوط " +
                    $"({allocatedToCertificate:N2} ج.م)؛ اعكس ربط " +
                    "الدفعة أولًا بسبب مكتوب ثم اعكس المستخلص، " +
                    "حتى لا يبقى سداد معلّق على مستحق ملغي.");
            var summaryBefore =
                await GetAgreementSummaryAsync(agreement.Id);
            decimal allocatedTotal = allocations
                .Where(a => BucketKind(a)
                    == CertificatePaymentAllocationKinds
                        .CertificatePayment)
                .Sum(a => a.Amount);
            // المستحق الآن بعد العكس: ينقص بصافي المستخلص،
            // وبما أُفرج من احتجازه فوق المحتجَز الباقي إن وجد
            decimal releasedExcess = Math.Max(0m,
                certificate.RetentionAmount
                - Math.Max(0m, summaryBefore.RetentionHeldAmount));
            decimal payableAfterReversal =
                summaryBefore.PayableNowBeforePayments
                - certificate.NetPayableAmount - releasedExcess;
            if (allocatedTotal > payableAfterReversal)
                throw new ContractorBoqException(
                    $"السداد المربوط بالاتفاق ({allocatedTotal:N2} ج.م) " +
                    $"يتجاوز المستحق الآن بعد عكس هذا المستخلص " +
                    $"({payableAfterReversal:N2} ج.م)؛ اعكس ربط " +
                    "الدفعة الزائدة أولًا بسبب مكتوب ثم اعكس " +
                    "المستخلص.");

            var creditNote = new ContractorCertificateInvoice
            {
                CertificateId = certificate.Id,
                AgreementId = agreement.Id,
                ProjectId = agreement.ProjectId,
                SupplierOrContractorId =
                    agreement.SupplierOrContractorId,
                Kind = CertificateInvoiceKinds.CreditNote,
                DocumentNumber =
                    $"CN-{agreement.Id}-{certificate.Number:000}",
                IssueDate = DateTime.Today,
                GrossAmount = -original.GrossAmount,
                PaidBy = original.PaidBy,
                OriginalInvoiceId = original.Id,
                Reason = reason.Trim(),
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username
            };
            _context.ContractorCertificateInvoices.Add(creditNote);

            // عكس الاحتجاز بسقف المحتجَز الباقي فعلًا: ما
            // أُفرج عنه قبل العكس لا يُعكس ثانية فيصير
            // المحتجَز سالبًا ويتضخم «المستحق الآن»؛ الفائض
            // المفرج مبلغ مسترد من المقاول يظهر في نقص
            // المستحق الآن (أعلاه) وفي متبقيه بعد السداد.
            decimal retentionReversal = Math.Min(
                certificate.RetentionAmount,
                Math.Max(0m, summaryBefore.RetentionHeldAmount));
            if (retentionReversal > 0m)
                _context.RetentionEvents.Add(new RetentionEvent
                {
                    AgreementId = agreement.Id,
                    CertificateId = certificate.Id,
                    Kind = RetentionEventKinds.WithholdingReversed,
                    Amount = -retentionReversal,
                    Reason = releasedExcess > 0m
                        ? reason.Trim() +
                          $" (عكس احتجاز بسقف الباقي؛ " +
                          $"{releasedExcess:N2} ج.م كانت مفرجة " +
                          "قبل العكس وتُسترد من المقاول)"
                        : reason.Trim(),
                    ActorUserKey = actor.UserKey,
                    ActorUsername = actor.Username,
                    ActorRole = actor.Role?.ToString()
                });

            certificate.State = ProgressCertificateStates.Reversed;
            certificate.ReversedAtUtc = DateTime.UtcNow;
            certificate.ReversedByUserKey = actor.UserKey;
            certificate.ReversedByUsername = actor.Username;
            certificate.ReversalReason = reason.Trim();
            certificate.UpdatedAtUtc = DateTime.UtcNow;
            if (certificate.IsFinal
                && agreement.State
                    == ContractorAgreementStates.ClosedFinal)
            {
                agreement.State = ContractorAgreementStates.Active;
                agreement.UpdatedAtUtc = DateTime.UtcNow;
            }
            _context.CertificateEvents.Add(NewEvent(
                certificate, actor,
                CertificateEventTypes.ReversedByCreditNote,
                reason.Trim(), false));
            await _context.SaveChangesAsync();
            return creditNote;
        }

        /// <summary>إفراج موثق عن احتجاز محتجَز — بسقف الباقي المحتجَز.</summary>
        public async Task<RetentionEvent> ReleaseRetentionAsync(
            int agreementId, decimal amount, BoqActor actor,
            string reason)
        {
            Require(actor, AppPermission.ApproveCertificates);
            if (amount <= 0m)
                throw new ContractorBoqException(
                    "مبلغ الإفراج عن الاحتجاز يجب أن يكون موجبًا.");
            if (string.IsNullOrWhiteSpace(reason))
                throw new ContractorBoqException(
                    "الإفراج عن الاحتجاز يتطلب سببًا مكتوبًا " +
                    "(استلام ابتدائي/نهائي أو انتهاء صيانة).");
            await LoadAgreementAsync(agreementId);
            decimal held = await RetentionHeldAsync(agreementId);
            if (amount > held)
                throw new ContractorBoqException(
                    $"مبلغ الإفراج يتجاوز الاحتجاز الباقي ({held:N2})؛ " +
                    "لا يُفرج عن مبلغ غير محتجَز.");
            var ev = new RetentionEvent
            {
                AgreementId = agreementId,
                Kind = RetentionEventKinds.Released,
                Amount = -BoqCertificateLogic.RoundMoney(amount),
                Reason = reason.Trim(),
                ActorUserKey = actor.UserKey,
                ActorUsername = actor.Username,
                ActorRole = actor.Role?.ToString()
            };
            _context.RetentionEvents.Add(ev);
            var latest = await LatestApprovedAsync(agreementId);
            if (latest != null)
                _context.CertificateEvents.Add(NewEvent(
                    latest, actor,
                    CertificateEventTypes.RetentionReleased,
                    reason.Trim(), false));
            await _context.SaveChangesAsync();
            return ev;
        }

        // ---------- الملخصات ----------

        public async Task<ContractorAgreementSummary>
            GetAgreementSummaryAsync(int agreementId)
        {
            var agreement = await LoadAgreementAsync(agreementId);
            var boqLines = await _context.BoqLines
                .Where(l => l.AgreementId == agreementId && l.IsActive)
                .ToListAsync();
            var certificates = await _context.ProgressCertificates
                .Where(c => c.AgreementId == agreementId)
                .ToListAsync();
            var approved = certificates
                .Where(c => c.State
                    == ProgressCertificateStates.Approved)
                .ToList();
            var invoices = await _context
                .ContractorCertificateInvoices
                .Where(i => i.AgreementId == agreementId)
                .ToListAsync();
            var retentionEvents = await _context.RetentionEvents
                .Where(e => e.AgreementId == agreementId)
                .ToListAsync();
            var allocations = await _context
                .CertificatePaymentAllocations
                .Where(a => a.AgreementId == agreementId)
                .ToListAsync();
            decimal certificateAllocated = allocations
                .Where(a => BucketKind(a)
                    == CertificatePaymentAllocationKinds
                        .CertificatePayment)
                .Sum(a => a.Amount);
            decimal advancePaid = allocations
                .Where(a => BucketKind(a)
                    == CertificatePaymentAllocationKinds
                        .AdvancePayment)
                .Sum(a => a.Amount);

            decimal invoicedGross = invoices.Sum(i => i.GrossAmount);
            decimal retentionHeld = retentionEvents.Sum(e => e.Amount);
            decimal released = -retentionEvents
                .Where(e => e.Kind == RetentionEventKinds.Released)
                .Sum(e => e.Amount);
            decimal advanceRecovered =
                approved.Sum(c => c.AdvanceRecoveryAmount);
            decimal deductions =
                approved.Sum(c => c.DeductionsAmount);
            decimal totalOwed =
                invoicedGross - advanceRecovered - deductions;
            var latest = approved
                .OrderByDescending(c => c.Number)
                .FirstOrDefault();
            // محتجَز سالب (بيانات قبل حارس العكس بعد الإفراج)
            // مبلغ مسترد لا مستحق إضافي: لا يضخّم المستحق الآن
            decimal payableNow = totalOwed
                - Math.Max(0m, retentionHeld);
            return new ContractorAgreementSummary(
                agreementId,
                boqLines.Sum(l => BoqCertificateLogic.RoundMoney(
                    l.ContractQuantity * l.UnitPrice)),
                latest?.CumulativeGrossAmount ?? 0m,
                invoicedGross,
                retentionHeld,
                released,
                agreement.AdvanceAmount,
                advanceRecovered,
                Math.Max(0m,
                    agreement.AdvanceAmount - advanceRecovered),
                deductions,
                approved.Sum(c => c.NetPayableAmount),
                totalOwed,
                payableNow,
                approved.Count,
                certificateAllocated,
                payableNow - certificateAllocated,
                advancePaid,
                agreement.AdvanceAmount - advancePaid);
        }

        /// <summary>ملخصات كل اتفاقات مقاول عبر المشاريع.</summary>
         // ---------- القوائم والتفاصيل وربط الدفعات ----------

        /// <summary>اتفاقات مشروع بملخصاتها لتبويب المستخلصات.</summary>
        public async Task<IReadOnlyList<BoqAgreementListItem>>
            ListAgreementsAsync(int projectId)
        {
            var agreements = await _context.ContractorAgreements
                .Where(a => a.ProjectId == projectId)
                .OrderBy(a => a.Id).ToListAsync();
            var items = new List<BoqAgreementListItem>();
            foreach (var agreement in agreements)
            {
                string? stage = agreement.StageId.HasValue
                    ? await _context.SiteProjectStages
                        .Where(s => s.Id == agreement.StageId.Value)
                        .Select(s => s.StageName)
                        .FirstOrDefaultAsync() : null;
                int certificates = await _context.ProgressCertificates
                    .CountAsync(c => c.AgreementId == agreement.Id);
                items.Add(new BoqAgreementListItem(
                    agreement,
                    await ContractorNameAsync(
                        agreement.SupplierOrContractorId),
                    stage,
                    await GetAgreementSummaryAsync(agreement.Id),
                    certificates));
            }
            return items;
        }

        /// <summary>تفاصيل اتفاق: بنود ومستخلصات وفواتير واحتجاز ودفعات مربوطة وسجل.</summary>
        public async Task<BoqAgreementDetail> GetDetailAsync(
            int agreementId)
        {
            var agreement = await LoadAgreementAsync(agreementId);
            var project = await _context.SiteProjects
                .FirstOrDefaultAsync(p => p.Id == agreement.ProjectId);
            string? stage = agreement.StageId.HasValue
                ? await _context.SiteProjectStages
                    .Where(s => s.Id == agreement.StageId.Value)
                    .Select(s => s.StageName)
                    .FirstOrDefaultAsync() : null;
            return new BoqAgreementDetail(
                agreement,
                project?.ProjectName ?? "مشروع غير موجود",
                project?.ProjectCode,
                await ContractorNameAsync(
                    agreement.SupplierOrContractorId),
                stage,
                await _context.BoqLines
                    .Where(l => l.AgreementId == agreementId && l.IsActive)
                    .OrderBy(l => l.SortOrder).ThenBy(l => l.Id)
                    .ToListAsync(),
                await _context.ProgressCertificates
                    .Where(c => c.AgreementId == agreementId)
                    .OrderBy(c => c.Number).ThenBy(c => c.Id)
                    .ToListAsync(),
                await _context.ContractorCertificateInvoices
                    .Where(i => i.AgreementId == agreementId)
                    .OrderBy(i => i.Id).ToListAsync(),
                await _context.RetentionEvents
                    .Where(e => e.AgreementId == agreementId)
                    .OrderBy(e => e.OccurredAtUtc).ToListAsync(),
                await _context.CertificatePaymentAllocations
                    .Where(a => a.AgreementId == agreementId)
                    .OrderBy(a => a.OccurredAtUtc).ToListAsync(),
                await _context.CertificateEvents
                    .Where(e => e.AgreementId == agreementId)
                    .OrderBy(e => e.OccurredAtUtc).ToListAsync(),
                await GetAgreementSummaryAsync(agreementId));
        }

        /// <summary>
        /// دفعات مقاول قائمة على الحساب (بلا فاتورة شراء
        /// مرتبطة) وباقي كل منها غير المخصص — مصدر الربط
        /// الوحيد، فلا نقدية تُصنَّف مرتين.
        /// </summary>
        public async Task<IReadOnlyList<BoqAllocatablePayment>>
            GetAllocatablePaymentsAsync(int supplierOrContractorId)
        {
            var payments = await _context.SupplierPayments
                .Where(p => p.SupplierOrContractorId
                        == supplierOrContractorId
                    && p.PurchaseInvoiceId == null && p.Amount > 0m)
                .OrderByDescending(p => p.PaymentDate)
                .ThenByDescending(p => p.ID).ToListAsync();
            var ids = payments.Select(p => p.ID).ToList();
            var allocations = await _context
                .CertificatePaymentAllocations
                .Where(a => ids.Contains(a.SupplierPaymentId))
                .ToListAsync();
            return payments.Select(p =>
            {
                decimal allocated = allocations
                    .Where(a => a.SupplierPaymentId == p.ID)
                    .Sum(a => a.Amount);
                return new BoqAllocatablePayment(
                    p, allocated, p.Amount - allocated);
            }).Where(x => x.RemainingAmount > 0m).ToList();
        }

        /// <summary>
        /// ربط جزء من دفعة مورد قائمة باتفاق/مستخلص معتمد:
        /// تصنيف فقط بسقوف صريحة — باقي الدفعة غير المخصص،
        /// ومتبقي المستحق الآن (أو صافي المستخلص المحدد)،
        /// أو متبقي الدفعة المقدمة المتفق عليها لنوعها.
        /// لا حركة خزينة ولا رصيد مورد يتغير هنا.
        /// </summary>
        public async Task<CertificatePaymentAllocation>
            AllocatePaymentAsync(
                int agreementId, int? certificateId,
                int supplierPaymentId, decimal amount, string kind,
                BoqActor actor, string? reason = null)
        {
            Require(actor, AppPermission.Edit);
            amount = BoqCertificateLogic.RoundMoney(amount);
            if (amount <= 0m)
                throw new ContractorBoqException(
                    "مبلغ ربط الدفعة يجب أن يكون موجبًا.");
            if (kind != CertificatePaymentAllocationKinds
                    .CertificatePayment
                && kind != CertificatePaymentAllocationKinds
                    .AdvancePayment)
                throw new ContractorBoqException(
                    "نوع ربط الدفعة: دفعة مستخلص أو دفعة مقدمة فقط؛ " +
                    "العكس بإجراء عكس الربط بسبب مكتوب.");
            var agreement = await LoadAgreementAsync(agreementId);
            var payment = await _context.SupplierPayments
                .FirstOrDefaultAsync(p => p.ID == supplierPaymentId)
                ?? throw new ContractorBoqException(
                    "الدفعة المختارة غير موجودة في مدفوعات الموردين.");
            if (payment.SupplierOrContractorId
                != agreement.SupplierOrContractorId)
                throw new ContractorBoqException(
                    "الدفعة لمقاول آخر غير مقاول هذا الاتفاق؛ " +
                    "لا تُربط نقدية مقاول بمستحق مقاول غيره.");
            if (payment.PurchaseInvoiceId.HasValue)
                throw new ContractorBoqException(
                    "الدفعة مرتبطة بفاتورة شراء أصلًا؛ ربطها بمستخلص " +
                    "يصنّف النقدية نفسها مرتين. اختر دفعة على الحساب " +
                    "أو سجّل دفعة جديدة من مدفوعات الموردين أولًا.");

            ProgressCertificate? certificate = null;
            if (certificateId.HasValue)
            {
                if (kind == CertificatePaymentAllocationKinds
                        .AdvancePayment)
                    throw new ContractorBoqException(
                        "الدفعة المقدمة تُربط بالاتفاق لا بمستخلص بعينه؛ " +
                        "استردادها يظهر في صافي المستخلصات.");
                certificate = await LoadCertificateAsync(
                    certificateId.Value);
                if (certificate.AgreementId != agreementId)
                    throw new ContractorBoqException(
                        "المستخلص المختار لا ينتمي لهذا الاتفاق.");
                if (certificate.State
                    != ProgressCertificateStates.Approved)
                    throw new ContractorBoqException(
                        "لا تُربط دفعة إلا بمستخلص معتمد؛ المسودة " +
                        "والمعكوس بإشعار دائن لا مستحق لهما الآن.");
            }

            var paymentAllocations = await _context
                .CertificatePaymentAllocations
                .Where(a => a.SupplierPaymentId == supplierPaymentId)
                .ToListAsync();
            decimal paymentRemaining = payment.Amount
                - paymentAllocations.Sum(a => a.Amount);
            if (amount > paymentRemaining)
                throw new ContractorBoqException(
                    $"مبلغ الربط يتجاوز باقي الدفعة غير المربوط " +
                    $"({paymentRemaining:N2} ج.م من {payment.Amount:N2})؛ " +
                    "لا تُربط النقدية نفسها مرتين.");

            var summary = await GetAgreementSummaryAsync(agreementId);
            if (kind == CertificatePaymentAllocationKinds
                    .AdvancePayment)
            {
                if (amount > summary.AdvanceRemainingToPayAmount)
                    throw new ContractorBoqException(
                        "مبلغ الربط يتجاوز متبقي الدفعة المقدمة " +
                        $"المتفق عليها ({summary.AdvanceRemainingToPayAmount:N2} ج.م)؛ " +
                        "الزائد دفعة مستخلص إن وُجد مستحق معتمد.");
            }
            else if (certificate != null)
            {
                var certAllocations = await _context
                    .CertificatePaymentAllocations
                    .Where(a => a.CertificateId == certificate.Id)
                    .ToListAsync();
                decimal certRemaining = certificate.NetPayableAmount
                    - certAllocations
                        .Where(a => BucketKind(a)
                            == CertificatePaymentAllocationKinds
                                .CertificatePayment)
                        .Sum(a => a.Amount);
                if (amount > certRemaining)
                    throw new ContractorBoqException(
                        $"مبلغ الربط يتجاوز متبقي صافي المستخلص " +
                        $"{certificate.Number} ({certRemaining:N2} ج.م)؛ " +
                        "اربط الباقي بالاتفاق إن كان احتجازًا مفرجًا.");
            }
            else if (amount > summary.RemainingPayableNowAmount)
            {
                throw new ContractorBoqException(
                    "مبلغ الربط يتجاوز متبقي المستحق الآن على الاتفاق " +
                    $"({summary.RemainingPayableNowAmount:N2} ج.م: صافي معتمد " +
                    "واحتجاز مفرج ناقص المربوط)؛ لا سداد فوق المستحق.");
            }

            var allocation = new CertificatePaymentAllocation
            {
                AgreementId = agreementId,
                CertificateId = certificateId,
                SupplierPaymentId = supplierPaymentId,
                Kind = kind,
                Amount = amount,
                Reason = TrimOrNull(reason),
                ActorUserKey = actor.UserKey,
                ActorUsername = actor.Username,
                ActorRole = actor.Role?.ToString()
            };
            _context.CertificatePaymentAllocations.Add(allocation);
            if (certificate != null)
                _context.CertificateEvents.Add(NewEvent(
                    certificate, actor,
                    CertificateEventTypes.PaymentAllocated,
                    $"{kind} {amount:N2} ج.م من دفعة " +
                    payment.TransactionNumber, false));
            await _context.SaveChangesAsync();
            return allocation;
        }

        /// <summary>
        /// عكس ربط دفعة بتخصيص سالب بسبب مكتوب وبصلاحية
        /// اعتماد المستخلصات — الأصل باقٍ لا يُعدَّل ولا يُحذف.
        /// </summary>
        public async Task<CertificatePaymentAllocation>
            ReversePaymentAllocationAsync(
                string allocationId, decimal amount,
                BoqActor actor, string reason)
        {
            Require(actor, AppPermission.ApproveCertificates);
            if (string.IsNullOrWhiteSpace(reason))
                throw new ContractorBoqException(
                    "عكس ربط دفعة يتطلب سببًا مكتوبًا.");
            amount = BoqCertificateLogic.RoundMoney(amount);
            if (amount <= 0m)
                throw new ContractorBoqException(
                    "مبلغ عكس الربط يجب أن يكون موجبًا.");
            var original = await _context
                .CertificatePaymentAllocations
                .FirstOrDefaultAsync(a => a.Id == allocationId)
                ?? throw new ContractorBoqException(
                    "ربط الدفعة الأصلي غير موجود.");
            if (original.Kind
                == CertificatePaymentAllocationKinds.Reversal)
                throw new ContractorBoqException(
                    "صف عكس الربط لا يُعكس؛ اعكس الربط الأصلي إن لزم.");
            var reversals = await _context
                .CertificatePaymentAllocations
                .Where(a => a.ReversesAllocationId == allocationId)
                .ToListAsync();
            decimal reversible = original.Amount
                + reversals.Sum(a => a.Amount);
            if (amount > reversible)
                throw new ContractorBoqException(
                    $"مبلغ العكس يتجاوز باقي الربط القابل للعكس " +
                    $"({reversible:N2} ج.م).");
            var reversal = new CertificatePaymentAllocation
            {
                AgreementId = original.AgreementId,
                CertificateId = original.CertificateId,
                SupplierPaymentId = original.SupplierPaymentId,
                Kind = CertificatePaymentAllocationKinds.Reversal,
                ReversedKind = original.Kind,
                ReversesAllocationId = original.Id,
                Amount = -amount,
                Reason = reason.Trim(),
                ActorUserKey = actor.UserKey,
                ActorUsername = actor.Username,
                ActorRole = actor.Role?.ToString()
            };
            _context.CertificatePaymentAllocations.Add(reversal);
            if (original.CertificateId.HasValue)
            {
                var certificate = await _context.ProgressCertificates
                    .FirstOrDefaultAsync(
                        c => c.Id == original.CertificateId.Value);
                if (certificate != null)
                    _context.CertificateEvents.Add(NewEvent(
                        certificate, actor,
                        CertificateEventTypes.PaymentAllocationReversed,
                        reason.Trim(), false));
            }
            await _context.SaveChangesAsync();
            return reversal;
        }

        /// <summary>نوع التخصيص في الملخص: العكس يتبع نوع أصله.</summary>
        private static string BucketKind(
            CertificatePaymentAllocation allocation) =>
            allocation.Kind
                == CertificatePaymentAllocationKinds.Reversal
                ? allocation.ReversedKind ?? string.Empty
                : allocation.Kind;

        private async Task<string> ContractorNameAsync(int supplierId) =>
            await _context.SuppliersOrContractors
                .Where(s => s.ID == supplierId)
                .Select(s => s.Name)
                .FirstOrDefaultAsync() ?? "مقاول غير موجود";

        // ---------- داخلي ----------

        private async Task FillDraftAsync(
            ContractorAgreement agreement,
            ProgressCertificate certificate,
            ProgressCertificate? previous,
            ProgressCertificateInput input)
        {
            ValidateCertificateInput(input);
            var boqLines = await _context.BoqLines
                .Where(l => l.AgreementId == agreement.Id && l.IsActive)
                .OrderBy(l => l.SortOrder)
                .ToListAsync();
            if (boqLines.Count == 0)
                throw new ContractorBoqException(
                    "لا مستخلص على اتفاق بلا بنود جدول كميات.");
            var knownIds = boqLines.Select(l => l.Id).ToHashSet();
            foreach (int id in input.CumulativeQuantities.Keys)
                if (!knownIds.Contains(id))
                    throw new ContractorBoqException(
                        "كمية مقاسة لسطر لا ينتمي لجدول كميات هذا الاتفاق.");

            var previousQuantities = new Dictionary<int, decimal>();
            if (previous != null)
            {
                var previousLines = await _context.CertificateLines
                    .Where(l => l.CertificateId == previous.Id)
                    .ToListAsync();
                foreach (var pl in previousLines)
                    previousQuantities[pl.BoqLineId] =
                        pl.CumulativeQuantity;
            }

            var measureLines = boqLines.Select(l =>
            {
                decimal prev = previousQuantities.TryGetValue(
                    l.Id, out var p) ? p : 0m;
                decimal cumulative =
                    input.CumulativeQuantities.TryGetValue(
                        l.Id, out var q) ? q : prev;
                if (cumulative < 0m)
                    throw new ContractorBoqException(
                        $"الكمية التراكمية لبند «{l.Description}» " +
                        "لا تكون سالبة؛ التصحيح بكمية أقل من السابق " +
                        "لا تحت الصفر.");
                return new BoqMeasureLine(
                    l.Id, l.ContractQuantity, l.UnitPrice,
                    prev, cumulative);
            }).ToList();

            decimal alreadyWithheld = await RetentionWithheldGrossAsync(
                agreement.Id);
            decimal advanceRecovered =
                await AdvanceRecoveredAsync(agreement.Id);
            var calculation = BoqCertificateLogic.Calculate(
                measureLines,
                agreement.RetentionPercentage,
                agreement.RetentionCapAmount,
                alreadyWithheld,
                agreement.AdvanceAmount,
                agreement.AdvanceRecoveryPercentage,
                advanceRecovered,
                input.Deductions.Select(d => d.Amount).ToList());

            certificate.MeasurementDate = input.MeasurementDate;
            certificate.PeriodFrom = input.PeriodFrom;
            certificate.PeriodTo = input.PeriodTo;
            certificate.IsFinal = input.IsFinal;
            certificate.Notes = TrimOrNull(input.Notes);
            certificate.GrossPeriodAmount =
                calculation.GrossPeriodAmount;
            certificate.CumulativeGrossAmount =
                calculation.CumulativeGrossAmount;
            certificate.RetentionAmount = calculation.RetentionAmount;
            certificate.AdvanceRecoveryAmount =
                calculation.AdvanceRecoveryAmount;
            certificate.DeductionsAmount =
                calculation.DeductionsAmount;
            certificate.NetPayableAmount =
                calculation.NetPayableAmount;

            var byLineId = calculation.Lines.ToDictionary(
                l => l.BoqLineId);
            int sort = 0;
            foreach (var boqLine in boqLines)
            {
                var measure = measureLines.First(
                    m => m.BoqLineId == boqLine.Id);
                var calc = byLineId[boqLine.Id];
                certificate.Lines.Add(new CertificateLine
                {
                    BoqLineId = boqLine.Id,
                    SortOrder = ++sort,
                    Code = boqLine.Code,
                    Description = boqLine.Description,
                    Unit = boqLine.Unit,
                    ContractQuantity = boqLine.ContractQuantity,
                    UnitPrice = boqLine.UnitPrice,
                    PreviousQuantity = measure.PreviousQuantity,
                    CumulativeQuantity = measure.CumulativeQuantity,
                    PeriodQuantity = calc.PeriodQuantity,
                    PreviousAmount = calc.PreviousAmount,
                    CumulativeAmount = calc.CumulativeAmount,
                    PeriodAmount = calc.PeriodAmount
                });
            }
            foreach (var deduction in input.Deductions)
                certificate.Deductions.Add(new CertificateDeduction
                {
                    Description = deduction.Description.Trim(),
                    Amount = BoqCertificateLogic.RoundMoney(
                        deduction.Amount),
                    DocumentReference =
                        TrimOrNull(deduction.DocumentReference)
                });
        }

        private async Task<ProgressCertificate?> LatestApprovedAsync(
            int agreementId)
        {
            var approved = await _context.ProgressCertificates
                .Where(c => c.AgreementId == agreementId
                    && c.State == ProgressCertificateStates.Approved)
                .ToListAsync();
            return approved.OrderByDescending(c => c.Number)
                .FirstOrDefault();
        }

        private async Task<int> NextCertificateNumberAsync(
            int agreementId)
        {
            var numbers = await _context.ProgressCertificates
                .Where(c => c.AgreementId == agreementId)
                .Select(c => (int?)c.Number)
                .ToListAsync();
            int floor =
                numbers.DefaultIfEmpty(0).Max()!.Value + 1;
            return checked((int)
                await NumberSequenceAllocator.ReserveAsync(
                    _context, 0,
                    $"legacy:progress-certificate:agreement:{agreementId}",
                    0, floor));
        }

        private async Task<decimal> RetentionHeldAsync(int agreementId)
        {
            var events = await _context.RetentionEvents
                .Where(e => e.AgreementId == agreementId)
                .ToListAsync();
            return events.Sum(e => e.Amount);
        }

        /// <summary>
        /// ما احتُجز تراكميًا لسقف الاحتجاز: احتجازات
        /// مطروحًا منها عكسها بالإشعارات الدائنة، والإفراج
        /// لا يعيد فتح السقف.
        /// </summary>
        private async Task<decimal> RetentionWithheldGrossAsync(
            int agreementId)
        {
            var events = await _context.RetentionEvents
                .Where(e => e.AgreementId == agreementId
                    && e.Kind != RetentionEventKinds.Released)
                .ToListAsync();
            return events.Sum(e => e.Amount);
        }

        private async Task<decimal> AdvanceRecoveredAsync(
            int agreementId)
        {
            var approved = await _context.ProgressCertificates
                .Where(c => c.AgreementId == agreementId
                    && c.State == ProgressCertificateStates.Approved)
                .ToListAsync();
            return approved.Sum(c => c.AdvanceRecoveryAmount);
        }

        /// <summary>
        /// فحص النظام لغياب معتمِد آخر: حساب نشط آخر بدور
        /// مسؤول/مدير (صلاحية اعتماد المستخلصات) غير منشئ
        /// المستخلص. وجوده يرفض الاعتماد الذاتي.
        /// </summary>
        private async Task<bool> AnotherApproverExistsAsync(
            int creatorUserKey)
        {
            var users = await _context.Users
                .Where(u => u.IsActive && u.Id != creatorUserKey)
                .Select(u => u.Role)
                .ToListAsync();
            return users.Any(role => PermissionService.Can(
                role, AppPermission.ApproveCertificates));
        }

        private async Task<ContractorAgreement> LoadAgreementAsync(
            int agreementId) =>
            await _context.ContractorAgreements
                .FirstOrDefaultAsync(a => a.Id == agreementId)
            ?? throw new ContractorBoqException(
                "اتفاق المقاول غير موجود.");

        private async Task<ProgressCertificate> LoadCertificateAsync(
            int certificateId) =>
            await _context.ProgressCertificates
                .FirstOrDefaultAsync(c => c.Id == certificateId)
            ?? throw new ContractorBoqException(
                "المستخلص غير موجود.");

        private static void RequireActiveAgreement(
            ContractorAgreement agreement)
        {
            if (agreement.State
                == ContractorAgreementStates.ClosedFinal)
                throw new ContractorBoqException(
                    "الاتفاق مغلق بمستخلص ختامي معتمد؛ لا مستخلص " +
                    "ولا بند جديدًا بعده إلا عكس الختامي بإشعار دائن.");
        }

        private async Task ValidateAgreementReferencesAsync(
            ContractorAgreementInput input)
        {
            bool projectExists = await _context.SiteProjects
                .AnyAsync(p => p.Id == input.ProjectId);
            if (!projectExists)
                throw new ContractorBoqException(
                    "مشروع الموقع غير موجود.");
            bool supplierExists = await _context
                .SuppliersOrContractors
                .AnyAsync(s => s.ID == input.SupplierOrContractorId);
            if (!supplierExists)
                throw new ContractorBoqException(
                    "المقاول غير موجود في قائمة الموردين/المقاولين.");
            if (input.StageId.HasValue)
            {
                bool stageOk = await _context.SiteProjectStages
                    .AnyAsync(s => s.Id == input.StageId.Value
                        && s.ProjectId == input.ProjectId);
                if (!stageOk)
                    throw new ContractorBoqException(
                        "المرحلة المختارة لا تنتمي لهذا المشروع.");
            }
            foreach (var line in input.Lines)
                await ValidateChangeOrderSourceAsync(
                    input.ProjectId, line);
        }

        private async Task ValidateChangeOrderSourceAsync(
            int projectId, BoqLineInput input)
        {
            // ربط أمر التغيير لأمر التغيير وحده: بند عقد
            // أصلي أو حصر CAD يحمل ChangeOrderId تسمية
            // كاذبة تخلط مصدرين، فيُرفض ولا يُحذف صامتًا.
            if (input.SourceKind != BoqLineSources.ChangeOrder)
            {
                if (input.ChangeOrderId.HasValue)
                    throw new ContractorBoqException(
                        "ربط أمر التغيير لبند مصدره أمر تغيير "
                        + "معتمد فقط؛ بند العقد الأصلي أو حصر "
                        + "CAD لا يحمل أمر تغيير.");
                return;
            }
            if (!input.ChangeOrderId.HasValue)
                throw new ContractorBoqException(
                    "سطر مصدره أمر تغيير يتطلب ربطه بأمر التغيير المعتمد.");
            var order = await _context.ChangeOrders
                .FirstOrDefaultAsync(
                    o => o.Id == input.ChangeOrderId.Value);
            if (order == null || order.ProjectId != projectId
                || !ChangeOrderStates.CountsInAdjustedEstimate(
                    order.State))
                throw new ContractorBoqException(
                    "لا يدخل جدول الكميات إلا سطر أمر تغيير معتمد " +
                    "على نفس المشروع؛ المقترح المعلّق لا يُقاس ولا يُسعَّر.");
        }

        private static BoqLine ToBoqLine(
            BoqLineInput input, int sortOrder) => new()
            {
                SortOrder = sortOrder,
                Code = TrimOrNull(input.Code),
                Description = input.Description.Trim(),
                Unit = TrimOrNull(input.Unit),
                ContractQuantity = input.ContractQuantity,
                UnitPrice = input.UnitPrice,
                SourceKind = input.SourceKind,
                ChangeOrderId = input.ChangeOrderId,
                PriceSource = TrimOrNull(input.PriceSource)
            };

        private static CertificateEvent NewEvent(
            ProgressCertificate certificate, BoqActor actor,
            string type, string? reason, bool isSelfApproval) => new()
            {
                Certificate = certificate,
                CertificateId = certificate.Id,
                AgreementId = certificate.AgreementId,
                EventType = type,
                ActorUserKey = actor.UserKey,
                ActorUsername = actor.Username,
                ActorRole = actor.Role?.ToString(),
                Reason = reason,
                IsSelfApproval = isSelfApproval
            };

        private static void Require(
            BoqActor actor, AppPermission permission)
        {
            if (actor.Role.HasValue
                && !PermissionService.Can(actor.Role, permission))
                throw new PermissionDeniedException(permission,
                    PermissionService.DeniedMessage(
                        actor.Role, permission));
            if (!actor.Role.HasValue
                && permission == AppPermission.ApproveCertificates)
                throw new PermissionDeniedException(permission,
                    PermissionService.DeniedMessage(null, permission));
            // خطة 4 مهمة 39: اتفاق/مستخلص المقاول سجل
            // مديول المواقع بسياسة صلاحية السجل.
            RecordAccessGate.RequireForActor(
                ShellRoutes.Sites, "contractor-boq", "record",
                permission, actor.UserKey, actor.Username,
                actor.Role);
        }

        private static void ValidateAgreementInput(
            ContractorAgreementInput input)
        {
            if (string.IsNullOrWhiteSpace(input.Title))
                throw new ContractorBoqException(
                    "عنوان اتفاق المقاول مطلوب.");
            if (input.RetentionPercentage < 0m
                || input.RetentionPercentage > 100m)
                throw new ContractorBoqException(
                    "نسبة الاحتجاز بين صفر و100 — صفر صريح يعني لا احتجاز.");
            if (input.RetentionCapAmount is < 0m)
                throw new ContractorBoqException(
                    "سقف الاحتجاز لا يكون سالبًا.");
            if (input.AdvanceAmount < 0m)
                throw new ContractorBoqException(
                    "الدفعة المقدمة لا تكون سالبة — صفر يعني لا دفعة.");
            if (input.AdvanceRecoveryPercentage < 0m
                || input.AdvanceRecoveryPercentage > 100m)
                throw new ContractorBoqException(
                    "نسبة استرداد الدفعة المقدمة بين صفر و100.");
            if (input.Lines.Count == 0)
                throw new ContractorBoqException(
                    "اتفاق بلا بنود جدول كميات لا يُنشأ؛ أضف بندًا واحدًا على الأقل.");
            foreach (var line in input.Lines)
                ValidateBoqLineInput(line);
        }

        private static void ValidateBoqLineInput(BoqLineInput input)
        {
            if (string.IsNullOrWhiteSpace(input.Description))
                throw new ContractorBoqException(
                    "بيان كل بند جدول كميات مطلوب.");
            if (input.ContractQuantity <= 0m)
                throw new ContractorBoqException(
                    $"كمية عقد بند «{input.Description}» يجب أن تكون موجبة.");
            if (input.UnitPrice < 0m)
                throw new ContractorBoqException(
                    $"سعر وحدة بند «{input.Description}» لا يكون سالبًا.");
            if (!BoqLineSources.All.Contains(input.SourceKind))
                throw new ContractorBoqException(
                    "مصدر سطر جدول الكميات غير معروف.");
            // مصدر «حصر CAD» ادعاء أثر لا تسمية حرة: لا
            // يُقبل إلا بأثر سعر مكتوب (مفتاح دفتر الأسعار
            // والرسم المضبوط كما يبنيه CadBoqDraftLink)،
            // فلا يُوسم بند يدوي CAD بلا مصدر قابل للتتبع.
            if (input.SourceKind == BoqLineSources.Cad
                && string.IsNullOrWhiteSpace(input.PriceSource))
                throw new ContractorBoqException(
                    "بند مصدره حصر CAD يتطلب مصدر سعر مكتوبًا "
                    + "(مفتاح دفتر الأسعار والرسم المضبوط)؛ "
                    + "احفظه من صفحة حصر CAD أو غيّر مصدره.");
        }

        private static void ValidateCertificateInput(
            ProgressCertificateInput input)
        {
            if (input.PeriodFrom.HasValue && input.PeriodTo.HasValue
                && input.PeriodTo.Value < input.PeriodFrom.Value)
                throw new ContractorBoqException(
                    "نهاية فترة المستخلص قبل بدايتها.");
            foreach (var deduction in input.Deductions)
            {
                if (string.IsNullOrWhiteSpace(deduction.Description))
                    throw new ContractorBoqException(
                        "كل خصم يتطلب سببًا مكتوبًا — لا خصم مقطوعًا بلا سبب.");
                if (deduction.Amount <= 0m)
                    throw new ContractorBoqException(
                        $"مبلغ خصم «{deduction.Description}» يجب أن يكون موجبًا.");
            }
        }

        private static string? TrimOrNull(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
