using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class FirstRunSetupWindow : Window
    {
        private readonly GoogleDriveSyncService _syncService;
        private CancellationTokenSource _cancellationTokenSource;

        public FirstRunSetupWindow()
        {
            InitializeComponent();
            _syncService = new GoogleDriveSyncService();
            _cancellationTokenSource = new CancellationTokenSource();
        }

        // تنبيه ترتيب XAML: حدث Checked قد ينطلق أثناء
        // InitializeComponent قبل إنشاء panelNewDatabase التالي
        // للراديو في الشجرة، ففحص null هنا شرط لا تجميل — غيابه
        // كان يرمي NullReference عند فتح شاشة أول تشغيل على
        // تثبيت نظيف ويترك العملية حية بلا نافذة.
        private void rbNewDatabase_Checked(object sender, RoutedEventArgs e)
        {
            if (panelNewDatabase != null)
                panelNewDatabase.Visibility = Visibility.Visible;
        }

        private void rbCloudDatabase_Checked(object sender, RoutedEventArgs e)
        {
            if (panelNewDatabase != null)
                panelNewDatabase.Visibility = Visibility.Collapsed;
        }

        private async void btnOK_Click(object sender, RoutedEventArgs e)
        {
            if (rbNewDatabase.IsChecked == true)
            {
                // خيار قاعدة جديدة
                string username = txtUsername.Text.Trim();
                // تسجيل الدخول يقصّ المسافات الطرفية — نقصّها هنا أيضاً حتى لا تُرفض كلمة المرور لاحقاً
                string password = txtPassword.Password.Trim();
                string confirmPassword = txtConfirmPassword.Password.Trim();

                if (string.IsNullOrWhiteSpace(username))
                {
                    txtPasswordError.Visibility = Visibility.Visible;
                    txtPasswordError.Text = "الرجاء إدخال اسم المستخدم (مدير النظام)";
                    txtUsername.Focus();
                    return;
                }

                // نفس قيود نموذج المستخدم حتى لا يُنشأ حساب لا يقبله الدخول
                if (username.Length < 3 || username.Length > 50
                    || username.Any(char.IsWhiteSpace))
                {
                    txtPasswordError.Visibility = Visibility.Visible;
                    txtPasswordError.Text = "اسم المستخدم يجب أن يكون بين 3 و50 حرفاً وبدون مسافات";
                    txtUsername.Focus();
                    return;
                }

                // التحقق من كلمة المرور
                if (string.IsNullOrEmpty(password) || password.Length < 8)
                {
                    txtPasswordError.Visibility = Visibility.Visible;
                    txtPasswordError.Text = "كلمة المرور يجب أن تكون 8 أحرف على الأقل";
                    return;
                }

                if (password != confirmPassword)
                {
                    txtPasswordError.Visibility = Visibility.Visible;
                    txtPasswordError.Text = "كلمة المرور غير متطابقة";
                    return;
                }

                // إنشاء قاعدة جديدة وحساب المدير بالاسم المكتوب فعلاً
                try
                {
                    CreateNewDatabase(username, password);
                    DialogResult = true;
                    Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"فشل إنشاء قاعدة البيانات:\n\n{ex.Message}", 
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else if (rbCloudDatabase.IsChecked == true)
            {
                // خيار الاتصال بالسحابة
                btnOK.IsEnabled = false;
                btnCancel.IsEnabled = false;
                txtCloudStatus.Text = "جاري الاتصال بالسحابة...";

                try
                {
                    bool adopted = await AdoptCloudDatabaseAsync(
                        _cancellationTokenSource.Token);
                    if (!adopted)
                    {
                        // رفض استبدال قاعدة حية قائمة: لا خطأ ولا
                        // إغلاق — تبقى الحالية كما هي ويختار مجددًا
                        btnOK.IsEnabled = true;
                        btnCancel.IsEnabled = true;
                        txtCloudStatus.Text =
                            "أُلغي الاستبدال — بقيت قاعدة البيانات الحالية كما هي ولم تُستبدل بنسخة السحابة.";
                        return;
                    }
                    DialogResult = true;
                    Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"فشل الاتصال بالسحابة:\n\n{ex.Message}", 
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    btnOK.IsEnabled = true;
                    btnCancel.IsEnabled = true;
                    txtCloudStatus.Text = "فشل الاتصال بالسحابة. حاول مرة أخرى.";
                }
            }
        }

        private void btnCancel_Click(object sender, RoutedEventArgs e)
        {
            _cancellationTokenSource.Cancel();
            DialogResult = false;
            Close();
        }

        private void CreateNewDatabase(string username, string password)
        {
            // قاعدة البيانات سيتم إنشاؤها في OnStartup بعد هذا النافذة
            // نحتاج فقط لحفظ اسم المستخدم وهاش كلمة المرور للاستخدام لاحقاً
            // (الهاش فقط، لا كلمة المرور الصريحة، ويُحذف الملف بعد التطبيق)
            // سنستخدم ملف مؤقت لتخزين هذه المعلومات
            string tempSettingsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppProfile.LocalRootName,
                "firstrun_temp.json");

            Directory.CreateDirectory(Path.GetDirectoryName(tempSettingsPath)!);

            var settings = new
            {
                Mode = "NewDatabase",
                Username = username,
                Password = PasswordHasher.HashPassword(password)
            };

            File.WriteAllText(tempSettingsPath, System.Text.Json.JsonSerializer.Serialize(settings));
        }

        /// <summary>
        /// تنزيل نسخة السحابة واعتمادها قاعدةً حية. يعيد false
        /// فقط إن رفض المستخدم استبدال قاعدة حية قائمة، فلا
        /// يُستبدل شيء وتبقى الحالية كما هي.
        /// </summary>
        private async System.Threading.Tasks.Task<bool> AdoptCloudDatabaseAsync(CancellationToken cancellationToken)
        {
            // الاتصال بـ Google Drive
            try
            {
                await _syncService.ConnectAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                throw new Exception("فشل الاتصال بـ Google Drive. تأكد من توفر اتصال الإنترنت.", ex);
            }

            // البحث عن قاعدة البيانات على Drive
            var databaseInfo = await _syncService.FindCloudDatabaseAsync(cancellationToken);
            if (databaseInfo == null)
            {
                throw new Exception("لم يتم العثور على قاعدة بيانات على السحابة. تأكد من أنك قمت بتحميل قاعدة البيانات من جهاز آخر.");
            }

            // تنزيل قاعدة البيانات
            string tempStagedPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppProfile.LocalRootName,
                "database_staged.db");

            // نسخة درايف مشفرة (بند 22): تُطلب كلمة سرها من المستخدم
            // هنا — لا كلمة محفوظة على جهاز جديد بطبيعة الحال.
            bool wasEncrypted;
            string? enteredPassword = null;
            try
            {
                wasEncrypted = await _syncService.DownloadDatabaseAsync(
                    databaseInfo.Id, tempStagedPath, cancellationToken);
            }
            catch (BackupEncryptionException)
            {
                enteredPassword = Views.BackupPasswordPrompt.Ask(this,
                    "نسخة Google Drive مشفرة بكلمة سر.\n" +
                    "أدخل كلمة سر التشفير نفسها المستخدمة على الجهاز الآخر لفكها وتنزيلها. " +
                    "نسيانها يعني تعذر استرداد هذه النسخة نهائيًا.");
                if (enteredPassword == null)
                {
                    try { File.Delete(tempStagedPath); } catch { }
                    throw new Exception(
                        "أُلغي إدخال كلمة سر النسخة المشفرة، ولم يتم تنزيل أي شيء.");
                }
                wasEncrypted = await _syncService.DownloadDatabaseAsync(
                    databaseInfo.Id, tempStagedPath, cancellationToken, enteredPassword);
            }

            // فحص سلامة قاعدة البيانات
            if (!await _syncService.VerifyDatabaseIntegrityAsync(tempStagedPath, cancellationToken))
            {
                File.Delete(tempStagedPath);
                throw new Exception("قاعدة البيانات المنزلة تالفة. حاول مرة أخرى.");
            }

            // اعتماد المنزّلة قاعدةً حية. قد توجد قاعدة حية أصلًا
            // (شاشة أول تشغيل تظهر أيضًا لقاعدة بلا مستخدمين):
            // استبدالها قرار صريح لا أثر جانبي صامت، وكان النقل
            // المباشر فوقها بلا نسخة أمان ويترك WAL/SHM باليين
            // قد يُطبَّقان على النسخة الجديدة عند أول فتح.
            string livePath = GoogleDriveSyncService.GetLiveDatabasePath();
            if (File.Exists(livePath)
                && !SafeConfirm.Ask(this,
                    "توجد قاعدة بيانات حالية على هذا الجهاز.\n\n" +
                    "اعتماد نسخة السحابة سيستبدل قاعدة البيانات الحالية بالكامل " +
                    "بمحتوى نسخة Google Drive المنزّلة، ولن تبقى بيانات الحالية " +
                    "في القاعدة العاملة.\n\n" +
                    "قبل الاستبدال تُنشأ تلقائيًا نسخة أمان من الحالية " +
                    "(PreRestore_*.db) في مجلد النسخ الاحتياطي، ويمكن الرجوع " +
                    "إليها بالاستعادة منها.\n\n" +
                    "هل تستبدل قاعدة البيانات الحالية بنسخة السحابة؟",
                    "تأكيد استبدال قاعدة البيانات الحالية",
                    yesText: "نعم، استبدل الحالية بالسحابة"))
            {
                try { File.Delete(tempStagedPath); } catch { }
                return false;
            }

            // الاستعادة الآمنة نفسها كسائر الاستعادات: تحقق،
            // نسخة أمان من الحالية إن وُجدت (مشفرة بنفس كلمة
            // السر إن كانت نسخة السحابة مشفرة)، حذف WAL/SHM
            // الباليين، ثم استبدال ذري — لا نقل مباشر فوق الحية.
            string safetyDirectory =
                SettingsManager.CurrentSettings?.BackupPath
                ?? Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData),
                    AppProfile.LocalRootName, "Backup");
            BackupFileStore.RestoreSqliteBackup(
                tempStagedPath, livePath, safetyDirectory,
                wasEncrypted ? enteredPassword : null);
            try { File.Delete(tempStagedPath); } catch { }

            // إنشاء حالة المزامنة
            await _syncService.InitializeCloudSyncStateAsync(
                databaseInfo.Id, cancellationToken, wasEncrypted);

            if (wasEncrypted)
            {
                // نسخة سحابية مشفرة تعني أن التشفير قرار قائم على
                // الجهاز الآخر: يُفعَّل هنا بنفس كلمة السر حتى لا
                // تُرفع النسخة التالية صريحة فوق المشفرة.
                if (enteredPassword != null)
                    BackupEncryptionPolicy.SavePassword(enteredPassword);
                SettingsManager.CurrentSettings.BackupEncryptionEnabled = true;
                SettingsManager.SaveSettings();
            }

            txtCloudStatus.Text = wasEncrypted
                ? "تم تنزيل قاعدة البيانات المشفرة وفكها بنجاح، وفُعّل التشفير على هذا الجهاز بنفس كلمة السر."
                : "تم تنزيل قاعدة البيانات بنجاح!";
            return true;
        }
    }
}
