using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات العقود/القوالب: حارس حفظ/دفعة مزدوج (+Enter)، حذف
    /// نظيف لعقد إشراف نسبة بلا حركة ومنع حذف ترخيص بدفعات
    /// مرتبطة، تحقق بنود أتعاب قبل الحفظ بمعاملة واحدة، مسح
    /// خانات مهندس/إلغاء اختيار/نص افتراضي/تبديل نوع أتعاب/مدة
    /// فارغة، بنود أتعاب نشطة في العقد المطبوع، وكشف عناصر
    /// قوالب في صيغ/تعليقات/أشكال Excel ومخططات Word مع تحذير
    /// قيم فارغة وحماية حفظ المعاينة وتركيز نص ثابت ورسالة 52.
    /// بيانات اصطناعية فقط — لا قاعدة حقيقية ولا قوالب أصلية.
    /// </summary>
    [Collection("PermissionService")]
    public class ContractTemplateFixesTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-contract-fixes-" + Guid.NewGuid().ToString("N"));

        public ContractTemplateFixesTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name = "synthetic.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.EnsureCreated();
            return context;
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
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
        private static string Read(params string[] parts) =>
            ReadPartialAware(RepoRoot(), parts);

        private static string Slice(string source, string start, string end)
        {
            int from = source.IndexOf(start, StringComparison.Ordinal);
            Assert.True(from >= 0, $"لم يُعثر على: {start}");
            int to = source.IndexOf(end, from, StringComparison.Ordinal);
            Assert.True(to > from, $"لم يُعثر على نهاية المقطع: {end}");
            return source.Substring(from, to - from);
        }

        private static void AssertBefore(string source, string first, string second)
        {
            int a = source.IndexOf(first, StringComparison.Ordinal);
            int b = source.IndexOf(second, StringComparison.Ordinal);
            Assert.True(a >= 0, $"لم يُعثر على: {first}");
            Assert.True(b >= 0, $"لم يُعثر على: {second}");
            Assert.True(a < b, $"يجب أن يسبق «{first}» كلًّا من «{second}»");
        }

        // ===== 1: حارس حفظ/تسجيل دفعة مزدوج + Enter (فحص مصدري) =====

        [Theory]
        [InlineData("LicenseContractForm.xaml.cs")]
        [InlineData("SupervisionContractForm.xaml.cs")]
        public void ContractForms_SaveGuardCoversButtonEnterAndShortcut(string file)
        {
            string source = Read(file);
            // Enter وCtrl+S يمران بمسار زر الحفظ نفسه
            // (موحّد في قاعدة العقدين المشتركة)
            string shared = Read("Views", "ContractFormShared.cs");
            Assert.Contains("public bool EnterSavesForm => true;", shared);
            Assert.Contains("TrySaveShortcut()", shared);
            Assert.Contains("SaveButton_Click(this", shared);
            string wrapper = Slice(source,
                "protected override async System.Threading.Tasks.Task<bool> SaveContractAsync()",
                "private async System.Threading.Tasks.Task<bool> SaveContractCoreAsync()");
            Assert.Contains("if (_isSaving) return false;", wrapper);
            AssertBefore(wrapper, "_isSaving = true;",
                "return await SaveContractCoreAsync();");
            Assert.Contains("SaveContractButton.IsEnabled = false;", wrapper);
            AssertBefore(wrapper, "finally", "_isSaving = false;");
            Assert.Contains("SaveContractButton.IsEnabled = true;", wrapper);
        }

        [Fact]
        public void LicenseForm_RegisterDownPaymentSharesSaveGuard()
        {
            string source = Read("LicenseContractForm.xaml.cs");
            string handler = Slice(source,
                "private async void RegisterDownPaymentButton_Click",
                "private void LoadDefaultObligationsButton_Click");
            AssertBefore(handler, "if (_isSaving) return;",
                "await CreateDownPaymentEntryAsync");
            Assert.Contains("RegisterDownPaymentButton.IsEnabled = false;", handler);
            AssertBefore(handler, "finally", "_isSaving = false;");
        }

        // ===== 2+3: حذف العقود (قاعدة SQLite حقيقية بمفاتيح أجنبية) =====

        private (ProfessionalSupervisionContract Supervision,
            ProfessionalLicenseContract License, Client Client)
            SeedContracts(AppDbContext context)
        {
            var client = new Client { ClientCode = "C-FIX", OwnerName = "عميل تجريبي" };
            var engineer = new Engineer { Name = "مهندس تجريبي" };
            context.AddRange(client, engineer);
            context.SaveChanges();

            var supervision = new ProfessionalSupervisionContract
            {
                ContractNumber = "SUP-T-FIX",
                ClientId = client.ID,
                EngineerId = engineer.Id,
                FeesType = "نسبة مئوية",
                ContractKind = SupervisionContractKind.Percentage,
                FeesPercentage = 5m,
                FeeBasisDescription = "إجمالي المصروفات",
            };
            var license = new ProfessionalLicenseContract
            {
                ContractNumber = "LIC-T-FIX",
                ClientId = client.ID,
                EngineerId = engineer.Id,
                TotalFees = 8000m,
            };
            context.AddRange(supervision, license);
            context.SaveChanges();
            return (supervision, license, client);
        }

        [Fact]
        public async Task DeleteSupervision_PercentageNoMovement_CleanDeleteTermsItemsContract()
        {
            using var context = NewContext();
            var (supervision, _, _) = SeedContracts(context);
            var finishing = new SupervisionFeeItem
            {
                SupervisionContractId = supervision.ID,
                Name = "تشطيب",
                Kind = SupervisionFeeItemKind.Finishing,
                Percentage = 5m,
                IsActive = true,
                SortOrder = 1,
            };
            var furnishing = new SupervisionFeeItem
            {
                SupervisionContractId = supervision.ID,
                Name = "فرش ومشتريات",
                Kind = SupervisionFeeItemKind.Furnishing,
                Percentage = 3m,
                IsActive = true,
                SortOrder = 2,
            };
            context.AddRange(finishing, furnishing);
            context.SaveChanges();
            context.SupervisionFeeTermsHistory.AddRange(
                new SupervisionFeeTermsHistory
                {
                    SupervisionContractId = supervision.ID,
                    FeesType = "نسبة مئوية",
                    ContractKind = SupervisionContractKind.Percentage,
                    FeesPercentage = 5m,
                },
                new SupervisionFeeTermsHistory
                {
                    SupervisionContractId = supervision.ID,
                    FeeItemId = finishing.Id,
                    FeesType = "نسبة مئوية",
                    ContractKind = SupervisionContractKind.Percentage,
                    FeesPercentage = 5m,
                });
            context.SaveChanges();

            var result = await ContractDeletionService
                .DeleteSupervisionContractAsync(context, supervision.ID);

            Assert.True(result.Deleted, result.BlockedMessage);
            Assert.Empty(context.ProfessionalSupervisionContracts);
            Assert.Empty(context.SupervisionFeeItems);
            Assert.Empty(context.SupervisionFeeTermsHistory);
        }

        [Fact]
        public async Task DeleteSupervision_WithAccrual_BlockedArabic()
        {
            using var context = NewContext();
            var (supervision, _, _) = SeedContracts(context);
            context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
            {
                SupervisionContractId = supervision.ID,
                SourceType = SupervisionAccrualSource.ManualAdjustment,
                Amount = 100m,
            });
            context.SaveChanges();

            var result = await ContractDeletionService
                .DeleteSupervisionContractAsync(context, supervision.ID);

            Assert.False(result.Deleted);
            Assert.Contains("سجل أتعاب", result.BlockedMessage);
            Assert.Single(context.ProfessionalSupervisionContracts);
        }

        [Fact]
        public async Task DeleteLicense_WithLinkedPayment_BlockedArabic()
        {
            using var context = NewContext();
            var (_, license, client) = SeedContracts(context);
            context.Transactions.Add(new Transaction
            {
                ClientId = client.ID,
                ProfessionalLicenseContractId = license.ID,
                Item = "دفعة أتعاب ترخيص",
                Amount = 2000m,
                Type = TransactionType.Income,
                PaymentCode = "كاش",
                PaymentStatus = "Paid",
            });
            context.SaveChanges();

            var result = await ContractDeletionService
                .DeleteLicenseContractAsync(context, license.ID);

            Assert.False(result.Deleted);
            Assert.Contains("دفعة مرتبطة", result.BlockedMessage);
            Assert.Single(context.ProfessionalLicenseContracts);
            Assert.Single(context.Transactions);
        }

        [Fact]
        public async Task DeleteLicense_DownPaymentOnly_BlockedWithZeroingGuidance()
        {
            using var context = NewContext();
            var (_, license, client) = SeedContracts(context);
            var tx = new Transaction
            {
                ClientId = client.ID,
                ProfessionalLicenseContractId = license.ID,
                Item = "دفعة أولى",
                Amount = 1000m,
                Type = TransactionType.Income,
                PaymentCode = "كاش",
                PaymentStatus = "Paid",
            };
            context.Transactions.Add(tx);
            context.SaveChanges();
            license.DownPaymentTransactionId = tx.ID;
            context.SaveChanges();

            var result = await ContractDeletionService
                .DeleteLicenseContractAsync(context, license.ID);

            Assert.False(result.Deleted);
            Assert.Contains("صفِّر قيمة الدفعة المقدمة", result.BlockedMessage);
        }

        [Fact]
        public async Task DeleteLicense_NoPayments_Deletes()
        {
            using var context = NewContext();
            var (_, license, _) = SeedContracts(context);

            var result = await ContractDeletionService
                .DeleteLicenseContractAsync(context, license.ID);

            Assert.True(result.Deleted, result.BlockedMessage);
            Assert.Empty(context.ProfessionalLicenseContracts);
        }

        // ===== 4: تحقق بنود الأتعاب قبل الحفظ + معاملة واحدة =====

        private static SupervisionFeeItemEdit Row(
            string name, SupervisionFeeItemKind kind, decimal pct, bool active = true,
            int? id = null) => new(id, name, kind, pct, active);

        [Fact]
        public void ValidateFeeItems_ValidFinishingFurnishingCustom_Passes()
        {
            Assert.Null(SupervisionFeeService.ValidateFeeItemEdits(new[]
            {
                Row("تشطيب", SupervisionFeeItemKind.Finishing, 5m),
                Row("فرش ومشتريات", SupervisionFeeItemKind.Furnishing, 3m),
                Row("إشراف إضافي", SupervisionFeeItemKind.Custom, 2m),
                Row("بند قديم", SupervisionFeeItemKind.Custom, 0m, active: false),
            }));
        }

        [Fact]
        public void ValidateFeeItems_AllDisabled_Blocked()
        {
            string? error = SupervisionFeeService.ValidateFeeItemEdits(new[]
            {
                Row("تشطيب", SupervisionFeeItemKind.Finishing, 5m, active: false),
                Row("فرش", SupervisionFeeItemKind.Furnishing, 3m, active: false),
            });
            Assert.Contains("كل بنود الأتعاب معطلة", error);
        }

        [Theory]
        [InlineData("duplicate-name")]
        [InlineData("duplicate-kind")]
        [InlineData("active-zero")]
        [InlineData("empty-name")]
        [InlineData("over-100")]
        [InlineData("no-rows")]
        public void ValidateFeeItems_InvalidCases_Blocked(string scenario)
        {
            var rows = scenario switch
            {
                "duplicate-name" => new[]
                {
                    Row("تشطيب", SupervisionFeeItemKind.Finishing, 5m),
                    Row("تشطيب", SupervisionFeeItemKind.Custom, 3m),
                },
                "duplicate-kind" => new[]
                {
                    Row("تشطيب أ", SupervisionFeeItemKind.Finishing, 5m),
                    Row("تشطيب ب", SupervisionFeeItemKind.Finishing, 3m),
                },
                "active-zero" => new[]
                {
                    Row("تشطيب", SupervisionFeeItemKind.Finishing, 0m),
                },
                "empty-name" => new[]
                {
                    Row("  ", SupervisionFeeItemKind.Finishing, 5m),
                },
                "over-100" => new[]
                {
                    Row("تشطيب", SupervisionFeeItemKind.Finishing, 101m),
                },
                _ => Array.Empty<SupervisionFeeItemEdit>(),
            };
            Assert.NotNull(SupervisionFeeService.ValidateFeeItemEdits(rows));
        }

        [Fact]
        public void SupervisionForm_ValidatesFeeItemsBeforeTransaction_OneTransaction()
        {
            string source = Read("SupervisionContractForm.xaml.cs");
            AssertBefore(source, "ValidateFeeItemEdits(feeItemRows)",
                "BeginTransactionAsync");
            AssertBefore(source, "BeginTransactionAsync",
                "SaveFeeItemsAsync(savedForItems, feeItemRows");
            AssertBefore(source, "RecordTermsIfChangedAsync",
                "await dbTransaction.CommitAsync();");
            // لا ابتلاع لفشل توثيق الشروط بعد حفظ العقد
            Assert.DoesNotContain("حُفظ العقد، لكن تعذّر توثيق", source);
        }

        // ===== 5: مسح/إلغاء اختيار/افتراضي/تبديل نوع/مدة =====

        [Fact]
        public void DeselectClient_ClearsAutoFilled_KeepsManualAndExisting()
        {
            var tracker = new ContractAutoFillTracker();
            var client = new Client
            {
                OwnerName = "عميل تجريبي",
                PieceNumber = "123",
                DistrictNumber = "33",
                NeighborhoodNumber = "1",
            };
            var values = new Dictionary<string, string>();
            foreach (var fill in ContractAutoFillLogic.ClientFills(client))
                values[fill.Key] = string.Empty;
            foreach (var result in tracker.ApplyAll(
                         ContractAutoFillLogic.ClientFills(client), k => values[k]))
                values[result.Key] = result.NewValue;
            Assert.Equal("123", values[ContractAutoFillLogic.PlotNumberKey]);

            // تعديل يدوي لرقم القطعة قبل إلغاء الاختيار
            values[ContractAutoFillLogic.PlotNumberKey] = "999";
            foreach (var result in tracker.ApplyAll(
                         ContractAutoFillLogic.EmptyClientFills(), k => values[k]))
                values[result.Key] = result.NewValue;

            Assert.Equal("999", values[ContractAutoFillLogic.PlotNumberKey]);
            Assert.Equal(string.Empty, values[ContractAutoFillLogic.ClientAddressKey]);
            Assert.Equal(string.Empty, values[ContractAutoFillLogic.PlotDistrictKey]);
        }

        [Fact]
        public void DeselectEngineer_KeepsSeededExistingContractValues()
        {
            var tracker = new ContractAutoFillTracker();
            var values = new Dictionary<string, string>
            {
                [ContractAutoFillLogic.EngineerPhoneKey] = "01000000000",
                [ContractAutoFillLogic.EngineerTaxIdKey] = string.Empty,
            };
            tracker.SeedExisting(values);
            var fills = ContractAutoFillLogic.EmptyEngineerFills(true)
                .Where(f => values.ContainsKey(f.Key)).ToList();
            foreach (var result in tracker.ApplyAll(fills, k => values[k]))
                values[result.Key] = result.NewValue;
            Assert.Equal("01000000000",
                values[ContractAutoFillLogic.EngineerPhoneKey]);
        }

        [Fact]
        public void LicenseForm_ClearedEngineerFieldsStick_NoListFallback()
        {
            string source = Read("LicenseContractForm.xaml.cs");
            Assert.Contains(
                "string engineerPhone = EngineerPhoneTextBox.Text.Trim();", source);
            Assert.Contains(
                "string engineerTaxId = EngineerTaxIdTextBox.Text.Trim();", source);
            Assert.Contains(
                "string engineerLicenseNumber = EngineerLicenseNumberTextBox.Text.Trim();",
                source);
            Assert.DoesNotContain("selectedEngineer?.PhoneNumber", source);
        }

        [Theory]
        [InlineData("", true)]
        [InlineData("   ", true)]
        [InlineData(null, true)]
        [InlineData("نص عدّله المستخدم", false)]
        public void DefaultText_FillsOnlyEmpty(string? current, bool expected) =>
            Assert.Equal(expected,
                ContractAutoFillLogic.ShouldFillDefaultText(current));

        [Theory]
        [InlineData("LicenseContractForm.xaml.cs")]
        [InlineData("SupervisionContractForm.xaml.cs")]
        public void ContractForms_DefaultObligationsGuardedByEmptyCheck(string file)
        {
            string source = Read(file);
            Assert.Contains("ShouldFillDefaultText(", source);
        }

        [Fact]
        public void FeesTypeSwitch_RetainsPercentageBasisAndTotal()
        {
            var stash = new SupervisionFeesTypeStash();
            // نسبة -> ثابت -> نسبة
            stash.CapturePercentage("5", "إجمالي المصروفات");
            Assert.Equal(("5", "إجمالي المصروفات"), stash.PercentageValues);
            // ثابت -> نسبة -> ثابت، ونص التوضيح لا يطغى على المبلغ
            stash.CaptureTotalFees("15000");
            stash.CaptureTotalFees(
                SupervisionFeesTypeStash.PercentageTotalFeesPlaceholder);
            Assert.Equal("15000", stash.TotalFeesValue);
            // مسح مقصود يثبت فارغًا
            stash.CapturePercentage("", "");
            Assert.Equal(("", ""), stash.PercentageValues);
        }

        [Theory]
        [InlineData("", 90, true, null, 90)]       // فارغة تعديلًا: تبقى القائمة
        [InlineData("", 0, true, "فارغة", 0)]      // فارغة بلا قائمة: خطأ
        [InlineData("", 0, false, null, 30)]       // جديد: الافتراضي
        [InlineData("45", 90, true, null, 45)]
        [InlineData("0", 90, true, "أكبر من صفر", 0)]
        [InlineData("abc", 90, true, "أكبر من صفر", 0)]
        public void LicenseDuration_EmptyOnEditNeverSilent30(
            string text, int existing, bool editing,
            string? errorPart, int expected)
        {
            string? error = ContractAutoFillLogic.ResolveLicenseDurationDays(
                text, existing, editing, out int days);
            if (errorPart == null)
            {
                Assert.Null(error);
                Assert.Equal(expected, days);
            }
            else
            {
                Assert.Contains(errorPart, error);
            }
        }

        // ===== 6: بنود أتعاب نشطة في العقد المطبوع =====

        [Fact]
        public void PrintedSupervision_MentionsActiveFeeItemsWithRatesAndBases()
        {
            var contract = new ProfessionalSupervisionContract
            {
                ContractNumber = "SUP-T-PRINT",
                ContractDate = new DateTime(2026, 12, 20),
                Client = new Client { OwnerName = "مالك تجريبي" },
                Engineer = new Engineer { Name = "مهندس تجريبي" },
                PlotLocation = "العاشر من رمضان",
                ScopeConcreteWorks = true,
                FeesType = "نسبة مئوية",
                ContractKind = SupervisionContractKind.Percentage,
                FeesPercentage = 5m,
                FeeBasisDescription = "إجمالي مصروفات التنفيذ",
            };
            var items = new[]
            {
                new SupervisionFeeItem
                {
                    Name = "تشطيب", Kind = SupervisionFeeItemKind.Finishing,
                    Percentage = 5m, IsActive = true, SortOrder = 1,
                },
                new SupervisionFeeItem
                {
                    Name = "فرش ومشتريات", Kind = SupervisionFeeItemKind.Furnishing,
                    Percentage = 3m, IsActive = true, SortOrder = 2,
                    BasisNote = SupervisionFeeService.FurnishingBasisNote,
                },
                new SupervisionFeeItem
                {
                    Name = "بند معطل", Kind = SupervisionFeeItemKind.Custom,
                    Percentage = 9m, IsActive = false, SortOrder = 3,
                },
            };

            string text = ProfessionalContractDocumentBuilder.PlainText(
                    ProfessionalContractDocumentBuilder.BuildSupervision(contract, items))
                .Replace("\u200E", string.Empty);

            Assert.Contains("بند «تشطيب»", text);
            Assert.Contains("5.00%", text);
            Assert.Contains("إجمالي مصروفات التنفيذ", text);
            Assert.Contains("بند «فرش ومشتريات»", text);
            Assert.Contains("3.00%", text);
            Assert.Contains("إجمالي الفاتورة كما هو مسجل", text);
            Assert.DoesNotContain("بند معطل", text);
        }

        // ===== 7: قوالب =====

        private static byte[] ZipBytes(params (string Name, string Content)[] entries)
        {
            using var memory = new MemoryStream();
            using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, true))
            {
                foreach (var (name, content) in entries)
                {
                    var entry = archive.CreateEntry(name);
                    using var writer = new StreamWriter(
                        entry.Open(), new UTF8Encoding(false));
                    writer.Write(content);
                }
            }
            return memory.ToArray();
        }

        [Fact]
        public void Unsupported_ExcelFormulaCommentShapeChart_DetectedWithLocations()
        {
            byte[] bytes = ZipBytes(
                ("xl/worksheets/sheet1.xml",
                    "<worksheet><sheetData><row><c><f>\"[اسم المالك]\"&amp;A1</f></c></row></sheetData></worksheet>"),
                ("xl/comments1.xml",
                    "<comments><comment><text><t>[رقم القطعه]</t></text></comment></comments>"),
                ("xl/drawings/drawing1.xml",
                    "<wsDr><sp><txBody><p><r><t>[الحي]</t></r></p></txBody></sp></wsDr>"),
                ("xl/charts/chart1.xml",
                    "<chartSpace><tx><rich><p><r><t>[المجاوة]</t></r></p></rich></tx></chartSpace>"));

            var found = ClientTemplateFiles.FindUnsupportedPlaceholders(bytes, isExcel: true);

            Assert.Contains(found, f => f.Placeholder == "[اسم المالك]"
                                        && f.Location.Contains("صيغة"));
            Assert.Contains(found, f => f.Placeholder == "[رقم القطعه]"
                                        && f.Location.Contains("تعليق"));
            Assert.Contains(found, f => f.Placeholder == "[الحي]"
                                        && f.Location.Contains("شكل"));
            Assert.Contains(found, f => f.Placeholder == "[المجاوة]"
                                        && f.Location.Contains("مخطط"));

            var ex = Assert.Throws<InvalidOperationException>(() =>
                ClientTemplateFiles.ThrowIfUnsupportedPlaceholders(bytes, isExcel: true));
            Assert.Contains("مواضع لا تشملها التعبئة", ex.Message);
        }

        [Fact]
        public void Unsupported_WordChartAndDiagram_Detected()
        {
            byte[] bytes = ZipBytes(
                ("word/document.xml", "<document><t>[اسم المالك]</t></document>"),
                ("word/charts/chart1.xml",
                    "<chartSpace><tx><rich><p><r><t>[اسم المالك]</t></r></p></rich></tx></chartSpace>"),
                ("word/diagrams/data1.xml",
                    "<dataModel><t>[رقم القطعه]</t></dataModel>"));

            var found = ClientTemplateFiles.FindUnsupportedPlaceholders(bytes, isExcel: false);

            Assert.Equal(2, found.Count);
            Assert.Contains(found, f => f.Location.Contains("مخطط في Word"));
            Assert.Contains(found, f => f.Location.Contains("SmartArt"));
        }

        [Fact]
        public void FillExcel_FormulaPlaceholder_BlocksBeforeFill()
        {
            string path = Path.Combine(_dir, "formula.xlsx");
            using (var workbook = new XLWorkbook())
            {
                var sheet = workbook.Worksheets.Add("الأولى");
                sheet.Cell("A1").Value = "[اسم المالك]";
                sheet.Cell("A2").FormulaA1 = "\"[رقم القطعه]\"";
                workbook.SaveAs(path);
            }

            var ex = Assert.Throws<InvalidOperationException>(() =>
                ClientTemplateFiles.FillExcelTemplate(path,
                    new Dictionary<string, string>
                    {
                        ["[اسم المالك]"] = "عميل تجريبي",
                        ["[رقم القطعه]"] = "123",
                    }));
            Assert.Contains("صيغة خلية", ex.Message);
        }

        [Fact]
        public void FillWord_ChartPlaceholder_BlocksBeforeFill()
        {
            string path = Path.Combine(_dir, "chart.docx");
            OpenXmlWordService.CreateRtlA4Document(path, new[]
            {
                new WordParagraphSpec("المالك: [اسم المالك]"),
            });
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var entry = archive.CreateEntry("word/charts/chart1.xml");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("<chartSpace><tx><rich><p><r><t>[اسم المالك]</t></r></p></rich></tx></chartSpace>");
            }

            var ex = Assert.Throws<InvalidOperationException>(() =>
                ClientTemplateFiles.FillWordTemplate(path,
                    new Dictionary<string, string>
                    {
                        ["[اسم المالك]"] = "عميل تجريبي",
                    }));
            Assert.Contains("مخطط في Word", ex.Message);
        }

        [Fact]
        public void EmptyValuedPlaceholders_OnlyPresentAndEmpty()
        {
            var empty = ClientTemplateFiles.FindEmptyValuedPlaceholders(
                new[] { "[اسم المالك]", "[رقم الهاتف للمالك]", "[عنصر غير موجود]" },
                new Dictionary<string, string>
                {
                    ["[اسم المالك]"] = "عميل تجريبي",
                    ["[رقم الهاتف للمالك]"] = "  ",
                    ["[الحي]"] = "",
                });
            Assert.Equal(new[] { "[رقم الهاتف للمالك]" }, empty);
        }

        [Fact]
        public void ExcelFiles_EmptyWarningBeforeCopyAndFill()
        {
            string source = Read("ExcelFilesPage.xaml.cs");
            AssertBefore(source, "FindEmptyValuedPlaceholders",
                "File.Copy(filePath, tempFilePath, true);");
            Assert.Contains("قيم فارغة في القالب", source);
        }

        [Theory]
        [InlineData(@"C:\Templates\طلب ترخيص.xlsx", @"c:\templates\طلب ترخيص.xlsx", true)]
        [InlineData(@"C:\Templates\طلب ترخيص.xlsx", @"C:/Templates/طلب ترخيص.xlsx", true)]
        [InlineData(@"C:\Clients\نسخة العميل.xlsx", @"C:\Templates\طلب ترخيص.xlsx", false)]
        public void ProtectedSaveDestination_NormalizesAndCompares(
            string destination, string protectedPath, bool expected)
        {
            Assert.Equal(expected, ClientTemplateFiles.IsProtectedSaveDestination(
                destination, new[] { protectedPath }));
        }

        [Fact]
        public void Preview_SaveBlocksProtectedDestinationBeforeCopy()
        {
            string source = Read("PreviewWindow.xaml.cs");
            AssertBefore(source, "IsProtectedSaveDestination",
                "File.Copy(_filePath, destination, true);");
            Assert.Contains("قالب أصلي مضبوط في الإعدادات", source);
            // المؤقت نفسه محمي دائمًا ولو لم تمرر مسارات
            Assert.Contains(".Append(filePath)", source);
        }

        [Fact]
        public void ConstantFocus_DoesNotSwitchBinding_TypingDoes()
        {
            string xaml = Read("ManageTemplatePlaceholdersPage.xaml");
            string code = Read("ManageTemplatePlaceholdersPage.xaml.cs");
            Assert.DoesNotContain("ConstantTextBox_GotFocus", xaml);
            Assert.DoesNotContain("ConstantTextBox_GotFocus", code);
            Assert.Contains("TextChanged=\"ConstantTextBox_TextChanged\"", xaml);
            string handler = Slice(code,
                "private void ConstantTextBox_TextChanged",
                "private void SetConstantText");
            Assert.Contains("_suppressConstantSwitch", handler);
            Assert.Contains("ConstantFieldKey", handler);
        }

        [Fact]
        public void RestoreDefaults_MessageSays52Not43()
        {
            Assert.Equal(52, TemplatePlaceholderCatalog.DefaultMappings().Count);
            string code = Read("ManageTemplatePlaceholdersPage.xaml.cs");
            string xaml = Read("ManageTemplatePlaceholdersPage.xaml");
            Assert.Contains("DefaultMappings().Count", code);
            Assert.DoesNotContain("الـ43", code);
            Assert.DoesNotContain("الـ43", xaml);
            Assert.Contains("الـ52", xaml);
        }
    }
}
