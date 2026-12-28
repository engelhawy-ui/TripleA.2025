using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAccountingAppNew.Services;
using static SimpleAccountingAppNew.Services.IndicativeLicenseCostsService;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// نافذة عرض التكاليف الاسترشادية للعميل المحدد: قيمة
    /// الأعمال الحالية ثم مجموعات الجهاز والمجمعة التقديرية
    /// والتنمية الصناعية وإجمالي كل مجموعة والإجمالي العام.
    /// عرض فقط بلا مدخلات؛ نقص البيانات يظهر أسبابه بدل أرقام.
    /// </summary>
    public partial class IndicativeLicenseCostsWindow : Window
    {
        private static readonly CultureInfo Ar = new("ar-EG");

        public IndicativeLicenseCostsWindow(
            Client client,
            WorksValueResult works,
            IndicativeResult result,
            bool snapshotSaved)
        {
            InitializeComponent();
            string city = client.LicenseCity?.Name ?? client.PieceCity ?? "مدينة غير مختارة";
            string activity = client.LicenseActivity?.Name ?? "نشاط غير مختار";
            ClientTextBlock.Text =
                $"{client.OwnerName} ({client.ClientCode}) — النموذج: {client.Model ?? "غير محدد"} — " +
                $"مدينة الترخيص: {city} — نشاط المبنى: {activity}";

            if (!result.IsComplete)
            {
                AddSection("لا يمكن حساب التكاليف الاسترشادية بعد", null,
                    problems: result.Problems);
                return;
            }

            foreach (string warning in works.Warnings)
                AddNote(warning);

            // قيمة الأعمال الحالية ببنودها السبعة كما حُسبت
            var worksLines = new List<IndicativeLine>();
            foreach (var line in works.Lines)
                worksLines.Add(new IndicativeLine(line.ItemName,
                    $"{line.Quantity:N2} × {line.UnitPrice:N2} ج.م", line.Total));
            AddSection("قيمة الأعمال الحالية",
                "النموذج × مدينة الترخيص × نشاط المبنى، بنفس منطق بنود تكاليف التراخيص السبعة.",
                worksLines, result.CurrentWorksValue, "إجمالي قيمة الأعمال الحالية");

            AddGroup(result.City!);
            AddGroup(result.Insurance!);
            AddGroup(result.Industrial!);

            var grand = new Border
            {
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiInfoSoftBrush"),
                BorderBrush = SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 4, 0, 10)
            };
            var grandPanel = new StackPanel();
            grandPanel.Children.Add(new TextBlock
            {
                Text = "الإجمالي العام الاسترشادي",
                FontSize = 17, FontWeight = FontWeights.Bold
            });
            grandPanel.Children.Add(new TextBlock
            {
                Text = Money(result.GrandTotal),
                FontSize = 22, FontWeight = FontWeights.Bold,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryTextBrush")
            });
            string grandDescription;
            if (!result.Industrial!.Applies)
                grandDescription = "إجمالي الجهاز + المجمعة التقديرية (التنمية الصناعية لا تنطبق).";
            else if (result.GrandTotalIncludesIndustrial)
                grandDescription =
                    "إجمالي الجهاز + المجمعة التقديرية + التنمية الصناعية (مُدخلة في الإجمالي من الإعدادات). " +
                    $"بدون التنمية الصناعية: {Money(result.AlternativeGrandTotal)}.";
            else
                grandDescription =
                    "إجمالي الجهاز + المجمعة التقديرية فقط؛ التنمية الصناعية معروضة منفصلة أعلاه وغير مُدخلة " +
                    "في الإجمالي حتى لا تزدوج مع رسوم الجهاز، لأن هيئة التنمية الصناعية هي جهة إصدار رخصة " +
                    "المنشآت الصناعية نفسها. " +
                    $"لو أُدخلت التنمية الصناعية في الإجمالي: {Money(result.AlternativeGrandTotal)}. " +
                    "يمكن تغيير ذلك من الإعدادات ← تكاليف التراخيص ← تكاليف استرشادية.";
            grandPanel.Children.Add(new TextBlock
            {
                Text = grandDescription +
                    (snapshotSaved ? " حُفظت لقطة هذا الحساب." : string.Empty),
                FontSize = 13, TextWrapping = TextWrapping.Wrap
            });
            grand.Child = grandPanel;
            ContentPanel.Children.Add(grand);
        }

        private static string Money(decimal value) =>
            value.ToString("N2", Ar) + " ج.م";

        private void AddNote(string text)
        {
            ContentPanel.Children.Add(new TextBlock
            {
                Text = "تنبيه: " + text,
                FontSize = 13, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10),
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiWarningTextBrush")
            });
        }

        private void AddGroup(IndicativeGroup group)
        {
            if (!group.Applies)
            {
                AddSection(group.Title, group.Note);
                return;
            }
            AddSection(group.Title, group.Note, group.Lines,
                group.Total, $"إجمالي {group.Title}");
        }

        private void AddSection(
            string title, string? note,
            IReadOnlyList<IndicativeLine>? lines = null,
            decimal? total = null, string? totalLabel = null,
            IReadOnlyList<string>? problems = null)
        {
            var border = new Border
            {
                Style = (Style)FindResource("BorderStyle"),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = title, FontSize = 16, FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 6)
            });
            if (!string.IsNullOrWhiteSpace(note))
                panel.Children.Add(new TextBlock
                {
                    Text = note, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8),
                    Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush")
                });
            if (problems != null)
                foreach (string problem in problems)
                    panel.Children.Add(new TextBlock
                    {
                        Text = "• " + problem, FontSize = 14,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 6),
                        Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerTextBrush")
                    });
            if (lines != null)
                foreach (var line in lines)
                    panel.Children.Add(LineRow(line));
            if (total.HasValue)
            {
                var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock
                {
                    Text = totalLabel ?? "الإجمالي",
                    FontSize = 15, FontWeight = FontWeights.Bold
                });
                var amount = new TextBlock
                {
                    Text = Money(total.Value),
                    FontSize = 15, FontWeight = FontWeights.Bold
                };
                Grid.SetColumn(amount, 1);
                row.Children.Add(amount);
                panel.Children.Add(row);
            }
            border.Child = panel;
            ContentPanel.Children.Add(border);
        }

        private static Grid LineRow(IndicativeLine line)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock
            {
                Text = line.Name, FontSize = 14,
                FontWeight = line.IsReference ? FontWeights.Bold : FontWeights.Normal
            });
            texts.Children.Add(new TextBlock
            {
                Text = line.Basis, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush")
            });
            row.Children.Add(texts);
            var amount = new TextBlock
            {
                Text = Money(line.Amount), FontSize = 14,
                FontWeight = line.IsReference ? FontWeights.Bold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16, 0, 0, 0)
            };
            Grid.SetColumn(amount, 1);
            row.Children.Add(amount);
            return row;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    }
}
