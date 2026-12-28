using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using SimpleAccountingAppNew.Models.ServiceProviders;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.ServiceProviders;

namespace SimpleAccountingAppNew.Views.ServiceProviders
{
    /// <summary>
    /// شاشة «مقدم خدمة» داخل الـShell: طرف مستقل بخدمات مسندة
    /// وأجر ومدفوع ومتبقي وكشف حساب مطبوع، وربط اختياري
    /// بعميل و/أو عقد للمتابعة. كل الحفظ عبر
    /// ServiceProviderService على جداول القسم المستقلة فقط،
    /// وبصلاحيات: إضافة للإنشاء، تعديل للحفظ على قائم
    /// وللإلغاء، طباعة لكشف الحساب. لا حذف نهائي في الشاشة.
    /// </summary>
    public partial class ServiceProviderContent : UserControl
    {
        private sealed record ContractOption(int? Id, string Label);

        private AppDbContext? _context;
        private ServiceProviderService? _service;
        private int? _editingProviderId;
        private int? _editingAssignmentId;
        private bool _loading;

        public ServiceProviderContent()
        {
            InitializeComponent();
            AssignmentStatusCombo.ItemsSource =
                ServiceProviderConstants.AssignmentStatuses;
            AssignmentStatusCombo.SelectedItem =
                ServiceProviderConstants.AssignmentAssigned;
            PaymentMethodCombo.ItemsSource =
                ServiceProviderConstants.PaymentMethods;
            PaymentMethodCombo.SelectedIndex = 0;
            AssignmentDatePicker.SelectedDate = DateTime.Today;
            PaymentDatePicker.SelectedDate = DateTime.Today;
            Loaded += async (_, _) => await RefreshAsync();
        }

        private ServiceProviderService Service =>
            _service ??= new ServiceProviderService(
                _context ??= new AppDbContext());

        public void DisposeContent()
        {
            _context?.Dispose();
            _context = null;
            _service = null;
        }

        private int? ProviderId =>
            (ProvidersGrid.SelectedItem as ServiceProviderBalance)
                ?.ProviderId;

        public async Task RefreshAsync(int? preselectProviderId = null)
        {
            try
            {
                _loading = true;
                int? keep = preselectProviderId ?? ProviderId;
                var balances = await Service.ListBalancesAsync();
                ProvidersGrid.ItemsSource = balances;
                ProvidersGrid.SelectedItem =
                    balances.FirstOrDefault(b => b.ProviderId == keep)
                    ?? balances.FirstOrDefault();
                await LoadLinkOptionsAsync(null);
                _loading = false;
                await LoadProviderDataAsync();
            }
            catch (Exception ex)
            {
                _loading = false;
                ShowError("تحميل مقدم خدمة", ex);
            }
        }

        private async Task LoadProviderDataAsync()
        {
            if (ProviderId is not int id)
            {
                AssignmentsGrid.ItemsSource = null;
                PaymentsGrid.ItemsSource = null;
                StatementBox.Text = "";
                SummaryText.Text =
                    "لا مقدم خدمة بعد — احفظ مقدم خدمة جديدًا " +
                    "ثم أسند إليه خدمة بأجرها.";
                return;
            }
            var provider = await Service.FindAsync(id);
            if (provider != null && _editingProviderId == null)
                FillProviderForm(provider);
            var balance = ProvidersGrid.SelectedItem
                as ServiceProviderBalance;
            if (balance != null)
                SummaryText.Text =
                    $"{balance.Name}: خدمات {balance.AssignmentsCount} " +
                    $"(مفتوحة {balance.OpenAssignmentsCount}) | " +
                    $"إجمالي الأجر {balance.TotalFee:#,##0.00} جنيه | " +
                    $"المدفوع {balance.TotalPaid:#,##0.00} | " +
                    $"المتبقي {balance.Remaining:#,##0.00} جنيه" +
                    (balance.IsActive ? "" : " | موقوف");
            AssignmentsGrid.ItemsSource =
                await Service.ListAssignmentsAsync(id);
            PaymentsGrid.ItemsSource =
                await Service.ListPaymentsAsync(id);
            await BuildStatementAsync();
        }

