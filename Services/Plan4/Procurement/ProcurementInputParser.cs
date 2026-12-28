using System.Globalization;
using System.Text;
using SimpleAccountingAppNew.Services.OfficeOperations;

namespace SimpleAccountingAppNew.Services.Plan4.Procurement
{
    /// <summary>
    /// خطة 4 — مهمة 72 (موجة ثانية): تحويل أسطر إدخال
    /// واجهة المشتريات إلى أسطر السلسلة. كل حقل صريح:
    /// الخصم والضريبة لا يُفترضان صفرًا إن غابا، والسطر
    /// الناقص أو الزائد يُرفض برقم سطره قبل أي حفظ.
    /// الصيغ (سطر لكل صنف، والفاصل |):
    /// طلب/أمر: صنف|كمية|سعر وحدة|خصم %|ضريبة %
    /// استلام: صنف|مستلم|مقبول
    /// فاتورة مورد: صنف|كمية|سعر وحدة|ضريبة %
    /// </summary>
    public static class ProcurementInputParser
    {
        public static IReadOnlyList<ProcurementLine>
            ParseProcurementLines(string? text)
        {
            var lines = new List<ProcurementLine>();
            foreach (var (number, fields) in Rows(text, 5,
                         "صنف|كمية|سعر وحدة|خصم %|ضريبة %"))
                lines.Add(new ProcurementLine(
                    fields[0],
                    Number(fields[1], number, "الكمية"),
                    Number(fields[2], number, "سعر الوحدة"),
                    Number(fields[3], number, "نسبة الخصم"),
                    Number(fields[4], number, "نسبة الضريبة")));
            return lines;
        }

        public static IReadOnlyList<GoodsReceiptLine>
            ParseReceiptLines(string? text)
        {
            var lines = new List<GoodsReceiptLine>();
            foreach (var (number, fields) in Rows(text, 3,
                         "صنف|مستلم|مقبول"))
                lines.Add(new GoodsReceiptLine(
                    fields[0],
                    Number(fields[1], number, "المستلم"),
                    Number(fields[2], number, "المقبول")));
            return lines;
        }

        public static IReadOnlyList<SupplierInvoiceLine>
            ParseInvoiceLines(string? text)
        {
            var lines = new List<SupplierInvoiceLine>();
            foreach (var (number, fields) in Rows(text, 4,
                         "صنف|كمية|سعر وحدة|ضريبة %"))
                lines.Add(new SupplierInvoiceLine(
                    fields[0],
                    Number(fields[1], number, "الكمية"),
                    Number(fields[2], number, "سعر الوحدة"),
                    Number(fields[3], number, "نسبة الضريبة")));
            return lines;
        }

        private static IEnumerable<(int Number, string[] Fields)>
            Rows(string? text, int fieldCount, string format)
        {
            var rows = (text ?? string.Empty)
                .Replace("\r\n", "\n")
                .Split('\n')
                .Select((line, index) =>
                    (Number: index + 1, Line: line.Trim()))
                .Where(row => row.Line.Length > 0)
                .ToList();
            if (rows.Count == 0)
                throw new FormatException(
                    "أسطر الإدخال فارغة؛ اكتب سطرًا واحدًا على "
                    + "الأقل بصيغة: " + format + ".");
            foreach (var row in rows)
            {
                var fields = row.Line.Split('|')
                    .Select(field => field.Trim()).ToArray();
                if (fields.Length != fieldCount
                    || fields.Any(field => field.Length == 0))
                    throw new FormatException(
                        $"السطر {row.Number} غير مكتمل؛ الصيغة "
                        + "المطلوبة: " + format
                        + "، وكل حقل صريح لا يُفترض.");
                yield return (row.Number, fields);
            }
        }

        private static decimal Number(
            string text, int lineNumber, string label)
        {
            var normalized = Normalize(text);
            if (decimal.TryParse(normalized,
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var value))
                return value;
            throw new FormatException(
                $"السطر {lineNumber}: «{label}» يجب أن يكون رقمًا.");
        }

        private static string Normalize(string text)
        {
            var builder = new StringBuilder(text.Length);
            foreach (char raw in text.Trim())
            {
                char c = raw switch
                {
                    >= '٠' and <= '٩' =>
                        (char)('0' + (raw - '٠')),
                    >= '۰' and <= '۹' =>
                        (char)('0' + (raw - '۰')),
                    '٫' => '.',
                    '−' => '-',
                    _ => raw
                };
                if (c == '٬' || c == ' ' || c == ' ')
                    continue;
                builder.Append(c);
            }
            return builder.ToString();
        }
    }
}
