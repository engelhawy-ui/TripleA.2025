// UnsavedChangesGuard.cs
// حارس التغييرات غير المحفوظة (بند 8): علَم متسخ مركزي واحد وحوار
// عربي واحد «حفظ / تجاهل / بقاء» عند التنقل (القائمة الجانبية
// والرئيسية عبر WindowStateService.Navigate) وعند زر X/إغلاق النافذة.
//
// النموذج الذي يريد الحماية ينفّذ IUnsavedChangesSource ويسجّل نفسه
// مرة واحدة بـ UnsavedChangesGuard.Register(this, this)، ويُسلّح
// DirtyTracker بعد انتهاء التحميل فقط حتى لا تُحسب تعبئة الحقول
// البرمجية تغييرًا، ويصفّر العلم بعد الحفظ الناجح.
//
// النماذج المحمية: العملاء، عقد الترخيص، عقد الإشراف، فواتير
// المشتريات، الشركاء (نموذج الشريك)، الموردون. حوارات الإضافة
// المشروطة (مرحلة/ملاحظة/يومية/مشروع موقع) غير محمية بعد عمدًا:
// حفظها يضبط DialogResult الذي يغلق الحوار بنفسه، فتوسيعها
// يحتاج مسار حفظ لا يغلق وتصميمًا لعودة النتيجة للمستدعي —
// يُعمل بطلب مستقل لا ارتجالًا هنا.
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SimpleAccountingAppNew.Controls;

// طبقة الواجهة (Views/Ui): محوّل WPF نقي — نُقل من Services/
// في موجة حدود الطبقات 2026-12-26. فضاء الاسم باقٍ كما هو
// مؤقتًا حتى لا تنكسر نقاط النداء؛ الحدّ بالمجلد لا بالاسم
// (docs/ARCHITECTURE-LAYERS.md).
namespace SimpleAccountingAppNew.Services
{
    /// <summary>اختيار المستخدم في حوار التغييرات غير المحفوظة.</summary>
    public enum UnsavedChangesChoice
    {
        /// <summary>حفظ ثم المغادرة (إن نجح الحفظ).</summary>
        Save,
        /// <summary>تجاهل التغييرات والمغادرة.</summary>
        Discard,
        /// <summary>البقاء في النموذج كما هو.</summary>
        Stay
    }

    /// <summary>
    /// منطق نقي بلا WPF، قابل للاختبار مباشرة: متى يظهر الحوار،
    /// ومتى يُسمح بالمغادرة بعد كل اختيار.
    /// </summary>
    public static class UnsavedChangesLogic
    {
        /// <summary>يظهر الحوار فقط عند وجود تغييرات ولم تُعتمد المغادرة بعد.</summary>
        public static bool ShouldPrompt(bool hasUnsavedChanges, bool leaveAlreadyApproved) =>
            hasUnsavedChanges && !leaveAlreadyApproved;

        /// <summary>
        /// هل يُسمح بالمغادرة؟ التجاهل دائمًا، والحفظ فقط إن نجح فعلًا
        /// ولم يبقَ شيء متسخًا، والبقاء أبدًا.
        /// </summary>
        public static bool AllowLeave(
            UnsavedChangesChoice choice, bool saveSucceeded, bool stillDirty) =>
            choice switch
            {
                UnsavedChangesChoice.Discard => true,
                UnsavedChangesChoice.Save => saveSucceeded && !stillDirty,
                _ => false
            };
    }

    /// <summary>
    /// علَم «متسخ» مركزي لنموذج واحد. لا يُحسب أي تغيير قبل Arm()
    /// (أي أثناء تعبئة الحقول عند التحميل)، وMarkClean() بعد الحفظ
    /// الناجح، وDisarm() عند الخروج من وضع الإضافة/التعديل أصلًا.
    /// </summary>
    public sealed class DirtyTracker
    {
        public bool IsArmed { get; private set; }
        public bool IsDirty { get; private set; }

        /// <summary>بدء التتبع من حالة نظيفة — يُستدعى بعد التحميل/دخول وضع التحرير.</summary>
        public void Arm()
        {
            IsArmed = true;
            IsDirty = false;
        }

