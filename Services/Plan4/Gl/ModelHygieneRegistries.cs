namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهمة 46: تصنيف ما لا يحمل RowVersion في
    /// Plan4 ولماذا، وفجوات القيود الفريدة المتبقية بنطاقها
    /// وبوابتها. السجلان مقصودان أن يطابقا النموذج الفعلي
    /// حرفيًا (اختبار Plan4ModelHygiene46Tests): جدول
    /// Plan4 جديد بلا توكن ولا إعفاء مصنّف، أو فجوة ترقيم
    /// جديدة بلا قرار مسجل، يكسر الاختبار بدل أن يتسلل.
    /// الجداول القديمة كانت 104 بلا توكن؛ نقطة Claude 4
    /// مرحلة أولى (2026-12-28) أضافت RowVersion لخمسة
    /// جداول مالية، ومهمة 46 مرحلة ثانية (2026-12-29)
    /// لسبعة تالية في LegacyFinancialVersionProtectedTables
    /// فبقي 92 بلا توكن حمايتها دمج المزامنة الثلاثي.
    /// التوسيع مراحل بتصنيف صريح لكل جدول (توكن / إلحاقي
    /// معفى / ابن أب حامل توكن) واختبار يطابق النموذج،
    /// فلا ادعاء حماية لجدول لم يدخل بعد.
    /// </summary>
    public static class ModelHygieneRegistries
    {
        /// <summary>
        /// الجداول المالية القديمة حاملة توكن التزامن حتى
        /// الآن (نقطة 4 مرحلة أولى + مهمة 46 مرحلة ثانية).
        /// اختبارا نقطة 4 ومهمة 46 يطابقانها بالنموذج حرفيًا.
        /// </summary>
        public static readonly string[]
            LegacyFinancialVersionProtectedTables =
        {
            "Transactions",
            "TreasuryTransactions",
            "SupplierPayments",
            "OfficeExpenses",
            "PurchaseInvoices",
            // مرحلة ثانية 2026-12-29:
            "ContractPayments",
            "ProgressCertificates",
            "ContractorAgreements",
            "ChangeOrders",
            "ServiceProviderPayments",
            "MaterialReservationPayments",
            "Employees",
        };

        public enum VersionExemptionKind
        {
            /// <summary>إلحاقي: لا يُعدَّل بعد الإنشاء.</summary>
            AppendOnly,
            /// <summary>سطر ابن يُستبدل/يُحرَّر عبر أبيه
            /// حامل التوكن.</summary>
            ChildOfAggregate
        }

        public sealed record VersionExemption(
            string Table, VersionExemptionKind Kind,
            string ReasonArabic);

        public static readonly VersionExemption[]
            VersionExemptions =
        {
            new("Plan4GlJournalLines",
                VersionExemptionKind.AppendOnly,
                "سطور قيد مرحّل لا تُعدَّل؛ التصحيح بعكس مرتبط"),
            new("Plan4CrmOpportunityStageChanges",
                VersionExemptionKind.AppendOnly,
                "سجل انتقالات مرحلة إلحاقي"),
            new("Plan4EtaDocumentTransitions",
                VersionExemptionKind.AppendOnly,
                "سجل انتقالات حالة إلحاقي"),
            new("Plan4EtaSubmissionReceipts",
                VersionExemptionKind.AppendOnly,
                "إيصالات إرسال إلحاقية بمفتاح عدم تكرار"),
            new("Plan4FinanceCommitmentMovements",
                VersionExemptionKind.AppendOnly,
                "حركات التزام إلحاقية بمفتاح عدم تكرار"),
            new("Plan4FinanceOpenItemAllocations",
                VersionExemptionKind.AppendOnly,
                "تخصيصات إلحاقية بمفتاح عدم تكرار"),
            new("Plan4FinanceRetentionMovements",
                VersionExemptionKind.AppendOnly,
                "حركات احتجاز إلحاقية بمفتاح عدم تكرار"),
            new("Plan4OwnersAdvanceRefunds",
                VersionExemptionKind.AppendOnly,
                "كيان إلحاقي Plan4OwnersAppendOnlyEntity"),
            new("Plan4OwnersAdvanceRefundSources",
                VersionExemptionKind.AppendOnly,
                "مصادر استرداد إلحاقية"),
            new("Plan4OwnersFundExpenses",
                VersionExemptionKind.AppendOnly,
                "كيان إلحاقي Plan4OwnersAppendOnlyEntity"),
            new("Plan4OwnersFundTransfers",
                VersionExemptionKind.AppendOnly,
                "كيان إلحاقي Plan4OwnersAppendOnlyEntity"),
            new("Plan4OwnersManagementFeeBridges",
                VersionExemptionKind.AppendOnly,
                "كيان إلحاقي Plan4OwnersAppendOnlyEntity"),
            new("Plan4OwnersMaintenanceCompletions",
                VersionExemptionKind.AppendOnly,
                "كيان إلحاقي Plan4OwnersAppendOnlyEntity"),
            new("Plan4OwnersReceiptAllocations",
                VersionExemptionKind.AppendOnly,
                "تخصيصات إيصال إلحاقية"),
            new("Plan4OwnersResolutionBallots",
                VersionExemptionKind.AppendOnly,
                "أصوات قرار إلحاقية"),
            new("Plan4PortalAuditEntries",
                VersionExemptionKind.AppendOnly,
                "سجل تدقيق إلحاقي بسلسلة بصمات"),
            new("Plan4SiteControlEvidence",
                VersionExemptionKind.AppendOnly,
                "أدلة إلحاقية مرقمة داخل البند"),
            new("Plan4SiteControlHistory",
                VersionExemptionKind.AppendOnly,
                "تاريخ إلحاقي مرقم داخل البند"),
            new("Plan4CrmOfferLines",
                VersionExemptionKind.ChildOfAggregate,
                "سطور عرض تُحرَّر عبر العرض حامل التوكن"),
            new("Plan4HrHolidays",
                VersionExemptionKind.ChildOfAggregate,
                "إجازات تقويم تُستبدل عبر التقويم حامل التوكن"),
            new("Plan4HrPayslipLines",
                VersionExemptionKind.ChildOfAggregate,
                "سطور قسيمة تُبنى مع القسيمة حاملة التوكن"),
            new("Plan4FinanceRetentionTranches",
                VersionExemptionKind.ChildOfAggregate,
                "شرائح احتجاز عبر الاحتجاز حامل التوكن"),
            new("Plan4OwnersMaintenanceChecklistItems",
                VersionExemptionKind.ChildOfAggregate,
                "بنود قائمة عبر خطة الصيانة حاملة التوكن"),
            new("Plan4OwnersMaintenanceCompletionItems",
                VersionExemptionKind.ChildOfAggregate,
                "حالة بنود تنفيذ إلحاقي الأب"),
            new("Plan4OwnersMeetingAgendaItems",
                VersionExemptionKind.ChildOfAggregate,
                "بنود جدول أعمال عبر الاجتماع حامل التوكن"),
            new("Plan4OwnersMeetingAttendances",
                VersionExemptionKind.ChildOfAggregate,
                "حضور عبر الاجتماع حامل التوكن"),
        };

        public sealed record UniqueGapDecision(
            string Table, string Property,
            string ScopeArabic, string GateArabic);

        /// <summary>
        /// فجوات الترقيم التجاري بلا قيد فريد بعد مهمة 46.
        /// كلها جداول قائمة/منشورة: إضافة القيد قبل فحص
        /// تكرار على نسخة قد توقف الترحيل على بيانات
        /// حقيقية، فالبوابة فحص + قرار نطاق، والحجز نفسه
        /// صار من التسلسلات حيث يوجد مسار خدمة فوري.
        /// </summary>
        public static readonly UniqueGapDecision[]
            UniqueGapDecisions =
        {
            new("Clients", "ClientCode", "عالمي",
                "فحص تكرار على نسخة وحسم أي كود مكرر قائم بقرار قبل القيد؛ التوليد من الواجهة عند فتح النموذج فحجزه عند الحفظ تغيير مسار"),
            new("LicenseCostCalculationSnapshots",
                "ClientCode", "ليس ترقيمًا",
                "لقطة حساب لكل عميل تتكرر مشروعًا؛ لا قيد فريد عليها أبدًا"),
            new("DocumentExpiries", "DocumentNumber",
                "خارجي غير محسوم",
                "رقم مستند خارجي؛ نطاقه (نوع/جهة إصدار) قرار قبل أي قيد"),
            new("NewContracts", "ContractNumber",
                "داخل الجدول",
                "فحص تكرار على نسخة؛ خدمة إزالة تكرار العقود القائمة تشير لتكرارات تاريخية"),
            new("ProfessionalLicenseContracts",
                "ContractNumber", "داخل الجدول (LIC-سنة)",
                "فحص تكرار على نسخة قبل القيد؛ التوليد عند فتح النموذج"),
            new("ProfessionalSupervisionContracts",
                "ContractNumber", "داخل الجدول (SUP-سنة)",
                "فحص تكرار على نسخة قبل القيد؛ التوليد عند فتح النموذج"),
            new("PurchaseInvoices", "InvoiceNumber",
                "PI- مولّد عالميًا / يدوي للمورد",
                "قيد مفلتر على PI- فقط بعد فحص تكرار؛ قيد عالمي يكسر أرقام موردين متكررة مشروعًا"),
            new("ContractorCertificateInvoices",
                "DocumentNumber",
                "حتمي من الاتفاق ورقم المستخلص ونوعه",
                "فحص تكرار على نسخة ثم قيد فريد؛ الرقم مشتق لا محجوز"),
            new("ChangeOrders", "Number",
                "داخل المشروع",
                "الحجز من التسلسلات تم؛ القيد (ProjectId, Number) بعد فحص تكرار على نسخة"),
            new("ProgressCertificates", "Number",
                "داخل الاتفاق",
                "الحجز من التسلسلات تم؛ القيد (AgreementId, Number) بعد فحص تكرار على نسخة"),
            new("SiteNotes", "SnagNumber",
                "داخل المشروع للملاحظات Snag",
                "الحجز من التسلسلات تم؛ قيد مفلتر SnagNumber IS NOT NULL بعد فحص تكرار"),
            new("SiteProjects", "ProjectCode", "عالمي",
                "الحجز من التسلسلات تم؛ القيد بعد فحص تكرار وأكواد يدوية على نسخة"),
            new("SupplierPayments", "TransactionNumber",
                "pay- مولّد عالميًا",
                "قيد مفلتر على pay- بعد فحص تكرار؛ التوليد من الواجهة فحجزه عند الحفظ تغيير مسار"),
        };
    }
}
