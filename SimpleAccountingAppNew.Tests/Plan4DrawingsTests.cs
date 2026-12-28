using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Services.Plan4.Drawings;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار 7: ضبط إصدارات الرسومات والمستندات —
    /// إصدار حالي واحد، اعتماد، استبدال، منع تنفيذ ملغي
    /// ومستبدَل، بصمة SHA-256. بيانات اصطناعية فقط.
    /// </summary>
    public class Plan4DrawingsTests
    {
        private static readonly DateTimeOffset T0 =
            new(2026, 12, 27, 10, 0, 0, TimeSpan.FromHours(2));

        private static byte[] Bytes(string text) =>
            Encoding.UTF8.GetBytes(text);

        private static ControlledRevisionSnapshot Register(
            ControlledRevisionRegistry registry, string label,
            string content, string code = "S-101",
            string title = "لوحة الأساسات",
            string creator = "مهندس أ", int atHour = 0)
        {
            var result = registry.RegisterRevision(code, title,
                ControlledDocumentKind.Drawing, label, Bytes(content),
                creator, T0.AddHours(atHour));
            Assert.True(result.Success, result.Message);
            return result.Value!;
        }

        private static ControlledRevisionSnapshot ApproveNew(
            ControlledRevisionRegistry registry, string label,
            string content, int atHour, string code = "S-101",
            string title = "لوحة الأساسات")
        {
            var draft = Register(registry, label, content, code, title,
                atHour: atHour);
            var submitted = registry.SubmitForReview(
                draft.Id, "مهندس أ", T0.AddHours(atHour));
            Assert.True(submitted.Success, submitted.Message);
            var approved = registry.Approve(
                draft.Id, "مهندس ب", T0.AddHours(atHour));
            Assert.True(approved.Success, approved.Message);
            return approved.Value!;
        }

        // ------------------------------------------------ بصمة

        [Fact]
        public void Sha256_KnownVector_AndValidation()
        {
            // قيمة معروفة مستقلة لبصمة "abc".
            Assert.Equal(
                "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                RevisionFingerprint.ComputeSha256Hex(Bytes("abc")));
            Assert.True(RevisionFingerprint.IsValidSha256Hex(
                "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD"));
            Assert.False(RevisionFingerprint.IsValidSha256Hex("abc"));
            Assert.False(RevisionFingerprint.IsValidSha256Hex(null));
            Assert.False(RevisionFingerprint.IsValidSha256Hex(
                new string('g', 64)));
            Assert.True(RevisionFingerprint.Matches(
                RevisionFingerprint.ComputeSha256Hex(Bytes("abc")),
                Bytes("abc")));
            Assert.False(RevisionFingerprint.Matches(
                RevisionFingerprint.ComputeSha256Hex(Bytes("abc")),
                Bytes("abd")));
        }

        // ------------------------------------------------ حالي واحد واعتماد

        [Fact]
        public void Draft_IsNotCurrent_AndNotExecutable()
        {
            var registry = new ControlledRevisionRegistry();
            var draft = Register(registry, "R01", "v1");

            Assert.Null(registry.GetCurrent("S-101"));
            var decision = registry.CheckExecutable(draft.Id);
            Assert.False(decision.Allowed);
            Assert.Equal(ExecutionBlockReason.NotApproved,
                decision.BlockReason);
            Assert.Equal(1, draft.RevisionNumber);
            Assert.Equal(RevisionFingerprint.ComputeSha256Hex(Bytes("v1")),
                draft.Sha256);
        }

        [Fact]
        public void Approve_BecomesSoleCurrent_AndExecutable()
        {
            var registry = new ControlledRevisionRegistry();
            var approved = ApproveNew(registry, "R01", "v1", atHour: 0);

            Assert.True(approved.IsCurrent);
            Assert.Equal(ControlledRevisionStatus.Approved, approved.Status);
            Assert.Equal(approved.Id, registry.GetCurrent(" s-101 ")!.Id);
            Assert.True(registry.CheckExecutable(approved.Id).Allowed);
            Assert.True(registry.CheckExecutable(
                "S-101", "r01", Bytes("v1")).Allowed);
            Assert.Empty(registry.ValidateInvariants());
        }

        [Fact]
        public void Approve_RequiresReview_AndDistinctApprover()
        {
            var registry = new ControlledRevisionRegistry();
            var draft = Register(registry, "R01", "v1");

            var direct = registry.Approve(draft.Id, "مهندس ب", T0);
            Assert.False(direct.Success);
            Assert.Equal(ControlledRevisionError.InvalidTransition,
                direct.Error);

            Assert.True(registry.SubmitForReview(
                draft.Id, "مهندس أ", T0).Success);
            var self = registry.Approve(draft.Id, " مهندس أ ", T0);
            Assert.False(self.Success);
            Assert.Equal(ControlledRevisionError.SelfApproval, self.Error);
            Assert.Null(registry.GetCurrent("S-101"));

            // تعطيل صريح لشرط اختلاف المعتمِد عند الإنشاء فقط.
            var relaxed = new ControlledRevisionRegistry(
                requireDistinctApprover: false);
            var d2 = Register(relaxed, "R01", "v1");
            Assert.True(relaxed.SubmitForReview(d2.Id, "مهندس أ", T0).Success);
            Assert.True(relaxed.Approve(d2.Id, "مهندس أ", T0).Success);
        }

        [Fact]
        public void SecondApproval_SupersedesFirst_ExactlyOneCurrent()
        {
            var registry = new ControlledRevisionRegistry();
            var first = ApproveNew(registry, "R01", "v1", atHour: 0);
            var second = ApproveNew(registry, "R02", "v2", atHour: 1);

            var history = registry.History("S-101");
            Assert.Equal(2, history.Count);
            Assert.Single(history, r => r.IsCurrent);
            var old = history.Single(r => r.Id == first.Id);
            Assert.Equal(ControlledRevisionStatus.Superseded, old.Status);
            Assert.Equal(second.Id, old.SupersededByRevisionId);
            Assert.Equal(second.Id, registry.GetCurrent("S-101")!.Id);

            var blocked = registry.CheckExecutable(first.Id);
            Assert.False(blocked.Allowed);
            Assert.Equal(ExecutionBlockReason.Superseded,
                blocked.BlockReason);
            Assert.False(registry.CheckExecutable("S-101", "R01").Allowed);
            Assert.True(registry.CheckExecutable(second.Id).Allowed);
            Assert.Empty(registry.ValidateInvariants());
        }

        [Fact]
        public void ConcurrentApprovals_StillExactlyOneCurrent()
        {
            var registry = new ControlledRevisionRegistry();
            var drafts = Enumerable.Range(1, 8).Select(i =>
            {
                var d = Register(registry, $"R{i:00}", "content-" + i,
                    atHour: i);
                Assert.True(registry.SubmitForReview(
                    d.Id, "مهندس أ", T0.AddHours(i)).Success);
                return d;
            }).ToArray();

            Parallel.ForEach(drafts, d =>
                registry.Approve(d.Id, "مهندس ب", T0.AddHours(20)));

            var history = registry.History("S-101");
            Assert.Single(history, r => r.IsCurrent);
            Assert.Single(history,
                r => r.Status == ControlledRevisionStatus.Approved);
            Assert.Equal(7, history.Count(
                r => r.Status == ControlledRevisionStatus.Superseded));
            Assert.Empty(registry.ValidateInvariants());
        }

        // ------------------------------------------------ إلغاء

        [Fact]
        public void CancelCurrent_BlocksExecution_AndDoesNotResurrectSuperseded()
        {
            var registry = new ControlledRevisionRegistry();
            var first = ApproveNew(registry, "R01", "v1", atHour: 0);
            var second = ApproveNew(registry, "R02", "v2", atHour: 1);

            var cancelled = registry.Cancel(second.Id, "مهندس ب",
                "خطأ في منسوب التأسيس", T0.AddHours(2));
            Assert.True(cancelled.Success, cancelled.Message);

            Assert.Null(registry.GetCurrent("S-101"));
            var decision = registry.CheckExecutable(second.Id);
            Assert.False(decision.Allowed);
            Assert.Equal(ExecutionBlockReason.Cancelled,
                decision.BlockReason);
            Assert.Contains("خطأ في منسوب التأسيس", decision.Message);
            // المستبدَل السابق لا يعود للتنفيذ تلقائيًا.
            Assert.False(registry.CheckExecutable(first.Id).Allowed);
            Assert.Equal(ExecutionBlockReason.Superseded,
                registry.CheckExecutable(first.Id).BlockReason);
            Assert.Empty(registry.ValidateInvariants());
        }

        [Fact]
        public void Cancelled_IsTerminal_AndReasonRequired()
        {
            var registry = new ControlledRevisionRegistry();
            var draft = Register(registry, "R01", "v1");

            var noReason = registry.Cancel(draft.Id, "مهندس ب", "  ", T0);
            Assert.False(noReason.Success);
            Assert.Equal(ControlledRevisionError.ReasonRequired,
                noReason.Error);

            Assert.True(registry.Cancel(
                draft.Id, "مهندس ب", "أُلغيت اللوحة", T0).Success);
            Assert.False(registry.SubmitForReview(
                draft.Id, "مهندس أ", T0).Success);
            Assert.False(registry.Approve(
                draft.Id, "مهندس ب", T0).Success);
            Assert.False(registry.Cancel(
                draft.Id, "مهندس ب", "ثانية", T0).Success);
            Assert.Equal(ExecutionBlockReason.Cancelled,
                registry.CheckExecutable(draft.Id).BlockReason);
        }

        [Fact]
        public void Superseded_CannotBeCancelledOrReapproved()
        {
            var registry = new ControlledRevisionRegistry();
            var first = ApproveNew(registry, "R01", "v1", atHour: 0);
            ApproveNew(registry, "R02", "v2", atHour: 1);

            Assert.False(registry.Cancel(first.Id, "مهندس ب",
                "سبب", T0.AddHours(2)).Success);
            Assert.False(registry.SubmitForReview(
                first.Id, "مهندس أ", T0.AddHours(2)).Success);
            Assert.False(registry.Approve(
                first.Id, "مهندس ب", T0.AddHours(2)).Success);
        }

        // ------------------------------------------------ استبدال ذرّي

        [Fact]
        public void ReplaceCurrent_SupersedesOldAtomically()
        {
            var registry = new ControlledRevisionRegistry();
            var first = ApproveNew(registry, "R01", "v1", atHour: 0);

            var replaced = registry.ReplaceCurrent("S-101", "R02",
                Bytes("v2"), "مهندس أ", "مهندس ب", T0.AddHours(1));
            Assert.True(replaced.Success, replaced.Message);
            Assert.True(replaced.Value!.IsCurrent);
            Assert.Equal(2, replaced.Value.RevisionNumber);
            Assert.Equal(ControlledRevisionStatus.Superseded,
                registry.GetById(first.Id)!.Status);
            Assert.False(registry.CheckExecutable(first.Id).Allowed);
            Assert.True(registry.CheckExecutable(
                replaced.Value.Id, Bytes("v2")).Allowed);
            Assert.Empty(registry.ValidateInvariants());
        }

        [Fact]
        public void FailedReplace_LeavesOldCurrentExecutable_AndNoNewRevision()
        {
            var registry = new ControlledRevisionRegistry();
            var first = ApproveNew(registry, "R01", "v1", atHour: 0);

            // وسم مكرر.
            Assert.False(registry.ReplaceCurrent("S-101", " r01 ",
                Bytes("v2"), "مهندس أ", "مهندس ب", T0.AddHours(1)).Success);
            // محتوى مكرر بالبصمة نفسها.
            Assert.False(registry.ReplaceCurrent("S-101", "R02",
                Bytes("v1"), "مهندس أ", "مهندس ب", T0.AddHours(1)).Success);
            // اعتماد ذاتي.
            Assert.False(registry.ReplaceCurrent("S-101", "R02",
                Bytes("v2"), "مهندس أ", "مهندس أ", T0.AddHours(1)).Success);
            // مستند غير مسجل.
            Assert.Equal(ControlledRevisionError.DocumentNotFound,
                registry.ReplaceCurrent("X-9", "R01", Bytes("v"),
                    "مهندس أ", "مهندس ب", T0).Error);

            Assert.Single(registry.History("S-101"));
            Assert.Equal(first.Id, registry.GetCurrent("S-101")!.Id);
            Assert.True(registry.CheckExecutable(first.Id).Allowed);
        }

        // ------------------------------------------------ تكرار وتحقق

        [Fact]
        public void DuplicateLabelOrContent_SameDocumentRejected_OtherDocumentAllowed()
        {
            var registry = new ControlledRevisionRegistry();
            Register(registry, "R01", "same");

            var dupLabel = registry.RegisterRevision("S-101",
                "لوحة الأساسات", ControlledDocumentKind.Drawing,
                " r01", Bytes("other"), "مهندس أ", T0);
            Assert.Equal(ControlledRevisionError.DuplicateLabel,
                dupLabel.Error);

            var dupContent = registry.RegisterRevision("S-101",
                "لوحة الأساسات", ControlledDocumentKind.Drawing,
                "R02", Bytes("same"), "مهندس أ", T0);
            Assert.Equal(ControlledRevisionError.DuplicateContent,
                dupContent.Error);

            // المحتوى نفسه في مستند آخر مشروع.
            var otherDoc = registry.RegisterRevision("S-102",
                "لوحة الأعمدة", ControlledDocumentKind.Drawing,
                "R01", Bytes("same"), "مهندس أ", T0);
            Assert.True(otherDoc.Success, otherDoc.Message);
        }

        [Fact]
        public void Register_Validation_AndCodeReuseMismatch()
        {
            var registry = new ControlledRevisionRegistry();
            Assert.False(registry.RegisterRevision("", "عنوان",
                ControlledDocumentKind.Document, "R01", Bytes("x"),
                "مهندس أ", T0).Success);
            Assert.False(registry.RegisterRevision("D-1", "عنوان",
                ControlledDocumentKind.Document, "R01",
                Array.Empty<byte>(), "مهندس أ", T0).Success);
            Assert.False(registry.RegisterRevision("D-1", "عنوان",
                ControlledDocumentKind.Document, "R01", Bytes("x"),
                "", T0).Success);
            Assert.False(registry.RegisterRevisionWithFingerprint(
                "D-1", "عنوان", ControlledDocumentKind.Document,
                "R01", "ليست بصمة", 10, "مهندس أ", T0).Success);

            Register(registry, "R01", "v1");
            var mismatch = registry.RegisterRevision("S-101",
                "عنوان مختلف", ControlledDocumentKind.Drawing,
                "R02", Bytes("v2"), "مهندس أ", T0);
            Assert.Equal(ControlledRevisionError.DocumentMismatch,
                mismatch.Error);
        }

        [Fact]
        public void FingerprintMismatch_BlocksExecution_VerifyContent()
        {
            var registry = new ControlledRevisionRegistry();
            var approved = ApproveNew(registry, "R01", "approved-bytes",
                atHour: 0);

            Assert.True(registry.VerifyContent(
                approved.Id, Bytes("approved-bytes")));
            Assert.False(registry.VerifyContent(
                approved.Id, Bytes("tampered-bytes")));

            var decision = registry.CheckExecutable(
                approved.Id, Bytes("tampered-bytes"));
            Assert.False(decision.Allowed);
            Assert.Equal(ExecutionBlockReason.FingerprintMismatch,
                decision.BlockReason);
            // بلا محتوى مقدَّم يكفي كونه الحالي المعتمد.
            Assert.True(registry.CheckExecutable(approved.Id).Allowed);
            Assert.Equal(ExecutionBlockReason.RevisionNotFound,
                registry.CheckExecutable(Guid.NewGuid()).BlockReason);
        }

        [Fact]
        public void Reject_ThenResubmit_ThenApprove()
        {
            var registry = new ControlledRevisionRegistry();
            var draft = Register(registry, "R01", "v1");
            Assert.True(registry.SubmitForReview(
                draft.Id, "مهندس أ", T0).Success);

            Assert.Equal(ControlledRevisionError.ReasonRequired,
                registry.Reject(draft.Id, "مهندس ب", "", T0).Error);
            var rejected = registry.Reject(draft.Id, "مهندس ب",
                "ناقص قطاع أ-أ", T0);
            Assert.True(rejected.Success, rejected.Message);
            Assert.False(registry.CheckExecutable(draft.Id).Allowed);

            Assert.True(registry.SubmitForReview(
                draft.Id, "مهندس أ", T0.AddHours(1)).Success);
            Assert.True(registry.Approve(
                draft.Id, "مهندس ب", T0.AddHours(1)).Success);
            Assert.True(registry.CheckExecutable(draft.Id).Allowed);
        }

        [Fact]
        public void RevisionNumbers_MonotonicAcrossCancelAndReject()
        {
            var registry = new ControlledRevisionRegistry();
            var r1 = Register(registry, "R01", "v1", atHour: 0);
            Assert.True(registry.Cancel(
                r1.Id, "مهندس ب", "ملغي", T0).Success);
            var r2 = Register(registry, "R02", "v2", atHour: 1);
            var r3 = Register(registry, "R03", "v3", atHour: 2);
            Assert.Equal(new[] { 1, 2, 3 },
                new[] { r1.RevisionNumber, r2.RevisionNumber,
                    r3.RevisionNumber });
        }

        [Fact]
        public void BackdatedOperations_Rejected()
        {
            var registry = new ControlledRevisionRegistry();
            var draft = Register(registry, "R01", "v1", atHour: 5);
            var early = registry.SubmitForReview(
                draft.Id, "مهندس أ", T0.AddHours(4));
            Assert.Equal(ControlledRevisionError.InvalidTimestamp,
                early.Error);
            var earlyNew = registry.RegisterRevision("S-101",
                "لوحة الأساسات", ControlledDocumentKind.Drawing,
                "R02", Bytes("v2"), "مهندس أ", T0.AddHours(4));
            Assert.Equal(ControlledRevisionError.InvalidTimestamp,
                earlyNew.Error);
        }

        // ------------------------------------------------ استرجاع

        [Fact]
        public void Restore_RoundTrip_PreservesCurrentAndBlocks()
        {
            var registry = new ControlledRevisionRegistry();
            var first = ApproveNew(registry, "R01", "v1", atHour: 0);
            var second = ApproveNew(registry, "R02", "v2", atHour: 1);

            bool ok = ControlledRevisionRegistry.TryRestore(
                registry.SnapshotAll(), out var restored, out var errors);
            Assert.True(ok, string.Join("؛ ", errors));
            Assert.Equal(second.Id, restored!.GetCurrent("S-101")!.Id);
            Assert.True(restored.CheckExecutable(second.Id).Allowed);
            Assert.False(restored.CheckExecutable(first.Id).Allowed);
            Assert.Empty(restored.ValidateInvariants());
        }

        [Fact]
        public void Restore_RejectsTwoCurrents_AndCurrentCancelled()
        {
            var registry = new ControlledRevisionRegistry();
            ApproveNew(registry, "R01", "v1", atHour: 0);
            ApproveNew(registry, "R02", "v2", atHour: 1);
            var snapshots = registry.SnapshotAll().ToArray();

            // حاليان: إعادة إحياء المستبدَل كمعتمد حالي.
            var twoCurrents = snapshots.Select(s =>
                s.RevisionLabel == "R01"
                    ? s with
                    {
                        Status = ControlledRevisionStatus.Approved,
                        IsCurrent = true,
                        SupersededByRevisionId = null,
                        SupersededAt = null
                    }
                    : s).ToArray();
            Assert.False(ControlledRevisionRegistry.TryRestore(
                twoCurrents, out var bad1, out var errors1));
            Assert.Null(bad1);
            Assert.NotEmpty(errors1);

            // حالي ملغي.
            var currentCancelled = snapshots.Select(s =>
                s.IsCurrent
                    ? s with
                    {
                        Status = ControlledRevisionStatus.Cancelled,
                        CancelledBy = "مهندس ب",
                        CancelledAt = T0.AddHours(2),
                        CancellationReason = "سبب"
                    }
                    : s).ToArray();
            Assert.False(ControlledRevisionRegistry.TryRestore(
                currentCancelled, out var bad2, out var errors2));
            Assert.Null(bad2);
            Assert.NotEmpty(errors2);

            // بصمة فاسدة.
            var badHash = snapshots.Select(s =>
                s with { Sha256 = "xyz" }).ToArray();
            Assert.False(ControlledRevisionRegistry.TryRestore(
                badHash, out _, out var errors3));
            Assert.NotEmpty(errors3);
        }

        [Fact]
        public void MultipleDocuments_EachHasOwnCurrent()
        {
            var registry = new ControlledRevisionRegistry();
            var drawing = ApproveNew(registry, "R01", "drawing-v1",
                atHour: 0);
            var document = ApproveNew(registry, "R01", "doc-v1",
                atHour: 0, code: "DOC-7", title: "مواصفة الخرسانة");

            var currents = registry.ListCurrent();
            Assert.Equal(2, currents.Count);
            Assert.Contains(currents, r => r.Id == drawing.Id);
            Assert.Contains(currents, r => r.Id == document.Id);
            Assert.Empty(registry.ValidateInvariants());
        }
    }
}
