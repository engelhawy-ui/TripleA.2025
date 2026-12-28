using System.IO;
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
    /// تأمين التحديثات: سلسلة ثقة من مستويين على نمط TUF
    /// (The Update Framework) مصغّرة لحجم مكتب واحد، انظر
    /// docs/UPDATE-SIGNING-KEYS.md للمراسم والتشغيل والاسترداد.
    ///
    /// لماذا مستويان لا مفتاح واحد؟ مفتاح توقيع وحيد مضمّن في
    /// البرنامج يعني: فقدانه = موت قناة التحديث، واختراقه =
    /// تحديثات مزورة بلا سبيل إلغاء إلا ببناء جديد لا يصل
    /// لأحد بأمان. الفصل يحل الاثنين:
    ///
    /// 1) مفاتيح جذر (root): عامة مضمّنة في البرنامج، خاصة
    ///    **غير متصلة** في أماكن منفصلة، لا توقّع إصدارات
    ///    أبدًا؛ وظيفتها الوحيدة توقيع «سجل المفاتيح»
    ///    (update-keyring.json) الذي يأذن بمفاتيح الإصدار
    ///    ويلغيها. السجل لا يُقبل إلا بتوقيع عتبة (threshold)
    ///    من مفاتيح جذر متميزة (التصميم: 2 من 3) — اختراق
    ///    أو فقدان مفتاح جذر واحد لا يكسر الثقة ولا يوقفها.
    /// 2) مفتاح إصدار (release): يوقّع بيان كل إصدار
    ///    (release-descriptor.json) ببصمات أصوله. يعيش مشفرًا
    ///    بكلمة سر على جهاز الإصدار، عمره قصير (تدوير سنوي)،
    ///    وإلغاؤه فوري بسجل مفاتيح جديد برقم أعلى — بلا بناء
    ///    جديد وبلا انتظار وصول تحديث لأحد.
    ///
    /// ضد التجميد/الرجوع: رقم سجل المفاتيح ونسخة الإصدار
    /// كلاهما لا ينقص على الجهاز (حدان محليان)، ولكل من
    /// السجل والبيان تاريخ انتهاء، وبيان الإصدار مربوط برقم
    /// سجل المفاتيح الذي أُذن لمفتاحه فيه فلا يُخلط بيان
    /// قديم بسجل جديد أو العكس. التوقيعات على البايتات الخام
    /// مسبوقة بوسم مجال (domain separation) واسم المنتج داخل
    /// المحتوى الموقّع، فلا يُعاد استخدام توقيع لغرض آخر.
    ///
    /// التفعيل (arming): ما دامت مفاتيح الجذر الإنتاجية فارغة
    /// — وهي فارغة الآن عمدًا، لا تُخترع مفاتيح إنتاج في
    /// الكود ولا تُولَّد إلا بمراسم الباشمهندس — يبقى المسار
    /// الانتقالي الحالي كما هو حتى لا ينكسر تحديث أي نسخة
    /// قائمة. أول بناء تُضمَّن فيه مفاتيح الجذر يصبح مسلّحًا:
    /// أي إصدار بلا سجل/بيان موقّعين، أو بعتبة ناقصة، أو
    /// بمفتاح مجهول/ملغي/منتهٍ، أو منتهي الصلاحية/مرجوع،
    /// أو أصل بصمته لا تطابق البيان = رفض كامل بلا رجوع
    /// للمسار الجزئي أو الكامل (الرجوع عند فشل التوقيع يهزم
    /// التوقيع كله). مجموعة جذر مضمّنة ناقصة/مكررة/غير
    /// متسقة ليست «غير مفعّلة» بل خطأ تهيئة يُرفض به كل
    /// تحديث (fail-closed) حتى لا يمر تفعيل نصف مكتمل صامتًا.
    /// </summary>
    internal static class UpdateSignature
    {
        public const string DescriptorAssetName = "release-descriptor.json";
        public const string SignatureAssetName = DescriptorAssetName + ".sig";
        public const string KeyringAssetName = "update-keyring.json";
        public const string KeyringSignatureAssetName = KeyringAssetName + ".sig";
        public const string AlgorithmName = "Ed25519";
        public const string ProductName = "TRIPLE.A";
        public const string RootRole = "root";
        public const string ReleaseRole = "release";
        public const int SupportedDescriptorSchemaVersion = 2;
        public const int SupportedKeyringSchemaVersion = 1;

        /// <summary>وسما المجال: توقيع سجل لا يصلح بيانًا والعكس.</summary>
        internal static readonly byte[] KeyringSigningPrefix =
            Encoding.ASCII.GetBytes("TRIPLEA-UPDATE-KEYRING-V1\n");
        internal static readonly byte[] DescriptorSigningPrefix =
            Encoding.ASCII.GetBytes("TRIPLEA-RELEASE-DESCRIPTOR-V2\n");

        internal static byte[] SigningPayload(byte[] prefix, byte[] bytes)
        {
            var payload = new byte[prefix.Length + bytes.Length];
            Buffer.BlockCopy(prefix, 0, payload, 0, prefix.Length);
            Buffer.BlockCopy(bytes, 0, payload, prefix.Length, bytes.Length);
            return payload;
        }

        /// <summary>مفتاح عام مضمّن في البرنامج (جذر فقط).</summary>
        internal sealed record TrustedKey(
            string KeyId, string PublicKeyBase64, string Role);

        /// <summary>
        /// مفاتيح الجذر العامة الإنتاجية: فارغة عمدًا حتى مراسم
        /// المفاتيح (docs/UPDATE-SIGNING-KEYS.md). عند المراسم
        /// تُملأ بثلاثة مفاتيح جذر (عتبة 2) تولّد وتُحفظ خاصةً
        /// في ثلاثة أماكن منفصلة، ولا يوضع هنا أي مفتاح خاص
        /// أبدًا. ملء هذه القائمة هو لحظة التفعيل.
        /// </summary>
        internal static readonly TrustedKey[] ProductionRootKeys =
            Array.Empty<TrustedKey>();

        /// <summary>عتبة توقيعات الجذر لقبول سجل مفاتيح (2 من 3).</summary>
        internal const int ProductionRootThreshold = 2;

        /// <summary>مفاتيح جذر ملغية (اختراق جذر = بناء جديد يلغيها).</summary>
        internal static readonly string[] ProductionRevokedRootKeyIds =
            Array.Empty<string>();

        internal static bool IsArmed(IReadOnlyList<TrustedKey> rootKeys)
            => rootKeys.Count > 0;

        /// <summary>حالة توقيع التحديثات كما تُعرض للمستخدم صراحة.</summary>
        internal enum SigningState { NotArmed, Armed, Misconfigured }

        internal static SigningState StateOf(
            IReadOnlyList<TrustedKey> rootKeys, int threshold)
        {
            if (!IsArmed(rootKeys)) return SigningState.NotArmed;
            return ValidateRootSet(rootKeys, threshold, out _)
                ? SigningState.Armed
                : SigningState.Misconfigured;
        }

        internal static SigningState ProductionState =>
            StateOf(ProductionRootKeys, ProductionRootThreshold);

        /// <summary>
        /// سطر حالة صريح لشاشات التحديث: لا يُقال «موقّع» قبل
        /// مراسم مفاتيح الجذر، وبصمة SHA-256 المرافقة سلامة
        /// نقل لا إثبات ناشر.
        /// </summary>
        internal static string StatusText(SigningState state) => state switch
        {
            SigningState.Armed =>
                "توقيع التحديثات مفعَّل: لا يُثبَّت تحديث إلا بسلسلة توقيع Ed25519 متحقق منها.",
            SigningState.Misconfigured =>
                "تهيئة مفاتيح توقيع التحديثات ناقصة أو غير آمنة؛ سيُرفض أي تحديث حتى تُصحَّح.",
            _ =>
                "توقيع التحديثات غير مفعَّل بعد (لم تتم مراسم مفاتيح الجذر): التحديث الحالي انتقالي، وبصمة SHA-256 المرافقة تثبت سلامة الملف لا هوية ناشره.",
        };

        internal static string ProductionStatusText =>
            StatusText(ProductionState);

        /// <summary>
        /// بوابة التثبيت الصريحة (نقطة 7): الحكم الوحيد الذي
        /// يمرّ به أي مسار تنزيل/تثبيت قبل لمس أي أصل.
        /// - مسلّح (Armed) أو تهيئة ناقصة (Misconfigured):
        ///   لا تثبيت إلا بحكم Verified كامل؛ غير الموقّع أو
        ///   بصمة SHA-256 وحدها أو حكم NotArmed متناقض مع
        ///   التسليح = رفض مغلق (fail-closed) بلا رجوع لأي
        ///   مسار انتقالي.
        /// - غير مسلّح (NotArmed، مفاتيح الجذر فارغة قبل
        ///   مراسم المفاتيح): المسار الانتقالي الحالي وحده،
        ///   وحكمه يجب أن يكون NotArmed صراحة؛ أي حكم آخر
        ///   تناقض يُرفض ولا يُفسَّر لصالح التثبيت.
        /// هذه البوابة لا تفعّل التوقيع ولا تولّد مفاتيح:
        /// التفعيل لحظة تضمين مفاتيح الجذر العامة في المراسم.
        /// </summary>
        internal static bool EnsureInstallAllowed(
            SigningState state, DescriptorVerdict? verdict,
            out string error)
        {
            error = string.Empty;
            if (state == SigningState.NotArmed)
            {
                if (verdict?.Outcome == DescriptorOutcome.NotArmed)
                    return true;
                error = verdict?.IsRefused == true
                    && !string.IsNullOrWhiteSpace(verdict.Error)
                    ? verdict.Error
                    : "حكم التحقق من توقيع التحديث غير متسق مع حالة التهيئة، فرفض البرنامج التثبيت.";
                return false;
            }
            if (state == SigningState.Misconfigured)
            {
                error = "تهيئة مفاتيح توقيع التحديثات ناقصة أو غير آمنة؛ سيُرفض أي تحديث حتى تُصحَّح التهيئة وتكتمل مراسم المفاتيح.";
                return false;
            }
            // Armed: سلسلة توقيع متحقق منها وحدها تمرّ
            if (verdict?.IsVerified == true) return true;
            error = verdict?.IsRefused == true
                && !string.IsNullOrWhiteSpace(verdict.Error)
                ? verdict.Error
                : "توقيع التحديثات مفعَّل وهذا الإصدار بلا سلسلة توقيع متحقق منها، فرفض البرنامج تثبيته. بصمة SHA-256 وحدها لا تكفي بعد التفعيل.";
            return false;
        }

        /// <summary>
        /// هل يجوز الاعتماد على ملف بصمة .sha256 المرافق وحده
        /// مرجعًا لأصل؟ قبل التفعيل فقط (انتقالي معلن)، وبشرط
        /// حكم NotArmed صريح. بعد التسليح أو عند تهيئة ناقصة:
        /// لا أبدًا — مرجع كل أصل بيانُ الإصدار الموقّع وحده،
        /// وغياب الأصل من البيان رفض لا رجوع للبصمة المرافقة.
        /// يُفحص عند كل استهلاك بصمة (بيان جزئي/حزمة/مثبّت)
        /// دفاعًا بعمق، لا عند بوابة الدخول وحدها.
        /// </summary>
        internal static bool MayUseChecksumOnly(
            SigningState state, DescriptorVerdict? verdict)
            => state == SigningState.NotArmed
               && verdict?.Outcome == DescriptorOutcome.NotArmed;

        /// <summary>
        /// سلامة مجموعة الجذر المضمّنة: 3 مفاتيح على الأقل،
        /// عتبة بين 2 و(العدد-1) حتى ينجو النظام من فقدان
        /// مفتاح واحد ولا يكفي اختراق واحد، أدوار جذر فقط،
        /// معرّفات وبصمات متميزة ومتسقة مع المفاتيح نفسها
        /// (معرّف لا يشتق من مفتاحه = خطأ لصق في المراسم).
        /// </summary>
        internal static bool ValidateRootSet(
            IReadOnlyList<TrustedKey> rootKeys, int threshold,
            out string error)
        {
            error = string.Empty;
            if (rootKeys.Count < 3)
            {
                error = "تهيئة مفاتيح جذر التوقيع ناقصة (يلزم 3 مفاتيح جذر على الأقل بعتبة 2)، فرفض البرنامج التحديث حتى تُصحَّح التهيئة.";
                return false;
            }
            if (threshold < 2 || threshold >= rootKeys.Count)
            {
                error = "عتبة توقيع مفاتيح الجذر غير آمنة (يلزم أن تكون 2 على الأقل وأقل من عدد مفاتيح الجذر)، فرفض البرنامج التحديث.";
                return false;
            }
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pubs = new HashSet<string>(StringComparer.Ordinal);
            foreach (TrustedKey key in rootKeys)
            {
                if (!string.Equals(key.Role, RootRole, StringComparison.Ordinal)
                    || !TryDecodePublicKey(key.PublicKeyBase64, out byte[] pub)
                    || !string.Equals(key.KeyId, KeyIdForPublicKey(pub),
                        StringComparison.OrdinalIgnoreCase)
                    || !ids.Add(key.KeyId) || !pubs.Add(key.PublicKeyBase64))
                {
                    error = "تهيئة مفاتيح جذر التوقيع غير متسقة (دور/معرّف/تكرار)، فرفض البرنامج التحديث حتى تُصحَّح التهيئة.";
                    return false;
                }
            }
            return true;
        }

        private static bool TryDecodePublicKey(string? base64, out byte[] key)
        {
            key = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(base64)) return false;
            try { key = Convert.FromBase64String(base64.Trim()); }
            catch { return false; }
            return key.Length == 32;
        }

        // ---------- نماذج السجل والبيان والتوقيع ----------

        internal sealed class ReleaseKeyAuthorization
        {
            [JsonPropertyName("keyId")] public string KeyId { get; set; } = "";
            [JsonPropertyName("publicKeyBase64")]
            public string PublicKeyBase64 { get; set; } = "";
            [JsonPropertyName("role")] public string Role { get; set; } = "";
            [JsonPropertyName("notBeforeUtc")]
            public DateTime NotBeforeUtc { get; set; }
            [JsonPropertyName("notAfterUtc")]
            public DateTime NotAfterUtc { get; set; }
        }

        internal sealed class UpdateKeyring
        {
            [JsonPropertyName("schemaVersion")]
            public int SchemaVersion { get; set; }
            [JsonPropertyName("product")] public string Product { get; set; } = "";
            /// <summary>رقم متزايد لا ينقص أبدًا على أي جهاز قبله.</summary>
            [JsonPropertyName("keyringVersion")]
            public int KeyringVersion { get; set; }
            [JsonPropertyName("issuedUtc")] public DateTime IssuedUtc { get; set; }
            [JsonPropertyName("expiresUtc")] public DateTime ExpiresUtc { get; set; }
            [JsonPropertyName("releaseKeys")]
            public List<ReleaseKeyAuthorization> ReleaseKeys { get; set; } = new();
            [JsonPropertyName("revokedKeyIds")]
            public List<string> RevokedKeyIds { get; set; } = new();
        }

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
            [JsonPropertyName("product")] public string Product { get; set; } = "";
            [JsonPropertyName("version")] public string Version { get; set; } = "";
            [JsonPropertyName("channel")] public string Channel { get; set; } = "";
            [JsonPropertyName("issuedUtc")] public DateTime IssuedUtc { get; set; }
            [JsonPropertyName("expiresUtc")] public DateTime ExpiresUtc { get; set; }
            /// <summary>أدنى نسخة حالية يجوز لها أخذ هذا الإصدار.</summary>
            [JsonPropertyName("minVersion")] public string MinVersion { get; set; } = "";
            /// <summary>رقم سجل المفاتيح الذي أُذن لمفتاح التوقيع فيه.</summary>
            [JsonPropertyName("keyringVersion")]
            public int KeyringVersion { get; set; }
            [JsonPropertyName("assets")]
            public List<DescriptorAsset> Assets { get; set; } = new();
        }

        internal sealed class SignatureEntry
        {
            [JsonPropertyName("keyId")] public string KeyId { get; set; } = "";
            [JsonPropertyName("algorithm")] public string Algorithm { get; set; } = "";
            [JsonPropertyName("signature")] public string Signature { get; set; } = "";
        }

        internal sealed class SignatureEnvelope
        {
            [JsonPropertyName("signatures")]
            public List<SignatureEntry> Signatures { get; set; } = new();
        }

        internal enum DescriptorOutcome { Verified, NotArmed, Refused }

        internal sealed record DescriptorVerdict(
            DescriptorOutcome Outcome,
            ReleaseDescriptor? Descriptor,
            string? KeyId,
            string Error,
            int KeyringVersion = 0)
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

        /// <summary>بصمة كاملة للمقارنة البشرية في المراسم.</summary>
        internal static string FingerprintForPublicKey(byte[] publicKey)
            => Convert.ToHexString(SHA256.HashData(publicKey)).ToLowerInvariant();

        internal static bool TryParseVersion(string? text, out Version version)
        {
            version = new Version(0, 0);
            if (string.IsNullOrWhiteSpace(text)) return false;
            return Version.TryParse(
                text.Trim().TrimStart('v', 'V'), out version!);
        }

        /// <summary>
        /// الحكم الكامل على سلسلة الثقة قبل الوثوق بأي أصل:
        /// عتبة الجذر على سجل المفاتيح أولًا، ثم محتوى السجل،
        /// ثم توقيع مفتاح إصدار مأذون في ذلك السجل على بيان
        /// الإصدار، ثم محتوى البيان. لا يُفسَّر محتوى غير
        /// موقّع ولا يُبنى عليه قرار. كل رفض سببه عربي صريح.
        /// </summary>
        internal static DescriptorVerdict Verify(
            byte[]? descriptorBytes,
            string? descriptorSignatureJson,
            byte[]? keyringBytes,
            string? keyringSignatureJson,
            string expectedTag,
            string currentVersion,
            Version? rollbackFloor,
            int? keyringFloorVersion,
            DateTime nowUtc,
            IReadOnlyList<TrustedKey> rootKeys,
            int rootThreshold,
            IReadOnlyList<string> revokedRootKeyIds)
        {
            if (!IsArmed(rootKeys))
                return new DescriptorVerdict(
                    DescriptorOutcome.NotArmed, null, null, string.Empty);
            if (!ValidateRootSet(rootKeys, rootThreshold, out string rootError))
                return Refuse(rootError);

            // --- 1) سجل المفاتيح: وجوده وعتبة توقيع الجذر ---
            if (keyringBytes == null || keyringBytes.Length == 0)
                return Refuse(
                    "الإصدار المنشور بلا سجل مفاتيح موقّع (update-keyring.json)، " +
                    "فرفض البرنامج تثبيته. التحديثات غير الموقّعة لا تُقبل بعد تفعيل التوقيع.");
            if (keyringBytes.Length > 1024 * 1024)
                return Refuse("سجل مفاتيح التحديث أكبر من الحد المسموح، فرفض البرنامج تثبيته.");
            if (!TryParseEnvelope(keyringSignatureJson, out SignatureEnvelope keyringEnvelope))
                return Refuse(
                    "سجل مفاتيح التحديث منشور بلا توقيعات جذر صالحة مرافقة (update-keyring.json.sig)، فرفض البرنامج تثبيته.");

            var countedRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SignatureEntry entry in keyringEnvelope.Signatures)
            {
                if (!string.Equals(entry.Algorithm, AlgorithmName, StringComparison.Ordinal))
                    continue;
                if (revokedRootKeyIds.Any(id => string.Equals(
                        id, entry.KeyId, StringComparison.OrdinalIgnoreCase)))
                    continue;
                TrustedKey? root = rootKeys.FirstOrDefault(k => string.Equals(
                    k.KeyId, entry.KeyId, StringComparison.OrdinalIgnoreCase));
                if (root == null || countedRoots.Contains(root.KeyId))
                    continue;
                if (!TryDecodePublicKey(root.PublicKeyBase64, out byte[] rootPub)
                    || !TryDecodeSignature(entry.Signature, out byte[] rootSig))
                    continue;
                if (VerifyEd25519(rootPub,
                        SigningPayload(KeyringSigningPrefix, keyringBytes), rootSig))
                    countedRoots.Add(root.KeyId);
            }
            if (countedRoots.Count < rootThreshold)
                return Refuse(
                    $"سجل مفاتيح التحديث يحمل {countedRoots.Count} توقيع جذر صالحًا ويلزم {rootThreshold} على الأقل، فرفض البرنامج تثبيته.");

            // --- 2) محتوى سجل المفاتيح ---
            UpdateKeyring? keyring;
            try
            {
                keyring = JsonSerializer.Deserialize<UpdateKeyring>(
                    Encoding.UTF8.GetString(keyringBytes),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex)
            {
                return Refuse("سجل مفاتيح التحديث الموقّع غير مقروء: " + ex.Message);
            }
            string? keyringError = ValidateKeyring(
                keyring, keyringFloorVersion, nowUtc);
            if (keyringError != null) return Refuse(keyringError);
            UpdateKeyring acceptedKeyring = keyring!;

            // --- 3) بيان الإصدار: وجوده وتوقيع مفتاح مأذون ---
            if (descriptorBytes == null || descriptorBytes.Length == 0)
                return Refuse(
                    "الإصدار المنشور بلا بيان موقّع (release-descriptor.json)، فرفض البرنامج تثبيته.");
            if (descriptorBytes.Length > 1024 * 1024)
                return Refuse("بيان الإصدار الموقّع أكبر من الحد المسموح، فرفض البرنامج تثبيته.");
            if (!TryParseEnvelope(descriptorSignatureJson,
                    out SignatureEnvelope descriptorEnvelope)
                || descriptorEnvelope.Signatures.Count != 1)
                return Refuse(
                    "بيان الإصدار منشور بلا توقيع واحد صالح مرافق (release-descriptor.json.sig)، فرفض البرنامج تثبيته.");
            SignatureEntry signerEntry = descriptorEnvelope.Signatures[0];
            if (!string.Equals(signerEntry.Algorithm, AlgorithmName,
                    StringComparison.Ordinal))
                return Refuse("توقيع بيان الإصدار بخوارزمية غير مدعومة، فرفض البرنامج تثبيته.");
            if (acceptedKeyring.RevokedKeyIds.Any(id => string.Equals(
                    id, signerEntry.KeyId, StringComparison.OrdinalIgnoreCase)))
                return Refuse(
                    $"بيان الإصدار موقّع بمفتاح إصدار ملغي ({signerEntry.KeyId})، فرفض البرنامج تثبيته.");
            ReleaseKeyAuthorization? releaseKey =
                acceptedKeyring.ReleaseKeys.FirstOrDefault(k => string.Equals(
                    k.KeyId, signerEntry.KeyId, StringComparison.OrdinalIgnoreCase));
            if (releaseKey == null)
                return Refuse(
                    $"بيان الإصدار موقّع بمفتاح غير مأذون في سجل المفاتيح ({signerEntry.KeyId})، فرفض البرنامج تثبيته.");
            if (!TryDecodePublicKey(releaseKey.PublicKeyBase64, out byte[] releasePub)
                || !TryDecodeSignature(signerEntry.Signature, out byte[] releaseSig)
                || !VerifyEd25519(releasePub,
                    SigningPayload(DescriptorSigningPrefix, descriptorBytes),
                    releaseSig))
                return Refuse(
                    "توقيع بيان الإصدار لا يطابق محتواه (عبث أو تلف)، فرفض البرنامج تثبيته كله.");

            // --- 4) محتوى بيان الإصدار وربطه بالسجل والمفتاح ---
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
            if (descriptor.SchemaVersion != SupportedDescriptorSchemaVersion
                || !string.Equals(descriptor.Product, ProductName,
                    StringComparison.Ordinal))
                return Refuse("بيان الإصدار ليس بيان TRIPLE.A بصيغة مدعومة في هذه النسخة، فرفض البرنامج تثبيته.");
            if (descriptor.KeyringVersion != acceptedKeyring.KeyringVersion)
                return Refuse(
                    $"بيان الإصدار مربوط بسجل مفاتيح رقم {descriptor.KeyringVersion} والمنشور معه رقم {acceptedKeyring.KeyringVersion}، فرفض البرنامج تثبيته (خلط سجلات).");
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
            // سماحية ساعة جهاز منحرفة يومًا واحدًا، لا أكثر
            if (issued > nowUtc.AddDays(1))
                return Refuse("بيان الإصدار الموقّع مؤرخ في المستقبل، فرفض البرنامج تثبيته.");
            if (expires <= nowUtc.AddDays(-1))
                return Refuse(
                    "صلاحية بيان الإصدار الموقّع منتهية، فرفض البرنامج تثبيته. يلزم إصدار جديد ببيان ساري.");
            if (expires <= issued || expires - issued > TimeSpan.FromDays(366))
                return Refuse("مدة صلاحية بيان الإصدار غير معقولة، فرفض البرنامج تثبيته.");
            // البيان يجب أن يقع كله داخل عمر مفتاح الإصدار المأذون
            if (issued < AsUtc(releaseKey.NotBeforeUtc).AddDays(-1)
                || expires > AsUtc(releaseKey.NotAfterUtc))
                return Refuse(
                    "بيان الإصدار خارج مدة صلاحية مفتاح الإصدار المأذون له، فرفض البرنامج تثبيته.");

            string? assetError = ValidateDescriptorAssets(descriptor);
            if (assetError != null) return Refuse(assetError);

            return new DescriptorVerdict(
                DescriptorOutcome.Verified, descriptor, releaseKey.KeyId,
                string.Empty, acceptedKeyring.KeyringVersion);
        }

        private static bool TryParseEnvelope(
            string? json, out SignatureEnvelope envelope)
        {
            envelope = new SignatureEnvelope();
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                SignatureEnvelope? parsed =
                    JsonSerializer.Deserialize<SignatureEnvelope>(json,
                        new JsonSerializerOptions
                        { PropertyNameCaseInsensitive = true });
                if (parsed?.Signatures == null
                    || parsed.Signatures.Count == 0
                    || parsed.Signatures.Count > 16)
                    return false;
                envelope = parsed;
                return true;
            }
            catch { return false; }
        }

        private static bool TryDecodeSignature(string? base64, out byte[] sig)
        {
            sig = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(base64)) return false;
            try { sig = Convert.FromBase64String(base64.Trim()); }
            catch { return false; }
            return sig.Length == 64;
        }

        /// <summary>
        /// محتوى سجل مفاتيح وقّعته عتبة الجذر: منتج وصيغة، رقم
        /// لا يرجع عن المقبول على الجهاز، صلاحية معقولة،
        /// مفاتيح إصدار متميزة متسقة المعرّفات بأعمار معقولة
        /// لا تتجاوز صلاحية السجل، ولا مفتاح مأذون وملغي معًا
        /// (تناقض في سجل موقّع = رفض، لا تأويل).
        /// </summary>
        private static string? ValidateKeyring(
            UpdateKeyring? keyring, int? keyringFloorVersion, DateTime nowUtc)
        {
            if (keyring == null)
                return "سجل مفاتيح التحديث الموقّع غير مقروء، فرفض البرنامج تثبيته.";
            if (keyring.SchemaVersion != SupportedKeyringSchemaVersion
                || !string.Equals(keyring.Product, ProductName,
                    StringComparison.Ordinal))
                return "سجل مفاتيح التحديث ليس سجل TRIPLE.A بصيغة مدعومة، فرفض البرنامج تثبيته.";
            if (keyring.KeyringVersion < 1)
                return "رقم سجل مفاتيح التحديث غير صالح، فرفض البرنامج تثبيته.";
            if (keyringFloorVersion != null
                && keyring.KeyringVersion < keyringFloorVersion.Value)
                return $"سجل مفاتيح التحديث رقم {keyring.KeyringVersion} أقدم من آخر سجل مقبول على هذا الجهاز ({keyringFloorVersion})، فرفض البرنامج تثبيته (منع رجوع لسجل قديم).";
            DateTime issued = AsUtc(keyring.IssuedUtc);
            DateTime expires = AsUtc(keyring.ExpiresUtc);
            if (issued > nowUtc.AddDays(1))
                return "سجل مفاتيح التحديث مؤرخ في المستقبل، فرفض البرنامج تثبيته.";
            if (expires <= nowUtc.AddDays(-1))
                return "صلاحية سجل مفاتيح التحديث منتهية، فرفض البرنامج تثبيته. يلزم سجل جديد موقّع بعتبة الجذر.";
            if (expires <= issued || expires - issued > TimeSpan.FromDays(366))
                return "مدة صلاحية سجل مفاتيح التحديث غير معقولة، فرفض البرنامج تثبيته.";
            if (keyring.ReleaseKeys == null
                || keyring.ReleaseKeys.Count == 0
                || keyring.ReleaseKeys.Count > 4)
                return "سجل مفاتيح التحديث بلا مفاتيح إصدار مأذونة معقولة، فرفض البرنامج تثبيته.";
            keyring.RevokedKeyIds ??= new List<string>();
            if (keyring.RevokedKeyIds.Count > 64)
                return "قائمة المفاتيح الملغية في سجل التحديث غير معقولة، فرفض البرنامج تثبيته.";
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ReleaseKeyAuthorization key in keyring.ReleaseKeys)
            {
                if (!string.Equals(key.Role, ReleaseRole, StringComparison.Ordinal)
                    || !TryDecodePublicKey(key.PublicKeyBase64, out byte[] pub)
                    || !string.Equals(key.KeyId, KeyIdForPublicKey(pub),
                        StringComparison.OrdinalIgnoreCase)
                    || !ids.Add(key.KeyId))
                    return "مفتاح إصدار غير متسق في سجل مفاتيح التحديث، فرفض البرنامج تثبيته.";
                if (keyring.RevokedKeyIds.Any(id => string.Equals(
                        id, key.KeyId, StringComparison.OrdinalIgnoreCase)))
                    return "سجل مفاتيح التحديث يأذن بمفتاح ويلغيه معًا، فرفض البرنامج تثبيته.";
                DateTime notBefore = AsUtc(key.NotBeforeUtc);
                DateTime notAfter = AsUtc(key.NotAfterUtc);
                if (notAfter <= notBefore
                    || notAfter - notBefore > TimeSpan.FromDays(400)
                    || notAfter > expires)
                    return "مدة صلاحية مفتاح إصدار في سجل التحديث غير معقولة أو تتجاوز صلاحية السجل، فرفض البرنامج تثبيته.";
            }
            return null;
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
            // الاسم الموحد غير المبطّن، والمبطّن القديم بديل
            // تاريخي مقبول عند القراءة فقط (انظر DeltaUpdate)
            bool hasDelta = DeltaUpdate
                .DeltaAssetNameCandidates(descriptor.Version)
                .Any(seen.Contains);
            bool hasInstaller = descriptor.Assets.Any(a =>
                a.Name.StartsWith("triplea.v", StringComparison.OrdinalIgnoreCase)
                && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (!hasInstaller
                || !seen.Contains(DeltaUpdate.ManifestAssetName)
                || !hasDelta)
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
        /// إعادة تحقق سلسلة الثقة المرحلية لحظة التطبيق/الإطلاق:
        /// عملية التطبيق المنفصلة لا تثق بأن التحقق حدث قبل
        /// إغلاق البرنامج؛ سجل المفاتيح وتوقيعاته وبيان الإصدار
        /// وتوقيعه في المجلد المرحلي يُعاد فحصهم كلهم، وبصمة
        /// الأصل المقصود يجب أن تكون في البيان. غير مسلّح =
        /// لا شيء يُفحص (مسار انتقالي كما كان).
        /// </summary>
        internal static bool VerifyStagedDescriptor(
            string stagingDir, string expectedTag, string assetName,
            string expectedAssetSha256, out string error)
            => VerifyStagedDescriptor(
                stagingDir, expectedTag, assetName,
                expectedAssetSha256, ProductionRootKeys,
                ProductionRootThreshold,
                ProductionRevokedRootKeyIds,
                CurrentInstalledVersion(), out error);

        /// <summary>
        /// نفس إعادة الفحص بمجموعة جذر صريحة (للاختبار بمفاتيح
        /// مؤقتة، ولأي مستدعٍ مستقبلي): مسلّح وملفات السلسلة
        /// غائبة من المرحلي — كأن بقيت بصمة فقط — = رفض،
        /// وتهيئة ناقصة = رفض، ولا يمرّ بلا فحص إلا غير
        /// المسلّح أصلًا (انتقالي قبل المراسم).
        /// </summary>
        internal static bool VerifyStagedDescriptor(
            string stagingDir, string expectedTag, string assetName,
            string expectedAssetSha256,
            IReadOnlyList<TrustedKey> rootKeys, int rootThreshold,
            IReadOnlyList<string> revokedRootKeyIds,
            string currentVersion, out string error)
        {
            error = string.Empty;
            if (!IsArmed(rootKeys)) return true;
            byte[]? ReadBytes(string name)
            {
                string path = Path.Combine(stagingDir, name);
                return File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            string? ReadText(string name)
            {
                string path = Path.Combine(stagingDir, name);
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            DescriptorVerdict verdict = Verify(
                ReadBytes(DescriptorAssetName), ReadText(SignatureAssetName),
                ReadBytes(KeyringAssetName), ReadText(KeyringSignatureAssetName),
                expectedTag, currentVersion,
                UpdateRollbackFloor.Default.Read(),
                UpdateKeyringFloor.Default.Read(), DateTime.UtcNow,
                rootKeys, rootThreshold, revokedRootKeyIds);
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
    /// حد سجل المفاتيح: أعلى رقم سجل قُبل على هذا الجهاز.
    /// سجل أقدم منه مرفوض حتى لو وقّعته عتبة الجذر، فلا يُعاد
    /// إحياء مفتاح إصدار أُلغي في سجل أحدث بتقديم السجل
    /// القديم. لا ينقص أبدًا، كتابة ذرية، وملف تالف/غائب =
    /// لا حد بعد (انتهاء السجل يبقى حارس التجميد).
    /// </summary>
    internal sealed class UpdateKeyringFloor
    {
        private readonly string _path;

        internal UpdateKeyringFloor(string path) => _path = path;

        internal static UpdateKeyringFloor Default => new(Path.Combine(
            AppProfile.LocalRoot, "update-keyring-floor.txt"));

        internal int? Read()
        {
            try
            {
                if (!File.Exists(_path)) return null;
                foreach (string line in File.ReadAllLines(_path))
                {
                    string trimmed = line.Trim();
                    if (trimmed.StartsWith("keyringVersion=",
                            StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(
                            trimmed["keyringVersion=".Length..],
                            out int floor) && floor >= 1)
                        return floor;
                }
            }
            catch { /* حد غير مقروء لا يوقف البرنامج */ }
            return null;
        }

        internal void Record(int acceptedKeyringVersion)
        {
            try
            {
                int? existing = Read();
                if (existing != null && existing.Value >= acceptedKeyringVersion)
                    return;
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                string temp = _path + ".tmp-" + Guid.NewGuid().ToString("N");
                File.WriteAllText(temp,
                    "keyringVersion=" + acceptedKeyringVersion
                    + Environment.NewLine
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
