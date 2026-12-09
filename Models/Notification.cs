using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>
    /// نموذج الإشعار الرئيسي
    /// </summary>
    public class Notification
    {
        [Key]
        public int Id { get; set; }

        /// <summary>
        /// عنوان الإشعار
        /// </summary>
        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        /// <summary>
        /// نص الإشعار التفصيلي
        /// </summary>
        [Required]
        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// نوع الإشعار
        /// </summary>
        [Required]
        public NotificationType Type { get; set; }

        /// <summary>
        /// مستوى الأولوية
        /// </summary>
        [Required]
        public NotificationPriority Priority { get; set; }

        /// <summary>
        /// حالة القراءة
        /// </summary>
        [Required]
        public bool IsRead { get; set; } = false;

        /// <summary>
        /// تاريخ ووقت الإنشاء
        /// </summary>
        [Required]
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        /// <summary>
        /// تاريخ ووقت القراءة
        /// </summary>
        public DateTime? ReadAt { get; set; }

        /// <summary>
        /// معرف الكيان المرتبط (مثلاً: ClientId, WorkflowId, إلخ)
        /// </summary>
        public int? RelatedEntityId { get; set; }

        /// <summary>
        /// نوع الكيان المرتبط
        /// </summary>
        [MaxLength(100)]
        public string? RelatedEntityType { get; set; }

        /// <summary>
        /// رابط الإجراء (مثلاً: فتح صفحة معينة)
        /// </summary>
        [MaxLength(500)]
        public string? ActionUrl { get; set; }

        /// <summary>
        /// نص زر الإجراء
        /// </summary>
        [MaxLength(100)]
        public string? ActionButtonText { get; set; }

        /// <summary>
        /// تعليق على الإشعار
        /// </summary>
        [MaxLength(1000)]
        public string? Comment { get; set; }

        /// <summary>
        /// تاريخ ووقت التذكير (للإشعارات المجدولة)
        /// </summary>
        public DateTime? ReminderDate { get; set; }

        /// <summary>
        /// هل تم إرسال الإشعار المحدد بوقت؟
        /// </summary>
        public bool IsReminderSent { get; set; } = false;

        /// <summary>
        /// بيانات إضافية بصيغة JSON
        /// </summary>
        public string? AdditionalData { get; set; }

        /// <summary>
        /// اسم المستخدم الذي أستلم الإشعار
        /// </summary>
        [MaxLength(100)]
        public string? TargetUser { get; set; }

        /// <summary>
        /// هل تم إرسال كإشعار سطح المكتب؟
        /// </summary>
        public bool IsDesktopNotificationSent { get; set; } = false;

        /// <summary>
        /// تاريخ إرسال إشعار سطح المكتب
        /// </summary>
        public DateTime? DesktopNotificationSentAt { get; set; }
    }

    /// <summary>
    /// أنواع الإشعارات
    /// </summary>
    public enum NotificationType
    {
        [Display(Name = "انتهاء رصيد")]
        BalanceExhausted = 1,

        [Display(Name = "تأخر معاملة")]
        TransactionDelayed = 2,

        [Display(Name = "عجز خزينة")]
        TreasuryShortage = 3,

        [Display(Name = "توقف مشروع")]
        ProjectPaused = 7,

        [Display(Name = "تأخر بند")]
        WorkflowStepDelayed = 8,

        [Display(Name = "رصيد مستحق للمورد")]
        SupplierOverdue = 9,

        [Display(Name = "انتهاء عقد")]
        ContractExpiring = 10,

        [Display(Name = "انتهاء عقد الموظف")]
        EmployeeContractExpiring = 11,

        [Display(Name = "تأخر مرحلة مشروع")]
        SiteStageDelayed = 12,

        [Display(Name = "إشعار عام")]
        General = 99
    }

    /// <summary>
    /// مستويات الأولوية
    /// </summary>
    public enum NotificationPriority
    {
        [Display(Name = "عادي")]
        Low = 1,

        [Display(Name = "متوسط")]
        Medium = 2,

        [Display(Name = "عاجل")]
        High = 3,

        [Display(Name = "عاجل جداً")]
        Critical = 4
    }
}
