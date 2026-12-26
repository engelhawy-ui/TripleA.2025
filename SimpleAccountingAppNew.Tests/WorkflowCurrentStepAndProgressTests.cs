using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات سير العمل: خطوة حالية مشتقة بمصدر واحد (أول نشطة
    /// بترتيب مرحلة ثم خطوة، وإلا لا شيء) للوحة وتنبيه الترخيص
    /// الواقف، نسبة إنجاز من WorkflowProgressService وحده عند
    /// تغيير حالة خطوة/إلغائها/حذف مرحلة، حفظ فلتري اللوحة عبر
    /// إعادة التحميل، ونص زر تأكيد الأرشفة/الاستعادة الشرطي.
    /// كل البيانات اصطناعية مؤقتة.
    /// </summary>
    [Collection("PermissionService")]
    public class WorkflowCurrentStepAndProgressTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-workflow-" + Guid.NewGuid().ToString("N"));

        public WorkflowCurrentStepAndProgressTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.EnsureCreated();
            return context;
        }

        private sealed class Seed
        {
            public int ClientId;
            public int TypeId;
            public int TemplateId;
        }

        private static Seed SeedBase(AppDbContext context, string typeName = "ترخيص")
        {
            var client = new Client
                { ClientCode = "C-WF", OwnerName = "عميل تجريبي" };
            var type = new WorkflowType { Name = typeName };
            context.AddRange(client, type);
            context.SaveChanges();
            var template = new WorkflowTemplate
                { Name = "قالب تجريبي", WorkflowTypeId = type.Id };
            context.WorkflowTemplates.Add(template);
            context.SaveChanges();
            return new Seed
            {
                ClientId = client.ID,
                TypeId = type.Id,
                TemplateId = template.Id
            };
        }

        private static Workflow AddWorkflow(
            AppDbContext context, Seed seed, string title,
            decimal progress = 0m, DateTime? createdAt = null)
        {
            var workflow = new Workflow
            {
                ClientId = seed.ClientId,
                WorkflowTypeId = seed.TypeId,
                TemplateId = seed.TemplateId,
                Title = title,
                Status = "نشطة",
                ProgressPercentage = progress,
                CreatedAt = createdAt ?? DateTime.UtcNow
                // CurrentStepId يبقى فارغًا كما في البيانات الفعلية
            };
            context.Workflows.Add(workflow);
            context.SaveChanges();
            return workflow;
        }

        private static WorkflowStage AddStage(
            AppDbContext context, Workflow workflow, string name, int sort)
        {
            var stage = new WorkflowStage
                { WorkflowId = workflow.Id, Name = name, SortOrder = sort };
            context.WorkflowStages.Add(stage);
            context.SaveChanges();
            return stage;
        }

        private static WorkflowStep AddStep(
            AppDbContext context, Workflow workflow, WorkflowStage stage,
            string name, int sort, string status,
            DateTime? start = null, DateTime? due = null, decimal weight = 1m)
        {
            var step = new WorkflowStep
            {
                WorkflowId = workflow.Id,
                StageId = stage.Id,
                Name = name,
                SortOrder = sort,
                Status = status,
                StartDate = start,
                DueDate = due,
                Weight = weight,
                IsRequired = true
            };
            context.WorkflowSteps.Add(step);
            context.SaveChanges();
            return step;
        }

        // ─────────────── اشتقاق الخطوة الحالية ───────────────

        private static WorkflowStage Stage(
            int id, string name, int sort, params WorkflowStep[] steps) =>
            new()
            {
                Id = id,
                Name = name,
                SortOrder = sort,
                Steps = steps.ToList()
            };

        private static WorkflowStep Step(
            int id, string name, int sort, string status,
            bool cancelled = false) =>
            new()
            {
                Id = id,
                Name = name,
                SortOrder = sort,
                Status = status,
                IsCancelled = cancelled
            };

        [Theory]
        [InlineData("قيد التنفيذ")]
        [InlineData("تم التقديم")]
        [InlineData("قيد المراجعة")]
        [InlineData("مطلوب استيفاء")]
        public void DeriveCurrentStep_EachActiveStatus_IsCurrent(string status)
        {
            var stage = Stage(1, "مرحلة", 1, Step(1, "خطوة", 1, status));

            var current = WorkflowCurrentStepLogic.DeriveCurrentStep(
                new[] { stage });

            Assert.NotNull(current);
            Assert.Equal("خطوة", current!.Name);
            Assert.Equal("مرحلة", current.Stage.Name);
        }

        [Fact]
        public void DeriveCurrentStep_FirstActiveByStageThenStep()
        {
            // مرحلة ثانية خطوتها أسبق ترتيبًا داخلها، ومرحلة أولى
            // فيها مكتملة ثم نشطة: الحالية نشطة المرحلة الأولى،
            // لا آخر مكتملة ولا نشطة المرحلة اللاحقة.
            var later = Stage(2, "ثانية", 2,
                Step(21, "نشطة لاحقة", 1, "قيد التنفيذ"));
            var first = Stage(1, "أولى", 1,
                Step(12, "نشطة أولى", 2, "قيد المراجعة"),
                Step(11, "مكتملة", 1, "مكتملة"),
                Step(13, "نشطة بعدها", 3, "تم التقديم"));

            var current = WorkflowCurrentStepLogic.DeriveCurrentStep(
                new[] { later, first });

            Assert.Equal("نشطة أولى", current!.Name);
            Assert.Equal("أولى", current.Stage.Name);
        }

        [Fact]
        public void DeriveCurrentStep_NoActiveStep_IsNone()
        {
            var stage = Stage(1, "مرحلة", 1,
                Step(1, "لم تبدأ", 1, "لم تبدأ"),
                Step(2, "مكتملة", 2, "مكتملة"),
                Step(3, "متوقفة", 3, "متوقفة"),
                Step(4, "ملغاة", 4, "ملغاة", cancelled: true),
                Step(5, "متخطاة", 5, "متخطاة", cancelled: true),
                // ملغاة بعلمها ولو بقيت حالتها النصية نشطة قديمة
                Step(6, "ملغاة قديمة", 6, "قيد التنفيذ", cancelled: true));

            Assert.Null(WorkflowCurrentStepLogic.DeriveCurrentStep(
                new[] { stage }));
            Assert.Null(WorkflowCurrentStepLogic.DeriveCurrentStep(
                (IEnumerable<WorkflowStage>?)null));
            Assert.Null(WorkflowCurrentStepLogic.DeriveCurrentStep(
                Array.Empty<WorkflowStage>()));
        }

        [Fact]
        public async Task DashboardWorkflows_CurrentStepDerived_NotLastOrFirst()
        {
            using var context = NewContext("dashboard-current.db");
            var seed = SeedBase(context);

            var active = AddWorkflow(context, seed, "معاملة نشطة");
            var stage1 = AddStage(context, active, "الفحص", 1);
            AddStep(context, active, stage1, "المعاينة", 1, "قيد المراجعة");
            var stage2 = AddStage(context, active, "الإصدار", 2);
            // آخر خطوة بدأت/اكتملت زمنيًا — ليست الحالية
            AddStep(context, active, stage2, "الاستلام", 1, "مكتملة",
                start: DateTime.UtcNow);

            var idle = AddWorkflow(context, seed, "معاملة لم تبدأ خطواتها");
            var idleStage = AddStage(context, idle, "التجهيز", 1);
            AddStep(context, idle, idleStage, "الرسومات", 1, "لم تبدأ");

            var workflows = await new WorkflowService(context)
                .GetAllWorkflowsAsync();

            var shownActive = workflows.Single(w => w.Id == active.Id);
            Assert.Equal("المعاينة", shownActive.CurrentStep!.Name);
            Assert.Equal("الفحص", shownActive.CurrentStep.Stage.Name);
            // بلا خطوة نشطة: لا شيء، لا أول خطوة لم تبدأ
            Assert.Null(workflows.Single(w => w.Id == idle.Id).CurrentStep);
        }

        // ─────────────── تنبيه ترخيص واقف ───────────────

        [Fact]
        public void LicenseStalled_DerivedStep_OverdueAndCorrectionFireWithStageStep()
        {
            using var context = NewContext("license-stalled.db");
            var seed = SeedBase(context);
            var today = new DateTime(2026, 12, 20);

            // حركة حديثة (أمس): لا وقوف زمني، لكن «مطلوب استيفاء»
            var correction = AddWorkflow(context, seed, "ترخيص استيفاء",
                progress: 40m, createdAt: today.AddDays(-1));
            var cStage1 = AddStage(context, correction, "التجهيز", 1);
            AddStep(context, correction, cStage1, "الرسومات", 1, "مكتملة");
            var cStage2 = AddStage(context, correction, "المجمعة", 2);
            AddStep(context, correction, cStage2, "استيفاء الملاحظات", 1,
                "مطلوب استيفاء");
            AddStep(context, correction, cStage2, "خطوة لاحقة", 2,
                "قيد التنفيذ");

            // حركة حديثة، لكن الخطوة الحالية تجاوزت استحقاقها
            var overdue = AddWorkflow(context, seed, "ترخيص متجاوز",
                progress: 40m, createdAt: today.AddDays(-1));
            var oStage = AddStage(context, overdue, "الفحص", 1);
            AddStep(context, overdue, oStage, "المعاينة", 1, "قيد التنفيذ",
                due: today.AddDays(-3));

            // حديثة وخطوتها نشطة غير متجاوزة: لا تنبيه
            var fine = AddWorkflow(context, seed, "ترخيص سليم",
                progress: 40m, createdAt: today.AddDays(-1));
            var fStage = AddStage(context, fine, "الفحص", 1);
            AddStep(context, fine, fStage, "المعاينة", 1, "قيد التنفيذ",
                due: today.AddDays(3));

            var alerts = SmartAlertsService.Load(
                    context, today,
                    licenseValidityMonths: 12, custodyMaxAgeDays: 30)
                .Where(a => a.Kind == SmartAlertKind.LicenseStalled)
                .ToList();

            Assert.Equal(2, alerts.Count);
            var correctionAlert = alerts.Single(
                a => a.Title.Contains("استيفاء"));
            Assert.Contains("المرحلة: المجمعة", correctionAlert.Detail);
            Assert.Contains(
                "الخطوة الحالية: استيفاء الملاحظات (مطلوب استيفاء)",
                correctionAlert.Detail);
            var overdueAlert = alerts.Single(
                a => a.Title.Contains("متجاوز"));
            Assert.Contains("المرحلة: الفحص", overdueAlert.Detail);
            Assert.Contains(
                "الخطوة الحالية: المعاينة (قيد التنفيذ)",
                overdueAlert.Detail);
            Assert.Contains(
                "تجاوزت الخطوة تاريخها المستحق منذ 3 يوم",
                overdueAlert.Detail);
            Assert.DoesNotContain(alerts,
                a => a.Title.Contains("سليم"));
        }

        // ─────────────── نسبة الإنجاز: مصدر واحد ───────────────

        [Fact]
        public async Task UpdateStepStatus_ProgressFromProgressServiceOnly()
        {
            using var context = NewContext("progress-update.db");
            var seed = SeedBase(context);
            var workflow = AddWorkflow(context, seed, "معاملة نسبة");
            var stage = AddStage(context, workflow, "مرحلة", 1);
            AddStep(context, workflow, stage, "مكتملة", 1, "مكتملة");
            var step = AddStep(context, workflow, stage, "جارية", 2, "لم تبدأ");

            await new WorkflowService(context)
                .UpdateStepStatusAsync(step.Id, "قيد التنفيذ");

            // الموزونة: (1 + 0.5) / 2 = 75% — لا دهس «مكتملة/إلزامية» = 50%
            var stored = await context.Workflows.AsNoTracking()
                .SingleAsync(w => w.Id == workflow.Id);
            Assert.Equal(75m, stored.ProgressPercentage);
        }

        [Fact]
        public async Task CancelStep_UpdatesProgressAtEnd()
        {
            using var context = NewContext("progress-cancel.db");
            var seed = SeedBase(context);
            var service = new WorkflowService(context);

            // إلغاء ناعم: خطوة بدأت ثم أُلغيت، تبقى المكتملة وحدها
            var soft = AddWorkflow(context, seed, "إلغاء ناعم", progress: 75m);
            var softStage = AddStage(context, soft, "مرحلة", 1);
            AddStep(context, soft, softStage, "مكتملة", 1, "مكتملة");
            var started = AddStep(context, soft, softStage, "جارية", 2,
                "قيد التنفيذ", start: DateTime.UtcNow);
            await service.CancelStepAsync(started.Id, "سبب تجريبي");
            Assert.Equal(100m, (await context.Workflows.AsNoTracking()
                .SingleAsync(w => w.Id == soft.Id)).ProgressPercentage);

            // حذف فعلي: خطوة لم تبدأ وبلا بيانات، تبقى المكتملة وحدها
            var hard = AddWorkflow(context, seed, "حذف خطوة", progress: 50m);
            var hardStage = AddStage(context, hard, "مرحلة", 1);
            AddStep(context, hard, hardStage, "مكتملة", 1, "مكتملة");
            var untouched = AddStep(context, hard, hardStage, "لم تبدأ", 2,
                "لم تبدأ");
            await service.CancelStepAsync(untouched.Id, "سبب تجريبي");
            Assert.Equal(100m, (await context.Workflows.AsNoTracking()
                .SingleAsync(w => w.Id == hard.Id)).ProgressPercentage);
        }

        [Fact]
        public async Task DeleteStage_UpdatesProgressAtEnd()
        {
            using var context = NewContext("progress-delete-stage.db");
            var seed = SeedBase(context);
            var workflow = AddWorkflow(context, seed, "حذف مرحلة",
                progress: 50m);
            var doneStage = AddStage(context, workflow, "منتهية", 1);
            AddStep(context, workflow, doneStage, "مكتملة", 1, "مكتملة");
            var extraStage = AddStage(context, workflow, "زائدة", 2);
            AddStep(context, workflow, extraStage, "لم تبدأ", 1, "لم تبدأ");

            await new WorkflowService(context)
                .DeleteStageAsync(extraStage.Id);

            Assert.Equal(100m, (await context.Workflows.AsNoTracking()
                .SingleAsync(w => w.Id == workflow.Id)).ProgressPercentage);
        }

        // ─────────────── ربط اللوحة ───────────────

        [Fact]
        public void Dashboard_PreservesTypeAndStatusFilters_AndConditionalConfirmText()
        {
            string dashboard = File.ReadAllText(Path.Combine(RepoRoot(),
                "Views", "Workflow", "WorkflowDashboardContent.xaml.cs")).Replace("\r\n", "\n");

            // الفلتران يُحفظان قبل استبدال مصدريهما ويُستعادان
            // قبل جلب المعاملات، بلا تصفير إلى «الكل» بعد التحميل
            Assert.Contains(
                "(WorkflowTypeFilter.SelectedItem as WorkflowType)?.Id",
                dashboard);
            Assert.Contains(
                "string? selectedStatus =\n                    StatusFilter.SelectedItem as string;",
                dashboard);
            Assert.Contains("WorkflowTypeFilter.SelectedItem =", dashboard);
            Assert.Contains("StatusFilter.SelectedItem =", dashboard);
            Assert.DoesNotContain("WorkflowTypeFilter.SelectedIndex = 0;",
                dashboard);
            Assert.DoesNotContain("StatusFilter.SelectedIndex = 0;",
                dashboard);
            int restore = dashboard.IndexOf(
                "WorkflowTypeFilter.SelectedItem =", StringComparison.Ordinal);
            int load = dashboard.IndexOf(
                "await LoadWorkflowsAsync();", StringComparison.Ordinal);
            Assert.True(restore >= 0 && load > restore,
                "استعادة الفلاتر قبل جلب المعاملات حتى تُطبق التصفية بها");

            // زر تأكيد الأرشفة/الاستعادة بنص شرطي، لا «استعد» دائمًا
            Assert.Contains(
                "yesText: _showArchived ? \"نعم، استعد\" : \"نعم، أرشف\"",
                dashboard);
            Assert.DoesNotContain("yesText: \"نعم، استعد\")", dashboard);
        }

        [Fact]
        public void WorkflowService_NoPrivateProgressFormulaLeft()
        {
            string service = File.ReadAllText(Path.Combine(RepoRoot(),
                "Services", "WorkflowService.cs")).Replace("\r\n", "\n");
            string alerts = File.ReadAllText(Path.Combine(RepoRoot(),
                "Services", "SmartAlertsService.cs")).Replace("\r\n", "\n");

            // لا نسبة خاصة ولا إعادة حساب لكل المعاملات عند خطوة واحدة
            Assert.DoesNotContain("completedSteps", service);
            Assert.DoesNotContain("RecalculateAllWorkflowsProgressAsync",
                service);
            // الاشتقاق المشترك في اللوحة (عبر GetAllWorkflowsAsync)
            // وفي تنبيه الترخيص، لا CurrentStep المخزّن وحده —
            // CurrentStepName/Status المشتقتان مسموحتان
            Assert.Contains(
                "WorkflowCurrentStepLogic.DeriveCurrentStep(workflow)",
                service);
            Assert.Contains(
                "WorkflowCurrentStepLogic.DeriveCurrentStep(w)", alerts);
            Assert.DoesNotMatch(@"w\.CurrentStep(?![A-Za-z])", alerts);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }
    }
}
