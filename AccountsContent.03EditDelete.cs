// تكرار الحركة وخامات العميل المباشرة وتعديل الحركة وحذفها.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views;
using Microsoft.EntityFrameworkCore.Storage;
using System.Globalization;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AccountsContent
    {

        // «تكرار» حركة عميل: ملء نموذج الإضافة من مسودة بتاريخ
        // اليوم ثم الحفظ بمسار الإضافة الأصلي نفسه، فتُنشأ مرآة
        // الخزينة من جديد ولا تُنسخ روابط فاتورة/أتعاب خطرة.
        // إن نقص اختيار (موظف عهدة لم يعد نشطًا مثلًا) يبقى النموذج
        // ممتلئًا لتصحيحه بدل حفظ ناقص.
        private async void DuplicateTransaction_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                    return;
                if (((Button)sender).DataContext is not Transaction source)
                    return;
                var check = FasterEntryLogic.CheckClientTransactionDuplicate(source);
                if (!check.Allowed)
                {
                    AppDialogs.Show(check.Reason, "تكرار حركة",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var draft = FasterEntryLogic.BuildClientTransactionDuplicate(
                    source, DateTime.Today);
                if (ClientComboBox.SelectedItem is not Client selected
                    || selected.ID != draft.ClientId)
                {
                    var owner = _viewModel.AllClients.FirstOrDefault(c => c.ID == draft.ClientId);
                    if (owner == null)
                    {
                        AppDialogs.Show("عميل هذه الحركة لم يعد موجودًا، فلا يمكن تكرارها.",
                            "تكرار حركة", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    ClientComboBox.SelectedItem = owner;
                }

                SelectComboBoxItemByContent(TransactionTypeComboBox,
                    draft.Type == TransactionType.Income ? "واردات" : "مصروفات");
                // اختيار النوع يصفّر اختيارات طريقة الدفع، فتُضبط بعده.
                // إظهار قائمة الموظف صراحةً أيضًا: إعادة اختيار الطريقة
                // نفسها لا تُطلق حدث تغيير، وبدونه تبقى القائمة مخفية
                // فلا يستطيع المستخدم تصحيح موظف لم يعد نشطًا.
                var paymentMethodComboBox = draft.Type == TransactionType.Income
                    ? IncomePaymentMethodComboBox
                    : ExpensePaymentMethodComboBox;
                SelectComboBoxItemByContent(
                    paymentMethodComboBox, draft.PaymentCode);
                UpdateEmployeeVisibilityForPaymentMethod(paymentMethodComboBox);
                if (ClientCustodyPaymentLogic.RequiresEmployee(draft.PaymentCode)
                    && draft.EmployeeId.HasValue
                    && EmployeePettyCashComboBox.ItemsSource is System.Collections.IEnumerable employees)
                {
                    EmployeePettyCashComboBox.SelectedItem = employees
                        .Cast<Employee>()
                        .FirstOrDefault(em => em.Id == draft.EmployeeId.Value);
                }
                ItemTextBox.Text = draft.Item;
                AmountTextBox.Text = draft.Amount.ToString(
                    "0.##", CultureInfo.InvariantCulture);
                // تكرار دفعة أجنبية: العملة والأصلي والسعر كما
                // قُيدت، فيعيد الحفظ حساب المعادل نفسه؛ عملة
                // خارج قائمة الاختيار تُضاف لها حتى لا تضيع.
                var draftPayment =
                    ForeignCurrencyPaymentLogic.FromTransaction(draft);
                if (draftPayment != null
                    && draft.Type == TransactionType.Income)
                {
                    if (ForeignCurrencyPaymentLogic.CurrencyOptions
                            .All(o => o.Code != draftPayment.CurrencyCode))
                    {
                        CurrencyComboBox.ItemsSource =
                            ForeignCurrencyPaymentLogic.CurrencyOptions
                                .Concat(new[]
                                {
                                    new ForeignCurrencyPaymentLogic
                                        .CurrencyOption(
                                            draftPayment.CurrencyCode,
                                            draftPayment.CurrencyCode)
                                }).ToList();
                    }
                    CurrencyComboBox.SelectedValue =
                        draftPayment.CurrencyCode;
                    OriginalAmountTextBox.Text =
                        draftPayment.OriginalAmount.ToString(
                            "0.####", CultureInfo.InvariantCulture);
                    ExchangeRateTextBox.Text =
                        draftPayment.ExchangeRateToEgp.ToString(
                            "0.######", CultureInfo.InvariantCulture);
                    UpdateForeignCurrencyVisibility();
                }
                NotesTextBox.Text = draft.Notes ?? string.Empty;
                DatePicker.SelectedDate = draft.Date;

                await AddTransactionCoreAsync(
                    saveAndAddAnother: false, isDuplicate: true);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تكرار الحركة", ex.InnerException ?? ex);
            }
            finally
            {
                AddTransactionButton.IsEnabled = true;
                SaveAndAddAnotherButton.IsEnabled = true;
            }
        }

        private static void SelectComboBoxItemByContent(
            ComboBox comboBox, string? content)
        {
            comboBox.SelectedItem = comboBox.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item =>
                    string.Equals(item.Content?.ToString(), content,
                        StringComparison.Ordinal));
        }

        // فاتورة خامات دفعها العميل مباشرة (مفصلة): تنقّل يقفل نافذة
        // الحسابات الحالية ويفتح المشتريات بوضع client-direct للعميل
        // المحدد، فلا تبقى نافذتان. عند إغلاق المشتريات نرجع لحسابات
        // العميل نفسه — إلا إن كان المستخدم قد تنقّل بنفسه من القائمة
        // الجانبية/زر الرئيسية لوجهة أخرى ما تزال مفتوحة، فلا نفتح
        // نافذة ثانية فوق وجهته. الفحص مؤجل لما بعد اكتمال التنقل لأن
        // الوجهة تُفتح قبل إغلاق المشتريات في نمط WindowStateService.
        private void ClientDirectInvoiceButton_Click(object sender, RoutedEventArgs e)
        {
            if (EnsureClientSelected() is not Client selectedClient)
            {
                AppDialogs.Show("يرجى اختيار العميل أولاً لإنشاء فاتورة خامات دفعها مباشرة.",
                    "فاتورة خامات دفعها العميل", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            int clientId = selectedClient.ID;
            // مسار فواتير الشراء بمعاملات العميل والدفع
            // المباشر، والرجوع بتاريخ Shell لحسابات العميل.
            RequestRoute("purchase-invoices",
                    new Dictionary<string, string>
                    {
                        ["clientId"] = clientId.ToString(
                            System.Globalization.CultureInfo.InvariantCulture),
                        ["clientDirect"] = "true"
                    });
        }

        // إضافة سريعة لخامات دفعها العميل دون مغادرة حسابه: حوار صغير
        // ينشئ نفس فاتورة الدفع المباشر المعتمدة، وبعد الحفظ تُحدَّث
        // الحركات والإجماليات فيظهر مستحق الأتعاب فورًا. الإلغاء بلا أثر.
        private void QuickClientDirectButton_Click(object sender, RoutedEventArgs e)
        {
            if (EnsureClientSelected() is not Client selectedClient)
            {
                AppDialogs.Show("يرجى اختيار العميل أولاً لإضافة خامات دفعها مباشرة.",
                    "إضافة سريعة — خامات دفعها العميل",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var dialog = new QuickClientDirectMaterialWindow(
                selectedClient.ID, selectedClient.OwnerName)
            {
                Owner = Window.GetWindow(this)
            };
            if (dialog.ShowDialog() == true && dialog.Result != null)
            {
                UpdateTransactionsDataGrid(selectedClient.ID);
                CalculateBalances();
                AppDialogs.Show(
                    $"سُجّلت فاتورة الخامات رقم {dialog.Result.Invoice.InvoiceNumber} " +
                    $"بقيمة {dialog.Result.Invoice.TotalAmount:N2} ج.م دفعها العميل مباشرة.\n" +
                    $"المستحق على العميل هو أتعاب الإشراف فقط: {dialog.Result.AccruedFee:N2} ج.م.",
                    "إضافة سريعة — خامات دفعها العميل",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private async void EditTransaction_Click(object sender, RoutedEventArgs e)
        {
            // تعديل حركة قائمة بصلاحية Edit كما في بقية
            // الصفحات؛ كان بلا بوابة داخلية اعتمادًا على القائمة
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this)))
                return;
            try
            {
                var transaction = (Transaction)((Button)sender).DataContext;
                if (transaction.Type == TransactionType.SupervisionFeeAccrual)
                {
                    AppDialogs.Show("هذه الحركة أتعاب إشراف مستحقة تُدار من فاتورة الخامات التي دفعها العميل مباشرة، ولا تُعدَّل يدويًا من حسابات العملاء حتى لا تنفصل عن الفاتورة. عدّل الفاتورة نفسها من صفحة المشتريات.",
                        "أتعاب إشراف مستحقة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (transaction.PurchaseInvoiceId.HasValue)
                {
                    AppDialogs.Show("هذه المعاملة مرتبطة بفاتورة مشتريات ولا يمكن تعديلها من هنا حتى لا تنفصل الفاتورة عن حساب العميل أو تُنشأ مرآة خزينة وهمية. عدّل الفاتورة نفسها من صفحة المشتريات.",
                        "معاملة مرتبطة بفاتورة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                // نافذة التعديل تعدّل الكائن نفسه؛ نحفظ نسخة للاسترجاع عند فشل الحفظ
                var snapshot = (transaction.Item, transaction.Amount, transaction.Date, transaction.Notes, transaction.Type,
                        transaction.OriginalCurrency, transaction.OriginalAmount, transaction.ExchangeRateToEgp);
                var editWindow = new EditTransactionWindow(transaction);
                if (editWindow.ShowDialog() == true)
                {
                    decimal newAmount = editWindow.EditedTransaction.Amount;
                    TransactionType newType = editWindow.EditedTransaction.Type;
                    // اتجاه مرآة الخزينة ومنع التحويلات الممنوعة من
                    // منطق واحد مختبر: وارد للأنواع الواردة (إيداع/
                    // دفع عميل أيضًا) ومصروف للصادرة، لا «غير الوارد
                    // مصروف» التي كانت تعكس الإيداع وتنشئ مرآة
                    // لتكلفة مشتريات.
                    var decision = ClientTransactionEditLogic.Decide(
                        snapshot.Type, newType,
                        transaction.PurchaseInvoiceId,
                        transaction.PaymentCode);
                    if (decision.IsForbidden)
                    {
                        (transaction.Item, transaction.Amount, transaction.Date, transaction.Notes, transaction.Type,
                         transaction.OriginalCurrency, transaction.OriginalAmount, transaction.ExchangeRateToEgp) = snapshot;
                        _context.Entry(transaction).State = EntityState.Unchanged;
                        AppDialogs.Show(decision.ErrorMessage ?? "هذا التعديل غير مسموح.",
                            "تعديل غير مسموح", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    // دفعة أجنبية معدَّلة: الحقول الأصلية والمعادل
                    // بالجنيه متسقان حتمًا (نافذة التعديل تحسب
                    // المعادل)، وتحويل النوع لغير الوارد يمسح
                    // الحقول فتصير جنيهًا صريحًا لا أجنبية يتيمة.
                    var editedPayment = newType == TransactionType.Income
                        ? ForeignCurrencyPaymentLogic.FromTransaction(transaction)
                        : null;
                    if (newType == TransactionType.Income
                        && ForeignCurrencyPaymentLogic.IsForeignCurrency(
                            transaction.OriginalCurrency)
                        && (editedPayment == null
                            || editedPayment.AmountEgp != newAmount))
                    {
                        (transaction.Item, transaction.Amount, transaction.Date, transaction.Notes, transaction.Type,
                         transaction.OriginalCurrency, transaction.OriginalAmount, transaction.ExchangeRateToEgp) = snapshot;
                        _context.Entry(transaction).State = EntityState.Unchanged;
                        AppDialogs.Show("حقول العملة الأجنبية غير متسقة مع المعادل بالجنيه؛ أعد فتح التعديل وراجع المبلغ الأصلي وسعر الصرف.",
                            "تعديل غير متسق", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    IDbContextTransaction? transactionScope = null;
                    try
                    {
                        transactionScope = await _context.Database.BeginTransactionAsync();
                        transaction.Item = editWindow.EditedTransaction.Item;
                        transaction.Amount = newAmount;
                        transaction.Date = editWindow.EditedTransaction.Date;
                        transaction.Notes = editWindow.EditedTransaction.Notes;
                        transaction.Type = newType;
                        ForeignCurrencyPaymentLogic.ApplyTo(
                            transaction, editedPayment);
                        _context.Transactions.Update(transaction);
                        var client = await _context.Clients.FindAsync(transaction.ClientId);
                        if (client != null)
                        {
                            // الرصيد يُحسب تلقائياً من المعاملات، لا داعي لتعيينه يدوياً
                            _context.Clients.Update(client);
                        }
                        string clientName = client?.OwnerName ?? string.Empty;
                        // RelatedAccountId مشترك بين مرايا العملاء والموردين ومصروفات
                        // المكتب؛ مرآة العميل وارد/مصروف فقط، فبدون فلترة
                        // النوع قد نعدّل مرآة مورد/مكتب بالخطأ.
                        var mirrors = await _context.TreasuryTransactions
                            .Where(t => t.RelatedAccountId == transaction.ID &&
                                (t.Type == TransactionType.Income || t.Type == TransactionType.Expense))
                            .OrderBy(t => t.Id)
                            .ToListAsync();
                        if (decision.Action == ClientMirrorAction.RemoveMirror)
                        {
                            // تكلفة مشتريات قائمة: لا مرآة خزينة لها،
                            // وأي مرآة شاذة مرتبطة بها تُحذف.
                            _context.TreasuryTransactions.RemoveRange(mirrors);
                        }
                        else if (decision.Action == ClientMirrorAction.KeepMirrorAsIs)
                        {
                            // تحويل قائم بلا تغيير نوعه: المرآة تبقى
                            // باتجاهها، ويُحدَّث مبلغها/تاريخها فقط.
                            foreach (var mirror in mirrors)
                            {
                                mirror.Date = transaction.Date;
                                mirror.Amount = newAmount;
                                mirror.Description = $"معاملة للعميل {clientName} - {transaction.Item}";
                                ForeignCurrencyPaymentLogic.ApplyTo(
                                    mirror, editedPayment);
                                _context.TreasuryTransactions.Update(mirror);
                            }
                        }
                        else
                        {
                            bool inbound =
                                decision.Action == ClientMirrorAction.UpsertInbound;
                            bool hasRealPaymentCode =
                                ClientTransactionEditLogic.HasRealPaymentCode(
                                    transaction.PaymentCode);
                            // بلا طريقة دفع حقيقية وبلا مرآة قائمة لا
                            // تُخترع مرآة؛ القائمة تُحدَّث باتجاهها الصحيح.
                            if (hasRealPaymentCode || mirrors.Count > 0)
                            {
                                // تعديل وارد/مصروف بالعهدة يبقي مرآته
                                // على «عهدة {الموظف}» باتجاه النوع
                                // الجديد؛ وإن حُذف الموظف بقي حساب
                                // المرآة القائم كما قُيد بدل «عهدة»
                                // عامة بلا صاحب.
                                string? employeeName = null;
                                if (ClientCustodyPaymentLogic.RequiresEmployee(
                                        transaction.PaymentCode)
                                    && transaction.EmployeeId.HasValue)
                                {
                                    var employee = await _context.Employees
                                        .FindAsync(transaction.EmployeeId);
                                    employeeName = employee?.Name;
                                }
                                string treasuryAccountName =
                                    ClientCustodyPaymentLogic.TreasuryAccountName(
                                        transaction.PaymentCode,
                                        employeeName,
                                        ClientCustodyPaymentLogic
                                            .ExistingCustodyAccount(
                                                mirrors.FirstOrDefault()));
                                if (hasRealPaymentCode)
                                {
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
                                    }
                                }
                                var treasuryTransaction = mirrors.FirstOrDefault();
                                if (treasuryTransaction == null)
                                {
                                    treasuryTransaction = new TreasuryTransaction
                                    {
                                        RelatedAccountId = transaction.ID
                                    };
                                    _context.TreasuryTransactions.Add(treasuryTransaction);
                                }
                                ClientCustodyPaymentLogic.ApplyMirror(
                                    treasuryTransaction,
                                    decision.MirrorType!.Value,
                                    inbound,
                                    clientName,
                                    transaction.Item,
                                    transaction.Date,
                                    newAmount,
                                    transaction.EmployeeId,
                                    treasuryAccountName);
                                ForeignCurrencyPaymentLogic.ApplyTo(
                                    treasuryTransaction, editedPayment);
                                if (treasuryTransaction.Id > 0)
                                    _context.TreasuryTransactions.Update(treasuryTransaction);
                                // مرايا مكررة زائدة تُحذف حتى لا يتضاعف القيد
                                if (mirrors.Count > 1)
                                    _context.TreasuryTransactions.RemoveRange(mirrors.Skip(1));
                            }
                        }
                        await ConcurrencyConflictPresenter.SaveChangesOrThrowArabicAsync(_context);
                        await transactionScope.CommitAsync();
                        if (ClientComboBox.SelectedItem is Client selectedClient)
                        {
                            UpdateTransactionsDataGrid(selectedClient.ID);
                            CalculateBalances();
                            SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                        }
                        AppDialogs.Show("تم تعديل المعاملة بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        transactionScope?.Rollback();
                        // استرجاع القيم الأصلية حتى لا يبقى الكائن معدّلًا في الذاكرة
                        // ويُحفظ لاحقًا مع أي عملية حفظ أخرى
                        (transaction.Item, transaction.Amount, transaction.Date, transaction.Notes, transaction.Type,
                         transaction.OriginalCurrency, transaction.OriginalAmount, transaction.ExchangeRateToEgp) = snapshot;
                        _context.Entry(transaction).State = EntityState.Unchanged;
                        ArabicError.Show(Window.GetWindow(this), "حفظ تعديل الحركة", ex.InnerException ?? ex);
                        App.LogException(ex, "AccountsContent");
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تعديل الحركة", ex.InnerException ?? ex);
            }
        }

        private async void DeleteTransaction_Click(object sender, RoutedEventArgs e)
        {
            // نقطة Claude 2: لا حذف نهائي لحركة مسجلة؛ الزر
            // يعكس بصف مقابل مرتبط بسبب إلزامي وصلاحية عكس.
            if (!PermissionService.RequireOrWarn(AppPermission.ReverseFinancialEntry, Window.GetWindow(this)))
                return;
            if (((Button)sender).DataContext is not Transaction transaction) return;

            if (transaction.Type == TransactionType.SupervisionFeeAccrual)
            {
                AppDialogs.Show("هذه الحركة أتعاب إشراف مستحقة تُدار من فاتورة الخامات التي دفعها العميل مباشرة، ولا تُعكس يدويًا من حسابات العملاء حتى لا تنفصل عن الفاتورة. اعكس الفاتورة نفسها أو ألغِ اعتمادها من صفحة المشتريات.",
                    "أتعاب إشراف مستحقة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (transaction.PurchaseInvoiceId.HasValue)
            {
                AppDialogs.Show("هذه المعاملة مرتبطة بفاتورة مشتريات ولا يمكن عكسها من هنا حتى لا تنفصل الفاتورة عن حساب العميل. اعكس الفاتورة نفسها من صفحة المشتريات.",
                    "معاملة مرتبطة بفاتورة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string? reason = ReversalReasonDialog.Ask(
                Window.GetWindow(this),
                $"المعاملة «{transaction.Item}» بمبلغ {transaction.Amount:N2} ج.م بتاريخ {transaction.Date:yyyy-MM-dd}");
            if (reason == null) return;

            IDbContextTransaction? transactionScope = null;
            try
            {
                transactionScope = await _context.Database.BeginTransactionAsync();
                // مرايا العميل فقط (وارد/مصروف) تُعكس مع أصلها
                // حتى تتوازن الخزينة؛ RelatedAccountId مشترك
                // مع مرايا أخرى فالفلترة بالنوع لازمة.
                var mirrors = await _context.TreasuryTransactions
                    .Where(t => t.RelatedAccountId == transaction.ID &&
                        (t.Type == TransactionType.Income || t.Type == TransactionType.Expense) &&
                        t.ReversalOfId == null && t.ReversedById == null)
                    .ToListAsync();
                var reversal = new FinancialReversalService(_context);
                string actor = ReversalReasonDialog.Actor();
                reversal.ReverseTransaction(transaction.ID, reason, actor);
                foreach (var mirror in mirrors)
                    reversal.ReverseTreasuryTransaction(mirror.Id, reason, actor);
                await transactionScope.CommitAsync();

                if (ClientComboBox.SelectedItem is Client selectedClient)
                {
                    UpdateTransactionsDataGrid(selectedClient.ID);
                    CalculateBalances();
                }
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                AppDialogs.Show("تم عكس المعاملة بصف مقابل مرتبط، والأصل باقٍ موسومًا بسبب العكس.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                transactionScope?.Rollback();
                ArabicError.Show(Window.GetWindow(this), "عكس الحركة", ex.InnerException ?? ex);
            }
        }
    }
}
