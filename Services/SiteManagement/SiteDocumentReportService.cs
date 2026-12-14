// SiteDocumentReportService.cs
// مرحلة 4 — توحيد تصدير تقارير الموقع: كانت هذه الخدمة تبني تقارير
// المشروع/المراحل/اليوميات بمنطقها الخاص (PDF iText + نص للطباعة القديمة
// يقصّ اليوميات عند 60 حرفًا). الآن واجهة رقيقة فوق الباني الواحد
// SiteReportDocumentBuilder عبر SiteReportService — لا منطق مكرر باقٍ،
// وكل الصيغ (Excel/HTML/PDF) والطباعة تخرج من المستند نفسه.
using System;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>
    /// واجهة رقيقة لتقارير المشروع/المراحل/اليوميات فوق
    /// <see cref="SiteReportService"/> — محفوظة لتوافق المستدعين القائمين.
    /// </summary>
    public class SiteDocumentReportService
    {
        private readonly SiteReportService _reports;

        public SiteDocumentReportService(AppDbContext context)
        {
            _reports = new SiteReportService(
                context ?? throw new ArgumentNullException(nameof(context)));
        }

        /// <summary>مستند تقرير المشروع (معلومات + مراحل) جاهز لأي صيغة.</summary>
        public ReportDocument BuildProjectReportDocument(int projectId)
            => _reports.BuildReport(projectId, SiteReportKind.Project);

        /// <summary>مستند تقرير المراحل جاهز لأي صيغة.</summary>
        public ReportDocument BuildStagesReportDocument(int projectId)
            => _reports.BuildReport(projectId, SiteReportKind.Stages);

        /// <summary>مستند تقرير اليوميات بنصها الكامل جاهز لأي صيغة.</summary>
        public ReportDocument BuildDailyLogsReportDocument(int projectId)
            => _reports.BuildReport(projectId, SiteReportKind.DailyLogs);
    }
}
