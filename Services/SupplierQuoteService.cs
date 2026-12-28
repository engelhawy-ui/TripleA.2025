using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    public sealed record SupplierQuoteRequestInput(
        string ItemName,
        string? Specification,
        decimal Quantity,
        string Unit,
        DateTime? NeededByDate,
        int? SiteProjectId,
        int? ClientId,
        string? Notes);

    public sealed record SupplierQuoteLineInput(
        string Description, string Unit, decimal Quantity,
        decimal UnitPrice);

    public sealed record SupplierQuoteInput(
        int SupplierId,
        DateTime QuoteDate,
        string? SupplierQuoteNumber,
        DateTime? ValidUntil,
        decimal? TransportAmount,
        string TaxBasis,
        decimal? TaxAmount,
        decimal? DiscountAmount,
        int? DeliveryDays,
        string? PaymentTerms,
        string? FileReference,
        string? Notes,
        IReadOnlyList<SupplierQuoteLineInput> Lines);

    /// <summary>
    /// خدمة مقارنة عروض الموردين (بند 13): عرض الأسعار
    /// بصلاحية السجلات المالية، والإدخال بالإنشاء/التعديل،
    /// واعتماد الاختيار بصلاحية ApproveSupplierQuotes
    /// (مسؤول ومدير فقط) مع سبب إلزامي وقيد حدث إلحاقي.
    /// منع اعتماد الذات: من أنشأ الطلب أو أدخل العرض
    /// المختار لا يعتمد بنفسه إلا عند غياب معتمد آخر —
    /// والغياب يتحقق منه النظام من حسابات المسؤول/المدير
    /// النشطة لا ادعاء المستخدم (شرط سند الحارس) — وبسبب
    /// مكتوب ويظهر «اعتماد ذاتي». لا قيد مالي ولا فاتورة
    /// ولا قراءة دفتر أسعار في أي مسار هنا.
    /// </summary>
    public sealed class SupplierQuoteService
    {
        private readonly AppDbContext _context;

        public SupplierQuoteService(AppDbContext context) =>
            _context = context;

        public List<SupplierQuoteRequest> ListRequests(OfficeActor actor)
        {
            Require(actor, AppPermission.ViewFinancialRecords);
            return _context.SupplierQuoteRequests.AsNoTracking()
                .OrderBy(r => r.State != SupplierQuoteRequestStates.Open)
                .ThenByDescending(r => r.CreatedAtUtc)
                .ToList();
        }

        public SupplierQuoteRequest CreateRequest(
            OfficeActor actor, SupplierQuoteRequestInput input)
        {
            RequireSession(actor);
            ValidateRequest(input);
            Require(actor, AppPermission.Create);
            var request = new SupplierQuoteRequest
            {
                ItemName = input.ItemName.Trim(),
                Specification = TrimOrNull(input.Specification),
                Quantity = input.Quantity,
                Unit = input.Unit.Trim(),
                NeededByDate = input.NeededByDate?.Date,
                SiteProjectId = input.SiteProjectId,
                ClientId = input.ClientId,
                Notes = TrimOrNull(input.Notes),
                State = SupplierQuoteRequestStates.Open,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username
            };
            _context.SupplierQuoteRequests.Add(request);
            _context.SaveChanges();
            AddEvent(request, null,
                SupplierQuoteEventTypes.RequestCreated, actor, null, false);
            _context.SaveChanges();
            return request;
        }

        /// <summary>عروض طلب بسطورها وأسماء مورديها للمقارنة والعرض.</summary>
        public List<(SupplierQuote Quote, string SupplierName,
            IReadOnlyList<SupplierQuoteLine> Lines)> LoadOffers(
            OfficeActor actor, int requestId)
        {
            Require(actor, AppPermission.ViewFinancialRecords);
            var quotes = _context.SupplierQuotes.AsNoTracking()
                .Where(q => q.RequestId == requestId)
                .OrderBy(q => q.QuoteDate).ThenBy(q => q.Id)
                .ToList();
            var quoteIds = quotes.Select(q => q.Id).ToList();
            var lines = _context.SupplierQuoteLines.AsNoTracking()
                .Where(l => quoteIds.Contains(l.QuoteId))
                .OrderBy(l => l.SortOrder).ThenBy(l => l.Id)
                .ToList();
            var supplierNames = _context.SuppliersOrContractors
                .AsNoTracking()
                .Select(s => new { s.ID, s.Name }).ToList()
                .ToDictionary(s => s.ID, s => s.Name);
            return quotes.Select(q => (
                q,
                supplierNames.TryGetValue(q.SupplierId, out var name)
                    ? name : "مورد",
                (IReadOnlyList<SupplierQuoteLine>)lines
                    .Where(l => l.QuoteId == q.Id).ToList()))
                .ToList();
        }

        public List<SupplierQuoteComparison> Compare(
            OfficeActor actor, int requestId, DateTime today)
        {
            var request = LoadRequest(requestId);
            return SupplierQuoteLogic.Compare(
                request, LoadOffers(actor, requestId), today);
        }

        public SupplierQuote AddQuote(
            OfficeActor actor, int requestId, SupplierQuoteInput input)
        {
            RequireSession(actor);
            ValidateQuote(input);
            Require(actor, AppPermission.Create);
            var request = LoadRequest(requestId);
            RequireOpen(request, "إضافة عرض");
            var quote = new SupplierQuote
            {
                RequestId = requestId,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username
            };
            Apply(quote, input, actor);
            _context.SupplierQuotes.Add(quote);
            _context.SaveChanges();
            AddLines(quote, input.Lines);
            AddEvent(request, quote.Id,
                SupplierQuoteEventTypes.QuoteAdded, actor, null, false);
            _context.SaveChanges();
            return quote;
        }

        /// <summary>
        /// تعديل عرض قبل قرار المقارنة؛ بعد الاعتماد مقفل
        /// (شرط سند) والتغيير إصدار جديد في طلب جديد أو
        /// إعادة فتح موثقة قبل أي تعديل.
        /// </summary>
        public SupplierQuote EditQuote(
            OfficeActor actor, int quoteId, SupplierQuoteInput input)
        {
            RequireSession(actor);
            ValidateQuote(input);
            Require(actor, AppPermission.Edit);
            var quote = LoadQuote(quoteId);
            var request = LoadRequest(quote.RequestId);
            RequireOpen(request, "تعديل عرض");
            Apply(quote, input, actor);
            var oldLines = _context.SupplierQuoteLines
                .Where(l => l.QuoteId == quote.Id).ToList();
            _context.SupplierQuoteLines.RemoveRange(oldLines);
            AddLines(quote, input.Lines);
            AddEvent(request, quote.Id,
                SupplierQuoteEventTypes.QuoteEdited, actor, null, false);
            _context.SaveChanges();
            return quote;
        }

        /// <summary>إصدار جديد من عرض مورد يستبدل القديم دون مسّه.</summary>
        public SupplierQuote SupersedeQuote(
            OfficeActor actor, int quoteId, SupplierQuoteInput input)
        {
            RequireSession(actor);
            ValidateQuote(input);
            Require(actor, AppPermission.Create);
            var old = LoadQuote(quoteId);
            var request = LoadRequest(old.RequestId);
            RequireOpen(request, "إصدار جديد من عرض");
            if (input.SupplierId != old.SupplierId)
                throw new InvalidOperationException(
                    "الإصدار الجديد لنفس المورد فقط؛ عرض مورد آخر يُضاف عرضًا مستقلًا.");
            var quote = new SupplierQuote
            {
                RequestId = old.RequestId,
                SupersedesQuoteId = old.Id,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserKey = actor.UserKey,
                CreatedByUsername = actor.Username
            };
            Apply(quote, input, actor);
            _context.SupplierQuotes.Add(quote);
            _context.SaveChanges();
            AddLines(quote, input.Lines);
            AddEvent(request, quote.Id,
                SupplierQuoteEventTypes.QuoteSuperseded, actor,
                $"استبدل العرض #{old.Id} بإصدار جديد", false);
            _context.SaveChanges();
            return quote;
        }

        /// <summary>
        /// هل يوجد معتمد آخر متاح غير هذا الفاعل؟ حساب نشط
        /// بدور مسؤول أو مدير — فحص نظامي من جدول المستخدمين.
        /// </summary>
        public bool HasOtherApprover(int? actorUserKey) =>
            _context.Users.AsNoTracking().Any(u =>
                u.IsActive
                && (u.Role == UserRole.Admin
                    || u.Role == UserRole.Manager)
                && (!actorUserKey.HasValue || u.Id != actorUserKey.Value));

        /// <summary>
        /// اعتماد اختيار عرض مؤهل في المقارنة بسبب إلزامي.
        /// اعتماد ذاتي (منشئ الطلب أو مدخل العرض) مرفوض إن
        /// وُجد معتمد آخر متاح، ومسموح عند غيابه فقط بسبب
        /// مكتوب ويُعلَّم «اعتماد ذاتي» في الطلب والحدث.
        /// </summary>
        public SupplierQuoteRequest ApproveDecision(
            OfficeActor actor, int requestId, int quoteId,
            string? reason, string? selfApprovalReason, DateTime today)
        {
            RequireSession(actor);
            Require(actor, AppPermission.ApproveSupplierQuotes);
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException(
                    "سبب اختيار العرض إلزامي — اكتب لماذا اخترته (سعر/توريد/ثقة…).");
            var request = LoadRequest(requestId);
            RequireOpen(request, "اعتماد الاختيار");
            var quote = LoadQuote(quoteId);
            if (quote.RequestId != requestId)
                throw new InvalidOperationException(
                    "العرض المختار لا ينتمي لهذا الطلب.");

            var comparison = Compare(actor, requestId, today)
                .FirstOrDefault(c => c.Quote.Id == quoteId);
            if (comparison == null || !comparison.IsEligible)
                throw new InvalidOperationException(
                    "لا يُعتمد عرض خارج الترتيب: " +
                    (comparison == null
                        ? "العرض غير موجود في المقارنة."
                        : string.Join("؛ ", comparison.Issues) + "."));

            bool isSelf =
                (request.CreatedByUserKey.HasValue
                    && request.CreatedByUserKey == actor.UserKey)
                || (quote.CreatedByUserKey.HasValue
                    && quote.CreatedByUserKey == actor.UserKey);
            if (isSelf)
            {
                if (HasOtherApprover(actor.UserKey))
                    throw new InvalidOperationException(
                        "اعتماد ذاتي مرفوض: يوجد مسؤول أو مدير آخر متاح " +
                        "في حسابات البرنامج، فليعتمد هو الاختيار. " +
                        "الاعتماد الذاتي عند غياب معتمد آخر فقط.");
                if (string.IsNullOrWhiteSpace(selfApprovalReason))
                    throw new InvalidOperationException(
                        "اعتماد ذاتي عند غياب معتمد آخر يحتاج سببًا مكتوبًا " +
                        "يظهر في السجل مع «اعتماد ذاتي».");
            }

            request.State = SupplierQuoteRequestStates.Decided;
            request.SelectedQuoteId = quoteId;
            request.DecisionReason = reason.Trim();
            request.DecidedAtUtc = DateTime.UtcNow;
            request.DecidedByUserKey = actor.UserKey;
            request.DecidedByUsername = actor.Username;
            request.DecisionWasSelfApproval = isSelf;
            request.SelfApprovalReason = isSelf
                ? selfApprovalReason!.Trim() : null;
            request.UpdatedAtUtc = DateTime.UtcNow;
            AddEvent(request, quoteId,
                SupplierQuoteEventTypes.DecisionApproved, actor,
                isSelf
                    ? $"{reason.Trim()} | اعتماد ذاتي: {selfApprovalReason!.Trim()}"
                    : reason.Trim(),
                isSelf);
            _context.SaveChanges();
            return request;
        }

        public SupplierQuoteRequest CloseRequest(
            OfficeActor actor, int requestId, string? reason)
        {
            RequireSession(actor);
            Require(actor, AppPermission.Edit);
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException(
                    "سبب إغلاق الطلب إلزامي.");
            var request = LoadRequest(requestId);
            if (request.State == SupplierQuoteRequestStates.Closed)
                throw new InvalidOperationException("الطلب مغلق أصلًا.");
            request.State = SupplierQuoteRequestStates.Closed;
            request.UpdatedAtUtc = DateTime.UtcNow;
            AddEvent(request, request.SelectedQuoteId,
                SupplierQuoteEventTypes.Closed, actor, reason.Trim(), false);
            _context.SaveChanges();
            return request;
        }

        /// <summary>
        /// إعادة فتح طلب معتمد/مغلق بصلاحية الاعتماد وسبب —
        /// القرار السابق يبقى في الأحداث ولا يُمسح صامتًا.
        /// </summary>
        public SupplierQuoteRequest ReopenRequest(
            OfficeActor actor, int requestId, string? reason)
        {
            RequireSession(actor);
            Require(actor, AppPermission.ApproveSupplierQuotes);
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException(
                    "سبب إعادة الفتح إلزامي.");
            var request = LoadRequest(requestId);
            if (request.State == SupplierQuoteRequestStates.Open)
                throw new InvalidOperationException("الطلب مفتوح أصلًا.");
            request.State = SupplierQuoteRequestStates.Open;
            request.SelectedQuoteId = null;
            request.DecisionReason = null;
            request.DecidedAtUtc = null;
            request.DecidedByUserKey = null;
            request.DecidedByUsername = null;
            request.DecisionWasSelfApproval = false;
            request.SelfApprovalReason = null;
            request.UpdatedAtUtc = DateTime.UtcNow;
            AddEvent(request, null,
                SupplierQuoteEventTypes.Reopened, actor, reason.Trim(), false);
            _context.SaveChanges();
            return request;
        }

        public List<SupplierQuoteEvent> History(
            OfficeActor actor, int requestId)
        {
            Require(actor, AppPermission.ViewFinancialRecords);
            return _context.SupplierQuoteEvents.AsNoTracking()
                .Where(e => e.RequestId == requestId)
                .OrderBy(e => e.OccurredAtUtc)
                .ToList();
        }

        private SupplierQuoteRequest LoadRequest(int id) =>
            _context.SupplierQuoteRequests.FirstOrDefault(r => r.Id == id)
            ?? throw new InvalidOperationException(
                "طلب العروض غير موجود؛ حدّث القائمة وحاول ثانية.");

        private SupplierQuote LoadQuote(int id) =>
            _context.SupplierQuotes.FirstOrDefault(q => q.Id == id)
            ?? throw new InvalidOperationException(
                "العرض غير موجود؛ حدّث القائمة وحاول ثانية.");

        private static void RequireOpen(
            SupplierQuoteRequest request, string action)
        {
            if (request.State != SupplierQuoteRequestStates.Open)
                throw new InvalidOperationException(
                    $"لا {action} والطلب «{request.State}»؛ " +
                    "أعد فتحه بسبب موثق أولًا إن لزم.");
        }

        private void AddLines(
            SupplierQuote quote, IReadOnlyList<SupplierQuoteLineInput> lines)
        {
            for (int i = 0; i < lines.Count; i++)
                _context.SupplierQuoteLines.Add(new SupplierQuoteLine
                {
                    QuoteId = quote.Id,
                    SortOrder = i,
                    Description = lines[i].Description.Trim(),
                    Unit = lines[i].Unit.Trim(),
                    Quantity = lines[i].Quantity,
                    UnitPrice = lines[i].UnitPrice,
                    UpdatedAtUtc = DateTime.UtcNow
                });
        }

        private void AddEvent(SupplierQuoteRequest request, int? quoteId,
            string type, OfficeActor actor, string? reason,
            bool isSelfApproval) =>
            _context.SupplierQuoteEvents.Add(new SupplierQuoteEvent
            {
                RequestId = request.Id,
                QuoteId = quoteId,
                EventType = type,
                OccurredAtUtc = DateTime.UtcNow,
                ActorUserKey = actor.UserKey,
                ActorUsername = actor.Username,
                ActorRole = actor.Role?.ToString(),
                Reason = TrimOrNull(reason),
                IsSelfApproval = isSelfApproval
            });

        private static void Apply(SupplierQuote quote,
            SupplierQuoteInput input, OfficeActor actor)
        {
            quote.SupplierId = input.SupplierId;
            quote.QuoteDate = input.QuoteDate.Date;
            quote.SupplierQuoteNumber =
                TrimOrNull(input.SupplierQuoteNumber);
            quote.ValidUntil = input.ValidUntil?.Date;
            quote.TransportAmount = input.TransportAmount;
            quote.TaxBasis = input.TaxBasis;
            quote.TaxAmount = input.TaxAmount;
            quote.DiscountAmount = input.DiscountAmount;
            quote.DeliveryDays = input.DeliveryDays;
            quote.PaymentTerms = TrimOrNull(input.PaymentTerms);
            quote.FileReference = TrimOrNull(input.FileReference);
            quote.Notes = TrimOrNull(input.Notes);
            quote.LastModifiedByUsername = actor.Username;
            quote.UpdatedAtUtc = DateTime.UtcNow;
        }

        private static void ValidateRequest(
            SupplierQuoteRequestInput input)
        {
            if (string.IsNullOrWhiteSpace(input.ItemName))
                throw new InvalidOperationException("اسم البند مطلوب.");
            if (string.IsNullOrWhiteSpace(input.Unit))
                throw new InvalidOperationException(
                    "وحدة الاحتياج مطلوبة — المقارنة بوحدة واحدة بلا تحويل.");
            if (input.Quantity <= 0)
                throw new InvalidOperationException(
                    "كمية الاحتياج يجب أن تكون أكبر من صفر.");
        }

        private static void ValidateQuote(SupplierQuoteInput input)
        {
            if (input.SupplierId <= 0)
                throw new InvalidOperationException(
                    "اختر المورد صاحب العرض.");
            if (!SupplierQuoteTaxBases.All.Contains(input.TaxBasis))
                throw new InvalidOperationException(
                    "أساس الضريبة غير معروف؛ اختر شامل/غير شامل/غير مذكور.");
            if (input.Lines.Count == 0)
                throw new InvalidOperationException(
                    "العرض يحتاج سطر سعر واحدًا على الأقل.");
            if (input.Lines.Any(l =>
                    string.IsNullOrWhiteSpace(l.Description)
                    || string.IsNullOrWhiteSpace(l.Unit)
                    || l.Quantity <= 0 || l.UnitPrice < 0))
                throw new InvalidOperationException(
                    "كل سطر يحتاج وصفًا ووحدة وكمية موجبة وسعرًا غير سالب.");
            if (input.TransportAmount < 0 || input.TaxAmount < 0
                || input.DiscountAmount < 0 || input.DeliveryDays < 0)
                throw new InvalidOperationException(
                    "النقل والضريبة والخصم ومدة التوريد لا تكون سالبة؛ " +
                    "الفارغ يعني غير مذكور والصفر يعني لا مبلغ.");
            if (input.ValidUntil.HasValue
                && input.ValidUntil.Value.Date < input.QuoteDate.Date)
                throw new InvalidOperationException(
                    "صلاحية العرض قبل تاريخه؛ راجع التاريخين كما في العرض.");
        }

        private static void RequireSession(OfficeActor actor)
        {
            if (!actor.HasSession)
                throw new InvalidOperationException(
                    "يلزم تسجيل الدخول أولًا قبل عروض الموردين.");
        }

        private static void Require(
            OfficeActor actor, AppPermission permission)
        {
            RequireSession(actor);
            if (!PermissionService.Can(actor.Role, permission))
                throw new PermissionDeniedException(
                    permission,
                    PermissionService.DeniedMessage(actor.Role, permission));
            // خطة 4 مهمة 39: عرض المورد سجل مديول الحسابات
            // بسياسة صلاحية السجل فوق صلاحية الفاعل.
            RecordAccessGate.RequireForActor(
                ShellRoutes.SupplierQuotes, "supplier-quote",
                "record", permission, actor.UserKey,
                actor.Username, actor.Role);
        }

        private static string? TrimOrNull(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
