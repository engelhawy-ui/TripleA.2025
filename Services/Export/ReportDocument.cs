using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>نوع قيمة الخلية — يحدد نوع الخلية الحقيقي في Excel وصيغة العرض في باقي الصيغ.</summary>
    public enum ReportValueKind
    {
        Empty,
        Text,
        Number,
        Money,
        Quantity,
        Percent,
        Date
    }

    /// <summary>
    /// قيمة مكتوبة النوع داخل تقرير. الأرقام والتواريخ تُحفظ قيمًا حقيقية
    /// لا نصوصًا، حتى تعمل الجمع والفرز والفلترة في Excel.
    /// </summary>
    public sealed class ReportValue
    {
        public ReportValueKind Kind { get; }
        public string? Text { get; }
        public decimal? Number { get; }
        public DateTime? Date { get; }

        private ReportValue(ReportValueKind kind, string? text, decimal? number, DateTime? date)
        {
            Kind = kind;
            Text = text;
            Number = number;
            Date = date;
        }

        public static readonly ReportValue Empty = new(ReportValueKind.Empty, null, null, null);

        public static ReportValue FromText(string? text)
            => string.IsNullOrEmpty(text) ? Empty : new ReportValue(ReportValueKind.Text, text, null, null);

        public static ReportValue FromNumber(decimal value)
            => new(ReportValueKind.Number, null, value, null);

        public static ReportValue FromMoney(decimal value)
            => new(ReportValueKind.Money, null, value, null);

        public static ReportValue FromQuantity(decimal value)
            => new(ReportValueKind.Quantity, null, value, null);

        /// <summary>النسبة ككسر: 0.125 تعني 12.50%.</summary>
        public static ReportValue FromPercent(decimal fraction)
            => new(ReportValueKind.Percent, null, fraction, null);

        public static ReportValue FromDate(DateTime value)
            => new(ReportValueKind.Date, null, null, value);

        public bool IsNumeric => Number.HasValue;

        /// <summary>عرض نصي موحد (HTML/PDF/CSV) بأرقام غربية وثقافة ثابتة.</summary>
        public string FormatForDisplay()
        {
            var inv = CultureInfo.InvariantCulture;
            return Kind switch
            {
                ReportValueKind.Empty => string.Empty,
                ReportValueKind.Text => Text ?? string.Empty,
                ReportValueKind.Money => (Number ?? 0m).ToString(ReportTheme.MoneyFormat, inv),
                ReportValueKind.Quantity => (Number ?? 0m).ToString(ReportTheme.QuantityFormat, inv),
                ReportValueKind.Number => (Number ?? 0m).ToString(ReportTheme.NumberFormat, inv),
                ReportValueKind.Percent => (Number ?? 0m).ToString(ReportTheme.PercentFormat, inv),
                ReportValueKind.Date => (Date ?? default).ToString(ReportTheme.DateFormat, inv),
                _ => string.Empty
            };
        }

        /// <summary>قيمة خام للـ CSV: أرقام بلا فواصل آلاف وثقافة ثابتة.</summary>
        public string FormatRaw()
        {
            var inv = CultureInfo.InvariantCulture;
            return Kind switch
            {
                ReportValueKind.Empty => string.Empty,
                ReportValueKind.Text => Text ?? string.Empty,
                ReportValueKind.Percent => ((Number ?? 0m) * 100m).ToString("0.00", inv) + "%",
                ReportValueKind.Date => (Date ?? default).ToString(ReportTheme.DateFormat, inv),
                _ => (Number ?? 0m).ToString("0.00", inv)
            };
        }
    }

    public enum ReportAlignment
    {
        Right,
        Center,
        Left
    }

    /// <summary>عمود جدول مكتوب النوع.</summary>
    public sealed class ReportColumn
    {
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public ReportValueKind Kind { get; set; } = ReportValueKind.Text;

        /// <summary>عرض تقريبي بوحدات Excel؛ يُقيَّد بسقف عند الإخراج.</summary>
        public double Width { get; set; } = 16;

        public ReportAlignment Alignment { get; set; } = ReportAlignment.Right;

        /// <summary>إن كان العمود قابلًا للجمع، تُبنى إجمالياته في Excel بصيغة SUM حية.</summary>
        public bool IsSummable { get; set; }

        public ReportColumn() { }

        public ReportColumn(string key, string title, ReportValueKind kind = ReportValueKind.Text,
            double width = 16, ReportAlignment alignment = ReportAlignment.Right, bool isSummable = false)
        {
            Key = key;
            Title = title;
            Kind = kind;
            Width = width;
            Alignment = alignment;
            IsSummable = isSummable;
        }

        /// <summary>عنوان العمود كما يظهر: العملة في العنوان لا في كل خلية.</summary>
        public string DisplayTitle => Kind == ReportValueKind.Money
            ? $"{Title} ({ReportTheme.CurrencyLabel})"
            : Title;
    }

    public enum ReportRowKind
    {
        Data,
        Subtotal,
        Total,
        Reconciliation,
        Note
    }

    /// <summary>
    /// صف جدول. في صفوف الإجمالي/المجموع الفرعي اترك خلية العمود القابل
    /// للجمع فارغة ليبني Excel صيغة SUM حية على صفوف البيانات؛ وباقي
    /// الصيغ تعرض القيمة المحسوبة من صفوف البيانات نفسها.
    /// </summary>
    public sealed class ReportRow
    {
        public ReportRowKind Kind { get; set; } = ReportRowKind.Data;
        public List<ReportValue> Cells { get; set; } = new();

        public ReportRow() { }

        public ReportRow(ReportRowKind kind, params ReportValue[] cells)
        {
            Kind = kind;
            Cells = cells.ToList();
        }

        public static ReportRow Data(params ReportValue[] cells) => new(ReportRowKind.Data, cells);
        public static ReportRow Subtotal(params ReportValue[] cells) => new(ReportRowKind.Subtotal, cells);
        public static ReportRow Total(params ReportValue[] cells) => new(ReportRowKind.Total, cells);
        public static ReportRow Reconciliation(params ReportValue[] cells) => new(ReportRowKind.Reconciliation, cells);
        public static ReportRow Note(string text) => new(ReportRowKind.Note, ReportValue.FromText(text));
    }

    /// <summary>ترويسة التقرير: تُكتب في كل مخرَج حتى لا يخرج ملف بلا سياق.</summary>
    public sealed class ReportHeader
    {
        public string OfficeName { get; set; } = string.Empty;
        public string? LogoPath { get; set; }

        /// <summary>
        /// واتساب وموقع المكتب من الإعدادات الموحدة؛ null/فارغ = لا
        /// يظهر سطر تواصل أصلًا (لا قيمة مخترعة). تُعبَّأ مركزيًا في
        /// ExportService إن لم يعبّئها الباني صراحة.
        /// </summary>
        public string? OfficeWhatsApp { get; set; }
        public string? OfficeWebsite { get; set; }

        /// <summary>سطر تواصل واحد بالحاضر فقط، أو null إن فرغ الحقلان.</summary>
        public string? OfficeContactLine
        {
            get
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(OfficeWhatsApp))
                    parts.Add("واتساب: " + OfficeWhatsApp.Trim());
                if (!string.IsNullOrWhiteSpace(OfficeWebsite))
                    parts.Add("الموقع: " + OfficeWebsite.Trim());
                return parts.Count == 0 ? null : string.Join(" — ", parts);
            }
        }

        /// <summary>نوع التقرير لاسم الملف، مثل «كشف_حساب_عميل».</summary>
        public string ReportType { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        /// <summary>الجهة: عميل/مورد/مشروع.</summary>
        public string? EntityName { get; set; }
        public string? EntityCode { get; set; }

        public string? PeriodText { get; set; }

        /// <summary>الفلاتر المطبَّقة فعلًا لحظة الإخراج (لقطة)، لا فلاتر الشاشة غير المطبقة.</summary>
        public List<string> AppliedFilters { get; set; } = new();

        public DateTime IssuedAt { get; set; } = DateTime.Now;
        public string? UserName { get; set; }
    }

    public abstract class ReportSection
    {
        public string Title { get; set; } = string.Empty;

        /// <summary>
        /// اسم ورقة Excel لهذا القسم؛ الأقسام بنفس الاسم تتكدس في ورقة واحدة
        /// (مثل كل فواتير «بنود الفواتير»). فارغ = ورقة باسم القسم.
        /// </summary>
        public string? SheetName { get; set; }

        /// <summary>
        /// يدخل في Excel/CSV؟ افتراضيه نعم. تقارير سردية للعميل
        /// (تقرير متابعة المشروع) تُخفي أقسام السرد والصور عن Excel
        /// وتبقي جداول المراحل والحسابات فقط، بينما PDF/HTML/Word
        /// والطباعة تعرض المستند كاملًا.
        /// </summary>
        public bool IncludeInExcel { get; set; } = true;

        /// <summary>
        /// عنوان هذا القسم لا ينفصل عما يليه عند كسر الصفحة
        /// (عنوان «قبل/بعد» أو مرحلة يتيمًا أسفل صفحة وصورته في
        /// التالية). افتراضيه false فلا تتغير التقارير القائمة؛
        /// يحترمه PDF وHTML وWord والطباعة.
        /// </summary>
        public bool KeepWithNext { get; set; }

        /// <summary>
        /// يبدأ هذا القسم في صفحة جديدة (فصل التقرير الأساسي عن
        /// ملحقه الفني مثلًا). افتراضيه false فلا تتغير التقارير
        /// القائمة؛ يحترمه PDF والمعاينة/الطباعة وHTML وWord،
        /// ويُتجاهل في Excel/CSV.
        /// </summary>
        public bool PageBreakBefore { get; set; }
    }

    public enum SummaryEmphasis
    {
        Neutral,
        Income,
        Expense,
        Total
    }

    public sealed class SummaryMetric
    {
        public string Label { get; set; } = string.Empty;
        public ReportValue Value { get; set; } = ReportValue.Empty;
        public SummaryEmphasis Emphasis { get; set; } = SummaryEmphasis.Neutral;

        public SummaryMetric() { }

        public SummaryMetric(string label, ReportValue value, SummaryEmphasis emphasis = SummaryEmphasis.Neutral)
        {
            Label = label;
            Value = value;
            Emphasis = emphasis;
        }
    }

    /// <summary>قسم ملخص مؤشرات (افتتاحي/وارد/منصرف/متبقٍّ...).</summary>
    public sealed class SummarySection : ReportSection
    {
        public List<SummaryMetric> Metrics { get; set; } = new();
    }

    /// <summary>قسم جدول بأعمدة مكتوبة النوع وصفوف بيانات/مجاميع/تسوية.</summary>
    public sealed class TableSection : ReportSection
    {
        public List<ReportColumn> Columns { get; set; } = new();
        public List<ReportRow> Rows { get; set; } = new();

        /// <summary>نص يظهر عند غياب الصفوف بدل جدول فارغ صامت.</summary>
        public string EmptyText { get; set; } = "لا توجد بيانات في الفترة/الفلاتر المختارة.";

        /// <summary>مجموع صفوف البيانات لعمود — للعرض في HTML/PDF/CSV.</summary>
        public decimal SumDataRows(int columnIndex)
            => Rows.Where(r => r.Kind == ReportRowKind.Data)
                   .Sum(r => columnIndex < r.Cells.Count ? r.Cells[columnIndex].Number ?? 0m : 0m);
    }

    /// <summary>قسم نصي (ملاحظات/شرح).</summary>
    public sealed class TextSection : ReportSection
    {
        public List<string> Paragraphs { get; set; } = new();
    }

    /// <summary>
    /// قسم صورة (رسم بياني PNG مولّد من بيانات اللقطة نفسها).
    /// PDF/HTML يعرضان الصورة مضمّنة؛ Excel/CSV يكتبان العنوان وملاحظة
    /// الإحالة إلى جدول بيانات الرسم المرافق (لا صورة بلا بيانات).
    /// PngBytes فارغة (null) = لا بيانات للرسم في الفترة: تظهر EmptyText
    /// في كل صيغة بدل قسم غائب صامت أو انهيار.
    /// إضافة متوافقة (مرحلة 3 — التقارير المتقدمة): الأقسام القائمة
    /// والكشوف لا تتغير؛ القسم الجديد اختياري لمن يبنيه فقط.
    /// </summary>
    public sealed class ImageSection : ReportSection
    {
        /// <summary>بايتات PNG، أو null عند غياب بيانات الرسم.</summary>
        public byte[]? PngBytes { get; set; }

        /// <summary>تعليق أسفل الصورة (مصدر البيانات مثلًا).</summary>
        public string? Caption { get; set; }

        /// <summary>نص يظهر عند غياب الصورة بدل فراغ صامت.</summary>
        public string EmptyText { get; set; } = "لا توجد بيانات لرسم هذا الرسم في الفترة المختارة.";

        /// <summary>
        /// ملاحظة Excel/CSV: أين توجد بيانات الرسم جدولًا.
        /// فارغة = ملاحظة افتراضية عامة من الكاتب.
        /// </summary>
        public string? DataTableNote { get; set; }

        /// <summary>
        /// أقصى ارتفاع للصورة بالنقطة في PDF/الطباعة/Word.
        /// null = الافتراضي القائم (320). صور مراحل كثيرة تُضبط
        /// أصغر حتى لا تصنع كل صورة نصف صفحة وفراغًا كبيرًا.
        /// </summary>
        public double? MaxHeightPt { get; set; }

        /// <summary>
        /// حجم خط عنوان/وصف الصورة بالنقطة. null = عنوان القسم
        /// الافتراضي؛ صور المراحل تُضبط أصغر بدرجتين.
        /// </summary>
        public double? TitleFontSizePt { get; set; }

        public bool HasImage => PngBytes is { Length: > 0 };
    }

    /// <summary>
    /// مجموعة متداخلة: عنوان رئيسي (مثل رأس فاتورة) وتحته أقسام فرعية
    /// (جدول بنودها). تحقق قاعدة «لا ملخص بلا تفاصيل» بنفس المحتوى في كل صيغة.
    /// </summary>
    public sealed class GroupSection : ReportSection
    {
        public string? Subtitle { get; set; }
        public List<ReportSection> Children { get; set; } = new();

        /// <summary>
        /// أعمدة عرض أبناء المجموعة إن كانوا صورًا (سجل مصور
        /// بعمودين مثلًا حتى تكبر الصورة وتسع الصفحة ست صور).
        /// 1 = العرض الرأسي القائم بلا أي تغيير في التقارير
        /// الحالية؛ يحترمه PDF والمعاينة/الطباعة وHTML وWord،
        /// ويُتجاهل في Excel/CSV.
        /// </summary>
        public int Columns { get; set; } = 1;
    }

    /// <summary>مكانا توقيع وختم فارغان ومسمّيان أسفل التقرير.</summary>
    public sealed class SignatureSection : ReportSection
    {
        public string SignatureLabel { get; set; } = "توقيع المهندس المسؤول";
        public string StampLabel { get; set; } = "ختم المكتب";
    }

    /// <summary>
    /// نموذج تقرير واحد يغذي كل المُخرِجات (Excel/HTML/PDF/CSV وWord لاحقًا)
    /// بنفس المحتوى والهوية، بدل تنفيذ كل شاشة للتنسيق والحساب بنفسها.
    /// </summary>
    public sealed class ReportDocument
    {
        public ReportHeader Header { get; set; } = new();
        public List<ReportSection> Sections { get; set; } = new();
        public string FooterText { get; set; } = ReportTheme.FooterText;

        /// <summary>
        /// وضع مضغوط رأسي (مستخلص مقاول ونحوه): الصفحة A4 عمودية
        /// دائمًا مهما زادت أعمدة الجدول عن 6، بخطوط وهوامش وحشوة
        /// أصغر مقروءة حتى يسع المستند المعتاد صفحة واحدة، مع بقاء
        /// رأس الجدول مكررًا عند الامتداد لصفحة ثانية. افتراضيه
        /// false فلا تتغير التقارير والإيصالات القائمة؛ يحترمه
        /// PdfReportWriter ونافذة الطباعة وباني FlowDocument.
        /// </summary>
        public bool CompactPortrait { get; set; }

        /// <summary>أخطاء بنيوية تمنع الإخراج؛ فارغة = صالح.</summary>
        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(Header.Title))
                errors.Add("عنوان التقرير مفقود.");
            if (Sections.Count == 0)
                errors.Add("التقرير بلا أقسام.");
            foreach (var section in Sections)
                ValidateSection(section, errors);
            return errors;
        }

        private static void ValidateSection(ReportSection section, List<string> errors)
        {
            switch (section)
            {
                case TableSection table:
                    if (table.Columns.Count == 0)
                        errors.Add($"جدول «{table.Title}» بلا أعمدة.");
                    foreach (var row in table.Rows)
                    {
                        if (row.Kind == ReportRowKind.Note)
                            continue;
                        if (row.Cells.Count != table.Columns.Count)
                            errors.Add($"صف في جدول «{table.Title}» عدد خلاياه {row.Cells.Count} والأعمدة {table.Columns.Count}.");
                    }
                    break;
                case ImageSection image:
                    // null مقصودة (لا بيانات رسم)؛ مصفوفة فارغة خطأ بناء.
                    if (image.PngBytes is { Length: 0 })
                        errors.Add($"صورة «{image.Title}» بايتاتها فارغة — مرّر null عند غياب بيانات الرسم.");
                    break;
                case GroupSection group:
                    if (group.Children.Count == 0)
                        errors.Add($"مجموعة «{group.Title}» بلا أقسام فرعية.");
                    foreach (var child in group.Children)
                        ValidateSection(child, errors);
                    break;
            }
        }

        public void ThrowIfInvalid()
        {
            var errors = Validate();
            if (errors.Count > 0)
                throw new InvalidOperationException("لا يمكن تصدير التقرير: " + string.Join(" ", errors));
        }
    }
}
