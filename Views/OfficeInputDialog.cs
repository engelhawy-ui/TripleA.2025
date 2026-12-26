using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// حوار إدخال عربي صغير بالكود لبندي 11 و13: حقول نصية/
    /// تاريخ/قائمة بعناوينها، وحفظ/إلغاء. لا منطق أعمال هنا؛
    /// التحقق في الخدمات ورسائلها العربية تظهر كما هي.
    /// </summary>
    internal sealed class OfficeInputDialog : Window
    {
        private readonly Dictionary<string, Control> _fields = new();

        public OfficeInputDialog(
            string title,
            IReadOnlyList<(string Key, string Label, string? Initial,
                string[]? Options, bool IsDate, bool Multiline)> fields)
        {
            Title = title;
            FlowDirection = FlowDirection.RightToLeft;
            Width = 560;
            SizeToContent = SizeToContent.Height;
            MaxHeight = 760;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;

            var panel = new StackPanel { Margin = new Thickness(16) };
            foreach (var field in fields)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = field.Label,
                    Margin = new Thickness(0, 8, 0, 3),
                    FontWeight = FontWeights.SemiBold
                });
                Control control;
                if (field.Options != null)
                {
                    var combo = new ComboBox
                    {
                        ItemsSource = field.Options,
                        IsEditable = false
                    };
                    combo.SelectedItem = field.Initial;
                    if (combo.SelectedIndex < 0 && field.Options.Length > 0)
                        combo.SelectedIndex = 0;
                    control = combo;
                }
                else if (field.IsDate)
                {
                    var picker = new DatePicker();
                    if (DateTime.TryParseExact(field.Initial, "yyyy-MM-dd",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out var date))
                        picker.SelectedDate = date;
                    control = picker;
                }
                else
                {
                    control = new TextBox
                    {
                        Text = field.Initial ?? string.Empty,
                        AcceptsReturn = field.Multiline,
                        TextWrapping = field.Multiline
                            ? TextWrapping.Wrap : TextWrapping.NoWrap,
                        MinHeight = field.Multiline ? 72 : 28,
                        VerticalScrollBarVisibility = field.Multiline
                            ? ScrollBarVisibility.Auto
                            : ScrollBarVisibility.Disabled
                    };
                }
                _fields[field.Key] = control;
                panel.Children.Add(control);
            }

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 16, 0, 0)
            };
            var save = new Button
            {
                Content = "حفظ",
                Width = 110, Height = 36,
                Margin = new Thickness(0, 0, 10, 0),
                IsDefault = true
            };
            save.Click += (_, _) =>
            {
                DialogResult = true;
                Close();
            };
            var cancel = new Button
            {
                Content = "إلغاء",
                Width = 110, Height = 36,
                IsCancel = true
            };
            buttons.Children.Add(save);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            Content = new ScrollViewer
            {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
        }

        public string Text(string key) =>
            _fields[key] is TextBox box ? box.Text.Trim() : string.Empty;

        public string Choice(string key) =>
            _fields[key] is ComboBox combo
                ? combo.SelectedItem?.ToString() ?? string.Empty
                : string.Empty;

        public DateTime? Date(string key) =>
            _fields[key] is DatePicker picker
                ? picker.SelectedDate
                : null;

        public static decimal? OptionalDecimal(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            if (decimal.TryParse(text.Trim(),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var value))
                return value;
            if (decimal.TryParse(text.Trim(),
                    NumberStyles.Number,
                    CultureInfo.CurrentCulture, out value))
                return value;
            throw new InvalidOperationException(
                $"«{text}» ليس رقمًا صالحًا؛ اكتب الرقم أو اترك الحقل فارغًا لغير المذكور.");
        }

        public static decimal RequiredDecimal(string text, string label) =>
            OptionalDecimal(text)
            ?? throw new InvalidOperationException($"{label} مطلوب.");

        public static int? OptionalInt(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            if (int.TryParse(text.Trim(), out var value))
                return value;
            throw new InvalidOperationException(
                $"«{text}» ليس عددًا صحيحًا صالحًا.");
        }
    }
}
