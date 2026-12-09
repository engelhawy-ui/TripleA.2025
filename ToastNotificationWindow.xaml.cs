using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace SimpleAccountingAppNew
{
    public partial class ToastNotificationWindow : Window
    {
        private System.Windows.Threading.DispatcherTimer _autoCloseTimer;

        public ToastNotificationWindow(string title, string message)
        {
            InitializeComponent();
            
            TitleText.Text = title;
            MessageText.Text = message;

            // Position window in top-right corner
            PositionWindow();

            // Start fade-in animation
            var fadeIn = (Storyboard)FindResource("FadeIn");
            fadeIn.Begin(this);

            // Auto-close after 5 seconds
            _autoCloseTimer = new System.Windows.Threading.DispatcherTimer();
            _autoCloseTimer.Interval = TimeSpan.FromSeconds(5);
            _autoCloseTimer.Tick += AutoCloseTimer_Tick;
            _autoCloseTimer.Start();
        }

        private void PositionWindow()
        {
            var workingArea = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            this.Left = workingArea.Right - this.Width - 20;
            this.Top = workingArea.Top + 20;
        }

        private void AutoCloseTimer_Tick(object sender, EventArgs e)
        {
            _autoCloseTimer.Stop();
            CloseNotification();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            _autoCloseTimer.Stop();
            CloseNotification();
        }

        private void CloseNotification()
        {
            var fadeOut = (Storyboard)FindResource("FadeOut");
            fadeOut.Completed += (s, e) => this.Close();
            fadeOut.Begin(this);
        }

        protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            this.DragMove();
        }
    }
}
