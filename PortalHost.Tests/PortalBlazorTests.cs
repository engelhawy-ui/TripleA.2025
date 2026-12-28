// مسار Blazor للبوابة: اختبارات الأساس والشاشة الجديدة
// على المضيف التجريبي نفسه (بيانات وهمية وLoopback فقط):
// صفحة عربية RTL، أصول إطار Blazor، بقاء API كما هو،
// وجسر الشاشة عبر PortalApiService بعزل عميلين كامل.
using System.Net;
using System.Text;
using System.Text.Json;
using SimpleAccountingAppNew.Services.Plan4.Portal;
using TripleA.PortalHost.Blazor;

namespace TripleA.PortalHost.Tests
{
    public class PortalBlazorTests
        : IClassFixture<PortalHostFixture>
    {
        private readonly PortalHostFixture _fixture;

        public PortalBlazorTests(PortalHostFixture fixture) =>
            _fixture = fixture;

        [Fact]
        public async Task Root_ServesArabicRtlClientFileScreen()
        {
            using HttpResponseMessage response =
                await _fixture.Http.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.StartsWith(
                "text/html",
                response.Content.Headers.ContentType?.MediaType
                    ?? string.Empty);
            string html = await response.Content
                .ReadAsStringAsync();
            Assert.Contains("lang=\"ar\"", html);
            Assert.Contains("dir=\"rtl\"", html);
            Assert.Contains("بوابة TRIPLE.A", html);
            Assert.Contains("ملف العميل", html);
            Assert.Contains("رمز الجلسة", html);
            // ترويسات أمان الواجهة على كل رد.
            Assert.True(response.Headers.Contains(
                "X-Content-Type-Options"));
            Assert.True(response.Headers.Contains(
                "X-Frame-Options"));
        }

        [Fact]
        public async Task BlazorFrameworkScript_IsServed()
        {
            using HttpResponseMessage response =
                await _fixture.Http.GetAsync(
                    "/_framework/blazor.web.js");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            string js = await response.Content
                .ReadAsStringAsync();
            Assert.True(js.Length > 1000);
        }

        [Fact]
        public async Task ApiAndHealth_StillDelegatedUnchanged()
        {
            using HttpResponseMessage health =
                await _fixture.Http.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            Assert.Contains(
                "\"ok\"",
                await health.Content.ReadAsStringAsync());

            // بلا رمز: API يرفض كما كان قبل Blazor.
            using HttpResponseMessage denied =
                await _fixture.Http.GetAsync(
                    "/api/v1/clients/101/home");
            Assert.Equal(
                HttpStatusCode.Unauthorized, denied.StatusCode);
        }

        [Fact]
        public async Task WebSession_OwnFileVisible_OtherClientHidden()
        {
            string office = await OfficeTokenAsync();
            string client = await IssueTokenAsync(
                office, PortalDemoSeeder.Client101Principal,
                "Client");

            PortalClientFileView own = await _fixture.Host
                .WebSession.GetClientFileAsync(client, "101");
            Assert.True(own.Home.Success);
            Assert.Equal("101", own.Home.Value!.ClientId);
            Assert.NotNull(own.Statement);
            Assert.True(own.Statement!.Success);
            Assert.Equal(2, own.Statement.Value!.TotalCount);

            // عميل آخر: NotFound من الخدمة نفسها، لا تسريب
            // ولا كشف وجود، كما في API حرفيًا.
            PortalClientFileView other = await _fixture.Host
                .WebSession.GetClientFileAsync(client, "102");
            Assert.False(other.Home.Success);
            Assert.Equal(
                PortalErrorCode.NotFound, other.Home.ErrorCode);
            Assert.Null(other.Statement);

            // رمز غير صالح: Unauthorized بلا أي بيانات.
            PortalClientFileView bad = await _fixture.Host
                .WebSession.GetClientFileAsync(
                    "not-a-real-token", "101");
            Assert.False(bad.Home.Success);
            Assert.Equal(
                PortalErrorCode.Unauthorized, bad.Home.ErrorCode);
        }

        // ---------- أدوات دخول (نفس تدفق API القائم) ----------

        private async Task<string> OfficeTokenAsync()
        {
            string body = await PostJsonAsync(
                null, "/api/v1/auth/login",
                "{\"username\":\""
                + PortalDemoSeeder.OfficeUsername
                + "\",\"password\":\""
                + PortalDemoSeeder.OfficePassword + "\"}",
                HttpStatusCode.OK);
            return JsonText(body, "token")
                ?? throw new InvalidOperationException(body);
        }

        private async Task<string> IssueTokenAsync(
            string officeToken, string principalId, string kind)
        {
            string body = await PostJsonAsync(
                officeToken, "/api/v1/auth/tokens",
                "{\"principalId\":\"" + principalId
                + "\",\"kind\":\"" + kind + "\"}",
                HttpStatusCode.Created);
            return JsonText(body, "token")
                ?? throw new InvalidOperationException(body);
        }

        private async Task<string> PostJsonAsync(
            string? token, string path, string json,
            HttpStatusCode expected)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post, path)
            {
                Content = new StringContent(
                    json, Encoding.UTF8, "application/json")
            };
            if (token != null)
                request.Headers.Authorization =
                    new System.Net.Http.Headers
                        .AuthenticationHeaderValue(
                            "Bearer", token);
            using HttpResponseMessage response =
                await _fixture.Http.SendAsync(request);
            string body = await response.Content
                .ReadAsStringAsync();
            Assert.Equal(expected, response.StatusCode);
            return body;
        }

        private static string? JsonText(string json, string name)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(
                    name, out JsonElement value)
                && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
    }
}
