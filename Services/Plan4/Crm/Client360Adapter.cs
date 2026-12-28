// Client360Adapter.cs
// [خطة 4 — موجة 4] محوّل ملف عميل 360 درجة من قاعدة البرنامج
// القائمة (AppDbContext) إلى DTOs المجمّع النقي
// Client360Aggregator. قراءة فقط صارمة: كل الاستعلامات
// AsNoTracking بإسقاطات (Projections) تنتقي الحقول اللازمة
// وحدها — فلا تُقرأ أسرار العميل (UrbanPassword وأمثالها)
// أصلًا — ولا SaveChanges ولا EnsureCreated ولا Migration
// ولا تعديل على متتبّع سياق المستدعي. المصنع يفتح سياقه
// ويغلقه؛ ونسخة السياق الجاهز لا تملكه ولا تغلقه.
//
// قرارات الربط المالي (حتى لا يتكرر مستحق ولا يُخترع رقم):
// - مدفوع عقد الترخيص = وارد مرتبط صراحة بالعقد
//   (ProfessionalLicenseContractId) أو حركة الدفعة الأولى
//   برقمها الصريح (DownPaymentTransactionId)؛ الدفعة الأولى
//   غير المسجلة حركةً لا تُضاف (قد تكون مسجلة يدويًا بلا
//   ربط، وإضافتها ازدواج محتمل).
// - عقد الإشراف بنسبة (أو بلا إجمالي محدد): «إجماليه» هنا
//   هو المستحق حتى الآن من سجل الاستحقاق بعد تصفية مكرر
//   أتعاب أمر التغيير، ويُسمّى كذلك في نوعه؛ ومدفوعه =
//   التحصيلات المخصصة للأتعاب فقط (استرداد النيابة ليس
//   سداد أتعاب). عقد المبلغ الثابت/الخدمة بإجمالي محدد
//   إجماليه هو TotalFees كما هو.
// - رصيد كشف العميل الرسمي (وارد − مصروف − تكلفة مشتريات
//   − مرآة أتعاب إشراف، بتعريف FinancialSummaryService
//   وتصفية مكرر أمر التغيير) يتداخل جزئيًا مع باقي العقود،
//   فلا يُمرَّر كاملًا في Balances وإلا تكرر المستحق
//   (تحذير Client360BalanceDto). الممرَّر هو الفرق وحده:
//   سطر تسوية = مستحق الكشف − صافي باقي العقود المحسوب
//   بقواعد المجمّع نفسها، فيخرج الصافي العام مساويًا
//   لمستحق كشف الحساب الرسمي تمامًا، وباقي كل عقد ظاهر
//   في قسمه بلا ازدواج.
// - العقد/المشروع المؤرشف يخرج من المستحقات المعروضة
//   بتصميم الأرشفة القائم، والمجمّع لا حالة «مؤرشف» عنده؛
//   يُعرض بحالة Cancelled (خارج الإجماليات) مع وسم
//   «(مؤرشف)» في نوعه/اسمه حتى لا يُقرأ ملغيًا فعلًا،
//   وأثره المالي باقٍ في صافي الكشف عبر سطر التسوية.
// - لا جدول أقساط/استحقاقات مجدولة في القاعدة القائمة،
//   فـDueItems فارغة: تاريخ انتهاء عقد ليس تاريخ استحقاق
//   دفعة ولا يُخترع له تنبيه. وبنود تخطيط التدفق النقدي
//   توقعات لا التزامات مجدولة فلا تدخل هنا.
// - مراحل الفوترة الموحدة (مهمة 36) من مصادر حقيقية فقط:
//   عقد الترخيص: الدفعة الأولى بمبلغها/تاريخها، وجدول
//   السداد النصي مرحلة مجهولة المبلغ كما هو بلا تحليل
//   مخترع، وباقي الإجمالي مرحلة مشتقة موسومة اشتقاقها.
//   عقد الإشراف: استحقاقاته الفعلية مجمّعة بمصدرها ومرحلة
//   الموقع/بند الأتعاب (بعد تصفية مكرر أمر التغيير)،
//   وجدوله النصي كذلك، وباقي المبلغ الثابت غير المستحق
//   مرحلة مشتقة موسومة. مدفوع مرحلة لا يُنسب إلا بربط
//   صريح (حركة دفعة أولى/تحصيل بند وحيد) وإلا بقي غير
//   مؤكد — مدفوع العقد الكلي في مكانه بلا توزيع مخترع.
// - مستندات انتهاء المكتب/الموظفين (DocumentExpiries) لا
//   عميل لها فلا تُنسب لعميل؛ مستندات العميل مرفقات
//   مشروعاته وسير عمله، بلا مسارات ملفات وبلا تاريخ انتهاء
//   مخترع. ويوميات الموقع المسودة لا تدخل الخط الزمني
//   (غير نهائية) ولا نصها الخام أبدًا؛ المعتمدة فقط.
// - العملة EGP: مبلغ الحركة بالجنيه دائمًا بتصميم الجدول،
//   وعقود الأتعاب لا حقل عملة لها. بريد العميل العام غير
//   موجود (UrbanEmail بريد بوابة لا بريد مراسلة) فلا يُنسخ.
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Plan4.Client360;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.Plan4.Crm
{
    /// <summary>
    /// بناء ملف عميل 360 درجة من القاعدة القائمة قراءة فقط.
    /// العميل غير الموجود يرجع null (لا ملف فارغ مضلل)،
    /// ومعرّف غير موجب خطأ صريح من المستدعي.
    /// </summary>
    public static partial class Client360Adapter
    {
        private const string Currency = "EGP";

        /// <summary>
        /// يفتح سياقًا من المصنع (يملكه ويغلقه)، يعطّل تتبع
        /// التغييرات فيه، ويبني الملف. لا كتابة بأي صورة.
        /// </summary>
        public static async Task<Client360Profile?> BuildAsync(
            Func<AppDbContext> contextFactory, int clientId,
            Client360Options? options = null,
            CancellationToken cancellationToken = default,
            RecordSubject? subject = null)
        {
            if (contextFactory is null)
                throw new ArgumentNullException(nameof(contextFactory));
            using var context = contextFactory()
                ?? throw new InvalidOperationException(
                    "مصنع السياق أرجع null.");
            context.ChangeTracker.QueryTrackingBehavior =
                QueryTrackingBehavior.NoTracking;
            context.ChangeTracker.AutoDetectChangesEnabled = false;
            return await BuildAsync(
                context, clientId, options, cancellationToken,
                subject);
        }

        /// <summary>
        /// يبني الملف من سياق جاهز دون امتلاكه: استعلامات
        /// AsNoTracking فقط، فلا يدخل متتبّع المستدعي شيء
        /// ولا تتغير إعداداته.
        /// </summary>
        public static async Task<Client360Profile?> BuildAsync(
            AppDbContext context, int clientId,
            Client360Options? options = null,
            CancellationToken cancellationToken = default,
            RecordSubject? subject = null)
        {
            var input = await LoadInputAsync(
                context, clientId, options?.AsOf,
                cancellationToken, subject);
            return input is null
                ? null
                : Client360Aggregator.Build(input, options);
        }

        /// <summary>
        /// حزمة الإدخال وحدها (لمن يريد فحص الربط أو تمريرها
        /// لمجمّع بخياراته). asOf يؤرخ سطر تسوية الرصيد فقط؛
        /// غيابه تاريخ اليوم.
        /// </summary>
        public static async Task<Client360Input?> LoadInputAsync(
            AppDbContext context, int clientId,
            DateTime? asOf = null,
            CancellationToken cancellationToken = default,
            RecordSubject? subject = null)
        {
            if (context is null)
                throw new ArgumentNullException(nameof(context));
            if (clientId <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(clientId), clientId,
                    "معرّف العميل يجب أن يكون موجبًا.");

            // مهمة 39: ملف العميل سجل مالي، فقراءته تمر
            // بإنفاذ RecordAccessPolicy في الخدمة قبل أي
            // استعلام (مديول العملاء معطّل لهذا المكتب أو
            // دور بلا عرض سجلات مالية = رفض عربي)، لا
            // بإخفاء زر في صفحة CRM وحدها.
            RecordAccessGate.Require(
                subject, RecordAccessGate.ClientRecord(clientId),
                RecordAction.View,
                AppPermission.ViewFinancialRecords);

            var client = await context.Clients.AsNoTracking()
                .Where(c => c.ID == clientId)
                .Select(c => new
                {
                    c.ID, c.ClientCode, c.OwnerName, c.PhoneNumber
                })
                .FirstOrDefaultAsync(cancellationToken);
            if (client is null)
                return null;

            var transactions = await context.Transactions
                .AsNoTracking()
                .Where(t => t.ClientId == clientId)
                .OrderBy(t => t.Date).ThenBy(t => t.ID)
                .Select(t => new
                {
                    t.ID, t.PaymentCode, t.Item, t.Amount, t.Date,
                    t.Type, t.ProfessionalLicenseContractId,
                    t.ChangeOrderId
                })
                .ToListAsync(cancellationToken);

            var licenseContracts = await context
                .ProfessionalLicenseContracts.AsNoTracking()
                .Where(c => c.ClientId == clientId)
                .OrderBy(c => c.ID)
                .Select(c => new
                {
                    c.ID, c.ContractNumber, c.ServiceType,
                    c.ContractDate, c.StartDate, c.EndDate,
                    c.TotalFees, c.DownPaymentTransactionId,
                    c.HasDownPayment, c.DownPaymentDate,
                    c.DownPaymentAmount, c.PaymentSchedule,
                    c.IsArchived
                })
                .ToListAsync(cancellationToken);

            var supervisionContracts = await context
                .ProfessionalSupervisionContracts.AsNoTracking()
                .Where(c => c.ClientId == clientId)
                .OrderBy(c => c.ID)
                .Select(c => new
                {
                    c.ID, c.ContractNumber, c.ProjectName,
                    c.ContractDate, c.EndDate, c.FeesType,
                    c.ContractKind, c.TotalFees, c.PaymentSchedule,
                    c.IsArchived
                })
                .ToListAsync(cancellationToken);
            var supervisionIds = supervisionContracts
                .Select(c => c.ID).ToList();

            var accruals = supervisionIds.Count == 0
                ? new List<AccrualRow>()
                : await context.SupervisionFeeAccruals
                    .AsNoTracking()
                    .Where(a => supervisionIds.Contains(
                        a.SupervisionContractId))
                    .Select(a => new AccrualRow(
                        a.Id, a.SupervisionContractId, a.SourceType,
                        a.SourceId, a.StageId, a.FeeItemId,
                        a.Amount, a.CreatedAt))
                    .ToListAsync(cancellationToken);
            var dedupedAccruals = DeduplicateAccruals(accruals);
            var accruedByContract = dedupedAccruals
                .GroupBy(a => a.SupervisionContractId)
                .ToDictionary(
                    g => g.Key, g => g.Sum(a => a.Amount));
            // أسماء مراحل الموقع وبنود الأتعاب لعناوين مراحل
            // الفوترة فقط، بإسقاط الاسم وحده.
            var stageIds = dedupedAccruals
                .Where(a => a.StageId.HasValue)
                .Select(a => a.StageId!.Value).Distinct().ToList();
            var stageNames = stageIds.Count == 0
                ? new Dictionary<int, string>()
                : await context.SiteProjectStages.AsNoTracking()
                    .Where(s => stageIds.Contains(s.Id))
                    .Select(s => new { s.Id, s.StageName })
                    .ToDictionaryAsync(
                        s => s.Id, s => s.StageName,
                        cancellationToken);
            var feeItemIds = dedupedAccruals
                .Where(a => a.FeeItemId.HasValue)
                .Select(a => a.FeeItemId!.Value).Distinct().ToList();
            var feeItemNames = feeItemIds.Count == 0
                ? new Dictionary<int, string>()
                : await context.SupervisionFeeItems.AsNoTracking()
                    .Where(f => feeItemIds.Contains(f.Id))
                    .Select(f => new { f.Id, f.Name })
                    .ToDictionaryAsync(
                        f => f.Id, f => f.Name,
                        cancellationToken);

            var collections = supervisionIds.Count == 0
                ? new List<CollectionRow>()
                : await context.SupervisionFeeCollections
                    .AsNoTracking()
                    .Where(c => supervisionIds.Contains(
                            c.SupervisionContractId)
                        && c.AllocatedTo
                            == SupervisionCollectionAllocation.Fees)
                    .Select(c => new CollectionRow(
                        c.SupervisionContractId, c.FeeItemId,
                        c.Amount))
                    .ToListAsync(cancellationToken);
            var collectedByContract = collections
                .GroupBy(c => c.SupervisionContractId)
                .ToDictionary(
                    g => g.Key, g => g.Sum(c => c.Amount));

            var contracts = new List<Client360ContractDto>();
            foreach (var contract in licenseContracts)
            {
                // المدفوع بربط صريح فقط، وكل حركة مرة واحدة
                // ولو جمعت الربطين (عقد + دفعة أولى).
                var paid = transactions
                    .Where(t => t.Type == TransactionType.Income
                        && (t.ProfessionalLicenseContractId
                                == contract.ID
                            || (contract.DownPaymentTransactionId
                                    .HasValue
                                && t.ID == contract
                                    .DownPaymentTransactionId.Value)))
                    .Sum(t => t.Amount);
                decimal? downPaymentPaid =
                    contract.DownPaymentTransactionId is { } txId
                        ? transactions
                            .Where(t => t.ID == txId
                                && t.Type == TransactionType.Income)
                            .Select(t => (decimal?)t.Amount)
                            .FirstOrDefault()
                        : null;
                contracts.Add(new Client360ContractDto
                {
                    Id = $"LIC-CONTRACT-{contract.ID}",
                    Number = contract.ContractNumber ?? string.Empty,
                    Title = string.IsNullOrWhiteSpace(
                            contract.ServiceType)
                        ? "عقد ترخيص"
                        : contract.ServiceType.Trim(),
                    Kind = contract.IsArchived
                        ? "عقد ترخيص (مؤرشف)"
                        : "عقد ترخيص",
                    Status = contract.IsArchived
                        ? Client360ContractStatus.Cancelled
                        : Client360ContractStatus.Active,
                    StartDate = contract.StartDate
                        ?? contract.ContractDate,
                    EndDate = contract.EndDate,
                    TotalAmount = contract.TotalFees,
                    PaidAmount = paid,
                    Currency = Currency,
                    BillingPhases = LicenseBillingPhases(
                        contract.ID, contract.TotalFees, paid,
                        contract.HasDownPayment,
                        contract.DownPaymentAmount,
                        contract.DownPaymentDate, downPaymentPaid,
                        contract.PaymentSchedule)
                });
            }

            foreach (var contract in supervisionContracts)
            {
                var kind = contract.ContractKind
                        != SupervisionContractKind.Unspecified
                    ? contract.ContractKind
                    : contract.FeesType == "نسبة مئوية"
                        ? SupervisionContractKind.Percentage
                        : SupervisionContractKind.FixedAmount;
                var accrued = accruedByContract.GetValueOrDefault(
                    contract.ID);
                var accruedBasis = kind
                        == SupervisionContractKind.Percentage
                    || !contract.TotalFees.HasValue;
                var kindLabel = kind switch
                {
                    SupervisionContractKind.Percentage =>
                        "عقد إشراف بنسبة (المستحق حتى الآن)",
                    SupervisionContractKind.Service =>
                        "عقد خدمة إشراف",
                    _ => "عقد إشراف بمبلغ ثابت"
                };
                if (accruedBasis
                    && kind != SupervisionContractKind.Percentage)
                    kindLabel += " (المستحق حتى الآن)";
                if (contract.IsArchived)
                    kindLabel += " (مؤرشف)";
                contracts.Add(new Client360ContractDto
                {
                    Id = $"SUP-CONTRACT-{contract.ID}",
                    Number = contract.ContractNumber ?? string.Empty,
                    Title = string.IsNullOrWhiteSpace(
                            contract.ProjectName)
                        ? "عقد إشراف"
                        : contract.ProjectName.Trim(),
                    Kind = kindLabel,
                    Status = contract.IsArchived
                        ? Client360ContractStatus.Cancelled
                        : Client360ContractStatus.Active,
                    StartDate = contract.ContractDate,
                    EndDate = contract.EndDate,
                    TotalAmount = accruedBasis
                        ? accrued
                        : contract.TotalFees!.Value,
                    PaidAmount = collectedByContract
                        .GetValueOrDefault(contract.ID),
                    Currency = Currency,
                    BillingPhases = SupervisionBillingPhases(
                        contract.ID,
                        accruedBasis
                            ? accrued
                            : contract.TotalFees!.Value,
                        accrued,
                        collectedByContract.GetValueOrDefault(
                            contract.ID),
                        dedupedAccruals.Where(a =>
                            a.SupervisionContractId
                                == contract.ID).ToList(),
                        collections.Where(c =>
                            c.SupervisionContractId
                                == contract.ID).ToList(),
                        stageNames, feeItemNames,
                        contract.PaymentSchedule)
                });
            }

            var projects = await context.SiteProjects
                .AsNoTracking()
                .Where(p => p.ClientId == clientId)
                .OrderBy(p => p.Id)
                .Select(p => new
                {
                    p.Id, p.ProjectName, p.Status, p.IsArchived,
                    p.ProgressPercentage, p.PlannedStartDate,
                    p.PlannedEndDate, p.CompletedAt,
                    p.SupervisionContractId
                })
                .ToListAsync(cancellationToken);

            var licenses = await (
                    from detail in context.LicenseDetails
                        .AsNoTracking()
                    join workflow in context.Workflows.AsNoTracking()
                        on detail.WorkflowId equals workflow.Id
                    join type in context.WorkflowTypes.AsNoTracking()
                        on workflow.WorkflowTypeId equals type.Id
                    where workflow.ClientId == clientId
                    orderby detail.Id
                    select new
                    {
                        detail.Id, detail.LicenseNumber,
                        detail.IssueDate, detail.ExpiryDate,
                        WorkflowTitle = workflow.Title,
                        workflow.IsArchived,
                        TypeName = type.Name
                    })
                .ToListAsync(cancellationToken);

            var siteDocuments = await (
                    from attachment in context.SiteAttachments
                        .AsNoTracking()
                    join project in context.SiteProjects.AsNoTracking()
                        on attachment.ProjectId equals project.Id
                    where project.ClientId == clientId
                    orderby attachment.Id
                    select new
                    {
                        attachment.Id, attachment.FileName,
                        attachment.FileType, attachment.UploadedAt,
                        ProjectArchived = project.IsArchived
                    })
                .ToListAsync(cancellationToken);

            var workflowDocuments = await (
                    from attachment in context.WorkflowAttachments
                        .AsNoTracking()
                    join workflow in context.Workflows.AsNoTracking()
                        on attachment.WorkflowId equals workflow.Id
                    where workflow.ClientId == clientId
                    orderby attachment.Id
                    select new
                    {
                        attachment.Id, attachment.FileName,
                        attachment.CreatedAt,
                        WorkflowArchived = workflow.IsArchived
                    })
                .ToListAsync(cancellationToken);

            var todos = await context.TodoItems.AsNoTracking()
                .Where(t => t.ClientId == clientId)
                .OrderBy(t => t.Id)
                .Select(t => new
                {
                    t.Id, t.Title, t.DueDate, t.IsCompleted,
                    t.CreatedAt
                })
                .ToListAsync(cancellationToken);

            var dailyLogs = await (
                    from log in context.SiteDailyLogs.AsNoTracking()
                    join project in context.SiteProjects.AsNoTracking()
                        on log.ProjectId equals project.Id
                    where project.ClientId == clientId
                        && log.LogStatus == "معتمدة"
                    orderby log.Id
                    select new
                    {
                        log.Id, log.LogDate, log.WorksCompleted,
                        ProjectId = project.Id,
                        ProjectName = project.ProjectName
                    })
                .ToListAsync(cancellationToken);

            // رصيد الكشف الرسمي بتعريفه الضيق وتصفية مكرر
            // مرآة أمر التغيير (الأول زمنيًا يحكم وحده، كما في
            // FinancialSummaryService.DeduplicateChangeOrderMirrors).
            var ledgerRows = transactions
                .GroupBy(t => t.ChangeOrderId.HasValue
                        && t.Type
                            == TransactionType.SupervisionFeeAccrual
                    ? $"CO:{t.ChangeOrderId.Value}"
                    : $"T:{t.ID}")
                .Select(g => g.OrderBy(t => t.Date)
                    .ThenBy(t => t.ID).First())
                .ToList();
            var ledgerBalance =
                ledgerRows
                    .Where(t => FinancialSummaryService
                        .ClientBalanceCreditTypes.Contains(t.Type))
                    .Sum(t => t.Amount)
                - ledgerRows
                    .Where(t => FinancialSummaryService
                        .ClientBalanceDebitTypes.Contains(t.Type))
                    .Sum(t => t.Amount);
            // موجب = مستحق على العميل (اتجاه Client360BalanceDto).
            var ledgerDue = -ledgerBalance;

            // صافي باقي العقود بقواعد المجمّع: غير المؤرشف
            // وحده، والسالب يعامل صفرًا في الإجماليات.
            var contractNet = contracts
                .Where(c => c.Status
                    is Client360ContractStatus.Active
                    or Client360ContractStatus.Suspended
                    or Client360ContractStatus.Completed)
                .Sum(c =>
                {
                    var total = Math.Max(c.TotalAmount, 0m);
                    var paid = Math.Max(c.PaidAmount, 0m);
                    return Math.Max(total - paid, 0m)
                        - Math.Max(paid - total, 0m);
                });
            var residual = ledgerDue - contractNet;
            var balances = residual == 0m
                ? Array.Empty<Client360BalanceDto>()
                : new[]
                {
                    new Client360BalanceDto
                    {
                        Id = "BALANCE-LEDGER-RESIDUAL",
                        Label = "تسوية رصيد كشف الحساب خارج "
                            + "باقي العقود (حتى لا يتكرر المستحق)",
                        SignedAmount = residual,
                        Currency = Currency,
                        AsOfDate = (asOf ?? DateTime.Today).Date
                    }
                };

            var activities = new List<Client360ActivityDto>();
            activities.AddRange(transactions.Select(t =>
                new Client360ActivityDto
                {
                    Id = $"TX-{t.ID}",
                    OccurredAt = t.Date,
                    Kind = TransactionKindLabel(t.Type),
                    Title = string.IsNullOrWhiteSpace(t.Item)
                        ? t.PaymentCode
                        : t.Item.Trim(),
                    Details = t.Amount.ToString(
                            "0.00", CultureInfo.InvariantCulture)
                        + " " + Currency,
                    RelatedKind = t.ProfessionalLicenseContractId
                            .HasValue
                        ? "Contract"
                        : null,
                    RelatedId = t.ProfessionalLicenseContractId
                            .HasValue
                        ? $"LIC-CONTRACT-{t.ProfessionalLicenseContractId.Value}"
                        : null
                }));
            activities.AddRange(todos.Select(t =>
                new Client360ActivityDto
                {
                    Id = $"TODO-{t.Id}",
                    OccurredAt = t.CreatedAt,
                    Kind = "مهمة متابعة",
                    Title = t.Title,
                    Details = "الاستحقاق "
                        + t.DueDate.ToString(
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture)
                        + (t.IsCompleted ? " — مكتملة" : string.Empty)
                }));
            activities.AddRange(dailyLogs.Select(log =>
                new Client360ActivityDto
                {
                    Id = $"LOG-{log.Id}",
                    OccurredAt = log.LogDate,
                    Kind = "يومية موقع معتمدة",
                    Title = string.IsNullOrWhiteSpace(log.ProjectName)
                        ? "يومية موقع"
                        : log.ProjectName.Trim(),
                    Details = string.IsNullOrWhiteSpace(
                            log.WorksCompleted)
                        ? null
                        : log.WorksCompleted.Trim(),
                    RelatedKind = "Project",
                    RelatedId = $"PROJECT-{log.ProjectId}"
                }));

            return new Client360Input
            {
                Client = new Client360ClientDto
                {
                    Id = client.ID.ToString(
                        CultureInfo.InvariantCulture),
                    Code = client.ClientCode ?? string.Empty,
                    Name = client.OwnerName ?? string.Empty,
                    Phone = string.IsNullOrWhiteSpace(
                            client.PhoneNumber)
                        ? null
                        : client.PhoneNumber.Trim(),
                    Email = null,
                    // لا علم نشاط للعميل في القاعدة القائمة؛
                    // وجود السجل هو النشاط، والأرشفة على
                    // عقوده ومشروعاته لا عليه.
                    IsActive = true
                },
                Contracts = contracts,
                Licenses = licenses.Select(l =>
                    new Client360LicenseDto
                    {
                        Id = $"LICENSE-{l.Id}",
                        Number = l.LicenseNumber ?? string.Empty,
                        Title = string.IsNullOrWhiteSpace(
                                l.WorkflowTitle)
                            ? "ترخيص"
                            : l.WorkflowTitle.Trim(),
                        Kind = l.TypeName ?? string.Empty,
                        Status = l.IsArchived
                            ? Client360LicenseStatus.Cancelled
                            : l.IssueDate.HasValue
                                ? Client360LicenseStatus.Issued
                                : Client360LicenseStatus.InProgress,
                        IssueDate = l.IssueDate,
                        ExpiryDate = l.ExpiryDate
                    }).ToList(),
                Projects = projects.Select(p =>
                    new Client360ProjectDto
                    {
                        Id = $"PROJECT-{p.Id}",
                        Name = (string.IsNullOrWhiteSpace(
                                    p.ProjectName)
                                ? "مشروع موقع"
                                : p.ProjectName.Trim())
                            + (p.IsArchived ? " (مؤرشف)" : string.Empty),
                        Status = ProjectStatusOf(p.Status, p.IsArchived),
                        ProgressPercent = p.ProgressPercentage,
                        StartDate = p.PlannedStartDate,
                        ExpectedEndDate = p.PlannedEndDate,
                        ActualEndDate = p.CompletedAt,
                        ContractId = p.SupervisionContractId.HasValue
                            ? $"SUP-CONTRACT-{p.SupervisionContractId.Value}"
                            : null
                    }).ToList(),
                Balances = balances,
                Activities = activities,
                Documents = siteDocuments.Select(d =>
                        new Client360DocumentDto
                        {
                            Id = $"DOC-SITE-{d.Id}",
                            Title = d.FileName ?? string.Empty,
                            Kind = string.IsNullOrWhiteSpace(d.FileType)
                                ? "مرفق موقع"
                                : d.FileType.Trim(),
                            UploadedAt = d.UploadedAt,
                            ExpiryDate = null,
                            IsArchived = d.ProjectArchived
                        })
                    .Concat(workflowDocuments.Select(d =>
                        new Client360DocumentDto
                        {
                            Id = $"DOC-WF-{d.Id}",
                            Title = d.FileName ?? string.Empty,
                            Kind = "مرفق سير عمل",
                            UploadedAt = d.CreatedAt,
                            ExpiryDate = null,
                            IsArchived = d.WorkflowArchived
                        }))
                    .ToList(),
                // لا جدول أقساط مجدولة قائم — انظر رأس الملف.
                DueItems = Array.Empty<Client360DueItemDto>()
            };
        }

        private sealed record AccrualRow(
            int Id, int SupervisionContractId,
            SupervisionAccrualSource SourceType, int? SourceId,
            int? StageId, int? FeeItemId,
            decimal Amount, DateTime CreatedAt);

        private sealed record CollectionRow(
            int SupervisionContractId, int? FeeItemId,
            decimal Amount);

        /// <summary>
        /// تصفية مكرر استحقاق أمر التغيير من جهازين: الأول
        /// زمنيًا يحكم وحده (نفس قاعدة
        /// FinancialSummaryService.DeduplicateChangeOrderAccruals
        /// على إسقاطات لا كيانات كاملة).
        /// </summary>
        private static List<AccrualRow> DeduplicateAccruals(
            List<AccrualRow> accruals) =>
            accruals
                .GroupBy(a => a.SourceType
                            == SupervisionAccrualSource.ChangeOrder
                        && a.SourceId.HasValue
                    ? $"CO:{a.SourceId.Value}"
                    : $"A:{a.Id}")
                .Select(g => g.OrderBy(a => a.CreatedAt)
                    .ThenBy(a => a.Id).First())
                .ToList();

        private static Client360ProjectStatus ProjectStatusOf(
            string? status, bool isArchived)
        {
            if (isArchived)
                return Client360ProjectStatus.Cancelled;
            return status?.Trim() switch
            {
                "لم تبدأ" => Client360ProjectStatus.Planned,
                "قيد التنفيذ" => Client360ProjectStatus.InProgress,
                "متوقفة" => Client360ProjectStatus.OnHold,
                "مكتملة" => Client360ProjectStatus.Completed,
                "مؤرشفة" => Client360ProjectStatus.Cancelled,
                // حالة غير معروفة لا تُخترع لها دلالة ولا
                // تنبيه تأخر: متوقفة حتى تُصنَّف عند مصدرها.
                _ => Client360ProjectStatus.OnHold
            };
        }

        private static string TransactionKindLabel(
            TransactionType type) => type switch
        {
            TransactionType.Income => "وارد",
            TransactionType.Expense => "مصروف",
            TransactionType.CostOfPurchase => "تكلفة مشتريات",
            TransactionType.SupervisionFeeAccrual =>
                "استحقاق أتعاب إشراف",
            TransactionType.CustomerPayment => "دفع عميل",
            TransactionType.Deposit => "إيداع",
            TransactionType.Withdrawal => "سحب",
            TransactionType.PaySupplier => "دفع مورد",
            TransactionType.OfficeExpense => "مصروف مكتب",
            TransactionType.PettyCash => "صندوق عهدة",
            TransactionType.IssueCommitment => "إصدار التزام",
            TransactionType.Transfer => "تحويل",
            TransactionType.TreasuryTransfer => "تحويل خزينة",
            TransactionType.Other => "أخرى",
            _ => type.ToString()
        };
    }
}
