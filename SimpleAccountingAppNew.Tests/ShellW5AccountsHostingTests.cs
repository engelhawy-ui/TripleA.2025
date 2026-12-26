using System;
using System.IO;
using System.Text.RegularExpressions;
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

        // مقطع مصدر من علامة بداية إلى علامة نهاية (أو آخر الملف)
        private static string Segment(
            string source, string start, string? end)
        {
            int from = source.IndexOf(start, StringComparison.Ordinal);
            Assert.True(from >= 0, $"لم توجد علامة البداية: {start}");
            if (end == null) return source.Substring(from);
            int to = source.IndexOf(end, from, StringComparison.Ordinal);
            Assert.True(to > from, $"لم توجد علامة النهاية: {end}");
            return source.Substring(from, to - from);
        }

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

        // Loaded أول بلا نافذة حاملة لا يستهلك الربط الوحيد:
        // فحص host قبل done = true، وdone قبل callback حتى
        // لا تتكرر اشتراكات جزئية لو رمى، والفرعان كما هما
        [Fact]
        public void HostWindowLoaded_MarksDoneOnlyAfterHostFound_BindsOnce()
        {
            string method = Segment(
                Read("AccountsShellHosting.cs"),
                "public static void OnHostWindowLoaded(",
                "public static async Task<bool> ConfirmLeaveAsync(");
            int guard = method.IndexOf(
                "if (done)", StringComparison.Ordinal);
            int hostCheck = method.IndexOf(
                "if (Window.GetWindow(element) is not Window host)",
                StringComparison.Ordinal);
            int doneSet = method.IndexOf(
                "done = true;", StringComparison.Ordinal);
            int branch = method.IndexOf(
                "if (isHostedInShell())", StringComparison.Ordinal);
            int hosted = method.IndexOf(
                "hosted?.Invoke(host);", StringComparison.Ordinal);
            int classic = method.IndexOf(
                "classic(host);", StringComparison.Ordinal);
            Assert.True(guard >= 0);
            Assert.True(hostCheck > guard,
                "فحص النافذة الحاملة بعد حارس done");
            Assert.True(doneSet > hostCheck,
                "done = true بعد العثور على host فقط");
            Assert.True(branch > doneSet,
                "done = true قبل callback (محاولة ربط واحدة)");
            Assert.True(hosted > branch);
            Assert.True(classic > hosted);
            Assert.Equal(1, Regex.Matches(method, @"done = true;").Count);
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
            Assert.Contains("PageContent.TryFocusSearchShortcut()", invoices);
            Assert.Contains("PageContent.EnterSavesForm", invoices);
            Assert.Contains("PageContent.RefreshCompanyInfo()",
                Read("AccountsForm.xaml.cs"));
            Assert.Contains("PageContent.RefreshCompanyInfo()",
                Read("Supplier Payments Page XAML.xaml.cs"));
            // افتراض الواجهة الأصلي صريح في المحتوى: لا بحث
            // بالاختصار ولا حفظ بـEnter في صفحة فواتير الشراء
            string content = Read("PurchaseInvoicesContent.xaml.cs");
            Assert.Contains(
                "public bool TryFocusSearchShortcut() => false;", content);
            Assert.Contains("public bool EnterSavesForm => false;", content);
        }

        // أخطاء CI 51877633306: مراجع انتقلت من Window إلى
        // Content — لا مرجع محتوى لاسم wrapper قديم، ولا تمرير
        // المحتوى نفسه حيث يُنتظر Window/Window?
        [Theory]
        [InlineData("AccountsContent.xaml.cs")]
        [InlineData("OfficeAccountsContent.xaml.cs")]
        [InlineData("SuppliersContent.xaml.cs")]
        [InlineData("SupplierPaymentsContent.xaml.cs")]
        [InlineData("SupplierAccountStatementContent.xaml.cs")]
        [InlineData("PurchaseInvoicesContent.xaml.cs")]
        [InlineData("PartnersContent.xaml.cs")]
        [InlineData("TreasuryHistoryContent.xaml.cs")]
        public void Content_NeverReferencesClassicWrapperOrItselfAsWindow(
            string file)
        {
            string source = Read(file);
            Assert.DoesNotContain("AccountsForm.", source);
            Assert.DoesNotContain("OfficeAccountsForm.", source);
            Assert.DoesNotContain("SupplierAccountStatementPage.", source);
            Assert.DoesNotContain("TreasuryHistoryWindow.", source);
            Assert.DoesNotContain("owner: this", source);
            Assert.DoesNotContain("GoHome(this)", source);
            Assert.DoesNotContain("GoReportsCenter(this)", source);
        }

        [Fact]
        public void Content_WindowArguments_UseHostWindow()
        {
            Assert.Contains("GoHome(Window.GetWindow(this)!);",
                Read("SupplierAccountStatementContent.xaml.cs"));
            Assert.Contains("GoReportsCenter(Window.GetWindow(this)!);",
                Read("TreasuryHistoryContent.xaml.cs"));
            Assert.Contains("GoHome(Window.GetWindow(this)!);",
                Read("TreasuryHistoryContent.xaml.cs"));
            foreach (string file in new[]
            {
                "OfficeAccountsContent.xaml.cs",
                "PartnersContent.xaml.cs",
                "PurchaseInvoicesContent.xaml.cs",
                "TreasuryHistoryContent.xaml.cs"
            })
                Assert.Contains("Window.GetWindow(this))",
                    Read(file));
            // المراجع الذاتية على المحتوى لا على الـwrapper
            Assert.Contains("CityDisplay(client.CityAndGovernorate)",
                Read("AccountsContent.xaml.cs"));
            Assert.Contains("ClientDirectStatusText(invoice.Payer)",
                Read("SupplierAccountStatementContent.xaml.cs"));
            Assert.Contains(
                "OfficeAccountsContent.DefaultExpenseTypeFilter",
                Read("OfficeAccountsContent.xaml.cs"));
            Assert.Contains(
                "TreasuryHistoryContent.TypeDisplayName(type)",
                Read("TreasuryHistoryContent.xaml.cs"));
        }

        // أخطاء CI 51878972382 (CS0103): كلاسات ReportBuilder
        // والمحوّلات أنواع شقيقة لكلاس المحتوى لا متداخلة فيه،
        // فالعضو static المنقول لا يُرى فيها إلا مؤهلًا باسم
        // كلاس المحتوى — الاستدعاء غير المؤهل داخل المحتوى
        // نفسه يبقى صحيحًا كما هو
        [Fact]
        public void SiblingTypes_QualifyMovedStaticMembers()
        {
            string accountsBuilder = Segment(
                Read("AccountsContent.xaml.cs"),
                "class ClientStatementReportBuilder",
                "class TransactionTypeArabicConverter");
            Assert.Contains(
                "AccountsContent.CityDisplay(client.CityAndGovernorate)",
                accountsBuilder);
            Assert.False(Regex.IsMatch(accountsBuilder,
                @"(?<![\w.])CityDisplay\("),
                "CityDisplay غير مؤهلة داخل ClientStatementReportBuilder");

            string supplierBuilder = Segment(
                Read("SupplierAccountStatementContent.xaml.cs"),
                "class SupplierStatementReportBuilder",
                "class AccountEntry");
            Assert.Contains(
                "SupplierAccountStatementContent.ClientDirectStatusText(invoice.Payer)",
                supplierBuilder);
            Assert.False(Regex.IsMatch(supplierBuilder,
                @"(?<![\w.])ClientDirectStatusText\("),
                "ClientDirectStatusText غير مؤهلة داخل SupplierStatementReportBuilder");

            // سياقان شقيقان آخران مؤهلان أصلًا — حارس ضد التراجع
            string officeSnapshot = Segment(
                Read("OfficeAccountsContent.xaml.cs"),
                "class OfficeExpensesFilterSnapshot",
                "class OfficeExpensesFilterTotal");
            Assert.Contains(
                "OfficeAccountsContent.DefaultExpenseTypeFilter",
                officeSnapshot);
            Assert.False(Regex.IsMatch(officeSnapshot,
                @"(?<![\w.])DefaultExpenseTypeFilter\b"),
                "DefaultExpenseTypeFilter غير مؤهلة داخل OfficeExpensesFilterSnapshot");

            string treasuryConverter = Segment(
                Read("TreasuryHistoryContent.xaml.cs"),
                "class TransactionTypeNameConverter", null);
            Assert.Contains(
                "TreasuryHistoryContent.TypeDisplayName(type)",
                treasuryConverter);
            Assert.False(Regex.IsMatch(treasuryConverter,
                @"(?<![\w.])TypeDisplayName\("),
                "TypeDisplayName غير مؤهلة داخل TransactionTypeNameConverter");
        }

        [Fact]
        public void Wrappers_ForwardMovedMembers_ForClassicCallers()
        {
            string accounts = Read("AccountsForm.xaml.cs");
            Assert.Contains("AccountsContent.CityDisplay(city)", accounts);
            Assert.Contains("AccountsContent.ChooseClientPrompt", accounts);
            Assert.Contains("AccountsContent.CreatePageContext(", accounts);
            Assert.Contains(
                "AccountsContent.LoadClientsForSearch(context)", accounts);
            Assert.Contains(
                "AccountsContent.LoadClientTransactions(context, clientId)",
                accounts);
            Assert.Contains(
                "AccountsContent.InitialClientSelection(", accounts);
            Assert.Contains(
                "AccountsContent.ResolveClientSelection(", accounts);

            string office = Read("OfficeAccountsForm.xaml.cs");
            Assert.Contains(
                "OfficeAccountsContent.DefaultExpenseTypeFilter", office);
            Assert.Contains(
                "OfficeAccountsContent.CanSeePersonalExpenses(role)",
                office);
            Assert.Contains(
                "OfficeAccountsContent.EffectiveExpenseTypeFilter(",
                office);
            Assert.Contains(
                "OfficeAccountsContent.CanSeeSalaryExpenses(role)",
                office);
            Assert.Contains(
                "OfficeAccountsContent.IsAmountTextInputAllowed(", office);

            // مستدعون خارج النطاق (HomePage/تفاصيل المشروع)
            string partners = Read("PartnersPage.xaml.cs");
            Assert.Contains(
                "public static bool IsManager => PartnersContent.IsManager;",
                partners);
            Assert.Contains("PartnersContent.RequireManager(owner)",
                partners);

            string statement =
                Read("Supplier Account Statement Page XAML.xaml.cs");
            Assert.Contains("PageContent.LoadAccountStatement();",
                statement);
            Assert.Contains(
                "SupplierAccountStatementContent.ClientDirectStatusText(",
                statement);

            Assert.Contains(
                "TreasuryHistoryContent.TypeDisplayName(type)",
                Read("TreasuryHistoryWindow.xaml.cs"));
        }
    }
}
