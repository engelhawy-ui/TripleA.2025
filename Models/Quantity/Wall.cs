using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Quantity
{
    /// <summary>
    /// حائط في الحصر الهندسي
    /// </summary>
    public class Wall
    {
        [Key]
        public int Id { get; set; }
        
        [Required]
        public int QuantityTakeoffId { get; set; } // ربط برأس الحصر
        
        [ForeignKey("QuantityTakeoffId")]
        public QuantityTakeoff? QuantityTakeoff { get; set; }
        
        public string WallNumber { get; set; } = ""; // رقم الحائط (مثال: W-001)
        public string Floor { get; set; } = ""; // الدور (مثال: الدور الأول)
        public string Location { get; set; } = ""; // المكان (مثال: غرفة المعيشة)
        public string WallType { get; set; } = "طوبة"; // نوع المباني (نصف طوبة، طوبة، طوبة ونصف، مزدوج)
        
        public double Length { get; set; } // طول الحائط بالمتر
        public double Height { get; set; } // ارتفاع الحائط بالمتر
        public double Thickness { get; set; } // سمك الحائط بالمتر
        
        public double TotalArea => Length * Height; // المساحة الإجمالية
        public double NetArea { get; set; } // المساحة الصافية بعد الخصومات
        
        public string Source { get; set; } = "Manual"; // مصدر البيانات (AutoCAD, Manual)
        public string? LayerName { get; set; } // اسم Layer من AutoCAD
        public string? BlockHandle { get; set; } // Handle من AutoCAD
        
        public bool IsApproved { get; set; } = false; // هل تم اعتماد الحائط
        public string? Notes { get; set; } // ملاحظات
        
        // الخصومات المحسوبة
        public double TotalDoorArea { get; set; } // إجمالي مساحة الأبواب
        public double TotalWindowArea { get; set; } // إجمالي مساحة الشبابيك
        public double TotalColumnArea { get; set; } // إجمالي مساحة الأعمدة
        public double TotalBeamArea { get; set; } // إجمالي مساحة الكمرات
        
        public List<WallDeduction> Deductions { get; set; } = new List<WallDeduction>(); // الخصومات التفصيلية
    }
}
