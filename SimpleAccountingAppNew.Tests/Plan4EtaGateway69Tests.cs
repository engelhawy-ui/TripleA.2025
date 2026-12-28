using System;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Services.Plan4.Eta;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمة 69: ETA توقيع/إرسال/حالة/رفض/إشعار دائن
    /// بلا ازدواج، بمحاكاة محلية موسومة وبلا أي اعتماد خارجي.
    /// لا شبكة في هذه الاختبارات إطلاقًا؛ بوابة HTTP تُختبر
    /// بتحليل ردودها وإعدادها فقط حتى توجد بيانات ERP وشهادة
    /// ختم لبيئة ما قبل الإنتاج.
    /// </summary>
    public class Plan4EtaGateway69Tests
    {
        private static string InvoiceJson(
            string internalId = "INV-69-1", decimal total = 114.00m) =>
            "{"
            + "\"issuer\":{\"type\":\"B\",\"id\":\"123456789\","
            + "\"name\":\"مكتب اختبار\"},"
            + "\"receiver\":{\"type\":\"B\",\"id\":\"987654321\","
            + "\"name\":\"عميل اختبار\"},"
            + "\"documentType\":\"I\",\"documentTypeVersion\":\"1.0\","
            + "\"dateTimeIssued\":\"2027-01-05T10:00:00Z\","
            + "\"internalID\":\"" + internalId + "\","
            + "\"invoiceLines\":[{\"description\":\"خدمة\","
            + "\"itemCode\":\"EG-TEST\",\"quantity\":1.0,"
            + "\"salesTotal\":100.00,\"total\":"
            + total.ToString(
                "0.00",
                System.Globalization.CultureInfo.InvariantCulture)
            + "}],"
            + "\"totalAmount\":"
            + total.ToString(
                "0.00",
                System.Globalization.CultureInfo.InvariantCulture)
            + "}";

        private static EtaDocument Draft(
            EtaDocumentLifecycleService lifecycle,
            string internalId = "INV-69-1",
            EtaDocumentKind kind = EtaDocumentKind.Invoice,
            decimal total = 114.00m) =>
            lifecycle.CreateDraft(
                internalId, kind, total,
                EtaCanonicalSerializer.CanonicalHashHex(
                    InvoiceJson(internalId, total)));

        [Fact]
        public void Canonical_UppercasesNames_RepeatsArrayName_KeepsRawNumbers()
        {
            var canonical = EtaCanonicalSerializer.Serialize(
                "{\"documentType\":\"I\",\"totalAmount\":114.0,"
                + "\"invoiceLines\":[{\"itemCode\":\"EG-1\","
                + "\"quantity\":2.0},{\"itemCode\":\"EG-2\","
                + "\"quantity\":1.00}],"
                + "\"signatures\":[{\"signatureType\":\"I\","
                + "\"value\":\"IGNORED\"}]}");

            Assert.Equal(
                "\"DOCUMENTTYPE\"\"I\""
                + "\"TOTALAMOUNT\"\"114.0\""
                + "\"INVOICELINES\"\"ITEMCODE\"\"EG-1\""
                + "\"QUANTITY\"\"2.0\""
                + "\"INVOICELINES\"\"ITEMCODE\"\"EG-2\""
                + "\"QUANTITY\"\"1.00\"",
                canonical);
        }

        [Fact]
        public void SimulationSignature_Verifies_AndTamperingFails()
        {
            using var signer = new EtaSimulationSigner();
            var json = InvoiceJson();
            var result = signer.Sign(json);

            Assert.True(result.IsSimulation);
            Assert.Contains("SIMULATION", result.Reference);
            Assert.True(EtaCadesBesVerifier.Verify(
                json, result.SignatureBase64, out var errors),
                string.Join("؛ ", errors));

            var tampered = InvoiceJson(total: 115.00m);
            Assert.False(EtaCadesBesVerifier.Verify(
                tampered, result.SignatureBase64, out var tamperErrors));
            Assert.NotEmpty(tamperErrors);
        }

        [Fact]
        public async Task SimulationSubmit_ThenStatusValid_NoDuplicateCall()
        {
            var lifecycle = new EtaDocumentLifecycleService();
            var ledger = new EtaSubmissionLedger();
            var service = new EtaSubmissionService(lifecycle, ledger);
            var gateway = new EtaSimulationGateway();
            using var signer = new EtaSimulationSigner();
            var document = Draft(lifecycle);
            var json = InvoiceJson();

            var first = await service.SignAndSubmitAsync(
                document, json, signer, gateway);
            Assert.True(first.Success, first.ErrorMessage);
            Assert.True(first.IsSimulation);
            Assert.StartsWith("SIM", first.EtaUuid);
            Assert.Equal(
                EtaDocumentStatus.Submitted, document.Status);
            Assert.Equal(1, gateway.SubmitCallCount);
            Assert.Contains(
                "\"signatures\"", first.SignedPayloadJson);

            // إعادة نفس المستند والحمولة: بلا نداء بوابة ثانٍ.
            var replay = await service.SignAndSubmitAsync(
                document, json, signer, gateway);
            Assert.True(replay.IsReplay);
            Assert.Equal(1, gateway.SubmitCallCount);
            Assert.Equal(1, document.SubmissionAttempts);

            var status = await service.RefreshStatusAsync(
                document, gateway);
            Assert.True(status.Success, status.ErrorMessage);
            Assert.Equal(
                EtaDocumentStatus.Accepted, document.Status);
            Assert.Equal(first.EtaUuid, document.EtaUuid);

            // بعد القبول أيضًا لا إرسال ثانٍ.
            var afterAccept = await service.SignAndSubmitAsync(
                document, json, signer, gateway);
            Assert.True(afterAccept.IsReplay);
            Assert.Equal(1, gateway.SubmitCallCount);
        }

        [Fact]
        public async Task SimulationReject_MarksRejected_AndBlocksBlindResubmit()
        {
            var lifecycle = new EtaDocumentLifecycleService();
            var service = new EtaSubmissionService(
                lifecycle, new EtaSubmissionLedger());
            var gateway = new EtaSimulationGateway(
                new[] { "INV-69-REJ" });
            using var signer = new EtaSimulationSigner();
            var document = Draft(lifecycle, "INV-69-REJ");
            var json = InvoiceJson("INV-69-REJ");

            var result = await service.SignAndSubmitAsync(
                document, json, signer, gateway);
            Assert.False(result.Success);
            Assert.Equal(
                "eta.rejected_by_authority", result.ErrorCode);
            Assert.Equal(
                EtaDocumentStatus.Rejected, document.Status);
            Assert.Contains("SIMULATION", document.RejectionReason);

            var blind = await service.SignAndSubmitAsync(
                document, json, signer, gateway);
            Assert.False(blind.Success);
            Assert.Equal(
                "eta.rejected_needs_reopen", blind.ErrorCode);
            Assert.Equal(1, gateway.SubmitCallCount);
        }

        [Fact]
        public async Task CreditNote_ReferencesOriginal_WithinCap_SubmitsOnce()
        {
            var lifecycle = new EtaDocumentLifecycleService();
            var ledger = new EtaSubmissionLedger();
            var service = new EtaSubmissionService(lifecycle, ledger);
            var gateway = new EtaSimulationGateway();
            using var signer = new EtaSimulationSigner();

            var original = Draft(lifecycle);
            var submitted = await service.SignAndSubmitAsync(
                original, InvoiceJson(), signer, gateway);
            Assert.True(submitted.Success, submitted.ErrorMessage);
            await service.RefreshStatusAsync(original, gateway);
            Assert.Equal(
                EtaDocumentStatus.Accepted, original.Status);

            var creditJson = EtaSubmissionService.BuildCreditNoteJson(
                InvoiceJson(),
                original.EtaUuid!,
                "CN-69-1",
                new DateTimeOffset(
                    2027, 1, 6, 10, 0, 0, TimeSpan.Zero));
            Assert.Contains("\"documentType\":\"C\"", creditJson);
            Assert.Contains(
                "\"references\":[\"" + original.EtaUuid + "\"]",
                creditJson);
            Assert.DoesNotContain("\"signatures\"", creditJson);

            var credit = lifecycle.CreateDraft(
                "CN-69-1", EtaDocumentKind.CreditNote, 114.00m,
                EtaCanonicalSerializer.CanonicalHashHex(creditJson));
            var registry = new EtaCreditNoteRegistry();
            Assert.True(registry.Register(original, credit).Success);
            Assert.Equal(0m, registry.RemainingCredit(original));

            var creditResult = await service.SignAndSubmitAsync(
                credit, creditJson, signer, gateway);
            Assert.True(
                creditResult.Success, creditResult.ErrorMessage);
            Assert.Equal(
                EtaDocumentStatus.Submitted, credit.Status);
            Assert.Equal(2, gateway.SubmitCallCount);

            var replay = await service.SignAndSubmitAsync(
                credit, creditJson, signer, gateway);
            Assert.True(replay.IsReplay);
            Assert.Equal(2, gateway.SubmitCallCount);
        }

        [Fact]
        public async Task PayloadMismatch_AndSimulationToReal_AreRefused()
        {
            var lifecycle = new EtaDocumentLifecycleService();
            var service = new EtaSubmissionService(
                lifecycle, new EtaSubmissionLedger());
            var gateway = new EtaSimulationGateway();
            using var signer = new EtaSimulationSigner();
            var document = Draft(lifecycle);

            var mismatch = await service.SignAndSubmitAsync(
                document, InvoiceJson("OTHER-ID"), signer, gateway);
            Assert.False(mismatch.Success);
            Assert.Equal("eta.payload_mismatch", mismatch.ErrorCode);
            Assert.Equal(0, gateway.SubmitCallCount);
            Assert.Equal(EtaDocumentStatus.Draft, document.Status);

            // إعداد حقيقي بلا اعتماد يُرفض قبل أي شبكة،
            // وتوقيع محاكاة لا يخرج لبوابة حقيقية.
            Assert.Throws<InvalidOperationException>(() =>
                new EtaGatewayConfig(EtaEnvironment.PreProduction)
                    .Validate());
            var config = new EtaGatewayConfig(
                EtaEnvironment.PreProduction, "id", "secret");
            Assert.Equal(
                "https://id.preprod.eta.gov.eg/connect/token",
                config.IdentityTokenUrl);
            Assert.Equal(
                "https://api.preprod.invoicing.eta.gov.eg",
                config.ApiBaseUrl);
        }

        [Fact]
        public void HttpResponses_ParseAcceptedRejectedAndStatus()
        {
            var submission = EtaHttpGateway.ParseSubmission(
                "{\"submissionUUID\":\"SUB-1\","
                + "\"acceptedDocuments\":[{\"uuid\":\"UUID1\","
                + "\"longId\":\"LONG1\",\"internalId\":\"INV-1\"}],"
                + "\"rejectedDocuments\":[{\"internalId\":\"INV-2\","
                + "\"error\":{\"code\":\"BadStructure\","
                + "\"message\":\"invalid\","
                + "\"details\":[{\"code\":\"X\","
                + "\"message\":\"missing\",\"target\":\"issuer\"}]}}]}");
            Assert.Equal("SUB-1", submission.SubmissionUuid);
            Assert.Equal(2, submission.Outcomes.Count);
            Assert.True(submission.Outcomes[0].AcceptedForValidation);
            Assert.Equal("UUID1", submission.Outcomes[0].EtaUuid);
            Assert.False(submission.Outcomes[1].AcceptedForValidation);
            Assert.Contains(
                "BadStructure", submission.Outcomes[1].ErrorText);

            var status = EtaHttpGateway.ParseStatus(
                "UUID1",
                "{\"status\":\"valid\","
                + "\"validationResults\":{\"status\":\"Valid\"}}");
            Assert.Equal(EtaRemoteStatus.Valid, status.Status);
            Assert.Equal(
                EtaRemoteStatus.Invalid,
                EtaHttpGateway.MapStatus("invalid"));
            Assert.Equal(
                EtaRemoteStatus.Cancelled,
                EtaHttpGateway.MapStatus("cancelled"));
        }

        [Fact]
        public async Task CancelSimulation_UpdatesRemoteStatus()
        {
            var lifecycle = new EtaDocumentLifecycleService();
            var service = new EtaSubmissionService(
                lifecycle, new EtaSubmissionLedger());
            var gateway = new EtaSimulationGateway();
            using var signer = new EtaSimulationSigner();
            var document = Draft(lifecycle);
            await service.SignAndSubmitAsync(
                document, InvoiceJson(), signer, gateway);

            var cancelled = await service.CancelOrRejectAsync(
                document, gateway, cancel: true,
                "سبب اختبار محاكاة");
            Assert.True(cancelled.Success, cancelled.ErrorMessage);
            var status = await gateway.GetDocumentStatusAsync(
                document.EtaUuid!);
            Assert.Equal(EtaRemoteStatus.Cancelled, status.Status);
        }
    }
}
