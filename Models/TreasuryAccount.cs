using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    public class TreasuryAccount
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        [MaxLength(50)]
        public string AccountName { get; set; } = string.Empty; // (الخزينة النقدية، الحساب البنكي، العهدة)

        public DateTime LastUpdated { get; set; } = DateTime.Now;
    }
}