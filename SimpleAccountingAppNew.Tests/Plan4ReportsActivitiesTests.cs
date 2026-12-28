using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Plan4.Activities;
using SimpleAccountingAppNew.Services.Plan4.Foundations;
using SimpleAccountingAppNew.Services.Plan4.Reports;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مهام 37/38/40: محرك مقاييس موحد فوق لوحة الصباح،
    /// سطحا رئيسية/تصدير من لقطة واحدة، سجل أنشطة نواة محفوظ
    /// على كل سجل، وأسس مفككة (شركة/مهني/إعدادات). بيانات
    /// مصطنعة فقط — لا قاعدة حقيقية ولا ملفات خارج مؤقت.
    /// </summary>
    public class Plan4ReportsActivitiesTests
    {
        private static readonly DateTime AsOf = new(2026, 12, 28, 9, 0, 0);

        private static FoundationContext Foundation() => new(
            new CompanyContext("company-1", "مكتب تجريبي",
                whatsApp: "01000000000", website: "example.test"),
            new ProfessionalIdentity("مهندس تجريبي", "مهندس مدني",
                "قيد 1/2"),
            new SettingsContext("egp", "ar-EG", 2));

        private static MorningBoardSnapshot Board() => new()
        {
            Date = AsOf.Date,
            Treasury = new TreasuryBalanceBreakdown
            {
                Cash = 1000m, Bank = 2000m, Wallet = 500m, Custody = 500m
            },
            ClientReceivablesTotal = 7000m,
            ClientReceivablesCount = 3,
            SupplierDueTotal = 4000m,
            SupplierDueCount = 2,
            OpenCustodyCount = 1,
            StalledLicensesCount = 2,
            UrgentStalledLicensesCount = 1,
            ExpiringContractsCount = 4,
            ExpiredContractsCount = 1,
            ExpiringDocumentsCount = 5,
            ExpiredDocumentsCount = 2
        };

        private static MetricSnapshot Evaluate(MorningBoardSnapshot board)
        {
            var registry = MorningMetricCatalog.CreateRegistry();
            return MetricEngine.Evaluate(registry,
                new[] { MorningMetricCatalog.CreateProvider(board) },
                new MetricContext(Foundation(), AsOf));
        }

        // ---------- مهمة 37: تعريفات ومحرك ----------

        [Fact]
        public void Catalog_EveryDefinitionHasFormulaAndSource()
        {
            var registry = MorningMetricCatalog.CreateRegistry();
            Assert.Equal(10, registry.All.Count);
            Assert.All(registry.All, d =>
            {
                Assert.False(string.IsNullOrWhiteSpace(d.Formula));
                Assert.False(string.IsNullOrWhiteSpace(d.Source));
                Assert.True(d.Version >= 1);
            });
        }

        [Fact]
        public void Engine_ValuesComeFromBoardUnchanged()
        {
            var snapshot = Evaluate(Board());
            Assert.Equal(4000m,
                snapshot.Get(MorningMetricCatalog.TreasuryTotal).Value);
            Assert.Equal(3500m,
                snapshot.Get(MorningMetricCatalog.TreasuryAvailable).Value);
            Assert.Equal(7000m,
                snapshot.Get(MorningMetricCatalog.ClientsReceivables).Value);
            Assert.Equal(0.125m,
                snapshot.Get(MorningMetricCatalog.TreasuryCustodyShare).Value);
            Assert.Equal("company-1", snapshot.CompanyId);
        }

        [Fact]
        public void Engine_ZeroTreasuryShareIsNoDataNotZero()
        {
            var board = new MorningBoardSnapshot
            {
                Date = AsOf.Date,
                Treasury = new TreasuryBalanceBreakdown()
            };
            var share = Evaluate(board)
                .Get(MorningMetricCatalog.TreasuryCustodyShare);
            Assert.Equal(MetricState.NoData, share.State);
            Assert.Null(share.Value);
        }

        [Fact]
        public void Registry_DuplicateKeyRejected()
        {
            var registry = MorningMetricCatalog.CreateRegistry();
            Assert.Throws<InvalidOperationException>(() =>
                registry.Register(MorningMetricCatalog.Definitions[0]));
        }

        [Fact]
        public void Engine_MissingProviderIsExplicitNoData()
        {
            var registry = MorningMetricCatalog.CreateRegistry();
            var snapshot = MetricEngine.Evaluate(registry,
                Array.Empty<IMetricProvider>(),
                new MetricContext(Foundation(), AsOf),
                new[] { MorningMetricCatalog.TreasuryTotal });
            var value = snapshot.Get(MorningMetricCatalog.TreasuryTotal);
            Assert.Equal(MetricState.NoData, value.State);
            Assert.Null(value.Value);
        }

        [Fact]
        public void Engine_TwoProvidersSameKeyRejected()
        {
            var registry = MorningMetricCatalog.CreateRegistry();
            Assert.Throws<InvalidOperationException>(() =>
                MetricEngine.Evaluate(registry,
                    new IMetricProvider[]
                    {
                        MorningMetricCatalog.CreateProvider(Board()),
                        MorningMetricCatalog.CreateProvider(Board())
                    },
                    new MetricContext(Foundation(), AsOf)));
        }

        [Fact]
        public void Engine_UnknownRequestedKeyThrows()
        {
            var registry = MorningMetricCatalog.CreateRegistry();
            Assert.Throws<KeyNotFoundException>(() =>
                MetricEngine.Evaluate(registry,
                    Array.Empty<IMetricProvider>(),
                    new MetricContext(Foundation(), AsOf),
                    new[] { "treasury.unknown" }));
        }

        private sealed class ThrowingProvider : IMetricProvider
        {
            public ThrowingProvider(string key) => Keys = new[] { key };
            public IReadOnlyCollection<string> Keys { get; }
            public MetricValue Compute(string key, MetricContext context) =>
                throw new InvalidOperationException("عطل مصطنع");
        }

        private sealed class FixedProvider : IMetricProvider
        {
            private readonly decimal _value;
            public FixedProvider(string key, decimal value)
            {
                Keys = new[] { key };
                _value = value;
            }
            public IReadOnlyCollection<string> Keys { get; }
            public MetricValue Compute(string key, MetricContext context) =>
                MetricValue.Ready(key, _value);
        }

        [Fact]
        public void Engine_ThrowingProviderBecomesErrorValue()
        {
            var registry = new MetricRegistry()
                .Register(new MetricDefinition("test.metric", "مقياس تجريبي",
                    MetricKind.Count, "مرة", "عدّ", "اختبار"))
                .Register(new MetricDefinition("test.ok", "مقياس سليم",
                    MetricKind.Count, "مرة", "عدّ", "اختبار"));
            var snapshot = MetricEngine.Evaluate(registry,
                new IMetricProvider[]
                {
                    new ThrowingProvider("test.metric"),
                    new FixedProvider("test.ok", 7m)
                },
                new MetricContext(Foundation(), AsOf));
            var value = snapshot.Get("test.metric");
            Assert.Equal(MetricState.Error, value.State);
            Assert.Contains("عطل مصطنع", value.ErrorText);
            // فشل مقياس لا يسقط باقي اللقطة.
            Assert.Equal(7m, snapshot.Get("test.ok").Value);
        }

        // ---------- مهمة 37: سطحان من لقطة واحدة ----------

        [Fact]
        public void Surfaces_HomeCardsAndReportShareSameNumbers()
        {
            var registry = MorningMetricCatalog.CreateRegistry();
            var snapshot = Evaluate(Board());
            var keys = new[]
            {
                MorningMetricCatalog.TreasuryAvailable,
                MorningMetricCatalog.ClientsReceivables
            };

            var cards = MetricSurfaces.ToHomeKpis(snapshot, registry, keys);
            Assert.Equal("3,500 ج.م", cards[0].ValueText);
            Assert.Equal("7,000 ج.م", cards[1].ValueText);
            Assert.Equal(HomeRouteKeys.Treasury, cards[0].RouteKey);

            var document = MetricSurfaces.ToReportDocument(
                snapshot, registry, Foundation(),
                "مؤشرات اليوم", "مؤشرات_اليوم", AsOf, keys);
            Assert.Empty(document.Validate());
            Assert.Equal("مكتب تجريبي", document.Header.OfficeName);
            var summary = Assert.IsType<SummarySection>(
                document.Sections[0]);
            Assert.Equal(3500m, summary.Metrics[0].Value.Number);
            Assert.Equal(7000m, summary.Metrics[1].Value.Number);
            var definitions = Assert.IsType<TableSection>(
                document.Sections[1]);
            Assert.Equal(2, definitions.Rows.Count);
        }

        // ---------- مهمة 40: أسس مفككة ----------

        [Fact]
        public void Foundations_SeparateAndValidated()
        {
            var foundation = Foundation();
            Assert.Equal("EGP", foundation.Settings.Currency);
            Assert.Equal("مهندس تجريبي — مهندس مدني (قيد 1/2)",
                foundation.Professional!.SignatureLine);
            var header = foundation.ToReportHeader(
                "عنوان", "نوع", AsOf);
            Assert.Equal("01000000000", header.OfficeWhatsApp);
            Assert.Equal("مهندس تجريبي", header.UserName);

            Assert.Throws<ArgumentException>(
                () => new CompanyContext("", "مكتب"));
            Assert.Throws<ArgumentException>(
                () => new SettingsContext("EG"));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SettingsContext(decimalPlaces: 9));
        }

        // ---------- مهمة 38: أنشطة نواة على كل سجل ----------

        private static RecordActivityEntry Activity(string id,
            string entityKey, DateTime atUtc, string summary = "نشاط") =>
            new(id, new RecordRef("Client", entityKey),
                RecordActivityKind.Note, atUtc, "مستخدم تجريبي", summary);

        [Fact]
        public void Activities_InMemoryAppendIdempotentAndPerRecord()
        {
            var store = new InMemoryRecordActivityStore();
            var at = new DateTime(2026, 12, 28, 8, 0, 0,
                DateTimeKind.Utc);
            Assert.True(store.Append(Activity("a1", "C-1", at)));
            Assert.False(store.Append(Activity("a1", "C-1", at)));
            Assert.True(store.Append(
                Activity("a2", "C-2", at.AddHours(1))));
            Assert.Single(store.ForRecord(new RecordRef("Client", "C-1")));
            Assert.Equal(2, store.ForPeriod(
                at.Date, at.Date.AddDays(1)).Count);
        }

        [Fact]
        public void Activities_AuditTrailMergesWithoutDuplication()
        {
            var audit = new AuditEntry
            {
                Id = "audit-1",
                EntityType = "Client",
                EntityKey = "C-1",
                Action = "Updated",
                Summary = "تعديل عميل تجريبي",
                OccurredAtUtc = new DateTime(2026, 12, 28, 7, 0, 0,
                    DateTimeKind.Utc),
                ActorUsername = "مستخدم تجريبي",
                CorrelationId = "corr-1"
            };
            var fromAudit = RecordActivityTimeline.FromAuditEntry(audit);
            Assert.Equal("audit:audit-1", fromAudit.Id);
            Assert.Equal(RecordActivitySource.AuditTrail, fromAudit.Source);

            var merged = RecordActivityTimeline.Merge(
                new[] { fromAudit }, new[] { fromAudit });
            Assert.Single(merged);
        }

        [Fact]
        public void Activities_JsonlStorePersistsAndReportsCorruptLines()
        {
            var path = Path.Combine(Path.GetTempPath(),
                "plan4-activities-" + Guid.NewGuid().ToString("N"),
                "activities.jsonl");
            try
            {
                var at = new DateTime(2026, 12, 28, 8, 0, 0,
                    DateTimeKind.Utc);
                var store = new JsonlRecordActivityStore(path);
                Assert.True(store.Append(Activity("a1", "C-1", at)));
                Assert.False(store.Append(Activity("a1", "C-1", at)));
                File.AppendAllText(path, "{سطر تالف\n");

                var reopened = new JsonlRecordActivityStore(path);
                var loaded = reopened.Load();
                Assert.Single(loaded.Entries);
                Assert.Equal(new[] { 2 }, loaded.CorruptLineNumbers);
                Assert.Single(reopened.ForRecord(
                    new RecordRef("Client", "C-1")));
                // الإضافة بعد إعادة الفتح لا تكرر الموجود.
                Assert.False(reopened.Append(Activity("a1", "C-1", at)));
            }
            finally
            {
                var directory = Path.GetDirectoryName(path);
                if (directory != null && Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        // ---------- مهمة 38: شاشة اليوم الواحدة ----------

        [Fact]
        public void Today_MergesMetricsHomeAndActivities()
        {
            var registry = MorningMetricCatalog.CreateRegistry();
            var snapshot = Evaluate(Board());
            var home = new HomeDashboardSnapshot
            {
                Date = AsOf.Date,
                AttentionTotal = 0
            };
            var dayStart = new DateTime(2026, 12, 27, 22, 0, 0,
                DateTimeKind.Utc);
            var activities = new[]
            {
                Activity("in", "C-1", dayStart.AddHours(2)),
                Activity("before", "C-1", dayStart.AddMinutes(-1)),
                Activity("after", "C-1", dayStart.AddDays(1))
            };
            var today = TodayBoard.Build(snapshot, registry, home,
                activities, dayStart, dayStart.AddDays(1));
            Assert.Equal(4, today.Cards.Count);
            Assert.Equal("3,500 ج.م", today.Cards[0].ValueText);
            Assert.Equal(1, today.ActivitiesTodayTotal);
            Assert.Equal("in", today.ActivitiesToday.Single().Id);
        }
    }
}
