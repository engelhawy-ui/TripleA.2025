// بناء قيم حقول القالب من بيانات العميل والترخيص.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew
{
    internal static partial class ClientTemplateFiles
    {

        /// <summary>
        /// حساب قيم كل حقول كتالوج «عناصر القوالب» بمفاتيحها الثابتة
        /// (TemplatePlaceholderCatalog) لقوالب Excel وWord معًا.
        /// الربط بين نص القالب والحقل لم يعد ثابتًا هنا: يأتي من
        /// خريطة قاعدة البيانات عبر BuildReplacements. التحذيرات
        /// (بند تكلفة مفقود/نموذج غير موجود) تصل عبر
        /// <paramref name="warning"/> مرة واحدة لكل سبب، لا مع كل استخدام.
        /// </summary>
        internal static Dictionary<string, string> BuildFieldValues(
            Client selectedClient,
            ClientModelConfiguration? modelConfiguration,
            List<LicenseCostItem> licenseCostItems,
            AppSettings? settings = null,
            DateTime? today = null,
            Action<string>? warning = null,
            Action<LicenseCostCalculationSnapshot>? snapshot = null)
        {
            DateTime calculationDate = (today ?? DateTime.Today).Date;
            // تسعير مرن: مدينة العميل ونشاطه يختاران صفوف الأسعار
            // السارية؛ صفوف قديمة بلا مدينة/نشاط (قبل الترحيل أو
            // في اختبارات) تبقى كما كانت. تركيبة بلا سعر لبند
            // مطلوب توقف الإخراج بدل رقم صفر صامت.
            bool flexiblePricing = selectedClient.LicenseCityId.HasValue
                || selectedClient.LicenseActivityId.HasValue
                || licenseCostItems.Any(i => i.LicenseCityId.HasValue || i.LicenseActivityId.HasValue);
            List<LicenseCostItem> effectiveCostItems = flexiblePricing
                ? LicensePricingService.SelectEffectivePriceRows(
                    licenseCostItems, selectedClient.LicenseCityId,
                    selectedClient.LicenseActivityId, calculationDate)
                : licenseCostItems;
            var missingCosts = new List<string>();
            var unitPriceCache = new Dictionary<string, decimal>();
            var ambiguousCosts = new List<string>();
            decimal GetUnitPrice(string slotLabel, string[] aliases)
            {
                if (unitPriceCache.TryGetValue(slotLabel, out decimal cached))
                    return cached;
                var match = ResolveCostItem(effectiveCostItems, aliases);
                decimal price = 0;
                switch (match.Kind)
                {
                    case CostMatchKind.Exact:
                        price = match.Item!.UnitPrice;
                        break;
                    case CostMatchKind.Approximate:
                        price = match.Item!.UnitPrice;
                        warning?.Invoke(
                            $"تنبيه: بند '{slotLabel}' لم يوجد بمطابقة دقيقة، فاستُخدم البند " +
                            $"'{match.Item.ItemName}' بمطابقة تقريبية (مرشح احتواء وحيد). " +
                            $"لإلغاء هذا التنبيه سمِّ البند '{aliases[0]}' في إدارة تكاليف الترخيص.");
                        break;
                    case CostMatchKind.Ambiguous:
                        // لا اختيار صامت: يُجمع كل غموض ثم يوقف الإخراج كله
                        // قبل إرجاع الاستبدالات (انظر نهاية الدالة).
                        ambiguousCosts.Add(
                            $"• بند '{slotLabel}': المرشحون " +
                            string.Join("، ", match.Candidates.Select(c =>
                                $"'{c.ItemName}' ({c.UnitPrice.ToString("G", CultureInfo.InvariantCulture)} ج.م)")));
                        break;
                    default:
                        if (flexiblePricing)
                            missingCosts.Add(slotLabel);
                        else
                            warning?.Invoke(
                                $"تحذير: لم يتم العثور على البند '{slotLabel}' في قاعدة البيانات. " +
                                $"أضفه باسم '{aliases[0]}' في إدارة تكاليف الترخيص.");
                        break;
                }
                unitPriceCache[slotLabel] = price;
                return price;
            }

            decimal totalCost = 0;
            var costItems = new List<(string ItemName, decimal Quantity, decimal UnitPrice, decimal Total)>();

            if (modelConfiguration != null)
            {
                if (selectedClient.BasementCount > 0)
                    AddCostItem(costItems, "بدروم", modelConfiguration.DefaultBasementArea * selectedClient.BasementCount.Value, GetUnitPrice("البدروم", BasementCostAliases));

                if (selectedClient.GroundFloor > 0)
                    AddCostItem(costItems, "دور أرضي", modelConfiguration.DefaultGroundFloorArea * selectedClient.GroundFloor, GetUnitPrice("الدور الأرضي", GroundFloorCostAliases));

                if (modelConfiguration.DefaultMezzanineArea > 0 && selectedClient.HasMezzanineFloor)
                    AddCostItem(costItems, "ميزانين", modelConfiguration.DefaultMezzanineArea, GetUnitPrice("الميزانين", MezzanineCostAliases));

                if (modelConfiguration.DefaultRepeatedFloorArea > 0 && selectedClient.RepeatedFloors > 0)
                    AddCostItem(costItems, "دور متكرر", modelConfiguration.DefaultRepeatedFloorArea * selectedClient.RepeatedFloors.Value, GetUnitPrice("الدور المتكرر", RepeatedFloorCostAliases));

                if (selectedClient.RoofRooms > 0)
                    AddCostItem(costItems, "غرف سطح", modelConfiguration.DefaultRoofRoomsArea * selectedClient.RoofRooms.Value, GetUnitPrice("غرف السطح", RoofRoomsCostAliases));

                if (modelConfiguration.DefaultWaterTankArea > 0 && selectedClient.HasWaterTank)
                    AddCostItem(costItems, "خزان مياه", modelConfiguration.DefaultWaterTankArea, GetUnitPrice("خزان المياه", WaterTankCostAliases));

                if (modelConfiguration.DefaultFenceLength > 0)
                {
                    AddCostItem(costItems, "سور", modelConfiguration.DefaultFenceLength, GetUnitPrice("السور", FenceCostAliases));
                }

                totalCost = costItems.Sum(item => item.Total);
            }
            else
            {
                warning?.Invoke($"لم يتم العثور على تكوين النموذج: {selectedClient.Model}");
            }

            string licenseDescription = GetLicenseDescription(selectedClient, modelConfiguration);
            string landAddress = GetLandAddress(selectedClient);

            string projectType = "";
            string modelDetails = "";

            if (selectedClient.Model == "أ" || selectedClient.Model == "ب" || selectedClient.Model == "ج")
            {
                projectType = "مشروع الاسكان الاجتماعي";
                modelDetails = $"نموذج {selectedClient.Model}";
            }
            else if (selectedClient.Model == "متميز" || selectedClient.Model == "مميز")
            {
                projectType = "مشروع الاسكان المتميز";
                decimal landArea = (selectedClient.LandLength ?? 0) * (selectedClient.LandWidth ?? 0);
                modelDetails = $"{landArea.ToString("G", CultureInfo.InvariantCulture)} م2";
            }
            else if (selectedClient.Model == "صناعي")
            {
                projectType = "مشروع صناعي";
                decimal landArea = (selectedClient.LandLength ?? 0) * (selectedClient.LandWidth ?? 0);
                modelDetails = $"{landArea.ToString("G", CultureInfo.InvariantCulture)} م2";
            }

            string basementDepth = "";
            string foundationLevel = "";
            string constructionHeight = "";
            decimal? landAreaTotal = (selectedClient.LandLength.HasValue && selectedClient.LandWidth.HasValue)
                                   ? selectedClient.LandLength.Value * selectedClient.LandWidth.Value
                                   : (decimal?)null;

            if (selectedClient.BasementCount == 1)
            {
                basementDepth = "-2.20 متر";
            }
            else if (selectedClient.BasementCount == 2)
            {
                basementDepth = "-6.20 متر";
            }
            else
            {
                basementDepth = "0";
            }

            if (selectedClient.BasementCount == 1)
            {
                foundationLevel = "-3.20 متر";
            }
            else if (selectedClient.BasementCount == 2)
            {
                foundationLevel = "-7.20 متر";
            }
            else
            {
                foundationLevel = "-1.5 متر";
            }

            if (selectedClient.Model == "أ" || selectedClient.Model == "ب" || selectedClient.Model == "ج")
            {
                constructionHeight = "13.20 متر";
            }
            else
            {
                constructionHeight = "";
            }

            // حساب التكاليف الأصلية مباشرة من جدول LicenseCostItems
            decimal fenceCost = modelConfiguration != null && modelConfiguration.DefaultFenceLength > 0 ? GetUnitPrice("السور", FenceCostAliases) : 0;
            decimal basementCost = modelConfiguration != null && selectedClient.BasementCount > 0 ? GetUnitPrice("البدروم", BasementCostAliases) : 0;
            decimal groundFloorCost = modelConfiguration != null && selectedClient.GroundFloor > 0 ? GetUnitPrice("الدور الأرضي", GroundFloorCostAliases) : 0;
            decimal repeatedFloorCost = modelConfiguration != null && selectedClient.RepeatedFloors > 0 ? GetUnitPrice("الدور المتكرر", RepeatedFloorCostAliases) : 0;
            decimal roofRoomsCost = modelConfiguration != null && selectedClient.RoofRooms > 0 ? GetUnitPrice("غرف السطح", RoofRoomsCostAliases) : 0;
            decimal mezzanineCost = modelConfiguration != null && modelConfiguration.DefaultMezzanineArea > 0 && selectedClient.HasMezzanineFloor ? GetUnitPrice("الميزانين", MezzanineCostAliases) : 0;
            decimal waterTankCost = modelConfiguration != null && modelConfiguration.DefaultWaterTankArea > 0 && selectedClient.HasWaterTank ? GetUnitPrice("خزان المياه", WaterTankCostAliases) : 0;

            // حساب إجمالي التكاليف
            decimal totalFenceCost = modelConfiguration != null && modelConfiguration.DefaultFenceLength > 0 ? modelConfiguration.DefaultFenceLength * GetUnitPrice("السور", FenceCostAliases) : 0;
            decimal totalBasementCost = modelConfiguration != null && selectedClient.BasementCount > 0
                ? modelConfiguration.DefaultBasementArea * selectedClient.BasementCount.Value * GetUnitPrice("البدروم", BasementCostAliases)
                + (selectedClient.HasMezzanineFloor ? modelConfiguration.DefaultMezzanineArea * GetUnitPrice("الميزانين", MezzanineCostAliases) : 0)
                : 0;
            decimal totalGroundFloorCost = modelConfiguration != null && selectedClient.GroundFloor > 0
                ? GetUnitPrice("الدور الأرضي", GroundFloorCostAliases) * modelConfiguration.DefaultGroundFloorArea * selectedClient.GroundFloor
                : 0;
            decimal totalRepeatedFloorCost = modelConfiguration != null && selectedClient.RepeatedFloors > 0
                ? GetUnitPrice("الدور المتكرر", RepeatedFloorCostAliases) * modelConfiguration.DefaultRepeatedFloorArea * selectedClient.RepeatedFloors.Value
                : 0;
            decimal totalRoofRoomsCost = modelConfiguration != null && selectedClient.RoofRooms > 0
                ? modelConfiguration.DefaultRoofRoomsArea * GetUnitPrice("غرف السطح", RoofRoomsCostAliases) * selectedClient.RoofRooms.Value
                : 0;
            decimal totalMezzanineCost = mezzanineCost > 0
                ? modelConfiguration!.DefaultMezzanineArea * mezzanineCost
                : 0;
            decimal totalWaterTankCost = waterTankCost > 0
                ? modelConfiguration!.DefaultWaterTankArea * waterTankCost
                : 0;

            // غموض مطابقة أي بند يوقف إخراج القالب كله: مستند رسمي بسعر
            // مختار صامتًا أخطر من توقف يسمي البند ومرشحيه للمستخدم.
            if (ambiguousCosts.Count > 0)
                throw new InvalidOperationException(
                    "مطابقة غامضة لبنود تكلفة الترخيص — لم يُختر أي سعر تلقائيًا:\n" +
                    string.Join("\n", ambiguousCosts) +
                    "\n\nسمِّ البند المقصود باسمه الدقيق في إدارة تكاليف الترخيص " +
                    "(مثل «غرف السطح» أو «مسطح الدور الارضي») وأعد تسمية بقية " +
                    "المرشحين أو احذف المكرر منها، ثم أعد المحاولة.");

            if (missingCosts.Count > 0)
                throw new InvalidOperationException(
                    "لا يوجد سعر في جدول تكاليف التراخيص لتركيبة مدينة العميل ونشاطه " +
                    $"({selectedClient.LicenseCity?.Name ?? selectedClient.PieceCity ?? "مدينة غير مختارة"} / " +
                    $"{selectedClient.LicenseActivity?.Name ?? "نشاط غير مختار"}) " +
                    "للبنود التالية: " + string.Join("، ", missingCosts.Distinct()) +
                    ".\nأضف أسعارها من الإعدادات ← تكاليف التراخيص، أو اختر مدينة/نشاطًا لهما أسعار " +
                    "من إدارة العملاء، ثم أعد المحاولة. لم يُحسب أي رقم بسعر ناقص.");

            // لقطة الحساب كما استُخدم فعلًا (تُحفظ عند نجاح الإخراج)
            snapshot?.Invoke(new LicenseCostCalculationSnapshot
            {
                ClientId = selectedClient.ID == 0 ? null : selectedClient.ID,
                ClientCode = selectedClient.ClientCode ?? string.Empty,
                OwnerName = selectedClient.OwnerName ?? string.Empty,
                CityName = selectedClient.LicenseCity?.Name ?? selectedClient.PieceCity ?? string.Empty,
                ActivityName = selectedClient.LicenseActivity?.Name ?? string.Empty,
                ModelName = selectedClient.Model ?? string.Empty,
                TotalCost = totalCost,
                LinesJson = System.Text.Json.JsonSerializer.Serialize(new
                {
                    kind = LicenseSnapshotService.TemplateKind,
                    lines = costItems.Select(i => new
                    {
                        item = i.ItemName,
                        quantity = i.Quantity,
                        unitPrice = i.UnitPrice,
                        total = i.Total
                    })
                }),
                CreatedAtUtc = DateTime.UtcNow
            });

            // تحويل تكلفة الترخيص إلى نص عربي لفظي
            string totalCostInWords = ConvertToArabicWords(totalCost);

            // أرقام وتواريخ المستند الرسمي بصيغة ثابتة لاتينية
            // (InvariantCulture) مهما كانت لغة ويندوز/أرقامها،
            // فلا تخرج أرقام عربية مشرقية أو فواصل محلية مختلفة.
            var invariant = CultureInfo.InvariantCulture;
            settings ??= SettingsManager.CurrentSettings;
            DateTime todayValue = (today ?? DateTime.Today).Date;
            string Count(int? value) => value?.ToString(invariant) ?? string.Empty;

            // قيم الكتالوج كلها بمفاتيحها الثابتة — الربط بالنصوص
            // يأتي من خريطة قاعدة البيانات في BuildReplacements.
            // لا سر هنا أبدًا: كلمة سر بوابة العميل خارج الكتالوج قصدًا.
            return new Dictionary<string, string>
            {
                { "client.ownerName", selectedClient.OwnerName ?? "" },
                { "client.code", selectedClient.ClientCode ?? "" },
                { "client.agentName", selectedClient.AgentName ?? "" },
                { "client.profession", selectedClient.Profession ?? "" },
                { "client.idCardNumber", selectedClient.IDCardNumber ?? "" },
                { "client.address", selectedClient.Address ?? "" },
                { "client.cityAndGovernorate", selectedClient.CityAndGovernorate ?? "" },
                { "client.phoneNumber", selectedClient.PhoneNumber ?? "" },
                { "engineer.name", selectedClient.Engineer?.Name ?? "" },
                { "engineer.idCardNumber", selectedClient.Engineer?.IDCardNumber ?? "" },
                { "engineer.address", selectedClient.Engineer?.Address ?? "" },
                { "engineer.cityAndGovernorate", selectedClient.Engineer?.CityAndGovernorate ?? "" },
                { "engineer.syndicateRegistration", selectedClient.Engineer?.SyndicateRegistration ?? "" },
                { "engineer.engineeringRegistry", selectedClient.Engineer?.EngineeringRegistry ?? "" },
                { "engineer.phoneNumber", selectedClient.Engineer?.PhoneNumber ?? "" },
                { "engineer.email", selectedClient.Engineer?.Email ?? "" },
                { "engineer.taxCardNumber", selectedClient.Engineer?.TaxCardNumber ?? "" },
                { "engineer.officeAddress", selectedClient.Engineer?.OfficeAddress ?? "" },
                { "license.description", licenseDescription },
                { "land.address", landAddress },
                { "license.totalCost", totalCost.ToString("N2", invariant) },
                { "license.totalCostInWords", totalCostInWords },
                { "project.type", projectType },
                { "project.modelDetails", modelDetails },
                { "client.modelRaw", selectedClient.Model ?? "" },
                { "land.pieceNumber", selectedClient.PieceNumber ?? "" },
                { "land.neighborhoodNumber", selectedClient.NeighborhoodNumber ?? "" },
                { "land.districtNumber", selectedClient.DistrictNumber ?? "" },
                { "land.city", selectedClient.PieceCity ?? "" },
                { "land.governorate", selectedClient.PieceGovernorate ?? "" },
                { "land.areaComputed", landAreaTotal.HasValue ? landAreaTotal.Value.ToString("G", invariant) + " م2" : "" },
                { "land.storedArea", selectedClient.LandArea.HasValue ? selectedClient.LandArea.Value.ToString("G", invariant) + " م2" : "" },
                { "land.length", selectedClient.LandLength.HasValue ? selectedClient.LandLength.Value.ToString("G", invariant) + " م" : "" },
                { "land.width", selectedClient.LandWidth.HasValue ? selectedClient.LandWidth.Value.ToString("G", invariant) + " م" : "" },
                { "land.northBoundary", selectedClient.NorthBoundary ?? "" },
                { "land.southBoundary", selectedClient.SouthBoundary ?? "" },
                { "land.eastBoundary", selectedClient.EastBoundary ?? "" },
                { "land.westBoundary", selectedClient.WestBoundary ?? "" },
                { "land.handoverReportNumber", selectedClient.HandoverReportNumber ?? "" },
                { "land.handoverReportDate", selectedClient.HandoverReportDate.HasValue ? selectedClient.HandoverReportDate.Value.ToString("d/M/yyyy", invariant) : "" },
                { "soilConsultant.name", selectedClient.SoilConsultantEngineer?.Name ?? "" },
                { "soilConsultant.syndicateRegistration", selectedClient.SoilConsultantEngineer?.SyndicateRegistration ?? "" },
                { "soilConsultant.consultantNumber", selectedClient.SoilConsultantEngineer?.ConsultantNumber ?? "" },
                { "model.groundFloorArea", modelConfiguration != null ? modelConfiguration.DefaultGroundFloorArea.ToString("G", invariant) + " م2" : "" },
                { "building.basementDepth", basementDepth },
                { "building.foundationLevel", foundationLevel },
                { "building.constructionHeight", constructionHeight },
                { "model.fenceLength", modelConfiguration != null ? modelConfiguration.DefaultFenceLength.ToString("G", invariant) + " م" : "" },
                { "model.basementAreaWithMezzanine", modelConfiguration != null ? (selectedClient.HasMezzanineFloor ? (modelConfiguration.DefaultBasementArea + modelConfiguration.DefaultMezzanineArea).ToString("G", invariant) + " م2" : modelConfiguration.DefaultBasementArea.ToString("G", invariant) + " م2") : "" },
                { "model.repeatedFloorArea", modelConfiguration != null ? modelConfiguration.DefaultRepeatedFloorArea.ToString("G", invariant) + " م2" : "" },
                { "model.roofRoomsArea", modelConfiguration != null ? modelConfiguration.DefaultRoofRoomsArea.ToString("G", invariant) + " م2" : "" },
                { "building.basementCount", Count(selectedClient.BasementCount) },
                { "building.groundFloorCount", selectedClient.GroundFloor.ToString(invariant) },
                { "building.repeatedFloorsCount", Count(selectedClient.RepeatedFloors) },
                { "building.roofRoomsCount", Count(selectedClient.RoofRooms) },
                { "cost.fenceUnitPrice", fenceCost.ToString("G", invariant) + " ج.م" },
                { "cost.basementUnitPrice", basementCost.ToString("G", invariant) + " ج.م" },
                { "cost.groundFloorUnitPrice", groundFloorCost.ToString("G", invariant) + " ج.م" },
                { "cost.repeatedFloorUnitPrice", repeatedFloorCost.ToString("G", invariant) + " ج.م" },
                { "cost.roofRoomsUnitPrice", roofRoomsCost.ToString("G", invariant) + " ج.م" },
                { "cost.fenceTotal", totalFenceCost.ToString("G", invariant) + " ج.م" },
                { "cost.basementTotal", totalBasementCost.ToString("G", invariant) + " ج.م" },
                { "cost.groundFloorTotal", totalGroundFloorCost.ToString("G", invariant) + " ج.م" },
                { "cost.repeatedFloorTotal", totalRepeatedFloorCost.ToString("G", invariant) + " ج.م" },
                { "cost.roofRoomsTotal", totalRoofRoomsCost.ToString("G", invariant) + " ج.م" },
                { "cost.mezzanineUnitPrice", mezzanineCost.ToString("G", invariant) + " ج.م" },
                { "cost.mezzanineTotal", totalMezzanineCost.ToString("G", invariant) + " ج.م" },
                { "cost.waterTankUnitPrice", waterTankCost.ToString("G", invariant) + " ج.م" },
                { "cost.waterTankTotal", totalWaterTankCost.ToString("G", invariant) + " ج.م" },
                // بيانات المكتب من الإعدادات: القيم المؤقتة المزروعة
                // (اسم/عنوان افتراضي) تخرج فارغة لا كما هي في المستند
                { "office.name", ContractAutoFillLogic.CleanOfficeValue(settings?.CompanyName) },
                { "office.address", ContractAutoFillLogic.CleanOfficeValue(settings?.CompanyAddress) },
                { "office.phone", ContractAutoFillLogic.CleanOfficeValue(settings?.CompanyPhone) },
                { "office.whatsApp", ContractAutoFillLogic.CleanOfficeValue(settings?.OfficeWhatsApp) },
                { "office.website", ContractAutoFillLogic.CleanOfficeValue(settings?.OfficeWebsite) },
                { "office.email", ContractAutoFillLogic.CleanOfficeValue(settings?.CompanyEmail) },
                { "date.today", todayValue.ToString("yyyy/MM/dd", invariant) },
            };
        }

        /// <summary>
        /// بناء استبدالات القالب من خريطة «عناصر القوالب» في قاعدة
        /// البيانات: الصف المفعَّل فقط يُستبدل، و«نص ثابت» يخرج
        /// حرفيًا، وحقل مجهول المفتاح أو نص مكرر أو صيغة فاسدة في
        /// الخريطة توقف الإخراج برسالة عربية تسمي الصف — لا قيمة
        /// فارغة صامتة في مستند رسمي.
        /// </summary>
        internal static Dictionary<string, string> BuildReplacements(
            Client selectedClient,
            ClientModelConfiguration? modelConfiguration,
            List<LicenseCostItem> licenseCostItems,
            IEnumerable<TemplatePlaceholderMapping> mappings,
            AppSettings? settings = null,
            DateTime? today = null,
            Action<string>? warning = null,
            Action<LicenseCostCalculationSnapshot>? snapshot = null)
        {
            var fieldValues = BuildFieldValues(
                selectedClient, modelConfiguration, licenseCostItems,
                settings, today, warning, snapshot);

            var replacements = new Dictionary<string, string>();
            foreach (var mapping in mappings)
            {
                if (!mapping.IsEnabled) continue;

                string? formatError = TemplatePlaceholderCatalog
                    .ValidatePlaceholderText(mapping.PlaceholderText, out string placeholder);
                if (formatError != null)
                    throw new InvalidOperationException(
                        $"عنصر بصيغة غير صحيحة في خريطة «عناصر القوالب»: " +
                        $"«{mapping.PlaceholderText}»\n{formatError}\n" +
                        "صحّحه من الإعدادات ← عناصر القوالب ثم أعد المحاولة.");

                if (replacements.ContainsKey(placeholder))
                    throw new InvalidOperationException(
                        $"العنصر «{placeholder}» مكرر في خريطة «عناصر القوالب»؛ " +
                        "كل نص في القالب يقابله صف واحد فقط. " +
                        "احذف المكرر من الإعدادات ← عناصر القوالب ثم أعد المحاولة.");

                if (mapping.FieldKey == TemplatePlaceholderCatalog.ConstantFieldKey)
                {
                    replacements[placeholder] = mapping.ConstantValue ?? string.Empty;
                }
                else if (fieldValues.TryGetValue(mapping.FieldKey ?? string.Empty, out string? value))
                {
                    replacements[placeholder] = value;
                }
                else
                {
                    throw new InvalidOperationException(
                        $"العنصر «{placeholder}» مربوط بحقل غير معروف في هذا الإصدار " +
                        $"({mapping.FieldKey}). أعد ربطه بحقل من الكتالوج أو عطّله " +
                        "من الإعدادات ← عناصر القوالب ثم أعد المحاولة.");
                }
            }
            return replacements;
        }

        /// <summary>
        /// التوافق التاريخي: الخريطة الافتراضية الـ52 كما هي الآن
        /// v02.17.00. مسار الإخراج الفعلي يقرأ خريطة قاعدة البيانات.
        /// </summary>
        internal static Dictionary<string, string> BuildReplacements(
            Client selectedClient,
            ClientModelConfiguration? modelConfiguration,
            List<LicenseCostItem> licenseCostItems,
            Action<string>? warning = null) =>
            BuildReplacements(selectedClient, modelConfiguration, licenseCostItems,
                TemplatePlaceholderCatalog.DefaultMappings(), null, null, warning);

        private static void AddCostItem(List<(string, decimal, decimal, decimal)> list, string name, decimal quantity, decimal unitPrice)
        {
            list.Add((name, quantity, unitPrice, quantity * unitPrice));
        }

        private static string GetLicenseDescription(Client client, ClientModelConfiguration? modelConfiguration)
        {
            var parts = new List<string>();
            if (client.BasementCount > 0) parts.Add("البدروم السفلي");
            if (client.GroundFloor > 0) parts.Add("الدور الارضي");
            if (client.RepeatedFloors > 0) parts.Add(string.Create(CultureInfo.InvariantCulture,
                $"{client.RepeatedFloors} أدوار متكررة"));
            if (client.RoofRooms > 0) parts.Add("غرف السطح");
            if (modelConfiguration?.DefaultFenceLength > 0) parts.Add("السور");
            if (client.HasWaterTank) parts.Add("خزان مياه");
            if (client.HasMezzanineFloor) parts.Add("ميزانين");
            return string.Join(" و", parts);
        }
    }
}
