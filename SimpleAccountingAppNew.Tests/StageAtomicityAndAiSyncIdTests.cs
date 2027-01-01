using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// ذرية حفظ المراحل وهوية مزامنة كتابة AI (موجة إصلاح
    /// Shell 2026-12-26): نسخ مراحل قالب وبدء مرحلة كانا
    /// حفظات متفرقة تنكسر جزئيًا (مراحل بلا تدقيق/بنسبة
    /// مشروع قديمة)، وINSERT خام من AI بلا SyncId كان يولّد
    /// صفوفًا بهوية مزامنة فارغة مكررة. كلها على SQLite
    /// مؤقت — لا قاعدة حية ولا Drive.
    /// </summary>
    [Collection("PermissionService")]
    public class StageAtomicityAndAiSyncIdTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-stage-atomic-" + Guid.NewGuid().ToString("N"));

        public StageAtomicityAndAiSyncIdTests()
            => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { /* ملفات مؤقتة */ }
        }

        private string DbPath(string name) => Path.Combine(_dir, name);

        private AppDbContext NewContext(string name)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={DbPath(name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.EnsureCreated();
            return context;
        }

        // ---------- ذرية نسخ/تشغيل المراحل ----------

        private static (int TemplateId, int ProjectId) SeedTemplateAndProject(
            AppDbContext ctx)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر اختبار ذرية المراحل");
            var client = new Client
            {
                ClientCode = "C-ATOMIC", OwnerName = "عميل اختبار"
            };
            ctx.Clients.Add(client);
            var type = new SiteProjectType { TypeName = "سكني" };
            ctx.SiteProjectTypes.Add(type);
            ctx.SaveChanges();
            var template = new SiteWorkflowTemplate
            {
                TemplateName = "قالب ذرية",
                ProjectTypeId = type.Id
            };
            ctx.SiteWorkflowTemplates.Add(template);
            ctx.SaveChanges();
            var root = new SiteWorkflowTemplateStage
            {
                TemplateId = template.Id, StageName = "أم",
                SortOrder = 1, DefaultWeight = 10m
            };
            ctx.SiteWorkflowTemplateStages.Add(root);
            ctx.SaveChanges();
            ctx.SiteWorkflowTemplateStages.Add(new SiteWorkflowTemplateStage
            {
                TemplateId = template.Id, StageName = "ابنة",
                ParentStageId = root.Id, SortOrder = 2,
                DefaultWeight = 10m
            });
            var project = new SiteProject
            {
                ProjectCode = "PRJ-ATOMIC",
                ProjectName = "مشروع ذرية",
                ClientId = client.ID,
                SiteAddress = "عنوان",
                ProjectTypeId = type.Id,
                Status = "لم تبدأ",
                ProgressPercentage = 0m
            };
            ctx.SiteProjects.Add(project);
            ctx.SaveChanges();
            return (template.Id, project.Id);
        }

        private static void FailAuditInserts(AppDbContext ctx)
            => ctx.Database.ExecuteSqlRaw(
                "CREATE TRIGGER fail_site_audit_insert " +
                "BEFORE INSERT ON SiteAuditLogs " +
                "BEGIN SELECT RAISE(ABORT, 'audit forced failure'); END;");

        [Fact]
        public async Task CopyTemplate_AuditFailure_RollsBackAllStages()
        {
            const string name = "copy-rollback.db";
            int templateId, projectId;
            using (var ctx = NewContext(name))
            {
                (templateId, projectId) = SeedTemplateAndProject(ctx);
                FailAuditInserts(ctx);
            }

            using (var ctx = NewContext(name))
            using (PermissionService.BeginSystemSaveScope("اختبار ذرية"))
            {
                await Assert.ThrowsAnyAsync<Exception>(() =>
                    new SiteTemplateService(ctx)
                        .CopyTemplateStagesToProjectAsync(templateId, projectId));
            }

            using var verify = NewContext(name);
            Assert.Empty(verify.SiteProjectStages
                .Where(s => s.ProjectId == projectId));
            var project = await verify.SiteProjects.AsNoTracking()
                .SingleAsync(p => p.Id == projectId);
            Assert.Equal("لم تبدأ", project.Status);
            Assert.Equal(0m, project.ProgressPercentage);
        }

        [Fact]
        public async Task CopyTemplate_SortOffsetAppliedInsideCopy()
        {
            const string name = "copy-offset.db";
            using var ctx = NewContext(name);
            var (templateId, projectId) = SeedTemplateAndProject(ctx);

            List<SiteProjectStage> added;
            using (PermissionService.BeginSystemSaveScope("اختبار ذرية"))
            {
                added = await new SiteTemplateService(ctx)
                    .CopyTemplateStagesToProjectAsync(
                        templateId, projectId, sortOrderOffset: 5);
            }

            Assert.Equal(2, added.Count);
            Assert.Equal(new[] { 6, 7 },
                added.Select(s => s.SortOrder).OrderBy(x => x).ToArray());
            var child = added.Single(s => s.StageName == "ابنة");
            var root = added.Single(s => s.StageName == "أم");
            Assert.Equal(root.Id, child.ParentStageId);
            Assert.Contains(ctx.SiteAuditLogs,
                l => l.EventType == "TemplateCopied");
        }

        [Fact]
        public async Task StartStage_AuditFailure_RollsBackStageAndProject()
        {
            const string name = "start-rollback.db";
            int projectId, stageId;
            using (var ctx = NewContext(name))
            {
                using var scope = PermissionService.BeginSystemSaveScope(
                    "بذر اختبار ذرية");
                var client = new Client
                {
                    ClientCode = "C-START", OwnerName = "عميل اختبار"
                };
                ctx.Clients.Add(client);
                var type = new SiteProjectType { TypeName = "سكني" };
                ctx.SiteProjectTypes.Add(type);
                ctx.SaveChanges();
                var project = new SiteProject
                {
                    ProjectCode = "PRJ-START",
                    ProjectName = "مشروع بدء",
                    ClientId = client.ID,
                    SiteAddress = "عنوان",
                    ProjectTypeId = type.Id,
                    Status = "لم تبدأ"
                };
                ctx.SiteProjects.Add(project);
                ctx.SaveChanges();
                var stage = new SiteProjectStage
                {
                    ProjectId = project.Id,
                    StageName = "حفر",
                    Status = "لم تبدأ",
                    Weight = 10m
                };
                ctx.SiteProjectStages.Add(stage);
                ctx.SaveChanges();
                projectId = project.Id;
                stageId = stage.Id;
                FailAuditInserts(ctx);
            }

            using (var ctx = NewContext(name))
            using (PermissionService.BeginSystemSaveScope("اختبار ذرية"))
            {
                await Assert.ThrowsAnyAsync<Exception>(() =>
                    new SiteStageService(ctx).StartStageAsync(stageId));
            }

            using var verify = NewContext(name);
            var reloadedStage = await verify.SiteProjectStages
                .AsNoTracking().SingleAsync(s => s.Id == stageId);
            Assert.Equal("لم تبدأ", reloadedStage.Status);
            Assert.Null(reloadedStage.ActualStartDate);
            var reloadedProject = await verify.SiteProjects
                .AsNoTracking().SingleAsync(p => p.Id == projectId);
            Assert.Equal("لم تبدأ", reloadedProject.Status);
        }

        [Fact]
        public async Task StartStage_Success_StageProjectAndAuditTogether()
        {
            const string name = "start-ok.db";
            using var ctx = NewContext(name);
            int projectId, stageId;
            using (PermissionService.BeginSystemSaveScope("بذر"))
            {
                var client = new Client
                {
                    ClientCode = "C-START-OK", OwnerName = "عميل اختبار"
                };
                ctx.Clients.Add(client);
                var type = new SiteProjectType { TypeName = "سكني" };
                ctx.SiteProjectTypes.Add(type);
                ctx.SaveChanges();
                var project = new SiteProject
                {
                    ProjectCode = "PRJ-START-OK",
                    ProjectName = "مشروع بدء ناجح",
                    ClientId = client.ID,
                    SiteAddress = "عنوان",
                    ProjectTypeId = type.Id,
                    Status = "لم تبدأ"
                };
                ctx.SiteProjects.Add(project);
                ctx.SaveChanges();
                var stage = new SiteProjectStage
                {
                    ProjectId = project.Id,
                    StageName = "حفر",
                    Status = "لم تبدأ",
                    Weight = 10m
                };
                ctx.SiteProjectStages.Add(stage);
                ctx.SaveChanges();
                projectId = project.Id;
                stageId = stage.Id;
            }

            using (PermissionService.BeginSystemSaveScope("اختبار ذرية"))
                await new SiteStageService(ctx).StartStageAsync(stageId);

            using var verify = NewContext(name);
            Assert.Equal("قيد التنفيذ", (await verify.SiteProjectStages
                .AsNoTracking().SingleAsync(s => s.Id == stageId)).Status);
            Assert.Equal("قيد التنفيذ", (await verify.SiteProjects
                .AsNoTracking().SingleAsync(p => p.Id == projectId)).Status);
            Assert.Contains(verify.SiteAuditLogs,
                l => l.EventType == "StageStarted"
                     && l.RelatedStageId == stageId);
        }

        // ---------- هوية مزامنة كتابة AI ----------

        private string SeedSyncTable(string name = "ai-sync.db")
        {
            string path = DbPath(name);
            using var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            // نفس شكل أعمدة الترحيلات: NOT NULL بافتراضي فارغ
            command.CommandText =
                "CREATE TABLE Clients (Id INTEGER PRIMARY KEY, " +
                "Name TEXT NOT NULL, SyncId TEXT NOT NULL DEFAULT '');" +
                "CREATE TABLE SiteDailyLogs (Id INTEGER PRIMARY KEY, " +
                "Title TEXT, SyncId TEXT NULL);";
            command.ExecuteNonQuery();
            return path;
        }

        private Task<AiWriteResult> RunAiWrite(string path, string sql)
        {
            string backup = Path.Combine(_dir,
                "AiWriteBackup_" + Guid.NewGuid().ToString("N") + ".db");
            return GeminiAIService.ExecuteWriteCoreAsync(
                sql, "tester", UserRole.Admin,
                () =>
                {
                    File.WriteAllBytes(backup, new byte[] { 1, 2, 3 });
                    return Task.FromResult<string?>(backup);
                },
                () => new SqliteConnection(
                    $"Data Source={path};Pooling=False"),
                _ => { });
        }

        private static List<string?> SyncIdsOf(string path, string table)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT SyncId FROM {table} ORDER BY Id";
            var values = new List<string?>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
                values.Add(reader.IsDBNull(0) ? null : reader.GetString(0));
            return values;
        }

        [Fact]
        public async Task AiInsert_WithoutSyncId_GeneratesUniqueGuids()
        {
            string path = SeedSyncTable();
            var result = await RunAiWrite(path,
                "INSERT INTO Clients (Name) VALUES ('أ'), ('ب')");

            Assert.True(result.Success, result.Message);
            var syncIds = SyncIdsOf(path, "Clients");
            Assert.Equal(2, syncIds.Count);
            Assert.All(syncIds, id =>
                Assert.True(Guid.TryParse(id, out _), $"SyncId: {id}"));
            Assert.NotEqual(syncIds[0], syncIds[1]);
            Assert.Contains("SyncId", result.Message);
        }

        [Fact]
        public async Task AiInsert_ExplicitEmptyOrNullSyncId_IsRepaired()
        {
            // حارس البيانات الحساسة يمنع ذكر SyncId صراحة
            // في SQL المساعد أصلًا (هوية مزامنة داخلية):
            // الرفض قبل التنفيذ فلا صف يُكتب بهوية فارغة،
            // والتوليد الآمن عند غياب العمود مثبت في
            // AiInsert_WithoutSyncId_GeneratesUniqueGuids
            string path = SeedSyncTable();
            var empty = await RunAiWrite(path,
                "INSERT INTO Clients (Name, SyncId) VALUES ('أ', '')");
            var nul = await RunAiWrite(path,
                "INSERT INTO SiteDailyLogs (Title, SyncId) VALUES ('يومية', NULL)");

            Assert.False(empty.Success);
            Assert.Contains("غير مسموح", empty.Message);
            Assert.False(nul.Success);
            Assert.Contains("غير مسموح", nul.Message);
            Assert.Empty(SyncIdsOf(path, "Clients"));
            Assert.Empty(SyncIdsOf(path, "SiteDailyLogs"));
        }

        [Fact]
        public async Task AiInsert_ExplicitSyncId_PreservedAndOldEmptyUntouched()
        {
            string path = SeedSyncTable();
            using (var connection = new SqliteConnection(
                       $"Data Source={path};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "INSERT INTO Clients (Name, SyncId) VALUES ('قديم', '')";
                command.ExecuteNonQuery();
            }
            string explicitId = Guid.NewGuid().ToString();

            // حتى قيمة صالحة الشكل: ذكر SyncId صراحة
            // مرفوض بالحارس، فلا هوية مزامنة يفرضها
            // المساعد ولا فارغ سابق يُلمس
            var result = await RunAiWrite(path,
                $"INSERT INTO Clients (Name, SyncId) VALUES ('جديد', '{explicitId}')");

            Assert.False(result.Success);
            Assert.Contains("غير مسموح", result.Message);
            var syncIds = SyncIdsOf(path, "Clients");
            Assert.Equal("", Assert.Single(syncIds));
        }

        [Fact]
        public async Task AiUpdate_EmptyingSyncId_RollsBackCompletely()
        {
            string path = SeedSyncTable();
            // الإدخال بلا SyncId: النظام يولّده، والمساعد
            // لا يذكره صراحة في أي كتابة
            var insert = await RunAiWrite(path,
                "INSERT INTO Clients (Name) VALUES ('أ')");
            Assert.True(insert.Success, insert.Message);
            string? original = SyncIdsOf(path, "Clients").Single();
            Assert.True(Guid.TryParse(original, out _));

            var result = await RunAiWrite(path,
                "UPDATE Clients SET Name = 'ب', SyncId = '' WHERE Id = 1");

            Assert.False(result.Success);
            Assert.Contains("غير مسموح", result.Message);
            Assert.Equal(original, SyncIdsOf(path, "Clients").Single());
        }

        [Fact]
        public async Task AiUpdate_NotTouchingSyncId_StillWorks()
        {
            string path = SeedSyncTable();
            var insert = await RunAiWrite(path,
                "INSERT INTO Clients (Name) VALUES ('أ')");
            Assert.True(insert.Success, insert.Message);
            string? generated = SyncIdsOf(path, "Clients").Single();

            var result = await RunAiWrite(path,
                "UPDATE Clients SET Name = 'ب' WHERE Id = 1");

            Assert.True(result.Success, result.Message);
            Assert.Equal(generated, SyncIdsOf(path, "Clients").Single());
        }
    }
}
