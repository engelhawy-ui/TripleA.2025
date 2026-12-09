using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimpleAccountingAppNew.Views
{
    public partial class DirectDepositWindow : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _dbContext;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        // خصائص لربط حقول الإدخال في الواجهة الأمامية
        private decimal _depositAmount;
        private DateTime _depositDate;
        private string? _selectedDepositSource;
        private string? _selectedTreasuryAccount;
        private string? _depositDescription;

        public decimal DepositAmount
        {
            get => _depositAmount;
            set
            {
                if (_depositAmount != value)
                {
                    _depositAmount = value;
                    OnPropertyChanged();
                }
            }
        }

        public DateTime DepositDate
        {
            get => _depositDate;
            set
            {
                if (_depositDate != value)
                {
                    _depositDate = value;
                    OnPropertyChanged();
                }
            }
        }

        public string? SelectedDepositSource
        {
            get => _selectedDepositSource;
            set
            {
                if (_selectedDepositSource != value)
                {
                    _selectedDepositSource = value;
                    OnPropertyChanged();
                }
            }
        }

        public string? SelectedTreasuryAccount
        {
            get => _selectedTreasuryAccount;
            set
            {
                if (_selectedTreasuryAccount != value)
                {
                    _selectedTreasuryAccount = value;
                    OnPropertyChanged();
                }
            }
        }

        public string? DepositDescription
        {
            get => _depositDescription;
            set
            {
                if (_depositDescription != value)
                {
                    _depositDescription = value;
                    OnPropertyChanged();
                }
            }
        }

        // قوائم لملء الـ ComboBoxes
        public ObservableCollection<string> DepositSources { get; set; } = new();
        public ObservableCollection<string> TreasuryAccounts { get; set; } = new();

        public DirectDepositWindow()
        {
            InitializeComponent();
            _dbContext = new AppDbContext();
            this.DataContext = this;

            DepositDate = DateTime.Today; // تعيين التاريخ الافتراضي لليوم

            LoadDepositSources();
            LoadTreasuryAccounts();
        }

        private void LoadDepositSources()
        {
            DepositSources.Clear();
            DepositSources.Add("رأس مال المالك");
            DepositSources.Add("قرض بنكي");
            DepositSources.Add("إيرادات متنوعة");
            DepositSources.Add("تحويل من حساب خارجي");
            DepositSources.Add("أخرى");
            SelectedDepositSource = DepositSources.FirstOrDefault(); // تحديد قيمة افتراضية
        }

        private void LoadTreasuryAccounts()
        {
            TreasuryAccounts.Clear();
            TreasuryAccounts.Add("كاش");
            TreasuryAccounts.Add("حساب بنكي");
            TreasuryAccounts.Add("محفظة");
            // لا نضيف "عهدة" هنا بشكل مباشر لأن الإيداع المباشر للعهدة أقل شيوعًا
            // ويمكن التعامل معه كتحويل من حساب خزينة آخر.
            SelectedTreasuryAccount = TreasuryAccounts.FirstOrDefault(); // تحديد قيمة افتراضية
        }

        private async void SaveDepositButton_Click(object sender, RoutedEventArgs e)
        {
            // التحقق من صحة المدخلات
            if (DepositAmount <= 0)
            {
                MessageBox.Show("الرجاء إدخال مبلغ صحيح أكبر من الصفر.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedDepositSource))
            {
                MessageBox.Show("الرجاء تحديد مصدر الإيداع.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedTreasuryAccount))
            {
                MessageBox.Show("الرجاء تحديد حساب الوجهة (حساب الخزينة).", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // إنشاء معاملة إيداع
            var newTransaction = new TreasuryTransaction
            {
                Amount = DepositAmount,
                Date = DepositDate,
                Type = TransactionType.Deposit,
                FromAccount = SelectedDepositSource,
                ToAccount = SelectedTreasuryAccount,
                Description = DepositDescription,
                EmployeeId = CurrentUser.LoggedInUser?.EmployeeId ?? 1,
                CreatedByUserId = CurrentUser.LoggedInUser?.Id,        // ✅ جديد
                CreatedByUsername = CurrentUser.LoggedInUser?.Username  // ✅ جديد
            };

            _dbContext.TreasuryTransactions.Add(newTransaction);

            try
            {
                await _dbContext.SaveChangesAsync();
                // إرسال إشعار بتحديث المعاملات لتحديث صفحة الخزينة الرئيسية
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();

                MessageBox.Show("تم حفظ الإيداع بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                this.Close(); // إغلاق النافذة بعد الحفظ الناجح
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ الإيداع: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close(); // إغلاق النافذة دون حفظ
        }

        private void BackToTreasuryButton_Click(object sender, RoutedEventArgs e)
        {
            // بما أن DirectDepositWindow هي نافذة منبثقة (Window)،
            // فإن TreasuryPage التي فتحتها ستظل موجودة خلفها.
            // ببساطة إغلاق هذه النافذة سيعود بالمستخدم إلى TreasuryPage.
            this.Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد إغلاق التطبيق؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }

        // دالة للتحقق من أن الإدخال في مربع النص للمبلغ هو رقم فقط
        private void AmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(c => char.IsDigit(c) || (c == '.' && !((TextBox)sender).Text.Contains('.')));
        }
    }
}
