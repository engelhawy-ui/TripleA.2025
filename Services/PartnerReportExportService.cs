// PartnerReportExportService.cs
// [v02.16.00 — الشركاء] بناء مستند تقرير الشركاء (توزيعات الأرباح
// والحساب الجاري والمسحوبات) بنموذج ReportDocument القائم، فيخرج
// Excel/HTML/PDF والطباعة من محرك التقارير الموحد (ExportService /
// ReportPrintHelper) من الواجهة — هذه الخدمة تبني المستند فقط ولا
// تكتب ملفات ولا تطبع بنفسها.
//
// حدود مقصودة:
//  - تقرير داخلي للمدير فقط: يُفحص بصلاحية ManagePartners
//    نفسها هنا في الخدمة (لا في الواجهة وحدها)؛ غياب الجلسة يمر
//    كنمط طبقة الخدمات القائم (اختبارات/مسارات داخلية) وحراس
//    الواجهة يرفضون غيابها — انظر PermissionService.
//  - لا بيانات حساسة زائدة: اسم الشريك فقط (لا هاتف/رقم قومي/
//    بيانات تواصل حتى لو حملها النموذج)، ولا بيانات عملاء.
//  - تعريف الربح معلن في المستند نفسه سطرًا صريحًا: التوزيع على
//    التحصيل الفعلي، والمستحق غير المحصّل يُعرض منفصلًا ولا يدخل
//    الربح الموزع.
//  - المستحق غير المحصّل لقطة تراكمية حتى نهاية كل توزيع،
//    فلا يُجمع عبر التوزيعات (جمعه يضخّمه بتكرار اللقطات):
//    الملخص يعرض لقطة أحدث توزيع وعموده غير قابل للجمع.
//  - توزيع مشروع وتوزيع فترة متداخلان زمنيًا في التقرير
//    تحذير صريح: قد يكون الربح نفسه موزعًا مرتين، وإجماليات
//    الملخص عندئذ تجمع النطاقين كما هما لا تصححهما.
//  - «ربح صافٍ موزع» قد لا يساوي مجموع الأنصبة (نسب عضوية
//    مجموعها أقل من 100% أو خسارة بلا أوزان): الفرق سطر
//    صريح «جزء غير موزع» حتى تتساوى المعادلة أمام القارئ.
//  - رصيد الحساب الجاري من قيود PartnerCurrentEntry وحدها (هي
//    دفتر الجاري)؛ أسطر التوزيع لا تُضاف فوقها حتى لا يُحسب
//    النصيب مرتين إن كان محرك التوزيع يقيّد النصيب قيدًا جاريًا.
//
// النماذج الفعلية (Models/PartnerModels.cs، عمل متوازٍ وصل أثناء
// الكتابة وكُيّفت الخدمة عليه): Scope/Kind enums، مبلغ قيد الجاري
// موقّع دائمًا (موجب دائن للشريك، سالب مدين عليه — مسحوبات
// وخسارة سالبة)، والنسب نقاط مئوية (40 = 40%) تُقسم على 100
// لصيغة ReportValue.FromPercent.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services
{
    public sealed class PartnerReportExportService
    {
        private readonly AppDbContext _context;

        public PartnerReportExportService(AppDbContext context)
            => _context = context ?? throw new ArgumentNullException(nameof(context));

        /// <summary>سطر تعريف الربح المعلن — يظهر حرفيًا في كل تقرير.</summary>
        public const string ProfitDefinitionLine =
            "تعريف الربح المعلن: التوزيع على أساس التحصيل الفعلي فقط " +
            "(إيراد محصّل − تكاليف مباشرة − تحميل مصروفات عامة)، " +
            "والمستحق غير المحصّل يُعرض منفصلًا ولا يدخل في الربح الموزع.";

        /// <summary>
        /// بناء مستند تقرير الشركاء لفترة [from, to] شاملة الطرفين
        /// بيوم التوزيع. فترة بلا توزيعات تُخرج مستندًا صالحًا
        /// بأقسام فارغة معلنة لا انهيارًا.
        /// </summary>
        public async Task<ReportDocument> BuildPartnerReportDocumentAsync(
            DateTime from, DateTime to)
        {
            RequireManager();
            if (to.Date < from.Date)
                throw new ArgumentException(
                    "تاريخ نهاية الفترة قبل بدايتها — راجع فترة التقرير.",
                    nameof(to));

            var fromDay = from.Date;
            var toExclusive = to.Date.AddDays(1);

            var partners = await _context.Partners
                .AsNoTracking()
                .OrderBy(p => p.Id)
                .ToListAsync();
            var partnerNames = partners.ToDictionary(
                p => p.Id,
                p => string.IsNullOrWhiteSpace(p.Name)
                    ? $"شريك #{p.Id}" : p.Name.Trim());

            var distributions = await _context.PartnerDistributions
                .AsNoTracking()
                .Where(d => d.DistributionDate >= fromDay
                            && d.DistributionDate < toExclusive)
                .OrderBy(d => d.DistributionDate)
                .ThenBy(d => d.Id)
                .ToListAsync();

            var distributionIds = distributions.Select(d => d.Id).ToList();
            var lines = distributionIds.Count == 0
                ? new List<PartnerDistributionLine>()
                : await _context.PartnerDistributionLines
                    .AsNoTracking()
                    .Where(l => distributionIds.Contains(l.DistributionId))
                    .ToListAsync();

            // أسماء المشاريع المعنية فقط — بلا أي بيانات عميل.
            // المشروع المؤرشف يظهر باسمه موسومًا «(مؤرشف)» لا
            // برقمه، والمحذوف/فارغ الاسم باسم احتياطي برقمه.
            var projectIds = distributions
                .Where(d => d.SiteProjectId.HasValue)
                .Select(d => d.SiteProjectId!.Value)
                .Distinct()
                .ToList();
            var projectNames = projectIds.Count == 0
                ? new Dictionary<int, string>()
                : (await _context.SiteProjects
                    .AsNoTracking()
                    .Where(p => projectIds.Contains(p.Id))
                    .Select(p => new { p.Id, p.ProjectName, p.IsArchived })
                    .ToListAsync())
                    .ToDictionary(
                        p => p.Id,
                        p => ProjectDisplayName(
                            p.Id, p.ProjectName, p.IsArchived));

            // قيود الجاري حتى نهاية الفترة: رصيد أول الفترة من
            // قيود ما قبلها، وحركة الفترة، والرصيد الجاري الختامي.
            var currentEntries = await _context.PartnerCurrentEntries
                .AsNoTracking()
                .Where(e => e.EntryDate < toExclusive)
                .OrderBy(e => e.EntryDate)
                .ThenBy(e => e.Id)
                .ToListAsync();

            string SubjectOf(PartnerDistribution d)
            {
                if (d.SiteProjectId.HasValue)
                    return projectNames.TryGetValue(d.SiteProjectId.Value, out var name)
                        ? name
                        : $"مشروع #{d.SiteProjectId.Value}";
                return $"فترة {d.PeriodFrom:yyyy-MM-dd} إلى {d.PeriodTo:yyyy-MM-dd}";
            }

            string PartnerName(int partnerId)
                => partnerNames.TryGetValue(partnerId, out var name)
                    ? name : $"شريك #{partnerId}";

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = CompanyInfoService.CompanyName,
                    LogoPath = string.IsNullOrWhiteSpace(CompanyInfoService.LogoPath)
                        ? null : CompanyInfoService.LogoPath,
                    ReportType = "تقرير_الشركاء",
                    Title = "تقرير الشركاء — توزيعات الأرباح والحساب الجاري",
                    PeriodText =
                        $"من {fromDay:yyyy-MM-dd} إلى {to.Date:yyyy-MM-dd}",
                    AppliedFilters = new List<string>
                    {
                        "الفترة بيوم التوزيع شاملة الطرفين",
                        "تقرير داخلي للمدير فقط — لا يُسلَّم للعملاء",
                        ProfitDefinitionLine
                    },
                    IssuedAt = DateTime.Now,
                    UserName = CurrentUser.LoggedInUser?.Username
                }
            };

            // ---------- ملخص الفترة ----------
            var totalCollected = distributions.Sum(d => d.CollectedRevenue);
            var totalDirect = distributions.Sum(d => d.DirectCosts);
            var totalOverhead = distributions.Sum(d => d.OverheadAmount);
            var totalNet = distributions.Sum(d => d.NetProfit);
            // لقطة تراكمية لا تُجمع: أحدث توزيع بفترة تنتهي آخرًا
            // (ثم الأحدث تثبيتًا) هو المستحق القائم بنهايته.
            var latestReceivable = distributions
                .OrderBy(d => d.PeriodTo)
                .ThenBy(d => d.DistributionDate).ThenBy(d => d.Id)
                .LastOrDefault()?.UndistributedReceivable ?? 0m;
            var totalShares = lines.Sum(l => l.Amount);
            var undistributedPart = totalNet - totalShares;
            var overlapWarnings = OverlapWarnings(distributions);
            var periodWithdrawals = currentEntries
                .Where(e => e.EntryDate >= fromDay && IsWithdrawal(e.Kind))
                .Sum(e => Math.Abs(e.Amount));
            var closingBalances = ComputeBalances(
                partners.Select(p => p.Id)
                    .Concat(currentEntries.Select(e => e.PartnerId)),
                currentEntries, fromDay);

            document.Sections.Add(new SummarySection
            {
                Title = "ملخص الفترة",
                SheetName = "ملخص الفترة",
                Metrics = new List<SummaryMetric>
                {
                    new("عدد التوزيعات بالفترة",
                        ReportValue.FromNumber(distributions.Count)),
                    new("إيراد محصّل",
                        ReportValue.FromMoney(totalCollected),
                        SummaryEmphasis.Income),
                    new("تكاليف مباشرة",
                        ReportValue.FromMoney(totalDirect),
                        SummaryEmphasis.Expense),
                    new("تحميل مصروفات عامة",
                        ReportValue.FromMoney(totalOverhead),
                        SummaryEmphasis.Expense),
                    new("ربح صافٍ موزع",
                        ReportValue.FromMoney(totalNet),
                        SummaryEmphasis.Total),
                    new("مستحق غير محصّل بنهاية أحدث توزيع (لقطة تراكمية — لا تُجمع ولا تدخل التوزيع)",
                        ReportValue.FromMoney(latestReceivable)),
                    new("إجمالي أنصبة الشركاء بالفترة",
                        ReportValue.FromMoney(totalShares),
                        SummaryEmphasis.Total),
                    new("جزء غير موزع من صافي الربح (صافي الربح − مجموع الأنصبة)",
                        ReportValue.FromMoney(undistributedPart)),
                    new("مسحوبات الشركاء بالفترة",
                        ReportValue.FromMoney(periodWithdrawals),
                        SummaryEmphasis.Expense),
                    new("إجمالي أرصدة الحساب الجاري بنهاية الفترة",
                        ReportValue.FromMoney(
                            closingBalances.Values.Sum(b => b.Closing)),
                        SummaryEmphasis.Total)
                }
            });

            if (overlapWarnings.Count > 0 || undistributedPart != 0)
            {
                var warningParagraphs = new List<string>(overlapWarnings);
                if (undistributedPart != 0)
                    warningParagraphs.Add(
                        $"صافي الربح الموزع ({totalNet:0.00}) لا يساوي مجموع أنصبة " +
                        $"الشركاء ({totalShares:0.00}): الفرق {undistributedPart:0.00} " +
                        "جزء غير موزع (نسب عضوية مجموعها أقل من 100% في زمن ما، أو " +
                        "ربح/خسارة بلا أعضاء/أوزان) — ليس خطأ جمع، وهو معروض سطرًا " +
                        "صريحًا في الملخص.");
                document.Sections.Add(new TextSection
                {
                    Title = "تحذيرات وتسوية",
                    SheetName = "تحذيرات وتسوية",
                    Paragraphs = warningParagraphs
                });
            }

            // ---------- تعريف الربح ----------
            var definitionParagraphs = new List<string> { ProfitDefinitionLine };
            foreach (var note in distributions
                         .Select(d => d.DefinitionNote?.Trim())
                         .Where(n => !string.IsNullOrWhiteSpace(n))
                         .Distinct())
                definitionParagraphs.Add("ملاحظة تعريف من توزيع بالفترة: " + note);
            document.Sections.Add(new TextSection
            {
                Title = "تعريف الربح المعلن",
                SheetName = "تعريف الربح",
                Paragraphs = definitionParagraphs
            });

            // ---------- جدول التوزيعات ----------
            var distributionsTable = new TableSection
            {
                Title = "التوزيعات بالفترة",
                SheetName = "التوزيعات",
                EmptyText = "لا توجد توزيعات أرباح في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "تاريخ التوزيع", ReportValueKind.Date, 14,
                        ReportAlignment.Center),
                    new("scope", "النطاق", ReportValueKind.Text, 14),
                    new("subject", "المشروع / الفترة", ReportValueKind.Text, 30),
                    new("collected", "إيراد محصّل", ReportValueKind.Money, 18,
                        ReportAlignment.Right, isSummable: true),
                    new("direct", "تكاليف مباشرة", ReportValueKind.Money, 18,
                        ReportAlignment.Right, isSummable: true),
                    new("overheadPercent", "نسبة تحميل المصروفات العامة",
                        ReportValueKind.Percent, 16, ReportAlignment.Center),
                    new("overhead", "تحميل مصروفات عامة",
                        ReportValueKind.Money, 20,
                        ReportAlignment.Right, isSummable: true),
                    new("net", "ربح صافٍ", ReportValueKind.Money, 18,
                        ReportAlignment.Right, isSummable: true),
                    // غير قابل للجمع: لقطة تراكمية لكل توزيع،
                    // وجمع اللقطات يضخّم المستحق.
                    new("undistributed", "مستحق غير محصّل (لقطة تراكمية — لا تُجمع)",
                        ReportValueKind.Money, 22,
                        ReportAlignment.Right)
                }
            };
            foreach (var d in distributions)
            {
                distributionsTable.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(d.DistributionDate),
                    ReportValue.FromText(ScopeLabel(d)),
                    ReportValue.FromText(SubjectOf(d)),
                    ReportValue.FromMoney(d.CollectedRevenue),
                    ReportValue.FromMoney(d.DirectCosts),
                    ReportValue.FromPercent(NormalizePercent(d.OverheadPercent)),
                    ReportValue.FromMoney(d.OverheadAmount),
                    ReportValue.FromMoney(d.NetProfit),
                    ReportValue.FromMoney(d.UndistributedReceivable)));
            }
            if (distributions.Count > 0)
            {
                // خلايا الأعمدة القابلة للجمع فارغة: Excel يبني SUM
                // حية وباقي الصيغ تعرض مجموع صفوف البيانات نفسه.
                distributionsTable.Rows.Add(ReportRow.Total(
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));
            }
            document.Sections.Add(distributionsTable);

            // ---------- نصيب كل شريك لكل مشروع/توزيع ----------
            var distributionById = distributions.ToDictionary(d => d.Id);
            var sharesTable = new TableSection
            {
                Title = "نصيب كل شريك لكل مشروع / توزيع",
                SheetName = "أنصبة الشركاء",
                EmptyText = "لا توجد أنصبة شركاء في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("partner", "الشريك", ReportValueKind.Text, 26),
                    new("subject", "المشروع / الفترة", ReportValueKind.Text, 30),
                    new("date", "تاريخ التوزيع", ReportValueKind.Date, 14,
                        ReportAlignment.Center),
                    new("sharePercent", "نسبة النصيب", ReportValueKind.Percent,
                        14, ReportAlignment.Center),
                    new("amount", "النصيب", ReportValueKind.Money, 18,
                        ReportAlignment.Right, isSummable: true)
                }
            };
            foreach (var group in lines
                         .GroupBy(l => l.PartnerId)
                         .OrderBy(g => PartnerName(g.Key)))
            {
                foreach (var line in group.OrderBy(l =>
                             distributionById.TryGetValue(l.DistributionId, out var d)
                                 ? d.DistributionDate : DateTime.MinValue))
                {
                    distributionById.TryGetValue(line.DistributionId, out var dist);
                    sharesTable.Rows.Add(ReportRow.Data(
                        ReportValue.FromText(PartnerName(line.PartnerId)),
                        ReportValue.FromText(
                            dist == null ? "—" : SubjectOf(dist)),
                        dist == null
                            ? ReportValue.Empty
                            : ReportValue.FromDate(dist.DistributionDate),
                        ReportValue.FromPercent(
                            NormalizePercent(line.SharePercent)),
                        ReportValue.FromMoney(line.Amount)));
                }
                // مجموع فرعي بقيمة صريحة: الخلية الفارغة القابلة
                // للجمع في Excel تجمع كل صفوف البيانات لا مجموعة
                // الشريك وحدها (انظر ExcelReportWriter).
                sharesTable.Rows.Add(ReportRow.Subtotal(
                    ReportValue.FromText($"إجمالي {PartnerName(group.Key)}"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromMoney(group.Sum(l => l.Amount))));
            }
            if (lines.Count > 0)
            {
                sharesTable.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("إجمالي أنصبة الفترة"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty));
            }
            document.Sections.Add(sharesTable);

            // ---------- إجمالي كل شريك بالفترة ----------
            var partnerTotalsTable = new TableSection
            {
                Title = "إجمالي كل شريك بالفترة",
                SheetName = "إجمالي الشركاء",
                EmptyText = "لا توجد أنصبة شركاء في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("partner", "الشريك", ReportValueKind.Text, 26),
                    new("distributions", "عدد التوزيعات",
                        ReportValueKind.Number, 14, ReportAlignment.Center),
                    new("total", "إجمالي النصيب بالفترة",
                        ReportValueKind.Money, 22,
                        ReportAlignment.Right, isSummable: true),
                    new("shareOfTotal", "من إجمالي أنصبة الفترة",
                        ReportValueKind.Percent, 18, ReportAlignment.Center)
                }
            };
            foreach (var group in lines
                         .GroupBy(l => l.PartnerId)
                         .OrderByDescending(g => g.Sum(l => l.Amount)))
            {
                var partnerTotal = group.Sum(l => l.Amount);
                partnerTotalsTable.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(PartnerName(group.Key)),
                    ReportValue.FromNumber(
                        group.Select(l => l.DistributionId).Distinct().Count()),
                    ReportValue.FromMoney(partnerTotal),
                    ReportValue.FromPercent(totalShares == 0
                        ? 0m : partnerTotal / totalShares)));
            }
            if (lines.Count > 0)
            {
                partnerTotalsTable.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));
            }
            document.Sections.Add(partnerTotalsTable);

            // ---------- الحساب الجاري والمسحوبات ----------
            var currentTable = new TableSection
            {
                Title = "الحساب الجاري والمسحوبات",
                SheetName = "الحساب الجاري",
                EmptyText = "لا يوجد شركاء أو قيود حساب جارٍ حتى نهاية الفترة.",
                Columns = new List<ReportColumn>
                {
                    new("partner", "الشريك", ReportValueKind.Text, 26),
                    new("opening", "رصيد جارٍ أول الفترة",
                        ReportValueKind.Money, 20,
                        ReportAlignment.Right, isSummable: true),
                    new("additions", "إضافات الفترة (أنصبة/مساهمات/تسويات)",
                        ReportValueKind.Money, 26,
                        ReportAlignment.Right, isSummable: true),
                    new("withdrawals", "مسحوبات الفترة",
                        ReportValueKind.Money, 18,
                        ReportAlignment.Right, isSummable: true),
                    new("closing", "رصيد جارٍ بنهاية الفترة",
                        ReportValueKind.Money, 22,
                        ReportAlignment.Right, isSummable: true)
                }
            };
            foreach (var (partnerId, balance) in closingBalances
                         .OrderBy(kv => PartnerName(kv.Key)))
            {
                currentTable.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(PartnerName(partnerId)),
                    ReportValue.FromMoney(balance.Opening),
                    ReportValue.FromMoney(balance.Additions),
                    ReportValue.FromMoney(balance.Withdrawals),
                    ReportValue.FromMoney(balance.Closing)));
            }
            if (closingBalances.Count > 0)
            {
                currentTable.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));
            }
            document.Sections.Add(currentTable);

            document.ThrowIfInvalid();
            return document;
        }

        // ---------- الصلاحية: مدير فقط ----------

        private static void RequireManager()
        {
            // صلاحية الشركاء نفسها (للمدير وحده Admin/Manager) لا
            // صلاحية تقارير عامة. غياب الجلسة يمر كنمط طبقة
            // الخدمات (اختبارات/داخلي) وحراس الواجهة يرفضون غيابها؛
            // أي دور مسجل بلا ManagePartners يُرفض — حتى المحاسب
            // صاحب صلاحية التصدير العامة لا يبني تقرير الشركاء.
            if (PermissionService.IsDeniedForLoggedInUser(
                    AppPermission.ManagePartners))
                throw new PermissionDeniedException(
                    AppPermission.ManagePartners,
                    "تقرير الشركاء (توزيعات الأرباح والحساب الجاري) " +
                    $"للمدير فقط، ودورك الحالي ({PermissionService.RoleDisplayName(PermissionService.CurrentRole)}) " +
                    "لا يملك هذه الصلاحية.");
        }

        /// <summary>
        /// تحذيرات تداخل توزيعات التقرير: مشروع×فترة متداخلان
        /// زمنيًا قد يوزعان الربح نفسه مرتين، ومتداخلان من نفس
        /// النطاق (بيانات قديمة/مستوردة — التثبيت يمنعه) كذلك.
        /// </summary>
        internal static List<string> OverlapWarnings(
            IReadOnlyList<PartnerDistribution> distributions)
        {
            var warnings = new List<string>();
            for (int i = 0; i < distributions.Count; i++)
            for (int j = i + 1; j < distributions.Count; j++)
            {
                var a = distributions[i];
                var b = distributions[j];
                if (a.PeriodFrom.Date > b.PeriodTo.Date
                    || b.PeriodFrom.Date > a.PeriodTo.Date)
                    continue;
                string Describe(PartnerDistribution d) =>
                    $"{(d.Scope == PartnerDistributionScope.Project ? "مشروع" : "فترة")} " +
                    $"{d.PeriodFrom:yyyy-MM-dd} إلى {d.PeriodTo:yyyy-MM-dd}";
                warnings.Add(a.Scope != b.Scope
                    ? $"⚠️ توزيع {Describe(a)} وتوزيع {Describe(b)} متداخلان زمنيًا: " +
                      "قد يكون ربح المشروع داخلًا في ربح الفترة وموزعًا مرتين، " +
                      "وإجماليات هذا التقرير تجمع النطاقين كما هما — راجع قبل الاعتماد."
                    : $"⚠️ توزيعان متداخلان من نفس النطاق ({Describe(a)} / " +
                      $"{Describe(b)}): التثبيت الحالي يمنع ذلك، فوجودهما يعني " +
                      "بيانات قديمة أو مستوردة قد تكرر توزيع الربح نفسه.");
            }
            return warnings;
        }

        // ---------- الحساب الجاري ----------

        private sealed record PartnerBalance(
            decimal Opening, decimal Additions,
            decimal Withdrawals, decimal Closing);

        private static Dictionary<int, PartnerBalance> ComputeBalances(
            IEnumerable<int> partnerIds,
            List<PartnerCurrentEntry> entriesUpToPeriodEnd,
            DateTime fromDay)
        {
            var result = new Dictionary<int, PartnerBalance>();
            foreach (var partnerId in partnerIds.Distinct())
            {
                decimal opening = 0, additions = 0, withdrawals = 0;
                foreach (var entry in entriesUpToPeriodEnd
                             .Where(e => e.PartnerId == partnerId))
                {
                    if (entry.EntryDate < fromDay)
                    {
                        opening += SignedContribution(entry);
                    }
                    else if (IsWithdrawal(entry.Kind))
                    {
                        withdrawals += Math.Abs(entry.Amount);
                    }
                    else
                    {
                        additions += SignedContribution(entry);
                    }
                }
                result[partnerId] = new PartnerBalance(
                    opening, additions, withdrawals,
                    opening + additions - withdrawals);
            }
            return result;
        }

        /// <summary>
        /// مساهمة القيد في الرصيد هي مبلغه الموقّع كما هو
        /// (النموذج يفرض التوقيع: مسحوبات/خسارة سالبة).
        /// </summary>
        internal static decimal SignedContribution(PartnerCurrentEntry entry)
            => entry.Amount;

        internal static bool IsWithdrawal(PartnerCurrentEntryKind kind)
            => kind == PartnerCurrentEntryKind.Withdrawal;

        // ---------- تسميات ونسب ----------

        private static string ScopeLabel(PartnerDistribution distribution)
            => distribution.Scope == PartnerDistributionScope.Project
                ? "مشروع" : "فترة عامة";

        /// <summary>
        /// نسبة شريك موزونة بالمبالغ لا متوسط حسابي لنسب
        /// التوزيعات: مجموع نصيبه ÷ مجموع صافي ربح توزيعات
        /// الموضوع × 100 (نقاط مئوية). صفر عند صافي موضوع صفر.
        /// </summary>
        internal static decimal WeightedSharePercent(
            decimal partnerAmountTotal, decimal subjectNetProfitTotal) =>
            subjectNetProfitTotal != 0
                ? partnerAmountTotal / subjectNetProfitTotal * 100m : 0m;

        /// <summary>النسب مخزنة نقاطًا مئوية (40 = 40%) — لصيغة الكسر.</summary>
        internal static decimal NormalizePercent(decimal percentagePoints)
            => percentagePoints / 100m;

        /// <summary>
        /// اسم مشروع للعرض في التوزيعات والتقارير: اسمه كما هو،
        /// موسومًا «(مؤرشف)» إن كان مؤرشفًا، واسم احتياطي برقمه
        /// إن كان الاسم فارغًا — فلا يظهر مشروع برقم مجرد ما
        /// دام له اسم، ولا يختلط مؤرشف بقائم يحمل الاسم نفسه.
        /// </summary>
        internal static string ProjectDisplayName(
            int projectId, string? projectName, bool isArchived)
        {
            var name = string.IsNullOrWhiteSpace(projectName)
                ? $"مشروع #{projectId}" : projectName.Trim();
            return isArchived ? $"{name} (مؤرشف)" : name;
        }

        /// <summary>تجميع أنصبة موضوع توزيع لشريك — بهوية الموضوع لا باسمه.</summary>
        internal sealed record PartnerSubjectAggregate(
            PartnerDistributionScope Scope, int? SiteProjectId,
            int PartnerId, decimal Amount, decimal SubjectNetProfit);

        /// <summary>
        /// تجميع أسطر الأنصبة لكل شريك لكل موضوع بهوية الموضوع
        /// (النطاق + رقم المشروع) لا باسم عرضه: مشروعان بالاسم
        /// نفسه، أو مشروع اسمه «فترة عامة»، لا يندمجان في سطر
        /// واحد ولا تختلط نسبتهما الموزونة. صافي الموضوع مجموع
        /// صافي توزيعاته نفسها. أسطر بلا توزيع معروف تُستبعد.
        /// </summary>
        internal static List<PartnerSubjectAggregate>
            AggregateLinesBySubjectIdentity(
                IReadOnlyList<PartnerDistribution> distributions,
                IReadOnlyList<PartnerDistributionLine> lines)
        {
            var byId = distributions.ToDictionary(d => d.Id);
            var subjectNetProfit = distributions
                .GroupBy(d => (d.Scope, d.SiteProjectId))
                .ToDictionary(g => g.Key, g => g.Sum(d => d.NetProfit));
            return lines
                .Where(l => byId.ContainsKey(l.DistributionId))
                .GroupBy(l =>
                {
                    var d = byId[l.DistributionId];
                    return (d.Scope, d.SiteProjectId, l.PartnerId);
                })
                .Select(g => new PartnerSubjectAggregate(
                    g.Key.Scope, g.Key.SiteProjectId, g.Key.PartnerId,
                    g.Sum(l => l.Amount),
                    subjectNetProfit.GetValueOrDefault(
                        (g.Key.Scope, g.Key.SiteProjectId))))
                .ToList();
        }
    }
}
