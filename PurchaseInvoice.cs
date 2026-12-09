// PurchaseInvoice.cs
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    public class PurchaseInvoice : INotifyPropertyChanged
    {
        [Key]
        public int ID { get; set; }

        [Required]
        [MaxLength(100)]
        public string InvoiceNumber { get; set; } = string.Empty;

        [Required]
        public DateTime InvoiceDate { get; set; } = DateTime.Today;

        [Required]
        public int SupplierOrContractorId { get; set; }

        [ForeignKey("SupplierOrContractorId")]
        public SupplierOrContractor? SupplierOrContractor { get; set; }

        public int? ClientId { get; set; }

        [ForeignKey("ClientId")]
        public Client? Client { get; set; }

        [Required]
        [Column(TypeName = "decimal(18, 2)")]
        public decimal TotalAmount { get; set; }

        public bool IsPaid { get; set; } = false;

        // خاصية محسوبة للمبلغ المتبقي (لا يتم تخزينها في قاعدة البيانات)
        [NotMapped]
        public decimal RemainingAmount { get; set; }

        // خاصية محسوبة لتحديد ما إذا كانت الفاتورة متأخرة (أكثر من 30 يوم)
        [NotMapped]
        public bool IsDelayed { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public DateTime LastModifiedDate { get; set; } = DateTime.Now;

        // ** خصائص المرفقات المحدثة **
        public string? AttachmentFilename { get; set; }
        public byte[]? AttachmentData { get; set; } // لتخزين بيانات الملف كبايت
        public string? AttachmentType { get; set; } // لتخزين نوع الملف (مثل "Image" أو "PDF")

        // خاصية التنقل لبنود الفاتورة
        public ICollection<PurchaseInvoiceItem> Items { get; set; } = new List<PurchaseInvoiceItem>();

        // ... (منطق INotifyPropertyChanged)
        public event PropertyChangedEventHandler? PropertyChanged;
        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        // حقول المزامنة (فنية فقط - لا تؤثر على التواريخ التجارية)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}