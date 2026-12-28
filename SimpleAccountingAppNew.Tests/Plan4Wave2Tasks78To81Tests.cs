using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موجة ثانية مهام 78–81 (2026-12-28): حراس
    /// مصدر لما نُفذ فعلًا، لا ادعاء إغلاق كامل.
    /// 79: SQL الخام محصور في RawSqlGateway، والمعالجات
    /// المحوَّلة async Task عبر SafeWindowOps.Observe.
    /// 80: ختم القاعدة غير موصول إنتاجيًا حتى قرار البوابة
    /// الموثق (لا مستدعي إنتاجي صامت).
    /// 81: الفهارس المغطية الثلاثة في النموذج والترحيل
    /// الإضافي والسنابشوت بأسمائها نفسها.
    /// </summary>
    public class Plan4Wave2Tasks78To81Tests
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

        private static List<string> ProdCs(string root) =>
            Directory.EnumerateFiles(root, "*.cs",
                    SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(root, p)
                    .Replace('\\', '/'))
                .Where(p => !p.StartsWith("Migrations/")
                    && !p.StartsWith("SimpleAccountingAppNew.Tests/")
                    && !p.StartsWith("Installer/")
                    && !p.StartsWith("tools/")
                    && !p.StartsWith("PortalHost/")
                    && !p.StartsWith("PortalHost.Tests/")
                    && !p.StartsWith("obj/") && !p.StartsWith("bin/")
                    && !p.Contains("/obj/") && !p.Contains("/bin/"))
                .ToList();

        private static string Text(string root, string rel) =>
            File.ReadAllText(Path.Combine(root, rel));

        [Fact]
        public void RawSql_OnlyThroughGateway()
        {
            string root = FindRepoRoot();
            foreach (string p in ProdCs(root))
            {
                int hits = Regex.Matches(Text(root, p),
                    @"FromSql|ExecuteSql").Count;
                if (p == "Services/RawSqlGateway.cs")
                    Assert.Equal(2, hits);
                else
                    Assert.True(hits == 0,
                        $"{p}: SQL خام خارج RawSqlGateway ({hits})");
            }
            // المواقع الأربعة المشروعة تمر بالبوابة بنصوصها.
            Assert.Contains("RawSqlGateway.Run(context,",
                Text(root, "Services/CashFlowForecastService.cs"));
            Assert.Contains("RawSqlGateway.Run(db,",
                Text(root, "Services/DefaultDataSeeder.cs"));
            Assert.Contains("RawSqlGateway.RunAsync(db,",
                Text(root, "Services/Plan4/Portal/EfPortalStore.cs"));
            Assert.Contains("RawSqlGateway.Run(db,",
                Text(root,
                    "Views/Shell/ShellWindow.02DialogsTopMenu.cs"));
        }

        [Fact]
        public void ConvertedHandlers_ObserveAsyncCores()
        {
            string root = FindRepoRoot();
            foreach (string p in new[]
            {
                "Views/SiteManagement/ChangeOrderWindow.xaml.cs",
                "Views/SiteManagement/SnagWindow.xaml.cs",
                "Views/OwnersUnion/OwnersUnionContent.xaml.cs",
            })
            {
                string text = Text(root, p);
                Assert.DoesNotContain("async void", text);
                int wrappers = Regex.Matches(text,
                    @"SafeWindowOps\.Observe\(").Count;
                int cores = Regex.Matches(text,
                    @"private async Task \w+Async\(object sender,")
                    .Count;
                Assert.True(wrappers > 0 && wrappers == cores,
                    $"{p}: أغلفة {wrappers} مقابل نوى {cores}");
            }
        }

        [Fact]
        public void DatabaseSeal_NotWiredUntilDecisionGate()
        {
            string root = FindRepoRoot();
            foreach (string p in ProdCs(root))
            {
                if (p == "Services/DatabaseAtRestEncryption.cs")
                    continue;
                Assert.DoesNotContain("DatabaseAtRestEncryption",
                    Text(root, p));
                Assert.DoesNotContain("SealAndRemovePlain",
                    Text(root, p));
            }
            string gate = Text(root,
                "docs/PLAN4-DB-SEAL-DECISION-GATE.md");
            Assert.Contains("غير موصول إنتاجيًا عمدًا", gate);
            Assert.Contains("القرار المطلوب", gate);
        }

        [Fact]
        public void CoveringIndexes_InModelMigrationAndSnapshot()
        {
            string root = FindRepoRoot();
            string[] names =
            {
                "IX_Transactions_Client_Type_Amount",
                "IX_TreasuryTransactions_Account_Type_Amount",
                "IX_Plan4GlJournalLines_Account_Debit_Credit",
            };
            string migration = Text(root,
                "Migrations/20261228120000_"
                + "AddCoveringAggregationIndexes.cs");
            string snapshot = Text(root,
                "Migrations/AppDbContextModelSnapshot.cs");
            string model =
                Text(root,
                    "AppDbContext.04ModelReservationsPartnersContracts.cs")
                + Text(root, "Models/Plan4/GlEntities.cs");
            foreach (string name in names)
            {
                Assert.Contains(name, model);
                Assert.Contains(name, snapshot);
                // إنشاء في Up وحذف في Down: إضافي قابل للرجوع.
                Assert.Equal(2, Regex.Matches(
                    migration, Regex.Escape(name)).Count);
            }
            Assert.Contains("CreateIndex", migration);
            Assert.Contains("DropIndex", migration);
            Assert.DoesNotContain("DropTable", migration);
            Assert.DoesNotContain("DropColumn", migration);
        }

        [Fact]
        public void SupplierCoveringIndexes_InModelMigrationAndSnapshot()
        {
            // موجة 3 مهمة 81: تجميعات موردين CashFlowForecast.
            string root = FindRepoRoot();
            string[] names =
            {
                "IX_PurchaseInvoices_Payer_Supplier_Total_Date",
                "IX_SupplierPayments_Supplier_Invoice_Amount",
            };
            string migration = Text(root,
                "Migrations/20261228140000_"
                + "AddSupplierCoveringIndexes.cs");
            string snapshot = Text(root,
                "Migrations/AppDbContextModelSnapshot.cs");
            string designer = Text(root,
                "Migrations/20261228140000_"
                + "AddSupplierCoveringIndexes.Designer.cs");
            string model = Text(root,
                "AppDbContext.04ModelReservationsPartnersContracts.cs");
            foreach (string name in names)
            {
                Assert.Contains(name, model);
                Assert.Contains(name, snapshot);
                Assert.Contains(name, designer);
                Assert.Equal(2, Regex.Matches(
                    migration, Regex.Escape(name)).Count);
            }
            Assert.Contains("CreateIndex", migration);
            Assert.Contains("DropIndex", migration);
            Assert.DoesNotContain("DropTable", migration);
            Assert.DoesNotContain("DropColumn", migration);
        }

        [Fact]
        public void DeadDuplicateFiles_RemovedInWave3()
        {
            // موجة 3 مهمة 78: ملفان ميتان بالكامل بصفر مراجع
            // (ازدواج TreasuryEvents وواجهة توافق إعدادات قديمة).
            string root = FindRepoRoot();
            Assert.False(File.Exists(Path.Combine(
                root, "Services", "TreasuryEvents.cs")));
            Assert.False(File.Exists(Path.Combine(
                root, "Settings", "SettingsManager.cs")));
            foreach (string p in ProdCs(root))
                Assert.DoesNotContain(
                    "using SimpleAccountingAppNew.Settings;",
                    Text(root, p));
        }

        [Fact]
        public void SplitGodFiles_PartsExistAndStayUnder100Kb()
        {
            string root = FindRepoRoot();
            foreach (string p in new[]
            {
                "Views/Plan4/OwnersUnionSectionContent.xaml.cs",
                "Views/Plan4/OwnersUnionSectionContent.Part2.cs",
                "Views/Plan4/OwnersUnionSectionContent.Part3.cs",
                "Views/Plan4/HrPartnersContent.xaml.cs",
                "Views/Plan4/HrPartnersContent.Part2.cs",
                "Services/Plan4/Persistence/OwnersRepository.cs",
                "Services/Plan4/Persistence/Plan4OwnersModelConfiguration.cs",
                "Services/Plan4/Persistence/Plan4PersistencePlan.cs",
                "Services/Plan4/Persistence/Plan4PersistencePlan.Types.cs",
                "Services/Plan4/Persistence/Plan4PersistencePlan.Helpers.cs",
            })
            {
                string full = Path.Combine(root, p);
                Assert.True(File.Exists(full), p);
                Assert.True(new FileInfo(full).Length <= 100_000,
                    $"{p}: فوق 100KB");
            }
        }
    }
}
