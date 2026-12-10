using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using ClosedXML.Excel;
using System.IO;
using Microsoft.Win32;

namespace SimpleAccountingAppNew
{
    public partial class ClientsSummaryPage : Window, ICompanyInfoContainer
    {
        private readonly AppDbContext _context;
        private ObservableCollection<ClientSummary> _clientsSummaries = new ObservableCollection<ClientSummary>();
        private ObservableCollection<ClientSummary> _filteredSummaries = new ObservableCollection<ClientSummary>();

        public ClientsSummaryPage()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            ClientsDataGrid.ItemsSource = _filteredSummaries;
            LoadData();
            RefreshCompanyInfo();

            this.Closing += ClientsSummaryPage_Closing;
        }

        private void ClientsSummaryPage_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            DbContextManager.DisposeSharedContext();
        }

        public void RefreshCompanyInfo()
        {
            try
            {
                if (SettingsManager.CurrentSettings != null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.CompanyName))
                {
                    this.Title = $"ملخص العملاء - {SettingsManager.CurrentSettings.CompanyName}";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error refreshing company info: {ex.Message}");
            }
        }

        private void LoadData()
        {
            try
            {
                var clients = _context.Clients.OrderBy(c => c.OwnerName).ToList();
                _clientsSummaries.Clear();

                // تجميع واحد بدل استعلامين لكل عميل — نفس التعريف والأرقام:
                // الوارد = Income، المنصرف = Expense + CostOfPurchase
                var incomeByClient = _context.Transactions
                    .Where(t => t.ClientId != null && t.Type == TransactionType.Income)
                    .GroupBy(t => t.ClientId)
                    .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                    .ToList()
                    .ToDictionary(x => x.ClientId, x => x.Total);
                var expenseByClient = _context.Transactions
                    .Where(t => t.ClientId != null &&
                                (t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase))
                    .GroupBy(t => t.ClientId)
                    .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                    .ToList()
                    .ToDictionary(x => x.ClientId, x => x.Total);

                foreach (var client in clients)
                {
                    decimal totalIncome = incomeByClient.TryGetValue(client.ID, out var inc) ? inc : 0m;
                    decimal totalExpense = expenseByClient.TryGetValue(client.ID, out var exp) ? exp : 0m;

                    _clientsSummaries.Add(new ClientSummary
                    {
                        OwnerName = client.OwnerName ?? string.Empty,
                        ClientCode = client.ClientCode ?? string.Empty,
                        PieceNumber = client.PieceNumber ?? string.Empty,
                        TotalIncome = totalIncome,
                        TotalExpense = totalExpense,
                        Balance = totalIncome - totalExpense
                    });
                }

                ApplyFilter(string.Empty);
                CalculateTotals();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ApplyFilter(string searchText)
        {
            _filteredSummaries.Clear();
            var filtered = string.IsNullOrWhiteSpace(searchText)
                ? _clientsSummaries
                : _clientsSummaries.Where(c =>
                    c.OwnerName.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                    c.ClientCode.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                    c.PieceNumber.Contains(searchText, StringComparison.OrdinalIgnoreCase));

            foreach (var item in filtered)
            {
                _filteredSummaries.Add(item);
            }
        }

        private void CalculateTotals()
        {
            decimal totalIncome = _filteredSummaries.Sum(c => c.TotalIncome);
            decimal totalExpense = _filteredSummaries.Sum(c => c.TotalExpense);
            decimal totalBalance = _filteredSummaries.Sum(c => c.Balance);

            DisplayedCountText.Text = $"المعروض: {_filteredSummaries.Count} من {_clientsSummaries.Count} عميل — الإجماليات للمعروض";
            TotalIncomeText.Text = $"{totalIncome:N2}";
            TotalExpenseText.Text = $"{totalExpense:N2}";
            TotalBalanceText.Text = $"{totalBalance:N2}";
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter(SearchTextBox.Text);
            CalculateTotals();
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
            // طباعة متعددة الصفحات عبر FlowDocument — الطريقة القديمة
            // (PrintVisual) كانت تقصّ الجدول عند أول صفحة فتضيع بقية العملاء.
            var printDialog = new PrintDialog();
            if (printDialog.ShowDialog() != true)
                return;

            var document = new System.Windows.Documents.FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 11,
                PagePadding = new Thickness(40),
                ColumnWidth = printDialog.PrintableAreaWidth - 80
            };

            document.Blocks.Add(new System.Windows.Documents.Paragraph(
                new System.Windows.Documents.Run($"ملخص أرصدة العملاء — {DateTime.Today:dd/MM/yyyy}"))
            {
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center
            });

            var table = new System.Windows.Documents.Table { CellSpacing = 0 };
            table.Columns.Add(new System.Windows.Documents.TableColumn { Width = new GridLength(3, GridUnitType.Star) });
            table.Columns.Add(new System.Windows.Documents.TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            table.Columns.Add(new System.Windows.Documents.TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            table.Columns.Add(new System.Windows.Documents.TableColumn { Width = new GridLength(1, GridUnitType.Star) });

            System.Windows.Documents.TableCell Cell(string text, bool bold = false)
            {
                var paragraph = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(text))
                {
                    Margin = new Thickness(4, 2, 4, 2),
                    FontWeight = bold ? FontWeights.Bold : FontWeights.Normal
                };
                return new System.Windows.Documents.TableCell(paragraph)
                {
                    BorderBrush = System.Windows.Media.Brushes.LightGray,
                    BorderThickness = new Thickness(0.5)
                };
            }

            var headerRow = new System.Windows.Documents.TableRow();
            headerRow.Cells.Add(Cell("اسم العميل", true));
            headerRow.Cells.Add(Cell("الوارد", true));
            headerRow.Cells.Add(Cell("المنصرف", true));
            headerRow.Cells.Add(Cell("الرصيد الحالي", true));
            var headerGroup = new System.Windows.Documents.TableRowGroup();
            headerGroup.Rows.Add(headerRow);
            table.RowGroups.Add(headerGroup);

            var bodyGroup = new System.Windows.Documents.TableRowGroup();
            foreach (var client in _filteredSummaries)
            {
                var row = new System.Windows.Documents.TableRow();
                row.Cells.Add(Cell(client.OwnerName));
                row.Cells.Add(Cell($"{client.TotalIncome:N2}"));
                row.Cells.Add(Cell($"{client.TotalExpense:N2}"));
                row.Cells.Add(Cell($"{client.Balance:N2}"));
                bodyGroup.Rows.Add(row);
            }
            table.RowGroups.Add(bodyGroup);
            document.Blocks.Add(table);

            document.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(
                $"إجمالي الوارد: {TotalIncomeText.Text}   |   إجمالي المنصرف: {TotalExpenseText.Text}   |   الرصيد الكلي: {TotalBalanceText.Text}"))
            {
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 12, 0, 0)
            });

            var paginator = ((System.Windows.Documents.IDocumentPaginatorSource)document).DocumentPaginator;
            printDialog.PrintDocument(paginator, "ملخص أرصدة العملاء");
        }

        private void ExportExcel_Click(object sender, RoutedEventArgs e)
        {
            var saveDialog = new SaveFileDialog { Filter = "Excel Files (*.xlsx)|*.xlsx", FileName = $"ملخص_عملاء_{DateTime.Now:yyyyMMdd}.xlsx" };
            if (saveDialog.ShowDialog() == true)
            {
                try
                {
                    using (var workbook = new XLWorkbook())
                    {
                        var worksheet = workbook.Worksheets.Add("ملخص العملاء");
                        worksheet.RightToLeft = true;
                        int row = 1;

                        // تنسيق الرأس
                        worksheet.Cell(row, 1).Value = "اسم العميل";
                        worksheet.Cell(row, 2).Value = "الوارد";
                        worksheet.Cell(row, 3).Value = "المنصرف";
                        worksheet.Cell(row, 4).Value = "الرصيد الحالي";
                        var headerRange = worksheet.Range(row, 1, row, 4);
                        headerRange.Style.Font.Bold = true;
                        headerRange.Style.Font.FontSize = 12;
                        headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#D3D3D3"); // رمادي فاتح
                        headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        headerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                        headerRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;

                        // إضافة البيانات
                        foreach (var client in _filteredSummaries)
                        {
                            row++;
                            worksheet.Cell(row, 1).Value = client.OwnerName;
                            worksheet.Cell(row, 2).Value = client.TotalIncome;
                            worksheet.Cell(row, 3).Value = client.TotalExpense;
                            worksheet.Cell(row, 4).Value = client.Balance;
                            var dataRange = worksheet.Range(row, 1, row, 4);
                            dataRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                            dataRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                            dataRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                            if (client.Balance < 0)
                            {
                                worksheet.Cell(row, 4).Style.Fill.BackgroundColor = XLColor.FromHtml("#FFE4E1"); // زهري فاتح للأرصدة السلبية
                            }
                        }

                        // إضافة الإجماليات
                        row += 2;
                        worksheet.Cell(row, 1).Value = "إجمالي الوارد:";
                        worksheet.Cell(row, 2).Value = _filteredSummaries.Sum(c => c.TotalIncome);
                        row++;
                        worksheet.Cell(row, 1).Value = "إجمالي المنصرف:";
                        worksheet.Cell(row, 2).Value = _filteredSummaries.Sum(c => c.TotalExpense);
                        row++;
                        worksheet.Cell(row, 1).Value = "الرصيد الكلي:";
                        worksheet.Cell(row, 2).Value = _filteredSummaries.Sum(c => c.Balance);
                        var totalsRange = worksheet.Range(row - 2, 1, row, 4);
                        totalsRange.Style.Font.Bold = true;
                        totalsRange.Style.Font.FontSize = 12;
                        totalsRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#ADD8E6"); // أزرق فاتح
                        totalsRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        totalsRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                        totalsRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;

                        // ضبط عرض الأعمدة
                        worksheet.Columns().AdjustToContents();

                        workbook.SaveAs(saveDialog.FileName);
                    }
                    MessageBox.Show("تم التصدير إلى Excel بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // كلاس مساعد لعرض البيانات في DataGrid
        public class ClientSummary
        {
            public string OwnerName { get; set; } = string.Empty;
            public string ClientCode { get; set; } = string.Empty;
            public string PieceNumber { get; set; } = string.Empty;
            public decimal TotalIncome { get; set; }
            public decimal TotalExpense { get; set; }
            public decimal Balance { get; set; }
        }
    }
}