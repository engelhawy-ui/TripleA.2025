
namespace SimpleAccountingAppNew.Services.CommercialOperations
{
    /// <summary>
    /// مهمة مخطط جانت (بيانات فقط). المدة بالأيام التقويمية،
    /// وصفر يعني علامة مرحلية (Milestone)، والتبعيات نهاية-إلى-بداية:
    /// لا تبدأ المهمة قبل انتهاء كل ما تعتمد عليه.
    /// </summary>
    public sealed record GanttTask(
        string Id,
        string Name,
        int DurationDays,
        IReadOnlyList<string>? DependsOn = null,
        string? Phase = null,
        decimal PercentComplete = 0m)
    {
        public IReadOnlyList<string> Dependencies =>
            DependsOn ?? Array.Empty<string>();

        public bool IsMilestone => DurationDays == 0;
    }

    /// <summary>مهمة بعد الجدولة: بدايات ونهايات مبكرة ومتأخرة وفائض.</summary>
    public sealed record ScheduledGanttTask(
        GanttTask Task,
        int EarliestStartDay,
        int EarliestFinishDay,
        int LatestStartDay,
        int LatestFinishDay,
        int TotalFloatDays,
        bool IsCritical,
        DateOnly StartDate,
        DateOnly FinishDate);

    /// <summary>ملخص مرحلة (Phase) داخل المخطط.</summary>
    public sealed record GanttPhaseSummary(
        string Phase,
        int TaskCount,
        int StartDay,
        int FinishDay,
        DateOnly StartDate,
        DateOnly FinishDate,
        decimal PercentComplete,
        int CriticalTaskCount);

    /// <summary>
    /// نتيجة تحليل المخطط: أخطاء عربية عند الفشل (تكرار معرف،
    /// تبعية مجهولة، دورة)، وإلا الجدولة والمسار الحرج والمراحل.
    /// </summary>
    public sealed record GanttAnalysis(
        bool Success,
        IReadOnlyList<string> Errors,
        IReadOnlyList<ScheduledGanttTask> Schedule,
        IReadOnlyList<string> CriticalPathIds,
        int ProjectDurationDays,
        DateOnly? ProjectFinishDate,
        IReadOnlyList<GanttPhaseSummary> Phases);

    /// <summary>
    /// منطق جانت النقي: كشف الدورات بترتيب طوبولوجي، تمرير
    /// أمامي وخلفي لحساب الفائض، ومسار حرج بسيط هو أطول سلسلة
    /// مهام حرجة متصلة تحدد مدة المشروع. أيام تقويمية بلا عطلات.
    /// </summary>
    public static class GanttScheduleLogic
    {
        private const string DefaultPhase = "بدون مرحلة";

        /// <summary>أخطاء بنية المهام قبل الجدولة، بالعربية.</summary>
        public static IReadOnlyList<string> Validate(
            IReadOnlyList<GanttTask> tasks)
        {
            var errors = new List<string>();
            var ids = new HashSet<string>();
            foreach (var task in tasks)
            {
                if (string.IsNullOrWhiteSpace(task.Id))
                    errors.Add("معرف كل مهمة مطلوب.");
                else if (!ids.Add(task.Id))
                    errors.Add($"معرف المهمة مكرر: {task.Id}.");
                if (string.IsNullOrWhiteSpace(task.Name))
                    errors.Add($"اسم المهمة مطلوب ({task.Id}).");
                if (task.DurationDays < 0)
                    errors.Add($"مدة المهمة لا تكون سالبة ({task.Id}).");
                if (!CommercialMoney.IsPercent(task.PercentComplete))
                    errors.Add(
                        $"نسبة إنجاز المهمة بين صفر و100 ({task.Id}).");
            }
            foreach (var task in tasks)
            {
                foreach (var dependency in task.Dependencies)
                {
                    if (dependency == task.Id)
                        errors.Add(
                            $"المهمة تعتمد على نفسها ({task.Id}).");
                    else if (!ids.Contains(dependency))
                        errors.Add(
                            $"تبعية غير موجودة: {task.Id} تعتمد على "
                            + $"{dependency}.");
                }
            }
            return errors;
        }

