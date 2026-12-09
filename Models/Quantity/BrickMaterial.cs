namespace SimpleAccountingAppNew.Models.Quantity
{
    /// <summary>
    /// تعريف نوع الطوب وأبعاده
    /// </summary>
    public class BrickMaterial
    {
        public int Id { get; set; }
        public string Name { get; set; } = ""; // اسم نوع الطوب (مثال: طوب أحمر 25سم)
        public double Length { get; set; } // الطول بالمتر (مثال: 0.25)
        public double Width { get; set; } // العرض بالمتر (مثال: 0.12)
        public double Height { get; set; } // الارتفاع بالمتر (مثال: 0.06)
        public double MortarThicknessHorizontal { get; set; } = 0.01; // سمك المونة الأفقي بالمتر
        public double MortarThicknessVertical { get; set; } = 0.01; // سمك المونة الرأسي بالمتر
        public double WeightPerPiece { get; set; } = 2.5; // وزن الطوبة الواحدة بالكجم
        public string WallType { get; set; } = "طوبة"; // نوع المباني (نصف طوبة، طوبة، طوبة ونصف، مزدوج)
        public double WallThickness { get; set; } = 0.12; // سمك الحائط بالمتر
        public double DefaultWastePercentage { get; set; } = 5.0; // نسبة الهالك الافتراضية
        public bool IsActive { get; set; } = true;
    }
}
