using System;
using System.Collections.Generic;

namespace SimpleAccountingAppNew.Models
{
    public class PlasterCalculationItem : CalculationItem
    {
        public PlasterCalculationItem()
        {
            Name = "حساب المحارة";
            Description = "حساب كمية المحارة للحوائط والأسقف";
        }

        public override Dictionary<string, double> Calculate()
        {
            var results = new Dictionary<string, double>();

            // المدخلات المطلوبة
            double wallArea = Inputs.GetValueOrDefault("WallArea", 0); // مساحة الحوائط
            double ceilingArea = Inputs.GetValueOrDefault("CeilingArea", 0); // مساحة الأسقف
            double plasterThickness = Inputs.GetValueOrDefault("PlasterThickness", 0.02); // سماكة المحارة بالمتر
            double wastagePercentage = Inputs.GetValueOrDefault("WastagePercentage", 0.05); // نسبة الضياع

            // حساب الحجم المطلوب للمحارة
            double wallVolume = wallArea * plasterThickness;
            double ceilingVolume = ceilingArea * plasterThickness;
            double totalVolume = wallVolume + ceilingVolume;

            // إضافة نسبة ضياع
            totalVolume *= (1 + wastagePercentage);

            // تحديث النتائج
            TotalArea = wallArea + ceilingArea;
            TotalQuantity = totalVolume; // الحجم بالمتر المكعب
            UpdateTotalCost();

            // إرجاع النتائج التفصيلية
            results["WallArea"] = wallArea;
            results["CeilingArea"] = ceilingArea;
            results["WallVolume"] = wallVolume;
            results["CeilingVolume"] = ceilingVolume;
            results["TotalVolume"] = totalVolume;
            results["PlasterThickness"] = plasterThickness;

            return results;
        }
    }
}
