using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// نافذة استيراد الجدول الزمني: اختيار ملف (Excel/CSV/MS Project
    /// XML)، مطابقة أعمدة مقترحة قابلة للتعديل، معاينة بأخطاء عربية
    /// لكل صف قبل أي حفظ، وخيارات صريحة للملخصات/النسبة/الفعلي.
    /// الحفظ نفسه في <see cref="SiteScheduleImportService.ApplyAsync"/>
    /// بمعاملة واحدة.
    /// </summary>
    public partial class ImportScheduleWindow : Window
    {
        private readonly int _projectId;
        private readonly AppDbContext _context = new();
        private readonly SiteScheduleImportService _service;
        private readonly Dictionary<ScheduleField, ComboBox> _mappingCombos = new();
        private ScheduleRawTable? _table;
        private List<ScheduleImportRow> _rows = new();
        private List<SiteProjectStage> _existing = new();

        private static readonly ScheduleField[] MappingFields =
        {
            ScheduleField.StageName, ScheduleField.StageCode,
            ScheduleField.PlannedStart, ScheduleField.PlannedEnd,
            ScheduleField.DurationDays, ScheduleField.Weight,
            ScheduleField.Predecessor, ScheduleField.Progress,
            ScheduleField.ActualStart, ScheduleField.ActualEnd
        };

        public ImportScheduleWindow(int projectId)
        {
            InitializeComponent();
            _projectId = projectId;
            _service = new SiteScheduleImportService(_context);

            // الصلاحيات: العارض عرض فقط فلا استيراد، والقالب تصدير.
            if (!PermissionService.CanCurrentUser(AppPermission.Edit))
            {
                ChooseFileButton.IsEnabled = false;
                SummaryText.Text = PermissionService.DeniedMessage(
                    PermissionService.CurrentRole, AppPermission.Edit);
            }
            if (!PermissionService.CanCurrentUser(AppPermission.Export))
                ExportTemplateButton.IsEnabled = false;

            Loaded += async (_, _) =>
            {
                _existing = await _context.SiteProjectStages
                    .Where(s => s.ProjectId == _projectId)
                    .AsNoTracking()
                    .ToListAsync();
            };
        }

        private ScheduleImportOptions CurrentOptions() => new()
        {
            IncludeSummaryTasks = IncludeSummaryCheckBox.IsChecked == true,
            ApplyProgressAndStatus = ApplyProgressCheckBox.IsChecked == true,
            ApplyActualDates = ApplyActualCheckBox.IsChecked == true
        };

        private void ChooseFileButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, this)) return;
            var dialog = new OpenFileDialog
            {
                Title = "اختيار ملف الجدول الزمني",
                Filter = "ملفات الجدول الزمني (*.xlsx;*.csv;*.xml)|*.xlsx;*.csv;*.xml|" +
                         "Excel (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv|MS Project XML (*.xml)|*.xml"
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                _table = _service.ReadFile(dialog.FileName);
                FileNameText.Text = $"{_table.FileName} — {_table.Rows.Count} صفًا";
                BuildMappingCombos();
                RefreshPreview();
                RefreshPreviewButton.IsEnabled = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "تعذّرت قراءة الملف",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BuildMappingCombos()
        {
            MappingPanel.Children.Clear();
            _mappingCombos.Clear();
            if (_table == null) return;
            var suggested = SiteScheduleImportService.SuggestMapping(_table.Headers);
            foreach (var field in MappingFields)
            {
                var panel = new StackPanel { Margin = new Thickness(0, 0, 14, 8), Width = 185 };
                panel.Children.Add(new TextBlock
                {
                    Text = SiteScheduleImportService.FieldDisplayName(field),
                    FontSize = 12, FontWeight = FontWeights.Bold, Foreground =
                        new System.Windows.Media.SolidColorBrush(
                            System.Windows.Media.Color.FromRgb(0x2C, 0x3E, 0x50)),
                    Margin = new Thickness(0, 0, 0, 3)
                });
                var combo = new ComboBox { Height = 32, FontSize = 13 };
                combo.Items.Add("— بلا عمود —");
                foreach (var header in _table.Headers)
                    combo.Items.Add(string.IsNullOrWhiteSpace(header) ? "(عمود بلا عنوان)" : header);
                combo.SelectedIndex = suggested[field] + 1;
                panel.Children.Add(combo);
                MappingPanel.Children.Add(panel);
                _mappingCombos[field] = combo;
            }
        }

        private Dictionary<ScheduleField, int> CurrentMapping() =>
            _mappingCombos.ToDictionary(kv => kv.Key, kv => kv.Value.SelectedIndex - 1);

        private void RefreshPreviewButton_Click(object sender, RoutedEventArgs e) => RefreshPreview();

        private void RefreshPreview()
        {
            if (_table == null) return;
            var mapping = CurrentMapping();
            if (mapping[ScheduleField.StageName] < 0)
            {
                MessageBox.Show(this,
                    "اختر عمود «المرحلة» في مطابقة الأعمدة أولًا — بدونه لا يمكن بناء المعاينة.",
                    "مطابقة ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _rows = _service.BuildRows(_table, mapping);
            if (ExcludeErrorsCheckBox.IsChecked == true)
                foreach (var row in _rows.Where(r => r.HasErrors)) row.Include = false;
            Reclassify();
        }

        private void Reclassify()
        {
            _service.Classify(_rows, _existing, CurrentOptions());
            PreviewGrid.ItemsSource = null;
            PreviewGrid.ItemsSource = _rows;
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            int included = _rows.Count(r => r.Include
                && !(r.IsSummary && !CurrentOptions().IncludeSummaryTasks));
            int errors = _rows.Count(r => r.Include && r.HasErrors
                && !(r.IsSummary && !CurrentOptions().IncludeSummaryTasks));
            int added = _rows.Count(r => r.PreviewAction.StartsWith("مرحلة جديدة"));
            int updated = _rows.Count(r => r.PreviewAction.StartsWith("تحديث"));
            SummaryText.Text =
                $"المعاينة: {included} صفًا سيُعالج (جديد {added}، تحديث {updated})، " +
                $"و{_rows.Count - included} سيُترك، وأخطاء مشمولة: {errors}." +
                (errors > 0
                    ? " لن يُحفظ شيء ما دامت أخطاء مشمولة — صحّح الملف أو استبعد صفوفها صراحة."
                    : " راجع الصفوف ثم اضغط «تطبيق الاستيراد».");
            ApplyButton.IsEnabled = included > 0 && errors == 0
                && PermissionService.CanCurrentUser(AppPermission.Edit);
        }

        private void OptionCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (_rows.Count > 0) Reclassify();
        }

        private void ExcludeErrorsCheckBox_Click(object sender, RoutedEventArgs e)
        {
            bool exclude = ExcludeErrorsCheckBox.IsChecked == true;
            foreach (var row in _rows.Where(r => r.HasErrors))
                row.Include = !exclude;
            if (_rows.Count > 0) Reclassify();
        }

        private void ExportTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Export, this)) return;
            var dialog = new SaveFileDialog
            {
                Title = "حفظ قالب الجدول الزمني",
                Filter = "Excel (*.xlsx)|*.xlsx",
                FileName = "قالب-الجدول-الزمني.xlsx"
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                _service.ExportTemplate(dialog.FileName);
                MessageBox.Show(this,
                    "تم تصدير القالب. املأ ورقة «الجدول الزمني» ثم استورده من هذه النافذة.",
                    "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "تعذّر تصدير القالب",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void ApplyButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, this)) return;
            // التضمين قد تغيّر من خانات الجدول بعد آخر تصنيف
            Reclassify();
            if (!ApplyButton.IsEnabled) return;
            var confirm = MessageBox.Show(this,
                SummaryText.Text + "\n\nسيُحفظ الاستيراد كله في معاملة واحدة. متابعة؟",
                "تأكيد الاستيراد", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
            try
            {
                ApplyButton.IsEnabled = false;
                var result = await _service.ApplyAsync(_projectId, _rows, CurrentOptions());
                MessageBox.Show(this, result.SummaryText, "اكتمل الاستيراد",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "تعذّر الاستيراد — لم يُحفظ شيء",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                UpdateSummary();
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
