using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;

namespace SimpleAccountingAppNew.Services.Plan4.Persistence
{
    /// <summary>
    /// خطة 4 — مهمة 46: حجز أرقام تجارية من جدول
    /// Plan4NumberSequences بدل Max+1 على جدول المستندات.
    ///
    /// العقد مع المستدعي:
    /// - floor أول قيمة يجوز إصدارها بحسب البيانات القائمة
    ///   (أكبر رقم مستعمل + 1، أو أول تسلسل مضبوط). يُستعمل
    ///   بذرةً عند غياب صف التسلسل، ويرفع الصف القائم إن
    ///   تجاوزه (استيراد/أرقام يدوية) فلا يُعاد رقم مستعمل.
    /// - الحجز يُدرج/يعدّل صف التسلسل في سياق المستدعي
    ///   ولا يحفظ: حفظ المستدعي الواحد يثبّت الرقم
    ///   والمستند معًا أو يتراجع عنهما معًا، فلا رقم محروق
    ///   بفشل تحقق/حفظ، ولا رقم مكرر بسباق: حاجزان
    ///   متزامنان يتعارضان على RowVersion فيُرفض حفظ
    ///   الثاني بـDbUpdateConcurrencyException وعلى
    ///   المستدعي إعادة العملية كلها لا إعادة الرقم.
    /// - القيد الفريد على رقم المستند نفسه يبقى شبكة
    ///   الأمان الأخيرة حيث وُجد؛ المخصّص يمنع السباق
    ///   قبل الوصول إليه.
    /// </summary>
    public static class NumberSequenceAllocator
    {
        public static async Task<long> ReserveAsync(
            DbContext context, long companyId, string scope,
            int sequenceYear, long floor,
            CancellationToken cancellationToken = default)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            string cleanScope = (scope ?? string.Empty).Trim();
            if (cleanScope.Length == 0 || cleanScope.Length > 128)
                throw new ArgumentException(
                    "نطاق التسلسل مطلوب وبحد 128 حرفًا.",
                    nameof(scope));
            if (sequenceYear < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(sequenceYear));
            if (floor < 1)
                floor = 1;

            var set = context.Set<Plan4NumberSequenceEntity>();
            // حجز ثانٍ في وحدة العمل نفسها يرى الصف المدرج/
            // المعدّل محليًا قبل أي حفظ.
            var row = set.Local.FirstOrDefault(x =>
                x.CompanyId == companyId
                && x.Scope == cleanScope
                && x.SequenceYear == sequenceYear);
            row ??= await set.FirstOrDefaultAsync(x =>
                    x.CompanyId == companyId
                    && x.Scope == cleanScope
                    && x.SequenceYear == sequenceYear,
                cancellationToken);

            DateTime now = DateTime.UtcNow;
            if (row == null)
            {
                set.Add(new Plan4NumberSequenceEntity
                {
                    CompanyId = companyId,
                    Scope = cleanScope,
                    SequenceYear = sequenceYear,
                    NextValue = floor + 1,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });
                return floor;
            }

            long value = Math.Max(row.NextValue, floor);
            row.NextValue = value + 1;
            row.UpdatedAtUtc = now;
            return value;
        }
    }
}
