using System;
using System.Collections.Generic;
using System.IO;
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
    /// تأمين التحديثات مرحلة أ: بيان إصدار موقّع Ed25519 ورفض
    /// غير الموقّع/المعبث/المرجوع/المنتهي، سياسة روابط التنزيل،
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

        private static TestKey NewTestKey(string role = "primary")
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

        private static string Sha(string text)
            => Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

        private static byte[] DescriptorBytes(
            string version = "v02.18.62",
            string minVersion = "v02.18.00",
            DateTime? issued = null,
            DateTime? expires = null,
            string installerSha = null!,
            long installerSize = 1000)
        {
            var descriptor = new
            {
                schemaVersion = 1,
                version,
                channel = "stable",
                issuedUtc = (issued ?? Now.AddDays(-1)).ToString("o"),
                expiresUtc = (expires ?? Now.AddDays(90)).ToString("o"),
                minVersion,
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

        private static string Sign(TestKey key, byte[] descriptorBytes)
        {
            var signer = new Ed25519Signer();
            signer.Init(true, new Ed25519PrivateKeyParameters(key.PrivateKey, 0));
            signer.BlockUpdate(descriptorBytes, 0, descriptorBytes.Length);
            return JsonSerializer.Serialize(new
            {
                keyId = key.Trusted.KeyId,
                algorithm = "Ed25519",
                signature = Convert.ToBase64String(signer.GenerateSignature()),
            });
        }

        private static UpdateSignature.DescriptorVerdict Verify(
            byte[]? descriptor, string? signature,
            IReadOnlyList<UpdateSignature.TrustedKey> keys,
            string tag = "v02.18.62", string current = "v02.18.61",
            Version? floor = null, IReadOnlyList<string>? revoked = null)
            => UpdateSignature.Verify(
                descriptor, signature, tag, current, floor, Now,
                keys, revoked ?? Array.Empty<string>());

        // ---------- البيان الموقّع ----------

        [Fact]
        public void SignedDescriptor_Verifies_AndBindsAssetHashes()
        {
            TestKey key = NewTestKey();
            byte[] descriptor = DescriptorBytes();
            var verdict = Verify(descriptor, Sign(key, descriptor),
                new[] { key.Trusted });
            Assert.True(verdict.IsVerified, verdict.Error);
            Assert.True(verdict.TryGetAsset(
                "triplea.v02.18.62.exe", out string sha, out long size));
            Assert.Equal(Sha("installer"), sha);
            Assert.Equal(1000, size);
        }

        [Fact]
        public void NoProductionKeys_NotArmed_LegacyPathUnchanged()
        {
            // لا مفاتيح إنتاج مخترعة: التفعيل ينتظر المراسم،
            // وقبلها لا يُرفض تحديث انتقالي غير موقّع
            Assert.Empty(UpdateSignature.ProductionTrustedKeys);
            var verdict = Verify(null, null,
                UpdateSignature.ProductionTrustedKeys);
            Assert.Equal(
                UpdateSignature.DescriptorOutcome.NotArmed, verdict.Outcome);
        }

        [Fact]
        public void Armed_UnsignedRelease_Refused()
        {
            TestKey key = NewTestKey();
            Assert.True(Verify(null, null, new[] { key.Trusted }).IsRefused);
            byte[] descriptor = DescriptorBytes();
            Assert.True(Verify(descriptor, null,
                new[] { key.Trusted }).IsRefused);
            Assert.True(Verify(descriptor, "",
                new[] { key.Trusted }).IsRefused);
        }

        [Fact]
        public void Armed_TamperedDescriptor_Refused()
        {
            TestKey key = NewTestKey();
            byte[] descriptor = DescriptorBytes();
            string signature = Sign(key, descriptor);
            // عبث: بصمة مثبّت أخرى بعد التوقيع
            byte[] tampered = DescriptorBytes(installerSha: Sha("evil"));
            var verdict = Verify(tampered, signature, new[] { key.Trusted });
            Assert.True(verdict.IsRefused);
            Assert.Contains("لا يطابق", verdict.Error);
        }

        [Fact]
        public void Armed_WrongOrUnknownOrRevokedKey_Refused()
        {
            TestKey signer = NewTestKey();
            TestKey other = NewTestKey("rotation");
            byte[] descriptor = DescriptorBytes();
            string signature = Sign(signer, descriptor);
            // موقّع بمفتاح لا يعرفه البرنامج
            Assert.True(Verify(descriptor, signature,
                new[] { other.Trusted }).IsRefused);
            // مفتاح معروف لكن ملغي
            Assert.True(Verify(descriptor, signature,
                new[] { signer.Trusted },
                revoked: new[] { signer.Trusted.KeyId }).IsRefused);
            // مفتاح التدوير الموثوق يوقّع بنجاح (مسار الطوارئ)
            string rotationSignature = Sign(other, descriptor);
            Assert.True(Verify(descriptor, rotationSignature,
                new[] { signer.Trusted, other.Trusted }).IsVerified);
        }

        [Fact]
        public void Armed_ExpiredOrFutureDescriptor_Refused()
        {
            TestKey key = NewTestKey();
            byte[] expired = DescriptorBytes(
                issued: Now.AddDays(-100), expires: Now.AddDays(-10));
            Assert.True(Verify(expired, Sign(key, expired),
                new[] { key.Trusted }).IsRefused);
            byte[] future = DescriptorBytes(
                issued: Now.AddDays(30), expires: Now.AddDays(90));
            Assert.True(Verify(future, Sign(key, future),
                new[] { key.Trusted }).IsRefused);
        }

        [Fact]
        public void Armed_RollbackAndWrongVersion_Refused()
        {
            TestKey key = NewTestKey();
            // بيان لنسخة أخرى غير وسم الإصدار
            byte[] descriptor = DescriptorBytes();
            Assert.True(Verify(descriptor, Sign(key, descriptor),
                new[] { key.Trusted }, tag: "v02.18.63").IsRefused);
            // رجوع: نسخة البيان دون الحد الأدنى المسجل على الجهاز
            Assert.True(Verify(descriptor, Sign(key, descriptor),
                new[] { key.Trusted },
                floor: new Version(2, 18, 63)).IsRefused);
            // الحد نفسه مسموح (إعادة محاولة نفس الإصدار المقبول)
            Assert.True(Verify(descriptor, Sign(key, descriptor),
                new[] { key.Trusted },
                floor: new Version(2, 18, 62)).IsVerified);
            // نسخة ليست أحدث من الحالية
            Assert.True(Verify(descriptor, Sign(key, descriptor),
                new[] { key.Trusted }, current: "v02.18.62").IsRefused);
        }

        [Fact]
        public void Armed_MinVersionAboveCurrent_Refused()
        {
            TestKey key = NewTestKey();
            byte[] descriptor = DescriptorBytes(minVersion: "v02.18.61");
            Assert.True(Verify(descriptor, Sign(key, descriptor),
                new[] { key.Trusted }, current: "v02.18.50").IsRefused);
        }

        [Fact]
        public void DescriptorAssets_MustMatchPublishedRelease()
        {
            TestKey key = NewTestKey();
            byte[] descriptor = DescriptorBytes();
            var verdict = Verify(descriptor, Sign(key, descriptor),
                new[] { key.Trusted });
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