        /// <summary>إيقاف التتبع وتصفير العلم (خروج من وضع التحرير/إلغاء/حفظ).</summary>
        public void Disarm()
        {
            IsArmed = false;
            IsDirty = false;
        }

        /// <summary>تسجيل تغيير — يُتجاهل تمامًا قبل التسليح.</summary>
        public void MarkDirty()
        {
            if (IsArmed)
                IsDirty = true;
        }

        /// <summary>تصفير العلم مع بقاء التتبع (بعد حفظ ناجح والبقاء في النموذج).</summary>
        public void MarkClean() => IsDirty = false;
    }

    /// <summary>
    /// عقد النموذج المحمي بالحارس. الحفظ يستدعي مسار الحفظ القائم نفسه
    /// في النموذج ويعيد نجاحه الحقيقي؛ والتجاهل يسترجع/يلغي التحرير
    /// بمسار الإلغاء القائم حتى لا تبقى كيانات معدّلة معلّقة تُحفظ
    /// لاحقًا بالصدفة.
    /// </summary>
    public interface IUnsavedChangesSource
    {
        bool HasUnsavedChanges { get; }

        /// <summary>اسم النموذج كما يظهر في نص الحوار، مثل «عقد الترخيص».</summary>
        string UnsavedChangesTitle { get; }

        /// <summary>حفظ بمسار النموذج القائم؛ true فقط إن حُفظ فعلًا وصُفّر العلم.</summary>
        Task<bool> SaveUnsavedChangesAsync();

        /// <summary>تجاهل التغييرات بمسار إلغاء النموذج القائم وتصفير العلم.</summary>
        void DiscardUnsavedChanges();
    }

    /// <summary>
    /// ربط تتبع التغييرات بنافذة عبر أحداث موجّهة (Routed Events)
    /// تلتقط حتى المحررات التي تُنشأ لاحقًا (خلايا DataGrid مثلًا):
    /// نص، اختيار ComboBox، خانات اختيار، تاريخ، كلمة مرور.
    /// تُستثنى خانات البحث (الاسم يحوي Search) والحقول للقراءة فقط
    /// (محسوبة برمجيًا) وتحديد القوائم/الجداول (ليس تعديل بيانات).
    /// </summary>
    public static class DirtyTracking
    {
        public static void Attach(Window window, DirtyTracker tracker)
        {
            window.AddHandler(TextBox.TextChangedEvent,
                new TextChangedEventHandler((_, e) =>
                {
                    // خانة بحث/فلتر ليست بيانات، ونص خانة قائمة قابلة
                    // للبحث بحثٌ أو اسم الاختيار المعروض — التغيير
                    // الحقيقي يصل بحدث اختيار القائمة نفسه، فلا
                    // يعلّم مجرد البحث في قائمة النموذجَ متسخًا زورًا.
                    if (e.OriginalSource is TextBox box &&
                        !box.IsReadOnly && !IsSearchBox(box.Name) &&
                        FindAncestorComboBox(box) == null)
                        tracker.MarkDirty();
                }), handledEventsToo: true);

            window.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,
                new SelectionChangedEventHandler((_, e) =>
                {
                    // ComboBox فقط: تحديد صف في جدول/قائمة ليس تعديلًا.
                    // أثناء جلسة بحث قائمة أو استعادة اختيارها المطبق
                    // لا تغيير بيانات، واختيار العنصر نفسه ليس تغييرًا.
                    if (e.OriginalSource is ComboBox combo &&
                        !IsSearchBox(combo.Name) &&
                        !SearchableComboBox.ShouldSuppressDirtyTracking(combo) &&
                        !SameSelection(e))
                        tracker.MarkDirty();
                }), handledEventsToo: true);

