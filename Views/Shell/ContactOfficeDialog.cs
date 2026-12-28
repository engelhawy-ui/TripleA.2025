using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.Shell
{
    /// <summary>
    /// نافذة «التواصل والإبلاغ»: تفتح فورًا ببيانات المكتب
    /// المضبوطة في الإعدادات (هاتف/واتساب/بريد/موقع/عنوان)
    /// مع زر نسخ لكل سطر، ولا تفتح Outlook أو أي برنامج خارجي
    /// إلا عند ضغط زر الرابط صراحة. عند الضغط تظهر تغذية
    /// راجعة فورية («جارٍ الفتح…») ويُعطَّل الزر، والفتح نفسه
    /// على خيط خلفي حتى لا تبدو الواجهة معلقة أثناء إقلاع
    /// برنامج البريد أو المتصفح.
    /// </summary>
    public static class ContactOfficeDialog
    {
        public static void Show(Window? owner)
        {
            var settings = SettingsManager.CurrentSettings;
            var entries = OfficeContact.Entries(
                settings?.CompanyName, settings?.CompanyAddress,
                settings?.CompanyPhone, settings?.CompanyEmail,
                settings?.OfficeWhatsApp, settings?.OfficeWebsite);

            var status = new TextBlock
            {
                Text = "اختر وسيلة التواصل، أو انسخ البيانات كما هي.",
                FontSize = 13,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 0)
            };
            AutomationProperties.SetAutomationId(status, "ContactStatus");

            var layout = new StackPanel { Margin = new Thickness(20) };
            layout.Children.Add(new TextBlock
            {
                Text = "التواصل والإبلاغ",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 4)
            });
            layout.Children.Add(new TextBlock
            {
                Text = $"بيانات المكتب كما هي في الإعدادات — " +
                       $"إصدار البرنامج {AppVersion.Display}",
                FontSize = 13,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14)
            });

            foreach (OfficeContactEntry entry in entries)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(
                    new ColumnDefinition { Width = new GridLength(150) });
                row.ColumnDefinitions.Add(new ColumnDefinition
                    { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(
                    new ColumnDefinition { Width = GridLength.Auto });

                var label = new TextBlock
                {
                    Text = entry.Label + ":",
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var value = new TextBlock
                {
                    Text = entry.Value,
                    FontSize = 14,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 8, 0)
                };
                var copy = new Button
                {
                    Content = "نسخ",
                    FontSize = 13,
                    Padding = new Thickness(14, 5, 14, 5),
                    ToolTip = $"نسخ {entry.Label}"
                };
                AutomationProperties.SetAutomationId(
                    copy, "ContactCopy." + entry.Label);
                string copied = entry.Value;
                string copiedLabel = entry.Label;
                copy.Click += (_, _) =>
                {
                    try
                    {
                        Clipboard.SetText(copied);
                        status.Text = $"تم نسخ {copiedLabel}.";
                    }
                    catch (Exception ex)
                    {
                        App.LogException(ex, "ContactCopy");
                        status.Text =
                            "تعذّر النسخ الآن — حدّد النص وانسخه يدويًا.";
                    }
                };
                Grid.SetColumn(label, 0);
                Grid.SetColumn(value, 1);
                Grid.SetColumn(copy, 2);
                row.Children.Add(label);
                row.Children.Add(value);
                row.Children.Add(copy);
                layout.Children.Add(row);
            }

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 0)
            };

            string? whatsAppUrl =
                OfficeContact.WhatsAppUrl(settings?.OfficeWhatsApp);
            if (whatsAppUrl != null)
                actions.Children.Add(LinkButton(
                    "مراسلة واتساب", "ContactWhatsApp", whatsAppUrl,
                    "جارٍ فتح واتساب…", status));
            actions.Children.Add(LinkButton(
                "إبلاغ بالبريد", "ContactEmail",
                OfficeContact.ReportMailtoUrl(settings?.CompanyEmail),
                "جارٍ فتح برنامج البريد… قد يستغرق إقلاعه ثواني، " +
                "والبرنامج يعمل في هذه الأثناء.", status));
            string? websiteUrl =
                OfficeContact.WebsiteUrl(settings?.OfficeWebsite);
            if (websiteUrl != null)
                actions.Children.Add(LinkButton(
                    "فتح الموقع", "ContactWebsite", websiteUrl,
                    "جارٍ فتح الموقع…", status));

            var close = new Button
            {
                Content = "إغلاق",
                FontSize = 14,
                Padding = new Thickness(22, 7, 22, 7),
                Margin = new Thickness(8, 0, 0, 0),
                IsCancel = true,
                IsDefault = true
            };
            AutomationProperties.SetAutomationId(close, "ContactClose");
            actions.Children.Add(close);
            layout.Children.Add(actions);
            layout.Children.Add(status);

            var dialog = new Window
            {
                Title = "التواصل والإبلاغ",
                Content = new ScrollViewer
                {
                    Content = layout,
                    VerticalScrollBarVisibility =
                        ScrollBarVisibility.Auto
                },
                Width = 560,
                SizeToContent = SizeToContent.Height,
                MaxHeight = 620,
                ResizeMode = ResizeMode.NoResize,
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new FontFamily("Segoe UI"),
                WindowStartupLocation = owner != null
                    ? WindowStartupLocation.CenterOwner
                    : WindowStartupLocation.CenterScreen,
                Owner = owner,
                ShowInTaskbar = false
            };
            AutomationProperties.SetAutomationId(dialog, "ContactDialog");
            close.Click += (_, _) => dialog.Close();
            dialog.ShowDialog();
        }

        private static Button LinkButton(
            string text, string automationId, string url,
            string openingText, TextBlock status)
        {
            var button = new Button
            {
                Content = text,
                FontSize = 14,
                Padding = new Thickness(18, 7, 18, 7),
                Margin = new Thickness(8, 0, 0, 0)
            };
            AutomationProperties.SetAutomationId(button, automationId);
            button.Click += async (_, _) =>
            {
                // تغذية راجعة فورية قبل أي فتح خارجي
                status.Text = openingText;
                button.IsEnabled = false;
                try
                {
                    await Task.Run(() => Process.Start(
                        new ProcessStartInfo
                        {
                            FileName = url,
                            UseShellExecute = true
                        }));
                    status.Text = "تم إرسال طلب الفتح — إن لم يظهر " +
                        "البرنامج الخارجي بعد ثوانٍ، انسخ البيانات " +
                        "وتواصل يدويًا.";
                }
                catch (Exception ex)
                {
                    App.LogException(ex, "ContactOpenLink");
                    status.Text = "تعذّر الفتح تلقائيًا — انسخ " +
                        "البيانات أعلاه وتواصل يدويًا.";
                }
                finally
                {
                    button.IsEnabled = true;
                }
            };
            return button;
        }
    }
}
