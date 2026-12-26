using System;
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
        /// عقد Shell (W1): إن اشترك الهيكل، تُرفع وجهة النتيجة
        /// ومعاملاتها بدل فتح نوافذ من هنا، وتُغلق النافذة.
        /// بلا مشترك يبقى الفتح الكلاسيكي القائم كما هو.
        /// Ctrl+K نفسه مسؤولية ترويسة Shell (W1)؛ هنا Esc/Enter.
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
            if (RouteRequested != null)
            {
                var request = hit.ToRouteRequest();
                Close();
                RouteRequested.Invoke(this, request);
                return;
            }
            var owner = Owner;
            try
            {
                if (hit.Kind == GlobalSearchKind.LicenseRequest)
                {
                    // يُفتح العنصر نفسه حوارًا بمعرفه
                    var details = new WorkflowDetailsWindow(hit.Id);
                    if (owner != null) details.Owner = owner;
                    Close();
                    details.ShowDialog();
                    return;
                }
                if (hit.Kind == GlobalSearchKind.SiteProject)
                {
                    var details = new SiteProjectDetailsWindow(hit.Id);
                    if (owner != null) details.Owner = owner;
                    Close();
                    details.ShowDialog();
                    return;
                }

                // كل وجهة تستقبل معرف العنصر وتحدده/تفتحه بعينه؛
                // العقد القديم (Legacy) وحده يفتح القسم بلا تحديد
                Window target = hit.Kind switch
                {
                    GlobalSearchKind.Client => new AccountsForm(hit.Id),
                    GlobalSearchKind.Supplier => new SuppliersPage(hit.Id),
                    GlobalSearchKind.PurchaseInvoice =>
                        new PurchaseInvoicesPage(preselectedInvoiceId: hit.Id),
                    GlobalSearchKind.Contract => hit.OpensExactItem
                        ? new ProfessionalContractsWindow(hit.Id, hit.ContractSource)
                        : new ProfessionalContractsWindow(),
                    GlobalSearchKind.Employee => new EmployeesPage(hit.Id),
                    GlobalSearchKind.OfficeExpense => new OfficeAccountsForm(hit.Id),
                    _ => new HomePage()
                };
                // نفس نمط القائمة الجانبية: فتح الجديد ثم إغلاق الحالي،
                // مع توريث حالة نافذة المالك (الصفحة الرئيسية المغادرة)
                App.BeginWindowTransition();
                try
                {
                    WindowStateService.Navigate(owner, target, closeCurrent: false);
                    Close();
                    owner?.Close();
                }
                finally { App.EndWindowTransition(); }
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "فتح العنصر من البحث الشامل", ex, "بحث شامل");
            }
        }
    }
}
