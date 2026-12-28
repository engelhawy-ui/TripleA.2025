
namespace SimpleAccountingAppNew.Services.Plan4.Foundations
{
    /// <summary>من أين جاءت هوية شركة الأسس المفككة.</summary>
    public enum FoundationCompanySource
    {
        /// <summary>الشركة الحالية المسجلة في سجل الشركات.</summary>
        RegisteredCurrent,

        /// <summary>لا شركات مسجلة: هوية الإعدادات الحالية كما كانت.</summary>
        SettingsFallbackNoCompanies,

        /// <summary>
        /// شركات مسجلة بلا حالية (يتيمة): لا اختيار اعتباطي
        /// لواحدة منها، والهوية من الإعدادات حتى يختار
        /// المستخدم الحالية صراحة من صفحة الشركات.
        /// </summary>
        SettingsFallbackOrphansWithoutCurrent
    }

    /// <summary>
    /// حصيلة ربط الأسس المفككة بالشركة الحالية: السياق
    /// الجاهز لمحرك التقارير/الأنشطة، ومصدر هويته،
    /// والشركات المسجلة غير الحالية بأسمائها حتى لا تبقى
    /// يتيمة صامتة، وملحوظة عربية صريحة للحالة.
    /// </summary>
    public sealed record FoundationResolution(
        FoundationContext Context,
        FoundationCompanySource Source,
        IReadOnlyList<string> NonCurrentCompanyNames,
        string NoteAr);

    /// <summary>
    /// خطة 4 — مهمة 40 (الربط الفعلي): الأسس المفككة
    /// (شركة/مهني/إعدادات عرض) تُبنى من الشركة الحالية
    /// المسجلة وإعدادات البرنامج الحية، لا من معرّف ثابت
    /// واسم إعدادات وحدهما كما كان CurrentFoundation.
    ///
    /// حسم الشركات اليتيمة بلا كسر:
    /// - حالية مسجلة: هويتها (معرّفها الثابت واسم مكتبها
    ///   وشعارها وتواصلها) هي الأساس، وأي حقل فارغ فيها
    ///   يكمله إعداد حي مقابل لا قيمة مخترعة، وبقية
    ///   الشركات تُسمّى غير حالية في الحصيلة.
    /// - شركات بلا حالية: لا تُعتمد واحدة صامتًا ولا يُكتب
    ///   سجل ولا تُنقل ملفات؛ الهوية من الإعدادات كما قبل
    ///   الربط حرفيًا، واليتائم مسمّاة وملحوظتها تطلب
    ///   الاختيار الصريح من صفحة الشركات (مسارها في
    ///   الإعدادات)، وتسجيل المكتب الحالي شركة أولى باقٍ
    ///   عند فتح تلك الصفحة كما هو.
    /// - لا شركات: نفس بديل الإعدادات بلا أي أثر جانبي.
    /// - سجل تالف: الأسس لا تكسر الرئيسية/التقارير التي
    ///   لم تكن تقرأه؛ ترجع لبديل الإعدادات بملحوظة،
    ///   وصفحة الشركات تبقى فشلًا مغلقًا ظاهرًا كما هي.
    /// إعدادات العرض والهوية المهنية (إكمال مهمة 40):
    /// حقول Foundation*/Professional* المحفوظة فعليًا في
    /// AppSettings ولقطة كل شركة في السجل (تُلتقط/تُطبَّق
    /// عند التبديل)؛ الفاسدة منها لا تكسر الأسس بل ترجع
    /// للافتراضيات المعلنة بملحوظة صريحة، والمهنية لا
    /// تُشتق من اسم دخول أبدًا — مصدرها الحقول المحفوظة
    /// أو وسيط صريح، وغيابها null. عنوان «Default
    /// Address» الافتراضي القديم عنصر نائب لا عنوان
    /// حقيقي فلا يتسرب إلى سياق الشركة أو العقود.
    /// </summary>
    public static class CurrentFoundationService
    {
        /// <summary>معرّف هوية الإعدادات عند غياب شركة مسجلة حالية.</summary>
        public const string SettingsFallbackCompanyId = "local-office";

