using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.SiteManagement;
using NPOI.XWPF.UserModel;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using WpfTextAlignment = System.Windows.TextAlignment;
using WpfParagraph = System.Windows.Documents.Paragraph;

namespace SimpleAccountingAppNew
{
    public partial class ProfessionalContractsPage : UserControl
    {
        private readonly HomePage? _homePage;
        public ObservableCollection<ProfessionalContractRow> Contracts { get; } = new();

        public ProfessionalContractsPage()
            : this(null)
        {
        }

        public ProfessionalContractsPage(HomePage? homePage)
        {
            InitializeComponent();
            _homePage = homePage;
            ContractsDataGrid.ItemsSource = Contracts;
            Loaded += async (_, _) => await LoadContractsAsync();
        }

        private async Task LoadContractsAsync()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    var supervisionContracts = await context.ProfessionalSupervisionContracts
                        .AsNoTracking()
                        .Select(c => new
                        {
                            c.ID,
                            c.ContractNumber,
                            c.ContractDate,
                            ClientName = c.Client == null ? string.Empty : c.Client.OwnerName,
                            c.TotalFees,
                            c.FeesType,
                            c.FeesPercentage,
                            c.ContractKind,
                            c.Notes
                        })
                        .ToListAsync();

                    // ملخصات أتعاب الإشراف الحية من سجل الاستحقاق (v1.3.00) — بدل عرض «غير محسوبة»
                    var feeService = new SimpleAccountingAppNew.Services.SiteManagement.SupervisionFeeService(context);
                    var feeSummaries = new System.Collections.Generic.Dictionary<int, SimpleAccountingAppNew.Services.SiteManagement.SupervisionFeeSummary>();
                    foreach (var sc in supervisionContracts)
                    {
                        try { feeSummaries[sc.ID] = await feeService.GetContractFeeSummaryAsync(sc.ID); }
                        catch { /* عقد بلا بيانات أتعاب بعد — يُعرض المتفق عليه فقط */ }
                    }

                    var licenseContracts = await context.ProfessionalLicenseContracts
                        .AsNoTracking()
                        .Select(c => new
                        {
                            c.ID,
                            c.ContractNumber,
                            c.ContractDate,
                            ClientName = c.Client == null ? string.Empty : c.Client.OwnerName,
                            c.TotalFees,
                            c.Notes
                        })
                        .ToListAsync();

                    Contracts.Clear();
                    foreach (var contract in supervisionContracts)
                    {
                        feeSummaries.TryGetValue(contract.ID, out var summary);
                        string feesDisplay;
                        if (contract.FeesType == "نسبة مئوية")
                        {
                            feesDisplay = summary != null
                                ? $"{contract.FeesPercentage:N2}% — مستحق حتى الآن: {summary.AccruedFees:N2} | محصّل: {summary.CollectedFees:N2} | متبقٍ: {summary.RemainingFees:N2}"
                                : $"{contract.FeesPercentage:N2}% — مستحق حتى الآن: 0.00";
                        }
                        else if (contract.FeesType == "خدمة")
                        {
                            feesDisplay = summary != null
                                ? $"{contract.TotalFees?.ToString("N2") ?? "—"} (خدمة) — محصّل: {summary.CollectedFees:N2} | متبقٍ: {summary.RemainingFees:N2} | مدفوع نيابةً: {summary.RecoverablePaid:N2}"
                                : contract.TotalFees?.ToString("N2") ?? "—";
                        }
                        else
                        {
                            feesDisplay = summary != null
                                ? $"{contract.TotalFees?.ToString("N2") ?? "—"} — مستحق: {summary.AccruedFees:N2} | محصّل: {summary.CollectedFees:N2} | متبقٍ: {summary.RemainingFees:N2}"
                                : contract.TotalFees?.ToString("N2") ?? "—";
                        }

                        Contracts.Add(new ProfessionalContractRow
                        {
                            ID = contract.ID,
                            ContractType = "عقد إشراف هندسي",
                            ContractNumber = contract.ContractNumber,
                            ContractDate = contract.ContractDate,
                            ClientName = contract.ClientName,
                            FeesDisplay = feesDisplay,
                            Notes = contract.Notes
                        });
                    }
                    foreach (var contract in licenseContracts)
                    {
                        Contracts.Add(new ProfessionalContractRow
                        {
                            ID = contract.ID,
                            ContractType = "عقد تراخيص ورسومات",
                            ContractNumber = contract.ContractNumber,
                            ContractDate = contract.ContractDate,
                            ClientName = contract.ClientName,
                            FeesDisplay = contract.TotalFees.ToString("N2"),
                            Notes = contract.Notes
                        });
                    }

                    var orderedContracts = Contracts.OrderByDescending(c => c.ContractDate).ToList();
                    Contracts.Clear();
                    foreach (var contract in orderedContracts)
                    {
                        Contracts.Add(contract);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل العقود: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void SupervisionContract_Click(object sender, RoutedEventArgs e)
        {
            SupervisionContractForm form = new SupervisionContractForm();
            form.Owner = Window.GetWindow(this);
            if (form.ShowDialog() == true)
            {
                await LoadContractsAsync();
            }
        }

        private async void LicenseContract_Click(object sender, RoutedEventArgs e)
        {
            LicenseContractForm form = new LicenseContractForm();
            form.Owner = Window.GetWindow(this);
            if (form.ShowDialog() == true)
            {
                await LoadContractsAsync();
            }
        }

        private async void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            await LoadContractsAsync();
        }

        // ===================== مصروفات الخدمة وربط دفعات الأتعاب [W3] =====================

        private void ContractsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var selected = ContractsDataGrid.SelectedItem as ProfessionalContractRow;
            // مصروفات الخدمة لعقود التراخيص فقط — مصروفات عقود الإشراف تُدار من نافذة المشروع
            if (ServiceExpensesButton != null)
                ServiceExpensesButton.IsEnabled = selected?.ContractType == "عقد تراخيص ورسومات";
            // ربط الدفعات لعقود الإشراف فقط
            if (LinkCollectionButton != null)
                LinkCollectionButton.IsEnabled = selected?.ContractType == "عقد إشراف هندسي";
        }

