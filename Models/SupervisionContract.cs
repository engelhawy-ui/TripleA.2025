// SupervisionContract.cs
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    public class SupervisionContract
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

        public string FeeType { get; set; } = "مبلغ مقطوع"; // "مبلغ مقطوع" | "نسبة مئوية" | "راتب شهري"
        public decimal FeeAmount { get; set; }
        public string? FeeDescription { get; set; } // النص النهائي اللي يظهر في العقد

        public string FullContractText { get; set; } = string.Empty; // النص الكامل للعقد (للحفظ والطباعة)

        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public DateTime LastModifiedDate { get; set; } = DateTime.Now;

        // بنود الإشراف
        public virtual ICollection<SupervisionItem> SupervisionItems { get; set; } = new List<SupervisionItem>();
    }
}