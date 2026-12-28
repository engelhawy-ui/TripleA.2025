// DecimalMoneyColumnLogic.cs — تصنيف أعمدة الفلوس decimal
// (2026-12-26).
//
// ما كان موجودًا قبل هذا الملف ولا يُكرَّر هنا:
// - أغلب المبالغ decimal أصلًا (Transaction.Amount وفاتورة
//   الشراء ودفعات الموردين...)، وعرض بلا تقريب فاقد
//   (DecimalText/LosslessDecimalConverter)، وقراءة مبلغ بأرقام
//   عربية/غربية (MoneyTextParser)، وبوابة عدّ الصفوف غير
//   الرقمية قبل أي ترحيل يمس أعمدة الفلوس
//   (MoneyColumnAuditService — يكتشف الأعمدة من نموذج EF).
// الناقص الذي يضيفه هذا الملف: حكم على نوع التخزين نفسه لا
// على قيم الصفوف. بقيت أعمدة مال decimal في الكود لكنها
// مخزنة REAL في SQLite (حركة الخزينة وراتبا الموظف)، ونسب
// أتعاب double (عقد/دفعة عقد/دفعة مورد) — REAL وdouble
// ثنائيا الفاصلة فلا يمثلان القرش تمثيلًا مضبوطًا، ووثيقة
// الجرد القديمة docs/DECIMAL_AMOUNTS_INVENTORY.md قالت «لا
// حاجة لتغيير» قبل ظهور هذه الأعمدة بصورتها الحالية.
// لا ترحيل هنا ولا تعديل كيان: تصنيف نقي يغذيه المنسق من
// نموذج EF (نفس اكتشاف MoneyColumnAuditService) ليقرر سند
// ترحيل REAL→TEXT وdouble→decimal ببوابة الصفوف القائمة.
// تنبيه 2026-12-28 (مهمة 45): decimal(p,s) المعلن في SQLite
// ليس مضبوطًا — ألفته NUMERIC فيُخزن REAL فعليًا؛ المصنّف
// كان يحكم عليه ExactDecimal خطأً وصُحح. التدقيق الكامل
// والأعداد في docs/PLAN4-45-46-MODEL-AUDIT.md.

namespace SimpleAccountingAppNew.Services.PlatformReliability
{
    /// <summary>
    /// وصف عمود مال كما يقرأه المستدعي من نموذج EF: جدول
    /// وعمود ونوع CLR ونوع عمود قاعدة البيانات المعلن.
    /// </summary>
    public sealed record MoneyColumnDescriptor(
        string Table,
        string Column,
        string ClrTypeName,
        string? ColumnTypeName,
        bool IsNullable);

    /// <summary>حكم تخزين عمود مال واحد.</summary>
    public enum MoneyColumnStorageVerdict
    {
        /// <summary>decimal مخزن نصيًا/عشريًا: مضبوط.</summary>
        ExactDecimal,
        /// <summary>decimal في الكود لكن REAL في القاعدة.</summary>
        DecimalStoredAsReal,
        /// <summary>
        /// decimal معلن decimal(p,s)/NUMERIC في SQLite: ألفة
        /// NUMERIC تحوّل نص EF العشري إلى REAL عند الحفظ،
        /// فالتخزين الفعلي عائم رغم اسم النوع (مثبت تجريبيًا
        /// 2026-12-28: typeof = real). الهدف TEXT في SQLite
        /// وnumeric(p,s) في PostgreSQL فقط.
        /// </summary>
        DecimalStoredAsNumericAffinity,
        /// <summary>double/float في الكود نفسه.</summary>
        BinaryFloatingClr,
        /// <summary>نسبة مئوية double: خطر أخف لكنه غير مضبوط.</summary>
        PercentAsDouble,
        /// <summary>وصف ناقص لا يُحكم عليه تخمينًا.</summary>
        Unknown
    }

    /// <summary>تصنيف عمود مع سببه العربي وخطوته التالية.</summary>
    public sealed record MoneyColumnFinding(
        MoneyColumnDescriptor Column,
        MoneyColumnStorageVerdict Verdict,
        string ReasonArabic)
    {
        public bool NeedsMigration =>
            Verdict is MoneyColumnStorageVerdict.DecimalStoredAsReal
                or MoneyColumnStorageVerdict
                    .DecimalStoredAsNumericAffinity
                or MoneyColumnStorageVerdict.BinaryFloatingClr
                or MoneyColumnStorageVerdict.PercentAsDouble;
    }

