using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات مواقع (دفعة ثانية): «بدون بند أتعاب» قصد صريح،
    /// نسخ مراحل بكل المستويات مع إعادة حساب، مزامنة استيراد
    /// الجدول، حواجز حفظ، فلتر متأخرة ظاهر وفلترة متسلسلة،
    /// افتراضيات إضافة مرحلة، تاريخ مصروف مطلوب، إنشاء مشروع
    /// من قالب/عقد، وبطاقة يومية بكل الحقول المدخلة.
    /// سلوكي لما يعمل بلا واجهة، ومصدري لما هو واجهة فقط.
    /// </summary>
    public class SiteFixes2Tests
    {
        private static AppDbContext NewContext() => new(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return File.ReadAllText(
                        Path.Combine(dir.FullName, Path.Combine(parts))).Replace("\r\n", "\n");
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        private static SiteProject SeedProject(
            AppDbContext ctx, string status = "لم تبدأ",
            decimal progress = 0m, DateTime? completedAt = null,
            int? contractId = null, int clientId = 1)
        {
            var project = new SiteProject
            {
                ProjectCode = "PRJ-" + Guid.NewGuid().ToString("N")[..6],
                ProjectName = "مشروع اختبار",
                ClientId = clientId,
                SiteAddress = "عنوان اختبار",
                ProjectTypeId = 1,
                Status = status,
                ProgressPercentage = progress,
                CompletedAt = completedAt,
                SupervisionContractId = contractId
            };
            ctx.SiteProjects.Add(project);
            ctx.SaveChanges();
            return project;
        }

        private static SiteProjectStage SeedStage(
            AppDbContext ctx, int projectId, string name,
            int? parentId = null, string status = "لم تبدأ",
            decimal progress = 0m, decimal weight = 10m,
            decimal? fixedOverride = null)
        {
            var stage = new SiteProjectStage
            {
                ProjectId = projectId,
                StageName = name,
                ParentStageId = parentId,
                Status = status,
                ProgressPercentage = progress,
                Weight = weight,
                FixedFeeShareOverride = fixedOverride
            };
            ctx.SiteProjectStages.Add(stage);
            ctx.SaveChanges();
            return stage;
        }

        // ---------- 1) «بدون بند أتعاب» لا يستحق أتعابًا ----------

        private sealed class ExpenseFixture
        {
            public AppDbContext Ctx { get; } = NewContext();
            public SiteProject Project { get; }
            public SiteProjectStage Stage { get; }
            public SupervisionFeeItem Finishing { get; }

            public ExpenseFixture()
            {
                var contract = new ProfessionalSupervisionContract
                {
                    ContractNumber = "SUP-T",
                    ClientId = 1,
                    EngineerId = 1,
                    FeesType = "نسبة مئوية",
                    ContractKind = SupervisionContractKind.Percentage,
                    FeesPercentage = 10m
                };
                Ctx.ProfessionalSupervisionContracts.Add(contract);
                Ctx.SaveChanges();
                Finishing = new SupervisionFeeItem
                {
                    SupervisionContractId = contract.ID,
                    Name = "تشطيب",
                    Kind = SupervisionFeeItemKind.Finishing,
                    Percentage = 10m,
                    IsActive = true
                };
                Ctx.SupervisionFeeItems.Add(Finishing);
                Ctx.SaveChanges();
                Project = SeedProject(Ctx, contractId: contract.ID);
                Stage = SeedStage(Ctx, Project.Id, "تشطيبات");
            }

            public SiteProjectExpense NewExpense(bool explicitNone) => new()
            {
                SiteProjectId = Project.Id,
                StageId = Stage.Id,
                Date = new DateTime(2026, 1, 10),
                Description = "مصروف اختبار",
                Category = "خامات",
                ExpenseKind = SiteExpenseKind.ProjectCost,
                FeeItemId = null,
                ExplicitlyNoFeeItem = explicitNone,
                IncludeInFeeBase = true,
                Amount = 100000m
            };

            public decimal Accrued() => Ctx.SupervisionFeeAccruals
                .AsNoTracking().Sum(a => a.Amount);
        }

        [Fact]
        public async Task ExplicitNoFeeItem_Create_DoesNotAutoAssignFinishingOrAccrue()
        {
            var fx = new ExpenseFixture();
            var service = new SiteProjectExpenseService(fx.Ctx);

            var expense = await service.CreateExpenseAsync(
                fx.NewExpense(explicitNone: true));

            Assert.Null(expense.FeeItemId);
            Assert.False(expense.IncludeInFeeBase);
            Assert.Equal(0m, fx.Accrued());
        }

        [Fact]
        public async Task UnspecifiedFeeItem_Create_StillDefaultsToFinishing()
        {
            var fx = new ExpenseFixture();
            var service = new SiteProjectExpenseService(fx.Ctx);

            var expense = await service.CreateExpenseAsync(
                fx.NewExpense(explicitNone: false));

            Assert.Equal(fx.Finishing.Id, expense.FeeItemId);
            Assert.Equal(10000m, fx.Accrued());
        }

        [Fact]
        public async Task ExplicitNoFeeItem_Update_ZeroesAccrualConsistently()
        {
            var fx = new ExpenseFixture();
            var service = new SiteProjectExpenseService(fx.Ctx);
            var created = await service.CreateExpenseAsync(
                fx.NewExpense(explicitNone: false));
            Assert.Equal(10000m, fx.Accrued());

            var edit = fx.NewExpense(explicitNone: true);
            edit.Id = created.Id;
            var updated = await service.UpdateExpenseAsync(edit);

            Assert.Null(updated.FeeItemId);
            Assert.False(updated.IncludeInFeeBase);
            Assert.Equal(0m, fx.Accrued());
        }

        // ---------- 6) نسخ مراحل قالب/مشروع ----------

        [Fact]
        public async Task CopyTemplate_AllLevels_AndRecalculatesTarget()
        {
            using var ctx = NewContext();
            var type = new SiteProjectType { TypeName = "سكني" };
            ctx.SiteProjectTypes.Add(type);
            ctx.SaveChanges();
            var template = new SiteWorkflowTemplate
            {
                TemplateName = "قالب اختبار",
                ProjectTypeId = type.Id
            };
            ctx.SiteWorkflowTemplates.Add(template);
            ctx.SaveChanges();
            var root = new SiteWorkflowTemplateStage
            {
                TemplateId = template.Id, StageName = "أم", SortOrder = 1,
                DefaultWeight = 10m
            };
            ctx.SiteWorkflowTemplateStages.Add(root);
            ctx.SaveChanges();
            var child = new SiteWorkflowTemplateStage
            {
                TemplateId = template.Id, StageName = "ابنة",
                ParentStageId = root.Id, SortOrder = 1, DefaultWeight = 10m
            };
            ctx.SiteWorkflowTemplateStages.Add(child);
            ctx.SaveChanges();
            ctx.SiteWorkflowTemplateStages.Add(new SiteWorkflowTemplateStage
            {
                TemplateId = template.Id, StageName = "حفيدة",
                ParentStageId = child.Id, SortOrder = 1, DefaultWeight = 10m
            });
            ctx.SaveChanges();

            // هدف مكتمل 100%: إضافة مراحل 0% يجب أن تخفضه وتلغي اكتماله
            var target = SeedProject(ctx, status: "مكتملة", progress: 100m,
                completedAt: DateTime.UtcNow);
            SeedStage(ctx, target.Id, "قديمة", status: "مكتملة",
                progress: 100m, weight: 10m);

            var added = await new SiteTemplateService(ctx)
                .CopyTemplateStagesToProjectAsync(template.Id, target.Id);

            Assert.Equal(3, added.Count);
            var grandchild = added.Single(s => s.StageName == "حفيدة");
            var copiedChild = added.Single(s => s.StageName == "ابنة");
            var copiedRoot = added.Single(s => s.StageName == "أم");
            Assert.Equal(copiedChild.Id, grandchild.ParentStageId);
            Assert.Equal(copiedRoot.Id, copiedChild.ParentStageId);

            var reloaded = await ctx.SiteProjects.AsNoTracking()
                .SingleAsync(p => p.Id == target.Id);
            // نهائية فقط: القديمة المكتملة 100% والحفيدة المنسوخة
            // 0% متساويتا الوزن = 50% (الأم والابنة أبوان لا يُحسبان)
            Assert.Equal(50m, reloaded.ProgressPercentage);
            Assert.NotEqual("مكتملة", reloaded.Status);
            Assert.Null(reloaded.CompletedAt);
        }

        [Fact]
        public async Task CopyProject_AllLevels_NoFixedFeeShareOverride_Recalculates()
        {
            using var ctx = NewContext();
            var source = SeedProject(ctx);
            var root = SeedStage(ctx, source.Id, "أم", fixedOverride: 5000m);
            var child = SeedStage(ctx, source.Id, "ابنة",
                parentId: root.Id, fixedOverride: 3000m);
            SeedStage(ctx, source.Id, "حفيدة",
                parentId: child.Id, fixedOverride: 1000m);
            var target = SeedProject(ctx, status: "مكتملة", progress: 100m,
                completedAt: DateTime.UtcNow);

            var added = await new SiteTemplateService(ctx)
                .CopyProjectStagesAsync(source.Id, target.Id);

            Assert.Equal(3, added.Count);
            Assert.All(added, s => Assert.Null(s.FixedFeeShareOverride));
            var reloaded = await ctx.SiteProjects.AsNoTracking()
                .SingleAsync(p => p.Id == target.Id);
            Assert.Equal(0m, reloaded.ProgressPercentage);
            Assert.Equal("لم تبدأ", reloaded.Status);
            Assert.Null(reloaded.CompletedAt);
        }

        [Fact]
        public async Task CopyTemplate_BrokenParentChain_RefusedExplicitly()
        {
            using var ctx = NewContext();
            var template = new SiteWorkflowTemplate
            {
                TemplateName = "قالب مكسور", ProjectTypeId = 1
            };
            ctx.SiteWorkflowTemplates.Add(template);
            ctx.SaveChanges();
            ctx.SiteWorkflowTemplateStages.Add(new SiteWorkflowTemplateStage
            {
                TemplateId = template.Id, StageName = "يتيمة",
                ParentStageId = 99999
            });
            ctx.SaveChanges();
            var target = SeedProject(ctx);

            var ex = await Assert.ThrowsAsync<Exception>(() =>
                new SiteTemplateService(ctx)
                    .CopyTemplateStagesToProjectAsync(template.Id, target.Id));
            Assert.Contains("يتيمة", ex.Message);
            Assert.Empty(ctx.SiteProjectStages
                .Where(s => s.ProjectId == target.Id));
        }

        // ---------- 7) استيراد جدول: مزامنة حالة و0% ----------

        private static ScheduleImportRow ImportRow(
            string name, decimal progress) => new()
            {
                RowNumber = 2,
                StageName = name,
                PlannedStart = new DateTime(2027, 1, 3),
                PlannedEnd = new DateTime(2027, 2, 2),
                Weight = 10m,
                Progress = progress,
                Include = true
            };

        [Fact]
        public async Task Import_ZeroProgressOnRunningStage_RevertsWithNoticeAndSyncsProject()
        {
            using var ctx = NewContext();
            var project = SeedProject(ctx, status: "قيد التنفيذ",
                progress: 50m);
            var stage = SeedStage(ctx, project.Id, "هيكل",
                status: "قيد التنفيذ", progress: 50m);

            var result = await new SiteScheduleImportService(ctx).ApplyAsync(
                project.Id,
                new List<ScheduleImportRow> { ImportRow("هيكل", 0m) },
                new ScheduleImportOptions { ApplyProgressAndStatus = true });

            var reloadedStage = await ctx.SiteProjectStages.AsNoTracking()
                .SingleAsync(s => s.Id == stage.Id);
            Assert.Equal("لم تبدأ", reloadedStage.Status);
            Assert.Contains(result.Notices, n => n.Contains("رجعت حالة المرحلة"));
            Assert.Contains("رجعت حالة المرحلة", result.SummaryText);

            var reloadedProject = await ctx.SiteProjects.AsNoTracking()
                .SingleAsync(p => p.Id == project.Id);
            Assert.Equal(0m, reloadedProject.ProgressPercentage);
            Assert.Equal("لم تبدأ", reloadedProject.Status);
            Assert.Null(reloadedProject.CompletedAt);
        }

        [Fact]
        public async Task Import_FullProgress_CompletesProjectWithCompletedAt()
        {
            using var ctx = NewContext();
            var project = SeedProject(ctx, status: "قيد التنفيذ",
                progress: 50m);
            SeedStage(ctx, project.Id, "هيكل",
                status: "قيد التنفيذ", progress: 50m);

            await new SiteScheduleImportService(ctx).ApplyAsync(
                project.Id,
                new List<ScheduleImportRow> { ImportRow("هيكل", 100m) },
                new ScheduleImportOptions { ApplyProgressAndStatus = true });

            var reloaded = await ctx.SiteProjects.AsNoTracking()
                .SingleAsync(p => p.Id == project.Id);
            Assert.Equal(100m, reloaded.ProgressPercentage);
            Assert.Equal("مكتملة", reloaded.Status);
            Assert.NotNull(reloaded.CompletedAt);
        }

        [Fact]
        public async Task Import_DroppingFromComplete_ClearsCompletedAt()
        {
            using var ctx = NewContext();
            var project = SeedProject(ctx, status: "مكتملة",
                progress: 100m, completedAt: DateTime.UtcNow);
            SeedStage(ctx, project.Id, "هيكل",
                status: "مكتملة", progress: 100m);

            await new SiteScheduleImportService(ctx).ApplyAsync(
                project.Id,
                new List<ScheduleImportRow> { ImportRow("هيكل", 40m) },
                new ScheduleImportOptions { ApplyProgressAndStatus = true });

            var reloaded = await ctx.SiteProjects.AsNoTracking()
                .SingleAsync(p => p.Id == project.Id);
            Assert.Equal(40m, reloaded.ProgressPercentage);
            Assert.Equal("قيد التنفيذ", reloaded.Status);
            Assert.Null(reloaded.CompletedAt);
        }

        // ---------- 15) عميل العقد = عميل المشروع (خدمة) ----------

        [Fact]
        public async Task CreateProject_ContractOfAnotherClient_Refused()
        {
            using var ctx = NewContext();
            var contract = new ProfessionalSupervisionContract
            {
                ContractNumber = "SUP-X", ClientId = 2, EngineerId = 1
            };
            ctx.ProfessionalSupervisionContracts.Add(contract);
            ctx.SaveChanges();

            var ex = await Assert.ThrowsAsync<Exception>(() =>
                new SiteProjectService(ctx).CreateProjectAsync(new SiteProject
                {
                    ProjectName = "مشروع",
                    ClientId = 1,
                    SiteAddress = "عنوان",
                    ProjectTypeId = 1,
                    SupervisionContractId = contract.ID
                }));
            Assert.Contains("عميلًا آخر", ex.Message);
            Assert.Empty(ctx.SiteProjects);
        }

        // ---------- فحص مصدري للواجهات ----------

        [Fact]
        public void SaveGuards_AddStageAndDailyLog_AndCreateProjectFinally()
        {
            string addStage = Source("Views", "SiteManagement",
                "AddStageWindow.xaml.cs");
            Assert.Contains("if (_isSaving) return;", addStage);
            Assert.Contains("finally", addStage);
            Assert.Contains("_isSaving = false;", addStage);

            string daily = Source("Views", "SiteManagement",
                "AddDailyLogWindow.xaml.cs");
            Assert.Contains("if (_isSaving) return;", daily);
            Assert.Contains("finally", daily);
            Assert.Contains("_isSaving = false;", daily);

            // رجوع «المشروع غير موجود» عند التعديل يمر بالـfinally
            string create = Source("Views", "SiteManagement",
                "CreateSiteProjectWindow.xaml.cs");
            Assert.Contains("المشروع غير موجود", create);
            int finallyAt = create.LastIndexOf("finally",
                StringComparison.Ordinal);
            Assert.True(finallyAt > create.IndexOf("المشروع غير موجود",
                StringComparison.Ordinal));
            Assert.Contains("_isSaving = false;",
                create[finallyAt..]);
        }

        [Fact]
        public void DelayedFilter_VisibleChip_ManualChangeClears_TotalClearsAll()
        {
            string code = Source("Views", "SiteManagement",
                "SiteManagementContent.xaml.cs");
            string xaml = Source("Views", "SiteManagement",
                "SiteManagementContent.xaml");
            Assert.Contains("DelayedFilterChip", xaml);
            Assert.Contains("لإلغاء هذا الفلتر", xaml);
            // كل معالج يدوي يلغي المتأخرة
            Assert.True(code.Split("ClearDelayedOnly();").Length >= 6);
            // بطاقة الإجمالي تصفر الكل
            Assert.Contains("SearchTextBox.Text = string.Empty;", code);
            Assert.Contains("ProjectTypeFilterComboBox.SelectedIndex = 0;", code);
            Assert.Contains("EngineerFilterComboBox.SelectedIndex = 0;", code);
            Assert.Contains("ClientFilterComboBox.SelectedIndex = 0;", code);
            Assert.Contains("ShowArchivedCheckBox.IsChecked = false;", code);
        }

        [Fact]
        public void SiteFiltering_GenerationAndContextGate()
        {
            string code = Source("Views", "SiteManagement",
                "SiteManagementContent.xaml.cs");
            Assert.Contains("SemaphoreSlim _contextGate", code);
            Assert.Contains("Interlocked.Increment(ref _filterGeneration)", code);
            Assert.Contains("generation != Volatile.Read(ref _filterGeneration)",
                code);
            Assert.Contains("ApplyFiltersCoreAsync", code);
        }

        [Fact]
        public void AddStage_SortAndDurationEmptyByDefault_WeightClearIsError()
        {
            string xaml = Source("Views", "SiteManagement",
                "AddStageWindow.xaml");
            Assert.DoesNotContain("SortOrderTextBox\" Height=\"35\" Padding=\"10\" FontSize=\"14\" BorderBrush=\"#BDC3C7\" Text=", xaml);
            Assert.DoesNotContain("PlannedDurationTextBox\" Height=\"35\" Padding=\"10\" FontSize=\"14\" BorderBrush=\"#BDC3C7\" Text=", xaml);
            string code = Source("Views", "SiteManagement",
                "AddStageWindow.xaml.cs");
            Assert.Contains("وزن المرحلة مطلوب", code);
            Assert.DoesNotContain("decimal weight = 10m;", code);
        }

        [Fact]
        public void ExpenseDate_RequiredNotSilentToday()
        {
            string code = Source("Views", "SiteManagement",
                "SiteExpenseWindow.xaml.cs");
            Assert.Contains("تاريخ المصروف مطلوب", code);
            Assert.DoesNotContain("DatePicker.SelectedDate ?? DateTime.Today",
                code);
            Assert.DoesNotContain("DatePicker.SelectedDate = DateTime.Today",
                code);
            Assert.Contains("ExplicitlyNoFeeItem", code);
        }

        [Fact]
        public void CreateProject_TemplateWithoutSelectionBlocked_DisabledTypeKept()
        {
            string code = Source("Views", "SiteManagement",
                "CreateSiteProjectWindow.xaml.cs");
            Assert.Contains("اختر القالب الذي ستُنسخ منه المراحل", code);
            Assert.Contains("اختر المشروع السابق الذي ستُنسخ منه المراحل", code);
            Assert.Contains("t.IsActive || t.Id == existingTypeId", code);
            Assert.Contains("chosenContract.ClientId != chosenClientId", code);
        }

        [Fact]
        public void DailyLogCard_ShowsAllEnteredFields_NoApproveEditDelete()
        {
            string xaml = Source("Views", "SiteManagement",
                "SiteProjectDetailsContent.xaml");
            int start = xaml.IndexOf("يوميات الموقع", StringComparison.Ordinal);
            int end = xaml.IndexOf("الصور والمرفقات", StringComparison.Ordinal);
            string dailyTab = xaml[start..end];
            foreach (string field in new[]
            {
                "LogDate", "Stage.StageName", "WorksCompleted",
                "WorksInProgress", "LaborTeams", "Equipment",
                "Materials", "Problems", "TechnicalNotes",
                "RequiredActions"
            })
                Assert.Contains("Binding " + field, dailyTab);
            // قرار المستخدم: عرض فقط — لا اعتماد/تعديل/حذف لليومية
            Assert.DoesNotContain("اعتماد", dailyTab);
            Assert.DoesNotContain("تعديل", dailyTab);
            Assert.DoesNotContain("حذف", dailyTab);
        }
    }
}
