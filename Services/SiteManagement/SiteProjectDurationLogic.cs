using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>
    /// نص «المدة الفعلية» في تفاصيل مشروع الموقع — منطق نقي
    /// قابل للاختبار. تاريخ بدء فعلي مسجل على أي مرحلة يحسب
    /// المدة بالأيام كما كان؛ وغيابه لا يعني «لم يبدأ بعد» إن
    /// كان المشروع متقدمًا فعلًا (نسبة إنجاز موجبة، أو مرحلة
    /// مكتملة/قيد التنفيذ/متوقفة، أو حالة مشروع غير «لم
    /// تبدأ») — مراحل مستوردة/مكتملة بلا تاريخ بدء كانت تظهر
    /// «لم يبدأ بعد» عند إنجاز 87.5%. عندها يُقال صراحة إن
    /// تاريخ البدء غير مسجل بدل ادعاء عدم البدء أو اختراع مدة.
    /// </summary>
    public static class SiteProjectDurationLogic
    {
        public static string ActualDurationText(
            decimal progressPercentage,
            string? projectStatus,
            IEnumerable<SiteProjectStage> stages,
            DateTime? completedAt,
            DateTime today)
        {
            var stageList = stages?.ToList() ?? new List<SiteProjectStage>();
            var actualStarts = stageList
                .Where(s => s.ActualStartDate.HasValue)
                .Select(s => s.ActualStartDate!.Value.Date)
                .ToList();
            if (actualStarts.Count > 0)
            {
                var start = actualStarts.Min();
                var end = (completedAt ?? today).Date;
                return $"{Math.Max(0, (end - start).Days)} يوم";
            }

            bool completed = progressPercentage >= 100m
                || projectStatus == "مكتملة"
                || completedAt.HasValue;
            bool started = completed
                || progressPercentage > 0m
                || (!string.IsNullOrWhiteSpace(projectStatus)
                    && projectStatus != "لم تبدأ")
                || stageList.Any(s =>
                    s.ProgressPercentage > 0m
                    || s.Status is "مكتملة" or "قيد التنفيذ" or "متوقفة"
                    || s.ActualEndDate.HasValue);

            if (!started)
                return "لم يبدأ بعد";
            return completed
                ? "اكتمل — تاريخ البدء الفعلي غير مسجل"
                : "بدأ — تاريخ البدء الفعلي غير مسجل";
        }
    }
}
