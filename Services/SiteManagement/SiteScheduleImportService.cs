using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>حقول الجدول الزمني القابلة للمطابقة مع أعمدة الملف.</summary>
    public enum ScheduleField
    {
        StageName,
        StageCode,
        PlannedStart,
        PlannedEnd,
        DurationDays,
        Weight,
        Predecessor,
        Progress,
        ActualStart,
        ActualEnd
    }

    public enum ScheduleSourceKind { Excel, Csv, MsProjectXml }

    /// <summary>جدول خام كما قُرئ من الملف: عناوين + صفوف نصية.</summary>
    public sealed class ScheduleRawTable
    {
        public ScheduleSourceKind Kind { get; set; }
        public string FileName { get; set; } = string.Empty;
        public List<string> Headers { get; set; } = new();
        public List<List<string?>> Rows { get; set; } = new();
        /// <summary>لـMS Project فقط: أرقام الصفوف (1-based داخل Rows) التي هي مهام ملخص.</summary>
        public HashSet<int> SummaryRowIndexes { get; set; } = new();
    }

    /// <summary>صف مرحلة بعد تطبيق مطابقة الأعمدة والتحقق.</summary>
    public sealed class ScheduleImportRow
    {
        public int RowNumber { get; set; } // رقم الصف في الملف (العنوان = 1)
        public string StageName { get; set; } = string.Empty;
        public string? StageCode { get; set; }
        public DateTime? PlannedStart { get; set; }
        public DateTime? PlannedEnd { get; set; }
        public int? DurationDays { get; set; }
        public decimal? Weight { get; set; }
        public string? Predecessor { get; set; }
        public decimal? Progress { get; set; }
        public DateTime? ActualStart { get; set; }
        public DateTime? ActualEnd { get; set; }
        public bool IsSummary { get; set; }
        /// <summary>اختيار صريح من المستخدم في المعاينة: إلغاؤه يستبعد الصف.</summary>
        public bool Include { get; set; } = true;
        public List<string> Errors { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        /// <summary>وصف الإجراء المتوقع للمعاينة: جديد/تحديث/ملخص/خطأ/مستبعد.</summary>
        public string PreviewAction { get; set; } = string.Empty;
        public bool HasErrors => Errors.Count > 0;
        public string ErrorsText => string.Join("؛ ", Errors.Concat(Warnings.Select(w => "تنبيه: " + w)));
    }

    public sealed class ScheduleImportOptions
    {
        /// <summary>تضمين مهام الملخص من MS Project كمراحل (الافتراضي: تجاهلها).</summary>
        public bool IncludeSummaryTasks { get; set; }
        /// <summary>تطبيق نسبة الإنجاز (وما يترتب عليها من حالة) — بلا هذا الخيار لا تُمس النسبة/الحالة.</summary>
        public bool ApplyProgressAndStatus { get; set; }
        /// <summary>تطبيق التواريخ الفعلية إن وُجدت — بلا هذا الخيار لا تُمس.</summary>
        public bool ApplyActualDates { get; set; }
    }

    public sealed class ScheduleImportResult
    {
        public int Added { get; set; }
        public int Updated { get; set; }
        public int Skipped { get; set; }
        public List<string> SkippedDetails { get; set; } = new();
        public string SummaryText =>
            $"أُضيف {Added} مرحلة، وحُدّث {Updated} مرحلة، وتُرك {Skipped} صفًا." +
            (SkippedDetails.Count > 0 ? "\n" + string.Join("\n", SkippedDetails) : string.Empty);
    }

    /// <summary>
    /// استيراد الجدول الزمني للمشروع (v02.15.02): Excel ‏(.xlsx) وCSV
    /// وMS Project XML. قراءة ومطابقة أعمدة مقترحة تلقائيًا من العناوين
    /// العربية/الإنجليزية قابلة للتعديل في المعاينة، تحقق عربي لكل صف،
    /// ثم تطبيق في معاملة واحدة: إضافة الجديد وتحديث المطابق بالكود
    /// ثم الاسم بلا تكرار. لا يُمس الفعلي/النسبة/الحالة إلا بخيار صريح.
    /// المراحل المستوردة هي نفس SiteProjectStage التي يقرأها تقرير
    /// العميل والشريط الزمني، فتظهر فيهما دون أي مسار موازٍ.
    /// </summary>
    public sealed class SiteScheduleImportService
    {
        private readonly AppDbContext _context;

        public SiteScheduleImportService(AppDbContext context) => _context = context;

        public static string FieldDisplayName(ScheduleField field) => field switch
        {
            ScheduleField.StageName => "المرحلة",
            ScheduleField.StageCode => "الكود (اختياري)",
            ScheduleField.PlannedStart => "البدء المخطط",
            ScheduleField.PlannedEnd => "الانتهاء المخطط",
            ScheduleField.DurationDays => "المدة (أيام)",
            ScheduleField.Weight => "الوزن ٪",
            ScheduleField.Predecessor => "المرحلة السابقة",
            ScheduleField.Progress => "نسبة الإنجاز ٪",
            ScheduleField.ActualStart => "البدء الفعلي",
            ScheduleField.ActualEnd => "الانتهاء الفعلي",
            _ => field.ToString()
        };

        // ---------- القراءة ----------

        public ScheduleRawTable ReadFile(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext switch
            {
                ".xlsx" => ReadExcel(path),
                ".csv" or ".txt" => ReadCsv(path),
                ".xml" => ReadMsProjectXml(path),
                _ => throw new InvalidOperationException(
                    "نوع الملف غير مدعوم — اختر ملف Excel ‏(.xlsx) أو CSV أو MS Project XML ‏(.xml).")
            };
        }

        private static ScheduleRawTable ReadExcel(string path)
        {
            try
            {
                return ReadExcelWorkbook(path);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or FormatException)
            {
                // بعض مولّدات xlsx (openpyxl مثلًا) تكتب تاريخ خصائص
                // المستند بصيغة يرفضها ClosedXML رغم سلامة البيانات —
                // نعيد المحاولة بنسخة مؤقتة بتصحيح تاريخ docProps/core.xml.
                var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
                try
                {
                    using (var source = ZipFile.OpenRead(path))
                    using (var dest = ZipFile.Open(temp, ZipArchiveMode.Create))
                    {
                        foreach (var entry in source.Entries)
                        {
                            var copy = dest.CreateEntry(entry.FullName);
                            using var input = entry.Open();
                            using var output = copy.Open();
                            if (entry.FullName.Equals("docProps/core.xml",
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                using var reader = new StreamReader(input);
                                var xml = Regex.Replace(reader.ReadToEnd(),
                                    @"(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})[+-]\d{2}:\d{2}Z", "$1Z");
                                using var writer = new StreamWriter(output);
                                writer.Write(xml);
                            }
                            else input.CopyTo(output);
                        }
                    }
                    return ReadExcelWorkbook(temp, Path.GetFileName(path));
                }
                finally
                {
                    try { File.Delete(temp); } catch { /* ملف مؤقت */ }
                }
            }
        }

        private static ScheduleRawTable ReadExcelWorkbook(string path, string? displayName = null)
        {
            using var workbook = new XLWorkbook(path);
            var sheet = workbook.Worksheets.FirstOrDefault(ws => ws.RowsUsed().Any())
                ?? throw new InvalidOperationException("ملف Excel فارغ — لا توجد ورقة بها بيانات.");
            var used = sheet.RowsUsed().ToList();
            var headerRow = used[0];
            int lastCol = headerRow.LastCellUsed()?.Address.ColumnNumber ?? 0;
            if (lastCol == 0)
                throw new InvalidOperationException("لم يُعثر على صف عناوين في ملف Excel.");

            var table = new ScheduleRawTable
            {
                Kind = ScheduleSourceKind.Excel,
                FileName = displayName ?? Path.GetFileName(path),
                Headers = Enumerable.Range(1, lastCol)
                    .Select(c => headerRow.Cell(c).GetString().Trim()).ToList()
            };
            foreach (var row in used.Skip(1))
            {
                var cells = Enumerable.Range(1, lastCol)
                    .Select(c => CellText(row.Cell(c))).ToList();
                if (cells.All(string.IsNullOrWhiteSpace)) continue;
                table.Rows.Add(cells);
            }
            return table;
        }

        private static string? CellText(IXLCell cell)
        {
            if (cell.IsEmpty()) return null;
            return cell.DataType switch
            {
                XLDataType.DateTime => cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                XLDataType.Number => cell.GetDouble().ToString("0.####", CultureInfo.InvariantCulture),
                XLDataType.Boolean => cell.GetBoolean() ? "نعم" : "لا",
                _ => cell.GetString().Trim()
            };
        }

        private static ScheduleRawTable ReadCsv(string path)
        {
            var text = ReadTextWithFallback(path);
            var lines = SplitCsvRecords(text);
            if (lines.Count == 0)
                throw new InvalidOperationException("ملف CSV فارغ.");
            char delimiter = DetectDelimiter(lines[0]);
            var parsed = lines.Select(l => ParseCsvLine(l, delimiter)).ToList();
            var table = new ScheduleRawTable
            {
                Kind = ScheduleSourceKind.Csv,
                FileName = Path.GetFileName(path),
                Headers = parsed[0].Select(h => (h ?? string.Empty).Trim()).ToList()
            };
            foreach (var row in parsed.Skip(1))
            {
                if (row.All(string.IsNullOrWhiteSpace)) continue;
                while (row.Count < table.Headers.Count) row.Add(null);
                table.Rows.Add(row.Take(table.Headers.Count).ToList());
            }
            return table;
        }

        private static string ReadTextWithFallback(string path)
        {
            var bytes = File.ReadAllBytes(path);
            try
            {
                return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                    .GetString(bytes).TrimStart('﻿');
            }
            catch (DecoderFallbackException)
            {
                // ملفات Excel العربية القديمة قد تكون Windows-1256؛
                // بدون حزمة ترميز إضافية نقرأها Latin-1 حتى لا يفشل
                // الفتح، وستظهر العناوين مشوّهة في المعاينة فيصحح
                // المستخدم المطابقة يدويًا أو يعيد الحفظ UTF-8.
                return Encoding.Latin1.GetString(bytes);
            }
        }

        private static char DetectDelimiter(string headerLine)
        {
            var candidates = new[] { ',', ';', '\t' };
            return candidates.OrderByDescending(c => headerLine.Count(ch => ch == c)).First();
        }

        private static List<string> SplitCsvRecords(string text)
        {
            var records = new List<string>();
            var current = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '"') inQuotes = !inQuotes;
                if ((ch == '\n' || ch == '\r') && !inQuotes)
                {
                    if (current.Length > 0) { records.Add(current.ToString()); current.Clear(); }
                    if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    continue;
                }
                current.Append(ch);
            }
            if (current.Length > 0) records.Add(current.ToString());
            return records;
        }

        private static List<string?> ParseCsvLine(string line, char delimiter)
        {
            var cells = new List<string?>();
            var current = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else current.Append(ch);
                }
                else if (ch == '"') inQuotes = true;
                else if (ch == delimiter) { cells.Add(current.ToString().Trim()); current.Clear(); }
                else current.Append(ch);
            }
            cells.Add(current.ToString().Trim());
            return cells;
        }

        // ---------- MS Project XML ----------

        private static ScheduleRawTable ReadMsProjectXml(string path)
        {
            XDocument doc;
            try { doc = XDocument.Load(path); }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"تعذّرت قراءة ملف XML: {ex.Message}", ex);
            }
            var tasks = doc.Descendants()
                .Where(e => e.Name.LocalName == "Task")
                .ToList();
            if (tasks.Count == 0)
                throw new InvalidOperationException(
                    "لا توجد مهام (Task) في ملف XML — تأكد أنه ملف MS Project XML مُصدَّر من Microsoft Project.");

            string? Child(XElement task, string name) =>
                task.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value?.Trim();

            // الكود المعروض هو ID المهمة؛ السابقون في الملف يشيرون بـUID
            // فنترجمهم إلى أكواد ID حتى تبقى العلاقة مقروءة وقابلة للمطابقة.
            var codeByUid = new Dictionary<string, string>();
            foreach (var task in tasks)
            {
                var uid = Child(task, "UID");
                var id = Child(task, "ID");
                if (!string.IsNullOrWhiteSpace(uid) && !string.IsNullOrWhiteSpace(id))
                    codeByUid[uid] = id;
            }

            var table = new ScheduleRawTable
            {
                Kind = ScheduleSourceKind.MsProjectXml,
                FileName = Path.GetFileName(path),
                Headers = new List<string>
                {
                    "المرحلة", "الكود", "البدء المخطط", "الانتهاء المخطط",
                    "المدة (أيام)", "نسبة الإنجاز", "المرحلة السابقة",
                    "البدء الفعلي", "الانتهاء الفعلي"
                }
            };

            foreach (var task in tasks)
            {
                var uid = Child(task, "UID");
                var name = Child(task, "Name");
                // UID=0 هو ملخص المشروع الجذري، ومهام بلا اسم فواصل — تُتجاهل
                if (uid == "0" || string.IsNullOrWhiteSpace(name)) continue;

                var predecessors = task.Elements()
                    .Where(e => e.Name.LocalName == "PredecessorLink")
                    .Select(link => link.Elements()
                        .FirstOrDefault(e => e.Name.LocalName == "PredecessorUID")?.Value?.Trim())
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Select(p => codeByUid.TryGetValue(p!, out var code) ? code : p!)
                    .ToList();

                bool isSummary = Child(task, "Summary") is "1" or "true" or "True";
                if (isSummary) table.SummaryRowIndexes.Add(table.Rows.Count);

                table.Rows.Add(new List<string?>
                {
                    name,
                    Child(task, "ID"),
                    XmlDate(Child(task, "Start")),
                    XmlDate(Child(task, "Finish")),
                    ParseMsProjectDurationDays(Child(task, "Duration"))?.ToString(CultureInfo.InvariantCulture),
                    Child(task, "PercentComplete"),
                    predecessors.Count > 0 ? string.Join(", ", predecessors) : null,
                    XmlDate(Child(task, "ActualStart")),
                    XmlDate(Child(task, "ActualFinish"))
                });
            }
            if (table.Rows.Count == 0)
                throw new InvalidOperationException("ملف MS Project XML لا يحتوي مهامًا قابلة للاستيراد.");
            return table;
        }

        private static string? XmlDate(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return DateTime.TryParse(value, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var dt)
                ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : value;
        }

        /// <summary>مدة MS Project بصيغة ISO 8601 ‏(PT40H = 5 أيام عمل بساعات 8).</summary>
        public static int? ParseMsProjectDurationDays(string? duration)
        {
            if (string.IsNullOrWhiteSpace(duration)) return null;
            var m = Regex.Match(duration.Trim(),
                @"^P(?:(\d+(?:\.\d+)?)W)?(?:(\d+(?:\.\d+)?)D)?(?:T(?:(\d+(?:\.\d+)?)H)?(?:(\d+(?:\.\d+)?)M)?(?:(\d+(?:\.\d+)?)S)?)?$",
                RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            double Num(int i) => m.Groups[i].Success
                ? double.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
            double days = Num(1) * 7 + Num(2) + Num(3) / 8.0 + Num(4) / 480.0 + Num(5) / 28800.0;
            if (days <= 0) return 0; // معلم (milestone) بمدة صفر
            return Math.Max(1, (int)Math.Round(days));
        }

        // ---------- مطابقة الأعمدة ----------

        private static readonly Dictionary<ScheduleField, string[]> Synonyms = new()
        {
            [ScheduleField.StageName] = new[]
            {
                "المرحلة", "اسم المرحلة", "المهمة", "اسم المهمة", "البند", "النشاط",
                "stage", "stage name", "task", "task name", "name", "activity", "item"
            },
            [ScheduleField.StageCode] = new[]
            {
                "الكود", "كود المرحلة", "الرقم", "رقم المرحلة", "المعرف",
                "code", "stage code", "id", "wbs", "no", "number"
            },
            [ScheduleField.PlannedStart] = new[]
            {
                "البدء المخطط", "البداية المخططة", "تاريخ البدء", "تاريخ البداية", "البدء", "البداية", "من",
                "planned start", "start", "start date", "begin", "from"
            },
            [ScheduleField.PlannedEnd] = new[]
            {
                "الانتهاء المخطط", "النهاية المخططة", "تاريخ الانتهاء", "تاريخ النهاية", "الانتهاء", "النهاية", "إلى",
                "planned end", "planned finish", "end", "end date", "finish", "finish date", "to"
            },
            [ScheduleField.DurationDays] = new[]
            {
                "المدة", "المدة (أيام)", "المدة بالأيام", "مدة التنفيذ", "أيام",
                "duration", "duration days", "days"
            },
            [ScheduleField.Weight] = new[]
            {
                "الوزن", "الوزن ٪", "وزن المرحلة", "النسبة الوزنية",
                "weight", "weight %"
            },
            [ScheduleField.Predecessor] = new[]
            {
                "المرحلة السابقة", "السابقة", "السابقون", "الاعتماد", "تعتمد على",
                "predecessor", "predecessors", "depends on", "dependency"
            },
            [ScheduleField.Progress] = new[]
            {
                "نسبة الإنجاز", "الإنجاز", "نسبة التنفيذ", "التقدم",
                "progress", "percent complete", "% complete", "complete %"
            },
            [ScheduleField.ActualStart] = new[]
            {
                "البدء الفعلي", "البداية الفعلية", "actual start"
            },
            [ScheduleField.ActualEnd] = new[]
            {
                "الانتهاء الفعلي", "النهاية الفعلية", "actual end", "actual finish"
            }
        };

        /// <summary>تطبيع عنوان/اسم للمقارنة: همزات وتاء مربوطة وتشكيل وأرقام عربية.</summary>
        public static string Normalize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var sb = new StringBuilder();
            foreach (var ch in text.Trim().ToLowerInvariant())
            {
                char c = ch switch
                {
                    'إ' or 'أ' or 'آ' => 'ا',
                    'ة' => 'ه',
                    'ى' => 'ي',
                    'ؤ' => 'و',
                    'ئ' => 'ي',
                    'ـ' => '\0',
                    >= '٠' and <= '٩' => (char)('0' + (ch - '٠')),
                    >= '۰' and <= '۹' => (char)('0' + (ch - '۰')),
                    _ => ch
                };
                if (c == '\0') continue;
                if (c is >= 'ً' and <= 'ٟ') continue; // تشكيل
                sb.Append(c);
            }
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim(' ', ':', '：');
        }

        /// <summary>
        /// مطابقة مقترحة تلقائيًا: لكل حقل رقم العمود (0-based) أو -1.
        /// الفعلي يُفحص قبل المخطط حتى لا يلتقط «البدء الفعلي» حقل المخطط.
        /// </summary>
        public static Dictionary<ScheduleField, int> SuggestMapping(IReadOnlyList<string> headers)
        {
            var normalized = headers.Select(Normalize).ToList();
            var mapping = new Dictionary<ScheduleField, int>();
            var taken = new HashSet<int>();
            var order = new[]
            {
                ScheduleField.ActualStart, ScheduleField.ActualEnd,
                ScheduleField.StageName, ScheduleField.StageCode,
                ScheduleField.PlannedStart, ScheduleField.PlannedEnd,
                ScheduleField.DurationDays, ScheduleField.Weight,
                ScheduleField.Predecessor, ScheduleField.Progress
            };
            foreach (var field in order)
            {
                int found = -1;
                foreach (var synonym in Synonyms[field].Select(Normalize))
                {
                    for (int i = 0; i < normalized.Count; i++)
                    {
                        if (taken.Contains(i) || normalized[i].Length == 0) continue;
                        if (normalized[i] == synonym) { found = i; break; }
                    }
                    if (found >= 0) break;
                }
                if (found < 0)
                {
                    // مطابقة جزئية حذرة: العنوان يحتوي المرادف كلمة كاملة
                    foreach (var synonym in Synonyms[field].Select(Normalize).Where(s => s.Length >= 4))
                    {
                        for (int i = 0; i < normalized.Count; i++)
                        {
                            if (taken.Contains(i) || normalized[i].Length == 0) continue;
                            if (normalized[i].Contains(synonym)) { found = i; break; }
                        }
                        if (found >= 0) break;
                    }
                }
                mapping[field] = found;
                if (found >= 0) taken.Add(found);
            }
            return mapping;
        }

        // ---------- بناء الصفوف والتحقق ----------

        public List<ScheduleImportRow> BuildRows(
            ScheduleRawTable table, IReadOnlyDictionary<ScheduleField, int> mapping)
        {
            string? Cell(List<string?> row, ScheduleField field) =>
                mapping.TryGetValue(field, out var idx) && idx >= 0 && idx < row.Count
                    ? NullIfBlank(row[idx]) : null;

            var rows = new List<ScheduleImportRow>();
            for (int i = 0; i < table.Rows.Count; i++)
            {
                var raw = table.Rows[i];
                var row = new ScheduleImportRow
                {
                    RowNumber = i + 2,
                    IsSummary = table.SummaryRowIndexes.Contains(i),
                    StageName = Cell(raw, ScheduleField.StageName)?.Trim() ?? string.Empty,
                    StageCode = Cell(raw, ScheduleField.StageCode)?.Trim(),
                    Predecessor = Cell(raw, ScheduleField.Predecessor)?.Trim()
                };

                row.PlannedStart = ParseDate(Cell(raw, ScheduleField.PlannedStart),
                    "البدء المخطط", row.Errors);
                row.PlannedEnd = ParseDate(Cell(raw, ScheduleField.PlannedEnd),
                    "الانتهاء المخطط", row.Errors);
                row.ActualStart = ParseDate(Cell(raw, ScheduleField.ActualStart),
                    "البدء الفعلي", row.Errors);
                row.ActualEnd = ParseDate(Cell(raw, ScheduleField.ActualEnd),
                    "الانتهاء الفعلي", row.Errors);
                row.DurationDays = ParseDuration(Cell(raw, ScheduleField.DurationDays), row.Errors);
                row.Weight = ParsePercent(Cell(raw, ScheduleField.Weight), "الوزن", row.Errors);
                row.Progress = ParsePercent(Cell(raw, ScheduleField.Progress), "نسبة الإنجاز", row.Errors);

                // استكمال الناقص من المدة بنفس دلالة التقرير: الانتهاء = البدء + المدة
                if (row.PlannedStart.HasValue && !row.PlannedEnd.HasValue && row.DurationDays is > 0)
                    row.PlannedEnd = row.PlannedStart.Value.AddDays(row.DurationDays.Value);
                if (!row.PlannedStart.HasValue && row.PlannedEnd.HasValue && row.DurationDays is > 0)
                    row.PlannedStart = row.PlannedEnd.Value.AddDays(-row.DurationDays.Value);
                if (row.PlannedStart.HasValue && row.PlannedEnd.HasValue && !row.DurationDays.HasValue)
                    row.DurationDays = (row.PlannedEnd.Value.Date - row.PlannedStart.Value.Date).Days;

                ValidateRow(row);
                rows.Add(row);
            }

            // تكرار داخل الملف نفسه (اسم أو كود) — الثاني وما بعده خطأ
            var seenNames = new HashSet<string>();
            var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                var nameKey = Normalize(row.StageName);
                if (nameKey.Length > 0 && !seenNames.Add(nameKey))
                    row.Errors.Add($"اسم مرحلة مكرر داخل الملف: «{row.StageName}» — احذف التكرار أو استبعد هذا الصف");
                if (!string.IsNullOrWhiteSpace(row.StageCode) && !seenCodes.Add(row.StageCode.Trim()))
                    row.Errors.Add($"كود مرحلة مكرر داخل الملف: «{row.StageCode}»");
            }

            // سابق يشير لغير موجود في الملف: تنبيه لا خطأ (قد يكون مرحلة قائمة بالمشروع)
            var known = new HashSet<string>(rows.Select(r => Normalize(r.StageName)));
            foreach (var r in rows.Where(r => !string.IsNullOrWhiteSpace(r.StageCode)))
                known.Add(Normalize(r.StageCode));
            foreach (var row in rows.Where(r => !string.IsNullOrWhiteSpace(r.Predecessor)))
            {
                foreach (var token in SplitPredecessors(row.Predecessor!))
                {
                    if (!known.Contains(Normalize(token)))
                        row.Warnings.Add($"المرحلة السابقة «{token}» غير موجودة في الملف — ستُحفظ كما هي إن كانت مرحلة قائمة بالمشروع");
                }
            }
            return rows;
        }

        private static void ValidateRow(ScheduleImportRow row)
        {
            if (string.IsNullOrWhiteSpace(row.StageName))
                row.Errors.Add("اسم المرحلة ناقص");
            else if (row.StageName.Length > 200)
                row.Errors.Add("اسم المرحلة أطول من 200 حرف");
            if (row.StageCode is { Length: > 50 })
                row.Errors.Add("كود المرحلة أطول من 50 حرفًا");
            if (row.Predecessor is { Length: > 500 })
                row.Errors.Add("نص المراحل السابقة أطول من 500 حرف");

            bool hasStart = row.PlannedStart.HasValue, hasEnd = row.PlannedEnd.HasValue;
            if (!hasStart && !hasEnd && row.Errors.All(e => !e.Contains("تاريخ")))
                row.Errors.Add("تاريخا البدء والانتهاء المخططان ناقصان");
            else if (!hasStart && hasEnd)
                row.Errors.Add("تاريخ البدء المخطط ناقص (ولا مدة لاستنتاجه)");
            else if (hasStart && !hasEnd)
                row.Errors.Add("تاريخ الانتهاء المخطط ناقص (ولا مدة لاستنتاجه)");
            if (hasStart && hasEnd && row.PlannedEnd!.Value.Date < row.PlannedStart!.Value.Date)
                row.Errors.Add("تاريخ الانتهاء قبل تاريخ البدء (تواريخ معكوسة)");

            if (row.DurationDays is < 0)
                row.Errors.Add("المدة لا يمكن أن تكون سالبة");
            if (row.Weight is <= 0 or > 100)
                row.Errors.Add("الوزن يجب أن يكون أكبر من صفر ولا يتجاوز 100");
            if (row.Progress is < 0 or > 100)
                row.Errors.Add("نسبة الإنجاز يجب أن تكون بين 0 و100");
            if (row.ActualStart.HasValue && row.ActualEnd.HasValue
                && row.ActualEnd.Value.Date < row.ActualStart.Value.Date)
                row.Errors.Add("تاريخ الانتهاء الفعلي قبل البدء الفعلي (تواريخ معكوسة)");
        }

        public static IEnumerable<string> SplitPredecessors(string text) =>
            text.Split(new[] { ',', '،', ';', '؛' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim()).Where(t => t.Length > 0);

        private static string? NullIfBlank(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string LatinDigits(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (var ch in text)
                sb.Append(ch is >= '٠' and <= '٩' ? (char)('0' + ch - '٠')
                    : ch is >= '۰' and <= '۹' ? (char)('0' + ch - '۰') : ch);
            return sb.ToString();
        }

        private static DateTime? ParseDate(string? text, string fieldName, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var value = LatinDigits(text.Trim());
            string[] formats =
            {
                "yyyy-MM-dd", "yyyy/MM/dd", "dd/MM/yyyy", "d/M/yyyy",
                "dd-MM-yyyy", "d-M-yyyy", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss"
            };
            if (DateTime.TryParseExact(value, formats, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var exact))
                return exact.Date;
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                || DateTime.TryParse(value, new CultureInfo("ar-EG"), DateTimeStyles.None, out parsed))
                return parsed.Date;
            // رقم تسلسلي من Excel وصل كنص
            if (double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var serial)
                && serial is > 20000 and < 80000)
                return DateTime.FromOADate(serial).Date;
            errors.Add($"تاريخ {fieldName} غير مفهوم: «{text.Trim()}» — استخدم صيغة yyyy-MM-dd");
            return null;
        }

        private static decimal? ParseNumber(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var value = LatinDigits(text.Trim()).Replace("%", "").Replace("٪", "").Trim();
            if (value.Contains(',') && !value.Contains('.')) value = value.Replace(',', '.');
            return decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var n)
                ? n : null;
        }

        private static decimal? ParsePercent(string? text, string fieldName, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var n = ParseNumber(text);
            if (n == null)
            {
                errors.Add($"قيمة {fieldName} غير رقمية: «{text.Trim()}»");
                return null;
            }
            bool explicitPercent = text.Contains('%') || text.Contains('٪');
            // خلية Excel منسقة كنسبة تُقرأ كسرًا (0.2 تعني 20٪) — تُعرض
            // النتيجة في المعاينة قبل الحفظ فلا تمر بصمت.
            if (!explicitPercent && n is > 0 and <= 1) n *= 100m;
            return n;
        }

        private static int? ParseDuration(string? text, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var value = LatinDigits(text.Trim().ToLowerInvariant());
            var match = Regex.Match(value, @"\d+(?:\.\d+)?");
            if (!match.Success)
            {
                errors.Add($"المدة غير مفهومة: «{text.Trim()}» — اكتب عدد الأيام رقمًا");
                return null;
            }
            double amount = double.Parse(match.Value, CultureInfo.InvariantCulture);
            bool weeks = value.Contains("أسبوع") || value.Contains("اسبوع")
                         || value.Contains("week") || Regex.IsMatch(value, @"\bw\b");
            double days = weeks ? amount * 7 : amount;
            return (int)Math.Round(days);
        }

        // ---------- التصنيف للمعاينة والتطبيق ----------

        private static SiteProjectStage? FindMatch(
            ScheduleImportRow row, IReadOnlyList<SiteProjectStage> existing, out bool codeConflict)
        {
            codeConflict = false;
            if (!string.IsNullOrWhiteSpace(row.StageCode))
            {
                var byCode = existing.FirstOrDefault(s =>
                    string.Equals(s.StageCode?.Trim(), row.StageCode.Trim(),
                        StringComparison.OrdinalIgnoreCase));
                if (byCode != null) return byCode;
            }
            var nameKey = Normalize(row.StageName);
            var byName = existing.FirstOrDefault(s => Normalize(s.StageName) == nameKey);
            if (byName != null
                && !string.IsNullOrWhiteSpace(row.StageCode)
                && !string.IsNullOrWhiteSpace(byName.StageCode)
                && !string.Equals(byName.StageCode.Trim(), row.StageCode.Trim(),
                    StringComparison.OrdinalIgnoreCase))
            {
                codeConflict = true;
                return null;
            }
            return byName;
        }

        /// <summary>يملأ PreviewAction لكل صف بناءً على مراحل المشروع القائمة.</summary>
        public void Classify(IReadOnlyList<ScheduleImportRow> rows,
            IReadOnlyList<SiteProjectStage> existing, ScheduleImportOptions options)
        {
            foreach (var row in rows)
            {
                if (!row.Include) { row.PreviewAction = "مستبعد باختيارك"; continue; }
                if (row.IsSummary && !options.IncludeSummaryTasks)
                {
                    row.PreviewAction = "مهمة ملخص — ستُتجاهل";
                    continue;
                }
                if (row.HasErrors) { row.PreviewAction = "خطأ — لن يُحفظ"; continue; }
                var match = FindMatch(row, existing, out bool conflict);
                row.PreviewAction = conflict
                    ? "تعارض كود — سيُترك"
                    : match != null ? "تحديث مرحلة قائمة" : "مرحلة جديدة";
                if (row.IsSummary) row.PreviewAction += " (ملخص)";
            }
        }

        /// <summary>
        /// تطبيق الاستيراد في معاملة واحدة. الصفوف الخاطئة المشمولة
        /// تمنع الحفظ كله (لا حفظ جزئي صامت)؛ استبعادها يكون باختيار
        /// صريح في المعاينة (Include=false) فيُحسب ضمن «تُرك».
        /// </summary>
        public async Task<ScheduleImportResult> ApplyAsync(
            int projectId, IReadOnlyList<ScheduleImportRow> rows, ScheduleImportOptions options)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Edit))
                throw new PermissionDeniedException(AppPermission.Edit,
                    PermissionService.DeniedMessage(PermissionService.CurrentRole, AppPermission.Edit));

            var included = rows.Where(r => r.Include
                && !(r.IsSummary && !options.IncludeSummaryTasks)).ToList();
            var errorRows = included.Where(r => r.HasErrors).ToList();
            if (errorRows.Count > 0)
                throw new InvalidOperationException(
                    $"يوجد {errorRows.Count} صف به أخطاء مشمول في الاستيراد — صحّح الملف أو استبعد الصفوف الخاطئة صراحة من المعاينة قبل الحفظ.");

            var result = new ScheduleImportResult
            {
                Skipped = rows.Count - included.Count
            };
            foreach (var r in rows.Except(included))
                result.SkippedDetails.Add(
                    $"صف {r.RowNumber} «{r.StageName}»: {(r.IsSummary && !options.IncludeSummaryTasks ? "مهمة ملخص متجاهلة" : "مستبعد باختيارك")}");

            // معاملة واحدة على القاعدة الحقيقية (SQLite)؛ مزوّد الذاكرة
            // في الاختبارات لا يدعم المعاملات فنتجاوزها هناك فقط.
            await using var transaction = _context.Database.IsRelational()
                ? await _context.Database.BeginTransactionAsync()
                : null;
            try
            {
                var project = await _context.SiteProjects
                    .Include(p => p.Stages)
                    .FirstOrDefaultAsync(p => p.Id == projectId)
                    ?? throw new InvalidOperationException("المشروع غير موجود.");
                var existing = project.Stages.ToList();
                int nextSort = existing.Count > 0 ? existing.Max(s => s.SortOrder) + 1 : 1;
                bool anyWeight = included.Any(r => r.Weight.HasValue);
                decimal equalWeight = included.Count > 0
                    ? Math.Round(100m / included.Count, 2) : 0m;

                foreach (var row in included)
                {
                    var match = FindMatch(row, existing, out bool conflict);
                    if (conflict)
                    {
                        result.Skipped++;
                        result.SkippedDetails.Add(
                            $"صف {row.RowNumber} «{row.StageName}»: الاسم موجود بالمشروع بكود مختلف — تُرك حتى لا يُكتب فوق مرحلة أخرى");
                        continue;
                    }

                    bool isNew = match == null;
                    var stage = match ?? new SiteProjectStage
                    {
                        ProjectId = projectId,
                        SortOrder = nextSort++,
                        Status = "لم تبدأ",
                        ProgressPercentage = 0m,
                        IsInContractScope = true,
                        Weight = row.Weight ?? (anyWeight ? 0m : equalWeight)
                    };

                    stage.StageName = row.StageName.Trim();
                    if (!string.IsNullOrWhiteSpace(row.StageCode))
                        stage.StageCode = row.StageCode.Trim();
                    stage.PlannedStartDate = row.PlannedStart;
                    stage.PlannedEndDate = row.PlannedEnd;
                    stage.PlannedDurationDays = row.DurationDays;
                    if (row.Weight.HasValue) stage.Weight = row.Weight.Value;
                    if (!string.IsNullOrWhiteSpace(row.Predecessor))
                        stage.PredecessorCodes = row.Predecessor.Trim();
                    stage.LastUpdatedAt = DateTime.UtcNow;

                    if (options.ApplyProgressAndStatus && row.Progress.HasValue)
                    {
                        stage.ProgressPercentage = row.Progress.Value;
                        if (row.Progress.Value >= 100m) stage.Status = "مكتملة";
                        else if (row.Progress.Value > 0 && stage.Status == "لم تبدأ")
                            stage.Status = "قيد التنفيذ";
                    }
                    if (options.ApplyActualDates)
                    {
                        if (row.ActualStart.HasValue) stage.ActualStartDate = row.ActualStart;
                        if (row.ActualEnd.HasValue) stage.ActualEndDate = row.ActualEnd;
                    }

                    if (isNew)
                    {
                        _context.SiteProjectStages.Add(stage);
                        existing.Add(stage); // حتى لا يتكرر لو تكرر الصف
                        result.Added++;
                    }
                    else result.Updated++;
                }

                // نسبة إنجاز المشروع بنفس معادلة باقي الشاشات (موزونة)
                var allStages = existing;
                if (allStages.Count > 0)
                {
                    var totalWeight = allStages.Sum(s => s.Weight);
                    project.ProgressPercentage = totalWeight > 0
                        ? allStages.Sum(s => s.Weight * s.ProgressPercentage) / totalWeight
                        : allStages.Average(s => s.ProgressPercentage);
                }
                project.UpdatedAt = DateTime.UtcNow;

                _context.SiteAuditLogs.Add(new SiteAuditLog
                {
                    ProjectId = projectId,
                    EventType = "ScheduleImported",
                    Description = $"استيراد جدول زمني: أُضيف {result.Added}، حُدّث {result.Updated}، تُرك {result.Skipped}",
                    PerformedByUser = CurrentUser.LoggedInUser?.Username,
                    PerformedAt = DateTime.UtcNow
                });

                await _context.SaveChangesAsync();
                if (transaction != null) await transaction.CommitAsync();
                return result;
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
        }

        // ---------- قالب Excel الجاهز ----------

        public static readonly string[] TemplateHeaders =
        {
            "المرحلة", "الكود", "البدء المخطط", "الانتهاء المخطط",
            "المدة (أيام)", "الوزن ٪", "المرحلة السابقة"
        };

        /// <summary>قالب جاهز بصفَّي مثال وورقة تعليمات — يصدّره البرنامج ليملأه المستخدم.</summary>
        public void ExportTemplate(string path)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Export))
                throw new PermissionDeniedException(AppPermission.Export,
                    PermissionService.DeniedMessage(PermissionService.CurrentRole, AppPermission.Export));

            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("الجدول الزمني");
            sheet.RightToLeft = true;
            for (int c = 0; c < TemplateHeaders.Length; c++)
            {
                var cell = sheet.Cell(1, c + 1);
                cell.Value = TemplateHeaders[c];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontColor = XLColor.White;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F3864");
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }
            var examples = new[]
            {
                new object?[] { "أعمال الحفر والأساسات", "A100", new DateTime(2027, 1, 3), new DateTime(2027, 2, 2), 30, 25, null },
                new object?[] { "الهيكل الخرساني", "A200", new DateTime(2027, 2, 3), new DateTime(2027, 4, 4), 60, 45, "A100" },
                new object?[] { "التشطيبات", "A300", new DateTime(2027, 4, 5), null, 45, 30, "A200" }
            };
            for (int r = 0; r < examples.Length; r++)
            {
                for (int c = 0; c < TemplateHeaders.Length; c++)
                {
                    var value = examples[r][c];
                    if (value == null) continue;
                    var cell = sheet.Cell(r + 2, c + 1);
                    switch (value)
                    {
                        case DateTime dt:
                            cell.Value = dt;
                            cell.Style.DateFormat.Format = "yyyy-MM-dd";
                            break;
                        case int n: cell.Value = n; break;
                        default: cell.Value = value.ToString(); break;
                    }
                }
            }
            double[] widths = { 30, 12, 16, 16, 13, 10, 18 };
            for (int c = 0; c < widths.Length; c++) sheet.Column(c + 1).Width = widths[c];
            sheet.SheetView.FreezeRows(1);
            sheet.Range(1, 1, 1, TemplateHeaders.Length).SetAutoFilter();

            var notes = workbook.Worksheets.Add("تعليمات");
            notes.RightToLeft = true;
            notes.Column(1).Width = 110;
            string[] lines =
            {
                "قالب استيراد الجدول الزمني — املأ ورقة «الجدول الزمني» ثم استوردها من صفحة تفاصيل المشروع بزر «استيراد جدول زمني».",
                "• المرحلة: اسم المرحلة (مطلوب، ولا يتكرر داخل الملف).",
                "• الكود: اختياري، لكنه مفتاح المطابقة عند إعادة الاستيراد — لو غيّرت اسم مرحلة وبقي كودها، تُحدَّث ولا تتكرر.",
                "• البدء/الانتهاء المخططان: تاريخان بصيغة yyyy-MM-dd. يكفي أحدهما مع المدة ويُستنتج الآخر (الانتهاء = البدء + المدة).",
                "• المدة (أيام): عدد أيام؛ لو كتبت التاريخين فقط تُحسب المدة منهما.",
                "• الوزن ٪: وزن المرحلة في نسبة إنجاز المشروع (مثال: 25 تعني 25٪). لو تركته فارغًا في كل الصفوف تُوزع الأوزان بالتساوي على المراحل الجديدة.",
                "• المرحلة السابقة: كود أو اسم المرحلة السابقة، وأكثر من واحدة تُفصل بفاصلة.",
                "• صفوف الأمثلة الثلاثة للتوضيح — احذفها أو عدّلها قبل الاستيراد.",
                "• إعادة استيراد نفس الملف تحدّث المراحل المطابقة بالكود ثم الاسم ولا تكررها، ولا تمس التواريخ الفعلية أو نسبة الإنجاز أو الحالة إلا إن اخترت ذلك صراحة في نافذة المعاينة."
            };
            for (int i = 0; i < lines.Length; i++)
            {
                var cell = notes.Cell(i + 1, 1);
                cell.Value = lines[i];
                cell.Style.Alignment.WrapText = true;
                if (i == 0) cell.Style.Font.Bold = true;
            }
            workbook.SaveAs(path);
        }
    }
}
