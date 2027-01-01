using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services.Plan4.Tax;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 69-75: توصيل الخدمات بالصفحات.
    /// اختبارات نص مصدر على نمط اختبارات الواجهة القائمة
    /// (لا بناء WPF هنا)، تثبت وجود الأزرار ومعالجاتها
    /// ووسم المحاكاة وحدود عدم الترحيل/عدم الاختراع.
    /// </summary>
    public class Plan4Tasks69_75WiringTests
    {
        // تطبيع فواصل الأسطر قبل نقطة النداء المؤهل.
        private static string Read(params string[] parts) =>
            Regex.Replace(File.ReadAllText(Path.Combine(
                new[] { FindRepoRoot() }.Concat(parts).ToArray())),
                @"(?<=\w)\s*\n\s*(?=\.)", "");

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException(
                "جذر المشروع غير موجود من مجلد الاختبارات.");
        }

        [Fact]
        public void Tax70_DefaultChartMapping_DeclaredAccountsOnly()
        {
            var mapping = TaxGlReconciliation.DefaultChartMapping;
            Assert.Equal("2109", mapping.VatOutputAccountCode);
            Assert.Equal(
                "1112", mapping.VatInputRecoverableAccountCode);
            Assert.Equal("2110", mapping.WithholdingAccountCode);
            // غير القابلة للخصم بلا ربط حتى يختار المحاسب
            // حساب مصروفها؛ لا ربط مخترع.
            Assert.Null(
                mapping.VatInputNonRecoverableAccountCode);
        }

        [Fact]
        public void Eta69_SimulationWired_AndLabelledNotReal()
        {
            var xaml = Read(
                "Views", "Plan4", "ComplianceContent.xaml");
            var code = Read(
                "Views", "Plan4",
                "ComplianceContent.EtaSimulation.cs");
            Assert.Contains("SimulateEtaSubmit_Click", xaml);
            Assert.Contains("SimulateEtaStatus_Click", xaml);
            Assert.Contains("محاكاة توقيع وإرسال ETA", xaml);
            Assert.Contains("EtaSimulationGateway", code);
            Assert.Contains("EtaSimulationSigner", code);
            Assert.Contains("لم يُمس المستند الحقيقي", code);
            // بعد نقطة 10: التنبيه صار إنتاجًا مقفلًا
            // وpreprod مقفلًا افتراضيًا، والمحاكاة باقية موسومة.
            Assert.Contains("الإنتاج في منظومة الفاتورة الإلكترونية ETA مقفل", xaml);
            Assert.Contains("SubmitEtaPreprod_Click", xaml);
        }

        [Fact]
        public void Tax70_ReconcileButtonWiredToSavedGl()
        {
            var xaml = Read(
                "Views", "Plan4", "ComplianceContent.xaml");
            var code = Read(
                "Views", "Plan4", "ComplianceContent.TaxGl.cs");
            Assert.Contains("ReconcileTaxWithGl_Click", xaml);
            Assert.Contains("NonRecoverableAccountCombo", xaml);
            Assert.Contains("TaxSettlementEntryIdsBox", xaml);
            Assert.Contains("TaxGlReconciliation.Reconcile", code);
            Assert.Contains("GlRepository", code);
            Assert.Contains("DefaultChartMapping", code);
            Assert.Contains(
                "VatInputNonRecoverableAccountCode", code);
            Assert.Contains("ParseSettlementEntryIds", code);
            Assert.Contains("settlementEntryIds", code);
            Assert.Contains("بلا اختيار", code);
        }

        [Fact]
        public void Crm71_ConvertButtonPersistsAtomically()
        {
            var xaml = Read("Views", "Plan4", "CrmContent.xaml");
            var code = Read(
                "Views", "Plan4", "CrmContent.Conversion.cs");
            Assert.Contains("ConvertOfferToContract_Click", xaml);
            Assert.Contains("ContractNumberBox", xaml);
            Assert.Contains("ContractKindCombo", xaml);
            Assert.Contains("ContractClientIdBox", xaml);
            Assert.Contains("ContractEngineerIdBox", xaml);
            Assert.Contains("ContractDatePicker", xaml);
            Assert.Contains("ContractActorBox", xaml);
            Assert.Contains(
                "CrmOperationalConversionService.ConvertAsync",
                code);
            Assert.Contains("AuditEntries", code);
            Assert.DoesNotContain(
                "JsonlRecordActivityStore", code);
            Assert.DoesNotContain(
                "record-activities.jsonl", code);
            Assert.Contains("لن يُنشأ عقد ثانٍ", code);
        }

        [Fact]
        public void Procurement72_ChainPersistedAndBankSnapshotWired()
        {
            var xaml = Read(
                "Views", "Plan4", "FinanceControlContent.xaml");
            var code = Read(
                "Views", "Plan4",
                "FinanceControlContent.Procurement.cs");
            Assert.Contains("SaveBankSnapshot_Click", xaml);
            Assert.Contains("ProcurementSummary_Click", xaml);
            Assert.Contains(
                "AddProcurementRequisition_Click", xaml);
            Assert.Contains(
                "TransitionProcurementRequisition_Click", xaml);
            Assert.Contains(
                "ConvertProcurementOrder_Click", xaml);
            Assert.Contains(
                "TransitionProcurementOrder_Click", xaml);
            Assert.Contains("ReceiveProcurement_Click", xaml);
            Assert.Contains(
                "RegisterProcurementInvoice_Click", xaml);
            Assert.Contains(
                "PayProcurementInvoice_Click", xaml);
            Assert.Contains("ProcurementDocumentsGrid", xaml);
            Assert.Contains("CaptureBankReconciliation", code);
            Assert.Contains("Plan4MetaJsonStore.Save", code);
            Assert.Contains("TryDeserializeState", code);
        }

        [Fact]
        public void HrPartnersTimesheet73_75_GlPreviewWiredNotPosted()
        {
            var xaml = Read(
                "Views", "Plan4", "HrPartnersContent.xaml");
            var code = Read(
                "Views", "Plan4",
                "HrPartnersContent.GlPreview.cs");
            Assert.Contains("PreviewGlShadow_Click", xaml);
            Assert.Contains("HrGlShadow.PayrollAccrualEntry", code);
            Assert.Contains(
                "TimesheetProjectCostGl.BuildPeriodEntry", code);
            Assert.Contains(
                "PartnerGlShadow.BuildStatements", code);
            Assert.Contains("لم يُرحَّل ولم يُحفظ أي", code);
            // موجة 2: ترحيل ظلي محفوظ بجانب المعاينة.
            Assert.Contains("PostGlShadow_Click", xaml);
            Assert.Contains("ShadowPostingDatePicker", xaml);
            Assert.Contains("ShadowCostCenterBox", xaml);
            Assert.Contains("ShadowCashChannelCombo", xaml);
            Assert.Contains("ShadowAppropriationCombo", xaml);
            Assert.Contains(
                "HrPartnersTimesheetShadowPoster.PostAsync",
                code);
            Assert.Contains("PartnerPreviewModeCheck", code);
        }
    }
}
