using System;
using System.Collections.Generic;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public class CalculationService
    {
        private Dictionary<string, CalculationItem> _calculations;

        public CalculationService()
        {
            _calculations = new Dictionary<string, CalculationItem>();
            InitializeCalculations();
        }

        private void InitializeCalculations()
        {
            _calculations["Brick"] = new BrickCalculationItem();
            _calculations["Ceramic"] = new CeramicCalculationItem();
            _calculations["Plaster"] = new PlasterCalculationItem();
            _calculations["Marble"] = new MarbleCalculationItem();
            _calculations["Paint"] = new PaintCalculationItem();
        }

        public CalculationItem GetCalculation(string type)
        {
            if (_calculations.ContainsKey(type))
            {
                return _calculations[type];
            }
            throw new ArgumentException($"نوع الحساب '{type}' غير موجود");
        }

        public List<CalculationItem> GetAllCalculations()
        {
            return new List<CalculationItem>(_calculations.Values);
        }

        public Dictionary<string, double> Calculate(string type, Dictionary<string, double> inputs, Dictionary<string, double> deductions)
        {
            var calculation = GetCalculation(type);
            calculation.Inputs = inputs;
            calculation.Deductions = deductions;
            return calculation.Calculate();
        }

        public List<OpeningItem> CalculateOpenings(List<OpeningItem> openings)
        {
            var results = new List<OpeningItem>();
            double totalDoorArea = 0;
            double totalWindowArea = 0;
            double totalColumnArea = 0;

            foreach (var opening in openings)
            {
                results.Add(opening);

                switch (opening.Type.ToLower())
                {
                    case "باب":
                    case "door":
                        totalDoorArea += opening.TotalArea;
                        break;
                    case "شباك":
                    case "window":
                        totalWindowArea += opening.TotalArea;
                        break;
                    case "عمود":
                    case "column":
                        totalColumnArea += opening.TotalArea;
                        break;
                }
            }

            return results;
        }

        public Dictionary<string, double> GetOpeningDeductions(List<OpeningItem> openings)
        {
            var deductions = new Dictionary<string, double>();
            double totalDoorArea = 0;
            double totalWindowArea = 0;
            double totalColumnArea = 0;

            foreach (var opening in openings)
            {
                switch (opening.Type.ToLower())
                {
                    case "باب":
                    case "door":
                        totalDoorArea += opening.TotalArea;
                        break;
                    case "شباك":
                    case "window":
                        totalWindowArea += opening.TotalArea;
                        break;
                    case "عمود":
                    case "column":
                        totalColumnArea += opening.TotalArea;
                        break;
                }
            }

            deductions["Doors"] = totalDoorArea;
            deductions["Windows"] = totalWindowArea;
            deductions["Columns"] = totalColumnArea;

            return deductions;
        }
    }
}
