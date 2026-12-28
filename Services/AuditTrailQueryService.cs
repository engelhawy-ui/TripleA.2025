using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>سطر موحد في شاشة سجل التدقيق مهما كان مصدره.</summary>
    public sealed class AuditTrailRow
    {
        public DateTimeOffset Timestamp { get; init; }
        /// <summary>تغييرات بيانات / دخول وصلاحيات / نسخ واستعادة ومزامنة / طباعة وتصدير / موقع</summary>
        public string Category { get; init; } = string.Empty;
        public string Actor { get; init; } = string.Empty;
        public string Summary { get; init; } = string.Empty;
        public string Details { get; init; } = string.Empty;

        public string TimestampText =>
            Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    }

    /// <summary>
    /// عرض موحد لسجلات التدقيق القائمة والجديدة (بند 6) دون
    /// هجرة تاريخية ودون ازدواج تسجيل: تغييرات البيانات من
    /// جدول AuditEntries، وأحداث الجهاز (دخول/نسخ/استعادة/
    /// تجربة/مزامنة/إعدادات) من JSONL الجهاز، وطباعة/تصدير
    /// من سجلها القائم، وأحداث مشروعات الموقع من SiteAuditLogs.
    /// سجل كتابة AI يبقى في ملفه بسطر «بدأ» الشرطي ولا يُدمج
    /// هنا لأن SQL الخام فيه قد يحمل بيانات حساسة — يُشار
    /// إليه في الشاشة صراحة بدل إخفائه.
    /// </summary>
    public static class AuditTrailQueryService
    {
        public const string CategoryData = "تغييرات البيانات";
        public const string CategoryLogin = "دخول وصلاحيات";
        public const string CategoryBackupSync = "نسخ واستعادة ومزامنة";
        public const string CategoryExport = "طباعة وتصدير";
        public const string CategorySite = "مشروعات الموقع";

        public static readonly string[] Categories =
        {
            CategoryData, CategoryLogin, CategoryBackupSync,
            CategoryExport, CategorySite
        };

        /// <summary>
        /// حدود فترة من أداتي تاريخ في نافذة السجل
        /// (مراجعة سند الثانية 2): «من» بداية اليوم المحلي
        /// و«إلى» نهاية اليوم المحلي كاملة، وغياب أيهما
        /// بلا حد من جهته. فترة مقلوبة خطأ صريح لا نتائج
        /// فارغة صامتة.
        /// </summary>
        public static (DateTimeOffset? From, DateTimeOffset? To)
            PeriodBounds(DateTime? fromDate, DateTime? toDate)
        {
            DateTimeOffset? from = fromDate.HasValue
                ? new DateTimeOffset(
                    DateTime.SpecifyKind(fromDate.Value.Date,
                        DateTimeKind.Local))
                : null;
            DateTimeOffset? to = toDate.HasValue
                ? new DateTimeOffset(
                    DateTime.SpecifyKind(
                        toDate.Value.Date.AddDays(1).AddTicks(-1),
                        DateTimeKind.Local))
                : null;
            if (from.HasValue && to.HasValue && from.Value > to.Value)
                throw new ArgumentException(
                    "تاريخ «من» بعد تاريخ «إلى»؛ صحّح الفترة.");
            return (from, to);
        }

        /// <summary>
        /// أحدث الأسطر من كل المصادر مرتبة زمنيًا تنازليًا،
        /// بفلترة فئة وبحث حر وفترة. قراءة فقط.
        ///
        /// إصلاح مراجعة سند (9): الفلترة قبل الحد لا بعده.
        /// كان يُقرأ أحدث 1000 سطر ثم يُفلتر، فبحث عن حدث
        /// أقدم من الألف الأخيرة يرجع فارغًا كأنه غير موجود.
        /// الآن الفترة تُدفع لاستعلام القاعدة، والبحث يُقيَّم
        /// أثناء بث الأسطر مرتبة تنازليًا حتى يكتمل حد
        /// النتائج المطابقة (تطبيع البحث العربي في الذاكرة
        /// كما هو، بلا تحميل الجدول كله). حد كل مصدر يكفي
        /// لحد العرض الموحد لأن أي مصدر لا يساهم بأكثر منه.
        /// </summary>
        public static IReadOnlyList<AuditTrailRow> Query(
            AppDbContext? context,
            string? category = null,
            string? search = null,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            int limit = 1000,
            DeviceAuditLog? deviceLog = null,
            ExportAuditLog? exportLog = null)
        {
            // خطة 4 مهمة 39: سجل التدقيق سجل مديول
            // التقارير بسياسة السجل وصلاحية وجهته.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.AuditTrail, "audit-trail",
                "all", RecordAction.View,
                AppPermission.ViewExportAudit);
            var rows = new List<AuditTrailRow>();
            bool Want(string c) =>
                string.IsNullOrWhiteSpace(category) || category == c;

            if (context != null && Want(CategoryData))
            {
                try
                {
                    var dataQuery = context.AuditEntries.AsNoTracking()
                        .AsQueryable();
                    if (from.HasValue)
                    {
                        var fromUtc = from.Value.UtcDateTime;
                        dataQuery = dataQuery.Where(a => a.OccurredAtUtc >= fromUtc);
                    }
                    if (to.HasValue)
                    {
                        var toUtc = to.Value.UtcDateTime;
                        dataQuery = dataQuery.Where(a => a.OccurredAtUtc <= toUtc);
                    }
                    var entries = dataQuery
                        .OrderByDescending(a => a.OccurredAtUtc)
                        .ThenByDescending(a => a.Sequence)
                        .AsEnumerable()
                        .Where(a => string.IsNullOrWhiteSpace(search)
                            || GlobalSearchService.MatchesListQuery(
                                new[]
                                {
                                    CategoryData, a.ActorUsername,
                                    a.ActorRole, a.Reason, a.Summary,
                                    a.EntityType, a.EntityKey,
                                    a.ActionText, a.MachineName, a.ChangesJson,
                                    a.Sequence.ToString()
                                },
                                search))
                        .Take(Math.Max(limit, 1))
                        .ToList();
                    rows.AddRange(entries.Select(a => new AuditTrailRow
                    {
                        Timestamp = new DateTimeOffset(
                            DateTime.SpecifyKind(a.OccurredAtUtc,
                                DateTimeKind.Utc)),
                        Category = CategoryData,
                        Actor = a.ActorText,
                        Summary = a.Summary,
                        Details =
                            $"{a.EntityType} #{a.EntityKey} — {a.ActionText}" +
                            (string.IsNullOrWhiteSpace(a.MachineName)
                                ? string.Empty
                                : $" — جهاز {a.MachineName}") +
                            $" — تسلسل {a.Sequence}"
                    }));
                }
                catch
                {
                    // قاعدة قبل ترحيل بند 6: لا جدول بعد، والشاشة
                    // تعلن بدء التدقيق من الترقية في نصها
                }
            }

            if (Want(CategoryLogin) || Want(CategoryBackupSync))
            {
                var log = deviceLog ?? DeviceAuditLog.Default;
                foreach (var entry in log.ReadAll(out _))
                {
                    string rowCategory = entry.Category switch
                    {
                        DeviceAuditCategory.Login => CategoryLogin,
                        DeviceAuditCategory.Settings => CategoryLogin,
                        _ => CategoryBackupSync
                    };
                    if (!Want(rowCategory))
                        continue;
                    rows.Add(new AuditTrailRow
                    {
                        Timestamp = entry.Timestamp,
                        Category = rowCategory,
                        Actor = string.IsNullOrWhiteSpace(entry.Username)
                            ? "نظام/جهاز"
                            : entry.Username
                              + (string.IsNullOrWhiteSpace(entry.UserRole)
                                  ? string.Empty
                                  : $" ({entry.UserRole})"),
                        Summary = entry.Summary,
                        Details = entry.CategoryText
                                  + (string.IsNullOrWhiteSpace(entry.Reference)
                                      ? string.Empty
                                      : " — " + entry.Reference)
                    });
                }
            }

            if (Want(CategoryExport))
            {
                var log = exportLog ?? ExportAuditLog.Default;
                foreach (var entry in log.ReadAll(out _))
                {
                    rows.Add(new AuditTrailRow
                    {
                        Timestamp = entry.Timestamp,
                        Category = CategoryExport,
                        Actor = entry.UserText,
                        Summary =
                            $"{entry.ActionText} {entry.DocumentType}: " +
                            $"{entry.Title} ({entry.OutcomeText})",
                        Details = entry.EntityText
                                  + (string.IsNullOrWhiteSpace(entry.Format)
                                      ? string.Empty
                                      : " — " + entry.Format)
                    });
                }
            }

            if (context != null && Want(CategorySite))
            {
                try
                {
                    var siteQuery = context.SiteAuditLogs.AsNoTracking()
                        .AsQueryable();
                    if (from.HasValue)
                    {
                        var fromUtc = from.Value.UtcDateTime;
                        siteQuery = siteQuery.Where(
                            a => a.PerformedAt >= fromUtc);
                    }
                    if (to.HasValue)
                    {
                        var toUtc = to.Value.UtcDateTime;
                        siteQuery = siteQuery.Where(
                            a => a.PerformedAt <= toUtc);
                    }
                    var siteEntries = siteQuery
                        .OrderByDescending(a => a.PerformedAt)
                        .AsEnumerable()
                        .Where(a => string.IsNullOrWhiteSpace(search)
                            || GlobalSearchService.MatchesListQuery(
                                new[]
                                {
                                    CategorySite, a.PerformedByUser,
                                    a.Description, a.EventType,
                                    a.ProjectId.ToString()
                                },
                                search))
                        .Take(Math.Max(limit, 1))
                        .ToList();
                    rows.AddRange(siteEntries.Select(a => new AuditTrailRow
                    {
                        Timestamp = new DateTimeOffset(
                            DateTime.SpecifyKind(a.PerformedAt,
                                DateTimeKind.Utc)),
                        Category = CategorySite,
                        Actor = a.PerformedByUser ?? "—",
                        Summary = a.Description,
                        Details = $"مشروع {a.ProjectId} — {a.EventType}"
                    }));
                }
                catch
                {
                    // جدول موقع غير موجود في قاعدة قديمة: لا أسطر
                }
            }

            IEnumerable<AuditTrailRow> query = rows;
            if (from.HasValue)
                query = query.Where(r => r.Timestamp >= from.Value);
            if (to.HasValue)
                query = query.Where(r => r.Timestamp <= to.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                string term = search.Trim();
                query = query.Where(r =>
                    GlobalSearchService.MatchesListQuery(
                        new[]
                        {
                            r.Category, r.Actor, r.Summary, r.Details
                        },
                        term));
            }
            return query
                .OrderByDescending(r => r.Timestamp)
                .Take(Math.Max(1, limit))
                .ToList();
        }

        /// <summary>
        /// التحقق من كل السلاسل دفعة واحدة: بيانات (لكل
        /// جهاز/مقطع) وأحداث جهاز وتصدير. تقرير عربي واحد
        /// يسمي أول كسر بمكانه، ولا يدّعي سلامة عند نقص.
        /// </summary>
        public static (bool Ok, string Report) VerifyAllChains(
            AppDbContext? context,
            DeviceAuditLog? deviceLog = null,
            ExportAuditLog? exportLog = null)
        {
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.AuditTrail, "audit-trail",
                "all", RecordAction.View,
                AppPermission.ViewExportAudit);
            var lines = new List<string>();
            bool ok = true;

            if (context != null)
            {
                try
                {
                    var entries = context.AuditEntries.AsNoTracking()
                        .ToList();
                    // إصلاح (6): مقارنة الرؤوس المخزّنة خارج
                    // القاعدة حتى لا تقول استعادة قديمة «سليم»
                    var storedHeads =
                        DeviceAuditIdentity.GetDataAuditHeads();
                    // مراجعة سند الثانية (1): ضياع/تلف ملف
                    // حالة الرأس يظهر صراحة ويفشل الحكم، ولا
                    // يُقدَّم المرجع من القاعدة أثناءه حتى لا
                    // يُبنى خط أساس جديد بصمت فوق رجوع محتمل
                    string? headStateProblem =
                        DeviceAuditIdentity.GetHeadStateProblem();
                    var report = DataAuditService.VerifyChains(
                        entries, storedHeads);
                    ok &= report.Ok;
                    if (headStateProblem != null)
                    {
                        ok = false;
                        lines.Add(
                            "مرجع رأس سلسلة تدقيق البيانات: ⚠ "
                            + headStateProblem
                            + " لا يُدّعى سلامة كاملة حتى إعادة "
                            + "ضبط خط الأساس باعتراف موثق بحدث "
                            + "مسجل بعد مراجعة/استعادة مشروعة.");
                    }
                    if (report.Ok && headStateProblem == null)
                    {
                        // القاعدة أحدث من المرجع (دمج/جهاز آخر/
                        // معاملة خارجية التزمت): تقدّم بالمرجع
                        foreach (var segment in entries.GroupBy(
                                     e => (e.DeviceId, e.SegmentId)))
                        {
                            var head = segment
                                .OrderByDescending(e => e.Sequence)
                                .First();
                            try
                            {
                                DeviceAuditIdentity.RecordDataAuditHead(
                                    head.DeviceId, head.SegmentId,
                                    head.Sequence, head.Hash);
                            }
                            catch
                            {
                                // فشل تقديم المرجع لا يغيّر حكم
                                // التحقق الحالي؛ يُعاد في المرة التالية
                            }
                        }
                    }
                    lines.Add(report.Ok
                        ? $"سجل تغييرات البيانات: سليم ({report.Checked} سطرًا، " +
                          $"{report.LastSequenceBySegment.Count} مقطع جهاز" +
                          (storedHeads.Count > 0
                              ? $"، ورؤوسه مطابقة لمرجع هذا الجهاز " +
                                $"({storedHeads.Count} مقطعًا مخزّنًا))."
                              : ").")
                        : "سجل تغييرات البيانات: " + report.Problem);
                }
                catch (Exception ex)
                {
                    ok = false;
                    lines.Add("سجل تغييرات البيانات: تعذر قراءته — "
                              + ex.Message);
                }
            }

            var device = (deviceLog ?? DeviceAuditLog.Default).VerifyChains();
            ok &= device.Ok;
            lines.Add(device.Ok
                ? $"سجل أحداث الجهاز: سليم ({device.Checked} سطرًا)."
                : "سجل أحداث الجهاز: " + device.Problem);

            var export = (exportLog ?? ExportAuditLog.Default).VerifyChain();
            ok &= export.Ok;
            lines.Add(export.Ok
                ? $"سجل الطباعة والتصدير: سليم ({export.Checked} سطرًا)."
                : "سجل الطباعة والتصدير: " + export.Problem);

            lines.Add(
                "ملاحظة: السلاسل تكشف العبث ولا تمنعه ممن يملك " +
                "ملفات الجهاز فيزيائيًا.");
            return (ok, string.Join(Environment.NewLine, lines));
        }
    }
}
