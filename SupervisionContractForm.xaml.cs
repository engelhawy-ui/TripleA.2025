using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew
{
    public partial class SupervisionContractForm : Window,
        IUnsavedChangesSource, IKeyboardShortcutHost
    {
        // حارس التغييرات غير المحفوظة (بند 8): يُسلَّح بعد التحميل فقط
        private readonly DirtyTracker _dirty = new();
        public bool HasUnsavedChanges => _dirty.IsDirty;
        public string UnsavedChangesTitle => "عقد الإشراف";
        public async System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync()
        {
            bool saved = await SaveContractAsync();
            if (saved) TrySetDialogResultTrue();
            return saved;
        }
        public void DiscardUnsavedChanges() => _dirty.Disarm();

        // اختصارات لوحة المفاتيح (بند 10)
        public bool EnterSavesForm => true;
        public bool TrySaveShortcut() { SaveButton_Click(this, new RoutedEventArgs()); return true; }
        public bool TryCancelShortcut() { Close(); return true; }

        private void TrySetDialogResultTrue()
        {
            try { DialogResult = true; } catch { /* ليست حوارًا مفتوحًا بـ ShowDialog */ }
        }

        private readonly AppDbContext _context;
        private ProfessionalSupervisionContract? _editingContract;
        // حارس حفظ مزدوج: نقر مزدوج أو Enter متكرر أثناء حفظ
        // جارٍ لا ينشئ عقدًا ثانيًا؛ الحارس داخل مسار الحفظ نفسه
        // فيغطي الزر وEnter وCtrl+S وحارس التغييرات غير المحفوظة.
        private bool _isSaving;
        // قيم نوع الأتعاب الآخر محفوظة عند التبديل فلا تُمسح
        private readonly SupervisionFeesTypeStash _feesStash = new();
        private string? _currentFeesType;

        /// <summary>صف بند أتعاب في شبكة الشاشة قبل الحفظ.</summary>
        public sealed class FeeItemRow
        {
            public int? Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public SupervisionFeeItemKind Kind { get; set; } = SupervisionFeeItemKind.Custom;
            public decimal Percentage { get; set; }
            public bool IsActive { get; set; } = true;
        }

        private readonly ObservableCollection<FeeItemRow> _feeItemRows = new();

        // تعبئة ذاتية (بند 13): لقطة قابلة للتعديل، لا طغيان على يدوي/قائم
        private readonly ContractAutoFillTracker _autoFill = new();
        private bool _suppressAutoFill = true;
        private Dictionary<string, TextBox> _autoFillFields = new();

        private void BuildAutoFillFieldMap()
        {
            _autoFillFields = new Dictionary<string, TextBox>
            {
                [ContractAutoFillLogic.ClientAddressKey] = ClientAddressTextBox,
                [ContractAutoFillLogic.PlotNumberKey] = PlotNumberTextBox,
                [ContractAutoFillLogic.PlotAreaKey] = PlotAreaTextBox,
                [ContractAutoFillLogic.PlotLocationKey] = PlotLocationTextBox,
                [ContractAutoFillLogic.PlotDistrictKey] = PlotDistrictTextBox,
                [ContractAutoFillLogic.PlotNeighborhoodKey] = PlotNeighborhoodTextBox,
                [ContractAutoFillLogic.BuildingModelKey] = BuildingModelTextBox,
                [ContractAutoFillLogic.OfficeNameKey] = OfficeNameTextBox,
                [ContractAutoFillLogic.OfficeAddressKey] = OfficeAddressTextBox,
                [ContractAutoFillLogic.OfficePhoneKey] = OfficePhoneTextBox,
                [ContractAutoFillLogic.EngineerPhoneKey] = EngineerPhoneTextBox,
                [ContractAutoFillLogic.EngineerTaxIdKey] = EngineerTaxIdTextBox,
                [ContractAutoFillLogic.EngineerLicenseNumberKey] = EngineerLicenseNumberTextBox,
            };
        }

        // يُستدعى بعد التحميل/فتح العقد القائم: بذر حماية القائم ثم تفعيل الاختيار
        private void SetupAutoFill(bool existingContract)
        {
            if (existingContract)
            {
                _autoFill.SeedExisting(_autoFillFields.Select(
                    pair => new KeyValuePair<string, string?>(pair.Key, pair.Value.Text)));
            }
            ClientComboBox.SelectionChanged += ClientComboBox_SelectionChanged;
            EngineerComboBox.SelectionChanged += EngineerComboBox_SelectionChanged;
            _suppressAutoFill = false;
        }

        private void ClientComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressAutoFill) return;
            if (ClientComboBox.SelectedItem is Client client)
                ApplyAutoFills(ContractAutoFillLogic.ClientFills(client),
                    ClientAutoFillNoticeText, "العميل", force: false);
            else
                // إلغاء الاختيار يمسح ما عبّأه النظام وحده؛
                // المعدّل يدويًا/القائم يبقى
                ApplyAutoFills(ContractAutoFillLogic.EmptyClientFills(),
                    ClientAutoFillNoticeText, "العميل", force: false, clearing: true);
        }

        private void EngineerComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressAutoFill) return;
            if (EngineerComboBox.SelectedItem is Engineer engineer)
                ApplyAutoFills(ContractAutoFillLogic.EngineerFills(engineer, false),
                    EngineerAutoFillNoticeText, "المهندس", force: false);
            else
                ApplyAutoFills(ContractAutoFillLogic.EmptyEngineerFills(false),
                    EngineerAutoFillNoticeText, "المهندس", force: false, clearing: true);
        }

        /// <summary>
        /// كتابة نتائج التعبئة في الحقول وتنبيه واحد بلا إدخال زائد:
        /// ما عُبئ، أو ما احتُفظ به لأنه يدوي/من العقد القائم.
        /// التحديث الصريح (force) يطلب تأكيدًا واحدًا قبل أي طغيان.
        /// </summary>
        private void ApplyAutoFills(IReadOnlyList<ContractFieldFill> fills,
            TextBlock notice, string sourceLabel, bool force, bool clearing = false)
        {
            var applicable = fills.Where(f => _autoFillFields.ContainsKey(f.Key)).ToList();
            if (force)
            {
                var overwrites = applicable
                    .Where(f => _autoFill.WouldOverwrite(f, _autoFillFields[f.Key].Text))
                    .Select(f => f.Label).ToList();
                if (overwrites.Count > 0 && !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"سيُستبدل ما عدّلته يدويًا أو ما في العقد القائم في: {string.Join("، ", overwrites)}\n" + $"ببيانات {sourceLabel} الحالية. متابعة؟", "تحديث من " + sourceLabel, yesText: "نعم، استبدل"))
                    return;
            }

            var results = force
                ? _autoFill.ForceApplyAll(applicable, key => _autoFillFields[key].Text)
                : _autoFill.ApplyAll(applicable, key => _autoFillFields[key].Text);
            foreach (var result in results)
            {
                var box = _autoFillFields[result.Key];
                if (box.Text != result.NewValue)
                    box.Text = result.NewValue;
            }

            var kept = results
                .Where(r => r.Outcome == ContractFillOutcome.KeptManualOrExisting)
                .Select(r => r.Label).ToList();
            bool changed = results.Any(r =>
                r.Outcome is ContractFillOutcome.Filled or ContractFillOutcome.Cleared);
            if (kept.Count > 0)
            {
                notice.Text = clearing
                    ? $"مُسحت البيانات المعبأة تلقائيًا من {sourceLabel} بعد إلغاء الاختيار، " +
                      $"واحتُفظ بقيم معدّلة يدويًا أو من العقد القائم: {string.Join("، ", kept)}."
                    : $"احتُفظ بقيم معدّلة يدويًا أو من العقد القائم: {string.Join("، ", kept)} — " +
                      $"زر «تحديث من {sourceLabel}» يستبدلها بعد تأكيدك.";
                notice.Visibility = Visibility.Visible;
            }
            else if (changed)
            {
                notice.Text = clearing
                    ? $"مُسحت البيانات المعبأة تلقائيًا من {sourceLabel} بعد إلغاء الاختيار."
                    : $"عُبّئت البيانات تلقائيًا من {sourceLabel} — يمكنك تعديلها، " +
                      "ولن تُستبدل تعديلاتك عند تغيير الاختيار.";
                notice.Visibility = Visibility.Visible;
            }
            else
            {
                notice.Visibility = Visibility.Collapsed;
            }
        }

        public SupervisionContractForm()
            : this(null)
        {
        }

        public SupervisionContractForm(int? contractId)
        {
            InitializeComponent();
            BuildAutoFillFieldMap();
            _context = DbContextManager.GetSharedContext();
            InitializeData();

            if (contractId.HasValue)
            {
                LoadContractForEditing(contractId.Value);
            }
            SetupAutoFill(existingContract: contractId.HasValue);

            this.Closed += SupervisionContractForm_Closing;

            Loaded += (_, _) => HideShellChromeIfHosted();
            // التسليح بعد اكتمال التحميل/التعبئة حتى لا يظهر الحوار بلا تغيير
            DirtyTracking.Attach(this, _dirty);
            UnsavedChangesGuard.Register(this, this);
            _dirty.Arm();
        }

        private void SupervisionContractForm_Closing(object? sender, System.EventArgs e) // Closed: بعد الإغلاق الفعلي لا قبله
        {
            DbContextManager.DisposeSharedContext();
        }

        private void InitializeData()
        {
            try
            {
                var clients = _context.Clients.OrderBy(c => c.OwnerName).ToList();
                ClientComboBox.ItemsSource = clients;

                var engineers = _context.Engineers.OrderBy(e => e.Name).ToList();
                EngineerComboBox.ItemsSource = engineers;

                ContractDatePicker.SelectedDate = DateTime.Today;
                ContractNumberTextBox.Text = GenerateContractNumber();

                // افتراضيات المكتب من الإعدادات الموحدة (عقد جديد؛
                // فتح عقد قائم يكتب فوقها بلقطته في LoadContractForEditing)
                foreach (var fill in ContractAutoFillLogic.OfficeFills(
                             SettingsManager.CurrentSettings))
                {
                    if (_autoFillFields.TryGetValue(fill.Key, out var box))
                    {
                        box.Text = fill.Value;
                        _autoFill.NoteAutoFilled(fill.Key, fill.Value);
                    }
                }

            // Load default obligations for new contracts
            EngineerObligationsTextBox.Text = @"يلتزم المهندس بما يلي:
- متابعة الأعمال محل الإشراف ومراجعة تنفيذها طبقًا للرسومات والمواصفات المتفق عليها.
- إبداء الملاحظات الفنية اللازمة أثناء مراحل التنفيذ.
- متابعة جودة التنفيذ في حدود الأعمال المشمولة بالعقد.
- تنبيه المالك إلى أي مخالفات أو أخطاء تنفيذية جوهرية يتم ملاحظتها أثناء الزيارات.
- متابعة الأعمال أثناء الزيارات المتفق عليها، دون أن يُعد ذلك إشرافًا مستمرًا أو تواجدًا دائمًا بموقع العمل.";

            OwnerObligationsTextBox.Text = @"يلتزم المالك بما يلي:
- توفير الرسومات والمستندات اللازمة للتنفيذ.
- الالتزام بتوفير العمالة والمقاولين والخامات اللازمة لتنفيذ الأعمال.
- إخطار المهندس بمواعيد الأعمال التي تحتاج إلى مراجعة أو معاينة.
- عدم تنفيذ أي أعمال مخالفة للرسومات أو التعليمات الفنية التي تم إبلاغه بها.
- سداد أتعاب المهندس في المواعيد المتفق عليها.";
                // بندان افتراضيان لعقد جديد؛ النسبة صفر = تأخذ العامة عند الحفظ
                _feeItemRows.Add(new FeeItemRow { Name = "تشطيب", Kind = SupervisionFeeItemKind.Finishing });
                _feeItemRows.Add(new FeeItemRow { Name = "فرش ومشتريات", Kind = SupervisionFeeItemKind.Furnishing });
                FeeItemsGrid.ItemsSource = _feeItemRows;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LoadContractForEditing(int contractId)
        {
            _editingContract = _context.ProfessionalSupervisionContracts
                .Include(c => c.Client)
                .Include(c => c.Engineer)
                .FirstOrDefault(c => c.ID == contractId);

            if (_editingContract == null)
            {
                MessageBox.Show("تعذر العثور على عقد الإشراف المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ContractNumberTextBox.Text = _editingContract.ContractNumber;
            ContractDatePicker.SelectedDate = _editingContract.ContractDate;
            ClientComboBox.SelectedValue = _editingContract.ClientId;
            EngineerComboBox.SelectedValue = _editingContract.EngineerId;

            OfficeNameTextBox.Text = _editingContract.OfficeName;
            OfficeAddressTextBox.Text = _editingContract.OfficeAddress;
            OfficePhoneTextBox.Text = _editingContract.OfficePhone;
            EngineerPhoneTextBox.Text = _editingContract.EngineerPhone;
            EngineerTaxIdTextBox.Text = _editingContract.EngineerTaxId;
            EngineerLicenseNumberTextBox.Text = _editingContract.EngineerLicenseNumber;

            // كتلة بيانات العميل للعرض (غير محفوظة في العقد) — تُبذر محمية بعدها
            ClientAddressTextBox.Text = _editingContract.Client != null
                ? ContractAutoFillLogic.ClientAddressBlock(_editingContract.Client)
                : "";

            PlotNumberTextBox.Text = _editingContract.PlotNumber;
            PlotAreaTextBox.Text = _editingContract.PlotArea;
            PlotLocationTextBox.Text = _editingContract.PlotLocation;
            PlotDistrictTextBox.Text = _editingContract.PlotDistrict;
            PlotNeighborhoodTextBox.Text = _editingContract.PlotNeighborhood;
            BuildingLicenseNumberTextBox.Text = _editingContract.BuildingLicenseNumber;
            BuildingModelTextBox.Text = _editingContract.BuildingModel;
            ProjectNameTextBox.Text = _editingContract.ProjectName;
            ScopeConcreteWorksCheckBox.IsChecked = _editingContract.ScopeConcreteWorks;
            ScopeMasonryWorksCheckBox.IsChecked = _editingContract.ScopeMasonryWorks;
            ScopePlasterWorksCheckBox.IsChecked = _editingContract.ScopePlasterWorks;
            ScopeInsulationWorksCheckBox.IsChecked = _editingContract.ScopeInsulationWorks;
            ScopeFlooringWorksCheckBox.IsChecked = _editingContract.ScopeFlooringWorks;
            ScopePaintingWorksCheckBox.IsChecked = _editingContract.ScopePaintingWorks;
            ScopeFinishingWorksCheckBox.IsChecked = _editingContract.ScopeFinishingWorks;
            ScopePlumbingWorksCheckBox.IsChecked = _editingContract.ScopePlumbingWorks;
            ScopeElectricalWorksCheckBox.IsChecked = _editingContract.ScopeElectricalWorks;
            ScopeOtherWorkTextBox.Text = _editingContract.ScopeOtherWork;

            EngineerObligationsTextBox.Text = _editingContract.EngineerObligations;
            OwnerObligationsTextBox.Text = _editingContract.OwnerObligations;
            NotesTextBox.Text = _editingContract.Notes;
            PaymentMethodComboBox.Text = _editingContract.PaymentMethod;
            PaymentScheduleTextBox.Text = _editingContract.PaymentSchedule;
            ContractDurationTextBox.Text = _editingContract.ContractDuration;

            // [W3] ContractEndDate نص حر قديم قد لا يكون تاريخًا صالحًا — TryParse بدل Parse حتى لا تنهار شاشة التعديل
            ContractEndDateDatePicker.SelectedDate = _editingContract.EndDate
                ?? (DateTime.TryParse(_editingContract.ContractEndDate, out var parsedEndDate) ? parsedEndDate : (DateTime?)null);
            VisitScheduleTextBox.Text = _editingContract.VisitSchedule;
            FeeBasisTextBox.Text = _editingContract.FeeBasisDescription;

            var feeTypeItem = FeesTypeComboBox.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => item.Content?.ToString() == _editingContract.FeesType);
            FeesTypeComboBox.SelectedItem = feeTypeItem;
            FeesPercentageTextBox.Text = _editingContract.FeesPercentage > 0
                ? _editingContract.FeesPercentage.ToString(System.Globalization.CultureInfo.CurrentCulture)
                : string.Empty;
            if (_editingContract.FeesType == "مبلغ ثابت" || _editingContract.FeesType == "خدمة")
            {
                TotalFeesTextBox.Text = _editingContract.TotalFees?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;
            }

            // بنود أتعاب العقد القائم كما هي (بند واحد للعقود المرحّلة)
            _feeItemRows.Clear();
            var feeItems = _context.SupervisionFeeItems
                .Where(i => i.SupervisionContractId == _editingContract.ID)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                .ToList();
            if (feeItems.Count == 0
                && _editingContract.EffectiveKind == SupervisionContractKind.Percentage)
            {
                _feeItemRows.Add(new FeeItemRow
                {
                    Name = "أتعاب الإشراف",
                    Kind = SupervisionFeeItemKind.Legacy,
                    Percentage = _editingContract.FeesPercentage
                });
            }
            foreach (var item in feeItems)
            {
                _feeItemRows.Add(new FeeItemRow
                {
                    Id = item.Id,
                    Name = item.Name,
                    Kind = item.Kind,
                    Percentage = item.Percentage,
                    IsActive = item.IsActive
                });
            }
            FeeItemsGrid.ItemsSource = _feeItemRows;
            FeeItemsPanel.Visibility = _editingContract.EffectiveKind == SupervisionContractKind.Percentage
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void AddFeeItem_Click(object sender, RoutedEventArgs e)
        {
            _feeItemRows.Add(new FeeItemRow { Name = "بند جديد", Kind = SupervisionFeeItemKind.Custom });
        }

        private void DisableFeeItem_Click(object sender, RoutedEventArgs e)
        {
            if (FeeItemsGrid.SelectedItem is FeeItemRow row)
            {
                row.IsActive = false;
                FeeItemsGrid.Items.Refresh();
            }
        }

        private string GenerateContractNumber()
        {
            // أعلى رقم تسلسلي موجود في نفس السنة + 1 — العدّ وحده يكرر الرقم بعد أي حذف
            string prefix = $"SUP-{DateTime.Now.Year}-";
            int max = 0;
            foreach (var number in _context.ProfessionalSupervisionContracts
                         .Where(c => c.ContractNumber.StartsWith(prefix))
                         .Select(c => c.ContractNumber).ToList())
            {
                if (int.TryParse(number.Substring(prefix.Length), out int seq) && seq > max)
                    max = seq;
            }
            return $"{prefix}{max + 1:D3}";
        }
        /// <summary>تحويل مبلغ/نسبة مكتوبة بأي أرقام (عربية ٠١٢ أو إنجليزية) وفواصل آلاف إلى decimal بأمان.</summary>
        private static bool TryParseAmount(string? text, out decimal value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var normalized = new System.Text.StringBuilder();
            foreach (char ch in text.Trim().TrimEnd('%', '\u066A'))
            {
                if (ch >= '\u0660' && ch <= '\u0669') normalized.Append((char)('0' + (ch - '\u0660')));
                else if (ch == '\u066B') normalized.Append('.');
                else if (ch == '\u066C' || ch == ',') { /* فاصل آلاف */ }
                else normalized.Append(ch);
            }
            return decimal.TryParse(normalized.ToString(),
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }


        private void LoadClientData_Click(object sender, RoutedEventArgs e)
        {
            // تحديث صريح من العميل المختار — التعبئة العادية تحدث عند الاختيار نفسه
            if (ClientComboBox.SelectedItem is not Client client)
            {
                MessageBox.Show("الرجاء اختيار عميل أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ApplyAutoFills(ContractAutoFillLogic.ClientFills(client),
                ClientAutoFillNoticeText, "العميل", force: true);
        }

        private void LoadEngineerData_Click(object sender, RoutedEventArgs e)
        {
            // تحديث صريح من المهندس المختار — التعبئة العادية تحدث عند الاختيار نفسه
            if (EngineerComboBox.SelectedItem is not Engineer engineer)
            {
                MessageBox.Show("الرجاء اختيار مهندس أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ApplyAutoFills(ContractAutoFillLogic.EngineerFills(engineer, false),
                EngineerAutoFillNoticeText, "المهندس", force: true);
        }

        private void LoadDefaultObligations_Click(object sender, RoutedEventArgs e)
        {
            // التزامات المهندس الافتراضية
            if (ContractAutoFillLogic.ShouldFillDefaultText(EngineerObligationsTextBox.Text))
            {
                EngineerObligationsTextBox.Text = @"يلتزم المهندس بما يلي:
- متابعة الأعمال محل الإشراف ومراجعة تنفيذها طبقًا للرسومات والمواصفات المتفق عليها.
- إبداء الملاحظات الفنية اللازمة أثناء مراحل التنفيذ.
- متابعة جودة التنفيذ في حدود الأعمال المشمولة بالعقد.
- تنبيه المالك إلى أي مخالفات أو أخطاء تنفيذية جوهرية يتم ملاحظتها أثناء الزيارات.
- متابعة الأعمال أثناء الزيارات المتفق عليها، دون أن يُعد ذلك إشرافًا مستمرًا أو تواجدًا دائمًا بموقع العمل.";
            }

            // التزامات المالك الافتراضية
            if (ContractAutoFillLogic.ShouldFillDefaultText(OwnerObligationsTextBox.Text))
            {
                OwnerObligationsTextBox.Text = @"يلتزم المالك بما يلي:
- توفير الرسومات والمستندات اللازمة للتنفيذ.
- الالتزام بتوفير العمالة والمقاولين والخامات اللازمة لتنفيذ الأعمال.
- إخطار المهندس بمواعيد الأعمال التي تحتاج إلى مراجعة أو معاينة.
- عدم تنفيذ أي أعمال مخالفة للرسومات أو التعليمات الفنية التي تم إبلاغه بها.
- سداد أتعاب المهندس في المواعيد المتفق عليها.";
            }
        }

        private void FeesTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FeesTypeComboBox.SelectedItem == null) return;

            var selectedType = ((ComboBoxItem)FeesTypeComboBox.SelectedItem).Content.ToString();

            // تبديل نوع الأتعاب يعطّل خانات النوع الآخر ولا يمسح
            // قيمها: تُحفظ عند المغادرة وتعود عند الرجوع كما تركها
            if (_currentFeesType == "نسبة مئوية" && selectedType != "نسبة مئوية")
                _feesStash.CapturePercentage(FeesPercentageTextBox.Text, FeeBasisTextBox.Text);
            else if ((_currentFeesType == "مبلغ ثابت" || _currentFeesType == "خدمة")
                     && selectedType == "نسبة مئوية")
                _feesStash.CaptureTotalFees(TotalFeesTextBox.Text);
            _currentFeesType = selectedType;

            FeeItemsPanel.Visibility = selectedType == "نسبة مئوية"
                ? Visibility.Visible : Visibility.Collapsed;
            if (selectedType == "نسبة مئوية")
            {
                FeesPercentageTextBox.IsEnabled = true;
                FeeBasisTextBox.IsEnabled = true;
                // استعادة ما تركه المستخدم إن كانت الخانة فارغة
                // (فتح عقد قائم يعبئها بعده فلا تُطغى)
                var (percentage, feeBasis) = _feesStash.PercentageValues;
                if (string.IsNullOrEmpty(FeesPercentageTextBox.Text))
                    FeesPercentageTextBox.Text = percentage;
                if (string.IsNullOrEmpty(FeeBasisTextBox.Text))
                    FeeBasisTextBox.Text = feeBasis;
                TotalFeesTextBox.IsEnabled = false;
                TotalFeesTextBox.Text = SupervisionFeesTypeStash.PercentageTotalFeesPlaceholder;
            }
            else if (selectedType == "مبلغ ثابت" || selectedType == "خدمة")
            {
                FeesPercentageTextBox.IsEnabled = false;
                FeesPercentageTextBox.Text = "";
                FeeBasisTextBox.IsEnabled = false;
                FeeBasisTextBox.Text = "";
                TotalFeesTextBox.IsEnabled = true;
                if (string.IsNullOrEmpty(TotalFeesTextBox.Text)
                    || TotalFeesTextBox.Text == SupervisionFeesTypeStash.PercentageTotalFeesPlaceholder)
                    TotalFeesTextBox.Text = _feesStash.TotalFeesValue;
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (await SaveContractAsync())
            {
                TrySetDialogResultTrue();
                Close();
            }
        }

        private async System.Threading.Tasks.Task<bool> SaveContractAsync()
        {
            if (_isSaving) return false;
            _isSaving = true;
            SaveContractButton.IsEnabled = false;
            try
            {
                return await SaveContractCoreAsync();
            }
            finally
            {
                _isSaving = false;
                SaveContractButton.IsEnabled = true;
            }
        }

        private async System.Threading.Tasks.Task<bool> SaveContractCoreAsync()
        {
            // صلاحية الإضافة/التعديل بحسب وضع النموذج (مصفوفة v02.15.01)
            if (!PermissionService.RequireOrWarn(
                    _editingContract == null ? AppPermission.Create : AppPermission.Edit, this))
                return false;
            // المؤرشف مغلق تشغيليًا: لا تعديل (ومن باب أولى لا
            // تعديل أتعاب/بنود) قبل إلغاء أرشفة صريح من صفحة
            // العقود؛ زر التعديل معطّل له هناك أصلًا وهذا دفاع
            // ثانٍ لو فُتح النموذج بأي مسار آخر.
            if (_editingContract?.IsArchived == true)
            {
                MessageBox.Show(
                    ContractArchiveService.ArchivedEditBlockedMessage(
                        _editingContract.ContractNumber),
                    "عقد مؤرشف", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            try
            {
                // Validate
                if (ClientComboBox.SelectedItem == null)
                {
                    MessageBox.Show("الرجاء اختيار عميل", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                if (EngineerComboBox.SelectedItem == null)
                {
                    MessageBox.Show("الرجاء اختيار مهندس", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                if (string.IsNullOrWhiteSpace(ContractNumberTextBox.Text))
                {
                    MessageBox.Show("الرجاء إدخال رقم العقد", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                var feesType = (FeesTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
                decimal? totalFees = null;
                decimal feesPercentage = 0m;

                if (feesType == "مبلغ ثابت" || feesType == "خدمة")
                {
                    if (!TryParseAmount(TotalFeesTextBox.Text, out var fixedFees) || fixedFees <= 0)
                    {
                        MessageBox.Show("الرجاء إدخال مبلغ الأتعاب الصحيح", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }

                    totalFees = fixedFees;
                }
                else if (feesType == "نسبة مئوية")
                {
                    if (!TryParseAmount(FeesPercentageTextBox.Text, out feesPercentage) || feesPercentage <= 0 || feesPercentage > 100)
                    {
                        MessageBox.Show("نسبة الأتعاب يجب أن تكون أكبر من صفر ولا تتجاوز 100%.\nمثال: اكتب 5 لنسبة خمسة بالمائة.",
                            "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(FeeBasisTextBox.Text))
                    {
                        MessageBox.Show("يرجى تحديد أساس احتساب النسبة بوضوح.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }
                }
                else
                {
                    MessageBox.Show("الرجاء اختيار نوع الأتعاب", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                string contractNumber = ContractNumberTextBox.Text.Trim();
                bool duplicateNumber = _context.ProfessionalSupervisionContracts.Any(c =>
                    c.ContractNumber == contractNumber &&
                    (_editingContract == null || c.ID != _editingContract.ID));
                if (duplicateNumber)
                {
                    MessageBox.Show($"رقم العقد {contractNumber} مستخدم في عقد آخر. اختر رقمًا مختلفًا.",
                        "رقم مكرر", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                if (ContractEndDateDatePicker.SelectedDate.HasValue &&
                    ContractDatePicker.SelectedDate.HasValue &&
                    ContractEndDateDatePicker.SelectedDate.Value.Date < ContractDatePicker.SelectedDate.Value.Date)
                {
                    MessageBox.Show("تاريخ انتهاء العقد قبل تاريخ العقد — راجع التواريخ.",
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                // بنود الأتعاب تُبنى وتُتحقق قبل حفظ أي شيء:
                // نسبة صفر في بند تأخذ العامة، وكلها معطلة أو
                // مكررة أو بلا اسم/نسبة توقف الحفظ برسالة عربية
                // قبل أن يُكتب العقد نفسه
                List<SupervisionFeeItemEdit>? feeItemRows = null;
                if (feesType == "نسبة مئوية")
                {
                    feeItemRows = _feeItemRows
                        .Select(r => new SupervisionFeeItemEdit(
                            r.Id, r.Name, r.Kind,
                            r.Percentage == 0m ? feesPercentage : r.Percentage,
                            r.IsActive))
                        .ToList();
                    if (feeItemRows.Count == 0)
                    {
                        feeItemRows = SupervisionFeeService
                            .CreateDefaultItems(0, feesPercentage)
                            .Select(i => new SupervisionFeeItemEdit(
                                null, i.Name, i.Kind, i.Percentage, true))
                            .ToList();
                    }
                    string? feeItemsError =
                        SupervisionFeeService.ValidateFeeItemEdits(feeItemRows);
                    if (feeItemsError != null)
                    {
                        MessageBox.Show(feeItemsError,
                            "بنود الأتعاب", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }
                }

                // Create contract
                var contract = new ProfessionalSupervisionContract
                {
                    ContractNumber = contractNumber,
                    ContractDate = ContractDatePicker.SelectedDate ?? DateTime.Today,
                    ClientId = (int)ClientComboBox.SelectedValue,
                    OfficeName = OfficeNameTextBox.Text,
                    OfficeAddress = OfficeAddressTextBox.Text,
                    OfficePhone = OfficePhoneTextBox.Text,
                    OfficeTaxNumber = "",
                    OfficeLicenseNumber = "",
                    EngineerId = (int)EngineerComboBox.SelectedValue,
                    EngineerPhone = EngineerPhoneTextBox.Text,
                    EngineerTaxId = EngineerTaxIdTextBox.Text,
                    EngineerLicenseNumber = EngineerLicenseNumberTextBox.Text,
                    PlotNumber = PlotNumberTextBox.Text,
                    PlotArea = PlotAreaTextBox.Text,
                    PlotLocation = PlotLocationTextBox.Text,
                    PlotDistrict = PlotDistrictTextBox.Text,
                    PlotNeighborhood = PlotNeighborhoodTextBox.Text,
                    ProjectName = ProjectNameTextBox.Text,
                    BuildingLicenseNumber = BuildingLicenseNumberTextBox.Text,
                    BuildingModel = BuildingModelTextBox.Text,
                    ScopeConcreteWorks = ScopeConcreteWorksCheckBox.IsChecked ?? false,
                    ScopeMasonryWorks = ScopeMasonryWorksCheckBox.IsChecked ?? false,
                    ScopePlasterWorks = ScopePlasterWorksCheckBox.IsChecked ?? false,
                    ScopeInsulationWorks = ScopeInsulationWorksCheckBox.IsChecked ?? false,
                    ScopeFlooringWorks = ScopeFlooringWorksCheckBox.IsChecked ?? false,
                    ScopePaintingWorks = ScopePaintingWorksCheckBox.IsChecked ?? false,
                    ScopeFinishingWorks = ScopeFinishingWorksCheckBox.IsChecked ?? false,
                    ScopePlumbingWorks = ScopePlumbingWorksCheckBox.IsChecked ?? false,
                    ScopeElectricalWorks = ScopeElectricalWorksCheckBox.IsChecked ?? false,
                    ScopeOtherWork = ScopeOtherWorkTextBox.Text,
                    EngineerObligations = EngineerObligationsTextBox.Text,
                    OwnerObligations = OwnerObligationsTextBox.Text,
                    FeesType = feesType!,
                    FeesPercentage = feesPercentage,
                    TotalFees = totalFees,
                    ContractKind = feesType == "نسبة مئوية" ? SupervisionContractKind.Percentage
                        : feesType == "خدمة" ? SupervisionContractKind.Service
                        : SupervisionContractKind.FixedAmount,
                    EndDate = ContractEndDateDatePicker.SelectedDate,
                    FeeBasisDescription = FeeBasisTextBox.Text,
                    PaymentMethod = PaymentMethodComboBox.Text,
                    PaymentSchedule = PaymentScheduleTextBox.Text,
                    ContractDuration = ContractDurationTextBox.Text,
                    ContractEndDate = ContractEndDateDatePicker.SelectedDate?.ToString("yyyy-MM-dd") ?? string.Empty,
                    VisitSchedule = VisitScheduleTextBox.Text,
                    Notes = NotesTextBox.Text,
                    CreatedAt = _editingContract?.CreatedAt ?? DateTime.Now
                };

                // معاملة واحدة للعقد وبنود أتعابه وتوثيق شروطه:
                // أي فشل يرجع بالكل فلا عقد بلا بنود ولا شروط
                // موثقة لعقد لم يُحفظ
                using var dbTransaction = await _context.Database.BeginTransactionAsync();
                if (_editingContract == null)
                {
                    _context.ProfessionalSupervisionContracts.Add(contract);
                }
                else
                {
                    contract.ID = _editingContract.ID;
                    contract.CreatedAt = _editingContract.CreatedAt;
                    // حقول غير موجودة في الشاشة — لا نمسحها عند التعديل
                    contract.OfficeTaxNumber = _editingContract.OfficeTaxNumber;
                    contract.OfficeLicenseNumber = _editingContract.OfficeLicenseNumber;
                    // حالة الأرشفة ليست حقلًا في الشاشة: بدون نسخها
                    // كان SetValues يكتب افتراضي الكائن الجديد
                    // (false/null) فيلغي أرشفة العقد صامتًا
                    ContractArchiveService.PreserveArchiveState(
                        _editingContract, contract);
                    contract.UpdatedAt = DateTime.Now;
                    _context.Entry(_editingContract).CurrentValues.SetValues(contract);
                }

                await _context.SaveChangesAsync();

                // بنود الأتعاب المتحقق منها أعلاه، داخل نفس المعاملة
                if (feeItemRows != null)
                {
                    var savedForItems = _editingContract ?? contract;
                    await new SupervisionFeeService(_context)
                        .SaveFeeItemsAsync(savedForItems, feeItemRows, App.CurrentUsername);
                }

                // توثيق شروط الأتعاب (v1.3.00) داخل نفس المعاملة:
                // فشله يُسقط الحفظ كله بدل عقد محفوظ بلا توثيق
                var savedContract = _editingContract ?? contract;
                await new SupervisionFeeService(_context)
                    .RecordTermsIfChangedAsync(savedContract, App.CurrentUsername,
                        _editingContract == null ? "إنشاء العقد" : "تعديل شروط العقد — يسري من اليوم");
                await dbTransaction.CommitAsync();

                _dirty.MarkClean();
                MessageBox.Show("تم حفظ العقد بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                return true;
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حفظ عقد الإشراف", ex.InnerException ?? ex);
                return false;
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            // بلا DialogResult مسبق: الإغلاق يمر بحارس التغييرات أولًا
            this.Close();
        }

        // داخل Shell زرّا «الرئيسية/الخروج» مكرران وميتان:
        // الرئيسية كانت تعتمد Owner من نوع HomePage فتصمت
        // مستضافةً، والخروج ملك قائمة الـShell — يُخفيان حين
        // المالك هو الـShell، ويبقيان بسلوكهما الكلاسيكي في
        // أي استضافة أخرى. الرجوع/الإلغاء (بحارس التغييرات)
        // هو مخرج الحوار المستضاف.
        private void HideShellChromeIfHosted()
        {
            if (Owner is SimpleAccountingAppNew.Views.Shell.ShellWindow)
            {
                HomeButton.Visibility = Visibility.Collapsed;
                ExitButton.Visibility = Visibility.Collapsed;
            }
        }

        private async void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var homePage = Owner as HomePage;
            if (!await UnsavedChangesGuard.ConfirmLeaveAsync(this))
                return;
            homePage?.NavigateToDashboard();
            this.Close();
        }

        private async void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (!await UnsavedChangesGuard.ConfirmLeaveAsync(this))
                return;
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                Application.Current.Shutdown();
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}
