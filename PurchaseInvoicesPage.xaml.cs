using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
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

namespace SimpleAccountingAppNew
{
    public partial class PurchaseInvoicesPage : Window, INotifyPropertyChanged,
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
                _ = UnsavedChangesGuard.ConfirmLeaveAsync(this);
            else
                CancelEdit_Click(this, new RoutedEventArgs());
            return true;
        }

        private static readonly AppDbContext _context = new();
        private ObservableCollection<PurchaseInvoice> _purchaseInvoices = new();
        // كل الفواتير المحملة؛ PurchaseInvoices المعروضة هي المفلترة بخانة البحث (بند 11)
        private readonly List<PurchaseInvoice> _allPurchaseInvoices = new();
        private PurchaseInvoice _selectedPurchaseInvoice = new();
        private ObservableCollection<SupplierOrContractor> _suppliersList = new();
        private ObservableCollection<Client> _clientsList = new();
        private ObservableCollection<PurchaseInvoicePayerOption> _payerOptions = new()
        {
            new(PurchaseInvoicePayer.Office,
                "المكتب يدفع للمورد (تكلفة ومديونية/خزينة المكتب)"),
            new(PurchaseInvoicePayer.ClientDirectPaid,
                "العميل دفع للمورد مباشرة (مسددة — لا خزينة ولا مديونية مكتب)"),
            new(PurchaseInvoicePayer.ClientDirectPayable,
                "العميل سيدفع للمورد مباشرة (غير مسددة — ليست مديونية على المكتب)")
        };
        private bool _isAddingNewInvoice = false;
        // حارس انشغال الحفظ: يُضبط عند دخول الحفظ ويُصفَّر في
        // finally، فلا تُحفظ الفاتورة مرتين بضغط/اختصار متكرر
        private bool _isSaving;
        // حارس انشغال قراءة صورة فاتورة (OCR محلي) ضد الضغط المتكرر
        private bool _ocrBusy;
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

        private bool _isEditable;
        public bool IsEditable
        {
            get => _isEditable;
            set { _isEditable = value; OnPropertyChanged(); }
        }

        private bool _isSavable;
        public bool IsSavable
        {
            get => _isSavable;
            set { _isSavable = value; OnPropertyChanged(); }
        }

        private bool _isCancellable;
        public bool IsCancellable
        {
            get => _isCancellable;
            set { _isCancellable = value; OnPropertyChanged(); }
        }

        private bool _isEditEnabled;
        public bool IsEditEnabled
        {
            get => _isEditEnabled;
            set { _isEditEnabled = value; OnPropertyChanged(); }
        }

        private bool _isDeleteEnabled;
        public bool IsDeleteEnabled
        {
            get => _isDeleteEnabled;
            set { _isDeleteEnabled = value; OnPropertyChanged(); }
        }

        public ObservableCollection<PurchaseInvoice> PurchaseInvoices
        {
            get => _purchaseInvoices;
            set { _purchaseInvoices = value; OnPropertyChanged(); }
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
            get => _suppliersList;
            set { _suppliersList = value; OnPropertyChanged(); }
        }

        public ObservableCollection<Client> ClientsList
        {
            get => _clientsList;
            set { _clientsList = value; OnPropertyChanged(); }
        }

        public ObservableCollection<PurchaseInvoicePayerOption> PayerOptions
        {
            get => _payerOptions;
            set { _payerOptions = value; OnPropertyChanged(); }
        }

        private ObservableCollection<FeeItemOption> _feeItemOptions = new();
        public ObservableCollection<FeeItemOption> FeeItemOptions
        {
            get => _feeItemOptions;
            set { _feeItemOptions = value; OnPropertyChanged(); }
        }

        /// <summary>خيار بند أتعاب في قائمة الفاتورة (Id فارغ = بلا بند).</summary>
        public sealed class FeeItemOption
        {
            public FeeItemOption(int? id, string display, int? contractId)
            {
                Id = id;
                Display = display;
                ContractId = contractId;
            }
            public int? Id { get; }
            public string Display { get; }
            public int? ContractId { get; }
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
        public PurchaseInvoicesPage(int? preselectedClientId = null, bool clientDirect = false,
            int? preselectedInvoiceId = null)
        {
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
            DirtyTracking.Attach(this, _dirty);
            UnsavedChangesGuard.Register(this, this);
            if (_isAddingNewInvoice)
                _dirty.Arm();
        }

        public sealed class PurchaseInvoicePayerOption
        {
            public PurchaseInvoicePayerOption(PurchaseInvoicePayer value, string display)
            {
                Value = value;
                Display = display;
            }

            public PurchaseInvoicePayer Value { get; }
            public string Display { get; }
        }

        /// <summary>خيار في حوار اختيار عقد النسبة/مشروع الموقع عند تعددهما.</summary>
        private sealed class LinkChoiceOption
        {
            public LinkChoiceOption(int? id, string display)
            {
                Id = id;
                Display = display;
            }

            public int? Id { get; }
            public string Display { get; }
        }

        // ───────────────────────────────────────────────
        //      تعديل: حل مشكلة الكتابة والكسور والنقرة الواحدة
        // ───────────────────────────────────────────────

        // هذا الحدث يضمن أن الخلية تدخل وضع التعديل من أول نقرة (GotFocus)
        private void DataGrid_GotFocus(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is DataGridCell cell && !cell.IsReadOnly)
            {
                if (sender is DataGrid dg)
                {
                    dg.BeginEdit();
                }
            }
        }

        private void NumericPreview(object sender, TextCompositionEventArgs e)
        {
            TextBox? tb = sender as TextBox;
            if (tb == null) return;

            // السماح بكل شيء لو بدأ بـ = للعمليات الحسابية
            if (tb.Text.StartsWith("="))
            {
                e.Handled = false;
                return;
            }

            // السماح بالعمليات الحسابية الأساسية (+, -, *, /)
            if (tb.Text.Length > 0 && "+-*/".Contains(e.Text))
            {
                e.Handled = false;
                return;
            }

            // السماح بالفاصلة والنقطة للكسور
            if (e.Text == "." || e.Text == "،")
            {
                // منع تكرار الفاصلة أو النقطة
                if (tb.Text.Contains(".") || tb.Text.Contains("،"))
                {
                    e.Handled = true;
                    return;
                }
                e.Handled = false;
                return;
            }

            // السماح بالأرقام فقط
            if (!char.IsDigit(e.Text[0]))
            {
                e.Handled = true;
                return;
            }

            e.Handled = false;
        }

        private void TextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb)
            {
                tb.SelectAll();
            }
        }

        private void GeneralItem_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb && SelectedPurchaseInvoice?.Items != null)
            {
                // البحث عن آخر بند غير فارغ
                var lastItem = SelectedPurchaseInvoice.Items
                    .Where(i => !string.IsNullOrWhiteSpace(i.GeneralItem))
                    .LastOrDefault();

                if (lastItem != null && !string.IsNullOrWhiteSpace(lastItem.GeneralItem))
                {
                    // إذا لم يكن النص فارغاً، لا نستبدله
                    if (string.IsNullOrWhiteSpace(tb.Text))
                    {
                        tb.Text = lastItem.GeneralItem;
                        tb.SelectAll();
                    }
                }
            }
        }

        private void QuantityPrice_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb)
            {
                tb.SelectAll();
            }
        }

        private void NumericWithFormulaPreview(object sender, TextCompositionEventArgs e)
        {
            // السماح بالأرقام والرموز الحسابية فقط (+, -, *, /, ., =, ,،)
            string allowedChars = "0123456789+-*/.=،";
            foreach (char c in e.Text)
            {
                if (!allowedChars.Contains(c))
                {
                    e.Handled = true;
                    return;
                }
            }
        }

        private void QuantityPrice_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not TextBox tb || tb.Text.Length == 0) return;

            string raw = tb.Text.Trim();

            // تحويل الفاصلة العربية لنقطة فوراً لدعم الحسابات
            if (raw.Contains('،'))
            {
                int caretPos = tb.CaretIndex;
                tb.Text = raw.Replace('،', '.');
                tb.CaretIndex = caretPos;
                // لا نحدث المصدر هنا، ننتظر LostFocus
            }
        }

        private void QuantityPrice_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && sender is TextBox tb)
            {
                // تحديث Binding يدوياً
                tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                // حساب الإجمالي
                CalculateTotalAmount();
                // الانتقال للخلية التالية
                var request = new TraversalRequest(FocusNavigationDirection.Next);
                tb.MoveFocus(request);
                e.Handled = true;
            }
        }

        private void QuantityPrice_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb)
            {
                string raw = tb.Text.Trim();

                // حساب المعادلات إذا بدأت بـ =
                if (raw.StartsWith("=") && raw.Length > 1)
                {
                    try
                    {
                        string expr = raw.Substring(1).Replace('،', '.');
                        var dt = new DataTable();
                        var result = dt.Compute(expr, null);

                        if (result != null && decimal.TryParse(result.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal val))
                        {
                            tb.Text = val.ToString("0.###");
                            // تحديث المصدر (Binding) يدوياً للتأكد من وصول القيمة للموديل
                            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                            // حساب الإجمالي فوراً
                            CalculateTotalAmount();
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("خطأ في المعادلة:\n" + ex.Message, "خطأ حسابي");
                    }
                }
                // حساب العمليات الحسابية المباشرة (بدون =)
                else if (raw.Contains("+") || raw.Contains("-") || raw.Contains("*") || raw.Contains("/"))
                {
                    try
                    {
                        var dt = new DataTable();
                        var result = dt.Compute(raw, null);

                        if (result != null && decimal.TryParse(result.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal val))
                        {
                            tb.Text = val.ToString("0.###");
                            // تحديث المصدر (Binding) يدوياً للتأكد من وصول القيمة للموديل
                            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                            // حساب الإجمالي فوراً
                            CalculateTotalAmount();
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("خطأ في الحساب:\n" + ex.Message, "خطأ حسابي");
                    }
                }
                else
                {
                    // تحويل النص العادي لرقم للتحقق من صحة التنسيق
                    if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal val))
                    {
                        tb.Text = val.ToString("0.###");
                        tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                        // حساب الإجمالي فوراً
                        CalculateTotalAmount();
                    }
                }
            }
        }

        // ───────────────────────────────────────────────
        //          باقي دوال الصفحة (كما هي تماماً)
        // ───────────────────────────────────────────────

        private void SubscribeToItems(PurchaseInvoice? invoice)
        {
            if (invoice?.Items is ObservableCollection<PurchaseInvoiceItem> items)
            {
                foreach (var item in items)
                {
                    item.PropertyChanged += PurchaseInvoiceItem_PropertyChanged;
                }
            }
        }

        private void UnsubscribeFromItems(PurchaseInvoice? invoice)
        {
            if (invoice?.Items is ObservableCollection<PurchaseInvoiceItem> items)
            {
                foreach (var item in items)
                {
                    item.PropertyChanged -= PurchaseInvoiceItem_PropertyChanged;
                }
            }
        }

        private void LoadData()
        {
            LoadPurchaseInvoices();
            LoadSuppliers();
            LoadClients();
        }

        private void LoadPurchaseInvoices()
        {
            _allPurchaseInvoices.Clear();
            _loadedItemInvoiceIds.Clear();

            // «مدفوعة» محسوبة عند كل تحميل من دفعات الموردين المرتبطة،
            // فتتحدث تلقائيًا بعد أي تعديل/حذف دفعات في صفحتها ثم عودة
            // أو إعادة تحميل هنا. التجميع في SQL (بند 20) بدل سحب
            // كل الدفعات وتجميعها في الذاكرة.
            var paidByInvoice = _context.SupplierPayments
                .AsNoTracking()
                .Where(sp => sp.PurchaseInvoiceId.HasValue)
                .GroupBy(sp => sp.PurchaseInvoiceId!.Value)
                .Select(g => new { InvoiceId = g.Key, Total = g.Sum(sp => sp.Amount) })
                .ToDictionary(g => g.InvoiceId, g => g.Total);

            // إسقاط قائمة (بند 20): لا AttachmentData ولا بنود ولا
            // كيانات مورد/عميل كاملة لكل فاتورة — البنود تُحمَّل
            // للفاتورة المحددة فقط والمرفق عند عرضه فقط.
            var invoices = _context.PurchaseInvoices
                .AsNoTracking()
                .Select(pi => new PurchaseInvoice
                {
                    ID = pi.ID,
                    InvoiceNumber = pi.InvoiceNumber,
                    InvoiceDate = pi.InvoiceDate,
                    SupplierOrContractorId = pi.SupplierOrContractorId,
                    SupplierOrContractor = pi.SupplierOrContractor == null
                        ? null
                        : new SupplierOrContractor
                        {
                            ID = pi.SupplierOrContractor.ID,
                            Name = pi.SupplierOrContractor.Name,
                            PhoneNumber = pi.SupplierOrContractor.PhoneNumber
                        },
                    ClientId = pi.ClientId,
                    Client = pi.Client == null
                        ? null
                        : new Client
                        {
                            ID = pi.Client.ID,
                            OwnerName = pi.Client.OwnerName,
                            ClientCode = pi.Client.ClientCode,
                            PieceNumber = pi.Client.PieceNumber,
                            PhoneNumber = pi.Client.PhoneNumber
                        },
                    TotalAmount = pi.TotalAmount,
                    IsPaid = pi.IsPaid,
                    Payer = pi.Payer,
                    IsApproved = pi.IsApproved,
                    ApprovedAt = pi.ApprovedAt,
                    SupervisionContractId = pi.SupervisionContractId,
                    FeeItemId = pi.FeeItemId,
                    SiteProjectId = pi.SiteProjectId,
                    AppliedFeePercentage = pi.AppliedFeePercentage,
                    Notes = pi.Notes,
                    CreatedDate = pi.CreatedDate,
                    LastModifiedDate = pi.LastModifiedDate,
                    AttachmentFilename = pi.AttachmentFilename,
                    AttachmentType = pi.AttachmentType,
                    UpdatedAtUtc = pi.UpdatedAtUtc,
                    SyncId = pi.SyncId,
                    Items = new ObservableCollection<PurchaseInvoiceItem>()
                })
                .ToList();

            foreach (var invoice in invoices)
            {
                invoice.IsPaidComputed = PurchaseInvoicePageLogic.ComputeIsPaid(
                    invoice.Payer, invoice.TotalAmount,
                    paidByInvoice.TryGetValue(invoice.ID, out decimal paid) ? paid : 0m);
                _allPurchaseInvoices.Add(invoice);
            }
            ApplyInvoiceSearch();
        }

        /// <summary>
        /// تحميل بنود فاتورة محددة واحدة بإسقاط خفيف عند أول تحديد
        /// لها (بند 20). فاتورة بلا بنود تُعلَّم محمّلة حتى لا يتكرر
        /// الاستعلام عند كل تحديد.
        /// </summary>
        private void LoadSelectedInvoiceItems(PurchaseInvoice? invoice)
        {
            if (invoice == null || invoice.ID <= 0)
                return;
            if (invoice.Items is { Count: > 0 })
            {
                _loadedItemInvoiceIds.Add(invoice.ID);
                return;
            }
            if (!_loadedItemInvoiceIds.Add(invoice.ID))
                return;

            var items = _context.PurchaseInvoiceItems
                .AsNoTracking()
                .Where(item => item.PurchaseInvoiceId == invoice.ID)
                .OrderBy(item => item.ID)
                .Select(item => new PurchaseInvoiceItem
                {
                    ID = item.ID,
                    PurchaseInvoiceId = item.PurchaseInvoiceId,
                    GeneralItem = item.GeneralItem,
                    ItemDescription = item.ItemDescription,
                    Unit = item.Unit,
                    Quantity = item.Quantity,
                    UnitPrice = item.UnitPrice,
                    Notes = item.Notes,
                    CreatedDate = item.CreatedDate,
                    LastModifiedDate = item.LastModifiedDate
                })
                .ToList();
            invoice.Items = new ObservableCollection<PurchaseInvoiceItem>(items);
        }

        // خانة بحث موحدة لقائمة الفواتير (بند 11): فلترة فورية بنفس
        // مطابقة البحث الشامل (تطبيع عربي) وعدّاد «X نتيجة» وزر مسح.
        // البحث عرض فقط — لا يمس البيانات ولا الإجماليات.
        private static IEnumerable<string?> InvoiceSearchFields(PurchaseInvoice invoice) =>
            new[]
            {
                invoice.InvoiceNumber,
                invoice.SupplierOrContractor?.Name,
                invoice.Client?.OwnerName,
                invoice.InvoiceDate.ToString("dd/MM/yyyy"),
                invoice.InvoiceDate.ToString("yyyy-MM-dd"),
                invoice.InvoiceDate.ToString("yyyy/MM/dd"),
                invoice.TotalAmount.ToString("N2"),
                invoice.PayerDisplay,
                invoice.Notes
            };

        private void ApplyInvoiceSearch()
        {
            string? query = InvoiceSearchBox?.Text;
            int? selectedId = SelectedPurchaseInvoice?.ID > 0
                ? SelectedPurchaseInvoice.ID : null;
            var filtered = _allPurchaseInvoices
                .Where(i => GlobalSearchService.MatchesListQuery(
                    InvoiceSearchFields(i), query))
                .ToList();
            PurchaseInvoices.Clear();
            foreach (var invoice in filtered)
                PurchaseInvoices.Add(invoice);
            if (InvoiceSearchCountText != null)
                InvoiceSearchCountText.Text = GlobalSearchService.ResultCountText(
                    filtered.Count, _allPurchaseInvoices.Count);

            var preserved = selectedId.HasValue
                ? filtered.FirstOrDefault(i => i.ID == selectedId.Value) : null;
            if (preserved != null)
            {
                SelectedPurchaseInvoice = preserved;
            }
            else if (selectedId.HasValue && !_isAddingNewInvoice && !_isEditMode)
            {
                // المحددة خرجت من نتائج البحث — لا تبقَ تفاصيلها معروضة
                SelectedPurchaseInvoice = new PurchaseInvoice();
                UpdateControlStates(false);
            }
        }

        private void InvoiceSearchBox_TextChanged(object sender, TextChangedEventArgs e) =>
            ApplyInvoiceSearch();

        private void ClearInvoiceSearchButton_Click(object sender, RoutedEventArgs e)
        {
            InvoiceSearchBox.Clear(); // يطلق TextChanged فيعيد القائمة كاملة
            InvoiceSearchBox.Focus();
        }

        private void LoadSuppliers()
        {
            SuppliersList.Clear();
            // إسقاط بحث/اختيار فقط (بند 20): لا بيانات بنكية/ضريبية
            var suppliers = _context.SuppliersOrContractors
                .AsNoTracking()
                .OrderBy(s => s.Name)
                .Select(s => new SupplierOrContractor
                {
                    ID = s.ID,
                    Name = s.Name,
                    PhoneNumber = s.PhoneNumber
                })
                .ToList();
            foreach (var supplier in suppliers)
                SuppliersList.Add(supplier);
        }

        private void LoadClients()
        {
            ClientsList.Clear();
            // إسقاط بحث/اختيار فقط (بند 20): لا أسرار بوابة ولا بيانات شخصية زائدة
            var clients = _context.Clients
                .AsNoTracking()
                .OrderBy(c => c.OwnerName)
                .Select(c => new Client
                {
                    ID = c.ID,
                    OwnerName = c.OwnerName,
                    ClientCode = c.ClientCode,
                    PieceNumber = c.PieceNumber,
                    PhoneNumber = c.PhoneNumber
                })
                .ToList();
            foreach (var client in clients)
                ClientsList.Add(client);
        }

        // ───────────────────────────────────────────────
        //  الربط الخلفي لعقد النسبة ومشروع الموقع
        //  (لا خانات لهما في الشاشة: الإدخال على قد الضرورة)
        // ───────────────────────────────────────────────

        // مرشحو الربط الجديد فقط: المؤرشف مغلق فلا يُقترح ولا
        // يُختار لفاتورة جديدة، وربط قائم به يبقى محفوظًا بمسار
        // existingContract في EnsureClientDirectLinks
        private List<ProfessionalSupervisionContract> ClientPercentageContracts(int clientId)
            => _context.ProfessionalSupervisionContracts
                .AsNoTracking()
                .Where(c => c.ClientId == clientId && !c.IsArchived)
                .OrderByDescending(c => c.ContractDate)
                .ThenByDescending(c => c.ID)
                .ToList()
                .Where(c => c.EffectiveKind == SupervisionContractKind.Percentage)
                .ToList();

        private List<SiteProject> ClientSiteProjects(int clientId)
            => _context.SiteProjects
                .AsNoTracking()
                .Where(pr => pr.ClientId == clientId)
                .OrderBy(pr => pr.ProjectName)
                .ThenBy(pr => pr.Id)
                .ToList();

        private static string ContractDisplay(ProfessionalSupervisionContract contract)
        {
            string number = string.IsNullOrWhiteSpace(contract.ContractNumber)
                ? $"عقد #{contract.ID}"
                : contract.ContractNumber.Trim();
            string projectName = string.IsNullOrWhiteSpace(contract.ProjectName)
                ? string.Empty
                : $" — {contract.ProjectName.Trim()}";
            return $"{number}{projectName} — {contract.FeesPercentage:0.####}%";
        }

        private static string ProjectDisplay(SiteProject project)
        {
            string code = string.IsNullOrWhiteSpace(project.ProjectCode)
                ? $"مشروع #{project.Id}"
                : project.ProjectCode.Trim();
            return $"{code} — {project.ProjectName}";
        }

        /// <summary>
        /// يربط فاتورة الدفع المباشر في الخلفية بمشروع موقع العميل وعقد
        /// إشرافه بنسبة: الرابط القائم الصحيح (يخص العميل الحالي) يبقى
        /// كما هو ولا يُفكّ صامتًا أبدًا، والوحيد يُربط تلقائيًا،
        /// والمتعدد يُسأل عنه بحوار اختيار صغير عند الحفظ فقط
        /// (allowDialog)، وإن لم يوجد عقد نسبة وفاتورة معتمدة تُعاد
        /// رسالة عربية واضحة. مشروع مرتبط بعقد يفرض عقده على الفاتورة
        /// (توافقًا مع تحقق خدمة التسوية)، وعقد قائم صحيح يحصر مشاريع
        /// الاختيار في المتوافقة معه. تغيير العميل نفسه هو الحالة
        /// الوحيدة التي يُستبدل فيها رابط لا يخص العميل الجديد، ويُذكر
        /// ذلك في notes ليظهر للمستخدم في رسالة الحفظ.
        /// يعيد null عند المتابعة، أو رسالة خطأ عربية، أو
        /// <see cref="LinkChoiceCancelled"/> إن ألغى المستخدم الحوار.
        /// </summary>
        private const string LinkChoiceCancelled = "\0cancelled";

        private string? EnsureClientDirectLinks(bool allowDialog, List<string> notes,
            int? clientIdOverride = null)
        {
            var invoice = SelectedPurchaseInvoice;
            if (invoice == null || invoice.Payer == PurchaseInvoicePayer.Office)
                return null;
            int? clientId = clientIdOverride ?? invoice.ClientId;
            if (!clientId.HasValue)
                return null; // رسالة «عميل مطلوب» عند الحفظ تتولى هذه الحالة

            var contracts = ClientPercentageContracts(clientId.Value);
            var projects = ClientSiteProjects(clientId.Value);

            // صحة الروابط القائمة: تخص العميل الحالي فعلًا؟
            ProfessionalSupervisionContract? existingContract = invoice.SupervisionContractId.HasValue
                ? _context.ProfessionalSupervisionContracts.AsNoTracking()
                    .FirstOrDefault(c => c.ID == invoice.SupervisionContractId.Value)
                : null;
            bool contractKept = existingContract != null &&
                                existingContract.ClientId == clientId.Value;
            SiteProject? existingProject = invoice.SiteProjectId.HasValue
                ? _context.SiteProjects.AsNoTracking()
                    .FirstOrDefault(pr => pr.Id == invoice.SiteProjectId.Value)
                : null;
            bool projectKept = existingProject != null &&
                               existingProject.ClientId == clientId.Value;

            // رابطان قائمان صحيحان لكن متناقضان (المشروع مرتبط بعقد
            // آخر): لا إصلاح صامت؛ رسالة واضحة عند الحفظ فقط.
            if (contractKept && projectKept &&
                existingProject!.SupervisionContractId.HasValue &&
                existingProject.SupervisionContractId.Value != existingContract!.ID)
            {
                return allowDialog
                    ? "مشروع الموقع المرتبط بهذه الفاتورة مرتبط بعقد إشراف مختلف عن عقد النسبة المرتبط بها. " +
                      "وحّد ربط المشروع بالعقد من إدارة الموقع/العقود ثم احفظ من جديد؛ لم يُغيَّر أي رابط تلقائيًا."
                    : null;
            }

            // 1) مشروع الموقع: مرشحوه محصورون في المتوافقة مع عقد قائم صحيح.
            var projectCandidates = contractKept
                ? projects.Where(pr => !pr.SupervisionContractId.HasValue ||
                                       pr.SupervisionContractId.Value == existingContract!.ID).ToList()
                : projects;
            var projectDecision = PurchaseInvoicePageLogic.ResolveAutoLink(
                invoice.SiteProjectId, projectKept,
                projectCandidates.Select(pr => pr.Id).ToList());
            SiteProject? resolvedProject = projectKept ? existingProject : null;
            switch (projectDecision.Decision)
            {
                case AutoLinkDecision.KeepExisting:
                    break;
                case AutoLinkDecision.Assign:
                    resolvedProject = projectCandidates.First(pr => pr.Id == projectDecision.Id);
                    invoice.SiteProjectId = resolvedProject.Id;
                    notes.Add($"رُبطت الفاتورة تلقائيًا بمشروع الموقع الوحيد للعميل: {ProjectDisplay(resolvedProject)}.");
                    break;
                case AutoLinkDecision.NeedChoice:
                    if (!allowDialog) break; // يُسأل عند الحفظ
                    var projectChoice = ShowLinkChoiceDialog(
                        "اختيار مشروع الموقع",
                        "لهذا العميل أكثر من مشروع موقع. اختر المشروع الذي تخصه هذه الفاتورة:",
                        projectCandidates
                            .Select(pr => new LinkChoiceOption(pr.Id, ProjectDisplay(pr)))
                            .Prepend(new LinkChoiceOption(null, "— بدون مشروع موقع —"))
                            .ToList());
                    if (projectChoice == null) return LinkChoiceCancelled;
                    if (!projectChoice.Id.HasValue && invoice.SiteProjectId.HasValue && !projectKept)
                        notes.Add("أُلغي ربط مشروع موقع لا يخص العميل الحالي باختيارك «بدون مشروع موقع».");
                    invoice.SiteProjectId = projectChoice.Id;
                    resolvedProject = projectChoice.Id.HasValue
                        ? projectCandidates.First(pr => pr.Id == projectChoice.Id.Value)
                        : null;
                    if (resolvedProject != null)
                        notes.Add($"رُبطت الفاتورة بمشروع الموقع المختار: {ProjectDisplay(resolvedProject)}.");
                    break;
                case AutoLinkDecision.None:
                    if (invoice.SiteProjectId.HasValue && !projectKept)
                    {
                        invoice.SiteProjectId = null;
                        notes.Add("أُلغي ربط مشروع موقع لا يخص العميل الحالي (لا مشروع موقع لهذا العميل).");
                    }
                    resolvedProject = null;
                    break;
            }

            // 2) عقد النسبة: مشروع محلول مرتبط بعقد يفرض ذلك العقد.
            if (!contractKept && resolvedProject?.SupervisionContractId is int projectContractId)
            {
                var projectContract = contracts.FirstOrDefault(c => c.ID == projectContractId);
                if (projectContract != null)
                {
                    invoice.SupervisionContractId = projectContract.ID;
                    notes.Add($"رُبطت الفاتورة تلقائيًا بعقد النسبة المرتبط بمشروع الموقع: {ContractDisplay(projectContract)}.");
                    contractKept = true;
                    existingContract = projectContract;
                }
                else if (invoice.IsApproved && allowDialog)
                {
                    return "مشروع الموقع المرتبط بهذه الفاتورة مرتبط بعقد إشراف ليس عقد نسبة مئوية نشطًا (أو عقد مؤرشف)، " +
                           "فلا يمكن احتساب أتعاب نسبة منها. اجعل عقد المشروع عقد نسبة نشطًا أو فكّ ربط المشروع بالعقد من إدارة الموقع ثم احفظ من جديد.";
                }
                else if (invoice.SupervisionContractId.HasValue && allowDialog)
                {
                    // غير معتمدة: عقد قائم لا يخص العميل الحالي يُلغى
                    // بملاحظة بدل حفظ رابط متناقض ترفضه التسوية.
                    invoice.SupervisionContractId = null;
                    notes.Add("أُلغي ربط عقد نسبة لا يخص العميل الحالي.");
                }
            }

            if (!contractKept)
            {
                var contractDecision = PurchaseInvoicePageLogic.ResolveAutoLink(
                    invoice.SupervisionContractId, existingBelongsToClient: false,
                    contracts.Select(c => c.ID).ToList());
                switch (contractDecision.Decision)
                {
                    case AutoLinkDecision.Assign:
                        var only = contracts.First(c => c.ID == contractDecision.Id);
                        invoice.SupervisionContractId = only.ID;
                        notes.Add($"رُبطت الفاتورة تلقائيًا بعقد النسبة الوحيد للعميل: {ContractDisplay(only)}.");
                        contractKept = true;
                        break;
                    case AutoLinkDecision.NeedChoice:
                        if (!allowDialog) break;
                        var options = contracts
                            .Select(c => new LinkChoiceOption(c.ID, ContractDisplay(c)))
                            .ToList();
                        if (!invoice.IsApproved)
                            options.Insert(0, new LinkChoiceOption(null, "— بدون عقد نسبة الآن —"));
                        var contractChoice = ShowLinkChoiceDialog(
                            "اختيار عقد الإشراف بنسبة",
                            "لهذا العميل أكثر من عقد إشراف بنسبة. اختر العقد الذي تُحتسب أتعابه من هذه الفاتورة:",
                            options);
                        if (contractChoice == null) return LinkChoiceCancelled;
                        invoice.SupervisionContractId = contractChoice.Id;
                        if (contractChoice.Id.HasValue)
                        {
                            notes.Add("رُبطت الفاتورة بعقد النسبة المختار: " +
                                      ContractDisplay(contracts.First(c => c.ID == contractChoice.Id.Value)) + ".");
                            contractKept = true;
                        }
                        else if (invoice.SupervisionContractId.HasValue)
                        {
                            invoice.SupervisionContractId = null;
                            notes.Add("أُلغي ربط عقد نسبة لا يخص العميل الحالي.");
                        }
                        break;
                    case AutoLinkDecision.None:
                        if (invoice.SupervisionContractId.HasValue && allowDialog && !invoice.IsApproved)
                        {
                            invoice.SupervisionContractId = null;
                            notes.Add("أُلغي ربط عقد نسبة لا يخص العميل الحالي (لا عقد نسبة لهذا العميل).");
                        }
                        break;
                }
            }

            if (allowDialog && invoice.IsApproved && !contractKept)
            {
                return contracts.Count == 0
                    ? "اعتماد فاتورة دفع مباشر يحتاج عقد إشراف بنسبة يخص العميل حتى تُحتسب الأتعاب المستحقة، " +
                      "ولا يوجد لهذا العميل أي عقد نسبة. أنشئ عقد إشراف بنسبة للعميل أولًا، أو ألغِ اعتماد الفاتورة واحفظها غير معتمدة."
                    : "اعتماد فاتورة دفع مباشر يحتاج اختيار عقد إشراف بنسبة يخص العميل حتى تُحتسب الأتعاب المستحقة.";
            }
            return null;
        }

        /// <summary>
        /// حوار اختيار صغير (RTL) لعقد النسبة/مشروع الموقع عند تعددهما
        /// فعلًا. يعيد الخيار المحدد، أو null إن ألغى المستخدم.
        /// </summary>
        private LinkChoiceOption? ShowLinkChoiceDialog(
            string title, string prompt, List<LinkChoiceOption> options)
        {
            var list = new ListBox
            {
                ItemsSource = options,
                DisplayMemberPath = nameof(LinkChoiceOption.Display),
                Margin = new Thickness(12, 6, 12, 6),
                MinHeight = 120,
                MaxHeight = 320
            };
            if (options.Count > 0) list.SelectedIndex = 0;

            var okButton = new Button
            {
                Content = "اختيار",
                MinWidth = 110,
                Height = 36,
                Margin = new Thickness(4),
                Padding = new Thickness(14, 6, 14, 6),
                IsDefault = true
            };
            var cancelButton = new Button
            {
                Content = "إلغاء",
                MinWidth = 110,
                Height = 36,
                Margin = new Thickness(4),
                Padding = new Thickness(14, 6, 14, 6),
                IsCancel = true
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 12)
            };
            buttons.Children.Add(okButton);
            buttons.Children.Add(cancelButton);

            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = prompt,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12, 12, 12, 0)
            });
            panel.Children.Add(list);
            panel.Children.Add(buttons);

            var dialog = new Window
            {
                Title = title,
                Content = panel,
                Width = 520,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                FlowDirection = FlowDirection.RightToLeft,
                ShowInTaskbar = false
            };
            LinkChoiceOption? result = null;
            okButton.Click += (_, _) =>
            {
                result = list.SelectedItem as LinkChoiceOption;
                dialog.DialogResult = result != null;
            };
            list.MouseDoubleClick += (_, _) =>
            {
                result = list.SelectedItem as LinkChoiceOption;
                if (result != null) dialog.DialogResult = true;
            };
            return dialog.ShowDialog() == true ? result : null;
        }

        private void ClientComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // عند اختيار العميل أثناء التحرير: ربط خلفي فوري للوحيد؛
            // التعدد لا يزعج بحوار هنا، يُسأل عنه عند الحفظ.
            if (!IsEditable || SelectedPurchaseInvoice == null)
                return;
            int? clientId = e.AddedItems.OfType<Client>().FirstOrDefault()?.ID;
            if (clientId.HasValue)
                SelectedPurchaseInvoice.ClientId = clientId;
            if (SelectedPurchaseInvoice.Payer != PurchaseInvoicePayer.Office
                && clientId.HasValue)
                EnsureClientDirectLinks(allowDialog: false, _pendingLinkNotes, clientId);
            RefreshFeeItemOptions();
        }

        private void PayerComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var payer = e.AddedItems.OfType<PurchaseInvoicePayerOption>().FirstOrDefault()?.Value
                ?? SelectedPurchaseInvoice?.Payer
                ?? PurchaseInvoicePayer.Office;
            if (SelectedPurchaseInvoice != null && IsEditable)
            {
                if (payer == PurchaseInvoicePayer.ClientDirectPaid)
                    SelectedPurchaseInvoice.IsPaid = true;
                else if (payer == PurchaseInvoicePayer.ClientDirectPayable)
                    SelectedPurchaseInvoice.IsPaid = false;
                OnPropertyChanged(nameof(SelectedPurchaseInvoice));

                // التحويل إلى دفع مباشر: ربط خلفي فوري للوحيد إن وُجد عميل.
                if (payer != PurchaseInvoicePayer.Office &&
                    SelectedPurchaseInvoice.ClientId.HasValue)
                {
                    // الدافع في النموذج قد لا يكون حُدّث بالربط بعد؛
                    // نضبطه هنا حتى يعمل الربط على الحالة الجديدة.
                    SelectedPurchaseInvoice.Payer = payer;
                    EnsureClientDirectLinks(allowDialog: false, _pendingLinkNotes);
                }
                RefreshFeeItemOptions();
            }
        }

        private void PurchaseInvoicesDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _isAddingNewInvoice = false;
            _isEditMode = false;
            _dirty.Disarm();
            UpdateControlStates(false);
        }

        private void AddNewInvoice_Click(object sender, RoutedEventArgs e)
        {
            _pendingLinkNotes.Clear();
            _isAddingNewInvoice = true;
            _isEditMode = false;

            SelectedPurchaseInvoice = new PurchaseInvoice
            {
                InvoiceNumber = GenerateInvoiceNumber(),
                Items = new ObservableCollection<PurchaseInvoiceItem>(),
                InvoiceDate = DateTime.Today,
                Payer = PurchaseInvoicePayer.Office,
                IsApproved = true,
                IsPaid = false
            };

            UpdateControlStates(true);
            _dirty.Arm();
        }

        private void EditInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPurchaseInvoice == null || SelectedPurchaseInvoice.ID == 0)
            {
                MessageBox.Show("الرجاء تحديد فاتورة لتعديلها.", "تعديل فاتورة", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _context.Entry(SelectedPurchaseInvoice).State = EntityState.Detached;

            var invoiceToEdit = _context.PurchaseInvoices
                .Include(pi => pi.Items)
                .FirstOrDefault(pi => pi.ID == SelectedPurchaseInvoice.ID);

            if (invoiceToEdit != null)
            {
                if (invoiceToEdit.Items is not ObservableCollection<PurchaseInvoiceItem>)
                {
                    invoiceToEdit.Items = new ObservableCollection<PurchaseInvoiceItem>(invoiceToEdit.Items ?? Enumerable.Empty<PurchaseInvoiceItem>());
                }

                _pendingLinkNotes.Clear();
                _isAddingNewInvoice = false;
                _isEditMode = true;
                _loadedItemInvoiceIds.Add(invoiceToEdit.ID);
                SelectedPurchaseInvoice = invoiceToEdit;
                UpdateControlStates(true);
                // التسليح بعد تعبئة الحقول من الفاتورة المحمّلة
                _dirty.Arm();
            }
            else
            {
                MessageBox.Show("لا يمكن العثور على الفاتورة.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void DeleteInvoice_Click(object sender, RoutedEventArgs e)
        {
            // الحذف Admin/Manager فقط بقرار الأدوار (كان Accountant
            // يمر هنا سابقًا؛ التعليق القديم لم يطابق الكود أصلًا)
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, this))
                return;

            if (SelectedPurchaseInvoice == null || SelectedPurchaseInvoice.ID == 0)
            {
                MessageBox.Show("الرجاء تحديد فاتورة لحذفها.", "حذف فاتورة", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var linkedPayments = _context.SupplierPayments
                .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID)
                .ToList();
            string deleteWarning = $"هل أنت متأكد من حذف الفاتورة رقم {SelectedPurchaseInvoice.InvoiceNumber}؟";
            decimal accruedFee = _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.PurchaseInvoicePercentage &&
                            a.SourceId == SelectedPurchaseInvoice.ID)
                .Sum(a => (decimal?)a.Amount) ?? 0m;
            if (accruedFee != 0m)
            {
                deleteWarning += $"\n\nسيُعكس استحقاق أتعاب إشراف صافي قدره {accruedFee:N2} ج.م بصفوف عكسية في سجل الاستحقاق، وستُحذف مرآته من رصيد العميل قبل حذف الفاتورة.";
            }
            if (linkedPayments.Count > 0)
            {
                deleteWarning += $"\n\nتنبيه: توجد {linkedPayments.Count} دفعة مرتبطة بهذه الفاتورة بإجمالي {linkedPayments.Sum(sp => sp.Amount):N2} ج.م." +
                                 "\nلن تُحذف الدفعات (حركات خزينة حقيقية)، لكن سيُلغى ربطها بالفاتورة وستبقى محسوبة على المورد.";
            }
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask(deleteWarning, "تأكيد الحذف", yesText: "نعم، احذف"))
                return;

            try
            {
                using var transaction = _context.Database.BeginTransaction();
                try
                {
                    var invoiceToDelete = _context.PurchaseInvoices
                        .Include(pi => pi.Items)
                        .FirstOrDefault(pi => pi.ID == SelectedPurchaseInvoice.ID);

                    if (invoiceToDelete != null)
                    {
                        // عكس الاستحقاق وحذف مرآة الأتعاب (وأي CostOfPurchase)
                        // قبل حذف الفاتورة، داخل Transaction نفسها، حتى لا
                        // يبقى مستحق أو مرآة يتيمة إن فشل أي جزء لاحق.
                        var invoiceSnapshot = new PurchaseInvoice
                        {
                            ID = invoiceToDelete.ID,
                            InvoiceNumber = invoiceToDelete.InvoiceNumber,
                            InvoiceDate = invoiceToDelete.InvoiceDate,
                            ClientId = invoiceToDelete.ClientId,
                            TotalAmount = invoiceToDelete.TotalAmount,
                            Payer = invoiceToDelete.Payer,
                            IsApproved = invoiceToDelete.IsApproved,
                            ApprovedAt = invoiceToDelete.ApprovedAt,
                            SupervisionContractId = invoiceToDelete.SupervisionContractId,
                            FeeItemId = invoiceToDelete.FeeItemId,
                            SiteProjectId = invoiceToDelete.SiteProjectId,
                            AppliedFeePercentage = invoiceToDelete.AppliedFeePercentage
                        };
                        await new ClientDirectPurchaseService(_context)
                            .PrepareDeleteAsync(invoiceSnapshot, App.CurrentUsername);

                        // إلغاء اشتراك الأحداث لمنع تسرب الذاكرة
                        if (invoiceToDelete.Items != null)
                        {
                            foreach (var item in invoiceToDelete.Items)
                            {
                                item.PropertyChanged -= PurchaseInvoiceItem_PropertyChanged;
                            }
                        }

                        var transactions = _context.Transactions
                            .Where(t => t.PurchaseInvoiceId == invoiceToDelete.ID)
                            .ToList();
                        _context.Transactions.RemoveRange(transactions);

                        // إلغاء ربط الدفعات بدل تركها يتيمة أو كسر العلاقة
                        foreach (var payment in _context.SupplierPayments
                                     .Where(sp => sp.PurchaseInvoiceId == invoiceToDelete.ID))
                        {
                            payment.PurchaseInvoiceId = null;
                            payment.PurchaseInvoice = null;
                        }

                        _context.PurchaseInvoices.Remove(invoiceToDelete);
                        _context.SaveChanges();

                        transaction.Commit();

                        _loadedItemInvoiceIds.Remove(invoiceToDelete.ID);
                        LoadPurchaseInvoices();
                        ResetForm();

                        MessageBox.Show("تم حذف الفاتورة بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                catch
                {
                    transaction.Rollback();
                    throw;
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حذف فاتورة المشتريات", ex.InnerException ?? ex);
            }
        }

        private async void SaveInvoice_Click(object sender, RoutedEventArgs e) =>
            await SaveInvoiceAsync();

        private async System.Threading.Tasks.Task<bool> SaveInvoiceAsync()
        {
            if (_isSaving)
                return false;
            _isSaving = true;
            SaveInvoiceButton.SetCurrentValue(IsEnabledProperty, false);
            CancelEditButton.SetCurrentValue(IsEnabledProperty, false);
            try
            {
                return await SaveInvoiceInnerAsync();
            }
            finally
            {
                _isSaving = false;
                // SetCurrentValue يحفظ ربط IsEnabled القائم
                // (IsSavable/IsCancellable): بعد نجاح الحفظ وإعادة
                // ضبط النموذج تبقى معطلة، وبعد رفض تحقق تعود مفعّلة
                SaveInvoiceButton.SetCurrentValue(IsEnabledProperty, IsSavable);
                CancelEditButton.SetCurrentValue(IsEnabledProperty, IsCancellable);
            }
        }

        // مسح خانة مربوطة لا يصفّر القيمة في النموذج: تاريخ
        // الفاتورة DateTime غير قابل للفراغ فيبقى التاريخ القديم،
        // وكمية/سعر بند بصيغة غير صالحة يبقيان الرقم القديم.
        // افحص SelectedDate ونص خانات الكمية/السعر الفعليين
        // (وValidation.GetHasError) قبل أي حفظ.
        private bool HasStaleInvoiceFieldText(out string message)
        {
            message = string.Empty;
            if (InvoiceDatePicker.SelectedDate == null
                || Validation.GetHasError(InvoiceDatePicker))
            {
                message = "خانة تاريخ الفاتورة فارغة أو غير صحيحة؛ أدخل تاريخ الفاتورة قبل الحفظ حتى لا تُحفظ بتاريخ سابق.";
                InvoiceDatePicker.Focus();
                return true;
            }
            foreach (var textBox in FindVisualChildren<TextBox>(InvoiceItemsDataGrid))
            {
                var expression = textBox.GetBindingExpression(TextBox.TextProperty);
                string? path = expression?.ParentBinding.Path.Path;
                if (path != nameof(PurchaseInvoiceItem.Quantity)
                    && path != nameof(PurchaseInvoiceItem.UnitPrice))
                    continue;
                var item = expression?.ResolvedSource as PurchaseInvoiceItem;
                decimal? modelValue = path == nameof(PurchaseInvoiceItem.Quantity)
                    ? item?.Quantity
                    : item?.UnitPrice;
                if (Validation.GetHasError(textBox)
                    || (string.IsNullOrWhiteSpace(textBox.Text) && modelValue.HasValue))
                {
                    message = path == nameof(PurchaseInvoiceItem.Quantity)
                        ? "خانة كمية أحد البنود فارغة أو غير صحيحة بينما ما زالت تحمل قيمة سابقة؛ صحّح الكمية أو احذف البند قبل الحفظ."
                        : "خانة سعر وحدة أحد البنود فارغة أو غير صحيحة بينما ما زالت تحمل قيمة سابقة؛ صحّح السعر أو احذف البند قبل الحفظ.";
                    textBox.Focus();
                    return true;
                }
            }
            return false;
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent)
            where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    yield return match;
                foreach (var descendant in FindVisualChildren<T>(child))
                    yield return descendant;
            }
        }

        private async System.Threading.Tasks.Task<bool> SaveInvoiceInnerAsync()
        {
            if (HasStaleInvoiceFieldText(out string staleFieldMessage))
            {
                MessageBox.Show(staleFieldMessage, "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (SelectedPurchaseInvoice == null ||
                string.IsNullOrWhiteSpace(SelectedPurchaseInvoice.InvoiceNumber) ||
                SelectedPurchaseInvoice.SupplierOrContractorId == 0 ||
                SelectedPurchaseInvoice.InvoiceDate == default)
            {
                MessageBox.Show("رقم الفاتورة، المورد، والتاريخ مطلوبون.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            CalculateTotalAmount();

            // مرتجع/خصم كامل لفاتورة دفع مباشر قائمة قد يصفّر صافيها؛
            // نسمح بالصفر هنا فقط حتى تعكس التسوية الأتعاب بالكامل بدل
            // إجبار المستخدم على حذف الفاتورة الموثقة. الجديد وOffice
            // يبقيان على قاعدة الإجمالي الموجب التاريخية.
            bool allowZeroClientDirectReturn =
                SelectedPurchaseInvoice.ID > 0 &&
                SelectedPurchaseInvoice.Payer != PurchaseInvoicePayer.Office &&
                SelectedPurchaseInvoice.TotalAmount == 0m;
            if (SelectedPurchaseInvoice.Items == null ||
                (!SelectedPurchaseInvoice.Items.Any(i => (i.Quantity ?? 0m) != 0m || (i.UnitPrice ?? 0m) != 0m) &&
                 !(allowZeroClientDirectReturn &&
                   SelectedPurchaseInvoice.Items.Any(i =>
                       !string.IsNullOrWhiteSpace(i.GeneralItem) ||
                       !string.IsNullOrWhiteSpace(i.ItemDescription)))))
            {
                MessageBox.Show("أضف بندًا واحدًا على الأقل للفاتورة قبل الحفظ.", "بنود ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (SelectedPurchaseInvoice.Items.Any(i => (i.Quantity ?? 0m) < 0m || (i.UnitPrice ?? 0m) < 0m))
            {
                MessageBox.Show("لا يمكن أن تكون الكمية أو سعر الوحدة بالسالب.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (SelectedPurchaseInvoice.TotalAmount < 0 ||
                (SelectedPurchaseInvoice.TotalAmount == 0 && !allowZeroClientDirectReturn))
            {
                MessageBox.Show("إجمالي الفاتورة يجب أن يكون أكبر من صفر.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            string invoiceNumber = SelectedPurchaseInvoice.InvoiceNumber.Trim();
            if (_context.PurchaseInvoices.Any(pi => pi.ID != SelectedPurchaseInvoice.ID &&
                                                    pi.InvoiceNumber.Trim() == invoiceNumber))
            {
                MessageBox.Show($"رقم الفاتورة {invoiceNumber} مستخدم بالفعل في فاتورة أخرى.", "رقم مكرر", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            // تاريخ مستقبلي تأكيد لا منع، بصياغة نوافذ الخزينة
            // نفسها؛ بعد تحققات البنود والإجمالي ورقم الفاتورة
            // وقبل تعديل الكائن أو روابطه فلا أثر عند الرفض.
            if (SelectedPurchaseInvoice.InvoiceDate.Date > DateTime.Today &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("التاريخ المختار في المستقبل. هل تريد المتابعة؟", "تأكيد التاريخ"))
            {
                return false;
            }
            SelectedPurchaseInvoice.InvoiceNumber = invoiceNumber;

            bool isClientDirect = SelectedPurchaseInvoice.Payer != PurchaseInvoicePayer.Office;
            bool savedApproved = SelectedPurchaseInvoice.IsApproved;
            decimal clientDirectFee = 0m;

            // تاريخ الفاتورة هو تاريخ الاعتماد دائمًا (لا خانة اعتماد):
            // معتمدة ← ApprovedAt = InvoiceDate، غير معتمدة ← null.
            SelectedPurchaseInvoice.ApprovedAt =
                PurchaseInvoicePageLogic.NormalizeApprovedAt(
                    SelectedPurchaseInvoice.IsApproved,
                    SelectedPurchaseInvoice.InvoiceDate);

            // ملاحظات الربط الخلفي (من الاختيار ومن الحفظ) لرسالة النجاح.
            var linkNotes = new List<string>(_pendingLinkNotes);
            if (isClientDirect)
            {
                if (!SelectedPurchaseInvoice.ClientId.HasValue)
                {
                    MessageBox.Show("فاتورة الشراء التي يدفعها العميل مباشرة يجب أن ترتبط بعميل محدد.",
                        "عميل مطلوب", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }

                // ربط خلفي لعقد النسبة/مشروع الموقع؛ التعدد يُسأل عنه
                // الآن بحوار، وغياب عقد النسبة مع الاعتماد رسالة واضحة.
                string? linkError = EnsureClientDirectLinks(allowDialog: true, linkNotes);
                if (linkError == LinkChoiceCancelled)
                    return false; // ألغى المستخدم الاختيار؛ لا حفظ ولا تغيير مقصود
                if (linkError != null)
                {
                    MessageBox.Show(linkError, "عقد نسبة مطلوب",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }

                SelectedPurchaseInvoice.IsPaid =
                    SelectedPurchaseInvoice.Payer == PurchaseInvoicePayer.ClientDirectPaid;

                if (SelectedPurchaseInvoice.ID > 0)
                {
                    var linkedOfficePayments = _context.SupplierPayments
                        .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID)
                        .ToList();
                    if (linkedOfficePayments.Count > 0)
                    {
                        MessageBox.Show(
                            $"لا يمكن تحويل هذه الفاتورة إلى دفع عميل مباشر لأن عليها {linkedOfficePayments.Count} دفعة مكتب مرتبطة " +
                            $"بإجمالي {linkedOfficePayments.Sum(sp => sp.Amount):N2} ج.م.\n" +
                            "هذه الدفعات حركات خزينة حقيقية؛ احذفها أو فك ربطها من صفحة دفعات الموردين أولًا إن كانت مسجلة بالخطأ، أو أبقِ الفاتورة على المكتب.",
                            "دفعات مكتب مرتبطة", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return false;
                    }
                }

            }

            // تحذير مطابقة الازدواج: نفس المشتريات قد تكون مصروف
            // موقع مسجلًا — تسجيلها فاتورة أيضًا (دفع عميل مباشر أو
            // شراء مكتب نيابة ببند أتعاب) يضاعف التكلفة والأتعاب
            // والاسترداد، فلا يمر التطابق إلا بتأكيد صريح.
            if ((isClientDirect || SelectedPurchaseInvoice.FeeItemId.HasValue)
                && SelectedPurchaseInvoice.ClientId.HasValue)
            {
                var duplicateExpenses = await new SupervisionFeeService(_context)
                    .FindPotentialDuplicateExpensesAsync(
                        SelectedPurchaseInvoice.ClientId.Value,
                        SelectedPurchaseInvoice.SiteProjectId,
                        SelectedPurchaseInvoice.InvoiceDate,
                        SelectedPurchaseInvoice.TotalAmount);
                if (duplicateExpenses.Count > 0 &&
                    !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"يوجد {duplicateExpenses.Count} مصروف موقع بنفس التاريخ والمبلغ" + (SelectedPurchaseInvoice.SiteProjectId.HasValue ? " والمشروع" : " ولعميل الفاتورة نفسه") + $":\n{duplicateExpenses[0].Description} — {duplicateExpenses[0].Amount:N2} ج.م بتاريخ {duplicateExpenses[0].Date:yyyy-MM-dd}.\n\n" + "إن كان هو نفس الشراء، فحفظ الفاتورة أيضًا قد يضاعف التكلفة وأتعاب البند والاسترداد. هل تؤكد أنه شراء مختلف وتريد الحفظ؟", "احتمال ازدواج تسجيل"))
                {
                    return false;
                }
            }

            int syncedPaymentClients = 0;
            // بدء المعاملة داخل try: فشله نفسه يُبلَّغ برسالة الحفظ
            // بدل أن يخرج استثناءً غير ملتقط من معالج الزر
            IDbContextTransaction? transaction = null;
            try
            {
                transaction = _context.Database.BeginTransaction();
                if (_isAddingNewInvoice)
                {
                    SelectedPurchaseInvoice.CreatedDate = DateTime.Now;
                    SelectedPurchaseInvoice.LastModifiedDate = DateTime.Now;
                    _context.PurchaseInvoices.Add(SelectedPurchaseInvoice);
                }
                else if (_isEditMode)
                {
                    SelectedPurchaseInvoice.LastModifiedDate = DateTime.Now;
                    _context.PurchaseInvoices.Update(SelectedPurchaseInvoice);
                }

                _context.SaveChanges();

                if (isClientDirect)
                {
                    // بعد أول حفظ وأصبح للفاتورة ID: الخدمة تحذف أي
                    // CostOfPurchase، وتسوّي استحقاق النسبة ومرآته فقط.
                    // لا CostOfPurchase جديد ولا خزينة ولا دفعة مورد هنا.
                    clientDirectFee = await new ClientDirectPurchaseService(_context)
                        .ReconcileInvoiceAsync(SelectedPurchaseInvoice, App.CurrentUsername);
                }
                else
                {
                    // فاتورة مكتب بلا بند: يصفّر أي استحقاق سابق ثم
                    // المسار التاريخي. مسندة لبند: شراء نيابة عن
                    // العميل يستحق أتعاب بنده فوق استرداد إجماليه.
                    clientDirectFee = await new ClientDirectPurchaseService(_context)
                        .ReconcileInvoiceAsync(SelectedPurchaseInvoice, App.CurrentUsername);

                    // حالة السداد تُشتق من الدفعات المرتبطة فعليًا حتى لا تنحرف
                    // عن الواقع؛ وإن لم توجد دفعات مرتبطة نعتمد على اختيار المستخدم.
                    decimal paidSoFar = _context.SupplierPayments
                        .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID)
                        .Sum(sp => (decimal?)sp.Amount) ?? 0m;
                    if (paidSoFar > 0)
                        SelectedPurchaseInvoice.IsPaid = paidSoFar >= SelectedPurchaseInvoice.TotalAmount;
                    string paymentStatus = SelectedPurchaseInvoice.IsPaid ? "Paid" : "Unpaid";

                    // معاملة تكلفة المشتريات المرتبطة: تحديث في مكانها (لا حذف وإعادة
                    // إنشاء، حتى لا يتغير معرفها وتنكسر أي روابط)، وحذف أي تكرار،
                    // وحذفها نهائيًا لو أصبح الإجمالي صفرًا.
                    var linkedTransactions = _context.Transactions
                        .Where(t => t.PurchaseInvoiceId == SelectedPurchaseInvoice.ID &&
                                    t.Type == TransactionType.CostOfPurchase)
                        .OrderBy(t => t.ID)
                        .ToList();

                    if (SelectedPurchaseInvoice.TotalAmount > 0)
                    {
                        string supplierName = !string.IsNullOrWhiteSpace(SupplierComboBox.Text) ? SupplierComboBox.Text : "مورد";
                        // اسم العميل من السجل المختار لا من نص القائمة:
                        // نصها صار اسم عرض مميزًا بالقطعة والكود
                        string clientName =
                            (ClientComboBox.SelectedItem as Client)?.OwnerName
                            ?? ClientsList.FirstOrDefault(
                                c => c.ID == SelectedPurchaseInvoice.ClientId)?.OwnerName
                            ?? "عميل";

                        var costTransaction = linkedTransactions.FirstOrDefault();
                        if (costTransaction == null)
                        {
                            costTransaction = new Transaction { Type = TransactionType.CostOfPurchase };
                            _context.Transactions.Add(costTransaction);
                        }
                        costTransaction.PaymentCode = SelectedPurchaseInvoice.InvoiceNumber;
                        costTransaction.Item = "تكلفة مشتريات";
                        costTransaction.Amount = SelectedPurchaseInvoice.TotalAmount;
                        costTransaction.Date = SelectedPurchaseInvoice.InvoiceDate;
                        costTransaction.Notes = $"فاتورة مشتريات رقم {SelectedPurchaseInvoice.InvoiceNumber}";
                        costTransaction.FromAccount = supplierName;
                        costTransaction.ToAccount = clientName;
                        costTransaction.Operation = "تحميل تكلفة";
                        costTransaction.ClientId = SelectedPurchaseInvoice.ClientId;
                        costTransaction.PurchaseInvoiceId = SelectedPurchaseInvoice.ID;
                        costTransaction.PaymentStatus = paymentStatus;

                        foreach (var duplicate in linkedTransactions.Skip(1))
                            _context.Transactions.Remove(duplicate);
                    }
                    else
                    {
                        _context.Transactions.RemoveRange(linkedTransactions);
                    }

                    // عميل الدفعات المرتبطة نسخة من عميل الفاتورة: مزامنته عند
                    // تغيير عميل الفاتورة حتى لا تُحسب الدفعة على عميلين في
                    // كشوف المورد المفلترة بعميل. إن أُلغي عميل الفاتورة تُترك
                    // الدفعات كما هي (مرجعها عندئذ عميلها المسجل).
                    if (SelectedPurchaseInvoice.ClientId.HasValue)
                    {
                        foreach (var linkedPayment in _context.SupplierPayments
                                     .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID &&
                                                  sp.CustomerId != SelectedPurchaseInvoice.ClientId))
                        {
                            linkedPayment.CustomerId = SelectedPurchaseInvoice.ClientId;
                            linkedPayment.Client = null;
                            syncedPaymentClients++;
                        }
                    }
                }

                _context.SaveChanges();
                transaction.Commit();

                int savedInvoiceId = SelectedPurchaseInvoice.ID;
                var savedItems = SelectedPurchaseInvoice.Items?.ToList()
                    ?? new List<PurchaseInvoiceItem>();
                PreparePriceBookUpdateSuggestions(savedInvoiceId, savedItems);

                LoadPurchaseInvoices();
                ResetForm();

                string clientDirectMessage = !isClientDirect
                    ? SelectedPurchaseInvoice.FeeItemId.HasValue && savedApproved
                        ? $"\nشراء نيابة عن العميل: إجمالي الفاتورة مسترد منه، وأتعاب بندها المستحقة {clientDirectFee:N2} ج.م فوقه بلا ازدواج."
                        : string.Empty
                    : !savedApproved
                        ? "\nلم تُستحق أتعاب إشراف بعد لأن الفاتورة غير معتمدة."
                        : clientDirectFee > 0m
                            ? $"\nأتعاب إشراف مستحقة على العميل: {clientDirectFee:N2} ج.م فقط؛ لم يدخل مبلغ المشتريات خزينة المكتب ولم يُسجل مديونية مورد عليه."
                            : "\nصافي أتعاب الإشراف المستحقة صفر بعد التقريب/التسوية.";
                string linkMessage = linkNotes.Count > 0
                    ? "\n" + string.Join("\n", linkNotes.Distinct())
                    : string.Empty;
                MessageBox.Show("تم حفظ الفاتورة بنجاح." + clientDirectMessage + linkMessage +
                    (syncedPaymentClients > 0
                        ? $"\nحُدّث عميل {syncedPaymentClients} دفعة مرتبطة ليطابق عميل الفاتورة."
                        : string.Empty),
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                ShowPendingPriceBookUpdates();
                return true;
            }
            catch (Exception ex)
            {
                transaction?.Rollback();
                ArabicError.Show(this, "حفظ فاتورة المشتريات", ex.InnerException ?? ex);
                return false;
            }
            finally
            {
                transaction?.Dispose();
            }
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            // استرجاع أي تعديلات/حذف بنود غير محفوظة على السياق الثابت،
            // حتى لا تُحفظ لاحقًا بالصدفة عند أي SaveChanges آخر.
            int cancelledInvoiceId = SelectedPurchaseInvoice?.ID ?? 0;
            foreach (var entry in _context.ChangeTracker.Entries().ToList())
            {
                bool isInvoiceGraph = entry.Entity is PurchaseInvoice || entry.Entity is PurchaseInvoiceItem;
                bool isInvoiceAccrual = entry.Entity is SupervisionFeeAccrual accrual &&
                    accrual.SourceType == SupervisionAccrualSource.PurchaseInvoicePercentage &&
                    accrual.SourceId == cancelledInvoiceId;
                bool isInvoiceTransaction = entry.Entity is Transaction transaction &&
                    transaction.PurchaseInvoiceId == cancelledInvoiceId;
                bool isInvoicePayment = entry.Entity is SupplierPayment payment &&
                    payment.PurchaseInvoiceId == cancelledInvoiceId;
                if (isInvoiceGraph || isInvoiceAccrual || isInvoiceTransaction || isInvoicePayment)
                {
                    if (entry.State == EntityState.Added)
                        entry.State = EntityState.Detached;
                    else if (entry.State == EntityState.Modified || entry.State == EntityState.Deleted)
                        entry.Reload();
                }
            }
            ResetForm();
            LoadPurchaseInvoices();
        }

        private void ResetForm()
        {
            HidePriceSuggestion();
            _dirty.Disarm();
            _pendingLinkNotes.Clear();
            UnsubscribeFromItems(SelectedPurchaseInvoice);
            SelectedPurchaseInvoice = new PurchaseInvoice();
            _isAddingNewInvoice = false;
            _isEditMode = false;
            PurchaseInvoicesDataGrid.SelectedItem = null;
            UpdateControlStates(false);
            InvoiceImage.Source = null;
            InvoiceImage.Visibility = Visibility.Collapsed;
            HideOcrReview();
        }

        private void UpdateControlStates(bool isEditing)
        {
            IsEditable = isEditing;
            IsSavable = isEditing;
            IsCancellable = isEditing;
            IsEditEnabled = !isEditing && SelectedPurchaseInvoice?.ID > 0;
            IsDeleteEnabled = !isEditing && SelectedPurchaseInvoice?.ID > 0;

            if (PurchaseInvoicesDataGrid != null)
                PurchaseInvoicesDataGrid.IsEnabled = !isEditing;

            // البحث معطّل أثناء الإضافة/التعديل حتى لا تسحب الفلترة
            // التحديد من تحت فاتورة تُحرَّر
            if (InvoiceSearchBox != null)
                InvoiceSearchBox.IsEnabled = !isEditing;
            if (ClearInvoiceSearchButton != null)
                ClearInvoiceSearchButton.IsEnabled = !isEditing;

            if (InvoiceItemsDataGrid != null)
            {
                InvoiceItemsDataGrid.IsReadOnly = !isEditing;
                InvoiceItemsDataGrid.CanUserAddRows = isEditing;
                InvoiceItemsDataGrid.CanUserDeleteRows = isEditing;
            }
        }

        private void AttachFile_Click(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Filter = "Image files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|PDF files (*.pdf)|*.pdf|All files (*.*)|*.*"
            };

            if (ofd.ShowDialog() != true) return;

            try
            {
                var fileInfo = new FileInfo(ofd.FileName);
                if (fileInfo.Length > 10 * 1024 * 1024)
                {
                    MessageBox.Show("حجم المرفق أكبر من 10 ميجابايت. المرفقات تُحفظ داخل قاعدة البيانات وتؤثر على المزامنة، فاختر نسخة أصغر.",
                        "مرفق كبير", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                byte[] data = File.ReadAllBytes(ofd.FileName);
                SelectedPurchaseInvoice.AttachmentData = data;
                SelectedPurchaseInvoice.AttachmentFilename = Path.GetFileName(ofd.FileName);
                SelectedPurchaseInvoice.AttachmentType = Path.GetExtension(ofd.FileName).ToLower() == ".pdf" ? "PDF" : "Image";
                _dirty.MarkDirty();

                if (SelectedPurchaseInvoice.AttachmentType == "Image")
                {
                    using var ms = new MemoryStream(data);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = ms;
                    bitmap.EndInit();
                    InvoiceImage.Source = bitmap;
                    InvoiceImage.Visibility = Visibility.Visible;
                }
                else
                {
                    InvoiceImage.Source = null;
                    InvoiceImage.Visibility = Visibility.Collapsed;
                }

                MessageBox.Show("تم إرفاق الملف بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"فشل إرفاق الملف:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }


        // ───────────────────────────────────────────────
        //  قراءة فاتورة مورد من صورة (OCR محلي بويندوز)
        //  الصورة لا تغادر الجهاز، والاقتراحات تُعبَّأ في النموذج
        //  الحالي فقط مع تحذيرات عدم اليقين؛ الحفظ بيد المستخدم.
        // ───────────────────────────────────────────────

        private void HideOcrReview()
        {
            if (OcrReviewBorder != null)
                OcrReviewBorder.Visibility = Visibility.Collapsed;
        }

        private void DismissOcrReview_Click(object sender, RoutedEventArgs e) =>
            HideOcrReview();

        private async void OcrInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (_ocrBusy) return;
            if (IsEditable)
            {
                MessageBox.Show("أنت في وضع إضافة/تعديل فاتورة حاليًا. احفظها أو ألغِها أولًا، أو استخدم زر «قراءة صورة فاتورة» داخل النموذج الحالي.",
                    "قراءة صورة فاتورة", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var picked = PickInvoiceImage();
            if (picked == null) return;
            AddNewInvoice_Click(this, new RoutedEventArgs());
            await ProcessOcrImageAsync(picked.Value.Path, picked.Value.Bytes);
        }

        private async void OcrCurrentInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (_ocrBusy) return;
            if (!IsEditable || SelectedPurchaseInvoice == null)
            {
                MessageBox.Show("ادخل وضع إضافة/تعديل فاتورة أولًا، أو استخدم زر «فاتورة من صورة» أعلى القائمة.",
                    "قراءة صورة فاتورة", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            bool hasItems = SelectedPurchaseInvoice.Items != null
                && SelectedPurchaseInvoice.Items.Any(i =>
                    !string.IsNullOrWhiteSpace(i.ItemDescription)
                    || (i.Quantity ?? 0m) != 0m || (i.UnitPrice ?? 0m) != 0m);
            if (hasItems)
            {
                bool persisted = SelectedPurchaseInvoice.Items.Any(i => i.ID > 0);
                string message = persisted
                    ? "هذه فاتورة محفوظة وبنودها الحالية لن تُحذف؛ ستُضاف البنود المقترحة من الصورة أسفلها لتراجعها وتحذف ما لا يلزم بنفسك، وسيُستبدل المرفق الحالي بصورة الفاتورة. متابعة؟"
                    : "ستُستبدل بنود النموذج الحالية بالبنود المقترحة من الصورة، وسيُستبدل المرفق الحالي بصورة الفاتورة. لن يُحفظ شيء إلا بضغطك «حفظ الفاتورة». متابعة؟";
                if (!SafeConfirm.Ask(this, message, "قراءة صورة فاتورة",
                        "نعم، اقرأ الصورة", "لا، إلغاء"))
                    return;
            }
            var picked = PickInvoiceImage();
            if (picked == null) return;
            await ProcessOcrImageAsync(picked.Value.Path, picked.Value.Bytes);
        }

        private (string Path, byte[] Bytes)? PickInvoiceImage()
        {
            var ofd = new OpenFileDialog
            {
                Filter = "صور الفواتير (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff",
                Title = "اختر صورة فاتورة المورد (مصوّرة بالهاتف أو ممسوحة)"
            };
            if (ofd.ShowDialog() != true) return null;
            try
            {
                var fileInfo = new FileInfo(ofd.FileName);
                if (fileInfo.Length > 10 * 1024 * 1024)
                {
                    MessageBox.Show("حجم الصورة أكبر من 10 ميجابايت. الصورة تُرفق بالفاتورة داخل قاعدة البيانات وتؤثر على المزامنة، فاختر نسخة أصغر.",
                        "صورة كبيرة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return null;
                }
                return (ofd.FileName, File.ReadAllBytes(ofd.FileName));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذّرت قراءة ملف الصورة:\n{ex.Message}",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
        }

        private async System.Threading.Tasks.Task ProcessOcrImageAsync(
            string path, byte[] bytes)
        {
            var invoiceAtStart = SelectedPurchaseInvoice;
            _ocrBusy = true;
            OcrInvoiceButton.IsEnabled = false;
            OcrCurrentInvoiceButton.IsEnabled = false;
            try
            {
                // الصورة تُرفق بالنموذج أولًا حتى لو فشلت القراءة،
                // فيملأ المستخدم يدويًا وهي أمامه.
                SelectedPurchaseInvoice.AttachmentData = bytes;
                SelectedPurchaseInvoice.AttachmentFilename = Path.GetFileName(path);
                SelectedPurchaseInvoice.AttachmentType = "Image";
                _dirty.MarkDirty();
                try
                {
                    using var ms = new MemoryStream(bytes);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = ms;
                    bitmap.EndInit();
                    InvoiceImage.Source = bitmap;
                    InvoiceImage.Visibility = Visibility.Visible;
                }
                catch
                {
                    InvoiceImage.Source = null;
                    InvoiceImage.Visibility = Visibility.Collapsed;
                }
                OnPropertyChanged(nameof(SelectedPurchaseInvoice));

                OcrReviewText.Text = "جارٍ قراءة الصورة محليًا على هذا الجهاز…";
                OcrRawTextBox.Text = string.Empty;
                OcrReviewBorder.Visibility = Visibility.Visible;

                var outcome = await WindowsOcrService.RecognizeAsync(bytes);
                if (!ReferenceEquals(SelectedPurchaseInvoice, invoiceAtStart)
                    || !IsEditable)
                {
                    // حُفظ النموذج أو أُلغي أثناء القراءة: لا نعبّئ
                    // نموذجًا آخر غير الذي اختار المستخدم صورته.
                    HideOcrReview();
                    MessageBox.Show("تغيّر النموذج أثناء قراءة الصورة (حفظ أو إلغاء)، فلم تُعبَّأ أي اقتراحات. أعد قراءة الصورة في النموذج الحالي إن أردت.",
                        "قراءة صورة فاتورة", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                var suppliers = SuppliersList
                    .Select(s => (s.ID, s.Name))
                    .ToList();
                var suggestion = SupplierInvoiceOcrLogic.Parse(
                    outcome.Text, suppliers);

                var filled = new List<string>();
                var extraWarnings = new List<string>();
                if (outcome.Success)
                    ApplyOcrSuggestion(suggestion, filled, extraWarnings);

                var lines = new List<string>();
                if (!string.IsNullOrWhiteSpace(outcome.MessageArabic))
                    lines.Add(outcome.MessageArabic);
                if (outcome.Success)
                {
                    lines.Add(filled.Count > 0
                        ? "عُبّئت الاقتراحات التالية في النموذج: " + string.Join("؛ ", filled) + "."
                        : "قُرئ نص من الصورة لكن لم تُعبَّأ خانات مؤكدة؛ راجع النص المقروء أسفل وأدخل البيانات يدويًا.");
                    lines.AddRange(suggestion.Warnings.Select(w => "⚠ " + w));
                    lines.AddRange(extraWarnings.Select(w => "⚠ " + w));
                }
                lines.Add("راجع كل خانة وقارنها بصورة الفاتورة المرفقة، ثم اضغط «حفظ الفاتورة». لم يُحفظ أي شيء تلقائيًا.");
                OcrReviewText.Text = string.Join("\n", lines);
                OcrRawTextBox.Text = outcome.Text;
                OcrReviewBorder.Visibility = Visibility.Visible;
                OcrReviewBorder.BringIntoView();
            }
            finally
            {
                _ocrBusy = false;
                OcrInvoiceButton.IsEnabled = true;
                OcrCurrentInvoiceButton.SetCurrentValue(
                    IsEnabledProperty, IsEditable);
            }
        }

        private void ApplyOcrSuggestion(
            OcrInvoiceSuggestion suggestion,
            List<string> filled,
            List<string> extraWarnings)
        {
            var invoice = SelectedPurchaseInvoice;

            if (suggestion.MatchedSupplierId.HasValue)
            {
                invoice.SupplierOrContractorId = suggestion.MatchedSupplierId.Value;
                filled.Add($"المورد «{suggestion.MatchedSupplierName}»");
            }
            if (suggestion.InvoiceDate.HasValue)
            {
                invoice.InvoiceDate = suggestion.InvoiceDate.Value;
                filled.Add($"التاريخ {suggestion.InvoiceDate.Value:yyyy-MM-dd}");
            }
            if (!string.IsNullOrWhiteSpace(suggestion.SupplierInvoiceNumber))
            {
                string noteLine =
                    $"رقم فاتورة المورد (من قراءة الصورة): {suggestion.SupplierInvoiceNumber}";
                if (string.IsNullOrWhiteSpace(invoice.Notes))
                    invoice.Notes = noteLine;
                else if (!invoice.Notes.Contains(noteLine))
                    invoice.Notes = invoice.Notes.TrimEnd() + "\n" + noteLine;
                filled.Add("رقم فاتورة المورد في الملاحظات (رقم الفاتورة الداخلي لم يتغير)");
            }

            var itemsToAdd = suggestion.Items.ToList();
            if (itemsToAdd.Count == 0 && suggestion.TotalAmount.HasValue
                && suggestion.TotalAmount.Value > 0)
            {
                itemsToAdd.Add(new OcrItemSuggestion
                {
                    Description = "بنود فاتورة المورد — راجع الوصف والتفصيل",
                    Quantity = 1m,
                    UnitPrice = suggestion.TotalAmount.Value,
                    LineTotal = suggestion.TotalAmount.Value,
                    Uncertain = true
                });
                extraWarnings.Add(
                    "لم تُقرأ بنود، فأضفنا بندًا واحدًا بإجمالي الفاتورة المقروء حتى لا يضيع المبلغ — فصّله أو صحّح وصفه قبل الحفظ.");
            }

            if (itemsToAdd.Count > 0)
            {
                if (invoice.Items is not ObservableCollection<PurchaseInvoiceItem> obs)
                {
                    obs = new ObservableCollection<PurchaseInvoiceItem>(
                        invoice.Items ?? new List<PurchaseInvoiceItem>());
                    invoice.Items = obs;
                }
                bool hasPersisted = obs.Any(i => i.ID > 0);
                if (!hasPersisted)
                {
                    foreach (var old in obs.ToList())
                        old.PropertyChanged -= PurchaseInvoiceItem_PropertyChanged;
                    obs.Clear();
                }
                else
                {
                    extraWarnings.Add(
                        "أُضيفت البنود المقترحة أسفل بنود الفاتورة المحفوظة الحالية ولم يُحذف منها شيء — احذف المكرر/القديم بنفسك قبل الحفظ.");
                }
                foreach (var s in itemsToAdd)
                {
                    decimal? qty = s.Quantity;
                    decimal? price = s.UnitPrice;
                    if ((!qty.HasValue || !price.HasValue)
                        && s.LineTotal.HasValue && s.LineTotal.Value > 0)
                    {
                        qty = 1m;
                        price = s.LineTotal.Value;
                    }
                    var item = new PurchaseInvoiceItem
                    {
                        PurchaseInvoiceId = invoice.ID,
                        ItemDescription = s.Description.Length > 255
                            ? s.Description.Substring(0, 255)
                            : s.Description,
                        Unit = s.Unit,
                        Quantity = qty,
                        UnitPrice = price
                    };
                    item.PropertyChanged += PurchaseInvoiceItem_PropertyChanged;
                    obs.Add(item);
                }
                filled.Add($"{itemsToAdd.Count} بندًا مقترحًا");
            }

            CalculateTotalAmount();
            if (suggestion.TotalAmount.HasValue)
                filled.Add($"إجمالي مقروء {suggestion.TotalAmount.Value:N2} (إجمالي النموذج محسوب من البنود: {invoice.TotalAmount:N2})");
            _dirty.MarkDirty();
            OnPropertyChanged(nameof(SelectedPurchaseInvoice));
        }

        private void ViewImage_Click(object sender, RoutedEventArgs e)
        {
            // المرفق يُحمَّل لفاتورة واحدة عند عرضه فقط (بند 20) —
            // قائمة الفواتير لا تسحب أي BLOB.
            if (SelectedPurchaseInvoice != null
                && (SelectedPurchaseInvoice.AttachmentData == null
                    || SelectedPurchaseInvoice.AttachmentData.Length == 0)
                && SelectedPurchaseInvoice.ID > 0
                && !string.IsNullOrWhiteSpace(SelectedPurchaseInvoice.AttachmentFilename))
            {
                var attachment = _context.PurchaseInvoices
                    .AsNoTracking()
                    .Where(pi => pi.ID == SelectedPurchaseInvoice.ID)
                    .Select(pi => new { pi.AttachmentData, pi.AttachmentType, pi.AttachmentFilename })
                    .FirstOrDefault();
                if (attachment != null)
                {
                    SelectedPurchaseInvoice.AttachmentData = attachment.AttachmentData;
                    SelectedPurchaseInvoice.AttachmentType = attachment.AttachmentType;
                    SelectedPurchaseInvoice.AttachmentFilename = attachment.AttachmentFilename;
                }
            }

            if (SelectedPurchaseInvoice?.AttachmentData == null || SelectedPurchaseInvoice.AttachmentData.Length == 0)
            {
                MessageBox.Show("لا يوجد ملف مرفق.", "معلومات", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                string tempPath = Path.Combine(Path.GetTempPath(), Path.GetFileName(SelectedPurchaseInvoice.AttachmentFilename ?? "tempfile"));
                File.WriteAllBytes(tempPath, SelectedPurchaseInvoice.AttachmentData);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tempPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"فشل عرض الملف:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AddItemButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPurchaseInvoice == null)
            {
                MessageBox.Show("يرجى تحديد أو إنشاء فاتورة أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!IsEditable)
            {
                MessageBox.Show("يرجى الدخول في وضع التعديل أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (SelectedPurchaseInvoice.Items is not ObservableCollection<PurchaseInvoiceItem> obs)
            {
                obs = new ObservableCollection<PurchaseInvoiceItem>(SelectedPurchaseInvoice.Items ?? new List<PurchaseInvoiceItem>());
                SelectedPurchaseInvoice.Items = obs;
            }

            var newItem = new PurchaseInvoiceItem
            {
                PurchaseInvoiceId = SelectedPurchaseInvoice.ID
            };

            obs.Add(newItem);
            newItem.PropertyChanged += PurchaseInvoiceItem_PropertyChanged;
            _dirty.MarkDirty();
            CalculateTotalAmount();
        }

        private void DeleteInvoiceItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.DataContext is not PurchaseInvoiceItem item) return;

            if (SelectedPurchaseInvoice?.Items is ObservableCollection<PurchaseInvoiceItem> obs)
            {
                if (item.ID > 0)
                {
                    _context.Entry(item).State = EntityState.Deleted;
                }

                obs.Remove(item);
                item.PropertyChanged -= PurchaseInvoiceItem_PropertyChanged;
                _dirty.MarkDirty();
                CalculateTotalAmount();
            }
        }

        private void ImportFromExcelButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPurchaseInvoice == null)
            {
                MessageBox.Show("يرجى تحديد أو إنشاء فاتورة أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!IsEditable)
            {
                MessageBox.Show("يرجى الدخول في وضع التعديل أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var ofd = new OpenFileDialog
            {
                Filter = "Excel files (*.xlsx)|*.xlsx",
                Title = "اختر ملف Excel لاستيراد البنود"
            };

            if (ofd.ShowDialog() != true) return;

            try
            {
                using var workbook = new XLWorkbook(ofd.FileName);
                var worksheet = workbook.Worksheet(1);

                if (SelectedPurchaseInvoice.Items is not ObservableCollection<PurchaseInvoiceItem> obs)
                {
                    obs = new ObservableCollection<PurchaseInvoiceItem>(SelectedPurchaseInvoice.Items ?? new List<PurchaseInvoiceItem>());
                    SelectedPurchaseInvoice.Items = obs;
                }

                int rowCount = 0;
                int startRow = 2; // افتراض أن البيانات تبدأ من الصف الثاني (الصف الأول للعناوين)

                var lastRowUsed = worksheet.LastRowUsed();
                if (lastRowUsed == null)
                {
                    MessageBox.Show("ملف Excel فارغ.", "استيراد", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                for (int row = startRow; row <= lastRowUsed.RowNumber(); row++)
                {
                    try
                    {
                        var generalItem = worksheet.Cell(row, 1).GetString();
                        var description = worksheet.Cell(row, 2).GetString();
                        var unit = worksheet.Cell(row, 3).GetString();

                        decimal quantity = 0;
                        if (worksheet.Cell(row, 4).TryGetValue(out decimal qtyValue))
                            quantity = qtyValue;

                        decimal unitPrice = 0;
                        if (worksheet.Cell(row, 5).TryGetValue(out decimal priceValue))
                            unitPrice = priceValue;

                        if (string.IsNullOrWhiteSpace(generalItem) && quantity == 0 && unitPrice == 0)
                            continue;

                        var newItem = new PurchaseInvoiceItem
                        {
                            PurchaseInvoiceId = SelectedPurchaseInvoice.ID,
                            GeneralItem = generalItem,
                            ItemDescription = description,
                            Unit = unit,
                            Quantity = quantity,
                            UnitPrice = unitPrice
                        };

                        obs.Add(newItem);
                        newItem.PropertyChanged += PurchaseInvoiceItem_PropertyChanged;
                        rowCount++;
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"خطأ في الصف {row}: {ex.Message}");
                    }
                }

                CalculateTotalAmount();
                MessageBox.Show($"تم استيراد {rowCount} بند بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"فشل استيراد ملف Excel:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PurchaseInvoiceItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            _dirty.MarkDirty();
            if (e.PropertyName is nameof(PurchaseInvoiceItem.Quantity) or nameof(PurchaseInvoiceItem.UnitPrice))
            {
                CalculateTotalAmount();
            }
            if (sender is PurchaseInvoiceItem item
                && e.PropertyName is nameof(PurchaseInvoiceItem.GeneralItem)
                    or nameof(PurchaseInvoiceItem.UnitPrice))
            {
                EvaluatePriceBookSuggestion(item);
            }
        }

        private void InvoiceItemsDataGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            // الوصف/الوحدة لا يُشعران PropertyChanged؛ التقييم بعد
            // اعتماد قيمة الخلية حتى يقرأ القيم النهائية.
            if (e.Row.Item is PurchaseInvoiceItem item)
                Dispatcher.BeginInvoke(new Action(() => EvaluatePriceBookSuggestion(item)));
        }

        // ───────────────────────────────────────────────
        //  دفتر الأسعار يغذي الفواتير (بند 21)
        // ───────────────────────────────────────────────

        /// <summary>
        /// اقتراح سعر دفتر الأسعار لبند فاتورة قيد الإدخال. لا يُكتب
        /// أي سعر صامتًا: الشريط يعرض البند والسعر والوحدة وحالة
        /// السعر، والتطبيق بنقرة التأكيد فقط. بند له سعر مدخل لا
        /// يُقترح عليه حتى لا يُستبدل إدخال المستخدم.
        /// </summary>
        private void EvaluatePriceBookSuggestion(PurchaseInvoiceItem? item)
        {
            if (!IsEditable || item == null || item.UnitPrice > 0
                || _pendingBookUpdates.Count > 0)
            {
                if (_pendingBookUpdates.Count == 0)
                    HidePriceSuggestion();
                return;
            }

            PriceBookService.PriceBookItem? match;
            try
            {
                match = PriceBookInvoiceLogic.Match(
                    PriceBook.GetAll(), item.GeneralItem, item.ItemDescription, item.Unit);
            }
            catch (Exception ex)
            {
                App.LogException(ex, "PriceBookInvoiceSuggestion");
                HidePriceSuggestion();
                return;
            }

            if (match == null || match.LastPrice <= 0
                || _dismissedSuggestionKey == SuggestionKey(item, match))
            {
                HidePriceSuggestion();
                return;
            }

            _suggestedItem = item;
            _suggestedBookItem = match;
            string unit = string.IsNullOrWhiteSpace(match.UnitAr) ? "وحدة" : match.UnitAr;
            string freshness = match.IsSeed
                ? "سعر إرشادي أولي لم يؤكد بفاتورة بعد"
                : $"آخر سعر مؤكد بتاريخ {match.UpdatedAt:yyyy-MM-dd}";
            PriceSuggestionText.Text =
                $"سعر دفتر الأسعار لبند «{match.NameAr}»: {match.LastPrice:N2} ج/{unit} ({freshness}). " +
                "استخدامه سعرًا لهذا البند؟ لن يتغير شيء إلا بنقرة التأكيد.";
            ApplyPriceSuggestionButton.Content = "استخدام سعر الدفتر";
            PriceSuggestionBorder.Visibility = Visibility.Visible;
        }

        private static string SuggestionKey(
            PurchaseInvoiceItem item, PriceBookService.PriceBookItem bookItem) =>
            $"{item.GetHashCode()}:{bookItem.Key}";

        /// <summary>
        /// بعد حفظ فاتورة: اقتراح تحديث دفتر الأسعار من بنودها إن
        /// كانت هذه الفاتورة هي آخر فاتورة مطابقة لكل بند. فشل
        /// الاقتراح لا يمس حفظ الفاتورة الذي تم.
        /// </summary>
        private void PreparePriceBookUpdateSuggestions(
            int invoiceId, List<PurchaseInvoiceItem> savedItems)
        {
            _pendingBookUpdates = new List<PriceBookUpdateSuggestion>();
            if (!PermissionService.CanCurrentUser(AppPermission.Edit))
                return;
            try
            {
                var bookItems = PriceBook.GetAll();
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in savedItems)
                {
                    var match = PriceBookInvoiceLogic.Match(
                        bookItems, item.GeneralItem, item.ItemDescription, item.Unit);
                    if (match == null || !keys.Add(match.Key))
                        continue;
                    var suggestion = PriceBookInvoiceLogic.SuggestUpdateFromLastInvoice(
                        _context, match);
                    if (suggestion != null && suggestion.InvoiceId == invoiceId)
                        _pendingBookUpdates.Add(suggestion);
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "PriceBookUpdateSuggestion");
                _pendingBookUpdates.Clear();
            }
        }

        private void ShowPendingPriceBookUpdates()
        {
            if (_pendingBookUpdates.Count == 0)
                return;
            _suggestedItem = null;
            _suggestedBookItem = null;
            var lines = _pendingBookUpdates.Take(3).Select(u =>
            {
                string unit = string.IsNullOrWhiteSpace(u.UnitAr) ? "وحدة" : u.UnitAr;
                string current = u.CurrentIsSeed
                    ? $"الإرشادي {u.CurrentBookPrice:N2} ج/{unit}"
                    : $"{u.CurrentBookPrice:N2} ج/{unit}";
                return $"«{u.NameAr}»: {current} ← {u.InvoicePrice:N2} ج/{unit} " +
                       $"من فاتورة {u.InvoiceNumber} بتاريخ {u.InvoiceDate:yyyy-MM-dd}" +
                       (string.IsNullOrWhiteSpace(u.SupplierName) ? "" : $" ({u.SupplierName})");
            });
            string text = "تحديث دفتر الأسعار من آخر فاتورة مطابقة؟\n"
                + string.Join("\n", lines);
            if (_pendingBookUpdates.Count > 3)
                text += $"\nو{_pendingBookUpdates.Count - 3} بند آخر.";
            text += "\nلن يتحدث الدفتر إلا بنقرة التأكيد.";
            PriceSuggestionText.Text = text;
            ApplyPriceSuggestionButton.Content = _pendingBookUpdates.Count == 1
                ? "تحديث سعر الدفتر"
                : $"تحديث {_pendingBookUpdates.Count} أسعار";
            PriceSuggestionBorder.Visibility = Visibility.Visible;
        }

        private void ApplyPriceSuggestion_Click(object sender, RoutedEventArgs e)
        {
            // تحديث الدفتر من فاتورة محفوظة
            if (_pendingBookUpdates.Count > 0)
            {
                if (!PermissionService.RequireOrWarn(AppPermission.Edit, this))
                    return;
                int updated = 0;
                foreach (var suggestion in _pendingBookUpdates)
                {
                    if (PriceBook.SetPrice(suggestion.Key,
                            (double)suggestion.InvoicePrice,
                            suggestion.NameAr, suggestion.UnitAr,
                            suggestion.SourceText))
                        updated++;
                }
                _pendingBookUpdates.Clear();
                HidePriceSuggestion();
                if (updated > 0)
                    MessageBox.Show(
                        $"تم تحديث {updated} سعر في دفتر الأسعار من آخر فاتورة مطابقة.",
                        "دفتر الأسعار", MessageBoxButton.OK, MessageBoxImage.Information);
                else
                    MessageBox.Show(
                        "لم يُحفظ تحديث دفتر الأسعار. تحقق من صلاحية التعديل ومن إمكانية الكتابة في مجلد بيانات البرنامج، ثم أعد المحاولة.",
                        "دفتر الأسعار", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // تطبيق سعر الدفتر على بند قيد الإدخال
            if (!IsEditable || _suggestedItem == null || _suggestedBookItem == null)
                return;
            _suggestedItem.UnitPrice = (decimal)_suggestedBookItem.LastPrice;
            _dirty.MarkDirty();
            CalculateTotalAmount();
            HidePriceSuggestion();
        }

        private void DismissPriceSuggestion_Click(object sender, RoutedEventArgs e)
        {
            if (_suggestedItem != null && _suggestedBookItem != null)
                _dismissedSuggestionKey = SuggestionKey(_suggestedItem, _suggestedBookItem);
            _pendingBookUpdates.Clear();
            HidePriceSuggestion();
        }

        private void HidePriceSuggestion()
        {
            if (PriceSuggestionBorder != null)
                PriceSuggestionBorder.Visibility = Visibility.Collapsed;
            _suggestedItem = null;
            _suggestedBookItem = null;
        }

        private void CalculateTotalButton_Click(object sender, RoutedEventArgs e)
        {
            CalculateTotalAmount();
        }

        private void CalculateTotalAmount()
        {
            if (SelectedPurchaseInvoice?.Items != null)
            {
                decimal total = SelectedPurchaseInvoice.Items
                    .Sum(i => (i.Quantity ?? 0m) * (i.UnitPrice ?? 0m));

                SelectedPurchaseInvoice.TotalAmount = total;
                OnPropertyChanged(nameof(SelectedPurchaseInvoice));
            }
        }

        private string GenerateInvoiceNumber()
        {
            // أكبر لاحقة رقمية بين كل أرقام PI- (لا آخر فاتورة فقط،
            // حتى لا يتكرر الرقم بعد حذف أو إدخال يدوي)
            int num = 0;
            foreach (var number in _context.PurchaseInvoices
                         .Where(p => p.InvoiceNumber.StartsWith("PI-"))
                         .Select(p => p.InvoiceNumber)
                         .ToList())
            {
                if (int.TryParse(number.Substring(3), out int parsed) && parsed > num)
                    num = parsed;
            }

            return $"PI-{num + 1}";
        }


        private bool _invoiceExportBusy;

        /// <summary>
        /// لقطة الفاتورة الحالية للتصدير/الطباعة، أو null بعد رسالة عربية.
        /// تعديلات غير محفوظة لا تخرج صامتة: تأكيد صريح أن الملف يعكس
        /// الشاشة الحالية لا المحفوظ في قاعدة البيانات.
        /// </summary>
        private ReportDocument? BuildSelectedInvoiceDocument()
        {
            if (SelectedPurchaseInvoice == null ||
                (SelectedPurchaseInvoice.ID == 0 && !IsEditable))
            {
                MessageBox.Show("اختر فاتورة شراء أولاً من القائمة.", "تصدير الفاتورة",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            if (!IsEditable)
                LoadSelectedInvoiceItems(SelectedPurchaseInvoice);
            bool unsaved = IsEditable || SelectedPurchaseInvoice.ID == 0;
            if (unsaved && !SimpleAccountingAppNew.Services.SafeConfirm.Ask("هذه الفاتورة في وضع التحرير أو لم تُحفظ بعد.\n" + "الملف سيعكس البيانات الظاهرة على الشاشة الآن، وقد يختلف عن المحفوظ في قاعدة البيانات.\n\nمتابعة؟", "تعديلات غير محفوظة"))
                return null;

            string? supplierName = SelectedPurchaseInvoice.SupplierOrContractor?.Name
                ?? SuppliersList.FirstOrDefault(s => s.ID == SelectedPurchaseInvoice.SupplierOrContractorId)?.Name
                ?? (string.IsNullOrWhiteSpace(SupplierComboBox.Text) ? null : SupplierComboBox.Text.Trim());
            // بلا رجوع لنص القائمة: نصها اسم عرض مميز بالقطعة
            // والكود لا اسم العميل وحده
            string? clientName = SelectedPurchaseInvoice.Client?.OwnerName
                ?? ClientsList.FirstOrDefault(c => c.ID == SelectedPurchaseInvoice.ClientId)?.OwnerName;

            decimal? paidAmount = null;
            if (SelectedPurchaseInvoice.ID > 0)
            {
                try
                {
                    paidAmount = _context.SupplierPayments
                        .Where(sp => sp.PurchaseInvoiceId == SelectedPurchaseInvoice.ID)
                        .Sum(sp => (decimal?)sp.Amount) ?? 0m;
                }
                catch
                {
                    paidAmount = null; // حالة الدفع من IsPaid عند تعذر قراءة الدفعات
                }
            }

            return PurchaseInvoiceReportBuilder.Build(
                SelectedPurchaseInvoice, supplierName, clientName, paidAmount,
                DateTime.Now, CompanyInfoService.CompanyName,
                CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                App.CurrentUsername, unsaved);
        }

        private async void ExportInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (_invoiceExportBusy) return;
            var document = BuildSelectedInvoiceDocument();
            if (document == null) return;
            _invoiceExportBusy = true;
            try
            {
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document,
                    new[] { ExportFormat.Excel, ExportFormat.Html, ExportFormat.Pdf },
                    this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تصدير الفاتورة: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { _invoiceExportBusy = false; }
        }

        private void PrintInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (_invoiceExportBusy) return;
            var document = BuildSelectedInvoiceDocument();
            if (document == null) return;
            _invoiceExportBusy = true;
            try
            {
                // تعميم الطباعة: نفس مستند التصدير إلى نافذة
                // المعاينة/الطباعة الموحدة (معاينة، اختيار طابعة
                // ونسخ واتجاه، وحفظ PDF/HTML/Excel منها)، وسياق
                // تدقيق Print من المستند نفسه داخل المساعد.
                ReportPrintHelper.ShowPrintWindow(document, this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء طباعة الفاتورة: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { _invoiceExportBusy = false; }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            // عبر التنقل المركزي حتى يعترض حارس التغييرات قبل المغادرة
            WindowStateService.Navigate(this, new HomePage());
        }

        private async void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (!await UnsavedChangesGuard.ConfirmLeaveAsync(this))
                return;
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }
    }
    /// <summary>قرار الربط الخلفي لعقد النسبة/مشروع الموقع.</summary>
    internal enum AutoLinkDecision
    {
        /// <summary>رابط قائم يخص العميل الحالي: يبقى كما هو.</summary>
        KeepExisting,
        /// <summary>مرشح وحيد: يُربط تلقائيًا.</summary>
        Assign,
        /// <summary>أكثر من مرشح: يُسأل المستخدم بحوار اختيار.</summary>
        NeedChoice,
        /// <summary>لا مرشح: لا ربط (وأي رابط لا يخص العميل يُلغى بملاحظة).</summary>
        None
    }

    internal readonly record struct AutoLinkResult(AutoLinkDecision Decision, int? Id);

    /// <summary>
    /// منطق صفحة المشتريات النقي (بلا واجهة ولا قاعدة) لاختباره مباشرة:
    /// «مدفوعة» المحسوبة، تاريخ الاعتماد = تاريخ الفاتورة، وقرار
    /// الربط الخلفي وحيد/متعدد/منعدم.
    /// </summary>
    internal static class PurchaseInvoicePageLogic
    {
        /// <summary>
        /// مدفوعة للعرض: مجموع دفعات الموردين المرتبطة &gt;= الإجمالي
        /// والإجمالي &gt; 0. فاتورة «العميل دفع مباشرة» مسددة بتعريف
        /// حالتها حتى لو لم تُعتمد بعد (الاعتماد لاستحقاق الأتعاب لا
        /// لوقوع الدفع، ولا دفعات مكتب لها أصلًا)؛ و«سيدفع مباشرة»
        /// غير مدفوعة ما لم تغطها دفعات مرتبطة فعلًا. لا اعتماد على
        /// IsPaid اليدوي هنا إطلاقًا.
        /// </summary>
        public static bool ComputeIsPaid(
            PurchaseInvoicePayer payer, decimal totalAmount, decimal linkedPaymentsSum)
        {
            if (totalAmount <= 0m) return false;
            if (payer == PurchaseInvoicePayer.ClientDirectPaid) return true;
            return linkedPaymentsSum >= totalAmount;
        }

        /// <summary>
        /// تاريخ الاعتماد المحفوظ: تاريخ الفاتورة نفسه إن اعتُمدت،
        /// وnull إن لم تُعتمد. لا خانة اعتماد في الشاشة.
        /// </summary>
        public static DateTime? NormalizeApprovedAt(bool isApproved, DateTime invoiceDate)
            => isApproved ? invoiceDate : null;

        /// <summary>
        /// قرار ربط عقد/مشروع: رابط قائم يخص العميل الحالي يُحفظ كما
        /// هو مهما تعددت المرشحات (لا فكّ صامت لروابط قديمة)؛ بلا
        /// رابط صالح: وحيد يُربط، متعدد يُسأل، منعدم لا ربط.
        /// </summary>
        public static AutoLinkResult ResolveAutoLink(
            int? existingId, bool existingBelongsToClient,
            IReadOnlyCollection<int> candidateIds)
        {
            if (existingId.HasValue && existingBelongsToClient)
                return new AutoLinkResult(AutoLinkDecision.KeepExisting, existingId);
            return candidateIds.Count switch
            {
                0 => new AutoLinkResult(AutoLinkDecision.None, null),
                1 => new AutoLinkResult(AutoLinkDecision.Assign, candidateIds.First()),
                _ => new AutoLinkResult(AutoLinkDecision.NeedChoice, null)
            };
        }
    }

    /// <summary>
    /// بناء مستند فاتورة شراء واحدة لنواة التصدير الموحدة: الترويسة
    /// عنوان فقط (مع تاريخ الإصدار/المستخدم وسطر تواصل المكتب)،
    /// وبيانات الفاتورة مرة واحدة في جدول «بيانات الفاتورة» — لا
    /// تكرار جهة/فترة/فلاتر فوق الجدول في الطباعة والتصدير معًا
    /// (نفس المستند). بنود كاملة، مجموع فرعي بصيغة SUM حية في
    /// Excel، وسطر تسوية صريح إن اختلف مجموع البنود عن إجمالي الفاتورة
    /// (خصم/ضريبة/فرق) فلا يُخفى الفرق أبدًا، وحالة دفع من الدفعات
    /// المرتبطة فعليًا إن عُرفت وإلا من IsPaid.
    /// </summary>
    internal static class PurchaseInvoiceReportBuilder
    {
        /// <summary>إجمالي البند الفعلي: كمية×سعر إن وُجدا، وإلا الإجمالي المحفوظ.</summary>
        public static decimal EffectiveLineTotal(PurchaseInvoiceItem item)
            => item.Quantity.HasValue && item.UnitPrice.HasValue
                ? item.Quantity.Value * item.UnitPrice.Value
                : item.LineTotal;

        private static bool IsEmptyItem(PurchaseInvoiceItem item)
            => string.IsNullOrWhiteSpace(item.GeneralItem)
               && string.IsNullOrWhiteSpace(item.ItemDescription)
               && string.IsNullOrWhiteSpace(item.Unit)
               && !item.Quantity.HasValue && !item.UnitPrice.HasValue
               && item.LineTotal == 0m
               && string.IsNullOrWhiteSpace(item.Notes);

        public static string PaymentStatusText(PurchaseInvoice invoice, decimal? paidAmount)
        {
            string status;
            if (invoice.Payer == PurchaseInvoicePayer.ClientDirectPaid && invoice.TotalAmount > 0)
            {
                // مسددة بتعريف حالتها؛ لا دفعات مكتب مرتبطة بها أصلًا.
                status = "مدفوعة بالكامل (دفعها العميل مباشرة)";
            }
            else if (paidAmount.HasValue)
            {
                if (invoice.TotalAmount > 0 && paidAmount.Value >= invoice.TotalAmount)
                    status = "مدفوعة بالكامل";
                else if (paidAmount.Value > 0)
                    status = "مدفوعة جزئيًا";
                else
                    status = invoice.IsPaid ? "مدفوعة بالكامل (بلا دفعات مرتبطة)" : "غير مسددة";
            }
            else
            {
                status = invoice.IsPaid ? "مدفوعة بالكامل" : "غير مسددة";
            }
            if (invoice.IsDelayed && !status.StartsWith("مدفوعة بالكامل"))
                status += " — متأخرة أكثر من 30 يومًا";
            return status;
        }

        public static ReportDocument Build(
            PurchaseInvoice invoice, string? supplierName, string? clientName,
            decimal? paidAmount, DateTime issuedAt,
            string officeName, string? logoPath = null, string? userName = null,
            bool hasUnsavedChanges = false)
        {
            var items = (invoice.Items ?? new List<PurchaseInvoiceItem>())
                .Where(i => !IsEmptyItem(i)).ToList();
            decimal itemsSubtotal = items.Sum(EffectiveLineTotal);
            decimal reconciliation = invoice.TotalAmount - itemsSubtotal;
            bool hasReconciliation = Math.Abs(reconciliation) > 0.005m;
            string paymentStatus = PaymentStatusText(invoice, paidAmount);

            // لا أسطر بيانات في الترويسة: كلها في جدول «بيانات
            // الفاتورة» أدناه مرة واحدة. الاستثناء الوحيد تنبيه
            // التعديلات غير المحفوظة — معلومة غير مكررة يجب أن
            // تبقى ظاهرة أعلى المستند لا مدفونة في الملاحظات.
            var filters = new List<string>();
            if (hasUnsavedChanges)
                filters.Add("تنبيه: هذا الملف يعكس بيانات الشاشة وقت التصدير، وقد يشمل تعديلات غير محفوظة.");

            var metrics = new List<SummaryMetric>
            {
                new("رقم الفاتورة", ReportValue.FromText(invoice.InvoiceNumber)),
                new("تاريخ الفاتورة", ReportValue.FromDate(invoice.InvoiceDate)),
                new("المورد", ReportValue.FromText(supplierName)),
                new("العميل/المشروع", ReportValue.FromText(clientName)),
                new("حالة الدفع", ReportValue.FromText(paymentStatus)),
                // كانت في أسطر الترويسة فقط؛ تنتقل للجدول حتى لا
                // تُحذف معلومة غير مكررة مع إزالة التكرار.
                new("عدد البنود", ReportValue.FromNumber(items.Count)),
                new("مجموع البنود", ReportValue.FromMoney(itemsSubtotal)),
            };
            if (hasReconciliation)
                metrics.Add(new SummaryMetric(
                    "تسوية (إجمالي الفاتورة − مجموع البنود)",
                    ReportValue.FromMoney(reconciliation)));
            if (paidAmount.HasValue)
            {
                metrics.Add(new SummaryMetric("المدفوع من دفعات مرتبطة",
                    ReportValue.FromMoney(paidAmount.Value)));
                metrics.Add(new SummaryMetric("المتبقي",
                    ReportValue.FromMoney(Math.Max(0m, invoice.TotalAmount - paidAmount.Value))));
            }
            metrics.Add(new SummaryMetric("إجمالي الفاتورة",
                ReportValue.FromMoney(invoice.TotalAmount), SummaryEmphasis.Total));

            var table = new TableSection
            {
                Title = "بنود الفاتورة",
                SheetName = "فاتورة الشراء",
                EmptyText = "لا توجد بنود مسجلة في هذه الفاتورة — يظهر إجماليها كما هو مسجل دون تفاصيل بنود.",
                Columns = new List<ReportColumn>
                {
                    new("index", "م", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("generalItem", "البند العام", ReportValueKind.Text, 24),
                    new("description", "الوصف", ReportValueKind.Text, 40),
                    new("unit", "الوحدة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("quantity", "الكمية", ReportValueKind.Quantity, 14),
                    new("unitPrice", "سعر الوحدة", ReportValueKind.Money, 16),
                    new("lineTotal", "إجمالي البند", ReportValueKind.Money, 18, isSummable: true),
                    new("notes", "ملاحظات", ReportValueKind.Text, 26),
                }
            };
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromText(item.GeneralItem),
                    ReportValue.FromText(item.ItemDescription),
                    ReportValue.FromText(item.Unit),
                    item.Quantity.HasValue
                        ? ReportValue.FromQuantity(item.Quantity.Value) : ReportValue.Empty,
                    item.UnitPrice.HasValue
                        ? ReportValue.FromMoney(item.UnitPrice.Value) : ReportValue.Empty,
                    ReportValue.FromMoney(EffectiveLineTotal(item)),
                    ReportValue.FromText(item.Notes)));
            }
            if (items.Count > 0)
            {
                table.Rows.Add(ReportRow.Subtotal(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("مجموع البنود"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, // SUM حية في Excel
                    ReportValue.Empty));
                if (hasReconciliation)
                    table.Rows.Add(ReportRow.Reconciliation(
                        ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromText("تسوية: فرق إجمالي الفاتورة عن مجموع البنود (خصم/ضريبة/فرق مسجل)"),
                        ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.FromMoney(reconciliation),
                        ReportValue.Empty));
                // الإجمالي قيمة صريحة: مجموع البنود + التسوية = إجمالي الفاتورة
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("إجمالي الفاتورة"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromMoney(invoice.TotalAmount),
                    ReportValue.Empty));
            }
            else
            {
                table.Rows.Add(ReportRow.Note(
                    "لا توجد بنود مسجلة في هذه الفاتورة — الإجمالي التالي كما هو مسجل في الفاتورة دون تفاصيل بنود."));
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("إجمالي الفاتورة (بلا بنود)"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromMoney(invoice.TotalAmount),
                    ReportValue.Empty));
            }

            var sections = new List<ReportSection>
            {
                new SummarySection
                {
                    Title = "بيانات الفاتورة", SheetName = "فاتورة الشراء",
                    Metrics = metrics
                },
                table
            };
            var notes = new List<string>();
            if (!string.IsNullOrWhiteSpace(invoice.Notes))
                notes.Add("ملاحظات الفاتورة: " + invoice.Notes.Trim());
            if (!string.IsNullOrWhiteSpace(invoice.AttachmentFilename))
                notes.Add($"يوجد مرفق مسجل للفاتورة: {invoice.AttachmentFilename} (المرفق نفسه لا يُضمَّن في هذا التصدير).");
            if (notes.Count > 0)
                sections.Add(new TextSection
                {
                    Title = "ملاحظات", SheetName = "فاتورة الشراء",
                    Paragraphs = notes
                });

            return new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName,
                    LogoPath = logoPath,
                    ReportType = "فاتورة_شراء",
                    Title = $"فاتورة شراء {invoice.InvoiceNumber}",
                    // EntityName/PeriodText تُرسمان سطرَي «الجهة/الفترة»
                    // في كل المخرجات وتكرران جدول البيانات، فلا
                    // تُعبَّآن. EntityCode وحده لا يُرسم في أي كاتب
                    // (يُعرض ملحقًا باسم الجهة فقط) ويبقى مرجعًا
                    // لسياق التدقيق. تاريخ الإصدار/المستخدم يبقيان
                    // في الترويسة لأنهما ليسا في الجدول.
                    EntityCode = invoice.InvoiceNumber,
                    AppliedFilters = filters,
                    IssuedAt = issuedAt,
                    UserName = userName
                },
                Sections = sections
            };
        }
    }

}
