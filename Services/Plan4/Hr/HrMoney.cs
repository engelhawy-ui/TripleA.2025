
namespace SimpleAccountingAppNew.Services.Plan4.Hr
{
    /// <summary>
    /// تقريب موحّد لمسار الموارد البشرية (خطة 4): مبالغ ونسب
    /// بخانتين عشريتين وتقريب بعيد عن الصفر، وكل القيم decimal.
    /// لا توجد هنا أي نسبة أو معدل افتراضي: كل استقطاع أو بدل
    /// أو تكلفة يجب أن يدخل صراحة من المستخدم.
    /// </summary>
    internal static class HrMoney
    {
        public static decimal Round(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        /// <summary>نسبة مئوية مدخلة صراحة من مبلغ أساس مدخل صراحة.</summary>
        public static decimal PercentOf(decimal baseAmount, decimal percent) =>
            Round(baseAmount * percent / 100m);

        public static bool IsPercent(decimal value) =>
            value >= 0m && value <= 100m;
    }
}
