using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// نافذة اتفاق مقاول بجدول كميات ومستخلصاته (بند 8):
    /// إنشاء اتفاق بشروط صريحة وبنود BOQ، قياس تراكمي
    /// بمسودة، اعتماد أدمن/مدير بفاتورة مستخلص مستقلة
    /// بالإجمالي واحتجاز منفصل، اعتماد ذاتي بسبب عند غياب
    /// معتمِد آخر فقط (الخدمة تتحقق وترفض إن وُجد)، عكس
    /// بإشعار دائن، إفراج احتجاز موثق، ربط دفعات مورد
    /// قائمة على الحساب بسقوفها، وطباعة المستخلص من
    /// لقطاته. كل بوابة صلاحية وقاعدة مال في الخدمة؛
    /// هنا إدخال وعرض ورسائل عربية كما هي.
    /// </summary>
    public partial class ContractorBoqWindow : Window
    {
        private readonly AppDbContext _context = new();
        private readonly ContractorBoqService _service;
        private readonly int _projectId;
        private int? _agreementId;
        private BoqAgreementDetail? _detail;
        private int? _certificateId;
        private bool _newDraftMode;
        private bool _loading;

        private readonly ObservableCollection<BoqRow> _boqRows = new();
        private readonly ObservableCollection<MeasureRow> _measureRows
            = new();
        private readonly ObservableCollection<DeductionRow>
            _deductionRows = new();
        private List<(int Id, string Name)> _contractors = new();
        private List<(int? Id, string Name)> _stages = new();
        private List<BoqAllocatablePayment> _allocatable = new();
        private List<AllocationRow> _allocationRows = new();

        private sealed class BoqRow
        {
            public int? Id { get; set; }
            public string? Code { get; set; }
            public string Description { get; set; } = string.Empty;
            public string? Unit { get; set; }
            public decimal ContractQuantity { get; set; }
            public decimal UnitPrice { get; set; }
            public string SourceKind { get; set; } =
                BoqLineSources.Contract;
            public string? PriceSource { get; set; }
        }

        private sealed class MeasureRow
        {
            public int BoqLineId { get; set; }
            public string Description { get; set; } = string.Empty;
            public string? Unit { get; set; }
            public decimal ContractQuantity { get; set; }
            public decimal UnitPrice { get; set; }
            public decimal PreviousQuantity { get; set; }
            public decimal CumulativeQuantity { get; set; }
        }

        private sealed class DeductionRow
        {
            public string Description { get; set; } = string.Empty;
            public decimal Amount { get; set; }
            public string? DocumentReference { get; set; }
        }

        private sealed class AllocationRow
        {
            public string Id { get; set; } = string.Empty;
            public string Kind { get; set; } = string.Empty;
            public string PaymentNumber { get; set; } = string.Empty;
            public string CertificateLabel { get; set; } = string.Empty;
            public decimal Amount { get; set; }
            public string DateLabel { get; set; } = string.Empty;
            public string? Reason { get; set; }
        }

        private static BoqActor Actor => BoqActor.FromSession();

        public ContractorBoqWindow(int projectId, int? agreementId = null)
        {
            InitializeComponent();
            _service = new ContractorBoqService(_context);
            _projectId = projectId;
            _agreementId = agreementId;
            PaidByComboBox.ItemsSource = new[]
                { "المكتب", "العميل مباشرة" };
            PaidByComboBox.SelectedIndex = 0;
            AllocationKindComboBox.ItemsSource = new[]
            {
                CertificatePaymentAllocationKinds.CertificatePayment,
                CertificatePaymentAllocationKinds.AdvancePayment
            };
            AllocationKindComboBox.SelectedIndex = 0;
            BoqLinesDataGrid.ItemsSource = _boqRows;
            MeasureDataGrid.ItemsSource = _measureRows;
            DeductionsDataGrid.ItemsSource = _deductionRows;
            MeasurementDatePicker.SelectedDate = DateTime.Today;
            if (!_agreementId.HasValue)
                _boqRows.Add(new BoqRow());
            Loaded += async (_, _) => await LoadAsync();
            Closed += (_, _) => _context.Dispose();
        }

        private async Task LoadAsync()
        {
            try
            {
                var project = await _context.SiteProjects
                    .FirstOrDefaultAsync(p => p.Id == _projectId);
                HeaderText.Text = _agreementId.HasValue
                    ? $"مستخلصات مقاول BOQ — {project?.ProjectName}"
                    : $"اتفاق مقاول جديد بجدول كميات — {project?.ProjectName}";
                var contractors = await _context.SuppliersOrContractors
                    .OrderBy(s => s.Name).ToListAsync();
                _contractors = contractors
                    .Select(s => (s.ID, $"{s.Name} ({s.Type})"))
                    .ToList();
                ContractorComboBox.ItemsSource =
                    _contractors.Select(c => c.Name).ToList();
                if (_contractors.Count > 0)
                    ContractorComboBox.SelectedIndex = 0;
                var stages = await _context.SiteProjectStages
                    .Where(s => s.ProjectId == _projectId)
                    .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
                    .ToListAsync();
                _stages = new List<(int?, string)>
                    { (null, "المشروع كله (بلا مرحلة)") };
                _stages.AddRange(stages.Select(
                    s => ((int?)s.Id, s.StageName)));
                StageComboBox.ItemsSource =
                    _stages.Select(s => s.Name).ToList();
                StageComboBox.SelectedIndex = 0;

                if (_agreementId.HasValue)
                    await ReloadDetailAsync();
                else
                {
                    SummaryText.Text =
                        "اتفاق جديد: شروط احتجاز ودفعة صريحة من اتفاقه الفعلي وبنود جدول كميات بسعر كل بند. الاتفاق نفسه ليس التزامًا؛ الالتزام عند اعتماد مستخلص بفاتورته المستقلة.";
                    ApplyEnablement();
                }
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private async Task ReloadDetailAsync(
            int? selectCertificateId = null)
        {
            if (!_agreementId.HasValue) return;
            _loading = true;
            try
            {
                _detail = await _service.GetDetailAsync(
                    _agreementId.Value);
                var a = _detail.Agreement;
                var s = _detail.Summary;
                HeaderText.Text =
                    $"مستخلصات BOQ — {a.Title} — {_detail.ProjectName}";
                SummaryText.Text =
                    $"المقاول: {_detail.ContractorName} | الحالة: {a.State}" +
                    $" | قيمة الاتفاق {s.ContractValue:N2} ج.م" +
                    $" | تراكمي أعمال {s.CumulativeGrossAmount:N2}" +
                    $" | فواتير مستخلص صافية بالإشعارات {s.InvoicedGrossAmount:N2}" +
                    $" | محتجَز باقٍ {s.RetentionHeldAmount:N2}" +
                    $" (مفرج {s.RetentionReleasedAmount:N2})" +
                    $" | مستحق الآن {s.PayableNowBeforePayments:N2}" +
                    $" | مسدد مربوط {s.CertificatePaymentsAllocatedAmount:N2}" +
                    $" | متبقٍّ الآن {s.RemainingPayableNowAmount:N2} ج.م";
                AgreementStateText.Text =
                    $"اتفاق قائم ({a.State}) — شروطه للعرض؛ تعديلها لا يكون بأثر رجعي على مستخلصات معتمدة.";
                ContractorComboBox.SelectedIndex = Math.Max(0,
                    _contractors.FindIndex(
                        c => c.Id == a.SupplierOrContractorId));
                StageComboBox.SelectedIndex = Math.Max(0,
                    _stages.FindIndex(x => x.Id == a.StageId));
                TitleTextBox.Text = a.Title;
                PaidByComboBox.SelectedIndex =
                    a.PaidBy == SiteExpensePaidBy.Office ? 0 : 1;
                RetentionPercentageTextBox.Text =
                    a.RetentionPercentage.ToString(
                        "0.####", CultureInfo.InvariantCulture);
                RetentionCapTextBox.Text = a.RetentionCapAmount?
                    .ToString("0.##", CultureInfo.InvariantCulture)
                    ?? string.Empty;
                AdvanceAmountTextBox.Text = a.AdvanceAmount.ToString(
                    "0.##", CultureInfo.InvariantCulture);
                AdvanceRecoveryTextBox.Text =
                    a.AdvanceRecoveryPercentage.ToString(
                        "0.####", CultureInfo.InvariantCulture);
                TermsTextBox.Text = a.TermsText ?? string.Empty;

                _boqRows.Clear();
                foreach (var line in _detail.Lines)
                    _boqRows.Add(new BoqRow
                    {
                        Id = line.Id, Code = line.Code,
                        Description = line.Description,
                        Unit = line.Unit,
                        ContractQuantity = line.ContractQuantity,
                        UnitPrice = line.UnitPrice,
                        SourceKind = line.SourceKind,
                        PriceSource = line.PriceSource
                    });
                BoqTotalText.Text =
                    $"قيمة جدول الكميات: {s.ContractValue:N2} ج.م";

                CertificateComboBox.ItemsSource = _detail.Certificates
                    .Select(c => CertificateLabel(c)).ToList();
                int? wanted = selectCertificateId ?? _certificateId;
                int index = wanted.HasValue
                    ? _detail.Certificates.ToList()
                        .FindIndex(c => c.Id == wanted.Value)
                    : _detail.Certificates.Count - 1;
                if (index >= 0)
                {
                    CertificateComboBox.SelectedIndex = index;
                    _certificateId =
                        _detail.Certificates[index].Id;
                    _newDraftMode = false;
                    await LoadCertificateEditorAsync(
                        _detail.Certificates[index]);
                }
                else
                {
                    _certificateId = null;
                    CertificateStateText.Text =
                        "لا مستخلصات بعد — أنشئ مسودة قياس تراكمي.";
                    _measureRows.Clear();
                    _deductionRows.Clear();
                    CertificateTotalsText.Text = string.Empty;
                }

                PaymentsSummaryText.Text =
                    $"مستحق الآن {s.PayableNowBeforePayments:N2} ج.م" +
                    $" | مربوط به {s.CertificatePaymentsAllocatedAmount:N2}" +
                    $" | متبقٍّ {s.RemainingPayableNowAmount:N2}" +
                    $" | دفعة مقدمة متفق عليها {s.AdvanceAmount:N2}" +
                    $" مدفوعة مربوطة {s.AdvancePaidAmount:N2}" +
                    $" متبقي دفعها {s.AdvanceRemainingToPayAmount:N2}" +
                    $" استُرد منها {s.AdvanceRecoveredAmount:N2}" +
                    $" | محتجَز باقٍ {s.RetentionHeldAmount:N2} ج.م";
                await LoadAllocationsAsync();
                EventsTextBox.Text = BuildEventsText();
                ApplyEnablement();
            }
            finally { _loading = false; }
        }

        private string CertificateLabel(ProgressCertificate c) =>
            $"مستخلص {c.Number}{(c.IsFinal ? " ختامي" : "")} — {c.State}" +
            (c.IsSelfApproval ? " — اعتماد ذاتي" : "") +
            $" — {c.MeasurementDate:yyyy-MM-dd}" +
            $" — إجمالي فترة {c.GrossPeriodAmount:N2}" +
            $" — صافي {c.NetPayableAmount:N2} ج.م";

        private async Task LoadCertificateEditorAsync(
            ProgressCertificate certificate)
        {
            var lines = await _context.CertificateLines
                .Where(l => l.CertificateId == certificate.Id)
                .OrderBy(l => l.SortOrder).ToListAsync();
            var deductions = await _context.CertificateDeductions
                .Where(d => d.CertificateId == certificate.Id)
                .ToListAsync();
            _measureRows.Clear();
            foreach (var line in lines)
                _measureRows.Add(new MeasureRow
                {
                    BoqLineId = line.BoqLineId,
                    Description = line.Description,
                    Unit = line.Unit,
                    ContractQuantity = line.ContractQuantity,
                    UnitPrice = line.UnitPrice,
                    PreviousQuantity = line.PreviousQuantity,
                    CumulativeQuantity = line.CumulativeQuantity
                });
            _deductionRows.Clear();
            foreach (var d in deductions)
                _deductionRows.Add(new DeductionRow
                {
                    Description = d.Description,
                    Amount = d.Amount,
                    DocumentReference = d.DocumentReference
                });
            MeasurementDatePicker.SelectedDate =
                certificate.MeasurementDate;
            PeriodFromPicker.SelectedDate = certificate.PeriodFrom;
            PeriodToPicker.SelectedDate = certificate.PeriodTo;
            IsFinalCheckBox.IsChecked = certificate.IsFinal;
            CertificateNotesTextBox.Text =
                certificate.Notes ?? string.Empty;
            var invoice = _detail?.Invoices.FirstOrDefault(i =>
                i.CertificateId == certificate.Id
                && i.Kind
                    == CertificateInvoiceKinds.CertificateInvoice);
            var credit = _detail?.Invoices.FirstOrDefault(i =>
                i.CertificateId == certificate.Id
                && i.Kind == CertificateInvoiceKinds.CreditNote);
            CertificateStateText.Text =
                $"الحالة: {certificate.State}" +
                (certificate.IsSelfApproval
                    ? $" | اعتماد ذاتي — السبب: {certificate.SelfApprovalReason}"
                    : "") +
                (invoice != null
                    ? $" | فاتورة مستخلص {invoice.DocumentNumber} بقيمة الفترة الإجمالية {invoice.GrossAmount:N2} ج.م"
                    : "") +
                (credit != null
                    ? $" | إشعار دائن {credit.DocumentNumber} {credit.GrossAmount:N2} ج.م — {credit.Reason}"
                    : "") +
                (certificate.State
                    == ProgressCertificateStates.Draft
                    ? " | مسودة قابلة للتعديل — لا التزام قبل الاعتماد"
                    : " | معتمد/معكوس لا يُعدَّل؛ التصحيح بمستخلص لاحق أو عكس بإشعار دائن");
            CertificateTotalsText.Text = TotalsText(certificate);
            ApplyEnablement();
        }

        private static string TotalsText(ProgressCertificate c) =>
            $"إجمالي الفترة قبل الاحتجاز {c.GrossPeriodAmount:N2} ج.م" +
            $" | تراكمي {c.CumulativeGrossAmount:N2}" +
            $" | احتجاز منفصل {c.RetentionAmount:N2}" +
            $" | استرداد دفعة {c.AdvanceRecoveryAmount:N2}" +
            $" | خصومات {c.DeductionsAmount:N2}" +
            $" | صافي مستحق الآن {c.NetPayableAmount:N2} ج.م";

        private async Task LoadAllocationsAsync()
        {
            if (_detail == null) return;
            _allocatable = (await _service
                .GetAllocatablePaymentsAsync(
                    _detail.Agreement.SupplierOrContractorId))
                .ToList();
            AllocatablePaymentComboBox.ItemsSource =
                _allocatable.Select(p => p.DisplayLine).ToList();
            if (_allocatable.Count > 0)
                AllocatablePaymentComboBox.SelectedIndex = 0;

            var paymentIds = _detail.Allocations
                .Select(a => a.SupplierPaymentId).Distinct().ToList();
            var numbers = await _context.SupplierPayments
                .Where(p => paymentIds.Contains(p.ID))
                .Select(p => new { p.ID, p.TransactionNumber })
                .ToListAsync();
            var certNumbers = _detail.Certificates
                .ToDictionary(c => c.Id, c => c.Number);
            _allocationRows = _detail.Allocations.Select(a =>
                new AllocationRow
                {
                    Id = a.Id,
                    Kind = a.Kind,
                    PaymentNumber = numbers.FirstOrDefault(
                        n => n.ID == a.SupplierPaymentId)
                        ?.TransactionNumber
                        ?? $"دفعة #{a.SupplierPaymentId}",
                    CertificateLabel = a.CertificateId.HasValue
                        && certNumbers.TryGetValue(
                            a.CertificateId.Value, out int number)
                        ? $"مستخلص {number}" : "الاتفاق",
                    Amount = a.Amount,
                    DateLabel = a.OccurredAtUtc.ToLocalTime()
                        .ToString("yyyy-MM-dd",
                            CultureInfo.InvariantCulture),
                    Reason = a.Reason
                }).ToList();
            AllocationsDataGrid.ItemsSource = _allocationRows;
        }

        private string BuildEventsText()
        {
            if (_detail == null) return string.Empty;
            var certNumbers = _detail.Certificates
                .ToDictionary(c => c.Id, c => c.Number);
            var lines = new List<string>();
            foreach (var e in _detail.Events)
                lines.Add(
                    $"{e.OccurredAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}" +
                    $" — مستخلص {(certNumbers.TryGetValue(e.CertificateId, out int n) ? n.ToString() : "?")}" +
                    $" — {CertificateEventTypes.DisplayName(e.EventType)}" +
                    (e.ActorUsername == null
                        ? "" : $" — {e.ActorUsername}") +
                    (string.IsNullOrWhiteSpace(e.Reason)
                        ? "" : $" — {e.Reason}"));
            foreach (var r in _detail.RetentionEvents)
                lines.Add(
                    $"{r.OccurredAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}" +
                    $" — احتجاز: {r.Kind} {r.Amount:N2} ج.م" +
                    (r.ActorUsername == null
                        ? "" : $" — {r.ActorUsername}") +
                    (string.IsNullOrWhiteSpace(r.Reason)
                        ? "" : $" — {r.Reason}"));
            return lines.Count == 0
                ? "لا أحداث بعد."
                : string.Join(Environment.NewLine, lines);
        }

        private void ApplyEnablement()
        {
            bool existing = _agreementId.HasValue;
            CreateAgreementButton.IsEnabled = !existing;
            ContractorComboBox.IsEnabled = !existing;
            StageComboBox.IsEnabled = !existing;
            TitleTextBox.IsReadOnly = existing;
            PaidByComboBox.IsEnabled = !existing;
            RetentionPercentageTextBox.IsReadOnly = existing;
            RetentionCapTextBox.IsReadOnly = existing;
            AdvanceAmountTextBox.IsReadOnly = existing;
            AdvanceRecoveryTextBox.IsReadOnly = existing;
            TermsTextBox.IsReadOnly = existing;
            SaveNewBoqLineButton.IsEnabled = existing;
            CertificatesPanel.IsEnabled = existing;
            PaymentsPanel.IsEnabled = existing;

            var certificate = CurrentCertificate();
            bool draft = _newDraftMode
                || certificate?.State
                    == ProgressCertificateStates.Draft;
            bool approved = certificate?.State
                == ProgressCertificateStates.Approved;
            SaveDraftButton.IsEnabled = existing && draft;
            ApproveButton.IsEnabled = existing && approved == false
                && certificate != null
                && certificate.State
                    == ProgressCertificateStates.Draft;
            ReverseButton.IsEnabled = existing && approved;
            PrintButton.IsEnabled = existing && certificate != null;
            MeasureDataGrid.IsReadOnly = !draft;
            DeductionsDataGrid.IsReadOnly = !draft;
            MeasurementDatePicker.IsEnabled = draft;
            PeriodFromPicker.IsEnabled = draft;
            PeriodToPicker.IsEnabled = draft;
            IsFinalCheckBox.IsEnabled = draft;
            CertificateNotesTextBox.IsReadOnly = !draft;
        }

        private ProgressCertificate? CurrentCertificate() =>
            _detail?.Certificates.FirstOrDefault(
                c => c.Id == _certificateId);

        // ---------- الاتفاق وبنوده ----------

        private async void CreateAgreement_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                BoqLinesDataGrid.CommitEdit(
                    DataGridEditingUnit.Row, true);
                if (ContractorComboBox.SelectedIndex < 0)
                    throw new ContractorBoqException(
                        "اختر المقاول من قائمة الموردين/المقاولين أولًا.");
                var input = new ContractorAgreementInput
                {
                    ProjectId = _projectId,
                    StageId = _stages[
                        Math.Max(0, StageComboBox.SelectedIndex)].Id,
                    SupplierOrContractorId = _contractors[
                        ContractorComboBox.SelectedIndex].Id,
                    Title = TitleTextBox.Text,
                    PaidBy = PaidByComboBox.SelectedIndex == 1
                        ? SiteExpensePaidBy.ClientDirect
                        : SiteExpensePaidBy.Office,
                    RetentionPercentage = ParseDecimal(
                        RetentionPercentageTextBox.Text,
                        "نسبة الاحتجاز"),
                    RetentionCapAmount = ParseDecimalOrNull(
                        RetentionCapTextBox.Text, "سقف الاحتجاز"),
                    AdvanceAmount = ParseDecimal(
                        AdvanceAmountTextBox.Text, "الدفعة المقدمة"),
                    AdvanceRecoveryPercentage = ParseDecimal(
                        AdvanceRecoveryTextBox.Text,
                        "نسبة استرداد الدفعة"),
                    TermsText = TermsTextBox.Text,
                    Lines = _boqRows
                        .Where(r => !string.IsNullOrWhiteSpace(
                            r.Description))
                        .Select(ToLineInput).ToList()
                };
                var agreement = await _service.CreateAgreementAsync(
                    input, Actor);
                _agreementId = agreement.Id;
                await ReloadDetailAsync();
                MessageBox.Show(
                    "أُنشئ اتفاق المقاول بجدول كمياته. أنشئ مسودة مستخلص للقياس التراكمي.",
                    "مستخلصات BOQ", MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private static BoqLineInput ToLineInput(BoqRow row) => new()
        {
            Code = row.Code,
            Description = row.Description,
            Unit = row.Unit,
            ContractQuantity = row.ContractQuantity,
            UnitPrice = row.UnitPrice,
            SourceKind = string.IsNullOrWhiteSpace(row.SourceKind)
                ? BoqLineSources.Contract : row.SourceKind.Trim(),
            PriceSource = row.PriceSource
        };

        private void AddBoqLine_Click(object sender, RoutedEventArgs e)
            => _boqRows.Add(new BoqRow());

        private void RemoveBoqLine_Click(
            object sender, RoutedEventArgs e)
        {
            if (_agreementId.HasValue)
            {
                ShowError(new ContractorBoqException(
                    "بند اتفاق قائم لا يُحذف من هنا؛ السطر الداخل في مستخلص معتمد مجمد، والزيادة بسطر جديد."));
                return;
            }
            if (BoqLinesDataGrid.SelectedItem is BoqRow row)
                _boqRows.Remove(row);
        }

        private async void SaveNewBoqLine_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (!_agreementId.HasValue) return;
                BoqLinesDataGrid.CommitEdit(
                    DataGridEditingUnit.Row, true);
                if (BoqLinesDataGrid.SelectedItem is not BoqRow row
                    || row.Id.HasValue)
                    throw new ContractorBoqException(
                        "أضف بندًا جديدًا (+ بند)، املأه، حدّده، ثم احفظه في الاتفاق. البنود القائمة لا تُعدَّل هنا.");
                await _service.AddBoqLineAsync(
                    _agreementId.Value, ToLineInput(row), Actor);
                await ReloadDetailAsync();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        // ---------- المستخلص ----------

        private async void Certificate_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading || _detail == null) return;
            int index = CertificateComboBox.SelectedIndex;
            if (index < 0 || index >= _detail.Certificates.Count)
                return;
            try
            {
                _newDraftMode = false;
                _certificateId = _detail.Certificates[index].Id;
                await LoadCertificateEditorAsync(
                    _detail.Certificates[index]);
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private async void NewDraft_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (_detail == null) return;
                _newDraftMode = true;
                _certificateId = null;
                CertificateComboBox.SelectedIndex = -1;
                var latestApproved = _detail.Certificates
                    .Where(c => c.State
                        == ProgressCertificateStates.Approved)
                    .OrderByDescending(c => c.Number)
                    .FirstOrDefault();
                var previousQuantities = new Dictionary<int, decimal>();
                if (latestApproved != null)
                {
                    var previousLines = await _context.CertificateLines
                        .Where(l => l.CertificateId
                            == latestApproved.Id)
                        .ToListAsync();
                    foreach (var line in previousLines)
                        previousQuantities[line.BoqLineId] =
                            line.CumulativeQuantity;
                }
                _measureRows.Clear();
                foreach (var line in _detail.Lines)
                {
                    decimal previous = previousQuantities
                        .TryGetValue(line.Id, out var q) ? q : 0m;
                    _measureRows.Add(new MeasureRow
                    {
                        BoqLineId = line.Id,
                        Description = line.Description,
                        Unit = line.Unit,
                        ContractQuantity = line.ContractQuantity,
                        UnitPrice = line.UnitPrice,
                        PreviousQuantity = previous,
                        CumulativeQuantity = previous
                    });
                }
                _deductionRows.Clear();
                MeasurementDatePicker.SelectedDate = DateTime.Today;
                PeriodFromPicker.SelectedDate = null;
                PeriodToPicker.SelectedDate = null;
                IsFinalCheckBox.IsChecked = false;
                CertificateNotesTextBox.Text = string.Empty;
                CertificateStateText.Text =
                    "مسودة جديدة: أدخل الكمية التراكمية المقاسة لكل بند (السابق مقفل) ثم احفظ المسودة لترى التسوية قبل الاعتماد.";
                CertificateTotalsText.Text = string.Empty;
                ApplyEnablement();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private ProgressCertificateInput CertificateInput()
        {
            MeasureDataGrid.CommitEdit(DataGridEditingUnit.Row, true);
            DeductionsDataGrid.CommitEdit(
                DataGridEditingUnit.Row, true);
            return new ProgressCertificateInput
            {
                MeasurementDate = MeasurementDatePicker.SelectedDate
                    ?? DateTime.Today,
                PeriodFrom = PeriodFromPicker.SelectedDate,
                PeriodTo = PeriodToPicker.SelectedDate,
                IsFinal = IsFinalCheckBox.IsChecked == true,
                Notes = CertificateNotesTextBox.Text,
                CumulativeQuantities = _measureRows.ToDictionary(
                    r => r.BoqLineId, r => r.CumulativeQuantity),
                Deductions = _deductionRows
                    .Where(r => !string.IsNullOrWhiteSpace(
                        r.Description))
                    .Select(r => new CertificateDeductionInput
                    {
                        Description = r.Description,
                        Amount = r.Amount,
                        DocumentReference = r.DocumentReference
                    }).ToList()
            };
        }

        private async void SaveDraft_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (!_agreementId.HasValue) return;
                ProgressCertificate certificate;
                if (_newDraftMode || !_certificateId.HasValue)
                    certificate = await _service.CreateDraftAsync(
                        _agreementId.Value, CertificateInput(), Actor);
                else
                    certificate = await _service.UpdateDraftAsync(
                        _certificateId.Value, CertificateInput(), Actor);
                _newDraftMode = false;
                await ReloadDetailAsync(certificate.Id);
                MessageBox.Show(
                    "حُفظت مسودة المستخلص بتسويتها الظاهرة — لا التزام قبل الاعتماد.",
                    "مستخلصات BOQ", MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private async void Approve_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var certificate = CurrentCertificate();
                if (certificate == null) return;
                if (!SafeConfirm.Ask(this,
                        $"اعتماد مستخلص {certificate.Number}؟\n" +
                        TotalsText(certificate) + "\n" +
                        "الاعتماد ينشئ فاتورة مستخلص مستقلة واحدة بقيمة الفترة الإجمالية قبل الاحتجاز، واحتجازًا منفصلًا بسجل إفراج. لا تعديل بعده؛ العكس بإشعار دائن.",
                        "اعتماد مستخلص BOQ"))
                    return;
                try
                {
                    await _service.ApproveAsync(
                        certificate.Id, Actor);
                }
                catch (ContractorBoqException ex)
                    when (ex.Message.Contains("سببًا مكتوبًا"))
                {
                    // اعتماد ذاتي عند غياب معتمِد آخر: الخدمة
                    // تحققت من الغياب؛ نطلب السبب ونعيد مرة واحدة.
                    string? reason = BoqPrompt.Ask(this,
                        "اعتماد ذاتي",
                        "أنت منشئ المستخلص ولا يوجد معتمِد آخر (مسؤول/مدير) متاح. اكتب سبب الاعتماد الذاتي — سيظهر في السجل والطباعة «اعتماد ذاتي»:");
                    if (string.IsNullOrWhiteSpace(reason)) return;
                    await _service.ApproveAsync(
                        certificate.Id, Actor, reason);
                }
                await ReloadDetailAsync(certificate.Id);
                MessageBox.Show(
                    "اعتُمد المستخلص وصدرت فاتورته المستقلة بالإجمالي، والاحتجاز منفصل بسجل إفراج.",
                    "مستخلصات BOQ", MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private async void Reverse_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var certificate = CurrentCertificate();
                if (certificate == null) return;
                string? reason = BoqPrompt.Ask(this,
                    "عكس بإشعار دائن",
                    $"سبب عكس مستخلص {certificate.Number} بإشعار دائن كامل القيمة الإجمالية (الأصل يبقى لا يُعدَّل ولا يُحذف):");
                if (string.IsNullOrWhiteSpace(reason)) return;
                await _service.ReverseAsync(
                    certificate.Id, Actor, reason);
                await ReloadDetailAsync(certificate.Id);
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private async void Print_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var certificate = CurrentCertificate();
                if (_detail == null || certificate == null) return;
                var lines = await _context.CertificateLines
                    .Where(l => l.CertificateId == certificate.Id)
                    .OrderBy(l => l.SortOrder).ToListAsync();
                var deductions = await _context.CertificateDeductions
                    .Where(d => d.CertificateId == certificate.Id)
                    .ToListAsync();
                var paymentIds = _detail.Allocations
                    .Select(a => a.SupplierPaymentId)
                    .Distinct().ToList();
                var numbers = (await _context.SupplierPayments
                    .Where(p => paymentIds.Contains(p.ID))
                    .Select(p => new { p.ID, p.TransactionNumber })
                    .ToListAsync())
                    .ToDictionary(p => p.ID, p => p.TransactionNumber);
                var document = BoqCertificateReportBuilder.Build(
                    _detail, certificate, lines, deductions,
                    paymentNumbers: numbers);
                ReportPrintHelper.ShowPrintWindow(document, this);
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private void AddDeduction_Click(
            object sender, RoutedEventArgs e)
            => _deductionRows.Add(new DeductionRow());

        private void RemoveDeduction_Click(
            object sender, RoutedEventArgs e)
        {
            if (DeductionsDataGrid.SelectedItem is DeductionRow row)
                _deductionRows.Remove(row);
        }

        // ---------- الدفعات والاحتجاز ----------

        private async void RefreshPayments_Click(
            object sender, RoutedEventArgs e)
        {
            try { await ReloadDetailAsync(); }
            catch (Exception ex) { ShowError(ex); }
        }

        private async void Allocate_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (!_agreementId.HasValue) return;
                int index = AllocatablePaymentComboBox.SelectedIndex;
                if (index < 0 || index >= _allocatable.Count)
                    throw new ContractorBoqException(
                        "لا دفعة قائمة على الحساب قابلة للربط لهذا المقاول. سجّل الدفعة من «مدفوعات الموردين» بلا ربطها بفاتورة شراء ثم حدّث هنا.");
                string kind = AllocationKindComboBox.SelectedItem
                    as string
                    ?? CertificatePaymentAllocationKinds
                        .CertificatePayment;
                int? certificateId =
                    AllocateToSelectedCertificateCheckBox.IsChecked
                        == true
                    && kind == CertificatePaymentAllocationKinds
                        .CertificatePayment
                        ? _certificateId : null;
                decimal amount = ParseDecimal(
                    AllocationAmountTextBox.Text, "مبلغ الربط");
                await _service.AllocatePaymentAsync(
                    _agreementId.Value, certificateId,
                    _allocatable[index].Payment.ID, amount, kind,
                    Actor);
                AllocationAmountTextBox.Text = string.Empty;
                await ReloadDetailAsync();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private async void ReverseAllocation_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (AllocationsDataGrid.SelectedItem
                    is not AllocationRow row)
                    throw new ContractorBoqException(
                        "حدّد ربط الدفعة المراد عكسه من الجدول أولًا.");
                string? answer = BoqPrompt.Ask(this,
                    "عكس ربط دفعة",
                    $"مبلغ العكس وسببه بصيغة: المبلغ | السبب\nالربط المحدد: {row.Kind} {row.Amount:N2} ج.م من {row.PaymentNumber}. الأصل يبقى والعكس صف سالب بسبب.");
                if (string.IsNullOrWhiteSpace(answer)) return;
                var parts = answer.Split('|', 2);
                if (parts.Length < 2
                    || string.IsNullOrWhiteSpace(parts[1]))
                    throw new ContractorBoqException(
                        "اكتب مبلغ العكس وسببه بصيغة: المبلغ | السبب");
                decimal amount = ParseDecimal(
                    parts[0].Trim(), "مبلغ عكس الربط");
                await _service.ReversePaymentAllocationAsync(
                    row.Id, amount, Actor, parts[1].Trim());
                await ReloadDetailAsync();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private async void ReleaseRetention_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (!_agreementId.HasValue || _detail == null) return;
                string? answer = BoqPrompt.Ask(this,
                    "إفراج عن احتجاز",
                    $"المحتجَز الباقي {_detail.Summary.RetentionHeldAmount:N2} ج.م. اكتب مبلغ الإفراج وسببه بصيغة: المبلغ | السبب (استلام ابتدائي/نهائي أو انتهاء صيانة):");
                if (string.IsNullOrWhiteSpace(answer)) return;
                var parts = answer.Split('|', 2);
                if (parts.Length < 2
                    || string.IsNullOrWhiteSpace(parts[1]))
                    throw new ContractorBoqException(
                        "اكتب مبلغ الإفراج وسببه بصيغة: المبلغ | السبب");
                decimal amount = ParseDecimal(
                    parts[0].Trim(), "مبلغ الإفراج");
                await _service.ReleaseRetentionAsync(
                    _agreementId.Value, amount, Actor,
                    parts[1].Trim());
                await ReloadDetailAsync();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        // ---------- أدوات ----------

        private static decimal ParseDecimal(string text, string label)
        {
            if (MaterialPricingLogic.TryParseDecimal(
                    text, out decimal value))
                return value;
            throw new ContractorBoqException(
                $"{label}: أدخل رقمًا صحيحًا (صفر صريح إن كان صفرًا).");
        }

        private static decimal? ParseDecimalOrNull(
            string text, string label)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            return ParseDecimal(text, label);
        }

        private void ShowError(Exception ex) =>
            ArabicError.Show(this, "مستخلصات مقاول BOQ",
                ex.InnerException ?? ex);

        private void Close_Click(object sender, RoutedEventArgs e) =>
            Close();
    }

    /// <summary>حوار سبب عربي صغير لإجراءات المستخلص الموثقة.</summary>
    internal static class BoqPrompt
    {
        public static string? Ask(
            Window owner, string title, string label)
        {
            var box = new TextBox
            {
                Height = 76, Padding = new Thickness(8),
                FontSize = 14, TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true
            };
            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock
            {
                Text = label, TextWrapping = TextWrapping.Wrap,
                FontSize = 14, Margin = new Thickness(0, 0, 0, 8)
            });
            panel.Children.Add(box);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 0)
            };
            var ok = new Button
            {
                Content = "تأكيد", Padding = new Thickness(18, 7, 18, 7),
                Margin = new Thickness(4),
                Background = System.Windows.Media.Brushes.SeaGreen,
                Foreground = System.Windows.Media.Brushes.White,
                FontWeight = FontWeights.Bold, IsDefault = true
            };
            var cancel = new Button
            {
                Content = "إلغاء", Padding = new Thickness(18, 7, 18, 7),
                Margin = new Thickness(4), IsCancel = true
            };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            var window = new Window
            {
                Title = title, Content = panel, Owner = owner,
                Width = 560, SizeToContent = SizeToContent.Height,
                WindowStartupLocation =
                    WindowStartupLocation.CenterOwner,
                FlowDirection = FlowDirection.RightToLeft,
                ResizeMode = ResizeMode.NoResize
            };
            ok.Click += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(box.Text))
                {
                    MessageBox.Show(window, "هذا الحقل إلزامي.",
                        title, MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }
                window.DialogResult = true;
            };
            return window.ShowDialog() == true
                ? box.Text.Trim() : null;
        }
    }
}
