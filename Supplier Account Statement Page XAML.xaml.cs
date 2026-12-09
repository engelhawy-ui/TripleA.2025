using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Printing;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Services;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace SimpleAccountingAppNew
{
    public partial class SupplierAccountStatementPage : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;
        private ObservableCollection<SupplierOrContractor> _suppliersList = new();
        private ObservableCollection<Client> _clientsList = new();
        private ObservableCollection<AccountEntry> _accountStatementEntries = new();

        private SupplierOrContractor? _selectedSupplier;
        private Client? _selectedClientFilter;
        private DateTime? _fromDate;
        private DateTime? _toDate;
        private decimal _totalDebit;
        private decimal _totalCredit;
        private decimal _finalBalance;

        public ObservableCollection<SupplierOrContractor> SuppliersList
        {
            get => _suppliersList;
            set
            {
                _suppliersList = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<Client> ClientsList
        {
            get => _clientsList;
            set
            {
                _clientsList = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<AccountEntry> AccountStatementEntries
        {
            get => _accountStatementEntries;
            set
            {
                _accountStatementEntries = value;
                OnPropertyChanged();
            }
        }

        public SupplierOrContractor? SelectedSupplier
        {
            get => _selectedSupplier;
            set
            {
                _selectedSupplier = value;
                OnPropertyChanged();
                if (value != null)
                {
                    LoadAccountStatement();
                }
                else
                {
                    AccountStatementEntries.Clear();
                    TotalDebit = 0;
                    TotalCredit = 0;
                    FinalBalance = 0;
                }
            }
        }

        public Client? SelectedClientFilter
        {
            get => _selectedClientFilter;
            set
            {
                _selectedClientFilter = value;
                OnPropertyChanged();
                LoadAccountStatement();
            }
        }

        public DateTime? FromDate
        {
            get => _fromDate;
            set
            {
                _fromDate = value;
                OnPropertyChanged();
            }
        }

        public DateTime? ToDate
        {
            get => _toDate;
            set
            {
                _toDate = value;
                OnPropertyChanged();
            }
        }

        public decimal TotalDebit
        {
            get => _totalDebit;
            set
            {
                _totalDebit = value;
                OnPropertyChanged();
            }
        }

        public decimal TotalCredit
        {
            get => _totalCredit;
            set
            {
                _totalCredit = value;
                OnPropertyChanged();
            }
        }

        public decimal FinalBalance
        {
            get => _finalBalance;
            set
            {
                _finalBalance = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public SupplierAccountStatementPage()
        {
            InitializeComponent();
            _context = new AppDbContext();
            DataContext = this;
            LoadSuppliers();
            LoadClients();
            FromDate = DateTime.Today.AddMonths(-1);
            ToDate = DateTime.Today;
        }

        private void LoadSuppliers()
        {
            SuppliersList.Clear();
            foreach (var supplier in _context.SuppliersOrContractors.OrderBy(s => s.Name).ToList())
            {
                SuppliersList.Add(supplier);
            }
        }

        private void LoadClients()
        {
            ClientsList.Clear();
            ClientsList.Add(new Client { ID = 0, OwnerName = "كل العملاء" });
            foreach (var client in _context.Clients.OrderBy(c => c.OwnerName).ToList())
            {
                ClientsList.Add(client);
            }
            ClientFilterComboBox.SelectedIndex = 0;
        }

        public void LoadAccountStatement()
        {
            if (SelectedSupplier == null || SelectedSupplier.ID == 0)
            {
                AccountStatementEntries.Clear();
                TotalDebit = 0;
                TotalCredit = 0;
                FinalBalance = 0;
                return;
            }

            AccountStatementEntries.Clear();
            decimal runningBalance = 0;

            using var context = new AppDbContext();
            var invoices = context.PurchaseInvoices
                                 .Include(pi => pi.Client)
                                 .Where(pi => pi.SupplierOrContractorId == SelectedSupplier.ID);

            var payments = context.SupplierPayments
                                 .Include(sp => sp.PurchaseInvoice)
                                 .ThenInclude(pi => pi.Client)
                                 .Include(sp => sp.Client)
                                 .Where(sp => sp.SupplierOrContractorId == SelectedSupplier.ID);

            if (FromDate.HasValue)
            {
                invoices = invoices.Where(pi => pi.InvoiceDate >= FromDate.Value);
                payments = payments.Where(sp => sp.PaymentDate >= FromDate.Value);
            }
            if (ToDate.HasValue)
            {
                DateTime endDate = ToDate.Value.Date.AddDays(1);
                invoices = invoices.Where(pi => pi.InvoiceDate < endDate);
                payments = payments.Where(sp => sp.PaymentDate < endDate);
            }

            if (SelectedClientFilter != null && SelectedClientFilter.ID != 0)
            {
                invoices = invoices.Where(pi => pi.ClientId == SelectedClientFilter.ID);
                payments = payments.Where(sp => (sp.PurchaseInvoice != null && sp.PurchaseInvoice.ClientId == SelectedClientFilter.ID) || sp.CustomerId == SelectedClientFilter.ID);
            }

            var combinedEntries = new List<AccountEntry>();
            foreach (var invoice in invoices.ToList())
            {
                combinedEntries.Add(new AccountEntry
                {
                    Date = invoice.InvoiceDate,
                    Description = "فاتورة شراء",
                    InvoiceNumber = invoice.InvoiceNumber ?? "غير محدد",
                    ClientName = invoice.Client?.OwnerName ?? "غير محدد",
                    Debit = invoice.TotalAmount,
                    Credit = 0,
                    Type = "Invoice"
                });
            }

            foreach (var payment in payments.ToList())
            {
                combinedEntries.Add(new AccountEntry
                {
                    Date = payment.PaymentDate,
                    Description = "دفعة للمورد",
                    InvoiceNumber = payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد",
                    ClientName = payment.Client?.OwnerName ?? (payment.PurchaseInvoice?.Client?.OwnerName ?? "غير محدد"),
                    Debit = 0,
                    Credit = payment.Amount,
                    Type = "Payment"
                });
            }

            var sortedEntries = combinedEntries.OrderBy(e => e.Date).ToList();

            TotalDebit = 0;
            TotalCredit = 0;

            foreach (var entry in sortedEntries)
            {
                runningBalance += entry.Debit - entry.Credit;
                entry.Balance = runningBalance;
                AccountStatementEntries.Add(entry);
                TotalDebit += entry.Debit;
                TotalCredit += entry.Credit;
            }

            FinalBalance = TotalDebit - TotalCredit;
        }

        private void SupplierComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Handled by SelectedSupplier setter
        }

        private void ClientFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Handled by SelectedClientFilter setter
        }

        private void ApplyFilterButton_Click(object sender, RoutedEventArgs e)
        {
            LoadAccountStatement();
        }

        private void ClearFilterButton_Click(object sender, RoutedEventArgs e)
        {
            FromDate = null;
            ToDate = null;
            SelectedClientFilter = ClientsList.FirstOrDefault(c => c.ID == 0);
            LoadAccountStatement();
        }

        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedSupplier == null || SelectedSupplier.ID == 0)
            {
                MessageBox.Show("الرجاء تحديد مورد لتصدير كشف الحساب.", "خطأ في التصدير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // Create save file dialog
                var saveFileDialog = new SaveFileDialog
                {
                    Filter = "HTML files (*.html)|*.html|CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                    Title = "حفظ كشف حساب المورد",
                    FileName = $"كشف_حساب_المورد_{SelectedSupplier.Name}_{DateTime.Now:dd-MM-yyyy}.html"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    ExportToExcel(saveFileDialog.FileName);
                    MessageBox.Show("تم تصدير كشف الحساب بنجاح!", "تصدير ناجح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportToExcel(string filePath)
        {
            var html = new StringBuilder();

            // HTML Header with styling
            html.AppendLine("<html>");
            html.AppendLine("<head>");
            html.AppendLine("<meta charset='UTF-8'>");
            html.AppendLine("<title>كشف حساب المورد</title>");
            html.AppendLine("<style>");
            html.AppendLine("body { font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; margin: 20px; direction: rtl; }");
            html.AppendLine(".header { background: linear-gradient(135deg, #667eea 0%, #764ba2 100%); color: white; padding: 20px; border-radius: 10px; text-align: center; margin-bottom: 30px; box-shadow: 0 4px 15px rgba(0,0,0,0.1); }");
            html.AppendLine(".header h1 { margin: 0; font-size: 28px; font-weight: bold; }");
            html.AppendLine(".header p { margin: 5px 0; font-size: 16px; opacity: 0.9; }");
            html.AppendLine(".section-title { background: #2C3E50; color: white; padding: 15px; font-size: 18px; font-weight: bold; margin: 30px 0 15px 0; border-radius: 8px; text-align: center; }");
            html.AppendLine("table { width: 100%; border-collapse: collapse; margin: 15px 0; box-shadow: 0 2px 10px rgba(0,0,0,0.1); }");
            html.AppendLine("th { background: #34495E; color: white; padding: 15px 12px; text-align: center; font-weight: bold; font-size: 14px; border: 1px solid #2C3E50; }");
            html.AppendLine("td { padding: 12px; text-align: center; border: 1px solid #DDD; font-size: 13px; }");
            html.AppendLine("tr:nth-child(even) { background-color: #F8F9FA; }");
            html.AppendLine("tr:hover { background-color: #E8F4FD; }");
            html.AppendLine(".text-right { text-align: right !important; font-family: 'Consolas', 'Courier New', monospace; font-weight: bold; }");
            html.AppendLine(".text-left { text-align: left !important; }");
            html.AppendLine(".amount-debit { color: #E74C3C; font-weight: bold; font-family: 'Consolas', 'Courier New', monospace; }");
            html.AppendLine(".amount-credit { color: #27AE60; font-weight: bold; font-family: 'Consolas', 'Courier New', monospace; }");
            html.AppendLine(".total-row { background: linear-gradient(135deg, #f5f7fa 0%, #c3cfe2 100%) !important; font-weight: bold; }");
            html.AppendLine(".total-row td { border: 2px solid #34495E; font-size: 14px; padding: 15px 12px; }");
            html.AppendLine(".summary-box { background: linear-gradient(135deg, #667eea 0%, #764ba2 100%); color: white; padding: 20px; border-radius: 10px; margin: 20px 0; box-shadow: 0 4px 15px rgba(0,0,0,0.1); }");
            html.AppendLine(".summary-item { display: flex; justify-content: space-between; margin: 10px 0; font-size: 16px; }");
            html.AppendLine(".summary-value { font-family: 'Consolas', 'Courier New', monospace; font-weight: bold; font-size: 18px; }");
            html.AppendLine(".page-break { page-break-before: always; }");
            html.AppendLine("</style>");
            html.AppendLine("</head>");
            html.AppendLine("<body>");

            // Header Section
            html.AppendLine("<div class='header'>");
            html.AppendLine("<h1>كشف حساب المورد</h1>");
            html.AppendLine($"<p><strong>المورد:</strong> {SelectedSupplier?.Name}</p>");
            html.AppendLine($"<p><strong>الفترة:</strong> {FromDate?.ToString("dd/MM/yyyy") ?? "غير محدد"} - {ToDate?.ToString("dd/MM/yyyy") ?? "غير محدد"}</p>");
            if (SelectedClientFilter != null && SelectedClientFilter.ID != 0)
            {
                html.AppendLine($"<p><strong>العميل/المشروع:</strong> {SelectedClientFilter.OwnerName}</p>");
            }
            html.AppendLine($"<p><strong>تاريخ التصدير:</strong> {DateTime.Now:dd/MM/yyyy HH:mm:ss}</p>");
            html.AppendLine("</div>");

            using var context = new AppDbContext();

            // Sheet 1: تفاصيل الفواتير والمشتريات
            html.AppendLine("<div class='section-title'>📋 تفاصيل فواتير المشتريات</div>");

            var invoices = context.PurchaseInvoices
                                .Include(pi => pi.Client)
                                .Include(pi => pi.Items)
                                .Where(pi => pi.SupplierOrContractorId == SelectedSupplier.ID);

            // Apply date filters
            if (FromDate.HasValue)
            {
                invoices = invoices.Where(pi => pi.InvoiceDate >= FromDate.Value);
            }
            if (ToDate.HasValue)
            {
                DateTime endDate = ToDate.Value.Date.AddDays(1);
                invoices = invoices.Where(pi => pi.InvoiceDate < endDate);
            }

            // Apply client filter
            if (SelectedClientFilter != null && SelectedClientFilter.ID != 0)
            {
                invoices = invoices.Where(pi => pi.ClientId == SelectedClientFilter.ID);
            }

            decimal totalPurchases = 0;
            var invoicesList = invoices.ToList();

            if (invoicesList.Any())
            {
                html.AppendLine("<table>");
                html.AppendLine("<tr>");
                html.AppendLine("<th>التاريخ</th>");
                html.AppendLine("<th>رقم الفاتورة</th>");
                html.AppendLine("<th>العميل/المشروع</th>");
                html.AppendLine("<th>البند العام</th>");
                html.AppendLine("<th>الصنف/البند</th>");
                html.AppendLine("<th>الوحدة</th>");
                html.AppendLine("<th>الكمية</th>");
                html.AppendLine("<th>السعر</th>");
                html.AppendLine("<th>الإجمالي</th>");
                html.AppendLine("<th>ملاحظات</th>");
                html.AppendLine("</tr>");

                foreach (var invoice in invoicesList)
                {
                    if (invoice.Items.Any())
                    {
                        foreach (var item in invoice.Items)
                        {
                            html.AppendLine("<tr>");
                            html.AppendLine($"<td>{invoice.InvoiceDate:dd/MM/yyyy}</td>");
                            html.AppendLine($"<td class='text-left'>{invoice.InvoiceNumber}</td>");
                            html.AppendLine($"<td class='text-left'>{invoice.Client?.OwnerName ?? "غير محدد"}</td>");
                            html.AppendLine($"<td class='text-left'>{item.GeneralItem ?? "غير محدد"}</td>");
                            html.AppendLine($"<td class='text-left'>{item.ItemDescription}</td>");
                            html.AppendLine($"<td>{item.Unit ?? "غير محدد"}</td>");
                            html.AppendLine($"<td>{(item.Quantity?.ToString("N3") ?? "0")}</td>");
                            html.AppendLine($"<td class='text-right'>{(item.UnitPrice?.ToString("N2") ?? "0.00")}</td>");
                            html.AppendLine($"<td class='text-right amount-debit'>{item.LineTotal:N2}</td>");
                            html.AppendLine($"<td class='text-left'>{item.Notes ?? ""}</td>");
                            html.AppendLine("</tr>");
                        }
                    }
                    else
                    {
                        html.AppendLine("<tr>");
                        html.AppendLine($"<td>{invoice.InvoiceDate:dd/MM/yyyy}</td>");
                        html.AppendLine($"<td class='text-left'>{invoice.InvoiceNumber}</td>");
                        html.AppendLine($"<td class='text-left'>{invoice.Client?.OwnerName ?? "غير محدد"}</td>");
                        html.AppendLine("<td class='text-left'>فاتورة شاملة</td>");
                        html.AppendLine($"<td class='text-left'>{invoice.Notes ?? "غير محدد"}</td>");
                        html.AppendLine("<td>-</td>");
                        html.AppendLine("<td>1</td>");
                        html.AppendLine($"<td class='text-right'>{invoice.TotalAmount:N2}</td>");
                        html.AppendLine($"<td class='text-right amount-debit'>{invoice.TotalAmount:N2}</td>");
                        html.AppendLine($"<td class='text-left'>{invoice.Notes ?? ""}</td>");
                        html.AppendLine("</tr>");
                    }
                    totalPurchases += invoice.TotalAmount;
                }

                html.AppendLine("<tr class='total-row'>");
                html.AppendLine("<td colspan='8'><strong>إجمالي المشتريات</strong></td>");
                html.AppendLine($"<td class='text-right amount-debit'><strong>{totalPurchases:N2}</strong></td>");
                html.AppendLine("<td></td>");
                html.AppendLine("</tr>");
                html.AppendLine("</table>");
            }
            else
            {
                html.AppendLine("<p style='text-align: center; color: #7F8C8D; font-size: 16px; padding: 20px;'>لا توجد فواتير في الفترة المحددة</p>");
            }

            // Page break for second sheet
            html.AppendLine("<div class='page-break'></div>");

            // Sheet 2: تفاصيل المدفوعات
            html.AppendLine("<div class='section-title'>💰 تفاصيل المدفوعات</div>");

            var payments = context.SupplierPayments
                                .Include(sp => sp.PurchaseInvoice)
                                .ThenInclude(pi => pi.Client)
                                .Include(sp => sp.Client)
                                .Where(sp => sp.SupplierOrContractorId == SelectedSupplier.ID);

            // Apply date filters to payments
            if (FromDate.HasValue)
            {
                payments = payments.Where(sp => sp.PaymentDate >= FromDate.Value);
            }
            if (ToDate.HasValue)
            {
                DateTime endDate = ToDate.Value.Date.AddDays(1);
                payments = payments.Where(sp => sp.PaymentDate < endDate);
            }

            // Apply client filter to payments
            if (SelectedClientFilter != null && SelectedClientFilter.ID != 0)
            {
                payments = payments.Where(sp => (sp.PurchaseInvoice != null && sp.PurchaseInvoice.ClientId == SelectedClientFilter.ID) || sp.CustomerId == SelectedClientFilter.ID);
            }

            decimal totalPayments = 0;
            var paymentsList = payments.ToList();

            if (paymentsList.Any())
            {
                html.AppendLine("<table>");
                html.AppendLine("<tr>");
                html.AppendLine("<th>تاريخ الدفعة</th>");
                html.AppendLine("<th>رقم الفاتورة المرتبطة</th>");
                html.AppendLine("<th>العميل/المشروع</th>");
                html.AppendLine("<th>المبلغ المدفوع</th>");
                html.AppendLine("<th>طريقة الدفع</th>");
                html.AppendLine("<th>ملاحظات</th>");
                html.AppendLine("</tr>");

                foreach (var payment in paymentsList)
                {
                    html.AppendLine("<tr>");
                    html.AppendLine($"<td>{payment.PaymentDate:dd/MM/yyyy}</td>");
                    html.AppendLine($"<td class='text-left'>{payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد"}</td>");
                    html.AppendLine($"<td class='text-left'>{payment.Client?.OwnerName ?? (payment.PurchaseInvoice?.Client?.OwnerName ?? "غير محدد")}</td>");
                    html.AppendLine($"<td class='text-right amount-credit'>{payment.Amount:N2}</td>");
                    html.AppendLine($"<td>{payment.PaymentMethod ?? "غير محدد"}</td>");
                    html.AppendLine($"<td class='text-left'>{payment.Notes ?? ""}</td>");
                    html.AppendLine("</tr>");
                    totalPayments += payment.Amount;
                }

                html.AppendLine("<tr class='total-row'>");
                html.AppendLine("<td colspan='3'><strong>إجمالي المدفوعات</strong></td>");
                html.AppendLine($"<td class='text-right amount-credit'><strong>{totalPayments:N2}</strong></td>");
                html.AppendLine("<td colspan='2'></td>");
                html.AppendLine("</tr>");
                html.AppendLine("</table>");
            }
            else
            {
                html.AppendLine("<p style='text-align: center; color: #7F8C8D; font-size: 16px; padding: 20px;'>لا توجد مدفوعات في الفترة المحددة</p>");
            }

            // Final Summary
            html.AppendLine("<div class='summary-box'>");
            html.AppendLine("<h2 style='text-align: center; margin-top: 0;'>📊 ملخص الحساب النهائي</h2>");
            html.AppendLine("<div class='summary-item'>");
            html.AppendLine("<span>إجمالي المشتريات (مدين):</span>");
            html.AppendLine($"<span class='summary-value'>{totalPurchases:N2} ج.م</span>");
            html.AppendLine("</div>");
            html.AppendLine("<div class='summary-item'>");
            html.AppendLine("<span>إجمالي المدفوعات (دائن):</span>");
            html.AppendLine($"<span class='summary-value'>{totalPayments:N2} ج.م</span>");
            html.AppendLine("</div>");
            html.AppendLine("<div class='summary-item' style='border-top: 2px solid white; padding-top: 15px; margin-top: 15px;'>");
            html.AppendLine("<span>الرصيد المستحق:</span>");
            html.AppendLine($"<span class='summary-value' style='font-size: 20px;'>{(totalPurchases - totalPayments):N2} ج.م</span>");
            html.AppendLine("</div>");
            html.AppendLine($"<p style='text-align: center; margin: 20px 0 0 0; opacity: 0.8;'>تاريخ المراجعة: {DateTime.Now:dd/MM/yyyy HH:mm:ss}</p>");
            html.AppendLine("</div>");

            html.AppendLine("</body>");
            html.AppendLine("</html>");

            // Save as HTML file that can be opened in Excel
            File.WriteAllText(filePath, html.ToString(), Encoding.UTF8);
        }

        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedSupplier == null || SelectedSupplier.ID == 0)
            {
                MessageBox.Show("الرجاء تحديد مورد لطباعة كشف الحساب.", "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // Generate HTML content for printing (same as export)
                var html = GeneratePrintHTML();
                
                // Create temporary HTML file for printing
                var tempPath = Path.Combine(Path.GetTempPath(), $"كشف_حساب_المورد_{SelectedSupplier.Name}_{DateTime.Now:dd-MM-yyyy_HH-mm-ss}.html");
                File.WriteAllText(tempPath, html.ToString(), Encoding.UTF8);
                
                // Open in default browser for printing
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = tempPath,
                    UseShellExecute = true
                });
                
                MessageBox.Show("تم فتح كشف الحساب في المتصفح للطباعة. يمكنك استخدام Ctrl+P للطباعة.", "فتح للطباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في الطباعة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private string GeneratePrintHTML()
        {
            var html = new StringBuilder();

            // HTML Header with styling (same as export)
            html.AppendLine("<html>");
            html.AppendLine("<head>");
            html.AppendLine("<meta charset='UTF-8'>");
            html.AppendLine("<title>كشف حساب المورد</title>");
            html.AppendLine("<style>");
            html.AppendLine("@media print {");
            html.AppendLine("body { margin: 0.5in; }");
            html.AppendLine(".page-break { page-break-before: always; }");
            html.AppendLine("}");
            html.AppendLine("body { font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; margin: 20px; direction: rtl; }");
            html.AppendLine(".header { background: linear-gradient(135deg, #667eea 0%, #764ba2 100%); color: white; padding: 20px; border-radius: 10px; text-align: center; margin-bottom: 30px; box-shadow: 0 4px 15px rgba(0,0,0,0.1); }");
            html.AppendLine(".header h1 { margin: 0; font-size: 28px; font-weight: bold; }");
            html.AppendLine(".header p { margin: 5px 0; font-size: 16px; opacity: 0.9; }");
            html.AppendLine(".section-title { background: #2C3E50; color: white; padding: 15px; font-size: 18px; font-weight: bold; margin: 30px 0 15px 0; border-radius: 8px; text-align: center; }");
            html.AppendLine("table { width: 100%; border-collapse: collapse; margin: 15px 0; box-shadow: 0 2px 10px rgba(0,0,0,0.1); }");
            html.AppendLine("th { background: #34495E; color: white; padding: 15px 12px; text-align: center; font-weight: bold; font-size: 14px; border: 1px solid #2C3E50; }");
            html.AppendLine("td { padding: 12px; text-align: center; border: 1px solid #DDD; font-size: 13px; }");
            html.AppendLine("tr:nth-child(even) { background-color: #F8F9FA; }");
            html.AppendLine("tr:hover { background-color: #E8F4FD; }");
            html.AppendLine(".text-right { text-align: right !important; font-family: 'Consolas', 'Courier New', monospace; font-weight: bold; }");
            html.AppendLine(".text-left { text-align: left !important; }");
            html.AppendLine(".amount-debit { color: #E74C3C; font-weight: bold; font-family: 'Consolas', 'Courier New', monospace; }");
            html.AppendLine(".amount-credit { color: #27AE60; font-weight: bold; font-family: 'Consolas', 'Courier New', monospace; }");
            html.AppendLine(".total-row { background: linear-gradient(135deg, #f5f7fa 0%, #c3cfe2 100%) !important; font-weight: bold; }");
            html.AppendLine(".total-row td { border: 2px solid #34495E; font-size: 14px; padding: 15px 12px; }");
            html.AppendLine(".summary-box { background: linear-gradient(135deg, #667eea 0%, #764ba2 100%); color: white; padding: 20px; border-radius: 10px; margin: 20px 0; box-shadow: 0 4px 15px rgba(0,0,0,0.1); }");
            html.AppendLine(".summary-item { display: flex; justify-content: space-between; margin: 10px 0; font-size: 16px; }");
            html.AppendLine(".summary-value { font-family: 'Consolas', 'Courier New', monospace; font-weight: bold; font-size: 18px; }");
            html.AppendLine("</style>");
            html.AppendLine("</head>");
            html.AppendLine("<body>");

            // Header Section
            html.AppendLine("<div class='header'>");
            html.AppendLine("<h1>كشف حساب المورد</h1>");
            html.AppendLine($"<p><strong>المورد:</strong> {SelectedSupplier?.Name}</p>");
            html.AppendLine($"<p><strong>الفترة:</strong> {FromDate?.ToString("dd/MM/yyyy") ?? "غير محدد"} - {ToDate?.ToString("dd/MM/yyyy") ?? "غير محدد"}</p>");
            if (SelectedClientFilter != null && SelectedClientFilter.ID != 0)
            {
                html.AppendLine($"<p><strong>العميل/المشروع:</strong> {SelectedClientFilter.OwnerName}</p>");
            }
            html.AppendLine($"<p><strong>تاريخ الطباعة:</strong> {DateTime.Now:dd/MM/yyyy HH:mm:ss}</p>");
            html.AppendLine("</div>");

            using var context = new AppDbContext();

            // Sheet 1: تفاصيل الفواتير والمشتريات
            html.AppendLine("<div class='section-title'>📋 تفاصيل فواتير المشتريات</div>");

            var invoices = context.PurchaseInvoices
                                .Include(pi => pi.Client)
                                .Include(pi => pi.Items)
                                .Where(pi => pi.SupplierOrContractorId == SelectedSupplier.ID);

            // Apply date filters
            if (FromDate.HasValue)
            {
                invoices = invoices.Where(pi => pi.InvoiceDate >= FromDate.Value);
            }
            if (ToDate.HasValue)
            {
                DateTime endDate = ToDate.Value.Date.AddDays(1);
                invoices = invoices.Where(pi => pi.InvoiceDate < endDate);
            }

            // Apply client filter
            if (SelectedClientFilter != null && SelectedClientFilter.ID != 0)
            {
                invoices = invoices.Where(pi => pi.ClientId == SelectedClientFilter.ID);
            }

            decimal totalPurchases = 0;
            var invoicesList = invoices.ToList();

            if (invoicesList.Any())
            {
                html.AppendLine("<table>");
                html.AppendLine("<tr>");
                html.AppendLine("<th>التاريخ</th>");
                html.AppendLine("<th>رقم الفاتورة</th>");
                html.AppendLine("<th>العميل/المشروع</th>");
                html.AppendLine("<th>البند العام</th>");
                html.AppendLine("<th>الصنف/البند</th>");
                html.AppendLine("<th>الوحدة</th>");
                html.AppendLine("<th>الكمية</th>");
                html.AppendLine("<th>السعر</th>");
                html.AppendLine("<th>الإجمالي</th>");
                html.AppendLine("<th>ملاحظات</th>");
                html.AppendLine("</tr>");

                foreach (var invoice in invoicesList)
                {
                    if (invoice.Items.Any())
                    {
                        foreach (var item in invoice.Items)
                        {
                            html.AppendLine("<tr>");
                            html.AppendLine($"<td>{invoice.InvoiceDate:dd/MM/yyyy}</td>");
                            html.AppendLine($"<td class='text-left'>{invoice.InvoiceNumber}</td>");
                            html.AppendLine($"<td class='text-left'>{invoice.Client?.OwnerName ?? "غير محدد"}</td>");
                            html.AppendLine($"<td class='text-left'>{item.GeneralItem ?? "غير محدد"}</td>");
                            html.AppendLine($"<td class='text-left'>{item.ItemDescription}</td>");
                            html.AppendLine($"<td>{item.Unit ?? "غير محدد"}</td>");
                            html.AppendLine($"<td>{(item.Quantity?.ToString("N3") ?? "0")}</td>");
                            html.AppendLine($"<td class='text-right'>{(item.UnitPrice?.ToString("N2") ?? "0.00")}</td>");
                            html.AppendLine($"<td class='text-right amount-debit'>{item.LineTotal:N2}</td>");
                            html.AppendLine($"<td class='text-left'>{item.Notes ?? ""}</td>");
                            html.AppendLine("</tr>");
                        }
                    }
                    else
                    {
                        html.AppendLine("<tr>");
                        html.AppendLine($"<td>{invoice.InvoiceDate:dd/MM/yyyy}</td>");
                        html.AppendLine($"<td class='text-left'>{invoice.InvoiceNumber}</td>");
                        html.AppendLine($"<td class='text-left'>{invoice.Client?.OwnerName ?? "غير محدد"}</td>");
                        html.AppendLine("<td class='text-left'>فاتورة شاملة</td>");
                        html.AppendLine($"<td class='text-left'>{invoice.Notes ?? "غير محدد"}</td>");
                        html.AppendLine("<td>-</td>");
                        html.AppendLine("<td>1</td>");
                        html.AppendLine($"<td class='text-right'>{invoice.TotalAmount:N2}</td>");
                        html.AppendLine($"<td class='text-right amount-debit'>{invoice.TotalAmount:N2}</td>");
                        html.AppendLine($"<td class='text-left'>{invoice.Notes ?? ""}</td>");
                        html.AppendLine("</tr>");
                    }
                    totalPurchases += invoice.TotalAmount;
                }

                html.AppendLine("<tr class='total-row'>");
                html.AppendLine("<td colspan='8'><strong>إجمالي المشتريات</strong></td>");
                html.AppendLine($"<td class='text-right amount-debit'><strong>{totalPurchases:N2}</strong></td>");
                html.AppendLine("<td></td>");
                html.AppendLine("</tr>");
                html.AppendLine("</table>");
            }
            else
            {
                html.AppendLine("<p style='text-align: center; color: #7F8C8D; font-size: 16px; padding: 20px;'>لا توجد فواتير في الفترة المحددة</p>");
            }

            // Page break for second sheet
            html.AppendLine("<div class='page-break'></div>");

            // Sheet 2: تفاصيل المدفوعات
            html.AppendLine("<div class='section-title'>💰 تفاصيل المدفوعات</div>");

            var payments = context.SupplierPayments
                                .Include(sp => sp.PurchaseInvoice)
                                .ThenInclude(pi => pi.Client)
                                .Include(sp => sp.Client)
                                .Where(sp => sp.SupplierOrContractorId == SelectedSupplier.ID);

            // Apply date filters to payments
            if (FromDate.HasValue)
            {
                payments = payments.Where(sp => sp.PaymentDate >= FromDate.Value);
            }
            if (ToDate.HasValue)
            {
                DateTime endDate = ToDate.Value.Date.AddDays(1);
                payments = payments.Where(sp => sp.PaymentDate < endDate);
            }

            // Apply client filter to payments
            if (SelectedClientFilter != null && SelectedClientFilter.ID != 0)
            {
                payments = payments.Where(sp => (sp.PurchaseInvoice != null && sp.PurchaseInvoice.ClientId == SelectedClientFilter.ID) || sp.CustomerId == SelectedClientFilter.ID);
            }

            decimal totalPayments = 0;
            var paymentsList = payments.ToList();

            if (paymentsList.Any())
            {
                html.AppendLine("<table>");
                html.AppendLine("<tr>");
                html.AppendLine("<th>تاريخ الدفعة</th>");
                html.AppendLine("<th>رقم الفاتورة المرتبطة</th>");
                html.AppendLine("<th>العميل/المشروع</th>");
                html.AppendLine("<th>المبلغ المدفوع</th>");
                html.AppendLine("<th>طريقة الدفع</th>");
                html.AppendLine("<th>ملاحظات</th>");
                html.AppendLine("</tr>");

                foreach (var payment in paymentsList)
                {
                    html.AppendLine("<tr>");
                    html.AppendLine($"<td>{payment.PaymentDate:dd/MM/yyyy}</td>");
                    html.AppendLine($"<td class='text-left'>{payment.PurchaseInvoice?.InvoiceNumber ?? "غير محدد"}</td>");
                    html.AppendLine($"<td class='text-left'>{payment.Client?.OwnerName ?? (payment.PurchaseInvoice?.Client?.OwnerName ?? "غير محدد")}</td>");
                    html.AppendLine($"<td class='text-right amount-credit'>{payment.Amount:N2}</td>");
                    html.AppendLine($"<td>{payment.PaymentMethod ?? "غير محدد"}</td>");
                    html.AppendLine($"<td class='text-left'>{payment.Notes ?? ""}</td>");
                    html.AppendLine("</tr>");
                    totalPayments += payment.Amount;
                }

                html.AppendLine("<tr class='total-row'>");
                html.AppendLine("<td colspan='3'><strong>إجمالي المدفوعات</strong></td>");
                html.AppendLine($"<td class='text-right amount-credit'><strong>{totalPayments:N2}</strong></td>");
                html.AppendLine("<td colspan='2'></td>");
                html.AppendLine("</tr>");
                html.AppendLine("</table>");
            }
            else
            {
                html.AppendLine("<p style='text-align: center; color: #7F8C8D; font-size: 16px; padding: 20px;'>لا توجد مدفوعات في الفترة المحددة</p>");
            }

            // Final Summary
            html.AppendLine("<div class='summary-box'>");
            html.AppendLine("<h2 style='text-align: center; margin-top: 0;'>📊 ملخص الحساب النهائي</h2>");
            html.AppendLine("<div class='summary-item'>");
            html.AppendLine("<span>إجمالي المشتريات (مدين):</span>");
            html.AppendLine($"<span class='summary-value'>{totalPurchases:N2} ج.م</span>");
            html.AppendLine("</div>");
            html.AppendLine("<div class='summary-item'>");
            html.AppendLine("<span>إجمالي المدفوعات (دائن):</span>");
            html.AppendLine($"<span class='summary-value'>{totalPayments:N2} ج.م</span>");
            html.AppendLine("</div>");
            html.AppendLine("<div class='summary-item' style='border-top: 2px solid white; padding-top: 15px; margin-top: 15px;'>");
            html.AppendLine("<span>الرصيد المستحق:</span>");
            html.AppendLine($"<span class='summary-value' style='font-size: 20px;'>{(totalPurchases - totalPayments):N2} ج.م</span>");
            html.AppendLine("</div>");
            html.AppendLine($"<p style='text-align: center; margin: 20px 0 0 0; opacity: 0.8;'>تاريخ المراجعة: {DateTime.Now:dd/MM/yyyy HH:mm:ss}</p>");
            html.AppendLine("</div>");

            html.AppendLine("</body>");
            html.AppendLine("</html>");

            return html.ToString();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            Window.GetWindow(this)?.Hide();
            HomePage homePage = new HomePage();
            homePage.Show();
            Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }
    }

    public class AccountEntry : INotifyPropertyChanged
    {
        private decimal _debit;
        private decimal _credit;
        private decimal _balance;

        public DateTime Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string? InvoiceNumber { get; set; }
        public string? ClientName { get; set; }

        public decimal Debit
        {
            get => _debit;
            set
            {
                if (_debit != value)
                {
                    _debit = value;
                    OnPropertyChanged();
                }
            }
        }

        public decimal Credit
        {
            get => _credit;
            set
            {
                if (_credit != value)
                {
                    _credit = value;
                    OnPropertyChanged();
                }
            }
        }

        public decimal Balance
        {
            get => _balance;
            set
            {
                if (_balance != value)
                {
                    _balance = value;
                    OnPropertyChanged();
                }
            }
        }

        public string Type { get; set; } = string.Empty;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}