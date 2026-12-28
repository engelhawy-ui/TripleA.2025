using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// (5) «عهدة» وجهة وارد في إدارة حسابات العملاء: اختيار
    /// الموظف مفروض، والمرآة الواحدة من العميل إلى «عهدة
    /// {الموظف}» تزيد عهدته ورصيد الخزينة مرة واحدة بلا مساس
    /// بكاش/بنك/محفظة، والتعديل/الحذف/التكرار والإيصال تعمل
    /// معها. (6) زر «الرئيسية» في الإعدادات وصفحاتها الفرعية
    /// الأربع بتمييز الاستضافة: داخل الرئيسية تُظهر لوحتها،
    /// وفي حاملة الجانبية انتقال يغلق الحاملة فلا شاردة ولا
    /// زر صامت، وحراس التغييرات القائمة وحدها تبقى.
    /// بيانات اصطناعية وفحص مصدر للمسارات الواجهية فقط.
    /// </summary>
    public class CustodyIncomeAndSettingsHomeTests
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
        private const string EmployeeName = "موظف تجريبي";
        private const string CustodyAccount = "عهدة موظف تجريبي";
        private const string ClientName = "عميل تجريبي";

        // ---------------- (5) طريقة العهدة واسم الحساب ----------------

        [Theory]
        [InlineData("عهدة", true)]
        [InlineData(" عهدة ", true)]
        [InlineData("كاش", false)]
        [InlineData("بنك", false)]
        [InlineData("محفظة", false)]
        [InlineData("من العهدة", false)] // طريقة مصروف مكتب، لا حركة عميل
        [InlineData("", false)]
        [InlineData(null, false)]
        public void RequiresEmployee_OnlyCustody(string? method, bool expected)
            => Assert.Equal(expected,
                ClientCustodyPaymentLogic.RequiresEmployee(method));

        [Theory]
        [InlineData("عهدة", EmployeeName, null, CustodyAccount)]
        [InlineData("عهدة", "  موظف تجريبي  ", null, CustodyAccount)]
        [InlineData("بنك", null, null, "حساب بنكي")]
        [InlineData("كاش", null, null, "كاش")]
        [InlineData("محفظة", null, null, "محفظة")]
        // موظف حُذف عند التعديل: حساب المرآة القائم يبقى كما قُيد
        [InlineData("عهدة", null, CustodyAccount, CustodyAccount)]
        [InlineData("عهدة", " ", CustodyAccount, CustodyAccount)]
        // بلا موظف وبلا مرآة: «عهدة» كما كانت، لا اسم مخترع
        [InlineData("عهدة", null, null, "عهدة")]
        [InlineData("عهدة", null, "كاش", "عهدة")]
        // كود فارغ قديم: حساب المرآة القائم، وإلا لا حساب مخترع
        [InlineData("", null, "كاش", "كاش")]
        [InlineData(null, null, null, "")]
        public void TreasuryAccountName_ByMethodAndEmployee(
            string? method, string? employee, string? existing, string expected)
            => Assert.Equal(expected,
                ClientCustodyPaymentLogic.TreasuryAccountName(
                    method, employee, existing));

        [Fact]
        public void ExistingCustodyAccount_EitherSideOrNull()
        {
            Assert.Equal(CustodyAccount,
                ClientCustodyPaymentLogic.ExistingCustodyAccount(
                    new TreasuryTransaction
                    { FromAccount = ClientName, ToAccount = CustodyAccount }));
            Assert.Equal(CustodyAccount,
                ClientCustodyPaymentLogic.ExistingCustodyAccount(
                    new TreasuryTransaction
                    { FromAccount = CustodyAccount, ToAccount = ClientName }));
            Assert.Null(ClientCustodyPaymentLogic.ExistingCustodyAccount(
                new TreasuryTransaction
                { FromAccount = ClientName, ToAccount = "كاش" }));
            Assert.Null(
                ClientCustodyPaymentLogic.ExistingCustodyAccount(null));
        }

        // ---------------- (5) المرآة وأثرها على الأرصدة ----------------

        private static List<TreasuryTransaction> Baseline() => new()
        {
            new() { Type = TransactionType.Income, Amount = 1000m,
                    FromAccount = "عميل آخر", ToAccount = "كاش" },
            new() { Type = TransactionType.Income, Amount = 2000m,
                    FromAccount = "عميل آخر", ToAccount = "حساب بنكي" },
            new() { Type = TransactionType.Income, Amount = 3000m,
                    FromAccount = "عميل آخر", ToAccount = "محفظة" },
            new() { Type = TransactionType.Income, Amount = 400m,
                    FromAccount = "كاش", ToAccount = "عهدة موظف آخر" },
        };

        [Fact]
        public void InboundCustodyMirror_CustodyAndTotalUpOnce_OthersUnchanged()
        {
            var before = TreasuryBalanceService.GetBreakdown(Baseline());
            var mirror = ClientCustodyPaymentLogic.CreateMirror(
                TransactionType.Income, inbound: true,
                ClientName, "دفعة أتعاب", new DateTime(2026, 12, 19),
                5000m, relatedAccountId: 42, employeeId: 7,
                ClientCustodyPaymentLogic.TreasuryAccountName(
                    "عهدة", EmployeeName));

            Assert.Equal(TransactionType.Income, mirror.Type);
            Assert.Equal(ClientName, mirror.FromAccount);
            Assert.Equal(CustodyAccount, mirror.ToAccount);
            Assert.Equal(42, mirror.RelatedAccountId);
            Assert.Equal(7, mirror.EmployeeId);
            Assert.Equal(5000m,
                TreasuryBalanceService.OfficialDelta(mirror));
            Assert.Equal(5000m,
                TreasuryBalanceService.CustodyDelta(mirror));

            var after = TreasuryBalanceService.GetBreakdown(
                Baseline().Append(mirror));
            Assert.Equal(before.Cash, after.Cash);
            Assert.Equal(before.Bank, after.Bank);
            Assert.Equal(before.Wallet, after.Wallet);
            Assert.Equal(before.Custody + 5000m, after.Custody);
            Assert.Equal(5000m, after.CustodyByPerson[CustodyAccount]);
            // مرة واحدة لا ازدواج: الإجمالي زاد بقيمة الدفعة فقط
            Assert.Equal(before.Total + 5000m, after.Total);
        }

        [Fact]
        public void OutboundCustodyMirror_StillFromCustodyToClient()
        {
            var mirror = ClientCustodyPaymentLogic.CreateMirror(
                TransactionType.Expense, inbound: false,
                ClientName, "رسوم", new DateTime(2026, 12, 19),
                800m, relatedAccountId: 43, employeeId: 7,
                CustodyAccount);

            Assert.Equal(CustodyAccount, mirror.FromAccount);
            Assert.Equal(ClientName, mirror.ToAccount);
            Assert.Equal(-800m,
                TreasuryBalanceService.OfficialDelta(mirror));
            Assert.Equal(-800m,
                TreasuryBalanceService.CustodyDelta(mirror));
        }

        [Fact]
        public void EditCustodyMirror_AmountUpdatedInPlace_NoSecondMirror()
        {
            var mirror = ClientCustodyPaymentLogic.CreateMirror(
                TransactionType.Income, inbound: true,
                ClientName, "دفعة", new DateTime(2026, 12, 18),
                1000m, relatedAccountId: 44, employeeId: 7,
                CustodyAccount);
            mirror.Id = 99;
            string syncId = mirror.SyncId;

            // تعديل المبلغ/البند/التاريخ على المرآة نفسها
            ClientCustodyPaymentLogic.ApplyMirror(
                mirror, TransactionType.Income, inbound: true,
                ClientName, "دفعة معدلة", new DateTime(2026, 12, 19),
                1500m, employeeId: 7, CustodyAccount);

            Assert.Equal(99, mirror.Id);
            Assert.Equal(44, mirror.RelatedAccountId);
            Assert.Equal(syncId, mirror.SyncId);
            Assert.Equal(CustodyAccount, mirror.ToAccount);
            var breakdown = TreasuryBalanceService.GetBreakdown(
                new[] { mirror });
            Assert.Equal(1500m, breakdown.Custody);
            Assert.Equal(1500m, breakdown.Total);

            // تحويل النوع لوارد/مصروف يعكس اتجاه المرآة نفسها
            ClientCustodyPaymentLogic.ApplyMirror(
                mirror, TransactionType.Expense, inbound: false,
                ClientName, "دفعة معدلة", new DateTime(2026, 12, 19),
                1500m, employeeId: 7, CustodyAccount);
            Assert.Equal(CustodyAccount, mirror.FromAccount);
            Assert.Equal(ClientName, mirror.ToAccount);
            Assert.Equal(-1500m,
                TreasuryBalanceService.GetCustodyBalance(new[] { mirror }));
        }

        [Fact]
        public void Duplicate_IncomeCustody_KeepsMethodAndEmployee()
        {
            var source = new Transaction
            {
                ID = 55,
                ClientId = 3,
                Item = "دفعة أتعاب",
                Amount = 2500m,
                Date = new DateTime(2026, 12, 1),
                Type = TransactionType.Income,
                PaymentCode = "عهدة",
                Operation = "عهدة",
                EmployeeId = 7
            };

            var draft = FasterEntryLogic.BuildClientTransactionDuplicate(
                source, new DateTime(2026, 12, 19));

            Assert.Equal(0, draft.ID);
            Assert.Equal(TransactionType.Income, draft.Type);
            Assert.Equal("عهدة", draft.PaymentCode);
            Assert.Equal(7, draft.EmployeeId);
            Assert.Equal(2500m, draft.Amount);
            Assert.NotEqual(source.SyncId, draft.SyncId);
            Assert.True(ClientCustodyPaymentLogic.RequiresEmployee(
                draft.PaymentCode));
        }

        [Fact]
        public void Receipt_CustodyAccount_ShowsEmployeeName()
        {
            var doc = ReceiptDocumentBuilder.Build(new ReceiptData(
                ReceiptKind.ClientReceipt, "مكتب تجريبي", null, "REC-42",
                new DateTime(2026, 12, 19), ClientName, "C-TEST", 5000m,
                "عهدة", CustodyAccount, "دفعة أتعاب", null,
                0m, "المتبقي للعميل بعد الحركة", DateTime.Now));

            string text = string.Join("\n", doc.Sections.SelectMany(s => s switch
            {
                SummarySection sum => sum.Metrics.Select(
                    m => m.Label + " " + m.Value.FormatForDisplay()),
                TableSection table => table.Rows.Select(r =>
                    string.Join(" ", r.Cells.Select(
                        c => c.FormatForDisplay()))),
                TextSection t => t.Paragraphs,
                _ => Enumerable.Empty<string>()
            }));
            Assert.Contains("وسيلة الدفع عهدة", text);
            Assert.Contains($"الحساب {CustodyAccount}", text);
        }

        // ---------------- (5) مسارات الواجهة في المصدر ----------------

        [Fact]
        public void AccountsForm_IncomeMethodsIncludeCustody_EmployeeShownAndRequired()
        {
            string root = RepoRoot();
            string xaml = File.ReadAllText(
                Path.Combine(root, "AccountsContent.xaml"));
            string incomeCombo = Segment(xaml,
                "IncomePaymentMethodComboBox", "ExpensePaymentMethodComboBox");
            Assert.Contains("<ComboBoxItem Content=\"كاش\"/>", incomeCombo);
            Assert.Contains("<ComboBoxItem Content=\"محفظة\"/>", incomeCombo);
            Assert.Contains("<ComboBoxItem Content=\"بنك\"/>", incomeCombo);
            Assert.Contains("<ComboBoxItem Content=\"عهدة\"/>", incomeCombo);

            string code = ReadPartialAware(
                root, "AccountsContent.xaml.cs");
            // اختيار العهدة واردًا يظهر قائمة الموظف كالمصروف
            Assert.Contains(
                "UpdateEmployeeVisibilityForPaymentMethod(\n                IncomePaymentMethodComboBox)",
                code);
            Assert.Contains(
                "UpdateEmployeeVisibilityForPaymentMethod(\n                ExpensePaymentMethodComboBox)",
                code);
            // فرض الموظف عند الحفظ برسالة الوارد، ومرآة واحدة
            string add = ExtractMethod(code,
                "Task AddTransactionCoreAsync");
            Assert.Contains(
                "ClientCustodyPaymentLogic.RequiresEmployee(paymentMethod)",
                add);
            Assert.Contains(
                "يرجى اختيار اسم الموظف الذي استلم الدفعة في عهدته.", add);
            Assert.Contains("ClientCustodyPaymentLogic.CreateMirror(", add);
            Assert.Contains("EmployeeId = employee?.Id", add);
            // مستحق العميل من نوع الوارد نفسه أيًا كانت وجهته
            string balances = ExtractMethod(code, "private void CalculateBalances");
            Assert.Contains("t.Type == TransactionType.Income", balances);
        }

        [Fact]
        public void AccountsForm_EditDeleteDuplicateReceipt_WorkWithCustody()
        {
            string code = ReadPartialAware(
                RepoRoot(), "AccountsContent.xaml.cs");

            string edit = ExtractMethod(code, "EditTransaction_Click");
            Assert.Contains("ClientCustodyPaymentLogic.ApplyMirror(", edit);
            Assert.Contains("ExistingCustodyAccount(", edit);
            Assert.Contains("mirrors.Skip(1)", edit); // لا مرآة ثانية

            // نقطة Claude 2: زر الحذف صار عكسًا بصف مقابل
            // مرتبط (الأصل ومرآته) لا حذفًا فيزيائيًا.
            string delete = ExtractMethod(code, "DeleteTransaction_Click");
            Assert.Contains(
                "reversal.ReverseTransaction(transaction.ID, reason, actor)", delete);
            Assert.Contains(
                "reversal.ReverseTreasuryTransaction(mirror.Id, reason, actor)", delete);
            Assert.DoesNotContain(
                "_context.Transactions.Remove(transaction)", delete);

            string duplicate = ExtractMethod(
                code, "DuplicateTransaction_Click");
            Assert.Contains(
                "UpdateEmployeeVisibilityForPaymentMethod(paymentMethodComboBox)",
                duplicate);
            Assert.Contains(
                "ClientCustodyPaymentLogic.RequiresEmployee(draft.PaymentCode)",
                duplicate);
            Assert.Contains("AddTransactionCoreAsync(", duplicate);

            string receipt = ExtractMethod(
                code, "private void PrintReceiptForTransaction");
            Assert.Contains("ExistingCustodyAccount(mirror)", receipt);
            Assert.Contains("receiptAccountName", receipt);
        }

        // ---------------- (6) إغلاق الإعدادات ----------------

        [Fact]
        public void SettingsHome_NoClassicHelperOrHomePage()
        {
            string root = RepoRoot();
            Assert.False(File.Exists(Path.Combine(
                root, "Services", "SettingsHomeNavigation.cs")));
            Assert.False(File.Exists(Path.Combine(root, "HomePage.xaml")));
            Assert.False(File.Exists(Path.Combine(
                root, "Views", "SidebarControl.xaml.cs")));
        }

        // عقد Shell (W3): صفحات Manage* الثلاث محتوى مستضاف بلا
        // رئيسية/خروج/سايدبار؛ الرئيسية من ترويسة الإعدادات أو
        // سايدبار Shell، والرجوع للإعدادات باقٍ في الصفحة.
        [Theory]
        [InlineData("ManageEngineersPage")]
        [InlineData("ManageLicenseCostsPage")]
        [InlineData("ManageClientModelsPage")]
        public void ManageSubpages_NoHomeExitSidebar_BackToSettingsStays(
            string page)
        {
            string code = ReadPartialAware(
                RepoRoot(), page + ".xaml.cs");
            string xaml = File.ReadAllText(
                Path.Combine(RepoRoot(), page + ".xaml"));
            Assert.DoesNotContain("HomeButton_Click", code);
            Assert.DoesNotContain("ExitButton_Click", code);
            Assert.DoesNotContain("SettingsHomeNavigation", code);
            Assert.DoesNotContain("SidebarControl", xaml);
            Assert.DoesNotContain("HomeButton_Click", xaml);
            Assert.DoesNotContain("ExitButton_Click", xaml);
            Assert.Contains("BackToSettingsButton_Click", xaml);
            Assert.Contains("BackToSettingsButton_Click", code);
        }

        [Theory]
        [InlineData("SettingsPage.xaml.cs")]
        [InlineData("ManageTemplatePlaceholdersPage.xaml.cs")]
        public void SettingsAndSubpages_HomeUsesShellRoute(
            string file)
        {
            string code = ReadPartialAware(
                RepoRoot(), file);
            string home = ExtractMethod(code, "HomeButton_Click");
            Assert.Contains("ShellRoutes.Home", home);
            // لا بحث عن رئيسية كلاسيكية ولا زر صامت عند غيابها
            Assert.DoesNotContain("HomePage", home);
            Assert.DoesNotContain("closeCurrent: false", home);
        }

        [Fact]
        public void SettingsHome_ExistingGuardsKept_NoNewGuards()
        {
            string root = RepoRoot();

            // حارسا الفرعية القائمان يسبقان الانتقال كما كانا:
            // النماذج بلا زر رئيسية بعد Shell، فحارسها يسبق
            // الرجوع للإعدادات نفسه (لا فقد صامت لتعديل نموذج)
            string models = ExtractMethod(File.ReadAllText(Path.Combine(
                root, "ManageClientModelsPage.xaml.cs")),
                "BackToSettingsButton_Click");
            Assert.True(models.IndexOf("ConfirmDiscardModelChanges()",
                            StringComparison.Ordinal)
                        < models.IndexOf("FindVisualParent<SettingsPage>",
                            StringComparison.Ordinal));
            string placeholders = ExtractMethod(File.ReadAllText(Path.Combine(
                root, "ManageTemplatePlaceholdersPage.xaml.cs")),
                "HomeButton_Click");
            Assert.True(placeholders.IndexOf("ConfirmDiscardIfDirty()",
                            StringComparison.Ordinal)
                        < placeholders.IndexOf("ShellRoutes.Home",
                            StringComparison.Ordinal));

            // رئيسية الإعدادات بلا حارس تأكيد إضافي: حارس مغادرة
            // Shell (IUnsavedChangesSource) هو الحارس. أما رجوع
            // المهندسين/تكاليف التراخيص فله حارس تجاهل لأن
            // اتساخهما كان يضيع صامتًا عند تبديل الإطار.
            string settingsHome = ExtractMethod(ReadPartialAware(
                root, "SettingsPage.xaml.cs"),
                "HomeButton_Click");
            Assert.DoesNotContain("غير محفوظة", settingsHome);
            Assert.DoesNotContain("ConfirmDiscard", settingsHome);
            foreach (string file in new[]
                     {
                         "ManageEngineersPage.xaml.cs",
                         "ManageLicenseCostsPage.xaml.cs"
                     })
            {
                string back = ExtractMethod(File.ReadAllText(
                    Path.Combine(root, file)),
                    "BackToSettingsButton_Click");
                Assert.Contains("ConfirmDiscardIfDirtyForSwitch()", back);
                Assert.Contains("ShellRoutes.Settings", back);
            }

            // رجوع فرعية داخل إطار الإعدادات يغلق الفرعية نفسها
            // (لا تنقل Shell إلى وجهة الإعدادات الحالية صامتًا)،
            // والفرعية المستقلة تطلب مسار الإعدادات.
            string settings = ReadPartialAware(
                root, "SettingsPage.xaml.cs");
            Assert.Contains("OnSubPageRouteRequested", settings);
            Assert.Contains("CloseSubPage();", settings);
            Assert.Contains("ShellRoutes.Settings", settings);
        }

        [Fact]
        public void SettingsRoute_IsHostedInShellSidebar()
        {
            var route = SimpleAccountingAppNew.Services.Navigation
                .ShellRouteRegistry.Find(
                    SimpleAccountingAppNew.Services.Navigation
                        .ShellRoutes.Settings);
            Assert.NotNull(route);
            Assert.True(route!.ShowInSidebar);
            Assert.Equal("الإعدادات", route.Title);
        }

        // ---------------- أدوات فحص المصدر ----------------

        private static string Segment(string text, string from, string to)
        {
            int start = text.IndexOf(from, StringComparison.Ordinal);
            int end = text.IndexOf(to, start + from.Length,
                StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start,
                $"لم يُعثر على مقطع {from}..{to}");
            return text[start..end];
        }

        private static string ExtractMethod(string code, string name)
        {
            code = code.Replace("\r\n", "\n");
            int start = code.IndexOf(name, StringComparison.Ordinal);
            Assert.True(start >= 0, $"لم يُعثر على {name}");
            int end = code.Length;
            foreach (string marker in new[]
                     { "\n        private ", "\n        public " })
            {
                int next = code.IndexOf(marker, start + name.Length,
                    StringComparison.Ordinal);
                if (next >= 0 && next < end)
                    end = next;
            }
            return code[start..end];
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }
    }
}
