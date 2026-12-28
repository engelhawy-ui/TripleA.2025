using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;

// نُقل حرفيًا من OwnersRepository.cs (تقسيم ملف عملاق، خطة 4 مهمة 79) — بلا تغيير منطق.
namespace SimpleAccountingAppNew.Services.Plan4.Persistence
{
    /// <summary>
    /// تهيئة نموذج EF لكيانات الاتحاد: مفاتيح مركبة وفهارس
    /// (فريدة ومفلترة) وقيود فحص وسلوك حذف — كلها بأسماء
    /// خطة الحفظ وتعبيراتها حرفيًا، فالترحيل اللاحق يولّد
    /// المخطط المخطط نفسه لا مخططًا موازيًا.
    /// </summary>
    public static class Plan4OwnersModelConfiguration
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            if (modelBuilder == null)
                throw new ArgumentNullException(nameof(modelBuilder));

            ConfigureFunds(modelBuilder);
            ConfigureGovernance(modelBuilder);
            ConfigureMaintenance(modelBuilder);
        }

        private static void ConfigureFunds(ModelBuilder mb)
        {
            mb.Entity<Plan4OwnersAssociation>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.CompanyId, x.AssociationKey })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersAssociations_Company_Key");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersAssociations_FirstSequence",
                    "\"FirstReceiptSequence\" >= 1");
            });

            mb.Entity<Plan4OwnersUnit>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName("FK_Plan4OwnersUnits_Association");
                e.HasIndex(x => new { x.AssociationId, x.UnitCode })
                    .IsUnique()
                    .HasDatabaseName("UX_Plan4OwnersUnits_Association_Code");
                e.HasIndex(x => new { x.AssociationId, x.IsEligibleToVote })
                    .HasDatabaseName(
                        "IX_Plan4OwnersUnits_Association_Eligible");
                e.HasCheckConstraint("CK_Plan4OwnersUnits_VotingWeight",
                    "CAST(\"VotingWeight\" AS NUMERIC) >= 0");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersUnits_IneligibilityReason",
                    "\"IsEligibleToVote\" OR " +
                    "\"IneligibilityReason\" IS NOT NULL");
            });

            mb.Entity<Plan4OwnersFund>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName("FK_Plan4OwnersFunds_Association");
                e.HasIndex(x => new { x.AssociationId, x.FundKind })
                    .IsUnique()
                    .HasDatabaseName("UX_Plan4OwnersFunds_Association_Kind");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFunds_RestrictedOpening",
                    "\"FundKind\" = 1 OR CAST(\"OpeningBalance\" AS NUMERIC) >= 0");
            });

            mb.Entity<Plan4OwnersClaim>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName("FK_Plan4OwnersClaims_Association");
                e.HasOne(x => x.Unit).WithMany()
                    .HasForeignKey(x => x.UnitId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName("FK_Plan4OwnersClaims_Unit");
                e.HasIndex(x => new { x.AssociationId, x.ClaimId })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersClaims_Association_ClaimId");
                e.HasIndex(x => new { x.UnitId, x.FundKind, x.DueDate })
                    .HasFilter("NOT \"IsCancelled\"")
                    .HasDatabaseName("IX_Plan4OwnersClaims_Unit_Fund_Due");
                e.HasIndex(x => new { x.AssociationId, x.DueDate })
                    .HasFilter("NOT \"IsCancelled\"")
                    .HasDatabaseName("IX_Plan4OwnersClaims_Association_Due");
                e.HasCheckConstraint("CK_Plan4OwnersClaims_Amount",
                    "CAST(\"Amount\" AS NUMERIC) > 0");
                e.HasCheckConstraint("CK_Plan4OwnersClaims_CancelReason",
                    "NOT \"IsCancelled\" OR \"CancelReason\" IS NOT NULL");
            });

            mb.Entity<Plan4OwnersReceipt>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName("FK_Plan4OwnersReceipts_Association");
                e.HasOne(x => x.Unit).WithMany()
                    .HasForeignKey(x => x.UnitId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName("FK_Plan4OwnersReceipts_Unit");
                e.HasIndex(x => x.Number).IsUnique()
                    .HasDatabaseName("UX_Plan4OwnersReceipts_Number");
                e.HasIndex(x => new
                        { x.AssociationId, x.ReceiptYear, x.Sequence })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersReceipts_Association_Year_Sequence");
                e.HasIndex(x => x.ReversalNumber).IsUnique()
                    .HasFilter("\"ReversalNumber\" IS NOT NULL")
                    .HasDatabaseName(
                        "UX_Plan4OwnersReceipts_ReversalNumber");
                e.HasIndex(x => new { x.AssociationId, x.IdempotencyKey })
                    .IsUnique()
                    .HasFilter("\"IdempotencyKey\" IS NOT NULL")
                    .HasDatabaseName("UX_Plan4OwnersReceipts_Idempotency");
                e.HasIndex(x => new { x.UnitId, x.ReceiptDate })
                    .HasDatabaseName("IX_Plan4OwnersReceipts_Unit_Date");
                e.HasCheckConstraint("CK_Plan4OwnersReceipts_Amount",
                    "CAST(\"Amount\" AS NUMERIC) > 0");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersReceipts_AdvanceAmounts",
                    "CAST(\"AdvanceOriginalAmount\" AS NUMERIC) >= 0 AND " +
                    "CAST(\"AdvanceAppliedAmount\" AS NUMERIC) >= 0 AND " +
                    "CAST(\"AdvanceRefundedAmount\" AS NUMERIC) >= 0 AND " +
                    "CAST(\"AdvanceAppliedAmount\" AS NUMERIC) + CAST(\"AdvanceRefundedAmount\" AS NUMERIC) " +
                    "<= CAST(\"AdvanceOriginalAmount\" AS NUMERIC) AND " +
                    "CAST(\"AdvanceOriginalAmount\" AS NUMERIC) <= CAST(\"Amount\" AS NUMERIC)");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersReceipts_ReversalFields",
                    "(\"Status\" = 1 AND \"ReversalNumber\" IS NOT NULL AND " +
                    "\"ReversalDate\" IS NOT NULL AND " +
                    "\"ReversalReason\" IS NOT NULL AND " +
                    "\"ReversalDate\" >= \"ReceiptDate\") OR " +
                    "(\"Status\" <> 1 AND \"ReversalNumber\" IS NULL)");
            });

            mb.Entity<Plan4OwnersReceiptAllocation>(e =>
            {
                e.HasOne(x => x.Receipt).WithMany(x => x.Allocations)
                    .HasForeignKey(x => x.ReceiptId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersReceiptAllocations_Receipt");
                e.HasOne(x => x.Claim).WithMany()
                    .HasForeignKey(x => x.ClaimId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersReceiptAllocations_Claim");
                e.HasIndex(x => new { x.ReceiptId, x.ClaimId, x.Source })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersReceiptAllocations_" +
                        "Receipt_Claim_Source");
                e.HasIndex(x => new { x.ClaimId, x.IsReversed })
                    .HasDatabaseName(
                        "IX_Plan4OwnersReceiptAllocations_Claim_Active");
                e.HasIndex(x => x.ReceiptId)
                    .HasDatabaseName(
                        "IX_Plan4OwnersReceiptAllocations_Receipt");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersReceiptAllocations_Amount",
                    "CAST(\"Amount\" AS NUMERIC) > 0");
            });

            mb.Entity<Plan4OwnersFundExpense>(e =>
            {
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersFundExpenses_Association");
                e.HasIndex(x => new
                        { x.AssociationId, x.FundKind, x.ExpenseDate })
                    .HasDatabaseName(
                        "IX_Plan4OwnersFundExpenses_Association_Fund_Date");
                e.HasCheckConstraint("CK_Plan4OwnersFundExpenses_Amount",
                    "CAST(\"Amount\" AS NUMERIC) > 0");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFundExpenses_NotDeposit",
                    "\"FundKind\" <> 3");
            });

            mb.Entity<Plan4OwnersFundTransfer>(e =>
            {
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersFundTransfers_Association");
                e.HasIndex(x => new { x.AssociationId, x.TransferDate })
                    .HasDatabaseName(
                        "IX_Plan4OwnersFundTransfers_Association_Date");
                e.HasCheckConstraint("CK_Plan4OwnersFundTransfers_Amount",
                    "CAST(\"Amount\" AS NUMERIC) > 0");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFundTransfers_DifferentFunds",
                    "\"FromFundKind\" <> \"ToFundKind\"");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersFundTransfers_NotFromDeposit",
                    "\"FromFundKind\" <> 3");
            });

            mb.Entity<Plan4OwnersAdvanceRefund>(e =>
            {
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersAdvanceRefunds_Association");
                e.HasOne(x => x.Unit).WithMany()
                    .HasForeignKey(x => x.UnitId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName("FK_Plan4OwnersAdvanceRefunds_Unit");
                e.HasIndex(x => new { x.UnitId, x.FundKind })
                    .HasDatabaseName(
                        "IX_Plan4OwnersAdvanceRefunds_Unit_Fund");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersAdvanceRefunds_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
            });

            mb.Entity<Plan4OwnersAdvanceRefundSource>(e =>
            {
                e.HasKey(x => new { x.RefundId, x.ReceiptId });
                e.HasOne(x => x.Refund).WithMany(x => x.Sources)
                    .HasForeignKey(x => x.RefundId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName(
                        "FK_Plan4OwnersAdvanceRefundSources_Refund");
                e.HasOne(x => x.Receipt).WithMany()
                    .HasForeignKey(x => x.ReceiptId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersAdvanceRefundSources_Receipt");
                e.HasIndex(x => x.ReceiptId)
                    .HasDatabaseName(
                        "IX_Plan4OwnersAdvanceRefundSources_Receipt");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersAdvanceRefundSources_Amount",
                    "CAST(\"Amount\" AS NUMERIC) > 0");
            });
        }

        private static void ConfigureGovernance(ModelBuilder mb)
        {
            mb.Entity<Plan4OwnersQuorumRule>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersQuorumRules_Association");
                e.HasIndex(x => new { x.AssociationId, x.EffectiveFrom })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersQuorumRules_Association_From");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersQuorumRules_Fractions",
                    "CAST(\"FirstCallFraction\" AS NUMERIC) > 0 AND CAST(\"FirstCallFraction\" AS NUMERIC) <= 1 " +
                    "AND (\"SecondCallFraction\" IS NULL OR " +
                    "(CAST(\"SecondCallFraction\" AS NUMERIC) > 0 AND " +
                    "CAST(\"SecondCallFraction\" AS NUMERIC) <= 1))");
                e.HasCheckConstraint("CK_Plan4OwnersQuorumRules_Limits",
                    "\"MinimumNoticeDays\" >= 0 AND \"MaxProxiesPerHolder\" >= 0");
            });

            mb.Entity<Plan4OwnersMeeting>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName("FK_Plan4OwnersMeetings_Association");
                e.HasOne(x => x.QuorumRule).WithMany()
                    .HasForeignKey(x => x.QuorumRuleId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersMeetings_QuorumRule");
                e.HasIndex(x => new
                        { x.AssociationId, x.ScheduledAtUtc, x.Status })
                    .HasDatabaseName(
                        "IX_Plan4OwnersMeetings_Association_Scheduled");
                e.HasCheckConstraint("CK_Plan4OwnersMeetings_CallNumber",
                    "\"CallNumber\" >= 1");
            });

            mb.Entity<Plan4OwnersMeetingAgendaItem>(e =>
            {
                e.HasKey(x => new { x.MeetingId, x.SortOrder });
                e.HasOne(x => x.Meeting).WithMany(x => x.AgendaItems)
                    .HasForeignKey(x => x.MeetingId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName(
                        "FK_Plan4OwnersMeetingAgendaItems_Meeting");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersMeetingAgendaItems_Order",
                    "\"SortOrder\" >= 1");
            });

            mb.Entity<Plan4OwnersProxyGrant>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasOne(x => x.GrantorUnit).WithMany()
                    .HasForeignKey(x => x.GrantorUnitId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersProxyGrants_GrantorUnit");
                e.HasOne(x => x.HolderUnit).WithMany()
                    .HasForeignKey(x => x.HolderUnitId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersProxyGrants_HolderUnit");
                e.HasOne(x => x.Meeting).WithMany()
                    .HasForeignKey(x => x.MeetingId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName("FK_Plan4OwnersProxyGrants_Meeting");
                e.HasIndex(x => new
                        { x.GrantorUnitId, x.ValidFrom, x.ValidTo })
                    .HasDatabaseName(
                        "IX_Plan4OwnersProxyGrants_Grantor_Validity");
                e.HasIndex(x => x.MeetingId)
                    .HasFilter("\"MeetingId\" IS NOT NULL")
                    .HasDatabaseName("IX_Plan4OwnersProxyGrants_Meeting");
                e.HasIndex(x => x.HolderKey)
                    .HasDatabaseName("IX_Plan4OwnersProxyGrants_Holder");
                e.HasCheckConstraint("CK_Plan4OwnersProxyGrants_Dates",
                    "\"ValidTo\" IS NULL OR \"ValidTo\" >= \"ValidFrom\"");
            });

            mb.Entity<Plan4OwnersMeetingAttendance>(e =>
            {
                e.HasKey(x => new { x.MeetingId, x.UnitId });
                e.HasOne(x => x.Meeting).WithMany(x => x.Attendances)
                    .HasForeignKey(x => x.MeetingId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName(
                        "FK_Plan4OwnersMeetingAttendances_Meeting");
                e.HasOne(x => x.Unit).WithMany()
                    .HasForeignKey(x => x.UnitId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersMeetingAttendances_Unit");
                e.HasOne(x => x.Proxy).WithMany()
                    .HasForeignKey(x => x.ProxyId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersMeetingAttendances_Proxy");
                e.HasIndex(x => x.UnitId)
                    .HasDatabaseName(
                        "IX_Plan4OwnersMeetingAttendances_Unit");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersMeetingAttendances_ProxyMode",
                    "(\"Mode\" = 1 AND \"ProxyId\" IS NOT NULL) OR " +
                    "(\"Mode\" <> 1 AND \"ProxyId\" IS NULL)");
            });

            mb.Entity<Plan4OwnersResolution>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasOne(x => x.Meeting).WithMany(x => x.Resolutions)
                    .HasForeignKey(x => x.MeetingId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersResolutions_Meeting");
                e.HasIndex(x => new { x.MeetingId, x.Status })
                    .HasDatabaseName(
                        "IX_Plan4OwnersResolutions_Meeting_Status");
                // مهمة 46: رقم القرار يُولّد max+1 على نطاق
                // الاتحاد (عبر الاجتماع)؛ لا عمود اتحاد هنا
                // فالقيد الآمن على الاجتماع وحده — لا يرفض
                // بيانات مشروعة ويمنع التكرار داخله، وسباق
                // اجتماعين بنفس الاتحاد يبقى للخدمة/المراجعة.
                // صفر = قرار سابق على الترقيم (ترحيل 2805)
                // فيُستثنى بالمرشح ولا قيد فحص >= 1.
                e.HasIndex(x => new
                        { x.MeetingId, x.ResolutionNumber })
                    .IsUnique()
                    .HasFilter("\"ResolutionNumber\" > 0")
                    .HasDatabaseName(
                        "UX_Plan4OwnersResolutions_Meeting_Number");
                e.HasCheckConstraint("CK_Plan4OwnersResolutions_Fraction",
                    "CAST(\"RequiredFraction\" AS NUMERIC) > 0 AND CAST(\"RequiredFraction\" AS NUMERIC) <= 1");
            });

            mb.Entity<Plan4OwnersResolutionBallot>(e =>
            {
                e.HasKey(x => new { x.ResolutionId, x.UnitId });
                e.HasOne(x => x.Resolution).WithMany(x => x.Ballots)
                    .HasForeignKey(x => x.ResolutionId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName(
                        "FK_Plan4OwnersResolutionBallots_Resolution");
                e.HasOne(x => x.Unit).WithMany()
                    .HasForeignKey(x => x.UnitId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersResolutionBallots_Unit");
                e.HasOne(x => x.Proxy).WithMany()
                    .HasForeignKey(x => x.ProxyId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersResolutionBallots_Proxy");
                e.HasIndex(x => x.UnitId)
                    .HasDatabaseName(
                        "IX_Plan4OwnersResolutionBallots_Unit");
            });
        }

        private static void ConfigureMaintenance(ModelBuilder mb)
        {
            mb.Entity<Plan4OwnersMaintenancePlan>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersMaintenancePlans_Association");
                e.HasIndex(x => x.AssetId)
                    .HasDatabaseName(
                        "IX_Plan4OwnersMaintenancePlans_Asset");
                e.HasIndex(x => new
                    {
                        x.AssociationId, x.IsActive, x.LastCompletedOn
                    })
                    .HasDatabaseName(
                        "IX_Plan4OwnersMaintenancePlans_" +
                        "Association_Active");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersMaintenancePlans_Interval",
                    "\"IntervalCount\" >= 1 AND \"GraceDays\" >= 0 AND " +
                    "\"LeadAlertDays\" >= 0");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersMaintenancePlans_EstimatedCost",
                    "\"EstimatedCost\" IS NULL OR CAST(\"EstimatedCost\" AS NUMERIC) >= 0");
            });

            mb.Entity<Plan4OwnersMaintenanceChecklistItem>(e =>
            {
                e.HasOne(x => x.Plan).WithMany(x => x.ChecklistItems)
                    .HasForeignKey(x => x.PlanId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName(
                        "FK_Plan4OwnersMaintenanceChecklistItems_Plan");
                e.HasIndex(x => new { x.PlanId, x.SortOrder })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersMaintenanceChecklistItems_" +
                        "Plan_Order");
            });

            mb.Entity<Plan4OwnersMaintenanceCompletion>(e =>
            {
                e.HasOne(x => x.Plan).WithMany(x => x.Completions)
                    .HasForeignKey(x => x.PlanId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersMaintenanceCompletions_Plan");
                e.HasIndex(x => new { x.PlanId, x.CompletedOn })
                    .HasDatabaseName(
                        "IX_Plan4OwnersMaintenanceCompletions_Plan_Date");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersMaintenanceCompletions_ActualCost",
                    "\"ActualCost\" IS NULL OR CAST(\"ActualCost\" AS NUMERIC) >= 0");
            });

            mb.Entity<Plan4OwnersMaintenanceCompletionItem>(e =>
            {
                e.HasKey(x => new { x.CompletionId, x.ChecklistItemId });
                e.HasOne(x => x.Completion).WithMany(x => x.Items)
                    .HasForeignKey(x => x.CompletionId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName(
                        "FK_Plan4OwnersMaintenanceCompletionItems_" +
                        "Completion");
                e.HasOne(x => x.ChecklistItem).WithMany()
                    .HasForeignKey(x => x.ChecklistItemId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersMaintenanceCompletionItems_Item");
            });

            mb.Entity<Plan4OwnersWorkOrder>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasOne(x => x.Association).WithMany()
                    .HasForeignKey(x => x.AssociationId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .HasConstraintName(
                        "FK_Plan4OwnersWorkOrders_Association");
                e.HasIndex(x => new
                        { x.AssociationId, x.Status, x.DueAtUtc })
                    .HasDatabaseName(
                        "IX_Plan4OwnersWorkOrders_Association_Status_Due");
                e.HasIndex(x => new { x.Source, x.SourceReferenceId })
                    .HasFilter("\"SourceReferenceId\" IS NOT NULL")
                    .HasDatabaseName("IX_Plan4OwnersWorkOrders_Source");
                e.HasCheckConstraint("CK_Plan4OwnersWorkOrders_Costs",
                    "(\"EstimatedCost\" IS NULL OR CAST(\"EstimatedCost\" AS NUMERIC) >= 0) AND " +
                    "(\"ActualCost\" IS NULL OR CAST(\"ActualCost\" AS NUMERIC) >= 0)");
            });
        }
    }
}
