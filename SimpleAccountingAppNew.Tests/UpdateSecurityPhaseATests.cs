using System;
using System.Collections.Generic;
using System.IO;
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
    /// تأمين التحديثات: سلسلة ثقة TUF مصغّرة (عتبة جذر 2 من 3
    /// على سجل مفاتيح يأذن بمفتاح إصدار يوقّع بيان الإصدار)
    /// ورفض غير الموقّع/المعبث/المرجوع/المنتهي/الملغي، سياسة روابط التنزيل،
    /// ومفتاح جهاز قابل للإلغاء. كل المفاتيح هنا مؤقتة للاختبار
    /// فقط — لا مفتاح إنتاج في الكود ولا الاختبارات.
    /// </summary>
    public class UpdateSecurityPhaseATests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-updatesec-" + Guid.NewGuid().ToString("N"));
        private static readonly DateTime Now =
            new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

        public UpdateSecurityPhaseATests() => Directory.CreateDirectory(_dir);
        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        // ---------- مساعدات توقيع اختبارية ----------

        private sealed record TestKey(
            UpdateSignature.TrustedKey Trusted, byte[] PrivateKey);

        private static TestKey NewTestKey(string role = "root")
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new KeyGenerationParameters(new SecureRandom(), 256));
            AsymmetricCipherKeyPair pair = generator.GenerateKeyPair();
            var priv = (Ed25519PrivateKeyParameters)pair.Private;
            var pub = (Ed25519PublicKeyParameters)pair.Public;
            string keyId = UpdateSignature.KeyIdForPublicKey(pub.GetEncoded());
            return new TestKey(
                new UpdateSignature.TrustedKey(
                    keyId, Convert.ToBase64String(pub.GetEncoded()), role),
                priv.GetEncoded());
        }

        /// <summary>سلسلة ثقة اختبارية كاملة: 3 جذور + مفتاح إصدار.</summary>
        private sealed class TestChain
        {
            internal TestKey[] Roots = { NewTestKey(), NewTestKey(), NewTestKey() };
            internal TestKey Release = NewTestKey("release");
            internal UpdateSignature.TrustedKey[] RootKeys
                => Roots.Select(r => r.Trusted).ToArray();
        }

        private static string Sha(string text)
            => Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

        private static byte[] KeyringBytes(
            TestChain chain, int version = 1,
            DateTime? issued = null, DateTime? expires = null,
            DateTime? releaseNotBefore = null,
            DateTime? releaseNotAfter = null,
            string[]? revoked = null, TestKey? releaseKey = null)
        {
            TestKey release = releaseKey ?? chain.Release;
            var keyring = new
            {
                schemaVersion = 1,
                product = "TRIPLE.A",
                keyringVersion = version,
                issuedUtc = (issued ?? Now.AddDays(-1)).ToString("o"),
                expiresUtc = (expires ?? Now.AddDays(90)).ToString("o"),
                releaseKeys = new[]
                {
                    new
                    {
                        keyId = release.Trusted.KeyId,
                        publicKeyBase64 = release.Trusted.PublicKeyBase64,
                        role = "release",
                        notBeforeUtc = (releaseNotBefore ?? Now.AddDays(-1)).ToString("o"),
                        notAfterUtc = (releaseNotAfter ?? Now.AddDays(90)).ToString("o"),
                    },
                },
                revokedKeyIds = revoked ?? Array.Empty<string>(),
            };
            return Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(keyring) + "\n");
        }

        private static byte[] DescriptorBytes(
            string version = "v02.18.62",
            string minVersion = "v02.18.00",
            int keyringVersion = 1,
            DateTime? issued = null,
            DateTime? expires = null,
            string installerSha = null!,
            long installerSize = 1000)
        {
            var descriptor = new
            {
                schemaVersion = 2,
                product = "TRIPLE.A",
                version,
                channel = "stable",
                issuedUtc = (issued ?? Now.AddDays(-1)).ToString("o"),
                expiresUtc = (expires ?? Now.AddDays(90)).ToString("o"),
                minVersion,
                keyringVersion,
                assets = new[]
                {
                    new { name = "triplea.v02.18.62.exe", sha256 = installerSha ?? Sha("installer"), size = installerSize },
                    new { name = "manifest.json", sha256 = Sha("manifest"), size = 200L },
                    new { name = "triplea.v02.18.62.delta.zip", sha256 = Sha("delta"), size = 300L },
                },
            };
            return Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(descriptor) + "\n");
        }

        private static string SignEnvelope(
            IEnumerable<TestKey> keys, byte[] prefix, byte[] bytes)
        {
            var signatures = keys.Select(key =>
            {
                var signer = new Ed25519Signer();
                signer.Init(true,
                    new Ed25519PrivateKeyParameters(key.PrivateKey, 0));
                byte[] payload = UpdateSignature.SigningPayload(prefix, bytes);
                signer.BlockUpdate(payload, 0, payload.Length);
                return new
                {
                    keyId = key.Trusted.KeyId,
                    algorithm = "Ed25519",
                    signature = Convert.ToBase64String(
                        signer.GenerateSignature()),
                };
            }).ToArray();
            return JsonSerializer.Serialize(new { signatures });
        }

        private static string KeyringSig(TestChain chain, byte[] keyring,
            int rootSigners = 2)
            => SignEnvelope(chain.Roots.Take(rootSigners),
                UpdateSignature.KeyringSigningPrefix, keyring);

        private static string DescriptorSig(TestKey key, byte[] descriptor)
            => SignEnvelope(new[] { key },
                UpdateSignature.DescriptorSigningPrefix, descriptor);

        private static UpdateSignature.DescriptorVerdict Verify(
            TestChain chain, byte[]? descriptor, string? descriptorSig,
            byte[]? keyring, string? keyringSig,
            string tag = "v02.18.62", string current = "v02.18.61",
            Version? floor = null, int? keyringFloor = null,
            IReadOnlyList<UpdateSignature.TrustedKey>? roots = null,
            int threshold = 2, string[]? revokedRoots = null)
            => UpdateSignature.Verify(
                descriptor, descriptorSig, keyring, keyringSig,
                tag, current, floor, keyringFloor, Now,
                roots ?? chain.RootKeys, threshold,
                revokedRoots ?? Array.Empty<string>());

        private static UpdateSignature.DescriptorVerdict VerifyValid(
            TestChain chain, byte[]? descriptor = null,
            byte[]? keyring = null)
        {
            byte[] k = keyring ?? KeyringBytes(chain);
            byte[] d = descriptor ?? DescriptorBytes();
            return Verify(chain, d, DescriptorSig(chain.Release, d),
                k, KeyringSig(chain, k));
        }

        // ---------- سلسلة الثقة ----------

        [Fact]
        public void SignedChain_Verifies_AndBindsAssetHashes()
        {
            var chain = new TestChain();
            var verdict = VerifyValid(chain);
            Assert.True(verdict.IsVerified, verdict.Error);
            Assert.Equal(chain.Release.Trusted.KeyId, verdict.KeyId);
            Assert.Equal(1, verdict.KeyringVersion);
            Assert.True(verdict.TryGetAsset(
                "triplea.v02.18.62.exe", out string sha, out long size));
            Assert.Equal(Sha("installer"), sha);
            Assert.Equal(1000, size);
        }

        [Fact]
        public void NoProductionRoots_NotArmed_LegacyPathUnchanged()
        {
            // لا مفاتيح إنتاج مخترعة: التفعيل ينتظر المراسم،
            // وقبلها لا يُرفض تحديث انتقالي غير موقّع
            Assert.Empty(UpdateSignature.ProductionRootKeys);
            var chain = new TestChain();
            var verdict = Verify(chain, null, null, null, null,
                roots: UpdateSignature.ProductionRootKeys,
                threshold: UpdateSignature.ProductionRootThreshold);
            Assert.Equal(
                UpdateSignature.DescriptorOutcome.NotArmed, verdict.Outcome);
        }

        [Fact]
        public void Armed_UnsignedOrMissingPieces_Refused()
        {
            var chain = new TestChain();
            byte[] keyring = KeyringBytes(chain);
            byte[] descriptor = DescriptorBytes();
            string kSig = KeyringSig(chain, keyring);
            string dSig = DescriptorSig(chain.Release, descriptor);
            Assert.True(Verify(chain, null, null, null, null).IsRefused);
            Assert.True(Verify(chain, descriptor, dSig, null, null).IsRefused);
            Assert.True(Verify(chain, descriptor, dSig, keyring, null).IsRefused);
            Assert.True(Verify(chain, null, null, keyring, kSig).IsRefused);
            Assert.True(Verify(chain, descriptor, null, keyring, kSig).IsRefused);
            Assert.True(Verify(chain, descriptor, "", keyring, kSig).IsRefused);
        }

        [Fact]
        public void RootThreshold_OneOrDuplicateOrRevokedRoot_NotEnough()
        {
            var chain = new TestChain();
            byte[] keyring = KeyringBytes(chain);
            byte[] descriptor = DescriptorBytes();
            string dSig = DescriptorSig(chain.Release, descriptor);
            // توقيع جذر واحد لا يكفي (عتبة 2)
            Assert.True(Verify(chain, descriptor, dSig, keyring,
                KeyringSig(chain, keyring, rootSigners: 1)).IsRefused);
            // نفس الجذر مرتين لا يُحسب مرتين
            string duplicate = SignEnvelope(
                new[] { chain.Roots[0], chain.Roots[0] },
                UpdateSignature.KeyringSigningPrefix, keyring);
            Assert.True(Verify(chain, descriptor, dSig, keyring,
                duplicate).IsRefused);
            // جذر ملغي لا يُحسب: 2 توقيع أحدهما ملغي = 1 صالح
            Assert.True(Verify(chain, descriptor, dSig, keyring,
                KeyringSig(chain, keyring),
                revokedRoots: new[] { chain.Roots[0].Trusted.KeyId })
                .IsRefused);
            // الجذر الثالث يعوّض: توقيعا الجذرين غير الملغيين ينجحان
            string survivors = SignEnvelope(
                new[] { chain.Roots[1], chain.Roots[2] },
                UpdateSignature.KeyringSigningPrefix, keyring);
            Assert.True(Verify(chain, descriptor, dSig, keyring, survivors,
                revokedRoots: new[] { chain.Roots[0].Trusted.KeyId })
                .IsVerified);
            // مفتاح جذر غريب لا يُحسب
            TestKey stranger = NewTestKey();
            string foreign = SignEnvelope(
                new[] { chain.Roots[0], stranger },
                UpdateSignature.KeyringSigningPrefix, keyring);
            Assert.True(Verify(chain, descriptor, dSig, keyring,
                foreign).IsRefused);
        }

        [Fact]
        public void MisconfiguredRootSet_RefusedNotSilentlyUnarmed()
        {
            var chain = new TestChain();
            byte[] keyring = KeyringBytes(chain);
            byte[] descriptor = DescriptorBytes();
            string kSig = KeyringSig(chain, keyring);
            string dSig = DescriptorSig(chain.Release, descriptor);
            // جذران فقط: لا نجاة من فقدان واحد
            Assert.True(Verify(chain, descriptor, dSig, keyring, kSig,
                roots: chain.RootKeys.Take(2).ToArray()).IsRefused);
            // عتبة 1: اختراق واحد يكسر الثقة
            Assert.True(Verify(chain, descriptor, dSig, keyring, kSig,
                threshold: 1).IsRefused);
            // عتبة = العدد: فقدان واحد يوقف التحديث
            Assert.True(Verify(chain, descriptor, dSig, keyring, kSig,
                threshold: 3).IsRefused);
            // مفتاح مكرر بمعرّفين
            var duplicated = new[]
            {
                chain.RootKeys[0], chain.RootKeys[0], chain.RootKeys[1],
            };
            Assert.True(Verify(chain, descriptor, dSig, keyring, kSig,
                roots: duplicated).IsRefused);
            // معرّف لا يشتق من مفتاحه (خطأ لصق في المراسم)
            var mismatched = chain.RootKeys.ToArray();
            mismatched[0] = mismatched[0] with { KeyId = "ed25519-0000000000000000" };
            Assert.True(Verify(chain, descriptor, dSig, keyring, kSig,
                roots: mismatched).IsRefused);
        }

        [Fact]
        public void RevokedOrUnknownReleaseKey_Refused_RotationViaKeyring()
        {
            var chain = new TestChain();
            byte[] descriptor = DescriptorBytes();
            string dSig = DescriptorSig(chain.Release, descriptor);
            // إلغاء مفتاح الإصدار بسجل جديد يرفض بيانه فورًا
            byte[] revoking = KeyringBytes(chain,
                revoked: new[] { chain.Release.Trusted.KeyId },
                releaseKey: NewTestKey("release"));
            Assert.True(Verify(chain, descriptor, dSig, revoking,
                KeyringSig(chain, revoking)).IsRefused);
            // مفتاح إصدار غير مأذون في السجل
            TestKey stranger = NewTestKey("release");
            byte[] keyring = KeyringBytes(chain);
            Assert.True(Verify(chain, descriptor,
                DescriptorSig(stranger, descriptor), keyring,
                KeyringSig(chain, keyring)).IsRefused);
            // تدوير: سجل رقم 2 يأذن بمفتاح جديد يوقّع بيانًا مربوطًا به
            TestKey rotated = NewTestKey("release");
            byte[] keyring2 = KeyringBytes(chain, version: 2,
                releaseKey: rotated,
                revoked: new[] { chain.Release.Trusted.KeyId });
            byte[] descriptor2 = DescriptorBytes(keyringVersion: 2);
            var verdict = Verify(chain, descriptor2,
                DescriptorSig(rotated, descriptor2), keyring2,
                KeyringSig(chain, keyring2), keyringFloor: 1);
            Assert.True(verdict.IsVerified, verdict.Error);
            Assert.Equal(2, verdict.KeyringVersion);
        }

        [Fact]
        public void KeyringRollbackExpiredOrMixed_Refused()
        {
            var chain = new TestChain();
            // سجل أقدم من آخر مقبول على الجهاز (إحياء ملغي)
            byte[] keyring = KeyringBytes(chain, version: 1);
            byte[] descriptor = DescriptorBytes();
            Assert.True(Verify(chain, descriptor,
                DescriptorSig(chain.Release, descriptor), keyring,
                KeyringSig(chain, keyring), keyringFloor: 2).IsRefused);
            // سجل منتهي الصلاحية (تجميد)
            byte[] expired = KeyringBytes(chain,
                issued: Now.AddDays(-100), expires: Now.AddDays(-10),
                releaseNotBefore: Now.AddDays(-100),
                releaseNotAfter: Now.AddDays(-10));
            Assert.True(Verify(chain, descriptor,
                DescriptorSig(chain.Release, descriptor), expired,
                KeyringSig(chain, expired)).IsRefused);
            // بيان مربوط بسجل آخر غير المنشور معه (خلط)
            byte[] mixed = DescriptorBytes(keyringVersion: 7);
            Assert.True(Verify(chain, mixed,
                DescriptorSig(chain.Release, mixed), keyring,
                KeyringSig(chain, keyring)).IsRefused);
        }

        [Fact]
        public void ReleaseKeyValidityWindow_Enforced()
        {
            var chain = new TestChain();
            byte[] descriptor = DescriptorBytes(
                issued: Now.AddDays(-1), expires: Now.AddDays(90));
            // مفتاح إصدار ينتهي قبل انتهاء البيان
            byte[] shortLived = KeyringBytes(chain,
                releaseNotAfter: Now.AddDays(30));
            Assert.True(Verify(chain, descriptor,
                DescriptorSig(chain.Release, descriptor), shortLived,
                KeyringSig(chain, shortLived)).IsRefused);
        }

        [Fact]
        public void Armed_TamperedDescriptorOrKeyring_Refused()
        {
            var chain = new TestChain();
            byte[] keyring = KeyringBytes(chain);
            byte[] descriptor = DescriptorBytes();
            string kSig = KeyringSig(chain, keyring);
            string dSig = DescriptorSig(chain.Release, descriptor);
            byte[] tamperedDescriptor =
                DescriptorBytes(installerSha: Sha("evil"));
            Assert.True(Verify(chain, tamperedDescriptor, dSig,
                keyring, kSig).IsRefused);
            // عبث بالسجل بعد توقيع الجذر (إذن بمفتاح آخر)
            byte[] tamperedKeyring = KeyringBytes(chain,
                releaseKey: NewTestKey("release"));
            Assert.True(Verify(chain, descriptor, dSig,
                tamperedKeyring, kSig).IsRefused);
            // توقيع بلا وسم مجال (إعادة استخدام عبر الأغراض)
            var rawSigner = new Ed25519Signer();
            rawSigner.Init(true, new Ed25519PrivateKeyParameters(
                chain.Release.PrivateKey, 0));
            rawSigner.BlockUpdate(descriptor, 0, descriptor.Length);
            string rawSig = JsonSerializer.Serialize(new
            {
                signatures = new[]
                {
                    new
                    {
                        keyId = chain.Release.Trusted.KeyId,
                        algorithm = "Ed25519",
                        signature = Convert.ToBase64String(
                            rawSigner.GenerateSignature()),
                    },
                },
            });
            Assert.True(Verify(chain, descriptor, rawSig,
                keyring, kSig).IsRefused);
        }

        [Fact]
        public void Armed_ExpiredOrFutureDescriptor_Refused()
        {
            var chain = new TestChain();
            byte[] expired = DescriptorBytes(
                issued: Now.AddDays(-100), expires: Now.AddDays(-10));
            Assert.True(VerifyValid(chain, descriptor: expired).IsRefused);
            byte[] future = DescriptorBytes(
                issued: Now.AddDays(30), expires: Now.AddDays(90));
            Assert.True(VerifyValid(chain, descriptor: future).IsRefused);
        }

        [Fact]
        public void Armed_RollbackAndWrongVersion_Refused()
        {
            var chain = new TestChain();
            byte[] keyring = KeyringBytes(chain);
            byte[] descriptor = DescriptorBytes();
            string kSig = KeyringSig(chain, keyring);
            string dSig = DescriptorSig(chain.Release, descriptor);
            Assert.True(Verify(chain, descriptor, dSig, keyring, kSig,
                tag: "v02.18.63").IsRefused);
            Assert.True(Verify(chain, descriptor, dSig, keyring, kSig,
                floor: new Version(2, 18, 63)).IsRefused);
            Assert.True(Verify(chain, descriptor, dSig, keyring, kSig,
                floor: new Version(2, 18, 62)).IsVerified);
            Assert.True(Verify(chain, descriptor, dSig, keyring, kSig,
                current: "v02.18.62").IsRefused);
        }

        [Fact]
        public void Armed_MinVersionAboveCurrent_Refused()
        {
            var chain = new TestChain();
            byte[] descriptor = DescriptorBytes(minVersion: "v02.18.61");
            byte[] keyring = KeyringBytes(chain);
            Assert.True(Verify(chain, descriptor,
                DescriptorSig(chain.Release, descriptor), keyring,
                KeyringSig(chain, keyring), current: "v02.18.50").IsRefused);
        }

        [Fact]
        public void DescriptorAssets_MustMatchPublishedRelease()
        {
            var chain = new TestChain();
            var verdict = VerifyValid(chain);
            Assert.True(verdict.IsVerified, verdict.Error);
            var release = new GitHubRelease
            {
                TagName = "v02.18.62",
                Assets = new[]
                {
                    new GitHubAsset { Name = "triplea.v02.18.62.exe", Size = 1000 },
                    new GitHubAsset { Name = "manifest.json", Size = 200 },
                    new GitHubAsset { Name = "triplea.v02.18.62.delta.zip", Size = 300 },
                    new GitHubAsset { Name = "release-descriptor.json", Size = 500 },
                    new GitHubAsset { Name = "update-keyring.json", Size = 500 },
                },
            };
            Assert.Null(UpdateSignature.ValidateAgainstReleaseAssets(
                verdict.Descriptor!, release));
            release.Assets[0].Size = 999;
            Assert.NotNull(UpdateSignature.ValidateAgainstReleaseAssets(
                verdict.Descriptor!, release));
        }

        [Fact]
        public void RollbackFloor_OnlyIncreases()
        {
            var floor = new UpdateRollbackFloor(
                Path.Combine(_dir, "floor.txt"));
            Assert.Null(floor.Read());
            floor.Record(new Version(2, 18, 62));
            Assert.Equal(new Version(2, 18, 62), floor.Read());
            floor.Record(new Version(2, 18, 60));
            Assert.Equal(new Version(2, 18, 62), floor.Read());
            floor.Record(new Version(2, 18, 70));
            Assert.Equal(new Version(2, 18, 70), floor.Read());
        }

        [Fact]
        public void KeyringFloor_OnlyIncreases()
        {
            var floor = new UpdateKeyringFloor(
                Path.Combine(_dir, "keyring-floor.txt"));
            Assert.Null(floor.Read());
            floor.Record(3);
            Assert.Equal(3, floor.Read());
            floor.Record(2);
            Assert.Equal(3, floor.Read());
            floor.Record(5);
            Assert.Equal(5, floor.Read());
        }

        // ---------- سياسة الروابط ----------

        [Theory]
        [InlineData("https://github.com/ahmedalhawy3/TripleA-Releases/releases/download/v02.18.62/triplea.v02.18.62.exe", true)]
        [InlineData("https://objects.githubusercontent.com/x", true)]
        [InlineData("https://release-assets.githubusercontent.com/x", true)]
        [InlineData("http://github.com/x", false)]
        [InlineData("https://evil.example.com/triplea.v02.18.62.exe", false)]
        [InlineData("https://github.com.evil.example.com/x", false)]
        [InlineData("https://user:pass@github.com/x", false)]
        [InlineData("https://github.com:8443/x", false)]
        [InlineData("ftp://github.com/x", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void PublicDownloadUrlPolicy(string? url, bool allowed)
            => Assert.Equal(allowed,
                UpdateDownloadPolicy.IsAllowedPublicDownloadUrl(url, out _));

        // ---------- مفتاح الجهاز ----------

        private sealed class FakeProtector : IDeviceKeyProtector
        {
            // عكس بسيط للاختبار فقط — الإنتاج DPAPI
            public byte[] Protect(byte[] plain) => Reverse(plain);
            public byte[] Unprotect(byte[] protectedBytes) => Reverse(protectedBytes);
            private static byte[] Reverse(byte[] bytes)
            {
                var copy = (byte[])bytes.Clone();
                Array.Reverse(copy);
                return copy;
            }
        }

        private DeviceUpdateKeyStore NewStore()
            => new(Path.Combine(_dir, "device.json"), new FakeProtector());

        [Fact]
        public void DeviceKey_EnrollmentIsFingerprintOnly_AndStable()
        {
            DeviceUpdateKeyStore store = NewStore();
            var first = store.Enrollment("v02.18.62");
            var second = store.Enrollment("v02.18.62");
            Assert.Equal(first.DeviceId, second.DeviceId);
            Assert.Equal(first.KeyFingerprintSha256, second.KeyFingerprintSha256);
            Assert.Matches("^[0-9a-f]{64}$", first.KeyFingerprintSha256);
            // جهاز جديد بانتظار التسجيل: لا ترويسة قبل تأكيد المسؤول
            Assert.True(store.State().EnrollmentPending);
            Assert.False(store.TryBuildHeaderValue(
                "https://updates.office.example/x", "updates.office.example",
                out _, out string error));
            Assert.Contains("غير مسجل", error);
        }

        [Fact]
        public void DeviceKey_HeaderOnlyToConfiguredPrivateHost()
        {
            DeviceUpdateKeyStore store = NewStore();
            store.MarkEnrolled();
            Assert.True(store.TryBuildHeaderValue(
                "https://updates.office.example/releases/latest",
                "updates.office.example",
                out string header, out string error), error);
            Assert.True(DeviceUpdateKeyStore.TryParseHeaderValue(
                header, out string deviceId, out byte[] rawKey));
            Assert.Equal(store.State().DeviceId, deviceId);
            Assert.Equal(store.State().KeyFingerprintSha256,
                DeviceUpdateKeyStore.FingerprintOf(rawKey));

            // لا يُرسل المفتاح لمضيف عام أو HTTP أو مضيف مخالف
            Assert.False(store.TryBuildHeaderValue(
                "https://github.com/x", "github.com", out _, out _));
            Assert.False(store.TryBuildHeaderValue(
                "http://updates.office.example/x", "updates.office.example",
                out _, out _));
            Assert.False(store.TryBuildHeaderValue(
                "https://other.example/x", "updates.office.example",
                out _, out _));
            Assert.False(store.TryBuildHeaderValue(
                "https://updates.office.example/x", null, out _, out _));
        }

        [Fact]
        public void DeviceKey_RevokedStopsHeader_RotateNeedsReenrollment()
        {
            DeviceUpdateKeyStore store = NewStore();
            store.MarkEnrolled();
            string oldFingerprint = store.State().KeyFingerprintSha256;
            store.MarkRevoked();
            Assert.True(store.State().IsRevoked);
            Assert.False(store.TryBuildHeaderValue(
                "https://updates.office.example/x", "updates.office.example",
                out _, out string error));
            Assert.Contains("ملغي", error);

            var rotated = store.Rotate("v02.18.62");
            Assert.NotEqual(oldFingerprint, rotated.KeyFingerprintSha256);
            Assert.False(store.State().IsRevoked);
            Assert.True(store.State().EnrollmentPending);
            Assert.False(store.TryBuildHeaderValue(
                "https://updates.office.example/x", "updates.office.example",
                out _, out _));
            store.MarkEnrolled();
            Assert.True(store.TryBuildHeaderValue(
                "https://updates.office.example/x", "updates.office.example",
                out _, out _));
        }

        [Fact]
        public void DeviceKey_CorruptOrForeignStore_Regenerates()
        {
            string path = Path.Combine(_dir, "device.json");
            File.WriteAllText(path, "not json at all");
            var store = new DeviceUpdateKeyStore(path, new FakeProtector());
            Assert.False(string.IsNullOrEmpty(store.State().DeviceId));
            Assert.True(store.State().EnrollmentPending);
        }
    }
}
