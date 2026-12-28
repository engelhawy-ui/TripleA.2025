using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات مصفوفة صلاحيات الأدوار (قرار 2026-12-14) وحراس
    /// الخدمات المركزية. بيانات اصطناعية فقط — لا قاعدة حقيقية.
    /// المجموعة لا تتوازى مع غيرها لأن بعض الاختبارات يبدّل
    /// CurrentUser.LoggedInUser الثابت الذي تقرأه خدمة التصدير،
    /// وكل اختبار يعيد الجلسة كما كانت.
    /// </summary>
    [CollectionDefinition("PermissionService", DisableParallelization = true)]
    public sealed class PermissionServiceCollection { }

    [Collection("PermissionService")]
    public class PermissionServiceTests
    {
        private static readonly AppPermission[] All =
            Enum.GetValues<AppPermission>();

        private static readonly AppPermission[] AdminOnly =
        {
            AppPermission.Delete, AppPermission.ManageUsers,
            AppPermission.ManageSettings, AppPermission.ManageEmployees,
            AppPermission.Backup, AppPermission.Restore,
            AppPermission.ViewExportAudit
        };

        // ---------- المصفوفة كاملة ----------

        [Fact]
        public void Admin_CanDoEverything()
        {
            foreach (var permission in All)
                Assert.True(PermissionService.Can(UserRole.Admin, permission),
                    $"Admin يجب أن يملك {permission}");
            Assert.Equal(All.Length,
                PermissionService.PermissionsOf(UserRole.Admin).Count);
        }

        // فصل Admin عن Manager (2026-12-26): المدير يحتفظ بكل
        // التشغيلي والاعتمادات والنسخ والإعدادات، ويفقد فقط
        // إدارة المستخدمين والاستعادة (للمسؤول وحده).
        [Fact]
        public void Manager_CanDoEverythingExceptAdminOnly()
        {
            foreach (var permission in All)
                Assert.Equal(
                    !PermissionService.IsAdminOnlyPermission(permission),
                    PermissionService.Can(UserRole.Manager, permission));
            Assert.False(PermissionService.Can(
                UserRole.Manager, AppPermission.ManageUsers));
            Assert.False(PermissionService.Can(
                UserRole.Manager, AppPermission.Restore));
            Assert.True(PermissionService.Can(
                UserRole.Manager, AppPermission.Backup));
            Assert.True(PermissionService.Can(
                UserRole.Manager, AppPermission.ManageSettings));
            Assert.Equal(
                All.Length - PermissionService.AdminOnlyPermissions.Count,
                PermissionService.PermissionsOf(UserRole.Manager).Count);
            Assert.Contains("للمسؤول وحده",
                PermissionService.DeniedMessage(
                    UserRole.Manager, AppPermission.Restore));
        }

        [Fact]
        public void Accountant_CanViewCreateEditExportPrint_ButNotDeleteOrAdmin()
        {
            var allowed = new[]
            {
                AppPermission.View, AppPermission.ViewFinancialRecords,
                AppPermission.ViewReports, AppPermission.Create,
                AppPermission.Edit, AppPermission.Export, AppPermission.Print,
                // مرفقات الموظفين عرضًا وإضافة وتنزيلًا (v02.15.02)
                AppPermission.ViewEmployeeAttachments,
                AppPermission.ManageEmployeeAttachments
            };
            foreach (var permission in All)
                Assert.Equal(allowed.Contains(permission),
                    PermissionService.Can(UserRole.Accountant, permission));
        }

        [Fact]
        public void Employee_CanViewCreateEditOnly_NoDeleteExportPrintOrAdmin()
        {
            // افتراض موثق في PermissionService: حد تشغيلي أدنى
            var allowed = new[]
            {
                AppPermission.View, AppPermission.Create, AppPermission.Edit
            };
            foreach (var permission in All)
                Assert.Equal(allowed.Contains(permission),
                    PermissionService.Can(UserRole.Employee, permission));
        }

        [Fact]
        public void Viewer_CanOnlyView()
        {
            var allowed = new[]
            {
                AppPermission.View, AppPermission.ViewReports
            };
            foreach (var permission in All)
                Assert.Equal(allowed.Contains(permission),
                    PermissionService.Can(UserRole.Viewer, permission));
        }

        [Theory]
        [InlineData(UserRole.Accountant)]
        [InlineData(UserRole.Employee)]
        [InlineData(UserRole.Viewer)]
        public void NonAdminRoles_NeverGetAdminOnlyPermissions(UserRole role)
        {
            foreach (var permission in AdminOnly)
                Assert.False(PermissionService.Can(role, permission),
                    $"{role} لا يجب أن يملك {permission}");
        }

        [Fact]
        public void NoRole_CanDoNothing()
        {
            foreach (var permission in All)
                Assert.False(PermissionService.Can(null, permission));
        }

        [Fact]
        public void EveryRoleAndPermission_HasArabicNamesAndDeniedMessage()
        {
            foreach (var role in Enum.GetValues<UserRole>())
            {
                Assert.False(string.IsNullOrWhiteSpace(
                    PermissionService.RoleDisplayName(role)));
                foreach (var permission in All)
                {
                    Assert.False(string.IsNullOrWhiteSpace(
                        PermissionService.PermissionDisplayName(permission)));
                    var message = PermissionService.DeniedMessage(role, permission);
                    Assert.Contains(PermissionService.RoleDisplayName(role), message);
                    Assert.Contains(
                        PermissionService.PermissionDisplayName(permission), message);
                }
            }
            Assert.Contains("تسجيل الدخول",
                PermissionService.DeniedMessage(null, AppPermission.Export));
        }

        // ---------- المستخدم الحالي ----------

        private static IDisposable AsUser(UserRole? role)
        {
            var previous = CurrentUser.LoggedInUser;
            CurrentUser.LoggedInUser = role.HasValue
                ? new User { Id = 99, Username = "test", Role = role.Value }
                : null;
            return new Restore(previous);
        }

        private sealed class Restore : IDisposable
        {
            private readonly User? _previous;
            public Restore(User? previous) => _previous = previous;
            public void Dispose() => CurrentUser.LoggedInUser = _previous;
        }

        [Theory]
        [InlineData(UserRole.Admin, true, true, true)]
        [InlineData(UserRole.Manager, true, true, true)]
        [InlineData(UserRole.Accountant, true, true, false)]
        [InlineData(UserRole.Employee, true, true, false)]
        [InlineData(UserRole.Viewer, false, false, false)]
        public void CurrentUser_CreateEditDeleteInterface(
            UserRole role, bool create, bool edit, bool delete)
        {
            using var _ = AsUser(role);
            Assert.Equal(create, PermissionService.CanCreateCurrentUser());
            Assert.Equal(edit, PermissionService.CanEditCurrentUser());
            Assert.Equal(delete, PermissionService.CanDeleteCurrentUser());
        }

        [Fact]
        public void RequireCurrentUser_ThrowsArabicPermissionDenied()
        {
            using var _ = AsUser(UserRole.Viewer);
            var ex = Assert.Throws<PermissionDeniedException>(
                () => PermissionService.RequireCurrentUser(AppPermission.Delete));
            Assert.Equal(AppPermission.Delete, ex.Permission);
            Assert.Contains("الحذف", ex.Message);
            // مسموح لا يرمي
            PermissionService.RequireCurrentUser(AppPermission.View);
        }

        [Fact]
        public void ServiceLayerDenial_OnlyForLoggedInUserWithoutPermission()
        {
            using (AsUser(null))
                Assert.False(PermissionService.IsDeniedForLoggedInUser(
                    AppPermission.Export));
            using (AsUser(UserRole.Viewer))
                Assert.True(PermissionService.IsDeniedForLoggedInUser(
                    AppPermission.Export));
            using (AsUser(UserRole.Accountant))
                Assert.False(PermissionService.IsDeniedForLoggedInUser(
                    AppPermission.Export));
        }

        // ---------- حراس الخدمات فعليًا ----------

        private sealed class CollectingSink : IExportAuditSink
        {
            public List<ExportAuditEntry> Entries { get; } = new();
            public void Record(ExportAuditEntry entry) => Entries.Add(entry);
        }

        // مستند صالح بنيويًا (قسم واحد على الأقل): بلا أقسام يرفضه
        // ReportDocument.Validate فيفشل تصدير المحاسب لسبب لا علاقة
        // له بالصلاحية، وهو ما كان يخفي نتيجة فحص الصلاحية نفسه.
        private static ReportDocument SampleDocument() => new()
        {
            Header = new ReportHeader
            {
                ReportType = "تقرير تجريبي",
                Title = "تقرير تجريبي",
                IssuedAt = new DateTime(2026, 12, 14),
                UserName = "test"
            },
            Sections = new List<ReportSection>
            {
                new TextSection
                {
                    Title = "قسم تجريبي",
                    Paragraphs = new List<string> { "محتوى تجريبي" }
                }
            }
        };

        [Theory]
        [InlineData(UserRole.Viewer)]
        [InlineData(UserRole.Employee)]
        public async Task ExportService_RefusesLoggedInRoleWithoutExport(
            UserRole role)
        {
            using var _ = AsUser(role);
            var sink = new CollectingSink();
            var service = new ExportService(auditSink: sink);
            var target = Path.Combine(Path.GetTempPath(),
                $"perm-test-{Guid.NewGuid():N}.xlsx");

            var result = await service.GenerateAsync(
                SampleDocument(), ExportFormat.Excel, target);

            Assert.False(result.Success);
            Assert.Contains("التصدير", result.ErrorMessage);
            Assert.False(File.Exists(target));
            Assert.Single(sink.Entries);
            Assert.Equal(ExportAuditOutcome.Failure, sink.Entries[0].Outcome);
        }

        [Fact]
        public async Task ExportService_PrintContextNeedsPrintPermission()
        {
            using var _ = AsUser(UserRole.Employee);
            var service = new ExportService(auditSink: new CollectingSink());
            var target = Path.Combine(Path.GetTempPath(),
                $"perm-test-{Guid.NewGuid():N}.pdf");
            var printContext = new ExportAuditContext(
                ExportAuditAction.Print, "تقرير تجريبي", "تقرير تجريبي");

            var result = await service.GenerateAsync(
                SampleDocument(), ExportFormat.Pdf, target,
                auditContext: printContext);

            Assert.False(result.Success);
            Assert.Contains("الطباعة", result.ErrorMessage);
            Assert.False(File.Exists(target));
        }

        [Fact]
        public async Task ExportService_AllowsAccountant()
        {
            using var _ = AsUser(UserRole.Accountant);
            var service = new ExportService(auditSink: new CollectingSink());
            var target = Path.Combine(Path.GetTempPath(),
                $"perm-test-{Guid.NewGuid():N}.csv");
            try
            {
                var result = await service.GenerateAsync(
                    SampleDocument(), ExportFormat.Csv, target);
                Assert.True(result.Success, result.ErrorMessage);
                Assert.True(File.Exists(result.FilePath));
            }
            finally
            {
                if (File.Exists(target)) File.Delete(target);
            }
        }

        [Theory]
        [InlineData(UserRole.Viewer)]
        [InlineData(UserRole.Employee)]
        public void ShellPrint_RefusesLoggedInRoleWithoutPrint(UserRole role)
        {
            using var _ = AsUser(role);
            var ex = Assert.Throws<PermissionDeniedException>(() =>
                ShellPrintService.PrintFile(
                    Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid():N}.pdf"), 1));
            Assert.Equal(AppPermission.Print, ex.Permission);
        }

        [Theory]
        [InlineData(UserRole.Viewer)]
        [InlineData(UserRole.Accountant)]
        [InlineData(UserRole.Employee)]
        public async Task BackupService_RefusesNonAdminBackupAndRestore(
            UserRole role)
        {
            using var _ = AsUser(role);
            var dir = Path.Combine(Path.GetTempPath(),
                $"perm-backup-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                var service = new BackupService(null, dir,
                    Path.Combine(dir, "live.db"));
                Assert.False(await service.CreateDirectBackupAsync(
                    Path.Combine(dir, "out.db")));
                Assert.False(await service.CreateBackupAsync());
                await Assert.ThrowsAsync<PermissionDeniedException>(
                    () => service.RestoreBackupAsync(
                        Path.Combine(dir, "whatever.db")));
                await Assert.ThrowsAsync<PermissionDeniedException>(
                    () => service.CreateFullBackupAsync(
                        Path.Combine(dir, "full.zip")));
                await Assert.ThrowsAsync<PermissionDeniedException>(
                    () => service.RestoreFullBackupAsync(
                        Path.Combine(dir, "full.zip")));
                Assert.Throws<PermissionDeniedException>(
                    () => service.SetBackupPath(dir));
            }
            finally
            {
                // تنظيف آمن: قفل ملف مؤقت لا يُفشل الاختبار
                try { Directory.Delete(dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }
        // ---------- حارس الحفظ المركزي في AppDbContext ----------

        private static AppDbContext SyntheticContext(string dir)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(dir, "synthetic.db")};Pooling=False")
                .Options;
            var ctx = new AppDbContext(options);
            ctx.Database.EnsureCreated();
            return ctx;
        }

        [Fact]
        public void SaveGuard_ViewerCannotAddOrEdit_AccountantCannotDelete()
        {
            var dir = Path.Combine(Path.GetTempPath(),
                $"perm-guard-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                int clientId;
                using (AsUser(null))
                using (var ctx = SyntheticContext(dir))
                {
                    var client = new Client
                    {
                        ClientCode = "C-99", OwnerName = "عميل تجريبي"
                    };
                    ctx.Clients.Add(client);
                    ctx.SaveChanges();
                    clientId = client.ID;
                }

                using (AsUser(UserRole.Viewer))
                using (var ctx = SyntheticContext(dir))
                {
                    ctx.Clients.Add(new Client
                    {
                        ClientCode = "C-100", OwnerName = "عميل آخر"
                    });
                    var ex = Assert.Throws<PermissionDeniedException>(
                        () => ctx.SaveChanges());
                    Assert.Equal(AppPermission.Edit, ex.Permission);
                }

                using (AsUser(UserRole.Accountant))
                using (var ctx = SyntheticContext(dir))
                {
                    var client = ctx.Clients.Find(clientId)!;
                    client.OwnerName = "اسم معدّل";
                    ctx.SaveChanges(); // التعديل مسموح للمحاسب
                    ctx.Clients.Remove(client);
                    var ex = Assert.Throws<PermissionDeniedException>(
                        () => ctx.SaveChanges());
                    Assert.Equal(AppPermission.Delete, ex.Permission);
                }

                using (AsUser(UserRole.Admin))
                using (var ctx = SyntheticContext(dir))
                {
                    var client = ctx.Clients.Find(clientId)!;
                    ctx.Clients.Remove(client);
                    ctx.SaveChanges(); // الحذف للمدير
                    Assert.Empty(ctx.Clients.ToList());
                }
            }
            finally
            {
                // تنظيف آمن: قفل ملف مؤقت لا يُفشل الاختبار
                try { Directory.Delete(dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

        [Fact]
        public void SaveGuard_SystemScopeBypassesForInternalWork()
        {
            var dir = Path.Combine(Path.GetTempPath(),
                $"perm-guard-sys-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                using (AsUser(UserRole.Viewer))
                using (PermissionService.BeginSystemSaveScope())
                using (var ctx = SyntheticContext(dir))
                {
                    ctx.Notifications.Add(new Notification
                    {
                        Title = "تنبيه تلقائي", Message = "تجريبي"
                    });
                    ctx.SaveChanges();
                    Assert.Single(ctx.Notifications.ToList());
                }
            }
            finally
            {
                // تنظيف آمن: قفل ملف مؤقت لا يُفشل الاختبار
                try { Directory.Delete(dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

    }
}