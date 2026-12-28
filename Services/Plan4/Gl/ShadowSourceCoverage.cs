
namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهمة 48: سجل تغطية مصادر الظلي. كل جدول في
    /// قاعدة التشغيل مصنّف صراحة: مصدر أولي يُقرأ ويُرحَّل،
    /// أو مرآة/مكوّن يُستبعد حتى لا يتضاعف العدّ، أو شروط/
    /// تقدير بلا حركة، أو قرار محاسبي غير موقّع يُذكر ولا
    /// يُخترع، أو غير مالي، أو مخرجات الظلي نفسه. «غير
    /// مصنّف = 0» بوابة: أي DbSet جديد بلا تصنيف هنا يسقط
    /// اختبار التغطية حتى يُحسم مصيره صراحة، فلا مصدر مال
    /// يسقط صامتًا من الدفتر الظلي المحفوظ.
    /// </summary>
    public enum ShadowSourceDisposition
    {
        /// <summary>مصدر أولي يقرأه المحول ويرحّله بقاعدة مؤرخة.</summary>
        Mapped,
        /// <summary>مرآة أو مكوّن لمصدر أولي؛ استبعاده منع ازدواج.</summary>
        MirrorOrComponent,
        /// <summary>شروط/اتفاق بلا التزام حتى مستند لاحق.</summary>
        TermsOnly,
        /// <summary>تقدير/خطة/عرض سعر بلا حركة مالية.</summary>
        EstimateOrPlan,
        /// <summary>مال حقيقي معالجته قرار محاسبي غير موقّع؛ يُعدّ ويُعلن ولا يُرحَّل.</summary>
        PendingDecision,
        /// <summary>مخرجات خطة 4 الظلية نفسها لا مصدر تشغيلي.</summary>
        ShadowOwn,
        /// <summary>بيانات غير مالية (مرجع/سير عمل/مرفقات/مستخدمون).</summary>
        NonMoney
    }

    /// <summary>تصنيف جدول واحد بسببه العربي الصريح.</summary>
    public sealed record ShadowSourceClassification(
        string EntityName,
        ShadowSourceDisposition Disposition,
        string NoteAr);

    /// <summary>سجل التغطية الكامل وبوابة «غير مصنّف = 0».</summary>
    public static class ShadowSourceCoverage
    {
        private static readonly ShadowSourceClassification[] Classified =
        {
            new("BoqLine", ShadowSourceDisposition.TermsOnly, "جدول كميات تعاقدي؛ الالتزام عند اعتماد مستخلص"),
            new("CashFlowPlanItem", ShadowSourceDisposition.EstimateOrPlan, "خطة تدفق نقدي تقديرية لا حركة"),
            new("CertificateDeduction", ShadowSourceDisposition.MirrorOrComponent, "مكون خصومات المستخلص داخل قيده"),
            new("CertificateLine", ShadowSourceDisposition.MirrorOrComponent, "سطور المستخلص؛ الالتزام من رأس المستخلص مرة واحدة"),
            new("CertificatePaymentAllocation", ShadowSourceDisposition.MirrorOrComponent, "تخصيص دفعة قائمة؛ النقد من دفعة المورد نفسها"),
            new("ChangeOrder", ShadowSourceDisposition.TermsOnly, "أمر تغيير؛ أتعابه بمرآة الاستحقاق وتكلفته بمستخلص/مصروف لاحق"),
            new("ChangeOrderLine", ShadowSourceDisposition.TermsOnly, "سطور أمر تغيير"),
            new("ContractPayment", ShadowSourceDisposition.PendingDecision, "دفعة عقد بلا هوية مورد/مقاول مربوطة؛ تحتاج قرار ربط الطرف أو مرآتها"),
            new("ContractorAgreement", ShadowSourceDisposition.TermsOnly, "شروط اتفاق مقاول؛ الالتزام عند اعتماد مستخلص بفاتورته"),
            new("ContractorCertificateInvoice", ShadowSourceDisposition.MirrorOrComponent, "فاتورة المستخلص المستقلة؛ الالتزام مرة واحدة من المستخلص، والإشعار الدائن معلّق"),
            new("GlAccountEntity", ShadowSourceDisposition.ShadowOwn, "قيود/شجرة الدفتر الظلي المحفوظ نفسه"),
            new("GlJournalEntryEntity", ShadowSourceDisposition.ShadowOwn, "قيود/شجرة الدفتر الظلي المحفوظ نفسه"),
            new("GlJournalLineEntity", ShadowSourceDisposition.ShadowOwn, "قيود/شجرة الدفتر الظلي المحفوظ نفسه"),
            new("GlPeriodEntity", ShadowSourceDisposition.ShadowOwn, "قيود/شجرة الدفتر الظلي المحفوظ نفسه"),
            new("LicenseCostCalculationSnapshot", ShadowSourceDisposition.EstimateOrPlan, "تكاليف استرشادية تقديرية لا حركة"),
            new("LicenseCostItem", ShadowSourceDisposition.EstimateOrPlan, "بنود تكلفة ترخيص مرجعية"),
            new("MaterialMovement", ShadowSourceDisposition.MirrorOrComponent, "حركة كمية؛ التكلفة من مصروف الموقع المنشئ لها"),
            new("MaterialReservation", ShadowSourceDisposition.TermsOnly, "حجز خامة؛ الأثر عند الدفع/التنفيذ"),
            new("MaterialReservationPayment", ShadowSourceDisposition.PendingDecision, "دفع حجز خامة نيابة عن العميل: مسترد عميل أم دفعة مقدمة لمورد — قرار غير موقّع"),
            new("OfficeExpense", ShadowSourceDisposition.Mapped, "مصروف مكتب مدفوع؛ الشخصي معلّق بقرار"),
            new("OwnersCharge", ShadowSourceDisposition.PendingDecision, "مطالبات اتحاد ملاك: أموال صندوق الاتحاد لا المكتب — فصل الصندوق قرار غير موقّع"),
            new("OwnersChargeLine", ShadowSourceDisposition.MirrorOrComponent, "سطور مطالبة اتحاد؛ تُعدّ المطالبة رأسها محظورة بقرار فصل الصندوق فلا تُعدّ سطورها ثانية"),
            new("OwnersExpense", ShadowSourceDisposition.PendingDecision, "مصروف اتحاد ملاك من صندوقه — قرار فصل غير موقّع"),
            new("OwnersFeePlan", ShadowSourceDisposition.TermsOnly, "خطة رسوم اتحاد؛ الأثر عند إصدار مطالبة"),
            new("OwnersPayment", ShadowSourceDisposition.PendingDecision, "تحصيل اتحاد ملاك لصندوقه لا لخزينة المكتب — قرار فصل غير موقّع"),
            new("PartnerCurrentEntry", ShadowSourceDisposition.PendingDecision, "حساب جارٍ شريك: قيوده الظلية وقوائمه مبنية (مهمة 74، رقابيا 3104/3105 ببُعد شريك)؛ ربط مصدر التشغيل وتفعيله قرار غير موقّع"),
            new("PartnerDistribution", ShadowSourceDisposition.PendingDecision, "توزيع أرباح شركاء: قيد التوزيع/الاعتمادات الظلي مبني (مهمة 74) ومعالجة مقابل العمل/العائد اختيار صريح؛ تفعيل مصدر التشغيل قرار غير موقّع"),
            new("PartnerDistributionLine", ShadowSourceDisposition.MirrorOrComponent, "سطور توزيع شركاء؛ يُعدّ التوزيع رأسه محظورًا بقرار تفعيل مصدره فلا تُعدّ سطوره ثانية"),
            new("Plan4CrmFollowUpEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4CrmOfferEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4CrmOfferLineEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4CrmOpportunityEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4CrmOpportunityStageChangeEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4EtaDocumentEntity", ShadowSourceDisposition.PendingDecision, "مستند فاتورة إلكترونية ضريبي؛ لحظة الاعتراف بالإيراد/الضريبة قرار غير موقّع"),
            new("Plan4EtaDocumentTransitionEntity", ShadowSourceDisposition.MirrorOrComponent, "انتقالات حالة مستند إلكتروني؛ يُعدّ المستند رأسه محظورًا بقرار الاعتراف فلا تُعدّ انتقالاته ثانية"),
            new("Plan4EtaSubmissionReceiptEntity", ShadowSourceDisposition.MirrorOrComponent, "إيصالات إرسال فاتورة إلكترونية؛ مكوّن مستندها المحظور بقرار الاعتراف لا مصدر مال مستقل"),
            new("Plan4FinanceCommitmentEntity", ShadowSourceDisposition.ShadowOwn, "مخرجات مالية ظلية خطة 4 لا مصدر تشغيلي"),
            new("Plan4FinanceCommitmentMovementEntity", ShadowSourceDisposition.ShadowOwn, "مخرجات مالية ظلية خطة 4 لا مصدر تشغيلي"),
            new("Plan4FinanceOpenItemAllocationEntity", ShadowSourceDisposition.ShadowOwn, "مخرجات مالية ظلية خطة 4 لا مصدر تشغيلي"),
            new("Plan4FinanceOpenItemEntity", ShadowSourceDisposition.ShadowOwn, "مخرجات مالية ظلية خطة 4 لا مصدر تشغيلي"),
            new("Plan4FinanceRetentionEntity", ShadowSourceDisposition.ShadowOwn, "مخرجات مالية ظلية خطة 4 لا مصدر تشغيلي"),
            new("Plan4FinanceRetentionMovementEntity", ShadowSourceDisposition.ShadowOwn, "مخرجات مالية ظلية خطة 4 لا مصدر تشغيلي"),
            new("Plan4FinanceRetentionTrancheEntity", ShadowSourceDisposition.ShadowOwn, "مخرجات مالية ظلية خطة 4 لا مصدر تشغيلي"),
            new("Plan4HrEngineerCapacityEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4HrHolidayEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4HrLeavePolicyEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4HrLeaveRequestEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4HrPayrollRunEntity", ShadowSourceDisposition.PendingDecision, "مسير رواتب ظلي؛ قيد استحقاقه مبني (مهمة 73) واختيار أساس الاعتراف استحقاقًا أم نقديًا حتى لا يتضاعف مصروف الرواتب قرار غير موقّع"),
            new("Plan4HrPayslipEntity", ShadowSourceDisposition.MirrorOrComponent, "قسائم رواتب؛ تُعدّ مسيرها رأسه محظورًا بقرار أساس الاعتراف فلا تُعدّ قسائمها ثانية"),
            new("Plan4HrPayslipLineEntity", ShadowSourceDisposition.MirrorOrComponent, "سطور قسائم رواتب؛ مكوّن مسيرها المحظور بقرار أساس الاعتراف"),
            new("Plan4HrTimesheetEntryEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4HrWorkCalendarEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4OwnersAsset", ShadowSourceDisposition.NonMoney, "سجل أصل مشترك وحوكمة صيانة بلا حركة مال (مهمة 59)"),
            new("Plan4OwnersManagementFeeBridge", ShadowSourceDisposition.Mapped, "جسر أتعاب الإدارة الوحيد من صندوق الاتحاد إلى إيراد المكتب بقيد ظلي اتحاد×صندوق (مهمة 60)"),
            new("Plan4OwnersAdvanceRefund", ShadowSourceDisposition.Mapped, "رد دفع مقدم؛ قيد ظلي اتحاد×صندوق في بانٍ ظلي الاتحاد (مهمة 60)"),
            new("Plan4OwnersAdvanceRefundSource", ShadowSourceDisposition.MirrorOrComponent, "مصادر رد دفع مقدم؛ يُعدّ الرد رأسه محظورًا بقرار فصل الصندوق فلا تُعدّ مصادره ثانية"),
            new("Plan4OwnersAssociation", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersBankAccount", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersBankStatementLine", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersBudget", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersBudgetLine", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersClaim", ShadowSourceDisposition.Mapped, "مطالبة وحدة؛ قيد ظلي اتحاد×صندوق في بانٍ ظلي الاتحاد (مهمة 60)"),
            new("Plan4OwnersFeeCorrectionNotice", ShadowSourceDisposition.MirrorOrComponent, "إشعار تصحيح رسوم؛ أثره عند تطبيقه في المطالبة التكميلية أو تخفيض المطالبة نفسها، فلا قيد مستقل يضاعف الفرق"),
            new("Plan4OwnersFeePlan", ShadowSourceDisposition.TermsOnly, "هوية خطة رسوم اتحاد؛ الأثر عند إصدار مطالبة من إصدار معتمد"),
            new("Plan4OwnersFeePlanComponent", ShadowSourceDisposition.TermsOnly, "مكوّن مبلغ داخل إصدار خطة رسوم؛ لا التزام حتى مطالبة"),
            new("Plan4OwnersFeePlanVersion", ShadowSourceDisposition.TermsOnly, "إصدار خطة رسوم مؤرخ بسند قرار؛ لا التزام حتى مطالبة"),
            new("Plan4OwnersFundAccountLink", ShadowSourceDisposition.NonMoney, "ربط صندوق اتحاد بحسابه البنكي/النقدي مؤرخًا؛ مرجع حساب لا حركة مال"),
            new("Plan4OwnersFundOpeningRecord", ShadowSourceDisposition.PendingDecision, "افتتاحي صندوق اتحاد بمحضر؛ إدخاله ظلي المكتب أو دفتر الاتحاد المنفصل قرار فصل صندوق غير موقّع"),
            new("Plan4OwnersPerson", ShadowSourceDisposition.NonMoney, "سجل شخص مرتبط باتحاد؛ لا حركة مال بذاته"),
            new("Plan4OwnersUnitOwnership", ShadowSourceDisposition.NonMoney, "ملكية/علاقة شخص بوحدة مؤرخة بسند؛ لا حركة مال بذاتها"),
            new("Plan4OwnersCollectionPolicy", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersFund", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersFundExpense", ShadowSourceDisposition.Mapped, "مصروف صندوق؛ قيد ظلي اتحاد×صندوق في بانٍ ظلي الاتحاد (مهمة 60)"),
            new("Plan4OwnersFundTransfer", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersInstallmentPlan", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersMaintenanceChecklistItem", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersMaintenanceCompletion", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersMaintenanceCompletionItem", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersMaintenancePlan", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersMeeting", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersMeetingAgendaItem", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersMeetingAttendance", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersPeriodClose", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersProxyGrant", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersQuorumRule", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersReceipt", ShadowSourceDisposition.Mapped, "إيصال/دفع مقدم؛ قيد ظلي اتحاد×صندوق في بانٍ ظلي الاتحاد (مهمة 60)"),
            new("Plan4OwnersReceiptAllocation", ShadowSourceDisposition.Mapped, "تخصيص تحصيل؛ قيد ظلي اتحاد×صندوق في بانٍ ظلي الاتحاد (مهمة 60)"),
            new("Plan4OwnersResolution", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersResolutionBallot", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersUnit", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersVendor", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersVendorContract", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersVendorInvoice", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4OwnersWorkOrder", ShadowSourceDisposition.PendingDecision, "دفتر اتحاد ملاك ظلي مستقل؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع"),
            new("Plan4PortalAnnouncementEntity", ShadowSourceDisposition.NonMoney, "إعلان اتحاد عبر البوابة؛ لا حركة مال"),
            new("Plan4PortalAuditEntity", ShadowSourceDisposition.NonMoney, "سجل تدقيق عمليات بوابة بلا مبالغ؛ لا حركة مال"),
            new("Plan4PortalClientRequestEntity", ShadowSourceDisposition.NonMoney, "طلب عميل عبر البوابة؛ لا التزام حتى مستند مكتب لاحق"),
            new("Plan4PortalDocumentEntity", ShadowSourceDisposition.NonMoney, "مستند منشور لعميل عبر البوابة؛ لا حركة مال"),
            new("Plan4PortalGrantEntity", ShadowSourceDisposition.NonMoney, "منحة وصول بوابة؛ لا حركة مال"),
            new("Plan4PortalIdempotencyEntity", ShadowSourceDisposition.NonMoney, "سجل عدم تكرار عمليات بوابة ببصمة فقط؛ لا حركة مال"),
            new("Plan4PortalMaintenanceRequestEntity", ShadowSourceDisposition.NonMoney, "طلب صيانة عبر البوابة؛ لا التزام حتى أمر عمل/مصروف لاحق"),
            new("Plan4PortalPaymentNotificationEntity", ShadowSourceDisposition.TermsOnly, "إشعار دفع عميل للتحقق فقط بلا أثر على رصيد أو قيد حتى يعتمده المكتب بمستنده الداخلي؛ قراءته مع مستند الاعتماد تضاعف النقد"),
            new("Plan4SiteControlEvidenceEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4SiteControlHistoryEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("Plan4SiteControlItemEntity", ShadowSourceDisposition.NonMoney, "بيانات خطة 4 غير مالية مباشرة"),
            new("ProgressCertificate", ShadowSourceDisposition.Mapped, "مستخلص مقاول معتمد على المكتب: إجمالي/محتجز/خصومات/استرداد دفعة"),
            new("PurchaseInvoice", ShadowSourceDisposition.Mapped, "استحقاق مورد على المكتب"),
            new("PurchaseInvoiceItem", ShadowSourceDisposition.MirrorOrComponent, "سطور الفاتورة؛ الاستحقاق من رأس الفاتورة مرة واحدة"),
            new("RetentionEvent", ShadowSourceDisposition.MirrorOrComponent, "احتجاز داخل قيد المستخلص؛ الإفراج إعادة تصنيف داخل رقابي الموردين"),
            new("ServiceProviderAssignment", ShadowSourceDisposition.TermsOnly, "إسناد خدمة بأجر متفق؛ لا أثر محاسبي تلقائي بقرار موثّق في النموذج"),
            new("ServiceProviderPayment", ShadowSourceDisposition.PendingDecision, "مدفوع مقدم خدمة بلا أثر محاسبي تلقائي بقرار موثّق؛ الإثبات بقرار المكتب"),
            new("SiteProjectExpense", ShadowSourceDisposition.Mapped, "تكلفة مشروع أو مسترد من العميل؛ دفع العميل مباشرة خارج ظلي المكتب"),
            new("SupervisionFeeAccrual", ShadowSourceDisposition.MirrorOrComponent, "سجل استحقاق أتعاب إلحاقي؛ مصدر الظلي مرآته على حساب العميل حتى لا يتضاعف"),
            new("SupervisionFeeCollection", ShadowSourceDisposition.MirrorOrComponent, "ربط تحصيل قائم بعقد إشراف؛ النقد من حركة العميل"),
            new("SupplierPayment", ShadowSourceDisposition.Mapped, "سداد مورد/دفعة مقدمة لمقاول بحسب التخصيص"),
            new("SupplierQuote", ShadowSourceDisposition.EstimateOrPlan, "عرض سعر لا التزام"),
            new("SupplierQuoteEvent", ShadowSourceDisposition.EstimateOrPlan, "أحداث عرض سعر"),
            new("SupplierQuoteLine", ShadowSourceDisposition.EstimateOrPlan, "سطور عرض سعر"),
            new("SupplierQuoteRequest", ShadowSourceDisposition.EstimateOrPlan, "طلب عروض أسعار لا التزام"),
            new("Transaction", ShadowSourceDisposition.Mapped, "حركات العملاء: استحقاق أتعاب/تحصيل، وباقي الأنواع مرايا أو معلّقة بحسب الربط"),
            new("TreasuryTransaction", ShadowSourceDisposition.Mapped, "الخزينة: مباشر (إيداع/سحب/تحويل) يُرحَّل، والمرايا تُستبعد بسبب"),
        };

        // جداول غير مالية: مرجعيات وسير عمل ومرفقات ومستخدمون
        // وعقود/أطراف بلا حركة مال بذاتها (حركتها في مستنداتها
        // المصنّفة أعلاه).
        private static readonly string[] NonMoneyEntities =
        {
            "AccountingNoteTemplate", "AppMetaEntry", "AuditEntry", "Authority",
            "BrickMaterial", "CertificateEvent", "ChangeOrderEvent", "Client",
            "ClientModelConfiguration", "DocumentExpiry", "DocumentExpiryEvent", "Employee",
            "EmployeeFile", "Engineer", "LandLicenseContract", "LicenseActivity",
            "LicenseCity", "LicenseDetail", "NewContract", "Notification",
            "NotificationDismissal", "OwnersAssociation", "OwnersUnit", "Partner",
            "PartnerProjectMembership", "PartnerSharePeriod", "Plan4NumberSequenceEntity", "Plan4SiteEscalationOutboxEntity",
            "ProfessionalLicenseContract",
            "ProfessionalSupervisionContract", "QuantityTakeoff", "ServiceProvider", "SiteAttachment",
            "SiteAuditLog", "SiteDailyLog", "SiteNote", "SiteNoteEvent",
            "SiteProject", "SiteProjectStage", "SiteProjectType", "SiteStagePause",
            "SiteWorkflowTemplate", "SiteWorkflowTemplateStage", "SnagReport", "SnagReportSignature",
            "SupervisionContract", "SupervisionFeeItem", "SupervisionFeeTermsHistory", "SupervisionItem",
            "SupplierOrContractor", "TemplatePlaceholderMapping", "TodoItem", "TreasuryAccount",
            "User", "Wall", "WallDeduction", "Workflow",
            "WorkflowAttachment", "WorkflowHistory", "WorkflowMovement", "WorkflowStage",
            "WorkflowStep", "WorkflowTemplate", "WorkflowTemplateStage", "WorkflowTemplateStep",
            "WorkflowType"
        };

        /// <summary>كل التصنيفات بما فيها غير المالي.</summary>
        public static IReadOnlyList<ShadowSourceClassification> All =>
            Classified.Concat(NonMoneyEntities.Select(name =>
                new ShadowSourceClassification(name,
                    ShadowSourceDisposition.NonMoney,
                    "غير مالي بذاته؛ أي مال مرتبط به في مستنده المصنّف.")))
                .OrderBy(c => c.EntityName, StringComparer.Ordinal)
                .ToList();

        /// <summary>تصنيف جدول باسمه أو null إن كان غير مصنّف.</summary>
        public static ShadowSourceClassification? Find(string entityName) =>
            All.FirstOrDefault(c => string.Equals(
                c.EntityName, entityName, StringComparison.Ordinal));

        /// <summary>
        /// أسماء الجداول غير المصنّفة من قائمة معطاة (أسماء
        /// كيانات DbSet في AppDbContext عادة)؛ فارغة تعني
        /// «غير مصنّف = 0».
        /// </summary>
        public static IReadOnlyList<string> Unclassified(
            IEnumerable<string> entityNames) =>
            (entityNames ?? Enumerable.Empty<string>())
                .Where(name => Find(name) is null)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();

        /// <summary>القرارات المحاسبية غير الموقّعة مجمّعة بأسبابها.</summary>
        public static IReadOnlyList<ShadowSourceClassification>
            PendingDecisions => All
                .Where(c => c.Disposition ==
                    ShadowSourceDisposition.PendingDecision)
                .ToList();
    }
}
