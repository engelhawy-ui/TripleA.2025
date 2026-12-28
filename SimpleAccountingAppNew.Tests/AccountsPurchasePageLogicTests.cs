using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// مشرف A (معمارية كاتب 3): قفل سلوك المنطق النقي المستخرج
    /// من صفحتي الحسابات وفواتير الشراء كما كان في الصفحتين،
    /// مع حارسي الإدخال الصغيرين (رقم PI- مشوّه لا يوقف إنشاء
    /// فاتورة، و«Default Address» بمسافات حولها لا تظهر عنوانًا).
    /// </summary>
    public class AccountsPurchasePageLogicTests
    {
        [Fact]
        public void NextInvoiceNumber_MaxSuffixPlusOne_IgnoresMalformed()
        {
            Assert.Equal("PI-1",
                PurchaseInvoicesPageLogic.NextInvoiceNumber(
                    System.Array.Empty<string>()));
            Assert.Equal("PI-128",
                PurchaseInvoicesPageLogic.NextInvoiceNumber(
                    new[] { "PI-3", "PI-127", "PI-42" }));
            // أرقام يدوية/قديمة مشوّهة تُتجاهل ولا ترمي
            Assert.Equal("PI-6",
                PurchaseInvoicesPageLogic.NextInvoiceNumber(
                    new[] { "PI-5", "PI-", "PI", "", "XX-99", "PI-abc" }));
        }

        [Fact]
        public void ItemsTotal_QuantityTimesUnitPrice_NullsAreZero()
        {
            var items = new[]
            {
                new PurchaseInvoiceItem
                    { Quantity = 2m, UnitPrice = 150.50m },
                new PurchaseInvoiceItem
                    { Quantity = null, UnitPrice = 999m },
                new PurchaseInvoiceItem
                    { Quantity = 3m, UnitPrice = null },
            };
            Assert.Equal(301.00m,
                PurchaseInvoicesPageLogic.ItemsTotal(items));
        }

        [Fact]
        public void ContractAndProjectDisplay_FallbacksAndTrim()
        {
            var contract = new ProfessionalSupervisionContract
            {
                ID = 7,
                ContractNumber = "  SUP-2026-003 ",
                ProjectName = " قطعة 278 ",
                FeesPercentage = 4.5m
            };
            // النسبة بتنسيق الثقافة الحالية كما في الصفحة أصلًا
            string pct = $"{4.5m:0.####}%";
            Assert.Equal($"SUP-2026-003 — قطعة 278 — {pct}",
                PurchaseInvoicesPageLogic.ContractDisplay(contract));

            contract.ContractNumber = "";
            contract.ProjectName = "";
            Assert.Equal($"عقد #7 — {pct}",
                PurchaseInvoicesPageLogic.ContractDisplay(contract));

            var project = new SiteProject
                { Id = 9, ProjectCode = "", ProjectName = "مشروع أ" };
            Assert.Equal("مشروع #9 — مشروع أ",
                PurchaseInvoicesPageLogic.ProjectDisplay(project));
        }

        [Fact]
        public void CleanSetting_DefaultAddressEvenPadded_IsNull()
        {
            Assert.Null(AccountsPageLogic.CleanSetting(null));
            Assert.Null(AccountsPageLogic.CleanSetting("   "));
            Assert.Null(AccountsPageLogic.CleanSetting("Default Address"));
            Assert.Null(
                AccountsPageLogic.CleanSetting("  Default Address  "));
            Assert.Equal("مول الشركة العربية",
                AccountsPageLogic.CleanSetting("  مول الشركة العربية "));
        }

        [Fact]
        public void CityDisplay_ZeroOrBlank_IsUnspecified()
        {
            Assert.Equal("غير محددة", AccountsPageLogic.CityDisplay(null));
            Assert.Equal("غير محددة", AccountsPageLogic.CityDisplay("0"));
            Assert.Equal("غير محددة", AccountsPageLogic.CityDisplay(" ٠ "));
            Assert.Equal("العاشر من رمضان",
                AccountsPageLogic.CityDisplay(" العاشر من رمضان "));
        }

        [Fact]
        public void BalanceTotals_ExpenseIncludesSupervisionFees()
        {
            var totals = AccountsPageLogic.ComputeBalanceTotals(
                totalIncome: 1000m, officeExpense: 600m,
                supervisionFees: 45m);
            Assert.Equal(645m, totals.TotalExpense);
            Assert.Equal(355m, totals.RemainingBalance);
            Assert.Null(AccountsPageLogic.SupervisionFeesNoteText(0m, 600m));
            Assert.NotNull(
                AccountsPageLogic.SupervisionFeesNoteText(45m, 600m));
        }
    }
}
