using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteWorkflowTemplateStages")]
    public class SiteWorkflowTemplateStage
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int TemplateId { get; set; }

        [Required]
        [MaxLength(200)]
        public string StageName { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? Description { get; set; }

        public int SortOrder { get; set; } = 0;

        public int? ParentStageId { get; set; }

        public int? PlannedDurationDays { get; set; }

        public decimal DefaultWeight { get; set; } = 0m;

        public bool IsMandatory { get; set; } = true;

        // العلاقات
        public virtual SiteWorkflowTemplate Template { get; set; } = null!;
        public virtual SiteWorkflowTemplateStage? ParentStage { get; set; }
        public virtual ICollection<SiteWorkflowTemplateStage> SubStages { get; set; } = new List<SiteWorkflowTemplateStage>();
    }
}
