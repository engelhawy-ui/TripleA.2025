namespace SimpleAccountingAppNew.Models
{
    public class OpeningItem
    {
        public string Type { get; set; } // باب، شباك، عمود
        public double Width { get; set; } // العرض بالمتر
        public double Height { get; set; } // الارتفاع بالمتر
        public int Count { get; set; } // العدد
        public double TotalArea => Width * Height * Count; // المساحة الكلية
    }
}
