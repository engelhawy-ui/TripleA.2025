using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار 19/20 جاهزية PostgreSQL: تدقيق نموذج من وصف
    /// DTO (REAL/double، تواريخ، Version، قيود فريدة)، خطة
    /// ترحيل مرتبة بالتبعيات وبوابات، ومطابقة مصدر/هدف.
    /// منطق نقي BCL بلا مكتبة PostgreSQL وبلا بيانات حقيقية.
    /// </summary>
    public class Plan4PostgresTests
    {
        private static PgColumnDescriptor Id() => new(
            "Id", PgClrKind.Int64, "INTEGER",
            IsPrimaryKey: true, IsIdentity: true);

        private static PgColumnDescriptor Version() => new(
            "Version", PgClrKind.Int64, "INTEGER",
            IsConcurrencyToken: true);

        private static PgTableDescriptor Table(
            string name,
            PgColumnDescriptor[] columns,
            PgUniqueConstraint[]? uniques = null,
            string[]? dependsOn = null,
            bool isMutable = true) => new(
                name, columns, uniques, dependsOn, isMutable);

        private static bool HasCode(
            PgAuditResult result, string code) =>
            result.Findings.Any(f => f.Code == code);

        // ---------- REAL / double / فلوس ----------

        [Fact]
        public void RealMoney_IsBlocker_DoubleMeasurement_IsWarning()
        {
            var result = PostgresModelAudit.Audit(new[]
            {
                Table("Payments", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "Amount", PgClrKind.Double, "REAL",
                        IsMoney: true),
                    new PgColumnDescriptor(
                        "Area", PgClrKind.Double, "REAL")
                })
            });

            Assert.True(HasCode(result, "PG-REAL-MONEY"));
            Assert.True(HasCode(result, "PG-DOUBLE"));
            Assert.False(result.IsReady);
            Assert.Equal("double precision",
                result.Mappings.Single(
                    m => m.Column == "Area").PostgresType);
        }

        [Fact]
        public void DecimalText_MapsToNumeric_DecimalReal_IsBlocker()
        {
            var ok = PostgresModelAudit.Audit(new[]
            {
                Table("Invoices", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "Total", PgClrKind.Decimal, "TEXT",
                        IsMoney: true, Precision: 18, Scale: 2)
                })
            });
            Assert.True(ok.IsReady);
            Assert.True(HasCode(ok, "PG-DECIMAL-TEXT"));
            Assert.Equal("numeric(18,2)",
                ok.Mappings.Single(
                    m => m.Column == "Total").PostgresType);

            var bad = PostgresModelAudit.Audit(new[]
            {
                Table("Invoices", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "Total", PgClrKind.Decimal, "REAL",
                        IsMoney: true)
                })
            });
            // مالي decimal/REAL: الكود الأشد PG-REAL-MONEY،
            // ففرع المال في التدقيق يسبق فرع decimal/REAL
            // العام ولا يجتمع الكودان لعمود واحد.
            Assert.True(HasCode(bad, "PG-REAL-MONEY"));
            Assert.False(HasCode(bad, "PG-DECIMAL-REAL"));
            Assert.False(bad.IsReady);

            // وغير المالي decimal/REAL يبقى PG-DECIMAL-REAL.
            var badNonMoney = PostgresModelAudit.Audit(new[]
            {
                Table("Invoices", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "Quantity", PgClrKind.Decimal, "REAL",
                        Precision: 18, Scale: 3)
                })
            });
            Assert.True(HasCode(
                badNonMoney, "PG-DECIMAL-REAL"));
            Assert.False(HasCode(
                badNonMoney, "PG-REAL-MONEY"));
            Assert.False(badNonMoney.IsReady);
        }

        [Fact]
        public void DecimalNumericAffinity_IsBlockerForMoney()
        {
            // decimal(18,2) المعلن في SQLite ألفته NUMERIC
            // فتخزينه REAL فعليًا — مانع للفلوس لا مرور صامت.
            var result = PostgresModelAudit.Audit(new[]
            {
                Table("Plan4GlJournalLines", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "Debit", PgClrKind.Decimal,
                        "decimal(18,2)",
                        IsMoney: true, Precision: 18, Scale: 2),
                    new PgColumnDescriptor(
                        "Quantity", PgClrKind.Decimal,
                        "decimal(18,3)",
                        Precision: 18, Scale: 3)
                })
            });
            Assert.True(HasCode(
                result, "PG-DECIMAL-NUMERIC-AFFINITY"));
            Assert.False(result.IsReady);
            Assert.Contains(result.Findings, f =>
                f.Code == "PG-DECIMAL-NUMERIC-AFFINITY"
                && f.Column == "Debit"
                && f.Severity == PgFindingSeverity.Blocker);
            Assert.Contains(result.Findings, f =>
                f.Code == "PG-DECIMAL-NUMERIC-AFFINITY"
                && f.Column == "Quantity"
                && f.Severity == PgFindingSeverity.Warning);
        }

        [Fact]
        public void MoneyWithoutPrecision_WarnsWithDefault()
        {
            var result = PostgresModelAudit.Audit(new[]
            {
                Table("Invoices", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "Total", PgClrKind.Decimal, "TEXT",
                        IsMoney: true)
                })
            });

            Assert.True(HasCode(result, "PG-DECIMAL-NO-PRECISION"));
            Assert.Equal("numeric(18,2)",
                result.Mappings.Single(
                    m => m.Column == "Total").PostgresType);
        }

        // ---------- التواريخ ----------

        [Fact]
        public void Dates_SemanticsDecideType_UnknownWarns()
        {
            var result = PostgresModelAudit.Audit(new[]
            {
                Table("Contracts", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "CreatedAtUtc", PgClrKind.DateTime, "TEXT",
                        DateSemantics: PgDateSemantics.UtcInstant),
                    new PgColumnDescriptor(
                        "DueDate", PgClrKind.DateTime, "TEXT",
                        IsNullable: true,
                        DateSemantics: PgDateSemantics.CalendarDate),
                    new PgColumnDescriptor(
                        "SignedOn", PgClrKind.DateOnly, "TEXT"),
                    new PgColumnDescriptor(
                        "MysteryAt", PgClrKind.DateTime, "TEXT",
                        DateSemantics: PgDateSemantics.Unknown)
                })
            });

            string TypeOf(string column) => result.Mappings
                .Single(m => m.Column == column).PostgresType;
            Assert.Equal("timestamp with time zone",
                TypeOf("CreatedAtUtc"));
            Assert.Equal("date", TypeOf("DueDate"));
            Assert.Equal("date", TypeOf("SignedOn"));
            Assert.True(HasCode(result, "PG-DATE-UNKNOWN"));
            Assert.True(HasCode(result, "PG-DATE-CALENDAR"));
            Assert.True(result.IsReady); // تحذيرات لا موانع
        }

        [Fact]
        public void DateStoredAsNumber_IsBlocker()
        {
            var result = PostgresModelAudit.Audit(new[]
            {
                Table("Contracts", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "CreatedAt", PgClrKind.DateTime, "INTEGER",
                        DateSemantics: PgDateSemantics.UtcInstant)
                })
            });

            Assert.True(HasCode(result, "PG-DATE-NUMERIC-STORE"));
            Assert.False(result.IsReady);
        }

        // ---------- Version / تزامن ----------

        [Fact]
        public void Version_MissingWarns_BytesBlock_AppendOnlyExempt()
        {
            var missing = PostgresModelAudit.Audit(new[]
            {
                Table("Clients", new[] { Id() })
            });
            Assert.True(HasCode(missing, "PG-VERSION-MISSING"));

            var appendOnly = PostgresModelAudit.Audit(new[]
            {
                Table("AuditLog", new[] { Id() }, isMutable: false)
            });
            Assert.False(HasCode(appendOnly, "PG-VERSION-MISSING"));

            var bytes = PostgresModelAudit.Audit(new[]
            {
                Table("Clients", new[]
                {
                    Id(),
                    new PgColumnDescriptor(
                        "RowVersion", PgClrKind.Bytes, "BLOB",
                        IsConcurrencyToken: true)
                })
            });
            Assert.True(HasCode(bytes, "PG-VERSION-BYTES"));
            Assert.False(bytes.IsReady);
            Assert.Equal("xid (xmin)",
                bytes.Mappings.Single(
                    m => m.Column == "RowVersion").PostgresType);

            var nullable = PostgresModelAudit.Audit(new[]
            {
                Table("Clients", new[]
                {
                    Id(),
                    new PgColumnDescriptor(
                        "Version", PgClrKind.Int64, "INTEGER",
                        IsNullable: true, IsConcurrencyToken: true)
                })
            });
            Assert.True(HasCode(nullable, "PG-VERSION-NULLABLE"));
        }

        // ---------- مفاتيح وقيود فريدة ----------

        [Fact]
        public void PrimaryKey_MissingOrFloat_IsBlocker()
        {
            var noPk = PostgresModelAudit.Audit(new[]
            {
                Table("Notes", new[]
                {
                    Version(),
                    new PgColumnDescriptor(
                        "Text", PgClrKind.Text, "TEXT")
                })
            });
            Assert.True(HasCode(noPk, "PG-PK-MISSING"));
            Assert.False(noPk.IsReady);

            var floatPk = PostgresModelAudit.Audit(new[]
            {
                Table("Notes", new[]
                {
                    Version(),
                    new PgColumnDescriptor(
                        "Key", PgClrKind.Double, "REAL",
                        IsPrimaryKey: true)
                })
            });
            Assert.True(HasCode(floatPk, "PG-PK-FLOAT"));
        }

        [Fact]
        public void Uniques_NullableNoCaseDuplicateAndMissingColumn()
        {
            var result = PostgresModelAudit.Audit(new[]
            {
                Table("User", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "Email", PgClrKind.Text, "TEXT",
                        IsNullable: true, Collation: "NOCASE"),
                    new PgColumnDescriptor(
                        "Code", PgClrKind.Text, "TEXT")
                },
                uniques: new[]
                {
                    new PgUniqueConstraint(
                        "UX_Email", new[] { "Email" }),
                    new PgUniqueConstraint(
                        "UX_Code", new[] { "Code" }),
                    new PgUniqueConstraint(
                        "UX_Code_Again", new[] { "Code" }),
                    new PgUniqueConstraint(
                        "UX_Ghost", new[] { "Ghost" })
                })
            });

            Assert.True(HasCode(result, "PG-UNIQUE-NULLABLE"));
            Assert.True(HasCode(result, "PG-UNIQUE-NOCASE"));
            Assert.True(HasCode(result, "PG-UNIQUE-DUPLICATE"));
            Assert.True(HasCode(
                result, "PG-UNIQUE-MISSING-COLUMN"));
            Assert.True(HasCode(result, "PG-NAME-RESERVED"));
            Assert.False(result.IsReady); // عمود مفقود = مانع
        }

        [Fact]
        public void UniqueNullsNotDistinct_IsInfoNotWarning()
        {
            var result = PostgresModelAudit.Audit(new[]
            {
                Table("Clients", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "TaxId", PgClrKind.Text, "TEXT",
                        IsNullable: true)
                },
                uniques: new[]
                {
                    new PgUniqueConstraint(
                        "UX_TaxId", new[] { "TaxId" },
                        NullsNotDistinct: true)
                })
            });

            Assert.True(HasCode(
                result, "PG-UNIQUE-NULLS-NOT-DISTINCT"));
            Assert.False(HasCode(result, "PG-UNIQUE-NULLABLE"));
            Assert.True(result.IsReady);
        }

        [Fact]
        public void TypeMapping_CoversCoreKinds()
        {
            string Map(PgColumnDescriptor c) =>
                PostgresModelAudit.RecommendPostgresType(c);

            Assert.Equal("boolean", Map(new PgColumnDescriptor(
                "IsActive", PgClrKind.Boolean, "INTEGER")));
            Assert.Equal("varchar(50)", Map(new PgColumnDescriptor(
                "Name", PgClrKind.Text, "TEXT", MaxLength: 50)));
            Assert.Equal("text", Map(new PgColumnDescriptor(
                "Notes", PgClrKind.Text, "TEXT")));
            Assert.Equal("uuid", Map(new PgColumnDescriptor(
                "PublicId", PgClrKind.Guid, "TEXT")));
            Assert.Equal("bytea", Map(new PgColumnDescriptor(
                "Photo", PgClrKind.Bytes, "BLOB")));
            Assert.Equal(
                "bigint GENERATED BY DEFAULT AS IDENTITY",
                Map(Id()));
            Assert.Equal("timestamp with time zone",
                Map(new PgColumnDescriptor(
                    "At", PgClrKind.DateTimeOffset, "TEXT")));
        }

        // ---------- خطة الترحيل ----------

        private static PgTableDescriptor[] SampleModel() => new[]
        {
            Table("Payments", new[]
            {
                Id(), Version(),
                new PgColumnDescriptor(
                    "InvoiceId", PgClrKind.Int64, "INTEGER"),
                new PgColumnDescriptor(
                    "Amount", PgClrKind.Decimal, "TEXT",
                    IsMoney: true, Precision: 18, Scale: 2)
            },
            uniques: new[]
            {
                new PgUniqueConstraint(
                    "UX_Payment_Ref", new[] { "InvoiceId" })
            },
            dependsOn: new[] { "Invoices" }),
            Table("Invoices", new[]
            {
                Id(), Version(),
                new PgColumnDescriptor(
                    "ClientId", PgClrKind.Int64, "INTEGER")
            },
            dependsOn: new[] { "Clients" }),
            Table("Clients", new[] { Id(), Version() })
        };

        [Fact]
        public void Plan_OrdersByDependencies_WithGatedPhases()
        {
            var tables = SampleModel();
            var audit = PostgresModelAudit.Audit(tables);
            var plan = PostgresMigrationPlanner.Build(tables, audit);

            Assert.True(plan.IsExecutable);
            Assert.Equal(
                new[] { "Clients", "Invoices", "Payments" },
                plan.TableOrder);

            // الخطوات مرقمة ومراحلها غير متناقصة.
            Assert.Equal(
                Enumerable.Range(1, plan.Steps.Count),
                plan.Steps.Select(s => s.Order));
            var phases = plan.Steps.Select(s => (int)s.Phase)
                .ToList();
            Assert.Equal(phases.OrderBy(p => p), phases);

            // نسخ الأب قبل الابن، وضبط تسلسل لكل هوية،
            // والمطابقة بوابة قبل القطع.
            int CopyOrder(string table) => plan.Steps.Single(
                s => s.Phase == PgMigrationPhase.DataCopy &&
                     s.Table == table).Order;
            Assert.True(CopyOrder("Clients") < CopyOrder("Invoices"));
            Assert.True(CopyOrder("Invoices") < CopyOrder("Payments"));
            Assert.Equal(3, plan.Steps.Count(
                s => s.Phase == PgMigrationPhase.SequenceReset));
            Assert.All(
                plan.Steps.Where(
                    s => s.Phase == PgMigrationPhase.Validation),
                s => Assert.True(s.IsGate));
            Assert.Contains(plan.Steps,
                s => s.Phase == PgMigrationPhase.Preflight &&
                     s.Title.Contains("UX_Payment_Ref"));
        }

        [Fact]
        public void Plan_AuditBlockers_MakeItNonExecutable()
        {
            var tables = new[]
            {
                Table("Payments", new[]
                {
                    Id(), Version(),
                    new PgColumnDescriptor(
                        "Amount", PgClrKind.Double, "REAL",
                        IsMoney: true)
                })
            };
            var audit = PostgresModelAudit.Audit(tables);
            var plan = PostgresMigrationPlanner.Build(tables, audit);

            Assert.True(plan.HasAuditBlockers);
            Assert.False(plan.IsExecutable);
            Assert.NotEmpty(plan.Steps); // للمراجعة لا للتنفيذ
        }

        [Fact]
        public void Plan_CycleIsExecutable_UnknownDependency_IsError()
        {
            var cycle = PostgresMigrationPlanner.Build(new[]
            {
                Table("A", new[] { Id() }, dependsOn: new[] { "B" }),
                Table("B", new[] { Id() }, dependsOn: new[] { "A" })
            });
            // دورة التبعيات مجموعة واحدة تُنسخ على مرحلتين
            // (المخطط يمرر تأجيل فحص FK للهدف)، لا خطأ
            // بنيوي: خطة قابلة للتنفيذ بخطوات وترتيب كامل.
            Assert.True(cycle.IsExecutable);
            Assert.Empty(cycle.Errors);
            Assert.NotEmpty(cycle.Steps);
            Assert.Equal(2, cycle.TableOrder.Count);

            var unknown = PostgresMigrationPlanner.Build(new[]
            {
                Table("A", new[] { Id() },
                    dependsOn: new[] { "Ghost" })
            });
            Assert.False(unknown.IsExecutable);
            Assert.Contains(unknown.Errors,
                e => e.Contains("Ghost"));
        }

        // ---------- المطابقة ----------

        private static PgTableSnapshot Snapshot(
            string table, long rows, decimal? amount = null,
            string? checksum = null) => new(
                table, rows,
                amount.HasValue
                    ? new Dictionary<string, decimal>
                        { ["Amount"] = amount.Value }
                    : null,
                checksum, MinKey: 1, MaxKey: rows);

        [Fact]
        public void Reconciliation_ExactMatch()
        {
            var result = PostgresReconciliation.Compare(
                new[] { Snapshot("Payments", 10, 1234.50m, "abc") },
                new[] { Snapshot("payments", 10, 1234.50m, "abc") });

            Assert.True(result.IsReconciled);
            Assert.Equal(0, result.Mismatched);
        }

        [Fact]
        public void Reconciliation_RowAndMoneyDifferences()
        {
            var result = PostgresReconciliation.Compare(
                new[] { Snapshot("Payments", 10, 1000m) },
                new[] { Snapshot("Payments", 9, 999.99m) });

            Assert.False(result.IsReconciled);
            var table = Assert.Single(result.Tables);
            Assert.Equal(PgReconciliationStatus.Mismatch,
                table.Status);
            Assert.Equal(-1, table.RowDifference);
            var diff = Assert.Single(table.MoneyDifferences);
            Assert.Equal(-0.01m, diff.Difference);
        }

        [Fact]
        public void Reconciliation_ToleranceIsExplicit()
        {
            var source = new[] { Snapshot("Payments", 10, 1000m) };
            var target = new[] { Snapshot("Payments", 10, 999.99m) };

            Assert.False(PostgresReconciliation
                .Compare(source, target).IsReconciled);
            Assert.True(PostgresReconciliation
                .Compare(source, target, moneyTolerance: 0.01m)
                .IsReconciled);
        }

        [Fact]
        public void Reconciliation_MissingExtraAndChecksum()
        {
            var result = PostgresReconciliation.Compare(
                new[]
                {
                    Snapshot("Payments", 10, 100m, "aaa"),
                    Snapshot("Clients", 5)
                },
                new[]
                {
                    Snapshot("Payments", 10, 100m, "bbb"),
                    Snapshot("Scratch", 1)
                });

            Assert.False(result.IsReconciled);
            Assert.Equal(3, result.Mismatched);
            Assert.Contains(result.Tables, t =>
                t.Table == "Clients" &&
                t.Status ==
                    PgReconciliationStatus.MissingInTarget);
            Assert.Contains(result.Tables, t =>
                t.Table == "Scratch" &&
                t.Status ==
                    PgReconciliationStatus.ExtraInTarget);
            Assert.Contains(result.Tables, t =>
                t.Table == "Payments" &&
                t.ChecksumMatches == false &&
                t.Status == PgReconciliationStatus.Mismatch);
        }

        [Fact]
        public void Reconciliation_MissingMoneyColumn_IsMismatch()
        {
            var result = PostgresReconciliation.Compare(
                new[] { Snapshot("Payments", 10, 100m) },
                new[] { Snapshot("Payments", 10) });

            var table = Assert.Single(result.Tables);
            Assert.Equal(PgReconciliationStatus.Mismatch,
                table.Status);
            var diff = Assert.Single(table.MoneyDifferences);
            Assert.Equal(100m, diff.Source);
            Assert.Null(diff.Target);
            Assert.Null(diff.Difference);
        }
    }
}
