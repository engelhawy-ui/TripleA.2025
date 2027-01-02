
// أنواع خطة الحفظ نُقلت حرفيًا من Plan4PersistencePlan.cs (تقسيم ملف عملاق، خطة 4 مهمة 79).
namespace SimpleAccountingAppNew.Services.Plan4.Persistence
{
    /// <summary>مجالات الأساسات السبعة، والمشترك للترقيم والتدقيق.</summary>
    public enum Plan4Module
    {
        Gl,
        OwnersUnion,
        Crm,
        Eta,
        Hr,
        SiteControl,
        Finance,
        Common
    }

    /// <summary>أنواع أعمدة محايدة للمزوّد تُترجم عند الترحيل.</summary>
    public enum Plan4ColumnType
    {
        BigInteger,
        Integer,
        /// <summary>فلوس: decimal(18,2) — قرشان تمامًا.</summary>
        DecimalMoney,
        /// <summary>نسبة مئوية 0..100: decimal(9,4).</summary>
        DecimalPercent,
        /// <summary>كسر 0..1 (نصاب/أغلبية): decimal(9,6).</summary>
        DecimalFraction,
        /// <summary>كمية (ساعات/أيام/وزن تصويتي): decimal(18,3).</summary>
        DecimalQuantity,
        Text,
        LargeText,
        Boolean,
        Date,
        TimestampUtc,
        Guid
    }

    public enum Plan4DeleteBehavior
    {
        /// <summary>الأصل في كل ما له أثر مالي/تدقيقي.</summary>
        Restrict,
        /// <summary>للأبناء المملوكين ملكية كاملة للمسودة/الأب.</summary>
        Cascade,
        SetNull
    }

    /// <summary>عمود واحد باسمه ونوعه وقابليته للفراغ وطوله إن نصيًا.</summary>
    public sealed record Plan4Column(
        string Name,
        Plan4ColumnType Type,
        bool IsNullable = false,
        int? MaxLength = null,
        bool IsIdentity = false,
        string? Note = null)
    {
        /// <summary>نوع التخزين المقترح في SQLite عند الترحيل.</summary>
        public string SqliteStoreType => Type switch
        {
            Plan4ColumnType.BigInteger => "INTEGER",
            Plan4ColumnType.Integer => "INTEGER",
            // EF Core يخزّن decimal في SQLite نصًا حفاظًا على الدقة.
            Plan4ColumnType.DecimalMoney => "TEXT",
            Plan4ColumnType.DecimalPercent => "TEXT",
            Plan4ColumnType.DecimalFraction => "TEXT",
            Plan4ColumnType.DecimalQuantity => "TEXT",
            Plan4ColumnType.Text => "TEXT",
            Plan4ColumnType.LargeText => "TEXT",
            Plan4ColumnType.Boolean => "INTEGER",
            Plan4ColumnType.Date => "TEXT",
            Plan4ColumnType.TimestampUtc => "TEXT",
            Plan4ColumnType.Guid => "TEXT",
            _ => "TEXT"
        };

        /// <summary>نوع التخزين المقترح في PostgreSQL إن رُحّل إليه.</summary>
        public string PostgresStoreType => Type switch
        {
            Plan4ColumnType.BigInteger => "bigint",
            Plan4ColumnType.Integer => "integer",
            Plan4ColumnType.DecimalMoney => "numeric(18,2)",
            Plan4ColumnType.DecimalPercent => "numeric(9,4)",
            Plan4ColumnType.DecimalFraction => "numeric(9,6)",
            Plan4ColumnType.DecimalQuantity => "numeric(18,3)",
            Plan4ColumnType.Text => MaxLength is { } length
                ? $"varchar({length})" : "text",
            Plan4ColumnType.LargeText => "text",
            Plan4ColumnType.Boolean => "boolean",
            Plan4ColumnType.Date => "date",
            Plan4ColumnType.TimestampUtc => "timestamptz",
            Plan4ColumnType.Guid => "uuid",
            _ => "text"
        };
    }

    /// <summary>
    /// مفتاح خارجي. إن كان <see cref="ExternalTarget"/> غير فارغ
    /// فالهدف جدول قائم خارج الخطة (الشركات) والمفتاح مؤجل
    /// الإنشاء حتى يُؤكَّد الاسم الفعلي؛ وإن كان فارغًا فالهدف
    /// جدول داخل الخطة يجب أن يوجد فيها.
    /// </summary>
    public sealed record Plan4ForeignKey(
        string Name,
        IReadOnlyList<string> Columns,
        string? ReferencedTable,
        IReadOnlyList<string> ReferencedColumns,
        Plan4DeleteBehavior OnDelete = Plan4DeleteBehavior.Restrict,
        string? ExternalTarget = null)
    {
        public bool IsDeferredExternal => ExternalTarget is not null;
    }

