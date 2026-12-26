using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تطبيع البحث العربي الموحد: الدليل الحي أن بحث «أحمد بركات»
    /// بالهمزة في ملخص أرصدة العملاء أعطى صفرًا لأن الاسم مخزّن
    /// «احمد بركات». التطبيع للمقارنة فقط على الطرفين — لا يغيّر
    /// بيانات مخزنة ولا يكسر مطابقة الأكواد والأرقام.
    /// بيانات اصطناعية فقط.
    /// </summary>
    public class ArabicSearchNormalizationTests
    {
        // ---------- قواعد التطبيع نفسها ----------

        [Theory]
        [InlineData("أحمد", "احمد")]          // همزة فوق
        [InlineData("إبراهيم", "ابراهيم")]    // همزة تحت
        [InlineData("آمنة", "امنه")]          // مدة + تاء مربوطة
        [InlineData("ٱلسلام", "السلام")]      // ألف وصل
        [InlineData("مدرسة", "مدرسه")]        // ة ← ه
        [InlineData("مصطفى", "مصطفي")]        // ى ← ي
        [InlineData("مؤسسة", "موسسه")]        // ؤ ← و
        [InlineData("رئيس", "رييس")]          // ئ ← ي
        [InlineData("أَحْمَد", "احمد")]        // تشكيل يُحذف
        [InlineData("احمـــد", "احمد")]        // تطويل يُحذف
        [InlineData("هٰذا", "هذا")]            // ألف خنجرية تُحذف
        [InlineData("قطعة ٢٩٧", "قطعه 297")]  // أرقام عربية مشرقية
        [InlineData("قطعة ۲۹۷", "قطعه 297")]  // أرقام فارسية
        [InlineData("  أحمد   بركات  ", "احمد بركات")] // مسافات
        [InlineData("C-901", "c-901")]        // كود: حالة أحرف فقط
        [InlineData("INV-100", "inv-100")]
        [InlineData("0100 084-3041", "0100 084-3041")] // فواصل الهاتف تبقى
        [InlineData("", "")]
        [InlineData("   ", "")]
        public void NormalizeForSearch_UnifiesArabicVariants(string input, string expected) =>
            Assert.Equal(expected, ArabicTextNormalizer.NormalizeForSearch(input));

        [Fact]
        public void NormalizeForSearch_NullIsEmpty() =>
            Assert.Equal(string.Empty, ArabicTextNormalizer.NormalizeForSearch(null));

        // ---------- الدليل الحي: ملخص أرصدة العملاء ----------

        private static ClientsSummaryPageContent.ClientSummary Summary(
            string name = "احمد بركات", string code = "C-901",
            string piece = "297", string neighborhood = "1",
            string district = "33") => new()
            {
                OwnerName = name,
                ClientCode = code,
                PieceNumber = piece,
                NeighborhoodNumber = neighborhood,
                DistrictNumber = district
            };

        [Theory]
        [InlineData("أحمد بركات")]   // الدليل الحي: همزة في البحث، بلا همزة في التخزين
        [InlineData("احمد بركات")]
        [InlineData("أحمد")]
        [InlineData("بركات أحمد")]   // ترتيب الكلمات لا يهم (AND)
        [InlineData("أَحْمَد بَرَكَات")] // تشكيل كامل في البحث
        [InlineData("احمــد")]       // تطويل
        [InlineData("c-901")]        // كود بحالة أحرف مختلفة
        [InlineData("C-901")]
        [InlineData("٢٩٧")]          // رقم قطعة بأرقام عربية
        [InlineData("أحمد 297")]     // كلمات موزعة على الاسم والقطعة
        [InlineData("")]
        [InlineData("   ")]
        public void ClientsSummarySearch_MatchesNormalized(string search) =>
            Assert.True(ClientsSummaryReportBuilder.MatchesSearch(Summary(), search));

        [Theory]
        [InlineData("أحمد سامي")]    // كلمة غير موجودة
        [InlineData("محمد بركات")]
        [InlineData("C-902")]
        [InlineData("298")]
        public void ClientsSummarySearch_RejectsNonMatching(string search) =>
            Assert.False(ClientsSummaryReportBuilder.MatchesSearch(Summary(), search));

        [Fact]
        public void ClientsSummarySearch_HamzaStoredPlainQuery_AndTehMarboutaBothWays()
        {
            // العكس: همزة وتاء مربوطة في التخزين، بحث بلا همزة وبهاء
            var client = Summary(name: "آمنة إبراهيم");
            Assert.True(ClientsSummaryReportBuilder.MatchesSearch(client, "امنه ابراهيم"));
            Assert.True(ClientsSummaryReportBuilder.MatchesSearch(client, "آمنة"));
            Assert.False(ClientsSummaryReportBuilder.MatchesSearch(client, "امنه سامي"));
        }

        // ---------- المطابقة المشتركة لكل القوائم ----------

        [Theory]
        [InlineData("موسسه", "مؤسسة النور")]     // ؤ
        [InlineData("مؤسسة", "موسسه النور")]
        [InlineData("رييس", "رئيس مجلس الإدارة")] // ئ
        [InlineData("مصطفي", "مصطفى كامل")]      // ى/ي
        [InlineData("فاطمه", "فاطمة الزهراء")]   // ة/ه
        [InlineData("01000843041", "0100 084-3041")] // هاتف بلا فواصل
        [InlineData("٠١٠٠٠٨٤٣٠٤١", "01000843041")]   // هاتف بأرقام عربية
        public void MatchesListQuery_NormalizesBothSides(string query, string field) =>
            Assert.True(GlobalSearchService.MatchesListQuery(new[] { field }, query));

        [Fact]
        public void MatchesListQuery_CodeWithLetters_DoesNotDegradeToDigits()
        {
            // «INV-100» لا يطابق هاتفًا فيه 100 (قاعدة البحث الشامل القائمة)
            Assert.False(GlobalSearchService.MatchesListQuery(
                new[] { "01001002222" }, "INV-100"));
            Assert.True(GlobalSearchService.MatchesListQuery(
                new[] { "INV-100" }, "inv-100"));
        }

        // ---------- مواضع بحث أخرى مرت على المطابقة الموحدة ----------

        [Fact]
        public void NotificationsSearch_MatchesHamzaVariantsInTitleAndMessage()
        {
            var all = new List<Notification>
            {
                new() { Id = 1, Title = "تنبيه احمد بركات", Message = "رصيد مستحق" },
                new() { Id = 2, Title = "تنبيه آخر", Message = "إيجار المكتب" },
            };

            Assert.Equal(new[] { 1 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.All, "أحمد",
                    NotificationExportSort.ScreenOrder).Select(n => n.Id));
            Assert.Equal(new[] { 2 },
                NotificationsReportBuilder.ApplyView(
                    all, NotificationExportFilter.All, "ايجار",
                    NotificationExportSort.ScreenOrder).Select(n => n.Id));
        }

        [Fact]
        public void OfficeExpensesSearch_MatchesHamzaVariants()
        {
            var expenses = new List<OfficeExpense>
            {
                new()
                {
                    ID = 1, ExpenseType = "مكتب", Category = "ايجار",
                    Description = "ايجار المكتب", Amount = 10000m,
                    Date = new DateTime(2026, 1, 5)
                },
                new()
                {
                    ID = 2, ExpenseType = "مكتب", Category = "لوازم",
                    Description = "ورق طابعة", Amount = 500m,
                    Date = new DateTime(2026, 1, 10), Receiver = "مكتبة النور"
                },
            };
            var snapshot = new OfficeExpensesFilterSnapshot
            {
                Year = 2026, MonthIndex = 0, MonthName = "الكل",
                ExpenseTypeFilter = "الكل", CategoryFilter = "الكل",
                Search = "إيجار",
                IssuedAt = new DateTime(2026, 3, 1),
                OfficeName = "مكتب تجريبي"
            };

            var byHamza = OfficeExpensesReportBuilder.ApplyFilters(expenses, snapshot);
            Assert.Equal(new[] { 1 }, byHamza.Select(e => e.ID));

            snapshot = new OfficeExpensesFilterSnapshot
            {
                Year = 2026, MonthIndex = 0, MonthName = "الكل",
                ExpenseTypeFilter = "الكل", CategoryFilter = "الكل",
                Search = "مكتبه النور", // ة/ه في المستلم
                IssuedAt = new DateTime(2026, 3, 1),
                OfficeName = "مكتب تجريبي"
            };
            var byTeh = OfficeExpensesReportBuilder.ApplyFilters(expenses, snapshot);
            Assert.Equal(new[] { 2 }, byTeh.Select(e => e.ID));
        }

        [Fact]
        public void FasterEntrySuggestions_MatchHamzaVariants_KeepOriginalSpelling()
        {
            var ranked = new[] { "إيجار المكتب", "كهرباء", "ايجار مخزن" };

            // بحث بلا همزة يجد الصياغتين، والمعروض بصياغته الأصلية
            Assert.Equal(new[] { "إيجار المكتب", "ايجار مخزن" },
                FasterEntryLogic.FilterSuggestions(ranked, "ايجار"));
            // المطابق تمامًا بعد التطبيع يُستبعد (هو ما كُتب أصلًا)
            Assert.DoesNotContain("إيجار المكتب",
                FasterEntryLogic.FilterSuggestions(ranked, "ايجار المكتب"));
        }
    }
}
