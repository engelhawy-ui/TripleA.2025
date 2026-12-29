
namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهمة 46: تصنيف تواريخ النموذج وVersion
    /// والقيود الفريدة والترقيم، كمنطق نقي يغذيه المستدعي
    /// من نموذج EF. الأعداد الفعلية ونتائج تدقيق الشجرة في
    /// docs/PLAN4-45-46-MODEL-AUDIT.md؛ هنا القاعدة القابلة
    /// للاختبار التي تمنع رجوع الغموض في أي خاصية جديدة:
    ///
    /// - لحظة زمنية = DateTime باسم منتهٍ Utc (تخزين UTC،
    ///   عرض Africa/Cairo) أو DateTimeOffset؛ تقويمي =
    ///   DateOnly. DateTime باسم Date/بلا Utc غامض: لا
    ///   يُرحَّل إلى PostgreSQL (date/timestamp/timestamptz)
    ///   ولا يُحوَّل جماعيًا قبل فحص أجزاء وقت غير صفرية.
    /// - تاريخ نصي string رفض صريح للجديد.
    /// - RowVersion توكن تزامن: زيادته مركزية عبر
    ///   <see cref="NextVersion"/> لا يدوية متناثرة، وفحص
    ///   التوقع قبل الكتابة يمنع فقد تحديث جهاز آخر.
    /// - الترقيم التجاري max+1 بلا قيد فريد سباق أجهزة؛
    ///   القيد الفريد شبكة الأمان، والترقيم بلا فجوات عند
    ///   الترحيل الرسمي في OfficialActivationGate.
    /// </summary>
    public enum DatePropertyKind
    {
        CalendarDate,
        InstantUtc,
        AmbiguousDateTime,
        TextDate,
        NotDate,
        // تصنيفات السجل الصريح (DateColumnClassification)
        // لأعمدة DateTime بلا لاحقة Utc في النموذج القائم:
        InstantLocal,
        InstantMixedWriters,
        InstantUnknownWriter,
        UserEnteredDateOrTime,
        TimeOfDayNoWriter
    }

    /// <summary>وصف خاصية كما يقرأه المستدعي من نموذج EF.</summary>
    public sealed record ModelPropertyDescriptor(
        string Table,
        string Property,
        string ClrTypeName,
        bool IsConcurrencyToken = false,
        bool HasUniqueIndex = false);

    public sealed record DatePropertyFinding(
        ModelPropertyDescriptor Property,
        DatePropertyKind Kind,
        string ReasonArabic)
    {
        public bool NeedsDecision =>
            Kind is DatePropertyKind.AmbiguousDateTime
                or DatePropertyKind.TextDate
                or DatePropertyKind.InstantMixedWriters
                or DatePropertyKind.InstantUnknownWriter
                or DatePropertyKind.UserEnteredDateOrTime
                or DatePropertyKind.TimeOfDayNoWriter;
    }

    /// <summary>خلاصة تدقيق نموذج: تواريخ وVersion وفجوات فريدة.</summary>
    public sealed record ModelHygieneSummary(
        int CalendarDates,
        int InstantsUtc,
        int AmbiguousDateTimes,
        int TextDates,
        int TablesWithVersion,
        int TablesWithoutVersion,
        IReadOnlyList<string> UniqueGapCandidates,
        IReadOnlyList<DatePropertyFinding> Findings)
    {
        /// <summary>النموذج نظيف للترحيل/التفعيل بلا قرارات معلّقة.</summary>
        public bool IsClean =>
            AmbiguousDateTimes == 0 && TextDates == 0
            && UniqueGapCandidates.Count == 0;
    }

    public static class ModelHygieneAudit
    {
        // أسماء ترقيم تجاري معروفة بلا قيد فريد تكون فجوة
        // سباق بين جهازين؛ القائمة للكشف لا للحكم على النطاق
        // (عالمي/شركة/اتحاد/مورد قرار لكل واحد).
        private static readonly string[] CommercialNumberNames =
        {
            // CallNumber ليس ترقيمًا: دعوة أولى/ثانية (1/2)
            // تتكرر مشروعًا في كل اجتماع — لا قيد فريد عليه.
            "ClientCode", "ContractNumber", "InvoiceNumber",
            "DocumentNumber", "ReceiptNumber",
            "EntryNumber", "ResolutionNumber", "Number",
            "SnagNumber", "ProjectCode",
            "TransactionNumber"
        };

        public static DatePropertyFinding ClassifyDate(
            ModelPropertyDescriptor property)
        {
            string clr = Normalize(property?.ClrTypeName);
            string name = (property?.Property ?? string.Empty).Trim();

            if (clr == "dateonly")
                return Finding(property, DatePropertyKind.CalendarDate,
                    "تاريخ تقويمي DateOnly: date في PostgreSQL.");
            if (clr == "datetimeoffset")
                return Finding(property, DatePropertyKind.InstantUtc,
                    "لحظة بإزاحة صريحة: timestamptz.");
            var registered = DateColumnClassification.Find(
                property?.Table, name);
            if (registered != null
                && (clr == "datetime" || clr == "string"
                    || clr == "timespan"))
                return Finding(property, registered.Kind,
                    registered.BasisArabic);
            if (clr == "datetime")
            {
                if (name.EndsWith("Utc", StringComparison.Ordinal))
                    return Finding(property,
                        DatePropertyKind.InstantUtc,
                        "لحظة UTC بالاسم: timestamptz، والعرض " +
                        "Africa/Cairo عند الواجهة فقط.");
                return Finding(property,
                    DatePropertyKind.AmbiguousDateTime,
                    "DateTime بلا دلالة Utc/تقويمي: يُحسم " +
                    "بالدلالة وفحص أجزاء الوقت قبل أي تحويل، " +
                    "لا بالتخمين من الاسم.");
            }
            if (clr == "string"
                && (name.EndsWith("Date", StringComparison.Ordinal)
                    || name.EndsWith("DateText",
                        StringComparison.Ordinal)))
                return Finding(property, DatePropertyKind.TextDate,
                    "تاريخ نصي حر: لا فرز ولا قيد ولا ترحيل " +
                    "آمن؛ الهدف DateOnly بترحيل بيانات مفحوص.");
            return Finding(property, DatePropertyKind.NotDate,
                "ليس تاريخًا.");
        }

        public static ModelHygieneSummary Summarize(
            IEnumerable<ModelPropertyDescriptor> properties)
        {
            var list = (properties
                ?? Enumerable.Empty<ModelPropertyDescriptor>())
                .Where(p => p is not null
                    && !string.IsNullOrWhiteSpace(p.Table)
                    && !string.IsNullOrWhiteSpace(p.Property))
                .ToList();
            var findings = list.Select(ClassifyDate)
                .Where(f => f.Kind != DatePropertyKind.NotDate)
                .ToList();

            var tables = list.Select(p => p.Table)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            int withVersion = list
                .Where(p => p.IsConcurrencyToken
                    || p.Property.Equals("RowVersion",
                        StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Table)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count();

            var gaps = list
                .Where(p => CommercialNumberNames.Contains(
                        p.Property, StringComparer.OrdinalIgnoreCase)
                    && !p.HasUniqueIndex)
                .Select(p => p.Table + "." + p.Property)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();

            return new ModelHygieneSummary(
                findings.Count(f =>
                    f.Kind == DatePropertyKind.CalendarDate),
                findings.Count(f =>
                    f.Kind == DatePropertyKind.InstantUtc),
                findings.Count(f => f.NeedsDecision
                    && f.Kind != DatePropertyKind.TextDate),
                findings.Count(f =>
                    f.Kind == DatePropertyKind.TextDate),
                withVersion,
                tables.Count - withVersion,
                gaps,
                findings);
        }

        /// <summary>
        /// زيادة Version المركزية مع فحص التوقع: كتابة بتوقع
        /// قديم (جهاز آخر سبق) تُرفض بدل أن تدوس تحديثه.
        /// </summary>
        public static bool TryNextVersion(
            long current, long expectedByWriter,
            out long next, out string? error)
        {
            next = current;
            error = null;
            if (current < 0 || expectedByWriter < 0)
            {
                error = "Version سالب غير صالح.";
                return false;
            }
            if (current != expectedByWriter)
            {
                error =
                    $"تعارض تزامن: النسخة الحالية {current} " +
                    $"والكاتب توقّع {expectedByWriter}؛ أعد " +
                    "القراءة ولا تدس تحديثًا آخر.";
                return false;
            }
            next = current + 1;
            return true;
        }

        /// <summary>
        /// تحويل لحظة UTC إلى تاريخ تقويمي Africa/Cairo
        /// للعرض/الإقفال الشهري المحلي: التخزين UTC دائمًا،
        /// وحدّ الشهر المحلي لا يُشتق من تاريخ UTC الخام.
        /// </summary>
        public static DateOnly CairoDateOf(DateTime utcInstant)
        {
            DateTime utc = utcInstant.Kind switch
            {
                DateTimeKind.Utc => utcInstant,
                DateTimeKind.Local => utcInstant.ToUniversalTime(),
                _ => DateTime.SpecifyKind(
                    utcInstant, DateTimeKind.Utc)
            };
            TimeZoneInfo cairo;
            try
            {
                cairo = TimeZoneInfo.FindSystemTimeZoneById(
                    "Africa/Cairo");
            }
            catch (TimeZoneNotFoundException)
            {
                cairo = TimeZoneInfo.FindSystemTimeZoneById(
                    "Egypt Standard Time");
            }
            return DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTimeFromUtc(utc, cairo));
        }

        private static DatePropertyFinding Finding(
            ModelPropertyDescriptor? property,
            DatePropertyKind kind, string reason) =>
            new(property ?? new ModelPropertyDescriptor(
                    string.Empty, string.Empty, string.Empty),
                kind, reason);

        private static string Normalize(string? typeName)
        {
            string name = (typeName ?? string.Empty).Trim();
            if (name.StartsWith("Nullable<",
                    StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(">", StringComparison.Ordinal))
                name = name["Nullable<".Length..^1].Trim();
            name = name.TrimEnd('?');
            int dot = name.LastIndexOf('.');
            if (dot >= 0) name = name[(dot + 1)..];
            return name.ToLowerInvariant();
        }
    }
}
