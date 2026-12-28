using System;
using System.IO;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تعديلان: (1) عميل بأكثر من قطعة بالحل الخفيف — نسخ
    /// البيانات الشخصية فقط لسجل جديد فارغ القطعة، اسم عرض مميز
    /// بالقطعة في القوائم، وتنبيه تكرار يفرّق نفس القطعة عن
    /// قطعة ثانية مشروعة؛ (2) اختيار طابعة قوالب Word/Excel في
    /// شاشة الملفات ومعاينتها مع تذكّر آخر اختيار، وطباعة
    /// للطابعة المختارة عبر Office نفسه، ومعاينة XPS يصيّرها
    /// Office المثبت. منطق نقي وفحص مصدري بلا ويندوز ولا Office.
    /// </summary>
    public class ClientMultiPieceTemplatePrinterTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-multipiece-printer-" + Guid.NewGuid().ToString("N"));

        public ClientMultiPieceTemplatePrinterTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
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
        private static string ReadRepo(params string[] parts) =>
            ReadPartialAware(RepoRoot(), parts);

        private static Client SampleClient() => new()
        {
            ID = 7,
            ClientCode = "C-07",
            OwnerName = "مالك تجريبي",
            AgentName = "وكيل تجريبي",
            PhoneNumber = "01000000000",
            IDCardNumber = "00000000000000",
            Address = "عنوان تجريبي",
            CityAndGovernorate = "مدينة تجريبية",
            Profession = "مهنة تجريبية",
            PieceNumber = "24",
            DistrictNumber = "35",
            NeighborhoodNumber = "6",
            Model = "ب",
            BasementCount = 1,
            GroundFloor = 1,
            RepeatedFloors = 3,
            RoofRooms = 1,
            HasWaterTank = true,
            HasMezzanineFloor = true,
            LandArea = 276m,
            LandLength = 23m,
            LandWidth = 12m,
            PieceCity = "مدينة القطعة",
            PieceGovernorate = "محافظة القطعة",
            LicenseCityId = 3,
            LicenseActivityId = 4,
            NorthBoundary = "شارع",
            SouthBoundary = "جار",
            EastBoundary = "جار",
            WestBoundary = "شارع",
            HandoverReportNumber = "123",
            HandoverReportDate = new DateTime(2026, 1, 1),
            EngineerId = 5,
            SoilConsultantEngineerId = 6,
            UrbanUsername = "user@example.invalid",
            UrbanPassword = "enc:v1:fake",
            UrbanMotherName = "أم تجريبية",
            UrbanEmail = "mail@example.invalid",
            UrbanLandCode = "LAND-1"
        };

        // ---------- (1) اسم العرض ----------

        [Fact]
        public void DisplayName_NamePieceDistrictNeighborhoodCode()
        {
            // حي = خانة «رقم الحي» DistrictNumber ومجاورة = خانة
            // «رقم المجاور» NeighborhoodNumber كما في شاشة الإدخال
            Assert.Equal(
                "مالك تجريبي — قطعة 24، حي 35، مجاورة 6 (C-07)",
                SampleClient().DisplayName);
            Assert.Equal(
                "قطعة 24، حي 35، مجاورة 6 (C-07)",
                SampleClient().PieceSummary);
        }

        [Fact]
        public void DisplayName_OmitsMissingParts()
        {
            Assert.Equal("كل العملاء",
                new Client { OwnerName = "كل العملاء" }.DisplayName);
            Assert.Equal("مالك — قطعة 9 (C-09)",
                new Client
                {
                    OwnerName = "مالك", PieceNumber = "9",
                    ClientCode = "C-09"
                }.DisplayName);
            Assert.Equal("مالك — (C-09)",
                new Client
                {
                    OwnerName = "مالك", ClientCode = "C-09"
                }.DisplayName);
            Assert.Equal(string.Empty,
                new Client { OwnerName = "مالك" }.PieceSummary);
        }

        // ---------- (1) نسخ البيانات الشخصية فقط ----------

        [Fact]
        public void CopyForNewPiece_PersonalOnly_PieceBlank()
        {
            var source = SampleClient();
            var copy = ClientPieceLogic.CopyPersonalDataForNewPiece(source);

            Assert.Equal(0, copy.ID);
            Assert.Equal(string.Empty, copy.ClientCode);
            Assert.NotEqual(source.SyncId, copy.SyncId);
            Assert.Equal(source.OwnerName, copy.OwnerName);
            Assert.Equal(source.AgentName, copy.AgentName);
            Assert.Equal(source.PhoneNumber, copy.PhoneNumber);
            Assert.Equal(source.IDCardNumber, copy.IDCardNumber);
            Assert.Equal(source.Address, copy.Address);
            Assert.Equal(source.CityAndGovernorate, copy.CityAndGovernorate);
            Assert.Equal(source.Profession, copy.Profession);
            Assert.Equal(source.UrbanUsername, copy.UrbanUsername);
            Assert.Equal(source.UrbanMotherName, copy.UrbanMotherName);
            Assert.Equal(source.UrbanEmail, copy.UrbanEmail);

            // كل بيانات القطعة والمبنى فارغة جاهزة للإدخال
            Assert.Null(copy.PieceNumber);
            Assert.Null(copy.DistrictNumber);
            Assert.Null(copy.NeighborhoodNumber);
            Assert.Null(copy.Model);
            Assert.Null(copy.BasementCount);
            Assert.Null(copy.RepeatedFloors);
            Assert.Null(copy.RoofRooms);
            Assert.False(copy.HasWaterTank);
            Assert.False(copy.HasMezzanineFloor);
            Assert.Null(copy.LandArea);
            Assert.Null(copy.LandLength);
            Assert.Null(copy.LandWidth);
            Assert.Null(copy.PieceCity);
            Assert.Null(copy.PieceGovernorate);
            Assert.Null(copy.LicenseCityId);
            Assert.Null(copy.LicenseActivityId);
            Assert.Null(copy.NorthBoundary);
            Assert.Null(copy.SouthBoundary);
            Assert.Null(copy.EastBoundary);
            Assert.Null(copy.WestBoundary);
            Assert.Null(copy.HandoverReportNumber);
            Assert.Null(copy.HandoverReportDate);
            Assert.Null(copy.EngineerId);
            Assert.Null(copy.SoilConsultantEngineerId);
            // السر وكود الأرض لا يُنسخان
            Assert.Null(copy.UrbanPassword);
            Assert.Null(copy.UrbanLandCode);
            Assert.Empty(copy.Transactions);
        }

        // ---------- (1) تصنيف التكرار ----------

        [Fact]
        public void ClassifyDuplicate_SameNameSamePiece()
        {
            var candidate = SampleClient();
            candidate.ID = 0;
            var other = SampleClient();
            Assert.Equal(ClientDuplicateKind.SamePiece,
                ClientPieceLogic.ClassifyDuplicate(
                    candidate, new[] { other }));
        }

        [Fact]
        public void ClassifyDuplicate_SameNameDifferentPiece_IsAdditional()
        {
            var candidate = SampleClient();
            candidate.ID = 0;
            candidate.PieceNumber = "25";
            Assert.Equal(ClientDuplicateKind.AdditionalPiece,
                ClientPieceLogic.ClassifyDuplicate(
                    candidate, new[] { SampleClient() }));
        }

        [Fact]
        public void ClassifyDuplicate_DifferentName_None_AndSelfIgnored()
        {
            var candidate = SampleClient();
            var other = SampleClient();
            other.ID = 8;
            other.OwnerName = "شخص آخر";
            Assert.Equal(ClientDuplicateKind.None,
                ClientPieceLogic.ClassifyDuplicate(
                    candidate, new[] { other }));
            // السجل نفسه لا يُعد تكرارًا لذاته عند التعديل
            Assert.Equal(ClientDuplicateKind.None,
                ClientPieceLogic.ClassifyDuplicate(
                    candidate, new[] { SampleClient() }));
        }

        [Fact]
        public void ClassifyDuplicate_NormalizesArabicWritingAndDigits()
        {
            var candidate = SampleClient();
            candidate.ID = 0;
            candidate.OwnerName = "أحمد  التجريبي";
            candidate.PieceNumber = "٢٤";
            var other = SampleClient();
            other.OwnerName = "احمد التجريبي";
            Assert.Equal(ClientDuplicateKind.SamePiece,
                ClientPieceLogic.ClassifyDuplicate(
                    candidate, new[] { other }));
        }

        [Fact]
        public void ClassifyForSave_UnchangedEdit_DoesNotWarnAgain()
        {
            var stored = SampleClient();
            var candidate = SampleClient();
            var sibling = SampleClient();
            sibling.ID = 9;
            sibling.PieceNumber = "99";
            // قطعة ثانية سبق تأكيدها: تعديل آخر لا يعيد التنبيه
            Assert.Equal(ClientDuplicateKind.None,
                ClientPieceLogic.ClassifyForSave(
                    candidate, stored, new[] { sibling }));
            // تغيير القطعة لتصبح كقطعة السجل الآخر يعيد التنبيه
            candidate.PieceNumber = "99";
            Assert.Equal(ClientDuplicateKind.SamePiece,
                ClientPieceLogic.ClassifyForSave(
                    candidate, stored, new[] { sibling }));
        }

        // ---------- (1) ربط الواجهات ----------

        [Fact]
        public void ClientDropdowns_UseDisplayName()
        {
            string[] xamls =
            {
                "AccountsContent.xaml",
                // قائمة عميل العقدين في قسمهما المشترك الواحد
                Path.Combine("Views", "ContractSections",
                    "ContractClientSection.xaml"),
                "PurchaseInvoicesContent.xaml",
                "SupplierPaymentsContent.xaml",
                "SupplierAccountStatementContent.xaml",
                Path.Combine("Views", "SiteManagement",
                    "CreateSiteProjectWindow.xaml"),
                Path.Combine("Views", "Workflow",
                    "CreateWorkflowWindow.xaml"),
                "AutoCADImportPage.xaml"
            };
            foreach (string xaml in xamls)
            {
                string text = ReadRepo(xaml);
                Assert.DoesNotContain(
                    "DisplayMemberPath=\"OwnerName\"", text);
                Assert.Contains("DisplayName", text);
            }

            // قوائم تُبنى في الكود: مهام وفلتر مشاريع الموقع
            Assert.Contains("ClientPieceLogic.DisplayName",
                ReadRepo("TodoPage.xaml.cs"));
            Assert.Contains("ClientPieceLogic.DisplayName",
                ReadRepo("Views", "SiteManagement",
                    "SiteManagementContent.xaml.cs"));
        }

        [Fact]
        public void ClientsPage_AddPieceButtonAndDuplicateWarningWired()
        {
            string xaml = ReadRepo("ClientsPageContent.xaml");
            string code = ReadRepo("ClientsPageContent.xaml.cs");
            Assert.Contains("إضافة قطعة لنفس العميل", xaml);
            Assert.Contains("AddPieceForClientButton_Click", xaml);
            Assert.Contains("CopyPersonalDataForNewPiece", code);
            Assert.Contains("ClassifyForSave", code);
            Assert.Contains("تكرار محتمل لنفس القطعة", code);
            Assert.Contains("اسم مكرر — قطعة مختلفة", code);
        }

        // ---------- (2) اختيار الطابعة وتذكّرها ----------

        [Fact]
        public void ChooseInitialPrinter_RememberedThenDefaultThenFirst()
        {
            var printers = new[] { "طابعة أولى", "طابعة ثانية", "طابعة ثالثة" };
            Assert.Equal("طابعة ثالثة",
                TemplatePrinterService.ChooseInitialPrinter(
                    printers, "طابعة ثالثة", "طابعة ثانية"));
            Assert.Equal("طابعة ثانية",
                TemplatePrinterService.ChooseInitialPrinter(
                    printers, "طابعة اختفت", "طابعة ثانية"));
            Assert.Equal("طابعة أولى",
                TemplatePrinterService.ChooseInitialPrinter(
                    printers, null, "افتراضية مفقودة"));
            Assert.Null(TemplatePrinterService.ChooseInitialPrinter(
                Array.Empty<string>(), "x", "y"));
        }

        [Fact]
        public void LastTemplatePrinter_RoundTripsAndOldFileDefaultsEmpty()
        {
            string canonical = Path.Combine(_dir, "appsettings.json");
            string legacy = Path.Combine(_dir, "settings.json");

            Assert.Equal(string.Empty,
                new AppSettings().LastTemplatePrinterName);

            File.WriteAllText(canonical, "{\"CompanyName\":\"مكتب قديم\"}");
            Assert.Equal(string.Empty,
                UnifiedSettingsStore.LoadFrom(canonical, legacy)
                    .LastTemplatePrinterName);

            var settings = UnifiedSettingsStore.LoadFrom(canonical, legacy);
            settings.LastTemplatePrinterName = "طابعة المكتب";
            UnifiedSettingsStore.SaveTo(settings, canonical);
            Assert.Equal("طابعة المكتب",
                UnifiedSettingsStore.LoadFrom(canonical, legacy)
                    .LastTemplatePrinterName);
        }

        [Fact]
        public void PrintStartInfo_ChosenPrinterUsesPrintTo_DefaultUsesPrint()
        {
            var chosen = ShellPrintService.BuildPrintStartInfo(
                @"C:\temp\قالب.docx", "Kyocera TASKalfa");
            Assert.Equal("printto", chosen.Verb);
            Assert.Equal("\"Kyocera TASKalfa\"", chosen.Arguments);
            Assert.True(chosen.UseShellExecute);

            var fallback = ShellPrintService.BuildPrintStartInfo(
                @"C:\temp\قالب.docx", null);
            Assert.Equal("print", fallback.Verb);
            Assert.Equal(string.Empty, fallback.Arguments);
        }

        [Fact]
        public void FilesScreenAndPreview_PrinterComboWired()
        {
            string filesXaml = ReadRepo("ExcelFilesPageContent.xaml");
            string filesCode = ReadRepo("ExcelFilesPage.xaml.cs");
            Assert.Contains("x:Name=\"PrinterComboBox\"", filesXaml);
            Assert.Contains("TemplatePrinterService.ListPrinters", filesCode);
            Assert.Contains("printerName: printerName", filesCode);
            Assert.Contains("SelectedPrinterName);", filesCode);

            string previewXaml = ReadRepo("PreviewWindow.xaml");
            string previewCode = ReadRepo("PreviewWindow.xaml.cs");
            Assert.Contains("x:Name=\"PrinterComboBox\"", previewXaml);
            Assert.Contains("RememberPrinterName", previewCode);
            Assert.Contains("printerName);", previewCode);
        }

        // ---------- (2) معاينة Office ----------

        [Fact]
        public void OfficePreview_ProgIdsAndXpsFormats()
        {
            Assert.Equal("Word.Application",
                OfficePreviewService.ProgIdFor("قالب.docx"));
            Assert.Equal("Excel.Application",
                OfficePreviewService.ProgIdFor("قالب.xlsx"));
            Assert.Null(OfficePreviewService.ProgIdFor("قالب.pdf"));
            Assert.Equal(18, OfficePreviewService.WordExportFormatXps);
            Assert.Equal(1, OfficePreviewService.ExcelFixedFormatXps);
            Assert.Equal(3,
                OfficePreviewService.AutomationSecurityForceDisable);
        }

        [Fact]
        public void OfficePreview_MissingFile_FailsSoftlyInArabic()
        {
            bool ok = OfficePreviewService.TryExportToXps(
                Path.Combine(_dir, "غير-موجود.docx"),
                out string? xpsPath, out string? error);
            Assert.False(ok);
            Assert.Null(xpsPath);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void PreviewWindow_OfficeXpsWithFallbackWired()
        {
            string xaml = ReadRepo("PreviewWindow.xaml");
            string code = ReadRepo("PreviewWindow.xaml.cs");
            Assert.Contains("OfficePreviewViewer", xaml);
            Assert.Contains("DocumentViewer", xaml);
            Assert.Contains("OfficePreviewService.TryExportToXps", code);
            Assert.Contains("LoadFallbackPreview", code);
            Assert.Contains("تحديث المعاينة", xaml);
        }
    }
}
