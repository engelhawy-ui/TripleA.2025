// باني تصدير المحادثة: المستندات والنص وحسم مسار التصدير وكتابته.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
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
    static partial class AIChatExportBuilder
    {

        private static ReportValueKind ColumnKind(ChatTableData data, int column)
        {
            foreach (var row in data.Rows)
            {
                if (column < row.Count
                    && row[column].Kind != nameof(ReportValueKind.Empty)
                    && Enum.TryParse<ReportValueKind>(row[column].Kind, out var kind))
                    return kind;
            }
            return ReportValueKind.Text;
        }

        private static ReportValue ToReportValue(ChatTableCell cell) => cell.Kind switch
        {
            nameof(ReportValueKind.Text) => ReportValue.FromText(cell.Text),
            nameof(ReportValueKind.Number) => ReportValue.FromNumber(cell.Number ?? 0m),
            nameof(ReportValueKind.Money) => ReportValue.FromMoney(cell.Number ?? 0m),
            nameof(ReportValueKind.Percent) => ReportValue.FromPercent(cell.Number ?? 0m),
            nameof(ReportValueKind.Date) => cell.Date.HasValue
                ? ReportValue.FromDate(cell.Date.Value)
                : ReportValue.Empty,
            _ => ReportValue.Empty
        };

        /// <summary>مستند جدول نتيجة واحد (Excel/HTML/PDF/CSV من نفس الزر).</summary>
        internal static ReportDocument BuildTableDocument(ChatTableData data,
            string officeName, string? logoPath, DateTime issuedAt)
        {
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = logoPath,
                    ReportType = "نتيجة المساعد الذكي",
                    Title = "نتيجة المساعد الذكي",
                    AppliedFilters = new List<string> { $"عدد الصفوف: {data.Rows.Count}" },
                    IssuedAt = issuedAt
                }
            };
            var table = BuildTableSection(data, "النتيجة");
            table.SheetName = "النتيجة";
            document.Sections.Add(table);
            return document;
        }

        /// <summary>
        /// مستند المحادثة كاملة: كل رسالة مجموعة فيها نصها ومرفقاتها
        /// واستعلامها وجدول نتائجها كاملًا — لا يُحذف جدول ولا يُلخَّص.
        /// </summary>
        internal static ReportDocument BuildChatDocument(IReadOnlyList<ChatEntry> entries,
            string officeName, string? logoPath, DateTime issuedAt)
        {
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = logoPath,
                    ReportType = "محادثة المساعد الذكي",
                    Title = "محادثة المساعد الذكي",
                    PeriodText = entries.Count == 0
                        ? null
                        : $"{entries[0].Time:yyyy/MM/dd HH:mm} - {entries[^1].Time:yyyy/MM/dd HH:mm}",
                    AppliedFilters = new List<string> { $"عدد الرسائل: {entries.Count}" },
                    IssuedAt = issuedAt
                }
            };

            foreach (var entry in entries)
            {
                EnsureTableData(entry);
                var group = new GroupSection
                {
                    Title = $"{(entry.IsUser ? "أنت" : "المساعد")} — {entry.Time:yyyy/MM/dd HH:mm}",
                    SheetName = "المحادثة"
                };
                group.Children.Add(new TextSection
                {
                    Paragraphs = SplitLines(entry.Text)
                });

                if (entry.AttachedFiles != null && entry.AttachedFiles.Count > 0)
                {
                    group.Children.Add(new TextSection
                    {
                        Title = "المرفقات",
                        Paragraphs = entry.AttachedFiles
                            .Select(f => $"• {f.FileName} ({f.SizeText})").ToList()
                    });
                }

                if (entry.TableData != null)
                {
                    group.Children.Add(BuildTableSection(entry.TableData,
                        $"جدول النتائج ({entry.TableData.Rows.Count} صف)"));
                }

                if (!string.IsNullOrWhiteSpace(entry.Sql))
                {
                    group.Children.Add(new TextSection
                    {
                        Title = "الاستعلام",
                        Paragraphs = SplitLines(entry.Sql)
                    });
                }

                document.Sections.Add(group);
            }
            return document;
        }

        private static List<string> SplitLines(string? text)
        {
            var lines = (text ?? string.Empty)
                .Replace("\r\n", "\n").Replace('\r', '\n')
                .Split('\n')
                .Select(line => line.Length == 0 ? " " : line)
                .ToList();
            while (lines.Count > 1 && lines[^1] == " ")
                lines.RemoveAt(lines.Count - 1);
            return lines.Count == 0 ? new List<string> { " " } : lines;
        }

        // ================== النصي وتوجيه الصيغة ==================

        /// <summary>نسخة نصية كاملة تشمل جداول النتائج وتنبيه الاقتطاع.</summary>
        internal static string BuildTranscript(IReadOnlyList<ChatEntry> entries)
        {
            var sb = new StringBuilder();
            foreach (var entry in entries)
            {
                EnsureTableData(entry);
                sb.AppendLine($"[{entry.Time:yyyy/MM/dd HH:mm}] {(entry.IsUser ? "أنت" : "المساعد")}:");
                sb.AppendLine(entry.Text);
                if (entry.AttachedFiles != null && entry.AttachedFiles.Count > 0)
                    sb.AppendLine("المرفقات: " + string.Join("، ",
                        entry.AttachedFiles.Select(f => f.FileName)));
                if (entry.TableData != null)
                {
                    sb.AppendLine($"جدول النتائج ({entry.TableData.Rows.Count} صف):");
                    sb.AppendLine(string.Join("\t",
                        entry.TableData.Columns.Select(SanitizeTranscriptCell)));
                    foreach (var row in entry.TableData.Rows)
                        sb.AppendLine(string.Join("\t",
                            row.Select(cell => SanitizeTranscriptCell(DisplayCell(cell)))));
                    var warning = TruncationWarning(entry.TableData);
                    if (warning != null)
                        sb.AppendLine(warning);
                }
                if (entry.Sql != null)
                {
                    sb.AppendLine();
                    sb.AppendLine("الاستعلام:");
                    sb.AppendLine(entry.Sql);
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        /// <summary>
        /// خلية في النسخة النصية المفصولة بتابات: لا كسر للصفوف، ولا صيغة
        /// حية إن لُصقت في Excel (بادئات = + - @ تُعادَل بعلامة اقتباس).
        /// </summary>
        private static string SanitizeTranscriptCell(string? cell)
        {
            var value = (cell ?? string.Empty)
                .Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
            var trimmed = value.TrimStart();
            if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]))
                value = "'" + value;
            return value;
        }

        /// <summary>
        /// حسم صيغة تصدير المحادثة: امتداد مكتوب معروف يغلب فلتر الحوار،
        /// والامتداد النهائي يُفرض من المحتوى دائمًا (لا TXT بامتداد كاذب).
        /// </summary>
        internal static (ChatExportKind Kind, string FinalPath) ResolveChatExport(
            string fileName, int filterIndex)
        {
            var extension = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
            var kind = extension switch
            {
                "html" or "htm" => ChatExportKind.Html,
                "pdf" => ChatExportKind.Pdf,
                "txt" => ChatExportKind.Txt,
                _ => filterIndex switch
                {
                    2 => ChatExportKind.Pdf,
                    3 => ChatExportKind.Txt,
                    _ => ChatExportKind.Html
                }
            };
            var canonical = kind switch
            {
                ChatExportKind.Html => "html",
                ChatExportKind.Pdf => "pdf",
                _ => "txt"
            };
            return (kind, Path.ChangeExtension(fileName, canonical));
        }

        /// <summary>كتابة نصية ذرية: مؤقت في نفس المجلد ثم نقل فوق الهدف.</summary>
        internal static void WriteTextAtomically(string path, string content)
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath)!;
            Directory.CreateDirectory(directory);
            var tempPath = Path.Combine(directory,
                $".{Path.GetFileNameWithoutExtension(fullPath)}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(tempPath, content, Encoding.UTF8);
                File.Move(tempPath, fullPath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch { /* مؤقت يتيم أفضل من إخفاء الخطأ الأصلي */ }
                throw;
            }
        }
    }
}
