// SiteReportsWindow.xaml.cs
// مرحلة 4 — توحيد تصدير تقارير الموقع: زر تصدير واحد يفتح حوار النواة
// (Excel/HTML/PDF لكل الأنواع + Word لتقرير العميل) وزر طباعة يفتح
// نافذة المعاينة/الطباعة الموحدة من نفس المستند — أُلغي راديو الصيغة
// وزر «تصدير PDF» الذي كان يرفض
// تقرير العميل، وطباعة النص القديمة المقصوصة.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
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
        private bool _closed;
        private bool _contextDisposed;
        private int _lastBuiltProjectId;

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
            Closing += (_, _) =>
            {
                _closed = true;
                // التصدير غير متزامن: إغلاق النافذة أثناءه لا
                // يحرّر السياق من تحت العملية الجارية، وإلا ظهر
                // «خطأ في التصدير» بعد نجاح حفظ الملف فعلًا.
                // التحرير المؤجل في finally التصدير نفسه.
                if (!_exportOrPrintInProgress)
                    DisposeContext();
            };
        }

        private void DisposeContext()
        {
            if (_contextDisposed)
                return;
            _contextDisposed = true;
            _context.Dispose();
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
            WhatsAppButton.IsEnabled = isClient
                && ProjectComboBox.SelectedItem is SiteProject selected
                && selected.Id > 0;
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
                ArabicError.Show(this, "تحميل المشاريع", ex);
            }
        }

        // أزرار التصدير/الطباعة تعمل فقط عند وجود مشروع مختار فعليًا
        private void UpdateActionButtons()
        {
            bool hasSelection = ProjectComboBox.SelectedItem is SiteProject selected && selected.Id > 0;
            ExportReportButton.IsEnabled = hasSelection;
            PrintButton.IsEnabled = hasSelection;
            var tag = (ReportTypeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            WhatsAppButton.IsEnabled = hasSelection && tag == "Client";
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
            _lastBuiltProjectId = project.Id;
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

                int builtProjectId = _lastBuiltProjectId;
                var result = await CreateExportService().ShowSaveDialogAndExportAsync(
                    document, formats, owner: this);
                // تاريخ آخر إصدار يُحفظ بعد تصدير ناجح فقط، حتى تكون
                // فترة التقرير التالي ومقارنته صادقتين. بسياق جديد
                // مستقل عن عمر النافذة: إغلاقها أثناء التصدير كان
                // يحرّر _context فيرمي ObjectDisposedException
                // ويظهر «خطأ في التصدير» رغم حفظ الملف بنجاح.
                if (result.Success && kind == SiteReportKind.Client)
                {
                    try
                    {
                        using var markContext = new AppDbContext();
                        new SiteReportService(markContext)
                            .MarkClientReportIssued(builtProjectId, DateTime.Now);
                    }
                    catch (Exception markEx)
                    {
                        // التصدير نجح والملف محفوظ؛ فشل تسجيل
                        // التاريخ وحده لا يُعرض كفشل تصدير.
                        ArabicError.Show(this, "تسجيل تاريخ إصدار التقرير",
                            markEx, "تم التصدير — تعذّر تسجيل تاريخ الإصدار");
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تصدير التقرير", ex, "خطأ في التصدير");
            }
            finally
            {
                _exportOrPrintInProgress = false;
                if (_closed)
                    DisposeContext();
            }
        }

        /// <summary>
        /// الطباعة من نفس مستند التقرير (لكل الأنواع بما فيها تقرير
        /// العميل): نافذة معاينة/طباعة موحدة (معاينة BuildGeneric،
        /// طباعة مباشرة على طابعة مختارة، وحفظ PDF/HTML/Excel من
        /// النافذة) — لا PDF مؤقت للطابعة الافتراضية ولا نص مقصوص.
        /// ملحوظة: حفظ Word لتقرير العميل يبقى من زر التصدير كما هو؛
        /// نافذة الطباعة تحفظ PDF/HTML/Excel فقط.
        /// </summary>
        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            try
            {
                if (!TryBuildDocument(out var document, out _))
                    return;

                ReportPrintHelper.ShowPrintWindow(document, this);
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "طباعة التقرير", ex, "خطأ في الطباعة");
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        /// <summary>
        /// ملخص واتساب قصير للعميل من لقطة التقرير نفسها: نسخ للحافظة
        /// دائمًا، وفتح محادثة wa.me برقم العميل دون إرسال تلقائي
        /// ودون إرفاق — PDF يُرفق يدويًا.
        /// </summary>
        private void WhatsAppButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            // إخراج ملخص التقرير لواتساب/الحافظة تصدير فعلي للبيانات
            if (!PermissionService.RequireOrWarn(AppPermission.Export, this))
                return;
            if (ProjectComboBox.SelectedItem is not SiteProject project || project.Id <= 0)
            {
                MessageBox.Show("الرجاء اختيار مشروع", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _exportOrPrintInProgress = true;
            try
            {
                var (summary, clientPhone, clientName) =
                    new SiteReportService(_context).BuildWhatsAppSummary(project.Id);
                bool copied = TryCopyToClipboard(summary);
                var phone = WhatsAppPhoneNormalizer.Normalize(clientPhone);
                if (!phone.IsValid)
                {
                    MessageBox.Show(
                        phone.ErrorMessage +
                        (copied
                            ? "\n\nنُسخ ملخص التقرير في الحافظة احتياطيًا؛ الصقه يدويًا في محادثة العميل إن أردت."
                            : "\n\nوتعذّر أيضًا نسخ الملخص في الحافظة."),
                        "واتساب — رقم العميل",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var url = WhatsAppPhoneNormalizer.BuildWaMeUrl(
                    phone.InternationalDigits!, summary);
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                MessageBox.Show(
                    $"فُتحت محادثة واتساب العميل{(string.IsNullOrWhiteSpace(clientName) ? string.Empty : $" ({clientName})")} وملخص التقرير جاهز فيها — لم يُرسل شيء تلقائيًا؛ راجعه وأرفق PDF التقرير يدويًا ثم اضغط إرسال بنفسك." +
                    (copied
                        ? "\nونُسخ الملخص أيضًا في الحافظة احتياطيًا."
                        : "\nتنبيه: تعذّر نسخ الملخص في الحافظة احتياطيًا."),
                    "واتساب — ملخص التقرير",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تجهيز ملخص واتساب", ex);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private static bool TryCopyToClipboard(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
