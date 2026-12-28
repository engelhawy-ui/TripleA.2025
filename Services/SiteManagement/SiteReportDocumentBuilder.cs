// SiteReportDocumentBuilder.cs
// الباني الواحد لمستند تقرير الموقع: المدخل والأقسام المشتركة ومساعدات العرض. بقية الأقسام في SiteReportDocumentBuilder.Sections.cs وSiteReportDocumentBuilder.Financial.cs — نُقلت حرفيًا من SiteReportService.cs بلا تغيير سلوك.
using System.IO;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    // ===== الباني الواحد =====

    /// <summary>
    /// يبني ReportDocument واحدًا لأي نوع تقرير موقع من لقطة البيانات.
    /// قلب نقي بلا EF/WPF: يُختبر ببيانات اصطناعية، وكل الصيغ تقرأ المستند نفسه.
    /// </summary>
    public static partial class SiteReportDocumentBuilder
    {
        public static ReportDocument Build(
            SiteReportKind kind,
            SiteReportData data,
            SiteReportOptions? options = null,
            string? officeName = null,
            string? logoPath = null,
            DateTime? issuedAt = null,
            string? officeAddress = null,
            string? officePhone = null)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            options ??= new SiteReportOptions();

            var (title, reportType) = kind switch
            {
                SiteReportKind.Client => ("تقرير متابعة المشروع", "تقرير_عميل_موقع"),
                SiteReportKind.Project => ("تقرير المشروع", "تقرير_مشروع_موقع"),
                SiteReportKind.Stages => ("تقرير المراحل", "تقرير_مراحل_موقع"),
                SiteReportKind.DailyLogs => ("تقرير اليوميات", "تقرير_يوميات_موقع"),
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "نوع تقرير موقع غير معروف.")
            };

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    // قيم مكتب حقيقية فقط: الافتراضيات المزروعة في
                    // الإعدادات («Default Address» واسم المكتب
                    // الافتراضي) تُعامل كغياب وتُخفى لا تُطبع.
                    OfficeName = ContractAutoFillLogic.CleanOfficeValue(officeName),
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
                    ReportType = reportType,
                    Title = title,
                    EntityName = data.ProjectName,
                    EntityCode = string.IsNullOrWhiteSpace(data.ProjectCode) ? null : data.ProjectCode,
                    IssuedAt = issuedAt ?? DateTime.Now
                }
            };

            switch (kind)
            {
                case SiteReportKind.Client:
                    ClientProjectReportBuilder.Build(
                        document, data, options, issuedAt ?? DateTime.Now);
                    break;
                case SiteReportKind.Project:
                    BuildProject(document, data);
                    break;
                case SiteReportKind.Stages:
                    document.Sections.Add(ProjectSummary(data, includeCounts: true));
                    document.Sections.Add(StagesTable(data));
                    break;
                case SiteReportKind.DailyLogs:
                    document.Sections.Add(ProjectSummary(data, includeCounts: true));
                    document.Sections.Add(DailyLogsTable(data));
                    break;
            }

            // عنوان/هاتف المكتب الحقيقيان سطر ترويسة واحد؛ الغائب
            // أو الافتراضي يُخفى (MissingOfficeFields تسميه لمن
            // يراجع الإعدادات، ولا يظهر للعميل).
            var officeLine = OfficeContactLine(officeAddress, officePhone);
            if (officeLine != null
                && !document.Header.AppliedFilters.Contains(officeLine))
            {
                document.Header.AppliedFilters.Insert(0, officeLine);
            }

            document.ThrowIfInvalid();
            return document;
        }

        /// <summary>سطر عنوان/هاتف المكتب بالحاضر الحقيقي فقط، أو null.</summary>
        internal static string? OfficeContactLine(
            string? officeAddress, string? officePhone)
        {
            var parts = new List<string>();
            var address = ContractAutoFillLogic.CleanOfficeValue(officeAddress);
            var phone = ContractAutoFillLogic.CleanOfficeValue(officePhone);
            if (address.Length > 0)
                parts.Add("عنوان المكتب: " + address);
            if (phone.Length > 0)
                parts.Add("هاتف المكتب: " + phone);
            return parts.Count == 0 ? null : string.Join(" — ", parts);
        }

        /// <summary>
        /// حقول إعدادات المكتب الناقصة أو الافتراضية بأسمائها،
        /// لتقريرها لمن يعبّئ الإعدادات بدل طبعها في التقرير.
        /// </summary>
        public static IReadOnlyList<string> MissingOfficeFields(
            string? officeName, string? officeAddress, string? officePhone)
        {
            var missing = new List<string>();
            if (ContractAutoFillLogic.CleanOfficeValue(officeName).Length == 0)
                missing.Add("اسم المكتب");
            if (ContractAutoFillLogic.CleanOfficeValue(officeAddress).Length == 0)
                missing.Add("عنوان المكتب");
            if (ContractAutoFillLogic.CleanOfficeValue(officePhone).Length == 0)
                missing.Add("هاتف المكتب");
            return missing;
        }

        private static void BuildProject(ReportDocument document, SiteReportData data)
        {
            document.Sections.Add(ProjectSummary(data, includeCounts: true));

            var paragraphs = new List<string>();
            if (!string.IsNullOrWhiteSpace(data.Description))
                paragraphs.Add($"الوصف: {data.Description}");
            if (!string.IsNullOrWhiteSpace(data.GeneralNotes))
                paragraphs.Add($"ملاحظات عامة: {data.GeneralNotes}");
            if (paragraphs.Count > 0)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "وصف المشروع وملاحظاته",
                    Paragraphs = paragraphs
                });
            }

            document.Sections.Add(StagesTable(data));

            // تقرير المشروع يعرض تكاليفه وتحمل العميل وأتعابه أسطرًا
            // مستقلة دائمًا (تقرير داخلي) متى حُمّلت اللقطة المالية.
            AddFinancial(document, data, includeClientBalance: false);
        }

        // ----- أقسام مشتركة -----

        private static SummarySection ProjectSummary(SiteReportData data, bool includeCounts)
        {
            // القيم الحقيقية فقط: الفارغ يُحذف سطره بدل «غير محدد»
            // المتكررة التي تطيل التقرير وتصنع فراغًا.
            var metrics = new List<SummaryMetric>();
            AddText(metrics, "اسم المشروع", data.ProjectName);
            AddText(metrics, "كود المشروع", data.ProjectCode);
            AddText(metrics, "العميل", data.Client?.OwnerName);
            metrics.Add(Text("الحالة", DeriveStatus(data)));
            metrics.Add(new SummaryMetric("نسبة الإنجاز",
                ReportValue.FromPercent(data.ProgressPercentage / 100m)));
            AddText(metrics, "نوع المشروع", data.ProjectTypeName);

            if (includeCounts)
            {
                AddText(metrics, "عنوان الموقع", data.SiteAddress);
                AddText(metrics, "المدينة", data.City);
                AddText(metrics, "رقم القطعة", data.PieceNumber);
                AddText(metrics, "الحي", data.Client?.DistrictNumber);
                AddText(metrics, "المجاورة", data.Client?.NeighborhoodNumber);
                AddText(metrics, "طبيعة العمل", data.WorkNature);
                AddDate(metrics, "تاريخ العقد", data.ContractDate);
                AddDate(metrics, "البدء المخطط", data.PlannedStartDate);
                AddDate(metrics, "الانتهاء المخطط", data.PlannedEndDate);
                AddText(metrics, "المهندس المسؤول", data.ResponsibleEngineerName);
                AddText(metrics, "المقاول",
                    data.ContractorName ?? data.ContractorContact?.Name);
                metrics.Add(new SummaryMetric("عدد المراحل", ReportValue.FromNumber(data.Stages.Count)));
                metrics.Add(new SummaryMetric("عدد اليوميات", ReportValue.FromNumber(Math.Max(data.DailyLogsCount, data.DailyLogs.Count))));
            }

            return new SummarySection { Title = "معلومات المشروع", Metrics = metrics };
        }

        /// <summary>
        /// حالة المشروع مشتقة من مراحله (نفس قاعدة تقرير العميل القديم،
        /// موحّدة الآن لكل الأنواع). بلا مراحل تبقى الحالة المسجلة —
        /// القديم كان يحوّل غياب المراحل إلى «مكتملة» عبر All() على قائمة فارغة.
        /// </summary>
        private static string DeriveStatus(SiteReportData data)
        {
            if (data.Stages.Count == 0)
                return string.IsNullOrWhiteSpace(data.Status) ? "غير محدد" : data.Status;
            if (data.Stages.Any(s => s.Status == "قيد التنفيذ")) return "قيد التنفيذ";
            if (data.Stages.Any(s => s.Status == "متوقفة")) return "متوقفة";
            // مشروع متوقف صراحة ومراحله المسجلة مكتملة كلها:
            // التوقف حالة المشروع القائمة فلا يُعرض «مكتملة»
            // ما لم توجد مرحلة جارية تناقضه (عولجت أعلاه).
            if (data.Status == "متوقفة"
                && !data.Stages.Any(s => s.Status == "قيد التنفيذ"))
                return "متوقفة";
            if (data.Stages.All(s => s.Status == "مكتملة")) return "مكتملة";
            if (data.Stages.All(s => s.Status == "لم تبدأ")) return "لم تبدأ";
            return string.IsNullOrWhiteSpace(data.Status) ? "غير محدد" : data.Status;
        }

        // ----- مساعدات عرض -----

        private static SummaryMetric Text(string label, string? value)
            => new(label, ReportValue.FromText(string.IsNullOrWhiteSpace(value) ? "غير محدد" : value));

        private static void AddText(
            List<SummaryMetric> metrics, string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                metrics.Add(Text(label, value.Trim()));
        }

        private static void AddDate(
            List<SummaryMetric> metrics, string label, DateTime? value)
        {
            if (value.HasValue)
                metrics.Add(new SummaryMetric(label, ReportValue.FromDate(value.Value)));
        }
    }
}
