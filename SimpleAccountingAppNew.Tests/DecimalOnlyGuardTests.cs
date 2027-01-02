using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.PlatformReliability;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// مسار Decimal فقط (2026-12-28): راتشت على نموذج EF
    /// كله لا على Plan4 وحده — أعمدة المال غير المضبوطة
    /// القائمة معدودة بسقف لا يزيد، فأي عمود REAL أو
    /// decimal(p,s) (ألفة NUMERIC = تخزين REAL فعلي) أو
    /// double مال جديد يكسر الاختبار بدل المرور صامتًا.
    /// خط الأساس الأصلي المقاس من الـSnapshot:
    /// decimal ‏216 (TEXT مضبوط 145، decimal(p,s) ‏68،
    /// REAL صريح 3) وdouble ‏27 (نسب أتعاب 3، هندسة 24)
    /// وfloat صفر. نقطة Claude 9 (2026-12-28) حوّلت
    /// الثلاثة REAL ونسب الأتعاب الثلاث إلى decimal
    /// ‏TEXT: صار REAL المالي صفرًا، ونسب double نسبتَي
    /// الهندسة فقط، وسقف الـ68 كما هو. ثم حوّل ترحيل
    /// ‏20261230090100 أعمدة Transactions الثلاثة
    /// ‏(Amount/OriginalAmount/ExchangeRateToEgp) إلى
    /// ‏Precision + TEXT فنزل السقف إلى 65. السقف ينقص فقط
    /// مع ترحيل معتمد
    /// (docs/PLAN4-45-46-MODEL-AUDIT.md) ولا يُرفع أبدًا
    /// لاستيعاب عمود جديد: الجديد decimal مخزن TEXT.
    /// </summary>
    public class DecimalOnlyGuardTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<AppDbContext> _options;

        public DecimalOnlyGuardTests()
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            _options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .Options;
        }

        public void Dispose() => _connection.Dispose();

        private IReadOnlyList<MoneyColumnFinding> ClassifyModel()
        {
            using var context = new AppDbContext(_options);
            var descriptors = new List<MoneyColumnDescriptor>();
            foreach (var entity in context.Model.GetEntityTypes())
            {
                string? table = entity.GetTableName();
                if (string.IsNullOrEmpty(table))
                    continue;
                foreach (var property in entity.GetProperties())
                {
                    Type clr = Nullable.GetUnderlyingType(
                        property.ClrType) ?? property.ClrType;
                    if (clr != typeof(decimal)
                        && clr != typeof(double)
                        && clr != typeof(float))
                        continue;
                    string? column = property.GetColumnName();
                    if (string.IsNullOrEmpty(column))
                        continue;
                    descriptors.Add(new MoneyColumnDescriptor(
                        table, column, clr.Name,
                        property.GetColumnType(),
                        property.IsNullable));
                }
            }
            return DecimalMoneyColumnLogic.ClassifyAll(
                descriptors
                    .GroupBy(d => (d.Table, d.Column))
                    .Select(g => g.First()));
        }

        private static string[] Names(
            IReadOnlyList<MoneyColumnFinding> findings,
            MoneyColumnStorageVerdict verdict) =>
            findings
                .Where(f => f.Verdict == verdict)
                .Select(f => f.Column.Table + "." + f.Column.Column)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();

        [Fact]
        public void LegacyRealMoney_IsZeroAfterClaudePoint9()
        {
            // خزينة وراتبا موظف: TEXT مضبوط بعد نقطة 9،
            // فلا عمود مال decimal مخزن REAL إطلاقًا.
            var findings = ClassifyModel();
            Assert.Empty(Names(findings,
                MoneyColumnStorageVerdict.DecimalStoredAsReal));
        }

        [Fact]
        public void PercentDouble_IsOnlyTheTwoEngineeringOnes()
        {
            // نسب الأتعاب الثلاث صارت decimal في نقطة 9؛
            // الباقي نسبتا هندسة (هالك/خصم) يصنفهما
            // المصنّف نسبةً بالاسم، خارج نطاق المال.
            var findings = ClassifyModel();
            Assert.Equal(
                new[]
                {
                    "BrickMaterials.DefaultWastePercentage",
                    "WallDeductions.DeductionPercentage"
                },
                Names(findings,
                    MoneyColumnStorageVerdict.PercentAsDouble));
        }

        [Fact]
        public void NumericAffinityDecimal_NeverGrowsPast65()
        {
            var findings = ClassifyModel();
            string[] names = Names(findings,
                MoneyColumnStorageVerdict
                    .DecimalStoredAsNumericAffinity);
            Assert.True(names.Length <= 65,
                "أعمدة decimal(p,s) زادت عن خط الأساس 65: "
                + string.Join("، ", names));
        }

        [Fact]
        public void BinaryFloatingClr_NeverGrowsPast22_AndNoFloat()
        {
            var findings = ClassifyModel();
            string[] names = Names(findings,
                MoneyColumnStorageVerdict.BinaryFloatingClr);
            Assert.True(names.Length <= 22,
                "أعمدة double غير النسب زادت عن 22: "
                + string.Join("، ", names));
            Assert.DoesNotContain(findings,
                f => f.Column.ClrTypeName == "Single");
        }

        [Fact]
        public void Plan4Tables_HaveZeroMigrationDebt()
        {
            var findings = ClassifyModel();
            string[] debt = findings
                .Where(f => f.NeedsMigration
                    && f.Column.Table.StartsWith(
                        "Plan4", StringComparison.Ordinal))
                .Select(f => f.Column.Table + "."
                    + f.Column.Column)
                .ToArray();
            Assert.True(debt.Length == 0,
                "دين decimal في Plan4: "
                + string.Join("، ", debt));
        }
    }

    /// <summary>
    /// مقارنة دمج المزامنة الثلاثي: عدد صحيح مقابل REAL
    /// بلا مرور بـdouble، فلا تتساوى قيمتان مختلفتان فوق
    /// 2^53 ويبتلع الدمج تغييرًا حقيقيًا صامتًا.
    /// </summary>
    public class MergeValuesEqualDecimalTests
    {
        [Fact]
        public void LongVsDouble_Above2To53_NotFalselyEqual()
        {
            Assert.False(ThreeWayMergeService.ValuesEqual(
                9007199254740993L, 9007199254740992.0));
            Assert.False(ThreeWayMergeService.ValuesEqual(
                9007199254740992.0, 9007199254740993L));
            Assert.True(ThreeWayMergeService.ValuesEqual(
                9007199254740992L, 9007199254740992.0));
        }

        [Fact]
        public void LongVsFloating_ExactCasesUnchanged()
        {
            Assert.True(ThreeWayMergeService.ValuesEqual(1L, 1.0));
            Assert.True(ThreeWayMergeService.ValuesEqual(1.0, 1L));
            Assert.True(ThreeWayMergeService.ValuesEqual(0L, -0.0));
            Assert.True(ThreeWayMergeService.ValuesEqual(
                long.MinValue, -9223372036854775808.0));
            Assert.False(ThreeWayMergeService.ValuesEqual(1L, 1.5));
            Assert.False(ThreeWayMergeService.ValuesEqual(
                1L, double.NaN));
            Assert.False(ThreeWayMergeService.ValuesEqual(
                1L, double.PositiveInfinity));
            Assert.False(ThreeWayMergeService.ValuesEqual(
                long.MaxValue, 9223372036854775808.0));
        }

        [Fact]
        public void DoubleVsDouble_AndTextDecimal_Unchanged()
        {
            Assert.True(ThreeWayMergeService.ValuesEqual(
                80169.98, 80169.98));
            Assert.False(ThreeWayMergeService.ValuesEqual(
                80169.98, 80169.99));
            Assert.True(ThreeWayMergeService.ValuesEqual(
                "80169.98", "80169.98"));
            // نص decimal مقابل REAL: غير متساويين كما كان
            // (اتجاه آمن: تعارض معلن لا ابتلاع صامت).
            Assert.False(ThreeWayMergeService.ValuesEqual(
                "80169.98", 80169.98));
        }
    }
}
