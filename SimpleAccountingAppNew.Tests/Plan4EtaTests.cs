using System;
using SimpleAccountingAppNew.Services.Plan4.Eta;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار 13: دورة ETA مسودة/موقعة/مرسلة/مقبولة/مرفوضة/إعادة،
    /// إشعار دائن بسقف تراكمي، وعدم تكرار الإرسال — بلا أي إرسال فعلي.
    /// كل المراجع والمعرّفات هنا تجريبية للاختبار فقط.
    /// </summary>
    public class Plan4EtaTests
    {
        private readonly EtaDocumentLifecycleService _lifecycle =
            new EtaDocumentLifecycleService(
                () => new DateTimeOffset(2026, 12, 27, 20, 0, 0, TimeSpan.Zero));

        private EtaDocument DraftInvoice(decimal total = 1140.00m, string hash = "hash-v1") =>
            _lifecycle.CreateDraft("INV-TEST-1", EtaDocumentKind.Invoice, total, hash);

        private EtaDocument AcceptedInvoice(decimal total = 1140.00m)
        {
            var doc = DraftInvoice(total);
            Assert.True(_lifecycle.MarkSigned(doc, "sig-ref").Success);
            var key = EtaSubmissionLedger.DeriveKey(doc.InternalId, doc.PayloadHash);
            Assert.True(_lifecycle.MarkSubmitted(doc, "sub-ref", key).Success);
            Assert.True(_lifecycle.MarkAccepted(doc, "eta-uuid-test").Success);
            return doc;
        }

        private EtaDocument CreditNote(string internalId, decimal total) =>
            _lifecycle.CreateDraft(
                internalId, EtaDocumentKind.CreditNote, total, "hash-" + internalId);

        // ---------- الدورة الكاملة ----------

        [Fact]
        public void FullCycle_DraftSignedSubmittedAccepted_WithHistory()
        {
            var doc = DraftInvoice();
            Assert.Equal(EtaDocumentStatus.Draft, doc.Status);
            Assert.Equal("مسودة", EtaDocumentLifecycleService.ArabicStatus(doc.Status));

            Assert.True(_lifecycle.MarkSigned(doc, "sig-ref").Success);
            Assert.Equal(EtaDocumentStatus.Signed, doc.Status);

            var key = EtaSubmissionLedger.DeriveKey(doc.InternalId, doc.PayloadHash);
            Assert.True(_lifecycle.MarkSubmitted(doc, "sub-ref", key).Success);
            Assert.Equal(EtaDocumentStatus.Submitted, doc.Status);
            Assert.Equal(1, doc.SubmissionAttempts);

            Assert.True(_lifecycle.MarkAccepted(doc, "eta-uuid-test").Success);
            Assert.Equal(EtaDocumentStatus.Accepted, doc.Status);
            Assert.Equal("eta-uuid-test", doc.EtaUuid);
            Assert.Equal(3, doc.History.Count);
            Assert.Equal(EtaDocumentStatus.Draft, doc.History[0].From);
            Assert.Equal(EtaDocumentStatus.Accepted, doc.History[2].To);
        }

        [Fact]
        public void InvalidTransitions_AreRejectedWithoutStateChange()
        {
            var doc = DraftInvoice();

            // إرسال/قبول/رفض من مسودة: ممنوع.
            Assert.False(_lifecycle.MarkSubmitted(doc, "sub", "key").Success);
            Assert.False(_lifecycle.MarkAccepted(doc, "uuid").Success);
            Assert.False(_lifecycle.MarkRejected(doc, "سبب").Success);
            Assert.False(_lifecycle.ReopenForCorrection(doc).Success);
            Assert.Equal(EtaDocumentStatus.Draft, doc.Status);
            Assert.Empty(doc.History);

            Assert.True(_lifecycle.MarkSigned(doc, "sig").Success);
            // توقيع ثانٍ أو قبول قبل الإرسال: ممنوع.
            Assert.False(_lifecycle.MarkSigned(doc, "sig2").Success);
            Assert.False(_lifecycle.MarkAccepted(doc, "uuid").Success);
            Assert.Equal(EtaDocumentStatus.Signed, doc.Status);
        }

        [Fact]
        public void MissingReferences_AreRejected()
        {
            var doc = DraftInvoice();
            Assert.False(_lifecycle.MarkSigned(doc, "  ").Success);
            Assert.Equal(EtaDocumentStatus.Draft, doc.Status);

            Assert.True(_lifecycle.MarkSigned(doc, "sig").Success);
            Assert.False(_lifecycle.MarkSubmitted(doc, "", "key").Success);
            Assert.False(_lifecycle.MarkSubmitted(doc, "sub", "").Success);
            Assert.Equal(EtaDocumentStatus.Signed, doc.Status);

            Assert.True(_lifecycle.MarkSubmitted(doc, "sub", "key").Success);
            Assert.False(_lifecycle.MarkAccepted(doc, "").Success);
            Assert.False(_lifecycle.MarkRejected(doc, "").Success);
            Assert.Equal(EtaDocumentStatus.Submitted, doc.Status);
        }

        [Fact]
        public void CreateDraft_ValidatesInputs()
        {
            Assert.Throws<ArgumentException>(
                () => _lifecycle.CreateDraft("", EtaDocumentKind.Invoice, 100m, "h"));
            Assert.Throws<ArgumentException>(
                () => _lifecycle.CreateDraft("X", EtaDocumentKind.Invoice, 0m, "h"));
            Assert.Throws<ArgumentException>(
                () => _lifecycle.CreateDraft("X", EtaDocumentKind.Invoice, -5m, "h"));
            // أكثر من قرشين: لا تقريب صامت.
            Assert.Throws<ArgumentException>(
                () => _lifecycle.CreateDraft("X", EtaDocumentKind.Invoice, 100.001m, "h"));
            Assert.Throws<ArgumentException>(
                () => _lifecycle.CreateDraft("X", EtaDocumentKind.Invoice, 100m, ""));
        }

        [Fact]
        public void PayloadUpdate_OnlyInDraft()
        {
            var doc = DraftInvoice();
            Assert.True(_lifecycle.UpdateDraftPayload(doc, "hash-v2", 1200.00m).Success);
            Assert.Equal("hash-v2", doc.PayloadHash);
            Assert.Equal(1200.00m, doc.TotalAmount);

            Assert.True(_lifecycle.MarkSigned(doc, "sig").Success);
            Assert.False(_lifecycle.UpdateDraftPayload(doc, "hash-v3", 1300m).Success);
            Assert.Equal("hash-v2", doc.PayloadHash);
        }

        // ---------- الرفض والإعادة ----------

        [Fact]
        public void Rejected_ReopenCorrectResignResubmitAccepted()
        {
            var doc = DraftInvoice();
            Assert.True(_lifecycle.MarkSigned(doc, "sig-1").Success);
            var key1 = EtaSubmissionLedger.DeriveKey(doc.InternalId, doc.PayloadHash);
            Assert.True(_lifecycle.MarkSubmitted(doc, "sub-1", key1).Success);
            Assert.True(_lifecycle.MarkRejected(doc, "كود صنف غير صحيح").Success);
            Assert.Equal(EtaDocumentStatus.Rejected, doc.Status);
            Assert.Equal("كود صنف غير صحيح", doc.RejectionReason);

            // إعادة: فتح للتصحيح يمسح مراجع التوقيع/الإرسال ويزيد الإصدار.
            Assert.True(_lifecycle.ReopenForCorrection(doc).Success);
            Assert.Equal(EtaDocumentStatus.Draft, doc.Status);
            Assert.Equal(2, doc.Version);
            Assert.Null(doc.SignatureReference);
            Assert.Null(doc.SubmissionReference);
            Assert.Null(doc.SubmissionIdempotencyKey);

            Assert.True(_lifecycle.UpdateDraftPayload(doc, "hash-v2", 1140.00m).Success);
            Assert.True(_lifecycle.MarkSigned(doc, "sig-2").Success);

            // الحمولة المصححة تنتج مفتاح عدم تكرار جديدًا لإرسال مشروع.
            var key2 = EtaSubmissionLedger.DeriveKey(doc.InternalId, doc.PayloadHash);
            Assert.NotEqual(key1, key2);
            Assert.True(_lifecycle.MarkSubmitted(doc, "sub-2", key2).Success);
            Assert.Equal(2, doc.SubmissionAttempts);
            Assert.True(_lifecycle.MarkAccepted(doc, "eta-uuid-2").Success);
            Assert.Null(doc.RejectionReason);
        }

        [Fact]
        public void Accepted_IsTerminal_ExceptSameUuidReplay()
        {
            var doc = AcceptedInvoice();
            Assert.True(_lifecycle.MarkAccepted(doc, "eta-uuid-test").Success);
            Assert.False(_lifecycle.MarkAccepted(doc, "uuid-other").Success);
            Assert.False(_lifecycle.MarkRejected(doc, "سبب").Success);
            Assert.False(_lifecycle.ReopenForCorrection(doc).Success);
            Assert.Equal(EtaDocumentStatus.Accepted, doc.Status);
        }

        // ---------- عدم تكرار الإرسال ----------

        [Fact]
        public void MarkSubmitted_SameKeyReplayIsNoOp_OtherKeyRejected()
        {
            var doc = DraftInvoice();
            Assert.True(_lifecycle.MarkSigned(doc, "sig").Success);
            Assert.True(_lifecycle.MarkSubmitted(doc, "sub", "key-1").Success);

            Assert.True(_lifecycle.MarkSubmitted(doc, "sub", "key-1").Success);
            Assert.Equal(1, doc.SubmissionAttempts);

            Assert.False(_lifecycle.MarkSubmitted(doc, "sub-2", "key-2").Success);
            Assert.Equal(1, doc.SubmissionAttempts);
            Assert.Equal("sub", doc.SubmissionReference);
        }

        [Fact]
        public void Ledger_FirstBeginIsNew_ReplayReturnsSameReceipt()
        {
            var ledger = new EtaSubmissionLedger();
            var key = EtaSubmissionLedger.DeriveKey("INV-1", "hash-a");

            var first = ledger.TryBegin(key, "INV-1", "hash-a");
            Assert.True(first.IsNew);
            Assert.False(first.IsReplay);
            Assert.NotNull(first.Receipt);

            var replay = ledger.TryBegin(key, "INV-1", "hash-a");
            Assert.False(replay.IsNew);
            Assert.True(replay.IsReplay);
            Assert.Equal(first.Receipt!.LocalReceiptId, replay.Receipt!.LocalReceiptId);
            Assert.Equal(1, ledger.Count);
        }

        [Fact]
        public void Ledger_SameKeyDifferentPayload_IsConflict()
        {
            var ledger = new EtaSubmissionLedger();
            Assert.True(ledger.TryBegin("key-1", "INV-1", "hash-a").IsNew);

            var conflict = ledger.TryBegin("key-1", "INV-1", "hash-b");
            Assert.True(conflict.IsConflict);
            Assert.False(conflict.IsNew);
            Assert.NotNull(conflict.ErrorMessage);
            Assert.Equal(1, ledger.Count);

            Assert.True(ledger.TryBegin("", "INV-1", "hash-a").IsConflict);
            Assert.True(
                ledger.TryBegin(new string('k', EtaSubmissionLedger.MaxKeyLength + 1),
                    "INV-1", "hash-a").IsConflict);
        }

        [Fact]
        public void Ledger_DeriveKeyIsDeterministicAndPayloadSensitive()
        {
            Assert.Equal(
                EtaSubmissionLedger.DeriveKey("INV-1", "hash-a"),
                EtaSubmissionLedger.DeriveKey("INV-1", "hash-a"));
            Assert.NotEqual(
                EtaSubmissionLedger.DeriveKey("INV-1", "hash-a"),
                EtaSubmissionLedger.DeriveKey("INV-1", "hash-b"));
            Assert.NotEqual(
                EtaSubmissionLedger.DeriveKey("INV-1", "hash-a"),
                EtaSubmissionLedger.DeriveKey("INV-2", "hash-a"));
        }

        [Fact]
        public void Ledger_CompleteIsIdempotentAndConflictsOnDifferentOutcome()
        {
            var ledger = new EtaSubmissionLedger();
            Assert.True(ledger.TryBegin("key-1", "INV-1", "hash-a").IsNew);

            Assert.True(ledger.Complete("key-1", accepted: true, "eta-uuid").Success);
            Assert.True(ledger.Complete("key-1", accepted: true, "eta-uuid").Success);
            Assert.False(ledger.Complete("key-1", accepted: true, "uuid-other").Success);
            Assert.False(ledger.Complete("key-1", accepted: false, "سبب").Success);
            Assert.False(ledger.Complete("key-unknown", accepted: true, "uuid").Success);

            var receipt = ledger.Find("key-1");
            Assert.NotNull(receipt);
            Assert.Equal(EtaSubmissionReceiptStatus.Accepted, receipt!.Status);
            Assert.Equal("eta-uuid", receipt.EtaUuid);
        }

        // ---------- إشعار دائن بسقف ----------

        [Fact]
        public void CreditNote_CumulativeCapAcrossNotes()
        {
            var registry = new EtaCreditNoteRegistry();
            var original = AcceptedInvoice(1140.00m);

            Assert.True(registry.Register(original, CreditNote("CN-1", 600.00m)).Success);
            Assert.Equal(540.00m, registry.RemainingCredit(original));

            // 600 + 541 يتجاوز الإجمالي تراكميًا ولو كلٌّ وحده دونه.
            var overCap = registry.Register(original, CreditNote("CN-2", 541.00m));
            Assert.False(overCap.Success);
            Assert.Equal("eta.credit_cap_exceeded", overCap.ErrorCode);
            Assert.Equal(540.00m, registry.RemainingCredit(original));

            // الاستنفاد الكامل للسقف مسموح.
            Assert.True(registry.Register(original, CreditNote("CN-2", 540.00m)).Success);
            Assert.Equal(0m, registry.RemainingCredit(original));
            Assert.Equal(1140.00m, registry.ActiveCreditTotal(original));
            Assert.False(registry.Register(original, CreditNote("CN-3", 0.01m)).Success);
        }

        [Fact]
        public void CreditNote_SingleNoteOverOriginalTotal_Rejected()
        {
            var registry = new EtaCreditNoteRegistry();
            var original = AcceptedInvoice(500.00m);
            Assert.False(registry.Register(original, CreditNote("CN-1", 500.01m)).Success);
            Assert.Equal(500.00m, registry.RemainingCredit(original));
            Assert.Empty(registry.CreditNotesOf(original));
        }

        [Fact]
        public void CreditNote_RequiresAcceptedInvoiceOriginal()
        {
            var registry = new EtaCreditNoteRegistry();

            var draft = DraftInvoice();
            Assert.False(registry.Register(draft, CreditNote("CN-1", 100m)).Success);

            var signed = DraftInvoice();
            Assert.True(_lifecycle.MarkSigned(signed, "sig").Success);
            Assert.False(registry.Register(signed, CreditNote("CN-2", 100m)).Success);

            // الأصلية نفسها إشعار دائن مقبول: لا يُربط بها إشعار آخر.
            var acceptedCredit = CreditNote("CN-3", 100m);
            Assert.True(_lifecycle.MarkSigned(acceptedCredit, "sig").Success);
            Assert.True(_lifecycle.MarkSubmitted(acceptedCredit, "sub", "k").Success);
            Assert.True(_lifecycle.MarkAccepted(acceptedCredit, "uuid-cn").Success);
            Assert.False(registry.Register(acceptedCredit, CreditNote("CN-4", 50m)).Success);

            // والمستند المسجَّل يجب أن يكون إشعارًا دائنًا فعلًا.
            var original = AcceptedInvoice();
            Assert.False(registry.Register(original, DraftInvoice(100m)).Success);
        }

        [Fact]
        public void CreditNote_RejectedNoteFreesCap_DraftReservesCap()
        {
            var registry = new EtaCreditNoteRegistry();
            var original = AcceptedInvoice(1000.00m);

            var first = CreditNote("CN-1", 700.00m);
            Assert.True(registry.Register(original, first).Success);
            // المسودة تحجز من السقف: 700 + 400 فوق الإجمالي.
            Assert.False(registry.Register(original, CreditNote("CN-2", 400.00m)).Success);

            // رفض الأول يحرّر حجزه كاملًا.
            Assert.True(_lifecycle.MarkSigned(first, "sig").Success);
            Assert.True(_lifecycle.MarkSubmitted(first, "sub", "k-cn1").Success);
            Assert.True(_lifecycle.MarkRejected(first, "مرجع أصلي خاطئ").Success);
            Assert.Equal(1000.00m, registry.RemainingCredit(original));
            Assert.True(registry.Register(original, CreditNote("CN-2", 400.00m)).Success);
            Assert.Equal(600.00m, registry.RemainingCredit(original));
        }

        [Fact]
        public void CreditNote_RegisterSamePairIdempotent_LinkedElsewhereRejected()
        {
            var registry = new EtaCreditNoteRegistry();
            var original = AcceptedInvoice(1000.00m);
            var other = AcceptedInvoice(1000.00m);
            var note = CreditNote("CN-1", 300.00m);

            Assert.True(registry.Register(original, note).Success);
            Assert.True(registry.Register(original, note).Success);
            Assert.Equal(700.00m, registry.RemainingCredit(original));
            Assert.Single(registry.CreditNotesOf(original));

            Assert.False(registry.Register(other, note).Success);
            Assert.Equal(1000.00m, registry.RemainingCredit(other));
        }
    }
}
