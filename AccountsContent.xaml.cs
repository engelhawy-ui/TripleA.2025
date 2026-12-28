using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Views.Ui;
using SimpleAccountingAppNew.ViewModels;

namespace SimpleAccountingAppNew
{
    public partial class AccountsContent : UserControl, ICompanyInfoContainer
    {
        private readonly AppDbContext _context;
        // حالة الشاشة (عملاء/حركات/بحث/أرصدة/انشغال) في نموذج
        // العرض؛ هنا الاستعلامات والعرض والحوارات والطباعة فقط
        private readonly AccountsViewModel _viewModel = new();
        // مبلغ الجنيه المكتوب قبل التبديل لعملة أخرى، يُستعاد
        // عند الرجوع للجنيه فلا يضيع إدخال المستخدم بالتبديل.
        private string? _amountBeforeForeignCurrency;
        // اقتراحات حقل البند من بنود الحركات السابقة (بند 9)
        private IReadOnlyList<string> _itemSuggestions = Array.Empty<string>();

        /// <summary>نص خانة العميل قبل الاختيار — عربي بدل أي
        /// نص افتراضي إنجليزي لعنصر تحكم قابل للتحرير.</summary>
        internal const string ChooseClientPrompt =
            "اختر العميل أو اكتب للبحث…";

        /// <summary>
        /// سياق قاعدة بيانات خاص بهذه النافذة وحدها، لا المشترك:
        /// التنقل المركزي (WindowStateService.Navigate) يبني الوجهة
        /// ويُظهرها قبل إغلاق الصفحة السابقة، والسابقة عند إغلاقها
        /// تتخلص من السياق المشترك — فلو التقطته هذه الصفحة في
        /// منشئها لمات تحتها، وكل بحث/اختيار عميل بعد إعادة فتحها
        /// (تحميل حركاته وأرصدته) يرمي ObjectDisposedException.
        /// وبالمقابل إغلاق هذه الصفحة يتخلص من سياقها فقط، فلا
        /// يقتل سياق الوجهة التالية التي بُنيت قبل إغلاقها.
        /// المصنع القابل للحقن للاختبار على قاعدة مؤقتة فقط.
        /// </summary>
        internal static AppDbContext CreatePageContext(
            Func<AppDbContext>? contextFactory = null) =>
            contextFactory?.Invoke() ??
                AppDbContextFactory.Default.CreateDbContext();

        /// <summary>عملاء قائمة البحث كما تُحمَّل عند فتح الصفحة.</summary>
        internal static List<Client> LoadClientsForSearch(
            AppDbContext context) =>
            context.Clients.OrderBy(c => c.OwnerName).ToList();

        /// <summary>
        /// حركات العميل المختار من البحث كما تُحمَّل عند اختياره
        /// (ClientComboBox_SelectionChanged) لعرض السجل.
        /// </summary>
        internal static List<Transaction> LoadClientTransactions(
            AppDbContext context, int clientId) =>
            context.Transactions
                .Where(t => t.ClientId == clientId)
                .Include(t => t.Client)
                .OrderBy(t => t.Date).ThenBy(t => t.ID)
                .ToList();

        /// <summary>
        /// اختيار العميل عند فتح الصفحة: الممرَّر صراحة فقط إن
        /// وُجد، وإلا لا اختيار إطلاقًا (لا أول القائمة ولا آخر
        /// مختار) حتى لا تُعرض بيانات عميل لم يقصده المستخدم.
        /// </summary>
        internal static Client? InitialClientSelection(
            IReadOnlyList<Client> clients, int? preselectedClientId) =>
            AccountsPageLogic.InitialClientSelection(
                clients, preselectedClientId);

        /// <summary>
        /// مدينة العميل للعرض: قيمة «0» القديمة (أو فراغ) ليست
        /// مدينة فتظهر «غير محددة» بدل «المدينة: 0» — عرض فقط،
        /// بلا أي تغيير في البيانات المخزّنة.
        /// </summary>
        internal static string CityDisplay(string? city) =>
            AccountsPageLogic.CityDisplay(city);

        /// <summary>
        /// حسم عميل البحث قبل أي إجراء (كشف/رابط/إضافة): اختيار
        /// مثبّت يكسب، وإلا التطابق الوحيد لنص الخانة يثبّت نفسه
        /// — عيب حي: كتابة الاسم عرضت الرصيد والحركات لكن زر
        /// رابط الكشف قال «اختر العميل أولًا» لأن الاختيار لم
        /// يثبت. تعدد/انعدام التطابق يعيد null فلا إجراء على
        /// عميل غير مؤكد. منطق نقي قابل للاختبار.
        /// </summary>
        internal static Client? ResolveClientSelection(
            IReadOnlyList<Client> clients, Client? selected, string? text) =>
            AccountsPageLogic.ResolveClientSelection(
                clients, selected, text, ChooseClientPrompt);

