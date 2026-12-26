using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using System.Globalization;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    public partial class AccountsContent : UserControl, ICompanyInfoContainer
    {
        private readonly AppDbContext _context;
        private ObservableCollection<Transaction> _currentClientTransactions = new ObservableCollection<Transaction>();
        // كل حركات العميل المحدد؛ المعروضة هي المفلترة بخانة بحث السجل (بند 11)
        private readonly List<Transaction> _allClientTransactions = new List<Transaction>();
        private List<Client> _allClients = new List<Client>();
        private bool _statementExportBusy;
        private bool _addTransactionBusy;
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
            contextFactory?.Invoke() ?? DbContextManager.CreateContext();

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
            preselectedClientId.HasValue
                ? clients.FirstOrDefault(c => c.ID == preselectedClientId.Value)
                : null;

        /// <summary>
        /// مدينة العميل للعرض: قيمة «0» القديمة (أو فراغ) ليست
        /// مدينة فتظهر «غير محددة» بدل «المدينة: 0» — عرض فقط،
        /// بلا أي تغيير في البيانات المخزّنة.
        /// </summary>
        internal static string CityDisplay(string? city)
        {
            var trimmed = city?.Trim();
            return string.IsNullOrEmpty(trimmed)
                   || trimmed == "0" || trimmed == "٠"
                ? "غير محددة"
                : trimmed;
        }

        /// <summary>
        /// حسم عميل البحث قبل أي إجراء (كشف/رابط/إضافة): اختيار
        /// مثبّت يكسب، وإلا التطابق الوحيد لنص الخانة يثبّت نفسه
        /// — عيب حي: كتابة الاسم عرضت الرصيد والحركات لكن زر
        /// رابط الكشف قال «اختر العميل أولًا» لأن الاختيار لم
        /// يثبت. تعدد/انعدام التطابق يعيد null فلا إجراء على
        /// عميل غير مؤكد. منطق نقي قابل للاختبار.
        /// </summary>
        internal static Client? ResolveClientSelection(
            IReadOnlyList<Client> clients, Client? selected, string? text)
        {
            if (selected != null
                && (string.IsNullOrWhiteSpace(text)
                    || string.Equals(text.Trim(), ChooseClientPrompt,
                        StringComparison.Ordinal)))
                return selected;
            return SearchableComboLogic.ResolveSelection(
                clients, selected, text,
                c => new string?[]
                {
                    c.DisplayName, c.OwnerName, c.ClientCode,
                    c.PieceNumber, c.PhoneNumber
                },
                c => c.DisplayName);
        }

        /// <summary>
        /// تثبيت العميل المحسوم في القائمة نفسها قبل الإجراء،
        /// فيتطابق المعروض والمختار والمنفَّذ عليه.
        /// </summary>
        private Client? EnsureClientSelected()
        {
            var resolved = ResolveClientSelection(
                _allClients,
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
            _context = CreatePageContext();

            // تحديث عنوان النافذة باسم الشركة الحالي فور فتح النموذج
            UpdateCompanyInfoInTitle();

            InitializeDataFromDatabase(preselectedClientId);
            TransactionsDataGrid.ItemsSource = _currentClientTransactions;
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
                _allClients = LoadClientsForSearch(_context);
                if (_allClients.Any())
                {
                    ClientComboBox.ItemsSource = _allClients;
                    var preselected = InitialClientSelection(
                        _allClients, preselectedClientId);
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

        private void ClientComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ClientComboBox.SelectedItem is Client selectedClient)
            {
                UpdateClientDetails(selectedClient);
                UpdateTransactionsDataGrid(selectedClient.ID);
                CalculateBalances();
            }
            else
            {
                // أثناء بحث بلا تطابق يزول الاختيار؛ لا تبقَ بيانات/أرصدة
                // العميل السابق معروضة كأنها للبحث الحالي.
                PlotNumberTextBlock.Text = string.Empty;
                NeighborhoodTextBlock.Text = string.Empty;
                AdjacentTextBlock.Text = string.Empty;
                CityTextBlock.Text = string.Empty;
                PlotNumberLabel.Text = "رقم القطعة: ";
                NeighborhoodLabel.Text = "المجاورة: ";
                AdjacentLabel.Text = "الحي: ";
                CityLabel.Text = "المدينة: ";
                _allClientTransactions.Clear();
                _currentClientTransactions.Clear();
                if (TransactionSearchCountText != null)
                    TransactionSearchCountText.Text =
                        GlobalSearchService.ResultCountText(0, 0);
                TotalIncome.Text = string.Empty;
                TotalExpense.Text = string.Empty;
                RemainingBalance.Text = string.Empty;
                ClientBalance.Text = string.Empty;
                SupervisionFeesNote.Text = string.Empty;
                SupervisionFeesNote.Visibility = Visibility.Collapsed;
            }
        }

        private void TransactionTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            IncomePaymentMethodComboBox.Visibility = Visibility.Collapsed;
            ExpensePaymentMethodComboBox.Visibility = Visibility.Collapsed;
            PaymentMethodLabel.Visibility = Visibility.Collapsed;
            EmployeeLabel.Visibility = Visibility.Collapsed;
            EmployeePettyCashComboBox.Visibility = Visibility.Collapsed;
            EmployeePettyCashComboBox.SelectedIndex = -1;
            if (TransactionTypeComboBox.SelectedItem is ComboBoxItem selectedItem)
            {
                string transactionType = selectedItem.Content?.ToString() ?? string.Empty;
                if (transactionType == "واردات")
                {
                    PaymentMethodLabel.Visibility = Visibility.Visible;
                    IncomePaymentMethodComboBox.Visibility = Visibility.Visible;
                    ExpensePaymentMethodComboBox.SelectedIndex = -1;
                }
                else if (transactionType == "مصروفات")
                {
                    PaymentMethodLabel.Visibility = Visibility.Visible;
                    ExpensePaymentMethodComboBox.Visibility = Visibility.Visible;
                    IncomePaymentMethodComboBox.SelectedIndex = -1;
                }
                else if (transactionType == "تكلفة مشتريات")
                {
                    // طريقة الدفع مهملة في تكلفة المشتريات (الحفظ
                    // يثبّتها «فاتورة مشتريات» بلا مرآة خزينة): تُخفى
                    // القائمة واسمها ويُمسح أي اختيار سابق حتى لا
                    // يظن المستخدم أن اختياره سيُحفظ أو يؤثر
                    PaymentMethodLabel.Visibility = Visibility.Collapsed;
                    IncomePaymentMethodComboBox.Visibility = Visibility.Collapsed;
                    ExpensePaymentMethodComboBox.Visibility = Visibility.Collapsed;
                    IncomePaymentMethodComboBox.SelectedIndex = -1;
                    ExpensePaymentMethodComboBox.SelectedIndex = -1;
                    EmployeeLabel.Visibility = Visibility.Collapsed;
                    EmployeePettyCashComboBox.Visibility = Visibility.Collapsed;
                }
            }
        }

        // «عهدة» واردة كانت (عميل دفع لموظف) أم مصروفة (صرف من
        // عهدة موظف) تظهر قائمة الموظف صاحب العهدة، وأي طريقة
        // أخرى تخفيها وتمسح اختيارها حتى لا يلتصق موظف بحركة
        // كاش/بنك/محفظة. فرض الاختيار نفسه عند الحفظ في
        // AddTransactionCoreAsync.
        private void IncomePaymentMethodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => UpdateEmployeeVisibilityForPaymentMethod(
                IncomePaymentMethodComboBox);

        private void ExpensePaymentMethodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => UpdateEmployeeVisibilityForPaymentMethod(
                ExpensePaymentMethodComboBox);

        private void UpdateEmployeeVisibilityForPaymentMethod(ComboBox paymentMethodComboBox)
        {
            string? method = (paymentMethodComboBox.SelectedItem as ComboBoxItem)
                ?.Content?.ToString();
            if (ClientCustodyPaymentLogic.RequiresEmployee(method))
            {
                EmployeeLabel.Visibility = Visibility.Visible;
                EmployeePettyCashComboBox.Visibility = Visibility.Visible;
            }
            else
            {
                EmployeeLabel.Visibility = Visibility.Collapsed;
                EmployeePettyCashComboBox.Visibility = Visibility.Collapsed;
                EmployeePettyCashComboBox.SelectedIndex = -1;
            }
        }

        private async void AddTransactionButton_Click(object sender, RoutedEventArgs e)
            => await AddTransactionCoreAsync(saveAndAddAnother: false);

        private async void SaveAndAddAnotherButton_Click(object sender, RoutedEventArgs e)
            => await AddTransactionCoreAsync(saveAndAddAnother: true);

        // مسار إضافة حركة العميل الأصلي الوحيد: الإضافة العادية
        // و«حفظ وإضافة أخرى» و«تكرار» كلها تمر هنا بمرآة الخزينة
        // وصلاحية الإضافة نفسها، فلا مسار حفظ موازٍ لأي منها.
        private async System.Threading.Tasks.Task AddTransactionCoreAsync(
            bool saveAndAddAnother, bool isDuplicate = false)
        {
            if (_addTransactionBusy) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return;
            decimal? parsedAmount = MoneyTextParser.TryParse(AmountTextBox.Text);
            if (EnsureClientSelected() == null)
            {
                MessageBox.Show("اختر العميل أولًا قبل إضافة معاملة.",
                    "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (TransactionTypeComboBox.SelectedItem == null ||
                string.IsNullOrWhiteSpace(ItemTextBox.Text) ||
                !parsedAmount.HasValue || parsedAmount.Value <= 0 ||
                DatePicker.SelectedDate == null)
            {
                MessageBox.Show("يرجى ملء جميع الحقول المطلوبة بشكل صحيح.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            decimal amount = parsedAmount.Value;
            var selectedClient = (Client)ClientComboBox.SelectedItem;
            var transactionTypeContent = ((ComboBoxItem)TransactionTypeComboBox.SelectedItem).Content.ToString();
            string paymentMethod = string.Empty;
            Employee? employee = null;
            TransactionType typeEnum;
            switch (transactionTypeContent)
            {
                case "واردات":
                    typeEnum = TransactionType.Income;
                    if (IncomePaymentMethodComboBox.SelectedItem is ComboBoxItem selectedIncomeMethod)
                    {
                        paymentMethod = selectedIncomeMethod.Content?.ToString()?.Trim() ?? string.Empty;
                    }
                    break;
                case "مصروفات":
                    typeEnum = TransactionType.Expense;
                    if (ExpensePaymentMethodComboBox.SelectedItem is ComboBoxItem selectedExpenseMethod)
                    {
                        paymentMethod = selectedExpenseMethod.Content?.ToString()?.Trim() ?? string.Empty;
                    }
                    break;
                case "تكلفة مشتريات":
                    typeEnum = TransactionType.CostOfPurchase;
                    paymentMethod = "فاتورة مشتريات";
                    break;
                default:
                    MessageBox.Show("نوع المعاملة غير صالح.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
            }
            if (string.IsNullOrEmpty(paymentMethod) && typeEnum != TransactionType.CostOfPurchase)
            {
                MessageBox.Show("يرجى اختيار طريقة الدفع.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            // العهدة بلا صاحب لا تُحفظ، واردة كانت أم مصروفة:
            // الموظف المختار هو من استلم دفعة العميل في عهدته
            // (أو صُرف من عهدته)، وبه يُسمى حساب الخزينة المقابل.
            // إظهار القائمة هنا أيضًا حتى لو وصل الحفظ من تكرار
            // لم يُطلق حدث تغيير الاختيار، فيبقى التصحيح ممكنًا.
            if (ClientCustodyPaymentLogic.RequiresEmployee(paymentMethod))
            {
                if (EmployeePettyCashComboBox.SelectedItem is Employee selectedEmployee)
                {
                    employee = selectedEmployee;
                }
                else
                {
                    UpdateEmployeeVisibilityForPaymentMethod(
                        typeEnum == TransactionType.Income
                            ? IncomePaymentMethodComboBox
                            : ExpensePaymentMethodComboBox);
                    MessageBox.Show(
                        typeEnum == TransactionType.Income
                            ? "يرجى اختيار اسم الموظف الذي استلم الدفعة في عهدته."
                            : "يرجى اختيار اسم الموظف في حالة المصروفات بنظام العهدة.",
                        "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
            // تاريخ مستقبلي تأكيد لا منع، بصياغة نوافذ الخزينة
            // نفسها؛ قبل اقتراح ربط العقد وقبل أي حفظ فلا أثر
            // عند الرفض.
            if (DatePicker.SelectedDate.Value.Date > DateTime.Today &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("التاريخ المختار في المستقبل. هل تريد المتابعة؟", "تأكيد التاريخ"))
                return;
            // اقتراح ربط الوارد بعقد ترخيص مفتوح (بند 18): يُقترح
            // فقط ولا يُربط إلا بتأكيد المستخدم، والافتراضي «لا».
            int? licenseContractId = typeEnum == TransactionType.Income
                ? ProposeLicenseContractLink(selectedClient, amount)
                : null;
            var newTransaction = new Transaction
            {
                ClientId = selectedClient.ID,
                ProfessionalLicenseContractId = licenseContractId,
                Item = ItemTextBox.Text.Trim(),
                Amount = amount,
                Date = DatePicker.SelectedDate.Value,
                Notes = NotesTextBox.Text.Trim(),
                Type = typeEnum,
                PaymentCode = paymentMethod,
                EmployeeId = employee?.Id,
                Operation = paymentMethod,
                PaymentStatus = "Paid"
            };
            IDbContextTransaction? transactionScope = null;
            // منع نقرة مزدوجة تنشئ المعاملة ومرآة الخزينة مرتين.
            _addTransactionBusy = true;
            AddTransactionButton.IsEnabled = false;
            SaveAndAddAnotherButton.IsEnabled = false;
            try
            {
                transactionScope = await _context.Database.BeginTransactionAsync();
                _context.Transactions.Add(newTransaction);
                await _context.SaveChangesAsync();
                var client = await _context.Clients.FindAsync(selectedClient.ID);
                if (client != null)
                {
                    // الرصيد يُحسب تلقائياً من المعاملات، لا داعي لتعيينه يدوياً
                    _context.Clients.Update(client);
                }
                // تكلفة المشتريات لا تُنشئ مرآة خزينة هنا: الصرف الفعلي يتم عند
                // دفع المورد، ومرآة باسم «فاتورة مشتريات» تشوّه أرصدة الحسابات.
                if (!string.IsNullOrEmpty(paymentMethod) && typeEnum != TransactionType.CostOfPurchase)
                {
                    // مرآة واحدة باتجاه النوع: الوارد بالعهدة من
                    // العميل إلى «عهدة {الموظف}» فتزيد عهدته
                    // والخزينة مرة واحدة بلا مساس بكاش/بنك/محفظة،
                    // والمصروف بالعهدة بالعكس كما كان.
                    string treasuryAccountName =
                        ClientCustodyPaymentLogic.TreasuryAccountName(
                            paymentMethod, employee?.Name);
                    var treasuryAccount = await _context.TreasuryAccounts
                        .FirstOrDefaultAsync(t => t.AccountName == treasuryAccountName);
                    if (treasuryAccount == null)
                    {
                        treasuryAccount = new TreasuryAccount
                        {
                            AccountName = treasuryAccountName,
                            LastUpdated = DateTime.Now
                        };
                        _context.TreasuryAccounts.Add(treasuryAccount);
                    }
                    bool inbound = typeEnum == TransactionType.Income;
                    _context.TreasuryTransactions.Add(
                        ClientCustodyPaymentLogic.CreateMirror(
                            inbound ? TransactionType.Income : TransactionType.Expense,
                            inbound,
                            selectedClient.OwnerName,
                            newTransaction.Item,
                            newTransaction.Date,
                            amount,
                            newTransaction.ID,
                            employee?.Id,
                            treasuryAccountName));
                }
                await _context.SaveChangesAsync();
                await transactionScope.CommitAsync();
                UpdateTransactionsDataGrid(selectedClient.ID);
                CalculateBalances();
                // إبقاء العميل ونوع المعاملة وطريقة الدفع والموظف
                // والتاريخ للحركة التالية، ومسح البند والمبلغ
                // والملاحظات فقط حتى لا تتكرر الحركة بالقصور.
                ClearInputFields(keepEntryContext: true);
                RefreshItemSuggestions();
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                int savedTransactionId = newTransaction.ID;
                bool offerReceipt = FasterEntryLogic.ShouldOfferReceiptPrint(
                    PermissionService.CurrentRole, wasNewEntry: true,
                    receiptEligible: typeEnum == TransactionType.Income);
                ToastNotificationWindow.ShowSuccess(
                    isDuplicate ? "تم تكرار الحركة" : "تمت الإضافة",
                    (isDuplicate
                        ? $"كُرّرت الحركة بتاريخ اليوم: {newTransaction.Item} — {amount:N2} ج.م"
                        : $"أُضيفت المعاملة: {newTransaction.Item} — {amount:N2} ج.م")
                    + (saveAndAddAnother ? " — جاهز لإضافة أخرى بنفس النوع وطريقة الدفع والتاريخ." : string.Empty),
                    offerReceipt ? "طباعة إيصال" : null,
                    offerReceipt
                        ? () => PrintReceiptForTransaction(savedTransactionId)
                        : null);
                ItemTextBox.Focus();
            }
            catch (Exception ex)
            {
                transactionScope?.Rollback();
                ArabicError.Show(Window.GetWindow(this), "حفظ الحركة", ex.InnerException ?? ex);
                App.LogException(ex, "AccountsContent");
            }
            finally
            {
                _addTransactionBusy = false;
                AddTransactionButton.IsEnabled = true;
                SaveAndAddAnotherButton.IsEnabled = true;
            }
        }

        /// <summary>
        /// اقتراح ربط وارد عميل بعقد ترخيص مفتوح له باقي أتعاب
        /// (بند 18). الربط لا يحدث إلا بتأكيد صريح والافتراضي
        /// الرفض؛ وبلا عقد مفتوح لا سؤال أصلًا (إدخال أقل). عند
        /// تعدد العقود المفتوحة يختار المستخدم واحدًا أو يتخطى.
        /// يعيد رقم العقد المؤكد أو null.
        /// </summary>
        private int? ProposeLicenseContractLink(Client client, decimal amount)
        {
            try
            {
                // المؤرشف مغلق تشغيليًا: لا يُقترح ربط وارد جديد به
                var contracts = _context.ProfessionalLicenseContracts
                    .Where(c => c.ClientId == client.ID && !c.IsArchived)
                    .ToList();
                if (contracts.Count == 0)
                    return null;

                var downPaymentTxIds = contracts
                    .Where(c => c.DownPaymentTransactionId.HasValue)
                    .Select(c => c.DownPaymentTransactionId!.Value).ToHashSet();
                var contractIds = contracts.Select(c => c.ID).ToHashSet();
                var income = _context.Transactions
                    .Where(t => t.Type == TransactionType.Income &&
                                ((t.ProfessionalLicenseContractId.HasValue &&
                                  contractIds.Contains(t.ProfessionalLicenseContractId.Value)) ||
                                 downPaymentTxIds.Contains(t.ID)))
                    .Select(t => new { t.ID, t.ProfessionalLicenseContractId, t.Amount })
                    .ToList();

                var candidates = LicenseFeesLogic.OrderCandidates(contracts.Select(c =>
                {
                    decimal linked = income
                        .Where(t => t.ProfessionalLicenseContractId == c.ID ||
                                    (c.DownPaymentTransactionId.HasValue &&
                                     t.ID == c.DownPaymentTransactionId.Value))
                        .Sum(t => t.Amount);
                    decimal collected = LicenseFeesLogic.Collected(
                        c.DownPaymentAmount, c.DownPaymentTransactionId, linked);
                    return new OpenLicenseContractCandidate(
                        c.ID, c.ContractNumber, c.ContractDate,
                        c.TotalFees, collected, c.TotalFees - collected);
                }));
                if (candidates.Count == 0)
                    return null;

                if (candidates.Count == 1)
                {
                    var only = candidates[0];
                    bool link = SafeConfirm.Ask(Window.GetWindow(this),
                        $"لهذا العميل عقد ترخيص مفتوح {only.ContractNumber} " +
                        $"باقي أتعابه {only.Remaining:N2} ج.م.\n" +
                        $"هل هذا الوارد ({amount:N2} ج.م) تحصيل من أتعاب هذا العقد؟\n" +
                        "«نعم» تربطه بالعقد فينقص باقيه، و«لا» تسجّله واردًا عامًا كما كان.",
                        "ربط الوارد بعقد ترخيص؟",
                        yesText: "نعم، اربطه بالعقد",
                        noText: "لا، وارد عام");
                    return link ? only.ContractId : null;
                }

                // عقود مفتوحة متعددة: اختيار واحد أو تخطٍّ (الافتراضي)
                var list = new ListBox
                {
                    FontSize = 14,
                    Margin = new Thickness(20, 10, 20, 10),
                    MaxHeight = 220,
                    ItemsSource = candidates.Select(c =>
                        $"عقد {c.ContractNumber} — باقي أتعابه {c.Remaining:N2} ج.م").ToList()
                };
                list.SelectedIndex = 0;
                var skipButton = new Button
                {
                    Content = "لا، وارد عام", FontSize = 14, FontWeight = FontWeights.Bold,
                    Padding = new Thickness(22, 9, 22, 9), Margin = new Thickness(0, 0, 10, 0),
                    IsDefault = true, IsCancel = true
                };
                var linkButton = new Button
                {
                    Content = "اربطه بالعقد المحدد", FontSize = 14,
                    Padding = new Thickness(22, 9, 22, 9),
                    Background = System.Windows.Media.Brushes.SeaGreen,
                    Foreground = System.Windows.Media.Brushes.White
                };
                var buttons = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(20, 0, 20, 20)
                };
                buttons.Children.Add(skipButton);
                buttons.Children.Add(linkButton);
                var layout = new StackPanel();
                layout.Children.Add(new TextBlock
                {
                    Text = $"لهذا العميل {candidates.Count} عقود ترخيص مفتوحة. " +
                           $"هل هذا الوارد ({amount:N2} ج.م) تحصيل من أتعاب أحدها؟",
                    FontSize = 14, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(20, 20, 20, 0)
                });
                layout.Children.Add(list);
                layout.Children.Add(buttons);
                var dialog = new Window
                {
                    Title = "ربط الوارد بعقد ترخيص؟",
                    Content = layout,
                    Width = 520,
                    SizeToContent = SizeToContent.Height,
                    ResizeMode = ResizeMode.NoResize,
                    FlowDirection = FlowDirection.RightToLeft,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Owner = Window.GetWindow(this),
                    ShowInTaskbar = false
                };
                bool linkClicked = false;
                skipButton.Click += (_, _) => dialog.DialogResult = false;
                linkButton.Click += (_, _) => { linkClicked = true; dialog.DialogResult = true; };
                dialog.Loaded += (_, _) => skipButton.Focus();
                if (dialog.ShowDialog() != true || !linkClicked || list.SelectedIndex < 0)
                    return null;
                return candidates[list.SelectedIndex].ContractId;
            }
            catch
            {
                // فشل الاقتراح لا يعطّل تسجيل الوارد نفسه
                return null;
            }
        }

        // «تكرار» حركة عميل: ملء نموذج الإضافة من مسودة بتاريخ
        // اليوم ثم الحفظ بمسار الإضافة الأصلي نفسه، فتُنشأ مرآة
        // الخزينة من جديد ولا تُنسخ روابط فاتورة/أتعاب خطرة.
        // إن نقص اختيار (موظف عهدة لم يعد نشطًا مثلًا) يبقى النموذج
        // ممتلئًا لتصحيحه بدل حفظ ناقص.
        private async void DuplicateTransaction_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                    return;
                if (((Button)sender).DataContext is not Transaction source)
                    return;
                var check = FasterEntryLogic.CheckClientTransactionDuplicate(source);
                if (!check.Allowed)
                {
                    MessageBox.Show(check.Reason, "تكرار حركة",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var draft = FasterEntryLogic.BuildClientTransactionDuplicate(
                    source, DateTime.Today);
                if (ClientComboBox.SelectedItem is not Client selected
                    || selected.ID != draft.ClientId)
                {
                    var owner = _allClients.FirstOrDefault(c => c.ID == draft.ClientId);
                    if (owner == null)
                    {
                        MessageBox.Show("عميل هذه الحركة لم يعد موجودًا، فلا يمكن تكرارها.",
                            "تكرار حركة", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    ClientComboBox.SelectedItem = owner;
                }

                SelectComboBoxItemByContent(TransactionTypeComboBox,
                    draft.Type == TransactionType.Income ? "واردات" : "مصروفات");
                // اختيار النوع يصفّر اختيارات طريقة الدفع، فتُضبط بعده.
                // إظهار قائمة الموظف صراحةً أيضًا: إعادة اختيار الطريقة
                // نفسها لا تُطلق حدث تغيير، وبدونه تبقى القائمة مخفية
                // فلا يستطيع المستخدم تصحيح موظف لم يعد نشطًا.
                var paymentMethodComboBox = draft.Type == TransactionType.Income
                    ? IncomePaymentMethodComboBox
                    : ExpensePaymentMethodComboBox;
                SelectComboBoxItemByContent(
                    paymentMethodComboBox, draft.PaymentCode);
                UpdateEmployeeVisibilityForPaymentMethod(paymentMethodComboBox);
                if (ClientCustodyPaymentLogic.RequiresEmployee(draft.PaymentCode)
                    && draft.EmployeeId.HasValue
                    && EmployeePettyCashComboBox.ItemsSource is System.Collections.IEnumerable employees)
                {
                    EmployeePettyCashComboBox.SelectedItem = employees
                        .Cast<Employee>()
                        .FirstOrDefault(em => em.Id == draft.EmployeeId.Value);
                }
                ItemTextBox.Text = draft.Item;
                AmountTextBox.Text = draft.Amount.ToString(
                    "0.##", CultureInfo.InvariantCulture);
                NotesTextBox.Text = draft.Notes ?? string.Empty;
                DatePicker.SelectedDate = draft.Date;

                await AddTransactionCoreAsync(
                    saveAndAddAnother: false, isDuplicate: true);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تكرار الحركة", ex.InnerException ?? ex);
            }
            finally
            {
                AddTransactionButton.IsEnabled = true;
                SaveAndAddAnotherButton.IsEnabled = true;
            }
        }

        private static void SelectComboBoxItemByContent(
            ComboBox comboBox, string? content)
        {
            comboBox.SelectedItem = comboBox.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item =>
                    string.Equals(item.Content?.ToString(), content,
                        StringComparison.Ordinal));
        }

        // فاتورة خامات دفعها العميل مباشرة (مفصلة): تنقّل يقفل نافذة
        // الحسابات الحالية ويفتح المشتريات بوضع client-direct للعميل
        // المحدد، فلا تبقى نافذتان. عند إغلاق المشتريات نرجع لحسابات
        // العميل نفسه — إلا إن كان المستخدم قد تنقّل بنفسه من القائمة
        // الجانبية/زر الرئيسية لوجهة أخرى ما تزال مفتوحة، فلا نفتح
        // نافذة ثانية فوق وجهته. الفحص مؤجل لما بعد اكتمال التنقل لأن
        // الوجهة تُفتح قبل إغلاق المشتريات في نمط WindowStateService.
        private void ClientDirectInvoiceButton_Click(object sender, RoutedEventArgs e)
        {
            if (EnsureClientSelected() is not Client selectedClient)
            {
                MessageBox.Show("يرجى اختيار العميل أولاً لإنشاء فاتورة خامات دفعها مباشرة.",
                    "فاتورة خامات دفعها العميل", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            int clientId = selectedClient.ID;
            // مستضافًا: مسار فواتير الشراء بمعاملات العميل
            // والدفع المباشر بدل نافذة كلاسيكية فوق Shell،
            // والرجوع بتاريخ Shell؛ بلا مشترك الكلاسيكي أدناه
            if (RequestRoute("purchase-invoices",
                    new Dictionary<string, string>
                    {
                        ["clientId"] = clientId.ToString(
                            System.Globalization.CultureInfo.InvariantCulture),
                        ["clientDirect"] = "true"
                    }))
                return;
            var page = new PurchaseInvoicesPage(clientId, clientDirect: true);
            bool returned = false;
            page.Closed += (_, _) =>
            {
                Application.Current.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() =>
                    {
                        int otherMainWindows = Application.Current.Windows
                            .OfType<Window>()
                            .Count(w => !ReferenceEquals(w, page)
                                        && w.IsVisible
                                        && WindowStateService.IsMainPage(w));
                        if (!ClientAccountsNavigationLogic.ShouldReturnToAccounts(
                                returned, otherMainWindows))
                            return;
                        returned = true;
                        WindowStateService.Navigate(null,
                            new AccountsForm(clientId),
                            closeCurrent: false, captureFromCurrent: false);
                    }));
            };
            WindowStateService.Navigate(Window.GetWindow(this), page);
        }

        // إضافة سريعة لخامات دفعها العميل دون مغادرة حسابه: حوار صغير
        // ينشئ نفس فاتورة الدفع المباشر المعتمدة، وبعد الحفظ تُحدَّث
        // الحركات والإجماليات فيظهر مستحق الأتعاب فورًا. الإلغاء بلا أثر.
        private void QuickClientDirectButton_Click(object sender, RoutedEventArgs e)
        {
            if (EnsureClientSelected() is not Client selectedClient)
            {
                MessageBox.Show("يرجى اختيار العميل أولاً لإضافة خامات دفعها مباشرة.",
                    "إضافة سريعة — خامات دفعها العميل",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var dialog = new QuickClientDirectMaterialWindow(
                selectedClient.ID, selectedClient.OwnerName)
            {
                Owner = Window.GetWindow(this)
            };
            if (dialog.ShowDialog() == true && dialog.Result != null)
            {
                UpdateTransactionsDataGrid(selectedClient.ID);
                CalculateBalances();
                MessageBox.Show(
                    $"سُجّلت فاتورة الخامات رقم {dialog.Result.Invoice.InvoiceNumber} " +
                    $"بقيمة {dialog.Result.Invoice.TotalAmount:N2} ج.م دفعها العميل مباشرة.\n" +
                    $"المستحق على العميل هو أتعاب الإشراف فقط: {dialog.Result.AccruedFee:N2} ج.م.",
                    "إضافة سريعة — خامات دفعها العميل",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private async void EditTransaction_Click(object sender, RoutedEventArgs e)
        {
            // تعديل حركة قائمة بصلاحية Edit كما في بقية
            // الصفحات؛ كان بلا بوابة داخلية اعتمادًا على القائمة
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this)))
                return;
            try
            {
                var transaction = (Transaction)((Button)sender).DataContext;
                if (transaction.Type == TransactionType.SupervisionFeeAccrual)
                {
                    MessageBox.Show("هذه الحركة أتعاب إشراف مستحقة تُدار من فاتورة الخامات التي دفعها العميل مباشرة، ولا تُعدَّل يدويًا من حسابات العملاء حتى لا تنفصل عن الفاتورة. عدّل الفاتورة نفسها من صفحة المشتريات.",
                        "أتعاب إشراف مستحقة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (transaction.PurchaseInvoiceId.HasValue)
                {
                    MessageBox.Show("هذه المعاملة مرتبطة بفاتورة مشتريات ولا يمكن تعديلها من هنا حتى لا تنفصل الفاتورة عن حساب العميل أو تُنشأ مرآة خزينة وهمية. عدّل الفاتورة نفسها من صفحة المشتريات.",
                        "معاملة مرتبطة بفاتورة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                // نافذة التعديل تعدّل الكائن نفسه؛ نحفظ نسخة للاسترجاع عند فشل الحفظ
                var snapshot = (transaction.Item, transaction.Amount, transaction.Date, transaction.Notes, transaction.Type);
                var editWindow = new EditTransactionWindow(transaction);
                if (editWindow.ShowDialog() == true)
                {
                    decimal newAmount = editWindow.EditedTransaction.Amount;
                    TransactionType newType = editWindow.EditedTransaction.Type;
                    // اتجاه مرآة الخزينة ومنع التحويلات الممنوعة من
                    // منطق واحد مختبر: وارد للأنواع الواردة (إيداع/
                    // دفع عميل أيضًا) ومصروف للصادرة، لا «غير الوارد
                    // مصروف» التي كانت تعكس الإيداع وتنشئ مرآة
                    // لتكلفة مشتريات.
                    var decision = ClientTransactionEditLogic.Decide(
                        snapshot.Type, newType,
                        transaction.PurchaseInvoiceId,
                        transaction.PaymentCode);
                    if (decision.IsForbidden)
                    {
                        (transaction.Item, transaction.Amount, transaction.Date, transaction.Notes, transaction.Type) = snapshot;
                        _context.Entry(transaction).State = EntityState.Unchanged;
                        MessageBox.Show(decision.ErrorMessage ?? "هذا التعديل غير مسموح.",
                            "تعديل غير مسموح", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    IDbContextTransaction? transactionScope = null;
                    try
                    {
                        transactionScope = await _context.Database.BeginTransactionAsync();
                        transaction.Item = editWindow.EditedTransaction.Item;
                        transaction.Amount = newAmount;
                        transaction.Date = editWindow.EditedTransaction.Date;
                        transaction.Notes = editWindow.EditedTransaction.Notes;
                        transaction.Type = newType;
                        _context.Transactions.Update(transaction);
                        var client = await _context.Clients.FindAsync(transaction.ClientId);
                        if (client != null)
                        {
                            // الرصيد يُحسب تلقائياً من المعاملات، لا داعي لتعيينه يدوياً
                            _context.Clients.Update(client);
                        }
                        string clientName = client?.OwnerName ?? string.Empty;
                        // RelatedAccountId مشترك بين مرايا العملاء والموردين ومصروفات
                        // المكتب؛ مرآة العميل وارد/مصروف فقط، فبدون فلترة
                        // النوع قد نعدّل مرآة مورد/مكتب بالخطأ.
                        var mirrors = await _context.TreasuryTransactions
                            .Where(t => t.RelatedAccountId == transaction.ID &&
                                (t.Type == TransactionType.Income || t.Type == TransactionType.Expense))
                            .OrderBy(t => t.Id)
                            .ToListAsync();
                        if (decision.Action == ClientMirrorAction.RemoveMirror)
                        {
                            // تكلفة مشتريات قائمة: لا مرآة خزينة لها،
                            // وأي مرآة شاذة مرتبطة بها تُحذف.
                            _context.TreasuryTransactions.RemoveRange(mirrors);
                        }
                        else if (decision.Action == ClientMirrorAction.KeepMirrorAsIs)
                        {
                            // تحويل قائم بلا تغيير نوعه: المرآة تبقى
                            // باتجاهها، ويُحدَّث مبلغها/تاريخها فقط.
                            foreach (var mirror in mirrors)
                            {
                                mirror.Date = transaction.Date;
                                mirror.Amount = newAmount;
                                mirror.Description = $"معاملة للعميل {clientName} - {transaction.Item}";
                                _context.TreasuryTransactions.Update(mirror);
                            }
                        }
                        else
                        {
                            bool inbound =
                                decision.Action == ClientMirrorAction.UpsertInbound;
                            bool hasRealPaymentCode =
                                ClientTransactionEditLogic.HasRealPaymentCode(
                                    transaction.PaymentCode);
                            // بلا طريقة دفع حقيقية وبلا مرآة قائمة لا
                            // تُخترع مرآة؛ القائمة تُحدَّث باتجاهها الصحيح.
                            if (hasRealPaymentCode || mirrors.Count > 0)
                            {
                                // تعديل وارد/مصروف بالعهدة يبقي مرآته
                                // على «عهدة {الموظف}» باتجاه النوع
                                // الجديد؛ وإن حُذف الموظف بقي حساب
                                // المرآة القائم كما قُيد بدل «عهدة»
                                // عامة بلا صاحب.
                                string? employeeName = null;
                                if (ClientCustodyPaymentLogic.RequiresEmployee(
                                        transaction.PaymentCode)
                                    && transaction.EmployeeId.HasValue)
                                {
                                    var employee = await _context.Employees
                                        .FindAsync(transaction.EmployeeId);
                                    employeeName = employee?.Name;
                                }
                                string treasuryAccountName =
                                    ClientCustodyPaymentLogic.TreasuryAccountName(
                                        transaction.PaymentCode,
                                        employeeName,
                                        ClientCustodyPaymentLogic
                                            .ExistingCustodyAccount(
                                                mirrors.FirstOrDefault()));
                                if (hasRealPaymentCode)
                                {
                                    var treasuryAccount = await _context.TreasuryAccounts
                                        .FirstOrDefaultAsync(t => t.AccountName == treasuryAccountName);
                                    if (treasuryAccount == null)
                                    {
                                        treasuryAccount = new TreasuryAccount
                                        {
                                            AccountName = treasuryAccountName,
                                            LastUpdated = DateTime.Now
                                        };
                                        _context.TreasuryAccounts.Add(treasuryAccount);
                                    }
                                }
                                var treasuryTransaction = mirrors.FirstOrDefault();
                                if (treasuryTransaction == null)
                                {
                                    treasuryTransaction = new TreasuryTransaction
                                    {
                                        RelatedAccountId = transaction.ID
                                    };
                                    _context.TreasuryTransactions.Add(treasuryTransaction);
                                }
                                ClientCustodyPaymentLogic.ApplyMirror(
                                    treasuryTransaction,
                                    decision.MirrorType!.Value,
                                    inbound,
                                    clientName,
                                    transaction.Item,
                                    transaction.Date,
                                    newAmount,
                                    transaction.EmployeeId,
                                    treasuryAccountName);
                                if (treasuryTransaction.Id > 0)
                                    _context.TreasuryTransactions.Update(treasuryTransaction);
                                // مرايا مكررة زائدة تُحذف حتى لا يتضاعف القيد
                                if (mirrors.Count > 1)
                                    _context.TreasuryTransactions.RemoveRange(mirrors.Skip(1));
                            }
                        }
                        await _context.SaveChangesAsync();
                        await transactionScope.CommitAsync();
                        if (ClientComboBox.SelectedItem is Client selectedClient)
                        {
                            UpdateTransactionsDataGrid(selectedClient.ID);
                            CalculateBalances();
                            SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                        }
                        MessageBox.Show("تم تعديل المعاملة بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        transactionScope?.Rollback();
                        // استرجاع القيم الأصلية حتى لا يبقى الكائن معدّلًا في الذاكرة
                        // ويُحفظ لاحقًا مع أي عملية حفظ أخرى
                        (transaction.Item, transaction.Amount, transaction.Date, transaction.Notes, transaction.Type) = snapshot;
                        _context.Entry(transaction).State = EntityState.Unchanged;
                        ArabicError.Show(Window.GetWindow(this), "حفظ تعديل الحركة", ex.InnerException ?? ex);
                        App.LogException(ex, "AccountsContent");
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تعديل الحركة", ex.InnerException ?? ex);
            }
        }

        private async void DeleteTransaction_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, Window.GetWindow(this)))
                return;
            if (((Button)sender).DataContext is not Transaction transaction) return;

            if (transaction.Type == TransactionType.SupervisionFeeAccrual)
            {
                MessageBox.Show("هذه الحركة أتعاب إشراف مستحقة تُدار من فاتورة الخامات التي دفعها العميل مباشرة، ولا تُحذف يدويًا من حسابات العملاء حتى لا تنفصل عن الفاتورة. احذف الفاتورة نفسها أو ألغِ اعتمادها من صفحة المشتريات.",
                    "أتعاب إشراف مستحقة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (transaction.PurchaseInvoiceId.HasValue)
            {
                MessageBox.Show("هذه المعاملة مرتبطة بفاتورة مشتريات ولا يمكن حذفها من هنا حتى لا تنفصل الفاتورة عن حساب العميل. احذف الفاتورة نفسها من صفحة المشتريات.",
                    "معاملة مرتبطة بفاتورة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var confirm = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف المعاملة «{transaction.Item}» بمبلغ {transaction.Amount:N2} ج.م بتاريخ {transaction.Date:yyyy-MM-dd}؟\nسيتم حذف حركة الخزينة المرتبطة بها أيضًا.", "تأكيد الحذف", yesText: "نعم، احذف");
            if (!confirm) return;

            IDbContextTransaction? transactionScope = null;
            try
            {
                transactionScope = await _context.Database.BeginTransactionAsync();
                // مرايا العميل فقط (وارد/مصروف) — RelatedAccountId مشترك مع مرايا أخرى
                var mirrors = await _context.TreasuryTransactions
                    .Where(t => t.RelatedAccountId == transaction.ID &&
                        (t.Type == TransactionType.Income || t.Type == TransactionType.Expense))
                    .ToListAsync();
                _context.TreasuryTransactions.RemoveRange(mirrors);
                _context.Transactions.Remove(transaction);
                await _context.SaveChangesAsync();
                await transactionScope.CommitAsync();

                if (ClientComboBox.SelectedItem is Client selectedClient)
                {
                    UpdateTransactionsDataGrid(selectedClient.ID);
                    CalculateBalances();
                }
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                MessageBox.Show("تم حذف المعاملة بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                transactionScope?.Rollback();
                ArabicError.Show(Window.GetWindow(this), "حذف الحركة", ex.InnerException ?? ex);
            }
        }

        private void AmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            // أرقام غربية/عربية وفاصلة آلاف وعلامة عشرية واحدة؛
            // القراءة الفعلية عبر MoneyTextParser عند الحفظ.
            string current = ((TextBox)sender).Text;
            bool hasDecimal = current.Contains('.') || current.Contains(',')
                || current.Contains('٫');
            e.Handled = !e.Text.All(c => char.IsDigit(c) || c == '٬'
                || ((c == '.' || c == ',' || c == '٫') && !hasDecimal));
        }

        private void UpdateClientDetails(Client client)
        {
            PlotNumberTextBlock.Text = client.PieceNumber ?? string.Empty;
            NeighborhoodTextBlock.Text = client.NeighborhoodNumber ?? string.Empty;
            AdjacentTextBlock.Text = client.DistrictNumber ?? string.Empty;
            CityTextBlock.Text = CityDisplay(client.CityAndGovernorate);
            PlotNumberLabel.Text = $"رقم القطعة: {client.PieceNumber ?? string.Empty}";
            NeighborhoodLabel.Text = $"المجاورة: {client.NeighborhoodNumber ?? string.Empty}";
            AdjacentLabel.Text = $"الحي: {client.DistrictNumber ?? string.Empty}";
            CityLabel.Text = $"المدينة: {CityDisplay(client.CityAndGovernorate)}";
        }

        private void UpdateTransactionsDataGrid(int clientId)
        {
            _allClientTransactions.Clear();
            _allClientTransactions.AddRange(
                LoadClientTransactions(_context, clientId));
            ApplyTransactionSearch();
        }

        // خانة بحث موحدة لسجل معاملات العميل (بند 11): فلترة فورية
        // بنفس مطابقة البحث الشامل (تطبيع عربي) وعدّاد «X نتيجة» وزر
        // مسح. عرض فقط: الأرصدة وكشف الحساب يُحسبان من كل الحركات
        // في قاعدة البيانات ولا يتأثران بالفلترة.
        private static readonly TransactionTypeArabicConverter TransactionTypeDisplay =
            new TransactionTypeArabicConverter();

        private static IEnumerable<string?> TransactionSearchFields(Transaction t) =>
            new[]
            {
                t.Item,
                t.Notes,
                t.PaymentCode,
                t.Amount.ToString("N2"),
                t.Date.ToString("dd/MM/yyyy"),
                t.Date.ToString("yyyy-MM-dd"),
                t.Date.ToString("yyyy/MM/dd"),
                TransactionTypeDisplay.Convert(t.Type, typeof(string), null,
                    CultureInfo.CurrentCulture) as string
            };

        private void ApplyTransactionSearch()
        {
            var filtered = _allClientTransactions
                .Where(t => GlobalSearchService.MatchesListQuery(
                    TransactionSearchFields(t), TransactionSearchBox?.Text))
                .ToList();
            _currentClientTransactions.Clear();
            foreach (var transaction in filtered)
                _currentClientTransactions.Add(transaction);
            if (TransactionSearchCountText != null)
                TransactionSearchCountText.Text = GlobalSearchService.ResultCountText(
                    filtered.Count, _allClientTransactions.Count);
        }

        private void TransactionSearchBox_TextChanged(object sender, TextChangedEventArgs e) =>
            ApplyTransactionSearch();

        private void ClearTransactionSearchButton_Click(object sender, RoutedEventArgs e)
        {
            TransactionSearchBox.Clear(); // يطلق TextChanged فيعيد السجل كاملًا
            TransactionSearchBox.Focus();
        }

        private void CalculateBalances()
        {
            if (ClientComboBox.SelectedItem is Client selectedClient)
            {
                decimal totalIncome = _context.Transactions
                                                .Where(t => t.ClientId == selectedClient.ID && t.Type == TransactionType.Income)
                                                .Sum(t => t.Amount);
                decimal officeExpense = _context.Transactions
                                                .Where(t => t.ClientId == selectedClient.ID && (t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase))
                                                .Sum(t => t.Amount);
                // أتعاب الإشراف المستحقة عن خامات دفعها العميل مباشرة:
                // تزيد المنصرف/المستحق على العميل بقيمة الأتعاب فقط —
                // قيمة الخامات نفسها لا تدخل وارد/منصرف الحساب إطلاقًا
                // (فاتورة حديد 100,000 بنسبة 10% تحرّك الرصيد 10,000 لا 100,000).
                // مرآة أتعاب أمر تغيير مكررة من جهازين تُحسب مرة
                // واحدة بالأقدم (دالة التصفية المشتركة — بند 7)
                decimal supervisionFees = FinancialSummaryService
                    .DeduplicateChangeOrderMirrors(_context.Transactions
                        .AsNoTracking()
                        .Where(t => t.ClientId == selectedClient.ID
                            && t.Type == TransactionType.SupervisionFeeAccrual)
                        .ToList())
                    .Sum(t => t.Amount);
                decimal totalExpense = officeExpense + supervisionFees;
                decimal remainingBalance = totalIncome - totalExpense;
                TotalIncome.Text = $"{totalIncome:N2}";
                TotalExpense.Text = $"{totalExpense:N2}";
                RemainingBalance.Text = $"{remainingBalance:N2}";
                ClientBalance.Text = $"{remainingBalance:N2}";
                if (supervisionFees != 0m)
                {
                    SupervisionFeesNote.Text =
                        $"المنصرف يشمل أتعاب إشراف مستحقة {supervisionFees:N2} ج.م عن خامات دفعها العميل مباشرة " +
                        $"(مصروفات/تكاليف مكتب {officeExpense:N2} ج.م) — قيمة الخامات نفسها خارج وارد/منصرف الحساب.";
                    SupervisionFeesNote.Visibility = Visibility.Visible;
                }
                else
                {
                    SupervisionFeesNote.Text = string.Empty;
                    SupervisionFeesNote.Visibility = Visibility.Collapsed;
                }
            }
        }

        // مسح حقول الإدخال بعد الحفظ مع إبقاء سياق الإدخال المتكرر
        // (النوع وطريقة الدفع والموظف والتاريخ)؛ المسح الكامل بلا
        // إبقاء يبقى متاحًا لغير ما بعد الحفظ.
        private void ClearInputFields(bool keepEntryContext = false)
        {
            if (!keepEntryContext)
            {
                TransactionTypeComboBox.SelectedIndex = -1;
                DatePicker.SelectedDate = DateTime.Today;
                IncomePaymentMethodComboBox.SelectedIndex = -1;
                ExpensePaymentMethodComboBox.SelectedIndex = -1;
                EmployeePettyCashComboBox.SelectedIndex = -1;
            }
            ItemTextBox.Clear();
            AmountTextBox.Clear();
            NotesTextBox.Clear();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            // مستضافًا يطلب مسار الرئيسية من Shell بدل فتح
            // HomePage موازية؛ بلا مشترك يبقى الكلاسيكي
            if (RequestRoute("home"))
                return;
            // تنقّل مركزي: تُفتح الرئيسية وتُقفل هذه النافذة، بلا نافذتين.
            WindowStateService.Navigate(Window.GetWindow(this), new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            bool result = SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد من أنك تريد الخروج؟", "تأكيد الخروج", yesText: "نعم، الخروج");
            if (result)
            {
                App.ShutdownApplication();
            }
        }

        // ================= كشف الحساب: لقطة واحدة لكل المخرجات =================
        // الطباعة وExcel وPDF وHTML وCSV وواتساب كلها من نفس اللقطة لحظة
        // الضغط: إعادة استعلام العميل وحركاته (AsNoTracking) مع فواتير
        // المشتريات وبنودها والمورد، لا من نصوص الشاشة ولا من قائمة قديمة.
        // الشاشة بلا فلاتر فترة/نوع/بحث على الحركات (البحث لاختيار العميل،
        // والنوع/التاريخ لحقول الإدخال)، فالكشف يشمل كل حركات العميل ويذكر
        // ذلك صراحة في ترويسة المستند.

        private ClientStatementSnapshot? LoadStatementSnapshot()
        {
            if (EnsureClientSelected() is not Client selected)
            {
                MessageBox.Show("يرجى اختيار العميل أولاً لإنشاء كشف الحساب.", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }

            var client = _context.Clients.AsNoTracking()
                .FirstOrDefault(c => c.ID == selected.ID);
            if (client == null)
            {
                MessageBox.Show("العميل المحدد لم يعد موجودًا في قاعدة البيانات. حدّث الشاشة وحاول مجددًا.",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }

            var transactions = _context.Transactions.AsNoTracking()
                .Where(t => t.ClientId == client.ID)
                .Include(t => t.PurchaseInvoice)
                    .ThenInclude(pi => pi!.Items)
                .Include(t => t.PurchaseInvoice)
                    .ThenInclude(pi => pi!.SupplierOrContractor)
                .OrderBy(t => t.Date).ThenBy(t => t.ID)
                .ToList();

            // فواتير الخامات التي دفعها العميل مباشرة (مسددة منه أو
            // مستحقة عليه للمورد) ببنودها وموردها — قسم مستقل في الكشف
            // خارج وارد/منصرف النقدي، وتشمل غير المعتمدة أيضًا حتى لا
            // تختفي فاتورة مسجلة من كشف العميل. عقد الإشراف ومشروع
            // الموقع يُحمَّلان برقميهما إلى قواميس أسماء في اللقطة.
            var clientDirectInvoices = _context.PurchaseInvoices.AsNoTracking()
                .Where(pi => pi.ClientId == client.ID
                             && pi.Payer != PurchaseInvoicePayer.Office)
                .Include(pi => pi.Items)
                .Include(pi => pi.SupplierOrContractor)
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID)
                .ToList();

            var contractIds = clientDirectInvoices
                .Select(pi => pi.SupervisionContractId)
                .Where(id => id.HasValue).Select(id => id!.Value)
                .Distinct().ToList();
            var contractNumbers = contractIds.Count == 0
                ? new Dictionary<int, string>()
                : _context.ProfessionalSupervisionContracts.AsNoTracking()
                    .Where(c => contractIds.Contains(c.ID))
                    .ToDictionary(c => c.ID, c => c.ContractNumber);

            var siteProjectIds = clientDirectInvoices
                .Select(pi => pi.SiteProjectId)
                .Where(id => id.HasValue).Select(id => id!.Value)
                .Distinct().ToList();
            var siteProjectNames = siteProjectIds.Count == 0
                ? new Dictionary<int, string>()
                : _context.SiteProjects.AsNoTracking()
                    .Where(sp => siteProjectIds.Contains(sp.Id))
                    .ToDictionary(sp => sp.Id,
                        sp => string.IsNullOrWhiteSpace(sp.ProjectCode)
                            ? sp.ProjectName
                            : $"{sp.ProjectCode} — {sp.ProjectName}");

            string? logoPath = CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null;
            return new ClientStatementSnapshot(client, transactions, DateTime.Now,
                CompanyInfoService.CompanyName, logoPath,
                clientDirectInvoices, contractNumbers, siteProjectNames);
        }

        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (_statementExportBusy) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;

            _statementExportBusy = true;
            try
            {
                // نافذة المعاينة/الطباعة الجديدة من نفس مستند الكشف:
                // معاينة كما ستخرج، طباعة مباشرة على طابعة مختارة،
                // وحفظ PDF/HTML/Excel من النافذة نفسها — بلا PDF مؤقت
                // ولا تطبيق مقترن ولا طباعة بصرية قاصّة للشبكة.
                var document = ClientStatementReportBuilder.Build(snapshot);
                ReportPrintHelper.ShowPrintWindow(document, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "فتح طباعة كشف الحساب", ex.InnerException ?? ex);
            }
            finally
            {
                _statementExportBusy = false;
            }
        }

        private void PrintReceiptButton_Click(object sender, RoutedEventArgs e)
        {
            if (TransactionsDataGrid.SelectedItem is not Transaction selected)
            {
                MessageBox.Show("حدّد حركة واردة من الجدول أولًا لطباعة إيصال استلامها.",
                    "إيصال استلام", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (selected.Type != TransactionType.Income)
            {
                MessageBox.Show("إيصال الاستلام للوارد من العميل فقط؛ الحركة المحددة ليست واردة.",
                    "إيصال استلام", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            PrintReceiptForTransaction(selected.ID);
        }

        /// <summary>
        /// إيصال استلام لحركة واردة من لقطة الكشف نفسها: المتبقي بعد
        /// الحركة هو الرصيد الجاري في دفتر الكشف حتى هذه الحركة
        /// (وارد − منصرف − تكلفة مشتريات − أتعاب إشراف مستحقة عن خامات
        /// دفعها العميل مباشرة، بترتيب التاريخ ثم الرقم).
        /// قراءة وطباعة فقط، بلا أي تغيير في الحسابات.
        /// </summary>
        private void PrintReceiptForTransaction(int transactionId)
        {
            if (_statementExportBusy) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;
            var tx = snapshot.Transactions.FirstOrDefault(t => t.ID == transactionId);
            if (tx == null || tx.Type != TransactionType.Income)
            {
                MessageBox.Show("الحركة المحددة لم تعد موجودة أو ليست واردة. حدّث الشاشة وحاول مجددًا.",
                    "إيصال استلام", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var keptMirrors = new HashSet<Transaction>(
                FinancialSummaryService.DeduplicateChangeOrderMirrors(
                    snapshot.Transactions));
            decimal remaining = 0;
            foreach (var t in snapshot.Transactions)
            {
                if (!keptMirrors.Contains(t))
                    continue; // مرآة مكررة: الأول يحكم الرصيد الجاري
                // نفس تعريف رصيد الكشف: الوارد يزيد، والمصروف/تكلفة
                // المشتريات/أتعاب الإشراف المستحقة تنقص (الأتعاب فقط،
                // لا قيمة خامات العميل المباشرة)، والأنواع الأخرى لا تؤثر.
                remaining += t.Type == TransactionType.Income ? t.Amount
                    : t.Type is TransactionType.Expense or TransactionType.CostOfPurchase
                        or TransactionType.SupervisionFeeAccrual
                        ? -t.Amount : 0m;
                if (t.ID == tx.ID) break;
            }

            var description = string.IsNullOrWhiteSpace(tx.Notes)
                ? tx.Item
                : $"{tx.Item} — {tx.Notes}";
            // حساب الإيصال هو حساب الخزينة الذي دخلته الدفعة
            // فعلًا: وارد بالعهدة يظهر «عهدة {اسم الموظف}» لا
            // «عهدة» مجردة — من مرآة الخزينة القائمة أولًا كما
            // قُيدت، وإلا من اسم الموظف المرتبط بالحركة.
            var mirror = _context.TreasuryTransactions.AsNoTracking()
                .Where(t => t.RelatedAccountId == tx.ID
                            && t.Type == TransactionType.Income)
                .OrderBy(t => t.Id)
                .FirstOrDefault();
            string? existingCustodyAccount =
                ClientCustodyPaymentLogic.ExistingCustodyAccount(mirror);
            string? custodyEmployeeName = null;
            if (existingCustodyAccount == null
                && ClientCustodyPaymentLogic.RequiresEmployee(tx.PaymentCode)
                && tx.EmployeeId.HasValue)
            {
                custodyEmployeeName = _context.Employees.AsNoTracking()
                    .Where(e => e.Id == tx.EmployeeId.Value)
                    .Select(e => e.Name)
                    .FirstOrDefault();
            }
            string receiptAccountName =
                existingCustodyAccount != null
                && ClientCustodyPaymentLogic.RequiresEmployee(tx.PaymentCode)
                    ? existingCustodyAccount
                    : ClientCustodyPaymentLogic.TreasuryAccountName(
                        tx.PaymentCode,
                        custodyEmployeeName,
                        existingCustodyAccount ?? mirror?.ToAccount);
            var settings = SettingsManager.CurrentSettings;
            var receiptData = new ReceiptData(
                ReceiptKind.ClientReceipt,
                snapshot.OfficeName,
                snapshot.LogoPath,
                $"REC-{tx.ID}",
                tx.Date,
                snapshot.Client.OwnerName,
                snapshot.Client.ClientCode,
                tx.Amount,
                tx.PaymentCode,
                receiptAccountName,
                description,
                tx.PurchaseInvoice == null ? null : $"فاتورة {tx.PurchaseInvoice.InvoiceNumber}",
                remaining,
                "المتبقي للعميل بعد الحركة",
                DateTime.Now,
                OfficeActivity: "مكتب استشارات هندسية",
                OfficeAddress: CleanSetting(settings?.CompanyAddress),
                OfficePhone: CleanSetting(settings?.CompanyPhone),
                OfficeEmail: CleanSetting(settings?.CompanyEmail),
                PartyPhone: snapshot.Client.PhoneNumber,
                Notes: tx.Notes);

            _statementExportBusy = true;
            try
            {
                // نافذة معاينة/طباعة الإيصال الجديدة: طباعة مباشرة على
                // طابعة مختارة بتصميم الإيصال المعتمد، أو حفظ PDF/HTML/Excel.
                ReceiptPrintHelper.ShowPrintWindow(receiptData, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إنشاء إيصال الاستلام", ex.InnerException ?? ex, "إيصال استلام");
            }
            finally { _statementExportBusy = false; }
        }

        private static string? CleanSetting(string? value)
            => string.IsNullOrWhiteSpace(value) || value == "Default Address" ? null : value.Trim();

        private async void ExportStatement_Click(object sender, RoutedEventArgs e)
        {
            if (_statementExportBusy) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;

            _statementExportBusy = true;
            try
            {
                var document = ClientStatementReportBuilder.Build(snapshot);
                var service = new ExportService();
                // اختيار صيغة موحد: Excel / HTML / PDF / CSV بنفس المحتوى
                await service.ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تصدير كشف الحساب", ex.InnerException ?? ex);
            }
            finally
            {
                _statementExportBusy = false;
            }
        }

        private void SendWhatsAppButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.AppProfile.IsTrial)
            {
                MessageBox.Show("واتساب معطل في النسخة التجريبية.",
                    "نسخة تجريبية", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            // إخراج كشف الحساب لواتساب/الحافظة تصدير فعلي للبيانات
            if (!PermissionService.RequireOrWarn(AppPermission.Export, Window.GetWindow(this)))
                return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;

            // الملخص من نفس لقطة الكشف وإجمالياته، لا من نصوص الشاشة.
            // يُنسخ في الحافظة دائمًا احتياطيًا — حتى عند رقم ناقص/
            // غير صالح — حتى يمكن لصقه يدويًا في أي محادثة.
            string message = ClientStatementReportBuilder.BuildWhatsAppMessage(snapshot);
            bool copied = TryCopyToClipboard(message);

            var phone = WhatsAppPhoneNormalizer.Normalize(snapshot.Client.PhoneNumber);
            if (!phone.IsValid)
            {
                MessageBox.Show(
                    phone.ErrorMessage +
                    (copied
                        ? "\n\nنُسخ نص كشف الحساب في الحافظة احتياطيًا؛ الصقه يدويًا في محادثة العميل إن أردت."
                        : "\n\nوتعذّر أيضًا نسخ نص الكشف في الحافظة؛ جرّب زر التصدير بدلًا من ذلك."),
                    "واتساب — رقم العميل",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // رابط wa.me الرسمي برقم دولي ونص مشفّر: يفتح المحادثة
            // والنص جاهز فيها، ولا يُرسل تلقائيًا — المستخدم يراجع
            // ويضغط إرسال بنفسه داخل واتساب.
            string whatsappUrl = WhatsAppPhoneNormalizer.BuildWaMeUrl(
                phone.InternationalDigits!, message);
            try
            {
                Process.Start(new ProcessStartInfo(whatsappUrl)
                    { UseShellExecute = true });
                MessageBox.Show(
                    "فُتحت محادثة واتساب العميل ونص كشف الحساب جاهز فيها — لم يُرسل شيء تلقائيًا؛ راجعه واضغط إرسال بنفسك." +
                    (copied
                        ? "\nونُسخ النص أيضًا في الحافظة احتياطيًا إن لم يظهر كاملًا في المحادثة."
                        : "\nتنبيه: تعذّر نسخ النص في الحافظة احتياطيًا."),
                    "واتساب — كشف الحساب",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Window.GetWindow(this),
                    ArabicError.Format("فتح رابط واتساب في المتصفح", ex) +
                    (copied
                        ? "\n\nنُسخ نص كشف الحساب في الحافظة؛ الصقه يدويًا في محادثة العميل."
                        : string.Empty),
                    "واتساب — كشف الحساب",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void StatementLinkButton_Click(object sender, RoutedEventArgs e)
        {
            if (_statementExportBusy) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Export, Window.GetWindow(this))) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;
            bool ok = SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                "سيُرفع كشف حساب العميل إلى Google Drive الخاص بك برابط عشوائي صالح 7 أيام.\n" +
                "من يصله الرابط يستطيع فتح الكشف حتى انتهاء الصلاحية أو إلغائه بزر «إلغاء روابط الكشف».\n" +
                "لن يُرسل شيء تلقائيًا — ستُفتح محادثة واتساب بالرسالة جاهزة وتراجعها بنفسك.\n\nمتابعة؟",
                "رابط كشف حساب آمن", yesText: "نعم، إنشاء الرابط");
            if (!ok) return;
            _statementExportBusy = true;
            try
            {
                var document = ClientStatementReportBuilder.Build(snapshot);
                string html = new HtmlReportWriter().BuildHtml(document);
                html = AppendProjectsSection(html, snapshot.Client.ID);
                var service = new ClientStatementLinkService();
                var link = await service.CreateLinkAsync(snapshot.Client.ID, html);
                string message = ClientStatementReportBuilder.BuildWhatsAppMessage(snapshot)
                    + "\n\nكشف الحساب كاملًا (رابط صالح حتى "
                    + link.ExpiresAtUtc.ToLocalTime().ToString("yyyy-MM-dd")
                    + "):\n" + link.Url;
                bool copied = TryCopyToClipboard(message);
                var phone = WhatsAppPhoneNormalizer.Normalize(snapshot.Client.PhoneNumber);
                if (phone.IsValid)
                {
                    Process.Start(new ProcessStartInfo(
                        WhatsAppPhoneNormalizer.BuildWaMeUrl(phone.InternationalDigits!, message))
                        { UseShellExecute = true });
                    MessageBox.Show(
                        "أُنشئ رابط الكشف وفُتحت محادثة واتساب بالرسالة جاهزة — لم يُرسل شيء تلقائيًا؛ راجع واضغط إرسال بنفسك."
                        + (copied ? "\nونُسخت الرسالة والرابط في الحافظة احتياطيًا." : ""),
                        "رابط كشف حساب آمن", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(
                        "أُنشئ رابط الكشف ونُسخت الرسالة والرابط في الحافظة؛ رقم العميل غير صالح لفتح واتساب تلقائيًا فالصقهما يدويًا.\n" + link.Url,
                        "رابط كشف حساب آمن", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إنشاء رابط الكشف", ex.InnerException ?? ex, "رابط كشف حساب آمن");
            }
            finally { _statementExportBusy = false; }
        }

        private async void RevokeStatementLinksButton_Click(object sender, RoutedEventArgs e)
        {
            if (_statementExportBusy) return;
            if (EnsureClientSelected() is not Client selected)
            {
                MessageBox.Show("يرجى اختيار العميل أولاً.", "إلغاء روابط الكشف",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _statementExportBusy = true;
            try
            {
                int count = await new ClientStatementLinkService()
                    .RevokeClientLinksAsync(selected.ID);
                MessageBox.Show(count == 0
                    ? "لا توجد روابط كشف فعالة لهذا العميل."
                    : $"أُلغي {count} رابط كشف وحُذفت ملفاتها من Google Drive نهائيًا.",
                    "إلغاء روابط الكشف", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إلغاء روابط الكشف", ex.InnerException ?? ex, "إلغاء روابط الكشف");
            }
            finally { _statementExportBusy = false; }
        }

        /// <summary>قسم العقود والمشاريع والمراحل يُلحق بصفحة الكشف إن وجدت.</summary>
        private string AppendProjectsSection(string html, int clientId)
        {
            var projects = _context.SiteProjects.AsNoTracking()
                .Where(sp => sp.ClientId == clientId).ToList();
            if (projects.Count == 0) return html;
            var sb = new System.Text.StringBuilder();
            sb.Append("<section dir='rtl'><h2>المشاريع والمراحل</h2>");
            foreach (var project in projects)
            {
                sb.Append("<h3>").Append(System.Net.WebUtility.HtmlEncode(
                    $"{project.ProjectCode} — {project.ProjectName}")).Append("</h3><ul>");
                var stages = _context.SiteProjectStages.AsNoTracking()
                    .Where(st => st.ProjectId == project.Id)
                    .OrderBy(st => st.SortOrder).ToList();
                foreach (var stage in stages)
                    sb.Append("<li>").Append(System.Net.WebUtility.HtmlEncode(
                        $"{stage.StageName}: {stage.Status} ({stage.ProgressPercentage:0}%)"))
                      .Append("</li>");
                sb.Append("</ul>");
            }
            sb.Append("</section>");
            int bodyEnd = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            return bodyEnd >= 0 ? html.Insert(bodyEnd, sb.ToString()) : html + sb;
        }

        private static bool TryCopyToClipboard(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch
            {
                // الحافظة قد تكون مشغولة ببرنامج آخر لحظيًا؛ النسخ
                // احتياطي فلا يُسقط فتح المحادثة ولا يُخفى فشله.
                return false;
            }
        }

        public void RefreshCompanyInfo()
        {
            // تحديث اسم الشركة في عنوان النافذة فوراً عند تحديث الإعدادات
            UpdateCompanyInfoInTitle();
        }
    }

    /// <summary>
    /// لقطة كشف حساب عميل لحظة الضغط: العميل وحركاته مع فواتير المشتريات
    /// وبنودها والمورد. كل المخرجات (طباعة/Excel/PDF/HTML/CSV/واتساب)
    /// تُبنى منها وحدها حتى لا تختلف الأرقام بين صيغة وأخرى.
    /// </summary>
    internal sealed class ClientStatementSnapshot
    {
        public ClientStatementSnapshot(Client client, IReadOnlyList<Transaction> transactions,
            DateTime issuedAt, string officeName, string? logoPath = null,
            IReadOnlyList<PurchaseInvoice>? clientDirectInvoices = null,
            IReadOnlyDictionary<int, string>? supervisionContractNumbers = null,
            IReadOnlyDictionary<int, string>? siteProjectNames = null)
        {
            Client = client;
            Transactions = transactions;
            IssuedAt = issuedAt;
            OfficeName = officeName;
            LogoPath = logoPath;
            ClientDirectInvoices = clientDirectInvoices ?? Array.Empty<PurchaseInvoice>();
            SupervisionContractNumbers = supervisionContractNumbers
                ?? new Dictionary<int, string>();
            SiteProjectNames = siteProjectNames ?? new Dictionary<int, string>();
        }

        public Client Client { get; }
        public IReadOnlyList<Transaction> Transactions { get; }
        public DateTime IssuedAt { get; }
        public string OfficeName { get; }
        public string? LogoPath { get; }

        /// <summary>
        /// فواتير خامات دفعها العميل مباشرة (Payer غير Office) ببنودها
        /// وموردها، شاملة غير المعتمدة. قيمتها خارج وارد/منصرف النقدي؛
        /// المستحق على العميل منها هو أتعاب الإشراف فقط، وتظهر كحركة
        /// SupervisionFeeAccrual مرتبطة بالفاتورة ضمن Transactions.
        /// </summary>
        public IReadOnlyList<PurchaseInvoice> ClientDirectInvoices { get; }

        /// <summary>رقم عقد الإشراف برقمه (SupervisionContractId) إن وُجد.</summary>
        public IReadOnlyDictionary<int, string> SupervisionContractNumbers { get; }

        /// <summary>اسم مشروع الموقع برقمه (SiteProjectId) إن وُجد.</summary>
        public IReadOnlyDictionary<int, string> SiteProjectNames { get; }
    }

    /// <summary>
    /// بناء مستند كشف حساب العميل (ReportDocument) ورسالة واتساب من لقطة
    /// واحدة، بلا أي اعتماد على الواجهة حتى يُختبر ببيانات اصطناعية.
    /// تعريف الرصيد: الوارد − (مصروفات/تكاليف المكتب + أتعاب الإشراف
    /// المستحقة عن خامات دفعها العميل مباشرة)، والمبالغ المعتمدة مبالغ
    /// الحركات المسجلة بالحساب؛ قيمة خامات العميل المباشرة نفسها خارج
    /// وارد/منصرف النقدي وتظهر في قسم مستقل ببنودها وحالتها وأتعابها.
    /// بنود الفواتير تفصيلية مع سطر تسوية صريح عند أي فرق.
    /// </summary>
    internal static class ClientStatementReportBuilder
    {
        private const decimal Tolerance = 0.005m;

        /// <summary>
        /// إجماليات الكشف مفصلة: وارد، مصروفات/تكاليف مكتب، أتعاب إشراف
        /// مستحقة (مرايا SupervisionFeeAccrual فقط — لا قيمة خامات
        /// العميل المباشرة)، ومتبقٍ = وارد − مصروفات − أتعاب.
        /// </summary>
        public static (decimal Income, decimal Expense, decimal SupervisionFees,
            decimal Remaining) Totals(ClientStatementSnapshot snapshot)
        {
            decimal income = snapshot.Transactions
                .Where(t => t.Type == TransactionType.Income).Sum(t => t.Amount);
            decimal expense = snapshot.Transactions
                .Where(t => t.Type == TransactionType.Expense
                         || t.Type == TransactionType.CostOfPurchase)
                .Sum(t => t.Amount);
            decimal supervisionFees = FinancialSummaryService
                .DeduplicateChangeOrderMirrors(snapshot.Transactions)
                .Where(t => t.Type == TransactionType.SupervisionFeeAccrual)
                .Sum(t => t.Amount);
            return (income, expense, supervisionFees,
                income - expense - supervisionFees);
        }

        private static List<Transaction> Sorted(ClientStatementSnapshot snapshot)
            => snapshot.Transactions.OrderBy(t => t.Date).ThenBy(t => t.ID).ToList();

        // مصروفات/تكاليف المكتب وحدها (بلا أتعاب الإشراف المستحقة)
        private static bool IsExpense(Transaction t)
            => t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase;

        // مرآة أتعاب الإشراف المستحقة عن فاتورة خامات دفعها العميل مباشرة
        private static bool IsSupervisionFee(Transaction t)
            => t.Type == TransactionType.SupervisionFeeAccrual;

        // كل ما ينقص رصيد العميل: مصروفات/تكاليف مكتب + أتعاب مستحقة
        private static bool IsOutflow(Transaction t)
            => IsExpense(t) || IsSupervisionFee(t);

        internal static string TypeLabel(TransactionType type) => type switch
        {
            TransactionType.Income => "وارد",
            TransactionType.Expense => "مصروف",
            TransactionType.CostOfPurchase => "تكلفة مشتريات",
            TransactionType.TreasuryTransfer => "تحويل خزينة",
            TransactionType.PettyCash => "عهدة",
            TransactionType.Deposit => "إيداع",
            TransactionType.Withdrawal => "سحب",
            TransactionType.Transfer => "تحويل",
            TransactionType.IssueCommitment => "التزام",
            TransactionType.PaySupplier => "دفع مورد",
            TransactionType.CustomerPayment => "دفعة عميل",
            TransactionType.OfficeExpense => "مصروف مكتب",
            TransactionType.SupervisionFeeAccrual => "أتعاب إشراف مستحقة",
            _ => "أخرى"
        };

        private static string Money(decimal value)
            => value.ToString("#,##0.00", CultureInfo.InvariantCulture);

        private static string JoinNotes(params string?[] notes)
            => string.Join(" — ", notes.Where(n => !string.IsNullOrWhiteSpace(n))
                                       .Select(n => n!.Trim())
                                       .Distinct());

        private static string PlotText(Client client)
            => string.Join(" — ", new[]
            {
                string.IsNullOrWhiteSpace(client.PieceNumber) ? null : $"قطعة {client.PieceNumber}",
                string.IsNullOrWhiteSpace(client.DistrictNumber) ? null : $"حي {client.DistrictNumber}",
                string.IsNullOrWhiteSpace(client.NeighborhoodNumber) ? null : $"مجاورة {client.NeighborhoodNumber}",
                AccountsContent.CityDisplay(client.CityAndGovernorate) == "غير محددة"
                    ? null : AccountsContent.CityDisplay(client.CityAndGovernorate)
            }.Where(s => s != null));

        private static string PeriodText(List<Transaction> transactions)
            => PeriodText(transactions, null);

        // الفترة تشمل تواريخ فواتير العميل المباشرة أيضًا: فاتورة غير
        // معتمدة بلا حركة أتعاب بعد يجب ألا تقع خارج فترة كشف يعرضها.
        private static string PeriodText(List<Transaction> transactions,
            List<ClientDirectInvoiceView>? clientDirect)
        {
            var dates = transactions.Select(t => t.Date)
                .Concat((clientDirect ?? new List<ClientDirectInvoiceView>())
                    .Select(v => v.Invoice.InvoiceDate))
                .ToList();
            return dates.Count == 0
                ? "كل الحركات (لا حركات مسجلة)"
                : $"كل الحركات من {dates.Min():yyyy-MM-dd} إلى {dates.Max():yyyy-MM-dd}";
        }

        // فواتير مشتريات المكتب المرتبطة بحركات العميل، بترتيب أول حركة
        // مرتبطة. فواتير العميل المباشرة مستثناة: لها قسمها المستقل،
        // ومرآة أتعابها ليست «مبلغًا معتمدًا» من قيمة الفاتورة.
        private static List<(PurchaseInvoice Invoice, List<Transaction> Linked)> Invoices(
            List<Transaction> transactions)
            => transactions.Where(t => t.PurchaseInvoice != null
                                       && t.PurchaseInvoice.Payer == PurchaseInvoicePayer.Office)
                .GroupBy(t => t.PurchaseInvoice!.ID)
                .Select(g => (Invoice: g.First().PurchaseInvoice!, Linked: g.ToList()))
                .ToList();

        // ---------- فواتير خامات دفعها العميل مباشرة ----------
        // القيمة نفسها خارج وارد/منصرف النقدي وخارج الخزينة؛ المستحق
        // على العميل هو أتعاب الإشراف فقط، وتُقرأ من مرآتها المرتبطة
        // بالفاتورة (SupervisionFeeAccrual) لا تُعاد حسابها هنا حتى
        // يطابق القسمُ الملخصَ ودفترَ الحركات دائمًا.

        private sealed record ClientDirectInvoiceView(
            PurchaseInvoice Invoice, decimal AccruedFees, string Status);

        private static string ClientDirectStatus(PurchaseInvoice invoice)
            => !invoice.IsApproved
                ? "غير معتمدة — لا أتعاب مستحقة بعد"
                : invoice.Payer == PurchaseInvoicePayer.ClientDirectPaid
                    ? "مسددة من العميل للمورد مباشرة"
                    : "مستحقة على العميل للمورد";

        private static decimal AppliedFeePercentage(PurchaseInvoice invoice)
            => invoice.AppliedFeePercentage is decimal percentage ? percentage : 0m;

        // الأتعاب المتوقعة عند الاعتماد (للعرض فقط عند غياب مرآة مستحقة)
        private static decimal ExpectedFees(PurchaseInvoice invoice)
            => Math.Round(invoice.TotalAmount * AppliedFeePercentage(invoice) / 100m, 2);

        private static List<ClientDirectInvoiceView> ClientDirectInvoices(
            ClientStatementSnapshot snapshot, List<Transaction> transactions)
        {
            // مصدرا الفواتير: قائمة اللقطة المحمّلة من القاعدة (تشمل غير
            // المعتمدة بلا مرآة)، وأي فاتورة عميل مباشرة مرتبطة بحركة
            // أتعاب في الدفتر ولم تصل في القائمة — حتى لا يظهر مستحق
            // في الملخص بلا فاتورة تفسره في القسم المستقل.
            var byId = new Dictionary<int, PurchaseInvoice>();
            foreach (var invoice in snapshot.ClientDirectInvoices)
                byId[invoice.ID] = invoice;
            foreach (var t in transactions)
            {
                if (t.PurchaseInvoice != null
                    && t.PurchaseInvoice.Payer != PurchaseInvoicePayer.Office)
                    byId.TryAdd(t.PurchaseInvoice.ID, t.PurchaseInvoice);
            }

            return byId.Values
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID)
                .Select(pi => new ClientDirectInvoiceView(
                    pi,
                    transactions
                        .Where(t => IsSupervisionFee(t)
                                    && (t.PurchaseInvoiceId == pi.ID
                                        || t.PurchaseInvoice?.ID == pi.ID))
                        .Sum(t => t.Amount),
                    ClientDirectStatus(pi)))
                .ToList();
        }

        private static (decimal Costs, decimal Fees, decimal ClientBorne)
            ClientDirectTotals(List<ClientDirectInvoiceView> views)
        {
            decimal costs = views.Sum(v => v.Invoice.TotalAmount);
            decimal fees = views.Sum(v => v.AccruedFees);
            return (costs, fees, costs + fees);
        }

        private static string PercentageText(decimal percentage)
            => percentage.ToString("0.##", CultureInfo.InvariantCulture) + "%";

        public static ReportDocument Build(ClientStatementSnapshot snapshot)
        {
            var client = snapshot.Client;
            var transactions = Sorted(snapshot);
            var (income, expense, supervisionFees, remaining) = Totals(snapshot);
            var invoices = Invoices(transactions);
            var clientDirect = ClientDirectInvoices(snapshot, transactions);
            var (directCosts, directFees, directBorne) = ClientDirectTotals(clientDirect);
            int incomeCount = transactions.Count(t => t.Type == TransactionType.Income);
            int expenseCount = transactions.Count(IsExpense);
            int feeCount = transactions.Count(IsSupervisionFee);
            int otherCount = transactions.Count - incomeCount - expenseCount - feeCount;
            int costWithoutInvoice = transactions.Count(t =>
                t.Type == TransactionType.CostOfPurchase && t.PurchaseInvoice == null);

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = snapshot.OfficeName,
                    LogoPath = snapshot.LogoPath,
                    ReportType = "كشف_حساب_عميل",
                    Title = "كشف حساب عميل",
                    EntityName = client.OwnerName,
                    EntityCode = string.IsNullOrWhiteSpace(client.ClientCode)
                        ? null : client.ClientCode,
                    PeriodText = PeriodText(transactions, clientDirect),
                    AppliedFilters = new List<string>
                    {
                        "الفلاتر المطبقة: لا فلاتر فترة/نوع/بحث على الحركات في شاشة حسابات العملاء — الكشف يشمل كل حركات العميل",
                        $"عدد صفوف دفتر الحركات: {transactions.Count} (وارد {incomeCount}، منصرف مكتب {expenseCount}" +
                            (feeCount > 0 ? $"، أتعاب إشراف مستحقة {feeCount}" : string.Empty) +
                            (otherCount > 0 ? $"، أنواع أخرى {otherCount}" : string.Empty) + ")",
                        $"عدد فواتير مشتريات المكتب المفصلة البنود: {invoices.Count}" +
                            (clientDirect.Count > 0
                                ? $"، وفواتير خامات دفعها العميل مباشرة: {clientDirect.Count} (قيمتها خارج وارد/منصرف النقدي)"
                                : string.Empty)
                    },
                    IssuedAt = snapshot.IssuedAt
                }
            };

            // ---------- الملخص ----------
            var summary = new SummarySection
            {
                Title = "ملخص الحساب",
                SheetName = "ملخص الحساب",
                Metrics = new List<SummaryMetric>
                {
                    new("إجمالي الواردات", ReportValue.FromMoney(income), SummaryEmphasis.Income),
                    new("إجمالي مصروفات/تكاليف المكتب (مصروفات + تكلفة مشتريات)",
                        ReportValue.FromMoney(expense), SummaryEmphasis.Expense),
                    new("أتعاب إشراف مستحقة (عن خامات دفعها العميل مباشرة)",
                        ReportValue.FromMoney(supervisionFees), SummaryEmphasis.Expense),
                    new("الرصيد المتبقي (وارد − مصروفات مكتب − أتعاب مستحقة)",
                        ReportValue.FromMoney(remaining), SummaryEmphasis.Total),
                    new("عدد الحركات", ReportValue.FromNumber(transactions.Count)),
                    new("عدد فواتير مشتريات المكتب المفصلة", ReportValue.FromNumber(invoices.Count))
                }
            };
            if (clientDirect.Count > 0)
            {
                // خارج وارد/منصرف النقدي: للعلم والتحمل الكلي فقط،
                // والمستحق داخل الرصيد هو الأتعاب وحدها أعلاه.
                summary.Metrics.Add(new SummaryMetric(
                    "تكاليف دفعها العميل مباشرة (خارج وارد/منصرف النقدي)",
                    ReportValue.FromMoney(directCosts)));
                summary.Metrics.Add(new SummaryMetric(
                    "إجمالي ما تحمله العميل عنها (التكاليف + الأتعاب المستحقة)",
                    ReportValue.FromMoney(directBorne)));
            }
            string plot = PlotText(client);
            if (plot.Length > 0)
                summary.Metrics.Add(new SummaryMetric("بيانات القطعة", ReportValue.FromText(plot)));
            document.Sections.Add(summary);

            // ---------- دفتر الحركات الزمني برصيد جارٍ ----------
            var ledger = new TableSection
            {
                Title = "دفتر الحركات",
                SheetName = "دفتر الحركات",
                EmptyText = "لا توجد حركات مسجلة لهذا العميل حتى تاريخ الإصدار.",
                Columns = new List<ReportColumn>
                {
                    new("seq", "م", ReportValueKind.Number, 7, ReportAlignment.Center),
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("type", "النوع", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("item", "البيان", ReportValueKind.Text, 34),
                    new("invoice", "رقم الفاتورة", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("payment", "طريقة/كود الدفع", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("income", "وارد", ReportValueKind.Money, 17, ReportAlignment.Center, isSummable: true),
                    new("expense", "منصرف", ReportValueKind.Money, 17, ReportAlignment.Center, isSummable: true),
                    new("balance", "الرصيد الجاري", ReportValueKind.Money, 18, ReportAlignment.Center),
                    new("notes", "ملاحظات", ReportValueKind.Text, 36)
                }
            };

            var keptMirrors = new HashSet<Transaction>(
                FinancialSummaryService.DeduplicateChangeOrderMirrors(
                    transactions));
            decimal running = 0m;
            int seq = 0;
            foreach (var t in transactions)
            {
                seq++;
                bool isIncome = t.Type == TransactionType.Income;
                bool isFee = IsSupervisionFee(t);
                bool isDuplicateMirror = isFee && !keptMirrors.Contains(t);
                bool isOutflow = IsOutflow(t) && !isDuplicateMirror;
                if (isIncome) running += t.Amount;
                else if (isOutflow) running -= t.Amount;
                // الأنواع الأخرى تظهر في الدفتر ولا تدخل تعريف رصيد العميل.
                // مرآة الأتعاب في عمود المنصرف بقيمة الأتعاب فقط، وبيانها
                // وربطها بالفاتورة يميزانها عن منصرف المكتب النقدي.

                string item = isFee
                    ? (string.IsNullOrWhiteSpace(t.Item)
                        ? "أتعاب إشراف مستحقة عن خامات دفعها العميل مباشرة" : t.Item)
                    : !string.IsNullOrWhiteSpace(t.Item) ? t.Item : (t.Notes ?? string.Empty);
                string notes = JoinNotes(
                    string.IsNullOrWhiteSpace(t.Item) ? null : t.Notes,
                    t.PurchaseInvoice?.SupplierOrContractor?.Name is { Length: > 0 } supplier
                        ? $"المورد: {supplier}" : null,
                    isFee && t.PurchaseInvoice != null
                        ? $"أتعاب {PercentageText(AppliedFeePercentage(t.PurchaseInvoice))} " +
                          $"من قيمة فاتورة {Money(t.PurchaseInvoice.TotalAmount)} ج.م دفعها العميل " +
                          "مباشرة — قيمة الخامات خارج وارد/منصرف النقدي، والمستحق هو الأتعاب فقط"
                        : null,
                    isFee && t.PurchaseInvoice == null
                        ? "أتعاب إشراف مستحقة بلا فاتورة مرتبطة في اللقطة" : null,
                    t.Type == TransactionType.CostOfPurchase && t.PurchaseInvoice == null
                        ? "تكلفة مشتريات بلا فاتورة مرتبطة" : null,
                    isDuplicateMirror
                        ? "تأكيد أتعاب مكرر لأمر التغيير نفسه من جهازين — الأول زمنيًا يحكم، وهذا الصف لا يُحسب في الرصيد"
                        : !isIncome && !isOutflow
                        ? "نوع غير داخل في تعريف رصيد العميل (وارد/منصرف) — لم يؤثر في الرصيد الجاري" : null);

                ledger.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(seq),
                    ReportValue.FromDate(t.Date),
                    ReportValue.FromText(TypeLabel(t.Type)),
                    ReportValue.FromText(item),
                    ReportValue.FromText(t.PurchaseInvoice?.InvoiceNumber),
                    ReportValue.FromText(isFee
                        ? "مستحقة على العميل"
                        : !string.IsNullOrWhiteSpace(t.PaymentCode)
                            ? t.PaymentCode
                            : t.PurchaseInvoice != null ? "فاتورة مشتريات" : null),
                    isIncome ? ReportValue.FromMoney(t.Amount) : ReportValue.Empty,
                    isOutflow ? ReportValue.FromMoney(t.Amount) : ReportValue.Empty,
                    ReportValue.FromMoney(running),
                    ReportValue.FromText(notes)));
            }

            if (transactions.Count > 0)
            {
                // خليتا وارد/منصرف فارغتان: Excel يبني SUM حية وباقي الصيغ
                // تعرض مجموع صفوف البيانات نفسه
                ledger.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromMoney(remaining),
                    ReportValue.FromText(
                        "الرصيد المتبقي = الوارد − مصروفات/تكاليف المكتب − أتعاب الإشراف المستحقة" +
                        (feeCount > 0
                            ? $" (عمود المنصرف يشمل الأتعاب المستحقة {Money(supervisionFees)} ج.م؛ " +
                              "قيمة خامات العميل المباشرة ليست فيه)"
                            : string.Empty))));
            }
            document.Sections.Add(ledger);

            // ---------- قسم لكل فاتورة مشتريات مكتب ببنودها ----------
            foreach (var (invoice, linked) in invoices)
                document.Sections.Add(BuildInvoiceSection(invoice, linked));

            // ---------- تكاليف دفعها العميل مباشرة (قسم مستقل) ----------
            if (clientDirect.Count > 0)
                document.Sections.Add(BuildClientDirectSection(snapshot, clientDirect));

            // ---------- ملاحظات ----------
            var notesSection = new TextSection
            {
                Title = "ملاحظات",
                SheetName = "ملخص الحساب",
                Paragraphs = new List<string>
                {
                    "الرصيد المتبقي = إجمالي الواردات − مصروفات/تكاليف المكتب − أتعاب الإشراف المستحقة. " +
                    "المبالغ المعتمدة في الإجماليات هي مبالغ الحركات المسجلة بالحساب؛ " +
                    "بنود الفواتير تفصيلية، ويظهر سطر تسوية صريح إن اختلف مجموع بنود " +
                    "فاتورة عن إجماليها أو عن المبلغ المعتمد بالحساب."
                }
            };
            if (otherCount > 0)
                notesSection.Paragraphs.Add(
                    $"تنبيه: توجد {otherCount} حركة بأنواع أخرى (غير وارد/منصرف) معروضة في " +
                    "دفتر الحركات دون أن تدخل في إجماليات الوارد/المنصرف أو الرصيد.");
            if (clientDirect.Count > 0)
                notesSection.Paragraphs.Add(
                    $"تكاليف دفعها العميل مباشرة بإجمالي {Money(directCosts)} ج.م معروضة في قسمها " +
                    "المستقل خارج وارد/منصرف النقدي؛ لم تدخل قيمتها في الرصيد، والمستحق على " +
                    $"العميل منها هو أتعاب الإشراف فقط ({Money(directFees)} ج.م)، فيكون إجمالي " +
                    $"ما تحمله عنها {Money(directBorne)} ج.م.");
            if (Math.Abs(directFees - supervisionFees) > Tolerance)
                notesSection.Paragraphs.Add(
                    $"تنبيه: أتعاب الإشراف المستحقة في الملخص {Money(supervisionFees)} ج.م بينما " +
                    $"المرتبطة بفواتير العميل المباشرة المعروضة {Money(directFees)} ج.م؛ الفرق " +
                    "حركة أتعاب بلا فاتورة عميل مباشرة مقابلة في اللقطة — راجع ربط الفواتير.");
            if (costWithoutInvoice > 0)
                notesSection.Paragraphs.Add(
                    $"تنبيه: توجد {costWithoutInvoice} حركة تكلفة مشتريات بلا فاتورة مرتبطة؛ " +
                    "مبلغها داخل في المنصرف بلا بنود مفصلة.");
            document.Sections.Add(notesSection);

            return document;
        }

        private static List<ReportColumn> InvoiceItemColumns() => new()
        {
            new("seq", "م", ReportValueKind.Number, 7, ReportAlignment.Center),
            new("general", "البند العام", ReportValueKind.Text, 22),
            new("item", "الصنف/الوصف", ReportValueKind.Text, 34),
            new("unit", "الوحدة", ReportValueKind.Text, 12, ReportAlignment.Center),
            new("qty", "الكمية", ReportValueKind.Quantity, 13, ReportAlignment.Center),
            new("price", "سعر الوحدة", ReportValueKind.Money, 16, ReportAlignment.Center),
            new("total", "إجمالي البند", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
            new("notes", "ملاحظات", ReportValueKind.Text, 34)
        };

        // صفوف بنود فاتورة؛ يعيد مجموع البنود المحسوب للتسوية
        private static decimal AddInvoiceItemRows(
            TableSection table, List<PurchaseInvoiceItem> items)
        {
            decimal itemsSum = 0m;
            int seq = 0;
            foreach (var item in items)
            {
                seq++;
                // إجمالي البند: الكمية × السعر إن وُجدا، وإلا الإجمالي المسجل
                decimal? lineTotal = null;
                if (item.Quantity.HasValue && item.UnitPrice.HasValue)
                    lineTotal = item.Quantity.Value * item.UnitPrice.Value;
                else if (item.LineTotal != 0m)
                    lineTotal = item.LineTotal;
                if (lineTotal.HasValue) itemsSum += lineTotal.Value;

                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(seq),
                    ReportValue.FromText(item.GeneralItem),
                    ReportValue.FromText(item.ItemDescription),
                    ReportValue.FromText(item.Unit),
                    item.Quantity.HasValue
                        ? ReportValue.FromQuantity(item.Quantity.Value) : ReportValue.Empty,
                    item.UnitPrice.HasValue
                        ? ReportValue.FromMoney(item.UnitPrice.Value) : ReportValue.Empty,
                    lineTotal.HasValue
                        ? ReportValue.FromMoney(lineTotal.Value) : ReportValue.Empty,
                    ReportValue.FromText(item.Notes)));
            }
            return itemsSum;
        }

        /// <summary>
        /// قسم مستقل «تكاليف دفعها العميل مباشرة» خارج وارد/منصرف
        /// النقدي: كل فاتورة ببنودها وحالتها وقيمتها ونسبتها وأتعابها
        /// المستحقة، ثم إجمالي التكاليف والأتعاب وإجمالي تحمل العميل.
        /// </summary>
        private static GroupSection BuildClientDirectSection(
            ClientStatementSnapshot snapshot, List<ClientDirectInvoiceView> views)
        {
            var (costs, fees, borne) = ClientDirectTotals(views);
            var group = new GroupSection
            {
                Title = "تكاليف دفعها العميل مباشرة",
                SheetName = "تكاليف دفعها العميل",
                Subtitle =
                    "خامات سددها العميل للمورد مباشرة أو ما زالت مستحقة عليه له؛ " +
                    "قيمتها خارج وارد/منصرف النقدي وخارج الخزينة، والمستحق على " +
                    "العميل في حسابه هو أتعاب الإشراف فقط."
            };

            foreach (var view in views)
                group.Children.Add(BuildClientDirectInvoiceSection(snapshot, view));

            var totalsTable = new TableSection
            {
                Title = "إجماليات تكاليف دفعها العميل مباشرة",
                // ورقة Excel مستقلة: أعمدته الثلاثة على ورقة البنود ذات
                // الأعمدة الثمانية كانت ستشوّه عروض أعمدتها
                SheetName = "إجماليات تكاليف العميل",
                EmptyText = "لا توجد فواتير خامات دفعها العميل مباشرة.",
                Columns = new List<ReportColumn>
                {
                    new("label", "البيان", ReportValueKind.Text, 52),
                    new("amount", "المبلغ", ReportValueKind.Money, 20, ReportAlignment.Center),
                    new("notes", "ملاحظات", ReportValueKind.Text, 52)
                }
            };
            totalsTable.Rows.Add(ReportRow.Data(
                ReportValue.FromText("إجمالي تكاليف الخامات التي دفعها/يتحملها العميل مباشرة"),
                ReportValue.FromMoney(costs),
                ReportValue.FromText("خارج وارد/منصرف النقدي — لم تدخل في رصيد الحساب")));
            totalsTable.Rows.Add(ReportRow.Data(
                ReportValue.FromText("إجمالي أتعاب الإشراف المستحقة عنها"),
                ReportValue.FromMoney(fees),
                ReportValue.FromText("داخلة في منصرف الحساب ومخصومة من الرصيد المتبقي")));
            totalsTable.Rows.Add(ReportRow.Total(
                ReportValue.FromText("إجمالي ما تحمله العميل (التكاليف + الأتعاب المستحقة)"),
                ReportValue.FromMoney(borne),
                ReportValue.FromText("للبيان الكلي؛ المستحق للمكتب منها هو الأتعاب فقط")));
            group.Children.Add(totalsTable);
            return group;
        }

        private static GroupSection BuildClientDirectInvoiceSection(
            ClientStatementSnapshot snapshot, ClientDirectInvoiceView view)
        {
            var invoice = view.Invoice;
            var items = (invoice.Items ?? new List<PurchaseInvoiceItem>())
                .OrderBy(i => i.ID).ToList();
            string? supplier = invoice.SupplierOrContractor?.Name;
            decimal percentage = AppliedFeePercentage(invoice);
            decimal expected = ExpectedFees(invoice);
            string? contractText = invoice.SupervisionContractId is int contractId
                ? snapshot.SupervisionContractNumbers.TryGetValue(contractId, out var number)
                    && !string.IsNullOrWhiteSpace(number)
                    ? $"عقد إشراف رقم {number}" : $"عقد إشراف #{contractId}"
                : null;
            string? siteText = invoice.SiteProjectId is int siteId
                ? snapshot.SiteProjectNames.TryGetValue(siteId, out var siteName)
                    && !string.IsNullOrWhiteSpace(siteName)
                    ? $"مشروع الموقع: {siteName}" : $"مشروع موقع #{siteId}"
                : null;
            string? approvedText = invoice.IsApproved
                ? invoice.ApprovedAt is DateTime approvedAt
                    ? $"اعتمدت بتاريخ {approvedAt:yyyy-MM-dd}" : "معتمدة"
                : null;

            var group = new GroupSection
            {
                Title = $"فاتورة خامات رقم {invoice.InvoiceNumber}" +
                    (string.IsNullOrWhiteSpace(supplier) ? string.Empty : $" — {supplier}"),
                SheetName = "تكاليف دفعها العميل",
                Subtitle = JoinNotes(
                    $"الحالة: {view.Status}",
                    $"تاريخ الفاتورة: {invoice.InvoiceDate:yyyy-MM-dd}",
                    $"قيمة الفاتورة: {Money(invoice.TotalAmount)} ج.م (خارج وارد/منصرف النقدي)",
                    $"نسبة أتعاب الإشراف: {PercentageText(percentage)}",
                    invoice.IsApproved
                        ? $"أتعاب إشراف مستحقة: {Money(view.AccruedFees)} ج.م"
                        : $"أتعاب متوقعة عند الاعتماد: {Money(expected)} ج.م (غير مستحقة بعد)",
                    approvedText,
                    contractText,
                    siteText,
                    invoice.Notes)
            };

            var table = new TableSection
            {
                Title = $"بنود فاتورة خامات رقم {invoice.InvoiceNumber}",
                EmptyText =
                    $"لا توجد بنود مسجلة لهذه الفاتورة. قيمتها {Money(invoice.TotalAmount)} ج.م، " +
                    $"وحالتها: {view.Status}، ونسبة الأتعاب {PercentageText(percentage)}، " +
                    $"والأتعاب المستحقة {Money(view.AccruedFees)} ج.م." +
                    (string.IsNullOrWhiteSpace(invoice.Notes)
                        ? string.Empty : $" ملاحظات الفاتورة: {invoice.Notes}"),
                Columns = InvoiceItemColumns()
            };

            decimal itemsSum = AddInvoiceItemRows(table, items);
            if (items.Count > 0)
            {
                table.Rows.Add(ReportRow.Subtotal(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("مجموع بنود الفاتورة"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));
                if (Math.Abs(itemsSum - invoice.TotalAmount) > Tolerance)
                {
                    table.Rows.Add(ReportRow.Reconciliation(
                        ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromText("تسوية: فرق بين مجموع البنود وقيمة الفاتورة"),
                        ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromMoney(invoice.TotalAmount - itemsSum),
                        ReportValue.FromText(
                            $"قيمة الفاتورة {Money(invoice.TotalAmount)} ج.م − مجموع البنود " +
                            $"{Money(itemsSum)} ج.م؛ الفرق غير مفصّل في بنود مسجلة")));
                }
            }

            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText("قيمة الفاتورة (تحملها العميل مباشرة)"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(invoice.TotalAmount),
                ReportValue.FromText(view.Status)));
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText(
                    $"أتعاب إشراف مستحقة ({PercentageText(percentage)})"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(view.AccruedFees),
                ReportValue.FromText(JoinNotes(
                    invoice.IsApproved
                        ? "مستحقة على العميل وداخلة في منصرف الحساب"
                        : $"غير معتمدة بعد؛ المتوقع عند الاعتماد {Money(expected)} ج.م",
                    invoice.IsApproved && Math.Abs(view.AccruedFees - expected) > Tolerance
                        ? $"الأتعاب الصافية المستحقة تختلف عن {PercentageText(percentage)} " +
                          $"من القيمة ({Money(expected)} ج.م) — المعتمد هو مبلغ حركة الأتعاب المسجل"
                        : null,
                    !invoice.IsApproved && view.AccruedFees != 0m
                        ? "تنبيه: توجد حركة أتعاب مرتبطة رغم عدم الاعتماد — راجع حالة الفاتورة"
                        : null))));
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText("إجمالي تحمل العميل عن هذه الفاتورة"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(invoice.TotalAmount + view.AccruedFees),
                ReportValue.FromText("القيمة للمورد مباشرة + الأتعاب المستحقة للمكتب")));

            group.Children.Add(table);
            return group;
        }

        private static GroupSection BuildInvoiceSection(
            PurchaseInvoice invoice, List<Transaction> linked)
        {
            var items = (invoice.Items ?? new List<PurchaseInvoiceItem>())
                .OrderBy(i => i.ID).ToList();
            decimal approved = linked.Where(IsExpense).Sum(t => t.Amount);
            bool hasApproved = linked.Any(IsExpense);
            string? supplier = invoice.SupplierOrContractor?.Name;
            DateTime invoiceDate = invoice.InvoiceDate == default
                ? linked.Min(t => t.Date) : invoice.InvoiceDate;

            var group = new GroupSection
            {
                Title = $"فاتورة مشتريات رقم {invoice.InvoiceNumber}" +
                    (string.IsNullOrWhiteSpace(supplier) ? string.Empty : $" — {supplier}"),
                SheetName = "بنود الفواتير",
                Subtitle = JoinNotes(
                    $"تاريخ الفاتورة: {invoiceDate:yyyy-MM-dd}",
                    $"إجمالي الفاتورة المسجل: {Money(invoice.TotalAmount)} ج.م",
                    hasApproved
                        ? $"المبلغ المعتمد بالحساب: {Money(approved)} ج.م" +
                          (linked.Count > 1 ? $" ({linked.Count} حركات مرتبطة)" : string.Empty)
                        : "لا حركة منصرف مرتبطة بهذه الفاتورة في حساب العميل",
                    invoice.Notes)
            };

            var table = new TableSection
            {
                Title = $"بنود فاتورة رقم {invoice.InvoiceNumber}",
                // يظهر هذا النص وحده في HTML/PDF عند غياب البنود، فيحمل
                // مبلغ الفاتورة والمبلغ المعتمد والملاحظة كاملة
                EmptyText =
                    $"لا توجد بنود مسجلة لهذه الفاتورة. إجمالي الفاتورة المسجل " +
                    $"{Money(invoice.TotalAmount)} ج.م، والمبلغ المعتمد بالحساب " +
                    $"{Money(approved)} ج.م." +
                    (string.IsNullOrWhiteSpace(invoice.Notes)
                        ? string.Empty : $" ملاحظات الفاتورة: {invoice.Notes}"),
                Columns = InvoiceItemColumns()
            };

            decimal itemsSum = AddInvoiceItemRows(table, items);

            if (items.Count > 0)
            {
                table.Rows.Add(ReportRow.Subtotal(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("مجموع بنود الفاتورة"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, // SUM حية في Excel، ومجموع البيانات في باقي الصيغ
                    ReportValue.Empty));

                if (Math.Abs(itemsSum - invoice.TotalAmount) > Tolerance)
                {
                    table.Rows.Add(ReportRow.Reconciliation(
                        ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromText("تسوية: فرق بين مجموع البنود وإجمالي الفاتورة"),
                        ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromMoney(invoice.TotalAmount - itemsSum),
                        ReportValue.FromText(
                            $"إجمالي الفاتورة {Money(invoice.TotalAmount)} ج.م − مجموع البنود " +
                            $"{Money(itemsSum)} ج.م؛ الفرق غير مفصّل في بنود مسجلة")));
                }
            }

            if (hasApproved && Math.Abs(approved - invoice.TotalAmount) > Tolerance)
            {
                table.Rows.Add(ReportRow.Reconciliation(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("تسوية: فرق بين إجمالي الفاتورة والمبلغ المعتمد بالحساب"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromMoney(approved - invoice.TotalAmount),
                    ReportValue.FromText(
                        $"المبلغ المعتمد بالحساب {Money(approved)} ج.م − إجمالي الفاتورة " +
                        $"{Money(invoice.TotalAmount)} ج.م؛ قد يكون دفعًا جزئيًا أو فرق تسجيل — " +
                        "الإجماليات تعتمد مبلغ الحركة المسجل")));
            }

            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText("إجمالي الفاتورة المسجل"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(invoice.TotalAmount),
                ReportValue.FromText(JoinNotes(invoice.Notes,
                    string.Join(" — ", linked.Select(t => t.Notes)
                        .Where(n => !string.IsNullOrWhiteSpace(n)))))));

            group.Children.Add(table);
            return group;
        }

        /// <summary>رسالة واتساب من نفس اللقطة وإجماليات الكشف وإشاراته.</summary>
        public static string BuildWhatsAppMessage(ClientStatementSnapshot snapshot)
        {
            var client = snapshot.Client;
            var transactions = Sorted(snapshot);
            var (income, expense, supervisionFees, remaining) = Totals(snapshot);
            var clientDirect = ClientDirectInvoices(snapshot, transactions);
            var (directCosts, directFees, directBorne) = ClientDirectTotals(clientDirect);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"*كشف حساب — {client.OwnerName}*");
            string plot = PlotText(client);
            if (plot.Length > 0) sb.AppendLine(plot);
            sb.AppendLine($"الفترة: {PeriodText(transactions, clientDirect)}");
            sb.AppendLine($"التاريخ: {snapshot.IssuedAt:yyyy-MM-dd}");
            sb.AppendLine("———————————");
            sb.AppendLine($"إجمالي الواردات: *{Money(income)} ج.م*");
            sb.AppendLine($"مصروفات/تكاليف المكتب: *{Money(expense)} ج.م*");
            sb.AppendLine($"أتعاب إشراف مستحقة: *{Money(supervisionFees)} ج.م*");
            sb.AppendLine($"الرصيد المتبقي: *{Money(remaining)} ج.م*");
            sb.AppendLine("———————————");
            sb.AppendLine("*تفاصيل الحركات:*");
            if (transactions.Count == 0)
                sb.AppendLine("لا توجد حركات مسجلة حتى تاريخ الإصدار.");
            var keptMirrors = new HashSet<Transaction>(
                FinancialSummaryService.DeduplicateChangeOrderMirrors(
                    transactions));
            foreach (var t in transactions)
            {
                bool isDuplicateMirror = IsSupervisionFee(t)
                    && !keptMirrors.Contains(t);
                string sign = t.Type == TransactionType.Income ? "+"
                    : IsOutflow(t) && !isDuplicateMirror ? "-" : string.Empty;
                string invoiceRef = t.PurchaseInvoice == null
                    ? string.Empty : $" | فاتورة {t.PurchaseInvoice.InvoiceNumber}";
                sb.AppendLine(
                    $"• {t.Date:yyyy-MM-dd} | {TypeLabel(t.Type)} | {t.Item}{invoiceRef} | " +
                    $"{sign}{Money(t.Amount)} ج.م" +
                    (isDuplicateMirror
                        ? " (مكرر — لا يُحسب، الأول يحكم)" : string.Empty));
            }
            if (clientDirect.Count > 0)
            {
                sb.AppendLine("———————————");
                sb.AppendLine("*تكاليف دفعها العميل مباشرة* (خارج وارد/منصرف النقدي؛ المستحق للمكتب هو الأتعاب فقط):");
                foreach (var view in clientDirect)
                {
                    var invoice = view.Invoice;
                    string supplier = string.IsNullOrWhiteSpace(
                        invoice.SupplierOrContractor?.Name)
                        ? string.Empty : $" | {invoice.SupplierOrContractor!.Name}";
                    string feesText = invoice.IsApproved
                        ? $"أتعاب مستحقة {Money(view.AccruedFees)} ج.م"
                        : $"أتعاب متوقعة عند الاعتماد {Money(ExpectedFees(invoice))} ج.م";
                    sb.AppendLine(
                        $"• فاتورة {invoice.InvoiceNumber}{supplier} | {view.Status} | " +
                        $"القيمة {Money(invoice.TotalAmount)} ج.م | " +
                        $"نسبة الأتعاب {PercentageText(AppliedFeePercentage(invoice))} | {feesText}");
                    foreach (var item in (invoice.Items ?? new List<PurchaseInvoiceItem>())
                                 .OrderBy(i => i.ID))
                    {
                        decimal? lineTotal = item.Quantity.HasValue && item.UnitPrice.HasValue
                            ? item.Quantity.Value * item.UnitPrice.Value
                            : item.LineTotal != 0m ? item.LineTotal : null;
                        string qtyText = item.Quantity.HasValue
                            ? $" | {item.Quantity.Value.ToString("0.###", CultureInfo.InvariantCulture)}" +
                              (string.IsNullOrWhiteSpace(item.Unit) ? string.Empty : $" {item.Unit}")
                            : string.Empty;
                        sb.AppendLine(
                            $"   - {item.ItemDescription}{qtyText}" +
                            (lineTotal.HasValue ? $" | {Money(lineTotal.Value)} ج.م" : string.Empty));
                    }
                }
                sb.AppendLine($"إجمالي التكاليف: *{Money(directCosts)} ج.م*");
                sb.AppendLine($"إجمالي الأتعاب المستحقة: *{Money(directFees)} ج.م*");
                sb.AppendLine($"إجمالي ما تحمله العميل: *{Money(directBorne)} ج.م*");
            }
            sb.AppendLine("———————————");
            sb.AppendLine(snapshot.OfficeName);
            return sb.ToString();
        }
    }

    // تحويل نوع المعاملة إلى اسم عربي للعرض والطباعة بدل اسم الـ enum الإنجليزي
    public class TransactionTypeArabicConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return value is TransactionType type ? type switch
            {
                TransactionType.Income => "وارد",
                TransactionType.Expense => "مصروف",
                TransactionType.CostOfPurchase => "تكلفة مشتريات",
                TransactionType.TreasuryTransfer => "تحويل خزينة",
                TransactionType.PettyCash => "عهدة",
                TransactionType.Deposit => "إيداع",
                TransactionType.Withdrawal => "سحب",
                TransactionType.Transfer => "تحويل",
                TransactionType.IssueCommitment => "التزام",
                TransactionType.PaySupplier => "دفع مورد",
                TransactionType.CustomerPayment => "دفعة عميل",
                TransactionType.OfficeExpense => "مصروف مكتب",
                TransactionType.SupervisionFeeAccrual => "أتعاب إشراف مستحقة",
                _ => "أخرى"
            } : value?.ToString() ?? string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotImplementedException();
    }
}
