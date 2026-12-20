using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// حساب التكاليف الاسترشادية للترخيص: عرض على الشاشة فقط
    /// وليس مطالبة رسمية. ثلاث مجموعات: الجهاز (صيغة موثقة من
    /// أوراق العاشر من رمضان)، والمجمعة (تقديرية بوسم صريح لأن
    /// أساس إعادة تقييمها غير مؤكد)، والتنمية الصناعية (للنشاط
    /// الصناعي فقط). كل النسب والقيم الثابتة من الإعدادات
    /// (AppSettings) بقيم افتراضية عند غيابها من ملف قديم.
    /// خدمة نقية بلا واجهة ولا قاعدة بيانات حتى تُختبر مباشرة:
    /// مدخلاتها مساحات/كميات وقيمة أعمال حالية وإعدادات ونشاط،
    /// ونقص نموذج/سعر/مساحة أرض يرجع أسبابًا واضحة بدل صفر صامت.
    /// </summary>
    public static class IndicativeLicenseCostsService
    {
        public const string IndustrialActivityName = "صناعي";

        /// <summary>نسب وقيم التكاليف الاسترشادية كما في الإعدادات.</summary>
        public sealed record IndicativeSettings(
            decimal CityWorksRatePerSqm,
            decimal CityFenceRatePerMeter,
            decimal CityStampPercent,
            decimal CityOccupancyPercent,
            decimal CityIssuanceFee,
            decimal CitySpecificTax,
            decimal CityRoadOccupancyPerSqm,
            decimal CityVatPercent,
            decimal InsuranceFactor,
            decimal InsuranceConstant,
            decimal IndustrialIssuanceFee,
            decimal IndustrialInspectionFee,
            decimal IndustrialInsurancePercent,
            decimal IndustrialStampPercent,
            decimal IndustrialVatPercent,
            bool IncludeIndustrialInGrandTotal = false)
        {
            public static IndicativeSettings FromAppSettings(AppSettings settings) => new(
                settings.IndicativeCityWorksRatePerSqm,
                settings.IndicativeCityFenceRatePerMeter,
                settings.IndicativeCityStampPercent,
                settings.IndicativeCityOccupancyPercent,
                settings.IndicativeCityIssuanceFee,
                settings.IndicativeCitySpecificTax,
                settings.IndicativeCityRoadOccupancyPerSqm,
                settings.IndicativeCityVatPercent,
                settings.IndicativeInsuranceFactor,
                settings.IndicativeInsuranceConstant,
                settings.IndicativeIndustrialIssuanceFee,
                settings.IndicativeIndustrialInspectionFee,
                settings.IndicativeIndustrialInsurancePercent,
                settings.IndicativeIndustrialStampPercent,
                settings.IndicativeIndustrialVatPercent,
                settings.IndicativeIncludeIndustrialInGrandTotal);

            /// <summary>القيم الافتراضية الموثقة/المعلنة في المهمة.</summary>
            public static IndicativeSettings Defaults =>
                FromAppSettings(new AppSettings());
        }

        /// <summary>
        /// كميات الحساب: مساحات الأدوار الإجمالية (مساحة الدور ×
        /// العدد) وطول السور ومساحة الأرض وقيمة الأعمال الحالية
        /// (النموذج×المدينة×النشاط بنفس منطق البنود السبعة).
        /// </summary>
        public sealed record IndicativeInput(
            decimal BasementArea,
            decimal GroundFloorArea,
            decimal MezzanineArea,
            decimal RepeatedFloorsArea,
            decimal RoofRoomsArea,
            decimal WaterTankArea,
            decimal FenceLength,
            decimal? LandArea,
            decimal? CurrentWorksValue,
            string? ActivityName,
            IReadOnlyList<string>? Problems = null);

        public sealed record IndicativeLine(
            string Name, string Basis, decimal Amount, bool IsReference = false);

        public sealed record IndicativeGroup(
            string Title, string? Note, bool Applies,
            IReadOnlyList<IndicativeLine> Lines, decimal Total);

        public sealed record IndicativeResult(
            bool IsComplete,
            IReadOnlyList<string> Problems,
            decimal CurrentWorksValue,
            IndicativeGroup? City,
            IndicativeGroup? Insurance,
            IndicativeGroup? Industrial,
            decimal GrandTotal,
            bool GrandTotalIncludesIndustrial = false,
            decimal AlternativeGrandTotal = 0);

        /// <summary>بند من بنود قيمة الأعمال الحالية السبعة.</summary>
        public sealed record WorksLine(
            string ItemName, decimal Quantity, decimal UnitPrice, decimal Total);

        public sealed record WorksValueResult(
            decimal? Value,
            IReadOnlyList<WorksLine> Lines,
            IReadOnlyList<string> Problems,
            IReadOnlyList<string> Warnings);

        /// <summary>
        /// تحذيرات معقولية قبل حفظ نسب الاسترشادية: لا تمنع الحفظ
        /// ولا تغيّر أي قيمة (قيم التنمية الصناعية خاصة كما هي)،
        /// لكنها تنبّه لخطأ الإدخال الشائع — نسبة مئوية كُتبت
        /// كسرًا (0.14 بدل 14) أو معامل مجمعة أكبر بمراحل من
        /// التقديري الموثق (0.003486) كأن يُكتب 0.3486 أو 3.486.
        /// القيم الافتراضية الموثقة بلا أي تحذير.
        /// </summary>
        public static IReadOnlyList<string> SanityWarnings(
            IndicativeSettings settings)
        {
            var warnings = new List<string>();
            void Vat(string label, decimal percent)
            {
                if (percent > 0 && percent < 1)
                    warnings.Add(
                        $"«{label}» = {DecimalText.FormatLossless(percent)}% — " +
                        "أقل من 1%؛ إن قصدت 14% فاكتب 14 لا 0.14.");
                else if (percent > 25)
                    warnings.Add(
                        $"«{label}» = {DecimalText.FormatLossless(percent)}% — " +
                        "أعلى بكثير من ضريبة القيمة المضافة المعتادة (14%).");
            }
            Vat("ضريبة القيمة المضافة على الجهاز %", settings.CityVatPercent);
            Vat("ضريبة القيمة المضافة على التنمية الصناعية %",
                settings.IndustrialVatPercent);
            if (settings.InsuranceFactor > 0.05m)
                warnings.Add(
                    $"«معامل المجمعة التقديري» = {DecimalText.FormatLossless(settings.InsuranceFactor)} — " +
                    "أكبر بمراحل من التقديري الموثق 0.003486؛ " +
                    "تأكد أنه ليس نسبة مئوية مكتوبة كسرًا.");
            else if (settings.InsuranceFactor == 0)
                warnings.Add(
                    "«معامل المجمعة التقديري» = 0 — ستخرج المجمعة " +
                    "بالثابت وحده دون أي نسبة من قيمة الأعمال.");
            return warnings;
        }

        private static decimal Round(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        /// <summary>
        /// قيمة الأعمال الحالية بنفس منطق ExcelFilesPage الحالي
        /// للبنود السبعة: نفس شروط دخول كل بند، ونفس اختيار صفوف
        /// أسعار مدينة العميل ونشاطه السارية، ونفس مطابقة أسماء
        /// البنود بمرادفاتها. الفرق الوحيد: نقص/غموض سعر يرجع
        /// سببًا واضحًا في القائمة بدل رمي استثناء إخراج قالب.
        /// </summary>
        public static WorksValueResult ComputeCurrentWorksValue(
            Client client,
            ClientModelConfiguration? model,
            IReadOnlyList<LicenseCostItem> priceRows,
            DateTime onDate)
        {
            var problems = new List<string>();
            var warnings = new List<string>();
            var lines = new List<WorksLine>();

            if (model == null)
            {
                problems.Add(string.IsNullOrWhiteSpace(client.Model)
                    ? "لا يوجد نموذج محدد للعميل. اختر النموذج في إدارة العملاء واحفظ، ثم أعد المحاولة."
                    : $"نموذج العميل «{client.Model}» غير موجود في نماذج العملاء. أنشئه من الإعدادات ← نماذج العملاء أو صحّح اسم النموذج، ثم أعد المحاولة.");
                return new WorksValueResult(null, lines, problems, warnings);
            }

            bool flexiblePricing = client.LicenseCityId.HasValue
                || client.LicenseActivityId.HasValue
                || priceRows.Any(i => i.LicenseCityId.HasValue || i.LicenseActivityId.HasValue);
            IReadOnlyList<LicenseCostItem> effective = flexiblePricing
                ? LicensePricingService.SelectEffectivePriceRows(
                    priceRows, client.LicenseCityId, client.LicenseActivityId, onDate)
                : priceRows;

            void AddLine(string slotLabel, string itemName, decimal quantity, string[] aliases)
            {
                var match = ClientTemplateFiles.ResolveCostItem(effective, aliases);
                switch (match.Kind)
                {
                    case ClientTemplateFiles.CostMatchKind.Exact:
                        lines.Add(new WorksLine(itemName, quantity,
                            match.Item!.UnitPrice, quantity * match.Item.UnitPrice));
                        break;
                    case ClientTemplateFiles.CostMatchKind.Approximate:
                        warnings.Add(
                            $"بند «{slotLabel}» سُعّر بمطابقة تقريبية من «{match.Item!.ItemName}»؛ " +
                            $"سمِّ البند «{aliases[0]}» في تكاليف التراخيص لإلغاء هذا التنبيه.");
                        lines.Add(new WorksLine(itemName, quantity,
                            match.Item.UnitPrice, quantity * match.Item.UnitPrice));
                        break;
                    case ClientTemplateFiles.CostMatchKind.Ambiguous:
                        problems.Add(
                            $"مطابقة غامضة لبند «{slotLabel}» بين: " +
                            string.Join("، ", match.Candidates.Select(c => $"«{c.ItemName}»")) +
                            ". سمِّ البند المقصود باسمه الدقيق في تكاليف التراخيص ثم أعد المحاولة.");
                        break;
                    default:
                        problems.Add(flexiblePricing
                            ? $"لا يوجد سعر لبند «{slotLabel}» لتركيبة مدينة العميل ونشاطه " +
                              $"({client.LicenseCity?.Name ?? client.PieceCity ?? "مدينة غير مختارة"} / " +
                              $"{client.LicenseActivity?.Name ?? "نشاط غير مختار"}). " +
                              "أضف سعره من الإعدادات ← تكاليف التراخيص ثم أعد المحاولة."
                            : $"لا يوجد بند «{aliases[0]}» في تكاليف التراخيص. أضفه ثم أعد المحاولة.");
                        break;
                }
            }

            if (client.BasementCount > 0)
                AddLine("البدروم", "بدروم",
                    model.DefaultBasementArea * client.BasementCount.Value,
                    ClientTemplateFiles.BasementCostAliases);
            if (client.GroundFloor > 0)
                AddLine("الدور الأرضي", "دور أرضي",
                    model.DefaultGroundFloorArea * client.GroundFloor,
                    ClientTemplateFiles.GroundFloorCostAliases);
            if (model.DefaultMezzanineArea > 0 && client.HasMezzanineFloor)
                AddLine("الميزانين", "ميزانين",
                    model.DefaultMezzanineArea,
                    ClientTemplateFiles.MezzanineCostAliases);
            if (model.DefaultRepeatedFloorArea > 0 && client.RepeatedFloors > 0)
                AddLine("الدور المتكرر", "دور متكرر",
                    model.DefaultRepeatedFloorArea * client.RepeatedFloors.Value,
                    ClientTemplateFiles.RepeatedFloorCostAliases);
            if (client.RoofRooms > 0)
                AddLine("غرف السطح", "غرف سطح",
                    model.DefaultRoofRoomsArea * client.RoofRooms.Value,
                    ClientTemplateFiles.RoofRoomsCostAliases);
            if (model.DefaultWaterTankArea > 0 && client.HasWaterTank)
                AddLine("خزان المياه", "خزان مياه",
                    model.DefaultWaterTankArea,
                    ClientTemplateFiles.WaterTankCostAliases);
            if (model.DefaultFenceLength > 0)
                AddLine("السور", "سور",
                    model.DefaultFenceLength,
                    ClientTemplateFiles.FenceCostAliases);

            if (problems.Count > 0)
                return new WorksValueResult(null, lines, problems, warnings);
            if (lines.Count == 0 || lines.Sum(l => l.Total) <= 0)
            {
                problems.Add(
                    "قيمة الأعمال الحالية صفر: مساحات نموذج العميل أو أعداد أدواره صفر. " +
                    "راجع مساحات النموذج في الإعدادات ← نماذج العملاء وأعداد الأدوار في إدارة العملاء.");
                return new WorksValueResult(null, lines, problems, warnings);
            }
            return new WorksValueResult(
                lines.Sum(l => l.Total), lines, problems, warnings);
        }

        /// <summary>كميات الجهاز من نموذج العميل وأعداد أدواره.</summary>
        public static IndicativeInput BuildInput(
            Client client,
            ClientModelConfiguration? model,
            WorksValueResult works)
        {
            var problems = new List<string>(works.Problems);
            decimal? landArea = client.LandArea is > 0
                ? client.LandArea
                : client.LandLength is > 0 && client.LandWidth is > 0
                    ? client.LandLength.Value * client.LandWidth.Value
                    : null;
            if (!landArea.HasValue)
                problems.Add(
                    "مساحة الأرض غير مدخلة للعميل (لا مساحة أرض ولا طول×عرض)، " +
                    "وهي لازمة لإشغال الطريق. أدخلها في إدارة العملاء واحفظ، ثم أعد المحاولة.");

            return new IndicativeInput(
                BasementArea: model != null && client.BasementCount > 0
                    ? model.DefaultBasementArea * client.BasementCount.Value : 0,
                GroundFloorArea: model != null
                    ? model.DefaultGroundFloorArea * client.GroundFloor : 0,
                MezzanineArea: model != null && client.HasMezzanineFloor
                    ? model.DefaultMezzanineArea : 0,
                RepeatedFloorsArea: model != null && client.RepeatedFloors > 0
                    ? model.DefaultRepeatedFloorArea * client.RepeatedFloors.Value : 0,
                RoofRoomsArea: model != null && client.RoofRooms > 0
                    ? model.DefaultRoofRoomsArea * client.RoofRooms.Value : 0,
                WaterTankArea: model != null && client.HasWaterTank
                    ? model.DefaultWaterTankArea : 0,
                FenceLength: model?.DefaultFenceLength ?? 0,
                LandArea: landArea,
                CurrentWorksValue: works.Value,
                ActivityName: client.LicenseActivity?.Name,
                Problems: problems);
        }

        /// <summary>
        /// الحساب الاسترشادي الكامل. أي مشكلة مدخلات (نقص نموذج/
        /// سعر/مساحة أرض/قيمة أعمال) توقف الحساب كله وتُعرض
        /// أسبابها — لا أرقام جزئية ولا صفر صامت.
        /// </summary>
        public static IndicativeResult Calculate(
            IndicativeInput input, IndicativeSettings settings)
        {
            var problems = new List<string>(input.Problems ?? Array.Empty<string>());
            if (!input.CurrentWorksValue.HasValue && problems.Count == 0)
                problems.Add("قيمة الأعمال الحالية غير محسوبة لعدم اكتمال النموذج أو الأسعار.");
            if (!input.LandArea.HasValue
                && !problems.Any(p => p.Contains("مساحة الأرض")))
                problems.Add("مساحة الأرض غير مدخلة، وهي لازمة لإشغال الطريق.");
            decimal floorAreas = input.BasementArea + input.GroundFloorArea
                + input.MezzanineArea + input.RepeatedFloorsArea
                + input.RoofRoomsArea + input.WaterTankArea;
            if (floorAreas <= 0 && problems.Count == 0)
                problems.Add("مساحات الأدوار كلها صفر؛ راجع مساحات نموذج العميل وأعداد أدواره.");
            if (problems.Count > 0)
                return new IndicativeResult(false, problems, 0, null, null, null, 0);

            decimal works = input.CurrentWorksValue!.Value;
            decimal landArea = input.LandArea!.Value;

            // ---------- الجهاز ----------
            decimal cityWorks = Round(floorAreas * settings.CityWorksRatePerSqm
                + input.FenceLength * settings.CityFenceRatePerMeter);
            decimal stamp = Round(cityWorks * settings.CityStampPercent / 100m);
            decimal occupancy = Round(cityWorks * settings.CityOccupancyPercent / 100m);
            decimal road = Round(landArea * settings.CityRoadOccupancyPerSqm);
            decimal citySubtotal = stamp + occupancy + settings.CityIssuanceFee
                + settings.CitySpecificTax + road;
            decimal cityVat = Round(citySubtotal * settings.CityVatPercent / 100m);
            var city = new IndicativeGroup(
                "الجهاز",
                "قيمة أعمال الجهاز بند مرجعي لحساب الدمغات والإشغال، وليست رسمًا يُدفع بذاتها.",
                true,
                new List<IndicativeLine>
                {
                    new("قيمة أعمال الجهاز (مرجعية)",
                        $"مساحات الأدوار {floorAreas:N2} م² × {settings.CityWorksRatePerSqm:N2} + طول السور {input.FenceLength:N2} م × {settings.CityFenceRatePerMeter:N2}",
                        cityWorks, IsReference: true),
                    new("دمغات", $"{settings.CityStampPercent:N2}% من قيمة أعمال الجهاز", stamp),
                    new("إشغال", $"{settings.CityOccupancyPercent:N2}% من قيمة أعمال الجهاز", occupancy),
                    new("رسم إصدار", "قيمة ثابتة من الإعدادات", settings.CityIssuanceFee),
                    new("ضريبة نوعية", "قيمة ثابتة من الإعدادات", settings.CitySpecificTax),
                    new("إشغال طريق",
                        $"مساحة الأرض {landArea:N2} م² × {settings.CityRoadOccupancyPerSqm:N2}", road),
                    new("ضريبة قيمة مضافة",
                        $"{settings.CityVatPercent:N2}% على مجموع رسوم الجهاز", cityVat),
                },
                Round(citySubtotal + cityVat));

            // ---------- المجمعة (تقديرية) ----------
            decimal insurance = Round(works * settings.InsuranceFactor
                + settings.InsuranceConstant);
            var insuranceGroup = new IndicativeGroup(
                "المجمعة (تقديرية)",
                "رقم تقديري: أساس إعادة تقييم المجمعة غير مؤكد، فلا يُعامل كمطالبة.",
                true,
                new List<IndicativeLine>
                {
                    new("قسط المجمعة التقديري",
                        $"قيمة الأعمال الحالية × {settings.InsuranceFactor} + {settings.InsuranceConstant:N2}",
                        insurance),
                },
                insurance);

            // ---------- التنمية الصناعية ----------
            bool industrial = LicensePricingService.SameName(
                input.ActivityName, IndustrialActivityName);
            IndicativeGroup industrialGroup;
            if (!industrial)
            {
                industrialGroup = new IndicativeGroup(
                    "التنمية الصناعية",
                    "لا تنطبق — للنشاط الصناعي فقط",
                    false,
                    Array.Empty<IndicativeLine>(),
                    0);
            }
            else
            {
                decimal indInsurance = Round(
                    works * settings.IndustrialInsurancePercent / 100m);
                decimal indStamp = Round(
                    works * settings.IndustrialStampPercent / 100m);
                decimal indSubtotal = settings.IndustrialIssuanceFee
                    + settings.IndustrialInspectionFee + indInsurance + indStamp;
                decimal indVat = Round(
                    indSubtotal * settings.IndustrialVatPercent / 100m);
                industrialGroup = new IndicativeGroup(
                    "التنمية الصناعية",
                    "رسما الإصدار والفحص الثابتان من خبر عن الرسوم المعيارية بقانون البناء 119/2008، " +
                    "ولم يُعثر على جدول رسمي منشور للهيئة — يحتاجان تأكيدك قبل الاعتماد عليهما.",
                    true,
                    new List<IndicativeLine>
                    {
                        new("رسم إصدار", "قيمة ثابتة من الإعدادات — تحتاج تأكيدًا",
                            settings.IndustrialIssuanceFee),
                        new("رسم فحص / معاينة", "قيمة ثابتة من الإعدادات — تحتاج تأكيدًا",
                            settings.IndustrialInspectionFee),
                        new("تأمين",
                            $"{settings.IndustrialInsurancePercent:N2}% من قيمة الأعمال الحالية",
                            indInsurance),
                        new("دمغات هندسية",
                            $"{settings.IndustrialStampPercent:N2}% من قيمة الأعمال الحالية",
                            indStamp),
                        new("ضريبة قيمة مضافة",
                            $"{settings.IndustrialVatPercent:N2}% على مجموع التنمية الصناعية",
                            indVat),
                    },
                    Round(indSubtotal + indVat));
            }

            // التنمية الصناعية قد تكون بديل رسوم الجهاز للصناعي
            // (هي جهة إصدار رخصته) لا بندًا فوقها، فلا تدخل
            // الإجمالي العام افتراضيًا حتى لا يحدث ازدواج صامت؛
            // إدخالها مفتاح في الإعدادات، والإجمالي البديل
            // (بالوضع المعاكس) يُعرض موصوفًا في النافذة دائمًا.
            bool includeIndustrial = industrialGroup.Applies
                && settings.IncludeIndustrialInGrandTotal;
            decimal grand = Round(city.Total + insuranceGroup.Total
                + (includeIndustrial ? industrialGroup.Total : 0));
            decimal alternative = industrialGroup.Applies
                ? Round(city.Total + insuranceGroup.Total
                    + (includeIndustrial ? 0 : industrialGroup.Total))
                : grand;
            return new IndicativeResult(true, Array.Empty<string>(), works,
                city, insuranceGroup, industrialGroup, grand,
                includeIndustrial, alternative);
        }
    }
}
