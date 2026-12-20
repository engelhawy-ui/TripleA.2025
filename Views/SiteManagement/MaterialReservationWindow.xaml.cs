using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public enum MaterialWindowMode
    {
        Create, Payment, Receipt, Consume, ReceiveAndConsume, Waste, Return
    }

    public partial class MaterialReservationWindow : Window
    {
        private readonly AppDbContext _context = new();
        private readonly MaterialReservationService _service;
        private readonly int _projectId;
        private readonly int? _reservationId;
        private readonly MaterialWindowMode _mode;
        private bool _saving;

        public MaterialReservationWindow(int projectId, MaterialWindowMode mode,
            int? reservationId = null)
        {
            InitializeComponent();
            _service = new MaterialReservationService(_context);
            _projectId = projectId;
            _mode = mode;
            _reservationId = reservationId;
            DatePicker.SelectedDate = DateTime.Today;
            PayerComboBox.SelectedIndex = 0;
            ConfigurePanels();
            Loaded += async (_, _) => await LoadAsync();
        }

        private void ConfigurePanels()
        {
            TitleText.Text = _mode switch
            {
                MaterialWindowMode.Create => "حجز خامة جديد",
                MaterialWindowMode.Payment => "دفعة على حجز خامة",
                MaterialWindowMode.Receipt => "استلام من الحجز إلى الموقع",
                MaterialWindowMode.Consume => "تنفيذ من مخزون الموقع",
                MaterialWindowMode.ReceiveAndConsume => "استلام وصب/تنفيذ مباشر",
                MaterialWindowMode.Waste => "تسجيل هالك من مخزون الموقع",
                _ => "مرتجع من الموقع إلى رصيد الحجز"
            };
            CreatePanel.Visibility = _mode == MaterialWindowMode.Create
                ? Visibility.Visible : Visibility.Collapsed;
            MovementPanel.Visibility = _mode is MaterialWindowMode.Create
                or MaterialWindowMode.Payment
                ? Visibility.Collapsed : Visibility.Visible;
            StagePanel.Visibility = _mode is MaterialWindowMode.Consume
                or MaterialWindowMode.ReceiveAndConsume
                ? Visibility.Visible : Visibility.Collapsed;
            PaymentPanel.Visibility = _mode is MaterialWindowMode.Create
                or MaterialWindowMode.Payment
                ? Visibility.Visible : Visibility.Collapsed;
            PhotoPanel.Visibility = _mode is MaterialWindowMode.Receipt
                or MaterialWindowMode.ReceiveAndConsume
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private async Task LoadAsync()
        {
            try
            {
                SupplierComboBox.ItemsSource = await _context.SuppliersOrContractors
                    .OrderBy(s => s.Name).ToListAsync();
                var stages = await _context.SiteProjectStages
                    .Where(s => s.ProjectId == _projectId)
                    .OrderBy(s => s.SortOrder).ToListAsync();
                StageComboBox.ItemsSource = SupervisionFeeService.GetLeafStages(stages);
                var project = await _context.SiteProjects
                    .FirstOrDefaultAsync(p => p.Id == _projectId);
                if (project?.SupervisionContractId.HasValue == true)
                {
                    var feeService = new SupervisionFeeService(_context);
                    var contract = await _context.ProfessionalSupervisionContracts
                        .FirstOrDefaultAsync(c => c.ID == project.SupervisionContractId.Value);
                    if (contract?.EffectiveKind == SupervisionContractKind.Percentage)
                        await feeService.EnsureFeeItemsAsync(contract, false);
                    var items = (await feeService.GetFeeItemsAsync(
                            project.SupervisionContractId.Value))
                        .Where(i => i.IsActive).ToList();
                    FeeItemComboBox.ItemsSource = items;
                    var preferred = items.FirstOrDefault(i => i.Kind == SupervisionFeeItemKind.Finishing)
                        ?? items.FirstOrDefault(i => i.Kind == SupervisionFeeItemKind.Legacy)
                        ?? items.FirstOrDefault();
                    if (preferred != null) FeeItemComboBox.SelectedValue = preferred.Id;
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل حجوزات الخامات", ex.InnerException ?? ex);
            }
        }

        private void ChoosePhotoButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "صور|*.jpg;*.jpeg;*.png;*.webp|كل الملفات|*.*"
            };
            if (dialog.ShowDialog(this) == true)
                PhotoPathTextBox.Text = dialog.FileName;
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_saving) return;
            _saving = true;
            try
            {
                if (!DatePicker.SelectedDate.HasValue)
                    throw new Exception("اختر التاريخ");
                var date = DatePicker.SelectedDate.Value;
                var notes = string.IsNullOrWhiteSpace(NotesTextBox.Text)
                    ? null : NotesTextBox.Text.Trim();
                switch (_mode)
                {
                    case MaterialWindowMode.Create:
                        await CreateAsync(date, notes);
                        break;
                    case MaterialWindowMode.Payment:
                        await _service.AddPaymentAsync(new MaterialReservationPayment
                        {
                            MaterialReservationId = RequireReservation(),
                            Date = date,
                            Amount = ParseRequired(PaymentAmountTextBox.Text, "مبلغ الدفعة"),
                            Payer = PayerComboBox.SelectedIndex == 1
                                ? MaterialReservationPayer.OfficeOnBehalf
                                : MaterialReservationPayer.ClientDirect,
                            PaymentMethod = PaymentMethodComboBox.Text?.Trim() ?? "",
                            Notes = notes,
                            ClientOperationId = Guid.NewGuid().ToString("N")
                        });
                        break;
                    default:
                        await MovementAsync(date, notes, allowOver: false);
                        break;
                }
                DialogResult = true;
                Close();
            }
            catch (Exception ex) when (ex.Message.Contains("أكبر من")
                && _mode != MaterialWindowMode.Create
                && _mode != MaterialWindowMode.Payment)
            {
                if (SafeConfirm.Ask(ex.Message + "\n\nهل تؤكد التجاوز وتسجيل الحركة؟",
                        "تحذير تجاوز الكمية"))
                {
                    try
                    {
                        await MovementAsync(DatePicker.SelectedDate!.Value,
                            string.IsNullOrWhiteSpace(NotesTextBox.Text)
                                ? null : NotesTextBox.Text.Trim(), allowOver: true);
                        DialogResult = true;
                        Close();
                    }
                    catch (Exception retryEx)
                    {
                        ArabicError.Show(this, "حفظ حركة الخامة",
                            retryEx.InnerException ?? retryEx);
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حفظ حجز الخامة", ex.InnerException ?? ex);
            }
            finally { _saving = false; }
        }

        private async Task CreateAsync(DateTime date, string? notes)
        {
            if (SupplierComboBox.SelectedValue is not int supplierId)
                throw new Exception("اختر المورد");
            var paymentAmount = ParseOptional(PaymentAmountTextBox.Text);
            var reservation = new MaterialReservation
            {
                SiteProjectId = _projectId,
                SupplierId = supplierId,
                MaterialName = MaterialComboBox.Text?.Trim() ?? "",
                Unit = UnitComboBox.Text?.Trim() ?? "",
                ReservedQuantity = ParseRequired(QuantityTextBox.Text, "الكمية المحجوزة"),
                UnitPrice = ParseRequired(UnitPriceTextBox.Text, "سعر الوحدة"),
                FeeItemId = FeeItemComboBox.SelectedValue as int?,
                Date = date,
                Notes = notes
            };
            MaterialReservationPayment? payment = paymentAmount > 0
                ? new MaterialReservationPayment
                {
                    Date = date, Amount = paymentAmount.Value,
                    Payer = PayerComboBox.SelectedIndex == 1
                        ? MaterialReservationPayer.OfficeOnBehalf
                        : MaterialReservationPayer.ClientDirect,
                    PaymentMethod = PaymentMethodComboBox.Text?.Trim() ?? "",
                    ClientOperationId = Guid.NewGuid().ToString("N")
                } : null;
            await _service.CreateReservationAsync(reservation, payment);
        }

        private async Task MovementAsync(DateTime date, string? notes, bool allowOver)
        {
            var id = RequireReservation();
            var qty = ParseRequired(MovementQuantityTextBox.Text, "الكمية");
            var price = ParseOptional(MovementPriceTextBox.Text);
            var operationId = Guid.NewGuid().ToString("N");
            switch (_mode)
            {
                case MaterialWindowMode.Receipt:
                    await _service.ReceiveAsync(id, qty, date, price,
                        NullIfEmpty(PhotoPathTextBox.Text), notes, allowOver, operationId);
                    break;
                case MaterialWindowMode.Consume:
                    await _service.ConsumeAsync(id, RequireStage(), qty, date,
                        price, notes, allowOver, operationId);
                    break;
                case MaterialWindowMode.ReceiveAndConsume:
                    await _service.ReceiveAndConsumeAsync(id, RequireStage(), qty,
                        date, price, NullIfEmpty(PhotoPathTextBox.Text), notes,
                        allowOver, operationId);
                    break;
                case MaterialWindowMode.Waste:
                    await _service.WasteAsync(id, qty, date, notes, allowOver, operationId);
                    break;
                case MaterialWindowMode.Return:
                    await _service.ReturnToSupplierAsync(id, qty, date, notes,
                        allowOver, operationId);
                    break;
            }
        }

        private int RequireReservation()
            => _reservationId ?? throw new Exception("اختر حجزًا أولًا");
        private int RequireStage()
            => StageComboBox.SelectedValue as int?
               ?? throw new Exception("اختر مرحلة التنفيذ");
        private static string? NullIfEmpty(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        private static decimal ParseRequired(string? text, string label)
            => ParseOptional(text) ?? throw new Exception($"أدخل {label} رقمًا صحيحًا");
        private static decimal? ParseOptional(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var normalized = text.Trim().Replace("٫", ".").Replace(",", ".");
            return decimal.TryParse(normalized, NumberStyles.Number,
                CultureInfo.InvariantCulture, out var value) ? value : null;
        }
        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
