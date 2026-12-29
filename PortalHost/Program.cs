// خطة 4 — مهمتا 76 و77: نقطة دخول مضيف API البوابة
// المنفصل (بوابة عميل/مالك/اتحاد وموبايل) القابل للتشغيل
// محليًا بلا نشر خارجي.
//
// حدود صريحة:
// - الربط الافتراضي Loopback فقط؛ أي ربط أوسع يحتاج
//   --allow-non-loopback صراحة ويبقى بلا TLS من هنا،
//   فالتعريض الحقيقي قرار نشر لاحق خلف وكيل عكسي.
// - وضع --demo بيانات وهمية بالكامل على ملف قاعدة جديد
//   يرفض الكتابة فوق أي ملف قائم، وLoopback إجباري فيه.
// - الوضع العادي PostgreSQL فقط على السيرفر المُدار:
//   سلسلة الاتصال من متغير بيئة سرّي، لا ملف SQLite ولا
//   إنشاء مخطط ولا ترحيل ولا بذر من المضيف، وغياب جدول
//   مطلوب خطأ صريح يوقف البدء بدل تعديل البنية صامتًا.
// - كل طلب يمر بـPortalApiService: صلاحيات صفية بالنطاق
//   في كل استعلام، تدقيق ملحق بسلسلة بصمات، وعدم تكرار
//   بمفتاح Idempotency-Key معزول بالشركة والفاعل والعملية.
using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Portal;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using TripleA.PortalHost.Blazor;

namespace TripleA.PortalHost
{
    /// <summary>خيارات تشغيل المضيف كما تُقرأ من سطر الأوامر.</summary>
    public sealed record PortalHostOptions(
        string DatabasePath,
        string TenantKey,
        long CompanyId,
        string DocumentRoot,
        string BindAddress,
        int Port,
        bool Demo,
        bool AllowNonLoopback)
    {
        public string Prefix =>
            "http://"
            + (BindAddress.Contains(':')
                ? "[" + BindAddress + "]"
                : BindAddress)
            + ":" + Port + "/";

        public string BaseUrl => Prefix.TrimEnd('/');

        public bool IsLoopbackBind =>
            BindAddress.Equals(
                "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(BindAddress, out IPAddress? ip)
                && IPAddress.IsLoopback(ip));
    }

    /// <summary>قراءة خيارات سطر الأوامر والتحقق منها قبل أي فتح.</summary>
    public static class PortalHostOptionsParser
    {
        public const string Usage =
            "الاستعمال:\n"
            + "  TripleA.PortalHost --demo [--db <ملف-جديد>] "
            + "[--port 5080] [--docs <مجلد>]\n"
            + "  TRIPLEA_PORTAL_POSTGRES_CONNECTION=<سرّي> "
            + "TripleA.PortalHost --tenant <مفتاح-الشركة> "
            + "--company-id <رقم> "
            + "[--port 5080] [--docs <مجلد>] "
            + "[--bind 127.0.0.1] [--allow-non-loopback]\n"
            + "الربط الافتراضي Loopback فقط، ووضع التجربة "
            + "بيانات وهمية SQLite على ملف جديد وLoopback "
            + "إجباري؛ الإنتاج PostgreSQL فقط.";

        public static bool TryParse(
            string[] args, out PortalHostOptions options,
            out string error)
        {
            options = null!;
            error = string.Empty;
            string? db = null;
            string? tenant = null;
            string? docs = null;
            string bind = "127.0.0.1";
            long companyId = 1;
            int port = 5080;
            bool demo = false;
            bool allowNonLoopback = false;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                string? Next()
                {
                    if (i + 1 >= args.Length) return null;
                    return args[++i];
                }

                switch (arg)
                {
                    case "--demo":
                        demo = true;
                        break;
                    case "--allow-non-loopback":
                        allowNonLoopback = true;
                        break;
                    case "--db":
                        db = Next();
                        if (db == null)
                            return Fail("--db يحتاج مسار ملف.",
                                out options, out error);
                        break;
                    case "--tenant":
                        tenant = Next();
                        if (tenant == null)
                            return Fail("--tenant يحتاج مفتاح شركة.",
                                out options, out error);
                        break;
                    case "--docs":
                        docs = Next();
                        if (docs == null)
                            return Fail("--docs يحتاج مجلد مستندات.",
                                out options, out error);
                        break;
                    case "--bind":
                        string? bindValue = Next();
                        if (bindValue == null)
                            return Fail("--bind يحتاج عنوان ربط.",
                                out options, out error);
                        bind = bindValue.Trim();
                        break;
                    case "--company-id":
                        string? companyText = Next();
                        if (companyText == null
                            || !long.TryParse(companyText,
                                out companyId)
                            || companyId <= 0)
                            return Fail(
                                "--company-id يحتاج رقمًا موجبًا.",
                                out options, out error);
                        break;
                    case "--port":
                        string? portText = Next();
                        if (portText == null
                            || !int.TryParse(portText, out port)
                            || port < 1 || port > 65535)
                            return Fail(
                                "--port يحتاج رقمًا بين 1 و65535.",
                                out options, out error);
                        break;
                    default:
                        return Fail("خيار غير معروف: " + arg,
                            out options, out error);
                }
            }

