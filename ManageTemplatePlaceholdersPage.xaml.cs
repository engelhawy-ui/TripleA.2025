// ManageTemplatePlaceholdersPage.xaml.cs
using System;
using SimpleAccountingAppNew.Views;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// صفحة «عناصر القوالب» (v02.17.00): إدارة خريطة
    /// «النص في القالب ← حقل البرنامج» لقوالب Excel/Word
    /// (إضافة/تعديل/حذف/بحث/تفعيل/تعطيل/استعادة الافتراضية،
    /// ونوع «نص ثابت») وأداة مسح قالب تعرض عناصره المعروفة
    /// والمجهولة مع إضافة المجهول للخريطة. صفحة إعدادات فرعية:
    /// صلاحية ManageSettings (مدير/مسؤول) كصفحتي تكاليف
    /// التراخيص ونماذج العملاء تمامًا.
    /// </summary>
    public partial class ManageTemplatePlaceholdersPage : Page
    {
        // السياق المشترك يُقرأ عند كل استعمال لا يُلتقط مرة واحدة،
        // ولا يُصرَّف عند Unloaded أبدًا: الصفحة التالية قد تكون
        // بُنيت أصلًا وتعمل عليه.
        private AppDbContext _context => DbContextManager.GetSharedContext();
        private List<MappingRow> _allRows = new();
        private string? _lastScanPath;
        private bool _suppressSelectionChange;
        // كتم تبديل الربط أثناء تعبئة المحرر برمجيًا
        private bool _suppressConstantSwitch;

        private enum EditorMode { None, Adding, Editing }
        private EditorMode _editorMode = EditorMode.None;
        private int _editingId;
        private (string Text, string? FieldKey, string Constant, bool Enabled) _editorSnapshot;

        /// <summary>صف عرض في الجدول: الصف المخزن مع أسماء عربية جاهزة للربط.</summary>
        private sealed class MappingRow
        {
            public MappingRow(TemplatePlaceholderMapping mapping) => Mapping = mapping;
            public TemplatePlaceholderMapping Mapping { get; }
            public string PlaceholderText => Mapping.PlaceholderText;
            public string FieldDisplayName =>
                TemplatePlaceholderCatalog.DisplayNameFor(Mapping.FieldKey);
            public string ConstantPreview =>
                Mapping.FieldKey == TemplatePlaceholderCatalog.ConstantFieldKey
                    ? (string.IsNullOrEmpty(Mapping.ConstantValue)
                        ? "(فارغ: يُحذف من المخرج)"
                        : Mapping.ConstantValue)
                    : "—";
            public string StatusText => Mapping.IsEnabled ? "مفعَّل" : "معطَّل";
            public string DefaultText => Mapping.IsDefault ? "نعم" : "—";
            public string LastUpdatedText =>
                Mapping.LastUpdated.ToString("yyyy-MM-dd HH:mm");
        }

        public ManageTemplatePlaceholdersPage()
        {
            _hosting = new ReportsAdminContentBehavior(
                this, content => Content = content);
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton, ShellSidebar);
            // صفحة إعدادات فرعية: Admin/Manager فقط ولو فُتحت مباشرة
            GuardPagePermissionOnLoad(AppPermission.ManageSettings);

            // حقول الكتالوج مجمعة بفئاتها في القائمة المنسدلة
            var fieldView = new ListCollectionView(
                TemplatePlaceholderCatalog.Fields.ToList());
            fieldView.GroupDescriptions.Add(
                new PropertyGroupDescription(nameof(TemplateFieldDefinition.Category)));
            FieldComboBox.ItemsSource = fieldView;

            LoadData();
            SetStatus("اختر عنصرًا من الجدول لتعديله أو تعطيله أو حذفه، " +
                      "أو أضف عنصرًا جديدًا، أو امسح قالبًا من تبويب «مسح قالب» " +
                      "لاكتشاف عناصره المجهولة.");
            ConfigureShellHosting(
                unsavedTitle: "عناصر القوالب",
                hasUnsavedChanges: () => HasUnsavedChanges,
                saveUnsavedChanges: () =>
                    System.Threading.Tasks.Task.FromResult(SaveEditor()),
                discardUnsavedChanges: () =>
                    EndEditing("أُلغي التعديل دون حفظ."),
                refreshOnActivate: RefreshOnActivate);
        }

        public void RefreshOnActivate()
        {
            if (!EditorIsDirty)
                LoadData();
        }

        // ---------- تحميل وتصفية ----------

        private void LoadData(int? selectId = null)
        {
            try
            {
                var mappings = TemplatePlaceholderCatalog.LoadMappings(_context);
                _allRows = mappings.Select(m => new MappingRow(m)).ToList();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ArabicError.Format("قراءة خريطة عناصر القوالب",
                        ex.InnerException ?? ex),
                    "عناصر القوالب", MessageBoxButton.OK, MessageBoxImage.Error);
                _allRows = new List<MappingRow>();
            }
            ApplyFilter(selectId);
        }

        private void ApplyFilter(int? selectId = null)
        {
            string query = ArabicTextNormalizer.NormalizeForSearch(SearchTextBox.Text);
            var filtered = _allRows.Where(row =>
                query.Length == 0
                || ArabicTextNormalizer.NormalizeForSearch(row.PlaceholderText).Contains(query)
                || ArabicTextNormalizer.NormalizeForSearch(row.FieldDisplayName).Contains(query)
                || ArabicTextNormalizer.NormalizeForSearch(row.Mapping.ConstantValue).Contains(query)
                || row.Mapping.FieldKey.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();

            int? keepId = selectId ?? SelectedRow?.Mapping.Id;
            _suppressSelectionChange = true;
            MappingsDataGrid.ItemsSource = new ObservableCollection<MappingRow>(filtered);
            MappingsDataGrid.SelectedItem = keepId.HasValue
                ? filtered.FirstOrDefault(r => r.Mapping.Id == keepId.Value)
                : null;
            _suppressSelectionChange = false;

            int enabled = _allRows.Count(r => r.Mapping.IsEnabled);
            CountTextBlock.Text =
                $"المعروض {filtered.Count} من {_allRows.Count} عنصرًا ({enabled} مفعَّل)";
            if (_editorMode == EditorMode.None)
                ShowRowInEditor(SelectedRow);
            UpdateActionButtons();
        }

        private MappingRow? SelectedRow => MappingsDataGrid.SelectedItem as MappingRow;

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e) =>
            ApplyFilter();

        private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
        {
            SearchTextBox.Text = string.Empty;
            SearchTextBox.Focus();
        }

        // ---------- المحرر ----------

        private void ShowRowInEditor(MappingRow? row)
        {
            EditorTitleTextBlock.Text = row == null
                ? "تفاصيل العنصر"
                : $"تفاصيل العنصر {row.PlaceholderText}";
            PlaceholderTextBox.Text = row?.PlaceholderText ?? string.Empty;
            FieldComboBox.SelectedItem = row == null
                ? null
                : TemplatePlaceholderCatalog.Find(row.Mapping.FieldKey);
            SetConstantText(row?.Mapping.ConstantValue);
            EnabledCheckBox.IsChecked = row?.Mapping.IsEnabled ?? true;
            UpdateEditorEnabled();
            UpdateFieldDescription();
        }

        private void UpdateEditorEnabled()
        {
            bool editing = _editorMode != EditorMode.None;
            PlaceholderTextBox.IsReadOnly = !editing;
            FieldComboBox.IsEnabled = editing;
            EnabledCheckBox.IsEnabled = editing;
            // خانة النص الثابت قابلة للكتابة في أي وضع تحرير:
            // الكتابة الفعلية فيها تعني اختيار «نص ثابت»
            // (ConstantTextBox_TextChanged) — مجرد التركيز عليها
            // لا يبدّل الربط — فلا تُحبس خلف اختيار من القائمة.
            ConstantTextBox.IsReadOnly = !editing;
            ConstantLabel.IsEnabled = editing;
            bool canManage = PermissionService.CanCurrentUser(
                AppPermission.ManageSettings);
            SaveButton.IsEnabled = editing && canManage;
            CancelButton.IsEnabled = editing;
            if (!editing)
            {
                DisabledButtonTooltips.SetReason(SaveButton,
                    "لا يوجد تعديل جارٍ: اضغط «إضافة عنصر جديد» أو حدّد عنصرًا واضغط «تعديل المحدد» أولًا.");
                DisabledButtonTooltips.SetReason(CancelButton,
                    "لا يوجد تعديل جارٍ لإلغائه.");
            }
            else
            {
                SaveButton.ToolTip = "حفظ العنصر في الخريطة";
                CancelButton.ToolTip = "التراجع عن الإضافة أو التعديل دون حفظ";
            }
        }

        private void UpdateFieldDescription()
        {
            var field = FieldComboBox.SelectedItem as TemplateFieldDefinition;
            FieldDescriptionTextBlock.Text = field?.Description
                ?? "اختر حقل البرنامج الذي ستحل قيمته محل النص في القالب، " +
                   "أو اكتب في خانة «النص الثابت» مباشرة لقيمة ثابتة.";
            UpdateEditorEnabled();
        }

        private void FieldComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            UpdateFieldDescription();

        /// <summary>
        /// الكتابة الفعلية في خانة النص الثابت أثناء الإضافة/
        /// التعديل تعني أن المستخدم يريد قيمة ثابتة: يُختار
        /// «نص ثابت» في القائمة حتى يُحفظ ما يكتبه. مجرد التركيز
        /// على الخانة أو تعبئتها برمجيًا عند عرض صف لا يبدّل
        /// الربط أبدًا.
        /// </summary>
        private void ConstantTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConstantSwitch || _editorMode == EditorMode.None) return;
            if ((FieldComboBox.SelectedItem as TemplateFieldDefinition)?.Key
                != TemplatePlaceholderCatalog.ConstantFieldKey)
            {
                FieldComboBox.SelectedItem = TemplatePlaceholderCatalog.Find(
                    TemplatePlaceholderCatalog.ConstantFieldKey);
            }
        }

        /// <summary>تعبئة خانة النص الثابت برمجيًا دون تبديل الربط.</summary>
        private void SetConstantText(string? value)
        {
            _suppressConstantSwitch = true;
            try { ConstantTextBox.Text = value ?? string.Empty; }
            finally { _suppressConstantSwitch = false; }
        }

        private (string, string?, string, bool) EditorValues() => (
            PlaceholderTextBox.Text,
            (FieldComboBox.SelectedItem as TemplateFieldDefinition)?.Key,
            ConstantTextBox.Text,
            EnabledCheckBox.IsChecked == true);

        public bool HasUnsavedChanges => EditorIsDirty;

        private bool EditorIsDirty =>
            _editorMode != EditorMode.None && EditorValues() != _editorSnapshot;

        /// <summary>تأكيد التخلي عن تعديل غير محفوظ؛ true يعني المتابعة.</summary>
        private bool ConfirmDiscardIfDirty()
        {
            if (!EditorIsDirty) return true;
            return SafeConfirm.Ask(
                "عندك تعديل غير محفوظ في محرر العناصر. المتابعة ستفقد هذا التعديل.\n\nهل تتابع دون حفظ؟",
                "تعديل غير محفوظ", yesText: "نعم، تابع دون حفظ");
        }

        private void StartAdd(string? prefillPlaceholder = null)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageSettings, Window.GetWindow(this)))
                return;
            if (!ConfirmDiscardIfDirty()) return;
            _editorMode = EditorMode.Adding;
            _editingId = 0;
            EditorTitleTextBlock.Text = "إضافة عنصر جديد";
            PlaceholderTextBox.Text = prefillPlaceholder ?? string.Empty;
            FieldComboBox.SelectedItem = null;
            SetConstantText(string.Empty);
            EnabledCheckBox.IsChecked = true;
            _editorSnapshot = EditorValues();
            UpdateFieldDescription();
            UpdateActionButtons();
            if (prefillPlaceholder == null)
                PlaceholderTextBox.Focus();
            else
                FieldComboBox.Focus();
        }

        private void StartEdit(MappingRow row)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageSettings, Window.GetWindow(this)))
                return;
            if (_editorMode == EditorMode.Editing && _editingId == row.Mapping.Id)
                return;
            if (!ConfirmDiscardIfDirty()) return;
            _editorMode = EditorMode.Editing;
            _editingId = row.Mapping.Id;
            EditorTitleTextBlock.Text = $"تعديل العنصر {row.PlaceholderText}";
            PlaceholderTextBox.Text = row.PlaceholderText;
            FieldComboBox.SelectedItem =
                TemplatePlaceholderCatalog.Find(row.Mapping.FieldKey);
            SetConstantText(row.Mapping.ConstantValue);
            EnabledCheckBox.IsChecked = row.Mapping.IsEnabled;
            _editorSnapshot = EditorValues();
            UpdateFieldDescription();
            UpdateActionButtons();
            PlaceholderTextBox.Focus();
            PlaceholderTextBox.SelectAll();
        }

        private void EndEditing(string status)
        {
            _editorMode = EditorMode.None;
            _editingId = 0;
            ShowRowInEditor(SelectedRow);
            UpdateActionButtons();
            SetStatus(status);
        }

        private void AddButton_Click(object sender, RoutedEventArgs e) => StartAdd();

        private void EditButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedRow != null) StartEdit(SelectedRow);
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_editorMode == EditorMode.None) return;
            EndEditing("أُلغي التعديل دون حفظ.");
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            SaveEditor();
        }

        // حفظ حارس المغادرة بمسار زر الحفظ نفسه؛ true فقط إن
        // حُفظ فعلًا أو لم يوجد تعديل.
        private bool SaveEditor()
        {
            if (_editorMode == EditorMode.None) return true;
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageSettings, Window.GetWindow(this)))
                return false;

            var (text, fieldKey, constant, enabled) = EditorValues();
            var candidate = new TemplatePlaceholderMapping
            {
                Id = _editingId,
                PlaceholderText = text,
                FieldKey = fieldKey ?? string.Empty,
                ConstantValue = fieldKey == TemplatePlaceholderCatalog.ConstantFieldKey
                    ? constant
                    : null,
                IsEnabled = enabled,
                IsDefault = TemplatePlaceholderCatalog.IsDefaultPair(
                    text.Trim(), fieldKey),
                SortOrder = _editorMode == EditorMode.Editing
                    ? _allRows.FirstOrDefault(r => r.Mapping.Id == _editingId)
                        ?.Mapping.SortOrder ?? 0
                    : (_allRows.Count == 0
                        ? 1
                        : _allRows.Max(r => r.Mapping.SortOrder) + 1),
                LastUpdated = DateTime.Now,
            };

            string? error = TemplatePlaceholderCatalog.ValidateMapping(
                candidate, _allRows.Select(r => r.Mapping));
            if (error != null)
            {
                MessageBox.Show(error, "عناصر القوالب",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                PlaceholderTextBox.Focus();
                return false;
            }

            try
            {
                if (_editorMode == EditorMode.Adding)
                {
                    _context.TemplatePlaceholderMappings.Add(candidate);
                }
                else
                {
                    var row = _context.TemplatePlaceholderMappings.Find(_editingId)
                        ?? throw new InvalidOperationException(
                            "العنصر الجاري تعديله لم يعد موجودًا في قاعدة البيانات.");
                    row.PlaceholderText = candidate.PlaceholderText;
                    row.FieldKey = candidate.FieldKey;
                    row.ConstantValue = candidate.ConstantValue;
                    row.IsEnabled = candidate.IsEnabled;
                    row.IsDefault = candidate.IsDefault;
                    row.SortOrder = candidate.SortOrder;
                    row.LastUpdated = candidate.LastUpdated;
                    candidate = row;
                }
                SaveFailureCleanup.SaveChangesOrClear(_context);
            }
            catch (PermissionDeniedException ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(
                    ArabicError.Format("حفظ العنصر", ex),
                    "صلاحية غير كافية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            catch (DbUpdateException ex)
            {
                _context.ChangeTracker.Clear();
                string inner = ex.InnerException?.Message ?? ex.Message;
                MessageBox.Show(
                    inner.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase)
                        ? $"العنصر «{candidate.PlaceholderText}» موجود بالفعل في الخريطة؛ " +
                          "كل نص في القالب يقابله صف واحد فقط. عدّل الصف الموجود أو احذفه أولًا."
                        : ArabicError.Format("حفظ العنصر",
                            ex.InnerException ?? ex),
                    "عناصر القوالب", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("حفظ العنصر", ex.InnerException ?? ex),
                    "عناصر القوالب", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            int savedId = candidate.Id;
            string savedText = candidate.PlaceholderText;
            _editorMode = EditorMode.None;
            _editingId = 0;
            // إظهار العنصر المحفوظ دائمًا ولو كان بحث جارٍ يخفيه
            SearchTextBox.Text = string.Empty;
            LoadData(savedId);
            SetStatus($"تم حفظ العنصر {savedText} في الخريطة." +
                (string.IsNullOrEmpty(_lastScanPath)
                    ? string.Empty
                    : " حُدّثت نتائج مسح القالب في تبويب «مسح قالب»."));
            RescanLastScan();
            return true;
        }

        // ---------- حذف / تفعيل / استعادة ----------

        private void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            var row = SelectedRow;
            if (row == null) return;
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageSettings, Window.GetWindow(this)))
                return;
            if (!ConfirmDiscardIfDirty()) return;
            if (!SafeConfirm.Ask(
                    $"حذف العنصر {row.PlaceholderText} من الخريطة نهائيًا؟\n\n" +
                    "أي قالب يحمل هذا النص سيتوقف عن المعاينة والطباعة حتى يُضاف العنصر من جديد أو يُحذف النص من القالب.",
                    "تأكيد الحذف", yesText: "نعم، احذف"))
                return;
            try
            {
                var entity = _context.TemplatePlaceholderMappings.Find(row.Mapping.Id);
                if (entity != null)
                {
                    _context.TemplatePlaceholderMappings.Remove(entity);
                    SaveFailureCleanup.SaveChangesOrClear(_context);
                }
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("حذف العنصر", ex.InnerException ?? ex),
                    "عناصر القوالب", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _editorMode = EditorMode.None;
            _editingId = 0;
            LoadData();
            SetStatus($"تم حذف العنصر {row.PlaceholderText} من الخريطة.");
            RescanLastScan();
        }

        private void ToggleEnabledButton_Click(object sender, RoutedEventArgs e)
        {
            var row = SelectedRow;
            if (row == null) return;
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageSettings, Window.GetWindow(this)))
                return;
            if (!ConfirmDiscardIfDirty()) return;
            try
            {
                var entity = _context.TemplatePlaceholderMappings.Find(row.Mapping.Id)
                    ?? throw new InvalidOperationException(
                        "العنصر المحدد لم يعد موجودًا في قاعدة البيانات.");
                entity.IsEnabled = !entity.IsEnabled;
                entity.LastUpdated = DateTime.Now;
                SaveFailureCleanup.SaveChangesOrClear(_context);
                bool nowEnabled = entity.IsEnabled;
                _editorMode = EditorMode.None;
                _editingId = 0;
                LoadData(row.Mapping.Id);
                SetStatus(nowEnabled
                    ? $"تم تفعيل العنصر {row.PlaceholderText}: سيُستبدل عند تعبئة القوالب."
                    : $"تم تعطيل العنصر {row.PlaceholderText}: لن يُستبدل، وبقاؤه في قالب سيوقف إخراجه.");
                RescanLastScan();
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("تغيير حالة العنصر", ex.InnerException ?? ex),
                    "عناصر القوالب", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RestoreDefaultsButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageSettings, Window.GetWindow(this)))
                return;
            if (!ConfirmDiscardIfDirty()) return;
            if (!SafeConfirm.Ask(
                    $"استعادة العناصر الافتراضية الـ{TemplatePlaceholderCatalog.DefaultMappings().Count} كما كانت؟\n\n" +
                    "المحذوف منها سيعود، والمعدَّل أو المعطَّل منها سيرجع لحقله الأصلي مفعَّلًا. " +
                    "العناصر التي أضفتها بنفسك لن تُمس.",
                    "استعادة الافتراضية", yesText: "نعم، استعد الافتراضية"))
                return;
            try
            {
                var (added, reset) =
                    TemplatePlaceholderCatalog.RestoreDefaults(_context);
                _editorMode = EditorMode.None;
                _editingId = 0;
                LoadData();
                SetStatus(added + reset == 0
                    ? "العناصر الافتراضية موجودة بصيغتها الأصلية أصلًا؛ لم يتغير شيء."
                    : $"تمت استعادة الافتراضية: أُضيف {added} عنصرًا محذوفًا وأُرجع {reset} عنصرًا لصيغته الأصلية.");
                RescanLastScan();
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();
                MessageBox.Show(ArabicError.Format("استعادة العناصر الافتراضية", ex.InnerException ?? ex),
                    "عناصر القوالب", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ---------- الجدول والأزرار ----------

        private void UpdateActionButtons()
        {
            bool hasSelection = SelectedRow != null;
            bool editing = _editorMode != EditorMode.None;
            bool canManage = PermissionService.CanCurrentUser(
                AppPermission.ManageSettings);
            EditButton.IsEnabled = canManage && hasSelection && !editing;
            DeleteButton.IsEnabled = canManage && hasSelection && !editing;
            ToggleEnabledButton.IsEnabled = canManage && hasSelection && !editing;
            if (hasSelection)
                ToggleEnabledButton.Content = SelectedRow!.Mapping.IsEnabled
                    ? "تعطيل المحدد"
                    : "تفعيل المحدد";

            string reason = editing
                ? "أنهِ التعديل الجاري بالحفظ أو الإلغاء أولًا."
                : "حدّد عنصرًا من الجدول أولًا.";
            if (EditButton.IsEnabled)
                EditButton.ToolTip = "تعديل نص العنصر المحدد أو حقله أو قيمته الثابتة (أو انقر الصف نقرًا مزدوجًا)";
            else
                DisabledButtonTooltips.SetReason(EditButton, reason);
            if (DeleteButton.IsEnabled)
                DeleteButton.ToolTip = "حذف العنصر المحدد من الخريطة نهائيًا بعد التأكيد";
            else
                DisabledButtonTooltips.SetReason(DeleteButton, reason);
            if (ToggleEnabledButton.IsEnabled)
                ToggleEnabledButton.ToolTip = "العنصر المعطَّل لا يُستبدل عند تعبئة القالب وبقاؤه في القالب يوقف الإخراج";
            else
                DisabledButtonTooltips.SetReason(ToggleEnabledButton, reason);

            bool unknownSelected = UnknownListBox.SelectedItem is string;
            AddUnknownButton.IsEnabled = canManage && unknownSelected;
            if (unknownSelected)
                AddUnknownButton.ToolTip = "ينقلك إلى خريطة العناصر والعنصر المجهول المحدد مكتوب في المحرر لتختار حقله وتحفظه";
            else
                DisabledButtonTooltips.SetReason(AddUnknownButton,
                    "امسح قالبًا أولًا ثم حدّد عنصرًا من قائمة «مجهولة».");
        }

        private void MappingsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelectionChange) return;
            if (_editorMode != EditorMode.None)
            {
                // تعديل جارٍ: تغيير التحديد لا يسرق المحرر ولا يفقد
                // التعديل صامتًا — تأكيد صريح أو رجوع لصف التعديل
                if (EditorIsDirty && SelectedRow?.Mapping.Id != _editingId)
                {
                    if (!ConfirmDiscardIfDirty())
                    {
                        _suppressSelectionChange = true;
                        MappingsDataGrid.SelectedItem = _allRows
                            .FirstOrDefault(r => r.Mapping.Id == _editingId);
                        _suppressSelectionChange = false;
                        return;
                    }
                    _editorMode = EditorMode.None;
                    _editingId = 0;
                    ShowRowInEditor(SelectedRow);
                }
                UpdateActionButtons();
                return;
            }
            ShowRowInEditor(SelectedRow);
            UpdateActionButtons();
        }

        private void MappingsDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (SelectedRow != null && _editorMode == EditorMode.None)
                StartEdit(SelectedRow);
        }

        private void MappingsDataGrid_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Delete && SelectedRow != null
                && _editorMode == EditorMode.None)
            {
                DeleteButton_Click(sender, e);
                e.Handled = true;
            }
        }

        // ---------- مسح قالب ----------

        private void ScanButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "اختيار قالب لمسح عناصره النائبة",
                Filter = "قوالب Excel وWord (*.xlsx;*.docx)|*.xlsx;*.docx" +
                         "|Excel (*.xlsx)|*.xlsx|Word (*.docx)|*.docx",
                CheckFileExists = true,
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            ScanFile(dialog.FileName, announce: true);
        }

        private void ScanFile(string filePath, bool announce)
        {
            try
            {
                var mappings = TemplatePlaceholderCatalog.LoadMappings(_context);
                var result = ClientTemplateFiles.ScanTemplateFile(filePath, mappings);
                _lastScanPath = filePath;
                var byText = mappings.ToDictionary(
                    m => m.PlaceholderText, StringComparer.Ordinal);
                string Describe(string placeholder) => byText.TryGetValue(placeholder, out var m)
                    ? $"{placeholder} ← {TemplatePlaceholderCatalog.DisplayNameFor(m.FieldKey)}"
                    : placeholder;

                KnownListBox.ItemsSource = result.KnownPlaceholders.Select(Describe).ToList();
                DisabledListBox.ItemsSource = result.DisabledPlaceholders.Select(Describe).ToList();
                UnknownListBox.ItemsSource = result.UnknownPlaceholders.ToList();
                KnownHeaderTextBlock.Text = $"معروفة ومفعَّلة ({result.KnownPlaceholders.Count})";
                DisabledHeaderTextBlock.Text = $"معروفة ومعطَّلة ({result.DisabledPlaceholders.Count})";
                UnknownHeaderTextBlock.Text = $"مجهولة ({result.UnknownPlaceholders.Count})";
                int total = result.KnownPlaceholders.Count
                            + result.DisabledPlaceholders.Count
                            + result.UnknownPlaceholders.Count;
                ScanFileTextBlock.Text =
                    $"القالب: {Path.GetFileName(filePath)} — {total} عنصرًا نائبًا " +
                    $"({result.KnownPlaceholders.Count} معروف مفعَّل، " +
                    $"{result.DisabledPlaceholders.Count} معروف معطَّل، " +
                    $"{result.UnknownPlaceholders.Count} مجهول)." +
                    (result.UnsupportedPlaceholders.Count == 0
                        ? string.Empty
                        : "\nعناصر في مواضع لا تُعبَّأ أو بصيغة لا تُربط وتمنع الإخراج: " +
                          string.Join("، ", result.UnsupportedPlaceholders
                              .Select(f => $"{f.Placeholder} (في {f.Location})")) +
                          " — انقلها لخلية/متن، أو قصّر الطويل منها عن 60 حرفًا، أو احذفها من موضعها.") +
                    $"\n{filePath}";
                if (announce)
                    SetStatus(total == 0 && result.UnsupportedPlaceholders.Count == 0
                        ? "المسح اكتمل: لا عناصر نائبة في هذا القالب."
                        : result.UnknownPlaceholders.Count == 0
                            && result.DisabledPlaceholders.Count == 0
                            && result.UnsupportedPlaceholders.Count == 0
                            ? "المسح اكتمل: كل عناصر القالب معروفة ومفعَّلة."
                            : "المسح اكتمل: عالج العناصر المعطَّلة والمجهولة وفي المواضع غير القابلة للتعبئة قبل تعبئة هذا القالب.");
            }
            catch (Exception ex)
            {
                if (announce)
                {
                    MessageBox.Show(
                        ArabicError.Format(
                            $"مسح القالب «{Path.GetFileName(filePath)}»",
                            ex.InnerException ?? ex) + "\n\n" +
                        "تأكد أن الملف قالب .xlsx أو .docx سليم وغير مفتوح بصورة تمنع قراءته.",
                        "مسح قالب", MessageBoxButton.OK, MessageBoxImage.Error);
                    SetStatus("تعذّر مسح القالب؛ لم تتغير نتائج المسح السابق.");
                }
                else
                {
                    SetStatus(ArabicError.Format(
                        "إعادة مسح القالب بعد التعديل",
                        ex.InnerException ?? ex));
                }
            }
            UpdateActionButtons();
        }

        /// <summary>إعادة مسح آخر قالب بعد أي تغيير في الخريطة حتى تنتقل العناصر لقوائمها الصحيحة.</summary>
        private void RescanLastScan()
        {
            if (!string.IsNullOrEmpty(_lastScanPath) && File.Exists(_lastScanPath))
                ScanFile(_lastScanPath, announce: false);
        }

        private void UnknownListBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            UpdateActionButtons();

        private void AddUnknownButton_Click(object sender, RoutedEventArgs e)
        {
            if (UnknownListBox.SelectedItem is not string placeholder) return;
            MapTab.IsSelected = true;
            StartAdd(placeholder);
            if (_editorMode == EditorMode.Adding)
                SetStatus($"العنصر المجهول {placeholder} مكتوب في المحرر: " +
                          "اختر حقل البرنامج المقابل أو «نص ثابت» ثم اضغط «حفظ».");
        }

        // ---------- تنقل ----------

        private void SetStatus(string message) => StatusTextBlock.Text = message;

        private void BackToSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscardIfDirty()) return;
            // مستضافًا مع مشترك: رجوع بطلب مسار الإعدادات؛ بلا
            // مشترك يبقى إطار الإعدادات الكلاسيكي كما كان.
            if (TryRequestRoute(
                    SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Settings))
                return;
            var settingsPage = FindVisualParent<SettingsPage>(this);
            if (settingsPage != null)
            {
                settingsPage.SettingsTitleTextBlock.Visibility = Visibility.Visible;
                settingsPage.SettingsScrollViewer.Visibility = Visibility.Visible;
                settingsPage.SettingsActionButtonsPanel.Visibility = Visibility.Visible;
                settingsPage.SettingsFrame.Visibility = Visibility.Collapsed;
                settingsPage.SettingsFrame.Navigate(null);
                settingsPage.BackToSettingsButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                // بلا صفحة إعدادات أب (استضافة مباشرة داخل Shell):
                // اطلب من المضيف الرجوع بدل NavigationService الذي
                // لم يعد موجودًا بعد تحويل الصفحة إلى محتوى.
                CloseHost();
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscardIfDirty()) return;
            // بعد حارس التغييرات القائم: طلب مسار الرئيسية
            // مستضافًا، وكلاسيكيًا كزر الإعدادات نفسه.
            NavigateToRouteOrClassicAction(
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home,
                null, () => SettingsHomeNavigation.GoHome(this));
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟",
                    "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }

        private static T? FindVisualParent<T>(DependencyObject child) where T : DependencyObject
        {
            DependencyObject parentObject = System.Windows.Media.VisualTreeHelper.GetParent(child);
            if (parentObject == null) return null;
            if (parentObject is T parent) return parent;
            return FindVisualParent<T>(parentObject);
        }
    }
}
