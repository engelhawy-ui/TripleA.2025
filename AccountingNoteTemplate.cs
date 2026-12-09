// AccountingNoteTemplate.cs
using System;
using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew
{
    public class AccountingNoteTemplate
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(255)]
        public string TemplateName { get; set; } = string.Empty; // اسم القالب (مثال: نوتة حسابات إنشائية)

        [Required]
        public string TemplateContent { get; set; } = string.Empty; // محتوى القالب الفعلي، مع عناصر نائبة

        public DateTime LastModifiedDate { get; set; } = DateTime.Now; // تاريخ آخر تعديل للقالب
    }
}
