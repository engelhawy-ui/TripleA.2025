// أزرار الإجراءات والمصروفات وربط الدفعات والتعديل والأرشفة والحذف والطباعة.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.SiteManagement;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    public partial class ProfessionalContractsPage
    {

        /// <summary>
        /// تفعيل/تعطيل أزرار الإجراءات حسب التحديد، مع تحديث التلميحات
        /// التوضيحية لزري مصروفات الخدمة وربط دفعة أتعاب: الفائدة دائمًا،
        /// وسبب التعطيل صراحة عند التعطيل (التلميح يظهر حتى والزر معطّل
        /// بفضل ToolTipService.ShowOnDisabled في XAML).
        /// </summary>
        private void UpdateActionButtons(ProfessionalContractRow? selected)
        {
            bool hasSelection = selected != null;
            // الطباعة والتصدير (والحذف بقواعده) تبقى للمؤرشف:
            // تاريخه قابل للعرض والمخرجات وهو مغلق تشغيليًا
            foreach (var button in new[] { PrintButton, ExportWordButton, ExportPdfButton, DeleteButton })
            {
                if (button == null) continue;
                button.IsEnabled = hasSelection;
                button.ToolTip = hasSelection
                    ? null
                    : "اختر عقدًا من الجدول أولًا لتفعيل هذا الزر.";
            }

            // التعديل وحده يُعطَّل للمؤرشف كزرَّي مصروفات الخدمة
            // وربط الدفعة: لا تعديل (مالي أو غيره) ولا مزامنة قيد
            // دفعة أولى على عقد مغلق، وإلغاء الأرشفة الصريح هو
            // الطريق الوحيد لإعادته للقائمة والتنبيهات والمستحقات
            if (EditButton != null)
            {
                EditButton.IsEnabled = hasSelection && !selected!.IsArchived;
                EditButton.ToolTip = selected == null
                    ? "اختر عقدًا من الجدول أولًا لتفعيل هذا الزر."
                    : selected.IsArchived
                        ? $"الزر معطّل لأن العقد {selected.ContractNumber} مؤرشف — " +
                          "ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» لتعديله. " +
                          "الطباعة والتصدير متاحان وهو مؤرشف."
                        : null;
            }

            if (ArchiveButton != null)
            {
                ArchiveButton.IsEnabled = hasSelection;
                ArchiveButton.Content = selected?.IsArchived == true
                    ? "إلغاء الأرشفة"
                    : "أرشفة";
                ArchiveButton.ToolTip = selected == null
                    ? "اختر عقدًا من الجدول أولًا لتفعيل هذا الزر."
                    : selected.IsArchived
                        ? $"إلغاء أرشفة العقد {selected.ContractNumber} وإعادته للقائمة والتنبيهات والمستحقات المعروضة."
                        : $"أرشفة العقد {selected.ContractNumber}: يختفي من القائمة والتنبيهات والمستحقات المعروضة دون حذف أي سجل أو قيد، ويمكن إظهاره بخيار «إظهار المؤرشفة» وإلغاء أرشفته.";
            }

            const string serviceBenefit =
                "مصروفات الخدمة: تسجيل ومتابعة مصروفات تنفيذ خدمة عقد التراخيص والرسومات " +
                "(رسوم حكومية، طباعة، مشتريات…)، ومنها ما دفعه المكتب نيابةً عن العميل ويُسترد منه.";
            if (ServiceExpensesButton != null)
            {
                ServiceExpensesButton.IsEnabled = selected?.ContractType == "عقد تراخيص ورسومات"
                    && !selected.IsArchived;
                ServiceExpensesButton.ToolTip = MakeToolTip(
                    selected == null
                        ? serviceBenefit + " الزر معطّل الآن: اختر عقد تراخيص ورسومات من الجدول أولًا."
                        : selected.IsArchived
                            ? serviceBenefit + " الزر معطّل لأن العقد المحدد مؤرشف — ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» لتسجيل مصروفات جديدة عليه."
                            : selected.ContractType == "عقد تراخيص ورسومات"
                                ? serviceBenefit + $" اضغط لفتح مصروفات العقد {selected.ContractNumber}."
                                : serviceBenefit + " الزر معطّل لأن العقد المحدد عقد إشراف هندسي — " +
                                  "مصروفات عقود الإشراف تُدار من مشروع الموقع، وهذا الزر لعقود التراخيص والرسومات فقط. " +
                                  "اختر عقد تراخيص ورسومات لتفعيله.");
            }

            const string linkBenefit =
                "ربط دفعة أتعاب: ربط دفعة محصّلة من العميل بعقد الإشراف المحدد وتخصيصها أتعابًا " +
                "أو استردادًا لمبالغ دُفعت نيابةً عنه، فيُحدَّث المحصّل والمتبقي على العقد دون إنشاء معاملة جديدة.";
            if (LinkCollectionButton != null)
            {
                LinkCollectionButton.IsEnabled = selected?.ContractType == "عقد إشراف هندسي"
                    && !selected.IsArchived;
                LinkCollectionButton.ToolTip = MakeToolTip(
                    selected == null
                        ? linkBenefit + " الزر معطّل الآن: اختر عقد إشراف هندسي من الجدول أولًا."
                        : selected.IsArchived
                            ? linkBenefit + " الزر معطّل لأن العقد المحدد مؤرشف — ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» لربط دفعات جديدة به."
                            : selected.ContractType == "عقد إشراف هندسي"
                                ? linkBenefit + $" اضغط لربط دفعة بالعقد {selected.ContractNumber}."
                                : linkBenefit + " الزر معطّل لأن العقد المحدد عقد تراخيص ورسومات — " +
                                  "ربط دفعات الأتعاب لعقود الإشراف الهندسي فقط. اختر عقد إشراف هندسي لتفعيله.");
            }
        }

        private static ToolTip MakeToolTip(string text) => new ToolTip
        {
            Content = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 340
            }
        };

        private async void ServiceExpensesButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract
                || selectedContract.ContractType != "عقد تراخيص ورسومات")
            {
                AppDialogs.Show("الرجاء اختيار عقد تراخيص ورسومات أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (selectedContract.IsArchived)
            {
                AppDialogs.Show("هذا العقد مؤرشف — ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» لتسجيل مصروفات جديدة عليه.", "عقد مؤرشف", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                AppDialogs.Show("الرجاء اختيار عقد إشراف هندسي أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (selectedContract.IsArchived)
            {
                AppDialogs.Show("هذا العقد مؤرشف — ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» لربط دفعات جديدة به.", "عقد مؤرشف", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            try
            {
                if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
                {
                    AppDialogs.Show("الرجاء اختيار عقد للتعديل", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                // النقر المزدوج يصل هنا رغم تعطيل الزر للمؤرشف
                if (selectedContract.IsArchived)
                {
                    AppDialogs.Show(
                        ContractArchiveService.ArchivedEditBlockedMessage(
                            selectedContract.ContractNumber),
                        "عقد مؤرشف", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                    AppDialogs.Show("نوع العقد غير معروف.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "فتح العقد للتعديل", ex.InnerException ?? ex);
            }
        }

        private void ContractsDataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // النقر المزدوج على صف فقط — لا على الترويسة أو شريط التمرير
            if (e.OriginalSource is System.Windows.DependencyObject source &&
                ItemsControl.ContainerFromElement(ContractsDataGrid, source) is DataGridRow &&
                ContractsDataGrid.SelectedItem is ProfessionalContractRow)
                EditButton_Click(sender, e);
        }

        // أرشفة العقد المحدد أو إلغاؤها: إغلاق تشغيلي يخرجه من
        // القائمة الافتراضية والتنبيهات والمستحقات المعروضة دون
        // حذف سجل الاستحقاق أو أي قيد قائم — وهو البديل الحقيقي
        // الذي تشير إليه رسالة منع حذف عقد له حركة مالية.
        private async void ArchiveButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit,
                    Window.GetWindow(this)))
                return;
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
            {
                AppDialogs.Show("الرجاء اختيار عقد أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool unarchive = selectedContract.IsArchived;

            // تحذير صريح إن كان عقد الإشراف مرتبطًا بمشروع موقع
            // نشط: الأرشفة إخفاء تشغيلي لا إيقاف لاحتساب أتعاب
            // جديدة من نشاط المشروع القائم، فلا يفاجأ المستخدم
            string activeProjectWarning = string.Empty;
            if (!unarchive
                && selectedContract.Source == GlobalSearchContractSource.Supervision)
            {
                try
                {
                    using var checkContext = AppDbContextFactory.Default.CreateDbContext();
                    int activeProjects = await checkContext.SiteProjects
                        .CountAsync(p => p.SupervisionContractId == selectedContract.ID
                            && !p.IsArchived);
                    if (activeProjects > 0)
                        activeProjectWarning =
                            $"\nتنبيه: العقد مرتبط بـ {activeProjects} مشروع موقع غير مؤرشف؛ " +
                            "الأرشفة لا توقف احتساب أتعاب جديدة من نشاط ذلك المشروع، " +
                            "بل تخفي العقد من القائمة والتنبيهات والمستحقات المعروضة فقط.";
                }
                catch
                {
                    // فشل الفحص لا يمنع الأرشفة نفسها
                }
            }

            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                unarchive
                    ? $"إلغاء أرشفة {selectedContract.ContractType} رقم {selectedContract.ContractNumber} " +
                      $"للعميل «{selectedContract.ClientName}» وإعادته للقائمة والتنبيهات والمستحقات المعروضة؟"
                    : $"أرشفة {selectedContract.ContractType} رقم {selectedContract.ContractNumber} " +
                      $"للعميل «{selectedContract.ClientName}»؟\n" +
                      "سيختفي من قائمة العقود ومن التنبيهات والمستحقات المعروضة، " +
                      "دون حذف سجل الاستحقاق أو أي قيد مالي قائم ودون تغيير رصيد العميل. " +
                      "يمكن إظهاره لاحقًا بخيار «إظهار المؤرشفة» وإلغاء أرشفته." +
                      activeProjectWarning,
                unarchive ? "تأكيد إلغاء الأرشفة" : "تأكيد الأرشفة",
                yesText: unarchive ? "نعم، ألغِ الأرشفة" : "نعم، أرشف");
            if (!result)
                return;

            try
            {
                using (var context = AppDbContextFactory.Default.CreateDbContext())
                {
                    bool done = await ContractArchiveService.SetArchivedAsync(
                        context,
                        selectedContract.Source == GlobalSearchContractSource.Supervision
                            ? ProfessionalContractKind.Supervision
                            : ProfessionalContractKind.License,
                        selectedContract.ID,
                        archived: !unarchive);
                    if (!done)
                    {
                        AppDialogs.Show("تعذر العثور على العقد المحدد — حدّث القائمة وحاول من جديد.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                AppDialogs.Show(
                    unarchive
                        ? $"تم إلغاء أرشفة العقد {selectedContract.ContractNumber} بنجاح."
                        : $"تم أرشفة العقد {selectedContract.ContractNumber} بنجاح — لن يظهر في التنبيهات أو المستحقات المعروضة، وسجلاته وقيوده كما هي.",
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadContractsAsync();
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"خطأ في {(unarchive ? "إلغاء الأرشفة" : "الأرشفة")}: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Delete,
                    Window.GetWindow(this)))
                return;
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
            {
                AppDialogs.Show("الرجاء اختيار عقد للحذف", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف {selectedContract.ContractType} رقم {selectedContract.ContractNumber} " + $"للعميل «{selectedContract.ClientName}» بتاريخ {selectedContract.ContractDate:yyyy-MM-dd}؟", "تأكيد الحذف", yesText: "نعم، احذف");

            if (result)
            {
                try
                {
                    using (var context = AppDbContextFactory.Default.CreateDbContext())
                    {
                        // قواعد الحذف موحدة في الخدمة: إشراف بلا
                        // حركة يُحذف نظيفًا بشروطه وبنوده بمعاملة
                        // واحدة، وترخيص بدفعات مرتبطة يُمنع برسالة
                        var deletion = selectedContract.Source == GlobalSearchContractSource.Supervision
                            ? await ContractDeletionService.DeleteSupervisionContractAsync(
                                context, selectedContract.ID)
                            : await ContractDeletionService.DeleteLicenseContractAsync(
                                context, selectedContract.ID);
                        if (!deletion.Deleted)
                        {
                            AppDialogs.Show(deletion.BlockedMessage ?? string.Empty,
                                "الحذف ممنوع", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                    }

                    AppDialogs.Show("تم حذف العقد بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    await LoadContractsAsync();
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "حذف العقد", ex.InnerException ?? ex);
                }
            }
        }

        // ===================== إخراج العقد: مصدر نص واحد لكل الصيغ =====================
        // الطباعة/المعاينة (نافذة الطباعة الموحدة بمعاينة FlowDocument
        // من الفقرات نفسها) وWord وPDF تُبنى كلها من قائمة الفقرات
        // نفسها التي ينتجها ProfessionalContractDocumentBuilder،
        // فلا توجد نسخ نصوص متوازية تختلف بين صيغة وأخرى. قبل أي إخراج
        // يعمل حارس الحقول الإلزامية: عقد ناقص الحقول الجوهرية يُمنع من
        // الإخراج برسالة تسمي الحقول الناقصة (قرار موثق في الباني).

        private async void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            var built = await BuildSelectedContractAsync("للطباعة");
            if (built == null) return;

            var paragraphs = built.Value.Paragraphs;

            // مستند نواة بنفس فقرات العقد حرفيًا (قسم نصي واحد، بلا
            // تذييل مضاف) لحفظ HTML/Excel من نافذة الطباعة؛ المعاينة
            // والطباعة من ToFlowDocument كما كانت، وحفظ PDF بكاتب
            // العقد نفسه WritePdf — فلا يتغير نص العقد في أي صيغة.
            // نص العقد أسود أصلًا، فوضع الألوان/الأبيض والأسود لا
            // يغيّر المعاينة ولا PDF.
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    ReportType = "عقد",
                    Title = built.Value.Title,
                    EntityCode = built.Value.ContractNumber
                },
                Sections = new List<ReportSection>
                {
                    new TextSection
                    {
                        Title = "نص العقد",
                        Paragraphs = paragraphs.Select(p => p.Text).ToList()
                    }
                },
                FooterText = string.Empty
            };

            // سياقا التدقيق كما في إخراج العقد القائم: Print للطباعة
            // وExport للحفظ، بنوع «عقد» وعنوان المعاينة ورقم العقد
            // مرجعًا (كسياقي Word/PDF في هذه الصفحة).
            ExportAuditContext AuditContext(ExportAuditAction action) => new(
                action, "عقد", built.Value.Title,
                reference: built.Value.ContractNumber);

            var window = new Views.PrintPreviewWindow(
                document,
                AuditContext(ExportAuditAction.Print),
                AuditContext(ExportAuditAction.Export),
                _ => ProfessionalContractDocumentBuilder.ToFlowDocument(paragraphs),
                customPdfSave: async (_, path) =>
                {
                    // كتابة ذرية: مؤقت في نفس المجلد ثم نقل فوق الهدف.
                    var directory = Path.GetDirectoryName(
                        Path.GetFullPath(path))!;
                    var tempPath = Path.Combine(directory,
                        $".{Path.GetFileNameWithoutExtension(path)}." +
                        $"{Guid.NewGuid():N}.tmp");
                    try
                    {
                        await Task.Run(() =>
                        {
                            Directory.CreateDirectory(directory);
                            using var stream = new FileStream(tempPath,
                                FileMode.Create, FileAccess.Write);
                            ProfessionalContractDocumentBuilder.WritePdf(
                                paragraphs, stream);
                        });
                        File.Move(tempPath, path, overwrite: true);
                    }
                    catch
                    {
                        try
                        {
                            if (File.Exists(tempPath)) File.Delete(tempPath);
                        }
                        catch { /* مؤقت يتيم أفضل من إخفاء الخطأ الأصلي */ }
                        throw;
                    }
                },
                title: built.Value.Title,
                initialSaveDirectory: ClientContractFileService.EnsureClientFolder(
                    built.Value.ClientName, built.Value.ClientCode),
                suggestedSaveBaseName: Path.GetFileNameWithoutExtension(
                    ClientContractFileService.ContractFileName(
                        built.Value.ContractNumber, built.Value.ContractType,
                        built.Value.ContractDate, "pdf")));
            var owner = Window.GetWindow(this);
            if (owner != null)
                window.Owner = owner;
            window.ShowDialog();
        }
    }
}
