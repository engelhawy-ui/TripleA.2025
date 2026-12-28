using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Services.Plan4.Eta;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — نقطة 3: عميل ETA الفعلي ضد fake handler
    /// محلي فقط. لا شبكة تخرج، وبيانات الاعتماد وهمية
    /// للاختبار، ولا إرسال فعلي لأي بيئة.
    /// </summary>
    public class Plan4EtaActualClientTests
    {
        private sealed class FakeEtaHandler : HttpMessageHandler
        {
            public int TokenCalls;
            public int SubmitCalls;
            public string LastTokenAuthorization = string.Empty;
            public string LastTokenForm = string.Empty;
            public string LastSubmitBody = string.Empty;
            public readonly List<string> StateCalls = new List<string>();
            public bool RejectNextSubmit;
            public HttpStatusCode? SubmitErrorStatus;
            public string SubmitErrorBody = string.Empty;
            public string? RetryAfterSeconds;

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!;
                var body = request.Content == null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(
                        cancellationToken);

                if (uri.Host == "id.preprod.eta.gov.eg"
                    && uri.AbsolutePath == "/connect/token")
                {
                    TokenCalls++;
                    LastTokenAuthorization =
                        request.Headers.Authorization?.ToString()
                        ?? string.Empty;
                    LastTokenForm = body;
                    return Json(HttpStatusCode.OK,
                        "{\"access_token\":\"fake-token\","
                        + "\"token_type\":\"Bearer\",\"expires_in\":3600}");
                }

                Assert.Equal(
                    "api.preprod.invoicing.eta.gov.eg", uri.Host);
                Assert.Equal(
                    "Bearer fake-token",
                    request.Headers.Authorization?.ToString());

                if (request.Method == HttpMethod.Post
                    && uri.AbsolutePath
                        == "/api/v1.0/documentsubmissions")
                {
                    SubmitCalls++;
                    LastSubmitBody = body;
                    if (SubmitErrorStatus.HasValue)
                    {
                        var error = Json(
                            SubmitErrorStatus.Value, SubmitErrorBody);
                        if (RetryAfterSeconds != null)
                            error.Headers.TryAddWithoutValidation(
                                "Retry-After", RetryAfterSeconds);
                        return error;
                    }
                    if (RejectNextSubmit)
                    {
                        RejectNextSubmit = false;
                        return Json(HttpStatusCode.Accepted,
                            "{\"submissionUUID\":\"FAKESUB1\","
                            + "\"acceptedDocuments\":[],"
                            + "\"rejectedDocuments\":[{"
                            + "\"internalId\":\"INV-ACT-1\","
                            + "\"error\":{\"code\":\"BadStructure\","
                            + "\"message\":\"fake reject\","
                            + "\"details\":[]}}]}");
                    }
                    var isCredit = body.Contains("CN-ACT-1");
                    return Json(HttpStatusCode.Accepted,
                        "{\"submissionUUID\":\"FAKESUB1\","
                        + "\"acceptedDocuments\":[{"
                        + "\"uuid\":\"FAKEUUID26CHARS00000000"
                        + (isCredit ? "2" : "1") + "\","
                        + "\"longId\":\"FAKELONGID\","
                        + "\"internalId\":\""
                        + (isCredit ? "CN-ACT-1" : "INV-ACT-1")
                        + "\"}],\"rejectedDocuments\":[]}");
                }

                if (request.Method == HttpMethod.Get
                    && uri.AbsolutePath.StartsWith(
                        "/api/v1.0/documentsubmissions/",
                        StringComparison.Ordinal))
                    return Json(HttpStatusCode.OK,
                        "{\"uuid\":\"FAKESUB1\",\"documentCount\":1,"
                        + "\"overallStatus\":\"valid\","
                        + "\"documentSummary\":[{"
                        + "\"uuid\":\"FAKEUUID26CHARS000000001\","
                        + "\"internalId\":\"INV-ACT-1\","
                        + "\"longId\":\"FAKELONGID\",\"typeName\":\"i\","
                        + "\"status\":\"valid\"}]}");

                if (request.Method == HttpMethod.Get
                    && uri.AbsolutePath.EndsWith(
                        "/details", StringComparison.Ordinal))
                    return Json(HttpStatusCode.OK,
                        "{\"uuid\":\"FAKEUUID26CHARS000000001\","
                        + "\"internalId\":\"INV-ACT-1\","
                        + "\"longId\":\"FAKELONGID\",\"typeName\":\"i\","
                        + "\"status\":\"valid\","
                        + "\"validationResults\":{\"status\":\"Valid\"}}");

                if (request.Method == HttpMethod.Put)
                {
                    StateCalls.Add(uri.AbsolutePath + " " + body);
                    if (body.Contains("FAKE-EXPIRED"))
                        return Json(HttpStatusCode.BadRequest,
                            "{\"error\":{\"code\":"
                            + "\"OperationPeriodOver\","
                            + "\"message\":\"period over\"}}");
                    return Json(HttpStatusCode.OK, "{}");
                }

                return Json(HttpStatusCode.NotFound,
                    "{\"error\":{\"code\":\"NotFound\"}}");
            }

            private static HttpResponseMessage Json(
                HttpStatusCode status, string body) =>
                new HttpResponseMessage(status)
                {
                    Content = new StringContent(
                        body, Encoding.UTF8, "application/json")
                };
        }

        private sealed class FakeRealSigner : IEtaSigner
        {
            public bool IsSimulation => false;
            public string Reference => "fake-eseal-for-tests";
            public EtaSignatureResult Sign(string documentJson) =>
                new EtaSignatureResult(
                    Convert.ToBase64String(
                        Encoding.UTF8.GetBytes("fake-cades")),
                    Reference, false,
                    EtaOfficialCanonicalSerializer.HashHex(documentJson),
                    DateTimeOffset.UtcNow);
        }

        private static string InvoiceJson(
            string internalId = "INV-ACT-1", string type = "I") =>
            "{\"issuer\":{\"type\":\"B\",\"id\":\"123456789\","
            + "\"name\":\"مكتب اختبار\"},"
            + "\"receiver\":{\"type\":\"B\",\"id\":\"987654321\","
            + "\"name\":\"عميل اختبار\"},"
            + "\"documentType\":\"" + type + "\","
            + "\"documentTypeVersion\":\"1.0\","
            + "\"dateTimeIssued\":\"2027-01-05T10:00:00Z\","
            + "\"internalID\":\"" + internalId + "\","
            + "\"invoiceLines\":[{\"description\":\"خدمة\","
            + "\"itemCode\":\"EG-TEST\",\"quantity\":1.0,"
            + "\"salesTotal\":100.00,\"total\":114.00}],"
            + "\"totalAmount\":114.00}";

        private static EtaActualClient Client(
            FakeEtaHandler handler,
            EtaInMemorySubmissionStore? store = null,
            EtaEnvironment environment = EtaEnvironment.PreProduction,
            bool allowProduction = false) =>
            new EtaActualClient(
                new EtaActualOptions(
                    environment,
                    "fake-client-id",
                    () => "fake-client-secret-for-tests",
                    AllowProduction: allowProduction),
                new HttpClient(handler),
                store ?? new EtaInMemorySubmissionStore());

        [Fact]
        public void OfficialCanonical_ArrayNamePrefixedOncePlusPerElement()
        {
            var canonical = EtaOfficialCanonicalSerializer.Serialize(
                "{\"documentType\":\"I\",\"totalAmount\":114.0,"
                + "\"invoiceLines\":[{\"itemCode\":\"EG-1\"},"
                + "{\"itemCode\":\"EG-2\"}],"
                + "\"signatures\":[{\"value\":\"IGNORED\"}]}");

            Assert.Equal(
                "\"DOCUMENTTYPE\"\"I\""
                + "\"TOTALAMOUNT\"\"114.0\""
                + "\"INVOICELINES\""
                + "\"INVOICELINES\"\"ITEMCODE\"\"EG-1\""
                + "\"INVOICELINES\"\"ITEMCODE\"\"EG-2\"",
                canonical);
        }

        [Fact]
        public void Options_OfficialUrlsPerEnvironment()
        {
            var preprod = new EtaActualOptions(
                EtaEnvironment.PreProduction, "id", () => "secret");
            Assert.Equal(
                "https://id.preprod.eta.gov.eg/connect/token",
                preprod.IdentityTokenUrl);
            Assert.Equal(
                "https://api.preprod.invoicing.eta.gov.eg",
                preprod.ApiBaseUrl);
            var prod = new EtaActualOptions(
                EtaEnvironment.Production, "id", () => "secret");
            Assert.Equal(
                "https://id.eta.gov.eg/connect/token",
                prod.IdentityTokenUrl);
            Assert.Equal(
                "https://api.invoicing.eta.gov.eg", prod.ApiBaseUrl);
            Assert.False(prod.AllowProduction);
        }

        [Fact]
        public void TestSimulationSigner_SignsOfficialCanonical_AndIsMarked()
        {
            using var signer = new EtaTestSimulationSigner();
            var json = InvoiceJson();
            var result = signer.Sign(json);

            Assert.True(signer.IsSimulation);
            Assert.Contains("SIMULATION", result.Reference);
            Assert.Equal(
                EtaOfficialCanonicalSerializer.HashHex(json),
                result.CanonicalHashHex);
            Assert.NotEmpty(Convert.FromBase64String(
                result.SignatureBase64));
        }

        [Fact]
        public async Task SignAndSubmit_OAuthBasic_TokenCached_IdempotentReplay()
        {
            var handler = new FakeEtaHandler();
            var store = new EtaInMemorySubmissionStore();
            var client = Client(handler, store);
            var signer = new FakeRealSigner();

            var first = await client.SignAndSubmitAsync(
                InvoiceJson(), signer);
            Assert.Equal("FAKESUB1", first.SubmissionUuid);
            Assert.Single(first.Accepted);
            Assert.Equal(
                "FAKEUUID26CHARS000000001", first.Accepted[0].Uuid);
            Assert.False(first.IsReplay);
            Assert.Contains(
                "\"signatures\"", first.SignedPayloadJson);
            Assert.Equal(1, handler.SubmitCalls);
            Assert.Equal(1, handler.TokenCalls);

            // OAuth رسمي: Basic في الترويسة، والجسم grant+scope فقط.
            var expectedBasic = "Basic " + Convert.ToBase64String(
                Encoding.UTF8.GetBytes(
                    "fake-client-id:fake-client-secret-for-tests"));
            Assert.Equal(expectedBasic, handler.LastTokenAuthorization);
            Assert.Contains(
                "grant_type=client_credentials", handler.LastTokenForm);
            Assert.Contains("scope=InvoicingAPI", handler.LastTokenForm);
            Assert.DoesNotContain(
                "fake-client-secret", handler.LastTokenForm);

            // إعادة نفس المستند والحمولة: محفوظة بلا شبكة.
            var replay = await client.SignAndSubmitAsync(
                InvoiceJson(), signer);
            Assert.True(replay.IsReplay);
            Assert.Equal(
                "FAKEUUID26CHARS000000001", replay.Accepted[0].Uuid);
            Assert.Equal(1, handler.SubmitCalls);

            // نداء حالة لاحق يعيد استخدام الرمز المخزن.
            var status = await client.GetDocumentStatusAsync(
                "FAKEUUID26CHARS000000001");
            Assert.Equal(EtaRemoteStatus.Valid, status.Status);
            Assert.Equal("INV-ACT-1", status.InternalId);
            Assert.Equal(1, handler.TokenCalls);
            Assert.Equal(1, store.Count);
        }

        [Fact]
        public async Task SimulationSigner_RefusedBeforeAnyNetwork()
        {
            var handler = new FakeEtaHandler();
            var client = Client(handler);
            using var signer = new EtaTestSimulationSigner();

            var ex = await Assert.ThrowsAsync<EtaActualException>(
                () => client.SignAndSubmitAsync(InvoiceJson(), signer));
            Assert.Equal("eta.simulation_signer_refused", ex.Code);
            Assert.Equal(0, handler.TokenCalls);
            Assert.Equal(0, handler.SubmitCalls);
        }

        [Fact]
        public async Task ProductionLockedByDefault_NoNetwork()
        {
            var handler = new FakeEtaHandler();
            var client = Client(
                handler, environment: EtaEnvironment.Production);

            var ex = await Assert.ThrowsAsync<EtaActualException>(
                () => client.SignAndSubmitAsync(
                    InvoiceJson(), new FakeRealSigner()));
            Assert.Equal("eta.production_locked", ex.Code);
            Assert.Equal(0, handler.TokenCalls);
        }

        [Fact]
        public async Task ReservedWithoutOutcome_BlocksBlindResubmit()
        {
            var handler = new FakeEtaHandler();
            var store = new EtaInMemorySubmissionStore();
            var json = InvoiceJson();
            var hash = EtaOfficialCanonicalSerializer.HashHex(json);
            await store.TryReserveAsync(new EtaStoredSubmission(
                EtaActualClient.DeriveIdempotencyKey("INV-ACT-1", hash),
                "INV-ACT-1", hash,
                EtaStoredSubmissionState.Reserved,
                null, null, null, null, DateTimeOffset.UtcNow));
            var client = Client(handler, store);

            var ex = await Assert.ThrowsAsync<EtaActualException>(
                () => client.SignAndSubmitAsync(
                    json, new FakeRealSigner()));
            Assert.Equal(
                "eta.outcome_unknown_no_resubmit", ex.Code);
            Assert.Equal(0, handler.SubmitCalls);
        }

        [Fact]
        public async Task RejectedByEta_AllowsCorrectedResubmit()
        {
            var handler = new FakeEtaHandler { RejectNextSubmit = true };
            var client = Client(handler);
            var signer = new FakeRealSigner();

            var first = await client.SignAndSubmitAsync(
                InvoiceJson(), signer);
            Assert.Single(first.Rejected);
            Assert.Contains("بنية", first.Rejected[0].Message);

            var second = await client.SignAndSubmitAsync(
                InvoiceJson(), signer);
            Assert.Single(second.Accepted);
            Assert.Equal(2, handler.SubmitCalls);
        }

        [Fact]
        public async Task CreditNote_RequiresTypeAndOriginalReference()
        {
            var handler = new FakeEtaHandler();
            var client = Client(handler);
            var signer = new FakeRealSigner();
            const string original = "FAKEUUID26CHARS000000001";

            var wrongType = await Assert.ThrowsAsync<EtaActualException>(
                () => client.SubmitCreditNoteAsync(
                    InvoiceJson("CN-ACT-1"), signer, original));
            Assert.Equal("eta.credit_type_invalid", wrongType.Code);

            var noReference =
                await Assert.ThrowsAsync<EtaActualException>(
                    () => client.SubmitCreditNoteAsync(
                        InvoiceJson("CN-ACT-1", "C"), signer, original));
            Assert.Equal(
                "eta.credit_reference_missing", noReference.Code);
            Assert.Equal(0, handler.SubmitCalls);

            var credit = InvoiceJson("CN-ACT-1", "C")
                .Replace(
                    "\"totalAmount\":114.00}",
                    "\"references\":[\"" + original + "\"],"
                    + "\"totalAmount\":114.00}");
            var result = await client.SubmitCreditNoteAsync(
                credit, signer, original);
            Assert.Single(result.Accepted);
            Assert.Contains(original, handler.LastSubmitBody);
        }

        [Fact]
        public async Task SubmissionStatus_Cancel_Reject_Declines()
        {
            var handler = new FakeEtaHandler();
            var client = Client(handler);

            var submission = await client.GetSubmissionAsync("FAKESUB1");
            Assert.Equal("valid", submission.OverallStatus);
            Assert.Single(submission.Documents);
            Assert.Equal(
                EtaRemoteStatus.Valid, submission.Documents[0].Status);

            await client.CancelAsync(
                "FAKEUUID26CHARS000000001", "Wrong invoice details");
            await client.RejectAsync(
                "FAKEUUID26CHARS000000001", "Received incorrect invoice");
            await client.DeclineCancellationAsync(
                "FAKEUUID26CHARS000000001");
            await client.DeclineRejectionAsync(
                "FAKEUUID26CHARS000000001");

            Assert.Equal(4, handler.StateCalls.Count);
            Assert.Contains("\"cancelled\"", handler.StateCalls[0]);
            Assert.Contains("\"rejected\"", handler.StateCalls[1]);
            Assert.Contains(
                "/decline/cancelation", handler.StateCalls[2]);
            Assert.Contains(
                "/decline/rejection", handler.StateCalls[3]);
        }

        [Fact]
        public async Task DuplicateSubmission422_ArabicWithRetryAfter()
        {
            var handler = new FakeEtaHandler
            {
                SubmitErrorStatus = (HttpStatusCode)422,
                SubmitErrorBody =
                    "{\"error\":{\"code\":\"DuplicateSubmission\","
                    + "\"message\":\"duplicate\"}}",
                RetryAfterSeconds = "120"
            };
            var client = Client(handler);

            var ex = await Assert.ThrowsAsync<EtaActualException>(
                () => client.SignAndSubmitAsync(
                    InvoiceJson(), new FakeRealSigner()));
            Assert.Equal(422, ex.HttpStatus);
            Assert.Equal("DuplicateSubmission", ex.EtaCode);
            Assert.Equal(TimeSpan.FromSeconds(120), ex.RetryAfter);
            Assert.Contains("10 دقائق", ex.Message);
            Assert.Contains("120", ex.Message);
        }

        [Fact]
        public async Task OperationPeriodOver_ArabicError()
        {
            var handler = new FakeEtaHandler();
            var client = Client(handler);

            var ex = await Assert.ThrowsAsync<EtaActualException>(
                () => client.CancelAsync(
                    "FAKEUUID26CHARS000000001", "FAKE-EXPIRED"));
            Assert.Equal("OperationPeriodOver", ex.EtaCode);
            Assert.Contains("إشعار دائن", ex.Message);
        }

        [Fact]
        public async Task SubmitSigned_UnsignedOrDuplicateBatchRefused()
        {
            var handler = new FakeEtaHandler();
            var client = Client(handler);

            var unsigned = await Assert.ThrowsAsync<EtaActualException>(
                () => client.SubmitSignedAsync(
                    new[] { InvoiceJson() }));
            Assert.Equal(
                "eta.issuer_signature_required", unsigned.Code);

            var signed = EtaCadesActualSigner.InsertIssuerSignature(
                InvoiceJson(),
                Convert.ToBase64String(
                    Encoding.UTF8.GetBytes("fake")));
            var duplicate = await Assert.ThrowsAsync<EtaActualException>(
                () => client.SubmitSignedAsync(
                    new[] { signed, signed }));
            Assert.Equal(
                "eta.duplicate_internal_id_in_batch", duplicate.Code);
            Assert.Equal(0, handler.SubmitCalls);
        }
    }
}
