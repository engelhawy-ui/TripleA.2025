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

                foreach (var client in clients)
                {
                    decimal totalIncome = _context.Transactions
                        .Where(t => t.ClientId == client.ID && t.Type == TransactionType.Income)
                        .Sum(t => t.Amount);

                    decimal totalExpense = _context.Transactions
                        .Where(t => t.ClientId == client.ID && (t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase))
                        .Sum(t => t.Amount);

                    decimal balance = totalIncome - totalExpense;

                    _clientsSummaries.Add(new ClientSummary
                    {
                        OwnerName = client.OwnerName,
                        TotalIncome = totalIncome,
                        TotalExpense = totalExpense,
                        Balance = balance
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
                : _clientsSummaries.Where(c => c.OwnerName.Contains(searchText, StringComparison.OrdinalIgnoreCase));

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
            PrintDialog printDialog = new PrintDialog();
            if (printDialog.ShowDialog() == true)
            {
                // إنشاء Grid للطباعة
                Grid printGrid = new Grid();
                printGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                printGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                // إعداد DataGrid للطباعة
                DataGrid printDataGrid = new DataGrid
                {
                    ItemsSource = ClientsDataGrid.ItemsSource,
                    FlowDirection = FlowDirection.RightToLeft,
                    AutoGenerateColumns = false,
                    Margin = new Thickness(10),
                    Width = printDialog.PrintableAreaWidth - 40, // تقليل العرض لتجنب القطع
                    HorizontalAlignment = HorizontalAlignment.Left,
                    FontSize = 10 // تقليل حجم الخط لضمان ملاءمة النصوص
                };

                // إعداد الأعمدة بعرض ثابت لتجنب قطع النصوص
                printDataGrid.Columns.Add(new DataGridTextColumn
                {
                    Header = "اسم العميل",
                    Binding = new System.Windows.Data.Binding("OwnerName"),
                    Width = 300 // عرض أكبر لاسم العميل
                });
                printDataGrid.Columns.Add(new DataGridTextColumn
                {
                    Header = "الوارد",
                    Binding = new System.Windows.Data.Binding("TotalIncome") { StringFormat = "N2" },
                    Width = 120
                });
                printDataGrid.Columns.Add(new DataGridTextColumn
                {
                    Header = "المنصرف",
                    Binding = new System.Windows.Data.Binding("TotalExpense") { StringFormat = "N2" },
                    Width = 120
                });
                printDataGrid.Columns.Add(new DataGridTextColumn
                {
                    Header = "الرصيد",
                    Binding = new System.Windows.Data.Binding("Balance") { StringFormat = "N2" },
                    Width = 120
                });

                Grid.SetRow(printDataGrid, 0);
                printGrid.Children.Add(printDataGrid);

                // إضافة الإجماليات أسفل الجدول
                StackPanel totalsPanel = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(10, 5, 10, 10)
                };
                totalsPanel.Children.Add(new TextBlock
                {
                    Text = $"إجمالي الوارد: {TotalIncomeText.Text}",
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 0, 5),
                    FlowDirection = FlowDirection.RightToLeft
                });
                totalsPanel.Children.Add(new TextBlock
                {
                    Text = $"إجمالي المنصرف: {TotalExpenseText.Text}",
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 0, 5),
                    FlowDirection = FlowDirection.RightToLeft
                });
                totalsPanel.Children.Add(new TextBlock
                {
                    Text = $"الرصيد الكلي: {TotalBalanceText.Text}",
                    FontWeight = FontWeights.Bold,
                    FlowDirection = FlowDirection.RightToLeft
                });

                Grid.SetRow(totalsPanel, 1);
                printGrid.Children.Add(totalsPanel);

                // ضبط أبعاد الـ Grid للطباعة
                printGrid.Measure(new Size(printDialog.PrintableAreaWidth, double.PositiveInfinity));
                printGrid.Arrange(new Rect(new Point(0, 0), printGrid.DesiredSize));

                printDialog.PrintVisual(printGrid, "ملخص أرصدة العملاء");
            }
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

        private void ExportPdf_Click(object sender, RoutedEventArgs e)
        {
            // Use Excel export instead of PDF to avoid font issues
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

                        // Add title
                        worksheet.Cell(row, 1).Value = "ملخص العملاء";
                        worksheet.Cell(row, 1).Style.Font.Bold = true;
                        worksheet.Cell(row, 1).Style.Font.FontSize = 16;
                        worksheet.Range(row, 1, row, 4).Merge();
                        worksheet.Range(row, 1, row, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        row += 2;

                        // Add date
                        worksheet.Cell(row, 1).Value = $"التاريخ: {DateTime.Now:yyyy/MM/dd HH:mm:ss}";
                        worksheet.Cell(row, 1).Style.Font.Bold = true;
                        worksheet.Range(row, 1, row, 4).Merge();
                        row += 2;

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

                        // Add empty row
                        row += 2;

                        // إضافة الإجماليات
                        worksheet.Cell(row, 1).Value = "الإجماليات";
                        worksheet.Cell(row, 1).Style.Font.Bold = true;
                        worksheet.Cell(row, 1).Style.Font.FontSize = 14;
                        worksheet.Range(row, 1, row, 4).Merge();
                        worksheet.Range(row, 1, row, 4).Style.Fill.BackgroundColor = XLColor.FromHtml("#ADD8E6"); // أزرق فاتح
                        worksheet.Range(row, 1, row, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        row += 2;

                        worksheet.Cell(row, 1).Value = "إجمالي الوارد:";
                        worksheet.Cell(row, 2).Value = _filteredSummaries.Sum(c => c.TotalIncome);
                        worksheet.Cell(row, 1).Style.Font.Bold = true;
                        worksheet.Cell(row, 2).Style.Font.Bold = true;
                        row++;
                        worksheet.Cell(row, 1).Value = "إجمالي المنصرف:";
                        worksheet.Cell(row, 2).Value = _filteredSummaries.Sum(c => c.TotalExpense);
                        worksheet.Cell(row, 1).Style.Font.Bold = true;
                        worksheet.Cell(row, 2).Style.Font.Bold = true;
                        row++;
                        worksheet.Cell(row, 1).Value = "الرصيد الكلي:";
                        worksheet.Cell(row, 2).Value = _filteredSummaries.Sum(c => c.Balance);
                        worksheet.Cell(row, 1).Style.Font.Bold = true;
                        worksheet.Cell(row, 2).Style.Font.Bold = true;

                        var totalsRange = worksheet.Range(row - 2, 1, row, 4);
                        totalsRange.Style.Font.Bold = true;
                        totalsRange.Style.Font.FontSize = 12;
                        totalsRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        totalsRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                        totalsRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;

                        // ضبط عرض الأعمدة
                        worksheet.Columns().AdjustToContents();

                        workbook.SaveAs(saveDialog.FileName);
                    }

                    // Try to open the Excel file
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = saveDialog.FileName,
                            UseShellExecute = true
                        });
                    }
                    catch
                    {
                        // If can't open, just show success message
                    }

                    MessageBox.Show("تم تصدير التقرير إلى Excel بنجاح!\n\nملاحظة: تم استخدام Excel بدلاً من PDF لتجنب مشاكل الخطوط العربية.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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
            public decimal TotalIncome { get; set; }
            public decimal TotalExpense { get; set; }
            public decimal Balance { get; set; }
        }
    }
}