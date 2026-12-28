// FormDraftAutosave.cs
// تعميم مسودات النماذج: أي نموذج طويل يربط نفسه بسطر واحد
// فيُحفظ ما كتبه المستخدم تلقائيًا (بعد خمول قصير) في
// FormDraftStore، وعند فتح النموذج نفسه من جديد يُسأل قبل
// الاستعادة — انقطاع كهرباء أو إغلاق بالخطأ لا يضيّع
// إدخالًا طويلًا، ولا تُفرض مسودة قديمة على بيانات محمّلة.
//
// حدود FormDraftStore نفسها: لا قاعدة بيانات ولا مزامنة،
// لا حقول سرية/كلمات مرور، انتهاء بعد 7 أيام، حذف عند
// الحفظ الناجح (Clear) أو التجاهل الصريح. الحقول تُكتشف
// من الشجرة البصرية بالاسم: نص/قائمة/خانة اختيار/تاريخ،
// وتُستثنى خانات البحث والقراءة فقط. العودة للقيم الأصلية
// تحذف المسودة — لا «مسودة» مطابقة للمحفوظ أصلًا.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SimpleAccountingAppNew.Services.Entry;

namespace SimpleAccountingAppNew.Services
{
    public sealed class FormDraftAutosave
    {
        private readonly FrameworkElement _root;
        private readonly string _formKey;
        private readonly Func<string> _entityKey;
        private readonly Func<int> _userKey;
        private readonly FormDraftStore _store;
        private readonly DispatcherTimer _timer;
        private Dictionary<string, string> _initial = new();
        private bool _restoring;
        private bool _cleared;

