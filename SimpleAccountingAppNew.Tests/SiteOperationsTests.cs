using System;
using System.Linq;
using SimpleAccountingAppNew.Services.SiteOperations;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات أساس عمليات الموقع النقية: RFI واعتمادات، رسومات
    /// وإصدارات، فحوصات جودة/سلامة وPunch list، تنبيهات BI على
    /// مؤشرات مدخلة، ومراجعة حقول OCR إيصالات. بلا قاعدة ولا واجهة
    /// ولا محرك OCR ولا ترحيل.
    /// </summary>
    public class SiteOperationsTests
    {
        private static readonly DateOnly Today = new(2026, 12, 26);

        // ---------- RFI ----------

        private static RfiItem SampleRfi(RfiState state = RfiState.Submitted) => new(
            "RFI-001", "تفصيلة عزل الحمامات", "ما سمك العزل المطلوب؟",
            "مقاول التنفيذ", "الاستشاري", new DateOnly(2026, 12, 20),
            new DateOnly(2026, 12, 24), state);

        [Fact]
        public void Rfi_ValidateCreate_RequiresResponsibleAndSaneDates()
        {
            Assert.True(RfiLogic.ValidateCreate(SampleRfi()).Allowed);
            var bad = SampleRfi() with { Responsible = " ", DueOn = new DateOnly(2026, 12, 19) };
            var decision = RfiLogic.ValidateCreate(bad);
            Assert.False(decision.Allowed);
            Assert.Equal(2, decision.Reasons.Count);
        }

        [Fact]
        public void Rfi_Overdue_OnlyWhileAwaitingAnswer()
        {
            Assert.True(RfiLogic.IsOverdue(SampleRfi(), Today));
            Assert.Equal(2, RfiLogic.DaysOverdue(SampleRfi(), Today));
            Assert.False(RfiLogic.IsOverdue(SampleRfi(RfiState.Draft), Today));
            Assert.False(RfiLogic.IsOverdue(SampleRfi(RfiState.Answered), Today));
            Assert.False(RfiLogic.IsOverdue(SampleRfi(RfiState.Closed), Today));
        }

        [Fact]
        public void Rfi_DueSoon_WithinWindowAndNotOverdue()
        {
            var item = SampleRfi() with { DueOn = new DateOnly(2026, 12, 27) };
            Assert.True(RfiLogic.IsDueSoon(item, Today));
            Assert.False(RfiLogic.IsDueSoon(SampleRfi(), Today)); // متأخر أصلًا
        }

        [Fact]
        public void Rfi_CanAnswer_BlocksSelfAnswerAndBlankAnswer()
        {
            Assert.True(RfiLogic.CanAnswer(SampleRfi(), "العزل 4 مم", "الاستشاري").Allowed);
            Assert.False(RfiLogic.CanAnswer(SampleRfi(), "رد", "مقاول التنفيذ").Allowed);
            Assert.False(RfiLogic.CanAnswer(SampleRfi(), " ", "الاستشاري").Allowed);
            Assert.False(RfiLogic.CanAnswer(SampleRfi(RfiState.Closed), "رد", "الاستشاري").Allowed);
        }

        [Fact]
        public void Rfi_TransitionsAndClose_RequireAnswerFirst()
        {
            Assert.True(RfiLogic.IsTransitionAllowed(RfiState.Draft, RfiState.Submitted));
            Assert.True(RfiLogic.IsTransitionAllowed(RfiState.Answered, RfiState.Closed));
            Assert.False(RfiLogic.IsTransitionAllowed(RfiState.Submitted, RfiState.Closed));
            Assert.False(RfiLogic.IsTransitionAllowed(RfiState.Closed, RfiState.Submitted));

            Assert.False(RfiLogic.CanClose(SampleRfi()).Allowed);
            var answered = SampleRfi(RfiState.Answered) with { Answer = "العزل 4 مم" };
            Assert.True(RfiLogic.CanClose(answered).Allowed);
        }

        [Fact]
        public void Rfi_SummaryAndUrgencyOrder_CountOverdueByResponsible()
        {
            var items = new[]
            {
                SampleRfi(),
                SampleRfi() with { Number = "RFI-002", DueOn = new DateOnly(2026, 12, 21) },
                SampleRfi(RfiState.Closed) with { Number = "RFI-003" },
                SampleRfi() with
                {
                    Number = "RFI-004", Responsible = "المصمم",
                    DueOn = new DateOnly(2026, 12, 27)
                }
            };
            var summary = RfiLogic.Summarize(items, Today);
            Assert.Equal(4, summary.Total);
            Assert.Equal(2, summary.Overdue);
            Assert.Equal(1, summary.DueSoon);
            Assert.Equal(2, summary.OverdueByResponsible["الاستشاري"]);
            Assert.Equal("RFI-002", RfiLogic.SortByUrgency(items, Today)[0].Number);
        }

        // ---------- Submittals ----------

        private static SubmittalItem SampleSubmittal(
            SubmittalState state = SubmittalState.UnderReview) => new(
            "SUB-010", "سيراميك أرضيات", SubmittalKind.Material,
            "المقاول", "مهندس المواد", new DateOnly(2026, 12, 18),
            new DateOnly(2026, 12, 25), state, Revision: 1, SpecRef: "09 30 00");

        [Fact]
        public void Submittal_ValidateCreate_BlocksSelfReview()
        {
            Assert.True(SubmittalLogic.ValidateCreate(SampleSubmittal()).Allowed);
            var bad = SampleSubmittal() with { ResponsibleReviewer = "المقاول" };
            Assert.False(SubmittalLogic.ValidateCreate(bad).Allowed);
        }

        [Fact]
        public void Submittal_Overdue_OnlyWhileAwaitingDecision()
        {
            Assert.True(SubmittalLogic.IsOverdue(SampleSubmittal(), Today));
            Assert.Equal(1, SubmittalLogic.DaysOverdue(SampleSubmittal(), Today));
            Assert.False(SubmittalLogic.IsOverdue(
                SampleSubmittal(SubmittalState.Approved), Today));
            Assert.False(SubmittalLogic.IsOverdue(
                SampleSubmittal(SubmittalState.ReviseAndResubmit), Today));
        }

        [Fact]
        public void Submittal_CanDecide_NeedsNoteForNonCleanDecisions()
        {
            var item = SampleSubmittal();
            Assert.True(SubmittalLogic.CanDecide(
                item, SubmittalState.Approved, "مهندس المواد", null).Allowed);
            Assert.False(SubmittalLogic.CanDecide(
                item, SubmittalState.Rejected, "مهندس المواد", null).Allowed);
            Assert.True(SubmittalLogic.CanDecide(
                item, SubmittalState.ApprovedWithComments, "مهندس المواد", "بشرط اللون").Allowed);
            Assert.False(SubmittalLogic.CanDecide(
                item, SubmittalState.Approved, "المقاول", null).Allowed);
            Assert.False(SubmittalLogic.CanDecide(
                item, SubmittalState.Closed, "مهندس المواد", null).Allowed);
        }

        [Fact]
        public void Submittal_NextRevision_OnlyWhenResubmissionNeeded()
        {
            Assert.Equal(2, SubmittalLogic.NextRevision(
                SampleSubmittal(SubmittalState.ReviseAndResubmit)));
            Assert.Equal(2, SubmittalLogic.NextRevision(
                SampleSubmittal(SubmittalState.Rejected)));
            Assert.Equal(-1, SubmittalLogic.NextRevision(
                SampleSubmittal(SubmittalState.Approved)));
            Assert.True(SubmittalLogic.IsTransitionAllowed(
                SubmittalState.ReviseAndResubmit, SubmittalState.Submitted));
        }

        [Fact]
        public void Submittal_Summary_CountsStatesAndOverdueReviewer()
        {
            var summary = SubmittalLogic.Summarize(new[]
            {
                SampleSubmittal(),
                SampleSubmittal(SubmittalState.Approved) with { Number = "SUB-011" },
                SampleSubmittal(SubmittalState.Rejected) with { Number = "SUB-012" }
            }, Today);
            Assert.Equal(3, summary.Total);
            Assert.Equal(1, summary.Overdue);
            Assert.Equal(1, summary.Approved);
            Assert.Equal(1, summary.NeedsResubmission);
            Assert.Equal(1, summary.OverdueByReviewer["مهندس المواد"]);
        }

        // ---------- رسومات وإصدارات ----------

        private static DrawingRevision SampleDrawing(
            int revision = 2,
            DrawingApprovalState state = DrawingApprovalState.IssuedForReview) => new(
            "A-101", "مسقط الدور الأرضي", "معماري", revision,
            new DateOnly(2026, 12, 20), "المصمم", state, "drawings/A-101-R2.pdf");

        private static DrawingComment SampleComment(
            bool blocking = true, bool resolved = false, int revision = 2) => new(
            "C-1", "A-101", revision, "الاستشاري", "راجع منسوب المدخل",
            new DateOnly(2026, 12, 21), blocking, resolved,
            resolved ? "المصمم" : null,
            resolved ? new DateOnly(2026, 12, 22) : null,
            resolved ? "عُدّل المنسوب" : null);

        [Fact]
        public void Drawing_ValidateSet_BlocksDuplicateRevisionAndDoubleIfc()
        {
            Assert.True(DrawingRevisionLogic.ValidateSet(new[]
            {
                SampleDrawing(1, DrawingApprovalState.Superseded),
                SampleDrawing(2)
            }).Allowed);

            Assert.False(DrawingRevisionLogic.ValidateSet(new[]
            {
                SampleDrawing(2), SampleDrawing(2)
            }).Allowed);

            Assert.False(DrawingRevisionLogic.ValidateSet(new[]
            {
                SampleDrawing(1, DrawingApprovalState.IssuedForConstruction),
                SampleDrawing(2, DrawingApprovalState.IssuedForConstruction)
            }).Allowed);
        }

        [Fact]
        public void Drawing_CurrentRevision_HighestNonSuperseded()
        {
            var current = DrawingRevisionLogic.CurrentRevision(new[]
            {
                SampleDrawing(1, DrawingApprovalState.Superseded),
                SampleDrawing(3, DrawingApprovalState.Draft),
                SampleDrawing(2, DrawingApprovalState.Approved)
            }, "a-101");
            Assert.NotNull(current);
            Assert.Equal(3, current!.RevisionNumber);
        }

        [Fact]
        public void Drawing_CanApprove_BlockedByOpenBlockingCommentAndSelfApproval()
        {
            var rev = SampleDrawing();
            Assert.True(DrawingRevisionLogic.CanApprove(
                rev, Array.Empty<DrawingComment>(), "الاستشاري").Allowed);
            Assert.False(DrawingRevisionLogic.CanApprove(
                rev, new[] { SampleComment() }, "الاستشاري").Allowed);
            Assert.False(DrawingRevisionLogic.CanApprove(
                rev, Array.Empty<DrawingComment>(), "المصمم").Allowed);
            // تعليق إصدار سابق لا يوقف اعتماد الإصدار الحالي.
            Assert.True(DrawingRevisionLogic.CanApprove(
                rev, new[] { SampleComment(revision: 1) }, "الاستشاري").Allowed);
            // تعليق غير مانع: اعتماد نظيف ممنوع، وبملاحظات مسموح.
            Assert.False(DrawingRevisionLogic.CanApprove(
                rev, new[] { SampleComment(blocking: false) }, "الاستشاري").Allowed);
            Assert.True(DrawingRevisionLogic.CanApprove(
                rev, new[] { SampleComment(blocking: false) }, "الاستشاري",
                withComments: true).Allowed);
        }

        [Fact]
        public void Drawing_Ifc_OnlyAfterApprovalWithoutBlockingComments()
        {
            Assert.False(DrawingRevisionLogic.CanIssueForConstruction(
                SampleDrawing(), Array.Empty<DrawingComment>()).Allowed);
            var approved = SampleDrawing(state: DrawingApprovalState.ApprovedWithComments);
            Assert.True(DrawingRevisionLogic.CanIssueForConstruction(
                approved, new[] { SampleComment(blocking: false) }).Allowed);
            Assert.False(DrawingRevisionLogic.CanIssueForConstruction(
                approved, new[] { SampleComment() }).Allowed);
        }

        [Fact]
        public void Drawing_SupersedeAndResolveComment_Rules()
        {
            Assert.True(DrawingRevisionLogic.CanSupersede(
                SampleDrawing(1, DrawingApprovalState.Approved), SampleDrawing(2)).Allowed);
            Assert.False(DrawingRevisionLogic.CanSupersede(
                SampleDrawing(2), SampleDrawing(2)).Allowed);
            Assert.False(DrawingRevisionLogic.CanSupersede(
                SampleDrawing(1) with { DrawingNumber = "S-201" }, SampleDrawing(2)).Allowed);

            Assert.True(DrawingRevisionLogic.CanResolveComment(
                SampleComment(), "المصمم", "عُدّل المنسوب في الإصدار الحالي").Allowed);
            Assert.False(DrawingRevisionLogic.CanResolveComment(
                SampleComment(), "المصمم", null).Allowed);
            Assert.False(DrawingRevisionLogic.CanResolveComment(
                SampleComment(resolved: true), "المصمم", "تم").Allowed);
        }

        [Fact]
        public void Drawing_Summary_CountsDrawingsAndOpenComments()
        {
            var summary = DrawingRevisionLogic.Summarize(
                new[]
                {
                    SampleDrawing(1, DrawingApprovalState.Superseded),
                    SampleDrawing(2, DrawingApprovalState.IssuedForConstruction),
                    SampleDrawing(1, DrawingApprovalState.IssuedForReview)
                        with { DrawingNumber = "S-201" }
                },
                new[] { SampleComment(), SampleComment(blocking: false, resolved: true) });
            Assert.Equal(2, summary.Drawings);
            Assert.Equal(1, summary.IssuedForConstruction);
            Assert.Equal(1, summary.AwaitingApproval);
            Assert.Equal(1, summary.OpenBlockingComments);
        }

        // ---------- فحوصات جودة/سلامة ----------

        private static InspectionItem SampleInspection(
            InspectionKind kind = InspectionKind.Quality,
            InspectionResult result = InspectionResult.Pending) => new(
            "INS-1", kind, "استلام حديد الأساسات", "محور أ", "مهندس الجودة",
            new DateOnly(2026, 12, 24), result);

        [Fact]
        public void Inspection_FailedResult_RequiresPhotoEvidenceAndNote()
        {
            var item = SampleInspection();
            Assert.False(InspectionLogic.CanRecordResult(item, InspectionResult.Failed,
                Today, Today, Array.Empty<string>(), "غطاء خرساني ناقص").Allowed);
            Assert.False(InspectionLogic.CanRecordResult(item, InspectionResult.Failed,
                Today, Today, new[] { "photos/ins1.jpg" }, null).Allowed);
            Assert.True(InspectionLogic.CanRecordResult(item, InspectionResult.Failed,
                Today, Today, new[] { "photos/ins1.jpg" }, "غطاء خرساني ناقص").Allowed);
            // مرجع مضمّن مرفوض: مراجع ملفات فقط.
            Assert.False(InspectionLogic.CanRecordResult(item, InspectionResult.Failed,
                Today, Today, new[] { "data:image/jpeg;base64,AAAA" }, "سبب").Allowed);
        }

        [Fact]
        public void Inspection_RecordResult_BlocksFutureAndRepeat()
        {
            var item = SampleInspection();
            Assert.False(InspectionLogic.CanRecordResult(item, InspectionResult.Passed,
                Today.AddDays(1), Today, null, null).Allowed);
            Assert.True(InspectionLogic.CanRecordResult(item, InspectionResult.Passed,
                Today, Today, null, null).Allowed);
            Assert.False(InspectionLogic.CanRecordResult(
                SampleInspection(result: InspectionResult.Passed),
                InspectionResult.Failed, Today, Today,
                new[] { "photos/x.jpg" }, "سبب").Allowed);
            Assert.False(InspectionLogic.CanRecordResult(item,
                InspectionResult.PassedWithNotes, Today, Today, null, null).Allowed);
        }

        [Fact]
        public void Inspection_OverdueSafetyAndSummary()
        {
            Assert.True(InspectionLogic.IsOverdue(SampleInspection(), Today));
            Assert.False(InspectionLogic.IsOverdue(
                SampleInspection(result: InspectionResult.Passed), Today));

            var safetyFailed = SampleInspection(InspectionKind.Safety, InspectionResult.Failed);
            Assert.True(InspectionLogic.IsCriticalSafetyFailure(safetyFailed));

            var summary = InspectionLogic.Summarize(new[]
            {
                SampleInspection(result: InspectionResult.Passed),
                SampleInspection(result: InspectionResult.PassedWithNotes) with { Id = "INS-2" },
                safetyFailed with { Id = "INS-3" },
                SampleInspection() with { Id = "INS-4" }
            }, Today);
            Assert.Equal(4, summary.Total);
            Assert.Equal(2, summary.Passed);
            Assert.Equal(1, summary.FailedSafety);
            Assert.Equal(66.7, summary.PassRatePercent);
        }

        // ---------- Punch list ----------

        private static PunchListItem SamplePunch(
            PunchState state = PunchState.Open,
            PunchSeverity severity = PunchSeverity.High) => new(
            "P-1", "شرخ محارة بجوار الباب", "شقة 3", "محارة ودهانات",
            "مقاول التشطيبات", new DateOnly(2026, 12, 20),
            new DateOnly(2026, 12, 24), severity, state,
            new[] { "photos/p1-before.jpg" });

        [Fact]
        public void Punch_ValidateCreate_RequiresBeforePhotoAndResponsible()
        {
            Assert.True(PunchListLogic.ValidateCreate(SamplePunch()).Allowed);
            Assert.False(PunchListLogic.ValidateCreate(
                SamplePunch() with { BeforePhotoRefs = Array.Empty<string>() }).Allowed);
            Assert.False(PunchListLogic.ValidateCreate(
                SamplePunch() with { Responsible = "" }).Allowed);
            Assert.False(PunchListLogic.ValidateCreate(
                SamplePunch() with { BeforePhotoRefs = new[] { "data:image/png;base64,AA" } })
                .Allowed);
        }

        [Fact]
        public void Punch_ReadyAndClose_RequireAfterPhotoAndIndependentVerifier()
        {
            Assert.False(PunchListLogic.CanMarkReadyForVerification(
                SamplePunch(PunchState.InProgress), Array.Empty<string>()).Allowed);
            Assert.True(PunchListLogic.CanMarkReadyForVerification(
                SamplePunch(PunchState.InProgress),
                new[] { "photos/p1-after.jpg" }).Allowed);

            var ready = SamplePunch(PunchState.ReadyForVerification) with
            {
                AfterPhotoRefs = new[] { "photos/p1-after.jpg" }
            };
            Assert.True(PunchListLogic.CanClose(ready, "مهندس الاستلام").Allowed);
            Assert.False(PunchListLogic.CanClose(ready, "مقاول التشطيبات").Allowed);
            Assert.False(PunchListLogic.CanClose(SamplePunch(), "مهندس الاستلام").Allowed);
        }

        [Fact]
        public void Punch_OverdueHandoverAndSummary()
        {
            Assert.True(PunchListLogic.IsOverdue(SamplePunch(), Today));
            Assert.Equal(2, PunchListLogic.DaysOverdue(SamplePunch(), Today));
            Assert.False(PunchListLogic.IsOverdue(
                SamplePunch(PunchState.Deferred), Today));
            Assert.True(PunchListLogic.BlocksHandover(SamplePunch(), Today)); // عالية متأخرة
            Assert.True(PunchListLogic.BlocksHandover(
                SamplePunch(PunchState.Deferred, PunchSeverity.Critical), Today));
            Assert.False(PunchListLogic.BlocksHandover(
                SamplePunch(PunchState.Closed, PunchSeverity.Critical), Today));

            var summary = PunchListLogic.Summarize(new[]
            {
                SamplePunch(),
                SamplePunch(PunchState.Closed) with { Id = "P-2" },
                SamplePunch(PunchState.NotDefect) with { Id = "P-3" }
            }, Today);
            Assert.Equal(50, summary.ClosurePercent);
            Assert.False(summary.CanHandOver);
        }

        // ---------- تنبيهات BI ----------

        private static BiIndicators HealthyIndicators() => new(
            CashBalance: 500_000m, OverdueReceivables: 10_000m,
            TotalReceivables: 200_000m, PayablesDueWithin7Days: 100_000m,
            PlannedCostToDate: 1_000_000m, ActualCostToDate: 1_010_000m,
            PlannedProgressPercent: 50, ActualProgressPercent: 49,
            OverdueRfiCount: 0, OverdueSubmittalCount: 0,
            FailedSafetyInspections: 0, CriticalPunchOpen: 0,
            DocumentsExpiringWithin30Days: 0);

        [Fact]
        public void Bi_HealthyIndicators_NoAlertsFullScore()
        {
            Assert.True(SmartBiAlertLogic.TryEvaluate(
                HealthyIndicators(), null, out var alerts, out _));
            Assert.Empty(alerts);
            Assert.Equal(100, SmartBiAlertLogic.HealthScore(alerts));
            Assert.Equal("ممتاز", SmartBiAlertLogic.HealthGradeAr(100));
        }

        [Fact]
        public void Bi_InvalidIndicators_RejectedWithoutAlerts()
        {
            var bad = HealthyIndicators() with
            {
                OverdueReceivables = 300_000m, // أكبر من الإجمالي
                ActualProgressPercent = 120
            };
            Assert.False(SmartBiAlertLogic.TryEvaluate(bad, null, out var alerts, out var reasons));
            Assert.Empty(alerts);
            Assert.Equal(2, reasons.Count);
        }

        [Fact]
        public void Bi_Rules_FireWithSeverityAndArabicAction()
        {
            var ind = HealthyIndicators() with
            {
                CashBalance = -5_000m,
                OverdueReceivables = 120_000m,          // 60% > ضعف العتبة
                ActualCostToDate = 1_080_000m,          // +8% تحذير
                ActualProgressPercent = 38,             // تأخر 12% حرج
                OverdueRfiCount = 6,                    // حرج
                OverdueSubmittalCount = 2,              // تحذير
                FailedSafetyInspections = 1,            // حرج
                CriticalPunchOpen = 3,
                DocumentsExpiringWithin30Days = 2
            };
            Assert.True(SmartBiAlertLogic.TryEvaluate(ind, null, out var alerts, out _));
            var codes = alerts.Select(a => a.Code).ToArray();
            Assert.Contains("CASH_NEGATIVE", codes);
            Assert.Contains("RECEIVABLES_OVERDUE", codes);
            Assert.Contains("COST_OVERRUN", codes);
            Assert.Contains("SCHEDULE_LAG", codes);
            Assert.Contains("RFI_OVERDUE", codes);
            Assert.Contains("SAFETY_FAILED", codes);
            Assert.All(alerts, a =>
            {
                Assert.False(string.IsNullOrWhiteSpace(a.TitleAr));
                Assert.False(string.IsNullOrWhiteSpace(a.SuggestedActionAr));
            });
            // الحرج أولًا.
            Assert.Equal(BiAlertSeverity.Critical, alerts[0].Severity);
            Assert.Equal(BiAlertSeverity.Info, alerts[^1].Severity);
            Assert.True(SmartBiAlertLogic.HealthScore(alerts) < 50);
        }

        [Fact]
        public void Bi_CashCoverAndCustomThresholds()
        {
            var ind = HealthyIndicators() with
            {
                CashBalance = 50_000m, PayablesDueWithin7Days = 100_000m,
                ActualCostToDate = 1_080_000m // +8%
            };
            Assert.True(SmartBiAlertLogic.TryEvaluate(ind, null, out var alerts, out _));
            Assert.Contains(alerts, a => a.Code == "CASH_COVER_LOW");
            Assert.Contains(alerts, a => a.Code == "COST_OVERRUN");

            // رفع عتبة التكلفة فوق 8% يسكت تنبيهها وحده.
            var relaxed = new BiThresholds(CostOverrunWarningPercent: 10);
            Assert.True(SmartBiAlertLogic.TryEvaluate(ind, relaxed, out var alerts2, out _));
            Assert.DoesNotContain(alerts2, a => a.Code == "COST_OVERRUN");
            Assert.Contains(alerts2, a => a.Code == "CASH_COVER_LOW");
        }

        // ---------- OCR إيصالات: تحقق ومراجعة بشرية ----------

        private static ReceiptOcrExtraction SampleReceipt() => new(
            VendorName: "شركة مواد البناء", ReceiptNumber: "REC-100",
            ReceiptDate: new DateOnly(2026, 12, 25),
            Subtotal: 1_000m, VatAmount: 140m, TotalAmount: 1_140m,
            Currency: "EGP", TaxNumber: "123-456-789",
            Confidence: 0.97, SourceImageRef: "receipts/rec-100.jpg");

        [Fact]
        public void Ocr_CleanExtraction_NoReviewNeeded()
        {
            var assessment = ReceiptOcrReviewLogic.Assess(SampleReceipt(), Today);
            Assert.False(assessment.NeedsHumanReview);
            Assert.True(assessment.CanApproveAsExtracted);
            Assert.Empty(assessment.Issues);
        }

        [Fact]
        public void Ocr_TotalsMismatchAndFutureDate_AreBlocking()
        {
            var bad = SampleReceipt() with
            {
                TotalAmount = 1_200m,
                ReceiptDate = Today.AddDays(3)
            };
            var assessment = ReceiptOcrReviewLogic.Assess(bad, Today);
            Assert.True(assessment.NeedsHumanReview);
            Assert.False(assessment.CanApproveAsExtracted);
            Assert.Equal(2, assessment.Issues.Count(i => i.IsBlocking));
        }

        [Fact]
        public void Ocr_LowConfidenceAndMissingFields_NeedReview()
        {
            var weak = SampleReceipt() with
            {
                Confidence = 0.60, ReceiptNumber = null, Currency = null,
                TaxNumber = "12345"
            };
            var assessment = ReceiptOcrReviewLogic.Assess(weak, Today);
            Assert.True(assessment.NeedsHumanReview);
            Assert.True(assessment.CanApproveAsExtracted); // تحذيرات لا موانع
            Assert.All(assessment.Issues, i => Assert.False(i.IsBlocking));
            Assert.True(assessment.Issues.Count >= 4);
        }

        [Fact]
        public void Ocr_MissingVendorTotalOrImage_AreBlocking()
        {
            var empty = new ReceiptOcrExtraction(
                null, null, null, null, null, null, null, null, null, null);
            var assessment = ReceiptOcrReviewLogic.Assess(empty, Today);
            Assert.False(assessment.CanApproveAsExtracted);
            Assert.Contains(assessment.Issues,
                i => i.Field == "VendorName" && i.IsBlocking);
            Assert.Contains(assessment.Issues,
                i => i.Field == "TotalAmount" && i.IsBlocking);
            Assert.Contains(assessment.Issues,
                i => i.Field == "SourceImageRef" && i.IsBlocking);
        }

        [Fact]
        public void Ocr_HumanReview_ApproveCorrectRejectRules()
        {
            var clean = SampleReceipt();
            Assert.True(ReceiptOcrReviewLogic.CanApplyReview(clean,
                new ReceiptHumanReview(ReceiptReviewDecision.ApprovedAsExtracted,
                    "المحاسب", Today), Today).Allowed);

            var broken = clean with { TotalAmount = 9_999m };
            Assert.False(ReceiptOcrReviewLogic.CanApplyReview(broken,
                new ReceiptHumanReview(ReceiptReviewDecision.ApprovedAsExtracted,
                    "المحاسب", Today), Today).Allowed);
            Assert.True(ReceiptOcrReviewLogic.CanApplyReview(broken,
                new ReceiptHumanReview(ReceiptReviewDecision.ApprovedWithCorrections,
                    "المحاسب", Today, Corrected: clean), Today).Allowed);
            Assert.False(ReceiptOcrReviewLogic.CanApplyReview(broken,
                new ReceiptHumanReview(ReceiptReviewDecision.ApprovedWithCorrections,
                    "المحاسب", Today), Today).Allowed);

            Assert.False(ReceiptOcrReviewLogic.CanApplyReview(clean,
                new ReceiptHumanReview(ReceiptReviewDecision.Rejected,
                    "المحاسب", Today), Today).Allowed);
            Assert.True(ReceiptOcrReviewLogic.CanApplyReview(clean,
                new ReceiptHumanReview(ReceiptReviewDecision.Rejected,
                    "المحاسب", Today, Note: "إيصال مكرر"), Today).Allowed);
            Assert.False(ReceiptOcrReviewLogic.CanApplyReview(clean,
                new ReceiptHumanReview(ReceiptReviewDecision.ApprovedAsExtracted,
                    "", Today), Today).Allowed);
        }

        [Fact]
        public void Ocr_EffectiveExtraction_AndDuplicateDetection()
        {
            var clean = SampleReceipt();
            var corrected = clean with { TotalAmount = 1_140m };
            var review = new ReceiptHumanReview(
                ReceiptReviewDecision.ApprovedWithCorrections,
                "المحاسب", Today, Corrected: corrected);
            Assert.Same(corrected,
                ReceiptOcrReviewLogic.EffectiveExtraction(clean, review));
            Assert.Null(ReceiptOcrReviewLogic.EffectiveExtraction(clean,
                new ReceiptHumanReview(ReceiptReviewDecision.Rejected,
                    "المحاسب", Today, Note: "مكرر")));

            Assert.True(ReceiptOcrReviewLogic.IsLikelyDuplicate(clean,
                clean with { VendorName = " شركة  مواد البناء " }));
            Assert.False(ReceiptOcrReviewLogic.IsLikelyDuplicate(clean,
                clean with { ReceiptNumber = "REC-101" }));
            Assert.False(ReceiptOcrReviewLogic.IsLikelyDuplicate(clean,
                clean with { ReceiptNumber = null }));
        }

        [Fact]
        public void Ocr_TaxNumberShape()
        {
            Assert.True(ReceiptOcrReviewLogic.IsPlausibleEgyptianTaxNumber("123-456-789"));
            Assert.True(ReceiptOcrReviewLogic.IsPlausibleEgyptianTaxNumber("123456789"));
            Assert.False(ReceiptOcrReviewLogic.IsPlausibleEgyptianTaxNumber("12345678"));
            Assert.False(ReceiptOcrReviewLogic.IsPlausibleEgyptianTaxNumber("12345678A"));
        }
    }
}
