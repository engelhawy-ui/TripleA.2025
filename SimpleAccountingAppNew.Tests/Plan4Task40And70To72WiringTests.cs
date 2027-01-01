using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Foundations;
using SimpleAccountingAppNew.Services.Plan4.Tax;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — إكمال مهمة 40 (أسس/شركات/إعدادات) وربط
    /// واجهات 70 (ضرائب GL) و71 (CRM تحويل عقد) و72
    /// (مشتريات/مخزون/تسوية) بحفظ فعلي: إعدادات عرض
    /// وهوية مهنية محفوظة لكل شركة تُلتقط/تُطبَّق عند
    /// التبديل، لقطة مطابقة ضرائب/GL دائمة ببصمة تُرفض
    /// معدَّلة، تعبئة بيانات مكتب العقد من الأسس، وفاعل
    /// لقطة البنك وعرضها وتاريخ صرف صريح. بيانات
    /// مصطنعة ومسارات مؤقتة فقط؛ لا قاعدة حقيقية.
    /// </summary>
    public class Plan4Task40And70To72WiringTests : IDisposable
    {
        private readonly string _root;

        public Plan4Task40And70To72WiringTests()
        {
            _root = Path.Combine(Path.GetTempPath(),
                "triplea-plan4-40-70-72-"
                + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); }
            catch { /* ملفات مؤقتة للاختبار فقط */ }
        }

        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                   && !File.Exists(Path.Combine(
                       dir.FullName,
                       "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            // تطبيع فواصل الأسطر قبل نقطة النداء المؤهل
            // (Type\n.Member) حتى لا يفشل ربط موجود بسبب
            // التفاف سطر فقط.
            return Regex.Replace(File.ReadAllText(
                Path.Combine(new[] { dir!.FullName }
                    .Concat(parts).ToArray())),
                @"(?<=\w)\s*\n\s*(?=\.)", "");
        }

        // ---------- 40: أسس محفوظة فعلًا ----------

        [Fact]
        public void Foundation_SavedSettingsProfessionalAndContact()
        {
            var settings = new AppSettings
            {
                CompanyName = "مكتب تجريبي",
                CompanyAddress = "Default Address",
                CompanyPhone = "01000000000",
                CompanyEmail = "office@example.invalid",
                FoundationCurrency = "usd",
                FoundationLocale = "en-US",
                FoundationDecimalPlaces = 3,
                FoundationDateFormat = "dd/MM/yyyy",
                ProfessionalName = "مهندس تجريبي",
                ProfessionalTitle = "استشاري",
                ProfessionalRegistrationRef = "قيد تجريبي 1"
            };
            var resolution = CurrentFoundationService.Resolve(
                Array.Empty<CompanyProfile>(), null, settings);

            Assert.Equal("USD",
                resolution.Context.Settings.Currency);
            Assert.Equal("en-US",
                resolution.Context.Settings.Locale);
            Assert.Equal(3,
                resolution.Context.Settings.DecimalPlaces);
            Assert.Equal("dd/MM/yyyy",
                resolution.Context.Settings.DateFormat);
            Assert.NotNull(resolution.Context.Professional);
            Assert.Equal("مهندس تجريبي — استشاري (قيد تجريبي 1)",
                resolution.Context.Professional!.SignatureLine);
            // العنصر النائب القديم لا يتسرب عنوانًا حقيقيًا
            Assert.Null(resolution.Context.Company.Address);
            Assert.Equal("01000000000",
                resolution.Context.Company.Phone);
            Assert.Equal("office@example.invalid",
                resolution.Context.Company.Email);
        }

        [Fact]
        public void Foundation_InvalidSavedSettings_FallbackWithNote()
        {
            var settings = new AppSettings
            {
                CompanyName = "مكتب تجريبي",
                FoundationCurrency = "EG",
                FoundationDecimalPlaces = 9
            };
            var resolution = CurrentFoundationService.Resolve(
                Array.Empty<CompanyProfile>(), null, settings);

            Assert.Equal("EGP",
                resolution.Context.Settings.Currency);
            Assert.Equal(2,
                resolution.Context.Settings.DecimalPlaces);
            Assert.Contains("غير صالحة", resolution.NoteAr);
            Assert.Contains("صفحة الشركات", resolution.NoteAr);
            Assert.Null(resolution.Context.Professional);
        }

        private sealed class FakeSettings
            : ICompanyDatabaseSettings
        {
            public AppSettings Settings { get; } = new();
            public bool TrySaveSettings(out string? error)
            {
                error = null;
                return true;
            }
        }

        [Fact]
        public void Foundation_PerCompany_CapturedAndAppliedOnSwitch()
        {
            string registryPath = Path.Combine(
                _root, "company-profiles.json");
            var registry = new CompanyProfileRegistry(registryPath);
            string firstFolder = Path.Combine(_root, "First");
            string secondFolder = Path.Combine(_root, "Second");
            registry.Add("أولى", firstFolder);
            registry.Add("ثانية", secondFolder);
            foreach (string folder in new[]
                     { firstFolder, secondFolder })
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(
                    Path.Combine(folder, "database.db"),
                    "قاعدة مهيأة للاختبار");
            }
            var settings = new FakeSettings();
            settings.Settings.DatabasePath = Path.Combine(
                firstFolder, "database.db");

            // دخول الأولى ثم حفظ أسسها في الإعدادات الحية
            registry.SelectCurrent("أولى", settings);
            settings.Settings.FoundationCurrency = "USD";
            settings.Settings.FoundationDecimalPlaces = 3;
            settings.Settings.ProfessionalName = "مهني الأولى";

            // التبديل للثانية يلتقط أسس الأولى في لقطتها
            // ويطبّق افتراضيات الثانية لا إرث الأولى
            registry.SelectCurrent("ثانية", settings);
            Assert.Equal("EGP",
                settings.Settings.FoundationCurrency);
            Assert.Equal(2,
                settings.Settings.FoundationDecimalPlaces);
            Assert.Equal(string.Empty,
                settings.Settings.ProfessionalName);
            var first = new CompanyProfileRegistry(registryPath)
                .List().Single(c => c.Name == "أولى");
            Assert.Equal("USD", first.FoundationCurrency);
            Assert.Equal("مهني الأولى", first.ProfessionalName);

            // والرجوع للأولى يعيد أسسها المحفوظة كما هي
            registry.SelectCurrent("أولى", settings);
            Assert.Equal("USD",
                settings.Settings.FoundationCurrency);
            Assert.Equal(3,
                settings.Settings.FoundationDecimalPlaces);
            Assert.Equal("مهني الأولى",
                settings.Settings.ProfessionalName);
        }

        [Fact]
        public void Foundation_CompaniesPageSavesActually()
        {
            string page = Source(
                "Views", "CompaniesPage.xaml.cs");
            Assert.Contains("SaveFoundationButton_Click", page);
            Assert.Contains("SettingsManager.TrySaveSettings",
                page);
            Assert.Contains("CurrentFoundationService.Current()",
                page);
            string xaml = Source("Views", "CompaniesPage.xaml");
            Assert.Contains("FoundationCurrencyTextBox", xaml);
            Assert.Contains("ProfessionalNameTextBox", xaml);
            Assert.Contains("SaveFoundationButton", xaml);
        }

        // ---------- 70: لقطة مطابقة محفوظة ببصمة ----------

        private static TaxGlReconciliationSnapshot Snapshot()
        {
            var mapping = TaxGlReconciliation
                .DefaultChartMapping with
                {
                    VatInputNonRecoverableAccountCode = "5101"
                };
            TaxGlBucketResult Bucket(
                TaxGlBucket bucket, decimal report, decimal gl) =>
                new(bucket,
                    TaxGlReconciliation.BucketNameArabic(bucket),
                    mapping.AccountCodeOf(bucket), report, gl,
                    report - gl,
                    new[] { "JE-1" }, Array.Empty<string>(), 0m);
            var result = new TaxGlReconciliationResult(
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 31),
                new[]
                {
                    Bucket(TaxGlBucket.VatOutput, 140m, 140m),
                    Bucket(TaxGlBucket.VatInputRecoverable,
                        70m, 70m),
                    Bucket(TaxGlBucket.VatInputNonRecoverable,
                        14m, 14m),
                    Bucket(TaxGlBucket.Withholding, 5m, 5m)
                },
                Array.Empty<string>(), Array.Empty<string>(),
                0, 70m, 70m, 0m);
            return TaxGlReconciliationSnapshotStore.Capture(
                result, mapping, new[] { "JE-SETTLE-1" },
                "محاسب تجريبي",
                new DateTime(2026, 12, 31, 12, 0, 0,
                    DateTimeKind.Utc));
        }

        [Fact]
        public void Tax70_SnapshotRoundTrip_AndTamperRejected()
        {
            var snapshot = Snapshot();
            string payload = TaxGlReconciliationSnapshotStore
                .Serialize(snapshot);
            Assert.True(TaxGlReconciliationSnapshotStore
                .TryDeserialize(payload, out var loaded,
                    out var errors));
            Assert.Empty(errors);
            Assert.NotNull(loaded);
            Assert.True(loaded!.IsFullyReconciled);
            Assert.Equal(new[] { "JE-SETTLE-1" },
                loaded.SettlementEntryIds);
            Assert.Equal("5101",
                loaded.Mapping
                    .VatInputNonRecoverableAccountCode);

            // تعديل مبلغ بعد الحفظ يكسر البصمة والفرق معًا
            string tampered = payload.Replace(
                "\"NetVatReport\":70", "\"NetVatReport\":71");
            Assert.NotEqual(payload, tampered);
            Assert.False(TaxGlReconciliationSnapshotStore
                .TryDeserialize(tampered, out var rejected,
                    out var tamperErrors));
            Assert.Null(rejected);
            Assert.Contains(tamperErrors,
                e => e.Contains("بصمة"));

            Assert.False(TaxGlReconciliationSnapshotStore
                .TryDeserialize("ليس JSON", out _,
                    out var corruptErrors));
            Assert.NotEmpty(corruptErrors);
            Assert.False(TaxGlReconciliationSnapshotStore
                .TryDeserialize(null, out _, out _));
        }

        [Fact]
        public void Tax70_UiSavesAndRestoresSnapshot()
        {
            string ui = Source("Views", "Plan4",
                "ComplianceContent.TaxGl.cs");
            Assert.Contains(
                "TaxGlReconciliationSnapshotStore.Capture", ui);
            Assert.Contains(
                "TaxGlReconciliationSnapshotStore.SectionName",
                ui);
            Assert.Contains("LoadSavedTaxGlSnapshot", ui);
            Assert.Contains("TaxSettlementEntryIdsBox.Text", ui);
            string page = Source("Views", "Plan4",
                "ComplianceContent.xaml.cs");
            Assert.Contains("LoadSavedTaxGlSnapshot();", page);
        }

        // ---------- 71/72: ربط الواجهات بالحفظ ----------

        [Fact]
        public void Crm71_ContractOfficePrefilledFromFoundation()
        {
            string ui = Source("Views", "Plan4",
                "CrmContent.Conversion.cs");
            Assert.Contains(
                "PrefillContractOfficeFromFoundation", ui);
            Assert.Contains("CurrentFoundationService", ui);
            Assert.Contains("FillIfBlank(ContractOfficeNameBox",
                ui);
            Assert.Contains(
                "CurrentUser.LoggedInUser?.Username", ui);
            // التحويل نفسه حفظه الفعلي القائم بمعاملة واحدة
            Assert.Contains(
                "CrmOperationalConversionService", ui);
        }

        [Fact]
        public void Proc72_BankActorRowsAndExplicitIssueDate()
        {
            string ui = Source("Views", "Plan4",
                "FinanceControlContent.Procurement.cs");
            Assert.Contains(
                "CurrentUser.LoggedInUser?.Username", ui);
            Assert.Contains("chain.BankReconciliations.Select",
                ui);
            Assert.Contains("لقطة تسوية بنك", ui);
            Assert.Contains(
                "تاريخ الصرف مطلوب صراحة", ui);
            Assert.DoesNotContain(
                "DateOnly.FromDateTime(DateTime.Today)", ui);
            // كل خطوة سلسلة تُحفظ فورًا في الحالة الدائمة
            Assert.Contains("SaveProcurementChain(chain)", ui);
            Assert.Contains("Plan4MetaJsonStore.Save", ui);
        }
    }
}
