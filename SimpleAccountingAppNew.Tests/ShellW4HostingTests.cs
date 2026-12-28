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
    /// موجة W4: الأسطح الرئيسية محتوى مستضاف في Shell بلا أغلفة
    /// كلاسيكية، والحوارات المركزة تبقى نوافذ. اختبارات انعكاس/
    /// مصدر فقط — لا إنشاء عناصر WPF
    /// ولا قاعدة بيانات (منشئات الصفحات تفتح AppDbContext).
    /// </summary>
    public class ShellW4HostingTests
    {
        [Fact]
        public void MainSurfaces_AreHostableContent_NoClassicWrappers()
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

            foreach (string file in new[]
                     {
                         "Views/SiteManagement/SiteManagementPage.xaml.cs",
                         "Views/SiteManagement/SiteProjectDetailsWindow.xaml.cs",
                         "Views/SiteManagement/SiteTemplatesWindow.xaml.cs",
                         "Views/SiteManagement/SiteReportsWindow.xaml.cs",
                         "Views/Workflow/WorkflowDashboard.xaml.cs",
                         "Views/Workflow/WorkflowDetailsWindow.xaml.cs"
                     })
                Assert.False(File.Exists(Path.Combine(
                    RepoRoot(), file.Replace('/', Path.DirectorySeparatorChar))), file);
        }

        [Fact]
        public void EntryPointConstructors_PreservedOnContent()
        {
            Assert.NotNull(typeof(SiteManagementContent)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(SiteProjectDetailsContent)
                .GetConstructor(new[] { typeof(int) }));
            Assert.NotNull(typeof(SiteTemplatesContent)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(SiteReportsContent)
                .GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(SiteReportsContent)
                .GetConstructor(new[] { typeof(SiteProject) }));
            Assert.NotNull(typeof(SiteReportsContent)
                .GetConstructor(new[] { typeof(int) }));
            Assert.NotNull(typeof(WorkflowDashboardContent)
                .GetConstructor(Type.EmptyTypes));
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

            // لا غلافان كلاسيكيان يسجلان الحارس؛ المضيف يقرأ المصدر
            Assert.False(File.Exists(Path.Combine(RepoRoot(),
                "Views", "SiteManagement",
                "SiteProjectDetailsWindow.xaml.cs")));
            Assert.False(File.Exists(Path.Combine(RepoRoot(),
                "Views", "Workflow", "WorkflowDetailsWindow.xaml.cs")));
            // المهام تسجّل على حامل غير Shell فقط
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
            Assert.Contains("NavigationChrome.Visibility = visibility",
                dashboard);
            Assert.DoesNotContain("SidebarControl", dashboard);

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
            Assert.Contains("PartnersContent.IsManager", details);
            Assert.Contains("PartnersContent.RequireManager(HostWindow)",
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
