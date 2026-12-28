using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خدمة قائمة المهام: ترحيل الفائت، ربط اختياري بعميل/مشروع،
    /// وتكرار يولّد التالية عند الإكمال بلا ازدواج (بند 17).
    /// </summary>
    public class TodoService : ITodoService, IDisposable
    {
        private readonly AppDbContext _context;

        /// <summary>
        /// الخدمة تملك السياق الممرر: إغلاقها يغلقه. من
        /// أنشأها بـnew ولم يغلقها يبقى سلوكه كما كان، ومن
        /// حلّها من نطاق جذر التركيب يُغلق سياقه مع النطاق.
        /// </summary>
        public TodoService(AppDbContext context)
        {
            _context = context;
        }

        public void Dispose() => _context.Dispose();

        // خطة 4 مهمة 39: سجل المهمة يمر بسياسة صلاحية
        // السجل في الخدمة (مديول المواقع مالك مسار
        // المهام) قبل أي كتابة — لا إخفاء زر وحده.
        private static void RequireTask(
            RecordAction action, int taskId) =>
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Todo, "todo",
                taskId.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                action);

        /// <summary>
        /// Performs rollover for all incomplete tasks that are past their due date
        /// Rules:
        /// - Only tasks where IsCompleted == false AND DueDate < Today are moved
        /// - DueDate is set to Today
        /// - RolloverCount is incremented by the number of days skipped
        /// - OriginalDate never changes
        /// - This is IDEMPOTENT: running it multiple times in the same day gives the same result
        /// - Completed tasks are NEVER moved
        /// </summary>
        public async Task PerformRolloverAsync()
        {
            // خطة 4 مهمة 39: الترحيل كتابة نظامية عند فتح
            // الصفحة؛ من لا يملك التعديل (مشاهد) يقرأ بلا
            // أن يكتب باسمه، والترحيل يتم بأول مستخدم مخوّل.
            if (PermissionService.IsDeniedForLoggedInUser(
                    AppPermission.Edit))
                return;
            var today = DateTime.Today;

            // Get all incomplete tasks that are past their due date
            var tasksToRoll = await _context.TodoItems
                .Where(t => !t.IsCompleted && t.DueDate < today)
                .ToListAsync();

            if (!tasksToRoll.Any())
                return;

            foreach (var task in tasksToRoll)
            {
                // Calculate how many days have passed
                var daysSkipped = (today - task.DueDate.Date).Days;

                // Only proceed if daysSkipped > 0 (guard against negative if system date changed backwards)
                if (daysSkipped > 0)
                {
                    task.DueDate = today;
                    task.RolloverCount += daysSkipped;
                    task.UpdatedAt = DateTime.Now;
                    // OriginalDate stays unchanged
                }
            }

            await _context.SaveChangesAsync();
        }

        public async Task<List<TodoItem>> GetTasksForDateAsync(DateTime date)
        {
            var dateOnly = date.Date;
            var tasks = await _context.TodoItems
                .Where(t => t.DueDate.Date == dateOnly)
                .OrderBy(t => t.IsCompleted)
                .ThenByDescending(t => t.Priority)
                .ThenBy(t => t.SortOrder)
                .ThenBy(t => t.CreatedAt)
                .ToListAsync();
            await FillLinkNamesAsync(tasks);
            return tasks;
        }

        /// <summary>أسماء العميل/المشروع المرتبطين للعرض (لا تُخزَّن).</summary>
        private async Task FillLinkNamesAsync(List<TodoItem> tasks)
        {
            var clientIds = tasks.Where(t => t.ClientId.HasValue)
                .Select(t => t.ClientId!.Value).Distinct().ToList();
            if (clientIds.Count > 0)
            {
                var names = await _context.Clients
                    .Where(c => clientIds.Contains(c.ID))
                    .Select(c => new { c.ID, c.OwnerName })
                    .ToDictionaryAsync(c => c.ID, c => c.OwnerName);
                foreach (var task in tasks.Where(t => t.ClientId.HasValue))
                    if (names.TryGetValue(task.ClientId!.Value, out var name))
                        task.ClientName = name;
            }

            var projectIds = tasks.Where(t => t.SiteProjectId.HasValue)
                .Select(t => t.SiteProjectId!.Value).Distinct().ToList();
            if (projectIds.Count > 0)
            {
                var names = await _context.SiteProjects
                    .Where(pr => projectIds.Contains(pr.Id))
                    .Select(pr => new { pr.Id, pr.ProjectName })
                    .ToDictionaryAsync(pr => pr.Id, pr => pr.ProjectName);
                foreach (var task in tasks.Where(t => t.SiteProjectId.HasValue))
                    if (names.TryGetValue(task.SiteProjectId!.Value, out var name))
                        task.SiteProjectName = name;
            }
        }

        /// <summary>
        /// الربط اختياري لكن إن اختير وجب وجوده فعلًا، حتى لا
        /// ترتبط مهمة برقم وهمي من قائمة قديمة.
        /// </summary>
        private async Task ValidateLinksAsync(TodoItem task)
        {
            if (task.ClientId.HasValue &&
                !await _context.Clients.AnyAsync(c => c.ID == task.ClientId.Value))
                throw new ArgumentException(
                    "العميل المرتبط بالمهمة غير موجود. ما تفعل: اختر عميلًا من القائمة أو اترك الربط فارغًا.");
            if (task.SiteProjectId.HasValue &&
                !await _context.SiteProjects.AnyAsync(pr => pr.Id == task.SiteProjectId.Value))
                throw new ArgumentException(
                    "المشروع المرتبط بالمهمة غير موجود. ما تفعل: اختر مشروعًا من القائمة أو اترك الربط فارغًا.");
        }

        public async Task<List<TodoItem>> GetAllTasksAsync()
        {
            return await _context.TodoItems
                .OrderByDescending(t => t.DueDate)
                .ThenByDescending(t => t.Priority)
                .ThenBy(t => t.SortOrder)
                .ToListAsync();
        }

        public async Task<TodoItem> AddTaskAsync(TodoItem task)
        {
            RequireTask(RecordAction.Create, 0);
            // Validate title
            if (string.IsNullOrWhiteSpace(task.Title))
                throw new ArgumentException("عنوان المهمة مطلوب");
            if (!TodoReminderLogic.IsValidReminderTime(task.ReminderTime))
                throw new ArgumentException(
                    "وقت التذكير غير صالح. ما تفعل: اكتبه داخل اليوم بين 00:00 و23:59 أو اتركه فارغًا.");

            task.Title = task.Title.Trim();
            await ValidateLinksAsync(task);
            task.CreatedAt = DateTime.Now;
            task.UpdatedAt = DateTime.Now;
            task.OriginalDate = task.DueDate.Date;
            task.RolloverCount = 0;
            task.SortOrder = await GetNextSortOrderAsync(task.DueDate.Date);

            _context.TodoItems.Add(task);
            await _context.SaveChangesAsync();
            return task;
        }

        public async Task UpdateTaskAsync(TodoItem task)
        {
            RequireTask(RecordAction.Edit, task.Id);
            if (string.IsNullOrWhiteSpace(task.Title))
                throw new ArgumentException("عنوان المهمة مطلوب");

            task.Title = task.Title.Trim();
            await ValidateLinksAsync(task);
            task.UpdatedAt = DateTime.Now;

            try
            {
                _context.TodoItems.Update(task);
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                // Handle concurrency gracefully - reload and retry
                var currentTask = await _context.TodoItems.FindAsync(task.Id);
                if (currentTask == null)
                    throw new Exception("المهمة غير موجودة");

                currentTask.Title = task.Title;
                currentTask.Notes = task.Notes;
                currentTask.Priority = task.Priority;
                currentTask.Category = task.Category;
                currentTask.ReminderTime = task.ReminderTime;
                currentTask.ClientId = task.ClientId;
                currentTask.SiteProjectId = task.SiteProjectId;
                currentTask.Recurrence = task.Recurrence;
                currentTask.SortOrder = task.SortOrder;
                currentTask.UpdatedAt = DateTime.Now;

                await _context.SaveChangesAsync();
            }
        }

        /// <summary>
        /// إشعارات تذكير مهمة بعينها بربط AdditionalData
        /// ({"todoItemId":N}) — التذكيرات القديمة بلا ربط لا
        /// تُمسّ لأنها لا تحمل معرف مهمتها.
        /// </summary>
        private async Task<List<Notification>> LoadTaskRemindersAsync(int taskId)
        {
            var candidates = await _context.Notifications
                .Where(n => n.AdditionalData != null &&
                            n.AdditionalData.Contains("todoItemId"))
                .ToListAsync();
            return candidates
                .Where(n => TodoReminderLogic.TryParseTodoItemId(n.AdditionalData) == taskId)
                .ToList();
        }

        /// <summary>
        /// إلغاء تذكير مهمة اكتملت: يُعلَّم مقروءًا، وغير
        /// المرسل منه يُختم مرسلًا حتى لا يقلبه المجدول غير
        /// مقروء عند موعده لمهمة منتهية.
        /// </summary>
        private async Task CancelTaskRemindersAsync(int taskId, DateTime now)
        {
            foreach (var reminder in await LoadTaskRemindersAsync(taskId))
            {
                reminder.IsRead = true;
                reminder.ReadAt = now;
                reminder.IsReminderSent = true;
            }
        }

        /// <summary>
        /// إنشاء تذكير المهمة التالية إن كان لها وقت تذكير ولا
        /// تذكير مربوطًا بها بعد (إلغاء الإكمال وإعادته لا
        /// يكرره). يحتاج معرف المهمة محفوظًا قبل الإنشاء.
        /// </summary>
        private async Task EnsureTaskReminderAsync(TodoItem task, DateTime now)
        {
            if (!task.ReminderTime.HasValue || task.Id == 0)
                return;
            if ((await LoadTaskRemindersAsync(task.Id)).Count > 0)
                return;
            var reminderDateTime = task.DueDate.Date + task.ReminderTime.Value;
            _context.Notifications.Add(
                TodoReminderLogic.BuildReminder(task, reminderDateTime, now));
        }

        public async Task DeleteTaskAsync(int taskId)
        {
            RequireTask(RecordAction.Delete, taskId);
            var task = await _context.TodoItems.FindAsync(taskId);
            if (task != null)
            {
                // تذكيرها غير المرسل يموت معها حتى لا ينبّه
                // لمهمة محذوفة؛ المرسل تاريخ يبقى.
                foreach (var reminder in await LoadTaskRemindersAsync(taskId))
                    if (!reminder.IsReminderSent)
                        _context.Notifications.Remove(reminder);
                _context.TodoItems.Remove(task);
                await _context.SaveChangesAsync();
            }
        }

        public async Task CompleteTaskAsync(int taskId)
        {
            RequireTask(RecordAction.Edit, taskId);
            var task = await _context.TodoItems.FindAsync(taskId);
            if (task == null)
                return;

            bool wasCompleted = task.IsCompleted;
            var now = DateTime.Now;
            task.IsCompleted = true;
            task.CompletedAt = now;
            task.UpdatedAt = now;

            TodoItem? next = null;
            if (!wasCompleted)
            {
                // تذكير المكتملة (متكررة أو لا) يُلغى/يُعلَّم:
                // لا تنبيه عند موعده لمهمة انتهت.
                await CancelTaskRemindersAsync(task.Id, now);

                // مهمة متكررة (بند 17): تُنشأ التالية عند انتقال
                // الإكمال فقط، وبشرط ألا تكون وُلدت قبلًا من هذه
                // المهمة — إلغاء الإكمال ثم إعادته لا يكررها، وحذف
                // التالية ثم إعادة الإكمال يعيد إنشاءها.
                if (task.Recurrence != TodoRecurrence.None)
                {
                    next = await _context.TodoItems
                        .FirstOrDefaultAsync(t => t.RecurrenceSourceId == task.Id);
                    if (next == null)
                    {
                        next = TodoRecurrenceLogic.BuildNext(task, DateTime.Today);
                        if (next != null)
                        {
                            next.SortOrder = await GetNextSortOrderAsync(next.DueDate);
                            _context.TodoItems.Add(next);
                        }
                    }
                }
            }

            await _context.SaveChangesAsync();

            // تذكير التالية بعد حفظها (يحتاج معرفها للربط):
            // يُنشأ مقروءًا ما دام موعده مستقبليًا، والمجدول
            // يقلبه عند الحلول. إن وُجد تذكيرها قبلًا لا يكرر.
            if (next != null && !next.IsCompleted)
            {
                await EnsureTaskReminderAsync(next, now);
                await _context.SaveChangesAsync();
            }
        }

        public async Task UncompleteTaskAsync(int taskId)
        {
            RequireTask(RecordAction.Edit, taskId);
            var task = await _context.TodoItems.FindAsync(taskId);
            if (task != null)
            {
                task.IsCompleted = false;
                task.CompletedAt = null;
                task.UpdatedAt = DateTime.Now;

                // If the task was completed on a past day, move it to today
                // This ensures uncompleted tasks from history roll forward
                if (task.DueDate < DateTime.Today)
                {
                    var daysSkipped = (DateTime.Today - task.DueDate.Date).Days;
                    if (daysSkipped > 0)
                    {
                        task.DueDate = DateTime.Today;
                        task.RolloverCount += daysSkipped;
                    }
                }

                // تذكير مستقبلي أُلغي عند الإكمال يعود مجدولًا
                // (مقروءًا حتى موعده): موعده لم يحلّ بعد فختم
                // «مرسل» عليه لا يكون إلا إلغاء الإكمال.
                var now = DateTime.Now;
                foreach (var reminder in await LoadTaskRemindersAsync(task.Id))
                {
                    if (reminder.ReminderDate.HasValue &&
                        reminder.ReminderDate.Value > now &&
                        reminder.IsReminderSent)
                    {
                        reminder.IsReminderSent = false;
                        reminder.IsRead = true;
                        reminder.ReadAt = now;
                    }
                }

                await _context.SaveChangesAsync();
            }
        }

        public async Task PostponeTaskAsync(int taskId, DateTime newDate)
        {
            RequireTask(RecordAction.Edit, taskId);
            var task = await _context.TodoItems.FindAsync(taskId);
            if (task != null)
            {
                var oldDate = task.DueDate.Date;
                var newDateOnly = newDate.Date;

                // Calculate days difference
                var daysDifference = (newDateOnly - oldDate).Days;

                // Only increment rollover count if moving to a future date
                if (daysDifference > 0)
                {
                    task.RolloverCount += daysDifference;
                }

                task.DueDate = newDateOnly;
                task.UpdatedAt = DateTime.Now;
                await _context.SaveChangesAsync();
            }
        }

        public async Task<List<string>> GetCategoriesAsync()
        {
            return await _context.TodoItems
                .Where(t => !string.IsNullOrEmpty(t.Category))
                .Select(t => t.Category!)
                .Distinct()
                .OrderBy(c => c)
                .ToListAsync();
        }

        public async Task<TodoStatistics> GetStatisticsAsync()
        {
            var today = DateTime.Today;
            var weekAgo = today.AddDays(-7);
            var monthAgo = today.AddMonths(-1);

            var allTasks = await _context.TodoItems.ToListAsync();

            var completedThisWeek = allTasks.Count(t =>
                t.IsCompleted &&
                t.CompletedAt.HasValue &&
                t.CompletedAt.Value.Date >= weekAgo);

            var completedThisMonth = allTasks.Count(t =>
                t.IsCompleted &&
                t.CompletedAt.HasValue &&
                t.CompletedAt.Value.Date >= monthAgo);

            var mostPostponedTasks = allTasks
                .Where(t => !t.IsCompleted)
                .OrderByDescending(t => t.RolloverCount)
                .Take(5)
                .ToList();

            var totalTasks = allTasks.Count;
            var completedTasks = allTasks.Count(t => t.IsCompleted);
            var completionRate = totalTasks > 0 ? (double)completedTasks / totalTasks * 100 : 0;

            return new TodoStatistics
            {
                CompletedThisWeek = completedThisWeek,
                CompletedThisMonth = completedThisMonth,
                MostPostponedTasks = mostPostponedTasks,
                CompletionRate = completionRate
            };
        }

        private async Task<int> GetNextSortOrderAsync(DateTime date)
        {
            var maxSortOrder = await _context.TodoItems
                .Where(t => t.DueDate.Date == date.Date)
                .MaxAsync(t => (int?)t.SortOrder) ?? 0;
            return maxSortOrder + 1;
        }
    }
}
