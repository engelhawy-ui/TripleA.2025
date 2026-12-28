// إصلاح الروابط بعد إعادة الترقيم.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Globalization;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class ThreeWayMergeService
    {
        private static void FixLinksAfterRemap(
            List<UnionTable> tables,
            Dictionary<string, List<MergedRow>> mergedAll,
            Dictionary<string, Dictionary<long, long>> remaps,
            List<MergeConflictRecord> conflicts,
            List<string> warnings)
        {
            if (remaps.Values.All(r => r.Count == 0))
            {
                return;
            }

            var tableByName = tables.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
            bool IdWasRemappedSomewhere(long id) => remaps.Values.Any(r => r.ContainsKey(id));

            foreach (var table in tables)
            {
                foreach (var row in mergedAll[table.Name])
                {
                    foreach (var col in table.Cols)
                    {
                        if (table.PkColumns.Contains(col.Name, StringComparer.OrdinalIgnoreCase) || col.Generated)
                        {
                            continue;
                        }
                        var cell = row.Cells[col.Name];
                        if (cell.Source != "cloud" && !cell.BothChangedSame)
                        {
                            continue;
                        }

                        // رابط مضمّن في نص: ActionUrl إشعار بصيغة Page?id=N
                        if (string.Equals(table.Name, "Notifications", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(col.Name, "ActionUrl", StringComparison.OrdinalIgnoreCase)
                            && cell.Value is string url)
                        {
                            FixNotificationActionUrl(table, row, cell, url, remaps, conflicts, warnings);
                            continue;
                        }

                        if (!TryGetIdValue(cell.Value, out long id))
                        {
                            continue;
                        }

                        var (targetTable, knownSafe) = ResolveLinkTarget(table, col.Name, row, tableByName);

                        if (targetTable != null
                            && remaps.TryGetValue(targetTable, out var rmap)
                            && rmap.TryGetValue(id, out long newId))
                        {
                            if (cell.BothChangedSame)
                            {
                                conflicts.Add(new MergeConflictRecord
                                {
                                    TableName = table.Name,
                                    RowKey = row.KeyText,
                                    FieldName = col.Name,
                                    BaseValue = ValueToText(cell.BaseValue),
                                    LocalValue = ValueToText(cell.Value),
                                    CloudValue = ValueToText(cell.Value)
                                });
                                cell.Value = cell.BaseValue;
                                cell.Source = "base";
                                cell.BothChangedSame = false;
                            }
                            else
                            {
                                cell.Value = newId;
                            }
                            continue;
                        }

                        if (targetTable == null && !knownSafe && IdWasRemappedSomewhere(id)
                            && IsIdLikeColumn(col.Name))
                        {
                            if (cell.BothChangedSame)
                            {
                                conflicts.Add(new MergeConflictRecord
                                {
                                    TableName = table.Name,
                                    RowKey = row.KeyText,
                                    FieldName = col.Name,
                                    BaseValue = ValueToText(cell.BaseValue),
                                    LocalValue = ValueToText(cell.Value),
                                    CloudValue = ValueToText(cell.Value)
                                });
                                cell.Value = cell.BaseValue;
                                cell.Source = "base";
                                cell.BothChangedSame = false;
                                continue;
                            }
                            throw new MergeRefusedException(
                                $"تعذّر الدمج الثلاثي بأمان ولم تُستبدل أي نسخة: العمود «{col.Name}» في جدول «{table.Name}» " +
                                $"يحمل قيمة ({id}) أُعيد ترقيمها في جدول آخر أثناء الدمج، ولا يمكن تحديد الجدول الذي يشير إليه هذا العمود بيقين، " +
                                "فإبقاؤه كما هو قد يوجّهه إلى صف آخر بصمت. راجع النسختين يدوياً أو حدّث البرنامج على الجهازين ثم أعد المزامنة.");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// هدف رابط عمود: (جدول الهدف، هل الهدف معروف وآمن بلا إعادة ترقيم).
        /// الهدف null مع knownSafe=false يعني رابطاً محتملاً مجهول الهدف.
        /// </summary>
        private static (string? TargetTable, bool KnownSafe) ResolveLinkTarget(
            UnionTable table,
            string column,
            MergedRow row,
            Dictionary<string, UnionTable> tableByName)
        {
            // مفتاح خارجي معلن أحادي العمود يشير لمفتاح الجدول المرجعي
            foreach (var fk in table.Fks)
            {
                if (fk.Composite
                    || !string.Equals(fk.FromColumn, column, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!tableByName.TryGetValue(fk.RefTable, out var refTable))
                {
                    return (null, true); // هدف خارج جداول الدمج: لا إعادة ترقيم تمسه
                }
                if (fk.RefColumn == null
                    || (refTable.PkColumns.Count == 1
                        && string.Equals(fk.RefColumn, refTable.PkColumns[0], StringComparison.OrdinalIgnoreCase)))
                {
                    return (refTable.Name, false);
                }
                return (null, true); // يشير لعمود فريد غير المفتاح: قيمته لا تُعاد ترقيمها
            }

            string registryKey = table.Name + "." + column;
            if (SoftLinks.TryGetValue(registryKey, out string? softTarget))
            {
                return (softTarget, false);
            }

            if (ConditionalSoftLinks.TryGetValue(registryKey, out var conditional))
            {
                string? discriminator = row.Cells.TryGetValue(conditional.Discriminator, out var discCell)
                    ? ValueToText(discCell.Value)
                    : null;
                if (discriminator != null
                    && conditional.Targets.TryGetValue(discriminator, out string? conditionalTarget))
                {
                    return (conditionalTarget, false);
                }
                return (null, false); // مميِّز غير معروف: لا تخمين
            }

            // معرّف نطاق/مجال معروف الأمان (خطة 4): لا رابط
            // صفّي فلا إعادة ترقيم ولا رفض لقيمته الرقمية
            if (KnownSafeIdColumns.Contains(table.Name + "." + column))
            {
                return (null, true);
            }

            // اصطلاح التسمية: ClientId ← Clients، CategoryId ← Categories
            if (IsIdLikeColumn(column))
            {
                string stem = column[..^2];
                foreach (string candidate in new[]
                         {
                             stem,
                             stem + "s",
                             stem.EndsWith("y", StringComparison.OrdinalIgnoreCase)
                                 ? stem[..^1] + "ies"
                                 : stem + "es"
                         })
                {
                    if (tableByName.TryGetValue(candidate, out var conventionTarget))
                    {
                        return (conventionTarget.Name, false);
                    }
                }
            }

            return (null, false);
        }

        private static bool IsIdLikeColumn(string column) =>
            !NonLinkIdColumns.Contains(column)
            && column.Length > 2
            && (column.EndsWith("Id", StringComparison.Ordinal)
                || column.EndsWith("ID", StringComparison.Ordinal));

        private static bool TryGetIdValue(object? value, out long id)
        {
            switch (value)
            {
                case long l:
                    id = l;
                    return true;
                case string s when long.TryParse(s.Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out long parsed):
                    id = parsed;
                    return true;
                default:
                    id = 0;
                    return false;
            }
        }

        private static void FixNotificationActionUrl(
            UnionTable table,
            MergedRow row,
            Cell cell,
            string url,
            Dictionary<string, Dictionary<long, long>> remaps,
            List<MergeConflictRecord> conflicts,
            List<string> warnings)
        {
            int queryIndex = url.IndexOf('?');
            if (queryIndex < 0)
            {
                return;
            }
            string page = url[..queryIndex];
            if (!NotificationActionUrlTargets.TryGetValue(page, out string? targetTable))
            {
                return; // صفحة غير معروفة: لا تُمس ولا تُخمَّن
            }

            string[] pairs = url[(queryIndex + 1)..].Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                string[] parts = pairs[i].Split('=', 2);
                if (parts.Length != 2
                    || !parts[0].Equals("id", StringComparison.OrdinalIgnoreCase)
                    || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)
                    || !remaps.TryGetValue(targetTable, out var rmap)
                    || !rmap.TryGetValue(id, out long newId))
                {
                    continue;
                }

                if (cell.BothChangedSame)
                {
                    conflicts.Add(new MergeConflictRecord
                    {
                        TableName = table.Name,
                        RowKey = row.KeyText,
                        FieldName = "ActionUrl",
                        BaseValue = ValueToText(cell.BaseValue),
                        LocalValue = url,
                        CloudValue = url
                    });
                    cell.Value = cell.BaseValue;
                    cell.Source = "base";
                    cell.BothChangedSame = false;
                    return;
                }

                pairs[i] = parts[0] + "=" + newId.ToString(CultureInfo.InvariantCulture);
                cell.Value = page + "?" + string.Join("&", pairs);
                return;
            }
        }
    }
}
