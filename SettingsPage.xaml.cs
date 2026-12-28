using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    public partial class SettingsPage : ShellHostedPage
    {
        private Page? _currentSubPage;

        public SettingsPage()
        {
            InitializeComponent();
            UpdateSigningStatusText.Text =
                Services.UpdateSignature.ProductionStatusText;
            RegisterShellChrome(HomeButton);

            // عقد الحفظ/التجاهل يُهيَّأ قبل بوابة الصلاحية حتى
            // يبقى العنوان والمصدر صريحين حتى عند الرفض.
            ConfigureShellHosting(
                unsavedTitle: "الإعدادات",
                hasUnsavedChanges: () => HasUnsavedChanges,
                saveUnsavedChanges: SaveForLeaveAsync,
                discardUnsavedChanges: DiscardSettingsChanges,
                applyParameters: ApplySettingsParameters,
                refreshOnActivate: RefreshOnActivate,
                cleanup: CleanupCurrentSubPage);

            // الإعدادات Admin/Manager فقط مهما كان مسار الفتح: عند
            // الرفض لا تُحمَّل قيم الإعدادات في الحقول أصلًا، وحارس
            // التحميل يستبدل المحتوى برسالة الرفض.
            GuardPagePermissionOnLoad(AppPermission.ManageSettings);
            if (!PermissionService.CanCurrentUser(AppPermission.ManageSettings))
                return;

            LoadCurrentSettings(); // تحميل الإعدادات الحالية عند تهيئة الصفحة
            // قسم إعدادات التحديث معطّل بوسم صريح في الواجهة حتى
            // يُنفَّذ فعليًا: المصدر الحالي GitHub ثابت في
            // UpdateService، فلا تُحمَّل قيم ميتة ولا تُحفظ.
            // كشف تغييرات غير محفوظة للمضيف فقط (حارس مغادرة Shell):
            // لا يغيّر الحفظ الصريح، ويتجاهل صفحات الإعدادات الفرعية
            // داخل الإطار لأن لها حراسها الخاصة.
            EnableDirtyTracking(source =>
                !IsDescendantOf(source, SettingsFrame));
            ResetTrackedDirty();

        }

        // اتساخ الإعدادات يشمل الصفحة الفرعية المفتوحة داخل
        // الإطار إن كانت مصدر تغييرات غير محفوظة.
        public override bool HasUnsavedChanges =>
            TrackedDirty
            || (_currentSubPage is
                SimpleAccountingAppNew.Services.IUnsavedChangesSource sub
                && sub.HasUnsavedChanges);

        private async System.Threading.Tasks.Task<bool> SaveForLeaveAsync()
        {
            if (_currentSubPage is
                    SimpleAccountingAppNew.Services.IUnsavedChangesSource sub
                && sub.HasUnsavedChanges
                && !await sub.SaveUnsavedChangesAsync())
                return false;
            return !TrackedDirty || SaveSettings();
        }

        private void DiscardSettingsChanges()
        {
            if (_currentSubPage is
                    SimpleAccountingAppNew.Services.IUnsavedChangesSource sub
                && sub.HasUnsavedChanges)
                sub.DiscardUnsavedChanges();
            using (SuspendDirtyTracking())
            {
                LoadCurrentSettings();
            }
            ResetTrackedDirty();
        }

        // قسم الإعدادات بمعامل section عند التهيئة وكل تحديث:
        // المزامنة السحابية انتقلت لصفحة النسخ الاحتياطي،
        // وأسماء الفرعيات تفتح
        // صفحتها داخل الإطار (W1 ينقل لمسار الفرعية مباشرة إن
        // أرادها مستضافة؛ هنا لا حلقة طلبات).
        private void ApplySettingsParameters(
            SimpleAccountingAppNew.Services.Navigation.NavigationParameters parameters)
        {
            string? section = parameters.GetString(
                SimpleAccountingAppNew.Services.Navigation.ShellParameterKeys.Section);
            if (string.IsNullOrWhiteSpace(section))
                return;
            Page? subPage = section switch
            {
                "manage-engineers" => new ManageEngineersPage(),
                "manage-license-costs" => new ManageLicenseCostsPage(),
                "material-prices" => new MaterialPricesPage(),
                "manage-client-models" => new ManageClientModelsPage(),
                "manage-template-placeholders" =>
                    new ManageTemplatePlaceholdersPage(),
                _ => null
            };
            if (subPage != null)
                OpenSubPage(subPage);
        }

        private void CleanupCurrentSubPage()
        {
            if (_currentSubPage is
                SimpleAccountingAppNew.Services.Navigation.IShellPageLifecycle lifecycle)
                lifecycle.OnShellDispose();
            _currentSubPage = null;
        }

        /// <summary>
        /// حفظ فوري قابل للتحقق: SaveSettings القديمة تبتلع الفشل
        /// في رسالة وتعود void فيُعرض الاختيار كأنه ثبت. عند الفشل
        /// هنا رسالة صريحة وfalse ليُرجع المستدعي قيمة الذاكرة
        /// والواجهة لما قبل الاختيار — لا نجاح معلن بلا كتابة.
        /// </summary>
        private bool TrySaveSettingsOrWarn()
        {
            if (SettingsManager.TrySaveSettings(out string? error))
                return true;
            AppDialogs.Show(
                "تعذر حفظ الإعدادات ولم يثبت الاختيار: " + error,
                "خطأ في حفظ الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        // دالة لتحميل الإعدادات الحالية وعرضها في واجهة المستخدم
        private void LoadCurrentSettings()
        {
            if (SettingsManager.CurrentSettings != null)
            {
                CompanyNameTextBox.Text = SettingsManager.CurrentSettings.CompanyName;
                CompanyAddressTextBox.Text = SettingsManager.CurrentSettings.CompanyAddress ?? string.Empty;
                CompanyPhoneTextBox.Text = SettingsManager.CurrentSettings.CompanyPhone ?? string.Empty;
                CompanyEmailTextBox.Text = SettingsManager.CurrentSettings.CompanyEmail ?? string.Empty;
                OfficeWhatsAppTextBox.Text = SettingsManager.CurrentSettings.OfficeWhatsApp ?? string.Empty;
                OfficeWebsiteTextBox.Text = SettingsManager.CurrentSettings.OfficeWebsite ?? string.Empty;
                ContractsPathTextBox.Text = SettingsManager.CurrentSettings.ContractsPath ?? string.Empty;
                MaxLoginAttemptsTextBox.Text =
                    SettingsManager.CurrentSettings.MaxFailedLoginAttempts.ToString();
                IdleLockMinutesTextBox.Text =
                    SettingsManager.CurrentSettings.IdleSessionLockMinutes.ToString();
                LicenseValidityMonthsTextBox.Text =
                    SimpleAccountingAppNew.Services.LicenseExpiryLogic.NormalizeSettingMonths(
                        SettingsManager.CurrentSettings.LicenseValidityMonths).ToString();
                CustodyMaxAgeDaysTextBox.Text =
                    SimpleAccountingAppNew.Services.CustodyAgingLogic.NormalizeMaxAgeDays(
                        SettingsManager.CurrentSettings.CustodyMaxAgeDays).ToString();
                LogoPathTextBox.Text = SettingsManager.CurrentSettings.LogoPath ?? string.Empty;
                ClientFilesPathTextBox.Text = SettingsManager.CurrentSettings.ClientFilesSavePath;
                // المعروض هو المسار الحي الفعلي الذي يفتحه البرنامج
                // كله من DataMigration، لا المخزن وحده: مخزن مخصص
                // غير مفعَّل كان يُعرض كأنه مكان القاعدة وهو ليس كذلك
                DatabasePathTextBox.Text =
                    SimpleAccountingAppNew.Services.DatabaseLocationService
                        .EffectivePath(SettingsManager.CurrentSettings);
                AllowCustomDatabasePathCheckBox.IsChecked = SettingsManager.CurrentSettings.AllowCustomDatabasePath;

                // تحميل مسارات ملفات الإكسل الـ 12
                ExcelFile1PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile1Path;
                ExcelFile2PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile2Path;
                ExcelFile3PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile3Path;
                ExcelFile4PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile4Path;
                ExcelFile5PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile5Path;
                ExcelFile6PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile6Path;
                ExcelFile7PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile7Path;
                ExcelFile8PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile8Path;
                ExcelFile9PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile9Path;
                ExcelFile10PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile10Path;
                ExcelFile11PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile11Path;
                ExcelFile12PathTextBox.Text = SettingsManager.CurrentSettings.ExcelFile12Path;

                // تحميل مسارات ملفات الوورد
                WordFile1PathTextBox.Text = SettingsManager.CurrentSettings.WordFile1Path;
                WordFile2PathTextBox.Text = SettingsManager.CurrentSettings.WordFile2Path;
                WordFile3PathTextBox.Text = SettingsManager.CurrentSettings.WordFile3Path;

                // عرض اللوجو إذا كان المسار موجودًا وصحيحًا
                if (!string.IsNullOrEmpty(SettingsManager.CurrentSettings.LogoPath) && File.Exists(SettingsManager.CurrentSettings.LogoPath))
                {
                    try
                    {
                        BitmapImage bitmap = new BitmapImage();
                        using (FileStream stream = File.OpenRead(SettingsManager.CurrentSettings.LogoPath))
                        {
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.StreamSource = stream;
                            bitmap.EndInit();
                        }
                        CompanyLogoImage.Source = bitmap;
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(HostWindow, "تحميل صورة الشعار", ex.InnerException ?? ex, "خطأ في الصورة");
                        CompanyLogoImage.Source = null; // مسح الصورة في حالة الخطأ
                    }
                }
                else
                {
                    CompanyLogoImage.Source = null; // مسح الصورة إذا كان المسار فارغًا أو غير موجودًا
                }
            }
            else // في حالة كانت إعدادات التطبيق غير متوفرة (null)
            {
                AppDialogs.Show("خطأ: إعدادات التطبيق غير متوفرة.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                CompanyNameTextBox.Text = string.Empty;
                OfficeWhatsAppTextBox.Text = string.Empty;
                OfficeWebsiteTextBox.Text = string.Empty;
                LogoPathTextBox.Text = string.Empty;
                ClientFilesPathTextBox.Text = string.Empty;
                DatabasePathTextBox.Text = string.Empty;
                AllowCustomDatabasePathCheckBox.IsChecked = false;

                ExcelFile1PathTextBox.Text = string.Empty;
                ExcelFile2PathTextBox.Text = string.Empty;
                ExcelFile3PathTextBox.Text = string.Empty;
                ExcelFile4PathTextBox.Text = string.Empty;
                ExcelFile5PathTextBox.Text = string.Empty;
                ExcelFile6PathTextBox.Text = string.Empty;
                ExcelFile7PathTextBox.Text = string.Empty;
                ExcelFile8PathTextBox.Text = string.Empty;
                ExcelFile9PathTextBox.Text = string.Empty;
                ExcelFile10PathTextBox.Text = string.Empty;
                ExcelFile11PathTextBox.Text = string.Empty;
                ExcelFile12PathTextBox.Text = string.Empty;

                WordFile1PathTextBox.Text = string.Empty;
                WordFile2PathTextBox.Text = string.Empty;
                WordFile3PathTextBox.Text = string.Empty;

                CompanyLogoImage.Source = null;
            }
        }

        private void SelectLogoButton_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = "Image files (*.png;*.jpeg;*.jpg;*.bmp)|*.png;*.jpeg;*.jpg;*.bmp|All files (*.*)|*.*";
            if (openFileDialog.ShowDialog() == true)
            {
                string appDataLogoFolder = AppProfile.RoamingPath("SimpleAccountingAppNew", "Logos");
                if (!string.IsNullOrEmpty(appDataLogoFolder))
                {
                    Directory.CreateDirectory(appDataLogoFolder);
                }
                else
                {
                    AppDialogs.Show("خطأ: تعذر تحديد مسار مجلد اللوجو.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                string fileName = Path.GetFileName(openFileDialog.FileName);
                string destinationPath = Path.Combine(appDataLogoFolder, fileName);
                try
                {
                    File.Copy(openFileDialog.FileName, destinationPath, true);
                    if (SettingsManager.CurrentSettings != null)
                    {
                        string? previousLogoPath =
                            SettingsManager.CurrentSettings.LogoPath;
                        SettingsManager.CurrentSettings.LogoPath = destinationPath;
                        // حفظ فوري حتى لا يضيع الاختيار عند إغلاق
                        // الصفحة — وفشله يرجع بالمسار ولا يعرض الجديد
                        if (!TrySaveSettingsOrWarn())
                        {
                            SettingsManager.CurrentSettings.LogoPath =
                                previousLogoPath;
                            return;
                        }
                        LogoPathTextBox.Text = destinationPath; // تحديث حقل اللوجو فقط دون مسح تعديلات غير محفوظة
                    }
                }
                catch (Exception ex)
                {
                    ArabicError.Show(HostWindow, "نسخ ملف اللوجو", ex.InnerException ?? ex, "خطأ في نسخ الملف");
                }
            }
        }

        private void SelectContractsPathButton_Click(object sender, RoutedEventArgs e)
        {
            var folderDialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "اختر مجلد حفظ العقود",
                InitialDirectory = SettingsManager.CurrentSettings?.ContractsPath ?? AppProfile.InitialDirectory
            };
            if (folderDialog.ShowDialog() == true)
            {
                ContractsPathTextBox.Text = folderDialog.FolderName;
            }
        }

        /// <summary>سطر حالة النسخة الشاملة: آخر نسخة وتنبيه القدم إن وجد.</summary>

        private void SelectClientFilesPathButton_Click(object sender, RoutedEventArgs e)
        {
            var folderDialog = new Microsoft.Win32.OpenFolderDialog
            {
                InitialDirectory = SettingsManager.CurrentSettings?.ClientFilesSavePath ?? AppProfile.InitialDirectory
            };
            if (folderDialog.ShowDialog() == true)
            {
                ClientFilesPathTextBox.Text = folderDialog.FolderName;
            }
        }

        private void SelectExcelFile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button clickedButton) return;

            string? excelProperty = clickedButton.Tag?.ToString();
            if (string.IsNullOrEmpty(excelProperty)) return;

            OpenFileDialog openFileDialog = new OpenFileDialog();
            // تعبئة القوالب (ClosedXML) تدعم .xlsx فقط — .xls القديمة لا تُقبل
            openFileDialog.Filter = "Excel Files (*.xlsx)|*.xlsx|All files (*.*)|*.*";
            openFileDialog.Title = "اختيار قالب إكسل (.xlsx)";

            if (openFileDialog.ShowDialog() == true)
            {
                string selectedFilePath = openFileDialog.FileName;
                string? excelGuidance = TemplatePathRules.WrongPickGuidance(selectedFilePath, excelSlot: true);
                if (excelGuidance != null)
                {
                    AppDialogs.Show(
                        $"صيغة الملف غير مدعومة لهذه الخانة: «{Path.GetFileName(selectedFilePath)}»\n\n" +
                        excelGuidance + "\n\n" +
                        "لم يتم تغيير الإعداد الحالي.",
                        "صيغة غير مدعومة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (SettingsManager.CurrentSettings != null)
                {
                    var propertyInfo = typeof(AppSettings).GetProperty(excelProperty);
                    if (propertyInfo != null && propertyInfo.CanWrite)
                    {
                        object? previousPath = propertyInfo.GetValue(
                            SettingsManager.CurrentSettings);
                        propertyInfo.SetValue(SettingsManager.CurrentSettings, selectedFilePath);
                        // حفظ فوري — وفشله يرجع بالمسار السابق
                        // ولا يعرض الجديد كأنه ثبت
                        if (!TrySaveSettingsOrWarn())
                        {
                            propertyInfo.SetValue(
                                SettingsManager.CurrentSettings, previousPath);
                            return;
                        }
                        if (FindName(excelProperty + "TextBox") is TextBox targetBox)
                            targetBox.Text = selectedFilePath; // دون إعادة تحميل الصفحة ومسح تعديلات غير محفوظة
                    }
                    else
                    {
                        AppDialogs.Show($"خطأ: لا يمكن الوصول إلى خاصية الإعدادات '{excelProperty}'.", "خطأ في الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }
    }
}
