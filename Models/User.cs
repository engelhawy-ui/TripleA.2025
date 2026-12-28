using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    public class User
    {
        [Key]
        public int Id { get; set; }

        [Required(ErrorMessage = "اسم المستخدم مطلوب")]
        [StringLength(50, MinimumLength = 3, ErrorMessage = "اسم المستخدم يجب أن يكون بين 3 و 50 حرف")]
        public string Username { get; set; } = string.Empty;

        [Required(ErrorMessage = "كلمة المرور مطلوبة")]
        [MaxLength(256, ErrorMessage = "كلمة المرور يجب أن لا تتجاوز 256 حرف")]
        public string PasswordHash { get; set; } = string.Empty;

        [Required(ErrorMessage = "الدور مطلوب")]
        public UserRole Role { get; set; } = UserRole.Viewer;

        // حساب معطَّل لا يستطيع تسجيل الدخول حتى يعيد المدير تعيين كلمة مروره
        // من صفحة إدارة المستخدمين (وهو ما يعيد تفعيله). القيمة الافتراضية
        // للحسابات القائمة والجديدة: مفعَّل.
        public bool IsActive { get; set; } = true;

        // عند تفعيله يُجبر المستخدم على تغيير كلمة المرور فور نجاح الدخول
        // وقبل فتح أي صفحة (انظر DefaultAccountGuard وLoginPage).
        public bool MustChangePassword { get; set; } = false;

        [NotMapped]
        public string StatusText =>
            !IsActive ? "معطَّل" :
            MustChangePassword ? "يجب تغيير كلمة المرور" : "نشط";

        // 💡 التعديل هنا: إضافة خاصية EmployeeId
        // هذه الخاصية ستربط المستخدم بالموظف المقابل له
        public int? EmployeeId { get; set; } // يمكن أن يكون قابلاً للقيم الفارغة إذا لم يكن كل مستخدم موظفًا
        [ForeignKey("EmployeeId")]
        public virtual Employee? Employee { get; set; } // خاصية التنقل لربطها بجدول الموظفين

        /// <summary>
        /// خطة 4 مهمة 60: اتحاد الملاك المرتبط بعضو المجلس
        /// (دور BoardMember وحده). إلزامي لهذا الدور وممنوع
        /// لغيره — تفرضه شاشة إدارة المستخدمين وحراس
        /// الخدمة (OwnersBoardAccess)؛ عضو مجلس بلا ربط
        /// لا يرى أي اتحاد (فشل مغلق).
        /// </summary>
        public int? OwnersAssociationId { get; set; }
        [ForeignKey("OwnersAssociationId")]
        public virtual SimpleAccountingAppNew.Models.OwnersUnion
            .OwnersAssociation? OwnersAssociation { get; set; }

        [NotMapped]
        public string Password { get; set; } = string.Empty;
    }

    // ❌ تم حذف تعريف enum UserRole من هنا
    // لأنه يجب أن يكون معرفًا مرة واحدة فقط في ملف UserRole.cs
}
