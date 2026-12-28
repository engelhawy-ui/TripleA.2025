using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using SimpleAccountingAppNew.Migrations;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Portal;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مهمتا 76/77 — موجة ثانية: Migration جداول
    /// Plan4Portal واتساق Designer/Snapshot، ربط قراءة
    /// البوابة وحوكمة الاتحاد بجداول التشغيل، مضيف HTTP
    /// منفصل بمصادقة جلسة/رمز فوق الخدمة بلا وصول DB مباشر،
    /// استبدال تذكرة المستند بملف آمن مرة واحدة، وإعلانات/
    /// اجتماعات/تصويت اتحاد عبر API. بيانات وهمية بالكامل،
    /// SQLite مؤقتة وLoopback فقط، بلا شبكة خارجية.
    /// </summary>
    public class Plan4PortalWave2Tests : IDisposable
    {
        private const string Tenant = "office-test";
        private const long CompanyId = 7;
        private static readonly DateTime Now =
            new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-portal-wave2-" + Guid.NewGuid().ToString("N"));
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<AppDbContext> _options;
        private readonly PortalApiHostComponents _host;
        private long _resolutionId;

        public Plan4PortalWave2Tests()
        {
            Directory.CreateDirectory(_dir);
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            _options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection).Options;
            using (AppDbContext seed = NewContext())
            {
                seed.Database.EnsureCreated();
                Seed(seed);
            }
            File.WriteAllBytes(
                Path.Combine(_dir, "doc-a1.pdf"),
                Encoding.UTF8.GetBytes("fake-pdf-bytes"));
            _host = PortalApiHostFactory.Create(
                NewContext, Tenant, CompanyId, _dir, () => Now);
            SeedPortalAsync().GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            _connection.Dispose();
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private AppDbContext NewContext() => new(_options);

        private void Seed(AppDbContext db)
        {
            db.Clients.Add(new Client
            {
                ID = 101,
                ClientCode = "C-101",
                OwnerName = "عميل وهمي أول"
            });
            db.Clients.Add(new Client
            {
                ID = 102,
                ClientCode = "C-102",
                OwnerName = "عميل وهمي ثانٍ"
            });
            db.Transactions.Add(Tx(9101, 101, TransactionType.Income,
                1000m, "دفعة أولى"));
            db.Transactions.Add(Tx(9102, 101, TransactionType.Expense,
                1400m, "مصروف موقع"));
            db.Transactions.Add(Tx(9103, 102, TransactionType.Income,
                9999m, "وارد عميل آخر"));
            db.Users.Add(new User
            {
                Username = "portal-admin",
                PasswordHash =
                    PasswordHasher.HashPassword("portal-pass-1"),
                Role = UserRole.Admin,
                IsActive = true
            });

            var association = new Plan4OwnersAssociation
            {
                CompanyId = CompanyId,
                AssociationKey = "U1",
                Name = "اتحاد وهمي",
                ReceiptPrefix = "U1-",
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            db.Plan4OwnersAssociations.Add(association);
            db.SaveChanges();
            var unit = new Plan4OwnersUnit
            {
                AssociationId = association.Id,
                UnitCode = "A1",
                UnitLabel = "وحدة A1",
                VotingWeight = 1m,
                IsEligibleToVote = true,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            db.Plan4OwnersUnits.Add(unit);
            db.SaveChanges();
            var claim = new Plan4OwnersClaim
            {
                AssociationId = association.Id,
                ClaimId = "CLM-1",
                UnitId = unit.Id,
                FundKind = Plan4OwnersFundKind.Operating,
                Title = "مصروفات تشغيل",
                Amount = 500m,
                DueDate = new DateOnly(2026, 12, 1),
                IssuedDate = new DateOnly(2026, 11, 1),
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            db.Plan4OwnersClaims.Add(claim);
            var receipt = new Plan4OwnersReceipt
            {
                AssociationId = association.Id,
                Number = "U1-1",
                Sequence = 1,
                ReceiptYear = 2026,
                UnitId = unit.Id,
                Amount = 200m,
                ReceiptDate = new DateOnly(2026, 12, 5),
                AdvanceFundKind = Plan4OwnersFundKind.Operating,
                Status = Plan4OwnersReceiptStatus.Posted,
                RowVersion = 1,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            db.Plan4OwnersReceipts.Add(receipt);
            db.SaveChanges();
            db.Plan4OwnersReceiptAllocations.Add(
                new Plan4OwnersReceiptAllocation
                {
                    ReceiptId = receipt.Id,
                    ClaimId = claim.Id,
                    Amount = 200m,
                    Source = Plan4OwnersAllocationSource.ReceiptCash,
                    AllocationDate = new DateOnly(2026, 12, 5)
                });
            var meeting = new Plan4OwnersMeeting
            {
                AssociationId = association.Id,
                Title = "اجتماع الجمعية",
                Kind = Plan4OwnersMeetingKind.Ordinary,
                ScheduledAtUtc = Now.AddDays(2),
                Status = Plan4OwnersMeetingStatus.NoticeSent,
                Location = "قاعة وهمية",
                RowVersion = 3,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            db.Plan4OwnersMeetings.Add(meeting);
            db.SaveChanges();
            db.Plan4OwnersMeetingAgendaItems.Add(
                new Plan4OwnersMeetingAgendaItem
                {
                    MeetingId = meeting.Id,
                    SortOrder = 1,
                    ItemText = "اعتماد موازنة التشغيل"
                });
            var resolution = new Plan4OwnersResolution
            {
                MeetingId = meeting.Id,
                Title = "اعتماد الموازنة",
                ResolutionText = "تُعتمد موازنة التشغيل كما عُرضت.",
                RequiredFraction = 0.5m,
                Denominator =
                    Plan4OwnersResolutionDenominator.Represented,
                Comparison = Plan4OwnersThresholdComparison.AtLeast,
                Status = Plan4OwnersResolutionStatus.Proposed,
                RowVersion = 2,
                CreatedAtUtc = Now,
                UpdatedAtUtc = Now
            };
            db.Plan4OwnersResolutions.Add(resolution);
            db.SaveChanges();
            _resolutionId = resolution.Id;
        }

        private static Transaction Tx(
            int id, int clientId, TransactionType type,
            decimal amount, string item) => new()
            {
                ID = id,
                PaymentCode = "P-" + id,
                Item = item,
                Amount = amount,
                Date = Now.AddDays(-(id % 100)),
                Type = type,
                ClientId = clientId
            };

        private async Task SeedPortalAsync()
        {
            await _host.Store.SaveGrantAsync(new PortalGrant
            {
                GrantId = "G-CLIENT",
                TenantKey = Tenant,
                PrincipalId = "client-101",
                PrincipalKind = PortalPrincipalKind.Client,
                ClientId = "101",
                Permissions = PortalPermission.ReadOwnClientFile
                    | PortalPermission.ReadOwnStatement
                    | PortalPermission.DownloadOwnDocuments
                    | PortalPermission.SubmitClientRequest
                    | PortalPermission.NotifyPayment,
                IssuedAtUtc = Now.AddDays(-1)
            });
            await _host.Store.SaveGrantAsync(new PortalGrant
            {
                GrantId = "G-MEMBER",
                TenantKey = Tenant,
                PrincipalId = "member-a1",
                PrincipalKind = PortalPrincipalKind.UnionMember,
                UnionId = "U1",
                UnitId = "A1",
                Permissions = PortalPermission.ReadOwnUnit
                    | PortalPermission.ReadUnionAnnouncements
                    | PortalPermission.ReadUnionMeetings
                    | PortalPermission.CastVote
                    | PortalPermission.SubmitMaintenanceRequest,
                IssuedAtUtc = Now.AddDays(-1)
            });
            await _host.Store.SaveDocumentAsync(
                Tenant, "101", "doc-a1.pdf", new PortalDocumentDto
                {
                    DocumentId = "DOC-A1",
                    Title = "كشف وهمي",
                    Kind = "Statement",
                    ContentType = "application/pdf",
                    SizeBytes = 14,
                    UploadedAtUtc = Now.AddDays(-1)
                });
            await _host.Store.SaveAnnouncementAsync(
                Tenant, "U1", new PortalAnnouncementDto
                {
                    AnnouncementId = "ANN-1",
                    Title = "تنبيه صيانة",
                    Body = "صيانة مصعد وهمية يوم الخميس.",
                    PublishedAtUtc = Now.AddHours(-2)
                });
        }

        // ---------- Migration وSnapshot ----------

        [Fact]
        public void Migration_CreatesPortalTables_AndDownDropsThem()
        {
            string path = Path.Combine(_dir, "migrate.db");
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={path};Pooling=False")
                .Options;
            using var db = new AppDbContext(options);
            IMigrator migrator = db.GetService<IMigrator>();
            migrator.Migrate(
                "20261228120000_AddCoveringAggregationIndexes");
            Assert.Empty(PortalTables(db));
            migrator.Migrate("20261228130000_AddPlan4PortalTables");
            Assert.Equal(8, PortalTables(db).Count);
            migrator.Migrate(
                "20261228120000_AddCoveringAggregationIndexes");
            Assert.Empty(PortalTables(db));
        }

        private static List<string> PortalTables(AppDbContext db)
        {
            var names = new List<string>();
            using var command =
                db.Database.GetDbConnection().CreateCommand();
            if (command.Connection!.State
                != System.Data.ConnectionState.Open)
                command.Connection.Open();
            command.CommandText =
                "SELECT name FROM sqlite_master WHERE type='table'"
                + " AND name LIKE 'Plan4Portal%' ORDER BY name";
            using var reader = command.ExecuteReader();
            while (reader.Read()) names.Add(reader.GetString(0));
            return names;
        }

        [Fact]
        public void Snapshot_PortalEntitiesMatchModel()
        {
            using AppDbContext db = NewContext();
            IModel snapshot = new AppDbContextModelSnapshot().Model;
            string[] portalTypes =
            {
                nameof(Plan4PortalGrantEntity),
                nameof(Plan4PortalClientRequestEntity),
                nameof(Plan4PortalPaymentNotificationEntity),
                nameof(Plan4PortalMaintenanceRequestEntity),
                nameof(Plan4PortalDocumentEntity),
                nameof(Plan4PortalAnnouncementEntity),
                nameof(Plan4PortalIdempotencyEntity),
                nameof(Plan4PortalAuditEntity)
            };
            foreach (string name in portalTypes)
            {
                IEntityType? model = db.Model.GetEntityTypes()
                    .FirstOrDefault(e => e.ClrType.Name == name);
                IEntityType? snap = snapshot.GetEntityTypes()
                    .FirstOrDefault(e => e.Name.EndsWith(
                        "." + name, StringComparison.Ordinal));
                Assert.NotNull(model);
                Assert.NotNull(snap);
                Assert.Equal(
                    model!.GetTableName(), snap!.GetTableName());
                Assert.Equal(
                    model.GetProperties()
                        .Select(p => p.Name).OrderBy(n => n),
                    snap.GetProperties()
                        .Select(p => p.Name).OrderBy(n => n));
                Assert.Equal(
                    model.GetIndexes().Select(IndexKey)
                        .OrderBy(n => n),
                    snap.GetIndexes().Select(IndexKey)
                        .OrderBy(n => n));
            }
        }

        private static string IndexKey(IIndex index) =>
            string.Join(",", index.Properties.Select(p => p.Name))
            + (index.IsUnique ? "|unique" : string.Empty);

        // ---------- تشغيل حقيقي ----------

        [Fact]
        public async Task Operational_ClientHomeAndStatement_SignedDue()
        {
            var read = new OperationalPortalAccountReadService(
                NewContext, Tenant, CompanyId, () => Now);
            PortalClientHomeDto? home =
                await read.GetClientHomeAsync(Tenant, "101");
            Assert.NotNull(home);
            // وارد 1000 − مصروف 1400 = ‎-400 بتعريف البرنامج،
            // ومستحق على العميل ‎+400 بعقد البوابة.
            Assert.Equal(400m, home!.SignedBalance);
            Assert.Equal(400m, home.OutstandingDue);
            Assert.Equal("C-101", home.ClientCode);
            Assert.Null(await read.GetClientHomeAsync(
                "other-tenant", "101"));

            IReadOnlyList<PortalScopedStatementLine> lines =
                await read.GetStatementLinesAsync(Tenant, "101");
            Assert.Equal(2, lines.Count);
            Assert.All(lines, l => Assert.Equal("101", l.ClientId));
            Assert.Equal(400m, lines[^1].Line.SignedBalanceAfter);

            PortalUnionHomeDto? union =
                await read.GetUnionHomeAsync(Tenant, "U1", "A1");
            Assert.NotNull(union);
            Assert.Equal(300m, union!.SignedBalance);
            Assert.Equal(300m, union.ArrearsAmount);
            Assert.Equal(Now.AddDays(2), union.NextMeetingAtUtc);
        }

        // ---------- HTTP ومصادقة ----------

        private async Task<PortalHttpResponse> Send(
            string method, string path, string? token = null,
            string? body = null, string? idempotencyKey = null,
            string? query = null)
        {
            var headers = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            if (token != null)
                headers["Authorization"] = "Bearer " + token;
            if (idempotencyKey != null)
                headers["Idempotency-Key"] = idempotencyKey;
            var queryMap = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            if (query != null)
            {
                foreach (string pair in query.Split('&'))
                {
                    string[] kv = pair.Split('=', 2);
                    queryMap[kv[0]] = kv.Length > 1
                        ? Uri.UnescapeDataString(kv[1]) : string.Empty;
                }
            }
            return await _host.Handler.HandleAsync(
                new PortalHttpRequest(
                    method, path, queryMap, headers, body));
        }

        private static string JsonText(
            PortalHttpResponse response, string property)
        {
            using JsonDocument doc =
                JsonDocument.Parse(response.BodyText);
            return doc.RootElement.GetProperty(property).GetString()
                ?? string.Empty;
        }

        private async Task<string> LoginAdminAsync()
        {
            using PortalHttpResponse login = await Send(
                "POST", "/api/v1/auth/login",
                body: "{\"username\":\"portal-admin\","
                    + "\"password\":\"portal-pass-1\"}");
            Assert.Equal(200, login.StatusCode);
            return JsonText(login, "token");
        }

        private async Task<string> IssueTokenAsync(
            string adminToken, string principalId, string kind)
        {
            using PortalHttpResponse issued = await Send(
                "POST", "/api/v1/auth/tokens", adminToken,
                "{\"principalId\":\"" + principalId
                    + "\",\"kind\":\"" + kind + "\"}");
            Assert.Equal(201, issued.StatusCode);
            return JsonText(issued, "token");
        }

        [Fact]
        public async Task Http_AuthClientFlow_IdempotentWrites()
        {
            using PortalHttpResponse health =
                await Send("GET", "/health");
            Assert.Equal(200, health.StatusCode);
            using PortalHttpResponse anonymous = await Send(
                "GET", "/api/v1/clients/101/home");
            Assert.Equal(401, anonymous.StatusCode);
            using PortalHttpResponse wrong = await Send(
                "POST", "/api/v1/auth/login",
                body: "{\"username\":\"portal-admin\","
                    + "\"password\":\"wrong\"}");
            Assert.Equal(401, wrong.StatusCode);

            string admin = await LoginAdminAsync();
            string client = await IssueTokenAsync(
                admin, "client-101", "Client");

            using PortalHttpResponse home = await Send(
                "GET", "/api/v1/clients/101/home", client);
            Assert.Equal(200, home.StatusCode);
            Assert.Contains("\"signedBalance\":400", home.BodyText);
            using PortalHttpResponse other = await Send(
                "GET", "/api/v1/clients/102/home", client);
            Assert.Equal(404, other.StatusCode);

            const string requestBody =
                "{\"category\":\"General\",\"subject\":\"استفسار\","
                + "\"body\":\"نص وهمي\"}";
            using PortalHttpResponse first = await Send(
                "POST", "/api/v1/clients/101/requests", client,
                requestBody, "req-key-0001");
            Assert.Equal(201, first.StatusCode);
            using PortalHttpResponse replay = await Send(
                "POST", "/api/v1/clients/101/requests", client,
                requestBody, "req-key-0001");
            Assert.Equal(200, replay.StatusCode);
            Assert.Contains(
                "\"isIdempotentReplay\":true", replay.BodyText);

            using PortalHttpResponse payment = await Send(
                "POST", "/api/v1/clients/101/payments", client,
                "{\"amount\":250,\"currency\":\"EGP\","
                    + "\"paidOn\":\"2026-12-27\","
                    + "\"method\":\"تحويل\"}",
                "pay-key-0001");
            Assert.Equal(201, payment.StatusCode);
            Assert.Contains("PendingVerification", payment.BodyText);

            using PortalHttpResponse logout = await Send(
                "POST", "/api/v1/auth/logout", client);
            Assert.Equal(200, logout.StatusCode);
            using PortalHttpResponse afterLogout = await Send(
                "GET", "/api/v1/clients/101/home", client);
            Assert.Equal(401, afterLogout.StatusCode);
        }

        [Fact]
        public async Task Http_DocumentTicket_RedeemsFileOnce()
        {
            string admin = await LoginAdminAsync();
            string client = await IssueTokenAsync(
                admin, "client-101", "Client");
            using PortalHttpResponse ticketResponse = await Send(
                "POST", "/api/v1/documents/DOC-A1/ticket", client);
            Assert.Equal(200, ticketResponse.StatusCode);
            using JsonDocument doc =
                JsonDocument.Parse(ticketResponse.BodyText);
            string ticket = doc.RootElement.GetProperty("value")
                .GetProperty("ticket").GetString() ?? string.Empty;
            Assert.NotEqual(string.Empty, ticket);
            Assert.DoesNotContain("doc-a1.pdf",
                ticketResponse.BodyText);

            using PortalHttpResponse download = await Send(
                "GET", "/api/v1/documents/download", client,
                query: "ticket=" + ticket);
            Assert.Equal(200, download.StatusCode);
            Assert.NotNull(download.BodyStream);
            using var reader = new StreamReader(
                download.BodyStream!, Encoding.UTF8);
            Assert.Equal("fake-pdf-bytes",
                await reader.ReadToEndAsync());

            using PortalHttpResponse second = await Send(
                "GET", "/api/v1/documents/download", client,
                query: "ticket=" + ticket);
            Assert.Equal(404, second.StatusCode);

            var files = new SafePortalDocumentFileStore(_dir);
            Assert.Null(files.OpenRead("../doc-a1.pdf"));
            Assert.Null(files.OpenRead("sub/doc-a1.pdf"));
            Assert.Null(files.OpenRead("missing.pdf"));
        }

        [Fact]
        public async Task Http_UnionAnnouncementsMeetingsVote()
        {
            string admin = await LoginAdminAsync();
            string member = await IssueTokenAsync(
                admin, "member-a1", "UnionMember");

            using PortalHttpResponse announcements = await Send(
                "GET", "/api/v1/unions/U1/announcements", member);
            Assert.Equal(200, announcements.StatusCode);
            Assert.Contains("تنبيه صيانة", announcements.BodyText);

            using PortalHttpResponse meetings = await Send(
                "GET", "/api/v1/unions/U1/meetings", member);
            Assert.Equal(200, meetings.StatusCode);
            Assert.Contains("اعتماد موازنة التشغيل",
                meetings.BodyText);

            using PortalHttpResponse resolutions = await Send(
                "GET", "/api/v1/unions/U1/units/A1/resolutions",
                member);
            Assert.Equal(200, resolutions.StatusCode);
            Assert.Contains("\"concurrencyToken\":\"r2-m3\"",
                resolutions.BodyText);
            Assert.Contains("\"unitHasVoted\":false",
                resolutions.BodyText);

            string votePath = "/api/v1/unions/U1/units/A1"
                + "/resolutions/" + _resolutionId + "/vote";
            const string voteBody =
                "{\"choice\":\"Approve\","
                + "\"concurrencyToken\":\"r2-m3\"}";
            using PortalHttpResponse vote = await Send(
                "POST", votePath, member, voteBody, "vote-key-001");
            Assert.Equal(201, vote.StatusCode);
            using PortalHttpResponse replay = await Send(
                "POST", votePath, member, voteBody, "vote-key-001");
            Assert.Equal(200, replay.StatusCode);
            using PortalHttpResponse secondVote = await Send(
                "POST", votePath, member, voteBody, "vote-key-002");
            Assert.Equal(409, secondVote.StatusCode);
            using PortalHttpResponse officeVote = await Send(
                "POST", votePath, admin, voteBody, "vote-key-003");
            Assert.Equal(403, officeVote.StatusCode);

            using AppDbContext db = NewContext();
            Assert.Equal(1, await db
                .Plan4OwnersResolutionBallots.CountAsync());
            Plan4OwnersResolutionBallot ballot = await db
                .Plan4OwnersResolutionBallots.SingleAsync();
            Assert.Equal(Plan4OwnersBallotChoice.For, ballot.Choice);
        }

        [Fact]
        public async Task HttpListener_LoopbackHealthAndAuth()
        {
            int port;
            using (var probe = new TcpListener(
                IPAddress.Loopback, 0))
            {
                probe.Start();
                port = ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            using var host = new PortalHttpListenerHost(
                _host.Handler, $"http://127.0.0.1:{port}/");
            host.Start();
            using var client = new HttpClient();
            using HttpResponseMessage health = await client.GetAsync(
                $"http://127.0.0.1:{port}/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            using HttpResponseMessage anonymous =
                await client.GetAsync(
                    $"http://127.0.0.1:{port}/api/v1/clients/101/home");
            Assert.Equal(
                HttpStatusCode.Unauthorized, anonymous.StatusCode);
            host.Stop();
        }
    }
}
