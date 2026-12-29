// تكوين النموذج: حجوزات الخامات والشركاء والفهارس وتكوينات العقود.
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
using SimpleAccountingAppNew.Services;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew
{
    public partial class AppDbContext
    {
        /// <summary>
        /// القطعة الثانية المتتابعة من جسم OnModelCreating الأصلي:
        /// حجوزات الخامات ومرايا الأتعاب والشركاء والمهام وتكوينات العقود.
        /// </summary>
        private void ConfigureModelReservationsPartnersContracts(ModelBuilder modelBuilder)
        {
            // حجوزات الخامات: لا حذف متسلسل يضيع حركات أو دفعات؛
            // مفتاح عملية العميل فريد عند وجوده لمنع التكرار.
            modelBuilder.Entity<MaterialReservation>()
                .HasIndex(r => new { r.SiteProjectId, r.SupplierId });
            modelBuilder.Entity<MaterialReservation>()
                .HasOne(r => r.SiteProject).WithMany()
                .HasForeignKey(r => r.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaterialReservation>()
                .HasOne(r => r.Supplier).WithMany()
                .HasForeignKey(r => r.SupplierId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaterialReservation>()
                .HasOne(r => r.FeeItem).WithMany()
                .HasForeignKey(r => r.FeeItemId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaterialReservationPayment>()
                .HasIndex(p => p.MaterialReservationId);
            modelBuilder.Entity<MaterialReservationPayment>()
                .HasIndex(p => p.ClientOperationId).IsUnique()
                .HasFilter("\"ClientOperationId\" IS NOT NULL");
            modelBuilder.Entity<MaterialReservationPayment>()
                .HasOne(p => p.MaterialReservation).WithMany(r => r.Payments)
                .HasForeignKey(p => p.MaterialReservationId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaterialMovement>()
                .HasIndex(m => new { m.MaterialReservationId, m.Type });
            modelBuilder.Entity<MaterialMovement>()
                .HasIndex(m => m.StageId);
            modelBuilder.Entity<MaterialMovement>()
                .HasIndex(m => m.ClientOperationId).IsUnique()
                .HasFilter("\"ClientOperationId\" IS NOT NULL");
            modelBuilder.Entity<MaterialMovement>()
                .HasOne(m => m.MaterialReservation).WithMany(r => r.Movements)
                .HasForeignKey(m => m.MaterialReservationId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<MaterialMovement>()
                .HasOne(m => m.Stage).WithMany()
                .HasForeignKey(m => m.StageId)
                .OnDelete(DeleteBehavior.Restrict);

            // مرايا أتعاب مصروف الموقع وتسوية التقريب (روابط ناعمة
            // بلا FK): فهرس فريد جزئي لكلٍّ منهما حاجز ازدواج بنيوي
            // — مرآة واحدة لكل مصروف ومرآة تسوية واحدة لكل عقد.
            // SupervisionFeeAccrual = 13 في TransactionType (OfficeExpense = 12).
            modelBuilder.Entity<Transaction>()
                .HasIndex(t => t.SiteProjectExpenseId)
                .IsUnique()
                .HasFilter("\"Type\" = 13 AND \"SiteProjectExpenseId\" IS NOT NULL");
            modelBuilder.Entity<Transaction>()
                .HasIndex(t => t.SupervisionContractId)
                .IsUnique()
                .HasFilter("\"Type\" = 13 AND \"SupervisionContractId\" IS NOT NULL " +
                           "AND \"SiteProjectExpenseId\" IS NULL " +
                           "AND \"PurchaseInvoiceId\" IS NULL");

            // دفعة واحدة قد تُوزَّع أتعابًا على بندين واستردادًا؛
            // لا تكرار لنفس (معاملة + تخصيص + بند) — الفهرس فريد
            // وقيم FeeItemId الفارغة متميزة في SQLite فيبقى منع
            // التكرار الصريح في RecordCollectionAsync هو الحارس لها.
            modelBuilder.Entity<SupervisionFeeCollection>()
                .HasIndex(c => new { c.TransactionId, c.AllocatedTo, c.FeeItemId })
                .IsUnique();
            modelBuilder.Entity<SupervisionFeeCollection>()
                .HasIndex(c => c.SupervisionContractId);

            modelBuilder.Entity<SupervisionFeeTermsHistory>()
                .HasIndex(t => t.SupervisionContractId);

            // سجل الاستحقاق دفتر أستاذ: لا يُحذف تبعًا لحذف العقد أو المشروع (حماية Append-only)
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasOne(a => a.SupervisionContract)
                .WithMany()
                .HasForeignKey(a => a.SupervisionContractId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupervisionFeeAccrual>()
                .HasOne(a => a.SiteProject)
                .WithMany()
                .HasForeignKey(a => a.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);

            // ===== الشركاء وتوزيع الأرباح (v02.16.00) =====
            modelBuilder.Entity<PartnerSharePeriod>()
                .HasIndex(s => new { s.PartnerId, s.EffectiveFrom });
            modelBuilder.Entity<PartnerProjectMembership>()
                .HasIndex(m => new { m.SiteProjectId, m.PartnerId });
            modelBuilder.Entity<PartnerDistribution>()
                .HasIndex(d => new { d.Scope, d.SiteProjectId, d.PeriodFrom, d.PeriodTo });
            modelBuilder.Entity<PartnerDistributionLine>()
                .HasIndex(l => new { l.DistributionId, l.PartnerId })
                .IsUnique();
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasIndex(e => new { e.PartnerId, e.EntryDate });
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasIndex(e => e.DistributionId);
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasIndex(e => e.TreasuryTransactionId);

            // دفتر الشركاء Append-only: لا حذف تبعي يمسح توزيعًا
            // مقفلًا أو قيد جارٍ تبعًا لحذف شريك/مشروع/حركة خزينة.
            modelBuilder.Entity<PartnerSharePeriod>()
                .HasOne(s => s.Partner).WithMany()
                .HasForeignKey(s => s.PartnerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerProjectMembership>()
                .HasOne(m => m.Partner).WithMany()
                .HasForeignKey(m => m.PartnerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerProjectMembership>()
                .HasOne(m => m.SiteProject).WithMany()
                .HasForeignKey(m => m.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerDistribution>()
                .HasOne(d => d.SiteProject).WithMany()
                .HasForeignKey(d => d.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerDistributionLine>()
                .HasOne(l => l.Distribution).WithMany()
                .HasForeignKey(l => l.DistributionId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerDistributionLine>()
                .HasOne(l => l.Partner).WithMany()
                .HasForeignKey(l => l.PartnerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasOne(e => e.Partner).WithMany()
                .HasForeignKey(e => e.PartnerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasOne(e => e.Distribution).WithMany()
                .HasForeignKey(e => e.DistributionId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PartnerCurrentEntry>()
                .HasOne(e => e.TreasuryTransaction).WithMany()
                .HasForeignKey(e => e.TreasuryTransactionId)
                .OnDelete(DeleteBehavior.Restrict);

            // إضافة Indexes على الحقول المفتاحية لتحسين الأداء
            modelBuilder.Entity<Client>()
                .HasIndex(c => c.ClientCode);

            modelBuilder.Entity<PurchaseInvoice>()
                .HasIndex(p => new { p.InvoiceNumber, p.InvoiceDate });

            modelBuilder.Entity<SupplierPayment>()
                .HasIndex(s => new { s.TransactionNumber, s.PaymentDate });

            modelBuilder.Entity<Transaction>()
                .HasIndex(t => new { t.Date, t.ClientId });

            // فهارس مغطية للتجميعات (خطة 4، مهمة 81): أرصدة
            // العملاء ورصيد الخزينة تجميع كامل على Amount،
            // والفهرس التقليدي كان يجبر SQLite على قراءة
            // الجدول كله (قياس وهمي 300k حركة: ~1.5s ← ~45ms
            // بالمغطي). النوع قبل المبلغ لأن التجميع يفلتر/
            // يجمع به. ترحيل إضافي فقط:
            // 20261228120000_AddCoveringAggregationIndexes.
            modelBuilder.Entity<Transaction>()
                .HasIndex(t => new { t.ClientId, t.Type, t.Amount })
                .HasDatabaseName("IX_Transactions_Client_Type_Amount");

            // ربط الوارد بعقد ترخيص (بند 18): رقم فقط بلا مفتاح أجنبي
            modelBuilder.Entity<Transaction>()
                .HasIndex(t => t.ProfessionalLicenseContractId);

            modelBuilder.Entity<TreasuryTransaction>()
                .HasIndex(t => new { t.Date, t.RelatedAccountId });

            modelBuilder.Entity<TreasuryTransaction>()
                .HasIndex(t => new
                    { t.RelatedAccountId, t.Type, t.Amount })
                .HasDatabaseName(
                    "IX_TreasuryTransactions_Account_Type_Amount");

            // فهارس مغطية لتجميعات الموردين (خطة 4، مهمة 81
            // موجة لاحقة): CashFlowForecastService يجمع فواتير
            // المكتب لكل مورد (Payer ثم SupplierOrContractorId
            // ثم SUM(TotalAmount) وMIN(InvoiceDate)) ودفعاته
            // (SupplierOrContractorId ثم فلتر الفاتورة المرتبطة
            // ثم SUM(Amount))؛ فهرس FK وحده يجبر قراءة الجدول.
            // ترحيل إضافي فقط:
            // 20261228140000_AddSupplierCoveringIndexes.
            modelBuilder.Entity<PurchaseInvoice>()
                .HasIndex(p => new
                {
                    p.Payer, p.SupplierOrContractorId,
                    p.TotalAmount, p.InvoiceDate
                })
                .HasDatabaseName(
                    "IX_PurchaseInvoices_Payer_Supplier_Total_Date");

            modelBuilder.Entity<SupplierPayment>()
                .HasIndex(s => new
                {
                    s.SupplierOrContractorId, s.PurchaseInvoiceId,
                    s.Amount
                })
                .HasDatabaseName(
                    "IX_SupplierPayments_Supplier_Invoice_Amount");

            // إصلاح 3.5.3 (خطأ تجربة المكتب 2026-12-29):
            // الفهرسان المغطيان أعلاه يبدآن بعمود المفتاح
            // الأجنبي نفسه، فاتفاقية EF حذفت فهرس FK المفرد
            // من نموذج التشغيل بينما بقيا في اللقطة والقواعد
            // القائمة منذ الإنشاء الأول، فظهر
            // PendingModelChangesWarning ورفض Migrate التحديث
            // على قاعدة تجريبية فارغة. إعلانهما صراحة هنا
            // يطابق اللقطة ويُبقي الفهرسين كما هما بلا ترحيل
            // جديد ولا حذف من أي قاعدة قائمة.
            modelBuilder.Entity<Transaction>()
                .HasIndex(t => t.ClientId);
            modelBuilder.Entity<SupplierPayment>()
                .HasIndex(s => s.SupplierOrContractorId);

            // لا زرع لحسابات مستخدمين: المدير الأول يُنشأ من شاشة أول تشغيل
            // بالاسم وكلمة المرور اللذين يختارهما صاحب البرنامج، والحسابات
            // الافتراضية التاريخية تُبطَل عبر DefaultAccountGuard.

            modelBuilder.Entity<AccountingNoteTemplate>().HasData(
                new AccountingNoteTemplate
                {
                    Id = 1,
                    TemplateName = "نوتة الحسابات الانشائية",
                    TemplateContent = "نوتة الحسابات الانشائية\n\n" +
                                      "بناء عمارة مكونة من :\n" +
                                      "ملك السيد/ة :- [اسم المالك]\n" +
                                      "رقم القطعة [رقم القطعة] - المجاورة [رقم المجاورة] - الحي [رقم الحي]\n" +
                                      "مدينة: [المدينة] - محافظة: [المحافظة]\n" +
                                      "[نوع المشروع]",
                    LastModifiedDate = DateTime.Parse("2024-01-01")
                }
            );

            modelBuilder.Entity<ClientModelConfiguration>().HasData(
                new ClientModelConfiguration
                {
                    Id = 1,
                    ModelName = "نموذج أ",
                    DefaultGroundFloorArea = 150.00m,
                    DefaultRepeatedFloorArea = 120.00m,
                    DefaultMezzanineArea = 0.00m,
                    DefaultBasementArea = 80.00m,
                    DefaultRoofRoomsArea = 30.00m,
                    DefaultWaterTankArea = 0.00m,
                    DefaultFenceLength = 40.00m,
                    HasMezzanineFloor = false,
                    LastUpdated = DateTime.Parse("2024-01-01")
                },
                new ClientModelConfiguration
                {
                    Id = 2,
                    ModelName = "نموذج ب",
                    DefaultGroundFloorArea = 200.00m,
                    DefaultRepeatedFloorArea = 180.00m,
                    DefaultMezzanineArea = 50.00m,
                    DefaultBasementArea = 100.00m,
                    DefaultRoofRoomsArea = 40.00m,
                    DefaultWaterTankArea = 10.00m,
                    DefaultFenceLength = 50.00m,
                    HasMezzanineFloor = true,
                    LastUpdated = DateTime.Parse("2024-01-01")
                },
                new ClientModelConfiguration
                {
                    Id = 3,
                    ModelName = "نموذج ج",
                    DefaultGroundFloorArea = 120.00m,
                    DefaultRepeatedFloorArea = 100.00m,
                    DefaultMezzanineArea = 0.00m,
                    DefaultBasementArea = 0.00m,
                    DefaultRoofRoomsArea = 25.00m,
                    DefaultWaterTankArea = 0.00m,
                    DefaultFenceLength = 35.00m,
                    HasMezzanineFloor = false,
                    LastUpdated = DateTime.Parse("2024-01-01")
                }
            );

            modelBuilder.Entity<Transaction>()
                .HasOne(t => t.Client)
                .WithMany(c => c.Transactions)
                .HasForeignKey(t => t.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            // To-Do List Configuration
            modelBuilder.Entity<TodoItem>()
                .HasIndex(t => t.DueDate);

            modelBuilder.Entity<TodoItem>()
                .HasIndex(t => t.IsCompleted);

            // فهارس ربط المهمة بعميل/مشروع ومصدر تكرارها: أُنشئت في
            // ترحيل 20261215090000 ولقطة النموذج، لكنها لم تكن معلنة
            // في النموذج فظهرت تغييرات معلقة (PendingModelChanges).
            // إعلانها هنا يطابق اللقطة ويُبقي الفهارس بدل حذفها.
            modelBuilder.Entity<TodoItem>()
                .HasIndex(t => t.ClientId);
            modelBuilder.Entity<TodoItem>()
                .HasIndex(t => t.SiteProjectId);
            modelBuilder.Entity<TodoItem>()
                .HasIndex(t => t.RecurrenceSourceId);

            modelBuilder.Entity<PurchaseInvoice>()
                .HasOne(pi => pi.SupplierOrContractor)
                .WithMany()
                .HasForeignKey(pi => pi.SupplierOrContractorId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<PurchaseInvoice>()
                .HasOne(pi => pi.Client)
                .WithMany()
                .HasForeignKey(pi => pi.ClientId)
                .OnDelete(DeleteBehavior.SetNull);

            // فاتورة الدفع المباشر مرتبطة تاريخيًا بعقد النسبة ومشروع الموقع؛
            // لا يُحذف أيٌّ منهما تبعًا ولا يُفك الربط صامتًا حتى لا تضيع
            // نسبة الأتعاب المستحقة أو إسناد تكلفة المشروع.
            modelBuilder.Entity<PurchaseInvoice>()
                .HasOne(pi => pi.SupervisionContract)
                .WithMany()
                .HasForeignKey(pi => pi.SupervisionContractId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PurchaseInvoice>()
                .HasOne(pi => pi.SiteProject)
                .WithMany()
                .HasForeignKey(pi => pi.SiteProjectId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<PurchaseInvoiceItem>()
                .HasOne(item => item.PurchaseInvoice)
                .WithMany(pi => pi.Items)
                .HasForeignKey(item => item.PurchaseInvoiceId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<SupplierPayment>()
                .HasOne(sp => sp.SupplierOrContractor)
                .WithMany()
                .HasForeignKey(sp => sp.SupplierOrContractorId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<SupplierPayment>()
                .HasOne(sp => sp.PurchaseInvoice)
                .WithMany()
                .HasForeignKey(sp => sp.PurchaseInvoiceId)
                .OnDelete(DeleteBehavior.SetNull);

            // عقود العميل ودفعاتها لا تُحذف تبعًا لحذف العميل
            // (كانت Cascade بالاتفاقية لعلاقات مطلوبة): الحذف
            // ممنوع ما دام عقد/دفعة قائمًا، وحارس صفحة العملاء
            // يعدّها ويشرح قبل الوصول إلى القيد أصلًا. ترحيل
            // RestrictContractClientDelete يغيّر سلوك الحذف فقط
            // ولا يمس أي صف قائم.
            modelBuilder.Entity<ProfessionalLicenseContract>()
                .HasOne(c => c.Client).WithMany()
                .HasForeignKey(c => c.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ProfessionalSupervisionContract>()
                .HasOne(c => c.Client).WithMany()
                .HasForeignKey(c => c.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<LandLicenseContract>()
                .HasOne(c => c.Client).WithMany()
                .HasForeignKey(c => c.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SupervisionContract>()
                .HasOne(c => c.Client).WithMany()
                .HasForeignKey(c => c.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<ContractPayment>()
                .HasOne(p => p.Client).WithMany()
                .HasForeignKey(p => p.ClientId)
                .OnDelete(DeleteBehavior.Restrict);

            // تطبيق تكوينات العقود الجديدة
            modelBuilder.ApplyConfiguration(new NewContractConfiguration());
            modelBuilder.ApplyConfiguration(new LandLicenseContractConfiguration());
            modelBuilder.ApplyConfiguration(new SupervisionContractConfiguration());
            modelBuilder.ApplyConfiguration(new SupervisionItemConfiguration());

        }
    }
}
