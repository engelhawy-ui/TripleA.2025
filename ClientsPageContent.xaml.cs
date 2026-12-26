using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Diagnostics; // لإطلاق العمليات (مثل فتح المجلد)
using System.Windows.Controls; // Added SelectionChangedEventArgs using
using System.ComponentModel; // لـ INotifyPropertyChanged
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Models;
using ClosedXML.Excel;
using MessageBox = System.Windows.MessageBox; // تحديد MessageBox الخاص بـ WPF
using WpfApplication = System.Windows.Application; // تحديد Application الخاص بـ WPF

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
                MessageBox.Show("إظهار كلمة مرور بوابة العميل متاح للمدير والمحاسب فقط.",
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
            Loaded += ClientsContent_Loaded;
            Unloaded += ClientsContent_Unloaded;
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

        private void PieceNumberSearch_SearchChanged(object sender, EventArgs e)
        {
            // بحث أثناء إضافة/تعديل كان يعيد بناء القائمة فيتغير
            // التحديد ويضيع التعديل غير المحفوظ — الخانة معطلة
            // أصلًا في هذا الوضع، وهذا حارس ثانٍ لأي مسار برمجي
            if (_isAddingNewClient || _isEditMode)
                return;
            try
            {
                using (var dbContext = new AppDbContext())
                {
                    var clientsQuery = dbContext.Clients.Include(c => c.Engineer).Include(c => c.SoilConsultantEngineer).Include(c => c.LicenseCity).Include(c => c.LicenseActivity).AsQueryable();

                    // البحث: اسم العميل، رقم العميل، رقم القطعة، الهاتف —
                    // بمطابقة البحث الشامل الموحدة (تطبيع عربي على
                    // الطرفين) في الذاكرة؛ التطبيع لا يُترجم إلى SQL
                    // وقائمة العملاء صغيرة أصلًا ومحملة للعرض.
                    var searchTextBox = sender as System.Windows.Controls.TextBox;
                    if (searchTextBox != null && !string.IsNullOrWhiteSpace(searchTextBox.Text))
                    {
                        var filteredClients = clientsQuery
                            .ToList()
                            .Where(c => GlobalSearchService.MatchesListQuery(
                                new[] { c.OwnerName, c.ClientCode, c.PieceNumber, c.PhoneNumber },
                                searchTextBox.Text))
                            .ToList();

                        ClientsListBox.ItemsSource = filteredClients;

                        // عرض عدد النتائج
                        var resultCount = filteredClients.Count;
                        var totalCount = _allClients.Count;

                        System.Diagnostics.Debug.WriteLine($"تم العثور على {resultCount} من {totalCount} عميل");
                    }
                    else
                    {
                        // إذا كان النص فارغ، عرض جميع العملاء
                        ClientsListBox.ItemsSource = _allClients;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء البحث: {ex.Message}", "خطأ في البحث",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AdvancedSearch_SearchChanged(object sender, EventArgs e)
        {
            // تم دمج وظيفة البحث المتقدم مع البحث الشامل
            // هذا التابع موجود للتوافق مع القديم لكن لا يتم استخدامه
        }

        private void ClientsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // تعيين CurrentClient عند تغيير التحديد في ListBox
            CurrentClient = ClientsListBox.SelectedItem as Client;
        }

        private bool IsViewerBlocked(string action)
        {
            if (CurrentUser.LoggedInUser?.Role == UserRole.Viewer)
            {
                MessageBox.Show($"ليس لديك صلاحية {action}. اتصل بالمسؤول.", "صلاحية غير كافية", MessageBoxButton.OK, MessageBoxImage.Warning);
                return true;
            }
            return false;
        }

        private void AddClientButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsViewerBlocked("لإضافة العملاء")) return;
            if (!_dataLoaded)
            {
                // نقر أثناء التحميل الأولي: نفس نية الإضافة
                // المعلّقة، تُنفَّذ فور اكتمال التحميل بدل فتح
                // نموذج فوق قائمة لم تصل بعد ثم دهسه بالتحميل
                _pendingAddIntent = true;
                _ = EnsureDataLoadedAsync(forceReload: false);
                return;
            }
            // مراجعة وإصلاح الأكواد المكررة قبل إضافة عميل جديد
            FixDuplicateClientCodes();

            CurrentClient = new Client(); // إنشاء عميل جديد وتعيينه لـ CurrentClient
            ClearClientData();
            SetInputFieldsReadOnly(false);
            _isAddingNewClient = true;
            _isEditMode = false;
            UpdateActionButtonsState();
            ClientCodeTextBox.Text = GenerateNewClientCode();

            // تعيين القيم الافتراضية للمدينة والمحافظة للقطعة
            PieceGovernorateTextBox.Text = "الشرقية";
            SelectLicensePricing(new Client());
            PieceCityTextBox.Text =
                (LicenseCityComboBox.SelectedItem as LicenseCity)?.Name ?? "العاشر من رمضان";

            // التسليح بعد تعبئة الافتراضيات حتى لا تُحسب تغييرًا
            _dirty.Arm();
            OwnerNameTextBox.Focus();
        }

        // عميل بأكثر من قطعة (الحل الخفيف): سجل جديد مستقل لقطعة
        // ثانية تُنسخ إليه البيانات الشخصية فقط، وبيانات القطعة
        // فارغة جاهزة للإدخال. لا كيان قطعة مستقل ولا ترحيل،
        // وحسابات/عقود كل سجل تبقى منفصلة بقطعتها.
        private void AddPieceForClientButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsViewerBlocked("لإضافة قطعة لعميل")) return;
            if (CurrentClient == null || CurrentClient.ID == 0)
            {
                MessageBox.Show("اختر عميلًا محفوظًا أولًا لإضافة قطعة ثانية له.",
                    "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            FixDuplicateClientCodes();

            // التعيين يعرض البيانات المنسوخة (شخصية فقط، والقطعة
            // فارغة) ويصفّر وضعَي الإضافة/التعديل، فنعيد ضبطهما بعده
            CurrentClient = ClientPieceLogic.CopyPersonalDataForNewPiece(CurrentClient);
            SetInputFieldsReadOnly(false);
            _isAddingNewClient = true;
            _isEditMode = false;
            UpdateActionButtonsState();
            ClientCodeTextBox.Text = GenerateNewClientCode();

            // نفس افتراضيات إضافة عميل جديد لمدينة/محافظة القطعة
            PieceGovernorateTextBox.Text = "الشرقية";
            SelectLicensePricing(new Client());
            PieceCityTextBox.Text =
                (LicenseCityComboBox.SelectedItem as LicenseCity)?.Name ?? "العاشر من رمضان";

            _dirty.Arm();
            PieceNumberTextBox.Focus();
            MessageBox.Show(
                "نُسخت البيانات الشخصية فقط إلى سجل جديد فارغ القطعة.\n" +
                "أدخل بيانات القطعة الجديدة ثم احفظ، وسيظهر السجلان في القوائم مميزين برقم القطعة والحي والمجاورة والكود.\n" +
                "كلمة مرور بوابة العميل لم تُنسخ؛ أدخلها من جديد إن احتجتها لهذا السجل.",
                "إضافة قطعة لنفس العميل",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static string GenerateNewClientCode()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    return GenerateNewClientCode(context);
                }
            }
            catch
            {
                // في حالة حدوث خطأ، استخدم القيمة الافتراضية
                return "C-01";
            }
        }

        private static string GenerateNewClientCode(AppDbContext context)
        {
            try
            {
                // البحث عن جميع الأكواد الموجودة (ليس فقط التي تبدأ بـ C-)
                var allClientCodes = context.Clients
                    .Select(c => c.ClientCode)
                    .ToList();

                // استخراج جميع الأرقام من الأكواد (مع دعم صيغ مختلفة: C-100, 100-C, إلخ)
                var allNumbers = new List<int>();
                foreach (var code in allClientCodes)
                {
                    // محاولة استخراج الرقم من صيغ مختلفة
                    var numberStr = code;

                    // إزالة "C-" من البداية
                    if (code.StartsWith("C-"))
                    {
                        numberStr = code.Substring(2);
                    }
                    // إزالة "-C" من النهاية
                    else if (code.EndsWith("-C"))
                    {
                        numberStr = code.Substring(0, code.Length - 2);
                    }
                    // إزالة "C" من البداية
                    else if (code.StartsWith("C"))
                    {
                        numberStr = code.Substring(1);
                    }
                    // إزالة "C" من النهاية
                    else if (code.EndsWith("C"))
                    {
                        numberStr = code.Substring(0, code.Length - 1);
                    }

                    // محاولة تحويل الرقم
                    if (int.TryParse(numberStr, out int number))
                    {
                        allNumbers.Add(number);
                    }
                }

                // إذا لم يوجد أي أكواد، ابدأ من 01
                if (allNumbers.Count == 0)
                {
                    return "C-01";
                }

                // الحصول على أكبر رقم موجود
                int maxNumber = allNumbers.Max();

                // التحقق من أن الكود الجديد غير مكرر
                string newCode;
                int attempts = 0;
                do
                {
                    maxNumber++;
                    newCode = $"C-{maxNumber:D2}";
                    attempts++;

                    // حماية من حلقة لا نهائية
                    if (attempts > 1000)
                    {
                        return $"C-{DateTime.Now.Ticks}";
                    }
                }
                while (allClientCodes.Contains(newCode));

                return newCode;
            }
            catch
            {
                // في حالة حدوث خطأ، استخدم القيمة الافتراضية
                return "C-01";
            }
        }

        private void EditClientButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsViewerBlocked("لتعديل العملاء")) return;
            if (CurrentClient != null)
            {
                _engineerIdBeforeEdit = CurrentClient.EngineerId;
                _soilConsultantIdBeforeEdit = CurrentClient.SoilConsultantEngineerId;
                SetInputFieldsReadOnly(false);
                _isEditMode = true;
                _isAddingNewClient = false;
                UpdateActionButtonsState();
                _dirty.Arm();
                OwnerNameTextBox.Focus();
            }
            else
            {
                MessageBox.Show("الرجاء تحديد عميل لتعديل بياناته.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void DeleteClientButton_Click(object sender, RoutedEventArgs e)
        {
            // التحقق من الصلاحيات - فقط Admin و Accountant يمكنهم الحذف
            if (CurrentUser.LoggedInUser?.Role == UserRole.Viewer)
            {
                MessageBox.Show("ليس لديك صلاحية لحذف العملاء. اتصل بالمسؤول.", "صلاحية غير كافية", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (CurrentClient != null)
            {
                using (var dbContext = new AppDbContext())
                {
                    // لا حذف لعميل له أي سجل مرتبط: كل الارتباطات
                    // تُعدّ (عقود إشراف/ترخيص حالية وقديمة، دفعات
                    // عقود، فواتير، دفعات موردين، لقطات تكاليف...)
                    // حتى لا يترك الحذف يتامى أو يفشل بقيد مرجعي.
                    var links = PeopleDeletionGuard.ClientLinks(dbContext, CurrentClient.ID);
                    if (links.Any)
                    {
                        MessageBox.Show(
                            $"لا يمكن حذف العميل {CurrentClient.OwnerName} لوجود سجلات مرتبطة به:\n" +
                            links.Describe() + "\n" +
                            "احذف السجلات المرتبطة أولًا أو أبقِ العميل كما هو حفاظًا على سلامة الحسابات.",
                            "حذف غير مسموح", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                // مجلد ملفات العميل على القرص لا يُحذف مع السجل:
                // تنبيه صريح حتى لا يُظن أن أوراقه حُذفت أو العكس
                string clientFolder = Services.ClientContractFileService.ResolveClientFolderPath(
                    BaseClientFilesPath, CurrentClient.OwnerName, CurrentClient.ClientCode);
                string folderNote = Directory.Exists(clientFolder)
                    ? $"\n\nتنبيه: مجلد ملفاته على الجهاز لن يُحذف وسيبقى كما هو:\n{clientFolder}"
                    : string.Empty;
                if (SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد أنك تريد حذف العميل {CurrentClient.OwnerName}؟{folderNote}", "تأكيد الحذف", yesText: "نعم، احذف"))
                {
                    try
                    {
                        using (var dbContext = new AppDbContext())
                        {
                            var clientToDelete = dbContext.Clients.Find(CurrentClient.ID);
                            if (clientToDelete != null)
                            {
                                // اللقطات لا تمنع الحذف ولا تُحذف معه:
                                // تُفصل وتبقى سجلًا تاريخيًا بأسمائها
                                PeopleDeletionGuard.DetachClientSnapshots(
                                    dbContext, CurrentClient.ID);
                                dbContext.Clients.Remove(clientToDelete);
                                SaveFailureCleanup.SaveChangesOrClear(dbContext);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(Window.GetWindow(this), "حذف العميل", ex.InnerException ?? ex);
                        return;
                    }
                    LoadAllClients();
                    ClearClientData();
                    MessageBox.Show("تم حذف العميل بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    CurrentClient = null; // إعادة تعيين CurrentClient
                    _isEditMode = false;
                    _isAddingNewClient = false;
                    UpdateActionButtonsState();
                }
            }
            else
            {
                MessageBox.Show("الرجاء تحديد عميل لحذفه.", "لا يوجد تحديد", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SaveClientButton_Click(object sender, RoutedEventArgs e) =>
            SaveClient();

        private bool SaveClient()
        {
            if (CurrentClient == null)
            {
                MessageBox.Show("لا يوجد عميل لحفظ بياناته.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            // Update client data from UI
            CurrentClient.ClientCode = ClientCodeTextBox.Text;
            CurrentClient.OwnerName = OwnerNameTextBox.Text;
            CurrentClient.AgentName = AgentNameTextBox.Text;
            CurrentClient.PhoneNumber = PhoneNumberTextBox.Text;
            CurrentClient.IDCardNumber = IDCardNumberTextBox.Text;
            CurrentClient.Address = AddressTextBox.Text;
            CurrentClient.CityAndGovernorate = CityAndGovernorateTextBox.Text;
            CurrentClient.Profession = ProfessionTextBox.Text;

            // حفظ EngineerId من الكومبوبوكس
            CurrentClient.EngineerId = EngineerComboBox.SelectedValue is int engineerId && engineerId > 0
                ? engineerId : null; // «بدون» (0) تعني مسح المهندس

            CurrentClient.PieceNumber = PieceNumberTextBox.Text;
            CurrentClient.NeighborhoodNumber = NeighborhoodNumberTextBox.Text;
            CurrentClient.DistrictNumber = DistrictNumberTextBox.Text;
            CurrentClient.Model = ModelTextBox.Text;

            // مدينة ونشاط تسعير الترخيص، واسم المدينة مرآة للقطعة
            CurrentClient.LicenseCityId =
                (LicenseCityComboBox.SelectedItem as LicenseCity)?.Id;
            CurrentClient.LicenseActivityId =
                (LicenseActivityComboBox.SelectedItem as LicenseActivity)?.Id;
            CurrentClient.PieceCity =
                (LicenseCityComboBox.SelectedItem as LicenseCity)?.Name ?? PieceCityTextBox.Text;
            CurrentClient.PieceGovernorate = PieceGovernorateTextBox.Text;

            CurrentClient.BasementCount = int.TryParse(BasementCountTextBox.Text, out int bc) ? bc : (int?)null;
            CurrentClient.GroundFloor = int.TryParse(GroundFloorTextBox.Text, out int gf) ? gf : 1;
            CurrentClient.RepeatedFloors = int.TryParse(RepeatedFloorsTextBox.Text, out int rf) ? rf : (int?)null;
            CurrentClient.RoofRooms = int.TryParse(RoofRoomsTextBox.Text, out int rr) ? rr : (int?)null;
            CurrentClient.HasWaterTank = HasWaterTankCheckBox.IsChecked ?? false;
            CurrentClient.HasMezzanineFloor = HasMezzanineFloorCheckBox.IsChecked ?? false;
            CurrentClient.LandArea = decimal.TryParse(LandAreaTextBox.Text, out decimal la) ? la : (decimal?)null;
            CurrentClient.LandLength = decimal.TryParse(LandLengthTextBox.Text, out decimal ll) ? ll : (decimal?)null;
            // عرض الأرض يُحفظ فعلًا (كان يُعرض محسوبًا ولا يُكتب):
            // المحسوب من المساحة÷الطول، وإلا المعروض/المحفوظ
            CurrentClient.LandWidth =
                Client.CalculateLandWidth(CurrentClient.LandArea, CurrentClient.LandLength)
                ?? (decimal.TryParse(LandWidthTextBox.Text, out decimal lw) && lw > 0
                    ? lw : CurrentClient.LandWidth);
            CurrentClient.BackfillLandWidth();

            // حدود القطعة ومحضر الاستلام واستشاري التربة (اختيارية)
            CurrentClient.NorthBoundary = NullIfBlank(NorthBoundaryTextBox.Text);
            CurrentClient.SouthBoundary = NullIfBlank(SouthBoundaryTextBox.Text);
            CurrentClient.EastBoundary = NullIfBlank(EastBoundaryTextBox.Text);
            CurrentClient.WestBoundary = NullIfBlank(WestBoundaryTextBox.Text);
            CurrentClient.HandoverReportNumber = NullIfBlank(HandoverReportNumberTextBox.Text);
            CurrentClient.HandoverReportDate = HandoverReportDatePicker.SelectedDate?.Date;
            CurrentClient.SoilConsultantEngineerId = SoilConsultantComboBox.SelectedValue is int soilId && soilId > 0
                ? soilId : null; // «بدون» (0) تعني مسح استشاري التربة

            // حفظ بيانات موقع هيئة المجتمعات العمرانية
            CurrentClient.UrbanUsername = UrbanUsernameTextBox.Text;
            // لا تُكتب كلمة المرور صريحة في الكائن؛ تُشفَّر داخل سياق الحفظ
            _enteredUrbanPassword = EnteredUrbanPassword;
            CurrentClient.UrbanPassword = _enteredUrbanPassword;
            CurrentClient.UrbanMotherName = UrbanMotherNameTextBox.Text;
            CurrentClient.UrbanEmail = UrbanEmailTextBox.Text;
            CurrentClient.UrbanLandCode = UrbanLandCodeTextBox.Text;

            // نموذج «متميز» + مساحة أرض: ربط بـ«متميز N» القائم،
            // أو إنشاؤه نسخًا من أقرب متميز بعد تأكيد وتعديل أرقامه.
            if (!EnsureDistinctModelForClient())
                return false;

            // Validate client data using Data Annotations
            var validationErrors = ValidationHelper.ValidateEntity(CurrentClient);
            if (validationErrors.Any())
            {
                MessageBox.Show($"خطأ في البيانات:\n{string.Join("\n", validationErrors)}", "خطأ في التحقق", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            CurrentClient.OwnerName = CurrentClient.OwnerName?.Trim() ?? string.Empty;
            CurrentClient.ClientCode = CurrentClient.ClientCode?.Trim() ?? string.Empty;

            int savedClientId;
            try
            {
                using (var dbContext = new AppDbContext())
                {
                    // منع تكرار كود العميل (كان الحفظ يقبله صامتًا)
                    bool duplicateCode = dbContext.Clients.Any(c =>
                        c.ClientCode == CurrentClient.ClientCode && c.ID != CurrentClient.ID);
                    if (duplicateCode)
                    {
                        MessageBox.Show($"كود العميل {CurrentClient.ClientCode} مستخدم لعميل آخر.", "كود مكرر", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return false;
                    }

                    // تنبيه اسم مكرر يفرّق بين تكرار نفس القطعة
                    // وقطعة ثانية مشروعة لنفس الشخص، دون منع
                    // الثانية: القرار للمستخدم بعد التنبيه في
                    // الحالتين، ولا يتكرر التنبيه عند تعديل لاحق
                    // لم يغيّر الاسم أو بيانات القطعة.
                    var otherClients = dbContext.Clients
                        .AsNoTracking()
                        .Where(c => c.ID != CurrentClient.ID)
                        .Select(c => new Client
                        {
                            ID = c.ID,
                            ClientCode = c.ClientCode,
                            OwnerName = c.OwnerName,
                            PieceNumber = c.PieceNumber,
                            DistrictNumber = c.DistrictNumber,
                            NeighborhoodNumber = c.NeighborhoodNumber
                        })
                        .ToList();
                    Client? storedOriginal = _isAddingNewClient
                        ? null
                        : dbContext.Clients.AsNoTracking()
                            .FirstOrDefault(c => c.ID == CurrentClient.ID);
                    var duplicateKind = ClientPieceLogic.ClassifyForSave(
                        CurrentClient, storedOriginal, otherClients);
                    if (duplicateKind != ClientDuplicateKind.None)
                    {
                        string listed = string.Join("\n",
                            ClientPieceLogic.SameNameDisplayNames(
                                    CurrentClient, otherClients)
                                .Take(10)
                                .Select(name => $"• {name}"));
                        bool proceed = duplicateKind == ClientDuplicateKind.SamePiece
                            ? SafeConfirm.Ask(Window.GetWindow(this),
                                "يوجد سجل بنفس الاسم ونفس القطعة (رقم القطعة والحي والمجاورة):\n" +
                                listed + "\n\n" +
                                "قد يكون هذا تسجيلًا مكررًا لنفس القطعة. إن كانت قطعة أخرى فعلًا، " +
                                "غيّر رقم القطعة أو الحي أو المجاورة قبل الحفظ.\n\nحفظ رغم ذلك؟",
                                "تكرار محتمل لنفس القطعة",
                                yesText: "نعم، احفظ رغم ذلك")
                            : SafeConfirm.Ask(Window.GetWindow(this),
                                "يوجد سجل آخر بنفس الاسم بقطعة مختلفة:\n" +
                                listed + "\n\n" +
                                "إن كان نفس الشخص وله قطعة ثانية فهذا مشروع، وسيُحفظ سجلًا مستقلًا " +
                                "لقطعته بحساباته وعقوده. وإن كان شخصًا آخر بنفس الاسم فتأكد من بياناته.\n\n" +
                                "متابعة الحفظ؟",
                                "اسم مكرر — قطعة مختلفة",
                                yesText: "نعم، احفظ");
                        if (!proceed)
                            return false;
                    }

                    // تشفير كلمة بوابة العميل قبل أي كتابة؛ والقيمة المتعذر
                    // فكّها تُحفظ كما هي إن لم يُدخل بديل حتى لا تضيع صامتاً.
                    CurrentClient.UrbanPassword =
                        !CanRevealUrbanPassword
                            ? _urbanPasswordStoredOriginal
                            : string.IsNullOrEmpty(_enteredUrbanPassword)
                              && _urbanPasswordUndecryptableStored != null
                                ? _urbanPasswordUndecryptableStored
                                : ClientSecretProtector.Protect(dbContext, _enteredUrbanPassword);

                    if (_isAddingNewClient)
                    {
                        dbContext.Clients.Add(CurrentClient);
                    }
                    else
                    {
                        var existingClient = dbContext.Clients.FirstOrDefault(c => c.ID == CurrentClient.ID);
                        if (existingClient == null)
                        {
                            MessageBox.Show("لم يتم العثور على العميل في قاعدة البيانات.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                            return false;
                        }
                        dbContext.Entry(existingClient).CurrentValues.SetValues(CurrentClient);
                        existingClient.EngineerId = CurrentClient.EngineerId;
                        existingClient.SoilConsultantEngineerId = CurrentClient.SoilConsultantEngineerId;
                        existingClient.LicenseCityId = CurrentClient.LicenseCityId;
                        existingClient.LicenseActivityId = CurrentClient.LicenseActivityId;
                    }
                    dbContext.SaveChanges();
                    savedClientId = CurrentClient.ID;
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "حفظ العميل", ex.InnerException ?? ex);
                return false;
            }

            // تصفير العلم قبل إعادة العرض البرمجية حتى لا تُحسب تغييرًا
            _dirty.Disarm();
            MessageBox.Show(_isAddingNewClient ? "تمت إضافة العميل بنجاح." : "تم تحديث بيانات العميل بنجاح.",
                "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);

            LoadAllClients();
            // إعادة تحديد العميل المحفوظ حتى لا تبقى الواجهة على كائن قديم منفصل
            var saved = _allClients.FirstOrDefault(c => c.ID == savedClientId);
            if (saved != null)
            {
                ClientsListBox.SelectedItem = saved;
                CurrentClient = saved;
            }
            SetInputFieldsReadOnly(true);
            _isEditMode = false;
            _isAddingNewClient = false;
            UpdateActionButtonsState();
            return true;
        }

        private bool EnsureDistinctModelForClient()
        {
            if (!ClientModelService.IsDistinctModelName(CurrentClient.Model)
                || !CurrentClient.LandArea.HasValue
                || CurrentClient.LandArea.Value <= 0)
                return true;
            decimal landArea = CurrentClient.LandArea.Value;
            string targetName = ClientModelService.DistinctModelName(landArea);
            using var dbContext = new AppDbContext();
            var models = dbContext.ClientModelConfigurations.ToList();
            var existing = ClientModelService.FindByName(models, targetName);
            if (existing != null)
            {
                CurrentClient.Model = existing.ModelName;
                ModelTextBox.Text = existing.ModelName;
                return true;
            }
            var nearest = ClientModelService.NearestDistinctModel(models, landArea);
            if (nearest == null)
            {
                MessageBox.Show(
                    $"لا يوجد نموذج «{targetName}» ولا أي نموذج متميز قائم " +
                    "يُنسخ منه. أنشئ أول نموذج متميز من الإعدادات ← " +
                    "نماذج العملاء ← نسخ النموذج، عدّل مساحاته وسمّه " +
                    $"«{targetName}»، ثم احفظ العميل.",
                    "نموذج متميز غير موجود",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            var copy = ClientModelService.CopyModel(nearest, targetName);
            if (!ShowDistinctModelEditDialog(copy, nearest.ModelName))
                return false;
            // إعادة فحص قبل الإضافة حتى لا يتكرر لو أُنشئ أثناء الحوار
            if (!dbContext.ClientModelConfigurations.Any(m =>
                    m.ModelName == targetName))
            {
                try
                {
                    dbContext.ClientModelConfigurations.Add(copy);
                    SaveFailureCleanup.SaveChangesOrClear(dbContext);
                }
                catch (Exception ex)
                {
                    dbContext.ChangeTracker.Clear();
                    MessageBox.Show(
                        $"تعذّر إنشاء نموذج «{targetName}»: {ex.InnerException?.Message ?? ex.Message}",
                        "نموذج متميز", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            }
            CurrentClient.Model = targetName;
            ModelTextBox.Text = targetName;
            return true;
        }

        // تعديل أرقام النموذج المنسوخ مرة واحدة قبل حفظ العميل.
        private bool ShowDistinctModelEditDialog(
            ClientModelConfiguration copy, string sourceName)
        {
            var fields = new (string Label, Func<decimal> Get,
                Action<decimal> Set)[]
            {
                ("مساحة الأرضي (م²)", () => copy.DefaultGroundFloorArea,
                    v => copy.DefaultGroundFloorArea = v),
                ("مساحة المتكرر (م²)", () => copy.DefaultRepeatedFloorArea,
                    v => copy.DefaultRepeatedFloorArea = v),
                ("مساحة البدروم (م²)", () => copy.DefaultBasementArea,
                    v => copy.DefaultBasementArea = v),
                ("مساحة الميزانين (م²)", () => copy.DefaultMezzanineArea,
                    v => copy.DefaultMezzanineArea = v),
                ("مساحة غرف السطح (م²)", () => copy.DefaultRoofRoomsArea,
                    v => copy.DefaultRoofRoomsArea = v),
                ("مساحة الخزان (م²)", () => copy.DefaultWaterTankArea,
                    v => copy.DefaultWaterTankArea = v),
                ("طول السور (م)", () => copy.DefaultFenceLength,
                    v => copy.DefaultFenceLength = v),
            };
            var grid = new Grid { Margin = new Thickness(16) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            var boxes = new List<TextBox>();
            var intro = new TextBlock
            {
                Text = $"سيُنشأ نموذج «{copy.ModelName}» نسخًا من " +
                       $"«{sourceName}». عدّل الأرقام المتغيرة إن لزم ثم أكّد:",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumnSpan(intro, 2);
            grid.Children.Add(intro);
            for (int i = 0; i < fields.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = new TextBlock
                {
                    Text = fields[i].Label,
                    Margin = new Thickness(0, 4, 10, 4),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetRow(label, i + 1);
                var box = new TextBox
                {
                    Text = DecimalText.FormatLossless(fields[i].Get()),
                    Margin = new Thickness(0, 4, 0, 4), Height = 30
                };
                Grid.SetRow(box, i + 1);
                Grid.SetColumn(box, 1);
                boxes.Add(box);
                grid.Children.Add(label);
                grid.Children.Add(box);
            }
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 12, 0, 0)
            };
            var ok = new Button { Content = "إنشاء النموذج وربطه بالعميل",
                Width = 220, Height = 36, Margin = new Thickness(0, 0, 10, 0) };
            var cancel = new Button { Content = "إلغاء", Width = 100, Height = 36 };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, fields.Length + 1);
            Grid.SetColumnSpan(buttons, 2);
            grid.Children.Add(buttons);
            var window = new Window
            {
                Title = "إنشاء نموذج متميز",
                Content = grid,
                FlowDirection = FlowDirection.RightToLeft,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                ResizeMode = ResizeMode.NoResize
            };
            ok.Click += (_, _) =>
            {
                for (int i = 0; i < fields.Length; i++)
                {
                    if (!decimal.TryParse(boxes[i].Text,
                            System.Globalization.NumberStyles.Number,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out decimal value) || value < 0)
                    {
                        MessageBox.Show($"قيمة «{fields[i].Label}» غير صحيحة.",
                            "خطأ في الإدخال", MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        return;
                    }
                    fields[i].Set(value);
                }
                copy.HasMezzanineFloor =
                    ClientModelService.DeriveHasMezzanine(copy.DefaultMezzanineArea);
                window.DialogResult = true;
            };
            cancel.Click += (_, _) => window.DialogResult = false;
            return window.ShowDialog() == true;
        }

        private void CalculateLandWidth_LostFocus(object sender, RoutedEventArgs e)
        {
            decimal? area = decimal.TryParse(LandAreaTextBox.Text, out decimal a) ? a : (decimal?)null;
            decimal? length = decimal.TryParse(LandLengthTextBox.Text, out decimal l) ? l : (decimal?)null;

            decimal? calculatedWidth = Client.CalculateLandWidth(area, length)
                ?? CurrentClient?.LandWidth;
            LandWidthTextBox.Text = calculatedWidth?.ToString("N2") ?? string.Empty;
        }

        private static string? NullIfBlank(string? text) =>
            string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private void DisplayClientData(Client client)
        {
            if (client == null)
            {
                ClearClientData();
                MessageBox.Show("لا يوجد بيانات عميل للعرض.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ClientCodeTextBox.Text = client.ClientCode;
            OwnerNameTextBox.Text = client.OwnerName;
            AgentNameTextBox.Text = client.AgentName;
            PhoneNumberTextBox.Text = client.PhoneNumber;
            IDCardNumberTextBox.Text = client.IDCardNumber;
            AddressTextBox.Text = client.Address;
            CityAndGovernorateTextBox.Text = client.CityAndGovernorate;
            ProfessionTextBox.Text = client.Profession;

            // عرض المهندس المحدد
            EngineerComboBox.SelectedValue = client.EngineerId ?? 0; // 0 = «بدون»

            PieceNumberTextBox.Text = client.PieceNumber;
            NeighborhoodNumberTextBox.Text = client.NeighborhoodNumber;
            DistrictNumberTextBox.Text = client.DistrictNumber;
            ModelTextBox.Text = client.Model;

            // عرض المدينة والمحافظة للقطعة
            PieceCityTextBox.Text = client.PieceCity;
            PieceGovernorateTextBox.Text = client.PieceGovernorate;

            BasementCountTextBox.Text = client.BasementCount?.ToString();
            GroundFloorTextBox.Text = client.GroundFloor.ToString();
            RepeatedFloorsTextBox.Text = client.RepeatedFloors?.ToString();
            RoofRoomsTextBox.Text = client.RoofRooms?.ToString();
            HasWaterTankCheckBox.IsChecked = client.HasWaterTank;
            HasMezzanineFloorCheckBox.IsChecked = client.HasMezzanineFloor;
            LandAreaTextBox.Text = client.LandArea?.ToString("N2");
            LandLengthTextBox.Text = client.LandLength?.ToString("N2");
            client.BackfillLandWidth();
            LandWidthTextBox.Text = client.EffectiveLandWidth?.ToString("N2");
            NorthBoundaryTextBox.Text = client.NorthBoundary;
            SouthBoundaryTextBox.Text = client.SouthBoundary;
            EastBoundaryTextBox.Text = client.EastBoundary;
            WestBoundaryTextBox.Text = client.WestBoundary;
            HandoverReportNumberTextBox.Text = client.HandoverReportNumber;
            HandoverReportDatePicker.SelectedDate = client.HandoverReportDate;
            SoilConsultantComboBox.SelectedValue = client.SoilConsultantEngineerId ?? 0; // 0 = «بدون»
            SelectLicensePricing(client);

            // عرض بيانات موقع هيئة المجتمعات العمرانية
            UrbanUsernameTextBox.Text = client.UrbanUsername;
            _urbanPasswordUndecryptableStored = null;
            _urbanPasswordStoredOriginal = client.UrbanPassword;
            UrbanPasswordBox.ToolTip = null;
            if (CanRevealUrbanPassword)
            {
                using var secretContext = new AppDbContext();
                var (urbanPassword, secretStatus) =
                    ClientSecretProtector.Unprotect(secretContext, client.UrbanPassword);
                if (secretStatus == ClientSecretReadStatus.Undecryptable)
                {
                    _urbanPasswordUndecryptableStored = client.UrbanPassword;
                    UrbanPasswordBox.ToolTip =
                        "تعذّر فك كلمة المرور المحفوظة (مفتاح مختلف). القيمة محفوظة كما هي؛ أدخل كلمة المرور من جديد لاستبدالها.";
                    SetUrbanPasswordDisplay(null);
                }
                else
                {
                    SetUrbanPasswordDisplay(urbanPassword);
                }
            }
            else
            {
                // غير المصرّح لا يرى القيمة ولا تُفك له أصلاً
                SetUrbanPasswordDisplay(null);
            }
            UrbanMotherNameTextBox.Text = client.UrbanMotherName;
            UrbanEmailTextBox.Text = client.UrbanEmail;
            UrbanLandCodeTextBox.Text = client.UrbanLandCode;
            // لا إعادة حساب هنا: كانت تمسح عرضًا محفوظًا عند نقص
            // المساحة/الطول؛ العرض الفعّال عُرض أعلاه كما هو
        }

        private void ClearClientData()
        {
            ClientCodeTextBox.Clear();
            OwnerNameTextBox.Clear();
            AgentNameTextBox.Clear();
            PhoneNumberTextBox.Clear();
            IDCardNumberTextBox.Clear();
            AddressTextBox.Clear();
            CityAndGovernorateTextBox.Clear();
            ProfessionTextBox.Clear();

            EngineerComboBox.SelectedValue = 0; // «بدون»

            PieceNumberTextBox.Clear();
            NeighborhoodNumberTextBox.Clear();
            DistrictNumberTextBox.Clear();
            ModelTextBox.Clear();

            // مسح المدينة والمحافظة للقطعة
            PieceCityTextBox.Clear();
            PieceGovernorateTextBox.Clear();

            BasementCountTextBox.Clear();
            RepeatedFloorsTextBox.Clear();
            RoofRoomsTextBox.Clear();
            HasWaterTankCheckBox.IsChecked = false;
            HasMezzanineFloorCheckBox.IsChecked = false;
            LandAreaTextBox.Clear();
            LandLengthTextBox.Clear();
            LandWidthTextBox.Clear();
            NorthBoundaryTextBox.Clear();
            SouthBoundaryTextBox.Clear();
            EastBoundaryTextBox.Clear();
            WestBoundaryTextBox.Clear();
            HandoverReportNumberTextBox.Clear();
            HandoverReportDatePicker.SelectedDate = null;
            SoilConsultantComboBox.SelectedValue = 0; // «بدون»
            _loadingLicensePricing = true;
            LicenseCityComboBox.SelectedItem = null;
            LicenseActivityComboBox.ItemsSource = null;
            _loadingLicensePricing = false;

            // مسح بيانات موقع هيئة المجتمعات العمرانية
            UrbanUsernameTextBox.Clear();
            _urbanPasswordUndecryptableStored = null;
            _urbanPasswordStoredOriginal = null;
            SetUrbanPasswordDisplay(null);
            UrbanMotherNameTextBox.Clear();
            UrbanEmailTextBox.Clear();
            UrbanLandCodeTextBox.Clear();
        }

        private void SetInputFieldsReadOnly(bool isReadOnly)
        {
            OwnerNameTextBox.IsReadOnly = isReadOnly;
            AgentNameTextBox.IsReadOnly = isReadOnly;
            PhoneNumberTextBox.IsReadOnly = isReadOnly;
            IDCardNumberTextBox.IsReadOnly = isReadOnly;
            AddressTextBox.IsReadOnly = isReadOnly;
            CityAndGovernorateTextBox.IsReadOnly = isReadOnly;
            ProfessionTextBox.IsReadOnly = isReadOnly;

            EngineerComboBox.IsEnabled = !isReadOnly; // تمكين/تعطيل الكومبوبوكس

            PieceNumberTextBox.IsReadOnly = isReadOnly;
            NeighborhoodNumberTextBox.IsReadOnly = isReadOnly;
            DistrictNumberTextBox.IsReadOnly = isReadOnly;
            ModelTextBox.IsReadOnly = isReadOnly;

            // تمكين/تعطيل المدينة والمحافظة للقطعة
            PieceCityTextBox.IsReadOnly = isReadOnly;
            PieceGovernorateTextBox.IsReadOnly = isReadOnly;

            BasementCountTextBox.IsReadOnly = isReadOnly;
            GroundFloorTextBox.IsReadOnly = isReadOnly;
            RepeatedFloorsTextBox.IsReadOnly = isReadOnly;
            RoofRoomsTextBox.IsReadOnly = isReadOnly;
            HasWaterTankCheckBox.IsEnabled = !isReadOnly;
            HasMezzanineFloorCheckBox.IsEnabled = !isReadOnly;
            LandAreaTextBox.IsReadOnly = isReadOnly;
            LandLengthTextBox.IsReadOnly = isReadOnly;
            NorthBoundaryTextBox.IsReadOnly = isReadOnly;
            SouthBoundaryTextBox.IsReadOnly = isReadOnly;
            EastBoundaryTextBox.IsReadOnly = isReadOnly;
            WestBoundaryTextBox.IsReadOnly = isReadOnly;
            HandoverReportNumberTextBox.IsReadOnly = isReadOnly;
            HandoverReportDatePicker.IsEnabled = !isReadOnly;
            SoilConsultantComboBox.IsEnabled = !isReadOnly;
            LicenseCityComboBox.IsEnabled = !isReadOnly;
            LicenseActivityComboBox.IsEnabled = !isReadOnly;

            // تمكين/تعطيل حقول بيانات موقع هيئة المجتمعات العمرانية
            UrbanUsernameTextBox.IsReadOnly = isReadOnly;
            UrbanPasswordBox.IsEnabled = !isReadOnly && CanRevealUrbanPassword;
            UrbanPasswordVisibleTextBox.IsReadOnly = isReadOnly || !CanRevealUrbanPassword;
            ToggleUrbanPasswordButton.IsEnabled = CanRevealUrbanPassword;
            if (isReadOnly && _urbanPasswordVisible)
            {
                // إعادة الإخفاء عند الخروج من وضع التعديل/العرض
                SetUrbanPasswordDisplay(EnteredUrbanPassword);
            }
            UrbanMotherNameTextBox.IsReadOnly = isReadOnly;
            UrbanEmailTextBox.IsReadOnly = isReadOnly;
            UrbanLandCodeTextBox.IsReadOnly = isReadOnly;
        }

        // تكاليف استرشادية للعميل المحدد: عرض على الشاشة فقط
        // (الجهاز + المجمعة التقديرية + التنمية الصناعية إن
        // انطبقت) من البيانات المحفوظة، مع حفظ لقطة عند نجاح
        // الحساب. نقص نموذج/سعر/مساحة أرض يظهر سببه في النافذة.
        private void IndicativeCostsButton_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentClient == null || CurrentClient.ID == 0)
            {
                MessageBox.Show("اختر عميلًا محفوظًا أولًا.", "تكاليف استرشادية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                using var dbContext = new AppDbContext();
                var client = dbContext.Clients
                    .Include(c => c.LicenseCity)
                    .Include(c => c.LicenseActivity)
                    .FirstOrDefault(c => c.ID == CurrentClient.ID);
                if (client == null)
                {
                    MessageBox.Show("لم يتم العثور على العميل المحدد في قاعدة البيانات.",
                        "تكاليف استرشادية", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var model = !string.IsNullOrWhiteSpace(client.Model)
                    ? dbContext.ClientModelConfigurations
                        .FirstOrDefault(m => m.ModelName == client.Model)
                    : null;
                var priceRows = dbContext.LicenseCostItems.AsNoTracking().ToList();
                var works = IndicativeLicenseCostsService.ComputeCurrentWorksValue(
                    client, model, priceRows, DateTime.Today);
                var input = IndicativeLicenseCostsService.BuildInput(client, model, works);
                var result = IndicativeLicenseCostsService.Calculate(
                    input,
                    IndicativeLicenseCostsService.IndicativeSettings
                        .FromAppSettings(SettingsManager.CurrentSettings));

                bool snapshotSaved = false;
                if (result.IsComplete)
                {
                    var snapshot = new LicenseCostCalculationSnapshot
                    {
                        ClientId = client.ID,
                        ClientCode = client.ClientCode ?? string.Empty,
                        OwnerName = client.OwnerName ?? string.Empty,
                        CityName = client.LicenseCity?.Name ?? client.PieceCity ?? string.Empty,
                        ActivityName = client.LicenseActivity?.Name ?? string.Empty,
                        ModelName = client.Model ?? string.Empty,
                        TotalCost = result.GrandTotal,
                        LinesJson = System.Text.Json.JsonSerializer.Serialize(new
                        {
                            kind = LicenseSnapshotService.IndicativeKind,
                            currentWorksValue = result.CurrentWorksValue,
                            worksLines = works.Lines.Select(l => new
                            {
                                item = l.ItemName, quantity = l.Quantity,
                                unitPrice = l.UnitPrice, total = l.Total
                            }),
                            groups = new[]
                            {
                                result.City!, result.Insurance!, result.Industrial!
                            }.Select(g => new
                            {
                                title = g.Title, note = g.Note, applies = g.Applies,
                                total = g.Total,
                                lines = g.Lines.Select(l => new
                                {
                                    name = l.Name, basis = l.Basis,
                                    amount = l.Amount, reference = l.IsReference
                                })
                            }),
                            grandTotal = result.GrandTotal,
                            grandTotalIncludesIndustrial = result.GrandTotalIncludesIndustrial,
                            alternativeGrandTotal = result.AlternativeGrandTotal
                        }),
                        CreatedAtUtc = DateTime.UtcNow
                    };
                    // بلا تكرار: إعادة الحساب بنفس الأرقام لا
                    // تكدّس لقطة مطابقة، وفشل الحفظ لا يمنع عرض
                    // الحساب (snapshotSaved تبقى false وتظهر في النافذة)
                    try
                    {
                        snapshotSaved = LicenseSnapshotService.SaveIfChanged(
                            dbContext, snapshot)
                            || dbContext.LicenseCostCalculationSnapshots
                                .Any(x => x.ClientId == client.ID);
                    }
                    catch (Exception)
                    {
                        dbContext.ChangeTracker.Clear();
                        snapshotSaved = false;
                    }
                }

                var window = new IndicativeLicenseCostsWindow(
                    client, works, result, snapshotSaved) { Owner = Window.GetWindow(this) };
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"تعذّر حساب التكاليف الاسترشادية: {ex.InnerException?.Message ?? ex.Message}",
                    "تكاليف استرشادية", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void UpdateActionButtonsState()
        {
            bool hasSelection = CurrentClient != null;
            bool isAddingOrEditing = _isAddingNewClient || _isEditMode;

            AddClientButton.IsEnabled = !isAddingOrEditing;
            // قطعة ثانية تُنسخ من سجل محفوظ محدد فقط
            AddPieceForClientButton.IsEnabled =
                CurrentClient is { ID: > 0 } && !isAddingOrEditing;
            EditClientButton.IsEnabled = hasSelection && !isAddingOrEditing;
            DeleteClientButton.IsEnabled = hasSelection && !isAddingOrEditing;

            // زر فتح ملف العميل يعتمد فقط على وجود عميل محدد وغير في وضع الإضافة/التعديل
            OpenClientFileButton.IsEnabled = hasSelection && !isAddingOrEditing;
            // الزر الجديد لطباعة ملفات يعتمد أيضًا على وجود عميل محدد
            PrintFilesButton.IsEnabled = hasSelection && !isAddingOrEditing;
            // التكاليف الاسترشادية تُحسب من بيانات العميل المحفوظة
            IndicativeCostsButton.IsEnabled = hasSelection && !isAddingOrEditing;

            SaveClientButton.IsEnabled = isAddingOrEditing;
            CancelButton.IsEnabled = isAddingOrEditing;

            ClientsListBox.IsEnabled = !isAddingOrEditing;
            // البحث يعيد بناء القائمة فيدمر تعديلًا جاريًا
            PieceNumberSearch.IsEnabled = !isAddingOrEditing;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            _dirty.Disarm();
            if (_isAddingNewClient)
            {
                ClearClientData();
                CurrentClient = null; // إعادة تعيين CurrentClient
            }
            else if (_isEditMode && CurrentClient != null)
            {
                // استرجاع المهندس/استشاري التربة قبل إعادة العرض:
                // ربطهما TwoWay عدّل الكائن أثناء التحرير، فإلغاء
                // مسحهما بـ«بدون» يجب أن يعيدهما كما كانا
                CurrentClient.EngineerId = _engineerIdBeforeEdit;
                CurrentClient.SoilConsultantEngineerId = _soilConsultantIdBeforeEdit;
                DisplayClientData(CurrentClient);
            }
            SetInputFieldsReadOnly(true);
            _isEditMode = false;
            _isAddingNewClient = false;
            UpdateActionButtonsState();
        }

        private void ValidateNumericInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = NumericRegex().IsMatch(e.Text);
        }

        private void ValidateDecimalInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = DecimalRegex().IsMatch(e.Text);
        }

        private void OpenClientFileButton_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentClient == null)
            {
                MessageBox.Show("الرجاء تحديد عميل لفتح ملفه.", "لا يوجد عميل", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string clientFolderPath = Services.ClientContractFileService.ResolveClientFolderPath(
                BaseClientFilesPath, CurrentClient.OwnerName, CurrentClient.ClientCode);

            try
            {
                if (!Directory.Exists(clientFolderPath))
                {
                    Directory.CreateDirectory(clientFolderPath);
                }
                Process.Start(new ProcessStartInfo(clientFolderPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء فتح ملف العميل: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PrintFilesButton_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentClient == null)
            {
                MessageBox.Show("الرجاء تحديد عميل لطباعة ملفاته.", "لا يوجد عميل", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Views.Shell.ShellWindow.GoToRoute(
                Services.Navigation.ShellRoutes.ClientExcelFiles,
                Services.Navigation.NavigationParameters.Of(
                    Services.Navigation.ShellParameterKeys.ClientId,
                    CurrentClient.ID));
        }

        private static string SanitizeFolderName(string folderName)
        {
            string invalidChars = Regex.Escape(new string(Path.GetInvalidFileNameChars()) + new string(Path.GetInvalidPathChars()));
            string invalidRegStr = string.Format(@"[{0}]", invalidChars);
            return Regex.Replace(folderName, invalidRegStr, "_");
        }

        public void RefreshCompanyInfo()
        {
            // هذه الدالة تسمح بتحديث معلومات الشركة في هذه الصفحة
            // سيتم استدعاؤها عند تغيير الإعدادات
            // يمكن إضافة منطق تحديث هنا إذا لزم
        }

        private async void ImportFromExcelButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsViewerBlocked("لاستيراد العملاء")) return;
            // استيراد قبل اكتمال التحميل الأولي كان سيُدهس
            // نتيجته ببيانات الاستعلام الأقدم عند اكتماله
            if (!_dataLoaded)
                await EnsureDataLoadedAsync(forceReload: false);
            var openFileDialog = new Microsoft.Win32.OpenFileDialog();
            openFileDialog.Filter = "Excel Files (*.xlsx)|*.xlsx|All files (*.*)|*.*";
            openFileDialog.Title = "اختيار ملف Excel لاستيراد بيانات العملاء";

            if (openFileDialog.ShowDialog() == true)
            {
                try
                {
                    ImportClientsFromExcel(openFileDialog.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء استيراد البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ImportClientsFromExcel(string filePath)
        {
            try
            {
                using var workbook = new XLWorkbook(filePath);
                var worksheet = workbook.Worksheet(1);

                // قراءة البيانات من Excel
                var clientsToImport = new List<Client>();
                var firstRow = worksheet.FirstRowUsed();

                if (firstRow == null)
                {
                    MessageBox.Show("الملف فارغ أو لا يحتوي على بيانات", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // قراءة من الصف الثاني (بعد العناوين)
                var rows = worksheet.RowsUsed().Skip(1);

                // إنشاء DbContext للبحث عن المهندس الافتراضي
                using var dbContext = new AppDbContext();
                var defaultEngineer = dbContext.Engineers.FirstOrDefault(e => e.Name == "أحمد عبدالعال عبدالله");

                // أكواد متسلسلة محليًا: GenerateNewClientCode يقرأ قاعدة البيانات فقط،
                // فاستدعاؤه لكل صف قبل الحفظ كان يعطي كل الصفوف الكود نفسه.
                string firstCode = GenerateNewClientCode(dbContext);
                int nextCodeNumber = int.TryParse(firstCode.Substring(2), out int parsedCode) ? parsedCode : 1;
                var existingKeys = new HashSet<string>(
                    dbContext.Clients.Select(c => (c.OwnerName ?? "") + "|" + (c.PieceNumber ?? "")).ToList());
                int invalidCount = 0;
                int duplicateCount = 0;

                foreach (var row in rows)
                {
                    var client = new Client
                    {
                        ClientCode = $"C-{nextCodeNumber:D2}",
                        OwnerName = row.Cell(2).GetString(),
                        PieceNumber = row.Cell(3).GetString(),
                        NeighborhoodNumber = row.Cell(4).GetString(),
                        DistrictNumber = row.Cell(5).GetString(),
                        Model = row.Cell(6).GetString(),
                        AgentName = row.Cell(7).GetString(),
                        PhoneNumber = row.Cell(8).GetString(),
                        IDCardNumber = row.Cell(9).GetString(),
                        Address = row.Cell(10).GetString(),
                        CityAndGovernorate = row.Cell(11).GetString(),
                        Profession = row.Cell(12).GetString()
                    };

                    // التحقق من البيانات المطلوبة
                    if (string.IsNullOrWhiteSpace(client.OwnerName))
                    {
                        invalidCount++;
                        continue; // تخطي الصفوف غير المكتملة
                    }
                    client.OwnerName = client.OwnerName.Trim();

                    // منع إعادة استيراد عميل موجود (نفس الاسم ورقم القطعة)
                    string clientKey = client.OwnerName + "|" + (client.PieceNumber ?? "");
                    if (existingKeys.Contains(clientKey))
                    {
                        duplicateCount++;
                        continue;
                    }
                    existingKeys.Add(clientKey);

                    // التحقق من طول اسم المالك
                    if (client.OwnerName.Length < 3 || client.OwnerName.Length > 100)
                    {
                        continue; // اسم المالك يجب أن يكون بين 3 و 100 حرف
                    }

                    // التحقق من صيغة رقم الهاتف (إذا كان موجوداً)
                    if (!string.IsNullOrWhiteSpace(client.PhoneNumber) && client.PhoneNumber.Length > 20)
                    {
                        continue; // رقم الهاتف يجب أن لا يتجاوز 20 حرف
                    }

                    // التحقق من صيغة رقم البطاقة (إذا كان موجوداً)
                    if (!string.IsNullOrWhiteSpace(client.IDCardNumber) && client.IDCardNumber.Length > 20)
                    {
                        continue; // رقم البطاقة يجب أن لا يتجاوز 20 حرف
                    }

                    // Model يمكن أن يكون أي قيمة - لا يوجد قيد

                    // توحيد النموذج (حذف المسافات)
                    if (!string.IsNullOrWhiteSpace(client.Model))
                    {
                        client.Model = client.Model.Replace(" ", "");
                    }

                    // تعيين المهندس المسؤول الافتراضي
                    if (defaultEngineer != null)
                    {
                        client.EngineerId = defaultEngineer.Id;
                    }

                    // تعيين المدينة والمحافظة الافتراضية للقطعة
                    if (string.IsNullOrWhiteSpace(client.PieceCity))
                    {
                        client.PieceCity = "العاشر من رمضان";
                    }
                    if (string.IsNullOrWhiteSpace(client.PieceGovernorate))
                    {
                        client.PieceGovernorate = "الشرقية";
                    }
                    // مدينة/نشاط تسعير افتراضيان للمستوردين
                    client.LicenseCityId = LicensePricingService.FindCityByName(
                            _licenseCities.Where(c => c.IsActive), client.PieceCity)?.Id
                        ?? LicensePricingService.FindDefaultCity(
                            _licenseCities.Where(c => c.IsActive))?.Id;
                    client.LicenseActivityId = LicensePricingService.DefaultActivity(
                        LicensePricingService.AvailableActivities(
                            _licenseActivities.Where(a => a.IsActive).ToList(), _licensePriceRows, client.LicenseCityId, DateTime.Today))?.Id;

                    // تعيين مساحة الأرض وطول الأرض حسب النموذج
                    if (!string.IsNullOrWhiteSpace(client.Model))
                    {
                        string normalizedModel = client.Model.Replace(" ", "").ToLower();
                        if (normalizedModel == "ج" || normalizedModel == "ج1" || normalizedModel == "ب" || normalizedModel == "ب1")
                        {
                            client.LandArea = 276;
                            client.LandLength = 23;
                        }
                        else if (normalizedModel == "أ" || normalizedModel == "أ1")
                        {
                            client.LandArea = 209;
                            client.LandLength = 19;
                        }
                        // عرض الأرض المستورد يُحسب ويُحفظ معه
                        client.BackfillLandWidth();
                    }

                    clientsToImport.Add(client);
                    nextCodeNumber++;
                }

                if (clientsToImport.Count == 0)
                {
                    MessageBox.Show("لم يتم العثور على بيانات صالحة للاستيراد", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // حفظ في قاعدة البيانات
                int importedCount = 0;
                int skippedCount = 0;

                foreach (var client in clientsToImport)
                {
                    // التحقق من عدم وجود العميل مسبقاً
                    var existingClient = dbContext.Clients.FirstOrDefault(c => c.ClientCode == client.ClientCode);
                    if (existingClient != null)
                    {
                        skippedCount++;
                        continue;
                    }

                    dbContext.Clients.Add(client);
                    importedCount++;
                }

                dbContext.SaveChanges();

                // تحديث القائمة
                LoadAllClients();

                MessageBox.Show(
                    $"تم استيراد {importedCount} عميل بنجاح!\n" +
                    $"تم تخطي {skippedCount + duplicateCount} عميل (موجود مسبقاً) و{invalidCount} صف غير صالح",
                    "نجاح الاستيراد",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء قراءة ملف Excel: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}