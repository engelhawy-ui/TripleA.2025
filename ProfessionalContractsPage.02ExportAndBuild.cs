// تصدير Word وPDF وبناء فقرات العقد.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using System.IO;
using System.Windows;
using System.Windows.Controls;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    public partial class ProfessionalContractsPage
    {

        private async void ExportWordButton_Click(object sender, RoutedEventArgs e)
        {
            // تصدير Word مباشر لا يمر بـExportService — حارس موضعي
            if (!PermissionService.RequireOrWarn(AppPermission.Export,
                    Window.GetWindow(this)))
                return;
            var built = await BuildSelectedContractAsync("للتصدير");
            if (built == null) return;

            // حفظ تلقائي في مجلد ملف العميل بلا حوار (v02.18.05)
            string savePath;
            try
            {
                savePath = ClientContractFileService.ResolveContractSavePath(
                    built.Value.ClientName, built.Value.ContractNumber,
                    built.Value.ContractType, built.Value.ContractDate, "docx",
                    built.Value.ClientCode);
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"تعذّر تجهيز مجلد ملف العميل لحفظ العقد: {ex.Message}\n" +
                    "راجع «مسار حفظ ملفات العملاء» في الإعدادات.",
                    "خطأ في الحفظ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                OpenXmlWordService.CreateRtlA4Document(
                    savePath,
                    ProfessionalContractDocumentBuilder.ToWordSpecs(built.Value.Paragraphs));
                ExportAuditRecorder.TryRecord(
                    new ExportAuditContext(ExportAuditAction.Export, "عقد", built.Value.Title,
                        reference: built.Value.ContractNumber),
                    ExportAuditOutcome.Success, "Word", savePath);
                AppDialogs.Show($"حُفظ العقد في ملف العميل:\n{savePath}", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ExportAuditRecorder.TryRecord(
                    new ExportAuditContext(ExportAuditAction.Export, "عقد", built.Value.Title,
                        reference: built.Value.ContractNumber),
                    ExportAuditOutcome.Failure, "Word", savePath, error: ex.Message);
                AppDialogs.Show($"خطأ في التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void ExportPdfButton_Click(object sender, RoutedEventArgs e)
        {
            // تصدير PDF مباشر لا يمر بـExportService — حارس موضعي
            if (!PermissionService.RequireOrWarn(AppPermission.Export,
                    Window.GetWindow(this)))
                return;
            var built = await BuildSelectedContractAsync("للتصدير");
            if (built == null) return;

            // حفظ تلقائي في مجلد ملف العميل بلا حوار (v02.18.05)
            string savePath;
            try
            {
                savePath = ClientContractFileService.ResolveContractSavePath(
                    built.Value.ClientName, built.Value.ContractNumber,
                    built.Value.ContractType, built.Value.ContractDate, "pdf",
                    built.Value.ClientCode);
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"تعذّر تجهيز مجلد ملف العميل لحفظ العقد: {ex.Message}\n" +
                    "راجع «مسار حفظ ملفات العملاء» في الإعدادات.",
                    "خطأ في الحفظ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                using (var stream = new FileStream(savePath, FileMode.CreateNew, FileAccess.Write))
                {
                    ProfessionalContractDocumentBuilder.WritePdf(built.Value.Paragraphs, stream);
                }
                ExportAuditRecorder.TryRecord(
                    new ExportAuditContext(ExportAuditAction.Export, "عقد", built.Value.Title,
                        reference: built.Value.ContractNumber),
                    ExportAuditOutcome.Success, "Pdf", savePath);
                AppDialogs.Show($"حُفظ العقد في ملف العميل:\n{savePath}", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ExportAuditRecorder.TryRecord(
                    new ExportAuditContext(ExportAuditAction.Export, "عقد", built.Value.Title,
                        reference: built.Value.ContractNumber),
                    ExportAuditOutcome.Failure, "Pdf", savePath, error: ex.Message);
                AppDialogs.Show($"خطأ في التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// يحمّل العقد المحدد، يتحقق من اكتمال حقوله الإلزامية، ويبني
        /// فقراته من المصدر الواحد. يعيد null بعد عرض رسالة عربية عند
        /// غياب التحديد/العقد أو نقص حقول جوهرية — فلا يصل أي مخرَج
        /// (طباعة أو Word أو PDF) بنص ناقص صامتًا.
        /// </summary>
        private async Task<(IReadOnlyList<ContractParagraph> Paragraphs, string ContractNumber, string Title, string ClientName, string ContractType, DateTime ContractDate, string ClientCode)?>
            BuildSelectedContractAsync(string action)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
            {
                AppDialogs.Show($"الرجاء اختيار عقد {action}", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            using (var context = AppDbContextFactory.Default.CreateDbContext())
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
                        AppDialogs.Show("تعذر العثور على العقد المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return null;
                    }

                    if (!EnsureComplete(ProfessionalContractDocumentBuilder.MissingSupervisionFields(contract)))
                        return null;

                    // بنود أتعاب النسبة النشطة تُذكر في بند الأتعاب
                    // بنسبها وأسسها كما هي محفوظة — لا النسبة
                    // العامة وحدها
                    var feeItems = await context.SupervisionFeeItems
                        .AsNoTracking()
                        .Where(i => i.SupervisionContractId == contract.ID && i.IsActive)
                        .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                        .ToListAsync();

                    return (ProfessionalContractDocumentBuilder.BuildSupervision(contract, feeItems),
                            contract.ContractNumber,
                            $"معاينة عقد إشراف {contract.ContractNumber}",
                            contract.Client?.OwnerName ?? string.Empty,
                            "عقد إشراف هندسي",
                            contract.ContractDate,
                            contract.Client?.ClientCode ?? string.Empty);
                }

                if (selectedContract.ContractType == "عقد تراخيص ورسومات")
                {
                    var contract = await context.ProfessionalLicenseContracts
                        .AsNoTracking()
                        .Include(c => c.Client)
                        .Include(c => c.Engineer)
                        .FirstOrDefaultAsync(c => c.ID == selectedContract.ID);

                    if (contract == null)
                    {
                        AppDialogs.Show("تعذر العثور على العقد المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return null;
                    }

                    if (!EnsureComplete(ProfessionalContractDocumentBuilder.MissingLicenseFields(contract)))
                        return null;

                    return (ProfessionalContractDocumentBuilder.BuildLicense(contract),
                            contract.ContractNumber,
                            $"معاينة عقد تراخيص {contract.ContractNumber}",
                            contract.Client?.OwnerName ?? string.Empty,
                            "عقد تراخيص ورسومات",
                            contract.ContractDate,
                            contract.Client?.ClientCode ?? string.Empty);
                }

                AppDialogs.Show("نوع العقد غير معروف.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
        }

        private static bool EnsureComplete(IReadOnlyList<string> missingFields)
        {
            if (missingFields.Count == 0) return true;

            AppDialogs.Show(
                "لا يمكن إخراج العقد لأنه غير مكتمل.\n" +
                "الحقول الإلزامية الناقصة:\n" +
                string.Join("\n", missingFields.Select(f => $"• {f}")) +
                "\nأكملها من «تعديل» العقد ثم حاول مجددًا.",
                "العقد غير مكتمل", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private static string SanitizeFileName(string? name)
        {
            var cleaned = string.Join("_",
                (name ?? string.Empty).Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
            return cleaned.Length == 0 ? "عقد" : cleaned;
        }

        public sealed class ProfessionalContractRow
        {
            public int ID { get; init; }
            public int ClientId { get; init; }
            // مصدر العقد (ترخيص/إشراف) — المعرف وحده يتكرر بين الجدولين
            public GlobalSearchContractSource Source { get; init; }
            public string ContractType { get; init; } = string.Empty;
            public string ContractNumber { get; init; } = string.Empty;
            public DateTime ContractDate { get; init; }
            public string ClientName { get; init; } = string.Empty;
            public string FeesDisplay { get; init; } = string.Empty;
            public bool IsArchived { get; init; }
            public string Notes { get; init; } = string.Empty;
        }
    }
}
