using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تعبئة نموذجي عقود الترخيص والإشراف ذاتيًا (بند 13): نسخ لقطة
    /// من العميل/المهندس/إعدادات المكتب، وعدم الطغيان على تعديل
    /// يدوي أو بيانات عقد قائم، والاستبدال الصريح وحده بعد تأكيد.
    /// بيانات اصطناعية فقط — لا قاعدة حقيقية ولا واجهة.
    /// </summary>
    public class ContractAutoFillTests
    {
        private static Client SampleClient() => new()
        {
            OwnerName = "عميل تجريبي",
            Address = "عنوان تجريبي",
            CityAndGovernorate = "مدينة العميل",
            PhoneNumber = "01000000000",
            IDCardNumber = "12345678901234",
            PieceNumber = "297",
            NeighborhoodNumber = "33",
            DistrictNumber = "1",
            LandArea = 209.50m,
            PieceCity = "العاشر من رمضان",
            PieceGovernorate = "الشرقية",
            BasementCount = 1,
            GroundFloor = 1,
            RepeatedFloors = 3,
            RoofRooms = 1,
            HasWaterTank = true
        };

        private static string FillValue(
            IReadOnlyList<ContractFieldFill> fills, string key)
            => fills.Single(f => f.Key == key).Value;

        // ---------- بناء اللقطة من المصادر ----------

        [Fact]
        public void ClientFills_CopyPlotAndAddressSnapshot()
        {
            var fills = ContractAutoFillLogic.ClientFills(SampleClient());

            Assert.Equal("297", FillValue(fills, ContractAutoFillLogic.PlotNumberKey));
            // بلا صفر زائد من 209.50
            Assert.Equal("209.5", FillValue(fills, ContractAutoFillLogic.PlotAreaKey));
            // مدينة القطعة ومحافظتها تسبقان مدينة العميل
            Assert.Equal("العاشر من رمضان، الشرقية",
                FillValue(fills, ContractAutoFillLogic.PlotLocationKey));
            // المعنى المحفوظ كما كان: الحي NeighborhoodNumber والمجاورة DistrictNumber
            Assert.Equal("33", FillValue(fills, ContractAutoFillLogic.PlotDistrictKey));
            Assert.Equal("1", FillValue(fills, ContractAutoFillLogic.PlotNeighborhoodKey));
            Assert.Contains("الاسم: عميل تجريبي",
                FillValue(fills, ContractAutoFillLogic.ClientAddressKey));
            Assert.Equal("البدروم السفلي و الدور الأرضي و 3 أدوار متكررة و غرف السطح و خزان مياه",
                FillValue(fills, ContractAutoFillLogic.BuildingModelKey));
        }

        [Fact]
        public void ClientFills_SkipEmptyLinesAndFallBackToClientCity()
        {
            var client = new Client
            {
                OwnerName = "اسم فقط",
                CityAndGovernorate = "مدينة العميل",
                LandArea = 0
            };

            var fills = ContractAutoFillLogic.ClientFills(client);

            Assert.Equal("الاسم: اسم فقط\nالمدينة: مدينة العميل",
                FillValue(fills, ContractAutoFillLogic.ClientAddressKey));
            Assert.Equal("مدينة العميل",
                FillValue(fills, ContractAutoFillLogic.PlotLocationKey));
            // مساحة صفر = غياب، لا «0» في لقطة العقد
            Assert.Equal(string.Empty,
                FillValue(fills, ContractAutoFillLogic.PlotAreaKey));
        }

        [Fact]
        public void Fills_AreSnapshotCopy_NotLiveLinkToSource()
        {
            var client = SampleClient();
            var engineer = new Engineer
            {
                Name = "مهندس تجريبي",
                PhoneNumber = "01111111111",
                EngineeringRegistry = "REG-1",
                SyndicateRegistration = "SYN-1"
            };
            var settings = new AppSettings
            {
                CompanyName = "مكتب تجريبي",
                CompanyAddress = "عنوان المكتب",
                CompanyPhone = "01222222222"
            };

            var clientFills = ContractAutoFillLogic.ClientFills(client);
            var engineerFills = ContractAutoFillLogic.EngineerFills(engineer, true);
            var officeFills = ContractAutoFillLogic.OfficeFills(settings);

            // تعديل المصادر بعد التعبئة لا يمس اللقطة المنسوخة
            client.PieceNumber = "999";
            engineer.PhoneNumber = "01999999999";
            settings.CompanyPhone = "01999999999";

            Assert.Equal("297", FillValue(clientFills, ContractAutoFillLogic.PlotNumberKey));
            Assert.Equal("01111111111",
                FillValue(engineerFills, ContractAutoFillLogic.EngineerPhoneKey));
            Assert.Equal("01222222222",
                FillValue(officeFills, ContractAutoFillLogic.OfficePhoneKey));
        }

        [Fact]
        public void EngineerFills_LicenseUsesRegistry_SupervisionUsesSyndicate()
        {
            var engineer = new Engineer
            {
                Name = "مهندس تجريبي",
                EngineeringRegistry = "REG-1",
                SyndicateRegistration = "SYN-1",
                OfficeAddress = null
            };

            Assert.Equal("REG-1", FillValue(
                ContractAutoFillLogic.EngineerFills(engineer, useEngineeringRegistry: true),
                ContractAutoFillLogic.EngineerLicenseNumberKey));
            Assert.Equal("SYN-1", FillValue(
                ContractAutoFillLogic.EngineerFills(engineer, useEngineeringRegistry: false),
                ContractAutoFillLogic.EngineerLicenseNumberKey));
            // الفراغ فراغ — لا «غير محدد» مخترعة
            Assert.Equal(string.Empty, FillValue(
                ContractAutoFillLogic.EngineerFills(engineer, true),
                ContractAutoFillLogic.EngineerOfficeAddressKey));
        }

        [Fact]
        public void OfficeFills_FromUnifiedSettings_PlaceholdersBecomeEmpty()
        {
            var real = ContractAutoFillLogic.OfficeFills(new AppSettings
            {
                CompanyName = "  مكتب تريبل إيه  ",
                CompanyAddress = "العاشر من رمضان",
                CompanyPhone = "01000843041"
            });
            Assert.Equal("مكتب تريبل إيه",
                FillValue(real, ContractAutoFillLogic.OfficeNameKey));
            Assert.Equal("01000843041",
                FillValue(real, ContractAutoFillLogic.OfficePhoneKey));

            // القيم المؤقتة المزروعة في الإعدادات لا تُنسخ لعقد
            var placeholders = ContractAutoFillLogic.OfficeFills(new AppSettings());
            Assert.Equal(string.Empty,
                FillValue(placeholders, ContractAutoFillLogic.OfficeNameKey));
            Assert.Equal(string.Empty,
                FillValue(placeholders, ContractAutoFillLogic.OfficeAddressKey));
            Assert.Equal(string.Empty, ContractAutoFillLogic.CleanOfficeValue(
                "اسم المكتب الافتراضي"));
        }

        // ---------- قواعد عدم الطغيان ----------

        [Fact]
        public void Apply_FillsEmpty_ThenFollowsSelectionChange()
        {
            var tracker = new ContractAutoFillTracker();
            var first = new ContractFieldFill("PlotNumber", "رقم القطعة", "297");
            var second = new ContractFieldFill("PlotNumber", "رقم القطعة", "310");

            var filled = tracker.Apply(first, string.Empty);
            Assert.Equal(ContractFillOutcome.Filled, filled.Outcome);
            Assert.Equal("297", filled.NewValue);

            // قيمة معبأة آليًا ولم تُمس: تتبع اختيار العميل الجديد
            var followed = tracker.Apply(second, filled.NewValue);
            Assert.Equal(ContractFillOutcome.Filled, followed.Outcome);
            Assert.Equal("310", followed.NewValue);
        }

        [Fact]
        public void Apply_NeverOverwritesManualEditOrManualClear()
        {
            var tracker = new ContractAutoFillTracker();
            var fill = new ContractFieldFill("PlotNumber", "رقم القطعة", "297");
            tracker.Apply(fill, string.Empty);

            // المستخدم عدّل يدويًا ثم غيّر الاختيار
            var next = new ContractFieldFill("PlotNumber", "رقم القطعة", "310");
            var kept = tracker.Apply(next, "قيمة يدوية");
            Assert.Equal(ContractFillOutcome.KeptManualOrExisting, kept.Outcome);
            Assert.Equal("قيمة يدوية", kept.NewValue);
            Assert.True(tracker.WouldOverwrite(next, "قيمة يدوية"));

            // والمسح اليدوي بعد تعبئة آلية قصدٌ لا يُعاد ملؤه
            var cleared = tracker.Apply(next, string.Empty);
            Assert.Equal(ContractFillOutcome.KeptManualOrExisting, cleared.Outcome);
            Assert.Equal(string.Empty, cleared.NewValue);
        }

        [Fact]
        public void Apply_ExistingContractValuesAreProtected_EmptyOnesFill()
        {
            var tracker = new ContractAutoFillTracker();
            tracker.SeedExisting(new Dictionary<string, string?>
            {
                ["PlotNumber"] = "297",       // لقطة العقد القائم
                ["PlotArea"] = string.Empty   // فارغ في العقد القائم
            });

            var kept = tracker.Apply(
                new ContractFieldFill("PlotNumber", "رقم القطعة", "310"), "297");
            Assert.Equal(ContractFillOutcome.KeptManualOrExisting, kept.Outcome);
            Assert.Equal("297", kept.NewValue);

            var filled = tracker.Apply(
                new ContractFieldFill("PlotArea", "المساحة", "276"), string.Empty);
            Assert.Equal(ContractFillOutcome.Filled, filled.Outcome);
            Assert.Equal("276", filled.NewValue);
        }

        [Fact]
        public void Apply_EmptySourceClearsOnlyAutoFilledValue()
        {
            var tracker = new ContractAutoFillTracker();
            tracker.Apply(new ContractFieldFill("EngineerPhone", "تليفون المهندس", "0111"),
                string.Empty);

            // مهندس جديد بلا هاتف: لا يبقى هاتف السابق في اللقطة
            var cleared = tracker.Apply(
                new ContractFieldFill("EngineerPhone", "تليفون المهندس", string.Empty),
                "0111");
            Assert.Equal(ContractFillOutcome.Cleared, cleared.Outcome);
            Assert.Equal(string.Empty, cleared.NewValue);

            // لكن قيمة يدوية لا يمسحها مصدر فارغ
            var tracker2 = new ContractAutoFillTracker();
            tracker2.Apply(new ContractFieldFill("EngineerPhone", "تليفون المهندس", "0111"),
                string.Empty);
            var kept = tracker2.Apply(
                new ContractFieldFill("EngineerPhone", "تليفون المهندس", string.Empty),
                "رقم يدوي");
            Assert.Equal(ContractFillOutcome.KeptManualOrExisting, kept.Outcome);
            Assert.Equal("رقم يدوي", kept.NewValue);
        }

        [Fact]
        public void ForceApply_ExplicitRefreshReplacesAndRebaselines()
        {
            var tracker = new ContractAutoFillTracker();
            tracker.SeedExisting(new Dictionary<string, string?>
            {
                ["PlotNumber"] = "297"
            });
            var fill = new ContractFieldFill("PlotNumber", "رقم القطعة", "310");

            Assert.True(tracker.WouldOverwrite(fill, "297"));
            var forced = tracker.ForceApply(fill, "297");
            Assert.Equal(ContractFillOutcome.Filled, forced.Outcome);
            Assert.Equal("310", forced.NewValue);

            // بعد التحديث الصريح صارت القيمة أساسًا آليًا يتبع الاختيار
            var followed = tracker.Apply(
                new ContractFieldFill("PlotNumber", "رقم القطعة", "320"), "310");
            Assert.Equal(ContractFillOutcome.Filled, followed.Outcome);
            Assert.Equal("320", followed.NewValue);
        }

        [Fact]
        public void ApplyAll_ReportsKeptLabelsForNotice()
        {
            var tracker = new ContractAutoFillTracker();
            var current = new Dictionary<string, string?>
            {
                [ContractAutoFillLogic.PlotNumberKey] = "يدوي",
                [ContractAutoFillLogic.PlotAreaKey] = string.Empty
            };

            var results = tracker.ApplyAll(
                ContractAutoFillLogic.ClientFills(SampleClient()),
                key => current.TryGetValue(key, out var v) ? v : string.Empty);

            var kept = results
                .Where(r => r.Outcome == ContractFillOutcome.KeptManualOrExisting)
                .Select(r => r.Label)
                .ToList();
            Assert.Equal(new[] { "رقم القطعة" }, kept);
            Assert.Equal("209.5", results.Single(
                r => r.Key == ContractAutoFillLogic.PlotAreaKey).NewValue);
        }

        [Fact]
        public void OfficeDefaults_NotedAsAutoBaseline_ManualEditThenProtected()
        {
            var tracker = new ContractAutoFillTracker();
            var office = ContractAutoFillLogic.OfficeFills(new AppSettings
            {
                CompanyName = "مكتب تجريبي",
                CompanyAddress = "عنوان",
                CompanyPhone = "0122"
            });
            foreach (var fill in office)
                tracker.NoteAutoFilled(fill.Key, fill.Value);

            // تعديل يدوي لاسم المكتب في هذا العقد لا يطغى عليه شيء لاحق
            var kept = tracker.Apply(
                new ContractFieldFill(ContractAutoFillLogic.OfficeNameKey,
                    "اسم المكتب", "اسم آخر"),
                "اسم معدّل لهذا العقد");
            Assert.Equal(ContractFillOutcome.KeptManualOrExisting, kept.Outcome);
        }

        [Fact]
        public void ParseEngineerDetails_ReadsSavedSnapshotLines()
        {
            var (name, office) = ContractAutoFillLogic.ParseEngineerDetails(
                "الاسم: مهندس وقت التعاقد\nعنوان المكتب: عنوان وقت التعاقد");
            Assert.Equal("مهندس وقت التعاقد", name);
            Assert.Equal("عنوان وقت التعاقد", office);

            var empty = ContractAutoFillLogic.ParseEngineerDetails(null);
            Assert.Equal(string.Empty, empty.Name);
            Assert.Equal(string.Empty, empty.OfficeAddress);
        }

        // ---------- ملاحظة عرضية في نموذج الترخيص ----------

        [Theory]
        [InlineData("نعم", 0, true)]
        [InlineData("لا", 0, false)]
        [InlineData("no", 0, false)]
        [InlineData("", 0, false)]
        [InlineData(null, 0, false)]
        [InlineData("لا", 5000, true)] // المبلغ الموجب يحسم
        public void ParseHasDownPayment_NegationIsNotPresence(
            string? text, decimal amount, bool expected)
            => Assert.Equal(expected,
                ContractAutoFillLogic.ParseHasDownPayment(text, amount));
    }
}
