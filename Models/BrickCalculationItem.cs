using System;
using System.Collections.Generic;

namespace SimpleAccountingAppNew.Models
{
    public class BrickCalculationItem : CalculationItem
    {
        public BrickCalculationItem()
        {
            Name = "حساب الطوب";
            Description = "حساب عدد الطوب المطلوب";
        }

        public override Dictionary<string, double> Calculate()
        {
            var results = new Dictionary<string, double>();

            // المدخلات المطلوبة
            double wallArea = Inputs.GetValueOrDefault("WallArea", 0); // مساحة الجدار
            double floorHeight = Inputs.GetValueOrDefault("FloorHeight", 0); // ارتفاع الدور الصافي
            double brickWidth = Inputs.GetValueOrDefault("BrickWidth", 0.25); // عرض الطوبة بالمتر
            double brickHeight = Inputs.GetValueOrDefault("BrickHeight", 0.12); // ارتفاع الطوبة بالمتر
            double mortarThickness = Inputs.GetValueOrDefault("MortarThickness", 0.01); // سماكة المونة بالمتر

            // حساب مساحة الطوبة مع المونة
            double brickAreaWithMortar = (brickWidth + mortarThickness) * (brickHeight + mortarThickness);

            // حساب مساحة الفتحات
            double totalOpeningArea = 0;
            if (Deductions.ContainsKey("Doors"))
                totalOpeningArea += Deductions["Doors"];
            if (Deductions.ContainsKey("Windows"))
                totalOpeningArea += Deductions["Windows"];
            if (Deductions.ContainsKey("Columns"))
                totalOpeningArea += Deductions["Columns"];

            // المساحة الصافية
            double netArea = wallArea - totalOpeningArea;

            // عدد الطوب
            double brickCount = netArea / brickAreaWithMortar;

            // إضافة نسبة ضياع (5%)
            brickCount *= 1.05;

            // تحديث النتائج
            TotalArea = netArea;
            TotalQuantity = Math.Ceiling(brickCount);
            UpdateTotalCost();

            // إرجاع النتائج التفصيلية
            results["WallArea"] = wallArea;
            results["TotalOpeningArea"] = totalOpeningArea;
            results["NetArea"] = netArea;
            results["BrickCount"] = TotalQuantity;
            results["BrickAreaWithMortar"] = brickAreaWithMortar;

            return results;
        }
    }
}
