using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.18.08: تسعير تراخيص مرن مدينة+نشاط — اختيار السعر
    /// الساري، الافتراضي سكني، تركيبة مفقودة توقف الحساب، لقطة
    /// الحساب، نسخ أسعار مدينة، ومنع تكرار التركيبة.
    /// </summary>
    public class FlexibleLicensePricing21808Tests
    {
        private static LicenseCostItem Row(
            int id, int city, int activity, string item, decimal price,
            DateTime? effective = null, bool active = true) => new()
            {
                Id = id,
                LicenseCityId = city,
                LicenseActivityId = activity,
                ItemName = item,
                UnitPrice = price,
                EffectiveFrom = effective ?? new DateTime(2024, 1, 1),
                IsActive = active
            };

        [Fact]
        public void SelectEffective_PicksCityActivityAndLatestEffective()
        {
            var rows = new[]
            {
                Row(1, 1, 1, "مسطح الدور الارضي", 1000),
                Row(2, 2, 1, "مسطح الدور الارضي", 1200),
                Row(3, 1, 3, "مسطح الدور الارضي", 1800),
                Row(4, 1, 1, "مسطح الدور الارضي", 1100, new DateTime(2026, 1, 1)),
                Row(5, 1, 1, "مسطح الدور الارضي", 9999, new DateTime(2027, 1, 1)),
                Row(6, 1, 1, "طول السور", 50, active: false),
            };
            var selected = LicensePricingService.SelectEffectivePriceRows(
                rows, 1, 1, new DateTime(2026, 12, 18));
            Assert.Single(selected);
            Assert.Equal(1100, selected[0].UnitPrice);
        }

        [Fact]
        public void AvailableActivities_OnlyPricedForCity_DefaultResidential()
        {
            var activities = new[]
            {
                new LicenseActivity { Id = 3, Name = "صناعي", IsActive = true },
                new LicenseActivity { Id = 1, Name = "سكني", IsActive = true },
                new LicenseActivity { Id = 2, Name = "تجاري", IsActive = true },
            };
            var rows = new[]
            {
                Row(1, 1, 3, "مسطح الدور الارضي", 1800),
                Row(2, 1, 1, "مسطح الدور الارضي", 1000),
                Row(3, 2, 2, "مسطح الدور الارضي", 1200),
            };
            var available = LicensePricingService.AvailableActivities(
                activities, rows, 1, new DateTime(2026, 12, 18));
            Assert.Equal(new[] { 1, 3 }, available.Select(a => a.Id).ToArray());
            Assert.Equal("سكني", LicensePricingService.DefaultActivity(available)!.Name);
        }

        [Fact]
        public void DuplicateCombination_SameDateBlocked_NewDateAllowed()
        {
            var rows = new[] { Row(1, 1, 1, "مسطح الدور الارضي", 1000) };
            Assert.True(LicensePricingService.IsDuplicateCombination(
                rows, Row(0, 1, 1, "مسطح الدور الأرضي", 1100)));
            Assert.False(LicensePricingService.IsDuplicateCombination(
                rows, Row(0, 1, 1, "مسطح الدور الارضي", 1100, new DateTime(2026, 1, 1))));
            Assert.False(LicensePricingService.IsDuplicateCombination(
                rows, Row(1, 1, 1, "مسطح الدور الارضي", 1000), excludeId: 1));
        }

        [Fact]
        public void PlanCopyCityPrices_CopiesLatestSkippingExisting()
        {
            var rows = new[]
            {
                Row(1, 1, 1, "مسطح الدور الارضي", 1000),
                Row(2, 1, 1, "مسطح الدور الارضي", 1100, new DateTime(2026, 1, 1)),
                Row(3, 1, 3, "مسطح الدور الارضي", 1800),
                Row(4, 2, 1, "مسطح الدور الارضي", 1100, new DateTime(2026, 1, 1)),
            };
            var planned = LicensePricingService.PlanCopyCityPrices(
                rows, 1, 2, new DateTime(2026, 12, 18));
            Assert.Single(planned);
            Assert.Equal(3, planned[0].LicenseActivityId);
            Assert.Equal(1800, planned[0].UnitPrice);
            Assert.Equal(2, planned[0].LicenseCityId);
        }

        private static Client PricedClient() => new()
        {
            ID = 7,
            ClientCode = "C-997",
            OwnerName = "عميل تجريبي",
            Model = "ب",
            GroundFloor = 1,
            LicenseCityId = 1,
            LicenseActivityId = 1,
            LicenseCity = new LicenseCity { Id = 1, Name = "العاشر من رمضان" },
            LicenseActivity = new LicenseActivity { Id = 1, Name = "سكني" },
        };

        private static ClientModelConfiguration Model() => new()
        {
            ModelName = "ب",
            DefaultGroundFloorArea = 100,
            DefaultFenceLength = 10,
        };

        [Fact]
        public void BuildFieldValues_UsesCityActivityPrice_AndSnapshot()
        {
            var rows = new List<LicenseCostItem>
            {
                Row(1, 1, 1, "مسطح الدور الارضي", 1000),
                Row(2, 2, 1, "مسطح الدور الارضي", 1200),
                Row(3, 1, 1, "طول السور", 50),
            };
            LicenseCostCalculationSnapshot? snapshot = null;
            var values = ClientTemplateFiles.BuildFieldValues(
                PricedClient(), Model(), rows, new AppSettings(),
                new DateTime(2026, 12, 18), null, s => snapshot = s);

            Assert.Contains("100,500", values["license.totalCost"]);
            Assert.NotNull(snapshot);
            Assert.Equal(100500, snapshot!.TotalCost);
            Assert.Equal("العاشر من رمضان", snapshot.CityName);
            Assert.Equal("سكني", snapshot.ActivityName);
            Assert.Contains("1000", snapshot.LinesJson);
        }

        [Fact]
        public void Migration_SeedsDefaultsAndAssignsExistingRows()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "SimpleAccountingAppNew.csproj")))
                root = Directory.GetParent(root)!.FullName;
            string migration = File.ReadAllText(Path.Combine(root, "Migrations",
                "20261218010000_AddFlexibleLicensePricing.cs"));
            Assert.Contains("'العاشر من رمضان'", migration);
            Assert.Contains("'سكني'", migration);
            Assert.Contains("UPDATE LicenseCostItems", migration);
            Assert.Contains("UPDATE Clients", migration);
            string snapshot = File.ReadAllText(Path.Combine(root, "Migrations",
                "AppDbContextModelSnapshot.cs"));
            Assert.Contains("LicenseCostCalculationSnapshots", snapshot);
            Assert.Contains("LicenseCities", snapshot);
            Assert.Contains("LicenseActivities", snapshot);
        }

        [Fact]
        public void BuildFieldValues_MissingCombination_ThrowsInsteadOfZero()
        {
            var rows = new List<LicenseCostItem>
            {
                Row(1, 2, 1, "مسطح الدور الارضي", 1200),
                Row(2, 2, 1, "طول السور", 60),
            };
            var ex = Assert.Throws<InvalidOperationException>(() =>
                ClientTemplateFiles.BuildFieldValues(
                    PricedClient(), Model(), rows, new AppSettings(),
                    new DateTime(2026, 12, 18)));
            Assert.Contains("لا يوجد سعر", ex.Message);
            Assert.Contains("العاشر من رمضان", ex.Message);
        }
    }
}
