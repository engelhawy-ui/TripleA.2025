// فحص الحقول وحفظ الفاتورة الداخلي والإلغاء.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using System.Windows.Input;
using Microsoft.Win32;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Windows.Data;
using System.Data;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Views.Ui;
using SimpleAccountingAppNew.ViewModels;

namespace SimpleAccountingAppNew
{
    partial class PurchaseInvoicesContent
    {

        // مسح خانة مربوطة لا يصفّر القيمة في النموذج: تاريخ
        // الفاتورة DateTime غير قابل للفراغ فيبقى التاريخ القديم،
        // وكمية/سعر بند بصيغة غير صالحة يبقيان الرقم القديم.
        // افحص SelectedDate ونص خانات الكمية/السعر الفعليين
        // (وValidation.GetHasError) قبل أي حفظ.
        private bool HasStaleInvoiceFieldText(out string message)
        {
            message = string.Empty;
            if (InvoiceDatePicker.SelectedDate == null
                || Validation.GetHasError(InvoiceDatePicker))
            {
                message = "خانة تاريخ الفاتورة فارغة أو غير صحيحة؛ أدخل تاريخ الفاتورة قبل الحفظ حتى لا تُحفظ بتاريخ سابق.";
                InvoiceDatePicker.Focus();
                return true;
            }
            foreach (var textBox in FindVisualChildren<TextBox>(InvoiceItemsDataGrid))
            {
                var expression = textBox.GetBindingExpression(TextBox.TextProperty);
                string? path = expression?.ParentBinding.Path.Path;
                if (path != nameof(PurchaseInvoiceItem.Quantity)
                    && path != nameof(PurchaseInvoiceItem.UnitPrice))
                    continue;
                var item = expression?.ResolvedSource as PurchaseInvoiceItem;
                decimal? modelValue = path == nameof(PurchaseInvoiceItem.Quantity)
                    ? item?.Quantity
                    : item?.UnitPrice;
                if (Validation.GetHasError(textBox)
                    || (string.IsNullOrWhiteSpace(textBox.Text) && modelValue.HasValue))
                {
                    message = path == nameof(PurchaseInvoiceItem.Quantity)
                        ? "خانة كمية أحد البنود فارغة أو غير صحيحة بينما ما زالت تحمل قيمة سابقة؛ صحّح الكمية أو احذف البند قبل الحفظ."
                        : "خانة سعر وحدة أحد البنود فارغة أو غير صحيحة بينما ما زالت تحمل قيمة سابقة؛ صحّح السعر أو احذف البند قبل الحفظ.";
                    textBox.Focus();
                    return true;
                }
            }
            return false;
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent)
            where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    yield return match;
                foreach (var descendant in FindVisualChildren<T>(child))
                    yield return descendant;
            }
        }

        private async System.Threading.Tasks.Task<bool> SaveInvoiceInnerAsync()
        {
            if (HasStaleInvoiceFieldText(out string staleFieldMessage))
            {
                AppDialogs.Show(staleFieldMessage, "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (SelectedPurchaseInvoice == null ||
                string.IsNullOrWhiteSpace(SelectedPurchaseInvoice.InvoiceNumber) ||
                SelectedPurchaseInvoice.SupplierOrContractorId == 0 ||
                SelectedPurchaseInvoice.InvoiceDate == default)
            {
                AppDialogs.Show("رقم الفاتورة، المورد، والتاريخ مطلوبون.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            CalculateTotalAmount();

            // مرتجع/خصم كامل لفاتورة دفع مباشر قائمة قد يصفّر صافيها؛
            // نسمح بالصفر هنا فقط حتى تعكس التسوية الأتعاب بالكامل بدل
            // إجبار المستخدم على حذف الفاتورة الموثقة. الجديد وOffice
            // يبقيان على قاعدة الإجمالي الموجب التاريخية.
            bool allowZeroClientDirectReturn =
                SelectedPurchaseInvoice.ID > 0 &&
                SelectedPurchaseInvoice.Payer != PurchaseInvoicePayer.Office &&
                SelectedPurchaseInvoice.TotalAmount == 0m;
            if (SelectedPurchaseInvoice.Items == null ||
                (!SelectedPurchaseInvoice.Items.Any(i => (i.Quantity ?? 0m) != 0m || (i.UnitPrice ?? 0m) != 0m) &&
                 !(allowZeroClientDirectReturn &&
                   SelectedPurchaseInvoice.Items.Any(i =>
                       !string.IsNullOrWhiteSpace(i.GeneralItem) ||
                       !string.IsNullOrWhiteSpace(i.ItemDescription)))))
            {
                AppDialogs.Show("أضف بندًا واحدًا على الأقل للفاتورة قبل الحفظ.", "بنود ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (SelectedPurchaseInvoice.Items.Any(i => (i.Quantity ?? 0m) < 0m || (i.UnitPrice ?? 0m) < 0m))
            {
                AppDialogs.Show("لا يمكن أن تكون الكمية أو سعر الوحدة بالسالب.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (SelectedPurchaseInvoice.TotalAmount < 0 ||
                (SelectedPurchaseInvoice.TotalAmount == 0 && !allowZeroClientDirectReturn))
            {
                AppDialogs.Show("إجمالي الفاتورة يجب أن يكون أكبر من صفر.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            string invoiceNumber = SelectedPurchaseInvoice.InvoiceNumber.Trim();
            if (_context.PurchaseInvoices.Any(pi => pi.ID != SelectedPurchaseInvoice.ID &&
                                                    pi.InvoiceNumber.Trim() == invoiceNumber))
            {
                AppDialogs.Show($"رقم الفاتورة {invoiceNumber} مستخدم بالفعل في فاتورة أخرى.", "رقم مكرر", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            // تاريخ مستقبلي تأكيد لا منع، بصياغة نوافذ الخزينة
            // نفسها؛ بعد تحققات البنود والإجمالي ورقم الفاتورة
            // وقبل تعديل الكائن أو روابطه فلا أثر عند الرفض.
            if (SelectedPurchaseInvoice.InvoiceDate.Date > DateTime.Today &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("التاريخ المختار في المستقبل. هل تريد المتابعة؟", "تأكيد التاريخ"))
            {
                return false;
            }
            SelectedPurchaseInvoice.InvoiceNumber = invoiceNumber;

            bool isClientDirect = SelectedPurchaseInvoice.Payer != PurchaseInvoicePayer.Office;
            bool savedApproved = SelectedPurchaseInvoice.IsApproved;
            decimal clientDirectFee = 0m;

            // تاريخ الفاتورة هو تاريخ الاعتماد دائمًا (لا خانة اعتماد):
            // معتمدة ← ApprovedAt = InvoiceDate، غير معتمدة ← null.
            SelectedPurchaseInvoice.ApprovedAt =
                PurchaseInvoicePageLogic.NormalizeApprovedAt(
                    SelectedPurchaseInvoice.IsApproved,
                    SelectedPurchaseInvoice.InvoiceDate);

            // ملاحظات الربط الخلفي (من الاختيار ومن الحفظ) لرسالة النجاح.
            var linkNotes = new List<string>(_pendingLinkNotes);
            if (isClientDirect)
            {
                if (!SelectedPurchaseInvoice.ClientId.HasValue)
                {
                    AppDialogs.Show("فاتورة الشراء التي يدفعها العميل مباشرة يجب أن ترتبط بعميل محدد.",
                        "عميل مطلوب", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }

                // ربط خلفي لعقد النسبة/مشروع الموقع؛ التعدد يُسأل عنه
                // الآن بحوار، وغياب عقد النسبة مع الاعتماد رسالة واضحة.
                string? linkError = EnsureClientDirectLinks(allowDialog: true, linkNotes);
                if (linkError == LinkChoiceCancelled)
                    return false; // ألغى المستخدم الاختيار؛ لا حفظ ولا تغيير مقصود
                if (linkError != null)
                {
                    AppDialogs.Show(linkError, "عقد نسبة مطلوب",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }

                SelectedPurchaseInvoice.IsPaid =
                    SelectedPurchaseInvoice.Payer == PurchaseInvoicePayer.ClientDirectPaid;

                if (SelectedPurchaseInvoice.ID > 0)
                {
                    var linkedOfficePayments = _context.SupplierPayments
                        .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID)
                        .ToList();
                    if (linkedOfficePayments.Count > 0)
                    {
                        AppDialogs.Show(
                            $"لا يمكن تحويل هذه الفاتورة إلى دفع عميل مباشر لأن عليها {linkedOfficePayments.Count} دفعة مكتب مرتبطة " +
                            $"بإجمالي {linkedOfficePayments.Sum(sp => sp.Amount):N2} ج.م.\n" +
                            "هذه الدفعات حركات خزينة حقيقية؛ احذفها أو فك ربطها من صفحة دفعات الموردين أولًا إن كانت مسجلة بالخطأ، أو أبقِ الفاتورة على المكتب.",
                            "دفعات مكتب مرتبطة", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return false;
                    }
                }

            }

            // تحذير مطابقة الازدواج: نفس المشتريات قد تكون مصروف
            // موقع مسجلًا — تسجيلها فاتورة أيضًا (دفع عميل مباشر أو
            // شراء مكتب نيابة ببند أتعاب) يضاعف التكلفة والأتعاب
            // والاسترداد، فلا يمر التطابق إلا بتأكيد صريح.
            if ((isClientDirect || SelectedPurchaseInvoice.FeeItemId.HasValue)
                && SelectedPurchaseInvoice.ClientId.HasValue)
            {
                var duplicateExpenses = await new SupervisionFeeService(_context)
                    .FindPotentialDuplicateExpensesAsync(
                        SelectedPurchaseInvoice.ClientId.Value,
                        SelectedPurchaseInvoice.SiteProjectId,
                        SelectedPurchaseInvoice.InvoiceDate,
                        SelectedPurchaseInvoice.TotalAmount);
                if (duplicateExpenses.Count > 0 &&
                    !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"يوجد {duplicateExpenses.Count} مصروف موقع بنفس التاريخ والمبلغ" + (SelectedPurchaseInvoice.SiteProjectId.HasValue ? " والمشروع" : " ولعميل الفاتورة نفسه") + $":\n{duplicateExpenses[0].Description} — {duplicateExpenses[0].Amount:N2} ج.م بتاريخ {duplicateExpenses[0].Date:yyyy-MM-dd}.\n\n" + "إن كان هو نفس الشراء، فحفظ الفاتورة أيضًا قد يضاعف التكلفة وأتعاب البند والاسترداد. هل تؤكد أنه شراء مختلف وتريد الحفظ؟", "احتمال ازدواج تسجيل"))
                {
                    return false;
                }
            }

            int syncedPaymentClients = 0;
            // بدء المعاملة داخل try: فشله نفسه يُبلَّغ برسالة الحفظ
            // بدل أن يخرج استثناءً غير ملتقط من معالج الزر.
            // committed يفصل مرحلتين لا يجوز خلطهما: قبل الالتزام
            // أي فشل تراجعٌ نظيف بلا تسجيل جزئي، وبعده الفاتورة
            // مسجلة فعلًا فلا Rollback على معاملة منتهية (كان
            // يرمي «SqliteTransaction has completed» ويخفي السبب
            // الحقيقي رغم تسجيل الفاتورة) ولا تنظيف متعقّب؛
            // خطوات الشاشة بعد الحفظ خارج المعاملة أسفل.
            IDbContextTransaction? transaction = null;
            bool committed = false;
            int savedInvoiceId = 0;
            bool savedHasFeeItem = false;
            var savedItems = new List<PurchaseInvoiceItem>();
            try
            {
                transaction = _context.Database.BeginTransaction();
                if (_isAddingNewInvoice)
                {
                    SelectedPurchaseInvoice.CreatedDate = DateTime.Now;
                    SelectedPurchaseInvoice.LastModifiedDate = DateTime.Now;
                    _context.PurchaseInvoices.Add(SelectedPurchaseInvoice);
                }
                else if (_isEditMode)
                {
                    SelectedPurchaseInvoice.LastModifiedDate = DateTime.Now;
                    _context.PurchaseInvoices.Update(SelectedPurchaseInvoice);
                }

                _context.SaveChanges();

                if (isClientDirect)
                {
                    // بعد أول حفظ وأصبح للفاتورة ID: الخدمة تحذف أي
                    // CostOfPurchase، وتسوّي استحقاق النسبة ومرآته فقط.
                    // لا CostOfPurchase جديد ولا خزينة ولا دفعة مورد هنا.
                    clientDirectFee = await new ClientDirectPurchaseService(_context)
                        .ReconcileInvoiceAsync(SelectedPurchaseInvoice, App.CurrentUsername);
                }
                else
                {
                    // فاتورة مكتب بلا بند: يصفّر أي استحقاق سابق ثم
                    // المسار التاريخي. مسندة لبند: شراء نيابة عن
                    // العميل يستحق أتعاب بنده فوق استرداد إجماليه.
                    clientDirectFee = await new ClientDirectPurchaseService(_context)
                        .ReconcileInvoiceAsync(SelectedPurchaseInvoice, App.CurrentUsername);

                    // حالة السداد تُشتق من الدفعات المرتبطة فعليًا حتى لا تنحرف
                    // عن الواقع؛ وإن لم توجد دفعات مرتبطة نعتمد على اختيار المستخدم.
                    decimal paidSoFar = _context.SupplierPayments
                        .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID)
                        .Sum(sp => (decimal?)sp.Amount) ?? 0m;
                    if (paidSoFar > 0)
                        SelectedPurchaseInvoice.IsPaid = paidSoFar >= SelectedPurchaseInvoice.TotalAmount;
                    string paymentStatus = SelectedPurchaseInvoice.IsPaid ? "Paid" : "Unpaid";

                    // معاملة تكلفة المشتريات المرتبطة: تحديث في مكانها (لا حذف وإعادة
                    // إنشاء، حتى لا يتغير معرفها وتنكسر أي روابط)، وحذف أي تكرار،
                    // وحذفها نهائيًا لو أصبح الإجمالي صفرًا.
                    var linkedTransactions = _context.Transactions
                        .Where(t => t.PurchaseInvoiceId == SelectedPurchaseInvoice.ID &&
                                    t.Type == TransactionType.CostOfPurchase)
                        .OrderBy(t => t.ID)
                        .ToList();

                    if (SelectedPurchaseInvoice.TotalAmount > 0)
                    {
                        string supplierName = !string.IsNullOrWhiteSpace(SupplierComboBox.Text) ? SupplierComboBox.Text : "مورد";
                        // اسم العميل من السجل المختار لا من نص القائمة:
                        // نصها صار اسم عرض مميزًا بالقطعة والكود
                        string clientName =
                            (ClientComboBox.SelectedItem as Client)?.OwnerName
                            ?? ClientsList.FirstOrDefault(
                                c => c.ID == SelectedPurchaseInvoice.ClientId)?.OwnerName
                            ?? "عميل";

                        var costTransaction = linkedTransactions.FirstOrDefault();
                        if (costTransaction == null)
                        {
                            costTransaction = new Transaction { Type = TransactionType.CostOfPurchase };
                            _context.Transactions.Add(costTransaction);
                        }
                        costTransaction.PaymentCode = SelectedPurchaseInvoice.InvoiceNumber;
                        costTransaction.Item = "تكلفة مشتريات";
                        costTransaction.Amount = SelectedPurchaseInvoice.TotalAmount;
                        costTransaction.Date = SelectedPurchaseInvoice.InvoiceDate;
                        costTransaction.Notes = $"فاتورة مشتريات رقم {SelectedPurchaseInvoice.InvoiceNumber}";
                        costTransaction.FromAccount = supplierName;
                        costTransaction.ToAccount = clientName;
                        costTransaction.Operation = "تحميل تكلفة";
                        costTransaction.ClientId = SelectedPurchaseInvoice.ClientId;
                        costTransaction.PurchaseInvoiceId = SelectedPurchaseInvoice.ID;
                        costTransaction.PaymentStatus = paymentStatus;

                        foreach (var duplicate in linkedTransactions.Skip(1))
                            _context.Transactions.Remove(duplicate);
                    }
                    else
                    {
                        _context.Transactions.RemoveRange(linkedTransactions);
                    }

                    // عميل الدفعات المرتبطة نسخة من عميل الفاتورة: مزامنته عند
                    // تغيير عميل الفاتورة حتى لا تُحسب الدفعة على عميلين في
                    // كشوف المورد المفلترة بعميل. إن أُلغي عميل الفاتورة تُترك
                    // الدفعات كما هي (مرجعها عندئذ عميلها المسجل).
                    if (SelectedPurchaseInvoice.ClientId.HasValue)
                    {
                        foreach (var linkedPayment in _context.SupplierPayments
                                     .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID &&
                                                  sp.CustomerId != SelectedPurchaseInvoice.ClientId))
                        {
                            linkedPayment.CustomerId = SelectedPurchaseInvoice.ClientId;
                            linkedPayment.Client = null;
                            syncedPaymentClients++;
                        }
                    }
                }

                _context.SaveChanges();

                // التقاط ما تحتاجه خطوات ما بعد الحفظ قبل الالتزام
                // وقبل ResetForm الذي يستبدل SelectedPurchaseInvoice
                // بفاتورة فارغة (كان فحص FeeItemId بعده يقرأ الفارغة
                // فلا تظهر رسالة أتعاب الشراء نيابة أبدًا).
                savedInvoiceId = SelectedPurchaseInvoice.ID;
                savedHasFeeItem = SelectedPurchaseInvoice.FeeItemId.HasValue;
                savedItems = SelectedPurchaseInvoice.Items?.ToList()
                    ?? new List<PurchaseInvoiceItem>();

                transaction.Commit();
                committed = true;
            }
            catch (Exception ex)
            {
                if (!committed)
                {
                    // تراجع فقط إن كانت المعاملة ما تزال مفتوحة
                    // فعلًا: إن رمى Commit نفسه بعد اكتمالها في
                    // SQLite فلا معاملة حالية، وRollback عندئذ يرمي
                    // «has completed» ويخفي الخطأ الأصلي. وفشل
                    // التراجع نفسه يُسجَّل ولا يحجب سبب الفشل.
                    bool transactionStillOpen = transaction != null
                        && _context.Database.CurrentTransaction != null;
                    if (transactionStillOpen)
                    {
                        try
                        {
                            transaction!.Rollback();
                        }
                        catch (Exception rollbackEx)
                        {
                            App.LogException(rollbackEx,
                                "PurchaseInvoiceSaveRollback");
                        }
                    }
                    // سياق ثابت طويل العمر: تنظيف المتعقّب بعد
                    // التراجع فلا تُكتب فاتورة/مرايا فاشلة جزئيًا
                    // مع حفظ لاحق؛ إعادة الحفظ تعيد الإضافة/التحديث.
                    // لا تنظيف إن اكتملت المعاملة رغم رمي Commit:
                    // البيانات قد تكون مسجلة والمتعقّب سليم.
                    if (transaction == null || transactionStillOpen)
                        _context.DiscardPendingChanges();
                }
                ArabicError.Show(Window.GetWindow(this), "حفظ فاتورة المشتريات", ex.InnerException ?? ex);
                return false;
            }
            finally
            {
                transaction?.Dispose();
            }

            // ما بعد الالتزام: الفاتورة مسجلة نهائيًا. فشل تحديث
            // الشاشة/اقتراح دفتر الأسعار هنا ليس فشل حفظ ولا
            // يستدعي تراجعًا؛ يُسجَّل ويُقال للمستخدم إن الحفظ تم
            // وتعذّر التحديث فقط، ويبقى النجاح نجاحًا.
            try
            {
                PreparePriceBookUpdateSuggestions(savedInvoiceId, savedItems);

                LoadPurchaseInvoices();
                ResetForm();

                string clientDirectMessage = !isClientDirect
                    ? savedHasFeeItem && savedApproved
                        ? $"\nشراء نيابة عن العميل: إجمالي الفاتورة مسترد منه، وأتعاب بندها المستحقة {clientDirectFee:N2} ج.م فوقه بلا ازدواج."
                        : string.Empty
                    : !savedApproved
                        ? "\nلم تُستحق أتعاب إشراف بعد لأن الفاتورة غير معتمدة."
                        : clientDirectFee > 0m
                            ? $"\nأتعاب إشراف مستحقة على العميل: {clientDirectFee:N2} ج.م فقط؛ لم يدخل مبلغ المشتريات خزينة المكتب ولم يُسجل مديونية مورد عليه."
                            : "\nصافي أتعاب الإشراف المستحقة صفر بعد التقريب/التسوية.";
                string linkMessage = linkNotes.Count > 0
                    ? "\n" + string.Join("\n", linkNotes.Distinct())
                    : string.Empty;
                AppDialogs.Show("تم حفظ الفاتورة بنجاح." + clientDirectMessage + linkMessage +
                    (syncedPaymentClients > 0
                        ? $"\nحُدّث عميل {syncedPaymentClients} دفعة مرتبطة ليطابق عميل الفاتورة."
                        : string.Empty),
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                ShowPendingPriceBookUpdates();
            }
            catch (Exception ex)
            {
                App.LogException(ex, "PurchaseInvoiceSavePostCommit");
                AppDialogs.Show(
                    "تم حفظ الفاتورة بنجاح، لكن تعذّر تحديث الشاشة بعد الحفظ. أعد فتح صفحة فواتير المشتريات للتحقق من ظهورها، ولا تحفظها مرة أخرى حتى لا تتكرر.",
                    "تم الحفظ", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return true;
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            // استرجاع أي تعديلات/حذف بنود غير محفوظة على السياق الثابت،
            // حتى لا تُحفظ لاحقًا بالصدفة عند أي SaveChanges آخر.
            int cancelledInvoiceId = SelectedPurchaseInvoice?.ID ?? 0;
            foreach (var entry in _context.ChangeTracker.Entries().ToList())
            {
                bool isInvoiceGraph = entry.Entity is PurchaseInvoice || entry.Entity is PurchaseInvoiceItem;
                bool isInvoiceAccrual = entry.Entity is SupervisionFeeAccrual accrual &&
                    accrual.SourceType == SupervisionAccrualSource.PurchaseInvoicePercentage &&
                    accrual.SourceId == cancelledInvoiceId;
                bool isInvoiceTransaction = entry.Entity is Transaction transaction &&
                    transaction.PurchaseInvoiceId == cancelledInvoiceId;
                bool isInvoicePayment = entry.Entity is SupplierPayment payment &&
                    payment.PurchaseInvoiceId == cancelledInvoiceId;
                if (isInvoiceGraph || isInvoiceAccrual || isInvoiceTransaction || isInvoicePayment)
                {
                    if (entry.State == EntityState.Added)
                        entry.State = EntityState.Detached;
                    else if (entry.State == EntityState.Modified || entry.State == EntityState.Deleted)
                        entry.Reload();
                }
            }
            ResetForm();
            LoadPurchaseInvoices();
        }
    }
}
