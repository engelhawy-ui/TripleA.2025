using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>حالة مرحلة مقابل ميزانيتها التقديرية (بند 3).</summary>
    public enum StageBudgetStatus
    {
        /// <summary>لا ميزانية محددة — لا مقارنة ولا تنبيه.</summary>
        NoBudget = 0,
        /// <summary>الفعلي أقل من 80% من التقديري.</summary>
        WithinBudget = 1,
        /// <summary>الفعلي بلغ 80% فأكثر ولم يتجاوز التقديري بعد.</summary>
        NearLimit = 2,
        /// <summary>الفعلي تجاوز التقديري.</summary>
        OverBudget = 3
    }

    /// <summary>
    /// صف مقارنة تقديري/فعلي لمرحلة واحدة. للمرحلة الأم يُجمَّع
    /// الفعلي من فروعها، والتقديري من ميزانيتها الخاصة إن وُجدت
    /// وإلا من مجموع ميزانيات فروعها (IsRolledUpBudget) — لا جمع
    /// للاثنين معًا حتى لا تُحسب الميزانية مرتين.
    /// </summary>
    public class StageBudgetRow
    {
        public int StageId { get; set; }
        public string StageName { get; set; } = string.Empty;
        /// <summary>الاسم مع إزاحة بصرية بحسب العمق في شجرة المراحل.</summary>
        public string DisplayName { get; set; } = string.Empty;
        public int Depth { get; set; }
        public bool IsParent { get; set; }
        /// <summary>ميزانية المرحلة نفسها كما أدخلها المستخدم (للتعديل).</summary>
        public decimal? OwnEstimatedBudget { get; set; }
        /// <summary>نص خانة تعديل الميزانية في الجدول (فارغ = بلا ميزانية).</summary>
        public string OwnEstimatedBudgetText
        {
            get => OwnEstimatedBudget?.ToString(
                System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;
            set { /* الحفظ في معالج تعديل الخلية، لا ربط مباشر */ }
        }
        /// <summary>التقديري المستخدم في المقارنة (خاص أو مجمَّع من الفروع).</summary>
        public decimal? EstimatedBudget { get; set; }
        public bool IsRolledUpBudget { get; set; }
        /// <summary>الفعلي: مجموع مصروفات المشروع المرتبطة بالمرحلة وفروعها.</summary>
        public decimal ActualCost { get; set; }
        /// <summary>المتبقي من الميزانية (سالب = مقدار التجاوز). فارغ بلا ميزانية.</summary>
        public decimal? Remaining => EstimatedBudget.HasValue
            ? EstimatedBudget.Value - ActualCost : null;
        /// <summary>نسبة المستهلك من الميزانية %. فارغة بلا ميزانية أو بميزانية صفر.</summary>
        public decimal? UsedPercent => EstimatedBudget is > 0
            ? ActualCost / EstimatedBudget.Value * 100m : null;
        /// <summary>نسبة الانحراف % = (الفعلي − التقديري) ÷ التقديري × 100. سالبة = تحت الميزانية.</summary>
        public decimal? DeviationPercent => EstimatedBudget is > 0
            ? (ActualCost - EstimatedBudget.Value) / EstimatedBudget.Value * 100m : null;
        public StageBudgetStatus Status { get; set; }

        public string EstimatedDisplay => EstimatedBudget.HasValue
            ? EstimatedBudget.Value.ToString("N2") + (IsRolledUpBudget ? " (مجموع الفروع)" : "")
            : "—";
        public string RemainingDisplay => Remaining.HasValue
            ? Remaining.Value.ToString("N2") : "—";
        public string UsedPercentDisplay => UsedPercent.HasValue
            ? UsedPercent.Value.ToString("F1") + "%" : "—";
        public string DeviationDisplay => DeviationPercent.HasValue
            ? (DeviationPercent.Value > 0 ? "+" : "") + DeviationPercent.Value.ToString("F1") + "%"
            : "—";
        /// <summary>مفتاح نصي للحالة لتلوين الصف في الواجهة.</summary>
        public string StatusKey => Status.ToString();
        public string StatusDisplay => Status switch
        {
            StageBudgetStatus.OverBudget => EstimatedBudget is > 0
                ? $"⚠ تجاوز الميزانية بمقدار {ActualCost - EstimatedBudget.Value:N2}"
                : $"⚠ تجاوز الميزانية (تقديري صفر وفعلي {ActualCost:N2})",
            StageBudgetStatus.NearLimit => "⚠ اقترب من حد الميزانية",
            StageBudgetStatus.WithinBudget => "داخل الميزانية",
            _ => "بلا ميزانية تقديرية"
        };
    }

    /// <summary>نتيجة مقارنة مراحل مشروع كاملة مع إجمالياتها وتنبيهها.</summary>
    public class StageBudgetSummary
    {
        public List<StageBudgetRow> Rows { get; set; } = new();
        /// <summary>مجموع تقديري المراحل الجذرية ذات الميزانية فقط.</summary>
        public decimal TotalEstimated { get; set; }
        /// <summary>كل مصروفات المشروع المرتبطة بمراحل (بلا ازدواج أب/فرع).</summary>
        public decimal TotalActual { get; set; }
        /// <summary>هل توجد مرحلة نهائية بلا ميزانية؟ عندها الإجمالي التقديري ناقص.</summary>
        public bool HasStageWithoutBudget { get; set; }
        public int OverBudgetCount { get; set; }
        public int NearLimitCount { get; set; }
        public bool HasAlert => OverBudgetCount > 0 || NearLimitCount > 0;

        /// <summary>نص التنبيه الملخص أعلى جدول المقارنة.</summary>
        public string AlertText
        {
            get
            {
                if (Rows.Count == 0)
                    return "لا مراحل في المشروع بعد.";
                if (Rows.All(r => r.Status == StageBudgetStatus.NoBudget))
                    return "لم تُحدَّد ميزانية تقديرية لأي مرحلة بعد — اكتب الميزانية في خانة «الميزانية التقديرية» أمام المرحلة وستظهر المقارنة والتنبيهات هنا فورًا.";
                var parts = new List<string>();
                if (OverBudgetCount > 0)
                    parts.Add($"⚠ {OverBudgetCount} مرحلة تجاوزت ميزانيتها التقديرية");
                if (NearLimitCount > 0)
                    parts.Add($"⚠ {NearLimitCount} مرحلة اقتربت من حد ميزانيتها (80% فأكثر)");
                if (parts.Count == 0)
                    parts.Add("كل المراحل ذات الميزانية داخل حدودها التقديرية");
                string text = string.Join("  |  ", parts)
                    + $"  |  إجمالي التقديري: {TotalEstimated:N2}  |  إجمالي الفعلي: {TotalActual:N2}";
                if (HasStageWithoutBudget)
                    text += "  |  تنبيه: توجد مراحل نهائية بلا ميزانية فالإجمالي التقديري لا يشملها";
                return text;
            }
        }
    }

    /// <summary>
    /// مقارنة التقديري بالفعلي لكل مرحلة (بند 3) — منطق نقي بلا
    /// قاعدة بيانات: الفعلي من مصروفات المشروع المرتبطة بالمراحل
    /// كما هي (كل أنواع المصروف: تكلفة مشروع ونيابة عن العميل،
    /// فكلاهما مال صُرف على المرحلة)، بلا أي تغيير في البيانات.
    /// حد الاقتراب 80% من الميزانية، والتجاوز ما فوق 100%.
    /// </summary>
    public static class StageBudgetLogic
    {
        public const decimal NearLimitThresholdPercent = 80m;

        public static StageBudgetStatus Classify(decimal? estimated, decimal actual)
        {
            if (!estimated.HasValue)
                return StageBudgetStatus.NoBudget;
            if (estimated.Value <= 0)
                return actual > 0
                    ? StageBudgetStatus.OverBudget
                    : StageBudgetStatus.WithinBudget;
            decimal used = actual / estimated.Value * 100m;
            if (used > 100m)
                return StageBudgetStatus.OverBudget;
            if (used >= NearLimitThresholdPercent)
                return StageBudgetStatus.NearLimit;
            return StageBudgetStatus.WithinBudget;
        }

        public static StageBudgetSummary Build(
            IEnumerable<SiteProjectStage> stages,
            IEnumerable<SiteProjectExpense> expenses)
        {
            var stageList = stages.ToList();
            var expenseList = expenses.ToList();
            var byId = stageList.ToDictionary(s => s.Id);
            var children = stageList
                .Where(s => s.ParentStageId.HasValue && byId.ContainsKey(s.ParentStageId.Value))
                .GroupBy(s => s.ParentStageId!.Value)
                .ToDictionary(g => g.Key, g => g.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList());
            var actualByStage = expenseList
                .Where(e => e.StageId.HasValue)
                .GroupBy(e => e.StageId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));

            // تجميع صاعد: فعلي الأم = فعليها المباشر + فروعها،
            // وتقديريها = ميزانيتها الخاصة أو مجموع تقديري فروعها.
            var memo = new Dictionary<int, (decimal Actual, decimal? Estimated, bool RolledUp)>();
            (decimal, decimal?, bool) Aggregate(SiteProjectStage stage, HashSet<int> path)
            {
                if (memo.TryGetValue(stage.Id, out var cached))
                    return cached;
                // حماية من دورة أبوة في بيانات قديمة: لا تعليق ولا انهيار
                if (!path.Add(stage.Id))
                    return (actualByStage.GetValueOrDefault(stage.Id), stage.EstimatedBudget, false);
                decimal actual = actualByStage.GetValueOrDefault(stage.Id);
                decimal? childEstimated = null;
                if (children.TryGetValue(stage.Id, out var kids))
                {
                    foreach (var kid in kids)
                    {
                        var (kidActual, kidEstimated, _) = Aggregate(kid, path);
                        actual += kidActual;
                        if (kidEstimated.HasValue)
                            childEstimated = (childEstimated ?? 0m) + kidEstimated.Value;
                    }
                }
                path.Remove(stage.Id);
                var result = stage.EstimatedBudget.HasValue
                    ? (actual, stage.EstimatedBudget, false)
                    : (actual, childEstimated, childEstimated.HasValue);
                memo[stage.Id] = result;
                return result;
            }

            var rows = new List<StageBudgetRow>();
            void Walk(SiteProjectStage stage, int depth, HashSet<int> path)
            {
                if (!path.Add(stage.Id))
                    return;
                var (actual, estimated, rolledUp) = Aggregate(stage, new HashSet<int>());
                bool isParent = children.ContainsKey(stage.Id);
                rows.Add(new StageBudgetRow
                {
                    StageId = stage.Id,
                    StageName = stage.StageName,
                    DisplayName = (depth > 0 ? new string('—', depth) + " " : "") + stage.StageName,
                    Depth = depth,
                    IsParent = isParent,
                    OwnEstimatedBudget = stage.EstimatedBudget,
                    EstimatedBudget = estimated,
                    IsRolledUpBudget = rolledUp,
                    ActualCost = actual,
                    Status = Classify(estimated, actual)
                });
                if (children.TryGetValue(stage.Id, out var kids))
                    foreach (var kid in kids)
                        Walk(kid, depth + 1, path);
                path.Remove(stage.Id);
            }

            var roots = stageList
                .Where(s => !s.ParentStageId.HasValue || !byId.ContainsKey(s.ParentStageId.Value))
                .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
                .ToList();
            foreach (var root in roots)
                Walk(root, 0, new HashSet<int>());

            // الإجماليات من الجذور فقط حتى لا يُحسب الفرع وأمه مرتين،
            // والفعلي الكلي من المصروفات نفسها (يشمل أي مصروف على
            // مرحلة غير موجودة في القائمة فلا يختفي مال من الإجمالي).
            int CountWithoutDescendantSameStatus(
                List<StageBudgetRow> allRows,
                List<SiteProjectStage> allStages,
                StageBudgetStatus status)
            {
                var statusById = allRows.ToDictionary(r => r.StageId, r => r.Status);
                bool HasDescendantWithStatus(int stageId, HashSet<int> seen)
                {
                    if (!children.TryGetValue(stageId, out var kids))
                        return false;
                    foreach (var kid in kids)
                    {
                        if (!seen.Add(kid.Id))
                            continue;
                        if (statusById.GetValueOrDefault(kid.Id) == status
                            || HasDescendantWithStatus(kid.Id, seen))
                            return true;
                    }
                    return false;
                }
                // الأم المجمَّعة من فروعها (IsRolledUpBudget) لا
                // تُعدّ أبدًا: حالتها انعكاس حسابي لفروعها لا
                // ميزانية مستقلة، فعدّها ازدواج (أم «اقتربت»
                // لمجرد تجاوز فرعها مثلًا)
                return allRows.Count(r => r.Status == status
                    && !r.IsRolledUpBudget
                    && !HasDescendantWithStatus(r.StageId, new HashSet<int>()));
            }

            var rootRows = rows.Where(r => r.Depth == 0).ToList();
            return new StageBudgetSummary
            {
                Rows = rows,
                TotalEstimated = rootRows
                    .Where(r => r.EstimatedBudget.HasValue)
                    .Sum(r => r.EstimatedBudget!.Value),
                TotalActual = expenseList.Sum(e => e.Amount),
                HasStageWithoutBudget = rows.Any(r => !r.IsParent
                    && r.Status == StageBudgetStatus.NoBudget),
                // العدّ بلا ازدواج أب/فرع: تُعدّ المرحلة إن لم يكن
                // لها فرع بنفس الحالة (تجاوز الأم انعكاس لفروعها)،
                // وإن كان التجاوز على ميزانية الأم وحدها عُدّت هي.
                OverBudgetCount = CountWithoutDescendantSameStatus(
                    rows, stageList, StageBudgetStatus.OverBudget),
                NearLimitCount = CountWithoutDescendantSameStatus(
                    rows, stageList, StageBudgetStatus.NearLimit)
            };
        }
    }
}
