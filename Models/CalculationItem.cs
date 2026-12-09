using System;
using System.Collections.Generic;

namespace SimpleAccountingAppNew.Models
{
    public abstract class CalculationItem
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public double TotalArea { get; set; }
        public double TotalQuantity { get; set; }
        public double UnitPrice { get; set; }
        public double TotalCost { get; set; }
        public Dictionary<string, double> Deductions { get; set; } = new Dictionary<string, double>();
        public Dictionary<string, double> Inputs { get; set; } = new Dictionary<string, double>();

        public abstract Dictionary<string, double> Calculate();
        
        public void UpdateTotalCost()
        {
            TotalCost = TotalQuantity * UnitPrice;
        }
    }
}
