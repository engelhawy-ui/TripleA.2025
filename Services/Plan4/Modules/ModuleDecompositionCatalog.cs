// Plan4 — مهمة 40: تفكيك «أسس مهنية» لمديولاتها الثمانية،
// وحسم الشركات اليتيمة، وقسمة الإعدادات نواة/مديولات.
// قبل هذا الملف كانت الأقسام الثمانية محبوسة في صفحة مسودات
// واحدة بلا مالك مديول معلن، وصفحة الشركات كاملة بلا مسار
// Shell يصلها، والإعدادات خليط نواة وبيانات مديولات بلا
// تقسيم ظاهر. هنا الخريطة الوحيدة: كل قسم مسودة له مديول
// مالك ومسار Shell حقيقي يفتح صفحته المحفوظة، وكل قسم
// إعدادات مصنّف نواة أو مديولًا بمساره. موجة 2: المخزن
// صار له سطح محفوظ (تبويب المخزن والمشتريات في الرقابة
// المالية) مربوط بدفتر مخزون مهمة 72 نفسه، فالأقسام
// الثمانية كلها صفحات محفوظة بلا مسودة معلنة.
// الخريطة تُختبر ضد ShellRouteRegistry نفسه: مسار غير
// موجود أو مكرر أو قسم بلا مالك يفشل الاختبار لا المستخدم.
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Services.Plan4.Modules
{
    /// <summary>حالة قسم بعد التفكيك: صفحة مديول محفوظة أم مسودة معلنة.</summary>
    public enum DecompositionState
    {
        /// <summary>له صفحة مديول محفوظة تفتح بمسارها.</summary>
        ModulePagePersisted,

        /// <summary>لا صفحة محفوظة بعد؛ يبقى مسودة معلنة حتى مهمته.</summary>
        DraftOnlyDeclared,
    }

    /// <summary>قسم من أقسام «أسس مهنية» الثمانية ومالكه بعد التفكيك.</summary>
    public sealed record ProfessionalSectionHome(
        string SectionKey,
        string TitleAr,
        string ModuleKey,
        string ShellRouteKey,
        DecompositionState State,
        string NoteAr);

    /// <summary>قسم إعدادات: نواة أم مديول، ومساره إن كان له صفحة.</summary>
    public sealed record SettingsSectionHome(
        string SectionKey,
        string TitleAr,
        bool IsCore,
        string ModuleKey,
        string? ShellRouteKey);

    public static class ModuleDecompositionCatalog
    {
        /// <summary>مفتاح مديول النواة (إعدادات/شركات/قوالب).</summary>
        public const string CoreModuleKey = "core";

        /// <summary>
        /// الأقسام الثمانية كما في كتالوج صفحة المسودات
        /// (ProfessionalDraftScreenLogic.Catalog) بترتيبها،
        /// كلٌّ لمديوله ومساره المحفوظ. ETA والضرائب مديول
        /// امتثال واحد بصفحته، ومطابقة البنك والمخزن في
        /// الرقابة المالية (المخزن بدفتر مهمة 72).
        /// </summary>
        public static IReadOnlyList<ProfessionalSectionHome>
            ProfessionalSections { get; } = new[]
            {
                new ProfessionalSectionHome(
                    "double-entry", "قيد مزدوج / دفتر", "gl",
                    ShellRoutes.Plan4Gl,
                    DecompositionState.ModulePagePersisted,
                    "صفحة GL المحفوظة؛ الظلي القديم قراءة فقط."),
                new ProfessionalSectionHome(
                    "eta", "ETA فاتورة إلكترونية", "compliance",
                    ShellRoutes.Plan4Compliance,
                    DecompositionState.ModulePagePersisted,
                    "مستندات ETA محفوظة؛ الإرسال مهمة 69."),
                new ProfessionalSectionHome(
                    "bank-reconciliation", "مطابقة بنك", "finance",
                    ShellRoutes.Plan4FinanceControl,
                    DecompositionState.ModulePagePersisted,
                    "تبويب تسوية بنك وخزينة وعهد في الرقابة المالية."),
                new ProfessionalSectionHome(
                    "tax", "ضرائب (قيمة مضافة / نموذج 41)", "compliance",
                    ShellRoutes.Plan4Compliance,
                    DecompositionState.ModulePagePersisted,
                    "أكواد مؤرخة وتقرير فترة محفوظان في الامتثال."),
                new ProfessionalSectionHome(
                    "crm", "CRM فرص", "crm",
                    ShellRoutes.Plan4Crm,
                    DecompositionState.ModulePagePersisted,
                    "فرص وعروض وعميل 360 محفوظة."),
                new ProfessionalSectionHome(
                    "warehouse", "مخزن", "finance",
                    ShellRoutes.Plan4FinanceControl,
                    DecompositionState.ModulePagePersisted,
                    "تبويب المخزن والمشتريات: أرصدة وحركات دفتر مخزون مهمة 72 المحفوظ وصرف بمتوسط التكلفة."),
                new ProfessionalSectionHome(
                    "hr", "HR رواتب وإجازات", "hr-partners",
                    ShellRoutes.Plan4HrPartners,
                    DecompositionState.ModulePagePersisted,
                    "رواتب وإجازات وساعات وشركاء محفوظة."),
                new ProfessionalSectionHome(
                    "rfi", "RFI طلبات معلومات", "site",
                    ShellRoutes.Plan4SiteControl,
                    DecompositionState.ModulePagePersisted,
                    "RFI/Punch ورسومات مضبوطة محفوظة."),
            };

        /// <summary>
        /// قسمة الإعدادات: نواة (هوية مكتب، مسارات وقوالب،
        /// أمان، تحديث، شركات) ومديولات (تسعير، تراخيص،
        /// عملاء، مهندسون/HR، مساعد). الشركات نواة بمسارها
        /// الجديد فلم تعد يتيمة بلا وصول.
        /// </summary>
        public static IReadOnlyList<SettingsSectionHome>
            SettingsSections { get; } = new[]
            {
                new SettingsSectionHome(
                    "office-identity", "بيانات الشركة/المكتب",
                    true, CoreModuleKey, ShellRoutes.Settings),
                new SettingsSectionHome(
                    "companies", "الشركات والمكاتب",
                    true, CoreModuleKey, ShellRoutes.Companies),
                new SettingsSectionHome(
                    "paths-templates", "مسارات الملفات والقوالب",
                    true, CoreModuleKey, ShellRoutes.Settings),
                new SettingsSectionHome(
                    "template-placeholders", "عناصر القوالب",
                    true, CoreModuleKey,
                    ShellRoutes.ManageTemplatePlaceholders),
                new SettingsSectionHome(
                    "security", "أمان الدخول والجلسة",
                    true, CoreModuleKey, ShellRoutes.Settings),
                new SettingsSectionHome(
                    "updates", "التحديث التلقائي",
                    true, CoreModuleKey, ShellRoutes.Settings),
                new SettingsSectionHome(
                    "material-prices", "أسعار الخامات والتسعير",
                    false, "pricing", ShellRoutes.MaterialPrices),
                new SettingsSectionHome(
                    "license-costs", "تكاليف التراخيص",
                    false, "licenses", ShellRoutes.ManageLicenseCosts),
                new SettingsSectionHome(
                    "client-models", "نماذج العملاء",
                    false, "clients", ShellRoutes.ManageClientModels),
                new SettingsSectionHome(
                    "engineers", "إدارة المهندسين",
                    false, "hr-partners", ShellRoutes.ManageEngineers),
                new SettingsSectionHome(
                    "ai-settings", "إعدادات المساعد الذكي",
                    false, "assistant", ShellRoutes.AiSettings),
            };

        /// <summary>مسار بيت قسم مهني بمفتاحه، أو null إن لم يُعرف.</summary>
        public static ProfessionalSectionHome? FindProfessional(
            string sectionKey)
        {
            foreach (var section in ProfessionalSections)
                if (section.SectionKey == sectionKey)
                    return section;
            return null;
        }
    }
}
