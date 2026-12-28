using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// تقارير قائمة تسليم محفوظة داخل قاعدة البيانات (تسافر مع
    /// المزامنة): تصدير نسخة PDF، وحفظ مسح توقيع العميل على
    /// التقرير المطبوع مربوطًا به داخل القاعدة أيضًا.
    /// </summary>
    public sealed class SnagReportsWindow : Window
    {
        private readonly AppDbContext _context = new();
        private readonly SnagService _service;
        private readonly int _projectId;
        private readonly ListBox _list = new() { FontSize = 13 };
        private List<SnagReport> _reports = new();

        public SnagReportsWindow(int projectId)
        {
            _service = new SnagService(_context);
            _projectId = projectId;
            Title = "تقارير قائمة التسليم المحفوظة";
            Width = 720;
            Height = 520;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FlowDirection = FlowDirection.RightToLeft;
            Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceAltBrush");

            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock
            {
                Text = "كل تقرير هنا PDF مكتمل بصوره محفوظ داخل قاعدة " +
                       "البيانات ويسافر مع المزامنة، بلقطة من كان ظاهرًا " +
                       "للعميل لحظة توليده.",
                FontSize = 14, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });
            _list.Height = 320;
            panel.Children.Add(_list);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0)
            };
            var export = new Button
            {
                Content = "تصدير PDF", Width = 130, Height = 38,
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush"),
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"),
                FontWeight = FontWeights.Bold
            };
            export.Click += async (_, _) => await ExportAsync();
            var scan = new Button
            {
                Content = "حفظ مسح توقيع العميل", Width = 190, Height = 38,
                Margin = new Thickness(8, 0, 0, 0),
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryBrush"),
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush")
            };
            scan.Click += async (_, _) => await AttachScanAsync();
            var close = new Button
            {
                Content = "إغلاق", Width = 100, Height = 38,
                Margin = new Thickness(8, 0, 0, 0)
            };
            close.Click += (_, _) => Close();
            buttons.Children.Add(close);
            buttons.Children.Add(scan);
            buttons.Children.Add(export);
            panel.Children.Add(buttons);
            Content = panel;
            Loaded += async (_, _) => await LoadAsync();
        }

        private async System.Threading.Tasks.Task LoadAsync()
        {
            try
            {
                _reports = await _service.ReportsAsync(_projectId);
                _list.ItemsSource = _reports.Select(r =>
                    $"{r.GeneratedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} — " +
                    $"نسخة {r.Audience}" +
                    (string.IsNullOrWhiteSpace(r.RoundType)
                        ? string.Empty : $" — جولة {r.RoundType}") +
                    $" — {r.ItemCount} بند (مفتوح {r.OpenCount}، " +
                    $"مانع مفتوح {r.BlockerOpenCount}، " +
                    $"مغلق {r.ClosedCount}) — {r.FileName}" +
                    (string.IsNullOrWhiteSpace(r.BlockerOverrideReason)
                        ? string.Empty
                        : $" — تجاوز مانع موثق: {r.BlockerOverrideReason}"))
                    .ToList();
                if (_reports.Count == 0)
                    _list.ItemsSource = new[]
                        { "لا تقارير تسليم مولّدة بعد لهذا المشروع." };
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل تقارير التسليم",
                    ex.InnerException ?? ex, Title);
            }
        }

        private SnagReport? Selected() =>
            _list.SelectedIndex >= 0 && _list.SelectedIndex < _reports.Count
                ? _reports[_list.SelectedIndex]
                : null;

        private async System.Threading.Tasks.Task ExportAsync()
        {
            var report = Selected();
            if (report == null)
            {
                AppDialogs.Show(this, "اختر تقريرًا أولًا.", Title,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dialog = new SaveFileDialog
            {
                Title = "حفظ نسخة تقرير التسليم",
                FileName = report.FileName,
                Filter = "ملف PDF (*.pdf)|*.pdf"
            };
            if (dialog.ShowDialog(this) != true)
                return;
            try
            {
                await _service.ExportReportToFileAsync(
                    report.Id, dialog.FileName, SnagActor.FromSession());
                AppDialogs.Show(this,
                    "تم تصدير التقرير بعد التحقق من بصمته.", Title,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تصدير تقرير التسليم",
                    ex.InnerException ?? ex, Title);
            }
        }

        private async System.Threading.Tasks.Task AttachScanAsync()
        {
            var report = Selected();
            if (report == null)
            {
                AppDialogs.Show(this, "اختر التقرير الموقّع أولًا.", Title,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dialog = new OpenFileDialog
            {
                Title = "مسح توقيع العميل على قائمة التسليم",
                Filter = "PDF أو صورة|*.pdf;*.jpg;*.jpeg;*.png"
            };
            if (dialog.ShowDialog(this) != true)
                return;
            try
            {
                await _service.AttachSignedScanAsync(
                    report.Id, dialog.FileName, SnagActor.FromSession(),
                    "مسح توقيع عميل على قائمة تسليم مطبوعة");
                AppDialogs.Show(this,
                    "حُفظ مسح التوقيع داخل قاعدة البيانات مربوطًا " +
                    "بالتقرير، وسيسافر مع المزامنة.", Title,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "إرفاق مسح التوقيع",
                    ex.InnerException ?? ex, Title);
            }
        }
    }
}
