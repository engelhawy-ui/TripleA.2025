using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تحويل W3 إلى Shell: المحتوى المستضاف بلا سايدبار/رئيسية/
    /// خروج مكرر وبلا أغلفة نوافذ كلاسيكية، المحررات الحوارية
    /// تبقى نوافذ، روابط عميقة بالعميل/العقد، وباب عميل واحد
    /// في مفاتيح المسارات. فحص مصدر/بنية فقط — لا قاعدة ولا
    /// واجهة حية هنا؛ التشغيل البصري على Windows CI/تجربة حقيقية.
    /// </summary>
    public class ShellW3ClientsContractsTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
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

        [Theory]
        [InlineData("ClientsPageContent.xaml")]
        [InlineData("ClientsSummaryPageContent.xaml")]
        [InlineData("ProfessionalContractsPage.xaml")]
        public void HostedContent_IsUserControlWithoutDuplicatedChrome(
            string file)
        {
            string xaml = Source(file);
            Assert.StartsWith("<UserControl",
                xaml.TrimStart('\uFEFF', ' ', '\r', '\n'));
            Assert.DoesNotContain("SidebarControl", xaml);
            Assert.DoesNotContain("HomeButton_Click", xaml);
            Assert.DoesNotContain("ExitButton_Click", xaml);
        }

        [Theory]
        [InlineData("ManageClientModelsPage.xaml")]
        [InlineData("ManageEngineersPage.xaml")]
        [InlineData("ManageLicenseCostsPage.xaml")]
        public void ManagePages_NoSidebarHomeExit_ButBackToSettingsStays(
            string file)
        {
            string xaml = Source(file);
            Assert.DoesNotContain("SidebarControl", xaml);
            Assert.DoesNotContain("HomeButton_Click", xaml);
            Assert.DoesNotContain("ExitButton_Click", xaml);
            // رجوع الإعدادات تنقّل داخل الإعدادات لا chrome Shell
            Assert.Contains("BackToSettingsButton_Click", xaml);
        }

        [Theory]
        [InlineData("ManageClientModelsPage.xaml.cs")]
        [InlineData("ManageEngineersPage.xaml.cs")]
        [InlineData("ManageLicenseCostsPage.xaml.cs")]
        [InlineData("MaterialPricesPage.xaml.cs")]
        public void ManageAndMaterialPages_KeepManageSettingsGuard(
            string file)
        {
            // حارس الاستضافة المشترك بنفس صلاحية ManageSettings:
            // مستضافًا يستبدل المحتوى برسالة عربية ولا يغلق Shell
            Assert.Contains(
                "GuardPagePermissionOnLoad(AppPermission.ManageSettings)",
                Source(file));
        }

        [Fact]
        public void MaterialAndAutoCad_HomeUsesShellRoute()
        {
            // زر الرئيسية باقٍ كمخرج صريح لمسار Shell الرئيسي
            Assert.Contains("HomeButton_Click",
                Source("MaterialPricesPage.xaml"));
            string autocad = Source("AutoCADImportPage.xaml");
            Assert.Contains("HomeButton_Click", autocad);
            Assert.DoesNotContain("ExitButton_Click", autocad);
        }

        [Theory]
        [InlineData("ClientsPage.xaml")]
        [InlineData("ClientsPage.xaml.cs")]
        [InlineData("ClientsSummaryPage.xaml")]
        [InlineData("ClientsSummaryPage.xaml.cs")]
        [InlineData("ProfessionalContractsWindow.xaml")]
        [InlineData("ProfessionalContractsWindow.xaml.cs")]
        public void ClassicWrappers_Removed(string file)
        {
            Assert.False(File.Exists(Path.Combine(RepoRoot(), file)));
        }

        [Fact]
        public void ClientsContent_DirtyGuardIsShellLifecycle()
        {
            string shell = Source("ClientsPageContent.Shell.cs");
            Assert.Contains("IShellDirtySource", shell);
            Assert.Contains("HasUnsavedChanges", shell);
            Assert.DoesNotContain("UnsavedChangesGuard.Register", shell);
        }

        [Fact]
        public void ClientsContent_PreselectsClientWithoutHostGuardRegistration()
        {
            string code = Source("ClientsPageContent.xaml.cs");
            Assert.Contains(
                "public ClientsPageContent(int? preselectedClientId,", code);
            string shell = Source("ClientsPageContent.Shell.cs");
            Assert.Contains("ClientsListBox.SelectedItem = preselected", shell);
            // لا تسجيل على نافذة المضيف أبدًا: كان يستولي على
            // حارس إغلاق الـShell ويبقى بعد مغادرة الصفحة
            Assert.DoesNotContain("UnsavedChangesGuard.Register", code);
            Assert.DoesNotContain("UnsavedChangesGuard.Register", shell);
            Assert.DoesNotContain("AttachToHostWindow", code);
            // قائمة العملاء افتراضية التمرير للقوائم الكبيرة
            Assert.Contains("VirtualizingPanel.IsVirtualizing=\"True\"",
                Source("ClientsPageContent.xaml"));
        }

        [Fact]
        public void ClientsSummaryContent_PreselectsByClientId()
        {
            string code = Source("ClientsSummaryPageContent.xaml.cs");
            Assert.Contains(
                "public ClientsSummaryPageContent(int? preselectedClientId)",
                code);
            Assert.Contains("public int ClientId { get; set; }", code);
            Assert.Contains("ClientId = client.ID", code);
            // تنظيف السياق المشترك عند مغادرة المضيف كما عند الإغلاق
            Assert.Contains("internal void OnHostLeaving()", code);
            Assert.Contains("OnHostLeaving()",
                Source("ClientsSummaryPageContent.Shell.cs"));
        }

        [Fact]
        public void ProfessionalContracts_ClientScopeAndKeyboardCards()
        {
            string code = Source("ProfessionalContractsPage.xaml.cs");
            // مدخل رابط عميق بلا مرجع رئيسية + نطاق عميل
            Assert.Contains("int? clientScopeId", code);
            Assert.Contains("r.ClientId == _clientScopeId.Value", code);
            // المسح يلغي النطاق فلا قائمة مقيدة خفية
            Assert.Contains("_clientScopeId = null;", code);
            string xaml = Source("ProfessionalContractsPage.xaml");
            Assert.Contains("Focusable=\"True\"", xaml);
            Assert.Contains("SupervisionContractCard_KeyDown", xaml);
            Assert.Contains("LicenseContractCard_KeyDown", xaml);
            // صلاحيات قائمة لم تتغير
            Assert.Contains("AppPermission.Edit", code);
            Assert.Contains("AppPermission.Delete", code);
            Assert.Contains("AppPermission.Export", code);
        }

        [Theory]
        [InlineData("LicenseContractForm.xaml")]
        [InlineData("SupervisionContractForm.xaml")]
        [InlineData("IndicativeLicenseCostsWindow.xaml")]
        public void EditorsAndDialogs_RemainWindows(string file)
        {
            string xaml = Source(file);
            // العقدان يرثان قاعدة نافذة مشتركة (Window) فجذرهما
            // اسمها، وبقية الحوارات Window مباشرة — كلها نوافذ
            string root = file.Contains("ContractForm")
                ? "<views:ContractFormBase" : "<Window";
            Assert.StartsWith(root,
                xaml.TrimStart('\uFEFF', ' ', '\r', '\n'));
            if (file.Contains("ContractForm"))
                Assert.Contains(
                    "public abstract class ContractFormBase : Window,",
                    Source("Views", "ContractFormShared.cs"));
        }

        [Fact]
        public void RouteKeys_AreDistinctWithSingleClientsGroup()
        {
            string[] keys =
            {
                ClientsContractsRoutes.Clients,
                ClientsContractsRoutes.ClientBalances,
                ClientsContractsRoutes.Contracts,
                ClientsContractsRoutes.ManageClientModels,
                ClientsContractsRoutes.ManageEngineers,
                ClientsContractsRoutes.ManageLicenseCosts,
                ClientsContractsRoutes.MaterialPrices,
                ClientsContractsRoutes.AutoCadImport
            };
            Assert.Equal(keys.Length, keys.Distinct().Count());
            // مفاتيح سجل W1 القانونية حرفيًا، وباب عميل واحد
            Assert.Equal(
                new[]
                {
                    "clients", "client-balances", "contracts",
                    "manage-client-models", "manage-engineers",
                    "manage-license-costs", "material-prices",
                    "autocad-import"
                },
                keys);
            Assert.Single(keys, k => k == "clients");
        }

        [Fact]
        public void ClientsSummaryContent_NeverTouchesHostTitle()
        {
            // داخل Shell العنوان للـShell وحده
            string content = Source("ClientsSummaryPageContent.xaml.cs");
            Assert.DoesNotContain(".Title =", content);
        }

        [Fact]
        public void DirtySource_OnlyWhereDirtyIsReal()
        {
            // العملاء وحدهم لديهم dirty فعلي في W3 فيعلنون عقد
            // الحارس الرسمي IShellDirtySource؛ الملخص قراءة/
            // تصدير والعقود تحريرها حوارات بحارسها الخاص، فلا
            // يعلنانه زورًا. الثلاثة على عقد دورة الحياة الرسمي.
            Assert.True(typeof(IShellDirtySource)
                .IsAssignableFrom(typeof(ClientsPageContent)));
            Assert.True(typeof(IShellPageLifecycle)
                .IsAssignableFrom(typeof(ClientsPageContent)));
            Assert.True(typeof(IShellPageLifecycle)
                .IsAssignableFrom(typeof(ClientsSummaryPageContent)));
            Assert.True(typeof(IShellPageLifecycle)
                .IsAssignableFrom(typeof(ProfessionalContractsPage)));
            Assert.False(typeof(IShellDirtySource)
                .IsAssignableFrom(typeof(ClientsSummaryPageContent)));
            Assert.False(typeof(IShellDirtySource)
                .IsAssignableFrom(typeof(ProfessionalContractsPage)));
        }

        [Fact]
        public void ClientsContent_AddIntentRequiresCreatePermission()
        {
            string code = Source("ClientsPageContent.xaml.cs");
            Assert.Contains("bool startAddIntent = false", code);
            Assert.Contains("public bool TryStartAddIntent()", code);
            Assert.Contains(
                "PermissionService.CanCurrentUser(AppPermission.Create)",
                code);
        }

        [Fact]
        public void ClientsContent_ViewerAndPasswordPermissionsPreserved()
        {
            string code = Source("ClientsPageContent.xaml.cs");
            Assert.Contains("IsViewerBlocked", code);
            Assert.Contains("CanRevealUrbanPassword", code);
            Assert.Contains("UserRole.Viewer", code);
        }

        [Fact]
        public void Clients_AddIntentExecutesAfterAsyncLoad()
        {
            string shell = Source("ClientsPageContent.Shell.cs");
            // intent=add من بارامترات المسار لا قبول صامت
            Assert.Contains("ShellParameterKeys.Intent", shell);
            Assert.Contains("ShellIntents.Add", shell);
            Assert.Contains("_pendingAddIntent = true", shell);
            Assert.Contains("ApplyPendingSelectionAndIntent()", shell);
            Assert.Contains("TryStartAddIntent();", shell);
            string code = Source("ClientsPageContent.xaml.cs");
            // قبل اكتمال التحميل تُعلَّق النية ولا تضيع
            Assert.Contains("if (!_dataLoaded)", code);
            Assert.Contains(
                "PermissionService.CanCurrentUser(AppPermission.Create)",
                code);
        }

        [Fact]
        public void ClientsAndSummary_AsyncLoadNotSyncConstructor()
        {
            string clients = Source("ClientsPageContent.xaml.cs");
            int ctorStart = clients.IndexOf(
                "public ClientsPageContent(int? preselectedClientId,",
                StringComparison.Ordinal);
            int ctorEnd = clients.IndexOf(
                "public bool TryStartAddIntent()", ctorStart,
                StringComparison.Ordinal);
            string ctor = clients.Substring(ctorStart, ctorEnd - ctorStart);
            Assert.DoesNotContain("LoadAllClients()", ctor);
            Assert.DoesNotContain("LoadEngineers()", ctor);
            Assert.DoesNotContain("UpdateOldClientCodes()", ctor);
            string clientsShell = Source("ClientsPageContent.Shell.cs");
            Assert.Contains("ToListAsync(token)", clientsShell);
            Assert.Contains("EnsureDataLoadedAsync", clientsShell);
            Assert.Contains("OperationCanceledException", clientsShell);

            string summary = Source("ClientsSummaryPageContent.xaml.cs");
            Assert.DoesNotContain("LoadData();", summary);
            string summaryShell =
                Source("ClientsSummaryPageContent.Shell.cs");
            Assert.Contains("QueryAllSummariesAsync", summaryShell);
            Assert.Contains("ToListAsync(token)", summaryShell);
            // تعريفات الملخص المالية كما هي في الاستعلامين
            Assert.Contains("TransactionType.SupervisionFeeAccrual",
                summaryShell);
            Assert.Contains("Balance = totalIncome - totalExpense",
                summaryShell);
        }

        [Fact]
        public void SummaryAndContracts_ClientIdActuallyApplied()
        {
            string summaryShell =
                Source("ClientsSummaryPageContent.Shell.cs");
            Assert.Contains("ShellParameterKeys.ClientId", summaryShell);
            Assert.Contains("SelectClientRow(_pendingClientId.Value)",
                summaryShell);
            Assert.Contains("ClientsDataGrid.SelectedItem = row",
                summaryShell);
            Assert.Contains("public int? SelectedClientId", summaryShell);

            string contractsShell =
                Source("ProfessionalContractsPage.Shell.cs");
            Assert.Contains("ShellParameterKeys.ClientId", contractsShell);
            Assert.Contains("_clientScopeId = clientId", contractsShell);
            Assert.Contains("public int? ClientScopeId", contractsShell);
            Assert.Contains("ShellParameterKeys.ContractId", contractsShell);
            // منشئ النطاق القائم باقٍ لعقد المصنع
            Assert.Contains("int? clientScopeId",
                Source("ProfessionalContractsPage.xaml.cs"));
        }

        [Fact]
        public void Clients_GuardDetachAndDisposeNoLeakNoDoublePrompt()
        {
            string shell = Source("ClientsPageContent.Shell.cs");
            // تتبع على المحتوى نفسه بمعالجات مسمّاة تُفك بعينها
            Assert.Contains("AttachDirtyTracking()", shell);
            Assert.Contains("DetachDirtyTracking()", shell);
            Assert.Contains("RemoveHandler(TextBox.TextChangedEvent", shell);
            Assert.Contains("Unloaded -= ClientsContent_Unloaded", shell);
            Assert.Contains("Loaded -= ClientsContent_Loaded", shell);
            Assert.Contains("public void OnShellDispose()", shell);
            Assert.Contains("CancelLoad()", shell);
            // سؤال واحد بالحوار المركزي عند Esc مستضافًا
            Assert.Contains("ConfirmHostedLeaveAsync", shell);
            Assert.Contains("UnsavedChangesGuard.ShowChoiceDialog", shell);
            // الملخص: تنظيف السياق المشترك مرة واحدة
            string summary = Source("ClientsSummaryPageContent.xaml.cs");
            Assert.Contains("_hostLeavingDone", summary);
            Assert.Contains("OnHostLeaving()",
                Source("ClientsSummaryPageContent.Shell.cs"));
            // العقود: إلغاء التحميل عند التخلص
            Assert.Contains("_loadCts?.Cancel()",
                Source("ProfessionalContractsPage.Shell.cs"));
        }

        [Theory]
        [InlineData("LicenseContractForm")]
        [InlineData("SupervisionContractForm")]
        public void ContractEditors_HideHomeExitOnlyInsideShell(string form)
        {
            // الزرّان في قسم الملاحظات والأزرار المشترك،
            // والنموذج يوصّلهما بمعالجي القاعدة المشتركة
            string xaml = Source(form + ".xaml");
            Assert.Contains("ContractNotesButtonsSection", xaml);
            Assert.Contains("HomeRequested=\"HomeButton_Click\"", xaml);
            Assert.Contains("ExitRequested=\"ExitButton_Click\"", xaml);
            string section = Source("Views", "ContractSections",
                "ContractNotesButtonsSection.xaml");
            Assert.Contains("x:Name=\"HomeButton\"", section);
            Assert.Contains("x:Name=\"ExitButton\"", section);
            string code = Source("Views", "ContractFormShared.cs");
            Assert.Contains("HideShellChromeIfHosted", code);
            Assert.Contains("Owner is SimpleAccountingAppNew.Views.Shell.ShellWindow", code);
            Assert.Contains("HomeButton.Visibility = Visibility.Collapsed", code);
            Assert.Contains("ExitButton.Visibility = Visibility.Collapsed", code);
            // الزرّان باقيان خارج استضافة Shell
            Assert.Contains("HomeButton_Click", code);
            Assert.Contains("ExitButton_Click", code);
            // حارس الحوار نفسه لم يتغير
            Assert.Contains("UnsavedChangesGuard.Register(this, this)", code);
            Assert.Contains("RegisterUnsavedGuard();",
                Source(form + ".xaml.cs"));
        }
    }
}
