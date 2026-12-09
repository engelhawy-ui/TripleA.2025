namespace SimpleAccountingAppNew.Tests
{
    public class SimpleStep
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Status { get; set; } = "لم تبدأ";
        public decimal Weight { get; set; } = 1.0m;
        public bool IsRequired { get; set; } = true;
        public bool IsCancelled { get; set; } = false;
    }
}
