using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls; // Added SelectionChangedEventArgs using
using System.ComponentModel; // لـ INotifyPropertyChanged
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Models;
using ClosedXML.Excel;
using MessageBox = System.Windows.MessageBox; // تحديد MessageBox الخاص بـ WPF

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    // عقد الحارس الرسمي IShellDirtySource (يرث
    // IUnsavedChangesSource) ودورة الحياة في
    // ClientsPageContent.Shell.cs: هذه الصفحة وحدها في W3 لديها
    // dirty فعلي؛ الملخص قراءة/تصدير والعقود تحريرها حوارات
    // بحارسها، فلا يعلنانه زورًا.
    public partial class ClientsPageContent : UserControl, ICompanyInfoContainer, INotifyPropertyChanged,
        IKeyboardShortcutHost
    {
        // حارس التغييرات غير المحفوظة (بند 8): مسلَّح في وضع الإضافة/
        // التعديل فقط، ويُصفَّر بعد الحفظ/الإلغاء
        private readonly DirtyTracker _dirty = new();

        public bool HasUnsavedChanges => _dirty.IsDirty;

        public string UnsavedChangesTitle => "بيانات العميل";

        public System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync() =>
            System.Threading.Tasks.Task.FromResult(SaveClient());

        public void DiscardUnsavedChanges() =>
            CancelButton_Click(this, new RoutedEventArgs());

        // اختصارات لوحة المفاتيح (بند 10): مسارات الأزرار نفسها
        public bool FocusFirstFieldOnOpen => false; // صفحة لا حوار

        public bool TrySaveShortcut()
        {
            if (!SaveClientButton.IsEnabled) return false;
            SaveClientButton_Click(this, new RoutedEventArgs());
            return true;
        }

        public bool TryNewShortcut()
        {
            if (!AddClientButton.IsEnabled) return false;
            AddClientButton_Click(this, new RoutedEventArgs());
            return true;
        }

        public bool TryFocusSearchShortcut()
        {
            PieceNumberSearch.Focus();
            PieceNumberSearch.SelectAll();
            return true;
        }

        public bool TryPrintShortcut()
        {
            if (!PrintFilesButton.IsEnabled) return false;
            PrintFilesButton_Click(this, new RoutedEventArgs());
            return true;
        }

        public bool TryCancelShortcut()
        {
            if (!_isAddingNewClient && !_isEditMode) return false;
            if (_dirty.IsDirty)
            {
                // مستضافًا لا تسجيل على نافذة الـShell (حتى لا
                // يستولي المحتوى على حارسها) فالحسم محلي بالحوار
                // المركزي نفسه؛ وغير مستضاف حارس النافذة الحاملة
                if (_shellHosted)
                    _ = ConfirmHostedLeaveAsync();
                else
                    _ = UnsavedChangesGuard.ConfirmLeaveAsync(Window.GetWindow(this));
            }
            else
                CancelButton_Click(this, new RoutedEventArgs());
            return true;
        }

        private readonly ObservableCollection<Client> _allClients = new();

        private Client? _currentClientField; // حقل خاص لتخزين القيمة

        public Client? CurrentClient // خاصية عامة لربط البيانات
        {
            get => _currentClientField;
            set
            {
                if (_currentClientField != value)
                {
                    _currentClientField = value;
                    OnPropertyChanged(nameof(CurrentClient));
                    // تحديث واجهة المستخدم عند تغيير العميل المحدد
                    if (value != null)
                    {
                        DisplayClientData(value);
                    }
                    else
                    {
                        ClearClientData();
                    }
                    SetInputFieldsReadOnly(true);
                    _isEditMode = false;
                    _isAddingNewClient = false;
                    UpdateActionButtonsState();
                }
            }
        }

        private bool _isEditMode = false;

        private bool _isAddingNewClient = false;

        // قيمتا المهندس/استشاري التربة قبل التعديل: القائمتان
        // مربوطتان TwoWay بالعميل نفسه، فاختيار «بدون» أو غيره
        // يعدّل الكائن فورًا — الإلغاء يسترجع هاتين القيمتين
        // حتى لا يبقى المسح/التغيير رغم الإلغاء.
        private int? _engineerIdBeforeEdit;

        private int? _soilConsultantIdBeforeEdit;

        // كلمة مرور بوابة العميل: مخفية افتراضياً، تُفك عند العرض المصرّح
        // وتُشفَّر عند الحفظ (ClientSecretProtector).
        private bool _urbanPasswordVisible = false;

        private string? _urbanPasswordUndecryptableStored;

        private string? _urbanPasswordStoredOriginal;

        private string _enteredUrbanPassword = string.Empty;

        private static bool CanRevealUrbanPassword =>
            CurrentUser.LoggedInUser?.Role is UserRole.Admin
                or UserRole.Manager or UserRole.Accountant;

        private string EnteredUrbanPassword =>
            _urbanPasswordVisible ? UrbanPasswordVisibleTextBox.Text : UrbanPasswordBox.Password;

        private void SetUrbanPasswordDisplay(string? plaintext)
        {
            _urbanPasswordVisible = false;
            UrbanPasswordBox.Password = plaintext ?? string.Empty;
            UrbanPasswordVisibleTextBox.Text = plaintext ?? string.Empty;
            UrbanPasswordBox.Visibility = Visibility.Visible;
            UrbanPasswordVisibleTextBox.Visibility = Visibility.Collapsed;
        }

        private void ToggleUrbanPasswordButton_Click(object sender, RoutedEventArgs e)
        {
            if (!CanRevealUrbanPassword)
            {
                AppDialogs.Show("إظهار كلمة مرور بوابة العميل متاح للمدير والمحاسب فقط.",
                    "صلاحية غير كافية", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            bool wasDirty = _dirty.IsDirty;
            _urbanPasswordVisible = !_urbanPasswordVisible;
            if (_urbanPasswordVisible)
            {
                UrbanPasswordVisibleTextBox.Text = UrbanPasswordBox.Password;
                UrbanPasswordBox.Visibility = Visibility.Collapsed;
                UrbanPasswordVisibleTextBox.Visibility = Visibility.Visible;
            }
            else
            {
                UrbanPasswordBox.Password = UrbanPasswordVisibleTextBox.Text;
                UrbanPasswordVisibleTextBox.Visibility = Visibility.Collapsed;
                UrbanPasswordBox.Visibility = Visibility.Visible;
            }
            if (!wasDirty)
                _dirty.MarkClean();
        }

        private List<LicenseCity> _licenseCities = new();

        private List<LicenseActivity> _licenseActivities = new();

        private List<LicenseCostItem> _licensePriceRows = new();

        private bool _loadingLicensePricing;

        private ObservableCollection<Engineer> _engineers = new(); // قائمة المهندسين

        public ObservableCollection<Engineer> Engineers
        {
            get => _engineers;
            set
            {
                _engineers = value;
                OnPropertyChanged(nameof(Engineers));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        // نفس مصدر خدمة حفظ العقود حتى يطابق مجلد العميل هنا
        // مجلد حفظ عقوده تلقائيًا (v02.18.05)
        private static string BaseClientFilesPath => Services.ClientContractFileService.BaseClientFilesPath;

        [GeneratedRegex("[^0-9]+")]
        private static partial Regex NumericRegex();

        [GeneratedRegex("[^0-9.]+|(?<=\\.\\d*)\\.")]
        private static partial Regex DecimalRegex();

        public ClientsPageContent() : this(null)
        {
        }

        /// <summary>
        /// محتوى مستضاف في Shell (أو wrapper التوافق): عميل محدد
        /// مسبقًا من رابط عميق/بحث شامل يُحدَّد في القائمة نفسها
        /// فتظهر تفاصيله وتتقيّد الأزرار التابعة به. بلا معرف،
        /// أو بمعرف غير موجود، تظهر القائمة كاملة بلا تحديد.
        /// </summary>
        public ClientsPageContent(int? preselectedClientId,
            bool startAddIntent = false)
        {
            InitializeComponent();
            DataContext = this; // تعيين DataContext لربط البيانات

            // لا عمل قاعدة متزامن في المنشئ: التحميل async عند
            // Loaded (ClientsPageContent.Shell.cs)،
            // والبارامترات تُنفَّذ بعد اكتماله
            // على البيانات الفعلية — تحديد العميل وintent=add.
            _pendingClientId = preselectedClientId;
            _pendingAddIntent = startAddIntent;
            UpdateActionButtonsState();
            SetInputFieldsReadOnly(true);
            RestoreClientsListWidth();
            Loaded += ClientsContent_Loaded;
            Unloaded += ClientsContent_Unloaded;
        }

        private void RestoreClientsListWidth()
        {
            try
            {
                double saved = UnifiedSettingsStore.Load().ClientsListWidth;
                ClientsListColumn.Width = new GridLength(
                    ClientsListWidth.Sanitize(saved));
            }
            catch
            {
                // العرض تحسين لا شرط: فشل قراءة الإعدادات لا
                // يمنع فتح صفحة العملاء بالعرض الافتراضي.
            }
        }

        private void ClientsListSplitter_DragCompleted(
            object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            try
            {
                double width = ClientsListWidth.Sanitize(
                    ClientsListColumn.ActualWidth);
                ClientsListColumn.Width = new GridLength(width);
                AppSettings settings = UnifiedSettingsStore.Load();
                if (Math.Abs(settings.ClientsListWidth - width) < 0.5)
                    return;
                settings.ClientsListWidth = width;
                UnifiedSettingsStore.Save(settings);
            }
            catch
            {
                // الحفظ تحسين لا شرط: السحب نفسه تم على الشاشة.
            }
        }

        /// <summary>
        /// نية «إضافة عميل» عند الفتح: نفس مسار زر الإضافة
        /// القائم، ولا نموذج بلا صلاحية Create (Viewer وغيره
        /// يبقى على القائمة كما هي). لا تبدأ إضافة فوق إضافة/
        /// تعديل جارٍ حتى لا يضيع عمل غير محفوظ.
        /// </summary>
        public bool TryStartAddIntent()
        {
            if (!PermissionService.CanCurrentUser(AppPermission.Create))
                return false;
            if (!_dataLoaded)
            {
                // النية لا تضيع ولا تُنفَّذ على قائمة فارغة:
                // تُعلَّق حتى يكتمل التحميل async ثم تُفتح الإضافة
                _pendingAddIntent = true;
                if (IsLoaded)
                    _ = EnsureDataLoadedAsync(forceReload: false);
                return false;
            }
            if (_isAddingNewClient || _isEditMode)
                return false;
            AddClientButton_Click(this, new RoutedEventArgs());
            return _isAddingNewClient;
        }

        private static void UpdateOldClientCodes()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    // البحث عن العملاء الذين لديهم أكواد قديمة (CLI-...)
                    var oldCodeClients = context.Clients
                        .Where(c => c.ClientCode.StartsWith("CLI-"))
                        .ToList();

                    if (oldCodeClients.Any())
                    {
                        // الحصول على آخر رقم من الأكواد الجديدة
                        var lastNewCode = context.Clients
                            .Where(c => c.ClientCode.StartsWith("C-"))
                            .OrderByDescending(c => c.ClientCode)
                            .FirstOrDefault();

                        int nextNumber = 1;
                        if (lastNewCode != null)
                        {
                            var lastNumberStr = lastNewCode.ClientCode.Substring(2);
                            if (int.TryParse(lastNumberStr, out int lastNumber))
                            {
                                nextNumber = lastNumber + 1;
                            }
                        }

                        // تحديث الأكواد القديمة
                        foreach (var client in oldCodeClients)
                        {
                            client.ClientCode = $"C-{nextNumber:D2}";
                            nextNumber++;
                        }

                        context.SaveChanges();
                    }
                }
            }
            catch
            {
                // تجاهل الأخطاء - لا نريد منع تشغيل البرنامج
            }
        }

        private static void FixDuplicateClientCodes()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    // البحث عن الأكواد المكررة
                    var duplicateCodes = context.Clients
                        .GroupBy(c => c.ClientCode)
                        .Where(g => g.Count() > 1)
                        .Select(g => g.Key)
                        .ToList();

                    if (duplicateCodes.Any())
                    {
                        // لكل كود مكرر، اترك أول عميل بالكود الأصلي وحدّث الباقي
                        foreach (var duplicateCode in duplicateCodes)
                        {
                            var clientsWithDuplicateCode = context.Clients
                                .Where(c => c.ClientCode == duplicateCode)
                                .OrderBy(c => c.ID)
                                .ToList();

                            // اترك أول عميل، حدّث الباقي
                            for (int i = 1; i < clientsWithDuplicateCode.Count; i++)
                            {
                                var client = clientsWithDuplicateCode[i];
                                client.ClientCode = GenerateNewClientCode(context);
                            }
                        }

                        context.SaveChanges();
                    }
                }
            }
            catch
            {
                // تجاهل الأخطاء - لا نريد منع تشغيل البرنامج
            }
        }

        private void LoadLicensePricing()
        {
            using var dbContext = new AppDbContext();
            // الكل محمّل حتى لا يختفي اختيار عميل قديم عُطّلت
            // مدينته/نشاطه؛ القوائم تعرض المفعّل + الحالي فقط.
            _licenseCities = dbContext.LicenseCities.AsNoTracking()
                .OrderBy(c => c.Name).ToList();
            _licenseActivities = dbContext.LicenseActivities.AsNoTracking()
                .OrderBy(a => a.Name).ToList();
            _licensePriceRows = dbContext.LicenseCostItems.AsNoTracking().ToList();
            _loadingLicensePricing = true;
            LicenseCityComboBox.ItemsSource = _licenseCities.Where(c => c.IsActive).ToList();
            _loadingLicensePricing = false;
        }

        private void RefreshLicenseActivities(int? cityId, int? preferredActivityId)
        {
            var available = LicensePricingService.AvailableActivities(
                _licenseActivities.Where(a => a.IsActive).ToList(),
                _licensePriceRows, cityId, DateTime.Today);
            // نشاط العميل الحالي يبقى ظاهرًا ولو عُطّل أو فقد أسعاره
            var current = _licenseActivities.FirstOrDefault(a => a.Id == preferredActivityId);
            if (current != null && available.All(a => a.Id != current.Id))
                available.Insert(0, current);
            _loadingLicensePricing = true;
            LicenseActivityComboBox.ItemsSource = available;
            var chosen = available.FirstOrDefault(a => a.Id == preferredActivityId)
                ?? LicensePricingService.DefaultActivity(available);
            LicenseActivityComboBox.SelectedItem = chosen;
            _loadingLicensePricing = false;
        }

        private void LicenseCityComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingLicensePricing) return;
            var city = LicenseCityComboBox.SelectedItem as LicenseCity;
            PieceCityTextBox.Text = city?.Name ?? string.Empty;
            RefreshLicenseActivities(city?.Id, null);
        }

        private void SelectLicensePricing(Client client)
        {
            // عميل قديم بلا ربط: طابق اسم مدينة القطعة، وإلا الافتراضي
            var city = _licenseCities.FirstOrDefault(c => c.Id == client.LicenseCityId)
                ?? LicensePricingService.FindCityByName(_licenseCities, client.PieceCity)
                ?? LicensePricingService.FindDefaultCity(_licenseCities);
            _loadingLicensePricing = true;
            LicenseCityComboBox.ItemsSource = _licenseCities
                .Where(c => c.IsActive || c.Id == city?.Id).ToList();
            LicenseCityComboBox.SelectedItem = city;
            _loadingLicensePricing = false;
            RefreshLicenseActivities(city?.Id, client.LicenseActivityId);
        }

        private void LoadAllClients()
        {
            using (var dbContext = new AppDbContext())
            {
                _allClients.Clear();
                // تضمين بيانات المهندس عند تحميل العملاء
                foreach (var client in dbContext.Clients.Include(c => c.Engineer).Include(c => c.SoilConsultantEngineer).Include(c => c.LicenseCity).Include(c => c.LicenseActivity).OrderBy(c => c.OwnerName).ToList())
                {
                    // تعبئة رجعية في الذاكرة لعرض أرض قديم بلا
                    // عرض محفوظ؛ تُحفظ مع أول حفظ للعميل
                    client.BackfillLandWidth();
                    _allClients.Add(client);
                }
            }
            ClientsListBox.ItemsSource = _allClients;
        }

        private void LoadEngineers()
        {
            using (var dbContext = new AppDbContext())
            {
                Engineers.Clear();
                // عنصر «بدون» صريح لمسح المهندس/استشاري التربة:
                // بلا عنصر فارغ لم يكن المسح ممكنًا من القائمة،
                // ومعرّفه 0 يُترجم null عند الحفظ ولا يصل القاعدة
                Engineers.Add(new Engineer { Id = 0, Name = "— بدون —" });
                foreach (var engineer in dbContext.Engineers.OrderBy(e => e.Name).ToList())
                {
                    Engineers.Add(engineer);
                }
            }
        }
    }
}
