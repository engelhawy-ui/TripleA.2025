using System;
using System.IO;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تحويل W5 (الحسابات) إلى محتوى قابل للاستضافة في Shell:
    /// المحتوى UserControl (والخزينة Page كما كانت) مع wrapper
    /// كلاسيكي رفيع يحفظ نقاط الدخول والمعاملات، وإخفاء chrome
    /// المكرر في وضع الاستضافة فقط، وحارس مغادرة/تحديث/تنظيف،
    /// وبقاء الحوارات المركزة نوافذ، وعدم تغيير الصلاحيات أو
    /// تعريفات الإجماليات. فحص مصدر (لا WPF على Linux).
    /// </summary>
    public class ShellW5AccountsHostingTests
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

        private static string Read(string fileName)
            => File.ReadAllText(Path.Combine(RepoRoot(), fileName))
                .Replace("\r\n", "\n");

        [Theory]
        [InlineData("AccountsContent", "AccountsForm")]
        [InlineData("OfficeAccountsContent", "OfficeAccountsForm")]
        [InlineData("SuppliersContent", "SuppliersPage")]
        [InlineData("SupplierPaymentsContent", "SupplierPaymentsPage")]
        [InlineData("SupplierAccountStatementContent",
            "SupplierAccountStatementPage")]
        [InlineData("PurchaseInvoicesContent", "PurchaseInvoicesPage")]
        [InlineData("PartnersContent", "PartnersPage")]
        [InlineData("TreasuryHistoryContent", "TreasuryHistoryWindow")]
        public void MainPages_AreHostableContent_WithThinClassicWrapper(
            string content, string wrapper)
        {
            string xaml = Read(content + ".xaml");
            // x:Class يطابق كلاس المحتوى (TreasuryHistory في Views)
            Assert.Contains($"x:Class=\"SimpleAccountingAppNew.", xaml);
            Assert.Contains($".{content}\"", xaml);
            Assert.Contains(
                $"AutomationProperties.AutomationId=\"{content}\"", xaml);
            Assert.Contains("x:Name=\"HomeButton\"", xaml);
            Assert.Contains(
                $"class {content} : UserControl", Read(content + ".xaml.cs"));

            string shell = Read(content + ".Shell.cs");
            Assert.Contains("IsHostedInShell", shell);
            Assert.Contains("AccountsShellHosting.ApplyChrome", shell);
            Assert.Contains("public void RefreshData()", shell);
            Assert.Contains("public Task<bool> ConfirmLeaveAsync()", shell);
            Assert.Contains("public void Cleanup()", shell);
            // صفحات dirty تعرّفها في ملف المحتوى (IUnsavedChangesSource)
            // وبقية الصفحات في ملف Shell بقيمة false صريحة
            Assert.Contains("HasUnsavedChanges",
                shell + Read(content + ".xaml.cs"));

            // نقطة الدخول الكلاسيكية باقية بنفس الاسم كنافذة رفيعة
            string wrapperFile = wrapper switch
            {
                "SupplierPaymentsPage" => "Supplier Payments Page XAML",
                "SupplierAccountStatementPage" =>
                    "Supplier Account Statement Page XAML",
                _ => wrapper
            };
            Assert.Contains(
                $"class {wrapper} : Window", Read(wrapperFile + ".xaml.cs"));
            Assert.Contains($"new {content}(", Read(wrapperFile + ".xaml.cs"));
        }

        [Fact]
        public void Treasury_StaysPage_WithHostedMode_AndClassicWindow()
        {
            string xaml = Read("TreasuryPage.xaml");
            Assert.Contains("AutomationProperties.AutomationId=\"TreasuryPage\"",
                xaml);
            Assert.Contains("x:Name=\"ShellSidebar\"", xaml);
            string shell = Read("TreasuryPage.Shell.cs");
            Assert.Contains("IsHostedInShell", shell);
            Assert.Contains("TransactionUpdated -= RefreshData", shell);
            // تعريف الأرصدة لم يتغير: وارد الحساب ناقص منصرفه
            string page = Read("TreasuryPage.xaml.cs");
            Assert.Contains("t.ToAccount == AccountNames.Cash", page);
            Assert.Contains("t.FromAccount == AccountNames.Cash", page);
            Assert.Contains("new TreasuryPage()", Read("TreasuryWindow.xaml.cs"));
        }

        [Theory]
        [InlineData("SuppliersContent.xaml.cs")]
        [InlineData("PurchaseInvoicesContent.xaml.cs")]
        public void DirtyPages_RegisterGuardClassic_AttachOnlyHosted(
            string file)
        {
            string source = Read(file);
            Assert.Contains("AccountsShellHosting.OnHostWindowLoaded", source);
            Assert.Contains(
                "UnsavedChangesGuard.Register(host, this)", source);
            Assert.Contains("host => DirtyTracking.Attach(host, _dirty)",
                source);
        }

        [Fact]
        public void Partners_GuardRegistersClassicOnly_ManagerGateKept()
        {
            string source = Read("PartnersContent.xaml.cs");
            Assert.Contains(
                "UnsavedChangesGuard.Register(hostWindow, this)", source);
            Assert.Contains("RequireManager(Window.GetWindow(this))", source);
            Assert.Contains("AppPermission.Export", source);
            Assert.Contains("AppPermission.Print", source);
        }

        [Fact]
        public void Permissions_AndTotals_DefinitionsUnchanged()
        {
            Assert.Contains("AppPermission.Delete",
                Read("SuppliersContent.xaml.cs"));
            Assert.Contains("AppPermission.ViewFinancialRecords",
                Read("OfficeAccountsContent.xaml.cs"));
            Assert.Contains("ComputeFilterTotal",
                Read("OfficeAccountsContent.xaml.cs"));
            // كشف المورد: نهائي = افتتاحي + مدين − دائن
            Assert.Contains(
                "FinalBalance = openingBalance + TotalDebit - TotalCredit",
                Read("SupplierAccountStatementContent.xaml.cs"));
            Assert.Contains("AppPermission.Create",
                Read("AccountsContent.xaml.cs"));
            Assert.Contains("AppPermission.Export",
                Read("AccountsContent.xaml.cs"));
        }

        [Theory]
        [InlineData("ServiceExpensesWindow")]
        [InlineData("DirectDepositWindow")]
        [InlineData("DirectTransferWindow")]
        [InlineData("DirectWithdrawalWindow")]
        [InlineData("EditTransactionWindow")]
        [InlineData("EmployeeCommitmentWindow")]
        public void FocusedDialogs_RemainWindows(string dialog)
        {
            Assert.Contains($"class {dialog} : Window",
                Read(dialog + ".xaml.cs"));
        }

        [Fact]
        public void ClassicEntryConstructors_Preserved()
        {
            Assert.Contains("public AccountsForm(int? preselectedClientId = null)",
                Read("AccountsForm.xaml.cs"));
            Assert.Contains(
                "public OfficeAccountsForm(int? preselectedExpenseId = null)",
                Read("OfficeAccountsForm.xaml.cs"));
            Assert.Contains(
                "public SuppliersPage(int? preselectedSupplierId = null)",
                Read("SuppliersPage.xaml.cs"));
            Assert.Contains("bool clientDirect = false",
                Read("PurchaseInvoicesPage.xaml.cs"));
            Assert.Contains("public PartnersPage(int? projectId)",
                Read("PartnersPage.xaml.cs"));
        }

        [Fact]
        public void WrapperForwards_KeyboardAndCompanyInterfaces()
        {
            string invoices = Read("PurchaseInvoicesPage.xaml.cs");
            Assert.Contains("IKeyboardShortcutHost", invoices);
            Assert.Contains("PageContent.TrySaveShortcut()", invoices);
            Assert.Contains("PageContent.RefreshCompanyInfo()",
                Read("AccountsForm.xaml.cs"));
            Assert.Contains("PageContent.RefreshCompanyInfo()",
                Read("Supplier Payments Page XAML.xaml.cs"));
        }
    }
}
