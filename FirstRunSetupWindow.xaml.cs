using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    public partial class FirstRunSetupWindow : Window
    {
        private readonly GoogleDriveSyncService _syncService;
        private CancellationTokenSource _cancellationTokenSource;

        // مكان قاعدة البيانات: أول تثبيت يسأل عنه دائمًا حتى في
        // البرتابل — يُعرض الافتراضي (أو المختار سابقًا إن عاد
        // المستخدم لإكمال إعداد لم يكتمل) ويجوز اختيار أي مجلد
        // محلي آخر قبل إنشاء القاعدة/تنزيلها، فيعمل البرنامج
        // كله من المكان المختار مباشرة. يُقفل الاختيار فقط إن
        // وُجدت قاعدة قائمة أصلًا في المكان الحي (شاشة أول تشغيل
        // لقاعدة بلا مستخدمين) — تغيير مكان قائمة يكون من
        // الإعدادات بنسخ آمن وإعادة تشغيل، لا من هنا حيث سياق
        // مفتوح على الملف الحالي.
        private readonly bool _databaseLocationLocked;
        private readonly string _initialLiveDatabasePath;
        private string _selectedDatabaseFolder;

        public FirstRunSetupWindow()
        {
            InitializeComponent();
            _syncService = new GoogleDriveSyncService();
            _cancellationTokenSource = new CancellationTokenSource();

            _initialLiveDatabasePath = ResolveInitialLiveDatabasePath();
            _selectedDatabaseFolder =
                Path.GetDirectoryName(_initialLiveDatabasePath)
                ?? DatabaseLocationService.DefaultFolder;
            _databaseLocationLocked = File.Exists(_initialLiveDatabasePath);
            if (!AppProfile.IsTrial)
            {
                // إنتاج PostgreSQL على سيرفر مُدار: لا مكان ملف
                // محلي ولا تنزيل سحابة؛ الشاشة لحساب المدير
                // الأول فقط داخل قاعدة العميل على السيرفر.
                borderDatabaseLocation.Visibility = Visibility.Collapsed;
                borderCloudDatabase.Visibility = Visibility.Collapsed;
                rbNewDatabase.Content =
                    "إنشاء حساب المدير الأول على السيرفر";
                rbNewDatabase.IsChecked = true;
            }
            else if (AppProfile.IsTrial && !AppProfile.IsPortableTrial)
            {
                // تجريبية غير برتابل: سؤال المكان فقط، وحسابها
                // وبياناتها الوهمية يُزرعان كما كانا بعد إنشاء
                // القاعدة في المكان المختار
                borderNewDatabase.Visibility = Visibility.Collapsed;
                borderCloudDatabase.Visibility = Visibility.Collapsed;
            }
            else if (AppProfile.IsTrial)
            {
                // برتابل: المكان وحساب المدير في شاشة واحدة،
                // والسحابة معطلة صراحة في التجربة (لا مزامنة)
                rbCloudDatabase.IsEnabled = false;
                txtCloudStatus.Text =
                    "الاتصال بالسحابة معطّل في النسخة التجريبية البرتابل (لا مزامنة). "
                    + "اختر مكان قاعدة البيانات وأنشئ حساب المدير.";
            }
            RefreshDatabaseLocationUi();
        }

        private static string ResolveInitialLiveDatabasePath()
        {
            try
            {
                return DataMigration.GetDatabasePath();
            }
            catch
            {
                // مسار مضبوط لا يُحلَّل: اعرض الافتراضي، واعتماد أي
                // اختيار يمرّ بفحص الحفظ والتحقق قبل المتابعة
                return DataMigration.DefaultDatabasePath;
            }
        }

        private void RefreshDatabaseLocationUi()
        {
            txtDatabaseFolder.Text = _selectedDatabaseFolder;
            btnChooseDatabaseFolder.IsEnabled = !_databaseLocationLocked;
            btnDefaultDatabaseFolder.IsEnabled = !_databaseLocationLocked;

            if (_databaseLocationLocked)
            {
                txtDatabaseLocationNote.Text =
                    "قاعدة البيانات موجودة بالفعل في هذا المكان، فلا يُغيَّر مكانها "
                    + "من شاشة أول تشغيل:\n" + _initialLiveDatabasePath
                    + "\nلتغييره لاحقًا: الإعدادات ← مسار قاعدة البيانات "
                    + "(تُنسخ القاعدة بأمان إلى المكان الجديد ويُطلب إعادة التشغيل).";
                return;
            }

            string selectedPath = Path.Combine(
                _selectedDatabaseFolder, DatabaseLocationService.DatabaseFileName);
            if (File.Exists(selectedPath))
            {
                txtDatabaseLocationNote.Text =
                    "تنبيه: يوجد ملف قاعدة بيانات أصلًا في المجلد المختار:\n"
                    + selectedPath
                    + "\nلن يُستبدل صامتًا؛ سيُطلب تأكيدك الصريح قبل استخدامه كما هو "
                    + "(أو استبداله بنسخة السحابة مع نسخة أمان إن اخترت التنزيل).";
            }
            else if (string.Equals(
                         Path.GetFullPath(_selectedDatabaseFolder),
                         Path.GetFullPath(DatabaseLocationService.DefaultFolder),
                         StringComparison.OrdinalIgnoreCase))
            {
                txtDatabaseLocationNote.Text =
                    "عايز تحط قاعدة البيانات فين؟ هذا هو المكان الافتراضي، "
                    + "ويمكنك تركه كما هو أو اختيار أي مجلد آخر على قرص محلي. "
                    + "الاختيار يُحفظ وتقرأ منه كل صفحات البرنامج مباشرة، "
                    + "ويمكن تغييره لاحقًا من الإعدادات بنسخ آمن.";
            }
            else
            {
                txtDatabaseLocationNote.Text =
                    "سيُنشأ ملف القاعدة في المجلد المختار:\n" + selectedPath
                    + "\nالمكان الافتراضي هو:\n"
                    + DataMigration.DefaultDatabasePath
                    + "\nالاختيار يُحفظ عند الضغط على «متابعة» ويعمل به البرنامج كله، "
                    + "ويمكن تغييره لاحقًا من الإعدادات بنسخ آمن.";
            }
        }

        private void btnChooseDatabaseFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_databaseLocationLocked)
                return;
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "اختر مجلد حفظ قاعدة البيانات",
                InitialDirectory = Directory.Exists(_selectedDatabaseFolder)
                    ? _selectedDatabaseFolder
                    : DatabaseLocationService.DefaultFolder,
            };
            if (dialog.ShowDialog(this) != true)
                return;
            if (!DatabaseLocationService.TryResolveFolderChoice(
                    dialog.FolderName, out _, out string error))
            {
                AppDialogs.Show(error, "مكان قاعدة البيانات",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _selectedDatabaseFolder = Path.GetFullPath(dialog.FolderName.Trim());
            RefreshDatabaseLocationUi();
        }

        private void btnDefaultDatabaseFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_databaseLocationLocked)
                return;
            _selectedDatabaseFolder = DatabaseLocationService.DefaultFolder;
            RefreshDatabaseLocationUi();
        }

        /// <summary>
        /// اعتماد مكان القاعدة المختار قبل إنشائها أو تنزيلها:
        /// فحص مجلد وكتابة، تأكيد صريح إن كان في المجلد قاعدة
        /// قائمة ستُستخدم كما هي (وضع القاعدة الجديدة؛ وضع
        /// السحابة تأكيده ونسخة أمانه في اعتماد التنزيل نفسه)،
        /// ثم حفظ في الإعدادات الموحدة مع تحقق بإعادة القراءة.
        /// بعدها يقرأ كل مستهلك المسار من DataMigration وحده.
        /// </summary>
        private bool TryApplyDatabaseLocationChoice(bool cloudMode)
        {
            if (!AppProfile.IsTrial)
                return true;
            if (_databaseLocationLocked)
                return true;

            if (!DatabaseLocationService.TryResolveFolderChoice(
                    _selectedDatabaseFolder,
                    out string databasePath, out string resolveError))
            {
                AppDialogs.Show(resolveError, "مكان قاعدة البيانات",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (!DatabaseLocationService.TryEnsureWritableFolder(
                    _selectedDatabaseFolder, out string writableError))
            {
                AppDialogs.Show(writableError, "مكان قاعدة البيانات",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            if (!cloudMode && File.Exists(databasePath)
                && !SafeConfirm.Ask(this,
                    "يوجد ملف قاعدة بيانات أصلًا في المجلد المختار:\n"
                    + databasePath + "\n\n"
                    + "المتابعة ستستخدم هذه القاعدة كما هي ولن تستبدلها ولن "
                    + "تحذف منها شيئًا. إن كان فيها حسابات مستخدمين فلن يُنشأ "
                    + "حساب جديد فوقها، وستدخل بحساباتها هي.\n\n"
                    + "هل تستخدم قاعدة البيانات الموجودة في هذا المجلد؟",
                    "قاعدة بيانات موجودة في المجلد المختار",
                    yesText: "نعم، استخدم الموجودة"))
            {
                return false;
            }

            string? saveError = null;
            bool applied = DatabaseLocationService.ApplyChoiceToSettings(
                SettingsManager.CurrentSettings,
                databasePath,
                DataMigration.DefaultDatabasePath,
                () => SettingsManager.TrySaveSettings(out saveError),
                () => UnifiedSettingsStore.Load(),
                out string applyError);
            if (!applied)
            {
                AppDialogs.Show(
                    applyError
                    + (string.IsNullOrWhiteSpace(saveError)
                        ? string.Empty : "\n" + saveError),
                    "مكان قاعدة البيانات",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            return true;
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
            if (AppProfile.IsTrial && !AppProfile.IsPortableTrial)
            {
                // تجريبية غير برتابل: اعتماد المكان فقط، والقاعدة
                // وحساب التجربة يُنشآن بعده في المكان المختار
                if (!TryApplyDatabaseLocationChoice(cloudMode: false))
                    return;
                DialogResult = true;
                Close();
                return;
            }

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

                // اعتماد مكان القاعدة المختار وحفظه قبل إنشائها،
                // فيُنشئها بدء التشغيل في المكان المختار نفسه
                if (!TryApplyDatabaseLocationChoice(cloudMode: false))
                    return;

                // إنشاء قاعدة جديدة وحساب المدير بالاسم المكتوب فعلاً
                try
                {
                    CreateNewDatabase(username, password);
                    DialogResult = true;
                    Close();
                }
                catch (Exception ex)
                {
                    AppDialogs.Show($"فشل إنشاء قاعدة البيانات:\n\n{ex.Message}", 
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else if (!AppProfile.IsTrial)
            {
                AppDialogs.Show(
                    "قاعدة الإنتاج PostgreSQL على السيرفر المُدار؛ " +
                    "لا تنزيل قاعدة SQLite من السحابة.",
                    "إعداد أول تشغيل", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            else if (rbCloudDatabase.IsChecked == true)
            {
                // اعتماد مكان القاعدة المختار وحفظه قبل التنزيل،
                // فتهبط نسخة السحابة في المكان المختار نفسه
                if (!TryApplyDatabaseLocationChoice(cloudMode: true))
                    return;

                // خيار الاتصال بالسحابة
                btnOK.IsEnabled = false;
                btnCancel.IsEnabled = false;
                btnChooseDatabaseFolder.IsEnabled = false;
                btnDefaultDatabaseFolder.IsEnabled = false;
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
                        RefreshDatabaseLocationUi();
                        txtCloudStatus.Text =
                            "أُلغي الاستبدال — بقيت قاعدة البيانات الحالية كما هي ولم تُستبدل بنسخة السحابة.";
                        return;
                    }
                    DialogResult = true;
                    Close();
                }
                catch (Exception ex)
                {
                    AppDialogs.Show($"فشل الاتصال بالسحابة:\n\n{ex.Message}", 
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    btnOK.IsEnabled = true;
                    btnCancel.IsEnabled = true;
                    RefreshDatabaseLocationUi();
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
            string tempSettingsPath = AppProfile.LocalPath("firstrun_temp.json");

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
            string tempStagedPath = AppProfile.LocalPath("database_staged.db");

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
                ?? AppProfile.LocalPath("Backup");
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
