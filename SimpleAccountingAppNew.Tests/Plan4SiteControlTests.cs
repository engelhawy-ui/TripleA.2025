using System;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.SiteControl;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مسار 6/20: RFI وPunch list مصغّرة للموقع.
    /// بيانات اصطناعية ووقت صريح فقط؛ لا قاعدة ولا ملفات حقيقية.
    /// </summary>
    public class Plan4SiteControlTests
    {
        private static readonly DateTimeOffset T0 =
            new(2026, 12, 27, 9, 0, 0, TimeSpan.FromHours(2));
        private static readonly DateOnly Day0 = new(2026, 12, 27);

        private const string Raiser = "raiser-1";
        private const string Responsible = "resp-1";
        private const string Verifier = "verifier-1";
        private const string Boss = "boss-1";

        private static SiteControlCreateRequest Request(
            SiteItemKind kind = SiteItemKind.Rfi,
            DateOnly? due = null,
            SiteItemPriority priority = SiteItemPriority.Normal,
            string? location = null,
            string raisedBy = Raiser,
            string responsible = Responsible,
            string verifier = Verifier,
            string title = "بند اصطناعي") =>
            new(
                Kind: kind,
                ProjectRef: "PRJ-TEST",
                Title: title,
                Description: null,
                Location: location,
                RaisedBy: raisedBy,
                Responsible: responsible,
                Verifier: verifier,
                EscalationTo: Boss,
                DueDate: due ?? Day0.AddDays(3),
                Priority: priority);

        private static SiteControlItem CreateOk(
            SiteControlRegister register,
            SiteControlCreateRequest? request = null,
            DateTimeOffset? now = null)
        {
            var result = register.Create(request ?? Request(), now ?? T0);
            Assert.True(result.Success, result.Message);
            return result.Value!;
        }

        /// <summary>بند مفتوح قيد التنفيذ جاهز للدليل والتقديم.</summary>
        private static SiteControlItem InProgress(
            SiteControlRegister register,
            SiteControlCreateRequest? request = null)
        {
            var item = CreateOk(register, request);
            Assert.True(register.Submit(item.Id, Raiser, T0.AddHours(1)).Success);
            var started = register.Start(item.Id, Responsible, T0.AddHours(2));
            Assert.True(started.Success, started.Message);
            return started.Value!;
        }

        private static SiteControlItem ClosedPunch(SiteControlRegister register)
        {
            var item = InProgress(register,
                Request(SiteItemKind.Punch, location: "الدور الأرضي"));
            Assert.True(register.AddEvidence(
                item.Id, Responsible, SiteEvidenceKind.Photo,
                "evidence/photo-1", null, T0.AddHours(3)).Success);
            Assert.True(register.SubmitForVerification(
                item.Id, Responsible, "تم التصحيح", T0.AddHours(4)).Success);
            var closed = register.Close(
                item.Id, Verifier, "عاينت وأغلقت", T0.AddHours(5));
            Assert.True(closed.Success, closed.Message);
            return closed.Value!;
        }

        [Fact]
        public void Create_RfiStartsAsDraftWithSequentialCodeAndRaiserBall()
        {
            var register = new SiteControlRegister();
            var first = CreateOk(register);
            var second = CreateOk(register);
            var punch = CreateOk(register,
                Request(SiteItemKind.Punch, location: "السطح"));

            Assert.Equal("RFI-0001", first.Code);
            Assert.Equal("RFI-0002", second.Code);
            Assert.Equal("PCH-0001", punch.Code);
            Assert.Equal(SiteItemStatus.Draft, first.Status);
            Assert.Equal(Raiser, first.BallInCourt);
            Assert.False(first.IsOpenWork);
            Assert.Single(first.History);
        }

        [Fact]
        public void Create_ValidatesLocationSeparationAndDueDate()
        {
            var register = new SiteControlRegister();

            var noLocation = register.Create(
                Request(SiteItemKind.Punch), T0);
            Assert.False(noLocation.Success);
            Assert.Equal(SiteControlError.Validation, noLocation.Error);

            Assert.False(register.Create(
                Request(responsible: Raiser), T0).Success);
            Assert.False(register.Create(
                Request(verifier: Responsible), T0).Success);
            Assert.False(register.Create(
                Request(due: Day0.AddDays(-1)), T0).Success);
            Assert.False(register.Create(
                Request(title: "  "), T0).Success);
            Assert.Empty(register.List());
        }

        [Fact]
        public void Rfi_HappyPathClosesWithWrittenAnswerByVerifierOnly()
        {
            var register = new SiteControlRegister();
            var item = InProgress(register);
            Assert.Equal(Responsible, item.BallInCourt);

            Assert.True(register.AddEvidence(
                item.Id, Responsible, SiteEvidenceKind.WrittenAnswer,
                "answers/rfi-1", null, T0.AddHours(3)).Success);
            var submitted = register.SubmitForVerification(
                item.Id, Responsible, "الرد مرفق", T0.AddHours(4));
            Assert.True(submitted.Success, submitted.Message);
            Assert.Equal(Verifier, submitted.Value!.BallInCourt);

            var byResponsible = register.Close(
                item.Id, Responsible, "أغلق بنفسي", T0.AddHours(5));
            Assert.False(byResponsible.Success);
            Assert.Equal(SiteControlError.ActorNotAllowed, byResponsible.Error);

            var closed = register.Close(
                item.Id, Verifier, "الرد كافٍ", T0.AddHours(5));
            Assert.True(closed.Success, closed.Message);
            Assert.Equal(SiteItemStatus.Closed, closed.Value!.Status);
            Assert.Equal(Verifier, closed.Value.ClosedBy);
            Assert.Null(closed.Value.BallInCourt);
            Assert.False(closed.Value.IsOverdue(Day0.AddDays(30)));
            Assert.Equal(
                new[]
                {
                    SiteControlAction.Created, SiteControlAction.Submitted,
                    SiteControlAction.Started, SiteControlAction.EvidenceAdded,
                    SiteControlAction.SubmittedForVerification,
                    SiteControlAction.Closed
                },
                closed.Value.History.Select(h => h.Action).ToArray());
        }

        [Fact]
        public void Punch_PhotoEvidenceCloses_WrittenAnswerAloneDoesNot()
        {
            var register = new SiteControlRegister();
            var item = InProgress(register,
                Request(SiteItemKind.Punch, location: "الواجهة"));

            Assert.True(register.AddEvidence(
                item.Id, Responsible, SiteEvidenceKind.WrittenAnswer,
                "notes/done", null, T0.AddHours(3)).Success);
            var tooEarly = register.SubmitForVerification(
                item.Id, Responsible, "خلصت", T0.AddHours(4));
            Assert.False(tooEarly.Success);
            Assert.Equal(SiteControlError.EvidenceRequired, tooEarly.Error);

            Assert.True(register.AddEvidence(
                item.Id, Responsible, SiteEvidenceKind.Photo,
                "evidence/after-1", null, T0.AddHours(5)).Success);
            Assert.True(register.SubmitForVerification(
                item.Id, Responsible, "الصورة مرفقة", T0.AddHours(6)).Success);
            Assert.True(register.Close(
                item.Id, Verifier, "مطابق", T0.AddHours(7)).Success);
        }

        [Fact]
        public void Rfi_PhotoAloneIsNotQualifyingEvidence()
        {
            var register = new SiteControlRegister();
            var item = InProgress(register);
            Assert.True(register.AddEvidence(
                item.Id, Responsible, SiteEvidenceKind.Photo,
                "evidence/site-1", null, T0.AddHours(3)).Success);

            var result = register.SubmitForVerification(
                item.Id, Responsible, "شوف الصورة", T0.AddHours(4));
            Assert.False(result.Success);
            Assert.Equal(SiteControlError.EvidenceRequired, result.Error);
        }

        [Fact]
        public void Transitions_RejectWrongStateAndWrongActor()
        {
            var register = new SiteControlRegister();
            var item = CreateOk(register);

            Assert.Equal(SiteControlError.InvalidTransition,
                register.Start(item.Id, Responsible, T0.AddHours(1)).Error);
            Assert.Equal(SiteControlError.ActorNotAllowed,
                register.Submit(item.Id, Responsible, T0.AddHours(1)).Error);
            Assert.Equal(SiteControlError.NotFound,
                register.Submit(Guid.NewGuid(), Raiser, T0).Error);

            Assert.True(register.Submit(item.Id, Raiser, T0.AddHours(1)).Success);
            Assert.Equal(SiteControlError.ActorNotAllowed,
                register.Start(item.Id, Verifier, T0.AddHours(2)).Error);
            Assert.Equal(SiteControlError.InvalidTransition,
                register.Close(item.Id, Verifier, "مبكر", T0.AddHours(2)).Error);
        }

        [Fact]
        public void Reassign_RequiresReasonAndKeepsDueDate()
        {
            var register = new SiteControlRegister();
            var item = InProgress(register);

            Assert.False(register.Reassign(
                item.Id, Responsible, "resp-2", "مشغول", T0.AddHours(3)).Success);
            Assert.False(register.Reassign(
                item.Id, Verifier, "resp-2", " ", T0.AddHours(3)).Success);
            Assert.False(register.Reassign(
                item.Id, Verifier, Verifier, "سبب", T0.AddHours(3)).Success);

            var moved = register.Reassign(
                item.Id, Verifier, "resp-2", "إجازة المسؤول", T0.AddHours(3));
            Assert.True(moved.Success, moved.Message);
            Assert.Equal("resp-2", moved.Value!.Responsible);
            Assert.Equal(item.DueDate, moved.Value.DueDate);
            Assert.Contains("resp-1", moved.Value.History[^1].Note);
        }

        [Fact]
        public void ExtendDueDate_ResponsibleCannotExtendOwnDeadline()
        {
            var register = new SiteControlRegister();
            var item = InProgress(register);

            Assert.Equal(SiteControlError.ActorNotAllowed,
                register.ExtendDueDate(item.Id, Responsible,
                    Day0.AddDays(10), "محتاج وقت", T0.AddHours(3)).Error);
            Assert.False(register.ExtendDueDate(item.Id, Verifier,
                item.DueDate, "سبب", T0.AddHours(3)).Success);

            var extended = register.ExtendDueDate(item.Id, Verifier,
                Day0.AddDays(10), "انتظار اعتماد", T0.AddHours(3));
            Assert.True(extended.Success, extended.Message);
            Assert.Equal(Day0.AddDays(10), extended.Value!.DueDate);
            Assert.Contains("2026-12-30", extended.Value.History[^1].Note);
        }

        [Fact]
        public void RejectVerification_ReturnsToWorkAndDemandsFreshEvidence()
        {
            var register = new SiteControlRegister();
            var item = InProgress(register,
                Request(SiteItemKind.Punch, location: "المخزن"));
            Assert.True(register.AddEvidence(
                item.Id, Responsible, SiteEvidenceKind.Photo,
                "evidence/try-1", null, T0.AddHours(3)).Success);
            Assert.True(register.SubmitForVerification(
                item.Id, Responsible, "تم", T0.AddHours(4)).Success);

            var rejected = register.RejectVerification(
                item.Id, Verifier, "العيب ما زال ظاهرًا", T0.AddHours(5));
            Assert.True(rejected.Success, rejected.Message);
            Assert.Equal(SiteItemStatus.InProgress, rejected.Value!.Status);
            Assert.Equal(1, rejected.Value.RejectionCount);
            Assert.Equal(item.DueDate, rejected.Value.DueDate);

            var resubmitOld = register.SubmitForVerification(
                item.Id, Responsible, "نفس الصورة", T0.AddHours(6));
            Assert.Equal(SiteControlError.EvidenceRequired, resubmitOld.Error);

            Assert.True(register.AddEvidence(
                item.Id, Responsible, SiteEvidenceKind.Photo,
                "evidence/try-2", null, T0.AddHours(7)).Success);
            Assert.True(register.SubmitForVerification(
                item.Id, Responsible, "تصحيح جديد", T0.AddHours(8)).Success);
        }

        [Fact]
        public void Reopen_ClosedNeedsReasonNewDueAndFreshEvidence()
        {
            var register = new SiteControlRegister();
            var closed = ClosedPunch(register);

            Assert.False(register.Reopen(
                closed.Id, Responsible, "رجع العيب",
                Day0.AddDays(7), T0.AddDays(1)).Success);
            Assert.False(register.Reopen(
                closed.Id, Verifier, "رجع العيب",
                Day0.AddDays(-1), T0.AddDays(1)).Success);

            var reopened = register.Reopen(
                closed.Id, Verifier, "رجع العيب بعد الإغلاق",
                Day0.AddDays(7), T0.AddDays(1));
            Assert.True(reopened.Success, reopened.Message);
            Assert.Equal(SiteItemStatus.Open, reopened.Value!.Status);
            Assert.Equal(1, reopened.Value.ReopenCount);
            Assert.Null(reopened.Value.ClosedAt);
            Assert.False(reopened.Value.HasQualifyingEvidence);
            Assert.True(reopened.Value.History.Count > closed.History.Count);

            Assert.True(register.Start(
                closed.Id, Responsible, T0.AddDays(1).AddHours(1)).Success);
            Assert.Equal(SiteControlError.EvidenceRequired,
                register.SubmitForVerification(closed.Id, Responsible,
                    "بالدليل القديم", T0.AddDays(1).AddHours(2)).Error);
        }

        [Fact]
        public void Cancel_RequiresReasonAndStopsOverdueAndEscalation()
        {
            var register = new SiteControlRegister();
            var item = InProgress(register);

            Assert.False(register.Cancel(
                item.Id, Verifier, " ", T0.AddHours(3)).Success);
            var cancelled = register.Cancel(
                item.Id, Verifier, "أُلغي البند من النطاق", T0.AddHours(3));
            Assert.True(cancelled.Success, cancelled.Message);
            Assert.False(cancelled.Value!.IsOverdue(Day0.AddDays(30)));
            Assert.Empty(register.PeekEscalations(Day0.AddDays(30)));
            Assert.Equal(SiteControlError.InvalidTransition,
                register.Cancel(item.Id, Verifier, "مرة أخرى",
                    T0.AddHours(4)).Error);
        }

        [Fact]
        public void Overdue_DueDayItselfIsNotLate_DraftNeverLate()
        {
            var register = new SiteControlRegister();
            var draft = CreateOk(register, Request(due: Day0));
            var item = InProgress(register, Request(due: Day0));

            Assert.False(draft.IsOverdue(Day0.AddDays(5)));
            Assert.False(item.IsOverdue(Day0));
            Assert.Equal(1, item.DaysOverdue(Day0.AddDays(1)));
            Assert.Equal(new[] { item.Id },
                register.Overdue(Day0.AddDays(1)).Select(i => i.Id).ToArray());
        }

        [Theory]
        [InlineData(SiteItemPriority.Normal, 1, SiteEscalationLevel.Reminder)]
        [InlineData(SiteItemPriority.Normal, 3, SiteEscalationLevel.Escalated)]
        [InlineData(SiteItemPriority.Normal, 7, SiteEscalationLevel.Management)]
        [InlineData(SiteItemPriority.Low, 1, SiteEscalationLevel.None)]
        [InlineData(SiteItemPriority.Low, 10, SiteEscalationLevel.Management)]
        [InlineData(SiteItemPriority.High, 5, SiteEscalationLevel.Management)]
        [InlineData(SiteItemPriority.Critical, 2, SiteEscalationLevel.Escalated)]
        [InlineData(SiteItemPriority.Critical, 4, SiteEscalationLevel.Management)]
        public void Escalation_ThresholdsFollowPriority(
            SiteItemPriority priority, int daysLate,
            SiteEscalationLevel expected)
        {
            var register = new SiteControlRegister();
            var item = InProgress(register,
                Request(due: Day0, priority: priority));

            Assert.Equal(expected, SiteEscalationPolicy.LevelFor(
                item, Day0.AddDays(daysLate)));
        }

        [Fact]
        public void Escalation_NotifyChainClimbsResponsibleVerifierBoss()
        {
            var register = new SiteControlRegister();
            var item = InProgress(register, Request(due: Day0));

            var reminder = SiteEscalationPolicy.NoticeFor(
                item, Day0.AddDays(1));
            var escalated = SiteEscalationPolicy.NoticeFor(
                item, Day0.AddDays(3));
            var management = SiteEscalationPolicy.NoticeFor(
                item, Day0.AddDays(7));

            Assert.Equal(Responsible, reminder!.NotifyPerson);
            Assert.Equal(Verifier, escalated!.NotifyPerson);
            Assert.Equal(Boss, management!.NotifyPerson);
            Assert.Contains(item.Code, management.Message);
        }

        [Fact]
        public void Escalation_AwaitingVerificationRemindsVerifierFirst()
        {
            var register = new SiteControlRegister();
            var item = InProgress(register, Request(due: Day0));
            Assert.True(register.AddEvidence(
                item.Id, Responsible, SiteEvidenceKind.WrittenAnswer,
                "answers/late", null, T0.AddHours(3)).Success);
            var awaiting = register.SubmitForVerification(
                item.Id, Responsible, "رد متأخر", T0.AddHours(4)).Value!;

            var notice = SiteEscalationPolicy.NoticeFor(
                awaiting, Day0.AddDays(1));
            Assert.Equal(Verifier, notice!.NotifyPerson);
        }

        [Fact]
        public void CollectEscalations_EmitsEachLevelOnceUntilItRises()
        {
            var register = new SiteControlRegister();
            InProgress(register, Request(due: Day0));

            var first = register.CollectEscalations(T0.AddDays(1));
            Assert.Single(first);
            Assert.Equal(SiteEscalationLevel.Reminder, first[0].Level);

            Assert.Empty(register.CollectEscalations(T0.AddDays(2)));

            var risen = register.CollectEscalations(T0.AddDays(3));
            Assert.Single(risen);
            Assert.Equal(SiteEscalationLevel.Escalated, risen[0].Level);
            Assert.Empty(register.CollectEscalations(T0.AddDays(3)));
        }

        [Fact]
        public void SummaryAndFilters_CountOpenWorkOverdueAndDueSoon()
        {
            var register = new SiteControlRegister();
            InProgress(register, Request(due: Day0));
            CreateOk(register, Request(
                SiteItemKind.Punch, location: "المدخل", due: Day0.AddDays(2)));
            ClosedPunch(register);

            var summary = register.Summary(Day0.AddDays(1));
            Assert.Equal(3, summary.Total);
            Assert.Equal(1, summary.Draft);
            Assert.Equal(1, summary.InProgress);
            Assert.Equal(1, summary.Closed);
            Assert.Equal(1, summary.Overdue);
            Assert.Equal(1, summary.RfiOpenWork);
            Assert.Equal(0, summary.PunchOpenWork);

            Assert.Single(register.List(kind: SiteItemKind.Punch,
                status: SiteItemStatus.Closed));
            Assert.Single(register.List(overdueOn: Day0.AddDays(1)));
            Assert.Single(register.DueSoon(Day0, withinDays: 0));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => register.DueSoon(Day0, withinDays: -1));
        }

        [Fact]
        public void EvidenceAndClock_BlankReferenceAndBackwardsTimeRejected()
        {
            var register = new SiteControlRegister();
            var item = InProgress(register);

            Assert.Equal(SiteControlError.Validation,
                register.AddEvidence(item.Id, Responsible,
                    SiteEvidenceKind.Document, "  ", null,
                    T0.AddHours(3)).Error);
            Assert.Equal(SiteControlError.ActorNotAllowed,
                register.AddEvidence(item.Id, Raiser,
                    SiteEvidenceKind.Document, "docs/x", null,
                    T0.AddHours(3)).Error);
            Assert.Equal(SiteControlError.Validation,
                register.AddEvidence(item.Id, Responsible,
                    SiteEvidenceKind.Document, "docs/x", null,
                    T0.AddHours(1)).Error);
        }
    }
}
