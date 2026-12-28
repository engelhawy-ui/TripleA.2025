// خطة 4 — مهمتا 76 و77: اختبارات مضيف بوابة API المنفصل
// القابل للتشغيل محليًا. كل اختبار HTTP على مستمع Loopback
// فعلي وقاعدة SQLite تجريبية ببيانات وهمية (عميلان واتحاد)،
// بلا شبكة خارجية وبلا بيانات حقيقية وبلا نشر.
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TripleA.PortalHost;

namespace TripleA.PortalHost.Tests
{
    /// <summary>مضيف تجريبي واحد مشترك لاختبارات HTTP.</summary>
    public sealed class PortalHostFixture : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-portal-host-tests-"
            + Guid.NewGuid().ToString("N"));
        private readonly PortalHostInstance _host;

        public PortalHostFixture()
        {
            Directory.CreateDirectory(_dir);
            int port = FreePort();
            var options = new PortalHostOptions(
                Path.Combine(_dir, "demo.db"),
                "demo-office", 1,
                Path.Combine(_dir, "docs"),
                "127.0.0.1", port,
                Demo: true, AllowNonLoopback: false);
            _host = PortalHostRunner.Create(options);
            _host.Start();
            BaseUrl = _host.BaseUrl;
            Http = new HttpClient
            {
                BaseAddress = new Uri(BaseUrl),
                Timeout = TimeSpan.FromSeconds(30)
            };
        }

        public string BaseUrl { get; }
        public HttpClient Http { get; }
        /// <summary>المضيف نفسه لاختبارات جسر Blazor.</summary>
        public PortalHostInstance Host => _host;

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        public void Dispose()
        {
            Http.Dispose();
            _host.Dispose();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }
    }

    public class PortalHostTests
        : IClassFixture<PortalHostFixture>
    {
        private readonly PortalHostFixture _fixture;

        public PortalHostTests(PortalHostFixture fixture) =>
            _fixture = fixture;

        // ---------- خيارات وحدود تشغيل ----------

        [Fact]
        public void Options_RejectUnsafeShapes()
        {
            Assert.False(PortalHostOptionsParser.TryParse(
                new[] { "--bind", "0.0.0.0", "--demo" },
                out _, out string demoError));
            Assert.Contains("Loopback", demoError);

            Assert.False(PortalHostOptionsParser.TryParse(
                new[]
                {
                    "--tenant", "t",
                    "--bind", "0.0.0.0"
                },
                out _, out string bindError));
            Assert.Contains("allow-non-loopback", bindError);

            Assert.False(PortalHostOptionsParser.TryParse(
                Array.Empty<string>(), out _, out string tenantError));
            Assert.Contains("--tenant", tenantError);

            Assert.False(PortalHostOptionsParser.TryParse(
                new[] { "--db", "x.db", "--tenant", "t" },
                out _, out string dbError));
            Assert.Contains("PostgreSQL", dbError);

            Assert.True(PortalHostOptionsParser.TryParse(
                new[] { "--demo", "--port", "18081" },
                out PortalHostOptions demo, out _));
            Assert.True(demo.Demo);
            Assert.True(demo.IsLoopbackBind);
        }

        [Fact]
        public void Demo_RefusesExistingDatabaseFile()
        {
            string dir = NewTempDir();
            try
            {
                string db = Path.Combine(dir, "existing.db");
                File.WriteAllText(db, "not-a-demo-database");
                var options = Options(dir, db, demo: true);
                InvalidOperationException ex =
                    Assert.Throws<InvalidOperationException>(
                        () => PortalHostRunner.Create(options));
                Assert.Contains("موجود", ex.Message);
                // الملف القائم لم يُمس.
                Assert.Equal(
                    "not-a-demo-database", File.ReadAllText(db));
            }
            finally { DeleteDir(dir); }
        }

        [Fact]
        public void NonDemo_RequiresPostgresConnectionSecret()
        {
            string dir = NewTempDir();
            string? old = Environment.GetEnvironmentVariable(
                "TRIPLEA_PORTAL_POSTGRES_CONNECTION");
            try
            {
                Environment.SetEnvironmentVariable(
                    "TRIPLEA_PORTAL_POSTGRES_CONNECTION", null);
                string missing = Path.Combine(dir, "missing.db");
                InvalidOperationException ex =
                    Assert.Throws<InvalidOperationException>(
                        () => PortalHostRunner.Create(
                            Options(dir, missing, demo: false)));
                Assert.Contains("PostgreSQL", ex.Message);
                Assert.False(File.Exists(missing));
            }
            finally
            {
                Environment.SetEnvironmentVariable(
                    "TRIPLEA_PORTAL_POSTGRES_CONNECTION", old);
                DeleteDir(dir);
            }
        }

        private static PortalHostOptions Options(
            string dir, string db, bool demo) => new(
                db, "demo-office", 1,
                Path.Combine(dir, "docs"),
                "127.0.0.1", 18082, demo, false);

        private static string NewTempDir()
        {
            string dir = Path.Combine(
                Path.GetTempPath(),
                "triplea-portal-host-options-"
                + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void DeleteDir(string dir)
        {
            try { Directory.Delete(dir, recursive: true); }
            catch { }
        }

        // ---------- HTTP: صحة ومصادقة ----------

        [Fact]
        public async Task Health_Ok_AndApiRequiresToken()
        {
            using HttpResponseMessage health =
                await _fixture.Http.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            Assert.Contains(
                "\"ok\"", await health.Content
                    .ReadAsStringAsync());

            using HttpResponseMessage anonymous =
                await _fixture.Http.GetAsync(
                    "/api/v1/clients/101/home");
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                anonymous.StatusCode);
        }

        // ---------- HTTP: تسرب بين عميلين ----------

        [Fact]
        public async Task TwoClients_NeverSeeEachOthersRecords()
        {
            string office = await OfficeTokenAsync();
            string client101 = await IssueTokenAsync(
                office, PortalDemoSeeder.Client101Principal,
                "Client");
            string client102 = await IssueTokenAsync(
                office, PortalDemoSeeder.Client102Principal,
                "Client");

            // كل عميل يرى ملفه هو.
            (HttpStatusCode status, string body) own101 =
                await GetAsync(client101,
                    "/api/v1/clients/101/home");
            Assert.Equal(HttpStatusCode.OK, own101.status);
            Assert.Contains("عميل وهمي أول", own101.body);
            Assert.DoesNotContain("عميل وهمي ثانٍ", own101.body);

            (HttpStatusCode status, string body) own102 =
                await GetAsync(client102,
                    "/api/v1/clients/102/home");
            Assert.Equal(HttpStatusCode.OK, own102.status);
            Assert.Contains("عميل وهمي ثانٍ", own102.body);

            // ملف العميل الآخر غير موجود (لا 403 يكشف وجوده)
            // في الرئيسية والكشف والمستندات والطلبات.
            foreach (string suffix in new[]
                     {
                         "home", "statement", "documents",
                         "requests", "payments"
                     })
            {
                (HttpStatusCode status, string body) cross =
                    await GetAsync(client101,
                        "/api/v1/clients/102/" + suffix);
                Assert.Equal(
                    HttpStatusCode.NotFound, cross.status);
                Assert.DoesNotContain("9999", cross.body);
                Assert.DoesNotContain(
                    "وارد عميل آخر", cross.body);
            }

            // كشف العميل الأول لا يحمل بند الثاني ولا مبلغه.
            (HttpStatusCode status, string body) statement =
                await GetAsync(client101,
                    "/api/v1/clients/101/statement");
            Assert.Equal(HttpStatusCode.OK, statement.status);
            Assert.Contains("مصروف موقع وهمي", statement.body);
            Assert.DoesNotContain("9999", statement.body);
            Assert.DoesNotContain(
                "وارد عميل آخر", statement.body);
        }

        // ---------- HTTP: عدم تكرار ----------

        [Fact]
        public async Task Idempotency_ReplayOnce_ConflictOnChange()
        {
            string office = await OfficeTokenAsync();
            string client = await IssueTokenAsync(
                office, PortalDemoSeeder.Client101Principal,
                "Client");
            string key = "host-test-" + Guid.NewGuid()
                .ToString("N");
            string payload =
                "{\"category\":\"General\","
                + "\"subject\":\"طلب وهمي للاختبار\","
                + "\"body\":\"نص الطلب الوهمي\"}";

            (HttpStatusCode status, string body) first =
                await PostAsync(client,
                    "/api/v1/clients/101/requests",
                    payload, key);
            Assert.Equal(HttpStatusCode.Created, first.status);

            (HttpStatusCode status, string body) replay =
                await PostAsync(client,
                    "/api/v1/clients/101/requests",
                    payload, key);
            Assert.Equal(HttpStatusCode.OK, replay.status);
            Assert.Contains(
                "\"isIdempotentReplay\":true", replay.body);

            // نفس المفتاح بحمولة مختلفة تعارض لا تنفيذ ثانٍ.
            (HttpStatusCode status, string body) conflict =
                await PostAsync(client,
                    "/api/v1/clients/101/requests",
                    "{\"category\":\"General\","
                    + "\"subject\":\"موضوع مختلف\","
                    + "\"body\":\"نص آخر\"}",
                    key);
            Assert.Equal(HttpStatusCode.Conflict, conflict.status);

            // الطلب ظهر مرة واحدة في قائمة العميل.
            (HttpStatusCode status, string body) list =
                await GetAsync(client,
                    "/api/v1/clients/101/requests");
            Assert.Equal(HttpStatusCode.OK, list.status);
            Assert.Equal(
                1, CountOccurrences(
                    list.body, "طلب وهمي للاختبار"));
        }

        // ---------- HTTP: اتحاد ومالك وحدة ----------

        [Fact]
        public async Task UnionMember_OwnUnitOnly()
        {
            string office = await OfficeTokenAsync();
            string member = await IssueTokenAsync(
                office, PortalDemoSeeder.MemberPrincipal,
                "UnionMember");

            (HttpStatusCode status, string body) home =
                await GetAsync(member,
                    "/api/v1/unions/U1/units/A1/home");
            Assert.Equal(HttpStatusCode.OK, home.status);
            Assert.Contains("A1", home.body);

            (HttpStatusCode status, string body) announcements =
                await GetAsync(member,
                    "/api/v1/unions/U1/announcements");
            Assert.Equal(
                HttpStatusCode.OK, announcements.status);
            Assert.Contains("تنبيه صيانة وهمي", announcements.body);

            (HttpStatusCode status, string body) meetings =
                await GetAsync(member,
                    "/api/v1/unions/U1/meetings");
            Assert.Equal(HttpStatusCode.OK, meetings.status);
            Assert.Contains("اجتماع جمعية وهمي", meetings.body);

            // وحدة أخرى واتحاد آخر: غير موجود.
            (HttpStatusCode status, string body) otherUnit =
                await GetAsync(member,
                    "/api/v1/unions/U1/units/A2/home");
            Assert.Equal(
                HttpStatusCode.NotFound, otherUnit.status);
            (HttpStatusCode status, string body) otherUnion =
                await GetAsync(member,
                    "/api/v1/unions/U2/announcements");
            Assert.Equal(
                HttpStatusCode.NotFound, otherUnion.status);

            // عضو الاتحاد لا يصل لملف عميل.
            (HttpStatusCode status, string body) clientFile =
                await GetAsync(member,
                    "/api/v1/clients/101/home");
            Assert.Equal(
                HttpStatusCode.NotFound, clientFile.status);
        }

        // ---------- HTTP: مستند وتدقيق ----------

        [Fact]
        public async Task DocumentTicket_OwnOnlyAndOnce()
        {
            string office = await OfficeTokenAsync();
            string client101 = await IssueTokenAsync(
                office, PortalDemoSeeder.Client101Principal,
                "Client");
            string client102 = await IssueTokenAsync(
                office, PortalDemoSeeder.Client102Principal,
                "Client");

            // عميل آخر لا يحصل على تذكرة مستند ليس له.
            (HttpStatusCode status, string body) foreign =
                await PostAsync(client102,
                    "/api/v1/documents/DOC-A1/ticket", "{}");
            Assert.Equal(HttpStatusCode.NotFound, foreign.status);

            (HttpStatusCode status, string body) ticket =
                await PostAsync(client101,
                    "/api/v1/documents/DOC-A1/ticket", "{}");
            Assert.Equal(HttpStatusCode.OK, ticket.status);
            string ticketValue = JsonText(
                ticket.body, "value", "ticket")
                ?? JsonText(ticket.body, "ticket")
                ?? throw new InvalidOperationException(
                    "لا تذكرة في الرد: " + ticket.body);

            (HttpStatusCode status, string body) download =
                await GetAsync(client101,
                    "/api/v1/documents/download?ticket="
                    + Uri.EscapeDataString(ticketValue));
            Assert.Equal(HttpStatusCode.OK, download.status);
            Assert.Contains("fake-demo-document", download.body);

            // التذكرة مرة واحدة: الاستبدال الثاني يفشل.
            (HttpStatusCode status, string body) again =
                await GetAsync(client101,
                    "/api/v1/documents/download?ticket="
                    + Uri.EscapeDataString(ticketValue));
            Assert.NotEqual(HttpStatusCode.OK, again.status);
        }

        [Fact]
        public async Task Audit_OfficeOnly()
        {
            string office = await OfficeTokenAsync();
            string client = await IssueTokenAsync(
                office, PortalDemoSeeder.Client101Principal,
                "Client");
            // نشاط يُدقَّق قبل قراءة السجل.
            await GetAsync(client, "/api/v1/clients/101/home");
            await GetAsync(client, "/api/v1/clients/102/home");

            (HttpStatusCode status, string body) audit =
                await GetAsync(office, "/api/v1/audit?take=50");
            Assert.Equal(HttpStatusCode.OK, audit.status);
            Assert.Contains("client-101", audit.body);

            // عميل يطلب سجل التدقيق: غير موجود له أصلًا
            // (لا 403 يكشف أن السجل موجود لغيره).
            (HttpStatusCode status, string body) denied =
                await GetAsync(client, "/api/v1/audit");
            Assert.Equal(HttpStatusCode.NotFound, denied.status);
        }

        // ---------- أدوات HTTP ----------

        private async Task<string> OfficeTokenAsync()
        {
            (HttpStatusCode status, string body) login =
                await PostAsync(null, "/api/v1/auth/login",
                    "{\"username\":\""
                    + PortalDemoSeeder.OfficeUsername
                    + "\",\"password\":\""
                    + PortalDemoSeeder.OfficePassword + "\"}");
            Assert.Equal(HttpStatusCode.OK, login.status);
            return JsonText(login.body, "token")
                ?? throw new InvalidOperationException(
                    "لا رمز دخول مكتب: " + login.body);
        }

        private async Task<string> IssueTokenAsync(
            string officeToken, string principalId, string kind)
        {
            (HttpStatusCode status, string body) issued =
                await PostAsync(officeToken,
                    "/api/v1/auth/tokens",
                    "{\"principalId\":\"" + principalId
                    + "\",\"kind\":\"" + kind + "\"}");
            Assert.Equal(HttpStatusCode.Created, issued.status);
            return JsonText(issued.body, "token")
                ?? throw new InvalidOperationException(
                    "لا رمز فاعل: " + issued.body);
        }

        private async Task<(HttpStatusCode, string)> GetAsync(
            string? token, string path)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get, path);
            if (token != null)
                request.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", token);
            using HttpResponseMessage response =
                await _fixture.Http.SendAsync(request);
            return (response.StatusCode, DecodeJsonEscapes(
                await response.Content.ReadAsStringAsync()));
        }

        // JSON المضيف يهرّب العربية \uXXXX؛ فكّها قبل أي
        // مقارنة نصية في الاختبارات، وغير JSON يمر كما هو.
        private static string DecodeJsonEscapes(string body)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                return JsonSerializer.Serialize(
                    doc.RootElement,
                    new JsonSerializerOptions
                    {
                        Encoder = System.Text.Encodings.Web
                            .JavaScriptEncoder
                            .UnsafeRelaxedJsonEscaping
                    });
            }
            catch (JsonException)
            {
                return body;
            }
        }

        private async Task<(HttpStatusCode, string)> PostAsync(
            string? token, string path, string json,
            string? idempotencyKey = null)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post, path)
            {
                Content = new StringContent(
                    json, Encoding.UTF8, "application/json")
            };
            if (token != null)
                request.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", token);
            if (idempotencyKey != null)
                request.Headers.Add(
                    "Idempotency-Key", idempotencyKey);
            using HttpResponseMessage response =
                await _fixture.Http.SendAsync(request);
            return (response.StatusCode, DecodeJsonEscapes(
                await response.Content.ReadAsStringAsync()));
        }

        private static string? JsonText(
            string json, params string[] path)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement current = doc.RootElement;
            foreach (string segment in path)
            {
                if (current.ValueKind != JsonValueKind.Object
                    || !current.TryGetProperty(
                        segment, out JsonElement next))
                    return null;
                current = next;
            }
            return current.ValueKind == JsonValueKind.String
                ? current.GetString()
                : null;
        }

        private static int CountOccurrences(
            string text, string needle)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(
                       needle, index,
                       StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }
    }
}
