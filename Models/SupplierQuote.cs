using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>حالة طلب عروض الموردين (بند 13).</summary>
    public static class SupplierQuoteRequestStates
    {
        public const string Open = "مفتوح";
        public const string Decided = "اعتُمد عرض";
        public const string Closed = "مغلق";
        public static readonly string[] All = { Open, Decided, Closed };
    }

    /// <summary>
    /// أساس الضريبة كما ورد في العرض. «غير مذكور» حالة صريحة
    /// تظهر ولا تُحسب صفرًا (شرط سند الملزم).
    /// </summary>
    public static class SupplierQuoteTaxBases
    {
        public const string Included = "شامل الضريبة";
        public const string Excluded = "غير شامل الضريبة";
        public const string NotStated = "غير مذكور";
        public static readonly string[] All =
            { Included, Excluded, NotStated };
    }

    public static class SupplierQuoteEventTypes
    {
        public const string RequestCreated = "RequestCreated";
        public const string QuoteAdded = "QuoteAdded";
        public const string QuoteEdited = "QuoteEdited";
        public const string QuoteSuperseded = "QuoteSuperseded";
        public const string DecisionApproved = "DecisionApproved";
        public const string Closed = "Closed";
        public const string Reopened = "Reopened";

        public static string DisplayName(string? type) => type switch
        {
            RequestCreated => "إنشاء طلب العروض",
            QuoteAdded => "إضافة عرض مورد",
            QuoteEdited => "تعديل عرض",
            QuoteSuperseded => "إصدار جديد من عرض",
            DecisionApproved => "اعتماد اختيار العرض",
            Closed => "إغلاق الطلب",
            Reopened => "إعادة فتح الطلب",
            _ => type ?? string.Empty
        };
    }

    /// <summary>
    /// طلب/احتياج واحد يجمع عروض الموردين (بند 13): بند
    /// ومواصفة وكمية ووحدة واحدة للمقارنة. الاختيار المعتمد
    /// وسببه ومعتمِده موثقة هنا وفي حدث إلحاقي؛ المقارنة
    /// والاختيار لا ينشئان أي قيد مالي أو فاتورة أو التزام.
    /// </summary>
    [Table("SupplierQuoteRequests")]
    public class SupplierQuoteRequest
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string ItemName { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? Specification { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal Quantity { get; set; } = 1m;

        [Required]
        [MaxLength(50)]
        public string Unit { get; set; } = string.Empty;

        public DateTime? NeededByDate { get; set; }
        public int? SiteProjectId { get; set; }
        public int? ClientId { get; set; }

        [Required]
        [MaxLength(20)]
        public string State { get; set; } =
            SupplierQuoteRequestStates.Open;

        // قرار الاختيار المعتمد (لقطة من حدث الاعتماد)
        public int? SelectedQuoteId { get; set; }

        [MaxLength(1000)]
        public string? DecisionReason { get; set; }

        public DateTime? DecidedAtUtc { get; set; }
        public int? DecidedByUserKey { get; set; }

        [MaxLength(100)]
        public string? DecidedByUsername { get; set; }

        /// <summary>اعتماد ذاتي عند غياب معتمد آخر — يظهر «اعتماد ذاتي».</summary>
        public bool DecisionWasSelfApproval { get; set; }

        [MaxLength(1000)]
        public string? SelfApprovalReason { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public int? CreatedByUserKey { get; set; }

        [MaxLength(100)]
        public string? CreatedByUsername { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        public virtual SiteProject? SiteProject { get; set; }
        public virtual Client? Client { get; set; }
        public virtual SupplierQuote? SelectedQuote { get; set; }
        public virtual ICollection<SupplierQuote> Quotes { get; set; } =
            new List<SupplierQuote>();
    }

    /// <summary>
    /// عرض مورد مكتفٍ بذاته (شرط سند): سعر وحدة + وحدة +
    /// أساس ضريبة + نقل كما وردت؛ المقارنة لا تقرأ دفتر
    /// الأسعار المحلي غير المتزامن إطلاقًا. مبلغ فارغ =
    /// «غير مذكور» لا صفر؛ وصفر صريح = لا نقل/لا خصم كما كُتب.
    /// التعديل مسموح حتى يدخل العرض مقارنة اتُّخذ عليها
    /// قرار، وبعدها إصدار جديد يستبدله ولا يمس القديم.
    /// </summary>
    [Table("SupplierQuotes")]
    public class SupplierQuote
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int RequestId { get; set; }

        [Required]
        public int SupplierId { get; set; }

        public DateTime QuoteDate { get; set; } = DateTime.Today;

        [MaxLength(100)]
        public string? SupplierQuoteNumber { get; set; }

        /// <summary>صالح حتى؛ فارغ = صلاحية غير مذكورة لا سارٍ للأبد.</summary>
        public DateTime? ValidUntil { get; set; }

        /// <summary>النقل كما ورد؛ فارغ = غير مذكور، وصفر = شامل/لا نقل.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal? TransportAmount { get; set; }

        [Required]
        [MaxLength(50)]
        public string TaxBasis { get; set; } =
            SupplierQuoteTaxBases.NotStated;

        /// <summary>مبلغ الضريبة عند «غير شامل»؛ فارغ = غير مذكور.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal? TaxAmount { get; set; }

        /// <summary>الخصم كما ورد؛ فارغ = غير مذكور، وصفر = لا خصم.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal? DiscountAmount { get; set; }

        public int? DeliveryDays { get; set; }

        [MaxLength(500)]
        public string? PaymentTerms { get; set; }

        [MaxLength(500)]
        public string? FileReference { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        /// <summary>العرض السابق الذي يستبدله هذا الإصدار إن وُجد.</summary>
        public int? SupersedesQuoteId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public int? CreatedByUserKey { get; set; }

        [MaxLength(100)]
        public string? CreatedByUsername { get; set; }

        [MaxLength(100)]
        public string? LastModifiedByUsername { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        public virtual SupplierQuoteRequest Request { get; set; } = null!;
        public virtual SupplierOrContractor Supplier { get; set; } = null!;
        public virtual SupplierQuote? SupersedesQuote { get; set; }
        public virtual ICollection<SupplierQuoteLine> Lines { get; set; } =
            new List<SupplierQuoteLine>();
    }

    /// <summary>سطر عرض: وصف ووحدة وكمية وسعر وحدة كما وردت.</summary>
    [Table("SupplierQuoteLines")]
    public class SupplierQuoteLine
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int QuoteId { get; set; }

        public int SortOrder { get; set; }

        [Required]
        [MaxLength(500)]
        public string Description { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string Unit { get; set; } = string.Empty;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal Quantity { get; set; } = 1m;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal UnitPrice { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        public virtual SupplierQuote Quote { get; set; } = null!;
    }

    /// <summary>
    /// حدث طلب عروض إلحاقي بمفتاح GUID يُدمج اتحادًا: إضافة/
    /// تعديل/استبدال عرض واعتماد الاختيار بسببه — والاعتماد
    /// الذاتي معلَّم بسببه فيظهر في السجل «اعتماد ذاتي».
    /// </summary>
    [Table("SupplierQuoteEvents")]
    public class SupplierQuoteEvent
    {
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        [Required]
        public int RequestId { get; set; }

        public int? QuoteId { get; set; }

        [Required]
        [MaxLength(50)]
        public string EventType { get; set; } = string.Empty;

        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
        public int? ActorUserKey { get; set; }

        [MaxLength(100)]
        public string? ActorUsername { get; set; }

        [MaxLength(50)]
        public string? ActorRole { get; set; }

        [MaxLength(2000)]
        public string? Reason { get; set; }

        public bool IsSelfApproval { get; set; }

        public virtual SupplierQuoteRequest Request { get; set; } = null!;
    }
}
