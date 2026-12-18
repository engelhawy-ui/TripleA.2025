using System.Text.Json;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using static SimpleAccountingAppNew.Services.IndicativeLicenseCostsService;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// التكاليف الاسترشادية: جهاز موثق الصيغة، مجمعة تقديرية،
    /// تنمية صناعية للصناعي فقط، إعدادات قابلة للتعديل، ونقص
    /// البيانات يعرض سببًا بدل صفر صامت. الأرقام محسوبة يدويًا.
    /// </summary>
    public class IndicativeCosts21811Tests
    {
        // مساحات: بدروم 100 + أرضي 120 + متكرر 240 + غرف سطح 20
        // + خزان 10 = 490 م²، سور 60 م، أرض 276 م²، أعمال 500,000
        private static IndicativeInput Input(string activity = "سكني") => new(
            BasementArea: 100, GroundFloorArea: 120, MezzanineArea: 0,
            RepeatedFloorsArea: 240, RoofRoomsArea: 20, WaterTankArea: 10,
            FenceLength: 60, LandArea: 276, CurrentWorksValue: 500_000m,
            ActivityName: activity);

        [Fact]
        public void Residential_CityAndInsurance_NoIndustrial()
        {
            var result = Calculate(Input(), IndicativeSettings.Defaults);

            Assert.True(result.IsComplete);
            // قيمة أعمال الجهاز: 490×600 + 60×150 = 303,000
            var cityWorks = result.City!.Lines[0];
            Assert.True(cityWorks.IsReference);
            Assert.Equal(303_000m, cityWorks.Amount);
            // دمغات 0.45% = 1,363.50، إشغال 0.2% = 606، إصدار
            // 1,469.15، نوعية 120.20، طريق 276×25 = 6,900
            Assert.Equal(1_363.50m, result.City.Lines[1].Amount);
            Assert.Equal(606m, result.City.Lines[2].Amount);
            Assert.Equal(1_469.15m, result.City.Lines[3].Amount);
            Assert.Equal(120.20m, result.City.Lines[4].Amount);
            Assert.Equal(6_900m, result.City.Lines[5].Amount);
            // مجموع الرسوم 10,458.85 + ضريبة 14% = 1,464.24
            Assert.Equal(1_464.24m, result.City.Lines[6].Amount);
            Assert.Equal(11_923.09m, result.City.Total);
            // المجمعة: 500,000×0.003486 + 502.90 = 2,245.90
            Assert.Equal(2_245.90m, result.Insurance!.Total);
            // سكني: التنمية الصناعية لا تنطبق وبلا أرقام
            Assert.False(result.Industrial!.Applies);
            Assert.Empty(result.Industrial.Lines);
            Assert.Contains("لا تنطبق", result.Industrial.Note);
            Assert.Equal(14_168.99m, result.GrandTotal);
        }

        [Fact]
        public void Industrial_AddsIndustrialGroup_HandCalculated()
        {
            var result = Calculate(Input("صناعي"), IndicativeSettings.Defaults);

            Assert.True(result.IsComplete);
            Assert.True(result.Industrial!.Applies);
            // إصدار 1,343.90 + فحص 23 + تأمين 0.2% من 500,000 =
            // 1,000 + دمغات 0.45% = 2,250؛ المجموع 4,616.90
            // + ضريبة 14% = 646.37 ← الإجمالي 5,263.27
            Assert.Equal(1_343.90m, result.Industrial.Lines[0].Amount);
            Assert.Equal(23m, result.Industrial.Lines[1].Amount);
            Assert.Equal(1_000m, result.Industrial.Lines[2].Amount);
            Assert.Equal(2_250m, result.Industrial.Lines[3].Amount);
            Assert.Equal(646.37m, result.Industrial.Lines[4].Amount);
            Assert.Equal(5_263.27m, result.Industrial.Total);
            Assert.Contains("تأكيدك", result.Industrial.Note);
            // افتراضيًا لا تدخل التنمية الصناعية الإجمالي العام
            // حتى لا تزدوج مع رسوم الجهاز (الهيئة جهة إصدار
            // رخصة المنشآت الصناعية نفسها)، والإجمالي البديل
            // بإدخالها معروض موصوفًا
            Assert.False(result.GrandTotalIncludesIndustrial);
            Assert.Equal(14_168.99m, result.GrandTotal);
            Assert.Equal(19_432.26m, result.AlternativeGrandTotal);

            var included = Calculate(Input("صناعي"),
                IndicativeSettings.Defaults with
                { IncludeIndustrialInGrandTotal = true });
            Assert.True(included.GrandTotalIncludesIndustrial);
            Assert.Equal(19_432.26m, included.GrandTotal);
            Assert.Equal(14_168.99m, included.AlternativeGrandTotal);
        }

        [Fact]
        public void SettingsChange_ReflectsInCalculation()
        {
            var settings = IndicativeSettings.Defaults with
            {
                CityStampPercent = 1m,
                InsuranceFactor = 0.005m,
                InsuranceConstant = 0m
            };
            var result = Calculate(Input(), settings);

            // دمغات 1% من 303,000 = 3,030؛ الرسوم 12,125.35
            // + ضريبة 14% = 1,697.55 ← جهاز 13,822.90
            Assert.Equal(3_030m, result.City!.Lines[1].Amount);
            Assert.Equal(13_822.90m, result.City.Total);
            // مجمعة بمعامل جديد: 500,000×0.005 = 2,500
            Assert.Equal(2_500m, result.Insurance!.Total);
            Assert.Equal(16_322.90m, result.GrandTotal);
        }

        [Fact]
        public void MissingLandArea_ShowsReasonNotSilentZero()
        {
            var result = Calculate(
                Input() with { LandArea = null }, IndicativeSettings.Defaults);

            Assert.False(result.IsComplete);
            Assert.Contains(result.Problems, p => p.Contains("مساحة الأرض"));
            Assert.Null(result.City);
            Assert.Equal(0m, result.GrandTotal);
        }

        [Fact]
        public void MissingModel_AndMissingPrice_ShowReasons()
        {
            var client = new Client
            {
                Model = "نموذج غير موجود", GroundFloor = 1,
                LicenseCityId = 1, LicenseActivityId = 1,
                LicenseCity = new LicenseCity { Id = 1, Name = "العاشر من رمضان" },
                LicenseActivity = new LicenseActivity { Id = 1, Name = "سكني" },
                LandArea = 276
            };
            var noModel = ComputeCurrentWorksValue(
                client, null, Array.Empty<LicenseCostItem>(), DateTime.Today);
            Assert.Null(noModel.Value);
            Assert.Contains(noModel.Problems, p => p.Contains("غير موجود"));

            var model = new ClientModelConfiguration
            {
                ModelName = "نموذج غير موجود",
                DefaultGroundFloorArea = 120, DefaultFenceLength = 60
            };
            // سعر الأرضي موجود والسور مفقود لتركيبة المدينة×النشاط
            var rows = new List<LicenseCostItem>
            {
                new() { ItemName = "تكاليف الدور الأرضي", UnitPrice = 1000,
                    LicenseCityId = 1, LicenseActivityId = 1,
                    EffectiveFrom = new DateTime(2024, 1, 1), IsActive = true }
            };
            var missingPrice = ComputeCurrentWorksValue(
                client, model, rows, DateTime.Today);
            Assert.Null(missingPrice.Value);
            Assert.Contains(missingPrice.Problems,
                p => p.Contains("السور") && p.Contains("تكاليف التراخيص"));

            var input = BuildInput(client, model, missingPrice);
            var result = Calculate(input, IndicativeSettings.Defaults);
            Assert.False(result.IsComplete);
            Assert.NotEmpty(result.Problems);
        }

        [Fact]
        public void CurrentWorksValue_MirrorsSevenItemsLogic()
        {
            var client = new Client
            {
                Model = "ب", BasementCount = 1, GroundFloor = 1,
                RepeatedFloors = 2, RoofRooms = 1,
                HasWaterTank = true, HasMezzanineFloor = true,
                LicenseCityId = 1, LicenseActivityId = 1,
                LicenseCity = new LicenseCity { Id = 1, Name = "العاشر من رمضان" },
                LicenseActivity = new LicenseActivity { Id = 1, Name = "سكني" },
                LandArea = 276
            };
            var model = new ClientModelConfiguration
            {
                ModelName = "ب", DefaultBasementArea = 100,
                DefaultGroundFloorArea = 120, DefaultMezzanineArea = 30,
                DefaultRepeatedFloorArea = 120, DefaultRoofRoomsArea = 20,
                DefaultWaterTankArea = 10, DefaultFenceLength = 60
            };
            LicenseCostItem Row(string name, decimal price) => new()
            {
                ItemName = name, UnitPrice = price,
                LicenseCityId = 1, LicenseActivityId = 1,
                EffectiveFrom = new DateTime(2024, 1, 1), IsActive = true
            };
            var rows = new List<LicenseCostItem>
            {
                Row("تكاليف البدروم", 1000), Row("تكاليف الدور الأرضي", 1000),
                Row("تكاليف الميزانين", 1000), Row("تكاليف الدور المتكرر", 1000),
                Row("تكاليف غرف السطح", 1000), Row("تكاليف الخزان السفلي", 1000),
                Row("تكاليف السور", 250)
            };

            var works = ComputeCurrentWorksValue(client, model, rows, DateTime.Today);

            Assert.Empty(works.Problems);
            // (100+120+30+240+20+10)×1000 + 60×250 = 535,000
            Assert.Equal(535_000m, works.Value);
            Assert.Equal(7, works.Lines.Count);

            var input = BuildInput(client, model, works);
            Assert.Equal(276m, input.LandArea);
            Assert.Equal(30m, input.MezzanineArea);
            var result = Calculate(input, IndicativeSettings.Defaults);
            Assert.True(result.IsComplete);
            Assert.Equal(535_000m, result.CurrentWorksValue);
        }

        [Fact]
        public void OldSettingsFile_MissingFields_GetDefaults()
        {
            var settings = JsonSerializer.Deserialize<AppSettings>("{}")!;
            Assert.Equal(600m, settings.IndicativeCityWorksRatePerSqm);
            Assert.Equal(150m, settings.IndicativeCityFenceRatePerMeter);
            Assert.Equal(0.45m, settings.IndicativeCityStampPercent);
            Assert.Equal(0.2m, settings.IndicativeCityOccupancyPercent);
            Assert.Equal(1469.15m, settings.IndicativeCityIssuanceFee);
            Assert.Equal(120.20m, settings.IndicativeCitySpecificTax);
            Assert.Equal(25m, settings.IndicativeCityRoadOccupancyPerSqm);
            Assert.Equal(14m, settings.IndicativeCityVatPercent);
            Assert.Equal(0.003486m, settings.IndicativeInsuranceFactor);
            Assert.Equal(502.90m, settings.IndicativeInsuranceConstant);
            Assert.Equal(1343.90m, settings.IndicativeIndustrialIssuanceFee);
            Assert.Equal(23m, settings.IndicativeIndustrialInspectionFee);
            Assert.Equal(0.2m, settings.IndicativeIndustrialInsurancePercent);
            Assert.Equal(0.45m, settings.IndicativeIndustrialStampPercent);
            Assert.Equal(14m, settings.IndicativeIndustrialVatPercent);
            Assert.False(settings.IndicativeIncludeIndustrialInGrandTotal);
        }
    }
}
