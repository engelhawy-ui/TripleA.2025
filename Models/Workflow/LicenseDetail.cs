using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Workflow
{
    [Table("LicenseDetails")]
    public class LicenseDetail
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int WorkflowId { get; set; }

        [MaxLength(50)]
        public string? LicenseNumber { get; set; }

        public DateTime? IssueDate { get; set; }

        public int? Duration { get; set; }

        public DateTime? ExpiryDate { get; set; }

        [MaxLength(500)]
        public string? DocumentPath { get; set; }

        // العلاقات
        public virtual Workflow Workflow { get; set; } = null!;
    }
}
