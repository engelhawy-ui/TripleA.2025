using System;
using System.IO;
using System.Linq;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تحويل W3 إلى Shell (موجة أولى): المحتوى المستضاف بلا
    /// سايدبار/رئيسية/خروج مكرر، wrappers توافق رقيقة بنفس أسماء
    /// النوافذ القديمة، المحررات الحوارية تبقى نوافذ، روابط عميقة
    /// بالعميل/العقد، وباب عميل واحد في مفاتيح المسارات. فحص
    /// مصدر/بنية فقط — لا قاعدة ولا واجهة حية هنا؛ التشغيل
    /// البصري على Windows CI/تجربة حقيقية.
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

        private static string Source(params string[] parts) =>
            File.ReadAllText(Path.Combine(
                new[] { RepoRoot() }.Concat(parts).ToArray()));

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
        public void MaterialAndAutoCad_HomeStaysUntilW1HostContract()
        {
            // النافذة الحاملة الحالية بلا سايدبار؛ زر الرئيسية هو
            // المخرج الوحيد حتى عقد استضافة W1 — لا حبس للمستخدم
            Assert.Contains("HomeButton_Click",
                Source("MaterialPricesPage.xaml"));
            string autocad = Source("AutoCADImportPage.xaml");
            Assert.Contains("HomeButton_Click", autocad);
            Assert.DoesNotContain("ExitButton_Click", autocad);
        }

        [Theory]
        [InlineData("ClientsPage.xaml", "ClientsPageContent")]
        [InlineData("ClientsSummaryPage.xaml", "ClientsSummaryPageContent")]
        [InlineData("ProfessionalContractsWindow.xaml",
            "ProfessionalContractsPage")]
        public void LegacyWrappers_AreWindowsHostingContentWithSidebar(
            string file, string contentType)
        {
            string xaml = Source(file);
            Assert.StartsWith("<Window",
                xaml.TrimStart('\uFEFF', ' ', '\r', '\n'));
            // السايدبار في الـwrapper القديم فقط، لا في المحتوى
            Assert.Contains("SidebarControl", xaml);
            if (file != "ProfessionalContractsWindow.xaml")
                Assert.Contains("Content=\"الرئيسية\"", xaml);
            string code = Source(file + ".cs");
            Assert.Contains(contentType, code);
        }

        [Fact]
        public void ClientsWrapper_ForwardsUnsavedGuardAndShortcuts()
        {
            string code = Source("ClientsPage.xaml.cs");
            Assert.Contains("IUnsavedChangesSource", code);
            Assert.Contains("IKeyboardShortcutHost", code);
            Assert.Contains("UnsavedChangesGuard.Register(this, this)", code);
            Assert.Contains("_content.HasUnsavedChanges", code);
        }

        [Fact]
        public void ClientsContent_PreselectsClientAndRegistersGuardOnHost()
        {
            string code = Source("ClientsPageContent.xaml.cs");
            Assert.Contains(
                "public ClientsPageContent(int? preselectedClientId,", code);
            Assert.Contains("ClientsListBox.SelectedItem = preselected", code);
            // الحارس على نافذة الاستضافة عند Loaded لا في المنشئ
            Assert.Contains("Loaded += (_, _) => AttachToHostWindow()", code);
            Assert.Contains("DirtyTracking.Attach(host, _dirty)", code);
            Assert.Contains(
                "UnsavedChangesGuard.Register(host, this)", code);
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
                Source("ClientsSummaryPage.xaml.cs"));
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
            Assert.StartsWith("<Window",
                xaml.TrimStart('\uFEFF', ' ', '\r', '\n'));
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
            // داخل Shell العنوان للـShell؛ اسم الشركة في عنوان
            // نافذة التوافق القديمة ملك الـwrapper وحده
            string content = Source("ClientsSummaryPageContent.xaml.cs");
            Assert.DoesNotContain(".Title =", content);
            string wrapper = Source("ClientsSummaryPage.xaml.cs");
            Assert.Contains(
                "Title = $\"ملخص العملاء - {SettingsManager.CurrentSettings.CompanyName}\"",
                wrapper);
        }

        [Fact]
        public void DirtySource_OnlyWhereDirtyIsReal()
        {
            // العملاء وحدهم لديهم dirty فعلي في W3 فيعلنون واجهة
            // الحارس القائمة؛ الملخص قراءة/تصدير والعقود تحريرها
            // حوارات بحارسها الخاص. بعد دمج W1 تُقلب الواجهة إلى
            // IShellDirtySource — لا نسخ لعقد W1 على هذا الفرع
            // حتى يبقى مستقلًا أخضر قبل الدمج.
            string clients = Source("ClientsPageContent.xaml.cs");
            Assert.Contains("IUnsavedChangesSource", clients);
            Assert.DoesNotContain(
                "using SimpleAccountingAppNew.Services.Navigation",
                clients);
            Assert.DoesNotContain("IUnsavedChangesSource",
                Source("ClientsSummaryPageContent.xaml.cs"));
            Assert.DoesNotContain("IUnsavedChangesSource",
                Source("ProfessionalContractsPage.xaml.cs"));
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
    }
}
