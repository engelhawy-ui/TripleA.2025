// خطة 4 — مهمتا 76 و77: كيانات EF لبوابة العميل/المالك/الاتحاد
// وواجهة API المنفصلة: منح وصول، طلبات عميل، إشعارات دفع،
// طلبات صيانة، مستندات منشورة للعميل، سجلات عدم تكرار، وسجل
// تدقيق إلحاقي بسلسلة بصمات.
//
// حدود صريحة:
// - الجداول جديدة فقط (Plan4Portal*) بلا مساس بأي جدول قائم،
//   وتدخل أي DbContext عبر ConfigurePlan4PortalEntities؛
//   ينشئها Migration ‏20261228130000_AddPlan4PortalTables
//   (السبعة الأصلية + جدول إعلانات الاتحاد، إذ لا مصدر
//   إعلانات تشغيليًا قائمًا في النموذج).
// - المزوّد محايد: نفس النموذج يعمل على SQLite حاليًا وعلى
//   PostgreSQL (Npgsql) بعد القطع، بلا أي سلسلة اتصال أو سرّ
//   في هذه الطبقة. البوابة نفسها لا ترى DbContext أصلًا؛
//   الوصول الوحيد عبر خدمة API ومخزنها (EfPortalStore).
// - كل صف مربوط بشركته (TenantKey) ونطاقه (عميل، أو اتحاد
//   ووحدة) وفهارس مركبة تبدأ بالشركة والنطاق، فالفلترة
//   الصفية مدعومة بفهرس لا بمسح جدول.
// - لا حمولة خام حساسة: سجل عدم التكرار بصمة ومرجع نتيجة
//   فقط، والتدقيق بلا نص طلب ولا مبلغ ولا مرجع دفع.
// - الفلوس decimal(18,2)، والتواريخ UTC، وRowVersion توكن
//   تزامن يزيده المخزن عند كل تحديث.
using System;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Models.Plan4
{
    /// <summary>منحة وصول بوابة محفوظة: فاعل × نطاق × صلاحيات × مدة.</summary>
    public sealed class Plan4PortalGrantEntity
    {
        public string Id { get; set; } = string.Empty;
        public string TenantKey { get; set; } = string.Empty;
        public string PrincipalId { get; set; } = string.Empty;
        /// <summary>قيمة PortalPrincipalKind رقميًا.</summary>
        public int PrincipalKind { get; set; }
        public string? ClientId { get; set; }
        public string? UnionId { get; set; }
        public string? UnitId { get; set; }
        /// <summary>قيمة PortalPermission (أعلام) رقميًا.</summary>
        public long Permissions { get; set; }
        public DateTime IssuedAtUtc { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
        public DateTime? RevokedAtUtc { get; set; }
        public int RowVersion { get; set; }
    }

    /// <summary>طلب عميل أرسله من بوابته إلى المكتب.</summary>
    public sealed class Plan4PortalClientRequestEntity
    {
        public string Id { get; set; } = string.Empty;
        public string TenantKey { get; set; } = string.Empty;
        public string ClientId { get; set; } = string.Empty;
        public string PrincipalId { get; set; } = string.Empty;
        /// <summary>قيمة PortalClientRequestCategory رقميًا.</summary>
        public int Category { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        /// <summary>قيمة PortalClientRequestStatus رقميًا.</summary>
        public int Status { get; set; }
        public string? OfficeReply { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public int RowVersion { get; set; }
    }

    /// <summary>
    /// إشعار دفع من العميل: قيد التحقق فقط، بلا أي أثر على
    /// رصيد أو قيد حتى يعتمده المكتب في مساره الداخلي.
    /// </summary>
    public sealed class Plan4PortalPaymentNotificationEntity
    {
        public string Id { get; set; } = string.Empty;
        public string TenantKey { get; set; } = string.Empty;
        public string ClientId { get; set; } = string.Empty;
        public string PrincipalId { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Currency { get; set; } = string.Empty;
        /// <summary>يوم الدفع تقويمي (مهمة 46): كان
        /// DateTime وكاتبوه يقطعون الوقت بـ.Date، فصار
        /// DateOnly صريحًا؛ عموده TEXT كما كان.</summary>
        public DateOnly PaidOn { get; set; }
        public string Method { get; set; } = string.Empty;
        public string? Reference { get; set; }
        /// <summary>قيمة PortalPaymentNotificationStatus رقميًا.</summary>
        public int Status { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public int RowVersion { get; set; }
    }

    /// <summary>طلب صيانة من عضو اتحاد لوحدته.</summary>
    public sealed class Plan4PortalMaintenanceRequestEntity
    {
        public string Id { get; set; } = string.Empty;
        public string TenantKey { get; set; } = string.Empty;
        public string UnionId { get; set; } = string.Empty;
        public string UnitId { get; set; } = string.Empty;
        public string PrincipalId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        /// <summary>قيمة PortalMaintenancePriority رقميًا.</summary>
        public int Priority { get; set; }
        /// <summary>قيمة PortalMaintenanceStatus رقميًا.</summary>
        public int Status { get; set; }
        public string? LatestNote { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public int RowVersion { get; set; }
    }

    /// <summary>
    /// مستند منشور لعميل بعينه. لا مسار ملف على الخادم هنا:
    /// مفتاح تخزين معتم يبدّله المضيف بتذكرة تنزيل قصيرة
    /// العمر بعد فحص الصلاحية، فلا رابط دائم ولا مسار مكشوف.
    /// </summary>
    public sealed class Plan4PortalDocumentEntity
    {
        public string Id { get; set; } = string.Empty;
        public string TenantKey { get; set; } = string.Empty;
        public string ClientId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        /// <summary>مفتاح معتم في مخزن ملفات الخادم، لا مسار.</summary>
        public string StorageKey { get; set; } = string.Empty;
        public DateTime UploadedAtUtc { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
        public int RowVersion { get; set; }
    }

    /// <summary>
    /// إعلان اتحاد منشور لأعضائه عبر البوابة. لا كيان إعلانات
    /// تشغيليًا في النموذج القائم، فهذا جدول البوابة الثامن:
    /// النشر فعل مكتب/مجلس، والقراءة لأعضاء الاتحاد وحدهم
    /// بصلاحية ReadUnionAnnouncements ونطاق الاتحاد.
    /// </summary>
    public sealed class Plan4PortalAnnouncementEntity
    {
        public string Id { get; set; } = string.Empty;
        public string TenantKey { get; set; } = string.Empty;
        public string UnionId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public DateTime PublishedAtUtc { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
        public int RowVersion { get; set; }
    }

    /// <summary>
    /// سجل عدم تكرار محفوظ: بصمة حمولة ومرجع نتيجة فقط.
    /// القيد الفريد (شركة × فاعل × عملية × مفتاح) هو الحارس
    /// الأخير ضد تنفيذين متزامنين بالمفتاح نفسه على أي
    /// مزوّد، ويُحفظ في معاملة الكتابة نفسها.
    /// </summary>
    public sealed class Plan4PortalIdempotencyEntity
    {
        public string Id { get; set; } = string.Empty;
        public string TenantKey { get; set; } = string.Empty;
        public string PrincipalId { get; set; } = string.Empty;
        public string Operation { get; set; } = string.Empty;
        public string Key { get; set; } = string.Empty;
        public string Fingerprint { get; set; } = string.Empty;
        /// <summary>قيمة PortalIdempotencyState رقميًا.</summary>
        public int State { get; set; }
        public string? ResultReference { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? CompletedAtUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
        /// <summary>توكن تزامن (مهمة 46): انتقال حالة
        /// عدم التكرار من عمليتين يتعارض لا يدوس.</summary>
        public int RowVersion { get; set; }
    }

    /// <summary>
    /// سطر تدقيق إلحاقي لكل عملية API: سماحًا ورفضًا وكتابة
    /// وإعادة. سلسلة بصمات (كل سطر يبصم سابقه) تكشف أي حذف
    /// أو تعديل لاحق، والقيد الفريد (شركة × تسلسل) يمنع
    /// تفرّع السلسلة. لا نصوص طلبات ولا مبالغ ولا أسرار هنا.
    /// </summary>
    public sealed class Plan4PortalAuditEntity
    {
        public string Id { get; set; } = string.Empty;
        public string TenantKey { get; set; } = string.Empty;
        public long Sequence { get; set; }
        public DateTime AtUtc { get; set; }
        public string PrincipalId { get; set; } = string.Empty;
        /// <summary>قيمة PortalPrincipalKind رقميًا.</summary>
        public int PrincipalKind { get; set; }
        public string Operation { get; set; } = string.Empty;
        /// <summary>قيمة PortalResourceKind رقميًا.</summary>
        public int ResourceKind { get; set; }
        /// <summary>قيمة PortalAction رقميًا.</summary>
        public int Action { get; set; }
        public string? ClientId { get; set; }
        public string? UnionId { get; set; }
        public string? UnitId { get; set; }
        public string? ResourceId { get; set; }
        public bool Allowed { get; set; }
        /// <summary>قيمة PortalErrorCode رقميًا.</summary>
        public int ErrorCode { get; set; }
        public bool IsIdempotentReplay { get; set; }
        public string CorrelationId { get; set; } = string.Empty;
        public string PreviousHash { get; set; } = string.Empty;
        public string Hash { get; set; } = string.Empty;
    }

    /// <summary>تهيئة جداول البوابة في أي DbContext (SQLite أو PostgreSQL).</summary>
    public static class Plan4PortalModelConfiguration
    {
        public static ModelBuilder ConfigurePlan4PortalEntities(
            this ModelBuilder modelBuilder)
        {
            if (modelBuilder == null)
                throw new ArgumentNullException(nameof(modelBuilder));

            modelBuilder.Entity<Plan4PortalGrantEntity>(e =>
            {
                e.ToTable("Plan4PortalGrants");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasMaxLength(64);
                e.Property(x => x.TenantKey).HasMaxLength(64).IsRequired();
                e.Property(x => x.PrincipalId).HasMaxLength(128).IsRequired();
                e.Property(x => x.ClientId).HasMaxLength(64);
                e.Property(x => x.UnionId).HasMaxLength(64);
                e.Property(x => x.UnitId).HasMaxLength(64);
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.TenantKey, x.PrincipalId });
                e.HasIndex(x => new { x.TenantKey, x.ClientId });
                e.HasIndex(x => new { x.TenantKey, x.UnionId, x.UnitId });
            });

            modelBuilder.Entity<Plan4PortalClientRequestEntity>(e =>
            {
                e.ToTable("Plan4PortalClientRequests");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasMaxLength(64);
                e.Property(x => x.TenantKey).HasMaxLength(64).IsRequired();
                e.Property(x => x.ClientId).HasMaxLength(64).IsRequired();
                e.Property(x => x.PrincipalId).HasMaxLength(128).IsRequired();
                e.Property(x => x.Subject).HasMaxLength(200).IsRequired();
                e.Property(x => x.Body).HasMaxLength(4000).IsRequired();
                e.Property(x => x.OfficeReply).HasMaxLength(4000);
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.TenantKey, x.ClientId, x.CreatedAtUtc });
            });

            modelBuilder.Entity<Plan4PortalPaymentNotificationEntity>(e =>
            {
                e.ToTable("Plan4PortalPaymentNotifications");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasMaxLength(64);
                e.Property(x => x.TenantKey).HasMaxLength(64).IsRequired();
                e.Property(x => x.ClientId).HasMaxLength(64).IsRequired();
                e.Property(x => x.PrincipalId).HasMaxLength(128).IsRequired();
                e.Property(x => x.Amount).HasPrecision(18, 2);
                e.Property(x => x.Currency).HasMaxLength(3).IsRequired();
                e.Property(x => x.Method).HasMaxLength(100).IsRequired();
                e.Property(x => x.Reference).HasMaxLength(100);
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.TenantKey, x.ClientId, x.CreatedAtUtc });
                e.HasCheckConstraint(
                    "CK_Plan4PortalPaymentNotifications_AmountPositive",
                    // SQLite يخزّن decimal نصًا؛ مقارنة نصية
                    // كانت تمرّر الصفر، فالصبّ الرقمي صريح.
                    "CAST(\"Amount\" AS NUMERIC) > 0");
            });

            modelBuilder.Entity<Plan4PortalMaintenanceRequestEntity>(e =>
            {
                e.ToTable("Plan4PortalMaintenanceRequests");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasMaxLength(64);
                e.Property(x => x.TenantKey).HasMaxLength(64).IsRequired();
                e.Property(x => x.UnionId).HasMaxLength(64).IsRequired();
                e.Property(x => x.UnitId).HasMaxLength(64).IsRequired();
                e.Property(x => x.PrincipalId).HasMaxLength(128).IsRequired();
                e.Property(x => x.Title).HasMaxLength(200).IsRequired();
                e.Property(x => x.Description).HasMaxLength(4000).IsRequired();
                e.Property(x => x.LatestNote).HasMaxLength(2000);
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new
                {
                    x.TenantKey, x.UnionId, x.UnitId, x.CreatedAtUtc
                });
            });

            modelBuilder.Entity<Plan4PortalDocumentEntity>(e =>
            {
                e.ToTable("Plan4PortalDocuments");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasMaxLength(64);
                e.Property(x => x.TenantKey).HasMaxLength(64).IsRequired();
                e.Property(x => x.ClientId).HasMaxLength(64).IsRequired();
                e.Property(x => x.Title).HasMaxLength(300).IsRequired();
                e.Property(x => x.Kind).HasMaxLength(64).IsRequired();
                e.Property(x => x.ContentType).HasMaxLength(128).IsRequired();
                e.Property(x => x.StorageKey).HasMaxLength(256).IsRequired();
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.TenantKey, x.ClientId, x.UploadedAtUtc });
            });

            modelBuilder.Entity<Plan4PortalAnnouncementEntity>(e =>
            {
                e.ToTable("Plan4PortalAnnouncements");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasMaxLength(64);
                e.Property(x => x.TenantKey).HasMaxLength(64).IsRequired();
                e.Property(x => x.UnionId).HasMaxLength(64).IsRequired();
                e.Property(x => x.Title).HasMaxLength(300).IsRequired();
                e.Property(x => x.Body).HasMaxLength(8000).IsRequired();
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new
                {
                    x.TenantKey, x.UnionId, x.PublishedAtUtc
                });
            });

            modelBuilder.Entity<Plan4PortalIdempotencyEntity>(e =>
            {
                e.ToTable("Plan4PortalIdempotencyRecords");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasMaxLength(64);
                e.Property(x => x.TenantKey).HasMaxLength(64).IsRequired();
                e.Property(x => x.PrincipalId).HasMaxLength(128).IsRequired();
                e.Property(x => x.Operation).HasMaxLength(64).IsRequired();
                e.Property(x => x.Key).HasMaxLength(128).IsRequired();
                e.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
                e.Property(x => x.ResultReference).HasMaxLength(64);
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new
                {
                    x.TenantKey, x.PrincipalId, x.Operation, x.Key
                }).IsUnique();
                e.HasIndex(x => x.ExpiresAtUtc);
            });

            modelBuilder.Entity<Plan4PortalAuditEntity>(e =>
            {
                e.ToTable("Plan4PortalAuditEntries");
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).HasMaxLength(64);
                e.Property(x => x.TenantKey).HasMaxLength(64).IsRequired();
                e.Property(x => x.PrincipalId).HasMaxLength(128).IsRequired();
                e.Property(x => x.Operation).HasMaxLength(64).IsRequired();
                e.Property(x => x.ClientId).HasMaxLength(64);
                e.Property(x => x.UnionId).HasMaxLength(64);
                e.Property(x => x.UnitId).HasMaxLength(64);
                e.Property(x => x.ResourceId).HasMaxLength(64);
                e.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
                e.Property(x => x.PreviousHash).HasMaxLength(64).IsRequired();
                e.Property(x => x.Hash).HasMaxLength(64).IsRequired();
                e.HasIndex(x => new { x.TenantKey, x.Sequence }).IsUnique();
                e.HasIndex(x => new { x.TenantKey, x.PrincipalId, x.AtUtc });
            });

            return modelBuilder;
        }
    }
}
