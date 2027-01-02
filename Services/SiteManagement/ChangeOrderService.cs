using System.IO;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>رفض قاعدة عمل في أمر تغيير برسالة عربية جاهزة للعرض.</summary>
    public class ChangeOrderException : InvalidOperationException
    {
        public ChangeOrderException(string message) : base(message) { }
    }

    /// <summary>فاعل إجراء أمر التغيير من جلسة المستخدم — بالمفتاح لا بالاسم.</summary>
    public sealed record ChangeOrderActor(
        int? UserKey, string? Username, UserRole? Role)
    {
        public static ChangeOrderActor FromSession()
        {
            var user = CurrentUser.LoggedInUser;
            return new ChangeOrderActor(
                user?.Id, user?.Username, user?.Role);
        }
    }

    /// <summary>بند مسعّر مدخل.</summary>
    public sealed class ChangeOrderLineInput
    {
        public string Description { get; set; } = string.Empty;
        public string? Unit { get; set; }
        public decimal Quantity { get; set; } = 1m;
        public decimal UnitPrice { get; set; }
        public string LineKind { get; set; } = ChangeOrderLogic.Addition;
        public string? PriceSource { get; set; }
    }

    /// <summary>مدخلات إنشاء/تعديل مسودة أمر تغيير.</summary>
    public sealed class ChangeOrderInput
    {
        public int ProjectId { get; set; }
        public int? StageId { get; set; }
        public int? SourceSnagNoteId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string ReasonCategory { get; set; } =
            ChangeOrderReasons.ClientRequest;
        public string? ReasonDetails { get; set; }
        public string? DrawingReference { get; set; }
        public int? DrawingAttachmentId { get; set; }
        public string? TermsText { get; set; }
        public string Payer { get; set; } =
            ChangeOrderPayers.ClientDirect;
        /// <summary>فارغ = لم يُحسم بعد؛ صفر صريح = لا أثر مدة.</summary>
        public int? DurationEffectDays { get; set; }
        public string FeeKind { get; set; } =
            ChangeOrderFeeKinds.Undecided;
        public decimal? FeePercentage { get; set; }
        public decimal? FeeFixedAmount { get; set; }
        public DateTime? ProposalExpiresAt { get; set; }
        public List<ChangeOrderLineInput> Lines { get; set; } = new();
    }

    /// <summary>أمر تغيير بحالته المشتقة وإجمالياته للعرض.</summary>
    public sealed class ChangeOrderListItem
    {
        public required ChangeOrder Order { get; init; }
        public required DerivedChangeOrderState Derived { get; init; }
        public required ChangeOrderTotals Totals { get; init; }
        public string? StageName { get; init; }
        public string DisplayNumber { get; init; } = string.Empty;
        public bool IsDuplicateNumber { get; init; }
        /// <summary>تأكيدا أتعاب من جهازين قبل المزامنة.</summary>
        public bool HasDuplicateFeeConfirmation { get; init; }
        public string NumberText => DisplayNumber.Length > 0
            ? DisplayNumber : $"CO-{Order.Number:000}";
        public string State => Derived.State;
        public bool IsExpired => ChangeOrderLogic.IsProposalExpired(
            Derived.State, Order.ProposalExpiresAt, DateTime.Today);
        public decimal? FeeAmount => ChangeOrderLogic.FeeAmount(
            Order.FeeKind, Order.FeePercentage,
            Order.FeeFixedAmount, Totals.Net);
        public string SummaryLine =>
            $"{NumberText} — {Order.Title} | {State}" +
            (IsExpired ? " (انتهت صلاحيته)" : string.Empty) +
            $" | صافي {Totals.Net:N2} ج.م" +
            $" | أثر مدة {(Order.DurationEffectDays.HasValue ? Order.DurationEffectDays.Value + " يوم" : "غير محسوم")}" +
            (IsDuplicateNumber
                ? " | ⚠ رقم مكرر بعد المزامنة" : string.Empty) +
            (Derived.HasConflictingApprovals
                ? " | ⚠ اعتمادان متزامنان — تعارض يحتاج حسمًا"
                : string.Empty) +
            (HasDuplicateFeeConfirmation
                ? " | ⚠ تأكيدا أتعاب من جهازين — الأول زمنيًا يحكم"
                : string.Empty) +
            (Order.ApprovalWasExceptional
                ? " | اعتماد استثنائي" : string.Empty);
    }

    /// <summary>
    /// خدمة أوامر التغيير واعتماد العميل (بند 7، قرارات
    /// المستخدم ومراجعة سند القبلية): مسودة ثم مقترح مصدر
    /// بمستند مجمّد، واعتماد أدمن/مدير فقط ببوابة خدمة مع
    /// منع اعتماد ذات واستثناء بسبب إلزامي يُطبع «استثنائي»،
    /// ولا اعتماد بلا دليل (توقيع جهاز أو مسح ورقي) ورفض
    /// الخدمة قبل أي حدث أو حالة أو تقديري. الاعتماد يجمّد
    /// PDF ببصمته يُصدَّر منه، ولا مال تلقائي ولا اعتماد عن
    /// بُعد ولا تفويض سقف. الأتعاب مقترحة ظاهرة لا تثبت إلا
    /// بتأكيد صريح لكل أمر ينشئ الاستحقاق القائم بنوع مصدر
    /// جديد ومرآته، وتعديل تواريخ مرحلة اقتراح صريح مرة واحدة.
    /// </summary>
    public sealed class ChangeOrderService
    {
        /// <summary>سقف المستند/الدليل المحفوظ داخل القاعدة: 5 ميجابايت.</summary>
        internal const int MaxStoredBytes = 5 * 1024 * 1024;

        private readonly AppDbContext _context;

        public ChangeOrderService(AppDbContext context) =>
            _context = context;

        // ---------- اقتراح الأتعاب ----------

        /// <summary>
        /// نسبة أتعاب مقترحة ظاهرة من عقد إشراف المشروع إن كان
        /// عقد نسبة — اقتراح يعرضه المستخدم ويؤكده لكل أمر،
        /// لا تثبيت صامت. فارغ بلا عقد نسبة.
        /// </summary>
        public async Task<decimal?> SuggestedFeePercentageAsync(
            int projectId)
        {
            var project = await _context.SiteProjects
                .FirstOrDefaultAsync(p => p.Id == projectId);
            if (project?.SupervisionContractId == null)
                return null;
            var contract = await _context
                .ProfessionalSupervisionContracts
                .FirstOrDefaultAsync(c =>
                    c.ID == project.SupervisionContractId.Value);
            if (contract == null
                || contract.EffectiveKind
                    != SupervisionContractKind.Percentage
                || contract.FeesPercentage <= 0m)
                return null;
            return contract.FeesPercentage;
        }

        // ---------- إنشاء وتعديل مسودة ----------

        public async Task<ChangeOrder> CreateDraftAsync(
            ChangeOrderInput input, ChangeOrderActor actor)
        {
            Require(actor, AppPermission.Create);
            ValidateInput(input);
            await ValidateReferencesAsync(input);

            int floor = (await _context.ChangeOrders
                    .Where(o => o.ProjectId == input.ProjectId)
                    .Select(o => (int?)o.Number)
                    .ToListAsync())
                .DefaultIfEmpty(0).Max()!.Value + 1;
            int nextNumber = checked((int)
                await NumberSequenceAllocator.ReserveAsync(
                    _context, 0,
                    $"legacy:change-order:project:{input.ProjectId}",
                    0, floor));

            var order = new ChangeOrder
            {
                Number = nextNumber,
                ProjectId = input.ProjectId,
                StageId = input.StageId,
                SourceSnagNoteId = input.SourceSnagNoteId,
                Title = input.Title.Trim(),
                Description = input.Description.Trim(),
                ReasonCategory = input.ReasonCategory,
                ReasonDetails = TrimOrNull(input.ReasonDetails),
                DrawingReference = TrimOrNull(input.DrawingReference),
                DrawingAttachmentId = input.DrawingAttachmentId,
                TermsText = TrimOrNull(input.TermsText),
                Payer = input.Payer,
                DurationEffectDays = input.DurationEffectDays,
                FeeKind = input.FeeKind,
                FeeSuggestedPercentage =
                    await SuggestedFeePercentageAsync(input.ProjectId),
                FeePercentage = input.FeePercentage,
                FeeFixedAmount = input.FeeFixedAmount,
                ProposalExpiresAt = input.ProposalExpiresAt,
                State = ChangeOrderStates.Draft,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username,
                UpdatedAtUtc = DateTime.UtcNow
            };
            _context.ChangeOrders.Add(order);
            AddLines(order, input.Lines);
            _context.ChangeOrderEvents.Add(NewEvent(order, actor,
                ChangeOrderEventTypes.Created, null,
                ChangeOrderStates.Draft,
                input.SourceSnagNoteId.HasValue
                    ? "مسودة من بند تسليم «ليس عيبًا» — عمل إضافي خارج النطاق"
                    : "مسودة أمر تغيير"));
            if (input.SourceSnagNoteId.HasValue)
            {
                var note = await _context.SiteNotes.FirstAsync(
                    n => n.Id == input.SourceSnagNoteId.Value);
                // إنشاء ذرّي: الأمر وبنوده وحدثه والرابط العكسي
                // في معاملة واحدة، فلا أمر يتيم بلا رابط عند فشل
                if (_context.Database.IsRelational())
                {
                    await using var tx = await _context.Database
                        .BeginTransactionAsync();
                    await _context.SaveChangesAsync();
                    note.ChangeOrderId = order.Id;
                    await _context.SaveChangesAsync();
                    await tx.CommitAsync();
                }
                else
                {
                    await _context.SaveChangesAsync();
                    note.ChangeOrderId = order.Id;
                    await _context.SaveChangesAsync();
                }
                return order;
            }
            await _context.SaveChangesAsync();
            return order;
        }

        /// <summary>تعديل مسودة فقط — المصدر/المعتمد مجمّد لا يُحرَّر.</summary>
        public async Task EditDraftAsync(
            int orderId, ChangeOrderInput input, ChangeOrderActor actor)
        {
            Require(actor, AppPermission.Edit);
            ValidateInput(input);
            var order = await LoadAsync(orderId);
            if (input.ProjectId != order.ProjectId)
                throw new ChangeOrderException(
                    "لا ينتقل أمر التغيير لمشروع آخر بالتعديل.");
            await ValidateReferencesAsync(input);
            var derived = await DeriveAsync(order);
            if (derived.State != ChangeOrderStates.Draft)
                throw new ChangeOrderException(
                    $"لا تُعدَّل بيانات أمر في حالة «{derived.State}»؛ " +
                    "المقترح يُسحب لمسودة أولًا، والمعتمد مجمّد " +
                    "وتغييره أمر جديد.");

            order.StageId = input.StageId;
            order.Title = input.Title.Trim();
            order.Description = input.Description.Trim();
            order.ReasonCategory = input.ReasonCategory;
            order.ReasonDetails = TrimOrNull(input.ReasonDetails);
            order.DrawingReference = TrimOrNull(input.DrawingReference);
            order.DrawingAttachmentId = input.DrawingAttachmentId;
            order.TermsText = TrimOrNull(input.TermsText);
            order.Payer = input.Payer;
            order.DurationEffectDays = input.DurationEffectDays;
            order.FeeKind = input.FeeKind;
            order.FeePercentage = input.FeePercentage;
            order.FeeFixedAmount = input.FeeFixedAmount;
            order.ProposalExpiresAt = input.ProposalExpiresAt;
            order.UpdatedAtUtc = DateTime.UtcNow;

            var oldLines = await _context.ChangeOrderLines
                .Where(l => l.ChangeOrderId == order.Id).ToListAsync();
            _context.ChangeOrderLines.RemoveRange(oldLines);
            AddLines(order, input.Lines);
            _context.ChangeOrderEvents.Add(NewEvent(order, actor,
                ChangeOrderEventTypes.FieldsEdited,
                ChangeOrderStates.Draft, ChangeOrderStates.Draft,
                "تعديل بيانات المسودة وبنودها"));
            await _context.SaveChangesAsync();
        }

        // ---------- إصدار وسحب ورفض وإلغاء ----------

        /// <summary>
        /// إصدار المقترح للعميل: اكتمال صريح (بنود بمصدر سعر،
        /// أثر مدة ولو صفرًا، أتعاب محسومة) ومستند PDF مجمّد
        /// ببصمة محتوى في حدث الإصدار. لا تنفيذ ولا مال بعده
        /// قبل الاعتماد.
        /// </summary>
        public async Task<ChangeOrderEvent> IssueAsync(
            int orderId, ChangeOrderActor actor,
            string? officeName = null)
        {
            Require(actor, AppPermission.ApproveChangeOrders);
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (derived.State != ChangeOrderStates.Draft)
                throw new ChangeOrderException(
                    $"لا يُصدَر أمر في حالة «{derived.State}»؛ الإصدار من مسودة فقط.");
            var lines = await LinesAsync(order.Id);
            ValidateCompleteForIssue(order, lines);
            if (order.ProposalExpiresAt.HasValue
                && order.ProposalExpiresAt.Value.Date < DateTime.Today)
                throw new ChangeOrderException(
                    "تاريخ انتهاء صلاحية المقترح في الماضي؛ حدّثه قبل الإصدار.");

            var (project, clientName, stageName) =
                await DocumentContextAsync(order);
            string contentHash =
                ChangeOrderLogic.ContentHash(order, lines);
            byte[] pdf = RenderPdf(BuildDocument(
                order, lines, project, clientName, stageName,
                "مقترح غير معتمد — بانتظار اعتماد العميل قبل التنفيذ",
                approval: null, signatureImage: null,
                contentHash: contentHash, officeName: officeName));

            var ev = NewEvent(order, actor,
                ChangeOrderEventTypes.Issued,
                ChangeOrderStates.Draft, ChangeOrderStates.Proposed,
                "إصدار مقترح للعميل — لا تنفيذ قبل الاعتماد");
            ev.DocumentPdfBytes = pdf;
            ev.DocumentPdfHash = ChangeOrderLogic.Sha256Hex(pdf);
            ev.ContentHash = contentHash;
            _context.ChangeOrderEvents.Add(ev);
            order.State = ChangeOrderStates.Proposed;
            order.IssuedAtUtc = ev.OccurredAtUtc;
            order.IssuedByUserKey = actor.UserKey;
            order.IssuedByUsername = actor.Username;
            order.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return ev;
        }

        public async Task WithdrawToDraftAsync(
            int orderId, ChangeOrderActor actor, string? reason)
        {
            Require(actor, AppPermission.Edit);
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (derived.State != ChangeOrderStates.Proposed)
                throw new ChangeOrderException(
                    "السحب لمسودة للمقترح بانتظار الاعتماد فقط.");
            _context.ChangeOrderEvents.Add(NewEvent(order, actor,
                ChangeOrderEventTypes.WithdrawnToDraft,
                ChangeOrderStates.Proposed, ChangeOrderStates.Draft,
                TrimOrNull(reason) ?? "سحب المقترح لتعديله قبل الاعتماد"));
            order.State = ChangeOrderStates.Draft;
            order.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        /// <summary>رفض العميل يُسجل ويبقى في السجل — لا حذف ولا إعادة طرح كجديد.</summary>
        public async Task RejectAsync(
            int orderId, ChangeOrderActor actor, string? reason)
        {
            Require(actor, AppPermission.ApproveChangeOrders);
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (derived.State != ChangeOrderStates.Proposed)
                throw new ChangeOrderException(
                    "رفض العميل يُسجل على مقترح بانتظار الاعتماد فقط.");
            _context.ChangeOrderEvents.Add(NewEvent(order, actor,
                ChangeOrderEventTypes.Rejected,
                ChangeOrderStates.Proposed, ChangeOrderStates.Rejected,
                TrimOrNull(reason) ?? "رفض العميل المقترح"));
            order.State = ChangeOrderStates.Rejected;
            order.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        public async Task CancelAsync(
            int orderId, ChangeOrderActor actor, string reason)
        {
            Require(actor, AppPermission.ApproveChangeOrders);
            if (string.IsNullOrWhiteSpace(reason))
                throw new ChangeOrderException(
                    "إلغاء أمر التغيير يحتاج سببًا صريحًا موثقًا.");
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (!ChangeOrderLogic.IsTransitionAllowed(
                    derived.State, ChangeOrderStates.Cancelled))
                throw new ChangeOrderException(
                    $"لا يُلغى أمر في حالة «{derived.State}»؛ " +
                    "المعتمد يُعكَس بأمر جديد لا بالإلغاء.");
            _context.ChangeOrderEvents.Add(NewEvent(order, actor,
                ChangeOrderEventTypes.Cancelled,
                derived.State, ChangeOrderStates.Cancelled,
                reason.Trim()));
            order.State = ChangeOrderStates.Cancelled;
            order.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        /// <summary>
        /// إعادة إصدار برقم جديد: نسخة مسودة من مقترح (منتهي
        /// الصلاحية أو لا) أو مرفوض، والسابق يصير «مستبدل»
        /// باقيًا في السجل — لا إعادة استعمال رقم ولا اعتماد
        /// على مقترح منتهٍ.
        /// </summary>
        public async Task<ChangeOrder> ReissueAsync(
            int orderId, ChangeOrderActor actor)
        {
            Require(actor, AppPermission.Create);
            var source = await LoadAsync(orderId);
            var derived = await DeriveAsync(source);
            if (derived.State is not (ChangeOrderStates.Proposed
                    or ChangeOrderStates.Rejected))
                throw new ChangeOrderException(
                    "إعادة الإصدار برقم جديد من مقترح أو مرفوض فقط؛ " +
                    $"حالة هذا الأمر «{derived.State}».");
            var lines = await LinesAsync(source.Id);
            int floor = (await _context.ChangeOrders
                    .Where(o => o.ProjectId == source.ProjectId)
                    .Select(o => (int?)o.Number).ToListAsync())
                .DefaultIfEmpty(0).Max()!.Value + 1;
            int nextNumber = checked((int)
                await NumberSequenceAllocator.ReserveAsync(
                    _context, 0,
                    $"legacy:change-order:project:{source.ProjectId}",
                    0, floor));

            var order = new ChangeOrder
            {
                Number = nextNumber,
                ProjectId = source.ProjectId,
                StageId = source.StageId,
                SourceSnagNoteId = source.SourceSnagNoteId,
                ReplacesChangeOrderId = source.Id,
                Title = source.Title,
                Description = source.Description,
                ReasonCategory = source.ReasonCategory,
                ReasonDetails = source.ReasonDetails,
                DrawingReference = source.DrawingReference,
                DrawingAttachmentId = source.DrawingAttachmentId,
                TermsText = source.TermsText,
                Payer = source.Payer,
                DurationEffectDays = source.DurationEffectDays,
                FeeKind = source.FeeKind,
                FeeSuggestedPercentage = source.FeeSuggestedPercentage,
                FeePercentage = source.FeePercentage,
                FeeFixedAmount = source.FeeFixedAmount,
                // صلاحية جديدة يحددها المستخدم قبل الإصدار
                ProposalExpiresAt = null,
                State = ChangeOrderStates.Draft,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username,
                UpdatedAtUtc = DateTime.UtcNow
            };
            _context.ChangeOrders.Add(order);
            foreach (var line in lines)
                _context.ChangeOrderLines.Add(new ChangeOrderLine
                {
                    ChangeOrder = order,
                    SortOrder = line.SortOrder,
                    Description = line.Description,
                    Unit = line.Unit,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    LineKind = line.LineKind,
                    PriceSource = line.PriceSource,
                    UpdatedAtUtc = DateTime.UtcNow
                });
            _context.ChangeOrderEvents.Add(NewEvent(order, actor,
                ChangeOrderEventTypes.ReissuedFrom, null,
                ChangeOrderStates.Draft,
                $"إعادة إصدار من CO-{source.Number:000} برقم جديد"));
            _context.ChangeOrderEvents.Add(NewEvent(source, actor,
                ChangeOrderEventTypes.Superseded,
                derived.State, ChangeOrderStates.Superseded,
                $"استُبدل بإعادة إصدار برقم CO-{nextNumber:000}"));
            source.State = ChangeOrderStates.Superseded;
            source.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return order;
        }

        // ---------- اعتماد العميل ----------

        /// <summary>
        /// تسجيل اعتماد العميل: أدمن/مدير ببوابة خدمة، منع
        /// اعتماد ذات (من أنشأ أو أصدر) — الاستثناء بسبب
        /// إلزامي يُطبع «استثنائي» عند غياب معتمد آخر نشط
        /// فقط، ويُرفض حتى بالعلم والسبب إن وُجد — ولا
        /// اعتماد بلا دليل توقيع
        /// جهاز أو مسح ورقي — الرفض قبل أي حدث أو حالة أو
        /// أثر تقديري. المستند المعتمد PDF مجمّد ببصمته في
        /// حدث الاعتماد ويُصدَّر منه. لا مال ولا تواريخ مرحلة
        /// يتحركان هنا.
        /// </summary>
        public async Task<ChangeOrderEvent> ApproveAsync(
            int orderId, string signerName, string signerCapacity,
            string approvalMethod, byte[]? evidenceBytes,
            string? evidenceFileName, ChangeOrderActor actor,
            bool exceptionalApproval = false,
            string? exceptionalReason = null,
            string? officeName = null)
        {
            Require(actor, AppPermission.ApproveChangeOrders);
            if (!actor.UserKey.HasValue)
                throw new ChangeOrderException(
                    "تسجيل الاعتماد يحتاج مستخدم جلسة معروفًا بمفتاحه.");
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (derived.State != ChangeOrderStates.Proposed)
                throw new ChangeOrderException(
                    $"لا يُعتمد أمر في حالة «{derived.State}»؛ " +
                    "الاعتماد على مقترح مصدر بانتظار الاعتماد فقط.");
            if (ChangeOrderLogic.IsProposalExpired(
                    derived.State, order.ProposalExpiresAt,
                    DateTime.Today))
                throw new ChangeOrderException(
                    "انتهت صلاحية هذا المقترح فلا يُعتمد؛ " +
                    "أعد إصداره برقم جديد وصلاحية جديدة.");
            if (string.IsNullOrWhiteSpace(signerName)
                || string.IsNullOrWhiteSpace(signerCapacity))
                throw new ChangeOrderException(
                    "اسم الموقّع وصفته (مالك/وكيل/ممثل) إلزاميان لتسجيل الاعتماد.");
            if (!ChangeOrderApprovalMethods.All.Contains(approvalMethod))
                throw new ChangeOrderException(
                    "طريقة الاعتماد: توقيع على الجهاز بحضور العميل " +
                    "أو توقيع ورقي ممسوح فقط — لا اعتماد عن بُعد.");
            if (evidenceBytes == null || evidenceBytes.Length == 0)
                throw new ChangeOrderException(
                    "لا اعتماد بلا دليل: صورة توقيع على الجهاز أو " +
                    "مسح التوقيع الورقي إلزامي، ولم يُسجَّل أي اعتماد.");
            string evidenceName = string.IsNullOrWhiteSpace(
                    evidenceFileName)
                ? (approvalMethod
                       == ChangeOrderApprovalMethods.DeviceSignature
                    ? "توقيع-العميل.png" : "مسح-توقيع-العميل.pdf")
                : evidenceFileName.Trim();
            (evidenceBytes, evidenceName) = PrepareEvidence(
                evidenceBytes, evidenceName, approvalMethod);

            const string denial =
                "من أنشأ أو أصدر المقترح لا يسجل اعتماد العميل " +
                "بنفسه. يسجله مسؤول أو مدير آخر، أو اعتماد " +
                "استثنائي بسبب إلزامي يُطبع «استثنائي» في " +
                "المستند والتدقيق.";
            const string otherApproverDenial =
                "من أنشأ أو أصدر المقترح لا يسجل اعتماد العميل " +
                "بنفسه: يوجد مسؤول أو مدير آخر نشط في حسابات " +
                "البرنامج، فليسجل هو الاعتماد. الاعتماد " +
                "الاستثنائي عند غياب معتمد آخر فقط.";
            bool hasOtherApprover =
                await SelfApprovalGuard.HasOtherApproverAsync(
                    _context.Users, actor.UserKey);
            bool exceptional = SelfApprovalGuard.Resolve(
                order.CreatedByUserKey, actor.UserKey,
                exceptionalApproval, exceptionalReason,
                hasOtherApprover, denial, otherApproverDenial,
                m => new ChangeOrderException(m));
            exceptional |= SelfApprovalGuard.Resolve(
                order.IssuedByUserKey, actor.UserKey,
                exceptionalApproval, exceptionalReason,
                hasOtherApprover, denial, otherApproverDenial,
                m => new ChangeOrderException(m));

            var lines = await LinesAsync(order.Id);
            string contentHash =
                ChangeOrderLogic.ContentHash(order, lines);
            var issued = await LatestEventAsync(
                order.Id, ChangeOrderEventTypes.Issued);
            if (issued?.ContentHash != null
                && !string.Equals(issued.ContentHash, contentHash,
                    StringComparison.OrdinalIgnoreCase))
                throw new ChangeOrderException(
                    "محتوى الأمر تغيّر عن بصمته وقت إصدار المقترح، " +
                    "فلا يُعتمد حتى يُراجع ويُعاد إصداره.");

            var (project, clientName, stageName) =
                await DocumentContextAsync(order);
            var approvalInfo = new ApprovalInfo(
                signerName.Trim(), signerCapacity.Trim(),
                approvalMethod, DateTime.Now, exceptional,
                exceptional ? exceptionalReason!.Trim() : null,
                actor.Username,
                ChangeOrderLogic.Sha256Hex(evidenceBytes));
            bool evidenceIsImage = IsImageName(evidenceName);
            byte[] pdf = RenderPdf(BuildDocument(
                order, lines, project, clientName, stageName,
                "معتمد من العميل قبل التنفيذ",
                approvalInfo,
                evidenceIsImage ? evidenceBytes : null,
                contentHash, officeName));

            var ev = NewEvent(order, actor,
                ChangeOrderEventTypes.Approved,
                ChangeOrderStates.Proposed, ChangeOrderStates.Approved,
                exceptional
                    ? "اعتماد استثنائي (اعتماد ذات): "
                      + exceptionalReason!.Trim()
                    : "اعتماد العميل قبل التنفيذ");
            ev.IsExceptionalApproval = exceptional;
            ev.SignerName = signerName.Trim();
            ev.SignerCapacity = signerCapacity.Trim();
            ev.ApprovalMethod = approvalMethod;
            ev.EvidenceBytes = evidenceBytes;
            ev.EvidenceFileName = evidenceName;
            ev.EvidenceHash = ChangeOrderLogic.Sha256Hex(evidenceBytes);
            ev.DocumentPdfBytes = pdf;
            ev.DocumentPdfHash = ChangeOrderLogic.Sha256Hex(pdf);
            ev.ContentHash = contentHash;
            _context.ChangeOrderEvents.Add(ev);

            order.State = ChangeOrderStates.Approved;
            order.SignerName = ev.SignerName;
            order.SignerCapacity = ev.SignerCapacity;
            order.ApprovalMethod = approvalMethod;
            order.ApprovedAtUtc = ev.OccurredAtUtc;
            order.ApprovalRecordedByUserKey = actor.UserKey;
            order.ApprovalRecordedByUsername = actor.Username;
            order.ApprovalWasExceptional = exceptional;
            order.ApprovedContentHash = contentHash;
            order.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return ev;
        }

        /// <summary>إغلاق بعد التنفيذ برابط/مرجع مستند تنفيذ صريح.</summary>
        public async Task CloseExecutedAsync(
            int orderId, string executionReference,
            ChangeOrderActor actor)
        {
            Require(actor, AppPermission.Edit);
            if (string.IsNullOrWhiteSpace(executionReference))
                throw new ChangeOrderException(
                    "إغلاق الأمر المنفذ يحتاج مرجع مستند التنفيذ " +
                    "(مستخلص/فاتورة/محضر) صراحة.");
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (derived.State != ChangeOrderStates.Approved)
                throw new ChangeOrderException(
                    "الإغلاق المنفذ لأمر معتمد فقط.");
            _context.ChangeOrderEvents.Add(NewEvent(order, actor,
                ChangeOrderEventTypes.ExecutedClosed,
                ChangeOrderStates.Approved,
                ChangeOrderStates.ExecutedClosed,
                "نُفّذ وأُغلق — مرجع التنفيذ: "
                + executionReference.Trim()));
            order.State = ChangeOrderStates.ExecutedClosed;
            order.ExecutionReference = executionReference.Trim();
            order.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        // ---------- تأكيد الأتعاب وتواريخ المرحلة والظهور ----------

        /// <summary>
        /// تأكيد أتعاب صريح لكل أمر معتمد: ينشئ الاستحقاق عبر
        /// SupervisionFeeAccrual القائم بنوع مصدر «أمر تغيير»
        /// ومرآة حساب العميل، بمن/متى في الحدث والتدقيق.
        /// مرة واحدة فقط؛ «لا أتعاب» تأكيد بلا استحقاق.
        /// </summary>
        public async Task<ChangeOrderEvent> ConfirmFeeAsync(
            int orderId, ChangeOrderActor actor)
        {
            Require(actor, AppPermission.ApproveChangeOrders);
            if (!actor.UserKey.HasValue)
                throw new ChangeOrderException(
                    "تأكيد الأتعاب يحتاج مستخدم جلسة معروفًا بمفتاحه.");
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (!ChangeOrderStates.CountsInAdjustedEstimate(
                    derived.State))
                throw new ChangeOrderException(
                    "تأكيد الأتعاب لأمر معتمد فقط؛ المقترح لا يستحق أتعابًا.");
            if (derived.FeeConfirmed || order.FeeConfirmedAtUtc.HasValue)
                throw new ChangeOrderException(
                    "أتعاب هذا الأمر مؤكدة من قبل؛ لا استحقاق ثانٍ.");
            var lines = await LinesAsync(order.Id);
            var totals = ChangeOrderLogic.Totals(lines);
            decimal? fee = ChangeOrderLogic.FeeAmount(
                order.FeeKind, order.FeePercentage,
                order.FeeFixedAmount, totals.Net);
            if (!fee.HasValue)
                throw new ChangeOrderException(
                    "أثر أتعاب هذا الأمر غير محسوم؛ احسمه في أمر " +
                    "جديد قبل التأكيد.");

            SupervisionFeeAccrual? accrual = null;
            if (fee.Value != 0m)
            {
                bool already = await _context.SupervisionFeeAccruals
                    .AnyAsync(a =>
                        a.SourceType
                            == SupervisionAccrualSource.ChangeOrder
                        && a.SourceId == order.Id);
                if (already)
                    throw new ChangeOrderException(
                        "يوجد استحقاق أتعاب لهذا الأمر أصلًا؛ لا ازدواج.");
                var project = await _context.SiteProjects
                    .FirstOrDefaultAsync(p => p.Id == order.ProjectId)
                    ?? throw new ChangeOrderException("المشروع غير موجود.");
                if (!project.SupervisionContractId.HasValue)
                    throw new ChangeOrderException(
                        "المشروع بلا عقد إشراف مرتبط، فلا يُنشأ " +
                        "استحقاق أتعاب؛ اربط العقد أولًا.");
                var contract = await _context
                    .ProfessionalSupervisionContracts
                    .FirstOrDefaultAsync(c =>
                        c.ID == project.SupervisionContractId.Value)
                    ?? throw new ChangeOrderException(
                        "عقد إشراف المشروع غير موجود.");
                if (contract.EffectiveKind
                        == SupervisionContractKind.Service)
                    throw new ChangeOrderException(
                        "عقد إشراف المشروع عقد خدمة بمبلغ متفق عليه، " +
                        "فلا يُنشأ استحقاق أتعاب أمر تغيير فوقه؛ " +
                        "عدّل مبلغ الخدمة المتفق عليه في العقد نفسه " +
                        "أو اربط المشروع بعقد نسبة/مبلغ ثابت.");
                if (contract.ClientId != project.ClientId)
                    throw new ChangeOrderException(
                        "عقد إشراف المشروع لا يخص عميل المشروع — " +
                        "راجع ربط العقد قبل تأكيد الأتعاب.");
                accrual = new SupervisionFeeAccrual
                {
                    SupervisionContractId = contract.ID,
                    SiteProjectId = project.Id,
                    StageId = order.StageId,
                    SourceType = SupervisionAccrualSource.ChangeOrder,
                    SourceId = order.Id,
                    Amount = fee.Value,
                    BasisAmount = totals.Net,
                    AppliedPercentage =
                        order.FeeKind
                            == ChangeOrderFeeKinds.Percentage
                            ? order.FeePercentage : null,
                    CreatedAt = DateTime.Now,
                    CreatedByUser = actor.Username,
                    Note = $"أتعاب أمر تغيير CO-{order.Number:000} " +
                           $"«{order.Title}» بتأكيد صريح من " +
                           $"{actor.Username ?? "المستخدم"}",
                    UpdatedAtUtc = DateTime.UtcNow
                };
                _context.SupervisionFeeAccruals.Add(accrual);
                string? clientName = await _context.Clients
                    .Where(c => c.ID == project.ClientId)
                    .Select(c => c.OwnerName).FirstOrDefaultAsync();
                _context.Transactions.Add(new Transaction
                {
                    PaymentCode = $"CO-{order.Id}",
                    Item = $"أتعاب أمر تغيير CO-{order.Number:000} " +
                           $"«{order.Title}»",
                    Amount = fee.Value,
                    Date = DateTime.Today,
                    Notes = $"أساس الأتعاب: صافي أمر التغيير " +
                            $"{totals.Net:N2} ج.م، {order.FeeKind}" +
                            (order.FeePercentage.HasValue
                                ? $" {order.FeePercentage.Value:0.####}%"
                                : string.Empty) +
                            $". تأكيد صريح من {actor.Username} " +
                            "— لا استحقاق تلقائي من الاعتماد وحده.",
                    Type = TransactionType.SupervisionFeeAccrual,
                    FromAccount = string.IsNullOrWhiteSpace(clientName)
                        ? "العميل" : clientName,
                    ToAccount = "أتعاب إشراف",
                    Operation = "استحقاق أتعاب أمر تغيير",
                    ClientId = project.ClientId,
                    ChangeOrderId = order.Id,
                    PaymentStatus = "Unpaid",
                    UpdatedAtUtc = DateTime.UtcNow
                });
            }

            order.FeeConfirmedAtUtc = DateTime.UtcNow;
            order.FeeConfirmedByUserKey = actor.UserKey;
            order.FeeConfirmedByUsername = actor.Username;
            order.UpdatedAtUtc = DateTime.UtcNow;

            // الاستحقاق والمرآة والحدث والذاكرة في معاملة واحدة
            await using var tx = _context.Database.IsRelational()
                ? await _context.Database.BeginTransactionAsync()
                : null;
            try
            {
                await _context.SaveChangesAsync();
                var ev = NewEvent(order, actor,
                    ChangeOrderEventTypes.FeeAccrualConfirmed,
                    derived.State, derived.State,
                    fee.Value == 0m
                        ? "تأكيد صريح: لا أتعاب على هذا الأمر"
                        : $"تأكيد أتعاب صريح بمبلغ {fee.Value:N2} ج.م " +
                          "وإنشاء استحقاقها ومرآتها");
                ev.FeeAccrualId = accrual?.Id;
                ev.FeeAmount = fee.Value;
                _context.ChangeOrderEvents.Add(ev);
                await _context.SaveChangesAsync();
                if (tx != null) await tx.CommitAsync();
                return ev;
            }
            catch
            {
                if (tx != null) await tx.RollbackAsync();
                throw;
            }
        }

        /// <summary>
        /// اقتراح تعديل تواريخ المرحلة بمقدار أثر مدة الأمر
        /// المعتمد — لا يطبق إلا بتأكيد صريح هنا، ومرة واحدة
        /// لكل أمر حتى لا تتضاعف الإزاحة.
        /// </summary>
        public async Task AdjustStageDatesAsync(
            int orderId, ChangeOrderActor actor)
        {
            Require(actor, AppPermission.Edit);
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (!ChangeOrderStates.CountsInAdjustedEstimate(
                    derived.State))
                throw new ChangeOrderException(
                    "تعديل تواريخ المرحلة من أمر معتمد فقط.");
            if (!order.StageId.HasValue)
                throw new ChangeOrderException(
                    "هذا الأمر غير مرتبط بمرحلة، فلا تواريخ تُعدَّل منه.");
            if (!order.DurationEffectDays.HasValue
                || order.DurationEffectDays.Value == 0)
                throw new ChangeOrderException(
                    "أثر مدة هذا الأمر صفر صريح، فلا تعديل تواريخ.");
            bool already = await _context.ChangeOrderEvents.AnyAsync(
                e => e.ChangeOrderId == order.Id
                     && e.EventType
                         == ChangeOrderEventTypes.StageDatesAdjusted);
            if (already)
                throw new ChangeOrderException(
                    "طُبّق تعديل تواريخ هذا الأمر من قبل؛ لا إزاحة ثانية.");
            var stage = await _context.SiteProjectStages
                .FirstOrDefaultAsync(s => s.Id == order.StageId.Value
                    && s.ProjectId == order.ProjectId)
                ?? throw new ChangeOrderException(
                    "مرحلة الأمر غير موجودة في المشروع.");
            if (!stage.PlannedEndDate.HasValue)
                throw new ChangeOrderException(
                    "المرحلة بلا تاريخ نهاية مخطط، فلا إزاحة تُقترح؛ " +
                    "حدّد تواريخها يدويًا.");
            var oldEnd = stage.PlannedEndDate.Value;
            var newEnd = oldEnd.AddDays(order.DurationEffectDays.Value);
            stage.PlannedEndDate = newEnd;
            if (stage.PlannedDurationDays.HasValue)
                stage.PlannedDurationDays =
                    stage.PlannedDurationDays.Value
                    + order.DurationEffectDays.Value;
            stage.LastUpdatedAt = DateTime.UtcNow;
            _context.ChangeOrderEvents.Add(NewEvent(order, actor,
                ChangeOrderEventTypes.StageDatesAdjusted,
                derived.State, derived.State,
                $"اقتراح مؤكد صراحة: نهاية مرحلة «{stage.StageName}» " +
                $"من {oldEnd:yyyy-MM-dd} إلى {newEnd:yyyy-MM-dd} " +
                $"({order.DurationEffectDays.Value:+#;-#;0} يوم)"));
            order.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        /// <summary>
        /// ظهور المعتمد في تقرير العميل باختيار لكل أمر؛
        /// التوقيع نفسه لا يدخل التقرير أبدًا بأي اختيار.
        /// </summary>
        public async Task SetClientReportVisibilityAsync(
            int orderId, bool visible, ChangeOrderActor actor)
        {
            Require(actor, AppPermission.Edit);
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (visible && !ChangeOrderStates
                    .CountsInAdjustedEstimate(derived.State))
                throw new ChangeOrderException(
                    "لا يظهر في تقرير العميل إلا أمر معتمد؛ " +
                    "المقترح والمرفوض لا يصلان للعميل من التقرير.");
            if (order.ShowInClientReport == visible)
                return;
            order.ShowInClientReport = visible;
            order.UpdatedAtUtc = DateTime.UtcNow;
            _context.ChangeOrderEvents.Add(NewEvent(order, actor,
                ChangeOrderEventTypes.ClientReportVisibilityChanged,
                derived.State, derived.State,
                visible
                    ? "يظهر في تقرير العميل باختيار صريح (بلا توقيع)"
                    : "لا يظهر في تقرير العميل"));
            await _context.SaveChangesAsync();
        }

        // ---------- قراءة ومصالحة وتصدير ----------

        public async Task<List<ChangeOrderListItem>> ListAsync(
            int projectId)
        {
            var orders = await _context.ChangeOrders
                .Where(o => o.ProjectId == projectId)
                .OrderBy(o => o.Number).ThenBy(o => o.CreatedAtUtc)
                .ThenBy(o => o.Id)
                .ToListAsync();
            return await BuildItemsAsync(orders);
        }

        public async Task<(ChangeOrderListItem Item,
            List<ChangeOrderLine> Lines,
            List<ChangeOrderEvent> Events)> GetAsync(int orderId)
        {
            var order = await LoadAsync(orderId);
            var items = await BuildItemsAsync(
                await _context.ChangeOrders
                    .Where(o => o.ProjectId == order.ProjectId)
                    .ToListAsync());
            var item = items.First(i => i.Order.Id == orderId);
            return (item, await LinesAsync(orderId),
                await EventsAsync(orderId));
        }

        public async Task<List<ChangeOrderEvent>> EventsAsync(
            int orderId) =>
            await _context.ChangeOrderEvents
                .Where(e => e.ChangeOrderId == orderId)
                .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.Id)
                .ToListAsync();

        /// <summary>
        /// صافي الأوامر المعتمدة لكل مرحلة (للتقديري المعدل):
        /// المعتمد والمنفذ المغلق فقط، بحالة مشتقة من الأحداث.
        /// </summary>
        public async Task<Dictionary<int, decimal>>
            ApprovedNetByStageAsync(int projectId)
        {
            var items = await ListAsync(projectId);
            return items
                .Where(i => i.Order.StageId.HasValue
                    && ChangeOrderStates.CountsInAdjustedEstimate(
                        i.Derived.State))
                .GroupBy(i => i.Order.StageId!.Value)
                .ToDictionary(g => g.Key,
                    g => g.Sum(i => i.Totals.Net));
        }

        /// <summary>
        /// تصدير مستند الأمر PDF: المعتمد من مجمّده وقت
        /// الاعتماد ببصمته، والمقترح من مجمّد إصداره،
        /// والمسودة توليد حي موسوم «مقترح غير معتمد».
        /// </summary>
        public async Task<string> ExportPdfAsync(
            int orderId, string destinationPath,
            ChangeOrderActor actor, string? officeName = null)
        {
            Require(actor, AppPermission.Export);
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            byte[] pdf;
            if (ChangeOrderStates.CountsInAdjustedEstimate(
                    derived.State))
            {
                if (derived.ApprovalEvent?.DocumentPdfBytes == null)
                    throw new ChangeOrderException(
                        "لا مستند معتمد مجمّد لهذا الأمر — لم يُصدَّر.");
                pdf = derived.ApprovalEvent.DocumentPdfBytes;
                if (!string.Equals(
                        ChangeOrderLogic.Sha256Hex(pdf),
                        derived.ApprovalEvent.DocumentPdfHash,
                        StringComparison.OrdinalIgnoreCase))
                    throw new ChangeOrderException(
                        "بصمة المستند المعتمد المجمّد لا تطابق محتواه — لم يُصدَّر.");
            }
            else if (derived.State == ChangeOrderStates.Proposed)
            {
                var issued = await LatestEventAsync(
                    order.Id, ChangeOrderEventTypes.Issued);
                if (issued?.DocumentPdfBytes == null)
                    throw new ChangeOrderException(
                        "لا مستند مجمّد لهذا المقترح؛ اسحبه لمسودة وأعد إصداره.");
                pdf = issued.DocumentPdfBytes;
                if (!string.Equals(
                        ChangeOrderLogic.Sha256Hex(pdf),
                        issued.DocumentPdfHash,
                        StringComparison.OrdinalIgnoreCase))
                    throw new ChangeOrderException(
                        "بصمة مستند المقترح المجمّد لا تطابق محتواه — لم يُصدَّر.");
            }
            else
            {
                var lines = await LinesAsync(order.Id);
                var (project, clientName, stageName) =
                    await DocumentContextAsync(order);
                pdf = RenderPdf(BuildDocument(
                    order, lines, project, clientName, stageName,
                    derived.State == ChangeOrderStates.Draft
                        ? "مسودة — مقترح غير معتمد"
                        : derived.State,
                    approval: null, signatureImage: null,
                    contentHash: ChangeOrderLogic.ContentHash(
                        order, lines),
                    officeName: officeName));
            }
            await File.WriteAllBytesAsync(destinationPath, pdf);
            return destinationPath;
        }

        /// <summary>تصدير بنود الأمر Excel من المستند نفسه (بلا توقيع).</summary>
        public async Task<string> ExportExcelAsync(
            int orderId, string destinationPath,
            ChangeOrderActor actor, string? officeName = null)
        {
            Require(actor, AppPermission.Export);
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            var lines = await LinesAsync(order.Id);
            if (derived.ApprovalEvent?.ContentHash is { } approvedHash
                && !string.Equals(
                    ChangeOrderLogic.ContentHash(order, lines),
                    approvedHash, StringComparison.OrdinalIgnoreCase))
                throw new ChangeOrderException(
                    "محتوى الأمر الحالي لا يطابق بصمة ما اعتُمد — " +
                    "رُفض التصدير حتى يُحسم الاختلاف.");
            var (project, clientName, stageName) =
                await DocumentContextAsync(order);
            var document = BuildDocument(
                order, lines, project, clientName, stageName,
                derived.State, approval: null, signatureImage: null,
                contentHash: order.ApprovedContentHash
                    ?? ChangeOrderLogic.ContentHash(order, lines),
                officeName: officeName);
            using var stream = File.Create(destinationPath);
            new ExcelReportWriter().Write(document, stream);
            return destinationPath;
        }

        /// <summary>
        /// بايتات PDF للطباعة/المعاينة: المقترح والمعتمد من
        /// المستند المجمّد حرفيًا بعد فحص بصمة المستند وبصمة
        /// المحتوى الحالي مقابل ما صدر/اعتُمد — أي تعذر فحص
        /// أو اختلاف يرفض برسالة، فلا تُطبع ورقة بمحتوى حي
        /// مختلف شايلة بصمة المعتمد (مراجعة سند البعدية).
        /// المسودة وحدها تُولَّد حية موسومة مسودة.
        /// </summary>
        public async Task<byte[]> GetPrintablePdfAsync(
            int orderId, ChangeOrderActor actor,
            string? officeName = null)
        {
            Require(actor, AppPermission.Print);
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (derived.State == ChangeOrderStates.Proposed
                || ChangeOrderStates.CountsInAdjustedEstimate(
                    derived.State))
            {
                // فحص السلامة الموحّد نفسه: أي مشكلة بصمة/
                // محتوى/دليل ترفض الطباعة، وتعارض الاعتمادين
                // تحذير ظاهر لا يمنع طباعة الحاكم الأول
                var issues = (await VerifyIntegrityAsync(orderId))
                    .Where(i => !i.StartsWith("اعتمادان متزامنان"))
                    .ToList();
                if (issues.Count > 0)
                    throw new ChangeOrderException(
                        "رُفضت الطباعة: " + string.Join(" ", issues));
                return derived.State == ChangeOrderStates.Proposed
                    ? (await LatestEventAsync(
                        order.Id, ChangeOrderEventTypes.Issued))!
                        .DocumentPdfBytes!
                    : derived.ApprovalEvent!.DocumentPdfBytes!;
            }
            var draftLines = await LinesAsync(order.Id);
            var (project, clientName, stageName) =
                await DocumentContextAsync(order);
            return RenderPdf(BuildDocument(
                order, draftLines, project, clientName, stageName,
                derived.State == ChangeOrderStates.Draft
                    ? "مسودة — مقترح غير معتمد"
                    : derived.State,
                approval: null, signatureImage: null,
                contentHash: ChangeOrderLogic.ContentHash(
                    order, draftLines),
                officeName: officeName));
        }

        /// <summary>
        /// مستند معاينة للمسودة فقط؛ المقترح/المعتمد يُطبع من
        /// PDF المجمّد عبر GetPrintablePdfAsync لا إعادة توليد.
        /// </summary>
        public async Task<ReportDocument> BuildPrintDocumentAsync(
            int orderId, ChangeOrderActor actor,
            string? officeName = null)
        {
            Require(actor, AppPermission.Print);
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (derived.State == ChangeOrderStates.Proposed
                || ChangeOrderStates.CountsInAdjustedEstimate(
                    derived.State))
                throw new ChangeOrderException(
                    "المقترح/المعتمد يُطبع من مستنده المجمّد فقط؛ " +
                    "استخدم مسار الطباعة المجمّدة.");
            var lines = await LinesAsync(order.Id);
            var (project, clientName, stageName) =
                await DocumentContextAsync(order);
            ApprovalInfo? approval = null;
            byte[]? signature = null;
            if (derived.ApprovalEvent is { } ev)
            {
                approval = new ApprovalInfo(
                    ev.SignerName ?? string.Empty,
                    ev.SignerCapacity ?? string.Empty,
                    ev.ApprovalMethod ?? string.Empty,
                    ev.OccurredAtUtc.ToLocalTime(),
                    ev.IsExceptionalApproval,
                    ev.IsExceptionalApproval ? ev.Reason : null,
                    ev.ActorUsername, ev.EvidenceHash);
                if (ev.EvidenceBytes != null
                    && IsImageName(ev.EvidenceFileName))
                    signature = ev.EvidenceBytes;
            }
            return BuildDocument(
                order, lines, project, clientName, stageName,
                derived.State, approval, signature,
                order.ApprovedContentHash
                    ?? ChangeOrderLogic.ContentHash(order, lines),
                officeName);
        }

        /// <summary>فحص سلامة: بصمات المحتوى والمستند والدليل.</summary>
        public async Task<List<string>> VerifyIntegrityAsync(int orderId)
        {
            var issues = new List<string>();
            var order = await LoadAsync(orderId);
            var derived = await DeriveAsync(order);
            if (derived.HasConflictingApprovals)
                issues.Add(
                    "اعتمادان متزامنان مسجلان — تعارض ظاهر يحتاج حسمًا مع العميل.");
            if (ChangeOrderStates.CountsInAdjustedEstimate(
                    derived.State)
                && derived.ApprovalEvent == null)
                issues.Add("لا حدث اعتماد لهذا الأمر المعتمد.");
            if (derived.State == ChangeOrderStates.Proposed)
            {
                var issued = await LatestEventAsync(
                    order.Id, ChangeOrderEventTypes.Issued);
                if (issued == null)
                    issues.Add("لا حدث إصدار لهذا المقترح.");
                else
                {
                    var lines = await LinesAsync(order.Id);
                    if (issued.ContentHash == null || !string.Equals(
                            ChangeOrderLogic.ContentHash(order, lines),
                            issued.ContentHash,
                            StringComparison.OrdinalIgnoreCase))
                        issues.Add(
                            "محتوى المقترح الحالي لا يطابق بصمة ما صدر.");
                    if (issued.DocumentPdfBytes == null
                        || !string.Equals(
                            ChangeOrderLogic.Sha256Hex(
                                issued.DocumentPdfBytes),
                            issued.DocumentPdfHash,
                            StringComparison.OrdinalIgnoreCase))
                        issues.Add(
                            "مستند المقترح المجمّد ناقص أو بصمته لا تطابق محتواه.");
                }
            }
            if (derived.ApprovalEvent is { } ev)
            {
                var lines = await LinesAsync(order.Id);
                if (ev.ContentHash == null || !string.Equals(
                        ChangeOrderLogic.ContentHash(order, lines),
                        ev.ContentHash,
                        StringComparison.OrdinalIgnoreCase))
                    issues.Add(
                        "محتوى الأمر الحالي لا يطابق بصمة ما اعتُمد — عبث أو تعديل بعد الاعتماد.");
                if (ev.DocumentPdfBytes == null
                    || !string.Equals(
                        ChangeOrderLogic.Sha256Hex(ev.DocumentPdfBytes),
                        ev.DocumentPdfHash,
                        StringComparison.OrdinalIgnoreCase))
                    issues.Add("المستند المعتمد المجمّد ناقص أو بصمته لا تطابق محتواه.");
                if (ev.EvidenceBytes == null
                    || ev.EvidenceBytes.Length == 0
                    || !string.Equals(
                        ChangeOrderLogic.Sha256Hex(ev.EvidenceBytes),
                        ev.EvidenceHash,
                        StringComparison.OrdinalIgnoreCase))
                    issues.Add("دليل توقيع الاعتماد ناقص أو بصمته لا تطابق محتواه.");
            }
            return issues;
        }

        // ---------- بناء المستند ----------

        private sealed record ApprovalInfo(
            string SignerName, string SignerCapacity, string Method,
            DateTime ApprovedAtLocal, bool Exceptional,
            string? ExceptionalReason, string? RecordedBy,
            string? EvidenceHash = null);

        private ReportDocument BuildDocument(
            ChangeOrder order, List<ChangeOrderLine> lines,
            SiteProject project, string? clientName, string? stageName,
            string stateLabel, ApprovalInfo? approval,
            byte[]? signatureImage, string contentHash,
            string? officeName)
        {
            var totals = ChangeOrderLogic.Totals(lines);
            decimal? fee = ChangeOrderLogic.FeeAmount(
                order.FeeKind, order.FeePercentage,
                order.FeeFixedAmount, totals.Net);
            var document = new ReportDocument
            {
                CompactPortrait = true,
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    Title = $"أمر تغيير CO-{order.Number:000}",
                    EntityName = project.ProjectName,
                    EntityCode = project.ProjectCode,
                    PeriodText = stateLabel,
                    IssuedAt = DateTime.Now,
                    AppliedFilters = new List<string>
                    {
                        "أمر تغيير قبل التنفيذ: سعر ومدة وأتعاب باعتماد العميل",
                        $"بصمة المحتوى: {contentHash[..Math.Min(16, contentHash.Length)]}…"
                    }
                }
            };
            var metrics = new List<SummaryMetric>
            {
                new("العميل", ReportValue.FromText(clientName ?? "—")),
                new("العنوان", ReportValue.FromText(order.Title)),
                new("سبب التغيير", ReportValue.FromText(
                    order.ReasonCategory
                    + (string.IsNullOrWhiteSpace(order.ReasonDetails)
                        ? string.Empty : " — " + order.ReasonDetails))),
                new("المرحلة", ReportValue.FromText(stageName ?? "المشروع كله")),
                new("من يتحمل القيمة", ReportValue.FromText(order.Payer)),
                new("إجمالي الإضافات", ReportValue.FromMoney(totals.Additions)),
                new("إجمالي الخصومات", ReportValue.FromMoney(totals.Deductions)),
                new("صافي قيمة التغيير", ReportValue.FromMoney(totals.Net),
                    SummaryEmphasis.Total),
                new("أثر المدة", ReportValue.FromText(
                    order.DurationEffectDays.HasValue
                        ? order.DurationEffectDays.Value == 0
                            ? "لا أثر على المدة (صفر صريح)"
                            : $"{order.DurationEffectDays.Value:+#;-#;0} يوم"
                        : "غير محسوم")),
                new("أتعاب المكتب", ReportValue.FromText(
                    order.FeeKind == ChangeOrderFeeKinds.None
                        ? "لا أتعاب"
                        : fee.HasValue
                            ? $"{fee.Value:N2} ج.م ({order.FeeKind}" +
                              (order.FeePercentage.HasValue
                                  ? $" {order.FeePercentage.Value:0.####}%"
                                  : string.Empty) + ")"
                            : "غير محسومة"))
            };
            if (!string.IsNullOrWhiteSpace(order.DrawingReference))
                metrics.Add(new SummaryMetric("مرجع الرسمة",
                    ReportValue.FromText(order.DrawingReference)));
            if (order.ProposalExpiresAt.HasValue)
                metrics.Add(new SummaryMetric("صلاحية المقترح حتى",
                    ReportValue.FromDate(order.ProposalExpiresAt.Value)));
            document.Sections.Add(new SummarySection
            {
                Title = "بيانات أمر التغيير",
                Metrics = metrics
            });
            document.Sections.Add(new TextSection
            {
                Title = "وصف التغيير",
                Paragraphs = new List<string> { order.Description }
            });

            var table = new TableSection
            {
                Title = "بنود التغيير المسعّرة",
                EmptyText = "لا بنود بعد.",
                Columns = new List<ReportColumn>
                {
                    new("desc", "البيان", ReportValueKind.Text, 40),
                    new("kind", "النوع", ReportValueKind.Text, 10,
                        ReportAlignment.Center),
                    new("unit", "الوحدة", ReportValueKind.Text, 10,
                        ReportAlignment.Center),
                    new("qty", "الكمية", ReportValueKind.Quantity, 12,
                        ReportAlignment.Center),
                    new("price", "سعر الوحدة", ReportValueKind.Money, 14),
                    new("amount", "القيمة", ReportValueKind.Money, 14),
                    new("source", "مصدر السعر", ReportValueKind.Text, 24)
                }
            };
            foreach (var line in lines)
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(line.Description),
                    ReportValue.FromText(line.LineKind),
                    ReportValue.FromText(line.Unit ?? "—"),
                    ReportValue.FromQuantity(line.Quantity),
                    ReportValue.FromMoney(line.UnitPrice),
                    ReportValue.FromMoney(
                        ChangeOrderLogic.LineAmount(line)),
                    ReportValue.FromText(line.PriceSource ?? "—")));
            document.Sections.Add(table);

            var paragraphs = new List<string>();
            if (!string.IsNullOrWhiteSpace(order.TermsText))
                paragraphs.Add("شروط: " + order.TermsText);
            paragraphs.Add(
                "لا يبدأ تنفيذ هذا التغيير قبل اعتماد العميل كتابةً " +
                "على السعر وأثر المدة والأتعاب أعلاه.");
            if (approval != null)
            {
                paragraphs.Add(
                    $"اعتمد العميل: {approval.SignerName} " +
                    $"({approval.SignerCapacity}) — {approval.Method} — " +
                    $"{approval.ApprovedAtLocal:yyyy-MM-dd HH:mm}" +
                    (string.IsNullOrWhiteSpace(approval.RecordedBy)
                        ? string.Empty
                        : $" — سجّل الاعتماد: {approval.RecordedBy}"));
                if (approval.Exceptional)
                    paragraphs.Add(
                        "⚠ اعتماد استثنائي (سجّله منشئ/مصدر المقترح " +
                        "نفسه): " + (approval.ExceptionalReason ?? string.Empty));
                if (!string.IsNullOrWhiteSpace(approval.EvidenceHash))
                    paragraphs.Add(
                        "بصمة دليل الاعتماد (SHA-256، مختصرة): " +
                        approval.EvidenceHash[
                            ..Math.Min(16,
                                approval.EvidenceHash.Length)] +
                        "…");
                paragraphs.Add(
                    "توقيع بسيط موثّق بالدليل المرفق وبصمة المحتوى، " +
                    "ولا يدّعي البرنامج حجية توقيع إلكتروني معتمد بشهادة.");
            }
            else
            {
                paragraphs.Add(
                    "توقيع العميل: ______________________    " +
                    "الصفة: ______________________    " +
                    "التاريخ: ____________");
                paragraphs.Add(
                    "توقيع المكتب: ______________________    " +
                    "التاريخ: ____________");
            }
            document.Sections.Add(new TextSection
            {
                Title = approval != null ? "اعتماد العميل" : "الاعتماد",
                Paragraphs = paragraphs
            });
            if (signatureImage is { Length: > 0 })
                document.Sections.Add(new ImageSection
                {
                    Title = "توقيع العميل على الجهاز",
                    PngBytes = signatureImage,
                    Caption = "صورة التوقيع كما رُسمت وقت الاعتماد، " +
                              "محفوظة ببصمتها داخل البرنامج.",
                    MaxHeightPt = 140
                });
            return document;
        }

        private static byte[] RenderPdf(ReportDocument document)
        {
            byte[] pdf;
            using (var stream = new MemoryStream())
            {
                new PdfReportWriter().Write(document, stream);
                pdf = stream.ToArray();
            }
            if (pdf.Length > MaxStoredBytes)
                throw new ChangeOrderException(
                    "حجم مستند أمر التغيير أكبر من سقف 5 ميجابايت " +
                    "للحفظ داخل القاعدة والمزامنة — لم يُحفظ.");
            return pdf;
        }

        // ---------- مساعدات ----------

        private async Task<List<ChangeOrderListItem>> BuildItemsAsync(
            List<ChangeOrder> orders)
        {
            if (orders.Count == 0)
                return new List<ChangeOrderListItem>();
            var display = DisplayNumbers.For(
                orders, o => o.Id, o => (int?)o.Number,
                o => o.CreatedAtUtc, "CO");
            var ids = orders.Select(o => o.Id).ToList();
            var events = await _context.ChangeOrderEvents
                .Where(e => ids.Contains(e.ChangeOrderId)).ToListAsync();
            var lines = await _context.ChangeOrderLines
                .Where(l => ids.Contains(l.ChangeOrderId)).ToListAsync();
            var stageIds = orders
                .Where(o => o.StageId.HasValue)
                .Select(o => o.StageId!.Value).Distinct().ToList();
            var feeConfirmCounts = events
                .Where(e => e.EventType
                    == ChangeOrderEventTypes.FeeAccrualConfirmed)
                .GroupBy(e => e.ChangeOrderId)
                .ToDictionary(g => g.Key, g => g.Count());
            var stageNames = stageIds.Count == 0
                ? new Dictionary<int, string>()
                : await _context.SiteProjectStages
                    .Where(s => stageIds.Contains(s.Id))
                    .ToDictionaryAsync(s => s.Id, s => s.StageName);

            var items = new List<ChangeOrderListItem>();
            bool cacheDirty = false;
            foreach (var order in orders)
            {
                var derived = ChangeOrderLogic.Derive(
                    events.Where(e => e.ChangeOrderId == order.Id),
                    order.State);
                // مصالحة ذاكرة العرض من الأحداث بعد دمج جهازين
                if (order.State != derived.State)
                {
                    order.State = derived.State;
                    cacheDirty = true;
                }
                if (derived.ApprovalEvent is { } approval
                    && order.ApprovedAtUtc == null)
                {
                    order.SignerName = approval.SignerName;
                    order.SignerCapacity = approval.SignerCapacity;
                    order.ApprovalMethod = approval.ApprovalMethod;
                    order.ApprovedAtUtc = approval.OccurredAtUtc;
                    order.ApprovalRecordedByUserKey =
                        approval.ActorUserKey;
                    order.ApprovalRecordedByUsername =
                        approval.ActorUsername;
                    order.ApprovalWasExceptional =
                        approval.IsExceptionalApproval;
                    order.ApprovedContentHash = approval.ContentHash;
                    cacheDirty = true;
                }
                items.Add(new ChangeOrderListItem
                {
                    Order = order,
                    Derived = derived,
                    Totals = ChangeOrderLogic.Totals(
                        lines.Where(l => l.ChangeOrderId == order.Id)),
                    StageName = order.StageId.HasValue
                        && stageNames.TryGetValue(
                            order.StageId.Value, out var name)
                        ? name : null,
                    DisplayNumber = display.TryGetValue(
                        order.Id, out var d) ? d.Display : string.Empty,
                    IsDuplicateNumber = display.TryGetValue(
                        order.Id, out var d2) && d2.Duplicate,
                    HasDuplicateFeeConfirmation =
                        feeConfirmCounts.GetValueOrDefault(order.Id) > 1
                });
            }
            if (cacheDirty
                && (!PermissionService.CurrentRole.HasValue
                    || PermissionService.CanCurrentUser(
                        AppPermission.Edit)))
            {
                try { await _context.SaveChangesAsync(); }
                catch { /* القراءة لا تفشل لمصالحة ذاكرة */ }
            }
            return items;
        }

        private async Task<(SiteProject Project, string? ClientName,
            string? StageName)> DocumentContextAsync(ChangeOrder order)
        {
            var project = await _context.SiteProjects
                .FirstOrDefaultAsync(p => p.Id == order.ProjectId)
                ?? throw new ChangeOrderException("المشروع غير موجود.");
            string? clientName = await _context.Clients
                .Where(c => c.ID == project.ClientId)
                .Select(c => c.OwnerName).FirstOrDefaultAsync();
            string? stageName = order.StageId.HasValue
                ? await _context.SiteProjectStages
                    .Where(s => s.Id == order.StageId.Value)
                    .Select(s => s.StageName).FirstOrDefaultAsync()
                : null;
            return (project, clientName, stageName);
        }

        private async Task<ChangeOrder> LoadAsync(int orderId) =>
            await _context.ChangeOrders
                .FirstOrDefaultAsync(o => o.Id == orderId)
                ?? throw new ChangeOrderException("أمر التغيير غير موجود.");

        private async Task<List<ChangeOrderLine>> LinesAsync(int orderId) =>
            await _context.ChangeOrderLines
                .Where(l => l.ChangeOrderId == orderId)
                .OrderBy(l => l.SortOrder).ThenBy(l => l.Id)
                .ToListAsync();

        private async Task<DerivedChangeOrderState> DeriveAsync(
            ChangeOrder order) =>
            ChangeOrderLogic.Derive(
                await _context.ChangeOrderEvents
                    .Where(e => e.ChangeOrderId == order.Id)
                    .ToListAsync(),
                order.State);

        private async Task<ChangeOrderEvent?> LatestEventAsync(
            int orderId, string eventType) =>
            await _context.ChangeOrderEvents
                .Where(e => e.ChangeOrderId == orderId
                            && e.EventType == eventType)
                .OrderByDescending(e => e.OccurredAtUtc)
                .ThenByDescending(e => e.Id)
                .FirstOrDefaultAsync();

        private void AddLines(
            ChangeOrder order, List<ChangeOrderLineInput> inputs)
        {
            int sort = 0;
            foreach (var input in inputs)
                _context.ChangeOrderLines.Add(new ChangeOrderLine
                {
                    ChangeOrder = order,
                    SortOrder = sort++,
                    Description = input.Description.Trim(),
                    Unit = TrimOrNull(input.Unit),
                    Quantity = input.Quantity,
                    UnitPrice = input.UnitPrice,
                    LineKind = input.LineKind,
                    PriceSource = TrimOrNull(input.PriceSource),
                    UpdatedAtUtc = DateTime.UtcNow
                });
        }

        private static ChangeOrderEvent NewEvent(
            ChangeOrder order, ChangeOrderActor actor, string type,
            string? from, string? to, string? reason) => new()
            {
                ChangeOrder = order,
                ProjectId = order.ProjectId,
                EventType = type,
                FromState = from,
                ToState = to,
                OccurredAtUtc = DateTime.UtcNow,
                ActorUserKey = actor.UserKey,
                ActorUsername = actor.Username,
                ActorRole = actor.Role?.ToString(),
                Reason = reason,
                MachineName = Environment.MachineName
            };

        private static void Require(
            ChangeOrderActor actor, AppPermission permission)
        {
            if (actor.Role.HasValue
                && !PermissionService.Can(actor.Role, permission))
                throw new PermissionDeniedException(permission,
                    PermissionService.DeniedMessage(
                        actor.Role, permission));
            if (!actor.Role.HasValue
                && permission == AppPermission.ApproveChangeOrders)
                throw new PermissionDeniedException(permission,
                    PermissionService.DeniedMessage(null, permission));
            // خطة 4 مهمة 39: أمر التغيير سجل مديول المواقع
            // بسياسة صلاحية السجل فوق صلاحية الفاعل القائمة.
            RecordAccessGate.RequireForActor(
                ShellRoutes.Sites, "change-order", "record",
                permission, actor.UserKey, actor.Username,
                actor.Role);
        }

        private static void ValidateInput(ChangeOrderInput input)
        {
            if (string.IsNullOrWhiteSpace(input.Title))
                throw new ChangeOrderException("عنوان أمر التغيير مطلوب.");
            if (string.IsNullOrWhiteSpace(input.Description))
                throw new ChangeOrderException(
                    "وصف ما تغيّر مطلوب حتى يراه العميل قبل الاعتماد.");
            if (!ChangeOrderReasons.All.Contains(input.ReasonCategory))
                throw new ChangeOrderException("سبب التغيير غير معروف.");
            if (!ChangeOrderPayers.All.Contains(input.Payer))
                throw new ChangeOrderException("من يتحمل القيمة غير معروف.");
            if (!ChangeOrderFeeKinds.All.Contains(input.FeeKind))
                throw new ChangeOrderException("أثر الأتعاب غير معروف.");
            foreach (var line in input.Lines)
            {
                if (string.IsNullOrWhiteSpace(line.Description))
                    throw new ChangeOrderException("بيان كل بند مطلوب.");
                if (line.LineKind is not (ChangeOrderLogic.Addition
                        or ChangeOrderLogic.Deduction))
                    throw new ChangeOrderException(
                        "نوع البند إضافة أو خصم فقط.");
                if (line.Quantity <= 0m)
                    throw new ChangeOrderException(
                        $"كمية بند «{line.Description}» يجب أن تكون موجبة.");
                if (line.UnitPrice < 0m)
                    throw new ChangeOrderException(
                        $"سعر بند «{line.Description}» لا يكون سالبًا؛ " +
                        "الخصم بنوع البند لا بإشارة السعر.");
            }
        }

        private static void ValidateCompleteForIssue(
            ChangeOrder order, List<ChangeOrderLine> lines)
        {
            if (lines.Count == 0)
                throw new ChangeOrderException(
                    "لا يُصدَر مقترح بلا بنود مسعّرة.");
            var noSource = lines.FirstOrDefault(
                l => string.IsNullOrWhiteSpace(l.PriceSource));
            if (noSource != null)
                throw new ChangeOrderException(
                    $"مصدر سعر بند «{noSource.Description}» مطلوب " +
                    "قبل الإصدار (سعر عقد/عرض مقاول/سوق بتاريخه).");
            if (!order.DurationEffectDays.HasValue)
                throw new ChangeOrderException(
                    "أثر المدة صريح قبل الإصدار ولو صفرًا — " +
                    "اتفاق صامت عن المدة يُقرأ تنازلًا عنها.");
            switch (order.FeeKind)
            {
                case ChangeOrderFeeKinds.Undecided:
                    throw new ChangeOrderException(
                        "أثر أتعاب المكتب يُحسم قبل الإصدار: نسبة أو " +
                        "مبلغ ثابت أو «لا أتعاب» صراحة.");
                case ChangeOrderFeeKinds.Percentage
                    when !order.FeePercentage.HasValue
                         || order.FeePercentage.Value < 0m:
                    throw new ChangeOrderException(
                        "نسبة الأتعاب مطلوبة وغير سالبة قبل الإصدار.");
                case ChangeOrderFeeKinds.FixedAmount
                    when !order.FeeFixedAmount.HasValue:
                    throw new ChangeOrderException(
                        "مبلغ الأتعاب الثابت مطلوب قبل الإصدار.");
            }
        }

        private async Task ValidateReferencesAsync(
            ChangeOrderInput input)
        {
            if (!await _context.SiteProjects
                    .AnyAsync(p => p.Id == input.ProjectId))
                throw new ChangeOrderException("المشروع غير موجود.");
            if (input.StageId.HasValue
                && !await _context.SiteProjectStages.AnyAsync(
                    s => s.Id == input.StageId.Value
                         && s.ProjectId == input.ProjectId))
                throw new ChangeOrderException(
                    "المرحلة المختارة ليست تابعة لهذا المشروع.");
            if (input.SourceSnagNoteId.HasValue
                && !await _context.SiteNotes.AnyAsync(
                    n => n.Id == input.SourceSnagNoteId.Value
                         && n.ProjectId == input.ProjectId && n.IsSnag))
                throw new ChangeOrderException(
                    "بند التسليم المصدر ليس تابعًا لهذا المشروع.");
            if (input.DrawingAttachmentId.HasValue
                && !await _context.SiteAttachments.AnyAsync(
                    a => a.Id == input.DrawingAttachmentId.Value
                         && a.ProjectId == input.ProjectId))
                throw new ChangeOrderException(
                    "مرفق الرسمة ليس تابعًا لهذا المشروع.");
        }

        private static (byte[] Bytes, string Name) PrepareEvidence(
            byte[] bytes, string name, string method)
        {
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (method == ChangeOrderApprovalMethods.DeviceSignature)
            {
                if (ext is not (".png" or ".jpg" or ".jpeg"))
                    throw new ChangeOrderException(
                        "توقيع الجهاز صورة PNG/JPG فقط.");
            }
            else if (ext is not (".pdf" or ".jpg" or ".jpeg" or ".png"))
            {
                throw new ChangeOrderException(
                    "مسح التوقيع الورقي يقبل PDF أو صورة JPG/PNG فقط.");
            }
            if (ext == ".pdf")
            {
                if (bytes.Length > MaxStoredBytes)
                    throw new ChangeOrderException(
                        "مسح التوقيع PDF أكبر من 5 ميجابايت؛ صغّره " +
                        "قبل الحفظ داخل القاعدة.");
                return (bytes, name);
            }
            byte[]? shrunk = EmployeeAttachmentService
                .CreateThumbnailBytes(bytes, 1600);
            if (shrunk == null || shrunk.Length == 0)
                throw new ChangeOrderException(
                    "تعذر قراءة صورة دليل الاعتماد؛ اختر PNG/JPG صحيحة.");
            if (shrunk.Length < bytes.Length)
                return (shrunk, Path.ChangeExtension(name, ".jpg"));
            if (bytes.Length > MaxStoredBytes)
                throw new ChangeOrderException(
                    "صورة دليل الاعتماد أكبر من 5 ميجابايت بعد التصغير.");
            return (bytes, name);
        }

        private static bool IsImageName(string? name)
        {
            string ext = Path.GetExtension(name ?? string.Empty)
                .ToLowerInvariant();
            return ext is ".png" or ".jpg" or ".jpeg";
        }

        private static string? TrimOrNull(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
