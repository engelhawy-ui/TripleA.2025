using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// خطة 4 مهمة 66 — نسخ PostgreSQL واستعادة تنفّذ فعليًا:
    /// pg_dump بصيغة custom ثم تشفير AES-256-GCM مقطّع بمفتاح
    /// مشتق من عبارة سرّ (PBKDF2) لا تُحفظ في أي ملف، وبيان
    /// manifest ببصمة SHA-256، واستعادة pg_restore بمعاملة
    /// واحدة وتأكيد اسم الهدف، وبنّاء إعداد WAL archiving و
    /// PITR (base backup أسبوعي + أرشيف WAL + recovery target)
    /// وتدوير احتفاظ. السرّ يمرّ لعملية pg_dump عبر متغير بيئة
    /// العملية وحدها، لا في وسائطها ولا في سجل.
    ///
    /// حدود معلنة: جدولة يومية/خارجية (نقل النسخة خارج الخادم)
    /// تشغيل مكتب لا كود هنا؛ عبارة فك التشفير مسؤولية خزنة
    /// المكتب، وضياعها يعني نسخة لا تُفتح — لهذا تُرفض العبارة
    /// القصيرة وتُوثَّق البصمة في البيان للتحقق قبل الاستعادة.
    /// </summary>

    public sealed record PgBackupOptions(
        PostgresDeviceSettings Settings,
        string Secret,
        string OutputDirectory,
        string Passphrase,
        string PgDumpPath = "pg_dump",
        int TimeoutSeconds = 1800);

    public sealed record PgBackupResult(
        string EncryptedFile,
        string ManifestFile,
        string Sha256Hex,
        long EncryptedBytes,
        DateTimeOffset CreatedUtc,
        TimeSpan Duration);

    public sealed record PgRestoreOptions(
        PostgresDeviceSettings Settings,
        string Secret,
        string EncryptedFile,
        string Passphrase,
        string ConfirmDatabaseName,
        string PgRestorePath = "pg_restore",
        int TimeoutSeconds = 1800);

    public sealed record PgRestoreResult(
        string Database,
        TimeSpan Duration,
        int ArchiveEntries);

    /// <summary>قياس RPO/RTO من بروفة استعادة فعلية لا تقدير.</summary>
    public sealed record PgRecoveryMeasurement(
        TimeSpan Rpo,
        TimeSpan Rto,
        DateTimeOffset BackupPointUtc,
        DateTimeOffset RecoveredToUtc,
        DateTimeOffset RestoreFinishedUtc)
    {
        public bool MeetsTargets(TimeSpan maxRpo, TimeSpan maxRto) =>
            Rpo <= maxRpo && Rto <= maxRto;
    }

    public static class PostgresBackupRestore
    {
        private const string Magic = "T3APGBK1";
        private const int ChunkSize = 1024 * 1024;
        private const int Pbkdf2Iterations = 210_000;

        // ---------- نسخ: pg_dump ثم تشفير ثم بيان ----------

        public static async Task<PgBackupResult> BackupAsync(
            PgBackupOptions options,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);
            ValidateSettings(options.Settings, options.Secret);
            ValidatePassphrase(options.Passphrase);
            if (string.IsNullOrWhiteSpace(options.OutputDirectory))
                throw new ArgumentException(
                    "مجلد النسخ الاحتياطي غير محدد.",
                    nameof(options));
            Directory.CreateDirectory(options.OutputDirectory);
            var started = DateTimeOffset.UtcNow;
            var stamp = started.ToString(
                "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var plainPath = Path.Combine(
                options.OutputDirectory,
                $".triplea-{options.Settings.Database.Trim()}-"
                + stamp + ".dump.tmp-"
                + Guid.NewGuid().ToString("N"));
            var encryptedPath = Path.Combine(
                options.OutputDirectory,
                $"triplea-{options.Settings.Database.Trim()}-"
                + stamp + ".dump.enc");
            try
            {
                await RunPgToolAsync(
                    options.PgDumpPath,
                    ConnectionArgs(options.Settings)
                        .Concat(new[]
                        {
                            "-Fc", "--no-password",
                            "-f", plainPath
                        }).ToList(),
                    options.Settings, options.Secret,
                    options.TimeoutSeconds, cancellationToken)
                    .ConfigureAwait(false);
                if (!File.Exists(plainPath)
                    || new FileInfo(plainPath).Length == 0)
                    throw new InvalidOperationException(
                        "pg_dump لم ينتج ملف نسخة؛ النسخ الاحتياطي "
                        + "غير موجود ولا يُعلن ناجحًا.");
                EncryptFile(plainPath, encryptedPath,
                    options.Passphrase);
            }
            finally
            {
                TryDelete(plainPath);
            }

            var sha = Sha256Hex(encryptedPath);
            var manifestPath = encryptedPath + ".manifest.json";
            var manifest = new
            {
                format = "triplea-pg-backup-v1",
                database = options.Settings.Database.Trim(),
                host = options.Settings.Host.Trim(),
                createdUtc = started.ToString(
                    "o", CultureInfo.InvariantCulture),
                encryptedFile = Path.GetFileName(encryptedPath),
                sha256 = sha,
                encryptedBytes = new FileInfo(encryptedPath).Length,
                encryption = "AES-256-GCM chunked, PBKDF2-HMAC-"
                    + $"SHA256 x{Pbkdf2Iterations}",
                restore = "pg_restore --single-transaction "
                    + "--exit-on-error (بعد فك التشفير بعبارة الخزنة)"
            };
            File.WriteAllText(
                manifestPath,
                JsonSerializer.Serialize(manifest,
                    new JsonSerializerOptions
                    { WriteIndented = true }),
                Encoding.UTF8);
            return new PgBackupResult(
                encryptedPath, manifestPath, sha,
                new FileInfo(encryptedPath).Length, started,
                DateTimeOffset.UtcNow - started);
        }

        // ---------- استعادة: تحقق بصمة، فك، pg_restore ----------

        public static async Task<PgRestoreResult> RestoreAsync(
            PgRestoreOptions options,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);
            ValidateSettings(options.Settings, options.Secret);
            ValidatePassphrase(options.Passphrase);
            if (!File.Exists(options.EncryptedFile))
                throw new InvalidOperationException(
                    "ملف النسخة المشفرة غير موجود: "
                    + options.EncryptedFile);
            if (!string.Equals(
                    options.ConfirmDatabaseName?.Trim(),
                    options.Settings.Database.Trim(),
                    StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "تأكيد الاستعادة لا يطابق اسم قاعدة الهدف؛ "
                    + "اكتبه حرفيًا حتى لا تُستعاد نسخة فوق قاعدة "
                    + "غير مقصودة.");
            var manifestPath = options.EncryptedFile
                + ".manifest.json";
            if (File.Exists(manifestPath))
            {
                using var doc = JsonDocument.Parse(
                    File.ReadAllText(manifestPath, Encoding.UTF8));
                if (doc.RootElement.TryGetProperty(
                        "sha256", out var expected)
                    && !string.Equals(
                        expected.GetString(),
                        Sha256Hex(options.EncryptedFile),
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "بصمة ملف النسخة لا تطابق البيان؛ الملف "
                        + "تغيّر أو تلف، والاستعادة مرفوضة.");
            }

            var started = DateTimeOffset.UtcNow;
            var plainPath = Path.Combine(
                Path.GetTempPath(),
                ".triplea-restore-" + Guid.NewGuid().ToString("N")
                + ".dump");
            try
            {
                DecryptFile(options.EncryptedFile, plainPath,
                    options.Passphrase);
                var list = await RunPgToolAsync(
                    options.PgRestorePath,
                    new[] { "--list", plainPath },
                    options.Settings, options.Secret,
                    options.TimeoutSeconds, cancellationToken)
                    .ConfigureAwait(false);
                var entries = list.Split('\n')
                    .Count(line => line.Length > 0
                                   && char.IsDigit(line[0]));
                await RunPgToolAsync(
                    options.PgRestorePath,
                    ConnectionArgs(options.Settings)
                        .Concat(new[]
                        {
                            "--single-transaction",
                            "--exit-on-error",
                            "--no-password",
                            plainPath
                        }).ToList(),
                    options.Settings, options.Secret,
                    options.TimeoutSeconds, cancellationToken)
                    .ConfigureAwait(false);
                return new PgRestoreResult(
                    options.Settings.Database.Trim(),
                    DateTimeOffset.UtcNow - started, entries);
            }
            finally
            {
                TryDelete(plainPath);
            }
        }

        // ---------- WAL / PITR: إعداد مولّد بلا أسرار ----------

        /// <summary>
        /// سطور postgresql.conf لأرشفة WAL: archive_command لا
        /// يكتب فوق ملف موجود أبدًا (test ! -f) حتى لا يضيع
        /// مقطع لازم للاستعادة النقطية.
        /// </summary>
        public static string BuildWalArchiveConfig(
            string archiveDirectory, int archiveTimeoutSeconds = 300)
        {
            var dir = ValidateServerPath(
                archiveDirectory, nameof(archiveDirectory));
            if (archiveTimeoutSeconds is < 60 or > 3600)
                throw new ArgumentOutOfRangeException(
                    nameof(archiveTimeoutSeconds),
                    "مهلة أرشفة WAL بين 60 و3600 ثانية.");
            return string.Join("\n",
                "# TRIPLE.A خطة 4 مهمة 66 — WAL archiving",
                "wal_level = replica",
                "archive_mode = on",
                $"archive_command = 'test ! -f {dir}/%f && "
                    + $"cp %p {dir}/%f'",
                $"archive_timeout = {archiveTimeoutSeconds}s",
                "wal_compression = on",
                "");
        }

        /// <summary>
        /// إعداد استعادة نقطية: يُكتب في postgresql.auto.conf
        /// لقاعدة مستعادة من base backup مع ملف recovery.signal
        /// فارغ بجانبها، ثم يُشغَّل الخادم فيتوقف عند الهدف
        /// ويُرقّى (promote) — لا يُكتب فوق خادم حي أبدًا.
        /// </summary>
        public static string BuildPitrRecoveryConfig(
            string archiveDirectory, DateTimeOffset targetUtc)
        {
            var dir = ValidateServerPath(
                archiveDirectory, nameof(archiveDirectory));
            var target = targetUtc.ToUniversalTime().ToString(
                "yyyy-MM-dd HH:mm:ss.ffffff+00",
                CultureInfo.InvariantCulture);
            return string.Join("\n",
                "# TRIPLE.A خطة 4 مهمة 66 — PITR recovery",
                $"restore_command = 'cp {dir}/%f %p'",
                $"recovery_target_time = '{target}'",
                "recovery_target_action = 'promote'",
                "recovery_target_inclusive = true",
                "");
        }

        /// <summary>أمر base backup الأسبوعي (بلا سرّ في النص).</summary>
        public static string BuildBaseBackupCommand(
            string host, int port, string backupUser,
            string targetDirectory)
        {
            var dir = ValidateServerPath(
                targetDirectory, nameof(targetDirectory));
            if (string.IsNullOrWhiteSpace(host)
                || host.Any(char.IsWhiteSpace)
                || port is < 1 or > 65535
                || !PostgresServerHardening.IsStrictIdentifier(
                    backupUser))
                throw new ArgumentException(
                    "معلمات base backup غير صالحة.");
            return $"pg_basebackup -h {host.Trim()} -p {port} "
                   + $"-U {backupUser} -D {dir} -Ft -z -Xs "
                   + "-P --checkpoint=fast";
        }

        // ---------- تدوير الاحتفاظ ----------

        /// <summary>
        /// يحذف النسخ المشفرة الأقدم من الاحتفاظ مع إبقاء حد
        /// أدنى دائمًا؛ لا يمس إلا ملفات نمطنا وبياناتها.
        /// يعيد أسماء المحذوف.
        /// </summary>
        public static IReadOnlyList<string> PruneBackups(
            string directory, int keepDays, int keepAtLeast,
            DateTimeOffset? nowUtc = null)
        {
            if (keepDays < 1 || keepAtLeast < 1)
                throw new ArgumentOutOfRangeException(
                    nameof(keepDays),
                    "الاحتفاظ يوم واحد ونسخة واحدة على الأقل.");
            if (!Directory.Exists(directory))
                return Array.Empty<string>();
            var now = nowUtc ?? DateTimeOffset.UtcNow;
            var files = Directory
                .EnumerateFiles(directory, "triplea-*.dump.enc")
                .Select(path => new FileInfo(path))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();
            var deleted = new List<string>();
            for (var i = 0; i < files.Count; i++)
            {
                if (i < keepAtLeast)
                    continue;
                if (files[i].LastWriteTimeUtc
                    >= now.UtcDateTime.AddDays(-keepDays))
                    continue;
                TryDelete(files[i].FullName);
                TryDelete(files[i].FullName + ".manifest.json");
                deleted.Add(files[i].Name);
            }
            return deleted;
        }

        // ---------- تشفير مقطّع AES-GCM ----------

        internal static void EncryptFile(
            string plainPath, string encryptedPath, string passphrase)
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            var baseNonce = RandomNumberGenerator.GetBytes(8);
            var key = DeriveKey(passphrase, salt);
            try
            {
                using var input = File.OpenRead(plainPath);
                using var output = File.Create(encryptedPath);
                var header = BuildHeader(salt, baseNonce);
                output.Write(header, 0, header.Length);
                var buffer = new byte[ChunkSize];
                var counter = 0u;
                int read;
                while ((read = input.Read(
                           buffer, 0, buffer.Length)) > 0)
                {
                    var cipher = new byte[read];
                    var tag = new byte[16];
                    using var aes = new AesGcm(key, 16);
                    aes.Encrypt(
                        Nonce(baseNonce, counter),
                        buffer.AsSpan(0, read), cipher, tag,
                        Aad(header, counter));
                    WriteInt32(output, read);
                    output.Write(tag, 0, tag.Length);
                    output.Write(cipher, 0, cipher.Length);
                    counter++;
                }
                WriteInt32(output, 0);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        internal static void DecryptFile(
            string encryptedPath, string plainPath, string passphrase)
        {
            using var input = File.OpenRead(encryptedPath);
            var header = new byte[8 + 16 + 8 + 4];
            if (input.Read(header, 0, header.Length)
                    != header.Length
                || Encoding.ASCII.GetString(header, 0, 8) != Magic)
                throw new InvalidOperationException(
                    "ملف النسخة ليس بصيغة TRIPLE.A المشفرة "
                    + "المعروفة؛ فك التشفير مرفوض.");
            var salt = header.AsSpan(8, 16).ToArray();
            var baseNonce = header.AsSpan(24, 8).ToArray();
            var iterations = BitConverter.ToInt32(header, 32);
            if (iterations is < 100_000 or > 2_000_000)
                throw new InvalidOperationException(
                    "معلمات تشفير النسخة خارج الحدود المقبولة.");
            var key = DeriveKey(passphrase, salt, iterations);
            try
            {
                using var output = File.Create(plainPath);
                var counter = 0u;
                while (true)
                {
                    var length = ReadInt32(input);
                    if (length == 0)
                        break;
                    if (length < 0 || length > ChunkSize)
                        throw new InvalidOperationException(
                            "مقطع نسخة مشفرة بطول غير صالح؛ الملف "
                            + "تالف أو مُعبث به.");
                    var tag = ReadExact(input, 16);
                    var cipher = ReadExact(input, length);
                    var plain = new byte[length];
                    using var aes = new AesGcm(key, 16);
                    try
                    {
                        aes.Decrypt(
                            Nonce(baseNonce, counter), cipher,
                            tag, plain, Aad(header, counter));
                    }
                    catch (CryptographicException ex)
                    {
                        throw new InvalidOperationException(
                            "فشل فك تشفير النسخة: عبارة السرّ "
                            + "غير صحيحة أو الملف مُعبث به؛ "
                            + "الاستعادة توقفت.", ex);
                    }
                    output.Write(plain, 0, plain.Length);
                    counter++;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        private static byte[] BuildHeader(
            byte[] salt, byte[] baseNonce)
        {
            var header = new byte[8 + 16 + 8 + 4];
            Encoding.ASCII.GetBytes(Magic).CopyTo(header, 0);
            salt.CopyTo(header, 8);
            baseNonce.CopyTo(header, 24);
            BitConverter.GetBytes(Pbkdf2Iterations)
                .CopyTo(header, 32);
            return header;
        }

        private static byte[] Nonce(byte[] baseNonce, uint counter)
        {
            var nonce = new byte[12];
            baseNonce.CopyTo(nonce, 0);
            nonce[8] = (byte)(counter >> 24);
            nonce[9] = (byte)(counter >> 16);
            nonce[10] = (byte)(counter >> 8);
            nonce[11] = (byte)counter;
            return nonce;
        }

        private static byte[] Aad(byte[] header, uint counter)
        {
            var aad = new byte[header.Length + 4];
            header.CopyTo(aad, 0);
            aad[header.Length] = (byte)(counter >> 24);
            aad[header.Length + 1] = (byte)(counter >> 16);
            aad[header.Length + 2] = (byte)(counter >> 8);
            aad[header.Length + 3] = (byte)counter;
            return aad;
        }

        private static byte[] DeriveKey(
            string passphrase, byte[] salt,
            int iterations = Pbkdf2Iterations) =>
            Rfc2898DeriveBytes.Pbkdf2(
                passphrase, salt, iterations,
                HashAlgorithmName.SHA256, 32);

        // ---------- تشغيل أدوات PG ----------

        private static List<string> ConnectionArgs(
            PostgresDeviceSettings settings) => new()
        {
            "-h", settings.Host.Trim(),
            "-p", settings.Port.ToString(
                CultureInfo.InvariantCulture),
            "-U", settings.Username.Trim(),
            "-d", settings.Database.Trim()
        };

        private static async Task<string> RunPgToolAsync(
            string executable, IReadOnlyList<string> args,
            PostgresDeviceSettings settings, string secret,
            int timeoutSeconds, CancellationToken cancellationToken)
        {
            var start = new ProcessStartInfo
            {
                FileName = executable,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in args)
                start.ArgumentList.Add(arg);
            // السرّ في بيئة العملية فقط؛ لا يظهر في قائمة
            // العمليات ولا في أي رسالة خطأ من هنا.
            start.Environment["PGPASSWORD"] = secret;
            start.Environment["PGSSLMODE"] = settings.SslMode switch
            {
                PgSslModePlan.Disable => "disable",
                PgSslModePlan.Prefer => "prefer",
                PgSslModePlan.Require => "require",
                PgSslModePlan.VerifyCA => "verify-ca",
                _ => "verify-full"
            };
            if (!string.IsNullOrWhiteSpace(
                    settings.RootCertificatePath))
                start.Environment["PGSSLROOTCERT"] =
                    settings.RootCertificatePath.Trim();
            start.Environment["PGCONNECT_TIMEOUT"] =
                settings.TimeoutSeconds.ToString(
                    CultureInfo.InvariantCulture);

            using var process = new Process { StartInfo = start };
            try
            {
                process.Start();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"تعذّر تشغيل أداة PostgreSQL «{executable}»؛ "
                    + "تحقق من تثبيت أدوات العميل ومسارها.", ex);
            }
            using var timeout = CancellationTokenSource
                .CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(
                TimeSpan.FromSeconds(timeoutSeconds));
            var stdoutTask = process.StandardOutput.ReadToEndAsync(
                timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(
                timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch { /* العملية انتهت أصلًا */ }
                if (cancellationToken.IsCancellationRequested)
                    throw;
                throw new InvalidOperationException(
                    $"انتهت مهلة أداة PostgreSQL «{executable}» "
                    + $"({timeoutSeconds} ثانية) وقُتلت العملية؛ "
                    + "لا نسخة نصف مكتملة تُعلن ناجحة.");
            }
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new InvalidOperationException(
                    $"فشلت أداة PostgreSQL «{executable}» "
                    + $"(رمز {process.ExitCode}): "
                    + PgConnectionStringSafety.Redact(
                        stderr.Trim()));
            return stdout;
        }

        // ---------- تحقق ومساعدات ----------

        private static void ValidateSettings(
            PostgresDeviceSettings settings, string secret)
        {
            ArgumentNullException.ThrowIfNull(settings);
            if (!settings.Enabled)
                throw new InvalidOperationException(
                    "PostgreSQL غير مفعَّل صراحة؛ النسخ/الاستعادة "
                    + "لا يفعّله ضمنيًا.");
            var errors = settings.Validate();
            if (errors.Count > 0)
                throw new InvalidOperationException(
                    "إعداد PostgreSQL غير صالح: "
                    + string.Join("؛ ", errors));
            if (string.IsNullOrEmpty(secret))
                throw new InvalidOperationException(
                    "سرّ PostgreSQL لهذا الجهاز غير محفوظ.");
        }

        private static void ValidatePassphrase(string passphrase)
        {
            if (string.IsNullOrEmpty(passphrase)
                || passphrase.Length < 12)
                throw new ArgumentException(
                    "عبارة سرّ تشفير النسخة قصيرة؛ 12 محرفًا على "
                    + "الأقل ومن خزنة المكتب، فلا نسخة بلا حماية "
                    + "ولا عبارة تُخترع هنا.");
        }

        private static string ValidateServerPath(
            string path, string paramName)
        {
            if (string.IsNullOrWhiteSpace(path)
                || path.IndexOfAny(new[]
                    { '\'', '"', ';', '\r', '\n', '%' }) >= 0)
                throw new ArgumentException(
                    "مسار خادم غير صالح لإعداد WAL/PITR: " + path,
                    paramName);
            return path.Trim().TrimEnd('/');
        }

        internal static string Sha256Hex(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream))
                .ToLowerInvariant();
        }

        private static void WriteInt32(Stream stream, int value) =>
            stream.Write(BitConverter.GetBytes(value), 0, 4);

        private static int ReadInt32(Stream stream) =>
            BitConverter.ToInt32(ReadExact(stream, 4), 0);

        private static byte[] ReadExact(Stream stream, int count)
        {
            var buffer = new byte[count];
            var offset = 0;
            while (offset < count)
            {
                var read = stream.Read(
                    buffer, offset, count - offset);
                if (read == 0)
                    throw new InvalidOperationException(
                        "ملف نسخة مشفرة مقطوع؛ فك التشفير مرفوض.");
                offset += read;
            }
            return buffer;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // بقايا مؤقتة موسومة؛ لا تحجب نتيجة العملية.
            }
        }
    }
}
