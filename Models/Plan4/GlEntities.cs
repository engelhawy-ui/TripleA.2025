using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Models.Plan4
{
    /// <summary>
    /// خطة 4 — موجة 3: كيانات EF لحفظ دفتر الأستاذ العام (GL):
    /// شجرة الحسابات، قيود اليومية وأسطرها، والفترات الشهرية.
    ///
    /// حدود هذه الموجة صريحة: لا تعديل على AppDbContext، ولا
    /// Migration، ولا تفعيل أو ربط ببيانات حية. الكيانات تدخل
    /// أي DbContext عام عندما يستدعي
    /// <see cref="GlEntityModelConfiguration.ConfigurePlan4GlEntities"/>
    /// من OnModelCreating، وربطها بـ AppDbContext والترحيل
    /// خطوة لاحقة منفصلة بقرارها.
    ///
    /// أسماء الجداول والأعمدة والفهارس وقيود الفحص مطابقة لخطة
    /// الحفظ المعتمدة (Plan4PersistencePlan: Plan4GlAccounts /
    /// Plan4GlJournalEntries / Plan4GlJournalLines)، وجدول
    /// الفترات Plan4GlPeriods إضافة هذه الموجة بنفس الاصطلاح.
    /// CompanyId على الجذور فقط وبلا مفتاح خارجي لجدول الشركات
    /// (مؤجل في الخطة حتى يُؤكَّد اسمه الفعلي)، وكل استعلام
    /// يُفلتر به. الفلوس decimal(18,2)، وRowVersion توكن تزامن
    /// متفائل يزيده المستودع عند كل تحديث.
    ///
    /// طبقة Models لا تعتمد على Services، لذا تعدادات الحفظ هنا
    /// مستقلة لكن قيمها الرقمية مطابقة عمدًا لتعدادات نطاق GL
    /// وفترة الإقفال (GlAccountType / GlSubledgerModule /
    /// GlDimensionRequirement / GlEntrySource / GlEntryStatus /
    /// Plan4PeriodStatus) حتى يكون التحويل في المستودع تحويل
    /// قيمة لا إعادة تفسير، ويحرس التطابق اختبار صريح.
    /// </summary>

    /// <summary>نوع الحساب — القيم مطابقة GlAccountType.</summary>
    public enum Plan4GlAccountType
    {
        Asset = 0,
        Liability = 1,
        Equity = 2,
        Revenue = 3,
        Expense = 4
    }

    /// <summary>الدفتر المساعد المالك لحساب رقابي — مطابقة GlSubledgerModule.</summary>
    public enum Plan4GlSubledgerModule
    {
        None = 0,
        Customers = 1,
        Suppliers = 2,
        EmployeeCustody = 3,
        Inventory = 4,
        FixedAssets = 5,
        Payroll = 6,
        Partners = 7,
        OwnersUnion = 8
    }

    /// <summary>الأبعاد الإلزامية على سطر الحساب — مطابقة GlDimensionRequirement.</summary>
    [Flags]
    public enum Plan4GlDimensionRequirement
    {
        None = 0,
        Project = 1,
        Client = 2,
        Supplier = 4,
        Employee = 8,
        CostCenter = 16,
        Contract = 32,
        Partner = 64,
        Association = 128,
        Fund = 256
    }

    /// <summary>مصدر القيد — القيم مطابقة GlEntrySource.</summary>
    public enum Plan4GlEntrySource
    {
        Manual = 0,
        Subledger = 1,
        Reversal = 2
    }

    /// <summary>حالة القيد — القيم مطابقة GlEntryStatus.</summary>
    public enum Plan4GlEntryStatus
    {
        Draft = 0,
        Posted = 1,
        Reversed = 2
    }

    /// <summary>حالة الفترة الشهرية — القيم مطابقة Plan4PeriodStatus.</summary>
    public enum Plan4GlPeriodStatus
    {
        Open = 0,
        Closed = 1,
        Reopened = 2
    }

    /// <summary>
    /// حساب واحد في شجرة GL. الأب صريح بـ ParentId لا مشتق من
    /// الكود؛ التجميعي (IsPostable=false) لا يقبل أسطرًا،
    /// والرقابي ورقة قابلة للترحيل من دفتره المساعد وحده.
    /// الكود فريد داخل الشركة وهو هوية الحساب في النطاق.
    /// </summary>
    [Table("Plan4GlAccounts")]
    public class GlAccountEntity
    {
        [Key]
        public long Id { get; set; }

        /// <summary>نطاق الشركة؛ مفتاح خارجي مؤجل كما في خطة الحفظ.</summary>
        public long CompanyId { get; set; }

        [Required]
        [MaxLength(32)]
        public string Code { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string NameAr { get; set; } = string.Empty;

        public Plan4GlAccountType AccountType { get; set; }

        public long? ParentId { get; set; }
        public virtual GlAccountEntity? Parent { get; set; }
        public virtual ICollection<GlAccountEntity> Children { get; set; } =
            new List<GlAccountEntity>();

        public bool IsPostable { get; set; } = true;
        public bool IsContra { get; set; }
        public bool IsActive { get; set; } = true;
        public bool IsControl { get; set; }
        public Plan4GlSubledgerModule ControlModule { get; set; }
        public Plan4GlDimensionRequirement RequiredDimensions { get; set; }

        /// <summary>توكن تزامن متفائل؛ يزيد عند كل تحديث.</summary>
        public long RowVersion { get; set; }

        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }

        public virtual ICollection<GlJournalLineEntity> Lines { get; set; } =
            new List<GlJournalLineEntity>();
    }

    /// <summary>
    /// قيد يومية واحد. رقم القيد فريد داخل الشركة، ومفتاح
    /// عدم التكرار (IdempotencyKey) فريد داخلها عند وجوده حتى
    /// لا يُرحَّل المستند المصدر مرتين بإعادة المحاولة. العكس
    /// مرتبط بأصله من الجهتين؛ المرحّل نهائي وتصحيحه عكس مرتبط
    /// (يفرضه المستودع، فلا يعبر عنه قيد صف واحد).
    /// </summary>
    [Table("Plan4GlJournalEntries")]
    public class GlJournalEntryEntity
    {
        [Key]
        public long Id { get; set; }

        public long CompanyId { get; set; }

        [Required]
        [MaxLength(64)]
        public string EntryNumber { get; set; } = string.Empty;

        public DateOnly EntryDate { get; set; }

        [Required]
        [MaxLength(500)]
        public string Description { get; set; } = string.Empty;

        public Plan4GlEntrySource Source { get; set; }
        public Plan4GlSubledgerModule SourceModule { get; set; }

        [MaxLength(128)]
        public string? SourceDocumentRef { get; set; }

        public Plan4GlEntryStatus Status { get; set; }

        /// <summary>في القيد العكسي: القيد الأصلي الذي يعكسه.</summary>
        public long? ReversalOfEntryId { get; set; }
        public virtual GlJournalEntryEntity? ReversalOfEntry { get; set; }

        /// <summary>في الأصل المعكوس: القيد العكسي الذي ألغاه.</summary>
        public long? ReversedByEntryId { get; set; }
        public virtual GlJournalEntryEntity? ReversedByEntry { get; set; }

        [MaxLength(500)]
        public string? ReversalReason { get; set; }

        [MaxLength(128)]
        public string? IdempotencyKey { get; set; }

        public DateTime? PostedAtUtc { get; set; }

        [MaxLength(128)]
        public string? CreatedByRef { get; set; }

        public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }

        public virtual ICollection<GlJournalLineEntity> Lines { get; set; } =
            new List<GlJournalLineEntity>();
    }

    /// <summary>
    /// سطر قيد واحد بجانب واحد فقط (مدين أو دائن، يفرضه قيد
    /// فحص) وأبعاد تحليلية نصية كما في الأساس بلا مفاتيح
    /// خارجية لجداول قائمة في هذه المرحلة. يرث نطاق الشركة من
    /// قيده فلا CompanyId هنا.
    /// </summary>
    [Table("Plan4GlJournalLines")]
    public class GlJournalLineEntity
    {
        [Key]
        public long Id { get; set; }

        public long EntryId { get; set; }
        public virtual GlJournalEntryEntity Entry { get; set; } = null!;

        /// <summary>ترتيب السطر داخل القيد بدءًا من 1.</summary>
        public int LineNumber { get; set; }

        public long AccountId { get; set; }
        public virtual GlAccountEntity Account { get; set; } = null!;

        [Precision(18, 2)]
        public decimal Debit { get; set; }

        [Precision(18, 2)]
        public decimal Credit { get; set; }

        [MaxLength(128)]
        public string? ProjectRef { get; set; }

        [MaxLength(128)]
        public string? ClientRef { get; set; }

        [MaxLength(128)]
        public string? SupplierRef { get; set; }

        [MaxLength(128)]
        public string? EmployeeRef { get; set; }

        [MaxLength(128)]
        public string? CostCenterRef { get; set; }

        [MaxLength(128)]
        public string? ContractRef { get; set; }

        [MaxLength(128)]
        public string? PartnerRef { get; set; }

        /// <summary>بُعد اتحاد الملاك (مهمة 60): مرجع الاتحاد.</summary>
        [MaxLength(128)]
        public string? AssociationRef { get; set; }

        /// <summary>بُعد صندوق الاتحاد (مهمة 60): تشغيل/احتياطي/وديعة.</summary>
        [MaxLength(128)]
        public string? FundRef { get; set; }

        [MaxLength(500)]
        public string? Memo { get; set; }
    }

    /// <summary>
    /// فترة شهرية واحدة داخل شركة: حالتها وعدادات الإقفال
    /// وإعادة الفتح وسبب آخر إعادة فتح وطالبها ومعتمدها.
    /// الفترة المقفلة لا تقبل ترحيلًا (يفرضه المستودع بتاريخ
    /// القيد)؛ الحزمة المجمدة وقائمة الفحص لهما جداولهما في
    /// موجتهما، فلا تُخزن هنا.
    /// </summary>
    [Table("Plan4GlPeriods")]
    public class GlPeriodEntity
    {
        [Key]
        public long Id { get; set; }

        public long CompanyId { get; set; }

        public int Year { get; set; }
        public int Month { get; set; }

        public Plan4GlPeriodStatus Status { get; set; } =
            Plan4GlPeriodStatus.Open;

        public int CloseCount { get; set; }
        public int ReopenCount { get; set; }

        public DateTime? ClosedAtUtc { get; set; }

        [MaxLength(128)]
        public string? ClosedByRef { get; set; }

        [MaxLength(500)]
        public string? LastReopenReason { get; set; }

        [MaxLength(128)]
        public string? LastReopenRequestedBy { get; set; }

        [MaxLength(128)]
        public string? LastReopenApprovedBy { get; set; }

        public long RowVersion { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    /// <summary>
    /// إعداد نموذج كيانات GL لأي DbContext عام: جداول وفهارس
    /// وقيود فحص ومفاتيح خارجية بأسماء خطة الحفظ نفسها.
    /// الاستدعاء من OnModelCreating هو نقطة الربط الوحيدة؛
    /// بلا استدعائه لا تدخل الكيانات النموذج ولا تُنشأ جداولها.
    /// </summary>
    public static class GlEntityModelConfiguration
    {
        public static ModelBuilder ConfigurePlan4GlEntities(
            this ModelBuilder modelBuilder)
        {
            if (modelBuilder is null)
                throw new ArgumentNullException(nameof(modelBuilder));

            modelBuilder.Entity<GlAccountEntity>(e =>
            {
                e.ToTable("Plan4GlAccounts", t =>
                {
                    t.HasCheckConstraint(
                        "CK_Plan4GlAccounts_ControlModule",
                        "(NOT \"IsControl\" AND \"ControlModule\" = 0) OR " +
                        "(\"IsControl\" AND \"ControlModule\" <> 0 " +
                        "AND \"IsPostable\")");
                    t.HasCheckConstraint(
                        "CK_Plan4GlAccounts_DimensionsOnLeaves",
                        "\"IsPostable\" OR \"RequiredDimensions\" = 0");
                    t.HasCheckConstraint(
                        "CK_Plan4GlAccounts_NotOwnParent",
                        "\"ParentId\" IS NULL OR \"ParentId\" <> \"Id\"");
                });
                e.HasKey(x => x.Id);
                e.Property(x => x.Code).IsRequired().HasMaxLength(32);
                e.Property(x => x.NameAr).IsRequired().HasMaxLength(200);
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.CompanyId, x.Code })
                    .IsUnique()
                    .HasDatabaseName("UX_Plan4GlAccounts_Company_Code");
                e.HasIndex(x => x.ParentId)
                    .HasDatabaseName("IX_Plan4GlAccounts_Parent");
                e.HasIndex(x => new { x.CompanyId, x.AccountType, x.IsActive })
                    .HasDatabaseName(
                        "IX_Plan4GlAccounts_Company_Type_Active");
                e.HasIndex(x => new { x.CompanyId, x.ControlModule })
                    .HasFilter("\"IsControl\"")
                    .HasDatabaseName("IX_Plan4GlAccounts_ControlModule");
                e.HasOne(x => x.Parent)
                    .WithMany(x => x.Children)
                    .HasForeignKey(x => x.ParentId)
                    .HasConstraintName("FK_Plan4GlAccounts_Parent")
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<GlJournalEntryEntity>(e =>
            {
                e.ToTable("Plan4GlJournalEntries", t =>
                {
                    t.HasCheckConstraint(
                        "CK_Plan4GlJournalEntries_SubledgerSource",
                        "\"Source\" <> 1 OR (\"SourceModule\" <> 0 AND " +
                        "\"SourceDocumentRef\" IS NOT NULL)");
                    t.HasCheckConstraint(
                        "CK_Plan4GlJournalEntries_ReversalLink",
                        "(\"Source\" = 2 AND \"ReversalOfEntryId\" IS NOT NULL " +
                        "AND \"ReversalReason\" IS NOT NULL) OR " +
                        "(\"Source\" <> 2 AND \"ReversalOfEntryId\" IS NULL)");
                    t.HasCheckConstraint(
                        "CK_Plan4GlJournalEntries_ReversedStatus",
                        "(\"Status\" = 2 AND \"ReversedByEntryId\" IS NOT NULL) " +
                        "OR (\"Status\" <> 2 AND \"ReversedByEntryId\" IS NULL)");
                });
                e.HasKey(x => x.Id);
                e.Property(x => x.EntryNumber).IsRequired().HasMaxLength(64);
                e.Property(x => x.Description).IsRequired().HasMaxLength(500);
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.CompanyId, x.EntryNumber })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4GlJournalEntries_Company_Number");
                e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey })
                    .IsUnique()
                    .HasFilter("\"IdempotencyKey\" IS NOT NULL")
                    .HasDatabaseName(
                        "UX_Plan4GlJournalEntries_Idempotency");
                e.HasIndex(x => x.ReversedByEntryId)
                    .IsUnique()
                    .HasFilter("\"ReversedByEntryId\" IS NOT NULL")
                    .HasDatabaseName(
                        "UX_Plan4GlJournalEntries_ReversedBy");
                e.HasIndex(x => new { x.CompanyId, x.EntryDate, x.Status })
                    .HasDatabaseName(
                        "IX_Plan4GlJournalEntries_Company_Date_Status");
                e.HasIndex(x => new
                    {
                        x.CompanyId, x.SourceModule, x.SourceDocumentRef
                    })
                    .HasDatabaseName(
                        "IX_Plan4GlJournalEntries_SourceDocument");
                // بلا تنقّل عكسي: علاقتان ذاتيتان بمجموعتين
                // عكسيتين تفتحان دورات حذف متسلسل لا معنى لها.
                e.HasOne(x => x.ReversalOfEntry)
                    .WithMany()
                    .HasForeignKey(x => x.ReversalOfEntryId)
                    .HasConstraintName(
                        "FK_Plan4GlJournalEntries_ReversalOf")
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.ReversedByEntry)
                    .WithMany()
                    .HasForeignKey(x => x.ReversedByEntryId)
                    .HasConstraintName(
                        "FK_Plan4GlJournalEntries_ReversedBy")
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<GlJournalLineEntity>(e =>
            {
                e.ToTable("Plan4GlJournalLines", t =>
                {
                    t.HasCheckConstraint(
                        "CK_Plan4GlJournalLines_OneSide",
                        "(CAST(\"Debit\" AS NUMERIC) > 0 AND CAST(\"Credit\" AS NUMERIC) = 0) OR " +
                        "(CAST(\"Credit\" AS NUMERIC) > 0 AND CAST(\"Debit\" AS NUMERIC) = 0)");
                });
                e.HasKey(x => x.Id);
                e.Property(x => x.Debit).HasPrecision(18, 2);
                e.Property(x => x.Credit).HasPrecision(18, 2);
                e.HasIndex(x => new { x.EntryId, x.LineNumber })
                    .IsUnique()
                    .HasDatabaseName("UX_Plan4GlJournalLines_Entry_Line");
                e.HasIndex(x => new { x.AccountId, x.EntryId })
                    .HasDatabaseName(
                        "IX_Plan4GlJournalLines_Account_Entry");
                // مغطي لميزان المراجعة (خطة 4، مهمة 81): تجميع
                // مدين/دائن لكل حساب بلا قراءة الجدول كله
                // (قياس وهمي 600k سطر: ~3.4s ← ~118ms).
                e.HasIndex(x => new { x.AccountId, x.Debit, x.Credit })
                    .HasDatabaseName(
                        "IX_Plan4GlJournalLines_Account_Debit_Credit");
                e.HasIndex(x => new { x.ClientRef, x.ProjectRef })
                    .HasFilter("\"ClientRef\" IS NOT NULL")
                    .HasDatabaseName(
                        "IX_Plan4GlJournalLines_Client_Project");
                // الحذف المتسلسل للمسودات فقط عمليًا؛ المستودع
                // يمنع حذف المرحّل أصلًا.
                e.HasOne(x => x.Entry)
                    .WithMany(x => x.Lines)
                    .HasForeignKey(x => x.EntryId)
                    .HasConstraintName("FK_Plan4GlJournalLines_Entry")
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.Account)
                    .WithMany(x => x.Lines)
                    .HasForeignKey(x => x.AccountId)
                    .HasConstraintName("FK_Plan4GlJournalLines_Account")
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<GlPeriodEntity>(e =>
            {
                e.ToTable("Plan4GlPeriods", t =>
                {
                    t.HasCheckConstraint(
                        "CK_Plan4GlPeriods_YearMonth",
                        "\"Year\" >= 2000 AND \"Year\" <= 2100 AND " +
                        "\"Month\" >= 1 AND \"Month\" <= 12");
                    t.HasCheckConstraint(
                        "CK_Plan4GlPeriods_Counts",
                        "\"CloseCount\" >= 0 AND \"ReopenCount\" >= 0");
                });
                e.HasKey(x => x.Id);
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.CompanyId, x.Year, x.Month })
                    .IsUnique()
                    .HasDatabaseName("UX_Plan4GlPeriods_Company_YearMonth");
                e.HasIndex(x => new { x.CompanyId, x.Status })
                    .HasDatabaseName("IX_Plan4GlPeriods_Company_Status");
            });

            return modelBuilder;
        }
    }
}
