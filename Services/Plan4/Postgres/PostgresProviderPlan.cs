using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// خطة 4 — تجريد مزوّد قاعدة البيانات وسلسلة اتصال آمنة
    /// وفحص جاهزية، كمنطق نقي (باني سلسلة SQLite الرسمي وحده
    /// من خارج BCL حتى لا تُلصق المسارات بالاستيفاء).
    ///
    /// قرار الباشمهندس 2026-12-28: PostgreSQL هي القاعدة
    /// الأساسية للبيع وإدارة السيرفر عندنا، وSQLite ليست
    /// قاعدة تشغيل بعد اليوم؛ بقاؤها في النموذج لمسار
    /// الاستيراد/اللقطة القديمة والاختبارات المعزولة فقط،
    /// ولا سقوط صامت إليها عند غياب إعداد PostgreSQL.
    /// - لا سرّ في النموذج: لا توجد خاصية تحمل قيمة كلمة مرور
    ///   إطلاقًا؛ الموجود مرجع سرّ فقط (اسم متغير بيئة أو مفتاح
    ///   مخزن محمي)، وسلسلة الاتصال المولّدة بلا مفتاح Password
    ///   نهائيًا — تُحقن القيمة وقت التشغيل من مصدرها خارج
    ///   الإعدادات والسجلات والمستودع.
    /// - لا اتصال فعلي ولا Migration ولا لمس AppDbContext:
    ///   فحص الجاهزية يقرأ أعلام تحقق يمرّرها المستدعي
    ///   (تدقيق/ترحيل/مطابقة/نسخ احتياطي...) ولا يدّعي تنفيذها.
    /// </summary>

    /// <summary>مزوّدا القاعدة المعروفان للخطة؛ لا ثالث لهما الآن.</summary>
    public enum DatabaseProviderKind
    {
        Sqlite,
        PostgreSql
    }

    /// <summary>
    /// مصدر السرّ وقت التشغيل — مرجع فقط، والقيمة لا تمرّ هنا.
    /// None مقبول لـSQLite المحلي، ومرفوض لأي PostgreSQL.
    /// </summary>
    public enum PgSecretSource
    {
        None,
        EnvironmentVariable,
        ProtectedStore,
        ExternalSecretManager
    }

    /// <summary>
    /// أوضاع SSL كما يسمّيها Npgsql في سلسلة الاتصال، حتى تكون
    /// الخطة مطابقة لما سيُكتب فعليًا عند الاعتماد.
    /// </summary>
    public enum PgSslModePlan
    {
        Disable,
        Prefer,
        Require,
        VerifyCA,
        VerifyFull
    }

    public enum SqliteOpenModePlan
    {
        ReadWriteCreate,
        ReadWrite,
        ReadOnly
    }

    public enum SqliteCacheModePlan
    {
        Default,
        Private,
        Shared
    }

    public enum PgProviderFindingSeverity
    {
        Info,
        Warning,
        Blocker
    }

    /// <summary>قدرات فارقة بين المزوّدين تبرّر التجريد أصلًا.</summary>
    public sealed record DatabaseProviderCapabilities(
        bool ConcurrentWriters,
        bool Schemas,
        bool Sequences,
        bool RowLevelSecurity,
        bool ReturningClause,
        bool ServerSideBackup);

    /// <summary>
    /// وصف مزوّد واحد: حزمتاه المخططتان وقدراته وهل هو الحالي
    /// أم مخطط فقط. أسماء الحزم بيانات خطة، لا مراجع مشروع.
    /// </summary>
    public sealed record DatabaseProviderDescriptor(
        DatabaseProviderKind Kind,
        string DisplayName,
        string EfCoreProviderPackageId,
        string AdoNetProviderPackageId,
        bool IsCurrentRuntimeDefault,
        bool IsPlannedOnly,
        DatabaseProviderCapabilities Capabilities,
        string Notes);

    /// <summary>كتالوج المزوّدين؛ الافتراضي PostgreSQL.</summary>
    public static class DatabaseProviderCatalog
    {
        public static DatabaseProviderKind DefaultKind =>
            DatabaseProviderKind.PostgreSql;

        public static IReadOnlyList<DatabaseProviderDescriptor> All { get; } =
            new[]
            {
                new DatabaseProviderDescriptor(
                    DatabaseProviderKind.Sqlite,
                    "SQLite",
                    "Microsoft.EntityFrameworkCore.Sqlite",
                    "Microsoft.Data.Sqlite",
                    IsCurrentRuntimeDefault: false,
                    IsPlannedOnly: true,
                    new DatabaseProviderCapabilities(
                        ConcurrentWriters: false,
                        Schemas: false,
                        Sequences: false,
                        RowLevelSecurity: false,
                        ReturningClause: true,
                        ServerSideBackup: false),
                    "مسار قديم للاستيراد واللقطة المعزولة " +
                    "والاختبارات فقط؛ ليس قاعدة تشغيل ولا بديلًا " +
                    "صامتًا عند تعذر PostgreSQL."),
                new DatabaseProviderDescriptor(
                    DatabaseProviderKind.PostgreSql,
                    "PostgreSQL",
                    "Npgsql.EntityFrameworkCore.PostgreSQL",
                    "Npgsql",
                    IsCurrentRuntimeDefault: true,
                    IsPlannedOnly: false,
                    new DatabaseProviderCapabilities(
                        ConcurrentWriters: true,
                        Schemas: true,
                        Sequences: true,
                        RowLevelSecurity: true,
                        ReturningClause: true,
                        ServerSideBackup: true),
                    "القاعدة الأساسية: سيرفر نديره نحن، قاعدة " +
                    "أو مخطط معزول لكل عميل، ونسخ واستعادة " +
                    "مركزية؛ لا تعريض مباشر لقاعدة البيانات " +
                    "لعملاء الإنترنت بلا API/VPN.")
            };

        public static DatabaseProviderDescriptor Get(
            DatabaseProviderKind kind) =>
            All.SingleOrDefault(d => d.Kind == kind)
            ?? throw new ArgumentOutOfRangeException(
                nameof(kind), kind, "مزوّد قاعدة غير معروف للخطة.");

        /// <summary>
        /// تحليل اسم مزوّد من إعداد؛ الفارغ يعني الافتراضي
        /// PostgreSQL، والمجهول مرفوض لا يُخمَّن.
        /// </summary>
        public static bool TryParse(
            string? text, out DatabaseProviderKind kind)
        {
            kind = DefaultKind;
            if (string.IsNullOrWhiteSpace(text))
                return true;

            switch (text.Trim().ToLowerInvariant())
            {
                case "sqlite":
                    kind = DatabaseProviderKind.Sqlite;
                    return true;
                case "postgres":
                case "postgresql":
                case "pgsql":
                    kind = DatabaseProviderKind.PostgreSql;
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// تجريد خطة اتصال أي مزوّد: تحقق، وسلسلة آمنة بلا أسرار،
    /// وملخص منقّح للسجلات. لا طريقة هنا تقبل قيمة سرّ.
    /// </summary>
    public interface IDatabaseConnectionPlan
    {
        DatabaseProviderKind Kind { get; }

        /// <summary>أخطاء تحقق عربية؛ الفارغ يعني صالحًا للبناء.</summary>
        IReadOnlyList<string> Validate();

        /// <summary>
        /// سلسلة اتصال بلا أي سرّ (بلا مفتاح Password أصلًا).
        /// ترمي إن كانت الخطة غير صالحة بدل توليد سلسلة مشبوهة.
        /// </summary>
        string BuildSafeConnectionString();

        /// <summary>ملخص للسجلات لا يحمل مسارًا كاملًا ولا مرجع سرّ.</summary>
        string RedactedSummary();
    }

    /// <summary>تحقق مشترك داخل هذا الملف فقط (لا ملف مشترك جديد).</summary>
    internal static class PgProviderValidation
    {
        // معرّف PostgreSQL صارم: يبدأ بحرف/شرطة سفلية، ثم
        // حروف/أرقام/شرطة سفلية/نقطة/شرطة، بحد 63 حرفًا.
        private static readonly Regex Identifier = new(
            @"^[A-Za-z_][A-Za-z0-9_.\-]{0,62}$",
            RegexOptions.Compiled);

        private static readonly Regex EnvironmentVariableName = new(
            @"^[A-Z_][A-Z0-9_]{0,127}$",
            RegexOptions.Compiled);

        public static bool IsIdentifier(string? value) =>
            !string.IsNullOrWhiteSpace(value)
            && Identifier.IsMatch(value.Trim());

        public static bool IsEnvironmentVariableName(string? value) =>
            !string.IsNullOrWhiteSpace(value)
            && EnvironmentVariableName.IsMatch(value.Trim());

        /// <summary>
        /// قيمة آمنة داخل سلسلة اتصال: بلا فواصل مفاتيح ولا
        /// اقتباس ولا أسطر، حتى لا تُحقن مفاتيح إضافية
        /// (Password مثلًا) عبر حقل بريء كاسم المضيف.
        /// </summary>
        public static bool IsConnectionStringSafe(string? value) =>
            !string.IsNullOrWhiteSpace(value)
            && value.IndexOfAny(new[] { ';', '=', '"', '\'', '\r', '\n' }) < 0;

        public static void ThrowIfInvalid(
            IReadOnlyList<string> errors, string planName)
        {
            if (errors.Count > 0)
            {
                throw new InvalidOperationException(
                    $"خطة اتصال {planName} غير صالحة: "
                    + string.Join("؛ ", errors));
            }
        }
    }

    /// <summary>
    /// سلامة سلسلة اتصال واردة من أي مصدر: كشف سرّ مضمّن
    /// وتنقيحه قبل أي عرض/سجل. التنقيح دفاع أخير، لا رخصة
    /// لوضع السرّ في السلسلة من الأساس.
    /// </summary>
    public static class PgConnectionStringSafety
    {
        private static readonly Regex SecretPair = new(
            @"(?i)\b(password|pwd)\s*=\s*(""[^""]*""|'[^']*'|[^;]*)",
            RegexOptions.Compiled);

        private static readonly Regex UriUserInfo = new(
            @"(://[^:/@\s]+:)[^@\s]+(@)",
            RegexOptions.Compiled);

        /// <summary>
        /// هل تحمل السلسلة قيمة سرّ فعلية؟ القيمة المنقّحة
        /// (***) والعنصر النائب (&lt;...&gt;) لا تُعدّان سرًّا.
        /// </summary>
        public static bool ContainsInlineSecret(string? connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                return false;

            foreach (Match match in SecretPair.Matches(connectionString))
            {
                var value = match.Groups[2].Value.Trim()
                    .Trim('"', '\'').Trim();
                if (value.Length > 0
                    && value != "***"
                    && !(value.StartsWith("<", StringComparison.Ordinal)
                         && value.EndsWith(">", StringComparison.Ordinal)))
                {
                    return true;
                }
            }

            return UriUserInfo.IsMatch(connectionString);
        }

        /// <summary>استبدال كل قيمة سرّ بـ*** مع إبقاء بقية السلسلة.</summary>
        public static string Redact(string? connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                return string.Empty;

            var redacted = SecretPair.Replace(
                connectionString, "$1=***");
            return UriUserInfo.Replace(redacted, "$1***$2");
        }

        /// <summary>أخطاء تحقق: سرّ مضمّن واحد يكفي للرفض.</summary>
        public static IReadOnlyList<string> ValidateNoInlineSecret(
            string? connectionString)
        {
            return ContainsInlineSecret(connectionString)
                ? new[]
                  {
                      "سلسلة الاتصال تحمل سرًّا مضمّنًا؛ السرّ " +
                      "يُحقن وقت التشغيل من مصدره ولا يُكتب فيها."
                  }
                : Array.Empty<string>();
        }
    }

    /// <summary>
    /// خطة اتصال SQLite الحالية. المفاتيح الخارجية إلزامية
    /// (البرنامج يعتمد عليها)، ولا كلمة مرور في النموذج:
    /// تشفير ملف SQLite قرار منفصل لا يُهرَّب عبر سلسلة اتصال.
    /// </summary>
    public sealed record SqliteConnectionPlan(
        string DataSource,
        bool ForeignKeys = true,
        bool Pooling = true,
        SqliteOpenModePlan Mode = SqliteOpenModePlan.ReadWriteCreate,
        SqliteCacheModePlan Cache = SqliteCacheModePlan.Private)
        : IDatabaseConnectionPlan
    {
        public DatabaseProviderKind Kind => DatabaseProviderKind.Sqlite;

        public bool IsInMemory =>
            string.Equals(DataSource?.Trim(), ":memory:",
                StringComparison.OrdinalIgnoreCase);

        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();

            if (string.IsNullOrWhiteSpace(DataSource))
            {
                errors.Add("مسار ملف قاعدة SQLite فارغ.");
            }
            else if (!PgProviderValidation.IsConnectionStringSafe(
                         DataSource))
            {
                // المسار الشرعي قد يحمل مسافات، لكن ; و= والاقتباس
                // تفتح حقن مفاتيح في سلسلة الاتصال فتُرفض هنا.
                errors.Add(
                    "مسار ملف SQLite يحمل محارف حقن في سلسلة " +
                    "الاتصال (; أو = أو اقتباس) فمرفوض.");
            }
            else if (PgConnectionStringSafety.ContainsInlineSecret(
                         DataSource))
            {
                errors.Add("مسار SQLite يحمل سرًّا مضمّنًا.");
            }

            if (!ForeignKeys)
            {
                errors.Add(
                    "المفاتيح الخارجية يجب أن تبقى مفعّلة " +
                    "(Foreign Keys=True) في SQLite.");
            }

            return errors;
        }

        public string BuildSafeConnectionString()
        {
            PgProviderValidation.ThrowIfInvalid(Validate(), "SQLite");
            // الباني الرسمي يقتبس المسار بأمان بدل لصقه
            // بالاستيفاء في سلسلة الاتصال
            return new SqliteConnectionStringBuilder
            {
                DataSource = DataSource.Trim(),
                Mode = Enum.Parse<SqliteOpenMode>(Mode.ToString()),
                Cache = Enum.Parse<SqliteCacheMode>(Cache.ToString()),
                ForeignKeys = true,
                Pooling = Pooling
            }.ConnectionString;
        }

        public string RedactedSummary()
        {
            // اسم الملف فقط: المسار الكامل قد يكشف اسم مستخدم.
            // فاصل ويندوز وUnix معًا: Path.GetFileName على
            // نظام لا يفهم فاصل الآخر فيتسرب المسار كاملًا.
            var trimmed = DataSource?.Trim() ?? string.Empty;
            var name = IsInMemory
                ? ":memory:"
                : trimmed.Split('\\', '/').LastOrDefault()
                  ?? string.Empty;
            return $"SQLite(file={name}, mode={Mode}, fk=on)";
        }

        public override string ToString() => RedactedSummary();
    }

    /// <summary>
    /// خطة اتصال PostgreSQL المخططة. لا خاصية لقيمة السرّ:
    /// <see cref="SecretReference"/> اسم مرجع فقط (متغير بيئة
    /// أو مفتاح مخزن)، والسلسلة المولّدة بلا Password نهائيًا.
    /// مضيف غير محلي يفرض SSL قويًا ورفض تجاوز الشهادة.
    /// </summary>
    public sealed record PostgresConnectionPlan(
        string Host,
        string Database,
        string Username,
        int Port = 5432,
        PgSslModePlan SslMode = PgSslModePlan.VerifyFull,
        PgSecretSource SecretSource = PgSecretSource.EnvironmentVariable,
        string? SecretReference = "TRIPLEA_POSTGRES_PASSWORD",
        bool Pooling = true,
        int MinimumPoolSize = 0,
        int MaximumPoolSize = 20,
        int TimeoutSeconds = 15,
        int CommandTimeoutSeconds = 30,
        string ApplicationName = "TRIPLE.A",
        string? SearchPath = null,
        bool TrustServerCertificate = false)
        : IDatabaseConnectionPlan
    {
        public DatabaseProviderKind Kind =>
            DatabaseProviderKind.PostgreSql;

        public bool IsLocalHost
        {
            get
            {
                var host = Host?.Trim().ToLowerInvariant();
                return host is "localhost" or "127.0.0.1" or "::1";
            }
        }

        /// <summary>السرّ يُحقن وقت التشغيل دائمًا، لا من الخطة.</summary>
        public bool RequiresRuntimeSecretInjection => true;

        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();

            if (!PgProviderValidation.IsConnectionStringSafe(Host)
                || Host.Trim().Any(char.IsWhiteSpace))
            {
                errors.Add(
                    "مضيف PostgreSQL فارغ أو يحمل مسافات/محارف حقن.");
            }

            if (Port is < 1 or > 65535)
                errors.Add("منفذ PostgreSQL خارج النطاق 1..65535.");

            if (!PgProviderValidation.IsIdentifier(Database))
                errors.Add("اسم قاعدة PostgreSQL ليس معرّفًا صارمًا صالحًا.");

            if (!PgProviderValidation.IsIdentifier(Username))
                errors.Add("اسم مستخدم PostgreSQL ليس معرّفًا صارمًا صالحًا.");

            // --- السرّ: مرجع فقط، وغيابه مرفوض لـPostgreSQL ---
            if (SecretSource == PgSecretSource.None)
            {
                errors.Add(
                    "PostgreSQL بلا مصدر سرّ مرفوض؛ حدّد متغير " +
                    "بيئة أو مخزنًا محميًا (مرجعًا لا قيمة).");
                if (!string.IsNullOrWhiteSpace(SecretReference))
                {
                    errors.Add(
                        "مرجع سرّ بلا مصدر سرّ تناقض يُرفض حتى " +
                        "لا يُظن أن السرّ مضبوط وهو ليس كذلك.");
                }
            }
            else if (SecretSource == PgSecretSource.EnvironmentVariable
                     && !PgProviderValidation.IsEnvironmentVariableName(
                         SecretReference))
            {
                errors.Add(
                    "مرجع السرّ لمتغير البيئة يجب أن يكون اسم " +
                    "متغير صالحًا (حروف كبيرة/أرقام/شرطة سفلية).");
            }
            else if (SecretSource != PgSecretSource.EnvironmentVariable
                     && !PgProviderValidation.IsConnectionStringSafe(
                         SecretReference))
            {
                errors.Add(
                    "مرجع السرّ في المخزن فارغ أو يحمل محارف حقن؛ " +
                    "المطلوب مفتاح مرجع لا قيمة السرّ نفسها.");
            }

            // --- SSL: غير المحلي لا يقبل الضعيف ولا التجاوز ---
            if (!IsLocalHost
                && SslMode is PgSslModePlan.Disable
                    or PgSslModePlan.Prefer)
            {
                errors.Add(
                    "مضيف PostgreSQL غير محلي يفرض SSL Mode " +
                    "بـRequire على الأقل، وVerifyFull للقطع.");
            }

            if (TrustServerCertificate
                && SslMode is PgSslModePlan.VerifyCA
                    or PgSslModePlan.VerifyFull)
            {
                errors.Add(
                    "Trust Server Certificate يناقض التحقق من " +
                    "الشهادة (VerifyCA/VerifyFull) فمرفوض معه.");
            }

            if (TrustServerCertificate && !IsLocalHost)
            {
                errors.Add(
                    "تجاوز شهادة خادم غير محلي مرفوض في الخطة؛ " +
                    "الشهادة تُتحقق ولا تُتجاوز.");
            }

            // --- التجميع والمهلات: حدود مكتب لا حدود خادم عملاق ---
            if (MinimumPoolSize < 0)
                errors.Add("الحد الأدنى لتجميع الاتصالات لا يكون سالبًا.");
            if (MaximumPoolSize is < 1 or > 100)
            {
                errors.Add(
                    "الحد الأقصى لتجميع الاتصالات بين 1 و100 " +
                    "في خطة المكتب هذه.");
            }
            if (MinimumPoolSize > MaximumPoolSize)
            {
                errors.Add(
                    "الحد الأدنى للتجميع أكبر من حدّه الأقصى.");
            }
            if (TimeoutSeconds is < 1 or > 60)
                errors.Add("مهلة الاتصال بين 1 و60 ثانية.");
            if (CommandTimeoutSeconds is < 1 or > 600)
            {
                // صفر في Npgsql يعني بلا مهلة: تعليق صامت مرفوض.
                errors.Add(
                    "مهلة الأمر بين 1 و600 ثانية؛ الصفر (بلا " +
                    "مهلة) مرفوض حتى لا يعلّق البرنامج صامتًا.");
            }

            if (!PgProviderValidation.IsConnectionStringSafe(
                    ApplicationName)
                || ApplicationName.Trim().Length > 63)
            {
                errors.Add(
                    "اسم التطبيق (Application Name) فارغ أو " +
                    "طويل أو يحمل محارف حقن.");
            }

            if (!string.IsNullOrWhiteSpace(SearchPath))
            {
                var schemas = SearchPath.Split(',');
                if (schemas.Any(s =>
                        !PgProviderValidation.IsIdentifier(s.Trim())))
                {
                    errors.Add(
                        "مسار البحث (Search Path) يحمل مخططًا " +
                        "ليس معرّفًا صارمًا صالحًا.");
                }
            }

            return errors;
        }

        public string BuildSafeConnectionString()
        {
            PgProviderValidation.ThrowIfInvalid(
                Validate(), "PostgreSQL");
            var parts = new List<string>
            {
                $"Host={Host.Trim()}",
                $"Port={Port}",
                $"Database={Database.Trim()}",
                $"Username={Username.Trim()}",
                $"SSL Mode={SslMode}",
                $"Pooling={(Pooling ? "True" : "False")}",
                $"Minimum Pool Size={MinimumPoolSize}",
                $"Maximum Pool Size={MaximumPoolSize}",
                $"Timeout={TimeoutSeconds}",
                $"Command Timeout={CommandTimeoutSeconds}",
                $"Application Name={ApplicationName.Trim()}"
                // بلا Password عمدًا: تُحقن القيمة وقت التشغيل
                // من SecretReference خارج هذه السلسلة تمامًا.
            };
            if (!string.IsNullOrWhiteSpace(SearchPath))
                parts.Add($"Search Path={SearchPath.Trim()}");
            return string.Join(";", parts);
        }

        public string RedactedSummary() =>
            $"PostgreSQL(host={Host?.Trim()}, port={Port}, " +
            $"db={Database?.Trim()}, ssl={SslMode}, " +
            $"secretSource={SecretSource})";

        // لا اسم مستخدم ولا مرجع سرّ في أي طباعة افتراضية.
        public override string ToString() => RedactedSummary();
    }

    /// <summary>حزمة في خطة Npgsql؛ AddInThisChange كاذبة دائمًا هنا.</summary>
    public sealed record NpgsqlPackagePlan(
        string PackageId,
        string VersionPolicy,
        string License,
        bool AddInThisChange,
        string Purpose);

    /// <summary>خطوة اعتماد Npgsql؛ IsGate فشلها يوقف الاعتماد.</summary>
    public sealed record NpgsqlAdoptionStep(
        int Order,
        string Area,
        string Title,
        string Detail,
        bool IsGate);

    public sealed record NpgsqlAdoptionPlan(
        IReadOnlyList<NpgsqlPackagePlan> Packages,
        IReadOnlyList<NpgsqlAdoptionStep> Steps,
        IReadOnlyList<string> NonGoals);

    /// <summary>
    /// خطة اعتماد Npgsql كوثيقة قرار مرتبة: أي حزمة، بأي سياسة
    /// إصدار/ترخيص، وبأي بوابات — دون إضافة أي حزمة في هذه
    /// الموجة ودون ادّعاء رقم patch لم يُفحص توافقه فعليًا.
    /// </summary>
    public static class NpgsqlAdoptionPlanner
    {
        public static NpgsqlAdoptionPlan Build(
            string efCoreVersion = "9.0.8")
        {
            if (string.IsNullOrWhiteSpace(efCoreVersion)
                || !int.TryParse(
                    efCoreVersion.Trim().Split('.')[0], out var major)
                || major <= 0)
            {
                throw new ArgumentException(
                    "إصدار EF Core الحالي يجب أن يبدأ برقم رئيسي صالح.",
                    nameof(efCoreVersion));
            }

            var packages = new[]
            {
                new NpgsqlPackagePlan(
                    "Npgsql.EntityFrameworkCore.PostgreSQL",
                    $"{major}.x متوافقة مع EF Core " +
                    $"{efCoreVersion.Trim()}؛ يُثبَّت رقم الـpatch " +
                    "الدقيق بعد فحص التوافق الرسمي وقت الاعتماد، " +
                    "لا يُخمَّن هنا.",
                    "PostgreSQL License (حرّة) — تُؤكَّد وتُوثَّق " +
                    "في إشعارات الطرف الثالث عند الإضافة فعليًا.",
                    AddInThisChange: false,
                    "مزوّد EF Core لـPostgreSQL؛ يجلب Npgsql " +
                    "متعديًا فلا تُضاف Npgsql منفصلة إلا لحاجة " +
                    "ADO.NET مباشرة مثبتة."),
                new NpgsqlPackagePlan(
                    "Microsoft.EntityFrameworkCore.Design",
                    "موجودة أصلًا بنفس خط EF Core الحالي؛ لا إضافة.",
                    "MIT",
                    AddInThisChange: false,
                    "أدوات توليد Migrations وقت التطوير فقط " +
                    "(PrivateAssets كما هي)، لا تُشحن للتشغيل.")
            };

            var steps = new List<NpgsqlAdoptionStep>();
            void Add(string area, string title, string detail,
                bool isGate = false) =>
                steps.Add(new NpgsqlAdoptionStep(
                    steps.Count + 1, area, title, detail, isGate));

            Add("الحزم", "فحص التوافق والترخيص قبل أي إضافة",
                "مطابقة خط إصدار Npgsql EF مع EF Core الحالي " +
                "من مصدر الحزمة الرسمي، وتوثيق الترخيص الحر في " +
                "إشعارات الطرف الثالث؛ لا حزمة في هذه الموجة.",
                isGate: true);
            Add("الحزم", "إضافة الحزمة في تغيير منفصل معتمد",
                "PackageReference واحدة لـ" +
                "Npgsql.EntityFrameworkCore.PostgreSQL، وبناء " +
                "واختبار على ويندوز المكتب قبل أي ربط تشغيل.");
            Add("التجريد", "PostgreSQL هي الافتراضية",
                "UseNpgsql هو مسار التشغيل الأساسي، وغياب " +
                "إعداده أو سرّه خطأ صريح يوقف البدء؛ SQLite " +
                "للاستيراد واللقطة والاختبار فقط ولا سقوط إليها.",
                isGate: true);
            Add("الأسرار", "حقن السرّ وقت التشغيل من مرجعه فقط",
                "القيمة من متغير بيئة/مخزن محمي إلى منشئ سلسلة " +
                "Npgsql في الذاكرة؛ لا ملف إعداد ولا مستودع ولا " +
                "سجل ولا رسالة خطأ تحملها، والتنقيح دفاع أخير.",
                isGate: true);
            Add("الترحيلات", "Migrations منفصلة لكل مزوّد",
                "تجميع/مجلد Migrations خاص بـPostgreSQL؛ " +
                "ترحيلات SQLite الحالية لا تُعاد كتابتها ولا " +
                "تُشارك، لأن SQL والأنواع يختلفان بين المزوّدين.",
                isGate: true);
            Add("النموذج", "حسم فروق الأنواع قبل توليد المخطط",
                "decimal إلى numeric، والتواريخ إلى " +
                "timestamp with time zone بقيم UTC، ورمز " +
                "التزامن: إبقاء Version الحالي أو xmin — قرار " +
                "موثّق واحد لا خلط بينهما في نفس الجدول.");
            Add("المرونة", "إعادة محاولة محدودة للأخطاء العابرة",
                "EnableRetryOnFailure بعدد/مهلة محدودين " +
                "ومعاملات قابلة لإعادة التنفيذ بأمان؛ لا إعادة " +
                "محاولة تخفي خطأ بيانات أو تكسر قيدًا فريدًا.");
            Add("التجربة", "تجربة على PostgreSQL قابل للرمي",
                "قاعدة تجريبية معزولة (لا بيانات حية): إنشاء " +
                "مخطط، نسخ عينة، مطابقة، وقطع اتصال مقصود " +
                "لإثبات سلوك إعادة المحاولة والمهلات.",
                isGate: true);
            Add("النسخ الاحتياطي", "نسخ واستعادة مجرّبة قبل القطع",
                "pg_dump/نسخ خادمي مجدول واستعادة فعلية على " +
                "قاعدة منفصلة والتحقق من الأرصدة بعدها؛ نسخة " +
                "لم تُستعد لا تُعدّ نسخة احتياطية.",
                isGate: true);
            Add("القطع", "قطع بقرار صريح وخطة رجوع",
                "إبقاء SQLite للقراءة مدة الخطة، وبوابات " +
                "التدقيق/الترحيل/المطابقة خضراء، ورجوع موثّق " +
                "قبل أي كتابة إنتاجية على PostgreSQL.",
                isGate: true);

            var nonGoals = new[]
            {
                "لا قاعدة تشغيل SQLite ولا سقوط صامت إليها.",
                "لا تعريض PostgreSQL مباشرة لعملاء الإنترنت؛ API أو VPN.",
                "لا سرّ في إعدادات/مستودع/سجلات، ولا قيمة في النموذج.",
                "لا Migrations مشتركة بين SQLite وPostgreSQL.",
                "لا لمس قاعدة حية ولا AppDbContext في هذه الخطة."
            };

            return new NpgsqlAdoptionPlan(packages, steps, nonGoals);
        }
    }

    /// <summary>
    /// مدخلات فحص الجاهزية: خطتا الاتصال وأعلام تحقق خارجية
    /// يمرّرها المستدعي من أدواته (تدقيق النموذج، خطة الترحيل،
    /// المطابقة، النسخ الاحتياطي...). الفحص لا ينفّذ أيًّا منها.
    /// </summary>
    public sealed record PgProviderReadinessInput(
        DatabaseProviderKind SelectedProvider,
        SqliteConnectionPlan? Sqlite = null,
        PostgresConnectionPlan? Postgres = null,
        bool NpgsqlPackageReferenced = false,
        bool SeparatePostgresMigrationsReady = false,
        bool ModelAuditReady = false,
        bool MigrationPlanExecutable = false,
        bool ReconciliationReady = false,
        bool BackupVerified = false,
        bool RestoreDrillVerified = false,
        bool DisposableTrialConnectionPassed = false);

    /// <summary>
    /// نتيجة فحص واحدة؛ BlocksCutoverOnly تعني: التجربة على
    /// قاعدة قابلة للرمي مسموحة، والقطع الإنتاجي ممنوع حتى تُرفع.
    /// </summary>
    public sealed record PgProviderReadinessFinding(
        string Code,
        PgProviderFindingSeverity Severity,
        string Message,
        bool BlocksCutoverOnly = false);

    public sealed record PgProviderReadinessResult(
        DatabaseProviderKind SelectedProvider,
        IReadOnlyList<PgProviderReadinessFinding> Findings,
        bool IsReadyForTrial,
        bool IsReadyForCutover)
    {
        public int Blockers => Findings.Count(f =>
            f.Severity == PgProviderFindingSeverity.Blocker);

        public int Warnings => Findings.Count(f =>
            f.Severity == PgProviderFindingSeverity.Warning);
    }

    /// <summary>
    /// فحص جاهزية المزوّد المختار على مستويين: تجربة معزولة
    /// أولًا، وقطع إنتاجي ببوابات أشد. PostgreSQL هي الأساس؛
    /// اختيار SQLite للتشغيل مانع صريح لأنه مسار قديم فقط،
    /// ولا قطع قبل التدقيق والمطابقة والنسخ/الاستعادة
    /// واتصال تجريبي ناجح وSSL كامل التحقق.
    /// </summary>
    public static class PostgresProviderReadiness
    {
        public static PgProviderReadinessResult Check(
            PgProviderReadinessInput input)
        {
            ArgumentNullException.ThrowIfNull(input);
            var findings = new List<PgProviderReadinessFinding>();

            void Blocker(string code, string message,
                bool cutoverOnly = false) =>
                findings.Add(new PgProviderReadinessFinding(
                    code, PgProviderFindingSeverity.Blocker,
                    message, cutoverOnly));

            void Warning(string code, string message) =>
                findings.Add(new PgProviderReadinessFinding(
                    code, PgProviderFindingSeverity.Warning, message));

            void Info(string code, string message) =>
                findings.Add(new PgProviderReadinessFinding(
                    code, PgProviderFindingSeverity.Info, message));

            if (input.SelectedProvider == DatabaseProviderKind.Sqlite)
            {
                if (input.Sqlite is null)
                {
                    Blocker("PG-PROVIDER-SQLITE-MISSING",
                        "المزوّد المختار SQLite بلا خطة اتصال.");
                }
                else
                {
                    foreach (var error in input.Sqlite.Validate())
                    {
                        Blocker("PG-PROVIDER-SQLITE-INVALID", error);
                    }

                    if (input.Sqlite.IsInMemory)
                    {
                        Warning("PG-PROVIDER-SQLITE-MEMORY",
                            "قاعدة SQLite في الذاكرة للتجربة فقط، " +
                            "لا لبيانات مكتب حقيقية.");
                    }
                }

                Blocker("PG-PROVIDER-SQLITE-LEGACY-ONLY",
                    "SQLite ليست قاعدة تشغيل بعد قرار " +
                    "PostgreSQL الأساسية؛ مسموحة للاستيراد " +
                    "واللقطة المعزولة والاختبار فقط.");
            }
            else
            {
                if (input.Postgres is null)
                {
                    Blocker("PG-PROVIDER-POSTGRES-MISSING",
                        "المزوّد المختار PostgreSQL بلا خطة اتصال.");
                }
                else
                {
                    foreach (var error in input.Postgres.Validate())
                    {
                        Blocker("PG-PROVIDER-POSTGRES-INVALID", error);
                    }

                    // Require/VerifyCA يكفيان لتجربة معزولة،
                    // ولا يكفيان لقطع على مضيف غير محلي.
                    if (!input.Postgres.IsLocalHost
                        && input.Postgres.SslMode
                            is PgSslModePlan.Require
                                or PgSslModePlan.VerifyCA)
                    {
                        Blocker("PG-PROVIDER-SSL-NOT-VERIFYFULL",
                            "SSL دون VerifyFull على مضيف غير " +
                            "محلي: التجربة مسموحة والقطع ممنوع " +
                            "حتى التحقق الكامل من الشهادة والاسم.",
                            cutoverOnly: true);
                    }
                }

                if (!input.NpgsqlPackageReferenced)
                {
                    Blocker("PG-PROVIDER-NPGSQL-MISSING",
                        "حزمة Npgsql EF غير مرجعة في هذا " +
                        "البناء؛ لا تشغيل PostgreSQL قبل إضافتها.");
                }

                if (!input.SeparatePostgresMigrationsReady)
                {
                    Blocker("PG-PROVIDER-MIGRATIONS-MISSING",
                        "Migrations PostgreSQL المنفصلة غير " +
                        "جاهزة؛ ترحيلات SQLite لا تُشارك.");
                }

                // بوابات القطع فقط: التجربة المعزولة تسبقها أصلًا.
                if (!input.ModelAuditReady)
                {
                    Blocker("PG-PROVIDER-AUDIT-NOT-READY",
                        "تدقيق نموذج PostgreSQL لم يخلُ من الموانع بعد.",
                        cutoverOnly: true);
                }
                if (!input.MigrationPlanExecutable)
                {
                    Blocker("PG-PROVIDER-MIGRATION-PLAN-NOT-EXECUTABLE",
                        "خطة ترحيل SQLite إلى PostgreSQL غير قابلة للتنفيذ بعد.",
                        cutoverOnly: true);
                }
                if (!input.ReconciliationReady)
                {
                    Blocker("PG-PROVIDER-RECONCILIATION-NOT-READY",
                        "مطابقة المصدر والهدف بعد النسخ غير جاهزة.",
                        cutoverOnly: true);
                }
                if (!input.BackupVerified)
                {
                    Blocker("PG-PROVIDER-BACKUP-NOT-VERIFIED",
                        "نسخ احتياطي PostgreSQL غير متحقق منه.",
                        cutoverOnly: true);
                }
                if (!input.RestoreDrillVerified)
                {
                    Blocker("PG-PROVIDER-RESTORE-NOT-DRILLED",
                        "استعادة نسخة احتياطية لم تُجرَّب فعليًا.",
                        cutoverOnly: true);
                }
                if (!input.DisposableTrialConnectionPassed)
                {
                    Blocker("PG-PROVIDER-TRIAL-NOT-PASSED",
                        "اتصال تجريبي على قاعدة قابلة للرمي لم " +
                        "ينجح بعد؛ القطع قبله ممنوع.",
                        cutoverOnly: true);
                }

                Info("PG-PROVIDER-POSTGRES-PRIMARY",
                    "PostgreSQL هي القاعدة الأساسية؛ بوابات " +
                    "القطع الإنتاجي أعلاه تسبق بيع أي عميل.");
            }

            var trialBlockers = findings.Any(f =>
                f.Severity == PgProviderFindingSeverity.Blocker
                && !f.BlocksCutoverOnly);
            var cutoverBlockers = findings.Any(f =>
                f.Severity == PgProviderFindingSeverity.Blocker);

            return new PgProviderReadinessResult(
                input.SelectedProvider,
                findings,
                IsReadyForTrial: !trialBlockers,
                IsReadyForCutover: !cutoverBlockers);
        }
    }
}
