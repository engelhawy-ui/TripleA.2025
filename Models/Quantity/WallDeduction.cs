using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Quantity
{
    /// <summary>
    /// خصم على حائط (باب، شباك، عمود، كمرة)
    /// </summary>
    public class WallDeduction
    {
        [Key]
        public int Id { get; set; }
        
        [Required]
        public int WallId { get; set; } // ربط بالحائط
        
        [ForeignKey("WallId")]
        public Wall? Wall { get; set; }
        
        public string DeductionType { get; set; } = ""; // نوع الخصم (باب، شباك، عمود، كمرة، فتحة خدمة)
        public string DeductionNumber { get; set; } = ""; // رقم الفتحة (مثال: D-001)
        
        public double Width { get; set; } // العرض بالمتر
        public double Height { get; set; } // الارتفاع بالمتر
        public double Area => Width * Height; // المساحة
        
        public int Count { get; set; } = 1; // العدد
        public double TotalArea => Area * Count; // المساحة الإجمالية
        
        public double DeductionPercentage { get; set; } = 100.0; // نسبة الخصم (قد لا يخصم الكامل)
        public double FinalDeductionArea => TotalArea * (DeductionPercentage / 100.0); // المساحة المخصومة فعلياً
        
        public string Source { get; set; } = "Manual"; // مصدر البيانات (AutoCAD, Manual)
        public string? LayerName { get; set; } // اسم Layer من AutoCAD
        public string? BlockHandle { get; set; } // Handle من AutoCAD
        
        public string? Notes { get; set; } // ملاحظات (مثال: الكمرة لا تخصم لأنها فوق ارتفاع الحائط)
    }
}
