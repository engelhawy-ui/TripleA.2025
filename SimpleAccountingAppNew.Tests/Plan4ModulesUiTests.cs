using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services.Plan4.CodeHealth;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.Parties;
using SimpleAccountingAppNew.Views.Plan4;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4: صفحة المديولات والطرف الموحّد وصحة الكود
    /// (Views/Plan4/ModulesContent). اختبارات نص مصدر للواجهة
    /// (RTL عربي، رموز ثيم فقط، بلا تظليل) وسلوك فعلي على
    /// منطق Services/Plan4 عبر معاينات الصفحة التجريبية
    /// الموسومة. تفعيل المديولات لكل مكتب محفوظ دائمًا في
    /// AppMetaEntries ويُحمَّل عند الفتح؛ الطرف الموحّد
    /// وصحة الكود والمعاينات في الذاكرة فقط.
    /// </summary>
    public class Plan4ModulesUiTests
    {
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

        private static string ReadPage(string fileName) =>
            File.ReadAllText(Path.Combine(
                FindRepoRoot(), "Views", "Plan4", fileName));

        [Fact]
        public void Page_IsArabicRtl_WithThreeTabsAndAutomationIds()
        {
            var xaml = ReadPage("ModulesContent.xaml");
            Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
            Assert.Contains(
                "x:Class=\"SimpleAccountingAppNew.Views.Plan4.ModulesContent\"",
                xaml);
            foreach (var header in new[]
                     { "المديولات", "الطرف الموحّد", "صحة الكود" })
                Assert.Contains($"Header=\"{header}\"", xaml);
            foreach (var id in new[]
                     {
                         "Plan4Modules.Page", "Plan4Modules.ModulesGrid",
                         "Plan4Modules.EnableModule",
                         "Plan4Modules.DisableModule",
                         "Plan4Modules.PartiesGrid",
                         "Plan4Modules.ValidateParty",
                         "Plan4Modules.FindDuplicates",
                         "Plan4Modules.EvaluateMerge",
                         "Plan4Modules.ApplyMerge",
                         "Plan4Modules.AnalyzeCodeHealth",
                         "Plan4Modules.Ratchet",
                     })
                Assert.Contains(id, xaml);
            // كل زر في الواجهة له معالج في الكود الخلفي
            // الصفحة موزعة partials (Parties/Persistence).
            var code = ReadPage("ModulesContent.xaml.cs")
                + ReadPage("ModulesContent.Parties.cs")
                + ReadPage("ModulesContent.Persistence.cs");
            foreach (Match click in Regex.Matches(xaml, "Click=\"(\\w+)\""))
                Assert.Contains($"void {click.Groups[1].Value}(", code);
        }

        [Fact]
        public void Page_UsesThemeTokensOnly_WithoutShading()
        {
            var xaml = ReadPage("ModulesContent.xaml");
            // لا ألوان صلبة ولا ظلال ولا تأثيرات تظليل
            Assert.DoesNotMatch("#[0-9A-Fa-f]{6}\\b", xaml);
            Assert.DoesNotContain("DropShadow", xaml);
            Assert.DoesNotContain("Effect=", xaml);
            Assert.DoesNotContain("Opacity=", xaml);
            // صفوف الجداول بلا تظليل متناوب: البديل = الأساسي
            Assert.Contains(
                "<Setter Property=\"RowBackground\" " +
                "Value=\"{DynamicResource UiSurfaceBrush}\"/>", xaml);
            Assert.Contains(
                "<Setter Property=\"AlternatingRowBackground\" " +
                "Value=\"{DynamicResource UiSurfaceBrush}\"/>", xaml);
            // كل رمز ثيم مستخدم معرّف فعلًا في ShellStyles
            var shellStyles = File.ReadAllText(Path.Combine(
                FindRepoRoot(), "Styles", "ShellStyles.xaml"));
            var tokens = Regex.Matches(xaml,
                    @"DynamicResource (Ui[A-Za-z]+Brush)\}")
                .Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.True(tokens.Count >= 8, $"tokens: {tokens.Count}");
            foreach (var token in tokens)
                Assert.Contains($"x:Key=\"{token}\"", shellStyles);
        }

        [Fact]
        public void CodeBehind_BindsRealLogic_PersistsModuleStateOnly()
        {
            var code = ReadPage("ModulesContent.xaml.cs");
            foreach (var call in new[]
                     {
                         "_registry.SetEnabled(", "_registry.Validate()",
                         "_registry.GetRoutes(", "_registry.GetPermissions(",
                         "_registry.GetSearchProviders(",
                         "PartyValidation.Validate(",
                         "PartyDuplicateDetection.CheckCandidate(",
                         "PartyDuplicateDetection.FindDuplicates(",
                         "PartyMergeGuard.Evaluate(",
                         "PartyMergeGuard.ApplyMerge(",
                         "PartyMergeGuard.BuildRequiredSteps(",
                         "CodeHealthReportBuilder.Build(",
                         "CodeHealthReportBuilder.RenderText(",
                         "CodeHealthRatchet.Evaluate(",
                         "CodeHealthRatchet.SuggestTightenedBaseline(",
                         "PartyIdentifiers.Mask(",
                     })
                Assert.Contains(call, code);
            // حفظ دائم لتفعيل المديولات وحده في الملف
            // الجزئي: تحميل عند الفتح وكتابة عند التبديل عبر
            // ModuleStateStore في طبقة الخدمة، وتطبيق فوري
            // على بوابة إنفاذ الـShell (مهمة 34).
            Assert.Contains("LoadPersistedModuleState()", code);
            Assert.Contains("PersistModuleState()", code);
            Assert.Contains("RefreshShellSidebar()", code);
            string persistence = ReadPage(
                "ModulesContent.Persistence.cs");
            foreach (string persisted in new[]
                     {
                         "ModuleStateStore.Load(",
                         "ModuleStateStore.Save(",
                         "ModuleShellGate.ApplyState(",
                         "ModuleShellGate.SetCurrentOffice(",
                         "AppDbContextFactory.Default.CreateDbContext()"
                     })
                Assert.Contains(persisted, persistence);
            // لا ادعاء قديم بأن التفعيل لا يغيّر التنقّل
            Assert.DoesNotContain("لا يغيّر تنقّل", code);
            Assert.DoesNotContain(
                "لا يغيّر تنقّل", ReadPage("ModulesContent.xaml"));
            Assert.Contains(
                "تفعيل المديولات محفوظ دائمًا",
                ReadPage("ModulesContent.xaml"));
            // لا قرص ولا ملفات مشتركة من الصفحة، والطرف
            // وصحة الكود يبقيان في الذاكرة.
            Assert.DoesNotContain("System.IO", code);
            Assert.DoesNotContain("File.", code);
            Assert.DoesNotContain("Directory.", code);
            Assert.DoesNotContain("System.IO", persistence);
            Assert.DoesNotContain("File.", persistence);
            // ربط المضيف صريح بدل لمس أي حالة مشتركة
            Assert.Contains("public void LoadModules(", code);
            Assert.Contains("public void LoadParties(", code);
            Assert.Contains("public void LoadSources(", code);
        }

        [Fact]
        public void SampleRegistry_EnforcesCoreDependentsAndOfficeIsolation()
        {
            var registry = ModulesContent.BuildSampleRegistry();
            Assert.Empty(registry.Validate());

            // الأساسي لا يُعطَّل، والسبب يُعرض عربيًا
            var core = registry.SetEnabled("office-1", "shell", false);
            Assert.False(core.Success);
            Assert.Contains(core.Problems, p =>
                p.Error == ModuleEnablementError.CoreModuleCannotBeDisabled);
            Assert.Contains("أساسي",
                ModulesContent.DescribeEnablementProblem(core.Problems[0]));
            Assert.True(registry.IsEnabled("office-1", "shell"));

            // التقارير معطّلة افتراضيًا؛ تفعيلها لمكتب لا يسرّب لغيره
            Assert.False(registry.IsEnabled("office-1", "reports"));
            Assert.True(registry.SetEnabled("office-1", "reports", true).Success);
            Assert.True(registry.IsEnabled("office-1", "reports"));
            Assert.False(registry.IsEnabled("office-2", "reports"));

            // تعطيل العملاء مرفوض ما دام معتمِد مفعّل يعتمد عليها
            var blocked = registry.SetEnabled("office-1", "clients", false);
            Assert.False(blocked.Success);
            Assert.Contains(blocked.Problems, p =>
                p.Error == ModuleEnablementError.HasEnabledDependents
                && p.RelatedModuleKey == "reports");
            Assert.True(registry.IsEnabled("office-1", "clients"));
            // ولمكتب آخر بلا تقارير مفعّلة ينجح التعطيل ويخفي المعلن
            Assert.True(registry.SetEnabled("office-2", "clients", false).Success);
            Assert.Empty(registry.GetSearchProviders("office-2"));
            Assert.NotEmpty(registry.GetSearchProviders("office-1"));
        }

        [Fact]
        public void SampleParties_DuplicateIsMasked_AndMergeGuardDecides()
        {
            var parties = ModulesContent.BuildSampleParties();
            Assert.All(parties, p =>
                Assert.True(PartyValidation.Validate(p).IsValid));

            // هاتف واحد بصيغتين: تطابق محتمل مقنّع بلا تسريب الرقم
            var matches = PartyDuplicateDetection.FindDuplicates(parties);
            var phone = Assert.Single(matches);
            Assert.Equal(PartyDuplicateKind.Phone, phone.Kind);
            Assert.Equal(PartyDuplicateStrength.Possible, phone.Strength);
            var described = ModulesContent.DescribeDuplicate(phone);
            Assert.Contains(phone.MaskedValue, described);
            Assert.DoesNotContain("01012345678", described);

            var survivor = parties[0];
            var absorbed = parties[1];
            // حركات مالية للطرفين: ممنوع دون خطة معتمدة
            var blocked = PartyMergeGuard.Evaluate(
                survivor, absorbed,
                new PartyFinancialFootprint(survivor.Id, 3, 1, 100m),
                new PartyFinancialFootprint(absorbed.Id, 2, 0, 50m));
            Assert.False(blocked.Allowed);
            Assert.True(blocked.RequiresPlan);
            Assert.Contains(PartyMergeBlocker.BothHaveFinancialMovements,
                blocked.Blockers);
            Assert.Contains("خطة معتمدة",
                ModulesContent.DescribeBlocker(
                    PartyMergeBlocker.BothHaveFinancialMovements));

            // ممتص بلا حركات: مسموح، اتحاد أدوار وشاهد لا حذف
            var merged = PartyMergeGuard.ApplyMerge(
                survivor, absorbed,
                new PartyFinancialFootprint(survivor.Id, 3, 1, 100m),
                PartyFinancialFootprint.Empty(absorbed.Id));
            Assert.True(merged.Success);
            Assert.Equal(
                PartyRole.Contractor | PartyRole.UnitOwner | PartyRole.Client,
                merged.Survivor!.Roles);
            Assert.False(merged.Tombstone!.IsActive);
            Assert.Equal(survivor.Id, merged.Tombstone.MergedIntoId);
            Assert.NotEmpty(PartyMergeGuard.BuildRequiredSteps(
                survivor, absorbed,
                new PartyFinancialFootprint(survivor.Id, 3, 1, 100m),
                PartyFinancialFootprint.Empty(absorbed.Id)));
        }

        [Fact]
        public void SampleSources_LogicalUnitsCycleAndRatchet()
        {
            var sources = ModulesContent.BuildSampleSources();
            var report = CodeHealthReportBuilder.Build(sources);

            // ثلاثة ملفات في ملفين منطقيين (partial لا يخدع القياس)
            Assert.Equal(3, report.FileCount);
            Assert.Equal(2, report.LogicalFiles.Count);
            Assert.True(report.Lines.NetCode > 0);
            Assert.Equal(
                report.Lines.Blank + report.Lines.CommentOnly
                + report.Lines.NetCode,
                report.Lines.Gross);

            // الدورة المقصودة بين Alpha وBeta مكتشفة ومخالفة للراتشت
            var cycle = Assert.Single(report.Cycles);
            Assert.Contains("Alpha", cycle.Modules);
            Assert.Contains("Beta", cycle.Modules);
            var ratchet = CodeHealthRatchet.Evaluate(
                report, new RatchetBaselineDto());
            Assert.False(ratchet.Passed);
            Assert.Contains(ratchet.Violations, v =>
                v.Kind == RatchetViolationKind.CircularDependency);

            // سقف إجمالي أضيق من المقاس مخالفة مسماة، والمقترح لا يرتفع
            var tight = new RatchetBaselineDto
            {
                TotalNetCodeLines = report.Lines.NetCode - 1,
            };
            var tightResult = CodeHealthRatchet.Evaluate(report, tight);
            Assert.Contains(tightResult.Violations, v =>
                v.Kind == RatchetViolationKind.TotalNetCodeLines);
            var suggested = CodeHealthRatchet.SuggestTightenedBaseline(
                report, tight);
            Assert.True(
                suggested.TotalNetCodeLines <= tight.TotalNetCodeLines);
            Assert.Contains("تقرير صحة الكود",
                CodeHealthReportBuilder.RenderText(report, tight));
        }
    }
}
