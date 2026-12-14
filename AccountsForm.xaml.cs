using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    public partial class AccountsForm : Window, ICompanyInfoContainer
    {
        private readonly AppDbContext _context;
        private ObservableCollection<Transaction> _currentClientTransactions = new ObservableCollection<Transaction>();
        private List<Client> _allClients = new List<Client>();
        private bool _clientSearchGuard;
        private bool _statementExportBusy;

        public AccountsForm()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();

            // تحديث عنوان النافذة باسم الشركة الحالي فور فتح النموذج
            UpdateCompanyInfoInTitle();

            InitializeDataFromDatabase();
            TransactionsDataGrid.ItemsSource = _currentClientTransactions;

            // بحث فوري أثناء الكتابة في قائمة العملاء
            ClientComboBox.AddHandler(
                System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                new TextChangedEventHandler(ClientComboBox_SearchTextChanged));

            // Subscribe to window closing event
            this.Closing += AccountsForm_Closing;
        }

        private void AccountsForm_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // Dispose the shared context when window closes
            DbContextManager.DisposeSharedContext();
        }

        // دالة لتحديث عنوان النافذة باسم الشركة من الإعدادات
        private void UpdateCompanyInfoInTitle()
        {
            try
            {
                if (SettingsManager.CurrentSettings != null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.CompanyName))
                {
                    this.Title = $"{SettingsManager.CurrentSettings.CompanyName} - إدارة حسابات العملاء";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error updating company title: {ex.Message}");
            }
        }

        private void InitializeDataFromDatabase()
        {
            try
            {
                _allClients = _context.Clients.OrderBy(c => c.OwnerName).ToList();
                if (_allClients.Any())
                {
                    ClientComboBox.ItemsSource = _allClients;
                    ClientComboBox.SelectedIndex = 0;
                }
                var employees = _context.Employees.Where(e => e.Status == EmployeeStatus.Active || e.Status == EmployeeStatus.OnLeave).OrderBy(e => e.Name).ToList(); // النشطون فقط لعهدة جديدة
                if (employees.Any())
                {
                    EmployeePettyCashComboBox.ItemsSource = employees;
                }
                DatePicker.SelectedDate = DateTime.Today;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحميل البيانات من قاعدة البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // فلترة قائمة العملاء أثناء الكتابة: الاسم / الكود / رقم القطعة / التليفون
        private void ClientComboBox_SearchTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_clientSearchGuard) return;

            var text = ClientComboBox.Text?.Trim() ?? string.Empty;

            // لو النص هو اسم العميل المختار نفسه، لا تفلتر (حدث اختيار لا بحث)
            if (ClientComboBox.SelectedItem is Client selected &&
                string.Equals(selected.OwnerName, text, StringComparison.Ordinal))
                return;

            var filtered = string.IsNullOrEmpty(text)
                ? _allClients
                : _allClients.Where(c =>
                    (c.OwnerName != null && c.OwnerName.Contains(text, StringComparison.OrdinalIgnoreCase)) ||
                    (c.ClientCode != null && c.ClientCode.Contains(text, StringComparison.OrdinalIgnoreCase)) ||
                    (c.PieceNumber != null && c.PieceNumber.Contains(text, StringComparison.OrdinalIgnoreCase)) ||
                    (c.PhoneNumber != null && c.PhoneNumber.Contains(text)))
                  .ToList();

            _clientSearchGuard = true;
            try
            {
                ClientComboBox.ItemsSource = filtered;
                ClientComboBox.Text = text;
                ClientComboBox.IsDropDownOpen = filtered.Count > 0;
                // إعادة مؤشر الكتابة لنهاية النص
                if (ClientComboBox.Template?.FindName("PART_EditableTextBox", ClientComboBox) is TextBox editBox)
                    editBox.CaretIndex = editBox.Text.Length;
            }
            finally
            {
                _clientSearchGuard = false;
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
                else if (transactionType == "مصروفات" || transactionType == "تكلفة مشتريات")
                {
                    PaymentMethodLabel.Visibility = Visibility.Visible;
                    ExpensePaymentMethodComboBox.Visibility = Visibility.Visible;
                    IncomePaymentMethodComboBox.SelectedIndex = -1;
                    if (transactionType == "تكلفة مشتريات")
                    {
                        EmployeeLabel.Visibility = Visibility.Collapsed;
                        EmployeePettyCashComboBox.Visibility = Visibility.Collapsed;
                    }
                }
            }
        }

        private void IncomePaymentMethodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            EmployeeLabel.Visibility = Visibility.Collapsed;
            EmployeePettyCashComboBox.Visibility = Visibility.Collapsed;
        }

        private void ExpensePaymentMethodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ExpensePaymentMethodComboBox.SelectedItem is ComboBoxItem selectedItem)
            {
                if (selectedItem.Content.ToString() == "عهدة")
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
        }

        private async void AddTransactionButton_Click(object sender, RoutedEventArgs e)
        {
            if (ClientComboBox.SelectedItem == null ||
                TransactionTypeComboBox.SelectedItem == null ||
                string.IsNullOrWhiteSpace(ItemTextBox.Text) ||
                !decimal.TryParse(AmountTextBox.Text, out decimal amount) || amount <= 0 ||
                DatePicker.SelectedDate == null)
            {
                MessageBox.Show("يرجى ملء جميع الحقول المطلوبة بشكل صحيح.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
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
                        if (paymentMethod == "عهدة")
                        {
                            if (EmployeePettyCashComboBox.SelectedItem is Employee selectedEmployee)
                            {
                                employee = selectedEmployee;
                            }
                            else
                            {
                                MessageBox.Show("يرجى اختيار اسم الموظف في حالة المصروفات بنظام العهدة.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                                return;
                            }
                        }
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
            var newTransaction = new Transaction
            {
                ClientId = selectedClient.ID,
                Item = ItemTextBox.Text,
                Amount = amount,
                Date = DatePicker.SelectedDate.Value,
                Notes = NotesTextBox.Text,
                Type = typeEnum,
                PaymentCode = paymentMethod,
                EmployeeId = employee?.Id,
                Operation = paymentMethod,
                PaymentStatus = "Paid"
            };
            IDbContextTransaction? transactionScope = null;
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
                    string treasuryAccountName = paymentMethod;
                    if (paymentMethod == "عهدة" && employee != null)
                    {
                        treasuryAccountName = $"عهدة {employee.Name.Trim()}";
                    }
                    else if (paymentMethod == "بنك")
                    {
                        treasuryAccountName = "حساب بنكي";
                    }
                    Console.WriteLine($"paymentMethod: {paymentMethod}, treasuryAccountName: {treasuryAccountName}");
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
                        Console.WriteLine($"Created new TreasuryAccount: {treasuryAccountName}");
                    }
                    var treasuryTransaction = new TreasuryTransaction
                    {
                        Type = typeEnum == TransactionType.Income ? TransactionType.Income : TransactionType.Expense,
                        Date = newTransaction.Date,
                        Amount = amount,
                        Description = $"معاملة للعميل {selectedClient.OwnerName} - {newTransaction.Item}",
                        FromAccount = typeEnum == TransactionType.Income ? selectedClient.OwnerName : treasuryAccountName,
                        ToAccount = typeEnum == TransactionType.Income ? treasuryAccountName : selectedClient.OwnerName,
                        RelatedAccountId = newTransaction.ID,
                        EmployeeId = employee?.Id
                    };
                    _context.TreasuryTransactions.Add(treasuryTransaction);
                }
                await _context.SaveChangesAsync();
                await transactionScope.CommitAsync();
                UpdateTransactionsDataGrid(selectedClient.ID);
                CalculateBalances();
                ClearInputFields();
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                MessageBox.Show("تم إضافة المعاملة بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                if (typeEnum == TransactionType.Income &&
                    MessageBox.Show("هل تريد طباعة إيصال استلام لهذه الحركة الآن؟", "إيصال استلام",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    await PrintReceiptForTransactionAsync(newTransaction.ID);
                }
            }
            catch (Exception ex)
            {
                transactionScope?.Rollback();
                MessageBox.Show($"حدث خطأ أثناء حفظ البيانات: {ex.Message}", "خطأ في قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                Console.WriteLine($"Exception: {ex.Message}");
            }
        }

        private async void EditTransaction_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var transaction = (Transaction)((Button)sender).DataContext;
                // نافذة التعديل تعدّل الكائن نفسه؛ نحفظ نسخة للاسترجاع عند فشل الحفظ
                var snapshot = (transaction.Item, transaction.Amount, transaction.Date, transaction.Notes, transaction.Type);
                var editWindow = new EditTransactionWindow(transaction);
                if (editWindow.ShowDialog() == true)
                {
                    IDbContextTransaction? transactionScope = null;
                    try
                    {
                        transactionScope = await _context.Database.BeginTransactionAsync();
                        decimal newAmount = editWindow.EditedTransaction.Amount;
                        TransactionType newType = editWindow.EditedTransaction.Type;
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
                        if (!string.IsNullOrEmpty(transaction.PaymentCode))
                        {
                            string treasuryAccountName = transaction.PaymentCode;
                            if (transaction.PaymentCode == "عهدة" && transaction.EmployeeId.HasValue)
                            {
                                var employee = await _context.Employees.FindAsync(transaction.EmployeeId);
                                if (employee != null)
                                    treasuryAccountName = $"عهدة {employee.Name.Trim()}";
                            }
                            else if (transaction.PaymentCode == "بنك")
                            {
                                treasuryAccountName = "حساب بنكي";
                            }
                            Console.WriteLine($"paymentMethod: {transaction.PaymentCode}, treasuryAccountName: {treasuryAccountName}");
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
                                Console.WriteLine($"Created new TreasuryAccount: {treasuryAccountName}");
                            }
                            // RelatedAccountId مشترك بين مرايا العملاء والموردين ومصروفات
                            // المكتب؛ بدون فلترة النوع قد نعدّل مرآة مورد/مكتب بالخطأ.
                            var treasuryTransaction = await _context.TreasuryTransactions
                                .FirstOrDefaultAsync(t => t.RelatedAccountId == transaction.ID &&
                                    (t.Type == TransactionType.Income || t.Type == TransactionType.Expense));
                            if (treasuryTransaction != null)
                            {
                                treasuryTransaction.Type = newType == TransactionType.Income ? TransactionType.Income : TransactionType.Expense;
                                treasuryTransaction.Date = transaction.Date;
                                treasuryTransaction.Amount = newAmount;
                                treasuryTransaction.Description = $"معاملة للعميل {client.OwnerName} - {transaction.Item}";
                                treasuryTransaction.FromAccount = newType == TransactionType.Income ? client.OwnerName : treasuryAccountName;
                                treasuryTransaction.ToAccount = newType == TransactionType.Income ? treasuryAccountName : client.OwnerName;
                                treasuryTransaction.EmployeeId = transaction.EmployeeId;
                                _context.TreasuryTransactions.Update(treasuryTransaction);
                            }
                            else
                            {
                                treasuryTransaction = new TreasuryTransaction
                                {
                                    Type = newType == TransactionType.Income ? TransactionType.Income : TransactionType.Expense,
                                    Date = transaction.Date,
                                    Amount = newAmount,
                                    Description = $"معاملة للعميل {client.OwnerName} - {transaction.Item}",
                                    FromAccount = newType == TransactionType.Income ? client.OwnerName : treasuryAccountName,
                                    ToAccount = newType == TransactionType.Income ? treasuryAccountName : client.OwnerName,
                                    RelatedAccountId = transaction.ID,
                                    EmployeeId = transaction.EmployeeId
                                };
                                _context.TreasuryTransactions.Add(treasuryTransaction);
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
                        MessageBox.Show($"خطأ أثناء حفظ التعديلات: {ex.Message}", "خطأ في قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                        Console.WriteLine($"Exception: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء محاولة تعديل المعاملة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void DeleteTransaction_Click(object sender, RoutedEventArgs e)
        {
            if (((Button)sender).DataContext is not Transaction transaction) return;

            if (transaction.PurchaseInvoiceId.HasValue)
            {
                MessageBox.Show("هذه المعاملة مرتبطة بفاتورة مشتريات ولا يمكن حذفها من هنا حتى لا تنفصل الفاتورة عن حساب العميل. احذف الفاتورة نفسها من صفحة المشتريات.",
                    "معاملة مرتبطة بفاتورة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var confirm = MessageBox.Show(
                $"هل أنت متأكد من حذف المعاملة «{transaction.Item}» بمبلغ {transaction.Amount:N2} ج.م بتاريخ {transaction.Date:dd/MM/yyyy}؟\nسيتم حذف حركة الخزينة المرتبطة بها أيضًا.",
                "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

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
                MessageBox.Show($"خطأ أثناء حذف المعاملة: {ex.Message}", "خطأ في قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            // السماح بالأرقام ونقطة عشرية واحدة (المبالغ بالقرش موجودة فعليًا)
            e.Handled = !e.Text.All(c => char.IsDigit(c) ||
                (c == '.' && !((TextBox)sender).Text.Contains('.', StringComparison.Ordinal)));
        }

        private void UpdateClientDetails(Client client)
        {
            PlotNumberTextBlock.Text = client.PieceNumber ?? string.Empty;
            NeighborhoodTextBlock.Text = client.NeighborhoodNumber ?? string.Empty;
            AdjacentTextBlock.Text = client.DistrictNumber ?? string.Empty;
            CityTextBlock.Text = client.CityAndGovernorate ?? string.Empty;
            PlotNumberLabel.Text = $"رقم القطعة: {client.PieceNumber ?? string.Empty}";
            NeighborhoodLabel.Text = $"المجاورة: {client.NeighborhoodNumber ?? string.Empty}";
            AdjacentLabel.Text = $"الحي: {client.DistrictNumber ?? string.Empty}";
            CityLabel.Text = $"المدينة: {client.CityAndGovernorate ?? string.Empty}";
        }

        private void UpdateTransactionsDataGrid(int clientId)
        {
            _currentClientTransactions.Clear();
            var clientTransactions = _context.Transactions
                                             .Where(t => t.ClientId == clientId)
                                             .Include(t => t.Client)
                                             .OrderBy(t => t.Date).ThenBy(t => t.ID)
                                             .ToList();
            foreach (var transaction in clientTransactions)
            {
                _currentClientTransactions.Add(transaction);
            }
        }

        private void CalculateBalances()
        {
            if (ClientComboBox.SelectedItem is Client selectedClient)
            {
                decimal totalIncome = _context.Transactions
                                                .Where(t => t.ClientId == selectedClient.ID && t.Type == TransactionType.Income)
                                                .Sum(t => t.Amount);
                decimal totalExpense = _context.Transactions
                                                .Where(t => t.ClientId == selectedClient.ID && (t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase))
                                                .Sum(t => t.Amount);
                decimal remainingBalance = totalIncome - totalExpense;
                TotalIncome.Text = $"{totalIncome:N2}";
                TotalExpense.Text = $"{totalExpense:N2}";
                RemainingBalance.Text = $"{remainingBalance:N2}";
                ClientBalance.Text = $"{remainingBalance:N2}";
            }
        }

        private void ClearInputFields()
        {
            TransactionTypeComboBox.SelectedIndex = -1;
            ItemTextBox.Clear();
            AmountTextBox.Clear();
            NotesTextBox.Clear();
            DatePicker.SelectedDate = DateTime.Today;
            IncomePaymentMethodComboBox.SelectedIndex = -1;
            ExpensePaymentMethodComboBox.SelectedIndex = -1;
            EmployeePettyCashComboBox.SelectedIndex = -1;
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            HomePage homePage = new HomePage();
            homePage.Show();
            this.Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            MessageBoxResult result = MessageBox.Show("هل أنت متأكد من أنك تريد الخروج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes)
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
            if (ClientComboBox.SelectedItem is not Client selected)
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

            string? logoPath = CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null;
            return new ClientStatementSnapshot(client, transactions, DateTime.Now,
                CompanyInfoService.CompanyName, logoPath);
        }

        private async void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (_statementExportBusy) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;

            _statementExportBusy = true;
            try
            {
                // الطباعة من نفس مستند الكشف: PDF مؤقت عبر نواة التصدير ثم
                // إرساله للطابعة الافتراضية عبر ShellPrintService — لا مسار
                // طباعة منفصل ولا طباعة بصرية قاصّة للشبكة.
                var document = ClientStatementReportBuilder.Build(snapshot);
                var service = new ExportService();
                string printDir = Path.Combine(Path.GetTempPath(), "TRIPLE.A", "Print");
                Directory.CreateDirectory(printDir);
                string tempPath = Path.Combine(printDir,
                    service.BuildFileName(document, ExportFormat.Pdf));

                var auditContext = ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print);
                var result = await service.GenerateAsync(document, ExportFormat.Pdf, tempPath, auditContext: auditContext);
                if (!result.Success || result.FilePath == null)
                {
                    MessageBox.Show(result.ErrorMessage ?? "تعذر إنشاء ملف الطباعة.",
                        "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                await Task.Run(() => ShellPrintService.PrintFile(result.FilePath, 1, auditContext));
                MessageBox.Show(
                    "أُرسل كشف الحساب إلى الطابعة الافتراضية عبر التطبيق المقترن بملفات PDF في النظام.\n" +
                    $"لم يُحذف الملف المؤقت؛ مكانه:\n{result.FilePath}\nويمكن حذفه بعد انتهاء الطباعة.",
                    "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء الطباعة: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _statementExportBusy = false;
            }
        }

        private async void PrintReceiptButton_Click(object sender, RoutedEventArgs e)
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
            await PrintReceiptForTransactionAsync(selected.ID);
        }

        /// <summary>
        /// إيصال استلام لحركة واردة من لقطة الكشف نفسها: المتبقي بعد
        /// الحركة هو الرصيد الجاري في دفتر الكشف حتى هذه الحركة
        /// (وارد − منصرف − تكلفة مشتريات بترتيب التاريخ ثم الرقم).
        /// قراءة وطباعة فقط، بلا أي تغيير في الحسابات.
        /// </summary>
        private async Task PrintReceiptForTransactionAsync(int transactionId)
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

            decimal remaining = 0;
            foreach (var t in snapshot.Transactions)
            {
                // نفس تعريف رصيد الكشف: الوارد يزيد، والمصروف/تكلفة
                // المشتريات ينقص، والأنواع الأخرى لا تؤثر في الرصيد.
                remaining += t.Type == TransactionType.Income ? t.Amount
                    : t.Type is TransactionType.Expense or TransactionType.CostOfPurchase
                        ? -t.Amount : 0m;
                if (t.ID == tx.ID) break;
            }

            var description = string.IsNullOrWhiteSpace(tx.Notes)
                ? tx.Item
                : $"{tx.Item} — {tx.Notes}";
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
                tx.PaymentCode == "بنك" ? "حساب بنكي" : tx.PaymentCode,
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
            try { await ReceiptPrintHelper.PrintOrSaveAsync(receiptData, this); }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء إنشاء الإيصال: {ex.Message}", "إيصال استلام",
                    MessageBoxButton.OK, MessageBoxImage.Error);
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
                    document, ExportService.TabularFormats, this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تصدير كشف الحساب: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _statementExportBusy = false;
            }
        }

        private void SendWhatsAppButton_Click(object sender, RoutedEventArgs e)
        {
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;

            string? rawPhone = snapshot.Client.PhoneNumber;
            if (string.IsNullOrWhiteSpace(rawPhone))
            {
                MessageBox.Show("لا يوجد رقم هاتف مسجل لهذا العميل.", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            string phoneNumber = Regex.Replace(rawPhone.Trim(), "[^0-9]", "");
            if (phoneNumber.StartsWith("0"))
                phoneNumber = "20" + phoneNumber.Substring(1);

            // الملخص من نفس لقطة الكشف وإجمالياته، لا من نصوص الشاشة
            string message = ClientStatementReportBuilder.BuildWhatsAppMessage(snapshot);
            string whatsappUrl =
                $"https://web.whatsapp.com/send?phone={phoneNumber}&text={Uri.EscapeDataString(message)}";
            try
            {
                Process.Start(new ProcessStartInfo(whatsappUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"لا يمكن فتح واتساب ويب في المتصفح. {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public void RefreshCompanyInfo()
        {
            // تحديث اسم الشركة في عنوان النافذة فوراً عند تحديث الإعدادات
            UpdateCompanyInfoInTitle();
        }

        // ────────────────────── الحلول الجديدة للمشكلتين ──────────────────────
        private void CustomClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                this.DragMove();
        }

        private void HeaderControl_Loaded(object sender, RoutedEventArgs e)
        {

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
            DateTime issuedAt, string officeName, string? logoPath = null)
        {
            Client = client;
            Transactions = transactions;
            IssuedAt = issuedAt;
            OfficeName = officeName;
            LogoPath = logoPath;
        }

        public Client Client { get; }
        public IReadOnlyList<Transaction> Transactions { get; }
        public DateTime IssuedAt { get; }
        public string OfficeName { get; }
        public string? LogoPath { get; }
    }

    /// <summary>
    /// بناء مستند كشف حساب العميل (ReportDocument) ورسالة واتساب من لقطة
    /// واحدة، بلا أي اعتماد على الواجهة حتى يُختبر ببيانات اصطناعية.
    /// تعريف الرصيد كما هو في التطبيق: الوارد − (المصروفات + تكلفة
    /// المشتريات)، والمبالغ المعتمدة مبالغ الحركات المسجلة بالحساب؛
    /// بنود الفواتير تفصيلية مع سطر تسوية صريح عند أي فرق.
    /// </summary>
    internal static class ClientStatementReportBuilder
    {
        private const decimal Tolerance = 0.005m;

        public static (decimal Income, decimal Expense, decimal Remaining) Totals(
            ClientStatementSnapshot snapshot)
        {
            decimal income = snapshot.Transactions
                .Where(t => t.Type == TransactionType.Income).Sum(t => t.Amount);
            decimal expense = snapshot.Transactions
                .Where(t => t.Type == TransactionType.Expense
                         || t.Type == TransactionType.CostOfPurchase)
                .Sum(t => t.Amount);
            return (income, expense, income - expense);
        }

        private static List<Transaction> Sorted(ClientStatementSnapshot snapshot)
            => snapshot.Transactions.OrderBy(t => t.Date).ThenBy(t => t.ID).ToList();

        private static bool IsExpense(Transaction t)
            => t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase;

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
                string.IsNullOrWhiteSpace(client.CityAndGovernorate) ? null : client.CityAndGovernorate
            }.Where(s => s != null));

        private static string PeriodText(List<Transaction> transactions)
            => transactions.Count == 0
                ? "كل الحركات (لا حركات مسجلة)"
                : $"كل الحركات من {transactions.Min(t => t.Date):dd/MM/yyyy} إلى {transactions.Max(t => t.Date):dd/MM/yyyy}";

        // فواتير المشتريات المرتبطة بحركات العميل، بترتيب أول حركة مرتبطة
        private static List<(PurchaseInvoice Invoice, List<Transaction> Linked)> Invoices(
            List<Transaction> transactions)
            => transactions.Where(t => t.PurchaseInvoice != null)
                .GroupBy(t => t.PurchaseInvoice!.ID)
                .Select(g => (Invoice: g.First().PurchaseInvoice!, Linked: g.ToList()))
                .ToList();

        public static ReportDocument Build(ClientStatementSnapshot snapshot)
        {
            var client = snapshot.Client;
            var transactions = Sorted(snapshot);
            var (income, expense, remaining) = Totals(snapshot);
            var invoices = Invoices(transactions);
            int incomeCount = transactions.Count(t => t.Type == TransactionType.Income);
            int expenseCount = transactions.Count(IsExpense);
            int otherCount = transactions.Count - incomeCount - expenseCount;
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
                    PeriodText = PeriodText(transactions),
                    AppliedFilters = new List<string>
                    {
                        "الفلاتر المطبقة: لا فلاتر فترة/نوع/بحث على الحركات في شاشة حسابات العملاء — الكشف يشمل كل حركات العميل",
                        $"عدد صفوف دفتر الحركات: {transactions.Count} (وارد {incomeCount}، منصرف {expenseCount}" +
                            (otherCount > 0 ? $"، أنواع أخرى {otherCount}" : string.Empty) + ")",
                        $"عدد فواتير المشتريات المفصلة البنود: {invoices.Count}"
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
                    new("إجمالي المنصرف (مصروفات + تكلفة مشتريات)",
                        ReportValue.FromMoney(expense), SummaryEmphasis.Expense),
                    new("الرصيد المتبقي", ReportValue.FromMoney(remaining), SummaryEmphasis.Total),
                    new("عدد الحركات", ReportValue.FromNumber(transactions.Count)),
                    new("عدد فواتير المشتريات المفصلة", ReportValue.FromNumber(invoices.Count))
                }
            };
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

            decimal running = 0m;
            int seq = 0;
            foreach (var t in transactions)
            {
                seq++;
                bool isIncome = t.Type == TransactionType.Income;
                bool isExpense = IsExpense(t);
                if (isIncome) running += t.Amount;
                else if (isExpense) running -= t.Amount;
                // الأنواع الأخرى تظهر في الدفتر ولا تدخل تعريف رصيد العميل

                string item = !string.IsNullOrWhiteSpace(t.Item) ? t.Item : (t.Notes ?? string.Empty);
                string notes = JoinNotes(
                    string.IsNullOrWhiteSpace(t.Item) ? null : t.Notes,
                    t.PurchaseInvoice?.SupplierOrContractor?.Name is { Length: > 0 } supplier
                        ? $"المورد: {supplier}" : null,
                    t.Type == TransactionType.CostOfPurchase && t.PurchaseInvoice == null
                        ? "تكلفة مشتريات بلا فاتورة مرتبطة" : null,
                    !isIncome && !isExpense
                        ? "نوع غير داخل في تعريف رصيد العميل (وارد/منصرف) — لم يؤثر في الرصيد الجاري" : null);

                ledger.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(seq),
                    ReportValue.FromDate(t.Date),
                    ReportValue.FromText(TypeLabel(t.Type)),
                    ReportValue.FromText(item),
                    ReportValue.FromText(t.PurchaseInvoice?.InvoiceNumber),
                    ReportValue.FromText(!string.IsNullOrWhiteSpace(t.PaymentCode)
                        ? t.PaymentCode
                        : t.PurchaseInvoice != null ? "فاتورة مشتريات" : null),
                    isIncome ? ReportValue.FromMoney(t.Amount) : ReportValue.Empty,
                    isExpense ? ReportValue.FromMoney(t.Amount) : ReportValue.Empty,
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
                    ReportValue.FromText("الرصيد المتبقي = الوارد − المنصرف")));
            }
            document.Sections.Add(ledger);

            // ---------- قسم لكل فاتورة مشتريات ببنودها ----------
            foreach (var (invoice, linked) in invoices)
                document.Sections.Add(BuildInvoiceSection(invoice, linked));

            // ---------- ملاحظات ----------
            var notesSection = new TextSection
            {
                Title = "ملاحظات",
                SheetName = "ملخص الحساب",
                Paragraphs = new List<string>
                {
                    "الرصيد المتبقي = إجمالي الواردات − (المصروفات + تكلفة المشتريات). " +
                    "المبالغ المعتمدة في الإجماليات هي مبالغ الحركات المسجلة بالحساب؛ " +
                    "بنود الفواتير تفصيلية، ويظهر سطر تسوية صريح إن اختلف مجموع بنود " +
                    "فاتورة عن إجماليها أو عن المبلغ المعتمد بالحساب."
                }
            };
            if (otherCount > 0)
                notesSection.Paragraphs.Add(
                    $"تنبيه: توجد {otherCount} حركة بأنواع أخرى (غير وارد/منصرف) معروضة في " +
                    "دفتر الحركات دون أن تدخل في إجماليات الوارد/المنصرف أو الرصيد.");
            if (costWithoutInvoice > 0)
                notesSection.Paragraphs.Add(
                    $"تنبيه: توجد {costWithoutInvoice} حركة تكلفة مشتريات بلا فاتورة مرتبطة؛ " +
                    "مبلغها داخل في المنصرف بلا بنود مفصلة.");
            document.Sections.Add(notesSection);

            return document;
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
                    $"تاريخ الفاتورة: {invoiceDate:dd/MM/yyyy}",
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
                Columns = new List<ReportColumn>
                {
                    new("seq", "م", ReportValueKind.Number, 7, ReportAlignment.Center),
                    new("general", "البند العام", ReportValueKind.Text, 22),
                    new("item", "الصنف/الوصف", ReportValueKind.Text, 34),
                    new("unit", "الوحدة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("qty", "الكمية", ReportValueKind.Quantity, 13, ReportAlignment.Center),
                    new("price", "سعر الوحدة", ReportValueKind.Money, 16, ReportAlignment.Center),
                    new("total", "إجمالي البند", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("notes", "ملاحظات", ReportValueKind.Text, 34)
                }
            };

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
            var (income, expense, remaining) = Totals(snapshot);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"*كشف حساب — {client.OwnerName}*");
            string plot = PlotText(client);
            if (plot.Length > 0) sb.AppendLine(plot);
            sb.AppendLine($"الفترة: {PeriodText(transactions)}");
            sb.AppendLine($"التاريخ: {snapshot.IssuedAt:dd/MM/yyyy}");
            sb.AppendLine("———————————");
            sb.AppendLine($"إجمالي الواردات: *{Money(income)} ج.م*");
            sb.AppendLine($"إجمالي المنصرف: *{Money(expense)} ج.م*");
            sb.AppendLine($"الرصيد المتبقي: *{Money(remaining)} ج.م*");
            sb.AppendLine("———————————");
            sb.AppendLine("*تفاصيل الحركات:*");
            if (transactions.Count == 0)
                sb.AppendLine("لا توجد حركات مسجلة حتى تاريخ الإصدار.");
            foreach (var t in transactions)
            {
                string sign = t.Type == TransactionType.Income ? "+"
                    : IsExpense(t) ? "-" : string.Empty;
                string invoiceRef = t.PurchaseInvoice == null
                    ? string.Empty : $" | فاتورة {t.PurchaseInvoice.InvoiceNumber}";
                sb.AppendLine(
                    $"• {t.Date:dd/MM/yyyy} | {TypeLabel(t.Type)} | {t.Item}{invoiceRef} | " +
                    $"{sign}{Money(t.Amount)} ج.م");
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
                _ => "أخرى"
            } : value?.ToString() ?? string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotImplementedException();
    }
}
