
namespace SimpleAccountingAppNew.Services.Plan4.Finance
{
    /// <summary>
    /// اتجاه البند المالي في خطة 4: حق لنا على الغير (مدينون AR)
    /// أو التزام علينا للغير (دائنون AP). الاتجاه جزء من مفتاح
    /// التجميع دائمًا، فلا تُجمع حقوق والتزامات في رقم واحد.
    /// </summary>
    public enum Plan4FinanceDirection
    {
        /// <summary>حق لنا: عميل/مالك مدين لنا.</summary>
        Receivable = 0,

        /// <summary>التزام علينا: مورد/مقاول دائن لنا.</summary>
        Payable = 1
    }

    /// <summary>
    /// قواعد مالية مشتركة لمسار خطة 4 (الالتزامات والأعمار
    /// والاحتجاز): كل المبالغ والنسب decimal فقط، والتقريب
    /// خانتان بعيدًا عن الصفر ولا يحدث إلا عند اشتقاق مبلغ من
    /// نسبة أو نسبة من مبلغ — مدخلات المبالغ لا تُقرَّب صامتًا.
    /// العملة إلزامية صريحة حتى لا تختلط عملات في مجموع واحد.
    /// </summary>
    internal static class Plan4FinanceGuard
    {
        public static decimal RoundMoney(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        /// <summary>نسبة مئوية بخانتين، أو null إذا كان المقام صفرًا.</summary>
        public static decimal? Percent(decimal part, decimal whole) =>
            whole == 0m ? null : RoundMoney(part / whole * 100m);

        public static string RequireId(string? id, string paramName)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException(
                    "معرّف البند إلزامي ولا يكون فارغًا.", paramName);
            return id.Trim();
        }

        public static string RequireCurrency(string? currency)
        {
            if (string.IsNullOrWhiteSpace(currency))
                throw new ArgumentException(
                    "العملة إلزامية صريحة حتى لا تختلط العملات في مجموع واحد.",
                    nameof(currency));
            return currency.Trim().ToUpperInvariant();
        }

        public static void RequireNonNegative(decimal value, string paramName)
        {
            if (value < 0m)
                throw new ArgumentOutOfRangeException(
                    paramName, value, "المبلغ لا يكون سالبًا.");
        }

        public static void RequirePercent(decimal value, string paramName)
        {
            if (value < 0m || value > 100m)
                throw new ArgumentOutOfRangeException(
                    paramName, value, "النسبة بين صفر و100.");
        }
    }
}
