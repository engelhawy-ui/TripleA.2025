using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.OwnersUnion;

namespace SimpleAccountingAppNew.Views.OwnersUnion
{
    /// <summary>
    /// شاشة اتحاد الملاك الكاملة داخل الـShell: اتحادات ووحدات
    /// (بيع وإدارة) ومطالبات/أقساط موزعة بأساس مساحة×معامل أو
    /// ثابت، ومسدد كل وحدة، وبيان فترة مطبوع. كل الحفظ عبر
    /// OwnersUnionService على جداول الوحدة المستقلة فقط.
    /// </summary>
    public partial class OwnersUnionContent : UserControl
    {
        private AppDbContext? _context;
        private OwnersUnionService? _service;
        private int? _editingUnitId;
        private bool _loading;

        public OwnersUnionContent()
        {
            InitializeComponent();
            AssociationBasisCombo.ItemsSource = OwnersUnionConstants.Bases;
            AssociationBasisCombo.SelectedIndex = 0;
            ChargeBasisCombo.ItemsSource = OwnersUnionConstants.Bases;
            ChargeBasisCombo.SelectedIndex = 0;
            UnitStatusCombo.ItemsSource = OwnersUnionConstants.UnitStatuses;
            UnitStatusCombo.SelectedItem = OwnersUnionConstants.UnitOwned;
            ChargeDuePicker.SelectedDate = DateTime.Today.AddDays(15);
            PaymentDatePicker.SelectedDate = DateTime.Today;
            StatementFromPicker.SelectedDate =
                new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            StatementToPicker.SelectedDate = DateTime.Today;
            Loaded += async (_, _) => await RefreshAsync();
        }

        private OwnersUnionService Service =>
            _service ??= new OwnersUnionService(
                _context ??= new AppDbContext());

        public void DisposeContent()
        {
            _context?.Dispose();
            _context = null;
            _service = null;
        }

        private int? AssociationId => AssociationCombo.SelectedValue as int?;

        public async Task RefreshAsync()
        {
            try
            {
                _loading = true;
                int? keep = AssociationId;
                var associations = await Service.ListAssociationsAsync();
                AssociationCombo.ItemsSource = associations;
                AssociationCombo.SelectedValue =
                    keep ?? associations.FirstOrDefault()?.Id;
                _loading = false;
                await LoadAssociationDataAsync();
            }
            catch (Exception ex)
            {
                _loading = false;
                ShowError("تحميل اتحاد الملاك", ex);
            }
        }

        private async Task LoadAssociationDataAsync()
        {
            if (AssociationId is not int id)
            {
                UnitsGrid.ItemsSource = null;
                ChargeCombo.ItemsSource = null;
                LinesGrid.ItemsSource = null;
                return;
            }
            var association = (await Service.ListAssociationsAsync())
                .FirstOrDefault(a => a.Id == id);
            if (association != null)
            {
                AssociationNameBox.Text = association.Name;
                AssociationCityBox.Text = association.City ?? "";
                AssociationBasisCombo.SelectedItem = association.DefaultBasis;
                ChargeBasisCombo.SelectedItem = association.DefaultBasis;
            }
            UnitsGrid.ItemsSource = await Service.ListUnitsAsync(id);
            var charges = await Service.ListChargesAsync(id);
            ChargeCombo.ItemsSource = charges;
            ChargeCombo.SelectedValue = charges.FirstOrDefault()?.Id;
            await LoadLinesAsync();
        }

        private async Task LoadLinesAsync()
        {
            LinesGrid.ItemsSource = ChargeCombo.SelectedValue is int chargeId
                ? await Service.ChargeLinesAsync(chargeId)
                : null;
        }

        private async void AssociationCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            try { await LoadAssociationDataAsync(); }
            catch (Exception ex) { ShowError("تحميل الاتحاد", ex); }
        }

