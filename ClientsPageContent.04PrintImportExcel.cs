// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من ClientsPageContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls; // Added SelectionChangedEventArgs using
using SimpleAccountingAppNew.Services;
using ClosedXML.Excel;
using MessageBox = System.Windows.MessageBox; // تحديد MessageBox الخاص بـ WPF
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class ClientsPageContent
    {
        private void PrintFilesButton_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentClient == null)
            {
                AppDialogs.Show("الرجاء تحديد عميل لطباعة ملفاته.", "لا يوجد عميل", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Views.Shell.ShellWindow.GoToRoute(
                Services.Navigation.ShellRoutes.ClientExcelFiles,
                Services.Navigation.NavigationParameters.Of(
                    Services.Navigation.ShellParameterKeys.ClientId,
                    CurrentClient.ID));
        }

        public void RefreshCompanyInfo()
        {
            // هذه الدالة تسمح بتحديث معلومات الشركة في هذه الصفحة
            // سيتم استدعاؤها عند تغيير الإعدادات
            // يمكن إضافة منطق تحديث هنا إذا لزم
        }

        private async void ImportFromExcelButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsViewerBlocked("لاستيراد العملاء")) return;
            // استيراد قبل اكتمال التحميل الأولي كان سيُدهس
            // نتيجته ببيانات الاستعلام الأقدم عند اكتماله
            if (!_dataLoaded)
                await EnsureDataLoadedAsync(forceReload: false);
            var openFileDialog = new Microsoft.Win32.OpenFileDialog();
            openFileDialog.Filter = "Excel Files (*.xlsx)|*.xlsx|All files (*.*)|*.*";
            openFileDialog.Title = "اختيار ملف Excel لاستيراد بيانات العملاء";

            if (openFileDialog.ShowDialog() == true)
            {
                try
                {
                    ImportClientsFromExcel(openFileDialog.FileName);
                }
                catch (Exception ex)
                {
                    AppDialogs.Show($"حدث خطأ أثناء استيراد البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ImportClientsFromExcel(string filePath)
        {
            try
            {
                using var workbook = new XLWorkbook(filePath);
                var worksheet = workbook.Worksheet(1);

                // قراءة البيانات من Excel
                var clientsToImport = new List<Client>();
                var firstRow = worksheet.FirstRowUsed();

                if (firstRow == null)
                {
                    AppDialogs.Show("الملف فارغ أو لا يحتوي على بيانات", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // قراءة من الصف الثاني (بعد العناوين)
                var rows = worksheet.RowsUsed().Skip(1);

                // إنشاء DbContext للبحث عن المهندس الافتراضي
                using var dbContext = new AppDbContext();
                var defaultEngineer = dbContext.Engineers.FirstOrDefault(e => e.Name == "أحمد عبدالعال عبدالله");

                // أكواد متسلسلة محليًا: GenerateNewClientCode يقرأ قاعدة البيانات فقط،
                // فاستدعاؤه لكل صف قبل الحفظ كان يعطي كل الصفوف الكود نفسه.
                string firstCode = GenerateNewClientCode(dbContext);
                int nextCodeNumber = int.TryParse(firstCode.Substring(2), out int parsedCode) ? parsedCode : 1;
                var existingKeys = new HashSet<string>(
                    dbContext.Clients.Select(c => (c.OwnerName ?? "") + "|" + (c.PieceNumber ?? "")).ToList());
                int invalidCount = 0;
                int duplicateCount = 0;

                foreach (var row in rows)
                {
                    var client = new Client
                    {
                        ClientCode = $"C-{nextCodeNumber:D2}",
                        OwnerName = row.Cell(2).GetString(),
                        PieceNumber = row.Cell(3).GetString(),
                        NeighborhoodNumber = row.Cell(4).GetString(),
                        DistrictNumber = row.Cell(5).GetString(),
                        Model = row.Cell(6).GetString(),
                        AgentName = row.Cell(7).GetString(),
                        PhoneNumber = row.Cell(8).GetString(),
                        IDCardNumber = row.Cell(9).GetString(),
                        Address = row.Cell(10).GetString(),
                        CityAndGovernorate = row.Cell(11).GetString(),
                        Profession = row.Cell(12).GetString()
                    };

                    // التحقق من البيانات المطلوبة
                    if (string.IsNullOrWhiteSpace(client.OwnerName))
                    {
                        invalidCount++;
                        continue; // تخطي الصفوف غير المكتملة
                    }
                    client.OwnerName = client.OwnerName.Trim();

                    // منع إعادة استيراد عميل موجود (نفس الاسم ورقم القطعة)
                    string clientKey = client.OwnerName + "|" + (client.PieceNumber ?? "");
                    if (existingKeys.Contains(clientKey))
                    {
                        duplicateCount++;
                        continue;
                    }
                    existingKeys.Add(clientKey);

                    // التحقق من طول اسم المالك
                    if (client.OwnerName.Length < 3 || client.OwnerName.Length > 100)
                    {
                        continue; // اسم المالك يجب أن يكون بين 3 و 100 حرف
                    }

                    // التحقق من صيغة رقم الهاتف (إذا كان موجوداً)
                    if (!string.IsNullOrWhiteSpace(client.PhoneNumber) && client.PhoneNumber.Length > 20)
                    {
                        continue; // رقم الهاتف يجب أن لا يتجاوز 20 حرف
                    }

                    // التحقق من صيغة رقم البطاقة (إذا كان موجوداً)
                    if (!string.IsNullOrWhiteSpace(client.IDCardNumber) && client.IDCardNumber.Length > 20)
                    {
                        continue; // رقم البطاقة يجب أن لا يتجاوز 20 حرف
                    }

                    // Model يمكن أن يكون أي قيمة - لا يوجد قيد

                    // توحيد النموذج (حذف المسافات)
                    if (!string.IsNullOrWhiteSpace(client.Model))
                    {
                        client.Model = client.Model.Replace(" ", "");
                    }

                    // تعيين المهندس المسؤول الافتراضي
                    if (defaultEngineer != null)
                    {
                        client.EngineerId = defaultEngineer.Id;
                    }

                    // تعيين المدينة والمحافظة الافتراضية للقطعة
                    if (string.IsNullOrWhiteSpace(client.PieceCity))
                    {
                        client.PieceCity = "العاشر من رمضان";
                    }
                    if (string.IsNullOrWhiteSpace(client.PieceGovernorate))
                    {
                        client.PieceGovernorate = "الشرقية";
                    }
                    // مدينة/نشاط تسعير افتراضيان للمستوردين
                    client.LicenseCityId = LicensePricingService.FindCityByName(
                            _licenseCities.Where(c => c.IsActive), client.PieceCity)?.Id
                        ?? LicensePricingService.FindDefaultCity(
                            _licenseCities.Where(c => c.IsActive))?.Id;
                    client.LicenseActivityId = LicensePricingService.DefaultActivity(
                        LicensePricingService.AvailableActivities(
                            _licenseActivities.Where(a => a.IsActive).ToList(), _licensePriceRows, client.LicenseCityId, DateTime.Today))?.Id;

                    // تعيين مساحة الأرض وطول الأرض حسب النموذج
                    if (!string.IsNullOrWhiteSpace(client.Model))
                    {
                        string normalizedModel = client.Model.Replace(" ", "").ToLower();
                        if (normalizedModel == "ج" || normalizedModel == "ج1" || normalizedModel == "ب" || normalizedModel == "ب1")
                        {
                            client.LandArea = 276;
                            client.LandLength = 23;
                        }
                        else if (normalizedModel == "أ" || normalizedModel == "أ1")
                        {
                            client.LandArea = 209;
                            client.LandLength = 19;
                        }
                        // عرض الأرض المستورد يُحسب ويُحفظ معه
                        client.BackfillLandWidth();
                    }

                    clientsToImport.Add(client);
                    nextCodeNumber++;
                }

                if (clientsToImport.Count == 0)
                {
                    AppDialogs.Show("لم يتم العثور على بيانات صالحة للاستيراد", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // حفظ في قاعدة البيانات
                int importedCount = 0;
                int skippedCount = 0;

                foreach (var client in clientsToImport)
                {
                    // التحقق من عدم وجود العميل مسبقاً
                    var existingClient = dbContext.Clients.FirstOrDefault(c => c.ClientCode == client.ClientCode);
                    if (existingClient != null)
                    {
                        skippedCount++;
                        continue;
                    }

                    dbContext.Clients.Add(client);
                    importedCount++;
                }

                dbContext.SaveChanges();

                // تحديث القائمة
                LoadAllClients();

                AppDialogs.Show(
                    $"تم استيراد {importedCount} عميل بنجاح!\n" +
                    $"تم تخطي {skippedCount + duplicateCount} عميل (موجود مسبقاً) و{invalidCount} صف غير صالح",
                    "نجاح الاستيراد",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"حدث خطأ أثناء قراءة ملف Excel: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
