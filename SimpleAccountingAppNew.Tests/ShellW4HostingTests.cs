using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Workflow;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// موجة W4: الأسطح الرئيسية محتوى قابل للاستضافة في Shell مع
    /// wrappers كلاسيكية بنفس الأسماء والتوقيعات، والحوارات المركزة
    /// تبقى نوافذ. اختبارات انعكاس/مصدر فقط — لا إنشاء عناصر WPF
    /// ولا قاعدة بيانات (منشئات الصفحات تفتح AppDbContext).
    /// </summary>
    public class ShellW4HostingTests
    {
        [Fact]
        public void MainSurfaces_AreHostableContent_WrappersStayWindows()
        {
            Assert.True(typeof(UserControl).IsAssignableFrom(
                typeof(SiteManagementContent)));
            Assert.True(typeof(UserControl).IsAssignableFrom(
                typeof(SiteProjectDetailsContent)));
            Assert.True(typeof(UserControl).IsAssignableFrom(
                typeof(SiteTemplatesContent)));
            Assert.True(typeof(UserControl).IsAssignableFrom(
                typeof(SiteReportsContent)));
            Assert.True(typeof(UserControl).IsAssignableFrom(
                typeof(WorkflowDashboardContent)));
            Assert.True(typeof(UserControl).IsAssignableFrom(
                typeof(WorkflowDetailsContent)));
            Assert.True(typeof(Page).IsAssignableFrom(typeof(TodoPage)));

            Assert.True(typeof(Window).IsAssignableFrom(
                typeof(SiteManagementPage)));
            Assert.True(typeof(Window).IsAssignableFrom(
                typeof(SiteProjectDetailsWindow)));
            Assert.True(typeof(Window).IsAssignableFrom(
                typeof(SiteTemplatesWindow)));
            Assert.True(typeof(Window).IsAssignableFrom(
                typeof(SiteReportsWindow)));
            Assert.True(typeof(Window).IsAssignableFrom(
                typeof(WorkflowDashboard)));
            Assert.True(typeof(Window).IsAssignableFrom(
                typeof(WorkflowDetailsWindow)));
        }

        [Fact]
        public void EntryPointConstructors_PreservedOnWrappersAndContent()
        {
            Assert.NotNull(typeof(SiteManagementPage)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(SiteManagementContent)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(SiteProjectDetailsWindow)
                .GetConstructor(new[] { typeof(int) }));
            Assert.NotNull(typeof(SiteProjectDetailsContent)
                .GetConstructor(new[] { typeof(int) }));
            Assert.NotNull(typeof(SiteTemplatesWindow)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(SiteTemplatesContent)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(SiteReportsWindow)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(SiteReportsWindow)
                .GetConstructor(new[] { typeof(SiteProject) }));
            Assert.NotNull(typeof(SiteReportsWindow)
                .GetConstructor(new[] { typeof(int) }));
            Assert.NotNull(typeof(SiteReportsContent)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(SiteReportsContent)
                .GetConstructor(new[] { typeof(SiteProject) }));
            Assert.NotNull(typeof(SiteReportsContent)
                .GetConstructor(new[] { typeof(int) }));
            Assert.NotNull(typeof(WorkflowDashboard)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(WorkflowDashboardContent)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(WorkflowDetailsWindow)
                .GetConstructor(new[] { typeof(int) }));
            Assert.NotNull(typeof(WorkflowDetailsContent)
                .GetConstructor(new[] { typeof(int) }));
            Assert.NotNull(typeof(TodoPage)
                .GetConstructor(Type.EmptyTypes));
        }

        [Theory]
        [InlineData(typeof(SiteManagementContent))]
        [InlineData(typeof(SiteProjectDetailsContent))]
        [InlineData(typeof(SiteTemplatesContent))]
        [InlineData(typeof(SiteReportsContent))]
        [InlineData(typeof(WorkflowDashboardContent))]
        [InlineData(typeof(WorkflowDetailsContent))]
        [InlineData(typeof(TodoPage))]
        public void HostedContent_ExposesLifecycleSurface(Type contentType)
        {
            var setHosted = contentType.GetMethod("SetHostedInShell",
                new[] { typeof(bool) });
            Assert.NotNull(setHosted);
            Assert.Equal(typeof(void), setHosted!.ReturnType);

            var refresh = contentType.GetMethod("RefreshAsync",
                Type.EmptyTypes);
            Assert.NotNull(refresh);
            Assert.Equal(typeof(Task), refresh!.ReturnType);

            var dirty = contentType.GetProperty("HasUnsavedChanges");
            Assert.NotNull(dirty);
            Assert.Equal(typeof(bool), dirty!.PropertyType);

            Assert.NotNull(contentType.GetMethod("DisposeContent",
                Type.EmptyTypes));
            Assert.NotNull(contentType.GetProperty("IsHostedInShell"));
        }

        [Fact]
        public void ParameterizedContent_CanInitializeReusedInstance()
        {
            Assert.NotNull(typeof(SiteProjectDetailsContent)
                .GetMethod("InitializeProjectAsync",
                    new[] { typeof(int) }));
            Assert.NotNull(typeof(SiteReportsContent)
                .GetMethod("InitializeProjectAsync",
                    new[] { typeof(int?) }));
            Assert.NotNull(typeof(WorkflowDetailsContent)
                .GetMethod("InitializeWorkflowAsync",
                    new[] { typeof(int) }));
            Assert.NotNull(typeof(TodoPage)
                .GetMethod("InitializeDateAsync",
                    new[] { typeof(DateTime?) }));
            Assert.NotNull(typeof(SiteProjectDetailsContent)
                .GetEvent("CloseRequested"));
            Assert.NotNull(typeof(WorkflowDetailsContent)
                .GetEvent("CloseRequested"));
        }

        [Fact]
        public void DraftSurfaces_ImplementExistingUnsavedChangesContract()
        {
            Assert.True(typeof(IUnsavedChangesSource).IsAssignableFrom(
                typeof(SiteProjectDetailsContent)));
            Assert.True(typeof(IUnsavedChangesSource).IsAssignableFrom(
                typeof(WorkflowDetailsContent)));
            Assert.True(typeof(IUnsavedChangesSource).IsAssignableFrom(
                typeof(TodoPage)));

            // التسجيل في الحارس القائم: الغلافان والمهام عند التحميل
            Assert.Contains("UnsavedChangesGuard.Register(this, _content)",
                Source("Views", "SiteManagement",
                    "SiteProjectDetailsWindow.xaml.cs"));
            Assert.Contains("UnsavedChangesGuard.Register(this, _content)",
                Source("Views", "Workflow",
                    "WorkflowDetailsWindow.xaml.cs"));
            // المهام تسجّل على حاملها الكلاسيكي فقط، لا حامل Shell
            string todoCode = Source("TodoPage.xaml.cs");
            Assert.Contains("if (!IsHostedInShell)", todoCode);
            Assert.Contains(
                "UnsavedChangesGuard.Register(host, this)", todoCode);

            // مصادر المسودة الفعلية لا أعلام شكلية
            Assert.Contains("BeginningEdit=\"InlineEdit_BeginningEdit\"",
                Source("Views", "SiteManagement",
                    "SiteProjectDetailsContent.xaml"));
            Assert.Contains("_licenseSnapshot = CurrentLicenseSnapshot()",
                Source("Views", "Workflow",
                    "WorkflowDetailsContent.xaml.cs"));
            Assert.Contains("title != \"أضف مهمة جديدة...\"",
                Source("TodoPage.xaml.cs"));
        }

        [Fact]
        public void HostedMode_HidesDuplicatedChromeOnly()
        {
            string sites = Source("Views", "SiteManagement",
                "SiteManagementContent.xaml.cs");
            Assert.Contains("NavigationChrome.Visibility = visibility",
                sites);
            Assert.Contains("FooterChrome.Visibility = visibility",
                sites);

            string reports = Source("Views", "SiteManagement",
                "SiteReportsContent.xaml.cs");
            Assert.Contains("NavigationChrome.Visibility = hosted",
                reports);

            string dashboard = Source("Views", "Workflow",
                "WorkflowDashboardContent.xaml.cs");
            Assert.Contains("SidebarChrome.Visibility = visibility",
                dashboard);
            Assert.Contains("SidebarColumn.Width = hosted", dashboard);

            string todo = Source("TodoPage.xaml.cs");
            Assert.Contains("NavigationChrome.Visibility = hosted",
                todo);

            // الوظائف نفسها باقية في المحتوى المستضاف
            Assert.Contains("+ موقع جديد", Source("Views",
                "SiteManagement", "SiteManagementContent.xaml"));
            Assert.Contains("تصدير التقرير", Source("Views",
                "SiteManagement", "SiteReportsContent.xaml"));
            Assert.Contains("إضافة معاملة", Source("Views",
                "Workflow", "WorkflowDashboardContent.xaml"));
            Assert.Contains("حفظ بيانات الرخصة", Source("Views",
                "Workflow", "WorkflowDetailsContent.xaml"));
        }

        [Fact]
        public void Permissions_PreservedInHostedContent()
        {
            string details = Source("Views", "SiteManagement",
                "SiteProjectDetailsContent.xaml.cs");
            Assert.Contains("AppPermission.Edit", details);
            Assert.Contains("AppPermission.Export", details);
            Assert.Contains("AppPermission.Delete, HostWindow", details);
            Assert.Contains("PartnersPage.IsManager", details);
            Assert.Contains("PartnersPage.RequireManager(HostWindow)",
                details);

            string reports = Source("Views", "SiteManagement",
                "SiteReportsContent.xaml.cs");
            Assert.Contains(
                "RequireOrWarn(AppPermission.Export, HostWindow)",
                reports);

            string workflow = Source("Views", "Workflow",
                "WorkflowDetailsContent.xaml.cs");
            Assert.Contains(
                "RequireOrWarn(AppPermission.Edit, HostWindow)",
                workflow);

            string todo = Source("TodoPage.xaml.cs");
            Assert.Contains("AppPermission.Create", todo);
            Assert.Contains("AppPermission.Edit", todo);
            Assert.Contains("AppPermission.Delete", todo);
        }

        [Fact]
        public void FocusedEditors_RemainDialogWindows()
        {
            string[] dialogs =
            {
                "Views/SiteManagement/AddAttachmentWindow.xaml",
                "Views/SiteManagement/AddDailyLogWindow.xaml",
                "Views/SiteManagement/AddNoteWindow.xaml",
                "Views/SiteManagement/AddStageWindow.xaml",
                "Views/SiteManagement/ChangeOrderWindow.xaml",
                "Views/SiteManagement/CreateSiteProjectWindow.xaml",
                "Views/SiteManagement/EditTemplateWindow.xaml",
                "Views/SiteManagement/ImportScheduleWindow.xaml",
                "Views/SiteManagement/SiteExpenseWindow.xaml",
                "Views/SiteManagement/SnagWindow.xaml",
                "Views/Workflow/CreateWorkflowWindow.xaml",
                "Views/Workflow/MovementRecordDialog.xaml",
                "Views/Workflow/StageEditDialog.xaml",
            };
            foreach (string dialog in dialogs)
            {
                string xaml = Source(dialog.Split('/'));
                Assert.StartsWith("<Window", xaml.TrimStart('﻿'));
            }

            // الملف الفارغ الميت حُذف ولا مستدعي له
            Assert.False(File.Exists(Path.Combine(RepoRoot(),
                "Views", "Workflow", "StatusSelectionDialog.xaml.cs")));
        }

        [Fact]
        public void AutomationIds_PresentAndUniquePerContentSurface()
        {
            string[] surfaces =
            {
                "Views/SiteManagement/SiteManagementContent.xaml",
                "Views/SiteManagement/SiteProjectDetailsContent.xaml",
                "Views/SiteManagement/SiteTemplatesContent.xaml",
                "Views/SiteManagement/SiteReportsContent.xaml",
                "Views/Workflow/WorkflowDashboardContent.xaml",
                "Views/Workflow/WorkflowDetailsContent.xaml",
                "TodoPage.xaml",
            };
            foreach (string surface in surfaces)
            {
                string xaml = Source(surface.Split('/'));
                var ids = Regex.Matches(xaml,
                        "AutomationProperties\\.AutomationId=\"([^\"]+)\"")
                    .Select(m => m.Groups[1].Value).ToList();
                Assert.NotEmpty(ids);
                Assert.Equal(ids.Count,
                    ids.Distinct(StringComparer.Ordinal).Count());
            }
        }

        [Fact]
        public void TodoCalendar_SelectionWired_AndTimerRestartsOnLoad()
        {
            string xaml = Source("TodoPage.xaml");
            Assert.Contains(
                "SelectedDatesChanged=\"Calendar_SelectedDatesChanged\"",
                xaml);
            string code = Source("TodoPage.xaml.cs");
            Assert.Contains("_rolloverTimer?.Start();", code);
            Assert.DoesNotContain("LoadCalendarTasks", code);
            Assert.Contains("اكتب عنوان المهمة أولًا", code);
        }

        [Fact]
        public void Inventory_DocumentsEveryOwnedSurface()
        {
            string inventory = Source("docs", "shell-w4-inventory.md");
            foreach (string surface in new[]
            {
                "SiteManagementPage", "SiteProjectDetailsWindow",
                "SiteTemplatesWindow", "SiteReportsWindow",
                "WorkflowDashboard", "WorkflowDetailsWindow",
                "TodoPage", "ChangeOrderWindow", "SnagWindow",
                "CreateWorkflowWindow", "MovementRecordDialog",
            })
            {
                Assert.Contains(surface, inventory);
            }
        }

        private static string Source(params string[] parts) =>
            File.ReadAllText(Path.Combine(RepoRoot(),
                Path.Combine(parts))).Replace("\r\n", "\n");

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