        /// <summary>
        /// بناء نقي قابل للاختبار بلا ملفات: شركات وحالية
        /// وإعدادات معطاة صراحة.
        /// </summary>
        public static FoundationResolution Resolve(
            IReadOnlyList<CompanyProfile>? companies,
            string? currentCompanyName,
            AppSettings? settings,
            string? professionalName = null)
        {
            var registered = (companies
                    ?? Array.Empty<CompanyProfile>())
                .Where(c => c is not null
                    && !string.IsNullOrWhiteSpace(c.Name))
                .ToList();
            var current = string.IsNullOrWhiteSpace(
                    currentCompanyName)
                ? null
                : registered.FirstOrDefault(c => string.Equals(
                    c.Name.Trim(), currentCompanyName.Trim(),
                    StringComparison.OrdinalIgnoreCase));
            var nonCurrent = registered
                .Where(c => current is null
                    || !string.Equals(c.Name, current.Name,
                        StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Name.Trim())
                .ToArray();

            CompanyContext company;
            FoundationCompanySource source;
            string note;
            if (current is not null)
            {
                source = FoundationCompanySource.RegisteredCurrent;
                company = new CompanyContext(
                    First(current.Id, SettingsFallbackCompanyId),
                    First(current.EffectiveOfficeName,
                        settings?.CompanyName, "المكتب"),
                    logoPath: FirstOrNull(current.LogoPath,
                        settings?.LogoPath, settings?.CompanyLogo),
                    whatsApp: FirstOrNull(current.OfficeWhatsApp,
                        settings?.OfficeWhatsApp),
                    website: FirstOrNull(current.OfficeWebsite,
                        settings?.OfficeWebsite),
                    address: RealAddress(current.CompanyAddress,
                        settings?.CompanyAddress),
                    phone: FirstOrNull(current.CompanyPhone,
                        settings?.CompanyPhone),
                    email: FirstOrNull(current.CompanyEmail,
                        settings?.CompanyEmail));
                note = nonCurrent.Length == 0
                    ? "الأسس من الشركة الحالية المسجلة «"
                      + current.Name.Trim() + "»."
                    : "الأسس من الشركة الحالية المسجلة «"
                      + current.Name.Trim() + "»؛ وبقية الشركات "
                      + "المسجلة غير حالية: "
                      + string.Join("، ", nonCurrent) + ".";
            }
            else
            {
                source = registered.Count == 0
                    ? FoundationCompanySource
                        .SettingsFallbackNoCompanies
                    : FoundationCompanySource
                        .SettingsFallbackOrphansWithoutCurrent;
                company = new CompanyContext(
                    SettingsFallbackCompanyId,
                    First(settings?.CompanyName, "المكتب"),
                    logoPath: FirstOrNull(settings?.LogoPath,
                        settings?.CompanyLogo),
                    whatsApp: FirstOrNull(
                        settings?.OfficeWhatsApp),
                    website: FirstOrNull(settings?.OfficeWebsite),
                    address: RealAddress(
                        settings?.CompanyAddress),
                    phone: FirstOrNull(settings?.CompanyPhone),
                    email: FirstOrNull(settings?.CompanyEmail));
                note = registered.Count == 0
                    ? "لا شركة مسجلة بعد؛ الأسس من إعدادات "
                      + "المكتب الحالية، وتسجيلها شركة أولى من "
                      + "صفحة الشركات في الإعدادات."
                    : "شركات مسجلة بلا شركة حالية ("
                      + string.Join("، ", nonCurrent)
                      + ")؛ لم تُعتمد واحدة صامتًا، والأسس من "
                      + "إعدادات المكتب حتى تختار الحالية صراحة "
                      + "من صفحة الشركات في الإعدادات.";
            }

            // الهوية المهنية: وسيط صريح أولًا، وإلا الحقول
            // المحفوظة للشركة الحالية (لقطتها في السجل إن
            // وُجدت حالية، وإلا الإعدادات الحية) — لا اسم
            // دخول ولا اختراع عند الفراغ.
            // الإعدادات الحية هي لقطة الشركة الحالية
            // المطبقة، فتتقدم على لقطة سجلها (التي تُحدَّث
            // عند الخروج منها) حتى لا يطغى قديم على حفظ
            // حديث من صفحة الشركات.
            string? savedName = FirstOrNull(
                settings?.ProfessionalName,
                current?.ProfessionalName);
            string? savedTitle = FirstOrNull(
                settings?.ProfessionalTitle,
                current?.ProfessionalTitle);
            string? savedRef = FirstOrNull(
                settings?.ProfessionalRegistrationRef,
                current?.ProfessionalRegistrationRef);
            var professional =
                !string.IsNullOrWhiteSpace(professionalName)
                    ? new ProfessionalIdentity(
                        professionalName.Trim(),
                        savedTitle, savedRef)
                    : savedName is null
                        ? null
                        : new ProfessionalIdentity(
                            savedName, savedTitle, savedRef);

            // إعدادات العرض المحفوظة للشركة الحالية/الإعدادات
            // الحية؛ فاسدة = افتراضيات معلنة + ملحوظة، لا كسر.
            SettingsContext display;
            try
            {
                display = new SettingsContext(
                    First(settings?.FoundationCurrency,
                        current?.FoundationCurrency, "EGP"),
                    First(settings?.FoundationLocale,
                        current?.FoundationLocale, "ar-EG"),
                    settings?.FoundationDecimalPlaces
                        ?? current?.FoundationDecimalPlaces
                        ?? 2,
                    First(settings?.FoundationDateFormat,
                        current?.FoundationDateFormat,
                        "yyyy-MM-dd"));
            }
            catch (ArgumentException ex)
            {
                display = SettingsContext.Default;
                note += " إعدادات عرض الأسس المحفوظة غير صالحة ("
                    + ex.Message
                    + ") فاستُخدمت الافتراضيات المعلنة؛ صحّحها "
                    + "من قسم الأسس في صفحة الشركات.";
            }
            return new FoundationResolution(
                new FoundationContext(
                    company, professional, display),
                source, nonCurrent, note);
        }

        /// <summary>
        /// أسس العملية الحالية: سجل الشركات قراءة فقط
        /// (لا تسجيل ولا كتابة) فوق الإعدادات الحية.
        /// </summary>
        public static FoundationResolution Current()
        {
            var settings = SettingsManager.CurrentSettings;
            try
            {
                var registry = new CompanyProfileRegistry();
                return Resolve(registry.List(),
                    registry.CurrentCompanyName, settings);
            }
            catch (Exception ex)
            {
                var fallback = Resolve(null, null, settings);
                return fallback with
                {
                    NoteAr = "تعذرت قراءة سجل الشركات ("
                        + ex.GetType().Name
                        + ")؛ الأسس من إعدادات المكتب، وصفحة "
                        + "الشركات تعلن فشل السجل صراحة."
                };
            }
        }

        /// <summary>أول عنوان حقيقي؛ العنصر النائب القديم
        /// «Default Address» ليس عنوانًا فلا يمر.</summary>
        private static string? RealAddress(
            params string?[] values) =>
            values.FirstOrDefault(v =>
                !string.IsNullOrWhiteSpace(v)
                && !string.Equals(v.Trim(), "Default Address",
                    StringComparison.OrdinalIgnoreCase))?.Trim();

        private static string First(params string?[] values) =>
            FirstOrNull(values) ?? string.Empty;

        private static string? FirstOrNull(
            params string?[] values) =>
            values.FirstOrDefault(
                v => !string.IsNullOrWhiteSpace(v))?.Trim();
    }
}