    /// <summary>فهرس أو قيد فريد، بفلتر اختياري (للمفاتيح الاختيارية).</summary>
    public sealed record Plan4Index(
        string Name,
        IReadOnlyList<string> Columns,
        bool IsUnique = false,
        string? Filter = null);

    /// <summary>قيد فحص على مستوى الصف الواحد بتعبير محايد للمزوّد.</summary>
    public sealed record Plan4CheckConstraint(
        string Name,
        string Expression);

    /// <summary>تعريف جدول كامل: أعمدة ومفتاح أساسي ومفاتيح وفهارس وقيود.</summary>
    public sealed record Plan4Table(
        string Name,
        Plan4Module Module,
        string PurposeAr,
        string SourceFoundation,
        IReadOnlyList<Plan4Column> Columns,
        IReadOnlyList<string> PrimaryKey,
        IReadOnlyList<Plan4ForeignKey> ForeignKeys,
        IReadOnlyList<Plan4Index> Indexes,
        IReadOnlyList<Plan4CheckConstraint> Checks,
        string? Notes = null)
    {
        public Plan4Column? Column(string name) =>
            Columns.FirstOrDefault(c =>
                string.Equals(c.Name, name, StringComparison.Ordinal));
    }

    /// <summary>
    /// خطة كاملة قابلة للتحقق البنيوي ولحساب ترتيب إنشاء
    /// طوبولوجي (الآباء قبل الأبناء، والمفتاح الذاتي لا يكسر
    /// الترتيب، والخارجي المؤجل لا يدخل فيه).
    /// </summary>
    public sealed record Plan4PersistencePlanDefinition(
        IReadOnlyList<Plan4Table> Tables)
    {
        public Plan4Table? Table(string name) =>
            Tables.FirstOrDefault(t =>
                string.Equals(t.Name, name, StringComparison.Ordinal));

        public IReadOnlyList<Plan4Table> OfModule(Plan4Module module) =>
            Tables.Where(t => t.Module == module).ToList();

        /// <summary>أخطاء بنيوية بالعربية؛ فارغة إن كانت الخطة سليمة.</summary>
        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();
            if (Tables.Count == 0)
                errors.Add("خطة قاعدة البيانات فارغة.");

            foreach (var module in new[]
                     {
                         Plan4Module.Gl, Plan4Module.OwnersUnion,
                         Plan4Module.Crm, Plan4Module.Eta,
                         Plan4Module.Hr, Plan4Module.SiteControl,
                         Plan4Module.Finance
                     })
                if (OfModule(module).Count == 0)
                    errors.Add($"لا جداول لمجال الأساس {module}.");

            foreach (var duplicate in Tables
                         .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                         .Where(g => g.Count() > 1))
                errors.Add($"اسم جدول مكرر: {duplicate.Key}.");

            var byName = new Dictionary<string, Plan4Table>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var table in Tables)
                if (!string.IsNullOrWhiteSpace(table.Name) &&
                    !byName.ContainsKey(table.Name))
                    byName[table.Name] = table;

