using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات إشعارات/مهام: تأخر بند معاملة مؤرشفة/غير نشطة
    /// لا يولد ولا يبقى وزرّه يفتح المعاملة، التذكير المستقبلي
    /// مقروء حتى موعده، دورة تذكير المهمة (متكررة/حذف/إكمال)،
    /// تسمية تاريخ ملخص واتساب حسب النوع، ووقت تذكير غير صالح.
    /// بيانات اصطناعية فقط، قاعدة SQLite مؤقتة.
    /// </summary>
    [Collection("PermissionService")]
    public class NotificationTodoReminderFixesTests
    {
        private sealed class Fixture : IDisposable
        {
            private readonly string _dir;
            private int _seq;
            public AppDbContext Context { get; }

            public Fixture()
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-notif-todo-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options;
                Context = new AppDbContext(options);
                Context.Database.EnsureCreated();
                // خزينة صحية حتى لا يولّد الفحص عجزًا يزاحم العدّ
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

            public NotificationService Notifications => new(Context);
            public TodoService Todos => new(Context);

            public WorkflowStep AddStep(
                string workflowStatus = "نشطة", bool archived = false,
                string stepStatus = "قيد التنفيذ", bool cancelled = false)
            {
                var client = new Client
                {
                    ClientCode = "C-T" + (++_seq),
                    OwnerName = "عميل تجريبي " + _seq
                };
                Context.Clients.Add(client);
                var type = new WorkflowType { Name = "نوع تجريبي " + _seq };
                Context.WorkflowTypes.Add(type);
                Context.SaveChanges();
                var template = new WorkflowTemplate
                {
                    Name = "قالب تجريبي " + _seq,
                    WorkflowTypeId = type.Id
                };
                Context.WorkflowTemplates.Add(template);
                Context.SaveChanges();
                var workflow = new Workflow
                {
                    ClientId = client.ID,
                    WorkflowTypeId = type.Id,
                    TemplateId = template.Id,
                    Title = "معاملة تجريبية " + _seq,
                    Status = workflowStatus,
                    IsArchived = archived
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
                    Name = "بند تجريبي " + _seq,
                    Status = stepStatus,
                    StartDate = DateTime.Today.AddDays(-20),
                    IsCancelled = cancelled
                };
                Context.WorkflowSteps.Add(step);
                Context.SaveChanges();
                return step;
            }

            public Notification AddStepNotification(WorkflowStep step)
            {
                var notification = new Notification
                {
                    Title = "تأخر بند",
                    Message = "نص تجريبي",
                    Type = NotificationType.WorkflowStepDelayed,
                    Priority = NotificationPriority.Medium,
                    IsRead = false,
                    CreatedAt = DateTime.Now.AddDays(-1),
                    RelatedEntityId = step.Id,
                    RelatedEntityType = "WorkflowStep",
                    ActionUrl = $"WorkflowDetails?id={step.WorkflowId}",
                    ActionButtonText = "فتح المعاملة"
                };
                Context.Notifications.Add(notification);
                Context.SaveChanges();
                return notification;
            }

            public async Task<TodoItem> AddTaskWithReminderAsync(
                TodoRecurrence recurrence = TodoRecurrence.None,
                DateTime? dueDate = null, TimeSpan? reminderTime = null)
            {
                var task = new TodoItem
                {
                    Title = "مهمة تجريبية " + (++_seq),
                    DueDate = dueDate ?? DateTime.Today.AddDays(2),
                    ReminderTime = reminderTime ?? new TimeSpan(10, 0, 0),
                    Recurrence = recurrence
                };
                await Todos.AddTaskAsync(task);
                var reminder = TodoReminderLogic.BuildReminder(
                    task, task.DueDate.Date + task.ReminderTime!.Value,
                    DateTime.Now);
                Context.Notifications.Add(reminder);
                Context.SaveChanges();
                return task;
            }

            public List<Notification> RemindersOf(int taskId) =>
                Context.Notifications.AsNoTracking().ToList()
                    .Where(n => TodoReminderLogic.TryParseTodoItemId(
                        n.AdditionalData) == taskId)
                    .ToList();

            public void Dispose()
            {
                Context.Dispose();
                try { Directory.Delete(_dir, recursive: true); }
                catch { /* ملف مؤقت */ }
            }
        }

        // ---------- 3) تأخر بند: مؤرشفة/غير نشطة + فتح المعاملة ----------

        [Fact]
        public void DelayedStep_ArchivedOrInactiveWorkflow_NeverGenerated()
        {
            using var fx = new Fixture();
            var active = fx.AddStep();
            fx.AddStep(archived: true);
            fx.AddStep(workflowStatus: "متوقفة");
            fx.AddStep(workflowStatus: "مكتملة");
            fx.AddStep(workflowStatus: "ملغاة");
            fx.AddStep(cancelled: true);

            fx.Notifications.CheckAndGenerateNotifications();

            var generated = Assert.Single(fx.Context.Notifications
                .AsNoTracking()
                .Where(n => n.Type == NotificationType.WorkflowStepDelayed)
                .ToList());
            Assert.Equal(active.Id, generated.RelatedEntityId);
            // يحمل رقم المعاملة ويفتح تفاصيلها فعلًا
            Assert.Equal($"WorkflowDetails?id={active.WorkflowId}",
                generated.ActionUrl);
            Assert.Equal("فتح المعاملة", generated.ActionButtonText);
            var target = NotificationTarget.FromStored(generated);
            Assert.NotNull(target);
            Assert.Equal(NotificationTargetKind.LicenseWorkflow, target!.Kind);
            Assert.Equal(active.WorkflowId, target.Id);
            Assert.True(target.OpensExactItem);
        }

        [Fact]
        public void DelayedStep_ArchivedOrInactiveWorkflow_CleanedUp_ActiveStays()
        {
            using var fx = new Fixture();
            var active = fx.AddStep();
            var archived = fx.AddStep(archived: true);
            var paused = fx.AddStep(workflowStatus: "متوقفة");
            var nActive = fx.AddStepNotification(active);
            var nArchived = fx.AddStepNotification(archived);
            var nPaused = fx.AddStepNotification(paused);

            Assert.Equal(2, fx.Notifications.CleanupExpiredNotifications());

            bool IsRead(int id) => fx.Context.Notifications.AsNoTracking()
                .Single(n => n.Id == id).IsRead;
            Assert.False(IsRead(nActive.Id));
            Assert.True(IsRead(nArchived.Id));
            Assert.True(IsRead(nPaused.Id));
        }

        [Fact]
        public void DelayedStep_LegacyNotification_StillOpensDashboard()
        {
            var legacy = new Notification
            {
                Type = NotificationType.WorkflowStepDelayed,
                RelatedEntityId = 9,
                RelatedEntityType = "WorkflowStep",
                ActionUrl = "WorkflowStepDetails?id=9",
                ActionButtonText = "رؤية البند"
            };
            var target = NotificationTarget.FromStored(legacy);
            Assert.NotNull(target);
            Assert.Equal(NotificationTargetKind.WorkflowDashboard, target!.Kind);
            Assert.Null(target.Id);
        }

        // ---------- 4) تذكير مستقبلي مقروء حتى موعده ----------

        [Fact]
        public void FutureReminder_CreatedRead_SchedulerFlipsAtDue()
        {
            using var fx = new Fixture();
            var now = DateTime.Now;
            var future = new Notification
            {
                Title = "تذكير مستقبلي",
                Message = "نص",
                Type = NotificationType.General,
                Priority = NotificationPriority.High,
                IsRead = true,
                ReadAt = now,
                CreatedAt = now,
                ReminderDate = now.AddHours(2),
                IsReminderSent = false
            };
            fx.Context.Notifications.Add(future);
            fx.Context.SaveChanges();

            // قبل الموعد: لا إرسال ويبقى مقروءًا خارج الشارة
            Assert.Empty(fx.Notifications.CheckScheduledReminders());
            Assert.Equal(0, fx.Notifications.GetUnreadCount());

            // حلّ الموعد: المجدول يقلبه غير مقروء بلا ختم قراءة
            var stored = fx.Context.Notifications.Single(n => n.Id == future.Id);
            stored.ReminderDate = now.AddMinutes(-1);
            fx.Context.SaveChanges();
            var sent = Assert.Single(fx.Notifications.CheckScheduledReminders());
            Assert.False(sent.IsRead);
            Assert.Null(sent.ReadAt);
            Assert.True(sent.IsReminderSent);
            Assert.Equal(1, fx.Notifications.GetUnreadCount());
        }

        [Fact]
        public void BuildReminder_FutureRead_PastUnread_AndCarriesTaskId()
        {
            var task = new TodoItem { Id = 42, Title = "مهمة", ClientId = 7 };
            var now = new DateTime(2026, 12, 20, 9, 0, 0);

            var future = TodoReminderLogic.BuildReminder(
                task, now.AddHours(3), now);
            Assert.True(future.IsRead);
            Assert.Equal(now, future.ReadAt);
            Assert.Equal(42, TodoReminderLogic.TryParseTodoItemId(
                future.AdditionalData));
            Assert.Equal(7, future.RelatedEntityId);
            Assert.Equal("Client", future.RelatedEntityType);

            var past = TodoReminderLogic.BuildReminder(
                task, now.AddHours(-1), now);
            Assert.False(past.IsRead);
            Assert.Null(past.ReadAt);

            // صيغ أخرى/فاسدة لا تُربط بالتخمين
            Assert.Null(TodoReminderLogic.TryParseTodoItemId(null));
            Assert.Null(TodoReminderLogic.TryParseTodoItemId("ليس json"));
            Assert.Null(TodoReminderLogic.TryParseTodoItemId("{\"other\":42}"));
        }

        [Fact]
        public void DeleteAllRead_KeepsUnsentFutureReminder()
        {
            using var fx = new Fixture();
            var now = DateTime.Now;
            fx.Context.Notifications.AddRange(
                new Notification
                {
                    Title = "مقروء عادي", Message = "نص",
                    Type = NotificationType.General, IsRead = true,
                    ReadAt = now, CreatedAt = now
                },
                new Notification
                {
                    Title = "تذكير مستقبلي", Message = "نص",
                    Type = NotificationType.General, IsRead = true,
                    ReadAt = now, CreatedAt = now,
                    ReminderDate = now.AddDays(1), IsReminderSent = false
                });
            fx.Context.SaveChanges();

            fx.Notifications.DeleteAllRead();

            var remaining = Assert.Single(
                fx.Context.Notifications.AsNoTracking().ToList());
            Assert.Equal("تذكير مستقبلي", remaining.Title);
        }

        // ---------- 5) دورة تذكير المهمة ----------

        [Fact]
        public async Task CompleteRecurring_CreatesNextReminder_AndCancelsCurrent()
        {
            using var fx = new Fixture();
            var task = await fx.AddTaskWithReminderAsync(
                TodoRecurrence.Daily, DateTime.Today.AddDays(1));

            await fx.Todos.CompleteTaskAsync(task.Id);

            var current = Assert.Single(fx.RemindersOf(task.Id));
            Assert.True(current.IsRead);
            Assert.True(current.IsReminderSent); // ملغي: لا ينبّه عند موعده

            var next = fx.Context.TodoItems.AsNoTracking()
                .Single(t => t.RecurrenceSourceId == task.Id);
            var nextReminder = Assert.Single(fx.RemindersOf(next.Id));
            Assert.Equal(next.DueDate.Date + new TimeSpan(10, 0, 0),
                nextReminder.ReminderDate);
            Assert.False(nextReminder.IsReminderSent);
            Assert.True(nextReminder.IsRead); // مستقبلي: مقروء حتى موعده

            // إلغاء الإكمال يعيد تذكيرها، وإعادته لا تكرر التالية/تذكيرها
            await fx.Todos.UncompleteTaskAsync(task.Id);
            current = Assert.Single(fx.RemindersOf(task.Id));
            Assert.False(current.IsReminderSent);
            Assert.True(current.IsRead);

            await fx.Todos.CompleteTaskAsync(task.Id);
            Assert.Single(fx.Context.TodoItems.AsNoTracking()
                .Where(t => t.RecurrenceSourceId == task.Id).ToList());
            Assert.Single(fx.RemindersOf(next.Id));
            current = Assert.Single(fx.RemindersOf(task.Id));
            Assert.True(current.IsReminderSent);
        }

        [Fact]
        public async Task CompleteNonRecurring_MarksAndCancelsItsReminder()
        {
            using var fx = new Fixture();
            var task = await fx.AddTaskWithReminderAsync();

            await fx.Todos.CompleteTaskAsync(task.Id);

            var reminder = Assert.Single(fx.RemindersOf(task.Id));
            Assert.True(reminder.IsRead);
            Assert.True(reminder.IsReminderSent);
            // المجدول لا يقلبه بعد موعده
            var stored = fx.Context.Notifications.Single(n => n.Id == reminder.Id);
            stored.ReminderDate = DateTime.Now.AddMinutes(-5);
            fx.Context.SaveChanges();
            Assert.Empty(fx.Notifications.CheckScheduledReminders());
        }

        [Fact]
        public async Task DeleteTask_DeletesUnsentReminder_KeepsSent()
        {
            using var fx = new Fixture();
            var unsentTask = await fx.AddTaskWithReminderAsync();
            var sentTask = await fx.AddTaskWithReminderAsync();
            var sent = fx.Context.Notifications.AsEnumerable().Single(n =>
                TodoReminderLogic.TryParseTodoItemId(n.AdditionalData) == sentTask.Id);
            sent.IsReminderSent = true;
            sent.IsRead = false;
            fx.Context.SaveChanges();

            await fx.Todos.DeleteTaskAsync(unsentTask.Id);
            await fx.Todos.DeleteTaskAsync(sentTask.Id);

            Assert.Empty(fx.RemindersOf(unsentTask.Id));
            Assert.Single(fx.RemindersOf(sentTask.Id));
        }

        // ---------- 8ب) تسمية تاريخ ملخص واتساب حسب النوع ----------

        [Fact]
        public void WhatsAppSummary_ReferenceDateLabelByKind()
        {
            var today = new DateTime(2026, 12, 20);
            var alerts = new List<SmartAlert>
            {
                // مستحق: آخر حركة في الماضي — أقدمها مرجع
                new(SmartAlertKind.Receivable, NotificationPriority.Medium,
                    "مستحق 1", "تفصيل", 1000m, today.AddDays(-30), "آخر حركة"),
                new(SmartAlertKind.Receivable, NotificationPriority.Medium,
                    "مستحق 2", "تفصيل", 1000m, today.AddDays(-5), "آخر حركة"),
                // عقد: منتهٍ وقادم — أقرب قادم هو المرجع لا المنتهي
                new(SmartAlertKind.ContractExpiring, NotificationPriority.Medium,
                    "عقد منتهٍ", "تفصيل", null, today.AddDays(-10), "تاريخ الانتهاء"),
                new(SmartAlertKind.ContractExpiring, NotificationPriority.High,
                    "عقد قادم", "تفصيل", null, today.AddDays(3), "تاريخ الانتهاء"),
                new(SmartAlertKind.ContractExpiring, NotificationPriority.Medium,
                    "عقد أبعد", "تفصيل", null, today.AddDays(20), "تاريخ الانتهاء"),
                // رخص منتهية كلها: أحدث منتهٍ مرجع
                new(SmartAlertKind.LicenseExpiring, NotificationPriority.Medium,
                    "رخصة منتهية قديمًا", "تفصيل", null, today.AddDays(-40), "انتهاء الرخصة"),
                new(SmartAlertKind.LicenseExpiring, NotificationPriority.Medium,
                    "رخصة منتهية حديثًا", "تفصيل", null, today.AddDays(-2), "انتهاء الرخصة"),
                // ترخيص واقف: استحقاق فائت — أقدمه مرجع
                new(SmartAlertKind.LicenseStalled, NotificationPriority.High,
                    "واقف 1", "تفصيل", null, today.AddDays(-9), "استحقاق الخطوة"),
                new(SmartAlertKind.LicenseStalled, NotificationPriority.Medium,
                    "واقف 2", "تفصيل", null, today.AddDays(-1), "آخر حركة")
            };

            string summary = SmartAlertsBuilder.BuildWhatsAppSummary(alerts, today);

            Assert.Contains("أقدم تاريخ مرجعي (آخر حركة): 2026-11-20", summary);
            Assert.Contains("أقرب تاريخ (تاريخ الانتهاء): 2026-12-23", summary);
            Assert.Contains("أحدث تاريخ مرجعي (انتهاء الرخصة): 2026-12-18", summary);
            Assert.Contains("أقدم تاريخ مرجعي (استحقاق الخطوة): 2026-12-11", summary);
            Assert.DoesNotContain("أقرب تاريخ (آخر حركة)", summary);
            Assert.DoesNotContain("أقرب تاريخ (استحقاق الخطوة)", summary);
        }

        // ---------- 8ج) وقت تذكير غير صالح ----------

        [Theory]
        [InlineData("", true, null)]
        [InlineData("14:30", true, "14:30")]
        [InlineData("00:00", true, "00:00")]
        [InlineData("23:59", true, "23:59")]
        [InlineData("24:00", false, null)]
        [InlineData("25:30", false, null)]
        [InlineData("-01:00", false, null)]
        [InlineData("ليس وقتًا", false, null)]
        [InlineData("14:99", false, null)]
        public void ReminderTime_ParseValidatesWithinDay(
            string text, bool valid, string? expected)
        {
            bool ok = TodoReminderLogic.TryParseReminderTime(
                text, out var parsed, out var error);
            Assert.Equal(valid, ok);
            if (valid)
            {
                Assert.Null(error);
                Assert.Equal(
                    expected == null ? (TimeSpan?)null : TimeSpan.Parse(expected),
                    parsed);
            }
            else
            {
                Assert.Null(parsed);
                Assert.Contains("غير صالح", error);
            }
        }

        [Fact]
        public async Task AddTask_InvalidReminderTime_Rejected()
        {
            using var fx = new Fixture();
            var task = new TodoItem
            {
                Title = "مهمة بوقت فاسد",
                DueDate = DateTime.Today,
                ReminderTime = TimeSpan.FromHours(25)
            };
            await Assert.ThrowsAsync<ArgumentException>(
                () => fx.Todos.AddTaskAsync(task));
            Assert.Empty(fx.Context.TodoItems.ToList());
        }

        [Fact]
        public void TodoPage_InvalidReminderTime_StopsAddWithMessage()
        {
            string root = RepoRoot();
            string code = File.ReadAllText(Path.Combine(root, "TodoPage.xaml.cs"));
            Assert.Contains("TryParseReminderTime", code);
            Assert.Contains("MessageBox.Show(timeError", code);
            // الإيقاف قبل إضافة المهمة لا بعدها
            Assert.True(code.IndexOf("TryParseReminderTime", StringComparison.Ordinal) <
                        code.IndexOf("service.AddTaskAsync(task)", StringComparison.Ordinal));
            string notifications = ReadPartialAware(
                root, "NotificationsPage.xaml.cs");
            Assert.Contains("futureReminder", notifications);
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
