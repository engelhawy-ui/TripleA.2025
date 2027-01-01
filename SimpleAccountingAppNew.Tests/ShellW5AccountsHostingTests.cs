using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تحويل W5 (الحسابات) إلى محتوى مستضاف في Shell بلا أغلفة
    /// نوافذ كلاسيكية: المحتوى UserControl (والخزينة Page كما
    /// كانت)، إخفاء chrome المكرر مستضافًا، حارس مغادرة/تحديث/
    /// تنظيف، بقاء الحوارات المركزة نوافذ، وعدم تغيير الصلاحيات
    /// أو تعريفات الإجماليات. فحص مصدر (لا WPF على Linux).
    /// </summary>
    public class ShellW5AccountsHostingTests
    {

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
            => ReadPartialAware(RepoRoot(), fileName);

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
        public void MainPages_AreHostableContent_WithoutClassicWrapper(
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
            // إخفاء chrome موحّد في سلوك الاستضافة المشترك
            Assert.Contains("AccountsShellHostingBehavior", shell);
            Assert.Contains("AccountsShellHosting.ApplyChrome",
                Read("AccountsShellHosting.cs"));
            Assert.Contains("public void RefreshData()", shell);
            Assert.Contains("public Task<bool> ConfirmLeaveAsync()", shell);
            Assert.Contains("public void Cleanup()", shell);
            // صفحات dirty تعرّفها في ملف المحتوى (IUnsavedChangesSource)
            // وبقية الصفحات في ملف Shell بقيمة false صريحة
            Assert.Contains("HasUnsavedChanges",
                shell + Read(content + ".xaml.cs"));

            // لا غلاف نافذة كلاسيكي باقيًا لهذه الوجهة
            string wrapperFile = wrapper switch
            {
                "SupplierPaymentsPage" => "Supplier Payments Page XAML",
                "SupplierAccountStatementPage" =>
                    "Supplier Account Statement Page XAML",
                _ => wrapper
            };
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), wrapperFile + ".xaml")));
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), wrapperFile + ".xaml.cs")));
        }

        [Fact]
        public void Treasury_StaysPage_WithHostedMode_NoClassicWindow()
        {
            string xaml = Read("TreasuryPage.xaml");
            Assert.Contains("AutomationProperties.AutomationId=\"TreasuryPage\"",
                xaml);
            Assert.DoesNotContain("SidebarControl", xaml);
            string shell = Read("TreasuryPage.Shell.cs");
            Assert.Contains("IsHostedInShell", shell);
            Assert.Contains("TransactionUpdated -= RefreshData", shell);
            // تعريف الأرصدة لم يتغير: وارد الحساب ناقص منصرفه
            string page = Read("TreasuryPage.xaml.cs");
            Assert.Contains("t.ToAccount == AccountNames.Cash", page);
            Assert.Contains("t.FromAccount == AccountNames.Cash", page);
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "TreasuryWindow.xaml.cs")));
        }

        [Theory]
        [InlineData("SuppliersContent.xaml.cs")]
        [InlineData("PurchaseInvoicesContent.xaml.cs")]
        public void DirtyPages_RegisterGuardStandalone_AttachOnlyHosted(
            string file)
        {
            string source = Read(file);
            Assert.Contains("AccountsShellHosting.OnHostWindowLoaded", source);
            Assert.Contains(
                "UnsavedChangesGuard.Register(host, this)", source);
            // مستضافًا التتبع محصور في المحتوى نفسه لا نافذة
            // Shell كلها، وقابل للفك عند الإزالة النهائية
            Assert.Contains(
                "AccountsShellHosting.AttachDirtyTracking(this, _dirty)",
                source);
            Assert.DoesNotContain(
                "host => DirtyTracking.Attach(host, _dirty)", source);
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
                "standalone(host);", StringComparison.Ordinal);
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
        public void Partners_GuardRegistersOnHost_ManagerGateKept()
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
            // نوافذ المال المباشرة الثلاث ترث قاعدة مشتركة
            // هي نفسها Window؛ الباقي Window مباشرة
            string code = Read(dialog + ".xaml.cs");
            Assert.True(
                code.Contains($"class {dialog} : Window")
                || code.Contains(
                    $"class {dialog} : DirectMoneyWindowBase"),
                dialog);
            Assert.Contains(
                "class DirectMoneyWindowBase\n        : Window",
                Read("Views/DirectMoneyWindowBase.cs"));
        }

        [Fact]
        public void ClassicEntryConstructors_Removed_ContentParametersKept()
        {
            foreach (string file in new[]
                     {
                         "AccountsForm.xaml.cs", "OfficeAccountsForm.xaml.cs",
                         "SuppliersPage.xaml.cs",
                         "PurchaseInvoicesPage.xaml.cs",
                         "PartnersPage.xaml.cs"
                     })
                Assert.False(File.Exists(Path.Combine(RepoRoot(), file)));
            // معاملات المحتوى نفسها باقية للروابط العميقة
            Assert.Contains("clientDirect",
                Read("PurchaseInvoicesContent.Shell.cs"));
            Assert.Contains("PartnersContent.IsManager",
                Read("Views/SiteManagement/SiteProjectDetailsContent.xaml.cs"));
        }

        [Fact]
        public void Content_KeyboardAndCompanyInterfacesKept()
        {
            string content = Read("PurchaseInvoicesContent.xaml.cs");
            Assert.Contains("TrySaveShortcut()", content);
            Assert.Contains(
                "public bool TryFocusSearchShortcut() => false;", content);
            Assert.Contains("public bool EnterSavesForm => false;", content);
            Assert.Contains("RefreshCompanyInfo()",
                Read("AccountsContent.xaml.cs"));
            Assert.Contains("RefreshCompanyInfo()",
                Read("SupplierPaymentsContent.xaml.cs"));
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
            Assert.Contains("RequestRoute(\"home\");",
                Read("SupplierAccountStatementContent.xaml.cs"));
            Assert.Contains("RequestRoute(\"reports-center\");",
                Read("TreasuryHistoryContent.xaml.cs"));
            Assert.Contains("RequestRoute(\"home\");",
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
            // المراجع الذاتية على المحتوى لا على غلاف محذوف
            Assert.Contains("CityDisplay(client.CityAndGovernorate)",
                Read("AccountsContent.xaml.cs"));
            Assert.Contains("ClientDirectStatusText(invoice.Payer)",
                Read("SupplierAccountStatementContent.xaml.cs"));
            // الثابت معرّف في المحتوى ويُستعمل داخله بلا
            // تأهيل، ومؤهلًا من الخدمة الشقيقة
            Assert.Contains(
                "const string DefaultExpenseTypeFilter",
                Read("OfficeAccountsContent.xaml.cs"));
            Assert.Contains(
                "OfficeAccountsContent.DefaultExpenseTypeFilter",
                Read("Services/OfficeExpensesFilterSnapshot.cs"));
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
                Read("SupplierStatementReportBuilder.cs"),
                "class SupplierStatementReportBuilder", null);
            Assert.Contains(
                "SupplierAccountStatementContent.ClientDirectStatusText(invoice.Payer)",
                supplierBuilder);
            Assert.False(Regex.IsMatch(supplierBuilder,
                @"(?<![\w.])ClientDirectStatusText\("),
                "ClientDirectStatusText غير مؤهلة داخل SupplierStatementReportBuilder");

            // سياقان شقيقان آخران مؤهلان أصلًا — حارس ضد التراجع
            string officeSnapshot = Segment(
                Read("Services/OfficeExpensesFilterSnapshot.cs"),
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
        public void MovedMembers_LiveOnContent_NotWrappers()
        {
            string accounts = Read("AccountsContent.xaml.cs");
            Assert.Contains("ChooseClientPrompt", accounts);
            Assert.Contains("CreatePageContext(", accounts);
            Assert.Contains("LoadClientsForSearch(", accounts);
            Assert.Contains("LoadClientTransactions(", accounts);
            Assert.Contains("InitialClientSelection(", accounts);
            Assert.Contains("ResolveClientSelection(", accounts);

            string office = Read("OfficeAccountsContent.xaml.cs");
            Assert.Contains("DefaultExpenseTypeFilter", office);
            Assert.Contains("CanSeePersonalExpenses(", office);
            Assert.Contains("EffectiveExpenseTypeFilter(", office);
            Assert.Contains("CanSeeSalaryExpenses(", office);
            Assert.Contains("IsAmountTextInputAllowed(", office);

            string partners = Read("PartnersContent.xaml.cs");
            Assert.Contains("public static bool IsManager", partners);
            Assert.Contains("public static bool RequireManager", partners);

            string statement = Read("SupplierAccountStatementContent.xaml.cs");
            Assert.Contains("LoadAccountStatement()", statement);
            Assert.Contains("ClientDirectStatusText(", statement);
            Assert.Contains("TypeDisplayName(",
                Read("TreasuryHistoryContent.xaml.cs"));
        }
        // ---------- W5-wire: دورة حياة ومعاملات وحراس ومسارات ----------

        [Theory]
        [InlineData("AccountsContent.Shell.cs")]
        [InlineData("OfficeAccountsContent.Shell.cs")]
        [InlineData("SuppliersContent.Shell.cs")]
        [InlineData("PurchaseInvoicesContent.Shell.cs")]
        [InlineData("SupplierPaymentsContent.Shell.cs")]
        [InlineData("SupplierAccountStatementContent.Shell.cs")]
        [InlineData("PartnersContent.Shell.cs")]
        [InlineData("TreasuryHistoryContent.Shell.cs")]
        [InlineData("TreasuryPage.Shell.cs")]
        public void HostedContent_ImplementsShellLifecycle_AndRouteRequest(
            string file)
        {
            string shell = Read(file);
            Assert.Contains("IShellPageLifecycle", shell);
            Assert.Contains("IShellDirtySource", shell);
            Assert.Contains(
                "public void OnShellInitialize(NavigationParameters parameters)",
                shell);
            Assert.Contains(
                "public void OnShellRefresh(NavigationParameters parameters)",
                shell);
            Assert.Contains("public void OnShellDispose() => Cleanup();",
                shell);
            // ضبط الاستضافة من جهة المحتوى نفسه لا اعتمادًا على W1
            Assert.Contains("IsHostedInShell = true;", shell);
            // حدث طلب المسار يفوّض للسلوك المشترك الواحد
            Assert.Contains(
                "public event EventHandler<HomeRouteRequest>? RouteRequested",
                shell);
            Assert.Contains("add => _hosting.RouteRequested += value;",
                shell);
            // تنظيف idempotent عند الإزالة النهائية فقط:
            // العلم والحارس مرة واحدة في السلوك المشترك
            Assert.Contains("if (!_hosting.TryBeginCleanup())", shell);
            string hosting = Read("AccountsShellHosting.cs");
            Assert.Contains(
                "public event EventHandler<HomeRouteRequest>? RouteRequested;",
                hosting);
            Assert.Contains("if (IsCleanedUp)", hosting);
            Assert.Contains("public Task<bool> ConfirmLeaveAsync()", shell);
        }

        [Theory]
        [InlineData("AccountsContent.Shell.cs",
            "ShellParameterKeys.ClientId", "ShellIntents.AddPayment")]
        [InlineData("SuppliersContent.Shell.cs",
            "ShellParameterKeys.SupplierId", "ShellIntents.Add")]
        [InlineData("PurchaseInvoicesContent.Shell.cs",
            "ShellParameterKeys.InvoiceId", "ShellIntents.Add")]
        [InlineData("SupplierPaymentsContent.Shell.cs",
            "ShellParameterKeys.InvoiceId", "ShellIntents.AddPayment")]
        [InlineData("SupplierAccountStatementContent.Shell.cs",
            "ShellParameterKeys.SupplierId", "ShellParameterKeys.ClientId")]
        [InlineData("OfficeAccountsContent.Shell.cs",
            "ShellParameterKeys.ExpenseId", "ShellIntents.Add")]
        [InlineData("PartnersContent.Shell.cs",
            "ShellParameterKeys.ProjectId", "ShellIntents.Add")]
        public void HostedContent_AppliesDeepLinkParametersAndIntents(
            string file, string parameterKey, string intent)
        {
            string shell = Read(file);
            Assert.Contains(parameterKey, shell);
            Assert.Contains(intent, shell);
            // التطبيق بعد جاهزية العرض لا قبل إدخال المحتوى الشجرة
            Assert.Contains("AccountsShellHosting.RunWhenLoaded", shell);
        }

        [Fact]
        public void PurchaseInvoices_ClientDirectParameter_Preserved()
        {
            string shell = Read("PurchaseInvoicesContent.Shell.cs");
            Assert.Contains("\"clientDirect\"", shell);
            Assert.Contains("PurchaseInvoicePayer.ClientDirectPaid", shell);
            Assert.Contains("EnsureClientDirectLinks", shell);
            // ومصدره زر حسابات العملاء بطلب مسار لا نافذة موازية
            string accounts = Read("AccountsContent.xaml.cs");
            Assert.Contains("RequestRoute(\"purchase-invoices\"", accounts);
            Assert.Contains("[\"clientDirect\"] = \"true\"", accounts);
        }

        [Fact]
        public void SupplierPayments_ParametersWaitForAsyncLoad()
        {
            string shell = Read("SupplierPaymentsContent.Shell.cs");
            Assert.Contains("await _loadTask;", shell);
            string content = Read("SupplierPaymentsContent.xaml.cs");
            Assert.Contains(
                "private async System.Threading.Tasks.Task LoadDataAsync()",
                content);
            Assert.Contains("_loadTask = LoadDataAsync();", content);
        }

        [Fact]
        public void DirtyGuard_ScopedTracking_CentralDialog_DetachOnCleanup()
        {
            string hosting = Read("AccountsShellHosting.cs");
            Assert.Contains("AttachDirtyTracking(", hosting);
            Assert.Contains("element.RemoveHandler(", hosting);
            // حوار الحارس المركزي نفسه مستضافًا لا حواران مختلفان
            Assert.Contains(
                "UnsavedChangesGuard.ShowChoiceDialog(", hosting);
            Assert.Contains("UnsavedChangesLogic.AllowLeave(", hosting);
            foreach (string file in new[]
                     {
                         "SuppliersContent.Shell.cs",
                         "PurchaseInvoicesContent.Shell.cs"
                     })
            {
                string shell = Read(file);
                Assert.Contains("DetachDirtyTracking?.Invoke();", shell);
                // التحديث لا يمس نموذجًا متسخًا
                Assert.Contains("HasUnsavedChanges", shell);
            }
            // شركاء: إظهار متكرر لا يعيد اشتراك/تصفير الاتساخ
            Assert.Contains("_shellLoadedOnce",
                Read("PartnersContent.xaml.cs"));
        }

        [Fact]
        public void RouteRequested_ReplacesParallelClassicTransitions()
        {
            string payments = Read("SupplierPaymentsContent.xaml.cs");
            Assert.Contains("RequestRoute(\"home\")", payments);
            Assert.DoesNotContain("new HomePage()", payments);

            string history = Read("TreasuryHistoryContent.xaml.cs");
            Assert.Contains("RequestRoute(\"treasury\")", history);
            Assert.Contains("RequestRoute(\"reports-center\")", history);
            Assert.DoesNotContain("Window.GetWindow(this)?.Close();", history);
            // أزرار الرجوع ظاهرة مستضافةً (لا في قائمة إخفاء chrome)
            string historyShell = Read("TreasuryHistoryContent.Shell.cs");
            Assert.DoesNotContain("\"BackToTreasuryButton\"",
                Segment(historyShell, "set", "ApplyPermissionGates"));

            string treasuryPage = Read("TreasuryPage.xaml.cs");
            Assert.Contains("RequestRoute(\"treasury-history\")",
                treasuryPage);
            Assert.Contains("RequestRoute(\"treasury-reports\")",
                treasuryPage);
            // الحوارات المركزة تبقى نوافذ
            Assert.Contains("DirectDepositWindow depositWindow = new();",
                treasuryPage);
        }

        [Fact]
        public void EditDeleteButtons_PermissionGated_WithoutSemanticChange()
        {
            // بوابات معالج كانت غائبة اعتمادًا على القائمة
            Assert.Contains("AppPermission.Edit",
                Segment(Read("AccountsContent.xaml.cs"),
                    "EditTransaction_Click", "DeleteTransaction_Click"));
            string suppliers = Read("SuppliersContent.xaml.cs");
            Assert.Contains("AppPermission.Create",
                Segment(suppliers, "AddNewSupplier_Click",
                    "EditSupplier_Click"));
            Assert.Contains("AppPermission.Edit",
                Segment(suppliers, "EditSupplier_Click",
                    "DeleteSupplier_Click"));
            string invoices = Read("PurchaseInvoicesContent.xaml.cs");
            Assert.Contains("AppPermission.Create",
                Segment(invoices, "AddNewInvoice_Click",
                    "EditInvoice_Click"));
            Assert.Contains("AppPermission.Edit",
                Segment(invoices, "EditInvoice_Click",
                    "DeleteInvoice_Click"));
            Assert.Contains("AppPermission.Edit",
                Segment(Read("OfficeAccountsContent.xaml.cs"),
                    "EditExpenseButton_Click", "FindExpenseMirror"));
            Assert.Contains("AppPermission.Edit",
                Segment(Read("SupplierPaymentsContent.xaml.cs"),
                    "EditPaymentButton_Click", "DeletePaymentButton_Click"));

            // بوابات واجهة بنفس الدلالات
            Assert.Contains("GateButtons(this, AppPermission.Delete",
                Read("SuppliersContent.Shell.cs"));
            Assert.Contains("GateButtons(this, AppPermission.Delete",
                Read("PurchaseInvoicesContent.Shell.cs"));
            Assert.Contains("GateButtons(this, AppPermission.Delete",
                Read("SupplierPaymentsContent.Shell.cs"));

            // الخزينة: بوابة واجهة ومعالج بصلاحية مسارها نفسها
            string treasuryShell = Read("TreasuryPage.Shell.cs");
            Assert.Contains("AppPermission.ViewFinancialRecords",
                treasuryShell);
            Assert.Contains("\"DepositButton\"", treasuryShell);
            Assert.Contains("AppPermission.ViewFinancialRecords",
                Read("TreasuryPage.xaml.cs"));
        }

        [Theory]
        [InlineData("AccountsContent.xaml.cs")]
        [InlineData("OfficeAccountsContent.xaml.cs")]
        [InlineData("PartnersContent.xaml.cs")]
        [InlineData("PurchaseInvoicesContent.xaml.cs")]
        [InlineData("SupplierAccountStatementContent.xaml.cs")]
        [InlineData("SupplierPaymentsContent.xaml.cs")]
        [InlineData("SuppliersContent.xaml.cs")]
        [InlineData("TreasuryHistoryContent.xaml.cs")]
        [InlineData("TreasuryPage.xaml.cs")]
        public void AccountsContent_NoRawExceptionMessageToUser(string file)
        {
            string source = Read(file);
            // لا رسالة مستخدم تحمل ex.Message خامًا ولا StackTrace
            Assert.DoesNotContain("ex.StackTrace", source);
            Assert.False(
                Regex.IsMatch(source,
                    @"MessageBox\.Show\([^;]*ex\.Message"),
                $"{file}: رسالة مستخدم بـex.Message خام");
        }

        [Fact]
        public void Treasury_UnloadedHosted_KeepsTimerAndSubscription()
        {
            string page = Read("TreasuryPage.xaml.cs");
            Assert.Contains("if (IsHostedInShell)", page);
            Assert.Contains("EnsureAlive();", page);
            string shell = Read("TreasuryPage.Shell.cs");
            Assert.Contains("internal void EnsureAlive()", shell);
            Assert.Contains("_treasuryEventsSubscribed", shell);
        }

        [Fact]
        public void WireContract_DocumentedForW1()
        {
            string contract = Read("docs/shell-w5-wire-contract.md");
            Assert.Contains("RouteRequested", contract);
            Assert.Contains("HomeRouteRequest", contract);
            Assert.Contains("clientDirect", contract);
            Assert.Contains("IShellPageLifecycle", contract);
        }

    }
}
