
namespace SimpleAccountingAppNew.Services.OfficeOperations
{
    /// <summary>
    /// أساس العمليات المكتبية (OfficeOperations): منطق نقي معزول تمامًا —
    /// لا قاعدة بيانات ولا ترحيل ولا واجهة ولا ربط بأي جدول قائم.
    /// كل النسب والجداول الرسمية مدخلات صريحة من المُعدّ، ولا تُخترع
    /// أي نسبة تأمينات أو ضريبة أو قيمة افتراضية قانونية هنا.
    /// الأموال decimal دائمًا وتُقرَّب لقرشين (AwayFromZero).
    /// </summary>
    public sealed record OfficeValidation(bool IsValid, IReadOnlyList<string> Errors)
    {
        public static OfficeValidation Ok() => new(true, Array.Empty<string>());

        public static OfficeValidation Fail(string error) =>
            new(false, new[] { error });

        public static OfficeValidation From(IReadOnlyList<string> errors) =>
            errors.Count == 0 ? Ok() : new OfficeValidation(false, errors);
    }

    public static class OfficeMoney
    {
        /// <summary>تقريب مالي لقرشين، النصف بعيدًا عن الصفر.</summary>
        public static decimal Round2(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        /// <summary>نسبة مئوية صريحة من مبلغ، مقرّبة لقرشين.</summary>
        public static decimal PercentOf(decimal amount, decimal percent) =>
            Round2(amount * percent / 100m);

        internal static void RequirePercent(
            List<string> errors, decimal? percent, string label,
            bool required = true)
        {
            if (!percent.HasValue)
            {
                if (required)
                    errors.Add($"{label}: النسبة غير مُعدّة — تُدخل صراحة ولا تُفترض.");
                return;
            }
            if (percent.Value < 0m || percent.Value > 100m)
                errors.Add($"{label}: النسبة يجب أن تكون بين صفر و100.");
        }
    }
}
