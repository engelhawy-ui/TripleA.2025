using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class ViewContractsPage : Window
    {
        public ViewContractsPage()
        {
            InitializeComponent();
            LoadContracts();

            this.Closing += ViewContractsPage_Closing;
        }

        private void ViewContractsPage_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // لا شيء - Contexts يتم إدارتها بواسطة DbContextManager
        }

        private void LoadContracts()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    // Load all contracts with related client and engineer data
                    var contracts = context.NewContracts
                        .Include(c => c.Client)
                        .Include(c => c.Engineer)
                        .OrderByDescending(c => c.ContractDate)
                        .ToList();

                    ContractsDataGrid.ItemsSource = contracts;

                    // Debug information
                    MessageBox.Show($"Loaded {contracts.Count} contracts from database", "Debug Info",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error loading contracts: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            LoadContracts();
        }

        private void ViewDetailsButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is NewContract selectedContract)
            {
                // Show contract details in a message box for now
                string details = $"Contract Number: {selectedContract.ContractNumber}\n" +
                                $"Date: {selectedContract.ContractDate:dd/MM/yyyy}\n" +
                                $"Client: {selectedContract.Client?.OwnerName}\n" +
                                $"Engineer: {selectedContract.Engineer?.Name}\n" +
                                $"Type: {selectedContract.ContractType}\n" +
                                $"Fees: {selectedContract.TotalFees:C}\n" +
                                $"Notes: {selectedContract.Notes}";

                MessageBox.Show(details, "Contract Details", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show("Please select a contract to view details", "Warning", 
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void GeneratePreviewButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is NewContract selectedContract)
            {
                try
                {
                    using (var context = new AppDbContext())
                    {
                        // Load contract with related data
                        var contract = context.NewContracts
                            .Include(c => c.Client)
                            .Include(c => c.Engineer)
                            .FirstOrDefault(c => c.ID == selectedContract.ID);

                        if (contract != null)
                        {
                            string contractText = GenerateContractText(contract);

                            // Clear previous content
                            ContractPreview.Document.Blocks.Clear();

                            // Add new content with proper formatting
                            var paragraph = new System.Windows.Documents.Paragraph();
                            paragraph.Inlines.Add(new Run(contractText));
                            ContractPreview.Document.Blocks.Add(paragraph);

                            MessageBox.Show("Contract preview generated successfully!", "Success",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error generating preview: {ex.Message}", "Error",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else
            {
                MessageBox.Show("Please select a contract to generate preview", "Warning",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void PrintContractButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractPreview.Document.Blocks.Count == 0)
            {
                MessageBox.Show("Please generate contract preview first", "Warning",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                if (ContractsDataGrid.SelectedItem is NewContract selectedContract)
                {
                    using (var context = new AppDbContext())
                    {
                        // Load contract with related data
                        var contract = context.NewContracts
                            .Include(c => c.Client)
                            .Include(c => c.Engineer)
                            .FirstOrDefault(c => c.ID == selectedContract.ID);

                        if (contract != null)
                        {
                            string contractText = GenerateContractText(contract);

                            // Create PrintDialog
                            PrintDialog printDialog = new PrintDialog();
                            if (printDialog.ShowDialog() == true)
                            {
                                // Create a FlowDocument for A4 printing
                                FlowDocument doc = new FlowDocument();
                                doc.PagePadding = new Thickness(30); // A4 margins
                                doc.FontFamily = new System.Windows.Media.FontFamily("Arial");
                                doc.FontSize = 11; // Smaller font for A4
                                doc.ColumnWidth = double.NaN; // Auto width
                                doc.ColumnGap = 0;

                                // Set A4 page size
                                doc.PageWidth = 793.76; // A4 width in points (210mm)
                                doc.PageHeight = 1122.52; // A4 height in points (297mm)

                                // Add contract content to the document
                                Paragraph paragraph = new Paragraph();
                                paragraph.Inlines.Add(new Run(contractText));
                                paragraph.Margin = new Thickness(0, 0, 0, 10);
                                doc.Blocks.Add(paragraph);

                                // Print the document
                                printDialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, "Contract Print");

                                MessageBox.Show("Contract sent to printer successfully!", "Success",
                                    MessageBoxButton.OK, MessageBoxImage.Information);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error printing contract: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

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

        private string GenerateContractText(NewContract contract)
        {
            var engineer = contract.Engineer;
            var client = contract.Client;
            
            // Build land address
            string landAddress = BuildLandAddress(client);
            
            // Build fee description
            decimal feeValue = contract.TotalFees;
            string feeDesc = feeValue > 0 ? $"مبلغ ثابت قدره {feeValue} جنيه مصري" : "...................................";

            return $@"عقد اتفاق إشراف على التنفيذ

إنه في يوم: {contract.ContractDate:dddd} الموافق: {contract.ContractDate:dd/MM/yyyy}
تم الاتفاق بين كل من:

أولاً: الطرف الأول (المهندس / المكتب الهندسي)
الاسم: {engineer?.Name ?? "..............................................."}
الصفة: مهندس / مكتب هندسي
العنوان: العاشر من رمضان - مكتب Triple A
رقم الهاتف: ...............................................
رقم القيد الهندسي: .......................................

ثانياً: الطرف الثاني (مالك قطعة الأرض / من يمثله)
الاسم: {client?.OwnerName ?? "..............................................."}
الصفة: مالك / وكيل عن المالك
رقم البطاقة: {client?.IDCardNumber ?? "..............................................."}
العنوان (محل الإقامة): {client?.Address ?? "..............................................."}
رقم الهاتف: ...............................................

تمهيد:
حيث إن الطرف الثاني مالك لقطعة الأرض الكائنة بـ: {landAddress}، ويرغب في إقامة مشروع (سكني / إداري / تجاري)، ولما كان الطرف الأول متخصص في الإشراف على التنفيذ، فقد اتفق الطرفان على ما يلي:

البند الأول: موضوع العقد
يقوم الطرف الأول بالإشراف الفني والهندسي على تنفيذ المشروع الخاص بالطرف الثاني، وذلك طبقاً للرسومات المعمارية والإنشائية المعتمدة والتراخيص الصادرة من الجهات المختصة.

البند الثاني: نطاق الإشراف
يشمل الإشراف ما يلي:
1. مراجعة الرسومات التنفيذية قبل بدء الأعمال.
2. الإشراف على جميع مراحل التنفيذ (حفر – أساسات – هيكل خرساني – مباني – تشطيبات إن وجدت).
3. التأكد من مطابقة الأعمال للمواصفات الفنية والكودات المعمول بها.
4. مراجعة جودة المواد المستخدمة بالموقع.
5. اعتماد أو رفض الأعمال المنفذة طبقاً للأصول الفنية.
6. تقديم التوصيات الفنية اللازمة أثناء التنفيذ.

لا يشمل الإشراف:
1. الإدارة المباشرة للعمال أو المقاولين (ما لم يتم الاتفاق خطياً).
2. توريد المواد أو المسؤولية عن أسعارها أو التأخير الناتج عن ذلك.

البند الثالث: التزامات الطرف الأول
يلتزم الطرف الأول بـ:
1. أداء أعمال الإشراف بدقة وأمانة ووفقاً للأصول المهنية.
2. القيام بزيارات دورية للموقع بواقع (....) زيارة أسبوعياً أو حسب مراحل التنفيذ.
3. إخطار الطرف الثاني بأي أخطاء أو مخالفات فور حدوثها.
4. الحفاظ على سرية جميع بيانات ورسومات المشروع.

البند الرابع: التزامات الطرف الثاني
يلتزم الطرف الثاني بـ:
1. تنفيذ جميع الملاحظات الفنية الصادرة من الطرف الأول.
2. عدم إجراء أي تعديل في الأعمال دون الرجوع للطرف الأول.
3. توفير الرسومات والتراخيص والمستندات اللازمة.
4. سداد مستحقات الطرف الأول في المواعيد المحددة.
5. تعيين مقاول مؤهل مسئول عن التنفيذ.

البند الخامس: مدة العقد
تبدأ مدة العقد من تاريخ: ../../.... وتنتهي بانتهاء تنفيذ المشروع (الهيكل / كامل الأعمال حسب الاتفاق).

البند السادس: الأتعاب وطريقة السداد
اتفق الطرفان على أن تكون قيمة الإشراف الفعلية هي:
{feeDesc}

وتسدد كالتالي:
• دفعة مقدمة: .......... جنيه
• دفعات على مراحل التنفيذ أو نسبة من التكلفة.

البند السابع: المسؤولية
• الطرف الأول مسؤول عن الإشراف الفني فقط وليس مسؤولاً عن أخطاء التنفيذ الناتجة عن عدم الالتزام بتعليماته.
• يتحمل المقاول أو الطرف المنفذ كامل المسؤولية عن التنفيذ.
• إذا خالف الطرف الثاني تعليمات المهندس، يحق للطرف الأول توثيق ذلك خطياً وإعفاء نفسه من المسؤولية.

البند الثامن: فسخ العقد
يحق لأي من الطرفين فسخ العقد في حالة الإخلال بأي بند من البنود أو عدم سداد المستحقات لمدة تتجاوز (.............) يوم.

في حالة الفسخ:
• يستحق الطرف الأول تعويضاً عن الأعمال المنفذة حتى تاريخ الفسخ.

البند التاسع: القوة القاهرة
لا يتحمل أي من الطرفين مسؤولية التأخير الناتج عن ظروف خارجة عن الإرادة مثل الكوارث أو القرارات الحكومية.

البند العاشر: الاختصاص القضائي
في حالة حدوث أي نزاع، يتم حله ودياً، وإن تعذر ذلك تختص محاكم مدينة العاشر من رمضان بالفصل في النزاع.

البند الحادي عشر: نسخ العقد
حرر هذا العقد من نسختين بيد كل طرف نسخة للعمل بموجبها.

التوقيعات:

الطرف الأول (المهندس):
الاسم: ............................................................
التوقيع: ....................................................
التاريخ: ...........................................................

الطرف الثاني (المالك):
الاسم: ............................................................
التوقيع: ....................................................
التاريخ: ...........................................................

ملاحظات إضافية:
{contract.Notes ?? "لا توجد ملاحظات إضافية"}";
        }

        private void DeleteContractButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is NewContract selectedContract)
            {
                var result = MessageBox.Show(
                    $"Are you sure you want to delete contract {selectedContract.ContractNumber}?",
                    "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        using (var context = new AppDbContext())
                        {
                            var contractToDelete = context.NewContracts.FirstOrDefault(c => c.ID == selectedContract.ID);
                            if (contractToDelete != null)
                            {
                                context.NewContracts.Remove(contractToDelete);
                                context.SaveChanges();
                            }
                        }
                        LoadContracts();
                        MessageBox.Show("Contract deleted successfully!", "Success",
                            MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Error deleting contract: {ex.Message}", "Error",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            else
            {
                MessageBox.Show("Please select a contract to delete", "Warning",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            new HomePage().Show();
            this.Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
        }
    }
}
