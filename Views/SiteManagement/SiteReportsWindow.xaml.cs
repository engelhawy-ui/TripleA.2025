// SiteReportsWindow.xaml.cs
// مرحلة 4 — توحيد تصدير تقارير الموقع: زر تصدير واحد يفتح حوار النواة
// (Excel/HTML/PDF لكل الأنواع + Word لتقرير العميل) وزر طباعة يطبع PDF
// من نفس المستند — أُلغي راديو الصيغة وزر «تصدير PDF» الذي كان يرفض
// تقرير العميل، وطباعة النص القديمة المقصوصة.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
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
        private readonly int? _preselectedProjectId;
        private bool _exportOrPrintInProgress;

        public SiteReportsWindow() : this((int?)null)
        {
        }

        public SiteReportsWindow(SiteProject? project) : this(project?.Id)
        {
        }

        // فتح النافذة على مشروع محدد (مثلًا من زر «طباعة تقرير» في تفاصيل المشروع):
        // يُختار هذا المشروع بعد تحميل القائمة، لا أول مشروع أبجديًا.
        public SiteReportsWindow(int preselectedProjectId) : this((int?)preselectedProjectId)
        {
        }

        private SiteReportsWindow(int? preselectedProjectId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _preselectedProjectId = preselectedProjectId;
            LoadProjects();
            ProjectComboBox.SelectionChanged += (_, _) => UpdateActionButtons();
            if (ReportTypeComboBox.SelectedIndex < 0)
                ReportTypeComboBox.SelectedIndex = 0;
            ReportTypeComboBox.SelectionChanged += (_, _) => UpdateOptionsRelevance();
            UpdateOptionsRelevance();
            Closing += (_, _) => _context.Dispose();
        }

        // خيارات التضمين تخص تقرير العميل فقط — تعطيلها لبقية الأنواع
        // حتى لا توهم المستخدم بأنها مؤثرة.
        private void UpdateOptionsRelevance()
        {
            var tag = (ReportTypeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            bool isClient = tag == "Client";
            IncludeAttachmentsCheckBox.IsEnabled = isClient;
            IncludeNotesCheckBox.IsEnabled = isClient;
            IncludeDailyLogsCheckBox.IsEnabled = isClient;
            IncludeFinancialCheckBox.IsEnabled = isClient;
        }

        private void LoadProjects()
        {
            try
            {
                // المشروع المحدد مسبقًا يظهر ويُختار حتى لو كان مؤرشفًا،
                // حتى لا يسقط الاختيار على أول مشروع أبجديًا.
                var projects = _context.SiteProjects
                    .Where(p => !p.IsArchived || p.Id == _preselectedProjectId)
                    .OrderBy(p => p.ProjectName)
                    .ToList();

                ProjectComboBox.ItemsSource = projects;

                if (_preselectedProjectId.HasValue)
                {
                    // اختيار المشروع المطلوب نفسه بعد تحميل القائمة؛
                    // وإن لم يوجد (حُذف مثلًا) يبقى الاختيار فارغًا بدل مشروع آخر صامتًا.
                    ProjectComboBox.SelectedItem =
                        projects.FirstOrDefault(p => p.Id == _preselectedProjectId.Value);
                }
                else if (projects.Count > 0)
                {
                    ProjectComboBox.SelectedIndex = 0;
                }

                UpdateActionButtons();
                if (projects.Count == 0)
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

        // أزرار التصدير/الطباعة تعمل فقط عند وجود مشروع مختار فعليًا
        private void UpdateActionButtons()
        {
            bool hasSelection = ProjectComboBox.SelectedItem is SiteProject selected && selected.Id > 0;
            ExportReportButton.IsEnabled = hasSelection;
            PrintButton.IsEnabled = hasSelection;
        }

        private bool TryBuildDocument(out ReportDocument document, out SiteReportKind kind)
        {
            document = null!;
            kind = SiteReportKind.Client;

            if (ProjectComboBox.SelectedItem is not SiteProject project || project.Id <= 0)
            {
                MessageBox.Show("الرجاء اختيار مشروع", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            var tag = (ReportTypeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            kind = tag switch
            {
                "Client" => SiteReportKind.Client,
                "Project" => SiteReportKind.Project,
                "Stages" => SiteReportKind.Stages,
                "DailyLogs" => SiteReportKind.DailyLogs,
                _ => (SiteReportKind)(-1)
            };
            if (!Enum.IsDefined(kind))
            {
                MessageBox.Show("نوع التقرير غير مدعوم", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            var options = new SiteReportOptions
            {
                IncludeAttachments = IncludeAttachmentsCheckBox.IsChecked == true,
                IncludeNotes = IncludeNotesCheckBox.IsChecked == true,
                IncludeDailyLogs = IncludeDailyLogsCheckBox.IsChecked == true,
                IncludeFinancial = IncludeFinancialCheckBox.IsChecked == true
            };

            // المشروع المختار نفسه (بما فيه الممرَّر من تفاصيل المشروع) —
            // البناء بلقطة واحدة ثم كل الصيغ من المستند نفسه.
            document = new SiteReportService(_context).BuildReport(project.Id, kind, options);
            return true;
        }

        private static ExportService CreateExportService()
        {
            var export = new ExportService();
            export.RegisterWriter(new SiteWordReportWriter());
            return export;
        }

        private async void ExportReportButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            try
            {
                if (!TryBuildDocument(out var document, out var kind))
                    return;

                // Excel/HTML/PDF لكل الأنواع، وWord إضافيًا لتقرير العميل.
                var formats = kind == SiteReportKind.Client
                    ? new[] { ExportFormat.Excel, ExportFormat.Html, ExportFormat.Pdf, ExportFormat.Word }
                    : new[] { ExportFormat.Excel, ExportFormat.Html, ExportFormat.Pdf };

                await CreateExportService().ShowSaveDialogAndExportAsync(
                    document, formats, owner: this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ في التصدير",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        /// <summary>
        /// الطباعة من نفس مستند التقرير (لكل الأنواع بما فيها تقرير العميل):
        /// يُولَّد PDF بنواة التصدير ويُرسل للطابعة الافتراضية عبر التطبيق
        /// المقترن بملفات PDF — لا نص منفصل مقصوص.
        /// </summary>
        private async void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            string? tempPath = null;
            try
            {
                if (!TryBuildDocument(out var document, out _))
                    return;

                tempPath = Path.Combine(Path.GetTempPath(),
                    $"TRIPLEA_SiteReport_{Guid.NewGuid():N}.pdf");

                var result = await CreateExportService()
                    .GenerateAsync(document, ExportFormat.Pdf, tempPath,
                        auditContext: ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print));
                if (!result.Success || result.FilePath == null)
                {
                    MessageBox.Show(result.ErrorMessage ?? "تعذّر إنشاء ملف الطباعة.",
                        "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                tempPath = result.FilePath;
                // الإرسال قد ينتظر التطبيق المقترن — لا نعلّق واجهة المستخدم
                await Task.Run(() => ShellPrintService.PrintFile(tempPath, copies: 1,
                        auditContext: ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print)));

                var cleanupNote = TryDeleteTempFile(tempPath)
                    ? string.Empty
                    : $"\nلم يُحذف الملف المؤقت لأن التطبيق المقترن قد يكون ما زال يستخدمه؛ مكانه:\n{tempPath}\nويمكن حذفه بعد انتهاء الطباعة.";
                MessageBox.Show(
                    "تم إرسال التقرير إلى الطابعة الافتراضية عبر التطبيق المقترن بملفات PDF في النظام." + cleanupNote,
                    "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                var note = tempPath != null && File.Exists(tempPath)
                    ? $"\nالملف المؤقت موجود في:\n{tempPath}"
                    : string.Empty;
                MessageBox.Show($"حدث خطأ أثناء الطباعة: {ex.Message}{note}",
                    "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private static bool TryDeleteTempFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
