
// مساعدات تعريف Plan4PersistencePlan نُقلت حرفيًا (تقسيم ملف عملاق، خطة 4 مهمة 79).
namespace SimpleAccountingAppNew.Services.Plan4.Persistence
{
    public static partial class Plan4PersistencePlan
    {
        // ---------- مساعدات تعريف مختصرة ----------

        private static Plan4Column C(string name, Plan4ColumnType type,
            bool nullable = false, int? length = null,
            bool identity = false, string? note = null) =>
            new(name, type, nullable, length, identity, note);

        private static Plan4Column Id() =>
            C("Id", Plan4ColumnType.BigInteger, identity: true);
        private static Plan4Column Co() =>
            C("CompanyId", Plan4ColumnType.BigInteger,
                note: "نطاق الشركة؛ مفتاح خارجي مؤجل لجدول الشركات القائم.");
        private static Plan4Column Txt(string name, int length,
            bool nullable = false, string? note = null) =>
            C(name, Plan4ColumnType.Text, nullable, length, note: note);
        private static Plan4Column BigTxt(string name, bool nullable = false) =>
            C(name, Plan4ColumnType.LargeText, nullable);
        private static Plan4Column Money(string name, bool nullable = false) =>
            C(name, Plan4ColumnType.DecimalMoney, nullable);
        private static Plan4Column Pct(string name, bool nullable = false) =>
            C(name, Plan4ColumnType.DecimalPercent, nullable);
        private static Plan4Column Frac(string name, bool nullable = false) =>
            C(name, Plan4ColumnType.DecimalFraction, nullable);
        private static Plan4Column Qty(string name, bool nullable = false) =>
            C(name, Plan4ColumnType.DecimalQuantity, nullable);
        private static Plan4Column Int(string name, bool nullable = false) =>
            C(name, Plan4ColumnType.Integer, nullable);
        private static Plan4Column Big(string name, bool nullable = false) =>
            C(name, Plan4ColumnType.BigInteger, nullable);
        private static Plan4Column Bool(string name) =>
            C(name, Plan4ColumnType.Boolean);
        private static Plan4Column Dt(string name, bool nullable = false) =>
            C(name, Plan4ColumnType.Date, nullable);
        private static Plan4Column Ts(string name, bool nullable = false) =>
            C(name, Plan4ColumnType.TimestampUtc, nullable);
        private static Plan4Column GuidCol(string name,
            bool nullable = false) =>
            C(name, Plan4ColumnType.Guid, nullable);
        private static Plan4Column Rv() =>
            C("RowVersion", Plan4ColumnType.BigInteger,
                note: "توكن تزامن متفائل؛ يزيد عند كل تحديث.");
        private static Plan4Column Created() => Ts("CreatedAtUtc");
        private static Plan4Column Updated() => Ts("UpdatedAtUtc");

        private static Plan4ForeignKey Fk(string name, string column,
            string referencedTable,
            Plan4DeleteBehavior onDelete = Plan4DeleteBehavior.Restrict,
            string referencedColumn = "Id") =>
            new(name, new[] { column }, referencedTable,
                new[] { referencedColumn }, onDelete);

        private static Plan4ForeignKey CompanyFk(string table) =>
            new($"FK_{table}_Company", new[] { "CompanyId" }, null,
                new[] { "Id" }, Plan4DeleteBehavior.Restrict,
                "جدول الشركات القائم (يُؤكَّد الاسم والعمود قبل الترحيل)");

        private static Plan4Index Ix(string name, string[] columns,
            bool unique = false, string? filter = null) =>
            new(name, columns, unique, filter);

        private static Plan4CheckConstraint Ck(string name, string expression) =>
            new(name, expression);

        private static Plan4Table T(Plan4Module module, string name,
            string purposeAr, string sourceFoundation,
            Plan4Column[] columns, string[] primaryKey,
            Plan4ForeignKey[]? foreignKeys = null,
            Plan4Index[]? indexes = null,
            Plan4CheckConstraint[]? checks = null,
            string? notes = null) =>
            new(name, module, purposeAr, sourceFoundation, columns,
                primaryKey,
                foreignKeys ?? Array.Empty<Plan4ForeignKey>(),
                indexes ?? Array.Empty<Plan4Index>(),
                checks ?? Array.Empty<Plan4CheckConstraint>(),
                notes);
    }
}
