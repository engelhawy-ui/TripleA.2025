using System;
using System.IO;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// نقطة 7 (مراجعة Claude): بوابة تثبيت التحديث مغلقة
    /// عند التسليح — غير الموقّع أو بصمة فقط لا يمرّ في
    /// الإنتاج المسلّح، وتهيئة ناقصة رفض لا «غير مفعّلة»،
    /// والانتقالي قبل مراسم المفاتيح وحده يمرّ بحكم
    /// NotArmed صريح. مفاتيح الاختبار مؤقتة؛ لا مفتاح
    /// إنتاج وُلّد أو ضُمّن، والتوقيع غير مفعَّل بعد.
    /// </summary>
    public class ClaudePoint7UpdateGateTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-point7-" + Guid.NewGuid().ToString("N"));

        public ClaudePoint7UpdateGateTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private static UpdateSignature.TrustedKey NewRootKey()
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(
                new KeyGenerationParameters(new SecureRandom(), 256));
            AsymmetricCipherKeyPair pair = generator.GenerateKeyPair();
            var pub = (Ed25519PublicKeyParameters)pair.Public;
            return new UpdateSignature.TrustedKey(
                UpdateSignature.KeyIdForPublicKey(pub.GetEncoded()),
                Convert.ToBase64String(pub.GetEncoded()),
                UpdateSignature.RootRole);
        }

        private static UpdateSignature.DescriptorVerdict Verdict(
            UpdateSignature.DescriptorOutcome outcome) =>
            new(outcome, null, null,
                outcome == UpdateSignature.DescriptorOutcome.Refused
                    ? "رفض اختباري صريح."
                    : string.Empty);

        [Fact]
        public void Production_StillNotArmed_NoKeysInvented()
        {
            // حد صريح: لا ادعاء تفعيل قبل مراسم المفاتيح
            Assert.Empty(UpdateSignature.ProductionRootKeys);
            Assert.Equal(
                UpdateSignature.SigningState.NotArmed,
                UpdateSignature.ProductionState);
            Assert.Contains(
                "غير مفعَّل", UpdateSignature.ProductionStatusText);
        }

        [Fact]
        public void Armed_OnlyVerifiedVerdictPassesGate()
        {
            Assert.True(UpdateSignature.EnsureInstallAllowed(
                UpdateSignature.SigningState.Armed,
                Verdict(UpdateSignature.DescriptorOutcome.Verified),
                out string okError));
            Assert.Equal(string.Empty, okError);

            // غير موقّع / حكم متناقض / لا حكم = رفض مغلق
            foreach (var verdict in new[]
                     {
                         Verdict(UpdateSignature
                             .DescriptorOutcome.NotArmed),
                         Verdict(UpdateSignature
                             .DescriptorOutcome.Refused),
                         null
                     })
            {
                Assert.False(UpdateSignature.EnsureInstallAllowed(
                    UpdateSignature.SigningState.Armed, verdict,
                    out string error));
                Assert.False(string.IsNullOrWhiteSpace(error));
            }
        }

        [Fact]
        public void Misconfigured_NeverPasses_EvenIfVerdictClaimsVerified()
        {
            Assert.False(UpdateSignature.EnsureInstallAllowed(
                UpdateSignature.SigningState.Misconfigured,
                Verdict(UpdateSignature.DescriptorOutcome.Verified),
                out string error));
            Assert.Contains("ناقصة", error);
        }

        [Fact]
        public void NotArmed_TransitionalOnlyWithExplicitNotArmedVerdict()
        {
            Assert.True(UpdateSignature.EnsureInstallAllowed(
                UpdateSignature.SigningState.NotArmed,
                Verdict(UpdateSignature.DescriptorOutcome.NotArmed),
                out _));
            Assert.False(UpdateSignature.EnsureInstallAllowed(
                UpdateSignature.SigningState.NotArmed,
                Verdict(UpdateSignature.DescriptorOutcome.Refused),
                out _));
            Assert.False(UpdateSignature.EnsureInstallAllowed(
                UpdateSignature.SigningState.NotArmed, null, out _));
        }

        [Fact]
        public void ChecksumOnly_ForbiddenWhenArmedOrMisconfigured()
        {
            var notArmed = Verdict(
                UpdateSignature.DescriptorOutcome.NotArmed);
            Assert.True(UpdateSignature.MayUseChecksumOnly(
                UpdateSignature.SigningState.NotArmed, notArmed));
            Assert.False(UpdateSignature.MayUseChecksumOnly(
                UpdateSignature.SigningState.Armed, notArmed));
            Assert.False(UpdateSignature.MayUseChecksumOnly(
                UpdateSignature.SigningState.Misconfigured, notArmed));
            Assert.False(UpdateSignature.MayUseChecksumOnly(
                UpdateSignature.SigningState.Armed,
                Verdict(UpdateSignature.DescriptorOutcome.Verified)));
            Assert.False(UpdateSignature.MayUseChecksumOnly(
                UpdateSignature.SigningState.NotArmed, null));
        }

        [Fact]
        public void Staged_ArmedWithChecksumOnlyStaging_Refused()
        {
            // مرحلي فيه بصمة فقط بلا سجل/بيان موقّعين: عند
            // التسليح إعادة الفحص لحظة التطبيق ترفض
            File.WriteAllText(
                Path.Combine(_dir, "manifest.json.sha256"),
                new string('a', 64) + "  manifest.json");
            var roots = new[] { NewRootKey(), NewRootKey(), NewRootKey() };
            Assert.Equal(
                UpdateSignature.SigningState.Armed,
                UpdateSignature.StateOf(roots, 2));
            Assert.False(UpdateSignature.VerifyStagedDescriptor(
                _dir, "v9.9.9", "manifest.json",
                new string('a', 64), roots, 2,
                Array.Empty<string>(), "3.5.0", out string error));
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void Staged_MisconfiguredRootSet_RefusedNotUnarmed()
        {
            var roots = new[] { NewRootKey(), NewRootKey() };
            Assert.Equal(
                UpdateSignature.SigningState.Misconfigured,
                UpdateSignature.StateOf(roots, 2));
            Assert.False(UpdateSignature.VerifyStagedDescriptor(
                _dir, "v9.9.9", "manifest.json",
                new string('a', 64), roots, 2,
                Array.Empty<string>(), "3.5.0", out string error));
            Assert.Contains("ناقصة", error);
        }

        [Fact]
        public void Staged_NotArmed_TransitionalPassesExplicitly()
        {
            Assert.True(UpdateSignature.VerifyStagedDescriptor(
                _dir, "v9.9.9", "manifest.json",
                new string('a', 64),
                Array.Empty<UpdateSignature.TrustedKey>(), 2,
                Array.Empty<string>(), "3.5.0", out string error));
            Assert.Equal(string.Empty, error);
        }
    }
}
