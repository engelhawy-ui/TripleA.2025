using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.EInvoice;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// ربط مسودة الفاتورة الإلكترونية وبوابة العميل بالواجهة:
    /// المجمّعان النقيان اللذان تغذيهما صفحة الحسابات من عقد/دفعة
    /// وكشف العميل. أرقام ضريبية/قومية تجريبية فقط لا تخص أحدًا،
    /// ولا رفع ولا إرسال في أي اختبار هنا.
    /// </summary>
    public class EInvoicePortalWiringTests
    {
        private static EInvoiceDraftSource ValidDraftSource() => new()
        {
            IssuerName = "مكتب تجريبي للاستشارات الهندسية",
            IssuerTaxId = "123456789",
            IssuerGovernorate = "الشرقية",
            IssuerCity = "العاشر من رمضان",
            IssuerStreet = "شارع تجريبي",
            ReceiverType = "P",
            ReceiverId = "29001011234567",
            ReceiverName = "عميل تجريبي",
            ReceiverGovernorate = "الشرقية",
            ReceiverCity = "العاشر من رمضان",
            ReceiverStreet = "حي تجريبي",
            Description = "أتعاب ترخيص",
            ItemCode = "TEST-001",
            Amount = 1000m,
            VatRatePercent = 14m,
            InternalId = "DRAFT-LIC-TEST-1",
            IssuedAt = new DateTimeOffset(2026, 12, 26, 20, 0, 0,
                TimeSpan.FromHours(2))
        };

        [Fact]
        public void DraftAssembler_BuildsUnsignedUnsubmittedJson()
        {
            var result = EgyptianEInvoiceBuilder.Build(
                EInvoiceDraftAssembler.ToInput(ValidDraftSource()));

            Assert.False(result.IsSigned);
            Assert.False(result.IsSubmitted);
            Assert.Equal(1000m, result.TotalSalesAmount);
            Assert.Equal(140m, result.TotalTaxAmount);
            Assert.Equal(1140m, result.TotalAmount);

            using var document = JsonDocument.Parse(result.Json);
            var root = document.RootElement;
            Assert.Equal("DRAFT-LIC-TEST-1",
                root.GetProperty("internalID").GetString());
            Assert.Equal(string.Empty, root.GetProperty("signatures")[0]
                .GetProperty("value").GetString());
            // كود النشاط غير المزوَّد لا يُخترع ولا يدخل JSON
            Assert.False(root.TryGetProperty("taxpayerActivityCode", out _));
        }

        [Fact]
        public void DraftWarning_StatesUnsignedUnsubmittedAndEta()
        {
            Assert.Contains("غير موقعة", EInvoiceDraftAssembler.DraftWarning);
            Assert.Contains("غير مرسلة", EInvoiceDraftAssembler.DraftWarning);
            Assert.Contains("ETA", EInvoiceDraftAssembler.DraftWarning);
        }

        [Fact]
        public void DraftAssembler_MissingItemCode_FailsValidationInArabic()
        {
            var source = ValidDraftSource();
            source.ItemCode = "  ";

            var errors = EgyptianEInvoiceBuilder.Validate(
                EInvoiceDraftAssembler.ToInput(source));

            Assert.Contains(errors, e => e.Contains("كود صنف"));
        }

        [Theory]
        [InlineData("123456789", "B")]
        [InlineData("29001011234567", "P")]
        [InlineData("", "P")]
        [InlineData(null, "P")]
        public void InferReceiverType_ByIdLengthOnly(
            string? id, string expected)
            => Assert.Equal(expected,
                EInvoiceDraftAssembler.InferReceiverType(id));

        [Fact]
        public void SuggestInternalId_PrefersContractThenPaymentThenTransaction()
        {
            Assert.Equal("DRAFT-LIC-2026-001",
                EInvoiceDraftAssembler.SuggestInternalId(
                    "LIC-2026-001", "PAY-9", 42));
            Assert.Equal("DRAFT-PAY-9",
                EInvoiceDraftAssembler.SuggestInternalId(null, "PAY-9", 42));
            Assert.Equal("DRAFT-TX-42",
                EInvoiceDraftAssembler.SuggestInternalId(" ", null, 42));
            Assert.Equal("DRAFT",
                EInvoiceDraftAssembler.SuggestInternalId(null, null, null));
        }

        [Fact]
        public void SuggestFileName_IsDraftPrefixedAndFilesystemSafe()
        {
            string name = EInvoiceDraftAssembler.SuggestFileName(
                "DRAFT-LIC/2026:001 *", new DateTime(2026, 12, 26));

            Assert.Equal("einvoice-draft-DRAFT-LIC-2026-001-20261226.json",
                name);
            Assert.Equal("einvoice-draft-draft-20261226.json",
                EInvoiceDraftAssembler.SuggestFileName(
                    "///", new DateTime(2026, 12, 26)));
        }

        // ---------- بوابة العميل ----------

        [Theory]
        [InlineData(500, "لصالحك")]
        [InlineData(-500, "مستحق عليك")]
        [InlineData(0, "مسدد")]
        public void BalanceCaption_InterpretsStatementSign(
            double balance, string expectedPart)
            => Assert.Contains(expectedPart,
                ClientPortalDataAssembler.BalanceCaptionFor((decimal)balance));

        [Fact]
        public void PortalAssembler_FiltersArchivedAndComputesRemaining()
        {
            var data = ClientPortalDataAssembler.Assemble(
                "مكتب تجريبي", "عميل تجريبي", 250m,
                new[]
                {
                    new ClientPortalContractSource
                    {
                        Title = "عقد ترخيص", Reference = "LIC-1",
                        TotalAmount = 10000m, PaidAmount = 4000m
                    },
                    new ClientPortalContractSource
                    {
                        Title = "عقد إشراف", Reference = "SUP-1",
                        TotalAmount = 20000m, PaidAmount = null
                    },
                    new ClientPortalContractSource
                    {
                        Title = "عقد مؤرشف", Reference = "OLD-1",
                        TotalAmount = 1m, PaidAmount = 1m,
                        IsArchived = true
                    }
                },
                Array.Empty<ClientPortalPaymentSource>(),
                new DateTime(2026, 12, 26), new DateTime(2027, 1, 2));

            Assert.Equal(2, data.Contracts.Count);
            Assert.Equal(6000m, data.Contracts[0].RemainingAmount);
            // مسدد غير معروف: لا متبقٍ مخترع
            Assert.Null(data.Contracts[1].RemainingAmount);
            Assert.Contains("لصالحك", data.BalanceCaption);
            Assert.Equal(new DateTime(2027, 1, 2), data.LinkExpiresAt);
        }

        [Fact]
        public void PortalAssembler_LatestPaymentsFirstAndCapped()
        {
            var payments = Enumerable.Range(1, 15).Select(i =>
                new ClientPortalPaymentSource
                {
                    Date = new DateTime(2026, 1, i),
                    Description = "دفعة " + i,
                    Amount = i * 100m
                }).ToList();

            var data = ClientPortalDataAssembler.Assemble(
                "مكتب", "عميل", null,
                Array.Empty<ClientPortalContractSource>(), payments,
                new DateTime(2026, 12, 26), new DateTime(2027, 1, 2));

            Assert.Equal(ClientPortalDataAssembler.DefaultMaxPayments,
                data.RecentPayments.Count);
            Assert.Equal("دفعة 15", data.RecentPayments[0].Description);
            Assert.Equal("دفعة 6", data.RecentPayments[^1].Description);
            Assert.Null(data.BalanceCaption);
        }

        [Fact]
        public void PortalHtml_FromAssembler_HasNoPhoneOrInternalNotes()
        {
            var data = ClientPortalDataAssembler.Assemble(
                "مكتب تجريبي", "عميل تجريبي", -750m,
                new[]
                {
                    new ClientPortalContractSource
                    {
                        Title = "مشروع تجريبي", Reference = "P-1",
                        Stages = new[]
                        {
                            new ClientPortalStage
                            {
                                Name = "الأساسات", Status = "قيد التنفيذ",
                                ProgressPercent = 60m
                            }
                        }
                    }
                },
                new[]
                {
                    new ClientPortalPaymentSource
                    {
                        Date = new DateTime(2026, 12, 20),
                        Description = "دفعة أتعاب", Amount = 5000m
                    }
                },
                new DateTime(2026, 12, 26), new DateTime(2027, 1, 2));

            string html = ClientPortalPackageBuilder.BuildHtml(data);

            Assert.Contains("بوابة العميل", html);
            Assert.Contains("الأساسات", html);
            Assert.Contains("مستحق عليك", html);
            Assert.Contains("2027-01-02", html);
            Assert.DoesNotContain("0100", html);
        }

        [Fact]
        public void ShareMessage_StatesPrivacyAndExpiry()
        {
            string message = ClientPortalDataAssembler.BuildShareMessage(
                "مكتب تجريبي", "https://example.invalid/portal",
                new DateTime(2027, 1, 2));

            Assert.Contains("https://example.invalid/portal", message);
            Assert.Contains("2027-01-02", message);
            Assert.Contains("لا تشاركه", message);
        }
    }
}
