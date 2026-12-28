using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// كاتب 4 معمارية: خدمة حوارات موحدة (Views/Ui) ومصنع سياق
    /// IDbContextFactory، بتبنٍّ تدريجي محدود. السلوك يُفحص
    /// بتنفيذ مسجل لا يعرض نافذة، والمصدر يثبت أن النطاق
    /// المنقول لم يعد ينادي مباشرة وأن التنفيذ الإنتاجي وحده
    /// صاحب النداء المباشر ويفوض SafeConfirm للخطر.
    /// </summary>
    public class AppDialogAndDbContextFactoryTests
    {
        private sealed class RecordingDialogs : IDialogService
        {
            public List<(Window? Owner, string Message, string Title,
                MessageBoxButton Button, MessageBoxImage Image,
                MessageBoxResult Default)> Shown { get; } = new();
            public MessageBoxResult NextResult { get; set; }
                = MessageBoxResult.OK;
            public bool NextSafe { get; set; }

            public MessageBoxResult Show(
                Window? owner, string message, string title,
                MessageBoxButton button = MessageBoxButton.OK,
                MessageBoxImage image = MessageBoxImage.None,
                MessageBoxResult defaultResult = MessageBoxResult.None,
                MessageBoxOptions options = MessageBoxOptions.None)
            {
                Shown.Add((owner, message, title, button, image,
                    defaultResult));
                return NextResult;
            }

            public bool ConfirmSafe(
                Window? owner, string message, string title = "تأكيد",
                string yesText = "نعم، تنفيذ",
                string noText = "لا، إلغاء")
                => NextSafe;
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Source(params string[] parts) =>
            File.ReadAllText(Path.Combine(RepoRoot(),
                Path.Combine(parts))).Replace("\r\n", "\n");

        [Fact]
        public void Shortcuts_MapToLegacyButtonAndImageExactly()
        {
            var fake = new RecordingDialogs();
            IDialogService dialogs = fake;

            dialogs.Warning("نص", "تحذير");
            dialogs.Error("نص", "خطأ");
            dialogs.Success("نص", "نجاح");
            dialogs.Info("نص", "معلومة");

            Assert.Equal(4, fake.Shown.Count);
            Assert.All(fake.Shown, s =>
            {
                Assert.Null(s.Owner);
                Assert.Equal(MessageBoxButton.OK, s.Button);
            });
            Assert.Equal(MessageBoxImage.Warning, fake.Shown[0].Image);
            Assert.Equal(MessageBoxImage.Error, fake.Shown[1].Image);
            Assert.Equal(MessageBoxImage.Information, fake.Shown[2].Image);
            Assert.Equal(MessageBoxImage.Information, fake.Shown[3].Image);
        }

        [Fact]
        public void ConfirmYesNo_PreservesLegacyDefaultAndResult()
        {
            var fake = new RecordingDialogs
            {
                NextResult = MessageBoxResult.No
            };
            IDialogService dialogs = fake;

            Assert.False(dialogs.ConfirmYesNo("سؤال؟", "تأكيد"));
            var shown = Assert.Single(fake.Shown);
            Assert.Equal(MessageBoxButton.YesNo, shown.Button);
            Assert.Equal(MessageBoxImage.Question, shown.Image);
            Assert.Equal(MessageBoxResult.Yes, shown.Default);

            fake.NextResult = MessageBoxResult.Yes;
            Assert.True(dialogs.ConfirmYesNo(
                "سؤال؟", "تأكيد", MessageBoxResult.No));
            Assert.Equal(MessageBoxResult.No, fake.Shown[1].Default);
        }

        [Fact]
        public void AppDialogs_FacadeUsesCurrentAndRejectsNull()
        {
            var original = AppDialogs.Current;
            var fake = new RecordingDialogs();
            try
            {
                AppDialogs.Current = fake;
                AppDialogs.Warning("نص", "تنبيه");
                Assert.Single(fake.Shown);
                Assert.Throws<ArgumentNullException>(
                    () => AppDialogs.Current = null!);
            }
            finally
            {
                AppDialogs.Current = original;
            }
        }

        [Fact]
        public void ProductionDialogs_DelegateDirectCallAndSafeConfirm()
        {
            string code = Source("Views", "Ui", "AppDialogService.cs");
            string direct = "MessageBox" + ".Show";
            // فرعا المالك/بلا مالك فقط — لا نداءات مبعثرة جديدة
            Assert.Equal(2, CountOccurrences(code, direct));
            Assert.Contains("SafeConfirm.Ask(owner", code);
            Assert.Contains("interface IDialogService", code);
        }

        [Theory]
        [InlineData("Views/Workflow/CreateWorkflowWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/CreateTemplateWindow.xaml.cs")]
        [InlineData("EmployeeCommitmentWindow.xaml.cs")]
        [InlineData("Views/HelpWindow.xaml.cs")]
        [InlineData("Views/ExportAuditWindow.xaml.cs")]
        [InlineData("ClientsSummaryPageContent.xaml.cs")]
        [InlineData("DirectDepositWindow.xaml.cs")]
        [InlineData("DirectTransferWindow.xaml.cs")]
        [InlineData("DirectWithdrawalWindow.xaml.cs")]
        [InlineData("EditTransactionWindow.xaml.cs")]
        [InlineData("FirstRunSetupWindow.xaml.cs")]
        [InlineData("HomeContentControl.xaml.cs")]
        [InlineData("LoginPage.xaml.cs")]
        [InlineData("ManageClientModelsPage.xaml.cs")]
        [InlineData("ManageEngineersPage.xaml.cs")]
        [InlineData("ManageTemplatePlaceholdersPage.xaml.cs")]
        [InlineData("MaterialPricesPage.xaml.cs")]
        [InlineData("MonthlyDraftPreviewWindow.xaml.cs")]
        [InlineData("PreviewWindow.xaml.cs")]
        [InlineData("ServiceExpensesWindow.xaml.cs")]
        [InlineData("SuppliersContent.xaml.cs")]
        [InlineData("TodoPage.xaml.cs")]
        [InlineData("Views/AuditTrailWindow.xaml.cs")]
        [InlineData("Views/CashFlowForecastWindow.xaml.cs")]
        [InlineData("Views/CashFlowManualItemDialog.cs")]
        [InlineData("Views/CompaniesPage.xaml.cs")]
        [InlineData("Views/DirectMoneyWindowBase.cs")]
        [InlineData("Views/DocumentExpiriesContent.cs")]
        [InlineData("Views/MergeConflictsWindow.xaml.cs")]
        [InlineData("Views/OwnersUnion/OwnersUnionContent.xaml.cs")]
        [InlineData("Views/ReportsAdminContentBase.cs")]
        [InlineData("Views/Settings/AISettingsWindow.xaml.cs")]
        [InlineData("Views/SupplierExtractSelectionWindow.xaml.cs")]
        [InlineData("Views/SupplierQuotesContent.cs")]
        [InlineData("Views/SiteManagement/AddAttachmentWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/AddDailyLogWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/AddNoteWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/AddStageWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/AddTemplateStageWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/ChangeOrderWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/ContractorBoqWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/CreateSiteProjectWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/EditTemplateWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/ImportScheduleWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/LinkCollectionWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/PauseStageWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/SiteExpenseWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/SiteReportsContent.xaml.cs")]
        [InlineData("Views/SiteManagement/SiteTemplatesContent.xaml.cs")]
        [InlineData("Views/SiteManagement/SnagReportsWindow.cs")]
        [InlineData("Views/SiteManagement/SnagWindow.xaml.cs")]
        [InlineData("Views/Workflow/MovementRecordDialog.xaml.cs")]
        [InlineData("Views/Workflow/StageEditDialog.xaml.cs")]
        [InlineData("Views/Workflow/WorkflowDashboardContent.xaml.cs")]
        // موجة معمارية 2026-12-27: آخر حوارات UI المباشرة
        // (نقل حرفي بنفس الوسائط؛ الباقي مركزي أو Services)
        [InlineData("ManageLicenseCostsPage.xaml.cs")]
        [InlineData("LicenseContractForm.xaml.cs")]
        [InlineData("SupervisionContractForm.xaml.cs")]
        [InlineData("UserManagementPage.xaml.cs")]
        [InlineData("SettingsManager.cs")]
        [InlineData("AccountsShellHosting.cs")]
        [InlineData("ClientsSummaryPageContent.Shell.cs")]
        [InlineData("Views/PrintPreviewWindow.xaml.cs")]
        public void AdoptedScreens_NoDirectDialogCall(string relative)
        {
            string code = Source(relative.Split('/'));
            Assert.DoesNotContain("MessageBox" + ".Show", code);
            Assert.Contains("AppDialogs.", code);
        }

        [Theory]
        [InlineData("Views/Workflow/CreateWorkflowWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/CreateTemplateWindow.xaml.cs")]
        [InlineData("EmployeeCommitmentWindow.xaml.cs")]
        [InlineData("DashboardPage.xaml.cs")]
        [InlineData("DirectDepositWindow.xaml.cs")]
        [InlineData("DirectTransferWindow.xaml.cs")]
        [InlineData("DirectWithdrawalWindow.xaml.cs")]
        [InlineData("LoginPage.xaml.cs")]
        [InlineData("ServiceExpensesWindow.xaml.cs")]
        [InlineData("TodoPage.xaml.cs")]
        [InlineData("TreasuryHistoryContent.xaml.cs")]
        [InlineData("Views/CashFlowForecastWindow.xaml.cs")]
        [InlineData("Views/DocumentExpiriesContent.cs")]
        [InlineData("Views/GlobalSearchWindow.xaml.cs")]
        [InlineData("Views/OwnersUnion/OwnersUnionContent.xaml.cs")]
        [InlineData("Views/SupplierQuotesContent.cs")]
        [InlineData("Views/SiteManagement/AddAttachmentWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/AddDailyLogWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/AddNoteWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/AddStageWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/CreateSiteProjectWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/EditTemplateWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/LinkCollectionWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/SiteExpenseWindow.xaml.cs")]
        [InlineData("Views/SiteManagement/SiteManagementContent.xaml.cs")]
        [InlineData("Views/SiteManagement/SiteReportsContent.xaml.cs")]
        [InlineData("Views/SiteManagement/SiteTemplatesContent.xaml.cs")]
        [InlineData("Views/Workflow/WorkflowDashboardContent.xaml.cs")]
        [InlineData("ClientsSummaryPageContent.Shell.cs")]
        public void AdoptedScreens_CreateContextViaFactory(string relative)
        {
            string code = Source(relative.Split('/'));
            Assert.DoesNotContain("new AppDb" + "Context", code);
            Assert.Contains(
                "AppDbContextFactory.Default.CreateDbContext()", code);
        }

        [Fact]
        public async Task Factory_WithOptions_CreatesDistinctOwnedContexts()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(
                    "w4-factory-" + Guid.NewGuid().ToString("N"))
                .Options;
            IDbContextFactory<AppDbContext> factory =
                new AppDbContextFactory(options);

            using var first = factory.CreateDbContext();
            using var second = await factory.CreateDbContextAsync();

            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.NotSame(first, second);
        }

        [Fact]
        public void Factory_GuardsNullAndNullReturningCreator()
        {
            Assert.Throws<ArgumentNullException>(
                () => new AppDbContextFactory(
                    (Func<AppDbContext>)null!));
            Assert.Throws<ArgumentNullException>(
                () => new AppDbContextFactory(
                    (DbContextOptions<AppDbContext>)null!));
            var broken = new AppDbContextFactory(() => null!);
            Assert.Throws<InvalidOperationException>(
                () => broken.CreateDbContext());
            Assert.NotNull(AppDbContextFactory.Default);
        }

        [Fact]
        public void Factory_DefaultDelegatesExistingManager()
        {
            string code = Source("Services", "AppDbContextFactory.cs");
            Assert.Contains("IDbContextFactory<AppDbContext>", code);
            Assert.Contains("DbContextManager.CreateContext", code);
            // لا سياق مشترك جديد: المشترك القائم لا يُلمس هنا
            Assert.DoesNotContain("DbContextManager." + "GetSharedContext", code);
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0, index = 0;
            while ((index = text.IndexOf(
                    needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }
    }
}
