namespace SimpleAccountingAppNew.Models.Workflow
{
    public static class StepStatus
    {
        public const string NotStarted = "لم تبدأ";
        public const string InProgress = "قيد التنفيذ";
        public const string Submitted = "تم التقديم";
        public const string UnderReview = "قيد المراجعة";
        public const string RequiredCorrection = "مطلوب استيفاء";
        public const string Completed = "مكتملة";
        public const string Stopped = "متوقفة";
        public const string Cancelled = "ملغاة";
        public const string Skipped = "متخطاة";
    }
}
