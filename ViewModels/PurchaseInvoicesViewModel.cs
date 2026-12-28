using System.Collections.ObjectModel;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.ViewModels
{
    /// <summary>خيار «من يدفع للمورد» في قائمة فاتورة الشراء.</summary>
    public sealed class PurchaseInvoicePayerOption
    {
        public PurchaseInvoicePayerOption(
            PurchaseInvoicePayer value, string display)
        {
            Value = value;
            Display = display;
        }

        public PurchaseInvoicePayer Value { get; }
        public string Display { get; }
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
    /// نموذج عرض شاشة فواتير الشراء (موجة الشاشات الكبيرة
    /// 2026-12-26): حالة الشاشة القابلة للاختبار هنا —
    /// الفواتير المحملة كلها والمعروضة بعد بحث القائمة،
    /// قوائم الموردين والعملاء وخيارات الدافع وبنود الأتعاب،
    /// وأعلام حالة التحكم (تحرير/حفظ/إلغاء/تعديل/حذف) —
    /// بينما الاستعلامات والحفظ والحوارات والطباعة في
    /// المضيف وحده. الفاتورة المحددة نفسها تبقى في المضيف
    /// لأن تحديدها له آثار جانبية عرضية (تحميل بنودها كسولًا،
    /// الاشتراك في تغيّر بنودها، تحديث خيارات الأتعاب وحالة
    /// التحكم) لا تخص نموذج العرض. لا اعتماد على واجهة ولا
    /// قاعدة بيانات، وحقول البحث من PurchaseInvoicesPageLogic
    /// النقي كما كانت، فلا يتغير أي رقم ولا سلوك.
    /// </summary>
    public sealed class PurchaseInvoicesViewModel : ViewModelBase
    {
        private ObservableCollection<PurchaseInvoice>
            _purchaseInvoices = new();
        /// <summary>الفواتير المعروضة بعد فلترة خانة البحث.</summary>
        public ObservableCollection<PurchaseInvoice> PurchaseInvoices
        {
            get => _purchaseInvoices;
            set => SetProperty(ref _purchaseInvoices, value);
        }

        /// <summary>
        /// كل الفواتير المحملة؛ المعروضة هي المفلترة بخانة
        /// البحث (بند 11). البحث عرض فقط — لا يمس البيانات
        /// ولا الإجماليات.
        /// </summary>
        public List<PurchaseInvoice> AllPurchaseInvoices { get; } =
            new();

        private ObservableCollection<SupplierOrContractor>
            _suppliersList = new();
        public ObservableCollection<SupplierOrContractor> SuppliersList
        {
            get => _suppliersList;
            set => SetProperty(ref _suppliersList, value);
        }

        private ObservableCollection<Client> _clientsList = new();
        public ObservableCollection<Client> ClientsList
        {
            get => _clientsList;
            set => SetProperty(ref _clientsList, value);
        }

        private ObservableCollection<PurchaseInvoicePayerOption>
            _payerOptions = new()
            {
                new(PurchaseInvoicePayer.Office,
                    "المكتب يدفع للمورد (تكلفة ومديونية/خزينة المكتب)"),
                new(PurchaseInvoicePayer.ClientDirectPaid,
                    "العميل دفع للمورد مباشرة (مسددة — لا خزينة ولا مديونية مكتب)"),
                new(PurchaseInvoicePayer.ClientDirectPayable,
                    "العميل سيدفع للمورد مباشرة (غير مسددة — ليست مديونية على المكتب)")
            };
        public ObservableCollection<PurchaseInvoicePayerOption>
            PayerOptions
        {
            get => _payerOptions;
            set => SetProperty(ref _payerOptions, value);
        }

        private ObservableCollection<FeeItemOption>
            _feeItemOptions = new();
        public ObservableCollection<FeeItemOption> FeeItemOptions
        {
            get => _feeItemOptions;
            set => SetProperty(ref _feeItemOptions, value);
        }

        private bool _isEditable;
        public bool IsEditable
        {
            get => _isEditable;
            set => SetProperty(ref _isEditable, value);
        }

        private bool _isSavable;
        public bool IsSavable
        {
            get => _isSavable;
            set => SetProperty(ref _isSavable, value);
        }

        private bool _isCancellable;
        public bool IsCancellable
        {
            get => _isCancellable;
            set => SetProperty(ref _isCancellable, value);
        }

        private bool _isEditEnabled;
        public bool IsEditEnabled
        {
            get => _isEditEnabled;
            set => SetProperty(ref _isEditEnabled, value);
        }

        private bool _isDeleteEnabled;
        public bool IsDeleteEnabled
        {
            get => _isDeleteEnabled;
            set => SetProperty(ref _isDeleteEnabled, value);
        }

        /// <summary>
        /// فلترة قائمة الفواتير بخانة البحث (بند 11) بنفس
        /// مطابقة البحث الشامل وحقول البحث الأصلية، وتحديث
        /// المعروضة في مكانها حتى لا ينكسر ربط الجدول. يعيد
        /// المفلترة ليحفظ المضيف تحديد الفاتورة الظاهرة أو
        /// يمسح تفاصيل من خرجت من النتائج كما كان.
        /// </summary>
        public IReadOnlyList<PurchaseInvoice> ApplyInvoiceSearch(
            string? query)
        {
            var filtered = AllPurchaseInvoices
                .Where(i => GlobalSearchService.MatchesListQuery(
                    PurchaseInvoicesPageLogic.InvoiceSearchFields(i),
                    query))
                .ToList();
            PurchaseInvoices.Clear();
            foreach (var invoice in filtered)
                PurchaseInvoices.Add(invoice);
            return filtered;
        }
    }
}
