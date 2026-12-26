using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بحث القوائم الطويلة بالكتابة (بند 12) — منطق تطبيع/فلترة نقي
    /// ببيانات اصطناعية. السلوك البصري (تعليق الروابط، استعادة الاسم)
    /// في Controls/SearchableComboBox.cs ويُتحقق منه بصريًا على ويندوز.
    /// </summary>
    public class SearchableComboTests
    {
        private sealed class Row
        {
            public int Id { get; init; }
            public string Name { get; init; } = string.Empty;
            public string? Code { get; init; }
            public string? Phone { get; init; }
        }

        private static readonly Row[] Clients =
        {
            new() { Id = 0, Name = "كل العملاء" },
            new() { Id = 1, Name = "أحمد إبراهيم الشاذلي", Code = "C-58", Phone = "0100 084-3041" },
            new() { Id = 2, Name = "فاطمة الزهراء", Code = "C-59", Phone = "01112223334" },
            new() { Id = 3, Name = "مُحَمَّد علي", Code = "297", Phone = null },
        };

        private static string?[] Fields(Row r) => new[] { r.Name, r.Code, r.Phone };

        [Theory]
        [InlineData("احمد", "أحمد إبراهيم الشاذلي")]   // همزة على ألف
        [InlineData("ابراهيم", "أحمد إبراهيم الشاذلي")] // همزة تحت ألف
        [InlineData("فاطمه", "فاطمة الزهراء")]          // تاء مربوطة = هاء
        [InlineData("الشاذلى", "أحمد إبراهيم الشاذلي")] // ألف مقصورة = ياء
        [InlineData("محمد", "مُحَمَّد علي")]            // تشكيل محذوف
        [InlineData("الزهراء", "فاطمة الزهراء")]        // جزء من الاسم
        [InlineData("AHMED", "ahmed samy")]             // لاتيني بلا حساسية حالة
        public void Matches_ArabicNormalization(string query, string name)
        {
            Assert.True(SearchableComboLogic.Matches(query, name));
        }

        [Theory]
        [InlineData("خالد", "أحمد إبراهيم الشاذلي")]
        [InlineData("احمد خالد", "أحمد إبراهيم الشاذلي")] // كلمة غائبة = لا مطابقة
        [InlineData("فاطمه احمد", "فاطمة الزهراء")]
        public void Matches_NoMatch(string query, string name)
        {
            Assert.False(SearchableComboLogic.Matches(query, name));
        }

        [Fact]
        public void Matches_EmptyQuery_MatchesEverything()
        {
            Assert.True(SearchableComboLogic.Matches(null, "أي اسم"));
            Assert.True(SearchableComboLogic.Matches("   ", "أي اسم"));
            Assert.True(SearchableComboLogic.Matches("", null));
        }

        [Fact]
        public void Matches_AllTokensAcrossFields()
        {
            // الاسم في حقل ورقم القطعة/الكود في حقل آخر: AND عبر الحقول
            Assert.True(SearchableComboLogic.Matches(
                "احمد C-58", "أحمد إبراهيم", "C-58", null));
            Assert.True(SearchableComboLogic.Matches(
                "محمد ٢٩٧", "محمد علي", "297", null)); // أرقام عربية
            Assert.False(SearchableComboLogic.Matches(
                "احمد 297", "أحمد إبراهيم", "C-58", null));
        }

        [Fact]
        public void Matches_PhoneDigitsIgnoreSeparators()
        {
            Assert.True(SearchableComboLogic.Matches(
                "01000843041", "أحمد", null, "0100 084-3041"));
            Assert.True(SearchableComboLogic.Matches(
                "٠١٠٠٠٨٤٣٠٤١", "أحمد", null, "0100 084-3041"));
            Assert.False(SearchableComboLogic.Matches(
                "01009999999", "أحمد", null, "0100 084-3041"));
        }

        [Fact]
        public void Filter_KeepsPinnedAndAppliedSelection()
        {
            // «كل العملاء» مثبّت والاختيار المطبق (فاطمة) لا يُطرد من
            // العرض أثناء بحث لا يطابقهما، حتى لا يُصفَّر الاختيار
            var result = SearchableComboLogic.Filter(
                Clients, "احمد", Fields, pinned: Clients[0], keep: Clients[2]);
            Assert.Equal(new[] { 0, 1, 2 }, result.Select(r => r.Id).ToArray());
        }

        [Fact]
        public void Filter_NoMatches_OnlyPinnedAndKeepRemain()
        {
            var result = SearchableComboLogic.Filter(
                Clients, "اسم غير موجود", Fields,
                pinned: Clients[0], keep: Clients[1]);
            Assert.Equal(new[] { 0, 1 }, result.Select(r => r.Id).ToArray());
        }

        [Fact]
        public void Filter_EmptyQuery_ReturnsAllInOrder()
        {
            var result = SearchableComboLogic.Filter(Clients, " ", Fields);
            Assert.Equal(new[] { 0, 1, 2, 3 }, result.Select(r => r.Id).ToArray());
        }

        [Fact]
        public void Filter_SearchesExtraPathsNotOnlyName()
        {
            var byCode = SearchableComboLogic.Filter(Clients, "C-59", Fields);
            Assert.Equal(new[] { 2 }, byCode.Select(r => r.Id).ToArray());
            var byPhone = SearchableComboLogic.Filter(Clients, "01112223334", Fields);
            Assert.Equal(new[] { 2 }, byPhone.Select(r => r.Id).ToArray());
        }

        [Fact]
        public void FindEquivalent_SameReferenceFirst()
        {
            var found = SearchableComboLogic.FindEquivalent(
                Clients, Clients[2], r => r.Id);
            Assert.Same(Clients[2], found);
        }

        [Fact]
        public void FindEquivalent_ReloadedListMatchesByKey()
        {
            // القائمة أُعيد تحميلها أثناء البحث بنسخ جديدة من نفس السجلات
            var reloaded = Clients
                .Select(r => new Row { Id = r.Id, Name = r.Name })
                .ToList();
            var found = SearchableComboLogic.FindEquivalent(
                reloaded, Clients[1], r => r.Id);
            Assert.NotNull(found);
            Assert.Equal(1, found!.Id);
            Assert.NotSame(Clients[1], found);
        }

        [Fact]
        public void FindEquivalent_GoneOrNull_ReturnsNull()
        {
            Assert.Null(SearchableComboLogic.FindEquivalent(
                Clients, new Row { Id = 99, Name = "زال" }, r => r.Id));
            Assert.Null(SearchableComboLogic.FindEquivalent<Row>(
                Clients, null, r => r.Id));
            // بلا مفتاح ولا مرجع مشترك: لا مكافئ
            Assert.Null(SearchableComboLogic.FindEquivalent(
                Clients, new Row { Id = 1, Name = "أحمد" }));
        }

        [Theory]
        [InlineData("أحمد إبراهيم", "أحمد إبراهيم", true)]
        [InlineData("احمد ابراهيم", "أحمد إبراهيم", true)] // بعد التطبيع
        [InlineData("احمد", "أحمد إبراهيم", false)]        // بحث جزئي
        [InlineData("", "أحمد", false)]
        [InlineData("أحمد", null, false)]
        [InlineData("أحمد", "", false)]
        public void IsDisplayText_Cases(string? text, string? display, bool expected)
        {
            Assert.Equal(expected, SearchableComboLogic.IsDisplayText(text, display));
        }

        [Fact]
        public void Normalize_SameRulesAsGlobalSearch()
        {
            Assert.Equal(
                GlobalSearchService.Normalize("أحمد الشاذلى ٣٣"),
                SearchableComboLogic.Normalize("أحمد الشاذلى ٣٣"));
            Assert.Equal("احمد الشاذلي 33",
                SearchableComboLogic.Normalize("أحمد الشاذلى ٣٣"));
        }
        [Fact]
        public void UniqueMatch_SingleTypedName_CommitsThatClient()
        {
            // عيب حسابات العملاء: كتابة الاسم حتى بقى عميل واحد
            // معروضًا، لكن الاختيار لم يثبت فرفض زر رابط الكشف
            var found = SearchableComboLogic.UniqueMatch(
                Clients, "فاطمه", Fields, r => r.Name, pinned: Clients[0]);
            Assert.Same(Clients[2], found);
            // بحث يطابق أكثر من واحد أو لا أحد: لا تثبيت تخميني
            Assert.Null(SearchableComboLogic.UniqueMatch(
                Clients, "ا", Fields, r => r.Name, pinned: Clients[0]));
            Assert.Null(SearchableComboLogic.UniqueMatch(
                Clients, "خالد", Fields, r => r.Name, pinned: Clients[0]));
            Assert.Null(SearchableComboLogic.UniqueMatch(
                Clients, "  ", Fields, r => r.Name, pinned: Clients[0]));
            // المثبّت «كل العملاء» لا يُختار تلقائيًا أبدًا
            Assert.Null(SearchableComboLogic.UniqueMatch(
                Clients, "كل العملاء", Fields, r => r.Name,
                pinned: Clients[0]));
        }

        [Fact]
        public void ResolveSelection_UniqueTypedName_BeatsMissingSelection()
        {
            // لا اختيار مثبّت + اسم وحيد مكتوب = ذلك العميل،
            // فيعمل الكشف/الرابط على المعروض نفسه
            var resolved = SearchableComboLogic.ResolveSelection(
                Clients, null, "الزهراء", Fields, r => r.Name,
                pinned: Clients[0]);
            Assert.Same(Clients[2], resolved);
            // نص غامض بلا اختيار: null لا عميل عشوائي
            Assert.Null(SearchableComboLogic.ResolveSelection(
                Clients, null, "ا", Fields, r => r.Name,
                pinned: Clients[0]));
        }

        [Fact]
        public void ResolveClientSelection_AccountsForm_UniqueNameAndStaleGuard()
        {
            var clients = new[]
            {
                new Client
                {
                    ID = 10, ClientCode = "C-10",
                    OwnerName = "سميره تجريبية", PieceNumber = "278"
                },
                new Client
                {
                    ID = 11, ClientCode = "C-11",
                    OwnerName = "سمير تجريبي", PieceNumber = "100"
                }
            };
            // كتابة «سميره 278» تطابق واحدة وحدها رغم تشابه الاسمين
            Assert.Same(clients[0], AccountsContent.ResolveClientSelection(
                clients, null, "سميره 278"));
            // اختيار مثبّت ونصه اسم عرضه: يبقى
            Assert.Same(clients[1], AccountsContent.ResolveClientSelection(
                clients, clients[1], clients[1].DisplayName));
            // نص بحث وحيد لغير المثبّت: الوحيد هو المقصود
            Assert.Same(clients[0], AccountsContent.ResolveClientSelection(
                clients, clients[1], "C-10"));
            // نص لا يطابق أحدًا: لا إجراء على اختيار بائت
            Assert.Null(AccountsContent.ResolveClientSelection(
                clients, clients[1], "اسم غير موجود"));
            // نص الإرشاد قبل الاختيار لا يلغي اختيارًا مثبّتًا
            Assert.Same(clients[1], AccountsContent.ResolveClientSelection(
                clients, clients[1], AccountsContent.ChooseClientPrompt));
        }

    }
}