using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SimpleAccountingAppNew.Services.Plan4.Finance;
using SimpleAccountingAppNew.Services.Plan4.Reconciliation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — صفحة الرقابة المالية
    /// (Views/Plan4/FinanceControlContent): التزامات قبل
    /// الفاتورة وأعمار مدينين ودائنين واحتجاز ضمان وتسوية
    /// بنك وخزينة وعهد مع بوابة منع الإقفال، عربية RTL،
    /// برموز الثيم فقط وبلا تظليل صفوف أو ظلال. المصدر
    /// يثبت الربط بالمنطق النقي القائم وبالتشغيل الفعلي
    /// قراءة فقط وبالمدخلات اليدوية المحفوظة دائمًا في
    /// كيانات Plan4 المالية (التسوية وحدها ذاكرية بعد)،
    /// وسيناريو مصطنع يثبت أن مسار الحساب الذي
    /// تناديه الصفحة يغلق بنكًا وخزينة وعهدة معًا.
    /// </summary>
    public class Plan4FinanceUiTests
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

        private static string Xaml() => File.ReadAllText(Path.Combine(
            RepoRoot(), "Views", "Plan4",
            "FinanceControlContent.xaml")).Replace("\r\n", "\n");

        // الصفحة موزعة partials (Procurement): الفحص على
        // مجموعها مع تطبيع فواصل الأسطر قبل نقطة النداء.
        private static string Code() => Regex.Replace(
            (File.ReadAllText(Path.Combine(
                RepoRoot(), "Views", "Plan4",
                "FinanceControlContent.xaml.cs"))
            + File.ReadAllText(Path.Combine(
                RepoRoot(), "Views", "Plan4",
                "FinanceControlContent.Procurement.cs")))
            .Replace("\r\n", "\n"),
            @"(?<=\w)\s*\n\s*(?=\.)", "");

        [Fact]
        public void Page_IsArabicRtlWithFourFinanceTabs()
        {
            string xaml = Xaml();
            XDocument.Parse(xaml); // XAML سليم البنية
            Assert.Contains(
                "x:Class=\"SimpleAccountingAppNew.Views.Plan4." +
                "FinanceControlContent\"", xaml);
            Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
            Assert.Contains(
                "AutomationProperties.AutomationId=" +
                "\"Plan4.FinanceControl\"", xaml);
            foreach (string header in new[]
                     {
                         "الالتزامات قبل الفاتورة",
                         "أعمار المدينين والدائنين",
                         "احتجاز الضمان",
                         "تسوية بنك وخزينة وعهد"
                     })
                Assert.Contains($"Header=\"{header}\"", xaml);
            // صدق النطاق: تشغيل فعلي قراءة فقط ويدوي محفوظ
            // دائمًا، والتسوية محفوظة دائمًا (27/30)، ولا
            // قيود ولا تغيير رصيد قائم.
            Assert.Contains(
                "المدخلات اليدوية المحفوظة دائمًا في كيانات Plan4 المالية",
                xaml);
            Assert.Contains("الإضافة اليدوية تُحفظ قبل ظهورها", xaml);
            Assert.Contains(
                "نطاقات التسوية وحركاتها وحسمها اليدوي محفوظة دائمًا",
                xaml);
            Assert.Contains("لا قيود رسمية ولا تغيير أي رصيد قائم",
                xaml);
            Assert.Contains("بوابة منع الإقفال", xaml);
        }

        [Fact]
        public void Page_UsesThemeTokensOnly_NoShadingNoShadow()
        {
            string xaml = Xaml();
            // لا لون ثابت: لا سداسي ولا اسم لون ويندوز
            Assert.DoesNotMatch(
                new Regex("#[0-9A-Fa-f]{3,8}\\b"), xaml);
            Assert.DoesNotMatch(new Regex(
                "=\"(White|Black|Transparent|Gray|Grey|Red|Green|" +
                "Blue|Yellow|Orange|Purple|Silver|LightGray)\""), xaml);
            Assert.True(
                Regex.Matches(xaml, "DynamicResource Ui").Count >= 20,
                "رموز الثيم هي مصدر الألوان الوحيد في الصفحة");
            // بلا تظليل: الصف والبديل بنفس سطح الثيم،
            // ولا ظل ولا تأثير ولا سطح بديل/ناعم/مرور/تحديد
            Assert.Contains(
                "Property=\"RowBackground\" " +
                "Value=\"{DynamicResource UiSurfaceBrush}\"", xaml);
            Assert.Contains(
                "Property=\"AlternatingRowBackground\" " +
                "Value=\"{DynamicResource UiSurfaceBrush}\"", xaml);
            foreach (string forbidden in new[]
                     {
                         "DropShadow", "Effect=", "UiSurfaceAltBrush",
                         "UiHoverBrush", "UiSelectedBrush", "SoftBrush",
                         "Opacity="
                     })
                Assert.DoesNotContain(forbidden, xaml);
        }

        [Fact]
        public void CodeBehind_BindsExistingLogic_WithPersistentManualInputs()
        {
            string code = Code();
            foreach (string call in new[]
                     {
                         "Plan4CommitmentLedger.Summarize",
                         "Plan4CommitmentLedger.Calculate",
                         "Plan4AgingReport.Build",
                         "Plan4RetentionLedger.Summarize",
                         "Plan4RetentionLedger.Calculate",
                         "DeterministicReconciliationLogic.ReconcileAll",
                         "ReconciliationCloseGate.Evaluate",
                         "ManualReconciliationPair",
                         "ReconciliationScopeKind.Bank",
                         "ReconciliationScopeKind.Treasury",
                         "ReconciliationScopeKind.Custody",
                         "Plan4AgingBasis.DueDate",
                         "Plan4AgingBasis.InvoiceDate",
                         "LoadFinanceInputs",
                         "LoadReconciliationRequests"
                     })
                Assert.Contains(call, code);
            // ربط حقيقي: تحميل تشغيلي عند الفتح قراءة فقط
            // عبر المحوّل، ويدوي يُحفظ/يُحذف دائمًا في
            // كيانات Plan4 المالية الثلاثة عبر AppDbContext.
            foreach (string persisted in new[]
                     {
                         "FinanceOperationalAdapter.Build",
                         "LoadFromDatabase()",
                         "AppDbContextFactory.Default.CreateDbContext()",
                         "PersistManualCommitment",
                         "PersistManualOpenItem",
                         "PersistManualRetention",
                         "Plan4FinanceCommitmentEntity",
                         "Plan4FinanceOpenItemEntity",
                         "Plan4FinanceRetentionEntity",
                         "SaveChanges"
                     })
                Assert.Contains(persisted, code);
            Assert.DoesNotContain("MessageBox.Show", code);
        }

        [Fact]
        public void EveryXamlHandlerAndBindingExistsInCodeBehind()
        {
            string xaml = Xaml();
            string code = Code();
            foreach (Match handler in Regex.Matches(
                         xaml, "(?:Click|SelectionChanged)=\"(\\w+)\""))
                Assert.Contains($"void {handler.Groups[1].Value}(", code);
            foreach (Match binding in Regex.Matches(
                         xaml, "Binding=\"\\{Binding (\\w+)\\}\""))
                Assert.Matches(
                    new Regex($@"\b{binding.Groups[1].Value}\b"), code);
            foreach (Match name in Regex.Matches(
                         xaml, "x:Name=\"(\\w+)\""))
                Assert.Matches(
                    new Regex($@"\b{name.Groups[1].Value}\b"), code);
        }

        [Fact]
        public void PageComputePath_CommitmentsAgingRetentionAndCloseGate()
        {
            var asOf = new DateOnly(2026, 12, 31);

            Plan4CommitmentResult commitments =
                Plan4CommitmentLedger.Summarize(new[]
                {
                    new Plan4CommitmentInput
                    {
                        Id = "PO-1", PartyName = "مورد",
                        Direction = Plan4FinanceDirection.Payable,
                        Currency = "EGP", CommittedAmount = 1000m,
                        InvoicedAmount = 400m, PaidAmount = 150m
                    }
                });
            Assert.Equal(850m, commitments.Summaries.Single()
                .TotalRemainingObligation);

            Plan4AgingResult aging = Plan4AgingReport.Build(new[]
            {
                new Plan4OpenItemInput
                {
                    Id = "INV-1", PartyName = "عميل",
                    Direction = Plan4FinanceDirection.Receivable,
                    Currency = "EGP",
                    InvoiceDate = new DateOnly(2026, 11, 1),
                    DueDate = new DateOnly(2026, 12, 1),
                    OriginalAmount = 500m, PaidAmount = 100m
                }
            }, asOf);
            Assert.Equal(400m, aging.Summaries.Single().OverdueAmount);
            Assert.Equal(30, aging.Summaries.Single()
                .OldestDaysPastDue);

            Plan4RetentionResult retention =
                Plan4RetentionLedger.Summarize(new[]
                {
                    new Plan4RetentionInput
                    {
                        Id = "RET-1", PartyName = "عميل",
                        Direction = Plan4FinanceDirection.Receivable,
                        Currency = "EGP", WithheldAmount = 200m,
                        ReleasedAmount = 50m, ForfeitedAmount = 0m,
                        ReleaseDueDate = new DateOnly(2026, 12, 15)
                    }
                }, asOf);
            Assert.Equal(150m, retention.Summaries.Single()
                .TotalReleasableNow);
            Assert.Equal(150m, retention.Summaries.Single()
                .TotalOverdueForRelease);

            // بنك وخزينة وعهدة معًا: كل نطاق وحده، وبوابة
            // الإقفال تسمح فقط لأن الدليل حاضر والأرصدة
            // متحقق منها ولا غير مطابق ولا غامض.
            var from = new DateOnly(2026, 12, 1);
            var to = new DateOnly(2026, 12, 31);
            ScopeReconciliationRequest Request(
                ReconciliationScopeKind kind, string scopeId,
                decimal amount) => new(
                    new ReconciliationScope(kind, scopeId), from, to,
                    new[]
                    {
                        new ReconciliationEntry(
                            "L-1", new DateOnly(2026, 12, 10),
                            amount, "REF-1")
                    },
                    new[]
                    {
                        new ReconciliationEntry(
                            "E-1", new DateOnly(2026, 12, 10),
                            amount, "REF-1")
                    },
                    ExternalEvidencePresent: true,
                    OpeningBalance: 1000m,
                    DeclaredClosingBalance: 1000m + amount);
            var requests = new List<ScopeReconciliationRequest>
            {
                Request(ReconciliationScopeKind.Bank, "حساب-1", 300m),
                Request(ReconciliationScopeKind.Treasury,
                    "الخزينة الرئيسية", -200m),
                Request(ReconciliationScopeKind.Custody, "عهدة-1", 50m)
            };
            IReadOnlyList<ScopeReconciliationResult> results =
                DeterministicReconciliationLogic.ReconcileAll(requests);
            Assert.All(results, r => Assert.True(r.IsReconciled));
            ReconciliationCloseDecision decision =
                ReconciliationCloseGate.Evaluate(
                    from, to,
                    requests.Select(r => r.Scope).ToList(), results);
            Assert.True(decision.Allowed);
            Assert.Empty(decision.Blockers);
        }

        [Fact]
        public void CloseGate_BlocksWhenEvidenceMissing()
        {
            // غياب الدليل لا يعني التسوية — نفس ما تعرضه
            // الصفحة في موانع الإقفال.
            var from = new DateOnly(2026, 12, 1);
            var to = new DateOnly(2026, 12, 31);
            var scope = new ReconciliationScope(
                ReconciliationScopeKind.Bank, "حساب-1");
            var request = new ScopeReconciliationRequest(
                scope, from, to,
                Array.Empty<ReconciliationEntry>(),
                Array.Empty<ReconciliationEntry>(),
                ExternalEvidencePresent: false,
                OpeningBalance: null, DeclaredClosingBalance: null);
            IReadOnlyList<ScopeReconciliationResult> results =
                DeterministicReconciliationLogic.ReconcileAll(
                    new[] { request });
            Assert.False(results.Single().IsReconciled);
            ReconciliationCloseDecision decision =
                ReconciliationCloseGate.Evaluate(
                    from, to, new[] { scope }, results);
            Assert.False(decision.Allowed);
            Assert.Contains(decision.Blockers,
                b => b.Code == "MISSING-EVIDENCE");
        }
    }
}
