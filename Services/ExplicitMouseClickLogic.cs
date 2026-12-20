namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// نقر صريح على بطاقة: لا يُعتمد رفع زر الفأرة وحده، لأن
    /// رفعًا عابرًا من نقر التنقل الذي فتح الصفحة قد يصل إلى
    /// بطاقة تحت المؤشر فيفتح تفاصيلها دون أن يقصد المستخدم.
    /// يلزم أن يبدأ الضغط على البطاقة نفسها ثم يُرفع عليها.
    /// </summary>
    public static class ExplicitMouseClickLogic
    {
        public static bool IsExplicit<T>(
            T? pressedTag,
            T releasedTag,
            long pressedAtTicks,
            long releasedAtTicks)
            where T : struct
        {
            return pressedTag.HasValue
                && pressedTag.Value.Equals(releasedTag)
                && releasedAtTicks >= pressedAtTicks;
        }

        public static bool IsExplicit(
            string? pressedTag,
            string? releasedTag,
            long pressedAtTicks,
            long releasedAtTicks)
        {
            return !string.IsNullOrEmpty(pressedTag)
                && string.Equals(pressedTag, releasedTag, System.StringComparison.Ordinal)
                && releasedAtTicks >= pressedAtTicks;
        }
    }
}
