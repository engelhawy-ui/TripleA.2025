using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Text;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public class ProfessionalReportPrinter
    {
        public static void PrintProfessionalReport(string reportTitle, string reportContent, string reportType = "General")
        {
            try
            {
                var printDialog = new PrintDialog();
                if (printDialog.ShowDialog() == true)
                {
                    // Create A4 formatted document
                    var flowDocument = CreateA4Document(reportTitle, reportContent, reportType);
                    
                    var paginator = ((IDocumentPaginatorSource)flowDocument).DocumentPaginator;
                    printDialog.PrintDocument(paginator, reportTitle);
                    
                    MessageBox.Show("تم طباعة التقرير بنجاح!", "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في الطباعة: {ex.Message}", "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static FlowDocument CreateA4Document(string title, string content, string reportType)
        {
            var document = new FlowDocument
            {
                PagePadding = new Thickness(40), // A4 margins
                ColumnWidth = 700, // A4 width
                FontFamily = new FontFamily("Calibri"),
                FontSize = 10
            };

            // Excel-like Header Section with table formatting
            var headerTable = new Table { CellSpacing = 0, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Colors.Black) };
            headerTable.Columns.Add(new TableColumn { Width = new GridLength(200) });
            headerTable.Columns.Add(new TableColumn { Width = new GridLength(300) });
            headerTable.Columns.Add(new TableColumn { Width = new GridLength(200) });

            // Header Row with Excel-like styling
            var headerRow = new TableRow();
            headerRow.Cells.Add(CreateExcelCell("المكتب المحاسبي", new FontFamily("Calibri"), 12, FontWeights.Bold, Colors.White, new SolidColorBrush(Colors.DarkBlue)));
            headerRow.Cells.Add(CreateExcelCell(title, new FontFamily("Calibri"), 14, FontWeights.Bold, Colors.White, new SolidColorBrush(Colors.DarkBlue)));
            headerRow.Cells.Add(CreateExcelCell($"المستخدم: {GetCurrentUser()}", new FontFamily("Calibri"), 9, FontWeights.Normal, Colors.White, new SolidColorBrush(Colors.DarkBlue)));
            headerTable.RowGroups.Add(new TableRowGroup());
            headerTable.RowGroups[0].Rows.Add(headerRow);

            // Date Row with Excel-like styling
            var dateRow = new TableRow();
            dateRow.Cells.Add(CreateExcelCell("", new FontFamily("Calibri"), 9, FontWeights.Normal, Colors.White, new SolidColorBrush(Colors.DarkBlue)));
            dateRow.Cells.Add(CreateExcelCell($"التاريخ: {DateTime.Now:dd/MM/yyyy HH:mm}", new FontFamily("Calibri"), 9, FontWeights.Normal, Colors.White, new SolidColorBrush(Colors.DarkBlue)));
            dateRow.Cells.Add(CreateExcelCell("", new FontFamily("Calibri"), 9, FontWeights.Normal, Colors.White, new SolidColorBrush(Colors.DarkBlue)));
            headerTable.RowGroups[0].Rows.Add(dateRow);

            document.Blocks.Add(headerTable);

            // Parse content and create Excel-like tables
            CreateExcelLikeTable(document, content);

            // Footer
            var footerParagraph = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 20, 0, 0),
                FontSize = 8,
                Foreground = new SolidColorBrush(Colors.Gray)
            };
            footerParagraph.Inlines.Add(new Run($"تم إنشاء التقرير بواسطة نظام المحاسبة المتقدم - {DateTime.Now:yyyy}"));
            
            document.Blocks.Add(footerParagraph);

            return document;
        }

        private static void CreateExcelLikeTable(FlowDocument document, string content)
        {
            var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var tableData = new List<List<string>>();
            var headerFound = false;

            foreach (var line in lines)
            {
                var trimmedLine = line.Trim();
                
                // Skip title lines and separators
                if (trimmedLine.Contains("====") || trimmedLine.Contains("----") || 
                    trimmedLine.Contains("تقرير") || trimmedLine.Contains("الفترة") ||
                    trimmedLine.Contains("إجمالي") || trimmedLine.Contains("تاريخ الطباعة"))
                    continue;

                // Parse table rows
                if (trimmedLine.Contains('|'))
                {
                    var cells = trimmedLine.Split('|', StringSplitOptions.RemoveEmptyEntries);
                    var rowData = new List<string>();
                    
                    foreach (var cell in cells)
                    {
                        rowData.Add(cell.Trim());
                    }
                    
                    if (rowData.Count > 1)
                    {
                        tableData.Add(rowData);
                        if (!headerFound)
                        {
                            headerFound = true;
                        }
                    }
                }
            }

            if (tableData.Count > 0)
            {
                // Create Excel-like table
                var table = new Table { CellSpacing = 0, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Colors.Black) };
                
                // Add columns
                for (int i = 0; i < tableData[0].Count; i++)
                {
                    table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
                }

                // Add header row
                var headerGroup = new TableRowGroup();
                var headerRow = new TableRow();
                
                for (int i = 0; i < tableData[0].Count; i++)
                {
                    headerRow.Cells.Add(CreateExcelCell(
                        tableData[0][i], 
                        new FontFamily("Calibri"), 
                        10, 
                        FontWeights.Bold, 
                        Colors.White, 
                        new SolidColorBrush(Colors.DarkBlue)));
                }
                
                headerGroup.Rows.Add(headerRow);
                table.RowGroups.Add(headerGroup);

                // Add data rows with alternating colors
                var bodyGroup = new TableRowGroup();
                for (int i = 1; i < tableData.Count; i++)
                {
                    var dataRow = new TableRow();
                    var backgroundColor = i % 2 == 0 ? new SolidColorBrush(Colors.LightGray) : new SolidColorBrush(Colors.White);
                    
                    for (int j = 0; j < tableData[i].Count; j++)
                    {
                        dataRow.Cells.Add(CreateExcelCell(
                            tableData[i][j], 
                            new FontFamily("Calibri"), 
                            9, 
                            FontWeights.Normal, 
                            Colors.Black, 
                            backgroundColor));
                    }
                    
                    bodyGroup.Rows.Add(dataRow);
                }
                
                table.RowGroups.Add(bodyGroup);
                document.Blocks.Add(table);
            }
            else
            {
                // Fallback to plain text if no table found
                var contentParagraph = new Paragraph();
                contentParagraph.FontFamily = new FontFamily("Courier New");
                contentParagraph.FontSize = 9;
                contentParagraph.LineHeight = 12;
                contentParagraph.Margin = new Thickness(0);
                contentParagraph.Inlines.Add(new Run(content));
                
                document.Blocks.Add(contentParagraph);
            }
        }

        private static TableCell CreateExcelCell(string text, FontFamily fontFamily, double fontSize, FontWeight fontWeight, Color foregroundColor, Brush backgroundColor)
        {
            var cell = new TableCell(new Paragraph(new Run(text))
            {
                FontFamily = fontFamily,
                FontSize = fontSize,
                FontWeight = fontWeight,
                Foreground = new SolidColorBrush(foregroundColor),
                TextAlignment = TextAlignment.Center
            });
            
            cell.BorderBrush = new SolidColorBrush(Colors.Black);
            cell.BorderThickness = new Thickness(0.5);
            cell.Padding = new Thickness(4);
            cell.Background = backgroundColor;
            
            return cell;
        }

        private static TableCell CreateCell(string text, FontFamily fontFamily, double fontSize, FontWeight fontWeight, Color color)
        {
            var cell = new TableCell(new Paragraph(new Run(text))
            {
                FontFamily = fontFamily,
                FontSize = fontSize,
                FontWeight = fontWeight,
                Foreground = new SolidColorBrush(color),
                TextAlignment = TextAlignment.Center
            });
            
            cell.BorderBrush = new SolidColorBrush(Colors.LightGray);
            cell.BorderThickness = new Thickness(0, 0, 0, 1);
            cell.Padding = new Thickness(5);
            
            return cell;
        }

        private static string GetCurrentUser()
        {
            try
            {
                // Get current logged-in user (you might need to implement this based on your auth system)
                return "Admin"; // Placeholder - replace with actual user
            }
            catch
            {
                return "غير معروف";
            }
        }

        public static string FormatProfessionalReport(string title, string[] headers, string[][] data, string summary = "")
        {
            var report = new StringBuilder();
            
            // Title
            report.AppendLine($"{title}");
            report.AppendLine(new string('=', 80));
            report.AppendLine();
            
            // Create Excel-like table
            if (headers != null && headers.Length > 0)
            {
                // Calculate column widths
                var columnWidths = new int[headers.Length];
                for (int i = 0; i < headers.Length; i++)
                {
                    columnWidths[i] = Math.Max(headers[i].Length, 15);
                    
                    // Check data rows for maximum width
                    if (data != null)
                    {
                        foreach (var row in data)
                        {
                            if (row != null && i < row.Length && row[i] != null)
                            {
                                columnWidths[i] = Math.Max(columnWidths[i], row[i].Length);
                            }
                        }
                    }
                    
                    // Limit maximum width
                    columnWidths[i] = Math.Min(columnWidths[i], 25);
                }
                
                // Create table header
                var headerLine = "|";
                var separatorLine = "|";
                
                for (int i = 0; i < headers.Length; i++)
                {
                    var paddedHeader = headers[i].PadRight(columnWidths[i]);
                    headerLine += $" {paddedHeader} |";
                    separatorLine += new string('-', columnWidths[i] + 2) + "|";
                }
                
                report.AppendLine(headerLine);
                report.AppendLine(separatorLine);
                
                // Add data rows
                if (data != null)
                {
                    foreach (var row in data)
                    {
                        if (row != null)
                        {
                            var dataLine = "|";
                            for (int i = 0; i < Math.Min(row.Length, headers.Length); i++)
                            {
                                var cellData = (row[i] ?? "").PadRight(columnWidths[i]);
                                dataLine += $" {cellData} |";
                            }
                            report.AppendLine(dataLine);
                        }
                    }
                }
                
                // Bottom border
                report.AppendLine(separatorLine);
            }
            
            // Summary
            if (!string.IsNullOrEmpty(summary))
            {
                report.AppendLine();
                report.AppendLine(new string('=', 80));
                report.AppendLine(summary);
            }
            
            report.AppendLine();
            report.AppendLine($"تاريخ الطباعة: {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
            
            return report.ToString();
        }

        public static string CreateTreasuryStatementReport(string title, DateTime fromDate, DateTime toDate, 
            decimal openingBalance, decimal totalIncome, decimal totalExpense, decimal closingBalance,
            string[][] transactions)
        {
            var headers = new[] { "التاريخ", "الوصف", "الحساب", "وارد", "صادر", "الرصيد" };
            
            var report = FormatProfessionalReport(title, headers, transactions);
            
            var summary = $"الرصيد الافتتاحي: {openingBalance:N2} ج.م\n" +
                         $"إجمالي الوارد: {totalIncome:N2} ج.م\n" +
                         $"إجمالي الصادر: {totalExpense:N2} ج.م\n" +
                         $"الرصيد الختامي: {closingBalance:N2} ج.م\n" +
                         $"صافي الحركة: {(totalIncome - totalExpense):+N2;-N2;0} ج.م";
            
            return report + $"\n\n{summary}";
        }

        public static string CreateInventoryReport(decimal totalBalance, 
            decimal todayDeposits, decimal todayWithdrawals, string[][] recentTransactions)
        {
            var headers = new[] { "التاريخ", "الاتجاه", "الحساب", "المبلغ", "الوصف" };
            
            var report = FormatProfessionalReport("تقرير جرد الخزينة", headers, recentTransactions);
            
            var summary = $"الرصيد الإجمالي للخزينة:\n" +
                         $"الرصيد الحالي: {totalBalance:N2} ج.م\n\n" +
                         $"حركات اليوم:\n" +
                         $"إيداعات اليوم: {todayDeposits:N2} ج.م\n" +
                         $"سحوبات اليوم: {todayWithdrawals:N2} ج.م\n" +
                         $"صافي اليوم: {(todayDeposits - todayWithdrawals):+N2;-N2;0} ج.م";
            
            return report + $"\n\n{summary}";
        }
    }
}
