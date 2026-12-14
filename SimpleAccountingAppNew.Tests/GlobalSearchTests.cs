using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>اختبارات البحث الشامل (بند 10) — بيانات اصطناعية فقط، قراءة فقط.</summary>
    public class GlobalSearchTests
    {
        private static GlobalSearchData Sample() => new()
        {
            Clients = new[]
            {
                new ClientSearchEntry(1, "C-58", "أحمد إبراهيم الشاذلي", "0100 084-3041", "297", "33", "1"),
                new ClientSearchEntry(2, "C-59", "فاطمة الزهراء", "01112223334", "12", "33", "2"),
            },
            Suppliers = new[]
            {
                new SupplierSearchEntry(7, "شركة النور للحديد", "مورد", "01223334445"),
            },
            Invoices = new[]
            {
                new InvoiceSearchEntry(9, "INV-100", "شركة النور للحديد", "أحمد إبراهيم الشاذلي",
                    new DateTime(2026, 1, 5), 15000m),
            },
            Contracts = new[]
            {
                new ContractSearchEntry(11, "LIC-2026-004", "فاطمة الزهراء", "عقد ترخيص",
                    new DateTime(2026, 2, 1)),
            },
            LicenseRequests = new[]
            {
                new LicenseSearchEntry(13, "ترخيص بناء قطعة 297", "أحمد إبراهيم الشاذلي",
                    "نشطة", "LIC-NO-77", "ترخيص بناء"),
            }
        };

        [Theory]
        [InlineData("أحمد", "احمد")]
        [InlineData("إبراهيم", "ابراهيم")]
        [InlineData("فاطمة", "فاطمه")]
        [InlineData("الشاذلى", "الشاذلي")]
        [InlineData("مُحَمَّد", "محمد")]
        [InlineData("٣٣", "33")]
        [InlineData("  أحمد   إبراهيم ", "احمد ابراهيم")]
        public void Normalize_ArabicVariants(string input, string expected) =>
            Assert.Equal(expected, GlobalSearchService.Normalize(input));

        [Fact]
        public void Search_ClientByNameWithoutHamza_AndSummary()
        {
            var r = GlobalSearchService.Search(Sample(), "احمد ابراهيم");
            var hit = Assert.Single(r.Hits, h => h.Kind == GlobalSearchKind.Client);
            Assert.Equal(1, hit.Id);
            Assert.Equal("عميل", hit.KindLabel);
            Assert.Contains("كود C-58", hit.Summary);
            Assert.Contains("قطعة 297", hit.Summary);
            Assert.Contains("حي 33", hit.Summary);
            Assert.False(hit.OpensExactItem); // صفحة العملاء لا تقبل معرفًا
        }

        [Fact]
        public void Search_ClientByCodePhonePieceNeighborhood()
        {
            Assert.Contains(GlobalSearchService.Search(Sample(), "C-59").Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 2);
            // هاتف بلا فواصل يطابق هاتفًا بفواصل، وبأرقام عربية أيضًا
            Assert.Contains(GlobalSearchService.Search(Sample(), "01000843041").Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 1);
            Assert.Contains(GlobalSearchService.Search(Sample(), "٠١١١٢٢٢٣٣٣٤").Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 2);
            Assert.Contains(GlobalSearchService.Search(Sample(), "297").Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 1);
        }

        [Fact]
        public void Search_SupplierInvoiceContractLicense_Classified()
        {
            var bySupplier = GlobalSearchService.Search(Sample(), "النور");
            Assert.Contains(bySupplier.Hits, h => h.Kind == GlobalSearchKind.Supplier && h.Id == 7);
            Assert.Contains(bySupplier.Hits, h => h.Kind == GlobalSearchKind.PurchaseInvoice && h.Id == 9);

            var byInvoiceNo = GlobalSearchService.Search(Sample(), "INV-100");
            var inv = Assert.Single(byInvoiceNo.Hits);
            Assert.Equal(GlobalSearchKind.PurchaseInvoice, inv.Kind);
            Assert.Contains("15,000.00 جنيه", inv.Summary);

            var byContract = GlobalSearchService.Search(Sample(), "LIC-2026-004");
            var contract = Assert.Single(byContract.Hits, h => h.Kind == GlobalSearchKind.Contract);
            Assert.Contains("فاطمة الزهراء", contract.Summary);

            var byLicense = GlobalSearchService.Search(Sample(), "LIC-NO-77");
            var license = Assert.Single(byLicense.Hits);
            Assert.Equal(GlobalSearchKind.LicenseRequest, license.Kind);
            Assert.True(license.OpensExactItem); // WorkflowDetailsWindow يقبل معرفًا
        }

        [Fact]
        public void Search_TehMarboutaQuery_MatchesHehAndViceVersa()
        {
            Assert.Contains(GlobalSearchService.Search(Sample(), "فاطمه").Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 2);
            Assert.Contains(GlobalSearchService.Search(Sample(), "فاطمة").Hits,
                h => h.Kind == GlobalSearchKind.Contract && h.Id == 11);
        }

        [Fact]
        public void Search_TooShortOrNoMatch_ReturnsEmpty()
        {
            Assert.Empty(GlobalSearchService.Search(Sample(), "أ").Hits);
            Assert.Empty(GlobalSearchService.Search(Sample(), "  ").Hits);
            var none = GlobalSearchService.Search(Sample(), "غيرموجودأبدا");
            Assert.Empty(none.Hits);
            Assert.Equal(0, none.TotalMatches);
            Assert.False(none.Truncated);
        }

        [Fact]
        public void Search_PerKindLimit_TruncatesAndDeclares()
        {
            var many = new GlobalSearchData
            {
                Clients = Enumerable.Range(1, 30)
                    .Select(i => new ClientSearchEntry(i, $"C-{i}", $"عميل تجريبي {i}",
                        null, null, null, null)).ToList()
            };
            var r = GlobalSearchService.Search(many, "تجريبي", perKindLimit: 20);
            Assert.Equal(20, r.Hits.Count);
            Assert.Equal(30, r.TotalMatches);
            Assert.True(r.Truncated);
            Assert.Equal(20, r.PerKindLimit);
        }

        [Fact]
        public void Search_ExactCodeRanksBeforeContains()
        {
            var data = new GlobalSearchData
            {
                Clients = new[]
                {
                    new ClientSearchEntry(1, "XC-58Y", "أول", null, null, null, null),
                    new ClientSearchEntry(2, "C-58", "ثانٍ", null, null, null, null),
                }
            };
            var r = GlobalSearchService.Search(data, "C-58");
            Assert.Equal(2, r.Hits[0].Id);
        }

        /// <summary>هارنس اصطناعي: SearchAsync على قاعدة InMemory — قراءة فقط بلا تعديل.</summary>
        [Fact]
        public async Task SearchAsync_InMemoryDb_FindsAllKinds_AndDoesNotModify()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            using var db = new AppDbContext(options);
            var client = new Client
            {
                ID = 1, ClientCode = "C-58", OwnerName = "أحمد إبراهيم",
                PhoneNumber = "01000843041", PieceNumber = "297", NeighborhoodNumber = "33"
            };
            var supplier = new SupplierOrContractor
            { ID = 7, Name = "شركة النور", Type = "مورد", PhoneNumber = "01223334445" };
            db.Clients.Add(client);
            db.SuppliersOrContractors.Add(supplier);
            db.PurchaseInvoices.Add(new PurchaseInvoice
            {
                ID = 9, InvoiceNumber = "INV-100", SupplierOrContractorId = 7,
                ClientId = 1, TotalAmount = 15000m, InvoiceDate = new DateTime(2026, 1, 5)
            });
            db.ProfessionalLicenseContracts.Add(new ProfessionalLicenseContract
            {
                ID = 11, ContractNumber = "LIC-2026-004", ClientId = 1,
                ContractDate = new DateTime(2026, 2, 1)
            });
            db.WorkflowTypes.Add(new WorkflowType { Id = 3, Name = "ترخيص بناء" });
            db.Workflows.Add(new Workflow
            {
                Id = 13, ClientId = 1, WorkflowTypeId = 3, TemplateId = 1,
                Title = "ترخيص بناء قطعة 297", Status = "نشطة"
            });
            db.LicenseDetails.Add(new LicenseDetail
            { Id = 1, WorkflowId = 13, LicenseNumber = "LIC-NO-77" });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var r = await GlobalSearchService.SearchAsync(db, "احمد");
            Assert.Contains(r.Hits, h => h.Kind == GlobalSearchKind.Client && h.Id == 1);
            Assert.Contains(r.Hits, h => h.Kind == GlobalSearchKind.PurchaseInvoice && h.Id == 9);
            Assert.Contains(r.Hits, h => h.Kind == GlobalSearchKind.Contract && h.Id == 11);
            Assert.Contains(r.Hits, h => h.Kind == GlobalSearchKind.LicenseRequest && h.Id == 13);

            var byLicenseNo = await GlobalSearchService.SearchAsync(db, "LIC-NO-77");
            Assert.Contains(byLicenseNo.Hits,
                h => h.Kind == GlobalSearchKind.LicenseRequest && h.OpensExactItem);

            // لا تعديل بيانات: لا كيانات متعقبة معدّلة بعد البحث
            Assert.DoesNotContain(db.ChangeTracker.Entries(),
                e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
            Assert.Equal(1, await db.Clients.CountAsync());
        }
    }
}
