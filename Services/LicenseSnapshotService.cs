using System;
using System.Linq;
using System.Text.Json;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// لقطات حساب تكلفة الترخيص: نوع موحّد داخل LinesJson
    /// («template» لإخراج قالب فعلي، «indicative» لحساب
    /// استرشادي؛ اللقطات القديمة مصفوفة بلا نوع وتُقرأ قالبًا)،
    /// وحفظ بلا تكرار — نفس العميل والنوع والإجمالي والبنود
    /// والمدينة والنشاط والنموذج كآخر لقطة يعني لا لقطة جديدة،
    /// فإعادة المعاينة/الحساب لا تكدّس نسخًا متطابقة. اللقطة
    /// سجل تاريخي بأسماء منسوخة، لا تمنع حذف العميل (تُفصل عنه
    /// عند حذفه وتبقى بأكواده وأسمائه).
    /// </summary>
    public static class LicenseSnapshotService
    {
        public const string TemplateKind = "template";
        public const string IndicativeKind = "indicative";

        /// <summary>نوع اللقطة من LinesJson؛ القديمة بلا نوع = قالب.</summary>
        public static string KindOf(string? linesJson)
        {
            if (string.IsNullOrWhiteSpace(linesJson)) return TemplateKind;
            try
            {
                using var doc = JsonDocument.Parse(linesJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("kind", out var kind)
                    && kind.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(kind.GetString()))
                    return kind.GetString()!;
            }
            catch (JsonException)
            {
                // JSON تالف في لقطة قديمة: يُعامل كنوع القالب الافتراضي
            }
            return TemplateKind;
        }

        /// <summary>هل اللقطتان متماثلتان في كل ما يعرّف الحساب؟</summary>
        public static bool SameCalculation(
            LicenseCostCalculationSnapshot a,
            LicenseCostCalculationSnapshot b) =>
            a.ClientId == b.ClientId
            && KindOf(a.LinesJson) == KindOf(b.LinesJson)
            && a.TotalCost == b.TotalCost
            && string.Equals(a.LinesJson, b.LinesJson, StringComparison.Ordinal)
            && string.Equals(a.ClientCode, b.ClientCode, StringComparison.Ordinal)
            && string.Equals(a.OwnerName, b.OwnerName, StringComparison.Ordinal)
            && string.Equals(a.CityName, b.CityName, StringComparison.Ordinal)
            && string.Equals(a.ActivityName, b.ActivityName, StringComparison.Ordinal)
            && string.Equals(a.ModelName, b.ModelName, StringComparison.Ordinal);

        /// <summary>
        /// حفظ اللقطة إن اختلفت عن آخر لقطة لنفس العميل والنوع.
        /// يرجع true إن حُفظت فعلًا. حفظ نظامي داخلي (العارض
        /// يطبع/يحسب دون أن يمنعه دور المشاهدة)، وفشله ينظّف
        /// ChangeTracker قبل رميه للمستدعي ليقرر إظهاره.
        /// </summary>
        public static bool SaveIfChanged(
            AppDbContext db, LicenseCostCalculationSnapshot snapshot)
        {
            string kind = KindOf(snapshot.LinesJson);
            var latest = db.LicenseCostCalculationSnapshots
                .Where(s => s.ClientId == snapshot.ClientId)
                .OrderByDescending(s => s.Id)
                .Take(20)
                .ToList()
                .FirstOrDefault(s => KindOf(s.LinesJson) == kind);
            if (latest != null && SameCalculation(latest, snapshot))
                return false;

            using (PermissionService.BeginSystemSaveScope("حفظ لقطة تكاليف ترخيص محسوبة"))
            {
                db.LicenseCostCalculationSnapshots.Add(snapshot);
                SaveFailureCleanup.SaveChangesOrClear(db);
            }
            return true;
        }
    }
}
