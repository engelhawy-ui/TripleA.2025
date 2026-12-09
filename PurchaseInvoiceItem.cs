using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Models; // مساحة الاسم

namespace SimpleAccountingAppNew.Models
{
    public class PurchaseInvoiceItem : INotifyPropertyChanged
    {
        private decimal? _quantity;
        private decimal? _unitPrice;
        private decimal _lineTotal;
        private string _generalItem; // هذه هي الخاصية المفقودة

        [Key]
        public int ID { get; set; }

        [Required]
        public int PurchaseInvoiceId { get; set; }

        [ForeignKey("PurchaseInvoiceId")]
        public PurchaseInvoice? PurchaseInvoice { get; set; }

        // تم إضافة خاصية "البند العام"
        [MaxLength(255)]
        public string GeneralItem
        {
            get => _generalItem;
            set
            {
                if (_generalItem != value)
                {
                    _generalItem = value;
                    OnPropertyChanged();
                }
            }
        }

        [Required]
        [MaxLength(255)]
        public string ItemDescription { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? Unit { get; set; }

        // Changed to nullable decimal for empty default
        [Column(TypeName = "decimal(18, 3)")]
        public decimal? Quantity
        {
            get => _quantity;
            set
            {
                if (_quantity != value)
                {
                    _quantity = value;
                    OnPropertyChanged();
                    CalculateLineTotal();
                }
            }
        }

        // Changed to nullable decimal for empty default
        [Column(TypeName = "decimal(18, 3)")]
        public decimal? UnitPrice
        {
            get => _unitPrice;
            set
            {
                if (_unitPrice != value)
                {
                    _unitPrice = value;
                    OnPropertyChanged();
                    CalculateLineTotal();
                }
            }
        }

        [Required]
        [Column(TypeName = "decimal(18, 3)")]
        public decimal LineTotal
        {
            get => _lineTotal;
            private set
            {
                if (_lineTotal != value)
                {
                    _lineTotal = value;
                    OnPropertyChanged();
                }
            }
        }

        public string? Notes { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public DateTime LastModifiedDate { get; set; } = DateTime.Now;

        public PurchaseInvoiceItem()
        {
            _quantity = null; // Empty by default
            _unitPrice = null; // Empty by default
            _lineTotal = 0.00m; // Always 0 until both values are entered
            _generalItem = string.Empty;
        }

        private void CalculateLineTotal()
        {
            // Only calculate if both values have values
            if (Quantity.HasValue && UnitPrice.HasValue)
            {
                LineTotal = Quantity.Value * UnitPrice.Value;
            }
            else
            {
                LineTotal = 0.00m;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}