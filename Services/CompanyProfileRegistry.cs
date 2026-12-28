using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// شركة مسماة واحدة في سجل تعدد الشركات، ومعها كل ما حول
    /// قاعدتها معزولًا عن غيرها: مجلد البيانات (جذر الشركة)،
    /// مجلدات النسخ وملفات العملاء والعقود، وجهة النسخ الشامل،
    /// اسم المكتب وشعاره وبيانات تواصله، قوالب Excel/Word،
    /// وسياسة النسخ، وإعدادات المزامنة (مجلد حالة/رمز محلي،
    /// اسم مجلد Drive، الحساب وهوية القاعدة المربوطان بها).
    ///
    /// الحقول الفارغة في ملف سجل قديم (schema 1) تُشتق عند
    /// التحميل من جذر الشركة (Backup/ClientFiles/Contracts
    /// داخله، والمزامنة بجانب ملف السجل لا داخل الجذر حتى لا
    /// يدخل رمز OAuth في نسخة شاملة)، عدا الشركة الأولى
    /// التاريخية التي تُسجَّل بمسارات المكتب الحالي حرفيًا
    /// فلا يتحرك أي ملف قائم.
    /// </summary>
    public sealed class CompanyProfile
    {
        /// <summary>معرف ثابت لا يتغير بإعادة التسمية أو النقل.</summary>
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        /// <summary>مجلد بيانات هذه الشركة (جذرها، لا ملف القاعدة).</summary>
        public string DatabaseFolderPath { get; set; } = string.Empty;

        /// <summary>اسم ملف القاعدة داخل الجذر (عادة database.db).</summary>
        public string DatabaseFileName { get; set; } =
            AppProfile.DatabaseFileName;

        public DateTime CreatedAtUtc { get; set; }

        /// <summary>آخر تبديل فعلي إلى هذه الشركة، وnull إن لم تُختَر بعد.</summary>
        public DateTime? LastUsedAtUtc { get; set; }

        /// <summary>الشركة الأولى التاريخية: مساراتها القائمة كما هي.</summary>
        public bool IsLegacyFirstCompany { get; set; }

        // ---------- هوية المكتب ----------
        public string OfficeName { get; set; } = string.Empty;
        public string CompanyAddress { get; set; } = string.Empty;
        public string CompanyPhone { get; set; } = string.Empty;
        public string CompanyEmail { get; set; } = string.Empty;
        public string OfficeWhatsApp { get; set; } = string.Empty;
        public string OfficeWebsite { get; set; } = string.Empty;

        /// <summary>مسار ملف شعار هذه الشركة وحدها (فارغ = بلا شعار).</summary>
        public string LogoPath { get; set; } = string.Empty;

        // ---------- أسس خطة 4 (مهمة 40) لكل شركة ----------
        // إعدادات عرض هذه الشركة وهويتها المهنية وحدها:
        // تُلتقط من AppSettings الحي عند الخروج منها
        // وتُطبَّق عليه عند الدخول إليها، فلا ترث شركة
        // عملة/لغة/خانات/مهني شركة أخرى. سجل قديم بلا
        // الحقول = الافتراضيات المعلنة وهوية فارغة.
        public string FoundationCurrency { get; set; } = "EGP";
        public string FoundationLocale { get; set; } = "ar-EG";
        public int FoundationDecimalPlaces { get; set; } = 2;
        public string FoundationDateFormat { get; set; } =
            "yyyy-MM-dd";
        public string ProfessionalName { get; set; } = string.Empty;
        public string ProfessionalTitle { get; set; } = string.Empty;
        public string ProfessionalRegistrationRef { get; set; } =
            string.Empty;

        // ---------- مجلدات حول القاعدة ----------
        public string BackupFolderPath { get; set; } = string.Empty;
        public string ClientFilesFolderPath { get; set; } = string.Empty;
        public string ContractsFolderPath { get; set; } = string.Empty;

        /// <summary>وجهة النسخ الشامل المجدول؛ فارغة = لم تُختر بعد.</summary>
        public string FullBackupDestinationPath { get; set; } = string.Empty;

        // ---------- سياسة النسخ ----------
        public bool AutoBackup { get; set; } = true;
        public int BackupIntervalIndex { get; set; }
        public bool KeepLast10AutomaticBackups { get; set; } = true;
        public bool FullBackupScheduleEnabled { get; set; } = true;
        public int FullBackupIntervalDays { get; set; } = 7;
        public int FullBackupKeepCount { get; set; } = 4;
        public DateTime? LastFullBackupUtc { get; set; }
        public bool BackupEncryptionEnabled { get; set; }
        public DateTime? LastRestoreTrialUtc { get; set; }
        public DateTime? LastSuccessfulRestoreTrialUtc { get; set; }
        public string LastRestoreTrialBackupName { get; set; } = string.Empty;
        public bool LastRestoreTrialSuccess { get; set; }
        public int RestoreTrialIntervalDays { get; set; } = 30;

        // ---------- قوالب الملفات (لا ترث شركة قوالب أخرى) ----------
        public string[] ExcelTemplatePaths { get; set; } =
            new string[12];
        public string[] WordTemplatePaths { get; set; } =
            new string[3];

        // ---------- المزامنة ----------
        /// <summary>
        /// مجلد حالة/رمز/أصل/مرحّل مزامنة هذه الشركة محليًا.
        /// للجديدة بجانب ملف السجل (company-sync/&lt;id&gt;)،
        /// وللأولى التاريخية مجلد TripleA القائم في Roaming.
        /// </summary>
        public string SyncFolderPath { get; set; } = string.Empty;

        /// <summary>اسم مجلد هذه الشركة على Drive (TripleA للأولى).</summary>
        public string RemoteFolderName { get; set; } = string.Empty;

        /// <summary>
        /// معرف حساب Google المربوط بهذه الشركة (permissionId
        /// أو بريد منظَّف)، وnull إن لم تُربط بعد. حساب واحد لا
        /// يُربط بشركتين، وشركة مربوطة لا تزامن لحساب غيره.
        /// </summary>
        public string? BoundSyncAccountId { get; set; }

        /// <summary>هوية سلالة قاعدة الشركة (_SyncMeta.DatabaseId).</summary>
        public string? BoundDatabaseId { get; set; }

        [JsonIgnore]
        public string DatabasePath =>
            Path.Combine(DatabaseFolderPath, DatabaseFileName);

        [JsonIgnore]
        public string EffectiveOfficeName =>
            string.IsNullOrWhiteSpace(OfficeName) ? Name : OfficeName;

        [JsonIgnore]
        public string EffectiveBackupFolderPath =>
            string.IsNullOrWhiteSpace(BackupFolderPath)
                ? Path.Combine(DatabaseFolderPath, "Backup")
                : BackupFolderPath;

        [JsonIgnore]
        public string EffectiveClientFilesFolderPath =>
            string.IsNullOrWhiteSpace(ClientFilesFolderPath)
                ? Path.Combine(DatabaseFolderPath, "ClientFiles")
                : ClientFilesFolderPath;

        [JsonIgnore]
        public string EffectiveContractsFolderPath =>
            string.IsNullOrWhiteSpace(ContractsFolderPath)
                ? Path.Combine(DatabaseFolderPath, "Contracts")
                : ContractsFolderPath;

        [JsonIgnore]
        public string LogoFolderPath =>
            Path.Combine(DatabaseFolderPath, "Logo");

        internal CompanyProfile Clone() => new()
        {
            Id = Id,
            Name = Name,
            DatabaseFolderPath = DatabaseFolderPath,
            DatabaseFileName = DatabaseFileName,
            CreatedAtUtc = CreatedAtUtc,
            LastUsedAtUtc = LastUsedAtUtc,
            IsLegacyFirstCompany = IsLegacyFirstCompany,
            OfficeName = OfficeName,
            CompanyAddress = CompanyAddress,
            CompanyPhone = CompanyPhone,
            CompanyEmail = CompanyEmail,
            OfficeWhatsApp = OfficeWhatsApp,
            OfficeWebsite = OfficeWebsite,
            LogoPath = LogoPath,
            FoundationCurrency = FoundationCurrency,
            FoundationLocale = FoundationLocale,
            FoundationDecimalPlaces = FoundationDecimalPlaces,
            FoundationDateFormat = FoundationDateFormat,
            ProfessionalName = ProfessionalName,
            ProfessionalTitle = ProfessionalTitle,
            ProfessionalRegistrationRef =
                ProfessionalRegistrationRef,
            BackupFolderPath = BackupFolderPath,
            ClientFilesFolderPath = ClientFilesFolderPath,
            ContractsFolderPath = ContractsFolderPath,
            FullBackupDestinationPath = FullBackupDestinationPath,
            AutoBackup = AutoBackup,
            BackupIntervalIndex = BackupIntervalIndex,
            KeepLast10AutomaticBackups = KeepLast10AutomaticBackups,
            FullBackupScheduleEnabled = FullBackupScheduleEnabled,
            FullBackupIntervalDays = FullBackupIntervalDays,
            FullBackupKeepCount = FullBackupKeepCount,
            LastFullBackupUtc = LastFullBackupUtc,
            BackupEncryptionEnabled = BackupEncryptionEnabled,
            LastRestoreTrialUtc = LastRestoreTrialUtc,
            LastSuccessfulRestoreTrialUtc =
                LastSuccessfulRestoreTrialUtc,
            LastRestoreTrialBackupName = LastRestoreTrialBackupName,
            LastRestoreTrialSuccess = LastRestoreTrialSuccess,
            RestoreTrialIntervalDays = RestoreTrialIntervalDays,
            ExcelTemplatePaths = (string[])(ExcelTemplatePaths ?? Array.Empty<string>()).Clone(),
            WordTemplatePaths = (string[])(WordTemplatePaths ?? Array.Empty<string>()).Clone(),
            SyncFolderPath = SyncFolderPath,
            RemoteFolderName = RemoteFolderName,
            BoundSyncAccountId = BoundSyncAccountId,
            BoundDatabaseId = BoundDatabaseId,
        };
    }

    /// <summary>
    /// واجهة الوصول إلى AppSettings الحي وحفظه، تمرَّر إلى
    /// تبديل الشركة حتى لا يعرف السجل شيئًا عن SettingsManager
    /// ولا عن مكان ملف الإعدادات. الربط الحي في
    /// CompanySettingsAdapter. العقد: false تعني أن الحفظ لم
    /// يثبت على القرص، فيرجع السجل بقيم الذاكرة لما قبل
    /// التبديل ولا يعلن نجاحًا.
    /// </summary>
    public interface ICompanyDatabaseSettings
    {
        AppSettings Settings { get; }
        bool TrySaveSettings(out string? error);
    }

    /// <summary>نتيجة تسجيل المكتب الحالي شركةً أولى.</summary>
    public sealed record CompanyRegistrationResult(
        CompanyProfile Profile, bool Created, bool AdoptedAsCurrent);

    /// <summary>
    /// سجل تعدد الشركات وعزل ما حول قاعدة كل شركة (schema 2،
    /// ويقرأ schema 1 فيشتق الناقص دون مسح شيء).
    ///
    /// حدود صريحة:
    /// - الإضافة وحدها لا تنشئ مجلدًا ولا قاعدة ولا تنسخ شيئًا،
    ///   والحذف يزيل سطر السجل وحده ولا يمس ملفات الشركة أبدًا.
    ///   إنشاء/تهيئة قاعدة جديدة في CompanyDatabaseInitializer
    ///   قبل التبديل، والتبديل نفسه يرفض قاعدة غير موجودة
    ///   فشلًا مغلقًا بدل فتح قاعدة فارغة عند إعادة التشغيل.
    /// - التبديل يلتقط إعدادات الشركة الخارجة من AppSettings
    ///   الحي إلى سجلها (اسم/شعار/مجلدات/قوالب/سياسة نسخ،
    ///   ونقل مجلد القاعدة إن غيّره المستخدم من الإعدادات)،
    ///   ثم يطبّق لقطة الداخلة كلها ويحفظ الإعدادات والسجل؛
    ///   أي فشل يرجع بالاثنين لما قبل التبديل. يسري بعد إعادة
    ///   تشغيل البرنامج كما تغيير مكان القاعدة القائم: العملية
    ///   الحالية تبقى على قاعدتها المفتوحة، وعلى الواجهة طلب
    ///   إعادة التشغيل صراحة، والمزامنة بين التبديل وإعادة
    ///   التشغيل ممنوعة بحارس CompanySyncGuard.
    /// - لا شركتان تتشاركان أو تتداخلان في: الجذر، مجلد النسخ،
    ///   ملفات العملاء، العقود، مجلد المزامنة، وجهة النسخ
    ///   الشامل، ملف الشعار، حساب المزامنة، هوية القاعدة، أو
    ///   اسم مجلد Drive. التداخل (مجلد داخل مجلد شركة أخرى)
    ///   ممنوع كالمطابقة تمامًا.
    /// - ملف سجل تالف/غير صالح فشل مغلق عند الإنشاء: لا تصفير
    ///   صامت ولا كتابة فوق التالف.
    /// - الحالة تُحمَّل مرة عند الإنشاء وتُحفظ ذريًا عند كل
    ///   تغيير؛ القفل داخل العملية الواحدة (البرنامج أحادي
    ///   النسخة أصلًا).
    /// </summary>
    public sealed class CompanyProfileRegistry
    {
        private const int CurrentSchemaVersion = 2;

        public const string RegistryFileName = "company-profiles.json";

        public static string DefaultRegistryPath =>
            AppProfile.RoamingPath("SimpleAccountingAppNew", RegistryFileName);

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
        };

        private readonly object _gate = new();
        private List<CompanyProfile> _companies;
        private string? _currentCompanyName;

        public string RegistryPath { get; }

        public CompanyProfileRegistry(string? registryPath = null)
        {
            RegistryPath = string.IsNullOrWhiteSpace(registryPath)
                ? DefaultRegistryPath
                : Path.GetFullPath(registryPath.Trim());
            RegistryDocument document = Load(RegistryPath);
            _companies = document.Companies;
            _currentCompanyName = document.CurrentCompanyName;
        }

        public IReadOnlyList<CompanyProfile> List()
        {
            lock (_gate)
                return _companies.Select(c => c.Clone()).ToList();
        }

        public string? CurrentCompanyName
        {
            get { lock (_gate) return _currentCompanyName; }
        }

        public CompanyProfile? Current
        {
            get
            {
                lock (_gate)
                    return _currentCompanyName == null
                        ? null
                        : Find(_currentCompanyName)?.Clone();
            }
        }

        public CompanyProfile? FindByName(string name)
        {
            string cleanName = ValidateName(name);
            lock (_gate)
                return Find(cleanName)?.Clone();
        }

        /// <summary>
        /// مجلد مزامنة افتراضي لشركة جديدة: بجانب ملف السجل،
        /// لا داخل جذر الشركة (حتى لا يدخل رمز OAuth في نسخة
        /// شاملة) ولا في مجلد مزامنة الشركة الأولى التاريخي.
        /// </summary>
        public string DefaultSyncFolderFor(string companyId) =>
            Path.Combine(
                Path.GetDirectoryName(RegistryPath) ?? string.Empty,
                "company-sync", companyId);

        /// <summary>
        /// تسجيل شركة باسم فريد وجذر محلي مطلق لا شبكة UNC ولا
        /// يتداخل مع شركة أخرى. لا ينشئ مجلدًا ولا قاعدة، ولا
        /// يجعلها الحالية. initial لقطة اختيارية (هوية/مسارات/
        /// ربط) تُنسخ منه عدا الاسم والجذر والتواريخ؛ معرف
        /// مسودة مهيأة صالح يُحفظ حتى يستقر مجلد مزامنتها.
        /// </summary>
        public CompanyProfile Add(
            string name, string databaseFolderPath,
            CompanyProfile? initial = null)
        {
            string cleanName = ValidateName(name);
            string cleanFolder = ValidateDatabaseFolderPath(databaseFolderPath);
            lock (_gate)
            {
                if (Find(cleanName) != null)
                    throw new InvalidOperationException(
                        "توجد شركة مسجلة بهذا الاسم أصلًا: " + cleanName);

                CompanyProfile profile = initial?.Clone() ?? new CompanyProfile();
                // معرف مسودة مهيأة يُحفظ كما هو حتى لا يتغير
                // مجلد مزامنتها المشتق منه بعد التهيئة
                if (string.IsNullOrWhiteSpace(profile.Id)
                    || !Guid.TryParse(profile.Id.Trim(), out _))
                    profile.Id = Guid.NewGuid().ToString("D");
                else
                    profile.Id = profile.Id.Trim();
                profile.Name = cleanName;
                profile.DatabaseFolderPath = cleanFolder;
                profile.CreatedAtUtc = DateTime.UtcNow;
                profile.LastUsedAtUtc = null;
                profile = Normalize(profile, RegistryPath);
                ValidateSet(new List<CompanyProfile>(_companies) { profile });

                List<CompanyProfile> previous = _companies;
                _companies = new List<CompanyProfile>(previous) { profile };
                try { Save(); }
                catch { _companies = previous; throw; }
                return profile.Clone();
            }
        }

        /// <summary>
        /// إزالة شركة من السجل وحده (ملفاتها لا تُمس). الحالية
        /// لا تُحذف. الاسم غير الموجود يرجع false دون تغيير.
        /// </summary>
        public bool Remove(string name)
        {
            string cleanName = ValidateName(name);
            lock (_gate)
            {
                CompanyProfile? profile = Find(cleanName);
                if (profile == null)
                    return false;
                if (string.Equals(profile.Name, _currentCompanyName,
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "لا يمكن حذف الشركة الحالية: " + profile.Name
                        + "\nبدّل إلى شركة أخرى أولًا ثم احذفها من السجل.");

                List<CompanyProfile> previous = _companies;
                _companies = previous
                    .Where(c => !string.Equals(c.Name, profile.Name,
                        StringComparison.OrdinalIgnoreCase))
                    .ToList();
                try { Save(); }
                catch { _companies = previous; throw; }
                return true;
            }
        }

        /// <summary>إعادة تسمية شركة (المعرف والمسارات ثابتة).</summary>
        public CompanyProfile Rename(string name, string newName)
        {
            string cleanName = ValidateName(name);
            string cleanNewName = ValidateName(newName);
            lock (_gate)
            {
                CompanyProfile profile = Find(cleanName)
                    ?? throw new InvalidOperationException(
                        "لا توجد شركة مسجلة بهذا الاسم: " + cleanName);
                CompanyProfile? clash = Find(cleanNewName);
                if (clash != null && !string.Equals(clash.Id, profile.Id,
                        StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "توجد شركة مسجلة بهذا الاسم أصلًا: " + cleanNewName);

                CompanyProfile renamed = profile.Clone();
                renamed.Name = cleanNewName;
                if (string.Equals(profile.EffectiveOfficeName,
                        profile.Name, StringComparison.Ordinal))
                    renamed.OfficeName = cleanNewName;
                return ReplaceLocked(profile, renamed,
                    updateCurrentName: string.Equals(profile.Name,
                        _currentCompanyName,
                        StringComparison.OrdinalIgnoreCase)
                        ? cleanNewName : null);
            }
        }

        /// <summary>
        /// تعديل هوية شركة (اسم مكتب/تواصل/شعار) في سجلها.
        /// إن كانت الحالية وجب تمرير إعداداتها الحية فتُطبَّق
        /// عليها وتحفظ معًا بتراجع كامل عند الفشل، وإلا انقسم
        /// السجل عن الإعدادات المعتمدة.
        /// </summary>
        public CompanyProfile UpdateIdentity(
            string name, string officeName, string address,
            string phone, string email, string whatsApp,
            string website, string logoPath,
            ICompanyDatabaseSettings? settingsIfCurrent = null)
        {
            string cleanName = ValidateName(name);
            lock (_gate)
            {
                CompanyProfile profile = Find(cleanName)
                    ?? throw new InvalidOperationException(
                        "لا توجد شركة مسجلة بهذا الاسم: " + cleanName);
                bool isCurrent = string.Equals(profile.Name,
                    _currentCompanyName, StringComparison.OrdinalIgnoreCase);
                if (isCurrent && settingsIfCurrent == null)
                    throw new InvalidOperationException(
                        "تعديل هوية الشركة الحالية يحتاج إعداداتها الحية "
                        + "حتى تُحفظ الهوية في السجل والإعدادات معًا.");

                CompanyProfile updated = profile.Clone();
                updated.OfficeName = (officeName ?? string.Empty).Trim();
                updated.CompanyAddress = (address ?? string.Empty).Trim();
                updated.CompanyPhone = (phone ?? string.Empty).Trim();
                updated.CompanyEmail = (email ?? string.Empty).Trim();
                updated.OfficeWhatsApp = (whatsApp ?? string.Empty).Trim();
                updated.OfficeWebsite = (website ?? string.Empty).Trim();
                updated.LogoPath = (logoPath ?? string.Empty).Trim();
                updated = Normalize(updated, RegistryPath);
                ValidateSet(_companies.Select(c =>
                    string.Equals(c.Id, profile.Id, StringComparison.Ordinal)
                        ? updated : c).ToList());

                if (!isCurrent)
                    return ReplaceLocked(profile, updated);

                AppSettings appSettings = settingsIfCurrent!.Settings
                    ?? throw new InvalidOperationException(
                        "واجهة إعدادات الشركة لم ترجع AppSettings صالحًا.");
                SettingsSnapshot before = SnapshotSettings(appSettings);
                ApplyIdentityTo(updated, appSettings);
                if (!TrySave(settingsIfCurrent, out string? error))
                {
                    RestoreSettings(appSettings, before);
                    throw new InvalidOperationException(
                        "تعذر حفظ هوية الشركة الحالية في الإعدادات"
                        + (string.IsNullOrWhiteSpace(error)
                            ? string.Empty : ":\n" + error)
                        + "\nلم تتغير الهوية في السجل ولا الإعدادات.");
                }
                try
                {
                    return ReplaceLocked(profile, updated);
                }
                catch
                {
                    RestoreSettings(appSettings, before);
                    TrySave(settingsIfCurrent, out _);
                    throw;
                }
            }
        }

        /// <summary>
        /// ربط شركة بحساب مزامنة (واختياريًا هوية قاعدتها):
        /// حساب مربوط بشركة أخرى أو هوية مربوطة بغيرها رفض
        /// مغلق، فلا تزامن شركة لحساب شركة أخرى أبدًا.
        /// </summary>
        public CompanyProfile BindSyncAccount(
            string name, string accountId, string? databaseId = null)
        {
            string cleanName = ValidateName(name);
            string cleanAccount = ValidateAccountId(accountId);
            lock (_gate)
            {
                CompanyProfile profile = Find(cleanName)
                    ?? throw new InvalidOperationException(
                        "لا توجد شركة مسجلة بهذا الاسم: " + cleanName);
                if (!string.IsNullOrWhiteSpace(profile.BoundSyncAccountId)
                    && !string.Equals(profile.BoundSyncAccountId,
                        cleanAccount, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "الشركة «" + profile.Name + "» مربوطة أصلًا بحساب "
                        + "مزامنة آخر؛ افصل ربطها صراحة أولًا ثم اربط "
                        + "الحساب الجديد، حتى لا تنتقل مزامنتها صامتًا.");
                CompanyProfile updated = profile.Clone();
                updated.BoundSyncAccountId = cleanAccount;
                if (!string.IsNullOrWhiteSpace(databaseId))
                    updated.BoundDatabaseId = databaseId.Trim();
                updated = Normalize(updated, RegistryPath);
                ValidateSet(_companies.Select(c =>
                    string.Equals(c.Id, profile.Id, StringComparison.Ordinal)
                        ? updated : c).ToList());
                return ReplaceLocked(profile, updated);
            }
        }

        /// <summary>فك ربط حساب المزامنة صراحة (قطع اتصال الشركة).</summary>
        public CompanyProfile ClearSyncBinding(string name)
        {
            string cleanName = ValidateName(name);
            lock (_gate)
            {
                CompanyProfile profile = Find(cleanName)
                    ?? throw new InvalidOperationException(
                        "لا توجد شركة مسجلة بهذا الاسم: " + cleanName);
                CompanyProfile updated = profile.Clone();
                updated.BoundSyncAccountId = null;
                return ReplaceLocked(profile, updated);
            }
        }

        /// <summary>تثبيت هوية قاعدة الشركة بعد تهيئتها/اعتمادها.</summary>
        public CompanyProfile SetBoundDatabaseId(
            string name, string databaseId)
        {
            string cleanName = ValidateName(name);
            if (string.IsNullOrWhiteSpace(databaseId))
                throw new ArgumentException(
                    "هوية قاعدة الشركة لا يمكن أن تكون فارغة.",
                    nameof(databaseId));
            lock (_gate)
            {
                CompanyProfile profile = Find(cleanName)
                    ?? throw new InvalidOperationException(
                        "لا توجد شركة مسجلة بهذا الاسم: " + cleanName);
                if (!string.IsNullOrWhiteSpace(profile.BoundDatabaseId)
                    && !string.Equals(profile.BoundDatabaseId,
                        databaseId.Trim(), StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "قاعدة الشركة «" + profile.Name + "» مربوطة أصلًا "
                        + "بهوية أخرى؛ رفض استبدالها صامتًا حتى لا "
                        + "تزامن قاعدة غريبة باسمها.");
                CompanyProfile updated = profile.Clone();
                updated.BoundDatabaseId = databaseId.Trim();
                ValidateSet(_companies.Select(c =>
                    string.Equals(c.Id, profile.Id, StringComparison.Ordinal)
                        ? updated : c).ToList());
                return ReplaceLocked(profile, updated);
            }
        }

        /// <summary>
        /// تسجيل المكتب الحالي شركةً أولى بمساراته القائمة
        /// حرفيًا (قاعدة/نسخ/ملفات عملاء/عقود/شعار/مزامنة
        /// TripleA التاريخية) دون نقل أي ملف، وجعلها الحالية.
        /// إن وُجدت شركات: الحالية يجب أن تطابق القاعدة الحية
        /// وإلا فشل مغلق (انقسام سجل/إعدادات)، وغياب الحالية
        /// مع شركة تطابق الحية يعتمدها، وغير ذلك فشل مغلق.
        /// لا يغيّر AppSettings ولا يحفظه: اللقطة منه فقط.
        /// </summary>
        public CompanyRegistrationResult EnsureCurrentOfficeRegistered(
            ICompanyDatabaseSettings settings, string liveDatabasePath)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));
            AppSettings appSettings = settings.Settings
                ?? throw new InvalidOperationException(
                    "واجهة إعدادات الشركة لم ترجع AppSettings صالحًا.");
            if (string.IsNullOrWhiteSpace(liveDatabasePath)
                || !Path.IsPathFullyQualified(liveDatabasePath.Trim()))
                throw new ArgumentException(
                    "مسار القاعدة الحية يجب أن يكون محليًا كاملًا:\n"
                    + liveDatabasePath, nameof(liveDatabasePath));
            string livePath = Path.GetFullPath(liveDatabasePath.Trim());

            lock (_gate)
            {
                if (_companies.Count > 0)
                {
                    if (_currentCompanyName != null)
                    {
                        CompanyProfile current = Find(_currentCompanyName)!;
                        if (!PathsEqual(current.DatabasePath, livePath))
                            throw new InvalidOperationException(
                                "سجل الشركات يسمي «" + current.Name
                                + "» حالية بقاعدة:\n" + current.DatabasePath
                                + "\nلكن القاعدة الحية المعتمدة:\n" + livePath
                                + "\nتوقف صريح: أعد تشغيل البرنامج بعد "
                                + "تبديل الشركة، أو أصلح الانقسام يدويًا؛ "
                                + "لن تُسجَّل شركة فوق أخرى صامتًا.");
                        return new CompanyRegistrationResult(
                            current.Clone(), Created: false,
                            AdoptedAsCurrent: false);
                    }

                    List<CompanyProfile> matches = _companies
                        .Where(c => PathsEqual(c.DatabasePath, livePath))
                        .ToList();
                    if (matches.Count != 1)
                        throw new InvalidOperationException(
                            "توجد شركات مسجلة بلا شركة حالية، ولا تطابق "
                            + "واحدة منها القاعدة الحية:\n" + livePath
                            + "\nاختر الشركة الحالية صراحة من واجهة "
                            + "الشركات ثم أعد التشغيل.");
                    CompanyProfile adopted = matches[0].Clone();
                    adopted.LastUsedAtUtc = DateTime.UtcNow;
                    CompanyProfile saved = ReplaceLocked(matches[0],
                        adopted, updateCurrentName: adopted.Name);
                    return new CompanyRegistrationResult(
                        saved, Created: false, AdoptedAsCurrent: true);
                }

                string folder = ValidateDatabaseFolderPath(
                    Path.GetDirectoryName(livePath));
                string officeName = string.IsNullOrWhiteSpace(
                        appSettings.CompanyName)
                    ? "المكتب الحالي" : appSettings.CompanyName.Trim();
                var first = new CompanyProfile
                {
                    Id = Guid.NewGuid().ToString("D"),
                    Name = officeName,
                    DatabaseFolderPath = folder,
                    DatabaseFileName = Path.GetFileName(livePath),
                    CreatedAtUtc = DateTime.UtcNow,
                    LastUsedAtUtc = DateTime.UtcNow,
                    IsLegacyFirstCompany = true,
                    SyncFolderPath = AppProfile.RoamingPath("TripleA"),
                    RemoteFolderName = "TripleA",
                };
                CaptureInto(first, appSettings, captureDatabaseLocation: false);
                first = Normalize(first, RegistryPath);
                ValidateSet(new List<CompanyProfile> { first });

                List<CompanyProfile> previous = _companies;
                string? previousCurrent = _currentCompanyName;
                _companies = new List<CompanyProfile> { first };
                _currentCompanyName = first.Name;
                try { Save(); }
                catch
                {
                    _companies = previous;
                    _currentCompanyName = previousCurrent;
                    throw;
                }
                return new CompanyRegistrationResult(
                    first.Clone(), Created: true, AdoptedAsCurrent: true);
            }
        }

        /// <summary>
        /// تبديل الشركة الحالية: التقاط إعدادات الخارجة،
        /// تطبيق لقطة الداخلة كلها على AppSettings وحفظها،
        /// وتحديث السجل — بتراجع كامل عند أي فشل. قاعدة
        /// الداخلة يجب أن تكون موجودة مهيأة قبل التبديل
        /// (CompanyDatabaseInitializer) وإلا رفض مغلق بلا أي
        /// تغيير. يسري بعد إعادة تشغيل البرنامج.
        /// </summary>
        /// <param name="databaseExists">
        /// فحص وجود قاعدة الداخلة؛ null يعني File.Exists.
        /// الاختبارات تمرره حتى لا تنشئ ملفًا في مكان حقيقي.
        /// </param>
        public CompanyProfile SelectCurrent(
            string name, ICompanyDatabaseSettings settings,
            Func<string, bool>? databaseExists = null)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));
            AppSettings appSettings = settings.Settings
                ?? throw new InvalidOperationException(
                    "واجهة إعدادات الشركة لم ترجع AppSettings صالحًا.");
            string cleanName = ValidateName(name);
            Func<string, bool> exists = databaseExists ?? File.Exists;

            lock (_gate)
            {
                CompanyProfile target = Find(cleanName)
                    ?? throw new InvalidOperationException(
                        "لا توجد شركة مسجلة بهذا الاسم: " + cleanName);
                CompanyProfile normalizedTarget =
                    Normalize(target.Clone(), RegistryPath);
                if (!exists(normalizedTarget.DatabasePath))
                    throw new InvalidOperationException(
                        "قاعدة بيانات الشركة «" + target.Name
                        + "» غير موجودة بعد:\n"
                        + normalizedTarget.DatabasePath
                        + "\nهيّئ قاعدة الشركة أولًا (إنشاء شركة جديدة "
                        + "من واجهة الشركات) ثم بدّل إليها؛ لن يفتح "
                        + "البرنامج قاعدة فارغة صامتًا باسمها.");

                List<CompanyProfile> updatedCompanies =
                    BuildCompaniesAfterCaptureLocked(appSettings);
                CompanyProfile updatedTarget = updatedCompanies.Single(c =>
                    string.Equals(c.Id, target.Id, StringComparison.Ordinal));
                // لقطة الداخلة من السجل كما هي (لا من إعدادات
                // الخارجة)، وآخر استخدام الآن
                CompanyProfile targetSnapshot = updatedTarget.Clone();
                updatedTarget.LastUsedAtUtc = DateTime.UtcNow;
                ValidateSet(updatedCompanies);

                SettingsSnapshot before = SnapshotSettings(appSettings);
                ApplyTo(targetSnapshot, appSettings);

                if (!TrySave(settings, out string? saveError))
                {
                    RestoreSettings(appSettings, before);
                    throw new InvalidOperationException(
                        "تعذر حفظ إعدادات تبديل الشركة «" + target.Name + "»"
                        + (string.IsNullOrWhiteSpace(saveError)
                            ? string.Empty : ":\n" + saveError)
                        + "\nلم تتغير الشركة الحالية ولا إعداداتها المعتمدة.");
                }

                List<CompanyProfile> previousCompanies = _companies;
                string? previousCurrent = _currentCompanyName;
                _companies = updatedCompanies;
                _currentCompanyName = target.Name;
                try
                {
                    Save();
                }
                catch (Exception registryError)
                {
                    _companies = previousCompanies;
                    _currentCompanyName = previousCurrent;
                    RestoreSettings(appSettings, before);
                    string rollbackNote = string.Empty;
                    if (!TrySave(settings, out string? rollbackError))
                        rollbackNote = "\nوتنبيه: تعذرت أيضًا إعادة حفظ "
                            + "الإعدادات السابقة: " + rollbackError;
                    throw new InvalidOperationException(
                        "حُفظت إعدادات التبديل لكن تعذر حفظ سجل الشركات:\n"
                        + registryError.Message
                        + "\nأُرجعت الإعدادات للشركة السابقة حتى لا ينقسم "
                        + "السجل عن الإعدادات المعتمدة." + rollbackNote,
                        registryError);
                }
                return updatedCompanies.Single(c => string.Equals(
                    c.Id, target.Id, StringComparison.Ordinal)).Clone();
            }
        }

        /// <summary>
        /// نسخ الشركات بعد التقاط إعدادات الخارجة الحية
        /// وتطبيع الكل، بلا حفظ ولا تغيير حالة: نفس ما
        /// يبنيه SelectCurrent قبل فحص العزل، حتى يستطيع
        /// منسّق التبديل رفض عزل منكسر قبل تهيئة قاعدة
        /// الداخلة أو إنشاء أي مجلد لها.
        /// </summary>
        private List<CompanyProfile> BuildCompaniesAfterCaptureLocked(
            AppSettings appSettings)
        {
            List<CompanyProfile> updatedCompanies = _companies
                .Select(c => c.Clone()).ToList();
            CompanyProfile? outgoing = _currentCompanyName == null
                ? null : Find(_currentCompanyName);
            if (outgoing != null)
            {
                // حتى التبديل إلى الحالية نفسها يلتقط أولًا:
                // تطبيق لقطتها القديمة كان سيمحو تعديلات
                // إعدادات حية لم تُحفظ في السجل بعد
                CompanyProfile captured = updatedCompanies.Single(c =>
                    string.Equals(c.Id, outgoing.Id,
                        StringComparison.Ordinal));
                CaptureInto(captured, appSettings,
                    captureDatabaseLocation: true);
            }
            for (int i = 0; i < updatedCompanies.Count; i++)
                updatedCompanies[i] =
                    Normalize(updatedCompanies[i], RegistryPath);
            return updatedCompanies;
        }

        /// <summary>
        /// فحص عزل تبديل مقترح قبل أي كتابة: يلتقط إعدادات
        /// الخارجة في نسخ مؤقتة ويفحص المجموعة كلها بحل
        /// روابط المجلدات، ويرمي عند التداخل دون أن يمس
        /// السجل أو الإعدادات أو أي مجلد.
        /// </summary>
        internal void ValidateSelectCurrent(
            string name, ICompanyDatabaseSettings settings)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));
            AppSettings appSettings = settings.Settings
                ?? throw new InvalidOperationException(
                    "واجهة إعدادات الشركة لم ترجع AppSettings صالحًا.");
            string cleanName = ValidateName(name);
            lock (_gate)
            {
                if (Find(cleanName) == null)
                    throw new InvalidOperationException(
                        "لا توجد شركة مسجلة بهذا الاسم: " + cleanName);
                ValidateSet(
                    BuildCompaniesAfterCaptureLocked(appSettings));
            }
        }

        /// <summary>
        /// فحص شركة مرشحة كاملة (جذر ومجلدات خاصة ومزامنة
        /// واسم Drive وشعار) ضد المسجلة قبل تهيئة قاعدتها
        /// أو إنشاء مجلداتها، حتى لا تُكتب ملفات ثم يُرفض
        /// تسجيلها لتداخل كان معلومًا قبل الكتابة.
        /// </summary>
        internal void ValidateCandidateProfile(CompanyProfile candidate)
        {
            if (candidate == null)
                throw new ArgumentNullException(nameof(candidate));
            lock (_gate)
            {
                if (Find(ValidateName(candidate.Name)) != null)
                    throw new InvalidOperationException(
                        "توجد شركة مسجلة بهذا الاسم أصلًا: "
                        + candidate.Name.Trim());
                CompanyProfile normalized =
                    Normalize(candidate.Clone(), RegistryPath);
                ValidateSet(new List<CompanyProfile>(_companies)
                    { normalized });
            }
        }

        /// <summary>
        /// فحص مسار شعار مقترح لشركة مسجلة قبل نسخ أي ملف
        /// إليه: شعار داخل مجلدات شركة أخرى أو ملف شعارها
        /// نفسه (ولو عبر رابط) يُرفض قبل الكتابة فوقه.
        /// </summary>
        internal void ValidateLogoCandidate(
            string name, string logoPath)
        {
            string cleanName = ValidateName(name);
            lock (_gate)
            {
                CompanyProfile profile = Find(cleanName)
                    ?? throw new InvalidOperationException(
                        "لا توجد شركة مسجلة بهذا الاسم: " + cleanName);
                CompanyProfile updated = profile.Clone();
                updated.LogoPath = (logoPath ?? string.Empty).Trim();
                updated = Normalize(updated, RegistryPath);
                ValidateSet(_companies.Select(c =>
                    string.Equals(c.Id, profile.Id,
                        StringComparison.Ordinal) ? updated : c)
                    .ToList());
            }
        }

        private CompanyProfile ReplaceLocked(
            CompanyProfile existing, CompanyProfile updated,
            string? updateCurrentName = null)
        {
            List<CompanyProfile> previous = _companies;
            string? previousCurrent = _currentCompanyName;
            _companies = previous.Select(c => string.Equals(
                    c.Id, existing.Id, StringComparison.Ordinal)
                ? updated : c).ToList();
            if (updateCurrentName != null)
                _currentCompanyName = updateCurrentName;
            try { Save(); }
            catch
            {
                _companies = previous;
                _currentCompanyName = previousCurrent;
                throw;
            }
            return updated.Clone();
        }

        private static bool TrySave(
            ICompanyDatabaseSettings settings, out string? error)
        {
            try { return settings.TrySaveSettings(out error); }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        // ---------- التقاط/تطبيق لقطة إعدادات شركة ----------

        /// <summary>
        /// التقاط إعدادات الشركة الخارجة من AppSettings الحي
        /// إلى سجلها، حتى لا تضيع تعديلات صفحة الإعدادات ولا
        /// ترث الداخلة اسمها أو شعارها أو مجلداتها. مسارات
        /// فارغة للنسخ/العملاء/العقود لا تمحو المسجل (الإعدادات
        /// الحية تحملها دائمًا)، أما الشعار ووجهة النسخ الشامل
        /// والقوالب ففراغها اختيار صريح يُلتقط كما هو.
        /// </summary>
        private static void CaptureInto(
            CompanyProfile profile, AppSettings settings,
            bool captureDatabaseLocation)
        {
            if (captureDatabaseLocation
                && !string.IsNullOrWhiteSpace(settings.DatabasePath)
                && Path.IsPathFullyQualified(settings.DatabasePath.Trim()))
            {
                string livePath = Path.GetFullPath(
                    settings.DatabasePath.Trim());
                profile.DatabaseFolderPath =
                    Path.GetDirectoryName(livePath)
                    ?? profile.DatabaseFolderPath;
                profile.DatabaseFileName = Path.GetFileName(livePath);
            }

            profile.OfficeName = settings.CompanyName ?? string.Empty;
            profile.CompanyAddress = settings.CompanyAddress ?? string.Empty;
            profile.CompanyPhone = settings.CompanyPhone ?? string.Empty;
            profile.CompanyEmail = settings.CompanyEmail ?? string.Empty;
            profile.OfficeWhatsApp = settings.OfficeWhatsApp ?? string.Empty;
            profile.OfficeWebsite = settings.OfficeWebsite ?? string.Empty;
            profile.LogoPath = !string.IsNullOrWhiteSpace(settings.LogoPath)
                ? settings.LogoPath
                : settings.CompanyLogo ?? string.Empty;
            profile.FoundationCurrency =
                settings.FoundationCurrency ?? string.Empty;
            profile.FoundationLocale =
                settings.FoundationLocale ?? string.Empty;
            profile.FoundationDecimalPlaces =
                settings.FoundationDecimalPlaces;
            profile.FoundationDateFormat =
                settings.FoundationDateFormat ?? string.Empty;
            profile.ProfessionalName =
                settings.ProfessionalName ?? string.Empty;
            profile.ProfessionalTitle =
                settings.ProfessionalTitle ?? string.Empty;
            profile.ProfessionalRegistrationRef =
                settings.ProfessionalRegistrationRef ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(settings.BackupPath))
                profile.BackupFolderPath = settings.BackupPath;
            if (!string.IsNullOrWhiteSpace(settings.ClientFilesSavePath))
                profile.ClientFilesFolderPath =
                    settings.ClientFilesSavePath;
            if (!string.IsNullOrWhiteSpace(settings.ContractsPath))
                profile.ContractsFolderPath = settings.ContractsPath;
            profile.FullBackupDestinationPath =
                settings.FullBackupDestinationPath ?? string.Empty;

            profile.AutoBackup = settings.AutoBackup;
            profile.BackupIntervalIndex = settings.BackupIntervalIndex;
            profile.KeepLast10AutomaticBackups =
                settings.KeepLast10AutomaticBackups;
            profile.FullBackupScheduleEnabled =
                settings.FullBackupScheduleEnabled;
            profile.FullBackupIntervalDays =
                settings.FullBackupIntervalDays;
            profile.FullBackupKeepCount = settings.FullBackupKeepCount;
            profile.LastFullBackupUtc = settings.LastFullBackupUtc;
            profile.BackupEncryptionEnabled =
                settings.BackupEncryptionEnabled;
            profile.LastRestoreTrialUtc = settings.LastRestoreTrialUtc;
            profile.LastSuccessfulRestoreTrialUtc =
                settings.LastSuccessfulRestoreTrialUtc;
            profile.LastRestoreTrialBackupName =
                settings.LastRestoreTrialBackupName ?? string.Empty;
            profile.LastRestoreTrialSuccess =
                settings.LastRestoreTrialSuccess;
            profile.RestoreTrialIntervalDays =
                settings.RestoreTrialIntervalDays;

            profile.ExcelTemplatePaths = new[]
            {
                settings.ExcelFile1Path, settings.ExcelFile2Path,
                settings.ExcelFile3Path, settings.ExcelFile4Path,
                settings.ExcelFile5Path, settings.ExcelFile6Path,
                settings.ExcelFile7Path, settings.ExcelFile8Path,
                settings.ExcelFile9Path, settings.ExcelFile10Path,
                settings.ExcelFile11Path, settings.ExcelFile12Path,
            }.Select(p => p ?? string.Empty).ToArray();
            profile.WordTemplatePaths = new[]
            {
                settings.WordFile1Path, settings.WordFile2Path,
                settings.WordFile3Path,
            }.Select(p => p ?? string.Empty).ToArray();
        }

        private static void ApplyIdentityTo(
            CompanyProfile profile, AppSettings settings)
        {
            settings.CompanyName = profile.EffectiveOfficeName;
            settings.CompanyAddress = profile.CompanyAddress;
            settings.CompanyPhone = profile.CompanyPhone;
            settings.CompanyEmail = profile.CompanyEmail;
            settings.OfficeWhatsApp = profile.OfficeWhatsApp;
            settings.OfficeWebsite = profile.OfficeWebsite;
            settings.LogoPath = profile.LogoPath;
            settings.CompanyLogo = profile.LogoPath;
        }

        /// <summary>تطبيق لقطة الشركة الداخلة كلها على الإعدادات.</summary>
        private static void ApplyTo(
            CompanyProfile profile, AppSettings settings)
        {
            ApplyIdentityTo(profile, settings);
            settings.FoundationCurrency = profile.FoundationCurrency;
            settings.FoundationLocale = profile.FoundationLocale;
            settings.FoundationDecimalPlaces =
                profile.FoundationDecimalPlaces;
            settings.FoundationDateFormat =
                profile.FoundationDateFormat;
            settings.ProfessionalName = profile.ProfessionalName;
            settings.ProfessionalTitle = profile.ProfessionalTitle;
            settings.ProfessionalRegistrationRef =
                profile.ProfessionalRegistrationRef;
            settings.DatabasePath = profile.DatabasePath;
            settings.AllowCustomDatabasePath =
                DataMigration.IsCustomDatabasePath(
                    true, profile.DatabasePath,
                    DataMigration.DefaultDatabasePath);
            // قاعدة الداخلة مهيأة قبل التبديل، فلا تعود شاشة
            // أول تشغيل (التي تعرض تنزيل سحابة شركة أخرى)
            settings.FirstRunSetupCompleted = true;
            settings.ClientFilesSavePath =
                profile.EffectiveClientFilesFolderPath;
            settings.ContractsPath = profile.EffectiveContractsFolderPath;
            settings.BackupPath = profile.EffectiveBackupFolderPath;
            settings.FullBackupDestinationPath =
                profile.FullBackupDestinationPath;
            settings.AutoBackup = profile.AutoBackup;
            settings.BackupIntervalIndex = profile.BackupIntervalIndex;
            settings.KeepLast10AutomaticBackups =
                profile.KeepLast10AutomaticBackups;
            settings.FullBackupScheduleEnabled =
                profile.FullBackupScheduleEnabled;
            settings.FullBackupIntervalDays =
                profile.FullBackupIntervalDays;
            settings.FullBackupKeepCount = profile.FullBackupKeepCount;
            settings.LastFullBackupUtc = profile.LastFullBackupUtc;
            settings.BackupEncryptionEnabled =
                profile.BackupEncryptionEnabled;
            settings.LastRestoreTrialUtc = profile.LastRestoreTrialUtc;
            settings.LastSuccessfulRestoreTrialUtc =
                profile.LastSuccessfulRestoreTrialUtc;
            settings.LastRestoreTrialBackupName =
                profile.LastRestoreTrialBackupName;
            settings.LastRestoreTrialSuccess =
                profile.LastRestoreTrialSuccess;
            settings.RestoreTrialIntervalDays =
                profile.RestoreTrialIntervalDays;

            string[] excel = NormalizeTemplatePaths(
                profile.ExcelTemplatePaths, 12);
            settings.ExcelFile1Path = excel[0];
            settings.ExcelFile2Path = excel[1];
            settings.ExcelFile3Path = excel[2];
            settings.ExcelFile4Path = excel[3];
            settings.ExcelFile5Path = excel[4];
            settings.ExcelFile6Path = excel[5];
            settings.ExcelFile7Path = excel[6];
            settings.ExcelFile8Path = excel[7];
            settings.ExcelFile9Path = excel[8];
            settings.ExcelFile10Path = excel[9];
            settings.ExcelFile11Path = excel[10];
            settings.ExcelFile12Path = excel[11];
            string[] word = NormalizeTemplatePaths(
                profile.WordTemplatePaths, 3);
            settings.WordFile1Path = word[0];
            settings.WordFile2Path = word[1];
            settings.WordFile3Path = word[2];
        }

        /// <summary>لقطة حقول الإعدادات التي يمسها التبديل، للتراجع.</summary>
        private sealed class SettingsSnapshot
        {
            public string CompanyName = string.Empty;
            public string LogoPath = string.Empty;
            public string CompanyLogo = string.Empty;
            public string CompanyAddress = string.Empty;
            public string CompanyPhone = string.Empty;
            public string CompanyEmail = string.Empty;
            public string OfficeWhatsApp = string.Empty;
            public string OfficeWebsite = string.Empty;
            public string FoundationCurrency = string.Empty;
            public string FoundationLocale = string.Empty;
            public int FoundationDecimalPlaces;
            public string FoundationDateFormat = string.Empty;
            public string ProfessionalName = string.Empty;
            public string ProfessionalTitle = string.Empty;
            public string ProfessionalRegistrationRef = string.Empty;
            public string DatabasePath = string.Empty;
            public bool AllowCustomDatabasePath;
            public bool FirstRunSetupCompleted;
            public string ClientFilesSavePath = string.Empty;
            public string ContractsPath = string.Empty;
            public string BackupPath = string.Empty;
            public string FullBackupDestinationPath = string.Empty;
            public bool AutoBackup;
            public int BackupIntervalIndex;
            public bool KeepLast10AutomaticBackups;
            public bool FullBackupScheduleEnabled;
            public int FullBackupIntervalDays;
            public int FullBackupKeepCount;
            public DateTime? LastFullBackupUtc;
            public bool BackupEncryptionEnabled;
            public DateTime? LastRestoreTrialUtc;
            public DateTime? LastSuccessfulRestoreTrialUtc;
            public string LastRestoreTrialBackupName = string.Empty;
            public bool LastRestoreTrialSuccess;
            public int RestoreTrialIntervalDays;
            public string[] Excel = new string[12];
            public string[] Word = new string[3];
        }

        private static SettingsSnapshot SnapshotSettings(
            AppSettings settings)
        {
            var holder = new CompanyProfile();
            CaptureInto(holder, settings, captureDatabaseLocation: false);
            return new SettingsSnapshot
            {
                CompanyName = settings.CompanyName ?? string.Empty,
                LogoPath = settings.LogoPath ?? string.Empty,
                CompanyLogo = settings.CompanyLogo ?? string.Empty,
                CompanyAddress = holder.CompanyAddress,
                CompanyPhone = holder.CompanyPhone,
                CompanyEmail = holder.CompanyEmail,
                OfficeWhatsApp = holder.OfficeWhatsApp,
                OfficeWebsite = holder.OfficeWebsite,
                FoundationCurrency = holder.FoundationCurrency,
                FoundationLocale = holder.FoundationLocale,
                FoundationDecimalPlaces =
                    holder.FoundationDecimalPlaces,
                FoundationDateFormat = holder.FoundationDateFormat,
                ProfessionalName = holder.ProfessionalName,
                ProfessionalTitle = holder.ProfessionalTitle,
                ProfessionalRegistrationRef =
                    holder.ProfessionalRegistrationRef,
                DatabasePath = settings.DatabasePath ?? string.Empty,
                AllowCustomDatabasePath =
                    settings.AllowCustomDatabasePath,
                FirstRunSetupCompleted = settings.FirstRunSetupCompleted,
                ClientFilesSavePath =
                    settings.ClientFilesSavePath ?? string.Empty,
                ContractsPath = settings.ContractsPath ?? string.Empty,
                BackupPath = settings.BackupPath ?? string.Empty,
                FullBackupDestinationPath =
                    holder.FullBackupDestinationPath,
                AutoBackup = holder.AutoBackup,
                BackupIntervalIndex = holder.BackupIntervalIndex,
                KeepLast10AutomaticBackups =
                    holder.KeepLast10AutomaticBackups,
                FullBackupScheduleEnabled =
                    holder.FullBackupScheduleEnabled,
                FullBackupIntervalDays = holder.FullBackupIntervalDays,
                FullBackupKeepCount = holder.FullBackupKeepCount,
                LastFullBackupUtc = holder.LastFullBackupUtc,
                BackupEncryptionEnabled = holder.BackupEncryptionEnabled,
                LastRestoreTrialUtc = holder.LastRestoreTrialUtc,
                LastSuccessfulRestoreTrialUtc =
                    holder.LastSuccessfulRestoreTrialUtc,
                LastRestoreTrialBackupName =
                    holder.LastRestoreTrialBackupName,
                LastRestoreTrialSuccess = holder.LastRestoreTrialSuccess,
                RestoreTrialIntervalDays = holder.RestoreTrialIntervalDays,
                Excel = holder.ExcelTemplatePaths,
                Word = holder.WordTemplatePaths,
            };
        }

        private static void RestoreSettings(
            AppSettings settings, SettingsSnapshot snapshot)
        {
            settings.CompanyName = snapshot.CompanyName;
            settings.LogoPath = snapshot.LogoPath;
            settings.CompanyLogo = snapshot.CompanyLogo;
            settings.CompanyAddress = snapshot.CompanyAddress;
            settings.CompanyPhone = snapshot.CompanyPhone;
            settings.CompanyEmail = snapshot.CompanyEmail;
            settings.OfficeWhatsApp = snapshot.OfficeWhatsApp;
            settings.OfficeWebsite = snapshot.OfficeWebsite;
            settings.FoundationCurrency = snapshot.FoundationCurrency;
            settings.FoundationLocale = snapshot.FoundationLocale;
            settings.FoundationDecimalPlaces =
                snapshot.FoundationDecimalPlaces;
            settings.FoundationDateFormat =
                snapshot.FoundationDateFormat;
            settings.ProfessionalName = snapshot.ProfessionalName;
            settings.ProfessionalTitle = snapshot.ProfessionalTitle;
            settings.ProfessionalRegistrationRef =
                snapshot.ProfessionalRegistrationRef;
            settings.DatabasePath = snapshot.DatabasePath;
            settings.AllowCustomDatabasePath =
                snapshot.AllowCustomDatabasePath;
            settings.FirstRunSetupCompleted =
                snapshot.FirstRunSetupCompleted;
            settings.ClientFilesSavePath = snapshot.ClientFilesSavePath;
            settings.ContractsPath = snapshot.ContractsPath;
            settings.BackupPath = snapshot.BackupPath;
            settings.FullBackupDestinationPath =
                snapshot.FullBackupDestinationPath;
            settings.AutoBackup = snapshot.AutoBackup;
            settings.BackupIntervalIndex = snapshot.BackupIntervalIndex;
            settings.KeepLast10AutomaticBackups =
                snapshot.KeepLast10AutomaticBackups;
            settings.FullBackupScheduleEnabled =
                snapshot.FullBackupScheduleEnabled;
            settings.FullBackupIntervalDays =
                snapshot.FullBackupIntervalDays;
            settings.FullBackupKeepCount = snapshot.FullBackupKeepCount;
            settings.LastFullBackupUtc = snapshot.LastFullBackupUtc;
            settings.BackupEncryptionEnabled =
                snapshot.BackupEncryptionEnabled;
            settings.LastRestoreTrialUtc = snapshot.LastRestoreTrialUtc;
            settings.LastSuccessfulRestoreTrialUtc =
                snapshot.LastSuccessfulRestoreTrialUtc;
            settings.LastRestoreTrialBackupName =
                snapshot.LastRestoreTrialBackupName;
            settings.LastRestoreTrialSuccess =
                snapshot.LastRestoreTrialSuccess;
            settings.RestoreTrialIntervalDays =
                snapshot.RestoreTrialIntervalDays;
            string[] excel = NormalizeTemplatePaths(snapshot.Excel, 12);
            settings.ExcelFile1Path = excel[0];
            settings.ExcelFile2Path = excel[1];
            settings.ExcelFile3Path = excel[2];
            settings.ExcelFile4Path = excel[3];
            settings.ExcelFile5Path = excel[4];
            settings.ExcelFile6Path = excel[5];
            settings.ExcelFile7Path = excel[6];
            settings.ExcelFile8Path = excel[7];
            settings.ExcelFile9Path = excel[8];
            settings.ExcelFile10Path = excel[9];
            settings.ExcelFile11Path = excel[10];
            settings.ExcelFile12Path = excel[11];
            string[] word = NormalizeTemplatePaths(snapshot.Word, 3);
            settings.WordFile1Path = word[0];
            settings.WordFile2Path = word[1];
            settings.WordFile3Path = word[2];
        }

        // ---------- تطبيع وتحقق ----------

        private static CompanyProfile Normalize(
            CompanyProfile profile, string registryPath)
        {
            profile.Name = ValidateName(profile.Name);
            profile.DatabaseFolderPath = ValidateDatabaseFolderPath(
                profile.DatabaseFolderPath);
            profile.DatabaseFileName = ValidateDatabaseFileName(
                profile.DatabaseFileName);
            if (string.IsNullOrWhiteSpace(profile.Id))
                profile.Id = DeterministicId(
                    profile.Name, profile.DatabaseFolderPath);
            else
                profile.Id = profile.Id.Trim();

            profile.OfficeName = (profile.OfficeName ?? string.Empty).Trim();
            profile.CompanyAddress =
                (profile.CompanyAddress ?? string.Empty).Trim();
            profile.CompanyPhone =
                (profile.CompanyPhone ?? string.Empty).Trim();
            profile.CompanyEmail =
                (profile.CompanyEmail ?? string.Empty).Trim();
            profile.OfficeWhatsApp =
                (profile.OfficeWhatsApp ?? string.Empty).Trim();
            profile.OfficeWebsite =
                (profile.OfficeWebsite ?? string.Empty).Trim();
            profile.LogoPath = (profile.LogoPath ?? string.Empty).Trim();

            profile.BackupFolderPath = NormalizeSpecialFolder(
                profile.BackupFolderPath,
                Path.Combine(profile.DatabaseFolderPath, "Backup"),
                "مجلد نسخ الشركة");
            profile.ClientFilesFolderPath = NormalizeSpecialFolder(
                profile.ClientFilesFolderPath,
                Path.Combine(profile.DatabaseFolderPath, "ClientFiles"),
                "مجلد ملفات عملاء الشركة");
            profile.ContractsFolderPath = NormalizeSpecialFolder(
                profile.ContractsFolderPath,
                Path.Combine(profile.DatabaseFolderPath, "Contracts"),
                "مجلد عقود الشركة");
            profile.FullBackupDestinationPath =
                (profile.FullBackupDestinationPath ?? string.Empty).Trim();
            profile.LastRestoreTrialBackupName =
                (profile.LastRestoreTrialBackupName ?? string.Empty).Trim();
            profile.ExcelTemplatePaths = NormalizeTemplatePaths(
                profile.ExcelTemplatePaths, 12);
            profile.WordTemplatePaths = NormalizeTemplatePaths(
                profile.WordTemplatePaths, 3);

            if (string.IsNullOrWhiteSpace(profile.SyncFolderPath))
            {
                string registryDir =
                    Path.GetDirectoryName(registryPath) ?? string.Empty;
                profile.SyncFolderPath = Path.Combine(
                    registryDir, "company-sync", profile.Id);
            }
            profile.SyncFolderPath = NormalizeSpecialFolder(
                profile.SyncFolderPath, profile.SyncFolderPath,
                "مجلد مزامنة الشركة");

            if (string.IsNullOrWhiteSpace(profile.RemoteFolderName))
                profile.RemoteFolderName = profile.IsLegacyFirstCompany
                    ? "TripleA"
                    : "TripleA-" + profile.Id.Replace("-", string.Empty)
                        .Substring(0, Math.Min(8,
                            profile.Id.Replace("-", string.Empty).Length));
            profile.RemoteFolderName =
                ValidateRemoteFolderName(profile.RemoteFolderName);
            profile.BoundSyncAccountId =
                string.IsNullOrWhiteSpace(profile.BoundSyncAccountId)
                    ? null
                    : NormalizeAccountId(profile.BoundSyncAccountId);
            profile.BoundDatabaseId =
                string.IsNullOrWhiteSpace(profile.BoundDatabaseId)
                    ? null : profile.BoundDatabaseId.Trim();
            return profile;
        }

        private static string DeterministicId(string name, string folder)
        {
            // سجل schema 1 بلا معرف: اشتقاق ثابت من الاسم
            // والجذر حتى يستقر المعرف قبل أول حفظ schema 2
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(
                name.ToLowerInvariant() + "|"
                + folder.ToLowerInvariant()));
            byte[] bytes = hash.Take(16).ToArray();
            return new Guid(bytes).ToString("D");
        }

        private static string[] NormalizeTemplatePaths(
            string[]? paths, int count)
        {
            var result = new string[count];
            for (int i = 0; i < count; i++)
                result[i] = paths != null && i < paths.Length
                    ? (paths[i] ?? string.Empty).Trim()
                    : string.Empty;
            return result;
        }

        private static string NormalizeSpecialFolder(
            string? folder, string fallback, string label)
        {
            if (string.IsNullOrWhiteSpace(folder))
                folder = fallback;
            string trimmed = folder.Trim();
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal)
                || trimmed.StartsWith("//", StringComparison.Ordinal)
                || !Path.IsPathFullyQualified(trimmed))
                throw new ArgumentException(
                    label + " يجب أن يكون مجلدًا محليًا كاملًا لا شبكة:\n"
                    + trimmed);
            string fullPath = Path.GetFullPath(trimmed);
            string? pathRoot = Path.GetPathRoot(fullPath);
            string full = pathRoot != null && string.Equals(
                    fullPath, pathRoot, StringComparison.OrdinalIgnoreCase)
                ? fullPath
                : fullPath.TrimEnd(Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar);
            if (File.Exists(full))
                throw new ArgumentException(
                    label + " يشير إلى ملف قائم لا مجلد:\n" + full);
            return full.Length == 0 ? trimmed : full;
        }

        /// <summary>
        /// فحص مجموعة شركات كاملة: لا تشارك ولا تداخل في أي
        /// مجلد/شعار/حساب/هوية/مجلد Drive بين شركتين، ولا
        /// مجلد خاص يبتلع جذر شركته أو يتداخل مع خاص آخر لها.
        /// </summary>
        private static void ValidateSet(List<CompanyProfile> companies)
        {
            void Unique(string label, Func<CompanyProfile, string?> key,
                StringComparison comparison)
            {
                var seen = new Dictionary<string, string>(StringComparer.FromComparison(comparison));
                foreach (CompanyProfile company in companies)
                {
                    string? value = key(company);
                    if (string.IsNullOrWhiteSpace(value))
                        continue;
                    if (seen.TryGetValue(value, out string? other))
                        throw new InvalidOperationException(
                            label + " «" + value + "» مسجل للشركتين «"
                            + other + "» و«" + company.Name
                            + "»؛ كل شركة لها عزلها المستقل.");
                    seen[value] = company.Name;
                }
            }

            Unique("اسم الشركة", c => c.Name,
                StringComparison.OrdinalIgnoreCase);
            Unique("معرف الشركة", c => c.Id,
                StringComparison.OrdinalIgnoreCase);
            Unique("اسم مجلد Drive", c => c.RemoteFolderName,
                StringComparison.OrdinalIgnoreCase);
            Unique("حساب المزامنة", c => c.BoundSyncAccountId,
                StringComparison.OrdinalIgnoreCase);
            Unique("هوية القاعدة", c => c.BoundDatabaseId,
                StringComparison.Ordinal);
            // ملف الشعار بمكانه الفعلي: رابطان مختلفان الشكل
            // إلى الملف نفسه مشاركة شعار لا استقلال
            Unique("ملف الشعار", c => ActualPathKey(c.LogoPath),
                StringComparison.OrdinalIgnoreCase);

            foreach (CompanyProfile company in companies)
                ValidateProfileFolders(company);

            for (int i = 0; i < companies.Count; i++)
            {
                for (int j = i + 1; j < companies.Count; j++)
                {
                    CompanyProfile a = companies[i];
                    CompanyProfile b = companies[j];
                    var aFolders = AllFolders(a);
                    var bFolders = AllFolders(b);
                    foreach ((string labelA, string pathA) in aFolders)
                        foreach ((string labelB, string pathB) in bFolders)
                            if (Overlaps(pathA, pathB))
                                throw new InvalidOperationException(
                                    labelA + " للشركة «" + a.Name + "»:\n"
                                    + pathA + "\nيتداخل مع " + labelB
                                    + " للشركة «" + b.Name + "»:\n" + pathB
                                    + "\nكل شركة لها مجلداتها المستقلة تمامًا.");
                    if (!string.IsNullOrWhiteSpace(a.LogoPath)
                        && bFolders.Any(f => IsSameOrInside(a.LogoPath, f.Path)))
                        throw new InvalidOperationException(
                            "شعار الشركة «" + a.Name
                            + "» داخل مجلدات الشركة «" + b.Name + "»:\n"
                            + a.LogoPath);
                    if (!string.IsNullOrWhiteSpace(b.LogoPath)
                        && aFolders.Any(f => IsSameOrInside(b.LogoPath, f.Path)))
                        throw new InvalidOperationException(
                            "شعار الشركة «" + b.Name
                            + "» داخل مجلدات الشركة «" + a.Name + "»:\n"
                            + b.LogoPath);
                }
            }
        }

        /// <summary>
        /// عزل مجلدات شركة واحدة داخليًا بحل الروابط: مجلد
        /// خاص لا يبتلع جذرها، والمزامنة خارج بياناتها،
        /// والخاصة لا تتداخل، ووجهة النسخ الشامل خارجها
        /// كلها. يُستدعى قبل إنشاء أي مجلد للشركة أيضًا،
        /// فلا تُكتب مجلدات ثم يُرفض العزل.
        /// </summary>
        internal static void ValidateProfileFolders(
            CompanyProfile company)
        {
            var specials = SpecialFolders(company);
            foreach ((string label, string path) in specials)
            {
                if (IsSameOrInside(company.DatabaseFolderPath, path))
                    throw new InvalidOperationException(
                        label + " للشركة «" + company.Name
                        + "» يبتلع مجلد بياناتها نفسه:\n" + path
                        + "\nاختر مجلدًا خاصًا لا يحتوي قاعدة الشركة.");
            }
            if (Overlaps(company.SyncFolderPath,
                    company.DatabaseFolderPath))
                throw new InvalidOperationException(
                    "مجلد مزامنة الشركة «" + company.Name
                    + "» يتداخل مع مجلد بياناتها:\n"
                    + company.SyncFolderPath
                    + "\nرمز المزامنة لا يعيش داخل بيانات الشركة "
                    + "حتى لا يدخل نسخة شاملة.");
            for (int i = 0; i < specials.Count; i++)
                for (int j = i + 1; j < specials.Count; j++)
                    if (Overlaps(specials[i].Path, specials[j].Path))
                        throw new InvalidOperationException(
                            specials[i].Label + " و" + specials[j].Label
                            + " للشركة «" + company.Name
                            + "» متداخلان:\n" + specials[i].Path
                            + "\n" + specials[j].Path);
            if (!string.IsNullOrWhiteSpace(
                    company.FullBackupDestinationPath)
                && Path.IsPathFullyQualified(
                    company.FullBackupDestinationPath))
            {
                string destination = company.FullBackupDestinationPath;
                if (Overlaps(destination, company.DatabaseFolderPath)
                    || specials.Any(s => Overlaps(destination, s.Path)))
                    throw new InvalidOperationException(
                        "وجهة النسخ الشامل للشركة «" + company.Name
                        + "» داخل مجلدات بياناتها:\n" + destination
                        + "\nاختر وجهة خارج مجلدات الشركة حتى لا "
                        + "تنسخ النسخة نفسها.");
            }
        }

        private static string? ActualPathKey(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return path;
            try
            {
                return DataMigration.ResolveActualPath(path.Trim());
            }
            catch
            {
                return path.Trim();
            }
        }

        private static List<(string Label, string Path)> SpecialFolders(
            CompanyProfile company) => new()
            {
                ("مجلد النسخ", company.EffectiveBackupFolderPath),
                ("مجلد ملفات العملاء",
                    company.EffectiveClientFilesFolderPath),
                ("مجلد العقود", company.EffectiveContractsFolderPath),
                ("مجلد المزامنة", company.SyncFolderPath),
            };

        private static List<(string Label, string Path)> AllFolders(
            CompanyProfile company)
        {
            var folders = new List<(string, string)>
            {
                ("مجلد البيانات", company.DatabaseFolderPath),
            };
            folders.AddRange(SpecialFolders(company));
            if (!string.IsNullOrWhiteSpace(company.FullBackupDestinationPath)
                && Path.IsPathFullyQualified(
                    company.FullBackupDestinationPath))
                folders.Add(("وجهة النسخ الشامل",
                    company.FullBackupDestinationPath));
            return folders;
        }

        /// <summary>
        /// داخل/يساوي بالمكان الفعلي بعد حل روابط
        /// junction/symlink في كل مقطع موجود من الطرفين،
        /// لا بالمقارنة المعجمية: مجلد شكله مستقل وفعله
        /// داخل شركة أخرى تداخل كامل. فشل الحل رفض صريح
        /// بسبب واضح (فشل مغلق) فلا يُعتمد عزل غير مثبت
        /// ولا يُبلَّغ تداخلًا وهو تعذر إثبات.
        /// </summary>
        internal static bool IsSameOrInside(string candidate, string parent)
        {
            try
            {
                return PathsEqualOrInsideResolved(candidate, parent);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "تعذر إثبات عزل مجلدات الشركات بحل روابط "
                    + "المسارات:\n" + candidate + "\n" + parent
                    + "\nتحقق أن القرص متصل وأن لك صلاحية "
                    + "الوصول للمجلدين ثم أعد المحاولة؛ لن "
                    + "يُعتمد عزل غير مثبت.", ex);
            }
        }

        private static bool PathsEqualOrInsideResolved(
            string candidate, string parent)
        {
            string child = DataMigration.ResolveActualPath(candidate);
            string root = DataMigration.ResolveActualPath(parent);
            return string.Equals(child, root,
                    StringComparison.OrdinalIgnoreCase)
                || child.StartsWith(
                    root.EndsWith(
                        Path.DirectorySeparatorChar.ToString(),
                        StringComparison.Ordinal)
                        ? root
                        : root + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase);
        }

        internal static bool Overlaps(string first, string second) =>
            IsSameOrInside(first, second) || IsSameOrInside(second, first);

        private static bool PathsEqual(string first, string second) =>
            DataMigration.PathsEqualActual(first, second);

        private CompanyProfile? Find(string name) =>
            _companies.FirstOrDefault(c => string.Equals(
                c.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// فحص مرشح شركة جديدة قبل أي إنشاء ملفات: اسم/مجلد
        /// صالحان ولا تداخل مع مجلدات شركة مسجلة، حتى لا
        /// تُهيَّأ قاعدة داخل عزل شركة أخرى ثم يُرفض تسجيلها.
        /// </summary>
        internal static string ValidateCandidateFolder(
            string name, string databaseFolderPath,
            IReadOnlyList<CompanyProfile> existing)
        {
            ValidateName(name);
            string folder = ValidateDatabaseFolderPath(databaseFolderPath);
            foreach (CompanyProfile company in existing)
                foreach ((string label, string path) in AllFolders(company))
                    if (Overlaps(folder, path))
                        throw new InvalidOperationException(
                            "مجلد الشركة الجديدة يتداخل مع " + label
                            + " للشركة «" + company.Name + "»:\n" + path
                            + "\nاختر مجلد بيانات مستقلًا تمامًا عن "
                            + "كل الشركات المسجلة.");
            return folder;
        }

        private static string ValidateName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException(
                    "اسم الشركة لا يمكن أن يكون فارغًا.", nameof(name));
            return name.Trim();
        }

        private static string ValidateDatabaseFileName(string? fileName)
        {
            string clean = string.IsNullOrWhiteSpace(fileName)
                ? AppProfile.DatabaseFileName : fileName.Trim();
            if (!string.Equals(Path.GetFileName(clean), clean,
                    StringComparison.Ordinal)
                || !clean.EndsWith(".db", StringComparison.OrdinalIgnoreCase)
                || clean.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException(
                    "اسم ملف قاعدة الشركة يجب أن يكون اسم ملف .db "
                    + "داخل مجلدها فقط:\n" + clean);
            return clean;
        }

        private static string NormalizeAccountId(string accountId)
        {
            string clean = accountId.Trim();
            return clean.Contains('@')
                ? clean.ToLowerInvariant() : clean;
        }

        private static string ValidateAccountId(string? accountId)
        {
            if (string.IsNullOrWhiteSpace(accountId)
                || accountId.Trim().Any(char.IsWhiteSpace)
                || accountId.Trim().Length < 3)
                throw new ArgumentException(
                    "معرف حساب المزامنة غير صالح؛ الربط يحتاج معرف "
                    + "حساب Google المؤكد لا اسمًا حرًا.",
                    nameof(accountId));
            return NormalizeAccountId(accountId);
        }

        private static string ValidateRemoteFolderName(string? name)
        {
            string clean = (name ?? string.Empty).Trim();
            if (clean.Length == 0 || clean.Length > 100
                || clean is "." or ".."
                || clean.IndexOfAny(new[]
                    { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
                throw new ArgumentException(
                    "اسم مجلد الشركة على Drive غير صالح:\n" + clean);
            return clean;
        }

        /// <summary>
        /// مجلد بيانات صالح: محلي مطلق كامل، لا شبكة UNC ولا
        /// نسبي ولا مجرد جذر قرص، ولا ملف قائم مكانه. نقي.
        /// </summary>
        private static string ValidateDatabaseFolderPath(string? folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new ArgumentException(
                    "اختر مجلدًا محليًا لبيانات الشركة.", nameof(folder));
            string trimmed = folder.Trim();
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal)
                || trimmed.StartsWith("//", StringComparison.Ordinal))
                throw new ArgumentException(
                    "لا يمكن حفظ بيانات شركة في مجلد شبكة (UNC):\n"
                    + trimmed
                    + "\nاختر مجلدًا على قرص محلي في هذا الجهاز.",
                    nameof(folder));
            if (!Path.IsPathFullyQualified(trimmed))
                throw new ArgumentException(
                    "مجلد بيانات الشركة يجب أن يكون مسارًا محليًا كاملًا:\n"
                    + trimmed, nameof(folder));

            string full;
            try { full = Path.GetFullPath(trimmed); }
            catch (Exception ex)
            {
                throw new ArgumentException(
                    "تعذر فهم مجلد بيانات الشركة:\n" + trimmed
                    + "\n" + ex.Message, nameof(folder), ex);
            }

            string? root = Path.GetPathRoot(full);
            string withoutTrailing = full.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            if (root != null && string.Equals(withoutTrailing,
                    root.TrimEnd(Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    "اختر مجلدًا خاصًا بالشركة داخل القرص، لا جذر القرص نفسه:\n"
                    + full, nameof(folder));
            if (File.Exists(full))
                throw new ArgumentException(
                    "مسار مجلد بيانات الشركة يشير إلى ملف قائم لا مجلد:\n"
                    + full, nameof(folder));
            return withoutTrailing;
        }

        // ---------- الحفظ والتحميل ----------

        private sealed class RegistryDocument
        {
            public int SchemaVersion { get; set; } = CurrentSchemaVersion;
            public string? CurrentCompanyName { get; set; }
            public List<CompanyProfile> Companies { get; set; } = new();
        }

        private static RegistryDocument Load(string path)
        {
            if (!File.Exists(path))
                return new RegistryDocument();

            RegistryDocument? document;
            try
            {
                document = JsonSerializer.Deserialize<RegistryDocument>(
                    File.ReadAllText(path), JsonOptions);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException(
                    "ملف سجل الشركات تالف ولم يُمس:\n" + path
                    + "\n" + ex.Message
                    + "\nأصلح الملف أو انقله جانبًا ثم أعد المحاولة؛ "
                    + "لن يُصفَّر السجل صامتًا.", ex);
            }
            if (document == null || document.Companies == null)
                throw new InvalidDataException(
                    "ملف سجل الشركات فارغ المحتوى ولم يُمس:\n" + path);
            if (document.SchemaVersion > CurrentSchemaVersion
                || document.SchemaVersion < 1)
                throw new InvalidDataException(
                    "ملف سجل الشركات من إصدار غير مدعوم ("
                    + document.SchemaVersion + ") ولم يُمس:\n" + path);

            var companies = new List<CompanyProfile>();
            foreach (CompanyProfile company in document.Companies)
            {
                if (company == null)
                    throw new InvalidDataException(
                        "ملف سجل الشركات يحمل سطر شركة فارغًا ولم يُمس:\n"
                        + path);
                try
                {
                    // schema 1: اشتقاق الناقص (معرف/مجلدات/مزامنة)
                    // من الجذر؛ schema 2: نفس التطبيع والتحقق
                    companies.Add(Normalize(company, path));
                }
                catch (ArgumentException ex)
                {
                    throw new InvalidDataException(
                        "ملف سجل الشركات يحمل شركة غير صالحة ولم يُمس:\n"
                        + path + "\n" + ex.Message, ex);
                }
            }
            try { ValidateSet(companies); }
            catch (InvalidOperationException ex)
            {
                throw new InvalidDataException(
                    "ملف سجل الشركات يحمل شركات متداخلة العزل ولم يُمس:\n"
                    + path + "\n" + ex.Message, ex);
            }

            string? current = string.IsNullOrWhiteSpace(
                    document.CurrentCompanyName)
                ? null : document.CurrentCompanyName.Trim();
            if (current != null)
            {
                CompanyProfile? match = companies.FirstOrDefault(c =>
                    string.Equals(c.Name, current,
                        StringComparison.OrdinalIgnoreCase));
                if (match == null)
                    throw new InvalidDataException(
                        "ملف سجل الشركات يسمي شركة حالية غير مسجلة ("
                        + current + ") ولم يُمس:\n" + path);
                current = match.Name;
            }

            return new RegistryDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                CurrentCompanyName = current,
                Companies = companies,
            };
        }

        /// <summary>كتابة ذرية: ملف مؤقت بجانب السجل ثم استبدال.</summary>
        private void Save()
        {
            string? directory = Path.GetDirectoryName(RegistryPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var document = new RegistryDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                CurrentCompanyName = _currentCompanyName,
                Companies = _companies,
            };
            string tempPath = RegistryPath + "."
                + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath,
                    JsonSerializer.Serialize(document, JsonOptions));
                File.Move(tempPath, RegistryPath, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
                catch
                {
                    // بقايا مؤقتة بجانب السجل لا تفسد السجل نفسه
                }
            }
        }
    }
}
