using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>نتيجة توقيع مستند ETA: التوقيع Base64 ومرجعه ووسمه.</summary>
    public sealed record EtaSignatureResult(
        string SignatureBase64,
        string Reference,
        bool IsSimulation,
        string CanonicalHashHex,
        DateTimeOffset SignedAtUtc);

    /// <summary>
    /// موقّع مستند ETA. التنفيذ الحقيقي يحتاج شهادة الختم
    /// الإلكتروني للمكتب على توكن/HSM؛ لا مفتاح ولا شهادة
    /// مخترعة هنا، والمحاكاة موسومة صراحة ولا تصلح للإنتاج.
    /// </summary>
    public interface IEtaDocumentSigner
    {
        /// <summary>true للمحاكاة فقط؛ توقيعها مرفوض عند ETA حتمًا.</summary>
        bool IsSimulation { get; }

        /// <summary>مرجع يُسجَّل في دورة الحياة، لا التوقيع نفسه.</summary>
        string Reference { get; }

        /// <summary>توقيع حمولة JSON (بلا signatures أو بها؛ تُستبعد).</summary>
        EtaSignatureResult Sign(string documentJson);
    }

    /// <summary>
    /// مصدر مفتاح خام لموقّع خارجي (توكن USB عبر وسيطه، HSM،
    /// خدمة توقيع): شهادة DER وتوقيع RSA PKCS#1 v1.5 بـSHA-256
    /// على بايتات سمات CMS الموقعة. المفتاح الخاص لا يمر هنا.
    /// </summary>
    public interface IEtaRawRsaKeySource
    {
        byte[] CertificateDer { get; }
        string Reference { get; }
        bool IsSimulation { get; }
        byte[] SignSha256Pkcs1(byte[] data);
    }

    /// <summary>
    /// توقيع CAdES-BES منفصل (detached CMS SignedData) كما تشترط
    /// ETA: بصمة SHA-256 للنص القانوني، وسمات موقعة أربع
    /// (contentType=digestedData، signingTime، messageDigest،
    /// signingCertificateV2 ببصمة الشهادة)، وتوقيع RSA على
    /// ترميز DER لمجموعة السمات، والشهادة مضمنة في البنية.
    /// البنية تُبنى بترميز DER صريح هنا بلا مكتبة CMS خارجية،
    /// ويتحقق منها <see cref="EtaCadesBesVerifier"/>.
    /// قبول ETA الفعلي لا يُثبت إلا على بيئة ما قبل الإنتاج
    /// بشهادة الختم الحقيقية واعتماد ERP المسجل.
    /// </summary>
    public sealed class EtaCadesBesSigner : IEtaDocumentSigner
    {
        private readonly IEtaRawRsaKeySource _keySource;
        private readonly Func<DateTimeOffset> _clock;

        public EtaCadesBesSigner(
            IEtaRawRsaKeySource keySource,
            Func<DateTimeOffset>? clock = null)
        {
            _keySource = keySource
                ?? throw new ArgumentNullException(nameof(keySource));
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
        }

        public bool IsSimulation => _keySource.IsSimulation;
        public string Reference => _keySource.Reference;

        public EtaSignatureResult Sign(string documentJson)
        {
            var canonical = EtaCanonicalSerializer.Serialize(documentJson);
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
            var certDer = _keySource.CertificateDer;
            if (certDer == null || certDer.Length == 0)
                throw new InvalidOperationException(
                    "شهادة التوقيع غير موجودة؛ لا توقيع بلا شهادة ختم.");
            var certHash = SHA256.HashData(certDer);
            var signedAt = _clock().ToUniversalTime();

            var attributes = new List<byte[]>
            {
                EtaDer.Attribute(
                    EtaDer.OidContentType,
                    EtaDer.Oid(EtaDer.OidDigestedData)),
                EtaDer.Attribute(
                    EtaDer.OidSigningTime,
                    EtaDer.UtcTime(signedAt)),
                EtaDer.Attribute(
                    EtaDer.OidMessageDigest,
                    EtaDer.OctetString(digest)),
                EtaDer.Attribute(
                    EtaDer.OidSigningCertificateV2,
                    EtaDer.Sequence(EtaDer.Sequence(
                        EtaDer.Sha256Algorithm(),
                        EtaDer.OctetString(certHash))))
            };
            // DER SET OF: ترتيب معجمي لترميز كل سمة.
            attributes.Sort(EtaDer.CompareBytes);
            var signedAttrsContent = EtaDer.Concat(attributes);
            var signedAttrsForSigning =
                EtaDer.Tlv(0x31, signedAttrsContent);
            var signature = _keySource.SignSha256Pkcs1(
                signedAttrsForSigning);
            if (signature == null || signature.Length == 0)
                throw new InvalidOperationException(
                    "مصدر المفتاح لم يُنتج توقيعًا.");

            var (issuerDer, serialDer) =
                EtaDer.IssuerAndSerial(certDer);
            var signerInfo = EtaDer.Sequence(
                EtaDer.Integer(new byte[] { 1 }),
                EtaDer.Sequence(issuerDer, serialDer),
                EtaDer.Sha256Algorithm(),
                EtaDer.Tlv(0xA0, signedAttrsContent),
                EtaDer.RsaAlgorithm(),
                EtaDer.OctetString(signature));
            var signedData = EtaDer.Sequence(
                EtaDer.Integer(new byte[] { 1 }),
                EtaDer.Tlv(0x31, EtaDer.Sha256Algorithm()),
                EtaDer.Sequence(EtaDer.Oid(EtaDer.OidDigestedData)),
                EtaDer.Tlv(0xA0, certDer),
                EtaDer.Tlv(0x31, signerInfo));
            var contentInfo = EtaDer.Sequence(
                EtaDer.Oid(EtaDer.OidSignedData),
                EtaDer.Tlv(0xA0, signedData));

            return new EtaSignatureResult(
                Convert.ToBase64String(contentInfo),
                Reference,
                IsSimulation,
                Convert.ToHexString(digest).ToLowerInvariant(),
                signedAt);
        }
    }

    /// <summary>
    /// مصدر مفتاح من شهادة X509 بمفتاحها الخاص (مخزن ويندوز أو
    /// توكن ظاهر كشهادة بمفتاح CNG). الشهادة يزوّدها المستدعي؛
    /// غياب المفتاح الخاص أو كونه غير RSA رفض صريح.
    /// </summary>
    public sealed class EtaX509KeySource : IEtaRawRsaKeySource, IDisposable
    {
        private readonly X509Certificate2 _certificate;
        private readonly RSA _rsa;

        public EtaX509KeySource(X509Certificate2 certificate)
        {
            _certificate = certificate
                ?? throw new ArgumentNullException(nameof(certificate));
            if (!certificate.HasPrivateKey)
                throw new InvalidOperationException(
                    "شهادة التوقيع بلا مفتاح خاص؛ الختم على التوكن "
                    + "يجب أن يظهر بمفتاحه أو يُستخدم وسيط توقيع.");
            _rsa = certificate.GetRSAPrivateKey()
                ?? throw new InvalidOperationException(
                    "مفتاح شهادة التوقيع ليس RSA؛ ETA لا تقبل غيره.");
            CertificateDer = certificate.RawData;
            Reference = "x509:" + certificate.Thumbprint;
        }

        public byte[] CertificateDer { get; }
        public string Reference { get; }
        public bool IsSimulation => false;

        public byte[] SignSha256Pkcs1(byte[] data) =>
            _rsa.SignData(
                data, HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);

        public void Dispose() => _rsa.Dispose();
    }

    /// <summary>
    /// محاكاة توقيع بشهادة ذاتية مؤقتة مولّدة في الذاكرة:
    /// بنية CAdES-BES حقيقية الشكل للاختبار المحلي فقط،
    /// موسومة SIMULATION في اسم الشهادة ومرجعها، ومرفوضة
    /// عند ETA لأن سلسلتها لا تنتهي لجهة اعتماد مصرية.
    /// لا تُستخدم في إنتاج ولا تُحفظ شهادتها في أي مكان.
    /// </summary>
    public sealed class EtaSimulationSigner : IEtaDocumentSigner, IDisposable
    {
        private readonly RSA _rsa;
        private readonly X509Certificate2 _certificate;
        private readonly EtaCadesBesSigner _inner;

        public EtaSimulationSigner(Func<DateTimeOffset>? clock = null)
        {
            _rsa = RSA.Create(2048);
            var request = new CertificateRequest(
                "CN=TRIPLE.A ETA SIMULATION ONLY - NOT AN ETA SEAL",
                _rsa,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            var now = DateTimeOffset.UtcNow;
            _certificate = request.CreateSelfSigned(
                now.AddMinutes(-5), now.AddDays(1));
            _inner = new EtaCadesBesSigner(
                new SimulationKeySource(_certificate, _rsa), clock);
        }

        public bool IsSimulation => true;
        public string Reference => _inner.Reference;

        public EtaSignatureResult Sign(string documentJson) =>
            _inner.Sign(documentJson);

        public void Dispose()
        {
            _certificate.Dispose();
            _rsa.Dispose();
        }

        private sealed class SimulationKeySource : IEtaRawRsaKeySource
        {
            private readonly RSA _rsa;

            public SimulationKeySource(
                X509Certificate2 certificate, RSA rsa)
            {
                CertificateDer = certificate.RawData;
                _rsa = rsa;
            }

            public byte[] CertificateDer { get; }
            public string Reference =>
                "SIMULATION:self-signed-test-certificate";
            public bool IsSimulation => true;

            public byte[] SignSha256Pkcs1(byte[] data) =>
                _rsa.SignData(
                    data, HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1);
        }
    }

    /// <summary>
    /// تحقق محلي من توقيع CAdES-BES الذي تنتجه هذه الطبقة:
    /// بنية CMS، بصمة المستند داخل messageDigest، بصمة الشهادة
    /// داخل signingCertificateV2، وتوقيع RSA بالمفتاح العام
    /// للشهادة المضمنة. لا يتحقق من سلسلة الاعتماد ولا الإلغاء؛
    /// ذلك عند ETA وجهة الاعتماد.
    /// </summary>
    public static class EtaCadesBesVerifier
    {
        public static bool Verify(
            string documentJson,
            string signatureBase64,
            out IReadOnlyList<string> errors)
        {
            var list = new List<string>();
            errors = list;
            byte[] der;
            try
            {
                der = Convert.FromBase64String(signatureBase64 ?? string.Empty);
            }
            catch (FormatException)
            {
                list.Add("التوقيع ليس Base64 صالحًا.");
                return false;
            }

            try
            {
                var root = EtaDer.Parse(der, 0, der.Length);
                var signedData = EtaDer.Child(
                    EtaDer.Child(root, 1), 0);
                byte[]? certDer = null;
                EtaDer.Node? signerInfo = null;
                foreach (var child in signedData.Children)
                {
                    if (child.Tag == 0xA0 && child.Children.Count > 0)
                        certDer = child.Children[0].Raw;
                    if (child.Tag == 0x31 && child.Children.Count > 0
                        && child.Children[0].Tag == 0x30
                        && child.Children[0].Children.Count >= 6)
                        signerInfo = child.Children[0];
                }
                if (certDer == null)
                    list.Add("لا شهادة مضمنة في التوقيع.");
                if (signerInfo == null)
                    list.Add("لا SignerInfo في التوقيع.");
                if (certDer == null || signerInfo == null)
                    return false;

                EtaDer.Node? signedAttrs = null;
                byte[]? signature = null;
                foreach (var child in signerInfo.Children)
                {
                    if (child.Tag == 0xA0)
                        signedAttrs = child;
                    if (child.Tag == 0x04)
                        signature = child.Content;
                }
                if (signedAttrs == null || signature == null)
                {
                    list.Add("سمات موقعة أو توقيع مفقود.");
                    return false;
                }

                var canonical =
                    EtaCanonicalSerializer.Serialize(documentJson);
                var digest = SHA256.HashData(
                    Encoding.UTF8.GetBytes(canonical));
                var certHash = SHA256.HashData(certDer);
                var foundDigest = false;
                var foundCertHash = false;
                foreach (var attr in signedAttrs.Children)
                {
                    var oid = EtaDer.OidText(attr.Children[0].Content);
                    var values = attr.Children[1];
                    if (oid == "1.2.840.113549.1.9.4"
                        && values.Children.Count > 0)
                    {
                        foundDigest = EtaDer.BytesEqual(
                            values.Children[0].Content, digest);
                    }
                    if (oid == "1.2.840.113549.1.9.16.2.47")
                    {
                        foundCertHash = ContainsBytes(
                            attr.Raw, certHash);
                    }
                }
                if (!foundDigest)
                    list.Add("بصمة المستند في التوقيع لا تطابق حمولته.");
                if (!foundCertHash)
                    list.Add("بصمة الشهادة في signingCertificateV2 لا تطابق الشهادة المضمنة.");

                using var certificate =
                    new X509Certificate2(certDer);
                using var rsa = certificate.GetRSAPublicKey();
                if (rsa == null)
                {
                    list.Add("شهادة التوقيع بلا مفتاح RSA عام.");
                    return false;
                }
                var attrsForVerify = EtaDer.Tlv(
                    0x31, signedAttrs.Content);
                if (!rsa.VerifyData(
                        attrsForVerify, signature,
                        HashAlgorithmName.SHA256,
                        RSASignaturePadding.Pkcs1))
                    list.Add("توقيع RSA على السمات غير صالح.");
                return list.Count == 0;
            }
            catch (Exception ex)
            {
                list.Add("بنية التوقيع غير قابلة للقراءة: " + ex.Message);
                return false;
            }
        }

        private static bool ContainsBytes(byte[] haystack, byte[] needle)
        {
            for (var i = 0; i + needle.Length <= haystack.Length; i++)
            {
                var ok = true;
                for (var j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j]) { ok = false; break; }
                }
                if (ok) return true;
            }
            return false;
        }
    }

    /// <summary>ترميز وقراءة DER بالقدر الذي تحتاجه بنية CMS هنا.</summary>
    internal static class EtaDer
    {
        public static readonly int[] OidSignedData =
            { 1, 2, 840, 113549, 1, 7, 2 };
        public static readonly int[] OidDigestedData =
            { 1, 2, 840, 113549, 1, 7, 5 };
        public static readonly int[] OidContentType =
            { 1, 2, 840, 113549, 1, 9, 3 };
        public static readonly int[] OidSigningTime =
            { 1, 2, 840, 113549, 1, 9, 5 };
        public static readonly int[] OidMessageDigest =
            { 1, 2, 840, 113549, 1, 9, 4 };
        public static readonly int[] OidSigningCertificateV2 =
            { 1, 2, 840, 113549, 1, 9, 16, 2, 47 };
        private static readonly int[] OidSha256 =
            { 2, 16, 840, 1, 101, 3, 4, 2, 1 };
        private static readonly int[] OidRsaEncryption =
            { 1, 2, 840, 113549, 1, 1, 1 };

        public sealed class Node
        {
            public int Tag;
            public byte[] Raw = Array.Empty<byte>();
            public byte[] Content = Array.Empty<byte>();
            public List<Node> Children = new List<Node>();
        }

        public static byte[] Tlv(int tag, byte[] content)
        {
            var bytes = new List<byte> { (byte)tag };
            if (content.Length < 128)
            {
                bytes.Add((byte)content.Length);
            }
            else
            {
                var lengthBytes = new List<byte>();
                var length = content.Length;
                while (length > 0)
                {
                    lengthBytes.Insert(0, (byte)(length & 0xFF));
                    length >>= 8;
                }
                bytes.Add((byte)(0x80 | lengthBytes.Count));
                bytes.AddRange(lengthBytes);
            }
            bytes.AddRange(content);
            return bytes.ToArray();
        }

        public static byte[] Sequence(params byte[][] parts) =>
            Tlv(0x30, Concat(parts));

        public static byte[] OctetString(byte[] content) =>
            Tlv(0x04, content);

        public static byte[] Integer(byte[] content) =>
            Tlv(0x02, content);

        public static byte[] Attribute(int[] oid, byte[] value) =>
            Sequence(Oid(oid), Tlv(0x31, value));

        public static byte[] Sha256Algorithm() =>
            Sequence(Oid(OidSha256), Tlv(0x05, Array.Empty<byte>()));

        public static byte[] RsaAlgorithm() =>
            Sequence(
                Oid(OidRsaEncryption),
                Tlv(0x05, Array.Empty<byte>()));

        public static byte[] UtcTime(DateTimeOffset value)
        {
            var text = value.ToUniversalTime().ToString(
                "yyMMddHHmmss'Z'",
                System.Globalization.CultureInfo.InvariantCulture);
            return Tlv(0x17, Encoding.ASCII.GetBytes(text));
        }

        public static byte[] Oid(int[] arcs)
        {
            var content = new List<byte>
            {
                (byte)(arcs[0] * 40 + arcs[1])
            };
            for (var i = 2; i < arcs.Length; i++)
            {
                var arc = arcs[i];
                var encoded = new List<byte> { (byte)(arc & 0x7F) };
                arc >>= 7;
                while (arc > 0)
                {
                    encoded.Insert(0, (byte)((arc & 0x7F) | 0x80));
                    arc >>= 7;
                }
                content.AddRange(encoded);
            }
            return Tlv(0x06, content.ToArray());
        }

        public static string OidText(byte[] content)
        {
            if (content.Length == 0) return string.Empty;
            var arcs = new List<int>
            {
                content[0] / 40, content[0] % 40
            };
            var value = 0;
            for (var i = 1; i < content.Length; i++)
            {
                value = (value << 7) | (content[i] & 0x7F);
                if ((content[i] & 0x80) == 0)
                {
                    arcs.Add(value);
                    value = 0;
                }
            }
            return string.Join(".", arcs);
        }

        public static byte[] Concat(IEnumerable<byte[]> parts)
        {
            var bytes = new List<byte>();
            foreach (var part in parts) bytes.AddRange(part);
            return bytes.ToArray();
        }

        public static int CompareBytes(byte[] left, byte[] right)
        {
            var count = Math.Min(left.Length, right.Length);
            for (var i = 0; i < count; i++)
            {
                if (left[i] != right[i])
                    return left[i].CompareTo(right[i]);
            }
            return left.Length.CompareTo(right.Length);
        }

        public static bool BytesEqual(byte[] left, byte[] right) =>
            CompareBytes(left, right) == 0;

        /// <summary>استخراج اسم المُصدِر والرقم المسلسل من شهادة DER.</summary>
        public static (byte[] IssuerDer, byte[] SerialDer)
            IssuerAndSerial(byte[] certDer)
        {
            var cert = Parse(certDer, 0, certDer.Length);
            var tbs = Child(cert, 0);
            var index = 0;
            if (tbs.Children.Count > 0
                && tbs.Children[0].Tag == 0xA0)
                index = 1; // version [0] EXPLICIT
            var serial = Child(tbs, index);
            var issuer = Child(tbs, index + 2);
            return (issuer.Raw, serial.Raw);
        }

        public static Node Child(Node parent, int index)
        {
            if (index < 0 || index >= parent.Children.Count)
                throw new InvalidOperationException(
                    "بنية DER ناقصة عند العنصر " + index + ".");
            return parent.Children[index];
        }

        public static Node Parse(byte[] data, int offset, int length)
        {
            var end = offset + length;
            if (offset + 2 > end)
                throw new InvalidOperationException("DER قصير.");
            var tag = data[offset];
            var pos = offset + 1;
            var firstLength = data[pos++];
            int contentLength;
            if ((firstLength & 0x80) == 0)
            {
                contentLength = firstLength;
            }
            else
            {
                var count = firstLength & 0x7F;
                if (count == 0 || count > 4 || pos + count > end)
                    throw new InvalidOperationException(
                        "طول DER غير مدعوم.");
                contentLength = 0;
                for (var i = 0; i < count; i++)
                    contentLength = (contentLength << 8) | data[pos++];
            }
            if (pos + contentLength > end)
                throw new InvalidOperationException(
                    "محتوى DER يتجاوز حدوده.");
            var node = new Node
            {
                Tag = tag,
                Raw = Slice(data, offset, pos + contentLength - offset),
                Content = Slice(data, pos, contentLength)
            };
            // عناصر مركبة: SEQUENCE/SET و[0] السياقية هنا.
            if (tag == 0x30 || tag == 0x31 || tag == 0xA0)
            {
                var childOffset = pos;
                var childEnd = pos + contentLength;
                while (childOffset < childEnd)
                {
                    var child = Parse(
                        data, childOffset, childEnd - childOffset);
                    node.Children.Add(child);
                    childOffset += child.Raw.Length;
                }
            }
            return node;
        }

        private static byte[] Slice(byte[] data, int offset, int length)
        {
            var result = new byte[length];
            Array.Copy(data, offset, result, 0, length);
            return result;
        }
    }
}
