// ClientProjectReportBuilder.Summary.cs
// جزء من ClientProjectReportBuilder: الغلاف والملخص التنفيذي وبيانات المشروع — نُقل حرفيًا من ClientProjectReportBuilder.cs بلا تغيير سلوك.
using System.Globalization;
using System.IO;
using System.IO.Compression;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class ClientProjectReportBuilder
    {
        // ----- الأقسام -----

        private static SummarySection Cover(
            SiteReportData data, DateTime issuedAt)
        {
            // معنى الحقول كما في شاشة إدخال العميل (ClientPieceLogic):
            // خانة «رقم الحي» DistrictNumber وخانة «رقم المجاور»
            // NeighborhoodNumber — لا يُقلب أيٌّ منهما هنا.
            // فترة التقرير في ترويسة المخرَج مرة واحدة فلا
            // تُكرَّر في الغلاف، والفارغ يُحذف لا «غير محدد».
            var metrics = new List<SummaryMetric>();
            AddText(metrics, "المشروع", data.ProjectName);
            AddText(metrics, "العميل", data.Client?.OwnerName);
            AddText(metrics, "رقم القطعة",
                data.Client?.PieceNumber ?? data.PieceNumber);
            AddText(metrics, "الحي", data.Client?.DistrictNumber);
            AddText(metrics, "المجاورة", data.Client?.NeighborhoodNumber);
            AddText(metrics, "رقم التقرير", ReportNumber(data, issuedAt));
            metrics.Add(new SummaryMetric("تاريخ إصدار التقرير",
                ReportValue.FromDate(issuedAt.Date)));
            AddText(metrics, "المهندس المسؤول",
                data.ResponsibleEngineerName ?? data.Contract?.EngineerName);
            return NoExcel(new SummarySection { Title = "غلاف التقرير", Metrics = metrics });
        }

        /// <summary>
        /// صورة غلاف حقيقية من المشروع: صورة الغلاف المضبوطة،
        /// وإلا أحدث صورة تنفيذ مختارة داخل فترة التقرير، وإلا
        /// أحدث صورة مختارة موسومة بتاريخها. لا صورة مولدة ولا
        /// صورة مشروع آخر، وغياب البايتات يعني لا قسم صورة.
        /// </summary>
        private static ImageSection? CoverPhoto(
            SiteReportData data, DateTime periodStart)
        {
            if (data.CoverImageBytes is { Length: > 0 })
            {
                return new ImageSection
                {
                    Title = "صورة المشروع",
                    IncludeInExcel = false,
                    PngBytes = data.CoverImageBytes,
                    Caption = $"{data.ProjectName} — صورة غلاف المشروع",
                    EmptyText = "صورة غلاف المشروع غير متوفرة على هذا الجهاز.",
                    DataTableNote = "صورة غلاف — تظهر في PDF وHTML وWord فقط.",
                    MaxHeightPt = 300
                };
            }
            var selected = SelectPhotos(data)
                .Where(ph => ph.ImageBytes is { Length: > 0 }).ToList();
            var photo = selected
                .Where(ph => !IsHistoricalPhoto(data, ph, periodStart))
                .OrderByDescending(ph => ph.CapturedAt ?? ph.UploadedAt)
                .FirstOrDefault()
                ?? selected.OrderByDescending(ph => ph.CapturedAt ?? ph.UploadedAt)
                    .FirstOrDefault();
            if (photo == null)
                return null;
            var captured = photo.CapturedAt ?? photo.UploadedAt;
            return new ImageSection
            {
                Title = "صورة المشروع",
                IncludeInExcel = false,
                PngBytes = photo.ImageBytes,
                Caption = $"{photo.StageName ?? data.ProjectName} — " +
                          $"{SiteTimelineAnalyzer.Fmt(captured)}" +
                          (IsHistoricalPhoto(data, photo, periodStart)
                              ? " — توثيق تاريخي للموقع" : string.Empty) +
                          // وصف المختارة صراحة فقط؛ التلقائية مخفي
                          (photo.ShowInClientReport == true
                           && !string.IsNullOrWhiteSpace(photo.Description)
                              ? $" — {photo.Description.Trim()}"
                              : string.Empty),
                EmptyText = "صورة المشروع غير متوفرة على هذا الجهاز.",
                DataTableNote = "صورة غلاف — تظهر في PDF وHTML وWord فقط.",
                MaxHeightPt = 300
            };
        }

        private static SummarySection ExecutiveSummary(
            SiteReportData data, SiteTimelineAnalytics a,
            List<SiteReportNote> decisions, DateTime issuedAt,
            bool includeFinancial = false)
        {
            var metrics = new List<SummaryMetric>
            {
                Text("مؤشر الحالة العام", a.StatusIndicator),
                Text("الحالة", a.IsPaused && a.PauseReasonVisible != null
                    ? $"{a.StatusText} — السبب: {a.PauseReasonVisible}"
                    : a.StatusText),
                new("الإنجاز الفعلي",
                    ReportValue.FromPercent(a.ActualProgress / 100m), SummaryEmphasis.Total)
            };
            if (a.ScopeCompleted)
            {
                metrics.Add(Text("نطاق العمل", "مكتمل بالكامل"));
            }
            else if (a.HasPlannedSchedule)
            {
                metrics.Add(new SummaryMetric("الإنجاز المخطط حتى اليوم",
                    ReportValue.FromPercent(a.PlannedProgress / 100m)));
            }
            else
            {
                // لا نسبة مخططة مخترعة من الفعلي عند غياب التواريخ.
                metrics.Add(Text("الخطة الزمنية", "لا توجد خطة زمنية مسجلة"));
            }
            if (data.Stages.Count > 0)
            {
                metrics.Add(Text("المراحل المسجلة",
                    $"{data.Stages.Count(s => s.Status == "مكتملة")} مكتملة " +
                    $"من {data.Stages.Count} مرحلة"));
            }
            var lastExecuted = data.Stages
                .Where(st => st.ActualEndDate.HasValue)
                .OrderByDescending(st => st.ActualEndDate).FirstOrDefault();
            if (lastExecuted?.ActualEndDate is { } lastEnd)
            {
                metrics.Add(Text("آخر مرحلة منفذة",
                    $"{lastExecuted.StageName} — انتهت " +
                    $"{SiteTimelineAnalyzer.Fmt(lastEnd)}؛ نهاية فترة " +
                    "التقرير هي تاريخ إصداره وإقفال حساباته."));
            }
            // تنبيه النطاق: اكتمال المسجل لا يعني اكتمال المبنى
            // أو التشطيبات أو أي عمل خارج نطاق هذا التقرير.
            metrics.Add(Text("حدود نسبة الإنجاز",
                "النسبة تخص نطاق الأعمال المسجل في هذا التقرير فقط، " +
                "ولا تعني بالضرورة اكتمال جميع أعمال المبنى أو " +
                "التشطيبات أو أي أعمال خارج هذا النطاق."));
            if (includeFinancial && data.Client != null
                && data.Client.IncomeTotal != 0m)
            {
                metrics.Add(new SummaryMetric("إجمالي المقبوضات",
                    ReportValue.FromMoney(data.Client.IncomeTotal),
                    SummaryEmphasis.Income));
            }
            metrics.Add(Text("أين نحن من الجدول الزمني", a.ScheduleSentence));
            if (a.CurrentStage != null)
            {
                metrics.Add(Text("المرحلة الحالية",
                    $"{a.CurrentStage.StageName} — {PercentText(a.CurrentStage.ProgressPercentage)}"));
            }
            if (a.PlannedDelivery.HasValue)
            {
                metrics.Add(new SummaryMetric("التسليم المخطط",
                    ReportValue.FromDate(a.PlannedDelivery.Value.Date)));
            }
            if (a.ExpectedDelivery.HasValue)
            {
                metrics.Add(Text("التسليم المتوقع (تقديري)",
                    $"{SiteTimelineAnalyzer.Fmt(a.ExpectedDelivery.Value)} — تقدير مبني على المخطط والتوقفات والتأخير الحالي"));
            }
            if (decisions.Count > 0)
            {
                metrics.Add(Text("أهم قرار مطلوب من العميل",
                    decisions[0].Title + (decisions[0].DueDate.HasValue
                        ? $" — قبل {SiteTimelineAnalyzer.Fmt(decisions[0].DueDate.Value)}"
                        : string.Empty)));
            }
            if (!a.ScopeCompleted)
                metrics.Add(Text("موعد التقرير التالي", NextReportText(data, issuedAt)));
            if (a.DelayDays > 0)
            {
                metrics.Add(Text("خطة معالجة التأخير",
                    a.NextStage != null
                        ? $"تقديم بدء «{a.NextStage.StageName}» فور إنهاء المرحلة الحالية ومتابعة المعوقات المفتوحة أدناه؛ " +
                          "أي قرار مطلوب من العميل مذكور بموعدِه حتى لا يزيد التأخير."
                        : "متابعة المعوقات المفتوحة أدناه وإغلاقها بمواعيدها؛ أي قرار مطلوب من العميل مذكور بموعدِه."));
            }
            return NoExcel(new SummarySection { Title = "الملخص التنفيذي", Metrics = metrics });
        }

        private static string NextReportText(SiteReportData data, DateTime issuedAt)
        {
            if (data.LastClientReportIssuedAt.HasValue)
            {
                var interval = Math.Max(1, (issuedAt.Date - data.LastClientReportIssuedAt.Value.Date).Days);
                return $"{SiteTimelineAnalyzer.Fmt(issuedAt.Date.AddDays(interval))} " +
                       $"(بنفس فاصل التقرير السابق: {interval} يومًا)";
            }
            return $"{SiteTimelineAnalyzer.Fmt(issuedAt.Date.AddDays(14))} " +
                   "(مقترح بعد أسبوعين ما لم يُتفق على غيره)";
        }

        private static SummarySection? ProjectData(SiteReportData data)
        {
            // القيم الحقيقية فقط: حقل فارغ يُحذف سطره، وقسم كله
            // فارغ يُحذف كله بدل صفوف «غير محدد» تصنع فراغًا.
            var metrics = new List<SummaryMetric>();
            AddText(metrics, "نوع المشروع", data.ProjectTypeName);
            AddText(metrics, "طبيعة العمل", data.WorkNature);
            AddText(metrics, "المدينة", data.City ?? data.Client?.PieceCity);
            AddText(metrics, "النموذج", data.Client?.Model);
            AddText(metrics, "الأدوار", data.Client?.FloorsText);
            if (data.Client?.LandArea is { } area && area > 0)
            {
                metrics.Add(new SummaryMetric("مساحة الأرض (م²)",
                    ReportValue.FromQuantity(area)));
            }
            AddText(metrics, "عقد الإشراف",
                data.Contract?.ContractNumber ?? data.Fees?.ContractNumber);
            AddText(metrics, "المهندس المسؤول",
                data.ResponsibleEngineerName ?? data.Contract?.EngineerName);
            AddText(metrics, "المقاول الحالي",
                data.ContractorName ?? data.ContractorContact?.Name
                ?? data.Stages.LastOrDefault(
                    s => !string.IsNullOrWhiteSpace(s.Contractor))?.Contractor);
            AddText(metrics, "حالة الترخيص", data.LicenseStatusText);
            return metrics.Count == 0 ? null
                : NoExcel(new SummarySection
                    { Title = "بيانات المشروع", Metrics = metrics });
        }
    }
}
