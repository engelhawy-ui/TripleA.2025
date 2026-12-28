// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SettingsPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class SettingsPage
    {
        private void OnSubPageRouteRequested(
            object? sender,
            SimpleAccountingAppNew.Services.HomeRouteRequest request)
        {
            // الفرعية أكدت تجاهل تغييراتها بحارسها قبل طلب
            // الرجوع، فلا سؤال ثانٍ هنا.
            if (request.RouteKey ==
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Settings)
            {
                CloseSubPage();
                return;
            }
            RaiseRouteRequested(request);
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
            CloseSubPage();
        }

        private void CloseSubPage()
        {
            CleanupCurrentSubPage();
            // إظهار المحتوى الأصلي وإخفاء Frame
            SettingsTitleTextBlock.Visibility = Visibility.Visible;
            SettingsScrollViewer.Visibility = Visibility.Visible;
            SettingsActionButtonsPanel.Visibility = Visibility.Visible;
            SettingsFrame.Visibility = Visibility.Collapsed;
            SettingsFrame.Navigate(null);
            BackToSettingsButton.Visibility = Visibility.Collapsed;
        }

        // مهمة 40: أزرار قسمة الإعدادات نواة/مديولات تنقل
        // لمسار Shell الحقيقي في Tag (شركات/قوالب نواة،
        // وباقيها صفحات مديولاتها)؛ حارس المغادرة يحرس أي
        // تغييرات إعدادات غير محفوظة قبل التنقل كالمعتاد.
        private void ModuleSettingsButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button
                && button.Tag is string routeKey
                && routeKey.Length > 0)
                NavigateToRoute(routeKey);
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            // مسار الرئيسية المستضافة.
            NavigateToRoute(
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home);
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
            bool enabled = AllowCustomDatabasePathCheckBox.IsChecked ?? false;
            DatabasePathTextBox.IsEnabled = enabled;
            SelectDatabasePathButton.IsEnabled = enabled;
        }

        private void SelectDatabasePathButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    Window.GetWindow(this)))
                return;
            if (!(AllowCustomDatabasePathCheckBox.IsChecked ?? false))
            {
                AppDialogs.Show("يجب تفعيل خيار 'السماح بتغيير مسار قاعدة البيانات' أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // تغيير لاحق من الإعدادات: اختيار المجلد/الملف الجديد
            // ثم ChangeDatabasePath ينسخ القاعدة الحالية إليه
            // بلقطة SQLite متسقة مع تأكيد ونسخة أمان لأي قاعدة
            // هدف قائمة، ويطلب إعادة التشغيل — لا تبديل صامت
            // لمسار يفتح قاعدة فارغة.
            SaveFileDialog saveFileDialog = new SaveFileDialog();
            saveFileDialog.Filter = "SQLite Database (*.db)|*.db|All files (*.*)|*.*";
            saveFileDialog.Title = "اختيار مكان قاعدة البيانات الجديد";
            saveFileDialog.FileName =
                SimpleAccountingAppNew.Services.DatabaseLocationService.DatabaseFileName;
            string? currentFolder = Path.GetDirectoryName(DatabasePathTextBox.Text);
            if (!string.IsNullOrEmpty(currentFolder) && Directory.Exists(currentFolder))
                saveFileDialog.InitialDirectory = currentFolder;
            // تأكيد الاستبدال ونسخة الأمان من ChangeDatabasePath
            // نفسه، لا رسالة ويندوز العامة قبله
            saveFileDialog.OverwritePrompt = false;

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
                    AppDialogs.Show("المسار المحدد غير صالح. يرجى اختيار مسار ينتهي بـ .db", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // زر اختيار مجلد التحديث معطّل بوسم صريح لأن مصدر
        // التحديث البديل غير منفذ أصلًا (GitHub ثابت في
        // UpdateService)؛ المعالج موجود حتى لا يبقى زر بلا
        // Click، ولو فُعّل الزر يومًا قبل تنفيذ الميزة قال
        // الحقيقة بدل فتح منتقي مجلد يوهم بحفظ مؤثر.
        private void SelectUpdateUrlButton_Click(
            object sender, RoutedEventArgs e) =>
            AppDialogs.Show(
                "اختيار مجلد أو رابط تحديث بديل غير مفعّل بعد " +
                "ولا يُحفظ. مصدر التحديث الحالي GitHub، وزر " +
                "«التحقق من التحديثات الآن» يعمل به.",
                "إعدادات التحديث",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);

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
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceBrush")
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
                    AppDialogs.Show(
                        checkResult.Error ?? "تعذر فحص التحديثات.",
                        "تعذر فحص التحديثات",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                else if (release != null)
                {
                    var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"يوجد إصدار جديد متاح: {release.TagName}\n\n{Services.UpdateSignature.ProductionStatusText}\n\nهل تريد تحديث البرنامج الآن؟", "تحديث متاح");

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
                            AppDialogs.Show(
                                "فشل تنزيل التحديث. يرجى المحاولة مرة أخرى.",
                                "خطأ",
                                MessageBoxButton.OK,
                                MessageBoxImage.Error);
                        }
                    }
                }
                else
                {
                    AppDialogs.Show(
                        "البرنامج محدث بالفعل إلى أحدث إصدار.",
                        "لا توجد تحديثات",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                checkingWindow.Close();
                AppDialogs.Show(
                    ArabicError.Format("التحقق من التحديثات", ex.InnerException ?? ex),
                    "خطأ",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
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
        }
    }
}
