using System.IO;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// تنسيق تعدد الشركات فوق السجل والمهيئ ومحول الإعدادات:
    /// تسجيل المكتب الحالي أولًا، إنشاء شركة جديدة مهيأة
    /// القاعدة قبل تسجيلها/التبديل إليها، والتبديل بعد
    /// إعادة فحص تهيئة الداخلة. لا نشر ولا بيانات حية هنا:
    /// كل عملية على مجلدات الشركات المسجلة وحدها، والتبديل
    /// يسري بعد إعادة تشغيل البرنامج.
    /// </summary>
    public sealed class CompanyWorkspaceService
    {
        private readonly CompanyProfileRegistry _registry;
        private readonly ICompanyDatabaseSettings _settings;
        private readonly CompanyDatabaseInitializer _initializer;
        private readonly Func<string> _liveDatabasePath;
        private readonly bool _live;

        public CompanyWorkspaceService(
            CompanyProfileRegistry registry,
            ICompanyDatabaseSettings settings,
            CompanyDatabaseInitializer? initializer = null,
            Func<string>? liveDatabasePath = null,
            bool live = false)
        {
            _registry = registry
                ?? throw new ArgumentNullException(nameof(registry));
            _settings = settings
                ?? throw new ArgumentNullException(nameof(settings));
            _initializer = initializer ?? new CompanyDatabaseInitializer();
            _liveDatabasePath = liveDatabasePath
                ?? (() => CompanySettingsAdapter.LiveDatabasePath);
            _live = live;
        }

        /// <summary>الربط الحي الافتراضي (سجل Roaming + إعدادات موحدة).</summary>
        public static CompanyWorkspaceService CreateLive() => new(
            new CompanyProfileRegistry(), new CompanySettingsAdapter(),
            live: true);

        private void RequireLegacyLocalCompaniesAllowed()
        {
            // إنتاج البيع: قاعدة PostgreSQL مستقلة لكل عميل
            // على سيرفر نديره، وتجهيز عميل/شركة عمل إداري
            // خادمي. إنشاء/تبديل ملفات SQLite محلية من جهاز
            // العميل ممنوع؛ يبقى المسار للتجريبي المعزول
            // واختبارات/استيراد قديم صريح فقط.
            if (_live && !AppProfile.IsTrial)
                throw new InvalidOperationException(
                    "الشركات في الإنتاج قواعد PostgreSQL على " +
                    "السيرفر المُدار؛ إنشاء أو تبديل قاعدة SQLite " +
                    "محلية معطّل. تواصل مع مسؤول السيرفر لتجهيز " +
                    "عميل أو شركة جديدة.");
        }

        public CompanyProfileRegistry Registry => _registry;

        /// <summary>
        /// تسجيل المكتب الحالي شركةً أولى بمساراته القائمة، أو
        /// التحقق أن الحالية المسجلة هي صاحبة القاعدة الحية.
        /// يُستدعى عند بدء التشغيل قبل أي مزامنة/تبديل.
        /// </summary>
        public CompanyRegistrationResult EnsureCurrentOfficeRegistered()
        {
            RequireLegacyLocalCompaniesAllowed();
            return _registry.EnsureCurrentOfficeRegistered(
                _settings, _liveDatabasePath());
        }

        /// <summary>
        /// إنشاء شركة جديدة: تهيئة قاعدتها ومجلداتها أولًا
        /// بمدير أول خاص بها، ثم تسجيلها بهوية قاعدتها
        /// المربوطة. مجلد يحمل قاعدة موجودة يُعتمد بعد فحصها
        /// (ومديرها القائم) بشرط ألا تكون هويتها مربوطة
        /// بشركة مسجلة أخرى. فشل التسجيل بعد التهيئة يترك
        /// قاعدة مهيأة غير مسجلة تعيد المحاولة اعتمادها.
        /// لا يبدّل الشركة الحالية.
        /// </summary>
        public CompanyProfile CreateCompany(
            string name, string databaseFolderPath,
            string? adminUsername = null,
            string? adminPassword = null)
        {
            RequireLegacyLocalCompaniesAllowed();
            // خطة 4 مهمة 39/40: إنشاء شركة سجل مديول
            // الإعدادات بصلاحية إدارتها في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Companies, "company",
                name?.Trim() ?? string.Empty, RecordAction.Create,
                AppPermission.ManageSettings);
            if (_registry.FindByName(name) != null)
                throw new InvalidOperationException(
                    "توجد شركة مسجلة بهذا الاسم أصلًا: " + name.Trim());

            // فحص قبل أي إنشاء: لا قاعدة تُهيَّأ داخل عزل
            // شركة مسجلة ثم يُرفض تسجيلها بعد لمس ملفاتها
            string folder = CompanyProfileRegistry
                .ValidateCandidateFolder(
                    name, databaseFolderPath, _registry.List());
            string candidateDbPath = Path.Combine(
                folder, AppProfile.DatabaseFileName);
            // قاعدة جديدة فعلًا تبدأ بتشفير النسخ مفعَّلًا
            // كالتثبيت الجديد؛ اعتماد قاعدة موجودة لا يقلب
            // قرار تشفير قائم صامتًا.
            bool isNewDatabase = !File.Exists(candidateDbPath);
            if (File.Exists(candidateDbPath))
            {
                string? existingId = CompanyDatabaseInitializer
                    .TryReadDatabaseIdentity(candidateDbPath);
                CompanyProfile? owner = existingId == null
                    ? null
                    : _registry.List().FirstOrDefault(c =>
                        string.Equals(c.BoundDatabaseId, existingId,
                            StringComparison.Ordinal));
                if (owner != null)
                    throw new InvalidOperationException(
                        "القاعدة في المجلد المختار مربوطة أصلًا "
                        + "بالشركة «" + owner.Name
                        + "»؛ لن تُسجَّل شركة ثانية فوق قاعدتها.");
            }

            string draftId = Guid.NewGuid().ToString("D");
            var draft = new CompanyProfile
            {
                Id = draftId,
                Name = name.Trim(),
                DatabaseFolderPath = folder,
                OfficeName = name.Trim(),
                BackupEncryptionEnabled = isNewDatabase,
                SyncFolderPath = _registry.DefaultSyncFolderFor(draftId),
                RemoteFolderName = "TripleA-"
                    + draftId.Replace("-", string.Empty).Substring(0, 8),
            };
            string? adminHash = null;
            if (!string.IsNullOrEmpty(adminPassword))
            {
                if (adminPassword.Length < 8)
                    throw new ArgumentException(
                        "كلمة سر مدير الشركة الجديدة يجب أن تكون "
                        + "8 أحرف على الأقل.", nameof(adminPassword));
                adminHash = PasswordHasher.HashPassword(adminPassword);
            }

            // عزل المرشحة كاملة (مجلدات خاصة ومزامنة واسم
            // Drive) ضد المسجلة قبل تهيئة قاعدتها: رفض
            // التداخل لا يأتي بعد كتابة مجلدات وقاعدة
            _registry.ValidateCandidateProfile(draft);

            CompanyDatabaseInitializationResult initialized =
                _initializer.EnsureInitialized(
                    draft, adminUsername, adminHash);

            CompanyProfile? identityOwner = _registry.List()
                .FirstOrDefault(c => string.Equals(
                    c.BoundDatabaseId, initialized.DatabaseId,
                    StringComparison.Ordinal));
            if (identityOwner != null)
                throw new InvalidOperationException(
                    "القاعدة في المجلد المختار مربوطة أصلًا بالشركة «"
                    + identityOwner.Name
                    + "»؛ لن تُسجَّل شركة ثانية فوق قاعدتها.");

            var initial = new CompanyProfile
            {
                Id = draftId,
                OfficeName = name.Trim(),
                BackupEncryptionEnabled = draft.BackupEncryptionEnabled,
                SyncFolderPath = draft.SyncFolderPath,
                RemoteFolderName = draft.RemoteFolderName,
                BoundDatabaseId = initialized.DatabaseId,
            };
            return _registry.Add(name, folder, initial);
        }

        /// <summary>
        /// التبديل إلى شركة مسجلة بعد إعادة فحص تهيئة قاعدتها
        /// (وجود/سلامة/هوية/مستخدمون) ثم تطبيق لقطتها على
        /// الإعدادات. يسري بعد إعادة تشغيل البرنامج؛ العملية
        /// الحالية تبقى على قاعدة شركتها المفتوحة، والمزامنة
        /// ممنوعة بين التبديل وإعادة التشغيل بحارس المزامنة.
        /// </summary>
        public CompanyProfile SwitchTo(string name)
        {
            RequireLegacyLocalCompaniesAllowed();
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Companies, "company",
                name?.Trim() ?? string.Empty, RecordAction.Edit,
                AppPermission.ManageSettings);
            CompanyProfile target = _registry.FindByName(name)
                ?? throw new InvalidOperationException(
                    "لا توجد شركة مسجلة بهذا الاسم: " + name.Trim());
            if (!File.Exists(target.DatabasePath))
                throw new InvalidOperationException(
                    "قاعدة بيانات الشركة «" + target.Name
                    + "» غير موجودة بعد:\n" + target.DatabasePath
                    + "\nهيّئها من إنشاء شركة جديدة بنفس الاسم "
                    + "والمجلد أولًا ثم بدّل إليها.");

            // فحص عزل التبديل (بما فيه ما التُقط من إعدادات
            // الخارجة الحية) قبل تهيئة الداخلة: تداخل
            // معلوم يُرفض قبل إنشاء مجلداتها أو ترحيل
            // قاعدتها، لا بعد الكتابة فيها
            _registry.ValidateSelectCurrent(target.Name, _settings);

            CompanyDatabaseInitializationResult initialized =
                _initializer.EnsureInitialized(target);
            if (!string.Equals(initialized.DatabaseId,
                    target.BoundDatabaseId, StringComparison.Ordinal))
                _registry.SetBoundDatabaseId(
                    target.Name, initialized.DatabaseId);

            return _registry.SelectCurrent(target.Name, _settings);
        }

        /// <summary>
        /// اختيار شعار لشركة: يُنسخ إلى مجلد شعارها وحدها ثم
        /// تُحدَّث هويتها في السجل (والإعدادات إن كانت الحالية).
        /// </summary>
        public CompanyProfile SetCompanyLogo(
            string name, string sourceLogoPath)
        {
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Companies, "company-logo",
                name?.Trim() ?? string.Empty, RecordAction.Edit,
                AppPermission.ManageSettings);
            CompanyProfile company = _registry.FindByName(name)
                ?? throw new InvalidOperationException(
                    "لا توجد شركة مسجلة بهذا الاسم: " + name.Trim());
            // عزل وجهة الشعار ضد الشركات الأخرى قبل النسخ:
            // وجهة هي شعار شركة أخرى أو داخل مجلداتها
            // تُرفض قبل الكتابة فوق ملفها
            string destination = CompanyDatabaseInitializer
                .LogoDestinationFor(company, sourceLogoPath);
            _registry.ValidateLogoCandidate(
                company.Name, destination);
            string logoPath = CompanyDatabaseInitializer
                .CopyLogoIntoCompany(company, sourceLogoPath);
            bool isCurrent = string.Equals(company.Name,
                _registry.CurrentCompanyName,
                StringComparison.OrdinalIgnoreCase);
            return _registry.UpdateIdentity(
                company.Name, company.EffectiveOfficeName,
                company.CompanyAddress, company.CompanyPhone,
                company.CompanyEmail, company.OfficeWhatsApp,
                company.OfficeWebsite, logoPath,
                isCurrent ? _settings : null);
        }
    }
}
