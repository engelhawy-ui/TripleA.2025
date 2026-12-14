using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models.SiteManagement;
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

            Loaded += AddAttachmentWindow_Loaded;
        }

        private async void AddAttachmentWindow_Loaded(object sender, RoutedEventArgs e)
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

        private void SelectFile_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "All Files|*.*|Images|*.jpg;*.jpeg;*.png;*.bmp|Documents|*.pdf;*.doc;*.docx",
                Title = "اختر ملف/ملفات",
                Multiselect = true
            };

            if (openFileDialog.ShowDialog() == true)
            {
                // اختيار جديد يستبدل السابق بدل تكديس نسخ مكررة
                _fileNames.Clear();
                _filesData.Clear();
                var skipped = new List<string>();
                foreach (var fileName in openFileDialog.FileNames)
                {
                    if (new FileInfo(fileName).Length > 100L * 1024 * 1024)
                    {
                        skipped.Add(Path.GetFileName(fileName));
                        continue;
                    }
                    _fileNames.Add(fileName);
                    _filesData.Add(File.ReadAllBytes(fileName));
                }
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
                            ShowInClientReport = ShowInClientReportCheckBox.IsChecked == true
                                ? true : (bool?)null,
                            UploadedByUser = "المستخدم"
                        };

                        await _attachmentService.AddAttachmentAsync(attachment, _filesData[i]);
                        successCount++;
                    }
                    catch
                    {
                        failed.Add(System.IO.Path.GetFileName(_fileNames[i]));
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
