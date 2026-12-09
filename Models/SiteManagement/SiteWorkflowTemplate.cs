using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteWorkflowTemplates")]
    public class SiteWorkflowTemplate
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string TemplateName { get; set; } = string.Empty;

        [Required]
        public int ProjectTypeId { get; set; }

        [MaxLength(1000)]
        public string? Description { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = System.DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        // العلاقات
        public virtual SiteProjectType ProjectType { get; set; } = null!;
        public virtual ICollection<SiteWorkflowTemplateStage> Stages { get; set; } = new List<SiteWorkflowTemplateStage>();
    }
}
