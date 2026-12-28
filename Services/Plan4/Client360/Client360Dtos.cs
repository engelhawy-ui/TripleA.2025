// Client360Dtos.cs
// [خطة 4 — مسار 3/20] ملف عميل 360 درجة: عقود الإدخال (DTOs)
// فقط. منطق تجميعي نقي: لا قاعدة بيانات ولا واجهة ولا ملفات،
// والمستدعي مسؤول عن جلب البيانات وتحويلها إلى هذه الأشكال.
// BCL فقط، بلا أي اعتماد على نماذج البرنامج الداخلية، حتى يصلح
// التجميع لأي مصدر (قاعدة حالية، بوابة ويب لاحقًا، اختبارات).

namespace SimpleAccountingAppNew.Services.Plan4.Client360
{
    /// <summary>حالة عقد كما يراها ملف العميل.</summary>
    public enum Client360ContractStatus
    {
        Draft,
        Active,
        Suspended,
        Completed,
        Cancelled
    }

    /// <summary>حالة ترخيص/رخصة في ملف العميل.</summary>
    public enum Client360LicenseStatus
    {
        Draft,
        InProgress,
        Issued,
        Expired,
        Cancelled
    }

    /// <summary>حالة مشروع في ملف العميل.</summary>
    public enum Client360ProjectStatus
    {
        Planned,
        InProgress,
        OnHold,
        Completed,
        Cancelled
    }

    /// <summary>بيانات العميل الأساسية كما تُعرض في رأس الملف.</summary>
    public sealed record Client360ClientDto
    {
        public string Id { get; init; } = string.Empty;
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string? Phone { get; init; }
        public string? Email { get; init; }
        public bool IsActive { get; init; } = true;
    }

    /// <summary>
    /// مرحلة فوترة واحدة داخل العقد الموحد (مهمة 36): الشكل
    /// واحد لعقد الترخيص والإشراف والخدمة مهما اختلف مصدرها
    /// في القاعدة. المبلغ الفارغ يعني مرحلة معلومة الوجود
    /// مجهولة القيمة (جدول سداد نصي مثلًا) ولا يُعامل صفرًا،
    /// والمدفوع الفارغ يعني أن تخصيص السداد لهذه المرحلة
    /// غير مؤكد من المصدر — لا يعني أنه لم يُدفع شيء.
    /// تاريخ الفوترة/الاستحقاق الفعلي BilledDate منفصل عن
    /// تاريخ الاستحقاق DueDate حتى لا يتحول يوم الاستحقاق
    /// المحاسبي إلى موعد سداد مخترع.
    /// </summary>
    public sealed record Client360BillingPhaseDto
    {
        public string Id { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        /// <summary>مصدر المرحلة كما هو عند منشئها (دفعة أولى/استحقاق إشراف/جدول نصي...).</summary>
        public string Source { get; init; } = string.Empty;
        public string? Details { get; init; }
        public int Sequence { get; init; }
        public DateTime? DueDate { get; init; }
        public DateTime? BilledDate { get; init; }
        public decimal? Amount { get; init; }
        public decimal? PaidAmount { get; init; }
        /// <summary>هل صارت المرحلة مستحقة محاسبيًا فعلًا (استحقاق إشراف) لا مجدولة مستقبلًا؟</summary>
        public bool IsAccrued { get; init; }
    }

    /// <summary>
    /// عقد واحد موحد الشكل لكل أنواع عقود العميل، بمراحل
    /// فوترته إن عُرفت. المبالغ بالعملة المذكورة؛ العملة
    /// الفارغة تُجمَّع تحت مفتاح فارغ (غير محددة) ولا تُخلط
    /// بعملة معروفة ولا يُخترع لها اسم. المسودة والملغي
    /// يُعدّان ولا يدخلان الإجماليات المالية.
    /// </summary>
    public sealed record Client360ContractDto
    {
        public string Id { get; init; } = string.Empty;
        public string Number { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Kind { get; init; } = string.Empty;
        public Client360ContractStatus Status { get; init; } =
            Client360ContractStatus.Active;
        public DateTime? StartDate { get; init; }
        public DateTime? EndDate { get; init; }
        public decimal TotalAmount { get; init; }
        public decimal PaidAmount { get; init; }
        public string Currency { get; init; } = string.Empty;
        /// <summary>مراحل فوترة العقد الموحدة؛ فارغة = لا مراحل معروفة عند المصدر.</summary>
        public IReadOnlyList<Client360BillingPhaseDto>? BillingPhases
        { get; init; }
    }

    /// <summary>
    /// ترخيص/رخصة. لا مبلغ هنا عمدًا: أتعاب الترخيص تعيش في
    /// عقدها، وإعادتها هنا كانت ستضاعف المستحق. تاريخ الانتهاء
    /// يمرَّر جاهزًا (مكتوبًا أو مشتقًا عند المستدعي) ولا يُشتق هنا.
    /// </summary>
    public sealed record Client360LicenseDto
    {
        public string Id { get; init; } = string.Empty;
        public string Number { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Kind { get; init; } = string.Empty;
        public Client360LicenseStatus Status { get; init; } =
            Client360LicenseStatus.InProgress;
        public DateTime? IssueDate { get; init; }
        public DateTime? ExpiryDate { get; init; }
        public string? ContractId { get; init; }
    }

