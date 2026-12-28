// إضافة حركة واقتراح ربط عقد الترخيص.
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
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AccountsContent
    {

        private async void AddTransactionButton_Click(object sender, RoutedEventArgs e)
            => await AddTransactionCoreAsync(saveAndAddAnother: false);

        private async void SaveAndAddAnotherButton_Click(object sender, RoutedEventArgs e)
            => await AddTransactionCoreAsync(saveAndAddAnother: true);

        // مسار إضافة حركة العميل الأصلي الوحيد: الإضافة العادية
        // و«حفظ وإضافة أخرى» و«تكرار» كلها تمر هنا بمرآة الخزينة
        // وصلاحية الإضافة نفسها، فلا مسار حفظ موازٍ لأي منها.
        private async System.Threading.Tasks.Task AddTransactionCoreAsync(
            bool saveAndAddAnother, bool isDuplicate = false)
        {
            if (_viewModel.IsAddTransactionBusy) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return;
            if (EnsureClientSelected() == null)
            {
                AppDialogs.Show("اختر العميل أولًا قبل إضافة معاملة.",
                    "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            // دفع بعملة أخرى (وارد فقط): المبلغ المعتمد هو
            // المعادل بالجنيه المحسوب من الأصلي×السعر الصريح،
            // لا نص خانة المبلغ؛ وأي نقص في الأصلي/السعر يوقف
            // الحفظ برسالة صريحة قبل أي قيد.
            bool foreignSelected = IsForeignPaymentSelected();
            ForeignCurrencyPaymentLogic.ForeignPayment? foreignPayment = null;
            decimal? parsedAmount;
            if (foreignSelected)
            {
                string? selectedType = (TransactionTypeComboBox.SelectedItem
                    as ComboBoxItem)?.Content?.ToString();
                if (selectedType != "واردات")
                {
                    AppDialogs.Show("عملة الدفع الأجنبية لدفع العميل الوارد فقط؛ اختر «واردات» أو أعد العملة للجنيه.",
                        "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                if (!TryResolveForeignPayment(
                        out foreignPayment, out string? foreignError)
                    || foreignPayment == null)
                {
                    AppDialogs.Show(foreignError
                        ?? "أدخل المبلغ الأصلي وسعر الصرف صراحةً.",
                        "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                parsedAmount = foreignPayment.AmountEgp;
            }
            else
            {
                parsedAmount = MoneyTextParser.TryParse(AmountTextBox.Text);
            }
            if (TransactionTypeComboBox.SelectedItem == null ||
                string.IsNullOrWhiteSpace(ItemTextBox.Text) ||
                !parsedAmount.HasValue || parsedAmount.Value <= 0 ||
                DatePicker.SelectedDate == null)
            {
                AppDialogs.Show("يرجى ملء جميع الحقول المطلوبة بشكل صحيح.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            decimal amount = parsedAmount.Value;
            var selectedClient = (Client)ClientComboBox.SelectedItem;
            var transactionTypeContent = ((ComboBoxItem)TransactionTypeComboBox.SelectedItem).Content.ToString();
            string paymentMethod = string.Empty;
            Employee? employee = null;
            TransactionType typeEnum;
            switch (transactionTypeContent)
            {
                case "واردات":
                    typeEnum = TransactionType.Income;
                    if (IncomePaymentMethodComboBox.SelectedItem is ComboBoxItem selectedIncomeMethod)
                    {
                        paymentMethod = selectedIncomeMethod.Content?.ToString()?.Trim() ?? string.Empty;
                    }
                    break;
                case "مصروفات":
                    typeEnum = TransactionType.Expense;
                    if (ExpensePaymentMethodComboBox.SelectedItem is ComboBoxItem selectedExpenseMethod)
                    {
                        paymentMethod = selectedExpenseMethod.Content?.ToString()?.Trim() ?? string.Empty;
                    }
                    break;
                case "تكلفة مشتريات":
                    typeEnum = TransactionType.CostOfPurchase;
                    paymentMethod = "فاتورة مشتريات";
                    break;
                default:
                    AppDialogs.Show("نوع المعاملة غير صالح.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
            }
            if (string.IsNullOrEmpty(paymentMethod) && typeEnum != TransactionType.CostOfPurchase)
            {
                AppDialogs.Show("يرجى اختيار طريقة الدفع.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            // العهدة بلا صاحب لا تُحفظ، واردة كانت أم مصروفة:
            // الموظف المختار هو من استلم دفعة العميل في عهدته
            // (أو صُرف من عهدته)، وبه يُسمى حساب الخزينة المقابل.
            // إظهار القائمة هنا أيضًا حتى لو وصل الحفظ من تكرار
            // لم يُطلق حدث تغيير الاختيار، فيبقى التصحيح ممكنًا.
            if (ClientCustodyPaymentLogic.RequiresEmployee(paymentMethod))
            {
                if (EmployeePettyCashComboBox.SelectedItem is Employee selectedEmployee)
                {
                    employee = selectedEmployee;
                }
                else
                {
                    UpdateEmployeeVisibilityForPaymentMethod(
                        typeEnum == TransactionType.Income
                            ? IncomePaymentMethodComboBox
                            : ExpensePaymentMethodComboBox);
                    AppDialogs.Show(
                        typeEnum == TransactionType.Income
                            ? "يرجى اختيار اسم الموظف الذي استلم الدفعة في عهدته."
                            : "يرجى اختيار اسم الموظف في حالة المصروفات بنظام العهدة.",
                        "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
            // تاريخ مستقبلي تأكيد لا منع، بصياغة نوافذ الخزينة
            // نفسها؛ قبل اقتراح ربط العقد وقبل أي حفظ فلا أثر
            // عند الرفض.
            if (DatePicker.SelectedDate.Value.Date > DateTime.Today &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("التاريخ المختار في المستقبل. هل تريد المتابعة؟", "تأكيد التاريخ"))
                return;
            // اقتراح ربط الوارد بعقد ترخيص مفتوح (بند 18): يُقترح
            // فقط ولا يُربط إلا بتأكيد المستخدم، والافتراضي «لا».
            int? licenseContractId = typeEnum == TransactionType.Income
                ? ProposeLicenseContractLink(selectedClient, amount)
                : null;
            var newTransaction = new Transaction
            {
                ClientId = selectedClient.ID,
                ProfessionalLicenseContractId = licenseContractId,
                Item = ItemTextBox.Text.Trim(),
                Amount = amount,
                Date = DatePicker.SelectedDate.Value,
                Notes = NotesTextBox.Text.Trim(),
                Type = typeEnum,
                PaymentCode = paymentMethod,
                EmployeeId = employee?.Id,
                Operation = paymentMethod,
                PaymentStatus = "Paid"
            };
            // الحقول الأصلية صراحةً بجانب المعادل بالجنيه في
            // Amount؛ بالجنيه تبقى null كما كانت الحركات دائمًا.
            ForeignCurrencyPaymentLogic.ApplyTo(
                newTransaction, foreignPayment);
            IDbContextTransaction? transactionScope = null;
            // منع نقرة مزدوجة تنشئ المعاملة ومرآة الخزينة مرتين.
            _viewModel.IsAddTransactionBusy = true;
            AddTransactionButton.IsEnabled = false;
            SaveAndAddAnotherButton.IsEnabled = false;
            try
            {
                transactionScope = await _context.Database.BeginTransactionAsync();
                _context.Transactions.Add(newTransaction);
                await ConcurrencyConflictPresenter.SaveChangesOrThrowArabicAsync(_context);
                var client = await _context.Clients.FindAsync(selectedClient.ID);
                if (client != null)
                {
                    // الرصيد يُحسب تلقائياً من المعاملات، لا داعي لتعيينه يدوياً
                    _context.Clients.Update(client);
                }
                // تكلفة المشتريات لا تُنشئ مرآة خزينة هنا: الصرف الفعلي يتم عند
                // دفع المورد، ومرآة باسم «فاتورة مشتريات» تشوّه أرصدة الحسابات.
                if (!string.IsNullOrEmpty(paymentMethod) && typeEnum != TransactionType.CostOfPurchase)
                {
                    // مرآة واحدة باتجاه النوع: الوارد بالعهدة من
                    // العميل إلى «عهدة {الموظف}» فتزيد عهدته
                    // والخزينة مرة واحدة بلا مساس بكاش/بنك/محفظة،
                    // والمصروف بالعهدة بالعكس كما كان.
                    string treasuryAccountName =
                        ClientCustodyPaymentLogic.TreasuryAccountName(
                            paymentMethod, employee?.Name);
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
                    bool inbound = typeEnum == TransactionType.Income;
                    var mirror = ClientCustodyPaymentLogic.CreateMirror(
                        inbound ? TransactionType.Income : TransactionType.Expense,
                        inbound,
                        selectedClient.OwnerName,
                        newTransaction.Item,
                        newTransaction.Date,
                        amount,
                        newTransaction.ID,
                        employee?.Id,
                        treasuryAccountName);
                    // نفس الحقول الأصلية والوصف الصريح على المرآة؛
                    // مبلغها جنيه (المعادل) كما كان دائمًا.
                    ForeignCurrencyPaymentLogic.ApplyTo(
                        mirror, foreignPayment);
                    _context.TreasuryTransactions.Add(mirror);
                }
                await ConcurrencyConflictPresenter.SaveChangesOrThrowArabicAsync(_context);
                await transactionScope.CommitAsync();
                UpdateTransactionsDataGrid(selectedClient.ID);
                CalculateBalances();
                // إبقاء العميل ونوع المعاملة وطريقة الدفع والموظف
                // والتاريخ للحركة التالية، ومسح البند والمبلغ
                // والملاحظات فقط حتى لا تتكرر الحركة بالقصور.
                ClearInputFields(keepEntryContext: true);
                RefreshItemSuggestions();
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                int savedTransactionId = newTransaction.ID;
                bool offerReceipt = FasterEntryLogic.ShouldOfferReceiptPrint(
                    PermissionService.CurrentRole, wasNewEntry: true,
                    receiptEligible: typeEnum == TransactionType.Income);
                ToastNotificationWindow.ShowSuccess(
                    isDuplicate ? "تم تكرار الحركة" : "تمت الإضافة",
                    (isDuplicate
                        ? $"كُرّرت الحركة بتاريخ اليوم: {newTransaction.Item} — {amount:N2} ج.م"
                        : $"أُضيفت المعاملة: {newTransaction.Item} — {amount:N2} ج.م")
                    + (foreignPayment != null
                        ? $" ({ForeignCurrencyPaymentLogic.Describe(foreignPayment)})"
                        : string.Empty)
                    + (saveAndAddAnother ? " — جاهز لإضافة أخرى بنفس النوع وطريقة الدفع والتاريخ." : string.Empty),
                    offerReceipt ? "طباعة إيصال" : null,
                    offerReceipt
                        ? () => PrintReceiptForTransaction(savedTransactionId)
                        : null);
                ItemTextBox.Focus();
            }
            catch (Exception ex)
            {
                transactionScope?.Rollback();
                ArabicError.Show(Window.GetWindow(this), "حفظ الحركة", ex.InnerException ?? ex);
                App.LogException(ex, "AccountsContent");
            }
            finally
            {
                _viewModel.IsAddTransactionBusy = false;
                AddTransactionButton.IsEnabled = true;
                SaveAndAddAnotherButton.IsEnabled = true;
            }
        }

        /// <summary>
        /// اقتراح ربط وارد عميل بعقد ترخيص مفتوح له باقي أتعاب
        /// (بند 18). الربط لا يحدث إلا بتأكيد صريح والافتراضي
        /// الرفض؛ وبلا عقد مفتوح لا سؤال أصلًا (إدخال أقل). عند
        /// تعدد العقود المفتوحة يختار المستخدم واحدًا أو يتخطى.
        /// يعيد رقم العقد المؤكد أو null.
        /// </summary>
        private int? ProposeLicenseContractLink(Client client, decimal amount)
        {
            try
            {
                // المؤرشف مغلق تشغيليًا: لا يُقترح ربط وارد جديد به
                var contracts = _context.ProfessionalLicenseContracts
                    .Where(c => c.ClientId == client.ID && !c.IsArchived)
                    .ToList();
                if (contracts.Count == 0)
                    return null;

                var downPaymentTxIds = contracts
                    .Where(c => c.DownPaymentTransactionId.HasValue)
                    .Select(c => c.DownPaymentTransactionId!.Value).ToHashSet();
                var contractIds = contracts.Select(c => c.ID).ToHashSet();
                var income = _context.Transactions
                    .Where(t => t.Type == TransactionType.Income &&
                                ((t.ProfessionalLicenseContractId.HasValue &&
                                  contractIds.Contains(t.ProfessionalLicenseContractId.Value)) ||
                                 downPaymentTxIds.Contains(t.ID)))
                    .Select(t => new { t.ID, t.ProfessionalLicenseContractId, t.Amount })
                    .ToList();

                var candidates = LicenseFeesLogic.OrderCandidates(contracts.Select(c =>
                {
                    decimal linked = income
                        .Where(t => t.ProfessionalLicenseContractId == c.ID ||
                                    (c.DownPaymentTransactionId.HasValue &&
                                     t.ID == c.DownPaymentTransactionId.Value))
                        .Sum(t => t.Amount);
                    decimal collected = LicenseFeesLogic.Collected(
                        c.DownPaymentAmount, c.DownPaymentTransactionId, linked);
                    return new OpenLicenseContractCandidate(
                        c.ID, c.ContractNumber, c.ContractDate,
                        c.TotalFees, collected, c.TotalFees - collected);
                }));
                if (candidates.Count == 0)
                    return null;

                if (candidates.Count == 1)
                {
                    var only = candidates[0];
                    bool link = SafeConfirm.Ask(Window.GetWindow(this),
                        $"لهذا العميل عقد ترخيص مفتوح {only.ContractNumber} " +
                        $"باقي أتعابه {only.Remaining:N2} ج.م.\n" +
                        $"هل هذا الوارد ({amount:N2} ج.م) تحصيل من أتعاب هذا العقد؟\n" +
                        "«نعم» تربطه بالعقد فينقص باقيه، و«لا» تسجّله واردًا عامًا كما كان.",
                        "ربط الوارد بعقد ترخيص؟",
                        yesText: "نعم، اربطه بالعقد",
                        noText: "لا، وارد عام");
                    return link ? only.ContractId : null;
                }

                // عقود مفتوحة متعددة: اختيار واحد أو تخطٍّ (الافتراضي)
                var list = new ListBox
                {
                    FontSize = 14,
                    Margin = new Thickness(20, 10, 20, 10),
                    MaxHeight = 220,
                    ItemsSource = candidates.Select(c =>
                        $"عقد {c.ContractNumber} — باقي أتعابه {c.Remaining:N2} ج.م").ToList()
                };
                list.SelectedIndex = 0;
                var skipButton = new Button
                {
                    Content = "لا، وارد عام", FontSize = 14, FontWeight = FontWeights.Bold,
                    Padding = new Thickness(22, 9, 22, 9), Margin = new Thickness(0, 0, 10, 0),
                    IsDefault = true, IsCancel = true
                };
                var linkButton = new Button
                {
                    Content = "اربطه بالعقد المحدد", FontSize = 14,
                    Padding = new Thickness(22, 9, 22, 9),
                    Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush"),
                    Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush")
                };
                var buttons = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(20, 0, 20, 20)
                };
                buttons.Children.Add(skipButton);
                buttons.Children.Add(linkButton);
                var layout = new StackPanel();
                layout.Children.Add(new TextBlock
                {
                    Text = $"لهذا العميل {candidates.Count} عقود ترخيص مفتوحة. " +
                           $"هل هذا الوارد ({amount:N2} ج.م) تحصيل من أتعاب أحدها؟",
                    FontSize = 14, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(20, 20, 20, 0)
                });
                layout.Children.Add(list);
                layout.Children.Add(buttons);
                var dialog = new Window
                {
                    Title = "ربط الوارد بعقد ترخيص؟",
                    Content = layout,
                    Width = 520,
                    SizeToContent = SizeToContent.Height,
                    ResizeMode = ResizeMode.NoResize,
                    FlowDirection = FlowDirection.RightToLeft,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Owner = Window.GetWindow(this),
                    ShowInTaskbar = false
                };
                bool linkClicked = false;
                skipButton.Click += (_, _) => dialog.DialogResult = false;
                linkButton.Click += (_, _) => { linkClicked = true; dialog.DialogResult = true; };
                dialog.Loaded += (_, _) => skipButton.Focus();
                if (dialog.ShowDialog() != true || !linkClicked || list.SelectedIndex < 0)
                    return null;
                return candidates[list.SelectedIndex].ContractId;
            }
            catch
            {
                // فشل الاقتراح لا يعطّل تسجيل الوارد نفسه
                return null;
            }
        }
    }
}
