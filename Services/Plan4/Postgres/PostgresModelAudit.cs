using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// خطة 4 — مسار 19/20: جاهزية PostgreSQL.
    /// وحدة نقية (BCL فقط، بلا أي مكتبة PostgreSQL وبلا قاعدة
    /// بيانات): المدخل وصف DTO للأعمدة والجداول كما هي اليوم في
    /// SQLite/EF، والمخرج تدقيق جاهزية للترحيل إلى PostgreSQL:
    /// أعمدة REAL/double (وخصوصًا الفلوس)، التواريخ ودلالتها
    /// الزمنية، أعمدة Version/التزامن، والقيود الفريدة، مع نوع
    /// PostgreSQL المقترح لكل عمود. لا قراءة ولا كتابة بيانات؛
    /// من يبني الوصف من نموذج EF الحقيقي يأتي لاحقًا بقرار مستقل.
    /// </summary>

    /// <summary>نوع CLR للعمود كما يراه التطبيق اليوم.</summary>
    public enum PgClrKind
    {
        Unknown,
        Boolean,
        Int32,
        Int64,
        Decimal,
        Double,
        Single,
        Text,
        DateTime,
        DateTimeOffset,
        DateOnly,
        TimeOnly,
        Guid,
        Bytes,
        EnumInt32
    }

    /// <summary>
    /// دلالة عمود التاريخ: هي التي تحسم نوع PostgreSQL
    /// (timestamptz مقابل timestamp مقابل date)، لا اسم العمود.
    /// </summary>
    public enum PgDateSemantics
    {
        /// <summary>ليس عمود تاريخ أصلًا.</summary>
        None,

        /// <summary>تاريخ بلا دلالة معلنة — قرار لازم قبل الترحيل.</summary>
        Unknown,

        /// <summary>لحظة زمنية UTC (طابع تدقيق/إنشاء/تعديل).</summary>
        UtcInstant,

        /// <summary>وقت محلي على الحائط بلا منطقة زمنية.</summary>
        LocalWallClock,

        /// <summary>تاريخ تقويمي فقط (استحقاق/عقد) بلا وقت.</summary>
        CalendarDate
    }

    /// <summary>
    /// وصف عمود واحد. StoreType هو النوع المعلن في SQLite
    /// (REAL/TEXT/INTEGER/...) كما هو، وIsMoney يعلن أن العمود
    /// فلوس فيُحاسَب بصرامة numeric لا بمرونة القياسات.
    /// </summary>
    public sealed record PgColumnDescriptor(
        string Name,
        PgClrKind ClrKind,
        string? StoreType = null,
        bool IsNullable = false,
        bool IsPrimaryKey = false,
        bool IsMoney = false,
        bool IsConcurrencyToken = false,
        bool IsIdentity = false,
        int? MaxLength = null,
        int? Precision = null,
        int? Scale = null,
        PgDateSemantics DateSemantics = PgDateSemantics.None,
        string? Collation = null,
        // موضع العمود داخل مفتاح أساسي مركب (1-أساسي كما في
        // PRAGMA table_info ونموذج EF)؛ صفر يعني غير معلن
        // فيُستخدم ترتيب الأعمدة في الوصف.
        int PrimaryKeyOrdinal = 0);

    /// <summary>
    /// قيد فريد. NullsNotDistinct تعني أن العمل يريد NULL واحدة
    /// فقط (PostgreSQL 15+ ‏NULLS NOT DISTINCT)، عكس الافتراضي
    /// في SQLite وPostgreSQL معًا حيث NULLs متميزة.
    /// </summary>
    public sealed record PgUniqueConstraint(
        string Name,
        IReadOnlyList<string> Columns,
        bool NullsNotDistinct = false);

    /// <summary>
    /// وصف جدول. DependsOn أسماء الجداول التي يشير إليها بمفاتيح
    /// خارجية (ترتيب النسخ). IsMutable=false للجداول الثابتة/
    /// الإلحاقية فقط فتُعفى من اشتراط عمود Version.
    /// </summary>
    /// <summary>
    /// مفتاح خارجي بأعمدته: ترتيب النسخ وحده لا يحمي سلامة
    /// مرجعية بعد القطع، فالوصف يحمل القيد نفسه ليُنشأ في
    /// PostgreSQL داخل معاملة الترحيل.
    /// </summary>
    public sealed record PgForeignKeyDescriptor(
        string Name,
        IReadOnlyList<string> Columns,
        string PrincipalTable,
        IReadOnlyList<string> PrincipalColumns);

    public sealed record PgTableDescriptor(
        string Name,
        IReadOnlyList<PgColumnDescriptor> Columns,
        IReadOnlyList<PgUniqueConstraint>? UniqueConstraints = null,
        IReadOnlyList<string>? DependsOn = null,
        bool IsMutable = true,
        IReadOnlyList<PgForeignKeyDescriptor>? ForeignKeyList = null)
    {
        public IReadOnlyList<PgUniqueConstraint> Uniques =>
            UniqueConstraints ?? Array.Empty<PgUniqueConstraint>();

        public IReadOnlyList<string> Dependencies =>
            DependsOn ?? Array.Empty<string>();

        public IReadOnlyList<PgForeignKeyDescriptor> ForeignKeys =>
            ForeignKeyList
            ?? Array.Empty<PgForeignKeyDescriptor>();

        /// <summary>
        /// أعمدة المفتاح الأساسي بترتيب المفتاح نفسه (لا ترتيب
        /// إعلان الأعمدة): الترقيم المفتاحي والبصمة وقيود
        /// المفتاح المركب كلها تعتمد هذا الترتيب وحده.
        /// </summary>
        public IReadOnlyList<PgColumnDescriptor> PrimaryKeyColumns =>
            Columns
                .Select((column, index) => (column, index))
                .Where(pair => pair.column.IsPrimaryKey)
                .OrderBy(pair => pair.column.PrimaryKeyOrdinal > 0
                    ? pair.column.PrimaryKeyOrdinal
                    : int.MaxValue)
                .ThenBy(pair => pair.index)
                .Select(pair => pair.column)
                .ToList();
    }

    public enum PgFindingSeverity
    {
        Info,
        Warning,
        Blocker
    }

    /// <summary>ملاحظة تدقيق واحدة بكود ثابت قابل للمتابعة.</summary>
    public sealed record PgAuditFinding(
        PgFindingSeverity Severity,
        string Code,
        string Table,
        string? Column,
        string Message,
        string Recommendation);

    /// <summary>خريطة نوع عمود: من تخزين SQLite إلى PostgreSQL.</summary>
    public sealed record PgColumnMapping(
        string Table,
        string Column,
        string? SourceStoreType,
        string PostgresType);

    public sealed record PgAuditResult(
        IReadOnlyList<PgAuditFinding> Findings,
        IReadOnlyList<PgColumnMapping> Mappings)
    {
        public int Blockers => Findings.Count(
            f => f.Severity == PgFindingSeverity.Blocker);

        public int Warnings => Findings.Count(
            f => f.Severity == PgFindingSeverity.Warning);

        /// <summary>جاهز للترحيل = لا موانع؛ التحذيرات قرارات معلنة.</summary>
        public bool IsReady => Blockers == 0;
    }

    public static class PostgresModelAudit
    {
        // كلمات محجوزة شائعة في PostgreSQL تحتاج اقتباسًا أو إعادة تسمية.
        private static readonly HashSet<string> ReservedNames =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "user", "order", "group", "table", "select",
                "where", "check", "column", "primary", "references"
            };

        /// <summary>تدقيق نموذج كامل من أوصاف DTO فقط.</summary>
        public static PgAuditResult Audit(
            IReadOnlyList<PgTableDescriptor> tables)
        {
            ArgumentNullException.ThrowIfNull(tables);

            var findings = new List<PgAuditFinding>();
            var mappings = new List<PgColumnMapping>();

            var seenTables = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var table in tables)
            {
                if (string.IsNullOrWhiteSpace(table.Name))
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-TABLE-NAME", table.Name ?? string.Empty, null,
                        "جدول بلا اسم في الوصف.",
                        "أكمل وصف النموذج قبل أي خطة ترحيل."));
                    continue;
                }

                if (!seenTables.Add(table.Name))
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-TABLE-DUPLICATE", table.Name, null,
                        "اسم الجدول مكرر في الوصف (المقارنة بلا حساسية " +
                        "لحالة الأحرف كما يطوي PostgreSQL الأسماء).",
                        "وحّد الوصف: جدول واحد لكل اسم."));
                }

                if (ReservedNames.Contains(table.Name))
                {
                    findings.Add(Finding(PgFindingSeverity.Warning,
                        "PG-NAME-RESERVED", table.Name, null,
                        "اسم الجدول كلمة محجوزة في PostgreSQL.",
                        "أعد التسمية (مثل app_users) أو اقتبس الاسم " +
                        "في كل استعلام بلا استثناء."));
                }

                AuditTable(table, findings, mappings);
            }

            return new PgAuditResult(findings, mappings);
        }

        /// <summary>نوع PostgreSQL المقترح لعمود واحد.</summary>
        public static string RecommendPostgresType(
            PgColumnDescriptor column)
        {
            ArgumentNullException.ThrowIfNull(column);

            // عمود Version من نوع byte[] (أسلوب rowversion) لا مقابل
            // له في PostgreSQL: البديل xmin النظامي أو bigint يُزاد.
            if (column.IsConcurrencyToken &&
                column.ClrKind == PgClrKind.Bytes)
                return "xid (xmin)";

            return column.ClrKind switch
            {
                PgClrKind.Boolean => "boolean",
                PgClrKind.Int32 => column.IsIdentity
                    ? "integer GENERATED BY DEFAULT AS IDENTITY"
                    : "integer",
                PgClrKind.Int64 => column.IsIdentity
                    ? "bigint GENERATED BY DEFAULT AS IDENTITY"
                    : "bigint",
                PgClrKind.EnumInt32 => "integer",
                PgClrKind.Decimal => DecimalType(column),
                PgClrKind.Double => "double precision",
                PgClrKind.Single => "real",
                PgClrKind.Text => column.MaxLength is > 0
                    ? $"varchar({column.MaxLength.Value})"
                    : "text",
                PgClrKind.DateTime => column.DateSemantics switch
                {
                    PgDateSemantics.UtcInstant =>
                        "timestamp with time zone",
                    PgDateSemantics.CalendarDate => "date",
                    _ => "timestamp without time zone"
                },
                PgClrKind.DateTimeOffset =>
                    "timestamp with time zone",
                PgClrKind.DateOnly => "date",
                PgClrKind.TimeOnly => "time without time zone",
                PgClrKind.Guid => "uuid",
                PgClrKind.Bytes => "bytea",
                _ => "unknown"
            };
        }

        private static string DecimalType(PgColumnDescriptor column)
        {
            var precision = column.Precision ?? 18;
            var scale = column.Scale ?? (column.IsMoney ? 2 : 4);
            return $"numeric({precision},{scale})";
        }

        private static void AuditTable(
            PgTableDescriptor table,
            List<PgAuditFinding> findings,
            List<PgColumnMapping> mappings)
        {
            var seenColumns = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var column in table.Columns)
            {
                if (string.IsNullOrWhiteSpace(column.Name) ||
                    !seenColumns.Add(column.Name))
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-COLUMN-DUPLICATE", table.Name, column.Name,
                        "عمود بلا اسم أو مكرر داخل الجدول.",
                        "أصلح الوصف قبل الترحيل."));
                    continue;
                }

                mappings.Add(new PgColumnMapping(
                    table.Name, column.Name, column.StoreType,
                    RecommendPostgresType(column)));
                AuditColumn(table, column, findings);
            }

            AuditPrimaryKey(table, findings);
            AuditVersion(table, findings);
            AuditUniques(table, findings);
        }

        private static void AuditColumn(
            PgTableDescriptor table,
            PgColumnDescriptor column,
            List<PgAuditFinding> findings)
        {
            var affinity = SqliteAffinity(column.StoreType);
            var isFloatClr = column.ClrKind is
                PgClrKind.Double or PgClrKind.Single;
            var isFloatStore = affinity == "REAL";

            if (column.ClrKind == PgClrKind.Unknown)
            {
                findings.Add(Finding(PgFindingSeverity.Blocker,
                    "PG-TYPE-UNKNOWN", table.Name, column.Name,
                    "نوع CLR غير معروف فلا نوع PostgreSQL مقابل له.",
                    "حدّد نوع العمود في الوصف صراحة."));
                return;
            }

            // --- REAL / double ---
            if (column.IsMoney && (isFloatClr || isFloatStore))
            {
                findings.Add(Finding(PgFindingSeverity.Blocker,
                    "PG-REAL-MONEY", table.Name, column.Name,
                    "عمود فلوس مخزّن/مقروء كـ REAL/double: تقريب " +
                    "ثنائي صامت في المبالغ لا يصلح أساسًا للترحيل.",
                    $"حوّله إلى {DecimalType(column)} وراجع القيم " +
                    "الحالية وتقريبها قبل النسخ، لا أثناءه."));
            }
            else if (column.ClrKind == PgClrKind.Decimal && isFloatStore)
            {
                findings.Add(Finding(PgFindingSeverity.Blocker,
                    "PG-DECIMAL-REAL", table.Name, column.Name,
                    "decimal في التطبيق لكن التخزين REAL: الدقة " +
                    "ضائعة أصلًا في المصدر.",
                    "قرّر تقريب القيم الحالية إلى numeric معلن " +
                    "ووثّق فرق التقريب في المطابقة."));
            }
            else if (isFloatClr)
            {
                findings.Add(Finding(PgFindingSeverity.Warning,
                    "PG-DOUBLE", table.Name, column.Name,
                    "double/float لغير الفلوس (قياس/نسبة غالبًا): " +
                    "يبقى تقريبًا ثنائيًا في PostgreSQL أيضًا.",
                    "أكّد أن التفاوت مقبول لهذا العمود، أو حوّله " +
                    "إلى numeric بدقة معلنة."));
            }

            if (column.ClrKind == PgClrKind.Decimal)
            {
                if (affinity == "TEXT")
                {
                    findings.Add(Finding(PgFindingSeverity.Info,
                        "PG-DECIMAL-TEXT", table.Name, column.Name,
                        "decimal مخزّن TEXT في SQLite (سلوك EF " +
                        "الافتراضي): التحويل إلى numeric تحليل نصي.",
                        "قبل النسخ: عدّ القيم غير القابلة للتحليل " +
                        "بثقافة ثابتة (InvariantCulture) وارفض " +
                        "الترحيل لو وُجدت، لا تحوّلها صفرًا."));
                }

                if (affinity == "NUMERIC")
                {
                    // decimal(p,s)/NUMERIC المعلن في SQLite ألفته
                    // NUMERIC: نص EF العشري يتحول INTEGER/REAL
                    // عند الحفظ (typeof=real مثبت تجريبيًا)،
                    // فالدقة ضائعة في المصدر رغم اسم decimal —
                    // لا يمر كأنه numeric مضبوط.
                    findings.Add(Finding(
                        column.IsMoney
                            ? PgFindingSeverity.Blocker
                            : PgFindingSeverity.Warning,
                        "PG-DECIMAL-NUMERIC-AFFINITY",
                        table.Name, column.Name,
                        "decimal معلن decimal(p,s)/NUMERIC في " +
                        "SQLite: ألفة NUMERIC تخزّنه REAL " +
                        "فعليًا، فالقيم الحالية عائمة الأصل.",
                        "قرّر تقريب القيم الحالية إلى numeric " +
                        "معلن ووثّق فرق التقريب في المطابقة، " +
                        "أو حوّل التخزين إلى TEXT في SQLite " +
                        "أولًا ثم انسخ."));
                }

                if (column.IsMoney && column.Precision is null)
                {
                    findings.Add(Finding(PgFindingSeverity.Warning,
                        "PG-DECIMAL-NO-PRECISION", table.Name,
                        column.Name,
                        "عمود فلوس بلا precision/scale معلنة؛ " +
                        "الافتراض numeric(18,2).",
                        "اعتمد الدقة صراحة في الوصف قبل إنشاء " +
                        "المخطط حتى لا تُقصّ مبالغ كبيرة صامتًا."));
                }
            }

            // --- التواريخ ---
            var isDateClr = column.ClrKind is PgClrKind.DateTime
                or PgClrKind.DateTimeOffset or PgClrKind.DateOnly;
            if (isDateClr && affinity is "INTEGER" or "REAL")
            {
                findings.Add(Finding(PgFindingSeverity.Blocker,
                    "PG-DATE-NUMERIC-STORE", table.Name, column.Name,
                    "تاريخ مخزّن رقمًا (ticks/Unix/Julian؟): " +
                    "المرجع والوحدة غير معلومين من الوصف.",
                    "وثّق المرجع والوحدة والمنطقة الزمنية، ثم " +
                    "حوّل بمعادلة معلنة واختبر حدودًا معروفة."));
            }
            else if (column.ClrKind == PgClrKind.DateTime)
            {
                switch (column.DateSemantics)
                {
                    case PgDateSemantics.Unknown:
                    case PgDateSemantics.None:
                        findings.Add(Finding(
                            PgFindingSeverity.Warning,
                            "PG-DATE-UNKNOWN", table.Name, column.Name,
                            "DateTime بلا دلالة معلنة: لا يُعرف هل هو " +
                            "لحظة UTC أم وقت محلي أم تاريخ تقويمي.",
                            "أعلن الدلالة في الوصف؛ الاختيار يحسم " +
                            "timestamptz/timestamp/date وخطأه " +
                            "يزحزح كل التواريخ بصمت."));
                        break;
                    case PgDateSemantics.CalendarDate:
                        findings.Add(Finding(
                            PgFindingSeverity.Warning,
                            "PG-DATE-CALENDAR", table.Name, column.Name,
                            "تاريخ تقويمي محمول في DateTime: أي جزء " +
                            "وقت غير صفري سيضيع عند التحويل إلى date.",
                            "عدّ الصفوف ذات الوقت غير الصفري قبل " +
                            "النسخ وقرّر مصيرها."));
                        break;
                    case PgDateSemantics.UtcInstant
                        when affinity == "TEXT":
                        findings.Add(Finding(
                            PgFindingSeverity.Info,
                            "PG-DATE-UTC-TEXT", table.Name, column.Name,
                            "لحظة UTC مخزّنة TEXT: التحويل إلى " +
                            "timestamptz يفترض أن كل النصوص UTC فعلًا.",
                            "عيّن عيّنة وتحقق من الصيغة وغياب أي " +
                            "إزاحة محلية قبل النسخ."));
                        break;
                }
            }

            // --- تحويلات تحتاج فحص قيم قبل النسخ ---
            if (column.ClrKind == PgClrKind.Boolean &&
                affinity == "INTEGER")
            {
                findings.Add(Finding(PgFindingSeverity.Info,
                    "PG-BOOL-INTEGER", table.Name, column.Name,
                    "boolean مخزّن INTEGER: PostgreSQL boolean " +
                    "لا يقبل إلا true/false.",
                    "عدّ القيم خارج {0,1} قبل النسخ وارفضها."));
            }

            if (column.ClrKind == PgClrKind.Guid &&
                affinity == "TEXT")
            {
                findings.Add(Finding(PgFindingSeverity.Info,
                    "PG-GUID-TEXT", table.Name, column.Name,
                    "Guid مخزّن TEXT: التحويل إلى uuid تحليل نصي.",
                    "عدّ النصوص غير الصالحة كـ Guid قبل النسخ."));
            }
        }

        private static void AuditPrimaryKey(
            PgTableDescriptor table, List<PgAuditFinding> findings)
        {
            var pk = table.Columns.Where(c => c.IsPrimaryKey).ToList();
            if (pk.Count == 0)
            {
                findings.Add(Finding(PgFindingSeverity.Blocker,
                    "PG-PK-MISSING", table.Name, null,
                    "جدول بلا مفتاح أساسي: لا مطابقة صفّية ولا " +
                    "upsert ولا تكرار آمن عند إعادة النسخ.",
                    "أضف مفتاحًا أساسيًا (أو قيدًا فريدًا معلنًا " +
                    "كمفتاح بديل) قبل الترحيل."));
                return;
            }

            foreach (var column in pk)
            {
                if (column.IsNullable)
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-PK-NULLABLE", table.Name, column.Name,
                        "عمود مفتاح أساسي قابل لـ NULL في الوصف.",
                        "اجعله NOT NULL وتحقق من غياب NULL فعليًا."));
                }

                if (column.ClrKind is PgClrKind.Double
                    or PgClrKind.Single)
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-PK-FLOAT", table.Name, column.Name,
                        "مفتاح أساسي عائم: المساواة الثنائية لا " +
                        "تصلح هوية صف.",
                        "استبدله بمفتاح صحيح/نصي قبل الترحيل."));
                }
                else if (column.ClrKind is not (PgClrKind.Int32
                             or PgClrKind.Int64 or PgClrKind.Text
                             or PgClrKind.Guid))
                {
                    // الناسخ يرقّم مفتاحيًا على صحيح/نص/Guid فقط
                    // (مفردًا أو مركبًا)؛ غيرها لا ترتيب قانوني
                    // متفق عليه بين SQLite وPostgreSQL.
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-PK-KIND", table.Name, column.Name,
                        $"مفتاح أساسي من نوع {column.ClrKind} لا " +
                        "يدعمه ترقيم النسخ المفتاحي.",
                        "استخدم مفتاحًا صحيحًا/نصيًا/Guid " +
                        "(مفردًا أو مركبًا) قبل الترحيل."));
                }

                if (column.ClrKind == PgClrKind.Text
                    && !string.IsNullOrWhiteSpace(column.Collation)
                    && !string.Equals(column.Collation, "BINARY",
                        StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-PK-COLLATION", table.Name, column.Name,
                        $"مفتاح نصي بـ Collation «{column.Collation}»: " +
                        "ترتيبه ومساواته يختلفان بين SQLite " +
                        "وPostgreSQL فينكسر الترقيم المفتاحي.",
                        "اجعله BINARY أو بدّل المفتاح قبل الترحيل."));
                }

                if (column.IsIdentity
                    && (pk.Count != 1
                        || column.ClrKind is not (PgClrKind.Int32
                            or PgClrKind.Int64)))
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-PK-IDENTITY", table.Name, column.Name,
                        "هوية مولّدة (identity) على مفتاح غير " +
                        "عددي مفرد؛ لا sequence يقابلها.",
                        "الهوية لمفتاح عددي واحد فقط، وبقية " +
                        "المفاتيح قيم صريحة محفوظة كما هي."));
                }
            }
        }

        private static void AuditVersion(
            PgTableDescriptor table, List<PgAuditFinding> findings)
        {
            var tokens = table.Columns
                .Where(c => c.IsConcurrencyToken).ToList();

            if (tokens.Count == 0)
            {
                if (table.IsMutable)
                {
                    findings.Add(Finding(PgFindingSeverity.Warning,
                        "PG-VERSION-MISSING", table.Name, null,
                        "جدول قابل للتعديل بلا عمود Version/تزامن: " +
                        "تعديلان متزامنان في PostgreSQL سيدهس " +
                        "أحدهما الآخر صامتًا.",
                        "اعتمد xmin النظامي كرمز تزامن في EF " +
                        "Npgsql، أو عمود bigint version يُزاد مع " +
                        "كل تعديل (تطبيقًا أو trigger)."));
                }

                return;
            }

            if (tokens.Count > 1)
            {
                findings.Add(Finding(PgFindingSeverity.Warning,
                    "PG-VERSION-MULTIPLE", table.Name, null,
                    "أكثر من عمود تزامن في الجدول الواحد.",
                    "اعتمد عمودًا واحدًا مصدرًا للحقيقة وأزل " +
                    "صفة التزامن عن الباقي."));
            }

            foreach (var token in tokens)
            {
                if (token.ClrKind == PgClrKind.Bytes)
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-VERSION-BYTES", table.Name, token.Name,
                        "Version من نوع byte[] (rowversion): لا " +
                        "مقابل له في PostgreSQL، وbytea لن يتزايد " +
                        "تلقائيًا.",
                        "بدّله بـ xmin (xid) أو bigint version " +
                        "يُزاد صراحة، وعدّل مقارنات التزامن تبعًا."));
                }
                else if (token.ClrKind is not (PgClrKind.Int32
                             or PgClrKind.Int64))
                {
                    findings.Add(Finding(PgFindingSeverity.Warning,
                        "PG-VERSION-TYPE", table.Name, token.Name,
                        "رمز تزامن من نوع غير صحيح (تاريخ/Guid " +
                        "غالبًا): دقة المقارنة وترتيبها هشّان.",
                        "فضّل bigint متزايدًا أو xmin."));
                }

                if (token.IsNullable)
                {
                    findings.Add(Finding(PgFindingSeverity.Warning,
                        "PG-VERSION-NULLABLE", table.Name, token.Name,
                        "عمود Version قابل لـ NULL: مقارنة التزامن " +
                        "مع NULL لا تنجح أبدًا.",
                        "اجعله NOT NULL بقيمة ابتدائية معلنة."));
                }
            }
        }

        private static void AuditUniques(
            PgTableDescriptor table, List<PgAuditFinding> findings)
        {
            var byName = table.Columns
                .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(),
                    StringComparer.OrdinalIgnoreCase);
            var pkSet = ColumnSetKey(table.Columns
                .Where(c => c.IsPrimaryKey).Select(c => c.Name));
            var seenSets = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var unique in table.Uniques)
            {
                if (unique.Columns.Count == 0)
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-UNIQUE-EMPTY", table.Name, null,
                        $"القيد الفريد {unique.Name} بلا أعمدة.",
                        "أصلح الوصف قبل الترحيل."));
                    continue;
                }

                if (unique.Columns.Distinct(
                        StringComparer.OrdinalIgnoreCase).Count()
                    != unique.Columns.Count)
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-UNIQUE-DUP-COLUMN", table.Name, null,
                        $"القيد الفريد {unique.Name} يكرر عمودًا.",
                        "أزل التكرار من الوصف."));
                }

                var missing = unique.Columns
                    .Where(c => !byName.ContainsKey(c)).ToList();
                if (missing.Count > 0)
                {
                    findings.Add(Finding(PgFindingSeverity.Blocker,
                        "PG-UNIQUE-MISSING-COLUMN", table.Name, null,
                        $"القيد الفريد {unique.Name} يشير لأعمدة " +
                        $"غير موجودة: {string.Join("، ", missing)}.",
                        "طابق الوصف مع النموذج الحقيقي قبل " +
                        "إنشاء أي قيد."));
                    continue;
                }

                var setKey = ColumnSetKey(unique.Columns);
                if (setKey == pkSet || !seenSets.Add(setKey))
                {
                    findings.Add(Finding(PgFindingSeverity.Warning,
                        "PG-UNIQUE-DUPLICATE", table.Name, null,
                        $"القيد الفريد {unique.Name} يكرر مجموعة " +
                        "أعمدة مقيدة أصلًا (مفتاح أساسي أو قيد آخر).",
                        "احذف القيد الزائد؛ فهرس بلا فائدة يبطئ " +
                        "الكتابة فقط."));
                }

                var columns = unique.Columns
                    .Select(c => byName[c]).ToList();

                if (columns.Any(c => c.IsNullable))
                {
                    if (unique.NullsNotDistinct)
                    {
                        findings.Add(Finding(PgFindingSeverity.Info,
                            "PG-UNIQUE-NULLS-NOT-DISTINCT",
                            table.Name, null,
                            $"القيد {unique.Name} يريد NULL واحدة: " +
                            "يتطلب PostgreSQL 15+ ‏NULLS NOT DISTINCT.",
                            "ثبّت إصدار الخادم 15+ في خطة الترحيل " +
                            "أو بدّله بفهرس جزئي."));
                    }
                    else
                    {
                        findings.Add(Finding(PgFindingSeverity.Warning,
                            "PG-UNIQUE-NULLABLE", table.Name, null,
                            $"القيد الفريد {unique.Name} على عمود " +
                            "قابل لـ NULL: في SQLite وPostgreSQL " +
                            "معًا NULLs متميزة فيتكرر NULL بحرية.",
                            "إن كان العمل يريد NULL واحدة فأعلن " +
                            "NullsNotDistinct (PG15+) أو فهرسًا " +
                            "جزئيًا؛ وإن كان التكرار مقصودًا وثّقه."));
                    }
                }

                if (columns.Any(c => string.Equals(
                        c.Collation, "NOCASE",
                        StringComparison.OrdinalIgnoreCase)))
                {
                    findings.Add(Finding(PgFindingSeverity.Warning,
                        "PG-UNIQUE-NOCASE", table.Name, null,
                        $"القيد الفريد {unique.Name} يعتمد Collation " +
                        "‏NOCASE في SQLite؛ مقارنة PostgreSQL " +
                        "النصية حساسة لحالة الأحرف افتراضيًا.",
                        "استخدم citext أو فهرس تعبير lower(...) " +
                        "حتى لا تدخل قيم مكررة بحالة مختلفة."));
                }

                if (columns.Any(c => c.ClrKind is PgClrKind.Double
                        or PgClrKind.Single))
                {
                    findings.Add(Finding(PgFindingSeverity.Warning,
                        "PG-UNIQUE-FLOAT", table.Name, null,
                        $"القيد الفريد {unique.Name} على عمود عائم: " +
                        "المساواة الثنائية هشّة.",
                        "حوّل العمود إلى numeric أو أخرجه من القيد."));
                }
            }
        }

        private static string ColumnSetKey(IEnumerable<string> columns) =>
            string.Join("|", columns
                .Select(c => c.ToUpperInvariant())
                .OrderBy(c => c, StringComparer.Ordinal));

        /// <summary>ألفة SQLite من النوع المعلن (قواعد SQLite نفسها).</summary>
        internal static string? SqliteAffinity(string? storeType)
        {
            if (string.IsNullOrWhiteSpace(storeType))
                return null;

            var type = storeType.Trim().ToUpperInvariant();
            if (type.Contains("INT")) return "INTEGER";
            if (type.Contains("CHAR") || type.Contains("CLOB") ||
                type.Contains("TEXT"))
                return "TEXT";
            if (type.Contains("BLOB")) return "BLOB";
            if (type.Contains("REAL") || type.Contains("FLOA") ||
                type.Contains("DOUB"))
                return "REAL";
            return "NUMERIC";
        }

        private static PgAuditFinding Finding(
            PgFindingSeverity severity, string code, string table,
            string? column, string message, string recommendation) =>
            new(severity, code, table, column, message, recommendation);
    }
}
