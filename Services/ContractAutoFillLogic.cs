using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>نتيجة تعبئة حقل واحد في نموذج عقد.</summary>
    public enum ContractFillOutcome
    {
        /// <summary>كُتبت قيمة المصدر في الحقل.</summary>
        Filled,
        /// <summary>فُرّغ الحقل لأن مصدر الاختيار الجديد فارغ وكانت قيمته معبأة آليًا.</summary>
        Cleared,
        /// <summary>احتُفظ بالقيمة الحالية: معدلة يدويًا أو من عقد قائم، فلا طغيان عليها.</summary>
        KeptManualOrExisting,
        /// <summary>القيمة الحالية مطابقة للمصدر أصلًا — لا تغيير.</summary>
        Unchanged
    }

    /// <summary>
    /// قيمة مرشحة للتعبئة في حقل عقد: مفتاح ثابت، وتسمية عربية
    /// للتنبيهات، وقيمة منسوخة نصيًا من المصدر (لقطة لا ربط حي).
    /// </summary>
    public sealed record ContractFieldFill(string Key, string Label, string Value);

    /// <summary>نتيجة تطبيق تعبئة على حقل: القيمة التي يجب أن يعرضها النموذج.</summary>
    public sealed record ContractFillResult(
        string Key, string Label, string NewValue, ContractFillOutcome Outcome);

    /// <summary>
    /// متتبع تعبئة نموذج عقد واحد (بند 13). حقول العقد لقطة تاريخية
    /// قابلة للتعديل: التعبئة تنسخ القيم ولا تربطها بالمصدر، ولا
    /// تطغى أبدًا على قيمة عدّلها المستخدم يدويًا ولا على بيانات عقد
    /// قائم عند فتحه أو عند تغيير الاختيار بعده.
    ///
    /// القاعدة لكل حقل عند وصول قيمة مصدر جديدة:
    /// - مطابقة للحالية: لا تغيير، وتصبح الحالية هي الأساس الآلي.
    /// - الحالية فارغة ولم يمسحها المستخدم بعد تعبئة آلية: تُعبأ.
    /// - الحالية هي آخر قيمة عبأها النظام ولم تُمس: تُستبدل بقيمة
    ///   الاختيار الجديد (وتُفرَّغ إن كان مصدره فارغًا، حتى لا تبقى
    ///   بيانات عميل/مهندس سابق في لقطة اختيار لاحق).
    /// - غير ذلك (تعديل يدوي، أو مسح يدوي، أو قيمة عقد قائم بُذرت
    ///   بـ <see cref="SeedExisting"/>): تُحفظ كما هي ويُبلَّغ النموذج
    ///   لينبّه المستخدم، ولا تُستبدل إلا بطلب صريح
    ///   (<see cref="ForceApply"/>) بعد تأكيده.
    /// منطق نقي بلا واجهة وبلا قاعدة بيانات — قابل للاختبار مباشرة.
    /// </summary>
    public sealed class ContractAutoFillTracker
    {
        // آخر قيمة كتبها النظام نفسه في كل حقل (الأساس الذي يُقاس عليه التعديل اليدوي)
        private readonly Dictionary<string, string> _autoValues = new();
        // حقول عقد قائم غير فارغة: محمية حتى لو طابقت ما كان سيعبئه النظام
        private readonly HashSet<string> _protectedKeys = new();

        /// <summary>
        /// بذر قيم عقد قائم عند فتحه للتعديل: كل قيمة غير فارغة تصبح
        /// محمية فلا يطغى عليها تغيير العميل/المهندس، والفارغة تبقى
        /// قابلة للتعبئة من اختيار لاحق (لا بيانات فيها لتُفقد).
        /// </summary>
        public void SeedExisting(IEnumerable<KeyValuePair<string, string?>> currentValues)
        {
            foreach (var pair in currentValues)
            {
                _autoValues.Remove(pair.Key);
                if (string.IsNullOrWhiteSpace(pair.Value))
                    _protectedKeys.Remove(pair.Key);
                else
                    _protectedKeys.Add(pair.Key);
            }
        }

        /// <summary>
        /// تسجيل قيمة كتبها النظام خارج مسار الاختيار (افتراضيات
        /// المكتب عند فتح نموذج جديد) كأساس آلي قابل للاستبدال.
        /// </summary>
        public void NoteAutoFilled(string key, string? value)
        {
            _protectedKeys.Remove(key);
            _autoValues[key] = value ?? string.Empty;
        }

        /// <summary>تطبيق تعبئة واحدة بقاعدة عدم الطغيان أعلاه.</summary>
        public ContractFillResult Apply(ContractFieldFill fill, string? currentValue)
        {
            string current = currentValue ?? string.Empty;
            string source = fill.Value ?? string.Empty;
            var outcome = Decide(fill.Key, current, source);
            switch (outcome)
            {
                case ContractFillOutcome.Unchanged:
                    // المطابقة للمصدر تجعل القيمة أساسًا آليًا وتفك الحماية:
                    // هي لقطة هذا الاختيار بعينه، فتتبع اختيارًا لاحقًا مشروع.
                    _protectedKeys.Remove(fill.Key);
                    _autoValues[fill.Key] = source;
                    return new(fill.Key, fill.Label, current, outcome);
                case ContractFillOutcome.Filled:
                case ContractFillOutcome.Cleared:
                    _autoValues[fill.Key] = source;
                    return new(fill.Key, fill.Label, source, outcome);
                default:
                    return new(fill.Key, fill.Label, current, outcome);
            }
        }

        /// <summary>تطبيق مجموعة تعبئات دفعة واحدة (اختيار عميل/مهندس).</summary>
        public IReadOnlyList<ContractFillResult> ApplyAll(
            IEnumerable<ContractFieldFill> fills,
            Func<string, string?> currentOf)
            => fills.Select(f => Apply(f, currentOf(f.Key))).ToList();

        /// <summary>
        /// هل الاستبدال الصريح سيطغى على قيمة محمية/يدوية مختلفة؟
        /// يستخدمه النموذج ليطلب تأكيدًا واحدًا قبل «تحديث من المصدر».
        /// </summary>
        public bool WouldOverwrite(ContractFieldFill fill, string? currentValue)
        {
            string current = currentValue ?? string.Empty;
            string source = fill.Value ?? string.Empty;
            return current != source
                && Decide(fill.Key, current, source)
                    == ContractFillOutcome.KeptManualOrExisting;
        }

        /// <summary>
        /// استبدال صريح بطلب المستخدم (زر التحديث بعد تأكيده):
        /// تُكتب قيمة المصدر وتصبح الأساس الآلي وتزول الحماية.
        /// </summary>
        public ContractFillResult ForceApply(ContractFieldFill fill, string? currentValue)
        {
            string current = currentValue ?? string.Empty;
            string source = fill.Value ?? string.Empty;
            _protectedKeys.Remove(fill.Key);
            _autoValues[fill.Key] = source;
            var outcome = current == source
                ? ContractFillOutcome.Unchanged
                : source.Length == 0
                    ? ContractFillOutcome.Cleared
                    : ContractFillOutcome.Filled;
            return new(fill.Key, fill.Label, source, outcome);
        }

        public IReadOnlyList<ContractFillResult> ForceApplyAll(
            IEnumerable<ContractFieldFill> fills,
            Func<string, string?> currentOf)
            => fills.Select(f => ForceApply(f, currentOf(f.Key))).ToList();

        private ContractFillOutcome Decide(string key, string current, string source)
        {
            if (current == source)
                return ContractFillOutcome.Unchanged;

            bool hasAuto = _autoValues.TryGetValue(key, out string? auto);
            if (_protectedKeys.Contains(key) && current.Length > 0)
                return ContractFillOutcome.KeptManualOrExisting;

            if (current.Length == 0)
            {
                // فارغ بعد تعبئة آلية غير فارغة = مسح يدوي مقصود، لا يُعاد ملؤه
                if (hasAuto && auto!.Length > 0)
                    return ContractFillOutcome.KeptManualOrExisting;
                return ContractFillOutcome.Filled;
            }

            // قيمة كتبها النظام ولم تُمس منذها: تتبع الاختيار الجديد
            if (hasAuto && current == auto)
                return source.Length == 0
                    ? ContractFillOutcome.Cleared
                    : ContractFillOutcome.Filled;

            return ContractFillOutcome.KeptManualOrExisting;
        }
    }

    /// <summary>
    /// بناء قيم التعبئة من العميل/المهندس/إعدادات المكتب الموحدة
    /// لنموذجي عقدي الترخيص والإشراف (بند 13). كل قيمة منسوخة نصيًا
    /// لحظة الاختيار — تعديل بيانات العميل أو المهندس أو الإعدادات
    /// بعدها لا يغيّر لقطة العقد.
    /// </summary>
    public static class ContractAutoFillLogic
    {
        // مفاتيح الحقول المشتركة بين النموذجين
        public const string ClientAddressKey = "ClientAddress";
        public const string PlotNumberKey = "PlotNumber";
        public const string PlotAreaKey = "PlotArea";
        public const string PlotLocationKey = "PlotLocation";
        public const string PlotDistrictKey = "PlotDistrict";
        public const string PlotNeighborhoodKey = "PlotNeighborhood";
        public const string BuildingModelKey = "BuildingModel";
        public const string OfficeNameKey = "OfficeName";
        public const string OfficeAddressKey = "OfficeAddress";
        public const string OfficePhoneKey = "OfficePhone";
        public const string EngineerNameKey = "EngineerName";
        public const string EngineerPhoneKey = "EngineerPhone";
        public const string EngineerTaxIdKey = "EngineerTaxId";
        public const string EngineerLicenseNumberKey = "EngineerLicenseNumber";
        public const string EngineerOfficeAddressKey = "EngineerOfficeAddress";

        /// <summary>
        /// تعبئات العميل: كتلة بياناته كما ستطبع، وبيانات قطعته.
        /// «الحي» يأخذ DistrictNumber و«المجاورة» NeighborhoodNumber
        /// بنفس معنى خانتي شاشة إدخال العميل (حي 33 / مجاورة 1).
        /// نموذج البناء يستهلكه عقد الإشراف وحده؛ نموذج الترخيص يتجاهل
        /// المفاتيح التي لا حقل لها عنده.
        /// </summary>
        public static IReadOnlyList<ContractFieldFill> ClientFills(Client client)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            return new[]
            {
                new ContractFieldFill(ClientAddressKey, "بيانات العميل",
                    ClientAddressBlock(client)),
                new ContractFieldFill(PlotNumberKey, "رقم القطعة",
                    Clean(client.PieceNumber)),
                new ContractFieldFill(PlotAreaKey, "المساحة",
                    FormatArea(client.LandArea)),
                new ContractFieldFill(PlotLocationKey, "الموقع",
                    PlotLocation(client)),
                new ContractFieldFill(PlotDistrictKey, "الحي",
                    Clean(client.DistrictNumber)),
                new ContractFieldFill(PlotNeighborhoodKey, "المجاورة",
                    Clean(client.NeighborhoodNumber)),
                new ContractFieldFill(BuildingModelKey, "نموذج البناء",
                    BuildingModelDescription(client)),
            };
        }

        /// <summary>
        /// تعبئات المهندس. رقم القيد في عقد الترخيص هو السجل الهندسي
        /// وفي عقد الإشراف القيد النقابي، كما كان كل نموذج يقرأه.
        /// الفراغ يبقى فراغًا — لا «غير محدد» مخترعة في لقطة العقد.
        /// </summary>
        public static IReadOnlyList<ContractFieldFill> EngineerFills(
            Engineer engineer, bool useEngineeringRegistry)
        {
            if (engineer == null) throw new ArgumentNullException(nameof(engineer));
            return new[]
            {
                new ContractFieldFill(EngineerNameKey, "اسم المهندس",
                    Clean(engineer.Name)),
                new ContractFieldFill(EngineerPhoneKey, "تليفون المهندس",
                    Clean(engineer.PhoneNumber)),
                new ContractFieldFill(EngineerTaxIdKey, "البطاقة الضريبية للمهندس",
                    Clean(engineer.TaxCardNumber)),
                new ContractFieldFill(EngineerLicenseNumberKey,
                    useEngineeringRegistry ? "رقم القيد الهندسي" : "رقم القيد بالنقابة",
                    Clean(useEngineeringRegistry
                        ? engineer.EngineeringRegistry
                        : engineer.SyndicateRegistration)),
                new ContractFieldFill(EngineerOfficeAddressKey, "عنوان مكتب المهندس",
                    Clean(engineer.OfficeAddress)),
            };
        }

        /// <summary>
        /// تعبئات فارغة بمفاتيح/تسميات العميل نفسها: إلغاء اختيار
        /// العميل يمررها على المتتبع فيمسح ما عبّأه النظام وحده،
        /// ويبقي ما عدّله المستخدم يدويًا أو ما بُذر من عقد قائم.
        /// </summary>
        public static IReadOnlyList<ContractFieldFill> EmptyClientFills() =>
            ClientFills(new Client())
                .Select(f => f with { Value = string.Empty }).ToList();

        /// <summary>مثل <see cref="EmptyClientFills"/> لخانات المهندس عند إلغاء اختياره.</summary>
        public static IReadOnlyList<ContractFieldFill> EmptyEngineerFills(
            bool useEngineeringRegistry) =>
            EngineerFills(new Engineer(), useEngineeringRegistry)
                .Select(f => f with { Value = string.Empty }).ToList();

        /// <summary>
        /// مدة عقد الترخيص من خانة النموذج: المكتوب يُتحقق منه،
        /// والفارغ عند تعديل عقد قائم يبقي مدته المحفوظة كما هي
        /// (لا 30 صامتة تطغى على مدة قائمة)، وفارغ بلا مدة قائمة
        /// خطأ يطلب الإدخال. الافتراضي 30 لعقد جديد فقط.
        /// يعيد رسالة خطأ عربية أو null ويضع المدة في الناتج.
        /// </summary>
        public static string? ResolveLicenseDurationDays(
            string? text, int existingDays, bool isEditing, out int durationDays)
        {
            durationDays = 0;
            if (!string.IsNullOrWhiteSpace(text))
            {
                if (!int.TryParse(text.Trim(), out int parsed) || parsed <= 0)
                    return "المدة المتوقعة يجب أن تكون عدد أيام صحيحًا أكبر من صفر.";
                durationDays = parsed;
                return null;
            }
            if (!isEditing)
            {
                durationDays = 30;
                return null;
            }
            if (existingDays > 0)
            {
                durationDays = existingDays;
                return null;
            }
            return "المدة المتوقعة فارغة ولا مدة محفوظة لهذا العقد — " +
                   "اكتب عدد أيام المدة قبل الحفظ.";
        }

        /// <summary>
        /// هل يُكتب النص الافتراضي (التزامات/شروط) في خانة؟ فقط إن
        /// كانت فارغة — زر «النص الافتراضي» لا يمسح ما عدّله
        /// المستخدم يدويًا أبدًا.
        /// </summary>
        public static bool ShouldFillDefaultText(string? currentText) =>
            string.IsNullOrWhiteSpace(currentText);

        /// <summary>
        /// افتراضيات المكتب من الإعدادات الموحدة (CompanyName/
        /// CompanyAddress/CompanyPhone في الملف المعتمد). القيم
        /// المؤقتة المزروعة في الإعدادات نفسها لا تُنسخ لعقد أبدًا.
        /// </summary>
        public static IReadOnlyList<ContractFieldFill> OfficeFills(AppSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return new[]
            {
                new ContractFieldFill(OfficeNameKey, "اسم المكتب",
                    CleanOfficeValue(settings.CompanyName)),
                new ContractFieldFill(OfficeAddressKey, "عنوان المكتب",
                    CleanOfficeValue(settings.CompanyAddress)),
                new ContractFieldFill(OfficePhoneKey, "تليفون المكتب",
                    CleanOfficeValue(settings.CompanyPhone)),
            };
        }

        // قيم مؤقتة معروفة في AppSettings/SettingsManager/CompanyInfoService:
        // حضورها يعني أن المستخدم لم يعبئ إعدادات المكتب بعد.
        private static readonly string[] OfficePlaceholders =
        {
            "nombre del taller predeterminado",
            "Default Address",
            "اسم المكتب الافتراضي",
        };

        /// <summary>تنظيف قيمة مكتب من الإعدادات: قصّ، والمؤقتة تصبح فارغة.</summary>
        public static string CleanOfficeValue(string? value)
        {
            string cleaned = Clean(value);
            return OfficePlaceholders.Any(p =>
                    string.Equals(p, cleaned, StringComparison.OrdinalIgnoreCase))
                ? string.Empty
                : cleaned;
        }

        /// <summary>
        /// كتلة بيانات العميل كما ستطبع في العقد: الأسطر ذات القيمة
        /// فقط، بلا تسميات فارغة تلوث اللقطة.
        /// </summary>
        public static string ClientAddressBlock(Client client)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            var lines = new List<string>();
            void Add(string label, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    lines.Add($"{label}: {value.Trim()}");
            }

            Add("الاسم", client.OwnerName);
            Add("العنوان", client.Address);
            Add("المدينة", client.CityAndGovernorate);
            Add("رقم الهاتف", client.PhoneNumber);
            Add("رقم البطاقة", client.IDCardNumber);
            Add("رقم القطعة", client.PieceNumber);
            Add("الحي", client.DistrictNumber);
            Add("المجاورة", client.NeighborhoodNumber);
            return string.Join("\n", lines);
        }

        /// <summary>
        /// موقع القطعة: مدينة القطعة ومحافظتها إن وُجدتا، وإلا مدينة
        /// العميل ومحافظته كما كان النموذجان يعبئان.
        /// </summary>
        public static string PlotLocation(Client client)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            string city = Clean(client.PieceCity);
            string governorate = Clean(client.PieceGovernorate);
            if (city.Length > 0)
            {
                return governorate.Length > 0
                    && !string.Equals(city, governorate, StringComparison.Ordinal)
                    ? $"{city}، {governorate}"
                    : city;
            }
            return Clean(client.CityAndGovernorate);
        }

        /// <summary>مساحة الأرض نصًا بلا أصفار زائدة؛ الصفر/الغياب فراغ.</summary>
        public static string FormatArea(decimal? area)
            => area is > 0
                ? area.Value.ToString("0.##", CultureInfo.InvariantCulture)
                : string.Empty;

        /// <summary>
        /// وصف نموذج البناء من مكونات عمارة العميل (نص عقد الإشراف
        /// القائم نفسه، نُقل هنا ليُختبر ويُعبأ بقاعدة عدم الطغيان).
        /// </summary>
        public static string BuildingModelDescription(Client client)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            var parts = new List<string>();
            if (client.BasementCount.GetValueOrDefault() > 0)
                parts.Add(client.BasementCount == 1
                    ? "البدروم السفلي"
                    : $"{client.BasementCount} أدوار بدروم");
            if (client.GroundFloor > 0)
                parts.Add("الدور الأرضي");
            if (client.RepeatedFloors.GetValueOrDefault() > 0)
                parts.Add($"{client.RepeatedFloors} أدوار متكررة");
            if (client.HasMezzanineFloor)
                parts.Add("دور ميزانين");
            if (client.RoofRooms.GetValueOrDefault() > 0)
                parts.Add("غرف السطح");
            if (client.HasWaterTank)
                parts.Add("خزان مياه");
            return string.Join(" و ", parts);
        }

        /// <summary>
        /// هل توجد دفعة مقدمة؟ مبلغ موجب يكفي وحده؛ والنص الحر
        /// «لا»/«no» نفي صريح لا يُحسب وجودًا كما كان أي نص غير
        /// فارغ يُحسب. غير ذلك: أي نص موجب («نعم») وجود.
        /// </summary>
        public static bool ParseHasDownPayment(string? text, decimal amount)
        {
            if (amount > 0)
                return true;
            string cleaned = Clean(text);
            if (cleaned.Length == 0)
                return false;
            return !cleaned.Equals("لا", StringComparison.Ordinal)
                && !cleaned.Equals("no", StringComparison.OrdinalIgnoreCase)
                && !cleaned.Equals("false", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// قراءة لقطة اسم المهندس وعنوان مكتبه من EngineerDetails كما
        /// حفظها نموذج الترخيص («الاسم: …» / «عنوان المكتب: …»)، حتى
        /// يفتح العقد القائم بلقطته لا باسم المهندس الحالي الحي.
        /// غياب سطر يعيد فراغًا في موضعه ليقع النموذج لبيانات المهندس.
        /// </summary>
        public static (string Name, string OfficeAddress) ParseEngineerDetails(
            string? details)
        {
            string name = string.Empty, officeAddress = string.Empty;
            foreach (string line in (details ?? string.Empty)
                         .Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("الاسم:", StringComparison.Ordinal))
                    name = trimmed.Substring("الاسم:".Length).Trim();
                else if (trimmed.StartsWith("عنوان المكتب:", StringComparison.Ordinal))
                    officeAddress = trimmed.Substring("عنوان المكتب:".Length).Trim();
            }
            return (name, officeAddress);
        }

        private static string Clean(string? value) => value?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// حفظ قيم أتعاب عقد الإشراف عند تبديل نوعها في النموذج:
    /// التبديل بين «نسبة مئوية» و«مبلغ ثابت/خدمة» يعطّل خانات
    /// النوع الآخر، لكنه لا يمسح ما كتبه المستخدم — عند الرجوع
    /// لنوعه تعود قيمه كما تركها. نص التوضيح الذي يظهر مكان
    /// المبلغ في وضع النسبة ليس قيمة ولا يُحفظ أبدًا.
    /// منطق نقي بلا واجهة — النموذج يمرر نصوص خاناته ويعرض الناتج.
    /// </summary>
    public sealed class SupervisionFeesTypeStash
    {
        /// <summary>نص مكان المبلغ في وضع النسبة (توضيح لا قيمة).</summary>
        public const string PercentageTotalFeesPlaceholder =
            "يحدد المبلغ حسب أساس النسبة المتفق عليه";

        private string _percentage = string.Empty;
        private string _feeBasis = string.Empty;
        private string _totalFees = string.Empty;

        /// <summary>
        /// التقاط قيم وضع النسبة عند مغادرته لنوع آخر — خانات
        /// النوع الآخر فارغة/معطلة حينها فلا تُلتقط حتى لا تطغى
        /// على قيمها المحفوظة.
        /// </summary>
        public void CapturePercentage(string? percentage, string? feeBasis)
        {
            _percentage = percentage ?? string.Empty;
            _feeBasis = feeBasis ?? string.Empty;
        }

        /// <summary>
        /// التقاط مبلغ وضع المبلغ الثابت عند مغادرته؛ نص التوضيح
        /// ليس مبلغًا فلا يطغى على مبلغ محفوظ أبدًا.
        /// </summary>
        public void CaptureTotalFees(string? totalFees)
        {
            if (!string.Equals((totalFees ?? string.Empty).Trim(),
                    PercentageTotalFeesPlaceholder, StringComparison.Ordinal))
                _totalFees = totalFees ?? string.Empty;
        }

        /// <summary>قيم وضع النسبة كما تركها المستخدم (نسبة + أساس).</summary>
        public (string Percentage, string FeeBasis) PercentageValues =>
            (_percentage, _feeBasis);

        /// <summary>مبلغ وضع المبلغ الثابت/الخدمة كما تركه المستخدم.</summary>
        public string TotalFeesValue => _totalFees;
    }
}
