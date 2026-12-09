using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Quantity
{
    /// <summary>
    /// رأس الحصر الهندسي
    /// </summary>
    public class QuantityTakeoff
    {
        [Key]
        public int Id { get; set; }
        
        public string ProjectName { get; set; } = ""; // اسم المشروع
        public string BuildingName { get; set; } = ""; // اسم المبنى
        public string Floor { get; set; } = ""; // الدور
        public string DrawingNumber { get; set; } = ""; // رقم اللوحة
        public string RevisionNumber { get; set; } = ""; // رقم المراجعة
        
        public DateTime TakeoffDate { get; set; } = DateTime.Now; // تاريخ الحصر
        public string TakeoffBy { get; set; } = ""; // القائم بالحصر
        public string ReviewedBy { get; set; } = ""; // المراجع
        
        public string Status { get; set; } = "Draft"; // حالة الحصر (Draft, Reviewed, Approved)
        
        public string? DrawingFilePath { get; set; } // مسار ملف الرسم
        public string? DrawingUnit { get; set; } = "Meter"; // وحدة الرسم (Meter, Millimeter, Centimeter)
        public double UnitConversionFactor { get; set; } = 1.0; // معامل التحويل إلى المتر
        
        public string? Notes { get; set; } // ملاحظات عامة
        
        // الكميات الإجمالية
        public double TotalWallArea { get; set; } // إجمالي مساحة الحوائط
        public double TotalNetArea { get; set; } // إجمالي المساحة الصافية
        public double TotalBrickCount { get; set; } // إجمالي عدد الطوب
        public double TotalMortarVolume { get; set; } // إجمالي حجم المونة
        
        public List<Wall> Walls { get; set; } = new List<Wall>(); // الحوائط
    }
}
