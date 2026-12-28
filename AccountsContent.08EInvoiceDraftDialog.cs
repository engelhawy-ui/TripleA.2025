// حوار مسودة الفاتورة الإلكترونية وتحليل أرقامه.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.EInvoice;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AccountsContent
    {

        private static string? FirstNonBlank(params string?[] values) =>
            values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

        /// <summary>
        /// حوار المسودة: تنبيه ETA الصريح أول ما يُقرأ، حقول قابلة
        /// للتحرير بما جمعه البرنامج، توليد يعرض JSON وإجمالياته
        /// أو رسائل التحقق العربية، وحفظ ملف ونسخ — بلا أي إرسال.
        /// </summary>
        private void ShowEInvoiceDraftDialog(EInvoiceDraftSource source)
        {
            var fields = new Dictionary<string, TextBox>();
            TextBox Field(string key, string label, string? value,
                bool leftToRight = false)
            {
                var box = new TextBox
                {
                    Text = value ?? string.Empty,
                    Margin = new Thickness(0, 2, 0, 8),
                    Padding = new Thickness(6, 4, 6, 4),
                    FlowDirection = leftToRight
                        ? FlowDirection.LeftToRight
                        : FlowDirection.RightToLeft,
                    TextAlignment = leftToRight
                        ? TextAlignment.Left : TextAlignment.Right
                };
                fields[key] = box;
                return box;
            }
            TextBlock Label(string text) => new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 6, 0, 0)
            };

            var form = new StackPanel { Margin = new Thickness(16) };
            form.Children.Add(new Border
            {
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerSoftBrush"),
                BorderBrush = SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 10),
                Child = new TextBlock
                {
                    Text = EInvoiceDraftAssembler.DraftWarning,
                    Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerTextBrush"),
                    FontWeight = FontWeights.Bold,
                    TextWrapping = TextWrapping.Wrap
                }
            });
            form.Children.Add(new TextBlock
            {
                Text = "راجع البيانات وأكمل الناقص (كود الصنف وأجزاء العنوان ونسبة الضريبة) ثم ولّد المسودة. "
                    + "المبلغ يُعامل كقيمة قبل ضريبة القيمة المضافة؛ عدّله إن كانت الدفعة شاملة الضريبة.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            });

            form.Children.Add(Label("اسم المصدّر (المكتب)"));
            form.Children.Add(Field("issuerName", "", source.IssuerName));
            form.Children.Add(Label("الرقم الضريبي للمصدّر (9 أرقام)"));
            form.Children.Add(Field("issuerTaxId", "", source.IssuerTaxId, true));
            form.Children.Add(Label("محافظة المصدّر"));
            form.Children.Add(Field("issuerGovernorate", "", source.IssuerGovernorate));
            form.Children.Add(Label("مدينة المصدّر"));
            form.Children.Add(Field("issuerCity", "", source.IssuerCity));
            form.Children.Add(Label("شارع/عنوان المصدّر"));
            form.Children.Add(Field("issuerStreet", "", source.IssuerStreet));

            form.Children.Add(Label("نوع المستقبِل (العميل)"));
            var receiverType = new ComboBox
            {
                Margin = new Thickness(0, 2, 0, 8),
                ItemsSource = new[]
                {
                    "P — شخص (رقم قومي 14 رقمًا)",
                    "B — منشأة (رقم ضريبي 9 أرقام)",
                    "F — أجنبي (رقم هوية)"
                },
                SelectedIndex = source.ReceiverType == "B" ? 1
                    : source.ReceiverType == "F" ? 2 : 0
            };
            form.Children.Add(receiverType);
            form.Children.Add(Label("اسم المستقبِل"));
            form.Children.Add(Field("receiverName", "", source.ReceiverName));
            form.Children.Add(Label("رقم المستقبِل (قومي/ضريبي/هوية)"));
            form.Children.Add(Field("receiverId", "", source.ReceiverId, true));
            form.Children.Add(Label("محافظة المستقبِل"));
            form.Children.Add(Field("receiverGovernorate", "", source.ReceiverGovernorate));
            form.Children.Add(Label("مدينة المستقبِل"));
            form.Children.Add(Field("receiverCity", "", source.ReceiverCity));
            form.Children.Add(Label("شارع/عنوان المستقبِل"));
            form.Children.Add(Field("receiverStreet", "", source.ReceiverStreet));

            form.Children.Add(Label("وصف الخدمة/الدفعة"));
            form.Children.Add(Field("description", "", source.Description));
            form.Children.Add(Label("كود الصنف (كما سيُعتمد في ETA — لا يُخترع)"));
            form.Children.Add(Field("itemCode", "", source.ItemCode, true));
            form.Children.Add(Label("المبلغ قبل ضريبة القيمة المضافة (ج.م)"));
            form.Children.Add(Field("amount", "",
                source.Amount.ToString("0.00", CultureInfo.InvariantCulture), true));
            form.Children.Add(Label("نسبة ضريبة القيمة المضافة % (14 تعني 14%، و0 إن لم تخضع)"));
            form.Children.Add(Field("vatRate", "",
                source.VatRatePercent.ToString("0.##", CultureInfo.InvariantCulture), true));
            form.Children.Add(Label("الرقم الداخلي للمسودة"));
            form.Children.Add(Field("internalId", "", source.InternalId, true));
            form.Children.Add(Label("كود نشاط المموّل (اختياري — يُترك فارغًا إن لم يُعتمد)"));
            form.Children.Add(Field("activityCode", "", source.TaxpayerActivityCode, true));

            var status = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 8),
                FontWeight = FontWeights.SemiBold
            };
            var jsonBox = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                FlowDirection = FlowDirection.LeftToRight,
                TextAlignment = TextAlignment.Left,
                FontFamily = new FontFamily("Consolas"),
                Height = 220,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 8)
            };

            EgyptianEInvoiceResult? lastResult = null;
            string? lastInternalId = null;

            var buttons = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Button MakeButton(string text, string backgroundToken)
            {
                var button = new Button
                {
                    Content = text,
                    Margin = new Thickness(5),
                    Padding = new Thickness(15, 5, 15, 5),
                    Height = 40,
                    Background = ThemeService.Brush(backgroundToken),
                    Foreground = ThemeService.Brush("UiOnColorBrush"),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                buttons.Children.Add(button);
                return button;
            }
            var generateButton = MakeButton("توليد وعرض المسودة", "UiPurpleBrush");
            var saveButton = MakeButton("حفظ المسودة ملف JSON", "UiSuccessBrush");
            var copyButton = MakeButton("نسخ JSON", "UiTealBrush");
            var closeButton = MakeButton("إغلاق", "UiNeutralButtonBrush");
            saveButton.IsEnabled = false;
            copyButton.IsEnabled = false;

            generateButton.Click += (_, _) =>
            {
                if (!TryParseDecimal(fields["amount"].Text, out decimal amount)
                    || !TryParseDecimal(fields["vatRate"].Text, out decimal vatRate))
                {
                    status.Text = "المبلغ ونسبة الضريبة يجب أن يكونا رقمين صحيحين.";
                    return;
                }
                var edited = new EInvoiceDraftSource
                {
                    IssuerName = fields["issuerName"].Text,
                    IssuerTaxId = fields["issuerTaxId"].Text,
                    IssuerGovernorate = fields["issuerGovernorate"].Text,
                    IssuerCity = fields["issuerCity"].Text,
                    IssuerStreet = fields["issuerStreet"].Text,
                    ReceiverType = receiverType.SelectedIndex == 1 ? "B"
                        : receiverType.SelectedIndex == 2 ? "F" : "P",
                    ReceiverName = fields["receiverName"].Text,
                    ReceiverId = fields["receiverId"].Text,
                    ReceiverGovernorate = fields["receiverGovernorate"].Text,
                    ReceiverCity = fields["receiverCity"].Text,
                    ReceiverStreet = fields["receiverStreet"].Text,
                    Description = fields["description"].Text,
                    ItemCode = fields["itemCode"].Text,
                    Amount = amount,
                    VatRatePercent = vatRate,
                    InternalId = fields["internalId"].Text,
                    TaxpayerActivityCode = fields["activityCode"].Text,
                    IssuedAt = DateTimeOffset.Now
                };
                try
                {
                    lastResult = EgyptianEInvoiceBuilder.Build(
                        EInvoiceDraftAssembler.ToInput(edited));
                    lastInternalId = edited.InternalId;
                    jsonBox.Text = lastResult.Json;
                    status.Text =
                        $"وُلّدت المسودة: إجمالي البيع {lastResult.TotalSalesAmount:#,##0.00} ج.م، "
                        + $"الضريبة {lastResult.TotalTaxAmount:#,##0.00} ج.م، "
                        + $"الإجمالي {lastResult.TotalAmount:#,##0.00} ج.م.\n"
                        + EInvoiceDraftAssembler.DraftWarning;
                    saveButton.IsEnabled = true;
                    copyButton.IsEnabled = true;
                }
                catch (EgyptianEInvoiceValidationException ex)
                {
                    lastResult = null;
                    jsonBox.Text = string.Empty;
                    saveButton.IsEnabled = false;
                    copyButton.IsEnabled = false;
                    status.Text = "لم تُولّد المسودة — أكمل/صحح الآتي:\n"
                        + string.Join("\n", ex.Errors.Select(m => "• " + m));
                }
            };

            var dialog = new Window
            {
                Title = "مسودة فاتورة إلكترونية — غير موقعة وغير مرسلة",
                Owner = Window.GetWindow(this),
                FlowDirection = FlowDirection.RightToLeft,
                Width = 640,
                Height = 760,
                MinWidth = 480,
                MinHeight = 520,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };

            saveButton.Click += (_, _) =>
            {
                if (lastResult == null) return;
                var save = new SaveFileDialog
                {
                    Title = "حفظ مسودة الفاتورة الإلكترونية (غير موقعة وغير مرسلة)",
                    Filter = "JSON (*.json)|*.json|كل الملفات (*.*)|*.*",
                    FileName = EInvoiceDraftAssembler.SuggestFileName(
                        lastInternalId, DateTime.Now),
                    AddExtension = true,
                    DefaultExt = ".json"
                };
                if (save.ShowDialog(dialog) != true) return;
                try
                {
                    File.WriteAllText(save.FileName, lastResult.Json,
                        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    status.Text = "حُفظت المسودة في:\n" + save.FileName + "\n"
                        + EInvoiceDraftAssembler.DraftWarning;
                }
                catch (Exception ex)
                {
                    ArabicError.Show(dialog, "حفظ مسودة الفاتورة الإلكترونية",
                        ex.InnerException ?? ex, "مسودة فاتورة إلكترونية");
                }
            };
            copyButton.Click += (_, _) =>
            {
                if (lastResult == null) return;
                status.Text = TryCopyToClipboard(lastResult.Json)
                    ? "نُسخ JSON المسودة في الحافظة.\n"
                        + EInvoiceDraftAssembler.DraftWarning
                    : "تعذّر النسخ في الحافظة؛ احفظ المسودة ملفًا بدلًا من ذلك.";
            };
            closeButton.Click += (_, _) => dialog.Close();

            form.Children.Add(buttons);
            form.Children.Add(status);
            form.Children.Add(jsonBox);
            dialog.Content = new ScrollViewer
            {
                Content = form,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            dialog.ShowDialog();
        }

        /// <summary>قراءة رقم من خانة الحوار بأرقام عربية أو لاتينية.</summary>
        private static bool TryParseDecimal(string? text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var normalized = new StringBuilder();
            foreach (char c in text.Trim())
            {
                if (c >= '٠' && c <= '٩') normalized.Append((char)('0' + (c - '٠')));
                else if (c == '٫' || c == ',') normalized.Append('.');
                else if (c != '٬' && c != ' ') normalized.Append(c);
            }
            return decimal.TryParse(normalized.ToString(),
                NumberStyles.Number, CultureInfo.InvariantCulture, out value);
        }
    }
}
