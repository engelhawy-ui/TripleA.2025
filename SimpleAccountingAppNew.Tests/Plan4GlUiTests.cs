using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.PeriodClose;
using SimpleAccountingAppNew.Services.Plan4.Statements;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — واجهة المحاسبة العامة GL: صفحة عربية RTL مربوطة
    /// بمنطق Plan4 النقي (شجرة، قيد مزدوج، ميزان، قوائم، إقفال
    /// فترة) وبدفتر ظلي محفوظ دائمًا لا رسمي: الشجرة والقيود
    /// الظلية من OperationalShadowAdapter واليدوية والفترات
    /// في كيانات Plan4 GL عبر GlRepository وتُسترجع عند الفتح،
    /// والمثال الجاهز وحده ذاكري موسوم «تجريبي» لا يُحفظ.
    /// ألوانها رموز ثيم فقط، وجداولها بلا تظليل متناوب، ولا
    /// إنشاء لعنصر WPF في الاختبار: فحص مصدر + حساب على
    /// المثال التجريبي نفسه الذي تحمّله الصفحة.
    /// </summary>
    public class Plan4GlUiTests
    {
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string ReadView(string fileName) =>
            File.ReadAllText(Path.Combine(
                FindRepoRoot(), "Views", "Plan4", fileName))
                .Replace("\r\n", "\n");

        private static string Xaml => ReadView("GlContent.xaml");
        private static string Code => ReadView("GlContent.xaml.cs");

        // ---------- شكل الصفحة: عربي RTL وصدق البيانات ----------

        [Fact]
        public void Page_IsArabicRtl_WithPersistentShadowLedgerAndLabeledDemo()
        {
            var xaml = Xaml;
            Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
            Assert.Contains(
                "x:Class=\"SimpleAccountingAppNew.Views.Plan4.GlContent\"",
                xaml);
            Assert.Contains("المحاسبة العامة (GL) — خطة 4", xaml);
            Assert.Contains("x:Name=\"DemoBanner\"", xaml);
            Assert.Contains("Plan4.Gl.DemoBanner", xaml);
            // دفتر ظلي محفوظ دائمًا لا رسمي، والمثال وحده ذاكري.
            Assert.Contains("محفوظة دائمًا في كيانات Plan4 GL", xaml);
            Assert.Contains("ظلي محفوظ لا رسمي", xaml);
            Assert.Contains("المثال الجاهز وحده موسوم «تجريبي»", xaml);
            Assert.Contains("ذاكري لا يُحفظ", xaml);
            // المجالات الخمسة المطلوبة تبويبات ظاهرة
            Assert.Contains("Header=\"شجرة الحسابات\"", xaml);
            Assert.Contains("Header=\"قيد مزدوج\"", xaml);
            Assert.Contains("Header=\"ميزان المراجعة\"", xaml);
            Assert.Contains("Header=\"القوائم المالية\"", xaml);
            Assert.Contains("Header=\"إقفال الفترة\"", xaml);
        }

        [Fact]
        public void Page_UsesThemeTokensOnly_TextBlackLightWhiteDark()
        {
            var xaml = Xaml;
            Assert.DoesNotMatch(
                new Regex("#[0-9A-Fa-f]{3,8}\\b"), xaml);
            var resources = Regex.Matches(
                    xaml, @"\{DynamicResource\s+([A-Za-z0-9_.]+)\}")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();
            Assert.NotEmpty(resources);
            Assert.All(resources,
                key => Assert.StartsWith("Ui", key));
            // النص والخلفية برمزين دلاليين يتبدلان مع الوضع:
            // UiTextBrush أسود في الفاتح وأبيض في الداكن
            Assert.Contains("UiTextBrush", resources);
            Assert.Contains("UiSurfaceBrush", resources);
            Assert.Contains("UiContentBackgroundBrush", resources);
            Assert.Contains("UiWarningSoftBrush", resources);
            Assert.Contains("UiWarningTextBrush", resources);
            Assert.DoesNotContain("Foreground=\"White\"", xaml);
            Assert.DoesNotContain("Foreground=\"Black\"", xaml);
        }

        [Fact]
        public void Tables_HaveNoAlternatingShading()
        {
            var xaml = Xaml;
            // الصف والمتناوب في نمط Plan4Grid بصيغة Setter
            // (Property/Value) أو خاصية مباشرة.
            var row = Regex.Match(xaml,
                @"RowBackground""?\s*(?:Value=)?""\{DynamicResource\s+"
                + @"([A-Za-z0-9_.]+)\}""");
            var alternating = Regex.Match(xaml,
                @"AlternatingRowBackground""?\s*(?:Value=)?"""
                + @"""\{DynamicResource\s+([A-Za-z0-9_.]+)\}""");
            Assert.True(row.Success, "RowBackground برمز ثيم مطلوب");
            Assert.True(alternating.Success,
                "AlternatingRowBackground برمز ثيم مطلوب");
            // نفس الرمز للصف والمتناوب = بلا تظليل في الوضعين
            Assert.Equal(row.Groups[1].Value, alternating.Groups[1].Value);
            Assert.Equal("UiSurfaceBrush", row.Groups[1].Value);
            var grids = Regex.Matches(xaml, @"<DataGrid\s").Count;
            var styled = Regex.Matches(
                xaml, @"Style=""\{StaticResource Plan4Grid\}""").Count;
            Assert.True(grids >= 8, $"جداول الصفحة: {grids}");
            Assert.Equal(grids, styled);
            Assert.Contains(
                "<Setter Property=\"IsReadOnly\" Value=\"True\"/>", xaml);
            Assert.Contains(
                "<Setter Property=\"AutoGenerateColumns\" "
                + "Value=\"False\"/>", xaml);
        }

        // ---------- الربط الفعلي بمنطق Plan4 ----------

        [Fact]
        public void CodeBehind_WiresGlStatementsAndPeriodCloseLogic()
        {
            var code = Code;
            // الشجرة والقيد المزدوج والعكس من Gl
            Assert.Contains("GlChartOfAccounts.DefaultProposedChart()", code);
            Assert.Contains("new GlLedger(_chart)", code);
            Assert.Contains("GlJournalEntry.CreateManual(", code);
            Assert.Contains("draft.Validate(_chart)", code);
            Assert.Contains("_ledger.TryPost(", code);
            Assert.Contains("_ledger.TryReverse(", code);
            Assert.Contains("_ledger.SignedBalance(", code);
            Assert.Contains("_ledger.TrialBalance(", code);
            // الميزان والقوائم من Statements
            Assert.Contains("StatementBuilder.BuildPackage(", code);
            Assert.Contains("StatementBuilder.BuildTrialBalance(", code);
            Assert.Contains("GlStatementAdapter.ToStatementEntries(", code);
            Assert.Contains("ShadowRerunPlanner.Plan(", code);
            // إقفال الفترة من PeriodClose
            Assert.Contains("new Plan4PeriodCloseEngine()", code);
            Assert.Contains("Plan4PeriodCloseChecklist", code);
            Assert.Contains(".BuildStandard(", code);
            Assert.Contains("Plan4PeriodCloseChecklist.Evaluate(", code);
            Assert.Contains("_closeEngine.RegisterPeriod(", code);
            Assert.Contains("_closeEngine.ClosePeriod(", code);
            Assert.Contains("_closeEngine.ReopenPeriod(", code);
            Assert.Contains("_closeEngine.VerifyAllPackages()", code);
            Assert.Contains("_closeEngine.CanPost(", code);
        }

        [Fact]
        public void CodeBehind_PersistsShadowLedgerViaGlRepository()
        {
            var code = Code;
            // حفظ دائم حقيقي عبر المستودع على AppDbContext:
            // شجرة وقيود وفترات تُكتب وتُسترجع عند الفتح،
            // والظلي يُشتق قراءة فقط من بيانات التشغيل.
            foreach (string persisted in new[]
                     {
                         "GlRepository _glRepository",
                         "AppDbContextFactory.Default.CreateDbContext()",
                         "OperationalShadowAdapter.Run(",
                         "LoadOperationalShadow()",
                         "_glRepository.SaveChartAsync(",
                         "_glRepository.ListEntriesAsync(",
                         "_glRepository.SaveEntryAsync(",
                         "_glRepository.ListPeriodsAsync(",
                         "_glRepository.SavePeriodAsync(",
                         "PersistEntryNote(", "PersistPeriodNote("
                     })
                Assert.Contains(persisted, code);
            Assert.DoesNotContain("ShellRoutes", code);
            Assert.DoesNotContain("File.", code);
            // المثال موسوم، والوقائع غير المربوطة لا تُفترض ناجحة
            Assert.Contains("[تجريبي] مثال قيد مزدوج موسوم", code);
            Assert.Contains("إقرار تجريبي موسوم من الصفحة", code);
            Assert.Contains("الدفتر المساعد غير مربوط", code);
            Assert.Contains("TreasuryDifference:", code);
            Assert.Contains("AttestTreasuryCheck.IsChecked == true ? 0m : null",
                code);
        }

        [Fact]
        public void NamedControlsAndHandlers_MatchBetweenXamlAndCode()
        {
            var xaml = Xaml;
            var code = Code;
            var named = Regex.Matches(xaml, @"x:Name=""([A-Za-z0-9_]+)""")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();
            Assert.NotEmpty(named);
            Assert.All(named, name => Assert.Contains(name, code));
            var handlers = Regex.Matches(
                    xaml, @"(?:Click|Checked|Unchecked|SelectionChanged"
                    + @"|SelectedItemChanged)=""([A-Za-z0-9_]+)""")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();
            Assert.NotEmpty(handlers);
            Assert.All(handlers,
                handler => Assert.Contains(handler + "(", code));
        }

        // ---------- منطق المثال التجريبي نفسه الذي تعرضه الصفحة ----------

        private static GlLedger LedgerWithDemoEntry()
        {
            var ledger = new GlLedger(
                GlChartOfAccounts.DefaultProposedChart());
            var demo = GlJournalEntry.CreateManual(
                "GL-0001", new DateOnly(2026, 12, 27),
                "[تجريبي] مثال قيد مزدوج موسوم — لا يمثل عملية حقيقية",
                new[]
                {
                    GlJournalLine.DebitLine("1101", 1000m, memo: "[تجريبي]"),
                    GlJournalLine.DebitLine("5102", 400m,
                        new GlDimensions(CostCenterRef: "المكتب (تجريبي)"),
                        "[تجريبي]"),
                    GlJournalLine.CreditLine("4104", 1400m, memo: "[تجريبي]")
                });
            Assert.True(demo.IsBalanced);
            Assert.True(ledger.TryPost(demo, out _, out var errors),
                string.Join("؛ ", errors));
            return ledger;
        }

        [Fact]
        public void DemoEntry_PostsBalanced_AndStatementsReconcile()
        {
            var ledger = LedgerWithDemoEntry();
            Assert.Equal(0m, ledger.TrialBalance().Values.Sum());
            Assert.Equal(1000m, ledger.SignedBalance("1101"));

            var entries = ledger.Entries.Select(e => new StatementEntryDto(
                e.Id,
                e.Date.ToDateTime(TimeOnly.MinValue),
                e.Lines.Select(l => new StatementLineDto(
                    l.AccountCode,
                    ledger.Chart.Find(l.AccountCode)!.NameAr,
                    l.AccountCode switch
                    {
                        "1101" => StatementAccountCategory.Asset,
                        "4104" => StatementAccountCategory.Revenue,
                        _ => StatementAccountCategory.OperatingExpense
                    },
                    l.Debit, l.Credit)).ToList(),
                StatementEntryStatus.Posted,
                IsClosing: false)).ToList();
            var package = StatementBuilder.BuildPackage(
                entries,
                new StatementPeriod(
                    new DateTime(2026, 12, 1), new DateTime(2026, 12, 27)));
            Assert.True(package.TrialBalance.IsBalanced);
            Assert.Equal(1400m, package.IncomeStatement.TotalRevenue);
            Assert.Equal(400m,
                package.IncomeStatement.TotalOperatingExpense);
            Assert.Equal(1000m, package.IncomeStatement.NetProfit);
            Assert.True(package.FinancialPosition.IsBalanced);
            Assert.Equal(1000m,
                package.FinancialPosition.UnclosedPeriodResult);
            Assert.True(package.IsReconciled);
        }

        [Fact]
        public void ManualEntry_OnControlOrGroupOrUnbalanced_IsRejected()
        {
            var chart = GlChartOfAccounts.DefaultProposedChart();
            var ledger = new GlLedger(chart);
            var date = new DateOnly(2026, 12, 27);

            var onControl = GlJournalEntry.CreateManual(
                "GL-C", date, "يدوي على رقابي",
                new[]
                {
                    GlJournalLine.DebitLine("1103", 100m,
                        new GlDimensions(
                            ProjectRef: "قطعة تجريبية",
                            ClientRef: "عميل تجريبي")),
                    GlJournalLine.CreditLine("4104", 100m)
                });
            Assert.False(ledger.TryPost(onControl, out _, out var controlErrors));
            Assert.Contains(controlErrors, e => e.Contains("رقابي"));

            var onGroup = GlJournalEntry.CreateManual(
                "GL-G", date, "يدوي على تجميعي",
                new[]
                {
                    GlJournalLine.DebitLine("11", 100m),
                    GlJournalLine.CreditLine("4104", 100m)
                });
            Assert.False(ledger.TryPost(onGroup, out _, out var groupErrors));
            Assert.Contains(groupErrors, e => e.Contains("تجميعي"));

            var unbalanced = GlJournalEntry.CreateManual(
                "GL-U", date, "غير متوازن",
                new[]
                {
                    GlJournalLine.DebitLine("1101", 100m),
                    GlJournalLine.CreditLine("4104", 90m)
                });
            Assert.False(unbalanced.IsBalanced);
            Assert.False(ledger.TryPost(unbalanced, out _, out var balanceErrors));
            Assert.Contains(balanceErrors, e => e.Contains("غير متوازن"));
            Assert.Empty(ledger.Entries);
        }

        [Fact]
        public void PeriodClose_UnattestedFactsBlock_AttestedDemoClosesAndReopens()
        {
            var ledger = LedgerWithDemoEntry();
            var period = new Plan4PeriodId(2026, 12);
            var trial = StatementBuilder.BuildTrialBalance(
                ledger.Entries.Select(e => new StatementEntryDto(
                    e.Id,
                    e.Date.ToDateTime(TimeOnly.MinValue),
                    e.Lines.Select(l => new StatementLineDto(
                        l.AccountCode,
                        ledger.Chart.Find(l.AccountCode)!.NameAr,
                        StatementAccountCategory.Asset,
                        l.Debit, l.Credit)).ToList())).ToList(),
                new DateTime(2026, 12, 31));
            var balances = trial.Rows
                .Where(r => r.DebitBalance > 0m || r.CreditBalance > 0m)
                .Select(r => new Plan4PeriodBalanceLine(
                    r.AccountCode, r.AccountName,
                    r.DebitBalance, r.CreditBalance))
                .ToList();
            var at = new DateTimeOffset(2026, 12, 27, 12, 0, 0,
                TimeSpan.FromHours(2));

            // بلا إقرار: جرد الخزينة معلق والنسخة الاحتياطية فاشلة
            var unattested = Plan4PeriodCloseChecklist.BuildStandard(
                new Plan4PeriodCloseFacts(
                    trial.TotalDebitBalances, trial.TotalCreditBalances,
                    TreasuryDifference: null, BankDifference: null,
                    ClientSubledgerDifference: 0m,
                    SupplierSubledgerDifference: 0m,
                    UnpostedDraftCount: 0,
                    DuplicateDocumentNumberCount: 0,
                    FutureDatedEntryCount: 0,
                    BackupTaken: false),
                "مستخدم تجريبي", at);
            var blocked = Plan4PeriodCloseChecklist.Evaluate(unattested);
            Assert.False(blocked.IsComplete);
            Assert.NotEmpty(blocked.Blockers);

            // بإقرار تجريبي موسوم تمر القائمة ويُقفل بحزمة مجمدة
            var attested = Plan4PeriodCloseChecklist.BuildStandard(
                new Plan4PeriodCloseFacts(
                    trial.TotalDebitBalances, trial.TotalCreditBalances,
                    TreasuryDifference: 0m, BankDifference: null,
                    ClientSubledgerDifference: 0m,
                    SupplierSubledgerDifference: 0m,
                    UnpostedDraftCount: 0,
                    DuplicateDocumentNumberCount: 0,
                    FutureDatedEntryCount: 0,
                    BackupTaken: true),
                "مستخدم تجريبي", at);
            Assert.True(
                Plan4PeriodCloseChecklist.Evaluate(attested).IsComplete);

            var engine = new Plan4PeriodCloseEngine();
            Assert.True(engine.RegisterPeriod(
                period, "مستخدم تجريبي", at).Success);
            var closed = engine.ClosePeriod(
                period, attested, balances, "مستخدم تجريبي", at);
            Assert.True(closed.Success,
                string.Join("؛ ", closed.Errors));
            Assert.NotNull(closed.Package);
            Assert.True(closed.Package!.Verify());
            Assert.False(engine.CanPost(period));
            Assert.True(engine.VerifyAllPackages().Success);

            // لا اعتماد ذاتي لإعادة الفتح، وبمعتمِد آخر تمر
            Assert.False(engine.ReopenPeriod(
                period, "تصحيح تجريبي موثق",
                "طالب تجريبي", "طالب تجريبي", at).Success);
            var reopened = engine.ReopenPeriod(
                period, "تصحيح تجريبي موثق",
                "طالب تجريبي", "معتمد تجريبي", at);
            Assert.True(reopened.Success,
                string.Join("؛ ", reopened.Errors));
            Assert.True(engine.CanPost(period));
            Assert.Single(engine.PackagesOf(period));
        }
    }
}