        /// <summary>
        /// تحليل المخطط كاملًا من تاريخ بدء المشروع. عند وجود
        /// دورة تبعيات يفشل التحليل وتُذكر المهام العالقة في الدورة.
        /// </summary>
        public static GanttAnalysis Analyze(
            IReadOnlyList<GanttTask> tasks, DateOnly projectStart)
        {
            var errors = Validate(tasks);
            if (errors.Count > 0)
                return Failed(errors);
            if (tasks.Count == 0)
                return new GanttAnalysis(
                    true, Array.Empty<string>(),
                    Array.Empty<ScheduledGanttTask>(),
                    Array.Empty<string>(), 0, null,
                    Array.Empty<GanttPhaseSummary>());

            var byId = tasks.ToDictionary(t => t.Id);
            var successors = tasks.ToDictionary(
                t => t.Id, _ => new List<string>());
            var indegree = tasks.ToDictionary(t => t.Id, _ => 0);
            foreach (var task in tasks)
            {
                foreach (var dependency in task.Dependencies.Distinct())
                {
                    successors[dependency].Add(task.Id);
                    indegree[task.Id]++;
                }
            }

            // ترتيب طوبولوجي (Kahn) مع الحفاظ على ترتيب الإدخال.
            var order = new List<GanttTask>();
            var ready = new Queue<string>(
                tasks.Where(t => indegree[t.Id] == 0).Select(t => t.Id));
            var remainingIndegree =
                new Dictionary<string, int>(indegree);
            while (ready.Count > 0)
            {
                var id = ready.Dequeue();
                order.Add(byId[id]);
                foreach (var successor in successors[id])
                {
                    if (--remainingIndegree[successor] == 0)
                        ready.Enqueue(successor);
                }
            }
            if (order.Count < tasks.Count)
            {
                var inCycle = tasks
                    .Where(t => remainingIndegree[t.Id] > 0)
                    .Select(t => t.Id);
                return Failed(new[]
                {
                    "دورة في تبعيات المهام تشمل: "
                    + string.Join("، ", inCycle) + "."
                });
            }

            // تمرير أمامي: أبكر بداية ونهاية.
            var earliestStart = new Dictionary<string, int>();
            var earliestFinish = new Dictionary<string, int>();
            foreach (var task in order)
            {
                var start = task.Dependencies.Count == 0
                    ? 0
                    : task.Dependencies.Max(d => earliestFinish[d]);
                earliestStart[task.Id] = start;
                earliestFinish[task.Id] = start + task.DurationDays;
            }
            var projectDuration = earliestFinish.Values.Max();

            // تمرير خلفي: آخر نهاية وبداية دون تأخير المشروع.
            var latestStart = new Dictionary<string, int>();
            var latestFinish = new Dictionary<string, int>();
            for (var i = order.Count - 1; i >= 0; i--)
            {
                var task = order[i];
                var finish = successors[task.Id].Count == 0
                    ? projectDuration
                    : successors[task.Id].Min(s => latestStart[s]);
                latestFinish[task.Id] = finish;
                latestStart[task.Id] = finish - task.DurationDays;
            }

            var schedule = order.Select(task =>
            {
                var es = earliestStart[task.Id];
                var ef = earliestFinish[task.Id];
                var totalFloat = latestStart[task.Id] - es;
                return new ScheduledGanttTask(
                    task, es, ef,
                    latestStart[task.Id], latestFinish[task.Id],
                    totalFloat, totalFloat == 0,
                    projectStart.AddDays(es),
                    // مهمة مدتها ن تنتهي في اليوم ن-1 من بدايتها،
                    // والعلامة المرحلية في يوم بدايتها نفسه.
                    projectStart.AddDays(
                        task.DurationDays == 0 ? es : ef - 1));
            }).ToList();

            var criticalPath = BuildCriticalPath(
                order, byId, earliestStart, earliestFinish,
                latestStart, projectDuration);
            var phases = BuildPhases(schedule, projectStart);
            return new GanttAnalysis(
                true, Array.Empty<string>(), schedule, criticalPath,
                projectDuration,
                projectDuration == 0
                    ? projectStart
                    : projectStart.AddDays(projectDuration - 1),
                phases);
        }

        /// <summary>
        /// المسار الحرج: سلسلة واحدة متصلة من مهام فائضها صفر،
        /// تنتهي بمهمة تنهي المشروع وتُبنى رجوعًا عبر تبعيات
        /// حرجة نهايتها تساوي بداية التالية.
        /// </summary>
        private static IReadOnlyList<string> BuildCriticalPath(
            List<GanttTask> order,
            Dictionary<string, GanttTask> byId,
            Dictionary<string, int> earliestStart,
            Dictionary<string, int> earliestFinish,
            Dictionary<string, int> latestStart,
            int projectDuration)
        {
            bool IsCritical(string id) =>
                latestStart[id] - earliestStart[id] == 0;

            var end = order.LastOrDefault(t =>
                IsCritical(t.Id)
                && earliestFinish[t.Id] == projectDuration);
            if (end is null) return Array.Empty<string>();

            var path = new List<string>();
            var current = end;
            while (true)
            {
                path.Add(current.Id);
                var predecessor = current.Dependencies
                    .Where(d => IsCritical(d)
                        && earliestFinish[d]
                            == earliestStart[current.Id])
                    .Select(d => byId[d])
                    .FirstOrDefault();
                if (predecessor is null) break;
                current = predecessor;
            }
            path.Reverse();
            return path;
        }

        private static IReadOnlyList<GanttPhaseSummary> BuildPhases(
            List<ScheduledGanttTask> schedule, DateOnly projectStart) =>
            schedule
                .GroupBy(s => string.IsNullOrWhiteSpace(s.Task.Phase)
                    ? DefaultPhase
                    : s.Task.Phase!.Trim())
                .Select(group =>
                {
                    var items = group.ToList();
                    var startDay = items.Min(s => s.EarliestStartDay);
                    var finishDay = items.Max(s => s.EarliestFinishDay);
                    var totalDuration =
                        items.Sum(s => s.Task.DurationDays);
                    // إنجاز المرحلة مرجح بالمدة، والعلامات وحدها
                    // تُحسب بمتوسط بسيط.
                    var percent = totalDuration > 0
                        ? items.Sum(s => s.Task.PercentComplete
                                * s.Task.DurationDays)
                            / totalDuration
                        : items.Average(s => s.Task.PercentComplete);
                    return new GanttPhaseSummary(
                        group.Key,
                        items.Count,
                        startDay,
                        finishDay,
                        projectStart.AddDays(startDay),
                        projectStart.AddDays(
                            finishDay == startDay
                                ? startDay
                                : finishDay - 1),
                        CommercialMoney.Round(percent),
                        items.Count(s => s.IsCritical));
                })
                .OrderBy(p => p.StartDay)
                .ThenBy(p => p.Phase)
                .ToList();

        private static GanttAnalysis Failed(
            IReadOnlyList<string> errors) =>
            new(false, errors,
                Array.Empty<ScheduledGanttTask>(),
                Array.Empty<string>(), 0, null,
                Array.Empty<GanttPhaseSummary>());
    }
}
