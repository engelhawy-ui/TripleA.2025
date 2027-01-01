using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات مجموعة الصلاحيات/أمان الملفات: مصفوفة وجهات الشريط
    /// الجانبي، حجب المصروفات الشخصية عن الموظف، فحص صلاحية الحذف
    /// قبل أي أثر جانبي (ملف موقع/عكس استحقاق مصروف موقع)، القائمة
    /// البيضاء لمرفقات الموظفين، وحجب رواتب الموظفين وبنكيتهم عن
    /// الذكاء الاصطناعي لغير المدير. بيانات اصطناعية وقواعد مؤقتة
    /// فقط — لا قاعدة ولا Drive حقيقيين. نفس مجموعة
    /// PermissionService لأن الاختبارات تبدّل جلسة CurrentUser.
    /// </summary>
    [Collection("PermissionService")]
    public class SidebarAndAttachmentSecurityTests
    {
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

        private sealed class TempDb : IDisposable
        {
            public string Dir { get; } = Path.Combine(
                Path.GetTempPath(), $"sidebar-sec-{Guid.NewGuid():N}");
            public string DbPath => Path.Combine(Dir, "synthetic.db");

            public TempDb()
            {
                Directory.CreateDirectory(Dir);
                using var ctx = Create();
                ctx.Database.EnsureCreated();
            }

            public AppDbContext Create() => new(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={DbPath};Pooling=False")
                    .Options);

            public void Dispose()
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(Dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

        // ---------- 1) مصفوفة وجهات شريط Shell ----------

        [Fact]
        public void Sidebar_EveryDestinationHasCentralPermission()
        {
            // 41 وجهة ظاهرة (منها 10 خطة 4): لا وجهة بلا
            // صلاحية مركزية، ولا وجهة مجهولة تمر، وبلا دور
            // فشل مغلق
            var sidebar = ShellRouteRegistry.All
                .Where(r => r.ShowInSidebar).ToList();
            Assert.Equal(41, sidebar.Count);
            foreach (ShellRoute route in sidebar)
            {
                Assert.True(ShellRouteRegistry.CanAccess(
                    UserRole.Admin, route), route.Key);
                // المدير: الكل عدا صلاحيات المسؤول وحده
                Assert.Equal(
                    !PermissionService.IsAdminOnlyPermission(
                        route.Permission),
                    ShellRouteRegistry.CanAccess(
                        UserRole.Manager, route));
                Assert.Equal(
                    PermissionService.Can(
                        UserRole.Accountant, route.Permission)
                    && (route.AdditionalPermission == null
                        || PermissionService.Can(
                            UserRole.Accountant,
                            route.AdditionalPermission.Value)),
                    ShellRouteRegistry.CanAccess(
                        UserRole.Accountant, route));
            }
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Manager, "no-such-route"));
            Assert.False(ShellRouteRegistry.CanAccess(
                null, ShellRoutes.Home));
        }

        [Theory]
        [InlineData(ShellRoutes.ClientAccounts)]
        [InlineData(ShellRoutes.Clients)]
        [InlineData(ShellRoutes.Contracts)]
        [InlineData(ShellRoutes.Workflow)]
        [InlineData(ShellRoutes.Suppliers)]
        [InlineData(ShellRoutes.PurchaseInvoices)]
        [InlineData(ShellRoutes.SupplierPayments)]
        [InlineData(ShellRoutes.Treasury)]
        [InlineData(ShellRoutes.AiChat)]
        [InlineData(ShellRoutes.OfficeExpenses)]
        [InlineData(ShellRoutes.Sites)]
        [InlineData(ShellRoutes.AutoCadImport)]
        [InlineData(ShellRoutes.Employees)]
        [InlineData(ShellRoutes.Partners)]
        [InlineData(ShellRoutes.Backup)]
        [InlineData(ShellRoutes.Users)]
        [InlineData(ShellRoutes.Settings)]
        [InlineData(ShellRoutes.MaterialPrices)]
        public void Sidebar_ViewerSeesNoFinancialOrSensitiveRecords(
            string destination)
        {
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, destination), destination);
            Assert.Contains("المشاهد", ShellRouteRegistry.DeniedReason(
                UserRole.Viewer,
                ShellRouteRegistry.Find(destination)));
        }

        [Theory]
        [InlineData(ShellRoutes.Home)]
        [InlineData(ShellRoutes.Dashboard)]
        [InlineData(ShellRoutes.Notifications)]
        [InlineData(ShellRoutes.Todo)]
        [InlineData(ShellRoutes.GlobalSearch)]
        [InlineData(ShellRoutes.ClientBalances)]
        [InlineData(ShellRoutes.SupplierStatement)]
        [InlineData(ShellRoutes.ReportsCenter)]
        public void Sidebar_ViewerKeepsViewAndReports(string destination)
        {
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, destination), destination);
        }

        [Fact]
        public void Sidebar_EmployeeCannotOpenTreasuryOrFinancialRecords()
        {
            foreach (string destination in new[]
                     {
                         ShellRoutes.Treasury, ShellRoutes.ClientAccounts,
                         ShellRoutes.Contracts, ShellRoutes.Suppliers,
                         ShellRoutes.PurchaseInvoices,
                         ShellRoutes.SupplierPayments,
                         ShellRoutes.AiChat, ShellRoutes.Dashboard,
                         ShellRoutes.ReportsCenter, ShellRoutes.Employees,
                         ShellRoutes.Partners, ShellRoutes.Backup,
                         ShellRoutes.Users, ShellRoutes.Settings,
                         ShellRoutes.MaterialPrices
                     })
                Assert.False(ShellRouteRegistry.CanAccess(
                    UserRole.Employee, destination), destination);

            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Employee, ShellRoutes.OfficeExpenses));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Employee, ShellRoutes.Sites));
            Assert.Contains("الموظف", ShellRouteRegistry.DeniedReason(
                UserRole.Employee,
                ShellRouteRegistry.Find(ShellRoutes.Treasury)));
        }

        [Fact]
        public void Sidebar_AccountantFinancialButNotAdminOrPartners()
        {
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Treasury));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Employees));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Partners));
            Assert.Contains("الشركاء وتوزيع الأرباح",
                ShellRouteRegistry.DeniedReason(
                    UserRole.Accountant,
                    ShellRouteRegistry.Find(ShellRoutes.Partners)));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Settings));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.MaterialPrices));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Backup));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Users));
        }

        // ---------- مصروفات شخصية محجوبة عن الموظف ----------

        [Fact]
        public void PersonalExpenses_OnlyFinancialRecordsHolders()
        {
            Assert.True(OfficeAccountsContent.CanSeePersonalExpenses(UserRole.Manager));
            Assert.True(OfficeAccountsContent.CanSeePersonalExpenses(UserRole.Accountant));
            Assert.False(OfficeAccountsContent.CanSeePersonalExpenses(UserRole.Employee));
            Assert.False(OfficeAccountsContent.CanSeePersonalExpenses(UserRole.Viewer));
            Assert.False(OfficeAccountsContent.CanSeePersonalExpenses(null));

            // فلتر النوع يُفرض «مكتب» للموظف مهما اختار
            Assert.Equal("مكتب", OfficeAccountsContent.EffectiveExpenseTypeFilter(
                UserRole.Employee, "شخصي"));
            Assert.Equal("مكتب", OfficeAccountsContent.EffectiveExpenseTypeFilter(
                UserRole.Employee, "الكل"));
            Assert.Equal("شخصي", OfficeAccountsContent.EffectiveExpenseTypeFilter(
                UserRole.Accountant, "شخصي"));
            // بلا اختيار صريح الافتراضي «مكتب» حتى للمدير
            Assert.Equal("مكتب", OfficeAccountsContent.EffectiveExpenseTypeFilter(
                UserRole.Manager, null));
        }

        // ---------- 4) حذف مرفق/مصروف موقع: الصلاحية أولًا ----------

        [Fact]
        public async Task SiteAttachmentDelete_DeniedBeforeTouchingFileOrRow()
        {
            using var db = new TempDb();
            // داخل مجلد مرفقات المشروع كما يخزّن البرنامج فعلًا:
            // الحذف لا يلمس ملفًا خارج Site_{ProjectCode}
            string attachmentsBase = Path.Combine(db.Dir, "Attachments");
            string projectFolder = Path.Combine(attachmentsBase, "Site_T-1");
            Directory.CreateDirectory(projectFolder);
            string filePath = Path.Combine(projectFolder, "site-photo.jpg");
            string thumbPath = Path.Combine(projectFolder, "site-photo_thumb.jpg");
            await File.WriteAllBytesAsync(filePath, new byte[] { 1, 2, 3 });
            await File.WriteAllBytesAsync(thumbPath, new byte[] { 4, 5 });

            int attachmentId;
            using (var ctx = db.Create())
            {
                // صفا الأب أولًا: المفتاح الخارجي مفعَّل، فلا عميل/نوع
                // مشروع برقم مفترض (1) دون صف فعلي.
                var client = new Client
                {
                    ClientCode = "C-T1", OwnerName = "عميل تجريبي"
                };
                ctx.Clients.Add(client);
                var type = new SiteProjectType { TypeName = "سكني" };
                ctx.SiteProjectTypes.Add(type);
                await ctx.SaveChangesAsync();
                var project = new SiteProject
                {
                    ProjectCode = "T-1", ProjectName = "مشروع تجريبي",
                    ClientId = client.ID, SiteAddress = "عنوان",
                    ProjectTypeId = type.Id
                };
                ctx.SiteProjects.Add(project);
                await ctx.SaveChangesAsync();
                var attachment = new SiteAttachment
                {
                    ProjectId = project.Id, FileName = "site-photo.jpg",
                    FilePath = filePath, ThumbnailPath = thumbPath
                };
                ctx.SiteAttachments.Add(attachment);
                await ctx.SaveChangesAsync();
                attachmentId = attachment.Id;
            }

            foreach (var role in new[]
                     { UserRole.Accountant, UserRole.Employee, UserRole.Viewer })
            {
                using (AsUser(role))
                using (var ctx = db.Create())
                {
                    var service = new SiteAttachmentService(ctx);
                    var ex = await Assert.ThrowsAsync<PermissionDeniedException>(
                        () => service.DeleteAttachmentAsync(attachmentId));
                    Assert.Equal(AppPermission.Delete, ex.Permission);
                }
                // لا الملف ولا المصغرة ولا الصف تضرر
                Assert.True(File.Exists(filePath), role.ToString());
                Assert.True(File.Exists(thumbPath), role.ToString());
                using var check = db.Create();
                Assert.True(await check.SiteAttachments
                    .AnyAsync(a => a.Id == attachmentId));
            }

            // المدير يحذف فعليًا: الصف والملف والمصغرة
            using (AsUser(UserRole.Manager))
            using (var ctx = db.Create())
            {
                var deletion = await new SiteAttachmentService(ctx, attachmentsBase)
                    .DeleteAttachmentAsync(attachmentId);
                Assert.True(deletion.FullyDeleted);
            }
            Assert.False(File.Exists(filePath));
            Assert.False(File.Exists(thumbPath));
            using (var check = db.Create())
                Assert.False(await check.SiteAttachments
                    .AnyAsync(a => a.Id == attachmentId));
        }

        [Fact]
        public async Task SiteExpenseDelete_DeniedBeforeFeeReversal()
        {
            using var db = new TempDb();
            int expenseId;
            using (var ctx = db.Create())
            {
                var expense = new SiteProjectExpense
                {
                    Date = DateTime.Today, Description = "مصروف تجريبي",
                    Category = "خامات", Amount = 1000m
                };
                ctx.SiteProjectExpenses.Add(expense);
                await ctx.SaveChangesAsync();
                expenseId = expense.Id;
            }

            foreach (var role in new[]
                     { UserRole.Accountant, UserRole.Employee, UserRole.Viewer })
            {
                using (AsUser(role))
                using (var ctx = db.Create())
                {
                    var service = new SiteProjectExpenseService(ctx);
                    var ex = await Assert.ThrowsAsync<PermissionDeniedException>(
                        () => service.DeleteExpenseAsync(expenseId));
                    Assert.Equal(AppPermission.Delete, ex.Permission);
                }
                using var check = db.Create();
                Assert.True(await check.SiteProjectExpenses
                    .AnyAsync(e => e.Id == expenseId));
                // لا صف عكس استحقاق كُتب قبل الرفض
                Assert.Equal(0, await check.SupervisionFeeAccruals.CountAsync());
            }

            using (AsUser(UserRole.Manager))
            using (var ctx = db.Create())
            {
                await new SiteProjectExpenseService(ctx)
                    .DeleteExpenseAsync(expenseId);
            }
            using (var check = db.Create())
                Assert.False(await check.SiteProjectExpenses
                    .AnyAsync(e => e.Id == expenseId));
        }

        // ---------- 5) قائمة بيضاء لمرفقات الموظفين ----------

        [Theory]
        [InlineData("بطاقة.jpg")]
        [InlineData("شهادة.PNG")]
        [InlineData("عقد العمل.pdf")]
        [InlineData("مؤهل.docx")]
        [InlineData("كشف.xlsx")]
        [InlineData("ملاحظات.txt")]
        public void EmployeeAttachment_WhitelistAcceptsSafeDocuments(string fileName)
        {
            Assert.True(EmployeeAttachmentService.IsAllowedAttachment(fileName));
            Assert.True(EmployeeAttachmentService.IsSafeToOpen(fileName));
            var prepared = EmployeeAttachmentService.Prepare(
                fileName, new byte[] { 1, 2, 3 },
                EmployeeAttachmentType.Other);
            Assert.Equal(fileName, prepared.FileName);
        }

        [Theory]
        [InlineData("برنامج.exe")]
        [InlineData("عقد.pdf.exe")]
        [InlineData("عقد.exe.")]
        [InlineData("عقد.exe ")]
        [InlineData("تشغيل.bat")]
        [InlineData("تشغيل.cmd")]
        [InlineData("سكربت.ps1")]
        [InlineData("سكربت.js")]
        [InlineData("سكربت.vbs")]
        [InlineData("صفحة.html")]
        [InlineData("رسم.svg")]
        [InlineData("اختصار.lnk")]
        [InlineData("رابط.url")]
        [InlineData("ماكرو.docm")]
        [InlineData("ماكرو.xlsm")]
        [InlineData("أرشيف.zip")]
        [InlineData("مثبت.msi")]
        [InlineData("بدون-امتداد")]
        public void EmployeeAttachment_WhitelistRejectsExecutablesAndScripts(
            string fileName)
        {
            Assert.False(EmployeeAttachmentService.IsAllowedAttachment(fileName));
            Assert.False(EmployeeAttachmentService.IsSafeToOpen(fileName));
            var ex = Assert.Throws<EmployeeAttachmentException>(() =>
                EmployeeAttachmentService.Prepare(
                    fileName, new byte[] { 1, 2, 3 },
                    EmployeeAttachmentType.Other));
            Assert.Contains("غير مسموح", ex.Message);
        }

        [Fact]
        public void EmployeeAttachment_LegacyExecutableDownloadOnlyNeverOpen()
        {
            using var db = new TempDb();
            int employeeId, attachmentId;
            byte[] payload = { 0x4D, 0x5A, 1, 2, 3 };
            using (var ctx = db.Create())
            {
                var employee = new Employee
                {
                    Name = "موظف تجريبي", HireDate = new DateTime(2024, 1, 1)
                };
                ctx.Employees.Add(employee);
                ctx.SaveChanges();
                employeeId = employee.Id;
                var row = new EmployeeFile
                {
                    EmployeeId = employeeId,
                    AttachmentType = EmployeeAttachmentType.Other,
                    FileName = "قديم.exe",
                    Content = payload,
                    FileSizeBytes = payload.Length,
                    UploadedAt = DateTime.UtcNow
                };
                ctx.EmployeeFiles.Add(row);
                ctx.SaveChanges();
                attachmentId = row.Id;
            }

            using (AsUser(UserRole.Manager))
            using (var ctx = db.Create())
            {
                // المحتوى يُنزَّل فقط؛ قرار الفتح يرفضه دائمًا
                var content = EmployeeAttachmentService.GetContent(ctx, attachmentId);
                Assert.Equal(payload, content.Bytes);
                Assert.False(EmployeeAttachmentService.IsSafeToOpen(content.FileName));
            }

        }

        // ---------- 8) رواتب الموظفين محجوبة عن AI لغير المدير ----------

        [Theory]
        [InlineData("SELECT BaseSalary FROM Employees")]
        [InlineData("SELECT e.NetSalary AS x FROM Employees e")]
        [InlineData("SELECT AVG(BaseSalary) FROM Employees")]
        [InlineData("SELECT BankAccountNumber FROM Employees WHERE Id = 1")]
        [InlineData("SELECT Name FROM Employees ORDER BY NetSalary DESC")]
        [InlineData("SELECT BaseSalary AS \"الراتب الأساسي\" FROM Employees")]
        [InlineData("UPDATE Employees SET NetSalary = 1 WHERE Id = 1")]
        public void AiGuard_AccountantCannotReadPayroll(string sql)
        {
            foreach (var role in new UserRole?[]
                     { UserRole.Accountant, UserRole.Employee,
                       UserRole.Viewer, null })
            {
                Assert.True(AiSensitiveDataGuard.SqlReferencesSensitiveForRole(
                    sql, role, out string reason), $"{role}: {sql}");
                Assert.Contains("للمدير فقط", reason);
            }
        }

        [Theory]
        [InlineData("SELECT BaseSalary, NetSalary FROM Employees")]
        [InlineData("SELECT BankAccountNumber FROM Employees")]
        [InlineData("SELECT Name, JobTitle FROM Employees")]
        public void AiGuard_ManagerPayrollReadStillWorks(string sql)
        {
            foreach (var role in new[] { UserRole.Admin, UserRole.Manager })
                Assert.False(AiSensitiveDataGuard.SqlReferencesSensitiveForRole(
                    sql, role, out _), $"{role}: {sql}");
        }

        [Fact]
        public void AiGuard_SelectStarPayrollStrippedForAccountantKeptForManager()
        {
            DataTable Make()
            {
                var table = new DataTable();
                table.Columns.Add("Name");
                table.Columns.Add("BaseSalary");
                table.Columns.Add("NetSalary");
                table.Columns.Add("BankAccountNumber");
                table.Columns.Add("IdCardNumber");
                table.Rows.Add("موظف", "10000", "9000", "123456", "999");
                return table;
            }

            var accountant = AiSensitiveDataGuard.SanitizeTable(
                Make(), UserRole.Accountant)!;
            Assert.Single(accountant.Columns.Cast<DataColumn>());
            Assert.Equal("Name", accountant.Columns[0].ColumnName);

            var manager = AiSensitiveDataGuard.SanitizeTable(
                Make(), UserRole.Manager)!;
            // الرقم القومي محجوب حتى عن المدير، والرواتب له
            Assert.Equal(
                new[] { "Name", "BaseSalary", "NetSalary", "BankAccountNumber" },
                manager.Columns.Cast<DataColumn>()
                    .Select(c => c.ColumnName).ToArray());

            string text = AiSensitiveDataGuard.SanitizeResultText(
                "Name | NetSalary\nموظف | 9000", UserRole.Accountant);
            Assert.DoesNotContain("9000", text);
            Assert.Contains("موظف", text);
        }

        [Fact]
        public void AiGuard_CachedManagerPayrollAnswerNotServedToAccountant()
        {
            Assert.True(AiSensitiveDataGuard.SqlMayExposePayroll(
                "SELECT * FROM Employees", UserRole.Accountant));
            Assert.True(AiSensitiveDataGuard.SqlMayExposePayroll(
                "SELECT BaseSalary FROM Employees", UserRole.Accountant));
            Assert.False(AiSensitiveDataGuard.SqlMayExposePayroll(
                "SELECT * FROM Employees", UserRole.Manager));
            Assert.False(AiSensitiveDataGuard.SqlMayExposePayroll(
                "SELECT COUNT(*) FROM Clients", UserRole.Accountant));
            Assert.False(AiSensitiveDataGuard.SqlMayExposePayroll(
                null, UserRole.Accountant));
        }

        [Fact]
        public void AiGuard_PayrollColumnsRecognized()
        {
            Assert.True(AiSensitiveDataGuard.IsPayrollColumn("BaseSalary"));
            Assert.True(AiSensitiveDataGuard.IsPayrollColumn("e.NetSalary"));
            Assert.True(AiSensitiveDataGuard.IsPayrollColumn("\"BankAccountNumber\""));
            Assert.True(AiSensitiveDataGuard.IsPayrollColumn("الراتب الصافي"));
            Assert.False(AiSensitiveDataGuard.IsPayrollColumn("Name"));
            Assert.False(AiSensitiveDataGuard.IsPayrollColumn("JobTitle"));
            Assert.True(AiSensitiveDataGuard.CanSeeEmployeePayroll(UserRole.Manager));
            Assert.False(AiSensitiveDataGuard.CanSeeEmployeePayroll(UserRole.Accountant));
            Assert.False(AiSensitiveDataGuard.CanSeeEmployeePayroll(null));
        }
    }
}