            window.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent,
                new RoutedEventHandler((_, e) =>
                {
                    // CheckBox/RadioButton فقط: زر فتح قائمة ComboBox
                    // الداخلي ToggleButton أيضًا ولا يعني تغيير بيانات،
                    // وخانة فلتر/بحث ليست بيانات نموذج
                    if (e.OriginalSource is CheckBox or RadioButton &&
                        e.OriginalSource is FrameworkElement element &&
                        !IsSearchBox(element.Name))
                        tracker.MarkDirty();
                }), handledEventsToo: true);
            window.AddHandler(System.Windows.Controls.Primitives.ToggleButton.UncheckedEvent,
                new RoutedEventHandler((_, e) =>
                {
                    if (e.OriginalSource is CheckBox or RadioButton &&
                        e.OriginalSource is FrameworkElement element &&
                        !IsSearchBox(element.Name))
                        tracker.MarkDirty();
                }), handledEventsToo: true);

            window.AddHandler(DatePicker.SelectedDateChangedEvent,
                new EventHandler<SelectionChangedEventArgs>((_, e) =>
                {
                    if (e.OriginalSource is not DatePicker picker ||
                        !IsSearchBox(picker.Name))
                        tracker.MarkDirty();
                }),
                handledEventsToo: true);

            window.AddHandler(PasswordBox.PasswordChangedEvent,
                new RoutedEventHandler((_, _) => tracker.MarkDirty()),
                handledEventsToo: true);
        }

        /// <summary>عنصر بحث/فلتر قائمة لا بيانات نموذج — بالاسم عربيًا أو إنجليزيًا.</summary>
        internal static bool IsSearchBox(string? name) =>
            !string.IsNullOrEmpty(name) &&
            (name.Contains("Search", StringComparison.OrdinalIgnoreCase)
             || name.Contains("Filter", StringComparison.OrdinalIgnoreCase)
             || name.Contains("بحث")
             || name.Contains("فلتر"));

        private static ComboBox? FindAncestorComboBox(DependencyObject node)
        {
            for (var current = VisualTreeHelper.GetParent(node);
                 current != null;
                 current = VisualTreeHelper.GetParent(current))
            {
                if (current is ComboBox combo)
                    return combo;
            }
            return null;
        }

        private static bool SameSelection(SelectionChangedEventArgs e) =>
            e.AddedItems.Count == 1 && e.RemovedItems.Count == 1 &&
            Equals(e.AddedItems[0], e.RemovedItems[0]);
    }

    /// <summary>
    /// الحارس المركزي: تسجيل النماذج، اعتراض الإغلاق (X/Close)،
    /// وتأكيد المغادرة قبل التنقل، والحوار العربي الواحد.
    /// </summary>
    public static class UnsavedChangesGuard
    {
        private sealed class Registration
        {
            public required IUnsavedChangesSource Source;
            public bool LeaveApproved;
            public bool Prompting;
            public bool Closed;
        }

        private static readonly ConditionalWeakTable<Window, Registration> Registrations = new();

        /// <summary>
        /// تسجيل نافذة محمية (مرة واحدة؛ التكرار بلا أثر). الاعتراض على
        /// Closing يغطي زر X وأي Close() برمجي وEsc الذي يغلق.
        /// </summary>
        public static void Register(Window window, IUnsavedChangesSource source)
        {
            // نافذة الـShell لا تُسجَّل أبدًا: محتواها يتبدل
            // داخلها، وتسجيل محتوى سابق عليها يترك مصدرًا قديمًا
            // يسأل عن صفحة غادرت ويسأل مرتين مع حارس الـShell
            // نفسه. حارس الـShell يسأل المحتوى الحالي صراحة عبر
            // ConfirmLeaveAsync(owner, source) أدناه.
            if (window.GetType().FullName
                == "SimpleAccountingAppNew.Views.Shell.ShellWindow")
                return;
            if (Registrations.TryGetValue(window, out _))
                return;

            var registration = new Registration { Source = source };
            Registrations.Add(window, registration);

            window.Closing += (_, e) =>
            {
                // اعتماد مغادرة أحادي الاستعمال: يُستهلك ويُصفَّر
                // هنا حتى لو ألغى معالج آخر هذا الإغلاق، فلا يبقى
                // مسلَّحًا فيبتلع سؤال تغييرات لاحقة بصمت.
                if (registration.LeaveApproved)
                {
                    registration.LeaveApproved = false;
                    return;
                }
                if (!UnsavedChangesLogic.ShouldPrompt(
                        source.HasUnsavedChanges, leaveAlreadyApproved: false))
                    return;

                // لا نستطيع الانتظار داخل Closing: نلغي الإغلاق الآن،
                // ونسأل، ثم نغلق من جديد إن اختار الحفظ/التجاهل.
                e.Cancel = true;
                if (registration.Prompting)
                    return;
                _ = PromptThenCloseAsync(window, registration);
            };

            window.Closed += (_, _) => registration.Closed = true;
        }

        /// <summary>هل النافذة مسجلة ولديها تغييرات غير محفوظة الآن؟</summary>
        public static bool HasUnsavedChanges(Window? window) =>
            window != null &&
            Registrations.TryGetValue(window, out Registration? registration) &&
            registration.Source.HasUnsavedChanges;

        /// <summary>
        /// تأكيد المغادرة قبل تنقل/خروج: true يعني امضِ (لا تغييرات، أو
        /// حُفظت، أو تُجاهلت)، وfalse يعني ابقَ كما أنت.
        /// </summary>
        public static async Task<bool> ConfirmLeaveAsync(Window? window)
        {
            if (window == null ||
                !Registrations.TryGetValue(window, out Registration? registration) ||
                !UnsavedChangesLogic.ShouldPrompt(
                    registration.Source.HasUnsavedChanges, leaveAlreadyApproved: false))
                return true;

            if (registration.Prompting)
                return false;

            registration.Prompting = true;
            try
            {
                return await ResolveChoiceAsync(window, registration);
            }
            catch (Exception ex) when (
                WindowClosingLogic.IsBenignClosingException(ex))
            {
                // النافذة تُغلق أصلًا (حوار الاختيار اصطدم بإغلاقها):
                // لا مغادرة جديدة تُعتمد من هنا، والإغلاق الجاري
                // يكمل بنفسه. خطأ حقيقي يصعد لمن يلاحظه (التنقل).
                App.LogException(ex, "UnsavedChangesGuard.ConfirmLeave");
                return false;
            }
            finally
            {
                registration.Prompting = false;
            }
        }

        /// <summary>
        /// تأكيد مغادرة مصدر صريح بمالك حوار معين (محتوى Shell
        /// الحالي): نفس الحوار العربي الواحد ونفس منطق
        /// الحفظ/التجاهل، بلا تسجيل على نافذة وبلا مصدر قديم.
        /// </summary>
        public static async Task<bool> ConfirmLeaveAsync(
            Window owner, IUnsavedChangesSource source)
        {
            if (!UnsavedChangesLogic.ShouldPrompt(
                    source.HasUnsavedChanges, leaveAlreadyApproved: false))
                return true;
            UnsavedChangesChoice choice =
                ShowChoiceDialog(owner, source.UnsavedChangesTitle);
            switch (choice)
            {
                case UnsavedChangesChoice.Discard:
                    source.DiscardUnsavedChanges();
                    return UnsavedChangesLogic.AllowLeave(
                        choice, saveSucceeded: false,
                        source.HasUnsavedChanges);
                case UnsavedChangesChoice.Save:
                    bool saved = await source.SaveUnsavedChangesAsync();
                    return UnsavedChangesLogic.AllowLeave(
                        choice, saved, source.HasUnsavedChanges);
                default:
                    return false;
            }
        }

        private static async Task PromptThenCloseAsync(
            Window window, Registration registration)
        {
            registration.Prompting = true;
            try
            {
                if (await ResolveChoiceAsync(window, registration) &&
                    !registration.Closed)
                {
                    registration.LeaveApproved = true;
                    try
                    {
                        // أثناء انتظار الحفظ قد تكون النافذة أُغلقت
                        // بتنقل آخر: إغلاقها الثاني نجاح لا خطأ،
                        // ولا يصل استثناؤه غير ملاحظ (هذه المهمة
                        // لا ينتظرها أحد).
                        SafeWindowOps.TryClose(window);
                    }
                    finally
                    {
                        // يُصفَّر دائمًا: إن أُلغي الإغلاق من معالج
                        // آخر عاد السؤال عند المحاولة التالية
                        registration.LeaveApproved = false;
                    }
                }
            }
            catch (Exception ex)
            {
                // مهمة لا منتظر لها: تُلاحظ هنا كلها. غير المؤذي
                // (إغلاق جارٍ) سجل فقط، والحقيقي يُعرض للمستخدم.
                App.LogException(ex, "UnsavedChangesGuard.PromptThenClose");
                if (!WindowClosingLogic.IsBenignClosingException(ex))
                    ArabicError.Show(null, "إغلاق النافذة", ex,
                        "خطأ في البرنامج");
            }
            finally
            {
                registration.Prompting = false;
            }
        }

        private static async Task<bool> ResolveChoiceAsync(
            Window window, Registration registration)
        {
            IUnsavedChangesSource source = registration.Source;
            UnsavedChangesChoice choice =
                ShowChoiceDialog(window, source.UnsavedChangesTitle);

            switch (choice)
            {
                case UnsavedChangesChoice.Discard:
                    source.DiscardUnsavedChanges();
                    return UnsavedChangesLogic.AllowLeave(
                        choice, saveSucceeded: false, source.HasUnsavedChanges);

                case UnsavedChangesChoice.Save:
                    bool saved = await source.SaveUnsavedChangesAsync();
                    // لا اعتماد مغادرة دائم هنا: الحفظ الناجح يصفّر
                    // العلم بنفسه، وأي تعديل لاحق يجب أن يُسأل عنه
                    // من جديد إن لم تتم المغادرة فعلًا.
                    return UnsavedChangesLogic.AllowLeave(
                        choice, saved, source.HasUnsavedChanges);

                default:
                    return false;
            }
        }

        /// <summary>
        /// الحوار العربي الواحد (RTL): حفظ / تجاهل التغييرات / بقاء.
        /// التركيز الابتدائي على «بقاء» حتى لا يضيع شيء بضغطة Enter
        /// عابرة، وEsc = بقاء.
        /// </summary>
        internal static UnsavedChangesChoice ShowChoiceDialog(
            Window owner, string formTitle)
        {
            var choice = UnsavedChangesChoice.Stay;

            var dialog = new Window
            {
                Title = "تغييرات غير محفوظة",
                FlowDirection = FlowDirection.RightToLeft,
                Width = 460,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = owner,
                ShowInTaskbar = false,
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceBrush")
            };

            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock
            {
                Text = $"لديك تغييرات غير محفوظة في {formTitle}.",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });
            panel.Children.Add(new TextBlock
            {
                Text = "هل تريد حفظها قبل المغادرة، أم تجاهلها، أم البقاء لمتابعة التعديل؟",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            });

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left
            };

            Button MakeButton(string text, UnsavedChangesChoice value, bool isDefault)
            {
                var button = new Button
                {
                    Content = text,
                    MinWidth = 110,
                    Height = 36,
                    Margin = new Thickness(0, 0, 10, 0),
                    FontSize = 14,
                    IsDefault = isDefault,
                    IsCancel = value == UnsavedChangesChoice.Stay
                };
                button.Click += (_, _) =>
                {
                    choice = value;
                    dialog.DialogResult = true;
                };
                return button;
            }

            Button stayButton = MakeButton("بقاء", UnsavedChangesChoice.Stay, isDefault: true);
            buttons.Children.Add(MakeButton("حفظ", UnsavedChangesChoice.Save, isDefault: false));
            buttons.Children.Add(MakeButton("تجاهل التغييرات", UnsavedChangesChoice.Discard, isDefault: false));
            buttons.Children.Add(stayButton);
            panel.Children.Add(buttons);
            dialog.Content = panel;

            dialog.Loaded += (_, _) => stayButton.Focus();
            dialog.ShowDialog();
            return choice;
        }
    }
}
