using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// تاريخ بصيغة لا لبس فيها (بند 15): السنة أولًا ثم الشهر ثم اليوم
    /// بأرقام لاتينية ثابتة مهما كانت لغة الجهاز، فلا يختلط 03/04
    /// بين يوم/شهر وشهر/يوم.
    /// </summary>
    public static class ArabicDate
    {
        public static string Format(DateTime date)
            => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public static string FormatWithTime(DateTime date)
            => date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        public static string Format(DateTime? date)
            => date.HasValue ? Format(date.Value) : "—";

        // أسماء اليوم والشهر بالعربية المصرية صراحة مهما كانت لغة
        // الجهاز، مع إبقاء الأرقام لاتينية كسائر أرقام البرنامج:
        // ثقافة ar-EG وحدها قد تقلب الأرقام مشرقية (٠١٢) بحسب
        // إعدادات ويندوز، فتُنسخ ويُعطَّل استبدال الأرقام فيها.
        private static readonly CultureInfo ArabicNamesLatinDigits = Create();

        private static CultureInfo Create()
        {
            var culture = (CultureInfo)CultureInfo
                .GetCultureInfo("ar-EG").Clone();
            culture.NumberFormat.DigitSubstitution =
                DigitShapes.None;
            culture.NumberFormat.NativeDigits =
                new[] { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
            return culture;
        }

        /// <summary>«السبت، 19 ديسمبر 2026 20:58:46» بالعربية دائمًا.</summary>
        public static string FormatLongWithTime(DateTime date)
            => date.ToString("dddd، dd MMMM yyyy HH:mm:ss",
                ArabicNamesLatinDigits);
    }

    /// <summary>
    /// منطق التأكيد الآمن النقي (بند 15): الافتراضي دائمًا «لا»،
    /// وEnter وEscape وإغلاق النافذة من X كلها تعني «لا» — لا تنفيذ
    /// لحذف/إجراء خطر إلا بضغط زر «نعم» صراحة بالماوس أو التنقل
    /// إليه بالتاب ثم Enter عليه وهو مركّز.
    /// </summary>
    public static class SafeConfirmLogic
    {
        /// <summary>النتيجة عند Enter دون تنقّل لزر نعم.</summary>
        public const bool EnterMeansYes = false;
        /// <summary>النتيجة عند Escape أو إغلاق X.</summary>
        public const bool EscapeMeansYes = false;
        /// <summary>الزر الافتراضي المركّز عند الفتح هو «لا».</summary>
        public const bool DefaultIsYes = false;

        public static bool IsAffirmative(bool? dialogResult, bool yesClicked)
            => yesClicked && dialogResult == true;
    }

    /// <summary>
    /// تأكيد عربي آمن للحذف والتأكيدات الخطرة (بند 15) بدل
    /// MessageBox.YesNo الذي يجعل Enter = نعم وأزراره إنجليزية.
    /// زر «لا، إلغاء» هو الافتراضي (IsDefault) والمركّز عند الفتح
    /// وزر الإلغاء (IsCancel)، فـEnter وEscape وX كلها «لا».
    /// </summary>
    public static class SafeConfirm
    {
        public static bool Ask(
            Window? owner,
            string message,
            string title = "تأكيد",
            string yesText = "نعم، تنفيذ",
            string noText = "لا، إلغاء")
        {
            bool yesClicked = false;

            var messageText = new TextBlock
            {
                Text = message,
                FontSize = 15,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(20, 20, 20, 16)
            };

            var noButton = new Button
            {
                Content = noText,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(22, 9, 22, 9),
                Margin = new Thickness(0, 0, 10, 0),
                IsDefault = true,   // Enter = لا
                IsCancel = true,    // Escape = لا
                ToolTip = "الإلغاء هو الخيار الافتراضي الآمن (Enter أو Escape)"
            };
            var yesButton = new Button
            {
                Content = yesText,
                FontSize = 14,
                Padding = new Thickness(22, 9, 22, 9),
                Background = System.Windows.Media.Brushes.Firebrick,
                Foreground = System.Windows.Media.Brushes.White,
                ToolTip = "التنفيذ لا يحدث إلا بضغط هذا الزر صراحة"
            };

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(20, 0, 20, 20)
            };
            buttons.Children.Add(noButton);
            buttons.Children.Add(yesButton);

            // رسالة طويلة (استعلام AI/نطاق كشف) تُمرَّر ولا تُقصّ
            var messageScroll = new ScrollViewer
            {
                Content = messageText,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 420
            };

            var layout = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            layout.Children.Add(buttons);
            layout.Children.Add(messageScroll);

            var dialog = new Window
            {
                Title = title,
                Content = layout,
                Width = 480,
                SizeToContent = SizeToContent.Height,
                MaxHeight = 560,
                ResizeMode = ResizeMode.NoResize,
                FlowDirection = FlowDirection.RightToLeft,
                WindowStartupLocation = owner != null
                    ? WindowStartupLocation.CenterOwner
                    : WindowStartupLocation.CenterScreen,
                Owner = owner,
                ShowInTaskbar = false
            };

            noButton.Click += (_, _) => dialog.DialogResult = false;
            yesButton.Click += (_, _) =>
            {
                yesClicked = true;
                dialog.DialogResult = true;
            };
            dialog.Loaded += (_, _) => noButton.Focus();

            bool? result = dialog.ShowDialog();
            return SafeConfirmLogic.IsAffirmative(result, yesClicked);
        }

        /// <summary>
        /// كـ<see cref="Ask(Window, string, string, string, string)"/>
        /// بمالك هو النافذة النشطة الحالية — للمسارات التي لا تملك
        /// نافذة صريحة (خدمات/دوال ساكنة) حتى لا يضيع الحوار خلف
        /// النوافذ ولا يُفتح بلا مالك.
        /// </summary>
        public static bool Ask(
            string message,
            string title = "تأكيد",
            string yesText = "نعم، تنفيذ",
            string noText = "لا، إلغاء")
        {
            Window? owner = null;
            if (Application.Current != null)
            {
                foreach (Window window in Application.Current.Windows)
                {
                    if (window.IsActive)
                    {
                        owner = window;
                        break;
                    }
                }
            }
            return Ask(owner, message, title, yesText, noText);
        }
    }

    /// <summary>
    /// رسالة خطأ عربية موحدة «ما حدث + ما تفعل» (بند 15): لا تُعرض
    /// رسالة الاستثناء الخام وحدها، بل سبب مفهوم وخطوة تالية،
    /// والتفاصيل التقنية في آخر الرسالة لمن يحتاجها/الدعم.
    /// </summary>
    public static class ArabicError
    {
        /// <summary>
        /// صياغة الرسالة. <paramref name="action"/> فعل بصيغة
        /// المصدر مثل «حذف الإشعار» أو «تحميل المهام».
        /// </summary>
        public static string Format(string action, Exception? ex)
        {
            string what = $"ما حدث: تعذّر {action}.";
            string advice = AdviceFor(ex);
            // نوع الاستثناء وأول إطار من تتبعه (اسم دالة فقط،
            // لا بيانات مستخدم) حتى يحدد بلاغ «Object reference»
            // العام مكانه من الرسالة نفسها دون فتح السجل.
            string detail = string.Empty;
            if (ex != null)
            {
                string frame = string.Empty;
                try
                {
                    var method = new System.Diagnostics.StackTrace(ex, false)
                        .GetFrame(0)?.GetMethod();
                    if (method?.DeclaringType != null)
                        frame = $" في {method.DeclaringType.Name}.{method.Name}";
                }
                catch { /* التتبع تحسين بلاغ لا شرط */ }
                detail = $"\n\nالتفاصيل التقنية: {ex.GetType().Name}{frame}: {ex.Message}";
            }
            return $"{what}\nما تفعل: {advice}{detail}";
        }

        public static string AdviceFor(Exception? ex) => ex switch
        {
            null => "حاول مرة أخرى، وإن تكرر الخطأ أعد تشغيل البرنامج.",
            PermissionDeniedException =>
                "اطلب هذا الإجراء من المسؤول أو المدير، أو سجّل الدخول بحساب له الصلاحية.",
            UnauthorizedAccessException =>
                "تحقق من صلاحية حسابك، أو اطلب الإجراء من المسؤول أو المدير.",
            ArgumentException =>
                "راجع البيانات المدخلة وصحّح الناقص أو غير الصحيح ثم حاول مرة أخرى.",
            InvalidOperationException =>
                "حدّث الشاشة وحاول مرة أخرى؛ قد تكون البيانات تغيّرت من نافذة أخرى.",
            IOException =>
                "تحقق أن الملف غير مفتوح في برنامج آخر وأن القرص متاح، ثم حاول مرة أخرى.",
            TimeoutException =>
                "انتظر لحظات وحاول مرة أخرى؛ إن تكرر فأعد تشغيل البرنامج.",
            _ when ex.GetType().Name.Contains("DbUpdateConcurrency") =>
                "حدّث الشاشة لترى أحدث البيانات ثم أعد المحاولة؛ تغيّر السجل أثناء العمل.",
            _ when ex.GetType().Name.Contains("DbUpdate") =>
                "راجع البيانات المرتبطة (قد يكون العنصر مرتبطًا بسجلات أخرى) ثم حاول مرة أخرى.",
            _ when ex.GetType().Name.Contains("Sqlite") =>
                "أغلق أي نسخة أخرى من البرنامج وحاول مرة أخرى؛ إن تكرر فاستعد نسخة احتياطية حديثة أو تواصل مع الدعم.",
            _ => "حاول مرة أخرى، وإن تكرر الخطأ أعد تشغيل البرنامج وسجّل نص التفاصيل للدعم."
        };

        private static bool _showing;
        private static string? _lastMessage;
        private static DateTime _lastShownUtc;

        public static void Show(Window? owner, string action, Exception? ex,
            string title = "تعذّر إتمام الإجراء")
        {
            string message = Format(action, ex);
            // منع تراكم النوافذ: خطأ XAML واحد كان يرمي لكل عنصر فيظهر
            // 9+ نوافذ متراكبة. نافذة واحدة، ونفس الرسالة لا تتكرر
            // خلال 10 ثوانٍ.
            if (_showing) return;
            if (message == _lastMessage
                && DateTime.UtcNow - _lastShownUtc < TimeSpan.FromSeconds(10))
                return;
            _showing = true;
            _lastMessage = message;
            _lastShownUtc = DateTime.UtcNow;
            try
            {
                if (owner != null)
                    MessageBox.Show(owner, message, title,
                        MessageBoxButton.OK, MessageBoxImage.Error);
                else
                    MessageBox.Show(message, title,
                        MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { _showing = false; }
        }
    }

    /// <summary>
    /// تلميحات الأزرار المعطلة مركزيًا (بند 15): يُربط من App على
    /// حدث Loaded لكل Button في البرنامج، فيظهر التلميح حتى والزر
    /// معطّل (ShowOnDisabled)، وإن لم يكن للزر تلميح خاص يوضع سبب
    /// عام مفهوم عند تعطيله ويُرفع عند تفعيله — دون دهس أي تلميح
    /// خاص كتبه المطوّر للزر. السبب الدقيق يبقى مسؤولية الشاشة
    /// عبر <see cref="SetReason"/> حيث يُعرف.
    /// </summary>
    public static class DisabledButtonTooltips
    {
        public const string GenericReason =
            "هذا الزر غير متاح الآن: أكمل البيانات المطلوبة أو اختر عنصرًا أولًا، " +
            "وتحقق أن دورك يسمح بهذا الإجراء.";

        /// <summary>شفافية الزر المعطّل: يبدو معطّلًا مهما كان قالبه.</summary>
        public const double DisabledOpacity = 0.45;

        private sealed class AttachState
        {
            public double? OriginalOpacity;
        }

        private static readonly ConditionalWeakTable<Button, AttachState> Attached = new();

        /// <summary>سبب تعطيل دقيق لزر بعينه يظهر حتى وهو معطّل.</summary>
        public static void SetReason(Button button, string reason)
        {
            ToolTipService.SetShowOnDisabled(button, true);
            ToolTipService.SetInitialShowDelay(button, 300);
            button.ToolTip = reason;
        }

        /// <summary>يُستدعى مركزيًا عند تحميل كل زر (App.xaml.cs).</summary>
        public static void Attach(Button button)
        {
            ToolTipService.SetShowOnDisabled(button, true);
            // زر حذف بلا صلاحية يُعطَّل قبل أي تأكيد (سبب عربي)
            PermissionService.GateDeleteButtonIfNeeded(button);
            if (Attached.TryGetValue(button, out _))
            {
                Refresh(button);
                return;
            }
            var state = new AttachState
            {
                // الشفافية الأصلية تُلتقط وهو مفعَّل فقط؛ إن بدأ
                // معطّلًا فأصله الافتراضي 1 حتى لا يبقى باهتًا
                // بعد تفعيله بفعل محفّز قالب.
                OriginalOpacity = button.IsEnabled ? button.Opacity : null
            };
            Attached.Add(button, state);
            button.IsEnabledChanged += (_, _) => Refresh(button);
            Refresh(button);
        }

        private static void Refresh(Button button)
        {
            Attached.TryGetValue(button, out var state);
            if (!button.IsEnabled)
            {
                // يبدو معطّلًا بصريًا حتى لو قالبه المحلي بلا
                // محفّز IsEnabled (القوالب المركزية لها محفّزها
                // أيضًا، وهذه شبكة أمان لباقي القوالب).
                if (state != null && state.OriginalOpacity == null
                    && button.Opacity != DisabledOpacity)
                    state.OriginalOpacity = button.Opacity;
                button.Opacity = DisabledOpacity;
                if (button.ToolTip == null)
                    button.ToolTip = GenericReason;
            }
            else
            {
                button.Opacity = state?.OriginalOpacity ?? 1.0;
                if (button.ToolTip as string == GenericReason)
                {
                    // التلميح العام منا نحن: يُرفع عند التفعيل حتى لا
                    // يبقى «غير متاح» على زر صار متاحًا. التلميح الخاص
                    // لا يُمس أبدًا.
                    button.ToolTip = null;
                }
            }
        }
    }
}
