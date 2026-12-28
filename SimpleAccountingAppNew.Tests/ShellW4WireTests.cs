using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Workflow;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاح تكامل W4: معاملات/نية المحتوى المستضاف، حارس مغادرة
    /// بلا تسجيل بائد على حامل Shell، بوابات صلاحية أزرار
    /// التحرير/الحذف، عقد RouteRequested بلا احتياطي كلاسيكي،
    /// ورسائل عربية بلا ex.Message خام. انعكاس/مصدر/منطق نقي
    /// فقط — لا إنشاء عناصر WPF ولا قاعدة بيانات.
    /// </summary>
    public class ShellW4WireTests
    {
        private static readonly Type[] Contents =
        {
            typeof(SiteManagementContent),
            typeof(SiteProjectDetailsContent),
            typeof(SiteTemplatesContent),
            typeof(SiteReportsContent),
            typeof(WorkflowDashboardContent),
            typeof(WorkflowDetailsContent),
            typeof(TodoPage)
        };

        [Fact]
        public void AllContent_ImplementsShellLifecycleAndDirtySource()
        {
            foreach (Type type in Contents)
            {
                Assert.True(typeof(IShellPageLifecycle)
                    .IsAssignableFrom(type), type.Name);
                Assert.True(typeof(IUnsavedChangesSource)
                    .IsAssignableFrom(type), type.Name);
                Assert.NotNull(type.GetEvent("RouteRequested"));
                var confirm = type.GetMethod("ConfirmLeaveAsync",
                    Type.EmptyTypes);
                Assert.NotNull(confirm);
                Assert.Equal(typeof(Task<bool>), confirm!.ReturnType);
            }
        }

        [Fact]
        public void ParameterizedConstructorsAndInitialize_AcceptIdsAndIntent()
        {
            // تفاصيل بمعرف وبمنشئ بلا معرف للتهيئة من المضيف
            Assert.NotNull(typeof(SiteProjectDetailsContent)
                .GetConstructor(new[] { typeof(int) }));
            Assert.NotNull(typeof(SiteProjectDetailsContent)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(SiteProjectDetailsContent)
                .GetProperty("CurrentProjectId"));
            Assert.NotNull(typeof(WorkflowDetailsContent)
                .GetConstructor(new[] { typeof(int) }));
            Assert.NotNull(typeof(WorkflowDetailsContent)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(WorkflowDetailsContent)
                .GetProperty("CurrentWorkflowId"));
            Assert.NotNull(typeof(SiteReportsContent)
                .GetProperty("SelectedProjectId"));

            // نية إضافة بمنشئ وتهيئة على أسطح القوائم/المهام
            foreach (Type type in new[]
            {
                typeof(SiteManagementContent),
                typeof(SiteTemplatesContent),
                typeof(WorkflowDashboardContent),
                typeof(TodoPage)
            })
            {
                Assert.NotNull(type.GetConstructor(
                    new[] { typeof(string) }));
                Assert.NotNull(type.GetMethod("InitializeAsync"));
            }

            // التهيئة تقرأ المعرف الصحيح من معاملات W1 نفسها
            string project = Source("Views", "SiteManagement",
                "SiteProjectDetailsContent.xaml.cs");
            Assert.Contains("ShellParameterKeys.ProjectId", project);
            Assert.Contains("InitializeProjectAsync(projectId.Value)",
                project);
            string workflow = Source("Views", "Workflow",
                "WorkflowDetailsContent.xaml.cs");
            Assert.Contains("ShellParameterKeys.WorkflowId", workflow);
            Assert.Contains(
                "InitializeWorkflowAsync(workflowId.Value)", workflow);
            string reports = Source("Views", "SiteManagement",
                "SiteReportsContent.xaml.cs");
            Assert.Contains("ShellParameterKeys.ProjectId", reports);
            string todo = Source("TodoPage.xaml.cs");
            Assert.Contains("ShellParameterKeys.Intent", todo);
            Assert.Contains("\"yyyy-MM-dd\"", todo);
        }

        [Theory]
        [InlineData("add", true, true)]
        [InlineData("add", false, false)]
        [InlineData("unknown", true, false)]
        [InlineData(null, true, false)]
        [InlineData("", true, false)]
        public void AddIntent_OnlyWithCreatePermission(
            string? intent, bool canCreate, bool expected) =>
            Assert.Equal(expected,
                W4IntentLogic.ShouldRunAddIntent(intent, canCreate));

        [Fact]
        public void AddIntent_GuardedByCreateInEveryApplicableSurface()
        {
            foreach (string[] parts in new[]
            {
                new[] { "Views", "SiteManagement",
                    "SiteManagementContent.xaml.cs" },
                new[] { "Views", "SiteManagement",
                    "SiteTemplatesContent.xaml.cs" },
                new[] { "Views", "Workflow",
                    "WorkflowDashboardContent.xaml.cs" },
                new[] { "TodoPage.xaml.cs" }
            })
            {
                string code = Source(parts);
                Assert.Contains("W4IntentLogic.ShouldRunAddIntent",
                    code);
                Assert.Contains("AppPermission.Create", code);
                Assert.Contains("RequireOrWarn", code);
            }
        }

        [Fact]
        public void Todo_NeverRegistersGuardOnShellHost()
        {
            string todo = Source("TodoPage.xaml.cs");
            // التسجيل محروس بغير الاستضافة وحده ومرة لكل حامل
            Assert.Contains("if (!IsHostedInShell)", todo);
            Assert.Contains("_guardRegisteredHost", todo);
            Assert.Contains(
                "UnsavedChangesGuard.Register(host, this)", todo);
            // المحتوى المستضاف نفسه لا يسجّل على أي نافذة
            foreach (string[] parts in ContentSources())
            {
                if (parts[0] == "TodoPage.xaml.cs")
                    continue;
                Assert.DoesNotContain(
                    "UnsavedChangesGuard.Register", Source(parts));
            }
            Assert.False(File.Exists(Path.Combine(RepoRoot(),
                "Views", "SiteManagement",
                "SiteProjectDetailsWindow.xaml.cs")));
            Assert.False(File.Exists(Path.Combine(RepoRoot(),
                "Views", "Workflow", "WorkflowDetailsWindow.xaml.cs")));
        }

        [Fact]
        public void Cleanup_OnlyOnFinalDispose_NotOnUnload()
        {
            foreach (string[] parts in ContentSources())
            {
                string code = Source(parts);
                Assert.Contains("OnShellDispose() => DisposeContent()",
                    code);
                Assert.Contains("RouteRequested = null", code);
            }
            // Unloaded يوقف مؤقتًا فقط في السطحين ذوي المؤقت
            string sites = Source("Views", "SiteManagement",
                "SiteManagementContent.xaml.cs");
            int sitesUnload = sites.LastIndexOf(
                "SiteManagementContent_Unloaded",
                StringComparison.Ordinal);
            string sitesUnloadBody = sites.Substring(
                sitesUnload, Math.Min(400, sites.Length - sitesUnload));
            Assert.DoesNotContain("DisposeContent", sitesUnloadBody);
            Assert.DoesNotContain("_context.Dispose",
                sitesUnloadBody);

            string todo = Source("TodoPage.xaml.cs");
            int todoUnload = todo.IndexOf("TodoPage_Unloaded",
                StringComparison.Ordinal);
            // آخر ظهور هو جسم المعالج نفسه
            todoUnload = todo.LastIndexOf("TodoPage_Unloaded",
                StringComparison.Ordinal);
            string todoUnloadBody = todo.Substring(
                todoUnload, Math.Min(300, todo.Length - todoUnload));
            Assert.DoesNotContain("DisposeContent", todoUnloadBody);
            Assert.Contains("_rolloverTimer?.Stop()", todoUnloadBody);
            // والاستئناف عند Loaded
            Assert.Contains("_rolloverTimer?.Start()", todo);
        }

        [Theory]
        [InlineData(UserRole.Accountant, AppPermission.Delete, false)]
        [InlineData(UserRole.Accountant, AppPermission.Edit, true)]
        [InlineData(UserRole.Accountant, AppPermission.Create, true)]
        [InlineData(UserRole.Employee, AppPermission.Delete, false)]
        [InlineData(UserRole.Viewer, AppPermission.Create, false)]
        [InlineData(UserRole.Viewer, AppPermission.Edit, false)]
        [InlineData(UserRole.Manager, AppPermission.Delete, true)]
        [InlineData(null, AppPermission.Delete, false)]
        public void PermissionGate_MatchesExistingMatrix(
            UserRole? role, AppPermission permission, bool expected) =>
            Assert.Equal(expected,
                W4PermissionGate.IsEnabledFor(role, permission));

        [Fact]
        public void WorkflowDashboard_DeleteAndEditGatedInUiAndHandler()
        {
            string code = Source("Views", "Workflow",
                "WorkflowDashboardContent.xaml.cs");
            Assert.Contains("PermissionService", code);
            Assert.Contains("GateDeleteButton_Loaded", code);
            Assert.Contains("GateEditButton_Loaded", code);
            // حارس معالج الحذف قبل التأكيد/كلمة المرور القائمة
            int guard = code.IndexOf(
                "AppPermission.Delete, HostWindow",
                StringComparison.Ordinal);
            int password = code.IndexOf(
                "Title = \"تأكيد كلمة المرور\"",
                StringComparison.Ordinal);
            Assert.True(guard >= 0 && password > guard);
            string xaml = Source("Views", "Workflow",
                "WorkflowDashboardContent.xaml");
            Assert.Contains(
                "Click=\"DeleteWorkflow_Click\" " +
                "Loaded=\"GateDeleteButton_Loaded\"", xaml);
            Assert.Contains(
                "Click=\"ArchiveWorkflow_Click\" " +
                "Loaded=\"GateEditButton_Loaded\"", xaml);
        }

        [Fact]
        public void SiteEditDeleteButtons_GatedInUiAndHandlers()
        {
            string templatesXaml = Source("Views", "SiteManagement",
                "SiteTemplatesContent.xaml");
            Assert.Contains("Loaded=\"GateEditButton_Loaded\"",
                templatesXaml);
            Assert.Contains("Loaded=\"GateDeleteButton_Loaded\"",
                templatesXaml);
            string templates = Source("Views", "SiteManagement",
                "SiteTemplatesContent.xaml.cs");
            Assert.Contains("AppPermission.Delete, HostWindow",
                templates);
            Assert.Contains("AppPermission.Edit, HostWindow",
                templates);
            Assert.Contains("AppPermission.Create, HostWindow",
                templates);

            string detailsXaml = Source("Views", "SiteManagement",
                "SiteProjectDetailsContent.xaml");
            Assert.Contains(
                "Click=\"EditButton_Click\" " +
                "Loaded=\"GateEditButton_Loaded\"", detailsXaml);
            Assert.Contains(
                "Click=\"DeleteExpenseButton_Click\" " +
                "Loaded=\"GateDeleteButton_Loaded\"", detailsXaml);
            Assert.Contains(
                "Click=\"DeleteAttachmentButton_Click\" " +
                "Loaded=\"GateDeleteButton_Loaded\"", detailsXaml);
            Assert.Contains("Loaded=\"GateCreateButton_Loaded\"",
                detailsXaml);

            string workflowXaml = Source("Views", "Workflow",
                "WorkflowDetailsContent.xaml");
            Assert.Contains(
                "Click=\"DeleteStageButton_Click\" " +
                "Loaded=\"GateDeleteButton_Loaded\"", workflowXaml);
            Assert.Contains(
                "Click=\"DeleteStepButton_Click\" " +
                "Loaded=\"GateDeleteButton_Loaded\"", workflowXaml);
        }

        [Fact]
        public void RouteRequestArgs_CarryKeyParametersAndHandled()
        {
            var project = W4RouteRequestedEventArgs.ForProject(
                W4RouteKeys.SiteProject, 42);
            Assert.Equal("site-project", project.RouteKey);
            Assert.Equal(42, project.GetInt(
                W4RouteParameterKeys.ProjectId));
            Assert.False(project.Handled);
            project.Handled = true;
            Assert.True(project.Handled);

            var workflow = W4RouteRequestedEventArgs.ForWorkflow(
                W4RouteKeys.WorkflowDetails, 7);
            Assert.Equal("workflow-details", workflow.RouteKey);
            Assert.Equal(7, workflow.GetInt(
                W4RouteParameterKeys.WorkflowId));
            Assert.Null(workflow.GetInt(
                W4RouteParameterKeys.ProjectId));
        }

        [Fact]
        public void InternalTransitions_RequestHostedRouteOnly()
        {
            string sites = Source("Views", "SiteManagement",
                "SiteManagementContent.xaml.cs");
            Assert.Contains("W4RouteKeys.SiteProject", sites);
            Assert.Contains("W4RouteKeys.SiteTemplates", sites);
            Assert.Contains("W4RouteKeys.SiteReports", sites);
            Assert.DoesNotContain("new SiteProjectDetailsWindow(", sites);
            Assert.DoesNotContain("new SiteTemplatesWindow()", sites);
            Assert.DoesNotContain("new SiteReportsWindow()", sites);

            string details = Source("Views", "SiteManagement",
                "SiteProjectDetailsContent.xaml.cs");
            Assert.Contains("W4RouteKeys.Partners", details);
            Assert.Contains("W4RouteKeys.SiteReports", details);
            Assert.DoesNotContain("new PartnersPage(", details);
            Assert.DoesNotContain("new SiteReportsWindow(", details);

            string dashboard = Source("Views", "Workflow",
                "WorkflowDashboardContent.xaml.cs");
            Assert.Contains("W4RouteKeys.WorkflowDetails", dashboard);
            Assert.DoesNotContain("new WorkflowDetailsWindow(", dashboard);

            string reports = Source("Views", "SiteManagement",
                "SiteReportsContent.xaml.cs");
            Assert.Contains("W4RouteKeys.ReportsCenter", reports);
            Assert.DoesNotContain("ReportNavigation.GoReportsCenter",
                reports);

            // الحوارات المركزة تبقى ShowDialog
            Assert.Contains("new CreateSiteProjectWindow()", sites);
            Assert.Contains("new CreateWorkflowWindow()", dashboard);
        }

        [Fact]
        public void NoRawExceptionMessageInOwnedErrorDisplays()
        {
            string[] owned = Directory.GetFiles(
                    Path.Combine(RepoRoot(), "Views", "SiteManagement"),
                    "*.cs")
                .Concat(Directory.GetFiles(
                    Path.Combine(RepoRoot(), "Views", "Workflow"),
                    "*.cs"))
                .Append(Path.Combine(RepoRoot(), "TodoPage.xaml.cs"))
                .ToArray();
            foreach (string file in owned)
            {
                string code = File.ReadAllText(file);
                Assert.DoesNotContain("MessageBox.Show($\"خطأ",
                    code);
                Assert.DoesNotContain(
                    "MessageBox.Show(this, ex.Message", code);
                Assert.DoesNotContain(
                    "MessageBox.Show(ex.Message", code);
                Assert.DoesNotContain("{ex.Message}", code);
            }
            // الاستثناءان الموثقان وحدهما: مطالبتا قرار مجال عربي
            string material = Source("Views", "SiteManagement",
                "MaterialReservationWindow.xaml.cs");
            Assert.Contains("SafeConfirm.Ask(ex.Message", material);
            string snag = Source("Views", "SiteManagement",
                "SnagWindow.xaml.cs");
            Assert.Contains("سبب الاعتماد الاستثنائي", snag);
            // لا مسار ملف خام في رسالة
            string details = Source("Views", "SiteManagement",
                "SiteProjectDetailsContent.xaml.cs");
            Assert.DoesNotContain("غير موجود على القرص:\\n{filePath}",
                details);
        }

        [Fact]
        public void ContractDoc_DocumentsRoutesParametersAndW1Work()
        {
            string doc = Source("docs",
                "shell-w4-wire-contract.md");
            foreach (string key in new[]
            {
                "site-project", "site-templates",
                "workflow-details", "site-reports", "partners",
                "reports-center", "projectId", "workflowId",
                "intent=add", "RouteRequested", "Handled",
                "ConfirmLeaveAsync", "DisposeContent"
            })
                Assert.Contains(key, doc);
        }

        private static string[][] ContentSources() => new[]
        {
            new[] { "Views", "SiteManagement",
                "SiteManagementContent.xaml.cs" },
            new[] { "Views", "SiteManagement",
                "SiteProjectDetailsContent.xaml.cs" },
            new[] { "Views", "SiteManagement",
                "SiteTemplatesContent.xaml.cs" },
            new[] { "Views", "SiteManagement",
                "SiteReportsContent.xaml.cs" },
            new[] { "Views", "Workflow",
                "WorkflowDashboardContent.xaml.cs" },
            new[] { "Views", "Workflow",
                "WorkflowDetailsContent.xaml.cs" },
            new[] { "TodoPage.xaml.cs" }
        };

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static string Source(params string[] parts) =>
            ReadPartialAware(RepoRoot(), parts);

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException(
                "لم يُعثر على جذر المشروع");
        }
    }
}
