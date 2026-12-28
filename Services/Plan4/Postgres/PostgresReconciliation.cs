using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// مطابقة ما بعد النسخ: لقطة مصدر (SQLite) مقابل لقطة هدف
    /// (PostgreSQL) لكل جدول — عدد صفوف، مجاميع أعمدة فلوس،
    /// أصغر/أكبر مفتاح، وبصمة محتوى إن حُسبت. منطق مقارنة نقي
    /// (BCL فقط): من يحسب اللقطات من قاعدتين حقيقيتين يأتي
    /// لاحقًا؛ هنا تُحسم قواعد الحكم فقط حتى لا يُقطع على فرق
    /// غير مفسَّر. التفاوت المالي افتراضيًا صفر: أي تفاوت مقبول
    /// (تقريب REAL قديم مثلًا) يُعلن صراحة ويُوثَّق سببه.
    /// </summary>

    /// <summary>
    /// لقطة جدول من جهة واحدة. MinKey/MaxKey للمفتاح
    /// العددي المفرد تاريخيًا، وMinKeyText/MaxKeyText
    /// التمثيل القانوني لأي مفتاح (نصي/Guid/مركب) كما
    /// ينتجه PgCopyKey.ToCanonicalString.
    /// </summary>
    public sealed record PgTableSnapshot(
        string Table,
        long RowCount,
        IReadOnlyDictionary<string, decimal>? MoneySums = null,
        string? Checksum = null,
        long? MinKey = null,
        long? MaxKey = null,
        string? MinKeyText = null,
        string? MaxKeyText = null)
    {
        public IReadOnlyDictionary<string, decimal> Sums =>
            MoneySums ?? new Dictionary<string, decimal>();
    }

    public enum PgReconciliationStatus
    {
        Match,
        Mismatch,
        MissingInTarget,
        ExtraInTarget
    }

    /// <summary>
    /// فرق مجموع فلوس واحد؛ القيمة الغائبة من جهة تبقى null
    /// ظاهرة بدل أن تُعامل صفرًا فيخفي غيابُ عمودٍ فرقًا حقيقيًا.
    /// </summary>
    public sealed record PgMoneyDifference(
        string Column,
        decimal? Source,
        decimal? Target,
        decimal? Difference);

    public sealed record PgTableReconciliation(
        string Table,
        PgReconciliationStatus Status,
        long? SourceRows,
        long? TargetRows,
        IReadOnlyList<PgMoneyDifference> MoneyDifferences,
        bool? ChecksumMatches,
        bool? KeyRangeMatches)
    {
        public long? RowDifference =>
            SourceRows.HasValue && TargetRows.HasValue
                ? TargetRows.Value - SourceRows.Value
                : null;
    }

    public sealed record PgReconciliationResult(
        IReadOnlyList<PgTableReconciliation> Tables)
    {
        /// <summary>مطابقة كاملة = كل جدول Match، لا أغلبية.</summary>
        public bool IsReconciled => Tables.All(
            t => t.Status == PgReconciliationStatus.Match);

        public int Mismatched => Tables.Count(
            t => t.Status != PgReconciliationStatus.Match);
    }

    public static class PostgresReconciliation
    {
        public static PgReconciliationResult Compare(
            IReadOnlyList<PgTableSnapshot> source,
            IReadOnlyList<PgTableSnapshot> target,
            decimal moneyTolerance = 0m)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(target);
            if (moneyTolerance < 0m)
                throw new ArgumentOutOfRangeException(
                    nameof(moneyTolerance),
                    "التفاوت المالي لا يكون سالبًا.");

            var sourceByName = Index(source, nameof(source));
            var targetByName = Index(target, nameof(target));

            var names = sourceByName.Keys
                .Union(targetByName.Keys,
                    StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

            var tables = new List<PgTableReconciliation>();
            foreach (var name in names)
            {
                var inSource = sourceByName.TryGetValue(
                    name, out var src);
                var inTarget = targetByName.TryGetValue(
                    name, out var dst);

                if (!inTarget)
                {
                    tables.Add(new PgTableReconciliation(
                        src!.Table,
                        PgReconciliationStatus.MissingInTarget,
                        src.RowCount, null,
                        Array.Empty<PgMoneyDifference>(), null, null));
                    continue;
                }

                if (!inSource)
                {
                    tables.Add(new PgTableReconciliation(
                        dst!.Table,
                        PgReconciliationStatus.ExtraInTarget,
                        null, dst.RowCount,
                        Array.Empty<PgMoneyDifference>(), null, null));
                    continue;
                }

                tables.Add(CompareTable(
                    src!, dst!, moneyTolerance));
            }

            return new PgReconciliationResult(tables);
        }

        private static PgTableReconciliation CompareTable(
            PgTableSnapshot source,
            PgTableSnapshot target,
            decimal moneyTolerance)
        {
            var differences = new List<PgMoneyDifference>();
            var moneyColumns = source.Sums.Keys
                .Union(target.Sums.Keys,
                    StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase);
            foreach (var column in moneyColumns)
            {
                var hasSource = TryGetSum(
                    source.Sums, column, out var sourceSum);
                var hasTarget = TryGetSum(
                    target.Sums, column, out var targetSum);

                if (!hasSource || !hasTarget)
                {
                    differences.Add(new PgMoneyDifference(
                        column,
                        hasSource ? sourceSum : null,
                        hasTarget ? targetSum : null,
                        null));
                    continue;
                }

                var difference = targetSum - sourceSum;
                if (Math.Abs(difference) > moneyTolerance)
                {
                    differences.Add(new PgMoneyDifference(
                        column, sourceSum, targetSum, difference));
                }
            }

            bool? checksumMatches =
                source.Checksum is not null &&
                target.Checksum is not null
                    ? string.Equals(source.Checksum, target.Checksum,
                        StringComparison.Ordinal)
                    : null;

            // النطاق القانوني النصي أولًا إن حضر بالجهتين
            // (يغطي النصي/Guid/المركب)، وإلا العددي التاريخي
            // إن حضر بالجهتين، وإلا غير معروف لا فرق كاذب.
            bool? keyRangeMatches =
                source.MinKeyText is not null
                && target.MinKeyText is not null
                && source.MaxKeyText is not null
                && target.MaxKeyText is not null
                    ? string.Equals(
                          source.MinKeyText, target.MinKeyText,
                          StringComparison.Ordinal)
                      && string.Equals(
                          source.MaxKeyText, target.MaxKeyText,
                          StringComparison.Ordinal)
                    : source.MinKey.HasValue
                      && target.MinKey.HasValue
                      && source.MaxKey.HasValue
                      && target.MaxKey.HasValue
                        ? source.MinKey == target.MinKey &&
                          source.MaxKey == target.MaxKey
                        : null;

            var isMatch =
                source.RowCount == target.RowCount &&
                differences.Count == 0 &&
                checksumMatches != false &&
                keyRangeMatches != false;

            return new PgTableReconciliation(
                source.Table,
                isMatch
                    ? PgReconciliationStatus.Match
                    : PgReconciliationStatus.Mismatch,
                source.RowCount, target.RowCount,
                differences, checksumMatches, keyRangeMatches);
        }

        private static Dictionary<string, PgTableSnapshot> Index(
            IReadOnlyList<PgTableSnapshot> snapshots, string side)
        {
            var byName = new Dictionary<string, PgTableSnapshot>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var snapshot in snapshots)
            {
                if (string.IsNullOrWhiteSpace(snapshot.Table))
                    throw new ArgumentException(
                        "لقطة جدول بلا اسم.", side);
                if (snapshot.RowCount < 0)
                    throw new ArgumentException(
                        $"عدد صفوف سالب للجدول {snapshot.Table}.",
                        side);
                if (!byName.TryAdd(snapshot.Table, snapshot))
                    throw new ArgumentException(
                        $"لقطتان للجدول نفسه: {snapshot.Table}.",
                        side);
            }

            return byName;
        }

        private static bool TryGetSum(
            IReadOnlyDictionary<string, decimal> sums,
            string column,
            out decimal value)
        {
            foreach (var pair in sums)
            {
                if (string.Equals(pair.Key, column,
                        StringComparison.OrdinalIgnoreCase))
                {
                    value = pair.Value;
                    return true;
                }
            }

            value = 0m;
            return false;
        }
    }
}
