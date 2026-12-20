using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class AddAttachmentWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteAttachmentService _attachmentService;
        private readonly int _projectId;
        private List<byte[]> _filesData = new List<byte[]>();
        private List<string> _fileNames = new List<string>();

        public AddAttachmentWindow(int projectId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _attachmentService = new SiteAttachmentService(_context);
            _projectId = projectId;

            // الحالة الوسطى = تلقائي بحذر، لا إظهار ولا إخفاء صريح
            ShowInClientReportCheckBox.IsChecked = null;
            Loaded += AddAttachmentWindow_Loaded;
        }

        private async void AddAttachmentWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                // تحميل المراحل
                var stages = await _context.SiteProjectStages
                    .Where(s => s.ProjectId == _projectId)
                    .OrderBy(s => s.SortOrder)
                    .ToListAsync();

                StageComboBox.ItemsSource = stages;
                StageComboBox.DisplayMemberPath = "StageName";
                StageComboBox.SelectedValuePath = "Id";
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل مراحل المرفق", ex.InnerException ?? ex);
            }
        }

        private void SelectFile_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                // قائمة بيضاء: صور/PDF/مستندات آمنة فقط، والخدمة
                // ترفض خارجها أيضًا لو تغير الفلتر أو كُتب *.*
                Filter = EmployeeAttachmentService.OpenFileDialogFilter,
                Title = "اختر ملف/ملفات",
                Multiselect = true
            };

            if (openFileDialog.ShowDialog() == true)
            {
                // اختيار جديد يستبدل السابق بدل تكديس نسخ مكررة
                _fileNames.Clear();
                _filesData.Clear();
                var skipped = new List<string>();
                var rejected = new List<string>();
                foreach (var fileName in openFileDialog.FileNames)
                {
                    if (!SiteAttachmentService.IsAllowedAttachment(fileName))
                    {
                        rejected.Add(Path.GetFileName(fileName));
                        continue;
                    }
                    if (new FileInfo(fileName).Length > 100L * 1024 * 1024)
                    {
                        skipped.Add(Path.GetFileName(fileName));
                        continue;
                    }
                    _fileNames.Add(fileName);
                    _filesData.Add(File.ReadAllBytes(fileName));
                }
                if (rejected.Count > 0)
                    MessageBox.Show(
                        "رُفضت ملفات خارج القائمة البيضاء (تنفيذي/سكربت/ماكرو/رابط/أرشيف/HTML/SVG):\n" +
                        string.Join("\n", rejected) +
                        "\n\nالمسموح: صور (JPG/PNG) وPDF ومستندات مكتبية آمنة (Word/Excel/PowerPoint/نصي) فقط.",
                        "ملفات غير مسموحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                if (skipped.Count > 0)
                    MessageBox.Show($"تم تخطي ملفات أكبر من 100 ميجا:\n{string.Join("\n", skipped)}", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);

                SelectedFileNameText.Text = $"تم اختيار {_fileNames.Count} ملف";
                FileSizeText.Text = $"{_filesData.Sum(f => f.Length) / 1024} KB";
                FilesCountText.Text = $"{_fileNames.Count} ملف";
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_filesData.Count == 0)
                {
                    MessageBox.Show("اختر ملف أولاً", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                int successCount = 0;
                var failed = new List<string>();
                for (int i = 0; i < _filesData.Count; i++)
                {
                    try
                    {
                        var attachment = new SiteAttachment
                        {
                            ProjectId = _projectId,
                            StageId = StageComboBox.SelectedValue as int?,
                            FileName = System.IO.Path.GetFileName(_fileNames[i]),
                            Description = DescriptionTextBox.Text,
                            // امتداد بحروف صغيرة حتى تطابق الصور محفّزات العرض (.jpg/.png)
                            FileType = System.IO.Path.GetExtension(_fileNames[i]).ToLowerInvariant(),
                            ShowInClientReport = ShowInClientReportCheckBox.IsChecked,
                            UploadedByUser = "المستخدم"
                        };

                        await _attachmentService.AddAttachmentAsync(attachment, _filesData[i]);
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        // سبب الفشل يصل للمستخدم (منه رفض القائمة
                        // البيضاء برسالتها العربية) لا اسم الملف فقط
                        failed.Add($"{System.IO.Path.GetFileName(_fileNames[i])}: {ex.Message}");
                    }
                }

                if (failed.Count > 0)
                    MessageBox.Show($"تمت إضافة {successCount} مرفق، وفشل: {string.Join("، ", failed)}", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                else
                    MessageBox.Show($"تم إضافة {successCount} مرفق بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إضافة المرفق: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
