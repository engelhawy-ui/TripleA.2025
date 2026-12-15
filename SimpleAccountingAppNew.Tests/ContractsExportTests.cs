using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Documents;
using SimpleAccountingAppNew.Models;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات إخراج العقود الاحترافية (مرحلة 4): مصدر نص واحد يغذي
    /// الطباعة/المعاينة وWord وPDF بنفس النص، حارس حقول إلزامية يسمي
    /// الناقص ويمنع الإخراج، LRM حول التواريخ/الأرقام/الأكواد، وتفقيط
    /// المبلغ. بيانات اصطناعية فقط، بلا قاعدة حقيقية ولا واجهة.
    /// </summary>
    public class ContractsExportTests
    {
        private const string Lrm = "\u200E";

        private static ProfessionalSupervisionContract ValidSupervision() => new()
        {
            ContractNumber = "SUP-2026-001",
            ContractDate = new DateTime(2026, 12, 13), // الأحد
            Client = new Client
            {
                OwnerName = "مالك تجريبي",
                IDCardNumber = "29001011234567",
                Address = "العاشر من رمضان"
            },
            Engineer = new Engineer { Name = "مهندس تجريبي", Address = "العاشر من رمضان" },
            EngineerLicenseNumber = "12345",
            OfficeName = "مكتب تجريبي للاستشارات الهندسية",
            OfficeAddress = "العاشر من رمضان",
            OfficePhone = "01000000000",
            PlotLocation = "العاشر من رمضان",
            PlotDistrict = "33",
            PlotNeighborhood = "1",
            PlotNumber = "297",
            PlotArea = "276",
            BuildingLicenseNumber = "LIC-99",
            BuildingModel = "نموذج ب",
            ScopeConcreteWorks = true,
            ScopeMasonryWorks = true,
            VisitSchedule = "زيارة أسبوعية وزيارة عند صب كل سقف",
            ContractDuration = "ستة أشهر",
            FeesType = "مبلغ ثابت",
            TotalFees = 5000m,
            PaymentMethod = "تحويل بنكي",
            PaymentSchedule = "دفعة عند التوقيع ودفعة عند الانتهاء",
            Notes = "ملاحظة تجريبية متفق عليها"
        };

        private static ProfessionalLicenseContract ValidLicense() => new()
        {
            ContractNumber = "LIC-2026-004",
            ContractDate = new DateTime(2026, 12, 13),
            Client = new Client { OwnerName = "عميل تجريبي", IDCardNumber = "29001017654321" },
            OfficeName = "مكتب تجريبي للاستشارات الهندسية",
            OfficeAddress = "العاشر من رمضان",
            OfficePhone = "01000000000",
            OfficeTaxNumber = "123-456-789",
            Engineer = new Engineer { Name = "مهندس تجريبي" },
            EngineerPhone = "01111111111",
            EngineerTaxId = "987-654-321",
            EngineerLicenseNumber = "12345",
            PlotLocation = "العاشر من رمضان",
            PlotDistrict = "33",
            PlotNeighborhood = "1",
            PlotNumber = "297",
            PlotArea = "276",
            ServiceBuildingLicense = true,
            ServiceStructuralDesign = true,
            EstimatedDurationDays = 45,
            TotalFees = 12500.50m,
            PaymentMethod = "نقدي",
            HasDownPayment = true,
            DownPaymentAmount = 1000m,
            DownPaymentDate = new DateTime(2026, 12, 14),
            PaymentSchedule = "الباقي عند استلام الترخيص",
            Notes = "ملاحظة تراخيص تجريبية"
        };

        private static string FlowText(IReadOnlyList<ContractParagraph> paragraphs)
        {
            var document = ProfessionalContractDocumentBuilder.ToFlowDocument(paragraphs);
            return string.Join("\n", document.Blocks
                .OfType<Paragraph>()
                .Select(p => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text))));
        }

        // ---------- مصدر واحد: نفس النص حرفيًا في كل صيغة ----------

        [Fact]
        public void Supervision_SingleSource_IdenticalTextForWordPrintAndPdf()
        {
            var paragraphs = ProfessionalContractDocumentBuilder.BuildSupervision(ValidSupervision());
            var source = ProfessionalContractDocumentBuilder.PlainText(paragraphs);

            var wordText = string.Join("\n",
                ProfessionalContractDocumentBuilder.ToWordSpecs(paragraphs).Select(s => s.Text));
            Assert.Equal(source, wordText);
            Assert.Equal(source, FlowText(paragraphs));

            using var stream = new MemoryStream();
            ProfessionalContractDocumentBuilder.WritePdf(paragraphs, stream);
            var bytes = stream.ToArray();
            Assert.True(bytes.Length > 1000);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        }

        [Fact]
        public void License_SingleSource_IdenticalTextForWordAndPrint()
        {
            var paragraphs = ProfessionalContractDocumentBuilder.BuildLicense(ValidLicense());
            var source = ProfessionalContractDocumentBuilder.PlainText(paragraphs);

            var wordText = string.Join("\n",
                ProfessionalContractDocumentBuilder.ToWordSpecs(paragraphs).Select(s => s.Text));
            Assert.Equal(source, wordText);
            Assert.Equal(source, FlowText(paragraphs));

            using var stream = new MemoryStream();
            ProfessionalContractDocumentBuilder.WritePdf(paragraphs, stream);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(stream.ToArray(), 0, 4));
        }

        [Fact]
        public void BuiltContracts_IncludeOfficeVisitsPaymentsAndNotes()
        {
            var supervision = ProfessionalContractDocumentBuilder.PlainText(
                ProfessionalContractDocumentBuilder.BuildSupervision(ValidSupervision()));
            Assert.Contains("مكتب تجريبي للاستشارات الهندسية", supervision);
            Assert.Contains("جدول الزيارات المتفق عليه: زيارة أسبوعية", supervision);
            Assert.Contains("جدول السداد: دفعة عند التوقيع", supervision);
            Assert.Contains("ملاحظة تجريبية متفق عليها", supervision);
            Assert.Contains("☑ أعمال الخرسانات", supervision);

            var license = ProfessionalContractDocumentBuilder.PlainText(
                ProfessionalContractDocumentBuilder.BuildLicense(ValidLicense()));
            Assert.Contains("هاتف المكتب", license);
            Assert.Contains("جدول السداد: الباقي عند استلام الترخيص", license);
            Assert.Contains("الدفعة المقدمة", license);
            Assert.Contains("ملاحظة تراخيص تجريبية", license);
            Assert.Contains("☑ استخراج ترخيص بناء", license);
        }

        [Fact]
        public void OptionalEmptyFields_AreOmittedNotPrintedBlank()
        {
            var contract = ValidSupervision();
            contract.Client!.IDCardNumber = null;
            contract.Client.Address = null;
            contract.BuildingLicenseNumber = string.Empty;
            contract.Notes = string.Empty;
            contract.VisitSchedule = string.Empty;

            var text = ProfessionalContractDocumentBuilder.PlainText(
                ProfessionalContractDocumentBuilder.BuildSupervision(contract));

            Assert.DoesNotContain("رقم قومي", text);
            Assert.DoesNotContain("ترخيص البناء رقم", text);
            Assert.DoesNotContain("ملاحظات إضافية", text);
            // «غير محدد» كقيمة نائبة مستقلة فقط: نص العقد الشرعي فيه
            // «أعمال أخرى غير محددة بهذا العقد» فالبحث النصي المجرد
            // كان يلتقطها ويفشل رغم عدم وجود أي حقل ناقص مطبوع
            Assert.False(Regex.IsMatch(text, "غير محدد(?!ة)"),
                "ظهرت قيمة نائبة «غير محدد» في نص العقد");
            Assert.DoesNotContain("بدون اسم", text);
        }

        // ---------- حارس الحقول الإلزامية ----------

        [Fact]
        public void Guard_ValidContracts_HaveNoMissingFields()
        {
            Assert.Empty(ProfessionalContractDocumentBuilder.MissingSupervisionFields(ValidSupervision()));
            Assert.Empty(ProfessionalContractDocumentBuilder.MissingLicenseFields(ValidLicense()));
        }

        [Fact]
        public void Guard_Supervision_NamesEveryMissingEssentialField()
        {
            var contract = new ProfessionalSupervisionContract
            {
                ContractDate = default,
                FeesType = "مبلغ ثابت",
                TotalFees = null
            };

            var missing = ProfessionalContractDocumentBuilder.MissingSupervisionFields(contract);

            Assert.Contains("رقم العقد", missing);
            Assert.Contains("تاريخ العقد", missing);
            Assert.Contains("اسم المالك", missing);
            Assert.Contains("اسم المهندس", missing);
            Assert.Contains("موقع العقار", missing);
            Assert.Contains("نطاق الإشراف (بند واحد على الأقل)", missing);
            Assert.Contains("إجمالي الأتعاب", missing);
        }

        [Fact]
        public void Guard_SupervisionPercentage_RequiresPercentageAndBasis()
        {
            var contract = ValidSupervision();
            contract.FeesType = "نسبة مئوية";
            contract.TotalFees = null;
            contract.FeesPercentage = 0;
            contract.FeeBasisDescription = string.Empty;

            var missing = ProfessionalContractDocumentBuilder.MissingSupervisionFields(contract);

            Assert.Contains("نسبة الأتعاب", missing);
            Assert.Contains("أساس احتساب نسبة الأتعاب", missing);
            Assert.DoesNotContain("إجمالي الأتعاب", missing);
        }

        [Fact]
        public void Guard_License_NamesMissingOfficeServicesAndFees()
        {
            var contract = ValidLicense();
            contract.OfficeName = string.Empty;
            contract.ServiceBuildingLicense = false;
            contract.ServiceStructuralDesign = false;
            contract.TotalFees = 0;

            var missing = ProfessionalContractDocumentBuilder.MissingLicenseFields(contract);

            Assert.Contains("اسم المكتب الهندسي", missing);
            Assert.Contains("الخدمات المطلوبة (خدمة واحدة على الأقل)", missing);
            Assert.Contains("إجمالي الأتعاب", missing);
        }

        // ---------- ديباجة مملوءة وLRM ----------

        [Fact]
        public void Preamble_CarriesActualWeekdayAndDate_NoBlankDots()
        {
            var text = ProfessionalContractDocumentBuilder.PlainText(
                ProfessionalContractDocumentBuilder.BuildSupervision(ValidSupervision()));

            // تاريخ العقد yyyy-MM-dd منذ v02.16.02 (قصدًا)، محاط بـLRM
            Assert.Contains($"إنه في يوم الأحد الموافق {Lrm}2026-12-13{Lrm} تم الاتفاق بين:", text);
            Assert.DoesNotContain("................ الموافق", text);
            Assert.DoesNotContain("../../", text);
        }

        [Fact]
        public void LtrTokens_WrappedWithLrm_DateAmountCodeAndId()
        {
            var text = ProfessionalContractDocumentBuilder.PlainText(
                ProfessionalContractDocumentBuilder.BuildLicense(ValidLicense()));

            Assert.Contains($"{Lrm}LIC-2026-004{Lrm}", text);       // كود العقد
            Assert.Contains($"{Lrm}2026-12-13{Lrm}", text);          // التاريخ
            Assert.Contains($"{Lrm}12,500.50{Lrm}", text);           // المبلغ
            Assert.Contains($"{Lrm}29001017654321{Lrm}", text);      // الرقم القومي
            Assert.Contains($"{Lrm}297{Lrm}", text);                 // رقم القطعة
        }

        [Fact]
        public void Ltr_ArabicOrEmptyValues_PassThroughOrNull()
        {
            Assert.Null(ProfessionalContractDocumentBuilder.Ltr(null));
            Assert.Null(ProfessionalContractDocumentBuilder.Ltr("  "));
            Assert.Equal("العاشر من رمضان", ProfessionalContractDocumentBuilder.Ltr("العاشر من رمضان"));
            Assert.Equal($"{Lrm}01000000000{Lrm}", ProfessionalContractDocumentBuilder.Ltr("01000000000"));
        }

        // ---------- التفقيط ----------

        [Theory]
        [InlineData(0, "صفر جنيه مصري")]
        [InlineData(1, "جنيه مصري واحد")]
        [InlineData(2, "جنيهان مصريان")]
        [InlineData(5, "خمسة جنيهات مصرية")]
        [InlineData(10, "عشرة جنيهات مصرية")]
        [InlineData(11, "أحد عشر جنيهًا مصريًا")]
        [InlineData(21, "واحد وعشرون جنيهًا مصريًا")]
        [InlineData(100, "مائة جنيه مصري")]
        [InlineData(5000, "خمسة آلاف جنيه مصري")]
        [InlineData(10000, "عشرة آلاف جنيه مصري")]
        [InlineData(12500, "اثنا عشر ألفًا وخمسمائة جنيه مصري")]
        [InlineData(100000, "مائة ألف جنيه مصري")]
        [InlineData(101000, "مائة وألف جنيه مصري")]
        [InlineData(102000, "مائة وألفان جنيه مصري")]
        [InlineData(1000000, "مليون جنيه مصري")]
        [InlineData(2500000, "مليونان وخمسمائة ألف جنيه مصري")]
        public void AmountInWords_Pounds(decimal amount, string expected) =>
            Assert.Equal(expected, ProfessionalContractDocumentBuilder.AmountInWords(amount));

        [Theory]
        [InlineData(12500.50, "اثنا عشر ألفًا وخمسمائة جنيه مصري وخمسون قرشًا")]
        [InlineData(100.01, "مائة جنيه مصري وقرش واحد")]
        [InlineData(100.10, "مائة جنيه مصري وعشرة قروش")]
        [InlineData(100.25, "مائة جنيه مصري وخمسة وعشرون قرشًا")]
        public void AmountInWords_WithPiasters(decimal amount, string expected) =>
            Assert.Equal(expected, ProfessionalContractDocumentBuilder.AmountInWords(amount));

        [Fact]
        public void AmountInWords_Negative_Throws() =>
            Assert.Throws<ArgumentOutOfRangeException>(
                () => ProfessionalContractDocumentBuilder.AmountInWords(-1m));

        [Fact]
        public void AmountInWords_TrillionOrMore_ThrowsInsteadOfCrashing() =>
            Assert.Throws<ArgumentOutOfRangeException>(
                () => ProfessionalContractDocumentBuilder.AmountInWords(1_000_000_000_000m));

        [Fact]
        public void FeesParagraph_CarriesAmountAndTafqeet()
        {
            var text = ProfessionalContractDocumentBuilder.PlainText(
                ProfessionalContractDocumentBuilder.BuildSupervision(ValidSupervision()));

            Assert.Contains(
                $"مبلغ وقدره {Lrm}5,000.00{Lrm} جنيه مصري (خمسة آلاف جنيه مصري) فقط لا غير",
                text);
        }
    }
}
