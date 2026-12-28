using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات العملاء/الموردين/الموظفين: حارس حذف يعدّ كل
    /// ارتباط، Restrict لعقود العميل، بحث لا يدمر تعديلًا،
    /// LandWidth يُحفظ ويُعبأ رجعيًا، مسح مهندس/استشاري بـ«بدون»
    /// مع استرجاع الإلغاء، مشاريع مقاول في حذف المورد، حارس
    /// تغييرات الموظفين وتحقق قبل الإسناد، مرفق يقص الاسم
    /// حافظًا الامتداد وحد حجم قبل القراءة وصورة معلقة لا تضيع
    /// وإعادة تحديد بعد الحفظ، ومجلد عميل مرمّز للجديد فقط.
    /// كل البيانات اصطناعية مؤقتة.
    /// </summary>
    [Collection("PermissionService")]
    public class PeopleFixesTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-people-" + Guid.NewGuid().ToString("N"));

        public PeopleFixesTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, "t.db")};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.EnsureCreated();
            return context;
        }

        private static string RepoRoot()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root,
                       "SimpleAccountingAppNew.csproj")))
            {
                var parent = Directory.GetParent(root);
                Assert.NotNull(parent);
                root = parent!.FullName;
            }
            return root;
        }

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static string Source(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, relative)))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return ReadPartialAware(dir!.FullName, relative);
        }

        [Fact]
        public void ClientLinks_CountsEveryLinkKind()
        {
            using var context = NewContext();
            var client = new Client { ClientCode = "C-1", OwnerName = "عميل تجريبي" };
            var engineer = new Engineer { Name = "مهندس تجريبي" };
            var supplier = new SupplierOrContractor { Name = "مورد تجريبي", Type = "Supplier" };
            var type = new SiteProjectType { TypeName = "سكني" };
            context.AddRange(client, engineer, supplier, type);
            context.SaveChanges();

            var newContract = new NewContract
            {
                ClientId = client.ID, EngineerId = engineer.Id,
                ContractNumber = "N-1"
            };
            context.Add(newContract);
            context.SaveChanges();

            context.AddRange(
                new ProfessionalSupervisionContract
                    { ClientId = client.ID, EngineerId = engineer.Id, ContractNumber = "S-1" },
                new ProfessionalLicenseContract
                    { ClientId = client.ID, EngineerId = engineer.Id, ContractNumber = "L-1" },
                new LandLicenseContract
                    { ClientId = client.ID, EngineerId = engineer.Id, ContractId = newContract.ID },
                new SupervisionContract
                    { ClientId = client.ID, EngineerId = engineer.Id, ContractId = newContract.ID },
                new ContractPayment
                    { ClientId = client.ID, ContractId = newContract.ID, AmountPaid = 100m },
                new PurchaseInvoice
                {
                    SupplierOrContractorId = supplier.ID, ClientId = client.ID,
                    TotalAmount = 500m
                },
                new SupplierPayment
                {
                    SupplierOrContractorId = supplier.ID, CustomerId = client.ID,
                    Amount = 50m, PaymentMethod = "نقدي", TransactionNumber = "T-1"
                },
                new LicenseCostCalculationSnapshot { ClientId = client.ID },
                new TodoItem { ClientId = client.ID, Title = "مهمة" },
                new SiteProject
                {
                    ProjectCode = "P-1", ProjectName = "مشروع", ClientId = client.ID,
                    ProjectTypeId = type.Id, SiteAddress = "عنوان",
                    ContractorId = supplier.ID
                });
            context.SaveChanges();

            var links = PeopleDeletionGuard.ClientLinks(context, client.ID);
            Assert.True(links.Any);
            Assert.Contains("عقود إشراف: 1", links.Describe());
            Assert.Contains("عقود ترخيص: 1", links.Describe());
            Assert.Contains("دفعات عقود: 1", links.Describe());
            Assert.Contains("فواتير شراء: 1", links.Describe());
            Assert.Contains("دفعات موردين محسوبة عليه: 1", links.Describe());
            // اللقطات لا تمنع حذف العميل (لا واجهة حذف لها)
            Assert.DoesNotContain("لقطات", links.Describe());
            Assert.Contains("مشاريع مواقع: 1", links.Describe());
            // عقد جديد + أرض + إشراف قديم
            Assert.Contains("عقود قديمة (جديدة/أرض/إشراف): 3", links.Describe());

            var supplierLinks = PeopleDeletionGuard.SupplierLinks(context, supplier.ID);
            Assert.Contains("مشاريع مقاول: 1", supplierLinks.Describe());
            Assert.Contains("فواتير مشتريات: 1", supplierLinks.Describe());
            Assert.Contains("دفعات: 1", supplierLinks.Describe());
        }

        [Fact]
        public void ClientContracts_AreRestrictNotCascade()
        {
            using var context = NewContext();
            foreach (var entityType in new[]
            {
                typeof(ProfessionalLicenseContract),
                typeof(ProfessionalSupervisionContract),
                typeof(LandLicenseContract),
                typeof(SupervisionContract),
                typeof(ContractPayment),
                typeof(NewContract)
            })
            {
                var fk = context.Model.FindEntityType(entityType)!
                    .GetForeignKeys()
                    .Single(f => f.Properties.Any(p => p.Name == "ClientId"));
                Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior);
            }
        }

        [Fact]
        public void LandWidth_BackfillsFromAreaAndLength_AndKeepsStored()
        {
            var legacy = new Client { LandArea = 276m, LandLength = 23m };
            Assert.True(legacy.BackfillLandWidth());
            Assert.Equal(12m, legacy.LandWidth);

            var stored = new Client { LandWidth = 9.5m };
            Assert.False(stored.BackfillLandWidth());
            Assert.Equal(9.5m, stored.EffectiveLandWidth);

            var empty = new Client();
            Assert.False(empty.BackfillLandWidth());
            Assert.Null(empty.EffectiveLandWidth);
        }

        [Fact]
        public void ClientFolder_NewGetsCode_LegacyLinkedNotMoved()
        {
            string basePath = Path.Combine(_dir, "clients");
            Directory.CreateDirectory(basePath);

            // جديد بلا مجلد: يأخذ الكود
            string fresh = ClientContractFileService.ResolveClientFolderPath(
                basePath, "عميل جديد", "C-180");
            Assert.Equal(Path.Combine(basePath, "C-180 - عميل جديد"), fresh);
            Assert.False(Directory.Exists(fresh));

            // قديم بالاسم وحده: يُربط كما هو ولا يُنقل/يُعاد تسميته
            string legacy = Path.Combine(basePath, "عميل قديم");
            Directory.CreateDirectory(legacy);
            File.WriteAllText(Path.Combine(legacy, "ورقة.txt"), "x");
            string resolved = ClientContractFileService.ResolveClientFolderPath(
                basePath, "عميل قديم", "C-10");
            Assert.Equal(legacy, resolved);
            Assert.True(File.Exists(Path.Combine(legacy, "ورقة.txt")));
            Assert.False(Directory.Exists(Path.Combine(basePath, "C-10 - عميل قديم")));

            // مرمّز باسم سابق: يُربط كما هو بعد تغيير الاسم
            string codedOld = Path.Combine(basePath, "C-11 - الاسم السابق");
            Directory.CreateDirectory(codedOld);
            Assert.Equal(codedOld, ClientContractFileService.ResolveClientFolderPath(
                basePath, "الاسم الجديد", "C-11"));
        }

        [Fact]
        public void AttachmentName_TruncationKeepsExtension()
        {
            string longName = new string('أ', 300) + ".pdf";
            string truncated = EmployeeAttachmentService.TruncateFileName(longName);
            Assert.Equal(255, truncated.Length);
            Assert.EndsWith(".pdf", truncated);

            var prepared = EmployeeAttachmentService.Prepare(
                longName, new byte[] { 1, 2, 3 }, EmployeeAttachmentType.Other);
            Assert.EndsWith(".pdf", prepared.FileName);
            Assert.True(prepared.FileName.Length <= 255);
        }

        [Fact]
        public void AttachmentSize_CheckedBeforeReading()
        {
            string big = Path.Combine(_dir, "big.pdf");
            using (var stream = new FileStream(big, FileMode.Create))
                stream.SetLength(EmployeeAttachmentService.MaxInputBytes + 1);
            Assert.Throws<EmployeeAttachmentException>(
                () => EmployeeAttachmentService.EnsureInputFileSize(big));
            Assert.Throws<EmployeeAttachmentException>(
                () => EmployeeAttachmentService.ReadInputFile(big));
        }

        [Fact]
        public void Pages_SearchDisabledWhileEditing_AndReselectAfterSave()
        {
            string clients = Source("ClientsPageContent.xaml.cs");
            Assert.Contains("PieceNumberSearch.IsEnabled = !isAddingOrEditing", clients);
            Assert.Contains("if (_isAddingNewClient || _isEditMode)", clients);
            // «بدون» للمهندس/الاستشاري واسترجاع الإلغاء وحفظ العرض
            Assert.Contains("— بدون —", clients);
            Assert.Contains("CurrentClient.EngineerId = _engineerIdBeforeEdit", clients);
            Assert.Contains("CurrentClient.SoilConsultantEngineerId = _soilConsultantIdBeforeEdit", clients);
            Assert.Contains("CurrentClient.LandWidth =", clients);
            Assert.Contains("client.BackfillLandWidth()", clients);
            // تنبيه مجلد العميل عند الحذف
            Assert.Contains("مجلد ملفاته على الجهاز لن يُحذف", clients);

            string suppliers = Source("SuppliersContent.xaml.cs");
            Assert.Contains("SearchTextBox.IsEnabled = isReadOnly", suppliers);
            Assert.Contains("SuppliersDataGrid.IsEnabled = isReadOnly", suppliers);
            Assert.Contains("ReselectSupplier(savedSupplierId)", suppliers);
            Assert.Contains("PeopleDeletionGuard.SupplierLinks", suppliers);
        }

        [Fact]
        public void EmployeesPage_DirtyGuard_ValidationBeforeAssign_PendingPhotoKept()
        {
            string page = Source("EmployeesPage.xaml.cs");
            Assert.Contains("IUnsavedChangesSource", page);
            // المحتوى هو مصدر حارس مغادرة Shell، ولا غلاف كلاسيكي
            Assert.Contains(
                "internal void AttachStandaloneDirtyGuard(Window window)", page);
            Assert.Contains("DirtyTracking.Attach(window, _dirty);", page);
            Assert.Contains("UnsavedChangesGuard.Register(window, this);", page);
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "EmployeesPage.Wrapper.cs")));
            Assert.Contains("EmployeesListBox.IsEnabled = !enable", page);
            Assert.Contains("SearchEmployeesTextBox.IsEnabled = !enable", page);
            // التحقق على قيم محلية قبل أي إسناد للموظف
            int validateAt = page.IndexOf("decimal.TryParse(BaseSalaryTextBox", StringComparison.Ordinal);
            int assignAt = page.IndexOf("_currentEmployee.Name = name", StringComparison.Ordinal);
            Assert.True(validateAt >= 0 && assignAt > validateAt);
            // صورة معلقة فاشلة تبقى ولا تُمسح، وإعادة تحديد بعد الحفظ
            Assert.Contains("photoFailed = true", page);
            Assert.Contains("_pendingPhoto = pendingPhoto", page);
            Assert.Contains("SelectEmployeeById(savedEmployeeId)", page);
            // حد الحجم قبل قراءة الملف
            Assert.Contains("EmployeeAttachmentService.ReadInputFile", page);
            Assert.DoesNotContain("File.ReadAllBytes(openFileDialog.FileName)", page);
        }
    }
}
