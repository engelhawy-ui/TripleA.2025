namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// الهوية البصرية وتنسيقات الأرقام الموحدة لكل مخرجات التصدير
    /// (Excel / HTML / PDF / CSV). أي تغيير في الألوان أو الصيغ يتم هنا فقط
    /// حتى تخرج كل الصيغ بنفس الشكل.
    /// </summary>
    public static class ReportTheme
    {
        // الألوان
        public const string NavyHex = "#2C3E50";        // ترويسة الجداول والعناوين
        public const string NavyLightHex = "#34495E";   // عناوين الأقسام
        public const string HeaderTextHex = "#FFFFFF";
        public const string AltRowHex = "#F2F4F7";      // صفوف متناوبة
        public const string GroupFillHex = "#D9E2F3";   // رأس مجموعة (فاتورة)
        public const string SubtotalFillHex = "#E2EFDA";// مجموع فرعي
        public const string ReconFillHex = "#FCE4D6";   // سطر تسوية
        public const string TotalFillHex = "#BDD7EE";   // إجمالي كلي
        public const string BorderHex = "#B4C2D1";
        public const string MutedTextHex = "#566573";
        public const string IncomeHex = "#1E8449";      // وارد (دلالي فقط)
        public const string ExpenseHex = "#C0392B";     // منصرف (دلالي فقط)

        // الخطوط: خطوط نظام عربية معروفة على Windows؛ لا خط مضمّن مجهول الترخيص.
        public const string FontFamilyCss = "'Segoe UI', Tahoma, Arial, sans-serif";
        public const string ExcelFontName = "Tahoma";
        public const string PdfFontFamily = "Tahoma";

        // صيغ الأرقام والتواريخ
        public const string MoneyFormat = "#,##0.00";
        // عدد/كمية صحيحة بلا كسور في PDF وغيره؛ الكسور للكمية Quantity
        public const string NumberFormat = "#,##0";
        public const string QuantityFormat = "#,##0.###";
        public const string PercentFormat = "0.00%";
        public const string DateFormat = "yyyy-MM-dd";
        public const string DateTimeFormat = "yyyy-MM-dd HH:mm";
        public const string CurrencyLabel = "ج.م";

        public const string FooterText = "أُنشئ بواسطة TRIPLE.A";
    }
}
