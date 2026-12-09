using Microsoft.EntityFrameworkCore;
using System;
using System.IO;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew
{
    public class DatabaseImporter
    {
        public static void ImportFromBackup(string backupPath)
        {
            try
            {
                Console.WriteLine("=== استيراد البيانات من النسخة الاحتياطية ===");
                Console.WriteLine($"مسار النسخة الاحتياطية: {backupPath}");
                
                if (!File.Exists(backupPath))
                {
                    Console.WriteLine("❌ ملف النسخة الاحتياطية غير موجود!");
                    return;
                }
                
                // إنشاء اتصال بقاعدة البيانات الاحتياطية
                var backupOptions = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={backupPath}")
                    .Options;
                
                // الاتصال بقاعدة البيانات الحالية
                var currentOptions = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={SettingsManager.CurrentSettings.DatabasePath}")
                    .Options;
                
                using (var backupContext = new AppDbContext(backupOptions))
                using (var currentContext = new AppDbContext(currentOptions))
                {
                    Console.WriteLine("✅ تم الاتصال بقاعدة البيانات الاحتياطية");
                    Console.WriteLine("✅ تم الاتصال بقاعدة البيانات الحالية");
                    
                    // التأكد من إنشاء قاعدة البيانات الحالية
                    currentContext.Database.EnsureCreated();
                    
                    // استيراد العملاء
                    Console.WriteLine("\n📥 استيراد العملاء...");
                    var backupClients = backupContext.Clients.ToList();
                    Console.WriteLine($"وجد {backupClients.Count} عميل في النسخة الاحتياطية");
                    
                    // إضافة العملاء الجدد مباشرة
                    foreach (var client in backupClients)
                    {
                        currentContext.Clients.Add(new Client
                        {
                            OwnerName = client.OwnerName,
                            ClientCode = client.ClientCode,
                            PhoneNumber = client.PhoneNumber,
                            IDCardNumber = client.IDCardNumber,
                            Address = client.Address,
                            CityAndGovernorate = client.CityAndGovernorate,
                            Profession = client.Profession,
                            PieceNumber = client.PieceNumber,
                            NeighborhoodNumber = client.NeighborhoodNumber,
                            DistrictNumber = client.DistrictNumber,
                            Model = client.Model,
                            BasementCount = client.BasementCount,
                            GroundFloor = client.GroundFloor,
                            RepeatedFloors = client.RepeatedFloors,
                            RoofRooms = client.RoofRooms,
                            HasWaterTank = client.HasWaterTank,
                            HasMezzanineFloor = client.HasMezzanineFloor,
                            LandArea = client.LandArea,
                            LandLength = client.LandLength,
                            LandWidth = client.LandWidth
                        });
                    }
                    currentContext.SaveChanges();
                    Console.WriteLine($"✅ تم استيراد {backupClients.Count} عميل");
                    
                    // استيراد المعاملات
                    Console.WriteLine("\n📥 استيراد المعاملات...");
                    var backupTransactions = backupContext.Transactions.ToList();
                    Console.WriteLine($"وجد {backupTransactions.Count} معاملة في النسخة الاحتياطية");
                    
                    // إضافة المعاملات الجديدة مباشرة
                    foreach (var transaction in backupTransactions)
                    {
                        currentContext.Transactions.Add(new Transaction
                        {
                            Item = transaction.Item,
                            Amount = transaction.Amount,
                            Date = transaction.Date,
                            Notes = transaction.Notes,
                            Type = transaction.Type,
                            ClientId = transaction.ClientId
                        });
                    }
                    currentContext.SaveChanges();
                    Console.WriteLine($"✅ تم استيراد {backupTransactions.Count} معاملة");
                    
                    // استيراد العقود الجديدة
                    Console.WriteLine("\n📥 استيراد العقود الجديدة...");
                    var backupNewContracts = backupContext.NewContracts.ToList();
                    Console.WriteLine($"وجد {backupNewContracts.Count} عقد جديد في النسخة الاحتياطية");
                    
                    // إضافة العقود الجديدة مباشرة
                    foreach (var contract in backupNewContracts)
                    {
                        currentContext.NewContracts.Add(new NewContract
                        {
                            ClientId = contract.ClientId,
                            ContractType = contract.ContractType,
                            EngineerId = contract.EngineerId,
                            ContractDate = contract.ContractDate,
                            ContractNumber = contract.ContractNumber,
                            OfficeAddress = contract.OfficeAddress,
                            TaxCardNumber = contract.TaxCardNumber,
                            TotalCost = contract.TotalCost,
                            TotalFees = contract.TotalFees,
                            GrandTotal = contract.GrandTotal,
                            Notes = contract.Notes,
                            CreatedDate = contract.CreatedDate,
                            LastModifiedDate = contract.LastModifiedDate
                        });
                    }
                    currentContext.SaveChanges();
                    Console.WriteLine($"✅ تم استيراد {backupNewContracts.Count} عقد جديد");
                    
                    Console.WriteLine("\n🎉 تم استيراد جميع البيانات بنجاح!");
                    Console.WriteLine("💾 تم حفظ البيانات في قاعدة البيانات الحالية");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ حدث خطأ أثناء الاستيراد: {ex.Message}");
                Console.WriteLine($"التفاصيل: {ex.StackTrace}");
            }
        }
    }
}
