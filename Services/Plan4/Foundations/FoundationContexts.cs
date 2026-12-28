using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.Plan4.Foundations
{
    /// <summary>
    /// خطة 4 — مهمة 40 (تفكيك الأسس): هوية الشركة/المكتب وحدها،
    /// منفصلة عن الهوية المهنية وعن إعدادات العرض. قبل هذا كانت
    /// ترويسة التقرير (ReportHeader) تخلط اسم المكتب وشعاره
    /// ووسائل تواصله بعنوان التقرير نفسه، فلا يعرف المستهلك أي
    /// حقل يخص الشركة وأيها يخص المستند. هنا الشركة كائن واحد
    /// صريح، والترويسة تُشتق منه عند الحاجة فقط.
    /// لا قراءة إعدادات ولا قاعدة بيانات: المستدعي يمرر القيم
    /// من مصدرها القائم (CompanyInfoService/SettingsManager).
    /// </summary>
    public sealed record CompanyContext
    {
        public CompanyContext(string id, string name,
            string? logoPath = null, string? whatsApp = null,
            string? website = null, string? address = null,
            string? phone = null, string? email = null)
        {
            Id = FoundationText.Require(id, nameof(id));
            Name = FoundationText.Require(name, nameof(name));
            LogoPath = FoundationText.Optional(logoPath);
            WhatsApp = FoundationText.Optional(whatsApp);
            Website = FoundationText.Optional(website);
            Address = FoundationText.Optional(address);
            Phone = FoundationText.Optional(phone);
            Email = FoundationText.Optional(email);
        }

        /// <summary>معرّف ثابت للشركة داخل البرنامج (لا اسم العرض).</summary>
        public string Id { get; }
        public string Name { get; }
        public string? LogoPath { get; }
        public string? WhatsApp { get; }
        public string? Website { get; }
        /// <summary>عنوان/هاتف/بريد المكتب كما هو مسجل؛
        /// الفراغ null ولا يُخترع (مهمة 40).</summary>
        public string? Address { get; }
        public string? Phone { get; }
        public string? Email { get; }
    }

    /// <summary>
    /// الهوية المهنية للمسؤول (المهندس) وحدها: اسم وصفة ومرجع
    /// قيد اختياري كما هو مسجل، بلا اختراع أي قيمة غائبة.
    /// </summary>
    public sealed record ProfessionalIdentity
    {
        public ProfessionalIdentity(string displayName,
            string? title = null, string? registrationRef = null)
        {
            DisplayName = FoundationText.Require(
                displayName, nameof(displayName));
            Title = FoundationText.Optional(title);
            RegistrationRef = FoundationText.Optional(registrationRef);
        }

        public string DisplayName { get; }
        public string? Title { get; }
        public string? RegistrationRef { get; }

        /// <summary>سطر توقيع واحد بالحاضر فقط.</summary>
        public string SignatureLine
        {
            get
            {
                var line = DisplayName;
                if (Title != null) line += " — " + Title;
                if (RegistrationRef != null)
                    line += " (" + RegistrationRef + ")";
                return line;
            }
        }
    }

    /// <summary>
    /// إعدادات العرض والحساب وحدها (عملة/لغة/خانات/صيغة تاريخ)،
    /// منفصلة عن بيانات الشركة والمهندس حتى لا تتسرب إعدادات
    /// جهاز واحد إلى تعريف مقياس أو سجل نشاط.
    /// </summary>
    public sealed record SettingsContext
    {
        public SettingsContext(string currency = "EGP",
            string locale = "ar-EG", int decimalPlaces = 2,
            string dateFormat = "yyyy-MM-dd")
        {
            var code = FoundationText.Require(currency, nameof(currency))
                .ToUpperInvariant();
            if (code.Length != 3)
                throw new ArgumentException(
                    "رمز العملة ثلاث حروف (مثل EGP).", nameof(currency));
            foreach (var c in code)
                if (c < 'A' || c > 'Z')
                    throw new ArgumentException(
                        "رمز العملة حروف لاتينية فقط.", nameof(currency));
            if (decimalPlaces < 0 || decimalPlaces > 4)
                throw new ArgumentOutOfRangeException(
                    nameof(decimalPlaces), decimalPlaces,
                    "الخانات العشرية بين صفر و4.");
            Currency = code;
            Locale = FoundationText.Require(locale, nameof(locale));
            DecimalPlaces = decimalPlaces;
            DateFormat = FoundationText.Require(
                dateFormat, nameof(dateFormat));
        }

        public string Currency { get; }
        public string Locale { get; }
        public int DecimalPlaces { get; }
        public string DateFormat { get; }

        public static readonly SettingsContext Default = new();
    }

    /// <summary>
    /// تركيب الأسس الثلاثة المفككة في سياق واحد يمرره المستدعي
    /// لمحرك التقارير وسجل الأنشطة، بدل تمرير سلاسل متفرقة أو
    /// قراءة إعدادات عالمية داخل كل خدمة.
    /// </summary>
    public sealed record FoundationContext
    {
        public FoundationContext(CompanyContext company,
            ProfessionalIdentity? professional = null,
            SettingsContext? settings = null)
        {
            Company = company
                ?? throw new ArgumentNullException(nameof(company));
            Professional = professional;
            Settings = settings ?? SettingsContext.Default;
        }

        public CompanyContext Company { get; }
        public ProfessionalIdentity? Professional { get; }
        public SettingsContext Settings { get; }

        /// <summary>
        /// اشتقاق ترويسة التقرير القائمة من الأسس المفككة:
        /// حقول الشركة من CompanyContext وحده، وعنوان المستند
        /// ووقت إصداره من المستدعي — لا خلط بين الطبقتين.
        /// </summary>
        public ReportHeader ToReportHeader(string title,
            string reportType, DateTime issuedAt,
            string? userName = null, string? periodText = null)
        {
            return new ReportHeader
            {
                OfficeName = Company.Name,
                LogoPath = Company.LogoPath,
                OfficeWhatsApp = Company.WhatsApp,
                OfficeWebsite = Company.Website,
                ReportType = FoundationText.Require(
                    reportType, nameof(reportType)),
                Title = FoundationText.Require(title, nameof(title)),
                PeriodText = FoundationText.Optional(periodText),
                IssuedAt = issuedAt,
                UserName = FoundationText.Optional(userName)
                    ?? Professional?.DisplayName
            };
        }
    }

    internal static class FoundationText
    {
        public static string Require(string? value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(
                    "قيمة مطلوبة لا يجوز أن تكون فارغة.", paramName);
            return value.Trim();
        }

        public static string? Optional(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
