using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// represents a single task in the to-do list
    /// </summary>
    public class TodoItem
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [MaxLength(2000)]
        public string? Notes { get; set; }

        /// <summary>
        /// The day the task currently belongs to (DATE ONLY)
        /// </summary>
        [Column(TypeName = "date")]
        public DateTime DueDate { get; set; }

        /// <summary>
        /// The day the task was first created for (DATE ONLY, never changes)
        /// </summary>
        [Column(TypeName = "date")]
        public DateTime OriginalDate { get; set; }

        public TodoPriority Priority { get; set; } = TodoPriority.Normal;

        [MaxLength(100)]
        public string? Category { get; set; }

        /// <summary>
        /// Optional time of day for reminder
        /// </summary>
        public TimeSpan? ReminderTime { get; set; }

        public bool IsCompleted { get; set; }

        public DateTime? CompletedAt { get; set; }

        /// <summary>
        /// Number of times this task has been rolled over to a new day
        /// </summary>
        public int RolloverCount { get; set; } = 0;

        /// <summary>
        /// For manual ordering within a day
        /// </summary>
        public int SortOrder { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public DateTime UpdatedAt { get; set; } = DateTime.Now;
    }

    public enum TodoPriority
    {
        Low = 0,
        Normal = 1,
        High = 2,
        Urgent = 3
    }
}
