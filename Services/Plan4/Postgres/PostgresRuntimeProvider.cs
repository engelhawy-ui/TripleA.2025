using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// خطة 4 مهمة 61 — مزوّد Npgsql الأساسي.
    /// قرار الباشمهندس 2026-12-28: PostgreSQL قاعدة أساسية
    /// للبيع على سيرفر نديره نحن، وSQLite ليست قاعدة تشغيل.
    /// غياب الإعداد أو السرّ أو تعطيل المزوّد صراحة يوقف
    /// التشغيل برسالة عربية؛ لا سقوط صامت إلى SQLite أبدًا.
    ///
    /// حدود هذا الملف:
    /// - الإعدادات المحفوظة بلا سرّ إطلاقًا؛ سرّ كل جهاز يُحفظ
    ///   مشفرًا بـDPAPI (CurrentUser) في ملف مستقل، ويُحقن في
    ///   سلسلة الاتصال في الذاكرة وقت التشغيل فقط.
    /// - إعادة المحاولة للقراءة والعمليات الـidempotent فقط،
    ///   وبواجهة تسمّي ذلك صراحة؛ لا EnableRetryOnFailure في
    ///   EF لأنه يعيد محاولة الحفظ غير الـidempotent أيضًا.
    /// - مؤشر حالة فعلي: اتصال حقيقي وSELECT بمهلة، ورسائل
    ///   عربية منقّحة لا تحمل سرًّا ولا سلسلة اتصال.
    /// - AppDbContext.OnConfiguring يستهلك هذا المزوّد
    ///   وحده عند غياب خيارات صريحة (اختبار/استيراد قديم).
    /// </summary>

    /// <summary>
    /// إعدادات جهاز واحد لاتصال PostgreSQL. لا خاصية سرّ هنا:
    /// السرّ في <see cref="PostgresDeviceSecretStore"/> وحده.
    /// </summary>
    public sealed record PostgresDeviceSettings(
        bool Enabled = true,
        string Host = "",
        int Port = 5432,
        string Database = "",
        string Username = "",
        PgSslModePlan SslMode = PgSslModePlan.VerifyFull,
        int TimeoutSeconds = 15,
        int CommandTimeoutSeconds = 30,
        int MaximumPoolSize = 20,
        string? SearchPath = null,
        // شهادة CA الخاصة بخادم المكتب (PEM) لـVerifyCA/
        // VerifyFull على LAN: بلا مسارها لا يتحقق Npgsql إلا
        // من مخزن نظام التشغيل، وشهادة خادم داخلي موقعة ذاتيًا
        // تُرفض — وهو الصواب — حتى تُثبَّت CA صراحة هنا.
        string? RootCertificatePath = null)
    {
        /// <summary>تعطيل صريح للاختبار/الترحيل فقط؛ التشغيل يرفضه.</summary>
        public static PostgresDeviceSettings Disabled { get; } =
            new(Enabled: false);

        /// <summary>خطة الاتصال المعتمدة للتحقق وبناء السلسلة الآمنة.</summary>
        public PostgresConnectionPlan ToPlan() => new(
            Host, Database, Username, Port, SslMode,
            PgSecretSource.ProtectedStore,
            SecretReference: PostgresDeviceSecretStore.ReferenceName,
            Pooling: true,
            MinimumPoolSize: 0,
            MaximumPoolSize: MaximumPoolSize,
            TimeoutSeconds: TimeoutSeconds,
            CommandTimeoutSeconds: CommandTimeoutSeconds,
            ApplicationName: "TRIPLE.A",
            SearchPath: SearchPath,
            TrustServerCertificate: false);

        public IReadOnlyList<string> Validate() => ToPlan().Validate();

        public bool IsConfigured => Validate().Count == 0;
    }

    /// <summary>
    /// حفظ/تحميل إعدادات الجهاز (JSON بلا سرّ). غياب الملف
    /// يعني PostgreSQL مفعّلة لكن غير مهيأة بعد (خطأ صريح
    /// عند التشغيل)، وتلفه يُرفض برسالة عربية بدل العمل
    /// بقيم افتراضية تفتح قاعدة غير المقصودة.
    /// </summary>
    public static class PostgresDeviceSettingsStore
    {
        private static readonly JsonSerializerOptions JsonOptions =
            new() { WriteIndented = true };

        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            "TripleA_UserData", "postgres-provider.json");

        public static PostgresDeviceSettings Load(string? path = null)
        {
            path ??= DefaultPath;
            if (!File.Exists(path))
                return new PostgresDeviceSettings();
            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                return JsonSerializer.Deserialize<
                           PostgresDeviceSettings>(json, JsonOptions)
                       ?? throw new InvalidOperationException(
                           "ملف إعدادات PostgreSQL فارغ المحتوى.");
            }
            catch (Exception ex) when (
                ex is JsonException or InvalidOperationException)
            {
                throw new InvalidOperationException(
                    "ملف إعدادات PostgreSQL تالف ولا يُعمل بقيم " +
                    $"افتراضية مكانه: {path}. أصلحه أو احذفه " +
                    "لن يعمل البرنامج على SQLite بديلًا صامتًا.", ex);
            }
        }

        /// <summary>
        /// الإعداد الفعلي لتشغيل سيرفر مُدار/جهاز: ملف الجهاز
        /// أولًا ثم تجاوزات بيئة التشغيل (بلا سرّ فيها؛ السرّ
        /// TRIPLEA_POSTGRES_PASSWORD وحده). هذا ما يستهلكه
        /// AppDbContext وصفحة الحالة، حتى تُدار إعدادات كل
        /// عميل من بيئة السيرفر لا من داخل قاعدة بياناته.
        /// </summary>
        public static PostgresDeviceSettings LoadEffective(
            string? path = null)
        {
            var settings = Load(path);
            string? Env(string name) =>
                Environment.GetEnvironmentVariable(name)?.Trim()
                    is { Length: > 0 } value ? value : null;

            if (Env("TRIPLEA_POSTGRES_ENABLED") is { } enabledText)
            {
                if (!bool.TryParse(enabledText, out var enabled))
                    throw new InvalidOperationException(
                        "TRIPLEA_POSTGRES_ENABLED يجب أن يكون " +
                        "true أو false.");
                settings = settings with { Enabled = enabled };
            }
            if (Env("TRIPLEA_POSTGRES_HOST") is { } host)
                settings = settings with { Host = host };
            if (Env("TRIPLEA_POSTGRES_PORT") is { } portText)
            {
                if (!int.TryParse(portText, out var port))
                    throw new InvalidOperationException(
                        "TRIPLEA_POSTGRES_PORT ليس رقم منفذ صالحًا.");
                settings = settings with { Port = port };
            }
            if (Env("TRIPLEA_POSTGRES_DATABASE") is { } database)
                settings = settings with { Database = database };
            if (Env("TRIPLEA_POSTGRES_USERNAME") is { } username)
                settings = settings with { Username = username };
            if (Env("TRIPLEA_POSTGRES_SSLMODE") is { } sslText)
            {
                if (!Enum.TryParse<PgSslModePlan>(
                        sslText, ignoreCase: true, out var ssl))
                    throw new InvalidOperationException(
                        "TRIPLEA_POSTGRES_SSLMODE غير معروف: "
                        + sslText);
                settings = settings with { SslMode = ssl };
            }
            if (Env("TRIPLEA_POSTGRES_SEARCH_PATH") is { } searchPath)
                settings = settings with { SearchPath = searchPath };
            if (Env("TRIPLEA_POSTGRES_ROOT_CERTIFICATE") is { } cert)
                settings = settings with
                {
                    RootCertificatePath = cert
                };
            return settings;
        }

        public static void Save(
            PostgresDeviceSettings settings, string? path = null)
        {
            ArgumentNullException.ThrowIfNull(settings);
            path ??= DefaultPath;
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(
                temp,
                JsonSerializer.Serialize(settings, JsonOptions),
                Encoding.UTF8);
            File.Move(temp, path, overwrite: true);
        }
    }

    /// <summary>
    /// سرّ PostgreSQL لهذا الجهاز وحده: DPAPI بنطاق المستخدم
    /// الحالي، فلا ينتقل لجهاز أو حساب آخر ولا يُقرأ من ملف
    /// الإعدادات أو المستودع. DPAPI متاح على ويندوز فقط؛ على
    /// غيره يُرفض صراحة ولا يُحفظ السرّ نصًّا صريحًا بديلًا.
    /// </summary>
    public static class PostgresDeviceSecretStore
    {
        public const string ReferenceName = "postgres-device-secret";

        private static readonly byte[] Entropy =
            Encoding.UTF8.GetBytes("TRIPLE.A.Postgres.DeviceSecret.v1");

        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            "TripleA_UserData", "postgres-device-secret.dpapi");

        public static bool HasSecret(string? path = null) =>
            File.Exists(path ?? DefaultPath);

        public static void Save(string secret, string? path = null)
        {
            if (string.IsNullOrEmpty(secret))
                throw new ArgumentException(
                    "سرّ PostgreSQL فارغ؛ لا يُحفظ فراغ مكان سرّ.",
                    nameof(secret));
            if (!OperatingSystem.IsWindows())
                throw new InvalidOperationException(
                    "حفظ سرّ PostgreSQL بـDPAPI متاح على ويندوز " +
                    "فقط؛ لن يُحفظ السرّ نصًّا صريحًا بديلًا.");
            path ??= DefaultPath;
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            byte[] plain = Encoding.UTF8.GetBytes(secret);
            try
            {
                byte[] encrypted = ProtectedData.Protect(
                    plain, Entropy, DataProtectionScope.CurrentUser);
                var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
                File.WriteAllBytes(temp, encrypted);
                File.Move(temp, path, overwrite: true);
            }
            catch (PlatformNotSupportedException ex)
            {
                throw new InvalidOperationException(
                    "حفظ سرّ PostgreSQL بـDPAPI متاح على ويندوز " +
                    "فقط؛ لن يُحفظ السرّ نصًّا صريحًا بديلًا.", ex);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }

        /// <summary>
        /// السرّ المحفوظ أو null إن غاب أو تعذّر فكّه (نُقل من
        /// جهاز/حساب آخر أو تلف): الغياب يُعلن ولا يُخمَّن.
        /// </summary>
        public static string? TryLoad(string? path = null)
        {
            path ??= DefaultPath;
            if (!File.Exists(path) || !OperatingSystem.IsWindows())
                return null;
            try
            {
                byte[] plain = ProtectedData.Unprotect(
                    File.ReadAllBytes(path), Entropy,
                    DataProtectionScope.CurrentUser);
                try
                {
                    return Encoding.UTF8.GetString(plain);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plain);
                }
            }
            catch (Exception ex) when (
                ex is CryptographicException
                    or PlatformNotSupportedException
                    or IOException)
            {
                return null;
            }
        }

        /// <summary>
        /// سرّ التشغيل الفعلي: متغير بيئة السيرفر المُدار
        /// TRIPLEA_POSTGRES_PASSWORD أولًا، ثم DPAPI الجهاز.
        /// لا يُسجَّل ولا يُعرض في أي رسالة.
        /// </summary>
        public static string? TryLoadEffective(string? path = null)
        {
            var fromEnvironment = Environment
                .GetEnvironmentVariable("TRIPLEA_POSTGRES_PASSWORD");
            return string.IsNullOrEmpty(fromEnvironment)
                ? TryLoad(path)
                : fromEnvironment;
        }

        public static void Clear(string? path = null)
        {
            path ??= DefaultPath;
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    public enum PostgresStatusState
    {
        /// <summary>معطَّل صراحة: التشغيل مرفوض، لا بديل SQLite.</summary>
        Disabled,
        /// <summary>مفعَّل لكن الإعداد ناقص/غير صالح أو بلا سرّ.</summary>
        NotConfigured,
        Ready,
        AuthenticationFailed,
        DatabaseMissing,
        SslFailed,
        Timeout,
        Unreachable
    }

    /// <summary>حالة اتصال فعلية لعرضها مؤشرًا؛ بلا سرّ ولا سلسلة.</summary>
    public sealed record PostgresStatus(
        PostgresStatusState State,
        string ArabicMessage,
        string? ServerVersion = null,
        long? LatencyMilliseconds = null)
    {
        public bool IsReady => State == PostgresStatusState.Ready;
    }

    /// <summary>تعذّر الوصول بعد إعادة المحاولات المسموحة، برسالة عربية.</summary>
    public sealed class PostgresUnavailableException : Exception
    {
        public PostgresUnavailableException(
            string message, Exception? inner = null)
            : base(message, inner)
        {
        }
    }

    /// <summary>خيارات إعادة محاولة محدودة للقراءة/idempotent فقط.</summary>
    public sealed record PostgresRetryOptions(
        int MaxAttempts = 3,
        int InitialDelayMilliseconds = 250,
        int MaxDelayMilliseconds = 4000)
    {
        public void Validate()
        {
            if (MaxAttempts is < 1 or > 5)
                throw new ArgumentOutOfRangeException(
                    nameof(MaxAttempts),
                    "عدد محاولات PostgreSQL بين 1 و5.");
            if (InitialDelayMilliseconds < 0
                || MaxDelayMilliseconds < InitialDelayMilliseconds
                || MaxDelayMilliseconds > 30000)
                throw new ArgumentOutOfRangeException(
                    nameof(MaxDelayMilliseconds),
                    "مهلات إعادة المحاولة غير صالحة.");
        }
    }

    public static class PostgresRuntimeProvider
    {
        /// <summary>
        /// المزوّد المختار فعليًا: PostgreSQL دائمًا.
        /// التعطيل الصريح أو الإعداد الفاسد خطأ يُعلن ويوقف
        /// التشغيل؛ لا سقوط صامت إلى SQLite بأي حال.
        /// </summary>
        public static DatabaseProviderKind ResolveProviderKind(
            PostgresDeviceSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            if (!settings.Enabled)
                throw new InvalidOperationException(
                    "PostgreSQL معطَّلة صراحة في الإعدادات، وهي " +
                    "القاعدة الأساسية؛ لن يعمل البرنامج على " +
                    "SQLite بديلًا. فعّل PostgreSQL وهيّئ " +
                    "إعداد السيرفر وسرّه.");
            var errors = settings.Validate();
            if (errors.Count > 0)
                throw new InvalidOperationException(
                    "إعداد PostgreSQL غير مكتمل أو غير صالح، " +
                    "ولن يُستبدل بـSQLite صامتًا: "
                    + string.Join("؛ ", errors));
            return DatabaseProviderKind.PostgreSql;
        }

        /// <summary>
        /// إعداد وسرّ التشغيل الفعليان أو خطأ عربي صريح.
        /// نقطة واحدة يستهلكها AppDbContext حتى لا تتفرع
        /// قواعد «من أين يأتي الإعداد والسرّ» بين الشاشات.
        /// </summary>
        public static (PostgresDeviceSettings Settings, string Secret)
            RequireEffectiveConfiguration()
        {
            var settings = PostgresDeviceSettingsStore.LoadEffective();
            ResolveProviderKind(settings);
            var secret = PostgresDeviceSecretStore.TryLoadEffective();
            if (string.IsNullOrEmpty(secret))
                throw new InvalidOperationException(
                    "سرّ PostgreSQL غير مهيأ: ضعه في متغير بيئة " +
                    "السيرفر TRIPLEA_POSTGRES_PASSWORD أو احفظ " +
                    "سرّ هذا الجهاز بـDPAPI من صفحة PostgreSQL. " +
                    "لن يعمل البرنامج على SQLite بديلًا.");
            return (settings, secret);
        }

        /// <summary>
        /// سلسلة اتصال كاملة في الذاكرة: خطة آمنة بلا سرّ ثم
        /// حقن سرّ الجهاز عبر منشئ Npgsql. لا تُسجَّل ولا
        /// تُحفظ؛ الملخص المنقّح وحده صالح للعرض.
        /// </summary>
        public static string BuildConnectionString(
            PostgresDeviceSettings settings, string secret)
        {
            ArgumentNullException.ThrowIfNull(settings);
            if (string.IsNullOrEmpty(secret))
                throw new InvalidOperationException(
                    "سرّ PostgreSQL لهذا الجهاز غير محفوظ؛ " +
                    "احفظه من صفحة PostgreSQL قبل الاتصال.");
            var plan = settings.ToPlan();
            var errors = plan.Validate();
            if (errors.Count > 0)
                throw new InvalidOperationException(
                    "إعداد PostgreSQL غير صالح: "
                    + string.Join("؛ ", errors));

            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = plan.Host.Trim(),
                Port = plan.Port,
                Database = plan.Database.Trim(),
                Username = plan.Username.Trim(),
                Password = secret,
                SslMode = plan.SslMode switch
                {
                    PgSslModePlan.Disable => SslMode.Disable,
                    PgSslModePlan.Prefer => SslMode.Prefer,
                    PgSslModePlan.Require => SslMode.Require,
                    PgSslModePlan.VerifyCA => SslMode.VerifyCA,
                    _ => SslMode.VerifyFull
                },
                Pooling = plan.Pooling,
                MinPoolSize = plan.MinimumPoolSize,
                MaxPoolSize = plan.MaximumPoolSize,
                Timeout = plan.TimeoutSeconds,
                CommandTimeout = plan.CommandTimeoutSeconds,
                ApplicationName = plan.ApplicationName.Trim(),
                // لا تجاوز شهادة أبدًا من هذا المسار: التحقق
                // الكامل هو الأصل على LAN، وأي تخفيف قرار
                // إعداد SSL نفسه لا تجاوز صامت فوقه.
            };
            if (!string.IsNullOrWhiteSpace(plan.SearchPath))
                builder.SearchPath = plan.SearchPath.Trim();
            if (!string.IsNullOrWhiteSpace(
                    settings.RootCertificatePath))
            {
                var rootCert = settings.RootCertificatePath.Trim();
                if (!File.Exists(rootCert))
                    throw new InvalidOperationException(
                        "ملف شهادة CA لخادم PostgreSQL غير موجود: "
                        + rootCert + "؛ لن يُتجاوز التحقق من "
                        + "الشهادة صامتًا مكانه.");
                builder.RootCertificate = rootCert;
            }
            return builder.ConnectionString;
        }

        public static NpgsqlConnection CreateConnection(
            PostgresDeviceSettings settings, string secret) =>
            new(BuildConnectionString(settings, secret));

        /// <summary>
        /// ربط EF Core بالمزوّد الثاني. بلا EnableRetryOnFailure
        /// عمدًا: إعادة المحاولة محكومة بواجهة القراءة/
        /// idempotent أدناه، لا بحفظ قد يتكرر أثره.
        /// </summary>
        public static DbContextOptions<TContext> CreateDbContextOptions<
            TContext>(PostgresDeviceSettings settings, string secret,
            Func<PostgresSessionIdentity?>? sessionIdentity = null)
            where TContext : DbContext
        {
            var builder = new DbContextOptionsBuilder<TContext>();
            Configure(builder, settings, secret, sessionIdentity);
            return builder.Options;
        }

        public static void Configure(
            DbContextOptionsBuilder builder,
            PostgresDeviceSettings settings, string secret,
            Func<PostgresSessionIdentity?>? sessionIdentity = null)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.UseNpgsql(
                BuildConnectionString(settings, secret),
                npgsql =>
                {
                    npgsql.CommandTimeout(
                        settings.CommandTimeoutSeconds);
                    npgsql.MigrationsHistoryTable(
                        "__EFMigrationsHistory", "triplea");
                });
            // نقطة 5: هوية الجلسة (app.user_id/الدور/الاتحاد)
            // تُكتب في كل اتصال فتقرأها سياسات RLS والتدقيق.
            // موصّلة في مسار الإنتاج (AppDbContext من
            // CurrentUserSessionIdentity) وفي مضيف الوسيط
            // (PostgresSessionAmbient)؛ تبقى اختيارية هنا
            // لنداءات التصميم/الترحيل وحدها. تطبيق سكربت
            // RLS على سيرفر قبل بوابات ما قبل الدخول يغلق
            // العمل (فشل مغلق مقصود) — ترتيب التطبيق في
            // docs/CLAUDE-FIX-5-SERVER-SECURITY.md.
            if (sessionIdentity != null)
                builder.AddInterceptors(
                    InterceptorFor(sessionIdentity));
        }

        // معترض واحد لكل مزوّد هوية ثابت: OnConfiguring
        // يعمل مع كل DbContext، ومعترض جديد كل مرة يجعل
        // خيارات EF مختلفة فيتكاثر مزوّد الخدمة الداخلي
        // (تحذير ManyServiceProvidersCreatedWarning وتسرب
        // ذاكرة). مرّر دالة ثابتة (طريقة static أو
        // PostgresSessionAmbient.Provider) لا lambda جديدة
        // كل نداء، وإلا تراكمت مداخل بلا فائدة.
        private static readonly ConcurrentDictionary<
            Func<PostgresSessionIdentity?>,
            PostgresSessionContextInterceptor> Interceptors =
            new();

        private static PostgresSessionContextInterceptor
            InterceptorFor(
                Func<PostgresSessionIdentity?> sessionIdentity) =>
            Interceptors.GetOrAdd(
                sessionIdentity,
                static identity =>
                    new PostgresSessionContextInterceptor(
                        identity));

        /// <summary>
        /// فحص حالة فعلي بمؤشر: اتصال وSELECT بمهلة الإعداد.
        /// لا يرمي لتعذّر الوصول؛ يعيد حالة عربية مصنفة.
        /// الإلغاء من المستدعي وحده يمرّ كما هو.
        /// </summary>
        public static async Task<PostgresStatus> CheckStatusAsync(
            PostgresDeviceSettings settings, string? secret,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(settings);
            if (!settings.Enabled)
                return new PostgresStatus(
                    PostgresStatusState.Disabled,
                    "PostgreSQL معطَّلة صراحة وهي القاعدة " +
                    "الأساسية؛ التشغيل مرفوض ولا بديل SQLite.");
            var errors = settings.Validate();
            if (errors.Count > 0)
                return new PostgresStatus(
                    PostgresStatusState.NotConfigured,
                    "إعداد PostgreSQL غير مكتمل: "
                    + string.Join("؛ ", errors));
            if (string.IsNullOrEmpty(secret))
                return new PostgresStatus(
                    PostgresStatusState.NotConfigured,
                    "سرّ PostgreSQL لهذا الجهاز غير محفوظ بعد؛ " +
                    "احفظه بـDPAPI من هذه الصفحة.");

            var stopwatch = Stopwatch.StartNew();
            using var timeout = CancellationTokenSource
                .CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(
                TimeSpan.FromSeconds(settings.TimeoutSeconds + 5));
            try
            {
                await using var connection =
                    CreateConnection(settings, secret);
                await connection.OpenAsync(timeout.Token)
                    .ConfigureAwait(false);
                await using var command = new NpgsqlCommand(
                    "SELECT current_setting('server_version')",
                    connection);
                var version = (string?)await command
                    .ExecuteScalarAsync(timeout.Token)
                    .ConfigureAwait(false);
                stopwatch.Stop();
                return new PostgresStatus(
                    PostgresStatusState.Ready,
                    $"متصل بـPostgreSQL على {settings.Host.Trim()}:" +
                    $"{settings.Port} قاعدة {settings.Database.Trim()} " +
                    $"(SSL: {settings.SslMode}).",
                    version, stopwatch.ElapsedMilliseconds);
            }
            catch (OperationCanceledException)
                when (!cancellationToken.IsCancellationRequested)
            {
                return new PostgresStatus(
                    PostgresStatusState.Timeout,
                    $"انتهت مهلة الاتصال بـPostgreSQL " +
                    $"({settings.TimeoutSeconds} ثانية)؛ تحقق من " +
                    "الخادم والشبكة المحلية ثم أعد الفحص.");
            }
            catch (Exception ex)
            {
                return ClassifyFailure(settings, ex);
            }
        }

        private static PostgresStatus ClassifyFailure(
            PostgresDeviceSettings settings, Exception ex)
        {
            var detail = PgConnectionStringSafety.Redact(ex.Message);
            if (ex is PostgresException pg)
            {
                return pg.SqlState switch
                {
                    "28P01" or "28000" => new PostgresStatus(
                        PostgresStatusState.AuthenticationFailed,
                        "رفض PostgreSQL بيانات الدخول؛ راجع اسم " +
                        "المستخدم وسرّ هذا الجهاز المحفوظ."),
                    "3D000" => new PostgresStatus(
                        PostgresStatusState.DatabaseMissing,
                        $"قاعدة {settings.Database.Trim()} غير " +
                        "موجودة على الخادم؛ أنشئها بأدوار الخادم " +
                        "أولًا (مهمة الأدوار منفصلة)."),
                    _ => new PostgresStatus(
                        PostgresStatusState.Unreachable,
                        "ردّ خادم PostgreSQL بخطأ "
                        + $"({pg.SqlState}): {detail}")
                };
            }
            if (ex is TimeoutException
                || (ex is NpgsqlException npgsql
                    && npgsql.InnerException is TimeoutException))
            {
                return new PostgresStatus(
                    PostgresStatusState.Timeout,
                    $"انتهت مهلة الاتصال بـPostgreSQL " +
                    $"({settings.TimeoutSeconds} ثانية)؛ تحقق من " +
                    "الخادم والشبكة المحلية ثم أعد الفحص.");
            }
            if (ex is AuthenticationException
                || ex.InnerException is AuthenticationException
                || detail.Contains("SSL", StringComparison.OrdinalIgnoreCase)
                || detail.Contains(
                    "certificate", StringComparison.OrdinalIgnoreCase))
            {
                return new PostgresStatus(
                    PostgresStatusState.SslFailed,
                    "فشل تحقق SSL لخادم PostgreSQL؛ الشهادة أو " +
                    "اسم المضيف لا يطابقان المطلوب، ولن يُتجاوز " +
                    $"التحقق صامتًا. التفصيل: {detail}");
            }
            if (ex is SocketException
                || ex.InnerException is SocketException
                || ex is NpgsqlException)
            {
                return new PostgresStatus(
                    PostgresStatusState.Unreachable,
                    $"تعذّر الوصول إلى PostgreSQL على " +
                    $"{settings.Host.Trim()}:{settings.Port}؛ " +
                    $"تحقق أن الخادم يعمل وأن المنفذ مفتوح على " +
                    $"الشبكة المحلية. التفصيل: {detail}");
            }
            return new PostgresStatus(
                PostgresStatusState.Unreachable,
                "تعذّر فحص PostgreSQL: " + detail);
        }

        /// <summary>
        /// إعادة محاولة لعملية قراءة فقط. أي كتابة تمرّ من هنا
        /// خطأ استعمال: الواجهة تسمّي القيد ولا توجد نسخة
        /// عامة بلا قيد.
        /// </summary>
        public static Task<T> ExecuteReadAsync<T>(
            Func<CancellationToken, Task<T>> read,
            PostgresRetryOptions? options = null,
            CancellationToken cancellationToken = default) =>
            ExecuteWithRetryAsync(read, options, cancellationToken);

        /// <summary>
        /// إعادة محاولة لعملية idempotent بمفتاح معلن يجب أن
        /// يفرضه الخادم فعليًا (قيد فريد/مفتاح عملية)، وإلا
        /// فالإعادة قد تكرر الأثر. بلا مفتاح تُرفض.
        /// </summary>
        public static Task<T> ExecuteIdempotentAsync<T>(
            string idempotencyKey,
            Func<CancellationToken, Task<T>> operation,
            PostgresRetryOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
                throw new ArgumentException(
                    "عملية idempotent بلا مفتاح معلن لا تُعاد " +
                    "محاولتها؛ مرّر مفتاحًا يفرضه الخادم بقيد فريد.",
                    nameof(idempotencyKey));
            return ExecuteWithRetryAsync(
                operation, options, cancellationToken);
        }

        private static async Task<T> ExecuteWithRetryAsync<T>(
            Func<CancellationToken, Task<T>> operation,
            PostgresRetryOptions? options,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(operation);
            options ??= new PostgresRetryOptions();
            options.Validate();
            Exception? last = null;
            for (var attempt = 1; attempt <= options.MaxAttempts;
                 attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    return await operation(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (IsTransient(ex))
                {
                    last = ex;
                    if (attempt == options.MaxAttempts)
                        break;
                    var delay = Math.Min(
                        options.MaxDelayMilliseconds,
                        options.InitialDelayMilliseconds
                            * (1 << (attempt - 1)));
                    // اهتزاز بسيط حتى لا تتزامن إعادة أجهزة المكتب.
                    delay += Random.Shared.Next(0, 100);
                    await Task.Delay(delay, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            throw new PostgresUnavailableException(
                $"تعذّر إتمام عملية PostgreSQL بعد " +
                $"{options.MaxAttempts} محاولات؛ تحقق من الخادم " +
                "والشبكة المحلية ثم أعد المحاولة يدويًا. آخر " +
                "خطأ: " + PgConnectionStringSafety.Redact(
                    last?.Message),
                last);
        }

        /// <summary>
        /// عابر فقط: انقطاع اتصال/مهلة/تشبع/تعارض تسلسل أو
        /// قفل ميت. أخطاء البيانات والقيود والمصادقة ليست
        /// عابرة ولا تُعاد.
        /// </summary>
        public static bool IsTransient(Exception ex) => ex switch
        {
            TimeoutException => true,
            SocketException => true,
            PostgresException pg => pg.SqlState is
                "40001" or "40P01" or "53300" or "57P03"
                or "08000" or "08003" or "08006" or "08001"
                or "08004",
            NpgsqlException npgsql => npgsql.IsTransient
                || npgsql.InnerException is TimeoutException
                || npgsql.InnerException is SocketException,
            _ => false
        };
    }
}
