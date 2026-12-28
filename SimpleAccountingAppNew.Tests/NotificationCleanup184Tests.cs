using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاح الإشعارات (تدقيق 184): تنظيف منتهي السبب بتعليمه
    /// مقروءًا لا حذفه، تنبيه رصيد العميل على السالب فقط،
    /// الشارة تعدّ ما تعرضه الصفحة فقط، وصفحة خفيفة
    /// (Virtualization + تحميل تدريجي + بحث مؤجل + حساب خارج
    /// خيط الواجهة). بيانات اصطناعية فقط، قاعدة SQLite مؤقتة.
    /// </summary>
    [Collection("PermissionService")]
    public class NotificationCleanup184Tests
    {
        private sealed class Fixture : IDisposable
        {
            private readonly string _dir;
            public AppDbContext Context { get; }
            private int _seq;

            public Fixture()
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-notif-cleanup-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options;
                Context = new AppDbContext(options);
                Context.Database.EnsureCreated();
            }

            public NotificationService Service => new(Context);

            public Client AddClient(string name, decimal income = 0m, decimal expense = 0m)
            {
                var client = new Client
                {
                    ClientCode = "C-T" + (++_seq),
                    OwnerName = name
                };
                Context.Clients.Add(client);
                Context.SaveChanges();
                if (income != 0)
                    AddTransaction(client.ID, TransactionType.Income, income);
                if (expense != 0)
                    AddTransaction(client.ID, TransactionType.Expense, expense);
                return client;
            }

            public Transaction AddTransaction(
                int? clientId, TransactionType type, decimal amount,
                DateTime? date = null, string? paymentStatus = "Paid")
            {
                var transaction = new Transaction
                {
                    PaymentCode = "TX-T" + (++_seq),
                    ClientId = clientId,
                    Type = type,
                    Amount = amount,
                    Date = date ?? DateTime.Today,
                    PaymentStatus = paymentStatus
                };
                Context.Transactions.Add(transaction);
                Context.SaveChanges();
                return transaction;
            }

            public SupplierOrContractor AddSupplier(decimal officeInvoiceTotal)
            {
                var supplier = new SupplierOrContractor
                {
                    Name = "مورد تجريبي " + (++_seq),
                    Type = "مورد"
                };
                Context.SuppliersOrContractors.Add(supplier);
                Context.SaveChanges();
                if (officeInvoiceTotal != 0)
                {
                    Context.PurchaseInvoices.Add(new PurchaseInvoice
                    {
                        InvoiceNumber = "PI-T" + (++_seq),
                        InvoiceDate = DateTime.Today,
                        SupplierOrContractorId = supplier.ID,
                        TotalAmount = officeInvoiceTotal,
                        Payer = PurchaseInvoicePayer.Office
                    });
                    Context.SaveChanges();
                }
                return supplier;
            }

            public Notification AddNotification(
                NotificationType type, int? relatedId = null,
                string? relatedType = null, bool isRead = false,
                string? comment = null, DateTime? reminderDate = null,
                string? targetUser = null)
            {
                var notification = new Notification
                {
                    Title = "إشعار تجريبي " + (++_seq),
                    Message = "نص تجريبي",
                    Type = type,
                    Priority = NotificationPriority.High,
                    IsRead = isRead,
                    CreatedAt = DateTime.Now.AddDays(-10),
                    RelatedEntityId = relatedId,
                    RelatedEntityType = relatedType,
                    Comment = comment,
                    ReminderDate = reminderDate,
                    TargetUser = targetUser
                };
                Context.Notifications.Add(notification);
                Context.SaveChanges();
                return notification;
            }

            public ProfessionalLicenseContract AddLicenseContract(DateTime endDate)
            {
                var client = AddClient("عميل عقد تجريبي");
                var engineer = new Engineer { Name = "مهندس تجريبي" };
                Context.Engineers.Add(engineer);
                Context.SaveChanges();
                var contract = new ProfessionalLicenseContract
                {
                    ContractNumber = "LIC-T" + (++_seq),
                    ClientId = client.ID,
                    EngineerId = engineer.Id,
                    EndDate = endDate
                };
                Context.ProfessionalLicenseContracts.Add(contract);
                Context.SaveChanges();
                return contract;
            }

            public WorkflowStep AddWorkflowStep(string status, DateTime startDate)
            {
                var client = AddClient("عميل سير عمل تجريبي");
                var workflowType = new WorkflowType { Name = "ترخيص تجريبي" };
                Context.WorkflowTypes.Add(workflowType);
                Context.SaveChanges();
                var template = new WorkflowTemplate
                {
                    Name = "قالب تجريبي",
                    WorkflowTypeId = workflowType.Id
                };
                Context.WorkflowTemplates.Add(template);
                Context.SaveChanges();
                var workflow = new Workflow
                {
                    ClientId = client.ID,
                    WorkflowTypeId = workflowType.Id,
                    TemplateId = template.Id,
                    Title = "طلب تجريبي",
                    Status = "نشطة"
                };
                Context.Workflows.Add(workflow);
                Context.SaveChanges();
                var stage = new WorkflowStage
                {
                    WorkflowId = workflow.Id,
                    Name = "مرحلة تجريبية"
                };
                Context.WorkflowStages.Add(stage);
                Context.SaveChanges();
                var step = new WorkflowStep
                {
                    WorkflowId = workflow.Id,
                    StageId = stage.Id,
                    Name = "بند تجريبي",
                    Status = status,
                    StartDate = startDate
                };
                Context.WorkflowSteps.Add(step);
                Context.SaveChanges();
                return step;
            }

            public void SeedHealthyTreasury()
            {
                Context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    Type = TransactionType.Deposit,
                    Date = DateTime.Today,
                    Amount = 100000m,
                    FromAccount = "جهة خارجية",
                    ToAccount = TreasuryBalanceService.CashAccount
                });
                Context.SaveChanges();
            }

            public bool IsRead(int notificationId) => Context.Notifications
                .AsNoTracking().Single(n => n.Id == notificationId).IsRead;

            public int UnreadCount() => Context.Notifications.Count(n => !n.IsRead);

            public void Dispose()
            {
                Context.Dispose();
                try { Directory.Delete(_dir, recursive: true); }
                catch { /* ملف مؤقت — فشل الحذف لا يفشل الاختبار */ }
            }
        }

        // ---------- سيناريو التدقيق كاملًا: 184 ← 22 ----------

        [Fact]
        public void Cleanup_AuditShape184_DropsTo22Real_AndIsIdempotent()
        {
            using var fx = new Fixture();
            fx.SeedHealthyTreasury();

            // 155 عميلًا بلا حركة مالية + 3 أرصدة موجبة صغيرة
            for (int i = 0; i < 155; i++)
            {
                var client = fx.AddClient("عميل بلا حركة " + i);
                fx.AddNotification(NotificationType.BalanceExhausted, client.ID, "Client");
            }
            for (int i = 0; i < 3; i++)
            {
                var client = fx.AddClient("عميل موجب صغير " + i, income: 300m);
                fx.AddNotification(NotificationType.BalanceExhausted, client.ID, "Client");
            }
            // عقدا ترخيص مكرران مع التنبيه الحي
            for (int i = 0; i < 2; i++)
            {
                var contract = fx.AddLicenseContract(DateTime.Today.AddDays(3));
                fx.AddNotification(NotificationType.ContractExpiring,
                    contract.ID, "LicenseContract");
            }
            // بند سير عمل مكتمل + لقطة خزينة قديمة (الخزينة تعافت)
            var completedStep = fx.AddWorkflowStep("مكتملة", DateTime.Today.AddDays(-20));
            fx.AddNotification(NotificationType.WorkflowStepDelayed,
                completedStep.Id, "WorkflowStep");
            fx.AddNotification(NotificationType.TreasuryShortage);

            // الحقيقي: 9 عملاء سالبين + 13 موردًا مستحقًا
            for (int i = 0; i < 9; i++)
            {
                var client = fx.AddClient("عميل سالب " + i, expense: 5000m);
                fx.AddNotification(NotificationType.BalanceExhausted, client.ID, "Client");
            }
            for (int i = 0; i < 13; i++)
            {
                var supplier = fx.AddSupplier(20000m);
                fx.AddNotification(NotificationType.SupplierOverdue,
                    supplier.ID, "SupplierBalance");
            }

            Assert.Equal(184, fx.UnreadCount());
            // الشارة قبل التنظيف تعدّ المعروض فقط: 184 − 2 مكرر مخفي
            Assert.Equal(182, fx.Service.GetUnreadCount());

            int marked = fx.Service.CleanupExpiredNotifications();

            Assert.Equal(162, marked);
            Assert.Equal(22, fx.UnreadCount());
            Assert.Equal(22, fx.Service.GetUnreadCount());
            // تعليم مقروء لا حذف: الصفوف كلها باقية وبختم قراءة
            Assert.Equal(184, fx.Context.Notifications.Count());
            Assert.Equal(162, fx.Context.Notifications.Count(
                n => n.IsRead && n.ReadAt.HasValue));
            // إيدمبوتنت: الدورة التالية لا تمس شيئًا
            Assert.Equal(0, fx.Service.CleanupExpiredNotifications());
            Assert.Equal(22, fx.UnreadCount());
        }

        // ---------- رصيد العميل: السالب فقط ----------

        [Fact]
        public void Cleanup_ClientBalance_OnlyNegativeAndUnknownStayUnread()
        {
            using var fx = new Fixture();
            var noMovement = fx.AddClient("بلا حركة");
            var smallPositive = fx.AddClient("موجب صغير", income: 300m);
            var zeroWithMovement = fx.AddClient("صفر بحركة", income: 1000m, expense: 1000m);
            var negative = fx.AddClient("سالب", income: 1000m, expense: 3000m);

            var n1 = fx.AddNotification(NotificationType.BalanceExhausted, noMovement.ID, "Client");
            var n2 = fx.AddNotification(NotificationType.BalanceExhausted, smallPositive.ID, "Client");
            var n3 = fx.AddNotification(NotificationType.BalanceExhausted, zeroWithMovement.ID, "Client");
            var n4 = fx.AddNotification(NotificationType.BalanceExhausted, negative.ID, "Client");
            // كيان مفقود: لا نتحقق من زوال السبب فلا نخفي
            var n5 = fx.AddNotification(NotificationType.BalanceExhausted, 999999, "Client");

            Assert.Equal(3, fx.Service.CleanupExpiredNotifications());
            Assert.True(fx.IsRead(n1.Id));
            Assert.True(fx.IsRead(n2.Id));
            Assert.True(fx.IsRead(n3.Id));
            Assert.False(fx.IsRead(n4.Id));
            Assert.False(fx.IsRead(n5.Id));
        }

        [Fact]
        public void Generation_ClientBalanceAlert_NegativeOnly()
        {
            using var fx = new Fixture();
            fx.SeedHealthyTreasury();
            fx.AddClient("بلا حركة");
            fx.AddClient("موجب صغير", income: 300m);
            fx.AddClient("صفر بحركة", income: 1000m, expense: 1000m);
            fx.AddClient("موجب كبير", income: 50000m);
            var negative = fx.AddClient("سالب", expense: 2000m);

            fx.Service.CheckAndGenerateNotifications();

            var alert = Assert.Single(fx.Context.Notifications.AsNoTracking()
                .Where(n => n.Type == NotificationType.BalanceExhausted).ToList());
            Assert.Equal(negative.ID, alert.RelatedEntityId);
            Assert.False(alert.IsRead);
        }

        // ---------- مورد/خزينة: منتهي السبب فقط ----------

        [Fact]
        public void Cleanup_SupplierAndTreasury_ExpiredOnly()
        {
            using var fx = new Fixture();
            fx.SeedHealthyTreasury();
            var settled = fx.AddSupplier(500m);   // ≤ حد التنبيه
            var due = fx.AddSupplier(20000m);     // مستحق حقيقي

            var n1 = fx.AddNotification(NotificationType.SupplierOverdue, settled.ID, "SupplierBalance");
            var n2 = fx.AddNotification(NotificationType.SupplierOverdue, due.ID, "SupplierBalance");
            var n3 = fx.AddNotification(NotificationType.TreasuryShortage);
            // عجز خزينة بكيان مرتبط ليس كما يُولَّد تلقائيًا: يُترك
            var n4 = fx.AddNotification(NotificationType.TreasuryShortage, 7, "Treasury");

            Assert.Equal(2, fx.Service.CleanupExpiredNotifications());
            Assert.True(fx.IsRead(n1.Id));
            Assert.False(fx.IsRead(n2.Id));
            Assert.True(fx.IsRead(n3.Id));
            Assert.False(fx.IsRead(n4.Id));
        }

        [Fact]
        public void Cleanup_TreasuryStillShort_StaysUnread()
        {
            using var fx = new Fixture();
            // بلا خزينة صحية: الرصيد الرسمي تحت الحد فالسبب قائم
            var n = fx.AddNotification(NotificationType.TreasuryShortage);
            Assert.Equal(0, fx.Service.CleanupExpiredNotifications());
            Assert.False(fx.IsRead(n.Id));
        }

        // ---------- عقد مكرر مع الحي + الشارة ----------

        [Fact]
        public void Badge_ExcludesHiddenLiveDuplicate_ButCountsVisibleContractExpiry()
        {
            using var fx = new Fixture();
            var liveContract = fx.AddLicenseContract(DateTime.Today.AddDays(3));
            var farContract = fx.AddLicenseContract(DateTime.Today.AddDays(90));
            var duplicate = fx.AddNotification(NotificationType.ContractExpiring,
                liveContract.ID, "LicenseContract");
            var visible = fx.AddNotification(NotificationType.ContractExpiring,
                farContract.ID, "LicenseContract");
            fx.AddNotification(NotificationType.General);

            // المعروض: انتهاء العقد البعيد + العام؛ المكرر مخفي
            Assert.Equal(2, fx.Service.GetUnreadCount());
            Assert.Equal(new[] { duplicate.Id },
                fx.Service.HiddenLiveDuplicateNotificationIds());

            // التنظيف يعلّم المكرر مقروءًا ويترك المعروض
            Assert.Equal(1, fx.Service.CleanupExpiredNotifications());
            Assert.True(fx.IsRead(duplicate.Id));
            Assert.False(fx.IsRead(visible.Id));
            Assert.Equal(2, fx.Service.GetUnreadCount());
        }

        [Fact]
        public void Cleanup_LongExpiredContract_AndArchivedPausedProject_Read()
        {
            using var fx = new Fixture();
            // عقد انتهى منذ 45 يومًا: خارج نافذة التنبيه الحي
            // (±30) فلا يبقى إشعاره المخزّن «عاجل جدًا» للأبد
            var staleContract = fx.AddLicenseContract(DateTime.Today.AddDays(-45));
            var stale = fx.AddNotification(NotificationType.ContractExpiring,
                staleContract.ID, "LicenseContract");
            // عقد منتهٍ حديثًا داخل النافذة: التنبيه الحي المتوسط
            // يغطيه والمخزّن مكرر مخفي يُعلَّم مقروءًا أيضًا
            var recentContract = fx.AddLicenseContract(DateTime.Today.AddDays(-4));
            var recent = fx.AddNotification(NotificationType.ContractExpiring,
                recentContract.ID, "LicenseContract");

            // مشروع متوقف لكنه مؤرشف: إغلاق متعمد لا تنبيه له
            var client = fx.AddClient("عميل مشروع مؤرشف تجريبي");
            var type = new SiteProjectType { TypeName = "سكني تجريبي" };
            fx.Context.SiteProjectTypes.Add(type);
            fx.Context.SaveChanges();
            var archived = new SiteProject
            {
                ProjectCode = "PRJ-ARCH-T",
                ProjectName = "مشروع مؤرشف تجريبي",
                ClientId = client.ID,
                ProjectTypeId = type.Id,
                SiteAddress = "عنوان تجريبي",
                Status = "متوقفة",
                IsArchived = true
            };
            fx.Context.SiteProjects.Add(archived);
            fx.Context.SaveChanges();
            var paused = fx.AddNotification(NotificationType.ProjectPaused,
                archived.Id, "SiteProject");

            Assert.Equal(3, fx.Service.CleanupExpiredNotifications());
            Assert.True(fx.IsRead(stale.Id));
            Assert.True(fx.IsRead(recent.Id));
            Assert.True(fx.IsRead(paused.Id));
            Assert.Equal(0, fx.Service.GetUnreadCount());
        }

        // ---------- سير عمل/معاملة/مشروع/موظف/مرحلة ----------

        [Fact]
        public void Cleanup_WorkflowStep_CompletedRead_StillDelayedStays()
        {
            using var fx = new Fixture();
            var completed = fx.AddWorkflowStep("مكتملة", DateTime.Today.AddDays(-20));
            var delayed = fx.AddWorkflowStep("قيد التنفيذ", DateTime.Today.AddDays(-20));
            var n1 = fx.AddNotification(NotificationType.WorkflowStepDelayed, completed.Id, "WorkflowStep");
            var n2 = fx.AddNotification(NotificationType.WorkflowStepDelayed, delayed.Id, "WorkflowStep");

            Assert.Equal(1, fx.Service.CleanupExpiredNotifications());
            Assert.True(fx.IsRead(n1.Id));
            Assert.False(fx.IsRead(n2.Id));
        }

        [Fact]
        public void Cleanup_TransactionProjectEmployeeStage_ExpiredVsReal()
        {
            using var fx = new Fixture();

            var paidOld = fx.AddTransaction(null, TransactionType.Income, 1000m,
                DateTime.Today.AddDays(-20), "Paid");
            var unpaidOld = fx.AddTransaction(null, TransactionType.Income, 1000m,
                DateTime.Today.AddDays(-20), "Unpaid");
            var t1 = fx.AddNotification(NotificationType.TransactionDelayed, paidOld.ID, "Transaction");
            var t2 = fx.AddNotification(NotificationType.TransactionDelayed, unpaidOld.ID, "Transaction");

            var client = fx.AddClient("عميل مشروع");
            var type = new SiteProjectType { TypeName = "سكني تجريبي" };
            fx.Context.SiteProjectTypes.Add(type);
            fx.Context.SaveChanges();
            SiteProject Project(string code, string status) => new()
            {
                ProjectCode = code,
                ProjectName = "مشروع " + code,
                ClientId = client.ID,
                ProjectTypeId = type.Id,
                SiteAddress = "عنوان تجريبي",
                Status = status
            };
            var resumed = Project("PRJ-T1", "قيد التنفيذ");
            var paused = Project("PRJ-T2", "متوقفة");
            fx.Context.SiteProjects.AddRange(resumed, paused);
            fx.Context.SaveChanges();
            var p1 = fx.AddNotification(NotificationType.ProjectPaused, resumed.Id, "SiteProject");
            var p2 = fx.AddNotification(NotificationType.ProjectPaused, paused.Id, "SiteProject");

            var doneStage = new SiteProjectStage
            {
                ProjectId = resumed.Id, StageName = "حفر",
                Status = "مكتملة", PlannedEndDate = DateTime.Today.AddDays(-5)
            };
            var lateStage = new SiteProjectStage
            {
                ProjectId = resumed.Id, StageName = "خرسانة",
                Status = "قيد التنفيذ", PlannedEndDate = DateTime.Today.AddDays(-5)
            };
            fx.Context.SiteProjectStages.AddRange(doneStage, lateStage);
            fx.Context.SaveChanges();
            var s1 = fx.AddNotification(NotificationType.SiteStageDelayed, doneStage.Id, "SiteProjectStage");
            var s2 = fx.AddNotification(NotificationType.SiteStageDelayed, lateStage.Id, "SiteProjectStage");

            Employee Emp(string name, DateTime? contractEnd) => new()
            {
                Name = name,
                Status = EmployeeStatus.Active,
                ContractEndDate = contractEnd
            };
            var renewed = Emp("مجدّد", DateTime.Now.AddDays(90));
            var expiring = Emp("قرب ينتهي", DateTime.Now.AddDays(5));
            var ended = Emp("انتهى فعلًا", DateTime.Now.AddDays(-5));
            fx.Context.Employees.AddRange(renewed, expiring, ended);
            fx.Context.SaveChanges();
            var e1 = fx.AddNotification(NotificationType.EmployeeContractExpiring, renewed.Id, "Employee");
            var e2 = fx.AddNotification(NotificationType.EmployeeContractExpiring, expiring.Id, "Employee");
            var e3 = fx.AddNotification(NotificationType.EmployeeContractExpiring, ended.Id, "Employee");

            Assert.Equal(4, fx.Service.CleanupExpiredNotifications());
            Assert.True(fx.IsRead(t1.Id));
            Assert.False(fx.IsRead(t2.Id));
            Assert.True(fx.IsRead(p1.Id));
            Assert.False(fx.IsRead(p2.Id));
            Assert.True(fx.IsRead(s1.Id));
            Assert.False(fx.IsRead(s2.Id));
            Assert.True(fx.IsRead(e1.Id));
            Assert.False(fx.IsRead(e2.Id));
            // المنتهي فعلًا يحتاج قرارًا: لا يُخفى
            Assert.False(fx.IsRead(e3.Id));
        }

        // ---------- لا مساس باليدوي/المتفاعل معه ----------

        [Fact]
        public void Cleanup_NeverTouchesManualReminderCommentedOrTargeted()
        {
            using var fx = new Fixture();
            var positive = fx.AddClient("موجب", income: 5000m);

            var general = fx.AddNotification(NotificationType.General);
            var commented = fx.AddNotification(NotificationType.BalanceExhausted,
                positive.ID, "Client", comment: "تابعت مع العميل");
            var reminder = fx.AddNotification(NotificationType.BalanceExhausted,
                positive.ID, "Client", reminderDate: DateTime.Now.AddDays(1));
            var targeted = fx.AddNotification(NotificationType.BalanceExhausted,
                positive.ID, "Client", targetUser: "محاسب");

            Assert.Equal(0, fx.Service.CleanupExpiredNotifications());
            Assert.False(fx.IsRead(general.Id));
            Assert.False(fx.IsRead(commented.Id));
            Assert.False(fx.IsRead(reminder.Id));
            Assert.False(fx.IsRead(targeted.Id));
        }

        // ---------- سقف الجلب وخفة الصفحة ----------

        [Fact]
        public void NotificationLists_AreCapped()
        {
            using var fx = new Fixture();
            for (int i = 0; i < 5; i++)
                fx.AddNotification(NotificationType.General);
            Assert.Equal(2, fx.Service.GetAllNotifications(take: 2).Count);
            Assert.Equal(3, fx.Service.GetUnreadNotifications(take: 3).Count);
        }

        [Fact]
        public void NotificationsPage_VirtualizedPagedDebouncedOffUiThread()
        {
            string root = RepoRoot();
            string xaml = File.ReadAllText(Path.Combine(root, "NotificationsPage.xaml"));
            string code = ReadPartialAware(root, "NotificationsPage.xaml.cs");

            // قائمتان مُفرَّغتان افتراضيًا لا ItemsControl بلا سقف
            Assert.Contains("VirtualizingPanel.IsVirtualizing", xaml);
            Assert.Contains("VirtualizationMode\" Value=\"Recycling\"", xaml);
            Assert.Contains("<ListBox x:Name=\"SmartAlertsList\"", xaml);
            Assert.Contains("<ListBox x:Name=\"NotificationsList\"", xaml);
            Assert.DoesNotContain("<ItemsControl x:Name=\"SmartAlertsList\"", xaml);
            Assert.DoesNotContain("<ItemsControl x:Name=\"NotificationsList\"", xaml);
            Assert.Contains("LoadMore_Click", xaml);

            // تحميل تدريجي بسقف + حساب خارج خيط الواجهة + بحث مؤجل
            Assert.Contains("Take(PageSize)", code);
            Assert.Contains("Task.Run", code);
            Assert.Contains("SmartAlertsService.Load(context, DateTime.Today)", code);
            Assert.Contains("_searchDebounce", code);
            Assert.Contains("FromMilliseconds(300)", code);
            // إجراءات مفردة بتحديث محلي لا إعادة تحميل كاملة
            Assert.Contains("ApplyLocalRead", code);
            Assert.Contains("RefreshShownFromLoaded", code);
        }

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new DirectoryNotFoundException("Repo root not found");
        }
    }
}
