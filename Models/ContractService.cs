namespace SimpleAccountingAppNew.Models
{
    public class ContractService
    {
        public string ServiceName { get; set; } = string.Empty;
        public string ServiceType { get; set; } = string.Empty;
        public decimal Fee { get; set; }
        public bool IsSelected { get; set; }
    }
}
