using System;
using System.Collections.Generic;

namespace SimpleAccountingAppNew.Models
{
    public class PaintCalculationItem : CalculationItem
    {
        public PaintCalculationItem()
        {
            Name = "حساب الدهانات";
            Description = "حساب كمية الدهانات المطلوبة";
        }

        public override Dictionary<string, double> Calculate()
        {
            var results = new Dictionary<string, double>();

            // المدخلات المطلوبة
            double wallArea = Inputs.GetValueOrDefault("WallArea", 0); // مساحة الحوائط
            double ceilingArea = Inputs.GetValueOrDefault("CeilingArea", 0); // مساحة الأسقف
            double paintCoverage = Inputs.GetValueOrDefault("PaintCoverage", 10); // تغطية الدهان (م²/لتر)
            double coats = Inputs.GetValueOrDefault("Coats", 2); // عدد الطبقات
            double wastagePercentage = Inputs.GetValueOrDefault("WastagePercentage", 0.05); // نسبة الضياع

            // حساب المساحة الكلية
            double totalArea = wallArea + ceilingArea;
            double totalAreaWithCoats = totalArea * coats;

            // حساب عدد اللترات المطلوبة
            double paintLiters = totalAreaWithCoats / paintCoverage;

            // إضافة نسبة ضياع
            paintLiters *= (1 + wastagePercentage);

            // تحديث النتائج
            TotalArea = totalArea;
            TotalQuantity = paintLiters; // عدد اللترات
            UpdateTotalCost();

            // إرجاع النتائج التفصيلية
            results["WallArea"] = wallArea;
            results["CeilingArea"] = ceilingArea;
            results["TotalArea"] = totalArea;
            results["TotalAreaWithCoats"] = totalAreaWithCoats;
            results["PaintLiters"] = paintLiters;
            results["PaintCoverage"] = paintCoverage;
            results["Coats"] = coats;

            return results;
        }
    }
}
