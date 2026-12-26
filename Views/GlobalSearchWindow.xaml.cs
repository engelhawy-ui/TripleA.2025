using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Workflow;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// نافذة البحث الشامل (بند 11) — تُفتح من القائمة الجانبية أو Ctrl+K.
    /// قراءة فقط. الضغط يمرر معرف العنصر ويفتحه/يحدده بعينه في كل
    /// الأنواع؛ الاستثناء الوحيد عقود NewContracts القديمة (لا صفحة
    /// عرض لها) فيُفتح قسم العقود، وهذا مصرَّح به في النتيجة (OpenHint).
    /// الأنواع المعروضة أصلًا محكومة بصلاحيات الدور في الخدمة.
    /// </summary>
    public partial class GlobalSearchWindow : Window
    {
        private readonly DispatcherTimer _debounce;
        private int _searchSequence;
        private readonly CancellationTokenSource _closed = new();

        /// <summary>
        /// عقد Shell: إن اشترك الهيكل، تُرفع وجهة النتيجة
        /// ومعاملاتها إليه، وتُغلق النافذة؛ بلا مشترك تنقل
        /// مركزي لنفس الوجهة المستضافة.
        /// </summary>
        public event EventHandler<HomeRouteRequest>? RouteRequested;

        public GlobalSearchWindow()
        {
            InitializeComponent();
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _debounce.Tick += async (_, _) =>
            {
                _debounce.Stop();
                await RunSearchAsync();
            };
            Loaded += (_, _) => SearchBox.Focus();
            Closed += (_, _) => { _debounce.Stop(); _closed.Cancel(); };
            StatusText.Text = "اكتب حرفين على الأقل لبدء البحث.";
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _debounce.Stop();
            _debounce.Start();
        }

        private async Task RunSearchAsync()
        {
            int sequence = ++_searchSequence;
            string query = SearchBox.Text;
            if (GlobalSearchService.Normalize(query).Length < GlobalSearchService.MinQueryLength)
            {
                ResultsList.ItemsSource = null;
                StatusText.Text = "اكتب حرفين على الأقل لبدء البحث.";
                return;
            }
            try
            {
                using var db = new AppDbContext();
                var result = await GlobalSearchService.SearchAsync(db, query);
                if (_closed.IsCancellationRequested) return;
                if (sequence != _searchSequence) return; // نتيجة قديمة — تجاهلها
                ResultsList.ItemsSource = result.Hits;
                if (result.TotalMatches == 0)
                {
                    StatusText.Text = $"لا نتائج لـ «{result.Query}».";
                }
                else if (result.Truncated)
                {
                    // تصريح بالحد: لا إخفاء صامت للنتائج الزائدة
                    StatusText.Text =
                        $"يُعرض {result.Hits.Count} من {result.TotalMatches} نتيجة " +
                        $"(حد {result.PerKindLimit} لكل نوع) — ضيّق كلمات البحث لعرض الباقي.";
                }
                else
                {
                    StatusText.Text = $"{result.TotalMatches} نتيجة.";
                }
                if (result.Hits.Count > 0) ResultsList.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                if (sequence != _searchSequence) return;
                ResultsList.ItemsSource = null;
                StatusText.Text = ArabicError.Format("البحث الشامل", ex);
            }
        }

        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Enter) { OpenSelected(); e.Handled = true; }
            else if (e.Key == Key.Down && ResultsList.Items.Count > 0)
            {
                ResultsList.Focus();
                if (ResultsList.SelectedIndex < 0) ResultsList.SelectedIndex = 0;
                e.Handled = true;
            }
        }

        private void ResultsList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Enter) { OpenSelected(); e.Handled = true; }
        }

        private void ResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelected();

        private void OpenSelected()
        {
            if (ResultsList.SelectedItem is not GlobalSearchHit hit) return;
            // وجهة النتيجة مسار Shell مستضاف بمعاملاته دائمًا:
            // بمشترك الهيكل إن وُجد، وإلا تنقل مركزي — فلا
            // نافذة رئيسية موازية من البحث أبدًا. مالك حوار
            // مركز (Ctrl+K من داخله) يُغلق كما كان حتى لا يبقى
            // حوارًا فوق وجهته الجديدة.
            var request = hit.ToRouteRequest();
            Window? owner = Owner;
            Close();
            if (RouteRequested != null)
                RouteRequested.Invoke(this, request);
            else
                Shell.ShellWindow.GoToRoute(
                    request.RouteKey,
                    request.Parameters == null
                        ? null
                        : new Services.Navigation.NavigationParameters(
                            new Dictionary<string, string>(
                                request.Parameters)));
            if (owner != null && owner is not Shell.ShellWindow)
                owner.Close();
        }
    }
}
