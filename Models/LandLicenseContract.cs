using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    public class LandLicenseContract
    {
        [Key]
        public int ID { get; set; }

        [Required]
        public int ContractId { get; set; }
        [ForeignKey("ContractId")]
        public NewContract? Contract { get; set; }

        public DateTime ContractDate { get; set; } = DateTime.Today;

        public int ClientId { get; set; }
        [ForeignKey("ClientId")]
        public Client? Client { get; set; }

        public int EngineerId { get; set; }
        [ForeignKey("EngineerId")]
        public Engineer? Engineer { get; set; }

        public string LicenseType { get; set; } = string.Empty;
        public decimal LicenseFee { get; set; }
        public string? LicenseDescription { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public DateTime LastModifiedDate { get; set; } = DateTime.Now;

        // الأوراق المستلمة من العميل
        public string? ReceivedDocuments { get; set; }

        // بنود الاتفاق الإضافية
        public string? AgreementTerms { get; set; }
    }
}