        private async Task LoadLinkOptionsAsync(int? clientId)
        {
            var clients = await Service.ListClientsAsync();
            AssignmentClientCombo.ItemsSource = clients;
            if (clientId.HasValue)
                AssignmentClientCombo.SelectedValue = clientId.Value;
            await LoadContractOptionsAsync(
                AssignmentClientCombo.SelectedValue as int?);
        }

        private async Task LoadContractOptionsAsync(int? clientId)
        {
            int? keep = (AssignmentContractCombo.SelectedItem
                as ContractOption)?.Id;
            var contracts = await Service.ListContractsAsync(clientId);
            var options = new List<ContractOption>
                { new(null, "بلا عقد مرتبط") };
            options.AddRange(contracts.Select(c => new ContractOption(
                c.ID, ServiceProviderService.ContractLabel(c))));
            AssignmentContractCombo.ItemsSource = options;
            AssignmentContractCombo.SelectedItem =
                options.FirstOrDefault(o => o.Id == keep)
                ?? options[0];
        }

        // ---------- مقدم خدمة ----------
        private void FillProviderForm(ServiceProvider provider)
        {
            _editingProviderId = provider.Id;
            ProviderNameBox.Text = provider.Name;
            ProviderSpecialtyBox.Text = provider.Specialty ?? "";
            ProviderPhoneBox.Text = provider.PhoneNumber ?? "";
            ProviderEmailBox.Text = provider.Email ?? "";
            ProviderAddressBox.Text = provider.Address ?? "";
            ProviderTaxBox.Text = provider.TaxNumber ?? "";
            ProviderNotesBox.Text = provider.Notes ?? "";
            ProviderActiveCheck.IsChecked = provider.IsActive;
        }

        private void NewProvider_Click(object sender, RoutedEventArgs e)
        {
            _editingProviderId = null;
            ProviderNameBox.Text = "";
            ProviderSpecialtyBox.Text = "";
            ProviderPhoneBox.Text = "";
            ProviderEmailBox.Text = "";
            ProviderAddressBox.Text = "";
            ProviderTaxBox.Text = "";
            ProviderNotesBox.Text = "";
            ProviderActiveCheck.IsChecked = true;
            ProviderNameBox.Focus();
        }

