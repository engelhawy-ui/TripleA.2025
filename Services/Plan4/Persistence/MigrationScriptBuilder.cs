using System.Globalization;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Persistence
{
    /// <summary>لهجة SQL التي يُولَّد لها سكربت إنشاء جداول Plan4.</summary>
    public enum Plan4SqlDialect
    {
        Sqlite,
        Postgres
    }

    /// <summary>
    /// خيارات توليد السكربت النصي.
    /// <paramref name="IfNotExists"/> يجعل إعادة التشغيل تتخطى
    /// الموجود كما هو (لا يكشف اختلاف مخطط قائم عن الخطة)،
    /// والأصل إيقافه حتى يفشل التشغيل بصوت عالٍ إن وُجد جدول.
    /// <paramref name="WrapInTransaction"/> يلف السكربت في معاملة
    /// واحدة: إما يُنشأ الكل أو لا شيء.
    /// </summary>
    public sealed record Plan4MigrationScriptOptions(
        bool IfNotExists = false,
        bool WrapInTransaction = true);

    /// <summary>
    /// خطة 4 — مولّد سكربت ترحيل نصي: يحوّل خطة الحفظ
    /// (<see cref="Plan4PersistencePlanDefinition"/>) إلى SQL إنشاء
    /// جداول Plan4 لSQLite أو PostgreSQL، بترتيب الإنشاء
    /// الطوبولوجي للخطة (الآباء قبل الأبناء).
    ///
    /// حدود صارمة:
    /// - توليد نص فقط: لا تنفيذ، ولا اتصال بقاعدة بيانات، ولا
    ///   Migration، ولا لمس AppDbContext أو أي بيانات حية. تشغيل
    ///   السكربت قرار لاحق منفصل بعد مراجعته.
    /// - إضافي صرف: جداول Plan4 جديدة فقط، بلا تعديل أو حذف
    ///   لأي جدول قائم.
    /// - المفاتيح الخارجية المؤجلة لجداول قائمة خارج الخطة
    ///   (الشركات) لا تُنشأ ولا يُخترع لها اسم: تُذكر تعليقًا
    ///   بعد جدولها حتى يُؤكَّد الاسم والعمود الفعليان.
    /// - أنواع الأعمدة من الخطة نفسها
    ///   (<see cref="Plan4Column.SqliteStoreType"/> /
    ///   <see cref="Plan4Column.PostgresStoreType"/>) حتى لا
    ///   تتفرع حقيقتان.
    ///
    /// ترجمة تعبيرات قيود الفحص وفلاتر الفهارس (المكتوبة بصيغة
    /// محايدة: مقارنات وAND/OR/NOT وIS NULL وجمع/طرح):
    /// - المعرّفات قد تأتي مقتبسة بعلامتي اقتباس مزدوجتين كما
    ///   تكتبها الخطة («"IsControl"»)، مع هروب الاقتباس الداخلي
    ///   بمضاعفته («"Odd""Col"» هو العمود Odd"Col). الاقتباس
    ///   غير المنتهي أو الفارغ خطأ صريح. المعرّف المقتبس ليس
    ///   كلمة مفتاحية أبدًا («"AND"» عمود لا عامل)، ويُبحث عنه
    ///   في أعمدة الجدول بمطابقة Ordinal دقيقة لحالة الأحرف،
    ///   بينما يبقى البحث عن غير المقتبس غير حسّاس للحالة.
    /// - البوليان العاري بلا مقارنة («"IsControl"» وحده أو
    ///   «NOT "IsCancelled"») يُطبَّع إلى مقارنة صريحة في كل
    ///   موضع منطقي (طرف AND/OR، وداخل NOT، وأعلى التعبير):
    ///   «= 1»/«= 0» في SQLite و«= true»/«= false» في
    ///   PostgreSQL، فلا يعتمد الناتج على الصدق الضمني للهجة.
    /// - PostgreSQL: البوليان الأصلي لا يقارَن بـ 1/0، فتُترجم
    ///   «IsControl = 1» إلى «"IsControl" = true». العشري
    ///   numeric أصلي دقيق فتبقى المقارنات كما هي.
    /// - SQLite: العشري TEXT (دقة EF Core)، والمقارنة النصية
    ///   خاطئة ('0.00' &gt; 0 و'99.5' &lt;= 100 كلاهما يكذب)،
    ///   وCAST AS NUMERIC تقريبي يكسر مساواة المجاميع
    ///   (0.10 + 0.20 ≠ 0.30). لذا يُترجم كل مرجع عشري إلى عدد
    ///   صحيح بمقياس ثابت (قروش للفلوس، وهكذا) بتحويل نصي
    ///   دقيق، وتُحاذى المقارنات والجمع/الطرح على أكبر مقياس.
    ///   المقياس الكلي ≤ 18 رقمًا فيبقى داخل int64، ومجاميع
    ///   الخطة القليلة الحدود لا تتجاوزه.
    /// - SQLite أيضًا: قيود صيغة مولّدة تحرس ما لا يفرضه نوع
    ///   التخزين: طول النص، والبوليان 0/1، وصيغة العشري
    ///   ودقته ومقياسه، وصيغة التاريخ/الطابع ISO، وصيغة Guid.
    /// - تعبير فيه ما لا يُترجم بدقة (ضرب/قسمة/نص حرفي/عمود
    ///   غير موجود) يوقف التوليد بخطأ صريح بدل إصدار SQL
    ///   خاطئ بصمت.
    /// </summary>
    public static class Plan4MigrationScriptBuilder
    {
        public static string BuildSqlite(
            Plan4PersistencePlanDefinition? plan = null,
            Plan4MigrationScriptOptions? options = null) =>
            Build(plan ?? Plan4PersistencePlan.Current,
                Plan4SqlDialect.Sqlite, options);

        public static string BuildPostgres(
            Plan4PersistencePlanDefinition? plan = null,
            Plan4MigrationScriptOptions? options = null) =>
            Build(plan ?? Plan4PersistencePlan.Current,
                Plan4SqlDialect.Postgres, options);

        public static string Build(
            Plan4PersistencePlanDefinition plan,
            Plan4SqlDialect dialect,
            Plan4MigrationScriptOptions? options = null)
        {
            if (plan is null)
                throw new ArgumentNullException(nameof(plan));
            options ??= new Plan4MigrationScriptOptions();

            ValidatePlan(plan, dialect);
            // التحقق أعلاه ضمن نجاح الترتيب؛ الفشل هنا مستحيل عمليًا.
            if (!plan.TryGetCreationOrder(out var order, out var errors))
                throw new InvalidOperationException(
                    "لا يمكن توليد سكربت ترحيل Plan4: " +
                    string.Join("؛ ", errors));

            var deferredCount = order.Sum(t =>
                t.ForeignKeys.Count(fk => fk.IsDeferredExternal));
            var sql = new StringBuilder();
            AppendHeader(sql, dialect, options, order.Count,
                deferredCount);

            if (dialect == Plan4SqlDialect.Sqlite)
                Line(sql, "PRAGMA foreign_keys = ON;");
            if (options.WrapInTransaction)
                Line(sql, "BEGIN;");
            Line(sql);

            foreach (var table in order)
            {
                AppendTable(sql, table, dialect, options);
                Line(sql);
            }

            if (options.WrapInTransaction)
                Line(sql, "COMMIT;");
            return sql.ToString();
        }

        // ---------- الترويسة والجداول ----------

        private static void AppendHeader(
            StringBuilder sql, Plan4SqlDialect dialect,
            Plan4MigrationScriptOptions options, int tableCount,
            int deferredCount)
        {
            var dialectAr = dialect == Plan4SqlDialect.Sqlite
                ? "SQLite" : "PostgreSQL";
            Line(sql, $"-- خطة 4 — سكربت إنشاء جداول Plan4 ({dialectAr})");
            Line(sql, "-- نص مولّد للمراجعة فقط — لا يُنفَّذ تلقائيًا " +
                      "ولا يمس أي قاعدة بيانات.");
            Line(sql, $"-- المصدر: خطة حفظ Plan4 ({tableCount} جدولًا) " +
                      "بترتيب إنشاء طوبولوجي (الآباء قبل الأبناء).");
            Line(sql, "-- إضافي صرف: جداول Plan4 جديدة فقط؛ لا تعديل " +
                      "ولا حذف لأي جدول قائم.");
            Line(sql, $"-- مفاتيح خارجية مؤجلة لجداول قائمة خارج الخطة: " +
                      $"{deferredCount} — تُذكر تعليقًا بعد جداولها " +
                      "ولا تُنشأ حتى تأكيد الاسم الفعلي.");
            if (options.IfNotExists)
                Line(sql, "-- تحذير: IF NOT EXISTS يتخطى الموجود كما هو؛ " +
                          "لا يكشف اختلاف مخطط قائم عن الخطة.");
            if (options.WrapInTransaction)
                Line(sql, "-- ملفوف في معاملة واحدة: إما يُنشأ الكل " +
                          "أو لا شيء.");
            if (dialect == Plan4SqlDialect.Sqlite)
            {
                Line(sql, "-- SQLite: العشري TEXT كما في الخطة؛ قيود " +
                          "الفحص تُترجم لمقارنات أعداد صحيحة بمقياس " +
                          "ثابت بلا CAST تقريبي، مع قيود صيغة مولّدة " +
                          "تفرض الطول والبوليان 0/1 ودقة العشري " +
                          "وصيغة التاريخ/الطابع/Guid.");
                Line(sql, "-- PRAGMA foreign_keys إعداد اتصال في " +
                          "SQLite: يجب تفعيله على كل اتصال لاحق أيضًا.");
            }
            else
            {
                Line(sql, "-- PostgreSQL: أنواع أصلية (numeric/boolean/" +
                          "timestamptz/uuid)؛ مقارنات البوليان = 1/0 " +
                          "والبوليان العاري في الخطة يُترجمان إلى " +
                          "= true/false صريحة.");
                Line(sql, "-- الهوية GENERATED BY DEFAULT تسمح بإدخال " +
                          "معرّفات صريحة عند ترحيل بيانات لاحق.");
            }
            Line(sql);
        }

        private static void AppendTable(
            StringBuilder sql, Plan4Table table,
            Plan4SqlDialect dialect, Plan4MigrationScriptOptions options)
        {
            Line(sql, $"-- {table.Module} — {Comment(table.PurposeAr)} " +
                      $"(المصدر: {Comment(table.SourceFoundation)})");

            var definitions = new List<string>();
            foreach (var column in table.Columns)
                definitions.Add("    " + ColumnDefinition(
                    table, column, dialect));

            var sqliteIdentity = dialect == Plan4SqlDialect.Sqlite &&
                table.Columns.Any(c => c.IsIdentity);
            if (!sqliteIdentity)
                definitions.Add(
                    $"    CONSTRAINT {Quote(PrimaryKeyName(table))} " +
                    $"PRIMARY KEY ({QuoteList(table.PrimaryKey)})");

            foreach (var foreignKey in table.ForeignKeys
                         .Where(fk => !fk.IsDeferredExternal))
                definitions.Add(
                    $"    CONSTRAINT {Quote(foreignKey.Name)} " +
                    $"FOREIGN KEY ({QuoteList(foreignKey.Columns)}) " +
                    $"REFERENCES {Quote(foreignKey.ReferencedTable!)} " +
                    $"({QuoteList(foreignKey.ReferencedColumns)}) " +
                    $"ON DELETE {DeleteAction(foreignKey.OnDelete)}");

            foreach (var check in table.Checks)
                definitions.Add(
                    $"    CONSTRAINT {Quote(check.Name)} CHECK " +
                    $"({Translate(table, check.Expression, dialect, check.Name)})");

            if (dialect == Plan4SqlDialect.Sqlite)
                foreach (var column in table.Columns)
                    foreach (var generated in
                             GeneratedSqliteChecks(table, column))
                        definitions.Add("    " + generated);

            var ifNotExists = options.IfNotExists ? "IF NOT EXISTS " : "";
            Line(sql, $"CREATE TABLE {ifNotExists}{Quote(table.Name)} (");
            Line(sql, string.Join(",\n", definitions));
            Line(sql, ");");

            foreach (var foreignKey in table.ForeignKeys
                         .Where(fk => fk.IsDeferredExternal))
                Line(sql,
                    $"-- مؤجل ولا يُنشأ هنا: CONSTRAINT " +
                    $"{Quote(foreignKey.Name)} FOREIGN KEY " +
                    $"({QuoteList(foreignKey.Columns)}) REFERENCES " +
                    $"<{Comment(foreignKey.ExternalTarget!)}> " +
                    $"({QuoteList(foreignKey.ReferencedColumns)}) " +
                    $"ON DELETE {DeleteAction(foreignKey.OnDelete)} — " +
                    "يُفعَّل فقط بعد تأكيد اسم الجدول والعمود الفعليين.");

            foreach (var index in table.Indexes)
            {
                var unique = index.IsUnique ? "UNIQUE " : "";
                var filter = index.Filter is null
                    ? ""
                    : " WHERE " + Translate(
                        table, index.Filter, dialect, index.Name);
                Line(sql,
                    $"CREATE {unique}INDEX {ifNotExists}" +
                    $"{Quote(index.Name)} ON {Quote(table.Name)} " +
                    $"({QuoteList(index.Columns)}){filter};");
            }
        }

        private static string ColumnDefinition(
            Plan4Table table, Plan4Column column, Plan4SqlDialect dialect)
        {
            var type = dialect == Plan4SqlDialect.Sqlite
                ? column.SqliteStoreType
                : column.PostgresStoreType;
            var definition = $"{Quote(column.Name)} {type}";
            if (column.IsIdentity)
            {
                definition += dialect == Plan4SqlDialect.Sqlite
                    ? $" NOT NULL CONSTRAINT " +
                      $"{Quote(PrimaryKeyName(table))} " +
                      "PRIMARY KEY AUTOINCREMENT"
                    : " GENERATED BY DEFAULT AS IDENTITY NOT NULL";
                return definition;
            }
            definition += column.IsNullable ? " NULL" : " NOT NULL";
            return definition;
        }

        private static string PrimaryKeyName(Plan4Table table) =>
            $"PK_{table.Name}";

        private static string DeleteAction(Plan4DeleteBehavior behavior) =>
            behavior switch
            {
                Plan4DeleteBehavior.Cascade => "CASCADE",
                Plan4DeleteBehavior.SetNull => "SET NULL",
                _ => "RESTRICT"
            };

        // ---------- قيود صيغة مولّدة لSQLite ----------

        private static IEnumerable<string> GeneratedSqliteChecks(
            Plan4Table table, Plan4Column column)
        {
            var q = Quote(column.Name);
            string Constraint(string suffix, string expression) =>
                $"CONSTRAINT {Quote(GeneratedCheckName(table, column, suffix))} " +
                $"CHECK ({expression})";

            switch (column.Type)
            {
                case Plan4ColumnType.Text when column.MaxLength is { } max:
                    yield return Constraint("MaxLength",
                        $"length({q}) <= {max}");
                    break;

                case Plan4ColumnType.Boolean:
                    yield return Constraint("Boolean01",
                        $"{q} IN (0, 1)");
                    break;

                case Plan4ColumnType.DecimalMoney:
                case Plan4ColumnType.DecimalPercent:
                case Plan4ColumnType.DecimalFraction:
                case Plan4ColumnType.DecimalQuantity:
                {
                    var (precision, scale) = DecimalShape(column);
                    var integerDigits = precision - scale;
                    yield return Constraint("DecimalFormat",
                        $"{q} IS NULL OR (({q} GLOB '[0-9]*' OR " +
                        $"{q} GLOB '-[0-9]*') AND " +
                        $"{q} NOT GLOB '*[^0-9.-]*' AND " +
                        $"{q} NOT GLOB '?*-*' AND " +
                        $"{q} NOT GLOB '*.*.*' AND " +
                        $"(instr({q}, '.') = 0 OR " +
                        $"(length(substr({q}, instr({q}, '.') + 1)) " +
                        $"BETWEEN 1 AND {scale})) AND " +
                        $"length(CASE WHEN instr({q}, '.') > 0 THEN " +
                        $"substr({q}, 1, instr({q}, '.') - 1) ELSE {q} END) " +
                        $"- ({q} LIKE '-%') <= {integerDigits})");
                    break;
                }

                case Plan4ColumnType.Date:
                    yield return Constraint("DateFormat",
                        $"{q} IS NULL OR ({q} GLOB " +
                        "'[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]' " +
                        $"AND CAST(substr({q}, 6, 2) AS INTEGER) " +
                        "BETWEEN 1 AND 12 " +
                        $"AND CAST(substr({q}, 9, 2) AS INTEGER) " +
                        "BETWEEN 1 AND 31)");
                    break;

                case Plan4ColumnType.TimestampUtc:
                    yield return Constraint("TimestampFormat",
                        $"{q} IS NULL OR ({q} GLOB " +
                        "'[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] " +
                        "[0-9][0-9]:[0-9][0-9]:[0-9][0-9]*' " +
                        $"AND CAST(substr({q}, 6, 2) AS INTEGER) " +
                        "BETWEEN 1 AND 12 " +
                        $"AND CAST(substr({q}, 9, 2) AS INTEGER) " +
                        "BETWEEN 1 AND 31 " +
                        $"AND CAST(substr({q}, 12, 2) AS INTEGER) <= 23 " +
                        $"AND CAST(substr({q}, 15, 2) AS INTEGER) <= 59 " +
                        $"AND CAST(substr({q}, 18, 2) AS INTEGER) <= 59)");
                    break;

                case Plan4ColumnType.Guid:
                {
                    var hex = "[0-9a-fA-F]";
                    var pattern =
                        string.Concat(Enumerable.Repeat(hex, 8)) + "-" +
                        string.Concat(Enumerable.Repeat(hex, 4)) + "-" +
                        string.Concat(Enumerable.Repeat(hex, 4)) + "-" +
                        string.Concat(Enumerable.Repeat(hex, 4)) + "-" +
                        string.Concat(Enumerable.Repeat(hex, 12));
                    yield return Constraint("GuidFormat",
                        $"{q} IS NULL OR {q} GLOB '{pattern}'");
                    break;
                }
            }
        }

        private static string GeneratedCheckName(
            Plan4Table table, Plan4Column column, string suffix) =>
            $"CK_{table.Name}_{column.Name}_{suffix}";

        /// <summary>
        /// الدقة والمقياس من نوع PostgreSQL في الخطة نفسها
        /// (numeric(18,2) مثلًا) حتى لا تتفرع حقيقتان.
        /// </summary>
        private static (int Precision, int Scale) DecimalShape(
            Plan4Column column)
        {
            var type = column.PostgresStoreType;
            var open = type.IndexOf('(');
            var comma = type.IndexOf(',');
            var close = type.IndexOf(')');
            if (open < 0 || comma < 0 || close < 0 ||
                !int.TryParse(type.Substring(open + 1, comma - open - 1),
                    NumberStyles.None, CultureInfo.InvariantCulture,
                    out var precision) ||
                !int.TryParse(type.Substring(comma + 1, close - comma - 1),
                    NumberStyles.None, CultureInfo.InvariantCulture,
                    out var scale))
                throw new InvalidOperationException(
                    $"نوع عشري بلا دقة/مقياس مصرّح في الخطة: " +
                    $"{column.Name} ({type}).");
            return (precision, scale);
        }

        private static bool IsDecimal(Plan4ColumnType type) =>
            type is Plan4ColumnType.DecimalMoney
                or Plan4ColumnType.DecimalPercent
                or Plan4ColumnType.DecimalFraction
                or Plan4ColumnType.DecimalQuantity;

        // ---------- تحقق بنيوي قبل التوليد ----------

        private static void ValidatePlan(
            Plan4PersistencePlanDefinition plan, Plan4SqlDialect dialect)
        {
            var errors = new List<string>();
            if (plan.Tables.Count == 0)
                errors.Add("خطة قاعدة البيانات فارغة.");

            foreach (var duplicate in plan.Tables
                         .GroupBy(t => t.Name,
                             StringComparer.OrdinalIgnoreCase)
                         .Where(g => g.Count() > 1))
                errors.Add($"اسم جدول مكرر: {duplicate.Key}.");

            var byName = new Dictionary<string, Plan4Table>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var table in plan.Tables)
                if (!string.IsNullOrWhiteSpace(table.Name) &&
                    !byName.ContainsKey(table.Name))
                    byName[table.Name] = table;

            var names = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            void RegisterName(string? name, string kind, string tableName)
            {
                if (string.IsNullOrWhiteSpace(name))
                    errors.Add($"{kind} بلا اسم في {tableName}.");
                else if (!names.Add(name))
                    errors.Add($"اسم {kind} مكرر: {name}.");
            }

            foreach (var table in plan.Tables)
            {
                if (string.IsNullOrWhiteSpace(table.Name))
                    errors.Add("جدول بلا اسم.");
                if (table.Columns.Count == 0)
                    errors.Add($"الجدول {table.Name} بلا أعمدة.");
                foreach (var duplicate in table.Columns
                             .GroupBy(c => c.Name,
                                 StringComparer.OrdinalIgnoreCase)
                             .Where(g => g.Count() > 1))
                    errors.Add(
                        $"عمود مكرر {duplicate.Key} في {table.Name}.");
                foreach (var column in table.Columns)
                {
                    if (string.IsNullOrWhiteSpace(column.Name))
                        errors.Add($"عمود بلا اسم في {table.Name}.");
                    if (column.MaxLength is <= 0)
                        errors.Add(
                            $"طول أقصى غير صالح في " +
                            $"{table.Name}.{column.Name}.");
                    if (column.IsIdentity &&
                        (table.PrimaryKey.Count != 1 ||
                         table.PrimaryKey[0] != column.Name ||
                         column.Type is not (Plan4ColumnType.BigInteger
                             or Plan4ColumnType.Integer)))
                        errors.Add(
                            $"هوية {table.Name}.{column.Name} يجب أن " +
                            "تكون المفتاح الأساسي الرقمي الوحيد.");
                }

                RegisterName(PrimaryKeyName(table), "مفتاح أساسي",
                    table.Name);
                if (table.PrimaryKey.Count == 0)
                    errors.Add($"الجدول {table.Name} بلا مفتاح أساسي.");
                foreach (var keyColumn in table.PrimaryKey)
                {
                    var column = table.Column(keyColumn);
                    if (column is null)
                        errors.Add(
                            $"مفتاح {table.Name} الأساسي يشير لعمود " +
                            $"غير موجود: {keyColumn}.");
                    else if (column.IsNullable)
                        errors.Add(
                            $"عمود المفتاح الأساسي {table.Name}." +
                            $"{keyColumn} قابل للفراغ.");
                }

                foreach (var foreignKey in table.ForeignKeys)
                {
                    RegisterName(foreignKey.Name, "قيد", table.Name);
                    if (foreignKey.Columns.Count == 0 ||
                        foreignKey.Columns.Count !=
                            foreignKey.ReferencedColumns.Count)
                        errors.Add(
                            $"المفتاح الخارجي {foreignKey.Name} في " +
                            $"{table.Name}: عدد أعمدته لا يطابق الهدف.");
                    foreach (var columnName in foreignKey.Columns)
                    {
                        var column = table.Column(columnName);
                        if (column is null)
                            errors.Add(
                                $"المفتاح الخارجي {foreignKey.Name} " +
                                $"يشير لعمود غير موجود في {table.Name}: " +
                                $"{columnName}.");
                        else if (foreignKey.OnDelete ==
                                     Plan4DeleteBehavior.SetNull &&
                                 !column.IsNullable)
                            errors.Add(
                                $"المفتاح الخارجي {foreignKey.Name}: " +
                                "SetNull على عمود غير قابل للفراغ " +
                                $"{table.Name}.{columnName}.");
                    }
                    if (foreignKey.IsDeferredExternal)
                        continue;
                    if (foreignKey.ReferencedTable is null ||
                        !byName.TryGetValue(foreignKey.ReferencedTable,
                            out var referenced))
                    {
                        errors.Add(
                            $"المفتاح الخارجي {foreignKey.Name} في " +
                            $"{table.Name} يشير لجدول غير موجود في " +
                            $"الخطة: {foreignKey.ReferencedTable}.");
                        continue;
                    }
                    foreach (var referencedColumn in
                             foreignKey.ReferencedColumns)
                        if (referenced.Column(referencedColumn) is null)
                            errors.Add(
                                $"المفتاح الخارجي {foreignKey.Name} " +
                                $"يشير لعمود غير موجود في " +
                                $"{referenced.Name}: {referencedColumn}.");
                }

                foreach (var index in table.Indexes)
                {
                    RegisterName(index.Name, "فهرس", table.Name);
                    if (index.Columns.Count == 0)
                        errors.Add(
                            $"الفهرس {index.Name} في {table.Name} بلا أعمدة.");
                    foreach (var columnName in index.Columns)
                        if (table.Column(columnName) is null)
                            errors.Add(
                                $"الفهرس {index.Name} يشير لعمود غير " +
                                $"موجود في {table.Name}: {columnName}.");
                }

                foreach (var check in table.Checks)
                {
                    RegisterName(check.Name, "قيد", table.Name);
                    if (string.IsNullOrWhiteSpace(check.Expression))
                        errors.Add(
                            $"قيد الفحص {check.Name} في {table.Name} " +
                            "بلا تعبير.");
                }

                if (dialect == Plan4SqlDialect.Sqlite)
                    foreach (var column in table.Columns)
                        foreach (var suffix in
                                 GeneratedSqliteCheckSuffixes(column))
                            RegisterName(
                                GeneratedCheckName(table, column, suffix),
                                "قيد مولّد", table.Name);
            }

            // الترتيب يُفحص فقط على خطة بلا أخطاء أخرى: أسماء
            // مكررة مثلًا تكسر قاموس التبعيات نفسه.
            if (errors.Count == 0 &&
                !plan.TryGetCreationOrder(out _, out var orderErrors))
                errors.AddRange(orderErrors);

            if (errors.Count > 0)
                throw new InvalidOperationException(
                    "لا يمكن توليد سكربت ترحيل Plan4: " +
                    string.Join("؛ ", errors));
        }

        private static IEnumerable<string> GeneratedSqliteCheckSuffixes(
            Plan4Column column)
        {
            switch (column.Type)
            {
                case Plan4ColumnType.Text when column.MaxLength is not null:
                    yield return "MaxLength";
                    break;
                case Plan4ColumnType.Boolean:
                    yield return "Boolean01";
                    break;
                case Plan4ColumnType.DecimalMoney:
                case Plan4ColumnType.DecimalPercent:
                case Plan4ColumnType.DecimalFraction:
                case Plan4ColumnType.DecimalQuantity:
                    yield return "DecimalFormat";
                    break;
                case Plan4ColumnType.Date:
                    yield return "DateFormat";
                    break;
                case Plan4ColumnType.TimestampUtc:
                    yield return "TimestampFormat";
                    break;
                case Plan4ColumnType.Guid:
                    yield return "GuidFormat";
                    break;
            }
        }

        // ---------- أدوات نصية ----------

        private static string Quote(string identifier) =>
            "\"" + identifier.Replace("\"", "\"\"") + "\"";

        private static string QuoteList(IReadOnlyList<string> identifiers) =>
            string.Join(", ", identifiers.Select(Quote));

        private static string Comment(string text) =>
            text.Replace('\r', ' ').Replace('\n', ' ');

        private static void Line(StringBuilder sql, string text = "") =>
            sql.Append(text).Append('\n');

        // ---------- ترجمة التعبيرات ----------

        private static string Translate(
            Plan4Table table, string expression,
            Plan4SqlDialect dialect, string contextName)
        {
            try
            {
                var node = new ExpressionParser(table, expression).Parse();
                // أعلى التعبير موضع منطقي: بوليان عارٍ وحده
                // («"IsControl"» فلترًا) يُطبَّع إلى مقارنة
                // صريحة، وغير المنطقي أصلًا يُرفض.
                return NormalizeLogical(node.Render(dialect), dialect).Sql;
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidOperationException(
                    $"تعبير {contextName} في {table.Name} لا يُترجم " +
                    $"بدقة إلى {dialect}: {ex.Message} " +
                    $"التعبير: {expression}", ex);
            }
        }

        private readonly struct Rendered
        {
            public Rendered(string sql, int? scale = null,
                bool isBoolean = false, bool isLogical = false,
                string? literalDigits = null)
            {
                Sql = sql;
                Scale = scale;
                IsBoolean = isBoolean;
                IsLogical = isLogical;
                LiteralDigits = literalDigits;
            }

            public string Sql { get; }
            /// <summary>مقياس عشري للعدد؛ فارغ لغير الرقمي.</summary>
            public int? Scale { get; }
            public bool IsBoolean { get; }
            public bool IsLogical { get; }
            /// <summary>أرقام حرفي عددي بلا نقطة، لمحاذاة المقياس.</summary>
            public string? LiteralDigits { get; }
        }

        /// <summary>
        /// تطبيع قيمة في موضع منطقي (طرف AND/OR، أو داخل NOT
        /// عند <paramref name="negated"/>، أو أعلى التعبير):
        /// البوليان العاري يصبح مقارنة صريحة — «= 1» و«NOT»ه
        /// «= 0» في SQLite، و«= true»/«= false» في PostgreSQL —
        /// والمنطقي المركّب يبقى كما هو (أو يُنفى بـNOT)،
        /// وأي قيمة أخرى (رقمية/نصية) خطأ صريح.
        /// </summary>
        private static Rendered NormalizeLogical(
            Rendered rendered, Plan4SqlDialect dialect,
            bool negated = false)
        {
            if (rendered.IsBoolean)
            {
                var truth = dialect == Plan4SqlDialect.Postgres
                    ? negated ? "false" : "true"
                    : negated ? "0" : "1";
                return new Rendered(
                    $"({rendered.Sql} = {truth})", isLogical: true);
            }
            if (!rendered.IsLogical)
                throw new InvalidOperationException(
                    "قيمة ليست منطقية/بوليانية في موضع منطقي.");
            return negated
                ? new Rendered($"(NOT {rendered.Sql})",
                    isLogical: true)
                : rendered;
        }

        private abstract class Node
        {
            public abstract Rendered Render(Plan4SqlDialect dialect);
            public virtual string RenderPlain(Plan4SqlDialect dialect) =>
                Render(dialect).Sql;
        }

        private sealed class ColumnNode : Node
        {
            private readonly Plan4Column _column;
            public ColumnNode(Plan4Column column) => _column = column;

            public override string RenderPlain(Plan4SqlDialect dialect) =>
                Quote(_column.Name);

            public override Rendered Render(Plan4SqlDialect dialect)
            {
                var q = Quote(_column.Name);
                if (_column.Type == Plan4ColumnType.Boolean)
                    return new Rendered(q, isBoolean: true);
                if (IsDecimal(_column.Type))
                {
                    var scale = DecimalShape(_column).Scale;
                    return dialect == Plan4SqlDialect.Sqlite
                        ? new Rendered(ScaledSqlite(q, scale), scale)
                        // numeric أصلي دقيق: لا محاذاة مقياس.
                        : new Rendered(q, 0);
                }
                if (_column.Type is Plan4ColumnType.BigInteger
                        or Plan4ColumnType.Integer)
                    return new Rendered(q, 0);
                return new Rendered(q);
            }

            /// <summary>
            /// عدد صحيح بمقياس ثابت من نص عشري قانوني (صيغة
            /// يفرضها قيد DecimalFormat المولّد): إشارة ×
            /// (جزء صحيح + كسر مكمَّل بأصفار حتى المقياس).
            /// </summary>
            private static string ScaledSqlite(string q, int scale)
            {
                var zeros = new string('0', scale);
                return $"(CASE WHEN {q} LIKE '-%' THEN -1 ELSE 1 END * " +
                       $"CAST(CASE WHEN instr({q}, '.') > 0 THEN " +
                       $"replace(substr({q}, 1, instr({q}, '.') - 1), " +
                       $"'-', '') || substr(substr({q}, " +
                       $"instr({q}, '.') + 1) || '{zeros}', 1, {scale}) " +
                       $"ELSE replace({q}, '-', '') || '{zeros}' END " +
                       "AS INTEGER))";
            }
        }

        private sealed class LiteralNode : Node
        {
            private readonly string _text;
            public LiteralNode(string text) => _text = text;

            public override Rendered Render(Plan4SqlDialect dialect)
            {
                if (dialect == Plan4SqlDialect.Postgres)
                    return new Rendered(_text, 0,
                        literalDigits: Digits());
                var dot = _text.IndexOf('.');
                var scale = dot < 0 ? 0 : _text.Length - dot - 1;
                return new Rendered(Digits(), scale,
                    literalDigits: Digits());
            }

            private string Digits() => _text.Replace(".", "");
        }

        private sealed class UnaryNode : Node
        {
            private readonly string _operator;
            private readonly Node _inner;
            public UnaryNode(string op, Node inner)
            {
                _operator = op;
                _inner = inner;
            }

            public override Rendered Render(Plan4SqlDialect dialect)
            {
                var inner = _inner.Render(dialect);
                if (_operator == "NOT")
                    // NOT بوليان عارٍ تُطبَّع إلى «= 0»/«= false»
                    // لا «NOT "col"» اعتمادًا على صدق اللهجة.
                    return NormalizeLogical(inner, dialect,
                        negated: true);
                if (inner.Scale is null)
                    throw new InvalidOperationException(
                        "سالب أحادي على قيمة غير رقمية.");
                return new Rendered($"(-{inner.Sql})", inner.Scale);
            }
        }

        private sealed class BinaryNode : Node
        {
            private readonly string _operator;
            private readonly Node _left;
            private readonly Node _right;

            public BinaryNode(string op, Node left, Node right)
            {
                _operator = op;
                _left = left;
                _right = right;
            }

            public override Rendered Render(Plan4SqlDialect dialect)
            {
                var left = _left.Render(dialect);
                var right = _right.Render(dialect);

                if (_operator is "AND" or "OR")
                {
                    // طرف بوليان عارٍ يُطبَّع إلى «= 1»/«= true».
                    var logicalLeft = NormalizeLogical(left, dialect);
                    var logicalRight = NormalizeLogical(right, dialect);
                    return new Rendered(
                        $"({logicalLeft.Sql} {_operator} " +
                        $"{logicalRight.Sql})",
                        isLogical: true);
                }

                if (_operator is "+" or "-")
                {
                    if (left.Scale is null || right.Scale is null)
                        throw new InvalidOperationException(
                            "جمع/طرح على قيمة غير رقمية.");
                    var scale = Math.Max(left.Scale.Value,
                        right.Scale.Value);
                    return new Rendered(
                        $"({Align(left, scale)} {_operator} " +
                        $"{Align(right, scale)})", scale);
                }

                // مقارنة
                if (left.IsLogical || right.IsLogical)
                    throw new InvalidOperationException(
                        "مقارنة قيمة منطقية مركّبة.");
                if ((left.IsBoolean || right.IsBoolean) &&
                    _operator is not ("=" or "<>" or "!="))
                    throw new InvalidOperationException(
                        "البوليان يُقارَن بالمساواة/عدمها فقط، " +
                        $"لا بـ «{_operator}».");
                // بوليان مقابل حرفي 0/1 كما تكتبه الخطة: PostgreSQL
                // يحوّله إلى true/false، وSQLite يبقيه عددًا صحيحًا.
                if (left.IsBoolean && IsBooleanLiteral(right))
                    right = dialect == Plan4SqlDialect.Postgres
                        ? BooleanLiteral(right)
                        : new Rendered(right.Sql, isBoolean: true);
                else if (right.IsBoolean && IsBooleanLiteral(left))
                    left = dialect == Plan4SqlDialect.Postgres
                        ? BooleanLiteral(left)
                        : new Rendered(left.Sql, isBoolean: true);
                if (left.IsBoolean != right.IsBoolean)
                    throw new InvalidOperationException(
                        "مقارنة بوليان بقيمة ليست بوليانية " +
                        "(عدا الحرفي 0/1).");
                string leftSql, rightSql;
                if (left.Scale is not null && right.Scale is not null)
                {
                    var scale = Math.Max(left.Scale.Value,
                        right.Scale.Value);
                    leftSql = Align(left, scale);
                    rightSql = Align(right, scale);
                }
                else if (left.Scale is null && right.Scale is null)
                {
                    leftSql = left.Sql;
                    rightSql = right.Sql;
                }
                else
                {
                    throw new InvalidOperationException(
                        "مقارنة قيمة رقمية بقيمة غير رقمية.");
                }
                var op = _operator == "!=" ? "<>" : _operator;
                return new Rendered($"({leftSql} {op} {rightSql})",
                    isLogical: true);
            }

            private static bool IsBooleanLiteral(Rendered rendered) =>
                rendered.LiteralDigits is "0" or "1" &&
                rendered.Scale == 0;

            private static Rendered BooleanLiteral(Rendered rendered) =>
                new(rendered.LiteralDigits == "1" ? "true" : "false",
                    isBoolean: true);

            private static string Align(Rendered rendered, int targetScale)
            {
                var difference = targetScale - rendered.Scale!.Value;
                if (difference == 0)
                    return rendered.Sql;
                if (rendered.LiteralDigits is not null)
                    return rendered.LiteralDigits +
                           new string('0', difference);
                return $"({rendered.Sql} * 1" +
                       $"{new string('0', difference)})";
            }
        }

        private sealed class IsNullNode : Node
        {
            private readonly Node _inner;
            private readonly bool _negated;

            public IsNullNode(Node inner, bool negated)
            {
                _inner = inner;
                _negated = negated;
            }

            public override Rendered Render(Plan4SqlDialect dialect) =>
                new($"({_inner.RenderPlain(dialect)} IS " +
                    $"{(_negated ? "NOT " : "")}NULL)",
                    isLogical: true);
        }

        /// <summary>
        /// محلل تعبيرات الخطة المحايدة فقط: أعمدة (مقتبسة
        /// بعلامتي اقتباس مزدوجتين مع هروب «""» أو عارية)
        /// وحرفيات عددية ومقارنات وجمع/طرح وAND/OR/NOT
        /// وIS [NOT] NULL وأقواس. المعرّف المقتبس لا يُقرأ
        /// كلمة مفتاحية أبدًا ويُبحث عنه Ordinal، والاقتباس
        /// غير المنتهي أو الفارغ خطأ صريح. أي شيء آخر
        /// (ضرب/قسمة/نص حرفي/دالة) خطأ صريح أيضًا.
        /// </summary>
        private sealed class ExpressionParser
        {
            private enum TokenKind
            {
                Identifier, Number, Operator,
                LeftParen, RightParen, Plus, Minus
            }

            private readonly record struct Token(
                TokenKind Kind, string Text, bool Quoted = false);

            private readonly Plan4Table _table;
            private readonly List<Token> _tokens;
            private int _position;

            public ExpressionParser(Plan4Table table, string expression)
            {
                _table = table;
                _tokens = Tokenize(expression);
            }

            public Node Parse()
            {
                var node = ParseOr();
                if (_position != _tokens.Count)
                    throw new InvalidOperationException(
                        $"بقايا غير مفهومة عند «{Current.Text}».");
                return node;
            }

            private Token Current => _position < _tokens.Count
                ? _tokens[_position]
                : new Token(TokenKind.Identifier, "<نهاية التعبير>");

            private bool MatchKeyword(string keyword)
            {
                // المقتبس معرّف دائمًا لا كلمة مفتاحية:
                // «"AND"» عمود، و«"NOT"» لا ينفي ما بعده.
                if (_position < _tokens.Count &&
                    _tokens[_position].Kind == TokenKind.Identifier &&
                    !_tokens[_position].Quoted &&
                    string.Equals(_tokens[_position].Text, keyword,
                        StringComparison.OrdinalIgnoreCase))
                {
                    _position++;
                    return true;
                }
                return false;
            }

            private void ExpectKeyword(string keyword)
            {
                if (!MatchKeyword(keyword))
                    throw new InvalidOperationException(
                        $"متوقَّع {keyword} عند «{Current.Text}».");
            }

            private Node ParseOr()
            {
                var left = ParseAnd();
                while (MatchKeyword("OR"))
                    left = new BinaryNode("OR", left, ParseAnd());
                return left;
            }

            private Node ParseAnd()
            {
                var left = ParseNot();
                while (MatchKeyword("AND"))
                    left = new BinaryNode("AND", left, ParseNot());
                return left;
            }

            private Node ParseNot()
            {
                if (MatchKeyword("NOT"))
                    return new UnaryNode("NOT", ParseNot());
                return ParseComparison();
            }

            private Node ParseComparison()
            {
                var left = ParseAdditive();
                if (MatchKeyword("IS"))
                {
                    var negated = MatchKeyword("NOT");
                    ExpectKeyword("NULL");
                    return new IsNullNode(left, negated);
                }
                if (_position < _tokens.Count &&
                    _tokens[_position].Kind == TokenKind.Operator)
                {
                    var op = _tokens[_position++].Text;
                    return new BinaryNode(op, left, ParseAdditive());
                }
                return left;
            }

            private Node ParseAdditive()
            {
                var left = ParseUnary();
                while (_position < _tokens.Count &&
                       _tokens[_position].Kind is TokenKind.Plus
                           or TokenKind.Minus)
                {
                    var op = _tokens[_position++].Kind ==
                             TokenKind.Plus ? "+" : "-";
                    left = new BinaryNode(op, left, ParseUnary());
                }
                return left;
            }

            private Node ParseUnary()
            {
                if (_position < _tokens.Count &&
                    _tokens[_position].Kind == TokenKind.Minus)
                {
                    _position++;
                    return new UnaryNode("-", ParseUnary());
                }
                return ParsePrimary();
            }

            private Node ParsePrimary()
            {
                if (_position >= _tokens.Count)
                    throw new InvalidOperationException(
                        "نهاية تعبير غير متوقعة.");
                var token = _tokens[_position++];
                switch (token.Kind)
                {
                    case TokenKind.LeftParen:
                    {
                        var node = ParseOr();
                        if (_position >= _tokens.Count ||
                            _tokens[_position++].Kind !=
                                TokenKind.RightParen)
                            throw new InvalidOperationException(
                                "قوس إغلاق مفقود.");
                        return node;
                    }
                    case TokenKind.Number:
                        return new LiteralNode(token.Text);
                    case TokenKind.Identifier:
                    {
                        // المقتبس مطابقة Ordinal دقيقة لحالة
                        // الأحرف كما في SQL؛ العاري كما كان
                        // غير حسّاس للحالة.
                        var comparison = token.Quoted
                            ? StringComparison.Ordinal
                            : StringComparison.OrdinalIgnoreCase;
                        var column = _table.Columns.FirstOrDefault(c =>
                            string.Equals(c.Name, token.Text,
                                comparison));
                        if (column is null)
                            throw new InvalidOperationException(
                                $"معرّف ليس عمودًا في {_table.Name}: " +
                                (token.Quoted
                                    ? $"\"{token.Text}\"."
                                    : $"{token.Text}."));
                        return new ColumnNode(column);
                    }
                    default:
                        throw new InvalidOperationException(
                            $"رمز غير متوقع: «{token.Text}».");
                }
            }

            private static List<Token> Tokenize(string expression)
            {
                var tokens = new List<Token>();
                var i = 0;
                while (i < expression.Length)
                {
                    var ch = expression[i];
                    if (char.IsWhiteSpace(ch))
                    {
                        i++;
                        continue;
                    }
                    if (ch == '"')
                    {
                        // معرّف مقتبس: «""» داخله اقتباس مهروب
                        // واحد، واقتباس مفرد يغلقه. لا إغلاق
                        // حتى نهاية التعبير = غير منتهٍ يُرفض،
                        // والفارغ «""» يُرفض أيضًا.
                        i++;
                        var identifier = new StringBuilder();
                        var closed = false;
                        while (i < expression.Length)
                        {
                            if (expression[i] == '"')
                            {
                                if (i + 1 < expression.Length &&
                                    expression[i + 1] == '"')
                                {
                                    identifier.Append('"');
                                    i += 2;
                                    continue;
                                }
                                i++;
                                closed = true;
                                break;
                            }
                            identifier.Append(expression[i++]);
                        }
                        if (!closed)
                            throw new InvalidOperationException(
                                "معرّف مقتبس غير منتهٍ: اقتباس " +
                                "إغلاق مفقود.");
                        if (identifier.Length == 0)
                            throw new InvalidOperationException(
                                "معرّف مقتبس فارغ.");
                        tokens.Add(new Token(TokenKind.Identifier,
                            identifier.ToString(), Quoted: true));
                        continue;
                    }
                    if (char.IsLetter(ch) || ch == '_')
                    {
                        var start = i;
                        while (i < expression.Length &&
                               (char.IsLetterOrDigit(expression[i]) ||
                                expression[i] == '_'))
                            i++;
                        tokens.Add(new Token(TokenKind.Identifier,
                            expression.Substring(start, i - start)));
                        continue;
                    }
                    if (char.IsDigit(ch))
                    {
                        var start = i;
                        while (i < expression.Length &&
                               char.IsDigit(expression[i]))
                            i++;
                        if (i < expression.Length && expression[i] == '.')
                        {
                            i++;
                            if (i >= expression.Length ||
                                !char.IsDigit(expression[i]))
                                throw new InvalidOperationException(
                                    "حرفي عددي ناقص بعد النقطة العشرية.");
                            while (i < expression.Length &&
                                   char.IsDigit(expression[i]))
                                i++;
                        }
                        tokens.Add(new Token(TokenKind.Number,
                            expression.Substring(start, i - start)));
                        continue;
                    }
                    switch (ch)
                    {
                        case '(':
                            tokens.Add(new Token(
                                TokenKind.LeftParen, "("));
                            i++;
                            break;
                        case ')':
                            tokens.Add(new Token(
                                TokenKind.RightParen, ")"));
                            i++;
                            break;
                        case '+':
                            tokens.Add(new Token(TokenKind.Plus, "+"));
                            i++;
                            break;
                        case '-':
                            tokens.Add(new Token(TokenKind.Minus, "-"));
                            i++;
                            break;
                        case '=':
                            tokens.Add(new Token(
                                TokenKind.Operator, "="));
                            i++;
                            break;
                        case '<':
                        case '>':
                        case '!':
                        {
                            var two = i + 1 < expression.Length
                                ? expression.Substring(i, 2)
                                : "";
                            if (two is "<=" or ">=" or "<>" or "!=")
                            {
                                tokens.Add(new Token(
                                    TokenKind.Operator, two));
                                i += 2;
                            }
                            else if (ch is '<' or '>')
                            {
                                tokens.Add(new Token(
                                    TokenKind.Operator, ch.ToString()));
                                i++;
                            }
                            else
                                throw new InvalidOperationException(
                                    "عامل «!» وحده غير مدعوم؛ " +
                                    "المقصود غالبًا «!=».");
                            break;
                        }
                        default:
                            throw new InvalidOperationException(
                                $"حرف غير مدعوم في التعبير: «{ch}» " +
                                "(لا ضرب/قسمة/نصوص حرفية).");
                    }
                }
                return tokens;
            }
        }
    }
}
