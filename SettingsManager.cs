using System;
using System.IO;
using System.Text.Json;
using System.Windows; // لـ MessageBox

namespace SimpleAccountingAppNew
{
    public static class SettingsManager
    {
        private static readonly string SettingsFolderPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingAppNew");
        private static readonly string SettingsFilePath = Path.Combine(SettingsFolderPath, "appsettings.json");
        private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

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
                    CurrentSettings.ClientFilesSavePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SimpleAccountingAppClientFiles");

                // fix6 (🔴-2): لا يُنسخ أي ملف قاعدة ولا يُعاد كتابة المسار تلقائياً.
                // المسار المخزن يُستخدم كما هو حتى لو كان خارج LocalAppData؛
                // أي نقل يجب أن يتم بقرار صريح من المستخدم.
                if (!string.IsNullOrEmpty(CurrentSettings.DatabasePath) && !IsDatabasePathValid(CurrentSettings.DatabasePath))
                {
                    MessageBox.Show("مسار قاعدة البيانات المخزن غير معتاد وسيُستخدم كما هو دون نقله:\n" + CurrentSettings.DatabasePath,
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
        public static void ApplyExternalSettings(AppSettings settings)
        {
            CurrentSettings = settings;
            _loadFailure = null;
            EnsureDefaultPathsExist();
            PushOfficeContact();
            SettingsChanged?.Invoke(null, EventArgs.Empty);
        }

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
                string localAppDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string appSpecificFolderPath = Path.Combine(localAppDataPath, "TripleA_UserData");
                CurrentSettings.DatabasePath = Path.Combine(appSpecificFolderPath, "database.db");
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
            if (_loadFailure != null)
            {
                // إعدادات الذاكرة لم تُحمَّل من القرص أصلًا (افتراضية):
                // كتابتها تمحو الملف التالف/المستعاد القابل للإصلاح
                MessageBox.Show(
                    "لم تُحفظ الإعدادات لأن تحميلها من الملف فشل سابقًا:\n" +
                    _loadFailure.Message,
                    "خطأ في حفظ الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            try
            {
                // حفظ جميع الخصائص في CurrentSettings، بما في ذلك مسارات ملفات الإكسل
                // هذا يضمن أن جميع الإعدادات يتم حفظها بشكل دائم
                // كتابة ذرية في الملف المعتمد الوحيد فقط
                UnifiedSettingsStore.Save(CurrentSettings);
                PushOfficeContact();

                // إطلاق حدث تغيير الإعدادات
                SettingsChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ الإعدادات: {ex.Message}", "خطأ في حفظ الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // تغيير مسار قاعدة البيانات: لقطة SQLite متسقة تشمل WAL
        // (DataMigration.CopyDatabaseConsistent) لا File.Copy
        // للملف وحده كان يفقد معاملات WAL غير المدمجة. رفض النسخ
        // يلغي تغيير المسار كله بدل بدء قاعدة فارغة في الجديد،
        // واستبدال قاعدة موجودة في الهدف يحتاج تأكيدًا صريحًا.
        public static bool ChangeDatabasePath(string newPath)
        {
            try
            {
                if (string.IsNullOrEmpty(newPath))
                {
                    MessageBox.Show("مسار قاعدة البيانات الجديد فارغ.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                string oldPath = CurrentSettings.DatabasePath;
                bool samePath = !string.IsNullOrEmpty(oldPath) && string.Equals(
                    Path.GetFullPath(oldPath), Path.GetFullPath(newPath),
                    StringComparison.OrdinalIgnoreCase);
                if (samePath)
                    return true;

                if (string.IsNullOrEmpty(oldPath) || !File.Exists(oldPath))
                {
                    MessageBox.Show(
                        "قاعدة البيانات الحالية غير موجودة في مسارها المضبوط:\n" + oldPath +
                        "\nلن يُغيَّر المسار ولن تُنشأ قاعدة فارغة في الموقع الجديد.",
                        "تغيير مسار قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                if (File.Exists(newPath))
                {
                    var overwrite = MessageBox.Show(
                        "توجد قاعدة بيانات أصلًا في الموقع الجديد:\n" + newPath +
                        "\n\nهل تريد استبدالها بنسخة من القاعدة الحالية؟ ستُفقد بيانات قاعدة الهدف نهائيًا.",
                        "استبدال قاعدة موجودة", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (overwrite != MessageBoxResult.Yes)
                        return false;
                }
                else
                {
                    var copy = MessageBox.Show(
                        "هل تريد نسخ البيانات من قاعدة البيانات الحالية إلى الموقع الجديد؟\n" +
                        "اختيار «لا» يلغي تغيير المسار حتى لا يبدأ البرنامج بقاعدة فارغة هناك.",
                        "نسخ البيانات", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (copy != MessageBoxResult.Yes)
                        return false;
                }

                DataMigration.CopyDatabaseConsistent(oldPath, newPath);

                // تحديث المسار واعتماده مخصصًا إن اختلف عن الافتراضي،
                // وإلا تجاهله DataMigration عند التشغيل التالي
                CurrentSettings.DatabasePath = newPath;
                CurrentSettings.AllowCustomDatabasePath =
                    DataMigration.IsCustomDatabasePath(
                        true, newPath, DataMigration.DefaultDatabasePath);
                SaveSettings();

                MessageBox.Show("تم تغيير مسار قاعدة البيانات بنجاح والتعامل معه فوراً.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تغيير مسار قاعدة البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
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
                        MessageBox.Show("لا يمكن استخدام مسارات الشبكة لقاعدة البيانات.\nقاعدة البيانات يجب أن تكون على القرص المحلي فقط.",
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