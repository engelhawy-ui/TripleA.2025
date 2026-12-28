using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.ViewModels;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// موجة معمارية 2026-12-26 اللاحقة: تفكيك الخدمات الثلاث
    /// العملاقة إلى partials حرفية، وأول ViewModel لشاشة عهد
    /// الموظفين. وموجة الشاشات الكبيرة في نفس اليوم: تفكيك
    /// Accounts/AIChat/PurchaseInvoices/BackupRestore/App/
    /// AppDbContext إلى partials حرفية مع تبنّي AppDialogs
    /// ومصنع السياق، وViewModel لشاشتي الحسابات وفواتير
    /// الشراء. سلوك نموذج العرض يُفحص ببيانات اصطناعية بلا
    /// قاعدة ولا نافذة؛ والتفكيك يُقفل بوجود القطع وسقف حجمها
    /// حتى لا يعود ملف عملاق صامتًا (السقوف العامة في
    /// ArchitectureRatchet20261226Tests).
    /// </summary>
    public class PartialSplitAndViewModelTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        // ---------- تفكيك partials ----------

        [Theory]
        [InlineData("ThreeWayMergeService", 8)]
        [InlineData("GeminiAIService", 8)]
        [InlineData("BackupFileStore", 6)]
        public void SplitServices_PartsExistAndStayUnder500Lines(
            string service, int expectedParts)
        {
            string dir = Path.Combine(RepoRoot(), "Services");
            var parts = Directory.GetFiles(dir, service + "*.cs")
                .OrderBy(f => f, StringComparer.Ordinal).ToList();
            // النواة + القطع (أنواع النتيجة ملف مستقل في خدمتين)
            Assert.Equal(expectedParts + 1, parts.Count);
            foreach (string part in parts)
            {
                int lines = File.ReadAllLines(part).Length;
                Assert.True(lines <= 500,
                    $"{Path.GetFileName(part)}: {lines} سطرًا > 500");
            }
            string all = string.Concat(parts.Select(File.ReadAllText));
            Assert.Contains("partial class " + service, all);
        }

        [Fact]
        public void ViewModels_HaveNoWpfOrDatabaseDependency()
        {
            string dir = Path.Combine(RepoRoot(), "ViewModels");
            var files = Directory.GetFiles(dir, "*.cs");
            Assert.NotEmpty(files);
            foreach (string file in files)
            {
                string code = File.ReadAllText(file);
                Assert.DoesNotContain("System.Windows", code);
                Assert.DoesNotContain("MessageBox", code);
                Assert.DoesNotContain("AppDbContext", code);
            }
        }

        [Fact]
        public void CustodyWindow_IsThinHostOverViewModel()
        {
            string code = File.ReadAllText(Path.Combine(
                RepoRoot(), "EmployeeCommitmentWindow.xaml.cs"));
            Assert.Contains("EmployeeCommitmentsViewModel", code);
            Assert.Contains("DataContext = _viewModel", code);
            Assert.Contains(
                "AppDbContextFactory.Default.CreateDbContext()", code);
            Assert.DoesNotContain("INotifyPropertyChanged", code);
        }

        // ---------- سلوك نموذج عرض العهد ----------

        private static EmployeeCommitmentsData SampleData() =>
            new(
                new List<Employee>
                {
                    new() { Name = "أحمد", Status = EmployeeStatus.Active },
                    new() { Name = "سارة", Status = EmployeeStatus.Resigned },
                    new() { Name = "خالد", Status = EmployeeStatus.Retired },
                },
                new TreasuryBalanceBreakdown
                {
                    Custody = 1_500m,
                    CustodyByPerson = new Dictionary<string, decimal>
                    {
                        ["عهدة أحمد"] = 1_000m,
                        ["عهدة سارة"] = 300m,
                        ["عهدة خالد"] = 0m,
                        ["عهدة"] = 200m,
                        ["عهدة مقاول خارجي"] = 0m,
                    }
                });

        [Fact]
        public void Apply_KeepsLegacyCustodyRulesAndSort()
        {
            var vm = new EmployeeCommitmentsViewModel(
                () => Task.FromResult(SampleData()));
            vm.Apply(SampleData());

            Assert.Equal(1_500m, vm.TotalCustody);
            // أحمد الحالي، سارة السابقة بعهدة غير مصفاة، و«عهدة»
            // بلا موظف مطابق؛ خالد السابق بصفر والمقاول بصفر مخفيان
            Assert.Equal(
                new[] { "أحمد", "سارة (مستقيل)", "عهدة (حساب عهدة بلا موظف مطابق)" },
                vm.EmployeeCommitmentList.Select(r => r.EmployeeName));
            Assert.Equal(
                new[] { 1_000m, 300m, 200m },
                vm.EmployeeCommitmentList.Select(r => r.TotalCommitment));
            // مجموع الصفوف يطابق الإجمالي الرسمي
            Assert.Equal(vm.TotalCustody,
                vm.EmployeeCommitmentList.Sum(r => r.TotalCommitment));
        }

        [Fact]
        public async Task LoadAsync_AppliesLoaderDataAndRaisesChanges()
        {
            var vm = new EmployeeCommitmentsViewModel(
                () => Task.FromResult(SampleData()));
            var changed = new List<string?>();
            vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            await vm.LoadAsync();

            Assert.False(vm.IsLoading);
            Assert.Equal(3, vm.EmployeeCommitmentList.Count);
            Assert.Contains(nameof(vm.TotalCustody), changed);
            Assert.Contains(nameof(vm.IsLoading), changed);
        }

        [Fact]
        public async Task LoadAsync_FailurePropagatesAndClearsLoading()
        {
            var vm = new EmployeeCommitmentsViewModel(
                () => throw new InvalidOperationException("فشل جلب"));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => vm.LoadAsync());
            Assert.False(vm.IsLoading);
            Assert.Empty(vm.EmployeeCommitmentList);
        }

        [Fact]
        public void ViewModel_GuardsNullLoaderAndData()
        {
            Assert.Throws<ArgumentNullException>(
                () => new EmployeeCommitmentsViewModel(null!));
            var vm = new EmployeeCommitmentsViewModel(
                () => Task.FromResult(SampleData()));
            Assert.Throws<ArgumentNullException>(() => vm.Apply(null!));
        }

        // ---------- تفكيك الشاشات الكبيرة وتبنّيها ----------

        private static List<string> ScreenParts(
            string dir, string pattern) =>
            Directory.GetFiles(
                    Path.Combine(RepoRoot(), dir), pattern)
                .OrderBy(f => f, StringComparer.Ordinal).ToList();

        private static string Concat(IEnumerable<string> files) =>
            string.Concat(files.Select(File.ReadAllText));

        [Theory]
        [InlineData("", "AccountsContent*.cs", 12,
            "partial class AccountsContent")]
        [InlineData("", "AIChatPage*.cs", 8,
            "partial class AIChatPage")]
        [InlineData("", "PurchaseInvoicesContent*.cs", 9,
            "partial class PurchaseInvoicesContent")]
        [InlineData("Views", "BackupRestoreWindow*.cs", 6,
            "partial class BackupRestoreWindow")]
        [InlineData("", "App.*.cs", 7, "partial class App")]
        [InlineData("", "AppDbContext*.cs", 7,
            "partial class AppDbContext")]
        // موجة ليلية 2026-12-26/27: أكبر ثلاث شاشات متبقية،
        // والخدمات الثلاث الخارجة من ملفاتها إلى Services
        [InlineData("", "ExcelFilesPage*.cs", 2,
            "partial class ExcelFilesPageContent")]
        [InlineData("", "OfficeAccountsContent*.cs", 5,
            "partial class OfficeAccountsContent")]
        [InlineData("", "ProfessionalContractsPage*.cs", 4,
            "partial class ProfessionalContractsPage")]
        [InlineData("Services", "ClientTemplateFiles*.cs", 4,
            "partial class ClientTemplateFiles")]
        [InlineData("Services",
            "ProfessionalContractDocumentBuilder*.cs", 2,
            "partial class ProfessionalContractDocumentBuilder")]
        public void SplitScreens_PartsExistAndStayUnder500Lines(
            string dir, string pattern, int expectedParts,
            string partialDecl)
        {
            var parts = ScreenParts(dir, pattern);
            Assert.Equal(expectedParts, parts.Count);
            foreach (string part in parts)
            {
                int lines = File.ReadAllLines(part).Length;
                Assert.True(lines <= 500,
                    $"{Path.GetFileName(part)}: {lines} سطرًا > 500");
            }
            Assert.Contains(partialDecl, Concat(parts));
        }

        [Fact]
        public void SplitScreens_NoDirectMessageBoxAnywhere()
        {
            // 153 + 52 نداءً نُقلت إلى AppDialogs.Show بنفس الوسائط
            string all = Concat(ScreenParts("", "AccountsContent*.cs"))
                + Concat(ScreenParts("", "AIChatPage*.cs"))
                + Concat(ScreenParts("", "PurchaseInvoicesContent*.cs"))
                + Concat(ScreenParts("Views", "BackupRestoreWindow*.cs"))
                + Concat(ScreenParts("", "App.*.cs"))
                + Concat(ScreenParts("", "ExcelFilesPage*.cs"))
                + Concat(ScreenParts("", "OfficeAccountsContent*.cs"))
                + Concat(ScreenParts("",
                    "ProfessionalContractsPage*.cs"));
            Assert.DoesNotContain("MessageBox.Show", all);
            Assert.Contains("AppDialogs.Show", all);
        }

        [Fact]
        public void SplitScreens_FactoryAdoptedExceptAppStartup()
        {
            const string factory =
                "AppDbContextFactory.Default.CreateDbContext()";
            Assert.Contains(factory,
                Concat(ScreenParts("", "AccountsContent*.cs")));
            Assert.Contains(factory,
                Concat(ScreenParts("", "AIChatPage*.cs")));
            Assert.Contains(factory,
                Concat(ScreenParts("", "PurchaseInvoicesContent*.cs")));
            Assert.Contains(factory,
                Concat(ScreenParts("Views", "BackupRestoreWindow*.cs")));
            Assert.Contains(factory,
                Concat(ScreenParts("", "ExcelFilesPage*.cs")));
            Assert.Contains(factory,
                Concat(ScreenParts("", "OfficeAccountsContent*.cs")));
            Assert.Contains(factory, Concat(ScreenParts("",
                "ProfessionalContractsPage*.cs")));
            foreach (string pattern in new[]
                     {
                         "AccountsContent*.cs", "AIChatPage*.cs",
                         "PurchaseInvoicesContent*.cs",
                         "ExcelFilesPage*.cs",
                         "OfficeAccountsContent*.cs",
                         "ProfessionalContractsPage*.cs"
                     })
                Assert.DoesNotContain("new AppDbContext",
                    Concat(ScreenParts("", pattern)));
            Assert.DoesNotContain("new AppDbContext",
                Concat(ScreenParts("Views", "BackupRestoreWindow*.cs")));
            // استثناءات App الثلاثة مقصودة وموثقة عند مواقعها:
            // المصنع يفوض لمدير السياق الذي يشغّل تحويل العقد
            // القديم مرة واحدة، فلا يصح قبل النسخة الاحتياطية
            // قبل الترحيل ولا أثناء نسخ البدء/الخروج اليومية
            string app = Concat(ScreenParts("", "App.*.cs"));
            Assert.Equal(3, app.Split(
                new[] { "new AppDbContext" },
                StringSplitOptions.None).Length - 1);
        }

        [Fact]
        public void AccountsAndPurchase_HostsDelegateToViewModels()
        {
            string accounts =
                Concat(ScreenParts("", "AccountsContent*.cs"));
            Assert.Contains("AccountsViewModel _viewModel", accounts);
            Assert.Contains("_viewModel.ApplyBalances(", accounts);
            Assert.Contains("_viewModel.ApplyTransactionSearch(",
                accounts);
            Assert.DoesNotContain("_allClientTransactions", accounts);
            Assert.DoesNotContain("_statementExportBusy", accounts);

            string purchase =
                Concat(ScreenParts("", "PurchaseInvoicesContent*.cs"));
            Assert.Contains("PurchaseInvoicesViewModel _viewModel",
                purchase);
            // الربط كما كان: المضيف DataContext وخصائصه تمرّر
            // لنموذج العرض وتعيد رفع تغيّره
            Assert.Contains("DataContext = this", purchase);
            Assert.Contains("_viewModel.PropertyChanged +=", purchase);
            Assert.Contains("get => _viewModel.PurchaseInvoices",
                purchase);
            Assert.DoesNotContain("_allPurchaseInvoices", purchase);
        }

        // ---------- سلوك نموذج عرض الحسابات ----------

        [Fact]
        public void AccountsViewModel_ApplyBalancesKeepsLegacyMath()
        {
            var vm = new AccountsViewModel();
            vm.ApplyBalances(10_000m, 6_000m, 500m);
            Assert.Equal(10_000m, vm.TotalIncome);
            Assert.Equal(6_500m, vm.TotalExpense);
            Assert.Equal(3_500m, vm.RemainingBalance);
            Assert.True(vm.HasSupervisionFeesNote);
            Assert.Contains("500", vm.SupervisionFeesNote);

            vm.ApplyBalances(1_000m, 400m, 0m);
            Assert.Equal(600m, vm.RemainingBalance);
            Assert.False(vm.HasSupervisionFeesNote);
            Assert.Null(vm.SupervisionFeesNote);
        }

        [Fact]
        public void AccountsViewModel_SearchFiltersAndClearEmpties()
        {
            var vm = new AccountsViewModel();
            vm.AllClientTransactions.AddRange(new[]
            {
                new Transaction
                {
                    Item = "أسمنت", Amount = 100m,
                    Date = new DateTime(2026, 12, 1)
                },
                new Transaction
                {
                    Item = "حديد", Amount = 200m,
                    Date = new DateTime(2026, 12, 2)
                },
            });
            vm.ApplyBalances(300m, 0m, 0m);

            int shown = vm.ApplyTransactionSearch(
                "أسمنت", _ => "مصروف");
            Assert.Equal(1, shown);
            Assert.Equal("أسمنت",
                vm.CurrentClientTransactions[0].Item);
            // البحث عرض فقط: الأرصدة لا تتأثر
            Assert.Equal(300m, vm.RemainingBalance);

            Assert.Equal(2, vm.ApplyTransactionSearch(
                "", _ => "مصروف"));
            vm.ClearClientData();
            Assert.Empty(vm.AllClientTransactions);
            Assert.Empty(vm.CurrentClientTransactions);
            Assert.Equal(0m, vm.TotalIncome);
            Assert.Equal(0m, vm.RemainingBalance);
        }

        // ---------- سلوك نموذج عرض فواتير الشراء ----------

        [Fact]
        public void PurchaseViewModel_PayerOptionsKeepLegacyText()
        {
            var vm = new PurchaseInvoicesViewModel();
            Assert.Equal(3, vm.PayerOptions.Count);
            Assert.Equal(PurchaseInvoicePayer.Office,
                vm.PayerOptions[0].Value);
            Assert.Contains("المكتب يدفع للمورد",
                vm.PayerOptions[0].Display);
            Assert.Equal(PurchaseInvoicePayer.ClientDirectPaid,
                vm.PayerOptions[1].Value);
            Assert.Equal(PurchaseInvoicePayer.ClientDirectPayable,
                vm.PayerOptions[2].Value);
            Assert.False(vm.IsEditable);
            Assert.False(vm.IsSavable);
        }

        [Fact]
        public void PurchaseViewModel_SearchFiltersInPlace()
        {
            var vm = new PurchaseInvoicesViewModel();
            var shown = vm.PurchaseInvoices;
            vm.AllPurchaseInvoices.AddRange(new[]
            {
                new PurchaseInvoice
                {
                    InvoiceNumber = "INV-1", TotalAmount = 100m,
                    InvoiceDate = new DateTime(2026, 12, 1)
                },
                new PurchaseInvoice
                {
                    InvoiceNumber = "INV-2", TotalAmount = 200m,
                    InvoiceDate = new DateTime(2026, 12, 2)
                },
            });

            var filtered = vm.ApplyInvoiceSearch("INV-2");
            Assert.Single(filtered);
            Assert.Single(vm.PurchaseInvoices);
            Assert.Equal("INV-2", vm.PurchaseInvoices[0].InvoiceNumber);
            // نفس المجموعة في مكانها حتى لا ينكسر ربط الجدول
            Assert.Same(shown, vm.PurchaseInvoices);

            Assert.Equal(2, vm.ApplyInvoiceSearch("").Count);
            Assert.Equal(2, vm.PurchaseInvoices.Count);
        }
    }
}
