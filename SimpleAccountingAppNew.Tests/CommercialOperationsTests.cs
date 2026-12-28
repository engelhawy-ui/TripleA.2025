using System;
using System.Linq;
using SimpleAccountingAppNew.Services.CommercialOperations;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// أساس العمليات التجارية المعزول: فرص CRM وعروض أسعار وتنبيهات
    /// تحصيل (دون إرسال) ومخطط جانت وجداول ساعات. منطق نقي
    /// decimal بلا قاعدة ولا واجهة ولا ترحيل.
    /// </summary>
    public class CommercialOperationsTests
    {
        private static readonly DateOnly Today = new(2026, 12, 26);

        // ---------- فرص CRM ----------

        [Fact]
        public void Crm_DefaultProbabilityPerStage()
        {
            Assert.Equal(10m, CrmOpportunityLogic.DefaultProbability(
                OpportunityStage.New));
            Assert.Equal(25m, CrmOpportunityLogic.DefaultProbability(
                OpportunityStage.Qualified));
            Assert.Equal(50m, CrmOpportunityLogic.DefaultProbability(
                OpportunityStage.Proposal));
            Assert.Equal(75m, CrmOpportunityLogic.DefaultProbability(
                OpportunityStage.Negotiation));
            Assert.Equal(100m, CrmOpportunityLogic.DefaultProbability(
                OpportunityStage.Won));
            Assert.Equal(0m, CrmOpportunityLogic.DefaultProbability(
                OpportunityStage.Lost));
            Assert.Equal("تفاوض", CrmOpportunityLogic.StageLabel(
                OpportunityStage.Negotiation));
        }

        [Fact]
        public void Crm_WeightedValueUsesDefaultOrManualProbability()
        {
            var proposal = new CrmOpportunity(
                "O1", "عميل أ", "ترخيص", OpportunityStage.Proposal,
                200_000m);
            Assert.Equal(100_000m,
                CrmOpportunityLogic.WeightedValue(proposal));

            var manual = proposal with { ProbabilityPercent = 80m };
            Assert.Equal(160_000m,
                CrmOpportunityLogic.WeightedValue(manual));

            // المكسب والخسارة يتجاهلان الاحتمال اليدوي.
            var won = proposal with
            {
                Stage = OpportunityStage.Won,
                ProbabilityPercent = 10m
            };
            Assert.Equal(200_000m,
                CrmOpportunityLogic.WeightedValue(won));
            var lost = proposal with
            {
                Stage = OpportunityStage.Lost,
                ProbabilityPercent = 90m
            };
            Assert.Equal(0m, CrmOpportunityLogic.WeightedValue(lost));
        }

        [Fact]
        public void Crm_OverdueFollowUpStates()
        {
            var overdue = new CrmOpportunity(
                "O1", "عميل أ", "ترخيص", OpportunityStage.Qualified,
                50_000m, NextFollowUpDate: new DateOnly(2026, 12, 20));
            Assert.True(CrmOpportunityLogic.IsFollowUpOverdue(
                overdue, Today));
            Assert.Equal(6, CrmOpportunityLogic.FollowUpOverdueDays(
                overdue, Today));

            var dueToday = overdue with { NextFollowUpDate = Today };
            Assert.Equal(FollowUpState.DueToday,
                CrmOpportunityLogic.FollowUpStateOn(dueToday, Today));

            var unscheduled = overdue with { NextFollowUpDate = null };
            Assert.Equal(FollowUpState.NotScheduled,
                CrmOpportunityLogic.FollowUpStateOn(unscheduled, Today));

            // المغلقة لا متابعة لها ولو فات موعدها.
            var won = overdue with { Stage = OpportunityStage.Won };
            Assert.Equal(FollowUpState.Closed,
                CrmOpportunityLogic.FollowUpStateOn(won, Today));
            Assert.Equal(0, CrmOpportunityLogic.FollowUpOverdueDays(
                won, Today));
        }

        [Fact]
        public void Crm_StageTransitions()
        {
            Assert.True(CrmOpportunityLogic.CanTransition(
                OpportunityStage.New, OpportunityStage.Won));
            Assert.True(CrmOpportunityLogic.CanTransition(
                OpportunityStage.Negotiation, OpportunityStage.Proposal));
            Assert.False(CrmOpportunityLogic.CanTransition(
                OpportunityStage.Won, OpportunityStage.Proposal));
            Assert.True(CrmOpportunityLogic.CanTransition(
                OpportunityStage.Won, OpportunityStage.Proposal,
                reopen: true));
            Assert.False(CrmOpportunityLogic.CanTransition(
                OpportunityStage.Won, OpportunityStage.Lost,
                reopen: true));
        }

        [Fact]
        public void Crm_ValidateRejectsBadValues()
        {
            var bad = new CrmOpportunity(
                "", "", "", OpportunityStage.New, -1m,
                ProbabilityPercent: 120m);
            var errors = CrmOpportunityLogic.Validate(bad);
            Assert.True(errors.Count >= 4);
            Assert.Contains(errors, e => e.Contains("احتمال"));
        }

        [Fact]
        public void Crm_PipelineSummary()
        {
            var opportunities = new[]
            {
                new CrmOpportunity("A", "عميل أ", "ترخيص",
                    OpportunityStage.Proposal, 200_000m,
                    NextFollowUpDate: new DateOnly(2026, 12, 20)),
                new CrmOpportunity("B", "عميل ب", "إشراف",
                    OpportunityStage.Negotiation, 100_000m,
                    NextFollowUpDate: new DateOnly(2026, 12, 25)),
                new CrmOpportunity("C", "عميل ج", "تصميم",
                    OpportunityStage.Won, 50_000m),
                new CrmOpportunity("D", "عميل د", "تصميم",
                    OpportunityStage.Lost, 30_000m),
                new CrmOpportunity("E", "عميل هـ", "ترخيص",
                    OpportunityStage.New, 40_000m,
                    NextFollowUpDate: new DateOnly(2027, 1, 5))
            };
            var summary = CrmOpportunityLogic.Summarize(
                opportunities, Today);
            Assert.Equal(3, summary.OpenCount);
            Assert.Equal(1, summary.WonCount);
            Assert.Equal(1, summary.LostCount);
            Assert.Equal(340_000m, summary.OpenValue);
            // 100 ألف + 75 ألف + 4 آلاف.
            Assert.Equal(179_000m, summary.WeightedOpenValue);
            Assert.Equal(50_000m, summary.WonValue);
            // الأكثر تأخرًا أولًا.
            Assert.Equal(new[] { "A", "B" },
                summary.OverdueFollowUps.Select(o => o.Id).ToArray());
            var proposalStage = summary.ByStage.Single(
                s => s.Stage == OpportunityStage.Proposal);
            Assert.Equal(1, proposalStage.Count);
            Assert.Equal(100_000m, proposalStage.WeightedValue);
        }

        // ---------- عروض الأسعار ----------

        private static Quotation SampleQuotation(
            QuotationStatus status = QuotationStatus.Sent) =>
            new("Q1", "QT-2026-001", "عميل أ",
                new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
                status,
                new[]
                {
                    new QuotationLine("تصميم معماري", 2m, "لوحة",
                        10_000m, LineDiscountPercent: 10m),
                    new QuotationLine("إشراف", 1m, "شهر", 5_000m)
                },
                DiscountPercent: 10m,
                DiscountAmount: 700m,
                TaxPercent: 14m);

        [Fact]
        public void Quotation_TotalsWithLineAndGeneralDiscountAndTax()
        {
            var totals = QuotationLogic.Totals(SampleQuotation());
            Assert.Equal(25_000m, totals.LinesGross);
            Assert.Equal(2_000m, totals.LinesDiscount);
            Assert.Equal(23_000m, totals.Subtotal);
            // 10% من 23000 = 2300 ثم مبلغ ثابت 700.
            Assert.Equal(3_000m, totals.GeneralDiscount);
            Assert.Equal(20_000m, totals.TaxableAmount);
            Assert.Equal(2_800m, totals.TaxAmount);
            Assert.Equal(22_800m, totals.GrandTotal);
        }

        [Fact]
        public void Quotation_FixedDiscountCappedAtSubtotal()
        {
            var quotation = new Quotation(
                "Q2", "QT-2", "عميل ب", Today, Today.AddDays(15),
                QuotationStatus.Draft,
                new[] { new QuotationLine("بند", 1m, "عدد", 1_000m) },
                DiscountAmount: 5_000m, TaxPercent: 14m);
            var totals = QuotationLogic.Totals(quotation);
            Assert.Equal(0m, totals.TaxableAmount);
            Assert.Equal(0m, totals.TaxAmount);
            Assert.Equal(0m, totals.GrandTotal);
        }

        [Fact]
        public void Quotation_ValidityAndExpiry()
        {
            var quotation = SampleQuotation();
            Assert.True(QuotationLogic.IsValidOn(
                quotation, new DateOnly(2026, 12, 31)));
            Assert.Equal(0, QuotationLogic.DaysRemaining(
                quotation, new DateOnly(2026, 12, 31)));
            Assert.Equal(QuotationStatus.Sent,
                QuotationLogic.EffectiveStatus(
                    quotation, new DateOnly(2026, 12, 31)));
            Assert.Equal(QuotationStatus.Expired,
                QuotationLogic.EffectiveStatus(
                    quotation, new DateOnly(2027, 1, 1)));
            var blockers = QuotationLogic.AcceptBlockers(
                quotation, new DateOnly(2027, 1, 1));
            Assert.Contains(blockers, b => b.Contains("صلاحية"));
            Assert.Empty(QuotationLogic.AcceptBlockers(
                quotation, Today));

            // المقبول لا ينتهي بانقضاء الصلاحية.
            var accepted = SampleQuotation(QuotationStatus.Accepted);
            Assert.Equal(QuotationStatus.Accepted,
                QuotationLogic.EffectiveStatus(
                    accepted, new DateOnly(2027, 6, 1)));
        }

        [Fact]
        public void Quotation_ConvertAcceptedToContractDataOnly()
        {
            var result = QuotationLogic.ConvertToContractData(
                SampleQuotation(QuotationStatus.Accepted),
                "C-2027-001", new DateOnly(2027, 1, 10));
            Assert.True(result.Success);
            Assert.NotNull(result.Contract);
            Assert.Equal("C-2027-001", result.Contract!.ContractNumber);
            Assert.Equal("QT-2026-001",
                result.Contract.SourceQuotationNumber);
            Assert.Equal(20_000m, result.Contract.NetAmount);
            Assert.Equal(2_800m, result.Contract.TaxAmount);
            Assert.Equal(22_800m, result.Contract.TotalAmount);
            Assert.Equal(2, result.Contract.Lines.Count);
            Assert.Equal(18_000m, result.Contract.Lines[0].LineTotal);
        }

        [Fact]
        public void Quotation_ConvertRejectsUnacceptedOrConverted()
        {
            var sent = QuotationLogic.ConvertToContractData(
                SampleQuotation(), "C-1", Today);
            Assert.False(sent.Success);
            Assert.Null(sent.Contract);
            Assert.Contains(sent.Reasons, r => r.Contains("مقبول"));

            var converted = QuotationLogic.ConvertToContractData(
                SampleQuotation(QuotationStatus.Converted),
                "C-1", Today);
            Assert.False(converted.Success);
            Assert.Contains(converted.Reasons,
                r => r.Contains("من قبل"));

            var noNumber = QuotationLogic.ConvertToContractData(
                SampleQuotation(QuotationStatus.Accepted), " ", Today);
            Assert.False(noNumber.Success);
        }

        [Fact]
        public void Quotation_ValidateRejectsBadValues()
        {
            var bad = new Quotation(
                "Q3", "QT-3", "عميل ج", Today, Today.AddDays(-1),
                QuotationStatus.Draft,
                new[] { new QuotationLine("", 0m, "عدد", -5m) },
                TaxPercent: 140m);
            var errors = QuotationLogic.Validate(bad);
            Assert.True(errors.Count >= 4);
            var empty = bad with
            {
                ValidUntil = Today.AddDays(10),
                Lines = Array.Empty<QuotationLine>(),
                TaxPercent = 14m
            };
            Assert.Contains(QuotationLogic.Validate(empty),
                e => e.Contains("بلا بنود"));
        }

        // ---------- تنبيهات التحصيل (دون إرسال) ----------

        [Theory]
        [InlineData(-8, null)]
        [InlineData(-7, CollectionSeverity.Upcoming)]
        [InlineData(-1, CollectionSeverity.Upcoming)]
        [InlineData(0, CollectionSeverity.DueToday)]
        [InlineData(1, CollectionSeverity.Gentle)]
        [InlineData(7, CollectionSeverity.Gentle)]
        [InlineData(8, CollectionSeverity.Firm)]
        [InlineData(30, CollectionSeverity.Firm)]
        [InlineData(31, CollectionSeverity.Escalated)]
        [InlineData(60, CollectionSeverity.Escalated)]
        [InlineData(61, CollectionSeverity.Critical)]
        public void Collection_SeverityBoundaries(
            int daysOverdue, CollectionSeverity? expected) =>
            Assert.Equal(expected,
                CollectionReminderLogic.SeverityFor(daysOverdue));

        [Fact]
        public void Collection_AlertsExcludeSettledAndFarFuture()
        {
            var receivables = new[]
            {
                new ReceivableDue("R1", "عميل أ", "فاتورة 101",
                    Today.AddDays(-90), 10_000m, PaidAmount: 2_500m),
                new ReceivableDue("R2", "عميل ب", "دفعة عقد 5",
                    Today.AddDays(-3), 4_000m),
                new ReceivableDue("R3", "عميل ج", "فاتورة 102",
                    Today.AddDays(5), 6_000m),
                new ReceivableDue("R4", "عميل د", "فاتورة 103",
                    Today.AddDays(-40), 3_000m, PaidAmount: 3_000m),
                new ReceivableDue("R5", "عميل هـ", "فاتورة 104",
                    Today.AddDays(30), 9_000m)
            };
            var alerts = CollectionReminderLogic.BuildAlerts(
                receivables, Today);
            Assert.Equal(3, alerts.Count);
            // الأشد درجة أولًا: حرج ثم ودي ثم قادم.
            Assert.Equal(
                new[]
                {
                    CollectionSeverity.Critical,
                    CollectionSeverity.Gentle,
                    CollectionSeverity.Upcoming
                },
                alerts.Select(a => a.Severity).ToArray());
            Assert.Equal(7_500m, alerts[0].Outstanding);
            Assert.Equal(90, alerts[0].DaysOverdue);
            Assert.Contains("عميل أ", alerts[0].Message);
            Assert.Contains("فاتورة 101", alerts[0].Message);

            var summary = CollectionReminderLogic.Summarize(alerts);
            Assert.Equal(3, summary.AlertCount);
            Assert.Equal(2, summary.OverdueCount);
            Assert.Equal(17_500m, summary.TotalOutstanding);
            Assert.Equal(11_500m, summary.OverdueOutstanding);
            Assert.Equal(1,
                summary.CountBySeverity[CollectionSeverity.Critical]);
        }

        [Fact]
        public void Collection_ValidateAndInvalidPolicy()
        {
            var overpaid = new ReceivableDue(
                "R1", "عميل أ", "فاتورة 1", Today, 1_000m,
                PaidAmount: 1_500m);
            Assert.Contains(
                CollectionReminderLogic.Validate(overpaid),
                e => e.Contains("أكبر"));
            Assert.Throws<ArgumentException>(() =>
                CollectionReminderLogic.BuildAlerts(
                    Array.Empty<ReceivableDue>(), Today,
                    new CollectionPolicy(7, 30, 7, 60)));
        }

        // ---------- مخطط جانت ----------

        private static GanttTask[] SampleTasks() => new[]
        {
            new GanttTask("A", "تصميم", 5, Phase: "تصميم",
                PercentComplete: 100m),
            new GanttTask("B", "تراخيص", 3, new[] { "A" },
                Phase: "تراخيص", PercentComplete: 50m),
            new GanttTask("C", "هيكل خرساني", 10, new[] { "B" },
                Phase: "تنفيذ", PercentComplete: 20m),
            new GanttTask("E", "توريدات", 4, new[] { "A" },
                Phase: "تنفيذ"),
            new GanttTask("F", "تسليم الهيكل", 0, new[] { "C" },
                Phase: "تنفيذ")
        };

        [Fact]
        public void Gantt_ScheduleFloatAndCriticalPath()
        {
            var start = new DateOnly(2027, 1, 1);
            var analysis = GanttScheduleLogic.Analyze(
                SampleTasks(), start);
            Assert.True(analysis.Success);
            Assert.Empty(analysis.Errors);
            // 5 + 3 + 10 = 18 يومًا.
            Assert.Equal(18, analysis.ProjectDurationDays);
            Assert.Equal(new DateOnly(2027, 1, 18),
                analysis.ProjectFinishDate);
            Assert.Equal(new[] { "A", "B", "C", "F" },
                analysis.CriticalPathIds.ToArray());

            var a = analysis.Schedule.Single(s => s.Task.Id == "A");
            Assert.Equal(0, a.EarliestStartDay);
            Assert.Equal(5, a.EarliestFinishDay);
            Assert.Equal(new DateOnly(2027, 1, 5), a.FinishDate);
            Assert.True(a.IsCritical);

            var e = analysis.Schedule.Single(s => s.Task.Id == "E");
            Assert.Equal(5, e.EarliestStartDay);
            Assert.Equal(9, e.EarliestFinishDay);
            Assert.Equal(9, e.TotalFloatDays);
            Assert.False(e.IsCritical);

            var milestone = analysis.Schedule.Single(
                s => s.Task.Id == "F");
            Assert.True(milestone.Task.IsMilestone);
            Assert.Equal(new DateOnly(2027, 1, 19),
                milestone.StartDate);
            Assert.Equal(milestone.StartDate, milestone.FinishDate);
        }

        [Fact]
        public void Gantt_PhaseSummaries()
        {
            var analysis = GanttScheduleLogic.Analyze(
                SampleTasks(), new DateOnly(2027, 1, 1));
            var execution = analysis.Phases.Single(
                p => p.Phase == "تنفيذ");
            Assert.Equal(3, execution.TaskCount);
            Assert.Equal(5, execution.StartDay);
            Assert.Equal(18, execution.FinishDay);
            // (20×10 + 0×4 + 0) ÷ 14 = 14.29.
            Assert.Equal(14.29m, execution.PercentComplete);
            Assert.Equal(2, execution.CriticalTaskCount);
            var design = analysis.Phases.Single(
                p => p.Phase == "تصميم");
            Assert.Equal(100m, design.PercentComplete);
        }

        [Fact]
        public void Gantt_CycleIsDetected()
        {
            var tasks = new[]
            {
                new GanttTask("X", "مهمة س", 2, new[] { "Y" }),
                new GanttTask("Y", "مهمة ص", 2, new[] { "X" }),
                new GanttTask("Z", "مهمة ع", 1)
            };
            var analysis = GanttScheduleLogic.Analyze(tasks, Today);
            Assert.False(analysis.Success);
            Assert.Contains(analysis.Errors,
                e => e.Contains("دورة") && e.Contains("X"));
            Assert.Empty(analysis.Schedule);
        }

        [Fact]
        public void Gantt_ValidateAndEmpty()
        {
            var bad = new[]
            {
                new GanttTask("A", "تصميم", -1),
                new GanttTask("A", "مكررة", 1, new[] { "A", "ZZ" })
            };
            var errors = GanttScheduleLogic.Validate(bad);
            Assert.Contains(errors, e => e.Contains("مكرر"));
            Assert.Contains(errors, e => e.Contains("نفسها"));
            Assert.Contains(errors, e => e.Contains("غير موجودة"));
            Assert.Contains(errors, e => e.Contains("سالبة"));

            var empty = GanttScheduleLogic.Analyze(
                Array.Empty<GanttTask>(), Today);
            Assert.True(empty.Success);
            Assert.Equal(0, empty.ProjectDurationDays);
            Assert.Null(empty.ProjectFinishDate);
        }

        // ---------- جداول الساعات ----------

        private static TimesheetEntry[] SampleEntries() => new[]
        {
            new TimesheetEntry("T1", "مهندس أ", new DateOnly(2026, 12, 21),
                "قطعة 278", 8m, 6m, 100m, BillingRate: 250m),
            new TimesheetEntry("T2", "مهندس أ", new DateOnly(2026, 12, 22),
                "قطعة 278", 8m, 8m, 100m, BillingRate: 250m),
            new TimesheetEntry("T3", "مهندس ب", new DateOnly(2026, 12, 21),
                "قطعة 278", 8m, 2m, 50m, BillingRate: 250m)
        };

        [Fact]
        public void Timesheet_EmployeeUtilizationAndHourlyCost()
        {
            var summaries = TimesheetLogic.SummarizeByEmployee(
                SampleEntries());
            Assert.Equal(2, summaries.Count);
            // الأعلى استغلالًا أولًا.
            var a = summaries[0];
            Assert.Equal("مهندس أ", a.EmployeeName);
            Assert.Equal(16m, a.TotalHours);
            Assert.Equal(14m, a.BillableHours);
            Assert.Equal(2m, a.NonBillableHours);
            Assert.Equal(87.5m, a.UtilizationPercent);
            Assert.Equal(1_600m, a.TotalCost);
            Assert.Equal(3_500m, a.BillableValue);
            Assert.Equal(100m, a.AverageHourlyCost);
            // 1600 ÷ 14 = 114.29.
            Assert.Equal(114.29m, a.CostPerBillableHour);
            Assert.Equal("جيد",
                TimesheetLogic.UtilizationLabel(a.UtilizationPercent));

            var b = summaries[1];
            Assert.Equal(25m, b.UtilizationPercent);
            Assert.Equal("منخفض",
                TimesheetLogic.UtilizationLabel(b.UtilizationPercent));
        }

        [Fact]
        public void Timesheet_ProjectSummary()
        {
            var project = TimesheetLogic.SummarizeByProject(
                SampleEntries()).Single();
            Assert.Equal("قطعة 278", project.ProjectName);
            Assert.Equal(24m, project.TotalHours);
            Assert.Equal(16m, project.BillableHours);
            Assert.Equal(66.67m, project.UtilizationPercent);
            Assert.Equal(2_000m, project.TotalCost);
            Assert.Equal(4_000m, project.BillableValue);
            Assert.Equal(2, project.EmployeeCount);
        }

        [Fact]
        public void Timesheet_UtilizationLabelsAndZero()
        {
            Assert.Equal(0m, TimesheetLogic.UtilizationPercent(0m, 0m));
            Assert.Equal("منخفض", TimesheetLogic.UtilizationLabel(49.99m));
            Assert.Equal("متوسط", TimesheetLogic.UtilizationLabel(50m));
            Assert.Equal("جيد", TimesheetLogic.UtilizationLabel(75m));
            Assert.Equal("جيد", TimesheetLogic.UtilizationLabel(90m));
            Assert.Equal("مرتفع جدًا",
                TimesheetLogic.UtilizationLabel(90.01m));
        }

        [Fact]
        public void Timesheet_ValidateAndPeriodFilter()
        {
            var bad = new[]
            {
                new TimesheetEntry("T1", "مهندس أ", Today,
                    "مشروع", 13m, 14m, -10m),
                new TimesheetEntry("T2", "مهندس أ", Today,
                    "مشروع", 12m, 12m, 100m)
            };
            var errors = TimesheetLogic.Validate(bad);
            Assert.Contains(errors, e => e.Contains("لا تتجاوز"));
            Assert.Contains(errors, e => e.Contains("سالبة"));
            Assert.Contains(errors, e => e.Contains("24 ساعة"));

            var inPeriod = TimesheetLogic.InPeriod(
                SampleEntries(),
                new DateOnly(2026, 12, 22), new DateOnly(2026, 12, 31));
            Assert.Single(inPeriod);
            Assert.Equal("T2", inPeriod[0].Id);
            Assert.Empty(TimesheetLogic.Validate(SampleEntries()));
        }
    }
}
