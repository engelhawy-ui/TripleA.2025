using System;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// تعميم نافذة المعاينة/الطباعة على تقارير النواة: نفس
    /// ReportDocument الذي كان يُولَّد PDF مؤقتًا ويُرسل للطابعة
    /// الافتراضية عبر التطبيق المقترن يذهب الآن إلى
    /// Views.PrintPreviewWindow — معاينة BuildGeneric كما ستخرج
    /// (جداول تنكسر عبر الصفحات صفًا صفًا بترويسة مكررة تقديريًا،
    /// واتجاه افتراضي أفقي للجداول أعرض من 6 أعمدة كما في PDF)،
    /// وطباعة مباشرة على طابعة مختارة بالنسخ والاتجاه والمقاس
    /// والألوان، وحفظ PDF/HTML/Excel من النافذة نفسها عبر
    /// ExportService. لا يتغير محتوى أي تقرير ولا أرقامه.
    /// التدقيق كما كان: سياق Print من المستند نفسه
    /// (ExportAuditRecorder.FromDocument) للطباعة، وسياق Export
    /// من المستند نفسه لحفظ نسخة من النافذة.
    /// </summary>
    public static class ReportPrintHelper
    {
        /// <summary>
        /// فتح نافذة معاينة/طباعة التقرير حوارية. الإلغاء بلا أثر،
        /// وغياب الطابعات لا يعطّل الحفظ من النافذة.
        /// </summary>
        /// <param name="document">مستند التقرير الحالي كما هو.</param>
        /// <param name="owner">النافذة المالكة إن وُجدت.</param>
        public static void ShowPrintWindow(ReportDocument document, Window? owner)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));

            // نافذة المعاينة/الطباعة للطباعة والحفظ معًا؛ من لا يملك
            // صلاحية الطباعة (Viewer/Employee) لا يفتحها أصلًا،
            // وأزرار الحفظ داخلها محروسة بصلاحية التصدير أيضًا.
            ExportService.ApplyTrialWatermark(document);
            if (!PermissionService.RequireOrWarn(AppPermission.Print, owner))
                return;

            var window = new Views.PrintPreviewWindow(
                document,
                ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print),
                ExportAuditRecorder.FromDocument(document, ExportAuditAction.Export),
                mode => ReceiptFlowDocumentBuilder.BuildGeneric(document, mode),
                title: document.Header.Title);
            if (owner != null)
                window.Owner = owner;
            window.ShowDialog();
        }
    }
}
