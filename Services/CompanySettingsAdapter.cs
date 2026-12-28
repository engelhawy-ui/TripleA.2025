
namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// محول إعدادات الشركة الحي: يربط واجهة سجل الشركات
    /// (ICompanyDatabaseSettings) بمصدر الإعدادات الموحد
    /// القائم وحده — SettingsManager.CurrentSettings قراءةً
    /// وSettingsManager.TrySaveSettings حفظًا قابلًا للتحقق —
    /// فلا ملف إعدادات ثانيًا ولا مسار جانبيًا. تبديل الشركة
    /// يطبّق لقطة الداخلة على هذا الكائن نفسه ويحفظه، ويسري
    /// بعد إعادة التشغيل كما تغيير مكان القاعدة القائم.
    ///
    /// المنشئ بلا وسائط هو الربط الحي؛ والمنشئ بالدوال
    /// للاختبارات حتى لا تلمس إعدادات المستخدم الحقيقية.
    /// </summary>
    public sealed class CompanySettingsAdapter : ICompanyDatabaseSettings
    {
        private readonly Func<AppSettings> _settings;
        private readonly Func<(bool Saved, string? Error)> _save;

        public CompanySettingsAdapter()
            : this(
                () => SettingsManager.CurrentSettings,
                () =>
                {
                    bool saved = SettingsManager.TrySaveSettings(
                        out string? error);
                    return (saved, error);
                })
        {
        }

        public CompanySettingsAdapter(
            Func<AppSettings> settings,
            Func<(bool Saved, string? Error)> save)
        {
            _settings = settings
                ?? throw new ArgumentNullException(nameof(settings));
            _save = save ?? throw new ArgumentNullException(nameof(save));
        }

        public AppSettings Settings => _settings()
            ?? throw new InvalidOperationException(
                "إعدادات البرنامج الحية غير محملة؛ لا تبديل شركة "
                + "قبل تحميل الإعدادات الموحدة.");

        public bool TrySaveSettings(out string? error)
        {
            try
            {
                (bool saved, string? saveError) = _save();
                error = saveError;
                return saved;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// مسار القاعدة الحية المعتمد من مصدره الواحد
        /// DataMigration.GetDatabasePath (نفس ما يفتحه
        /// AppDbContext والمزامنة)، لاستخدامه في تسجيل المكتب
        /// الحالي شركةً أولى والتحقق من تطابق السجل مع الحي.
        /// </summary>
        public static string LiveDatabasePath =>
            DataMigration.GetDatabasePath();
    }

    /// <summary>
    /// مسارات بيانات شركة مشتقة من جذرها لما حول القاعدة مما
    /// لا يحمل إعدادًا في AppSettings اليوم (مرفقات مواقع/
    /// موظفين/سير عمل، دفتر أسعار، قوالب تقارير مخصصة،
    /// بيانات مساعد). الخدمات القائمة ما زالت تقرأ بعض هذه
    /// من جذور عالمية (Roaming/LocalRoot)؛ هذا المُحلِّل هو
    /// العقد الذي تُربط به عند عزلها، ولا يدّعي وحده أن
    /// الربط تم — انظر تقرير الموجة لما بقي لقرار المدير.
    /// </summary>
    public static class CompanyDataPaths
    {
        public static string SiteAttachments(CompanyProfile company) =>
            System.IO.Path.Combine(company.DatabaseFolderPath,
                "SiteAttachments");

        public static string EmployeePhotos(CompanyProfile company) =>
            System.IO.Path.Combine(company.DatabaseFolderPath,
                "EmployeePhotos");

        public static string EmployeeFiles(CompanyProfile company) =>
            System.IO.Path.Combine(company.DatabaseFolderPath,
                "EmployeeFiles");

        public static string WorkflowAttachments(CompanyProfile company) =>
            System.IO.Path.Combine(company.DatabaseFolderPath,
                "WorkflowAttachments");

        public static string ProjectCovers(CompanyProfile company) =>
            System.IO.Path.Combine(company.DatabaseFolderPath,
                "ProjectCovers");

        public static string PriceBookFile(CompanyProfile company) =>
            System.IO.Path.Combine(company.DatabaseFolderPath,
                "price-book.json");

        public static string AiData(CompanyProfile company) =>
            System.IO.Path.Combine(company.DatabaseFolderPath, "AI");

        /// <summary>كل مجلدات بيانات الشركة التي تُنشأ عند تهيئتها.</summary>
        public static string[] FoldersToCreate(CompanyProfile company) =>
            new[]
            {
                company.DatabaseFolderPath,
                company.EffectiveBackupFolderPath,
                company.EffectiveClientFilesFolderPath,
                company.EffectiveContractsFolderPath,
                company.LogoFolderPath,
                SiteAttachments(company),
                EmployeePhotos(company),
                EmployeeFiles(company),
                WorkflowAttachments(company),
                ProjectCovers(company),
                AiData(company),
                company.SyncFolderPath,
            };
    }
}
