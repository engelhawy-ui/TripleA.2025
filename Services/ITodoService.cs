using SimpleAccountingAppNew.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// واجهة خدمة قائمة المهام
    /// </summary>
    public interface ITodoService
    {
        /// <summary>
        /// ترحيل المهام غير المكتملة الفائتة إلى اليوم.
        /// ثابت النتيجة: تكراره في اليوم نفسه لا يغير شيئًا إضافيًا
        /// </summary>
        Task PerformRolloverAsync();

        /// <summary>
        /// مهام يوم بعينه (مع أسماء الربط للعرض)
        /// </summary>
        Task<List<TodoItem>> GetTasksForDateAsync(DateTime date);

        /// <summary>
        /// كل المهام (للتقارير والإحصاء)
        /// </summary>
        Task<List<TodoItem>> GetAllTasksAsync();

        /// <summary>
        /// إضافة مهمة (الربط بعميل/مشروع اختياري ويُتحقق من وجوده)
        /// </summary>
        Task<TodoItem> AddTaskAsync(TodoItem task);

        /// <summary>
        /// تعديل مهمة قائمة
        /// </summary>
        Task UpdateTaskAsync(TodoItem task);

        /// <summary>
        /// حذف مهمة
        /// </summary>
        Task DeleteTaskAsync(int taskId);

        /// <summary>
        /// إكمال مهمة — والمتكررة تولّد التالية بلا ازدواج
        /// </summary>
        Task CompleteTaskAsync(int taskId);

        /// <summary>
        /// إلغاء إكمال مهمة
        /// </summary>
        Task UncompleteTaskAsync(int taskId);

        /// <summary>
        /// تأجيل مهمة لتاريخ بعينه (يزيد عدّاد الترحيل)
        /// </summary>
        Task PostponeTaskAsync(int taskId, DateTime newDate);

        /// <summary>
        /// التصنيفات المستخدمة في المهام
        /// </summary>
        Task<List<string>> GetCategoriesAsync();

        /// <summary>
        /// إحصاءات المهام
        /// </summary>
        Task<TodoStatistics> GetStatisticsAsync();
    }

    public class TodoStatistics
    {
        public int CompletedThisWeek { get; set; }
        public int CompletedThisMonth { get; set; }
        public List<TodoItem> MostPostponedTasks { get; set; } = new();
        public double CompletionRate { get; set; }
    }
}
