using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// تأمين التحديثات — مرحلة أ (انظر docs/UPDATE-SECURITY-PHASE-A.md).
    ///
    /// المشكلة الحالية: بصمة .sha256 المرافقة تأتي من نفس الإصدار
    /// العام الذي يأتي منه المثبّت، فمن يقدر على نشر أصل مبدَّل
    /// يقدر على نشر بصمته المطابقة. البصمة تثبت السلامة من التلف،
    /// لا تثبت المصدر.
    ///
    /// الحل: بيان إصدار (release-descriptor.json) فيه نسخة الإصدار
    /// وبصمة وحجم كل أصل (المثبّت + manifest.json + الحزمة
    /// الجزئية) وتاريخا الإصدار والانتهاء وحد أدنى للنسخة، موقّع
    /// Ed25519 بمفتاح خاص خارج خادم التنزيل وخارج الريبو، ومفتاحه
    /// العام مضمّن في البرنامج. التوقيع على بايتات ملف البيان
    /// الخام كما هي (لا إعادة تسلسل، فلا اختلاف ترتيب/تنسيق)،
    /// ويُنشر في أصل مرافق release-descriptor.json.sig.
    ///
    /// التفعيل (arming): ما دامت قائمة المفاتيح الموثوقة الإنتاجية
    /// فارغة — وهي فارغة الآن عمدًا، لا تُخترع مفاتيح إنتاج في
    /// الكود — يبقى المسار الحالي كما هو حتى لا ينكسر تحديث أي
    /// نسخة قائمة (الإصدار الانتقالي). أول بناء تُضمَّن فيه
    /// المفاتيح العامة بعد مراسم المفاتيح يصبح «مسلّحًا»: عندها
    /// أي إصدار بلا بيان موقّع، أو بتوقيع خاطئ/مفتاح مجهول أو
    /// ملغي، أو بيان منتهٍ/مرجوع/لنسخة أخرى، أو أصل بصمته لا
    /// تطابق البيان = رفض صريح كامل، بلا رجوع للمسار الكامل ولا
    /// للجزئي (الرجوع عند فشل التوقيع يهزم التوقيع كله).
    ///
    /// ضد الرجوع لإصدار قديم موقّع: حد أدنى محلي (floor) لا ينقص
    /// أبدًا يُسجَّل عند قبول بيان موقّع، وبيان نسخته دون الحد
    /// مرفوض، مع انتهاء صلاحية البيان نفسه.
    /// </summary>
    internal static class UpdateSignature
    {
        public const string DescriptorAssetName = "release-descriptor.json";
        public const string SignatureAssetName = DescriptorAssetName + ".sig";
        public const string AlgorithmName = "Ed25519";
        public const int SupportedSchemaVersion = 1;

        /// <summary>مفتاح عام موثوق مضمّن في البرنامج.</summary>
        internal sealed record TrustedKey(
            string KeyId, string PublicKeyBase64, string Role);

        /// <summary>
        /// المفاتيح العامة الإنتاجية: فارغة عمدًا حتى مراسم
        /// المفاتيح (docs/UPDATE-SECURITY-PHASE-A.md §2). عند
        /// المراسم تُملأ بمفتاح إصدار أساسي (primary) ومفتاح
        /// طوارئ/تدوير (rotation) من أول بناء مسلّح، ولا يوضع
        /// هنا أي مفتاح خاص أبدًا. ملء هذه القائمة هو لحظة
        /// التفعيل: بعدها يُرفض غير الموقّع رفضًا كاملًا.
        /// </summary>
        internal static readonly TrustedKey[] ProductionTrustedKeys =
            Array.Empty<TrustedKey>();

        /// <summary>معرّفات مفاتيح ملغية (تُملأ عند إلغاء مفتاح).</summary>
        internal static readonly string[] ProductionRevokedKeyIds =
            Array.Empty<string>();

        internal static bool IsArmed(IReadOnlyList<TrustedKey> trustedKeys)
            => trustedKeys.Count > 0;

        // ---------- نموذج البيان والتوقيع ----------

        internal sealed class DescriptorAsset
        {
            [JsonPropertyName("name")] public string Name { get; set; } = "";
            [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
            [JsonPropertyName("size")] public long Size { get; set; }
        }

        internal sealed class ReleaseDescriptor
        {
            [JsonPropertyName("schemaVersion")]
            public int SchemaVersion { get; set; }
            [JsonPropertyName("version")] public string Version { get; set; } = "";
            [JsonPropertyName("channel")] public string Channel { get; set; } = "";
            [JsonPropertyName("issuedUtc")] public DateTime IssuedUtc { get; set; }
            [JsonPropertyName("expiresUtc")] public DateTime ExpiresUtc { get; set; }
            /// <summary>أدنى نسخة حالية يجوز لها أخذ هذا الإصدار.</summary>
            [JsonPropertyName("minVersion")] public string MinVersion { get; set; } = "";
            [JsonPropertyName("assets")]
            public List<DescriptorAsset> Assets { get; set; } = new();
        }

        internal sealed class SignatureEnvelope
        {
            [JsonPropertyName("keyId")] public string KeyId { get; set; } = "";
            [JsonPropertyName("algorithm")] public string Algorithm { get; set; } = "";
            [JsonPropertyName("signature")] public string Signature { get; set; } = "";
        }

        internal enum DescriptorOutcome { Verified, NotArmed, Refused }

        internal sealed record DescriptorVerdict(
            DescriptorOutcome Outcome,
            ReleaseDescriptor? Descriptor,
            string? KeyId,
            string Error)
        {
            internal bool IsVerified => Outcome == DescriptorOutcome.Verified;
            internal bool IsRefused => Outcome == DescriptorOutcome.Refused;

            internal bool TryGetAsset(
                string assetName, out string sha256, out long size)
            {
                sha256 = string.Empty;
                size = 0;
                DescriptorAsset? asset = Descriptor?.Assets.FirstOrDefault(a =>
                    string.Equals(a.Name, assetName,
                        StringComparison.OrdinalIgnoreCase));
                if (asset == null) return false;
                sha256 = asset.Sha256.ToLowerInvariant();
                size = asset.Size;
                return true;
            }
        }

        private static DescriptorVerdict Refuse(string error)
            => new(DescriptorOutcome.Refused, null, null, error);

        private static readonly Regex Sha256Pattern =
            new("^[0-9a-fA-F]{64}$", RegexOptions.Compiled);

        /// <summary>معرّف مفتاح مشتق من مفتاحه العام (لا سر فيه).</summary>
        internal static string KeyIdForPublicKey(byte[] publicKey)
            => "ed25519-" + Convert.ToHexString(
                SHA256.HashData(publicKey)).ToLowerInvariant()[..16];

        internal static bool TryParseVersion(string? text, out Version version)
        {
            version = new Version(0, 0);
            if (string.IsNullOrWhiteSpace(text)) return false;
            return Version.TryParse(
                text.Trim().TrimStart('v', 'V'), out version!);
        }

        /// <summary>
        /// الحكم الكامل على بيان إصدار قبل الوثوق بأي أصل منه.
        /// ترتيب الفحص مقصود: التوقيع أولًا على البايتات الخام،
        /// ثم محتوى البيان — لا يُفسَّر محتوى غير موقّع ولا يُبنى
        /// عليه قرار. كل رفض سببه عربي صريح للمستخدم والسجل.
        /// </summary>
        internal static DescriptorVerdict Verify(
            byte[]? descriptorBytes,
            string? signatureJson,
            string expectedTag,
            string currentVersion,
            Version? rollbackFloor,
            DateTime nowUtc,
            IReadOnlyList<TrustedKey> trustedKeys,
            IReadOnlyList<string> revokedKeyIds)
        {
            if (!IsArmed(trustedKeys))
                return new DescriptorVerdict(
                    DescriptorOutcome.NotArmed, null, null, string.Empty);

            if (descriptorBytes == null || descriptorBytes.Length == 0)
                return Refuse(
                    "الإصدار المنشور بلا بيان موقّع (release-descriptor.json)، " +
                    "فرفض البرنامج تثبيته. التحديثات غير الموقّعة لا تُقبل بعد تفعيل التوقيع.");
            if (descriptorBytes.Length > 1024 * 1024)
                return Refuse("بيان الإصدار الموقّع أكبر من الحد المسموح، فرفض البرنامج تثبيته.");
            if (string.IsNullOrWhiteSpace(signatureJson))
                return Refuse(
                    "بيان الإصدار منشور بلا توقيع مرافق (release-descriptor.json.sig)، " +
                    "فرفض البرنامج تثبيته.");

            SignatureEnvelope? envelope;
            try
            {
                envelope = JsonSerializer.Deserialize<SignatureEnvelope>(
                    signatureJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex)
            {
                return Refuse("ملف توقيع بيان الإصدار غير مقروء: " + ex.Message);
            }
            if (envelope == null
                || !string.Equals(envelope.Algorithm, AlgorithmName,
                    StringComparison.Ordinal))
                return Refuse("توقيع بيان الإصدار بخوارزمية غير مدعومة، فرفض البرنامج تثبيته.");
            if (revokedKeyIds.Any(id => string.Equals(
                    id, envelope.KeyId, StringComparison.OrdinalIgnoreCase)))
                return Refuse(
                    $"بيان الإصدار موقّع بمفتاح ملغي ({envelope.KeyId})، فرفض البرنامج تثبيته.");
            TrustedKey? key = trustedKeys.FirstOrDefault(k => string.Equals(
                k.KeyId, envelope.KeyId, StringComparison.OrdinalIgnoreCase));
            if (key == null)
                return Refuse(
                    $"بيان الإصدار موقّع بمفتاح غير معروف للبرنامج ({envelope.KeyId})، " +
                    "فرفض البرنامج تثبيته.");

            byte[] publicKey, signature;
            try
            {
                publicKey = Convert.FromBase64String(key.PublicKeyBase64);
                signature = Convert.FromBase64String(envelope.Signature);
            }
            catch
            {
                return Refuse("توقيع بيان الإصدار أو مفتاحه بصيغة غير صالحة، فرفض البرنامج تثبيته.");
            }
            if (publicKey.Length != 32 || signature.Length != 64
                || !VerifyEd25519(publicKey, descriptorBytes, signature))
                return Refuse(
                    "توقيع بيان الإصدار لا يطابق محتواه (عبث أو تلف)، فرفض البرنامج تثبيته كله.");

            ReleaseDescriptor? descriptor;
            try
            {
                descriptor = JsonSerializer.Deserialize<ReleaseDescriptor>(
                    Encoding.UTF8.GetString(descriptorBytes),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex)
            {
                return Refuse("بيان الإصدار الموقّع غير مقروء: " + ex.Message);
            }
            if (descriptor == null)
                return Refuse("بيان الإصدار الموقّع غير مقروء، فرفض البرنامج تثبيته.");
            if (descriptor.SchemaVersion != SupportedSchemaVersion)
                return Refuse(
                    $"صيغة بيان الإصدار ({descriptor.SchemaVersion}) غير مدعومة في هذه النسخة، فرفض البرنامج تثبيته.");
            if (!string.Equals(descriptor.Channel, "stable",
                    StringComparison.OrdinalIgnoreCase))
                return Refuse("بيان الإصدار لقناة غير قناة الإصدارات المستقرة، فرفض البرنامج تثبيته.");
            if (!TryParseVersion(descriptor.Version, out Version descriptorVersion)
                || !TryParseVersion(expectedTag, out Version tagVersion)
                || descriptorVersion != tagVersion)
                return Refuse(
                    $"بيان الإصدار الموقّع يخص نسخة أخرى ({descriptor.Version}) لا الإصدار المنشور ({expectedTag})، فرفض البرنامج تثبيته.");
            if (!TryParseVersion(currentVersion, out Version current))
                return Refuse("تعذر تحديد نسخة البرنامج الحالية للتحقق من بيان الإصدار، فرفض البرنامج التثبيت.");
            if (descriptorVersion <= current)
                return Refuse(
                    $"بيان الإصدار الموقّع لنسخة ({descriptor.Version}) ليست أحدث من نسختك، فرفض البرنامج تثبيته (منع رجوع).");
            if (rollbackFloor != null && descriptorVersion < rollbackFloor)
                return Refuse(
                    $"بيان الإصدار الموقّع لنسخة ({descriptor.Version}) دون الحد الأدنى المسجل على هذا الجهاز ({rollbackFloor})، فرفض البرنامج تثبيته (منع رجوع لإصدار قديم موقّع).");
            if (!TryParseVersion(descriptor.MinVersion, out Version minVersion))
                return Refuse("الحد الأدنى للنسخة في بيان الإصدار غير صالح، فرفض البرنامج تثبيته.");
            if (current < minVersion)
                return Refuse(
                    $"هذا الإصدار يشترط نسخة حالية لا تقل عن {descriptor.MinVersion} ونسختك أقدم، فرفض البرنامج تثبيته مباشرة.");

            DateTime issued = AsUtc(descriptor.IssuedUtc);
            DateTime expires = AsUtc(descriptor.ExpiresUtc);
            // سماحية ساعة جهاز منحرفة يومًا واحدًا في الاتجاهين،
            // لا أكثر: بيان منتهٍ فعلًا أو مؤرخ مستقبلًا بعيدًا مرفوض
            if (issued > nowUtc.AddDays(1))
                return Refuse("بيان الإصدار الموقّع مؤرخ في المستقبل، فرفض البرنامج تثبيته.");
            if (expires <= nowUtc.AddDays(-1))
                return Refuse(
                    "صلاحية بيان الإصدار الموقّع منتهية، فرفض البرنامج تثبيته. يلزم إصدار جديد ببيان ساري.");
            if (expires <= issued || expires - issued > TimeSpan.FromDays(366))
                return Refuse("مدة صلاحية بيان الإصدار غير معقولة، فرفض البرنامج تثبيته.");

            string? assetError = ValidateDescriptorAssets(descriptor);
            if (assetError != null) return Refuse(assetError);

            return new DescriptorVerdict(
                DescriptorOutcome.Verified, descriptor, key.KeyId, string.Empty);
        }

        private static DateTime AsUtc(DateTime value)
            => value.Kind == DateTimeKind.Utc
                ? value
                : DateTime.SpecifyKind(value, DateTimeKind.Utc);

        /// <summary>
        /// أصول البيان: أسماء ملفات صريحة فريدة بلا مسارات، بصمات
        /// كاملة، أحجام معقولة، ولا بد من المثبّت وبيان الجزئي
        /// وحزمته — بيان ناقص أصلًا لا يصلح جذر ثقة لمسارين.
        /// </summary>
        private static string? ValidateDescriptorAssets(ReleaseDescriptor descriptor)
        {
            if (descriptor.Assets == null || descriptor.Assets.Count == 0
                || descriptor.Assets.Count > 64)
                return "قائمة أصول بيان الإصدار فارغة أو غير معقولة، فرفض البرنامج تثبيته.";
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DescriptorAsset asset in descriptor.Assets)
            {
                if (string.IsNullOrWhiteSpace(asset.Name)
                    || !string.Equals(asset.Name, Path.GetFileName(asset.Name),
                        StringComparison.Ordinal)
                    || asset.Name.Contains(':'))
                    return "اسم أصل غير آمن في بيان الإصدار: " + asset.Name;
                if (!seen.Add(asset.Name))
                    return "أصل مكرر في بيان الإصدار: " + asset.Name;
                if (asset.Sha256 == null || !Sha256Pattern.IsMatch(asset.Sha256))
                    return "بصمة غير صالحة في بيان الإصدار للأصل: " + asset.Name;
                asset.Sha256 = asset.Sha256.ToLowerInvariant();
                if (asset.Size <= 0 || asset.Size > UpdateService.MaxDownloadBytes)
                    return "حجم غير معقول في بيان الإصدار للأصل: " + asset.Name;
            }
            string expectedDelta = DeltaUpdate.DeltaAssetNameFor(
                DeltaUpdate.NormalizeDisplayVersion(descriptor.Version));
            bool hasInstaller = descriptor.Assets.Any(a =>
                a.Name.StartsWith("triplea.v", StringComparison.OrdinalIgnoreCase)
                && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (!hasInstaller
                || !seen.Contains(DeltaUpdate.ManifestAssetName)
                || !seen.Contains(expectedDelta))
                return "بيان الإصدار لا يغطي المثبّت وبيان التحديث الجزئي وحزمته كلها، فرفض البرنامج تثبيته.";
            return null;
        }

        /// <summary>
        /// مطابقة أصول البيان الموقّع مع أصول الإصدار المنشور:
        /// كل أصل موقّع موجود منشورًا بنفس الحجم. (البصمة نفسها
        /// تُفحص على الملف المنزَّل، لا على بيانات الخادم.)
        /// </summary>
        internal static string? ValidateAgainstReleaseAssets(
            ReleaseDescriptor descriptor, GitHubRelease? release)
        {
            GitHubAsset[] published = release?.Assets ?? Array.Empty<GitHubAsset>();
            foreach (DescriptorAsset asset in descriptor.Assets)
            {
                GitHubAsset? match = published.FirstOrDefault(a =>
                    string.Equals(a.Name, asset.Name,
                        StringComparison.OrdinalIgnoreCase));
                if (match == null)
                    return $"الأصل الموقّع في بيان الإصدار ({asset.Name}) غير منشور مع الإصدار، فرفض البرنامج تثبيته.";
                if (match.Size != asset.Size)
                    return $"حجم الأصل المنشور ({asset.Name}) لا يطابق بيان الإصدار الموقّع، فرفض البرنامج تثبيته.";
            }
            return null;
        }

        internal static bool VerifyEd25519(
            byte[] publicKey, byte[] message, byte[] signature)
        {
            try
            {
                var signer = new Ed25519Signer();
                signer.Init(false, new Ed25519PublicKeyParameters(publicKey, 0));
                signer.BlockUpdate(message, 0, message.Length);
                return signer.VerifySignature(signature);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>نسخة البرنامج المثبتة من version.json بجانب الملف التنفيذي.</summary>
        internal static string CurrentInstalledVersion()
        {
            try
            {
                string path = Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "version.json");
                if (File.Exists(path))
                {
                    using JsonDocument doc = JsonDocument.Parse(
                        File.ReadAllText(path));
                    return doc.RootElement.GetProperty("Version")
                        .GetString() ?? "1.0.0";
                }
            }
            catch { /* نسخة غير مقروءة = تحقق يرفض، لا ثقة صامتة */ }
            return "1.0.0";
        }

        /// <summary>
        /// إعادة تحقق البيان المرحلي لحظة التطبيق/الإطلاق: عملية
        /// التطبيق المنفصلة لا تثق بأن التحقق حدث قبل إغلاق
        /// البرنامج؛ البيان وتوقيعه في المجلد المرحلي يُعاد
        /// فحصهما، وبصمة الأصل المقصود يجب أن تكون في البيان.
        /// غير مسلّح = لا شيء يُفحص (مسار انتقالي كما كان).
        /// </summary>
        internal static bool VerifyStagedDescriptor(
            string stagingDir, string expectedTag, string assetName,
            string expectedAssetSha256, out string error)
        {
            error = string.Empty;
            if (!IsArmed(ProductionTrustedKeys)) return true;
            string descriptorPath = Path.Combine(stagingDir, DescriptorAssetName);
            string signaturePath = Path.Combine(stagingDir, SignatureAssetName);
            byte[]? descriptorBytes = File.Exists(descriptorPath)
                ? File.ReadAllBytes(descriptorPath) : null;
            string? signatureJson = File.Exists(signaturePath)
                ? File.ReadAllText(signaturePath) : null;
            DescriptorVerdict verdict = Verify(
                descriptorBytes, signatureJson, expectedTag,
                CurrentInstalledVersion(),
                UpdateRollbackFloor.Default.Read(), DateTime.UtcNow,
                ProductionTrustedKeys, ProductionRevokedKeyIds);
            if (!verdict.IsVerified)
            {
                error = verdict.Error;
                return false;
            }
            if (!verdict.TryGetAsset(assetName, out string sha256, out _)
                || !string.Equals(sha256, expectedAssetSha256.Trim(),
                    StringComparison.OrdinalIgnoreCase))
            {
                error = $"بصمة الأصل ({assetName}) عند لحظة التطبيق لا تطابق بيان الإصدار الموقّع، فلن يُطبَّق شيء.";
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// الحد الأدنى ضد الرجوع: أعلى نسخة قُبل بيانها الموقّع على
    /// هذا الجهاز. لا ينقص أبدًا (كتابة ذرية، وتسجيل نسخة أقدم
    /// لا أثر له)، ويعيش خارج مجلدات التحديث المرحلية حتى لا
    /// يمسحه تنظيف البقايا. ملف تالف/غائب = لا حد مسجل بعد،
    /// لا انهيار — التوقيع والانتهاء يبقيان الحارسين الأساسيين.
    /// </summary>
    internal sealed class UpdateRollbackFloor
    {
        private readonly string _path;

        internal UpdateRollbackFloor(string path) => _path = path;

        internal static UpdateRollbackFloor Default => new(Path.Combine(
            AppProfile.LocalRoot, "update-rollback-floor.txt"));

        internal Version? Read()
        {
            try
            {
                if (!File.Exists(_path)) return null;
                foreach (string line in File.ReadAllLines(_path))
                {
                    string trimmed = line.Trim();
                    if (trimmed.StartsWith("floorVersion=",
                            StringComparison.OrdinalIgnoreCase)
                        && UpdateSignature.TryParseVersion(
                            trimmed["floorVersion=".Length..], out Version floor))
                        return floor;
                }
            }
            catch { /* حد غير مقروء لا يوقف البرنامج */ }
            return null;
        }

        internal void Record(Version acceptedVersion)
        {
            try
            {
                Version? existing = Read();
                if (existing != null && existing >= acceptedVersion) return;
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                string temp = _path + ".tmp-" + Guid.NewGuid().ToString("N");
                File.WriteAllText(temp,
                    "floorVersion=" + acceptedVersion + Environment.NewLine
                    + "recordedUtc=" + DateTime.UtcNow.ToString("o")
                    + Environment.NewLine);
                File.Move(temp, _path, overwrite: true);
            }
            catch { /* فشل تسجيل الحد لا يلغي تحديثًا موقّعًا صحيحًا */ }
        }
    }

    /// <summary>
    /// سياسة روابط التنزيل: رابط عام وحده ليس ثقة. روابط أصول
    /// الإصدار يجب أن تكون HTTPS على مضيفات GitHub المعروفة
    /// فقط (بلا بيانات اعتماد في الرابط وبلا منفذ غريب)، وأي
    /// رابط آخر — حتى لو جاء في رد API — مرفوض قبل أي طلب.
    /// مفتاح الجهاز (مرحلة ب) لا يُرسل إلا لمضيف الخادم الخاص
    /// المهيأ صراحة، ولا يُرسل لأي مضيف عام أبدًا.
    /// </summary>
    internal static class UpdateDownloadPolicy
    {
        private static readonly HashSet<string> PublicReleaseHosts = new(
            StringComparer.OrdinalIgnoreCase)
        {
            "api.github.com",
            "github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com",
        };

        internal static bool IsAllowedPublicDownloadUrl(
            string? url, out string error)
        {
            error = string.Empty;
            if (!TryParseHttpsUrl(url, out Uri uri, out error)) return false;
            if (!PublicReleaseHosts.Contains(uri.Host))
            {
                error = $"رابط تنزيل التحديث على مضيف غير موثوق ({uri.Host})، فرفض البرنامج تنزيله.";
                return false;
            }
            return true;
        }

        internal static bool IsAllowedPrivateUpdateUrl(
            string? url, string? configuredHost, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(configuredHost))
            {
                error = "لا خادم تحديث خاص مهيأ بعد، فلن يُرسل مفتاح الجهاز لأي مكان.";
                return false;
            }
            if (!TryParseHttpsUrl(url, out Uri uri, out error)) return false;
            if (PublicReleaseHosts.Contains(uri.Host))
            {
                error = "مفتاح الجهاز لا يُرسل لمضيف عام أبدًا.";
                return false;
            }
            if (!string.Equals(uri.Host, configuredHost.Trim(),
                    StringComparison.OrdinalIgnoreCase))
            {
                error = $"رابط خادم التحديث الخاص لا يطابق المضيف المهيأ ({configuredHost})، فرفض البرنامج إرسال مفتاح الجهاز.";
                return false;
            }
            return true;
        }

        private static bool TryParseHttpsUrl(
            string? url, out Uri uri, out string error)
        {
            uri = null!;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(url)
                || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? parsed)
                || parsed == null)
            {
                error = "رابط تنزيل التحديث غير صالح، فرفض البرنامج تنزيله.";
                return false;
            }
            if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps,
                    StringComparison.OrdinalIgnoreCase))
            {
                error = "رابط تنزيل التحديث ليس HTTPS، فرفض البرنامج تنزيله.";
                return false;
            }
            if (!string.IsNullOrEmpty(parsed.UserInfo))
            {
                error = "رابط تنزيل التحديث يحمل بيانات اعتماد مضمّنة، فرفض البرنامج تنزيله.";
                return false;
            }
            if (!parsed.IsDefaultPort)
            {
                error = "رابط تنزيل التحديث على منفذ غير قياسي، فرفض البرنامج تنزيله.";
                return false;
            }
            uri = parsed;
            return true;
        }
    }
}
