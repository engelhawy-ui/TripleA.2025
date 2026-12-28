
namespace SimpleAccountingAppNew.Views.Ui
{
    /// <summary>
    /// عرض قائمة العملاء المحفوظ بين الجلسات: قيمة واحدة
    /// محصورة دائمًا في حدود العمود نفسه (220–520)، وأي قيمة
    /// تالفة/غير محفوظة تعود للافتراضي 300 بدل كسر التخطيط.
    /// </summary>
    public static class ClientsListWidth
    {
        public const double Default = 300;
        public const double Min = 220;
        public const double Max = 520;

        public static double Sanitize(double saved)
        {
            if (double.IsNaN(saved) || double.IsInfinity(saved) || saved <= 0)
                return Default;
            return Math.Clamp(saved, Min, Max);
        }
    }
}
