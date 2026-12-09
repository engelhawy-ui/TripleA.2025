using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Workflow
{
    [Table("WorkflowTypes")]
    public class WorkflowType
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Description { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // العلاقات
        public virtual ICollection<WorkflowTemplate> Templates { get; set; } = new List<WorkflowTemplate>();
        public virtual ICollection<Workflow> Workflows { get; set; } = new List<Workflow>();
    }
}
