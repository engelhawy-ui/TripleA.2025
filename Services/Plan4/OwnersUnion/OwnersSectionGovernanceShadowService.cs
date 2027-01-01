using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.OwnersGovernance;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>إجراء قسم اتحاد الملاك الخاضع لصلاحية خدمة.</summary>
    public enum OwnersSectionAction
    {
        View,
        Create,
        Edit,
        Delete,
        Approve,
        Print
    }

    /// <summary>
    /// خطة 4 — مهمة 60: صلاحيات قسم الاتحاد مفروضة في
    /// الخدمة لا في الواجهة وحدها. كل مدخل عام في خدمات
    /// القسم ومستودعه يستدعي <see cref="Require"/> أولًا،
    /// فاستدعاء الخدمة مباشرة بدور ناقص يُرفض برسالة عربية
    /// حتى لو فُتحت الشاشة بطريق آخر.
    /// خريطة الإجراءات: عرض = سجلات مالية (وجهة القسم
    /// نفسها)، إضافة/تعديل/حذف/طباعة كما هي، واعتماد =
    /// ApproveOwnersUnion (مسؤول ومدير فقط) وتشمل جسر
    /// أتعاب الإدارة. غياب الجلسة لا يُرفض في الإجراءات
    /// العادية باصطلاح طبقة الخدمة القائم (مسارات داخلية
    /// واختبارات قبل الدخول؛ حراس الواجهة يرفضون غيابها)،
    /// أما الاعتماد والجسر فيتطلبان جلسة مسجلة صراحة —
    /// عبور مال إلى إيراد المكتب بلا صاحب مرفوض دائمًا.
    /// </summary>
    public static class OwnersSectionAccess
    {
        public static AppPermission PermissionFor(
            OwnersSectionAction action) => action switch
        {
            OwnersSectionAction.View =>
                AppPermission.ViewFinancialRecords,
            OwnersSectionAction.Create => AppPermission.Create,
            OwnersSectionAction.Edit => AppPermission.Edit,
            OwnersSectionAction.Delete => AppPermission.Delete,
            OwnersSectionAction.Approve =>
                AppPermission.ApproveOwnersUnion,
            OwnersSectionAction.Print => AppPermission.Print,
            _ => throw new OwnersUnionFundException(
                $"إجراء قسم اتحاد غير معروف: {(int)action}.")
        };

        public static bool Can(
            UserRole? role, OwnersSectionAction action) =>
            PermissionService.Can(role, PermissionFor(action));

        /// <summary>رفض خدمي صريح إن نقصت صلاحية الجلسة.</summary>
        public static void Require(OwnersSectionAction action)
        {
            // مهمة 60 موجة ثانية: عضو المجلس قراءة اتحاده
            // المرتبط وحده — العرض بصلاحية المجلس المقيدة
            // (لا سجلات مالية عامة)، وكل كتابة/اعتماد/
            // طباعة مرفوضة في الخدمة ولو فُتحت الشاشة.
            // نطاق الاتحاد بعينه يفرضه OwnersBoardAccess
            // عند مداخل الخدمات ذات معرّف الاتحاد.
            if (OwnersBoardAccess.IsBoardMember)
            {
                if (action != OwnersSectionAction.View)
                    throw new OwnersUnionFundException(
                        "عضو مجلس الاتحاد للعرض فقط داخل " +
                        "اتحاده المرتبط؛ الإضافة والتعديل " +
                        "والحذف والاعتماد والطباعة للمكتب.");
                PermissionService.RequireCurrentUser(
                    AppPermission.ViewOwnersUnionBoard);
                // خطة 4 مهمة 39: سجل قسم الاتحاد بسياسة
                // السجل أيضًا (تعطيل مديوله يرفض العرض).
                RecordAccessGate.RequireForRoute(
                    null, ShellRoutes.Plan4OwnersUnion,
                    "owners-union", "record", RecordAction.View,
                    AppPermission.ViewOwnersUnionBoard);
                return;
            }
            var permission = PermissionFor(action);
            if (action == OwnersSectionAction.Approve)
            {
                // الاعتماد/الجسر: جلسة مسجلة بصلاحيته حصرًا.
                PermissionService.RequireCurrentUser(permission);
            }
            else if (PermissionService.IsDeniedForLoggedInUser(
                    permission))
                throw new PermissionDeniedException(permission,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, permission));
            // خطة 4 مهمة 39: بقية نقاط قسم الاتحاد
            // (حوكمة/ظلي/مستودع) بسياسة صلاحية السجل فوق
            // صلاحية القسم — تعطيل مديول خطة 4 يرفضها في
            // الخدمة لا في التنقل وحده.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4OwnersUnion, "owners-union",
                "record",
                RecordAccessGate.ActionForPermission(permission),
                permission);
        }
        /// <summary>
        /// حد اعتماد الصرف (مهمة 60): مبلغ فوق حد الاتحاد
        /// المضبوط لا يعتمده إلا المسؤول؛ المدير داخل حده،
        /// ومن لا صلاحية اعتماد له مرفوض أصلًا بـRequire.
        /// حد فارغ = لم يضبطه الاتحاد بعد فلا حد مفترض.
        /// </summary>
        public static void RequireWithinApprovalLimit(
            decimal amount, decimal? approvalLimitAmount,
            UserRole? role)
        {
            if (amount < 0m)
                throw new OwnersUnionFundException(
                    "مبلغ الاعتماد لا يكون سالبًا.");
            if (!approvalLimitAmount.HasValue
                || amount <= approvalLimitAmount.Value
                || role == UserRole.Admin)
                return;
            throw new OwnersUnionFundException(
                $"المبلغ {amount:0.00} فوق حد اعتماد الصرف " +
                $"المضبوط للاتحاد {approvalLimitAmount.Value:0.00}؛ " +
                "اعتماده للمسؤول وحده أو يُخفَّض/يُجزَّأ بقرار موثق.");
        }

        public static void RequireWithinApprovalLimit(
            decimal amount, decimal? approvalLimitAmount) =>
            RequireWithinApprovalLimit(amount,
                approvalLimitAmount, PermissionService.CurrentRole);
    }

    /// <summary>
    /// خطة 4 — مهمة 60: قيود ظلية لصناديق الاتحاد بأبعاد
    /// اتحاد×صندوق إلزامية على كل سطر. أموال الاتحاد أمانة:
    /// مطالبة الوحدة مدين 1110 ودائن التزام الصندوق 2105،
    /// التحصيل مدين نقدية الصناديق 1111، المصروف والرد
    /// يخفضان الالتزام، والدفع المقدم التزام حتى تطبيقه.
    /// العبور الوحيد إلى إيراد المكتب هو جسر أتعاب الإدارة
    /// (مدين 2105 ودائن 4105) — لا قيد آخر هنا يمس إيرادًا
    /// أو خزينة مكتب. كل قيد مسودة ظلية متوازنة تُتحقق من
    /// شجرة GL نفسها قبل إرجاعها؛ مبلغ غير موجب أو بكسور
    /// قرش أو صندوق/اتحاد ناقص يُرفض بلا تقريب صامت.
    /// </summary>
    public static class OwnersShadowEntryBuilder
    {
        public const string ClaimsAccount = "1110";
        public const string FundCashAccount = "1111";
        public const string FundObligationAccount = "2105";
        public const string ManagementFeeRevenueAccount = "4105";

        public static string AssociationRef(long associationId) =>
            "OWNERS-ASSOC-" + associationId.ToString(
                CultureInfo.InvariantCulture);

        public static string FundRef(OwnersFundKind fundKind) =>
            fundKind switch
            {
                OwnersFundKind.Operating => "FUND-OPERATING",
                OwnersFundKind.Reserve => "FUND-RESERVE",
                OwnersFundKind.Deposit => "FUND-DEPOSIT",
                _ => throw Fail(
                    $"صندوق اتحاد غير معروف: {(int)fundKind}.")
            };

        public static GlJournalEntry ClaimIssued(
            long associationId, OwnersFundKind fundKind,
            string sourceRef, DateOnly date, decimal amount,
            string title) =>
            Build(associationId, fundKind, sourceRef, date, amount,
                $"ظلي اتحاد: مطالبة {title}",
                ClaimsAccount, FundObligationAccount);

        public static GlJournalEntry CashCollected(
            long associationId, OwnersFundKind fundKind,
            string sourceRef, DateOnly date, decimal amount) =>
            Build(associationId, fundKind, sourceRef, date, amount,
                "ظلي اتحاد: تحصيل نقدي لمطالبة",
                FundCashAccount, ClaimsAccount);

        public static GlJournalEntry AdvanceReceived(
            long associationId, OwnersFundKind fundKind,
            string sourceRef, DateOnly date, decimal amount) =>
            Build(associationId, fundKind, sourceRef, date, amount,
                "ظلي اتحاد: دفع مقدم محفوظ لصاحبه",
                FundCashAccount, FundObligationAccount);

        public static GlJournalEntry AdvanceApplied(
            long associationId, OwnersFundKind fundKind,
            string sourceRef, DateOnly date, decimal amount) =>
            Build(associationId, fundKind, sourceRef, date, amount,
                "ظلي اتحاد: تطبيق دفع مقدم على مطالبة",
                FundObligationAccount, ClaimsAccount);

        public static GlJournalEntry FundExpense(
            long associationId, OwnersFundKind fundKind,
            string sourceRef, DateOnly date, decimal amount,
            string title) =>
            Build(associationId, fundKind, sourceRef, date, amount,
                $"ظلي اتحاد: مصروف صندوق {title}",
                FundObligationAccount, FundCashAccount);

        public static GlJournalEntry AdvanceRefunded(
            long associationId, OwnersFundKind fundKind,
            string sourceRef, DateOnly date, decimal amount) =>
            Build(associationId, fundKind, sourceRef, date, amount,
                "ظلي اتحاد: رد دفع مقدم لصاحبه",
                FundObligationAccount, FundCashAccount);

        /// <summary>
        /// جسر أتعاب الإدارة الوحيد: من التزام صندوق الاتحاد
        /// إلى إيراد المكتب، بأبعاد اتحاد×صندوق على السطرين.
        /// الوديعة أمانة لا تُدفع منها أتعاب إدارة أبدًا.
        /// </summary>
        public static GlJournalEntry ManagementFeeBridge(
            long associationId, OwnersFundKind fundKind,
            string periodKey, DateOnly date, decimal amount)
        {
            if (fundKind == OwnersFundKind.Deposit)
                throw Fail(
                    "صندوق الوديعة أمانة لا تُدفع منه أتعاب " +
                    "إدارة — الجسر من التشغيل أو الاحتياطي فقط.");
            string period = RequirePeriodKey(periodKey);
            return Build(associationId, fundKind,
                $"OWNERS-MGMT-FEE-{associationId}-" +
                $"{(int)fundKind}-{period}",
                date, amount,
                $"جسر أتعاب إدارة اتحاد ملاك — فترة {period}",
                FundObligationAccount,
                ManagementFeeRevenueAccount);
        }

        /// <summary>
        /// مسودة القيد الرسمي لجسر أتعاب الإدارة: نفس
        /// السطرين والأبعاد بلا بادئة ظلية. مسودة فقط —
        /// ترحيلها الرسمي محكوم ببوابة التفعيل
        /// (EvaluateOfficialManagementFeePosting) ولا
        /// يحدث هنا ولا بلا قرار تفعيل موقّع.
        /// </summary>
        public static GlJournalEntry
            ManagementFeeBridgeOfficialDraft(
                long associationId, OwnersFundKind fundKind,
                string periodKey, DateOnly date, decimal amount)
        {
            if (fundKind == OwnersFundKind.Deposit)
                throw Fail(
                    "صندوق الوديعة أمانة لا تُدفع منه أتعاب " +
                    "إدارة — الجسر من التشغيل أو الاحتياطي فقط.");
            string period = RequirePeriodKey(periodKey);
            return Build(associationId, fundKind,
                $"OWNERS-MGMT-FEE-{associationId}-" +
                $"{(int)fundKind}-{period}",
                date, amount,
                $"جسر أتعاب إدارة اتحاد ملاك — فترة {period}",
                FundObligationAccount,
                ManagementFeeRevenueAccount,
                officialDraft: true);
        }

        public static string RequirePeriodKey(string? periodKey)
        {
            string period = (periodKey ?? string.Empty).Trim();
            if (!DateTime.TryParseExact(period, "yyyy-MM",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _)
                || period.Length != 7)
                throw Fail(
                    "فترة جسر أتعاب الإدارة بصيغة yyyy-MM " +
                    "إلزامية (2027-01 مثلًا).");
            return period;
        }

        private static GlJournalEntry Build(
            long associationId, OwnersFundKind fundKind,
            string sourceRef, DateOnly date, decimal amount,
            string description, string debitAccount,
            string creditAccount, bool officialDraft = false)
        {
            if (associationId <= 0)
                throw Fail(
                    "القيد الظلي للاتحاد يحتاج اتحادًا مصرّحًا؛ " +
                    "بُعد الاتحاد إلزامي ولا قيمة افتراضية.");
            string fundRef = FundRef(fundKind);
            if (string.IsNullOrWhiteSpace(sourceRef))
                throw Fail(
                    "القيد الظلي للاتحاد بلا مرجع مصدر؛ " +
                    "الأثر يجب أن يرجع لمستنده.");
            if (amount <= 0m)
                throw Fail(
                    "مبلغ القيد الظلي للاتحاد موجب حصرًا؛ " +
                    "الصفر والسالب مرفوضان.");
            if (decimal.Round(amount, 2) != amount)
                throw Fail(
                    "مبلغ القيد الظلي فيه أكثر من منزلتين " +
                    "عشريتين؛ لا تقريب صامت في الظلي.");
            var dimensions = new GlDimensions(
                AssociationRef: AssociationRef(associationId),
                FundRef: fundRef);
            var entry = GlJournalEntry.CreateFromSubledger(
                (officialDraft ? "OWNERS-" : "SH-OWNERS-")
                    + sourceRef.Trim(), date, description,
                GlSubledgerModule.OwnersUnion, sourceRef.Trim(),
                new[]
                {
                    GlJournalLine.DebitLine(
                        debitAccount, amount, dimensions),
                    GlJournalLine.CreditLine(
                        creditAccount, amount, dimensions)
                });
            var errors = entry.Validate(
                GlChartOfAccounts.DefaultProposedChart());
            if (errors.Count > 0)
                throw Fail(string.Join("؛ ", errors));
            return entry;
        }

        private static OwnersUnionFundException Fail(
            string message) => new(message);
    }

    /// <summary>نتيجة جسر أتعاب إدارة محفوظ وقيدُه الظلي.</summary>
    public sealed record OwnersManagementFeeBridgeResult(
        Plan4OwnersManagementFeeBridge Bridge,
        GlJournalEntry ShadowEntry);

    /// <summary>
    /// خطة 4 — مهمتا 59/60 داخل قسم الاتحاد:
    /// 59: اجتماعات وأصول مشتركة وصيانة مستعملة فعليًا —
    /// إنشاء اجتماع، تسجيل أصل وتقاعده، وخطة صيانة مرتبطة
    /// بأصل مسجل من الاتحاد نفسه (أصل اتحاد آخر أو متقاعد
    /// مرفوض) فوق مستودع الحوكمة القائم.
    /// 60: صلاحية كل إجراء مفروضة هنا في الخدمة، وقيود
    /// ظلية من صفوف الصندوق المحفوظة بأبعاد اتحاد×صندوق،
    /// وجسر أتعاب إدارة وحيد لكل اتحاد×صندوق×فترة يكتب
    /// مصروف الصندوق وسجل الجسر في حفظ واحد ويرجع قيده
    /// الظلي؛ تكراره أو تجاوزه رصيد الصندوق أو دفعه من
    /// الوديعة أو بلا صلاحية اعتماد مرفوض صراحة.
    /// </summary>
    public sealed class OwnersSectionGovernanceShadowService
    {
        private readonly DbContext _context;
        private readonly OwnersRepository _repository;
        private readonly Func<DateTime> _utcNow;

        public OwnersSectionGovernanceShadowService(
            DbContext context, Func<DateTime>? utcNow = null)
        {
            _context = context
                ?? throw new ArgumentNullException(nameof(context));
            _repository = new OwnersRepository(context);
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        // ===================== 59: اجتماعات =====================

        public async Task<Plan4OwnersMeeting> CreateMeetingAsync(
            Plan4OwnersMeeting meeting,
            IReadOnlyCollection<Plan4OwnersMeetingAgendaItem>?
                agendaItems = null,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            var saved = await _repository.AddMeetingAsync(
                meeting, agendaItems, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return saved;
        }

        public async Task<IReadOnlyList<Plan4OwnersMeeting>>
            ListMeetingsAsync(
                long associationId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return await _repository.ListMeetingsAsync(
                associationId, cancellationToken: cancellationToken);
        }

        // ============ 59: توكيل وحضور وقرار ومحضر ============

        public async Task<Plan4OwnersProxyGrant> AddProxyAsync(
            Plan4OwnersProxyGrant grant,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            var saved = await _repository.AddProxyGrantAsync(
                grant, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return saved;
        }

        public async Task<IReadOnlyList<Plan4OwnersProxyGrant>>
            ListProxiesAsync(long associationId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return await _context.Set<Plan4OwnersProxyGrant>()
                .AsNoTracking()
                .Join(_context.Set<Plan4OwnersUnit>(),
                    g => g.GrantorUnitId, u => u.Id,
                    (g, u) => new { Grant = g, Unit = u })
                .Where(x => x.Unit.AssociationId == associationId)
                .OrderBy(x => x.Grant.Id)
                .Select(x => x.Grant)
                .ToListAsync(cancellationToken);
        }

        public async Task<Plan4OwnersMeetingAttendance>
            RecordAttendanceAsync(
                Plan4OwnersMeetingAttendance attendance,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            var saved = await _repository.RecordAttendanceAsync(
                attendance, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return saved;
        }

        /// <summary>
        /// قرار مرقم تسلسليًا داخل الاتحاد (مهمة 59): الرقم
        /// التالي بعد أعلى رقم محفوظ/مجهز، ولا يُقبل رقم
        /// يدوي يزاحم التسلسل.
        /// </summary>
        public async Task<Plan4OwnersResolution>
            AddResolutionAsync(Plan4OwnersResolution resolution,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (resolution == null)
                throw new ArgumentNullException(nameof(resolution));
            var meeting = await _context.Set<Plan4OwnersMeeting>()
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == resolution.MeetingId,
                    cancellationToken)
                ?? throw Fail("اجتماع القرار غير موجود.");
            int savedMax = await _context.Set<Plan4OwnersResolution>()
                .Join(_context.Set<Plan4OwnersMeeting>(),
                    r => r.MeetingId, m => m.Id,
                    (r, m) => new { Resolution = r, Meeting = m })
                .Where(x => x.Meeting.AssociationId
                    == meeting.AssociationId)
                .Select(x => (int?)x.Resolution.ResolutionNumber)
                .MaxAsync(cancellationToken) ?? 0;
            int localMax = _context.Set<Plan4OwnersResolution>()
                .Local.Select(r => r.ResolutionNumber)
                .DefaultIfEmpty(0).Max();
            // مهمة 46: حجز من التسلسلات؛ الأعلى القائم
            // بذرة أرضية فقط.
            long companyId = await _context
                .Set<Plan4OwnersAssociation>()
                .Where(a => a.Id == meeting.AssociationId)
                .Select(a => a.CompanyId)
                .FirstOrDefaultAsync(cancellationToken);
            resolution.ResolutionNumber = checked((int)
                await NumberSequenceAllocator.ReserveAsync(
                    _context, companyId,
                    $"owners-resolution:{meeting.AssociationId}",
                    0, Math.Max(savedMax, localMax) + 1L,
                    cancellationToken));
            var saved = await _repository.AddResolutionAsync(
                resolution, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return saved;
        }

        public async Task<Plan4OwnersResolutionBallot>
            RecordBallotAsync(Plan4OwnersResolutionBallot ballot,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            var saved = await _repository.RecordBallotAsync(
                ballot, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return saved;
        }

        /// <summary>
        /// محضر اجتماع منعقد (مهمة 59): نص المحضر ورئيس
        /// الجلسة وأمين السر ووقت الانعقاد، وحالة الاجتماع
        /// تصير منعقدًا. اجتماع ملغى لا محضر له.
        /// </summary>
        public async Task<Plan4OwnersMeeting> RecordMinutesAsync(
            long meetingId, string minutesText,
            string? chairName, string? secretaryName,
            DateTime heldAtUtc,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(OwnersSectionAction.Edit);
            var meeting = await _context.Set<Plan4OwnersMeeting>()
                .FirstOrDefaultAsync(m => m.Id == meetingId,
                    cancellationToken)
                ?? throw Fail("الاجتماع غير موجود.");
            if (meeting.Status
                == Plan4OwnersMeetingStatus.Cancelled)
                throw Fail(
                    "الاجتماع ملغى؛ لا محضر لاجتماع لم ينعقد.");
            meeting.MinutesText = RequireText(
                minutesText, "نص محضر الاجتماع", 8000);
            meeting.ChairName = Clean(
                chairName, "رئيس جلسة الاجتماع", 200);
            meeting.SecretaryName = Clean(
                secretaryName, "أمين سر الاجتماع", 200);
            meeting.HeldAtUtc = heldAtUtc;
            meeting.Status = Plan4OwnersMeetingStatus.Held;
            meeting.RowVersion++;
            meeting.UpdatedAtUtc = _utcNow();
            await _context.SaveChangesAsync(cancellationToken);
            return meeting;
        }

        // ============ 59: دورة أمر الشغل مستعملة ============

        /// <summary>
        /// انتقال أمر شغل محفوظ بحسب دورة الحوكمة المسموحة:
        /// إسناد بمسنَد إليه، إتمام بمنفذ وملحوظة وتكلفة
        /// فعلية، تحقق بغير المنفذ. انتقال ممنوع يُرفض
        /// برسالة عربية قبل أي حفظ.
        /// </summary>
        public async Task<Plan4OwnersWorkOrder>
            AdvanceWorkOrderAsync(long workOrderId,
                Plan4OwnersWorkOrderStatus target,
                string? assignedTo = null,
                string? completedBy = null,
                string? completionNote = null,
                decimal? actualCost = null,
                string? verifiedBy = null,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(OwnersSectionAction.Edit);
            var order = await _context.Set<Plan4OwnersWorkOrder>()
                .FirstOrDefaultAsync(o => o.Id == workOrderId,
                    cancellationToken)
                ?? throw Fail("أمر الشغل غير موجود.");
            var allowed = OwnersWorkOrderLogic.AllowedNext(
                (WorkOrderStatus)order.Status);
            if (!allowed.Contains((WorkOrderStatus)target))
                throw Fail(
                    "الانتقال من «" + OwnersWorkOrderLogic
                        .StatusText((WorkOrderStatus)order.Status)
                    + "» إلى «" + OwnersWorkOrderLogic
                        .StatusText((WorkOrderStatus)target)
                    + "» غير مسموح في دورة أمر الشغل.");
            if (target is Plan4OwnersWorkOrderStatus.Assigned
                    or Plan4OwnersWorkOrderStatus.InProgress)
                order.AssignedTo = RequireText(
                    assignedTo ?? order.AssignedTo,
                    "المسنَد إليه أمر الشغل", 200);
            if (target == Plan4OwnersWorkOrderStatus.Completed)
            {
                order.CompletedBy = RequireText(
                    completedBy, "منفذ أمر الشغل", 200);
                order.CompletionNote = RequireText(
                    completionNote, "ملحوظة إتمام أمر الشغل",
                    2000);
                if (!actualCost.HasValue || actualCost.Value < 0m
                    || decimal.Round(actualCost.Value, 2)
                        != actualCost.Value)
                    throw Fail(
                        "إتمام أمر الشغل يتطلب تكلفة فعلية " +
                        "غير سالبة بمنزلتين عشريتين.");
                order.ActualCost = actualCost.Value;
                order.CompletedAtUtc = _utcNow();
            }
            if (target == Plan4OwnersWorkOrderStatus.Verified)
            {
                string verifier = RequireText(
                    verifiedBy, "محقق أمر الشغل", 200);
                if (string.Equals(verifier, order.CompletedBy,
                        StringComparison.OrdinalIgnoreCase))
                    throw Fail(
                        "محقق أمر الشغل يجب أن يكون غير منفذه.");
                order.VerifiedBy = verifier;
            }
            order.Status = target;
            order.RowVersion++;
            order.UpdatedAtUtc = _utcNow();
            await _context.SaveChangesAsync(cancellationToken);
            return order;
        }

        // ===================== 59: أصول مشتركة =====================

        public async Task<Plan4OwnersAsset> AddAssetAsync(
            long associationId, string code, string name,
            string? category = null, string? location = null,
            DateOnly? installedOn = null, string? notes = null,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            await RequireAssociationAsync(
                associationId, cancellationToken);
            string cleanCode = RequireText(code, "كود الأصل", 64);
            bool duplicate = await _context
                .Set<Plan4OwnersAsset>()
                .AnyAsync(a => a.AssociationId == associationId
                    && a.Code == cleanCode, cancellationToken)
                || _context.Set<Plan4OwnersAsset>().Local.Any(a =>
                    a.AssociationId == associationId
                    && a.Code == cleanCode);
            if (duplicate)
                throw Fail(
                    $"كود الأصل {cleanCode} مستخدم أصلًا داخل " +
                    "الاتحاد — كود واحد لكل أصل مشترك.");
            var now = _utcNow();
            var asset = new Plan4OwnersAsset
            {
                AssociationId = associationId,
                Code = cleanCode,
                Name = RequireText(name, "اسم الأصل", 200),
                Category = Clean(category, "تصنيف الأصل", 100),
                Location = Clean(location, "موقع الأصل", 200),
                Status = Plan4OwnersAssetStatus.Active,
                InstalledOn = installedOn,
                Notes = Clean(notes, "ملاحظات الأصل", 1000),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            _context.Set<Plan4OwnersAsset>().Add(asset);
            await _context.SaveChangesAsync(cancellationToken);
            return asset;
        }

        public async Task<IReadOnlyList<Plan4OwnersAsset>>
            ListAssetsAsync(
                long associationId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return await _context.Set<Plan4OwnersAsset>()
                .AsNoTracking()
                .Where(a => a.AssociationId == associationId)
                .OrderBy(a => a.Status).ThenBy(a => a.Code)
                .ToListAsync(cancellationToken);
        }

        public async Task<Plan4OwnersAsset> RetireAssetAsync(
            long assetId, string reason, DateOnly retiredOn,
            CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(OwnersSectionAction.Edit);
            var asset = await _context.Set<Plan4OwnersAsset>()
                .FirstOrDefaultAsync(a => a.Id == assetId,
                    cancellationToken)
                ?? throw Fail("الأصل المشترك غير موجود.");
            if (asset.Status == Plan4OwnersAssetStatus.Retired)
                throw Fail(
                    $"الأصل {asset.Code} متقاعد أصلًا؛ " +
                    "لا تقاعد ثانيًا فوق تاريخه.");
            bool activePlans = await _context
                .Set<Plan4OwnersMaintenancePlan>()
                .AnyAsync(p => p.AssetId == assetId && p.IsActive,
                    cancellationToken);
            if (activePlans)
                throw Fail(
                    $"للأصل {asset.Code} خطط صيانة مفعّلة؛ " +
                    "أوقفها أولًا قبل تقاعده حتى لا تنقطع صيانة " +
                    "جارية صامتًا.");
            asset.Status = Plan4OwnersAssetStatus.Retired;
            asset.RetireReason = RequireText(
                reason, "سبب تقاعد الأصل", 500);
            asset.RetiredOn = retiredOn;
            asset.RowVersion++;
            asset.UpdatedAtUtc = _utcNow();
            await _context.SaveChangesAsync(cancellationToken);
            return asset;
        }

        // ===================== 59: صيانة مرتبطة بأصل =====================

        public async Task<Plan4OwnersMaintenancePlan>
            AddMaintenancePlanForAssetAsync(
                long assetId, Plan4OwnersMaintenancePlan plan,
                IReadOnlyCollection<
                    Plan4OwnersMaintenanceChecklistItem>?
                    checklistItems = null,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Create);
            if (plan == null)
                throw new ArgumentNullException(nameof(plan));
            var asset = await _context.Set<Plan4OwnersAsset>()
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == assetId,
                    cancellationToken)
                ?? throw Fail("الأصل المشترك غير موجود.");
            if (asset.AssociationId != plan.AssociationId)
                throw Fail(
                    "الأصل من اتحاد آخر؛ خطة الصيانة لا ترتبط " +
                    "إلا بأصل من اتحادها نفسه.");
            if (asset.Status == Plan4OwnersAssetStatus.Retired)
                throw Fail(
                    $"الأصل {asset.Code} متقاعد؛ لا خطة صيانة " +
                    "جديدة عليه.");
            plan.AssetId = asset.Id;
            plan.AssetName = asset.Name;
            var saved = await _repository.AddMaintenancePlanAsync(
                plan, checklistItems, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return saved;
        }

        // ===================== 60: قيود ظلية من المحفوظ =====================

        /// <summary>
        /// قيود ظلية مسودة لصندوق واحد من صفوفه المحفوظة في
        /// فترة: مطالبات غير ملغاة، تخصيصات قائمة (نقد/دفع
        /// مقدم)، دفع مقدم أصلي غير معكوس، مصروفات، ردود.
        /// كل سطر بأبعاد اتحاد×صندوق؛ لا حفظ ولا ترحيل هنا.
        /// </summary>
        public async Task<IReadOnlyList<GlJournalEntry>>
            BuildFundShadowEntriesAsync(
                long associationId, OwnersFundKind fundKind,
                DateOnly from, DateOnly to,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            if (to < from)
                throw Fail("نهاية فترة الظلي قبل بدايتها.");
            string fundRef =
                OwnersShadowEntryBuilder.FundRef(fundKind);
            var kind = (Plan4OwnersFundKind)fundKind;
            var entries = new List<GlJournalEntry>();

            var claims = await _context.Set<Plan4OwnersClaim>()
                .AsNoTracking()
                .Where(c => c.AssociationId == associationId
                    && c.FundKind == kind && !c.IsCancelled
                    && c.IssuedDate >= from && c.IssuedDate <= to)
                .OrderBy(c => c.IssuedDate).ThenBy(c => c.Id)
                .ToListAsync(cancellationToken);
            foreach (var claim in claims)
                entries.Add(OwnersShadowEntryBuilder.ClaimIssued(
                    associationId, fundKind,
                    $"OWNERS-CLAIM-{claim.Id}", claim.IssuedDate,
                    claim.Amount, claim.Title));

            var allocations = await _context
                .Set<Plan4OwnersReceiptAllocation>().AsNoTracking()
                .Join(_context.Set<Plan4OwnersClaim>(),
                    a => a.ClaimId, c => c.Id,
                    (a, c) => new { Allocation = a, Claim = c })
                .Where(x => x.Claim.AssociationId == associationId
                    && x.Claim.FundKind == kind
                    && !x.Allocation.IsReversed
                    && x.Allocation.AllocationDate >= from
                    && x.Allocation.AllocationDate <= to)
                .OrderBy(x => x.Allocation.AllocationDate)
                .ThenBy(x => x.Allocation.Id)
                .ToListAsync(cancellationToken);
            foreach (var row in allocations)
            {
                var a = row.Allocation;
                entries.Add(a.Source
                        == Plan4OwnersAllocationSource.Advance
                    ? OwnersShadowEntryBuilder.AdvanceApplied(
                        associationId, fundKind,
                        $"OWNERS-ALLOC-{a.Id}", a.AllocationDate,
                        a.Amount)
                    : OwnersShadowEntryBuilder.CashCollected(
                        associationId, fundKind,
                        $"OWNERS-ALLOC-{a.Id}", a.AllocationDate,
                        a.Amount));
            }

            var advances = await _context.Set<Plan4OwnersReceipt>()
                .AsNoTracking()
                .Where(r => r.AssociationId == associationId
                    && r.AdvanceFundKind == kind
                    && r.Status
                        != Plan4OwnersReceiptStatus.Reversed
                    && r.AdvanceOriginalAmount > 0m
                    && r.ReceiptDate >= from
                    && r.ReceiptDate <= to)
                .OrderBy(r => r.ReceiptDate).ThenBy(r => r.Id)
                .ToListAsync(cancellationToken);
            foreach (var receipt in advances)
                entries.Add(OwnersShadowEntryBuilder
                    .AdvanceReceived(associationId, fundKind,
                        $"OWNERS-ADVANCE-{receipt.Id}",
                        receipt.ReceiptDate,
                        receipt.AdvanceOriginalAmount));

            var expenses = await _context
                .Set<Plan4OwnersFundExpense>().AsNoTracking()
                .Where(e => e.AssociationId == associationId
                    && e.FundKind == kind
                    && e.ExpenseDate >= from
                    && e.ExpenseDate <= to)
                .OrderBy(e => e.ExpenseDate).ThenBy(e => e.Id)
                .ToListAsync(cancellationToken);
            foreach (var expense in expenses)
                entries.Add(OwnersShadowEntryBuilder.FundExpense(
                    associationId, fundKind,
                    $"OWNERS-EXPENSE-{expense.Id}",
                    expense.ExpenseDate, expense.Amount,
                    expense.Title));

            var refunds = await _context
                .Set<Plan4OwnersAdvanceRefund>().AsNoTracking()
                .Where(r => r.AssociationId == associationId
                    && r.FundKind == kind
                    && r.RefundDate >= from && r.RefundDate <= to)
                .OrderBy(r => r.RefundDate).ThenBy(r => r.Id)
                .ToListAsync(cancellationToken);
            foreach (var refund in refunds)
                entries.Add(OwnersShadowEntryBuilder
                    .AdvanceRefunded(associationId, fundKind,
                        $"OWNERS-REFUND-{refund.Id}",
                        refund.RefundDate, refund.Amount));

            // حارس أبعاد صريح: لا سطر يخرج بلا اتحاد×صندوق.
            string associationRef = OwnersShadowEntryBuilder
                .AssociationRef(associationId);
            if (entries.SelectMany(e => e.Lines).Any(l =>
                    l.EffectiveDimensions.AssociationRef
                        != associationRef
                    || l.EffectiveDimensions.FundRef != fundRef))
                throw Fail(
                    "قيد ظلي للاتحاد خرج بلا بُعدي اتحاد×صندوق؛ " +
                    "رُفض كله.");
            return entries
                .OrderBy(e => e.Date).ThenBy(e => e.Id,
                    StringComparer.Ordinal)
                .ToList();
        }

        // ===================== 60: جسر أتعاب الإدارة الوحيد =====================

        public async Task<OwnersManagementFeeBridgeResult>
            RecordManagementFeeBridgeAsync(
                long associationId, OwnersFundKind fundKind,
                string periodKey, decimal amount,
                DateOnly bridgeDate, string? approvedBy = null,
                CancellationToken cancellationToken = default)
        {
            // الاعتماد أولًا: بلا جلسة مسجلة بصلاحيته يُرفض
            // قبل أي قراءة أو كتابة.
            OwnersSectionAccess.Require(
                OwnersSectionAction.Approve);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            string period = OwnersShadowEntryBuilder
                .RequirePeriodKey(periodKey);
            var entry = OwnersShadowEntryBuilder
                .ManagementFeeBridge(associationId, fundKind,
                    period, bridgeDate, amount);
            await RequireAssociationAsync(
                associationId, cancellationToken);
            var kind = (Plan4OwnersFundKind)fundKind;
            bool exists = await _context
                .Set<Plan4OwnersManagementFeeBridge>()
                .AnyAsync(b => b.AssociationId == associationId
                    && b.FundKind == kind
                    && b.PeriodKey == period, cancellationToken)
                || _context.Set<Plan4OwnersManagementFeeBridge>()
                    .Local.Any(b =>
                        b.AssociationId == associationId
                        && b.FundKind == kind
                        && b.PeriodKey == period);
            if (exists)
                throw Fail(
                    $"جسر أتعاب إدارة فترة {period} من " +
                    $"{fundKind.ArabicName()} مسجل أصلًا؛ " +
                    "الجسر وحيد ولا عبور ثانيًا للفترة نفسها.");
            var money = new OwnersSectionMoneyService(_context);
            var policy = await money.CurrentPolicyAsync(
                associationId, bridgeDate, cancellationToken);
            OwnersSectionAccess.RequireWithinApprovalLimit(
                amount, policy?.ApprovalLimitAmount);
            if (await money.IsPeriodClosedAsync(
                    associationId, bridgeDate, cancellationToken))
                throw Fail(
                    "شهر جسر أتعاب الإدارة مقفل في قسم " +
                    "الاتحاد؛ لا عبور مؤرخ في شهر مقفل.");
            var balance = await _repository
                .ComputeFundBalanceAsync(associationId, fundKind,
                    cancellationToken);
            if (amount > balance.Balance)
                throw Fail(
                    $"رصيد {balance.FundName} " +
                    $"{balance.Balance:0.00} لا يكفي لأتعاب " +
                    $"إدارة {amount:0.00}؛ لا جسر فوق رصيد " +
                    "الصندوق.");
            // مصروف الصندوق يُكتب هنا مباشرة لا عبر مدخل
            // المصروف العام: المستودع يرفض عنوان أتعاب
            // الإدارة من أي مسار آخر، فالجسر وحيد فعلًا.
            // الحفظان في معاملة واحدة على القواعد العلائقية.
            await using var transaction =
                _context.Database.IsRelational()
                    ? await _context.Database
                        .BeginTransactionAsync(cancellationToken)
                    : null;
            var expense = new Plan4OwnersFundExpense
            {
                AssociationId = associationId,
                FundKind = kind,
                Amount = amount,
                ExpenseDate = bridgeDate,
                Title = $"أتعاب إدارة اتحاد ملاك — {period}",
                Reference = entry.SourceDocumentRef,
                CreatedAtUtc = _utcNow()
            };
            _context.Set<Plan4OwnersFundExpense>().Add(expense);
            await _context.SaveChangesAsync(cancellationToken);
            var bridge = new Plan4OwnersManagementFeeBridge
            {
                AssociationId = associationId,
                FundKind = kind,
                PeriodKey = period,
                Amount = amount,
                BridgeDate = bridgeDate,
                ShadowEntryId = entry.Id,
                SourceRef = entry.SourceDocumentRef!,
                FundExpenseId = expense.Id,
                ApprovedBy = Clean(
                    approvedBy, "معتمد جسر أتعاب الإدارة", 200),
                CreatedAtUtc = _utcNow()
            };
            _context.Set<Plan4OwnersManagementFeeBridge>()
                .Add(bridge);
            await _context.SaveChangesAsync(cancellationToken);
            if (transaction != null)
                await transaction.CommitAsync(cancellationToken);
            return new OwnersManagementFeeBridgeResult(
                bridge, entry);
        }

        public async Task<IReadOnlyList<
            Plan4OwnersManagementFeeBridge>>
            ListManagementFeeBridgesAsync(
                long associationId,
                CancellationToken cancellationToken = default)
        {
            OwnersSectionAccess.Require(OwnersSectionAction.View);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            return await _context
                .Set<Plan4OwnersManagementFeeBridge>()
                .AsNoTracking()
                .Where(b => b.AssociationId == associationId)
                .OrderBy(b => b.PeriodKey).ThenBy(b => b.FundKind)
                .ToListAsync(cancellationToken);
        }

        /// <summary>
        /// خطة 4 مهمة 60 (موجة ثانية): ربط قيد الاتحاد
        /// الرسمي (جسر أتعاب الإدارة، العبور الوحيد
        /// لإيراد المكتب) ببوابة تفعيل GL الرسمية
        /// (مهمة 52) — تقييم قرار فقط: يبني مسودة القيد
        /// الرسمي بأبعاد اتحاد×صندوق ويمررها على
        /// OfficialActivationGate بكل حراسه (بوابات
        /// التفعيل الموقّعة، صانع≠معتمد، فترة مفتوحة،
        /// ترقيم بلا فجوات). لا يكتب شيئًا ولا يرحّل ولا
        /// يفعّل GL؛ بلا قرار تفعيل كامل يرجع مرفوضًا
        /// بأسباب البوابات الناقصة، والجسر المحفوظ يبقى
        /// ظليًا كما هو حتى يصدر القرار.
        /// </summary>
        public OfficialPostingDecision
            EvaluateOfficialManagementFeePosting(
                long associationId, OwnersFundKind fundKind,
                string periodKey, DateOnly bridgeDate,
                decimal amount,
                OfficialActivationGates? activation,
                string makerRef, string approverRef,
                bool periodOpen,
                IEnumerable<int> postedNumbersInYear)
        {
            OwnersSectionAccess.Require(
                OwnersSectionAction.Approve);
            OwnersBoardAccess.RequirePlan4Association(
                _context, associationId);
            var draft = OwnersShadowEntryBuilder
                .ManagementFeeBridgeOfficialDraft(
                    associationId, fundKind, periodKey,
                    bridgeDate, amount);
            return OfficialActivationGate.EvaluatePosting(
                GlChartOfAccounts.DefaultProposedChart(),
                activation!,
                new OfficialPostingRequest(
                    draft, makerRef, approverRef, periodOpen,
                    postedNumbersInYear
                        ?? Enumerable.Empty<int>()));
        }

        // ===================== مساعدات =====================

        private async Task RequireAssociationAsync(
            long associationId,
            CancellationToken cancellationToken)
        {
            if (associationId <= 0
                || !await _context.Set<Plan4OwnersAssociation>()
                    .AnyAsync(a => a.Id == associationId,
                        cancellationToken))
                throw Fail("اتحاد الملاك غير موجود.");
        }

        private static string RequireText(
            string? value, string label, int maxLength)
        {
            string text = (value ?? string.Empty).Trim();
            if (text.Length == 0)
                throw Fail($"{label} مطلوب.");
            if (text.Length > maxLength)
                throw Fail(
                    $"{label} أطول من {maxLength} حرفًا.");
            return text;
        }

        private static string? Clean(
            string? value, string label, int maxLength)
        {
            string text = (value ?? string.Empty).Trim();
            if (text.Length == 0) return null;
            if (text.Length > maxLength)
                throw Fail(
                    $"{label} أطول من {maxLength} حرفًا.");
            return text;
        }

        private static OwnersUnionFundException Fail(
            string message) => new(message);
    }
}
