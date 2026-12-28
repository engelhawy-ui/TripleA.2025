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
        public const string NavyHex = "#0A2540";        // ترويسة الجداول والعناوين
        public const string NavyLightHex = "#12365E";   // عناوين الأقسام
        public const string HeaderTextHex = "#FFFFFF";
        public const string AltRowHex = "#EEF3F9";      // صفوف متناوبة
        public const string GroupFillHex = "#D6EAF8";   // رأس مجموعة (فاتورة)
        public const string SubtotalFillHex = "#E2EFDA";// مجموع فرعي
        public const string ReconFillHex = "#FCE4D6";   // سطر تسوية
        public const string TotalFillHex = "#D6EAF8";   // إجمالي كلي
        public const string BorderHex = "#A9BCD1";
        public const string MutedTextHex = "#44586E";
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
