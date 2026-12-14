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
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Windows.Data;
using System.Data;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    public partial class PurchaseInvoicesPage : Window, INotifyPropertyChanged
    {
        private static readonly AppDbContext _context = new();
        private ObservableCollection<PurchaseInvoice> _purchaseInvoices = new();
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
        private ObservableCollection<SupervisionContractOption> _supervisionContractOptions = new();
        private ObservableCollection<SiteProjectOption> _siteProjectOptions = new();
        private bool _isAddingNewInvoice = false;
        private bool _isEditMode = false;
        private bool _refreshingSupervisionOptions = false;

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

        /// <summary>العقد والمشروع قابلان للاختيار فقط أثناء تحرير فاتورة دفع مباشر.</summary>
        public bool IsClientDirectEditable =>
            IsEditable && SelectedPurchaseInvoice?.Payer != PurchaseInvoicePayer.Office;

        /// <summary>
        /// حالة السداد يدوية في فواتير المكتب فقط؛ في الدفع المباشر تشتق من
        /// حالة الدافع نفسها حتى لا تتناقض «دفع العميل» مع «غير مدفوعة».
        /// </summary>
        public bool IsPaidEditable =>
            IsEditable && SelectedPurchaseInvoice?.Payer == PurchaseInvoicePayer.Office;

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
                    OnPropertyChanged();
                    SubscribeToItems(_selectedPurchaseInvoice);
                    RefreshSupervisionOptions();
                    NotifyPayerDependentStates();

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

        public ObservableCollection<SupervisionContractOption> SupervisionContractOptions
        {
            get => _supervisionContractOptions;
            set { _supervisionContractOptions = value; OnPropertyChanged(); }
        }

        public ObservableCollection<SiteProjectOption> SiteProjectOptions
        {
            get => _siteProjectOptions;
            set { _siteProjectOptions = value; OnPropertyChanged(); }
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
        /// </summary>
        public PurchaseInvoicesPage(int? preselectedClientId = null, bool clientDirect = false)
        {
            InitializeComponent();
            DataContext = this;
            LoadData();
            UpdateControlStates(false);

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
            }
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

        public sealed class SupervisionContractOption
        {
            public SupervisionContractOption(int? id, string display)
            {
                Id = id;
                Display = display;
            }

            public int? Id { get; }
            public string Display { get; }
        }

        public sealed class SiteProjectOption
        {
            public SiteProjectOption(int? id, string display)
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
            RefreshSupervisionOptions();
        }

        private void LoadPurchaseInvoices()
        {
            PurchaseInvoices.Clear();

            var invoices = _context.PurchaseInvoices
                .Include(pi => pi.SupplierOrContractor)
                .Include(pi => pi.Client)
                .Include(pi => pi.Items)
                .AsNoTracking()
                .ToList();

            foreach (var invoice in invoices)
            {
                if (invoice.Items == null)
                {
                    invoice.Items = new ObservableCollection<PurchaseInvoiceItem>();
                }
                else if (invoice.Items is not ObservableCollection<PurchaseInvoiceItem>)
                {
                    invoice.Items = new ObservableCollection<PurchaseInvoiceItem>(invoice.Items);
                }

                PurchaseInvoices.Add(invoice);
                SubscribeToItems(invoice);
            }
        }

        private void LoadSuppliers()
        {
            SuppliersList.Clear();
            var suppliers = _context.SuppliersOrContractors.OrderBy(s => s.Name).ToList();
            foreach (var supplier in suppliers)
            {
                SuppliersList.Add(supplier);
            }
        }

        private void LoadClients()
        {
            ClientsList.Clear();
            var clients = _context.Clients.OrderBy(c => c.OwnerName).ToList();
            foreach (var client in clients)
            {
                ClientsList.Add(client);
            }
        }

        private void NotifyPayerDependentStates()
        {
            OnPropertyChanged(nameof(IsClientDirectEditable));
            OnPropertyChanged(nameof(IsPaidEditable));
        }

        /// <summary>
        /// عقود النسبة ومشاريع الموقع الخاصة بعميل الفاتورة الحالي فقط.
        /// يُبقى العقد/المشروع الحالي ظاهرًا حتى لو أصبح غير متوافق بعد
        /// تغيير العميل أو نوع العقد، حتى يراه المستخدم ويصححه بدل أن
        /// يختفي الربط صامتًا؛ والتحقق عند الحفظ يمنع بقاء عدم التوافق.
        /// </summary>
        private void RefreshSupervisionOptions(int? clientIdOverride = null)
        {
            if (_refreshingSupervisionOptions) return;
            _refreshingSupervisionOptions = true;
            try
            {
                int? clientId = clientIdOverride ?? SelectedPurchaseInvoice?.ClientId;
                int? selectedContractId = SelectedPurchaseInvoice?.SupervisionContractId;
                int? selectedProjectId = SelectedPurchaseInvoice?.SiteProjectId;

                var contracts = _context.ProfessionalSupervisionContracts
                    .AsNoTracking()
                    .Where(c => (clientId.HasValue && c.ClientId == clientId.Value) ||
                                (selectedContractId.HasValue && c.ID == selectedContractId.Value))
                    .OrderByDescending(c => c.ContractDate)
                    .ThenByDescending(c => c.ID)
                    .ToList()
                    .Where(c => c.EffectiveKind == SupervisionContractKind.Percentage ||
                                c.ID == selectedContractId)
                    .ToList();

                var contractOptions = new ObservableCollection<SupervisionContractOption>
                {
                    new(null, "— بدون عقد نسبة —")
                };
                foreach (var contract in contracts)
                {
                    string number = string.IsNullOrWhiteSpace(contract.ContractNumber)
                        ? $"عقد #{contract.ID}"
                        : contract.ContractNumber.Trim();
                    string projectName = string.IsNullOrWhiteSpace(contract.ProjectName)
                        ? string.Empty
                        : $" — {contract.ProjectName.Trim()}";
                    string warning = contract.ClientId != clientId
                        ? " (لا يخص العميل الحالي)"
                        : contract.EffectiveKind != SupervisionContractKind.Percentage
                            ? " (ليس عقد نسبة)"
                            : string.Empty;
                    contractOptions.Add(new SupervisionContractOption(
                        contract.ID,
                        $"{number}{projectName} — {contract.FeesPercentage:0.####}%{warning}"));
                }
                SupervisionContractOptions = contractOptions;

                var projects = _context.SiteProjects
                    .AsNoTracking()
                    .Where(p => (clientId.HasValue && p.ClientId == clientId.Value) ||
                                (selectedProjectId.HasValue && p.Id == selectedProjectId.Value))
                    .OrderBy(p => p.ProjectName)
                    .ThenBy(p => p.Id)
                    .ToList();

                var projectOptions = new ObservableCollection<SiteProjectOption>
                {
                    new(null, "— بدون مشروع موقع —")
                };
                foreach (var project in projects)
                {
                    string code = string.IsNullOrWhiteSpace(project.ProjectCode)
                        ? $"مشروع #{project.Id}"
                        : project.ProjectCode.Trim();
                    string warning = project.ClientId != clientId
                        ? " (لا يخص العميل الحالي)"
                        : string.Empty;
                    projectOptions.Add(new SiteProjectOption(
                        project.Id,
                        $"{code} — {project.ProjectName}{warning}"));
                }
                SiteProjectOptions = projectOptions;

                // استبدال ItemsSource قد يدفع ComboBox لتصفير SelectedValue
                // لحظيًا؛ نعيد الربط الأصلي ثم ننبّه الربط لعرضه.
                if (SelectedPurchaseInvoice != null)
                {
                    SelectedPurchaseInvoice.SupervisionContractId = selectedContractId;
                    SelectedPurchaseInvoice.SiteProjectId = selectedProjectId;
                    OnPropertyChanged(nameof(SelectedPurchaseInvoice));
                }
            }
            finally
            {
                _refreshingSupervisionOptions = false;
            }
        }

        private void ClientComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            int? clientId = e.AddedItems.OfType<Client>().FirstOrDefault()?.ID
                ?? SelectedPurchaseInvoice?.ClientId;
            RefreshSupervisionOptions(clientId);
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
            }
            NotifyPayerDependentStates();
        }

        private void PurchaseInvoicesDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _isAddingNewInvoice = false;
            _isEditMode = false;
            UpdateControlStates(false);
        }

        private void AddNewInvoice_Click(object sender, RoutedEventArgs e)
        {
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

                _isAddingNewInvoice = false;
                _isEditMode = true;
                SelectedPurchaseInvoice = invoiceToEdit;
                UpdateControlStates(true);
            }
            else
            {
                MessageBox.Show("لا يمكن العثور على الفاتورة.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void DeleteInvoice_Click(object sender, RoutedEventArgs e)
        {
            // التحقق من الصلاحيات - فقط Admin و Accountant يمكنهم الحذف
            if (CurrentUser.LoggedInUser?.Role == UserRole.Viewer)
            {
                MessageBox.Show("ليس لديك صلاحية لحذف الفواتير. اتصل بالمسؤول.", "صلاحية غير كافية", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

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
            if (MessageBox.Show(deleteWarning,
                                "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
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
                MessageBox.Show($"حدث خطأ أثناء الحذف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void SaveInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPurchaseInvoice == null ||
                string.IsNullOrWhiteSpace(SelectedPurchaseInvoice.InvoiceNumber) ||
                SelectedPurchaseInvoice.SupplierOrContractorId == 0 ||
                SelectedPurchaseInvoice.InvoiceDate == default)
            {
                MessageBox.Show("رقم الفاتورة، المورد، والتاريخ مطلوبون.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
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
                return;
            }
            if (SelectedPurchaseInvoice.Items.Any(i => (i.Quantity ?? 0m) < 0m || (i.UnitPrice ?? 0m) < 0m))
            {
                MessageBox.Show("لا يمكن أن تكون الكمية أو سعر الوحدة بالسالب.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (SelectedPurchaseInvoice.TotalAmount < 0 ||
                (SelectedPurchaseInvoice.TotalAmount == 0 && !allowZeroClientDirectReturn))
            {
                MessageBox.Show("إجمالي الفاتورة يجب أن يكون أكبر من صفر.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string invoiceNumber = SelectedPurchaseInvoice.InvoiceNumber.Trim();
            if (_context.PurchaseInvoices.Any(pi => pi.ID != SelectedPurchaseInvoice.ID &&
                                                    pi.InvoiceNumber.Trim() == invoiceNumber))
            {
                MessageBox.Show($"رقم الفاتورة {invoiceNumber} مستخدم بالفعل في فاتورة أخرى.", "رقم مكرر", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SelectedPurchaseInvoice.InvoiceNumber = invoiceNumber;

            bool isClientDirect = SelectedPurchaseInvoice.Payer != PurchaseInvoicePayer.Office;
            bool savedApproved = SelectedPurchaseInvoice.IsApproved;
            decimal clientDirectFee = 0m;
            if (isClientDirect)
            {
                if (!SelectedPurchaseInvoice.ClientId.HasValue)
                {
                    MessageBox.Show("فاتورة الشراء التي يدفعها العميل مباشرة يجب أن ترتبط بعميل محدد.",
                        "عميل مطلوب", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (SelectedPurchaseInvoice.IsApproved &&
                    !SelectedPurchaseInvoice.SupervisionContractId.HasValue)
                {
                    MessageBox.Show("اعتماد فاتورة دفع مباشر يحتاج اختيار عقد إشراف بنسبة يخص العميل حتى تُحتسب الأتعاب المستحقة.",
                        "عقد نسبة مطلوب", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                SelectedPurchaseInvoice.IsPaid =
                    SelectedPurchaseInvoice.Payer == PurchaseInvoicePayer.ClientDirectPaid;
                if (!SelectedPurchaseInvoice.IsApproved)
                    SelectedPurchaseInvoice.ApprovedAt = null;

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
                        return;
                    }
                }

                // نفس الشراء قد يكون سُجّل مصروف مشروع ClientDirect من
                // إدارة الموقع؛ تسجيله فاتورة أيضًا قد يضاعف تكلفة المشروع
                // وأتعاب النسبة، لذلك لا يمر التطابق إلا بتأكيد صريح.
                DateTime invoiceDay = SelectedPurchaseInvoice.InvoiceDate.Date;
                DateTime nextDay = invoiceDay.AddDays(1);
                int clientId = SelectedPurchaseInvoice.ClientId.Value;
                int? siteProjectId = SelectedPurchaseInvoice.SiteProjectId;
                var duplicateExpenses = _context.SiteProjectExpenses
                    .AsNoTracking()
                    .Where(exp => exp.PaidBy == SiteExpensePaidBy.ClientDirect &&
                                  exp.ExpenseKind == SiteExpenseKind.ProjectCost &&
                                  exp.IncludeInFeeBase &&
                                  exp.Date >= invoiceDay && exp.Date < nextDay &&
                                  (siteProjectId.HasValue
                                      ? exp.SiteProjectId == siteProjectId.Value
                                      : exp.SiteProjectId.HasValue &&
                                        _context.SiteProjects.Any(p =>
                                            p.Id == exp.SiteProjectId.Value &&
                                            p.ClientId == clientId)))
                    .ToList()
                    // مطابقة المبلغ في الذاكرة: decimal يُخزن نصيًا في
                    // SQLite وتمثيله قد يختلف (100000 مقابل 100000.00).
                    .Where(exp => exp.Amount == SelectedPurchaseInvoice.TotalAmount)
                    .ToList();
                if (duplicateExpenses.Count > 0 &&
                    MessageBox.Show(
                        $"يوجد {duplicateExpenses.Count} مصروف مشروع مسجل كدفع عميل مباشر بنفس التاريخ والمبلغ" +
                        (siteProjectId.HasValue ? " والمشروع" : " ولعميل الفاتورة نفسه") +
                        $":\n{duplicateExpenses[0].Description} — {duplicateExpenses[0].Amount:N2} ج.م بتاريخ {duplicateExpenses[0].Date:dd/MM/yyyy}.\n\n" +
                        "إن كان هو نفس الشراء، فحفظ الفاتورة أيضًا قد يضاعف تكلفة المشروع وأتعاب النسبة. هل تؤكد أنه شراء مختلف وتريد الحفظ؟",
                        "احتمال ازدواج تسجيل", MessageBoxButton.YesNo, MessageBoxImage.Warning)
                    != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            int syncedPaymentClients = 0;
            using var transaction = _context.Database.BeginTransaction();
            try
            {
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
                    // التحويل من دفع مباشر إلى المكتب يصفّر الاستحقاق
                    // والمرآة أولًا، ثم يسير مسار Office التاريخي كما هو.
                    await new ClientDirectPurchaseService(_context)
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
                        string clientName = !string.IsNullOrWhiteSpace(ClientComboBox.Text) ? ClientComboBox.Text : "عميل";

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

                LoadPurchaseInvoices();
                ResetForm();

                string clientDirectMessage = !isClientDirect
                    ? string.Empty
                    : !savedApproved
                        ? "\nلم تُستحق أتعاب إشراف بعد لأن الفاتورة غير معتمدة."
                        : clientDirectFee > 0m
                            ? $"\nأتعاب إشراف مستحقة على العميل: {clientDirectFee:N2} ج.م فقط؛ لم يدخل مبلغ المشتريات خزينة المكتب ولم يُسجل مديونية مورد عليه."
                            : "\nصافي أتعاب الإشراف المستحقة صفر بعد التقريب/التسوية.";
                MessageBox.Show("تم حفظ الفاتورة بنجاح." + clientDirectMessage +
                    (syncedPaymentClients > 0
                        ? $"\nحُدّث عميل {syncedPaymentClients} دفعة مرتبطة ليطابق عميل الفاتورة."
                        : string.Empty),
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                transaction.Rollback();
                MessageBox.Show($"حدث خطأ أثناء الحفظ:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
            UnsubscribeFromItems(SelectedPurchaseInvoice);
            SelectedPurchaseInvoice = new PurchaseInvoice();
            _isAddingNewInvoice = false;
            _isEditMode = false;
            PurchaseInvoicesDataGrid.SelectedItem = null;
            UpdateControlStates(false);
            InvoiceImage.Source = null;
            InvoiceImage.Visibility = Visibility.Collapsed;
        }

        private void UpdateControlStates(bool isEditing)
        {
            IsEditable = isEditing;
            IsSavable = isEditing;
            IsCancellable = isEditing;
            IsEditEnabled = !isEditing && SelectedPurchaseInvoice?.ID > 0;
            IsDeleteEnabled = !isEditing && SelectedPurchaseInvoice?.ID > 0;
            NotifyPayerDependentStates();

            if (PurchaseInvoicesDataGrid != null)
                PurchaseInvoicesDataGrid.IsEnabled = !isEditing;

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

        private void ViewImage_Click(object sender, RoutedEventArgs e)
        {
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
            if (e.PropertyName is nameof(PurchaseInvoiceItem.Quantity) or nameof(PurchaseInvoiceItem.UnitPrice))
            {
                CalculateTotalAmount();
            }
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
            bool unsaved = IsEditable || SelectedPurchaseInvoice.ID == 0;
            if (unsaved && MessageBox.Show(
                    "هذه الفاتورة في وضع التحرير أو لم تُحفظ بعد.\n" +
                    "الملف سيعكس البيانات الظاهرة على الشاشة الآن، وقد يختلف عن المحفوظ في قاعدة البيانات.\n\nمتابعة؟",
                    "تعديلات غير محفوظة", MessageBoxButton.YesNo, MessageBoxImage.Warning)
                != MessageBoxResult.Yes)
                return null;

            string? supplierName = SelectedPurchaseInvoice.SupplierOrContractor?.Name
                ?? SuppliersList.FirstOrDefault(s => s.ID == SelectedPurchaseInvoice.SupplierOrContractorId)?.Name
                ?? (string.IsNullOrWhiteSpace(SupplierComboBox.Text) ? null : SupplierComboBox.Text.Trim());
            string? clientName = SelectedPurchaseInvoice.Client?.OwnerName
                ?? ClientsList.FirstOrDefault(c => c.ID == SelectedPurchaseInvoice.ClientId)?.OwnerName
                ?? (string.IsNullOrWhiteSpace(ClientComboBox.Text) ? null : ClientComboBox.Text.Trim());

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

        private async void PrintInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (_invoiceExportBusy) return;
            var document = BuildSelectedInvoiceDocument();
            if (document == null) return;
            _invoiceExportBusy = true;
            try
            {
                // الطباعة من PDF نفس مستند التصدير — لا مسار طباعة منفصل
                var service = new ExportService();
                string printDir = Path.Combine(Path.GetTempPath(), "TRIPLE.A", "Print");
                Directory.CreateDirectory(printDir);
                string baseName = Path.GetFileNameWithoutExtension(
                    service.BuildFileName(document, ExportFormat.Pdf));
                string tempPath = Path.Combine(printDir,
                    $"{baseName}_{DateTime.Now:HHmmss}.pdf");
                var auditContext = ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print);
                var result = await service.GenerateAsync(document, ExportFormat.Pdf, tempPath, auditContext: auditContext);
                if (!result.Success || result.FilePath == null)
                {
                    MessageBox.Show(result.ErrorMessage ?? "تعذر إنشاء ملف الطباعة.",
                        "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                await System.Threading.Tasks.Task.Run(
                    () => ShellPrintService.PrintFile(result.FilePath, 1, auditContext));
                MessageBox.Show(
                    "أُرسلت فاتورة الشراء إلى الطابعة الافتراضية عبر التطبيق المقترن بملفات PDF في النظام.\n" +
                    $"لم يُحذف الملف المؤقت؛ مكانه:\n{result.FilePath}\nويمكن حذفه بعد انتهاء الطباعة.",
                    "طباعة الفاتورة", MessageBoxButton.OK, MessageBoxImage.Information);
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
            var home = new HomePage();
            home.Show();
            Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟",
                "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }
    }
    /// <summary>
    /// بناء مستند فاتورة شراء واحدة لنواة التصدير الموحدة: ترويسة
    /// مورد/رقم/تاريخ/عميل، بنود كاملة، مجموع فرعي بصيغة SUM حية في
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
            if (paidAmount.HasValue)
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

            var filters = new List<string>
            {
                $"رقم الفاتورة: {invoice.InvoiceNumber}",
                $"تاريخ الفاتورة: {invoice.InvoiceDate:dd/MM/yyyy}",
                $"حالة الدفع: {paymentStatus}",
                $"عدد البنود: {items.Count}",
            };
            if (!string.IsNullOrWhiteSpace(supplierName))
                filters.Insert(2, "المورد: " + supplierName);
            if (!string.IsNullOrWhiteSpace(clientName))
                filters.Insert(3, "العميل/المشروع: " + clientName);
            if (hasUnsavedChanges)
                filters.Add("تنبيه: هذا الملف يعكس بيانات الشاشة وقت التصدير، وقد يشمل تعديلات غير محفوظة.");

            var metrics = new List<SummaryMetric>
            {
                new("رقم الفاتورة", ReportValue.FromText(invoice.InvoiceNumber)),
                new("تاريخ الفاتورة", ReportValue.FromDate(invoice.InvoiceDate)),
                new("المورد", ReportValue.FromText(supplierName)),
                new("العميل/المشروع", ReportValue.FromText(clientName)),
                new("حالة الدفع", ReportValue.FromText(paymentStatus)),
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
                    EntityName = supplierName,
                    EntityCode = invoice.InvoiceNumber,
                    PeriodText = invoice.InvoiceDate.ToString("dd/MM/yyyy"),
                    AppliedFilters = filters,
                    IssuedAt = issuedAt,
                    UserName = userName
                },
                Sections = sections
            };
        }
    }

}