            var indexNames = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var constraintNames = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var table in Tables)
            {
                if (string.IsNullOrWhiteSpace(table.Name) ||
                    !table.Name.StartsWith("Plan4", StringComparison.Ordinal))
                    errors.Add(
                        $"جدول بلا بادئة Plan4: «{table.Name}» — " +
                        "البادئة تمنع الاصطدام بالجداول القائمة.");
                if (table.Columns.Count == 0)
                    errors.Add($"الجدول {table.Name} بلا أعمدة.");

                foreach (var duplicate in table.Columns
                             .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                             .Where(g => g.Count() > 1))
                    errors.Add(
                        $"عمود مكرر {duplicate.Key} في {table.Name}.");

                foreach (var column in table.Columns)
                {
                    if (column.Type == Plan4ColumnType.Text &&
                        column.MaxLength is null or <= 0)
                        errors.Add(
                            $"العمود النصي {table.Name}.{column.Name} " +
                            "بلا طول أقصى مصرّح.");
                    if (column.IsIdentity &&
                        (table.PrimaryKey.Count != 1 ||
                         table.PrimaryKey[0] != column.Name ||
                         column.Type is not (Plan4ColumnType.BigInteger
                             or Plan4ColumnType.Integer)))
                        errors.Add(
                            $"هوية {table.Name}.{column.Name} يجب أن " +
                            "تكون المفتاح الأساسي الرقمي الوحيد.");
                }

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
                    if (!constraintNames.Add(foreignKey.Name))
                        errors.Add(
                            $"اسم قيد مكرر: {foreignKey.Name}.");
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
                    {
                        if (foreignKey.OnDelete ==
                            Plan4DeleteBehavior.Cascade)
                            errors.Add(
                                $"المفتاح الخارجي المؤجل " +
                                $"{foreignKey.Name} لا يكون Cascade " +
                                "إلى جدول قائم.");
                        continue;
                    }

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
                    if (!indexNames.Add(index.Name))
                        errors.Add($"اسم فهرس مكرر: {index.Name}.");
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
                    if (!constraintNames.Add(check.Name))
                        errors.Add($"اسم قيد مكرر: {check.Name}.");
                    if (string.IsNullOrWhiteSpace(check.Expression))
                        errors.Add(
                            $"قيد الفحص {check.Name} في {table.Name} " +
                            "بلا تعبير.");
                }
            }

            if (!TryGetCreationOrder(out _, out var orderErrors))
                // أخطاء الترتيب قد تكرر ما سُجّل أعلاه حرفيًا
                // (اسم جدول مكرر مثلًا) فلا تُضاعف في الناتج.
                errors.AddRange(orderErrors.Where(
                    e => !errors.Contains(e)));
            return errors;
        }

        /// <summary>
        /// ترتيب إنشاء طوبولوجي بكسر تعادل بترتيب التعريف.
        /// المفتاح الذاتي (أب الحساب/عكس القيد/أصل الإشعار)
        /// يُنشأ مع جدوله فلا يمنع الترتيب، والخارجي المؤجل
        /// (الشركات) خارج الخطة فلا يمنعه أيضًا.
        /// اسم جدول مكرر (ولو باختلاف حالة الأحرف) أو فارغ
        /// يكسر قاموس التبعيات نفسه، فيُكشف أولًا ويُرجع
        /// <c>false</c> مع خطأ صريح بدل رمي استثناء من
        /// بناء القاموس.
        /// </summary>
        public bool TryGetCreationOrder(
            out IReadOnlyList<Plan4Table> order,
            out IReadOnlyList<string> errors)
        {
            var problems = new List<string>();
            foreach (var table in Tables)
                if (string.IsNullOrWhiteSpace(table.Name))
                    problems.Add("جدول بلا اسم (اسم فارغ).");
            foreach (var duplicate in Tables
                         .Where(t => !string.IsNullOrWhiteSpace(t.Name))
                         .GroupBy(t => t.Name,
                             StringComparer.OrdinalIgnoreCase)
                         .Where(g => g.Count() > 1))
                problems.Add($"اسم جدول مكرر: {duplicate.Key}.");
            if (problems.Count > 0)
            {
                order = Array.Empty<Plan4Table>();
                errors = problems;
                return false;
            }

            var byName = new Dictionary<string, Plan4Table>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var table in Tables)
                if (!byName.ContainsKey(table.Name))
                    byName[table.Name] = table;

            var dependencies = Tables.ToDictionary(
                t => t.Name,
                t => new HashSet<string>(
                    t.ForeignKeys
                        .Where(fk => !fk.IsDeferredExternal &&
                                     fk.ReferencedTable is not null &&
                                     !string.Equals(fk.ReferencedTable,
                                         t.Name,
                                         StringComparison.OrdinalIgnoreCase) &&
                                     byName.ContainsKey(fk.ReferencedTable))
                        .Select(fk => byName[fk.ReferencedTable!].Name),
                    StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);

            var placed = new List<Plan4Table>();
            var placedNames = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var remaining = Tables.ToList();
            while (remaining.Count > 0)
            {
                var ready = remaining
                    .Where(t => dependencies[t.Name].All(placedNames.Contains))
                    .ToList();
                if (ready.Count == 0)
                {
                    problems.Add(
                        "دورة مفاتيح خارجية بين الجداول: " +
                        string.Join("، ", remaining.Select(t => t.Name)) +
                        ". اكسر الدورة بمفتاح مؤجل الإنشاء أو " +
                        "إعادة تصميم قبل أي ترحيل.");
                    break;
                }
                foreach (var table in ready)
                {
                    placed.Add(table);
                    placedNames.Add(table.Name);
                    remaining.Remove(table);
                }
            }

            order = problems.Count == 0 ? placed : Array.Empty<Plan4Table>();
            errors = problems;
            return problems.Count == 0;
        }
    }
}
