using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// إدخال بند توقع يدوي (إيجار، راتب بتاريخ صرف يحدده
    /// المستخدم، التزام متفق عليه) بتكرار شهري اختياري.
    /// لا توليد تلقائي من متوسط تاريخي.
    /// </summary>
    public sealed class CashFlowManualItemDialog : Window
    {
        private readonly TextBox _title = new() { Height = 34 };
        private readonly TextBox _amount = new() { Height = 34 };
        private readonly ComboBox _direction = new() { Height = 34 };
        private readonly DatePicker _date = new() { Height = 34 };
        private readonly ComboBox _certainty = new() { Height = 34 };
        private readonly TextBox _recurrence = new() { Height = 34 };

        public CashFlowPlanItem? Item { get; private set; }

        public CashFlowManualItemDialog()
        {
            Title = "بند توقع يدوي";
            Width = 420;
            Height = 520;
            FlowDirection = FlowDirection.RightToLeft;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceBrush");

            _direction.Items.Add("صادر");
            _direction.Items.Add("وارد");
            _direction.SelectedIndex = 0;
            _certainty.Items.Add("مؤكد");
            _certainty.Items.Add("متوقع");
            _certainty.Items.Add("محتمل");
            _certainty.SelectedIndex = 1;

            var panel = new StackPanel { Margin = new Thickness(18) };
            void Add(string label, UIElement control)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = label,
                    Margin = new Thickness(0, 8, 0, 4),
                    FontWeight = FontWeights.SemiBold
                });
                panel.Children.Add(control);
            }
            Add("البيان (مثال: إيجار المكتب)", _title);
            Add("المبلغ", _amount);
            Add("الاتجاه", _direction);
            Add("التاريخ المتوقع", _date);
            Add("اليقين", _certainty);
            Add("تكرار كل كم شهر؟ (فارغ = مرة واحدة)", _recurrence);

            var save = new Button
            {
                Content = "حفظ البند",
                Height = 38,
                Margin = new Thickness(0, 18, 0, 0)
            };
            save.Click += Save_Click;
            panel.Children.Add(save);
            Content = panel;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_title.Text)
                || !decimal.TryParse(_amount.Text,
                    NumberStyles.Number, CultureInfo.InvariantCulture,
                    out decimal amount)
                && !decimal.TryParse(_amount.Text, out amount)
                || amount <= 0)
            {
                AppDialogs.Show("أدخل بيانًا ومبلغًا موجبًا.",
                    Title, MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            int? recurrence = null;
            if (!string.IsNullOrWhiteSpace(_recurrence.Text))
            {
                if (!int.TryParse(_recurrence.Text, out int months)
                    || months <= 0)
                {
                    AppDialogs.Show("التكرار عدد شهور موجب أو فارغ.",
                        Title, MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }
                recurrence = months;
            }
            Item = new CashFlowPlanItem
            {
                SourceKind = CashFlowForecastService.SourceManual,
                Title = _title.Text.Trim(),
                Amount = amount,
                Direction = _direction.SelectedIndex == 1
                    ? CashFlowDirection.Inflow
                    : CashFlowDirection.Outflow,
                ExpectedDate = _date.SelectedDate,
                IsSuggestedDate = false,
                Certainty = (CashFlowCertainty)_certainty.SelectedIndex,
                RecurrenceMonths = recurrence
            };
            DialogResult = true;
            Close();
        }
    }
}
