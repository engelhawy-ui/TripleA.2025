using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بندا 11 و13: منطق نقي وخدمات وصلاحيات وتنبيهات
    /// وهجرة ودمج جهازين، كلها على بيانات اصطناعية ومسارات
    /// مؤقتة فقط. لا قاعدة حية ولا ملف مكتب حقيقي.
    /// </summary>
    [Collection("PermissionService")]
    public class DocumentExpirySupplierQuoteTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-item11-13-" + Guid.NewGuid().ToString("N"));

        public DocumentExpirySupplierQuoteTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name = "test.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.Migrate();
            return context;
        }

        private static readonly OfficeActor Admin =
            new(1, "admin", UserRole.Admin);
        private static readonly OfficeActor Manager =
            new(2, "manager", UserRole.Manager);
        private static readonly OfficeActor Accountant =
            new(3, "accountant", UserRole.Accountant);
        private static readonly OfficeActor EmployeeActor =
            new(4, "employee", UserRole.Employee);
        private static readonly OfficeActor Viewer =
            new(5, "viewer", UserRole.Viewer);
        private static readonly DateTime Today = new(2026, 12, 26);

        private static DocumentExpiry Doc(
            string kind = DocumentExpiryKinds.TaxCard,
            DateTime? expiry = null, int lead = 60,
            string state = DocumentExpiryStates.Active,
            DateTime? snoozedUntil = null, int snoozedTotal = 0) =>
            new()
            {
                Id = 1,
                Title = "بطاقة ضريبية المكتب",
                Kind = kind,
                OwnerLabel = "المكتب",
                DocumentNumber = "SECRET-123",
                ExpiryDate = expiry,
                AlertLeadDays = lead,
                State = state,
                SnoozedUntil = snoozedUntil,
                SnoozedTotalDays = snoozedTotal
            };

        // ---------- بند 11: منطق نقي ----------

        [Fact]
        public void DocumentLogic_LeadDefaultsAndNormalization()
        {
            Assert.Equal(60, DocumentExpiryLogic.DefaultLeadDaysFor(
                DocumentExpiryKinds.SyndicateRegistration));
            Assert.Equal(60, DocumentExpiryLogic.DefaultLeadDaysFor(
                DocumentExpiryKinds.EngineeringRegistry));
            Assert.Equal(30, DocumentExpiryLogic.DefaultLeadDaysFor(
                DocumentExpiryKinds.EmployeeIdCard));
            Assert.Equal(45, DocumentExpiryLogic.DefaultLeadDaysFor(
                DocumentExpiryKinds.CommercialRegistry, 30, 45));
            Assert.Equal(60, DocumentExpiryLogic.NormalizeLeadDays(0, 60));
            Assert.Equal(365, DocumentExpiryLogic.NormalizeLeadDays(9999, 30));
        }

        [Theory]
        [InlineData(61, null)]
        [InlineData(60, NotificationPriority.Medium)]
        [InlineData(8, NotificationPriority.Medium)]
        [InlineData(7, NotificationPriority.High)]
        [InlineData(0, NotificationPriority.Critical)]
        [InlineData(-400, NotificationPriority.Critical)]
        public void DocumentLogic_PriorityBoundaries(
            int days, NotificationPriority? expected)
        {
            var doc = Doc(expiry: Today.AddDays(days));
            Assert.Equal(expected,
                DocumentExpiryLogic.AlertPriority(doc, Today));
        }

        [Fact]
        public void DocumentLogic_NoDateRenewedClosedSnoozed_NoAlert()
        {
            Assert.Null(DocumentExpiryLogic.AlertPriority(Doc(), Today));
            Assert.Equal(DocumentExpiryDerivedState.NoDate,
                DocumentExpiryLogic.Derive(Doc(), Today));
            Assert.Null(DocumentExpiryLogic.AlertPriority(
                Doc(expiry: Today.AddDays(-5),
                    state: DocumentExpiryStates.Renewed), Today));
            Assert.Null(DocumentExpiryLogic.AlertPriority(
                Doc(expiry: Today.AddDays(-5),
                    state: DocumentExpiryStates.Closed), Today));
            var snoozed = Doc(expiry: Today.AddDays(-5),
                snoozedUntil: Today.AddDays(3));
            Assert.Null(DocumentExpiryLogic.AlertPriority(snoozed, Today));
            // يعود وحده بعد تاريخ التأجيل
            Assert.Equal(NotificationPriority.Critical,
                DocumentExpiryLogic.AlertPriority(
                    snoozed, Today.AddDays(4)));
        }

        [Fact]
        public void DocumentLogic_SnoozeReasonAndCaps()
        {
            var doc = Doc(expiry: Today.AddDays(10));
            Assert.NotNull(DocumentExpiryLogic.ValidateSnooze(
                doc, Today.AddDays(7), " ", Today, out _));
            Assert.NotNull(DocumentExpiryLogic.ValidateSnooze(
                doc, Today, "سبب", Today, out _));
            Assert.NotNull(DocumentExpiryLogic.ValidateSnooze(
                doc, Today.AddDays(31), "سبب", Today, out _));
            Assert.Null(DocumentExpiryLogic.ValidateSnooze(
                doc, Today.AddDays(30), "إجراءات جارية", Today,
                out int days));
            Assert.Equal(30, days);
            var exhausted = Doc(expiry: Today.AddDays(10),
                snoozedTotal: DocumentExpiryLogic.MaxSnoozeTotalDays);
            Assert.NotNull(DocumentExpiryLogic.ValidateSnooze(
                exhausted, Today.AddDays(1), "سبب", Today, out _));
            var almost = Doc(expiry: Today.AddDays(10), snoozedTotal: 85);
            Assert.NotNull(DocumentExpiryLogic.ValidateSnooze(
                almost, Today.AddDays(6), "سبب", Today, out _));
            Assert.Null(DocumentExpiryLogic.ValidateSnooze(
                almost, Today.AddDays(5), "سبب", Today, out _));
        }

        // ---------- بند 11: خدمة وصلاحيات وتنبيه ----------

        private static int SeedEmployee(AppDbContext context)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر اختبار بند 11");
            var employee = new Employee
            {
                Name = "موظف تجريبي",
                HireDate = new DateTime(2026, 1, 1),
                Status = EmployeeStatus.Active
            };
            context.Employees.Add(employee);
            context.SaveChanges();
            return employee.Id;
        }

        [Fact]
        public void DocumentService_CreateSnoozeRenewCloseWithEvents()
        {
            using var context = NewContext();
            var service = new DocumentExpiryService(context);
            var doc = service.Create(Admin, new DocumentExpiryInput(
                "سجل تجاري المكتب", DocumentExpiryKinds.CommercialRegistry,
                "المكتب", null, null, "SECRET-9",
                new DateTime(2026, 1, 1), Today.AddDays(20),
                60, "admin", null));
            Assert.Equal(NotificationPriority.Medium,
                DocumentExpiryLogic.AlertPriority(doc, Today));

            var snoozed = service.Snooze(Admin, doc.Id,
                Today.AddDays(10), "التجديد جارٍ عند الجهة", Today);
            Assert.Equal(10, snoozed.SnoozedTotalDays);
            Assert.Null(DocumentExpiryLogic.AlertPriority(snoozed, Today));
            Assert.Throws<InvalidOperationException>(() =>
                service.Snooze(Admin, doc.Id, Today.AddDays(40),
                    "سبب", Today));

            var renewed = service.Renew(Admin, doc.Id,
                Today.AddYears(1), Today, "NEW-1", "استلم الجديد", Today);
            Assert.Equal(doc.Id, renewed.RenewedFromId);
            Assert.Equal(0, renewed.SnoozedTotalDays);
            Assert.Equal(DocumentExpiryStates.Renewed,
                context.DocumentExpiries.AsNoTracking()
                    .Single(d => d.Id == doc.Id).State);
            Assert.Null(DocumentExpiryLogic.AlertPriority(renewed, Today));

            Assert.Throws<InvalidOperationException>(() =>
                service.Close(Admin, renewed.Id, " "));
            service.Close(Admin, renewed.Id, "لا ينطبق بعد تغيير النشاط");
            var events = service.History(Admin, renewed.Id);
            Assert.Contains(events, e =>
                e.EventType == DocumentExpiryEventTypes.Created);
            Assert.Contains(events, e =>
                e.EventType == DocumentExpiryEventTypes.Closed);
            // الحدث إلحاقي: تعديله مرفوض عند الحفظ
            var ev = context.DocumentExpiryEvents.First();
            ev.Reason = "عبث";
            Assert.Throws<InvalidOperationException>(
                () => context.SaveChanges());
        }

        [Fact]
        public void DocumentService_EmployeeDocumentPermissionGate()
        {
            using var context = NewContext();
            int employeeId = SeedEmployee(context);
            var service = new DocumentExpiryService(context);
            var doc = service.Create(Accountant, new DocumentExpiryInput(
                "بطاقة موظف تجريبي", DocumentExpiryKinds.EmployeeIdCard,
                "موظف تجريبي", employeeId, null, "SECRET-ID",
                null, Today.AddDays(5), 30, "accountant", null));
            var office = service.Create(Admin, new DocumentExpiryInput(
                "قيد نقابة", DocumentExpiryKinds.SyndicateRegistration,
                "المهندس", null, null, null,
                null, Today.AddDays(5), 60, "admin", null));

            // المحاسب له مرفقات الموظفين؛ الموظف والمشاهد لا
            Assert.Contains(service.ListVisible(Accountant),
                d => d.Id == doc.Id);
            Assert.DoesNotContain(service.ListVisible(EmployeeActor),
                d => d.Id == doc.Id);
            Assert.DoesNotContain(service.ListVisible(Viewer),
                d => d.Id == doc.Id);
            Assert.Contains(service.ListVisible(Viewer),
                d => d.Id == office.Id);
            Assert.Throws<PermissionDeniedException>(() =>
                service.History(Viewer, doc.Id));
            Assert.Throws<PermissionDeniedException>(() =>
                service.Create(Viewer, new DocumentExpiryInput(
                    "بطاقة ضريبية", DocumentExpiryKinds.TaxCard,
                    "المكتب", null, null, null, null,
                    Today.AddDays(5), 60, null, null)));
            // بطاقة بلا موظف مرفوضة
            Assert.Throws<InvalidOperationException>(() =>
                service.Create(Admin, new DocumentExpiryInput(
                    "بطاقة", DocumentExpiryKinds.EmployeeIdCard,
                    null, null, null, null, null,
                    Today.AddDays(5), 30, null, null)));
        }

        [Fact]
        public void DocumentAlert_NoNumberInAlertOrWhatsApp_AttentionFiltered()
        {
            var employeeDoc = Doc(
                DocumentExpiryKinds.EmployeeIdCard, Today.AddDays(3), 30);
            employeeDoc.EmployeeId = 7;
            employeeDoc.Title = "بطاقة موظف تجريبي";
            var officeDoc = Doc(
                DocumentExpiryKinds.EngineeringRegistry,
                Today.AddDays(-2), 60);
            officeDoc.Id = 2;
            officeDoc.Title = "سجل هندسي المكتب";

            var alerts = SmartAlertsBuilder.Build(
                Array.Empty<ClientBalanceInput>(),
                Array.Empty<SupervisionReceivableInput>(),
                Array.Empty<ContractExpiryInput>(),
                Array.Empty<LicenseWorkflowInput>(),
                Today,
                documents: new[]
                {
                    new DocumentExpiryAlertInput(employeeDoc),
                    new DocumentExpiryAlertInput(officeDoc)
                });
            Assert.Equal(2, alerts.Count);
            Assert.All(alerts, a =>
            {
                Assert.DoesNotContain("SECRET-123", a.Title + a.Detail);
                Assert.Equal(SmartAlertKind.DocumentExpiring, a.Kind);
            });
            string whatsapp = SmartAlertsBuilder.BuildWhatsAppSummary(
                alerts, Today);
            Assert.Contains("مستندات قربت تنتهي", whatsapp);
            Assert.DoesNotContain("SECRET-123", whatsapp);
            Assert.DoesNotContain("بطاقة موظف تجريبي", whatsapp);

            // يحتاج انتباهك: مستند الموظف لا يظهر للموظف/المشاهد
            var forEmployee = HomeDashboardBuilder.BuildAttention(
                alerts, UserRole.Employee);
            Assert.Single(forEmployee);
            Assert.Contains("سجل هندسي", forEmployee[0].Title);
            Assert.Equal(2, HomeDashboardBuilder.BuildAttention(
                alerts, UserRole.Accountant).Count);
            Assert.Equal("document-expiries",
                HomeDashboardBuilder.RouteFor(alerts[0].Target!).RouteKey);
        }

        // ---------- بند 13: منطق مقارنة نقي ----------

        private static SupplierQuoteRequest Request() => new()
        {
            Id = 1,
            ItemName = "حديد تسليح",
            Specification = "قطر 12",
            Quantity = 10m,
            Unit = "طن",
            State = SupplierQuoteRequestStates.Open,
            CreatedByUserKey = 3
        };

        private static (SupplierQuote, string,
            IReadOnlyList<SupplierQuoteLine>) Offer(
            int id, decimal unitPrice, decimal? transport = 500m,
            string taxBasis = SupplierQuoteTaxBases.Included,
            decimal? tax = null, decimal? discount = 0m,
            DateTime? validUntil = null, string unit = "طن",
            decimal quantity = 10m, int? delivery = 3,
            int? supersedes = null) =>
            (new SupplierQuote
            {
                Id = id,
                RequestId = 1,
                SupplierId = id,
                QuoteDate = Today.AddDays(-2),
                ValidUntil = validUntil ?? Today.AddDays(10),
                TransportAmount = transport,
                TaxBasis = taxBasis,
                TaxAmount = tax,
                DiscountAmount = discount,
                DeliveryDays = delivery,
                SupersedesQuoteId = supersedes,
                CreatedByUserKey = 3
            },
            $"مورد {id}",
            new List<SupplierQuoteLine>
            {
                new()
                {
                    QuoteId = id, Description = "حديد تسليح",
                    Unit = unit, Quantity = quantity,
                    UnitPrice = unitPrice
                }
            });

        [Fact]
        public void QuoteLogic_LandedRankingDifferenceFastest()
        {
            var results = SupplierQuoteLogic.Compare(Request(), new[]
            {
                Offer(1, 1000m, transport: 500m, delivery: 5),
                Offer(2, 990m, transport: 200m,
                    taxBasis: SupplierQuoteTaxBases.Excluded,
                    tax: 100m, discount: 50m, delivery: 2)
            }, Today);
            // 1: 10000+500=10500 ; 2: 9900+200+100-50=10150
            Assert.Equal(2, results[0].Quote.Id);
            Assert.Equal(1, results[0].Rank);
            Assert.Equal(10150m, results[0].LandedTotal);
            Assert.Equal(1015m, results[0].LandedUnitPrice);
            Assert.True(results[0].IsFastestDelivery);
            Assert.Equal(2, results[1].Rank);
            Assert.Equal(350m, results[1].DifferenceFromBest);
        }

        [Fact]
        public void QuoteLogic_NotStatedNeverZero_UnitMismatchExpired()
        {
            var results = SupplierQuoteLogic.Compare(Request(), new[]
            {
                Offer(1, 900m, transport: null),
                Offer(2, 900m,
                    taxBasis: SupplierQuoteTaxBases.NotStated),
                Offer(3, 900m, discount: null),
                Offer(4, 100m, unit: "كجم", quantity: 10000m),
                Offer(5, 900m, validUntil: Today.AddDays(-1)),
                Offer(6, 900m, validUntil: null)
            }, Today);
            // السادس صلاحيته افتراضيًا سارية في المساعد؛ نتحقق
            // من الخمسة الأولى صراحة ثم حالة بلا صلاحية منفصلة
            foreach (var r in results.Where(r => r.Quote.Id <= 3))
            {
                Assert.False(r.IsComplete);
                Assert.Null(r.LandedTotal);
                Assert.False(r.IsEligible);
                Assert.Contains(r.Issues, i => i.Contains("غير مذكور"));
            }
            var unitMismatch = results.Single(r => r.Quote.Id == 4);
            Assert.False(unitMismatch.IsEligible);
            Assert.Contains(unitMismatch.Issues,
                i => i.Contains("لا تحويل وحدات"));
            var expired = results.Single(r => r.Quote.Id == 5);
            Assert.False(expired.IsEligible);
            Assert.Contains(expired.Issues,
                i => i.Contains("انتهت صلاحية"));

            var noValidity = Offer(7, 900m);
            noValidity.Item1.ValidUntil = null;
            var single = SupplierQuoteLogic.Compare(
                Request(), new[] { noValidity }, Today).Single();
            Assert.False(single.IsEligible);
            Assert.Contains(single.Issues,
                i => i.Contains("صلاحية العرض غير مذكورة"));
        }

        [Fact]
        public void QuoteLogic_SupersededExcludedFromComparison()
        {
            var results = SupplierQuoteLogic.Compare(Request(), new[]
            {
                Offer(1, 800m),
                Offer(2, 950m, supersedes: 1)
            }, Today);
            var old = results.Single(r => r.Quote.Id == 1);
            Assert.False(old.IsEligible);
            Assert.Contains(old.Issues, i => i.Contains("استُبدل"));
            Assert.Equal(1, results.Single(r => r.Quote.Id == 2).Rank);
        }

        // ---------- بند 13: خدمة واعتماد ----------

        private sealed record QuoteSeed(
            int AdminId, int ManagerId, int AccountantId,
            int SupplierId, int RequestId, int QuoteId);

        private QuoteSeed SeedQuote(
            AppDbContext context, bool managerActive = true,
            decimal? transport = 500m)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر اختبار بند 13");
            var admin = new User
            {
                Username = "admin13", PasswordHash = "x",
                Role = UserRole.Admin, IsActive = true
            };
            var manager = new User
            {
                Username = "manager13", PasswordHash = "x",
                Role = UserRole.Manager, IsActive = managerActive
            };
            var accountant = new User
            {
                Username = "accountant13", PasswordHash = "x",
                Role = UserRole.Accountant, IsActive = true
            };
            context.Users.AddRange(admin, manager, accountant);
            var supplier = new SupplierOrContractor
            {
                Name = "مورد تجريبي", Type = "مورد"
            };
            context.SuppliersOrContractors.Add(supplier);
            context.SaveChanges();

            var service = new SupplierQuoteService(context);
            var creator = new OfficeActor(
                accountant.Id, accountant.Username, UserRole.Accountant);
            var request = service.CreateRequest(creator,
                new SupplierQuoteRequestInput(
                    "حديد تسليح", "قطر 12", 10m, "طن",
                    Today.AddDays(14), null, null, null));
            var quote = service.AddQuote(creator, request.Id,
                new SupplierQuoteInput(
                    supplier.ID, Today.AddDays(-1), "Q-1",
                    Today.AddDays(10), transport,
                    SupplierQuoteTaxBases.Included, null, 0m, 3,
                    "نقدي", null, null,
                    new[]
                    {
                        new SupplierQuoteLineInput(
                            "حديد تسليح", "طن", 10m, 1000m)
                    }));
            return new QuoteSeed(admin.Id, manager.Id, accountant.Id,
                supplier.ID, request.Id, quote.Id);
        }

        [Fact]
        public void QuoteService_OtherApproverApprovesWithReasonAndEvent()
        {
            using var context = NewContext();
            var seed = SeedQuote(context);
            var service = new SupplierQuoteService(context);
            var manager = new OfficeActor(
                seed.ManagerId, "manager13", UserRole.Manager);
            Assert.Throws<InvalidOperationException>(() =>
                service.ApproveDecision(manager, seed.RequestId,
                    seed.QuoteId, " ", null, Today));
            var decided = service.ApproveDecision(manager,
                seed.RequestId, seed.QuoteId,
                "الأقل واصلًا والأسرع توريدًا", null, Today);
            Assert.Equal(SupplierQuoteRequestStates.Decided, decided.State);
            Assert.False(decided.DecisionWasSelfApproval);
            var events = service.History(manager, seed.RequestId);
            Assert.Contains(events, e =>
                e.EventType == SupplierQuoteEventTypes.DecisionApproved
                && !e.IsSelfApproval);
            // بعد القرار لا تعديل عرض
            Assert.Throws<InvalidOperationException>(() =>
                service.EditQuote(manager, seed.QuoteId,
                    new SupplierQuoteInput(
                        seed.SupplierId, Today, null, Today.AddDays(5),
                        0m, SupplierQuoteTaxBases.Included, null, 0m,
                        1, null, null, null,
                        new[]
                        {
                            new SupplierQuoteLineInput(
                                "حديد", "طن", 10m, 900m)
                        })));
        }

        [Fact]
        public void QuoteService_SelfApprovalRejectedWhenOtherApproverExists()
        {
            using var context = NewContext();
            var seed = SeedQuote(context, managerActive: true);
            var service = new SupplierQuoteService(context);
            // الأدمن أنشأ طلبًا وعرضًا بنفسه ثم حاول الاعتماد
            var admin = new OfficeActor(
                seed.AdminId, "admin13", UserRole.Admin);
            var request = service.CreateRequest(admin,
                new SupplierQuoteRequestInput(
                    "أسمنت", null, 100m, "شيكارة", null, null, null, null));
            var quote = service.AddQuote(admin, request.Id,
                new SupplierQuoteInput(
                    seed.SupplierId, Today, null, Today.AddDays(7),
                    0m, SupplierQuoteTaxBases.Included, null, 0m, 1,
                    null, null, null,
                    new[]
                    {
                        new SupplierQuoteLineInput(
                            "أسمنت", "شيكارة", 100m, 200m)
                    }));
            Assert.True(service.HasOtherApprover(seed.AdminId));
            var ex = Assert.Throws<InvalidOperationException>(() =>
                service.ApproveDecision(admin, request.Id, quote.Id,
                    "الأفضل", "أنا وحدي اليوم", Today));
            Assert.Contains("معتمد آخر", ex.Message);
            Assert.Equal(SupplierQuoteRequestStates.Open,
                context.SupplierQuoteRequests.AsNoTracking()
                    .Single(r => r.Id == request.Id).State);
        }

        [Fact]
        public void QuoteService_SelfApprovalOnlyWhenNoOtherApprover()
        {
            using var context = NewContext("self.db");
            var seed = SeedQuote(context, managerActive: false);
            var service = new SupplierQuoteService(context);
            var admin = new OfficeActor(
                seed.AdminId, "admin13", UserRole.Admin);
            var request = service.CreateRequest(admin,
                new SupplierQuoteRequestInput(
                    "رمل", null, 5m, "م3", null, null, null, null));
            var quote = service.AddQuote(admin, request.Id,
                new SupplierQuoteInput(
                    seed.SupplierId, Today, null, Today.AddDays(7),
                    100m, SupplierQuoteTaxBases.Included, null, 0m, 1,
                    null, null, null,
                    new[]
                    {
                        new SupplierQuoteLineInput(
                            "رمل", "م3", 5m, 300m)
                    }));
            Assert.False(service.HasOtherApprover(seed.AdminId));
            // بلا سبب ذاتي مرفوض
            Assert.Throws<InvalidOperationException>(() =>
                service.ApproveDecision(admin, request.Id, quote.Id,
                    "الأفضل", " ", Today));
            var decided = service.ApproveDecision(admin, request.Id,
                quote.Id, "الأفضل واصلًا",
                "لا مدير نشط آخر في حسابات البرنامج", Today);
            Assert.True(decided.DecisionWasSelfApproval);
            Assert.Contains("لا مدير", decided.SelfApprovalReason);
            var events = service.History(admin, request.Id);
            Assert.Contains(events, e =>
                e.EventType == SupplierQuoteEventTypes.DecisionApproved
                && e.IsSelfApproval
                && e.Reason!.Contains("اعتماد ذاتي"));
        }

        [Fact]
        public void QuoteService_PermissionAndIneligibleApprovalRejected()
        {
            using var context = NewContext("perm.db");
            var seed = SeedQuote(context, transport: null);
            var service = new SupplierQuoteService(context);
            var accountant = new OfficeActor(
                seed.AccountantId, "accountant13", UserRole.Accountant);
            Assert.Throws<PermissionDeniedException>(() =>
                service.ApproveDecision(accountant, seed.RequestId,
                    seed.QuoteId, "سبب", null, Today));
            Assert.Throws<PermissionDeniedException>(() =>
                service.ListRequests(Viewer));
            var manager = new OfficeActor(
                seed.ManagerId, "manager13", UserRole.Manager);
            var ex = Assert.Throws<InvalidOperationException>(() =>
                service.ApproveDecision(manager, seed.RequestId,
                    seed.QuoteId, "سبب", null, Today));
            Assert.Contains("النقل غير مذكور", ex.Message);
        }

        // ---------- وجهات Shell ----------

        [Fact]
        public void Routes_DocumentsInAdmin_QuotesNotInAccountsSidebar()
        {
            var documents = ShellRouteRegistry.Find(
                ShellRoutes.DocumentExpiries)!;
            Assert.Equal(ShellGroups.Admin, documents.GroupKey);
            Assert.True(documents.ShowInSidebar);
            Assert.Equal(AppPermission.View, documents.Permission);
            var quotes = ShellRouteRegistry.Find(
                ShellRoutes.SupplierQuotes)!;
            Assert.Equal(ShellGroups.Accounts, quotes.GroupKey);
            Assert.False(quotes.ShowInSidebar);
            Assert.Equal(AppPermission.ViewFinancialRecords,
                quotes.Permission);
            Assert.Equal(
                new[]
                {
                    ShellRoutes.Treasury, ShellRoutes.Suppliers,
                    ShellRoutes.ServiceProvider,
                    ShellRoutes.PurchaseInvoices,
                    ShellRoutes.SupplierPayments,
                    ShellRoutes.OfficeExpenses, ShellRoutes.OwnersUnion
                },
                ShellRouteRegistry.SidebarRoutes(ShellGroups.Accounts)
                    .Select(r => r.Key).ToArray());
            Assert.False(PermissionService.Can(
                UserRole.Accountant, AppPermission.ApproveSupplierQuotes));
            Assert.True(PermissionService.Can(
                UserRole.Manager, AppPermission.ApproveSupplierQuotes));
        }

        // ---------- دمج جهازين ----------

        private string RawDb(string name, Action<SqliteConnection> seed)
        {
            string path = Path.Combine(_dir, name);
            using var con = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            con.Open();
            Exec(con, @"
                CREATE TABLE DocumentExpiries (
                    Id INTEGER PRIMARY KEY, Title TEXT, Kind TEXT,
                    EmployeeId INTEGER, EngineerId INTEGER,
                    RenewedFromId INTEGER, State TEXT);
                CREATE TABLE DocumentExpiryEvents (
                    Id TEXT PRIMARY KEY, DocumentExpiryId INTEGER,
                    EventType TEXT, OccurredAtUtc TEXT);
                CREATE TABLE SupplierQuoteRequests (
                    Id INTEGER PRIMARY KEY, ItemName TEXT, State TEXT,
                    SelectedQuoteId INTEGER, SiteProjectId INTEGER,
                    ClientId INTEGER, DecidedByUserKey INTEGER);
                CREATE TABLE SupplierQuotes (
                    Id INTEGER PRIMARY KEY, RequestId INTEGER,
                    SupplierId INTEGER, SupersedesQuoteId INTEGER);
                CREATE TABLE SupplierQuoteLines (
                    Id INTEGER PRIMARY KEY, QuoteId INTEGER,
                    Description TEXT);
                CREATE TABLE SupplierQuoteEvents (
                    Id TEXT PRIMARY KEY, RequestId INTEGER,
                    QuoteId INTEGER, EventType TEXT,
                    OccurredAtUtc TEXT, IsSelfApproval INTEGER);");
            seed(con);
            return path;
        }

        private static void Exec(SqliteConnection con, string sql)
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        private static List<string> Query(string path, string sql)
        {
            using var con = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = sql;
            var rows = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var cells = new List<string>();
                for (int i = 0; i < reader.FieldCount; i++)
                    cells.Add(reader.IsDBNull(i)
                        ? "NULL" : reader.GetValue(i).ToString()!);
                rows.Add(string.Join("|", cells));
            }
            return rows;
        }

        [Fact]
        public void Merge_TwoDevices_QuotesDocumentsEventsRemapped()
        {
            string basePath = RawDb("base.db", _ => { });
            string localPath = RawDb("local.db", con =>
            {
                Exec(con, "INSERT INTO DocumentExpiries VALUES " +
                    "(1, 'سجل تجاري', 'سجل تجاري', NULL, NULL, NULL, 'ساري');");
                Exec(con, "INSERT INTO SupplierQuoteRequests VALUES " +
                    "(1, 'حديد محلي', 'مفتوح', NULL, NULL, NULL, NULL);");
                Exec(con, "INSERT INTO SupplierQuotes VALUES (1, 1, 1, NULL);");
                Exec(con, "INSERT INTO SupplierQuoteLines VALUES (1, 1, 'حديد');");
                Exec(con, "INSERT INTO SupplierQuoteEvents VALUES " +
                    "('11111111-0000-0000-0000-000000000001', 1, 1, " +
                    "'QuoteAdded', '2026-12-26 09:00:00', 0);");
            });
            string cloudPath = RawDb("cloud.db", con =>
            {
                Exec(con, "INSERT INTO DocumentExpiries VALUES " +
                    "(1, 'بطاقة ضريبية', 'بطاقة ضريبية', NULL, NULL, NULL, 'ساري');");
                Exec(con, "INSERT INTO DocumentExpiries VALUES " +
                    "(2, 'بطاقة ضريبية مجددة', 'بطاقة ضريبية', NULL, NULL, 1, 'ساري');");
                Exec(con, "INSERT INTO DocumentExpiryEvents VALUES " +
                    "('22222222-0000-0000-0000-000000000001', 2, " +
                    "'Created', '2026-12-26 09:30:00');");
                Exec(con, "INSERT INTO SupplierQuoteRequests VALUES " +
                    "(1, 'أسمنت سحابي', 'اعتُمد عرض', 1, NULL, NULL, 9);");
                Exec(con, "INSERT INTO SupplierQuotes VALUES (1, 1, 2, NULL);");
                Exec(con, "INSERT INTO SupplierQuoteLines VALUES (1, 1, 'أسمنت');");
                Exec(con, "INSERT INTO SupplierQuoteEvents VALUES " +
                    "('22222222-0000-0000-0000-000000000002', 1, 1, " +
                    "'DecisionApproved', '2026-12-26 10:00:00', 1);");
            });
            string output = Path.Combine(_dir, "merged.db");
            var result = new ThreeWayMergeService().Merge(
                basePath, localPath, cloudPath, output);
            Assert.True(result.IntegrityOk);

            // المستندات الثلاثة باقية وسلسلة التجديد تشير
            // لبطاقتها الضريبية لا لسجل الجهاز الآخر
            var docs = Query(output,
                "SELECT Title, RenewedFromId FROM DocumentExpiries " +
                "ORDER BY Title");
            Assert.Equal(3, docs.Count);
            var renewedFrom = Query(output,
                "SELECT p.Title FROM DocumentExpiries c " +
                "JOIN DocumentExpiries p ON p.Id = c.RenewedFromId " +
                "WHERE c.Title = 'بطاقة ضريبية مجددة'");
            Assert.Equal(new[] { "بطاقة ضريبية" }, renewedFrom);

            // كل عرض وسطر وحدث مع طلبه الصحيح بعد إعادة الترقيم
            var joined = Query(output,
                "SELECT r.ItemName, l.Description FROM SupplierQuotes q " +
                "JOIN SupplierQuoteRequests r ON r.Id = q.RequestId " +
                "JOIN SupplierQuoteLines l ON l.QuoteId = q.Id " +
                "ORDER BY r.ItemName");
            Assert.Equal(
                new[] { "أسمنت سحابي|أسمنت", "حديد محلي|حديد" }, joined);
            var selected = Query(output,
                "SELECT r.ItemName FROM SupplierQuoteRequests r " +
                "JOIN SupplierQuotes q ON q.Id = r.SelectedQuoteId " +
                "WHERE q.SupplierId = 2");
            Assert.Equal(new[] { "أسمنت سحابي" }, selected);
            Assert.Equal(2, Query(output,
                "SELECT Id FROM SupplierQuoteEvents").Count);
            Assert.Equal(1, Query(output,
                "SELECT Id FROM DocumentExpiryEvents").Count);
        }
    }
}
