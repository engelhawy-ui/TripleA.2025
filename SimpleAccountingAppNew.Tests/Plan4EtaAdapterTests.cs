using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Plan4.Eta;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 4: محول فواتير الشراء القائمة إلى مسودات ETA —
    /// المورد مصدّرًا والمكتب مستقبِلًا، بلا توقيع وبلا إرسال،
    /// وبلا اختراع أكواد أصناف أو نسب ضريبة أو عناوين، وبمطابقة
    /// إجمالي صارمة مع إجمالي الفاتورة المسجل.
    /// كل الأسماء والأرقام هنا تجريبية للاختبار فقط.
    /// </summary>
    public class Plan4EtaAdapterTests
    {
        private static readonly DateTime InvoiceDay =
            new DateTime(2026, 12, 20);

        // بندا الفاتورة القياسية: 2×500 + 1×250 = 1250 قبل
        // الضريبة، وبنسبة مؤكدة 14% يصير الإجمالي 1425.00.
        private static PurchaseInvoice Invoice(
            int id = 7,
            decimal total = 1425.00m,
            string number = "SUP-100") =>
            new PurchaseInvoice
            {
                ID = id,
                InvoiceNumber = number,
                InvoiceDate = InvoiceDay,
                SupplierOrContractorId = 3,
                SupplierOrContractor = new SupplierOrContractor
                {
                    ID = 3,
                    Name = "مورد تجريبي",
                    Type = "مورد",
                    // فواصل مسجلة: تُنزع ولا يُكمل الرقم.
                    TaxNumber = "123-456-789"
                },
                TotalAmount = total,
                Items = new List<PurchaseInvoiceItem>
                {
                    new PurchaseInvoiceItem
                    {
                        ID = 11,
                        ItemDescription = "أسمنت تجريبي",
                        Quantity = 2m,
                        UnitPrice = 500m
                    },
                    new PurchaseInvoiceItem
                    {
                        ID = 12,
                        ItemDescription = "رمل تجريبي",
                        Quantity = 1m,
                        UnitPrice = 250m
                    }
                }
            };

        private static EtaInvoiceAdapterOptions Options(
            IReadOnlyList<EtaAdapterLineMapping>? lines = null,
            EtaAdapterParty? issuer = null,
            EtaAdapterParty? receiver = null,
            DateTimeOffset? issuedAt = null,
            string? internalId = null) =>
            new EtaInvoiceAdapterOptions
            {
                // الاسم والرقم فارغان عمدًا: يرجعان للمورد المسجل،
                // والعنوان المقسّم وحده من المستدعي.
                Issuer = issuer ?? new EtaAdapterParty(
                    null, null, "الشرقية", "العاشر من رمضان", "شارع تجريبي"),
                Receiver = receiver ?? new EtaAdapterParty(
                    "مكتب تجريبي", "987654321",
                    "الشرقية", "العاشر من رمضان", "شارع المكتب"),
                Lines = lines ?? new[]
                {
                    new EtaAdapterLineMapping("EG-TEST-1", 14m),
                    new EtaAdapterLineMapping("EG-TEST-2", 14m)
                },
                IssuedAt = issuedAt ?? new DateTimeOffset(
                    2026, 12, 20, 10, 30, 0, TimeSpan.FromHours(2)),
                InternalId = internalId
            };

        private static bool HasCode(
            EtaInvoiceAdapterResult result, string code) =>
            result.Errors.Any(e => e.Code == code);

        [Fact]
        public void Convert_ExistingInvoice_BecomesUnsignedUnsentDraft()
        {
            var invoice = Invoice();

            var result = EtaInvoiceAdapter.Convert(invoice, Options());

            Assert.True(result.Success);
            Assert.Empty(result.Errors);
            var draft = result.Draft!;
            Assert.Equal(7, draft.SourceInvoiceId);
            Assert.Equal("SUP-100", draft.SourceInvoiceNumber);
            Assert.Equal("PI-7", draft.InternalId);
            Assert.False(draft.IsSigned);
            Assert.False(draft.IsSubmitted);
            Assert.Contains("غير مرسلة", draft.Warning);

            // المورد مصدّرًا برقمه المنزوع الفواصل، والمكتب مستقبِلًا.
            Assert.Equal("B", draft.Input.Issuer!.Type);
            Assert.Equal("123456789", draft.Input.Issuer.Id);
            Assert.Equal("مورد تجريبي", draft.Input.Issuer.Name);
            Assert.Equal("987654321", draft.Input.Receiver!.Id);
            Assert.Equal(2, draft.Input.Lines!.Count);

            Assert.Equal(1250.00m, draft.Built.TotalSalesAmount);
            Assert.Equal(175.00m, draft.Built.TotalTaxAmount);
            Assert.Equal(1425.00m, draft.Built.TotalAmount);
            Assert.Contains("\"internalID\": \"PI-7\"", draft.Built.Json);
            Assert.Contains("\"value\": \"\"", draft.Built.Json);

            // مستند دورة الحياة مسودة ببصمة حمولة JSON نفسها.
            Assert.Equal(EtaDocumentStatus.Draft, draft.Document.Status);
            Assert.Equal(EtaDocumentKind.Invoice, draft.Document.Kind);
            Assert.Equal(1425.00m, draft.Document.TotalAmount);
            Assert.Equal(0, draft.Document.SubmissionAttempts);
            Assert.Null(draft.Document.SignatureReference);
            Assert.Null(draft.Document.SubmissionReference);
            using (var sha = SHA256.Create())
            {
                string expected = string.Concat(
                    sha.ComputeHash(Encoding.UTF8.GetBytes(draft.Built.Json))
                        .Select(b => b.ToString("x2")));
                Assert.Equal(expected, draft.Document.PayloadHash);
            }

            // الفاتورة القائمة لم تُمسّ.
            Assert.Equal(1425.00m, invoice.TotalAmount);
            Assert.Equal(2, invoice.Items.Count);
            Assert.Equal("123-456-789",
                invoice.SupplierOrContractor!.TaxNumber);
        }

        [Fact]
        public void Convert_ExplicitZeroVat_IsAllowedAndReconciles()
        {
            var result = EtaInvoiceAdapter.Convert(
                Invoice(total: 1250.00m),
                Options(lines: new[]
                {
                    new EtaAdapterLineMapping("EG-TEST-1", 0m),
                    new EtaAdapterLineMapping("EG-TEST-2", 0m)
                }));

            Assert.True(result.Success);
            Assert.Equal(0m, result.Draft!.Built.TotalTaxAmount);
            Assert.Equal(1250.00m, result.Draft.Built.TotalAmount);
        }

        [Fact]
        public void Convert_MissingItemCodeOrVatRate_FailsWithoutDraft()
        {
            var result = EtaInvoiceAdapter.Convert(
                Invoice(),
                Options(lines: new[]
                {
                    new EtaAdapterLineMapping(null, 14m),
                    new EtaAdapterLineMapping("EG-TEST-2", null)
                }));

            Assert.False(result.Success);
            Assert.Null(result.Draft);
            Assert.True(HasCode(result, "eta.adapter.item_code_required"));
            Assert.True(HasCode(result, "eta.adapter.vat_rate_required"));
        }

        [Fact]
        public void Convert_LineMappingCountMismatch_FailsWithoutDraft()
        {
            var result = EtaInvoiceAdapter.Convert(
                Invoice(),
                Options(lines: new[]
                {
                    new EtaAdapterLineMapping("EG-TEST-1", 14m)
                }));

            Assert.False(result.Success);
            Assert.Null(result.Draft);
            Assert.True(HasCode(
                result, "eta.adapter.line_mappings_mismatch"));
        }

        [Fact]
        public void Convert_TotalMismatch_FailsAndExposesNoDraft()
        {
            // إجمالي مسجل لا يساوي المحسوب شاملًا الضريبة: قد تكون
            // الأسعار شاملة الضريبة أصلًا، فلا تعديل صامتًا.
            var result = EtaInvoiceAdapter.Convert(
                Invoice(total: 1250.00m), Options());

            Assert.False(result.Success);
            Assert.Null(result.Draft);
            Assert.True(HasCode(result, "eta.adapter.total_mismatch"));
            Assert.Contains("1425.00", result.Errors[0].Message);
            Assert.Contains("1250.00", result.Errors[0].Message);
        }

        [Fact]
        public void Convert_MissingAddressParts_FailsWithBuilderMessages()
        {
            var result = EtaInvoiceAdapter.Convert(
                Invoice(),
                Options(
                    issuer: new EtaAdapterParty(
                        null, null, null, null, null),
                    receiver: new EtaAdapterParty(
                        "مكتب تجريبي", "987654321", null, null, null)));

            Assert.False(result.Success);
            Assert.Null(result.Draft);
            Assert.All(result.Errors,
                e => Assert.Equal("eta.adapter.validation", e.Code));
            Assert.Contains(result.Errors,
                e => e.Message.Contains("المصدّر"));
            Assert.Contains(result.Errors,
                e => e.Message.Contains("المستقبِل"));
        }

        [Fact]
        public void Convert_IssuerTaxIdConflictingWithSupplier_Fails()
        {
            var result = EtaInvoiceAdapter.Convert(
                Invoice(),
                Options(issuer: new EtaAdapterParty(
                    null, "111222333",
                    "الشرقية", "العاشر من رمضان", "شارع تجريبي")));

            Assert.False(result.Success);
            Assert.Null(result.Draft);
            Assert.True(HasCode(
                result, "eta.adapter.issuer_tax_id_mismatch"));
        }

        [Fact]
        public void Convert_UnsavedOrIncompleteInvoice_CollectsErrors()
        {
            var invoice = Invoice(id: 0, total: 0m, number: " ");
            invoice.Items = new List<PurchaseInvoiceItem>
            {
                new PurchaseInvoiceItem
                {
                    ItemDescription = "بند بلا كمية",
                    Quantity = null,
                    UnitPrice = 100m
                },
                new PurchaseInvoiceItem
                {
                    ItemDescription = " ",
                    GeneralItem = " ",
                    Quantity = 1m,
                    UnitPrice = null
                }
            };

            var result = EtaInvoiceAdapter.Convert(invoice, Options());

            Assert.False(result.Success);
            Assert.Null(result.Draft);
            Assert.True(HasCode(
                result, "eta.adapter.invoice_not_saved"));
            Assert.True(HasCode(
                result, "eta.adapter.invoice_number_required"));
            Assert.True(HasCode(result, "eta.adapter.total_invalid"));
            Assert.True(HasCode(
                result, "eta.adapter.item_quantity_invalid"));
            Assert.True(HasCode(
                result, "eta.adapter.item_unit_price_invalid"));
            Assert.True(HasCode(
                result, "eta.adapter.item_description_required"));
        }

        [Fact]
        public void Convert_NoItems_NeverInventsLineFromTotal()
        {
            var invoice = Invoice();
            invoice.Items = new List<PurchaseInvoiceItem>();

            var result = EtaInvoiceAdapter.Convert(
                invoice, Options(lines: Array.Empty<EtaAdapterLineMapping>()));

            Assert.False(result.Success);
            Assert.True(HasCode(result, "eta.adapter.items_required"));
        }

        [Fact]
        public void Convert_IssuedAtOnDifferentDay_Fails()
        {
            var result = EtaInvoiceAdapter.Convert(
                Invoice(),
                Options(issuedAt: new DateTimeOffset(
                    2026, 12, 21, 10, 30, 0, TimeSpan.FromHours(2))));

            Assert.False(result.Success);
            Assert.Null(result.Draft);
            Assert.True(HasCode(
                result, "eta.adapter.issued_at_mismatch"));
        }

        [Fact]
        public void Convert_GeneralItemFallbackAndInternalIdOverride()
        {
            var invoice = Invoice();
            var first = invoice.Items.First();
            first.ItemDescription = " ";
            first.GeneralItem = "بند عام تجريبي";

            var result = EtaInvoiceAdapter.Convert(
                invoice, Options(internalId: "DRAFT-CUSTOM-1"));

            Assert.True(result.Success);
            Assert.Equal("DRAFT-CUSTOM-1", result.Draft!.InternalId);
            Assert.Equal("بند عام تجريبي",
                result.Draft.Input.Lines![0].Description);
            Assert.Contains(
                "\"internalID\": \"DRAFT-CUSTOM-1\"",
                result.Draft.Built.Json);
        }

        [Fact]
        public void ConvertMany_PreservesOrderAndIsolatesFailures()
        {
            var results = EtaInvoiceAdapter.ConvertMany(new[]
            {
                (Invoice(id: 7), Options()),
                (Invoice(id: 8, total: 999.00m), Options()),
                (Invoice(id: 9), Options())
            });

            Assert.Equal(3, results.Count);
            Assert.True(results[0].Success);
            Assert.Equal("PI-7", results[0].Draft!.InternalId);
            Assert.False(results[1].Success);
            Assert.True(HasCode(results[1], "eta.adapter.total_mismatch"));
            Assert.True(results[2].Success);
            Assert.Equal("PI-9", results[2].Draft!.InternalId);
        }

        [Fact]
        public void ConvertMany_DuplicateInvoiceOrInternalId_RejectedInPlace()
        {
            var duplicateInvoice = EtaInvoiceAdapter.ConvertMany(new[]
            {
                (Invoice(id: 7), Options()),
                (Invoice(id: 7), Options())
            });
            Assert.True(duplicateInvoice[0].Success);
            Assert.False(duplicateInvoice[1].Success);
            Assert.True(HasCode(
                duplicateInvoice[1], "eta.adapter.duplicate_invoice"));

            var duplicateInternalId = EtaInvoiceAdapter.ConvertMany(new[]
            {
                (Invoice(id: 7), Options(internalId: "SAME-1")),
                (Invoice(id: 8), Options(internalId: "SAME-1"))
            });
            Assert.True(duplicateInternalId[0].Success);
            Assert.False(duplicateInternalId[1].Success);
            Assert.True(HasCode(
                duplicateInternalId[1],
                "eta.adapter.duplicate_internal_id"));
        }

        [Fact]
        public void Convert_NullArguments_Throw()
        {
            Assert.Throws<ArgumentNullException>(
                () => EtaInvoiceAdapter.Convert(null!, Options()));
            Assert.Throws<ArgumentNullException>(
                () => EtaInvoiceAdapter.Convert(Invoice(), null!));
            Assert.Throws<ArgumentNullException>(
                () => EtaInvoiceAdapter.ConvertMany(null!));
        }
    }
}
