using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using System.Windows.Input;
using Microsoft.Win32;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Windows.Data;
using System.Data;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Views.Ui;
using SimpleAccountingAppNew.ViewModels;

namespace SimpleAccountingAppNew
{
    public partial class PurchaseInvoicesContent : UserControl, INotifyPropertyChanged,
        IUnsavedChangesSource, IKeyboardShortcutHost
    {
        // حارس التغييرات غير المحفوظة (بند 8): مسلَّح في وضع الإضافة/
        // التعديل فقط، ويُصفَّر بعد الحفظ/الإلغاء (ResetForm)
        private readonly DirtyTracker _dirty = new();
        public bool HasUnsavedChanges => _dirty.IsDirty;
        public string UnsavedChangesTitle => "فاتورة الشراء";
        public System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync() =>
            SaveInvoiceAsync();
        public void DiscardUnsavedChanges() =>
            // مسار الإلغاء القائم: يسترجع كيانات السياق الثابت حتى لا
            // تُحفظ التعديلات المتجاهلة لاحقًا بالصدفة
            CancelEdit_Click(this, new RoutedEventArgs());

        // اختصارات لوحة المفاتيح (بند 10): مسارات الأزرار نفسها
        public bool FocusFirstFieldOnOpen => false; // صفحة لا حوار
        // لا بحث بالاختصار ولا حفظ بـEnter: السلوك الأصلي للصفحة
        // (افتراض الواجهة) صار صريحًا ليقرأه المضيف
        public bool TryFocusSearchShortcut() => false;
        public bool EnterSavesForm => false;
        public bool TrySaveShortcut()
        {
            if (!IsSavable) return false;
            SaveInvoice_Click(this, new RoutedEventArgs());
            return true;
        }
        public bool TryNewShortcut()
        {
            if (IsEditable || !AddNewInvoiceButton.IsEnabled) return false;
            AddNewInvoice_Click(this, new RoutedEventArgs());
            return true;
        }
        public bool TryPrintShortcut()
        {
            if (!PrintInvoiceButton.IsEnabled) return false;
            PrintInvoice_Click(this, new RoutedEventArgs());
            return true;
        }
        public bool TryCancelShortcut()
        {
            if (!IsEditable) return false;
            if (_dirty.IsDirty)
                _ = UnsavedChangesGuard.ConfirmLeaveAsync(Window.GetWindow(this));
            else
                CancelEdit_Click(this, new RoutedEventArgs());
            return true;
        }

        private static readonly AppDbContext _context =
            AppDbContextFactory.Default.CreateDbContext();
        // حالة الشاشة (فواتير/قوائم/خيارات/بحث/أعلام تحكم) في
        // نموذج العرض؛ هنا الاستعلامات والحفظ والحوارات فقط.
        // خصائص الربط أدناه تفوّض له وتعيد إشعاره حتى يبقى
        // DataContext المضيف وXAML كما هما بلا تغيير
        private readonly PurchaseInvoicesViewModel _viewModel = new();
        private PurchaseInvoice _selectedPurchaseInvoice = new();
        private bool _isAddingNewInvoice = false;
        // حارس انشغال الحفظ: يُضبط عند دخول الحفظ ويُصفَّر في
        // finally، فلا تُحفظ الفاتورة مرتين بضغط/اختصار متكرر
        private bool _isSaving;
        private bool _isEditMode = false;
        // ملاحظات الربط الخلفي التلقائي أثناء التحرير؛ تُعرض في رسالة
        // نجاح الحفظ حتى لا يحدث أي ربط/فكّ صامتًا.
        private readonly List<string> _pendingLinkNotes = new();

        // دفتر الأسعار واقتراحاته (بند 21) + تحميل بنود الفاتورة
        // المحددة كسولًا بدل تحميل بنود ومرفقات كل الفواتير (بند 20)
        private PriceBookService? _priceBook;
        private PriceBookService PriceBook => _priceBook ??= new PriceBookService();
        private readonly HashSet<int> _loadedItemInvoiceIds = new();
        private PurchaseInvoiceItem? _suggestedItem;
        private PriceBookService.PriceBookItem? _suggestedBookItem;
        private string? _dismissedSuggestionKey;
        private List<PriceBookUpdateSuggestion> _pendingBookUpdates = new();

        public bool IsEditable
        {
            get => _viewModel.IsEditable;
            set => _viewModel.IsEditable = value;
        }

        public bool IsSavable
        {
            get => _viewModel.IsSavable;
            set => _viewModel.IsSavable = value;
        }

        public bool IsCancellable
        {
            get => _viewModel.IsCancellable;
            set => _viewModel.IsCancellable = value;
        }

        public bool IsEditEnabled
        {
            get => _viewModel.IsEditEnabled;
            set => _viewModel.IsEditEnabled = value;
        }

        public bool IsDeleteEnabled
        {
            get => _viewModel.IsDeleteEnabled;
            set => _viewModel.IsDeleteEnabled = value;
        }

        public ObservableCollection<PurchaseInvoice> PurchaseInvoices
        {
            get => _viewModel.PurchaseInvoices;
            set => _viewModel.PurchaseInvoices = value;
        }

        public PurchaseInvoice SelectedPurchaseInvoice
        {
            get => _selectedPurchaseInvoice;
            set
            {
                if (_selectedPurchaseInvoice != value)
                {
                    UnsubscribeFromItems(_selectedPurchaseInvoice);
                    _selectedPurchaseInvoice = value;
                    // بنود الفاتورة المحددة فقط عند الحاجة (بند 20)
                    if (!_isAddingNewInvoice && !_isEditMode)
                        LoadSelectedInvoiceItems(_selectedPurchaseInvoice);
                    OnPropertyChanged();
                    SubscribeToItems(_selectedPurchaseInvoice);
                    RefreshFeeItemOptions();

                    if (!_isAddingNewInvoice && !_isEditMode)
                        UpdateControlStates(false);
                }
            }
        }

        public ObservableCollection<SupplierOrContractor> SuppliersList
        {
            get => _viewModel.SuppliersList;
            set => _viewModel.SuppliersList = value;
        }

        public ObservableCollection<Client> ClientsList
        {
            get => _viewModel.ClientsList;
            set => _viewModel.ClientsList = value;
        }

        public ObservableCollection<PurchaseInvoicePayerOption> PayerOptions
        {
            get => _viewModel.PayerOptions;
            set => _viewModel.PayerOptions = value;
        }

        public ObservableCollection<FeeItemOption> FeeItemOptions
        {
            get => _viewModel.FeeItemOptions;
            set => _viewModel.FeeItemOptions = value;
        }

        /// <summary>
        /// بنود أتعاب عقود نسبة العميل الحالي (النشطة + بند الفاتورة
        /// الحالي إن عُطّل). دفع العميل مباشرة بلا بند مختار يُقترح
        /// له بند الفرش افتراضيًا؛ فاتورة المكتب لا تُسند تلقائيًا
        /// حتى لا تستحق أتعابًا لم يطلبها أحد.
        /// </summary>
        private void RefreshFeeItemOptions()
        {
            var options = new ObservableCollection<FeeItemOption>
            {
                new(null, "بدون بند أتعاب", null)
            };
            var invoice = SelectedPurchaseInvoice;
            if (invoice?.ClientId.HasValue == true)
            {
                foreach (var contract in ClientPercentageContracts(invoice.ClientId.Value))
                {
                    var items = _context.SupervisionFeeItems.AsNoTracking()
                        .Where(i => i.SupervisionContractId == contract.ID
                                    && (i.IsActive || i.Id == invoice.FeeItemId))
                        .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                        .ToList();
                    foreach (var item in items)
                    {
                        options.Add(new FeeItemOption(item.Id,
                            $"{item.Name} — {item.Percentage:0.####}% ({ContractDisplay(contract)})",
                            contract.ID));
                    }
                }
            }
            FeeItemOptions = options;

            if (invoice != null && !invoice.FeeItemId.HasValue
                && invoice.Payer != PurchaseInvoicePayer.Office
                && invoice.SupervisionContractId.HasValue)
            {
                var furnish = _context.SupervisionFeeItems.AsNoTracking()
                    .Where(i => i.SupervisionContractId == invoice.SupervisionContractId.Value
                                && i.IsActive)
                    .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                    .ToList()
                    .FirstOrDefault(i => i.Kind == SupervisionFeeItemKind.Furnishing)
                    ?? _context.SupervisionFeeItems.AsNoTracking()
                        .Where(i => i.SupervisionContractId == invoice.SupervisionContractId.Value
                                    && i.IsActive
                                    && i.Kind == SupervisionFeeItemKind.Legacy)
                        .FirstOrDefault();
                if (furnish != null)
                    invoice.FeeItemId = furnish.Id;
            }
            OnPropertyChanged(nameof(SelectedPurchaseInvoice));
        }

        private void FeeItemComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsEditable || SelectedPurchaseInvoice == null) return;
            var option = e.AddedItems.OfType<FeeItemOption>().FirstOrDefault();
            if (option?.Id.HasValue == true && option.ContractId.HasValue)
                SelectedPurchaseInvoice.SupervisionContractId = option.ContractId.Value;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        /// <summary>
        /// فتح الصفحة عاديًا، أو فتح فاتورة جديدة مباشرة لعميل محدد من
        /// حسابات العملاء. عند clientDirect تبدأ الفاتورة بحالة «العميل
        /// دفع للمورد مباشرة» المسددة، وهي حالة زر خامات العميل المباشرة؛
        /// ويمكن تغييرها إلى «سيدفع مباشرة» قبل الحفظ إن لم تُسدد بعد.
        /// <paramref name="preselectedInvoiceId"/> فاتورة قائمة تُحدَّد
        /// عند الفتح (من البحث الشامل — بند 11).
        /// </summary>
        public PurchaseInvoicesContent(int? preselectedClientId = null, bool clientDirect = false,
            int? preselectedInvoiceId = null)
        {
            // إعادة إشعار نموذج العرض بأسماء خصائص الربط نفسها
            _viewModel.PropertyChanged +=
                (_, e) => OnPropertyChanged(e.PropertyName);
            InitializeComponent();
            DataContext = this;
            LoadData();
            UpdateControlStates(false);

            if (preselectedInvoiceId.HasValue
                && !preselectedClientId.HasValue && !clientDirect)
            {
                var preselected = PurchaseInvoices.FirstOrDefault(
                    i => i.ID == preselectedInvoiceId.Value);
                if (preselected != null)
                {
                    SelectedPurchaseInvoice = preselected;
                    UpdateControlStates(false);
                    Loaded += (_, _) =>
                        PurchaseInvoicesDataGrid.ScrollIntoView(preselected);
                }
            }

            if (preselectedClientId.HasValue || clientDirect)
            {
                _isAddingNewInvoice = true;
                _isEditMode = false;
                SelectedPurchaseInvoice = new PurchaseInvoice
                {
                    InvoiceNumber = GenerateInvoiceNumber(),
                    Items = new ObservableCollection<PurchaseInvoiceItem>(),
                    InvoiceDate = DateTime.Today,
                    ClientId = preselectedClientId,
                    Payer = clientDirect
                        ? PurchaseInvoicePayer.ClientDirectPaid
                        : PurchaseInvoicePayer.Office,
                    IsApproved = true,
                    IsPaid = clientDirect
                };
                UpdateControlStates(true);
                // ربط خلفي فوري إن كان للعميل عقد نسبة/مشروع وحيد؛
                // التعدد يُسأل عنه بحوار عند الحفظ لا عند فتح النافذة.
                if (clientDirect && preselectedClientId.HasValue)
                    EnsureClientDirectLinks(allowDialog: false, _pendingLinkNotes);
            }

            // التسجيل بعد التحميل؛ التسليح فقط إن بدأنا في وضع إضافة
            // غير مستضاف التتبع/الحارس على النافذة الحاملة؛
            // مستضافًا التتبع محصور في المحتوى نفسه حتى
            // لا تعلّمه كتابة في صفحة Shell أخرى، ويُفك عند
            // الإزالة النهائية، والحارس يقرأ المحتوى مباشرة
            AccountsShellHosting.OnHostWindowLoaded(this, () => IsHostedInShell,
                host => { DirtyTracking.Attach(host, _dirty); UnsavedChangesGuard.Register(host, this); },
                host => DetachDirtyTracking =
                    AccountsShellHosting.AttachDirtyTracking(this, _dirty));
            ApplyPermissionGates();
            if (_isAddingNewInvoice)
                _dirty.Arm();
        }
    }
}
