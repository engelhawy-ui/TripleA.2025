// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من EmployeesPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Services;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class EmployeesPageContent
    {
        // ===== الصورة الشخصية داخل القاعدة =====
        private void ChangePhoto_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            if (_currentEmployee is null)
            {
                AppDialogs.Show("الرجاء إضافة أو تحديد موظف أولًا.", "تحذير",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var openFileDialog = new OpenFileDialog
            {
                Filter = "ملفات الصور|*.jpg;*.jpeg;*.png;*.bmp",
                Title = "اختر صورة الموظف"
            };
            if (openFileDialog.ShowDialog() != true)
                return;

            try
            {
                byte[] bytes = EmployeeAttachmentService.ReadInputFile(openFileDialog.FileName);
                string fileName = Path.GetFileName(openFileDialog.FileName);
                // تحقق وضغط مبكر حتى يظهر أي رفض قبل الحفظ
                EmployeeAttachmentService.Prepare(
                    fileName, bytes, EmployeeAttachmentType.PersonalPhoto);

                if (_currentEmployee.Id > 0)
                {
                    using var context = new AppDbContext();
                    EmployeeAttachmentService.SetPersonalPhoto(
                        context, _currentEmployee.Id, fileName, bytes);
                    _pendingPhoto = null;
                    LoadEmployeePhoto(_currentEmployee.Id);
                    LoadEmployeeFiles(_currentEmployee.Id);
                    AppDialogs.Show("حُفظت الصورة الشخصية داخل قاعدة البيانات.",
                        "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    _pendingPhoto = (fileName, bytes);
                    MarkDirtyBoth();
                    ShowPhotoBytes(bytes);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "الصورة الشخصية", ex, "الصورة الشخصية");
            }
        }

        private void RemovePhoto_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, HostWindow))
                return;
            if (_currentEmployee is null)
                return;
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask("حذف الصورة الشخصية نهائيًا من قاعدة البيانات؟", "تأكيد الحذف", yesText: "نعم، احذف"))
                return;
            try
            {
                _pendingPhoto = null;
                if (_currentEmployee.Id > 0)
                {
                    using var context = new AppDbContext();
                    EmployeeAttachmentService.RemovePersonalPhoto(
                        context, _currentEmployee.Id);
                    LoadEmployeeFiles(_currentEmployee.Id);
                }
                EmployeePhotoImage.Source = null;
                NoPhotoText.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حذف الصورة", ex, "حذف الصورة");
            }
        }

        /// <summary>الصورة من القاعدة أولًا (وإلا المسار القديم إن وُجد ملفه).</summary>
        private void LoadEmployeePhoto(int employeeId)
        {
            byte[]? bytes = null;
            if (employeeId > 0 && _canViewAttachments)
            {
                using var context = new AppDbContext();
                bytes = EmployeeAttachmentService.GetPersonalPhotoBytes(
                    context, employeeId);
            }
            ShowPhotoBytes(bytes);
        }

        private void ShowPhotoBytes(byte[]? bytes)
        {
            if (bytes is { Length: > 0 })
            {
                try
                {
                    var bitmap = new BitmapImage();
                    using (var stream = new MemoryStream(bytes))
                    {
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = stream;
                        bitmap.EndInit();
                    }
                    bitmap.Freeze();
                    EmployeePhotoImage.Source = bitmap;
                    NoPhotoText.Visibility = Visibility.Collapsed;
                    return;
                }
                catch
                {
                    // صورة غير قابلة للعرض: نعرض «لا توجد صورة»
                }
            }
            EmployeePhotoImage.Source = null;
            NoPhotoText.Visibility = Visibility.Visible;
        }

        // ===== مرفقات الموظف داخل القاعدة =====
        private void LoadEmployeeFiles(int employeeId = 0)
        {
            if (!_canViewAttachments)
            {
                _employeeFiles = new List<EmployeeAttachmentInfo>();
                EmployeeFilesListView.ItemsSource = null;
                NoFilesText.Text = "لا صلاحية لعرض مرفقات الموظفين";
                NoFilesText.Visibility = Visibility.Visible;
                return;
            }

            if (employeeId > 0)
            {
                using var context = new AppDbContext();
                _employeeFiles = EmployeeAttachmentService.ListForEmployee(
                    context, employeeId);
            }
            else
            {
                _employeeFiles = new List<EmployeeAttachmentInfo>();
            }

            EmployeeFilesListView.ItemsSource = _employeeFiles;
            NoFilesText.Text = "لا توجد مرفقات لهذا الموظف";
            NoFilesText.Visibility = _employeeFiles.Any()
                ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UploadIdCard_Click(object sender, RoutedEventArgs e) =>
            UploadFile(EmployeeAttachmentType.IdCard);

        private void UploadCertificate_Click(object sender, RoutedEventArgs e) =>
            UploadFile(EmployeeAttachmentType.QualificationCertificate);

        private void UploadContract_Click(object sender, RoutedEventArgs e) =>
            UploadFile(EmployeeAttachmentType.EmploymentContract);

        private void UploadOtherFile_Click(object sender, RoutedEventArgs e) =>
            UploadFile(EmployeeAttachmentType.Other);

        private void UploadFile(EmployeeAttachmentType type)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageEmployeeAttachments, HostWindow))
                return;
            if (_currentEmployee == null || _currentEmployee.Id == 0)
            {
                AppDialogs.Show("الرجاء إضافة أو تحديد موظف محفوظ أولًا.", "تحذير",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var openFileDialog = new OpenFileDialog
            {
                // قائمة بيضاء: صور/PDF/مستندات آمنة فقط، والخدمة
                // ترفض خارجها أيضًا لو تغير الفلتر
                Filter = EmployeeAttachmentService.OpenFileDialogFilter,
                Title = $"اختر ملف {EmployeeFile.DisplayName(type)}"
            };
            if (openFileDialog.ShowDialog() != true)
                return;

            try
            {
                byte[] bytes = EmployeeAttachmentService.ReadInputFile(openFileDialog.FileName);
                using var context = new AppDbContext();
                var added = EmployeeAttachmentService.Add(
                    context, _currentEmployee.Id, type,
                    Path.GetFileName(openFileDialog.FileName), bytes);
                LoadEmployeeFiles(_currentEmployee.Id);
                AppDialogs.Show(
                    $"حُفظ مرفق «{added.FileName}» ({added.TypeDisplay}، " +
                    $"{added.SizeDisplay}) داخل قاعدة البيانات.",
                    "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إضافة مرفق", ex, "إضافة مرفق");
            }
        }

        private EmployeeAttachmentInfo? AttachmentFromTag(object sender) =>
            sender is Button button && button.Tag is int id
                ? _employeeFiles.FirstOrDefault(f => f.Id == id)
                : null;

        private void ViewFile_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageEmployeeAttachments, HostWindow))
                return;
            var info = AttachmentFromTag(sender);
            if (info is null) return;
            // مرفق قديم خارج القائمة البيضاء (تنفيذي/سكربت/أرشيف):
            // لا يُفتح ولا يُشغَّل بـUseShellExecute أبدًا — تنزيل
            // فقط بعد تحذير صريح إن أراد المستخدم.
            if (!EmployeeAttachmentService.IsSafeToOpen(info.FileName))
            {
                if (SimpleAccountingAppNew.Services.SafeConfirm.Ask($"المرفق «{info.FileName}» ليس صورة أو PDF أو مستندًا آمنًا، " + "لذلك لن يفتحه البرنامج أو يشغّله حمايةً للجهاز.\n\n" + "هل تريد تنزيله فقط إلى ملف تختاره؟ لا تشغّله إلا إن كنت " + "متأكدًا تمامًا من مصدره.", "تحذير: مرفق غير آمن للفتح"))
                    DownloadFile_Click(sender, e);
                return;
            }
            try
            {
                using var context = new AppDbContext();
                var content = EmployeeAttachmentService.GetContent(context, info.Id);
                // نسخة مؤقتة للفتح بالبرنامج الافتراضي — المحتوى
                // الأصلي يبقى داخل القاعدة
                string tempDir = Path.Combine(
                    AppProfile.TempRoot, "TripleA_EmployeeAttachments");
                Directory.CreateDirectory(tempDir);
                string tempPath = Path.Combine(tempDir,
                    $"{info.Id}_{SanitizeFileName(content.FileName)}");
                File.WriteAllBytes(tempPath, content.Bytes);
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = tempPath,
                        UseShellExecute = true
                    });
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح المرفق", ex, "فتح المرفق");
            }
        }

        private void DownloadFile_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageEmployeeAttachments, HostWindow))
                return;
            var info = AttachmentFromTag(sender);
            if (info is null) return;
            // تنزيل مرفق قديم خارج القائمة البيضاء بتحذير صريح فقط
            if (!EmployeeAttachmentService.IsSafeToOpen(info.FileName) &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"المرفق «{info.FileName}» ليس صورة أو PDF أو مستندًا آمنًا، " + "وقد يكون ملفًا تنفيذيًا أو سكربتًا. سيُنزَّل فقط ولن يشغّله " + "البرنامج.\n\nهل أنت متأكد أنك تريد تنزيله؟ لا تشغّله إلا " + "إن كنت متأكدًا تمامًا من مصدره.", "تحذير: تنزيل مرفق غير آمن"))
                return;
            try
            {
                using var context = new AppDbContext();
                var content = EmployeeAttachmentService.GetContent(context, info.Id);
                var saveDialog = new SaveFileDialog
                {
                    FileName = content.FileName,
                    Title = "تنزيل المرفق"
                };
                if (saveDialog.ShowDialog() != true)
                    return;
                File.WriteAllBytes(saveDialog.FileName, content.Bytes);
                AppDialogs.Show($"نُزّل المرفق «{content.FileName}» بنجاح.",
                    "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تنزيل المرفق", ex, "تنزيل المرفق");
            }
        }

        private void DeleteFile_Click(object sender, RoutedEventArgs e)
        {
            // حذف المرفقات للمدير فقط
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, HostWindow))
                return;
            var info = AttachmentFromTag(sender);
            if (info is null) return;
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask($"حذف المرفق «{info.FileName}» ({info.TypeDisplay}) " + "نهائيًا من قاعدة البيانات؟", "تأكيد الحذف", yesText: "نعم، احذف"))
                return;
            try
            {
                using var context = new AppDbContext();
                EmployeeAttachmentService.Delete(context, info.Id);
                if (_currentEmployee != null)
                {
                    LoadEmployeeFiles(_currentEmployee.Id);
                    if (info.Type == EmployeeAttachmentType.PersonalPhoto)
                        LoadEmployeePhoto(_currentEmployee.Id);
                }
                AppDialogs.Show("حُذف المرفق.", "تم",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حذف المرفق", ex, "حذف المرفق");
            }
        }

        private static string SanitizeFileName(string fileName)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars())
                fileName = fileName.Replace(invalid, '_');
            return fileName;
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home);
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }
    }
}
