using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// نقطة Claude 4 — مرحلة أولى: توكن تزامن متفائل
    /// (RowVersion long) على الجداول المالية القديمة الخمسة
    /// الأهم فقط: حركات العملاء، الخزينة، دفعات الموردين،
    /// مصروفات المكتب، فواتير المشتريات. بقية الجداول
    /// القديمة (99 من 104) بلا توكن بعد، وحمايتها ما زالت
    /// دمج المزامنة الثلاثي — التوسيع مراحل لاحقة بتصنيف
    /// صريح في ModelHygieneRegistries، لا دفعة واحدة حتى
    /// لا تصنع كائنات طويلة العمر تعارضات وهمية تعطّل
    /// العمل اليومي.
    ///
    /// الزيادة مركزية قائمة أصلًا (RowVersionBump يُستدعى
    /// في AppDbContext.SaveChanges بنوعيه ويراعي الكيان
    /// المنفصل القادم بـUpdate)، فلا تغيير في مسارات
    /// الكتابة؛ شرط القيمة المرئية في WHERE هو ما يكشف
    /// أن جهازًا آخر حفظ أولًا. الدمج الثلاثي مهيأ أصلًا:
    /// يستبعد RowVersion من مقارنة المحتوى ويحسب المدموج
    /// أكبر قيمة +1.
    /// </summary>
    public static class LegacyFinancialConcurrencyConfiguration
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Transaction>()
                .Property(x => x.RowVersion)
                .IsConcurrencyToken();
            modelBuilder.Entity<TreasuryTransaction>()
                .Property(x => x.RowVersion)
                .IsConcurrencyToken();
            modelBuilder.Entity<SupplierPayment>()
                .Property(x => x.RowVersion)
                .IsConcurrencyToken();
            modelBuilder.Entity<OfficeExpense>()
                .Property(x => x.RowVersion)
                .IsConcurrencyToken();
            modelBuilder.Entity<PurchaseInvoice>()
                .Property(x => x.RowVersion)
                .IsConcurrencyToken();
        }
    }
}
