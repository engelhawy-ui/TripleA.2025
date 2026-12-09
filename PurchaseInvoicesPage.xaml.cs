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
using System.Windows.Input;
using Microsoft.Win32;
using System.IO;
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Windows.Data;
using System.Data;
using ClosedXML.Excel;

namespace SimpleAccountingAppNew
{
    public partial class PurchaseInvoicesPage : Window, INotifyPropertyChanged
    {
        private static readonly AppDbContext _context = new();
        private ObservableCollection<PurchaseInvoice> _purchaseInvoices = new();
        private PurchaseInvoice _selectedPurchaseInvoice = new();
        private ObservableCollection<SupplierOrContractor> _suppliersList = new();
        private ObservableCollection<Client> _clientsList = new();
        private bool _isAddingNewInvoice = false;
        private bool _isEditMode = false;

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
                    OnPropertyChanged();
                    SubscribeToItems(_selectedPurchaseInvoice);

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

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public PurchaseInvoicesPage()
        {
            InitializeComponent();
            DataContext = this;
            LoadData();
            UpdateControlStates(false);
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
                InvoiceDate = DateTime.Today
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

        private void DeleteInvoice_Click(object sender, RoutedEventArgs e)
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

            if (MessageBox.Show($"هل أنت متأكد من حذف الفاتورة رقم {SelectedPurchaseInvoice.InvoiceNumber}؟",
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

        private void SaveInvoice_Click(object sender, RoutedEventArgs e)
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

                if (SelectedPurchaseInvoice.TotalAmount > 0)
                {
                    if (_isEditMode)
                    {
                        var oldTrans = _context.Transactions
                            .FirstOrDefault(t => t.PurchaseInvoiceId == SelectedPurchaseInvoice.ID &&
                                               t.Type == TransactionType.CostOfPurchase);
                        if (oldTrans != null)
                        {
                            _context.Transactions.Remove(oldTrans);
                        }
                    }

                    var newTrans = new Transaction
                    {
                        PaymentCode = $"PI-{SelectedPurchaseInvoice.InvoiceNumber}",
                        Item = "تكلفة مشتريات",
                        Amount = SelectedPurchaseInvoice.TotalAmount,
                        Date = SelectedPurchaseInvoice.InvoiceDate,
                        Notes = $"فاتورة مشتريات رقم {SelectedPurchaseInvoice.InvoiceNumber}",
                        Type = TransactionType.CostOfPurchase,
                        FromAccount = SupplierComboBox.Text ?? "مورد",
                        ToAccount = ClientComboBox.Text ?? "عميل",
                        Operation = "تحميل تكلفة",
                        ClientId = SelectedPurchaseInvoice.ClientId,
                        PurchaseInvoiceId = SelectedPurchaseInvoice.ID,
                        PaymentStatus = SelectedPurchaseInvoice.IsPaid ? "Paid" : "Unpaid"
                    };

                    _context.Transactions.Add(newTrans);

                    if (SelectedPurchaseInvoice.ClientId.HasValue)
                    {
                        var client = _context.Clients.Find(SelectedPurchaseInvoice.ClientId.Value);
                        if (client != null)
                        {
                            // الرصيد يُحسب تلقائياً من المعاملات، لا داعي لتعيينه يدوياً
                            _context.Clients.Update(client);
                        }
                    }
                }

                _context.SaveChanges();
                transaction.Commit();

                LoadPurchaseInvoices();
                ResetForm();

                MessageBox.Show("تم حفظ الفاتورة بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                transaction.Rollback();
                MessageBox.Show($"حدث خطأ أثناء الحفظ:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            ResetForm();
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
                string tempPath = Path.Combine(Path.GetTempPath(), SelectedPurchaseInvoice.AttachmentFilename ?? "tempfile");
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
                Filter = "Excel files (*.xlsx;*.xls)|*.xlsx;*.xls",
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

                for (int row = startRow; row <= worksheet.LastRowUsed().RowNumber(); row++)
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
            var last = _context.PurchaseInvoices
                .OrderByDescending(p => p.ID)
                .Select(p => p.InvoiceNumber)
                .FirstOrDefault();

            int num = 0;

            if (!string.IsNullOrEmpty(last) && last.StartsWith("PI-"))
            {
                string numPart = last.Substring(3);
                int.TryParse(numPart, out num);
            }

            return $"PI-{num + 1}";
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var home = new HomePage();
            home.Show();
            Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            App.ShutdownApplication();
        }
    }
}