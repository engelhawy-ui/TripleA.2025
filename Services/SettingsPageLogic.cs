using System;
using System.IO;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// منطق نقي لقرارات صفحة الإعدادات القابلة للاختبار دون واجهة:
    /// أثر خانة «السماح بتغيير مسار قاعدة البيانات» على المسار الحي،
    /// نص اتجاه آخر مزامنة، ونص تأكيد قطع اتصال Google Drive.
    /// </summary>
    internal static class SettingsPageLogic
    {
        /// <summary>
        /// المسار الحي الذي سيُفتح فعليًا بقيمة الخانة المعطاة:
        /// السماح مع مسار مخزن مخصص (مختلف عن الافتراضي) يعني
        /// المسار المخزن، وغير ذلك المسار الافتراضي — نفس قاعدة
        /// DataMigration.GetCustomDatabasePath.
        /// </summary>
        public static string EffectiveLiveDatabasePath(
            bool allowCustomDatabasePath, string? storedPath, string defaultPath)
        {
            return DataMigration.IsCustomDatabasePath(
                    allowCustomDatabasePath, storedPath, defaultPath)
                ? storedPath!.Trim()
                : defaultPath;
        }

        /// <summary>مقارنة مسارين كمسارين كاملين دون حساسية لحالة الأحرف.</summary>
        public static bool DatabasePathsEqual(string? first, string? second)
        {
            if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
                return string.IsNullOrWhiteSpace(first) && string.IsNullOrWhiteSpace(second);
            try
            {
                return string.Equals(
                    Path.GetFullPath(first.Trim()),
                    Path.GetFullPath(second.Trim()),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(first.Trim(), second.Trim(),
                    StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// تأكيد صريح قبل حفظ تبديل يغيّر المسار الحي: يسمي
        /// المسارين، ويوضح أن البيانات لا تُنسخ ولا تُنقل بهذا
        /// التبديل، وأن إعادة التشغيل لازمة لتطبيقه.
        /// </summary>
        public static string DatabasePathSwitchConfirmation(
            string livePathBefore, string livePathAfter) =>
            "تغيير خانة «السماح بتغيير مسار قاعدة البيانات» سيغيّر " +
            "قاعدة البيانات التي يفتحها البرنامج:\n\n" +
            "• المسار الحي الحالي:\n" + livePathBefore + "\n\n" +
            "• المسار الحي بعد الحفظ:\n" + livePathAfter + "\n\n" +
            "هذا التبديل لا ينسخ البيانات ولا ينقلها: بعد إعادة التشغيل " +
            "سيفتح البرنامج القاعدة الموجودة في المسار الجديد كما هي، " +
            "وتبقى قاعدة المسار الحالي في مكانها دون حذف.\n\n" +
            "يلزم إعادة تشغيل البرنامج لتطبيق التغيير؛ حتى إعادة التشغيل " +
            "تستمر الجلسة الحالية على المسار الحالي.\n\n" +
            "هل تريد حفظ هذا التبديل؟";

        /// <summary>نص اتجاه آخر مزامنة كما يعرضه سطر الحالة.</summary>
        public static string SyncDirectionText(string? lastDirection) =>
            lastDirection switch
            {
                "Download" => "تنزيل من السحابة",
                "Upload" => "رفع إلى السحابة",
                "UpToDate" => "محدّثة",
                _ => "مزامنة"
            };

        /// <summary>
        /// تأكيد قطع اتصال Google Drive: يسمي ما سيُحذف محليًا
        /// فعلًا (بيانات الدخول وحالة المزامنة، والتنزيل المرحّل
        /// غير المطبق إن وجد) وما لن يُحذف (نسخة Drive).
        /// </summary>
        public static string DisconnectConfirmation(bool hasPendingDownload) =>
            "سيتم قطع اتصال البرنامج بحساب جوجل وحذف بيانات الدخول " +
            "المحفوظة على هذا الجهاز.\n" +
            "• ستُحذف أيضًا حالة المزامنة المحفوظة على هذا الجهاز " +
            "(هوية القاعدة وبصمة آخر اتفاق مع السحابة) — إعادة الاتصال " +
            "بعدها اعتماد جديد من الصفر.\n" +
            (hasPendingDownload
                ? "• يوجد تنزيل سحابي مرحّل لم يُطبَّق بعد — سيُحذف ولن " +
                  "يُطبَّق عند إعادة تشغيل البرنامج.\n"
                : string.Empty) +
            "النسخة الموجودة على جوجل درايف لن تُحذف.\n\n" +
            "هل تريد المتابعة؟";
    }
}
