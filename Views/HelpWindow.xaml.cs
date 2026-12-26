using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views
{
    public partial class HelpWindowContent : ReportsAdminContentBase
    {
        private readonly Action<string> _openScreen;

        public HelpWindowContent(Action<string> openScreen)
        {
            _openScreen = openScreen;
            InitializeComponent();
            RefreshTopics();
            Loaded += (_, _) => SearchBox.Focus();
            KeyDown += (_, e) => { if (e.Key == Key.Escape) CloseHost(); };
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) =>
            RefreshTopics();

        private void RefreshTopics()
        {
            var topics = HelpCatalog.Search(
                PermissionService.CurrentRole, SearchBox.Text);
            TopicsList.ItemsSource = topics;
            if (topics.Count > 0)
                TopicsList.SelectedIndex = 0;
            else
                ShowTopic(null);
        }

        private void TopicsList_SelectionChanged(
            object sender, SelectionChangedEventArgs e) =>
            ShowTopic(TopicsList.SelectedItem as HelpTopic);

        private void ShowTopic(HelpTopic? topic)
        {
            TopicTitle.Text = topic?.Title ?? "لا نتائج";
            TopicSummary.Text = topic?.Summary
                ?? "جرّب كلمة أبسط مثل: عميل، موقع، خزينة، تقرير.";
            TopicSteps.Text = topic?.Steps ?? string.Empty;
            bool hasWarning = !string.IsNullOrWhiteSpace(topic?.Warning);
            TopicWarning.Text = hasWarning
                ? "تنبيه: " + topic!.Warning.Trim() : string.Empty;
            TopicWarningBorder.Visibility = hasWarning
                ? Visibility.Visible : Visibility.Collapsed;
            OpenScreenButton.IsEnabled = topic != null;
        }

        private void OpenScreenButton_Click(object sender, RoutedEventArgs e)
        {
            if (TopicsList.SelectedItem is not HelpTopic topic)
                return;
            if (!HelpCatalog.CanOpen(
                    PermissionService.CurrentRole, topic.ScreenKey))
            {
                MessageBox.Show(
                    HomeNavigationCatalog.DeniedReason(
                        PermissionService.CurrentRole, topic.ScreenKey),
                    "صلاحية غير متاحة",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            CloseHost();
            _openScreen(topic.ScreenKey);
        }
    }
}
