
namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهمة 47: خطة إعادة تشغيل الظلي بلا ازدواج.
    /// كل قيد ظلي رقمه مشتق من مستنده (SH-…)، فإعادة
    /// التشغيل على نفس المصادر تقارن الطازج بالمحفوظ
    /// وتخرج أربع حالات صريحة: جديد يُحفظ، ومطابق لا يُمس،
    /// ومتغيّر مصدره بعد الحفظ يبقى محفوظه معروضًا بتنبيه
    /// ولا يُستبدل صامتًا، ومحفوظ اختفى مصدره يبقى بتنبيه
    /// ولا يُحذف صامتًا. لا كتابة هنا؛ التنفيذ للمستدعي
    /// عبر مستودع الحفظ بمفتاح عدم تكرار لكل مستند.
    /// </summary>
    public sealed record ShadowRerunPlan(
        IReadOnlyList<GlJournalEntry> NewEntries,
        IReadOnlyList<GlJournalEntry> UnchangedEntries,
        IReadOnlyList<ShadowRerunConflict> ChangedSource,
        IReadOnlyList<GlJournalEntry> OrphanedSaved)
    {
        /// <summary>إعادة تشغيل نظيفة: لا جديد ولا تعارض ولا يتيم.</summary>
        public bool IsNoOp =>
            NewEntries.Count == 0 &&
            ChangedSource.Count == 0 &&
            OrphanedSaved.Count == 0;
    }

    /// <summary>قيد محفوظ تغيّر مصدره الطازج؛ المحفوظ هو المعروض.</summary>
    public sealed record ShadowRerunConflict(
        GlJournalEntry Saved,
        GlJournalEntry Fresh,
        string ReasonAr);

    public static class ShadowRerunPlanner
    {
        /// <summary>
        /// مقارنة قيود ظلية طازجة (مسودات المحول) بالمحفوظة
        /// المرحّلة. القيود اليدوية/التجريبية خارج المقارنة:
        /// يمرّر المستدعي المحفوظ الظلي وحده في
        /// <paramref name="savedShadowEntries"/>.
        /// </summary>
        public static ShadowRerunPlan Plan(
            IEnumerable<GlJournalEntry> savedShadowEntries,
            IEnumerable<GlJournalEntry> freshEntries)
        {
            var saved = (savedShadowEntries ??
                         Enumerable.Empty<GlJournalEntry>())
                .GroupBy(e => e.Id, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(),
                    StringComparer.Ordinal);
            var fresh = (freshEntries ?? Enumerable.Empty<GlJournalEntry>())
                .ToList();

            var newEntries = new List<GlJournalEntry>();
            var unchanged = new List<GlJournalEntry>();
            var changed = new List<ShadowRerunConflict>();
            var seenFresh = new HashSet<string>(StringComparer.Ordinal);

            foreach (var entry in fresh)
            {
                if (!seenFresh.Add(entry.Id))
                {
                    changed.Add(new ShadowRerunConflict(entry, entry,
                        $"القيد الطازج {entry.Id} مكرر في نفس التشغيل؛ التكرار مرفوض ولا يُحفظ ثانية."));
                    continue;
                }
                if (!saved.TryGetValue(entry.Id, out var existing))
                {
                    newEntries.Add(entry);
                    continue;
                }
                if (SameContent(existing, entry))
                    unchanged.Add(existing);
                else
                    changed.Add(new ShadowRerunConflict(existing, entry,
                        $"{entry.Id}: تغيّر مصدره التشغيلي بعد حفظه الظلي؛ المعروض هو المحفوظ ولم يُستبدل صامتًا — صحّح بقيد يدوي أو عكس، لا بتعديل المرحّل."));
            }

            var orphaned = saved.Values
                .Where(e => !seenFresh.Contains(e.Id))
                .OrderBy(e => e.Id, StringComparer.Ordinal)
                .ToList();

            return new ShadowRerunPlan(
                newEntries, unchanged, changed, orphaned);
        }

        /// <summary>
        /// تطابق محتوى قيدين: التاريخ والوصف والأسطر
        /// (حساب/جانب/أبعاد) بلا اعتبار حالة الترحيل،
        /// فالمسودة الطازجة تطابق محفوظها المرحّل.
        /// </summary>
        public static bool SameContent(
            GlJournalEntry left, GlJournalEntry right)
        {
            if (left is null || right is null) return false;
            if (!string.Equals(left.Id, right.Id, StringComparison.Ordinal) ||
                left.Date != right.Date ||
                !string.Equals(left.Description, right.Description,
                    StringComparison.Ordinal) ||
                left.Lines.Count != right.Lines.Count)
                return false;

            static string Key(GlJournalLine line)
            {
                var dims = line.EffectiveDimensions;
                return string.Join("|",
                    line.AccountCode,
                    line.Debit.ToString("0.00",
                        System.Globalization.CultureInfo.InvariantCulture),
                    line.Credit.ToString("0.00",
                        System.Globalization.CultureInfo.InvariantCulture),
                    dims.ProjectRef ?? "", dims.ClientRef ?? "",
                    dims.SupplierRef ?? "", dims.CostCenterRef ?? "",
                    dims.ContractRef ?? "", dims.EmployeeRef ?? "",
                    dims.PartnerRef ?? "",
                    dims.AssociationRef ?? "", dims.FundRef ?? "");
            }

            return left.Lines.Select(Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .SequenceEqual(right.Lines.Select(Key)
                    .OrderBy(k => k, StringComparer.Ordinal));
        }
    }
}
