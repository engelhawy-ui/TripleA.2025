using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// نافذة حسم تعارضات الدمج الثلاثي (إصدار 1.2).
    /// تقرأ الصفوف غير المحسومة (Resolved = 0) من جدول _MergeConflicts في القاعدة الحية،
    /// ولكل تعارض زرا «اختيار المحلي» / «اختيار السحابة» يطبّقان القيمة المختارة على
    /// الصف الهدف في القاعدة الحية فوراً ويعلّمان التعارض محسوماً.
    /// لتعارضات الصف الكامل (__ROW__): اختيار جانب «محذوف» يحذف الصف، واختيار الجانب
    /// الموجود يعيد كتابة الصف كاملاً من لقطته المحفوظة (JSON).
    /// القيم مخزنة في جدول التعارضات كنص بثقافة ثابتة (وBLOB كـ base64) — تُعاد كتابتها
    /// هنا بأنواعها الأصلية حسب نوع العمود المعلن في المخطط.
    /// </summary>
    public partial class MergeConflictsWindow : Window
    {
        private readonly string _dbPath;

        private sealed class ConflictRow
        {
            public long Id;
            public string TableName = string.Empty;
            public string RowKey = string.Empty;
            public string FieldName = string.Empty;
            public string? BaseValue;
            public string? LocalValue;
            public string? CloudValue;
            public bool IsRowConflict => FieldName == ThreeWayMergeService.RowConflictFieldName;
        }

        private sealed class TableInfo
        {
            public List<(string Name, string Type)> Cols = new List<(string Name, string Type)>();
            public string PkName = string.Empty;

            public string TypeOf(string column) =>
                Cols.FirstOrDefault(c => string.Equals(c.Name, column, StringComparison.OrdinalIgnoreCase)).Type ?? string.Empty;
        }

        public MergeConflictsWindow(string dbPath)
        {
            InitializeComponent();
            _dbPath = dbPath;
            LoadConflicts();
        }

        // ---------------------------------------------------------------
        // التحميل والعرض
        // ---------------------------------------------------------------

        private void LoadConflicts()
        {
            ConflictsPanel.Children.Clear();

            List<ConflictRow> conflicts;
            try
            {
                conflicts = ReadUnresolvedConflicts();
            }
            catch (Exception ex)
            {
                StatusText.Text = $"تعذرت قراءة التعارضات: {ex.Message}";
                return;
            }

            if (conflicts.Count == 0)
            {
                StatusText.Text = "لا توجد تعارضات بانتظار الحسم.";
                ConflictsPanel.Children.Add(new TextBlock
                {
                    Text = "كل التعارضات محسومة — لا شيء يحتاج قرارك.",
                    FontSize = 14,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x27, 0xAE, 0x60)),
                    Margin = new Thickness(4, 10, 4, 10)
                });
                return;
            }

            StatusText.Text = $"توجد {conflicts.Count} تعارضات بانتظار قرارك.";
            foreach (var conflict in conflicts)
            {
                ConflictsPanel.Children.Add(BuildConflictCard(conflict));
            }
        }

        private List<ConflictRow> ReadUnresolvedConflicts()
        {
            var rows = new List<ConflictRow>();
            if (!File.Exists(_dbPath))
            {
                return rows;
            }

            using var connection = OpenConnection(readOnly: true);
            using (var check = connection.CreateCommand())
            {
                check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
                check.Parameters.AddWithValue("@name", ThreeWayMergeService.ConflictsTableName);
                if (Convert.ToInt64(check.ExecuteScalar()) == 0)
                {
                    return rows;
                }
            }

            using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT Id, TableName, RowKey, FieldName, BaseValue, LocalValue, CloudValue " +
                $"FROM \"{ThreeWayMergeService.ConflictsTableName}\" WHERE Resolved = 0 ORDER BY Id";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                rows.Add(new ConflictRow
                {
                    Id = reader.GetInt64(0),
                    TableName = reader.GetString(1),
                    RowKey = reader.GetString(2),
                    FieldName = reader.GetString(3),
                    BaseValue = reader.IsDBNull(4) ? null : reader.GetString(4),
                    LocalValue = reader.IsDBNull(5) ? null : reader.GetString(5),
                    CloudValue = reader.IsDBNull(6) ? null : reader.GetString(6)
                });
            }
            return rows;
        }

        private Border BuildConflictCard(ConflictRow conflict)
        {
            var panel = new StackPanel();

            string header = conflict.IsRowConflict
                ? $"{conflict.TableName} — الصف {conflict.RowKey} — الصف بالكامل (حذف مقابل تعديل)"
                : $"{conflict.TableName} — الصف {conflict.RowKey} — الحقل: {conflict.FieldName}";
            panel.Children.Add(new TextBlock
            {
                Text = header,
                FontWeight = FontWeights.Bold,
                FontSize = 13.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0x2C, 0x3E, 0x50)),
                TextWrapping = TextWrapping.Wrap
            });

            if (conflict.IsRowConflict)
            {
                panel.Children.Add(ValueLine("على هذا الجهاز (المحلي): ", DescribeRowSide(conflict.LocalValue)));
                panel.Children.Add(ValueLine("على السحابة: ", DescribeRowSide(conflict.CloudValue)));
            }
            else
            {
                panel.Children.Add(ValueLine("القيمة الأصلية: ", conflict.BaseValue ?? "(فارغ)"));
                panel.Children.Add(ValueLine("على هذا الجهاز (المحلي): ", conflict.LocalValue ?? "(فارغ)"));
                panel.Children.Add(ValueLine("على السحابة: ", conflict.CloudValue ?? "(فارغ)"));
            }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var localButton = new Button { Content = "اختيار المحلي", Padding = new Thickness(16, 6, 16, 6) };
            var cloudButton = new Button { Content = "اختيار السحابة", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(10, 0, 0, 0) };
            var captured = conflict;
            localButton.Click += (_, _) => Resolve(captured, chooseLocal: true);
            cloudButton.Click += (_, _) => Resolve(captured, chooseLocal: false);
            buttons.Children.Add(localButton);
            buttons.Children.Add(cloudButton);
            panel.Children.Add(buttons);

            return new Border
            {
                Background = Brushes.White,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 0, 10),
                Child = panel
            };
        }

        private static TextBlock ValueLine(string label, string value)
        {
            var block = new TextBlock { FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            block.Inlines.Add(new System.Windows.Documents.Run(label) { FontWeight = FontWeights.SemiBold });
            block.Inlines.Add(new System.Windows.Documents.Run(value));
            return block;
        }

        private static string DescribeRowSide(string? snapshot) =>
            snapshot == ThreeWayMergeService.DeletedMarker ? "محذوف" : "موجود (معدّل — البيانات الكاملة محفوظة)";

        // ---------------------------------------------------------------
        // الحسم: تطبيق الاختيار على القاعدة الحية
        // ---------------------------------------------------------------

        private void Resolve(ConflictRow conflict, bool chooseLocal)
        {
            string? chosen = chooseLocal ? conflict.LocalValue : conflict.CloudValue;

            // تأكيد صريح قبل الكتابة على القاعدة الحية — خاصة اختيار جانب «محذوف»
            bool deletesRow = conflict.IsRowConflict && chosen == ThreeWayMergeService.DeletedMarker;
            string sideText = chooseLocal ? "المحلي (هذا الجهاز)" : "السحابة";
            string confirmText = deletesRow
                ? $"اختيار الجانب {sideText} سيحذف الصف {conflict.RowKey} من جدول {conflict.TableName} نهائياً.\n\nهل أنت متأكد؟"
                : $"سيتم تطبيق قيمة الجانب {sideText} على الصف {conflict.RowKey} في جدول {conflict.TableName}.\n\nهل تريد المتابعة؟";
            if (MessageBox.Show(confirmText, "تأكيد حسم التعارض",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                using var connection = OpenConnection(readOnly: false);
                using var transaction = connection.BeginTransaction();

                var info = GetTableInfo(connection, transaction, conflict.TableName);
                long rowKey = long.Parse(conflict.RowKey, CultureInfo.InvariantCulture);

                if (conflict.IsRowConflict)
                {
                    ApplyRowResolution(connection, transaction, conflict, info, rowKey, chosen);
                }
                else
                {
                    ApplyFieldResolution(connection, transaction, conflict, info, rowKey, chosen);
                }

                using (var mark = connection.CreateCommand())
                {
                    mark.Transaction = transaction;
                    mark.CommandText = $"UPDATE \"{ThreeWayMergeService.ConflictsTableName}\" SET Resolved = 1 WHERE Id = @id";
                    mark.Parameters.AddWithValue("@id", conflict.Id);
                    mark.ExecuteNonQuery();
                }

                transaction.Commit();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذّر تطبيق الاختيار:\n{ex.Message}", "تعارضات الدمج",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            LoadConflicts();
        }

        private void ApplyFieldResolution(SqliteConnection connection, SqliteTransaction transaction,
            ConflictRow conflict, TableInfo info, long rowKey, string? chosenText)
        {
            object value = TextToTypedValue(chosenText, info.TypeOf(conflict.FieldName));
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"UPDATE {Quote(conflict.TableName)} SET {Quote(conflict.FieldName)} = @value WHERE {Quote(info.PkName)} = @key";
            command.Parameters.Add(new SqliteParameter("@value", value));
            command.Parameters.AddWithValue("@key", rowKey);
            if (command.ExecuteNonQuery() == 0)
                throw new InvalidOperationException("الصف الهدف لم يعد موجوداً — لم يُطبَّق أي تغيير وبقي التعارض بانتظار الحسم.");
        }

        private void ApplyRowResolution(SqliteConnection connection, SqliteTransaction transaction,
            ConflictRow conflict, TableInfo info, long rowKey, string? chosenSnapshot)
        {
            if (chosenSnapshot == ThreeWayMergeService.DeletedMarker)
            {
                using var delete = connection.CreateCommand();
                delete.Transaction = transaction;
                delete.CommandText = $"DELETE FROM {Quote(conflict.TableName)} WHERE {Quote(info.PkName)} = @key";
                delete.Parameters.AddWithValue("@key", rowKey);
                delete.ExecuteNonQuery();
                return;
            }

            if (string.IsNullOrEmpty(chosenSnapshot))
            {
                throw new InvalidOperationException("لقطة الصف المختار فارغة.");
            }

            // إعادة كتابة الصف كاملاً من اللقطة (JSON) — تحديثاً، أو إدراجاً إن غاب الصف
            var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            using (var doc = JsonDocument.Parse(chosenSnapshot))
            {
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    values[property.Name] = JsonToTypedValue(property.Value, info.TypeOf(property.Name));
                }
            }

            var cols = info.Cols.Select(c => c.Name).Where(values.ContainsKey).ToList();
            using (var update = connection.CreateCommand())
            {
                update.Transaction = transaction;
                update.CommandText =
                    $"UPDATE {Quote(conflict.TableName)} SET {string.Join(", ", cols.Select(c => $"{Quote(c)} = @{Param(c)}"))} " +
                    $"WHERE {Quote(info.PkName)} = @key";
                foreach (string c in cols)
                {
                    update.Parameters.Add(new SqliteParameter("@" + Param(c), values[c]));
                }
                update.Parameters.AddWithValue("@key", rowKey);
                int affected = update.ExecuteNonQuery();
                if (affected > 0)
                {
                    return;
                }
            }

            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText =
                $"INSERT INTO {Quote(conflict.TableName)} ({string.Join(", ", cols.Select(Quote))}) " +
                $"VALUES ({string.Join(", ", cols.Select(c => "@" + Param(c)))})";
            foreach (string c in cols)
            {
                insert.Parameters.Add(new SqliteParameter("@" + Param(c), values[c]));
            }
            insert.ExecuteNonQuery();
        }

        // ---------------------------------------------------------------
        // تحويل القيم بين النص المخزن وأنواع SQLite
        // ---------------------------------------------------------------

        /// <summary>نص التعارضات (ثقافة ثابتة / base64 للـ BLOB) ← قيمة بأنواع SQLite حسب نوع العمود.</summary>
        private static object TextToTypedValue(string? text, string columnType)
        {
            if (text == null)
            {
                return DBNull.Value;
            }
            string type = columnType.ToUpperInvariant();
            try
            {
                if (type.Contains("BLOB"))
                {
                    return Convert.FromBase64String(text);
                }
                if (type.Contains("INT"))
                {
                    return long.Parse(text, CultureInfo.InvariantCulture);
                }
                if (type.Contains("REAL") || type.Contains("FLOA") || type.Contains("DOUB"))
                {
                    return double.Parse(text, CultureInfo.InvariantCulture);
                }
            }
            catch (FormatException)
            {
                // قيمة لا تطابق نوع العمود المعلن — نكتبها نصاً كما هي بدل إفشال الحسم
            }
            return text;
        }

        private static object JsonToTypedValue(JsonElement element, string columnType)
        {
            string type = columnType.ToUpperInvariant();
            switch (element.ValueKind)
            {
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    return DBNull.Value;
                case JsonValueKind.Number:
                    if (type.Contains("INT") && element.TryGetInt64(out long l))
                    {
                        return l;
                    }
                    return element.GetDouble();
                case JsonValueKind.String:
                    string s = element.GetString() ?? string.Empty;
                    return type.Contains("BLOB") ? Convert.FromBase64String(s) : s;
                case JsonValueKind.True:
                    return 1L;
                case JsonValueKind.False:
                    return 0L;
                default:
                    return element.GetRawText();
            }
        }

        private static TableInfo GetTableInfo(SqliteConnection connection, SqliteTransaction transaction, string table)
        {
            var info = new TableInfo();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"PRAGMA table_info({Quote(table)})";
            using var reader = command.ExecuteReader();
            string? pkName = null;
            int pkCount = 0;
            while (reader.Read())
            {
                string name = reader.GetString(1);
                string type = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                info.Cols.Add((name, type));
                if (reader.GetInt64(5) > 0)
                {
                    pkName = name;
                    pkCount++;
                }
            }
            if (pkCount != 1 || pkName == null)
            {
                throw new InvalidOperationException($"الجدول {table} ليس له مفتاح أساسي أحادي — لا يمكن حسم تعارضه من هنا.");
            }
            info.PkName = pkName;
            return info;
        }

        // ---------------------------------------------------------------
        // أدوات
        // ---------------------------------------------------------------

        private SqliteConnection OpenConnection(bool readOnly)
        {
            var connection = new SqliteConnection(
                $"Data Source={_dbPath};Pooling=False" + (readOnly ? ";Mode=ReadOnly" : string.Empty));
            connection.Open();
            return connection;
        }

        private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

        private static string Param(string column) =>
            "p_" + new string(column.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());

        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    }
}