            if (demo)
            {
                db ??= Path.Combine(
                    Directory.GetCurrentDirectory(),
                    "portal-host-demo.db");
                tenant ??= "demo-office";
                docs ??= Path.Combine(
                    Directory.GetCurrentDirectory(),
                    "portal-host-demo-documents");
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(db))
                    return Fail(
                        "--db لوضع التجربة الوهمية فقط؛ إنتاج "
                        + "البوابة PostgreSQL على السيرفر المُدار "
                        + "وسلسلة اتصاله من متغير البيئة "
                        + "TRIPLEA_PORTAL_POSTGRES_CONNECTION.",
                        out options, out error);
                db = string.Empty;
                if (string.IsNullOrWhiteSpace(tenant))
                    return Fail(
                        "مفتاح الشركة مطلوب صراحة (--tenant) "
                        + "خارج وضع التجربة.",
                        out options, out error);
                docs ??= Path.Combine(
                    Directory.GetCurrentDirectory(),
                    "portal-documents");
            }

            options = new PortalHostOptions(
                string.IsNullOrWhiteSpace(db)
                    ? string.Empty : Path.GetFullPath(db.Trim()),
                tenant.Trim(),
                companyId,
                Path.GetFullPath(docs.Trim()),
                bind,
                port,
                demo,
                allowNonLoopback);

