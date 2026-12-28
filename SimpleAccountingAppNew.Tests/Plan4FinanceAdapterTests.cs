using System;
using System.Collections.Generic;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Plan4.Finance;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 4: محوّل المالية من البيانات التشغيلية
    /// القائمة (اتفاقات BOQ وفواتير شراء وأحداث احتجاز) إلى
    /// التزامات وأعمار واحتجاز، قراءة فقط ببيانات مصطنعة —
    /// لا قاعدة بيانات ولا تعديل كيان.
    /// </summary>
    public class Plan4FinanceAdapterTests
    {
        private static readonly DateOnly AsOf = new(2026, 12, 31);

        private static ContractorAgreement Agreement(
            int id, int supplierId = 7,
            SiteExpensePaidBy paidBy = SiteExpensePaidBy.Office) => new()
            {
                Id = id,
                ProjectId = 1,
                SupplierOrContractorId = supplierId,
                Title = $"اتفاق {id}",
                PaidBy = paidBy,
                AdvanceAmount = 200m
            };

        private static FinanceOperationalSnapshot MainSnapshot(
            out ContractorAgreement agreement,
            out PurchaseInvoice invoice)
        {
            agreement = Agreement(1);
            invoice = new PurchaseInvoice
            {
                ID = 10,
                InvoiceNumber = "PI-10",
                InvoiceDate = new DateTime(2026, 10, 15),
                SupplierOrContractorId = 7,
                TotalAmount = 1000m,
                Payer = PurchaseInvoicePayer.Office,
                IsApproved = true
            };
            return new FinanceOperationalSnapshot
            {
                Suppliers = new[]
                {
                    new SupplierOrContractor
                    {
                        ID = 7, Name = "مقاول أ", Type = "مقاول"
                    }
                },
                Agreements = new[] { agreement },
                BoqLines = new[]
                {
                    new BoqLine
                    {
                        Id = 1, AgreementId = 1, Description = "بند",
                        ContractQuantity = 10m, UnitPrice = 100m
                    },
                    new BoqLine
                    {
                        Id = 2, AgreementId = 1, Description = "بند",
                        ContractQuantity = 2.5m, UnitPrice = 40m
                    },
                    new BoqLine
                    {
                        Id = 3, AgreementId = 1, Description = "ملغي",
                        ContractQuantity = 999m, UnitPrice = 1m,
                        IsActive = false
                    }
                },
                CertificateInvoices = new[]
                {
                    new ContractorCertificateInvoice
                    {
                        Id = 1, CertificateId = 1, AgreementId = 1,
                        ProjectId = 1, SupplierOrContractorId = 7,
                        Kind = CertificateInvoiceKinds.CertificateInvoice,
                        DocumentNumber = "C-1", GrossAmount = 600m
                    },
                    new ContractorCertificateInvoice
                    {
                        Id = 2, CertificateId = 2, AgreementId = 1,
                        ProjectId = 1, SupplierOrContractorId = 7,
                        Kind = CertificateInvoiceKinds.CreditNote,
                        DocumentNumber = "CN-1", GrossAmount = -100m
                    }
                },
                Certificates = new[]
                {
                    new ProgressCertificate
                    {
                        Id = 1, AgreementId = 1, Number = 1,
                        State = ProgressCertificateStates.Approved,
                        DeductionsAmount = 20m
                    },
                    new ProgressCertificate
                    {
                        Id = 3, AgreementId = 1, Number = 3,
                        State = ProgressCertificateStates.Draft,
                        DeductionsAmount = 999m
                    },
                    new ProgressCertificate
                    {
                        Id = 4, AgreementId = 1, Number = 4,
                        State = ProgressCertificateStates.Reversed,
                        DeductionsAmount = 888m
                    }
                },
                PaymentAllocations = new[]
                {
                    new CertificatePaymentAllocation
                    {
                        Id = "a1", AgreementId = 1, SupplierPaymentId = 1,
                        Kind = CertificatePaymentAllocationKinds
                            .CertificatePayment,
                        Amount = 300m
                    },
                    new CertificatePaymentAllocation
                    {
                        Id = "a2", AgreementId = 1, SupplierPaymentId = 2,
                        Kind = CertificatePaymentAllocationKinds
                            .AdvancePayment,
                        Amount = 200m
                    },
                    new CertificatePaymentAllocation
                    {
                        Id = "a3", AgreementId = 1, SupplierPaymentId = 2,
                        Kind = CertificatePaymentAllocationKinds.Reversal,
                        ReversedKind = CertificatePaymentAllocationKinds
                            .AdvancePayment,
                        Amount = -50m
                    }
                },
                RetentionEvents = new[]
                {
                    new RetentionEvent
                    {
                        Id = "r1", AgreementId = 1,
                        Kind = RetentionEventKinds.Withheld, Amount = 50m
                    },
                    new RetentionEvent
                    {
                        Id = "r2", AgreementId = 1,
                        Kind = RetentionEventKinds.Withheld, Amount = 30m
                    },
                    new RetentionEvent
                    {
                        Id = "r3", AgreementId = 1,
                        Kind = RetentionEventKinds.Released, Amount = -20m
                    },
                    new RetentionEvent
                    {
                        Id = "r4", AgreementId = 1,
                        Kind = RetentionEventKinds.WithholdingReversed,
                        Amount = -10m
                    }
                },
                PurchaseInvoices = new[]
                {
                    invoice,
                    new PurchaseInvoice
                    {
                        ID = 11, InvoiceNumber = "PI-11",
                        InvoiceDate = new DateTime(2026, 12, 1),
                        SupplierOrContractorId = 7, TotalAmount = 5000m,
                        Payer = PurchaseInvoicePayer.ClientDirectPayable
                    },
                    new PurchaseInvoice
                    {
                        ID = 12, InvoiceNumber = "PI-12",
                        InvoiceDate = new DateTime(2026, 12, 30),
                        SupplierOrContractorId = 7, TotalAmount = 200m,
                        Payer = PurchaseInvoicePayer.Office,
                        IsApproved = false
                    }
                },
                SupplierPayments = new[]
                {
                    new SupplierPayment
                    {
                        ID = 21, SupplierOrContractorId = 7,
                        Amount = 400m, PurchaseInvoiceId = 10
                    },
                    new SupplierPayment
                    {
                        ID = 22, SupplierOrContractorId = 7,
                        Amount = 100m, PurchaseInvoiceId = 10
                    },
                    new SupplierPayment
                    {
                        ID = 23, SupplierOrContractorId = 7,
                        Amount = 9999m, PurchaseInvoiceId = null
                    }
                }
            };
        }

        [Fact]
        public void Build_MapsCommitmentAgingAndRetention_ReadOnly()
        {
            var snapshot = MainSnapshot(out var agreement, out var invoice);
            var result = FinanceOperationalAdapter.Build(
                snapshot, AsOf, new FinanceOperationalOptions
                {
                    RetentionReleaseDueDates =
                        new Dictionary<int, DateOnly>
                        {
                            [1] = new DateOnly(2026, 12, 1)
                        }
                });

            // الالتزام: بنود نشطة 1100، مفوتر موقّع 500،
            // مدفوع = نقد مربوط 450 + خصومات معتمدة 20.
            var commitment = Assert.Single(result.CommitmentInputs);
            Assert.Equal("AGR-1", commitment.Id);
            Assert.Equal("SUP-7", commitment.PartyId);
            Assert.Equal("مقاول أ", commitment.PartyName);
            Assert.Equal(Plan4FinanceDirection.Payable,
                commitment.Direction);
            Assert.Equal("EGP", commitment.Currency);
            Assert.Equal(1100m, commitment.CommittedAmount);
            Assert.Equal(500m, commitment.InvoicedAmount);
            Assert.Equal(470m, commitment.PaidAmount);
            var line = Assert.Single(
                Assert.Single(result.Commitments.Summaries).Lines);
            Assert.Equal(600m, line.UninvoicedRemaining);
            Assert.Equal(30m, line.InvoicedOutstanding);
            Assert.Equal(630m, line.RemainingObligation);

            var breakdown = Assert.Single(
                result.Diagnostics.CommitmentBreakdowns);
            Assert.Equal(300m, breakdown.CertificateCashPaid);
            Assert.Equal(150m, breakdown.AdvanceCashPaid);
            Assert.Equal(450m, breakdown.TotalCashPaid);
            Assert.Equal(20m, breakdown.DeductionsSettled);

            // الأعمار بأساس تاريخ الفاتورة: 500 عمرها 77 يومًا
            // و200 غير معتمدة عمرها يوم، ودفع العميل المباشر خارج.
            Assert.Equal(2, result.OpenItemInputs.Count);
            var aging = Assert.Single(result.Aging.Summaries);
            Assert.Equal(Plan4AgingBasis.InvoiceDate, aging.Basis);
            Assert.Equal(700m, aging.TotalOutstanding);
            Assert.Equal(700m, aging.OverdueAmount);
            Assert.Equal(200m, aging.Buckets[1].Amount);
            Assert.Equal(500m, aging.Buckets[3].Amount);
            Assert.Equal(77, aging.OldestDaysPastDue);
            Assert.Equal(1,
                result.Diagnostics.ClientDirectPurchaseInvoicesExcluded);
            Assert.Equal(1,
                result.Diagnostics.UnapprovedPurchaseInvoicesIncluded);
            Assert.Contains(result.Warnings,
                w => w.Contains("غير معتمدة"));

            // الاحتجاز: محتجز 80 ناقص عكس 10، مفرج 20،
            // باقٍ 50 فات تاريخ إفراجه بثلاثين يومًا.
            var retention = Assert.Single(result.RetentionInputs);
            Assert.Equal(70m, retention.WithheldAmount);
            Assert.Equal(20m, retention.ReleasedAmount);
            Assert.Equal(0m, retention.ForfeitedAmount);
            var retentionLine = Assert.Single(
                Assert.Single(result.Retention.Summaries).Lines);
            Assert.Equal(50m, retentionLine.OutstandingAmount);
            Assert.Equal(50m, retentionLine.ReleasableNowAmount);
            Assert.Equal(30, retentionLine.DaysOverdueForRelease);
            Assert.Equal(Plan4RetentionStatus.OverdueForRelease,
                retentionLine.Status);
            Assert.Equal(0,
                result.Diagnostics.RetentionWithoutReleaseDateCount);

            // قراءة فقط: لا كيان ولا قائمة تغيّرا.
            Assert.Equal(200m, agreement.AdvanceAmount);
            Assert.Equal(SiteExpensePaidBy.Office, agreement.PaidBy);
            Assert.Equal(1000m, invoice.TotalAmount);
            Assert.False(invoice.IsPaid);
            Assert.Equal(3, snapshot.PurchaseInvoices!.Count);
            Assert.Equal(4, snapshot.RetentionEvents!.Count);
        }

        [Fact]
        public void Build_ClientDirectAgreement_ExcludedEntirely()
        {
            var snapshot = new FinanceOperationalSnapshot
            {
                Agreements = new[]
                {
                    Agreement(1, paidBy: SiteExpensePaidBy.ClientDirect)
                },
                BoqLines = new[]
                {
                    new BoqLine
                    {
                        Id = 1, AgreementId = 1, Description = "بند",
                        ContractQuantity = 1m, UnitPrice = 1000m
                    }
                },
                RetentionEvents = new[]
                {
                    new RetentionEvent
                    {
                        Id = "r1", AgreementId = 1,
                        Kind = RetentionEventKinds.Withheld, Amount = 50m
                    }
                }
            };

            var result = FinanceOperationalAdapter.Build(snapshot, AsOf);

            Assert.Empty(result.CommitmentInputs);
            Assert.Empty(result.RetentionInputs);
            Assert.Equal(1,
                result.Diagnostics.ClientDirectAgreementsExcluded);
            Assert.Equal(0, result.Diagnostics.OrphanRecordsSkipped);
        }

        [Fact]
        public void Build_RetentionWithoutReleaseDate_NotInvented()
        {
            var snapshot = new FinanceOperationalSnapshot
            {
                Agreements = new[] { Agreement(2) },
                RetentionEvents = new[]
                {
                    new RetentionEvent
                    {
                        Id = "r1", AgreementId = 2,
                        Kind = RetentionEventKinds.Withheld, Amount = 80m
                    }
                }
            };

            var result = FinanceOperationalAdapter.Build(snapshot, AsOf);

            var retention = Assert.Single(result.RetentionInputs);
            Assert.Equal(DateOnly.MaxValue, retention.ReleaseDueDate);
            var line = Assert.Single(
                Assert.Single(result.Retention.Summaries).Lines);
            Assert.Equal(80m, line.NotYetReleasableAmount);
            Assert.Equal(0m, line.ReleasableNowAmount);
            Assert.Equal(1,
                result.Diagnostics.RetentionWithoutReleaseDateCount);
            Assert.Equal(80m,
                result.Diagnostics.RetentionWithoutReleaseDateAmount);
            Assert.Contains(result.Warnings,
                w => w.Contains("لا تاريخ إفراج"));
        }

        [Fact]
        public void Build_Anomalies_SkippedWithWarningsNotSilently()
        {
            var invoice = new PurchaseInvoice
            {
                ID = 10, InvoiceNumber = "PI-10",
                InvoiceDate = new DateTime(2026, 12, 1),
                SupplierOrContractorId = 7, TotalAmount = 100m
            };
            var snapshot = new FinanceOperationalSnapshot
            {
                Agreements = new[] { Agreement(1) },
                BoqLines = new[]
                {
                    new BoqLine
                    {
                        Id = 1, AgreementId = 99, Description = "يتيم",
                        ContractQuantity = 1m, UnitPrice = 10m
                    },
                    new BoqLine
                    {
                        Id = 2, AgreementId = 1, Description = "سالب",
                        ContractQuantity = -1m, UnitPrice = 10m
                    }
                },
                PaymentAllocations = new[]
                {
                    new CertificatePaymentAllocation
                    {
                        Id = "a1", AgreementId = 1, SupplierPaymentId = 1,
                        Kind = "نوع مجهول", Amount = 70m
                    }
                },
                RetentionEvents = new[]
                {
                    new RetentionEvent
                    {
                        Id = "r1", AgreementId = 1,
                        Kind = "نوع مجهول", Amount = 10m
                    }
                },
                PurchaseInvoices = new[]
                {
                    invoice,
                    invoice,
                    new PurchaseInvoice
                    {
                        ID = 11, InvoiceNumber = "PI-11",
                        InvoiceDate = new DateTime(2026, 12, 1),
                        SupplierOrContractorId = 7, TotalAmount = -5m
                    }
                },
                SupplierPayments = new[]
                {
                    new SupplierPayment
                    {
                        ID = 21, SupplierOrContractorId = 7,
                        Amount = 150m, PurchaseInvoiceId = 10
                    },
                    new SupplierPayment
                    {
                        ID = 22, SupplierOrContractorId = 7,
                        Amount = 10m, PurchaseInvoiceId = 777
                    }
                }
            };

            var result = FinanceOperationalAdapter.Build(snapshot, AsOf);

            var commitment = Assert.Single(result.CommitmentInputs);
            Assert.Equal(0m, commitment.CommittedAmount);
            Assert.Equal(0m, commitment.PaidAmount);
            Assert.Empty(result.RetentionInputs);
            var aging = Assert.Single(result.Aging.Summaries);
            Assert.Equal(0m, aging.TotalOutstanding);
            Assert.Equal(50m, aging.CreditBalanceAmount);
            Assert.Equal(1, result.Diagnostics.DuplicateRecordsSkipped);
            Assert.Equal(2, result.Diagnostics.OrphanRecordsSkipped);
            Assert.True(result.Diagnostics.InvalidRecordsSkipped >= 3);
            Assert.Contains(result.Warnings, w => w.Contains("مكرر"));
            Assert.Contains(result.Warnings, w => w.Contains("غير موجودة"));
            Assert.Contains(result.Warnings, w => w.Contains("نوع غير معروف"));
            Assert.True(result.AllWarnings.Count
                >= result.Warnings.Count);
        }

        [Fact]
        public void Build_EmptySnapshot_EmptyResults()
        {
            var result = FinanceOperationalAdapter.Build(
                new FinanceOperationalSnapshot(), AsOf);

            Assert.Empty(result.CommitmentInputs);
            Assert.Empty(result.OpenItemInputs);
            Assert.Empty(result.RetentionInputs);
            Assert.Empty(result.Commitments.Summaries);
            Assert.Empty(result.Aging.Summaries);
            Assert.Empty(result.Retention.Summaries);
            Assert.Empty(result.AllWarnings);
            Assert.Equal("EGP", result.Currency);
        }

        [Fact]
        public void Build_NullSnapshotOrEmptyCurrency_Throws()
        {
            Assert.Throws<ArgumentNullException>(
                () => FinanceOperationalAdapter.Build(null!, AsOf));
            Assert.Throws<ArgumentException>(
                () => FinanceOperationalAdapter.Build(
                    new FinanceOperationalSnapshot(), AsOf,
                    new FinanceOperationalOptions { Currency = " " }));
        }
    }
}
