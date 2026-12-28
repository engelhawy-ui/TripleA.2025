// خطة 4 — مهمتا 27 و30: صفحات Plan4 التسع تحفظ
// ويبقى المحفوظ بعد إغلاق/فتح، ولا قسم تجريبي أو
// ذاكري افتراضيًا. هذه الاختبارات تثبت: ترميز مخزن
// AppMetaEntries العام وتقسيمه، لقطة/استرجاع معاملة
// الترخيص، وربط كل صفحة في النطاق بحفظها أو بوابة
// وضعها الصريح (فحص مصدر على نمط اختبارات Plan4).
// الصفحات الثلاث خارج النطاق (Modules/Owners/
// Postgres) لا تُلمس هنا.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Licenses;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Tax;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class Plan4Persistence27_30Tests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Source(params string[] parts) =>
            File.ReadAllText(Path.Combine(
                new[] { RepoRoot() }.Concat(parts).ToArray()))
                .Replace("\r\n", "\n");

        private static string PageCode(string page) => Source(
            "Views", "Plan4", page + "Content.xaml.cs");

        private static string PageXaml(string page) => Source(
            "Views", "Plan4", page + "Content.xaml");

        // ---------- مخزن AppMetaEntries العام ----------

        [Fact]
        public void MetaStore_ChunksNeverExceedColumnLimit()
        {
            string payload = new string('س', 5000);
            var chunks = Plan4MetaJsonStore.EncodeChunks(payload);
            Assert.All(chunks,
                chunk => Assert.True(chunk.Length <= 480));
            Assert.Equal(payload,
                Plan4MetaJsonStore.JoinChunks(chunks));
            Assert.Equal(
                new[] { string.Empty },
                Plan4MetaJsonStore.EncodeChunks(null));
        }

        [Fact]
        public void MetaStore_KeyBaseRejectsUnsafeSectionNames()
        {
            Assert.Equal("plan4.section.v1.compliance-tax.",
                Plan4MetaJsonStore.KeyBase("compliance-tax"));
            Assert.Throws<ArgumentException>(() =>
                Plan4MetaJsonStore.KeyBase(""));
            Assert.Throws<ArgumentException>(() =>
                Plan4MetaJsonStore.KeyBase("a/b"));
            Assert.Throws<ArgumentException>(() =>
                Plan4MetaJsonStore.KeyBase(
                    new string('a', 61)));
        }

        [Fact]
        public void MetaStore_JsonRoundTripsTaxCodes()
        {
            var codes = new List<DatedTaxCode>
            {
                new("VAT-STD", "قيمة مضافة مدخلة",
                    Plan4TaxKind.Vat, 14m,
                    new DateOnly(2026, 1, 1), null,
                    "مرجع مدخل صراحة"),
                new("WHT-1", "خصم منبع مدخل",
                    Plan4TaxKind.Withholding, 1.5m,
                    new DateOnly(2026, 6, 1),
                    new DateOnly(2026, 12, 31))
            };
            string payload =
                Plan4MetaJsonStore.Serialize(codes);
            Assert.True(Plan4MetaJsonStore.TryDeserialize(
                payload, out List<DatedTaxCode>? restored,
                out string? error), error);
            Assert.Equal(codes, restored);
        }

        [Fact]
        public void MetaStore_CorruptPayloadFailsExplicitly()
        {
            Assert.False(Plan4MetaJsonStore.TryDeserialize(
                "{ليس json", out List<DatedTaxCode>? value,
                out string? error));
            Assert.Null(value);
            Assert.False(string.IsNullOrWhiteSpace(error));
            Assert.False(Plan4MetaJsonStore.TryDeserialize(
                null, out value, out error));
        }

        // ---------- لقطة معاملة الترخيص ----------

        [Fact]
        public void LicenseCase_SnapshotRestoresStepsAndFees()
        {
            var fees = new Dictionary<string, decimal>
            {
                ["office-intake"] = 1000m
            };
            var template = LicenseCaseTemplates.BuildingLicense(
                fees);
            var now = new DateTimeOffset(
                2026, 12, 27, 9, 0, 0, TimeSpan.FromHours(2));
            var instance = new LicenseCaseInstance(
                template, "LIC-TEST-1", now);
            Assert.True(instance.StartStep("intake", now)
                .Success);
            Assert.True(instance.RecordFeePayment(
                "office-intake", 400m, now).Success);
            Assert.True(instance.CompleteStep("intake", now)
                .Success);

            string payload = Plan4MetaJsonStore.Serialize(
                new[] { instance.CaptureSnapshot() });
            Assert.True(Plan4MetaJsonStore.TryDeserialize(
                payload,
                out List<LicenseCaseInstance.CaseSnapshot>?
                    snapshots,
                out string? error), error);
            Assert.True(LicenseCaseInstance.TryRestore(
                snapshots![0],
                out LicenseCaseInstance? restored,
                out error, fees), error);
            Assert.NotNull(restored);
            Assert.Equal("LIC-TEST-1",
                restored!.CaseReference);
            Assert.Equal(LicenseStepStatus.Completed,
                restored.FindStep("intake")!.Status);
            Assert.Equal(400m,
                restored.FindFee("office-intake")!
                    .PaidAmount);
            Assert.Equal(LicenseCaseStatus.Open,
                restored.Status);
        }

        [Fact]
        public void LicenseCase_UnknownTemplateSnapshotRejected()
        {
            var snapshot = new LicenseCaseInstance.CaseSnapshot(
                "no-such-template", "X-1",
                DateTimeOffset.Now, LicenseCaseStatus.Open,
                null, null, null,
                Array.Empty<LicenseCaseInstance.StepSnapshot>(),
                Array.Empty<LicenseCaseInstance.FeeSnapshot>());
            Assert.False(LicenseCaseInstance.TryRestore(
                snapshot, out LicenseCaseInstance? instance,
                out string? error));
            Assert.Null(instance);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        // ---------- ربط الصفحات الست في النطاق ----------

        [Fact]
        public void Compliance_TaxSectionPersistsAndReloads()
        {
            string code = PageCode("Compliance");
            Assert.Contains("LoadTaxSection();", code);
            Assert.Contains("PersistTaxSection", code);
            Assert.Contains("\"compliance-tax\"", code);
            // المشتق لا يُحفظ نسخة؛ اليدوي وحده محفوظ.
            Assert.Contains("x.Id.StartsWith(", code);
            Assert.DoesNotContain("الأكواد في الجلسة فقط",
                code);
            Assert.Contains("محفوظة دائمًا في قاعدة البرنامج",
                PageXaml("Compliance"));
        }

        [Fact]
        public void Finance_ReconciliationPersistsWithRollback()
        {
            string code = PageCode("FinanceControl");
            Assert.Contains("LoadPersistedScopes();", code);
            Assert.Contains("TryPersistScopes", code);
            Assert.Contains("RestoreScopes(capturedBefore)",
                code);
            Assert.Contains("\"finance-reconciliation\"", code);
            Assert.DoesNotContain(
                "فمدخلاتها في ذاكرة الصفحة",
                PageXaml("FinanceControl"));
        }

        [Fact]
        public void Site_DrawingsAndLicenseCasesPersist()
        {
            string code = PageCode("SiteControl");
            Assert.Contains(
                "LoadPersistedDrawingsAndCases();", code);
            Assert.Contains("TryPersistDrawings", code);
            Assert.Contains("TryPersistCases", code);
            Assert.Contains("CaptureSnapshot()", code);
            Assert.DoesNotContain("ما زالت في ذاكرة الجلسة",
                PageXaml("SiteControl"));
        }

        [Fact]
        public void Hr_PayrollDraftPersists_PartnerEditsGated()
        {
            string code = PageCode("HrPartners");
            string xaml = PageXaml("HrPartners");
            Assert.Contains("PersistPayrollDraft();", code);
            Assert.Contains("RestorePayrollDraft()", code);
            Assert.Contains("\"hr-payroll-draft\"", code);
            // بوابة وضع المعاينة: موجودة، موسومة، ومطفأة
            // افتراضيًا (لا IsChecked=True عليها)، وكل
            // معالجات تعديل الشركاء الاثنا عشر محروسة.
            Assert.Contains("PartnerPreviewModeCheck", xaml);
            Assert.Contains("وضع معاينة الشركاء", xaml);
            Assert.Contains("مطفأ افتراضيًا", xaml);
            int toggle = xaml.IndexOf(
                "PartnerPreviewModeCheck",
                StringComparison.Ordinal);
            string toggleTag = xaml.Substring(toggle, 400);
            Assert.DoesNotContain("IsChecked=\"True\"",
                toggleTag);
            int gates = code.Split(
                "if (!RequirePartnerPreviewMode()) return;")
                .Length - 1;
            Assert.Equal(12, gates);
        }

        [Fact]
        public void Gl_FrozenPackagesPersist_DemoStaysExplicit()
        {
            string code = PageCode("Gl");
            Assert.Contains("LoadSavedPackages", code);
            Assert.Contains("PersistFrozenPackage", code);
            Assert.Contains("\"gl-frozen-packages\"", code);
            Assert.Contains("restored.Verify()", code);
            Assert.DoesNotContain("لا تُسترجع", code);
            // التجريبي صريح موسوم بزرّه، لا افتراضي.
            Assert.Contains("LoadDemoButton_Click", code);
            Assert.Contains("[تجريبي]", code);
        }

        [Fact]
        public void Crm_DemoExplicitAndBlocksRealSaves()
        {
            string code = PageCode("Crm");
            Assert.Contains("RequireRealDataMode", code);
            int gates = code.Split(
                "if (!RequireRealDataMode()) return;")
                .Length - 1;
            Assert.Equal(4, gates);
            // الافتراضي فارغ صادق ثم الحقيقي؛ التجريبي
            // بنقطة دخول صريحة وحدها.
            Assert.Contains("LoadDemoData", code);
            Assert.Contains("isDemoData: false", code);
        }
    }
}
