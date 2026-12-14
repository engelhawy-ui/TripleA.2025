using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات حساب «إجمالي المصروفات حسب الفلتر» في صفحة مصروفات المكتب.
    /// الخانة تجمع الصفوف المعروضة نفسها (ناتج ApplyFilters بلقطة الشاشة)
    /// بدالة ComputeFilterTotal نفسها التي يبني بها التصدير ملخصه،
    /// فتُختبر هنا المطابقة الثلاثية: مجموع الصفوف = الخانة = التصدير.
    /// بيانات اصطناعية فقط — لا قاعدة حقيقية ولا Drive.
    /// </summary>
    public class OfficeExpensesFilterTotalTests
    {
        private static OfficeExpense Expense(
            int id, string type, string category, string description,
            decimal amount, DateTime date, string? receiver = null) => new()
            {
                ID = id,
                ExpenseType = type,
                Category = category,
                Description = description,
                Amount = amount,
                Date = date,
                Receiver = receiver,
                PaymentMethod = "كاش"
            };

        private static List<OfficeExpense> Sample() => new()
        {
            Expense(1, "مكتب", "إيجار", "إيجار المكتب", 10000m, new DateTime(2026, 1, 5)),
            Expense(2, "مكتب", "لوازم مكتبية", "ورق وحبر طابعة", 500m, new DateTime(2026, 1, 10),
                receiver: "مكتبة النور"),
            Expense(3, "شخصي", "أكل", "مطعم مع الأسرة", 800m, new DateTime(2026, 1, 12)),
            Expense(4, "شخصي", "أخرى", "هدية", 300m, new DateTime(2026, 2, 2)),
            Expense(5, "مكتب", "أخرى", "صيانة طارئة", 1200m, new DateTime(2026, 2, 3)),
            Expense(6, "مكتب", "إيجار", "إيجار سنة سابقة", 9000m, new DateTime(2025, 12, 5))
        };

        private static OfficeExpensesFilterSnapshot Snapshot(
            string type = "الكل", string category = "الكل", string search = "",
            int year = 2026, int monthIndex = 0, string monthName = "الكل") => new()
            {
                Year = year,
                MonthIndex = monthIndex,
                MonthName = monthName,
                ExpenseTypeFilter = type,
                CategoryFilter = category,
                Search = search,
                IssuedAt = new DateTime(2026, 3, 1, 10, 0, 0),
                OfficeName = "مكتب تجريبي",
                UserName = "مستخدم تجريبي"
            };

        /// <summary>نفس مسار الشاشة: تصفية باللقطة ثم جمع الصفوف المعروضة.</summary>
        private static (List<OfficeExpense> Displayed, OfficeExpensesFilterTotal Totals)
            ScreenTotal(List<OfficeExpense> data, OfficeExpensesFilterSnapshot snapshot)
        {
            var displayed = OfficeExpensesReportBuilder.ApplyFilters(data, snapshot);
            return (displayed, OfficeExpensesReportBuilder.ComputeFilterTotal(displayed, snapshot));
        }

        [Fact]
        public void AllTypes_OfficePlusPersonalEqualsTotal_MatchesDisplayedRows()
        {
            var (displayed, totals) = ScreenTotal(Sample(), Snapshot());

            Assert.True(totals.IsAllTypes);
            Assert.Equal(5, totals.Count);
            Assert.Equal(displayed.Count, totals.Count);
            Assert.Equal(12800m, totals.Total);
            Assert.Equal(displayed.Sum(o => o.Amount), totals.Total);
            Assert.Equal(11700m, totals.OfficeTotal);
            Assert.Equal(3, totals.OfficeCount);
            Assert.Equal(1100m, totals.PersonalTotal);
            Assert.Equal(2, totals.PersonalCount);
            Assert.Equal(0, totals.UnknownCount);
            // بلا ازدواج: مكتب + شخصي = الإجمالي، والعدد كذلك
            Assert.Equal(totals.Total, totals.OfficeTotal + totals.PersonalTotal);
            Assert.Equal(totals.Count, totals.OfficeCount + totals.PersonalCount);
            Assert.Equal("سنة 2026", totals.PeriodText);
        }

        [Theory]
        [InlineData("مكتب", 11700, 3)]
        [InlineData("شخصي", 1100, 2)]
        public void SingleType_TotalIsThatTypeOnly_NoBreakdown(
            string type, int expectedTotal, int expectedCount)
        {
            var (displayed, totals) = ScreenTotal(Sample(), Snapshot(type: type));

            Assert.False(totals.IsAllTypes);
            Assert.Equal((decimal)expectedTotal, totals.Total);
            Assert.Equal(expectedCount, totals.Count);
            Assert.Equal(displayed.Sum(o => o.Amount), totals.Total);
            Assert.All(displayed, o => Assert.Equal(type, o.ExpenseType));
            // البند الآخر صفر صراحة، فلا يتسرب شيء للإجمالي
            if (type == "مكتب")
            {
                Assert.Equal(totals.Total, totals.OfficeTotal);
                Assert.Equal(0m, totals.PersonalTotal);
            }
            else
            {
                Assert.Equal(totals.Total, totals.PersonalTotal);
                Assert.Equal(0m, totals.OfficeTotal);
            }
        }

        [Fact]
        public void CategoryFilter_AppliesAcrossTypes_WithoutMixing()
        {
            // «أخرى» موجودة مكتبًا وشخصيًا: الإجمالي مجموعهما مفصولًا
            var (_, totals) = ScreenTotal(Sample(), Snapshot(category: "أخرى"));
            Assert.Equal(1500m, totals.Total);
            Assert.Equal(1200m, totals.OfficeTotal);
            Assert.Equal(300m, totals.PersonalTotal);
            Assert.Equal(2, totals.Count);

            var (_, rent) = ScreenTotal(Sample(), Snapshot(category: "إيجار"));
            Assert.Equal(10000m, rent.Total); // إيجار 2025 خارج الفترة
            Assert.Equal(1, rent.Count);
        }

        [Theory]
        [InlineData("طابعة", 500, 1)]   // بحث في الوصف
        [InlineData("النور", 500, 1)]   // بحث في المستلم
        [InlineData("إيجار", 10000, 1)] // بحث في الفئة/الوصف داخل السنة
        public void SearchFilter_AppliesToTotal(string search, int expected, int count)
        {
            var (displayed, totals) = ScreenTotal(Sample(), Snapshot(search: search));
            Assert.Equal((decimal)expected, totals.Total);
            Assert.Equal(count, totals.Count);
            Assert.Equal(displayed.Sum(o => o.Amount), totals.Total);
        }

        [Fact]
        public void PeriodFilter_MonthAndYear_ApplyWithPeriodText()
        {
            var (_, february) = ScreenTotal(Sample(),
                Snapshot(monthIndex: 2, monthName: "فبراير"));
            Assert.Equal(1500m, february.Total);
            Assert.Equal(2, february.Count);
            Assert.Equal("فبراير 2026", february.PeriodText);
            Assert.Equal(february.Total, february.OfficeTotal + february.PersonalTotal);

            var (_, previousYear) = ScreenTotal(Sample(), Snapshot(year: 2025));
            Assert.Equal(9000m, previousYear.Total);
            Assert.Equal(1, previousYear.Count);
            Assert.Equal("سنة 2025", previousYear.PeriodText);
        }

        [Fact]
        public void CombinedFilters_TypeCategoryMonthSearch_AllApply()
        {
            var (displayed, totals) = ScreenTotal(Sample(), Snapshot(
                type: "شخصي", category: "أكل", search: "مطعم",
                monthIndex: 1, monthName: "يناير"));

            Assert.Single(displayed);
            Assert.Equal(800m, totals.Total);
            Assert.Equal(1, totals.Count);
            Assert.Equal("يناير 2026", totals.PeriodText);

            // نفس التركيبة بنوع مخالف: صفر، لا إجمالي النوع الآخر
            var (_, none) = ScreenTotal(Sample(), Snapshot(
                type: "مكتب", category: "أكل", search: "مطعم",
                monthIndex: 1, monthName: "يناير"));
            Assert.Equal(0m, none.Total);
            Assert.Equal(0, none.Count);
        }

        [Fact]
        public void ZeroMovements_TotalAndPartitionsAreZero_PeriodStillShown()
        {
            var (displayed, totals) = ScreenTotal(Sample(),
                Snapshot(search: "لا يوجد هذا النص", monthIndex: 3, monthName: "مارس"));

            Assert.Empty(displayed);
            Assert.Equal(0m, totals.Total);
            Assert.Equal(0, totals.Count);
            Assert.Equal(0m, totals.OfficeTotal + totals.PersonalTotal + totals.UnknownTotal);
            Assert.True(totals.IsAllTypes);
            Assert.Equal("مارس 2026", totals.PeriodText);
        }

        [Fact]
        public void UnknownType_GetsOwnPartition_SumStillEqualsTotal()
        {
            var data = Sample();
            data.Add(Expense(7, "", "أخرى", "قيد قديم بلا نوع", 250m, new DateTime(2026, 1, 20)));

            var (_, totals) = ScreenTotal(data, Snapshot());

            Assert.Equal(13050m, totals.Total);
            Assert.Equal(11700m, totals.OfficeTotal);
            Assert.Equal(1100m, totals.PersonalTotal);
            Assert.Equal(250m, totals.UnknownTotal);
            Assert.Equal(1, totals.UnknownCount);
            // لا يُبتلع في مكتب/شخصي ولا يضيع من الجمع
            Assert.Equal(totals.Total,
                totals.OfficeTotal + totals.PersonalTotal + totals.UnknownTotal);
            Assert.Equal(totals.Count,
                totals.OfficeCount + totals.PersonalCount + totals.UnknownCount);
        }

        [Fact]
        public void ComputeFilterTotal_SumsGivenRows_DoesNotRefilter()
        {
            // ضمان المصدر الواحد: الدالة تجمع ما عُرض فعلًا كما هو،
            // حتى لو خالفت الصفوف اللقطة — التصفية مسؤولية ApplyFilters وحدها
            var displayed = new List<OfficeExpense>
            {
                Expense(6, "مكتب", "إيجار", "إيجار سنة سابقة", 9000m, new DateTime(2025, 12, 5))
            };
            var totals = OfficeExpensesReportBuilder.ComputeFilterTotal(displayed, Snapshot());

            Assert.Equal(9000m, totals.Total);
            Assert.Equal(1, totals.Count);
            Assert.Equal("سنة 2026", totals.PeriodText);
        }

        public static IEnumerable<object[]> ExportSnapshots()
        {
            yield return new object[] { Snapshot() };
            yield return new object[] { Snapshot(type: "مكتب") };
            yield return new object[] { Snapshot(type: "شخصي", category: "أخرى") };
            yield return new object[] { Snapshot(search: "طابعة") };
            yield return new object[] { Snapshot(monthIndex: 2, monthName: "فبراير") };
            yield return new object[] { Snapshot(search: "لا يوجد هذا النص") };
        }

        [Theory]
        [MemberData(nameof(ExportSnapshots))]
        public void ScreenTotal_MatchesExportSnapshot_ForSameFilter(
            OfficeExpensesFilterSnapshot snapshot)
        {
            var data = Sample();
            var (displayed, totals) = ScreenTotal(data, snapshot);

            var doc = OfficeExpensesReportBuilder.BuildDocument(
                data, new Dictionary<int, string>(), snapshot);
            var metrics = doc.Sections.OfType<SummarySection>().Single().Metrics;
            var details = doc.Sections.OfType<TableSection>()
                .Single(t => t.Title == "تفاصيل المصروفات");

            // ملخص التصدير = خانة الشاشة = مجموع الصفوف المعروضة
            Assert.Equal(totals.Total,
                metrics.Single(m => m.Label == "الإجمالي الكلي").Value.Number);
            Assert.Equal((decimal)totals.Count,
                metrics.Single(m => m.Label == "عدد الصفوف").Value.Number);
            Assert.Equal(totals.OfficeTotal,
                metrics.Single(m => m.Label.StartsWith("إجمالي مصروفات المكتب")).Value.Number);
            Assert.Equal(totals.PersonalTotal,
                metrics.Single(m => m.Label.StartsWith("إجمالي المصروفات الشخصية")).Value.Number);
            Assert.Equal(displayed.Sum(o => o.Amount), totals.Total);
            // عمود المبلغ (6) في جدول التفاصيل يجمع للإجمالي نفسه
            Assert.Equal(totals.Total, details.SumDataRows(6));
            Assert.Equal(snapshot.PeriodText, doc.Header.PeriodText);
            Assert.Equal(totals.PeriodText, doc.Header.PeriodText);
        }
    }
}
