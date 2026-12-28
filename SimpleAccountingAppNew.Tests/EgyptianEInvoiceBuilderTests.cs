using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SimpleAccountingAppNew.Services.EInvoice;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// أساس الفاتورة الإلكترونية المصرية ETA: حساب decimal
    /// بقرشين، تحقق عربي صريح، وبنية مستند غير موقّع وغير مرسَل.
    /// أرقام ضريبية/قومية هنا تجريبية للاختبار فقط لا تخص أحدًا.
    /// </summary>
    public class EgyptianEInvoiceBuilderTests
    {
        private static EgyptianEInvoiceInput ValidInput() => new()
        {
            Issuer = new EgyptianEInvoiceParty
            {
                Type = "B",
                Id = "123456789",
                Name = "مكتب تجريبي للاستشارات",
                Governorate = "الشرقية",
                City = "العاشر من رمضان",
                Street = "شارع تجريبي"
            },
            Receiver = new EgyptianEInvoiceParty
            {
                Type = "B",
                Id = "987654321",
                Name = "شركة مستقبِلة تجريبية",
                Governorate = "القاهرة",
                City = "مدينة نصر",
                Street = "شارع آخر"
            },
            DateTimeIssued = new DateTimeOffset(
                2026, 12, 26, 19, 30, 0, TimeSpan.FromHours(2)),
            Lines = new List<EgyptianEInvoiceLineInput>
            {
                new()
                {
                    Description = "أتعاب إشراف",
                    ItemCode = "TEST-001",
                    Quantity = 2m,
                    UnitPrice = 100m,
                    VatRatePercent = 14m
                }
            }
        };

        [Fact]
        public void Build_CalculatesTotalsAndTax_RoundedToPiasters()
        {
            var input = ValidInput();
            // سطر ثانٍ بنصف قرش: 3 × 33.335 = 100.005 تُقرَّب 100.01
            input.Lines!.Add(new EgyptianEInvoiceLineInput
            {
                Description = "مراجعة رسومات",
                ItemCode = "TEST-002",
                Quantity = 3m,
                UnitPrice = 33.335m,
                VatRatePercent = 14m
            });

            var result = EgyptianEInvoiceBuilder.Build(input);

            Assert.Equal(200.00m, result.Lines[0].SalesTotal);
            Assert.Equal(28.00m, result.Lines[0].TaxAmount);
            Assert.Equal(228.00m, result.Lines[0].LineTotal);
            Assert.Equal(100.01m, result.Lines[1].SalesTotal);
            // ضريبة السطر الثاني على المقرَّب: 100.01 × 14% = 14.0014
            Assert.Equal(14.00m, result.Lines[1].TaxAmount);
            Assert.Equal(114.01m, result.Lines[1].LineTotal);

            Assert.Equal(300.01m, result.TotalSalesAmount);
            Assert.Equal(0m, result.TotalDiscountAmount);
            Assert.Equal(300.01m, result.NetAmount);
            Assert.Equal(42.00m, result.TotalTaxAmount);
            Assert.Equal(342.01m, result.TotalAmount);
        }

        [Fact]
        public void Build_ZeroVatRate_NoTax()
        {
            var input = ValidInput();
            input.Lines![0].VatRatePercent = 0m;

            var result = EgyptianEInvoiceBuilder.Build(input);

            Assert.Equal(200m, result.TotalSalesAmount);
            Assert.Equal(0m, result.TotalTaxAmount);
            Assert.Equal(200m, result.TotalAmount);
        }

        [Fact]
        public void Build_JsonHasEtaDocumentStructure_UnsignedUnsubmitted()
        {
            var input = ValidInput();
            input.InternalId = "INV-TEST-1";

            var result = EgyptianEInvoiceBuilder.Build(input);

            Assert.False(result.IsSigned);
            Assert.False(result.IsSubmitted);

            using var doc = JsonDocument.Parse(result.Json);
            var root = doc.RootElement;

            Assert.Equal("I", root.GetProperty("documentType").GetString());
            Assert.Equal("1.0",
                root.GetProperty("documentTypeVersion").GetString());
            // 19:30 بتوقيت +02 تتحول إلى 17:30 UTC بصيغة ETA
            Assert.Equal("2026-12-26T17:30:00Z",
                root.GetProperty("dateTimeIssued").GetString());
            Assert.Equal("INV-TEST-1",
                root.GetProperty("internalID").GetString());
            // كود النشاط لا يُخترع: غائب ما لم يزوّده المستدعي
            Assert.False(root.TryGetProperty(
                "taxpayerActivityCode", out _));

            var issuer = root.GetProperty("issuer");
            Assert.Equal("B", issuer.GetProperty("type").GetString());
            Assert.Equal("123456789",
                issuer.GetProperty("id").GetString());
            Assert.Equal("مكتب تجريبي للاستشارات",
                issuer.GetProperty("name").GetString());
            var issuerAddress = issuer.GetProperty("address");
            Assert.Equal("EG",
                issuerAddress.GetProperty("country").GetString());
            // مفتاح ETA نفسه governate
            Assert.Equal("الشرقية",
                issuerAddress.GetProperty("governate").GetString());
            Assert.Equal("العاشر من رمضان",
                issuerAddress.GetProperty("regionCity").GetString());
            Assert.Equal("شارع تجريبي",
                issuerAddress.GetProperty("street").GetString());

            var receiver = root.GetProperty("receiver");
            Assert.Equal("987654321",
                receiver.GetProperty("id").GetString());

            var lines = root.GetProperty("invoiceLines");
            Assert.Equal(1, lines.GetArrayLength());
            var line = lines[0];
            Assert.Equal("أتعاب إشراف",
                line.GetProperty("description").GetString());
            Assert.Equal("TEST-001",
                line.GetProperty("itemCode").GetString());
            Assert.Equal(2m, line.GetProperty("quantity").GetDecimal());
            Assert.Equal(200m,
                line.GetProperty("salesTotal").GetDecimal());
            Assert.Equal(200m, line.GetProperty("netTotal").GetDecimal());
            Assert.Equal(228m, line.GetProperty("total").GetDecimal());
            var unitValue = line.GetProperty("unitValue");
            Assert.Equal("EGP",
                unitValue.GetProperty("currencySold").GetString());
            Assert.Equal(100m,
                unitValue.GetProperty("amountEGP").GetDecimal());
            var taxable = line.GetProperty("taxableItems")[0];
            Assert.Equal("T1", taxable.GetProperty("taxType").GetString());
            Assert.Equal(28m, taxable.GetProperty("amount").GetDecimal());
            Assert.Equal(14m, taxable.GetProperty("rate").GetDecimal());

            Assert.Equal(200m,
                root.GetProperty("totalSalesAmount").GetDecimal());
            Assert.Equal(0m,
                root.GetProperty("totalDiscountAmount").GetDecimal());
            Assert.Equal(200m, root.GetProperty("netAmount").GetDecimal());
            Assert.Equal(228m, root.GetProperty("totalAmount").GetDecimal());
            var taxTotal = root.GetProperty("taxTotals")[0];
            Assert.Equal("T1", taxTotal.GetProperty("taxType").GetString());
            Assert.Equal(28m, taxTotal.GetProperty("amount").GetDecimal());

            // توقيع فارغ صريح: غير موقّع وغير مرسَل
            var signature = root.GetProperty("signatures")[0];
            Assert.Equal("I",
                signature.GetProperty("signatureType").GetString());
            Assert.Equal(string.Empty,
                signature.GetProperty("value").GetString());
        }

        [Fact]
        public void Build_ActivityCodeIncludedOnlyWhenSupplied()
        {
            var input = ValidInput();
            input.TaxpayerActivityCode = "1234";

            var result = EgyptianEInvoiceBuilder.Build(input);

            using var doc = JsonDocument.Parse(result.Json);
            Assert.Equal("1234", doc.RootElement
                .GetProperty("taxpayerActivityCode").GetString());
        }

        [Theory]
        [InlineData("12345678")]    // 8 أرقام
        [InlineData("1234567890")]  // 10 أرقام
        [InlineData("12345678A")]   // حرف
        [InlineData("")]
        public void Validate_IssuerTaxIdMustBeNineDigits(string issuerId)
        {
            var input = ValidInput();
            input.Issuer!.Id = issuerId;

            var errors = EgyptianEInvoiceBuilder.Validate(input);

            Assert.Contains(errors,
                e => e.Contains("الرقم الضريبي للمصدّر")
                     && e.Contains("9 أرقام"));
            var ex = Assert.Throws<EgyptianEInvoiceValidationException>(
                () => EgyptianEInvoiceBuilder.Build(input));
            Assert.Equal(errors, ex.Errors);
        }

        [Fact]
        public void Validate_ReceiverIdDependsOnType()
        {
            // شخص برقم قومي 14 رقمًا: صالح
            var person = ValidInput();
            person.Receiver!.Type = "P";
            person.Receiver.Id = "12345678901234";
            Assert.Empty(EgyptianEInvoiceBuilder.Validate(person));

            // شخص برقم ضريبي 9 أرقام: مرفوض
            person.Receiver.Id = "123456789";
            Assert.Contains(EgyptianEInvoiceBuilder.Validate(person),
                e => e.Contains("الرقم القومي") && e.Contains("14"));

            // أجنبي برقم هوية نصي: صالح، وفارغ: مرفوض
            var foreigner = ValidInput();
            foreigner.Receiver!.Type = "F";
            foreigner.Receiver.Id = "P1234567";
            Assert.Empty(EgyptianEInvoiceBuilder.Validate(foreigner));
            foreigner.Receiver.Id = "  ";
            Assert.Contains(EgyptianEInvoiceBuilder.Validate(foreigner),
                e => e.Contains("الأجنبي"));

            // نوع غير معروف: مرفوض
            var unknown = ValidInput();
            unknown.Receiver!.Type = "X";
            Assert.Contains(EgyptianEInvoiceBuilder.Validate(unknown),
                e => e.Contains("نوع المستقبِل"));
        }

        [Fact]
        public void Validate_EmptyLinesRejected()
        {
            var noLines = ValidInput();
            noLines.Lines = new List<EgyptianEInvoiceLineInput>();
            Assert.Contains(EgyptianEInvoiceBuilder.Validate(noLines),
                e => e.Contains("بلا سطور"));

            var nullLines = ValidInput();
            nullLines.Lines = null;
            Assert.Contains(EgyptianEInvoiceBuilder.Validate(nullLines),
                e => e.Contains("بلا سطور"));

            var nullEntry = ValidInput();
            nullEntry.Lines = new List<EgyptianEInvoiceLineInput> { null! };
            Assert.Contains(EgyptianEInvoiceBuilder.Validate(nullEntry),
                e => e.Contains("السطر 1 فارغ"));
        }

        [Theory]
        [InlineData(0, 100)]
        [InlineData(-1, 100)]
        [InlineData(1, 0)]
        [InlineData(1, -50)]
        public void Validate_QuantityAndPriceMustBePositive(
            double quantity, double unitPrice)
        {
            var input = ValidInput();
            input.Lines![0].Quantity = (decimal)quantity;
            input.Lines[0].UnitPrice = (decimal)unitPrice;

            var errors = EgyptianEInvoiceBuilder.Validate(input);

            Assert.Contains(errors, e => e.Contains("أكبر من صفر"));
            Assert.Throws<EgyptianEInvoiceValidationException>(
                () => EgyptianEInvoiceBuilder.Build(input));
        }

        [Fact]
        public void Validate_BlankFieldsAndBadVatAndMissingDate()
        {
            var input = ValidInput();
            input.Issuer!.Name = " ";
            input.Receiver!.Governorate = string.Empty;
            input.Receiver.City = string.Empty;
            input.Receiver.Street = string.Empty;
            input.DateTimeIssued = default;
            input.Lines![0].Description = string.Empty;
            input.Lines[0].ItemCode = string.Empty;
            input.Lines[0].VatRatePercent = 140m;

            var errors = EgyptianEInvoiceBuilder.Validate(input);

            // كل الأخطاء تُجمع مرة واحدة برسائل عربية، لا أول خطأ فقط
            Assert.True(errors.Count >= 8);
            Assert.Contains(errors, e => e.Contains("اسم المصدّر"));
            Assert.Contains(errors, e => e.Contains("محافظة"));
            Assert.Contains(errors, e => e.Contains("مدينة"));
            Assert.Contains(errors, e => e.Contains("شارع"));
            Assert.Contains(errors, e => e.Contains("تاريخ ووقت إصدار"));
            Assert.Contains(errors, e => e.Contains("وصف السطر 1"));
            Assert.Contains(errors, e => e.Contains("كود صنف السطر 1"));
            Assert.Contains(errors,
                e => e.Contains("نسبة ضريبة القيمة المضافة"));
        }

        [Fact]
        public void Validate_NullInputAndMissingParties()
        {
            Assert.Contains(
                EgyptianEInvoiceBuilder.Validate(null),
                e => e.Contains("غير موجودة"));

            var input = ValidInput();
            input.Issuer = null;
            input.Receiver = null;
            var errors = EgyptianEInvoiceBuilder.Validate(input);
            Assert.Contains(errors, e => e.Contains("بيانات المصدّر"));
            Assert.Contains(errors, e => e.Contains("بيانات المستقبِل"));
        }

        [Fact]
        public void Build_MixedVatRates_TaxTotalsSumRoundedLines()
        {
            var input = ValidInput();
            input.Lines = new List<EgyptianEInvoiceLineInput>
            {
                new()
                {
                    Description = "بند خاضع",
                    ItemCode = "TEST-010",
                    Quantity = 1m,
                    UnitPrice = 1000m,
                    VatRatePercent = 14m
                },
                new()
                {
                    Description = "بند بنسبة مخفضة",
                    ItemCode = "TEST-011",
                    Quantity = 1m,
                    UnitPrice = 1000m,
                    VatRatePercent = 5m
                }
            };

            var result = EgyptianEInvoiceBuilder.Build(input);

            Assert.Equal(2000m, result.TotalSalesAmount);
            Assert.Equal(190m, result.TotalTaxAmount);
            Assert.Equal(2190m, result.TotalAmount);
            Assert.Equal(result.Lines.Sum(l => l.TaxAmount),
                result.TotalTaxAmount);
            Assert.Equal(result.Lines.Sum(l => l.LineTotal),
                result.TotalAmount);
        }
    }
}