        private async void SaveProvider_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Require(_editingProviderId == null
                    ? AppPermission.Create
                    : AppPermission.Edit);
                var saved = await Service.SaveProviderAsync(
                    new ServiceProvider
                    {
                        Id = _editingProviderId ?? 0,
                        Name = ProviderNameBox.Text,
                        Specialty = NullIfBlank(
                            ProviderSpecialtyBox.Text),
                        PhoneNumber = NullIfBlank(
                            ProviderPhoneBox.Text),
                        Email = NullIfBlank(ProviderEmailBox.Text),
                        Address = NullIfBlank(
                            ProviderAddressBox.Text),
                        TaxNumber = NullIfBlank(ProviderTaxBox.Text),
                        Notes = NullIfBlank(ProviderNotesBox.Text),
                        IsActive = ProviderActiveCheck.IsChecked == true
                    });
                _editingProviderId = saved.Id;
                await RefreshAsync(saved.Id);
            }
            catch (Exception ex) { ShowError("حفظ مقدم خدمة", ex); }
        }

        private async void ProvidersGrid_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            _editingProviderId = null;
            _editingAssignmentId = null;
            ClearAssignmentForm();
            try { await LoadProviderDataAsync(); }
            catch (Exception ex) { ShowError("تحميل مقدم خدمة", ex); }
        }

        // ---------- الخدمات المسندة ----------
        private void ClearAssignmentForm()
        {
            _editingAssignmentId = null;
            AssignmentTitleBox.Text = "";
            AssignmentFeeBox.Text = "";
            AssignmentDatePicker.SelectedDate = DateTime.Today;
            AssignmentDuePicker.SelectedDate = null;
            AssignmentStatusCombo.SelectedItem =
                ServiceProviderConstants.AssignmentAssigned;
            AssignmentCancelReasonBox.Text = "";
            AssignmentNotesBox.Text = "";
            AssignmentClientCombo.SelectedItem = null;
            if (AssignmentContractCombo.Items.Count > 0)
                AssignmentContractCombo.SelectedIndex = 0;
        }

        private void NewAssignment_Click(
            object sender, RoutedEventArgs e) => ClearAssignmentForm();

        private async void AssignmentsGrid_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            if (AssignmentsGrid.SelectedItem
                is not ServiceProviderAssignmentView view) return;
            _editingAssignmentId = view.Id;
            AssignmentTitleBox.Text = view.Title;
            AssignmentFeeBox.Text = view.AgreedFee.ToString(
                "0.00", CultureInfo.InvariantCulture);
            AssignmentDatePicker.SelectedDate = view.AssignedDate;
            AssignmentDuePicker.SelectedDate = view.DueDate;
            AssignmentStatusCombo.SelectedItem = view.Status;
            AssignmentNotesBox.Text = view.Notes ?? "";
            AssignmentCancelReasonBox.Text = "";
            try
            {
                _loading = true;
                AssignmentClientCombo.SelectedValue = view.ClientId;
                await LoadContractOptionsAsync(view.ClientId);
                AssignmentContractCombo.SelectedItem =
                    (AssignmentContractCombo.ItemsSource
                        as List<ContractOption>)?
                        .FirstOrDefault(o => o.Id == view.ContractId);
                _loading = false;
            }
            catch (Exception ex)
            {
                _loading = false;
                ShowError("تحميل الخدمة", ex);
            }
        }

        private async void AssignmentClientCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            try
            {
                await LoadContractOptionsAsync(
                    AssignmentClientCombo.SelectedValue as int?);
            }
            catch (Exception ex) { ShowError("تحميل العقود", ex); }
        }

        private async void SaveAssignment_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Require(_editingAssignmentId == null
                    ? AppPermission.Create
                    : AppPermission.Edit);
                if (ProviderId is not int providerId)
                    throw new ServiceProviderException(
                        "اختر مقدم خدمة أولًا.");
                string status = AssignmentStatusCombo.SelectedItem
                    as string
                    ?? ServiceProviderConstants.AssignmentAssigned;
                var saved = await Service.SaveAssignmentAsync(
                    new ServiceProviderAssignment
                    {
                        Id = _editingAssignmentId ?? 0,
                        ServiceProviderId = providerId,
                        Title = AssignmentTitleBox.Text,
                        AgreedFee = ParseDecimal(
                            AssignmentFeeBox.Text, "أجر الخدمة"),
                        AssignedDate =
                            AssignmentDatePicker.SelectedDate
                            ?? DateTime.Today,
                        DueDate = AssignmentDuePicker.SelectedDate,
                        Status = status,
                        CancellationReason = NullIfBlank(
                            AssignmentCancelReasonBox.Text),
                        ClientId = AssignmentClientCombo.SelectedValue
                            as int?,
                        ContractId = (AssignmentContractCombo
                            .SelectedItem as ContractOption)?.Id,
                        Notes = NullIfBlank(AssignmentNotesBox.Text)
                    });
                _editingAssignmentId = saved.Id;
                await RefreshAsync(providerId);
            }
            catch (Exception ex) { ShowError("حفظ الخدمة", ex); }
        }

        // ---------- المدفوعات ----------
        private async void RecordPayment_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Create);
                if (AssignmentsGrid.SelectedItem
                    is not ServiceProviderAssignmentView view)
                    throw new ServiceProviderException(
                        "اختر الخدمة المسندة التي دُفع عنها أولًا.");
                await Service.RecordPaymentAsync(
                    view.Id,
                    ParseDecimal(PaymentAmountBox.Text, "مبلغ المدفوع"),
                    PaymentDatePicker.SelectedDate ?? DateTime.Today,
                    NullIfBlank(PaymentMethodCombo.Text),
                    NullIfBlank(PaymentReferenceBox.Text),
                    NullIfBlank(PaymentNotesBox.Text));
                PaymentAmountBox.Text = "";
                PaymentReferenceBox.Text = "";
                PaymentNotesBox.Text = "";
                await RefreshAsync(ProviderId);
            }
            catch (Exception ex) { ShowError("تسجيل المدفوع", ex); }
        }

        private async void CancelPayment_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Edit);
                if (PaymentsGrid.SelectedItem
                    is not ServiceProviderPaymentView view)
                    throw new ServiceProviderException(
                        "اختر المدفوع المراد إلغاؤه أولًا.");
                if (MessageBox.Show(
                        "إلغاء هذا المدفوع؟ يبقى ظاهرًا في القائمة " +
                        "بحالة ملغي ويخرج من كل حساب.",
                        "مقدم خدمة", MessageBoxButton.YesNo,
                        MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
                await Service.CancelPaymentAsync(
                    view.Id, PaymentCancelReasonBox.Text);
                PaymentCancelReasonBox.Text = "";
                await RefreshAsync(ProviderId);
            }
            catch (Exception ex) { ShowError("إلغاء المدفوع", ex); }
        }

        // ---------- كشف الحساب ----------
        private async Task BuildStatementAsync()
        {
            if (ProviderId is not int id)
            {
                StatementBox.Text = "";
                return;
            }
            var statement = await Service.StatementAsync(id);
            StatementBox.Text =
                ServiceProviderLogic.RenderStatement(statement);
        }

        private async void BuildStatement_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (ProviderId == null)
                    throw new ServiceProviderException(
                        "اختر مقدم خدمة أولًا.");
                await BuildStatementAsync();
            }
            catch (Exception ex) { ShowError("بناء كشف الحساب", ex); }
        }

        private void PrintStatement_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Print);
                if (string.IsNullOrWhiteSpace(StatementBox.Text))
                    throw new ServiceProviderException(
                        "ابنِ كشف الحساب أولًا ثم اطبعه.");
                var document = new FlowDocument(
                    new Paragraph(new Run(StatementBox.Text)))
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    FontFamily = new System.Windows.Media.FontFamily(
                        "Segoe UI"),
                    FontSize = 13,
                    PagePadding = new Thickness(40)
                };
                // طباعة مباشرة تُسجَّل في سجل تدقيق التصدير
                // والطباعة ككل طباعة في البرنامج (نجاح/إلغاء/
                // فشل)؛ فشل التسجيل لا يعطّل الطباعة.
                var audit = new ExportAuditContext(
                    ExportAuditAction.Print, "كشف حساب مقدم خدمة",
                    "كشف حساب — مقدم خدمة",
                    entityCode: ProviderId?.ToString(
                        CultureInfo.InvariantCulture));
                var dialog = new PrintDialog();
                if (dialog.ShowDialog() != true)
                {
                    ExportAuditRecorder.TryRecord(audit,
                        ExportAuditOutcome.Cancelled, "طباعة مباشرة",
                        dialog.PrintQueue?.FullName ?? string.Empty);
                    return;
                }
                try
                {
                    dialog.PrintDocument(
                        ((IDocumentPaginatorSource)document)
                            .DocumentPaginator,
                        "كشف حساب — مقدم خدمة");
                    ExportAuditRecorder.TryRecord(audit,
                        ExportAuditOutcome.Success, "طباعة مباشرة",
                        dialog.PrintQueue?.FullName ?? string.Empty,
                        copies: dialog.PrintTicket?.CopyCount ?? 1);
                }
                catch (Exception printEx)
                {
                    ExportAuditRecorder.TryRecord(audit,
                        ExportAuditOutcome.Failure, "طباعة مباشرة",
                        dialog.PrintQueue?.FullName ?? string.Empty,
                        error: printEx.Message);
                    throw;
                }
            }
            catch (Exception ex) { ShowError("طباعة كشف الحساب", ex); }
        }

        private static void Require(AppPermission permission)
        {
            if (PermissionService.IsDeniedForLoggedInUser(permission))
                throw new PermissionDeniedException(permission,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, permission));
        }

        private static string? NullIfBlank(string? text) =>
            string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private static decimal ParseDecimal(string? text, string label)
        {
            if (decimal.TryParse((text ?? "").Trim(),
                    NumberStyles.Number, CultureInfo.InvariantCulture,
                    out decimal value)
                || decimal.TryParse((text ?? "").Trim(),
                    NumberStyles.Number,
                    CultureInfo.GetCultureInfo("ar-EG"), out value))
                return value;
            throw new ServiceProviderException(
                $"{label} يجب أن يكون رقمًا صحيحًا.");
        }

        private void ShowError(string action, Exception ex) =>
            MessageBox.Show(ex.InnerException?.Message ?? ex.Message,
                action, MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
