using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class SuppliersContent : UserControl, INotifyPropertyChanged, IUnsavedChangesSource
    {
        private readonly AppDbContext _context;
        private ObservableCollection<SupplierOrContractor> _suppliers = new();
        private SupplierOrContractor _selectedSupplier = new();
        private bool _isEditingOrAdding = false; // متغير واحد يجمع الإضافة والتعديل

        // حارس التغييرات غير المحفوظة: مسلَّح في وضع الإضافة/التعديل
        // فقط، ويُصفَّر بعد الحفظ/الإلغاء/تغيير التحديد المسترجع
        private readonly DirtyTracker _dirty = new();
        public bool HasUnsavedChanges => _dirty.IsDirty;
        public string UnsavedChangesTitle => "بيانات المورد";
        public System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync() =>
            System.Threading.Tasks.Task.FromResult(SaveSupplier());
        public void DiscardUnsavedChanges() =>
            CancelEdit_Click(this, new RoutedEventArgs());
        private SupplierOrContractor? _editingSupplier; // الكيان الجاري تعديله لاسترجاعه عند الإلغاء

        public ObservableCollection<SupplierOrContractor> Suppliers
        {
            get => _suppliers;
            set
            {
                _suppliers = value;
                OnPropertyChanged();
            }
        }

        public SupplierOrContractor SelectedSupplier
        {
            get => _selectedSupplier;
            set
            {
                _selectedSupplier = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SelectedSupplierType));
                UpdateSupplierDetailsUI();
            }
        }

        // النوع مخزّن نصًا في قاعدة البيانات (Supplier/Contractor/Craftsman)
        // بينما القائمة المنسدلة تعرض قيم Enum — هذا الغلاف يربط بينهما،
        // لأن الربط المباشر نص<->Enum لا يعرض القيمة الحالية.
        public SupplierType? SelectedSupplierType
        {
            get => Enum.TryParse<SupplierType>(SelectedSupplier?.Type, out var t) ? t : null;
            set
            {
                if (SelectedSupplier != null && value.HasValue)
                    SelectedSupplier.Type = value.Value.ToString();
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        /// <param name="preselectedSupplierId">
        /// مورد يُحدَّد عند الفتح (من البحث الشامل — بند 11)؛ غيابه
        /// أو عدم وجوده يترك الصفحة كما هي بلا تحديد.
        /// </param>
        public SuppliersContent(int? preselectedSupplierId = null)
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            DataContext = this;
            TypeComboBox.ItemsSource = Enum.GetValues(typeof(SupplierType)).Cast<SupplierType>().ToList();
            TypeComboBox.SelectedIndex = 0;
            LoadSuppliers();
            if (preselectedSupplierId.HasValue)
            {
                var preselected = Suppliers.FirstOrDefault(
                    s => s.ID == preselectedSupplierId.Value);
                if (preselected != null)
                {
                    SelectedSupplier = preselected;
                    Loaded += (_, _) => SuppliersDataGrid.ScrollIntoView(preselected);
                }
            }
            SetInputFieldsReadOnly(true);
            ApplyPermissionGates();
            // كلاسيكيًا التتبع/الحارس على نافذة الـwrapper كما
            // كان؛ مستضافًا التتبع محصور في المحتوى نفسه حتى
            // لا تعلّمه كتابة في صفحة Shell أخرى، ويُفك عند
            // الإزالة النهائية، والحارس يقرأ المحتوى مباشرة
            AccountsShellHosting.OnHostWindowLoaded(this, () => IsHostedInShell,
                host => { DirtyTracking.Attach(host, _dirty); UnsavedChangesGuard.Register(host, this); },
                host => DetachDirtyTracking =
                    AccountsShellHosting.AttachDirtyTracking(this, _dirty));

            // Subscribe to window closing event
            AccountsShellHosting.OnHostWindowLoaded(this, () => IsHostedInShell,
                host => host.Closing += SuppliersPage_Closing);
        }

        private void SuppliersPage_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // Dispose the shared context when window closes
            DbContextManager.DisposeSharedContext();
        }

        private void LoadSuppliers()
        {
            LoadSuppliers(null);
        }

        private void LoadSuppliers(string? searchText)
        {
            Suppliers.Clear();
            // بحث بمطابقة البحث الشامل الموحدة (تطبيع عربي على
            // الطرفين) في الذاكرة؛ التطبيع لا يُترجم إلى SQL
            // وقائمة الموردين صغيرة.
            var suppliers = _context.SuppliersOrContractors
                .OrderBy(s => s.Name)
                .ToList()
                .Where(s => GlobalSearchService.MatchesListQuery(
                    new[] { s.Name, s.PhoneNumber, s.Address, s.Email, s.ID.ToString() },
                    searchText));

            foreach (var supplier in suppliers)
            {
                Suppliers.Add(supplier);
            }
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // بحث أثناء إضافة/تعديل كان يعيد بناء القائمة فيتغير
            // التحديد ويُسترجع التعديل غير المحفوظ صامتًا — الخانة
            // معطلة أصلًا في هذا الوضع، وهذا حارس ثانٍ برمجي
            if (_isEditingOrAdding)
                return;
            var searchTextBox = sender as TextBox;
            LoadSuppliers(searchTextBox?.Text);
        }

        // إعادة تحديد المورد المحفوظ في القائمة بعد إعادة تحميلها
        // (كان الحفظ يترك الواجهة بلا تحديد أو على كائن منفصل).
        // إن أخفاه بحث قائم (تغيّر اسمه) يُمسح البحث حتى يظهر.
        private void ReselectSupplier(int supplierId)
        {
            var saved = Suppliers.FirstOrDefault(s => s.ID == supplierId);
            if (saved == null && !string.IsNullOrEmpty(SearchTextBox.Text))
            {
                SearchTextBox.Text = string.Empty; // يعيد التحميل بلا فلتر
                saved = Suppliers.FirstOrDefault(s => s.ID == supplierId);
            }
            if (saved == null)
                return;
            SuppliersDataGrid.SelectedItem = saved;
            SelectedSupplier = saved;
            SuppliersDataGrid.ScrollIntoView(saved);
        }

        // استرجاع أي تعديلات غير محفوظة على الكيان المتتبَّع، حتى لا تُحفظ
        // لاحقًا بالصدفة عند أي SaveChanges آخر على السياق المشترك.
        private void RevertPendingEdits()
        {
            if (_editingSupplier != null && _editingSupplier.ID != 0)
            {
                var entry = _context.Entry(_editingSupplier);
                if (entry.State == EntityState.Modified)
                    entry.Reload();
            }
            _editingSupplier = null;
        }

        private void SuppliersDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // لما نختار مورد جديد، نوقف وضع التعديل/الإضافة ونسترجع أي تعديل غير محفوظ
            _dirty.Disarm();
            if (_isEditingOrAdding && !ReferenceEquals(_editingSupplier, SelectedSupplier))
                RevertPendingEdits();
            _isEditingOrAdding = false;
            UpdateSupplierDetailsUI();
        }

        private void AddNewSupplier_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return;
            RevertPendingEdits();
            _isEditingOrAdding = true;
            SelectedSupplier = new SupplierOrContractor { Type = SupplierType.Supplier.ToString() };
            _editingSupplier = SelectedSupplier;
            SetInputFieldsReadOnly(false);
            _dirty.Arm(); // بعد تعبئة الافتراضيات حتى لا تُحسب تغييرًا
        }

        private void EditSupplier_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this)))
                return;
            if (SelectedSupplier != null && SelectedSupplier.ID != 0)
            {
                _isEditingOrAdding = true;
                _editingSupplier = SelectedSupplier;
                SetInputFieldsReadOnly(false);
                _dirty.Arm();
            }
            else
            {
                MessageBox.Show("الرجاء تحديد مورد لتعديله.", "تعديل مورد", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void DeleteSupplier_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, Window.GetWindow(this)))
                return;
            if (SelectedSupplier != null && SelectedSupplier.ID != 0)
            {
                // كل الارتباطات بما فيها مشاريع المواقع المسندة
                // إليه كمقاول (كانت لا تُعدّ فيُحذف المقاول
                // تاركًا مشاريعه بلا مقاول معروف)
                var links = PeopleDeletionGuard.SupplierLinks(_context, SelectedSupplier.ID);
                if (links.Any)
                {
                    MessageBox.Show(
                        $"لا يمكن حذف المورد {SelectedSupplier.Name} لوجود سجلات مرتبطة به:\n" +
                        links.Describe() + "\n" +
                        "حذفه سيترك سجلات يتيمة. احذف أو انقل السجلات المرتبطة أولاً، أو اترك المورد كما هو.",
                        "حذف مورد", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد أنك تريد حذف المورد {SelectedSupplier.Name}؟", "تأكيد الحذف", yesText: "نعم، احذف"))
                {
                    try
                    {
                        _context.SuppliersOrContractors.Remove(SelectedSupplier);
                        _context.SaveChanges();
                        _dirty.Disarm();
                        LoadSuppliers(SearchTextBox.Text);
                        SelectedSupplier = new SupplierOrContractor(); // إعادة تهيئة
                        _isEditingOrAdding = false;
                        SetInputFieldsReadOnly(true);
                        MessageBox.Show("تم حذف المورد بنجاح.", "حذف", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(Window.GetWindow(this), "حذف المورد", ex.InnerException ?? ex);
                    }
                }
            }
            else
            {
                MessageBox.Show("الرجاء تحديد مورد لحذفه.", "حذف مورد", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void SaveSupplier_Click(object sender, RoutedEventArgs e) =>
            SaveSupplier();

        /// <summary>حفظ بمسار الزر نفسه؛ true فقط إن حُفظ فعلًا وصُفّر علم التغييرات.</summary>
        private bool SaveSupplier()
        {
            // حفظ جديد Create وقائم Edit بنفس دلالة بقية
            // الصفحات؛ كان الحفظ بلا بوابة داخلية
            if (!PermissionService.RequireOrWarn(
                    SelectedSupplier is { ID: not 0 }
                        ? AppPermission.Edit : AppPermission.Create,
                    Window.GetWindow(this)))
                return false;
            if (SelectedSupplier == null || string.IsNullOrWhiteSpace(SelectedSupplier.Name) || string.IsNullOrWhiteSpace(SelectedSupplier.Type))
            {
                MessageBox.Show("اسم المورد ونوعه مطلوبان.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (!string.IsNullOrWhiteSpace(SelectedSupplier.Email) &&
                !System.Text.RegularExpressions.Regex.IsMatch(SelectedSupplier.Email.Trim(), @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            {
                MessageBox.Show("البريد الإلكتروني غير صحيح.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            string trimmedName = SelectedSupplier.Name.Trim();
            bool duplicateName = _context.SuppliersOrContractors.Any(s =>
                s.ID != SelectedSupplier.ID && s.Name.Trim() == trimmedName);
            if (duplicateName &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"يوجد مورد/مقاول آخر بنفس الاسم «{trimmedName}». هل تريد الحفظ رغم ذلك؟", "اسم مكرر"))
            {
                return false;
            }
            SelectedSupplier.Name = trimmedName;

            try
            {
                if (SelectedSupplier.ID == 0) // إضافة جديد
                {
                    SelectedSupplier.CreatedDate = DateTime.Now;
                    SelectedSupplier.LastModifiedDate = DateTime.Now;
                    _context.SuppliersOrContractors.Add(SelectedSupplier);
                }
                else // تعديل
                {
                    SelectedSupplier.LastModifiedDate = DateTime.Now;
                    _context.SuppliersOrContractors.Update(SelectedSupplier);
                }

                _context.SaveChanges();
                int savedSupplierId = SelectedSupplier.ID;
                _editingSupplier = null;
                _dirty.Disarm();
                _isEditingOrAdding = false;
                LoadSuppliers(SearchTextBox.Text);
                SetInputFieldsReadOnly(true);
                ReselectSupplier(savedSupplierId);
                MessageBox.Show("تم حفظ بيانات المورد بنجاح.", "حفظ", MessageBoxButton.OK, MessageBoxImage.Information);
                return true;
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "حفظ بيانات المورد", ex.InnerException ?? ex);
                return false;
            }
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            _dirty.Disarm();
            RevertPendingEdits();
            _isEditingOrAdding = false;
            LoadSuppliers(SearchTextBox.Text); // إعادة تحميل البيانات الأصلية بنفس البحث
            SelectedSupplier = new SupplierOrContractor();
            SetInputFieldsReadOnly(true);
        }

        private void SetInputFieldsReadOnly(bool isReadOnly)
        {
            NameTextBox.IsReadOnly = isReadOnly;
            TypeComboBox.IsEnabled = !isReadOnly;
            PhoneNumberTextBox.IsReadOnly = isReadOnly;
            AddressTextBox.IsReadOnly = isReadOnly;
            EmailTextBox.IsReadOnly = isReadOnly;
            TaxNumberTextBox.IsReadOnly = isReadOnly;
            BankDetailsTextBox.IsReadOnly = isReadOnly;
            NotesTextBox.IsReadOnly = isReadOnly;

            SaveSupplierButton.IsEnabled = !isReadOnly;
            CancelEditButton.IsEnabled = !isReadOnly;

            AddNewSupplierButton.IsEnabled = isReadOnly;
            EditSupplierButton.IsEnabled = isReadOnly && SelectedSupplier?.ID != 0;
            DeleteSupplierButton.IsEnabled = isReadOnly && SelectedSupplier?.ID != 0;

            // البحث والجدول معطلان أثناء الإضافة/التعديل حتى لا
            // يغيّرا التحديد فيضيع تعديل غير محفوظ
            SearchTextBox.IsEnabled = isReadOnly;
            SuppliersDataGrid.IsEnabled = isReadOnly;
        }

        private void UpdateSupplierDetailsUI()
        {
            // تحديث حالة الأزرار فقط
            EditSupplierButton.IsEnabled = SelectedSupplier?.ID != 0;
            DeleteSupplierButton.IsEnabled = SelectedSupplier?.ID != 0;

            // الحقول تبقى للقراءة إلا لو في وضع تعديل/إضافة
            SetInputFieldsReadOnly(!_isEditingOrAdding);
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            // مستضافًا يطلب مسار الرئيسية من Shell بدل فتح
            // HomePage موازية؛ بلا مشترك يبقى الكلاسيكي
            if (RequestRoute("home"))
                return;
            WindowStateService.Navigate(Window.GetWindow(this), new HomePage());
        }

        private void SupplierQuotes_Click(object sender, RoutedEventArgs e)
        {
            // عروض الموردين (بند 13): مستضافًا بمسار Shell،
            // وكلاسيكيًا بنافذتها — بصلاحية السجلات المالية
            if (RequestRoute("supplier-quotes"))
                return;
            WindowStateService.Navigate(Window.GetWindow(this),
                new SimpleAccountingAppNew.Views.SupplierQuotesWindow());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }
    }
}