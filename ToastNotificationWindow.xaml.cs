using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// توست إشعار غير معطّل أعلى الشاشة يختفي تلقائيًا، مع زر
    /// إجراء اختياري (بند 9: «طباعة إيصال» بعد حفظ حركة/دفعة/
    /// مصروف بدل رسالة MessageBox المعطلة وسؤال الطباعة المنفصل).
    /// بلا إجراء يبقى سلوكه كما كان للإشعارات المجدولة.
    /// </summary>
    public partial class ToastNotificationWindow : Window
    {
        private readonly System.Windows.Threading.DispatcherTimer _autoCloseTimer;
        private readonly Action? _action;
        private bool _closing;

        public ToastNotificationWindow(string title, string message)
            : this(title, message, null, null)
        {
        }

        /// <param name="actionText">نص زر الإجراء، أو null لتوست بلا زر.</param>
        /// <param name="action">
        /// ما يُنفَّذ عند ضغط الزر (بعد إغلاق التوست حتى لا يغطي
        /// نافذة الطباعة). أخطاؤه مسؤولية المستدعي كما في أي زر.
        /// </param>
        /// <param name="durationSeconds">
        /// مدة البقاء قبل الاختفاء؛ الافتراضي 5 ثوانٍ، و8 مع زر
        /// إجراء ليتسع وقت قرار الطباعة دون تعطيل الإدخال التالي.
        /// </param>
        public ToastNotificationWindow(
            string title, string message,
            string? actionText, Action? action,
            double? durationSeconds = null)
        {
            InitializeComponent();

            TitleText.Text = title;
            MessageText.Text = message;
            _action = action;
            if (!string.IsNullOrWhiteSpace(actionText) && action != null)
            {
                ActionButton.Content = actionText;
                ActionButton.Visibility = Visibility.Visible;
            }

            // Position window in top-right corner
            PositionWindow();

            // Start fade-in animation
            var fadeIn = (Storyboard)FindResource("FadeIn");
            fadeIn.Begin(this);

            _autoCloseTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(
                    durationSeconds ?? (_action != null ? 8 : 5))
            };
            _autoCloseTimer.Tick += AutoCloseTimer_Tick;
            _autoCloseTimer.Start();
        }

        /// <summary>
        /// إظهار توست نجاح غير معطّل، بزر إجراء اختياري. يُستدعى من
        /// خيط الواجهة بعد حفظ ناجح؛ لا ينتظر ردًا ولا يوقف الإدخال.
        /// </summary>
        public static void ShowSuccess(
            string title, string message,
            string? actionText = null, Action? action = null)
        {
            new ToastNotificationWindow(title, message, actionText, action)
                .Show();
        }

        private void PositionWindow()
        {
            var workingArea = SystemParameters.WorkArea;
            this.Left = workingArea.Right - this.Width - 20;
            this.Top = workingArea.Top + 20;
        }

        private void AutoCloseTimer_Tick(object? sender, EventArgs e)
        {
            _autoCloseTimer.Stop();
            CloseNotification();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            _autoCloseTimer.Stop();
            CloseNotification();
        }

        private void ActionButton_Click(object sender, RoutedEventArgs e)
        {
            _autoCloseTimer.Stop();
            var action = _action;
            CloseNotification();
            if (action != null)
            {
                // بعد إغلاق التوست حتى لا يبقى فوق نافذة الإجراء
                // (معاينة/طباعة الإيصال) وهو Topmost.
                Dispatcher.BeginInvoke(action);
            }
        }

        private void CloseNotification()
        {
            if (_closing)
                return;
            _closing = true;
            var fadeOut = (Storyboard)FindResource("FadeOut");
            // إغلاق المستخدم أثناء التلاشي يجعل هذا الإغلاق
            // الثاني: نجاح لا خطأ
            fadeOut.Completed += (s, e) =>
                Services.SafeWindowOps.TryClose(this);
            fadeOut.Begin(this);
        }

        private static bool IsInsideButton(DependencyObject? source)
        {
            while (source != null)
            {
                if (source is System.Windows.Controls.Button)
                    return true;
                source = System.Windows.Media.VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            // السحب من جسم التوست فقط؛ ضغطة زر الإجراء/الإغلاق
            // يعالجها الزر نفسه ولا تبدأ سحبًا.
            if (!IsInsideButton(e.OriginalSource as DependencyObject))
                this.DragMove();
        }
    }
}
