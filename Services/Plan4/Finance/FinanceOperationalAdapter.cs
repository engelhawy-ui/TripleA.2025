using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.Plan4.Finance
{
    /// <summary>
    /// لقطة قراءة فقط من البيانات التشغيلية القائمة كما حمّلها
    /// المستدعي (AsNoTracking مثلًا). المحوّل لا يفتح قاعدة
    /// ولا يكتب ولا يعدّل أي كيان أو قائمة مرسلة إليه؛ القوائم
    /// الغائبة تُعامل فارغة، والعناصر الفارغة تُتخطى بتنبيه.
    /// </summary>
    public sealed class FinanceOperationalSnapshot
    {
        public IReadOnlyList<ContractorAgreement>? Agreements { get; init; }
        public IReadOnlyList<BoqLine>? BoqLines { get; init; }
        public IReadOnlyList<ProgressCertificate>? Certificates { get; init; }

        public IReadOnlyList<ContractorCertificateInvoice>?
            CertificateInvoices { get; init; }

        public IReadOnlyList<CertificatePaymentAllocation>?
            PaymentAllocations { get; init; }

        public IReadOnlyList<RetentionEvent>? RetentionEvents { get; init; }
        public IReadOnlyList<PurchaseInvoice>? PurchaseInvoices { get; init; }
        public IReadOnlyList<SupplierPayment>? SupplierPayments { get; init; }
        public IReadOnlyList<SupplierOrContractor>? Suppliers { get; init; }
    }

    /// <summary>خيارات التحويل الصريحة.</summary>
    public sealed class FinanceOperationalOptions
    {
        /// <summary>
        /// عملة البيانات التشغيلية القائمة: لا حقل عملة عليها،
        /// فالافتراضي جنيه مصري معلن وقابل للتمرير صراحة، ولا
        /// تُخلط عملتان في مجموع واحد أبدًا.
        /// </summary>
        public string Currency { get; init; } = "EGP";

        /// <summary>
        /// تواريخ استحقاق إفراج الاحتجاز بمفتاح رقم الاتفاق.
        /// لا تاريخ إفراج في البيانات القائمة، فلا يُخترع:
        /// الاتفاق الغائب هنا يظهر محتجزًا غير مستحق الإفراج
        /// بعد (DateOnly.MaxValue) مع تنبيه وتشخيص صريحين.
        /// </summary>
        public IReadOnlyDictionary<int, DateOnly>?
            RetentionReleaseDueDates { get; init; }

        /// <summary>حدود شرائح الأعمار، والافتراضي حدود التقرير.</summary>
        public IReadOnlyList<int>? AgingBucketUpperBounds { get; init; }
    }

    /// <summary>
    /// تفصيل مدفوع التزام اتفاق واحد: مدخل الالتزام يجمع
    /// النقد المسدد المربوط والخصومات المعتمدة المُسوّاة غير
    /// النقدية في PaidAmount حتى يساوي المتبقي النقد الباقي
    /// فعلًا، وهذا التفصيل يفصل بينهما فلا يُقرأ الخصم نقدًا.
    /// </summary>
    public sealed class FinanceCommitmentBreakdown
    {
        public int AgreementId { get; init; }
        public decimal CertificateCashPaid { get; init; }
        public decimal AdvanceCashPaid { get; init; }
        public decimal OtherCashPaid { get; init; }
        public decimal TotalCashPaid { get; init; }
        public decimal DeductionsSettled { get; init; }
    }

    /// <summary>عدّادات استبعاد/شذوذ التحويل — لا شيء يُبتلع صامتًا.</summary>
    public sealed class FinanceOperationalDiagnostics
    {
        /// <summary>اتفاقات يدفعها العميل مباشرة: ليست التزام مكتب.</summary>
        public int ClientDirectAgreementsExcluded { get; init; }

        /// <summary>فواتير شراء يدفعها العميل مباشرة: لا مديونية مكتب.</summary>
        public int ClientDirectPurchaseInvoicesExcluded { get; init; }

        /// <summary>فواتير مكتب غير معتمدة دخلت الأعمار بتنبيه.</summary>
        public int UnapprovedPurchaseInvoicesIncluded { get; init; }

        public int DuplicateRecordsSkipped { get; init; }
        public int OrphanRecordsSkipped { get; init; }
        public int InvalidRecordsSkipped { get; init; }

        /// <summary>اتفاقات احتجاز بلا تاريخ إفراج معروف ومبلغها الباقي.</summary>
        public int RetentionWithoutReleaseDateCount { get; init; }
        public decimal RetentionWithoutReleaseDateAmount { get; init; }

        public IReadOnlyList<FinanceCommitmentBreakdown>
            CommitmentBreakdowns { get; init; }
            = Array.Empty<FinanceCommitmentBreakdown>();
    }

    /// <summary>
    /// نتيجة التحويل: المدخلات المُحوّلة (لربط واجهة لاحقًا)
    /// ونتائج الدفاتر النقية القائمة وتنبيهات التحويل منفصلة
    /// عن تنبيهات الدفاتر، ومجموعها في AllWarnings.
    /// </summary>
    public sealed class FinanceOperationalResult
    {
        public DateOnly AsOf { get; init; }
        public string Currency { get; init; } = string.Empty;

        public IReadOnlyList<Plan4CommitmentInput> CommitmentInputs
            { get; init; } = Array.Empty<Plan4CommitmentInput>();

        public IReadOnlyList<Plan4OpenItemInput> OpenItemInputs
            { get; init; } = Array.Empty<Plan4OpenItemInput>();

        public IReadOnlyList<Plan4RetentionInput> RetentionInputs
            { get; init; } = Array.Empty<Plan4RetentionInput>();

        public Plan4CommitmentResult Commitments { get; init; } = new();
        public Plan4AgingResult Aging { get; init; } = new();
        public Plan4RetentionResult Retention { get; init; } = new();

        /// <summary>تنبيهات التحويل وحده (استبعاد/شذوذ مصدر).</summary>
        public IReadOnlyList<string> Warnings { get; init; }
            = Array.Empty<string>();

        /// <summary>تنبيهات التحويل والدفاتر الثلاثة مجمعة.</summary>
        public IReadOnlyList<string> AllWarnings { get; init; }
            = Array.Empty<string>();

        public FinanceOperationalDiagnostics Diagnostics { get; init; }
            = new();
    }

    /// <summary>
    /// محوّل خطة 4 المالي من البيانات التشغيلية القائمة إلى
    /// منطق الالتزامات والأعمار والاحتجاز النقي، قراءة فقط:
    /// لا DbContext ولا كتابة ولا تعديل كيان ولا قيود.
    /// الالتزامات من اتفاقات مقاول BOQ يدفعها المكتب (قيمة
    /// بنود نشطة، فواتير مستخلص موقّعة بإشعاراتها، نقد مربوط
    /// بتخصيصات + خصومات معتمدة مُسوّاة)، والأعمار من فواتير
    /// شراء المكتب ودفعاتها المرتبطة بأساس تاريخ الفاتورة
    /// (لا تاريخ استحقاق قائم فلا يُخترع أجل، ومستخلصات
    /// المقاول لا تدخل الأعمار بقرار النموذج القائم)،
    /// والاحتجاز من أحداث سجل الاحتجاز الإلحاقي (عكس
    /// الاحتجاز يُنقّص المحتجز لا يُسمى مصادرة). لا مصدر
    /// فوترة عميل قائم، فلا يُخترع اتجاه مدينون. الشذوذ
    /// (تكرار/يتيم/سالب/نوع مجهول) يُستبعد أو يُقيَّد بتنبيه
    /// عربي صريح وعدّاد تشخيص، لا يُبتلع في الأرقام.
    /// </summary>
    public static class FinanceOperationalAdapter
    {
        public static FinanceOperationalResult Build(
            FinanceOperationalSnapshot snapshot,
            DateOnly asOf,
            FinanceOperationalOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            options ??= new FinanceOperationalOptions();
            var currency =
                Plan4FinanceGuard.RequireCurrency(options.Currency);
            var warnings = new List<string>();
            var counters = new Counters();

            var suppliers = Dedup(
                snapshot.Suppliers, s => s.ID, "مورد/مقاول",
                warnings, counters);
            var supplierNames = suppliers.ToDictionary(
                s => s.ID, s => (s.Name ?? string.Empty).Trim());

            var agreements = Dedup(
                snapshot.Agreements, a => a.Id, "اتفاق مقاول",
                warnings, counters);
            var officeAgreements = new List<ContractorAgreement>();
            var excludedAgreementIds = new HashSet<int>();
            foreach (var agreement in agreements)
            {
                if (agreement.PaidBy == SiteExpensePaidBy.ClientDirect)
                {
                    excludedAgreementIds.Add(agreement.Id);
                    counters.ClientDirectAgreements++;
                }
                else
                {
                    officeAgreements.Add(agreement);
                }
            }
            var officeAgreementIds = new HashSet<int>(
                officeAgreements.Select(a => a.Id));

            var commitmentInputs = BuildCommitments(
                snapshot, officeAgreements, officeAgreementIds,
                excludedAgreementIds, supplierNames, currency,
                warnings, counters, out var breakdowns);
            var openItemInputs = BuildOpenItems(
                snapshot, supplierNames, currency, warnings, counters);
            var retentionInputs = BuildRetention(
                snapshot, officeAgreements, officeAgreementIds,
                excludedAgreementIds, supplierNames, currency,
                options.RetentionReleaseDueDates, warnings, counters);

            var commitments =
                Plan4CommitmentLedger.Summarize(commitmentInputs);
            var aging = Plan4AgingReport.Build(
                openItemInputs, asOf, Plan4AgingBasis.InvoiceDate,
                options.AgingBucketUpperBounds);
            var retention =
                Plan4RetentionLedger.Summarize(retentionInputs, asOf);

            return new FinanceOperationalResult
            {
                AsOf = asOf,
                Currency = currency,
                CommitmentInputs = commitmentInputs,
                OpenItemInputs = openItemInputs,
                RetentionInputs = retentionInputs,
                Commitments = commitments,
                Aging = aging,
                Retention = retention,
                Warnings = warnings,
                AllWarnings = warnings
                    .Concat(commitments.Warnings)
                    .Concat(aging.Warnings)
                    .Concat(retention.Warnings)
                    .ToList(),
                Diagnostics = new FinanceOperationalDiagnostics
                {
                    ClientDirectAgreementsExcluded =
                        counters.ClientDirectAgreements,
                    ClientDirectPurchaseInvoicesExcluded =
                        counters.ClientDirectInvoices,
                    UnapprovedPurchaseInvoicesIncluded =
                        counters.UnapprovedInvoices,
                    DuplicateRecordsSkipped = counters.Duplicates,
                    OrphanRecordsSkipped = counters.Orphans,
                    InvalidRecordsSkipped = counters.Invalid,
                    RetentionWithoutReleaseDateCount =
                        counters.RetentionWithoutDateCount,
                    RetentionWithoutReleaseDateAmount =
                        counters.RetentionWithoutDateAmount,
                    CommitmentBreakdowns = breakdowns
                }
            };
        }

        private static List<Plan4CommitmentInput> BuildCommitments(
            FinanceOperationalSnapshot snapshot,
            List<ContractorAgreement> officeAgreements,
            HashSet<int> officeAgreementIds,
            HashSet<int> excludedAgreementIds,
            Dictionary<int, string> supplierNames,
            string currency,
            List<string> warnings,
            Counters counters,
            out List<FinanceCommitmentBreakdown> breakdowns)
        {
            var committedByAgreement =
                officeAgreements.ToDictionary(a => a.Id, _ => 0m);
            foreach (var line in Dedup(
                snapshot.BoqLines, l => l.Id, "سطر جدول كميات",
                warnings, counters))
            {
                if (!KnownAgreement(
                        line.AgreementId, officeAgreementIds,
                        excludedAgreementIds, "سطر جدول كميات", line.Id,
                        warnings, counters))
                    continue;
                if (!line.IsActive)
                    continue;
                if (line.ContractQuantity < 0m || line.UnitPrice < 0m)
                {
                    counters.Invalid++;
                    warnings.Add(
                        $"سطر جدول الكميات {line.Id}: كمية أو سعر سالب، " +
                        "استُبعد من قيمة الالتزام.");
                    continue;
                }
                // نفس تقريب ملخص الاتفاق القائم: تقريب كل سطر.
                committedByAgreement[line.AgreementId] +=
                    Plan4FinanceGuard.RoundMoney(
                        line.ContractQuantity * line.UnitPrice);
            }

            var invoicedByAgreement =
                officeAgreements.ToDictionary(a => a.Id, _ => 0m);
            foreach (var invoice in Dedup(
                snapshot.CertificateInvoices, i => i.Id,
                "فاتورة مستخلص", warnings, counters))
            {
                if (!KnownAgreement(
                        invoice.AgreementId, officeAgreementIds,
                        excludedAgreementIds, "فاتورة مستخلص", invoice.Id,
                        warnings, counters))
                    continue;
                if (invoice.Kind
                        != CertificateInvoiceKinds.CertificateInvoice
                    && invoice.Kind != CertificateInvoiceKinds.CreditNote)
                {
                    warnings.Add(
                        $"فاتورة المستخلص {invoice.Id}: نوع غير معروف " +
                        $"«{invoice.Kind}»، احتُسب مبلغها الموقّع كما هو.");
                }
                else if ((invoice.Kind
                            == CertificateInvoiceKinds.CertificateInvoice
                        && invoice.GrossAmount < 0m)
                    || (invoice.Kind == CertificateInvoiceKinds.CreditNote
                        && invoice.GrossAmount > 0m))
                {
                    warnings.Add(
                        $"فاتورة المستخلص {invoice.Id}: إشارة المبلغ " +
                        "لا تطابق نوعها، احتُسب موقّعًا كما هو.");
                }
                invoicedByAgreement[invoice.AgreementId] +=
                    invoice.GrossAmount;
            }

            var deductionsByAgreement =
                officeAgreements.ToDictionary(a => a.Id, _ => 0m);
            foreach (var certificate in Dedup(
                snapshot.Certificates, c => c.Id, "مستخلص",
                warnings, counters))
            {
                if (!KnownAgreement(
                        certificate.AgreementId, officeAgreementIds,
                        excludedAgreementIds, "مستخلص", certificate.Id,
                        warnings, counters))
                    continue;
                if (certificate.State != ProgressCertificateStates.Approved)
                    continue;
                if (certificate.DeductionsAmount < 0m)
                {
                    counters.Invalid++;
                    warnings.Add(
                        $"المستخلص {certificate.Id}: خصومات سالبة، " +
                        "استُبعدت من التسوية.");
                    continue;
                }
                deductionsByAgreement[certificate.AgreementId] +=
                    certificate.DeductionsAmount;
            }

            var cashByAgreement = officeAgreements.ToDictionary(
                a => a.Id, _ => new CashBuckets());
            foreach (var allocation in Dedup(
                snapshot.PaymentAllocations, a => a.Id,
                "تخصيص دفعة", warnings, counters))
            {
                if (!KnownAgreement(
                        allocation.AgreementId, officeAgreementIds,
                        excludedAgreementIds, "تخصيص دفعة",
                        allocation.Id, warnings, counters))
                    continue;
                var bucket = allocation.Kind
                    == CertificatePaymentAllocationKinds.Reversal
                    ? allocation.ReversedKind
                    : allocation.Kind;
                var cash = cashByAgreement[allocation.AgreementId];
                if (bucket
                    == CertificatePaymentAllocationKinds.CertificatePayment)
                    cash.Certificate += allocation.Amount;
                else if (bucket
                    == CertificatePaymentAllocationKinds.AdvancePayment)
                    cash.Advance += allocation.Amount;
                else if (allocation.Kind
                        == CertificatePaymentAllocationKinds.CertificatePayment
                    || allocation.Kind
                        == CertificatePaymentAllocationKinds.AdvancePayment
                    || allocation.Kind
                        == CertificatePaymentAllocationKinds.Reversal)
                {
                    cash.Other += allocation.Amount;
                    warnings.Add(
                        $"تخصيص الدفعة {allocation.Id}: نوع العكس " +
                        "غير معروف، احتُسب نقدًا بلا تصنيف.");
                }
                else
                {
                    counters.Invalid++;
                    warnings.Add(
                        $"تخصيص الدفعة {allocation.Id}: نوع غير معروف " +
                        $"«{allocation.Kind}»، استُبعد من المدفوع.");
                }
            }

            breakdowns = new List<FinanceCommitmentBreakdown>();
            var inputs = new List<Plan4CommitmentInput>();
            foreach (var agreement in officeAgreements
                .OrderBy(a => a.Id))
            {
                var cash = cashByAgreement[agreement.Id];
                var deductions = deductionsByAgreement[agreement.Id];
                breakdowns.Add(new FinanceCommitmentBreakdown
                {
                    AgreementId = agreement.Id,
                    CertificateCashPaid = cash.Certificate,
                    AdvanceCashPaid = cash.Advance,
                    OtherCashPaid = cash.Other,
                    TotalCashPaid = cash.Total,
                    DeductionsSettled = deductions
                });

                var invoiced = invoicedByAgreement[agreement.Id];
                if (invoiced < 0m)
                {
                    warnings.Add(
                        $"اتفاق المقاول {agreement.Id}: صافي فواتير " +
                        $"المستخلصات سالب ({invoiced:0.00} {currency})، " +
                        "قُيّد المفوتر بصفر حتى تُراجع الإشعارات الدائنة.");
                    invoiced = 0m;
                }
                var paid = cash.Total + deductions;
                if (paid < 0m)
                {
                    warnings.Add(
                        $"اتفاق المقاول {agreement.Id}: صافي المدفوع " +
                        $"والمُسوّى سالب ({paid:0.00} {currency})، " +
                        "قُيّد بصفر حتى تُراجع عكوس التخصيصات.");
                    paid = 0m;
                }

                inputs.Add(new Plan4CommitmentInput
                {
                    Id = $"AGR-{agreement.Id}",
                    PartyId = PartyId(agreement.SupplierOrContractorId),
                    PartyName = PartyName(
                        supplierNames, agreement.SupplierOrContractorId),
                    Direction = Plan4FinanceDirection.Payable,
                    Currency = currency,
                    CommittedAmount = committedByAgreement[agreement.Id],
                    InvoicedAmount = invoiced,
                    PaidAmount = paid
                });
            }
            return inputs;
        }

        private static List<Plan4OpenItemInput> BuildOpenItems(
            FinanceOperationalSnapshot snapshot,
            Dictionary<int, string> supplierNames,
            string currency,
            List<string> warnings,
            Counters counters)
        {
            var invoices = Dedup(
                snapshot.PurchaseInvoices, i => i.ID, "فاتورة شراء",
                warnings, counters);
            var officeInvoices = new List<PurchaseInvoice>();
            var officeInvoiceIds = new HashSet<int>();
            var excludedInvoiceIds = new HashSet<int>();
            foreach (var invoice in invoices)
            {
                if (invoice.Payer != PurchaseInvoicePayer.Office)
                {
                    excludedInvoiceIds.Add(invoice.ID);
                    counters.ClientDirectInvoices++;
                    continue;
                }
                if (invoice.TotalAmount < 0m)
                {
                    counters.Invalid++;
                    warnings.Add(
                        $"فاتورة الشراء {invoice.ID}: إجمالي سالب، " +
                        "استُبعدت من الأعمار.");
                    continue;
                }
                if (invoice.InvoiceDate == default)
                {
                    counters.Invalid++;
                    warnings.Add(
                        $"فاتورة الشراء {invoice.ID}: بلا تاريخ فاتورة، " +
                        "استُبعدت من الأعمار.");
                    continue;
                }
                if (!invoice.IsApproved)
                {
                    counters.UnapprovedInvoices++;
                    warnings.Add(
                        $"فاتورة الشراء {invoice.ID}: غير معتمدة بعد " +
                        "ودخلت أعمار الدائنين كما في كشف المورد القائم.");
                }
                officeInvoices.Add(invoice);
                officeInvoiceIds.Add(invoice.ID);
            }

            var paidByInvoice =
                officeInvoices.ToDictionary(i => i.ID, _ => 0m);
            var supplierByInvoice = officeInvoices.ToDictionary(
                i => i.ID, i => i.SupplierOrContractorId);
            foreach (var payment in Dedup(
                snapshot.SupplierPayments, p => p.ID, "دفعة مورد",
                warnings, counters))
            {
                if (!payment.PurchaseInvoiceId.HasValue)
                    continue;
                var invoiceId = payment.PurchaseInvoiceId.Value;
                if (excludedInvoiceIds.Contains(invoiceId))
                    continue;
                if (!officeInvoiceIds.Contains(invoiceId))
                {
                    counters.Orphans++;
                    warnings.Add(
                        $"دفعة المورد {payment.ID}: مرتبطة بفاتورة شراء " +
                        $"{invoiceId} غير موجودة في اللقطة، استُبعدت.");
                    continue;
                }
                if (payment.Amount < 0m)
                    warnings.Add(
                        $"دفعة المورد {payment.ID}: مبلغ سالب، احتُسب " +
                        "موقّعًا في مسدد فاتورتها.");
                if (payment.SupplierOrContractorId
                    != supplierByInvoice[invoiceId])
                    warnings.Add(
                        $"دفعة المورد {payment.ID}: موردها لا يطابق " +
                        $"مورد فاتورتها {invoiceId}، احتُسبت كما هي مربوطة.");
                paidByInvoice[invoiceId] += payment.Amount;
            }

            var inputs = new List<Plan4OpenItemInput>();
            foreach (var invoice in officeInvoices.OrderBy(i => i.ID))
            {
                var paid = paidByInvoice[invoice.ID];
                if (paid < 0m)
                {
                    warnings.Add(
                        $"فاتورة الشراء {invoice.ID}: صافي دفعاتها " +
                        $"المرتبطة سالب ({paid:0.00} {currency})، " +
                        "قُيّد المسدد بصفر حتى تُراجع الدفعات.");
                    paid = 0m;
                }
                var invoiceDate =
                    DateOnly.FromDateTime(invoice.InvoiceDate.Date);
                inputs.Add(new Plan4OpenItemInput
                {
                    Id = $"PI-{invoice.ID}",
                    PartyId = PartyId(invoice.SupplierOrContractorId),
                    PartyName = PartyName(
                        supplierNames, invoice.SupplierOrContractorId),
                    Direction = Plan4FinanceDirection.Payable,
                    Currency = currency,
                    InvoiceDate = invoiceDate,
                    // لا تاريخ استحقاق قائم: الأساس تاريخ الفاتورة
                    // ولا يُخترع أجل سداد.
                    DueDate = invoiceDate,
                    OriginalAmount = invoice.TotalAmount,
                    PaidAmount = paid
                });
            }
            return inputs;
        }

        private static List<Plan4RetentionInput> BuildRetention(
            FinanceOperationalSnapshot snapshot,
            List<ContractorAgreement> officeAgreements,
            HashSet<int> officeAgreementIds,
            HashSet<int> excludedAgreementIds,
            Dictionary<int, string> supplierNames,
            string currency,
            IReadOnlyDictionary<int, DateOnly>? releaseDueDates,
            List<string> warnings,
            Counters counters)
        {
            var byAgreement = officeAgreements.ToDictionary(
                a => a.Id, _ => new RetentionBuckets());
            foreach (var retentionEvent in Dedup(
                snapshot.RetentionEvents, e => e.Id, "حدث احتجاز",
                warnings, counters))
            {
                if (!KnownAgreement(
                        retentionEvent.AgreementId, officeAgreementIds,
                        excludedAgreementIds, "حدث احتجاز",
                        retentionEvent.Id, warnings, counters))
                    continue;
                var buckets = byAgreement[retentionEvent.AgreementId];
                buckets.HasEvents = true;
                // المبلغ موقّع باتجاه رصيد المحتجَز الباقي في
                // السجل القائم: احتجاز موجب وإفراج/عكس سالب.
                if (retentionEvent.Kind == RetentionEventKinds.Withheld)
                    buckets.Withheld += retentionEvent.Amount;
                else if (retentionEvent.Kind == RetentionEventKinds.Released)
                    buckets.Released -= retentionEvent.Amount;
                else if (retentionEvent.Kind
                    == RetentionEventKinds.WithholdingReversed)
                    buckets.Reversed -= retentionEvent.Amount;
                else
                {
                    counters.Invalid++;
                    warnings.Add(
                        $"حدث الاحتجاز {retentionEvent.Id}: نوع غير " +
                        $"معروف «{retentionEvent.Kind}»، استُبعد.");
                }
            }

            var inputs = new List<Plan4RetentionInput>();
            foreach (var agreement in officeAgreements
                .OrderBy(a => a.Id))
            {
                var buckets = byAgreement[agreement.Id];
                if (!buckets.HasEvents)
                    continue;

                // عكس الاحتجاز ينقّص المحتجز أصلًا، لا مصادرة.
                var withheld = buckets.Withheld - buckets.Reversed;
                var released = buckets.Released;
                if (released < 0m)
                {
                    warnings.Add(
                        $"اتفاق المقاول {agreement.Id}: أحداث إفراج " +
                        "الاحتجاز بمبلغ موجب عكس إشارة السجل، نُقل " +
                        "أثرها للمحتجز حتى يبقى الباقي كما في السجل.");
                    withheld += -released;
                    released = 0m;
                }
                if (withheld < 0m)
                {
                    warnings.Add(
                        $"اتفاق المقاول {agreement.Id}: عكس الاحتجاز " +
                        "يتجاوز المحتجز، والزيادة ظهرت إفراجًا زائدًا " +
                        "حتى لا تختفي من الباقي.");
                    released += -withheld;
                    withheld = 0m;
                }
                if (withheld == 0m && released == 0m)
                    continue;

                var dueDate = DateOnly.MaxValue;
                var hasDueDate = releaseDueDates != null
                    && releaseDueDates.TryGetValue(
                        agreement.Id, out dueDate);
                if (!hasDueDate)
                {
                    dueDate = DateOnly.MaxValue;
                    var outstanding = Math.Max(0m, withheld - released);
                    counters.RetentionWithoutDateCount++;
                    counters.RetentionWithoutDateAmount += outstanding;
                    warnings.Add(
                        $"اتفاق المقاول {agreement.Id}: لا تاريخ إفراج " +
                        "احتجاز في البيانات القائمة، فعومل المحتجَز " +
                        "كغير مستحق الإفراج بعد ولم يُخترع تاريخ.");
                }

                inputs.Add(new Plan4RetentionInput
                {
                    Id = $"RET-{agreement.Id}",
                    PartyId = PartyId(agreement.SupplierOrContractorId),
                    PartyName = PartyName(
                        supplierNames, agreement.SupplierOrContractorId),
                    Direction = Plan4FinanceDirection.Payable,
                    Currency = currency,
                    WithheldAmount = withheld,
                    ReleasedAmount = released,
                    ForfeitedAmount = 0m,
                    ReleaseDueDate = dueDate
                });
            }
            return inputs;
        }

        private static bool KnownAgreement<TId>(
            int agreementId,
            HashSet<int> officeAgreementIds,
            HashSet<int> excludedAgreementIds,
            string recordLabel,
            TId recordId,
            List<string> warnings,
            Counters counters)
        {
            if (officeAgreementIds.Contains(agreementId))
                return true;
            if (excludedAgreementIds.Contains(agreementId))
                return false;
            counters.Orphans++;
            warnings.Add(
                $"{recordLabel} {recordId}: اتفاق المقاول " +
                $"{agreementId} غير موجود في اللقطة، استُبعد.");
            return false;
        }

        private static List<T> Dedup<T, TKey>(
            IReadOnlyList<T>? records,
            Func<T, TKey> keyOf,
            string recordLabel,
            List<string> warnings,
            Counters counters)
            where T : class
            where TKey : notnull
        {
            var result = new List<T>();
            if (records == null)
                return result;
            var seen = new HashSet<TKey>();
            var nullCount = 0;
            foreach (var record in records)
            {
                if (record == null)
                {
                    nullCount++;
                    continue;
                }
                var key = keyOf(record);
                if (!seen.Add(key))
                {
                    counters.Duplicates++;
                    warnings.Add(
                        $"{recordLabel} {key}: مكرر في اللقطة، " +
                        "احتُسب الأول فقط.");
                    continue;
                }
                result.Add(record);
            }
            if (nullCount > 0)
            {
                counters.Invalid += nullCount;
                warnings.Add(
                    $"{recordLabel}: {nullCount} عنصر فارغ في اللقطة " +
                    "تُخطي.");
            }
            return result;
        }

        private static string PartyId(int supplierOrContractorId) =>
            $"SUP-{supplierOrContractorId}";

        private static string PartyName(
            Dictionary<int, string> supplierNames,
            int supplierOrContractorId) =>
            supplierNames.TryGetValue(supplierOrContractorId, out var name)
                ? name
                : string.Empty;

        private sealed class Counters
        {
            public int ClientDirectAgreements;
            public int ClientDirectInvoices;
            public int UnapprovedInvoices;
            public int Duplicates;
            public int Orphans;
            public int Invalid;
            public int RetentionWithoutDateCount;
            public decimal RetentionWithoutDateAmount;
        }

        private sealed class CashBuckets
        {
            public decimal Certificate;
            public decimal Advance;
            public decimal Other;
            public decimal Total => Certificate + Advance + Other;
        }

        private sealed class RetentionBuckets
        {
            public bool HasEvents;
            public decimal Withheld;
            public decimal Released;
            public decimal Reversed;
        }
    }
}
