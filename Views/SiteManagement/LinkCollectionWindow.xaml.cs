using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// ربط دفعة عميل قائمة (Transaction واردة) بعقد إشراف (v1.3.00) [W3]:
    /// تخصيص الدفعة أتعابًا أو استردادًا لمبالغ دفعها المكتب نيابةً عن العميل،
    /// عبر SupervisionFeeService.RecordCollectionAsync — دون إنشاء أي معاملة جديدة.
    /// </summary>
    public partial class LinkCollectionWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SupervisionFeeService _feeService;
        private readonly int _contractId;

        public LinkCollectionWindow(int contractId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _feeService = new SupervisionFeeService(_context);
            _contractId = contractId;

            Loaded += LinkCollectionWindow_Loaded;
        }

        private async void LinkCollectionWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadDataAsync();
        }

        private async Task LoadDataAsync()
        {
            try
            {
                _context.ChangeTracker.Clear();

                var contract = await _context.ProfessionalSupervisionContracts
                    .Include(c => c.Client)
                    .FirstOrDefaultAsync(c => c.ID == _contractId);
                if (contract == null)
                {
                    MessageBox.Show("تعذر العثور على عقد الإشراف المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    Close();
                    return;
                }

                ContractInfoText.Text = $"ربط دفعة أتعاب — عقد إشراف {contract.ContractNumber}  |  العميل: {contract.Client?.OwnerName}";

                var feeItems = (await _feeService.GetFeeItemsAsync(_contractId, activeOnly: true)).ToList();
                feeItems.Insert(0, new SupervisionFeeItem { Id = 0, Name = "بدون تحديد بند" });
                FeeItemComboBox.ItemsSource = feeItems;
                FeeItemComboBox.SelectedValue = 0;

                try
                {
                    var summary = await _feeService.GetContractFeeSummaryAsync(_contractId);
                    SummaryText.Text =
                        $"المستحق حتى الآن: {summary.AccruedFees:N2}  |  المحصّل أتعابًا: {summary.CollectedFees:N2}  |  متبقي الأتعاب: {summary.RemainingFees:N2}" +
                        $"  |  مدفوع نيابةً: {summary.RecoverablePaid:N2}  |  مسترد: {summary.RecoverableCollected:N2}  |  متبقٍ للاسترداد: {summary.RecoverableRemaining:N2}";
                }
                catch
                {
                    SummaryText.Text = string.Empty;
                }

                var transactions = await _context.Transactions
                    .Where(t => t.ClientId == contract.ClientId && t.Type == TransactionType.Income)
                    .OrderByDescending(t => t.Date)
                    .ThenByDescending(t => t.ID)
                    .ToListAsync();

                var transactionIds = transactions.Select(t => t.ID).ToList();
                var allocations = transactionIds.Count == 0
                    ? new System.Collections.Generic.List<SupervisionFeeCollection>()
                    : await _context.SupervisionFeeCollections
                        .Where(c => transactionIds.Contains(c.TransactionId))
                        .ToListAsync();
                var allocatedByTransaction = allocations
                    .GroupBy(c => c.TransactionId)
                    .ToDictionary(g => g.Key, g => g.Sum(c => c.Amount));

                TransactionsDataGrid.ItemsSource = transactions.Select(t => new CollectionTransactionRow
                {
                    TransactionId = t.ID,
                    Date = t.Date,
                    Item = t.Item,
                    Amount = t.Amount,
                    AlreadyAllocated = allocatedByTransaction.TryGetValue(t.ID, out var allocated) ? allocated : 0m
                }).ToList();

                if (transactions.Count == 0)
                {
                    MessageBox.Show("لا توجد دفعات واردة مسجلة لهذا العميل حتى الآن.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل الدفعات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void TransactionsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TransactionsDataGrid.SelectedItem is CollectionTransactionRow selected)
            {
                // المبلغ الافتراضي: الجزء غير المخصص من الدفعة
                decimal remainder = selected.Unallocated;
                AmountTextBox.Text = (remainder > 0 ? remainder : 0m).ToString(System.Globalization.CultureInfo.CurrentCulture);
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (TransactionsDataGrid.SelectedItem is not CollectionTransactionRow selected)
            {
                MessageBox.Show("الرجاء اختيار دفعة من القائمة", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!decimal.TryParse(AmountTextBox.Text, out var amount) || amount <= 0)
            {
                MessageBox.Show("أدخل مبلغ تخصيص صحيحًا أكبر من صفر", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var allocatedTo = AllocationComboBox.SelectedIndex == 1
                ? SupervisionCollectionAllocation.PassThroughRecoverable
                : SupervisionCollectionAllocation.Fees;

            try
            {
                int? feeItemId = allocatedTo == SupervisionCollectionAllocation.Fees
                                 && FeeItemComboBox.SelectedValue is int selectedItemId
                                 && selectedItemId > 0
                    ? selectedItemId : null;
                await _feeService.RecordCollectionAsync(_contractId, selected.TransactionId, allocatedTo, amount, feeItemId);
                MessageBox.Show("تم ربط الدفعة بالعقد بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadDataAsync();
            }
            catch (Exception ex)
            {
                // رسائل الخدمة عربية وتوضح سبب الرفض (عميل مختلف/تجاوز مبلغ الدفعة...)
                MessageBox.Show(ex.Message, "تعذر حفظ الربط", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }

    /// <summary>صف عرض دفعة عميل قابلة للربط بعقد إشراف.</summary>
    public class CollectionTransactionRow
    {
        public int TransactionId { get; set; }
        public DateTime Date { get; set; }
        public string Item { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public decimal AlreadyAllocated { get; set; }
        public decimal Unallocated => Amount - AlreadyAllocated;
    }
}
