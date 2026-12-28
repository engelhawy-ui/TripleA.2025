// خطة 4: بناء وصف جداول PostgreSQL من نموذج EF الحقيقي.
// بيانات وصفية فقط (IModel): أسماء الجداول/الأعمدة وأنواع
// التخزين والمفاتيح والقيود الفريدة والتبعيات كما هي معلنة
// اليوم في AppDbContext — لا قراءة صفوف بيانات لهذا التدقيق،
// ولا اتصال PostgreSQL، ولا نسخ، ولا قطع. ما لا يعرفه النموذج
// لا يُخترع: دلالة التاريخ Unknown إلا ما ينتهي اسمه بـUtc،
// وdecimal يُعامل فلوسًا احترازيًا، وdouble لا يُعامل فلوسًا
// إلا باسم يدل على مبلغ، وكل جدول «قابل للتعديل» حتى يثبت
// عكس ذلك — فتظهر التحذيرات بدل إخفائها.
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SimpleAccountingAppNew.Services.Plan4.Postgres;

namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class PostgresContent
    {
        private string? _tablesSource;
        private string? _modelLoadError;

        /// <summary>
        /// وصف كل جدول في النموذج الحقيقي. أنواع كيانات عدة
        /// على جدول واحد (وراثة/تقسيم) تُدمج بلا تكرار عمود.
        /// </summary>
        internal static IReadOnlyList<PgTableDescriptor>
            BuildDescriptorsFromModel(IModel model)
        {
            ArgumentNullException.ThrowIfNull(model);
            var tables = new Dictionary<string, TableAccumulator>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var entity in model.GetEntityTypes())
            {
                var tableName = entity.GetTableName();
                if (string.IsNullOrWhiteSpace(tableName)) continue;
                if (!tables.TryGetValue(tableName, out var table))
                    tables[tableName] = table =
                        new TableAccumulator(tableName);
                table.AddEntity(entity);
            }
            return tables.Values
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Select(t => t.Build())
                .ToList();
        }

        private sealed class TableAccumulator
        {
            private readonly Dictionary<string, PgColumnDescriptor>
                _columns = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, PgUniqueConstraint>
                _uniques = new(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> _dependencies =
                new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string,
                PgForeignKeyDescriptor> _foreignKeys =
                new(StringComparer.OrdinalIgnoreCase);

            public TableAccumulator(string name) => Name = name;
            public string Name { get; }

            public void AddEntity(IEntityType entity)
            {
                // ترتيب المفتاح المركب كما في نموذج EF، لا
                // ترتيب إعلان الخصائص: الترقيم المفتاحي به.
                var primaryKey = (entity.FindPrimaryKey()?.Properties
                    .Select(p => p.GetColumnName())
                    .Where(c => !string.IsNullOrEmpty(c))
                    .Select(c => c!)
                    .ToList()
                    ?? new List<string>())
                    .Select((column, index) => (column, index))
                    .ToDictionary(
                        pair => pair.column,
                        pair => pair.index + 1,
                        StringComparer.OrdinalIgnoreCase);
                foreach (var property in entity.GetProperties())
                {
                    var column = property.GetColumnName();
                    if (string.IsNullOrWhiteSpace(column)
                        || _columns.ContainsKey(column))
                        continue;
                    var kind = ClrKindFor(property.ClrType);
                    _columns[column] = new PgColumnDescriptor(
                        column,
                        kind,
                        StoreType: property.GetColumnType(),
                        IsNullable: property.IsNullable,
                        IsPrimaryKey: primaryKey.ContainsKey(column),
                        PrimaryKeyOrdinal:
                            primaryKey.TryGetValue(
                                column, out var pkOrdinal)
                                ? pkOrdinal
                                : 0,
                        IsMoney: LooksLikeMoney(column, kind),
                        IsConcurrencyToken: property.IsConcurrencyToken,
                        IsIdentity: property.ValueGenerated
                                        == ValueGenerated.OnAdd
                                    && primaryKey.Count == 1
                                    && kind is PgClrKind.Int32
                                        or PgClrKind.Int64,
                        MaxLength: property.GetMaxLength(),
                        Precision: property.GetPrecision(),
                        Scale: property.GetScale(),
                        DateSemantics: DateSemanticsFor(column, kind),
                        Collation: property.GetCollation());
                }
                foreach (var index in entity.GetIndexes()
                             .Where(i => i.IsUnique))
                {
                    var columns = index.Properties
                        .Select(p => p.GetColumnName())
                        .Where(c => !string.IsNullOrEmpty(c))
                        .Select(c => c!).ToList();
                    if (columns.Count == 0) continue;
                    var name = index.GetDatabaseName()
                               ?? "UX_" + Name + "_"
                                  + string.Join("_", columns);
                    _uniques.TryAdd(name,
                        new PgUniqueConstraint(name, columns));
                }
                foreach (var key in entity.GetKeys()
                             .Where(k => !k.IsPrimaryKey()))
                {
                    var columns = key.Properties
                        .Select(p => p.GetColumnName())
                        .Where(c => !string.IsNullOrEmpty(c))
                        .Select(c => c!).ToList();
                    if (columns.Count == 0) continue;
                    var name = "AK_" + Name + "_"
                               + string.Join("_", columns);
                    _uniques.TryAdd(name,
                        new PgUniqueConstraint(name, columns));
                }
                foreach (var foreignKey in entity.GetForeignKeys())
                {
                    var principal = foreignKey.PrincipalEntityType
                        .GetTableName();
                    if (string.IsNullOrWhiteSpace(principal))
                        continue;
                    if (!string.Equals(principal, Name,
                            StringComparison.OrdinalIgnoreCase))
                        _dependencies.Add(principal);
                    var columns = foreignKey.Properties
                        .Select(p => p.GetColumnName())
                        .Where(c => !string.IsNullOrEmpty(c))
                        .Select(c => c!).ToList();
                    var principalColumns = foreignKey
                        .PrincipalKey.Properties
                        .Select(p => p.GetColumnName())
                        .Where(c => !string.IsNullOrEmpty(c))
                        .Select(c => c!).ToList();
                    if (columns.Count == 0
                        || columns.Count
                            != principalColumns.Count)
                        continue;
                    var name = foreignKey.GetConstraintName()
                               ?? "FK_" + Name + "_" + principal
                                  + "_" + string.Join(
                                      "_", columns);
                    _foreignKeys.TryAdd(name,
                        new PgForeignKeyDescriptor(
                            name, columns, principal,
                            principalColumns));
                }
            }

            public PgTableDescriptor Build() => new(
                Name,
                _columns.Values
                    .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                _uniques.Values
                    .OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                _dependencies
                    .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                IsMutable: true,
                ForeignKeyList: _foreignKeys.Values
                    .OrderBy(f => f.Name,
                        StringComparer.OrdinalIgnoreCase)
                    .ToList());
        }

        /// <summary>نوع CLR المعلن إلى نوع وصف التدقيق.</summary>
        internal static PgClrKind ClrKindFor(Type clrType)
        {
            var type = Nullable.GetUnderlyingType(clrType) ?? clrType;
            if (type.IsEnum) return PgClrKind.EnumInt32;
            if (type == typeof(bool)) return PgClrKind.Boolean;
            if (type == typeof(int) || type == typeof(short)
                || type == typeof(byte))
                return PgClrKind.Int32;
            if (type == typeof(long)) return PgClrKind.Int64;
            if (type == typeof(decimal)) return PgClrKind.Decimal;
            if (type == typeof(double)) return PgClrKind.Double;
            if (type == typeof(float)) return PgClrKind.Single;
            if (type == typeof(string)) return PgClrKind.Text;
            if (type == typeof(DateTime)) return PgClrKind.DateTime;
            if (type == typeof(DateTimeOffset))
                return PgClrKind.DateTimeOffset;
            if (type == typeof(DateOnly)) return PgClrKind.DateOnly;
            if (type == typeof(TimeOnly)) return PgClrKind.TimeOnly;
            if (type == typeof(Guid)) return PgClrKind.Guid;
            if (type == typeof(byte[])) return PgClrKind.Bytes;
            return PgClrKind.Unknown;
        }

        private static readonly string[] MoneyNameTokens =
        {
            "amount", "price", "total", "balance", "fee", "cost",
            "salary", "payment", "paid", "due", "value", "money",
            "revenue", "expense", "discount", "tax", "vat"
        };

        /// <summary>
        /// هل العمود فلوس؟ decimal في هذا البرنامج مبالغ
        /// غالبًا فيُعامل فلوسًا احترازيًا (تحذير دقة ظاهر)،
        /// وdouble/float لا يُدان كفلوس إلا باسم مبلغ صريح —
        /// غيره قياس/نسبة بتحذيره الخاص.
        /// </summary>
        internal static bool LooksLikeMoney(
            string columnName, PgClrKind kind)
        {
            if (kind == PgClrKind.Decimal) return true;
            if (kind is not (PgClrKind.Double or PgClrKind.Single))
                return false;
            var name = columnName.ToLowerInvariant();
            return MoneyNameTokens.Any(name.Contains);
        }

        /// <summary>
        /// دلالة التاريخ من الاسم المعلن وحده: المنتهي بـUtc
        /// لحظة UTC، وغيره مجهول الدلالة بتحذير صريح.
        /// </summary>
        internal static PgDateSemantics DateSemanticsFor(
            string columnName, PgClrKind kind)
        {
            if (kind == PgClrKind.DateOnly)
                return PgDateSemantics.CalendarDate;
            if (kind != PgClrKind.DateTime)
                return PgDateSemantics.None;
            return columnName.EndsWith("Utc", StringComparison.Ordinal)
                ? PgDateSemantics.UtcInstant
                : PgDateSemantics.Unknown;
        }

        /// <summary>
        /// تحميل وصف النموذج الحقيقي عند فتح الصفحة. الفشل
        /// يُعلن وتبقى الحالة الفارغة صادقة بلا وصف مخترع.
        /// </summary>
        private void LoadRealModelDescriptors()
        {
            try
            {
                using var db = SimpleAccountingAppNew.Services
                    .AppDbContextFactory.Default.CreateDbContext();
                _tables = BuildDescriptorsFromModel(db.GetService<IDesignTimeModel>().Model);
                _tablesSource =
                    "وصف مبني من بيانات نموذج EF الحقيقي الوصفية " +
                    "(AppDbContext)؛ لم تُقرأ صفوف بيانات لهذا التدقيق";
                _modelLoadError = null;
            }
            catch (Exception ex)
            {
                _tables = null;
                _tablesSource = null;
                _modelLoadError = ex.GetType().Name;
            }
        }
    }
}
