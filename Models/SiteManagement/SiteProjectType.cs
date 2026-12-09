using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteProjectTypes")]
    public class SiteProjectType
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(100)]
        public string TypeName { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Description { get; set; }

        public bool IsActive { get; set; } = true;

        public int SortOrder { get; set; } = 0;

        public virtual ICollection<SiteProject> Projects { get; set; } = new List<SiteProject>();
        public virtual ICollection<SiteWorkflowTemplate> Templates { get; set; } = new List<SiteWorkflowTemplate>();
    }
}
