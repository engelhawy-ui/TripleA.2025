using System.IO;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// اختيار مكان قاعدة البيانات (أمر الباشمهندس): شاشة أول تشغيل
    /// تعرض المكان الافتراضي وتسمح باختيار مجلد آخر، والاختيار
    /// يُحفظ في الإعدادات الموحدة (DatabasePath +
    /// AllowCustomDatabasePath) قبل إنشاء القاعدة أو تنزيلها من
    /// السحابة، فيقرأه البرنامج كله من مصدره الواحد
    /// DataMigration.GetDatabasePath — AppDbContext والمزامنة
    /// والنسخ الاحتياطي وكل مستهلك آخر يمرّ به أصلًا، فلا مسار
    /// جانبيًا يفتح قاعدة أخرى.
    ///
    /// حدود صريحة:
    /// - أول تثبيت يسأل عن المكان دائمًا، حتى الحزمة البرتابل:
    ///   الافتراضي المعروض مجلد بيانات النسخة الحالية (TrialData
    ///   للبرتابل) والمستخدم يختار أي مجلد محلي آخر، فيعمل
    ///   البرنامج كله منه مباشرة — لا مكان مربوط سلفًا. وتغيير
    ///   المكان من الإعدادات بعد التثبيت ينعكس على البرنامج كله
    ///   لأنه يغيّر هذا المصدر الواحد نفسه.
    /// - لا مجلد شبكة UNC ولا مسار نسبي، ولا داخل مجلد تثبيت
    ///   النسخة المثبتة (التحديث قد يستبدل ملفاته)؛ البرتابل
    ///   مستثنى لأن مجلد برنامجه مجلد المستخدم المحمول نفسه.
    /// - إلغاء شاشة أول تشغيل أو فشل تنزيل السحابة بعد اختيار
    ///   مكان لا يقفل البرنامج: ما لم يكتمل الإعداد الأول فعلًا
    ///   (FirstRunSetupCompleted) يعود بدء التشغيل لشاشة الإعداد
    ///   بالمكان المختار معبّأً، بدل رسالة «القاعدة مفقودة» بلا
    ///   مخرج. بعد اكتمال الإعداد يبقى حارس القاعدة المفقودة كما
    ///   هو: توقف صريح، لا قاعدة فارغة صامتة.
    /// </summary>
    public static class DatabaseLocationService
    {
        public const string DatabaseFileName = AppProfile.DatabaseFileName;

        /// <summary>مجلد المكان الافتراضي المعروض في أول تشغيل.</summary>
        public static string DefaultFolder =>
            Path.GetDirectoryName(DataMigration.DefaultDatabasePath)
            ?? DataMigration.DefaultDatabasePath;

        /// <summary>
        /// المسار الحي الفعلي من إعدادات معطاة دون أي أثر جانبي
        /// (لا ترحيل مسار قديم): مخصص مفعَّل مختلف عن الافتراضي
        /// يعني المخزن، وغير ذلك الافتراضي — نفس قاعدة
        /// DataMigration.GetCustomDatabasePath.
        /// </summary>
        public static string EffectivePath(AppSettings settings) =>
            DataMigration.IsCustomDatabasePath(
                    settings.AllowCustomDatabasePath, settings.DatabasePath,
                    DataMigration.DefaultDatabasePath)
                ? settings.DatabasePath.Trim()
                : DataMigration.DefaultDatabasePath;

        /// <summary>
        /// تحويل مجلد مختار إلى مسار ملف القاعدة داخله مع رفض
        /// صريح لما لا يصلح: فارغ/نسبي/شبكة UNC/داخل مجلد
        /// التثبيت. نقي: لا ينشئ مجلدًا ولا ملفًا.
        /// </summary>
        public static bool TryResolveFolderChoice(
            string? folder, string? installFolder,
            out string databasePath, out string error) =>
            TryResolveFolderChoice(folder, installFolder,
                allowInsideInstallFolder: false,
                out databasePath, out error);

        public static bool TryResolveFolderChoice(
            string? folder, string? installFolder,
            bool allowInsideInstallFolder,
            out string databasePath, out string error)
        {
            databasePath = string.Empty;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(folder))
            {
                error = "اختر مجلدًا لحفظ قاعدة البيانات، أو اترك المكان الافتراضي كما هو.";
                return false;
            }

            string trimmed = folder.Trim();
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal)
                || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                error = "لا يمكن حفظ قاعدة البيانات في مجلد شبكة (UNC):\n" + trimmed
                    + "\nاختر مجلدًا على قرص محلي في هذا الجهاز.";
                return false;
            }
            if (!Path.IsPathRooted(trimmed))
            {
                error = "مجلد قاعدة البيانات يجب أن يكون مسارًا محليًا كاملًا:\n" + trimmed;
                return false;
            }

            string fullFolder;
            try
            {
                fullFolder = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                error = "تعذر فهم مجلد قاعدة البيانات المختار:\n" + trimmed
                    + "\n" + ex.Message;
                return false;
            }

            if (!allowInsideInstallFolder
                && !string.IsNullOrWhiteSpace(installFolder))
            {
                // بالمكان الفعلي بعد حل الروابط لا بالشكل:
                // junction/symlink شكله خارج التثبيت وفعله
                // داخله كان يتسلل بالمقارنة المعجمية، ومجلد
                // التثبيت نفسه قد يكون رابطًا إلى مكانه الفعلي.
                // فشل الحل يُحسب داخلًا (فشل مغلق): لا اعتماد
                // لمكان لم يثبت أنه خارج التثبيت.
                if (DataMigration.IsPathInsideOrEqual(
                        fullFolder, installFolder.Trim()))
                {
                    error = "لا تُحفظ قاعدة البيانات داخل مجلد تثبيت البرنامج:\n"
                        + fullFolder
                        + "\nالتحديث أو إعادة التثبيت قد يستبدلان ملفات ذلك المجلد. "
                        + "اختر مجلدًا آخر خارجه، أو اترك المكان الافتراضي.";
                    return false;
                }
            }

            databasePath = Path.Combine(fullFolder, DatabaseFileName);
            return true;
        }

        /// <summary>
        /// نفس الفحص بمجلد برنامج النسخة الحالية: المثبتة ترفض
        /// داخل مجلد تثبيتها، والبرتابل يجوز له مجلد برنامجه
        /// المحمول (ومنه افتراضيه TrialData).
        /// </summary>
        public static bool TryResolveFolderChoice(
            string? folder, out string databasePath, out string error)
        {
            if (!TryResolveFolderChoice(
                    folder, AppContext.BaseDirectory,
                    allowInsideInstallFolder: AppProfile.IsPortableTrial,
                    out databasePath, out error))
                return false;
            // عزل التجربة عند الاختيار نفسه (أول تشغيل/إعدادات):
            // مجلد بيانات المكتب الحقيقي ليس مكانًا جديدًا للتجربة
            // بل قاعدة المكتب القائمة؛ الحارس المركزي في
            // DataMigration.GetDatabasePath يبقى خط الدفاع الأخير
            // لأي إعدادات منسوخة أو تبديل شركة.
            if (AppProfile.IsTrial
                && DataMigration.IsRealOfficeDatabasePath(databasePath))
            {
                error = "النسخة التجريبية معزولة ولا تستخدم قاعدة بيانات المكتب الحقيقية:\n"
                    + databasePath + "\n"
                    + "اختر مجلدًا جديدًا خارج مجلد بيانات المكتب لقاعدة التجربة.";
                databasePath = string.Empty;
                return false;
            }
            return true;
        }

        /// <summary>
        /// التأكد أن المجلد موجود وقابل للكتابة فعلًا قبل اعتماد
        /// الاختيار (ملف فحص مؤقت يُحذف فورًا)، حتى لا يُحفظ مكان
        /// يفشل إنشاء القاعدة فيه بعد إغلاق شاشة الإعداد.
        /// </summary>
        public static bool TryEnsureWritableFolder(
            string folder, out string error)
        {
            error = string.Empty;
            // الرفض قبل إنشاء المجلد لا بعده: مجلد داخل
            // تثبيت النسخة المثبتة أو داخل بيانات المكتب
            // الحقيقي من التجريبي (ولو عبر رابط) لا يُنشأ
            // ولا يُكتب فيه ملف فحص ثم يُرفض الاختيار
            if (!string.IsNullOrWhiteSpace(folder)
                && Path.IsPathFullyQualified(folder.Trim()))
            {
                string candidateDb = Path.Combine(
                    folder.Trim(), DatabaseFileName);
                if (AppProfile.IsTrial
                    && DataMigration.IsRealOfficeDatabasePath(
                        candidateDb))
                {
                    error = "النسخة التجريبية معزولة ولا تستخدم قاعدة بيانات المكتب الحقيقية:\n"
                        + candidateDb + "\n"
                        + "اختر مجلدًا جديدًا خارج مجلد بيانات المكتب لقاعدة التجربة.";
                    return false;
                }
                if (!AppProfile.IsPortableTrial
                    && DataMigration.IsPathInsideOrEqual(
                        folder.Trim(), AppContext.BaseDirectory))
                {
                    error = "لا تُحفظ قاعدة البيانات داخل مجلد تثبيت البرنامج:\n"
                        + folder.Trim()
                        + "\nالتحديث أو إعادة التثبيت قد يستبدلان ملفات ذلك المجلد. "
                        + "اختر مجلدًا آخر خارجه، أو اترك المكان الافتراضي.";
                    return false;
                }
            }
            string probe = Path.Combine(folder,
                ".triplea-write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(probe, "TRIPLE.A");
                File.Delete(probe);
                return true;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(probe)) File.Delete(probe); } catch (Exception cleanupEx) { System.Diagnostics.Trace.WriteLine($"DatabaseLocation probe cleanup: {cleanupEx.Message}"); }
                error = "تعذر الكتابة في مجلد قاعدة البيانات المختار:\n" + folder
                    + "\n" + ex.Message
                    + "\nاختر مجلدًا آخر تملك صلاحية الكتابة فيه، أو اترك المكان الافتراضي.";
                return false;
            }
        }

        /// <summary>
        /// اعتماد اختيار أول تشغيل في الإعدادات مع تحقق بإعادة
        /// القراءة: الحفظ وحده لا يكفي دليلًا، فلا نجاح معلن
        /// إلا إن طابق المخزون على القرص الاختيار. أي فشل يرجع
        /// بقيم الذاكرة لما قبل الاختيار.
        /// </summary>
        public static bool ApplyChoiceToSettings(
            AppSettings settings, string databasePath, string defaultPath,
            Func<bool> save, Func<AppSettings?> reload, out string error)
        {
            error = string.Empty;
            string? previousPath = settings.DatabasePath;
            bool previousAllowCustom = settings.AllowCustomDatabasePath;
            string fullPath = Path.GetFullPath(databasePath.Trim());

            settings.DatabasePath = fullPath;
            settings.AllowCustomDatabasePath =
                DataMigration.IsCustomDatabasePath(true, fullPath, defaultPath);

            bool saved;
            try { saved = save(); }
            catch { saved = false; }

            AppSettings? stored = null;
            if (saved)
            {
                try { stored = reload(); }
                catch { stored = null; }
            }

            bool verified = stored != null
                && !string.IsNullOrWhiteSpace(stored.DatabasePath)
                && string.Equals(
                    Path.GetFullPath(stored.DatabasePath.Trim()), fullPath,
                    StringComparison.OrdinalIgnoreCase)
                && stored.AllowCustomDatabasePath
                    == settings.AllowCustomDatabasePath;
            if (!verified)
            {
                settings.DatabasePath = previousPath ?? string.Empty;
                settings.AllowCustomDatabasePath = previousAllowCustom;
                error = "تعذر حفظ مكان قاعدة البيانات المختار في الإعدادات والتحقق منه:\n"
                    + fullPath
                    + "\nلم يتغير المكان المعتمد. أصلح سبب الحفظ ثم أعد المحاولة.";
                return false;
            }
            return true;
        }

        /// <summary>
        /// حارس بدء التشغيل لقاعدة مفقودة: يوقف البرنامج فقط إن
        /// كان الإعداد الأول اكتمل فعلًا من قبل (قاعدة مكتب قائمة
        /// اختفت)، لا إن كان أول تشغيل لم يكتمل بعد (إلغاء/فشل
        /// تنزيل/انقطاع قبل إنشاء القاعدة) — عندها تعود شاشة
        /// الإعداد ليكمل المستخدم اختياره.
        /// </summary>
        public static bool ShouldBlockForMissingDatabase(
            bool settingsExisted, bool databaseExists,
            bool firstRunSetupCompleted, bool hasPendingDownload) =>
            settingsExisted && !databaseExists
            && firstRunSetupCompleted && !hasPendingDownload;

        /// <summary>نفس الحارس لمسار مخصص مضبوط ملفه مفقود.</summary>
        public static bool ShouldBlockForMissingCustomDatabase(
            string? missingCustomPath, bool firstRunSetupCompleted,
            bool hasPendingDownload) =>
            missingCustomPath != null
            && firstRunSetupCompleted && !hasPendingDownload;

        /// <summary>
        /// تعليم اكتمال الإعداد الأول وحفظه. يُستدعى عند وجود
        /// قاعدة حية فعلًا (تثبيت قائم يُرحَّل علمه، أو قاعدة
        /// أول تشغيل أُنشئت/نُزّلت وطُبّقت ترحيلاتها). فشل الحفظ
        /// لا يوقف التشغيل: العلم يُعاد تعليمه في التشغيل التالي
        /// ما دامت القاعدة موجودة.
        /// </summary>
        public static bool MarkSetupCompleted(
            AppSettings settings, Func<bool> save)
        {
            if (settings.FirstRunSetupCompleted)
                return true;
            settings.FirstRunSetupCompleted = true;
            try
            {
                if (save())
                    return true;
            }
            catch
            {
                // يسقط للرجوع أدناه
            }
            settings.FirstRunSetupCompleted = false;
            return false;
        }

        /// <summary>تعليم الاكتمال في إعدادات الجلسة الحالية وحفظها.</summary>
        public static bool MarkSetupCompleted() =>
            MarkSetupCompleted(
                SettingsManager.CurrentSettings,
                () => SettingsManager.TrySaveSettings(out _));
    }
}
