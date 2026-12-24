using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew
{
    public class Client
    {
        public int ID { get; set; }

        [StringLength(20, MinimumLength = 2, ErrorMessage = "كود العميل يجب أن يكون بين 2 و 20 حرف")]
        public string ClientCode { get; set; } = string.Empty;

        [Required(ErrorMessage = "اسم المالك مطلوب")]
        [StringLength(100, MinimumLength = 3, ErrorMessage = "اسم المالك يجب أن يكون بين 3 و 100 حرف")]
        public string OwnerName { get; set; } = string.Empty;

        [StringLength(100, ErrorMessage = "اسم الوكيل يجب أن لا يتجاوز 100 حرف")]
        public string? AgentName { get; set; }

        [Phone(ErrorMessage = "رقم الهاتف غير صحيح")]
        [StringLength(20, ErrorMessage = "رقم الهاتف يجب أن لا يتجاوز 20 حرف")]
        public string? PhoneNumber { get; set; }

        [StringLength(20, ErrorMessage = "رقم البطاقة يجب أن لا يتجاوز 20 حرف")]
        public string? IDCardNumber { get; set; }

        [StringLength(200, ErrorMessage = "العنوان يجب أن لا يتجاوز 200 حرف")]
        public string? Address { get; set; }

        [StringLength(100, ErrorMessage = "المدينة والمحافظة يجب أن لا تتجاوز 100 حرف")]
        public string? CityAndGovernorate { get; set; }

        [StringLength(100, ErrorMessage = "المهنة يجب أن لا تتجاوز 100 حرف")]
        public string? Profession { get; set; }

        // ** الرصيد المحسوب من المعاملات **
        // التعريف المعتمد (ملخص أرصدة العملاء): الوارد − (المصروفات + تكلفة
        // المشتريات + أتعاب الإشراف المستحقة عن خامات دفعها العميل مباشرة).
        // قيمة الخامات نفسها لا تدخل الرصيد؛ المستحق على العميل هو الأتعاب فقط.
        [NotMapped]  // لا يتم حفظه في قاعدة البيانات
        public decimal Balance =>
            Services.FinancialSummaryService
                .DeduplicateChangeOrderMirrors(Transactions)
                .Where(t => t.Type == Models.TransactionType.Income)
                .Sum(t => t.Amount)
            - Services.FinancialSummaryService
                .DeduplicateChangeOrderMirrors(Transactions)
                .Where(t => t.Type == Models.TransactionType.Expense
                                   || t.Type == Models.TransactionType.CostOfPurchase
                                   || t.Type == Models.TransactionType.SupervisionFeeAccrual).Sum(t => t.Amount);

        // اسم العرض في القوائم المنسدلة: «الاسم — قطعة X، حي Y،
        // مجاورة Z (الكود)» حتى تتميز سجلات الشخص الواحد صاحب
        // أكثر من قطعة (كل قطعة سجل مستقل — الحل الخفيف بلا كيان
        // قطعة وبلا ترحيل). محسوب فقط ولا يُحفظ في قاعدة البيانات.
        [NotMapped]
        public string DisplayName =>
            Services.ClientPieceLogic.DisplayName(this);

        // ملخص القطعة وحده «قطعة X، حي Y، مجاورة Z (الكود)»
        // لقائمة العملاء، محسوب ولا يُحفظ.
        [NotMapped]
        public string PieceSummary =>
            Services.ClientPieceLogic.PieceSummary(this);

        [StringLength(50, ErrorMessage = "رقم القطعة يجب أن لا يتجاوز 50 حرف")]
        public string? PieceNumber { get; set; }

        // كما في إدارة العملاء: المجاورة NeighborhoodNumber والحي DistrictNumber
        [StringLength(50, ErrorMessage = "رقم المجاورة يجب أن لا يتجاوز 50 حرف")]
        public string? NeighborhoodNumber { get; set; }

        [StringLength(50, ErrorMessage = "رقم الحي يجب أن لا يتجاوز 50 حرف")]
        public string? DistrictNumber { get; set; }

        [StringLength(20, ErrorMessage = "الموديل يجب أن لا يتجاوز 20 حرف")]
        public string? Model { get; set; }

        [Range(0, 10, ErrorMessage = "عدد الدور تحت الأرض يجب أن يكون بين 0 و 10")]
        public int? BasementCount { get; set; }

        [Range(1, 100, ErrorMessage = "عدد الدور الأرضي يجب أن يكون بين 1 و 100")]
        public int GroundFloor { get; set; } = 1;

        [Range(0, 100, ErrorMessage = "عدد الدور المتكررة يجب أن يكون بين 0 و 100")]
        public int? RepeatedFloors { get; set; }

        [Range(0, 50, ErrorMessage = "عدد غرف السطح يجب أن يكون بين 0 و 50")]
        public int? RoofRooms { get; set; }

        public bool HasWaterTank { get; set; }
        public bool HasMezzanineFloor { get; set; }

        [Range(0, 100000, ErrorMessage = "مساحة الأرض يجب أن تكون بين 0 و 100000 متر مربع")]
        public decimal? LandArea { get; set; }

        [Range(0, 10000, ErrorMessage = "طول الأرض يجب أن يكون بين 0 و 10000 متر")]
        public decimal? LandLength { get; set; }

        [Range(0, 10000, ErrorMessage = "عرض الأرض يجب أن يكون بين 0 و 10000 متر")]
        public decimal? LandWidth { get; set; }

        public string? PieceCity { get; set; }
        public string? PieceGovernorate { get; set; }

        // مدينة ونشاط تسعير الترخيص: يحددان سعر المتر من جدول
        // تكاليف التراخيص، والافتراضي العاشر من رمضان/سكني.
        public int? LicenseCityId { get; set; }
        public Models.LicenseCity? LicenseCity { get; set; }
        public int? LicenseActivityId { get; set; }
        public Models.LicenseActivity? LicenseActivity { get; set; }

        // حدود القطعة كما في محضر الاستلام (اختيارية، نص حر: شارع/جار...)
        [StringLength(200, ErrorMessage = "الحد الشمالي يجب أن لا يتجاوز 200 حرف")]
        public string? NorthBoundary { get; set; }
        [StringLength(200, ErrorMessage = "الحد القبلي يجب أن لا يتجاوز 200 حرف")]
        public string? SouthBoundary { get; set; }
        [StringLength(200, ErrorMessage = "الحد الشرقي يجب أن لا يتجاوز 200 حرف")]
        public string? EastBoundary { get; set; }
        [StringLength(200, ErrorMessage = "الحد الغربي يجب أن لا يتجاوز 200 حرف")]
        public string? WestBoundary { get; set; }

        // سند الملكية: محضر استلام القطعة
        [StringLength(50, ErrorMessage = "رقم محضر الاستلام يجب أن لا يتجاوز 50 حرف")]
        public string? HandoverReportNumber { get; set; }
        public DateTime? HandoverReportDate { get; set; }

        public ICollection<Transaction> Transactions { get; set; } = new List<Transaction>();

        public int? EngineerId { get; set; }
        public Engineer? Engineer { get; set; }

        // استشاري التربة المختار من قائمة المهندسين (اختياري)
        public int? SoilConsultantEngineerId { get; set; }
        public Engineer? SoilConsultantEngineer { get; set; }

        public string? UrbanUsername { get; set; }
        // تُخزَّن مشفرة (ClientSecretProtector) ولا تُعرض صريحة إلا للمصرّح
        public string? UrbanPassword { get; set; }
        public string? UrbanMotherName { get; set; }
        public string? UrbanEmail { get; set; }
        public string? UrbanLandCode { get; set; }

        public static decimal? CalculateLandWidth(decimal? area, decimal? length)
        {
            if (area.HasValue && length.HasValue && length.Value > 0)
            {
                return area.Value / length.Value;
            }
            return null;
        }

        /// <summary>
        /// عرض الأرض الفعّال: المحسوب من المساحة÷الطول إن توفرا،
        /// وإلا المحفوظ كما هو (لا يُمسح عرض قائم لمجرد نقص
        /// المساحة/الطول في سجل قديم).
        /// </summary>
        public decimal? EffectiveLandWidth =>
            CalculateLandWidth(LandArea, LandLength) ?? LandWidth;

        /// <summary>
        /// تعبئة رجعية لعرض الأرض عند التحميل/الحفظ/الاستيراد:
        /// سجلات قديمة حُفظت بلا عرض (الحفظ كان لا يكتبه أصلًا)
        /// تأخذ المحسوب من مساحتها وطولها، والعرض المحفوظ
        /// الصحيح لا يُستبدل. بلا ترحيل بيانات شامل: التعبئة
        /// تحدث للسجل المعروض/المحفوظ فقط وتُحفظ مع حفظه.
        /// يعيد true إن تغيّرت القيمة.
        /// </summary>
        public bool BackfillLandWidth()
        {
            if (LandWidth is > 0)
                return false;
            decimal? calculated = CalculateLandWidth(LandArea, LandLength);
            if (!calculated.HasValue)
                return false;
            LandWidth = calculated;
            return true;
        }

        public static int? CalculateRepeatedFloors(int? basementCount, int groundFloor, int? roofRooms, bool hasWaterTank, bool hasMezzanineFloor)
        {
            int totalFloors = (basementCount ?? 0) + groundFloor + (roofRooms ?? 0);
            if (hasMezzanineFloor) totalFloors += 1;
            if (hasWaterTank) totalFloors += 1;
            return null;
        }

        // حقول المزامنة (فنية فقط - لا تؤثر على التواريخ التجارية)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}