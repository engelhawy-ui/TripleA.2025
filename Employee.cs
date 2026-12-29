// Employee.cs
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    // حالة الموظف — الموظف لا يُحذف أبدًا إذا كان له تاريخ، تتغير حالته فقط
    public enum EmployeeStatus
    {
        Active = 0,     // نشط
        OnLeave = 1,    // إجازة
        Resigned = 2,   // مستقيل
        Terminated = 3, // منتهي خدمته
        Retired = 4     // متقاعد
    }

    public class Employee
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        public string Name { get; set; } = string.Empty;

        public string? JobTitle { get; set; }

        // تم تعديل اسم الخاصية من Salary إلى BaseSalary.
        // نقطة Claude 9 (2026-12-28): بلا نوع عمود صريح —
        // SQLite ‏TEXT بكامل الدقة (لا REAL)، وPostgreSQL
        // ‏numeric(18,4) بالاتفاقية القائمة. لا تقريب صامت
        // لمنزلتين: ما زاد عنهما يُحفظ كما هو.
        public decimal BaseSalary { get; set; }

        // خاصية جديدة للراتب الصافي (نفس سياسة الدقة أعلاه)
        public decimal NetSalary { get; set; }

        // تم تعديل اسم الخاصية من DateOfJoining إلى HireDate
        public DateTime HireDate { get; set; }

        // تاريخ انتهاء عقد الموظف
        public DateTime? ContractEndDate { get; set; }

        // دورة حياة الموظف: الحالة + تاريخ انتهاء الخدمة وسببه (تبقى محفوظة حتى بعد إعادة التفعيل)
        public EmployeeStatus Status { get; set; } = EmployeeStatus.Active;
        public DateTime? EndDate { get; set; }
        public string? EndReason { get; set; }

        // موظف حالي (يظهر في القوائم والاختيارات الجديدة): نشط أو في إجازة
        [NotMapped]
        public bool IsCurrentEmployee => Status == EmployeeStatus.Active || Status == EmployeeStatus.OnLeave;

        [NotMapped]
        public string StatusDisplay => Status switch
        {
            EmployeeStatus.Active => "نشط",
            EmployeeStatus.OnLeave => "إجازة",
            EmployeeStatus.Resigned => "مستقيل",
            EmployeeStatus.Terminated => "منتهي خدمته",
            EmployeeStatus.Retired => "متقاعد",
            _ => "نشط"
        };

        public string? PhoneNumber { get; set; }

        // تم تعديل اسم الخاصية من NationalId إلى IdCardNumber
        public string? IdCardNumber { get; set; }

        // خصائص جديدة
        public string? Email { get; set; }
        public string? InsuranceNumber { get; set; }
        public string? BankAccountNumber { get; set; }
        public string? Address { get; set; }
        public string? Notes { get; set; }
        public string? OrganizationalStructure { get; set; }
        public string? Permissions { get; set; }

        // خاصية جديدة لمسار صورة الموظف
        [MaxLength(500)]
        public string? PhotoPath { get; set; }

        // العلاقة مع ملفات الموظف
        public virtual ICollection<EmployeeFile> Files { get; set; } = new List<EmployeeFile>();

        // حقول المزامنة (فنية فقط - لا تؤثر على التواريخ التجارية)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        // خطة 4 مهمة 46 مرحلة ثانية: توكن تزامن متفائل
        // (RowVersionBump مركزيًا؛ شرطه في WHERE يرفض
        // حفظًا متزامنًا فوق حفظ سابق بدل مسحه صامتًا).
        // الصفوف القائمة تبدأ 0 من الترحيل الإضافي.
        public long RowVersion { get; set; }
    }
}