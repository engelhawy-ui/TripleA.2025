using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models;
using Microsoft.EntityFrameworkCore;
using ClosedXML.Excel;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// كلاس مسؤول عن تصدير بيانات العميل بتنسيق ملف Excel النموذجي
    /// الاستراتيجية: نسخ الـ Template ثم حشو شيتي "الدخل" و"المصروفات" ببيانات العميل
    /// </summary>
    public static class ExcelExporter
    {
        // مسار ملف Template - يتم تحديده من إعدادات التطبيق
        private static string? GetTemplatePath()
        {
            // ابحث في مجلد التطبيق فقط
            string appDir = AppContext.BaseDirectory;
            string templateInApp = Path.Combine(appDir, "Templates", "client_template.xlsm");
            if (File.Exists(templateInApp)) return templateInApp;

            return null;
        }

        /// <summary>
        /// تصدير بيانات العميل بتنسيق الـ Template
        /// </summary>
        public static void ExportClientToExcel(
            Client selectedClient,
            List<Transaction> allTransactions,
            string? templatePath = null)
        {
            // تحديد مسار الـ Template
            string template = templatePath ?? GetTemplatePath();
            bool useTemplate = template != null && File.Exists(template);

            // نافذة حفظ الملف
            var saveDialog = new SaveFileDialog
            {
                Filter = useTemplate
                    ? "Excel Files (*.xlsm)|*.xlsm|Excel Files (*.xlsx)|*.xlsx"
                    : "Excel Files (*.xlsx)|*.xlsx",
                FileName = $"{selectedClient.OwnerName}_{DateTime.Now:yyyyMMdd}.{(useTemplate ? "xlsm" : "xlsx")}"
            };

            if (saveDialog.ShowDialog() != true) return;

            try
            {
                if (useTemplate)
                    ExportWithTemplate(selectedClient, allTransactions, template, saveDialog.FileName);
                else
                    ExportBasic(selectedClient, allTransactions, saveDialog.FileName);

                MessageBox.Show("تم تصدير الملف بنجاح!", "نجاح",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// تصدير بالاعتماد على ملف Template النموذجي
        /// </summary>
        private static void ExportWithTemplate(
            Client client,
            List<Transaction> transactions,
            string templatePath,
            string outputPath)
        {
            // نسخ الـ Template
            File.Copy(templatePath, outputPath, overwrite: true);

            var incomeTransactions = transactions
                .Where(t => t.Type == TransactionType.Income)
                .OrderBy(t => t.Date)
                .ToList();

            var expenseTransactions = transactions
                .Where(t => t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase)
                .OrderBy(t => t.Date)
                .ToList();

            using var workbook = new XLWorkbook(outputPath);

            // ====== شيت الدخل ======
            FillIncomeSheet(workbook, client, incomeTransactions);

            // ====== شيت المصروفات ======
            FillExpenseSheet(workbook, client, expenseTransactions);

            workbook.Save();
        }

        /// <summary>
        /// حشو شيت الدخل ببيانات العميل
        /// </summary>
        private static void FillIncomeSheet(
            XLWorkbook workbook,
            Client client,
            List<Transaction> incomeTransactions)
        {
            if (!workbook.Worksheets.Contains("الدخل")) return;
            var ws = workbook.Worksheet("الدخل");

            // مسح البيانات القديمة (الصفوف 6 حتى 20)
            for (int row = 6; row <= 20; row++)
            {
                ws.Cell(row, 2).Value = Blank.Value; // م
                ws.Cell(row, 3).Value = Blank.Value; // التاريخ
                ws.Cell(row, 4).Value = Blank.Value; // الدفعه
                ws.Cell(row, 5).Value = Blank.Value; // عن طريق
                ws.Cell(row, 6).Value = Blank.Value; // ملاحظات
            }

            // كتابة اسم العميل في A1
            ws.Cell(1, 1).Value = client.OwnerName;

            // حشو البيانات الجديدة
            int maxRows = Math.Min(incomeTransactions.Count, 15); // الـ Template فيه 15 صف (6-20)
            for (int i = 0; i < maxRows; i++)
            {
                var t = incomeTransactions[i];
                int row = 6 + i;
                ws.Cell(row, 2).Value = i + 1;                          // م
                ws.Cell(row, 3).Value = t.Date.ToString("dd/MM/yyyy");  // التاريخ
                ws.Cell(row, 4).Value = t.Amount;                       // الدفعة
                ws.Cell(row, 5).Value = t.PaymentCode ?? string.Empty;  // عن طريق
                ws.Cell(row, 6).Value = t.Notes ?? string.Empty;        // ملاحظات
            }

            // تنبيه لو فيه أكتر من 15 واردة
            if (incomeTransactions.Count > 15)
            {
                ws.Cell(21, 1).Value = $"* ملاحظة: يوجد {incomeTransactions.Count - 15} دفعة إضافية لم تُعرض";
            }
        }

        /// <summary>
        /// حشو شيت المصروفات ببيانات العميل مجمّعة حسب البند العام
        /// </summary>
        private static void FillExpenseSheet(
            XLWorkbook workbook,
            Client client,
            List<Transaction> expenseTransactions)
        {
            string sheetName = workbook.Worksheets.Contains("المصروفات (2)")
                ? "المصروفات (2)"
                : workbook.Worksheets.Contains("المصروفات")
                    ? "المصروفات"
                    : null;

            if (sheetName == null) return;
            var ws = workbook.Worksheet(sheetName);

            // حذف الجداول المنسقة (Tables) عشان مش بتخلي البيانات تتكتب صح
            while (ws.Tables.Count() > 0)
                ws.Tables.Remove(ws.Tables.First().Name);
            // مسح البيانات القديمة (الصفوف 6 حتى 200)
            for (int row = 6; row <= 200; row++)
            {
                ws.Cell(row, 1).Value = Blank.Value;
                ws.Cell(row, 2).Value = Blank.Value;
                ws.Cell(row, 3).Value = Blank.Value;
                ws.Cell(row, 4).Value = Blank.Value;
                ws.Cell(row, 5).Value = Blank.Value;
                ws.Cell(row, 6).Value = Blank.Value;
                ws.Cell(row, 7).Value = Blank.Value;
                ws.Cell(row, 8).Value = Blank.Value;
                ws.Cell(row, 9).Value = Blank.Value;
                ws.Cell(row, 10).Value = Blank.Value;
            }

            // جمع كل بنود الفواتير مجمّعة حسب البند العام
            // الهيكل: Dictionary<BandName, List<(Description, Unit, Qty, Price, Notes, Date)>>
            var groupedItems = new Dictionary<string, List<(string desc, string unit, decimal qty, decimal price, string notes, string date)>>();

            foreach (var t in expenseTransactions)
            {
                if (t.Type == TransactionType.CostOfPurchase
                    && t.PurchaseInvoice?.Items != null
                    && t.PurchaseInvoice.Items.Any())
                {
                    foreach (var item in t.PurchaseInvoice.Items)
                    {
                        string band = (item.GeneralItem ?? string.Empty).Trim();
                        if (string.IsNullOrEmpty(band)) band = "بنود أخرى";

                        if (!groupedItems.ContainsKey(band))
                            groupedItems[band] = new List<(string, string, decimal, decimal, string, string)>();

                        groupedItems[band].Add((
                            item.ItemDescription ?? string.Empty,
                            item.Unit ?? string.Empty,
                            item.Quantity ?? 0m,
                            item.UnitPrice ?? 0m,
                            item.Notes ?? string.Empty,
                            t.PurchaseInvoice.InvoiceDate.ToString("dd/MM/yyyy")
                        ));
                    }
                }
                else
                {
                    // معاملة مصروفات عادية بدون فاتورة
                    string band = (t.Item ?? "بنود أخرى").Trim();
                    if (!groupedItems.ContainsKey(band))
                        groupedItems[band] = new List<(string, string, decimal, decimal, string, string)>();

                    groupedItems[band].Add((
                        t.Notes ?? string.Empty,
                        "مقطوعية",
                        1m,
                        t.Amount,
                        string.Empty,
                        t.Date.ToString("dd/MM/yyyy")
                    ));
                }
            }

            // كتابة البيانات في الشيت مجمّعة
            int currentRow = 6;
            var arabicNumbers = new[] { "أولا", "ثانياً", "ثالثاً", "رابعا", "خامسا", "سادسا", "سابعا", "ثامنا", "تاسعا", "عاشرا" };
            int bandIndex = 0;
            bool isFirstBand = true;

            foreach (var group in groupedItems)
            {
                string bandName = group.Key;
                var items = group.Value;

                // ✅ صف فاصل ملون بين البنود (ما عدا أول بند)
                if (!isFirstBand)
                {
                    var separatorRange = ws.Range(currentRow, 1, currentRow, 10);
                    separatorRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#BDD7EE"); // أزرق فاتح
                    currentRow++;
                }
                isFirstBand = false;

                int bandStartRow = currentRow;
                bool isFirstItemInBand = true;

                foreach (var item in items)
                {
                    ws.Cell(currentRow, 1).FormulaA1 = "\"\"&ROW()-5"; // م

                    // البند العام يُكتب في أول صف فقط
                    if (isFirstItemInBand)
                    {
                        if (bandIndex < arabicNumbers.Length)
                            ws.Cell(currentRow, 2).Value = arabicNumbers[bandIndex];

                        ws.Cell(currentRow, 2).Value = bandName;
                        ws.Cell(currentRow, 2).Style.Font.Bold = true;
                        isFirstItemInBand = false;
                    }

                    ws.Cell(currentRow, 3).Value = item.desc;
                    ws.Cell(currentRow, 4).Value = item.unit;
                    ws.Cell(currentRow, 5).Value = item.qty;
                    ws.Cell(currentRow, 6).Value = item.price;

                    // ✅ إصلاح المعادلة - FormulaA1 بدل Value
                    ws.Cell(currentRow, 7).FormulaA1 = $"E{currentRow}*F{currentRow}";

                    ws.Cell(currentRow, 9).Value = item.notes;
                    ws.Cell(currentRow, 10).Value = item.date;

                    currentRow++;
                }

                // إجمالي البند في عمود H في آخر صف من البند
                if (currentRow > bandStartRow)
                {
                    ws.Cell(currentRow - 1, 8).FormulaA1 = $"SUM(G{bandStartRow}:G{currentRow - 1})";
                    ws.Cell(currentRow - 1, 8).Style.Font.Bold = true;
                    ws.Cell(currentRow - 1, 8).Style.Fill.BackgroundColor = XLColor.FromHtml("#E2EFDA"); // أخضر فاتح
                }

                bandIndex++;
            }

            // صف الإجمالي الكلي
            if (currentRow > 6)
            {
                currentRow++; // صف فاضي
                ws.Cell(currentRow, 1).Value = "*";
                ws.Cell(currentRow, 2).Value = "الإجمالي";
                ws.Cell(currentRow, 8).FormulaA1 = $"SUM(H6:H{currentRow - 2})";
                var totalRange = ws.Range(currentRow, 1, currentRow, 10);
                totalRange.Style.Font.Bold = true;
                totalRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#92D050"); // أخضر
            }
        }

        /// <summary>
        /// تصدير أساسي بدون Template (fallback)
        /// </summary>
        private static void ExportBasic(
            Client client,
            List<Transaction> transactions,
            string outputPath)
        {
            var incomeTransactions = transactions
                .Where(t => t.Type == TransactionType.Income)
                .OrderBy(t => t.Date).ToList();

            var expenseTransactions = transactions
                .Where(t => t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase)
                .OrderBy(t => t.Date).ToList();

            using var workbook = new XLWorkbook();

            // شيت الدخل
            var incomeSheet = workbook.Worksheets.Add("الدخل");
            incomeSheet.RightToLeft = true;
            incomeSheet.Cell(1, 1).Value = client.OwnerName;
            incomeSheet.Cell(1, 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#92D050");
            incomeSheet.Cell(5, 2).Value = "م";
            incomeSheet.Cell(5, 3).Value = "التاريخ";
            incomeSheet.Cell(5, 4).Value = "الدفعه";
            incomeSheet.Cell(5, 5).Value = "عن طريق";
            incomeSheet.Cell(5, 6).Value = "ملاحظات";
            incomeSheet.Range(5, 2, 5, 6).Style.Fill.BackgroundColor = XLColor.Yellow;

            for (int i = 0; i < incomeTransactions.Count; i++)
            {
                var t = incomeTransactions[i];
                int row = 6 + i;
                incomeSheet.Cell(row, 2).Value = i + 1;
                incomeSheet.Cell(row, 3).Value = t.Date.ToString("dd/MM/yyyy");
                incomeSheet.Cell(row, 4).Value = t.Amount;
                incomeSheet.Cell(row, 5).Value = t.PaymentCode ?? string.Empty;
                incomeSheet.Cell(row, 6).Value = t.Notes ?? string.Empty;
            }

            int totalRow = 6 + incomeTransactions.Count;
            incomeSheet.Cell(totalRow, 2).Value = "الاجمالي";
            incomeSheet.Cell(totalRow, 4).Value = $"=SUM(D6:D{totalRow - 1})";
            incomeSheet.Range(totalRow, 2, totalRow, 6).Style.Fill.BackgroundColor = XLColor.FromHtml("#92D050");

            // شيت المصروفات
            var expenseSheet = workbook.Worksheets.Add("المصروفات");
            expenseSheet.RightToLeft = true;
            expenseSheet.Cell(1, 3).Value = "المصروفات";
            expenseSheet.Cell(5, 1).Value = "م";
            expenseSheet.Cell(5, 2).Value = "البند العام";
            expenseSheet.Cell(5, 3).Value = "الوصف";
            expenseSheet.Cell(5, 4).Value = "الوحدة";
            expenseSheet.Cell(5, 5).Value = "الكمية";
            expenseSheet.Cell(5, 6).Value = "السعر";
            expenseSheet.Cell(5, 7).Value = "الإجمالي";
            expenseSheet.Cell(5, 9).Value = "ملاحظات";
            expenseSheet.Cell(5, 10).Value = "التاريخ";
            expenseSheet.Range(5, 1, 5, 10).Style.Fill.BackgroundColor = XLColor.Yellow;

            for (int i = 0; i < expenseTransactions.Count; i++)
            {
                var t = expenseTransactions[i];
                int row = 6 + i;
                expenseSheet.Cell(row, 2).Value = t.Item ?? string.Empty;
                expenseSheet.Cell(row, 3).Value = t.Notes ?? string.Empty;
                expenseSheet.Cell(row, 4).Value = "مقطوعية";
                expenseSheet.Cell(row, 5).Value = 1;
                expenseSheet.Cell(row, 6).Value = t.Amount;
                expenseSheet.Cell(row, 7).Value = $"=E{row}*F{row}";
                expenseSheet.Cell(row, 10).Value = t.Date.ToString("dd/MM/yyyy");
            }

            int expTotalRow = 6 + expenseTransactions.Count;
            expenseSheet.Cell(expTotalRow, 2).Value = "الإجمالي";
            expenseSheet.Cell(expTotalRow, 7).Value = $"=SUM(G6:G{expTotalRow - 1})";

            workbook.SaveAs(outputPath);
        }
    }
}