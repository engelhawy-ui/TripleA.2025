// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SupplierPaymentsContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class SupplierPaymentsContent
    {
        /// <summary>
        /// اختيار نطاق المدفوعات (المحددة/المفلتر/الكل) بتأكيد صريح — مشترك
        /// بين الطباعة والتصدير حتى لا يضيّق التحديد أو الفلاتر النطاق بصمت
        /// في أيٍّ منهما. يعيد null عند الإلغاء أو غياب صفوف مطابقة.
        /// </summary>
        private (List<SupplierPayment> Payments, string ScopeDescription, string PeriodText)?
            ChoosePaymentsScope(
                IReadOnlyList<SupplierPayment> allPayments,
                string action,
                string emptyScopeSuffix,
                string extraWarning)
        {
            // فلاتر الصفحة الحالية (من تاريخ/إلى تاريخ/أقل مبلغ) تُطبَّق هنا على
            // مدفوعات الموردين نفسها بنفس منطق جدول المدفوعات المعروض
            // (SupplierPaymentFilter) حتى يطابق نطاق الطباعة/التصدير
            // المفلتر ما يراه المستخدم في الجدول، مع بقاء تأكيد النطاق
            // صريحًا ورفض القيم غير الصالحة قبل الإخراج.
            var fromDate = FromDateFilter.SelectedDate?.Date;
            var toDate = ToDateFilter.SelectedDate?.Date;
            decimal? minAmount = null;
            if (!string.IsNullOrWhiteSpace(MinAmountFilter.Text))
            {
                if (!decimal.TryParse(MinAmountFilter.Text.Trim(), out var parsedMinAmount))
                {
                    AppDialogs.Show($"قيمة «أقل مبلغ» غير صالحة. صحّحها أو امسح الفلاتر ثم حاول ال{action} مرة أخرى.",
                        $"{action} كشف المدفوعات", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return null;
                }
                minAmount = parsedMinAmount;
            }
            if (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value)
            {
                AppDialogs.Show($"تاريخ «من» بعد تاريخ «إلى». صحّح نطاق التاريخ أو امسح الفلاتر ثم حاول ال{action} مرة أخرى.",
                    $"{action} كشف المدفوعات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            bool hasFilters = fromDate.HasValue || toDate.HasValue || minAmount.HasValue;
            var filterParts = new List<string>();
            if (fromDate.HasValue && toDate.HasValue)
                filterParts.Add($"من {fromDate.Value:yyyy-MM-dd} إلى {toDate.Value:yyyy-MM-dd}");
            else if (fromDate.HasValue)
                filterParts.Add($"من {fromDate.Value:yyyy-MM-dd} فصاعدًا");
            else if (toDate.HasValue)
                filterParts.Add($"حتى {toDate.Value:yyyy-MM-dd}");
            if (minAmount.HasValue)
                filterParts.Add($"مبلغ لا يقل عن {minAmount.Value:N2} ج.م");
            string filteredScope = hasFilters
                ? "المدفوعات المطابقة للفلاتر الحالية (" + string.Join("، ", filterParts) + ")"
                : "كل المدفوعات (بدون فلاتر)";
            string filteredPeriod = filterParts.Count > 0
                ? string.Join("، ", filterParts)
                : "كل الفترات (بدون فلاتر)";

            var filteredPayments = new SupplierPaymentFilter(
                    fromDate, toDate, minAmount)
                .Apply(allPayments)
                .OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.ID)
                .ToList();

            // الدفعة المحددة في الشبكة، بشرط أن تكون محفوظة وموجودة في القائمة
            // (الدفعة الجديدة غير المحفوظة لا تُعرض خيارًا وحدها)
            var selectedPayment = SelectedSupplierPayment == null
                ? null
                : allPayments.FirstOrDefault(p => p.ID != 0 && p.ID == SelectedSupplierPayment.ID);

            List<SupplierPayment> chosenPayments;
            string scopeDescription;
            string periodText;

            if (selectedPayment != null)
            {
                // التحديد الحالي لا يُضيّق النطاق بصمت: المستخدم يختار صراحة
                // بين الدفعة المحددة وحدها والنطاق المفلتر (أو الكل بلا فلاتر)
                var choice = AppDialogs.Show(
                    $"اختر نطاق {action} كشف مدفوعات الموردين:\n\n" +
                    $"• نعم: الدفعة المحددة فقط ({selectedPayment.TransactionNumber} — {selectedPayment.SupplierOrContractor?.Name ?? "غير محدد"} — {selectedPayment.Amount:N2} ج.م — {selectedPayment.PaymentDate:yyyy-MM-dd}).\n" +
                    $"• لا: {filteredScope} — {filteredPayments.Count} صفًا من {allPayments.Count}، مجموعها {filteredPayments.Sum(p => p.Amount):N2} ج.م.\n" +
                    $"• إلغاء: عدم ال{action}." + extraWarning,
                    $"نطاق ال{action}", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
                if (choice == MessageBoxResult.Cancel)
                    return null;
                if (choice == MessageBoxResult.Yes)
                {
                    chosenPayments = new List<SupplierPayment> { selectedPayment };
                    scopeDescription = $"الدفعة المحددة فقط ({selectedPayment.TransactionNumber})";
                    periodText = selectedPayment.PaymentDate.ToString("yyyy-MM-dd");
                }
                else
                {
                    chosenPayments = filteredPayments;
                    scopeDescription = filteredScope;
                    periodText = filteredPeriod;
                }
            }
            else if (hasFilters)
            {
                var choice = AppDialogs.Show(
                    $"اختر نطاق {action} كشف مدفوعات الموردين:\n\n" +
                    $"• نعم: {filteredScope} — {filteredPayments.Count} صفًا من {allPayments.Count}، مجموعها {filteredPayments.Sum(p => p.Amount):N2} ج.م.\n" +
                    $"• لا: كل المدفوعات بدون فلاتر — {allPayments.Count} صفًا، مجموعها {allPayments.Sum(p => p.Amount):N2} ج.م.\n" +
                    $"• إلغاء: عدم ال{action}." + extraWarning,
                    $"نطاق ال{action}", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
                if (choice == MessageBoxResult.Cancel)
                    return null;
                if (choice == MessageBoxResult.Yes)
                {
                    chosenPayments = filteredPayments;
                    scopeDescription = filteredScope;
                    periodText = filteredPeriod;
                }
                else
                {
                    chosenPayments = allPayments
                        .OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.ID)
                        .ToList();
                    scopeDescription = "كل المدفوعات (بدون فلاتر)";
                    periodText = "كل الفترات (بدون فلاتر)";
                }
            }
            else
            {
                // لا فلاتر ولا دفعة محددة: تأكيد صريح قبل النطاق الكامل
                var choice = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"لا توجد فلاتر مطبقة ولا دفعة محددة، وسيُ{(action == "طباعة" ? "طبع" : "صدَّر")} كشف بكل مدفوعات الموردين:\n" + $"{allPayments.Count} صفًا، مجموعها {allPayments.Sum(p => p.Amount):N2} ج.م.\n\n" + $"هل تتابع ال{action} بالنطاق الكامل؟" + extraWarning, $"تأكيد {action} كل المدفوعات");
                if (!choice)
                    return null;
                chosenPayments = filteredPayments; // تساوي الكل لعدم وجود فلاتر
                scopeDescription = "كل المدفوعات (بدون فلاتر)";
                periodText = "كل الفترات (بدون فلاتر)";
            }

            if (chosenPayments.Count == 0)
            {
                AppDialogs.Show($"لا توجد مدفوعات مطابقة للنطاق المختار: {scopeDescription}.\n{emptyScopeSuffix}",
                    $"{action} كشف المدفوعات", MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }

            return (chosenPayments, scopeDescription, periodText);
        }

        private async void PrintReceiptButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedSupplierPayment == null || SelectedSupplierPayment.ID <= 0)
            {
                AppDialogs.Show("حدّد دفعة محفوظة من الجدول أولًا لطباعة إيصال دفعها.",
                    "إيصال دفع", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            await PrintReceiptForPaymentAsync(SelectedSupplierPayment.ID);
        }

        /// <summary>
        /// إيصال دفع لدفعة مورد محددة، بإعادة استعلام لحظة الضغط.
        /// المتبقي بعد الدفعة بتعريف كشف المورد ولوحة الصباح حرفيًا
        /// (FinancialSummaryService.SupplierRemainingAfterPayment):
        /// فواتير دافعها المكتب فقط حتى تاريخ الدفعة ناقص دفعات
        /// رصيد المورد حتى هذه الدفعة (تاريخ ثم رقم) — فواتير دفعها
        /// العميل مباشرة ودفعاتها خارجة، فالمتبقي مديونية مكتب فقط.
        /// قراءة وطباعة فقط، بلا أي تغيير في الحسابات.
        /// </summary>
        private async Task PrintReceiptForPaymentAsync(int paymentId)
        {
            try
            {
                using var context = new AppDbContext();
                var payment = await context.SupplierPayments.AsNoTracking()
                    .Include(sp => sp.SupplierOrContractor)
                    .Include(sp => sp.PurchaseInvoice)
                    .Include(sp => sp.Employee)
                    .Include(sp => sp.Client)
                    .FirstOrDefaultAsync(sp => sp.ID == paymentId);
                if (payment == null)
                {
                    AppDialogs.Show("الدفعة المحددة لم تعد موجودة. حدّث الشاشة وحاول مجددًا.",
                        "إيصال دفع", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // فواتير/دفعات هذا المورد فقط، والدفعات بفاتورتها
                // محمّلة حتى يطبَّق فلتر الدافع المركزي كما هو.
                var supplierInvoices = await context.PurchaseInvoices.AsNoTracking()
                    .Where(pi => pi.SupplierOrContractorId == payment.SupplierOrContractorId)
                    .ToListAsync();
                var supplierPayments = await context.SupplierPayments.AsNoTracking()
                    .Include(sp => sp.PurchaseInvoice)
                    .Where(sp => sp.SupplierOrContractorId == payment.SupplierOrContractorId)
                    .ToListAsync();
                // التزام مستخلصات المقاول داخل المتبقي بتعريف
                // كشف المورد نفسه بعد ربط فاتورة المستخلص
                // بدفتره، فلا يظهر الإيصال رصيدًا سالبًا
                // لمقاول له مستحق مستخلص قائم.
                var certificateInvoices = await context
                    .ContractorCertificateInvoices.AsNoTracking()
                    .Where(i => i.SupplierOrContractorId
                        == payment.SupplierOrContractorId)
                    .ToListAsync();
                var certificateIds = certificateInvoices
                    .Select(i => i.CertificateId).Distinct().ToList();
                var certificates = await context.ProgressCertificates
                    .AsNoTracking()
                    .Where(c => certificateIds.Contains(c.Id))
                    .ToListAsync();
                decimal remainingAfterPayment =
                    FinancialSummaryService.SupplierRemainingAfterPayment(
                        supplierInvoices, supplierPayments,
                        certificateInvoices, certificates,
                        payment.SupplierOrContractorId,
                        payment.PaymentDate, payment.ID);

                string account = payment.PaymentMethod == "عهدة"
                    ? $"عهدة {payment.Employee?.Name ?? "غير محدد"}"
                    : payment.PaymentMethod == "بنك" ? "حساب بنكي" : payment.PaymentMethod;
                string? reference = payment.PurchaseInvoice == null
                    ? null
                    : $"فاتورة {payment.PurchaseInvoice.InvoiceNumber}";
                if (payment.Client != null)
                    reference = (reference == null ? "" : reference + " — ") +
                                $"لصالح عميل {payment.Client.OwnerName}";

                var settings = SettingsManager.CurrentSettings;
                var receiptData = new ReceiptData(
                    ReceiptKind.SupplierPayment,
                    CompanyInfoService.CompanyName,
                    CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    string.IsNullOrWhiteSpace(payment.TransactionNumber)
                        ? $"PAY-{payment.ID}" : payment.TransactionNumber,
                    payment.PaymentDate,
                    payment.SupplierOrContractor?.Name ?? "غير مسجل",
                    $"SUP-{payment.SupplierOrContractorId}",
                    payment.Amount,
                    payment.PaymentMethod,
                    account,
                    payment.Notes,
                    reference,
                    remainingAfterPayment,
                    "المتبقي للمورد بعد الدفعة",
                    DateTime.Now,
                    OfficeActivity: "مكتب استشارات هندسية",
                    OfficeAddress: CleanSetting(settings?.CompanyAddress),
                    OfficePhone: CleanSetting(settings?.CompanyPhone),
                    OfficeEmail: CleanSetting(settings?.CompanyEmail),
                    PartyPhone: payment.SupplierOrContractor?.PhoneNumber,
                    PartyAddress: payment.SupplierOrContractor?.Address,
                    Notes: payment.Notes);

                // نافذة معاينة/طباعة الإيصال (زر الإيصال والعرض بعد
                // حفظ دفعة جديدة يمران هنا معًا).
                ReceiptPrintHelper.ShowPrintWindow(receiptData, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إنشاء إيصال الدفع", ex.InnerException ?? ex, "إيصال دفع");
            }
        }

        private static string? CleanSetting(string? value)
            => string.IsNullOrWhiteSpace(value) || value == "Default Address" ? null : value.Trim();

        private void PrintPaymentsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (SupplierPayments.Count == 0)
                {
                    AppDialogs.Show("لا توجد مدفوعات موردين لطباعتها.", "طباعة كشف المدفوعات",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                string editingWarning = IsEditing
                    ? "\n\nتنبيه: وضع التعديل مفعَّل، وستظهر في المطبوع القيم الحالية على الشاشة ولو لم تُحفظ بعد."
                    : string.Empty;

                var scope = ChoosePaymentsScope(
                    SupplierPayments.ToList(), "طباعة", "لم يُطبع شيء.", editingWarning);
                if (scope == null)
                    return;

                // الطباعة من نفس مستند النواة الذي يُصدَّر، لا من طابعة نصية
                // تحذف الإجماليات وتزحزح الأعمدة.
                var snapshot = new SupplierPaymentsSnapshot
                {
                    OfficeName = CompanyInfoService.CompanyName,
                    LogoPath = CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    Payments = scope.Value.Payments,
                    ScopeDescription = scope.Value.ScopeDescription,
                    PeriodText = scope.Value.PeriodText,
                    TotalPaymentsCount = SupplierPayments.Count,
                    IssuedAt = DateTime.Now,
                    UserName = App.CurrentUsername
                };
                var document = SupplierPaymentsReportBuilder.Build(snapshot);

                // نافذة معاينة/طباعة موحدة من نفس المستند: طباعة
                // مباشرة على طابعة مختارة وحفظ PDF/HTML/Excel من
                // النافذة — لا PDF مؤقت للطابعة الافتراضية.
                ReportPrintHelper.ShowPrintWindow(document, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "طباعة مدفوعات الموردين", ex.InnerException ?? ex);
            }
        }

        private async void ExportPaymentsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // لقطة واحدة لحظة الضغط: إعادة استعلام من قاعدة البيانات حتى
                // يطابق المصدَّر المحفوظ فعلًا لا قائمة شاشة قديمة أو تعديلات
                // غير محفوظة، وبنفس فلاتر الطباعة ونطاق تأكيدها.
                List<SupplierPayment> allPayments;
                using (var context = new AppDbContext())
                {
                    allPayments = context.SupplierPayments
                        .AsNoTracking()
                        .Include(sp => sp.SupplierOrContractor)
                        .Include(sp => sp.Client)
                        .Include(sp => sp.PurchaseInvoice)
                        .ThenInclude(pi => pi!.Client)
                        .OrderByDescending(sp => sp.PaymentDate).ThenByDescending(sp => sp.ID)
                        .ToList();
                }

                if (allPayments.Count == 0)
                {
                    AppDialogs.Show("لا توجد مدفوعات موردين لتصديرها.", "تصدير كشف المدفوعات",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                string editingWarning = IsEditing
                    ? "\n\nتنبيه: وضع التعديل مفعَّل، وسيُصدَّر المحفوظ في قاعدة البيانات فقط دون التعديلات غير المحفوظة على الشاشة."
                    : string.Empty;

                var scope = ChoosePaymentsScope(
                    allPayments, "تصدير", "لم يُصدَّر شيء.", editingWarning);
                if (scope == null)
                    return;

                var snapshot = new SupplierPaymentsSnapshot
                {
                    OfficeName = CompanyInfoService.CompanyName,
                    LogoPath = CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    Payments = scope.Value.Payments,
                    ScopeDescription = scope.Value.ScopeDescription,
                    PeriodText = scope.Value.PeriodText,
                    TotalPaymentsCount = allPayments.Count,
                    IssuedAt = DateTime.Now,
                    UserName = App.CurrentUsername
                };
                var document = SupplierPaymentsReportBuilder.Build(snapshot);
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تصدير مدفوعات الموردين", ex.InnerException ?? ex);
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            RequestRoute("home");
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        [GeneratedRegex("[^0-9.]+")]
        private static partial Regex DecimalRegex();

        private void DecimalTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = DecimalRegex().IsMatch(e.Text ?? string.Empty);
            // منع نقطة عشرية ثانية (مثل 1.2.3) التي تفشل في الربط بصمت
            if (!e.Handled && e.Text == "." && sender is TextBox tb && tb.Text.Contains('.'))
                e.Handled = true;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void RefreshCompanyInfo()
        {
            // هذه الدالة تسمح بتحديث معلومات الشركة في هذه الصفحة
            // سيتم استدعاؤها عند تغيير الإعدادات
            // يمكن إضافة منطق تحديث هنا إذا لزم
        }
    }
}