    /// <summary>
    /// مصنّف أعمدة مال نقي: وصف يدخل وحكم يخرج، بلا EF ولا
    /// قاعدة بيانات، فيُختبر بوصف اصطناعي ويُغذى حقيقيًا من
    /// النموذج عند المنسق.
    /// </summary>
    public static class DecimalMoneyColumnLogic
    {
        public static MoneyColumnFinding Classify(
            MoneyColumnDescriptor column)
        {
            if (column == null
                || string.IsNullOrWhiteSpace(column.Table)
                || string.IsNullOrWhiteSpace(column.Column)
                || string.IsNullOrWhiteSpace(column.ClrTypeName))
                return new MoneyColumnFinding(
                    column ?? new MoneyColumnDescriptor(
                        string.Empty, string.Empty,
                        string.Empty, null, false),
                    MoneyColumnStorageVerdict.Unknown,
                    "وصف عمود ناقص؛ لا حكم بالتخمين.");

            string clr = NormalizeTypeName(column.ClrTypeName);
            string store = (column.ColumnTypeName ?? string.Empty)
                .Trim().ToUpperInvariant();
            bool isPercent = IsPercentColumn(column.Column);

            if (clr is "double" or "float" or "single")
                return new MoneyColumnFinding(
                    column,
                    isPercent
                        ? MoneyColumnStorageVerdict.PercentAsDouble
                        : MoneyColumnStorageVerdict.BinaryFloatingClr,
                    isPercent
                        ? "نسبة أتعاب double: حساب الأتعاب منها " +
                          "قد ينحرف بكسور قرش عند التقريب؛ " +
                          "الهدف decimal بترحيل مستقل."
                        : "مبلغ double/float في الكود: فاصلة " +
                          "ثنائية لا تمثل القرش مضبوطًا؛ " +
                          "الهدف decimal بترحيل مستقل.");

            if (clr != "decimal")
                return new MoneyColumnFinding(
                    column,
                    MoneyColumnStorageVerdict.Unknown,
                    $"نوع CLR «{column.ClrTypeName}» ليس مبلغًا " +
                    "عشريًا معروفًا لهذا المصنّف.");

            if (store == "REAL" || store.StartsWith(
                    "REAL", StringComparison.Ordinal))
                return new MoneyColumnFinding(
                    column,
                    MoneyColumnStorageVerdict.DecimalStoredAsReal,
                    "decimal في الكود لكنه مخزن REAL في SQLite: " +
                    "القيمة تمر بفاصلة ثنائية عند الحفظ والقراءة؛ " +
                    "الهدف تخزين نصي عشري (سلوك EF الافتراضي " +
                    "لـdecimal) بترحيل مستقل وبوابة صفوف قبلها.");

            // ألفة SQLite من النوع المعلن (قواعد SQLite نفسها):
            // TEXT/CHAR/CLOB = نصية مضبوطة، وما عداها لdecimal
            // (decimal(p,s) وNUMERIC وMONEY...) ألفته NUMERIC
            // فيحوّل نص EF إلى INTEGER/REAL عند الحفظ — أي
            // تخزين عائم فعليًا رغم اسم decimal. بلا نوع معلن
            // = افتراضي EF/SQLite النصي المضبوط.
            if (store.Length > 0
                && !store.Contains("TEXT")
                && !store.Contains("CHAR")
                && !store.Contains("CLOB"))
                return new MoneyColumnFinding(
                    column,
                    MoneyColumnStorageVerdict
                        .DecimalStoredAsNumericAffinity,
                    "decimal معلن «" + column.ColumnTypeName +
                    "» في SQLite: ألفة NUMERIC تخزّن القيمة " +
                    "REAL فعليًا فلا دقة عشرية مضبوطة؛ الهدف " +
                    "TEXT في SQLite (افتراضي EF) وnumeric(p,s) " +
                    "في PostgreSQL، بترحيل مستقل وتقرير فروق " +
                    "قبل أي تحويل.");

            return new MoneyColumnFinding(
                column,
                MoneyColumnStorageVerdict.ExactDecimal,
                "decimal مخزن نصيًا مضبوطًا؛ لا إجراء.");
        }

        /// <summary>تصنيف قائمة أعمدة وفرز ما يحتاج ترحيلًا أولًا.</summary>
        public static IReadOnlyList<MoneyColumnFinding> ClassifyAll(
            IEnumerable<MoneyColumnDescriptor> columns) =>
            (columns ?? Array.Empty<MoneyColumnDescriptor>())
            .Select(Classify)
            .OrderByDescending(f => f.NeedsMigration)
            .ThenBy(f => f.Column.Table, StringComparer.Ordinal)
            .ThenBy(f => f.Column.Column, StringComparer.Ordinal)
            .ToList();

        /// <summary>
        /// هل الاسم نسبة لا مبلغ؟ Percentage/Percent/Rate في
        /// اسم العمود — تصنيف خطورة فقط، لا يعفي من الترحيل.
        /// </summary>
        public static bool IsPercentColumn(string? columnName)
        {
            if (string.IsNullOrWhiteSpace(columnName))
                return false;
            string name = columnName.Trim();
            return name.Contains("Percent",
                       StringComparison.OrdinalIgnoreCase)
                   || name.EndsWith("Rate",
                       StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeTypeName(string typeName)
        {
            string name = typeName.Trim();
            // Nullable<decimal> وSystem.Nullable`1 كما يأتيان
            // من نموذج EF: النوع الداخلي هو الحاكم.
            if (name.StartsWith("Nullable<",
                    StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(">", StringComparison.Ordinal))
                name = name["Nullable<".Length..^1].Trim();
            int generic = name.IndexOf('<');
            if (generic >= 0)
                name = name[..generic];
            name = name.TrimEnd('?');
            int dot = name.LastIndexOf('.');
            if (dot >= 0)
                name = name[(dot + 1)..];
            return name.ToLowerInvariant() switch
            {
                "system.decimal" => "decimal",
                var other => other
            };
        }
    }
}
