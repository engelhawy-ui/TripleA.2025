// بروفة مهمتي 45/46 على بيانات وهمية فقط: نموذج Plan4
// الحقيقي من الشجرة، ملفات ترحيلاته غير المنشورة نفسها،
// الـdiffer الحقيقي بين النماذج المتتالية، وقاعدة SQLite
// وهمية. لا مشروع WPF يُبنى ولا بيانات حقيقية تُمس.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SimpleAccountingAppNew;
using SimpleAccountingAppNew.Migrations;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

internal static class Program
{
    private static int _pass, _fail;

    private static void Check(string name, bool ok, string detail = "")
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine(
            $"{(ok ? "PASS" : "FAIL")}  {name}  [{detail}]");
    }

    private static int Main()
    {
        string dir = Path.Combine(Path.GetTempPath(),
            "plan4-45-46-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string db = Path.Combine(dir, "dummy.db");
        DbContextOptions<AppDbContext> Options() =>
            new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ConnectionString)
                .Options;

        using (var ctx = new AppDbContext(Options()))
        {
            // ---- 45: كل decimal في نموذج Plan4 = TEXT بدقة ----
            var decimals = ctx.Model.GetEntityTypes()
                .SelectMany(e => e.GetProperties()
                    .Where(p => p.ClrType == typeof(decimal)
                        || p.ClrType == typeof(decimal?))
                    .Select(p => (Table: e.GetTableName(),
                        p.Name, Type: p.GetColumnType(),
                        Precision: p.GetPrecision(),
                        Scale: p.GetScale())))
                .ToList();
            var bad = decimals.Where(d => d.Type != "TEXT"
                || d.Precision == null || d.Scale == null).ToList();
            Check("45 كل أعمدة decimal في Plan4 تخزين TEXT مضبوط بدقة",
                bad.Count == 0,
                $"{decimals.Count} عمودًا، سيئ {bad.Count}" +
                (bad.Count > 0
                    ? ": " + string.Join(", ", bad.Take(5))
                    : ""));

            // ---- 46: الفهارس الفريدة الآمنة الثلاثة ----
            foreach (string indexName in new[]
            {
                "UX_Plan4OwnersResolutions_Meeting_Number",
                "UX_Plan4OwnersFundOpeningRecords_Root",
                "UX_Plan4OwnersFundOpeningRecords_Supersedes"
            })
            {
                var index = ctx.Model.GetEntityTypes()
                    .SelectMany(e => e.GetIndexes())
                    .FirstOrDefault(i =>
                        i.GetDatabaseName() == indexName);
                Check($"46 فهرس فريد مفلتر {indexName}",
                    index is { IsUnique: true }
                        && index.GetFilter() != null,
                    index?.GetFilter() ?? "غائب");
            }

            var tokens = ctx.Model.GetEntityTypes()
                .SelectMany(e => e.GetProperties())
                .Count(p => p.Name == "RowVersion"
                    && p.IsConcurrencyToken);
            Check("46 كل RowVersion توكن تزامن", tokens >= 48,
                $"{tokens} توكنًا");

            // ---- differ: كل ترحيل Plan4 يبني نموذجه الهدف ----
            var assembly = ctx.GetService<IMigrationsAssembly>();
            var differ = ctx.GetService<IMigrationsModelDiffer>();
            var initializer =
                ctx.GetService<IModelRuntimeInitializer>();
            IModel? previous = null;
            IModel? lastTarget = null;
            foreach (var (id, type) in assembly.Migrations)
            {
                var migration = assembly.CreateMigration(
                    type, ctx.Database.ProviderName);
                var target = initializer.Initialize(
                    migration.TargetModel,
                    designTime: true, validationLogger: null);
                if (string.CompareOrdinal(id, "20261228010000") >= 0)
                {
                    var expected = differ.GetDifferences(
                            previous?.GetRelationalModel(),
                            target.GetRelationalModel())
                        .SelectMany(Signatures)
                        .OrderBy(s => s).ToList();
                    var actual = migration.UpOperations
                        .SelectMany(Signatures)
                        .OrderBy(s => s).ToList();
                    Check($"differ {id}",
                        expected.SequenceEqual(actual),
                        $"متوقع {expected.Count} فعلي {actual.Count}" +
                        (expected.SequenceEqual(actual) ? ""
                            : " | ناقص: " + string.Join(",",
                                expected.Except(actual).Take(5))
                              + " | زائد: " + string.Join(",",
                                actual.Except(expected).Take(5))));
                }
                previous = target;
                lastTarget = target;
            }

            var snapshot = initializer.Initialize(
                new AppDbContextModelSnapshot().Model,
                designTime: true, validationLogger: null);
            var snapshotDiff = differ.GetDifferences(
                lastTarget!.GetRelationalModel(),
                snapshot.GetRelationalModel()).ToList();
            Check("differ آخر ترحيل = اللقطة (صفر فروق)",
                snapshotDiff.Count == 0,
                $"{snapshotDiff.Count} فرقًا");

            // ---- قاعدة وهمية: تخزين فعلي وقيود وVersion ----
            ctx.Database.EnsureCreated();
            ctx.Database.OpenConnection();
            ctx.Database.ExecuteSqlRaw("PRAGMA foreign_keys=OFF;");

            var line = new GlJournalLineEntity
            {
                EntryId = 1, AccountId = 1, LineNumber = 1,
                Debit = 123456789012345.67m, Credit = 0m
            };
            ctx.Add(line);
            ctx.SaveChanges();
            string typeofDebit = Scalar(ctx,
                "SELECT typeof(Debit) || ':' || Debit " +
                "FROM Plan4GlJournalLines");
            Check("45 قيمة كبيرة محفوظة نصًا حرفيًا",
                typeofDebit == "text:123456789012345.67",
                typeofDebit);
            ctx.ChangeTracker.Clear();
            var reread = ctx.Set<GlJournalLineEntity>().Single();
            Check("45 قراءة EF تعيد القيمة مضبوطة",
                reread.Debit == 123456789012345.67m,
                reread.Debit.ToString());

            Plan4OwnersResolution Resolution(int number) => new()
            {
                MeetingId = 1, ResolutionNumber = number,
                Title = "قرار وهمي", ResolutionText = "نص",
                RequiredFraction = 0.5m,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            ctx.Add(Resolution(7));
            ctx.Add(Resolution(0));
            ctx.Add(Resolution(0));
            ctx.SaveChanges();
            Check("46 صفر القرارات القديمة يتكرر مشروعًا", true,
                "صفا صفر في اجتماع واحد");
            ctx.Add(Resolution(7));
            Check("46 تكرار رقم قرار موجب مرفوض",
                ThrowsDbUpdate(() => ctx.SaveChanges()), "unique");
            ctx.ChangeTracker.Clear();

            Plan4OwnersFundOpeningRecord Opening(long? supersedes) =>
                new()
                {
                    AssociationId = 1,
                    FundKind = Plan4OwnersFundKind.Operating,
                    Amount = 100m,
                    OpeningDate = new DateOnly(2026, 1, 1),
                    MinutesReference = "محضر وهمي",
                    MinutesDate = new DateOnly(2026, 1, 1),
                    RecordedBy = "بروف",
                    SupersedesRecordId = supersedes,
                    CreatedAtUtc = DateTime.UtcNow,
                    UpdatedAtUtc = DateTime.UtcNow
                };
            var root = Opening(null);
            ctx.Add(root);
            ctx.SaveChanges();
            ctx.Add(Opening(null));
            Check("46 جذر افتتاحي ثانٍ لنفس الصندوق مرفوض",
                ThrowsDbUpdate(() => ctx.SaveChanges()), "unique");
            ctx.ChangeTracker.Clear();
            ctx.Add(Opening(root.Id));
            ctx.SaveChanges();
            ctx.Add(Opening(root.Id));
            Check("46 تفرّع سلسلة الاستبدال مرفوض",
                ThrowsDbUpdate(() => ctx.SaveChanges()), "unique");
            ctx.ChangeTracker.Clear();

            // Version: نسيان ++ يزيد مركزيًا، واليدوي لا يتضاعف
            var account = new GlAccountEntity
            {
                CompanyId = 1, Code = "1000", NameAr = "وهمي",
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            ctx.Add(account);
            ctx.SaveChanges();
            account.NameAr = "وهمي 2";
            ctx.SaveChanges();
            Check("46 نسيان RowVersion++ يزيد مركزيًا",
                account.RowVersion == 1,
                $"RowVersion={account.RowVersion}");
            account.NameAr = "وهمي 3";
            account.RowVersion++;
            ctx.SaveChanges();
            Check("46 الزيادة اليدوية لا تتضاعف",
                account.RowVersion == 2,
                $"RowVersion={account.RowVersion}");

            using var stale = new AppDbContext(Options());
            stale.Database.OpenConnection();
            var staleAccount = stale.Set<GlAccountEntity>()
                .Single(a => a.Id == account.Id);
            account.NameAr = "وهمي 4";
            ctx.SaveChanges();
            staleAccount.NameAr = "كتابة قديمة";
            bool concurrency = false;
            try { stale.SaveChanges(); }
            catch (DbUpdateConcurrencyException)
            { concurrency = true; }
            Check("46 كتابة بتوقع قديم تتعارض لا تدوس",
                concurrency, $"RowVersion={account.RowVersion}");
        }

        Console.WriteLine($"TOTAL pass={_pass} fail={_fail}");
        return _fail == 0 ? 0 : 1;
    }

    private static bool ThrowsDbUpdate(Action action)
    {
        try { action(); return false; }
        catch (DbUpdateException) { return true; }
    }

    private static string Scalar(DbContext ctx, string sql)
    {
        using var cmd = ctx.Database.GetDbConnection()
            .CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar()?.ToString() ?? "";
    }

    // نفس توقيعات اختبار MigrationsModelConsistencyTests
    private static IEnumerable<string> Signatures(
        MigrationOperation op)
    {
        if (op is CreateTableOperation create)
        {
            yield return $"CreateTable:{create.Name}";
            foreach (var fk in create.ForeignKeys)
                yield return $"AddFK:{fk.Name}@{create.Name}";
            yield break;
        }
        yield return op switch
        {
            DropTableOperation o => $"DropTable:{o.Name}",
            AddColumnOperation o => $"AddColumn:{o.Table}.{o.Name}",
            DropColumnOperation o =>
                $"DropColumn:{o.Table}.{o.Name}",
            AlterColumnOperation o =>
                $"AlterColumn:{o.Table}.{o.Name}",
            CreateIndexOperation o =>
                $"CreateIndex:{o.Name}@{o.Table}",
            DropIndexOperation o => $"DropIndex:{o.Name}@{o.Table}",
            AddForeignKeyOperation o => $"AddFK:{o.Name}@{o.Table}",
            DropForeignKeyOperation o =>
                $"DropFK:{o.Name}@{o.Table}",
            _ => op.GetType().Name
        };
    }
}

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// سياق وهمي بنفس ربط Plan4 في AppDbContext الحقيقي
    /// (الاستدعاءات السبعة نفسها) وحارس RowVersion نفسه في
    /// SaveChanges — بلا أي كيان قديم أو واجهة.
    /// </summary>
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options)
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder)
        {
            modelBuilder.ConfigurePlan4GlEntities();
            Plan4OperationsModel.Configure(modelBuilder);
            Plan4OwnersModelConfiguration.Configure(modelBuilder);
            Plan4OwnersCollectionBudgetModelConfiguration
                .Configure(modelBuilder);
            Plan4OwnersPeopleFundsFeePlansModelConfiguration
                .Configure(modelBuilder);
            Plan4OwnersAssetsShadowModelConfiguration
                .Configure(modelBuilder);
            modelBuilder.ConfigurePlan4PortalEntities();
        }

        public override int SaveChanges(
            bool acceptAllChangesOnSuccess)
        {
            RowVersionBump.BumpModified(this);
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
    }
}
