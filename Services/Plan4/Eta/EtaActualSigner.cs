using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;

namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>
    /// واجهة توقيع ETA للإرسال الفعلي. التنفيذ الحقيقي يوقّع
    /// بختم إلكتروني (eSeal) على توكن USB أو HSM عبر
    /// <see cref="IEtaRawRsaKeySource"/>؛ المفتاح الخاص لا
    /// يمر في البرنامج ولا يُحفظ. المحاكاة للاختبار فقط
    /// وموسومة، وعميل ETA يرفض إرسالها لأي بيئة حقيقية.
    /// </summary>
    public interface IEtaSigner
    {
        bool IsSimulation { get; }
        string Reference { get; }
        EtaSignatureResult Sign(string documentJson);
    }

    /// <summary>
    /// موقّع CAdES-BES (CMS SignedData منفصل) جاهز للربط
    /// بالختم الحقيقي: بصمة SHA-256 للنص القانوني الرسمي
    /// (<see cref="EtaOfficialCanonicalSerializer"/>)، سمات
    /// موقعة أربع (contentType=digestedData، signingTime،
    /// messageDigest، signingCertificateV2)، توقيع RSA
    /// PKCS#1 v1.5 بـSHA-256 من مصدر المفتاح الخارجي
    /// (توكن ظاهر كشهادة CNG، أو وسيط PKCS#11/HSM يطبق
    /// IEtaRawRsaKeySource)، والشهادة مضمنة في البنية.
    /// صلاحية الشهادة تُفحص قبل التوقيع؛ سلسلة الاعتماد
    /// ومطابقة رقم التسجيل يتحقق منهما ETA عند الاستلام.
    /// </summary>
    public sealed class EtaCadesActualSigner
        : IEtaSigner, IEtaDocumentSigner
    {
        private readonly IEtaRawRsaKeySource _keySource;
        private readonly Func<DateTimeOffset> _clock;

        public EtaCadesActualSigner(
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
            var canonical =
                EtaOfficialCanonicalSerializer.Serialize(documentJson);
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
            var certDer = _keySource.CertificateDer;
            if (certDer == null || certDer.Length == 0)
                throw new InvalidOperationException(
                    "شهادة الختم الإلكتروني غير موجودة؛ "
                    + "لا توقيع بلا شهادة.");
            var signedAt = _clock().ToUniversalTime();
            ValidateCertificateWindow(certDer, signedAt);
            var certHash = SHA256.HashData(certDer);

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
            attributes.Sort(EtaDer.CompareBytes);
            var signedAttrsContent = EtaDer.Concat(attributes);
            var signature = _keySource.SignSha256Pkcs1(
                EtaDer.Tlv(0x31, signedAttrsContent));
            if (signature == null || signature.Length == 0)
                throw new InvalidOperationException(
                    "مصدر مفتاح الختم لم يُنتج توقيعًا؛ "
                    + "تحقق من التوكن/الوسيط وأعد المحاولة.");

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

        private static void ValidateCertificateWindow(
            byte[] certDer, DateTimeOffset atUtc)
        {
            X509Certificate2 certificate;
            try
            {
                certificate = new X509Certificate2(certDer);
            }
            catch (CryptographicException ex)
            {
                throw new InvalidOperationException(
                    "شهادة الختم غير قابلة للقراءة: " + ex.Message, ex);
            }
            using (certificate)
            {
                var notBefore =
                    new DateTimeOffset(certificate.NotBefore.ToUniversalTime());
                var notAfter =
                    new DateTimeOffset(certificate.NotAfter.ToUniversalTime());
                if (atUtc < notBefore)
                    throw new InvalidOperationException(
                        "شهادة الختم لم تبدأ صلاحيتها بعد (تبدأ "
                        + notBefore.ToString("yyyy-MM-dd") + ").");
                if (atUtc > notAfter)
                    throw new InvalidOperationException(
                        "شهادة الختم منتهية الصلاحية منذ "
                        + notAfter.ToString("yyyy-MM-dd")
                        + "؛ جدّد الختم قبل أي إرسال.");
            }
        }

        /// <summary>
        /// إدخال التوقيع في حمولة المستند بصيغة signatures
        /// القائمة في الباني الحالي (signatureType/value).
        /// ملحوظة موثقة: جداول SDK تسمي الحقل type؛ تأكيد
        /// الاسم الفعلي في JSON يكون على preprod بعينة رسمية
        /// قبل الإنتاج، ولا يُغيَّر هنا صامتًا عن الباني.
        /// </summary>
        public static string InsertIssuerSignature(
            string documentJson, string signatureBase64)
        {
            if (string.IsNullOrWhiteSpace(signatureBase64))
                throw new ArgumentException(
                    "قيمة التوقيع فارغة.", nameof(signatureBase64));
            var node = JsonNode.Parse(documentJson) as JsonObject
                ?? throw new ArgumentException(
                    "حمولة مستند ETA ليست كائن JSON.",
                    nameof(documentJson));
            node["signatures"] = new JsonArray
            {
                new JsonObject
                {
                    ["signatureType"] = "I",
                    ["value"] = signatureBase64
                }
            };
            return node.ToJsonString();
        }
    }

    /// <summary>
    /// محاكاة توقيع للاختبار فقط: شهادة ذاتية مؤقتة في
    /// الذاكرة لا تُحفظ، بنية CAdES-BES صحيحة الشكل فوق
    /// النص القانوني الرسمي، موسومة SIMULATION في الاسم
    /// والمرجع. مرفوضة عند ETA حتمًا (لا سلسلة اعتماد
    /// مصرية ولا رقم تسجيل)، وعميل ETA يمنع إرسالها.
    /// </summary>
    public sealed class EtaTestSimulationSigner : IEtaSigner, IDisposable
    {
        private readonly RSA _rsa;
        private readonly X509Certificate2 _certificate;
        private readonly EtaCadesActualSigner _inner;

        public EtaTestSimulationSigner(Func<DateTimeOffset>? clock = null)
        {
            _rsa = RSA.Create(2048);
            var request = new CertificateRequest(
                "CN=TRIPLE.A ETA TEST SIMULATION - NOT AN ETA SEAL",
                _rsa,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            var now = DateTimeOffset.UtcNow;
            _certificate = request.CreateSelfSigned(
                now.AddMinutes(-5), now.AddDays(1));
            _inner = new EtaCadesActualSigner(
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
                "SIMULATION:test-self-signed-certificate";
            public bool IsSimulation => true;

            public byte[] SignSha256Pkcs1(byte[] data) =>
                _rsa.SignData(
                    data, HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1);
        }
    }
}
