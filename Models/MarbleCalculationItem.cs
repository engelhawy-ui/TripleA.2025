using System;
using System.Collections.Generic;

namespace SimpleAccountingAppNew.Models
{
    public class MarbleCalculationItem : CalculationItem
    {
        public MarbleCalculationItem()
        {
            Name = "حساب الكسمازيت";
            Description = "حساب كمية الكسمازيت المطلوبة";
        }

        public override Dictionary<string, double> Calculate()
        {
            var results = new Dictionary<string, double>();

            // المدخلات الم-required
            double wallArea = Inputs.GetValueOrDefault("WallArea", 0); // مساحة الحوائط
            double floorArea = Inputs.GetValueOrDefault("FloorArea", 0); // مساحة الأرضية
            double marbleThickness = Inputs.GetValueOrDefault("MarbleThickness", 0.02); // سماكة الكسمازيت بالمتر
            double marbleDensity = Inputs.GetValueOrDefault("MarbleDensity", 2700); // كثافة الكسمازيت (كجم/م³)
            double wastagePercentage = Inputs.GetValueOrDefault("WastagePercentage", 0.08); // نسبة الضياع

            // حساب الحجم المطلوب للكسمازيت
            double wallVolume = wallArea * marbleThickness;
            double floorVolume = floorArea * marbleThickness;
            double totalVolume = wallVolume + floorVolume;

            // إضافة نسبة ضياع
            totalVolume *= (1 + wastagePercentage);

            // حساب الوزن الكلي
            double totalWeight = totalVolume * marbleDensity;

            // تحديث النتائج
            TotalArea = wallArea + floorArea;
            TotalQuantity = totalVolume; // الحجم بالمتر المكعب
            UpdateTotalCost();

            // إرجاع النتائج التفصيلية
            results["WallArea"] = wallArea;
            results["FloorArea"] = floorArea;
            results["WallVolume"] = wallVolume;
            results["FloorVolume"] = floorVolume;
            results["TotalVolume"] = totalVolume;
            results["TotalWeight"] = totalWeight;
            results["MarbleThickness"] = marbleThickness;
            results["MarbleDensity"] = marbleDensity;

            return results;
        }
    }
}
