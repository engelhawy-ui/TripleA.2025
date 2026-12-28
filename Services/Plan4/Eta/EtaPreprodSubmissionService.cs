using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>
    /// إعداد إرسال ETA لبيئة ما قبل الإنتاج (preprod) فقط —
    /// نقطة 10. منفصل تمامًا عن الإنتاج: لا حقل بيئة هنا
    /// أصلًا، فلا إعداد يستطيع تحويل هذه الخدمة لإنتاج،
    /// وعميل ETA يُبنى دائمًا PreProduction مع
    /// AllowProduction=false.
    ///
    /// الأسرار لا تُضمَّن في الكود ولا القاعدة ولا الإعدادات
    /// النصية: Client Secret يُجلب وقت طلب الرمز من مزوّد،
    /// والافتراضي متغير بيئة على جهاز التشغيل يضعه المسؤول
    /// خارج البرنامج. الختم شهادة في مخزن ويندوز (توكن يظهر
    /// كشهادة CNG) تُختار ببصمتها؛ المفتاح الخاص لا يمر
    /// في البرنامج ولا يُحفظ.
    ///
    /// الافتراضي مقفل: Enabled=false حتى يُفعَّل صراحة
    /// (TRIPLEA_ETA_PREPROD_ENABLED=1) مع اعتماد ERP
    /// وبصمة شهادة ختم تجريبي/فعلي لبيئة ما قبل الإنتاج.
    /// </summary>
    public sealed record EtaPreprodConfig(
        bool Enabled,
        string? ClientId,
        Func<string?> ClientSecretProvider,
        string? CertificateThumbprint,
        string? OnBehalfOfRegistrationNumber = null)
    {
        public const string EnabledVariable =
            "TRIPLEA_ETA_PREPROD_ENABLED";
        public const string ClientIdVariable =
            "TRIPLEA_ETA_PREPROD_CLIENT_ID";
        public const string ClientSecretVariable =
            "TRIPLEA_ETA_PREPROD_CLIENT_SECRET";
        public const string CertificateThumbprintVariable =
            "TRIPLEA_ETA_PREPROD_CERT_THUMBPRINT";
        public const string OnBehalfOfVariable =
            "TRIPLEA_ETA_PREPROD_ON_BEHALF_OF";

        /// <summary>
        /// قراءة الإعداد من متغيرات بيئة الجهاز. السر نفسه
        /// لا يُقرأ هنا؛ المزوّد يقرؤه وقت طلب الرمز فقط.
        /// </summary>
        public static EtaPreprodConfig FromEnvironment(
            Func<string, string?>? readVariable = null)
        {
            readVariable ??= Environment.GetEnvironmentVariable;
            string? Get(string name)
            {
                string? value = readVariable(name)?.Trim();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
            return new EtaPreprodConfig(
                Enabled: Get(EnabledVariable) == "1",
                ClientId: Get(ClientIdVariable),
                ClientSecretProvider: () => Get(ClientSecretVariable),
                CertificateThumbprint:
                    Get(CertificateThumbprintVariable),
                OnBehalfOfRegistrationNumber: Get(OnBehalfOfVariable));
        }

        internal bool HasClientSecret =>
            !string.IsNullOrWhiteSpace(ClientSecretProvider?.Invoke());

        /// <summary>
        /// أسباب عدم الجاهزية بالعربية، بلا أي قيمة سرية.
        /// فارغة = جاهز لمحاولة preprod (لا يعني نجاحها).
        /// </summary>
        public IReadOnlyList<string> ReadinessProblems()
        {
            var problems = new List<string>();
            if (!Enabled)
                problems.Add(
                    "إرسال ETA لما قبل الإنتاج غير مفعَّل على هذا الجهاز (يلزم "
                    + EnabledVariable + "=1 بقرار مسؤول).");
            if (string.IsNullOrWhiteSpace(ClientId))
                problems.Add(
                    "Client ID لتسجيل ERP في بيئة ما قبل الإنتاج غير مضبوط ("
                    + ClientIdVariable + ").");
            if (!HasClientSecret)
                problems.Add(
                    "Client Secret لبيئة ما قبل الإنتاج غير متاح من مخزن أسرار الجهاز ("
                    + ClientSecretVariable + ")؛ لا يُكتب في الكود أو القاعدة.");
            if (string.IsNullOrWhiteSpace(CertificateThumbprint))
                problems.Add(
                    "بصمة شهادة الختم (توكن/HSM) غير مضبوطة ("
                    + CertificateThumbprintVariable
                    + ")؛ لا توقيع بمحاكاة ولا بلا ختم.");
            return problems;
        }

        public bool IsReady => ReadinessProblems().Count == 0;

        /// <summary>سطر حالة صريح للواجهة، بلا أسرار.</summary>
        public string StatusText => IsReady
            ? "ETA ما قبل الإنتاج مهيأ على هذا الجهاز (اعتماد ERP وختم مضبوطان). "
              + "الإنتاج مقفل: هذه الخدمة لا ترسل للإنتاج أصلًا."
            : "ETA ما قبل الإنتاج غير جاهز: "
              + string.Join(" ", ReadinessProblems())
              + " الإنتاج مقفل افتراضيًا ولا يُفتح من هنا.";
    }

    /// <summary>خطأ بوابة preprod برسالة عربية ورمز ثابت، بلا أسرار.</summary>
    public sealed class EtaPreprodException : InvalidOperationException
    {
        public EtaPreprodException(string code, string arabicMessage)
            : base(arabicMessage) => Code = code;

        public string Code { get; }
    }

    /// <summary>ملخص عربي لنتيجة إرسال preprod واحد.</summary>
    public sealed record EtaPreprodSubmitOutcome(
        bool AcceptedForValidation,
        bool IsReplay,
        string? SubmissionUuid,
        string? EtaUuid,
        string? LongId,
        string ArabicSummary);

    /// <summary>
    /// خدمة إرسال ETA preprod المنفصلة (نقطة 10): بوابات
    /// قبل أي شبكة بالترتيب — صلاحية مستقلة
    /// (SubmitEtaPreProduction، مسؤول/مدير)، تأكيد صريح من
    /// المستدعي، جاهزية إعداد (تفعيل + اعتماد + ختم)،
    /// حمولة JSON برقم داخلي، موقّع غير محاكاة — ثم
    /// EtaActualClient على preprod حصرًا بعدم تكراره
    /// وأخطائه العربية. لا مسار إنتاج في هذه الخدمة:
    /// فتح الإنتاج قرار لاحق منفصل بعد نجاح preprod
    /// واعتماد، ولا يُدّعى هنا.
    ///
    /// حدود صريحة: مخزن عدم التكرار الافتراضي في ذاكرة
    /// الجلسة (حفظه الدائم في القاعدة خطوة لاحقة؛ ازدواج
    /// عبر إعادة تشغيل ترده المنظومة DuplicateSubmission).
    /// الحمولة يزوّدها المستدعي كما بُنيت؛ الخدمة لا تخترع
    /// بيانات مستند ولا ترسل مسودات فواتير شراء (المورد
    /// هو مصدّرها).
    /// </summary>
    public sealed class EtaPreprodSubmissionService
    {
        private readonly EtaPreprodConfig _config;
        private readonly Func<HttpClient> _httpClientFactory;
        private readonly Func<IEtaSigner> _signerFactory;
        private readonly IEtaSubmissionStore _store;

        public EtaPreprodSubmissionService(
            EtaPreprodConfig config,
            Func<HttpClient>? httpClientFactory = null,
            Func<IEtaSigner>? signerFactory = null,
            IEtaSubmissionStore? store = null)
        {
            _config = config
                ?? throw new ArgumentNullException(nameof(config));
            _httpClientFactory = httpClientFactory
                ?? (() => new HttpClient
                {
                    Timeout = TimeSpan.FromSeconds(60)
                });
            _signerFactory = signerFactory
                ?? (() => CreateWindowsCertificateSigner(
                    _config.CertificateThumbprint));
            _store = store ?? new EtaInMemorySubmissionStore();
        }

        public EtaPreprodConfig Config => _config;

        /// <summary>البيئة الوحيدة لهذه الخدمة، ثابتة لا إعداد.</summary>
        public EtaEnvironment Environment =>
            EtaEnvironment.PreProduction;

        public async Task<EtaPreprodSubmitOutcome> SubmitAsync(
            UserRole? role,
            string unsignedDocumentJson,
            bool confirmedPreprod,
            CancellationToken cancellationToken = default)
        {
            RequirePermission(role);
            if (!confirmedPreprod)
                throw new EtaPreprodException(
                    "eta.preprod_not_confirmed",
                    "لم يُؤكَّد الإرسال لبيئة ما قبل الإنتاج صراحة، فلم يُرسَل شيء.");
            RequireReady();
            string internalId = RequirePayload(unsignedDocumentJson);

            IEtaSigner signer = _signerFactory()
                ?? throw new EtaPreprodException(
                    "eta.preprod_signer_missing",
                    "موقّع الختم غير متاح؛ تحقق من التوكن/الشهادة وأعد المحاولة.");
            if (signer.IsSimulation)
                throw new EtaPreprodException(
                    "eta.preprod_simulation_signer_refused",
                    "توقيع المحاكاة لا يُرسَل حتى لما قبل الإنتاج؛ يلزم ختم إلكتروني على توكن أو HSM.");

            EtaActualClient client = CreateClient();
            EtaActualSubmissionResult result;
            try
            {
                result = await client.SignAndSubmitAsync(
                    unsignedDocumentJson, signer, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (EtaActualException)
            {
                // رسائل العميل عربية أصلًا وبلا أسرار
                throw;
            }
            catch (Exception ex) when (
                ex is not OperationCanceledException)
            {
                throw new EtaPreprodException(
                    "eta.preprod_submit_failed",
                    "تعذر إتمام إرسال ما قبل الإنتاج: " + ex.Message
                    + " لا تُعد الإرسال قبل الاستعلام إن كان الوصول للمنظومة محتملًا.");
            }

            EtaAcceptedDocument? accepted =
                result.Accepted.FirstOrDefault();
            EtaRejectedDocument? rejected =
                result.Rejected.FirstOrDefault();
            string summary = accepted != null
                ? "أُرسل لبيئة ما قبل الإنتاج فقط وقبلته المنظومة للتحقق "
                  + "(قبول دخول تحقق، لا صحة نهائية). الرقم الداخلي: "
                  + accepted.InternalId + "، معرّف ETA: "
                  + accepted.Uuid
                  + (result.IsReplay
                      ? " (نتيجة محفوظة، لم يحدث إرسال مكرر)."
                      : ". استعلم عن الحالة النهائية قبل أي اعتماد.")
                : "أُرسل لبيئة ما قبل الإنتاج فقط ورفضته المنظومة عند الإرسال"
                  + (rejected != null
                      ? ": " + rejected.Message
                        + (string.IsNullOrWhiteSpace(rejected.Code)
                            ? string.Empty
                            : " (" + rejected.Code + ")")
                      : " بلا تفصيل.")
                  + " صحّح ثم أعد الإرسال؛ الإنتاج لم يُمس.";
            return new EtaPreprodSubmitOutcome(
                accepted != null, result.IsReplay,
                result.SubmissionUuid, accepted?.Uuid,
                accepted?.LongId, summary);
        }

        /// <summary>
        /// استعلام حالة مستند في preprod بنفس الصلاحية
        /// والجاهزية؛ قراءة فقط لكنها شبكة فلا تُفتح بلا بوابة.
        /// </summary>
        public async Task<EtaActualDocumentStatus>
            GetDocumentStatusAsync(
                UserRole? role, string etaUuid,
                CancellationToken cancellationToken = default)
        {
            RequirePermission(role);
            RequireReady();
            if (string.IsNullOrWhiteSpace(etaUuid))
                throw new EtaPreprodException(
                    "eta.preprod_uuid_required",
                    "معرّف مستند ETA مطلوب للاستعلام عن حالته في ما قبل الإنتاج.");
            return await CreateClient()
                .GetDocumentStatusAsync(etaUuid.Trim(), cancellationToken)
                .ConfigureAwait(false);
        }

        private EtaActualClient CreateClient() => new(
            new EtaActualOptions(
                EtaEnvironment.PreProduction,
                _config.ClientId!,
                _config.ClientSecretProvider,
                _config.OnBehalfOfRegistrationNumber,
                AllowProduction: false),
            _httpClientFactory(),
            _store);

        private static void RequirePermission(UserRole? role)
        {
            if (!PermissionService.Can(
                    role, AppPermission.SubmitEtaPreProduction))
                throw new EtaPreprodException(
                    "eta.preprod_permission_denied",
                    PermissionService.DeniedMessage(
                        role, AppPermission.SubmitEtaPreProduction));
        }

        private void RequireReady()
        {
            IReadOnlyList<string> problems =
                _config.ReadinessProblems();
            if (problems.Count > 0)
                throw new EtaPreprodException(
                    "eta.preprod_not_ready",
                    "إرسال ETA لما قبل الإنتاج غير جاهز، فلم يحدث أي اتصال: "
                    + string.Join(" ", problems));
        }

        private static string RequirePayload(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new EtaPreprodException(
                    "eta.preprod_payload_required",
                    "حمولة مستند ETA (JSON غير موقّع) مطلوبة؛ الخدمة لا تخترع بيانات مستند.");
            try
            {
                using JsonDocument document = JsonDocument.Parse(json);
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new EtaPreprodException(
                        "eta.preprod_payload_invalid",
                        "حمولة مستند ETA ليست كائن JSON صالحًا، فلم يُرسَل شيء.");
                string? internalId = null;
                foreach (string name in new[] { "internalID", "internalId" })
                {
                    if (root.TryGetProperty(name, out JsonElement value)
                        && value.ValueKind == JsonValueKind.String)
                        internalId = value.GetString();
                }
                if (string.IsNullOrWhiteSpace(internalId))
                    throw new EtaPreprodException(
                        "eta.preprod_internal_id_required",
                        "حمولة مستند ETA بلا رقم داخلي (internalID)، فلم يُرسَل شيء.");
                if (root.TryGetProperty("signatures", out _))
                    throw new EtaPreprodException(
                        "eta.preprod_payload_already_signed",
                        "الحمولة تحمل توقيعًا أصلًا؛ أرسل JSON غير موقّع ليوقّعه الختم المضبوط هنا، فلم يُرسَل شيء.");
                return internalId;
            }
            catch (JsonException ex)
            {
                throw new EtaPreprodException(
                    "eta.preprod_payload_invalid",
                    "حمولة مستند ETA ليست JSON صالحًا: " + ex.Message);
            }
        }

        /// <summary>
        /// موقّع ختم من مخزن شهادات ويندوز بالبصمة: توكن
        /// يظهر كشهادة CNG بمفتاح خاص. شهادة محاكاة موسومة
        /// أو بلا مفتاح خاص = رفض عربي قبل أي شبكة.
        /// </summary>
        internal static IEtaSigner CreateWindowsCertificateSigner(
            string? thumbprint)
        {
            string wanted = (thumbprint ?? string.Empty)
                .Replace(" ", string.Empty)
                .Replace(":", string.Empty)
                .Trim();
            if (wanted.Length == 0)
                throw new EtaPreprodException(
                    "eta.preprod_certificate_not_configured",
                    "بصمة شهادة الختم غير مضبوطة؛ لا توقيع بلا ختم.");
            foreach (StoreLocation location in new[]
                     {
                         StoreLocation.CurrentUser,
                         StoreLocation.LocalMachine
                     })
            {
                using var store = new X509Store(
                    StoreName.My, location);
                store.Open(OpenFlags.ReadOnly);
                foreach (X509Certificate2 certificate
                         in store.Certificates)
                {
                    if (!string.Equals(
                            certificate.Thumbprint, wanted,
                            StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (certificate.Subject.Contains(
                            "SIMULATION",
                            StringComparison.OrdinalIgnoreCase))
                        throw new EtaPreprodException(
                            "eta.preprod_simulation_certificate_refused",
                            "الشهادة المضبوطة شهادة محاكاة موسومة، فرفض البرنامج التوقيع بها لأي بيئة.");
                    if (!certificate.HasPrivateKey)
                        throw new EtaPreprodException(
                            "eta.preprod_certificate_no_private_key",
                            "شهادة الختم بلا مفتاح خاص متاح؛ وصّل التوكن أو استخدم وسيط HSM.");
                    return new EtaCadesActualSigner(
                        new EtaX509KeySource(certificate));
                }
            }
            throw new EtaPreprodException(
                "eta.preprod_certificate_not_found",
                "شهادة الختم بالبصمة المضبوطة غير موجودة في مخزن شهادات ويندوز؛ وصّل التوكن وتحقق من البصمة.");
        }
    }
}
