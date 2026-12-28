using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Services.Plan4.Eta;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمة 69: عميل ETA HTTP الحقيقي (مصادقة، توقيع
    /// CAdES-BES، إرسال، حالة، رفض، إشعار دائن، إلغاء/رفض)
    /// ضد خادم وهمي محلي ذي حالة عبر HttpMessageHandler:
    /// لا شبكة تخرج، وبيانات الاعتماد والشهادة وهمية للاختبار
    /// فقط، والخادم الوهمي يرفض أي ازدواج internalID كما
    /// تفعل المنظومة حتى يظهر أي إرسال ثانٍ فورًا.
    /// </summary>
    public class Plan4EtaMockServer69Tests
    {
        private sealed class MockEtaServer : HttpMessageHandler
        {
            public int TotalRequests;
            public int TokenCalls;
            public int SubmissionCalls;
            public int StatusCalls;
            public int StateCalls;
            public string LastTokenForm = string.Empty;
            public string LastSubmitBody = string.Empty;
            public string LastStateBody = string.Empty;
            public bool UnauthorizedFirstApiCall;
            public bool FailSubmitWithNetworkError;
            public TimeSpan SubmitDelay = TimeSpan.Zero;
            public readonly HashSet<string> RejectInternalIds =
                new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> InvalidInternalIds =
                new HashSet<string>(StringComparer.Ordinal);
            public readonly Dictionary<string, (string InternalId, string Status, string Json)>
                StoredByUuid =
                new Dictionary<string, (string, string, string)>(
                    StringComparer.Ordinal);
            private readonly HashSet<string> _storedInternalIds =
                new HashSet<string>(StringComparer.Ordinal);
            private readonly object _gate = new object();

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref TotalRequests);
                var uri = request.RequestUri!;
                var body = request.Content == null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(
                        cancellationToken);

                if (uri.Host == "id.preprod.eta.gov.eg"
                    && uri.AbsolutePath == "/connect/token")
                {
                    Interlocked.Increment(ref TokenCalls);
                    LastTokenForm = body;
                    return Json(HttpStatusCode.OK,
                        "{\"access_token\":\"mock-token-"
                        + TokenCalls
                        + "\",\"token_type\":\"Bearer\","
                        + "\"expires_in\":3600}");
                }

                Assert.Equal(
                    "api.preprod.invoicing.eta.gov.eg", uri.Host);
                var auth = request.Headers.Authorization;
                if (auth == null || auth.Scheme != "Bearer"
                    || !(auth.Parameter ?? string.Empty)
                        .StartsWith("mock-token-", StringComparison.Ordinal))
                    return Json(HttpStatusCode.Unauthorized,
                        "{\"error\":\"invalid_token\"}");
                if (UnauthorizedFirstApiCall)
                {
                    UnauthorizedFirstApiCall = false;
                    return Json(HttpStatusCode.Unauthorized,
                        "{\"error\":\"token_expired\"}");
                }

                if (request.Method == HttpMethod.Post
                    && uri.AbsolutePath
                        == "/api/v1.0/documentsubmissions")
                    return await Submit(body, cancellationToken);
                if (request.Method == HttpMethod.Get
                    && uri.AbsolutePath.StartsWith(
                        "/api/v1.0/documents/", StringComparison.Ordinal)
                    && uri.AbsolutePath.EndsWith(
                        "/details", StringComparison.Ordinal))
                    return Details(uri);
                if (request.Method == HttpMethod.Put
                    && uri.AbsolutePath.StartsWith(
                        "/api/v1.0/documents/state/",
                        StringComparison.Ordinal))
                    return ChangeState(uri, body);
                return Json(HttpStatusCode.NotFound,
                    "{\"error\":\"unknown_path\"}");
            }

            private async Task<HttpResponseMessage> Submit(
                string body, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref SubmissionCalls);
                LastSubmitBody = body;
                if (FailSubmitWithNetworkError)
                    throw new HttpRequestException(
                        "MOCK: انقطاع شبكة بعد وصول الطلب.");
                if (SubmitDelay > TimeSpan.Zero)
                    await Task.Delay(SubmitDelay, cancellationToken);

                using var doc = JsonDocument.Parse(body);
                var accepted = new List<string>();
                var rejected = new List<string>();
                lock (_gate)
                {
                    foreach (var item in doc.RootElement
                        .GetProperty("documents").EnumerateArray())
                    {
                        var internalId = item
                            .GetProperty("internalID").GetString()!;
                        var hasSignature = item.TryGetProperty(
                                "signatures", out var signatures)
                            && signatures.ValueKind
                                == JsonValueKind.Array
                            && signatures.GetArrayLength() > 0;
                        string? error = null;
                        if (!hasSignature)
                            error = "MissingSignature";
                        else if (_storedInternalIds.Contains(internalId))
                            error = "DuplicateInternalId";
                        else if (RejectInternalIds.Contains(internalId))
                            error = "MockRejected";
                        else if (item.GetProperty("documentType")
                                     .GetString() == "C"
                                 && (!item.TryGetProperty(
                                         "references", out var refs)
                                     || refs.GetArrayLength() == 0
                                     || !StoredByUuid.ContainsKey(
                                         refs[0].GetString()!)))
                            error = "UnknownReference";

                        if (error != null)
                        {
                            rejected.Add(
                                "{\"internalId\":\"" + internalId
                                + "\",\"error\":{\"code\":\"" + error
                                + "\",\"message\":\"MOCK " + error
                                + "\",\"details\":[]}}");
                            continue;
                        }
                        var uuid = "MOCKUUID-" + internalId;
                        _storedInternalIds.Add(internalId);
                        StoredByUuid[uuid] = (
                            internalId,
                            InvalidInternalIds.Contains(internalId)
                                ? "invalid" : "valid",
                            item.GetRawText());
                        accepted.Add(
                            "{\"uuid\":\"" + uuid
                            + "\",\"longId\":\"MOCKLONG-" + internalId
                            + "\",\"internalId\":\"" + internalId
                            + "\"}");
                    }
                }
                return Json(HttpStatusCode.OK,
                    "{\"submissionUUID\":\"MOCKSUB-"
                    + SubmissionCalls
                    + "\",\"acceptedDocuments\":["
                    + string.Join(",", accepted)
                    + "],\"rejectedDocuments\":["
                    + string.Join(",", rejected) + "]}");
            }

            private HttpResponseMessage Details(Uri uri)
            {
                Interlocked.Increment(ref StatusCalls);
                var uuid = Uri.UnescapeDataString(
                    uri.AbsolutePath.Split('/')[4]);
                lock (_gate)
                {
                    if (!StoredByUuid.TryGetValue(uuid, out var stored))
                        return Json(HttpStatusCode.NotFound,
                            "{\"error\":\"unknown_uuid\"}");
                    return Json(HttpStatusCode.OK,
                        "{\"status\":\"" + stored.Status
                        + "\",\"validationResults\":{\"status\":\""
                        + (stored.Status == "valid"
                            ? "Valid" : "Invalid")
                        + "\"}}");
                }
            }

            private HttpResponseMessage ChangeState(Uri uri, string body)
            {
                Interlocked.Increment(ref StateCalls);
                LastStateBody = body;
                var uuid = Uri.UnescapeDataString(
                    uri.AbsolutePath.Split('/')[5]);
                using var doc = JsonDocument.Parse(body);
                var status = doc.RootElement
                    .GetProperty("status").GetString()!;
                lock (_gate)
                {
                    if (!StoredByUuid.TryGetValue(uuid, out var stored))
                        return Json(HttpStatusCode.NotFound,
                            "{\"error\":\"unknown_uuid\"}");
                    StoredByUuid[uuid] =
                        (stored.InternalId, status, stored.Json);
                }
                return Json(HttpStatusCode.OK, "{}");
            }

            private static HttpResponseMessage Json(
                HttpStatusCode status, string body) =>
                new HttpResponseMessage(status)
                {
                    Content = new StringContent(
                        body, Encoding.UTF8, "application/json")
                };
        }

        private sealed class MockSigner : IDisposable
        {
            private readonly RSA _rsa = RSA.Create(2048);
            private readonly X509Certificate2 _certificate;
            private readonly EtaX509KeySource _keySource;
            public EtaCadesBesSigner Signer { get; }

            public MockSigner()
            {
                var request = new CertificateRequest(
                    "CN=MOCK ETA TEST ONLY - NOT AN ETA SEAL",
                    _rsa, HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1);
                var now = DateTimeOffset.UtcNow;
                _certificate = request.CreateSelfSigned(
                    now.AddMinutes(-5), now.AddDays(1));
                _keySource = new EtaX509KeySource(_certificate);
                Signer = new EtaCadesBesSigner(_keySource);
            }

            public void Dispose()
            {
                _keySource.Dispose();
                _certificate.Dispose();
                _rsa.Dispose();
            }
        }

        private static string InvoiceJson(
            string internalId = "INV-MOCK-1", decimal total = 114.00m) =>
            "{\"issuer\":{\"type\":\"B\",\"id\":\"123456789\","
            + "\"name\":\"مكتب اختبار\"},"
            + "\"receiver\":{\"type\":\"B\",\"id\":\"987654321\","
            + "\"name\":\"عميل اختبار\"},"
            + "\"documentType\":\"I\",\"documentTypeVersion\":\"1.0\","
            + "\"dateTimeIssued\":\"2027-01-05T10:00:00Z\","
            + "\"internalID\":\"" + internalId + "\","
            + "\"invoiceLines\":[{\"description\":\"خدمة\","
            + "\"itemCode\":\"EG-TEST\",\"quantity\":1.0,"
            + "\"salesTotal\":100.00,\"total\":"
            + total.ToString("0.00", CultureInfo.InvariantCulture)
            + "}],\"totalAmount\":"
            + total.ToString("0.00", CultureInfo.InvariantCulture)
            + "}";

        private sealed class Rig : IDisposable
        {
            public MockEtaServer Server = new MockEtaServer();
            public MockSigner MockSigner = new MockSigner();
            public EtaDocumentLifecycleService Lifecycle =
                new EtaDocumentLifecycleService();
            public EtaSubmissionLedger Ledger =
                new EtaSubmissionLedger();
            public EtaSubmissionService Service;
            public EtaHttpGateway Gateway;

            public Rig()
            {
                Service = new EtaSubmissionService(Lifecycle, Ledger);
                Gateway = new EtaHttpGateway(
                    new EtaGatewayConfig(
                        EtaEnvironment.PreProduction,
                        "mock-client-id", "mock-client-secret"),
                    new HttpClient(Server));
            }

            public EtaDocument Draft(
                string internalId = "INV-MOCK-1",
                string? json = null,
                EtaDocumentKind kind = EtaDocumentKind.Invoice,
                decimal total = 114.00m) =>
                Lifecycle.CreateDraft(
                    internalId, kind, total,
                    EtaCanonicalSerializer.CanonicalHashHex(
                        json ?? InvoiceJson(internalId, total)));

            public void Dispose() => MockSigner.Dispose();
        }

        [Fact]
        public async Task Submit_StatusValid_TokenCached_NoDuplicate()
        {
            using var rig = new Rig();
            var document = rig.Draft();
            var json = InvoiceJson();

            var first = await rig.Service.SignAndSubmitAsync(
                document, json, rig.MockSigner.Signer, rig.Gateway);
            Assert.True(first.Success, first.ErrorMessage);
            Assert.False(first.IsSimulation);
            Assert.Equal("MOCKUUID-INV-MOCK-1", first.EtaUuid);
            Assert.Equal(EtaDocumentStatus.Submitted, document.Status);
            Assert.Contains("grant_type=client_credentials",
                rig.Server.LastTokenForm);
            Assert.Contains("scope=InvoicingAPI",
                rig.Server.LastTokenForm);
            Assert.Contains("client_id=mock-client-id",
                rig.Server.LastTokenForm);
            Assert.Contains("\"documents\"", rig.Server.LastSubmitBody);
            Assert.Contains("\"signatures\"", rig.Server.LastSubmitBody);
            Assert.Contains("\"signatureType\":\"I\"",
                rig.Server.LastSubmitBody);

            // إعادة بعد «إعادة تشغيل»: مستند جديد بنفس الحمولة
            // وسجل الإيصالات نفسه يرجع بمعرّف التحقق بلا نداء.
            var restarted = rig.Draft();
            Assert.True(rig.Lifecycle.MarkSigned(
                restarted, "mock-restart").Success);
            var replay = await rig.Service.SignAndSubmitAsync(
                restarted, json, rig.MockSigner.Signer, rig.Gateway);
            Assert.True(replay.Success, replay.ErrorMessage);
            Assert.True(replay.IsReplay);
            Assert.Equal(first.EtaUuid, replay.EtaUuid);
            Assert.Equal(1, rig.Server.SubmissionCalls);

            var status = await rig.Service.RefreshStatusAsync(
                document, rig.Gateway);
            Assert.True(status.Success, status.ErrorMessage);
            Assert.Equal(EtaDocumentStatus.Accepted, document.Status);
            Assert.Equal(1, rig.Server.TokenCalls);
            Assert.Equal(1, rig.Server.SubmissionCalls);
            Assert.Single(rig.Server.StoredByUuid);

            var receipt = rig.Ledger.Find(
                EtaSubmissionLedger.DeriveKey(
                    document.InternalId, document.PayloadHash));
            Assert.Equal(
                EtaSubmissionReceiptStatus.Accepted, receipt!.Status);
            Assert.Equal(first.EtaUuid, receipt.EtaUuid);
        }

        [Fact]
        public async Task SubmissionRejection_AndInvalidAfterSubmit()
        {
            using var rig = new Rig();
            rig.Server.RejectInternalIds.Add("INV-MOCK-REJ");
            var rejectedDoc = rig.Draft("INV-MOCK-REJ");
            var rejected = await rig.Service.SignAndSubmitAsync(
                rejectedDoc, InvoiceJson("INV-MOCK-REJ"),
                rig.MockSigner.Signer, rig.Gateway);
            Assert.False(rejected.Success);
            Assert.Equal(
                "eta.rejected_by_authority", rejected.ErrorCode);
            Assert.Contains("MockRejected", rejected.ErrorMessage);
            Assert.Equal(
                EtaDocumentStatus.Rejected, rejectedDoc.Status);

            var blind = await rig.Service.SignAndSubmitAsync(
                rejectedDoc, InvoiceJson("INV-MOCK-REJ"),
                rig.MockSigner.Signer, rig.Gateway);
            Assert.Equal("eta.rejected_needs_reopen", blind.ErrorCode);
            Assert.Equal(1, rig.Server.SubmissionCalls);

            // قبول للتحقق ثم invalid عند الاستعلام: رفض نهائي
            // على المستند والإيصال مع بقاء المعرّف.
            rig.Server.InvalidInternalIds.Add("INV-MOCK-INV");
            var invalidDoc = rig.Draft("INV-MOCK-INV");
            var submitted = await rig.Service.SignAndSubmitAsync(
                invalidDoc, InvoiceJson("INV-MOCK-INV"),
                rig.MockSigner.Signer, rig.Gateway);
            Assert.True(submitted.Success, submitted.ErrorMessage);
            var status = await rig.Service.RefreshStatusAsync(
                invalidDoc, rig.Gateway);
            Assert.False(status.Success);
            Assert.Equal("eta.invalid_or_rejected", status.ErrorCode);
            Assert.Equal(EtaDocumentStatus.Rejected, invalidDoc.Status);
            var receipt = rig.Ledger.Find(
                EtaSubmissionLedger.DeriveKey(
                    invalidDoc.InternalId, invalidDoc.PayloadHash));
            Assert.Equal(
                EtaSubmissionReceiptStatus.Rejected, receipt!.Status);
            Assert.Equal(submitted.EtaUuid, receipt.EtaUuid);
        }

        [Fact]
        public async Task CreditNote_ReferencesOriginal_SubmitsOnce()
        {
            using var rig = new Rig();
            var original = rig.Draft();
            var submitted = await rig.Service.SignAndSubmitAsync(
                original, InvoiceJson(),
                rig.MockSigner.Signer, rig.Gateway);
            Assert.True(submitted.Success, submitted.ErrorMessage);
            await rig.Service.RefreshStatusAsync(original, rig.Gateway);
            Assert.Equal(EtaDocumentStatus.Accepted, original.Status);

            var creditJson = EtaSubmissionService.BuildCreditNoteJson(
                InvoiceJson(), original.EtaUuid!, "CN-MOCK-1",
                new DateTimeOffset(2027, 1, 6, 10, 0, 0, TimeSpan.Zero));
            var credit = rig.Draft(
                "CN-MOCK-1", creditJson, EtaDocumentKind.CreditNote);
            var registry = new EtaCreditNoteRegistry();
            Assert.True(registry.Register(original, credit).Success);
            Assert.Equal(0m, registry.RemainingCredit(original));

            var result = await rig.Service.SignAndSubmitAsync(
                credit, creditJson, rig.MockSigner.Signer, rig.Gateway);
            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(2, rig.Server.SubmissionCalls);
            var storedCredit =
                rig.Server.StoredByUuid[result.EtaUuid!].Json;
            Assert.Contains("\"documentType\":\"C\"", storedCredit);
            Assert.Contains(
                "\"references\":[\"" + original.EtaUuid + "\"]",
                storedCredit);
            Assert.Contains("\"signatures\"", storedCredit);

            var replay = await rig.Service.SignAndSubmitAsync(
                credit, creditJson, rig.MockSigner.Signer, rig.Gateway);
            Assert.True(replay.IsReplay);
            Assert.Equal(2, rig.Server.SubmissionCalls);
            Assert.Equal(2, rig.Server.StoredByUuid.Count);
        }

        [Fact]
        public async Task CancelAndReject_PutStateWithReason()
        {
            using var rig = new Rig();
            var toCancel = rig.Draft("INV-MOCK-CXL");
            await rig.Service.SignAndSubmitAsync(
                toCancel, InvoiceJson("INV-MOCK-CXL"),
                rig.MockSigner.Signer, rig.Gateway);
            var cancelled = await rig.Service.CancelOrRejectAsync(
                toCancel, rig.Gateway, cancel: true, "سبب إلغاء وهمي");
            Assert.True(cancelled.Success, cancelled.ErrorMessage);
            Assert.Contains("\"status\":\"cancelled\"",
                rig.Server.LastStateBody);
            using (var stateDoc = JsonDocument.Parse(
                rig.Server.LastStateBody))
                Assert.Equal("سبب إلغاء وهمي", stateDoc.RootElement
                    .GetProperty("reason").GetString());
            var status = await rig.Gateway.GetDocumentStatusAsync(
                toCancel.EtaUuid!);
            Assert.Equal(EtaRemoteStatus.Cancelled, status.Status);

            var toReject = rig.Draft("INV-MOCK-RJT");
            await rig.Service.SignAndSubmitAsync(
                toReject, InvoiceJson("INV-MOCK-RJT"),
                rig.MockSigner.Signer, rig.Gateway);
            var rejected = await rig.Service.CancelOrRejectAsync(
                toReject, rig.Gateway, cancel: false, "سبب رفض وهمي");
            Assert.True(rejected.Success, rejected.ErrorMessage);
            Assert.Contains("\"status\":\"rejected\"",
                rig.Server.LastStateBody);
            Assert.Equal(2, rig.Server.StateCalls);
        }

        [Fact]
        public async Task Unauthorized_RefreshesTokenOnce_StoresOnce()
        {
            using var rig = new Rig();
            rig.Server.UnauthorizedFirstApiCall = true;
            var document = rig.Draft();
            var result = await rig.Service.SignAndSubmitAsync(
                document, InvoiceJson(),
                rig.MockSigner.Signer, rig.Gateway);
            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(2, rig.Server.TokenCalls);
            Assert.Equal(1, rig.Server.SubmissionCalls);
            Assert.Single(rig.Server.StoredByUuid);
        }

        [Fact]
        public async Task NetworkFailure_BlocksBlindResubmit()
        {
            using var rig = new Rig();
            rig.Server.FailSubmitWithNetworkError = true;
            var document = rig.Draft();
            var first = await rig.Service.SignAndSubmitAsync(
                document, InvoiceJson(),
                rig.MockSigner.Signer, rig.Gateway);
            Assert.False(first.Success);
            Assert.Equal(
                "eta.gateway_failed_outcome_unknown", first.ErrorCode);
            Assert.Equal(EtaDocumentStatus.Signed, document.Status);

            rig.Server.FailSubmitWithNetworkError = false;
            var retry = await rig.Service.SignAndSubmitAsync(
                document, InvoiceJson(),
                rig.MockSigner.Signer, rig.Gateway);
            Assert.False(retry.Success);
            Assert.True(retry.IsReplay);
            Assert.Equal("eta.outcome_unknown", retry.ErrorCode);
            Assert.Equal(1, rig.Server.SubmissionCalls);
        }

        [Fact]
        public async Task ConcurrentSubmit_ExactlyOneReachesServer()
        {
            using var rig = new Rig();
            rig.Server.SubmitDelay = TimeSpan.FromMilliseconds(300);
            var document = rig.Draft();
            var json = InvoiceJson();

            var results = await Task.WhenAll(
                rig.Service.SignAndSubmitAsync(
                    document, json, rig.MockSigner.Signer, rig.Gateway),
                rig.Service.SignAndSubmitAsync(
                    document, json, rig.MockSigner.Signer, rig.Gateway));

            Assert.Equal(1, rig.Server.SubmissionCalls);
            Assert.Single(rig.Server.StoredByUuid);
            var successes = 0;
            foreach (var result in results)
                if (result.Success) successes++;
            Assert.Equal(1, successes);
        }

        [Fact]
        public async Task SimulationSigner_NeverReachesHttpGateway()
        {
            using var rig = new Rig();
            using var simulationSigner = new EtaSimulationSigner();
            var document = rig.Draft();
            var result = await rig.Service.SignAndSubmitAsync(
                document, InvoiceJson(), simulationSigner, rig.Gateway);
            Assert.False(result.Success);
            Assert.Equal(
                "eta.simulation_signer_to_real_gateway",
                result.ErrorCode);
            Assert.Equal(0, rig.Server.TotalRequests);
        }
    }
}
