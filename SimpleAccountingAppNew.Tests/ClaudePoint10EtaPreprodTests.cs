using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Eta;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// نقطة 10 (مراجعة Claude): خدمة/زر ETA preprod منفصلة
    /// بصلاحية مستقلة، مقفلة افتراضيًا، وإنتاج مقفل بنيويًا
    /// (لا حقل بيئة أصلًا). كل الشبكة fake handler محلي:
    /// لا إرسال فعلي، ولا أسرار حقيقية، وأي بوابة مغلقة =
    /// صفر نداءات شبكة.
    /// </summary>
    public class ClaudePoint10EtaPreprodTests
    {
        private sealed class FakeEtaHandler : HttpMessageHandler
        {
            public int Calls;
            public int SubmitCalls;
            public readonly List<string> Hosts = new();
            public bool RejectDocument;

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                Calls++;
                Hosts.Add(request.RequestUri!.Host);
                if (request.Content != null)
                    await request.Content.ReadAsStringAsync(
                        cancellationToken);
                if (request.RequestUri.Host
                    == "id.preprod.eta.gov.eg")
                    return Json(
                        "{\"access_token\":\"fake-token\","
                        + "\"token_type\":\"Bearer\",\"expires_in\":3600}");
                if (request.Method == HttpMethod.Post)
                {
                    SubmitCalls++;
                    return Json(RejectDocument
                        ? "{\"submissionUUID\":\"FAKESUB\","
                          + "\"acceptedDocuments\":[],"
                          + "\"rejectedDocuments\":[{"
                          + "\"internalId\":\"INV-PRE-1\","
                          + "\"error\":{\"code\":\"BadStructure\","
                          + "\"message\":\"fake reject\"}}]}"
                        : "{\"submissionUUID\":\"FAKESUB\","
                          + "\"acceptedDocuments\":[{"
                          + "\"uuid\":\"FAKEUUID26CHARS000000001\","
                          + "\"longId\":\"FAKELONG\","
                          + "\"internalId\":\"INV-PRE-1\"}],"
                          + "\"rejectedDocuments\":[]}",
                        HttpStatusCode.Accepted);
                }
                return Json(
                    "{\"uuid\":\"FAKEUUID26CHARS000000001\","
                    + "\"internalId\":\"INV-PRE-1\","
                    + "\"longId\":\"FAKELONG\",\"typeName\":\"i\","
                    + "\"status\":\"valid\","
                    + "\"validationResults\":{\"status\":\"Valid\"}}");
            }

            private static HttpResponseMessage Json(
                string body,
                HttpStatusCode status = HttpStatusCode.OK) =>
                new(status)
                {
                    Content = new StringContent(
                        body, Encoding.UTF8, "application/json")
                };
        }

        private sealed class FakeSigner : IEtaSigner
        {
            private readonly bool _simulation;
            public FakeSigner(bool simulation = false) =>
                _simulation = simulation;
            public bool IsSimulation => _simulation;
            public string Reference => "fake-eseal-for-tests";
            public EtaSignatureResult Sign(string documentJson) =>
                new(Convert.ToBase64String(
                        Encoding.UTF8.GetBytes("fake-cades")),
                    Reference, _simulation,
                    EtaOfficialCanonicalSerializer.HashHex(documentJson),
                    DateTimeOffset.UtcNow);
        }

        private const string Payload =
            "{\"issuer\":{\"type\":\"B\",\"id\":\"123456789\","
            + "\"name\":\"مكتب اختبار\"},"
            + "\"receiver\":{\"type\":\"B\",\"id\":\"987654321\","
            + "\"name\":\"عميل اختبار\"},"
            + "\"documentType\":\"I\",\"documentTypeVersion\":\"1.0\","
            + "\"dateTimeIssued\":\"2027-01-05T10:00:00Z\","
            + "\"internalID\":\"INV-PRE-1\","
            + "\"invoiceLines\":[{\"description\":\"خدمة\","
            + "\"itemCode\":\"EG-TEST\",\"quantity\":1.0,"
            + "\"salesTotal\":100.00,\"total\":114.00}],"
            + "\"totalAmount\":114.00}";

        private static EtaPreprodConfig ReadyConfig() => new(
            Enabled: true,
            ClientId: "fake-preprod-client",
            ClientSecretProvider: () => "fake-secret-for-tests",
            CertificateThumbprint: "ABCDEF0123456789");

        private static EtaPreprodSubmissionService Service(
            FakeEtaHandler handler,
            EtaPreprodConfig? config = null,
            bool simulationSigner = false) =>
            new(config ?? ReadyConfig(),
                httpClientFactory: () => new HttpClient(handler),
                signerFactory: () => new FakeSigner(simulationSigner),
                store: new EtaInMemorySubmissionStore());

        [Fact]
        public void Permission_AdminManagerOnly()
        {
            Assert.True(PermissionService.Can(
                UserRole.Admin, AppPermission.SubmitEtaPreProduction));
            Assert.True(PermissionService.Can(
                UserRole.Manager, AppPermission.SubmitEtaPreProduction));
            foreach (UserRole role in new[]
                     {
                         UserRole.Accountant, UserRole.Employee,
                         UserRole.Viewer, UserRole.BoardMember
                     })
                Assert.False(PermissionService.Can(
                    role, AppPermission.SubmitEtaPreProduction));
            Assert.False(PermissionService.Can(
                null, AppPermission.SubmitEtaPreProduction));
            Assert.Contains(
                "ما قبل الإنتاج",
                PermissionService.PermissionDisplayName(
                    AppPermission.SubmitEtaPreProduction));
        }

        [Fact]
        public async Task DefaultConfig_Locked_ZeroNetwork_ArabicError()
        {
            var handler = new FakeEtaHandler();
            var config = EtaPreprodConfig.FromEnvironment(
                _ => null);
            Assert.False(config.Enabled);
            Assert.False(config.IsReady);
            Assert.Contains("مقفل", config.StatusText);
            var service = Service(handler, config);
            var ex = await Assert.ThrowsAsync<EtaPreprodException>(
                () => service.SubmitAsync(
                    UserRole.Admin, Payload, confirmedPreprod: true));
            Assert.Equal("eta.preprod_not_ready", ex.Code);
            Assert.Contains("غير جاهز", ex.Message);
            Assert.Equal(0, handler.Calls);
        }

        [Fact]
        public async Task Gates_NoPermissionNoConfirmSimulation_ZeroNetwork()
        {
            var handler = new FakeEtaHandler();
            var service = Service(handler);
            var denied = await Assert.ThrowsAsync<EtaPreprodException>(
                () => service.SubmitAsync(
                    UserRole.Accountant, Payload,
                    confirmedPreprod: true));
            Assert.Equal("eta.preprod_permission_denied", denied.Code);
            var unconfirmed =
                await Assert.ThrowsAsync<EtaPreprodException>(
                    () => service.SubmitAsync(
                        UserRole.Manager, Payload,
                        confirmedPreprod: false));
            Assert.Equal(
                "eta.preprod_not_confirmed", unconfirmed.Code);

            var simulationService = Service(
                handler, simulationSigner: true);
            var simulation =
                await Assert.ThrowsAsync<EtaPreprodException>(
                    () => simulationService.SubmitAsync(
                        UserRole.Admin, Payload,
                        confirmedPreprod: true));
            Assert.Contains("محاكاة", simulation.Message);
            Assert.Equal(0, handler.Calls);
        }

        [Fact]
        public async Task PayloadGuards_InvalidSignedNoInternalId_ZeroNetwork()
        {
            var handler = new FakeEtaHandler();
            var service = Service(handler);
            foreach (string bad in new[]
                     {
                         "",
                         "not json",
                         "{\"documentType\":\"I\"}",
                         "{\"internalID\":\"X\",\"signatures\":[]}"
                     })
            {
                await Assert.ThrowsAsync<EtaPreprodException>(
                    () => service.SubmitAsync(
                        UserRole.Admin, bad, confirmedPreprod: true));
            }
            Assert.Equal(0, handler.Calls);
        }

        [Fact]
        public async Task Ready_Manager_SubmitsToPreprodOnly_AndReplays()
        {
            var handler = new FakeEtaHandler();
            var service = Service(handler);
            Assert.Equal(
                EtaEnvironment.PreProduction, service.Environment);

            EtaPreprodSubmitOutcome outcome =
                await service.SubmitAsync(
                    UserRole.Manager, Payload, confirmedPreprod: true);
            Assert.True(outcome.AcceptedForValidation);
            Assert.False(outcome.IsReplay);
            Assert.Equal(
                "FAKEUUID26CHARS000000001", outcome.EtaUuid);
            Assert.Contains("ما قبل الإنتاج فقط", outcome.ArabicSummary);
            Assert.Contains("لا صحة نهائية", outcome.ArabicSummary);
            Assert.All(handler.Hosts, host =>
                Assert.Contains("preprod", host));
            Assert.DoesNotContain(
                "fake-secret-for-tests", outcome.ArabicSummary);

            // نفس المستند والحمولة: نتيجة محفوظة بلا إرسال مكرر
            int submits = handler.SubmitCalls;
            EtaPreprodSubmitOutcome replay =
                await service.SubmitAsync(
                    UserRole.Manager, Payload, confirmedPreprod: true);
            Assert.True(replay.IsReplay);
            Assert.Equal(submits, handler.SubmitCalls);
        }

        [Fact]
        public async Task RejectedDocument_ArabicSummary_ProductionUntouched()
        {
            var handler = new FakeEtaHandler
            {
                RejectDocument = true
            };
            var service = Service(handler);
            EtaPreprodSubmitOutcome outcome =
                await service.SubmitAsync(
                    UserRole.Admin, Payload, confirmedPreprod: true);
            Assert.False(outcome.AcceptedForValidation);
            Assert.Contains("رفضته المنظومة", outcome.ArabicSummary);
            Assert.Contains("الإنتاج لم يُمس", outcome.ArabicSummary);
            Assert.All(handler.Hosts, host =>
                Assert.Contains("preprod", host));
        }

        [Fact]
        public async Task StatusQuery_PermissionGated_PreprodOnly()
        {
            var handler = new FakeEtaHandler();
            var service = Service(handler);
            await Assert.ThrowsAsync<EtaPreprodException>(
                () => service.GetDocumentStatusAsync(
                    UserRole.Viewer, "FAKEUUID26CHARS000000001"));
            Assert.Equal(0, handler.Calls);

            EtaActualDocumentStatus status =
                await service.GetDocumentStatusAsync(
                    UserRole.Manager, "FAKEUUID26CHARS000000001");
            Assert.Equal(EtaRemoteStatus.Valid, status.Status);
            Assert.All(handler.Hosts, host =>
                Assert.Contains("preprod", host));
        }

        [Fact]
        public void ConfigFromEnvironment_SecretNeverInStatusText()
        {
            var values = new Dictionary<string, string?>
            {
                [EtaPreprodConfig.EnabledVariable] = "1",
                [EtaPreprodConfig.ClientIdVariable] = "fake-id",
                [EtaPreprodConfig.ClientSecretVariable] =
                    "fake-secret-for-tests",
                [EtaPreprodConfig.CertificateThumbprintVariable] =
                    "ABCDEF"
            };
            var config = EtaPreprodConfig.FromEnvironment(
                name => values.TryGetValue(name, out string? v)
                    ? v
                    : null);
            Assert.True(config.IsReady);
            Assert.DoesNotContain(
                "fake-secret-for-tests", config.StatusText);
            Assert.Contains("الإنتاج مقفل", config.StatusText);
        }
    }
}
