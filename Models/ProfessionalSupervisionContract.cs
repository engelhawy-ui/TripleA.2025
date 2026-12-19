using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Models
{
    public class ProfessionalSupervisionContract
    {
        [Key]
        public int ID { get; set; }

        // معلومات العقد الأساسية
        public DateTime ContractDate { get; set; } = DateTime.Today;
        public string ContractNumber { get; set; } = string.Empty;
        
        // بيانات الطرف الأول (العميل)
        public int ClientId { get; set; }
        [ForeignKey("ClientId")]
        public virtual Client? Client { get; set; }
        
        // بيانات الطرف الثاني (المكتب الهندسي)
        public string OfficeName { get; set; } = string.Empty;
        public string OfficeAddress { get; set; } = string.Empty;
        public string OfficePhone { get; set; } = string.Empty;
        public string OfficeTaxNumber { get; set; } = string.Empty;
        public string OfficeLicenseNumber { get; set; } = string.Empty;
        
        // بيانات المهندس المسؤول
        public int EngineerId { get; set; }
        [ForeignKey("EngineerId")]
        public virtual Engineer? Engineer { get; set; }
        public string EngineerPhone { get; set; } = string.Empty;
        public string EngineerTaxId { get; set; } = string.Empty;
        public string EngineerLicenseNumber { get; set; } = string.Empty;
        
        // بيانات قطعة الأرض
        public string PlotNumber { get; set; } = string.Empty;
        public string PlotArea { get; set; } = string.Empty;
        public string PlotLocation { get; set; } = string.Empty;
        public string PlotDistrict { get; set; } = string.Empty;
        public string PlotNeighborhood { get; set; } = string.Empty;
        public string ProjectName { get; set; } = string.Empty;
        public string BuildingLicenseNumber { get; set; } = string.Empty;
        public string BuildingModel { get; set; } = string.Empty; // نموذج البناء

        // نطاق الإشراف - 9 بنود اختيار بسيطة
        public bool ScopeConcreteWorks { get; set; } = false;        // أعمال الخرسانات
        public bool ScopeMasonryWorks { get; set; } = false;          // أعمال المباني
        public bool ScopePlasterWorks { get; set; } = false;          // أعمال المحارة
        public bool ScopeInsulationWorks { get; set; } = false;       // أعمال العزل
        public bool ScopeFlooringWorks { get; set; } = false;         // أعمال الأرضيات
        public bool ScopePaintingWorks { get; set; } = false;         // أعمال الدهانات
        public bool ScopeFinishingWorks { get; set; } = false;       // أعمال التشطيبات
        public bool ScopePlumbingWorks { get; set; } = false;         // أعمال السباكة
        public bool ScopeElectricalWorks { get; set; } = false;        // أعمال الكهرباء
        public string ScopeOtherWork { get; set; } = string.Empty;  // أعمال أخرى

        // المدة والزيارات
        public string ContractDuration { get; set; } = string.Empty;
        public string ContractEndDate { get; set; } = string.Empty;
        public string VisitSchedule { get; set; } = string.Empty;
        
        // التزامات المهندس (شروط التنفيذ)
        public string EngineerObligations { get; set; } = string.Empty;
        
        // التزامات المالك (شروط التنفيذ)
        public string OwnerObligations { get; set; } = string.Empty;
        
        // الأتعاب
        public string FeesType { get; set; } = string.Empty; // "نسبة مئوية" or "مبلغ ثابت"
        public decimal FeesPercentage { get; set; } = 0;
        public decimal? TotalFees { get; set; }

        // نوع العقد البرمجي (v1.3.00): نسبة / مبلغ ثابت / خدمة.
        // Unspecified للعقود القديمة — يُستنتج من FeesType عبر EffectiveKind.
        public SupervisionContractKind ContractKind { get; set; }
            = SupervisionContractKind.Unspecified;

        // تاريخ انتهاء حقيقي (v1.3.00) بجانب ContractEndDate النصي — لتنبيهات انتهاء العقود
        public DateTime? EndDate { get; set; }

        /// <summary>النوع الفعّال للعقد: من ContractKind إن حُدّد، وإلا مستنتج من FeesType النصي (توافق العقود القديمة).</summary>
        [NotMapped]
        public SupervisionContractKind EffectiveKind
        {
            get
            {
                if (ContractKind != SupervisionContractKind.Unspecified)
                    return ContractKind;
                return FeesType == "نسبة مئوية"
                    ? SupervisionContractKind.Percentage
                    : SupervisionContractKind.FixedAmount;
            }
        }
        public string FeeBasisDescription { get; set; } = string.Empty;
        public string PaymentMethod { get; set; } = string.Empty;
        public string PaymentSchedule { get; set; } = string.Empty;
        
        // ملاحظات
        public string Notes { get; set; } = string.Empty;
        
        // أرشفة العقد: إغلاق تشغيلي لا حذف — العقد المؤرشف يخرج من
        // قائمة العقود الافتراضية ومن تنبيهات/مستحقات العقود المعروضة،
        // وسجل الاستحقاق والتحصيلات والقيود القائمة لا تُمس أبدًا.
        // الإلغاء يعيد العقد كما كان (نمط أرشفة مشروع الموقع).
        public bool IsArchived { get; set; } = false;
        public DateTime? ArchivedAt { get; set; }

        // حقول النظام
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime? UpdatedAt { get; set; }
        
        // العلاقات
        public virtual ICollection<SupervisionItem> SupervisionItems { get; set; } = new List<SupervisionItem>();
    }
}
