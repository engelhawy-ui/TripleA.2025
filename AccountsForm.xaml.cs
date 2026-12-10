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
using ClosedXML.Excel;
using iTextSharp.text;
using iTextSharp.text.pdf;
using System.IO;
using Microsoft.Win32;

namespace SimpleAccountingAppNew
{
    public partial class AccountsForm : Window, ICompanyInfoContainer
    {
        private readonly AppDbContext _context;
        private ObservableCollection<Transaction> _currentClientTransactions = new ObservableCollection<Transaction>();
        private List<Client> _allClients = new List<Client>();
        private bool _clientSearchGuard;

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

        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            PrintDialog printDialog = new PrintDialog();
            if (printDialog.ShowDialog() == true)
            {
                Grid printGrid = new Grid();
                DataGrid printDataGrid = new DataGrid
                {
                    ItemsSource = TransactionsDataGrid.ItemsSource,
                    FlowDirection = FlowDirection.RightToLeft,
                    AutoGenerateColumns = false,
                    Margin = new Thickness(10),
                    Width = printDialog.PrintableAreaWidth,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                printDataGrid.Columns.Add(new DataGridTextColumn { Header = "التاريخ", Binding = new System.Windows.Data.Binding("Date") { StringFormat = "yyyy-MM-dd" } });
                printDataGrid.Columns.Add(new DataGridTextColumn { Header = "نوع المعاملة", Binding = new System.Windows.Data.Binding("Type") { Converter = new TransactionTypeArabicConverter() } });
                printDataGrid.Columns.Add(new DataGridTextColumn { Header = "البند", Binding = new System.Windows.Data.Binding("Item") });
                printDataGrid.Columns.Add(new DataGridTextColumn { Header = "المبلغ", Binding = new System.Windows.Data.Binding("Amount") { StringFormat = "N2" } });
                printDataGrid.Columns.Add(new DataGridTextColumn { Header = "ملاحظات", Binding = new System.Windows.Data.Binding("Notes") });
                printGrid.Children.Add(printDataGrid);
                printGrid.Measure(new Size(printDialog.PrintableAreaWidth, double.PositiveInfinity));
                printGrid.Arrange(new Rect(new Point(0, 0), printGrid.DesiredSize));
                printDialog.PrintVisual(printGrid, "تقرير معاملات العميل");
            }
        }

