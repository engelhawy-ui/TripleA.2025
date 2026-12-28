using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.CodeHealth;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار 20: راتشت قياس منطقي + كشف دائري + صافي أسطر.
    /// كل المدخلات DTO اصطناعية؛ لا قرص ولا بيانات حقيقية.
    /// </summary>
    public class Plan4CodeHealthTests
    {
        private static SourceFileDto F(string path, string text) =>
            new(path, text);

        // ---------- عدّ الأسطر الصافي ----------
        [Fact]
        public void CountLines_SeparatesBlankCommentAndNet()
        {
            string text =
                "// comment\n" +
                "\n" +
                "int x = 1; // trailing\n" +
                "/* block\n" +
                " still */\n" +
                "string s = \"// not comment\";\n" +
                "string v = @\"line1\n" +
                "line2\";\n";
            LineCountsDto c = LogicalUnitMeasurer.CountLines(text);
            Assert.Equal(new LineCountsDto(8, 1, 3, 4), c);
        }

        [Fact]
        public void CountLines_EmptyAndNoTrailingNewline()
        {
            Assert.Equal(LineCountsDto.Zero,
                LogicalUnitMeasurer.CountLines(""));
            Assert.Equal(new LineCountsDto(1, 0, 0, 1),
                LogicalUnitMeasurer.CountLines("int x;"));
        }

        [Fact]
        public void RawStringContent_DeclaresNoPhantomType()
        {
            string q = "\"\"\"";
            var files = new[]
            {
                F("Services/A.cs",
                    "namespace N;\npublic class A\n{\n"
                    + "    string s = " + q + "\nclass Fake { }\n"
                    + q + ";\n}\n"),
            };
            var classes = LogicalUnitMeasurer.MeasureClasses(files);
            Assert.Single(classes);
            Assert.Equal("N.A", classes[0].FullName);
        }

        // ---------- الملف/الكلاس المنطقي ----------
        [Fact]
        public void LogicalFile_GroupsNumberedPartialsAndXamlCodeBehind()
        {
            var files = new[]
            {
                F("AccountsContent.xaml.cs",
                    "namespace N; public partial class AccountsContent { }"),
                F("AccountsContent.01Entry.cs",
                    "namespace N; public partial class AccountsContent { }"),
                F("AccountsContent.02Edit.cs",
                    "namespace N; public partial class AccountsContent { }"),
                F("Other.cs", "namespace N; public class Other { }"),
            };
            var logical = LogicalUnitMeasurer.MeasureFiles(files);
            Assert.Equal(2, logical.Count);
            LogicalFileDto accounts = logical.Single(
                f => f.Key == "AccountsContent");
            Assert.Equal(3, accounts.Files.Count);
            Assert.Equal("UI", accounts.Module);

            LogicalClassDto cls = LogicalUnitMeasurer.MeasureClasses(files)
                .Single(c => c.FullName == "N.AccountsContent");
            Assert.Equal(3, cls.DeclarationCount);
            Assert.Equal(3, cls.Files.Count);
        }

        [Fact]
        public void LogicalClass_AggregatesSuffixPartialsAcrossFiles()
        {
            var files = new[]
            {
                F("Services/Foo.cs",
                    "namespace N;\npublic partial class Foo\n{\n"
                    + "    void A() { }\n}\n"),
                F("Services/Foo.Converters.cs",
                    "namespace N;\npublic partial class Foo\n{\n"
                    + "    void B() { }\n}\n"),
            };
            // ملفان منطقيان فيزيائيًا، كلاس منطقي واحد: التقسيم
            // لا يخفي حجم الكلاس عن الراتشت.
            Assert.Equal(2, LogicalUnitMeasurer.MeasureFiles(files).Count);
            LogicalClassDto foo = Assert.Single(
                LogicalUnitMeasurer.MeasureClasses(files));
            Assert.Equal(2, foo.Files.Count);
            Assert.Equal(new[] { "Services" }, foo.Modules);
            Assert.True(foo.NetCodeLines >= 8);
        }

        [Fact]
        public void NestedTypes_AndRecordStruct_HaveDistinctFullNames()
        {
            var files = new[]
            {
                F("Services/A.cs",
                    "namespace N;\n"
                    + "public class Outer { public class Inner { } }\n"
                    + "public class Other { public class Inner { } }\n"
                    + "public record struct Point(int X, int Y);\n"
                    + "public record Person(string Name);\n"
                    + "public enum Kind { A, B }\n"),
            };
            string[] names = LogicalUnitMeasurer.MeasureClasses(files)
                .Select(c => c.FullName).ToArray();
            Assert.Contains("N.Outer.Inner", names);
            Assert.Contains("N.Other.Inner", names);
            Assert.Contains("N.Point", names);
            Assert.Contains("N.Person", names);
            Assert.Contains("N.Kind", names);
            Assert.DoesNotContain("N.struct", names);
        }

        [Fact]
        public void ModuleOf_FollowsPathBoundaries()
        {
            Assert.Equal("Services/Alpha",
                LogicalUnitMeasurer.ModuleOf("Services/Alpha/A.cs"));
            Assert.Equal("Services",
                LogicalUnitMeasurer.ModuleOf("Services/A.cs"));
            Assert.Equal("UI",
                LogicalUnitMeasurer.ModuleOf("Views/Home.xaml.cs"));
            Assert.Equal("UI",
                LogicalUnitMeasurer.ModuleOf("Home.xaml.cs"));
            Assert.Equal("Models",
                LogicalUnitMeasurer.ModuleOf("Models/Client.cs"));
            Assert.Equal("Root", LogicalUnitMeasurer.ModuleOf("App.cs"));
            Assert.Equal("Services/Alpha",
                LogicalUnitMeasurer.ModuleOf("Services\\Alpha\\A.cs"));
        }

        // ---------- خريطة الاعتماد والدائري ----------
        private static SourceFileDto[] AlphaBetaCycle() => new[]
        {
            F("Services/Alpha/A.cs",
                "namespace N; public class AlphaService "
                + "{ BetaService b; }"),
            F("Services/Beta/B.cs",
                "namespace N; public class BetaService "
                + "{ AlphaService a; }"),
        };

        [Fact]
        public void DependencyMap_DerivesEdgesAndFindsCycle()
        {
            var edges = ModuleDependencyMap.Build(AlphaBetaCycle());
            Assert.Equal(2, edges.Count);
            CycleDto cycle = Assert.Single(
                CircularDependencyDetector.FindCycles(edges));
            Assert.Equal("Services/Alpha|Services/Beta", cycle.Key);
            Assert.False(cycle.IsSelfLoop);
            Assert.Equal(cycle.Path[0], cycle.Path[cycle.Path.Count - 1]);
            Assert.Equal(3, cycle.Path.Count);
        }

        [Fact]
        public void DependencyMap_SkipsAmbiguousNamesAndCommentRefs()
        {
            var files = new[]
            {
                F("Services/Alpha/Dup.cs",
                    "namespace N; public class Dup { }"),
                F("Services/Beta/Dup.cs",
                    "namespace N; public class Dup { }"),
                F("Services/Alpha/Only.cs",
                    "namespace N; public class OnlyAlpha { }"),
                F("Services/Gamma/G.cs",
                    "namespace N;\n// OnlyAlpha in comment\n"
                    + "public class G { Dup d; string s = \"OnlyAlpha\"; }"),
            };
            Assert.Empty(ModuleDependencyMap.Build(files));
        }

        [Fact]
        public void FindCycles_SccSelfLoopAndAcyclicEntry()
        {
            var edges = new[]
            {
                new ModuleDependencyDto("A", "B"),
                new ModuleDependencyDto("A", "B", 2), // يدمج بالوزن
                new ModuleDependencyDto("B", "C"),
                new ModuleDependencyDto("C", "B"),
                new ModuleDependencyDto("D", "D"),
                new ModuleDependencyDto("E", "A"),
            };
            var cycles = CircularDependencyDetector.FindCycles(edges);
            Assert.Equal(new[] { "B|C", "D" },
                cycles.Select(c => c.Key).ToArray());
            Assert.Equal(new[] { "B", "C", "B" }, cycles[0].Path);
            Assert.True(cycles[1].IsSelfLoop);
            Assert.Equal(3, ModuleDependencyMap.Merge(edges)
                .Single(d => d.FromModule == "A").Weight);
            Assert.Empty(CircularDependencyDetector.FindCycles(
                Array.Empty<ModuleDependencyDto>()));
        }

        [Fact]
        public void Merge_RejectsEmptyModuleAndNonPositiveWeight()
        {
            Assert.Throws<ArgumentException>(() =>
                ModuleDependencyMap.Merge(new[]
                    { new ModuleDependencyDto("", "B") }));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                ModuleDependencyMap.Merge(new[]
                    { new ModuleDependencyDto("A", "B", 0) }));
        }

        // ---------- الراتشت ----------
        [Fact]
        public void Ratchet_FlagsUnallowedCycle_AllowedPasses()
        {
            CodeHealthReportDto report =
                CodeHealthReportBuilder.Build(AlphaBetaCycle());
            RatchetResultDto flagged = CodeHealthRatchet.Evaluate(
                report, new RatchetBaselineDto());
            Assert.False(flagged.Passed);
            Assert.Contains(flagged.Violations,
                v => v.Kind == RatchetViolationKind.CircularDependency);

            var allowed = new RatchetBaselineDto
            {
                AllowedCycleKeys = new[] { "Services/Alpha|Services/Beta" },
            };
            Assert.True(CodeHealthRatchet.Evaluate(report, allowed).Passed);
        }

        [Fact]
        public void Ratchet_FlagsTotalFileAndClassCeilings()
        {
            var files = new[]
            {
                F("Services/Big.cs",
                    "namespace N;\npublic class Big\n{\n"
                    + string.Concat(Enumerable.Range(0, 20)
                        .Select(i => $"    int f{i};\n"))
                    + "}\n"),
            };
            CodeHealthReportDto report = CodeHealthReportBuilder.Build(files);
            var baseline = new RatchetBaselineDto
            {
                TotalNetCodeLines = report.Lines.NetCode - 1,
                MaxLogicalFileNetCodeLines = 5,
                MaxLogicalClassNetCodeLines = 5,
                PerLogicalClassCeilings =
                    new Dictionary<string, int> { ["N.Big"] = 3 },
            };
            var kinds = CodeHealthRatchet.Evaluate(report, baseline)
                .Violations.Select(v => v.Kind).ToHashSet();
            Assert.Contains(RatchetViolationKind.TotalNetCodeLines, kinds);
            Assert.Contains(
                RatchetViolationKind.LogicalFileNetCodeLines, kinds);
            Assert.Contains(
                RatchetViolationKind.LogicalClassNetCodeLines, kinds);
        }

        [Fact]
        public void SuggestTightened_NeverRaises_AndPassesNoLoosening()
        {
            CodeHealthReportDto report =
                CodeHealthReportBuilder.Build(AlphaBetaCycle());
            var current = new RatchetBaselineDto
            {
                TotalNetCodeLines = 10000,
                MaxLogicalFileNetCodeLines = 10000,
                AllowedCycleKeys = new[]
                    { "Services/Alpha|Services/Beta", "X|Y" },
                PerLogicalFileCeilings = new Dictionary<string, int>
                    { ["Services/Gone"] = 50 },
            };
            RatchetBaselineDto suggested =
                CodeHealthRatchet.SuggestTightenedBaseline(report, current);
            Assert.Equal(report.Lines.NetCode, suggested.TotalNetCodeLines);
            Assert.Equal(new[] { "Services/Alpha|Services/Beta" },
                suggested.AllowedCycleKeys);
            Assert.Equal(50, suggested.PerLogicalFileCeilings["Services/Gone"]);
            Assert.Empty(CodeHealthRatchet.ValidateNoLoosening(
                current, suggested));

            var low = new RatchetBaselineDto { TotalNetCodeLines = 1 };
            Assert.Equal(1, CodeHealthRatchet
                .SuggestTightenedBaseline(report, low).TotalNetCodeLines);
        }

        [Fact]
        public void ValidateNoLoosening_CatchesRaiseRemovalAndNewCycle()
        {
            var current = new RatchetBaselineDto
            {
                TotalNetCodeLines = 100,
                PerLogicalFileCeilings = new Dictionary<string, int>
                    { ["Services/A"] = 10 },
            };
            var proposed = new RatchetBaselineDto
            {
                TotalNetCodeLines = 101,
                AllowedCycleKeys = new[] { "A|B" },
            };
            var violations = CodeHealthRatchet.ValidateNoLoosening(
                current, proposed);
            Assert.Equal(3, violations.Count);
            Assert.All(violations,
                v => Assert.Equal(RatchetViolationKind.Loosening, v.Kind));
        }

        [Fact]
        public void Evaluate_ReportsTighteningOpportunities()
        {
            CodeHealthReportDto report =
                CodeHealthReportBuilder.Build(AlphaBetaCycle());
            var baseline = new RatchetBaselineDto
            {
                TotalNetCodeLines = report.Lines.NetCode + 10,
                AllowedCycleKeys = new[]
                    { "Services/Alpha|Services/Beta", "X|Y" },
            };
            RatchetResultDto result =
                CodeHealthRatchet.Evaluate(report, baseline);
            Assert.True(result.Passed);
            Assert.Contains(result.TighteningOpportunities,
                o => o.Contains("الإجمالي"));
            Assert.Contains(result.TighteningOpportunities,
                o => o.Contains("X|Y"));
        }

        // ---------- التقرير ----------
        [Fact]
        public void Report_NetLinesModulesAndRenderDelta()
        {
            CodeHealthReportDto report =
                CodeHealthReportBuilder.Build(AlphaBetaCycle());
            Assert.Equal(2, report.FileCount);
            Assert.Equal(report.Lines.Gross,
                report.Lines.Blank + report.Lines.CommentOnly
                + report.Lines.NetCode);
            Assert.All(report.Modules, m =>
            {
                Assert.Equal(1, m.OutgoingModules);
                Assert.Equal(1, m.IncomingModules);
            });
            var baseline = new RatchetBaselineDto
            {
                TotalNetCodeLines = report.Lines.NetCode + 5,
            };
            string text = CodeHealthReportBuilder.RenderText(report, baseline);
            Assert.Contains("صافي أسطر الكود", text);
            Assert.Contains("فرق الصافي عن خط الأساس", text);
            Assert.Contains("-5", text);
            Assert.Contains("Services/Alpha", text);
        }

        [Fact]
        public void Report_LargestTieBreaksByKey_AndTopCountHonored()
        {
            var files = new[]
            {
                F("Services/Zeta.cs", "namespace N; public class Zeta { }"),
                F("Services/Alpha.cs", "namespace N; public class Alpha { }"),
            };
            CodeHealthReportDto report =
                CodeHealthReportBuilder.Build(files, topCount: 1);
            Assert.Equal("Services/Alpha",
                Assert.Single(report.LargestLogicalFiles).Key);
            Assert.Empty(CodeHealthReportBuilder
                .Build(files, topCount: 0).LargestLogicalClasses);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                CodeHealthReportBuilder.Build(files, topCount: -1));
        }

        [Fact]
        public void Report_ExplicitDependencyMapOverridesDerived()
        {
            CodeHealthReportDto report = CodeHealthReportBuilder.Build(
                AlphaBetaCycle(),
                new[] { new ModuleDependencyDto("X", "Y") });
            Assert.Empty(report.Cycles);
            Assert.Equal("X", Assert.Single(report.Dependencies).FromModule);
        }

        [Fact]
        public void EmptyInput_ZeroReport_AndDuplicatePathRejected()
        {
            CodeHealthReportDto report = CodeHealthReportBuilder.Build(
                Array.Empty<SourceFileDto>());
            Assert.Equal(0, report.Lines.NetCode);
            Assert.Contains("اعتماد دائري: لا شيء",
                CodeHealthReportBuilder.RenderText(report));
            Assert.Throws<ArgumentException>(() =>
                LogicalUnitMeasurer.MeasureFiles(new[]
                {
                    F("Services/A.cs", "class A { }"),
                    F("Services\\A.cs", "class A { }"),
                }));
            Assert.Throws<ArgumentException>(() =>
                LogicalUnitMeasurer.MeasureFiles(new[]
                    { F("Services/A.cs", null!) }));
        }
    }
}
