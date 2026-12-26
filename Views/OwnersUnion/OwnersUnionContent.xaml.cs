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
    /// شاشة اتحاد الملاك الكاملة داخل الـShell — إدارة الاتحاد
    /// كخدمة مستمرة بقرار الباشمهندس: اتحادات ووحدات وملاك،
    /// خطط رسوم دورية تولّد أقساطًا بمواعيدها بأساس مساحة×معامل
    /// أو ثابت، مسدد ومتأخرات كل وحدة، مصروفات صندوق الاتحاد
    /// ورصيده، تنبيهات استحقاق حية، وبيان فترة مطبوع. كل الحفظ
    /// عبر OwnersUnionService على جداول الوحدة المستقلة فقط،
    /// وبصلاحيات: إضافة للإنشاء، تعديل للحفظ على قائم، حذف
    /// للإلغاء/الحذف، طباعة للبيان.
    /// </summary>
    public partial class OwnersUnionContent : UserControl
    {
        private AppDbContext? _context;
        private OwnersUnionService? _service;
        private int? _editingUnitId;
        private int? _editingPlanId;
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
            PlanBasisCombo.ItemsSource = OwnersUnionConstants.Bases;
            PlanBasisCombo.SelectedIndex = 0;
            PlanFrequencyCombo.ItemsSource =
                OwnersUnionConstants.Frequencies;
            PlanFrequencyCombo.SelectedItem =
                OwnersUnionConstants.FrequencyMonthly;
            PlanFirstDuePicker.SelectedDate =
                new DateTime(DateTime.Today.Year,
                    DateTime.Today.Month, 1).AddMonths(1);
            ExpenseCategoryCombo.ItemsSource =
                OwnersUnionConstants.ExpenseCategories;
            ExpenseCategoryCombo.SelectedIndex = 0;
            ExpenseDatePicker.SelectedDate = DateTime.Today;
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

        /// <summary>
        /// نافذة كلاسيكية مضيفة للشاشة نفسها (فتح تنبيه
        /// الاستحقاق خارج Shell) — نفس المحتوى والخدمة، لا
        /// شاشة موازية تنحرف أرقامها.
        /// </summary>
        public static Window CreateWindow(int? associationId)
        {
            var content = new OwnersUnionContent();
            var window = new Window
            {
                Title = "اتحاد الملاك — إدارة مستمرة",
                Content = content,
                Width = 1180,
                Height = 820,
                FlowDirection = FlowDirection.RightToLeft,
                WindowStartupLocation =
                    WindowStartupLocation.CenterScreen
            };
            window.Loaded += async (_, _) =>
                await content.RefreshAsync(associationId);
            window.Closed += (_, _) => content.DisposeContent();
            return window;
        }

        public async Task RefreshAsync(int? preselectAssociationId = null)
        {
            try
            {
                _loading = true;
                int? keep = preselectAssociationId ?? AssociationId;
                var associations = await Service.ListAssociationsAsync();
                AssociationCombo.ItemsSource = associations;
                AssociationCombo.SelectedValue =
                    associations.Any(a => a.Id == keep)
                        ? keep
                        : associations.FirstOrDefault()?.Id;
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
                DueAlertsGrid.ItemsSource = null;
                UnitBalancesGrid.ItemsSource = null;
                FeePlansGrid.ItemsSource = null;
                ExpensesGrid.ItemsSource = null;
                SummaryText.Text =
                    "لا اتحاد بعد — احفظ اتحادًا جديدًا ثم أضف وحداته وخطط رسومه.";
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
            var summary = await Service.SummaryAsync(id);
            SummaryText.Text =
                $"وحدات: {summary.UnitsCount} (مشاركة في الرسوم " +
                $"{summary.ParticipatingUnitsCount}) | " +
                $"إجمالي المطالبات {summary.TotalCharged:#,##0.00} جنيه | " +
                $"المحصّل {summary.TotalCollected:#,##0.00} | " +
                $"المتبقي {summary.TotalRemaining:#,##0.00} | " +
                $"المتأخر {summary.TotalOverdue:#,##0.00} " +
                $"({summary.OverdueLinesCount} قسط وحدة) | " +
                $"مصروفات الاتحاد {summary.TotalExpenses:#,##0.00} | " +
                $"رصيد صندوق الاتحاد (محصّل − مصروفات) " +
                $"{summary.FundBalance:#,##0.00} جنيه";
            DueAlertsGrid.ItemsSource = await Service.DueAlertsAsync(id);
            UnitBalancesGrid.ItemsSource =
                await Service.UnitBalancesAsync(id);
            FeePlansGrid.ItemsSource =
                await Service.ListFeePlanViewsAsync(id);
            ExpensesGrid.ItemsSource = await Service.ListExpensesAsync(id);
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
                // اتحاد مختار + اسم مطابق = تعديله؛ اسم جديد = اتحاد جديد
                var associations = await Service.ListAssociationsAsync();
                var existing = associations.FirstOrDefault(a =>
                    a.Id == AssociationId
                    && string.Equals(a.Name, AssociationNameBox.Text.Trim(),
                        StringComparison.OrdinalIgnoreCase));
                Require(existing == null
                    ? AppPermission.Create
                    : AppPermission.Edit);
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
                Require(_editingUnitId == null
                    ? AppPermission.Create
                    : AppPermission.Edit);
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
                int? keepCharge = ChargeCombo.SelectedValue as int?;
                await LoadAssociationDataAsync();
                ChargeCombo.SelectedValue = keepCharge;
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


        private void FeePlansGrid_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (FeePlansGrid.SelectedItem is not OwnersFeePlanView plan)
                return;
            _editingPlanId = plan.Id;
            PlanTitleBox.Text = plan.Title;
            PlanAmountBox.Text = plan.AmountPerPeriod.ToString(
                "0.00", CultureInfo.InvariantCulture);
            PlanFrequencyCombo.SelectedItem = plan.Frequency;
            PlanBasisCombo.SelectedItem = plan.Basis;
            PlanFirstDuePicker.SelectedDate = plan.FirstDueDate;
            PlanActiveCheck.IsChecked = plan.IsActive;
        }

        private void NewFeePlan_Click(object sender, RoutedEventArgs e)
        {
            _editingPlanId = null;
            FeePlansGrid.SelectedItem = null;
            PlanTitleBox.Text = PlanAmountBox.Text = "";
            PlanFrequencyCombo.SelectedItem =
                OwnersUnionConstants.FrequencyMonthly;
            PlanBasisCombo.SelectedItem =
                AssociationBasisCombo.SelectedItem
                ?? OwnersUnionConstants.BasisAreaCoefficient;
            PlanFirstDuePicker.SelectedDate =
                new DateTime(DateTime.Today.Year,
                    DateTime.Today.Month, 1).AddMonths(1);
            PlanActiveCheck.IsChecked = true;
        }

        private async void SaveFeePlan_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Require(_editingPlanId == null
                    ? AppPermission.Create
                    : AppPermission.Edit);
                if (AssociationId is not int associationId)
                    throw new OwnersUnionException(
                        "احفظ/اختر اتحادًا أولًا ثم أضف خطط رسومه.");
                if (PlanFirstDuePicker.SelectedDate is not DateTime first)
                    throw new OwnersUnionException(
                        "أول استحقاق لخطة الرسوم مطلوب.");
                await Service.SaveFeePlanAsync(new OwnersFeePlan
                {
                    Id = _editingPlanId ?? 0,
                    AssociationId = associationId,
                    Title = PlanTitleBox.Text,
                    AmountPerPeriod = ParseDecimal(
                        PlanAmountBox.Text, "مبلغ رسوم الفترة"),
                    Basis = PlanBasisCombo.SelectedItem as string
                        ?? OwnersUnionConstants.BasisAreaCoefficient,
                    Frequency = PlanFrequencyCombo.SelectedItem as string
                        ?? OwnersUnionConstants.FrequencyMonthly,
                    FirstDueDate = first,
                    IsActive = PlanActiveCheck.IsChecked == true
                });
                await LoadAssociationDataAsync();
            }
            catch (Exception ex) { ShowError("حفظ خطة الرسوم", ex); }
        }

        private async void GeneratePlan_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Create);
                if (FeePlansGrid.SelectedItem
                    is not OwnersFeePlanView plan)
                    throw new OwnersUnionException(
                        "اختر خطة رسوم من الجدول لإصدار مستحقها.");
                var result = await Service.GenerateDueChargesAsync(
                    plan.Id);
                await LoadAssociationDataAsync();
                MessageBox.Show(
                    result.CreatedCharges.Count == 0
                        ? $"لا فترات مستحقة الآن لخطة «{plan.Title}»؛ " +
                          $"الاستحقاق التالي {result.NextDueDate:yyyy-MM-dd}."
                        : $"أُصدرت {result.CreatedCharges.Count} مطالبة " +
                          $"من خطة «{plan.Title}» موزعة على الوحدات " +
                          $"المشاركة؛ الاستحقاق التالي " +
                          $"{result.NextDueDate:yyyy-MM-dd}." +
                          (result.HasMoreDue
                              ? " ما زالت فترات مستحقة بعد سقف الضغطة " +
                                "الواحدة — راجع ما أُصدر ثم أعد الإصدار."
                              : ""),
                    "إصدار مستحق خطة الرسوم",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError("إصدار مستحق الخطة", ex); }
        }

        private async void GenerateAll_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Create);
                if (AssociationId is not int associationId)
                    throw new OwnersUnionException("اختر اتحادًا أولًا.");
                var result = await Service
                    .GenerateAllDueChargesAsync(associationId);
                await LoadAssociationDataAsync();
                string message =
                    $"أُصدرت {result.CreatedCount} مطالبة مستحقة " +
                    "من خطط الاتحاد النشطة موزعة على الوحدات المشاركة.";
                if (result.Errors.Count > 0)
                    message += "\nتعذّر توليد:\n" +
                               string.Join("\n", result.Errors);
                MessageBox.Show(message, "إصدار كل المستحق",
                    MessageBoxButton.OK,
                    result.Errors.Count > 0
                        ? MessageBoxImage.Warning
                        : MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError("إصدار كل المستحق", ex); }
        }

        private async void RecordExpense_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Create);
                if (AssociationId is not int associationId)
                    throw new OwnersUnionException("اختر اتحادًا أولًا.");
                if (ExpenseDatePicker.SelectedDate is not DateTime date)
                    throw new OwnersUnionException(
                        "تاريخ صرف المصروف مطلوب.");
                await Service.RecordExpenseAsync(
                    associationId,
                    ExpenseCategoryCombo.Text,
                    ExpenseTitleBox.Text,
                    ParseDecimal(ExpenseAmountBox.Text, "مبلغ المصروف"),
                    date, NullIfBlank(ExpenseMethodBox.Text),
                    NullIfBlank(ExpenseReferenceBox.Text), null);
                ExpenseTitleBox.Text = ExpenseAmountBox.Text = "";
                ExpenseReferenceBox.Text = "";
                await LoadAssociationDataAsync();
            }
            catch (Exception ex) { ShowError("تسجيل مصروف الاتحاد", ex); }
        }

        private async void CancelExpense_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Delete);
                if (ExpensesGrid.SelectedItem is not OwnersExpense expense)
                    throw new OwnersUnionException(
                        "اختر مصروفًا من الجدول لإلغائه.");
                string reason = Microsoft.VisualBasic.Interaction.InputBox(
                    "سبب إلغاء المصروف (يُحفظ معه ويبقى ظاهرًا):",
                    "إلغاء مصروف اتحاد", "");
                if (string.IsNullOrWhiteSpace(reason)) return;
                await Service.CancelExpenseAsync(expense.Id, reason);
                await LoadAssociationDataAsync();
            }
            catch (Exception ex) { ShowError("إلغاء مصروف الاتحاد", ex); }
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
