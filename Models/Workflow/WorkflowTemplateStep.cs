using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.Workflow
{
    [Table("WorkflowTemplateSteps")]
    public class WorkflowTemplateStep
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int StageId { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        public int SortOrder { get; set; }

        public bool IsRequired { get; set; } = true;

        public decimal Weight { get; set; } = 1.0m;

        public int? ExpectedDays { get; set; }

        // العلاقات
        public virtual WorkflowTemplateStage Stage { get; set; } = null!;
    }
}
