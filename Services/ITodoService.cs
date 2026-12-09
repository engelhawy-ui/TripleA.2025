using SimpleAccountingAppNew.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// Service interface for to-do list operations
    /// </summary>
    public interface ITodoService
    {
        /// <summary>
        /// Performs rollover for all incomplete tasks that are past their due date
        /// This is idempotent - running it multiple times in the same day gives the same result
        /// </summary>
        Task PerformRolloverAsync();

        /// <summary>
        /// Gets all tasks for a specific date
        /// </summary>
        Task<List<TodoItem>> GetTasksForDateAsync(DateTime date);

        /// <summary>
        /// Gets all tasks (for reports and statistics)
        /// </summary>
        Task<List<TodoItem>> GetAllTasksAsync();

        /// <summary>
        /// Adds a new task
        /// </summary>
        Task<TodoItem> AddTaskAsync(TodoItem task);

        /// <summary>
        /// Updates an existing task
        /// </summary>
        Task UpdateTaskAsync(TodoItem task);

        /// <summary>
        /// Deletes a task
        /// </summary>
        Task DeleteTaskAsync(int taskId);

        /// <summary>
        /// Marks a task as completed
        /// </summary>
        Task CompleteTaskAsync(int taskId);

        /// <summary>
        /// Marks a task as incomplete (un-completes it)
        /// </summary>
        Task UncompleteTaskAsync(int taskId);

        /// <summary>
        /// Postpones a task to a specific date (increments rollover count)
        /// </summary>
        Task PostponeTaskAsync(int taskId, DateTime newDate);

        /// <summary>
        /// Gets all unique categories used in tasks
        /// </summary>
        Task<List<string>> GetCategoriesAsync();

        /// <summary>
        /// Gets statistics for reports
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
