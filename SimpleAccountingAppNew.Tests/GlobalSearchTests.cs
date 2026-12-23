using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>اختبارات البحث الشامل (بند 11) — بيانات اصطناعية فقط، قراءة فقط.</summary>
    [Collection("PermissionService")]
    public class GlobalSearchTests
    {
        // اختصار: البحث بدور مدير ما لم يُذكر دور آخر صراحة في الاختبار
        private static GlobalSearchResult Search(GlobalSearchData data, string query,
            int perKindLimit = GlobalSearchService.DefaultPerKindLimit,
            UserRole? role = UserRole.Admin) =>
            GlobalSearchService.Search(data, query, perKindLimit, role);

        private static GlobalSearchData Sample() => new()
        {
            Clients = new[]
            {
                // ترتيب السجل: قطعة، مجاورة، حي — حي 33 مجاورة 1/2
                new ClientSearchEntry(1, "C-58", "أحمد إبراهيم الشاذلي", "0100 084-3041", "297", "1", "33"),
                new ClientSearchEntry(2, "C-59", "فاطمة الزهراء", "01112223334", "12", "2", "33"),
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
                    new DateTime(2026, 2, 1), GlobalSearchContractSource.License),
                // نفس المعرف 11 في جدول آخر — المصدر وحده يميّزهما
                new ContractSearchEntry(11, "SUP-2026-011", "أحمد إبراهيم الشاذلي", "عقد إشراف",
                    new DateTime(2026, 2, 2), GlobalSearchContractSource.Supervision),
                new ContractSearchEntry(12, "OLD-1", "أحمد إبراهيم الشاذلي", "عقد قديم",
                    new DateTime(2025, 5, 1), GlobalSearchContractSource.Legacy),
            },
            LicenseRequests = new[]
            {
                new LicenseSearchEntry(13, "ترخيص بناء قطعة 297", "أحمد إبراهيم الشاذلي",
                    "نشطة", "LIC-NO-77", "ترخيص بناء"),
            },
            SiteProjects = new[]
            {
                new SiteProjectSearchEntry(21, "PRJ-21", "عمارة حي 33 قطعة 297",
                    "أحمد إبراهيم الشاذلي", "قيد التنفيذ", "297", "العاشر من رمضان"),
            },
            Employees = new[]
            {
                new EmployeeSearchEntry(31, "سارة محمود", "محاسبة", "نشط"),
            },
            Expenses = new[]
            {
                new ExpenseSearchEntry(41, "إيجار المكتب الشهري", "إيجار", "مالك العقار",
                    new DateTime(2026, 1, 1), 6100m, "مكتب"),
                new ExpenseSearchEntry(42, "مصروف عائلي سري", "أكل", null,
                    new DateTime(2026, 1, 3), 500m, "شخصي"),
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
            var r = Search(Sample(), "احمد ابراهيم");
            var hit = Assert.Single(r.Hits, h => h.Kind == GlobalSearchKind.Client);
            Assert.Equal(1, hit.Id);
            Assert.Equal("عميل", hit.KindLabel);
            Assert.Contains("كود C-58", hit.Summary);
            Assert.Contains("قطعة 297", hit.Summary);
            Assert.Contains("حي 33", hit.Summary);
            Assert.True(hit.OpensExactItem); // يُفتح حساب العميل نفسه بمعرفه
        }

        [Fact]
        public void Search_ClientByCodePhonePieceNeighborhood()
        {
            Assert.Contains(Search(Sample(), "C-59").Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 2);
            // هاتف بلا فواصل يطابق هاتفًا بفواصل، وبأرقام عربية أيضًا
            Assert.Contains(Search(Sample(), "01000843041").Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 1);
            Assert.Contains(Search(Sample(), "٠١١١٢٢٢٣٣٣٤").Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 2);
            Assert.Contains(Search(Sample(), "297").Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 1);
        }

        [Fact]
        public void Search_SupplierInvoiceContractLicense_Classified()
        {
            var bySupplier = Search(Sample(), "النور");
            Assert.Contains(bySupplier.Hits, h => h.Kind == GlobalSearchKind.Supplier && h.Id == 7);
            Assert.Contains(bySupplier.Hits, h => h.Kind == GlobalSearchKind.PurchaseInvoice && h.Id == 9);

            var byInvoiceNo = Search(Sample(), "INV-100");
            var inv = Assert.Single(byInvoiceNo.Hits);
            Assert.Equal(GlobalSearchKind.PurchaseInvoice, inv.Kind);
            Assert.Contains("15,000.00 جنيه", inv.Summary);

            var byContract = Search(Sample(), "LIC-2026-004");
            var contract = Assert.Single(byContract.Hits, h => h.Kind == GlobalSearchKind.Contract);
            Assert.Contains("فاطمة الزهراء", contract.Summary);
            Assert.True(contract.OpensExactItem);
            Assert.Equal(GlobalSearchContractSource.License, contract.ContractSource);

            var byLicense = Search(Sample(), "LIC-NO-77");
            var license = Assert.Single(byLicense.Hits);
            Assert.Equal(GlobalSearchKind.LicenseRequest, license.Kind);
            Assert.True(license.OpensExactItem); // WorkflowDetailsWindow يقبل معرفًا
        }

        [Fact]
        public void Search_TehMarboutaQuery_MatchesHehAndViceVersa()
        {
            Assert.Contains(Search(Sample(), "فاطمه").Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 2);
            Assert.Contains(Search(Sample(), "فاطمة").Hits,
                h => h.Kind == GlobalSearchKind.Contract && h.Id == 11);
        }

        [Fact]
        public void Search_TooShortOrNoMatch_ReturnsEmpty()
        {
            Assert.Empty(Search(Sample(), "أ").Hits);
            Assert.Empty(Search(Sample(), "  ").Hits);
            var none = Search(Sample(), "غيرموجودأبدا");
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
            var r = Search(many, "تجريبي", perKindLimit: 20);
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
            var r = Search(data, "C-58");
            Assert.Equal(2, r.Hits[0].Id);
        }

        [Fact]
        public void Search_NewKinds_ClassifiedAndOpenExactItem()
        {
            var project = Assert.Single(Search(Sample(), "PRJ-21").Hits);
            Assert.Equal(GlobalSearchKind.SiteProject, project.Kind);
            Assert.Equal("مشروع موقع", project.KindLabel);
            Assert.True(project.OpensExactItem);
            Assert.Contains("قيد التنفيذ", project.Summary);

            var employee = Assert.Single(Search(Sample(), "سارة").Hits);
            Assert.Equal(GlobalSearchKind.Employee, employee.Kind);
            Assert.True(employee.OpensExactItem);
            Assert.Equal("محاسبة • نشط", employee.Summary); // لا هاتف/راتب/بطاقة

            var expense = Assert.Single(Search(Sample(), "ايجار المكتب").Hits);
            Assert.Equal(GlobalSearchKind.OfficeExpense, expense.Kind);
            Assert.True(expense.OpensExactItem);
            Assert.Contains("6,100.00 جنيه", expense.Summary);
        }

        [Fact]
        public void Search_ContractSameId_DistinguishedBySource_LegacyDeclared()
        {
            var supervision = Assert.Single(Search(Sample(), "SUP-2026-011").Hits);
            Assert.Equal(11, supervision.Id);
            Assert.Equal(GlobalSearchContractSource.Supervision, supervision.ContractSource);
            Assert.True(supervision.OpensExactItem);

            var legacy = Assert.Single(Search(Sample(), "OLD-1").Hits);
            Assert.Equal(GlobalSearchContractSource.Legacy, legacy.ContractSource);
            Assert.False(legacy.OpensExactItem); // لا صفحة عرض للعقود القديمة
            Assert.Contains("بلا صفحة عرض", legacy.OpenHint);
        }

        [Fact]
        public void Search_PermissionsByRole_NoLeak()
        {
            // بلا دور: لا شيء
            Assert.Empty(Search(Sample(), "احمد", role: null).Hits);
            // العارض: لا سجلات مالية ولا تشغيلية ولا موظفين
            Assert.Empty(Search(Sample(), "احمد", role: UserRole.Viewer).Hits);
            Assert.Empty(Search(Sample(), "سارة", role: UserRole.Viewer).Hits);
            Assert.Empty(Search(Sample(), "ايجار", role: UserRole.Viewer).Hits);

            // الموظف: مشروع موقع ومصروف مكتب فقط — لا عميل/فاتورة/موظف/شخصي
            var employeeSite = Search(Sample(), "عمارة", role: UserRole.Employee);
            Assert.Contains(employeeSite.Hits, h => h.Kind == GlobalSearchKind.SiteProject);
            Assert.DoesNotContain(Search(Sample(), "احمد", role: UserRole.Employee).Hits,
                h => h.Kind is GlobalSearchKind.Client or GlobalSearchKind.PurchaseInvoice
                    or GlobalSearchKind.Contract or GlobalSearchKind.LicenseRequest);
            Assert.Empty(Search(Sample(), "سارة", role: UserRole.Employee).Hits);
            Assert.Empty(Search(Sample(), "سري", role: UserRole.Employee).Hits);
            Assert.Contains(Search(Sample(), "ايجار", role: UserRole.Employee).Hits,
                h => h.Kind == GlobalSearchKind.OfficeExpense);

            // المحاسب: مالي + موظفون (وضع المرفقات) + مصروف شخصي
            Assert.Contains(Search(Sample(), "سارة", role: UserRole.Accountant).Hits,
                h => h.Kind == GlobalSearchKind.Employee);
            Assert.Contains(Search(Sample(), "سري", role: UserRole.Accountant).Hits,
                h => h.Kind == GlobalSearchKind.OfficeExpense && h.Id == 42);
            Assert.Contains(Search(Sample(), "احمد", role: UserRole.Accountant).Hits,
                h => h.Kind == GlobalSearchKind.Client);

            Assert.False(GlobalSearchService.CanSeeKind(null, GlobalSearchKind.Client));
            Assert.True(GlobalSearchService.CanSeeKind(
                UserRole.Manager, GlobalSearchKind.Employee));
        }

        [Fact]
        public void MatchesListQuery_UnifiedListFilter()
        {
            var fields = new string?[] { "فاتورة INV-100", "شركة النور للحديد", "أحمد إبراهيم" };
            Assert.True(GlobalSearchService.MatchesListQuery(fields, null));
            Assert.True(GlobalSearchService.MatchesListQuery(fields, "  "));
            Assert.True(GlobalSearchService.MatchesListQuery(fields, "ا")); // من أول حرف
            Assert.True(GlobalSearchService.MatchesListQuery(fields, "احمد النور")); // AND عبر الحقول
            Assert.True(GlobalSearchService.MatchesListQuery(fields, "INV-100"));
            Assert.False(GlobalSearchService.MatchesListQuery(fields, "احمد غيرموجود"));
            Assert.False(GlobalSearchService.MatchesListQuery(fields, "فاطمة"));
        }

        [Fact]
        public void ResultCountText_Declared()
        {
            Assert.Equal("0 نتيجة", GlobalSearchService.ResultCountText(0, 0));
            Assert.Equal("5 نتيجة", GlobalSearchService.ResultCountText(5, 5));
            Assert.Equal("5 نتيجة", GlobalSearchService.ResultCountText(5));
            Assert.Equal("2 نتيجة من 5", GlobalSearchService.ResultCountText(2, 5));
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
                PhoneNumber = "01000843041", PieceNumber = "297",
                NeighborhoodNumber = "1", DistrictNumber = "33"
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
            // عقد إشراف بنفس معرف عقد الترخيص 11 — المصدر يميّزهما
            db.ProfessionalSupervisionContracts.Add(new ProfessionalSupervisionContract
            {
                ID = 11, ContractNumber = "SUP-2026-011", ClientId = 1,
                ContractDate = new DateTime(2026, 2, 2)
            });
            db.SiteProjects.Add(new SiteProject
            {
                Id = 21, ProjectCode = "PRJ-21", ProjectName = "عمارة أحمد إبراهيم",
                ClientId = 1, SiteAddress = "حي 33", PieceNumber = "297",
                City = "العاشر من رمضان", ProjectTypeId = 1, Status = "قيد التنفيذ"
            });
            db.Employees.Add(new Employee
            {
                Id = 31, Name = "سارة محمود", JobTitle = "محاسبة",
                HireDate = new DateTime(2025, 1, 1), Status = EmployeeStatus.Active,
                BaseSalary = 9999m, IdCardNumber = "29901010000000"
            });
            db.OfficeExpenses.Add(new OfficeExpense
            {
                ID = 41, Description = "إيجار المكتب", Category = "إيجار",
                Amount = 6100m, Date = new DateTime(2026, 1, 1),
                PaymentMethod = "كاش", ExpenseType = "مكتب"
            });
            db.OfficeExpenses.Add(new OfficeExpense
            {
                ID = 42, Description = "مصروف عائلي سري", Category = "أكل",
                Amount = 500m, Date = new DateTime(2026, 1, 3),
                PaymentMethod = "كاش", ExpenseType = "شخصي"
            });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var r = await GlobalSearchService.SearchAsync(db, "احمد", role: UserRole.Admin);
            Assert.Contains(r.Hits, h => h.Kind == GlobalSearchKind.Client && h.Id == 1);
            Assert.Contains(r.Hits, h => h.Kind == GlobalSearchKind.PurchaseInvoice && h.Id == 9);
            Assert.Contains(r.Hits, h => h.Kind == GlobalSearchKind.Contract && h.Id == 11);
            Assert.Contains(r.Hits, h => h.Kind == GlobalSearchKind.LicenseRequest && h.Id == 13);
            Assert.Contains(r.Hits, h => h.Kind == GlobalSearchKind.SiteProject && h.Id == 21
                && h.OpensExactItem);

            var bySupervision = await GlobalSearchService.SearchAsync(
                db, "SUP-2026-011", role: UserRole.Admin);
            var supervision = Assert.Single(bySupervision.Hits,
                h => h.Kind == GlobalSearchKind.Contract);
            Assert.Equal(11, supervision.Id);
            Assert.Equal(GlobalSearchContractSource.Supervision, supervision.ContractSource);

            // الموظف: بلا راتب ولا رقم بطاقة في النتيجة
            var byEmployee = await GlobalSearchService.SearchAsync(
                db, "سارة", role: UserRole.Admin);
            var employee = Assert.Single(byEmployee.Hits,
                h => h.Kind == GlobalSearchKind.Employee);
            Assert.DoesNotContain("9999", employee.Summary);
            Assert.DoesNotContain("2990101", employee.Summary);

            // المصروف الشخصي للمدير، ومحجوب عن الموظف؛ ومصروف المكتب له
            var personalAdmin = await GlobalSearchService.SearchAsync(
                db, "سري", role: UserRole.Admin);
            Assert.Contains(personalAdmin.Hits,
                h => h.Kind == GlobalSearchKind.OfficeExpense && h.Id == 42);
            var personalEmployee = await GlobalSearchService.SearchAsync(
                db, "سري", role: UserRole.Employee);
            Assert.DoesNotContain(personalEmployee.Hits,
                h => h.Kind == GlobalSearchKind.OfficeExpense);
            var officeEmployee = await GlobalSearchService.SearchAsync(
                db, "ايجار المكتب", role: UserRole.Employee);
            Assert.Contains(officeEmployee.Hits,
                h => h.Kind == GlobalSearchKind.OfficeExpense && h.Id == 41);
            // الموظف لا يرى العملاء/الفواتير، والعارض لا يرى شيئًا
            Assert.DoesNotContain(officeEmployee.Hits,
                h => h.Kind == GlobalSearchKind.Client);
            var viewer = await GlobalSearchService.SearchAsync(
                db, "احمد", role: UserRole.Viewer);
            Assert.Empty(viewer.Hits);
            Assert.Equal(0, viewer.TotalMatches);

            var byLicenseNo = await GlobalSearchService.SearchAsync(db, "LIC-NO-77", role: UserRole.Admin);
            Assert.Contains(byLicenseNo.Hits,
                h => h.Kind == GlobalSearchKind.LicenseRequest && h.OpensExactItem);

            // لا تعديل بيانات: لا كيانات متعقبة معدّلة بعد البحث
            Assert.DoesNotContain(db.ChangeTracker.Entries(),
                e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
            Assert.Equal(1, await db.Clients.CountAsync());
        }
    }
}
