using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.CodeHealth;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 3 تقليل الكود: كاشف تكرار فعلي + كتالوج
    /// مرشحين مقاسين وخطة توحيد بلا حذف. مدخلات الكاشف DTO
    /// اصطناعية؛ الكتالوج أرقامه مقاسة على المستودع بتاريخ
    /// DedupCandidates.MeasuredOn ولا يقرأ الاختبار قرصًا.
    /// </summary>
    public class Plan4DedupTests
    {
        private static SourceFileDto F(string path, string text) =>
            new(path, text);

        private static string Block(string prefix, int lines) =>
            string.Join("\n", Enumerable.Range(1, lines)
                .Select(i => prefix + i + "();")) + "\n";

        // ---------- كاشف الكتل ----------
        [Fact]
        public void ExactBlock_AcrossFiles_IgnoresWhitespaceAndComments()
        {
            string body = Block("Step", 8);
            var files = new[]
            {
                F("Services/A.cs", "class A {\n" + body + "}\n"),
                F("Services/B.cs",
                    "class B {\n// تعليق\n   " + body.Replace("\n", "\n   ")
                    + "}\n"),
                F("Services/C.cs", "class C {\n" + Block("Other", 8) + "}\n"),
            };
            DedupBlockDto block = Assert.Single(
                DedupBlockDetector.FindExactBlocks(files));
            Assert.Equal(8, block.NormalizedLines);
            Assert.Equal(2, block.Occurrences.Count);
            Assert.Equal(8, block.GrossSavingLines);
            Assert.Equal(5, block.NetSavingLines(3));
            Assert.Equal(0, block.NetSavingLines(100));
            Assert.Contains(block.Occurrences,
                o => o.File == "Services/A.cs" && o.StartLine == 2);
        }

        [Fact]
        public void ExactBlock_BelowThreshold_NotReported()
        {
            string body = Block("Step", 7);
            var files = new[]
            {
                F("A.cs", body), F("B.cs", body),
            };
            Assert.Empty(DedupBlockDetector.FindExactBlocks(files));
            Assert.Single(DedupBlockDetector.FindExactBlocks(files, minLines: 7));
        }

        [Fact]
        public void Headers_ExcludedByDefault_IncludedOnRequest()
        {
            string header =
                "using System;\nusing System.Linq;\nusing System.IO;\n"
                + "using System.Text;\nusing System.Threading;\n"
                + "using System.Globalization;\nusing System.Collections;\n"
                + "namespace N;\n";
            var files = new[]
            {
                F("A.cs", header + "class A { }\n"),
                F("B.cs", header + "class B { }\n"),
            };
            Assert.Empty(DedupBlockDetector.FindExactBlocks(files));
            Assert.Single(DedupBlockDetector.FindExactBlocks(
                files, excludeHeaders: false));
        }

        [Fact]
        public void ContainedSubBlock_NotDoubleReported()
        {
            string body = Block("Step", 12);
            var files = new[]
            {
                F("A.cs", "class A {\n" + body + "}\n"),
                F("B.cs", "class B {\n" + body + "}\n"),
            };
            DedupBlockDto block = Assert.Single(
                DedupBlockDetector.FindExactBlocks(files));
            Assert.Equal(12, block.NormalizedLines);
        }

        [Fact]
        public void SameFileDuplicate_CountsAsOccurrences()
        {
            string body = Block("Rotate", 8);
            var files = new[]
            {
                F("Services/Store.cs",
                    "class S {\n" + body + "void Mid() { }\n" + body + "}\n"),
            };
            DedupBlockDto block = Assert.Single(
                DedupBlockDetector.FindExactBlocks(files));
            Assert.Equal(2, block.Occurrences.Count);
            Assert.All(block.Occurrences,
                o => Assert.Equal("Services/Store.cs", o.File));
        }

        [Fact]
        public void WiderOccurrenceSet_KeptBesideLongerBlock()
        {
            // كتلة قصيرة في 3 ملفات وداخل كتلة أطول في ملفين:
            // لا تُبتلع القصيرة لأن نسختها الثالثة خارج الطويلة.
            string inner = Block("Inner", 8);
            string outer = "Head1();\nHead2();\n" + inner + "Tail1();\n";
            var files = new[]
            {
                F("A.cs", outer), F("B.cs", outer), F("C.cs", inner),
            };
            var blocks = DedupBlockDetector.FindExactBlocks(files);
            Assert.Equal(2, blocks.Count);
            Assert.Contains(blocks, b =>
                b.NormalizedLines == 8 && b.Occurrences.Count == 3);
            Assert.Contains(blocks, b =>
                b.NormalizedLines == 11 && b.Occurrences.Count == 2);
            // مرتبة بالوفورات الخام تنازليًا: 16 قبل 11.
            Assert.Equal(16, blocks[0].GrossSavingLines);
        }

        [Fact]
        public void Detector_RejectsBadArguments()
        {
            Assert.Throws<ArgumentNullException>(
                () => DedupBlockDetector.FindExactBlocks(null!));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => DedupBlockDetector.FindExactBlocks(
                    Array.Empty<SourceFileDto>(), minLines: 2));
            Assert.Throws<ArgumentNullException>(
                () => DedupBlockDetector.FindRepeatedLines(null!));
        }

        [Fact]
        public void RepeatedLines_FindsPatternAcrossFiles_SkipsTrivial()
        {
            var files = Enumerable.Range(1, 6).Select(i => F(
                "Views/P" + i + ".cs",
                "class P" + i + " {\n"
                + "    string? Clean(string? t) => NullIfBlank(t);\n"
                + "    return;\n}\n")).ToArray();
            var repeated = DedupBlockDetector.FindRepeatedLines(files);
            RepeatedLineDto line = Assert.Single(repeated);
            Assert.Equal(6, line.FileCount);
            Assert.Equal(6, line.Occurrences);
            Assert.Contains("NullIfBlank", line.Line);
        }

        // ---------- الكتالوج المقاس ----------
        [Fact]
        public void Catalog_IsMeasuredAndWellFormed()
        {
            Assert.Equal("2026-12-27", DedupCandidates.MeasuredOn);
            Assert.True(DedupCandidates.MeasuredFileCount > 700);
            Assert.True(DedupCandidates.MeasuredMaximalBlocksAtLeast8 >= 70);
            var catalog = DedupCandidates.ActualCandidates;
            Assert.True(catalog.Count >= 12);
            Assert.Equal(catalog.Count,
                catalog.Select(c => c.Id).Distinct().Count());
            Assert.Empty(DedupCandidates.ValidatePlan(catalog));
        }

        [Fact]
        public void Catalog_EveryCandidate_DeletesNothingThisWave()
        {
            foreach (DedupCandidateDto c in DedupCandidates.ActualCandidates)
            {
                Assert.True(c.ThisWaveDeletesNothing, c.Id);
                Assert.True(c.RemovalRequiresSeparateApproval, c.Id);
                Assert.Contains("توصيف", c.PlanStepsAr[0]);
                Assert.Contains("اعتماد منفصل",
                    c.PlanStepsAr[c.PlanStepsAr.Count - 1]);
                Assert.True(c.Occurrences >= 2, c.Id);
                Assert.True(c.EstimatedNetSavingLines > 0
                    && c.EstimatedNetSavingLines <= c.GrossSavingLines, c.Id);
                Assert.NotEmpty(c.EvidenceFiles);
                Assert.NotEmpty(c.GuardrailsAr);
            }
        }

        [Fact]
        public void Catalog_KeyMeasuredCandidates_Present()
        {
            var byId = DedupCandidates.ActualCandidates
                .ToDictionary(c => c.Id);
            // أكبر مرشح هيكلي: تفويض Shell في 9 شاشات.
            Assert.Equal(9, byId["DEDUP-01"].Occurrences);
            Assert.Equal(9, byId["DEDUP-01"].EvidenceFiles.Count);
            // الترويسات أكبر وفورات خام لكنها ليست الأولى تنفيذًا.
            Assert.True(byId["DEDUP-03"].GrossSavingLines
                > byId["DEDUP-01"].GrossSavingLines);
            // عالي المخاطرة مؤجَّل: نموذج EF وبصمة المزامنة.
            Assert.True(byId["DEDUP-07"].Deferred);
            Assert.True(byId["DEDUP-08"].Deferred);
            Assert.All(DedupCandidates.ActualCandidates.Where(c => c.Deferred),
                c => Assert.Equal(DedupRisk.High, c.Risk));
        }

        [Fact]
        public void OrderedPlan_LowRiskFirst_DeferredLast()
        {
            var plan = DedupCandidates.OrderedPlan(
                DedupCandidates.ActualCandidates);
            Assert.Equal(DedupCandidates.ActualCandidates.Count, plan.Count);
            Assert.Equal(DedupRisk.Low, plan[0].Risk);
            Assert.False(plan[0].Deferred);
            Assert.All(plan.TakeWhile(c => !c.Deferred),
                c => Assert.False(c.Deferred));
            Assert.True(plan[plan.Count - 1].Deferred);
            int firstDeferred = plan.ToList().FindIndex(c => c.Deferred);
            Assert.All(plan.Skip(firstDeferred),
                c => Assert.True(c.Deferred));
            // داخل نفس المخاطرة: الأعلى صافي وفورات أولًا.
            var lows = plan.Where(c => !c.Deferred && c.Risk == DedupRisk.Low)
                .Select(c => c.EstimatedNetSavingLines).ToList();
            Assert.Equal(lows.OrderByDescending(x => x), lows);
        }

        [Fact]
        public void ValidatePlan_CatchesBrokenCandidates()
        {
            DedupCandidateDto good = DedupCandidates.ActualCandidates[0];
            var broken = new List<DedupCandidateDto>
            {
                good,
                good, // معرف مكرر
                good with
                {
                    Id = "DEDUP-X",
                    Occurrences = 1,
                    EstimatedNetSavingLines = good.GrossSavingLines + 1,
                    EvidenceFiles = Array.Empty<string>(),
                    GuardrailsAr = Array.Empty<string>(),
                    PlanStepsAr = new[] { "احذف فورًا" },
                },
            };
            var problems = DedupCandidates.ValidatePlan(broken);
            Assert.Contains(problems, p => p.Contains("معرف مكرر"));
            Assert.Contains(problems, p => p.Contains("DEDUP-X"));
            Assert.True(problems.Count >= 5);
            Assert.Throws<ArgumentNullException>(
                () => DedupCandidates.ValidatePlan(null!));
            Assert.Throws<ArgumentNullException>(
                () => DedupCandidates.OrderedPlan(null!));
        }
    }
}
