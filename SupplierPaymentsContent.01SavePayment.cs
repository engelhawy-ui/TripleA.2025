// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SupplierPaymentsContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class SupplierPaymentsContent
    {
        private async void LoadFilteredPurchaseInvoices()
        {
            int loadSequence = ++_filteredInvoicesLoadSequence;
            try
            {
                PurchaseInvoicesList.Clear();

                var supplierId = SelectedSupplierPayment?.SupplierOrContractorId;
                var clientId = SelectedSupplierPayment?.CustomerId;
                var fromDate = FromDateFilter.SelectedDate;
                var toDate = ToDateFilter.SelectedDate;
                var minAmount = decimal.TryParse(MinAmountFilter.Text, out var parsedMinAmount) ? parsedMinAmount : (decimal?)null;

                decimal totalOutstanding = 0;
                int invoiceCount = 0;

                // جلب جميع المدفوعات المربوطة بالفواتير
                var invoicePayments = await _dbContext.SupplierPayments
                    .Where(sp => sp.PurchaseInvoiceId.HasValue)
                    .GroupBy(sp => sp.PurchaseInvoiceId!.Value)
                    .Select(g => new { InvoiceId = g.Key, TotalPaid = g.Sum(sp => sp.Amount) })
                    .ToListAsync();
                if (loadSequence != _filteredInvoicesLoadSequence)
                    return;

                var paidAmounts = invoicePayments.ToDictionary(x => x.InvoiceId, x => x.TotalPaid);

                // فواتير دفع العميل المباشر لا تظهر هنا أصلًا: ليست مديونية
                // مورد على المكتب، وسداد العميل يُسجل بتغيير حالة الفاتورة
                // من صفحة المشتريات لا بدفعة خزينة مكتبية.
                IQueryable<PurchaseInvoice> query = _dbContext.PurchaseInvoices
                    .Include(pi => pi.SupplierOrContractor)
                    .Include(pi => pi.Client)
                    .Where(pi => pi.Payer == PurchaseInvoicePayer.Office);

                // فلاتر المورد والعميل مستقلة: كل فلتر يعمل وحده
                // أو مع الآخر (كان فلتر العميل لا يعمل إلا مع مورد).
                if (supplierId.HasValue)
                    query = query.Where(pi =>
                        pi.SupplierOrContractorId == supplierId.Value);
                if (clientId.HasValue)
                    query = query.Where(pi => pi.ClientId == clientId.Value);

                // تطبيق فلاتر التاريخ
                if (fromDate.HasValue)
                {
                    query = query.Where(pi => pi.InvoiceDate >= fromDate.Value);
                }

                if (toDate.HasValue)
                {
                    query = query.Where(pi => pi.InvoiceDate <= toDate.Value);
                }

                // تطبيق فلتر المبلغ الأدنى
                if (minAmount.HasValue)
                {
                    query = query.Where(pi => pi.TotalAmount >= minAmount.Value);
                }

                var filteredInvoices = await query.OrderBy(pi => pi.InvoiceDate).ToListAsync();
                if (loadSequence != _filteredInvoicesLoadSequence)
                    return;

                foreach (var invoice in filteredInvoices)
                {
                    // حساب المبلغ المتبقي
                    var totalPaid = paidAmounts.ContainsKey(invoice.ID) ? paidAmounts[invoice.ID] : 0;
                    var remainingBalance = invoice.TotalAmount - totalPaid;

                    // تعيين المبلغ المتبقي
                    invoice.RemainingAmount = remainingBalance;

                    // تحديد ما إذا كانت الفاتورة متأخرة (أكثر من 30 يوم)
                    var daysSinceInvoice = (DateTime.Now - invoice.InvoiceDate).Days;
                    invoice.IsDelayed = daysSinceInvoice > 30;

                    // قائمة الاختيار للمفتوحة فقط (متبقٍ موجب)
                    if (remainingBalance > 0)
                    {
                        PurchaseInvoicesList.Add(invoice);
                        invoiceCount++;
                    }
                }

                // دفعات «على الحساب» (بلا فاتورة مرتبطة) في نطاق
                // الفلاتر نفسه: تخصم من المستحق الفعلي كما في
                // كشف المورد، وتجاهلها كان يضخّم الترويسة بمبالغ
                // مسددة فعلًا. الفلترة هنا دفعًا إلى SQL، والحساب
                // نفسه في FinancialSummaryService يعيد التحقق.
                var onAccountQuery = _dbContext.SupplierPayments
                    .AsNoTracking()
                    .Where(sp => !sp.PurchaseInvoiceId.HasValue);
                if (supplierId.HasValue)
                    onAccountQuery = onAccountQuery.Where(sp =>
                        sp.SupplierOrContractorId == supplierId.Value);
                if (clientId.HasValue)
                    onAccountQuery = onAccountQuery.Where(sp =>
                        sp.CustomerId == clientId.Value);
                if (fromDate.HasValue)
                    onAccountQuery = onAccountQuery.Where(sp =>
                        sp.PaymentDate >= fromDate.Value);
                if (toDate.HasValue)
                    onAccountQuery = onAccountQuery.Where(sp =>
                        sp.PaymentDate <= toDate.Value);
                var onAccountPayments = await onAccountQuery.ToListAsync();
                if (loadSequence != _filteredInvoicesLoadSequence)
                    return;

                // المستحق الفعلي بتعريف كشف المورد موقّعًا لكل
                // الفواتير المفلترة ناقص دفعات على الحساب أعلاه:
                // بواقي سالبة (مدفوع زيادة) تخصم منه، لا جمع
                // للبواقي الموجبة فقط فيضخّم المستحق.
                totalOutstanding =
                    FinancialSummaryService.SupplierFilteredOutstandingTotal(
                        filteredInvoices, paidAmounts, onAccountPayments,
                        supplierId, clientId, fromDate, toDate);
                TotalOutstandingText.Text = $"{totalOutstanding:N2} ج.م";
                InvoiceCountText.Text =
                    $"({invoiceCount} فاتورة مفتوحة من {filteredInvoices.Count} بالفلتر)";
            }
            catch (Exception ex)
            {
                if (loadSequence == _filteredInvoicesLoadSequence)
                    ArabicError.Show(Window.GetWindow(this), "تحميل فواتير المورد", ex.InnerException ?? ex);
            }
        }

        // اقتراحات الملاحظات من أحدث 2000 دفعة كقيم فقط، مرتبة
        // بالتكرار ثم الأحدث؛ فشلها لا يعطل الصفحة.
        private void RefreshNotesSuggestions()
        {
            try
            {
                var previous = _dbContext.SupplierPayments.AsNoTracking()
                    .OrderByDescending(sp => sp.PaymentDate)
                    .ThenByDescending(sp => sp.ID)
                    .Take(2000)
                    .Select(sp => new { sp.Notes, sp.PaymentDate })
                    .ToList();
                _notesSuggestions = FasterEntryLogic.RankSuggestions(
                    previous.Select(sp => new FasterEntryLogic.SuggestionSource(
                        sp.Notes, sp.PaymentDate)));
            }
            catch
            {
                _notesSuggestions = Array.Empty<string>();
            }
        }

        private string GenerateTransactionNumber()
        {
            try
            {
                // أكبر رقم عددي بين أكواد pay- (الفرز النصي ينكسر عند pay-1000
                // لأن "pay-999" أكبر نصيًا من "pay-1000" فيتكرر الكود)
                int maxNumber = 0;
                foreach (var code in _dbContext.SupplierPayments
                             .Where(sp => sp.TransactionNumber.StartsWith("pay-"))
                             .Select(sp => sp.TransactionNumber)
                             .ToList())
                {
                    if (int.TryParse(code.Substring(4), out int parsed) && parsed > maxNumber)
                        maxNumber = parsed;
                }

                return $"pay-{(maxNumber + 1):D2}";
            }
            catch
            {
                // في حالة حدوث خطأ، استخدم القيمة الافتراضية
                return "pay-01";
            }
        }

        private async void SavePayment_Click(object sender, RoutedEventArgs e)
            => await SavePaymentCoreAsync(saveAndAddAnother: false);

        private async void SaveAndAddAnotherButton_Click(object sender, RoutedEventArgs e)
            => await SavePaymentCoreAsync(saveAndAddAnother: true);

        // مسار حفظ دفعة المورد الأصلي الوحيد: الحفظ العادي و«حفظ
        // وإضافة أخرى» يمران هنا بمرآة الخزينة ومزامنة حالة
        // الفاتورة والصلاحيات نفسها.
        private async Task SavePaymentCoreAsync(bool saveAndAddAnother)
        {
            if (_isSaving)
                return;
            _isSaving = true;
            SavePaymentButton.SetCurrentValue(IsEnabledProperty, false);
            SaveAndAddAnotherButton.SetCurrentValue(IsEnabledProperty, false);
            CancelEditButton.SetCurrentValue(IsEnabledProperty, false);
            try
            {
                await SavePaymentCoreInnerAsync(saveAndAddAnother);
            }
            finally
            {
                _isSaving = false;
                // SetCurrentValue يحفظ ربط IsEnabled بـ IsEditing:
                // بعد نجاح الحفظ IsEditing=false فتبقى معطلة، وبعد
                // رفض تحقق تبقى مفعّلة للتصحيح وإعادة الحفظ
                SavePaymentButton.SetCurrentValue(IsEnabledProperty, IsEditing);
                SaveAndAddAnotherButton.SetCurrentValue(IsEnabledProperty, IsEditing);
                CancelEditButton.SetCurrentValue(IsEnabledProperty, IsEditing);
            }
        }

        private async Task SavePaymentCoreInnerAsync(bool saveAndAddAnother)
        {
            if (!IsEditing)
            {
                AppDialogs.Show("يجب تفعيل وضع التعديل لحفظ التغييرات.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (SelectedSupplierPayment == null)
            {
                AppDialogs.Show("الرجاء اختيار أو إضافة دفعة أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // مسح خانة مربوطة لا يصفّر القيمة في النموذج (المبلغ
            // decimal والتاريخ DateTime غير قابلين للفراغ) فيبقى
            // الرقم/التاريخ القديم: افحص نص الخانة وSelectedDate
            // الفعليين قبل أي حفظ حتى لا تُحفظ قيمة سابقة صامتة
            if (string.IsNullOrWhiteSpace(AmountTextBox.Text)
                || Validation.GetHasError(AmountTextBox))
            {
                AppDialogs.Show("خانة المبلغ فارغة أو غير صحيحة؛ أدخل مبلغ الدفعة قبل الحفظ حتى لا تُحفظ بمبلغ سابق.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                AmountTextBox.Focus();
                return;
            }
            if (PaymentDatePicker.SelectedDate == null
                || Validation.GetHasError(PaymentDatePicker))
            {
                AppDialogs.Show("خانة تاريخ الدفع فارغة أو غير صحيحة؛ أدخل تاريخ الدفع قبل الحفظ حتى لا تُحفظ بتاريخ سابق.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                PaymentDatePicker.Focus();
                return;
            }

            if (!PermissionService.RequireOrWarn(
                    _isNewEntry ? AppPermission.Create : AppPermission.Edit, Window.GetWindow(this)))
                return;

            if (SelectedSupplierPayment.SupplierOrContractorId <= 0)
            {
                AppDialogs.Show("الرجاء اختيار المورد.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (string.IsNullOrEmpty(SelectedSupplierPayment.TransactionNumber))
            {
                SelectedSupplierPayment.TransactionNumber = GenerateTransactionNumber();
            }

            if (SelectedSupplierPayment.Amount <= 0)
            {
                AppDialogs.Show("الرجاء إدخال مبلغ صحيح (أكبر من صفر).", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (SelectedSupplierPayment.PaymentDate == default)
            {
                AppDialogs.Show("الرجاء إدخال تاريخ الدفع.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (string.IsNullOrEmpty(SelectedSupplierPayment.PaymentMethod))
            {
                AppDialogs.Show("الرجاء اختيار طريقة دفع.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (SelectedSupplierPayment.PaymentMethod == "عهدة" && SelectedSupplierPayment.EmployeeId == null)
            {
                AppDialogs.Show("الرجاء اختيار الموظف في حالة الدفع بنظام العهدة.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // تاريخ مستقبلي تأكيد لا منع، بصياغة نوافذ الخزينة
            // نفسها؛ قبل ربط العميل/الفاتورة وتأكيد تجاوز
            // المتبقي فلا أثر عند الرفض.
            if (SelectedSupplierPayment.PaymentDate.Date > DateTime.Today &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("التاريخ المختار في المستقبل. هل تريد المتابعة؟", "تأكيد التاريخ"))
            {
                return;
            }

            // دفعة غير عهدة لا تحمل موظفًا: اختيار سابق من طريقة
            // عهدة لا يلتصق بدفعة كاش/محفظة/بنك عند الحفظ
            if (SelectedSupplierPayment.PaymentMethod != "عهدة")
            {
                SelectedSupplierPayment.EmployeeId = null;
                SelectedSupplierPayment.Employee = null;
            }

            if (SelectedSupplierPayment.CustomerId.HasValue)
            {
                var client = await _dbContext.Clients.FindAsync(SelectedSupplierPayment.CustomerId.Value);
                SelectedSupplierPayment.Client = client;
                if (client == null)
                {
                    AppDialogs.Show("لم يتم العثور على العميل المحدد، سيتم الحفظ بدون عميل.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                    SelectedSupplierPayment.CustomerId = null;
                }
            }
            else
            {
                SelectedSupplierPayment.Client = null;
            }

            // فاتورة مرتبطة: تحقق الربط أولًا، وحكم التجاوز
            // نفسه لسياسة نقطة 8 أدناه لا لتأكيد متابعة وحده
            bool correctedPaymentClient = false;
            PurchaseInvoice? linkedInvoiceForOverrun = null;
            if (SelectedSupplierPayment.PurchaseInvoiceId.HasValue)
            {
                var linkedInvoice = await _dbContext.PurchaseInvoices
                    .AsNoTracking()
                    .FirstOrDefaultAsync(pi => pi.ID == SelectedSupplierPayment.PurchaseInvoiceId.Value);
                if (linkedInvoice != null)
                {
                    // فاتورة مورد آخر لا تُربط بدفعة هذا المورد مهما
                    // وصلت إليها (قائمة قديمة/بيانات سابقة): الربط
                    // الخاطئ يجعل الدفعة دائنة في كشف مورد ومدينة
                    // فاتورة مورد آخر فلا يستقيم كشف أيٍّ منهما.
                    if (linkedInvoice.SupplierOrContractorId
                        != SelectedSupplierPayment.SupplierOrContractorId)
                    {
                        AppDialogs.Show(
                            $"الفاتورة {linkedInvoice.InvoiceNumber} تابعة لمورد آخر غير مورد الدفعة المختار، لذلك لا يمكن ربط هذه الدفعة بها ولا حفظها عليها.\n" +
                            "اختر فاتورة من فواتير المورد المختار، أو غيّر مورد الدفعة ليوافق مورد الفاتورة، ثم احفظ.",
                            "فاتورة مورد آخر", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    if (linkedInvoice.Payer != PurchaseInvoicePayer.Office)
                    {
                        AppDialogs.Show(
                            $"الفاتورة {linkedInvoice.InvoiceNumber} مسجلة على أن العميل يدفع للمورد مباشرة، لذلك لا يمكن تسجيل دفعة مكتب عليها من صفحة دفعات الموردين.\n" +
                            "عند سداد العميل للمورد غيّر حالة الفاتورة من صفحة المشتريات إلى «العميل دفع للمورد مباشرة»؛ لا تُنشأ هنا حركة خزينة ولا مديونية مورد على المكتب.",
                            "فاتورة دفع عميل مباشر", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    // عميل الدفعة المرتبطة بفاتورة هو عميل الفاتورة نفسه؛
                    // اختلافه يجعل الدفعة تظهر دائنة في كشفَي عميلين
                    if (linkedInvoice.ClientId.HasValue &&
                        SelectedSupplierPayment.CustomerId != linkedInvoice.ClientId)
                    {
                        SelectedSupplierPayment.CustomerId = linkedInvoice.ClientId;
                        SelectedSupplierPayment.Client = CustomersList
                            .FirstOrDefault(c => c.ID == linkedInvoice.ClientId.Value);
                        correctedPaymentClient = true;
                    }
                    linkedInvoiceForOverrun = linkedInvoice;
                }
            }

            // نقطة 8: تجاوز متبقي الفاتورة — أو رصيد المورد
            // المفتوح الكلي إن لم ترتبط الدفعة بفاتورة — وتجاوز
            // رصيد حساب الخزينة المصدر (لم يكن يُفحص أصلًا رغم
            // مرآة الخزينة الخارجة) حكمها واحد: اعتماد صاحب
            // صلاحية ApproveBalanceOverrun بسبب مصنّف ومكتوب
            // داخل الحد السالب الصلب، وإلا رفض بلا حفظ وبيانات
            // النموذج كما هي.
            if (SelectedSupplierPayment.PaymentMethod == "عهدة"
                && SelectedSupplierPayment.Employee == null
                && SelectedSupplierPayment.EmployeeId.HasValue)
            {
                SelectedSupplierPayment.Employee = await _dbContext
                    .Employees.FindAsync(
                        SelectedSupplierPayment.EmployeeId.Value);
            }
            string overrunFromAccount =
                SelectedSupplierPayment.PaymentMethod == "عهدة"
                    ? $"عهدة {(SelectedSupplierPayment.Employee?.Name ?? "غير محدد")}"
                    : SelectedSupplierPayment.PaymentMethod ?? "غير محدد";
            var overrunChecks = await ComputeSupplierOverrunChecksAsync(
                linkedInvoiceForOverrun, overrunFromAccount);
            var overrunApproval = OverrunApprovalDialog.TryApprove(
                Window.GetWindow(this), overrunChecks, "دفعة المورد");
            if (!overrunApproval.CanProceed)
                return;

            SelectedSupplierPayment.SupplierOrContractor = await _dbContext.SuppliersOrContractors.FindAsync(SelectedSupplierPayment.SupplierOrContractorId);

            IDbContextTransaction? transactionScope = null;
            try
            {
                transactionScope = await _dbContext.Database.BeginTransactionAsync();

                // إعادة حساب التجاوز داخل معاملة الحفظ قبل أي
                // كتابة: رصيد تغيّر بعد الاعتماد فزاد التجاوز
                // أو كسر الحد الصلب لا يغطيه الاعتماد السابق.
                var recomputedOverrunChecks =
                    await ComputeSupplierOverrunChecksAsync(
                        linkedInvoiceForOverrun, overrunFromAccount);
                if (!OverrunPolicyService.ApprovalStillCovers(
                        overrunChecks, recomputedOverrunChecks))
                {
                    transactionScope.Rollback();
                    AppDialogs.Show(
                        "تغيّرت الأرصدة بعد اعتماد التجاوز فلم يعد الاعتماد يغطي الحفظ الحالي، لذلك لم تُحفظ الدفعة.\n" +
                        OverrunPolicyService.DescribeChecks(
                            recomputedOverrunChecks.Where(
                                c => c.IsOverrun)) +
                        "\nراجع المبلغ والأرصدة ثم احفظ من جديد ليُعتمد التجاوز الحالي بسبب جديد إن لزم.",
                        "تجاوز رصيد تغيّر", MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                // سبب الاعتماد يدخل سجل التدقيق (AuditEntry)
                // في معاملة حفظ الدفعة ومرآة الخزينة نفسها:
                // فشل أي جزء يلغي الكل فلا تجاوز بلا سجل.
                using var overrunAuditScope =
                    overrunApproval.AuditReason == null
                        ? null
                        : DataAuditService.BeginReasonScope(
                            overrunApproval.AuditReason);

                // اعتماد التجاوز يُسجَّل في جدوله المستقل داخل
                // معاملة الدفعة نفسها (نقطة 8): لا اعتماد
                // يتيم ولا تجاوز محفوظ بلا سجل اعتماد. معرّف
                // الدفعة الجديدة يولد داخل الحفظ فيبقى الربط
                // بالحركة والوقت والأرقام، والقائمة بمعرّفها.
                OverrunApprovalService.AddToContext(
                    _dbContext, overrunApproval.Approval,
                    nameof(SupplierPayment),
                    _isNewEntry
                        ? null
                        : SelectedSupplierPayment.ID);

                int? oldInvoiceId = null;
                if (!_isNewEntry)
                {
                    var existingPayment = await _dbContext.SupplierPayments.AsNoTracking().FirstOrDefaultAsync(sp => sp.ID == SelectedSupplierPayment.ID);
                    if (existingPayment != null)
                    {
                        oldInvoiceId = existingPayment.PurchaseInvoiceId;
                    }
                }

                if (_isNewEntry)
                {
                    _dbContext.SupplierPayments.Add(SelectedSupplierPayment);
                }
                else
                {
                    _dbContext.SupplierPayments.Update(SelectedSupplierPayment);
                }

                await ConcurrencyConflictPresenter.SaveChangesOrThrowArabicAsync(_dbContext);

                string fromAccountName = SelectedSupplierPayment.PaymentMethod == "عهدة"
                    ? $"عهدة {(SelectedSupplierPayment.Employee?.Name ?? "غير محدد")}"
                    : SelectedSupplierPayment.PaymentMethod ?? "غير محدد";

                var treasuryAccount = await _dbContext.TreasuryAccounts.FirstOrDefaultAsync(ta => ta.AccountName == fromAccountName);
                if (treasuryAccount == null)
                {
                    treasuryAccount = new TreasuryAccount { AccountName = fromAccountName };
                    _dbContext.TreasuryAccounts.Add(treasuryAccount);
                }

                // مرآة الخزينة: تحديث في مكانها بدل الحذف وإعادة الإنشاء
                // (حتى لا يتغير معرفها/SyncId مع كل تعديل وتضطرب المزامنة)
                var existingTreasuryTransactions = await _dbContext.TreasuryTransactions
                    .Where(t => t.RelatedAccountId == SelectedSupplierPayment.ID && t.Type == TransactionType.PaySupplier)
                    .OrderBy(t => t.Id)
                    .ToListAsync();

                var supplierName = SelectedSupplierPayment.SupplierOrContractor?.Name ?? "غير محدد";
                var treasuryTransaction = existingTreasuryTransactions.FirstOrDefault();
                if (treasuryTransaction == null)
                {
                    treasuryTransaction = new TreasuryTransaction { Type = TransactionType.PaySupplier };
                    _dbContext.TreasuryTransactions.Add(treasuryTransaction);
                }
                treasuryTransaction.Date = SelectedSupplierPayment.PaymentDate;
                treasuryTransaction.Amount = SelectedSupplierPayment.Amount;
                treasuryTransaction.Description = $"دفع للمورد {supplierName}";
                treasuryTransaction.FromAccount = fromAccountName;
                treasuryTransaction.ToAccount = supplierName;
                treasuryTransaction.RelatedAccountId = SelectedSupplierPayment.ID;
                treasuryTransaction.EmployeeId =
                    SelectedSupplierPayment.PaymentMethod == "عهدة" ? SelectedSupplierPayment.EmployeeId : null;

                foreach (var duplicate in existingTreasuryTransactions.Skip(1))
                    _dbContext.TreasuryTransactions.Remove(duplicate);

                await ConcurrencyConflictPresenter.SaveChangesOrThrowArabicAsync(_dbContext);

                // مزامنة حالة سداد الفاتورة (الحالية والسابقة إن تغيّرت)
                await UpdateInvoicePaymentStatusAsync(SelectedSupplierPayment.PurchaseInvoiceId);
                if (oldInvoiceId.HasValue && oldInvoiceId != SelectedSupplierPayment.PurchaseInvoiceId)
                    await UpdateInvoicePaymentStatusAsync(oldInvoiceId);
                await ConcurrencyConflictPresenter.SaveChangesOrThrowArabicAsync(_dbContext);

                await transactionScope.CommitAsync();

                int savedPaymentId = SelectedSupplierPayment.ID;
                bool wasNewPayment = _isNewEntry;
                decimal savedAmount = SelectedSupplierPayment.Amount;
                string savedSupplierName =
                    SelectedSupplierPayment.SupplierOrContractor?.Name ?? "المورد";
                // إبقاء سياق الدفعة التالية قبل مسح النموذج
                _retainedSupplierId = SelectedSupplierPayment.SupplierOrContractorId;
                _retainedPaymentMethod = SelectedSupplierPayment.PaymentMethod;
                _retainedPaymentDate = SelectedSupplierPayment.PaymentDate;
                _retainedEmployeeId = SelectedSupplierPayment.EmployeeId;
                ClearFields();
                _isNewEntry = false;
                IsEditing = false;
                await ReloadSupplierPayments();
                RefreshNotesSuggestions();

                if (saveAndAddAnother)
                    StartNewPayment();

                bool offerReceipt = FasterEntryLogic.ShouldOfferReceiptPrint(
                    PermissionService.CurrentRole, wasNewPayment,
                    receiptEligible: true);
                ToastNotificationWindow.ShowSuccess(
                    "تم حفظ الدفعة",
                    $"حُفظت دفعة {savedSupplierName} — {savedAmount:N2} ج.م"
                    + (correctedPaymentClient
                        ? " صُحّح عميل الدفعة ليطابق عميل الفاتورة المرتبطة."
                        : string.Empty)
                    + (overrunApproval.AuditReason != null
                        ? " تجاوز معتمد مسجل بسببه في سجل التدقيق."
                        : string.Empty)
                    + (saveAndAddAnother
                        ? " — جاهز لدفعة أخرى بنفس المورد وطريقة الدفع والتاريخ."
                        : string.Empty),
                    offerReceipt ? "طباعة إيصال" : null,
                    offerReceipt
                        ? () => { _ = PrintReceiptForPaymentAsync(savedPaymentId); }
                        : null);

                if (saveAndAddAnother)
                {
                    AmountTextBox.Focus();
                    AmountTextBox.SelectAll();
                }

                // كشف حساب المورد المستضاف يعيد تحميله عند
                // تفعيل وجهته (OnShellRefresh) فيرى الدفعة.
            }
            catch (Exception ex)
            {
                transactionScope?.Rollback();
                App.LogException(ex, "SupplierPayments.Save");
                ArabicError.Show(Window.GetWindow(this), "حفظ دفعة المورد", ex.InnerException ?? ex);
            }
        }

        // فحوص تجاوز دفعة المورد الحالية (نقطة 8) من قاعدة
        // البيانات مباشرة، مستبعدة الدفعة نفسها ومرآة خزينتها
        // عند التعديل: مرتبطة بفاتورة تُقاس على متبقيها، وغير
        // المرتبطة على رصيد المورد المفتوح الكلي (فواتيره على
        // المكتب ناقص دفعاته الأخرى — مورد بلا فواتير رصيده
        // صفر فالدفعة كلها مقدمة تحتاج اعتمادًا قصدًا)، ودائمًا
        // أثرها في حساب الخزينة المصدر بحدّه الصلب (عهدة
        // صاحبها بعينه لا مجموع العهد).
        private async Task<IReadOnlyList<OverrunCheck>>
            ComputeSupplierOverrunChecksAsync(
                PurchaseInvoice? linkedInvoice, string fromAccount)
        {
            var payment = SelectedSupplierPayment!;
            var checks = new List<OverrunCheck>();

            if (linkedInvoice != null)
            {
                decimal paidByOthers = await _dbContext.SupplierPayments
                    .AsNoTracking()
                    .Where(sp => sp.PurchaseInvoiceId == linkedInvoice.ID &&
                                 sp.ID != payment.ID)
                    .SumAsync(sp => (decimal?)sp.Amount) ?? 0m;
                checks.Add(OverrunPolicyService.InvoiceCheck(
                    linkedInvoice.InvoiceNumber,
                    linkedInvoice.TotalAmount,
                    linkedInvoice.TotalAmount - paidByOthers,
                    payment.Amount));
            }
            else
            {
                decimal invoicesTotal = await _dbContext.PurchaseInvoices
                    .AsNoTracking()
                    .Where(pi => pi.SupplierOrContractorId
                                     == payment.SupplierOrContractorId
                                 && pi.Payer == PurchaseInvoicePayer.Office)
                    .SumAsync(pi => (decimal?)pi.TotalAmount) ?? 0m;
                decimal otherPayments = await _dbContext.SupplierPayments
                    .AsNoTracking()
                    .Where(sp => sp.SupplierOrContractorId
                                     == payment.SupplierOrContractorId
                                 && sp.ID != payment.ID)
                    .SumAsync(sp => (decimal?)sp.Amount) ?? 0m;
                checks.Add(
                    OverrunPolicyService.SupplierOpenBalanceCheck(
                        payment.SupplierOrContractor?.Name
                            ?? "المورد المختار",
                        invoicesTotal - otherPayments,
                        payment.Amount));
            }

            decimal treasuryBalance =
                await OverrunPolicyService.GetExactAccountBalanceAsync(
                    _dbContext.TreasuryTransactions.AsNoTracking(),
                    fromAccount);
            if (!_isNewEntry)
            {
                // مرآة هذه الدفعة القائمة مخصومة من الرصيد
                // فعلًا: تُردّ قبل القياس حتى لا يُحسب تعديلها
                // خروجًا مزدوجًا.
                decimal ownMirror = await _dbContext.TreasuryTransactions
                    .AsNoTracking()
                    .Where(t => t.RelatedAccountId == payment.ID
                                && t.Type == TransactionType.PaySupplier
                                && t.FromAccount == fromAccount)
                    .SumAsync(t => (decimal?)t.Amount) ?? 0m;
                treasuryBalance += ownMirror;
            }
            checks.Add(OverrunPolicyService.TreasuryCheck(
                fromAccount, treasuryBalance, payment.Amount,
                OverrunPolicyService.TreasuryHardFloorFor(fromAccount)));
            return checks;
        }
    }
}
