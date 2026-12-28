// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من AutoCADImportPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.IO;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Models;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AutoCADImportPage
    {
        private async void btnExportBasketExcel_Click(object sender, RoutedEventArgs e)
        {
            dgBasket.CommitEdit(DataGridEditingUnit.Row, true);
            if (_basket.Count == 0)
            {
                AppDialogs.Show("المقايسة فارغة — احسب بنداً واضغط «➕ أضف للمقايسة» أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var client = SelectedBasketClient();
            var supplier = SelectedBasketSupplier();
            // رفض السالب والاسم الحر (نص مكتوب لا يطابق عميلًا/موردًا مسجلًا)
            // برسالة عربية قبل أي تصدير — نفس منطق إنشاء الفاتورة.
            string? error = AutoCadBasketReportBuilder.Validate(
                _basket.ToList(), cmbBasketClient.Text, client != null,
                cmbBasketSupplier.Text, supplier != null);
            if (error != null)
            {
                AppDialogs.Show(error, "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                var document = AutoCadBasketReportBuilder.Build(
                    _basket.ToList(),
                    client?.OwnerName, client?.ClientCode, supplier?.Name,
                    BasketProjectName(), DateTime.Now,
                    CompanyInfoService.CompanyName,
                    CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    App.CurrentUsername);
                // Excel/HTML/PDF وCSV إضافي من مستند واحد بنفس المحتوى
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // إنشاء فاتورة مشتريات من المقايسة — يطابق مسار الحفظ في PurchaseInvoicesContent:
        // فاتورة + بنودها + معاملة CostOfPurchase مرتبطة تُحمَّل على العميل،
        // كلها في معاملة قاعدة بيانات واحدة.
        private void btnCreatePurchaseInvoice_Click(object sender, RoutedEventArgs e)
        {
            dgBasket.CommitEdit(DataGridEditingUnit.Row, true);

            var client = SelectedBasketClient();
            if (client == null)
            {
                AppDialogs.Show("اختر العميل أولاً من قائمة العملاء.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var supplier = SelectedBasketSupplier();
            if (supplier == null)
            {
                AppDialogs.Show("اختر المورد أولاً من قائمة الموردين.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_basket.Count == 0)
            {
                AppDialogs.Show("المقايسة فارغة — أضف بنوداً أولاً.", "بنود ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_basket.Any(b => b.Quantity < 0 || b.UnitPrice < 0))
            {
                AppDialogs.Show("لا يمكن أن تكون الكمية أو سعر الوحدة بالسالب.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            decimal total = (decimal)Math.Round(_basket.Sum(b => b.Total), 2);
            if (total <= 0)
            {
                AppDialogs.Show("إجمالي المقايسة يجب أن يكون أكبر من صفر.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string projectName = BasketProjectName();
            string summary =
                $"سيتم إنشاء فاتورة مشتريات جديدة:\n\n" +
                $"العميل: {client.OwnerName} ({client.ClientCode})\n" +
                $"المورد: {supplier.Name}\n" +
                $"المشروع: {(string.IsNullOrWhiteSpace(projectName) ? "—" : projectName)}\n" +
                $"عدد البنود: {_basket.Count}\n" +
                $"الإجمالي: {total:N2} ج\n\n" +
                $"⚠ تنبيه: هذا ينشئ فاتورة مشتريات ومعاملة «تكلفة مشتريات» مرتبطة بها تُحمَّل على حساب العميل (غير مسددة)، وستظهر في حساباته فوراً.\n\n" +
                $"هل تريد المتابعة؟";
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask(summary, "تأكيد إنشاء فاتورة مشتريات"))
                return;

            try
            {
                using var context = new AppDbContext();
                using var transaction = context.Database.BeginTransaction();
                try
                {
                    // أكبر لاحقة رقمية بين أرقام PI- (نفس GenerateInvoiceNumber)
                    int num = 0;
                    foreach (var number in context.PurchaseInvoices
                                 .Where(p => p.InvoiceNumber.StartsWith("PI-"))
                                 .Select(p => p.InvoiceNumber)
                                 .ToList())
                    {
                        if (int.TryParse(number.Substring(3), out int parsed) && parsed > num)
                            num = parsed;
                    }
                    string invoiceNumber = $"PI-{num + 1}";

                    var invoice = new PurchaseInvoice
                    {
                        InvoiceNumber = invoiceNumber,
                        InvoiceDate = DateTime.Today,
                        SupplierOrContractorId = supplier.ID,
                        ClientId = client.ID,
                        TotalAmount = total,
                        IsPaid = false,
                        Notes = string.IsNullOrWhiteSpace(projectName)
                            ? "مقايسة كميات"
                            : $"مقايسة كميات - {projectName}",
                        CreatedDate = DateTime.Now,
                        LastModifiedDate = DateTime.Now
                    };
                    foreach (var line in _basket)
                    {
                        string description = line.Description.Length > 255
                            ? line.Description.Substring(0, 255)
                            : line.Description;
                        invoice.Items.Add(new PurchaseInvoiceItem
                        {
                            GeneralItem = description,
                            ItemDescription = description,
                            Unit = line.Unit,
                            Quantity = (decimal)Math.Round(line.Quantity, 3),
                            UnitPrice = (decimal)Math.Round(line.UnitPrice, 3)
                        });
                    }
                    context.PurchaseInvoices.Add(invoice);
                    context.SaveChanges();

                    var costTransaction = new Transaction
                    {
                        Type = TransactionType.CostOfPurchase,
                        PaymentCode = invoiceNumber,
                        Item = "تكلفة مشتريات",
                        Amount = total,
                        Date = DateTime.Today,
                        Notes = string.IsNullOrWhiteSpace(projectName)
                            ? $"فاتورة مشتريات رقم {invoiceNumber} - مقايسة كميات"
                            : $"فاتورة مشتريات رقم {invoiceNumber} - مقايسة كميات - {projectName}",
                        FromAccount = supplier.Name,
                        ToAccount = client.OwnerName,
                        Operation = "تحميل تكلفة",
                        ClientId = client.ID,
                        PurchaseInvoiceId = invoice.ID,
                        PaymentStatus = "Unpaid"
                    };
                    context.Transactions.Add(costTransaction);
                    context.SaveChanges();
                    transaction.Commit();

                    foreach (var item in _basket) item.PropertyChanged -= BasketLine_PropertyChanged;
                    _basket.Clear();
                    UpdateBasketTotal();

                    AppDialogs.Show(
                        $"تم إنشاء فاتورة المشتريات رقم {invoiceNumber} بنجاح بإجمالي {total:N2} ج، وحُمّلت تكلفتها على العميل {client.OwnerName}.",
                        "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch
                {
                    transaction.Rollback();
                    throw;
                }
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"حدث خطأ أثناء إنشاء الفاتورة:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ---- حفظ/تحميل معاملات الحاسبات والأسعار ----

        private static string QuantitySettingsPath =>
            AppProfile.LocalPath("quantity-settings.json");

        private IEnumerable<TextBox> CalculatorTextBoxes()
        {
            var found = new List<TextBox>();
            void Walk(object node)
            {
                if (node is TextBox box && !string.IsNullOrEmpty(box.Name)
                    && (box.Name.StartsWith("txtCalc") || box.Name.StartsWith("txtPrice")))
                    found.Add(box);
                foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(node as DependencyObject ?? new DependencyObject()))
                    Walk(child);
            }
            if (tabCalculations != null) Walk(tabCalculations);
            return found;
        }

        // خانات أسعار الحاسبات ← مفاتيح جدول الأسعار الموحد
        private static readonly Dictionary<string, string> PriceBoxKeys = new Dictionary<string, string>
        {
            ["txtPriceBrick"] = PriceBookService.Keys.BrickUnit,
            ["txtPriceBrickCement"] = PriceBookService.Keys.CementBag,
            ["txtPricePlasterCement"] = PriceBookService.Keys.CementBag,
            ["txtPriceConcreteCement"] = PriceBookService.Keys.CementBag,
            ["txtPriceBrickSand"] = PriceBookService.Keys.SandM3,
            ["txtPricePlasterSand"] = PriceBookService.Keys.SandM3,
            ["txtPriceConcreteSand"] = PriceBookService.Keys.SandM3,
            ["txtPriceConcreteAggregate"] = PriceBookService.Keys.GravelM3,
            ["txtPriceConcreteSteel"] = PriceBookService.Keys.SteelKg,
            ["txtPriceCeramicCarton"] = PriceBookService.Keys.CeramicCarton,
            ["txtPriceCeramicAdhesive"] = PriceBookService.Keys.AdhesiveBag,
            ["txtPriceCeramicGrout"] = PriceBookService.Keys.GroutKg,
            ["txtPricePaintPutty"] = PriceBookService.Keys.PuttyBag,
            ["txtPricePaintPrimer"] = PriceBookService.Keys.PrimerLiter,
            ["txtPricePaintPaint"] = PriceBookService.Keys.PaintLiter,
        };

        /// <summary>تهيئة خانات الأسعار من جدول الأسعار (آخر سعر محفوظ).</summary>
        private void InitPriceBoxesFromBook()
        {
            foreach (var box in CalculatorTextBoxes())
                if (PriceBoxKeys.TryGetValue(box.Name, out var key))
                    box.Text = PriceBook.GetPrice(key).ToString("0.##",
                        System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>كتابة أي سعر تغيّر في الحاسبات عودة لجدول الأسعار كآخر سعر.</summary>
        private void SyncPriceBoxesToBook()
        {
            foreach (var box in CalculatorTextBoxes())
            {
                if (!PriceBoxKeys.TryGetValue(box.Name, out var key)) continue;
                try
                {
                    double v = ParseInput(box.Text);
                    if (v >= 0 && Math.Abs(v - PriceBook.GetPrice(key)) > 0.0001)
                        PriceBook.SetPrice(key, v);
                }
                catch { /* خانة غير صالحة — تجاهل */ }
            }
        }

        private void SaveQuantitySettings()
        {
            SyncPriceBoxesToBook();
            try
            {
                var values = new Dictionary<string, string>();
                foreach (var box in CalculatorTextBoxes())
                    values[box.Name] = box.Text ?? "";
                if (cmbBrickWallType != null)
                    values["__cmbBrickWallType"] = cmbBrickWallType.SelectedIndex.ToString();
                string path = QuantitySettingsPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,
                    System.Text.Json.JsonSerializer.Serialize(values,
                        new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"تعذر حفظ إعدادات الحاسبات: {ex.Message}");
            }
        }

        private void LoadQuantitySettings()
        {
            try
            {
                string path = QuantitySettingsPath;
                if (!File.Exists(path)) { InitPriceBoxesFromBook(); return; }
                var values = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(
                    File.ReadAllText(path));
                if (values == null) return;
                foreach (var box in CalculatorTextBoxes())
                {
                    if (values.TryGetValue(box.Name, out var value) && value != null)
                        box.Text = value;
                }
                if (cmbBrickWallType != null
                    && values.TryGetValue("__cmbBrickWallType", out var indexText)
                    && int.TryParse(indexText, out int index)
                    && index >= 0 && index < cmbBrickWallType.Items.Count)
                    cmbBrickWallType.SelectedIndex = index;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"تعذر تحميل إعدادات الحاسبات: {ex.Message}");
            }
            InitPriceBoxesFromBook();
        }

        private void btnSaveQuantitySettings_Click(object sender, RoutedEventArgs e)
        {
            SaveQuantitySettings();
            AppDialogs.Show("تم حفظ معاملات الحاسبات والأسعار، وستُحمَّل تلقائياً عند فتح الصفحة.",
                "حفظ الإعدادات", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // قراءة رقم من خانة إدخال بصرف النظر عن لغة النظام (نقطة أو فاصلة عشرية)
        private static double ParseInput(string text)
        {
            text = (text ?? "").Trim().Replace('٫', '.').Replace(',', '.');
            if (double.TryParse(text, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var value))
                return value;
            throw new FormatException($"القيمة «{text}» ليست رقماً صحيحاً.");
        }

        private async void btnExportToInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (_importedQuantities == null || _importedQuantities.Count == 0)
            {
                AppDialogs.Show("لا توجد كميات مستوردة للتصدير.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // تصدير الكميات للمراجعة والتسعير عبر نواة التصدير الموحدة.
            // (إنشاء فاتورة شراء مباشرة من الكميات وحدها غير آمن محاسبياً:
            //  الفاتورة تحتاج مورداً وعميلاً وأسعاراً، وإنشاءها ناقصة يلوّث الحسابات)
            try
            {
                var document = AutoCadQuantitiesReportBuilder.Build(
                    _importedQuantities, (txtProjectName?.Text ?? "").Trim(), DateTime.Now,
                    CompanyInfoService.CompanyName,
                    CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    App.CurrentUsername);
                // Excel/HTML/PDF وCSV إضافي: تفاصيل X/Y/Z + تجميع
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e) =>
            Views.Shell.ShellWindow.GoHome();
    }
}
