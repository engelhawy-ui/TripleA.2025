using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    public class ProfessionalLicenseContract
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
        public string EngineerDetails { get; set; } = string.Empty; // تفاصيل المهندس الكاملة
        
        // بيانات قطعة الأرض
        public string PlotNumber { get; set; } = string.Empty;
        public string PlotArea { get; set; } = string.Empty;
        public string PlotLocation { get; set; } = string.Empty;
        public string PlotDistrict { get; set; } = string.Empty;
        public string PlotNeighborhood { get; set; } = string.Empty;
        
        // نوع الخدمة
        public string ServiceType { get; set; } = string.Empty; // استخراج ترخيص، رسومات هندسية، إلخ
        public string ServiceDescription { get; set; } = string.Empty;
        
        // الخدمات المختارة (يمكن اختيار أكثر من خدمة)
        public bool ServiceBuildingLicense { get; set; } = false;
        public bool ServiceDrawings { get; set; } = false;
        public bool ServiceModifyDrawings { get; set; } = false;
        public bool ServiceArchitecturalDesign { get; set; } = false;
        public bool ServiceStructuralDesign { get; set; } = false;
        public bool ServiceEMDesign { get; set; } = false;
        public bool ServiceReconciliation { get; set; } = false;
        public bool ServiceElectricityMeter { get; set; } = false;
        public bool ServiceWaterMeter { get; set; } = false;
        public bool ServiceSupervisionCertificate { get; set; } = false;
        public bool ServiceOperationLicense { get; set; } = false;
        public bool ServiceInsuranceCoverage { get; set; } = false;
        public bool ServiceCivilProtection { get; set; } = false;
        public string OtherService { get; set; } = string.Empty;
        
        // دور المكتب الهندسي
        public string OfficeResponsibilities { get; set; } = string.Empty;
        
        // دور العميل
        public string ClientResponsibilities { get; set; } = string.Empty;
        
        // الأتعاب
        public decimal TotalFees { get; set; }
        public string PaymentMethod { get; set; } = string.Empty;
        public string PaymentSchedule { get; set; } = string.Empty;
        
        // الدفعات
        public bool HasDownPayment { get; set; } = false;
        public DateTime? DownPaymentDate { get; set; }
        public decimal DownPaymentAmount { get; set; } = 0;
        // معاملة الدفعة الأولى المسجلة في حسابات العميل/الخزينة (Transactions.ID) —
        // الربط يمنع تكرار القيد عند تعديل العقد. null = لم تُسجَّل في الخزينة بعد
        // (عقود قديمة: التسجيل يدوي بزر في النموذج حتى لا تتكرر دفعة مسجلة يدويًا).
        public int? DownPaymentTransactionId { get; set; }
        
        // المدة الزمنية
        public int EstimatedDurationDays { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        
        // ملاحظات
        public string Notes { get; set; } = string.Empty;
        
        // أرشفة العقد: إغلاق تشغيلي لا حذف — العقد المؤرشف يخرج من
        // قائمة العقود الافتراضية ومن تنبيهات/مستحقات العقود المعروضة،
        // ومصروفات الخدمة والدفعة الأولى وقيودها القائمة لا تُمس أبدًا.
        // الإلغاء يعيد العقد كما كان (نمط أرشفة مشروع الموقع).
        public bool IsArchived { get; set; } = false;
        public DateTime? ArchivedAt { get; set; }

        // حقول النظام
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime? UpdatedAt { get; set; }
    }
}
