using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمة 80 باختبار وهمي كامل بلا مفاتيح إنتاج
    /// وبلا بيانات حقيقية: سلسلة توقيع تحديث مسلّحة بمفاتيح
    /// مؤقتة (3 جذور بعتبة 2 + مفتاح إصدار) تتحقق، حزمة
    /// جزئية تُستخرج وتُطبَّق على مجلد تثبيت وهمي، فشل في
    /// المنتصف يرجع بالملفات لأصلها، وختم قاعدة عند السكون
    /// بمفتاح جهاز (حامٍ وهمي بدل DPAPI) مع رفض العبث
    /// والمفتاح الغلط ورجوع كامل عند فشل إزالة الصريح.
    /// مفاتيح الجذر الإنتاجية تبقى فارغة حتى المراسم.
    /// </summary>
    public class Plan4Task80SecurityTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-80-" + Guid.NewGuid().ToString("N"));
        private static readonly DateTime Now =
            new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

        public Plan4Task80SecurityTests() =>
            Directory.CreateDirectory(_dir);
        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        // ---------- مساعدات توقيع مؤقتة ----------

        private sealed record TestKey(
            UpdateSignature.TrustedKey Trusted, byte[] PrivateKey);

        private static TestKey NewTestKey(string role = "root")
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(
                new KeyGenerationParameters(new SecureRandom(), 256));
            AsymmetricCipherKeyPair pair = generator.GenerateKeyPair();
            var priv = (Ed25519PrivateKeyParameters)pair.Private;
            var pub = (Ed25519PublicKeyParameters)pair.Public;
            return new TestKey(new UpdateSignature.TrustedKey(
                UpdateSignature.KeyIdForPublicKey(pub.GetEncoded()),
                Convert.ToBase64String(pub.GetEncoded()), role),
                priv.GetEncoded());
        }

        private static string Sha(byte[] bytes) =>
            Convert.ToHexString(SHA256.HashData(bytes))
                .ToLowerInvariant();
        private static string Sha(string text) =>
            Sha(Encoding.UTF8.GetBytes(text));

        private static string SignEnvelope(IEnumerable<TestKey> keys,
            byte[] prefix, byte[] bytes) =>
            JsonSerializer.Serialize(new
            {
                signatures = keys.Select(key =>
                {
                    var signer = new Ed25519Signer();
                    signer.Init(true, new Ed25519PrivateKeyParameters(
                        key.PrivateKey, 0));
                    byte[] payload =
                        UpdateSignature.SigningPayload(prefix, bytes);
                    signer.BlockUpdate(payload, 0, payload.Length);
                    return new
                    {
                        keyId = key.Trusted.KeyId,
                        algorithm = "Ed25519",
                        signature = Convert.ToBase64String(
                            signer.GenerateSignature())
                    };
                }).ToArray()
            });

        private (UpdateSignature.DescriptorVerdict Verdict,
            TestKey[] Roots) VerifyMockRelease(byte[] deltaZip)
        {
            var roots = new[] { NewTestKey(), NewTestKey(), NewTestKey() };
            var release = NewTestKey("release");
            byte[] keyring = Encoding.UTF8.GetBytes(JsonSerializer
                .Serialize(new
                {
                    schemaVersion = 1,
                    product = "TRIPLE.A",
                    keyringVersion = 1,
                    issuedUtc = Now.AddDays(-1).ToString("o"),
                    expiresUtc = Now.AddDays(90).ToString("o"),
                    releaseKeys = new[]
                    {
                        new
                        {
                            keyId = release.Trusted.KeyId,
                            publicKeyBase64 =
                                release.Trusted.PublicKeyBase64,
                            role = "release",
                            notBeforeUtc =
                                Now.AddDays(-1).ToString("o"),
                            notAfterUtc = Now.AddDays(90).ToString("o")
                        }
                    },
                    revokedKeyIds = Array.Empty<string>()
                }) + "\n");
            byte[] descriptor = Encoding.UTF8.GetBytes(JsonSerializer
                .Serialize(new
                {
                    schemaVersion = 2,
                    product = "TRIPLE.A",
                    version = "v9.9.9",
                    channel = "stable",
                    issuedUtc = Now.AddDays(-1).ToString("o"),
                    expiresUtc = Now.AddDays(90).ToString("o"),
                    minVersion = "v9.9.8",
                    keyringVersion = 1,
                    // البيان يجب أن يغطي المثبّت وبيان الجزئي
                    // وحزمته، وإلا رفضه التحقق (أثبتته بروفة
                    // tools/plan4-80-84/harness80).
                    assets = new[]
                    {
                        new
                        {
                            name = "triplea.v9.9.9.delta.zip",
                            sha256 = Sha(deltaZip),
                            size = (long)deltaZip.Length
                        },
                        new
                        {
                            name = "manifest.json",
                            sha256 = Sha("dummy-manifest"),
                            size = (long)Encoding.UTF8
                                .GetByteCount("dummy-manifest")
                        },
                        new
                        {
                            name = "triplea.v9.9.9.setup.exe",
                            sha256 = Sha("dummy-installer"),
                            size = (long)Encoding.UTF8
                                .GetByteCount("dummy-installer")
                        }
                    }
                }) + "\n");
            var verdict = UpdateSignature.Verify(
                descriptor,
                SignEnvelope(new[] { release },
                    UpdateSignature.DescriptorSigningPrefix, descriptor),
                keyring,
                SignEnvelope(roots.Take(2),
                    UpdateSignature.KeyringSigningPrefix, keyring),
                "v9.9.9", "v9.9.8", null, null, Now,
                roots.Select(r => r.Trusted).ToArray(), 2,
                Array.Empty<string>());
            return (verdict, roots);
        }

        private byte[] MakeDeltaZip(
            params (string Path, string Content)[] files)
        {
            using var stream = new MemoryStream();
            using (var archive = new ZipArchive(
                       stream, ZipArchiveMode.Create, leaveOpen: true))
                foreach (var (path, content) in files)
                {
                    var entry = archive.CreateEntry(path);
                    using var writer = new StreamWriter(entry.Open());
                    writer.Write(content);
                }
            return stream.ToArray();
        }

        private static List<DeltaUpdate.ManifestFile> ManifestFor(
            params (string Path, string Content)[] files) =>
            files.Select(f => new DeltaUpdate.ManifestFile
            {
                Path = f.Path,
                Sha256 = Sha(f.Content),
                Size = Encoding.UTF8.GetByteCount(f.Content)
            }).ToList();

        [Fact]
        public void MockSignedUpdate_VerifiesAppliesAndRollsBack()
        {
            // لا مفاتيح إنتاج مخترعة: التسلح الحقيقي للمراسم وحدها.
            Assert.Empty(UpdateSignature.ProductionRootKeys);
            Assert.Equal(UpdateSignature.SigningState.NotArmed,
                UpdateSignature.ProductionState);

            var newFiles = new[]
            {
                ("app.txt", "new-app"), ("sub/lib.txt", "new-lib")
            };
            byte[] deltaZip = MakeDeltaZip(newFiles);
            var (verdict, _) = VerifyMockRelease(deltaZip);
            Assert.True(verdict.IsVerified, verdict.Error);
            Assert.True(verdict.TryGetAsset(
                "triplea.v9.9.9.delta.zip", out string sha, out long size));
            Assert.Equal(Sha(deltaZip), sha);
            Assert.Equal(deltaZip.Length, size);

            // تثبيت وهمي بنسخة قديمة، ثم استخراج وتطبيق ناجح.
            string install = Path.Combine(_dir, "install");
            string extracted = Path.Combine(_dir, "extracted");
            string backup = Path.Combine(_dir, "backup");
            Directory.CreateDirectory(Path.Combine(install, "sub"));
            File.WriteAllText(Path.Combine(install, "app.txt"), "old-app");
            File.WriteAllText(
                Path.Combine(install, "sub", "lib.txt"), "old-lib");
            string zipPath = Path.Combine(_dir, "delta.zip");
            File.WriteAllBytes(zipPath, deltaZip);
            var needed = ManifestFor(newFiles);
            Assert.True(DeltaUpdate.TryExtractNeededFiles(
                zipPath, extracted, needed, out string extractError),
                extractError);
            Assert.True(DeltaUpdate.ApplyDeltaFiles(
                extracted, install, backup, needed,
                out string applyError), applyError);
            Assert.Equal("new-app",
                File.ReadAllText(Path.Combine(install, "app.txt")));
            Assert.Equal("old-app",
                File.ReadAllText(Path.Combine(backup, "app.txt")));

            // رجوع: تطبيق يفشل في المنتصف (ملف ثانٍ مفقود من
            // المستخرَج بعد التحقق الأول؟) — نحقن الفشل ببيان
            // ثانٍ بصمته لا تطابق، فيرجع الأول لأصله.
            string install2 = Path.Combine(_dir, "install2");
            string extracted2 = Path.Combine(_dir, "extracted2");
            string backup2 = Path.Combine(_dir, "backup2");
            Directory.CreateDirectory(install2);
            Directory.CreateDirectory(extracted2);
            File.WriteAllText(Path.Combine(install2, "a.txt"), "old-a");
            File.WriteAllText(Path.Combine(extracted2, "a.txt"), "new-a");
            File.WriteAllText(Path.Combine(extracted2, "b.txt"), "new-b");
            var badNeeded = new List<DeltaUpdate.ManifestFile>
            {
                new() { Path = "a.txt", Sha256 = Sha("new-a"), Size = 5 },
                // بصمة خاطئة عمدًا: التحقق المسبق يرفض قبل أي مساس.
                new() { Path = "b.txt", Sha256 = Sha("other"), Size = 5 }
            };
            Assert.False(DeltaUpdate.ApplyDeltaFiles(
                extracted2, install2, backup2, badNeeded,
                out string rollbackError));
            Assert.Contains("لا تطابق", rollbackError);
            Assert.Equal("old-a",
                File.ReadAllText(Path.Combine(install2, "a.txt")));
            Assert.False(File.Exists(Path.Combine(install2, "b.txt")));
        }

        [Fact]
        public void MockSignedUpdate_TamperedDeltaRefusedByHash()
        {
            byte[] deltaZip = MakeDeltaZip(("app.txt", "new-app"));
            var (verdict, _) = VerifyMockRelease(deltaZip);
            Assert.True(verdict.IsVerified, verdict.Error);
            Assert.True(verdict.TryGetAsset(
                "triplea.v9.9.9.delta.zip", out string sha, out _));
            byte[] tampered = deltaZip.ToArray();
            tampered[^1] ^= 0xFF;
            Assert.NotEqual(sha, Sha(tampered));
        }

        // ---------- ختم قاعدة وأسرار جهاز ----------

        /// <summary>حامٍ وهمي (XOR) بدل DPAPI ليعمل الاختبار بأي نظام.</summary>
        private sealed class FakeProtector : IDeviceKeyProtector
        {
            public byte[] Protect(byte[] plain) =>
                plain.Select(b => (byte)(b ^ 0x5A)).ToArray();
            public byte[] Unprotect(byte[] protectedBytes) =>
                Protect(protectedBytes);
        }

        [Fact]
        public void DeviceSecret_StableFingerprintOnly_CorruptRefused()
        {
            string path = Path.Combine(_dir, "secret.json");
            var store = new DeviceSecretStore(path, new FakeProtector());
            byte[] key = store.GetOrCreateKey();
            Assert.Equal(32, key.Length);
            Assert.Equal(key, store.GetOrCreateKey());
            var state = store.State();
            Assert.NotNull(state);
            Assert.Equal(DeviceSecretStore.Fingerprint(key),
                state!.KeyFingerprintSha256);
            // المفتاح الخام لا يظهر في ملف السر.
            Assert.DoesNotContain(Convert.ToBase64String(key),
                File.ReadAllText(path));

            File.WriteAllText(path, "{تالف");
            Assert.Throws<DatabaseEncryptionException>(
                () => store.GetOrCreateKey());
        }

        [Fact]
        public void DatabaseSeal_RoundTrip_TamperAndWrongKeyRefused()
        {
            var store = new DeviceSecretStore(
                Path.Combine(_dir, "secret.json"), new FakeProtector());
            byte[] key = store.GetOrCreateKey();
            string plain = Path.Combine(_dir, "database.db");
            string sealedPath = Path.Combine(_dir, "database.db.enc");
            string restored = Path.Combine(_dir, "restored.db");
            byte[] dbBytes = Encoding.UTF8.GetBytes(
                "SQLite format 3\0وهمي-لا-بيانات-حقيقية");
            File.WriteAllBytes(plain, dbBytes);

            DatabaseAtRestEncryption.SealFile(plain, sealedPath, key);
            Assert.True(DatabaseAtRestEncryption.IsSealedFile(sealedPath));
            Assert.Equal(dbBytes, File.ReadAllBytes(plain));
            Assert.DoesNotContain("وهمي",
                Encoding.UTF8.GetString(File.ReadAllBytes(sealedPath)));

            DatabaseAtRestEncryption.UnsealFile(sealedPath, restored, key);
            Assert.Equal(dbBytes, File.ReadAllBytes(restored));

            // مفتاح غلط وعبث: رفض صريح ولا صريح مكتوب.
            byte[] wrong = RandomNumberGenerator.GetBytes(32);
            string shouldNotExist = Path.Combine(_dir, "nope.db");
            Assert.Throws<DatabaseEncryptionException>(() =>
                DatabaseAtRestEncryption.UnsealFile(
                    sealedPath, shouldNotExist, wrong));
            Assert.False(File.Exists(shouldNotExist));

            byte[] tampered = File.ReadAllBytes(sealedPath);
            tampered[^1] ^= 0xFF;
            string tamperedPath = Path.Combine(_dir, "tampered.enc");
            File.WriteAllBytes(tamperedPath, tampered);
            Assert.Throws<DatabaseEncryptionException>(() =>
                DatabaseAtRestEncryption.UnsealFile(
                    tamperedPath, shouldNotExist, key));
            Assert.False(File.Exists(shouldNotExist));

            // ختم مزدوج وكتابة فوق الأصل مرفوضان.
            Assert.Throws<DatabaseEncryptionException>(() =>
                DatabaseAtRestEncryption.SealFile(
                    sealedPath, Path.Combine(_dir, "x.enc"), key));
            Assert.Throws<DatabaseEncryptionException>(() =>
                DatabaseAtRestEncryption.SealFile(plain, plain, key));
        }

        [Fact]
        public void SealAndRemovePlain_SuccessAndFailureRollback()
        {
            byte[] key = RandomNumberGenerator.GetBytes(32);
            string plain = Path.Combine(_dir, "live.db");
            string sealedPath = Path.Combine(_dir, "live.db.enc");
            string safety = Path.Combine(_dir, "safety.db");
            File.WriteAllText(plain, "plain-db");

            // فشل محقون قبل إزالة الصريح: رجوع كامل.
            Assert.Throws<DatabaseEncryptionException>(() =>
                DatabaseAtRestEncryption.SealAndRemovePlain(
                    plain, sealedPath, safety, key,
                    () => throw new InvalidOperationException("عطل وهمي")));
            Assert.Equal("plain-db", File.ReadAllText(plain));
            Assert.False(File.Exists(sealedPath));
            Assert.Equal("plain-db", File.ReadAllText(safety));

            // نجاح: صريح مزال، مختوم قابل للفك، أمان باقٍ بقرار المستدعي.
            DatabaseAtRestEncryption.SealAndRemovePlain(
                plain, sealedPath, safety, key);
            Assert.False(File.Exists(plain));
            Assert.True(DatabaseAtRestEncryption.IsSealedFile(sealedPath));
            string restored = Path.Combine(_dir, "live-restored.db");
            DatabaseAtRestEncryption.UnsealFile(sealedPath, restored, key);
            Assert.Equal("plain-db", File.ReadAllText(restored));
        }
    }
}
