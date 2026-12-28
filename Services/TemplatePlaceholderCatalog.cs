using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>حقل واحد متاح للربط في «عناصر القوالب»: مفتاح ثابت لا يتغير، واسم عربي للعرض.</summary>
    public sealed record TemplateFieldDefinition(
        string Key, string DisplayName, string Category, string Description);

    /// <summary>
    /// كتالوج حقول قوالب ملفات العميل (v02.17.00): المفاتيح ثابتة في
    /// الكود ومنطق حساب القيم في
    /// <see cref="ClientTemplateFiles.BuildFieldValues"/>، وقاعدة
    /// البيانات تحفظ ربط «النص في القالب ← المفتاح» فقط
    /// (<see cref="TemplatePlaceholderMapping"/>) فيديره المستخدم من
    /// صفحة «عناصر القوالب» دون لمس الكود.
    ///
    /// أمان: لا يوجد في الكتالوج أي سر — كلمة سر بوابة العميل
    /// (UrbanPassword) وبيانات دخولها وأي مفتاح أو كلمة سر خارج
    /// الكتالوج قصدًا، فلا يمكن ربط أي عنصر قالب بها أبدًا.
    /// </summary>
    public static class TemplatePlaceholderCatalog
    {
        /// <summary>مفتاح نوع «نص ثابت»: القيمة من ConstantValue حرفيًا لا من حقل.</summary>
        public const string ConstantFieldKey = "constant";

        // ---------- كتالوج الحقول (ترتيب العرض: فئة ثم تسلسل منطقي) ----------

        public static IReadOnlyList<TemplateFieldDefinition> Fields { get; } = new[]
        {
            // العميل
            new TemplateFieldDefinition("client.ownerName", "اسم المالك", "العميل", "اسم مالك القطعة كما هو مسجل في بيانات العميل."),
            new TemplateFieldDefinition("client.code", "كود العميل", "العميل", "كود العميل الداخلي في البرنامج (مثل C-15)."),
            new TemplateFieldDefinition("client.agentName", "اسم الوكيل", "العميل", "اسم وكيل المالك إن سُجل في بيانات العميل."),
            new TemplateFieldDefinition("client.profession", "مهنة المالك", "العميل", "مهنة المالك كما هي مسجلة في بيانات العميل."),
            new TemplateFieldDefinition("client.idCardNumber", "رقم بطاقة المالك", "العميل", "الرقم القومي لبطاقة المالك."),
            new TemplateFieldDefinition("client.address", "عنوان المالك", "العميل", "عنوان سكن المالك."),
            new TemplateFieldDefinition("client.cityAndGovernorate", "المدينة والمحافظة للمالك", "العميل", "مدينة ومحافظة سكن المالك."),
            new TemplateFieldDefinition("client.phoneNumber", "رقم هاتف المالك", "العميل", "رقم هاتف المالك."),

            // المهندس
            new TemplateFieldDefinition("engineer.name", "اسم المهندس", "المهندس", "اسم المهندس المرتبط بالعميل."),
            new TemplateFieldDefinition("engineer.idCardNumber", "رقم بطاقة المهندس", "المهندس", "الرقم القومي لبطاقة المهندس."),
            new TemplateFieldDefinition("engineer.address", "عنوان المهندس", "المهندس", "عنوان سكن المهندس."),
            new TemplateFieldDefinition("engineer.cityAndGovernorate", "المدينة والمحافظة للمهندس", "المهندس", "مدينة ومحافظة سكن المهندس."),
            new TemplateFieldDefinition("engineer.syndicateRegistration", "رقم قيد المهندس بالنقابة", "المهندس", "رقم القيد النقابي للمهندس."),
            new TemplateFieldDefinition("engineer.engineeringRegistry", "رقم السجل الهندسي للمهندس", "المهندس", "رقم السجل الهندسي للمهندس."),
            new TemplateFieldDefinition("engineer.phoneNumber", "رقم هاتف المهندس", "المهندس", "رقم هاتف المهندس."),
            new TemplateFieldDefinition("engineer.email", "بريد المهندس الإلكتروني", "المهندس", "البريد الإلكتروني المسجل للمهندس."),
            new TemplateFieldDefinition("engineer.taxCardNumber", "البطاقة الضريبية للمهندس", "المهندس", "رقم البطاقة الضريبية للمهندس."),
            new TemplateFieldDefinition("engineer.officeAddress", "عنوان مكتب المهندس", "المهندس", "عنوان المكتب الهندسي المسجل للمهندس نفسه."),

            // قطعة الأرض
            new TemplateFieldDefinition("land.address", "عنوان قطعة الأرض كاملًا", "قطعة الأرض", "قطعة ومجاورة وحي ومدينة ومحافظة في نص واحد."),
            new TemplateFieldDefinition("land.pieceNumber", "رقم القطعة", "قطعة الأرض", "رقم قطعة الأرض."),
            new TemplateFieldDefinition("land.neighborhoodNumber", "رقم المجاورة", "قطعة الأرض", "رقم المجاورة."),
            new TemplateFieldDefinition("land.districtNumber", "رقم الحي", "قطعة الأرض", "رقم الحي."),
            new TemplateFieldDefinition("land.city", "مدينة القطعة", "قطعة الأرض", "مدينة قطعة الأرض."),
            new TemplateFieldDefinition("land.governorate", "محافظة القطعة", "قطعة الأرض", "محافظة قطعة الأرض."),
            new TemplateFieldDefinition("land.areaComputed", "مساحة الأرض (الطول × العرض)", "قطعة الأرض", "مساحة محسوبة من الطول × العرض المخزنين، مع وحدة م2."),
            new TemplateFieldDefinition("land.storedArea", "مساحة الأرض المخزنة", "قطعة الأرض", "المساحة كما هي مخزنة في بيانات العميل، مع وحدة م2."),
            new TemplateFieldDefinition("land.length", "طول الأرض", "قطعة الأرض", "طول قطعة الأرض المخزن، مع وحدة م."),
            new TemplateFieldDefinition("land.width", "عرض الأرض", "قطعة الأرض", "عرض قطعة الأرض المخزن، مع وحدة م."),
            new TemplateFieldDefinition("land.northBoundary", "الحد الشمالي للقطعة", "قطعة الأرض", "وصف الجهة الشمالية كما في محضر الاستلام (شارع/جار...)."),
            new TemplateFieldDefinition("land.southBoundary", "الحد القبلي للقطعة", "قطعة الأرض", "وصف الجهة القبلية (الجنوبية) كما في محضر الاستلام."),
            new TemplateFieldDefinition("land.eastBoundary", "الحد الشرقي للقطعة", "قطعة الأرض", "وصف الجهة الشرقية كما في محضر الاستلام."),
            new TemplateFieldDefinition("land.westBoundary", "الحد الغربي للقطعة", "قطعة الأرض", "وصف الجهة الغربية كما في محضر الاستلام."),
            new TemplateFieldDefinition("land.handoverReportNumber", "رقم محضر الاستلام", "قطعة الأرض", "رقم محضر استلام القطعة (سند الملكية)."),
            new TemplateFieldDefinition("land.handoverReportDate", "تاريخ محضر الاستلام", "قطعة الأرض", "تاريخ محضر استلام القطعة بصيغة يوم/شهر/سنة."),
            new TemplateFieldDefinition("soilConsultant.name", "اسم استشاري التربة", "استشاري التربة", "اسم مهندس ميكانيكا التربة والأساسات المختار للعميل من قائمة المهندسين."),
            new TemplateFieldDefinition("soilConsultant.syndicateRegistration", "رقم قيد استشاري التربة بالنقابة", "استشاري التربة", "رقم القيد النقابي لاستشاري التربة."),
            new TemplateFieldDefinition("soilConsultant.consultantNumber", "رقم استشاري التربة", "استشاري التربة", "رقم الاستشاري المسجل لمهندس التربة في بيانات المهندسين."),

            // المبنى والنموذج
            new TemplateFieldDefinition("project.type", "نوع المشروع", "المبنى والنموذج", "مشروع الإسكان الاجتماعي/المتميز/صناعي حسب نموذج العميل."),
            new TemplateFieldDefinition("project.modelDetails", "النموذج بصيغة المستندات", "المبنى والنموذج", "«نموذج أ/ب/ج» أو مساحة الأرض للمتميز والصناعي كما كانت تخرج دائمًا."),
            new TemplateFieldDefinition("client.modelRaw", "النموذج كما هو مخزن", "المبنى والنموذج", "قيمة حقل النموذج حرفيًا دون أي صياغة (أ/ب/متميز...)."),
            new TemplateFieldDefinition("building.basementCount", "عدد أدوار البدروم", "المبنى والنموذج", "عدد البدروم المخزن؛ فارغ إن لم يُسجل."),
            new TemplateFieldDefinition("building.groundFloorCount", "عدد الدور الأرضي", "المبنى والنموذج", "عدد الدور الأرضي المخزن."),
            new TemplateFieldDefinition("building.repeatedFloorsCount", "عدد الأدوار المتكررة", "المبنى والنموذج", "عدد الأدوار المتكررة المخزن؛ فارغ إن لم يُسجل."),
            new TemplateFieldDefinition("building.roofRoomsCount", "عدد غرف السطح", "المبنى والنموذج", "عدد غرف السطح المخزن؛ فارغ إن لم يُسجل."),
            new TemplateFieldDefinition("building.basementDepth", "عمق البدروم", "المبنى والنموذج", "منسوب عمق البدروم حسب عدده."),
            new TemplateFieldDefinition("building.foundationLevel", "منسوب التأسيس", "المبنى والنموذج", "منسوب التأسيس حسب عدد البدروم."),
            new TemplateFieldDefinition("building.constructionHeight", "ارتفاع المنشأ", "المبنى والنموذج", "ارتفاع المنشأ لنماذج الإسكان الاجتماعي."),
            new TemplateFieldDefinition("model.groundFloorArea", "مساحة الدور الأرضي (النموذج)", "المبنى والنموذج", "مساحة الدور الأرضي الافتراضية من تكوين النموذج، مع وحدة م2."),
            new TemplateFieldDefinition("model.basementAreaWithMezzanine", "مساحة البدروم (مع الميزانين)", "المبنى والنموذج", "مساحة البدروم الافتراضية مضافًا إليها الميزانين إن وُجد، مع وحدة م2."),
            new TemplateFieldDefinition("model.repeatedFloorArea", "مساحة الدور المتكرر (النموذج)", "المبنى والنموذج", "مساحة الدور المتكرر الافتراضية من تكوين النموذج، مع وحدة م2."),
            new TemplateFieldDefinition("model.roofRoomsArea", "مساحة غرف السطح (النموذج)", "المبنى والنموذج", "مساحة غرف السطح الافتراضية من تكوين النموذج، مع وحدة م2."),
            new TemplateFieldDefinition("model.fenceLength", "طول السور (النموذج)", "المبنى والنموذج", "طول السور الافتراضي من تكوين النموذج، مع وحدة م."),

            // الترخيص والتكاليف
            new TemplateFieldDefinition("license.description", "منطوق الترخيص", "الترخيص والتكاليف", "وصف مكونات الترخيص (بدروم/أرضي/متكرر/غرف سطح/سور/خزان/ميزانين)."),
            new TemplateFieldDefinition("license.totalCost", "تكلفة الترخيص", "الترخيص والتكاليف", "إجمالي تكلفة الترخيص المحسوبة من بنود التكاليف."),
            new TemplateFieldDefinition("license.totalCostInWords", "تكلفة الترخيص بالحروف", "الترخيص والتكاليف", "إجمالي تكلفة الترخيص مفرّطًا بالعربية."),
            new TemplateFieldDefinition("cost.fenceUnitPrice", "سعر وحدة السور", "الترخيص والتكاليف", "سعر وحدة بند السور من تكاليف التراخيص."),
            new TemplateFieldDefinition("cost.basementUnitPrice", "سعر وحدة البدروم", "الترخيص والتكاليف", "سعر وحدة بند البدروم من تكاليف التراخيص."),
            new TemplateFieldDefinition("cost.groundFloorUnitPrice", "سعر وحدة الدور الأرضي", "الترخيص والتكاليف", "سعر وحدة بند الدور الأرضي من تكاليف التراخيص."),
            new TemplateFieldDefinition("cost.repeatedFloorUnitPrice", "سعر وحدة الدور المتكرر", "الترخيص والتكاليف", "سعر وحدة بند الدور المتكرر من تكاليف التراخيص."),
            new TemplateFieldDefinition("cost.roofRoomsUnitPrice", "سعر وحدة غرف السطح", "الترخيص والتكاليف", "سعر وحدة بند غرف السطح من تكاليف التراخيص."),
            new TemplateFieldDefinition("cost.fenceTotal", "إجمالي السور", "الترخيص والتكاليف", "طول السور × سعر وحدته."),
            new TemplateFieldDefinition("cost.basementTotal", "إجمالي البدروم", "الترخيص والتكاليف", "مساحة البدروم × العدد × سعر الوحدة، مع الميزانين إن وُجد."),
            new TemplateFieldDefinition("cost.groundFloorTotal", "إجمالي الدور الأرضي", "الترخيص والتكاليف", "مساحة الدور الأرضي × العدد × سعر الوحدة."),
            new TemplateFieldDefinition("cost.repeatedFloorTotal", "إجمالي الدور المتكرر", "الترخيص والتكاليف", "مساحة الدور المتكرر × العدد × سعر الوحدة."),
            new TemplateFieldDefinition("cost.roofRoomsTotal", "إجمالي غرف السطح", "الترخيص والتكاليف", "مساحة غرف السطح × العدد × سعر الوحدة."),
            new TemplateFieldDefinition("cost.mezzanineUnitPrice", "سعر وحدة الميزانين", "الترخيص والتكاليف", "سعر وحدة بند الميزانين من تكاليف التراخيص."),
            new TemplateFieldDefinition("cost.mezzanineTotal", "إجمالي الميزانين", "الترخيص والتكاليف", "مساحة الميزانين × سعر الوحدة؛ داخل أصلًا في إجمالي البدروم فلا يُجمع معه مرة أخرى."),
            new TemplateFieldDefinition("cost.waterTankUnitPrice", "سعر وحدة الخزان السفلي", "الترخيص والتكاليف", "سعر وحدة بند الخزان السفلي من تكاليف التراخيص."),
            new TemplateFieldDefinition("cost.waterTankTotal", "إجمالي الخزان السفلي", "الترخيص والتكاليف", "مساحة الخزان من النموذج × سعر الوحدة."),

            // المكتب (من الإعدادات)
            new TemplateFieldDefinition("office.name", "اسم المكتب (الإعدادات)", "المكتب", "اسم المكتب من إعدادات البرنامج؛ فارغ إن لم يُعبَّأ."),
            new TemplateFieldDefinition("office.address", "عنوان المكتب (الإعدادات)", "المكتب", "عنوان المكتب من إعدادات البرنامج؛ فارغ إن لم يُعبَّأ."),
            new TemplateFieldDefinition("office.phone", "هاتف المكتب (الإعدادات)", "المكتب", "هاتف المكتب من إعدادات البرنامج."),
            new TemplateFieldDefinition("office.whatsApp", "واتساب المكتب (الإعدادات)", "المكتب", "رقم واتساب المكتب من إعدادات البرنامج."),
            new TemplateFieldDefinition("office.website", "موقع المكتب (الإعدادات)", "المكتب", "الموقع الإلكتروني للمكتب من إعدادات البرنامج."),
            new TemplateFieldDefinition("office.email", "بريد المكتب (الإعدادات)", "المكتب", "البريد الإلكتروني للمكتب من إعدادات البرنامج."),

            // عام
            new TemplateFieldDefinition("date.today", "تاريخ اليوم", "عام", "تاريخ يوم تعبئة القالب بصيغة سنة/شهر/يوم."),
            new TemplateFieldDefinition(ConstantFieldKey, "نص ثابت (قيمة تكتبها بنفسك)", "عام",
                "قيمة حرفية ثابتة تظهر كما هي في كل قالب؛ فارغة تعني حذف العنصر من المخرج."),
        };

        private static readonly Dictionary<string, TemplateFieldDefinition> ByKey =
            Fields.ToDictionary(f => f.Key, StringComparer.Ordinal);

        public static TemplateFieldDefinition? Find(string? fieldKey) =>
            fieldKey != null && ByKey.TryGetValue(fieldKey, out var field) ? field : null;

        /// <summary>اسم الحقل للعرض؛ المفتاح المجهول (من نسخة أحدث مثلًا) يُسمى كما هو لا يُخفى.</summary>
        public static string DisplayNameFor(string? fieldKey) =>
            Find(fieldKey)?.DisplayName ?? $"حقل غير معروف ({fieldKey})";

        // ---------- الخريطة الافتراضية: العناصر التاريخية كما هي + عناصر طلب الترخيص ----------

        // النصوص بأخطائها الإملائية التاريخية ([النموزج] و[المجاوة]
        // و[مسلحة البدروم]...) لأن قوالب المستخدم القائمة تحملها
        // حرفيًا؛ تصحيحها هنا يكسر تلك القوالب. من أراد الصيغة
        // الصحيحة يضيف عنصرًا جديدًا من الصفحة ويربطه بنفس الحقل.
        private static readonly (string Placeholder, string FieldKey)[] DefaultPairs =
        {
            ("[اسم المالك]", "client.ownerName"),
            ("[رقم بطاقة المالك]", "client.idCardNumber"),
            ("[عنوان المالك]", "client.address"),
            ("[المدينة و المحافظة للمالك]", "client.cityAndGovernorate"),
            ("[رقم الهاتف للمالك]", "client.phoneNumber"),
            ("[اسم المهندس]", "engineer.name"),
            ("[رقم بطاقة المهندس]", "engineer.idCardNumber"),
            ("[عنوان المهندس]", "engineer.address"),
            ("[المدينة والمحافظة للمهندس]", "engineer.cityAndGovernorate"),
            ("[رقم القيد للمهندس]", "engineer.syndicateRegistration"),
            ("[رقم السجل الهندسي للمهندس]", "engineer.engineeringRegistry"),
            ("[رقم الهاتف للمهندس]", "engineer.phoneNumber"),
            ("[منطوق الترخيص]", "license.description"),
            ("[عنوان قطعة الأرض]", "land.address"),
            ("[تكلفة الترخيص]", "license.totalCost"),
            ("[تكلفة الترخيص بالعربي]", "license.totalCostInWords"),
            ("[نوع المشروع]", "project.type"),
            ("[النموزج]", "project.modelDetails"),
            ("[رقم القطعه]", "land.pieceNumber"),
            ("[المجاوة]", "land.neighborhoodNumber"),
            ("[الحي]", "land.districtNumber"),
            ("[المدينة]", "land.city"),
            ("[المحافظة]", "land.governorate"),
            ("[مساحة الأرض]", "land.areaComputed"),
            ("[مساحة البناء]", "model.groundFloorArea"),
            ("[عمق البدروم]", "building.basementDepth"),
            ("[منسوب ألتأسيس]", "building.foundationLevel"),
            ("[ارتفاع ألمنشأ]", "building.constructionHeight"),
            ("[طول السور]", "model.fenceLength"),
            ("[مسلحة البدروم]", "model.basementAreaWithMezzanine"),
            ("[مساحة الدور أرضي]", "model.groundFloorArea"),
            ("[مساحة الدور المتكرر]", "model.repeatedFloorArea"),
            ("[مساحة غرف السطح]", "model.roofRoomsArea"),
            ("[تكلفة ألسور]", "cost.fenceUnitPrice"),
            ("[تكلفة البدروم]", "cost.basementUnitPrice"),
            ("[تكلفة أرضي]", "cost.groundFloorUnitPrice"),
            ("[تكلفة الدور المتكرر]", "cost.repeatedFloorUnitPrice"),
            ("[تكلفة غرف السطح]", "cost.roofRoomsUnitPrice"),
            ("[اجمالي السور]", "cost.fenceTotal"),
            ("[اجمالي البدروم]", "cost.basementTotal"),
            ("[اجمالي الأرضي]", "cost.groundFloorTotal"),
            ("[اجمالي المتكرر]", "cost.repeatedFloorTotal"),
            ("[اجمالي السطح]", "cost.roofRoomsTotal"),
            // عناصر طلب الترخيص (v02.18.06): حدود القطعة ومحضر
            // الاستلام واستشاري التربة
            ("[الحد الشمالي]", "land.northBoundary"),
            ("[الحد القبلي]", "land.southBoundary"),
            ("[الحد الشرقي]", "land.eastBoundary"),
            ("[الحد الغربي]", "land.westBoundary"),
            ("[رقم محضر الاستلام]", "land.handoverReportNumber"),
            ("[تاريخ محضر الاستلام]", "land.handoverReportDate"),
            ("[اسم استشاري التربة]", "soilConsultant.name"),
            ("[رقم قيد استشاري التربة]", "soilConsultant.syndicateRegistration"),
            ("[رقم استشاري التربة]", "soilConsultant.consultantNumber"),
        };

        /// <summary>نسخ جديدة من الصفوف الافتراضية (بلا Id) للزرع أو الاستعادة أو الاختبار.</summary>
        public static List<TemplatePlaceholderMapping> DefaultMappings() =>
            DefaultPairs.Select((pair, index) => new TemplatePlaceholderMapping
            {
                PlaceholderText = pair.Placeholder,
                FieldKey = pair.FieldKey,
                ConstantValue = null,
                IsEnabled = true,
                IsDefault = true,
                SortOrder = index + 1,
                LastUpdated = DateTime.Now,
            }).ToList();

        /// <summary>هل هذا الزوج (نص/حقل) هو الصيغة الافتراضية الأصلية؟</summary>
        public static bool IsDefaultPair(string? placeholderText, string? fieldKey) =>
            DefaultPairs.Any(p => p.Placeholder == placeholderText && p.FieldKey == fieldKey);

        // ---------- التحقق من الصيغة والتكرار ----------

        // نفس تعريف حارس التعبئة: نص عربي بين قوسين مربعين، حتى لا
        // يُحفظ عنصر لا يراه الحارس أبدًا فيمر صامتًا في المستند.
        private static readonly Regex PlaceholderFormat = new(
            @"^\[(?=[^\[\]]*[\u0600-\u06FF])[^\[\]\r\n]{1,60}\]$",
            RegexOptions.Compiled);

        /// <summary>
        /// تطبيع نص العنصر (قصّ المسافات الخارجية) والتحقق من صيغته
        /// [نص عربي]. يعيد رسالة خطأ عربية أو null عند السلامة.
        /// </summary>
        public static string? ValidatePlaceholderText(string? text, out string normalized)
        {
            normalized = (text ?? string.Empty).Trim();
            if (normalized.Length == 0)
                return "اكتب نص العنصر كما يظهر في القالب بين قوسين مربعين، مثل [اسم المالك].";
            if (normalized.Length > 62)
                return "نص العنصر طويل جدًا: الحد الأقصى 60 حرفًا داخل القوسين.";
            if (!PlaceholderFormat.IsMatch(normalized))
                return "صيغة العنصر غير صحيحة: يجب أن يكون نصًا عربيًا واحدًا بين قوسين " +
                       "مربعين دون أقواس داخلية أو أسطر جديدة، مثل [اسم المالك].";
            string inner = normalized[1..^1];
            if (inner != inner.Trim())
                return "لا تبدأ نص العنصر أو تنهِه بمسافة داخل القوسين؛ " +
                       "اكتبه كما في القالب تمامًا مثل [اسم المالك].";
            return null;
        }

        /// <summary>
        /// تحقق كامل من صف قبل حفظه: الصيغة، ووجود الحقل في
        /// الكتالوج، وحد النص الثابت، ومنع تكرار النص بين الصفوف
        /// القائمة (عدا الصف الجاري تعديله). رسالة عربية أو null.
        /// </summary>
        public static string? ValidateMapping(
            TemplatePlaceholderMapping mapping,
            IEnumerable<TemplatePlaceholderMapping> existing)
        {
            string? formatError = ValidatePlaceholderText(
                mapping.PlaceholderText, out string normalized);
            if (formatError != null) return formatError;
            mapping.PlaceholderText = normalized;

            if (Find(mapping.FieldKey) == null)
                return "اختر حقل البرنامج الذي سيحل محل هذا النص، أو اختر «نص ثابت».";

            if (mapping.FieldKey == ConstantFieldKey
                && (mapping.ConstantValue?.Length ?? 0) > 1000)
                return "النص الثابت طويل جدًا: الحد الأقصى 1000 حرف.";

            // الاستثناء لنفس الصف فقط: نفس الكائن، أو نفس Id
            // غير صفري (صف محفوظ يُعدَّل). صفان جديدان Id=0
            // كليهما ليسا نفس الصف، فتكرار النص بينهما مرفوض.
            bool duplicate = existing.Any(other =>
                !ReferenceEquals(other, mapping)
                && !(mapping.Id != 0 && other.Id == mapping.Id)
                && string.Equals(other.PlaceholderText, normalized, StringComparison.Ordinal));
            if (duplicate)
                return $"العنصر «{normalized}» موجود بالفعل في الخريطة؛ كل نص في " +
                       "القالب يقابله صف واحد فقط. عدّل الصف الموجود أو احذفه أولًا.";

            return null;
        }

        // ---------- الزرع والقراءة والاستعادة ----------

        /// <summary>مفتاح علامة زرع الافتراضية الدائمة في AppMetaEntries.</summary>
        public const string SeedMarkerKey = "TemplatePlaceholdersSeededV1";

        private static bool HasSeedMarker(AppDbContext db) =>
            db.AppMetaEntries.Any(e => e.Key == SeedMarkerKey);

        private static void AddSeedMarker(AppDbContext db)
        {
            if (!HasSeedMarker(db))
                db.AppMetaEntries.Add(new AppMetaEntry
                {
                    Key = SeedMarkerKey,
                    Value = DateTime.UtcNow.ToString("o"),
                    LastUpdated = DateTime.Now,
                });
        }

        /// <summary>
        /// زرع الافتراضية مرة واحدة في عمر قاعدة البيانات، بعلامة
        /// دائمة (AppMetaEntries) لا بغياب الصفوف: حذف المستخدم
        /// للعناصر كلها قصدًا لا يعيد زرعها عند التشغيل التالي.
        /// ترحيل آمن لقاعدة قائمة بلا علامة: صفوف موجودة تعني أن
        /// الزرع حدث أصلًا فتُكتب العلامة فقط، وجدول فارغ في
        /// قاعدة فيها مستخدمون/عملاء يعني حذفًا مقصودًا قبل وجود
        /// العلامة فتُكتب العلامة فقط أيضًا ولا تُبعث المحذوفة.
        /// الزرع الفعلي لقاعدة جديدة فارغة تمامًا فقط، والعلامة
        /// تُحفظ مع الصفوف في نفس الحفظ. الاستعادة اليدوية من
        /// الصفحة تبقى متاحة دائمًا بقرار المستخدم.
        /// </summary>
        public static int EnsureSeeded(AppDbContext db)
        {
            try
            {
                if (HasSeedMarker(db)) return 0;

                bool hasRows = db.TemplatePlaceholderMappings.Any();
                bool establishedDatabase = hasRows
                    || db.Users.Any() || db.Clients.Any();
                if (establishedDatabase)
                {
                    AddSeedMarker(db);
                    SaveFailureCleanup.SaveChangesOrClear(db);
                    return 0;
                }

                var defaults = DefaultMappings();
                db.TemplatePlaceholderMappings.AddRange(defaults);
                AddSeedMarker(db);
                SaveFailureCleanup.SaveChangesOrClear(db);
                return defaults.Count;
            }
            catch (DbUpdateException)
            {
                // زرع متزامن من مسار آخر سبقنا للقيد الفريد: الخريطة
                // أو العلامة موجودة الآن، فلا خطأ ولا تكرار.
                db.ChangeTracker.Clear();
                if (HasSeedMarker(db)
                    || db.TemplatePlaceholderMappings.Any())
                    return 0;
                throw;
            }
            catch
            {
                db.ChangeTracker.Clear();
                throw;
            }
        }

        /// <summary>قراءة الخريطة مرتبة بعد ضمان الزرع الأول (مسار التعبئة والصفحة).</summary>
        public static List<TemplatePlaceholderMapping> LoadMappings(AppDbContext db)
        {
            EnsureSeeded(db);
            return db.TemplatePlaceholderMappings
                .AsNoTracking()
                .OrderBy(m => m.SortOrder)
                .ThenBy(m => m.PlaceholderText)
                .ToList();
        }

        /// <summary>
        /// استعادة الافتراضية: إعادة إضافة المحذوف من الافتراضية وإرجاع
        /// المعدَّل منها لحقله الأصلي مفعَّلًا، دون مساس بأي صف
        /// أضافه المستخدم بنفسه.
        /// </summary>
        public static (int Added, int Reset) RestoreDefaults(AppDbContext db)
        {
            // خطة 4 مهمة 39: عناصر القوالب سجلات مديول
            // الإعدادات؛ الاستعادة تُفرض في الخدمة
            // بصلاحية إدارة الإعدادات قبل أي كتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ManageTemplatePlaceholders,
                "template-placeholder", "defaults",
                RecordAction.Edit, AppPermission.ManageSettings);
            var existing = db.TemplatePlaceholderMappings.ToList();
            int added = 0, reset = 0;
            foreach (var fallback in DefaultMappings())
            {
                var row = existing.FirstOrDefault(m =>
                    string.Equals(m.PlaceholderText, fallback.PlaceholderText,
                        StringComparison.Ordinal));
                if (row == null)
                {
                    db.TemplatePlaceholderMappings.Add(fallback);
                    added++;
                    continue;
                }
                if (row.FieldKey != fallback.FieldKey
                    || row.ConstantValue != null
                    || !row.IsEnabled
                    || !row.IsDefault
                    || row.SortOrder != fallback.SortOrder)
                {
                    row.FieldKey = fallback.FieldKey;
                    row.ConstantValue = null;
                    row.IsEnabled = true;
                    row.IsDefault = true;
                    row.SortOrder = fallback.SortOrder;
                    row.LastUpdated = DateTime.Now;
                    reset++;
                }
            }
            // الاستعادة قرار صريح: العلامة تُكتب معها حتى لا
            // يعيد حذف لاحق للكل زرعًا تلقائيًا.
            AddSeedMarker(db);
            try
            {
                SaveFailureCleanup.SaveChangesOrClear(db);
            }
            catch
            {
                db.ChangeTracker.Clear();
                throw;
            }
            return (added, reset);
        }
    }
}
