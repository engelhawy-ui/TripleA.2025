using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.AccountingBridge;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// موجة ليل محاسبة/أمان/واجهة: شاشة دفتر ظلّي/إقفال
    /// قراءة فقط، مرساة تدقيق خارجية، تعميم مسودات/إدخال.
    /// بيانات اصطناعية ومسح مصدر فقط — لا بناء ولا قاعدة حية.
    /// </summary>
    public class NightAccountingSecurityUiTests
    {
        private static readonly DateTime Jan15 = new(2026, 1, 15);
        private static readonly DateTime Jan31 = new(2026, 1, 31);

        private static string Root()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Source(string relative) =>
            File.ReadAllText(Path.Combine(Root(), relative));

        private static TreasuryTransaction Move(
            int id, TransactionType type, decimal amount,
            string? from, string? to) => new()
            {
                Id = id, Type = type, Amount = amount,
                FromAccount = from, ToAccount = to,
                Date = Jan15, Description = $"حركة {id}",
            };

        // ---------- الدفتر الظلّي والإقفال ----------

        [Fact]
        public void ShadowScreen_ExactMatch_BalancedTrial_ClosingPreview()
        {
            var movements = new[]
            {
                Move(1, TransactionType.CustomerPayment, 30_000m, "عميل", "كاش"),
                Move(2, TransactionType.OfficeExpense, 1_500m, "كاش", "مصروف"),
                Move(3, TransactionType.Transfer, 5_000m, "كاش", "محفظة"),
            };
            var model = ShadowLedgerScreenLogic.Build(movements, Jan31);

            Assert.True(model.Reconciliation.IsExactMatch);
            Assert.Equal(28_500m, model.Reconciliation.OfficialBalance);
            Assert.Equal(model.Reconciliation.OfficialBalance,
                model.Reconciliation.ShadowLedgerBalance);
            Assert.Contains("متوازن", model.TrialBalanceTotalsText);
            Assert.Contains(model.TrialBalanceRows,
                r => r.Code == "1101" && r.BalanceText.Contains("23,500.00"));
            Assert.Contains(model.AccountBalanceRows,
                r => r.Code == "1108"); // المحفظة
            // معاينة إقفال مصروف 5107 إلى أرباح مرحلة، مسودة فقط
            Assert.Contains(model.ClosingPreviewRows,
                r => r.Code == "5107" && r.CreditText == "1,500.00");
            Assert.Contains(model.ClosingPreviewRows,
                r => r.Code == "3102" && r.DebitText == "1,500.00");
            Assert.Empty(model.UnmappedArabic);
            Assert.All(model.WarningsArabic,
                w => Assert.False(string.IsNullOrWhiteSpace(w)));
            // أصل الحركات لم يتغير
            Assert.Equal(30_000m, movements[0].Amount);
        }

        [Fact]
        public void ShadowScreen_Unmapped_BlocksClosing_ExplainedDifference()
        {
            var movements = new[]
            {
                Move(1, TransactionType.CustomerPayment, 10_000m, "عميل", "كاش"),
                // إيداع بلا مقابل مقرَّر في الخريطة المقترحة
                Move(2, TransactionType.Deposit, 4_000m, "خارجي", "كاش"),
            };
            var model = ShadowLedgerScreenLogic.Build(movements, Jan31);

            Assert.Single(model.UnmappedArabic);
            Assert.True(model.Reconciliation.IsFullyExplained);
            Assert.False(model.Reconciliation.IsExactMatch);
            Assert.Contains(model.ClosingBlockersArabic,
                b => b.Contains("غير مربوطة"));
        }

        [Fact]
        public void ShadowLedgerLines_RunningBalanceInNormalOrder()
        {
            var movements = new[]
            {
                Move(1, TransactionType.CustomerPayment, 10_000m, "عميل", "كاش"),
                Move(2, TransactionType.OfficeExpense, 2_500m, "كاش", "مصروف"),
            };
            var lines = ShadowLedgerScreenLogic.LedgerLines(
                movements, "1101", Jan31);
            Assert.Equal(2, lines.Count);
            Assert.Contains("10,000.00", lines[0].RunningText);
            Assert.Contains("7,500.00", lines[1].RunningText);
            Assert.Throws<ArgumentException>(() =>
                ShadowLedgerScreenLogic.LedgerLines(
                    movements, "9999", Jan31));
        }

        [Fact]
        public void ShadowRoute_HiddenDualPermission_FactoryWired_ReadOnly()
        {
            var route = ShellRouteRegistry.Find(ShellRoutes.ShadowLedger);
            Assert.NotNull(route);
            Assert.False(route!.ShowInSidebar);
            Assert.Equal(AppPermission.ViewReports, route.Permission);
            Assert.Equal(AppPermission.ViewFinancialRecords,
                route.AdditionalPermission);

            string factory = Source("Services/Navigation/ShellRouteFactory.cs");
            Assert.Contains("new ShadowLedgerContent()", factory);
            Assert.Contains(
                "ShadowLedgerContent => ShellRoutes.ShadowLedger", factory);

            string screen = Source(
                "Views/Accounting/ShadowLedgerContent.xaml.cs");
            Assert.Contains("AsNoTracking()", screen);
            Assert.Contains("CanViewShadowLedger", screen);
            Assert.DoesNotContain("SaveChanges", screen);
            Assert.DoesNotContain(".Add(", screen);
            Assert.DoesNotContain(".Remove(", screen);
            string xaml = Source("Views/Accounting/ShadowLedgerContent.xaml");
            Assert.Contains("قراءة فقط", xaml);
            Assert.Contains("مسودة لا تُحفظ", xaml);
            Assert.DoesNotContain("Content=\"حفظ\"", xaml);
            Assert.DoesNotContain("Content=\"ترحيل\"", xaml);
        }

        // ---------- مرساة التدقيق الخارجية ----------

        private static string Hash(char c) => new(c, 64);

        private static AuditChainSnapshot Snapshot(
            string chain, string device, string segment,
            params (long Seq, char HashChar)[] entries)
        {
            var bySeq = entries.ToDictionary(
                e => e.Seq, e => Hash(e.HashChar));
            long head = bySeq.Count == 0 ? 0 : bySeq.Keys.Max();
            return new AuditChainSnapshot(
                chain, device, segment, bySeq, head,
                head > 0 ? bySeq[head] : string.Empty);
        }

        private static AuditAnchorDocument Anchor() =>
            AuditExternalAnchor.Build(new[]
            {
                Snapshot(AuditExternalAnchor.ChainData, "dev1", "seg1",
                    (1, 'a'), (2, 'b')),
                Snapshot(AuditExternalAnchor.ChainExport, "", "",
                    (1, 'c')),
            }, new DateTime(2026, 1, 31, 0, 0, 0, DateTimeKind.Utc),
                "OFFICE-PC");

        [Fact]
        public void Anchor_RoundTrip_AdvanceOk_NewSegmentAnnounced()
        {
            var anchor = Anchor();
            Assert.True(AuditExternalAnchor.TryParse(
                AuditExternalAnchor.Serialize(anchor),
                out var parsed, out string error), error);
            Assert.Equal(anchor.Digest, parsed!.Digest);

            var current = new[]
            {
                Snapshot(AuditExternalAnchor.ChainData, "dev1", "seg1",
                    (1, 'a'), (2, 'b'), (3, 'd')),
                Snapshot(AuditExternalAnchor.ChainExport, "", "",
                    (1, 'c'), (2, 'e')),
                Snapshot(AuditExternalAnchor.ChainDevice, "dev1", "seg2",
                    (1, 'f')),
            };
            var result = AuditExternalAnchor.Verify(parsed, current);
            Assert.True(result.Ok, string.Join(" | ", result.LinesArabic));
            Assert.Contains(result.LinesArabic,
                l => l.Contains("تقدمت إلى 3"));
            Assert.Contains(result.LinesArabic,
                l => l.Contains("ليست في المرساة"));
        }

        [Fact]
        public void Anchor_RollbackForkMissing_AllFail()
        {
            var anchor = Anchor();

            var rollback = AuditExternalAnchor.Verify(anchor, new[]
            {
                Snapshot(AuditExternalAnchor.ChainData, "dev1", "seg1",
                    (1, 'a')),
                Snapshot(AuditExternalAnchor.ChainExport, "", "",
                    (1, 'c')),
            });
            Assert.False(rollback.Ok);
            Assert.Contains(rollback.LinesArabic,
                l => l.Contains("رجعت للخلف"));

            var fork = AuditExternalAnchor.Verify(anchor, new[]
            {
                Snapshot(AuditExternalAnchor.ChainData, "dev1", "seg1",
                    (1, 'a'), (2, 'z')),
                Snapshot(AuditExternalAnchor.ChainExport, "", "",
                    (1, 'c')),
            });
            Assert.False(fork.Ok);
            Assert.Contains(fork.LinesArabic,
                l => l.Contains("مختلفة"));

            var missing = AuditExternalAnchor.Verify(anchor, new[]
            {
                Snapshot(AuditExternalAnchor.ChainExport, "", "",
                    (1, 'c')),
            });
            Assert.False(missing.Ok);
            Assert.Contains(missing.LinesArabic,
                l => l.Contains("غائبة كليًا"));
        }

        [Fact]
        public void Anchor_TamperedOrCorrupt_RejectedExplicitly()
        {
            string json = AuditExternalAnchor.Serialize(Anchor());
            string tampered = json.Replace(Hash('b'), Hash('z'));
            Assert.False(AuditExternalAnchor.TryParse(
                tampered, out _, out string error));
            Assert.Contains("بصمة وثيقة المرساة", error);

            Assert.False(AuditExternalAnchor.TryParse(
                "{ليس json", out _, out _));
            Assert.False(AuditExternalAnchor.TryParse(
                "", out _, out _));
            Assert.False(AuditExternalAnchor.TryParse(
                json.Replace("\"Version\": 1", "\"Version\": 99"),
                out _, out string versionError));
            Assert.Contains("غير معروف", versionError);
        }

        [Fact]
        public void AnchorUi_ExportAndVerifyWiredInAuditTrail()
        {
            string xaml = Source("Views/AuditTrailWindowContent.xaml");
            Assert.Contains("ExportAnchorButton_Click", xaml);
            Assert.Contains("VerifyAnchorButton_Click", xaml);
            string code = Source("Views/AuditTrailWindow.xaml.cs");
            Assert.Contains("AuditExternalAnchor.CollectCurrent", code);
            Assert.Contains("AuditAnchorExported", code);
            Assert.Contains("خارج هذا الجهاز", code);
        }

        // ---------- تعميم المسودات والإدخال ----------

        [Theory]
        [InlineData("ChargeTotalBox")]
        [InlineData("DownPaymentTextBox")]
        [InlineData("AdvanceRecoveryBox")]
        [InlineData("txtBasketTotal")]
        [InlineData("TotalFeesTextBox")]
        public void ArabicInput_NewAmountNamesClassified(string name) =>
            Assert.Equal(ArabicInputKind.Amount,
                ArabicInputLogic.Classify(name, null));

        [Theory]
        [InlineData("ChargeTitleBox")]
        [InlineData("CurrentStatusTextBox")]
        [InlineData("PlaceholderValueTextBox")]
        [InlineData("DescriptionTextBox")]
        public void ArabicInput_TextNamesNotAmount(string name) =>
            Assert.Equal(ArabicInputKind.Text,
                ArabicInputLogic.Classify(name, null));

        [Theory]
        [InlineData("٥", "", true)]
        [InlineData("٫", "١٢", true)]
        [InlineData(",", "12", true)]
        [InlineData(".", "12.5", false)]
        [InlineData("٫", "12.5", false)]
        [InlineData("أ", "", false)]
        [InlineData("-", "", false)]
        public void AmountKeystroke_ArabicDigitsAndOneSeparator(
            string typed, string current, bool expected) =>
            Assert.Equal(expected,
                ArabicInputLogic.IsAmountKeystroke(typed, current));

        [Fact]
        public void Drafts_GeneralizedToEditAndSiteExpense_ComboRestoreFixed()
        {
            string autosave = Source("Views/Ui/FormDraftAutosave.cs");
            Assert.Contains("AttachToWindow", autosave);
            Assert.Contains("SelectedValueText", autosave);
            Assert.Contains("DialogResult == true", autosave);

            string edit = Source("EditTransactionWindow.xaml.cs");
            Assert.Contains("AttachToWindow", edit);
            Assert.Contains("transaction-{transaction.ID}", edit);
            Assert.Contains("IsAmountKeystroke", edit);

            string expense = Source(
                "Views/SiteManagement/SiteExpenseWindow.xaml.cs");
            Assert.Contains("AttachToWindow", expense);
            Assert.Contains("expense-{_editing.Id}", expense);
            Assert.Contains("_attachDraft();", expense);

            string direct = Source("Views/DirectMoneyWindowBase.cs");
            Assert.Contains("IsAmountKeystroke", direct);
        }
    }
}
