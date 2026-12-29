using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Views.Ui;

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
        private bool _refreshing;
        private int? _pendingPreselectId;
        private bool _hasPendingRefresh;
        // هل لمس المستخدم اختيار المشاركة بنفسه في نموذج
        // الوحدة الحالي؟ إن لمسه فهو اختيار صريح لا يغيّره
        // تبديل الحالة؛ وإن لم يلمسه فالافتراضي بحسب الحالة
        // (المتاحة للبيع لا تشارك) لوحدة جديدة فقط.
        private bool _unitParticipationTouched;

        public OwnersUnionContent()
        {
            InitializeComponent();
            // كشف الوحدة المفصّل: معطّل من أول عرض لمن لا
            // يملك صلاحيته (وعضو المجلس يعطّله ApplyBoardReadOnly).
            PrintUnitStatementButton.IsEnabled =
                PermissionService.CanCurrentUser(AppPermission.Print);
            ExportUnitStatementButton.IsEnabled =
                PermissionService.CanCurrentUser(AppPermission.Export);
            AssociationBasisCombo.ItemsSource = OwnersUnionConstants.Bases;
            AssociationBasisCombo.SelectedIndex = 0;
            ChargeBasisCombo.ItemsSource = OwnersUnionConstants.Bases;
            ChargeBasisCombo.SelectedIndex = 0;
            UnitStatusCombo.ItemsSource = OwnersUnionConstants.UnitStatuses;
            UnitStatusCombo.SelectedItem = OwnersUnionConstants.UnitOwned;
            UpdateUnitStatusLabels();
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
            Loaded += async (_, _) =>
            {
                // الشجرة البصرية تكتمل عند التحميل.
                ApplyBoardReadOnly();
                await RefreshAsync(PreselectAssociationId);
            };
        }

        /// <summary>
        /// اتحاد يُفتح عليه عند أول تحميل (منتقي الشاشة
        /// الموحدة المشترك/رابط عميق) — نقطة 11.
        /// </summary>
        public int? PreselectAssociationId { get; set; }

        /// <summary>الاتحاد المختار حاليًا في هذه الشاشة.</summary>
        public int? SelectedAssociationId => AssociationId;

        /// <summary>اسم الاتحاد المختار (لتقارير القسم).</summary>
        public string? SelectedAssociationName =>
            (AssociationCombo.SelectedItem as OwnersAssociation)?.Name;

        /// <summary>
        /// يُرفع بعد حفظ اتحاد (إنشاء/تعديل) حتى يعيد منتقي
        /// الشاشة الموحدة المشترك تحميل قائمته بنفس الاختيار.
        /// </summary>
        public event EventHandler? AssociationsChanged;

        /// <summary>
        /// وضع المنتقي المشترك: إخفاء منتقي هذه الشاشة
        /// الداخلي لأن الحاوية الموحدة تعرض منتقيًا واحدًا
        /// يغذّي الطبقتين؛ حقول إنشاء/تعديل الاتحاد تبقى هنا.
        /// </summary>
        public void SetSharedSelectorMode(bool shared) =>
            AssociationPickerPanel.Visibility = shared
                ? Visibility.Collapsed
                : Visibility.Visible;

        /// <summary>
        /// مهمة 60 (إكمال): عضو المجلس في الشاشة القائمة
        /// عرض اتحاده المرتبط فقط — مدخلات الكتابة
        /// والطباعة معطلة من أول عرض، لا أزرار تظهر ثم
        /// تُرفض. يبقى اختيار الاتحاد/المطالبة وبناء
        /// البيان للعرض، والخدمة تفرض النطاق أصلًا.
        /// </summary>
        private void ApplyBoardReadOnly()
        {
            if (!OwnersBoardAccess.IsBoardMember) return;
            foreach (var control in Descendants(this))
            {
                switch (control)
                {
                    case Button button
                        when button.Content as string
                            != "بناء البيان":
                        button.IsEnabled = false;
                        break;
                    case TextBox:
                    case CheckBox:
                        ((Control)control).IsEnabled = false;
                        break;
                    case DatePicker picker
                        when picker != StatementFromPicker
                            && picker != StatementToPicker:
                        picker.IsEnabled = false;
                        break;
                    case ComboBox combo
                        when combo != AssociationCombo
                            && combo != ChargeCombo:
                        combo.IsEnabled = false;
                        break;
                }
            }
        }

        private static System.Collections.Generic
            .IEnumerable<DependencyObject> Descendants(
                DependencyObject root)
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var nested in Descendants(child))
                    yield return nested;
            }
        }

        private OwnersUnionService Service =>
            _service ??= new OwnersUnionService(
                _context ??= AppDbContextFactory.Default.CreateDbContext());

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
         public async Task RefreshAsync(int? preselectAssociationId = null)
        {
            // مراجعة أول مستخدم 2026-12-29: الشاشة الموحدة
            // وLoaded هذه الطبقة يطلبان التحميل معًا عند
            // الفتح؛ بلا حارس يجري تحميلان متزامنان على
            // نفس السياق والجداول. الثاني ينتظر ويُعاد
            // باختياره، فلا يضيع تغيير اتحاد أثناء التحميل.
            if (_refreshing)
            {
                _pendingPreselectId = preselectAssociationId;
                _hasPendingRefresh = true;
                return;
            }
            _refreshing = true;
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
            finally
            {
                _refreshing = false;
                if (_hasPendingRefresh)
                {
                    _hasPendingRefresh = false;
                    await RefreshAsync(_pendingPreselectId);
                }
            }
        }

        /// <summary>
        /// إيصال المستخدم لنموذج إنشاء/تعديل الاتحاد نفسه
        /// (زر الشاشة الموحدة كان يبدّل التبويب فقط فيبحث
        /// أول مستخدم عن الحقل بنفسه).
        /// </summary>
        public void FocusAssociationForm()
        {
            AssociationNameBox.BringIntoView();
            AssociationNameBox.Focus();
            AssociationNameBox.SelectAll();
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

        private void AssociationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => SafeWindowOps.Observe(AssociationCombo_SelectionChangedAsync(sender, e), nameof(AssociationCombo_SelectionChanged));

        private async Task AssociationCombo_SelectionChangedAsync(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            try { await LoadAssociationDataAsync(); }
            catch (Exception ex) { ShowError("تحميل الاتحاد", ex); }
        }

        private void SaveAssociation_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(SaveAssociation_ClickAsync(sender, e), nameof(SaveAssociation_Click));

        private async Task SaveAssociation_ClickAsync(object sender, RoutedEventArgs e)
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
                AssociationsChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex) { ShowError("حفظ الاتحاد", ex); }
        }

        /// <summary>
        /// عنوانا خانتي الاسم والسعر بحسب حالة الوحدة من قاعدة
        /// الحالة نفسها التي تتحقق بها الخدمة: متاحة بلا اسم
        /// وسعر عرض اختياري، محجوزة بحاجز وسعر متفق اختياري،
        /// مباعة بمشترٍ وسعر بيع، ملك قائم بمالك وبلا سعر.
        /// </summary>
        private void UpdateUnitStatusLabels()
        {
            var rule = OwnersUnionLogic.RuleForUnitStatus(
                UnitStatusCombo.SelectedItem as string
                ?? OwnersUnionConstants.UnitOwned);
            UnitOwnerLabel.Text = rule.NameLabel;
            UnitSalePriceLabel.Text = rule.PriceLabel;
        }

        private void UnitStatusCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            UpdateUnitStatusLabels();
            // افتراضي المشاركة بحسب الحالة لوحدة جديدة لم
            // يختر مستخدمها بعد (المتاحة لا تشارك). وحدة قائمة
            // تُعدَّل أو اختيار لمسه المستخدم: لا يُقلب أبدًا
            // بتبديل الحالة — المشاركة اختيار صريح.
            if (_editingUnitId == null && !_unitParticipationTouched)
            {
                var rule = OwnersUnionLogic.RuleForUnitStatus(
                    UnitStatusCombo.SelectedItem as string
                    ?? OwnersUnionConstants.UnitOwned);
                UnitParticipatesCheck.IsChecked =
                    rule.DefaultParticipatesInCharges;
            }
        }

        private void UnitParticipatesCheck_Click(
            object sender, RoutedEventArgs e) =>
            _unitParticipationTouched = true;

        private void UnitsGrid_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (UnitsGrid.SelectedItem is not OwnersUnit unit) return;
            _editingUnitId = unit.Id;
            _unitParticipationTouched = false;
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
            _unitParticipationTouched = false;
            UnitsGrid.SelectedItem = null;
            UnitCodeBox.Text = UnitFloorBox.Text = UnitAreaBox.Text = "";
            UnitCoefficientBox.Text = "1";
            UnitOwnerBox.Text = UnitPhoneBox.Text = UnitSalePriceBox.Text = "";
            // ملك قائم افتراضيًا ومشاركته مفعّلة؛ إن بدّل
            // المستخدم الحالة لمتاحة للبيع قبل لمس اختيار
            // المشاركة صار الافتراضي عدم المشاركة.
            UnitStatusCombo.SelectedItem = OwnersUnionConstants.UnitOwned;
            UpdateUnitStatusLabels();
            UnitParticipatesCheck.IsChecked =
                OwnersUnionLogic.RuleForUnitStatus(
                    OwnersUnionConstants.UnitOwned)
                    .DefaultParticipatesInCharges;
        }

        private void SaveUnit_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(SaveUnit_ClickAsync(sender, e), nameof(SaveUnit_Click));

        private async Task SaveUnit_ClickAsync(object sender, RoutedEventArgs e)
        {
            try
            {
                Require(_editingUnitId == null
                    ? AppPermission.Create
                    : AppPermission.Edit);
                if (AssociationId is not int associationId)
                    throw new OwnersUnionException(
                        "احفظ/اختر اتحادًا أولًا ثم أضف وحداته.");
                string status = UnitStatusCombo.SelectedItem as string
                    ?? OwnersUnionConstants.UnitOwned;
                // اتساق الاسم/السعر مع الحالة تفرضه الخدمة
                // برسائلها العربية؛ الشاشة تمرّر ما كُتب كما هو
                // واختيار المشاركة الصريح كما اختاره المستخدم.
                var savedUnit = await Service.SaveUnitAsync(new OwnersUnit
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
                        : ParseDecimal(UnitSalePriceBox.Text,
                            OwnersUnionLogic.RuleForUnitStatus(status)
                                .PriceLabel.Replace(" *", "")),
                    Status = status,
                    ParticipatesInCharges =
                        UnitParticipatesCheck.IsChecked == true
                });
                // صارت وحدة قائمة في النموذج: تبديل حالتها بعد
                // الآن لا يقلب مشاركتها المحفوظة.
                _editingUnitId = savedUnit.Id;
                _unitParticipationTouched = false;
                await LoadAssociationDataAsync();
            }
            catch (Exception ex) { ShowError("حفظ الوحدة", ex); }
        }

        private void DeleteUnit_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(DeleteUnit_ClickAsync(sender, e), nameof(DeleteUnit_Click));

        private async Task DeleteUnit_ClickAsync(object sender, RoutedEventArgs e)
        {
            try
            {
                Require(AppPermission.Delete);
                if (_editingUnitId is not int unitId)
                    throw new OwnersUnionException("اختر وحدة لحذفها أولًا.");
                if (AppDialogs.Show(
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

        private void IssueCharge_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(IssueCharge_ClickAsync(sender, e), nameof(IssueCharge_Click));

        private async Task IssueCharge_ClickAsync(object sender, RoutedEventArgs e)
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

        private void ChargeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => SafeWindowOps.Observe(ChargeCombo_SelectionChangedAsync(sender, e), nameof(ChargeCombo_SelectionChanged));

        private async Task ChargeCombo_SelectionChangedAsync(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            try { await LoadLinesAsync(); }
            catch (Exception ex) { ShowError("تحميل أسطر المطالبة", ex); }
        }

        private void RecordPayment_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(RecordPayment_ClickAsync(sender, e), nameof(RecordPayment_Click));

        private async Task RecordPayment_ClickAsync(object sender, RoutedEventArgs e)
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

        private void CancelCharge_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(CancelCharge_ClickAsync(sender, e), nameof(CancelCharge_Click));

        private async Task CancelCharge_ClickAsync(object sender, RoutedEventArgs e)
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

        private void SaveFeePlan_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(SaveFeePlan_ClickAsync(sender, e), nameof(SaveFeePlan_Click));

        private async Task SaveFeePlan_ClickAsync(object sender, RoutedEventArgs e)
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

        private void GeneratePlan_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(GeneratePlan_ClickAsync(sender, e), nameof(GeneratePlan_Click));

        private async Task GeneratePlan_ClickAsync(object sender, RoutedEventArgs e)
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
                AppDialogs.Show(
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

        private void GenerateAll_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(GenerateAll_ClickAsync(sender, e), nameof(GenerateAll_Click));

        private async Task GenerateAll_ClickAsync(object sender, RoutedEventArgs e)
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
                AppDialogs.Show(message, "إصدار كل المستحق",
                    MessageBoxButton.OK,
                    result.Errors.Count > 0
                        ? MessageBoxImage.Warning
                        : MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError("إصدار كل المستحق", ex); }
        }

        private void RecordExpense_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(RecordExpense_ClickAsync(sender, e), nameof(RecordExpense_Click));

        private async Task RecordExpense_ClickAsync(object sender, RoutedEventArgs e)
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

        private void CancelExpense_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(CancelExpense_ClickAsync(sender, e), nameof(CancelExpense_Click));

        private async Task CancelExpense_ClickAsync(object sender, RoutedEventArgs e)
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

        // كشف وحدة مفصّل للوحدة المحددة في جدول المواقف،
        // من جداول الاتحاد القائمة عبر محرك الطباعة الموحد.
        private async Task<ReportDocument?> SelectedUnitStatementDocumentAsync()
        {
            if (AssociationId is not int associationId)
                throw new OwnersUnionException("اختر اتحادًا أولًا.");
            if (UnitBalancesGrid.SelectedItem is not OwnersUnitBalance balance)
                throw new OwnersUnionException(
                    "اختر وحدة من جدول «موقف كل وحدة» لكشفها.");
            var statement = await Service.UnitStatementAsync(
                associationId, balance.UnitId);
            return OwnersSingleReportOutput.UnitStatementDocument(statement);
        }

        private void PrintUnitStatement_Click(object sender, RoutedEventArgs e) =>
            SafeWindowOps.Observe(PrintUnitStatement_ClickAsync(), nameof(PrintUnitStatement_Click));

        private async Task PrintUnitStatement_ClickAsync()
        {
            try
            {
                if (await SelectedUnitStatementDocumentAsync()
                        is not ReportDocument document)
                    return;
                var result = await OwnersSingleReportOutput.PrintAsync(
                    document, "كشف وحدة اتحاد ملاك",
                    document.Header.EntityCode);
                if (!result.Success)
                    throw new OwnersUnionException(
                        result.ErrorMessage ?? "تعذرت طباعة الكشف.");
            }
            catch (Exception ex) { ShowError("طباعة كشف الوحدة", ex); }
        }

        private void ExportUnitStatement_Click(object sender, RoutedEventArgs e) =>
            SafeWindowOps.Observe(ExportUnitStatement_ClickAsync(), nameof(ExportUnitStatement_Click));

        private async Task ExportUnitStatement_ClickAsync()
        {
            try
            {
                if (await SelectedUnitStatementDocumentAsync()
                        is not ReportDocument document)
                    return;
                var result = await OwnersSingleReportOutput.ExportAsync(
                    document, "كشف وحدة اتحاد ملاك",
                    Window.GetWindow(this), document.Header.EntityCode);
                if (!result.Success)
                    throw new OwnersUnionException(
                        result.ErrorMessage ?? "تعذر تصدير الكشف.");
            }
            catch (Exception ex) { ShowError("تصدير كشف الوحدة", ex); }
        }

        private void BuildStatement_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(BuildStatement_ClickAsync(sender, e), nameof(BuildStatement_Click));

        private async Task BuildStatement_ClickAsync(object sender, RoutedEventArgs e)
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
                // طباعة مباشرة تُسجَّل في سجل تدقيق التصدير
                // والطباعة ككل طباعة في البرنامج (نجاح/إلغاء/
                // فشل)؛ فشل التسجيل لا يعطّل الطباعة.
                var audit = new ExportAuditContext(
                    ExportAuditAction.Print, "بيان اتحاد الملاك",
                    "بيان اتحاد الملاك",
                    entityCode: AssociationId?.ToString(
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
                        "بيان اتحاد الملاك");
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
            AppDialogs.Show(ex.InnerException?.Message ?? ex.Message,
                action, MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
