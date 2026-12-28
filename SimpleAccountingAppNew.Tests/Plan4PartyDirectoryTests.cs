using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.ServiceProviders;
using SimpleAccountingAppNew.Services.Plan4.Parties;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مهمة 35: الطرف الموحّد فوق سجلات الأطراف
    /// السبعة قراءة/ربط بلا حذف ولا ترحيل مدمر ولا فقد
    /// تاريخ — بناء الدليل بأدوار متحدة ومصادر ظاهرة،
    /// كشف تكرار عبر المصادر، دمج آمن برابط محفوظ يمرّ
    /// بحارس الدمج، وفكّ الرابط تراجعًا كاملًا. بيانات
    /// اصطناعية فقط، وقاعدة InMemory معزولة للاختبار.
    /// </summary>
    public class Plan4PartyDirectoryTests
    {
        private const string Phone = "01012345678";
        private const string NationalId = "29001011234567";

        private static PartySourceRecord Source(
            PartySourceKind kind, long id, string name = "طرف اصطناعي") =>
            new(kind, id, name);

        // ---------- بناء الدليل النقي ----------

        [Fact]
        public void Build_SevenSourcesSevenRolesNoRecordLost()
        {
            var sources = new[]
            {
                Source(PartySourceKind.Client, 1),
                Source(PartySourceKind.SupplierOrContractor, 2) with
                {
                    Roles = PartyRole.Supplier | PartyRole.Contractor
                },
                Source(PartySourceKind.ServiceProvider, 3),
                Source(PartySourceKind.Engineer, 4),
                Source(PartySourceKind.Partner, 5),
                Source(PartySourceKind.UnitOwner, 6),
                Source(PartySourceKind.Plan4UnitOwner, 7)
            };

            var result = PartyDirectoryBuilder.Build(
                sources, Array.Empty<PartyLink>());

            Assert.Equal(7, result.Views.Count);
            Assert.Equal(7, result.Views.Sum(v => v.Sources.Count));
            var roles = result.Views.Aggregate(
                PartyRole.None, (all, v) => all | v.Party.Roles);
            Assert.Equal(PartyRoles.KnownMask, roles);
            Assert.Empty(result.Problems);
        }

        [Fact]
        public void Build_LinkUnitesRolesPhonesAndHistorySources()
        {
            var sources = new[]
            {
                Source(PartySourceKind.Client, 1, "الاسم الكامل") with
                {
                    Phone = Phone, NationalId = NationalId,
                    Detail = "C-1"
                },
                Source(PartySourceKind.SupplierOrContractor, 2, "الاسم") with
                {
                    Roles = PartyRole.Contractor,
                    Phone = "+20 101 234 5678"
                },
                Source(PartySourceKind.UnitOwner, 6, "الاسم") with
                {
                    Phone = "01112345678", Detail = "وحدة 12"
                }
            };
            var links = new[]
            {
                new PartyLink("supplier:2", "client:1",
                    "نفس الشخص", "معتمِد اصطناعي", DateTimeOffset.Now),
                new PartyLink("unit:6", "supplier:2",
                    "نفس الشخص", "معتمِد اصطناعي", DateTimeOffset.Now)
            };
            var footprints = new Dictionary<string, PartyFinancialFootprint>
            {
                ["client:1"] = new("client:1", 3, 1, 0m),
                ["supplier:2"] = new("supplier:2", 2, 0, 0m),
                ["unit:6"] = new("unit:6", 1, 4, 0m)
            };

            var result = PartyDirectoryBuilder.Build(
                sources, links, footprints);

            var view = Assert.Single(result.Views);
            Assert.Equal("client:1", view.RootKey);
            Assert.Equal("الاسم الكامل", view.Party.DisplayName);
            Assert.Equal(
                PartyRole.Client | PartyRole.Contractor
                    | PartyRole.UnitOwner,
                view.Party.Roles);
            // الهاتف المكرر بصيغتين مرة واحدة، والثاني محفوظ.
            Assert.Equal(2, view.Party.Phones.Count);
            Assert.Equal(NationalId, view.Party.NationalId);
            // كل المصادر ظاهرة وبصمتها مجموعة: لا تاريخ يختفي.
            Assert.Equal(3, view.Sources.Count);
            Assert.Contains("عميل #1", view.SourcesText);
            Assert.Contains("وحدة 12", view.SourcesText);
            Assert.Equal(6, view.Footprint.TransactionCount);
            Assert.Equal(5, view.Footprint.ContractCount);
            Assert.Empty(result.Duplicates);
        }

        [Fact]
        public void Build_DanglingSelfAndCycleLinksAreProblemsNotApplied()
        {
            var sources = new[]
            {
                Source(PartySourceKind.Client, 1),
                Source(PartySourceKind.Partner, 5)
            };
            var links = new[]
            {
                new PartyLink("client:1", "client:1",
                    "ذاتي", "أ", DateTimeOffset.Now),
                new PartyLink("partner:5", "client:99",
                    "معلّق", "أ", DateTimeOffset.Now),
                new PartyLink("client:1", "partner:5",
                    "دورة", "أ", DateTimeOffset.Now),
                new PartyLink("partner:5", "client:1",
                    "دورة", "أ", DateTimeOffset.Now)
            };

            var result = PartyDirectoryBuilder.Build(sources, links);

            Assert.Equal(2, result.Views.Count);
            Assert.Equal(2, result.Views.Sum(v => v.Sources.Count));
            Assert.Contains(result.Problems,
                p => p.Contains("ذاتي"));
            Assert.Contains(result.Problems,
                p => p.Contains("معلّق"));
        }

        [Fact]
        public void Build_DuplicateDetectionAcrossSourcesMasked()
        {
            var sources = new[]
            {
                Source(PartySourceKind.Client, 1) with
                {
                    NationalId = NationalId
                },
                Source(PartySourceKind.Engineer, 4) with
                {
                    NationalId = NationalId
                },
                Source(PartySourceKind.Partner, 5)
            };

            var result = PartyDirectoryBuilder.Build(
                sources, Array.Empty<PartyLink>());

            var match = Assert.Single(result.Duplicates);
            Assert.Equal(PartyDuplicateKind.NationalId, match.Kind);
            Assert.Equal(PartyDuplicateStrength.Strong, match.Strength);
            Assert.DoesNotContain(NationalId, match.MaskedValue);
        }

        [Fact]
        public void Build_ConflictingNationalIdsInsideLinkAreAnnounced()
        {
            var sources = new[]
            {
                Source(PartySourceKind.Client, 1) with
                {
                    NationalId = NationalId
                },
                Source(PartySourceKind.Engineer, 4) with
                {
                    NationalId = "30102011234567"
                }
            };
            var links = new[]
            {
                new PartyLink("engineer:4", "client:1",
                    "ربط", "أ", DateTimeOffset.Now)
            };

            var result = PartyDirectoryBuilder.Build(sources, links);

            Assert.Single(result.Views);
            Assert.Contains(result.Problems,
                p => p.Contains("تعارض الرقم القومي"));
            Assert.DoesNotContain(result.Problems,
                p => p.Contains(NationalId));
        }

        [Fact]
        public void SupplierRoles_FromExistingTypeText()
        {
            Assert.Equal(PartyRole.Supplier,
                PartyDirectoryService.SupplierRoles("مورد"));
            Assert.Equal(PartyRole.Contractor,
                PartyDirectoryService.SupplierRoles("مقاول"));
            Assert.Equal(PartyRole.Contractor,
                PartyDirectoryService.SupplierRoles("صنايعي"));
            Assert.Equal(
                PartyRole.Supplier | PartyRole.Contractor,
                PartyDirectoryService.SupplierRoles("مورد ومقاول"));
            Assert.Equal(PartyRole.Supplier,
                PartyDirectoryService.SupplierRoles("أخرى"));
            Assert.Equal(PartyRole.Supplier,
                PartyDirectoryService.SupplierRoles(null));
        }

        // ---------- ترميز الروابط ----------

        [Fact]
        public void LinkStore_EncodeDecodeRoundTripWithinColumnLimit()
        {
            var links = Enumerable.Range(1, 40).Select(i =>
                new PartyLink(
                    "client:" + i, "supplier:" + i,
                    "سبب طويل فيه\tجدولة وسطر\nجديد " + i,
                    "معتمِد " + i,
                    new DateTimeOffset(2026, 12, 28, 1, 2, 3,
                        TimeSpan.FromHours(2)))).ToList();

            var chunks = PartyLinkStore.Encode(links);

            Assert.All(chunks, c => Assert.True(c.Length <= 500));
            Assert.True(PartyLinkStore.TryDecode(
                string.Concat(chunks), out var decoded));
            Assert.Equal(links.Count, decoded.Count);
            Assert.Equal(links[0].Reason, decoded[0].Reason);
            Assert.Equal(links[0].ApprovedAt, decoded[0].ApprovedAt);
            Assert.False(PartyLinkStore.TryDecode(
                "v9\nتالف", out _));
            Assert.False(PartyLinkStore.TryDecode(null, out _));
        }

        [Fact]
        public void Ui_LoadsRealRecordsAndLinksWithoutDeletingSources()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            string Read(params string[] parts) => File.ReadAllText(
                Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));

            var xaml = Read("Views", "Plan4", "ModulesContent.xaml");
            Assert.Contains("تحميل من السجلات القائمة", xaml);
            Assert.Contains("دمج برابط محفوظ", xaml);
            Assert.Contains("السجلات المصدر", xaml);

            var page = Read(
                "Views", "Plan4", "ModulesContent.Parties.cs");
            Assert.Contains("PartyDirectoryService.Load(", page);
            Assert.Contains("PartyDirectoryService.TryLinkMerge(", page);
            Assert.Contains("PartyDirectoryService.Unlink(", page);

            // طبقة القراءة لا تحذف ولا تعدّل سجل مصدر أبدًا:
            // الحذف الوحيد المسموح أجزاء روابط AppMetaEntries.
            var service = Read("Services", "Plan4", "Parties",
                "PartyDirectoryService.cs");
            Assert.Contains("AsNoTracking()", service);
            Assert.DoesNotContain(".Remove(", service);
            Assert.DoesNotContain("db.SaveChanges", service);
        }

        // ---------- خدمة EF على قاعدة اصطناعية ----------

        private static AppDbContext NewDb()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(
                    "party-directory-" + Guid.NewGuid().ToString("N"))
                .Options;
            var db = new AppDbContext(options);
            db.Database.EnsureCreated();
            return db;
        }

        private static void SeedSevenSources(AppDbContext db)
        {
            db.Clients.Add(new Client
            {
                ID = 1, ClientCode = "C-1",
                OwnerName = "شخص اصطناعي", PhoneNumber = Phone,
                IDCardNumber = NationalId
            });
            db.SuppliersOrContractors.Add(new SupplierOrContractor
            {
                ID = 2, Name = "شخص اصطناعي", Type = "مقاول ومورد",
                PhoneNumber = "+20 101 234 5678"
            });
            db.ServiceProviders.Add(new ServiceProvider
            {
                Id = 3, Name = "مقدم خدمة اصطناعي",
                PhoneNumber = "01212345678"
            });
            db.Engineers.Add(new Engineer
            {
                Id = 4, Name = "مهندس اصطناعي",
                IDCardNumber = NationalId
            });
            db.Partners.Add(new Models.Partner
            {
                Id = 5, Name = "شريك اصطناعي"
            });
            db.OwnersUnits.Add(new OwnersUnit
            {
                Id = 6, AssociationId = 1, UnitCode = "12",
                OwnerName = "مالك اصطناعي", OwnerPhone = "01512345678"
            });
            db.Transactions.Add(new Transaction
            {
                ID = 1, ClientId = 1, Amount = 100m, Item = "حركة اصطناعية"
            });
            db.PurchaseInvoices.Add(new PurchaseInvoice
            {
                ID = 1, SupplierOrContractorId = 2, TotalAmount = 50m
            });
            db.SaveChanges();
        }

        [Fact]
        public void Service_LoadReadsSevenTablesAndDetectsDuplicates()
        {
            using var db = NewDb();
            SeedSevenSources(db);

            var result = PartyDirectoryService.Load(db);

            Assert.Equal(6, result.Directory.Views.Count);
            var roles = result.Directory.Views.Aggregate(
                PartyRole.None, (all, v) => all | v.Party.Roles);
            Assert.Equal(PartyRoles.KnownMask, roles);
            // العميل والمهندس برقم قومي واحد، والعميل
            // والمقاول بهاتف واحد بصيغتين.
            Assert.Contains(result.Directory.Duplicates,
                d => d.Kind == PartyDuplicateKind.NationalId);
            Assert.Contains(result.Directory.Duplicates,
                d => d.Kind == PartyDuplicateKind.Phone);
            var client = result.Directory.Views.Single(
                v => v.RootKey == "client:1");
            Assert.Equal(1, client.Footprint.TransactionCount);
        }

        [Fact]
        public void Service_LinkMergeNeedsApprovalWhenBothHaveHistory()
        {
            using var db = NewDb();
            SeedSevenSources(db);
            var loaded = PartyDirectoryService.Load(db);
            var client = loaded.Directory.Views.Single(
                v => v.RootKey == "client:1");
            var supplier = loaded.Directory.Views.Single(
                v => v.RootKey == "supplier:2");

            // للطرفين حركات: بلا سبب ومعتمِد يرفض الحارس
            // ولا يُحفظ رابط ولا يتغير سجل مصدر.
            var refused = PartyDirectoryService.TryLinkMerge(
                db, client, supplier, null, null);
            Assert.False(refused.Saved);
            Assert.Contains(
                PartyMergeBlocker.BothHaveFinancialMovements,
                refused.Assessment.Blockers);
            Assert.Empty(PartyLinkStore.Load(db).Links);

            var saved = PartyDirectoryService.TryLinkMerge(
                db, client, supplier,
                "نفس الشخص برقم الهاتف نفسه", "معتمِد اصطناعي");
            Assert.True(saved.Saved);

            var after = PartyDirectoryService.Load(db);
            var merged = after.Directory.Views.Single(
                v => v.RootKey == "client:1");
            Assert.Equal(2, merged.Sources.Count);
            Assert.True(merged.Party.HasRole(PartyRole.Client));
            Assert.True(merged.Party.HasRole(PartyRole.Contractor));
            Assert.True(merged.Party.HasRole(PartyRole.Supplier));
            Assert.Equal(2, merged.Footprint.TransactionCount);
            // التاريخ في جداوله الأصلية كما هو: لا حذف ولا نقل.
            Assert.Equal(1, db.Clients.Count());
            Assert.Equal(1, db.SuppliersOrContractors.Count());
            Assert.Equal(1, db.Transactions.Count());
            Assert.Equal(1, db.PurchaseInvoices.Count());
            Assert.Equal(1,
                db.Transactions.Single().ClientId);
            Assert.Equal(2,
                db.PurchaseInvoices.Single().SupplierOrContractorId);

            // فكّ الرابط تراجع كامل إلى العرض السابق.
            Assert.True(PartyDirectoryService.Unlink(db, "supplier:2"));
            var restored = PartyDirectoryService.Load(db);
            Assert.Equal(6, restored.Directory.Views.Count);
            Assert.False(PartyDirectoryService.Unlink(db, "supplier:2"));
        }

        [Fact]
        public void Service_LinkPersistsAcrossContexts()
        {
            var name = "party-links-" + Guid.NewGuid().ToString("N");
            AppDbContext Open() => new(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseInMemoryDatabase(name).Options);

            using (var db = Open())
            {
                db.Database.EnsureCreated();
                SeedSevenSources(db);
                var loaded = PartyDirectoryService.Load(db);
                var partner = loaded.Directory.Views.Single(
                    v => v.RootKey == "partner:5");
                var provider = loaded.Directory.Views.Single(
                    v => v.RootKey == "provider:3");
                // بلا حركات مالية متعارضة: الربط بلا خطة.
                var result = PartyDirectoryService.TryLinkMerge(
                    db, partner, provider, null, null);
                Assert.True(result.Saved);
            }

            using (var db = Open())
            {
                var loaded = PartyDirectoryService.Load(db);
                var merged = loaded.Directory.Views.Single(
                    v => v.RootKey == "partner:5");
                Assert.Equal(2, merged.Sources.Count);
                Assert.True(merged.Party.HasRole(PartyRole.Partner));
                Assert.True(
                    merged.Party.HasRole(PartyRole.ServiceProvider));
                Assert.Single(loaded.Links);
            }
        }
    }
}
