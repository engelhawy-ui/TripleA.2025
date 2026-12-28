
namespace SimpleAccountingAppNew.Services.CommercialOperations
{
    /// <summary>
    /// تقريب مالي موحّد لأساس العمليات التجارية: خانتان عشريتان
    /// وتقريب بعيد عن الصفر، وكل المبالغ والنسب decimal.
    /// </summary>
    internal static class CommercialMoney
    {
        public static decimal Round(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        public static decimal PercentOf(decimal amount, decimal percent) =>
            Round(amount * percent / 100m);

        public static bool IsPercent(decimal value) =>
            value >= 0m && value <= 100m;
    }
}
