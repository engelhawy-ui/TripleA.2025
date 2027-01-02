using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مولّد سكربت ترحيل نصي من خطة الحفظ: SQL إنشاء
    /// جداول Plan4 لSQLite وPostgreSQL بلا تنفيذ وبلا لمس أي
    /// قاعدة بيانات. الاختبارات تتحقق من تغطية الخطة كلها،
    /// وترتيب الإنشاء، وترجمة القيود بدقة لكل لهجة، وبقاء
    /// المفاتيح المؤجلة تعليقًا بلا اسم مخترع.
    /// </summary>
    public class Plan4MigrationScriptTests
    {
        private static Plan4PersistencePlanDefinition Plan =>
            Plan4PersistencePlan.Current;

        private static string Sqlite =>
            Plan4MigrationScriptBuilder.BuildSqlite();

        private static string Postgres =>
            Plan4MigrationScriptBuilder.BuildPostgres();

        private static int Count(string sql, string pattern) =>
            Regex.Matches(sql, pattern).Count;

        private static int Position(string sql, string table) =>
            sql.IndexOf($"CREATE TABLE \"{table}\"",
                StringComparison.Ordinal);

        // ---------- تغطية الخطة كلها في اللهجتين ----------

        [Theory]
        [InlineData(Plan4SqlDialect.Sqlite)]
        [InlineData(Plan4SqlDialect.Postgres)]
        public void Build_CoversEveryTableIndexForeignKeyAndCheck(
            Plan4SqlDialect dialect)
        {
            var sql = Plan4MigrationScriptBuilder.Build(Plan, dialect);

            Assert.Equal(Plan.Tables.Count,
                Count(sql, "CREATE TABLE "));
            Assert.Equal(
                Plan.Tables.Sum(t => t.Indexes.Count),
                Count(sql, "CREATE (UNIQUE )?INDEX "));
            foreach (var table in Plan.Tables)
            {
                Assert.True(Position(sql, table.Name) >= 0,
                    $"جدول مفقود من السكربت: {table.Name}");
                Assert.Contains(
                    $"CONSTRAINT \"PK_{table.Name}\"", sql);
                foreach (var index in table.Indexes)
                    Assert.Contains($"INDEX \"{index.Name}\"", sql);
                foreach (var check in table.Checks)
                    Assert.Contains(
                        $"CONSTRAINT \"{check.Name}\" CHECK", sql);
                foreach (var foreignKey in table.ForeignKeys
                             .Where(fk => !fk.IsDeferredExternal))
                    Assert.Contains(
                        $"CONSTRAINT \"{foreignKey.Name}\" " +
                        "FOREIGN KEY", sql);
            }
            Assert.Contains("لا يُنفَّذ", sql);
            Assert.Contains("BEGIN;", sql);
            Assert.Contains("COMMIT;", sql);
            Assert.DoesNotContain("IF NOT EXISTS", sql);
        }

        [Theory]
        [InlineData(Plan4SqlDialect.Sqlite)]
        [InlineData(Plan4SqlDialect.Postgres)]
        public void Build_ParentsBeforeChildren(Plan4SqlDialect dialect)
        {
            var sql = Plan4MigrationScriptBuilder.Build(Plan, dialect);
            Assert.True(Position(sql, "Plan4GlAccounts") <
                        Position(sql, "Plan4GlJournalLines"));
            Assert.True(Position(sql, "Plan4GlJournalEntries") <
                        Position(sql, "Plan4GlJournalLines"));
            Assert.True(Position(sql, "Plan4OwnersAssociations") <
                        Position(sql, "Plan4OwnersUnits"));
            Assert.True(Position(sql, "Plan4OwnersReceipts") <
                        Position(sql, "Plan4OwnersReceiptAllocations"));
            Assert.True(Position(sql, "Plan4CrmOffers") <
                        Position(sql, "Plan4CrmOfferLines"));
            Assert.True(Position(sql, "Plan4FinanceRetentions") <
                        Position(sql, "Plan4FinanceRetentionTranches"));
        }

        [Fact]
        public void Build_IsDeterministic_AndDefaultsToCurrentPlan()
        {
            Assert.Equal(Sqlite, Sqlite);
            Assert.Equal(Postgres, Postgres);
            Assert.Equal(Sqlite,
                Plan4MigrationScriptBuilder.Build(
                    Plan, Plan4SqlDialect.Sqlite));
        }

        // ---------- المفاتيح المؤجلة: تعليق فقط، بلا اسم مخترع ----------

        [Theory]
        [InlineData(Plan4SqlDialect.Sqlite)]
        [InlineData(Plan4SqlDialect.Postgres)]
        public void DeferredCompanyKeys_AreCommentsOnly(
            Plan4SqlDialect dialect)
        {
            var sql = Plan4MigrationScriptBuilder.Build(Plan, dialect);
            var deferred = Plan.Tables
                .SelectMany(t => t.ForeignKeys)
                .Where(fk => fk.IsDeferredExternal)
                .ToList();
            Assert.NotEmpty(deferred);

            var lines = sql.Split('\n');
            foreach (var foreignKey in deferred)
            {
                var mentioning = lines
                    .Where(l => l.Contains(foreignKey.Name))
                    .ToList();
                Assert.NotEmpty(mentioning);
                Assert.All(mentioning, line =>
                    Assert.StartsWith("--",
                        line.TrimStart()));
            }
            // لا جدول شركات مخترع يُشار إليه فعليًا.
            Assert.DoesNotContain("REFERENCES \"Companies\"", sql);
            Assert.DoesNotContain("CREATE TABLE \"Companies\"", sql);
        }

        // ---------- SQLite: هوية وأنواع وقيود صيغة ----------

        [Fact]
        public void Sqlite_IdentityTypesAndGeneratedFormatChecks()
        {
            var sql = Sqlite;
            Assert.Contains("PRAGMA foreign_keys = ON;", sql);
            Assert.Contains(
                "\"Id\" INTEGER NOT NULL " +
                "CONSTRAINT \"PK_Plan4GlAccounts\" " +
                "PRIMARY KEY AUTOINCREMENT", sql);
            // العشري TEXT كما في الخطة، والنص بلا طول في النوع.
            Assert.Contains("\"Debit\" TEXT NOT NULL", sql);
            Assert.Contains("\"Code\" TEXT NOT NULL", sql);
            Assert.Contains("\"IsControl\" INTEGER NOT NULL", sql);
            // قيود الصيغة المولّدة تحرس ما لا يفرضه النوع.
            Assert.Contains(
                "CONSTRAINT \"CK_Plan4GlAccounts_Code_MaxLength\" " +
                "CHECK (length(\"Code\") <= 32)", sql);
            Assert.Contains(
                "CONSTRAINT \"CK_Plan4GlAccounts_IsControl_Boolean01\" " +
                "CHECK (\"IsControl\" IN (0, 1))", sql);
            Assert.Contains(
                "CK_Plan4GlJournalLines_Debit_DecimalFormat", sql);
            Assert.Contains(
                "CK_Plan4GlJournalEntries_EntryDate_DateFormat", sql);
            Assert.Contains(
                "CK_Plan4GlAccounts_CreatedAtUtc_TimestampFormat", sql);
            Assert.Contains(
                "CK_Plan4EtaDocuments_Id_GuidFormat", sql);
            // مفتاح أساسي مركّب بلا هوية.
            Assert.Contains(
                "CONSTRAINT \"PK_Plan4OwnersResolutionBallots\" " +
                "PRIMARY KEY (\"ResolutionId\", \"UnitId\")", sql);
            // حذف متسلسل للأبناء المملوكين، وتقييد للتاريخ المالي.
            Assert.Contains("ON DELETE CASCADE", sql);
            Assert.Contains("ON DELETE RESTRICT", sql);
            // فهرس فريد مفلتر لمفتاح عدم التكرار.
            Assert.Contains(
                "CREATE UNIQUE INDEX " +
                "\"UX_Plan4OwnersReceipts_Idempotency\"", sql);
            Assert.Contains(
                "WHERE (\"IdempotencyKey\" IS NOT NULL)", sql);
            Assert.Contains("WHERE (\"IsCancelled\" = 0)", sql);
        }

        [Fact]
        public void Sqlite_DecimalChecks_UseExactScaledIntegers()
        {
            var sql = Sqlite;
            // لا مقارنة نصية خاطئة ولا CAST تقريبي.
            Assert.DoesNotContain("\"Debit\" > 0", sql);
            Assert.DoesNotContain("CAST(\"Debit\" AS NUMERIC)", sql);
            Assert.Contains("instr(\"Debit\", '.')", sql);
            Assert.Contains("instr(\"Credit\", '.')", sql);
            // نسبة مئوية بمقياس 4: الحد 100 يصبح 1000000.
            Assert.Contains("<= 1000000", sql);
            // مساواة مجاميع الفلوس بمقياس واحد بلا محاذاة تقريبية.
            Assert.Contains("instr(\"GrossPay\", '.')", sql);
            Assert.Contains("instr(\"BaseSalary\", '.')", sql);
            Assert.Contains("instr(\"TotalEarnings\", '.')", sql);
            // البوليان يبقى عددًا صحيحًا في SQLite.
            Assert.Contains("(\"IsControl\" = 0)", sql);
            Assert.Contains("(\"IsControl\" = 1)", sql);
        }

        // ---------- PostgreSQL: أنواع أصلية وبوليان حقيقي ----------

        [Fact]
        public void Postgres_NativeTypesAndBooleanTranslation()
        {
            var sql = Postgres;
            Assert.DoesNotContain("PRAGMA", sql);
            Assert.DoesNotContain("AUTOINCREMENT", sql);
            Assert.Contains(
                "\"Id\" bigint GENERATED BY DEFAULT AS IDENTITY " +
                "NOT NULL", sql);
            Assert.Contains(
                "CONSTRAINT \"PK_Plan4GlAccounts\" " +
                "PRIMARY KEY (\"Id\")", sql);
            Assert.Contains("\"Debit\" numeric(18,2) NOT NULL", sql);
            Assert.Contains("\"Code\" varchar(32) NOT NULL", sql);
            Assert.Contains("\"IsControl\" boolean NOT NULL", sql);
            Assert.Contains("\"CreatedAtUtc\" timestamptz NOT NULL", sql);
            Assert.Contains("\"Id\" uuid NOT NULL", sql);
            // لا قيود صيغة مولّدة: الأنواع الأصلية تفرضها.
            Assert.DoesNotContain("_DecimalFormat", sql);
            Assert.DoesNotContain("_Boolean01", sql);
            Assert.DoesNotContain("_MaxLength", sql);
            // مقارنات البوليان = 1/0 تُترجم إلى true/false.
            Assert.Contains("(\"IsControl\" = false)", sql);
            Assert.Contains("(\"IsControl\" = true)", sql);
            Assert.DoesNotContain("\"IsControl\" = 0", sql);
            Assert.DoesNotContain("\"IsControl\" = 1", sql);
            Assert.Contains("WHERE (\"IsCancelled\" = false)", sql);
            // العشري numeric دقيق: المقارنة تبقى كما في الخطة.
            Assert.Contains("(\"Debit\" > 0)", sql);
            Assert.Contains("(\"Credit\" = 0)", sql);
        }

        // ---------- خطة مخصصة صغيرة: ترتيب وخيارات وترجمة ----------

        private static Plan4Table Table(
            string name,
            Plan4Column[] columns,
            string[] primaryKey,
            Plan4ForeignKey[]? foreignKeys = null,
            Plan4Index[]? indexes = null,
            Plan4CheckConstraint[]? checks = null) =>
            new(name, Plan4Module.Gl, "جدول اختبار", "اختبار",
                columns, primaryKey,
                foreignKeys ?? Array.Empty<Plan4ForeignKey>(),
                indexes ?? Array.Empty<Plan4Index>(),
                checks ?? Array.Empty<Plan4CheckConstraint>());

        private static Plan4PersistencePlanDefinition CustomPlan()
        {
            var parent = Table("Plan4Parent",
                new[]
                {
                    new Plan4Column("Id", Plan4ColumnType.BigInteger,
                        IsIdentity: true),
                    new Plan4Column("CompanyId",
                        Plan4ColumnType.BigInteger),
                    new Plan4Column("Code", Plan4ColumnType.Text,
                        MaxLength: 10),
                    new Plan4Column("Amount",
                        Plan4ColumnType.DecimalMoney),
                    new Plan4Column("Percent",
                        Plan4ColumnType.DecimalPercent,
                        IsNullable: true),
                    new Plan4Column("IsActive",
                        Plan4ColumnType.Boolean)
                },
                new[] { "Id" },
                foreignKeys: new[]
                {
                    new Plan4ForeignKey("FK_Plan4Parent_Company",
                        new[] { "CompanyId" }, null, new[] { "Id" },
                        Plan4DeleteBehavior.Restrict,
                        "جدول الشركات القائم")
                },
                checks: new[]
                {
                    new Plan4CheckConstraint("CK_Plan4Parent_Range",
                        "Percent IS NULL OR (Percent >= 0 AND " +
                        "Percent <= 100)"),
                    new Plan4CheckConstraint("CK_Plan4Parent_Mixed",
                        "Amount >= Percent OR Percent IS NULL"),
                    new Plan4CheckConstraint("CK_Plan4Parent_Active",
                        "IsActive <> 0")
                });
            var child = Table("Plan4Child",
                new[]
                {
                    new Plan4Column("Id", Plan4ColumnType.Guid),
                    new Plan4Column("ParentId",
                        Plan4ColumnType.BigInteger, IsNullable: true)
                },
                new[] { "Id" },
                foreignKeys: new[]
                {
                    new Plan4ForeignKey("FK_Plan4Child_Parent",
                        new[] { "ParentId" }, "Plan4Parent",
                        new[] { "Id" }, Plan4DeleteBehavior.SetNull)
                },
                indexes: new[]
                {
                    new Plan4Index("UX_Plan4Child_Parent",
                        new[] { "ParentId" }, IsUnique: true,
                        Filter: "ParentId IS NOT NULL")
                });
            // الابن قبل الأب في التعريف: الترتيب الطوبولوجي يصلحه.
            return new Plan4PersistencePlanDefinition(
                new[] { child, parent });
        }

        [Fact]
        public void CustomPlan_TopologicalOrderSetNullAndTranslation()
        {
            var plan = CustomPlan();

            var sqlite = Plan4MigrationScriptBuilder.BuildSqlite(plan);
            Assert.True(Position(sqlite, "Plan4Parent") <
                        Position(sqlite, "Plan4Child"));
            Assert.Contains("ON DELETE SET NULL", sqlite);
            Assert.Contains(
                "CREATE UNIQUE INDEX \"UX_Plan4Child_Parent\" " +
                "ON \"Plan4Child\" (\"ParentId\") " +
                "WHERE (\"ParentId\" IS NOT NULL);", sqlite);
            // محاذاة مقياس مختلط: فلوس (2) مقابل نسبة (4) × 100.
            Assert.Contains("* 100)", sqlite);
            Assert.Contains("<= 1000000", sqlite);
            Assert.Contains("(\"IsActive\" <> 0)", sqlite);
            Assert.Contains("CK_Plan4Child_Id_GuidFormat", sqlite);
            Assert.All(
                sqlite.Split('\n')
                    .Where(l => l.Contains("FK_Plan4Parent_Company")),
                line => Assert.StartsWith("--", line.TrimStart()));

            var postgres =
                Plan4MigrationScriptBuilder.BuildPostgres(plan);
            Assert.True(Position(postgres, "Plan4Parent") <
                        Position(postgres, "Plan4Child"));
            Assert.Contains("\"Id\" uuid NOT NULL", postgres);
            Assert.Contains("\"Percent\" numeric(9,4) NULL", postgres);
            Assert.Contains("\"Code\" varchar(10) NOT NULL", postgres);
            Assert.Contains("(\"IsActive\" <> false)", postgres);
            // numeric أصلي: لا محاذاة مقياس.
            Assert.Contains(
                "(\"Amount\" >= \"Percent\")", postgres);
            Assert.DoesNotContain("* 100", postgres);
        }

        [Fact]
        public void Options_IfNotExistsAndNoTransaction()
        {
            var sql = Plan4MigrationScriptBuilder.BuildSqlite(
                CustomPlan(),
                new Plan4MigrationScriptOptions(
                    IfNotExists: true, WrapInTransaction: false));
            Assert.Contains(
                "CREATE TABLE IF NOT EXISTS \"Plan4Parent\"", sql);
            Assert.Contains(
                "CREATE UNIQUE INDEX IF NOT EXISTS " +
                "\"UX_Plan4Child_Parent\"", sql);
            Assert.DoesNotContain("BEGIN;", sql);
            Assert.DoesNotContain("COMMIT;", sql);
            Assert.Contains("PRAGMA foreign_keys = ON;", sql);
        }

        [Fact]
        public void Identifiers_AreQuotedAndEscaped()
        {
            var plan = new Plan4PersistencePlanDefinition(new[]
            {
                Table("Plan4Odd\"Name",
                    new[]
                    {
                        new Plan4Column("Odd\"Col",
                            Plan4ColumnType.BigInteger)
                    },
                    new[] { "Odd\"Col" })
            });
            var sql = Plan4MigrationScriptBuilder.BuildSqlite(plan);
            Assert.Contains(
                "CREATE TABLE \"Plan4Odd\"\"Name\"", sql);
            Assert.Contains("\"Odd\"\"Col\" INTEGER NOT NULL", sql);
        }

        [Fact]
        public void QuotedIdentifiers_EscapeKeywordNamesAndBareBoolean()
        {
            // عمود اسمه كلمة مفتاحية وآخر فيه اقتباس: المقتبس
            // معرّف لا عامل، والهروب «""» يصل للعمود الصحيح،
            // والبوليان العاري/NOTه يُطبَّعان لمقارنة صريحة.
            var plan = new Plan4PersistencePlanDefinition(new[]
            {
                Table("Plan4Quoted",
                    new[]
                    {
                        new Plan4Column("Id",
                            Plan4ColumnType.BigInteger,
                            IsIdentity: true),
                        new Plan4Column("AND",
                            Plan4ColumnType.Boolean),
                        new Plan4Column("Odd\"Flag",
                            Plan4ColumnType.Boolean)
                    },
                    new[] { "Id" },
                    indexes: new[]
                    {
                        new Plan4Index("IX_Plan4Quoted_And",
                            new[] { "Id" }, Filter: "\"AND\"")
                    },
                    checks: new[]
                    {
                        new Plan4CheckConstraint(
                            "CK_Plan4Quoted_Flags",
                            "\"AND\" OR NOT \"Odd\"\"Flag\"")
                    })
            });

            var sqlite = Plan4MigrationScriptBuilder.BuildSqlite(plan);
            Assert.Contains("WHERE (\"AND\" = 1);", sqlite);
            Assert.Contains(
                "((\"AND\" = 1) OR (\"Odd\"\"Flag\" = 0))", sqlite);

            var postgres =
                Plan4MigrationScriptBuilder.BuildPostgres(plan);
            Assert.Contains("WHERE (\"AND\" = true);", postgres);
            Assert.Contains(
                "((\"AND\" = true) OR (\"Odd\"\"Flag\" = false))",
                postgres);
        }

        // ---------- رفض ما لا يُولَّد بدقة ----------

        [Fact]
        public void Build_RejectsNullEmptyDuplicateAndCycle()
        {
            Assert.Throws<ArgumentNullException>(() =>
                Plan4MigrationScriptBuilder.Build(
                    null!, Plan4SqlDialect.Sqlite));

            Assert.Throws<InvalidOperationException>(() =>
                Plan4MigrationScriptBuilder.BuildSqlite(
                    new Plan4PersistencePlanDefinition(
                        Array.Empty<Plan4Table>())));

            var duplicate = new Plan4PersistencePlanDefinition(new[]
            {
                Table("Plan4Dup",
                    new[]
                    {
                        new Plan4Column("Id",
                            Plan4ColumnType.BigInteger,
                            IsIdentity: true)
                    },
                    new[] { "Id" }),
                Table("Plan4Dup",
                    new[]
                    {
                        new Plan4Column("Id",
                            Plan4ColumnType.BigInteger,
                            IsIdentity: true)
                    },
                    new[] { "Id" })
            });
            var duplicateError = Assert.Throws<InvalidOperationException>(
                () => Plan4MigrationScriptBuilder.BuildSqlite(duplicate));
            Assert.Contains("مكرر", duplicateError.Message);

            Plan4Table Cyclic(string name, string other) => Table(name,
                new[]
                {
                    new Plan4Column("Id", Plan4ColumnType.BigInteger,
                        IsIdentity: true),
                    new Plan4Column("RefId", Plan4ColumnType.BigInteger,
                        IsNullable: true)
                },
                new[] { "Id" },
                foreignKeys: new[]
                {
                    new Plan4ForeignKey($"FK_{name}_Ref",
                        new[] { "RefId" }, other, new[] { "Id" })
                });
            var cyclic = new Plan4PersistencePlanDefinition(new[]
            {
                Cyclic("Plan4CycleA", "Plan4CycleB"),
                Cyclic("Plan4CycleB", "Plan4CycleA")
            });
            var cycleError = Assert.Throws<InvalidOperationException>(
                () => Plan4MigrationScriptBuilder.BuildPostgres(cyclic));
            Assert.Contains("دورة", cycleError.Message);
        }

        [Theory]
        [InlineData("Nope > 0")]            // عمود غير موجود
        [InlineData("\"Nope\" > 0")]        // مقتبس غير موجود
        [InlineData("\"Amount > 0")]        // اقتباس غير منتهٍ
        [InlineData("\"amount\" > 0")]      // مقتبس: بحث Ordinal لا يطابق Amount
        [InlineData("Amount * 2 > 0")]      // ضرب غير مدعوم بدقة
        [InlineData("Amount > 'x'")]        // نص حرفي
        [InlineData("IsActive > 0")]        // بوليان مقابل عدد غير 0/1 بـ =
        public void Build_RejectsUntranslatableCheckExpressions(
            string expression)
        {
            var plan = new Plan4PersistencePlanDefinition(new[]
            {
                Table("Plan4Bad",
                    new[]
                    {
                        new Plan4Column("Id",
                            Plan4ColumnType.BigInteger,
                            IsIdentity: true),
                        new Plan4Column("Amount",
                            Plan4ColumnType.DecimalMoney),
                        new Plan4Column("IsActive",
                            Plan4ColumnType.Boolean)
                    },
                    new[] { "Id" },
                    checks: new[]
                    {
                        new Plan4CheckConstraint(
                            "CK_Plan4Bad_X", expression)
                    })
            });
            Assert.Throws<InvalidOperationException>(() =>
                Plan4MigrationScriptBuilder.BuildSqlite(plan));
            Assert.Throws<InvalidOperationException>(() =>
                Plan4MigrationScriptBuilder.BuildPostgres(plan));
        }

        [Fact]
        public void Build_RejectsUnknownForeignKeyTarget()
        {
            var plan = new Plan4PersistencePlanDefinition(new[]
            {
                Table("Plan4Orphan",
                    new[]
                    {
                        new Plan4Column("Id",
                            Plan4ColumnType.BigInteger,
                            IsIdentity: true),
                        new Plan4Column("RefId",
                            Plan4ColumnType.BigInteger,
                            IsNullable: true)
                    },
                    new[] { "Id" },
                    foreignKeys: new[]
                    {
                        new Plan4ForeignKey("FK_Plan4Orphan_Ref",
                            new[] { "RefId" }, "Plan4Missing",
                            new[] { "Id" })
                    })
            });
            var error = Assert.Throws<InvalidOperationException>(() =>
                Plan4MigrationScriptBuilder.BuildSqlite(plan));
            Assert.Contains("غير موجود", error.Message);
        }
    }
}
