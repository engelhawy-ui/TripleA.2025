// SiteReportsWindow.xaml.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class SiteReportsWindow : Window
    {
        private void BackToReportsCenter_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoReportsCenter(this);

        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoHome(this);

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        private readonly AppDbContext _context;
        private readonly SiteAttachmentService _attachmentService;
        private SiteProject? _preselectedProject;

        public SiteReportsWindow(SiteProject? project = null)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _attachmentService = new SiteAttachmentService(_context);
            _preselectedProject = project;
            LoadProjects();
            if (ReportTypeComboBox.SelectedIndex < 0)
                ReportTypeComboBox.SelectedIndex = 0;
            ReportTypeComboBox.SelectionChanged += (_, _) => UpdateOptionsRelevance();
            UpdateOptionsRelevance();
            Closing += (_, _) => _context.Dispose();
        }

        // خيارات التضمين وتنسيقات Word/Excel تخص تقرير العميل فقط —
        // تعطيلها لبقية الأنواع حتى لا توهم المستخدم بأنها مؤثرة.
        private void UpdateOptionsRelevance()
        {
            var tag = (ReportTypeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            bool isClient = tag == "Client";
            IncludeAttachmentsCheckBox.IsEnabled = isClient;
            IncludeNotesCheckBox.IsEnabled = isClient;
            IncludeDailyLogsCheckBox.IsEnabled = isClient;
            IncludeFinancialCheckBox.IsEnabled = isClient;
            WordRadioButton.IsEnabled = isClient;
            ExcelRadioButton.IsEnabled = isClient;
            if (!isClient && PdfRadioButton.IsChecked != true)
                PdfRadioButton.IsChecked = true;
        }

        private void LoadProjects()
        {
            try
            {
                var projects = _context.SiteProjects
                    .Where(p => !p.IsArchived)
                    .OrderBy(p => p.ProjectName)
                    .ToList();

                ProjectComboBox.ItemsSource = projects;

                // إذا تم تحديد مشروع مسبقاً، اختره؛ وإلا أول مشروع
                if (_preselectedProject != null)
                {
                    ProjectComboBox.SelectedItem = projects.FirstOrDefault(p => p.Id == _preselectedProject.Id);
                }
                if (ProjectComboBox.SelectedItem == null && projects.Count > 0)
                {
                    ProjectComboBox.SelectedIndex = 0;
                }

                bool hasProjects = projects.Count > 0;
                GenerateReportButton.IsEnabled = hasProjects;
                ExportPdfButton.IsEnabled = hasProjects;
                PrintButton.IsEnabled = hasProjects;
                if (!hasProjects)
                {
                    ProjectComboBox.ItemsSource = new List<SiteProject>
                    {
                        new SiteProject { ProjectName = "لا توجد مشاريع مواقع مسجلة" }
                    };
                    ProjectComboBox.SelectedIndex = 0;
                    ProjectComboBox.IsEnabled = false;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل المشاريع: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void GenerateReportButton_Click(object sender, RoutedEventArgs e)
        {
            if (ProjectComboBox.SelectedItem == null)
            {
                MessageBox.Show("الرجاء اختيار مشروع", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (ReportTypeComboBox.SelectedItem == null)
            {
                MessageBox.Show("الرجاء اختيار نوع التقرير", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var project = ProjectComboBox.SelectedItem as SiteProject;
            var selectedItem = ReportTypeComboBox.SelectedItem as ComboBoxItem;
            var reportType = selectedItem?.Tag?.ToString();

            try
            {
                switch (reportType)
                {
                    case "Client":
                        GenerateClientReport(project);
                        break;
                    case "Project":
                    case "Stages":
                    case "DailyLogs":
                        // نفس مسار «تصدير PDF» العامل — السابق كان يعرض
                        // «قيد التطوير» رغم أن التقرير متاح فعليًا.
                        ExportPdfButton_Click(sender, e);
                        break;
                    default:
                        MessageBox.Show("نوع التقرير غير مدعوم", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        break;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void GenerateClientReport(SiteProject project)
        {
            try
            {
                var reportService = new SiteReportService(_context, _attachmentService);
                byte[] fileBytes;
                string filter;
                string extension;
                string formatName;

                // تحديد التنسيق المختار
                if (WordRadioButton.IsChecked == true)
                {
                    fileBytes = reportService.GenerateClientReportWord(
                        project.Id,
                        IncludeAttachmentsCheckBox.IsChecked == true,
                        IncludeNotesCheckBox.IsChecked == true,
                        IncludeDailyLogsCheckBox.IsChecked == true,
                        IncludeFinancialCheckBox.IsChecked == true
                    );
                    filter = "Word Documents (*.docx)|*.docx";
                    extension = ".docx";
                    formatName = "Word";
                }
                else if (ExcelRadioButton.IsChecked == true)
                {
                    fileBytes = reportService.GenerateClientReportExcel(
                        project.Id,
                        IncludeAttachmentsCheckBox.IsChecked == true,
                        IncludeNotesCheckBox.IsChecked == true,
                        IncludeDailyLogsCheckBox.IsChecked == true,
                        IncludeFinancialCheckBox.IsChecked == true
                    );
                    filter = "Excel Files (*.xlsx)|*.xlsx";
                    extension = ".xlsx";
                    formatName = "Excel";
                }
                else // PDF
                {
                    fileBytes = reportService.GenerateClientReport(
                        project.Id,
                        IncludeAttachmentsCheckBox.IsChecked == true,
                        IncludeNotesCheckBox.IsChecked == true,
                        IncludeDailyLogsCheckBox.IsChecked == true,
                        IncludeFinancialCheckBox.IsChecked == true,
                        "pdf"
                    );
                    filter = "PDF Files (*.pdf)|*.pdf";
                    extension = ".pdf";
                    formatName = "PDF";
                }

                // حفظ ملف
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = filter,
                    FileName = $"تقرير_عميل_{SafeFileName(project.ProjectName)}_{DateTime.Now:yyyyMMdd_HHmmss}{extension}",
                    Title = "حفظ التقرير"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    File.WriteAllBytes(saveFileDialog.FileName, fileBytes);
                    MessageBox.Show($"تم إنشاء التقرير بصيغة {formatName} بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    
                    // فتح الملف
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = saveFileDialog.FileName,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ---------------------------------------------------------------
        // [W5 — Phase 3, R3] PDF export + printing for the project / stages /
        // daily-logs reports via the new SiteDocumentReportService.
        // The three Generate* methods above keep their existing in-window
        // behaviour unchanged; the client report keeps its existing
        // SiteReportService path (PDF/Word/Excel via «إنشاء التقرير»).
        // ---------------------------------------------------------------

        private static string SafeFileName(string? name)
        {
            var safe = string.IsNullOrWhiteSpace(name) ? "مشروع" : name.Trim().Replace(" ", "_");
            foreach (var c in Path.GetInvalidFileNameChars())
                safe = safe.Replace(c, '_');
            return safe;
        }

        private bool TryGetSelectedProjectAndType(out SiteProject project, out string? reportType)
        {
            project = null!;
            reportType = null;

            if (ProjectComboBox.SelectedItem == null)
            {
                MessageBox.Show("الرجاء اختيار مشروع", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (ReportTypeComboBox.SelectedItem == null)
            {
                MessageBox.Show("الرجاء اختيار نوع التقرير", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            project = (SiteProject)ProjectComboBox.SelectedItem;
            reportType = (ReportTypeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            return true;
        }

        private void ExportPdfButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetSelectedProjectAndType(out var project, out var reportType))
                return;

            if (reportType == "Client")
            {
                MessageBox.Show("تقرير العميل يُصدَّر من زر «إنشاء التقرير» باختيار تنسيق PDF.",
                    "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var documentService = new SiteDocumentReportService(_context);
                byte[] fileBytes;
                string reportName;

                switch (reportType)
                {
                    case "Project":
                        fileBytes = documentService.GenerateProjectReportPdf(project.Id);
                        reportName = "تقرير_مشروع";
                        break;
                    case "Stages":
                        fileBytes = documentService.GenerateStagesReportPdf(project.Id);
                        reportName = "تقرير_مراحل";
                        break;
                    case "DailyLogs":
                        fileBytes = documentService.GenerateDailyLogsReportPdf(project.Id);
                        reportName = "تقرير_يوميات";
                        break;
                    default:
                        MessageBox.Show("نوع التقرير غير مدعوم", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                }

                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "PDF Files (*.pdf)|*.pdf",
                    FileName = $"{reportName}_{SafeFileName(project.ProjectName)}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf",
                    Title = "حفظ التقرير"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    File.WriteAllBytes(saveFileDialog.FileName, fileBytes);
                    MessageBox.Show("تم إنشاء التقرير بصيغة PDF بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);

                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = saveFileDialog.FileName,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetSelectedProjectAndType(out var project, out var reportType))
                return;

            if (reportType == "Client")
            {
                MessageBox.Show("لطباعة تقرير العميل: صدّره أولًا بصيغة PDF من زر «إنشاء التقرير» ثم اطبعه من ملف الـ PDF.",
                    "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var documentService = new SiteDocumentReportService(_context);
                string title;
                string content;

                switch (reportType)
                {
                    case "Project":
                        title = $"تقرير المشروع — {project.ProjectName}";
                        content = documentService.BuildProjectReportText(project.Id);
                        break;
                    case "Stages":
                        title = $"تقرير المراحل — {project.ProjectName}";
                        content = documentService.BuildStagesReportText(project.Id);
                        break;
                    case "DailyLogs":
                        title = $"تقرير اليوميات — {project.ProjectName}";
                        content = documentService.BuildDailyLogsReportText(project.Id);
                        break;
                    default:
                        MessageBox.Show("نوع التقرير غير مدعوم", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                }

                // الطباعة عبر مسار ProfessionalReportPrinter القائم
                // (النص نفسه مُنسَّق بـ FormatProfessionalReport داخل الخدمة للتقارير الجدولية)
                ProfessionalReportPrinter.PrintProfessionalReport(title, content, "SiteReport");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في الطباعة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

    }
}
