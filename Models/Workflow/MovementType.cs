namespace SimpleAccountingAppNew.Models.Workflow
{
    public static class MovementType
    {
        public const string Submission = "تقديم";
        public const string Release = "خروج";
        public const string Receipt = "استلام";
        public const string Resubmission = "إعادة تقديم";
        public const string Correction = "استيفاء";
        public const string Rejection = "رفض";
        public const string Approval = "موافقة";
        public const string Other = "أخرى";

        public static string[] GetAllTypes()
        {
            return new string[]
            {
                Submission,
                Release,
                Receipt,
                Resubmission,
                Correction,
                Rejection,
                Approval,
                Other
            };
        }
    }
}
