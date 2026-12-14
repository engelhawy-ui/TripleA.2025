using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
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

        public SettingsPage()
        {
            InitializeComponent();

            // الإعدادات Admin/Manager فقط مهما كان مسار الفتح: عند
            // الرفض لا تُحمَّل قيم الإعدادات في الحقول أصلًا، وحارس
            // التحميل يستبدل المحتوى برسالة الرفض.
            PermissionService.GuardPageOnLoad(this, AppPermission.ManageSettings);
            if (!PermissionService.CanCurrentUser(AppPermission.ManageSettings))
                return;

            LoadCurrentSettings(); // تحميل الإعدادات الحالية عند تهيئة الصفحة
            LoadUpdateSettings();
            RefreshCloudSyncStatus();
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
                        MessageBox.Show($"حدث خطأ أثناء تحميل صورة الشعار: {ex.Message}", "خطأ في الصورة", MessageBoxButton.OK, MessageBoxImage.Error);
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
                string appDataLogoFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingAppNew", "Logos");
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
                        SettingsManager.CurrentSettings.LogoPath = destinationPath;
                        SettingsManager.SaveSettings(); // حفظ فوري حتى لا يضيع الاختيار عند إغلاق الصفحة
                        LogoPathTextBox.Text = destinationPath; // تحديث حقل اللوجو فقط دون مسح تعديلات غير محفوظة
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء نسخ ملف اللوجو: {ex.Message}", "خطأ في نسخ الملف", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void SelectContractsPathButton_Click(object sender, RoutedEventArgs e)
        {
            var folderDialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "اختر مجلد حفظ العقود",
                InitialDirectory = SettingsManager.CurrentSettings?.ContractsPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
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
                InitialDirectory = SettingsManager.CurrentSettings?.BackupPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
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
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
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
                MessageBox.Show(ex.Message, "وجهة النسخة الشاملة",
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
                InitialDirectory = SettingsManager.CurrentSettings?.ClientFilesSavePath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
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
            openFileDialog.Title = $"اختيار ملف إكسل لـ {clickedButton.Content}";

            if (openFileDialog.ShowDialog() == true)
            {
                string selectedFilePath = openFileDialog.FileName;
                if (!IsSupportedTemplateExtension(selectedFilePath, ".xlsx"))
                {
                    MessageBox.Show(
                        $"صيغة الملف غير مدعومة: «{Path.GetFileName(selectedFilePath)}»\n\n" +
                        "قوالب الإكسل يجب أن تكون بصيغة .xlsx فقط؛ صيغة .xls القديمة لا يدعمها البرنامج ولن تُعبَّأ ببيانات العميل.\n" +
                        "افتح الملف في Excel ثم احفظه بصيغة .xlsx (حفظ باسم ← Excel Workbook) واختر النسخة الجديدة.\n\n" +
                        "لم يتم تغيير الإعداد الحالي.",
                        "صيغة غير مدعومة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (SettingsManager.CurrentSettings != null)
                {
                    var propertyInfo = typeof(AppSettings).GetProperty(excelProperty);
                    if (propertyInfo != null && propertyInfo.CanWrite)
                    {
                        propertyInfo.SetValue(SettingsManager.CurrentSettings, selectedFilePath);
                        SettingsManager.SaveSettings(); // حفظ فوري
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
            openFileDialog.Title = $"اختيار ملف وورد لـ {clickedButton.Content}";

            if (openFileDialog.ShowDialog() == true)
            {
                string selectedFilePath = openFileDialog.FileName;
                if (!IsSupportedTemplateExtension(selectedFilePath, ".docx"))
                {
                    MessageBox.Show(
                        $"صيغة الملف غير مدعومة: «{Path.GetFileName(selectedFilePath)}»\n\n" +
                        "قوالب الوورد يجب أن تكون بصيغة .docx فقط؛ صيغة .doc القديمة لا يدعمها البرنامج ولن تُعبَّأ ببيانات العميل.\n" +
                        "افتح الملف في Word ثم احفظه بصيغة .docx (حفظ باسم ← Word Document) واختر النسخة الجديدة.\n\n" +
                        "لم يتم تغيير الإعداد الحالي.",
                        "صيغة غير مدعومة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (SettingsManager.CurrentSettings != null)
                {
                    var propertyInfo = typeof(AppSettings).GetProperty(wordProperty);
                    if (propertyInfo != null && propertyInfo.CanWrite)
                    {
                        propertyInfo.SetValue(SettingsManager.CurrentSettings, selectedFilePath);
                        SettingsManager.SaveSettings(); // حفظ فوري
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
            string.Equals(Path.GetExtension(filePath?.Trim() ?? string.Empty), requiredExtension, StringComparison.OrdinalIgnoreCase);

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
                "حوّل كل ملف من داخل Excel/Word بحفظه بالصيغة الجديدة ثم اختره، أو امسح المسار.",
                "صيغة قالب غير مدعومة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            if (SettingsManager.CurrentSettings == null) return;
            if (!ValidateTemplatePathsBeforeSave()) return;

            SettingsManager.CurrentSettings.CompanyName = CompanyNameTextBox.Text;
            SettingsManager.CurrentSettings.CompanyAddress = CompanyAddressTextBox.Text.Trim();
            SettingsManager.CurrentSettings.CompanyPhone = CompanyPhoneTextBox.Text.Trim();
            SettingsManager.CurrentSettings.CompanyEmail = CompanyEmailTextBox.Text.Trim();
            SettingsManager.CurrentSettings.OfficeWhatsApp = OfficeWhatsAppTextBox.Text.Trim();
            SettingsManager.CurrentSettings.OfficeWebsite = OfficeWebsiteTextBox.Text.Trim();
            SettingsManager.CurrentSettings.ContractsPath = ContractsPathTextBox.Text;
            SettingsManager.CurrentSettings.BackupPath = BackupPathTextBox.Text;
            SettingsManager.CurrentSettings.AutoBackup = AutoBackupCheckBox.IsChecked ?? true;
            SettingsManager.CurrentSettings.FullBackupDestinationPath =
                FullBackupDestinationTextBox.Text.Trim();
            SettingsManager.CurrentSettings.FullBackupScheduleEnabled =
                FullBackupScheduleCheckBox.IsChecked ?? true;
            SettingsManager.CurrentSettings.FullBackupIntervalDays =
                FullBackupIntervalComboBox.SelectedIndex switch
                {
                    0 => 1,
                    2 => 30,
                    _ => 7
                };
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

            SettingsManager.CurrentSettings.AllowCustomDatabasePath = AllowCustomDatabasePathCheckBox.IsChecked ?? false;

            SettingsManager.SaveSettings();
            RefreshFullBackupStatus();
            MessageBox.Show("تم حفظ الإعدادات بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ManageEngineersButton_Click(object sender, RoutedEventArgs e)
        {
            // إخفاء المحتوى الأصلي وإظهار Frame
            SettingsTitleTextBlock.Visibility = Visibility.Collapsed;
            SettingsScrollViewer.Visibility = Visibility.Collapsed;
            SettingsActionButtonsPanel.Visibility = Visibility.Collapsed;
            SettingsFrame.Visibility = Visibility.Visible;
            SettingsFrame.Navigate(new ManageEngineersPage());
            BackToSettingsButton.Visibility = Visibility.Visible;
        }

        private void ManageLicenseCostsButton_Click(object sender, RoutedEventArgs e)
        {
            // إخفاء المحتوى الأصلي وإظهار Frame
            SettingsTitleTextBlock.Visibility = Visibility.Collapsed;
            SettingsScrollViewer.Visibility = Visibility.Collapsed;
            SettingsActionButtonsPanel.Visibility = Visibility.Collapsed;
            SettingsFrame.Visibility = Visibility.Visible;
            SettingsFrame.Navigate(new ManageLicenseCostsPage());
            BackToSettingsButton.Visibility = Visibility.Visible;
        }

        private void ManageClientModelsButton_Click(object sender, RoutedEventArgs e)
        {
            // إخفاء المحتوى الأصلي وإظهار Frame
            SettingsTitleTextBlock.Visibility = Visibility.Collapsed;
            SettingsScrollViewer.Visibility = Visibility.Collapsed;
            SettingsActionButtonsPanel.Visibility = Visibility.Collapsed;
            SettingsFrame.Visibility = Visibility.Visible;
            SettingsFrame.Navigate(new ManageClientModelsPage());
            BackToSettingsButton.Visibility = Visibility.Visible;
        }

        private void BackToSettingsButton_Click(object sender, RoutedEventArgs e)
        {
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
            // العودة للصفحة الرئيسية
            var homePage = Application.Current.Windows.OfType<HomePage>().FirstOrDefault();
            if (homePage != null)
            {
                homePage.ShowDashboard();
            }
            else
            {
                WindowStateService.Navigate(
                    Window.GetWindow(this), new HomePage(), closeCurrent: false);
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(
                    "هل أنت متأكد أنك تريد الخروج من البرنامج؟",
                    "تأكيد الخروج",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes)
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
                        DatabasePathTextBox.Text = newPath;
                        MessageBox.Show("تم تغيير مسار قاعدة البيانات بنجاح. يرجى إعادة تشغيل التطبيق لتطبيق التغييرات بشكل كامل.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                else
                {
                    MessageBox.Show("المسار المحدد غير صالح. يرجى اختيار مسار ينتهي بـ .db", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void SelectUpdateUrlButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "اختر مجلد التحديثات"
            };
            if (dialog.ShowDialog() == true)
            {
                UpdateUrlTextBox.Text = dialog.FolderName;
            }
        }

        private async void CheckForUpdatesButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            var updateService = new Services.UpdateService();
            
            // حفظ الإعدادات أولاً (بصمت — دون رسالة نجاح قبل بدء التحقق)
            SaveUpdateSettings(showMessage: false);
            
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
                var release = await updateService.CheckForUpdatesAsync();
                
                checkingWindow.Close();
                
                if (release != null)
                {
                    var result = MessageBox.Show(
                        $"يوجد إصدار جديد متاح: {release.TagName}\n\nهل تريد تحديث البرنامج الآن؟",
                        "تحديث متاح",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);
                    
                    if (result == MessageBoxResult.Yes)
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
                        else
                        {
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
                    $"حدث خطأ أثناء التحقق من التحديثات: {ex.Message}",
                    "خطأ",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void LoadUpdateSettings()
        {
            try
            {
                var settings = UpdateSettings.Load();
                foreach (ComboBoxItem item in UpdateSourceComboBox.Items)
                    if ((item.Tag?.ToString() ?? "") == settings.UpdateSource)
                        UpdateSourceComboBox.SelectedItem = item;
                foreach (ComboBoxItem item in UpdateChannelComboBox.Items)
                    if ((item.Tag?.ToString() ?? "") == settings.Channel)
                        UpdateChannelComboBox.SelectedItem = item;
                UpdateUrlTextBox.Text = settings.UpdateUrl ?? string.Empty;
            }
            catch { /* إعدادات التحديث اختيارية — لا نعطّل فتح الصفحة */ }
        }

        private void SaveUpdateSettings(bool showMessage = true)
        {
            try
            {
                // تحميل ثم تعديل حتى لا تضيع الحقول الأخرى (GitHubOwner/Repo/MinimumVersion)
                var settings = UpdateSettings.Load();
                
                if (UpdateSourceComboBox.SelectedItem is ComboBoxItem selectedItem)
                {
                    settings.UpdateSource = selectedItem.Tag?.ToString() ?? "github";
                }
                
                settings.UpdateUrl = UpdateUrlTextBox.Text;
                
                if (UpdateChannelComboBox.SelectedItem is ComboBoxItem channelItem)
                {
                    settings.Channel = channelItem.Tag?.ToString() ?? "stable";
                }
                
                UpdateSettings.Save(settings);

                if (showMessage)
                    MessageBox.Show("تم حفظ إعدادات التحديث بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"فشل حفظ إعدادات التحديث: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                ? $" — توجد {mergeConflicts} تعارضات دمج بانتظار قرارك (زر «حل تعارضات الدمج»)."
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

                // تحذير المزامنة المحفوظ (منع رفع فوق سحابة أحدث/تعارض) يظهر
                // دائماً في البطاقة حتى لو حدث أثناء المزامنة التلقائية الصامتة،
                // ويختفي وحده بعد أول مزامنة نظيفة ناجحة
                var state = GoogleDriveSyncService.GetSavedState();
                string warningNote = !string.IsNullOrEmpty(state?.LastWarningMessage)
                    ? $" — ⚠ تحذير مزامنة{(state!.LastWarningUtc != null ? $" ({state.LastWarningUtc.Value.ToLocalTime():yyyy/MM/dd HH:mm})" : string.Empty)}: {state.LastWarningMessage}"
                    : string.Empty;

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
                    string directionText = state.LastDirection == "Download" ? "تنزيل من السحابة" : "رفع إلى السحابة";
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
                _mergeConflictsButton.Content = $"حل تعارضات الدمج ({count})";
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
                        MessageBox.Show(ex.Message, "ملف بيانات اعتماد جوجل مفقود", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message, "المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Information);
                        break;

                    case CloudSyncStatus.Conflict:
                        CloudSyncStatusText.Text = "يوجد تعارض بين النسخة المحلية والنسخة السحابية — راجع الرسالة.";
                        MessageBox.Show(result.Message + $"\n\nملف التعارض:\n{result.ConflictFilePath}", "تعارض في المزامنة", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;

                    case CloudSyncStatus.Merged:
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message, "المزامنة السحابية — تم الدمج", MessageBoxButton.OK, MessageBoxImage.Information);
                        break;

                    case CloudSyncStatus.UnrecognizedLocalDatabase:
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message, "المزامنة السحابية — قاعدة غير معروفة", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;

                    case CloudSyncStatus.BlockedRemoteNewer:
                        CloudSyncStatusText.Text = result.Message;
                        MessageBox.Show(result.Message + $"\n\nملف التعارض:\n{result.ConflictFilePath}", "المزامنة السحابية — نسخة درايف أحدث", MessageBoxButton.OK, MessageBoxImage.Warning);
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

        private async void CloudDisconnectButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            var confirm = MessageBox.Show(
                "سيتم قطع اتصال البرنامج بحساب جوجل وحذف بيانات الدخول المحفوظة على هذا الجهاز.\n" +
                "النسخة الموجودة على جوجل درايف لن تُحذف.\n\nهل تريد المتابعة؟",
                "قطع الاتصال بحساب جوجل",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes)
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
                MessageBox.Show($"فشل قطع الاتصال: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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

            var confirm = MessageBox.Show(
                "اعتبار النسخة المستعادة هي الأساس؟\n\n" +
                "• تصبح النسخة المستعادة هي المعتمدة، وتُرفع إلى جوجل درايف في المزامنة التالية " +
                "بدل نسختها الحالية ما دامت نسخة درايف على آخر اتفاق معروف.\n" +
                "• إن كانت نسخة درايف قد تقدّمت من جهاز آخر بعد آخر اتفاق، فلن تُكتب فوقها: " +
                "سيمنع حارس الرفع ذلك ويعرض التعارض كالمعتاد.\n" +
                "• يُلغى أي تنزيل سحابي مرحّل حتى لا يمحو المستعادة عند إعادة التشغيل.\n\n" +
                "هل تريد المتابعة؟",
                "مصالحة حالة المزامنة بعد الاستعادة",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes)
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
                MessageBox.Show($"فشلت المصالحة ولم يتغير شيء: {ex.Message}",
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
            var confirm = MessageBox.Show(
                "توجد تحديثات سحابية معلقة تحتاج إعادة تشغيل لتطبيقها.\n\nهل تريد إعادة تشغيل البرنامج الآن؟",
                "إعادة تشغيل البرنامج",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == MessageBoxResult.Yes)
            {
                // إعادة تشغيل آمنة مع قفل النسخة الواحدة ومزامنة الإغلاق:
                // النسخة الجديدة تنتظر خروج هذه قبل أن تبدأ (App.RestartApplication)
                App.RestartApplication("تطبيق تنزيل سحابي مرحّل");
            }
        }

    }
}
