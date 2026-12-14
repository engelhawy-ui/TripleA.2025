using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Workflow;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// نافذة البحث الشامل (بند 10) — تُفتح من القائمة الجانبية أو Ctrl+K.
    /// قراءة فقط. الضغط يفتح العنصر نفسه فقط لطلبات الترخيص/المعاملات
    /// (WorkflowDetailsWindow يقبل معرفًا)؛ بقية الصفحات منشئها بلا معاملات
    /// فيُفتح القسم فقط، وهذا مصرَّح به في كل نتيجة (OpenHint).
    /// </summary>
    public partial class GlobalSearchWindow : Window
    {
        private readonly DispatcherTimer _debounce;
        private int _searchSequence;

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
                StatusText.Text = $"تعذّر البحث: {ex.Message}";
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
            var owner = Owner;
            try
            {
                if (hit.Kind == GlobalSearchKind.LicenseRequest)
                {
                    // التنقل الوحيد الذي يقبل معرف عنصر — يُفتح العنصر نفسه حوارًا
                    var details = new WorkflowDetailsWindow(hit.Id);
                    if (owner != null) details.Owner = owner;
                    Close();
                    details.ShowDialog();
                    return;
                }

                Window target = hit.Kind switch
                {
                    GlobalSearchKind.Client => new AccountsForm(),
                    GlobalSearchKind.Supplier => new SuppliersPage(),
                    GlobalSearchKind.PurchaseInvoice => new PurchaseInvoicesPage(),
                    GlobalSearchKind.Contract => new ProfessionalContractsWindow(),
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
                MessageBox.Show($"تعذّر فتح القسم:\n{ex.Message}", "بحث شامل",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
