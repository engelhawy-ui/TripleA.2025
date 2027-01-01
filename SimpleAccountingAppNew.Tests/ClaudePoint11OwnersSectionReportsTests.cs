using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.OwnersUnion;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// نقطة 11 — توحيد اتحاد الملاك بمدخل واحد ومنتقي مشترك
    /// يغذّي الطبقتين، وطباعة/تصدير موحدة لأقسام خطة 4
    /// التسعة موصولة بشاشاتها. أرقام وهمية من سيناريو
    /// الوثيقة (برج النور 12,000 = تشغيل 9,000 + احتياطي
    /// 2,000 + وديعة 1,000) وملفات مؤقتة فقط — لا بيانات
    /// حقيقية ولا قاعدة مكتب.
    /// </summary>
    public class ClaudePoint11OwnersSectionReportsTests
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

        // تطبيع فواصل الأسطر قبل نقطة النداء المؤهل.
        private static string Source(params string[] parts) =>
            Regex.Replace(File.ReadAllText(Path.Combine(RepoRoot(),
                Path.Combine(parts))).Replace("\r\n", "\n"),
                @"(?<=\w)\s*\n\s*(?=\.)", "");

        // ---------- مدخل واحد ومنتقي مشترك ----------

        [Fact]
        public void Owners_OneVisibleEntry_Plan4RouteHiddenDeepLink()
        {
            var visible = ShellRouteRegistry.Find(
                ShellRoutes.OwnersUnion);
            var deepLink = ShellRouteRegistry.Find(
                ShellRoutes.Plan4OwnersUnion);
            Assert.NotNull(visible);
            Assert.NotNull(deepLink);
            Assert.Equal(ShellGroups.Accounts, visible!.GroupKey);
            Assert.True(visible.ShowInSidebar);
            Assert.Equal("اتحاد الملاك", visible.Title);
            // المسار الثاني مسجل (رابط عميق/بحث) بلا شريط
            Assert.False(deepLink!.ShowInSidebar);
            Assert.Equal(ShellRouteKind.Hosted, deepLink.Kind);
            // عضو المجلس يفتح الوجهتين كما قبل التوحيد
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.BoardMember, visible));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.BoardMember, deepLink));
            // البحث بكلمات الحوكمة يوصل للمدخل الموحد
            var found = ShellRouteRegistry.Search(
                UserRole.Manager, "صناديق حوكمة");
            Assert.Contains(found,
                r => r.Key == ShellRoutes.OwnersUnion);
        }

        [Fact]
        public void Selector_OneChoiceServesBothLayers()
        {
            // اتحادان وهميان: النور 1 والهدى 2 بترتيب الخدمة
            var allowed = new[] { 1, 2 };
            // طلب صريح (تبديل/رابط عميق) يغلب
            Assert.Equal(2, OwnersUnionSelectionLogic.Resolve(
                allowed, requestedAssociationId: 2,
                lastSelectedAssociationId: 1,
                boardLinkedAssociationId: null));
            // بلا طلب: آخر اختيار محفوظ للمستخدم
            Assert.Equal(2, OwnersUnionSelectionLogic.Resolve(
                allowed, null, 2, null));
            // بلا طلب ولا محفوظ: الأول نشطًا
            Assert.Equal(1, OwnersUnionSelectionLogic.Resolve(
                allowed, null, null, null));
            // طلب خارج المسموح لا يُقبل — يقع للمحفوظ
            Assert.Equal(2, OwnersUnionSelectionLogic.Resolve(
                allowed, 99, 2, null));
            // عضو المجلس مقفل على اتحاده مهما طُلب
            Assert.Equal(2, OwnersUnionSelectionLogic.Resolve(
                allowed, 1, 1, boardLinkedAssociationId: 2));
            // عضو مجلس اتحاده خارج القائمة: لا عرض أصلًا
            Assert.Null(OwnersUnionSelectionLogic.Resolve(
                allowed, null, null, boardLinkedAssociationId: 99));
            Assert.Null(OwnersUnionSelectionLogic.Resolve(
                Array.Empty<int>(), 1, 1, null));
        }

        [Fact]
        public void LastSelection_RoundTripsPerUser()
        {
            string path = Path.Combine(Path.GetTempPath(),
                "owners-last-" + Guid.NewGuid().ToString("N"),
                "selection.json");
            try
            {
                Assert.Null(OwnersUnionLastSelectionStore
                    .LoadFrom(path, "user-a"));
                OwnersUnionLastSelectionStore.SaveTo(path, "user-a", 7);
                OwnersUnionLastSelectionStore.SaveTo(path, "user-b", 9);
                Assert.Equal(7, OwnersUnionLastSelectionStore
                    .LoadFrom(path, "user-a"));
                Assert.Equal(9, OwnersUnionLastSelectionStore
                    .LoadFrom(path, "user-b"));
                Assert.Null(OwnersUnionLastSelectionStore
                    .LoadFrom(path, null));
            }
            finally
            {
                string? dir = Path.GetDirectoryName(path);
                if (dir != null && Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void UnifiedScreen_WiringInSource()
        {
            string xaml = Source("Views", "OwnersUnion",
                "OwnersUnionUnifiedContent.xaml");
            Assert.Contains("SharedAssociationCombo", xaml);
            Assert.Contains("Header=\"التشغيل والمال\"", xaml);
            Assert.Contains("Header=\"الصناديق والحوكمة\"", xaml);
            string code = Source("Views", "OwnersUnion",
                "OwnersUnionUnifiedContent.xaml.cs");
            // المنتقي الواحد يغذّي الطبقتين معًا
            Assert.Contains("_operations.RefreshAsync(associationId)",
                code);
            Assert.Contains(
                "_governance.RefreshForAssociationAsync(", code);
            Assert.Contains("OwnersUnionSelectionLogic.Resolve", code);
            Assert.Contains("OwnersUnionLastSelectionStore", code);
            Assert.Contains("IsBoardMember", code);
            // الحوكمة تقبل الاتحاد المطلوب بدل الأول دائمًا
            string governance = Source("Views", "Plan4",
                "OwnersUnionSectionContent.xaml.cs");
            Assert.Contains("RefreshForAssociationAsync", governance);
            Assert.Contains("RequestedAssociationId", governance);
            // المصنع: المدخلان لنفس الشاشة الموحدة
            string factory = Source("Services", "Navigation",
                "ShellRouteFactory.cs");
            Assert.Contains("OwnersUnionUnifiedContent", factory);
            Assert.Contains("openGovernanceTab: true", factory);
            Assert.Contains("openGovernanceTab: false", factory);
        }

        // ---------- كتالوج التسعة موصول بشاشاته ----------

        private static readonly Dictionary<string, string[]>
            SectionXaml = new()
            {
                ["plan4-gl"] = new[]
                    { "Views", "Plan4", "GlContent.xaml" },
                ["plan4-owners-union"] = new[]
                    { "Views", "Plan4",
                      "OwnersUnionSectionContent.xaml" },
                ["plan4-crm"] = new[]
                    { "Views", "Plan4", "CrmContent.xaml" },
                ["plan4-compliance"] = new[]
                    { "Views", "Plan4", "ComplianceContent.xaml" },
                ["plan4-hr-partners"] = new[]
                    { "Views", "Plan4", "HrPartnersContent.xaml" },
                ["plan4-site-control"] = new[]
                    { "Views", "Plan4", "SiteControlContent.xaml" },
                ["plan4-finance-control"] = new[]
                    { "Views", "Plan4",
                      "FinanceControlContent.xaml" },
                ["plan4-modules"] = new[]
                    { "Views", "Plan4", "ModulesContent.xaml" },
                ["plan4-postgres"] = new[]
                    { "Views", "Plan4", "PostgresContent.xaml" },
                ["owners-union"] = new[]
                    { "Views", "OwnersUnion",
                      "OwnersUnionContent.xaml" },
            };

        [Fact]
        public void Catalog_NinePlan4Sections_GridsExistOnScreens()
        {
            Assert.Equal(9,
                SectionReportCatalog.Plan4RouteKeys.Count);
            foreach (string key in
                     SectionReportCatalog.Plan4RouteKeys)
            {
                var spec = SectionReportCatalog.Find(key);
                Assert.NotNull(spec);
                Assert.NotEmpty(spec!.Tables);
            }
            // كل جدول وأعمدته القابلة للجمع موجودة فعلًا في
            // شاشة قسمها — لا تقرير يتيم بلا مصدر معروض
            foreach (var spec in SectionReportCatalog.All)
            {
                string xaml = Source(SectionXaml[spec.RouteKey]);
                foreach (var table in spec.Tables)
                {
                    Assert.Contains(
                        $"x:Name=\"{table.GridName}\"", xaml);
                    foreach (var (header, _) in
                             table.SummableColumns)
                    {
                        Assert.Contains(
                            $"Header=\"{header}\"", xaml);
                    }
                }
            }
        }

        [Fact]
        public void Factory_WiresToolbarIntoEveryPlan4Section()
        {
            string factory = Source("Services", "Navigation",
                "ShellRouteFactory.cs");
            foreach (string route in new[]
            {
                "Plan4Gl", "Plan4Crm", "Plan4Compliance",
                "Plan4HrPartners", "Plan4SiteControl", "Plan4FinanceControl",
                "Plan4Modules", "Plan4Postgres"
            })
            {
                Assert.Contains(
                    $"ShellRoutes.{route})", factory);
                Assert.Contains(
                    $"ShellRoutes.{route} => Plan4Section(",
                    factory);
            }
            string toolbar = Source("Views", "Ui",
                "SectionReportToolbar.cs");
            Assert.Contains("طباعة التقرير", toolbar);
            Assert.Contains("تصدير التقرير", toolbar);
            Assert.Contains("SectionReportService.PrintAsync",
                toolbar);
            Assert.Contains("ShowSaveDialogAndExportAsync",
                toolbar);
            // تبويبا الاتحاد بشريطيهما داخل الحاوية الموحدة
            string unified = Source("Views", "OwnersUnion",
                "OwnersUnionUnifiedContent.xaml.cs");
            Assert.Contains("OwnersOperationsKey", unified);
            Assert.Contains("OwnersGovernanceKey", unified);
        }

        // ---------- محتوى التقرير من بيانات القسم ----------

        private static SectionReportData SyntheticData(
            SectionReportSpec spec)
        {
            var tables = new List<SectionReportTable>();
            foreach (var tableSpec in spec.Tables)
            {
                var columns = new List<string> { "البند" };
                columns.AddRange(tableSpec.SummableColumns
                    .Select(c => c.Header));
                var rows = new List<IReadOnlyList<string>>
                {
                    Row("أول", tableSpec.SummableColumns.Count,
                        "100.10"),
                    Row("ثانٍ", tableSpec.SummableColumns.Count,
                        "200.20"),
                };
                tables.Add(new SectionReportTable
                {
                    Title = tableSpec.TableTitle,
                    Columns = columns,
                    Rows = rows,
                    SummableColumns = tableSpec.SummableColumns
                });
            }
            return new SectionReportData
            {
                SectionKey = spec.RouteKey,
                SectionTitle = spec.SectionTitle,
                ReportTitle = spec.ReportTitle,
                EntityName = "جهة وهمية",
                Stamp = spec.Stamp,
                Tables = tables,
                Notes = spec.Notes
            };

            static IReadOnlyList<string> Row(
                string label, int numbers, string value)
            {
                var cells = new List<string> { label };
                for (int i = 0; i < numbers; i++) cells.Add(value);
                return cells;
            }
        }

        [Fact]
        public void EverySection_ReportCarriesItsDataAndTotals()
        {
            foreach (var spec in SectionReportCatalog.All)
            {
                var data = SyntheticData(spec);
                Assert.True(data.HasData, spec.RouteKey);
                var document = SectionReportBuilder.Build(
                    data, "مكتب وهمي", "مستخدم وهمي",
                    new DateTime(2026, 12, 28));
                Assert.Contains(spec.SectionTitle,
                    document.Header.Title);
                Assert.Contains(spec.ReportTitle,
                    document.Header.Title);
                var tableSections = document.Sections
                    .OfType<TableSection>().ToList();
                Assert.Equal(spec.Tables.Count,
                    tableSections.Count);
                foreach (var table in tableSections)
                {
                    // صفا بيانات + سطر إجمالي إن فيه قابل للجمع
                    Assert.Contains(table.Rows,
                        r => r.Kind == ReportRowKind.Data);
                    for (int c = 1; c < table.Columns.Count; c++)
                    {
                        Assert.Equal(300.30m,
                            table.SumDataRows(c));
                    }
                    if (table.Columns.Any(col => col.IsSummable))
                    {
                        Assert.Contains(table.Rows,
                            r => r.Kind == ReportRowKind.Total);
                    }
                }
            }
        }

        [Fact]
        public void OwnersFunds_ScenarioTotalsMatchOperationsBalance()
        {
            // سيناريو الوثيقة: برج النور رصيده القائم 12,000
            // تصنيفًا تشغيل 9,000 + احتياطي 2,000 + وديعة 1,000
            var spec = SectionReportCatalog.Find(
                SectionReportCatalog.OwnersGovernanceKey)!;
            var data = new SectionReportData
            {
                SectionKey = spec.RouteKey,
                SectionTitle = spec.SectionTitle,
                ReportTitle = spec.ReportTitle,
                EntityName = "برج النور (وهمي)",
                Tables = new[]
                {
                    new SectionReportTable
                    {
                        Title = "أرصدة الصناديق",
                        Columns = new[] { "الصندوق", "الرصيد" },
                        Rows = new IReadOnlyList<string>[]
                        {
                            new[] { "التشغيل", "9,000.00" },
                            new[] { "الاحتياطي", "2,000.00" },
                            new[] { "الوديعة", "1,000.00" },
                        },
                        SummableColumns = new[]
                            { ("الرصيد", true) }
                    }
                },
                Notes = spec.Notes
            };
            var document = SectionReportBuilder.Build(
                data, "مكتب وهمي", null, new DateTime(2026, 12, 28));
            var table = document.Sections
                .OfType<TableSection>().Single();
            Assert.Equal(12000m, table.SumDataRows(1));
            Assert.Equal("برج النور (وهمي)",
                document.Header.EntityName);
        }

        [Fact]
        public void Compliance_StampedDraft_HrSensitive_PostgresNoSecrets()
        {
            var compliance = SectionReportCatalog.Find(
                "plan4-compliance")!;
            Assert.Equal("مسودة — لم تُرسل للضرائب",
                compliance.Stamp);
            var document = SectionReportBuilder.Build(
                SyntheticData(compliance), null, null,
                new DateTime(2026, 12, 28));
            Assert.Contains("مسودة — لم تُرسل للضرائب",
                document.Header.AppliedFilters);
            Assert.Contains(document.Sections
                    .OfType<TextSection>()
                    .SelectMany(s => s.Paragraphs),
                p => p.Contains("لم تُرسل للضرائب"));

            var hr = SectionReportCatalog.Find(
                "plan4-hr-partners")!;
            Assert.Equal(AppPermission.ManageEmployees,
                hr.RequiredPermission);

            var postgres = SectionReportCatalog.Find(
                "plan4-postgres")!;
            Assert.Contains(postgres.Notes,
                n => n.Contains("لا أسرار اتصال"));
        }

        [Fact]
        public void EmptyReport_RefusedWithExplicitMessage()
        {
            var spec = SectionReportCatalog.Find("plan4-gl")!;
            var data = new SectionReportData
            {
                SectionKey = spec.RouteKey,
                SectionTitle = spec.SectionTitle,
                ReportTitle = spec.ReportTitle,
                Tables = spec.Tables.Select(t =>
                    new SectionReportTable
                    {
                        Title = t.TableTitle,
                        Columns = new[] { "البند" },
                        Rows = Array.Empty<IReadOnlyList<string>>(),
                        SummableColumns = t.SummableColumns
                    }).ToList()
            };
            Assert.False(data.HasData);
            Assert.Equal(
                SectionReportBuilder.EmptyReportMessage,
                SectionReportService.ValidateForOutput(data, spec));
            // المستند نفسه يعلن الفراغ صراحة لا أبيض صامت
            var document = SectionReportBuilder.Build(
                data, null, null, new DateTime(2026, 12, 28));
            Assert.All(document.Sections
                    .OfType<TableSection>(),
                t => Assert.Contains("لا بيانات", t.EmptyText));
        }

        [Fact]
        public void ParseNumber_DisplayedForms()
        {
            Assert.True(SectionReportBuilder.TryParseNumber(
                "1,234.50", out decimal a));
            Assert.Equal(1234.50m, a);
            Assert.True(SectionReportBuilder.TryParseNumber(
                "(500.00)", out decimal b));
            Assert.Equal(-500m, b);
            Assert.True(SectionReportBuilder.TryParseNumber(
                "١٢٣٫٤٥", out decimal c));
            Assert.Equal(123.45m, c);
            Assert.False(SectionReportBuilder.TryParseNumber(
                "—", out _));
            Assert.False(SectionReportBuilder.TryParseNumber(
                "نشط", out _));
        }

        [Fact]
        public async Task Export_CsvFileCarriesSectionDataAndTotal()
        {
            var spec = SectionReportCatalog.Find(
                SectionReportCatalog.OwnersGovernanceKey)!;
            var document = SectionReportBuilder.Build(
                SyntheticData(spec), "مكتب وهمي", "مستخدم وهمي",
                new DateTime(2026, 12, 28));
            string dir = Path.Combine(Path.GetTempPath(),
                "section-report-" + Guid.NewGuid().ToString("N"));
            string target = Path.Combine(dir, "report.csv");
            try
            {
                var result = await new ExportService()
                    .GenerateAsync(document, ExportFormat.Csv,
                        target);
                Assert.True(result.Success, result.ErrorMessage);
                string text = await File.ReadAllTextAsync(
                    result.FilePath!);
                Assert.Contains(spec.SectionTitle, text);
                Assert.Contains("300.30", text);
            }
            finally
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
        }
    }
}
