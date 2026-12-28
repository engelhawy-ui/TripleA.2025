using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// خطة ترحيل SQLite ← PostgreSQL كخطوات مرتبة قابلة للمراجعة،
    /// مولّدة من أوصاف DTO نفسها التي دقّقها
    /// <see cref="PostgresModelAudit"/>. لا تنفيذ ولا اتصال:
    /// الخطة وثيقة قرار — بواباتها (تدقيق بلا موانع، فحوص قيم،
    /// مطابقة بعد النسخ) شرط قبل أي قطع فعلي. ترتيب الجداول
    /// بتبعيات FK (المُشار إليه قبل المُشير) ودورة FK مجموعة
    /// واحدة تُنسخ على مرحلتين لا خطأ بنيوي، وبكسر تعادل
    /// بترتيب الإدخال حتى تكون الخطة حتمية قابلة للمقارنة.
    /// </summary>

    public enum PgMigrationPhase
    {
        Preflight,
        Schema,
        DataCopy,
        SequenceReset,
        Constraints,
        Validation,
        Cutover
    }

    /// <summary>خطوة واحدة؛ IsGate تعني: فشلها يوقف الخطة كلها.</summary>
    public sealed record PgMigrationStep(
        int Order,
        PgMigrationPhase Phase,
        string? Table,
        string Title,
        string Detail,
        bool IsGate);

    public sealed record PgMigrationPlanOptions(
        int BatchSize = 5000,
        int KeepSourceReadOnlyDays = 14);

    public sealed record PgMigrationPlan(
        IReadOnlyList<PgMigrationStep> Steps,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> TableOrder,
        bool HasAuditBlockers)
    {
        /// <summary>
        /// قابلة للتنفيذ = بلا أخطاء بنيوية (تبعية مجهولة/
        /// تكرار) وبلا موانع تدقيق. الخطوات تُولَّد للمراجعة حتى
        /// مع وجود موانع، لكن التنفيذ ممنوع حتى تُرفع.
        /// </summary>
        public bool IsExecutable =>
            Errors.Count == 0 && !HasAuditBlockers;
    }

    public static class PostgresMigrationPlanner
    {
        public static PgMigrationPlan Build(
            IReadOnlyList<PgTableDescriptor> tables,
            PgAuditResult? audit = null,
            PgMigrationPlanOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(tables);
            options ??= new PgMigrationPlanOptions();
            if (options.BatchSize <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(options), "حجم الدفعة يجب أن يكون موجبًا.");
            if (options.KeepSourceReadOnlyDays < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    "مدة إبقاء المصدر للقراءة لا تكون سالبة.");

            var errors = new List<string>();
            var byName = new Dictionary<string, PgTableDescriptor>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var table in tables)
            {
                if (string.IsNullOrWhiteSpace(table.Name))
                {
                    errors.Add("جدول بلا اسم في الوصف.");
                    continue;
                }

                if (!byName.TryAdd(table.Name, table))
                    errors.Add($"اسم جدول مكرر: {table.Name}.");
            }

            foreach (var table in byName.Values)
            {
                foreach (var dependency in table.Dependencies)
                {
                    if (!byName.ContainsKey(dependency))
                    {
                        errors.Add(
                            $"الجدول {table.Name} يعتمد على جدول " +
                            $"غير موجود في الوصف: {dependency}.");
                    }
                }
            }

            var order = TopologicalOrder(byName);
            // أعمدة FK الدورية التي ستُفرَّغ ثم تُملأ، لتسميتها
            // في خطوة نسخ جدولها بدل وعد عام.
            var nulledByTable = new Dictionary<string,
                IReadOnlyList<string>>(
                StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var copyPlan in PgCopyPlanner.Plan(
                             byName.Values.ToList(),
                             targetDefersForeignKeyChecks: true))
                {
                    if (copyPlan.NullThenUpdateColumns.Count > 0)
                        nulledByTable[copyPlan.Table.Name] =
                            copyPlan.NullThenUpdateColumns;
                }
            }
            catch (ArgumentException ex)
            {
                errors.Add(ex.Message);
            }
            var hasBlockers = audit is { Blockers: > 0 };

            if (errors.Count > 0)
            {
                return new PgMigrationPlan(
                    Array.Empty<PgMigrationStep>(), errors,
                    Array.Empty<string>(), hasBlockers);
            }

            var steps = new List<PgMigrationStep>();
            void Add(PgMigrationPhase phase, string? table,
                string title, string detail, bool isGate = false) =>
                steps.Add(new PgMigrationStep(
                    steps.Count + 1, phase, table, title, detail,
                    isGate));

            // --- ما قبل الطيران ---
            Add(PgMigrationPhase.Preflight, null,
                "بوابة التدقيق",
                audit is null
                    ? "شغّل تدقيق النموذج أولًا؛ لا خطة تنفيذية " +
                      "بلا نتيجة تدقيق."
                    : hasBlockers
                        ? $"التدقيق فيه {audit.Blockers} مانعًا: " +
                          "التنفيذ ممنوع حتى تُرفع كلها."
                        : $"التدقيق بلا موانع " +
                          $"({audit.Warnings} تحذيرًا موثقًا).",
                isGate: true);
            Add(PgMigrationPhase.Preflight, null,
                "نسخة احتياطية وتجميد كتابة",
                "نسخة احتياطية كاملة من SQLite تُتحقق بصمتها، " +
                "ثم تجميد الكتابة طوال النسخ والمطابقة؛ أي كتابة " +
                "أثناء النسخ تُبطل المطابقة.",
                isGate: true);

            foreach (var name in order)
            {
                var table = byName[name];
                foreach (var unique in table.Uniques)
                {
                    Add(PgMigrationPhase.Preflight, name,
                        $"فحص تكرار قبل القيد {unique.Name}",
                        "عدّ المجموعات المكررة على (" +
                        string.Join("، ", unique.Columns) +
                        ") في المصدر؛ أي تكرار يوقف الخطة قبل " +
                        "إنشاء القيد لا بعده.",
                        isGate: true);
                }

                var valueChecks = ValueChecks(table);
                if (valueChecks.Count > 0)
                {
                    Add(PgMigrationPhase.Preflight, name,
                        "فحص قيم قبل التحويل",
                        string.Join("؛ ", valueChecks) +
                        ". أي قيمة فاشلة توقف الخطة وتُصلح من " +
                        "مصدرها، لا تُحوَّل صفرًا/فراغًا صامتًا.",
                        isGate: true);
                }
            }

            // --- المخطط: جداول ومفاتيح أساسية فقط؛ القيود لاحقًا ---
            foreach (var name in order)
            {
                var table = byName[name];
                var columns = string.Join("، ", table.Columns.Select(
                    c => $"{c.Name} " +
                         PostgresModelAudit.RecommendPostgresType(c) +
                         (c.IsNullable ? string.Empty : " NOT NULL")));
                Add(PgMigrationPhase.Schema, name,
                    $"إنشاء جدول {name}",
                    columns +
                    ". المفاتيح الخارجية والقيود الفريدة والفهارس " +
                    "تُنشأ بعد النسخ حتى لا تبطئه ولا تفشل في منتصفه.");
            }

            // --- النسخ بترتيب التبعيات ---
            foreach (var name in order)
            {
                var table = byName[name];
                var conversions = Conversions(table);
                Add(PgMigrationPhase.DataCopy, name,
                    $"نسخ بيانات {name}",
                    $"دفعات من {options.BatchSize} صفًا بقائمة " +
                    "أعمدة صريحة" +
                    (table.Dependencies.Count > 0
                        ? " بعد جداوله المرجعية: " +
                          string.Join("، ", table.Dependencies)
                        : string.Empty) +
                    (conversions.Count > 0
                        ? ". تحويلات: " +
                          string.Join("؛ ", conversions)
                        : ". بلا تحويلات نوعية") +
                    (nulledByTable.TryGetValue(
                         name, out var nulled)
                        ? ". دورة FK: أعمدة (" +
                          string.Join("، ", nulled) +
                          ") تُدخل فارغة في المرحلة الأولى " +
                          "وتُملأ بقيمها الأصلية في الثانية " +
                          "بعد وجود كل الصفوف المُشار إليها"
                        : string.Empty) +
                    ". إعادة تشغيل النسخ لجدول يجب أن تكون آمنة " +
                    "(حذف/إعادة أو upsert بالمفتاح الأساسي).");
            }

            // --- التسلسلات بعد النسخ الصريح للهويات ---
            foreach (var name in order)
            {
                foreach (var column in byName[name].Columns
                             .Where(c => c.IsIdentity))
                {
                    Add(PgMigrationPhase.SequenceReset, name,
                        $"ضبط تسلسل {name}.{column.Name}",
                        "بعد نسخ قيم هوية صريحة: اضبط التسلسل " +
                        "على أكبر قيمة منسوخة (setval) وإلا اصطدم " +
                        "أول إدخال جديد بمفتاح موجود.",
                        isGate: true);
                }
            }

            // --- القيود والفهارس ---
            foreach (var name in order)
            {
                var table = byName[name];
                if (table.Dependencies.Count > 0)
                {
                    Add(PgMigrationPhase.Constraints, name,
                        $"مفاتيح خارجية {name}",
                        "إنشاء المفاتيح الخارجية إلى: " +
                        string.Join("، ", table.Dependencies) +
                        " والتحقق منها على البيانات المنسوخة.",
                        isGate: true);
                }

                foreach (var unique in table.Uniques)
                {
                    Add(PgMigrationPhase.Constraints, name,
                        $"قيد فريد {unique.Name}",
                        "على (" +
                        string.Join("، ", unique.Columns) + ")" +
                        (unique.NullsNotDistinct
                            ? " مع NULLS NOT DISTINCT " +
                              "(يتطلب PostgreSQL 15+)."
                            : " بالافتراضي: NULLs متميزة.") +
                        " فشل الإنشاء يعني تكرارًا فات فحص ما " +
                        "قبل الطيران — توقف وحقق، لا احذف صفوفًا.",
                        isGate: true);
                }
            }

            // --- المطابقة بوابة القطع ---
            foreach (var name in order)
            {
                var table = byName[name];
                var money = table.Columns
                    .Where(c => c.IsMoney)
                    .Select(c => c.Name).ToList();
                Add(PgMigrationPhase.Validation, name,
                    $"مطابقة {name}",
                    "عدد الصفوف مصدرًا وهدفًا" +
                    (money.Count > 0
                        ? "، ومجاميع أعمدة الفلوس (" +
                          string.Join("، ", money) +
                          ") بفرق صفري أو ضمن تفاوت معلن موثق"
                        : string.Empty) +
                    "، وأصغر/أكبر مفتاح، وبصمة محتوى إن توفرت. " +
                    "أي فرق غير مفسَّر يوقف القطع.",
                    isGate: true);
            }

            // --- القطع والرجوع ---
            Add(PgMigrationPhase.Cutover, null,
                "القطع إلى PostgreSQL",
                "تبديل سلسلة الاتصال، تشغيل دخان (دخول، قيد، " +
                "تقرير) على الهدف، ومراقبة أخطاء التزامن " +
                "(Version/xmin) أول أيام التشغيل.");
            Add(PgMigrationPhase.Cutover, null,
                "إبقاء المصدر للرجوع",
                $"SQLite يبقى للقراءة فقط {options.KeepSourceReadOnlyDays} " +
                "يومًا خطةَ رجوع؛ لا يُحذف ولا يُكتب عليه، وأي " +
                "رجوع بعد كتابات جديدة على الهدف قرار منفصل " +
                "بمطابقة عكسية لا مجرد تبديل اتصال.");

            return new PgMigrationPlan(
                steps, errors, order, hasBlockers);
        }

        /// <summary>
        /// ترتيب نسخ بمكوّنات التبعيات المترابطة: المُشار
        /// إليه قبل المُشير، والدورة مجموعة بترتيب إدخالها
        /// تُنسخ على مرحلتين (نفس مخطط الناسخ والمنفذ، فلا
        /// خطة تعد بترتيب وتنفيذ بآخر).
        /// </summary>
        private static List<string> TopologicalOrder(
            Dictionary<string, PgTableDescriptor> byName) =>
            PgCopyPlanner.Order(byName.Values.ToList())
                .Select(t => t.Name)
                .ToList();

        private static List<string> ValueChecks(
            PgTableDescriptor table)
        {
            var checks = new List<string>();
            foreach (var column in table.Columns)
            {
                var affinity =
                    PostgresModelAudit.SqliteAffinity(column.StoreType);
                if (column.ClrKind == PgClrKind.Decimal &&
                    affinity == "TEXT")
                    checks.Add(
                        $"{column.Name}: نصوص لا تُحلَّل decimal");
                if (column.ClrKind == PgClrKind.Decimal &&
                    affinity is "REAL" or "NUMERIC")
                    checks.Add(
                        $"{column.Name}: قيم مخزنة REAL فعليًا " +
                        "(ألفة NUMERIC) — كسور دون مقياس " +
                        "العمود وفروق تقريبها قبل النسخ");
                if (column.ClrKind == PgClrKind.Boolean &&
                    affinity == "INTEGER")
                    checks.Add($"{column.Name}: قيم خارج {{0,1}}");
                if (column.ClrKind == PgClrKind.Guid &&
                    affinity == "TEXT")
                    checks.Add(
                        $"{column.Name}: نصوص ليست Guid صالحًا");
                if (column.ClrKind == PgClrKind.DateTime &&
                    column.DateSemantics ==
                        PgDateSemantics.CalendarDate)
                    checks.Add(
                        $"{column.Name}: أجزاء وقت غير صفرية " +
                        "ستضيع في date");
            }

            return checks;
        }

        private static List<string> Conversions(
            PgTableDescriptor table)
        {
            var conversions = new List<string>();
            foreach (var column in table.Columns)
            {
                var affinity =
                    PostgresModelAudit.SqliteAffinity(column.StoreType);
                var target =
                    PostgresModelAudit.RecommendPostgresType(column);
                if (column.ClrKind == PgClrKind.Decimal &&
                    affinity == "TEXT")
                    conversions.Add($"{column.Name}: TEXT إلى {target}");
                else if (column.ClrKind == PgClrKind.DateTime &&
                         affinity == "TEXT")
                    conversions.Add($"{column.Name}: TEXT إلى {target}");
                else if (column.ClrKind == PgClrKind.Boolean &&
                         affinity == "INTEGER")
                    conversions.Add(
                        $"{column.Name}: INTEGER إلى boolean");
                else if (column.ClrKind == PgClrKind.Guid &&
                         affinity == "TEXT")
                    conversions.Add($"{column.Name}: TEXT إلى uuid");
            }

            return conversions;
        }
    }
}
