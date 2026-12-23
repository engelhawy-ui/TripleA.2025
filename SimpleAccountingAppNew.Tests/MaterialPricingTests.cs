using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services;
using Xunit;
using static SimpleAccountingAppNew.Services.MaterialPricingLogic;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 4: أسعار خامات قابلة للتعديل بلا أسعار مخترعة، وتسعير
    /// استرشادي فوري بكميات المستخدم مع تنبيه أنه ليس عرض سعر.
    /// </summary>
    public class MaterialPricingTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-material-pricing-" +
            Guid.NewGuid().ToString("N"));

        public MaterialPricingTests() => Directory.CreateDirectory(_dir);
        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string BookPath(string name = "price-book.json") =>
            Path.Combine(_dir, name);

        [Fact]
        public void Defaults_AreNamesAndUnitsOnly_NoInventedPrices()
        {
            var defaults = PriceBookService.Defaults();
            Assert.Contains(defaults, i => i.Key == PriceBookService.Keys.SteelKg);
            Assert.Contains(defaults, i => i.Key == PriceBookService.Keys.CementBag);
            Assert.Contains(defaults, i => i.Key == PriceBookService.Keys.SandM3);
            Assert.Contains(defaults, i => i.Key == PriceBookService.Keys.GravelM3);
            Assert.All(defaults, i =>
            {
                Assert.Equal(0, i.LastPrice);
                Assert.Equal("", i.Source);
                Assert.Equal(default, i.UpdatedAt);
                Assert.True(i.IsSeed);
                Assert.Equal("لم يُدخل سعر بعد", i.StatusText);
            });

            var book = new PriceBookService(BookPath(),
                seedFromQuantitySettings: false);
            Assert.All(book.GetAll(), i => Assert.Equal(0, i.LastPrice));
        }

        [Fact]
        public void LegacyUnconfirmedSeed_IsZeroed_ConfirmedAndUserPricesKept()
        {
            string path = BookPath();
            File.WriteAllText(path, """
                {"Version":1,"Items":[
                  {"Key":"steel_kg","NameAr":"حديد تسليح","UnitAr":"كجم",
                   "LastPrice":45,"UpdatedAt":"0001-01-01T00:00:00",
                   "IsSeed":true,"History":[]},
                  {"Key":"cement_bag","NameAr":"أسمنت","UnitAr":"شيكارة",
                   "LastPrice":310,"UpdatedAt":"2026-12-20T00:00:00",
                   "IsSeed":false,
                   "History":[{"Price":310,"At":"2026-12-20T00:00:00"}]},
                  {"Key":"sand_m3","NameAr":"رمل","UnitAr":"م³",
                   "LastPrice":275,"UpdatedAt":"0001-01-01T00:00:00",
                   "IsSeed":true,"History":[]}
                ]}
                """);

            var book = new PriceBookService(path,
                seedFromQuantitySettings: false);
            // بذرة قديمة لم يؤكدها المستخدم: صُفّرت
            Assert.Equal(0, book.GetPrice(PriceBookService.Keys.SteelKg));
            // سعر مؤكد بتاريخ: كما هو
            var cement = book.GetItem(PriceBookService.Keys.CementBag);
            Assert.Equal(310, cement!.LastPrice);
            Assert.False(cement.IsSeed);
            // قيمة مختلفة عن البذرة (من إعدادات المستخدم): لا تُمس
            Assert.Equal(275, book.GetPrice(PriceBookService.Keys.SandM3));
            // بنود جديدة أُكملت بصفر
            Assert.Equal(0, book.GetPrice(PriceBookService.Keys.GypsumBag));
        }

        [Fact]
        public void UpdateItem_SavesPriceUnitDateSource_AndClearingPrice()
        {
            var book = new PriceBookService(BookPath(),
                seedFromQuantitySettings: false);
            var date = DateTime.Today.AddDays(-2);
            Assert.True(book.UpdateItem(PriceBookService.Keys.SteelKg,
                "حديد تسليح", "كجم", 52.5, "فاتورة مورد تجريبية", date));

            var reread = new PriceBookService(BookPath(),
                seedFromQuantitySettings: false);
            var item = reread.GetItem(PriceBookService.Keys.SteelKg)!;
            Assert.Equal(52.5, item.LastPrice);
            Assert.Equal("فاتورة مورد تجريبية", item.Source);
            Assert.Equal(date, item.UpdatedAt);
            Assert.False(item.IsSeed);
            Assert.Single(item.History);
            Assert.Equal("فاتورة مورد تجريبية", item.History[0].Source);

            // تاريخ مستقبلي وبيانات ناقصة: رفض بلا تغيير
            Assert.False(reread.UpdateItem(PriceBookService.Keys.SteelKg,
                "حديد تسليح", "كجم", 60, "", DateTime.Today.AddDays(1)));
            Assert.False(reread.UpdateItem(PriceBookService.Keys.SteelKg,
                "", "كجم", 60, ""));
            Assert.Equal(52.5,
                reread.GetPrice(PriceBookService.Keys.SteelKg));

            // تصفير السعر: بلا تاريخ، والسجل التاريخي باقٍ
            Assert.True(reread.UpdateItem(PriceBookService.Keys.SteelKg,
                "حديد تسليح", "كجم", 0, ""));
            var cleared = reread.GetItem(PriceBookService.Keys.SteelKg)!;
            Assert.Equal(0, cleared.LastPrice);
            Assert.Equal(default, cleared.UpdatedAt);
            Assert.Single(cleared.History);
        }

        [Fact]
        public void CustomItem_AddDuplicateRejected_DeleteCustomOnly()
        {
            var book = new PriceBookService(BookPath(),
                seedFromQuantitySettings: false);
            var created = book.AddCustomItem("حديد تسليح 16 مم", "طن",
                52000, "عرض مورد", DateTime.Today);
            Assert.NotNull(created);
            Assert.True(created!.IsCustom);
            Assert.Null(book.AddCustomItem("حديد تسليح 16 مم", "طن", 1, ""));
            Assert.False(book.DeleteCustomItem(
                PriceBookService.Keys.SteelKg));
            Assert.True(book.DeleteCustomItem(created.Key));
            Assert.Null(book.GetItem(created.Key));
        }

        private static LineInput Line(string name, decimal price, decimal qty,
            DateTime? updated = null, bool unconfirmed = false,
            string source = "مصدر تجريبي") =>
            new(name, name, "وحدة", price, qty,
                updated ?? DateTime.Today, unconfirmed, source);

        [Fact]
        public void Calculate_TotalsContingencyOtherAndPerSqm()
        {
            var result = Calculate(new[]
            {
                Line("حديد", 50m, 1000m),      // 50,000
                Line("أسمنت", 300m, 100m),     // 30,000
                Line("رمل", 250m, 0m),         // غير مستخدم
            }, contingencyPercent: 5m, otherCosts: 2000m, areaSqm: 200m);

            Assert.True(result.IsComplete);
            Assert.Equal(2, result.Lines.Count);
            Assert.Equal(80000m, result.Subtotal);
            Assert.Equal(4000m, result.ContingencyAmount);
            Assert.Equal(86000m, result.GrandTotal);
            Assert.Equal(430m, result.PerSqm);
        }

        [Fact]
        public void Calculate_MissingPriceIsIncompleteNotSilentZero()
        {
            var result = Calculate(new[]
            {
                Line("حديد", 50m, 100m),
                Line("سن", 0m, 20m, updated: null, source: ""),
            });
            Assert.False(result.IsComplete);
            Assert.Equal(5000m, result.Subtotal);
            Assert.Contains(result.Warnings, w => w.Contains("لا سعر مدخل"));
        }

        [Fact]
        public void Calculate_StaleUnconfirmedAndSourcelessWarn_NegativesProblem()
        {
            var today = new DateTime(2026, 12, 23);
            var result = Calculate(new[]
            {
                Line("حديد", 50m, 10m, updated: today.AddDays(-45),
                    source: ""),
                Line("أسمنت", 300m, 10m, updated: today, unconfirmed: true),
            }, today: today);
            Assert.Contains(result.Warnings, w => w.Contains("منذ 45 يومًا"));
            Assert.Contains(result.Warnings, w => w.Contains("لا مصدر مسجل"));
            Assert.Contains(result.Warnings, w => w.Contains("غير مؤكد"));

            var bad = Calculate(new[] { Line("رمل", 250m, -1m) },
                contingencyPercent: 150m, today: today);
            Assert.False(bad.IsComplete);
            Assert.NotEmpty(bad.Problems);
        }

        [Fact]
        public void Summary_CarriesDisclaimerSourceAndDate()
        {
            var result = Calculate(new[]
            {
                Line("حديد تسليح", 50m, 100m,
                    updated: new DateTime(2026, 12, 20),
                    source: "فاتورة تجريبية"),
            });
            string text = BuildSummary("قطعة تجريبية — الأساسات", result,
                new DateTime(2026, 12, 23));
            Assert.Contains("ليس عرض سعر", text);
            Assert.Contains("فاتورة تجريبية", text);
            Assert.Contains("2026/12/20", text);
            Assert.Contains("5,000.00", text);
        }

        [Theory]
        [InlineData("١٢٣٫٥", 123.5)]
        [InlineData("1,250.75", 1250.75)]
        [InlineData("12,5", 12.5)]
        [InlineData(" 42 ", 42)]
        public void TryParseDecimal_ArabicAndSeparators(string text,
            double expected)
        {
            Assert.True(TryParseDecimal(text, out decimal value));
            Assert.Equal((decimal)expected, value);
            Assert.False(TryParseDecimal("", out _));
            Assert.True(TryParseDecimal("", out decimal zero,
                emptyIsZero: true));
            Assert.Equal(0m, zero);
            Assert.False(TryParseDecimal("abc", out _));
        }
    }
}
