using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    [Table("SiteProjects")]
    public class SiteProject
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(50)]
        public string ProjectCode { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string ProjectName { get; set; } = string.Empty;

        [Required]
        public int ClientId { get; set; }

        [MaxLength(20)]
        public string? PhoneNumber { get; set; }

        [Required]
        [MaxLength(300)]
        public string SiteAddress { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? City { get; set; }

        [MaxLength(50)]
        public string? PieceNumber { get; set; }

        [Required]
        public int ProjectTypeId { get; set; }

        [MaxLength(100)]
        public string? WorkNature { get; set; }

        public DateTime? ContractDate { get; set; }

        public DateTime? PlannedStartDate { get; set; }

        public DateTime? PlannedEndDate { get; set; }

        public int? ResponsibleEngineerId { get; set; }

        public int? SupervisionContractId { get; set; }

        public int? ContractorId { get; set; }

        [MaxLength(200)]
        public string? Contractor { get; set; }

        [MaxLength(1000)]
        public string? Description { get; set; }

        [MaxLength(1000)]
        public string? GeneralNotes { get; set; }

        [MaxLength(500)]
        public string? CoverImagePath { get; set; }

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } = "لم تبدأ"; // لم تبدأ, قيد التنفيذ, متوقفة, مكتملة, مؤرشفة

        public decimal ProgressPercentage { get; set; } = 0m;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        public DateTime? CompletedAt { get; set; }

        public DateTime? ArchivedAt { get; set; }

        public bool IsArchived { get; set; } = false;

        /// <summary>تاريخ آخر إصدار لتقرير متابعة العميل — منه تُشتق فترة التقرير والمقارنة بالسابق.</summary>
        public DateTime? LastClientReportIssuedAt { get; set; }

        // العلاقات
        public virtual Client Client { get; set; } = null!;
        public virtual SiteProjectType ProjectType { get; set; } = null!;
        public virtual Engineer? ResponsibleEngineer { get; set; }
        public virtual ProfessionalSupervisionContract? SupervisionContract { get; set; }
        public virtual SupplierOrContractor? ContractorSupplier { get; set; }
        public virtual ICollection<SiteProjectStage> Stages { get; set; } = new List<SiteProjectStage>();
        public virtual ICollection<SiteDailyLog> DailyLogs { get; set; } = new List<SiteDailyLog>();
        public virtual ICollection<SiteAttachment> Attachments { get; set; } = new List<SiteAttachment>();
        public virtual ICollection<SiteNote> Notes { get; set; } = new List<SiteNote>();
        public virtual ICollection<SiteAuditLog> AuditLogs { get; set; } = new List<SiteAuditLog>();
    }
}
