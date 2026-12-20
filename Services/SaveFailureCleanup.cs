using System;
using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// حفظ لا يسمّم السياق المشترك عند الفشل: أي استثناء من
    /// SaveChanges يمسح ChangeTracker قبل إعادة رميه، فلا تبقى
    /// كيانات مضافة/معدّلة/محذوفة فاشلة معلّقة تُعاد محاولتها
    /// صامتًا مع أول حفظ لاحق ناجح في صفحة أخرى (السياق مشترك
    /// بين صفحات الإعدادات). كل مسارات حفظ الأسعار والنماذج
    /// وعناصر القوالب تمر من هنا.
    /// </summary>
    public static class SaveFailureCleanup
    {
        public static int SaveChangesOrClear(AppDbContext db)
        {
            try
            {
                return db.SaveChanges();
            }
            catch
            {
                db.ChangeTracker.Clear();
                throw;
            }
        }
    }

    /// <summary>
    /// عرض رقم عشري بلا تقريب فاقد: كل الكسور المخزنة تظهر كما
    /// هي (معامل المجمعة 0.003486 وأدق منه، سعر وحدة بكسور
    /// أكثر من منزلتين، مساحة نموذج دقيقة) فلا يتحول مجرد فتح
    /// النموذج وحفظه إلى تقريب صامت للقيمة. الصفر يظهر «0».
    /// </summary>
    public static class DecimalText
    {
        public static string FormatLossless(decimal value) =>
            value.ToString("0.############################",
                CultureInfo.InvariantCulture);
    }
}
