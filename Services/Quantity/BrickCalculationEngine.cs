using SimpleAccountingAppNew.Models.Quantity;

namespace SimpleAccountingAppNew.Services.Quantity
{
    /// <summary>
    /// محرك حساب الطوب المتقدم - يفصل الكميات الثلاث ويحسب المونة
    /// </summary>
    public class BrickCalculationEngine
    {
        /// <summary>
        /// حساب الطوب والمونة لحائط واحد
        /// </summary>
        public BrickCalculationResult CalculateWall(
            Wall wall,
            BrickMaterial brickMaterial,
            double cementBagWeight = 50.0, // وزن شيكارة الأسمنت بالكجم
            double mortarMixRatioCement = 1.0, // نسبة الأسمنت في الخلط
            double mortarMixRatioSand = 4.0, // نسبة الرمل في الخلط
            double cementDensity = 1440.0, // كثافة الأسمنت كجم/م³
            double sandDensity = 1600.0 // كثافة الرمل كجم/م³
        )
        {
            var result = new BrickCalculationResult
            {
                BrickMaterialId = brickMaterial.Id,
                BrickMaterialName = brickMaterial.Name,
                BrickLength = brickMaterial.Length,
                BrickWidth = brickMaterial.Width,
                BrickHeight = brickMaterial.Height,
                MortarThickness = brickMaterial.MortarThicknessHorizontal
            };

            // 1. حساب المساحة الإجمالية
            result.TotalWallArea = wall.TotalArea;

            // 2. حساب إجمالي الخصومات
            result.TotalDeductionArea = wall.TotalDoorArea + wall.TotalWindowArea + 
                                        wall.TotalColumnArea + wall.TotalBeamArea;

            // 3. حساب المساحة الصافية
            result.NetWallArea = result.TotalWallArea - result.TotalDeductionArea;

            // 4. حساب مساحة الطوبة مع المونة
            double brickLengthWithMortar = brickMaterial.Length + brickMaterial.MortarThicknessVertical;
            double brickHeightWithMortar = brickMaterial.Height + brickMaterial.MortarThicknessHorizontal;
            result.BrickAreaWithMortar = brickLengthWithMortar * brickHeightWithMortar;

            // 5. حساب عدد الطوب لكل متر مربع
            result.BricksPerSquareMeter = 1.0 / result.BrickAreaWithMortar;

            // 6. حساب كمية الطوب قبل الخصم (الكمية الإجمالية)
            // مراعاة سمك الحائط: 12 سم = طبقة واحدة، 25 سم = طبقتين (مضاعف)
            double thicknessMultiplier = wall.Thickness >= 0.20 ? 2.0 : 1.0; // 20 سم أو أكثر = طبقتين
            result.GrossBrickQuantity = result.TotalWallArea * result.BricksPerSquareMeter * thicknessMultiplier;

            // 7. حساب خصومات بالطوب
            result.DoorDeductionBricks = wall.TotalDoorArea * result.BricksPerSquareMeter * thicknessMultiplier;
            result.WindowDeductionBricks = wall.TotalWindowArea * result.BricksPerSquareMeter * thicknessMultiplier;
            result.ColumnDeductionBricks = wall.TotalColumnArea * result.BricksPerSquareMeter * thicknessMultiplier;
            result.BeamDeductionBricks = wall.TotalBeamArea * result.BricksPerSquareMeter * thicknessMultiplier;

            // 8. حساب عدد الطوب النظيف (الكمية الهندسية الصافية)
            result.NetQuantity = result.NetWallArea * result.BricksPerSquareMeter * thicknessMultiplier;

            // 7. كمية المقايسة (قد تختلف حسب قواعد القياس - حالياً نفس الكمية الصافية)
            result.MeasurementQuantity = result.NetQuantity;

            // 8. حساب الهالك
            result.WastePercentage = brickMaterial.DefaultWastePercentage;
            result.WasteQuantity = result.NetQuantity * (result.WastePercentage / 100.0);

            // 9. كمية الشراء بعد الهالك
            result.PurchaseQuantity = result.NetQuantity + result.WasteQuantity;

            // 10. حساب المونة
            result.WallVolume = result.NetWallArea * wall.Thickness;
            result.BrickVolume = result.NetQuantity * (brickMaterial.Length * brickMaterial.Width * brickMaterial.Height);
            result.NetMortarVolume = result.WallVolume - result.BrickVolume;

            // 11. هالك المونة
            result.MortarWastePercentage = 5.0; // افتراضي 5% للمونة
            result.TotalMortarVolume = result.NetMortarVolume * (1.0 + result.MortarWastePercentage / 100.0);

            // 12. تحويل المونة إلى أسمنت ورمل
            // حجم الخلط الإجمالي = حجم الأسمنت + حجم الرمل
            // النسبة: 1:4 تعني أن الأسمنت 1/5 والرمل 4/5
            double totalMixParts = mortarMixRatioCement + mortarMixRatioSand;
            double cementVolume = result.TotalMortarVolume * (mortarMixRatioCement / totalMixParts);
            double sandVolume = result.TotalMortarVolume * (mortarMixRatioSand / totalMixParts);

            // تحويل حجم الأسمنت إلى وزن ثم إلى عدد شكاير
            double cementWeight = cementVolume * cementDensity;
            result.CementBags = Math.Ceiling(cementWeight / cementBagWeight);

            // حجم الرمل
            result.SandVolume = sandVolume;

            return result;
        }

