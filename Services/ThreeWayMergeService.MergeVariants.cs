// جداول بلا مفتاح وتطبيع الأعمدة وإزالة تكرار الإشعارات.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class ThreeWayMergeService
    {
        /// <summary>
        /// جدول بلا مفتاح أساسي: هوية الصف هي محتواه كاملاً، والدمج بعدّ النسخ
        /// المتماثلة: merged = local + cloud − base لكل محتوى مميز.
        /// </summary>
        private static List<MergedRow> MergeTableWithoutPk(
            UnionTable table,
            Dictionary<string, List<Dictionary<string, object?>>> baseRows,
            Dictionary<string, List<Dictionary<string, object?>>> localRows,
            Dictionary<string, List<Dictionary<string, object?>>> cloudRows,
            List<string> warnings,
            ref TableStats stats)
        {
            var merged = new List<MergedRow>();
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string key in baseRows.Keys.Concat(localRows.Keys).Concat(cloudRows.Keys))
            {
                keys.Add(key);
            }

            foreach (string key in keys)
            {
                int baseCount = baseRows.TryGetValue(key, out var b) ? b.Count : 0;
                int localCount = localRows.TryGetValue(key, out var l) ? l.Count : 0;
                int cloudCount = cloudRows.TryGetValue(key, out var c) ? c.Count : 0;

                int mergedCount;
                if (localCount == cloudCount)
                {
                    mergedCount = localCount;
                }
                else if (localCount == baseCount)
                {
                    mergedCount = cloudCount;
                }
                else if (cloudCount == baseCount)
                {
                    mergedCount = localCount;
                }
                else
                {
                    // الجانبان غيّرا العدد باتجاهين مختلفين: الأكبر يحفظ البيانات
                    mergedCount = Math.Max(localCount, cloudCount);
                    warnings.Add(
                        $"جدول «{table.Name}» بلا مفتاح أساسي وتغيّر عدد صفوف متماثلة فيه من الجانبين " +
                        $"({baseCount} في الأصل، {localCount} محلياً، {cloudCount} سحابياً)؛ أُبقي العدد الأكبر حتى لا تضيع صفوف.");
                }

                if (mergedCount > baseCount)
                {
                    stats.LocalAdds += Math.Max(0, Math.Min(localCount, mergedCount) - baseCount);
                    stats.CloudAdds += Math.Max(0, mergedCount - Math.Max(baseCount, localCount));
                }
                else if (mergedCount < baseCount)
                {
                    stats.Deleted += baseCount - mergedCount;
                }

                var sample = (l?.FirstOrDefault() ?? c?.FirstOrDefault() ?? b?.FirstOrDefault())!;
                string source = localCount > baseCount ? "local" : cloudCount > baseCount ? "cloud" : "base";
                for (int i = 0; i < mergedCount; i++)
                {
                    var row = new MergedRow { KeyText = KeyText(table, sample) };
                    foreach (var col in table.Cols)
                    {
                        row.Cells[col.Name] = new Cell { Value = sample[col.Name], Source = source };
                    }
                    merged.Add(row);
                }
            }

            return merged;
        }

        private static void NormalizeAbsentColumns(
            UnionTable table,
            Dictionary<string, List<Dictionary<string, object?>>> baseRows,
            Dictionary<string, List<Dictionary<string, object?>>> sideRows,
            TableMeta? sideMeta)
        {
            if (sideMeta == null || ReferenceEquals(sideRows, baseRows))
            {
                return;
            }
            var absentCols = table.Cols
                .Where(c => sideMeta.FindColumn(c.Name) == null)
                .Select(c => c.Name)
                .ToList();
            if (absentCols.Count == 0)
            {
                return;
            }
            foreach (var (key, bucket) in sideRows)
            {
                if (!baseRows.TryGetValue(key, out var baseBucket))
                {
                    continue;
                }
                foreach (string col in absentCols)
                {
                    bucket[0][col] = baseBucket[0][col];
                }
            }
        }

        private static Dictionary<string, object?> RowValues(MergedRow row) =>
            row.Cells.ToDictionary(kv => kv.Key, kv => kv.Value.Value, StringComparer.OrdinalIgnoreCase);

        private static string KeyText(UnionTable table, Dictionary<string, object?> row)
        {
            if (table.PkColumns.Count == 0)
            {
                return RowToJson(row, table.Cols);
            }
            return string.Join("|", table.PkColumns.Select(c => ValueToText(row[c]) ?? "NULL"));
        }

        private static object? LaterStamp(object? a, object? b)
        {
            if (a == null) return b;
            if (b == null) return a;
            return string.CompareOrdinal(ValueToText(a), ValueToText(b)) >= 0 ? a : b;
        }

        // ---------------------------------------------------------------
        // إصلاح الروابط بعد إعادة الترقيم
        // ---------------------------------------------------------------

        /// <summary>
        /// خلية فازت من جانب السحابة وتشير إلى صف سحابي أُعيد ترقيمه يجب أن تتبع
        /// إعادة الترقيم، أياً كان نوع الرابط: مفتاح خارجي معلن، رابط بلا FK مسجل،
        /// رابط متعدد الأشكال، أو عمود ‎*Id يطابق جدولاً بالاصطلاح. خلايا المحلي/
        /// الأصل تحتفظ بقيمتها (تشير إلى صفوف احتفظت بمعرفاتها). ورابط غيّره
        /// الجانبان للقيمة نفسها لكنها أُعيد ترقيمها سحابياً يعني صفين مختلفين،
        /// فيتحول لتعارض مسجل بقيمة الأصل. ورابط مجهول الهدف قيمته أُعيد ترقيمها
        /// في جدول ما يرفض الدمج صراحة بدل توجيهه لصف آخر بصمت.
        /// </summary>
        /// <summary>
        /// إزالة تكرار الإشعارات بمفتاح طبيعي: النوع والعنوان والنص
        /// والكيان المرتبط (بعد إصلاح روابطه) ورابط الإجراء
        /// والمستخدم المستهدف ووقت التذكير والتعليق والبيانات
        /// الإضافية. إشعار مجدول وُلّد على الجهازين قبل المزامنة
        /// يصل بمعرفين مختلفين فيبدو إشعارين؛ يُبقى واحد: المقروء
        /// أولًا (حالة القراءة لا تضيع)، ثم الأقدم إنشاءً، ثم
        /// الأصغر معرفًا، وتُدمج أعلام الإرسال لسطح المكتب.
        /// تاريخ الإنشاء وحده ليس جزءًا من المفتاح لأن لحظة
        /// التوليد تختلف بين الجهازين حتمًا.
        /// </summary>
        private static int DeduplicateNotifications(
            List<UnionTable> tables,
            Dictionary<string, List<MergedRow>> mergedAll,
            List<string> warnings)
        {
            var table = tables.FirstOrDefault(t =>
                string.Equals(t.Name, "Notifications", StringComparison.OrdinalIgnoreCase));
            if (table == null || !mergedAll.TryGetValue(table.Name, out var rows)
                || rows.Count < 2)
                return 0;

            string[] keyColumns =
            {
                "Type", "Title", "Message", "RelatedEntityType",
                "RelatedEntityId", "ActionUrl", "TargetUser",
                "ReminderDate", "Comment", "AdditionalData"
            };
            // مخطط أقدم بلا أعمدة المفتاح الأساسية: لا تخمين
            if (table.FindColumn("Title") == null
                || table.FindColumn("Message") == null
                || table.FindColumn("Type") == null)
                return 0;
            var presentKeyColumns = keyColumns
                .Where(c => table.FindColumn(c) != null).ToList();

            string NaturalKey(MergedRow row) => string.Join("\u001f",
                presentKeyColumns.Select(c =>
                    ValueToText(row.Cells.TryGetValue(c, out var cell)
                        ? cell.Value : null) ?? "\u0000"));
            bool IsRead(MergedRow row) =>
                row.Cells.TryGetValue("IsRead", out var cell)
                && cell.Value is long read && read != 0;
            string CreatedAt(MergedRow row) =>
                ValueToText(row.Cells.TryGetValue("CreatedAt", out var cell)
                    ? cell.Value : null) ?? string.Empty;
            long Id(MergedRow row) =>
                row.Cells.TryGetValue("Id", out var cell)
                && cell.Value is long id ? id : long.MaxValue;

            var kept = new List<MergedRow>();
            int removed = 0;
            foreach (var group in rows.GroupBy(NaturalKey))
            {
                var ordered = group
                    .OrderByDescending(IsRead)
                    .ThenBy(CreatedAt, StringComparer.Ordinal)
                    .ThenBy(Id)
                    .ToList();
                var keeper = ordered[0];
                foreach (var duplicate in ordered.Skip(1))
                {
                    removed++;
                    // أعلام الإرسال: أُرسل من أي نسخة = أُرسل
                    foreach (string flag in new[]
                             { "IsDesktopNotificationSent", "IsReminderSent" })
                    {
                        if (keeper.Cells.TryGetValue(flag, out var keeperCell)
                            && duplicate.Cells.TryGetValue(flag, out var dupCell)
                            && dupCell.Value is long sent && sent != 0)
                        {
                            keeperCell.Value = 1L;
                        }
                    }
                    if (keeper.Cells.TryGetValue(
                            "DesktopNotificationSentAt", out var keeperAt)
                        && keeperAt.Value == null
                        && duplicate.Cells.TryGetValue(
                            "DesktopNotificationSentAt", out var dupAt))
                    {
                        keeperAt.Value = dupAt.Value;
                    }
                }
                kept.Add(keeper);
            }

            if (removed == 0)
                return 0;
            mergedAll[table.Name] = kept
                .OrderBy(r => r.KeyText, StringComparer.Ordinal).ToList();
            warnings.Add(
                $"أُزيل {removed} إشعار مكرر عند الدمج (نفس الإشعار وُلّد على الجهازين) " +
                "وأُبقيت نسخة واحدة بحالة قراءتها.");
            return removed;
        }
    }
}
