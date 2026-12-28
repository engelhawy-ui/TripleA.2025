using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
namespace SimpleAccountingAppNew.Models
{
    public enum TransactionType
    {
        [Display(Name = "وارد")]
        Income,

        [Display(Name = "مصروف")]
        Expense,

        [Display(Name = "تكلفة مشتريات")]
        CostOfPurchase,

        [Display(Name = "تحويل خزينة")]
        TreasuryTransfer,

        [Display(Name = "صندوق عهدة")]
        PettyCash,

        [Display(Name = "إيداع")]
        Deposit,

        [Display(Name = "سحب")]
        Withdrawal,

        [Display(Name = "تحويل")]
        Transfer,

        [Display(Name = "إصدار التزام")]
        IssueCommitment,

        [Display(Name = "دفع مورد")]
        PaySupplier,

        [Display(Name = "دفع عميل")]
        CustomerPayment,

        [Display(Name = "أخرى")]
        Other,

        [Display(Name = "مصروف مكتب")]
        OfficeExpense,

        // يُضاف في النهاية فقط حتى لا تتغير القيم الرقمية المخزنة للأنواع القديمة.
        // مرآة رصيد عميل لأتعاب نسبة مستحقة، وليست حركة خزينة.
        [Display(Name = "استحقاق أتعاب إشراف")]
        SupervisionFeeAccrual
    }
    public class TreasuryTransaction : IReversibleFinancialEntry
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        public TransactionType Type { get; set; }

        [Required]
        public DateTime Date { get; set; }

        // المبلغ بالجنيه دائمًا كما كان (رصيد الخزينة به).
        // نقطة Claude 9 (2026-12-28): decimal مضبوط بلا نوع
        // عمود صريح — SQLite يخزّنه TEXT بكامل دقته (لا
        // REAL ولا decimal(p,s) ذا ألفة NUMERIC)، واتفاقية
        // PostgreSQL في AppDbContext تجعله numeric(18,4)
        // كما كان. لا تقريب لمنزلتين عند التحويل أو الحفظ:
        // قيمة بأكثر من منزلتين تُحفظ كما هي حرفيًا.
        [Required]
        public decimal Amount { get; set; }

        // مرآة دفع عميل بعملة أخرى: نفس حقول حركة العميل
        // الأصلية (عملة ISO + مبلغ أصلي + سعر صرف صريح جنيه/
        // وحدة) تفسيرًا صريحًا لقيد الجنيه، لا قيدًا ثانيًا
        // بعملة أخرى. null كلها = جنيه/مرآة قديمة.
        [MaxLength(3)]
        public string? OriginalCurrency { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal? OriginalAmount { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal? ExchangeRateToEgp { get; set; }

        public string? FromAccount { get; set; }
        public string? ToAccount { get; set; }
        public string? Description { get; set; }

        [ForeignKey("Employee")]
        public int? EmployeeId { get; set; }
        public virtual Employee? Employee { get; set; }

        [ForeignKey("RelatedAccountId")]
        public int? RelatedAccountId { get; set; }

        // ✅ إضافة Audit Trail - من سجّل المعاملة
        public int? CreatedByUserId { get; set; }
        public string? CreatedByUsername { get; set; }

        [ForeignKey("CreatedByUserId")]
        public virtual User? CreatedByUser { get; set; }

        [NotMapped]
        public decimal BalanceAfterTransaction { get; set; }

        // نقطة Claude 4 (مرحلة أولى): توكن تزامن متفائل.
        // يزيد مركزيًا عند كل تعديل (RowVersionBump)، وشرطه
        // في WHERE يجعل آخر حفظ متزامن يُرفض بدل أن يمسح
        // حفظًا سابقًا صامتًا على قاعدة مشتركة. الصفوف
        // القائمة تبدأ 0 من الترحيل بلا إعادة كتابة.
        public long RowVersion { get; set; }


        // --- العكس بدل الحذف (نقطة Claude 2) ---
        // صف مقابل مرتبط بمبلغ سالب بتاريخ يوم العكس؛
        // انظر IReversibleFinancialEntry. فارغة = غير معكوسة.
        public int? ReversalOfId { get; set; }
        public int? ReversedById { get; set; }
        [MaxLength(1000)]
        public string? ReversalReason { get; set; }
        public DateTime? ReversedAtUtc { get; set; }
        [MaxLength(200)]
        public string? ReversedByUsername { get; set; }

        // حقول المزامنة (فنية فقط - لا تؤثر على التواريخ التجارية)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}