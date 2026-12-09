using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using System;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew
{
    public class CreateTestContract
    {
        public static async Task CreateSampleContractAsync()
        {
            using var context = new AppDbContext();

            // التحقق من وجود عميل ومهندس
            var client = await context.Clients.FirstOrDefaultAsync();
            var engineer = await context.Engineers.FirstOrDefaultAsync();

            if (client == null)
            {
                Console.WriteLine("لا يوجد عملاء في قاعدة البيانات");
                return;
            }

            if (engineer == null)
            {
                Console.WriteLine("لا يوجد مهندسين في قاعدة البيانات");
                return;
            }

            // إنشاء عقد إشراف جديد
            var contract = new NewContract
            {
                ContractType = ContractType.SupervisionContract,
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractDate = DateTime.Today,
                ContractNumber = "TEST-001",
                OfficeAddress = "القاهرة، شارع الحرية",
                TaxCardNumber = "123456789",
                TotalCost = 500000,
                TotalFees = 50000,
                GrandTotal = 550000,
                Notes = "عقد تجريبي للاختبار"
            };

            context.NewContracts.Add(contract);
            await context.SaveChangesAsync();

            // إنشاء تفاصيل عقد الإشراف
            var supervisionContract = new SupervisionContract
            {
                ContractId = contract.ID,
                ContractDate = DateTime.Today,
                ClientId = client.ID,
                EngineerId = engineer.Id,
                FeeType = "نسبة مئوية",
                FeeAmount = 50000,
                FeeDescription = "10% من التكلفة الإجمالية",
                FullContractText = "عقد إشراف تجريبي"
            };

            context.SupervisionContracts.Add(supervisionContract);
            await context.SaveChangesAsync();

            // إنشاء بنود الإشراف
            var items = new[]
            {
                new SupervisionItem
                {
                    SupervisionContractId = supervisionContract.ID,
                    ItemName = "الخرسانات",
                    ExpectedCost = 200000,
                    FeeType = SupervisionFeeType.Percentage,
                    FixedFeeAmount = 0,
                    FeePercentage = 10,
                    CalculatedFee = 20000,
                    Order = 1
                },
                new SupervisionItem
                {
                    SupervisionContractId = supervisionContract.ID,
                    ItemName = "المباني",
                    ExpectedCost = 150000,
                    FeeType = SupervisionFeeType.Percentage,
                    FixedFeeAmount = 0,
                    FeePercentage = 15,
                    CalculatedFee = 22500,
                    Order = 2
                },
                new SupervisionItem
                {
                    SupervisionContractId = supervisionContract.ID,
                    ItemName = "التشطيب",
                    ExpectedCost = 100000,
                    FeeType = SupervisionFeeType.Percentage,
                    FixedFeeAmount = 0,
                    FeePercentage = 8,
                    CalculatedFee = 8000,
                    Order = 3
                },
                new SupervisionItem
                {
                    SupervisionContractId = supervisionContract.ID,
                    ItemName = "الأعمال الكهربائية",
                    ExpectedCost = 50000,
                    FeeType = SupervisionFeeType.Percentage,
                    FixedFeeAmount = 0,
                    FeePercentage = 5,
                    CalculatedFee = 2500,
                    Order = 4
                }
            };

            context.SupervisionItems.AddRange(items);
            await context.SaveChangesAsync();

            Console.WriteLine($"تم إنشاء عقد تجريبي بنجاح!");
            Console.WriteLine($"رقم العقد: {contract.ContractNumber}");
            Console.WriteLine($"العميل: {client.OwnerName}");
            Console.WriteLine($"المهندس: {engineer.Name}");
            Console.WriteLine($"عدد البنود: {items.Length}");
        }
    }
}
