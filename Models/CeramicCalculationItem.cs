using System;
using System.Collections.Generic;

namespace SimpleAccountingAppNew.Models
{
    public class CeramicCalculationItem : CalculationItem
    {
        public CeramicCalculationItem()
        {
            Name = "حساب السيراميك";
            Description = "حساب كمية السيراميك المطلوبة";
        }

        public override Dictionary<string, double> Calculate()
        {
            var results = new Dictionary<string, double>();

            // المدخلات المطلوبة
            double floorArea = Inputs.GetValueOrDefault("FloorArea", 0); // مساحة الأرضية
            double ceramicWeight = Inputs.GetValueOrDefault("CeramicWeight", 20); // وزن السيراميك (كجم/م²)
            double ceramicSize = Inputs.GetValueOrDefault("CeramicSize", 0.3); // حجم السيراميك (متر)
            double wastagePercentage = Inputs.GetValueOrDefault("WastagePercentage", 0.05); // نسبة الضياع

            // حساب عدد السيراميك
            double piecesPerSqm = 1.0 / (ceramicSize * ceramicSize);
            double totalPieces = floorArea * piecesPerSqm;
            
            // إضافة نسبة ضياع
            totalPieces *= (1 + wastagePercentage);

            // حساب الوزن الكلي
            double totalWeight = floorArea * ceramicWeight;

            // تحديث النتائج
            TotalArea = floorArea;
            TotalQuantity = Math.Ceiling(totalPieces);
            UpdateTotalCost();

            // إرجاع النتائج التفصيلية
            results["FloorArea"] = floorArea;
            results["PiecesPerSqm"] = piecesPerSqm;
            results["TotalPieces"] = TotalQuantity;
            results["TotalWeight"] = totalWeight;
            results["CeramicWeight"] = ceramicWeight;

            return results;
        }
    }
}
