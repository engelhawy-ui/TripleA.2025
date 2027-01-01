using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services.Plan4.Hr;
using SimpleAccountingAppNew.Services.Plan4.Partners;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — صفحة الموارد البشرية وجدول الساعات والشركاء
    /// (Views/Plan4/HrPartnersContent): عربية RTL، رموز ثيم
    /// فقط بلا ألوان صريحة وبلا تظليل، وبلا معدلات مخترعة:
    /// لا خانة رقمية مملوءة سلفًا ولا عطلة أسبوعية مفترضة
    /// ولا بيانات تجريبية. الافتراضي حقيقي: موظفون وشركاء
    /// من الجداول القائمة، وإجازات وساعات وطاقات محفوظة
    /// دائمًا في كيانات Plan4، ومسير الرواتب مسودة بزر
    /// صريح، وتعديلات الشركاء معاينة فقط. فحص مصدر (نمط
    /// الواجهة في المشروع) + سلوك منطق Hr/Partners الذي
    /// تستدعيه الصفحة بنفس تسلسلها. كل نسبة وسعر ومقسّم هنا
    /// قيمة اختبار مدخلة صراحة، ليست نسبة قانونية أو افتراضية.
    /// </summary>
    public class Plan4HrUiTests
    {
        private static string Xaml() => File.ReadAllText(Path.Combine(
            FindRepoRoot(), "Views", "Plan4",
            "HrPartnersContent.xaml"));

        // الصفحة موزعة partials (Part2/GlPreview): الفحص
        // على مجموعها مع تطبيع فواصل الأسطر قبل نقطة
        // النداء المؤهل.
        private static string Code() => Regex.Replace(
            File.ReadAllText(Path.Combine(
                FindRepoRoot(), "Views", "Plan4",
                "HrPartnersContent.xaml.cs"))
            + File.ReadAllText(Path.Combine(
                FindRepoRoot(), "Views", "Plan4",
                "HrPartnersContent.Part2.cs"))
            + File.ReadAllText(Path.Combine(
                FindRepoRoot(), "Views", "Plan4",
                "HrPartnersContent.GlPreview.cs")),
            @"(?<=\w)\s*\n\s*(?=\.)", "");

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        [Fact]
        public void Page_IsArabicRtlWithThreeTabsAndPersistentSave()
        {
            string xaml = Xaml();
            Assert.Contains(
                "x:Class=\"SimpleAccountingAppNew.Views.Plan4"
                + ".HrPartnersContent\"", xaml);
            Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
            Assert.Contains(
                "الموارد البشرية: الرواتب والإجازات", xaml);
            Assert.Contains("جدول الساعات والاستغلال", xaml);
            Assert.Contains("Header=\"الشركاء\"", xaml);
            // ربط حقيقي وحفظ دائم معلن، بلا قيد محاسبي
            // وبلا بيانات تجريبية ولا معدلات مخترعة.
            Assert.Contains(
                "الإجازات والساعات تُحفظ دائمًا في كيانات Plan4", xaml);
            Assert.Contains("حفظ المسير المحسوب دائمًا", xaml);
            Assert.Contains("بلا أي قيد محاسبي هنا", xaml);
            Assert.Contains("جارٍ تحميل الموظفين والشركاء", xaml);
            Assert.DoesNotContain("LoadDemoData", Code());
            Assert.Contains("public void LoadData(", Code());
            string code = Code();
            foreach (string persisted in new[]
                     {
                         "Func<AppDbContext>? ContextFactory",
                         "LoadFromDatabaseAsync",
                         "HrOperationalAdapter.Build",
                         "PersistLeavePolicy", "PersistLeaveRequest",
                         "PersistTimesheetEntry", "PersistCapacity",
                         "SavePayrollRun_Click",
                         "Plan4HrLeavePolicyEntity",
                         "Plan4HrLeaveRequestEntity",
                         "Plan4HrTimesheetEntryEntity",
                         "Plan4HrEngineerCapacityEntity",
                         "Plan4HrPayrollRunEntity",
                         "SaveChanges",
                         // تعديلات الشركاء وحدها معاينة لا كتابة.
                         "تعديلات الشركاء هنا معاينة فقط"
                     })
                Assert.Contains(persisted, code);
        }

        [Fact]
        public void Page_UsesThemeTokensOnly_NoHardcodedNoShading()
        {
            string xaml = Xaml();
            foreach (string token in new[]
                     {
                         "UiContentBackgroundBrush", "UiSurfaceBrush",
                         "UiInputBackgroundBrush", "UiTextBrush",
                         "UiTextSecondaryBrush", "UiBorderBrush",
                         "UiBorderStrongBrush", "UiHeaderBrush",
                         "UiHeaderTextBrush", "UiPrimaryBrush",
                         "UiOnColorBrush", "UiNeutralButtonBrush",
                         "UiWarningBrush", "UiWarningSoftBrush",
                         "UiWarningTextBrush"
                     })
                Assert.Contains(
                    "{DynamicResource " + token + "}", xaml);
            // بلا ألوان صريحة وبلا ظلال إطلاقًا.
            Assert.DoesNotContain("=\"#", xaml);
            Assert.DoesNotContain("Color=\"", xaml);
            // لا ظلال/مؤثرات فعلية (Shadow في أسماء الترحيل
            // الظلي GL ليست ظلًا بصريًا).
            Assert.DoesNotContain("DropShadowEffect", xaml);
            Assert.DoesNotContain("Effect=\"", xaml);
            Assert.DoesNotContain(".Effect>", xaml);
            Assert.DoesNotContain("ShadowEffect", xaml);
            // رموز الثيم ديناميكية دائمًا؛ StaticResource للأنماط
            // المحلية فقط حتى يتبدل الفاتح/الداكن بلا إعادة بناء.
            Assert.DoesNotContain("{StaticResource Ui", xaml);
            // بلا تظليل: الصف والمتناوب نفس رمز السطح، ولا
            // محفزات مرور/تحديد ملوّنة في الصفحة.
            Assert.Contains(
                "RowBackground\" Value=\"{DynamicResource "
                + "UiSurfaceBrush}\"", xaml);
            Assert.Contains(
                "AlternatingRowBackground\" "
                + "Value=\"{DynamicResource UiSurfaceBrush}\"", xaml);
            Assert.DoesNotContain("IsMouseOver", xaml);
            Assert.DoesNotContain("AlternationIndex", xaml);
            // كل خاصية لون إما رمز ثيم ديناميكي أو نمط محلي.
            foreach (Match match in Regex.Matches(xaml,
                         "(?:Background|Foreground|BorderBrush"
                         + "|RowBackground|AlternatingRowBackground"
                         + "|HorizontalGridLinesBrush"
                         + "|VerticalGridLinesBrush)"
                         + "=\"([^\"]+)\""))
            {
                string value = match.Groups[1].Value;
                Assert.True(
                    Regex.IsMatch(value,
                        "^\\{DynamicResource Ui[A-Za-z]+Brush\\}$")
                    || Regex.IsMatch(value,
                        "^\\{StaticResource Plan4[A-Za-z]+\\}$"),
                    $"قيمة لون غير رمزية: {value}");
            }
        }

        [Fact]
        public void Page_NoInventedRatesOrAssumedWeekend()
        {
            string xaml = Xaml();
            string code = Code();
            // لا خانة نص مملوءة برقم سلفًا (راتب/نسبة/سعر/طاقة).
            Assert.DoesNotMatch("Text=\"[0-9]", xaml);
            // لا اختيار مفترض: العطلة الأسبوعية والسماحات كلها
            // غير محددة حتى يختارها المستخدم صراحة.
            Assert.DoesNotContain("IsChecked=\"True\"", xaml);
            Assert.Contains("الخانة الفارغة تعني «غير مدخل»", xaml);
            Assert.Contains("لا نسبة مخترعة ولا افتراض خفي", xaml);
            Assert.Contains("فارغها يعني بلا فائدة", xaml);
            Assert.Contains("فارغ = بلا سعر", xaml);
            Assert.Contains("فارغ = بلا حد", xaml);
            // فارغ نسبة الفائدة = صفر صريح معلن، لا نسبة مخترعة.
            Assert.Contains("فارغ النسبة يعني صراحة بلا فائدة", code);
            Assert.Contains("rate ?? 0m", code);
        }

        [Fact]
        public void Page_ControlsAndHandlersAreWired()
        {
            string xaml = Xaml();
            string code = Code();
            var names = Regex.Matches(xaml, "x:Name=\"(\\w+)\"")
                .Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
            foreach (string handler in Regex.Matches(xaml,
                         "(?:Click|SelectionChanged)=\"(\\w+)\"")
                         .Select(m => m.Groups[1].Value).Distinct())
                Assert.Contains($"void {handler}(", code);
            // كل عنصر مسمى مستعمل في الكود الخلفي فعلًا.
            foreach (string name in names)
                Assert.Contains(name, code);
        }

        [Fact]
        public void Page_CallsHrAndPartnersLogicDirectly()
        {
            string code = Code();
            foreach (string call in new[]
                     {
                         "PayrollLogic.Calculate",
                         "PayrollLogic.Validate",
                         "PayrollLogic.SummarizeRun",
                         "PayrollLogic.PercentOf",
                         "PayrollLogic.Overtime(",
                         "PayrollLogic.OvertimeWithMultiplier",
                         "PayrollLogic.UnpaidLeave(",
                         "PayrollLogic.UnpaidLeaveFromMonthly",
                         "PayrollLogic.ProratedBaseSalary",
                         "LeaveLogic.Balance",
                         "LeaveLogic.CheckApproval",
                         "LeaveLogic.AccruedDays",
                         "LeaveLogic.WorkingDays",
                         "LeaveLogic.Validate",
                         "HrTimesheetLogic.InPeriod",
                         "HrTimesheetLogic.SummarizeAll",
                         "HrTimesheetLogic.AllocateEmploymentCost",
                         "HrTimesheetLogic.Validate",
                         "Plan4PartnerLedger.BuildStatements",
                         "Plan4PartnerLedger.EvaluateDrawings",
                         "Plan4TimeWeightedDistribution.Distribute(",
                         "Plan4TimeWeightedDistribution"
                             + ".DistributeWithAppropriations",
                         "Plan4TimeWeightedDistribution"
                             + ".CalculateInterestOnCapital",
                         "Plan4TimeWeightedDistribution"
                             + ".ToCurrentEntries"
                     })
                Assert.Contains(call, code);
            // فحص المسحوبات يمرر قيود الشريك وحده كما يشترط المنطق.
            Assert.Contains("قيود هذا الشريك وحده", code);
        }

        [Fact]
        public void Payroll_ExplicitLinesOnly_NetAndRunSummary()
        {
            // النسبة والسعر والمقسّم قيم اختبار مدخلة صراحة.
            var input = new PayrollInput(
                "E1", "موظف اختبار", "فترة اختبار", 10000m,
                new[]
                {
                    PayrollLogic.Fixed("بدل مدخل",
                        PayrollLineKind.Earning, 500m),
                    PayrollLogic.PercentOf("استقطاع مدخل",
                        PayrollLineKind.Deduction, 10m, 10000m),
                    PayrollLogic.Fixed("تكلفة مكتب مدخلة",
                        PayrollLineKind.EmployerCost, 300m)
                });
            Assert.Empty(PayrollLogic.Validate(new[] { input }));
            var slip = PayrollLogic.Calculate(input);
            Assert.Equal(10500m, slip.GrossPay);
            Assert.Equal(9500m, slip.NetPay);
            Assert.Equal(10800m, slip.TotalEmploymentCost);
            Assert.False(slip.HasNegativeNet);
            var summary = PayrollLogic.SummarizeRun(
                "فترة اختبار", new[] { slip });
            Assert.Equal(9500m, summary.TotalNet);
            Assert.Equal<decimal?>(9500m, summary.AverageNet);
            // مساعدات بمعدلات مدخلة: إضافي وبدون أجر وتناسب.
            Assert.Equal(600m, PayrollLogic
                .Overtime("إضافي", 4m, 150m).Amount);
            Assert.Equal(900m, PayrollLogic
                .OvertimeWithMultiplier("إضافي", 4m, 150m, 1.5m)
                .Amount);
            Assert.Equal(1000m, PayrollLogic
                .UnpaidLeaveFromMonthly("بدون أجر", 2m, 15000m, 30m)
                .Amount);
            Assert.Equal(5000m, PayrollLogic
                .ProratedBaseSalary(10000m, 15m, 30m));
        }

        [Fact]
        public void Leave_BalanceApprovalAndAccrual_ExplicitInputs()
        {
            var policy = new LeavePolicy(
                "E1", LeaveType.Annual,
                OpeningBalanceDays: 2m, EntitlementDays: 10m,
                CarriedOverDays: 5m, CarryOverCapDays: 3m);
            var approved = new LeaveRequest(
                "L1", "E1", LeaveType.Annual,
                new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 9),
                LeaveStatus.Approved);
            var pending = new LeaveRequest(
                "L2", "E1", LeaveType.Annual,
                new DateOnly(2026, 12, 14),
                new DateOnly(2026, 12, 15),
                LeaveStatus.Pending);
            // عطلة أسبوعية مدخلة صراحة في الاختبار، لا افتراض صفحة.
            var weekend = new HashSet<DayOfWeek>
                { DayOfWeek.Friday, DayOfWeek.Saturday };
            var requests = new[] { approved, pending };
            Assert.Empty(LeaveLogic.Validate(
                new[] { policy }, requests));
            var balance = LeaveLogic.Balance(
                policy, requests, weekend);
            Assert.Equal(3m, balance.CarriedOverAppliedDays);
            Assert.Equal(2m, balance.CarriedOverForfeitedDays);
            Assert.Equal(3m, balance.TakenApprovedDays);
            Assert.Equal(12m, balance.AvailableDays);
            Assert.Equal(10m, balance.AvailableAfterPendingDays);
            var check = LeaveLogic.CheckApproval(
                policy, pending, requests, weekend);
            Assert.True(check.CanApprove);
            Assert.Equal(2m, check.RequestedWorkingDays);
            // متراكم بمعدل وسقف مدخلين: 11 شهر × 1.5 بسقف 15.
            Assert.Equal(15m, LeaveLogic.AccruedDays(
                new DateOnly(2026, 1, 15),
                new DateOnly(2026, 12, 15), 1.5m, 15m));
        }

        [Fact]
        public void Timesheet_UtilizationAndAllocation_ExplicitInputs()
        {
            var capacity = new EngineerCapacity(
                "E1", "مهندس اختبار",
                CapacityHours: 160m, EmploymentCost: 32000m);
            // نفس الإجماليات موزعة على أيام (التحقق يرفض
            // أكثر من 24 ساعة في اليوم): مفوتر 80 = 10×8،
            // داخلي 40 = 5×8، إجازة 8.
            var entries = new List<HrTimesheetEntry>();
            for (int day = 1; day <= 10; day++)
                entries.Add(new HrTimesheetEntry(
                    $"T-B{day}", "E1", new DateOnly(2026, 12, day),
                    "P1", HrTimeCategory.Billable, 8m,
                    BillingRate: 500m));
            for (int day = 11; day <= 15; day++)
                entries.Add(new HrTimesheetEntry(
                    $"T-I{day}", "E1", new DateOnly(2026, 12, day),
                    null, HrTimeCategory.Internal, 8m));
            entries.Add(new HrTimesheetEntry(
                "T-L16", "E1", new DateOnly(2026, 12, 16), null,
                HrTimeCategory.Leave, 8m));
            // خارج الفترة: يجب أن يستبعده InPeriod.
            entries.Add(new HrTimesheetEntry(
                "T-OUT", "E1", new DateOnly(2027, 1, 4), "P1",
                HrTimeCategory.Billable, 8m, BillingRate: 500m));
            var periodEntries = HrTimesheetLogic.InPeriod(
                entries, new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 31));
            Assert.Equal(16, periodEntries.Count);
            Assert.Empty(HrTimesheetLogic.Validate(
                new[] { capacity }, periodEntries));
            var summary = HrTimesheetLogic.SummarizeAll(
                new[] { capacity }, periodEntries).Single();
            Assert.Equal(128m, summary.LoggedHours);
            Assert.Equal(32m, summary.IdleHours);
            Assert.Equal(50m, summary.UtilizationPercent);
            Assert.Equal<decimal?>(200m, summary.HourlyCostOnCapacity);
            Assert.Equal<decimal?>(400m, summary.CostPerBillableHour);
            Assert.Equal(40000m, summary.BillableValue);
            Assert.Equal<decimal?>(8000m, summary.MarginOnBillableValue);
            var allocations = HrTimesheetLogic
                .AllocateEmploymentCost(capacity, periodEntries);
            Assert.Equal(32000m,
                allocations.Sum(a => a.AllocatedCost));
            Assert.Equal(20000m, allocations
                .Single(a => a.ProjectId == "P1").AllocatedCost);
            Assert.Equal(12000m, allocations
                .Single(a => a.ProjectId
                    == HrTimesheetLogic.NoProjectKey).AllocatedCost);
        }

        private static (List<Plan4Partner> Partners,
            List<Plan4OpeningBalances> Openings,
            List<Plan4CapitalMovement> Movements,
            Plan4Period Period) PartnerFixture()
        {
            var partners = new List<Plan4Partner>
            {
                new(1, "شريك أول"), new(2, "شريك ثانٍ")
            };
            var openings = new List<Plan4OpeningBalances>
            {
                new(1, 100000m, 10000m), new(2, 50000m, 0m)
            };
            var movements = new List<Plan4CapitalMovement>
            {
                new("CAP-1", 2, new DateOnly(2026, 12, 16),
                    Plan4CapitalMovementKind.Contribution, 50000m)
            };
            var period = new Plan4Period(
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 31));
            return (partners, openings, movements, period);
        }

        [Fact]
        public void Partners_StatementsAndTimeWeightedDistribution()
        {
            var (partners, openings, movements, period) =
                PartnerFixture();
            var entries = new List<Plan4CurrentEntry>
            {
                new("CUR-1", 1, new DateOnly(2026, 12, 10),
                    Plan4CurrentEntryKind.Drawings, 2000m)
            };
            var statements = Plan4PartnerLedger.BuildStatements(
                period, partners, openings, movements, entries);
            var first = statements.Single(s => s.PartnerId == 1);
            Assert.Equal(100000m, first.ClosingCapital);
            Assert.Equal(8000m, first.ClosingCurrent);
            Assert.Equal(2000m, first.TotalDrawings);
            Assert.Equal(8000m, first.AvailableForDrawings);
            var second = statements.Single(s => s.PartnerId == 2);
            Assert.Equal(100000m, second.ClosingCapital);

            // وزن رأس المال: الأول 100000×31، الثاني
            // 50000×15 + 100000×16؛ المجموع بالقرش = المبلغ.
            var result = Plan4TimeWeightedDistribution.Distribute(
                31000m, period, partners,
                Plan4ProfitWeightBasis.CapitalTimeWeighted,
                openings, movements);
            Assert.True(result.IsFullyAllocated);
            Assert.Equal(31000m, result.TotalAllocated);
            Assert.Equal(17633.03m, result.Lines
                .Single(l => l.PartnerId == 1).AllocatedAmount);
            Assert.Equal(13366.97m, result.Lines
                .Single(l => l.PartnerId == 2).AllocatedAmount);
            var generated = Plan4TimeWeightedDistribution
                .ToCurrentEntries(result, period.ToInclusive, "TEST");
            Assert.Equal(31000m,
                generated.Sum(e => e.SignedAmount));
        }

        [Fact]
        public void Partners_AppropriationInterestDrawingsAndZeroWeight()
        {
            var (partners, openings, movements, period) =
                PartnerFixture();
            // اعتماد بمقابل عمل مدخل وبلا فائدة (نسبة فارغة في
            // الصفحة = صفر صريح): الباقي يوزّع بالوزن الزمني.
            var equalOpenings = new List<Plan4OpeningBalances>
            {
                new(1, 100000m, 0m), new(2, 100000m, 0m)
            };
            var appropriation = Plan4TimeWeightedDistribution
                .DistributeWithAppropriations(
                    10000m, period, partners,
                    Plan4ProfitWeightBasis.CapitalTimeWeighted,
                    equalOpenings, null, null,
                    new Dictionary<int, decimal> { [1] = 1000m },
                    interestOnCapitalRatePercent: 0m);
            Assert.Equal(9000m, appropriation.ResidualProfit);
            Assert.Equal(5500m, appropriation.Lines
                .Single(l => l.PartnerId == 1)
                .TotalCreditedToCurrent);
            Assert.Equal(10000m,
                appropriation.TotalCreditedToCurrent);
            var generated = Plan4TimeWeightedDistribution
                .ToCurrentEntries(
                    appropriation, period.ToInclusive, "TEST");
            Assert.Equal(10000m,
                generated.Sum(e => e.SignedAmount));

            // فائدة بنسبة سنوية مدخلة صراحة في الاختبار فقط.
            var interest = Plan4TimeWeightedDistribution
                .CalculateInterestOnCapital(
                    new Plan4Period(new DateOnly(2026, 1, 1),
                        new DateOnly(2026, 1, 31)),
                    new List<Plan4Partner> { new(1, "شريك أول") },
                    annualRatePercent: 10m,
                    new List<Plan4OpeningBalances>
                        { new(1, 36500m, 0m) });
            Assert.Equal(310m, interest.TotalInterest);

            // فحص مسحوبات بقيود الشريك وحده وحد شهري مدخل.
            var ownEntries = new List<Plan4CurrentEntry>
            {
                new("CUR-1", 1, new DateOnly(2026, 12, 10),
                    Plan4CurrentEntryKind.Drawings, 2000m)
            };
            var decision = Plan4PartnerLedger.EvaluateDrawings(
                1, 9000m, new DateOnly(2026, 12, 20),
                new DateOnly(2026, 12, 20),
                openingCurrent: 10000m, ownEntries,
                new Plan4DrawingsPolicy(MonthlyLimit: 10000m));
            Assert.False(decision.IsAllowed);
            Assert.Equal(8000m, decision.CurrentBalanceBefore);
            Assert.Equal(-1000m, decision.CurrentBalanceAfter);
            Assert.Equal(11000m, decision.DrawnInMonthAfter);
            Assert.NotEmpty(decision.Errors);

            // وزن كله صفر: المبلغ غير موزّع معلن ولا قيود تولّد.
            var zero = Plan4TimeWeightedDistribution.Distribute(
                1000m, period, partners,
                Plan4ProfitWeightBasis.CapitalTimeWeighted);
            Assert.Equal(1000m, zero.Undistributed);
            Assert.Throws<InvalidOperationException>(() =>
                Plan4TimeWeightedDistribution.ToCurrentEntries(
                    zero, period.ToInclusive, "TEST"));
        }
    }
}
