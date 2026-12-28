using System.IO;
using System.Windows; // لـ MessageBox
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    public static class SettingsManager
    {
        private static readonly string SettingsFolderPath = AppProfile.RoamingPath("SimpleAccountingAppNew");
        private static readonly string SettingsFilePath = Path.Combine(SettingsFolderPath, "appsettings.json");

        public static AppSettings CurrentSettings { get; private set; } = new(); // تهيئة مبدئية بقيم افتراضية

        // فشل تحميل الإعدادات (تلف الملف مثلًا) محفوظ من المهيئ
        // الساكن: لا يُبتلع بقيم افتراضية، وأي LoadSettings صريح
        // بعده يعيد المحاولة ويرمي، وأي SaveSettings قبله مرفوض
        // حتى لا تُكتب قيم افتراضية فوق ملف قابل للإصلاح/مستعاد.
        private static Exception? _loadFailure;

        /// <summary>هل فشل آخر تحميل للإعدادات (تلف ملف مثلًا)؟</summary>
        public static bool HasLoadFailure => _loadFailure != null;

        // حدث للإشعار بتغيير الإعدادات
        public static event EventHandler? SettingsChanged;

        static SettingsManager()
        {
            // تأكد من وجود مجلد الإعدادات أولاً
            if (!Directory.Exists(SettingsFolderPath))
            {
                Directory.CreateDirectory(SettingsFolderPath);
            }

            try
            {
                LoadSettings();
                EnsureDefaultPathsExist();
            }
            catch
            {
                // لا رمي من المهيئ الساكن (يسمّم النوع كله) ولا قيم
                // افتراضية صامتة: الفشل محفوظ في _loadFailure وبدء
                // التشغيل يستدعي LoadSettings صراحة فيوقف بالرسالة.
            }
        }

        /// <summary>
        /// تحميل الإعدادات من المصدر الموحد. تلف الملف يرمي
        /// CorruptSettingsException يسمي مساره — لا قيم افتراضية
        /// صامتة تفتح قاعدة افتراضية فارغة. بدء التشغيل يوقف
        /// البرنامج بالرسالة؛ والمحاولة تُعاد كل استدعاء حتى ينجح
        /// التحميل بعد إصلاح الملف دون إعادة تشغيل قسرية للاختبار.
        /// </summary>
        public static void LoadSettings()
        {
            try
            {
                // مصدر واحد: الملف المعتمد، مع ترحيل أي قيم من الملف
                // القديم الذي كانت تقرأه النسخ والمزامنة (انظر UnifiedSettingsStore)
                CurrentSettings = UnifiedSettingsStore.Load();
                _loadFailure = null;

                // تأكيد القيم الافتراضية إذا كانت فارغة بعد التحميل
                if (string.IsNullOrEmpty(CurrentSettings.CompanyName))
                    CurrentSettings.CompanyName = "اسم المكتب الافتراضي";
                if (string.IsNullOrEmpty(CurrentSettings.ClientFilesSavePath))
                    CurrentSettings.ClientFilesSavePath = AppProfile.DocumentsPath("SimpleAccountingAppClientFiles");

                // fix6 (🔴-2): لا يُنسخ أي ملف قاعدة ولا يُعاد كتابة المسار تلقائياً.
                // المسار المخزن يُستخدم كما هو حتى لو كان خارج LocalAppData؛
                // أي نقل يجب أن يتم بقرار صريح من المستخدم.
                if (!string.IsNullOrEmpty(CurrentSettings.DatabasePath) && !IsDatabasePathValid(CurrentSettings.DatabasePath))
                {
                    AppDialogs.Show("مسار قاعدة البيانات المخزن غير معتاد وسيُستخدم كما هو دون نقله:\n" + CurrentSettings.DatabasePath,
                        "مسار قاعدة بيانات مخصص", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                _loadFailure = ex;
                throw;
            }
            PushOfficeContact();
        }

        /// <summary>
        /// إعادة تحميل الإعدادات من القرص فوق ذاكرة الجلسة — واجبة
        /// بعد استعادة نسخة شاملة كتبت appsettings.json المستعاد:
        /// بلا إعادة تحميل كان أول SaveSettings لاحق (إصلاح مسار
        /// الشعار مثلًا) يكتب إعدادات الذاكرة البائتة فوق المستعادة
        /// فيمحوها. تلف المستعاد يرمي صراحة ولا يُكتب فوقه شيء.
        /// </summary>
        public static void ReloadSettingsFromDisk()
        {
            LoadSettings();
            EnsureDefaultPathsExist();
            SettingsChanged?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>
        /// اعتماد إعدادات كُتبت عبر الواجهة القديمة (Settings.SettingsManager)
        /// حتى تبقى CurrentSettings هي نفس ما على القرص دائمًا.
        /// </summary>
         // دفع واتساب/موقع المكتب لخدمة معلومات الشركة حتى تقرأهما
        // مخرجات النواة دون لمس ملف الإعدادات عند كل تصدير/طباعة.
        private static void PushOfficeContact()
            => Services.CompanyInfoService.SetOfficeContact(
                CurrentSettings?.OfficeWhatsApp, CurrentSettings?.OfficeWebsite);

        // دالة للتحقق من صحة مسار قاعدة البيانات (بدلاً من إظهار رسالة خطأ)
        private static bool IsDatabasePathValid(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                    return false;

                // التحقق من أن المسار ينتهي بـ .db
                if (!Path.GetExtension(path).Equals(".db", StringComparison.OrdinalIgnoreCase))
                    return false;

                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    // ⚠️ منع المسارات المشتركة على الشبكة والمسارات المحلية
                    // المسارات التي تبدأ بـ \\ هي مسارات شبكة - خطير جداً
                    if (directory.StartsWith("\\\\"))
                        return false;

                    // fix6 (🔴-2): المسارات المحلية المطلقة مسموحة (انظر LoadSettings)؛
                    // يُرفض فقط مسار الشبكة UNC أعلاه، والمسار النسبي غير المطلق.
                    if (!Path.IsPathRooted(path))
                        return false;
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        // دالة جديدة للتأكد من وجود المسارات بعد تحميل الإعدادات
        private static void EnsureDefaultPathsExist()
        {
            // تعيين مسار قاعدة البيانات ديناميكياً بناءً على الإعدادات
            if (string.IsNullOrEmpty(CurrentSettings.DatabasePath) || CurrentSettings.DatabasePath == string.Empty)
            {
                // ⚠️ استخدام LocalAppData بدلاً من ApplicationData
                // LocalAppData هو المسار الصحيح لأنه لا يتم مزامنته عبر الشبكة
                CurrentSettings.DatabasePath = AppProfile.DefaultDatabasePath;
            }

            // عزل التجريبي قبل إنشاء أي مجلد: مسار داخل
            // بيانات المكتب الحقيقي (ولو عبر رابط) يُرفض
            // هنا، لا تُنشأ مجلداته ثم يرفضه حارس بدء
            // التشغيل بعد الكتابة
            if (AppProfile.IsTrial
                && (DataMigration.IsRealOfficeDatabasePath(
                        CurrentSettings.DatabasePath)
                    || (!string.IsNullOrEmpty(
                            CurrentSettings.ClientFilesSavePath)
                        && DataMigration.IsRealOfficeDatabasePath(
                            CurrentSettings.ClientFilesSavePath))))
            {
                throw new InvalidOperationException(
                    "النسخة التجريبية معزولة ولا تستخدم قاعدة بيانات المكتب الحقيقية أو مجلداتها:\n"
                    + CurrentSettings.DatabasePath
                    + "\nلم يُنشأ أي مجلد. اختر للتجربة مكانًا جديدًا خارج مجلد بيانات المكتب، أو شغّل النسخة الحقيقية.");
            }

            // تأكد من وجود مجلد قاعدة البيانات
            string? dbDirectory = Path.GetDirectoryName(CurrentSettings.DatabasePath);
            if (!string.IsNullOrEmpty(dbDirectory) && !Directory.Exists(dbDirectory))
            {
                Directory.CreateDirectory(dbDirectory);
            }

            // تأكد من وجود مجلد ملفات العملاء
            if (!string.IsNullOrEmpty(CurrentSettings.ClientFilesSavePath) && !Directory.Exists(CurrentSettings.ClientFilesSavePath))
            {
                Directory.CreateDirectory(CurrentSettings.ClientFilesSavePath);
            }
        }

        public static void SaveSettings()
        {
            if (!TrySaveSettings(out string? error))
            {
                AppDialogs.Show(
                    "حدث خطأ أثناء حفظ الإعدادات: " + error,
                    "خطأ في حفظ الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// حفظ يرمي عند الفشل بدل ابتلاعه في MessageBox: لمن يمرّر
        /// الحفظ كإجراء (تسجيل تاريخ النسخة الشاملة المجدولة مثلًا)
        /// ويبني نجاحه على ثبوت الكتابة على القرص، فيصله الفشل
        /// صراحة في مسار catch بدل إعلان نجاح لم يحدث.
        /// </summary>
        public static void SaveSettingsOrThrow()
        {
            if (!TrySaveSettings(out string? error))
                throw new InvalidOperationException(
                    "تعذر حفظ الإعدادات: " + error);
        }

        /// <summary>
        /// حفظ إعدادات قابل للتحقق من نتيجته: SaveSettings القديمة
        /// تبتلع الفشل في MessageBox وتعود void، فكان مستدعيها
        /// (تغيير مسار القاعدة مثلًا) يعلن نجاحًا حتى لو لم يُكتب
        /// شيء على القرص. من يبني قرارًا على الحفظ يستخدم هذه.
        /// </summary>
        public static bool TrySaveSettings(out string? error)
        {
            error = null;
            if (_loadFailure != null)
            {
                // إعدادات الذاكرة لم تُحمَّل من القرص أصلًا (افتراضية):
                // كتابتها تمحو الملف التالف/المستعاد القابل للإصلاح
                error = "لم تُحفظ الإعدادات لأن تحميلها من الملف فشل سابقًا:\n" +
                        _loadFailure.Message;
                return false;
            }
            try
            {
                // كتابة ذرية في الملف المعتمد الوحيد فقط
                UnifiedSettingsStore.Save(CurrentSettings);
                PushOfficeContact();
                SettingsChanged?.Invoke(null, EventArgs.Empty);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        // تغيير مسار قاعدة البيانات مكتملًا لا نصفًا:
        // - المصدر هو المسار الحي الفعلي (DataMigration.GetDatabasePath)
        //   لا المخزن في الإعدادات، فقد يكون المخزن مخصصًا غير
        //   مفعَّل فيشير لملف بائت بينما الحي افتراضي.
        // - النسخ لقطة SQLite متسقة تشمل WAL (Backup API عبر
        //   DataMigration.CopyDatabaseConsistent) مع فحص سلامة،
        //   لا File.Copy للملف وحده يفقد معاملات WAL.
        // - قاعدة قائمة في الهدف لا تُستبدل إلا بتأكيد صريح وبعد
        //   نسخة أمان منها بجانبها.
        // - السياق المشترك يُغلق وتُفرَّغ تجمعات SQLite قبل النسخ
        //   وبعده حتى لا تكتب كتابات لاحقة في الملف القديم بينما
        //   النسخ/المزامنة يقرآن الجديد (انقسام صامت).
        // - اعتماد المسار الجديد لا ينجح إلا بحفظ إعدادات متحقَّق
        //   منه بإعادة قراءته من القرص؛ فشل الحفظ يرجع بالذاكرة
        //   للمسار القديم ويعلن الفشل — لا «نجاح» بلا كتابة.
        // - نوافذ مفتوحة قد تحمل سياقاتها الخاصة على القديم، لذا
        //   إعادة التشغيل جزء صريح من إتمام التغيير لا تلميح.
        public static bool ChangeDatabasePath(string newPath)
        {
            // تغيير المكان من الإعدادات يسري على كل النسخ حتى
            // البرتابل/التجريبية، وينعكس على البرنامج كله لأنه
            // يغيّر مصدر المسار الواحد الذي تقرأ منه كل الصفحات.
            string? previousStoredPath = CurrentSettings.DatabasePath;
            bool previousAllowCustom = CurrentSettings.AllowCustomDatabasePath;
            try
            {
                if (string.IsNullOrWhiteSpace(newPath) || !IsDatabasePathValid(newPath.Trim()))
                {
                    AppDialogs.Show(
                        "مسار قاعدة البيانات الجديد غير صالح: يجب أن يكون مسارًا محليًا مطلقًا ينتهي بـ .db، لا مسار شبكة.",
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
                newPath = Path.GetFullPath(newPath.Trim());

                string oldPath = DataMigration.GetDatabasePath();
                bool samePath = string.Equals(
                    Path.GetFullPath(oldPath), newPath,
                    StringComparison.OrdinalIgnoreCase);
                if (samePath)
                {
                    // نفس الحي فعلًا: تثبيت الإعدادات عليه بتحقق،
                    // حتى لا يبقى مخزنًا مسار آخر يربك التشغيل التالي
                    CurrentSettings.DatabasePath = newPath;
                    CurrentSettings.AllowCustomDatabasePath =
                        DataMigration.IsCustomDatabasePath(
                            true, newPath, DataMigration.DefaultDatabasePath);
                    if (!TrySaveSettings(out string? sameError)
                        || !VerifyStoredDatabasePath(newPath))
                    {
                        CurrentSettings.DatabasePath = previousStoredPath;
                        CurrentSettings.AllowCustomDatabasePath = previousAllowCustom;
                        AppDialogs.Show(
                            "تعذر حفظ مسار قاعدة البيانات في الإعدادات: " + sameError,
                            "تغيير مسار قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }
                    return true;
                }

                if (!File.Exists(oldPath))
                {
                    AppDialogs.Show(
                        "قاعدة البيانات الحالية غير موجودة في مسارها الحي:\n" + oldPath +
                        "\nلن يُغيَّر المسار ولن تُنشأ قاعدة فارغة في الموقع الجديد.",
                        "تغيير مسار قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                // لا نقل إلى داخل مجلد تثبيت البرنامج (نفس قاعدة
                // اختيار أول تشغيل): التحديث قد يستبدل ملفاته.
                // البقاء على المسار الحي نفسه عولج أعلاه ولا يُمنع.
                string? newFolder = Path.GetDirectoryName(newPath);
                if (!Services.DatabaseLocationService.TryResolveFolderChoice(
                        newFolder, out _, out string folderError))
                {
                    AppDialogs.Show(folderError,
                        "تغيير مسار قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                string? targetSafetyPath = null;
                if (File.Exists(newPath))
                {
                    var overwrite = AppDialogs.Show(
                        "توجد قاعدة بيانات أصلًا في الموقع الجديد:\n" + newPath +
                        "\n\nهل تريد استبدالها بنسخة من القاعدة الحالية؟ " +
                        "ستُحفظ نسخة أمان من قاعدة الهدف بجانبها قبل الاستبدال.",
                        "استبدال قاعدة موجودة", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (overwrite != MessageBoxResult.Yes)
                        return false;
                }
                else
                {
                    var copy = AppDialogs.Show(
                        "هل تريد نسخ البيانات من قاعدة البيانات الحالية إلى الموقع الجديد؟\n" +
                        "اختيار «لا» يلغي تغيير المسار حتى لا يبدأ البرنامج بقاعدة فارغة هناك.",
                        "نسخ البيانات", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (copy != MessageBoxResult.Yes)
                        return false;
                }

                // إغلاق السياق المشترك وتفريغ التجمعات قبل اللقطة:
                // كتابة متأخرة في القديم بعد اللقطة كانت ستضيع من
                // المسار الجديد دون أن يشعر أحد
                Services.DbContextManager.DisposeSharedContext();
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

                if (File.Exists(newPath))
                {
                    targetSafetyPath = UniqueSiblingPath(newPath,
                        ".pre-path-change_" +
                        DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".db");
                    DataMigration.CopyDatabaseConsistent(newPath, targetSafetyPath);
                }

                DataMigration.CopyDatabaseConsistent(oldPath, newPath);

                CurrentSettings.DatabasePath = newPath;
                CurrentSettings.AllowCustomDatabasePath =
                    DataMigration.IsCustomDatabasePath(
                        true, newPath, DataMigration.DefaultDatabasePath);
                if (!TrySaveSettings(out string? saveError)
                    || !VerifyStoredDatabasePath(newPath))
                {
                    // لم يثبت الاعتماد على القرص: الذاكرة ترجع
                    // للقديم، والنسخة المنسوخة تبقى في الجديد
                    // ملفًا عاديًا لا قاعدة حية معتمدة
                    CurrentSettings.DatabasePath = previousStoredPath;
                    CurrentSettings.AllowCustomDatabasePath = previousAllowCustom;
                    AppDialogs.Show(
                        "نُسخت القاعدة إلى الموقع الجديد لكن تعذر اعتماد المسار في الإعدادات: " +
                        (saveError ?? "إعادة قراءة الإعدادات لم تطابق المسار الجديد") +
                        "\nلم يتغير المسار الحي؛ أصلح سبب الحفظ ثم أعد المحاولة.",
                        "تغيير مسار قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                // أي سياق جديد بعد الآن يفتح المسار الجديد
                Services.DbContextManager.DisposeSharedContext();
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

                AppDialogs.Show(
                    "تم تغيير مسار قاعدة البيانات إلى:\n" + newPath +
                    (targetSafetyPath != null
                        ? "\nنسخة أمان قاعدة الهدف السابقة:\n" + targetSafetyPath
                        : string.Empty) +
                    "\n\nأعد تشغيل البرنامج الآن لإتمام التغيير: نوافذ مفتوحة قد " +
                    "تحمل اتصالاتها على المسار القديم حتى إعادة التشغيل.",
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                return true;
            }
            catch (Exception ex)
            {
                CurrentSettings.DatabasePath = previousStoredPath;
                CurrentSettings.AllowCustomDatabasePath = previousAllowCustom;
                AppDialogs.Show($"حدث خطأ أثناء تغيير مسار قاعدة البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        /// <summary>إعادة قراءة الإعدادات من القرص والتأكد أن المسار المخزن هو المتوقع.</summary>
        private static bool VerifyStoredDatabasePath(string expectedPath)
        {
            try
            {
                AppSettings stored = UnifiedSettingsStore.Load();
                return string.Equals(
                    Path.GetFullPath(stored.DatabasePath), Path.GetFullPath(expectedPath),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static string UniqueSiblingPath(string path, string suffix)
        {
            string candidate = path + suffix;
            int counter = 1;
            while (File.Exists(candidate))
                candidate = path + suffix + "." + counter++;
            return candidate;
        }

        // دالة للتحقق من صحة مسار قاعدة البيانات (للاستخدام من UI)
        public static bool ValidateDatabasePath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                    return false;

                // التحقق من أن المسار ينتهي بـ .db
                if (!Path.GetExtension(path).Equals(".db", StringComparison.OrdinalIgnoreCase))
                    return false;

                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    // ⚠️ منع المسارات المشتركة على الشبكة والمسارات المحلية
                    // المسارات التي تبدأ بـ \\ هي مسارات شبكة - خطير جداً
                    if (directory.StartsWith("\\\\"))
                    {
                        AppDialogs.Show("لا يمكن استخدام مسارات الشبكة لقاعدة البيانات.\nقاعدة البيانات يجب أن تكون على القرص المحلي فقط.",
                            "مسار غير مسموح", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }

                    // fix6 (🔴-2): المسارات المحلية المطلقة (ومنها الأقراص الأخرى
                    // والمجلدات المخصصة) مسموحة؛ يُرفض فقط مسار الشبكة UNC أعلاه.

                    // محاولة إنشاء المجلد إذا لم يكن موجوداً
                    if (!Directory.Exists(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}