            if (options.Demo && !options.IsLoopbackBind)
                return Fail(
                    "وضع التجربة Loopback إجباري؛ لا يُعرض "
                    + "بيانات وهمية بحساب معروف خارج الجهاز.",
                    out options, out error);
            if (!options.IsLoopbackBind
                && !options.AllowNonLoopback)
                return Fail(
                    "الربط خارج Loopback يحتاج "
                    + "--allow-non-loopback صراحة، ويبقى بلا "
                    + "TLS من المضيف نفسه.",
                    out options, out error);
            return true;
        }

        private static bool Fail(
            string message, out PortalHostOptions options,
            out string error)
        {
            options = null!;
            error = message;
            return false;
        }
    }

    /// <summary>
    /// نسخة مضيف مركبة جاهزة للبدء والإيقاف: تطبيق ويب
    /// واحد (Blazor للشاشات الجديدة + تفويض API للمعالج
    /// القائم) على ربط الخيارات نفسه.
    /// </summary>
    public sealed class PortalHostInstance : IDisposable
    {
        private readonly WebApplication _app;
        private bool _started;
        private bool _disposed;

        internal PortalHostInstance(
            PortalHostOptions options,
            PortalApiHostComponents components,
            PortalWebSessionService webSession,
            WebApplication app)
        {
            Options = options;
            Components = components;
            WebSession = webSession;
            _app = app;
        }

        public PortalHostOptions Options { get; }
        public PortalApiHostComponents Components { get; }
        /// <summary>جسر شاشات Blazor إلى خدمة البوابة.</summary>
        public PortalWebSessionService WebSession { get; }
        public string BaseUrl => Options.BaseUrl;

        public void Start()
        {
            if (_started) return;
            _app.StartAsync().GetAwaiter().GetResult();
            _started = true;
        }

        public void Stop()
        {
            if (!_started) return;
            _app.StopAsync().GetAwaiter().GetResult();
            _started = false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            _app.DisposeAsync().AsTask()
                .GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// تركيب المضيف: سياق قاعدة مصغّر فوق PostgreSQL في
    /// الإنتاج (SQLite للتجربة الوهمية فقط) وخدمة البوابة
    /// نفسها وتطبيق Blazor/API. لا بدء تلقائي هنا.
    /// </summary>
    public static class PortalHostRunner
    {
        private static readonly string[] RequiredTables =
        {
            "Clients", "Transactions", "Users",
            "Plan4OwnersAssociations", "Plan4OwnersUnits",
            "Plan4OwnersClaims", "Plan4OwnersReceipts",
            "Plan4OwnersReceiptAllocations",
            "Plan4OwnersMeetings", "Plan4OwnersResolutions",
            "Plan4OwnersResolutionBallots",
            "Plan4PortalGrants", "Plan4PortalClientRequests",
            "Plan4PortalPaymentNotifications",
            "Plan4PortalMaintenanceRequests",
            "Plan4PortalDocuments", "Plan4PortalAnnouncements",
            "Plan4PortalIdempotencyRecords",
            "Plan4PortalAuditEntries"
        };

        public static PortalHostInstance Create(
            PortalHostOptions options,
            Func<DateTime>? utcNow = null)
        {
            ArgumentNullException.ThrowIfNull(options);
            Directory.CreateDirectory(options.DocumentRoot);
            if (options.Demo)
            {
                string? dbDir = Path.GetDirectoryName(
                    options.DatabasePath);
                if (!string.IsNullOrEmpty(dbDir))
                    Directory.CreateDirectory(dbDir);
                if (File.Exists(options.DatabasePath))
                    throw new InvalidOperationException(
                        "ملف قاعدة التجربة موجود أصلًا ولن "
                        + "يُكتب فوقه: " + options.DatabasePath
                        + " — اختر مسارًا جديدًا أو احذفه "
                        + "بنفسك إن كان تجريبيًا.");
            }

            var optionsBuilder =
                new DbContextOptionsBuilder<PortalHostDbContext>();
            if (options.Demo)
            {
                optionsBuilder.UseSqlite(
                    "Data Source=" + options.DatabasePath
                    + ";Mode=ReadWriteCreate;Foreign Keys=True");
            }
            else
            {
                string? connectionString =
                    Environment.GetEnvironmentVariable(
                        "TRIPLEA_PORTAL_POSTGRES_CONNECTION");
                if (string.IsNullOrWhiteSpace(connectionString))
                    throw new InvalidOperationException(
                        "سلسلة اتصال PostgreSQL للبوابة غائبة؛ "
                        + "اضبط متغير البيئة السرّي "
                        + "TRIPLEA_PORTAL_POSTGRES_CONNECTION "
                        + "على السيرفر المُدار. لن تُفتح قاعدة "
                        + "SQLite بديلة.");
                optionsBuilder.UseNpgsql(connectionString);
                // نقطة 5 — هيكل الوسيط: سياق جلسة RLS
                // (app.* + تدقيق) يُكتب عند كل فتح اتصال
                // من هوية الطلب المحيطة. ضبط النطاق لكل
                // طلب بعد المصادقة خطوة تالية موثقة (فاعلو
                // البوابة ليسوا أدوارًا مكتبية بعد)؛ حتى
                // حينها قيم فارغة صراحة، بلا أثر ما لم
                // يُطبّق سكربت RLS وبواباته. لا يدخل وضع
                // --demo: set_config لغة PostgreSQL وحدها.
                // انظر docs/CLAUDE-FIX-5-SERVER-SECURITY.md.
                optionsBuilder.AddInterceptors(
                    new PostgresSessionContextInterceptor(
                        PostgresSessionAmbient.Provider));
            }
            var dbOptions = optionsBuilder.Options;
            PortalHostDbContext NewContext() =>
                new(dbOptions);

            if (options.Demo)
            {
                using PortalHostDbContext db = NewContext();
                db.Database.EnsureCreated();
                PortalDemoSeeder.SeedOperational(db, options);
            }
            else
            {
                EnsureRequiredTables(NewContext);
            }

            PortalApiHostComponents components =
                PortalApiHostFactory.Create(
                    NewContext, options.TenantKey,
                    options.CompanyId, options.DocumentRoot,
                    utcNow);
            if (options.Demo)
            {
                PortalDemoSeeder.SeedPortalAsync(
                        components.Store, options,
                        utcNow?.Invoke() ?? DateTime.UtcNow)
                    .GetAwaiter().GetResult();
                File.WriteAllText(
                    Path.Combine(
                        options.DocumentRoot, "doc-a1.pdf"),
                    "fake-demo-document");
            }

            var webSession = new PortalWebSessionService(
                components);
            WebApplication app = PortalBlazorHost.Build(
                options, components, webSession);
            return new PortalHostInstance(
                options, components, webSession, app);
        }

        private static void EnsureRequiredTables(
            Func<PortalHostDbContext> contextFactory)
        {
            using PortalHostDbContext db = contextFactory();
            var present = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            using var command =
                db.Database.GetDbConnection().CreateCommand();
            bool postgres = (db.Database.ProviderName ?? string.Empty)
                .Contains("Npgsql", StringComparison.Ordinal);
            command.CommandText = postgres
                ? "SELECT table_name FROM "
                  + "information_schema.tables WHERE "
                  + "table_schema = 'triplea' AND "
                  + "table_type = 'BASE TABLE'"
                : "SELECT name FROM sqlite_master "
                  + "WHERE type = 'table'";
            db.Database.OpenConnection();
            using var reader = command.ExecuteReader();
            while (reader.Read())
                present.Add(reader.GetString(0));
            string[] missing = RequiredTables
                .Where(t => !present.Contains(t)).ToArray();
            if (missing.Length > 0)
                throw new InvalidOperationException(
                    "جداول مطلوبة غائبة من القاعدة ولن يعدّل "
                    + "المضيف بنيتها: "
                    + string.Join(", ", missing)
                    + " — شغّل ترحيلات البرنامج أولًا على "
                    + "نسخة القاعدة.");
        }
    }

    /// <summary>
    /// بذر وضع التجربة وحده: عميلان وهميان واتحاد وهمي
    /// ومنح معزولة لكل فاعل، حتى يُختبر التسرب بين عميلين
    /// على المضيف الحقيقي لا على بدائل. لا بيانات حقيقية.
    /// </summary>
    public static class PortalDemoSeeder
    {
        public const string OfficeUsername = "portal-admin";
        /// <summary>اسم إعداد كلمة سر مكتب التجربة في بيئة التشغيل.</summary>
        public const string OfficePasswordEnvironmentVariable =
            "TRIPLEA_PORTAL_DEMO_PASSWORD";

        private static readonly Lazy<string> OfficePasswordLazy =
            new(ResolveOfficePassword);

        /// <summary>
        /// كلمة سر مكتب وضع التجربة من الإعدادات لا من الكود:
        /// متغير البيئة TRIPLEA_PORTAL_DEMO_PASSWORD، وإلا قيمة
        /// عشوائية لعمر العملية وحده (قاعدة تجربة جديدة وLoopback
        /// إجباري). لا قيمة افتراضية مكتوبة في الكود.
        /// </summary>
        public static string OfficePassword => OfficePasswordLazy.Value;

        internal static bool OfficePasswordFromSettings =>
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(
                OfficePasswordEnvironmentVariable));

        private static string ResolveOfficePassword()
        {
            string? configured = Environment.GetEnvironmentVariable(
                OfficePasswordEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(configured))
                return configured;
            return Convert.ToBase64String(
                RandomNumberGenerator.GetBytes(12))
                .Replace("+", "A").Replace("/", "B").TrimEnd('=');
        }
        public const string Client101Principal = "client-101";
        public const string Client102Principal = "client-102";
        public const string MemberPrincipal = "member-a1";
        public const string UnionId = "U1";
        public const string UnitId = "A1";

        internal static void SeedOperational(
            PortalHostDbContext db, PortalHostOptions options)
        {
            DateTime now = DateTime.UtcNow;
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
            db.Transactions.Add(Tx(
                9101, 101, TransactionType.Income, 1000m,
                "دفعة أولى وهمية", now));
            db.Transactions.Add(Tx(
                9102, 101, TransactionType.Expense, 1400m,
                "مصروف موقع وهمي", now));
            db.Transactions.Add(Tx(
                9103, 102, TransactionType.Income, 9999m,
                "وارد عميل آخر وهمي", now));
            db.Users.Add(new User
            {
                Username = OfficeUsername,
                PasswordHash =
                    PasswordHasher.HashPassword(OfficePassword),
                Role = UserRole.Admin,
                IsActive = true
            });

            var association = new Plan4OwnersAssociation
            {
                CompanyId = options.CompanyId,
                AssociationKey = UnionId,
                Name = "اتحاد وهمي",
                ReceiptPrefix = "U1-",
                RowVersion = 1,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.Set<Plan4OwnersAssociation>().Add(association);
            db.SaveChanges();
            var unit = new Plan4OwnersUnit
            {
                AssociationId = association.Id,
                UnitCode = UnitId,
                UnitLabel = "وحدة A1",
                VotingWeight = 1m,
                IsEligibleToVote = true,
                RowVersion = 1,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.Set<Plan4OwnersUnit>().Add(unit);
            db.SaveChanges();
            var claim = new Plan4OwnersClaim
            {
                AssociationId = association.Id,
                ClaimId = "CLM-1",
                UnitId = unit.Id,
                FundKind = Plan4OwnersFundKind.Operating,
                Title = "مصروفات تشغيل وهمية",
                Amount = 500m,
                DueDate = DateOnly.FromDateTime(now.AddDays(30)),
                IssuedDate = DateOnly.FromDateTime(now),
                RowVersion = 1,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.Set<Plan4OwnersClaim>().Add(claim);
            var receipt = new Plan4OwnersReceipt
            {
                AssociationId = association.Id,
                Number = "U1-1",
                Sequence = 1,
                ReceiptYear = now.Year,
                UnitId = unit.Id,
                Amount = 200m,
                ReceiptDate = DateOnly.FromDateTime(now),
                AdvanceFundKind = Plan4OwnersFundKind.Operating,
                Status = Plan4OwnersReceiptStatus.Posted,
                RowVersion = 1,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.Set<Plan4OwnersReceipt>().Add(receipt);
            db.SaveChanges();
            db.Set<Plan4OwnersReceiptAllocation>().Add(
                new Plan4OwnersReceiptAllocation
                {
                    ReceiptId = receipt.Id,
                    ClaimId = claim.Id,
                    Amount = 200m,
                    Source = Plan4OwnersAllocationSource.ReceiptCash,
                    AllocationDate = DateOnly.FromDateTime(now)
                });
            var meeting = new Plan4OwnersMeeting
            {
                AssociationId = association.Id,
                Title = "اجتماع جمعية وهمي",
                Kind = Plan4OwnersMeetingKind.Ordinary,
                ScheduledAtUtc = now.AddDays(7),
                Status = Plan4OwnersMeetingStatus.NoticeSent,
                Location = "قاعة وهمية",
                RowVersion = 1,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.Set<Plan4OwnersMeeting>().Add(meeting);
            db.SaveChanges();
            db.Set<Plan4OwnersResolution>().Add(
                new Plan4OwnersResolution
                {
                    MeetingId = meeting.Id,
                    Title = "اعتماد موازنة وهمية",
                    ResolutionText =
                        "تُعتمد الموازنة كما عُرضت.",
                    RequiredFraction = 0.5m,
                    Denominator =
                        Plan4OwnersResolutionDenominator
                            .Represented,
                    Comparison =
                        Plan4OwnersThresholdComparison.AtLeast,
                    Status = Plan4OwnersResolutionStatus.Proposed,
                    RowVersion = 1,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });
            db.SaveChanges();
        }

        private static Transaction Tx(
            int id, int clientId, TransactionType type,
            decimal amount, string item, DateTime now) => new()
            {
                ID = id,
                PaymentCode = "P-" + id,
                Item = item,
                Amount = amount,
                Date = now.AddDays(-(id % 30)),
                Type = type,
                ClientId = clientId
            };

        internal static async Task SeedPortalAsync(
            EfPortalStore store, PortalHostOptions options,
            DateTime now)
        {
            PortalPermission clientPermissions =
                PortalPermission.ReadOwnClientFile
                | PortalPermission.ReadOwnStatement
                | PortalPermission.DownloadOwnDocuments
                | PortalPermission.SubmitClientRequest
                | PortalPermission.NotifyPayment;
            await store.SaveGrantAsync(new PortalGrant
            {
                GrantId = "G-DEMO-101",
                TenantKey = options.TenantKey,
                PrincipalId = Client101Principal,
                PrincipalKind = PortalPrincipalKind.Client,
                ClientId = "101",
                Permissions = clientPermissions,
                IssuedAtUtc = now.AddDays(-1)
            }).ConfigureAwait(false);
            await store.SaveGrantAsync(new PortalGrant
            {
                GrantId = "G-DEMO-102",
                TenantKey = options.TenantKey,
                PrincipalId = Client102Principal,
                PrincipalKind = PortalPrincipalKind.Client,
                ClientId = "102",
                Permissions = clientPermissions,
                IssuedAtUtc = now.AddDays(-1)
            }).ConfigureAwait(false);
            await store.SaveGrantAsync(new PortalGrant
            {
                GrantId = "G-DEMO-MEMBER",
                TenantKey = options.TenantKey,
                PrincipalId = MemberPrincipal,
                PrincipalKind = PortalPrincipalKind.UnionMember,
                UnionId = UnionId,
                UnitId = UnitId,
                Permissions = PortalPermission.ReadOwnUnit
                    | PortalPermission.ReadUnionAnnouncements
                    | PortalPermission.ReadUnionMeetings
                    | PortalPermission.CastVote
                    | PortalPermission.SubmitMaintenanceRequest,
                IssuedAtUtc = now.AddDays(-1)
            }).ConfigureAwait(false);
            await store.SaveDocumentAsync(
                options.TenantKey, "101", "doc-a1.pdf",
                new PortalDocumentDto
                {
                    DocumentId = "DOC-A1",
                    Title = "كشف وهمي",
                    Kind = "Statement",
                    ContentType = "application/pdf",
                    SizeBytes = 18,
                    UploadedAtUtc = now.AddDays(-1)
                }).ConfigureAwait(false);
            await store.SaveAnnouncementAsync(
                options.TenantKey, UnionId,
                new PortalAnnouncementDto
                {
                    AnnouncementId = "ANN-1",
                    Title = "تنبيه صيانة وهمي",
                    Body = "صيانة مصعد وهمية يوم الخميس.",
                    PublishedAtUtc = now.AddHours(-2)
                }).ConfigureAwait(false);
        }
    }

    /// <summary>دخول المضيف: تركيب وبدء وانتظار إيقاف صريح.</summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args.Any(a => a is "--help" or "-h"))
            {
                Console.WriteLine(
                    PortalHostOptionsParser.Usage);
                return 0;
            }
            if (!PortalHostOptionsParser.TryParse(
                    args, out PortalHostOptions options,
                    out string error))
            {
                Console.Error.WriteLine(error);
                Console.Error.WriteLine(
                    PortalHostOptionsParser.Usage);
                return 2;
            }

            PortalHostInstance host;
            try
            {
                host = PortalHostRunner.Create(options);
                host.Start();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    "تعذر بدء مضيف البوابة: " + ex.Message);
                return 1;
            }

            using (host)
            {
                Console.WriteLine(
                    "مضيف بوابة TRIPLE.A يعمل على "
                    + host.BaseUrl + " (شركة: "
                    + options.TenantKey + ")");
                Console.WriteLine(
                    "واجهة Blazor (ملف العميل): "
                    + host.BaseUrl + "/");
                Console.WriteLine(
                    "فحص الصحة: " + host.BaseUrl + "/health");
                if (options.Demo)
                {
                    Console.WriteLine(
                        "وضع تجربة ببيانات وهمية وLoopback "
                        + "فقط. دخول المكتب: "
                        + PortalDemoSeeder.OfficeUsername
                        + (PortalDemoSeeder.OfficePasswordFromSettings
                            ? " / كلمة السر من إعداد "
                                + PortalDemoSeeder
                                    .OfficePasswordEnvironmentVariable
                            : " / " + PortalDemoSeeder.OfficePassword));
                    Console.WriteLine(
                        "فاعلون وهميون لإصدار رموز لهم من "
                        + "المكتب: "
                        + PortalDemoSeeder.Client101Principal
                        + " (Client)، "
                        + PortalDemoSeeder.Client102Principal
                        + " (Client)، "
                        + PortalDemoSeeder.MemberPrincipal
                        + " (UnionMember)");
                }
                else if (!options.IsLoopbackBind)
                {
                    Console.WriteLine(
                        "تحذير: ربط خارج Loopback بلا TLS "
                        + "من المضيف نفسه؛ لا تعرضه مباشرة "
                        + "واجعله خلف وكيل عكسي آمن.");
                }
                Console.WriteLine("Ctrl+C للإيقاف.");

                using var stopped = new ManualResetEventSlim();
                Console.CancelKeyPress += (_, e) =>
                {
                    e.Cancel = true;
                    stopped.Set();
                };
                stopped.Wait();
                host.Stop();
            }
            return 0;
        }
    }
}
