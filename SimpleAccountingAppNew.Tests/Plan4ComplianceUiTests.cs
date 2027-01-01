using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Eta;
using SimpleAccountingAppNew.Services.Plan4.Tax;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — صفحة الامتثال ETA والضرائب
    /// (Views/Plan4/ComplianceContent): عربية RTL، رموز ثيم
    /// فقط بلا ألوان صريحة وبلا تظليل، تنبيه صريح أنه لا
    /// إرسال فعلي مع حفظ دائم لمستندات ETA وانتقالاتها
    /// وإيصالات عدم تكرارها في كيانات Plan4، ومربوطة بمنطق
    /// Eta/Tax نفسه لا بنسخة
    /// موازية. فحص مصدر للواجهة (نمط اختبارات الواجهة في
    /// المشروع) + سلوك المنطق الذي تستدعيه الصفحة بنفس
    /// تسلسلها: اشتقاق مفتاح عدم التكرار وإعادته، سقف
    /// الإشعار الدائن، حساب مستند، وتقرير فترة. النسب هنا
    /// قيم اختبار مدخلة صراحة، ليست نسبًا قانونية.
    /// </summary>
    public class Plan4ComplianceUiTests
    {
        private static string Xaml() => File.ReadAllText(Path.Combine(
            FindRepoRoot(), "Views", "Plan4", "ComplianceContent.xaml"));

        private static string Code() => File.ReadAllText(Path.Combine(
            FindRepoRoot(), "Views", "Plan4",
            "ComplianceContent.xaml.cs"));

        [Fact]
        public void Page_IsArabicRtlWithExplicitNoActualSubmissionWarning()
        {
            string xaml = Xaml();
            Assert.Contains(
                "x:Class=\"SimpleAccountingAppNew.Views.Plan4.ComplianceContent\"",
                xaml);
            Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
            Assert.Contains("الامتثال — الفاتورة الإلكترونية ETA والضرائب",
                xaml);
            // التنبيه الصريح بعد نقطة 10: الإنتاج مقفل ولا زر
            // له، وpreprod مقفل افتراضيًا بصلاحية وتفعيل
            // وتأكيد، والتسجيل محفوظ دائمًا ويُحمَّل عند الفتح؛
            // مهمتا 27 و30: الأكواد الضريبية والأسطر
            // اليدوية محفوظة دائمًا وتعود عند إعادة الفتح.
            Assert.Contains("تنبيه صريح", xaml);
            Assert.Contains("الإنتاج في منظومة الفاتورة الإلكترونية ETA مقفل", xaml);
            Assert.Contains("مقفل افتراضيًا", xaml);
            Assert.Contains("بيئة ما قبل الإنتاج فقط", xaml);
            Assert.Contains("SubmitEtaPreprod_Click", xaml);
            Assert.Contains(
                "تُحفظ دائمًا في كيانات Plan4 بقاعدة البرنامج", xaml);
            Assert.Contains("إعادة تحميل المحفوظ من القاعدة", xaml);
            Assert.Contains(
                "الأكواد الضريبية بنسبها المدخلة وأسطر الفترة اليدوية محفوظة دائمًا",
                xaml);
            Assert.Contains("تدوّن فقط مراجع ونتائج حدثت خارج البرنامج", xaml);
            // لا زر إرسال إنتاج: الإرسال الوحيد preprod موسوم.
            Assert.Contains("تسجيل مرسلة", xaml);
            Assert.Contains("توقيع وإرسال لما قبل الإنتاج فقط", xaml);
            Assert.DoesNotContain("إرسال إلى الإنتاج", xaml);
            Assert.DoesNotContain("أرسل الآن", xaml);
        }

        [Fact]
        public void Page_UsesThemeTokensOnly_NoHardcodedColorsNoShading()
        {
            string xaml = Xaml();
            foreach (string token in new[]
                     {
                         "UiContentBackgroundBrush", "UiSurfaceBrush",
                         "UiTextBrush", "UiTextSecondaryBrush",
                         "UiBorderBrush", "UiPrimaryBrush",
                         "UiOnColorBrush", "UiWarningBrush",
                         "UiDangerBrush", "UiDangerTextBrush",
                         "UiSuccessBrush", "UiNeutralButtonBrush"
                     })
                Assert.Contains(
                    "{DynamicResource " + token + "}", xaml);
            // بلا ألوان صريحة وبلا تظليل/ظلال إطلاقًا
            // (علامة # مسموحة فقط داخل صيغ أرقام مثل 0.####).
            Assert.DoesNotContain("=\"#", xaml);
            Assert.DoesNotContain("Color=\"", xaml);
            // لا ظلال/مؤثرات فعلية (لا مجرد اسم ربط مثل
            // EffectiveText).
            Assert.DoesNotContain("DropShadowEffect", xaml);
            Assert.DoesNotContain("Effect=\"", xaml);
            Assert.DoesNotContain(".Effect>", xaml);
            Assert.DoesNotContain("ShadowEffect", xaml);
            Assert.DoesNotContain("StaticResource", xaml);
        }

        [Fact]
        public void Page_ControlsAndHandlersAreWired()
        {
            string xaml = Xaml();
            string code = Code();
            foreach (string name in new[]
                     {
                         "EtaInternalIdBox", "EtaKindCombo", "EtaTotalBox",
                         "EtaPayloadHashBox", "EtaDocumentsGrid",
                         "EtaReferenceBox", "EtaStatusText",
                         "CreditOriginalCombo", "CreditNoteCombo",
                         "CreditStatusText",
                         "TaxCodeBox", "TaxNameBox", "TaxKindCombo",
                         "TaxRateBox", "TaxFromPicker", "TaxToPicker",
                         "TaxSourceBox", "TaxCodesGrid",
                         "TaxCatalogStatusText",
                         "CalcDatePicker", "CalcVatCodeBox",
                         "CalcVatBaseBox", "CalcWithholdingCodeBox",
                         "CalcWithholdingBaseBox", "CalcResultText",
                         "EntryDirectionCombo", "EntryDatePicker",
                         "EntryCodeBox", "EntryBaseBox",
                         "EntryRecoverableCheck", "EntriesGrid",
                         "ReportFromPicker", "ReportToPicker",
                         "ReportSummaryText", "ReportGroupsGrid",
                         "StatusText"
                     })
                Assert.Contains("x:Name=\"" + name + "\"", xaml);

            foreach (string handler in new[]
                     {
                         "CreateDraft_Click", "MarkSigned_Click",
                         "MarkSubmitted_Click", "MarkAccepted_Click",
                         "MarkRejected_Click", "Reopen_Click",
                         "UpdateDraft_Click", "RegisterCredit_Click",
                         "AddTaxCode_Click", "RemoveTaxCode_Click",
                         "CalculateDocument_Click", "AddEntry_Click",
                         "RemoveEntry_Click", "BuildReport_Click"
                     })
            {
                Assert.Contains("Click=\"" + handler + "\"", xaml);
                Assert.Contains("void " + handler + "(", code);
            }
        }

        [Fact]
        public void CodeBehind_BindsToPlan4Logic_PersistsEta_WithoutNetwork()
        {
            string code = Code();
            Assert.Contains(
                "using SimpleAccountingAppNew.Services.Plan4.Eta;", code);
            Assert.Contains(
                "using SimpleAccountingAppNew.Services.Plan4.Tax;", code);
            Assert.Contains("namespace SimpleAccountingAppNew.Views.Plan4",
                code);
            // دورة الحياة كاملة + سجل عدم التكرار + سقف الإشعارات.
            foreach (string call in new[]
                     {
                         "EtaDocumentLifecycleService",
                         "_lifecycle.CreateDraft",
                         "_lifecycle.MarkSigned",
                         "_lifecycle.MarkSubmitted",
                         "_lifecycle.MarkAccepted",
                         "_lifecycle.MarkRejected",
                         "_lifecycle.ReopenForCorrection",
                         "_lifecycle.UpdateDraftPayload",
                         "EtaDocumentLifecycleService.ArabicStatus",
                         "EtaSubmissionLedger.DeriveKey",
                         "_ledger.TryBegin",
                         "_ledger.Complete",
                         "_creditRegistry.Register",
                         "_creditRegistry.ActiveCreditTotal",
                         "_creditRegistry.RemainingCredit"
                     })
                Assert.Contains(call, code);
            // الضرائب: كتالوج مؤرخ + حساب مستند + تقرير فترة.
            foreach (string call in new[]
                     {
                         "new TaxCodeCatalog",
                         "new DatedTaxCode",
                         "Plan4TaxCalculator.CalculateDocument",
                         "new TaxPeriodEntry",
                         "Plan4TaxPeriodReportBuilder.Build"
                     })
                Assert.Contains(call, code);
            // حفظ دائم حقيقي: تحميل عند الفتح وكتابة المستند
            // وانتقالاته وإيصال عدم التكرار وربط الإشعار
            // الدائن في كيانات Plan4 عبر AppDbContext.
            foreach (string persisted in new[]
                     {
                         "Func<AppDbContext>? ContextFactory",
                         "LoadFromDatabaseAsync",
                         "PersistDocument", "PersistReceipt",
                         "PersistCreditLink",
                         "Plan4EtaDocumentEntity",
                         "Plan4EtaDocumentTransitionEntity",
                         "Plan4EtaSubmissionReceiptEntity",
                         "SaveChanges",
                         "EtaInvoiceAdapter.Convert"
                     })
                Assert.Contains(persisted, code);
            // لا شبكة ولا إرسال فعلي من الصفحة رغم الحفظ.
            foreach (string forbidden in new[]
                     {
                         "HttpClient", "WebRequest", "Socket"
                     })
                Assert.DoesNotContain(forbidden, code);
            Assert.Contains("لا إرسال فعلي إلى منظومة ETA هنا إطلاقًا",
                code);
        }

        [Fact]
        public void PageFlow_SubmissionReplayIsIdempotent_NoSecondAttempt()
        {
            // نفس تسلسل زر «تسجيل مرسلة»: مفتاح مشتق من الرقم
            // الداخلي وبصمة الحمولة، بدء في السجل، ثم دورة حياة.
            var lifecycle = new EtaDocumentLifecycleService();
            var ledger = new EtaSubmissionLedger();
            var doc = lifecycle.CreateDraft(
                "INV-1", EtaDocumentKind.Invoice, 1140m, "hash-1");
            Assert.True(lifecycle.MarkSigned(doc, "sig-ref").Success);

            string key = EtaSubmissionLedger.DeriveKey(
                doc.InternalId, doc.PayloadHash);
            var first = ledger.TryBegin(
                key, doc.InternalId, doc.PayloadHash);
            Assert.True(first.IsNew);
            Assert.True(lifecycle.MarkSubmitted(
                doc, "sub-ref", key).Success);
            Assert.Equal(1, doc.SubmissionAttempts);

            // إعادة الضغط بنفس الحمولة: إعادة بلا محاولة ثانية.
            var replay = ledger.TryBegin(
                key, doc.InternalId, doc.PayloadHash);
            Assert.True(replay.IsReplay);
            Assert.True(lifecycle.MarkSubmitted(
                doc, "sub-ref", key).Success);
            Assert.Equal(1, doc.SubmissionAttempts);

            Assert.True(lifecycle.MarkAccepted(doc, "eta-uuid").Success);
            Assert.True(ledger.Complete(key, true, "eta-uuid").Success);
            Assert.Equal("مقبولة",
                EtaDocumentLifecycleService.ArabicStatus(doc.Status));
        }

        [Fact]
        public void PageFlow_CreditNoteCapIsCumulativeAgainstAcceptedOriginal()
        {
            var lifecycle = new EtaDocumentLifecycleService();
            var registry = new EtaCreditNoteRegistry();
            var original = lifecycle.CreateDraft(
                "INV-2", EtaDocumentKind.Invoice, 1000m, "hash-2");
            lifecycle.MarkSigned(original, "sig");
            lifecycle.MarkSubmitted(original, "sub", "key-2");
            lifecycle.MarkAccepted(original, "uuid-2");

            var credit1 = lifecycle.CreateDraft(
                "CN-1", EtaDocumentKind.CreditNote, 700m, "hash-c1");
            var credit2 = lifecycle.CreateDraft(
                "CN-2", EtaDocumentKind.CreditNote, 400m, "hash-c2");
            Assert.True(registry.Register(original, credit1).Success);
            Assert.Equal(300m, registry.RemainingCredit(original));
            // الثاني وحده ضمن الإجمالي، لكنه فوق المتبقي التراكمي.
            var refused = registry.Register(original, credit2);
            Assert.False(refused.Success);
            Assert.Equal("eta.credit_cap_exceeded", refused.ErrorCode);
        }

        [Fact]
        public void PageFlow_TaxDocumentAndPeriodReportUseEnteredRatesOnly()
        {
            var catalog = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode(
                    "VAT-T", "قيمة مضافة اختبارية", Plan4TaxKind.Vat,
                    10m, new DateOnly(2026, 1, 1), null, "مرجع إدخال"),
                new DatedTaxCode(
                    "WHT-T", "خصم منبع اختباري",
                    Plan4TaxKind.Withholding, 5m,
                    new DateOnly(2026, 1, 1))
            });
            Assert.True(catalog.IsValid,
                string.Join(";", catalog.Errors));

            var doc = Plan4TaxCalculator.CalculateDocument(
                catalog, new DateOnly(2026, 3, 1),
                "VAT-T", 1000m, "WHT-T", 1000m);
            Assert.True(doc.Success, doc.ErrorMessage);
            Assert.Equal(100m, doc.Value!.Vat!.TaxAmount);
            Assert.Equal(1100m, doc.Value.AmountBeforeWithholding);
            Assert.Equal(50m, doc.Value.Withholding!.WithheldAmount);
            Assert.Equal(1050m, doc.Value.NetPayable);

            // بلا نسخة سارية في التاريخ: رفض صريح لا نسبة مخترعة.
            var early = Plan4TaxCalculator.CalculateDocument(
                catalog, new DateOnly(2025, 12, 31), "VAT-T", 1000m);
            Assert.False(early.Success);
            Assert.Equal("code-not-effective", early.ErrorCode);

            var report = Plan4TaxPeriodReportBuilder.Build(
                catalog,
                new List<TaxPeriodEntry>
                {
                    new("E-1", new DateOnly(2026, 3, 2),
                        TaxEntryDirection.VatOutput, "VAT-T", 1000m),
                    new("E-2", new DateOnly(2026, 3, 3),
                        TaxEntryDirection.VatInput, "VAT-T", 400m),
                    new("E-3", new DateOnly(2026, 3, 4),
                        TaxEntryDirection.Withholding, "WHT-T", 1000m),
                    new("E-4", new DateOnly(2026, 2, 1),
                        TaxEntryDirection.VatOutput, "VAT-T", 999m)
                },
                new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31));
            Assert.True(report.IsValid,
                string.Join(";", report.Errors));
            Assert.Equal(3, report.IncludedCount);
            Assert.Equal(1, report.ExcludedOutsidePeriodCount);
            Assert.Equal(60m, report.NetVat);
            Assert.Equal(60m, report.VatPayable);
            Assert.Equal(50m, report.WithholdingTotal);
            Assert.Equal(3, report.Groups.Count);
        }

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
    }
}