        private async void SaveAssociation_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Create);
                // اتحاد مختار + اسم مطابق = تعديله؛ اسم جديد = اتحاد جديد
                var associations = await Service.ListAssociationsAsync();
                var existing = associations.FirstOrDefault(a =>
                    a.Id == AssociationId
                    && string.Equals(a.Name, AssociationNameBox.Text.Trim(),
                        StringComparison.OrdinalIgnoreCase));
                var saved = await Service.SaveAssociationAsync(
                    new OwnersAssociation
                    {
                        Id = existing?.Id ?? 0,
                        Name = AssociationNameBox.Text,
                        City = NullIfBlank(AssociationCityBox.Text),
                        DefaultBasis = AssociationBasisCombo.SelectedItem
                            as string
                            ?? OwnersUnionConstants.BasisAreaCoefficient,
                        IsActive = true
                    });
                await RefreshAsync();
                AssociationCombo.SelectedValue = saved.Id;
                await LoadAssociationDataAsync();
            }
            catch (Exception ex) { ShowError("حفظ الاتحاد", ex); }
        }

        private void UnitsGrid_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (UnitsGrid.SelectedItem is not OwnersUnit unit) return;
            _editingUnitId = unit.Id;
            UnitCodeBox.Text = unit.UnitCode;
            UnitFloorBox.Text = unit.Floor ?? "";
            UnitAreaBox.Text = unit.AreaSqm.ToString(
                "0.00", CultureInfo.InvariantCulture);
            UnitCoefficientBox.Text = unit.Coefficient.ToString(
                "0.####", CultureInfo.InvariantCulture);
            UnitOwnerBox.Text = unit.OwnerName ?? "";
            UnitPhoneBox.Text = unit.OwnerPhone ?? "";
            UnitSalePriceBox.Text = unit.SalePrice?.ToString(
                "0.00", CultureInfo.InvariantCulture) ?? "";
            UnitStatusCombo.SelectedItem = unit.Status;
            UnitParticipatesCheck.IsChecked = unit.ParticipatesInCharges;
        }

        private void NewUnit_Click(object sender, RoutedEventArgs e)
        {
            _editingUnitId = null;
            UnitsGrid.SelectedItem = null;
            UnitCodeBox.Text = UnitFloorBox.Text = UnitAreaBox.Text = "";
            UnitCoefficientBox.Text = "1";
            UnitOwnerBox.Text = UnitPhoneBox.Text = UnitSalePriceBox.Text = "";
            UnitStatusCombo.SelectedItem = OwnersUnionConstants.UnitOwned;
            UnitParticipatesCheck.IsChecked = true;
        }

        private async void SaveUnit_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Create);
                if (AssociationId is not int associationId)
                    throw new OwnersUnionException(
                        "احفظ/اختر اتحادًا أولًا ثم أضف وحداته.");
                await Service.SaveUnitAsync(new OwnersUnit
                {
                    Id = _editingUnitId ?? 0,
                    AssociationId = associationId,
                    UnitCode = UnitCodeBox.Text,
                    Floor = NullIfBlank(UnitFloorBox.Text),
                    AreaSqm = ParseDecimal(UnitAreaBox.Text, "مساحة الوحدة"),
                    Coefficient = ParseDecimal(
                        UnitCoefficientBox.Text, "معامل الوحدة"),
                    OwnerName = NullIfBlank(UnitOwnerBox.Text),
                    OwnerPhone = NullIfBlank(UnitPhoneBox.Text),
                    SalePrice = string.IsNullOrWhiteSpace(UnitSalePriceBox.Text)
                        ? null
                        : ParseDecimal(UnitSalePriceBox.Text, "سعر البيع"),
                    Status = UnitStatusCombo.SelectedItem as string
                        ?? OwnersUnionConstants.UnitOwned,
                    ParticipatesInCharges =
                        UnitParticipatesCheck.IsChecked == true
                });
                await LoadAssociationDataAsync();
            }
            catch (Exception ex) { ShowError("حفظ الوحدة", ex); }
        }

        private async void DeleteUnit_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Delete);
                if (_editingUnitId is not int unitId)
                    throw new OwnersUnionException("اختر وحدة لحذفها أولًا.");
                if (MessageBox.Show(
                        "حذف الوحدة المختارة؟ وحدة عليها مطالبات لن تُحذف.",
                        "اتحاد الملاك", MessageBoxButton.YesNo,
                        MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
                await Service.DeleteUnitAsync(unitId);
                NewUnit_Click(sender, e);
                await LoadAssociationDataAsync();
            }
            catch (Exception ex) { ShowError("حذف الوحدة", ex); }
        }

        private async void IssueCharge_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Create);
                if (AssociationId is not int associationId)
                    throw new OwnersUnionException("اختر اتحادًا أولًا.");
                if (ChargeDuePicker.SelectedDate is not DateTime due)
                    throw new OwnersUnionException(
                        "ميعاد استحقاق القسط/المطالبة مطلوب.");
                var charge = await Service.IssueChargeAsync(
                    associationId, ChargeTitleBox.Text,
                    NullIfBlank(ChargePeriodBox.Text),
                    ParseDecimal(ChargeTotalBox.Text, "إجمالي المطالبة"),
                    ChargeBasisCombo.SelectedItem as string
                        ?? OwnersUnionConstants.BasisAreaCoefficient,
                    due);
                await LoadAssociationDataAsync();
                ChargeCombo.SelectedValue = charge.Id;
                await LoadLinesAsync();
            }
            catch (Exception ex) { ShowError("إصدار المطالبة", ex); }
        }

        private async void ChargeCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            try { await LoadLinesAsync(); }
            catch (Exception ex) { ShowError("تحميل أسطر المطالبة", ex); }
        }

        private async void RecordPayment_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Create);
                if (LinesGrid.SelectedItem is not OwnersLineView line)
                    throw new OwnersUnionException(
                        "اختر سطر وحدة من جدول المطالبة لتسجيل سدادها.");
                if (PaymentDatePicker.SelectedDate is not DateTime paidAt)
                    throw new OwnersUnionException("تاريخ السداد مطلوب.");
                await Service.RecordPaymentAsync(
                    line.LineId,
                    ParseDecimal(PaymentAmountBox.Text, "مبلغ السداد"),
                    paidAt, NullIfBlank(PaymentMethodBox.Text),
                    NullIfBlank(PaymentReferenceBox.Text), null);
                PaymentAmountBox.Text = "";
                await LoadLinesAsync();
            }
            catch (Exception ex) { ShowError("تسجيل السداد", ex); }
        }

        private async void CancelCharge_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Delete);
                if (ChargeCombo.SelectedValue is not int chargeId)
                    throw new OwnersUnionException("اختر مطالبة لإلغائها.");
                // سبب مكتوب إلزامي في الخدمة؛ يُطلب هنا نصًا صريحًا
                string reason = Microsoft.VisualBasic.Interaction.InputBox(
                    "سبب إلغاء المطالبة (يُحفظ معها):", "إلغاء مطالبة", "");
                if (string.IsNullOrWhiteSpace(reason)) return;
                await Service.CancelChargeAsync(chargeId, reason);
                await LoadAssociationDataAsync();
            }
            catch (Exception ex) { ShowError("إلغاء المطالبة", ex); }
        }

        private async void BuildStatement_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (AssociationId is not int associationId)
                    throw new OwnersUnionException("اختر اتحادًا أولًا.");
                if (StatementFromPicker.SelectedDate is not DateTime from
                    || StatementToPicker.SelectedDate is not DateTime to)
                    throw new OwnersUnionException("حدّد فترة البيان.");
                var statement = await Service.StatementAsync(
                    associationId, from, to);
                StatementBox.Text =
                    OwnersUnionLogic.StatementText(statement);
            }
            catch (Exception ex) { ShowError("بناء البيان", ex); }
        }

        private void PrintStatement_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Print);
                if (string.IsNullOrWhiteSpace(StatementBox.Text))
                    throw new OwnersUnionException(
                        "ابنِ البيان أولًا ثم اطبعه.");
                var document = new FlowDocument(
                    new Paragraph(new Run(StatementBox.Text)))
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    FontFamily = new System.Windows.Media.FontFamily(
                        "Segoe UI"),
                    FontSize = 13,
                    PagePadding = new Thickness(40)
                };
                var dialog = new PrintDialog();
                if (dialog.ShowDialog() == true)
                    dialog.PrintDocument(
                        ((IDocumentPaginatorSource)document)
                            .DocumentPaginator,
                        "بيان اتحاد الملاك");
            }
            catch (Exception ex) { ShowError("طباعة البيان", ex); }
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
            throw new OwnersUnionException(
                $"{label} يجب أن يكون رقمًا صحيحًا.");
        }

        private void ShowError(string action, Exception ex) =>
            MessageBox.Show(ex.InnerException?.Message ?? ex.Message,
                action, MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
