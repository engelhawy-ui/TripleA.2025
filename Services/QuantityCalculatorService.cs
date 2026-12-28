
namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// محرك حساب الكميات الاحترافي — دوال نقية بلا واجهة ولا قاعدة بيانات.
    /// كل دالة ترجع: سطور شرح المعادلة (لمراجعة المهندس) + بنود مقايسة
    /// (وصف/وحدة/كمية/سعر) جاهزة للإضافة للمقايسة أو الفاتورة.
    /// جميع المعاملات قابلة للتعديل من الواجهة؛ القيم الافتراضية مصرية معتادة.
    /// </summary>
    public static class QuantityCalculatorService
    {
        public class EstimateLine
        {
            public string Description { get; set; } = "";
            public string Unit { get; set; } = "";
            public double Quantity { get; set; }
            public double UnitPrice { get; set; }

            /// <summary>
            /// مفتاح سعر هذا السطر في دفتر الأسعار
            /// (PriceBookService.Keys) إن جاء سعره منه؛ يصل
            /// الحصر بمسودة BOQ بمصدر سعر معروف لا مخمَّن
            /// من الوصف. فارغ = سعر يدوي بلا مصدر دفتر.
            /// </summary>
            public string? PriceKey { get; set; }
            public double Total => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
        }

        public class CalcResult
        {
            public List<string> Breakdown { get; } = new List<string>();
            public List<EstimateLine> Lines { get; } = new List<EstimateLine>();
        }

        private static double Net(double gross, double openings) => Math.Max(0, gross - Math.Max(0, openings));
        private static double Ceil(double v) => Math.Ceiling(v - 1e-9);

        // ============================================================
        // 1) مباني طوب
        // عدد الطوب = المساحة الصافية × عدد الطبقات ÷ مساحة وجه الطوبة مع المونة
        // وجه الطوبة = (الطول+الفاصل) × (الارتفاع+الفاصل)
        // المونة الرطبة = حجم الحائط − حجم الطوب الصافي؛ الجافة = الرطبة × معامل الانكماش (1.30)
        // الأسمنت = حجم المونة الجافة × (1/(1+نسبة الرمل)) × كثافة الأسمنت 1440 كجم/م³
        // ============================================================
        public static CalcResult Brick(
            double wallLength, double wallHeight, int wallCount,
            double openingsArea, int wythes /*1=نص طوبة 2=طوبة 3=طوبة ونص*/,
            double brickLengthCm, double brickWidthCm, double brickHeightCm,
            double jointCm, double wastePercent,
            double sandRatio /*رمل لكل 1 أسمنت*/, double dryFactor,
            double brickPrice, double cementBagPrice, double sandPrice)
        {
            var r = new CalcResult();
            double gross = wallLength * wallHeight * Math.Max(1, wallCount);
            double net = Net(gross, openingsArea);
            double faceArea = ((brickLengthCm + jointCm) / 100.0) * ((brickHeightCm + jointCm) / 100.0);
            double perM2 = wythes / faceArea;
            double netBricks = net * perM2;
            double purchaseBricks = Ceil(netBricks * (1 + wastePercent / 100.0));

            double thickness = wythes * brickWidthCm / 100.0 + (wythes - 1) * jointCm / 100.0;
            double wallVolume = net * thickness;
            double brickVolume = netBricks * (brickLengthCm * brickWidthCm * brickHeightCm / 1_000_000.0);
            double wetMortar = Math.Max(0, wallVolume - brickVolume);
            double dryMortar = wetMortar * dryFactor;
            double cementKg = dryMortar * (1.0 / (1.0 + sandRatio)) * 1440.0;
            double cementBags = Ceil(cementKg / 50.0);
            double sandM3 = dryMortar * (sandRatio / (1.0 + sandRatio));

            r.Breakdown.Add($"المساحة الإجمالية = {wallLength:F2} × {wallHeight:F2} × {Math.Max(1, wallCount)} حائط = {gross:F2} م²");
            r.Breakdown.Add($"خصم الفتحات = {openingsArea:F2} م² ← المساحة الصافية = {net:F2} م²");
            r.Breakdown.Add($"طوب/م² = {wythes} طبقة ÷ (({brickLengthCm:F0}+{jointCm:F1})×({brickHeightCm:F0}+{jointCm:F1}) سم) = {perM2:F1} طوبة/م²");
            r.Breakdown.Add($"طوب صافي = {net:F2} × {perM2:F1} = {netBricks:F0} + هالك {wastePercent:F0}% ← شراء {purchaseBricks:F0} طوبة");
            r.Breakdown.Add($"مونة رطبة = حجم الحائط {wallVolume:F3} − حجم الطوب {brickVolume:F3} = {wetMortar:F3} م³؛ جافة ×{dryFactor:F2} = {dryMortar:F3} م³");
            r.Breakdown.Add($"خلط 1:{sandRatio:F0} ← أسمنت {cementKg:F0} كجم = {cementBags:F0} شيكارة، رمل {sandM3:F2} م³");

            r.Lines.Add(new EstimateLine { Description = $"طوب أحمر {brickLengthCm:F0}×{brickWidthCm:F0}×{brickHeightCm:F0} (مباني {net:F1} م²)", Unit = "طوبة", Quantity = purchaseBricks, UnitPrice = brickPrice, PriceKey = PriceBookService.Keys.BrickUnit });
            r.Lines.Add(new EstimateLine { Description = "أسمنت (مونة مباني)", Unit = "شيكارة", Quantity = cementBags, UnitPrice = cementBagPrice, PriceKey = PriceBookService.Keys.CementBag });
            r.Lines.Add(new EstimateLine { Description = "رمل (مونة مباني)", Unit = "م³", Quantity = Math.Round(sandM3, 2, MidpointRounding.AwayFromZero), UnitPrice = sandPrice, PriceKey = PriceBookService.Keys.SandM3 });
            return r;
        }

        // ============================================================
        // 2) محارة: حجم رطب = مساحة صافية × سمك؛ جاف ×1.30؛ خلط 1:نسبة
        // ============================================================
        public static CalcResult Plaster(
            double grossArea, double openingsArea, double thicknessCm,
            double sandRatio, double dryFactor, double wastePercent,
            double cementBagPrice, double sandPrice)
        {
            var r = new CalcResult();
            double net = Net(grossArea, openingsArea);
            double wet = net * thicknessCm / 100.0;
            double dry = wet * dryFactor * (1 + wastePercent / 100.0);
            double cementKg = dry * (1.0 / (1.0 + sandRatio)) * 1440.0;
            double cementBags = Ceil(cementKg / 50.0);
            double sandM3 = dry * (sandRatio / (1.0 + sandRatio));
            double waterLiters = cementKg * 0.5;

            r.Breakdown.Add($"مساحة صافية = {grossArea:F2} − فتحات {openingsArea:F2} = {net:F2} م²");
            r.Breakdown.Add($"مونة رطبة = {net:F2} × {thicknessCm:F1} سم = {wet:F3} م³؛ جافة ×{dryFactor:F2} + هالك {wastePercent:F0}% = {dry:F3} م³");
            r.Breakdown.Add($"خلط 1:{sandRatio:F0} ← أسمنت {cementKg:F0} كجم = {cementBags:F0} شيكارة، رمل {sandM3:F2} م³، مايه تقريبي {waterLiters:F0} لتر");

            r.Lines.Add(new EstimateLine { Description = $"أسمنت (محارة {net:F1} م² سمك {thicknessCm:F1} سم)", Unit = "شيكارة", Quantity = cementBags, UnitPrice = cementBagPrice, PriceKey = PriceBookService.Keys.CementBag });
            r.Lines.Add(new EstimateLine { Description = "رمل (محارة)", Unit = "م³", Quantity = Math.Round(sandM3, 2, MidpointRounding.AwayFromZero), UnitPrice = sandPrice, PriceKey = PriceBookService.Keys.SandM3 });
            return r;
        }

        // ============================================================
        // 3) سيراميك/بورسلين: بلاطات = صافي ÷ مساحة البلاطة بالفاصل × (1+هالك)
        // لاصق كجم/م²، فواصل (جروت) كجم/م² — معاملات قابلة للتعديل
        // ============================================================
        public static CalcResult Ceramic(
            double grossArea, double openingsArea,
            double tileLengthCm, double tileWidthCm, double jointMm,
            double wastePercent, int tilesPerCarton,
            double adhesiveKgPerM2, double adhesiveBagKg, double groutKgPerM2,
            double cartonPrice, double adhesiveBagPrice, double groutKgPrice)
        {
            var r = new CalcResult();
            double net = Net(grossArea, openingsArea);
            double tileArea = ((tileLengthCm + jointMm / 10.0) / 100.0) * ((tileWidthCm + jointMm / 10.0) / 100.0);
            double pieces = Ceil(net / tileArea * (1 + wastePercent / 100.0));
            double cartons = Ceil(pieces / Math.Max(1, tilesPerCarton));
            double adhesiveKg = net * adhesiveKgPerM2;
            double adhesiveBags = Ceil(adhesiveKg / Math.Max(1, adhesiveBagKg));
            double groutKg = Math.Ceiling(net * groutKgPerM2);

            r.Breakdown.Add($"مساحة صافية = {grossArea:F2} − خصومات {openingsArea:F2} = {net:F2} م²");
            r.Breakdown.Add($"بلاطة {tileLengthCm:F0}×{tileWidthCm:F0} + فاصل {jointMm:F0} مم = {tileArea:F4} م² ← {net:F2} ÷ {tileArea:F4} + هالك قص {wastePercent:F0}% = {pieces:F0} بلاطة");
            r.Breakdown.Add($"كراتين = {pieces:F0} ÷ {tilesPerCarton} = {cartons:F0} كرتونة (تغطي {cartons * tilesPerCarton * tileArea:F1} م²)");
            r.Breakdown.Add($"لاصق {adhesiveKgPerM2:F1} كجم/م² = {adhesiveKg:F0} كجم = {adhesiveBags:F0} شيكارة {adhesiveBagKg:F0} كجم؛ فواصل {groutKg:F0} كجم");

            r.Lines.Add(new EstimateLine { Description = $"سيراميك/بورسلين {tileLengthCm:F0}×{tileWidthCm:F0} ({net:F1} م²)", Unit = "كرتونة", Quantity = cartons, UnitPrice = cartonPrice, PriceKey = PriceBookService.Keys.CeramicCarton });
            r.Lines.Add(new EstimateLine { Description = "لاصق سيراميك", Unit = "شيكارة", Quantity = adhesiveBags, UnitPrice = adhesiveBagPrice, PriceKey = PriceBookService.Keys.AdhesiveBag });
            r.Lines.Add(new EstimateLine { Description = "فواصل (جروت)", Unit = "كجم", Quantity = groutKg, UnitPrice = groutKgPrice, PriceKey = PriceBookService.Keys.GroutKg });
            return r;
        }

        // ============================================================
        // 4) دهانات: معجون كجم/م² + برايمر ودهان (مساحة × وشوش ÷ معدل فرد م²/لتر)
        // ============================================================
        public static CalcResult Paint(
            double grossArea, double openingsArea,
            double puttyKgPerM2, double puttyBagKg,
            int primerCoats, double primerCoverageM2PerLiter,
            int paintCoats, double paintCoverageM2PerLiter,
            double wastePercent, double bucketLiters,
            double puttyBagPrice, double primerLiterPrice, double paintLiterPrice)
        {
            var r = new CalcResult();
            double net = Net(grossArea, openingsArea);
            double f = 1 + wastePercent / 100.0;
            double puttyKg = net * puttyKgPerM2 * f;
            double puttyBags = Ceil(puttyKg / Math.Max(1, puttyBagKg));
            double primerLiters = net * primerCoats / Math.Max(0.1, primerCoverageM2PerLiter) * f;
            double paintLiters = net * paintCoats / Math.Max(0.1, paintCoverageM2PerLiter) * f;

            r.Breakdown.Add($"مساحة صافية = {grossArea:F2} − فتحات {openingsArea:F2} = {net:F2} م²");
            r.Breakdown.Add($"معجون {puttyKgPerM2:F1} كجم/م² = {puttyKg:F0} كجم = {puttyBags:F0} شيكارة {puttyBagKg:F0} كجم");
            r.Breakdown.Add($"برايمر {primerCoats} وش ÷ فرد {primerCoverageM2PerLiter:F0} م²/لتر = {primerLiters:F1} لتر (≈{Ceil(primerLiters / Math.Max(1, bucketLiters)):F0} جردل {bucketLiters:F0} لتر)");
            r.Breakdown.Add($"دهان {paintCoats} وش ÷ فرد {paintCoverageM2PerLiter:F0} م²/لتر = {paintLiters:F1} لتر (≈{Ceil(paintLiters / Math.Max(1, bucketLiters)):F0} جردل {bucketLiters:F0} لتر) + هالك {wastePercent:F0}%");

            r.Lines.Add(new EstimateLine { Description = $"معجون حوائط ({net:F1} م²)", Unit = "شيكارة", Quantity = puttyBags, UnitPrice = puttyBagPrice, PriceKey = PriceBookService.Keys.PuttyBag });
            r.Lines.Add(new EstimateLine { Description = "برايمر/سيلر", Unit = "لتر", Quantity = Math.Round(primerLiters, 1, MidpointRounding.AwayFromZero), UnitPrice = primerLiterPrice, PriceKey = PriceBookService.Keys.PrimerLiter });
            r.Lines.Add(new EstimateLine { Description = "دهان تشطيب", Unit = "لتر", Quantity = Math.Round(paintLiters, 1, MidpointRounding.AwayFromZero), UnitPrice = paintLiterPrice, PriceKey = PriceBookService.Keys.PaintLiter });
            return r;
        }

        // ============================================================
        // 5) خرسانة (تقديرية) — منهج متماسك بلا ازدواج:
        // الأسمنت بمحتوى كجم/م³ (مواصفة الخلطة هي الحاكمة)، والركام (رمل/زلط)
        // بمعامل الحجم الجاف للخرسانة 1.54 افتراضياً (النطاق الشائع 1.50–1.57،
        // وهو غير معامل المونة 1.30) مقسوماً بنسب الخلط 1:رمل:زلط.
        // لا يُحسب الأسمنت من النسبة أيضاً حتى لا يتعارض الرقمان؛ بدلاً من ذلك
        // يُعرض «الخلط الضمني» الناتج للمراجعة. حديد بنسبة كجم/م³ قابلة للتعديل.
        // ============================================================
        public static CalcResult Concrete(
            double volumeM3, double cementKgPerM3,
            double sandParts, double aggregateParts, double dryFactor,
            double steelKgPerM3, double wastePercent,
            double cementBagPrice, double sandPrice, double aggregatePrice, double steelKgPrice)
        {
            var r = new CalcResult();
            double v = Math.Max(0, volumeM3) * (1 + wastePercent / 100.0);
            double cementKg = v * cementKgPerM3;
            double cementBags = Ceil(cementKg / 50.0);
            double totalParts = 1 + sandParts + aggregateParts;
            double dryVolume = v * dryFactor;
            double sandM3 = dryVolume * sandParts / totalParts;
            double aggregateM3 = dryVolume * aggregateParts / totalParts;
            double steelKg = v * steelKgPerM3;

            r.Breakdown.Add($"حجم الخرسانة = {volumeM3:F2} م³ + هالك {wastePercent:F0}% = {v:F2} م³");
            r.Breakdown.Add($"أسمنت بمحتوى الخلطة {cementKgPerM3:F0} كجم/م³ = {cementKg:F0} كجم = {cementBags:F0} شيكارة (المحتوى هو الحاكم، لا يُشتق من النسبة)");
            r.Breakdown.Add($"ركام جاف = {v:F2} × معامل {dryFactor:F2} (خرسانة 1.50–1.57، غير معامل المونة 1.30) = {dryVolume:F2} م³، تقسيم 1:{sandParts:F0}:{aggregateParts:F0} ← رمل {sandM3:F2} م³، زلط {aggregateM3:F2} م³");
            double cementDryVol = cementKg / 1440.0;
            if (cementDryVol > 0)
                r.Breakdown.Add($"مراجعة: الخلط الضمني من الأرقام ≈ 1:{sandM3 / cementDryVol:F1}:{aggregateM3 / cementDryVol:F1} (حجم أسمنت جاف {cementDryVol:F2} م³)");
            r.Breakdown.Add($"حديد {steelKgPerM3:F0} كجم/م³ (تقديري حسب العنصر) = {steelKg:F0} كجم ⚠ راجع جدول التسليح");

            r.Lines.Add(new EstimateLine { Description = $"أسمنت (خرسانة {volumeM3:F1} م³)", Unit = "شيكارة", Quantity = cementBags, UnitPrice = cementBagPrice, PriceKey = PriceBookService.Keys.CementBag });
            r.Lines.Add(new EstimateLine { Description = "رمل (خرسانة)", Unit = "م³", Quantity = Math.Round(sandM3, 2, MidpointRounding.AwayFromZero), UnitPrice = sandPrice, PriceKey = PriceBookService.Keys.SandM3 });
            r.Lines.Add(new EstimateLine { Description = "زلط/سن (خرسانة)", Unit = "م³", Quantity = Math.Round(aggregateM3, 2, MidpointRounding.AwayFromZero), UnitPrice = aggregatePrice, PriceKey = PriceBookService.Keys.GravelM3 });
            r.Lines.Add(new EstimateLine { Description = "حديد تسليح (تقديري)", Unit = "كجم", Quantity = Math.Round(steelKg, 0, MidpointRounding.AwayFromZero), UnitPrice = steelKgPrice, PriceKey = PriceBookService.Keys.SteelKg });
            return r;
        }
    }
}
