using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Settings;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    public partial class SettingsPage : Page
    {
        private Button? _mergeConflictsButton;

        private bool _pendingScrollToCloudSync;
        private Page? _currentSubPage;

        public SettingsPage(bool scrollToCloudSync = false)
        {
            _pendingScrollToCloudSync = scrollToCloudSync;
            _hosting = new ReportsAdminContentBehavior(
                this, content => Content = content);
            InitializeComponent();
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
            RefreshCloudSyncStatus();

            // كشف تغييرات غير محفوظة للمضيف فقط (حارس مغادرة Shell):
            // لا يغيّر الحفظ الصريح، ويتجاهل صفحات الإعدادات الفرعية
            // داخل الإطار لأن لها حراسها الخاصة.
            EnableDirtyTracking(source =>
                !IsDescendantOf(source, SettingsFrame));
            ResetTrackedDirty();

            // القدوم من شارة حالة المزامنة: مرّر لبطاقة المزامنة السحابية
            // أسفل الصفحة وأبرزها بدل ترك المستخدم عند بيانات الشركة
            if (_pendingScrollToCloudSync)
                Loaded += (_, _) => Dispatcher.BeginInvoke(
                    new Action(ScrollToCloudSyncCard),
                    System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // اتساخ الإعدادات يشمل الصفحة الفرعية المفتوحة داخل
        // الإطار إن كانت مصدر تغييرات غير محفوظة.
        public bool HasUnsavedChanges =>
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
                BackupEncryptionPasswordBox.Clear();
                BackupEncryptionConfirmBox.Clear();
            }
            RefreshCloudSyncStatus();
            ResetTrackedDirty();
        }

        // قسم الإعدادات بمعامل section عند التهيئة وكل تحديث:
        // cloudSync يمرّر لبطاقة المزامنة، وأسماء الفرعيات تفتح
        // صفحتها داخل الإطار (W1 ينقل لمسار الفرعية مباشرة إن
        // أرادها مستضافة؛ هنا لا حلقة طلبات).
        private void ApplySettingsParameters(
            SimpleAccountingAppNew.Services.Navigation.NavigationParameters parameters)
        {
            string? section = parameters.GetString(
                SimpleAccountingAppNew.Services.Navigation.ShellParameterKeys.Section);
            if (string.IsNullOrWhiteSpace(section))
                return;
            if (section == "cloudSync")
            {
                _pendingScrollToCloudSync = true;
                if (IsLoaded)
                    Dispatcher.BeginInvoke(
                        new Action(ScrollToCloudSyncCard),
                        System.Windows.Threading.DispatcherPriority.Loaded);
                return;
            }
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
                OpenSubPageClassic(subPage);
        }

        private void CleanupCurrentSubPage()
        {
            if (_currentSubPage is
                SimpleAccountingAppNew.Services.Navigation.IShellPageLifecycle lifecycle)
                lifecycle.OnShellDispose();
            _currentSubPage = null;
        }

        private void ScrollToCloudSyncCard()
        {
            CloudSyncCard.BringIntoView();
            var originalBrush = CloudSyncCard.BorderBrush;
            var originalThickness = CloudSyncCard.BorderThickness;
            CloudSyncCard.BorderBrush = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString("#D4AC0D"));
            CloudSyncCard.BorderThickness = new Thickness(3);
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                CloudSyncCard.BorderBrush = originalBrush;
                CloudSyncCard.BorderThickness = originalThickness;
            };
            timer.Start();
            if (ReconcileRestoreButton.Visibility == Visibility.Visible)
                ReconcileRestoreButton.Focus();
            else
                CloudSyncButton.Focus();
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
            MessageBox.Show(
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
                BackupPathTextBox.Text = SettingsManager.CurrentSettings.BackupPath ?? string.Empty;
                AutoBackupCheckBox.IsChecked = SettingsManager.CurrentSettings.AutoBackup;
                FullBackupDestinationTextBox.Text =
                    SettingsManager.CurrentSettings.FullBackupDestinationPath ?? string.Empty;
                FullBackupScheduleCheckBox.IsChecked =
                    SettingsManager.CurrentSettings.FullBackupScheduleEnabled;
                FullBackupIntervalComboBox.SelectedIndex =
                    SettingsManager.CurrentSettings.FullBackupIntervalDays switch
                    {
                        <= 1 => 0,
                        >= 30 => 2,
                        _ => 1
                    };
                RefreshFullBackupStatus();
                BackupEncryptionCheckBox.IsChecked =
                    SettingsManager.CurrentSettings.BackupEncryptionEnabled;
                MaxLoginAttemptsTextBox.Text =
                    SettingsManager.CurrentSettings.MaxFailedLoginAttempts.ToString();
                IdleLockMinutesTextBox.Text =
                    SettingsManager.CurrentSettings.IdleSessionLockMinutes.ToString();
                RefreshBackupEncryptionStatus();
                LicenseValidityMonthsTextBox.Text =
                    SimpleAccountingAppNew.Services.LicenseExpiryLogic.NormalizeSettingMonths(
                        SettingsManager.CurrentSettings.LicenseValidityMonths).ToString();
                CustodyMaxAgeDaysTextBox.Text =
                    SimpleAccountingAppNew.Services.CustodyAgingLogic.NormalizeMaxAgeDays(
                        SettingsManager.CurrentSettings.CustodyMaxAgeDays).ToString();
                LogoPathTextBox.Text = SettingsManager.CurrentSettings.LogoPath ?? string.Empty;
                ClientFilesPathTextBox.Text = SettingsManager.CurrentSettings.ClientFilesSavePath;
                DatabasePathTextBox.Text = SettingsManager.CurrentSettings.DatabasePath; // مسار قاعدة البيانات للعرض فقط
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
                MessageBox.Show("خطأ: إعدادات التطبيق غير متوفرة.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                    MessageBox.Show("خطأ: تعذر تحديد مسار مجلد اللوجو.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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

        private void SelectBackupPathButton_Click(object sender, RoutedEventArgs e)
        {
            var folderDialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "اختر مجلد النسخ الاحتياطي",
                InitialDirectory = SettingsManager.CurrentSettings?.BackupPath ?? AppProfile.InitialDirectory
            };
            if (folderDialog.ShowDialog() == true)
            {
                BackupPathTextBox.Text = folderDialog.FolderName;
            }
        }

        private void SelectFullBackupDestinationButton_Click(object sender, RoutedEventArgs e)
        {
            var folderDialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "اختر مجلد وجهة النسخة الشاملة المجدولة (محلي فقط)",
                InitialDirectory = !string.IsNullOrWhiteSpace(FullBackupDestinationTextBox.Text)
                    ? FullBackupDestinationTextBox.Text
                    : AppProfile.InitialDirectory
            };
            if (folderDialog.ShowDialog() != true)
                return;
            try
            {
                // وجهة داخل مجلد مرفقات مرفوضة قبل اعتمادها
                new BackupService(null).ValidateFullBackupDestination(folderDialog.FolderName);
                FullBackupDestinationTextBox.Text = folderDialog.FolderName;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ArabicError.Format("اعتماد وجهة النسخة الشاملة",
                        ex.InnerException ?? ex),
                    "وجهة النسخة الشاملة",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>سطر حالة النسخة الشاملة: آخر نسخة وتنبيه القدم إن وجد.</summary>
        private void RefreshFullBackupStatus()
        {
            var settings = SettingsManager.CurrentSettings;
            if (settings == null)
                return;
            var decision = BackupSchedulerService.Evaluate(
                FullBackupScheduleCheckBox.IsChecked ?? true,
                FullBackupDestinationTextBox.Text,
                settings.FullBackupIntervalDays,
                settings.LastFullBackupUtc,
                DateTime.UtcNow);
            string last = settings.LastFullBackupUtc.HasValue
                ? $"آخر نسخة شاملة: {settings.LastFullBackupUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm}"
                : "لا توجد نسخة شاملة بعد";
            FullBackupStatusTextBlock.Text = decision.WarningMessage != null
                ? "⚠️ " + last + " — " + decision.WarningMessage.Replace("\n", " ")
                : last + (decision.State == FullBackupScheduleState.Disabled
                    ? " — الجدولة معطلة"
                    : decision.NextDueUtc.HasValue
                        ? $" — النسخة المجدولة التالية بعد {decision.NextDueUtc.Value.ToLocalTime():yyyy-MM-dd}"
                        : string.Empty);
            FullBackupStatusTextBlock.Foreground = decision.WarningMessage != null
                ? System.Windows.Media.Brushes.DarkOrange
                : System.Windows.Media.Brushes.Gray;
        }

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
                    MessageBox.Show(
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
                        MessageBox.Show($"خطأ: لا يمكن الوصول إلى خاصية الإعدادات '{excelProperty}'.", "خطأ في الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private void SelectWordFile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button clickedButton) return;

            string? wordProperty = clickedButton.Tag?.ToString();
            if (string.IsNullOrEmpty(wordProperty)) return;

            OpenFileDialog openFileDialog = new OpenFileDialog();
            // تعبئة القوالب (OpenXml) تدعم .docx فقط — .doc القديمة لا تُقبل
            openFileDialog.Filter = "Word Documents (*.docx)|*.docx|All files (*.*)|*.*";
            openFileDialog.Title = "اختيار قالب وورد (.docx)";

            if (openFileDialog.ShowDialog() == true)
            {
                string selectedFilePath = openFileDialog.FileName;
                string? wordGuidance = TemplatePathRules.WrongPickGuidance(selectedFilePath, excelSlot: false);
                if (wordGuidance != null)
                {
                    MessageBox.Show(
                        $"صيغة الملف غير مدعومة لهذه الخانة: «{Path.GetFileName(selectedFilePath)}»\n\n" +
                        wordGuidance + "\n\n" +
                        "لم يتم تغيير الإعداد الحالي.",
                        "صيغة غير مدعومة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (SettingsManager.CurrentSettings != null)
                {
                    var propertyInfo = typeof(AppSettings).GetProperty(wordProperty);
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
                        if (FindName(wordProperty + "TextBox") is TextBox targetBox)
                            targetBox.Text = selectedFilePath; // دون إعادة تحميل الصفحة ومسح تعديلات غير محفوظة
                    }
                    else
                    {
                        MessageBox.Show($"خطأ: لا يمكن الوصول إلى خاصية الإعدادات '{wordProperty}'.", "خطأ في الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private static bool IsSupportedTemplateExtension(string? filePath, string requiredExtension) =>
            TemplatePathRules.IsSupportedExtension(filePath, requiredExtension);

        /// <summary>
        /// زر «مسح» بجوار كل خانة قالب (إكسل 1-12 ووورد 1-3):
        /// الحقول للقراءة فقط، فمسار بصيغة خاطئة دخل من نسخة أقدم
        /// كان يحبس حفظ الإعدادات بلا مخرج. المسح يفرّغ المسار
        /// فقط (الملف لا يُحذف) ويحفظ فورًا كاختيار ملف، دون إعادة
        /// تحميل الصفحة أو مسّ تعديلات أخرى غير محفوظة.
        /// </summary>
        private void ClearTemplatePath_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button clickedButton) return;

            string? templateProperty = clickedButton.Tag?.ToString();
            if (SettingsManager.CurrentSettings == null) return;

            var templatePropertyInfo = templateProperty != null
                ? typeof(AppSettings).GetProperty(templateProperty)
                : null;
            object? previousTemplatePath = templatePropertyInfo?.GetValue(
                SettingsManager.CurrentSettings);
            if (!TemplatePathRules.TryClearTemplatePath(
                    SettingsManager.CurrentSettings, templateProperty))
            {
                MessageBox.Show($"خطأ: لا يمكن الوصول إلى خاصية الإعدادات '{templateProperty}'.", "خطأ في الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            // حفظ فوري كاختيار الملف — وفشله يرجع بالمسار السابق
            // ولا يفرّغ الخانة كأن المسح ثبت
            if (!TrySaveSettingsOrWarn())
            {
                templatePropertyInfo?.SetValue(
                    SettingsManager.CurrentSettings, previousTemplatePath);
                return;
            }
            if (FindName(templateProperty + "TextBox") is TextBox targetBox)
                targetBox.Text = string.Empty; // دون إعادة تحميل الصفحة ومسح تعديلات غير محفوظة
        }

        /// <summary>
        /// يتحقق من مسارات القوالب المكتوبة يدويًا في حقول الإعدادات قبل الحفظ:
        /// إكسل .xlsx فقط ووورد .docx فقط. يعيد false (مع رسالة) عند وجود مسار غير مدعوم.
        /// </summary>
        private bool ValidateTemplatePathsBeforeSave()
        {
            var invalid = new List<string>();

            var excelBoxes = new[]
            {
                ExcelFile1PathTextBox, ExcelFile2PathTextBox, ExcelFile3PathTextBox, ExcelFile4PathTextBox,
                ExcelFile5PathTextBox, ExcelFile6PathTextBox, ExcelFile7PathTextBox, ExcelFile8PathTextBox,
                ExcelFile9PathTextBox, ExcelFile10PathTextBox, ExcelFile11PathTextBox, ExcelFile12PathTextBox
            };
            for (int i = 0; i < excelBoxes.Length; i++)
            {
                string path = excelBoxes[i].Text.Trim();
                if (path.Length > 0 && !IsSupportedTemplateExtension(path, ".xlsx"))
                    invalid.Add($"ملف إكسل {i + 1}: {path}");
            }

            var wordBoxes = new[] { WordFile1PathTextBox, WordFile2PathTextBox, WordFile3PathTextBox };
            for (int i = 0; i < wordBoxes.Length; i++)
            {
                string path = wordBoxes[i].Text.Trim();
                if (path.Length > 0 && !IsSupportedTemplateExtension(path, ".docx"))
                    invalid.Add($"ملف وورد {i + 1}: {path}");
            }

            if (invalid.Count == 0) return true;

            MessageBox.Show(
                "لم يتم حفظ الإعدادات لأن مسارات القوالب التالية بصيغة غير مدعومة:\n\n" +
                string.Join("\n", invalid) +
                "\n\nقوالب الإكسل يجب أن تكون .xlsx فقط (ليس .xls)، وقوالب الوورد .docx فقط (ليس .doc)، " +
                "لأن الصيغ القديمة لا تُعبَّأ ببيانات العميل.\n" +
                "حوّل كل ملف من داخل Excel/Word بحفظه بالصيغة الجديدة ثم اختره، " +
                "أو امسح المسار بزر «مسح» بجوار الخانة نفسها (يمسح المسار فقط ولا يحذف الملف).\n" +
                "وإن كان الملف وورد فمكانه خانات «مسار ملف وورد 1-3» أسفل «مسار ملف إكسل 12»، " +
                "وإن كان إكسل فمكانه خانات «مسار ملف إكسل 1-12» أعلى خانات الوورد.",
                "صيغة قالب غير مدعومة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private void RefreshBackupEncryptionStatus()
        {
            bool hasPassword = BackupEncryptionPolicy.HasStoredPassword;
            BackupEncryptionStatusTextBlock.Text = hasPassword
                ? "كلمة سر محفوظة على هذا الجهاز (مشفرة بحماية ويندوز DPAPI ولا تظهر هنا) — اترك الحقلين فارغين للإبقاء عليها."
                : "لا توجد كلمة سر محفوظة على هذا الجهاز بعد — عيّنها قبل تفعيل التشفير.";
            DeleteBackupPasswordButton.IsEnabled = hasPassword;
        }

        private void DeleteBackupPasswordButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            bool confirmed = SafeConfirm.Ask(Window.GetWindow(this),
                "حذف كلمة سر تشفير النسخ المحفوظة على هذا الجهاز؟\n\n" +
                "• النسخ المشفرة ونسخة Google Drive المشفرة لن تُفك من هذا الجهاز " +
                "إلا بإدخال كلمة السر يدويًا عند الاستعادة/التنزيل.\n" +
                "• إن نسيت كلمة السر نفسها فالنسخ المشفرة ضائعة نهائيًا — لا استرداد.\n" +
                "• إن كان التشفير مفعَّلًا ستفشل النسخ والمزامنة صراحة حتى تعيّن " +
                "كلمة سر جديدة أو تعطّل التشفير.",
                "حذف كلمة سر التشفير المحفوظة",
                yesText: "نعم، احذفها", noText: "لا، إبقاء");
            if (!confirmed)
                return;
            try
            {
                BackupEncryptionPolicy.DeleteStoredPassword();
                BackupEncryptionPasswordBox.Clear();
                BackupEncryptionConfirmBox.Clear();
                RefreshBackupEncryptionStatus();
                MessageBox.Show("حُذفت كلمة السر المحفوظة من هذا الجهاز.",
                    "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ArabicError.Format("حذف كلمة سر التشفير المحفوظة",
                        ex.InnerException ?? ex),
                    "أمان النسخ والمزامنة",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// تحقق قسم أمان النسخ قبل أي حفظ: أرقام ضمن حدودها، وكلمة
        /// سر جديدة متطابقة وكافية، وتأكيد صريح عند التفعيل/التغيير/
        /// التعطيل لأن نسيانها فقدان نهائي للنسخ المشفرة.
        /// يعيد false بعد رسالة عربية إن رُفض الحفظ كله.
        /// </summary>
        private bool ValidateSecuritySettingsBeforeSave(
            out int maxAttempts, out int idleMinutes, out string? newPassword)
        {
            maxAttempts = 5;
            idleMinutes = 0;
            newPassword = null;

            if (!int.TryParse(MaxLoginAttemptsTextBox.Text.Trim(), out maxAttempts) ||
                maxAttempts < 0 || maxAttempts > LoginAttemptLimiter.MaxConfigurableAttempts)
            {
                MessageBox.Show(
                    $"حد محاولات الدخول يجب أن يكون رقمًا بين 0 (معطَّل) و{LoginAttemptLimiter.MaxConfigurableAttempts}.",
                    "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Warning);
                MaxLoginAttemptsTextBox.Focus();
                return false;
            }
            if (!int.TryParse(IdleLockMinutesTextBox.Text.Trim(), out idleMinutes) ||
                idleMinutes < 0 || idleMinutes > 480)
            {
                MessageBox.Show(
                    "قفل الخمول يجب أن يكون رقم دقائق بين 0 (معطَّل) و480.",
                    "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Warning);
                IdleLockMinutesTextBox.Focus();
                return false;
            }

            string password = BackupEncryptionPasswordBox.Password;
            string confirm = BackupEncryptionConfirmBox.Password;
            bool encryptionWanted = BackupEncryptionCheckBox.IsChecked == true;
            bool wasEnabled = SettingsManager.CurrentSettings.BackupEncryptionEnabled;

            if (!string.IsNullOrEmpty(password) || !string.IsNullOrEmpty(confirm))
            {
                if (password.Length < BackupFileEncryption.MinPasswordLength)
                {
                    MessageBox.Show(
                        $"كلمة سر التشفير يجب أن تكون {BackupFileEncryption.MinPasswordLength} أحرف على الأقل — وكلما طالت كان أفضل، فهي حماية النسخة كلها.",
                        "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    BackupEncryptionPasswordBox.Focus();
                    return false;
                }
                if (password != confirm)
                {
                    MessageBox.Show("كلمة سر التشفير وتأكيدها غير متطابقين.",
                        "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    BackupEncryptionConfirmBox.Focus();
                    return false;
                }
                newPassword = password;
            }

            if (encryptionWanted && newPassword == null &&
                !BackupEncryptionPolicy.HasStoredPassword)
            {
                MessageBox.Show(
                    "لا يمكن تفعيل التشفير بلا كلمة سر: عيّن كلمة سر التشفير وأكّدها أولًا. " +
                    "تذكّر: نسيانها يعني فقدان النسخ المشفرة نهائيًا.",
                    "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Warning);
                BackupEncryptionPasswordBox.Focus();
                return false;
            }

            // تأكيد صريح عند قرارات لا رجعة في أثرها على النسخ القائمة
            string? confirmMessage = null;
            if (encryptionWanted && !wasEnabled)
                confirmMessage =
                    "تفعيل تشفير النسخ الاحتياطية وملف Google Drive؟\n\n" +
                    "• النسخ الجديدة ورفع Drive التالي ستكون مشفرة بكلمة سرك.\n" +
                    "• نسيان كلمة السر = فقدان تلك النسخ نهائيًا، بلا أي استرداد.\n" +
                    "• فعّلها بنفس كلمة السر على كل جهاز يزامن نفس حساب Drive.";
            else if (newPassword != null && BackupEncryptionPolicy.HasStoredPassword)
                confirmMessage =
                    "تغيير كلمة سر تشفير النسخ؟\n\n" +
                    "• النسخ الجديدة ورفع Drive التالي بكلمة السر الجديدة.\n" +
                    "• النسخ المشفرة القديمة تبقى بكلمة السر القديمة — إن نسيتها ضاعت.\n" +
                    "• حدّث كلمة السر على كل جهاز يزامن نفس حساب Drive.";
            else if (!encryptionWanted && wasEnabled)
                confirmMessage =
                    "تعطيل تشفير النسخ الاحتياطية وملف Google Drive؟\n\n" +
                    "• النسخ الجديدة صريحة، ونسخة Drive تُعاد صريحة في المزامنة التالية.\n" +
                    "• النسخ المشفرة القديمة تبقى مشفرة وتحتاج كلمة سرها عند الاستعادة.";
            if (confirmMessage != null &&
                !SafeConfirm.Ask(Window.GetWindow(this), confirmMessage,
                    "أمان النسخ والمزامنة",
                    yesText: "نعم، متابعة", noText: "لا، إلغاء الحفظ"))
                return false;

            return true;
        }

        /// <summary>
        /// تحقق إعدادات النسخ قبل أي تعديل في الذاكرة: مجلد النسخ
        /// ووجهة الشاملة المجدولة (المكتوبة يدويًا أيضًا، لا
        /// المختارة بالحوار فقط) مساران صالحان قابلان للإنشاء
        /// ولا يطابقان ملفًا، والوجهة خارج مجلدات المرفقات.
        /// فراغ مجلد النسخ يعني الافتراضي، وفراغ الوجهة يبقى
        /// حالة تحذير الجدولة القائمة لا خطأ حفظ.
        /// </summary>
        private bool ValidateBackupSettingsBeforeSave(
            out string backupPath, out string fullBackupDestination)
        {
            backupPath = BackupPathTextBox.Text.Trim();
            fullBackupDestination = FullBackupDestinationTextBox.Text.Trim();
            try
            {
                if (backupPath.Length > 0)
                {
                    backupPath = System.IO.Path.GetFullPath(backupPath);
                    if (System.IO.File.Exists(backupPath))
                        throw new ArgumentException(
                            "مجلد النسخ الاحتياطي يجب أن يكون مجلدًا لا ملفًا: " + backupPath);
                    System.IO.Directory.CreateDirectory(backupPath);
                }
                if (fullBackupDestination.Length > 0)
                {
                    fullBackupDestination =
                        System.IO.Path.GetFullPath(fullBackupDestination);
                    new BackupService(null)
                        .ValidateFullBackupDestination(fullBackupDestination);
                    System.IO.Directory.CreateDirectory(fullBackupDestination);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "إعدادات النسخ غير صالحة فلم يُحفظ شيء.\n\n" +
                    ArabicError.Format("التحقق من إعدادات النسخ",
                        ex.InnerException ?? ex),
                    "إعدادات النسخ الاحتياطي",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (FullBackupIntervalComboBox.SelectedIndex < 0
                || FullBackupIntervalComboBox.SelectedIndex > 2)
            {
                MessageBox.Show(
                    "اختر فترة النسخة الشاملة المجدولة (يوميًا/أسبوعيًا/شهريًا) فلم يُحفظ شيء.",
                    "إعدادات النسخ الاحتياطي",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return true;
        }

        private void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            SaveSettings();
        }

        // حفظ حارس المغادرة بمسار زر الحفظ نفسه؛ true فقط إن
        // ثبتت الكتابة فعلًا.
        private bool SaveSettings()
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return false;
            if (SettingsManager.CurrentSettings == null) return false;
            if (!ValidateTemplatePathsBeforeSave()) return false;
            if (!ValidateBackupSettingsBeforeSave(
                    out string validatedBackupPath,
                    out string validatedFullBackupDestination))
                return false;
            if (!ValidateSecuritySettingsBeforeSave(
                    out int maxLoginAttempts, out int idleLockMinutes,
                    out string? newEncryptionPassword))
                return false;
            // إعدادا بندي 18 و19: أعداد صحيحة موجبة ضمن حد معقول
            if (!int.TryParse(LicenseValidityMonthsTextBox.Text.Trim(), out int licenseMonths) ||
                licenseMonths <= 0 ||
                licenseMonths > SimpleAccountingAppNew.Services.LicenseExpiryLogic.MaxValidityMonths)
            {
                MessageBox.Show("مدة صلاحية الرخصة يجب أن تكون عدد أشهر صحيحًا بين 1 و120 (الافتراضي الموثق 12).",
                    "إعداد غير صحيح", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (!int.TryParse(CustodyMaxAgeDaysTextBox.Text.Trim(), out int custodyDays) ||
                custodyDays <= 0 || custodyDays > 365)
            {
                MessageBox.Show("مدة تنبيه العهدة يجب أن تكون عدد أيام صحيحًا بين 1 و365 (الافتراضي 30).",
                    "إعداد غير صحيح", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            // خانة السماح بمسار مخصص: تبديلها مع مسار مخزن مخصص
            // يبدّل القاعدة الحية نفسها عند إعادة التشغيل، فلا يُحفظ
            // صامتًا. قارن المسار الحي الفعلي قبل التبديل بما سيصير
            // بعده، وإن اختلفا فتأكيد صريح يسمي المسارين ويطلب
            // إعادة التشغيل — قبل أي تعديل في الذاكرة أو حفظ كلمة سر.
            // الرفض يرجع بالخانة لقيمتها ولا يُحفظ التبديل ولا الحفظ كله.
            bool previousAllowCustomDatabasePath =
                SettingsManager.CurrentSettings.AllowCustomDatabasePath;
            bool requestedAllowCustomDatabasePath =
                AllowCustomDatabasePathCheckBox.IsChecked ?? false;
            string? liveDatabasePathAfterSwitch = null;
            if (requestedAllowCustomDatabasePath != previousAllowCustomDatabasePath)
            {
                string liveDatabasePathBefore;
                try
                {
                    liveDatabasePathBefore = DataMigration.GetDatabasePath();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "تعذر تحديد مسار قاعدة البيانات الحي الحالي، " +
                        "فلم يُحفظ تبديل خانة السماح ولا الإعدادات.\n\n" +
                        ArabicError.Format("تحديد مسار قاعدة البيانات",
                            ex.InnerException ?? ex),
                        "مسار قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                    AllowCustomDatabasePathCheckBox.IsChecked =
                        previousAllowCustomDatabasePath;
                    return false;
                }
                string liveDatabasePathAfter =
                    SettingsPageLogic.EffectiveLiveDatabasePath(
                        requestedAllowCustomDatabasePath,
                        SettingsManager.CurrentSettings.DatabasePath,
                        DataMigration.DefaultDatabasePath);
                if (!SettingsPageLogic.DatabasePathsEqual(
                        liveDatabasePathBefore, liveDatabasePathAfter))
                {
                    bool switchConfirmed = SafeConfirm.Ask(
                        Window.GetWindow(this),
                        SettingsPageLogic.DatabasePathSwitchConfirmation(
                            liveDatabasePathBefore, liveDatabasePathAfter),
                        "تبديل مسار قاعدة البيانات الحي",
                        yesText: "نعم، احفظ التبديل",
                        noText: "لا، إلغاء الحفظ");
                    if (!switchConfirmed)
                    {
                        AllowCustomDatabasePathCheckBox.IsChecked =
                            previousAllowCustomDatabasePath;
                        return false;
                    }
                    liveDatabasePathAfterSwitch = liveDatabasePathAfter;
                }
            }

            SettingsManager.CurrentSettings.CompanyName = CompanyNameTextBox.Text;
            SettingsManager.CurrentSettings.CompanyAddress = CompanyAddressTextBox.Text.Trim();
            SettingsManager.CurrentSettings.CompanyPhone = CompanyPhoneTextBox.Text.Trim();
            SettingsManager.CurrentSettings.CompanyEmail = CompanyEmailTextBox.Text.Trim();
            SettingsManager.CurrentSettings.OfficeWhatsApp = OfficeWhatsAppTextBox.Text.Trim();
            SettingsManager.CurrentSettings.OfficeWebsite = OfficeWebsiteTextBox.Text.Trim();
            // لقطة إعدادات النسخ قبل التعديل: فشل الحفظ يرجع
            // بها في الذاكرة والواجهة، فلا تثبت صامتًا في أول
            // حفظ لاحق ناجح رغم رسالة فشل هذا الحفظ
            var backupSettingsSnapshot = (
                BackupPath: SettingsManager.CurrentSettings.BackupPath,
                AutoBackup: SettingsManager.CurrentSettings.AutoBackup,
                FullDestination: SettingsManager.CurrentSettings.FullBackupDestinationPath,
                ScheduleEnabled: SettingsManager.CurrentSettings.FullBackupScheduleEnabled,
                IntervalDays: SettingsManager.CurrentSettings.FullBackupIntervalDays,
                EncryptionEnabled: SettingsManager.CurrentSettings.BackupEncryptionEnabled);

            SettingsManager.CurrentSettings.ContractsPath = ContractsPathTextBox.Text;
            SettingsManager.CurrentSettings.BackupPath = validatedBackupPath;
            SettingsManager.CurrentSettings.AutoBackup = AutoBackupCheckBox.IsChecked ?? true;
            SettingsManager.CurrentSettings.FullBackupDestinationPath =
                validatedFullBackupDestination;
            SettingsManager.CurrentSettings.FullBackupScheduleEnabled =
                FullBackupScheduleCheckBox.IsChecked ?? true;
            SettingsManager.CurrentSettings.FullBackupIntervalDays =
                FullBackupIntervalComboBox.SelectedIndex switch
                {
                    0 => 1,
                    2 => 30,
                    _ => 7
                };
            SettingsManager.CurrentSettings.LicenseValidityMonths = licenseMonths;
            SettingsManager.CurrentSettings.CustodyMaxAgeDays = custodyDays;
            SettingsManager.CurrentSettings.ClientFilesSavePath = ClientFilesPathTextBox.Text;

            SettingsManager.CurrentSettings.ExcelFile1Path = ExcelFile1PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile2Path = ExcelFile2PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile3Path = ExcelFile3PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile4Path = ExcelFile4PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile5Path = ExcelFile5PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile6Path = ExcelFile6PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile7Path = ExcelFile7PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile8Path = ExcelFile8PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile9Path = ExcelFile9PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile10Path = ExcelFile10PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile11Path = ExcelFile11PathTextBox.Text;
            SettingsManager.CurrentSettings.ExcelFile12Path = ExcelFile12PathTextBox.Text;

            SettingsManager.CurrentSettings.WordFile1Path = WordFile1PathTextBox.Text;
            SettingsManager.CurrentSettings.WordFile2Path = WordFile2PathTextBox.Text;
            SettingsManager.CurrentSettings.WordFile3Path = WordFile3PathTextBox.Text;

            SettingsManager.CurrentSettings.AllowCustomDatabasePath = requestedAllowCustomDatabasePath;
            SettingsManager.CurrentSettings.BackupEncryptionEnabled =
                BackupEncryptionCheckBox.IsChecked == true;
            SettingsManager.CurrentSettings.MaxFailedLoginAttempts = maxLoginAttempts;
            SettingsManager.CurrentSettings.IdleSessionLockMinutes = idleLockMinutes;

            try
            {
                if (newEncryptionPassword != null)
                    BackupEncryptionPolicy.SavePassword(newEncryptionPassword);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "تعذر حفظ كلمة سر التشفير، ولم تُحفظ الإعدادات.\n\n" +
                    ArabicError.Format("حفظ كلمة سر التشفير",
                        ex.InnerException ?? ex),
                    "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            // نجاح الحفظ يُبنى على ثبوت الكتابة: SaveSettings
            // القديمة تبتلع الفشل فكانت رسالة النجاح تظهر ولو لم
            // يُكتب شيء. عند الفشل لا رسالة نجاح، وتبديل خانة
            // المسار يرجع في الذاكرة والواجهة حتى لا يثبت صامتًا
            // في أول حفظ لاحق ناجح.
            if (!SettingsManager.TrySaveSettings(out string? saveError))
            {
                SettingsManager.CurrentSettings.BackupPath =
                    backupSettingsSnapshot.BackupPath;
                SettingsManager.CurrentSettings.AutoBackup =
                    backupSettingsSnapshot.AutoBackup;
                SettingsManager.CurrentSettings.FullBackupDestinationPath =
                    backupSettingsSnapshot.FullDestination;
                SettingsManager.CurrentSettings.FullBackupScheduleEnabled =
                    backupSettingsSnapshot.ScheduleEnabled;
                SettingsManager.CurrentSettings.FullBackupIntervalDays =
                    backupSettingsSnapshot.IntervalDays;
                SettingsManager.CurrentSettings.BackupEncryptionEnabled =
                    backupSettingsSnapshot.EncryptionEnabled;
                BackupPathTextBox.Text = backupSettingsSnapshot.BackupPath ?? string.Empty;
                AutoBackupCheckBox.IsChecked = backupSettingsSnapshot.AutoBackup;
                FullBackupDestinationTextBox.Text =
                    backupSettingsSnapshot.FullDestination ?? string.Empty;
                FullBackupScheduleCheckBox.IsChecked =
                    backupSettingsSnapshot.ScheduleEnabled;
                BackupEncryptionCheckBox.IsChecked =
                    backupSettingsSnapshot.EncryptionEnabled;
                SettingsManager.CurrentSettings.AllowCustomDatabasePath =
                    previousAllowCustomDatabasePath;
                AllowCustomDatabasePathCheckBox.IsChecked =
                    previousAllowCustomDatabasePath;
                MessageBox.Show(
                    "لم تُحفظ الإعدادات: " + saveError,
                    "خطأ في حفظ الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            BackupEncryptionPasswordBox.Clear();
            BackupEncryptionConfirmBox.Clear();
            RefreshBackupEncryptionStatus();
            RefreshFullBackupStatus();
            ResetTrackedDirty();
            MessageBox.Show(
                "تم حفظ الإعدادات بنجاح." +
                (liveDatabasePathAfterSwitch != null
                    ? "\n\nأعد تشغيل البرنامج لتطبيق تبديل مسار قاعدة " +
                      "البيانات الحي إلى:\n" + liveDatabasePathAfterSwitch
                    : string.Empty),
                "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        private void ManageEngineersButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSubPage(
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.ManageEngineers,
                () => new ManageEngineersPage());
        }

        private void ManageLicenseCostsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSubPage(
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.ManageLicenseCosts,
                () => new ManageLicenseCostsPage());
        }

        private void MaterialPricesButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSubPage(
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.MaterialPrices,
                () => new MaterialPricesPage());
        }

        private void ManageClientModelsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSubPage(
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.ManageClientModels,
                () => new ManageClientModelsPage());
        }

        private void ManageTemplatePlaceholdersButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSubPage(
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.ManageTemplatePlaceholders,
                () => new ManageTemplatePlaceholdersPage());
        }

        // فرعية الإعدادات وجهة رئيسية: طلب مسار مستضافًا مع
        // مشترك، وإطار الإعدادات الكلاسيكي بلا مشترك كما كان.
        private void OpenSubPage(string routeKey, Func<Page> classicPage)
        {
            if (TryRequestRoute(routeKey))
                return;
            OpenSubPageClassic(classicPage());
        }

        private void OpenSubPageClassic(Page subPage)
        {
            // تبديل فرعية متسخة لا يفقد تعديلها صامتًا.
            if (_currentSubPage is
                    SimpleAccountingAppNew.Services.IUnsavedChangesSource current
                && current.HasUnsavedChanges
                && !SafeConfirm.Ask(
                    Window.GetWindow(this),
                    "توجد تغييرات غير محفوظة في الصفحة الفرعية الحالية. تجاهلها وفتح الصفحة المطلوبة؟",
                    "تغييرات غير محفوظة",
                    yesText: "نعم، تجاهل", noText: "لا، البقاء"))
                return;
            CleanupCurrentSubPage();
            _currentSubPage = subPage;
            WireSubPage(subPage);
            SettingsTitleTextBlock.Visibility = Visibility.Collapsed;
            SettingsScrollViewer.Visibility = Visibility.Collapsed;
            SettingsActionButtonsPanel.Visibility = Visibility.Collapsed;
            SettingsFrame.Visibility = Visibility.Visible;
            SettingsFrame.Navigate(subPage);
            BackToSettingsButton.Visibility = Visibility.Visible;
        }

        // طلبات الفرعية داخل الإطار الكلاسيكي تُمرَّر للأعلى حتى
        // لا تضيع إن كانت الإعدادات نفسها مستضافة.
        private void WireSubPage(Page subPage)
        {
            switch (subPage)
            {
                case ManageEngineersPage engineers:
                    engineers.IsShellHosted = IsShellHosted;
                    engineers.RouteRequested += (_, request) =>
                        RaiseRouteRequested(request);
                    engineers.WindowNavigationRequested += (_, window) =>
                        RaiseWindowNavigationRequested(window);
                    engineers.CloseRequested += (_, _) =>
                        BackToSettingsButton_Click(this, new RoutedEventArgs());
                    break;
                case ManageLicenseCostsPage licenseCosts:
                    licenseCosts.IsShellHosted = IsShellHosted;
                    licenseCosts.RouteRequested += (_, request) =>
                        RaiseRouteRequested(request);
                    licenseCosts.WindowNavigationRequested += (_, window) =>
                        RaiseWindowNavigationRequested(window);
                    licenseCosts.CloseRequested += (_, _) =>
                        BackToSettingsButton_Click(this, new RoutedEventArgs());
                    break;
                case MaterialPricesPage materialPrices:
                    materialPrices.IsShellHosted = IsShellHosted;
                    materialPrices.RouteRequested += (_, request) =>
                        RaiseRouteRequested(request);
                    materialPrices.WindowNavigationRequested += (_, window) =>
                        RaiseWindowNavigationRequested(window);
                    materialPrices.CloseRequested += (_, _) =>
                        BackToSettingsButton_Click(this, new RoutedEventArgs());
                    break;
                case ManageClientModelsPage clientModels:
                    clientModels.IsShellHosted = IsShellHosted;
                    clientModels.RouteRequested += (_, request) =>
                        RaiseRouteRequested(request);
                    clientModels.WindowNavigationRequested += (_, window) =>
                        RaiseWindowNavigationRequested(window);
                    clientModels.CloseRequested += (_, _) =>
                        BackToSettingsButton_Click(this, new RoutedEventArgs());
                    break;
                case ManageTemplatePlaceholdersPage placeholders:
                    placeholders.IsShellHosted = IsShellHosted;
                    placeholders.RouteRequested += (_, request) =>
                        RaiseRouteRequested(request);
                    placeholders.WindowNavigationRequested += (_, window) =>
                        RaiseWindowNavigationRequested(window);
                    placeholders.CloseRequested += (_, _) =>
                        BackToSettingsButton_Click(this, new RoutedEventArgs());
                    break;
            }
        }

        private void BackToSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            // رجوع من فرعية متسخة لا يفقد تعديلها صامتًا.
            if (_currentSubPage is
                    SimpleAccountingAppNew.Services.IUnsavedChangesSource current
                && current.HasUnsavedChanges
                && !SafeConfirm.Ask(
                    Window.GetWindow(this),
                    "توجد تغييرات غير محفوظة في الصفحة الفرعية. تجاهلها والرجوع للإعدادات؟",
                    "تغييرات غير محفوظة",
                    yesText: "نعم، تجاهل", noText: "لا، البقاء"))
                return;
            CleanupCurrentSubPage();
            // إظهار المحتوى الأصلي وإخفاء Frame
            SettingsTitleTextBlock.Visibility = Visibility.Visible;
            SettingsScrollViewer.Visibility = Visibility.Visible;
            SettingsActionButtonsPanel.Visibility = Visibility.Visible;
            SettingsFrame.Visibility = Visibility.Collapsed;
            SettingsFrame.Navigate(null);
            BackToSettingsButton.Visibility = Visibility.Collapsed;
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            // طلب مسار الرئيسية مستضافًا مع مشترك؛ بلا مشترك
            // العودة الكلاسيكية بتمييز الاستضافة كما كانت.
            NavigateToRouteOrClassicAction(
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home,
                null, () => SettingsHomeNavigation.GoHome(this));
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                Application.Current.Shutdown();
            }
        }

        private void AllowCustomDatabasePathCheckBox_CheckedChanged(object sender, RoutedEventArgs e)
        {
            DatabasePathTextBox.IsEnabled = AllowCustomDatabasePathCheckBox.IsChecked ?? false;
            SelectDatabasePathButton.IsEnabled = AllowCustomDatabasePathCheckBox.IsChecked ?? false;
        }

        private void SelectDatabasePathButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            if (!(AllowCustomDatabasePathCheckBox.IsChecked ?? false))
            {
                MessageBox.Show("يجب تفعيل خيار 'السماح بتغيير مسار قاعدة البيانات' أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SaveFileDialog saveFileDialog = new SaveFileDialog();
            saveFileDialog.Filter = "SQLite Database (*.db)|*.db|All files (*.*)|*.*";
            saveFileDialog.Title = "اختيار مسار قاعدة البيانات";
            saveFileDialog.FileName = "simpleaccounting.db";

            if (saveFileDialog.ShowDialog() == true)
            {
                string newPath = saveFileDialog.FileName;

                if (SettingsManager.ValidateDatabasePath(newPath))
                {
                    if (SettingsManager.ChangeDatabasePath(newPath))
                    {
                        // رسالة النجاح وإعادة التشغيل من ChangeDatabasePath نفسه
                        DatabasePathTextBox.Text = newPath;
                        AllowCustomDatabasePathCheckBox.IsChecked =
                            SettingsManager.CurrentSettings.AllowCustomDatabasePath;
                    }
                }
                else
                {
                    MessageBox.Show("المسار المحدد غير صالح. يرجى اختيار مسار ينتهي بـ .db", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }


        private async void CheckForUpdatesButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            var updateService = new Services.UpdateService();

            // لا حفظ هنا: خيارات المصدر/القناة/الرابط معطّلة بوسم
            // صريح حتى تُنفَّذ، والتحقق يعمل بالمصدر الحالي GitHub
            // الثابت في UpdateService — حفظ قيم ميتة كان يوحي
            // بأنها مؤثرة.

            // إظهار رسالة جاري التحقق
            var checkingWindow = new System.Windows.Window
            {
                Title = "التحقق من التحديثات",
                Width = 400,
                Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                ResizeMode = System.Windows.ResizeMode.NoResize,
                Background = System.Windows.Media.Brushes.White
            };

            var grid = new System.Windows.Controls.Grid();
            var textBlock = new System.Windows.Controls.TextBlock
            {
                Text = "جاري التحقق من التحديثات...",
                FontSize = 16,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };
            grid.Children.Add(textBlock);
            checkingWindow.Content = grid;

            checkingWindow.Show();

            try
            {
                var checkResult =
                    await updateService.CheckForUpdatesDetailedAsync();
                var release = checkResult.Release;

                checkingWindow.Close();

                if (checkResult.Outcome ==
                    Services.UpdateService.UpdateCheckOutcome.Failed)
                {
                    // فشل الفحص لا يُعرض «محدث» أبدًا
                    MessageBox.Show(
                        checkResult.Error ?? "تعذر فحص التحديثات.",
                        "تعذر فحص التحديثات",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                else if (release != null)
                {
                    var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"يوجد إصدار جديد متاح: {release.TagName}\n\nهل تريد تحديث البرنامج الآن؟", "تحديث متاح");

                    if (result)
                    {
                        // تنزيل وتثبيت التحديث
                        var progressWindow = new UpdateProgressWindow
                        {
                            Owner = Window.GetWindow(this)
                        };
                        progressWindow.SetVersion(release.TagName);
                        progressWindow.Show();

                        bool success = await updateService.DownloadAndInstallUpdateAsync(release,
                            (progress, downloaded, total, status) =>
                            {
                                progressWindow.UpdateProgress(progress, downloaded, total, status);
                            });

                        progressWindow.Close();

                        if (success)
                        {
                            System.Windows.Application.Current.Shutdown();
                        }
                        else if (string.IsNullOrEmpty(updateService.LastError))
                        {
                            // عند الرفض/الإعلان الصريح عُرض سببه أصلًا
                            MessageBox.Show(
                                "فشل تنزيل التحديث. يرجى المحاولة مرة أخرى.",
                                "خطأ",
                                MessageBoxButton.OK,
                                MessageBoxImage.Error);
                        }
                    }
                }
                else
                {
                    MessageBox.Show(
                        "البرنامج محدث بالفعل إلى أحدث إصدار.",
                        "لا توجد تحديثات",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                checkingWindow.Close();
                MessageBox.Show(
                    ArabicError.Format("التحقق من التحديثات", ex.InnerException ?? ex),
                    "خطأ",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }


        // ---------------------------------------------------------------
        // المزامنة السحابية مع Google Drive (إصدار 1.1.1)
        // ---------------------------------------------------------------

        private void RefreshCloudSyncStatus()
        {
            // مؤشر تعارضات الدمج يُحدَّث دائماً (حتى دون اتصال — التعارضات محلية)
            int mergeConflicts = RefreshMergeConflictsIndicator();
            string conflictsNote = mergeConflicts > 0
                ? $" — فيه {mergeConflicts} بيانات محتاجة اختيارك (زر «اختيار القيم الصحيحة»)."
                : string.Empty;

            // زر مصالحة الاستعادة يظهر ما دامت العلامة قائمة، متصلاً كان
            // الحساب أم لا — المصالحة قرار محلي على حالة المزامنة
            bool restorePending = GoogleDriveSyncService.HasRestoreReconciliationPending;
            ReconcileRestoreButton.Visibility = restorePending
                ? Visibility.Visible : Visibility.Collapsed;
            string restoreNote = restorePending
                ? " — توجد استعادة بانتظار المصالحة: المزامنة التلقائية متوقفة حتى تختار " +
                  "«اعتبار المستعادة هي الأساس» أو تزامِن يدوياً."
                : string.Empty;

            try
            {
                var syncService = new GoogleDriveSyncService();
                bool connected = syncService.IsConnected;
                CloudDisconnectButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
                AdoptRemoteButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
                AdoptLocalButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;

                // تحذير المزامنة المحفوظ (منع رفع فوق سحابة أحدث/تعارض) يظهر
                // دائماً في البطاقة حتى لو حدث أثناء المزامنة التلقائية الصامتة،
                // ويختفي وحده بعد أول مزامنة نظيفة ناجحة
                var state = GoogleDriveSyncService.GetSavedState();
                // تحذيرات الدمج التقنية وبيانات الاختيار المعلّقة لا تُعرض
                // كنص خام هنا؛ الثانية لها زرها وملاحظتها البسيطة أعلاه
                bool showWarning = !string.IsNullOrEmpty(state?.LastWarningMessage)
                    && state!.LastWarningKind != GoogleDriveSyncService.WarningKindMergeWarnings
                    && state.LastWarningKind != GoogleDriveSyncService.WarningKindMergeConflicts;
                string warningNote = showWarning
                    ? $" — ⚠ تحذير مزامنة{(state!.LastWarningUtc != null ? $" ({state.LastWarningUtc.Value.ToLocalTime():yyyy/MM/dd HH:mm})" : string.Empty)}: {state.LastWarningMessage}"
                    : string.Empty;
                // تكرار مجلد/ملف درايف: تحذير قائم لا تمسحه مزامنة نظيفة،
                // يزول وحده بعد حذف المكرر وتأكيد بحث لاحق
                foreach (string? duplicateWarning in new[]
                         { state?.DuplicateFolderWarning, state?.DuplicateFileWarning })
                {
                    if (!string.IsNullOrEmpty(duplicateWarning))
                        warningNote += " — ⚠ " + duplicateWarning;
                }

                if (!connected)
                {
                    RestartButton.Visibility = GoogleDriveSyncService.HasPendingDownload
                        ? Visibility.Visible : Visibility.Collapsed;
                    CloudSyncStatusText.Text = "غير متصل بحساب جوجل — اضغط «مزامنة الآن» للاتصال والمزامنة." + restoreNote + warningNote + conflictsNote;
                    return;
                }

                string statusText;
                if (state?.LastSyncUtc != null)
                {
                    // UpToDate «محدّثة» لا رفع: الثنائية القديمة
                    // كانت تعرض كل ما ليس تنزيلًا رفعًا إلى السحابة
                    string directionText =
                        SettingsPageLogic.SyncDirectionText(state.LastDirection);
                    string lastSyncLocal = state.LastSyncUtc.Value.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
                    statusText = $"متصل بحساب جوجل — آخر مزامنة: {lastSyncLocal} ({directionText})";
                }
                else
                {
                    statusText = "متصل بحساب جوجل — لم تتم أي مزامنة بعد.";
                }

                if (GoogleDriveSyncService.HasPendingDownload)
                {
                    statusText += " — توجد نسخة أحدث تم تنزيلها: أعد تشغيل البرنامج لتطبيقها.";
                    RestartButton.Visibility = Visibility.Visible;
                }
                else
                {
                    RestartButton.Visibility = Visibility.Collapsed;
                }

                if (state?.LastConflictUtc != null)
                {
                    statusText += $" — آخر تعارض: {state.LastConflictUtc.Value.ToLocalTime():yyyy/MM/dd HH:mm} (محفوظ كملف تعارض).";
                }

                CloudSyncStatusText.Text = statusText + restoreNote + warningNote + conflictsNote;
            }
            catch
            {
                CloudSyncStatusText.Text = "حالة المزامنة غير متاحة حالياً." + conflictsNote;
            }
        }

        /// <summary>
        /// تحديث زر/مؤشر تعارضات الدمج بجانب بطاقة المزامنة: يُنشئ الزر عند أول حاجة
        /// ويُظهره فقط عندما توجد تعارضات غير محسومة في القاعدة الحية. يعيد العدد.
        /// </summary>
        private int RefreshMergeConflictsIndicator()
        {
            int count = 0;
            try
            {
                count = GoogleDriveSyncService.CountUnresolvedMergeConflicts();
            }
            catch
            {
                count = 0;
            }

            if (_mergeConflictsButton == null && CloudSyncButton.Parent is Panel buttonsPanel)
            {
                _mergeConflictsButton = new Button
                {
                    Padding = new Thickness(15, 8, 15, 8),
                    Margin = new Thickness(10, 0, 0, 8),
                    FontSize = 12,
                    Visibility = Visibility.Collapsed
                };
                if (TryFindResource("SecondaryButtonStyle") is Style secondaryStyle)
                {
                    _mergeConflictsButton.Style = secondaryStyle;
                }
                _mergeConflictsButton.Click += MergeConflictsButton_Click;
                buttonsPanel.Children.Add(_mergeConflictsButton);
            }

            if (_mergeConflictsButton != null)
            {
                _mergeConflictsButton.Content = $"اختيار القيم الصحيحة ({count})";
                _mergeConflictsButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            return count;
        }

        private void MergeConflictsButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            var window = new MergeConflictsWindow(GoogleDriveSyncService.GetLiveDatabasePath())
            {
                Owner = Window.GetWindow(this)
            };
            window.ShowDialog();
            RefreshCloudSyncStatus();
        }

        private async void CloudSyncButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            CloudSyncButton.IsEnabled = false;
            CloudDisconnectButton.IsEnabled = false;
            try
            {
                var syncService = new GoogleDriveSyncService();
                var progress = new Progress<string>(text => CloudSyncStatusText.Text = text);

                // الاتصال أولاً إن لم يوجد اتصال محفوظ — خطوة صريحة بطلب المستخدم (تفتح المتصفح)
                if (!syncService.IsConnected)
                {
                    CloudSyncStatusText.Text = "جارٍ فتح المتصفح لتسجيل الدخول إلى حساب جوجل…";
                    try
                    {
                        await syncService.ConnectAsync(CancellationToken.None);
                    }
                    catch (ClientSecretMissingException ex)
                    {
                        MessageBox.Show(
                            ArabicError.Format("الاتصال بحساب جوجل", ex),
                            "ملف بيانات اعتماد جوجل مفقود", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    catch (Exception)
                    {
                        MessageBox.Show("لم يكتمل تسجيل الدخول إلى حساب جوجل. تأكد من اتصال الإنترنت ومن إتمام خطوات الدخول في المتصفح ثم حاول مرة أخرى.", "المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                var result = await syncService.SyncAsync(progress, CancellationToken.None);

                switch (result.Status)
                {
                    case CloudSyncStatus.Uploaded:
                        CloudSyncStatusText.Text = $"تمت المزامنة {DateTime.Now:HH:mm} — تم رفع قاعدة البيانات إلى جوجل درايف.";
                        break;

                    case CloudSyncStatus.UpToDate:
                        CloudSyncStatusText.Text = $"تمت المزامنة {DateTime.Now:HH:mm} — قاعدة البيانات محدّثة.";
                        break;

                    case CloudSyncStatus.Downloaded:
                        // نجاح المزامنة لا يقاطع المستخدم بنافذة؛ نص الحالة
                        // وزر إعادة التشغيل في البطاقة يكفيان
                        CloudSyncStatusText.Text = result.Message;
                        break;

                    case CloudSyncStatus.Conflict:
                        CloudSyncStatusText.Text = "بيانات هذا الجهاز والسحابة مختلفة ومحتاجة قرارك — راجع الرسالة.";
                        MessageBox.Show(result.Message, "المزامنة محتاجة قرارك", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;

                    case CloudSyncStatus.Merged:
                        CloudSyncStatusText.Text = result.Message;
                        break;

                    case CloudSyncStatus.UnrecognizedLocalDatabase:
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message, "المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;

                    case CloudSyncStatus.BlockedRemoteNewer:
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message, "المزامنة محتاجة قرارك", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;

                    case CloudSyncStatus.NotConnected:
                        CloudSyncStatusText.Text = result.Message;
                        break;

                    default:
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message, "المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;
                }
            }
            finally
            {
                CloudSyncButton.IsEnabled = true;
                CloudDisconnectButton.IsEnabled = true;
                RefreshCloudSyncStatus();
            }
        }


        private async void AdoptRemoteButton_Click(object sender, RoutedEventArgs e) =>
            await AdoptSyncResolutionAsync(adoptRemote: true);

        private async void AdoptLocalButton_Click(object sender, RoutedEventArgs e) =>
            await AdoptSyncResolutionAsync(adoptRemote: false);

        /// <summary>حسم تعارض المزامنة من داخل البرنامج بزر واحد، بتأكيد واضح ونسخة أمان قبل الاستبدال.</summary>
        private async System.Threading.Tasks.Task AdoptSyncResolutionAsync(bool adoptRemote)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            string snagRecoveryText = string.Empty;
            if (adoptRemote)
            {
                // عدّ تسليم هذا الجهاز الغائب عن السحابة ظاهر
                // في التأكيد قبل التنفيذ، وملف استرجاعه يُحفظ
                // بجانب نسخة الأمان بلا استيراد تلقائي
                CloudSyncStatusText.Text =
                    "جاري فحص نسخة السحابة قبل الاعتماد...";
                var preview = await new GoogleDriveSyncService()
                    .PreviewAdoptRemoteSnagRecoveryAsync(
                        CancellationToken.None);
                if (!preview.Ok)
                {
                    CloudSyncStatusText.Text = preview.Message;
                    MessageBox.Show(preview.Message, "اعتماد نسخة السحابة",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (preview.Counts is { Total: > 0 } counts)
                    snagRecoveryText =
                        $"\n\nتنبيه ملاحظات التسليم: على هذا الجهاز " +
                        $"{counts.ArabicText} غير موجودة في نسخة السحابة. " +
                        "قبل الاستبدال سيُحفظ ملف استرجاع بها بجانب " +
                        "نسخة الأمان، ولن تُستورد تلقائيًا بعد الاعتماد.";
            }
            string confirmMessage = adoptRemote
                ? "اعتماد نسخة جوجل درايف؟\n\nستُؤخذ نسخة أمان من قاعدة هذا الجهاز أولاً، ثم تُنزَّل نسخة السحابة وتُطبَّق عند إعادة تشغيل البرنامج، وتحل محل قاعدة هذا الجهاز."
                    + snagRecoveryText + "\n\nهل تريد المتابعة؟"
                : "اعتماد نسخة هذا الجهاز؟\n\nستُؤخذ نسخة أمان من نسخة جوجل درايف الحالية أولاً، ثم تُرفع قاعدة هذا الجهاز فوقها وتحل محلها.\n\nهل تريد المتابعة؟";
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask(confirmMessage,
                    adoptRemote ? "اعتماد نسخة السحابة" : "اعتماد النسخة المحلية",
                    yesText: adoptRemote ? "نعم، اعتمد السحابة" : "نعم، اعتمد المحلية"))
                return;

            CloudSyncButton.IsEnabled = false;
            AdoptRemoteButton.IsEnabled = false;
            AdoptLocalButton.IsEnabled = false;
            try
            {
                var syncService = new GoogleDriveSyncService();
                var progress = new Progress<string>(text => CloudSyncStatusText.Text = text);
                var result = adoptRemote
                    ? await syncService.AdoptRemoteAsync(progress, CancellationToken.None)
                    : await syncService.AdoptLocalAsync(progress, CancellationToken.None);
                CloudSyncStatusText.Text = result.Message;
                MessageBox.Show(result.Message, "المزامنة السحابية", MessageBoxButton.OK,
                    result.Status is CloudSyncStatus.Downloaded or CloudSyncStatus.Uploaded
                        ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            finally
            {
                CloudSyncButton.IsEnabled = true;
                AdoptRemoteButton.IsEnabled = true;
                AdoptLocalButton.IsEnabled = true;
                RefreshCloudSyncStatus();
            }
        }

        private async void CloudDisconnectButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            // التأكيد يسمي ما يحذفه DisconnectAsync فعلًا: بيانات
            // الدخول وحالة المزامنة دائمًا، والتنزيل المرحّل غير
            // المطبق إن وجد — لا قطع يفاجئ بحذف لم يُذكر
            var confirm = SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                SettingsPageLogic.DisconnectConfirmation(
                    GoogleDriveSyncService.HasPendingDownload),
                "قطع الاتصال بحساب جوجل", yesText: "نعم، احذف");

            if (!confirm)
            {
                return;
            }

            CloudSyncButton.IsEnabled = false;
            CloudDisconnectButton.IsEnabled = false;
            try
            {
                var syncService = new GoogleDriveSyncService();
                await syncService.DisconnectAsync();
                CloudSyncStatusText.Text = "تم قطع الاتصال بحساب جوجل.";
                RestartButton.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "قطع الاتصال بحساب جوجل", ex.InnerException ?? ex);
            }
            finally
            {
                CloudSyncButton.IsEnabled = true;
                CloudDisconnectButton.IsEnabled = true;
                RefreshCloudSyncStatus();
            }
        }

        private void ReconcileRestoreButton_Click(object sender, RoutedEventArgs e)
        {
            // المصالحة قرار استعادة لا إعدادات فقط: صلاحية Restore صراحة
            // فوق حارس صفحة الإعدادات (ManageSettings)
            if (!PermissionService.RequireOrWarn(AppPermission.Restore,
                    Window.GetWindow(this)))
                return;

            var confirm = SimpleAccountingAppNew.Services.SafeConfirm.Ask("اعتبار النسخة المستعادة هي الأساس؟\n\n" + "• تصبح النسخة المستعادة هي المعتمدة، وتُرفع إلى جوجل درايف في المزامنة التالية " + "بدل نسختها الحالية ما دامت نسخة درايف على آخر اتفاق معروف.\n" + "• إن كانت نسخة درايف قد تقدّمت من جهاز آخر بعد آخر اتفاق، فلن تُكتب فوقها: " + "سيمنع حارس الرفع ذلك ويعرض التعارض كالمعتاد.\n" + "• يُلغى أي تنزيل سحابي مرحّل حتى لا يمحو المستعادة عند إعادة التشغيل.\n\n" + "هل تريد المتابعة؟", "مصالحة حالة المزامنة بعد الاستعادة", yesText: "نعم، استعد");

            if (!confirm)
                return;

            try
            {
                RestoreReconciliationResult result =
                    GoogleDriveSyncService.ReconcileRestoredDatabaseAsBaseline();
                MessageBox.Show(
                    result.Message + (result.Success
                        ? "\n\nاضغط «مزامنة الآن» لرفع النسخة المستعادة إلى جوجل درايف."
                        : string.Empty),
                    "مصالحة حالة المزامنة بعد الاستعادة",
                    MessageBoxButton.OK,
                    result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "فشلت المصالحة ولم يتغير شيء.\n\n" +
                    ArabicError.Format("مصالحة حالة المزامنة",
                        ex.InnerException ?? ex),
                    "مصالحة حالة المزامنة بعد الاستعادة",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                RefreshCloudSyncStatus();
            }
        }

        private void RestartButton_Click(object sender, RoutedEventArgs e)
        {
            var confirm = SimpleAccountingAppNew.Services.SafeConfirm.Ask("توجد تحديثات سحابية معلقة تحتاج إعادة تشغيل لتطبيقها.\n\nهل تريد إعادة تشغيل البرنامج الآن؟", "إعادة تشغيل البرنامج");

            if (confirm)
            {
                // إعادة تشغيل آمنة مع قفل النسخة الواحدة ومزامنة الإغلاق:
                // النسخة الجديدة تنتظر خروج هذه قبل أن تبدأ (App.RestartApplication)
                App.RestartApplication("تطبيق تنزيل سحابي مرحّل");
            }
        }


        private static bool IsDescendantOf(
            DependencyObject source, DependencyObject ancestor)
        {
            for (DependencyObject? current = source; current != null;
                 current = System.Windows.Media.VisualTreeHelper.GetParent(current))
            {
                if (ReferenceEquals(current, ancestor))
                    return true;
            }
            return false;
        }

        public void RefreshOnActivate()
        {
            // إعادة قراءة القيم المحفوظة عند التفعيل ما لم توجد
            // تعديلات متسخة (في الإعدادات أو الفرعية المفتوحة)
            // فلا يُدهس تعديل لم يُحفظ.
            if (!HasUnsavedChanges
                && SettingsManager.CurrentSettings != null
                && PermissionService.CanCurrentUser(
                    AppPermission.ManageSettings))
            {
                using (SuspendDirtyTracking())
                    LoadCurrentSettings();
                ResetTrackedDirty();
            }
            RefreshCloudSyncStatus();
            if (_pendingScrollToCloudSync && IsLoaded)
            {
                _pendingScrollToCloudSync = false;
                Dispatcher.BeginInvoke(
                    new Action(ScrollToCloudSyncCard),
                    System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
    }
}
