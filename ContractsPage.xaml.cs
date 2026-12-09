using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class ContractsPage : Window
    {
        public ContractsPage()
        {
            InitializeComponent();
            LoadInitialData();

            this.Closing += ContractsPage_Closing;
        }

        private void ContractsPage_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // لا شيء - Contexts يتم إدارتها بواسطة DbContextManager
        }

        private void LoadInitialData()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    ClientComboBox.ItemsSource = context.Clients.OrderBy(c => c.OwnerName).ToList();
                    EngineerComboBox.ItemsSource = context.Engineers.OrderBy(e => e.Name).ToList();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RebuildContractPreview()
        {
            if (ClientComboBox.SelectedItem == null || EngineerComboBox.SelectedItem == null)
                return;

            var client = ClientComboBox.SelectedItem as Client;
            var engineer = EngineerComboBox.SelectedItem as Engineer;

            string feeValue = string.IsNullOrWhiteSpace(FeeValueTextBox.Text) ? "0" : FeeValueTextBox.Text.Trim();
            string feeDesc = rbFixed.IsChecked == true ? $"مبلغ مقطوع قدره {feeValue} جنيه مصري" :
                             rbPercentage.IsChecked == true ? $"نسبة {feeValue}% من التكلفة الإجمالية للمشروع" :
                             $"راتب شهري ثابت قدره {feeValue} جنيه مصري";

            FlowDocument doc = ContractPreview.Document;
            doc.Blocks.Clear();
            doc.FlowDirection = FlowDirection.RightToLeft;
            doc.FontFamily = new FontFamily("Times New Roman");
            doc.FontSize = 13;
            doc.PagePadding = new Thickness(50, 40, 50, 90);   // زيادة Padding أسفل للتوقيعات

            // ==================== البرواز الخارجي ====================
            var borderedSection = new Section
            {
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(4.5),
                Padding = new Thickness(45, 40, 45, 50),
                Margin = new Thickness(10)
            };
            doc.Blocks.Add(borderedSection);

            // ==================== المحتوى ====================
            AddTitle(borderedSection, "عقد اتفاق إشراف على التنفيذ");
            AddParagraph(borderedSection, $"إنه في يوم: {DateTime.Now:dddd} الموافق: {DateTime.Now:dd/MM/yyyy}", 13, false, TextAlignment.Center);
            AddParagraph(borderedSection, "تم الاتفاق بين كل من:", 14, true, TextAlignment.Center);

            // الطرف الأول
            AddParagraph(borderedSection, "أولاً: الطرف الأول (المهندس / المكتب الهندسي)", 14, true);
            AddParagraph(borderedSection, $"الاسم: {engineer?.Name ?? "..............................................."}", 12.5);
            AddParagraph(borderedSection, "الصفة: مهندس / مكتب هندسي", 12.5);
            AddParagraph(borderedSection, "العنوان: العاشر من رمضان - مكتب Triple A", 12.5);
            AddParagraph(borderedSection, "رقم الهاتف: ...............................................", 12.5);
            AddParagraph(borderedSection, "رقم القيد الهندسي: .......................................", 12.5);

            borderedSection.Blocks.Add(new Paragraph { Margin = new Thickness(0, 25, 0, 15) });

            // الطرف الثاني
            AddParagraph(borderedSection, "ثانياً: الطرف الثاني (مالك قطعة الأرض / من يمثله)", 14, true);
            AddParagraph(borderedSection, $"الاسم: {client?.OwnerName ?? "..............................................."}", 12.5);
            AddParagraph(borderedSection, "الصفة: مالك / وكيل عن المالك", 12.5);
            AddParagraph(borderedSection, $"رقم البطاقة: {client?.IDCardNumber ?? "..............................................."}", 12.5);
            AddParagraph(borderedSection, $"العنوان (محل الإقامة): {client?.Address ?? "..............................................."}", 12.5);
            AddParagraph(borderedSection, "رقم الهاتف: ...............................................", 12.5);

            // التمهيد
            AddParagraph(borderedSection, "تمهيد:", 14, true);
            string landAddress = BuildLandAddress(client);
            string preamble = $"حيث إن الطرف الثاني مالك لقطعة الأرض الكائنة بـ: {landAddress}، " +
                              "ويرغب في إقامة مشروع (سكني / إداري / تجاري)، " +
                              "ولما كان الطرف الأول متخصص في الإشراف على التنفيذ، فقد اتفق الطرفان على ما يلي:";
            AddParagraph(borderedSection, preamble, 12.5);

            // ====================== البنود المطلوبة (النسخة الجديدة) ======================
            AddCenteredTitle(borderedSection, "البند الأول: موضوع العقد");
            AddParagraph(borderedSection, "يقوم الطرف الأول بالإشراف الفني والهندسي على تنفيذ المشروع الخاص بالطرف الثاني، وذلك طبقاً للرسومات المعمارية والإنشائية المعتمدة والتراخيص الصادرة من الجهات المختصة.", 12.5);

            AddCenteredTitle(borderedSection, "البند الثاني: نطاق الإشراف");
            AddParagraph(borderedSection, "يشمل الإشراف ما يلي:", 12.5);
            AddBullet(borderedSection, "1. مراجعة الرسومات التنفيذية قبل بدء الأعمال.");
            AddBullet(borderedSection, "2. الإشراف على جميع مراحل التنفيذ (حفر – أساسات – هيكل خرساني – مباني – تشطيبات إن وجدت).");
            AddBullet(borderedSection, "3. التأكد من مطابقة الأعمال للمواصفات الفنية والكودات المعمول بها.");
            AddBullet(borderedSection, "4. مراجعة جودة المواد المستخدمة بالموقع.");
            AddBullet(borderedSection, "5. اعتماد أو رفض الأعمال المنفذة طبقاً للأصول الفنية.");
            AddBullet(borderedSection, "6. تقديم التوصيات الفنية اللازمة أثناء التنفيذ.");

            AddCenteredTitle(borderedSection, "البند الثالث: التزامات الطرف الأول");
            AddParagraph(borderedSection, "يلتزم الطرف الأول بـ:", 12.5);
            AddBullet(borderedSection, "1. أداء أعمال الإشراف بدقة وأمانة ووفقاً للأصول المهنية.");
            AddBullet(borderedSection, "2. القيام بزيارات دورية للموقع بواقع (....) زيارة أسبوعياً أو حسب مراحل التنفيذ.");
            AddBullet(borderedSection, "3. إخطار الطرف الثاني بأي أخطاء أو مخالفات فور حدوثها.");

            AddCenteredTitle(borderedSection, "البند الرابع: التزامات الطرف الثاني");
            AddParagraph(borderedSection, "يلتزم الطرف الثاني بـ:", 12.5);
            AddBullet(borderedSection, "1. تنفيذ جميع الملاحظات الفنية الصادرة من الطرف الأول.");
            AddBullet(borderedSection, "2. عدم إجراء أي تعديل في الأعمال دون الرجوع للطرف الأول.");
            AddBullet(borderedSection, "3. توفير الرسومات والتراخيص والمستندات اللازمة.");
            AddBullet(borderedSection, "4. سداد مستحقات الطرف الأول في المواعيد المحددة.");

            AddCenteredTitle(borderedSection, "البند الخامس: مدة العقد");
            AddParagraph(borderedSection, "تبدأ مدة العقد من تاريخ: ../../.... وتنتهي بانتهاء تنفيذ المشروع (الهيكل / كامل الأعمال حسب الاتفاق).", 12.5);

            AddCenteredTitle(borderedSection, "البند السادس: الأتعاب وطريقة السداد");
            AddParagraph(borderedSection, $"اتفق الطرفان على أن تكون قيمة الإشراف الفعلية هي:\n{feeDesc}", 13, true, TextAlignment.Center);
            AddParagraph(borderedSection, "وتسدد كالتالي:\n• دفعة مقدمة: .......... جنيه\n• دفعات على مراحل التنفيذ أو نسبة من التكلفة.", 12.5);

            AddCenteredTitle(borderedSection, "البند السابع: المسؤولية");
            AddParagraph(borderedSection, "• الطرف الأول مسؤول عن الإشراف الفني فقط وليس مسؤولاً عن أخطاء التنفيذ الناتجة عن عدم الالتزام بتعليماته.", 12.5);
            AddParagraph(borderedSection, "• يتحمل المقاول أو الطرف المنفذ كامل المسؤولية عن التنفيذ.", 12.5);

            AddCenteredTitle(borderedSection, "البند الثامن: فسخ العقد");
            AddParagraph(borderedSection, "يحق لأي من الطرفين فسخ العقد في حالة الإخلال بأي بند من البنود أو عدم سداد المستحقات لمدة تتجاوز (.............) يوم.", 12.5);

            AddCenteredTitle(borderedSection, "البند التاسع: القوة القاهرة");
            AddParagraph(borderedSection, "لا يتحمل أي من الطرفين مسؤولية التأخير الناتج عن ظروف خارجة عن الإرادة مثل الكوارث أو القرارات الحكومية.", 12.5);

            AddCenteredTitle(borderedSection, "البند العاشر: الاختصاص القضائي");
            AddParagraph(borderedSection, "في حالة حدوث أي نزاع، يتم حله ودياً، وإن تعذر ذلك تختص محاكم مدينة العاشر من رمضان بالفصل في النزاع.", 12.5);

            AddCenteredTitle(borderedSection, "البند الحادي عشر: نسخ العقد");
            AddParagraph(borderedSection, "حرر هذا العقد من نسختين بيد كل طرف نسخة للعمل بموجبها.", 12.5);

            // التوقيعات
            var sig = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 80, 0, 40)
            };
            sig.Inlines.Add(new Run("توقيع الطرف الأول (المهندس): .................................................\n\n")
            { FontSize = 14, FontWeight = FontWeights.Bold });
            sig.Inlines.Add(new Run("توقيع الطرف الثاني (المالك): .................................................")
            { FontSize = 14, FontWeight = FontWeights.Bold });
            borderedSection.Blocks.Add(sig);
        }

        // ====================== دالة بناء عنوان قطعة الأرض ======================
        private string BuildLandAddress(Client? client)
        {
            if (client == null)
                return "...............................................................................";

            var parts = new List<string>();

            if (!string.IsNullOrWhiteSpace(client.PieceNumber))
                parts.Add($"قطعة رقم {client.PieceNumber}");

            if (!string.IsNullOrWhiteSpace(client.NeighborhoodNumber))
                parts.Add($"مجاورة رقم {client.NeighborhoodNumber}");

            if (!string.IsNullOrWhiteSpace(client.DistrictNumber))
                parts.Add($"الحي رقم {client.DistrictNumber}");

            if (!string.IsNullOrWhiteSpace(client.PieceCity))
                parts.Add(client.PieceCity);

            if (!string.IsNullOrWhiteSpace(client.PieceGovernorate))
                parts.Add(client.PieceGovernorate);

            return parts.Count > 0 ? string.Join(" - ", parts) : "...............................................................................";
        }

        // ====================== دوال مساعدة ======================
        private void AddTitle(Section section, string text)
        {
            var p = new Paragraph(new Run(text))
            {
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 10, 0, 25)
            };
            section.Blocks.Add(p);
        }

        private void AddCenteredTitle(Section section, string text)
        {
            var p = new Paragraph(new Run(text))
            {
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 25, 0, 12)
            };
            section.Blocks.Add(p);
        }

        private void AddParagraph(Section section, string text, double fontSize = 12.5, bool bold = false, TextAlignment alignment = TextAlignment.Right)
        {
            var p = new Paragraph(new Run(text))
            {
                FontSize = fontSize,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                TextAlignment = alignment,
                Margin = new Thickness(0, 6, 0, 11),
                LineHeight = 18
            };
            section.Blocks.Add(p);
        }

        private void AddBullet(Section section, string text)
        {
            var p = new Paragraph(new Run(" • " + text))
            {
                FontSize = 12.5,
                TextAlignment = TextAlignment.Right,
                Margin = new Thickness(50, 3, 0, 8),
                LineHeight = 17
            };
            section.Blocks.Add(p);
        }

        // ====================== الأحداث ======================
        private void ClientComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => RebuildContractPreview();
        private void UpdateContractPreview_Click(object sender, RoutedEventArgs e) => RebuildContractPreview();

        private void ExportToWord_Click(object sender, RoutedEventArgs e)
        {
            if (ContractPreview.Document.Blocks.Count == 0)
            {
                MessageBox.Show("لا يوجد عقد للتصدير", "تنبيه");
                return;
            }

            var saveDialog = new SaveFileDialog
            {
                Filter = "Rich Text Format (*.rtf)|*.rtf",
                FileName = $"عقد_إشراف_{DateTime.Now:yyyyMMdd_HHmmss}"
            };

            if (saveDialog.ShowDialog() == true)
            {
                try
                {
                    TextRange range = new TextRange(ContractPreview.Document.ContentStart, ContractPreview.Document.ContentEnd);
                    using (FileStream fs = new FileStream(saveDialog.FileName, FileMode.Create))
                    {
                        range.Save(fs, DataFormats.Rtf);
                    }
                    MessageBox.Show("تم التصدير بنجاح.", "نجح");
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(saveDialog.FileName) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ أثناء التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void PrintContract_Click(object sender, RoutedEventArgs e)
        {
            if (ContractPreview.Document.Blocks.Count == 0) return;
            try
            {
                PrintDialog pd = new PrintDialog();
                if (pd.ShowDialog() == true)
                {
                    FlowDocument printDoc = CloneDocument(ContractPreview.Document);
                    pd.PrintDocument(((IDocumentPaginatorSource)printDoc).DocumentPaginator, "طباعة عقد إشراف");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء الطباعة: {ex.Message}");
            }
        }

        private FlowDocument CloneDocument(FlowDocument source)
        {
            using (var stream = new MemoryStream())
            {
                XamlWriter.Save(source, stream);
                stream.Position = 0;
                return (FlowDocument)XamlReader.Load(stream);
            }
        }

        private void SaveContract_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Get selected client and engineer
                if (ClientComboBox.SelectedItem is Client selectedClient && EngineerComboBox.SelectedItem is Engineer selectedEngineer)
                {
                    // Create new contract
                    var newContract = new NewContract
                    {
                        ContractNumber = $"CON-{DateTime.Now:yyyyMMdd-HHmmss}",
                        ContractDate = DateTime.Now,
                        ContractType = ContractType.SupervisionContract,
                        ClientId = selectedClient.ID,
                        EngineerId = selectedEngineer.Id,
                        TotalFees = decimal.TryParse(FeeValueTextBox.Text, out decimal fee) ? fee : 0,
                        Notes = "Contract created from ContractsPage"
                    };

                    // Save to database
                    using (var context = new AppDbContext())
                    {
                        context.NewContracts.Add(newContract);
                        context.SaveChanges();
                    }

                    MessageBox.Show("Contract saved successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                    
                    // Clear form
                    ClearForm_Click(sender, e);
                }
                else
                {
                    MessageBox.Show("Please select both client and engineer", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving contract: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ClearForm_Click(object sender, RoutedEventArgs e)
        {
            FeeValueTextBox.Clear();
            ContractPreview.Document.Blocks.Clear();
        }

        private void ViewAllContracts_Click(object sender, RoutedEventArgs e)
        {
            ViewContractsPage viewContractsPage = new ViewContractsPage();
            viewContractsPage.Show();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            new HomePage().Show();
            this.Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }

        private void Amount_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !decimal.TryParse(e.Text, out _);
        }
    }
}