        private FormDraftAutosave(
            FrameworkElement root, string formKey,
            Func<string> entityKey, Func<int> userKey,
            FormDraftStore? store)
        {
            _root = root;
            _formKey = formKey;
            _entityKey = entityKey;
            _userKey = userKey;
            _store = store ?? new FormDraftStore();
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(800)
            };
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                SaveNow();
            };
        }

        /// <summary>
        /// ربط نموذج بالمسودة التلقائية. يُستدعى بعد اكتمال
        /// تحميل/تعبئة النموذج (Loaded) حتى تكون اللقطة
        /// الأصلية هي القيم المحمّلة لا الفارغة. يعيد null
        /// إن لم يكن هناك مستخدم معروف — مسودة بلا صاحب لا تُحفظ.
        /// </summary>
        public static FormDraftAutosave? Attach(
            FrameworkElement root, string formKey,
            Func<string> entityKey, Func<int>? userKey = null,
            FormDraftStore? store = null)
        {
            var autosave = new FormDraftAutosave(
                root, formKey, entityKey,
                userKey ?? (() => CurrentUser.LoggedInUser?.Id ?? 0),
                store);
            if (autosave._userKey() <= 0)
                return null;
            autosave._initial = autosave.Snapshot();
            autosave.OfferRestore();
            autosave.HookChanges();
            return autosave;
        }

        /// <summary>
        /// تعميم المسودة على نافذة نموذج بسطر واحد: ربط بعد
        /// اكتمال التحميل/التعبئة (أو بفعل الربط اليدوي
        /// المعاد إن كانت التعبئة غير متزامنة)، وحفظ فوري عند الإغلاق
        /// بلا حفظ، وحذف عند إغلاق بنتيجة حفظ ناجحة
        /// (DialogResult=true) — فلا مسودة تنجو من حفظها ولا
        /// إدخال يضيع بإغلاق بالخطأ. مفتاح الكيان يجب أن
        /// يميز السجل (رقم/معرّف) حتى لا تختلط مسودتان.
        /// </summary>
        /// <returns>فعل الربط اليدوي عند اكتمال تعبئة غير متزامنة.</returns>
        public static Action AttachToWindow(
            Window window, string formKey, Func<string> entityKey,
            bool attachOnLoaded = true)
        {
            FormDraftAutosave? autosave = null;
            void AttachOnce() =>
                autosave ??= Attach(window, formKey, entityKey);
            // بلا attachOnLoaded ينتظر الربط فعلَ المستدعي
            // بعد تعبئته غير المتزامنة، لا لقطة مبكرة فارغة.
            if (attachOnLoaded)
                window.Loaded += (_, _) => AttachOnce();
            window.Closing += (_, _) =>
            {
                if (autosave is null)
                    return;
                if (window.DialogResult == true)
                    autosave.Clear();
                else
                    autosave.SaveNow();
            };
            return AttachOnce;
        }

        /// <summary>حفظ ناجح أو تجاهل صريح: المسودة انتهت مهمتها.</summary>
        public void Clear()
        {
            _cleared = true;
            _timer.Stop();
            try
            {
                _store.Delete(_formKey, _entityKey(), _userKey());
            }
            catch (Exception ex)
            {
                App.LogException(ex, "FormDraftAutosave.Clear");
            }
        }

        /// <summary>حفظ فوري (عند الإغلاق مثلًا) بدل انتظار الخمول.</summary>
        public void SaveNow()
        {
            if (_cleared || _restoring || _userKey() <= 0)
                return;
            try
            {
                var snapshot = Snapshot();
                if (Same(snapshot, _initial)
                    || snapshot.Values.All(string.IsNullOrWhiteSpace))
                {
                    _store.Delete(_formKey, _entityKey(), _userKey());
                    return;
                }
                _store.Save(_formKey, _entityKey(), _userKey(), snapshot);
            }
            catch (Exception ex)
            {
                // المسودة شبكة أمان لا شرط عمل: فشلها يُسجَّل
                // ولا يكسر الكتابة في النموذج.
                App.LogException(ex, "FormDraftAutosave.Save");
            }
        }

        private void OfferRestore()
        {
            FormDraftResult result;
            try
            {
                result = _store.TryLoad(
                    _formKey, _entityKey(), _userKey());
            }
            catch (Exception ex)
            {
                App.LogException(ex, "FormDraftAutosave.Load");
                return;
            }
            if (result.Lookup != FormDraftLookup.Found
                || result.Draft == null
                || Same(new Dictionary<string, string>(
                        result.Draft.Fields), _initial))
                return;

            string when = ArabicDate.FormatWithTime(
                result.Draft.SavedAtUtc.ToLocalTime());
            bool restore = SafeConfirm.Ask(
                Window.GetWindow(_root),
                $"وجدت مسودة غير محفوظة لهذا النموذج من {when}. "
                + "استعادتها ستملأ الحقول بما كتبته آخر مرة، "
                + "ولن يُحفظ شيء في قاعدة البيانات إلا بزر الحفظ.",
                "مسودة غير محفوظة",
                yesText: "نعم، استعد المسودة",
                noText: "لا، تجاهلها");
            if (!restore)
            {
                Clear();
                _cleared = false; // التجاهل يمسح القديمة فقط
                return;
            }
            _restoring = true;
            try
            {
                Apply(result.Draft.Fields);
            }
            finally
            {
                _restoring = false;
            }
        }

        private void HookChanges()
        {
            void Changed(object? sender, RoutedEventArgs e)
            {
                if (_restoring || _cleared)
                    return;
                _timer.Stop();
                _timer.Start();
            }
            _root.AddHandler(TextBox.TextChangedEvent,
                new TextChangedEventHandler(Changed), true);
            _root.AddHandler(
                System.Windows.Controls.Primitives.Selector
                    .SelectionChangedEvent,
                new SelectionChangedEventHandler(Changed), true);
            _root.AddHandler(
                System.Windows.Controls.Primitives.ToggleButton
                    .CheckedEvent,
                new RoutedEventHandler(Changed), true);
            _root.AddHandler(
                System.Windows.Controls.Primitives.ToggleButton
                    .UncheckedEvent,
                new RoutedEventHandler(Changed), true);
            _root.AddHandler(DatePicker.SelectedDateChangedEvent,
                new EventHandler<SelectionChangedEventArgs>(
                    (s, e) => Changed(s, e)), true);
        }

        private Dictionary<string, string> Snapshot()
        {
            var fields = new Dictionary<string, string>();
            foreach (var element in Descendants(_root))
            {
                switch (element)
                {
                    case TextBox box when IsDraftField(box):
                        fields["T:" + box.Name] = box.Text;
                        break;
                    case ComboBox combo when IsDraftField(combo):
                        fields["C:" + combo.Name] =
                            combo.SelectedValue?.ToString()
                            ?? combo.Text;
                        break;
                    case CheckBox check when IsDraftField(check):
                        fields["K:" + check.Name] =
                            check.IsChecked == true ? "1" : "0";
                        break;
                    case RadioButton radio when IsDraftField(radio):
                        // تغيير راديو وحده كان يطلق الحفظ ثم
                        // لا يُلتقط في اللقطة، فتضيع الاستعادة
                        fields["R:" + radio.Name] =
                            radio.IsChecked == true ? "1" : "0";
                        break;
                    case DatePicker picker when IsDraftField(picker):
                        fields["D:" + picker.Name] =
                            picker.SelectedDate.HasValue
                                ? DraftDateText(
                                    picker.SelectedDate.Value)
                                : string.Empty;
                        break;
                }
            }
            return fields;
        }

        private void Apply(IReadOnlyDictionary<string, string> fields)
        {
            foreach (var element in Descendants(_root))
            {
                switch (element)
                {
                    case TextBox box when IsDraftField(box)
                        && fields.TryGetValue("T:" + box.Name, out var text):
                        box.Text = text;
                        break;
                    case ComboBox combo when IsDraftField(combo)
                        && fields.TryGetValue("C:" + combo.Name, out var value):
                        // القيمة المحفوظة نص؛ قوائم المعرّفات
                        // الرقمية لا تطابق SelectedValue نصيًا،
                        // فنطابق العنصر بقيمة مسار الاختيار
                        // نفسه قبل الرجوع للنص الحر.
                        object? match = combo.Items.Cast<object>()
                            .FirstOrDefault(item =>
                                string.Equals(
                                    SelectedValueText(combo, item),
                                    value, StringComparison.Ordinal));
                        if (match is not null)
                            combo.SelectedItem = match;
                        else
                        {
                            combo.SelectedValue = value;
                            if (combo.SelectedItem == null)
                                combo.Text = value;
                        }
                        break;
                    case CheckBox check when IsDraftField(check)
                        && fields.TryGetValue("K:" + check.Name, out var flag):
                        check.IsChecked = flag == "1";
                        break;
                    case RadioButton radio when IsDraftField(radio)
                        && fields.TryGetValue("R:" + radio.Name, out var picked)
                        && picked == "1":
                        // تفعيل المختار فقط؛ إلغاء الباقي من
                        // مجموعة الراديو نفسها، لا نفرض false
                        // على مجموعة لم تُبنَ كاملة بعد
                        radio.IsChecked = true;
                        break;
                    case DatePicker picker when IsDraftField(picker)
                        && fields.TryGetValue("D:" + picker.Name, out var date)
                        && TryParseDraftDate(date, out var parsed):
                        picker.SelectedDate = parsed;
                        break;
                }
            }
        }


        /// <summary>تاريخ المسودة بصيغة ثابتة yyyy-MM-dd.</summary>
        internal static string DraftDateText(DateTime date) =>
            ArabicDate.Format(date);

        /// <summary>
        /// قراءة تاريخ المسودة بلا اعتماد على ثقافة الجهاز:
        /// الصيغة الثابتة أولًا، ثم invariant لأي مسودة قديمة.
        /// </summary>
        internal static bool TryParseDraftDate(
            string? text, out DateTime parsed)
        {
            parsed = default;
            return !string.IsNullOrWhiteSpace(text)
                && (DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd",
                        System.Globalization.CultureInfo
                            .InvariantCulture,
                        System.Globalization.DateTimeStyles.None,
                        out parsed)
                    || DateTime.TryParse(text,
                        System.Globalization.CultureInfo
                            .InvariantCulture,
                        System.Globalization.DateTimeStyles.None,
                        out parsed));
        }

        private static string? SelectedValueText(
            ComboBox combo, object item)
        {
            if (item is ComboBoxItem boxItem)
                return boxItem.Tag?.ToString()
                       ?? boxItem.Content?.ToString();
            if (!string.IsNullOrEmpty(combo.SelectedValuePath))
            {
                var property = item.GetType()
                    .GetProperty(combo.SelectedValuePath);
                return property?.GetValue(item)?.ToString();
            }
            return item.ToString();
        }

        private static bool IsDraftField(FrameworkElement element) =>
            !string.IsNullOrEmpty(element.Name)
            && !DirtyTracking.IsSearchBox(element.Name)
            && !FormDraftStore.IsSecretFieldName(element.Name)
            && element is not TextBox { IsReadOnly: true };

        private static bool Same(
            IReadOnlyDictionary<string, string> a,
            IReadOnlyDictionary<string, string> b) =>
            a.Count == b.Count
            && a.All(pair => b.TryGetValue(pair.Key, out var value)
                && value == pair.Value);

        private static IEnumerable<FrameworkElement> Descendants(
            DependencyObject node)
        {
            int children = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < children; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is FrameworkElement element)
                    yield return element;
                foreach (var nested in Descendants(child))
                    yield return nested;
            }
        }
    }
}
