// Plan4 — موجة 2 مهام 40–43: سطح مخزن محفوظ مربوط
// بمهمة 72، حقن تسعير تراخيص مدينة×نشاط مع تمرير
// عميل/عقد، أزرار/منتقيات اتفاق وأمر تغيير ومستخلص في
// واجهة الموقع، ومنتقي مشروع/اتفاق وزر حفظ BOQ ورسم
// مضبوط في AutoCAD. بيانات اصطناعية وفحص مصدر للواجهات
// (نمط المشروع)؛ لا قاعدة حية ولا بيانات حقيقية.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Licenses;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.Procurement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class Plan4Tasks40_43Wave2Tests
    {
        private static string Read(params string[] parts) =>
            File.ReadAllText(Path.Combine(
                new[] { FindRepoRoot() }.Concat(parts).ToArray()));

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName,
                       "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        // ---------- 40: سطح مخزن محفوظ ← مهمة 72 ----------

        [Fact]
        public void Task40_WarehouseIsPersistedSurfaceNotDraft()
        {
            var warehouse = ModuleDecompositionCatalog
                .ProfessionalSections
                .Single(s => s.SectionKey == "warehouse");
            Assert.Equal(
                DecompositionState.ModulePagePersisted,
                warehouse.State);
            Assert.Contains("72", warehouse.NoteAr);
            Assert.DoesNotContain(
                ModuleDecompositionCatalog.ProfessionalSections,
                s => s.State
                     == DecompositionState.DraftOnlyDeclared);

            string xaml = Read(
                "Views", "Plan4", "FinanceControlContent.xaml");
            Assert.NotNull(XDocument.Parse(xaml).Root);
            Assert.Contains("المخزن والمشتريات", xaml);
            Assert.Contains(
                "Plan4.Finance.WarehousePositions", xaml);
            Assert.Contains(
                "Plan4.Finance.WarehouseLedger", xaml);
            Assert.Contains(
                "Plan4.Finance.WarehouseIssue", xaml);
            Assert.Contains("RefreshWarehouse_Click", xaml);
            Assert.Contains("IssueWarehouseStock_Click", xaml);

            string code = Read(
                "Views", "Plan4",
                "FinanceControlContent.Procurement.cs");
            // السطح على سلسلة مهمة 72 المحفوظة نفسها:
            // تحميل/حفظ واحد وصرف بمتوسط التكلفة، لا دفتر موازٍ.
            Assert.Contains("LoadProcurementChain", code);
            Assert.Contains("chain.Positions()", code);
            Assert.Contains("chain.IssueStock(", code);
            Assert.Contains("SaveProcurementChain(chain)", code);
        }

        [Fact]
        public void Task40_IssueStockPersistsThroughChainState()
        {
            var chain = new ProcurementChain();
            var (rejected, _) = chain.IssueStock(
                "ISS-1", new DateOnly(2026, 12, 28),
                "WH-1", "ITEM-1", 5m, "مشروع اصطناعي");
            Assert.False(rejected.IsValid);
            Assert.Empty(chain.InventoryLedger);
        }

        // ---------- 41: حقن تسعير + عميل/عقد ----------

        private static (Client, ClientModelConfiguration,
            List<LicenseCostItem>) PricingSeed()
        {
            var client = new Client
            {
                ID = 7, Model = "ب", GroundFloor = 1,
                LicenseCityId = 1, LicenseActivityId = 1,
                LicenseCity = new LicenseCity
                    { Id = 1, Name = "مدينة اصطناعية" },
                LicenseActivity = new LicenseActivity
                    { Id = 1, Name = "سكني" },
                LandArea = 276,
            };
            var model = new ClientModelConfiguration
            {
                ModelName = "ب",
                DefaultGroundFloorArea = 120,
                DefaultFenceLength = 60,
            };
            LicenseCostItem Row(string name, decimal price) =>
                new()
                {
                    ItemName = name, UnitPrice = price,
                    LicenseCityId = 1, LicenseActivityId = 1,
                    EffectiveFrom = new DateTime(2024, 1, 1),
                    IsActive = true,
                };
            var rows = new List<LicenseCostItem>
            {
                Row("تكاليف الدور الأرضي", 1000),
                Row("تكاليف السور", 250),
                // تركيبة مدينة أخرى لا تدخل حساب هذه المعاملة.
                new()
                {
                    ItemName = "تكاليف الدور الأرضي",
                    UnitPrice = 9999, LicenseCityId = 2,
                    LicenseActivityId = 1,
                    EffectiveFrom = new DateTime(2024, 1, 1),
                    IsActive = true,
                },
            };
            return (client, model, rows);
        }

        [Fact]
        public void Task41_Injection_ContractFeesAlways_IndicativeOnlyWhenAdopted()
        {
            var (client, model, rows) = PricingSeed();
            var contract = new ProfessionalLicenseContract
            {
                ID = 11, ClientId = 7,
                TotalFees = 20000m, DownPaymentAmount = 5000m,
            };
            var settings = IndicativeLicenseCostsService
                .IndicativeSettings.Defaults;

            var notAdopted = LicensePricingInjection.Build(
                client, contract, model, rows, settings,
                new DateTime(2026, 12, 28),
                adoptIndicativeOfficialFees: false);
            Assert.Equal(5000m,
                notAdopted.FeeAmounts["office-intake"]);
            Assert.Equal(15000m,
                notAdopted.FeeAmounts["office-balance"]);
            Assert.DoesNotContain("license-fees",
                notAdopted.FeeAmounts.Keys);
            // قيمة أعمال مدينة×نشاط: 120×1000 + 60×250.
            Assert.Equal(135000m,
                notAdopted.CurrentWorksValue);
            Assert.True(
                notAdopted.IndicativeOfficialTotal > 0m);
            Assert.Contains(notAdopted.Notes,
                n => n.Contains("لم يُعتمد"));

            var adopted = LicensePricingInjection.Build(
                client, contract, model, rows, settings,
                new DateTime(2026, 12, 28),
                adoptIndicativeOfficialFees: true);
            Assert.Equal(adopted.IndicativeOfficialTotal,
                adopted.FeeAmounts["license-fees"]);
            Assert.Contains(adopted.Notes,
                n => n.Contains("استرشاديًا لا مطالبة رسمية"));
            // رسوم بلا مصدر سعر لا تُخترع.
            Assert.DoesNotContain("site-validity-fee",
                adopted.FeeAmounts.Keys);
            Assert.DoesNotContain("soil-report-fee",
                adopted.FeeAmounts.Keys);
        }

        [Fact]
        public void Task41_Injection_OtherClientContractRejected()
        {
            var (client, model, rows) = PricingSeed();
            var other = new ProfessionalLicenseContract
            {
                ID = 12, ClientId = 99,
                TotalFees = 20000m, DownPaymentAmount = 5000m,
            };
            var result = LicensePricingInjection.Build(
                client, other, model, rows,
                IndicativeLicenseCostsService
                    .IndicativeSettings.Defaults,
                new DateTime(2026, 12, 28), false);
            Assert.DoesNotContain("office-intake",
                result.FeeAmounts.Keys);
            Assert.Contains(result.Notes,
                n => n.Contains("لعميل آخر"));
        }

        [Fact]
        public void Task41_CaseSnapshotKeepsClientContractAndAmounts_OldJsonStillReads()
        {
            var template = LicenseCaseTemplates.BuildingLicense(
                new Dictionary<string, decimal>
                {
                    ["office-intake"] = 5000m,
                    ["license-fees"] = 12345.67m,
                });
            var instance = new LicenseCaseInstance(
                template, "LIC-W2-1",
                new DateTimeOffset(2026, 12, 28, 9, 0, 0,
                    TimeSpan.FromHours(2)),
                clientId: 7,
                professionalLicenseContractId: 11,
                licenseCityId: 1, licenseActivityId: 1);
            string json = JsonSerializer.Serialize(
                instance.CaptureSnapshot());
            var snapshot = JsonSerializer.Deserialize<
                LicenseCaseInstance.CaseSnapshot>(json);
            Assert.NotNull(snapshot);
            Assert.True(LicenseCaseInstance.TryRestore(
                snapshot, out var restored, out string? error),
                error);
            Assert.Equal(7, restored!.ClientId);
            Assert.Equal(11,
                restored.ProfessionalLicenseContractId);
            Assert.Equal(1, restored.LicenseCityId);
            Assert.Equal(12345.67m, restored
                .FindFee("license-fees")!.Template.Amount);

            // لقطة قديمة بلا الحقول الجديدة تُقرأ كما كانت:
            // JSON بلا عميل/عقد/مدينة/نشاط/مبالغ إطلاقًا.
            string oldJson =
                "{\"TemplateCode\":\"" + template.Code + "\","
                + "\"CaseReference\":\"LIC-OLD\","
                + "\"StartedAt\":\"2026-12-28T09:00:00+02:00\","
                + "\"Status\":0,\"ClosedAt\":null,"
                + "\"CancelledAt\":null,\"CancelReasonAr\":null,"
                + "\"Steps\":[],\"Fees\":[]}";
            var old = JsonSerializer.Deserialize<
                LicenseCaseInstance.CaseSnapshot>(oldJson);
            Assert.True(LicenseCaseInstance.TryRestore(
                old, out var oldRestored, out error), error);
            Assert.Null(oldRestored!.ClientId);
            Assert.Equal(0m, oldRestored
                .FindFee("license-fees")!.Template.Amount);
        }

        [Fact]
        public void Task41_SiteUiSelectorsAndClientContractPassThrough()
        {
            string xaml = Read(
                "Views", "Plan4", "SiteControlContent.xaml");
            Assert.Contains("Plan4.Licenses.Client", xaml);
            Assert.Contains("Plan4.Licenses.Contract", xaml);
            Assert.Contains("Plan4.Licenses.City", xaml);
            Assert.Contains("Plan4.Licenses.Activity", xaml);
            Assert.Contains(
                "Plan4.Licenses.AdoptIndicative", xaml);

            string code = Read(
                "Views", "Plan4", "SiteControlContent.xaml.cs");
            Assert.Contains(
                "BuildLicensePricingInjection()", code);
            Assert.Contains("instance.ClientId", code);
            Assert.Contains(
                "instance.ProfessionalLicenseContractId", code);

            string service = Read(
                "Services", "Plan4", "Licenses",
                "LicenseFinancialLinkService.cs");
            Assert.Contains(
                "expectedClientId ?? instance.ClientId",
                service);
        }

        // ---------- 42: أزرار/منتقيات سلسلة الموقع ----------

        [Fact]
        public void Task42_SiteChainSelectorsAndButtonsWired()
        {
            string xaml = Read(
                "Views", "Plan4", "SiteControlContent.xaml");
            Assert.NotNull(XDocument.Parse(xaml).Root);
            Assert.Contains(
                "سلسلة الاتفاق وأمر التغيير والمستخلص", xaml);
            Assert.Contains("Plan4.Site.ChainAgreement", xaml);
            Assert.Contains(
                "Plan4.Site.ChainChangeOrder", xaml);
            Assert.Contains(
                "Plan4.Site.ChainCertificate", xaml);
            Assert.Contains("Plan4.Site.ChainDrawing", xaml);
            Assert.Contains("Plan4.Site.ChainRfi", xaml);
            Assert.Contains("ApplyChangeOrder_Click", xaml);
            Assert.Contains("TraceChain_Click", xaml);

            string code = Read(
                "Views", "Plan4",
                "SiteControlContent.ChainAndLicenses.cs");
            Assert.Contains(
                "SiteChainBoqService", code);
            Assert.Contains("ApplyChangeOrderAsync(", code);
            Assert.Contains("TraceFromDbAsync(", code);
            Assert.Contains("BoqActor.FromSession()", code);
            // الأمر يُرشَّح بمشروع الاتفاق والمستخلص بالاتفاق.
            // ترشيح بمشروع الاتفاق (بلا حساسية لالتفاف السطر
            // ومسافاته).
            Assert.Contains(
                "o.ProjectId == agreement.ProjectId",
                System.Text.RegularExpressions.Regex.Replace(
                    code, @"\s+", " "));
            Assert.Contains(
                "c.AgreementId == agreement.Id", code);
        }

        // ---------- 43: AutoCAD مشروع/اتفاق/BOQ/رسم ----------

        [Fact]
        public void Task43_AutoCadBoqSelectorsSaveButtonAndDrawingWired()
        {
            string xaml = Read("AutoCADImportPage.xaml")
                + Read("Controls", "BoqSaveSection.xaml");
            Assert.NotNull(XDocument.Parse(
                Read("AutoCADImportPage.xaml")).Root);
            Assert.NotNull(XDocument.Parse(
                Read("Controls", "BoqSaveSection.xaml")).Root);
            Assert.Contains("BoqSaveSection", xaml);
            Assert.Contains("AutoCad.BoqProject", xaml);
            Assert.Contains("AutoCad.BoqAgreement", xaml);
            Assert.Contains("AutoCad.BoqDrawing", xaml);
            Assert.Contains("AutoCad.BoqSave", xaml);
            Assert.Contains("SaveButton_Click", xaml);
            Assert.Contains("حفظ BOQ على الاتفاق", xaml);
            Assert.Contains("مصدر «حصر CAD»", xaml);

            string code = Read("AutoCADImportPage.04BoqSave.cs");
            Assert.Contains("ApplyCadAsync(", code);
            Assert.Contains("RelabeledBoqLineIds", code);
            Assert.Contains("BoqActor.FromSession()", code);
            Assert.Contains("\"site-drawings\"", code);
            Assert.Contains(
                "ControlledRevisionStatus", code);
            Assert.Contains("PriceKey = b.PriceKey", code);

            // مفتاح السعر لا يضيع بين الحصر وسلة المقايسة.
            string basket = Read(
                "AutoCADImportPage.02BasketCalculators.cs");
            Assert.Contains("PriceKey = line.PriceKey", basket);
            Assert.Contains(
                "public string? PriceKey", basket);
        }
    }
}
