// SiteReportService.cs
// مرحلة 4 — توحيد تصدير تقارير الموقع (صفوف التدقيق 18-21):
// مصدر واحد لبناء مستند التقرير لكل الأنواع الأربعة (عميل/مشروع/مراحل/يوميات).
//   SiteReportData            لقطة بيانات نقية (بلا EF/WPF) قابلة للاختبار.
//   SiteReportDocumentBuilder يحوّل اللقطة إلى ReportDocument واحد؛ كل الصيغ
//                             (Excel/HTML/PDF عبر النواة، وWord للعميل) تخرج
//                             من المستند نفسه فلا يختلف المحتوى بين صيغة وأخرى.
//   SiteReportService         محمّل EF: يقرأ المشروع وملحقاته مرة واحدة ويبني.
//   SiteWordReportWriter      كاتب Word (docx) بنفس المستند وجداول حقيقية.
// لا قصّ صامت: كل الصور والملاحظات الظاهرة للعميل واليوميات تدخل كاملة
// (أُلغي Take(4)/Take(5) وقصّ اليوميات عند 60 حرفًا في الطباعة القديمة).
// التفكيك المعماري: لقطة البيانات في SiteReportData.cs، والباني في
// SiteReportDocumentBuilder*.cs، وأجزاء الخدمة في SiteReportService.*.cs
// (Snapshot/Photos/Costs/Fees)، وكاتب Word في SiteWordReportWriter*.cs —
// نقل حرفي للأعضاء بلا تغيير سلوك.
using System.IO;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    // ===== محمّل EF: لقطة واحدة ثم الباني =====

    /// <summary>
    /// خدمة تقارير الموقع الموحدة: تقرأ المشروع وملحقاته من قاعدة البيانات
    /// مرة واحدة (لقطة <see cref="SiteReportData"/>) وتبني المستند بالباني
    /// الواحد. لا توليد صيغ هنا — التصدير والطباعة عبر ExportService.
    /// </summary>
    public partial class SiteReportService
    {
        private readonly AppDbContext _context;

        public SiteReportService(AppDbContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        /// <summary>يبني مستند التقرير المطلوب للمشروع المحدد نفسه.</summary>
        public ReportDocument BuildReport(int projectId, SiteReportKind kind, SiteReportOptions? options = null)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.SiteReports, "site-report",
                (projectId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewReports);
            options ??= new SiteReportOptions();
            var data = LoadSnapshot(projectId, kind, options);
            return SiteReportDocumentBuilder.Build(
                kind, data, options,
                officeName: CompanyInfoService.CompanyName,
                logoPath: CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                officeAddress: SettingsManager.CurrentSettings?.CompanyAddress,
                officePhone: SettingsManager.CurrentSettings?.CompanyPhone);
        }

        /// <summary>ملخص واتساب ورقم العميل من لقطة تقرير العميل نفسها.</summary>
        public (string Summary, string? ClientPhone, string? ClientName)
            BuildWhatsAppSummary(int projectId)
        {
            var options = new SiteReportOptions
            {
                IncludeAttachments = true,
                IncludeNotes = true,
                IncludeDailyLogs = true,
                IncludeFinancial = true
            };
            var data = LoadSnapshot(projectId, SiteReportKind.Client, options);
            return (ClientProjectReportBuilder.BuildWhatsAppSummary(data, DateTime.Now),
                data.Client?.PhoneNumber, data.Client?.OwnerName);
        }

        /// <summary>حفظ تاريخ آخر إصدار بعد تصدير ناجح فقط.</summary>
        public void MarkClientReportIssued(int projectId, DateTime issuedAt)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.SiteReports, "site-report",
                (projectId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            var project = _context.SiteProjects.FirstOrDefault(p => p.Id == projectId);
            if (project == null) return;
            project.LastClientReportIssuedAt = issuedAt;
            _context.SaveChanges();
        }
    }
}