        /// <summary>
        /// تثبيت العميل المحسوم في القائمة نفسها قبل الإجراء،
        /// فيتطابق المعروض والمختار والمنفَّذ عليه.
        /// </summary>
        private Client? EnsureClientSelected()
        {
            var resolved = ResolveClientSelection(
                _viewModel.AllClients,
                ClientComboBox.SelectedItem as Client,
                ClientComboBox.Text);
            if (resolved != null
                && !ReferenceEquals(ClientComboBox.SelectedItem, resolved))
                ClientComboBox.SelectedItem = resolved;
            return resolved;
        }

        /// <param name="preselectedClientId">
        /// عميل يُختار عند الفتح (الرجوع من صفحة المشتريات بعد فاتورة
        /// خامات دفعها العميل)؛ غيابه أو عدم وجوده يترك الصفحة بلا
        /// عميل مختار حتى يختار المستخدم بنفسه — لا أول عميل ولا
        /// آخر مختار يفتح عشوائيًا ببياناته وأرصدته.
        /// </param>
        public AccountsContent(int? preselectedClientId = null)
        {
            InitializeComponent();
            // عملة الدفع: الجنيه افتراضيًا، والقائمة من طبقة
            // الخدمة النقية حتى تتطابق مع الويب لاحقًا.
            CurrencyComboBox.ItemsSource =
                ForeignCurrencyPaymentLogic.CurrencyOptions;
            CurrencyComboBox.SelectedValue =
                ForeignCurrencyPaymentLogic.BaseCurrencyCode;
            _context = CreatePageContext();

            // تحديث عنوان النافذة باسم الشركة الحالي فور فتح النموذج
            UpdateCompanyInfoInTitle();

            InitializeDataFromDatabase(preselectedClientId);
            TransactionsDataGrid.ItemsSource = _viewModel.CurrentClientTransactions;
            TextBoxAutoComplete.Attach(ItemTextBox, () => _itemSuggestions);

            // بحث العملاء بالكتابة: سلوك SearchableComboBox الموحد (بند 12)

            // التخلص من سياق النافذة بعد اكتمال إغلاقها فعلًا
            AccountsShellHosting.OnHostWindowLoaded(this, () => IsHostedInShell,
                host => host.Closed += AccountsForm_Closed);
            ApplyPermissionGates();
        }

        private void AccountsForm_Closed(object? sender, EventArgs e)
        {
            // Closed لا Closing: لا يموت السياق إن أُلغي إغلاق
            // وبقيت النافذة مفتوحة، ولا يُمسّ أي سياق مشترك
            // قد تكون الوجهة التالية التقطته قبل إغلاقنا.
            Cleanup();
        }

        // دالة لتحديث عنوان النافذة باسم الشركة من الإعدادات
        private void UpdateCompanyInfoInTitle()
        {
            try
            {
                if (SettingsManager.CurrentSettings != null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.CompanyName))
                {
                    if (Window.GetWindow(this) is Window hostWindow) hostWindow.Title = $"{SettingsManager.CurrentSettings.CompanyName} - إدارة حسابات العملاء";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error updating company title: {ex.Message}");
            }
        }

        private void InitializeDataFromDatabase(int? preselectedClientId = null)
        {
            try
            {
                _viewModel.AllClients = LoadClientsForSearch(_context);
                if (_viewModel.AllClients.Any())
                {
                    ClientComboBox.ItemsSource = _viewModel.AllClients;
                    var preselected = InitialClientSelection(
                        _viewModel.AllClients, preselectedClientId);
                    ClientComboBox.SelectedItem = preselected;
                    if (preselected == null)
                        ClientComboBox.Text = ChooseClientPrompt;
                }
                var employees = _context.Employees.Where(e => e.Status == EmployeeStatus.Active || e.Status == EmployeeStatus.OnLeave).OrderBy(e => e.Name).ToList(); // النشطون فقط لعهدة جديدة
                if (employees.Any())
                {
                    EmployeePettyCashComboBox.ItemsSource = employees;
                }
                DatePicker.SelectedDate = DateTime.Today;
                RefreshItemSuggestions();
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تحميل بيانات حسابات العملاء", ex.InnerException ?? ex);
            }
        }

        // اقتراحات البند: أحدث 2000 حركة كقيم فقط، مرتبة بالتكرار
        // ثم الأحدث؛ فشلها لا يعطل الشاشة (إدخال حر بلا اقتراحات).
        private void RefreshItemSuggestions()
        {
            try
            {
                var previous = _context.Transactions.AsNoTracking()
                    .OrderByDescending(t => t.Date).ThenByDescending(t => t.ID)
                    .Take(2000)
                    .Select(t => new { t.Item, t.Date })
                    .ToList();
                _itemSuggestions = FasterEntryLogic.RankSuggestions(
                    previous.Select(t =>
                        new FasterEntryLogic.SuggestionSource(t.Item, t.Date)));
            }
            catch
            {
                _itemSuggestions = Array.Empty<string>();
            }
        }
    }
}