    /// <summary>
    /// مشروع. نسبة الإنجاز اختيارية: غيابها لا يعني صفرًا،
    /// فتُستبعد من المتوسط بدل سحبه لأسفل. المكتمل بلا نسبة
    /// يُحسب 100%، والملغي خارج المتوسط أصلًا.
    /// </summary>
    public sealed record Client360ProjectDto
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public Client360ProjectStatus Status { get; init; } =
            Client360ProjectStatus.InProgress;
        public decimal? ProgressPercent { get; init; }
        public DateTime? StartDate { get; init; }
        public DateTime? ExpectedEndDate { get; init; }
        public DateTime? ActualEndDate { get; init; }
        public string? ContractId { get; init; }
    }

    /// <summary>
    /// سطر رصيد مستقل عن العقود (عهدة، مبالغ مارّة، تسوية...).
    /// الاتجاه صريح: الموجب مستحق على العميل، والسالب رصيد
    /// لصالح العميل. على المستدعي ألا يمرّر باقي العقود هنا
    /// وإلا تكرّر المستحق؛ التجميع يعرض القسمين منفصلين ثم
    /// صافيًا واحدًا على هذا الأساس الموثق.
    /// </summary>
    public sealed record Client360BalanceDto
    {
        public string Id { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public decimal SignedAmount { get; init; }
        public string Currency { get; init; } = string.Empty;
        public DateTime? AsOfDate { get; init; }
    }

    /// <summary>نشاط/حركة في الخط الزمني للعميل.</summary>
    public sealed record Client360ActivityDto
    {
        public string Id { get; init; } = string.Empty;
        public DateTime OccurredAt { get; init; }
        public string Kind { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string? Details { get; init; }
        public string? RelatedKind { get; init; }
        public string? RelatedId { get; init; }
    }

    /// <summary>
    /// مستند في ملف العميل. المؤرشف/المغلق يُعدّ ولا ينبّه.
    /// غياب تاريخ الانتهاء يُعدّ كما هو ولا يُخترع له تاريخ.
    /// </summary>
    public sealed record Client360DocumentDto
    {
        public string Id { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Kind { get; init; } = string.Empty;
        public DateTime? UploadedAt { get; init; }
        public DateTime? ExpiryDate { get; init; }
        public bool IsArchived { get; init; }
    }

    /// <summary>
    /// مستحق مجدول (قسط/دفعة مستحقة بتاريخ). الباقي = المبلغ
    /// ناقص المدفوع منه؛ المسدد بالكامل أو الملغي لا ينبّه.
    /// هذا هو مصدر تنبيهات المستحقات، ولا يُشتق استحقاق من
    /// باقي عقد بلا تاريخ مجدول.
    /// </summary>
    public sealed record Client360DueItemDto
    {
        public string Id { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public DateTime DueDate { get; init; }
        public decimal Amount { get; init; }
        public decimal PaidAmount { get; init; }
        public string Currency { get; init; } = string.Empty;
        public bool IsCancelled { get; init; }
        public string? RelatedKind { get; init; }
        public string? RelatedId { get; init; }
    }

    /// <summary>حزمة الإدخال الكاملة لعميل واحد.</summary>
    public sealed record Client360Input
    {
        public Client360ClientDto Client { get; init; } = new();
        public IReadOnlyList<Client360ContractDto>? Contracts { get; init; }
        public IReadOnlyList<Client360LicenseDto>? Licenses { get; init; }
        public IReadOnlyList<Client360ProjectDto>? Projects { get; init; }
        public IReadOnlyList<Client360BalanceDto>? Balances { get; init; }
        public IReadOnlyList<Client360ActivityDto>? Activities { get; init; }
        public IReadOnlyList<Client360DocumentDto>? Documents { get; init; }
        public IReadOnlyList<Client360DueItemDto>? DueItems { get; init; }
    }

    /// <summary>
    /// خيارات التجميع. القيم الشاذة تُطبَّع (تُقيَّد بحدود
    /// معقولة) بدل أن تُسقط التجميع أو تنتج تنبيهات عبثية.
    /// </summary>
    public sealed record Client360Options
    {
        /// <summary>لحظة الحساب؛ كل المقارنات بتاريخها فقط.</summary>
        public DateTime AsOf { get; init; } = DateTime.Today;

        /// <summary>مستحق خلال هذا العدد من الأيام = قريب.</summary>
        public int DueSoonDays { get; init; } = 7;

        /// <summary>رخصة تنتهي خلال هذا العدد من الأيام = تنبيه.</summary>
        public int LicenseExpiryWarningDays { get; init; } = 60;

        /// <summary>مستند ينتهي خلال هذا العدد من الأيام = تنبيه.</summary>
        public int DocumentExpiryWarningDays { get; init; } = 30;

        /// <summary>أقصى أنشطة حديثة تُعرض (0 = لا عرض، والعدّ باقٍ).</summary>
        public int RecentActivityLimit { get; init; } = 20;
    }
}
