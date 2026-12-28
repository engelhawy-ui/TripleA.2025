// تكوين النموذج: علاقات نظام سير العمل.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.IO;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Quantity;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew
{
    public partial class AppDbContext
    {
        /// <summary>
        /// القطعة الثالثة المتتابعة من جسم OnModelCreating الأصلي:
        /// علاقات نظام سير العمل والسلطات وحركاته.
        /// </summary>
        private void ConfigureModelWorkflow(ModelBuilder modelBuilder)
        {
            // Workflow System Relationships
            modelBuilder.Entity<WorkflowType>()
                .HasMany(wt => wt.Templates)
                .WithOne(t => t.WorkflowType)
                .HasForeignKey(t => t.WorkflowTypeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<WorkflowType>()
                .HasMany(wt => wt.Workflows)
                .WithOne(w => w.WorkflowType)
                .HasForeignKey(w => w.WorkflowTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowTemplate>()
                .HasMany(t => t.Stages)
                .WithOne(s => s.Template)
                .HasForeignKey(s => s.TemplateId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<WorkflowTemplate>()
                .HasMany(t => t.Workflows)
                .WithOne(w => w.Template)
                .HasForeignKey(w => w.TemplateId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowTemplateStage>()
                .HasOne(s => s.ParentStage)
                .WithMany(s => s.SubStages)
                .HasForeignKey(s => s.ParentStageId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowTemplateStage>()
                .HasMany(s => s.Steps)
                .WithOne(st => st.Stage)
                .HasForeignKey(st => st.StageId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Workflow>()
                .HasOne(w => w.Client)
                .WithMany()
                .HasForeignKey(w => w.ClientId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Workflow>()
                .HasOne(w => w.AssignedEngineer)
                .WithMany()
                .HasForeignKey(w => w.AssignedTo)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<Workflow>()
                .HasOne(w => w.CurrentStep)
                .WithMany()
                .HasForeignKey(w => w.CurrentStepId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Workflow>()
                .HasOne(w => w.LicenseDetail)
                .WithOne(ld => ld.Workflow)
                .HasForeignKey<LicenseDetail>(ld => ld.WorkflowId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Workflow>()
                .HasMany(w => w.Stages)
                .WithOne(s => s.Workflow)
                .HasForeignKey(s => s.WorkflowId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Workflow>()
                .HasMany(w => w.Steps)
                .WithOne(s => s.Workflow)
                .HasForeignKey(s => s.WorkflowId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Workflow>()
                .HasMany(w => w.History)
                .WithOne(h => h.Workflow)
                .HasForeignKey(h => h.WorkflowId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Workflow>()
                .HasMany(w => w.Attachments)
                .WithOne(a => a.Workflow)
                .HasForeignKey(a => a.WorkflowId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<WorkflowStage>()
                .HasOne(s => s.ParentStage)
                .WithMany(s => s.SubStages)
                .HasForeignKey(s => s.ParentStageId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowStage>()
                .HasMany(s => s.Steps)
                .WithOne(st => st.Stage)
                .HasForeignKey(st => st.StageId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<WorkflowStep>()
                .HasOne(s => s.AssignedEngineer)
                .WithMany()
                .HasForeignKey(s => s.AssignedTo)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<WorkflowHistory>()
                .HasOne(h => h.User)
                .WithMany()
                .HasForeignKey(h => h.UserId)
                .OnDelete(DeleteBehavior.SetNull);

            // Authority and WorkflowMovement Relationships
            modelBuilder.Entity<Authority>()
                .HasMany(a => a.Movements)
                .WithOne(m => m.Authority)
                .HasForeignKey(m => m.AuthorityId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowMovement>()
                .HasOne(m => m.Workflow)
                .WithMany(w => w.Movements)
                .HasForeignKey(m => m.WorkflowId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowMovement>()
                .HasOne(m => m.Step)
                .WithMany(s => s.Movements)
                .HasForeignKey(m => m.StepId)
                .OnDelete(DeleteBehavior.Restrict);

            // Indexes for WorkflowMovement
            modelBuilder.Entity<WorkflowMovement>()
                .HasIndex(m => m.WorkflowId);

            modelBuilder.Entity<WorkflowMovement>()
                .HasIndex(m => m.OccurredAt);

            // Update Workflow Steps Cascade to Restrict
            modelBuilder.Entity<Workflow>()
                .HasMany(w => w.Steps)
                .WithOne(s => s.Workflow)
                .HasForeignKey(s => s.WorkflowId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowStage>()
                .HasMany(s => s.Steps)
                .WithOne(st => st.Stage)
                .HasForeignKey(st => st.StageId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowStep>()
                .HasMany(s => s.History)
                .WithOne(h => h.Step)
                .HasForeignKey(h => h.StepId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkflowStep>()
                .HasMany(s => s.Attachments)
                .WithOne(a => a.Step)
                .HasForeignKey(a => a.StepId)
                .OnDelete(DeleteBehavior.Restrict);

        }
    }
}
