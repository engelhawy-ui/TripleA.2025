using SimpleAccountingAppNew.Models.Quantity;

namespace SimpleAccountingAppNew.Services.Quantity
{
    /// <summary>
    /// محرك الخصومات - يحسب خصومات الحوائط (أبواب، شبابيك، أعمدة، كمرات)
    /// </summary>
    public class DeductionEngine
    {
        /// <summary>
        /// حساب خصومات حائط واحد
        /// </summary>
        public void CalculateWallDeductions(Wall wall)
        {
            double totalDoorArea = 0;
            double totalWindowArea = 0;
            double totalColumnArea = 0;
            double totalBeamArea = 0;

            foreach (var deduction in wall.Deductions)
            {
                double finalArea = deduction.FinalDeductionArea;

                switch (deduction.DeductionType.ToLower())
                {
                    case "باب":
                    case "door":
                        totalDoorArea += finalArea;
                        break;
                    case "شباك":
                    case "window":
                        totalWindowArea += finalArea;
                        break;
                    case "عمود":
                    case "column":
                        totalColumnArea += finalArea;
                        break;
                    case "كمرة":
                    case "beam":
                        totalBeamArea += finalArea;
                        break;
                }
            }

            wall.TotalDoorArea = totalDoorArea;
            wall.TotalWindowArea = totalWindowArea;
            wall.TotalColumnArea = totalColumnArea;
            wall.TotalBeamArea = totalBeamArea;

            // حساب المساحة الصافية
            double totalDeductions = totalDoorArea + totalWindowArea + totalColumnArea + totalBeamArea;
            wall.NetArea = wall.TotalArea - totalDeductions;
        }

        /// <summary>
        /// حساب خصومات مجموعة حوائط
        /// </summary>
        public void CalculateMultipleWallsDeductions(List<Wall> walls)
        {
            foreach (var wall in walls)
            {
                CalculateWallDeductions(wall);
            }
        }

        /// <summary>
        /// التحقق من عدم وجود خصم مزدوج
        /// </summary>
        public bool CheckForDuplicateDeductions(Wall wall)
        {
            // التحقق من أن نفس الفتحة لا تخصم مرتين
            var deductionNumbers = wall.Deductions.Select(d => d.DeductionNumber).ToList();
            var uniqueNumbers = deductionNumbers.Distinct().ToList();

            return deductionNumbers.Count == uniqueNumbers.Count;
        }

        /// <summary>
        /// التحقق من أن الخصم لا يتجاوز مساحة الحائط
        /// </summary>
        public bool ValidateDeductions(Wall wall)
        {
            double totalDeductions = wall.Deductions.Sum(d => d.FinalDeductionArea);
            return totalDeductions <= wall.TotalArea;
        }
    }
}
