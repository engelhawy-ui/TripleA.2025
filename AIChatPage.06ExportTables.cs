// باني تصدير المحادثة: التقاط الجداول وتصنيف خلاياها وبناء قسمها.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using SimpleAccountingAppNew.Views;
using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{

    /// <summary>صيغ تصدير المحادثة: HTML/PDF عبر النواة، وTXT نصي بامتداده الصحيح.</summary>
    internal enum ChatExportKind
    {
        Html,
        Pdf,
        Txt
    }

    /// <summary>
    /// تحويل محادثة المساعد وجداول نتائجها إلى مستندات نواة التصدير
    /// الموحدة. جداول المساعد تصل نصوصًا منسقة («NULL» حرفية، مبالغ
    /// بفواصل آلاف ولاحقة «ج.م»، تواريخ نصية) لأن GeminiAIService يبني
    /// DataTable بلا أنواع؛ هنا تُستعاد الأنواع الحقيقية (رقم/مبلغ/تاريخ)
    /// قبل الحفظ والتصدير، وNULL تصبح خلية فارغة لا نصًا حرفيًا.
    /// </summary>
    static partial class AIChatExportBuilder
    {
        /// <summary>يطابق حد MaxRows في GeminiAIService (اقتطاع النتائج عنده).</summary>
        internal const int ResultRowCap = 100;

        private const string TruncationMarker = "تم اقتطاع باقي النتائج";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ================== الالتقاط مكتوب النوع ==================

        /// <summary>يضمن وجود النسخة القابلة للحفظ لجدول الرسالة إن وُجد.</summary>
        internal static void EnsureTableData(ChatEntry entry)
        {
            if (entry.TableData == null && entry.Table != null)
                entry.TableData = CaptureTable(entry.Table, entry.Text);
            if (entry.Table == null && entry.TableData != null)
                entry.Table = RestoreTable(entry.TableData);
        }

        /// <summary>
        /// يلتقط DataTable نتيجة كبيانات مكتوبة النوع قابلة للحفظ والتصدير.
        /// totalRows إن عُرف من مصدر النتيجة؛ وبدونه يُستدل على الاقتطاع
        /// المؤكد من علامته في نص الإجابة، وعلى المحتمل من بلوغ حد العرض.
        /// </summary>
        internal static ChatTableData? CaptureTable(DataTable? table, string? answerText = null,
            int? totalRows = null)
        {
            if (table == null || table.Columns.Count == 0)
                return null;

            var parsed = new List<List<ParsedCell>>();
            foreach (DataRow row in table.Rows)
            {
                var cells = new List<ParsedCell>();
                for (var c = 0; c < table.Columns.Count; c++)
                    cells.Add(Classify(row[c]));
                parsed.Add(cells);
            }

            var columnKinds = new ReportValueKind[table.Columns.Count];
            for (var c = 0; c < table.Columns.Count; c++)
                columnKinds[c] = ResolveColumnKind(parsed.Select(r => r[c].Kind));

            var data = new ChatTableData
            {
                Columns = table.Columns.Cast<DataColumn>().Select(col => col.ColumnName).ToList(),
                TotalRows = totalRows,
                Truncated = (totalRows.HasValue && totalRows.Value > table.Rows.Count)
                    || (answerText != null && answerText.Contains(TruncationMarker))
            };

            foreach (var row in parsed)
            {
                var cells = new List<ChatTableCell>();
                for (var c = 0; c < row.Count; c++)
                    cells.Add(ToStoredCell(row[c], columnKinds[c]));
                data.Rows.Add(cells);
            }
            return data;
        }

        private readonly struct ParsedCell
        {
            public ReportValueKind Kind { get; init; }
            public string Display { get; init; }
            public decimal? Number { get; init; }
            public DateTime? Date { get; init; }
        }

        private static ParsedCell TextCell(string display)
            => new() { Kind = ReportValueKind.Text, Display = display };

        private static ParsedCell Classify(object? raw)
        {
            switch (raw)
            {
                case null:
                case DBNull:
                    return new ParsedCell { Kind = ReportValueKind.Empty, Display = string.Empty };
                case DateTime dt:
                    return new ParsedCell
                    {
                        Kind = ReportValueKind.Date,
                        Date = dt,
                        Display = dt.ToString("yyyy-MM-dd", Inv)
                    };
                case DateTimeOffset dto:
                    return Classify(dto.LocalDateTime);
                case bool b:
                    return TextCell(b ? "نعم" : "لا");
                case byte[] bytes:
                    return TextCell($"[بيانات ثنائية {bytes.Length} بايت]");
                case decimal or double or float or int or long or short or byte
                    or uint or ulong or ushort or sbyte:
                    if (raw is double d && (double.IsNaN(d) || double.IsInfinity(d)))
                        return TextCell(d.ToString(Inv));
                    if (raw is float f && (float.IsNaN(f) || float.IsInfinity(f)))
                        return TextCell(f.ToString(Inv));
                    if (raw is double big && Math.Abs(big) > 7.9e28)
                        return TextCell(big.ToString(Inv));
                    var number = Convert.ToDecimal(raw, Inv);
                    return new ParsedCell
                    {
                        Kind = ReportValueKind.Number,
                        Number = number,
                        Display = number.ToString(Inv)
                    };
                case string s:
                    return ClassifyString(s);
                default:
                    return TextCell(Convert.ToString(raw, Inv) ?? string.Empty);
            }
        }

        private static ParsedCell ClassifyString(string raw)
        {
            var s = raw.Trim();
            // المساعد يكتب NULL حرفيًا مكان القيمة الفارغة — لا تخرج نصًا في أي ملف.
            if (s.Length == 0 || s == "NULL")
                return new ParsedCell { Kind = ReportValueKind.Empty, Display = string.Empty };

            // مبلغ منسق من المساعد: «1,234.50 ج.م». لاحقة مكررة
            // («ج.م ج.م» من إجابات محفوظة قديمة) تُنزع كلها قبل
            // التحليل فلا تبقى نصًا مكرر العملة في العرض/التصدير.
            if (s.EndsWith("ج.م", StringComparison.Ordinal))
            {
                var numericPart = s;
                while (numericPart.EndsWith("ج.م", StringComparison.Ordinal))
                    numericPart = numericPart
                        .Substring(0, numericPart.Length - "ج.م".Length).Trim();
                if (TryParseNumber(numericPart, out var money))
                    return new ParsedCell
                    {
                        Kind = ReportValueKind.Money,
                        Number = money,
                        Display = numericPart + " ج.م"
                    };
                return TextCell(raw);
            }

            if ((s.EndsWith("%", StringComparison.Ordinal) || s.EndsWith("٪", StringComparison.Ordinal))
                && TryParseNumber(s[..^1].Trim(), out var percent))
                return new ParsedCell
                {
                    Kind = ReportValueKind.Percent,
                    Number = percent / 100m,
                    Display = s
                };

            if (TryParseDate(s, out var date))
                return new ParsedCell
                {
                    Kind = ReportValueKind.Date,
                    Date = date,
                    Display = s
                };

            if (TryParseNumber(s, out var number))
                return new ParsedCell
                {
                    Kind = ReportValueKind.Number,
                    Number = number,
                    Display = s
                };

            return TextCell(raw);
        }

        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd", "yyyy/MM/dd",
            "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm",
            "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fff",
            // صيغ إدخال المساعد لا صيغ عرض: dd/MM/yyyy تبقى مقبولة
            // رغم أن العرض الموحد yyyy-MM-dd (حذفها في مسح v02.16.02
            // الآلي كان يحوّل تاريخ المساعد بهذه الصيغة إلى نص).
            "dd/MM/yyyy", "dd-MM-yyyy", "dd/MM/yyyy HH:mm:ss"
        };

        private static bool TryParseDate(string s, out DateTime date)
        {
            date = default;
            var normalized = NormalizeDigits(s);
            // تاريخ كامل بسنة رباعية فقط — لا نحوّل أكوادًا أو سنوات مفردة.
            if (normalized.Length < 8 || !normalized.Any(c => c == '-' || c == '/'))
                return false;
            return DateTime.TryParseExact(normalized, DateFormats, Inv,
                DateTimeStyles.None, out date);
        }

        private static bool TryParseNumber(string s, out decimal value)
        {
            value = 0m;
            var t = NormalizeDigits(s).Trim();
            if (t.Length == 0 || t.Any(char.IsLetter))
                return false; // لا ترميز علمي ولا وحدات نصية
            var unsigned = t.TrimStart('+', '-');
            var integerPart = unsigned.Split('.')[0].Replace(",", string.Empty);
            // صفر بادئ = كود/هاتف (0100...) لا رقم؛ وأكثر من 15 رقمًا يفقد
            // دقته في خلية Excel الرقمية فيبقى نصًا كما هو.
            if (integerPart.Length > 1 && integerPart.StartsWith("0", StringComparison.Ordinal))
                return false;
            if (t.Count(char.IsDigit) > 15)
                return false;
            return decimal.TryParse(t,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint
                | NumberStyles.AllowThousands, Inv, out value);
        }

        /// <summary>أرقام عربية مشرقية وفواصلها إلى صيغة قابلة للتحليل.</summary>
        private static string NormalizeDigits(string s)
        {
            var chars = s.Select(c => c switch
            {
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                '٫' => '.',
                '٬' => ',',
                _ => c
            }).ToArray();
            return new string(chars);
        }

        private static ReportValueKind ResolveColumnKind(IEnumerable<ReportValueKind> kinds)
        {
            var present = kinds.Where(k => k != ReportValueKind.Empty).Distinct().ToList();
            if (present.Count == 0)
                return ReportValueKind.Text;
            if (present.All(k => k is ReportValueKind.Number or ReportValueKind.Money))
                return present.Contains(ReportValueKind.Money)
                    ? ReportValueKind.Money
                    : ReportValueKind.Number;
            return present.Count == 1 ? present[0] : ReportValueKind.Text;
        }

        private static ChatTableCell ToStoredCell(ParsedCell cell, ReportValueKind columnKind)
        {
            if (cell.Kind == ReportValueKind.Empty)
                return new ChatTableCell { Kind = nameof(ReportValueKind.Empty) };
            return columnKind switch
            {
                ReportValueKind.Text => new ChatTableCell
                {
                    Kind = nameof(ReportValueKind.Text),
                    Text = cell.Display
                },
                ReportValueKind.Date => new ChatTableCell
                {
                    Kind = nameof(ReportValueKind.Date),
                    Date = cell.Date
                },
                _ => new ChatTableCell
                {
                    Kind = columnKind.ToString(),
                    Number = cell.Number
                }
            };
        }

        // ================== الاسترجاع للعرض ==================

        /// <summary>يعيد بناء DataTable العرض من النسخة المحفوظة (NULL تصبح فارغة).</summary>
        internal static DataTable? RestoreTable(ChatTableData? data)
        {
            if (data == null || data.Columns.Count == 0)
                return null;
            var table = new DataTable();
            foreach (var column in data.Columns)
                table.Columns.Add(column);
            foreach (var row in data.Rows)
            {
                var restored = table.NewRow();
                for (var c = 0; c < data.Columns.Count; c++)
                {
                    var cell = c < row.Count ? row[c] : null;
                    restored[c] = cell == null || cell.Kind == nameof(ReportValueKind.Empty)
                        ? DBNull.Value
                        : DisplayCell(cell);
                }
                table.Rows.Add(restored);
            }
            return table;
        }

        internal static string DisplayCell(ChatTableCell cell) => cell.Kind switch
        {
            nameof(ReportValueKind.Empty) => string.Empty,
            nameof(ReportValueKind.Text) => cell.Text ?? string.Empty,
            nameof(ReportValueKind.Money) => $"{(cell.Number ?? 0m).ToString("#,##0.00", Inv)} ج.م",
            nameof(ReportValueKind.Percent) => $"{((cell.Number ?? 0m) * 100m).ToString("0.##", Inv)}%",
            nameof(ReportValueKind.Date) => cell.Date.HasValue
                ? cell.Date.Value.ToString(
                    cell.Date.Value.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", Inv)
                : string.Empty,
            _ => (cell.Number ?? 0m).ToString("#,##0.##", Inv)
        };

        // ================== مستندات النواة ==================

        /// <summary>تنبيه اقتطاع صريح داخل الملف، أو null إن لا اقتطاع معروفًا/محتملًا.</summary>
        internal static string? TruncationWarning(ChatTableData data)
        {
            var shown = data.Rows.Count;
            if (data.TotalRows.HasValue && data.TotalRows.Value > shown)
                return $"تنبيه اقتطاع: المعروض {shown} صف من أصل {data.TotalRows.Value} صف — باقي النتائج غير موجودة في هذا الملف.";
            if (data.Truncated)
                return $"تنبيه اقتطاع: النتيجة مقتطعة عند {shown} صف والعدد الكلي غير متاح من المساعد — باقي النتائج غير موجودة في هذا الملف.";
            if (shown >= ResultRowCap)
                return $"تنبيه: الجدول عند حد عرض المساعد الأقصى ({ResultRowCap} صف) وقد يكون مقتطعًا والعدد الكلي غير متاح — إن شككت أعد السؤال بفلتر أضيق.";
            return null;
        }

        internal static TableSection BuildTableSection(ChatTableData data, string title)
        {
            var section = new TableSection { Title = title };
            for (var c = 0; c < data.Columns.Count; c++)
            {
                var kind = ColumnKind(data, c);
                var width = Math.Clamp(
                    Math.Max(data.Columns[c].Length,
                        data.Rows.Select(r => c < r.Count ? DisplayCell(r[c]).Length : 0)
                            .DefaultIfEmpty(0).Max()) + 4,
                    12, 42);
                section.Columns.Add(new ReportColumn(
                    $"col{c}", data.Columns[c], kind, width,
                    kind == ReportValueKind.Text ? ReportAlignment.Right : ReportAlignment.Center));
            }

            foreach (var row in data.Rows)
            {
                var cells = new List<ReportValue>();
                for (var c = 0; c < data.Columns.Count; c++)
                    cells.Add(c < row.Count ? ToReportValue(row[c]) : ReportValue.Empty);
                section.Rows.Add(ReportRow.Data(cells.ToArray()));
            }

            var warning = TruncationWarning(data);
            section.EmptyText = warning == null
                ? "لا توجد صفوف في جدول النتائج."
                : $"لا توجد صفوف في جدول النتائج. {warning}";
            if (warning != null && data.Rows.Count > 0)
                section.Rows.Add(ReportRow.Note(warning));
            return section;
        }
    }
}
