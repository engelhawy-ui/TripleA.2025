using System;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services.Plan4.Persistence
{
    /// <summary>
    /// خطة 4 — مهمة 46: زيادة RowVersion مركزية عند الحفظ.
    ///
    /// كل جداول Plan4 المعدَّلة تحمل RowVersion توكن تزامن،
    /// لكن زيادته كانت يدوية متناثرة في المستودعات/الخدمات
    /// (RowVersion++): أي مسار كتابة جديد ينساها يجعل التوكن
    /// صامتًا فيمر تحديث فوق تحديث جهاز آخر بلا تعارض.
    /// هذا الحارس يُستدعى من AppDbContext.SaveChanges قبل
    /// الحفظ الفعلي: كل كيان Modified له خاصية توكن تزامن
    /// باسم RowVersion (long أو int) وقيمتها الحالية تساوي
    /// الأصلية تُزاد واحدًا. من زادها يدويًا أصلًا (الحالية
    /// تختلف عن الأصلية) لا تُزاد ثانية، ومن ضبطها لقيمة
    /// مقصودة (دمج مزامنة) لا تُمس. الكيان المنفصل القادم
    /// بـUpdate وقيمة قديمة: الأصلية = الحالية = القديمة،
    /// فتُزاد ويبقى شرط التزامن في WHERE على القديمة —
    /// التعارض يُكشف كما كان.
    /// Added لا يُمس: اصطلاح البدء 0 أو 1 قائم بمستودعاته.
    /// </summary>
    public static class RowVersionBump
    {
        /// <returns>عدد الكيانات التي زاد توكنها هنا.</returns>
        public static int BumpModified(DbContext context)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            context.ChangeTracker.DetectChanges();
            int bumped = 0;
            foreach (var entry in context.ChangeTracker.Entries())
            {
                if (entry.State != EntityState.Modified)
                    continue;
                foreach (var property in entry.Properties)
                {
                    if (!property.Metadata.IsConcurrencyToken
                        || property.Metadata.Name != "RowVersion")
                        continue;
                    if (property.CurrentValue is long currentLong
                        && property.OriginalValue is long originalLong
                        && currentLong == originalLong)
                    {
                        property.CurrentValue = currentLong + 1;
                        property.IsModified = true;
                        bumped++;
                    }
                    else if (property.CurrentValue is int currentInt
                        && property.OriginalValue is int originalInt
                        && currentInt == originalInt)
                    {
                        property.CurrentValue = currentInt + 1;
                        property.IsModified = true;
                        bumped++;
                    }
                }
            }
            return bumped;
        }
    }
}
