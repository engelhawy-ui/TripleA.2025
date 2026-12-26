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
                var stages = await _context.SiteProjectStages
                    .Where(st => st.ProjectId == _projectId)
                    .OrderBy(st => st.SortOrder).ToListAsync();
                for (int i = 0; i < _filesData.Count; i++)
                {
                    try
                    {
                        int? chosenStageId = StageComboBox.SelectedValue as int?;
                        if (chosenStageId == null)
                        {
                            var suggestion = SitePhotoStorageService.SuggestStage(
                                SitePhotoStorageService.PhotoDate(_filesData[i], _fileNames[i]), stages);
                            if (suggestion != null)
                            {
                                var answer = MessageBox.Show(
                                    $"الصورة «{System.IO.Path.GetFileName(_fileNames[i])}» تاريخها {suggestion.PhotoDate:yyyy-MM-dd}.\n" +
                                    $"المرحلة المقترحة: {suggestion.StageName} (ثقة {suggestion.Confidence}٪ — {suggestion.Reason}).\n\n" +
                                    "نعم = اعتماد المرحلة المقترحة، لا = حفظها غير مصنفة، إلغاء = تخطي الصورة.",
                                    "تصنيف آلي مقترح", MessageBoxButton.YesNoCancel,
                                    MessageBoxImage.Question);
                                if (answer == MessageBoxResult.Cancel) continue;
                                if (answer == MessageBoxResult.Yes) chosenStageId = suggestion.StageId;
                            }
                        }
                        var attachment = new SiteAttachment
                        {
                            ProjectId = _projectId,
                            StageId = chosenStageId,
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
                        // سبب عربي مفهوم بلا رسالة خام/مسار،
                        // والتفاصيل التقنية في السجل فقط
                        App.LogException(ex, "AddAttachment.Add");
                        failed.Add($"{System.IO.Path.GetFileName(_fileNames[i])}: تعذّرت الإضافة — {ArabicError.AdviceFor(ex.InnerException ?? ex)}");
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
                ArabicError.Show(this, "إضافة المرفق", ex.InnerException ?? ex);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        // استيراد حزمة موبايل: مجلد فيه manifest.json وملفات الصور.
        // يتحقق من المشروع والبصمة والحجم، ويحفظ عبر نفس خدمة
        // المسارات الموحدة ومنع التكرار، فلا قناة جانبية بلا فحص.
        private async void ImportMobilePackage_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dialog = new OpenFileDialog
                {
                    Title = "اختر حزمة صور الموبايل ZIP",
                    Filter = "حزمة صور الموبايل (*.zip)|*.zip"
                };
                if (dialog.ShowDialog() != true) return;
                string packageFolder = System.IO.Path.Combine(
                    SimpleAccountingAppNew.Services.AppProfile.TempRoot, "triplea-mobile-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(packageFolder);
                System.IO.Compression.ZipFile.ExtractToDirectory(dialog.FileName, packageFolder);
                string manifestPath = System.IO.Path.Combine(packageFolder, "manifest.json");
                if (!File.Exists(manifestPath))
                {
                    MessageBox.Show("المجلد ده مش حزمة موبايل: ملف manifest.json غير موجود.",
                        "حزمة غير صالحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var package = SitePhotoStorageService.ParseMobilePackage(
                    await File.ReadAllTextAsync(manifestPath));
                var project = await _context.SiteProjects.FindAsync(_projectId);
                if (project == null) return;
                if (!string.IsNullOrWhiteSpace(package.ProjectCode) &&
                    !string.Equals(package.ProjectCode, project.ProjectCode, StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show($"الحزمة دي لمشروع {package.ProjectCode}، والمفتوح حاليًا {project.ProjectCode}، فلم تُستورد.",
                        "مشروع مختلف", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var stages = await _context.SiteProjectStages
                    .Where(st => st.ProjectId == _projectId).OrderBy(st => st.SortOrder).ToListAsync();
                int ok = 0; var failed = new List<string>();
                foreach (var item in package.Items)
                {
                    try
                    {
                        string path = System.IO.Path.Combine(packageFolder, item.File.Replace("/", System.IO.Path.DirectorySeparatorChar.ToString()));
                        if (!File.Exists(path)) { failed.Add($"{item.File}: الملف غير موجود"); continue; }
                        byte[] data = await File.ReadAllBytesAsync(path);
                        if (data.Length > 100L * 1024 * 1024) { failed.Add($"{item.File}: أكبر من 100 ميجا"); continue; }
                        if (!string.IsNullOrWhiteSpace(item.Sha256) &&
                            !string.Equals(SitePhotoStorageService.Sha256Hex(data), item.Sha256,
                                StringComparison.OrdinalIgnoreCase))
                        { failed.Add($"{item.File}: البصمة غير مطابقة"); continue; }
                        int? stageId = item.StageId != null && stages.Any(st => st.Id == item.StageId)
                            ? item.StageId
                            : stages.FirstOrDefault(st => string.Equals(st.StageName, item.StageName,
                                StringComparison.OrdinalIgnoreCase))?.Id;
                        if (stageId == null)
                        {
                            DateTime? captured = DateTime.TryParse(item.CapturedAt, out var parsed)
                                ? parsed : SitePhotoStorageService.PhotoDate(data, item.OriginalName ?? item.File);
                            var suggestion = SitePhotoStorageService.SuggestStage(captured, stages);
                            if (suggestion != null && suggestion.Confidence >= 95)
                                stageId = suggestion.StageId;
                        }
                        await _attachmentService.AddAttachmentAsync(new SiteAttachment
                        {
                            ProjectId = _projectId,
                            StageId = stageId,
                            FileName = item.OriginalName ?? item.File,
                            Description = "مرفوعة من تطبيق الموبايل",
                            ShowInClientReport = ShowInClientReportCheckBox.IsChecked,
                            UploadedByUser = "الموبايل"
                        }, data);
                        ok++;
                    }
                    catch (Exception ex) { App.LogException(ex, "AddAttachment.MobileImport"); failed.Add($"{item.File}: تعذّر الاستيراد — {ArabicError.AdviceFor(ex.InnerException ?? ex)}"); }
                }
                MessageBox.Show(failed.Count == 0
                    ? $"تم استيراد {ok} صورة من الموبايل وحفظها في ملف العميل حسب المرحلة."
                    : $"تم استيراد {ok} صورة، وفشل:\n{string.Join("\n", failed)}",
                    "استيراد صور الموبايل", MessageBoxButton.OK,
                    failed.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
                if (ok > 0) { DialogResult = true; Close(); }
            }
            catch (Exception ex)
            {
ArabicError.Show(this, "استيراد حزمة الموبايل", ex.InnerException ?? ex);
            }
                }
    }
}
