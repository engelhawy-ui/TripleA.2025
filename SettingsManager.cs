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

        // حدث للإشعار بتغيير الإعدادات
        public static event EventHandler? SettingsChanged;

        static SettingsManager()
        {
            // تأكد من وجود مجلد الإعدادات أولاً
            if (!Directory.Exists(SettingsFolderPath))
            {
                Directory.CreateDirectory(SettingsFolderPath);
            }

            LoadSettings(); // محاولة تحميل الإعدادات من الملف
            EnsureDefaultPathsExist(); // التأكد من وجود المسارات الافتراضية بعد التحميل أو التهيئة
        }

        public static void LoadSettings()
        {
            {
                try
                {
                    // مصدر واحد: الملف المعتمد، مع ترحيل أي قيم من الملف
                    // القديم الذي كانت تقرأه النسخ والمزامنة (انظر UnifiedSettingsStore)
                    CurrentSettings = UnifiedSettingsStore.Load();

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
                catch (JsonException ex)
                {
                    MessageBox.Show($"خطأ في تحليل ملف الإعدادات. سيتم استخدام الإعدادات الافتراضية.\nالخطأ: {ex.Message}", "خطأ في تحميل الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
                    CurrentSettings = new AppSettings(); // إعادة تعيين للإعدادات الافتراضية عند الخطأ
                }
                catch (Exception ex) // التقاط أي استثناءات أخرى أثناء قراءة الملف
                {
                    MessageBox.Show($"حدث خطأ غير متوقع أثناء تحميل الإعدادات: {ex.Message}\nسيتم استخدام الإعدادات الافتراضية.", "خطأ في تحميل الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
                    CurrentSettings = new AppSettings(); // إعادة تعيين للإعدادات الافتراضية عند الخطأ
                }
            }
            PushOfficeContact();
        }

        /// <summary>
        /// اعتماد إعدادات كُتبت عبر الواجهة القديمة (Settings.SettingsManager)
        /// حتى تبقى CurrentSettings هي نفس ما على القرص دائمًا.
        /// </summary>
        public static void ApplyExternalSettings(AppSettings settings)
        {
            CurrentSettings = settings;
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

        // دالة لتغيير مسار قاعدة البيانات مع نسخ البيانات
        public static bool ChangeDatabasePath(string newPath)
        {
            try
            {
                if (string.IsNullOrEmpty(newPath))
                {
                    MessageBox.Show("مسار قاعدة البيانات الجديد فارغ.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                // التأكد من وجود المجلد الجديد
                string? newDirectory = Path.GetDirectoryName(newPath);
                if (!string.IsNullOrEmpty(newDirectory) && !Directory.Exists(newDirectory))
                {
                    Directory.CreateDirectory(newDirectory);
                }

                string oldPath = CurrentSettings.DatabasePath;
                bool shouldCopyData = false;

                // إذا كان هناك مسار قديم وملف قاعدة بيانات موجود، اسأل المستخدم عن نسخ البيانات
                if (!string.IsNullOrEmpty(oldPath) && File.Exists(oldPath) && !File.Exists(newPath))
                {
                    var result = MessageBox.Show(
                        "هل تريد نسخ البيانات من قاعدة البيانات الحالية إلى الموقع الجديد؟",
                        "نسخ البيانات",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                    shouldCopyData = (result == MessageBoxResult.Yes);
                }

                // نسخ قاعدة البيانات إذا طلب المستخدم ذلك
                if (shouldCopyData && !string.IsNullOrEmpty(oldPath) && File.Exists(oldPath))
                {
                    File.Copy(oldPath, newPath, true);
                }
                else if (!File.Exists(newPath) && !string.IsNullOrEmpty(oldPath) && File.Exists(oldPath))
                {
                    // ضمان وجود ملف قاعدة بيانات صالح في المسار الجديد حتى لو لم يتم اختيار النسخ
                    File.Copy(oldPath, newPath, true);
                }

                // تحديث مسار قاعدة البيانات في الإعدادات وحفظها
                CurrentSettings.DatabasePath = newPath;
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