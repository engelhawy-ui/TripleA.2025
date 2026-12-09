namespace SimpleAccountingAppNew.Models.Quantity
{
    /// <summary>
    /// نتيجة حساب الطوب
    /// </summary>
    public class BrickCalculationResult
    {
        // الكميات الثلاث المفصولة
        public double NetQuantity { get; set; } // الكمية الهندسية الصافية (عدد الطوب النظيف)
        public double MeasurementQuantity { get; set; } // كمية المقايسة (عدد الطوب وفق قواعد القياس)
        public double PurchaseQuantity { get; set; } // كمية الشراء بعد الهالك
        
        // التفاصيل الحسابية
        public double TotalWallArea { get; set; } // المساحة الإجمالية للحوائط
        public double TotalDeductionArea { get; set; } // إجمالي مساحة الخصومات
        public double NetWallArea { get; set; } // المساحة الصافية للحوائط
        
        public double BrickAreaWithMortar { get; set; } // مساحة الطوبة مع المونة
        public double BricksPerSquareMeter { get; set; } // عدد الطوب لكل متر مربع
        
        public double WastePercentage { get; set; } // نسبة الهالك
        public double WasteQuantity { get; set; } // كمية الهالك
        
        // تفاصيل الخصومات (بالطوب)
        public double GrossBrickQuantity { get; set; } // كمية الطوب قبل الخصم
        public double DoorDeductionBricks { get; set; } // خصم الأبواب (بالطوب)
        public double WindowDeductionBricks { get; set; } // خصم الشبابيك (بالطوب)
        public double ColumnDeductionBricks { get; set; } // خصم الأعمدة (بالطوب)
        public double BeamDeductionBricks { get; set; } // خصم الكمرات (بالطوب)
        
        // المونة
        public double WallVolume { get; set; } // حجم الحائط الصافي
        public double BrickVolume { get; set; } // حجم الطوب الفعلي
        public double NetMortarVolume { get; set; } // حجم المونة النظيف
        public double MortarWastePercentage { get; set; } // نسبة هالك المونة
        public double TotalMortarVolume { get; set; } // حجم المونة بعد الهالك
        
        // المواد
        public double CementBags { get; set; } // عدد شكاير الأسمنت
        public double SandVolume { get; set; } // حجم الرمل بالمتر المكعب
        
        // معلومات الطوب المستخدم
        public int BrickMaterialId { get; set; }
        public string BrickMaterialName { get; set; } = "";
        public double BrickLength { get; set; }
        public double BrickWidth { get; set; }
        public double BrickHeight { get; set; }
        public double MortarThickness { get; set; }
    }
}
