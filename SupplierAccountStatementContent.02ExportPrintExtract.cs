// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SupplierAccountStatementContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class SupplierAccountStatementContent
    {
        // ---------- تصدير/طباعة عبر نواة التصدير الموحدة (مرحلة 2) ----------

        /// <summary>
        /// لقطة واحدة لحظة الضغط: تُقرأ قيم الفلاتر الحالية (مورد/عميل/فترة)
        /// ويُعاد الاستعلام بها من قاعدة البيانات، فلا يخرج عنوان أو فترة
        /// جديدة فوق بيانات شاشة قديمة لم تُطبَّق فلاترها بعد. تعريفات
        /// الافتتاحي/المدين/الدائن/الرصيد هي تعريفات الشاشة نفسها دون تغيير:
        /// الافتتاحي كل ما قبل «من تاريخ» بنفس فلتر العميل، والمدين فواتير
        /// الفترة، والدائن مدفوعات الفترة، والرصيد = افتتاحي + مدين − دائن.
        /// فواتير العميل المباشرة (Payer != Office) خارج الافتتاحي والمدين
        /// والرصيد في الشاشة والمخرجات معًا، وتظهر بقسم توثيقي مستقل
        /// ببنودها وحالتها وإجمالي خارج الرصيد، بنفس فلاتر التاريخ/العميل.
        /// </summary>
        private SupplierStatementSnapshot? CaptureSnapshot()
        {
            if (SelectedSupplier == null || SelectedSupplier.ID == 0)
            {
                AppDialogs.Show("الرجاء تحديد مورد أولًا.", "كشف حساب المورد",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            if (FromDate.HasValue && ToDate.HasValue && FromDate.Value.Date > ToDate.Value.Date)
            {
                AppDialogs.Show("تاريخ البداية بعد تاريخ النهاية — راجع الفترة.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            int supplierId = SelectedSupplier.ID;
            string supplierName = SelectedSupplier.Name;
            int? clientId = SelectedClientFilter is { ID: not 0 } ? SelectedClientFilter.ID : null;
            string? clientName = clientId.HasValue ? SelectedClientFilter!.OwnerName : null;
            DateTime? from = FromDate;
            DateTime? to = ToDate;

            using var context = new AppDbContext();
            var invoicesQuery = context.PurchaseInvoices
                .AsNoTracking()
                .Include(pi => pi.Client)
                .Include(pi => pi.Items)
                .Where(pi => pi.SupplierOrContractorId == supplierId);
            var paymentsQuery = context.SupplierPayments
                .AsNoTracking()
                .Include(sp => sp.PurchaseInvoice)
                .ThenInclude(pi => pi!.Client)
                .Include(sp => sp.Client)
                .Where(sp => sp.SupplierOrContractorId == supplierId);

            if (from.HasValue)
            {
                invoicesQuery = invoicesQuery.Where(pi => pi.InvoiceDate >= from.Value);
                paymentsQuery = paymentsQuery.Where(sp => sp.PaymentDate >= from.Value);
            }
            if (to.HasValue)
            {
                DateTime endDate = to.Value.Date.AddDays(1);
                invoicesQuery = invoicesQuery.Where(pi => pi.InvoiceDate < endDate);
                paymentsQuery = paymentsQuery.Where(sp => sp.PaymentDate < endDate);
            }
            if (clientId.HasValue)
            {
                invoicesQuery = invoicesQuery.Where(pi => pi.ClientId == clientId.Value);
                paymentsQuery = paymentsQuery.Where(
                    SupplierPaymentClientAttribution.ForClient(clientId.Value));
            }

            var invoices = invoicesQuery
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID).ToList();
            var payments = paymentsQuery
                .OrderBy(sp => sp.PaymentDate).ThenBy(sp => sp.ID).ToList();

            // رصيد افتتاحي بنفس تعريف الشاشة: كل ما قبل «من تاريخ» وبنفس
            // فلتر العميل، ومن فواتير المكتب ودفعاته العادية فقط
            decimal openingBalance = 0;
            if (from.HasValue)
            {
                var priorInvoices = context.PurchaseInvoices
                    .Where(pi => pi.SupplierOrContractorId == supplierId
                                 && pi.Payer == PurchaseInvoicePayer.Office
                                 && pi.InvoiceDate < from.Value);
                var priorPayments = context.SupplierPayments
                    .Where(sp => sp.SupplierOrContractorId == supplierId
                                 && (sp.PurchaseInvoice == null
                                     || sp.PurchaseInvoice.Payer == PurchaseInvoicePayer.Office)
                                 && sp.PaymentDate < from.Value);
                if (clientId.HasValue)
                {
                    priorInvoices = priorInvoices.Where(pi => pi.ClientId == clientId.Value);
                    priorPayments = priorPayments.Where(
                        SupplierPaymentClientAttribution.ForClient(clientId.Value));
                }
                openingBalance = (priorInvoices.Sum(pi => (decimal?)pi.TotalAmount) ?? 0)
                               - (priorPayments.Sum(sp => (decimal?)sp.Amount) ?? 0);
            }
            var (certificateMovements, certificateOpeningNet) =
                LoadCertificateLedger(
                    context, supplierId, from, to, clientId);
            openingBalance += certificateOpeningNet;

            return new SupplierStatementSnapshot
            {
                OfficeName = CompanyInfoService.CompanyName,
                LogoPath = CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                SupplierName = supplierName,
                ClientFilterName = clientName,
                FromDate = from,
                ToDate = to,
                OpeningBalance = openingBalance,
                Invoices = invoices,
                Payments = payments,
                CertificateMovements = certificateMovements,
                IssuedAt = DateTime.Now,
                UserName = App.CurrentUsername
            };
        }

        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var snapshot = CaptureSnapshot();
                if (snapshot == null)
                    return;
                var document = SupplierStatementReportBuilder.Build(snapshot);
                // الشاشة تطابق اللقطة المصدَّرة حتى لا تبقى بيانات قديمة تحت فلاتر جديدة
                LoadAccountStatement();
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تصدير كشف حساب المورد", ex, "خطأ في التصدير");
            }
        }

        /// <summary>
        /// طباعة الكشف عبر نافذة الطباعة الجديدة: معاينة BuildGeneric
        /// من مستند النواة نفسه (نفس شكل الشاشة/التصدير: حركات
        /// متداخلة مرتبة بالتاريخ)، وطباعة مباشرة على طابعة
        /// مختارة بسياق تدقيق Print، وحفظ من النافذة بسياق Export —
        /// لا PDF مؤقت ولا ShellPrintService.
        /// </summary>
        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var snapshot = CaptureSnapshot();
                if (snapshot == null)
                    return;
                var document = SupplierStatementReportBuilder.Build(snapshot);
                LoadAccountStatement();

                var window = new Views.PrintPreviewWindow(
                    document,
                    ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print),
                    ExportAuditRecorder.FromDocument(document, ExportAuditAction.Export),
                    mode => ReceiptFlowDocumentBuilder.BuildGeneric(document, mode),
                    title: document.Header.Title)
                {
                    Owner = Window.GetWindow(this)
                };
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "طباعة كشف حساب المورد", ex, "خطأ في الطباعة");
            }
        }

        /// <summary>
        /// مستخلص مقاول عن بند (فاتورة) واحد أو أكثر من فواتير
        /// الكشف الظاهرة: نفس لقطة الطباعة/التصدير لحظة الضغط
        /// (مورد وفترة وعميل/مشروع كما هي مختارة في الكشف حاليًا)
        /// تحدد البنود المعروضة للاختيار، والمدفوع من كل بند كل
        /// دفعات الموردين المرتبطة بفاتورته حتى تاريخ الإصدار
        /// (تُقرأ هنا بلا حد فترة حتى لا يظهر متبقٍّ أكبر من
        /// الحقيقي). المستخلص مستند عرض/اعتماد فقط: لا يغيّر أي
        /// بيانات مالية ولا يرحّل قيودًا، ويُطبع ويُصدَّر من نافذة
        /// الطباعة القائمة نفسها بسياقَي تدقيق Print/Export.
        /// </summary>
        private void ExtractButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var snapshot = CaptureSnapshot();
                if (snapshot == null)
                    return;
                if (snapshot.Invoices.Count == 0)
                {
                    AppDialogs.Show(
                        "لا توجد فواتير للمقاول/المورد في الفترة والعميل/المشروع " +
                        "المختارين حاليًا في الكشف — غيّر الفترة أو العميل ثم حاول مجددًا.",
                        "مستخلص مقاول", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // دفعات البنود الظاهرة كلها بلا حد فترة: الفترة
                // حددت البنود، والمدفوع/المتبقي حتى تاريخ الإصدار.
                var invoiceIds = snapshot.Invoices.Select(pi => pi.ID).ToList();
                List<SupplierPayment> linkedPayments;
                using (var context = new AppDbContext())
                {
                    linkedPayments = context.SupplierPayments
                        .AsNoTracking()
                        .Where(sp => sp.PurchaseInvoiceId.HasValue
                                     && invoiceIds.Contains(sp.PurchaseInvoiceId.Value))
                        .ToList();
                }

                var lines = SupplierExtractLogic.BuildLines(
                    snapshot.Invoices, linkedPayments);
                // اسم عرض العميل بالقطعة كما في قائمة الفلتر، لا الاسم وحده
                string? clientDisplayName =
                    SelectedClientFilter is { ID: not 0 }
                        ? SelectedClientFilter.DisplayName
                        : null;

                var selectionWindow = new Views.SupplierExtractSelectionWindow(
                    lines,
                    snapshot.SupplierName,
                    clientDisplayName,
                    SupplierStatementReportBuilder.PeriodText(
                        snapshot.FromDate, snapshot.ToDate))
                {
                    Owner = Window.GetWindow(this)
                };
                if (selectionWindow.ShowDialog() != true)
                    return;

                // خيارات التعليق/الاستقطاعات من نافذة الاختيار:
                // عرض واعتماد في المستند فقط، بلا أي ترحيل.
                var document = SupplierExtractLogic.BuildDocument(
                    snapshot.OfficeName,
                    snapshot.LogoPath,
                    snapshot.SupplierName,
                    clientDisplayName,
                    snapshot.FromDate,
                    snapshot.ToDate,
                    selectionWindow.SelectedLines,
                    DateTime.Now,
                    snapshot.UserName,
                    selectionWindow.Options);
                // الشاشة تطابق لقطة المستخلص كما في الطباعة/التصدير
                LoadAccountStatement();

                var window = new Views.PrintPreviewWindow(
                    document,
                    ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print),
                    ExportAuditRecorder.FromDocument(document, ExportAuditAction.Export),
                    mode => ReceiptFlowDocumentBuilder.BuildGeneric(document, mode),
                    title: document.Header.Title)
                {
                    Owner = Window.GetWindow(this)
                };
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إصدار المستخلص", ex);
            }
        }
    }
}
