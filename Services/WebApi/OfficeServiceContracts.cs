// OfficeServiceContracts.cs
// طبقة خدمات TRIPLE.A القابلة لواجهة ويب متعددة المستخدمين
// لاحقًا (قرار: ويندوز/WPF الآن وبوابة ويب بعدين) — عقود نقية
// فقط في هذه الموجة: لا خادم شبكي، لا HTTP، لا كسر WPF.
//
// حدود الطبقة (التفاصيل والقرارات المعلّقة لسند:
// docs/WEB-SERVICE-LAYER.md):
// - العقود هنا لا تعرف WPF ولا EF ولا SQLite: DTOs وسجلات
//   وقيم فقط، فيستطيع مضيف ويب مستقبلي استهلاكها كما هي،
//   ويستطيع WPF استهلاكها داخليًا بلا تغيير شاشاته دفعة واحدة.
// - كل طلب يحمل فاعله صراحة (OfficeActorContext) — لا جلسة
//   عالمية ولا CurrentUser داخل الخدمة؛ تعدد المستخدمين يبدأ
//   من هنا، والصلاحية تُفحص بالفاعل الممرر لا بحالة خفية.
// - كل أمر كاتب يحمل مفتاح عدم تكرار (IdempotencyKey) حتى لا
//   يضاعف إعادة إرسال/انقطاع شبكة قيدًا ماليًا، وكل تعديل
//   يحمل رمز تزامن (ConcurrencyToken) فيُرفض التعديل على نسخة
//   قديمة بدل الكتابة فوق عمل غيرك بصمت.
// - النتائج مغلفة دائمًا (نجاح/خطأ برمز ثابت ورسالة عربية)
//   فلا تتسرب استثناءات داخلية لواجهة ويب ولا تُبنى رسائل
//   المستخدم على نص استثناء.
// - التنفيذ الفعلي فوق AppDbContext يأتي موجة لاحقة خدمةً
//   خدمة خلف هذه الواجهات، والشاشات تنتقل إليها تدريجيًا؛
//   حتى ذلك الحين لا شيء هنا يمس البيانات الحية.
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.WebApi
{
    /// <summary>
    /// فاعل طلب خدمة: من يطلب، بأي دور، داخل أي شركة/مكتب،
    /// وبأي مفتاح تتبع. CompanyKey يفصل بيانات الشركات عند
    /// تعددها مستقبلًا (اشتراك متعدد المكاتب) من أول يوم،
    /// وقيمته الحالية للمكتب الواحد ثابتة يمررها المضيف.
    /// </summary>
    public sealed record OfficeActorContext(
        int UserKey,
        string Username,
        UserRole Role,
        string CompanyKey,
        string CorrelationId)
    {
        public bool IsValid =>
            UserKey > 0
            && !string.IsNullOrWhiteSpace(Username)
            && !string.IsNullOrWhiteSpace(CompanyKey)
            && !string.IsNullOrWhiteSpace(CorrelationId);

        /// <summary>بناء سياق من فاعل المكتب الحالي (مسار WPF اليوم).</summary>
        public static OfficeActorContext? FromOfficeActor(
            OfficeActor actor, string companyKey, string? correlationId = null)
        {
            if (actor == null || !actor.HasSession)
                return null;
            return new OfficeActorContext(
                actor.UserKey!.Value,
                actor.Username!,
                actor.Role!.Value,
                companyKey,
                string.IsNullOrWhiteSpace(correlationId)
                    ? Guid.NewGuid().ToString("N")
                    : correlationId.Trim());
        }
    }

    /// <summary>رموز خطأ ثابتة تترجمها الواجهات، لا نصوص استثناءات.</summary>
    public enum OfficeServiceErrorCode
    {
        None = 0,
        Validation,
        Unauthorized,
        Forbidden,
        NotFound,
        Conflict,
        DuplicateRequest,
        Internal
    }

    /// <summary>مغلف نتيجة خدمة واحد لكل العمليات.</summary>
    public sealed record OfficeServiceResult<T>(
        bool Success,
        T? Value,
        OfficeServiceErrorCode ErrorCode,
        string? ErrorMessageArabic)
    {
        public static OfficeServiceResult<T> Ok(T value) =>
            new(true, value, OfficeServiceErrorCode.None, null);

        public static OfficeServiceResult<T> Fail(
            OfficeServiceErrorCode code, string messageArabic) =>
            new(false, default, code, messageArabic);
    }

    /// <summary>طلب صفحة قائمة: ترقيم صريح بسقف حجم يحمي الخادم والواجهة.</summary>
    public sealed record PageRequest(int Page, int PageSize)
    {
        public const int MaxPageSize = 200;

        public PageRequest Normalized() => new(
            Math.Max(1, Page),
            Math.Clamp(PageSize, 1, MaxPageSize));

        public int Skip
        {
            get
            {
                PageRequest n = Normalized();
                return (n.Page - 1) * n.PageSize;
            }
        }
    }

    /// <summary>صفحة نتائج بإجماليها الكلي لعرض الترقيم في أي واجهة.</summary>
    public sealed record PageResult<T>(
        IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize);

    /// <summary>
    /// أساس كل أمر كاتب: مفتاح عدم تكرار يولّده العميل مرة
    /// واحدة لكل قصد كتابة، فيعيد الخادم نتيجة التنفيذ الأول
    /// عند إعادة الإرسال بدل تنفيذ ثانٍ.
    /// </summary>
    public abstract record OfficeCommand(string IdempotencyKey)
    {
        public bool HasValidIdempotencyKey =>
            !string.IsNullOrWhiteSpace(IdempotencyKey)
            && IdempotencyKey.Trim().Length is >= 8 and <= 128;
    }

    /// <summary>
    /// أساس كل أمر معدِّل لسجل قائم: عدم تكرار + رمز نسخة
    /// السجل كما قرأه العميل (OfficeConcurrencyToken). تنفيذ
    /// على نسخة قديمة يُرفض Conflict داخل معاملة الكتابة.
    /// </summary>
    public abstract record VersionedOfficeCommand(
        string IdempotencyKey, string ConcurrencyToken)
        : OfficeCommand(IdempotencyKey)
    {
        public bool HasValidConcurrencyToken =>
            OfficeConcurrencyToken.TryParse(ConcurrencyToken, out _);
    }

    // ---------- DTOs قراءة (لا كيانات EF تعبر الحدود أبدًا) ----------

    public sealed record ClientSummaryDto(
        int ClientId,
        string ClientCode,
        string DisplayName,
        decimal Balance,
        bool IsArchived,
        string ConcurrencyToken);

    public sealed record ClientBalanceDto(
        int ClientId,
        decimal TotalIncome,
        decimal TotalExpense,
        decimal Balance);

    public sealed record TreasurySummaryDto(
        decimal Balance, DateTime AsOfUtc);

    /// <summary>
    /// حركة عميل للقراءة: النوع اسم ثابت (Income/Expense/
    /// CostOfPurchase/...) تترجمه الواجهة، والمبلغ كما هو
    /// محفوظ موجبًا والنوع يحدد اتجاهه في الرصيد.
    /// </summary>
    public sealed record ClientTransactionDto(
        int TransactionId,
        int ClientId,
        DateTime Date,
        string Type,
        decimal Amount,
        string Item,
        string? Notes,
        string PaymentCode,
        string ConcurrencyToken);

    /// <summary>
    /// ملف الفاعل كما تحتاجه أي واجهة (ويب/سطح مكتب) لبناء
    /// قوائمها: الدور وصلاحياته من مصفوفة PermissionService
    /// نفسها أسماءً ثابتة. عرض فقط — الإنفاذ دائمًا في الخدمة
    /// بالفاعل الممرر، لا بإخفاء زر في الواجهة.
    /// </summary>
    public sealed record ActorProfileDto(
        int UserKey,
        string Username,
        string Role,
        string RoleDisplayArabic,
        string CompanyKey,
        IReadOnlyList<string> Permissions)
    {
        public static ActorProfileDto? FromActor(OfficeActorContext? actor)
        {
            if (actor == null || !actor.IsValid)
                return null;
            return new ActorProfileDto(
                actor.UserKey,
                actor.Username,
                actor.Role.ToString(),
                PermissionService.RoleDisplayName(actor.Role),
                actor.CompanyKey,
                PermissionService.PermissionsOf(actor.Role)
                    .OrderBy(p => (int)p)
                    .Select(p => p.ToString())
                    .ToList());
        }
    }

    // ---------- أوامر كتابة ----------

    /// <summary>
    /// تسجيل حركة عميل (وارد/مصروف يدوي) — نفس ما تفعله شاشة
    /// حسابات العميل اليوم، لكن بعقد صريح: المبلغ موجب دائمًا
    /// والنوع يحدد الاتجاه، فلا مبلغ سالب ملتبس عبر الشبكة.
    /// </summary>
    public sealed record RecordClientTransactionCommand(
        string IdempotencyKey,
        int ClientId,
        bool IsIncome,
        decimal Amount,
        DateTime Date,
        string Item,
        string? Notes,
        string? PaymentCode) : OfficeCommand(IdempotencyKey);

    public sealed record RecordedTransactionDto(
        int TransactionId, int ClientId, decimal NewClientBalance,
        string? ConcurrencyToken = null);

    /// <summary>
    /// تعديل بيانات تواصل عميل قائم — نموذج الأمر المعدِّل
    /// برمز نسخة: null يترك الحقل كما هو، ونص فارغ يمسحه
    /// صراحة، فلا التباس بين «لم ألمسه» و«امسحه». حدود
    /// الأطوال نفسها في كيان العميل (هاتف 20، عنوان 200).
    /// </summary>
    public sealed record UpdateClientContactCommand(
        string IdempotencyKey,
        int ClientId,
        string ConcurrencyToken,
        string? PhoneNumber,
        string? Address)
        : VersionedOfficeCommand(IdempotencyKey, ConcurrencyToken);

    // ---------- واجهات الخدمة ----------

    /// <summary>قراءات المكتب: كلها بفاعل صريح وبلا أثر جانبي.</summary>
    public interface IOfficeReadService
    {
        Task<OfficeServiceResult<PageResult<ClientSummaryDto>>> ListClientsAsync(
            OfficeActorContext actor, PageRequest page,
            string? searchText, CancellationToken cancellationToken = default);

        Task<OfficeServiceResult<ClientBalanceDto>> GetClientBalanceAsync(
            OfficeActorContext actor, int clientId,
            CancellationToken cancellationToken = default);

        Task<OfficeServiceResult<TreasurySummaryDto>> GetTreasurySummaryAsync(
            OfficeActorContext actor,
            CancellationToken cancellationToken = default);

        Task<OfficeServiceResult<PageResult<ClientTransactionDto>>>
            ListClientTransactionsAsync(
                OfficeActorContext actor, int clientId, PageRequest page,
                CancellationToken cancellationToken = default);
    }

    /// <summary>كتابات المكتب: أوامر بعدم تكرار وصلاحية لكل أمر.</summary>
    public interface IOfficeCommandService
    {
        Task<OfficeServiceResult<RecordedTransactionDto>> RecordClientTransactionAsync(
            OfficeActorContext actor, RecordClientTransactionCommand command,
            CancellationToken cancellationToken = default);

        /// <summary>يعيد ملخص العميل برمز نسخته الجديد بعد التعديل.</summary>
        Task<OfficeServiceResult<ClientSummaryDto>> UpdateClientContactAsync(
            OfficeActorContext actor, UpdateClientContactCommand command,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// حراس حدود الخدمة النقية: فاعل صالح، صلاحية بالدور
    /// الممرر (مصفوفة PermissionService نفسها — لا مصفوفة
    /// ثانية للويب)، وأمر بمفتاح عدم تكرار صالح. التنفيذات
    /// تستدعيها أول سطر فلا تتفرع قواعد القبول بين مضيف وآخر.
    /// </summary>
    public static class OfficeServiceGuard
    {
        public static OfficeServiceResult<T>? CheckActor<T>(
            OfficeActorContext? actor)
        {
            if (actor == null || !actor.IsValid)
                return OfficeServiceResult<T>.Fail(
                    OfficeServiceErrorCode.Unauthorized,
                    "جلسة غير صالحة — سجّل الدخول من جديد.");
            return null;
        }

        public static OfficeServiceResult<T>? CheckPermission<T>(
            OfficeActorContext actor, AppPermission permission)
        {
            OfficeServiceResult<T>? actorFailure = CheckActor<T>(actor);
            if (actorFailure != null)
                return actorFailure;
            if (!PermissionService.Can(actor.Role, permission))
                return OfficeServiceResult<T>.Fail(
                    OfficeServiceErrorCode.Forbidden,
                    "دورك الحالي لا يسمح بهذا الإجراء.");
            return null;
        }

        public static OfficeServiceResult<T>? CheckCommand<T>(
            OfficeActorContext actor, OfficeCommand? command,
            AppPermission permission)
        {
            OfficeServiceResult<T>? failure =
                CheckPermission<T>(actor, permission);
            if (failure != null)
                return failure;
            if (command == null || !command.HasValidIdempotencyKey)
                return OfficeServiceResult<T>.Fail(
                    OfficeServiceErrorCode.Validation,
                    "طلب كتابة بلا مفتاح عدم تكرار صالح لا يُنفَّذ.");
            return null;
        }

        /// <summary>تحقق أمر حركة العميل قبل لمس أي بيانات.</summary>
        public static OfficeServiceResult<RecordedTransactionDto>?
            CheckRecordClientTransaction(
                OfficeActorContext actor,
                RecordClientTransactionCommand? command)
        {
            OfficeServiceResult<RecordedTransactionDto>? failure =
                CheckCommand<RecordedTransactionDto>(
                    actor, command, AppPermission.Create);
            if (failure != null)
                return failure;
            if (command!.ClientId <= 0)
                return OfficeServiceResult<RecordedTransactionDto>.Fail(
                    OfficeServiceErrorCode.Validation,
                    "حدّد العميل أولًا.");
            if (command.Amount <= 0)
                return OfficeServiceResult<RecordedTransactionDto>.Fail(
                    OfficeServiceErrorCode.Validation,
                    "المبلغ يجب أن يكون موجبًا، والنوع (وارد/مصروف) يحدد الاتجاه.");
            if (string.IsNullOrWhiteSpace(command.Item))
                return OfficeServiceResult<RecordedTransactionDto>.Fail(
                    OfficeServiceErrorCode.Validation,
                    "بند الحركة مطلوب.");
            return null;
        }

        /// <summary>
        /// حارس أمر معدِّل: صلاحية + مفتاح عدم تكرار + رمز
        /// نسخة بصيغة صالحة. مطابقة الرمز لنسخة السجل الحالية
        /// (Conflict) داخل معاملة الكتابة بـ
        /// OfficeConcurrencyToken.Check، لا هنا قبل القراءة.
        /// </summary>
        public static OfficeServiceResult<T>? CheckVersionedCommand<T>(
            OfficeActorContext actor, VersionedOfficeCommand? command,
            AppPermission permission)
        {
            OfficeServiceResult<T>? failure =
                CheckCommand<T>(actor, command, permission);
            if (failure != null)
                return failure;
            if (!command!.HasValidConcurrencyToken)
                return OfficeServiceResult<T>.Fail(
                    OfficeServiceErrorCode.Validation,
                    "طلب تعديل بلا رمز نسخة صالح لا يُنفَّذ — حدّث البيانات وحاول من جديد.");
            return null;
        }

        /// <summary>تحقق تعديل تواصل العميل قبل لمس أي بيانات.</summary>
        public static OfficeServiceResult<ClientSummaryDto>?
            CheckUpdateClientContact(
                OfficeActorContext actor,
                UpdateClientContactCommand? command)
        {
            OfficeServiceResult<ClientSummaryDto>? failure =
                CheckVersionedCommand<ClientSummaryDto>(
                    actor, command, AppPermission.Edit);
            if (failure != null)
                return failure;
            if (command!.ClientId <= 0)
                return OfficeServiceResult<ClientSummaryDto>.Fail(
                    OfficeServiceErrorCode.Validation,
                    "حدّد العميل أولًا.");
            if (command.PhoneNumber == null && command.Address == null)
                return OfficeServiceResult<ClientSummaryDto>.Fail(
                    OfficeServiceErrorCode.Validation,
                    "لا تغيير مطلوب — عدّل الهاتف أو العنوان أولًا.");
            if (command.PhoneNumber is { Length: > 20 }
                || command.Address is { Length: > 200 })
                return OfficeServiceResult<ClientSummaryDto>.Fail(
                    OfficeServiceErrorCode.Validation,
                    "الهاتف بحد أقصى 20 حرفًا والعنوان 200 حرف.");
            return null;
        }
    }
}
