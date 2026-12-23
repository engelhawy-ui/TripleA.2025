using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// قراءة فواتير الموردين بالتصوير (بند 2): تحليل نص OCR محلي
    /// على نصوص اصطناعية فقط. الاقتراحات لا تُحفظ أبدًا من هنا؛
    /// الصفحة تعبّئ النموذج والتحذيرات والحفظ بيد المستخدم.
    /// </summary>
    public class SupplierInvoiceOcrTests
    {
        private static readonly DateTime Today = new(2026, 12, 23);

        private static readonly List<(int, string)> Suppliers = new()
        {
            (1, "شركة النور لمواد البناء"),
            (2, "محل السلام للدهانات"),
            (3, "ABC Trading")
        };

        [Fact]
        public void ArabicInvoice_ExtractsSupplierDateTotalAndItems()
        {
            var s = SupplierInvoiceOcrLogic.Parse(
                "شركة النور لمواد البناء\n" +
                "فاتورة رقم 4521\n" +
                "التاريخ: 20/12/2026\n" +
                "أسمنت بورتلاندي 10 شيكارة 350 3500\n" +
                "حديد تسليح 2 طن 45000 90000\n" +
                "الإجمالي 93500 جنيه",
                Suppliers, Today);

            Assert.Equal(1, s.MatchedSupplierId);
            Assert.Equal(OcrConfidence.Likely, s.SupplierConfidence);
            Assert.Equal("4521", s.SupplierInvoiceNumber);
            Assert.Equal(new DateTime(2026, 12, 20), s.InvoiceDate);
            Assert.False(s.DateAmbiguous);
            Assert.Equal(93500m, s.TotalAmount);
            Assert.Equal(2, s.Items.Count);
            Assert.Equal(10m, s.Items[0].Quantity);
            Assert.Equal(350m, s.Items[0].UnitPrice);
            Assert.Equal("شيكارة", s.Items[0].Unit);
            Assert.Equal(2m, s.Items[1].Quantity);
            Assert.Equal(45000m, s.Items[1].UnitPrice);
            Assert.Equal(93500m, s.ItemsSum);
            Assert.DoesNotContain(s.Warnings, w => w.Contains("لا يطابق"));
        }

        [Fact]
        public void ArabicIndicDigits_AndAmbiguousDate_AreHandledAndFlagged()
        {
            var s = SupplierInvoiceOcrLogic.Parse(
                "محل السلام للدهانات\n" +
                "التاريخ ٠٥/٠٦/٢٠٢٦\n" +
                "رمل مغسول ٥ متر ٥٠٠ ٢٥٠٠\n" +
                "الإجمالي ٢٬٥٠٠",
                Suppliers, Today);

            Assert.Equal(2, s.MatchedSupplierId);
            Assert.Equal(new DateTime(2026, 6, 5), s.InvoiceDate);
            Assert.True(s.DateAmbiguous);
            Assert.Contains(s.Warnings, w => w.Contains("تبديل اليوم والشهر"));
            Assert.Equal(2500m, s.TotalAmount);
            Assert.Single(s.Items);
            Assert.Equal(5m, s.Items[0].Quantity);
            Assert.Equal(500m, s.Items[0].UnitPrice);
        }

        [Fact]
        public void UnknownSupplier_GivesHintAndPhoneTaxLinesAreNotItems()
        {
            var s = SupplierInvoiceOcrLogic.Parse(
                "محل الأمانة للدهانات\n" +
                "تليفون 01001234567\n" +
                "الرقم الضريبي 123456789\n" +
                "التاريخ: 01/12/2026\n" +
                "دهان بلاستيك 4 علبة 600 2400\n" +
                "المطلوب سداده 2400",
                Suppliers, Today);

            Assert.Null(s.MatchedSupplierId);
            Assert.Contains("الأمانة", s.SupplierNameHint);
            Assert.Contains(s.Warnings, w => w.Contains("لم يُطابَق المورد"));
            Assert.Single(s.Items);
            Assert.Equal(2400m, s.TotalAmount);
        }

        [Fact]
        public void AmbiguousSupplier_IsNotAutoSelected()
        {
            var suppliers = new List<(int, string)>
            {
                (1, "النور للبناء"),
                (2, "النور للتجارة")
            };
            var s = SupplierInvoiceOcrLogic.Parse(
                "النور للبناء والنور للتجارة\n" +
                "التاريخ: 20/12/2026\n" +
                "أسمنت 1 شيكارة 350 350\n" +
                "الإجمالي 350",
                suppliers, Today);

            Assert.Null(s.MatchedSupplierId);
            Assert.Equal(OcrConfidence.Uncertain, s.SupplierConfidence);
            Assert.Contains(s.Warnings, w => w.Contains("المورد غير مؤكد"));
        }

        [Fact]
        public void GrandTotalWinsOverSubtotal_AndTaxIsFlagged()
        {
            var s = SupplierInvoiceOcrLogic.Parse(
                "شركة النور لمواد البناء\n" +
                "التاريخ: 20/12/2026\n" +
                "طوب أحمر 1000 عدد 10 10000\n" +
                "الإجمالي قبل الضريبة 10000\n" +
                "ضريبة القيمة المضافة 1400\n" +
                "الإجمالي 11400",
                Suppliers, Today);

            Assert.Equal(11400m, s.TotalAmount);
            Assert.Contains(s.Warnings, w => w.Contains("ضريبة"));
            Assert.Contains(s.Warnings, w => w.Contains("لا يطابق"));
        }

        [Fact]
        public void DiscountAndItemsMismatch_AreFlagged()
        {
            var s = SupplierInvoiceOcrLogic.Parse(
                "شركة النور لمواد البناء\n" +
                "التاريخ: 20/12/2026\n" +
                "أسمنت 10 شيكارة 350 3500\n" +
                "خصم 500\n" +
                "الإجمالي 3000",
                Suppliers, Today);

            Assert.Equal(3000m, s.TotalAmount);
            Assert.Contains(s.Warnings, w => w.Contains("خصم"));
            Assert.Contains(s.Warnings, w => w.Contains("لا يطابق"));
        }

        [Fact]
        public void TwoNumberItem_IsUncertainAndFlagged()
        {
            var s = SupplierInvoiceOcrLogic.Parse(
                "شركة النور لمواد البناء\n" +
                "التاريخ: 20/12/2026\n" +
                "رمل 5 2500\n" +
                "الإجمالي 12500",
                Suppliers, Today);

            Assert.Single(s.Items);
            Assert.True(s.Items[0].Uncertain);
            Assert.Contains(s.Warnings, w => w.Contains("برقمين فقط"));
        }

        [Fact]
        public void EnglishInvoice_ExtractsFields()
        {
            var s = SupplierInvoiceOcrLogic.Parse(
                "ABC Trading\n" +
                "Invoice No INV-88\n" +
                "Date: 2026-12-01\n" +
                "Cement bags 20 300 6000\n" +
                "Total 6,000.00",
                Suppliers, Today);

            Assert.Equal(3, s.MatchedSupplierId);
            Assert.Equal("INV-88", s.SupplierInvoiceNumber);
            Assert.Equal(new DateTime(2026, 12, 1), s.InvoiceDate);
            Assert.Equal(6000m, s.TotalAmount);
            Assert.Single(s.Items);
            Assert.Equal(20m, s.Items[0].Quantity);
            Assert.Equal(300m, s.Items[0].UnitPrice);
        }

        [Fact]
        public void ArabicMonthNameDate_IsParsed()
        {
            var s = SupplierInvoiceOcrLogic.Parse(
                "شركة النور لمواد البناء\n" +
                "التاريخ: 5 يناير 2026\n" +
                "أسمنت 1 شيكارة 350 350\n" +
                "الإجمالي 350",
                Suppliers, Today);

            Assert.Equal(new DateTime(2026, 1, 5), s.InvoiceDate);
        }

        [Fact]
        public void EmptyText_WarnsAndSuggestsNothing()
        {
            var s = SupplierInvoiceOcrLogic.Parse("", Suppliers, Today);
            Assert.Null(s.MatchedSupplierId);
            Assert.Null(s.InvoiceDate);
            Assert.Null(s.TotalAmount);
            Assert.Empty(s.Items);
            Assert.NotEmpty(s.Warnings);
        }

        [Fact]
        public void ItemWithSpecificationNumber_UsesConsistentTriple()
        {
            // «12 مم» مواصفة لا كمية؛ الثلاثية المتسقة 2 × 45000 = 90000
            var s = SupplierInvoiceOcrLogic.Parse(
                "شركة النور لمواد البناء\n" +
                "التاريخ: 20/12/2026\n" +
                "حديد تسليح 12 مم 2 طن 45000 90000\n" +
                "الإجمالي 90000",
                Suppliers, Today);

            Assert.Single(s.Items);
            Assert.Equal(2m, s.Items[0].Quantity);
            Assert.Equal(45000m, s.Items[0].UnitPrice);
            Assert.False(s.Items[0].Uncertain);
        }
    }
}
