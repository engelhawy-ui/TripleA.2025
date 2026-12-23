using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Controls
{
    /// <summary>
    /// سلوك ملحق واحد لبحث القوائم الطويلة بالكتابة (بند 12)، يُفعَّل
    /// في XAML بـ controls:SearchableComboBox.IsSearchable="True" على
    /// أي ComboBox قائمته عميل/مورد/موظف/مشروع/عقد طويلة، بدل نسخ
    /// منطق فلترة محلي في كل صفحة (كان في حسابات العملاء وكشف حساب
    /// المورد فقط، وبلا تطبيع عربي). القوائم القصيرة الثابتة
    /// (نوع/حالة/طريقة دفع) لا تُفعَّل عليها فتبقى غير قابلة للتحرير،
    /// وقوائم النص الحر (فئة/طريقة دفع مصروف الموقع) لا تُفعَّل حتى
    /// لا يُستبدل النص الحر باسم اختيار عند مغادرة الخانة.
    ///
    /// الضمانات:
    /// - القائمة قابلة للتحرير والكتابة تُفلتر فورًا بتطبيع عربي
    ///   (SearchableComboLogic) على اسم العرض + SearchPaths إن حُددت
    ///   (كود العميل/رقم القطعة/الهاتف مثلًا).
    /// - الاختيار المطبق لا يُصفَّر أثناء البحث: عند أول حرف تُعلَّق
    ///   روابط SelectedItem/SelectedValue مؤقتًا (قبل أن يمسها WPF
    ///   بنص لا يطابق عنصرًا) ويبقى العنصر المطبق داخل عرض الفلترة،
    ///   فلا يصل null إلى الـ ViewModel ولا يختفي كشف/بيانات مطبقة.
    /// - اختيار عنصر من القائمة يثبّته ويكتب اسمه في الخانة ويعيد
    ///   القائمة كاملة للفتحة التالية؛ ومغادرة الخانة بلا اختيار
    ///   جديد تستعيد اسم الاختيار المطبق بدل نص بحث لا يطابق شيئًا.
    /// - الفلترة على عرض (ListCollectionView) خاص بهذه القائمة فوق
    ///   لقطة من عناصرها، لا على العرض الافتراضي المشترك للمجموعة
    ///   حتى لا تتأثر قوائم/جداول أخرى مربوطة بنفس المجموعة، وتُستعاد
    ///   ItemsSource الأصلية (ورابطها إن وجد) عند التثبيت.
    /// يعتمد على قالب ComboBoxStyle المركزي في App.xaml (فيه
    /// PART_EditableTextBox ظاهر — إصلاح v02.14.05)؛ إن لم يكن للقائمة
    /// Style يُطبَّق المركزي تلقائيًا عند التفعيل.
    /// </summary>
    public static class SearchableComboBox
    {
        public static readonly DependencyProperty IsSearchableProperty =
            DependencyProperty.RegisterAttached(
                "IsSearchable", typeof(bool), typeof(SearchableComboBox),
                new PropertyMetadata(false, OnIsSearchableChanged));

        public static bool GetIsSearchable(ComboBox combo) =>
            (bool)combo.GetValue(IsSearchableProperty);

        public static void SetIsSearchable(ComboBox combo, bool value) =>
            combo.SetValue(IsSearchableProperty, value);

        /// <summary>
        /// خصائص إضافية تُبحث بجانب اسم العرض، مفصولة بفواصل
        /// (مثال عميل: "ClientCode,PieceNumber,PhoneNumber").
        /// </summary>
        public static readonly DependencyProperty SearchPathsProperty =
            DependencyProperty.RegisterAttached(
                "SearchPaths", typeof(string), typeof(SearchableComboBox),
                new PropertyMetadata(null));

        public static string? GetSearchPaths(ComboBox combo) =>
            (string?)combo.GetValue(SearchPathsProperty);

        public static void SetSearchPaths(ComboBox combo, string? value) =>
            combo.SetValue(SearchPathsProperty, value);

        /// <summary>
        /// إبقاء أول عنصر ظاهرًا دائمًا مهما كان نص البحث
        /// (اختيار «كل العملاء»/«جميع المهندسين» في قوائم الفلاتر).
        /// </summary>
        public static readonly DependencyProperty PinFirstItemProperty =
            DependencyProperty.RegisterAttached(
                "PinFirstItem", typeof(bool), typeof(SearchableComboBox),
                new PropertyMetadata(false));

        public static bool GetPinFirstItem(ComboBox combo) =>
            (bool)combo.GetValue(PinFirstItemProperty);

        public static void SetPinFirstItem(ComboBox combo, bool value) =>
            combo.SetValue(PinFirstItemProperty, value);

        private static readonly DependencyProperty StateProperty =
            DependencyProperty.RegisterAttached(
                "State", typeof(State), typeof(SearchableComboBox),
                new PropertyMetadata(null));

        private sealed class State
        {
            public bool Guard;
            public bool SessionActive;
            public bool SuppressDirtyEvents;
            public bool Picked;
            // اختيار تلقائي لأن البحث ضاق لتطابق وحيد: يُلغى إن
            // اتسع البحث مجددًا، بخلاف اختيار المستخدم الصريح
            public bool AutoUnique;
            public object? Committed;
            public object? Pending;
            public object? Pinned;
            public List<object> Snapshot = new();
            public ListCollectionView? View;
            public IEnumerable? OriginalItemsSource;
            public BindingBase? ItemsSourceBinding;
            public BindingBase? SelectedItemBinding;
            public BindingBase? SelectedValueBinding;
        }

        /// <summary>
        /// هل أحداث هذه القائمة الآن بحثٌ أو استعادة اختيار مطبق،
        /// لا تغيير بيانات؟ حارس التغييرات يتجاهلها حتى لا يعلّم
        /// مجرد البحث في قائمة النموذجَ متسخًا زورًا؛ اختيار عنصر
        /// جديد فعلًا يصل بحدث اختيار غير مكتم فيُحسب تغييرًا.
        /// </summary>
        public static bool ShouldSuppressDirtyTracking(ComboBox combo) =>
            GetIsSearchable(combo)
            && combo.GetValue(StateProperty) is State state
            && (state.SessionActive || state.SuppressDirtyEvents);

        private static State GetState(ComboBox combo)
        {
            if (combo.GetValue(StateProperty) is not State state)
            {
                state = new State();
                combo.SetValue(StateProperty, state);
            }
            return state;
        }

        private static void OnIsSearchableChanged(
            DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not ComboBox combo) return;
            if ((bool)e.NewValue)
            {
                combo.IsEditable = true;
                combo.StaysOpenOnEdit = true;
                combo.IsTextSearchEnabled = false;
                if (combo.Style == null
                    && Application.Current?.TryFindResource("ComboBoxStyle")
                        is Style central)
                    combo.Style = central;
                combo.PreviewTextInput += OnPreviewTextInput;
                combo.PreviewKeyDown += OnPreviewKeyDown;
                combo.AddHandler(TextBoxBase.TextChangedEvent,
                    new TextChangedEventHandler(OnTextChanged));
                combo.SelectionChanged += OnSelectionChanged;
                combo.DropDownClosed += OnDropDownClosed;
                combo.LostKeyboardFocus += OnLostKeyboardFocus;
                combo.GotKeyboardFocus += OnGotKeyboardFocus;
                combo.Unloaded += OnUnloaded;
            }
            else
            {
                var state = GetState(combo);
                if (state.SessionActive)
                    Commit(combo, state, state.Picked ? state.Pending : state.Committed);
                combo.PreviewTextInput -= OnPreviewTextInput;
                combo.PreviewKeyDown -= OnPreviewKeyDown;
                combo.RemoveHandler(TextBoxBase.TextChangedEvent,
                    new TextChangedEventHandler(OnTextChanged));
                combo.SelectionChanged -= OnSelectionChanged;
                combo.DropDownClosed -= OnDropDownClosed;
                combo.LostKeyboardFocus -= OnLostKeyboardFocus;
                combo.GotKeyboardFocus -= OnGotKeyboardFocus;
                combo.Unloaded -= OnUnloaded;
            }
        }

        // أول حرف يُكتب: ابدأ جلسة البحث قبل أن يغيّر WPF الاختيار
        // بنص لا يطابق عنصرًا، حتى تُعلَّق الروابط وهي سليمة.
        private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (sender is ComboBox combo)
                BeginSession(combo, GetState(combo));
        }

        private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not ComboBox combo) return;
            var state = GetState(combo);
            switch (e.Key)
            {
                case Key.Back:
                case Key.Delete:
                    BeginSession(combo, state);
                    break;
                case Key.Enter when state.SessionActive:
                    // Enter يثبّت المختار/التطابق الوحيد الآن بدل
                    // انتظار مغادرة الخانة
                    Commit(combo, state,
                        state.Picked ? state.Pending : state.Committed);
                    e.Handled = true;
                    break;
                case Key.Escape when state.SessionActive:
                    // إلغاء البحث: استعادة الاختيار المطبق واسمه
                    Commit(combo, state, state.Committed);
                    e.Handled = true;
                    break;
            }
        }

        private static void OnTextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not ComboBox combo) return;
            var state = GetState(combo);
            if (state.Guard) return;
            if (!state.SessionActive)
            {
                // لصق من قائمة السياق مثلًا: لا PreviewTextInput قبله.
                // ابدأ الجلسة الآن إن كان التركيز داخل الخانة والنص
                // ليس اسم الاختيار الحالي (حدث اختيار كتب الاسم).
                if (!combo.IsKeyboardFocusWithin
                    || SearchableComboLogic.IsDisplayText(
                        combo.Text, DisplayText(combo, combo.SelectedItem)))
                    return;
                BeginSession(combo, state);
                if (!state.SessionActive) return;
            }
            ApplyFilter(combo, state);
        }

        private static void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is not ComboBox combo) return;
            var state = GetState(combo);
            if (state.Guard || !state.SessionActive) return;
            if (e.AddedItems.Count > 0)
            {
                // اختيار من القائمة (أو مطابقة تامة للنص المكتوب):
                // يُثبَّت عند إغلاق القائمة أو مغادرة الخانة
                state.Pending = e.AddedItems[0];
                state.Picked = true;
                state.AutoUnique = false;
            }
        }

        private static void OnDropDownClosed(object? sender, EventArgs e)
        {
            if (sender is not ComboBox combo) return;
            var state = GetState(combo);
            // إغلاق لعدم وجود نتائج أثناء الكتابة لا يثبّت ولا يمسح
            // نص البحث؛ التثبيت هنا فقط بعد اختيار فعلي من القائمة.
            if (state.SessionActive && state.Picked && combo.IsKeyboardFocusWithin)
                Commit(combo, state, state.Pending);
        }

        private static void OnLostKeyboardFocus(
            object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is not ComboBox combo) return;
            var state = GetState(combo);
            if (!state.SessionActive) return;
            if (e.NewFocus is DependencyObject next && IsDescendant(combo, next))
                return;
            // مغادرة الخانة: تثبيت المختار الجديد أو استعادة المطبق
            Commit(combo, state, state.Picked ? state.Pending : state.Committed);
        }

        private static void OnGotKeyboardFocus(
            object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is not ComboBox combo) return;
            if (e.OldFocus is DependencyObject old && IsDescendant(combo, old))
                return;
            // دخول الخانة من خارجها يحدد الاسم كله، فأول حرف يبدأ
            // بحثًا جديدًا بدل أن يُلصق بنهاية الاسم الحالي
            combo.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!combo.IsKeyboardFocusWithin) return;
                combo.ApplyTemplate();
                if (combo.Template?.FindName("PART_EditableTextBox", combo)
                    is TextBox editBox && editBox.Text.Length > 0)
                    editBox.SelectAll();
            }));
        }

        private static void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is not ComboBox combo) return;
            var state = GetState(combo);
            if (state.SessionActive)
                Commit(combo, state, state.Picked ? state.Pending : state.Committed);
        }

        private static void BeginSession(ComboBox combo, State state)
        {
            if (state.SessionActive || state.Guard) return;
            if (combo.ItemsSource == null) return; // عناصر مباشرة: لا فلترة

            state.Committed = combo.SelectedItem;
            state.Pending = null;
            state.Picked = false;
            state.AutoUnique = false;
            state.OriginalItemsSource = combo.ItemsSource;
            state.Snapshot = combo.ItemsSource.Cast<object>().ToList();
            state.Pinned = GetPinFirstItem(combo)
                ? state.Snapshot.FirstOrDefault()
                : null;
            state.ItemsSourceBinding = BindingOperations.GetBindingBase(
                combo, ItemsControl.ItemsSourceProperty);
            state.SelectedItemBinding = BindingOperations.GetBindingBase(
                combo, Selector.SelectedItemProperty);
            state.SelectedValueBinding = BindingOperations.GetBindingBase(
                combo, Selector.SelectedValueProperty);
            state.View = new ListCollectionView(state.Snapshot);
            state.SessionActive = true;

            state.Guard = true;
            try
            {
                // تعليق روابط الاختيار حتى لا يصل null مؤقت إلى
                // الـ ViewModel أثناء الكتابة، ثم عرض خاص بالفلترة
                // وإعادة الاختيار المطبق محليًا كما هو
                if (state.SelectedItemBinding != null)
                    BindingOperations.ClearBinding(combo, Selector.SelectedItemProperty);
                if (state.SelectedValueBinding != null)
                    BindingOperations.ClearBinding(combo, Selector.SelectedValueProperty);
                combo.ItemsSource = state.View;
                if (state.Committed != null)
                    combo.SelectedItem = state.Committed;
            }
            finally
            {
                state.Guard = false;
            }
        }

        private static void ApplyFilter(ComboBox combo, State state)
        {
            if (state.View == null) return;
            var rawText = combo.Text ?? string.Empty;
            var query = rawText.Trim();
            var keep = state.Picked ? state.Pending : state.Committed;
            var pinned = state.Pinned;

            var editBox = combo.Template?.FindName("PART_EditableTextBox", combo)
                as TextBox;
            int caret = editBox?.CaretIndex ?? rawText.Length;

            // تطابق وحيد يثبّت الاختيار المعروض نفسه (عيب حسابات
            // العملاء: رصيد وحركات معروضة وزر الكشف يقول اختر
            // العميل أولًا). اختيار صريح سابق لا يُستبدل تلقائيًا،
            // واتساع البحث بعد ضيقه يلغي التلقائي ويستعيد المطبق
            // حتى لا يبقى عرض عميل لا يطابق نص البحث الحالي.
            if (!state.Picked || state.AutoUnique)
            {
                var unique = SearchableComboLogic.UniqueMatch(
                    state.Snapshot, query,
                    item => SearchFields(combo, item),
                    item => DisplayText(combo, item),
                    pinned);
                if (unique != null)
                {
                    state.Pending = unique;
                    state.Picked = true;
                    state.AutoUnique = true;
                }
                else if (state.AutoUnique)
                {
                    state.Pending = null;
                    state.Picked = false;
                    state.AutoUnique = false;
                }
            }
            keep = state.Picked ? state.Pending : state.Committed;

            state.Guard = true;
            try
            {
                state.View.Filter = item =>
                    ReferenceEquals(item, pinned)
                    || ReferenceEquals(item, keep)
                    || SearchableComboLogic.Matches(query, SearchFields(combo, item));
                state.View.Refresh();
                // لا نضبط SelectedItem أثناء الكتابة: اقتران
                // Text/SelectedItem في ComboBox القابل للتحرير
                // كان سيستبدل نص البحث باسم العرض الكامل أو
                // يصفّر الاختيار عند إعادة النص. التطابق الوحيد
                // محجوز Pending ويُثبَّت عند مغادرة الخانة/Enter/
                // إغلاق القائمة، وصفحة الحسابات تحسمه أيضًا قبل
                // أي إجراء إن وصلها الضغط قبل التثبيت.
                if (!state.Picked && state.Committed == null
                         && combo.SelectedItem != null
                         && !ReferenceEquals(combo.SelectedItem, pinned))
                    combo.SelectedItem = null;
                // تحديث العرض/الاختيار قد يمس نص الخانة؛ أعده كما كُتب
                if (!string.Equals(combo.Text, rawText, StringComparison.Ordinal))
                    combo.Text = rawText;
                bool anyMatch = state.Snapshot.Any(item =>
                    ReferenceEquals(item, pinned)
                    || SearchableComboLogic.Matches(query, SearchFields(combo, item)));
                combo.IsDropDownOpen = anyMatch;
                if (editBox != null)
                    editBox.CaretIndex = Math.Min(caret, editBox.Text.Length);
            }
            finally
            {
                state.Guard = false;
            }
        }

        /// <summary>
        /// تثبيت اختيار (جديد أو المطبق المستعاد): استعادة مصدر
        /// العناصر وروابط الاختيار الأصلية، اختيار العنصر المكافئ
        /// في القائمة الحالية، وكتابة اسمه ظاهرًا في الخانة.
        /// </summary>
        private static void Commit(ComboBox combo, State state, object? chosen)
        {
            if (!state.SessionActive) return;
            state.SessionActive = false;
            // استعادة المطبق (أو إعادة اختيار العنصر نفسه) ليست
            // تغيير بيانات: تُكتم أحداثها عن حارس التغييرات،
            // واختيار عنصر جديد يبقى تغييرًا محسوبًا.
            state.SuppressDirtyEvents =
                !state.Picked || ReferenceEquals(state.Pending, state.Committed);
            state.Guard = true;
            try
            {
                // إن استبدل كود الصفحة المصدر/الروابط أثناء الجلسة
                // فلا نطغى على استبداله بما التقطناه عند بدايتها
                if (ReferenceEquals(combo.ItemsSource, state.View))
                {
                    if (state.ItemsSourceBinding != null)
                        BindingOperations.SetBinding(combo,
                            ItemsControl.ItemsSourceProperty, state.ItemsSourceBinding);
                    else
                        combo.ItemsSource = state.OriginalItemsSource;
                }
                if (state.SelectedItemBinding != null
                    && BindingOperations.GetBindingBase(
                        combo, Selector.SelectedItemProperty) == null)
                    BindingOperations.SetBinding(combo,
                        Selector.SelectedItemProperty, state.SelectedItemBinding);
                if (state.SelectedValueBinding != null
                    && BindingOperations.GetBindingBase(
                        combo, Selector.SelectedValueProperty) == null)
                    BindingOperations.SetBinding(combo,
                        Selector.SelectedValueProperty, state.SelectedValueBinding);

                var resolved = SearchableComboLogic.FindEquivalent(
                    combo.Items.Cast<object>(), chosen,
                    item => KeyOf(combo, item));
                combo.SelectedItem = resolved;
                combo.Text = DisplayText(combo, resolved) ?? string.Empty;
                combo.IsDropDownOpen = false;
            }
            finally
            {
                state.Guard = false;
                state.SuppressDirtyEvents = false;
                state.Picked = false;
                state.AutoUnique = false;
                state.Pending = null;
                state.Committed = null;
                state.Pinned = null;
                state.Snapshot = new List<object>();
                state.View = null;
                state.OriginalItemsSource = null;
                state.ItemsSourceBinding = null;
                state.SelectedItemBinding = null;
                state.SelectedValueBinding = null;
            }
        }

        private static string? DisplayText(ComboBox combo, object? item)
        {
            if (item == null) return null;
            if (item is ComboBoxItem comboItem)
                return comboItem.Content?.ToString();
            var path = !string.IsNullOrWhiteSpace(combo.DisplayMemberPath)
                ? combo.DisplayMemberPath
                : TextSearch.GetTextPath(combo);
            if (!string.IsNullOrWhiteSpace(path))
                return GetPathValue(item, path)?.ToString();
            return item.ToString();
        }

        private static string?[] SearchFields(ComboBox combo, object item)
        {
            var fields = new List<string?> { DisplayText(combo, item) };
            var paths = GetSearchPaths(combo);
            if (!string.IsNullOrWhiteSpace(paths))
            {
                foreach (var path in paths.Split(','))
                {
                    var trimmed = path.Trim();
                    if (trimmed.Length > 0)
                        fields.Add(GetPathValue(item, trimmed)?.ToString());
                }
            }
            return fields.ToArray();
        }

        private static object? KeyOf(ComboBox combo, object item)
        {
            if (item is ComboBoxItem comboItem)
                return comboItem.Tag;
            return string.IsNullOrWhiteSpace(combo.SelectedValuePath)
                ? null
                : GetPathValue(item, combo.SelectedValuePath);
        }

        private static readonly Dictionary<(Type, string), PropertyInfo?> PropertyCache
            = new();

        private static object? GetPathValue(object item, string path)
        {
            object? current = item;
            foreach (var part in path.Split('.'))
            {
                if (current == null) return null;
                var key = (current.GetType(), part);
                if (!PropertyCache.TryGetValue(key, out var property))
                {
                    property = current.GetType().GetProperty(part,
                        BindingFlags.Public | BindingFlags.Instance);
                    PropertyCache[key] = property;
                }
                if (property == null) return null;
                current = property.GetValue(current);
            }
            return current;
        }

        private static bool IsDescendant(DependencyObject ancestor, DependencyObject node)
        {
            for (DependencyObject? current = node; current != null;
                 current = VisualTreeHelper.GetParent(current))
            {
                if (ReferenceEquals(current, ancestor)) return true;
            }
            return false;
        }
    }
}