        private async void ServiceExpensesButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract
                || selectedContract.ContractType != "عقد تراخيص ورسومات")
            {
                MessageBox.Show("الرجاء اختيار عقد تراخيص ورسومات أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var window = new ServiceExpensesWindow(selectedContract.ID, selectedContract.ContractNumber)
            {
                Owner = Window.GetWindow(this)
            };
            window.ShowDialog();
            await LoadContractsAsync();
        }

        private async void LinkCollectionButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract
                || selectedContract.ContractType != "عقد إشراف هندسي")
            {
                MessageBox.Show("الرجاء اختيار عقد إشراف هندسي أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var window = new LinkCollectionWindow(selectedContract.ID)
            {
                Owner = Window.GetWindow(this)
            };
            window.ShowDialog();
            // تحديث الملخصات الحية بعد أي ربط جديد
            await LoadContractsAsync();
        }

        private async void EditButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
            {
                MessageBox.Show("الرجاء اختيار عقد للتعديل", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (selectedContract.ContractType == "عقد إشراف هندسي")
            {
                var form = new SupervisionContractForm(selectedContract.ID) { Owner = Window.GetWindow(this) };
                if (form.ShowDialog() == true)
                {
                    await LoadContractsAsync();
                }
            }
            else if (selectedContract.ContractType == "عقد تراخيص ورسومات")
            {
                var form = new LicenseContractForm(selectedContract.ID) { Owner = Window.GetWindow(this) };
                if (form.ShowDialog() == true)
                {
                    await LoadContractsAsync();
                }
            }
            else
            {
                MessageBox.Show("نوع العقد غير معروف.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void ContractsDataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is ProfessionalContractRow)
                EditButton_Click(sender, e);
        }

        private async void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
            {
                MessageBox.Show("الرجاء اختيار عقد للحذف", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = MessageBox.Show(
                $"هل أنت متأكد من حذف العقد {selectedContract.ContractNumber}؟",
                "تأكيد الحذف",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    using (var context = new AppDbContext())
                    {
                        // حماية سجل الاستحقاق (Append-only) والدفعات المرتبطة: لا حذف لعقد له حركة مالية
                        if (selectedContract.ContractType == "عقد إشراف هندسي")
                        {
                            int accrualCount = await context.SupervisionFeeAccruals
                                .CountAsync(a => a.SupervisionContractId == selectedContract.ID);
                            int collectionCount = await context.SupervisionFeeCollections
                                .CountAsync(c => c.SupervisionContractId == selectedContract.ID);
                            if (accrualCount > 0 || collectionCount > 0)
                            {
                                MessageBox.Show(
                                    $"لا يمكن حذف العقد {selectedContract.ContractNumber} لأنه مرتبط بسجل أتعاب " +
                                    $"({accrualCount} قيد استحقاق، {collectionCount} دفعة مرتبطة).\n" +
                                    "سجل الاستحقاق لا يُحذف أبدًا — أرشف العقد أو عدّل شروطه بدل الحذف.",
                                    "الحذف ممنوع", MessageBoxButton.OK, MessageBoxImage.Warning);
                                return;
                            }
                        }
                        else if (selectedContract.ContractType == "عقد تراخيص ورسومات")
                        {
                            int expenseCount = await context.SiteProjectExpenses
                                .CountAsync(e => e.LicenseContractId == selectedContract.ID);
                            if (expenseCount > 0)
                            {
                                MessageBox.Show(
                                    $"لا يمكن حذف العقد {selectedContract.ContractNumber} لأنه مرتبط بـ {expenseCount} مصروف خدمة مسجل.\n" +
                                    "احذف أو انقل مصروفات الخدمة أولاً، أو أبقِ العقد كما هو.",
                                    "الحذف ممنوع", MessageBoxButton.OK, MessageBoxImage.Warning);
                                return;
                            }
                            // الدفعة الأولى المسجلة في الخزينة حركة مالية حقيقية — لا حذف للعقد وهي قائمة
                            var licenseContract = await context.ProfessionalLicenseContracts
                                .FirstOrDefaultAsync(c => c.ID == selectedContract.ID);
                            if (licenseContract?.DownPaymentTransactionId.HasValue == true)
                            {
                                MessageBox.Show(
                                    $"لا يمكن حذف العقد {selectedContract.ContractNumber} لأن دفعته الأولى مسجلة في حسابات العميل والخزينة.\n" +
                                    "صفِّر قيمة الدفعة المقدمة من تعديل العقد أولاً (سيُحذف قيدها)، أو أبقِ العقد كما هو.",
                                    "الحذف ممنوع", MessageBoxButton.OK, MessageBoxImage.Warning);
                                return;
                            }
                        }

                        if (selectedContract.ContractType == "عقد إشراف هندسي")
                        {
                            var contract = await context.ProfessionalSupervisionContracts
                                .FirstOrDefaultAsync(c => c.ID == selectedContract.ID);
                            if (contract != null)
                            {
                                context.ProfessionalSupervisionContracts.Remove(contract);
                            }
                        }
                        else if (selectedContract.ContractType == "عقد تراخيص ورسومات")
                        {
                            var contract = await context.ProfessionalLicenseContracts
                                .FirstOrDefaultAsync(c => c.ID == selectedContract.ID);
                            if (contract != null)
                            {
                                context.ProfessionalLicenseContracts.Remove(contract);
                            }
                        }

                        await context.SaveChangesAsync();
                    }

                    MessageBox.Show("تم حذف العقد بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    await LoadContractsAsync();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ في الحذف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private async void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
            {
                MessageBox.Show("الرجاء اختيار عقد للطباعة", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            using (var context = new AppDbContext())
            {
                if (selectedContract.ContractType == "عقد إشراف هندسي")
                {
                    var contract = await context.ProfessionalSupervisionContracts
                        .AsNoTracking()
                        .Include(c => c.Client)
                        .Include(c => c.Engineer)
                        .FirstOrDefaultAsync(c => c.ID == selectedContract.ID);

                    if (contract == null)
                    {
                        MessageBox.Show("تعذر العثور على العقد المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    PrintSupervisionContract(contract);
                }
                else if (selectedContract.ContractType == "عقد تراخيص ورسومات")
                {
                    var contract = await context.ProfessionalLicenseContracts
                        .AsNoTracking()
                        .Include(c => c.Client)
                        .Include(c => c.Engineer)
                        .FirstOrDefaultAsync(c => c.ID == selectedContract.ID);

                    if (contract == null)
                    {
                        MessageBox.Show("تعذر العثور على العقد المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    PrintLicenseContract(contract);
                }
                else
                {
                    MessageBox.Show("نوع العقد غير معروف.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private async void ExportWordButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
            {
                MessageBox.Show("الرجاء اختيار عقد للتصدير", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var saveFileDialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Word Documents|*.docx",
                Title = "حفظ العقد بصيغة Word",
                FileName = $"{selectedContract.ContractNumber}.docx"
            };

            if (saveFileDialog.ShowDialog() == true)
            {
                try
                {
                    using (var context = new AppDbContext())
                    {
                        if (selectedContract.ContractType == "عقد إشراف هندسي")
                        {
                            var contract = await context.ProfessionalSupervisionContracts
                                .AsNoTracking()
                                .Include(c => c.Client)
                                .Include(c => c.Engineer)
                                .FirstOrDefaultAsync(c => c.ID == selectedContract.ID);

                            if (contract == null)
                            {
                                MessageBox.Show("تعذر العثور على العقد المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                                return;
                            }

                            ExportSupervisionContractToWord(contract, saveFileDialog.FileName);
                        }
                        else if (selectedContract.ContractType == "عقد تراخيص ورسومات")
                        {
                            var contract = await context.ProfessionalLicenseContracts
                                .AsNoTracking()
                                .Include(c => c.Client)
                                .Include(c => c.Engineer)
                                .FirstOrDefaultAsync(c => c.ID == selectedContract.ID);

                            if (contract == null)
                            {
                                MessageBox.Show("تعذر العثور على العقد المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                                return;
                            }

                            ExportLicenseContractToWord(contract, saveFileDialog.FileName);
                        }
                        else
                        {
                            MessageBox.Show("نوع العقد غير معروف.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }
                    }

                    MessageBox.Show("تم تصدير العقد بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"خطأ في التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private static void PrintSupervisionContract(ProfessionalSupervisionContract contract)
        {
            var document = CreateSupervisionContractDocument(contract);
            var previewWindow = new PrintPreviewWindow(document);
            previewWindow.Title = $"معاينة عقد إشراف {contract.ContractNumber}";
            previewWindow.ShowDialog();
        }

        private static System.Windows.Documents.FlowDocument CreateSupervisionContractDocument(ProfessionalSupervisionContract contract)
        {
            var document = new System.Windows.Documents.FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new System.Windows.Media.FontFamily("Times New Roman"),
                FontSize = 14,
                PageWidth = 793.7,
                PageHeight = 1122.5,
                PagePadding = new Thickness(50),
                ColumnWidth = 693.7,
                IsColumnWidthFlexible = false
            };

            // Header - Title
            var titleParagraph = new WpfParagraph(new System.Windows.Documents.Run("عقد إشراف هندسي على تنفيذ أعمال محددة"))
            {
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                TextAlignment = WpfTextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 20)
            };
            document.Blocks.Add(titleParagraph);

            // Contract Number and Date
            var contractInfoParagraph = new WpfParagraph(new System.Windows.Documents.Run($"رقم العقد: {contract.ContractNumber}    التاريخ: {contract.ContractDate:dd/MM/yyyy}"))
            {
                FontSize = 16,
                TextAlignment = WpfTextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 20)
            };
            document.Blocks.Add(contractInfoParagraph);

            // Parties
            AddDocumentParagraph(document, $"إنه في يوم ................ الموافق ../../........ تم الاتفاق بين:", 16);
            AddDocumentParagraph(document, $"أولاً: السيد/ {contract.Client?.OwnerName}، رقم قومي: {contract.Client?.IDCardNumber}، العنوان: {contract.Client?.Address}، ويشار إليه بالمالك.", 16);
            AddDocumentParagraph(document, $"ثانياً: المهندس/ {contract.Engineer?.Name}، رقم القيد: {contract.EngineerLicenseNumber}، العنوان: {contract.Engineer?.Address}، ويشار إليه بالمهندس.", 16);

            // Section divider
            document.Blocks.Add(new WpfParagraph(new System.Windows.Documents.Run("════════════════════════════════════════════════════════════════"))
            {
                TextAlignment = WpfTextAlignment.Center,
                Margin = new Thickness(0, 15, 0, 15)
            });

            // Article 1 - Project Data
            AddDocumentParagraphWithUnderline(document, "البند الأول – موضوع العقد", 18, true);
            AddDocumentParagraph(document, $"اتفق الطرفان على قيام الطرف الثاني بأعمال الإشراف الهندسي على تنفيذ الأعمال الخاصة بالعقار الكائن في:", 16);
            AddDocumentParagraph(document, $"{contract.PlotLocation} – القطعة: {contract.PlotNumber} – المساحة: {contract.PlotArea} متر مربع", 16);
            AddDocumentParagraph(document, $"ترخيص البناء رقم: {contract.BuildingLicenseNumber}.", 16);
            AddDocumentParagraph(document, $"نموذج الترخيص: {contract.BuildingModel}.", 16);
            AddDocumentParagraph(document, "وذلك طبقًا للرسومات والمواصفات المعتمدة، وفي حدود نطاق الأعمال المحدد بهذا العقد.", 16);

            // Article 2 - Scope
            AddDocumentParagraphWithUnderline(document, "البند الثاني – نطاق الإشراف", 18, true);
            AddDocumentParagraph(document, "يكون إشراف الطرف الثاني على البنود التي يتم اختيارها فقط من الآتي:", 16);
            
            var scopeParagraph = new WpfParagraph
            {
                Margin = new Thickness(30, 5, 0, 10),
                FontSize = 16
            };
            if (contract.ScopeConcreteWorks) scopeParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ أعمال الخرسانات\n"));
            if (contract.ScopeMasonryWorks) scopeParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ أعمال المباني\n"));
            if (contract.ScopePlasterWorks) scopeParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ أعمال المحارة\n"));
            if (contract.ScopeInsulationWorks) scopeParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ أعمال العزل\n"));
            if (contract.ScopeFlooringWorks) scopeParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ أعمال الأرضيات\n"));
            if (contract.ScopePaintingWorks) scopeParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ أعمال الدهانات\n"));
            if (contract.ScopeFinishingWorks) scopeParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ أعمال التشطيبات\n"));
            if (contract.ScopePlumbingWorks) scopeParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ أعمال السباكة\n"));
            if (contract.ScopeElectricalWorks) scopeParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ أعمال الكهرباء\n"));
            if (!string.IsNullOrWhiteSpace(contract.ScopeOtherWork))
            {
                scopeParagraph.Inlines.Add(new System.Windows.Documents.Run($"☑ أعمال أخرى: {contract.ScopeOtherWork}\n"));
            }
            document.Blocks.Add(scopeParagraph);

            AddDocumentParagraph(document, "ويقر الطرفان بأن مسؤولية الطرف الثاني تقتصر على البنود المؤشر عليها فقط، ولا تمتد إلى أي أعمال أخرى غير محددة بهذا العقد.", 16);

            // Article 3 - Engineer Obligations
            AddDocumentParagraphWithUnderline(document, "البند الثالث – التزامات المهندس", 18, true);
            var engineerObligationsText = string.IsNullOrWhiteSpace(contract.EngineerObligations)
                ? "يلتزم المهندس بمتابعة الأعمال محل الإشراف ومراجعة تنفيذها طبقًا للرسومات والمواصفات المتفق عليها، وإبداء الملاحظات الفنية اللازمة أثناء مراحل التنفيذ، ومتابعة جودة التنفيذ في حدود الأعمال المشمولة بالعقد، وتنبيه المالك إلى أي مخالفات أو أخطاء تنفيذية جوهرية يتم ملاحظتها أثناء الزيارات، ومتابعة الأعمال أثناء الزيارات المتفق عليها، دون أن يُعد ذلك إشرافًا مستمرًا أو تواجدًا دائمًا بموقع العمل."
                : contract.EngineerObligations;
            AddDocumentParagraph(document, engineerObligationsText, 16);

            // Article 4 - Owner Obligations
            AddDocumentParagraphWithUnderline(document, "البند الرابع – التزامات المالك", 18, true);
            var ownerObligationsText = string.IsNullOrWhiteSpace(contract.OwnerObligations)
                ? "يلتزم المالك بتوفير الرسومات والمستندات اللازمة للتنفيذ، والالتزام بتوفير العمالة والمقاولين والخامات اللازمة لتنفيذ الأعمال، وإخطار المهندس بمواعيد الأعمال التي تحتاج إلى مراجعة أو معاينة، وعدم تنفيذ أي أعمال مخالفة للرسومات أو التعليمات الفنية التي تم إبلاغه بها، وسداد أتعاب المهندس في المواعيد المتفق عليها."
                : contract.OwnerObligations;
            AddDocumentParagraph(document, ownerObligationsText, 16);

            // Article 5 - Visits
            AddDocumentParagraphWithUnderline(document, "البند الخامس – الزيارات", 18, true);
            AddDocumentParagraph(document, "تتم زيارات المهندس للموقع حسب مراحل التنفيذ وطبيعة الأعمال، وبما يتناسب مع نطاق الإشراف المتفق عليه.", 16);
            AddDocumentParagraph(document, "ولا يُعتبر المهندس مسؤولًا عن الأعمال التي يتم تنفيذها في غير أوقات الزيارة أو دون إخطار المهندس بها، متى تعذر عليه معاينتها أو مراجعتها.", 16);

            // Article 6 - Duration
            AddDocumentParagraphWithUnderline(document, "البند السادس – مدة العقد", 18, true);
            AddDocumentParagraph(document, $"تبدأ مدة هذا العقد من تاريخ {contract.ContractDate:dd/MM/yyyy}.", 16);
            AddDocumentParagraph(document, $"مدة العقد: {contract.ContractDuration}.", 16);
            if (!string.IsNullOrWhiteSpace(contract.ContractEndDate))
            {
                AddDocumentParagraph(document, $"تاريخ الانتهاء: {contract.ContractEndDate}.", 16);
            }
            AddDocumentParagraph(document, "أو حتى الانتهاء من الأعمال محل الإشراف، أيهما أقرب، ما لم يتفق الطرفان كتابةً على خلاف ذلك.", 16);

            // Article 7 - Fees
            AddDocumentParagraphWithUnderline(document, "البند السابع – الأتعاب", 18, true);
            AddDocumentParagraph(document, contract.FeesType == "نسبة مئوية"
                ? $"اتفق الطرفان على أن إجمالي أتعاب الطرف الثاني عن أعمال الإشراف محل هذا العقد بنسبة {contract.FeesPercentage:N2}% من {contract.FeeBasisDescription}."
                : $"اتفق الطرفان على أن إجمالي أتعاب الطرف الثاني عن أعمال الإشراف محل هذا العقد مبلغ وقدره {contract.TotalFees:N2} جنيه مصري فقط لا غير.");
            AddDocumentParagraph(document, $"طريقة الدفع: {contract.PaymentMethod}.", 16);
            AddDocumentParagraph(document, $"جدول السداد: {contract.PaymentSchedule}.", 16);
            AddDocumentParagraph(document, "وأي أعمال إضافية خارج نطاق هذا العقد يتم الاتفاق على أتعابها بشكل مستقل.", 16);

            // Article 8 - Additional Works
            AddDocumentParagraphWithUnderline(document, "البند الثامن – الأعمال الإضافية", 18, true);
            AddDocumentParagraph(document, "أي أعمال أو خدمات إضافية يطلبها المالك وغير واردة ضمن نطاق هذا العقد، بما في ذلك زيادة نطاق الإشراف أو الأعمال الهندسية الإضافية، يتم الاتفاق عليها وأتعابها بشكل مستقل بين الطرفين.", 16);

            // Article 9 - Liability Limits
            AddDocumentParagraphWithUnderline(document, "البند التاسع – حدود مسؤولية المهندس", 18, true);
            AddDocumentParagraph(document, "تقتصر مسؤولية الطرف الثاني على الأعمال المحددة في هذا العقد، وفي حدود ما يمكن ملاحظته ومعاينته أثناء زيارات الموقع.", 16);
            AddDocumentParagraph(document, "ولا يتحمل الطرف الثاني مسؤولية:", 16);
            var liabilityParagraph = new WpfParagraph
            {
                Margin = new Thickness(30, 5, 0, 10),
                FontSize = 16
            };
            liabilityParagraph.Inlines.Add(new System.Windows.Documents.Run("- الأعمال التي تم تنفيذها قبل بدء الإشراف.\n"));
            liabilityParagraph.Inlines.Add(new System.Windows.Documents.Run("- الأعمال التي تم تنفيذها دون علمه أو دون إتاحة الفرصة لمعاينتها.\n"));
            liabilityParagraph.Inlines.Add(new System.Windows.Documents.Run("- جودة أو مصدر الخامات التي يقوم المالك أو المقاول بتوفيرها إذا لم تكن تحت سيطرة المهندس.\n"));
            liabilityParagraph.Inlines.Add(new System.Windows.Documents.Run("- أخطاء المقاولين أو العمال الناتجة عن مخالفة التعليمات أو الرسومات بعد إبلاغ المالك بها.\n"));
            liabilityParagraph.Inlines.Add(new System.Windows.Documents.Run("- أي أعمال غير مشمولة صراحةً في نطاق هذا العقد.\n"));
            document.Blocks.Add(liabilityParagraph);

            // Article 10 - Termination
            AddDocumentParagraphWithUnderline(document, "البند العاشر – إنهاء العقد", 18, true);
            AddDocumentParagraph(document, "يجوز لأي من الطرفين إنهاء العقد بعد إخطار الطرف الآخر، على أن تتم تسوية المستحقات المالية عن الأعمال التي تم تنفيذها حتى تاريخ الإنهاء.", 16);
            AddDocumentParagraph(document, "ويحق للمهندس إنهاء الإشراف عند الإصرار على مخالفة الأصول الفنية أو عدم سداد مستحقاته وفق الاتفاق.", 16);

            // Article 11 - Copies
            AddDocumentParagraphWithUnderline(document, "البند الحادي عشر – نسخ العقد", 18, true);
            AddDocumentParagraph(document, "حرر هذا العقد من نسختين أصليتين، بيد كل طرف نسخة للعمل بموجبها.", 16);

            // Signatures
            document.Blocks.Add(new WpfParagraph(new System.Windows.Documents.Run("════════════════════════════════════════════════════════════════"))
            {
                TextAlignment = WpfTextAlignment.Center,
                Margin = new Thickness(0, 20, 0, 20)
            });

            var signatureParagraph = new WpfParagraph
            {
                Margin = new Thickness(0, 20, 0, 0),
                FontSize = 16
            };
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run("الطرف الأول – المالك\n\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run($"الاسم: {contract.Client?.OwnerName ?? "........................"}\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run("التوقيع: ........................\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run("التاريخ: ../../........\n\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run("الطرف الثاني – المهندس\n\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run($"الاسم: {contract.Engineer?.Name ?? "........................"}\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run($"رقم القيد: {contract.EngineerLicenseNumber ?? "........................"}\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run("التوقيع: ........................\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run("التاريخ: ../../........"));
            document.Blocks.Add(signatureParagraph);

            return document;
        }

        private static void AddDocumentParagraph(
            System.Windows.Documents.FlowDocument document,
            string text,
            double fontSize = 16,
            bool isBold = false,
            WpfTextAlignment alignment = WpfTextAlignment.Right)
        {
            var paragraph = new WpfParagraph(new System.Windows.Documents.Run(text))
            {
                FontSize = fontSize,
                FontWeight = isBold ? FontWeights.Bold : FontWeights.Normal,
                TextAlignment = (System.Windows.TextAlignment)alignment,
                Margin = new Thickness(0, 0, 0, 8)
            };
            document.Blocks.Add(paragraph);
        }

        private static void AddDocumentParagraphWithUnderline(
            System.Windows.Documents.FlowDocument document,
            string text,
            double fontSize = 18,
            bool isBold = false)
        {
            var paragraph = new WpfParagraph
            {
                FontSize = fontSize,
                FontWeight = isBold ? FontWeights.Bold : FontWeights.Normal,
                TextAlignment = WpfTextAlignment.Center,
                Margin = new Thickness(0, 10, 0, 5)
            };

            var run = new System.Windows.Documents.Run(text);
            run.TextDecorations = System.Windows.TextDecorations.Underline;
            paragraph.Inlines.Add(run);

            document.Blocks.Add(paragraph);
        }

        private void PrintLicenseContract(ProfessionalLicenseContract contract)
        {
            var document = new System.Windows.Documents.FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                FontSize = 14,
                PagePadding = new Thickness(50),
                FontFamily = new System.Windows.Media.FontFamily("Times New Roman"),
                PageWidth = 793.7, // A4 width in pixels (96 DPI)
                PageHeight = 1122.5,
                ColumnWidth = 693.7, // Content width (A4 width - margins)
                IsColumnWidthFlexible = false
            };

            // Contract Title
            var titleParagraph = new WpfParagraph(new System.Windows.Documents.Run("عقد تراخيص ورسومات"))
            {
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                TextAlignment = WpfTextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 20)
            };
            document.Blocks.Add(titleParagraph);

            // Contract Number and Date
            var contractInfoParagraph = new WpfParagraph(new System.Windows.Documents.Run($"رقم العقد: {contract.ContractNumber}    التاريخ: {contract.ContractDate:dd/MM/yyyy}"))
            {
                FontSize = 16,
                TextAlignment = WpfTextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 20)
            };
            document.Blocks.Add(contractInfoParagraph);

            // Parties
            AddDocumentParagraph(document, $"إنه في يوم ................ الموافق ../../........ تم الاتفاق بين:", 16);
            AddDocumentParagraph(document, $"أولاً: السيد/ {contract.Client?.OwnerName}، رقم قومي: {contract.Client?.IDCardNumber}، العنوان: {contract.Client?.Address}، ويشار إليه بالعميل.", 16);
            AddDocumentParagraph(document, $"ثانياً: المكتب الهندسي: {contract.OfficeName}، العنوان: {contract.OfficeAddress}، ويشار إليه بالمكتب.", 16);
            AddDocumentParagraph(document, $"المهندس المسؤول: {contract.Engineer?.Name}، العنوان: {contract.Engineer?.Address}، رقم الهاتف: {contract.EngineerPhone}.", 16);
            AddDocumentParagraph(document, $"رقم البطاقة الضريبية: {contract.EngineerTaxId}، رقم القيد الهندسي: {contract.EngineerLicenseNumber}.", 16);
            AddDocumentParagraph(document, $"عنوان المكتب: {contract.Engineer?.OfficeAddress ?? "غير محدد"}.", 16);

            // Section divider
            document.Blocks.Add(new WpfParagraph(new System.Windows.Documents.Run("════════════════════════════════════════════════════════════════"))
            {
                TextAlignment = WpfTextAlignment.Center,
                Margin = new Thickness(0, 15, 0, 15)
            });

            // Article 1 - Project Data
            AddDocumentParagraphWithUnderline(document, "البند الأول – موضوع العقد", 18, true);
            AddDocumentParagraph(document, $"اتفق الطرفان على قيام المكتب الهندسي بأعمال الخدمات التالية للعقار الكائن في:", 16);
            AddDocumentParagraph(document, $"{contract.PlotLocation} – القطعة: {contract.PlotNumber} – المساحة: {contract.PlotArea} متر مربع", 16);
            AddDocumentParagraph(document, $"الموقع: {contract.PlotLocation} – الحي: {contract.PlotDistrict} – المجاورة: {contract.PlotNeighborhood}.", 16);

            // Article 2 - Services
            AddDocumentParagraphWithUnderline(document, "البند الثاني – الخدمات المطلوبة", 18, true);
            var servicesParagraph = new WpfParagraph
            {
                Margin = new Thickness(30, 5, 0, 10),
                FontSize = 16
            };
            if (contract.ServiceBuildingLicense) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ استخراج ترخيص بناء\n"));
            if (contract.ServiceDrawings) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ رسومات هندسية\n"));
            if (contract.ServiceModifyDrawings) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ تعديل رسومات\n"));
            if (contract.ServiceArchitecturalDesign) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ تصميم معماري\n"));
            if (contract.ServiceStructuralDesign) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ تصميم إنشائي\n"));
            if (contract.ServiceEMDesign) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ تصميم كهرباء وميكانيكا\n"));
            if (contract.ServiceReconciliation) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ إنهاء إجراءات التصالح\n"));
            if (contract.ServiceElectricityMeter) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ توصيل عداد كهرباء\n"));
            if (contract.ServiceWaterMeter) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ توصيل عداد مياه\n"));
            if (contract.ServiceSupervisionCertificate) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ شهادة إشراف\n"));
            if (contract.ServiceOperationLicense) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ رخصة تشغيل\n"));
            if (contract.ServiceInsuranceCoverage) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ رفع التغطية التأمينية\n"));
            if (contract.ServiceCivilProtection) servicesParagraph.Inlines.Add(new System.Windows.Documents.Run("☑ إجراءات الحماية المدنية\n"));
            if (!string.IsNullOrWhiteSpace(contract.OtherService))
            {
                servicesParagraph.Inlines.Add(new System.Windows.Documents.Run($"☑ أخرى: {contract.OtherService}\n"));
            }
            document.Blocks.Add(servicesParagraph);

            if (!string.IsNullOrWhiteSpace(contract.ServiceDescription))
            {
                AddDocumentParagraph(document, $"وصف الخدمة: {contract.ServiceDescription}", 16);
            }

            // Article 3 - Office Responsibilities
            AddDocumentParagraphWithUnderline(document, "البند الثالث – التزامات المكتب الهندسي", 18, true);
            var officeObligationsText = string.IsNullOrWhiteSpace(contract.OfficeResponsibilities)
                ? "يلتزم المكتب الهندسي بإعداد وتقديم المستندات المطلوبة للحصول على التراخيص، وإعداد الرسومات الهندسية طبقًا للمعايير والاشتراطات، ومراجعة وتعديل الرسومات وفق متطلبات الجهات المختصة، ومتابعة إجراءات استخراج التراخيص، وتقديم الاستشارات الفنية اللازمة للعميل."
                : contract.OfficeResponsibilities;
            AddDocumentParagraph(document, officeObligationsText, 16);

            // Article 4 - Client Responsibilities
            AddDocumentParagraphWithUnderline(document, "البند الرابع – التزامات العميل", 18, true);
            var clientObligationsText = string.IsNullOrWhiteSpace(contract.ClientResponsibilities)
                ? "يلتزم العميل بتوفير المستندات والمعلومات المطلوبة لإتمام الخدمة، وسداد الأتعاب وفق الجدول المتفق عليه، ومراجعة الرسومات والموافقة عليها في الوقت المناسب، وتقديم المعلومات اللازمة للجهات المختصة، والالتزام بالتعليمات الفنية للمكتب الهندسي."
                : contract.ClientResponsibilities;
            AddDocumentParagraph(document, clientObligationsText, 16);

            // Article 5 - Duration
            AddDocumentParagraphWithUnderline(document, "البند الخامس – مدة العقد", 18, true);
            AddDocumentParagraph(document, $"تبدأ مدة هذا العقد من تاريخ {contract.ContractDate:dd/MM/yyyy}.", 16);
            AddDocumentParagraph(document, $"المدة المتوقعة: {contract.EstimatedDurationDays} يوم.", 16);
            if (contract.StartDate.HasValue)
            {
                AddDocumentParagraph(document, $"تاريخ البدء: {contract.StartDate:dd/MM/yyyy}.", 16);
            }
            if (contract.EndDate.HasValue)
            {
                AddDocumentParagraph(document, $"تاريخ الانتهاء المتوقع: {contract.EndDate:dd/MM/yyyy}.", 16);
            }
            AddDocumentParagraph(document, "أو حتى الانتهاء من الخدمات محل هذا العقد، أيهما أقرب، ما لم يتفق الطرفان كتابةً على خلاف ذلك.", 16);

            // Article 6 - Fees
            AddDocumentParagraphWithUnderline(document, "البند السادس – الأتعاب", 18, true);
            AddDocumentParagraph(document, $"اتفق الطرفان على أن إجمالي أتعاب المكتب الهندسي عن الخدمات محل هذا العقد مبلغ وقدره {contract.TotalFees:N2} جنيه مصري فقط لا غير.", 16);
            AddDocumentParagraph(document, $"طريقة الدفع: {contract.PaymentMethod}.", 16);
            
            // Down Payment
            if (contract.HasDownPayment)
            {
                AddDocumentParagraph(document, $"الدفعة المقدمة: {contract.DownPaymentAmount:N2} جنيه مصري.", 16);
                if (contract.DownPaymentDate.HasValue)
                {
                    AddDocumentParagraph(document, $"تاريخ الدفعة المقدمة: {contract.DownPaymentDate:dd/MM/yyyy}.", 16);
                }
            }
            
            if (!string.IsNullOrWhiteSpace(contract.PaymentSchedule))
            {
                AddDocumentParagraph(document, $"جدول السداد: {contract.PaymentSchedule}.", 16);
            }
            AddDocumentParagraph(document, "وأي خدمات إضافية خارج نطاق هذا العقد يتم الاتفاق على أتعابها بشكل مستقل.", 16);

            // Article 7 - Termination
            AddDocumentParagraphWithUnderline(document, "البند السابع – إنهاء العقد", 18, true);
            AddDocumentParagraph(document, "يجوز لأي من الطرفين إنهاء العقد بعد إخطار الطرف الآخر، على أن تتم تسوية المستحقات المالية عن الخدمات التي تم تنفيذها حتى تاريخ الإنهاء.", 16);
            AddDocumentParagraph(document, "ويحق للمكتب الهندسي إنهاء الخدمة عند الإصرار على مخالفة الأصول الفنية أو عدم سداد مستحقاته وفق الاتفاق.", 16);

            // Article 8 - Copies
            AddDocumentParagraphWithUnderline(document, "البند الثامن – نسخ العقد", 18, true);
            AddDocumentParagraph(document, "حرر هذا العقد من نسختين أصليتين، بيد كل طرف نسخة للعمل بموجبها.", 16);

            // Signature
            var signatureParagraph = new WpfParagraph
            {
                Margin = new Thickness(0, 20, 0, 0),
                FontSize = 16
            };
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run("الطرف الأول – العميل\n\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run($"الاسم: {contract.Client?.OwnerName ?? "........................"}\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run($"التوقيع: ........................\n\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run("الطرف الثاني – المكتب الهندسي\n\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run($"المكتب: {contract.OfficeName ?? "........................"}\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run($"المهندس: {contract.Engineer?.Name ?? "........................"}\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run($"التوقيع: ........................\n"));
            signatureParagraph.Inlines.Add(new System.Windows.Documents.Run("التاريخ: ../../........"));
            document.Blocks.Add(signatureParagraph);

            // Show Print Preview
            var previewWindow = new PrintPreviewWindow(document);
            previewWindow.Title = $"معاينة عقد تراخيص {contract.ContractNumber}";
            previewWindow.ShowDialog();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Window.GetWindow(this)?.Close();
        }

        private static void ExportSupervisionContractToWord(ProfessionalSupervisionContract contract, string filePath)
        {
            // Create a new Word document
            using (var document = new XWPFDocument())
            {
                // Create title paragraph
                var titleParagraph = document.CreateParagraph();
                titleParagraph.Alignment = ParagraphAlignment.CENTER;
                var titleRun = titleParagraph.CreateRun();
                titleRun.SetText("عقد إشراف هندسي على تنفيذ أعمال محددة");
                titleRun.IsBold = true;
                titleRun.FontSize = 24;
                titleRun.FontFamily = "Times New Roman";
                titleParagraph.SpacingAfter = 200;

                // Contract info
                var contractInfo = document.CreateParagraph();
                contractInfo.Alignment = ParagraphAlignment.CENTER;
                var contractInfoRun = contractInfo.CreateRun();
                contractInfoRun.SetText($"رقم العقد: {contract.ContractNumber}    التاريخ: {contract.ContractDate:dd/MM/yyyy}");
                contractInfoRun.FontSize = 18;
                contractInfo.SpacingAfter = 200;

                // Parties
                AddParagraph(document, $"إنه في يوم ................ الموافق ../../........ تم الاتفاق بين:");
                AddParagraph(document, $"أولاً: السيد/ {contract.Client?.OwnerName}، رقم قومي: {contract.Client?.IDCardNumber}، العنوان: {contract.Client?.Address}، ويشار إليه بالمالك.");
                AddParagraph(document, $"ثانياً: المهندس/ {contract.Engineer?.Name}، رقم القيد: {contract.EngineerLicenseNumber}، العنوان: {contract.Engineer?.Address}، ويشار إليه بالمهندس.");
                AddEmptyParagraph(document);
                var spacer1 = document.CreateParagraph();
                spacer1.SpacingAfter = 200;

                // Divider
                var divider = document.CreateParagraph();
                divider.Alignment = ParagraphAlignment.CENTER;
                var dividerRun = divider.CreateRun();
                dividerRun.SetText("════════════════════════════════════════════════════════════════");
                dividerRun.FontSize = 16;
                divider.SpacingAfter = 200;

                // Article 1
                AddBoldCenteredParagraph(document, "البند الأول – موضوع العقد");
                AddParagraph(document, $"اتفق الطرفان على قيام الطرف الثاني بأعمال الإشراف الهندسي على تنفيذ الأعمال الخاصة بالعقار الكائن في:");
                AddParagraph(document, $"{contract.PlotLocation} – القطعة: {contract.PlotNumber} – المساحة: {contract.PlotArea} متر مربع");
                AddParagraph(document, $"ترخيص البناء رقم: {contract.BuildingLicenseNumber}.");
                AddParagraph(document, $"نموذج الترخيص: {contract.BuildingModel}.");
                AddParagraph(document, "وذلك طبقًا للرسومات والمواصفات المعتمدة، وفي حدود نطاق الأعمال المحدد بهذا العقد.");
                AddEmptyParagraph(document);
                var spacer2 = document.CreateParagraph();
                spacer2.SpacingAfter = 200;

                // Article 2
                AddBoldCenteredParagraph(document, "البند الثاني – نطاق الإشراف");
                AddParagraph(document, "يكون إشراف الطرف الثاني على البنود التي يتم اختيارها فقط من الآتي:");
                
                var scopeText = "";
                if (contract.ScopeConcreteWorks) scopeText += "☑ أعمال الخرسانات\n";
                if (contract.ScopeMasonryWorks) scopeText += "☑ أعمال المباني\n";
                if (contract.ScopePlasterWorks) scopeText += "☑ أعمال المحارة\n";
                if (contract.ScopeInsulationWorks) scopeText += "☑ أعمال العزل\n";
                if (contract.ScopeFlooringWorks) scopeText += "☑ أعمال الأرضيات\n";
                if (contract.ScopePaintingWorks) scopeText += "☑ أعمال الدهانات\n";
                if (contract.ScopeFinishingWorks) scopeText += "☑ أعمال التشطيبات\n";
                if (contract.ScopePlumbingWorks) scopeText += "☑ أعمال السباكة\n";
                if (contract.ScopeElectricalWorks) scopeText += "☑ أعمال الكهرباء\n";
                if (!string.IsNullOrWhiteSpace(contract.ScopeOtherWork)) scopeText += $"☑ أعمال أخرى: {contract.ScopeOtherWork}\n";
                
                AddParagraph(document, scopeText);
                AddParagraph(document, "ويقر الطرفان بأن مسؤولية الطرف الثاني تقتصر على البنود المؤشر عليها فقط، ولا تمتد إلى أي أعمال أخرى غير محددة بهذا العقد.");
                AddEmptyParagraph(document);
                var spacer3 = document.CreateParagraph();
                spacer3.SpacingAfter = 200;

                // Article 3
                AddBoldCenteredParagraph(document, "البند الثالث – التزامات المهندس");
                var engineerObligationsText = string.IsNullOrWhiteSpace(contract.EngineerObligations)
                    ? "يلتزم المهندس بمتابعة الأعمال محل الإشراف ومراجعة تنفيذها طبقًا للرسومات والمواصفات المتفق عليها، وإبداء الملاحظات الفنية اللازمة أثناء مراحل التنفيذ، ومتابعة جودة التنفيذ في حدود الأعمال المشمولة بالعقد، وتنبيه المالك إلى أي مخالفات أو أخطاء تنفيذية جوهرية يتم ملاحظتها أثناء الزيارات، ومتابعة الأعمال أثناء الزيارات المتفق عليها، دون أن يُعد ذلك إشرافًا مستمرًا أو تواجدًا دائمًا بموقع العمل."
                    : contract.EngineerObligations;
                AddParagraph(document, engineerObligationsText);
                AddEmptyParagraph(document);
                var spacer4 = document.CreateParagraph();
                spacer4.SpacingAfter = 200;

                // Article 4
                AddBoldCenteredParagraph(document, "البند الرابع – التزامات المالك");
                var ownerObligationsText = string.IsNullOrWhiteSpace(contract.OwnerObligations)
                    ? "يلتزم المالك بتوفير الرسومات والمستندات اللازمة للتنفيذ، والالتزام بتوفير العمالة والمقاولين والخامات اللازمة لتنفيذ الأعمال، وإخطار المهندس بمواعيد الأعمال التي تحتاج إلى مراجعة أو معاينة، وعدم تنفيذ أي أعمال مخالفة للرسومات أو التعليمات الفنية التي تم إبلاغه بها، وسداد أتعاب المهندس في المواعيد المتفق عليها."
                    : contract.OwnerObligations;
                AddParagraph(document, ownerObligationsText);
                AddEmptyParagraph(document);
                var spacer5 = document.CreateParagraph();
                spacer5.SpacingAfter = 200;

                // Article 5
                AddBoldCenteredParagraph(document, "البند الخامس – الزيارات");
                AddParagraph(document, "تتم زيارات المهندس للموقع حسب مراحل التنفيذ وطبيعة الأعمال، وبما يتناسب مع نطاق الإشراف المتفق عليه.");
                AddParagraph(document, "ولا يُعتبر المهندس مسؤولًا عن الأعمال التي يتم تنفيذها في غير أوقات الزيارة أو دون إخطار المهندس بها، متى تعذر عليه معاينتها أو مراجعتها.");
                AddEmptyParagraph(document);
                var spacer6 = document.CreateParagraph();
                spacer6.SpacingAfter = 200;

                // Article 6
                AddBoldCenteredParagraph(document, "البند السادس – مدة العقد");
                AddParagraph(document, $"تبدأ مدة هذا العقد من تاريخ {contract.ContractDate:dd/MM/yyyy}.");
                AddParagraph(document, $"مدة العقد: {contract.ContractDuration}.");
                if (!string.IsNullOrWhiteSpace(contract.ContractEndDate))
                {
                    AddParagraph(document, $"تاريخ الانتهاء: {contract.ContractEndDate}.");
                }
                AddParagraph(document, "أو حتى الانتهاء من الأعمال محل الإشراف، أيهما أقرب، ما لم يتفق الطرفان كتابةً على خلاف ذلك.");
                AddEmptyParagraph(document);
                var spacer7 = document.CreateParagraph();
                spacer7.SpacingAfter = 200;

                // Article 7
                AddBoldCenteredParagraph(document, "البند السابع – الأتعاب");
                AddParagraph(document, contract.FeesType == "نسبة مئوية"
                    ? $"اتفق الطرفان على أن إجمالي أتعاب الطرف الثاني عن أعمال الإشراف محل هذا العقد بنسبة {contract.FeesPercentage:N2}% من {contract.FeeBasisDescription}."
                    : $"اتفق الطرفان على أن إجمالي أتعاب الطرف الثاني عن أعمال الإشراف محل هذا العقد مبلغ وقدره {contract.TotalFees:N2} جنيه مصري فقط لا غير.");
                AddParagraph(document, $"طريقة الدفع: {contract.PaymentMethod}.");
                AddParagraph(document, $"جدول السداد: {contract.PaymentSchedule}.");
                AddParagraph(document, "وأي أعمال إضافية خارج نطاق هذا العقد يتم الاتفاق على أتعابها بشكل مستقل.");
                AddEmptyParagraph(document);
                var spacer8 = document.CreateParagraph();
                spacer8.SpacingAfter = 200;

                // Article 8
                AddBoldCenteredParagraph(document, "البند الثامن – الأعمال الإضافية");
                AddParagraph(document, "أي أعمال أو خدمات إضافية يطلبها المالك وغير واردة ضمن نطاق هذا العقد، بما في ذلك زيادة نطاق الإشراف أو الأعمال الهندسية الإضافية، يتم الاتفاق عليها وأتعابها بشكل مستقل بين الطرفين.");
                AddEmptyParagraph(document);
                var spacer9 = document.CreateParagraph();
                spacer9.SpacingAfter = 200;

                // Article 9
                AddBoldCenteredParagraph(document, "البند التاسع – حدود مسؤولية المهندس");
                AddParagraph(document, "تقتصر مسؤولية الطرف الثاني على الأعمال المحددة في هذا العقد، وفي حدود ما يمكن ملاحظته ومعاينته أثناء زيارات الموقع.");
                AddParagraph(document, "ولا يتحمل الطرف الثاني مسؤولية:");
                AddParagraph(document, "- الأعمال التي تم تنفيذها قبل بدء الإشراف.");
                AddParagraph(document, "- الأعمال التي تم تنفيذها دون علمه أو دون إتاحة الفرصة لمعاينتها.");
                AddParagraph(document, "- جودة أو مصدر الخامات التي يقوم المالك أو المقاول بتوفيرها إذا لم تكن تحت سيطرة المهندس.");
                AddParagraph(document, "- أخطاء المقاولين أو العمال الناتجة عن مخالفة التعليمات أو الرسومات بعد إبلاغ المالك بها.");
                AddParagraph(document, "- أي أعمال غير مشمولة صراحةً في نطاق هذا العقد.");
                AddEmptyParagraph(document);
                var spacer10 = document.CreateParagraph();
                spacer10.SpacingAfter = 200;

                // Article 10
                AddBoldCenteredParagraph(document, "البند العاشر – إنهاء العقد");
                AddParagraph(document, "يجوز لأي من الطرفين إنهاء العقد بعد إخطار الطرف الآخر، على أن تتم تسوية المستحقات المالية عن الأعمال التي تم تنفيذها حتى تاريخ الإنهاء.");
                AddParagraph(document, "ويحق للمهندس إنهاء الإشراف عند الإصرار على مخالفة الأصول الفنية أو عدم سداد مستحقاته وفق الاتفاق.");
                AddEmptyParagraph(document);
                var spacer11 = document.CreateParagraph();
                spacer11.SpacingAfter = 200;

                // Article 11
                AddBoldCenteredParagraph(document, "البند الحادي عشر – نسخ العقد");
                AddParagraph(document, "حرر هذا العقد من نسختين أصليتين، بيد كل طرف نسخة للعمل بموجبها.");
                AddEmptyParagraph(document);
                var spacer12 = document.CreateParagraph();
                spacer12.SpacingAfter = 400;

                // Signature divider
                var sigDivider = document.CreateParagraph();
                sigDivider.Alignment = ParagraphAlignment.CENTER;
                var sigDividerRun = sigDivider.CreateRun();
                sigDividerRun.SetText("════════════════════════════════════════════════════════════════");
                sigDividerRun.FontSize = 16;
                sigDivider.SpacingAfter = 400;

                // Signatures
                AddParagraph(document, "الطرف الأول – المالك");
                AddParagraph(document, $"الاسم: {contract.Client?.OwnerName ?? "........................"}");
                AddParagraph(document, "التوقيع: ........................");
                AddParagraph(document, "التاريخ: ../../........");
                AddEmptyParagraph(document);
                var spacer23 = document.CreateParagraph();
                spacer23.SpacingAfter = 300;
                AddParagraph(document, "الطرف الثاني – المهندس");
                AddParagraph(document, $"الاسم: {contract.Engineer?.Name ?? "........................"}");
                AddParagraph(document, $"رقم القيد: {contract.EngineerLicenseNumber ?? "........................"}");
                AddParagraph(document, "التوقيع: ........................");
                AddParagraph(document, "التاريخ: ../../........");

                // Save the document
                using (var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write))
                {
                    document.Write(stream);
                }
            }
        }

        private static void AddParagraph(XWPFDocument document, string text)
        {
            var paragraph = document.CreateParagraph();
            paragraph.Alignment = ParagraphAlignment.RIGHT;
            var run = paragraph.CreateRun();
            run.SetText(text);
            run.FontSize = 14;
            run.FontFamily = "Times New Roman";
            paragraph.SpacingAfter = 100;
        }

        private static void AddEmptyParagraph(XWPFDocument document)
        {
            var paragraph = document.CreateParagraph();
            var run = paragraph.CreateRun();
            run.SetText("");
            paragraph.SpacingAfter = 100;
        }

        private static void AddBoldCenteredParagraph(XWPFDocument document, string text)
        {
            var paragraph = document.CreateParagraph();
            paragraph.Alignment = ParagraphAlignment.CENTER;
            var run = paragraph.CreateRun();
            run.SetText(text);
            run.IsBold = true;
            run.FontSize = 18;
            run.FontFamily = "Times New Roman";
            paragraph.SpacingAfter = 150;
        }

        private static void ExportLicenseContractToWord(ProfessionalLicenseContract contract, string filePath)
        {
            // Create a new Word document
            using (var document = new XWPFDocument())
            {
                // Create title paragraph
                var titleParagraph = document.CreateParagraph();
                titleParagraph.Alignment = ParagraphAlignment.CENTER;
                var titleRun = titleParagraph.CreateRun();
                titleRun.SetText("عقد تراخيص ورسومات");
                titleRun.IsBold = true;
                titleRun.FontSize = 24;
                titleRun.FontFamily = "Times New Roman";
                titleParagraph.SpacingAfter = 200;

                // Contract info
                var contractInfo = document.CreateParagraph();
                contractInfo.Alignment = ParagraphAlignment.CENTER;
                var contractInfoRun = contractInfo.CreateRun();
                contractInfoRun.SetText($"رقم العقد: {contract.ContractNumber}    التاريخ: {contract.ContractDate:dd/MM/yyyy}");
                contractInfoRun.FontSize = 18;
                contractInfo.SpacingAfter = 200;

                // Parties
                AddParagraph(document, $"إنه في يوم ................ الموافق ../../........ تم الاتفاق بين:");
                AddParagraph(document, $"أولاً: السيد/ {contract.Client?.OwnerName}، رقم قومي: {contract.Client?.IDCardNumber}، العنوان: {contract.Client?.Address}، ويشار إليه بالعميل.");
                AddParagraph(document, $"ثانياً: المكتب الهندسي: {contract.OfficeName}، العنوان: {contract.OfficeAddress}، ويشار إليه بالمكتب.");
                AddParagraph(document, $"المهندس المسؤول: {contract.Engineer?.Name}، العنوان: {contract.Engineer?.Address}، رقم الهاتف: {contract.EngineerPhone}.");
                AddParagraph(document, $"رقم البطاقة الضريبية: {contract.EngineerTaxId}، رقم القيد الهندسي: {contract.EngineerLicenseNumber}.");
                AddParagraph(document, $"عنوان المكتب: {contract.Engineer?.OfficeAddress ?? "غير محدد"}.");
                AddEmptyParagraph(document);
                var spacer13 = document.CreateParagraph();
                spacer13.SpacingAfter = 200;

                // Divider
                var divider = document.CreateParagraph();
                divider.Alignment = ParagraphAlignment.CENTER;
                var dividerRun = divider.CreateRun();
                dividerRun.SetText("════════════════════════════════════════════════════════════════");
                dividerRun.FontSize = 16;
                divider.SpacingAfter = 200;

                // Article 1
                AddBoldCenteredParagraph(document, "البند الأول – موضوع العقد");
                AddParagraph(document, $"اتفق الطرفان على قيام المكتب الهندسي بأعمال الخدمات التالية للعقار الكائن في:");
                AddParagraph(document, $"{contract.PlotLocation} – القطعة: {contract.PlotNumber} – المساحة: {contract.PlotArea} متر مربع");
                AddParagraph(document, $"الموقع: {contract.PlotLocation} – الحي: {contract.PlotDistrict} – المجاورة: {contract.PlotNeighborhood}.");
                AddEmptyParagraph(document);
                var spacer14 = document.CreateParagraph();
                spacer14.SpacingAfter = 200;

                // Article 2
                AddBoldCenteredParagraph(document, "البند الثاني – الخدمات المطلوبة");
                
                var servicesText = "";
                if (contract.ServiceBuildingLicense) servicesText += "☑ استخراج ترخيص بناء\n";
                if (contract.ServiceDrawings) servicesText += "☑ رسومات هندسية\n";
                if (contract.ServiceModifyDrawings) servicesText += "☑ تعديل رسومات\n";
                if (contract.ServiceArchitecturalDesign) servicesText += "☑ تصميم معماري\n";
                if (contract.ServiceStructuralDesign) servicesText += "☑ تصميم إنشائي\n";
                if (contract.ServiceEMDesign) servicesText += "☑ تصميم كهرباء وميكانيكا\n";
                if (contract.ServiceReconciliation) servicesText += "☑ إنهاء إجراءات التصالح\n";
                if (contract.ServiceElectricityMeter) servicesText += "☑ توصيل عداد كهرباء\n";
                if (contract.ServiceWaterMeter) servicesText += "☑ توصيل عداد مياه\n";
                if (contract.ServiceSupervisionCertificate) servicesText += "☑ شهادة إشراف\n";
                if (contract.ServiceOperationLicense) servicesText += "☑ رخصة تشغيل\n";
                if (contract.ServiceInsuranceCoverage) servicesText += "☑ رفع التغطية التأمينية\n";
                if (contract.ServiceCivilProtection) servicesText += "☑ إجراءات الحماية المدنية\n";
                if (!string.IsNullOrWhiteSpace(contract.OtherService)) servicesText += $"☑ أخرى: {contract.OtherService}\n";
                
                AddParagraph(document, servicesText);

                if (!string.IsNullOrWhiteSpace(contract.ServiceDescription))
                {
                    AddParagraph(document, $"وصف الخدمة: {contract.ServiceDescription}");
                }
                AddEmptyParagraph(document);
                var spacer15 = document.CreateParagraph();
                spacer15.SpacingAfter = 200;

                // Article 3
                AddBoldCenteredParagraph(document, "البند الثالث – التزامات المكتب الهندسي");
                var officeObligationsText = string.IsNullOrWhiteSpace(contract.OfficeResponsibilities)
                    ? "يلتزم المكتب الهندسي بإعداد وتقديم المستندات المطلوبة للحصول على التراخيص، وإعداد الرسومات الهندسية طبقًا للمعايير والاشتراطات، ومراجعة وتعديل الرسومات وفق متطلبات الجهات المختصة، ومتابعة إجراءات استخراج التراخيص، وتقديم الاستشارات الفنية اللازمة للعميل."
                    : contract.OfficeResponsibilities;
                AddParagraph(document, officeObligationsText);
                AddEmptyParagraph(document);
                var spacer16 = document.CreateParagraph();
                spacer16.SpacingAfter = 200;

                // Article 4
                AddBoldCenteredParagraph(document, "البند الرابع – التزامات العميل");
                var clientObligationsText = string.IsNullOrWhiteSpace(contract.ClientResponsibilities)
                    ? "يلتزم العميل بتوفير المستندات والمعلومات المطلوبة لإتمام الخدمة، وسداد الأتعاب وفق الجدول المتفق عليه، ومراجعة الرسومات والموافقة عليها في الوقت المناسب، وتقديم المعلومات اللازمة للجهات المختصة، والالتزام بالتعليمات الفنية للمكتب الهندسي."
                    : contract.ClientResponsibilities;
                AddParagraph(document, clientObligationsText);
                AddEmptyParagraph(document);
                var spacer17 = document.CreateParagraph();
                spacer17.SpacingAfter = 200;

                // Article 5
                AddBoldCenteredParagraph(document, "البند الخامس – مدة العقد");
                AddParagraph(document, $"تبدأ مدة هذا العقد من تاريخ {contract.ContractDate:dd/MM/yyyy}.");
                AddParagraph(document, $"المدة المتوقعة: {contract.EstimatedDurationDays} يوم.");
                if (contract.StartDate.HasValue)
                {
                    AddParagraph(document, $"تاريخ البدء: {contract.StartDate:dd/MM/yyyy}.");
                }
                if (contract.EndDate.HasValue)
                {
                    AddParagraph(document, $"تاريخ الانتهاء المتوقع: {contract.EndDate:dd/MM/yyyy}.");
                }
                AddParagraph(document, "أو حتى الانتهاء من الخدمات محل هذا العقد، أيهما أقرب، ما لم يتفق الطرفان كتابةً على خلاف ذلك.");
                AddEmptyParagraph(document);
                var spacer18 = document.CreateParagraph();
                spacer18.SpacingAfter = 200;

                // Article 6
                AddBoldCenteredParagraph(document, "البند السادس – الأتعاب");
                AddParagraph(document, $"اتفق الطرفان على أن إجمالي أتعاب المكتب الهندسي عن الخدمات محل هذا العقد مبلغ وقدره {contract.TotalFees:N2} جنيه مصري فقط لا غير.");
                AddParagraph(document, $"طريقة الدفع: {contract.PaymentMethod}.");

                if (contract.HasDownPayment)
                {
                    AddParagraph(document, $"الدفعة المقدمة: {contract.DownPaymentAmount:N2} جنيه مصري.");
                    if (contract.DownPaymentDate.HasValue)
                    {
                        AddParagraph(document, $"تاريخ الدفعة المقدمة: {contract.DownPaymentDate:dd/MM/yyyy}.");
                    }
                }

                if (!string.IsNullOrWhiteSpace(contract.PaymentSchedule))
                {
                    AddParagraph(document, $"جدول السداد: {contract.PaymentSchedule}.");
                }
                AddParagraph(document, "وأي خدمات إضافية خارج نطاق هذا العقد يتم الاتفاق على أتعابها بشكل مستقل.");
                AddEmptyParagraph(document);
                var spacer19 = document.CreateParagraph();
                spacer19.SpacingAfter = 200;

                // Article 7
                AddBoldCenteredParagraph(document, "البند السابع – إنهاء العقد");
                AddParagraph(document, "يجوز لأي من الطرفين إنهاء العقد بعد إخطار الطرف الآخر، على أن تتم تسوية المستحقات المالية عن الخدمات التي تم تنفيذها حتى تاريخ الإنهاء.");
                AddParagraph(document, "ويحق للمكتب الهندسي إنهاء الخدمة عند الإصرار على مخالفة الأصول الفنية أو عدم سداد مستحقاته وفق الاتفاق.");
                AddEmptyParagraph(document);
                var spacer20 = document.CreateParagraph();
                spacer20.SpacingAfter = 200;

                // Article 8
                AddBoldCenteredParagraph(document, "البند الثامن – نسخ العقد");
                AddParagraph(document, "حرر هذا العقد من نسختين أصليتين، بيد كل طرف نسخة للعمل بموجبها.");
                AddEmptyParagraph(document);
                var spacer21 = document.CreateParagraph();
                spacer21.SpacingAfter = 400;

                // Signature
                AddParagraph(document, "الطرف الأول – العميل");
                AddParagraph(document, $"الاسم: {contract.Client?.OwnerName ?? "........................"}");
                AddParagraph(document, $"التوقيع: ........................");
                AddEmptyParagraph(document);
                var spacer22 = document.CreateParagraph();
                spacer22.SpacingAfter = 300;
                AddParagraph(document, "الطرف الثاني – المكتب الهندسي");
                AddParagraph(document, $"المكتب: {contract.OfficeName ?? "........................"}");
                AddParagraph(document, $"المهندس: {contract.Engineer?.Name ?? "........................"}");
                AddParagraph(document, $"التوقيع: ........................");
                AddParagraph(document, "التاريخ: ../../........");

                // Save the document
                using (var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write))
                {
                    document.Write(stream);
                }
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var currentWindow = Window.GetWindow(this);
            if (currentWindow != null)
            {
                currentWindow.Hide();
                var homePage = new HomePage();
                homePage.Show();
                currentWindow.Close();
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }

        public sealed class ProfessionalContractRow
        {
            public int ID { get; init; }
            public string ContractType { get; init; } = string.Empty;
            public string ContractNumber { get; init; } = string.Empty;
            public DateTime ContractDate { get; init; }
            public string ClientName { get; init; } = string.Empty;
            public string FeesDisplay { get; init; } = string.Empty;
            public string Notes { get; init; } = string.Empty;
        }
    }
}