// ContractFormShared.cs
// المشترك حرفيًا بين عقدي الإشراف والترخيص فقط: قاعدة
// النافذة (حارس التغييرات غير المحفوظة، اختصارات لوحة
// المفاتيح، التعبئة الذاتية، إخفاء كروم Shell، وأزرار
// الرئيسية/الخروج/الرجوع/الإلغاء/الحفظ) وأقسام XAML
// المشتركة في Views/ContractSections (الترويسة، رقم
// العقد وتاريخه، العميل، منتقي المهندس، الملاحظات
// والأزرار). ما اختلف بين العقدين بقي في كل نموذج كما
// هو: حقول الأتعاب والخدمات والقطعة، خريطة حقول التعبئة،
// شمول بيانات المهندس الكاملة، تحويل المبلغ، وبادئة رقم
// العقد وجدوله. جذر XAML لكل نموذج يجب أن يكون
// views:ContractFormBase لا Window (الـpartial المولّد
// يأخذ قاعدته من الجذر، كدرس ShellHostedPage).
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views
{
    public abstract class ContractFormBase : Window,
        IUnsavedChangesSource, IKeyboardShortcutHost
    {
        // حارس التغييرات غير المحفوظة (بند 8): يُسلَّح بعد التحميل فقط
        protected readonly DirtyTracker _dirty = new();
        // مسودة تلقائية: إدخال العقد الطويل لا يضيع بانقطاع
        // أو إغلاق بالخطأ، وتُحذف عند الحفظ/التجاهل.
        protected FormDraftAutosave? _draft;
        public bool HasUnsavedChanges => _dirty.IsDirty;
        public abstract string UnsavedChangesTitle { get; }
        public async System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync()
        {
            bool saved = await SaveContractAsync();
            if (saved)
            {
                _draft?.Clear();
                TrySetDialogResultTrue();
            }
            return saved;
        }
        public void DiscardUnsavedChanges()
        {
            _draft?.Clear();
            _dirty.Disarm();
        }

        // اختصارات لوحة المفاتيح (بند 10)
        public bool EnterSavesForm => true;
        public bool TrySaveShortcut()
        { SaveButton_Click(this, new RoutedEventArgs()); return true; }
        public bool TryCancelShortcut() { Close(); return true; }

        protected void TrySetDialogResultTrue()
        {
            try { DialogResult = true; }
            catch { /* ليست حوارًا مفتوحًا بـ ShowDialog */ }
        }

        protected abstract System.Threading.Tasks.Task<bool> SaveContractAsync();

        protected async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (await SaveContractAsync())
            {
                _draft?.Clear();
                TrySetDialogResultTrue();
                Close();
            }
        }

        // مفتاح كيان المسودة: رقم العقد كما هو معروض (جديدًا
        // كان أو قائمًا) حتى لا تختلط مسودتا عقدين، والعنوان
        // احتياطيًا إن لم توجد الخانة.
        private string DraftEntityKey()
        {
            var stack = new System.Collections.Generic.Stack<DependencyObject>();
            stack.Push(this);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node is TextBox box
                    && box.Name == "ContractNumberTextBox"
                    && !string.IsNullOrWhiteSpace(box.Text))
                    return box.Text.Trim();
                int children = VisualTreeHelper.GetChildrenCount(node);
                for (int i = 0; i < children; i++)
                    stack.Push(VisualTreeHelper.GetChild(node, i));
            }
            return UnsavedChangesTitle;
        }

        // التسليح بعد اكتمال التحميل/التعبئة حتى لا يظهر الحوار بلا تغيير
        protected void RegisterUnsavedGuard()
        {
            Loaded += (_, _) => HideShellChromeIfHosted();
            Loaded += (_, _) => _draft ??= FormDraftAutosave.Attach(
                this, GetType().Name, DraftEntityKey);
            DirtyTracking.Attach(this, _dirty);
            UnsavedChangesGuard.Register(this, this);
            _dirty.Arm();
        }

        // عناصر قسم الملاحظات والأزرار المشترك
        protected abstract Button HomeButton { get; }
        protected abstract Button ExitButton { get; }

        // داخل Shell زرّا «الرئيسية/الخروج» مكرران: يُخفيان
        // حين المالك هو الـShell. الرجوع/الإلغاء (بحارس
        // التغييرات) هو مخرج الحوار المستضاف.
        protected void HideShellChromeIfHosted()
        {
            if (Owner is SimpleAccountingAppNew.Views.Shell.ShellWindow)
            {
                HomeButton.Visibility = Visibility.Collapsed;
                ExitButton.Visibility = Visibility.Collapsed;
            }
        }

        protected async void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            if (!await UnsavedChangesGuard.ConfirmLeaveAsync(this))
                return;
            Close();
            Views.Shell.ShellWindow.GoHome();
        }

        protected async void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (!await UnsavedChangesGuard.ConfirmLeaveAsync(this))
                return;
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                Application.Current.Shutdown();
            }
        }

        protected void BackButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        protected void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            // بلا DialogResult مسبق: الإغلاق يمر بحارس التغييرات أولًا
            this.Close();
        }

        /// <summary>
        /// أعلى رقم تسلسلي موجود في نفس السنة + 1 — العدّ وحده
        /// يكرر الرقم بعد أي حذف. البادئة والجدول لكل عقد.
        /// </summary>
        protected static string NextContractNumber(
            string prefix, IEnumerable<string> existingNumbers)
        {
            int max = 0;
            foreach (var number in existingNumbers)
            {
                if (int.TryParse(number.Substring(prefix.Length),
                        out int seq) && seq > max)
                    max = seq;
            }
            return $"{prefix}{max + 1:D3}";
        }

        // تعبئة ذاتية (بند 13): لقطة قابلة للتعديل، لا طغيان على يدوي/قائم
        protected readonly ContractAutoFillTracker _autoFill = new();
        private bool _suppressAutoFill = true;
        protected Dictionary<string, TextBox> _autoFillFields = new();

        // عناصر قسمي العميل ومنتقي المهندس المشتركين
        protected abstract ComboBox ClientComboBox { get; }
        protected abstract ComboBox EngineerComboBox { get; }
        protected abstract TextBlock ClientAutoFillNoticeText { get; }
        protected abstract TextBlock EngineerAutoFillNoticeText { get; }

        /// <summary>
        /// هل تشمل تعبئة المهندس بياناته الكاملة (الاسم وعنوان
        /// المكتب) كما في عقد الترخيص، أم الأساسية كما في
        /// عقد الإشراف؟ القيمة كما كانت في كل نموذج حرفيًا.
        /// </summary>
        protected abstract bool EngineerAutoFillFull { get; }

        // يُستدعى بعد التحميل/فتح العقد القائم: بذر حماية القائم ثم تفعيل الاختيار
        protected void SetupAutoFill(bool existingContract)
        {
            if (existingContract)
            {
                _autoFill.SeedExisting(_autoFillFields.Select(
                    pair => new KeyValuePair<string, string?>(
                        pair.Key, pair.Value.Text)));
            }
            ClientComboBox.SelectionChanged +=
                ClientComboBox_SelectionChanged;
            EngineerComboBox.SelectionChanged +=
                EngineerComboBox_SelectionChanged;
            _suppressAutoFill = false;
        }

        private void ClientComboBox_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_suppressAutoFill) return;
            if (ClientComboBox.SelectedItem is Client client)
                ApplyAutoFills(ContractAutoFillLogic.ClientFills(client),
                    ClientAutoFillNoticeText, "العميل", force: false);
            else
                // إلغاء الاختيار يمسح ما عبّأه النظام وحده؛
                // المعدّل يدويًا/القائم يبقى
                ApplyAutoFills(ContractAutoFillLogic.EmptyClientFills(),
                    ClientAutoFillNoticeText, "العميل",
                    force: false, clearing: true);
        }

        private void EngineerComboBox_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_suppressAutoFill) return;
            if (EngineerComboBox.SelectedItem is Engineer engineer)
                ApplyAutoFills(ContractAutoFillLogic.EngineerFills(
                        engineer, EngineerAutoFillFull),
                    EngineerAutoFillNoticeText, "المهندس", force: false);
            else
                ApplyAutoFills(ContractAutoFillLogic.EmptyEngineerFills(
                        EngineerAutoFillFull),
                    EngineerAutoFillNoticeText, "المهندس",
                    force: false, clearing: true);
        }

        /// <summary>
        /// كتابة نتائج التعبئة في الحقول وتنبيه واحد بلا إدخال زائد:
        /// ما عُبئ، أو ما احتُفظ به لأنه يدوي/من العقد القائم.
        /// التحديث الصريح (force) يطلب تأكيدًا واحدًا قبل أي طغيان.
        /// </summary>
        protected void ApplyAutoFills(IReadOnlyList<ContractFieldFill> fills,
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
    }

    /// <summary>قسم عقد مشترك بلون تمييز النموذج (إشراف/ترخيص).</summary>
    public abstract class ContractSectionBase : UserControl
    {
        public static readonly DependencyProperty AccentBrushProperty =
            DependencyProperty.Register(nameof(AccentBrush),
                typeof(Brush), typeof(ContractSectionBase));
        public Brush? AccentBrush
        {
            get => (Brush?)GetValue(AccentBrushProperty);
            set => SetValue(AccentBrushProperty, value);
        }
    }

    /// <summary>ترويسة نموذج العقد المشتركة (لون/أيقونة/عنوان).</summary>
    public partial class ContractHeaderSection : ContractSectionBase
    {
        public ContractHeaderSection() => InitializeComponent();


        public static readonly DependencyProperty SubtitleBrushProperty =
            DependencyProperty.Register(nameof(SubtitleBrush),
                typeof(Brush), typeof(ContractHeaderSection));
        public Brush? SubtitleBrush
        {
            get => (Brush?)GetValue(SubtitleBrushProperty);
            set => SetValue(SubtitleBrushProperty, value);
        }

        public static readonly DependencyProperty IconProperty =
            DependencyProperty.Register(nameof(Icon),
                typeof(string), typeof(ContractHeaderSection));
        public string? Icon
        {
            get => (string?)GetValue(IconProperty);
            set => SetValue(IconProperty, value);
        }

        public static readonly DependencyProperty HeaderTitleProperty =
            DependencyProperty.Register(nameof(HeaderTitle),
                typeof(string), typeof(ContractHeaderSection));
        public string? HeaderTitle
        {
            get => (string?)GetValue(HeaderTitleProperty);
            set => SetValue(HeaderTitleProperty, value);
        }
    }

    /// <summary>قسم رقم العقد وتاريخه المشترك.</summary>
    public partial class ContractNumberDateSection : UserControl
    {
        public ContractNumberDateSection() => InitializeComponent();

        public TextBox ContractNumberTextBoxControl =>
            ContractNumberTextBox;
        public DatePicker ContractDatePickerControl =>
            ContractDatePicker;
    }

    /// <summary>قسم معلومات العميل (الطرف الأول) المشترك.</summary>
    public partial class ContractClientSection : ContractSectionBase
    {
        public ContractClientSection() => InitializeComponent();


        public ComboBox ClientComboBoxControl => ClientComboBox;
        public TextBlock ClientAutoFillNoticeTextControl =>
            ClientAutoFillNoticeText;

        public event EventHandler<RoutedEventArgs>?
            LoadClientDataRequested;

        private void LoadClientDataButton_Click(
            object sender, RoutedEventArgs e) =>
            LoadClientDataRequested?.Invoke(this, e);
    }

    /// <summary>منتقي المهندس وزر تحديثه وتنبيه تعبئته المشترك.</summary>
    public partial class ContractEngineerPickerSection : ContractSectionBase
    {
        public ContractEngineerPickerSection() => InitializeComponent();


        public ComboBox EngineerComboBoxControl => EngineerComboBox;
        public TextBlock EngineerAutoFillNoticeTextControl =>
            EngineerAutoFillNoticeText;

        public event EventHandler<RoutedEventArgs>?
            LoadEngineerDataRequested;

        private void LoadEngineerDataButton_Click(
            object sender, RoutedEventArgs e) =>
            LoadEngineerDataRequested?.Invoke(this, e);
    }

    /// <summary>قسم الملاحظات وأزرار أسفل نموذج العقد المشترك.</summary>
    public partial class ContractNotesButtonsSection : UserControl
    {
        public ContractNotesButtonsSection() => InitializeComponent();

        public TextBox NotesTextBoxControl => NotesTextBox;
        public Button HomeButtonControl => HomeButton;
        public Button ExitButtonControl => ExitButton;
        public Button SaveContractButtonControl => SaveContractButton;

        public event EventHandler<RoutedEventArgs>? HomeRequested;
        public event EventHandler<RoutedEventArgs>? ExitRequested;
        public event EventHandler<RoutedEventArgs>? BackRequested;
        public event EventHandler<RoutedEventArgs>? SaveRequested;
        public event EventHandler<RoutedEventArgs>? CancelRequested;

        private void HomeButton_Click(object sender, RoutedEventArgs e) =>
            HomeRequested?.Invoke(this, e);
        private void ExitButton_Click(object sender, RoutedEventArgs e) =>
            ExitRequested?.Invoke(this, e);
        private void BackButton_Click(object sender, RoutedEventArgs e) =>
            BackRequested?.Invoke(this, e);
        private void SaveButton_Click(object sender, RoutedEventArgs e) =>
            SaveRequested?.Invoke(this, e);
        private void CancelButton_Click(object sender, RoutedEventArgs e) =>
            CancelRequested?.Invoke(this, e);
    }
}
