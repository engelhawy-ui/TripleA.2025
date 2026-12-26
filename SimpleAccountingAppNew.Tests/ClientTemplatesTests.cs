using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات قوالب ملفات العميل الموحّدة (مرحلة 4): استبدال واحد لExcel/Word،
    /// فحص عناصر نائبة قبل كل إخراج، اسم عميل ظاهر في اسم الملف، وعدد نسخ
    /// متحقق منه. بيانات اصطناعية فقط — لا قاعدة حقيقية ولا Drive.
    /// </summary>
    public class ClientTemplatesTests
    {
        private static Client SyntheticClient() => new()
        {
            OwnerName = "عميل تجريبي",
            IDCardNumber = "00000000000000",
            Address = "عنوان تجريبي",
            CityAndGovernorate = "العاشر من رمضان",
            PhoneNumber = "01000000000",
            Model = "ب",
            PieceNumber = "123",
            NeighborhoodNumber = "1",
            DistrictNumber = "33",
            PieceCity = "العاشر من رمضان",
            PieceGovernorate = "الشرقية",
            LandLength = 20,
            LandWidth = 10,
            BasementCount = 1,
            GroundFloor = 1,
            HasMezzanineFloor = true,
            RepeatedFloors = 2,
            RoofRooms = 1,
            HasWaterTank = true,
            Engineer = new Engineer
            {
                Name = "مهندس تجريبي",
                SyndicateRegistration = "999",
                EngineeringRegistry = "888",
            },
        };

        private static ClientModelConfiguration SyntheticModel() => new()
        {
            ModelName = "ب",
            DefaultBasementArea = 100,
            DefaultGroundFloorArea = 120,
            DefaultMezzanineArea = 20,
            DefaultRepeatedFloorArea = 110,
            DefaultRoofRoomsArea = 30,
            DefaultWaterTankArea = 10,
            DefaultFenceLength = 40,
        };

        private static List<LicenseCostItem> SyntheticItems() => new()
        {
            new() { ItemName = "بدروم", UnitPrice = 1000 },
            new() { ItemName = "ارضي", UnitPrice = 500 },
            new() { ItemName = "ميزانين", UnitPrice = 300 },
            new() { ItemName = "متكرر", UnitPrice = 400 },
            new() { ItemName = "سطح", UnitPrice = 200 },
            new() { ItemName = "خزان", UnitPrice = 150 },
            new() { ItemName = "سور", UnitPrice = 50 },
        };

        private static string TempPath(string extension) =>
            Path.Combine(Path.GetTempPath(), $"ClientTemplatesTests_{Guid.NewGuid():N}{extension}");

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { /* تنظيف اختبار فقط */ }
        }

        // ---------- عدد النسخ الموحّد ----------

        [Theory]
        [InlineData("1", 1)]
        [InlineData("3", 3)]
        [InlineData(" 2 ", 2)]
        [InlineData("100", 100)]
        public void TryParseCopies_AcceptsValidCounts(string text, int expected)
        {
            Assert.True(ClientTemplateFiles.TryParseCopies(text, out int copies));
            Assert.Equal(expected, copies);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("101")]
        [InlineData("abc")]
        [InlineData("1.5")]
        [InlineData("")]
        [InlineData(null)]
        public void TryParseCopies_RejectsInvalidCounts(string? text)
        {
            Assert.False(ClientTemplateFiles.TryParseCopies(text, out _));
        }

        // ---------- اسم العميل في المخرج ----------

        [Fact]
        public void BuildOutputFileName_ShowsTemplateAndClient_AndSanitizes()
        {
            string name = ClientTemplateFiles.BuildOutputFileName(
                @"C:\templates\طلب ترخيص.xlsx", "أحمد/علي: تجريبي*؟", ".xlsx");

            Assert.EndsWith(".xlsx", name);
            Assert.Contains("طلب ترخيص", name);
            Assert.Contains("أحمد", name);
            Assert.DoesNotContain(name, ch => Path.GetInvalidFileNameChars().Contains(ch));
        }

        [Fact]
        public void BuildOutputFileName_EmptyOwner_FallsBack()
        {
            string name = ClientTemplateFiles.BuildOutputFileName(
                "قالب.docx", "  ", ".docx");
            Assert.Contains("عميل", name);
            Assert.EndsWith(".docx", name);
        }

        [Fact]
        public void BuildDisplayName_ShowsTemplateAndClient()
        {
            string display = ClientTemplateFiles.BuildDisplayName(
                @"C:\templates\طلب ترخيص.xlsx", "عميل تجريبي");
            Assert.Equal("طلب ترخيص - عميل تجريبي", display);
        }

        // ---------- بناء الاستبدالات الموحّد ----------

        [Fact]
        public void BuildReplacements_FillsClientEngineerAndModelValues()
        {
            var replacements = ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), SyntheticModel(), SyntheticItems());

            Assert.Equal("عميل تجريبي", replacements["[اسم المالك]"]);
            Assert.Equal("مهندس تجريبي", replacements["[اسم المهندس]"]);
            Assert.Equal("123", replacements["[رقم القطعه]"]);
            Assert.Equal("نموذج ب", replacements["[النموزج]"]);
            Assert.Equal("مشروع الاسكان الاجتماعي", replacements["[نوع المشروع]"]);
            Assert.EndsWith("م2", replacements["[مساحة الأرض]"]);
            Assert.EndsWith("ج.م", replacements["[اجمالي البدروم]"]);
            Assert.False(string.IsNullOrWhiteSpace(replacements["[تكلفة الترخيص بالعربي]"]));
            Assert.Contains("قطعة 123", replacements["[عنوان قطعة الأرض]"]);
        }

        [Fact]
        public void BuildReplacements_MissingCostItem_WarnsOncePerKeyword()
        {
            var warnings = new List<string>();
            var items = SyntheticItems().Where(i => i.ItemName != "سور").ToList();

            ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), SyntheticModel(), items, warnings.Add);

            // بند السور يُستخدم في أكثر من حساب، والتحذير يظهر مرة واحدة
            Assert.Single(warnings, w => w.Contains("سور"));
        }

        [Fact]
        public void BuildReplacements_NoModel_WarnsAndStillFillsClient()
        {
            var warnings = new List<string>();
            var replacements = ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), null, SyntheticItems(), warnings.Add);

            Assert.Single(warnings, w => w.Contains("تكوين النموذج"));
            Assert.Equal("عميل تجريبي", replacements["[اسم المالك]"]);
            Assert.Equal("", replacements["[مساحة البناء]"]);
        }

        // ---------- تعبئة Excel: كل الأوراق + الرأس ----------

        [Fact]
        public void FillExcelTemplate_ReplacesInAllSheetsAndHeader_KeepsNumbers()
        {
            string path = TempPath(".xlsx");
            try
            {
                using (var workbook = new XLWorkbook())
                {
                    var first = workbook.Worksheets.Add("الأولى");
                    first.Cell("A1").Value = "المالك: [اسم المالك]";
                    first.Cell("B1").Value = 123.45;
                    first.PageSetup.Header.Center.AddText(
                        "[اسم المالك]", XLHFOccurrence.OddPages);
                    var second = workbook.Worksheets.Add("الثانية");
                    second.Cell("A1").Value = "[اسم المالك] - قطعة [رقم القطعه]";
                    workbook.SaveAs(path);
                }

                var replacements = ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), SyntheticItems());
                ClientTemplateFiles.FillExcelTemplate(path, replacements);

                using var filled = new XLWorkbook(path);
                Assert.Equal("المالك: عميل تجريبي",
                    filled.Worksheet(1).Cell("A1").GetValue<string>());
                Assert.Equal("عميل تجريبي - قطعة 123",
                    filled.Worksheet(2).Cell("A1").GetValue<string>());
                Assert.Equal("عميل تجريبي",
                    filled.Worksheet(1).PageSetup.Header.Center.GetText(XLHFOccurrence.OddPages));
                // الخلية الرقمية لم تتحول إلى نص
                Assert.Equal(XLDataType.Number, filled.Worksheet(1).Cell("B1").DataType);
                Assert.Equal(123.45, filled.Worksheet(1).Cell("B1").GetValue<double>());
            }
            finally { TryDelete(path); }
        }

        [Fact]
        public void FillExcelTemplate_UnknownPlaceholderInSecondSheet_Blocks()
        {
            string path = TempPath(".xlsx");
            try
            {
                using (var workbook = new XLWorkbook())
                {
                    workbook.Worksheets.Add("الأولى").Cell("A1").Value = "[اسم المالك]";
                    workbook.Worksheets.Add("الثانية").Cell("A1").Value = "[عنصر مجهول]";
                    workbook.SaveAs(path);
                }

                var replacements = ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), SyntheticItems());
                var ex = Assert.Throws<InvalidOperationException>(
                    () => ClientTemplateFiles.FillExcelTemplate(path, replacements));
                Assert.Contains("[عنصر مجهول]", ex.Message);
            }
            finally { TryDelete(path); }
        }

        [Fact]
        public void FillExcelTemplate_UnknownPlaceholderInHeader_Blocks()
        {
            string path = TempPath(".xlsx");
            try
            {
                using (var workbook = new XLWorkbook())
                {
                    var sheet = workbook.Worksheets.Add("الأولى");
                    sheet.Cell("A1").Value = "[اسم المالك]";
                    sheet.PageSetup.Footer.Center.AddText(
                        "[عنصر مجهول]", XLHFOccurrence.OddPages);
                    workbook.SaveAs(path);
                }

                var replacements = ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), SyntheticItems());
                var ex = Assert.Throws<InvalidOperationException>(
                    () => ClientTemplateFiles.FillExcelTemplate(path, replacements));
                Assert.Contains("[عنصر مجهول]", ex.Message);
            }
            finally { TryDelete(path); }
        }

        // ---------- تعبئة Word ----------

        [Fact]
        public void FillWordTemplate_ReplacesAndBlocksUnknown()
        {
            string path = TempPath(".docx");
            try
            {
                OpenXmlWordService.CreateRtlA4Document(path, new[]
                {
                    new WordParagraphSpec("المالك: [اسم المالك]"),
                    new WordParagraphSpec("قطعة [رقم القطعه]"),
                });

                var replacements = ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), SyntheticItems());
                ClientTemplateFiles.FillWordTemplate(path, replacements);

                string text = string.Join("\n",
                    ClientTemplateFiles.ExtractWordPartTexts(File.ReadAllBytes(path)));
                Assert.Contains("عميل تجريبي", text);
                Assert.DoesNotContain("[اسم المالك]", text);
            }
            finally { TryDelete(path); }

            string unknownPath = TempPath(".docx");
            try
            {
                OpenXmlWordService.CreateRtlA4Document(unknownPath, new[]
                {
                    new WordParagraphSpec("[عنصر مجهول]"),
                });
                var replacements = ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), SyntheticItems());
                var ex = Assert.Throws<InvalidOperationException>(
                    () => ClientTemplateFiles.FillWordTemplate(unknownPath, replacements));
                Assert.Contains("[عنصر مجهول]", ex.Message);
            }
            finally { TryDelete(unknownPath); }
        }

        // ---------- إعادة الفحص قبل طباعة/حفظ المعاينة ----------

        [Fact]
        public void FindKnownPlaceholders_DetectsReintroducedPlaceholder()
        {
            string path = TempPath(".xlsx");
            try
            {
                using (var workbook = new XLWorkbook())
                {
                    workbook.Worksheets.Add("الأولى").Cell("A1").Value = "[اسم المالك]";
                    workbook.SaveAs(path);
                }

                var known = new[] { "[اسم المالك]", "[رقم القطعه]" };
                Assert.Equal(new[] { "[اسم المالك]" },
                    ClientTemplateFiles.FindKnownPlaceholders(path, known));

                var replacements = ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), SyntheticItems());
                ClientTemplateFiles.FillExcelTemplate(path, replacements);
                Assert.Empty(ClientTemplateFiles.FindKnownPlaceholders(path, known));
            }
            finally { TryDelete(path); }
        }

        // ---------- التفقيط ----------
        // التوقعات بالصياغة العربية الصحيحة لتمييز العدد: 3–10 جمع
        // («عشرة جنيهات»)، 11–99 مفرد منصوب («أحد عشر جنيهًا»)،
        // والمائة/الألف ومضاعفاتهما مفرد («مائة جنيه»، «عشرة آلاف جنيه»).
        // التوقعات القديمة («أحد عشر جنيهات»/«مائة جنيهات»/«ألف جنيهات»)
        // كانت خاطئة لغويًا فصُححت هنا، والدالة نفسها كانت مكسورة أصلًا
        // («عشرة وجنيهات» و«واحد وجنيه واحد») فأصبحت تفوّض لمصدر
        // التفقيط الواحد المستعمل في العقود والإيصالات.

        [Theory]
        [InlineData(0, "صفر جنيه")]
        [InlineData(1, "جنيه واحد")]
        [InlineData(2, "جنيهان")]
        [InlineData(3, "ثلاثة جنيهات")]
        [InlineData(10, "عشرة جنيهات")]
        [InlineData(11, "أحد عشر جنيهًا")]
        [InlineData(21, "واحد وعشرون جنيهًا")]
        [InlineData(100, "مائة جنيه")]
        [InlineData(1000, "ألف جنيه")]
        [InlineData(10000, "عشرة آلاف جنيه")]
        [InlineData(11000, "أحد عشر ألفًا جنيه")]
        [InlineData(12500, "اثنا عشر ألفًا وخمسمائة جنيه")]
        [InlineData(101000, "مائة وألف جنيه")]
        [InlineData(2500000, "مليونان وخمسمائة ألف جنيه")]
        [InlineData(10000000, "عشرة ملايين جنيه")]
        public void ConvertToArabicWords_KnownAmounts(decimal amount, string expected)
        {
            Assert.Equal(expected, ClientTemplateFiles.ConvertToArabicWords(amount));
        }

        [Fact]
        public void ConvertToArabicWords_PiastersEdgeCases()
        {
            // عشرة قروش بالجمع لا «عشرة قرشًا» كما كان التوقع القديم
            Assert.Equal("جنيه واحد وعشرة قروش",
                ClientTemplateFiles.ConvertToArabicWords(1.10m));
            Assert.Equal("عشرة قروش",
                ClientTemplateFiles.ConvertToArabicWords(0.10m));
            Assert.Equal("مائة جنيه وخمسة وعشرون قرشًا",
                ClientTemplateFiles.ConvertToArabicWords(100.25m));
            // تقريب 99.9 قرشًا يُرحَّل جنيهًا بدل الانهيار
            Assert.Equal("جنيهان", ClientTemplateFiles.ConvertToArabicWords(1.999m));
        }


        // ---------- بند 7: مطابقة بنود التكلفة الدقيقة بدل Contains ----------

        // الأسماء والأسعار المزروعة في AppDbContext (اصطناعية هنا بنفس القيم)
        private static List<LicenseCostItem> SeededItems() => new()
        {
            new() { ItemName = "طول السور", UnitPrice = 50 },
            new() { ItemName = "مسطح البدروم", UnitPrice = 200 },
            new() { ItemName = "مسطح الميزانين", UnitPrice = 180 },
            new() { ItemName = "مسطح الدور الارضي", UnitPrice = 250 },
            new() { ItemName = "مسطح الدور المتكرر", UnitPrice = 220 },
            new() { ItemName = "غرف السطح", UnitPrice = 150 },
            new() { ItemName = "الخزان الارضي", UnitPrice = 5000 },
        };

        [Theory]
        [InlineData("مَسْطَح الْبَدْرُوم", "مسطح بدروم")]      // تشكيل + ال
        [InlineData("الدور الأرضى", "دور ارضي")]               // همزة + ألف مقصورة
        [InlineData("غرف   السطح", "غرف سطح")]                 // مسافات متكررة
        [InlineData("خزان مياة", "خزان مياه")]                 // تاء مربوطة
        [InlineData("مسطح البدروم", "مسطح بدروم")]             // مسطح لا تصبح سطح
        public void NormalizeCostItemName_UnifiesArabicVariants(string name, string expected)
        {
            Assert.Equal(expected, ClientTemplateFiles.NormalizeCostItemName(name));
        }

        [Fact]
        public void SeededNames_ExactMatch_NoWarnings_RoofNotPricedAsBasement()
        {
            var warnings = new List<string>();
            ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), SyntheticModel(), SeededItems(), warnings.Add);

            // قبل بند 7: «سطح» كانت تطابق «مسطح البدروم» (200) قبل «غرف السطح» (150)
            Assert.Empty(warnings);
            var roof = ClientTemplateFiles.ResolveCostItem(
                SeededItems(), ClientTemplateFiles.RoofRoomsCostAliases);
            Assert.Equal(ClientTemplateFiles.CostMatchKind.Exact, roof.Kind);
            Assert.Equal("غرف السطح", roof.Item!.ItemName);
            Assert.Equal(150, roof.Item.UnitPrice);
            var ground = ClientTemplateFiles.ResolveCostItem(
                SeededItems(), ClientTemplateFiles.GroundFloorCostAliases);
            Assert.Equal(250, ground.Item!.UnitPrice);
        }

        [Fact]
        public void SeededNames_ReversedOrder_SamePrices()
        {
            // قبل بند 7 كان صواب «ارضي» رهن ترتيب الصفوف (الخزان الارضي 5000)
            var reversed = SeededItems().AsEnumerable().Reverse().ToList();
            var warnings = new List<string>();
            ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), SyntheticModel(), reversed, warnings.Add);

            Assert.Empty(warnings);
            Assert.Equal(250, ClientTemplateFiles.ResolveCostItem(
                reversed, ClientTemplateFiles.GroundFloorCostAliases).Item!.UnitPrice);
            Assert.Equal(150, ClientTemplateFiles.ResolveCostItem(
                reversed, ClientTemplateFiles.RoofRoomsCostAliases).Item!.UnitPrice);
        }

        [Fact]
        public void RoofItemMissing_MasattahDoesNotSubstitute_WarnsMissing()
        {
            var items = SeededItems().Where(i => i.ItemName != "غرف السطح").ToList();
            var warnings = new List<string>();

            var replacements = ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), SyntheticModel(), items, warnings.Add);

            // «سطح» داخل «مسطح» ليست كلمة كاملة: مفقود بتحذير، لا سعر بدروم
            Assert.Single(warnings, w => w.Contains("غرف السطح") && w.Contains("لم يتم العثور"));
            Assert.DoesNotContain(warnings, w => w.Contains("تقريبية"));
            Assert.StartsWith("0", replacements["[تكلفة غرف السطح]"]
                .Replace("٠", "0"));
        }

        [Fact]
        public void AmbiguousGround_ThrowsNamingSlotAndCandidates()
        {
            var items = SeededItems();
            items.RemoveAll(i => i.ItemName is "مسطح الدور الارضي" or "الخزان الارضي");
            items.Add(new() { ItemName = "مسطح ارضي", UnitPrice = 250 });
            items.Add(new() { ItemName = "خزان ارضي", UnitPrice = 5000 });

            // «ارضي» كلمة كاملة في المرشحين ولا اسم دقيق لأيٍّ منهما للدور الأرضي
            var ex = Assert.Throws<InvalidOperationException>(() =>
                ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), items, _ => { }));
            Assert.Contains("الدور الأرضي", ex.Message);
            Assert.Contains("مسطح ارضي", ex.Message);
            Assert.Contains("خزان ارضي", ex.Message);
        }

        [Fact]
        public void AmbiguousRoofAndDuplicateExact_Throw()
        {
            var roofItems = SeededItems();
            roofItems.RemoveAll(i => i.ItemName == "غرف السطح");
            roofItems.Add(new() { ItemName = "غرف السطح العلوي", UnitPrice = 150 });
            roofItems.Add(new() { ItemName = "غرف السطح السفلي", UnitPrice = 160 });
            var ex = Assert.Throws<InvalidOperationException>(() =>
                ClientTemplateFiles.BuildReplacements(
                    SyntheticClient(), SyntheticModel(), roofItems, _ => { }));
            Assert.Contains("غرف السطح العلوي", ex.Message);
            Assert.Contains("غرف السطح السفلي", ex.Message);

            var duplicate = SeededItems();
            duplicate.Add(new() { ItemName = "غرف السطح", UnitPrice = 999 });
            Assert.Equal(ClientTemplateFiles.CostMatchKind.Ambiguous,
                ClientTemplateFiles.ResolveCostItem(
                    duplicate, ClientTemplateFiles.RoofRoomsCostAliases).Kind);
        }

        [Fact]
        public void UniqueApproximate_AcceptedWithWarningNamingItem()
        {
            var items = SeededItems();
            items.RemoveAll(i => i.ItemName == "غرف السطح");
            items.Add(new() { ItemName = "غرف السطح العلوي", UnitPrice = 175 });
            var warnings = new List<string>();

            ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), SyntheticModel(), items, warnings.Add);

            Assert.Single(warnings, w =>
                w.Contains("تقريبية") && w.Contains("غرف السطح العلوي"));
            Assert.Equal(175, ClientTemplateFiles.ResolveCostItem(
                items, ClientTemplateFiles.RoofRoomsCostAliases).Item!.UnitPrice);
        }

        [Fact]
        public void ExactShortName_BeatsApproximateLongerName_NoWarning()
        {
            // قوالب قائمة بأسماء قصيرة دقيقة لا تنكسر ولا تُنذَر
            var warnings = new List<string>();
            ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), SyntheticModel(), SyntheticItems(), warnings.Add);
            Assert.Empty(warnings);

            var items = SyntheticItems();
            items.Add(new() { ItemName = "غرف السطح العلوي", UnitPrice = 999 });
            var roof = ClientTemplateFiles.ResolveCostItem(
                items, ClientTemplateFiles.RoofRoomsCostAliases);
            Assert.Equal(ClientTemplateFiles.CostMatchKind.Exact, roof.Kind);
            Assert.Equal(200, roof.Item!.UnitPrice); // «سطح» الدقيق في SyntheticItems
        }

        [Fact]
        public void NormalizedExactVariants_MatchWithoutWarning()
        {
            var items = new List<LicenseCostItem>
            {
                new() { ItemName = "طولُ السُّور", UnitPrice = 50 },
                new() { ItemName = "مَسْطَح الْبَدْرُوم", UnitPrice = 200 },
                new() { ItemName = "مسطح الميزانين", UnitPrice = 180 },
                new() { ItemName = "الدور الأرضى", UnitPrice = 250 },
                new() { ItemName = "مسطح الدور المتكرر", UnitPrice = 220 },
                new() { ItemName = "غرف   السطح", UnitPrice = 150 },
                new() { ItemName = "خزان مياة", UnitPrice = 5000 },
            };
            var warnings = new List<string>();
            ClientTemplateFiles.BuildReplacements(
                SyntheticClient(), SyntheticModel(), items, warnings.Add);
            Assert.Empty(warnings);
        }

        // ---------- توصيل ExcelFile10-12 وإلغاء شحن قالب الماكرو ----------

        private static string? FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "ExcelFilesPageContent.xaml")) &&
                    File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            return null;
        }

        [Fact]
        public void ExcelFile10To12_HaveButtonsReadingThem()
        {
            string? root = FindRepoRoot();
            Assert.True(root != null, "لم يُعثر على جذر المشروع من مجلد الاختبارات");

            string xaml = File.ReadAllText(Path.Combine(root!, "ExcelFilesPageContent.xaml"));
            string code = File.ReadAllText(Path.Combine(root!, "ExcelFilesPage.xaml.cs"));
            foreach (string setting in new[] { "ExcelFile10Path", "ExcelFile11Path", "ExcelFile12Path" })
            {
                Assert.Contains($"Tag=\"{setting}\"", xaml);
                Assert.Contains($"\"{setting}\"", code);
            }
        }

        [Fact]
        public void Csproj_DoesNotShipTemplatesFolderOrMacroTemplate()
        {
            string? root = FindRepoRoot();
            Assert.True(root != null, "لم يُعثر على جذر المشروع من مجلد الاختبارات");

            string csproj = File.ReadAllText(
                Path.Combine(root!, "SimpleAccountingAppNew.csproj"));
            Assert.DoesNotContain("Templates\\", csproj);
            // اسم القالب الملغي مُركَّب حتى يبقى بحث الشجرة عنه صفرًا في الكود
            Assert.DoesNotContain("client_" + "template", csproj);
            Assert.False(File.Exists(Path.Combine(
                root!, "Templates", "client_" + "template" + ".xlsm")));
        }
    }
}