        private void SendWhatsAppButton_Click(object sender, RoutedEventArgs e)
        {
            if (ClientComboBox.SelectedItem == null)
            {
                MessageBox.Show("يرجى اختيار العميل أولاً لإرسال التقرير.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            var selectedClient = (Client)ClientComboBox.SelectedItem;
            if (string.IsNullOrWhiteSpace(selectedClient.PhoneNumber))
            {
                MessageBox.Show("لا يوجد رقم هاتف مسجل لهذا العميل.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            string phoneNumber = selectedClient.PhoneNumber.Trim();
            phoneNumber = Regex.Replace(phoneNumber, "[^0-9]", "");
            if (phoneNumber.StartsWith("0"))
            {
                phoneNumber = "20" + phoneNumber.Substring(1);
            }
            // تنسيق واتساب: عناوين عريضة بين نجمتين، فواصل، وأنواع بالعربي
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"*كشف حساب — {selectedClient.OwnerName}*");
            if (!string.IsNullOrWhiteSpace(selectedClient.PieceNumber))
                sb.AppendLine($"قطعة {selectedClient.PieceNumber}" +
                    (string.IsNullOrWhiteSpace(selectedClient.DistrictNumber) ? "" : $" - حي {selectedClient.DistrictNumber}") +
                    (string.IsNullOrWhiteSpace(selectedClient.NeighborhoodNumber) ? "" : $" - مجاورة {selectedClient.NeighborhoodNumber}"));
            sb.AppendLine($"التاريخ: {DateTime.Today:dd/MM/yyyy}");
            sb.AppendLine("———————————");
            sb.AppendLine($"إجمالي الواردات: *{TotalIncome.Text}*");
            sb.AppendLine($"إجمالي المصروفات: *{TotalExpense.Text}*");
            sb.AppendLine($"الرصيد المتبقي: *{RemainingBalance.Text}*");
            sb.AppendLine("———————————");
            sb.AppendLine("*تفاصيل المعاملات:*");
            foreach (var transaction in _currentClientTransactions.OrderBy(t => t.Date))
            {
                string typeLabel = transaction.Type switch
                {
                    TransactionType.Income => "وارد",
                    TransactionType.Expense => "مصروف",
                    TransactionType.CostOfPurchase => "تكلفة مشتريات",
                    _ => transaction.Type.ToString()
                };
                string sign = transaction.Type == TransactionType.Income ? "+" : "-";
                sb.AppendLine($"• {transaction.Date:dd/MM/yyyy} | {typeLabel} | {transaction.Item} | {sign}{transaction.Amount:#,##0.##} ج.م");
            }
            sb.AppendLine("———————————");
            sb.AppendLine("مكتب تريبل إيه للاستشارات الهندسية");
            string formattedMessage = Uri.EscapeDataString(sb.ToString());
            // واتساب ويب في المتصفح الافتراضي — لا نفرض تطبيق الديسكتوب
            string whatsappUrl = $"https://web.whatsapp.com/send?phone={phoneNumber}&text={formattedMessage}";
            try
            {
                Process.Start(new ProcessStartInfo(whatsappUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"لا يمكن فتح واتساب ويب في المتصفح. {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportExcel_Click(object sender, RoutedEventArgs e)
        {
            if (ClientComboBox.SelectedItem == null)
            {
                MessageBox.Show("يرجى اختيار العميل أولاً لإنشاء التقرير.", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var selectedClient = (Client)ClientComboBox.SelectedItem;

            var allTransactions = _context.Transactions
                .Where(t => t.ClientId == selectedClient.ID)
                .Include(t => t.PurchaseInvoice)
                    .ThenInclude(pi => pi!.Items)
                .Include(t => t.PurchaseInvoice)
                    .ThenInclude(pi => pi!.SupplierOrContractor)
                .AsNoTracking()
                .ToList();

            try
            {
                ExcelExporter.ExportClientToExcel(selectedClient, allTransactions);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تصدير Excel: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportPdf_Click(object sender, RoutedEventArgs e)
        {
            if (ClientComboBox.SelectedItem == null)
            {
                MessageBox.Show("يرجى اختيار العميل أولاً لإنشاء التقرير.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            var selectedClient = (Client)ClientComboBox.SelectedItem;
            var allTransactions = _context.Transactions
                                          .Where(t => t.ClientId == selectedClient.ID)
                                          .Include(t => t.PurchaseInvoice)
                                          .ThenInclude(pi => pi!.Items)
                                          .Include(t => t.PurchaseInvoice)
                                          .ThenInclude(pi => pi!.SupplierOrContractor)
                                          .AsNoTracking()
                                          .ToList();
            var incomeTransactions = allTransactions.Where(t => t.Type == TransactionType.Income).ToList();
            var expenseTransactions = allTransactions.Where(t => t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase).ToList();
            var saveDialog = new SaveFileDialog
            {
                Filter = "PDF Files (*.pdf)|*.pdf",
                FileName = $"تقرير_معاملات_العميل_{selectedClient.OwnerName}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf"
            };
            if (saveDialog.ShowDialog() == true)
            {
                try
                {
                    Document doc = new Document(PageSize.A4);
                    PdfWriter writer = PdfWriter.GetInstance(doc, new FileStream(saveDialog.FileName, FileMode.Create));
                    writer.RunDirection = PdfWriter.RUN_DIRECTION_RTL;
                    doc.Open();
                    string fontPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
                    BaseFont baseFont = BaseFont.CreateFont(fontPath, BaseFont.IDENTITY_H, BaseFont.NOT_EMBEDDED);
                    Font arabicFont = new Font(baseFont, 12, Font.NORMAL);
                    Font arabicFontBold = new Font(baseFont, 14, Font.BOLD);
                    Font titleFont = new Font(baseFont, 18, Font.BOLD);
                    PdfPTable titleIncomeTable = new PdfPTable(1);
                    titleIncomeTable.RunDirection = PdfWriter.RUN_DIRECTION_RTL;
                    titleIncomeTable.WidthPercentage = 100;
                    PdfPCell titleCellIncome = new PdfPCell(new Phrase("تقرير الواردات", titleFont))
                    {
                        Border = PdfPCell.NO_BORDER,
                        HorizontalAlignment = Element.ALIGN_CENTER
                    };
                    titleIncomeTable.AddCell(titleCellIncome);
                    doc.Add(titleIncomeTable);
                    doc.Add(new Paragraph(" ", arabicFont));
                    PdfPTable clientInfoTable = new PdfPTable(2);
                    clientInfoTable.RunDirection = PdfWriter.RUN_DIRECTION_RTL;
                    clientInfoTable.WidthPercentage = 100;
                    clientInfoTable.SetWidths(new float[] { 50, 50 });
                    clientInfoTable.AddCell(new PdfPCell(new Phrase($"اسم العميل: {selectedClient.OwnerName ?? string.Empty}", arabicFontBold))
                    {
                        Border = PdfPCell.NO_BORDER,
                        HorizontalAlignment = Element.ALIGN_RIGHT
                    });
                    clientInfoTable.AddCell(new PdfPCell(new Phrase($"إجمالي الواردات: {incomeTransactions.Sum(t => t.Amount):N2} ج.م", arabicFontBold))
                    {
                        Border = PdfPCell.NO_BORDER,
                        HorizontalAlignment = Element.ALIGN_RIGHT
                    });
                    doc.Add(clientInfoTable);
                    doc.Add(new Paragraph(" ", arabicFont));
                    PdfPTable incomeTable = new PdfPTable(5);
                    incomeTable.RunDirection = PdfWriter.RUN_DIRECTION_RTL;
                    incomeTable.WidthPercentage = 100;
                    incomeTable.SetWidths(new float[] { 2, 3, 2, 2, 3 });
                    incomeTable.AddCell(new PdfPCell(new Phrase("التاريخ", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    incomeTable.AddCell(new PdfPCell(new Phrase("البند", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    incomeTable.AddCell(new PdfPCell(new Phrase("المبلغ", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    incomeTable.AddCell(new PdfPCell(new Phrase("طريقة الدفع", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    incomeTable.AddCell(new PdfPCell(new Phrase("الملاحظات", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    foreach (var transaction in incomeTransactions.OrderBy(t => t.Date))
                    {
                        incomeTable.AddCell(new PdfPCell(new Phrase(transaction.Date.ToShortDateString(), arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                        incomeTable.AddCell(new PdfPCell(new Phrase(transaction.Item ?? string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                        incomeTable.AddCell(new PdfPCell(new Phrase($"{transaction.Amount:N2}", arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                        incomeTable.AddCell(new PdfPCell(new Phrase(transaction.PaymentCode ?? string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                        incomeTable.AddCell(new PdfPCell(new Phrase(transaction.Notes ?? string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    }
                    doc.Add(incomeTable);
                    doc.NewPage();
                    PdfPTable titleExpenseTable = new PdfPTable(1);
                    titleExpenseTable.RunDirection = PdfWriter.RUN_DIRECTION_RTL;
                    titleExpenseTable.WidthPercentage = 100;
                    PdfPCell titleCellExpense = new PdfPCell(new Phrase("تقرير المصروفات", titleFont))
                    {
                        Border = PdfPCell.NO_BORDER,
                        HorizontalAlignment = Element.ALIGN_CENTER
                    };
                    titleExpenseTable.AddCell(titleCellExpense);
                    doc.Add(titleExpenseTable);
                    doc.Add(new Paragraph(" ", arabicFont));
                    PdfPTable clientExpenseTable = new PdfPTable(2);
                    clientExpenseTable.RunDirection = PdfWriter.RUN_DIRECTION_RTL;
                    clientExpenseTable.WidthPercentage = 100;
                    clientExpenseTable.SetWidths(new float[] { 50, 50 });
                    clientExpenseTable.AddCell(new PdfPCell(new Phrase($"اسم العميل: {selectedClient.OwnerName ?? string.Empty}", arabicFontBold))
                    {
                        Border = PdfPCell.NO_BORDER,
                        HorizontalAlignment = Element.ALIGN_RIGHT
                    });
                    clientExpenseTable.AddCell(new PdfPCell(new Phrase($"إجمالي المصروفات: {expenseTransactions.Sum(t => t.Amount):N2} ج.م", arabicFontBold))
                    {
                        Border = PdfPCell.NO_BORDER,
                        HorizontalAlignment = Element.ALIGN_RIGHT
                    });
                    doc.Add(clientExpenseTable);
                    doc.Add(new Paragraph(" ", arabicFont));
                    PdfPTable expenseTable = new PdfPTable(10);
                    expenseTable.RunDirection = PdfWriter.RUN_DIRECTION_RTL;
                    expenseTable.WidthPercentage = 100;
                    expenseTable.SetWidths(new float[] { 3, 3, 2, 2, 2, 2, 3, 3, 2, 3 });
                    expenseTable.AddCell(new PdfPCell(new Phrase("البند العام", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    expenseTable.AddCell(new PdfPCell(new Phrase("الوصف", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    expenseTable.AddCell(new PdfPCell(new Phrase("الوحدة", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    expenseTable.AddCell(new PdfPCell(new Phrase("الكمية", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    expenseTable.AddCell(new PdfPCell(new Phrase("سعر الوحدة", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    expenseTable.AddCell(new PdfPCell(new Phrase("الإجمالي", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    expenseTable.AddCell(new PdfPCell(new Phrase("ملاحظات", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    expenseTable.AddCell(new PdfPCell(new Phrase("اسم المورد", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    expenseTable.AddCell(new PdfPCell(new Phrase("التاريخ", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    expenseTable.AddCell(new PdfPCell(new Phrase("اسم المقاول", arabicFontBold)) { HorizontalAlignment = Element.ALIGN_CENTER });
                    foreach (var transaction in expenseTransactions.OrderBy(t => t.Date))
                    {
                        if (transaction.Type == TransactionType.CostOfPurchase && transaction.PurchaseInvoice != null && transaction.PurchaseInvoice.Items != null)
                        {
                            foreach (var item in transaction.PurchaseInvoice.Items)
                            {
                                expenseTable.AddCell(new PdfPCell(new Phrase(item.GeneralItem ?? string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                                expenseTable.AddCell(new PdfPCell(new Phrase(item.ItemDescription, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                                expenseTable.AddCell(new PdfPCell(new Phrase(item.Unit ?? string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                                expenseTable.AddCell(new PdfPCell(new Phrase($"{item.Quantity}", arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                                expenseTable.AddCell(new PdfPCell(new Phrase($"{item.UnitPrice:N2}", arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                                expenseTable.AddCell(new PdfPCell(new Phrase($"{item.Quantity * item.UnitPrice:N2}", arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                                expenseTable.AddCell(new PdfPCell(new Phrase(item.Notes ?? string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                                expenseTable.AddCell(new PdfPCell(new Phrase(transaction.PurchaseInvoice.SupplierOrContractor != null ? transaction.PurchaseInvoice.SupplierOrContractor.Name ?? string.Empty : string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                                expenseTable.AddCell(new PdfPCell(new Phrase(transaction.PurchaseInvoice.InvoiceDate.ToShortDateString(), arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                                expenseTable.AddCell(new PdfPCell(new Phrase(transaction.PurchaseInvoice.SupplierOrContractor != null ? transaction.PurchaseInvoice.SupplierOrContractor.Name ?? string.Empty : string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                            }
                        }
                        else
                        {
                            expenseTable.AddCell(new PdfPCell(new Phrase(transaction.Item ?? string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                            expenseTable.AddCell(new PdfPCell(new Phrase(transaction.Item ?? string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                            expenseTable.AddCell(new PdfPCell(new Phrase(string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                            expenseTable.AddCell(new PdfPCell(new Phrase("1", arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                            expenseTable.AddCell(new PdfPCell(new Phrase($"{transaction.Amount:N2}", arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                            expenseTable.AddCell(new PdfPCell(new Phrase($"{transaction.Amount:N2}", arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                            expenseTable.AddCell(new PdfPCell(new Phrase(transaction.Notes ?? string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                            expenseTable.AddCell(new PdfPCell(new Phrase(transaction.FromAccount ?? string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                            expenseTable.AddCell(new PdfPCell(new Phrase(transaction.Date.ToShortDateString(), arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                            expenseTable.AddCell(new PdfPCell(new Phrase(string.Empty, arabicFont)) { HorizontalAlignment = Element.ALIGN_CENTER });
                        }
                    }
                    doc.Add(expenseTable);
                    doc.Close();
                    MessageBox.Show("تم تصدير التقرير إلى PDF بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء تصدير ملف PDF: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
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
