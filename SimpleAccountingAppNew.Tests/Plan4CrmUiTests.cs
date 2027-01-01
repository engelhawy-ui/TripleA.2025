using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services.Plan4.Client360;
using SimpleAccountingAppNew.Services.Plan4.Crm;
using SimpleAccountingAppNew.Views.Plan4;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — واجهة CRM وملف العميل 360: صفحة عربية RTL
    /// مربوطة بمنطق Plan4 النقي وبالقاعدة فعليًا: الافتراضي
    /// فرص/متابعات/عروض حقيقية من كيانات Plan4 عبر
    /// AppDbContext قراءة وحفظًا دائمًا، وملف العميل 360
    /// قراءة فقط عبر Client360Adapter، والتجريبي الموسوم
    /// معاينة صريحة فقط لا افتراضي. ألوانها رموز ثيم فقط،
    /// وجداولها بلا تظليل متناوب، ولا إنشاء لعنصر WPF في
    /// الاختبار: فحص مصدر + حساب على البيانات التجريبية
    /// الموسومة نفسها التي تعرضها المعاينة الصريحة.
    /// </summary>
    public class Plan4CrmUiTests
    {
        private static readonly DateOnly Today = new(2026, 12, 27);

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

        private static string ReadView(string fileName) =>
            File.ReadAllText(Path.Combine(
                FindRepoRoot(), "Views", "Plan4", fileName))
                .Replace("\r\n", "\n");

        private static string Xaml => ReadView("CrmContent.xaml");

        // كود الصفحة موزع partials (المساعد السياقي في
        // CrmContent.Assistant.cs)؛ الفحص على مجموعها.
        private static string Code => Regex.Replace(
            ReadView("CrmContent.xaml.cs")
            + ReadView("CrmContent.Assistant.cs")
            + ReadView("CrmContent.Conversion.cs"),
            @"(?<=\w)\s*\n\s*(?=\.)", "");

        // ---------- شكل الصفحة: عربي RTL ووسم تجريبي ----------

        [Fact]
        public void Page_IsArabicRtl_RealByDefault_DemoLabeledOnly()
        {
            var xaml = Xaml;
            Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
            Assert.Contains(
                "x:Class=\"SimpleAccountingAppNew.Views.Plan4.CrmContent\"",
                xaml);
            Assert.Contains("إدارة علاقات العملاء وملف العميل 360", xaml);
            // الافتراضي حقيقي محفوظ دائمًا، لا تجريبي.
            Assert.Contains(
                "جارٍ تحميل فرص CRM الحقيقية من قاعدة البرنامج", xaml);
            Assert.Contains("إضافة فرصة ومتابعة وعرض سعر (حفظ دائم)",
                xaml);
            Assert.Contains("Plan4CrmOpportunities", xaml);
            Assert.Contains("حفظ الفرصة", xaml);
            // وسم التجريبي يظهر في الكود عند المعاينة الصريحة فقط.
            Assert.Contains("بيانات تجريبية موسومة", Code);
            Assert.Contains("ليست بيانات عملاء حقيقية", Code);
            Assert.Contains("x:Name=\"DemoBanner\"", xaml);
            Assert.Contains("Plan4.Crm.DemoBanner", xaml);
            Assert.Contains("ملخص مراحل خط الفرص", xaml);
            Assert.Contains("مهام المتابعة المتأخرة", xaml);
            Assert.Contains("عروض الأسعار وتحويلها إلى بيانات عقد", xaml);
            Assert.Contains("تنبيهات ملف العميل", xaml);
            Assert.Contains("الأرصدة والصافي العام", xaml);
            Assert.Contains("عيوب بيانات رُصدت ولم تُخفَ", xaml);
        }

        [Fact]
        public void Page_UsesThemeTokensOnly_NoHardColors()
        {
            var xaml = Xaml;
            Assert.DoesNotMatch(
                new Regex("#[0-9A-Fa-f]{3,8}\\b"), xaml);
            var resources = Regex.Matches(
                    xaml, @"\{DynamicResource\s+([A-Za-z0-9_.]+)\}")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();
            Assert.NotEmpty(resources);
            Assert.All(resources,
                key => Assert.StartsWith("Ui", key));
            Assert.Contains("UiContentBackgroundBrush", resources);
            Assert.Contains("UiSurfaceBrush", resources);
            Assert.Contains("UiTextBrush", resources);
            Assert.Contains("UiWarningSoftBrush", resources);
            Assert.Contains("UiWarningTextBrush", resources);
        }

        [Fact]
        public void Tables_HaveNoAlternatingShading()
        {
            var xaml = Xaml;
            // الصف والمتناوب في نمط Plan4Grid بصيغة Setter
            // (Property/Value) أو خاصية مباشرة.
            var row = Regex.Match(xaml,
                @"RowBackground""?\s*(?:Value=)?""\{DynamicResource\s+"
                + @"([A-Za-z0-9_.]+)\}""");
            var alternating = Regex.Match(xaml,
                @"AlternatingRowBackground""?\s*(?:Value=)?"""
                + @"""\{DynamicResource\s+([A-Za-z0-9_.]+)\}""");
            Assert.True(row.Success, "RowBackground برمز ثيم مطلوب");
            Assert.True(alternating.Success,
                "AlternatingRowBackground برمز ثيم مطلوب");
            // نفس الرمز للصف والمتناوب = بلا تظليل في الوضعين
            Assert.Equal(row.Groups[1].Value, alternating.Groups[1].Value);
            Assert.Equal("UiSurfaceBrush", row.Groups[1].Value);
            // كل جدول على نمط Plan4Grid الواحد، قراءة فقط
            var grids = Regex.Matches(xaml, @"<DataGrid\s").Count;
            var styled = Regex.Matches(
                xaml, @"Style=""\{StaticResource Plan4Grid\}""").Count;
            Assert.True(grids >= 10, $"جداول الصفحة: {grids}");
            Assert.Equal(grids, styled);
            Assert.Contains(
                "<Setter Property=\"IsReadOnly\" Value=\"True\"/>", xaml);
            Assert.Contains(
                "<Setter Property=\"AutoGenerateColumns\" "
                + "Value=\"False\"/>", xaml);
        }

        [Fact]
        public void Bindings_AndNamedGrids_ExistInCodeBehind()
        {
            var xaml = Xaml;
            var code = Code;
            var bound = Regex.Matches(
                    xaml, @"Binding=""\{Binding\s+([A-Za-z0-9_]+)\}""")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();
            Assert.NotEmpty(bound);
            Assert.All(bound, name => Assert.Contains(name, code));
            var named = Regex.Matches(xaml, @"x:Name=""([A-Za-z0-9_]+)""")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();
            Assert.All(named, name => Assert.Contains(name, code));
        }

        // ---------- الربط بمنطق خطة 4 وبالقاعدة حفظًا دائمًا ----------

        [Fact]
        public void Page_IsBoundToPlan4Logic_WithPersistentDatabase()
        {
            var code = Code;
            Assert.Contains("CrmPipelineLogic.Summarize", code);
            Assert.Contains("CrmPipelineLogic.StageLabel", code);
            Assert.Contains("CrmPipelineLogic.EffectiveProbability", code);
            Assert.Contains("CrmPipelineLogic.WeightedValue", code);
            Assert.Contains("CrmPipelineLogic.ProbabilitySourceOf", code);
            Assert.Contains("CrmPipelineLogic.FollowUpStateOn", code);
            Assert.Contains("CrmPipelineLogic.OverdueFollowUpTasks", code);
            Assert.Contains("CrmOfferConverter.StatusLabel", code);
            Assert.Contains(
                "CrmOfferConverter.ConvertToContractData", code);
            Assert.Contains("Client360Aggregator.Build", code);
            Assert.Contains("public void LoadData(", code);
            Assert.Contains("IsDemoData", code);
            // ربط حقيقي: سياق قصير العمر قابل للحقن، تحميل
            // عند الفتح، وحفظ دائم في كيانات Plan4 الخمسة.
            Assert.Contains("Func<AppDbContext>? ContextFactory", code);
            Assert.Contains("AppDbContextFactory.Default", code);
            Assert.Contains("LoadFromDatabaseAsync", code);
            Assert.Contains("Set<Plan4CrmOpportunityEntity>()", code);
            Assert.Contains("Plan4CrmFollowUpEntity", code);
            Assert.Contains("Plan4CrmOfferEntity", code);
            Assert.Contains("Plan4CrmOfferLineEntity", code);
            Assert.Contains(
                "Plan4CrmOpportunityStageChangeEntity", code);
            Assert.Contains("SaveChangesAsync", code);
            // ملف العميل الحقيقي قراءة فقط عبر المحوّل،
            // والتجريبي لا يُحمَّل إلا بطلب صريح.
            Assert.Contains("Client360Adapter.BuildAsync", code);
            Assert.Contains("public void LoadDemoData(", code);
        }

        [Fact]
        public void DemoData_IsLabeledDemoEverywhere()
        {
            var opportunities =
                CrmContent.CreateDemoOpportunities(Today);
            Assert.All(opportunities, o =>
            {
                Assert.StartsWith("DEMO-", o.Id);
                Assert.Contains("تجريبي", o.ClientName);
                Assert.Contains("تجريبي", o.Title);
            });
            var client = CrmContent.CreateDemoClient360(Today).Client;
            Assert.StartsWith("DEMO-", client.Id);
            Assert.Contains("تجريبي", client.Name);
            Assert.EndsWith("@example.invalid", client.Email);
            Assert.Contains("تجريبي", client.Phone);
        }

        // ---------- حسابات البيانات التجريبية المعروضة ----------

        [Fact]
        public void DemoPipeline_SummarizesThroughPlan4Logic()
        {
            var opportunities =
                CrmContent.CreateDemoOpportunities(Today);
            // المراحل الست كلها ممثلة في العرض التجريبي
            Assert.Equal(
                Enum.GetValues<CrmStage>().OrderBy(s => s),
                opportunities.Select(o => o.Stage)
                    .Distinct().OrderBy(s => s));

            var summary = CrmPipelineLogic.Summarize(opportunities, Today);
            Assert.Equal(4, summary.OpenCount);
            Assert.Equal(1, summary.WonCount);
            Assert.Equal(1, summary.LostCount);
            Assert.Equal(470_000m, summary.OpenKnownValue);
            Assert.Equal(1, summary.OpenUnknownValueCount);
            // 180أ×80% يدوي + 250أ×50% مرحلة + 40أ×10% مرحلة
            Assert.Equal(273_000m, summary.WeightedOpenKnownValue);
            Assert.Equal(300_000m, summary.WonKnownValue);
            Assert.Equal(50m, summary.WinRatePercent);
            Assert.Single(summary.OverdueFollowUps);
            Assert.Equal(6, summary.ByStage.Count);

            var overdueTasks = CrmPipelineLogic.OverdueFollowUpTasks(
                CrmContent.CreateDemoFollowUps(Today), Today);
            var task = Assert.Single(overdueTasks);
            Assert.Equal(3, task.OverdueDaysOn(Today));
        }

        [Fact]
        public void DemoOffers_ConvertHonestlyWithoutInventedData()
        {
            var opportunities =
                CrmContent.CreateDemoOpportunities(Today);
            var offers = CrmContent.CreateDemoOffers(Today);
            Assert.Equal(3, offers.Count);

            var accepted = offers.Single(
                o => o.Status == CrmOfferStatus.Accepted);
            var result = CrmOfferConverter.ConvertToContractData(
                accepted,
                opportunities.Single(o => o.Id == accepted.OpportunityId));
            Assert.NotNull(result.Draft);
            Assert.Equal(180_000m, result.Draft!.TotalAmount);
            // رقم العقد وتاريخ البدء لا يُخترعان في الصفحة
            Assert.False(result.IsComplete);
            Assert.Contains("رقم العقد", result.MissingFields);
            Assert.Contains("تاريخ بدء العقد", result.MissingFields);

            foreach (var offer in offers.Where(
                o => o.Status != CrmOfferStatus.Accepted))
            {
                var blocked = CrmOfferConverter.ConvertToContractData(
                    offer,
                    opportunities.Single(
                        o => o.Id == offer.OpportunityId));
                Assert.Null(blocked.Draft);
                Assert.NotEmpty(blocked.Reasons);
            }
        }

        [Fact]
        public void DemoClient360_AggregatesThroughPlan4Logic()
        {
            var profile = Client360Aggregator.Build(
                CrmContent.CreateDemoClient360(Today),
                new Client360Options
                {
                    AsOf = Today.ToDateTime(TimeOnly.MinValue)
                });

            Assert.Equal(2, profile.Contracts.TotalCount);
            Assert.Equal(1, profile.Licenses.ExpiringSoonCount);
            Assert.Equal(0, profile.Licenses.ExpiredCount);
            Assert.Equal(1, profile.Projects.OverdueCount);
            Assert.Equal(77.50m,
                profile.Projects.AverageProgressPercent);
            Assert.Equal(1, profile.Dues.OverdueCount);
            Assert.Equal(1, profile.Dues.DueSoonCount);
            Assert.Equal(1, profile.Documents.ExpiringSoonCount);
            Assert.Equal(1, profile.Documents.NoExpiryDateCount);
            Assert.Equal(2, profile.Activities.TotalCount);
            Assert.Empty(profile.DataIssues);
            Assert.NotEmpty(profile.Alerts);
            Assert.Equal(Client360AttentionLevel.Critical,
                profile.AttentionLevel);

            var net = Assert.Single(
                profile.Balances.NetPositionByCurrency);
            Assert.Equal("EGP", net.Currency);
            Assert.Equal(120_000m, net.ContractOutstandingAmount);
            Assert.Equal(5_000m, net.IndependentNetAmount);
            Assert.Equal(125_000m, net.NetAmount);
        }
    }
}