        /// <summary>
        /// حساب الطوب لمجموعة حوائط
        /// </summary>
        public BrickCalculationResult CalculateMultipleWalls(
            List<Wall> walls,
            BrickMaterial brickMaterial,
            double cementBagWeight = 50.0,
            double mortarMixRatioCement = 1.0,
            double mortarMixRatioSand = 4.0,
            double cementDensity = 1440.0,
            double sandDensity = 1600.0
        )
        {
            var totalResult = new BrickCalculationResult
            {
                BrickMaterialId = brickMaterial.Id,
                BrickMaterialName = brickMaterial.Name,
                BrickLength = brickMaterial.Length,
                BrickWidth = brickMaterial.Width,
                BrickHeight = brickMaterial.Height,
                MortarThickness = brickMaterial.MortarThicknessHorizontal
            };

            foreach (var wall in walls)
            {
                var wallResult = CalculateWall(wall, brickMaterial, cementBagWeight, 
                    mortarMixRatioCement, mortarMixRatioSand, cementDensity, sandDensity);

                totalResult.TotalWallArea += wallResult.TotalWallArea;
                totalResult.TotalDeductionArea += wallResult.TotalDeductionArea;
                totalResult.NetWallArea += wallResult.NetWallArea;
                totalResult.NetQuantity += wallResult.NetQuantity;
                totalResult.MeasurementQuantity += wallResult.MeasurementQuantity;
                totalResult.WasteQuantity += wallResult.WasteQuantity;
                totalResult.PurchaseQuantity += wallResult.PurchaseQuantity;
                totalResult.WallVolume += wallResult.WallVolume;
                totalResult.BrickVolume += wallResult.BrickVolume;
                totalResult.NetMortarVolume += wallResult.NetMortarVolume;
                totalResult.TotalMortarVolume += wallResult.TotalMortarVolume;
                totalResult.CementBags += wallResult.CementBags;
                totalResult.SandVolume += wallResult.SandVolume;
                
                // إضافة تفاصيل الخصومات
                totalResult.GrossBrickQuantity += wallResult.GrossBrickQuantity;
                totalResult.DoorDeductionBricks += wallResult.DoorDeductionBricks;
                totalResult.WindowDeductionBricks += wallResult.WindowDeductionBricks;
                totalResult.ColumnDeductionBricks += wallResult.ColumnDeductionBricks;
                totalResult.BeamDeductionBricks += wallResult.BeamDeductionBricks;
            }

            // استخدام نفس مساحة الطوبة مع المونة من المادة
            double brickLengthWithMortar = brickMaterial.Length + brickMaterial.MortarThicknessVertical;
            double brickHeightWithMortar = brickMaterial.Height + brickMaterial.MortarThicknessHorizontal;
            totalResult.BrickAreaWithMortar = brickLengthWithMortar * brickHeightWithMortar;
            totalResult.BricksPerSquareMeter = 1.0 / totalResult.BrickAreaWithMortar;
            totalResult.WastePercentage = brickMaterial.DefaultWastePercentage;
            totalResult.MortarWastePercentage = 5.0;

            return totalResult;
        }
    }
}
