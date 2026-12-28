// تكوين النموذج: فهارس وقيود حذف مقيد وتسعير التراخيص وأتعاب الإشراف.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.IO;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Quantity;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.ServiceProviders;
using SimpleAccountingAppNew.Services;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew
{
    public partial class AppDbContext
    {
        /// <summary>
        /// القطعة الأولى المتتابعة من جسم OnModelCreating الأصلي:
        /// فهارس وقيود الحذف المقيد وتسعير التراخيص وأتعاب الإشراف.
        /// </summary>
        private void ConfigureModelIndexesAndFees(ModelBuilder modelBuilder)
        {
            // سجل التدقيق (بند 6): فهرس فريد لسلسلة الجهاز/المقطع
            // يمنع تسلسلين بنفس الرقم، وفهارس بحث الشاشة. لا
            // مفاتيح خارجية: السطر لقطة تاريخية لا يتبع حذف كيان
            // ولا يُعاد توجيهه بإعادة ترقيم.
            modelBuilder.Entity<AuditEntry>()
                .HasIndex(a => new { a.DeviceId, a.SegmentId, a.Sequence })
                .IsUnique();
            modelBuilder.Entity<AuditEntry>()
                .HasIndex(a => a.OccurredAtUtc);
            modelBuilder.Entity<AuditEntry>()
                .HasIndex(a => new { a.EntityType, a.EntityKey });
            modelBuilder.Entity<AuditEntry>()
                .HasIndex(a => a.CorrelationId);

            // تخطيط التدفق النقدي (بند 9): فهرس مصدر لمنع بندي
            // تخطيط لنفس المرشح، وفهرس تاريخ للفترات. لا مفاتيح
            // خارجية: مصدر حُذف يظهر «منتهيًا» لا شبحًا ولا كسرًا.
            modelBuilder.Entity<CashFlowPlanItem>()
                .HasIndex(i => new { i.SourceKind, i.SourceKey })
                .IsUnique()
                .HasFilter("\"SourceKind\" <> 'Manual' AND \"SourceKey\" IS NOT NULL");
            modelBuilder.Entity<CashFlowPlanItem>()
                .HasIndex(i => i.ExpectedDate);

            // ملاحظات التسليم (بند 10): حدث البند لا يُحذف تبعًا
            // لملاحظته (Restrict) حتى لا يضيع التاريخ بحذف صف،
            // وفهارس قائمة المشروع وحالته وجولته.
            modelBuilder.Entity<SiteNote>()
                .HasIndex(n => new { n.ProjectId, n.IsSnag });
            modelBuilder.Entity<SiteNoteEvent>()
                .HasIndex(e => new { e.NoteId, e.OccurredAtUtc });
            modelBuilder.Entity<SiteNoteEvent>()
                .HasIndex(e => new { e.ProjectId, e.OccurredAtUtc });
            modelBuilder.Entity<SiteNoteEvent>()
                .HasOne(e => e.Note).WithMany()
                .HasForeignKey(e => e.NoteId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SnagReport>()
                .HasIndex(r => new { r.ProjectId, r.GeneratedAtUtc });
            modelBuilder.Entity<SnagReportSignature>()
                .HasIndex(x => x.ReportId);

            // أوامر التغيير (بند 7): لا قيد فريد على الرقم
            // (جهازان رقّما معًا = لاحقة عرض لا رفض مزامنة)،
            // وحذف مشروع/مرحلة/أمر مرتبط مقيد حتى لا يضيع
            // اعتماد موقّع تبعًا لحذف صف.
            modelBuilder.Entity<ChangeOrder>()
                .HasIndex(o => new { o.ProjectId, o.Number });
            modelBuilder.Entity<ChangeOrder>()
                .HasIndex(o => new { o.ProjectId, o.State });
            modelBuilder.Entity<ChangeOrder>()
                .HasOne(o => o.Project).WithMany()
                .HasForeignKey(o => o.ProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ChangeOrder>()
                .HasOne(o => o.Stage).WithMany()
                .HasForeignKey(o => o.StageId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ChangeOrderLine>()
                .HasIndex(l => new { l.ChangeOrderId, l.SortOrder });
            modelBuilder.Entity<ChangeOrderLine>()
                .HasOne(l => l.ChangeOrder).WithMany(o => o.Lines)
                .HasForeignKey(l => l.ChangeOrderId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ChangeOrderEvent>()
                .HasIndex(e => new { e.ChangeOrderId, e.OccurredAtUtc });
            modelBuilder.Entity<ChangeOrderEvent>()
                .HasIndex(e => new { e.ProjectId, e.OccurredAtUtc });
            modelBuilder.Entity<ChangeOrderEvent>()
                .HasOne(e => e.ChangeOrder).WithMany()
                .HasForeignKey(e => e.ChangeOrderId)
                .OnDelete(DeleteBehavior.Restrict);

            // انتهاء المستندات (بند 11): حذف موظف/مهندس/سجل
            // سابق مقيد حتى لا تضيع سلسلة تجديد أو بطاقة
            // موظف تبعًا لحذف صف؛ والحدث لا يُحذف تبعًا لسجله.
            modelBuilder.Entity<DocumentExpiry>()
                .HasIndex(d => new { d.State, d.ExpiryDate });
            modelBuilder.Entity<DocumentExpiry>()
                .HasIndex(d => d.EmployeeId);
            modelBuilder.Entity<DocumentExpiry>()
                .HasOne(d => d.Employee).WithMany()
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<DocumentExpiry>()
                .HasOne(d => d.Engineer).WithMany()
                .HasForeignKey(d => d.EngineerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<DocumentExpiry>()
                .HasOne(d => d.RenewedFrom).WithMany()
                .HasForeignKey(d => d.RenewedFromId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<DocumentExpiryEvent>()
                .HasIndex(e => new { e.DocumentExpiryId, e.OccurredAtUtc });
            modelBuilder.Entity<DocumentExpiryEvent>()
                .HasOne(e => e.DocumentExpiry).WithMany()
                .HasForeignKey(e => e.DocumentExpiryId)
                .OnDelete(DeleteBehavior.Restrict);

            // عروض الموردين (بند 13): حذف طلب/عرض/مورد مرتبط
            // مقيد حتى لا يضيع قرار معتمد؛ والعرض المختار
            // رابط مقيد لا يختفي تبعًا لحذف.
            modelBuilder.Entity<SupplierQuoteRequest>()
                .HasIndex(r => new { r.State, r.CreatedAtUtc });
            modelBuilder.Entity<SupplierQuoteRequest>()
                .HasOne(r => r.SiteProject).WithMany()
                .HasForeignKey(r => r.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuoteRequest>()
                .HasOne(r => r.Client).WithMany()
                .HasForeignKey(r => r.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuoteRequest>()
                .HasOne(r => r.SelectedQuote).WithMany()
                .HasForeignKey(r => r.SelectedQuoteId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuote>()
                .HasIndex(q => new { q.RequestId, q.SupplierId });
            modelBuilder.Entity<SupplierQuote>()
                .HasOne(q => q.Request).WithMany(r => r.Quotes)
                .HasForeignKey(q => q.RequestId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuote>()
                .HasOne(q => q.Supplier).WithMany()
                .HasForeignKey(q => q.SupplierId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuote>()
                .HasOne(q => q.SupersedesQuote).WithMany()
                .HasForeignKey(q => q.SupersedesQuoteId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuoteLine>()
                .HasIndex(l => new { l.QuoteId, l.SortOrder });
            modelBuilder.Entity<SupplierQuoteLine>()
                .HasOne(l => l.Quote).WithMany(q => q.Lines)
                .HasForeignKey(l => l.QuoteId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupplierQuoteEvent>()
                .HasIndex(e => new { e.RequestId, e.OccurredAtUtc });
            modelBuilder.Entity<SupplierQuoteEvent>()
                .HasOne(e => e.Request).WithMany()
                .HasForeignKey(e => e.RequestId)
                .OnDelete(DeleteBehavior.Restrict);

            // اتحاد الملاك: كود وحدة فريد داخل اتحاده، وسطر
            // واحد لكل وحدة في المطالبة، وحذف مقيد في كل
            // الاتجاهات حتى لا يضيع تاريخ مطالبات/سداد تبعًا
            // لحذف اتحاد أو وحدة أو مطالبة.
            modelBuilder.Entity<OwnersUnit>()
                .HasIndex(u => new { u.AssociationId, u.UnitCode })
                .IsUnique();
            modelBuilder.Entity<OwnersUnit>()
                .HasOne(u => u.Association).WithMany(a => a.Units)
                .HasForeignKey(u => u.AssociationId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersCharge>()
                .HasIndex(c => new { c.AssociationId, c.DueDate });
            modelBuilder.Entity<OwnersCharge>()
                .HasOne(c => c.Association).WithMany(a => a.Charges)
                .HasForeignKey(c => c.AssociationId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersChargeLine>()
                .HasIndex(l => new { l.ChargeId, l.UnitId })
                .IsUnique();
            modelBuilder.Entity<OwnersChargeLine>()
                .HasIndex(l => l.UnitId);
            modelBuilder.Entity<OwnersChargeLine>()
                .HasOne(l => l.Charge).WithMany(c => c.Lines)
                .HasForeignKey(l => l.ChargeId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersChargeLine>()
                .HasOne(l => l.Unit).WithMany(u => u.ChargeLines)
                .HasForeignKey(l => l.UnitId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersPayment>()
                .HasIndex(p => new { p.ChargeLineId, p.PaidAt });
            // عكس سداد قائم PAY (مهمة 57 موجة ثانية):
            // فهرس السدادات الفعالة على السطر.
            modelBuilder.Entity<OwnersPayment>()
                .HasIndex(p => new
                    { p.ChargeLineId, p.IsReversed });
            modelBuilder.Entity<OwnersPayment>()
                .HasOne(p => p.ChargeLine).WithMany(l => l.Payments)
                .HasForeignKey(p => p.ChargeLineId)
                .OnDelete(DeleteBehavior.Restrict);
            // إدارة مستمرة: فترة خطة الرسوم الواحدة لا تتولد
            // مرتين (قيد فريد خطة+استحقاق؛ المطالبات اليدوية
            // FeePlanId فيها null فلا يقيّدها)، وحذف اتحاد/خطة
            // مرتبط بمصروفات/فترات مقيد حتى لا يضيع تاريخ
            // الصندوق أو فترات مولَّدة تبعًا لحذف صف.
            modelBuilder.Entity<OwnersCharge>()
                .HasIndex(c => new { c.FeePlanId, c.DueDate })
                .IsUnique();
            modelBuilder.Entity<OwnersCharge>()
                .HasOne(c => c.FeePlan).WithMany(f => f.Charges)
                .HasForeignKey(c => c.FeePlanId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersFeePlan>()
                .HasIndex(f => new { f.AssociationId, f.IsActive });
            modelBuilder.Entity<OwnersFeePlan>()
                .HasOne(f => f.Association).WithMany(a => a.FeePlans)
                .HasForeignKey(f => f.AssociationId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OwnersExpense>()
                .HasIndex(e => new { e.AssociationId, e.ExpenseDate });
            modelBuilder.Entity<OwnersExpense>()
                .HasOne(e => e.Association).WithMany(a => a.Expenses)
                .HasForeignKey(e => e.AssociationId)
                .OnDelete(DeleteBehavior.Restrict);

            // مقدم خدمة: حذف مقيد في كل الاتجاهات حتى لا يضيع
            // تاريخ خدمات/مدفوعات تبعًا لحذف مقدم خدمة أو عميل
            // أو عقد مرتبط؛ الإيقاف/الإلغاء بسبب هو المسار.
            modelBuilder.Entity<ServiceProviderAssignment>()
                .HasIndex(a => new { a.ServiceProviderId, a.AssignedDate });
            modelBuilder.Entity<ServiceProviderAssignment>()
                .HasIndex(a => a.ClientId);
            modelBuilder.Entity<ServiceProviderAssignment>()
                .HasIndex(a => a.ContractId);
            modelBuilder.Entity<ServiceProviderAssignment>()
                .HasOne(a => a.ServiceProvider).WithMany(p => p.Assignments)
                .HasForeignKey(a => a.ServiceProviderId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ServiceProviderAssignment>()
                .HasOne(a => a.Client).WithMany()
                .HasForeignKey(a => a.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ServiceProviderAssignment>()
                .HasOne(a => a.Contract).WithMany()
                .HasForeignKey(a => a.ContractId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ServiceProviderPayment>()
                .HasIndex(p => new { p.AssignmentId, p.PaidDate });
            modelBuilder.Entity<ServiceProviderPayment>()
                .HasOne(p => p.Assignment).WithMany(a => a.Payments)
                .HasForeignKey(p => p.AssignmentId)
                .OnDelete(DeleteBehavior.Restrict);

            // مستخلصات مقاولين BOQ (بند 8): لا قيد فريد على
            // رقم المستخلص داخل الاتفاق (جهازان رقّما معًا =
            // لاحقة عرض لا رفض مزامنة)، لكن فاتورة المستخلص
            // وإشعارها الدائن بقيد فريد (مستخلص + نوع) حتى
            // لا يتضاعف الالتزام باعتماد أو عكس مكرر ولو
            // من جهازين. حذف مشروع/مرحلة/اتفاق/مستخلص مرتبط
            // مقيد حتى لا يضيع التزام معتمد تبعًا لحذف صف.
            modelBuilder.Entity<ContractorAgreement>()
                .HasIndex(a => new { a.ProjectId, a.SupplierOrContractorId });
            modelBuilder.Entity<ContractorAgreement>()
                .HasOne(a => a.Project).WithMany()
                .HasForeignKey(a => a.ProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ContractorAgreement>()
                .HasOne(a => a.Stage).WithMany()
                .HasForeignKey(a => a.StageId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<BoqLine>()
                .HasIndex(l => new { l.AgreementId, l.SortOrder });
            modelBuilder.Entity<BoqLine>()
                .HasOne(l => l.Agreement).WithMany(a => a.Lines)
                .HasForeignKey(l => l.AgreementId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ProgressCertificate>()
                .HasIndex(c => new { c.AgreementId, c.Number });
            modelBuilder.Entity<ProgressCertificate>()
                .HasIndex(c => new { c.AgreementId, c.State });
            modelBuilder.Entity<ProgressCertificate>()
                .HasOne(c => c.Agreement).WithMany()
                .HasForeignKey(c => c.AgreementId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<CertificateLine>()
                .HasIndex(l => new { l.CertificateId, l.SortOrder });
            modelBuilder.Entity<CertificateLine>()
                .HasOne(l => l.Certificate).WithMany(c => c.Lines)
                .HasForeignKey(l => l.CertificateId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<CertificateDeduction>()
                .HasIndex(d => d.CertificateId);
            modelBuilder.Entity<CertificateDeduction>()
                .HasOne(d => d.Certificate).WithMany(c => c.Deductions)
                .HasForeignKey(d => d.CertificateId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ContractorCertificateInvoice>()
                .HasIndex(i => new { i.CertificateId, i.Kind })
                .IsUnique();
            modelBuilder.Entity<ContractorCertificateInvoice>()
                .HasIndex(i => new { i.AgreementId, i.Kind });
            modelBuilder.Entity<ContractorCertificateInvoice>()
                .HasIndex(i => i.SupplierOrContractorId);
            modelBuilder.Entity<RetentionEvent>()
                .HasIndex(e => new { e.AgreementId, e.OccurredAtUtc });
            modelBuilder.Entity<CertificateEvent>()
                .HasIndex(e => new { e.CertificateId, e.OccurredAtUtc });
            modelBuilder.Entity<CertificateEvent>()
                .HasOne(e => e.Certificate).WithMany()
                .HasForeignKey(e => e.CertificateId)
                .OnDelete(DeleteBehavior.Restrict);
            // تخصيص الدفعات إلحاقي GUID بلا مفاتيح أجنبية
            // معلنة (كأحداث الاحتجاز): حذف دفعة/اتفاق مرتبط
            // لا يمسح تصنيفًا ماليًا تبعًا، والدمج يصلح
            // الروابط بعد إعادة الترقيم (SoftLinks).
            modelBuilder.Entity<CertificatePaymentAllocation>()
                .HasIndex(a => new { a.AgreementId, a.OccurredAtUtc });
            modelBuilder.Entity<CertificatePaymentAllocation>()
                .HasIndex(a => a.SupplierPaymentId);
            modelBuilder.Entity<CertificatePaymentAllocation>()
                .HasIndex(a => a.CertificateId);

            modelBuilder.Entity<User>()
                .HasIndex(u => u.Username)
                .IsUnique();
            // ربط عضو مجلس الاتحاد باتحاده (مهمة 60 موجة
            // ثانية): حذف اتحاد مرتبط بمستخدم مقيد.
            modelBuilder.Entity<User>()
                .HasIndex(u => u.OwnersAssociationId);
            modelBuilder.Entity<User>()
                .HasOne(u => u.OwnersAssociation)
                .WithMany()
                .HasForeignKey(u => u.OwnersAssociationId)
                .OnDelete(DeleteBehavior.Restrict);

            // حذف إشعار مبلغ تلقائي: سجل إخفاء واحد لكل
            // (نوع + كيان) حتى لا يولّد الفحص الدوري نفس
            // السبب بنفس المبلغ بعد حذفه.
            modelBuilder.Entity<NotificationDismissal>()
                .HasIndex(d => new { d.Type, d.RelatedEntityId, d.RelatedEntityType })
                .IsUnique();

            // عناصر القوالب: كل نص في القالب يقابله صف واحد فقط —
            // القيد الفريد آخر خط دفاع بعد تحقق الصفحة والكتالوج.
            modelBuilder.Entity<TemplatePlaceholderMapping>()
                .HasIndex(m => m.PlaceholderText)
                .IsUnique();

            // استشاري التربة علاقة ثانية للعميل بالمهندسين: حذف
            // المهندس لا يحذف العميل، بل يُفك الارتباط فقط (وحارس
            // الحذف في صفحة المهندسين يمنعه أصلًا ما دام مرتبطًا).
            // تسعير التراخيص المرن: أسماء المدن والأنشطة فريدة،
            // وتركيبة مدينة+نشاط+بند+تاريخ سريان لا تتكرر، وحذف
            // مدينة/نشاط مرتبط لا يمسح أسعارًا أو عملاء (تعطيل فقط).
            modelBuilder.Entity<LicenseCity>().HasIndex(c => c.Name).IsUnique();
            modelBuilder.Entity<LicenseActivity>().HasIndex(a => a.Name).IsUnique();
            modelBuilder.Entity<LicenseCostItem>()
                .HasIndex(i => new { i.LicenseCityId, i.LicenseActivityId, i.ItemName, i.EffectiveFrom })
                .IsUnique();
            modelBuilder.Entity<LicenseCostItem>()
                .HasOne(i => i.LicenseCity).WithMany()
                .HasForeignKey(i => i.LicenseCityId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<LicenseCostItem>()
                .HasOne(i => i.LicenseActivity).WithMany()
                .HasForeignKey(i => i.LicenseActivityId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Client>()
                .HasOne(c => c.LicenseCity).WithMany()
                .HasForeignKey(c => c.LicenseCityId)
                .OnDelete(DeleteBehavior.SetNull);
            modelBuilder.Entity<Client>()
                .HasOne(c => c.LicenseActivity).WithMany()
                .HasForeignKey(c => c.LicenseActivityId)
                .OnDelete(DeleteBehavior.SetNull);
            modelBuilder.Entity<LicenseCostCalculationSnapshot>()
                .HasIndex(s => new { s.ClientId, s.CreatedAtUtc });

            modelBuilder.Entity<Client>()
                .HasOne(c => c.SoilConsultantEngineer)
                .WithMany()
                .HasForeignKey(c => c.SoilConsultantEngineerId)
                .OnDelete(DeleteBehavior.SetNull);

            // ===== أتمتة أتعاب الإشراف (v1.3.00) =====
            modelBuilder.Entity<SiteProjectExpense>()
                .HasIndex(e => e.SiteProjectId);
            modelBuilder.Entity<SiteProjectExpense>()
                .HasIndex(e => e.StageId);
            modelBuilder.Entity<SiteProjectExpense>()
                .HasIndex(e => e.LicenseContractId);

            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasIndex(a => a.SupervisionContractId);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasIndex(a => a.SiteProjectId);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasIndex(a => a.StageId);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasIndex(a => new { a.SourceType, a.SourceId });

            // بنود الأتعاب داخل عقد النسبة (تشطيب/فرش بنسبتين): البند
            // لا يُحذف تبعًا لعقده ولا تُحذف إسناداته تبعًا له —
            // التعطيل هو الطريق، حتى لا تضيع نسبة استحقاق قائم.
            modelBuilder.Entity<SupervisionFeeItem>()
                .HasIndex(i => i.SupervisionContractId);
            modelBuilder.Entity<SupervisionFeeItem>()
                .HasOne(i => i.SupervisionContract)
                .WithMany()
                .HasForeignKey(i => i.SupervisionContractId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SiteProjectExpense>()
                .HasIndex(e => e.FeeItemId);
            modelBuilder.Entity<SiteProjectExpense>()
                .HasOne(e => e.FeeItem).WithMany()
                .HasForeignKey(e => e.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasIndex(a => a.FeeItemId);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasOne(a => a.FeeItem).WithMany()
                .HasForeignKey(a => a.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupervisionFeeCollection>()
                .HasIndex(c => c.FeeItemId);
            modelBuilder.Entity<SupervisionFeeCollection>()
                .HasOne(c => c.FeeItem).WithMany()
                .HasForeignKey(c => c.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupervisionFeeTermsHistory>()
                .HasIndex(t => t.FeeItemId);
            modelBuilder.Entity<SupervisionFeeTermsHistory>()
                .HasOne(t => t.FeeItem).WithMany()
                .HasForeignKey(t => t.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PurchaseInvoice>()
                .HasIndex(pi => pi.FeeItemId);
            modelBuilder.Entity<PurchaseInvoice>()
                .HasOne(pi => pi.FeeItem).WithMany()
                .HasForeignKey(pi => pi.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);

        }
    }
}
