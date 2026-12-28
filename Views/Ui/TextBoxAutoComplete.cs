using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

// طبقة الواجهة (Views/Ui): محوّل WPF نقي — نُقل من Services/
// في موجة حدود الطبقات 2026-12-26. فضاء الاسم باقٍ كما هو
// مؤقتًا حتى لا تنكسر نقاط النداء؛ الحدّ بالمجلد لا بالاسم
// (docs/ARCHITECTURE-LAYERS.md).
namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// إكمال تلقائي خفيف لحقول النص الحرة (البند/الوصف/الملاحظات):
    /// قائمة منبثقة باقتراحات من القيم السابقة في القاعدة، مرتبة
    /// بالتكرار ثم الأحدث عبر <see cref="FasterEntryLogic"/>، تظهر
    /// أثناء الكتابة أو بسهم لأسفل، وتُختار بالنقر أو الأسهم+Enter
    /// وتُغلق بـEsc أو فقدان التركيز. لا مكتبات خارجية — Popup و
    /// ListBox من WPF نفسه، والكتابة الحرة تبقى كما هي دائمًا.
    /// </summary>
    public static class TextBoxAutoComplete
    {
        /// <param name="textBox">الحقل الحر المراد إكماله.</param>
        /// <param name="rankedSuggestions">
        /// مزوّد القائمة المرتبة الحالية (تُقرأ عند كل كتابة حتى
        /// تلتقط تحديثات الشاشة بعد كل حفظ دون إعادة ربط).
        /// </param>
        public static void Attach(
            TextBox textBox, Func<IReadOnlyList<string>> rankedSuggestions)
        {
            if (textBox == null || rankedSuggestions == null)
                return;

            var list = new ListBox
            {
                FlowDirection = FlowDirection.RightToLeft,
                MaxHeight = 220,
                BorderThickness = new Thickness(1),
                FontSize = 14
            };
            var popup = new Popup
            {
                PlacementTarget = textBox,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                Child = new Border
                {
                    Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceBrush"),
                    BorderBrush = SimpleAccountingAppNew.Services.ThemeService.Brush("UiBorderStrongBrush"),
                    BorderThickness = new Thickness(1),
                    Child = list
                }
            };

            bool applying = false;

            void Close() => popup.IsOpen = false;

            void Apply(string value)
            {
                applying = true;
                try
                {
                    textBox.Text = value;
                    textBox.CaretIndex = textBox.Text.Length;
                }
                finally
                {
                    applying = false;
                }
                Close();
                textBox.Focus();
            }

            void Refresh(bool showAll)
            {
                if (applying || !textBox.IsKeyboardFocusWithin)
                    return;
                var matches = FasterEntryLogic.FilterSuggestions(
                    rankedSuggestions() ?? Array.Empty<string>(),
                    showAll ? string.Empty : textBox.Text);
                if (matches.Count == 0)
                {
                    Close();
                    return;
                }
                list.ItemsSource = matches;
                list.SelectedIndex = -1;
                popup.Width = Math.Max(textBox.ActualWidth, 220);
                popup.IsOpen = true;
            }

            textBox.TextChanged += (_, _) =>
            {
                if (!applying && textBox.Text.Length > 0)
                    Refresh(showAll: false);
                else if (textBox.Text.Length == 0)
                    Close();
            };
            textBox.LostKeyboardFocus += (_, _) =>
            {
                // النقر على اقتراح ينقل التركيز للقائمة لحظيًا؛
                // الإغلاق عند فقدان التركيز لغيرها فقط.
                if (!list.IsKeyboardFocusWithin)
                    Close();
            };
            textBox.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Down)
                {
                    if (!popup.IsOpen)
                        Refresh(showAll: textBox.Text.Length == 0);
                    if (popup.IsOpen && list.Items.Count > 0)
                    {
                        list.SelectedIndex = Math.Min(
                            list.SelectedIndex + 1, list.Items.Count - 1);
                        list.ScrollIntoView(list.SelectedItem);
                    }
                    e.Handled = true;
                }
                else if (e.Key == Key.Up && popup.IsOpen)
                {
                    list.SelectedIndex = Math.Max(list.SelectedIndex - 1, 0);
                    if (list.SelectedItem != null)
                        list.ScrollIntoView(list.SelectedItem);
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter && popup.IsOpen
                         && list.SelectedItem is string chosen)
                {
                    Apply(chosen);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape && popup.IsOpen)
                {
                    Close();
                    e.Handled = true;
                }
            };
            list.PreviewMouseLeftButtonDown += (_, e) =>
            {
                // الاختيار عند الضغط لا الإفلات، قبل أن يغلق
                // فقدان التركيز القائمة المنبثقة.
                var item = ItemsControl.ContainerFromElement(
                    list, (DependencyObject)e.OriginalSource) as ListBoxItem;
                if (item?.Content is string value)
                {
                    Apply(value);
                    e.Handled = true;
                }
            };
        }
    }
}
