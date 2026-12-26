using System;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Services;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew
{
    public partial class EmployeesPageContent : ReportsAdminContentBase, IUnsavedChangesSource
    {
        // حارس التغييرات غير المحفوظة: مسلَّح في وضع الإضافة/
        // التعديل فقط، ويُصفَّر بعد الحفظ/التجاهل/تغيير التحديد
        private readonly DirtyTracker _dirty = new();
        private bool _isEditingOrAdding;
        private bool _hostClosingDone;
        private Employee? _scrollToOnLoad;
        private bool _syncingDirty;
        public override bool HasUnsavedChanges => _dirty.IsDirty;

        // تسليح/تصفير موحّد: علم الحارس (_dirty) وعلم التتبع على
        // المحتوى (TrackedDirty) يتحركان معًا دائمًا، فلا يبقى
        // أحدهما متسخًا بعد حفظ/تجاهل/تحديد بينما الآخر نظيف.
        // الكتابة في حقول النموذج مستضافًا تصل عبر
        // EnableDirtyTracking في المنشئ إلى MarkDirtyBoth هنا،
        // والتعبئة البرمجية إما معلّقة التتبع
        // (SuspendDirtyTracking في ClearForm) أو قبل التسليح
        // فتُصفَّر في MarkDirtyBoth، فلا تُوسّخ أيًّا منهما.
        private void ArmDirty()
        {
            _dirty.Arm();
            ResetTrackedDirty();
        }

        private void DisarmDirty()
        {
            _dirty.Disarm();
            ResetTrackedDirty();
        }

        private void MarkDirtyBoth()
        {
            // MarkTrackedDirty يعيد استدعاء onDirty نفسه، فحارس
            // إعادة الدخول يمنع تكرارًا لا نهائيًا عند أول كتابة.
            if (_syncingDirty)
                return;
            _syncingDirty = true;
            try
            {
                _dirty.MarkDirty();
                if (_dirty.IsDirty)
                    MarkTrackedDirty();
                else
                    // تعبئة برمجية قبل التسليح/بعده علّمت TrackedDirty
                    // في معالج التتبع قبل وصولها هنا؛ الحارس غير
                    // المسلّح لا يتسخ، فيُصفَّر العلم المرافق معه.
                    ResetTrackedDirty();
            }
            finally
            {
                _syncingDirty = false;
            }
        }
        public override string UnsavedChangesTitle => "بيانات الموظف";
        public override System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync() =>
            System.Threading.Tasks.Task.FromResult(SaveEmployee());
        public override void DiscardUnsavedChanges()
        {
            DisarmDirty();
            _isEditingOrAdding = false;
            // موظف محفوظ: إعادة عرضه كما في القائمة؛ جديد: مسح النموذج
            var saved = _currentEmployee is { Id: > 0 }
                ? _allEmployees.FirstOrDefault(e => e.Id == _currentEmployee.Id)
                : null;
            if (saved != null)
            {
                EmployeesListBox.SelectedItem = saved;
                if (!ReferenceEquals(EmployeesListBox.SelectedItem, saved))
                {
                    ClearForm();
                    EnableForm(false);
                }
            }
            else
            {
                ClearForm();
                EnableForm(false);
            }
        }

        private readonly AppDbContext _dbContext;
        private int? _pendingEmployeeId;
        private bool _pendingAddIntent;

        /// <summary>الموظف المحدد حاليًا (للعقد والاختبار).</summary>
        public int? SelectedEmployeeId =>
            _currentEmployee is { Id: > 0 } ? _currentEmployee.Id : null;
        private Employee? _currentEmployee;
        // كل موظفي فلتر الحالة الحالي قبل بحث القائمة — البحث
        // يفلتر المعروض منهم فقط ولا يعيد الاستعلام ولا يغيّر بيانات
        private List<Employee> _allEmployees = new List<Employee>();
        // كتم SelectionChanged أثناء إعادة بناء القائمة بالبحث حتى
        // لا يمسح النموذج (إضافة/تعديل غير محفوظ) أو يعيد تحميل
        // صورة/مرفقات المحدد الباقي في النتائج
        private bool _suppressEmployeeSelectionChanged;
        private List<EmployeeAttachmentInfo> _employeeFiles = new List<EmployeeAttachmentInfo>();
        // صورة مختارة لموظف جديد لم يُحفظ بعد — تُحفظ داخل القاعدة بعد حفظ الموظف
        private (string FileName, byte[] Bytes)? _pendingPhoto;

        // صلاحيات الصفحة: المدير يدير الموظفين ومرفقاتهم، والمحاسب
        // يدخل لوضع المرفقات فقط (عرض/إضافة/تنزيل، بلا حذف وبلا
        // تعديل بيانات وبلا رؤية الرواتب/البنك/البطاقة)، والعارض
        // والموظف لا يريان المرفقات ولا الصفحة.
        private readonly bool _canManageEmployees =
            PermissionService.CanCurrentUser(AppPermission.ManageEmployees);
        private readonly bool _canViewAttachments =
            PermissionService.CanCurrentUser(AppPermission.ViewEmployeeAttachments);
        private readonly bool _canManageAttachments =
            PermissionService.CanCurrentUser(AppPermission.ManageEmployeeAttachments);

        /// <param name="preselectedEmployeeId">
        /// موظف يُحدَّد عند الفتح (من البحث الشامل — بند 11)؛ إن كان
        /// من السابقين يُوسَّع فلتر الحالة إلى «الكل» حتى يظهر ويُحدَّد.
        /// الصلاحيات كما هي: حارس الصفحة ووضع المرفقات لا يتغيران.
        /// </param>
        public EmployeesPageContent(int? preselectedEmployeeId = null)
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton, HomePageButton, BottomExitButton, ShellSidebar);
            _dbContext = new AppDbContext();
            if (!_canManageEmployees && !_canViewAttachments)
                GuardWindowPermissionOnLoad(AppPermission.ManageEmployees);
            // تتبع الاتساخ على المحتوى نفسه: داخل Shell لا توجد
            // نافذة غلاف يُربط عليها المتتبع، فكانت الكتابة في
            // النموذج لا تعلّم _dirty ويقرأ الحارس نظيفًا خطأً.
            // البحث والفلتر مستبعدان بالاسم، وDirtyTracker لا
            // يعمل إلا مسلّحًا فتعبئة التحديد آمنة.
            EnableDirtyTracking(onDirty: MarkDirtyBoth);
            Loaded += (_, _) =>
            {
                if (_scrollToOnLoad is { } employee)
                {
                    _scrollToOnLoad = null;
                    EmployeesListBox.ScrollIntoView(employee);
                }
            };
            ApplyRoleMode();
            LoadEmployees();
            if (preselectedEmployeeId.HasValue)
                SelectEmployeeById(preselectedEmployeeId.Value);
            LoadCompanyLogo();
            EnableForm(false);
            // ربط حارس التغييرات بنافذة مستقلة يتم من الـwrapper
            // (AttachStandaloneDirtyGuard)؛ داخل Shell يقرأ المضيف
            // HasUnsavedChanges وSave/Discard القائمين كما هما.
        }

        /// <summary>
        /// المسار المستقل كما كان تمامًا: تتبع الاتساخ وحارس الإغلاق
        /// على نافذة الـwrapper. داخل Shell لا يُستدعى؛ المضيف يستخدم
        /// HasUnsavedChanges/SaveUnsavedChangesAsync/DiscardUnsavedChanges.
        /// </summary>
        internal void AttachStandaloneDirtyGuard(Window window)
        {
            DirtyTracking.Attach(window, _dirty);
            UnsavedChangesGuard.Register(window, this);
        }

        public override void RefreshOnActivate()
        {
            if (!HasUnsavedChanges)
            {
                int? selectedId = SelectedEmployeeId;
                LoadEmployees();
                if (selectedId.HasValue)
                    SelectEmployeeById(selectedId.Value);
            }
            ApplyPendingShellRequest();
        }

        // معاملات المسار عند التهيئة وكل تحديث: employeeId يحدد
        // موظفًا آخر على النسخة نفسها، وintent=add يبدأ إضافة
        // بمسار زر الإضافة وصلاحيته — بلا دهس تعديل غير محفوظ.
        public override void ApplyShellParameters(
            SimpleAccountingAppNew.Services.Navigation.NavigationParameters parameters)
        {
            int? employeeId = parameters.GetInt(
                SimpleAccountingAppNew.Services.Navigation.ShellParameterKeys.EmployeeId);
            string? intent = parameters.GetString(
                SimpleAccountingAppNew.Services.Navigation.ShellParameterKeys.Intent);
            if (employeeId.HasValue
                && employeeId.Value != SelectedEmployeeId)
                _pendingEmployeeId = employeeId.Value;
            if (intent == SimpleAccountingAppNew.Services.Navigation.ShellIntents.Add)
                _pendingAddIntent = true;
            ApplyPendingShellRequest();
        }

        private void ApplyPendingShellRequest()
        {
            if (HasUnsavedChanges)
                return;
            if (_pendingEmployeeId.HasValue)
            {
                int employeeId = _pendingEmployeeId.Value;
                _pendingEmployeeId = null;
                _pendingAddIntent = false;
                LoadEmployees();
                SelectEmployeeById(employeeId);
                return;
            }
            if (_pendingAddIntent)
            {
                _pendingAddIntent = false;
                if (_canManageEmployees)
                    AddEmployee_Click(this, new RoutedEventArgs());
            }
        }

        // تنظيف نهائي فقط: سياق المحتوى الخاص يُصرَّف هنا لا عند
        // Unloaded، فلا يُكسر تحميل شاشة تالية.
        public override void OnHostClosing()
        {
            if (_hostClosingDone)
                return;
            _hostClosingDone = true;
            _dbContext.Dispose();
            // فك تتبع الاتساخ والاشتراكات مرة واحدة؛ Cleanup
            // يعيد الدخول هنا عبر delegate فيرجع بالحارس أعلاه.
            Cleanup();
        }

        private void SelectEmployeeById(int employeeId)
        {
            Employee? Find() => (EmployeesListBox.ItemsSource as System.Collections.IEnumerable)?
                .Cast<Employee>().FirstOrDefault(e => e.Id == employeeId);
            var employee = Find();
            if (employee == null && EmployeeFilterComboBox.SelectedIndex != 2)
            {
                // موظف سابق خارج فلتر «النشطون» الافتراضي — وسّعه للكل
                EmployeeFilterComboBox.SelectedIndex = 2; // يعيد التحميل
                employee = Find();
            }
            if (employee == null) return;
            EmployeesListBox.SelectedItem = employee;
            if (IsLoaded)
                EmployeesListBox.ScrollIntoView(employee);
            else
                _scrollToOnLoad = employee;
        }

        private void ApplyRoleMode()
        {
            bool attachmentsOnly = !_canManageEmployees;
            AddEmployeeButton.IsEnabled = _canManageEmployees;
            EditEmployeeButton.IsEnabled = _canManageEmployees;
            EndServiceButton.IsEnabled = _canManageEmployees;
            ReactivateButton.IsEnabled = _canManageEmployees;
            DeleteEmployeeButton.IsEnabled = _canManageEmployees;
            SaveButton.IsEnabled = _canManageEmployees;
            ChangePhotoButton.IsEnabled = _canManageEmployees;
            RemovePhotoButton.IsEnabled = _canManageEmployees &&
                PermissionService.CanCurrentUser(AppPermission.Delete);
            UploadIdCardButton.IsEnabled = _canManageAttachments;
            UploadCertificateButton.IsEnabled = _canManageAttachments;
            UploadContractButton.IsEnabled = _canManageAttachments;
            UploadOtherFileButton.IsEnabled = _canManageAttachments;
            // مسودة الرواتب تكشف الصافي وتُدخل مصروفات: إدارة موظفين + إضافة
            SalaryDraftButton.Visibility =
                _canManageEmployees &&
                PermissionService.CanCurrentUser(AppPermission.Create)
                    ? Visibility.Visible : Visibility.Collapsed;
            if (attachmentsOnly)
            {
                // العنوان على نافذة الـwrapper المستقلة فقط؛ المحتوى
                // يُنشأ قبل الاستضافة فلا HostWindow بعد، وداخل Shell
                // لا يُمس عنوان الـShell.
                Loaded += (_, _) =>
                {
                    if (!IsShellHosted && HostWindow != null)
                        HostWindow.Title = "مرفقات الموظفين";
                };
            }
        }

        private bool RequireManageEmployees() =>
            PermissionService.RequireOrWarn(AppPermission.ManageEmployees, HostWindow);


        /// <summary>
        /// [بند 16] مسودة رواتب الشهر: الموظفون الحاليون (نشط/إجازة)
        /// بصافيهم، ومن دُفع راتبه هذا الشهر معلَّم محظور التكرار.
        /// معاينة واختيار وتعديل وتأكيد صريح قبل أي إدخال،
        /// والإدخال بمسار الراتب الأصلي (مصروف مكتب فئة «رواتب
        /// الموظفين» + مرآة خزينة) عبر MonthlyDraftService.
        /// </summary>
        private void SalaryDraft_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees())
                return;
            if (!PermissionService.RequireOrWarn(AppPermission.Create, HostWindow))
                return;
            try
            {
                var today = DateTime.Today;
                var thisMonth = new DateTime(today.Year, today.Month, 1);
                var employees = _dbContext.Employees.AsNoTracking()
                    .Where(x => x.Status == EmployeeStatus.Active ||
                                x.Status == EmployeeStatus.OnLeave)
                    .OrderBy(x => x.Name)
                    .ToList();
                var existingThisMonth = _dbContext.OfficeExpenses.AsNoTracking()
                    .Where(x => x.Date >= thisMonth && x.Date < thisMonth.AddMonths(1))
                    .ToList();

                var rows = MonthlyDraftService.BuildSalaryDraft(
                    employees, existingThisMonth, today);
                if (rows.Count == 0)
                {
                    MessageBox.Show("لا يوجد موظفون حاليون (نشط أو في إجازة) لبناء مسودة رواتب.",
                        "مسودة رواتب الشهر", MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                var preview = new MonthlyDraftPreviewWindow(
                    $"مسودة رواتب {today.Month}/{today.Year} — معاينة",
                    "راتب كل موظف حالي بصافيه المسجل، كاش افتراضيًا وقابلًا للتعديل. " +
                    "من ظهر «دُفع هذا الشهر» محظور حتى لا يتكرر راتبه. " +
                    "الإدخال مصروف مكتب بفئة «رواتب الموظفين» بمرآة خزينة كالحفظ العادي.",
                    rows, existingThisMonth, MonthlyDraftKind.Salary,
                    r => MonthlyDraftService.ComputeBalanceWarnings(_dbContext, r))
                {
                    Owner = HostWindow
                };
                if (preview.ShowDialog() != true)
                    return;

                var (count, total) = MonthlyDraftService.ApplyDraft(
                    _dbContext, rows, MonthlyDraftKind.Salary,
                    CurrentUser.LoggedInUser?.EmployeeId,
                    CurrentUser.LoggedInUser?.Id,
                    CurrentUser.LoggedInUser?.Username);
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                MessageBox.Show(
                    $"أُدخل {count} راتب بإجمالي {total:N2} ج.م لشهر {today.Month}/{today.Year}.",
                    "مسودة رواتب الشهر", MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "مسودة رواتب الشهر", ex, "مسودة رواتب الشهر");
            }
        }

        private void LoadEmployees()
        {
            // الافتراضي: النشطون فقط (نشط/إجازة) — السابقون من فلتر «السابقون/الكل»
            int filter = EmployeeFilterComboBox?.SelectedIndex ?? 0;
            using (var context = new AppDbContext())
            {
                var query = context.Employees.AsQueryable();
                if (filter == 0)
                    query = query.Where(e => e.Status == EmployeeStatus.Active || e.Status == EmployeeStatus.OnLeave);
                else if (filter == 1)
                    query = query.Where(e => e.Status != EmployeeStatus.Active && e.Status != EmployeeStatus.OnLeave);
                _allEmployees = query.OrderBy(e => e.Name).ToList();
            }
            // بحث القائمة يبقى مطبقًا على الفلتر الجديد، ثم
            // مسح النموذج كما كان عند كل إعادة تحميل
            bool wasSuppressed = _suppressEmployeeSelectionChanged;
            _suppressEmployeeSelectionChanged = true;
            try
            {
                ApplyEmployeeSearch();
                EnableForm(false);
                ClearForm();
            }
            finally { _suppressEmployeeSelectionChanged = wasSuppressed; }
            // إعادة التحميل مسحت النموذج وخرجت من وضع التحرير:
            // لا يبقى الحارس مسلّحًا على نموذج معطّل.
            DisarmDirty();
        }

        // حقول بحث القائمة فقط: الاسم والوظيفة والهاتف والبريد
        // (ظاهرة أصلًا في نموذج الصفحة) — لا بطاقة/بنك/راتب/
        // تأمين ولا أسماء مرفقات، فلا يكشف البحث ما لا تعرضه الصفحة
        internal static IEnumerable<string?> EmployeeSearchFields(Employee employee) =>
            new[]
            {
                employee.Name,
                employee.JobTitle,
                employee.PhoneNumber,
                employee.Email
            };

        /// <summary>
        /// فلترة نقية لموظفي فلتر الحالة الحالي بتطبيع عربي موحد
        /// (من أول حرف، كل الكلمات AND) — بلا قاعدة بيانات وبلا
        /// أي تعديل على الموظفين أنفسهم.
        /// </summary>
        internal static List<Employee> FilterEmployees(
            IEnumerable<Employee> employees, string? query) =>
            employees
                .Where(e => GlobalSearchService.MatchesListQuery(
                    EmployeeSearchFields(e), query))
                .ToList();

        private void ApplyEmployeeSearch()
        {
            if (EmployeesListBox == null) return;
            var previouslySelected = EmployeesListBox.SelectedItem as Employee;
            var filtered = FilterEmployees(
                _allEmployees, SearchEmployeesTextBox?.Text);
            bool previouslyVisible = previouslySelected != null &&
                filtered.Contains(previouslySelected);

            bool wasSuppressed = _suppressEmployeeSelectionChanged;
            _suppressEmployeeSelectionChanged = true;
            try
            {
                EmployeesListBox.ItemsSource = filtered;
                EmployeesListBox.SelectedItem =
                    previouslyVisible ? previouslySelected : null;
            }
            finally { _suppressEmployeeSelectionChanged = wasSuppressed; }

            if (EmployeeSearchCountText != null)
                EmployeeSearchCountText.Text = GlobalSearchService.ResultCountText(
                    filtered.Count, _allEmployees.Count);
            if (NoEmployeesText != null)
            {
                NoEmployeesText.Text =
                    string.IsNullOrWhiteSpace(SearchEmployeesTextBox?.Text)
                        ? "لا يوجد موظفون ضمن هذا الفلتر"
                        : "لا موظفون مطابقون للبحث";
                NoEmployeesText.Visibility = filtered.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
            }

            // المحدد خرج من النتائج: لا تبقَ تفاصيله/مرفقاته معروضة
            // بلا تحديد — إلا أثناء إضافة/تعديل غير محفوظ (النموذج
            // مفعّل) فلا تُمسح كتابة المستخدم بسبب بحث في القائمة
            if (previouslySelected != null && !previouslyVisible &&
                NameTextBox?.IsEnabled != true)
            {
                ClearForm();
                EnableForm(false);
            }
        }

        private void SearchEmployeesTextBox_TextChanged(
            object sender, TextChangedEventArgs e) =>
            ApplyEmployeeSearch();

        private void EmployeeFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EmployeesListBox != null)
                LoadEmployees();
        }

        private void LoadCompanyLogo()
        {
            if (SettingsManager.CurrentSettings is not null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.LogoPath))
            {
                string logoPath = SettingsManager.CurrentSettings.LogoPath;
                if (File.Exists(logoPath))
                {
                    try
                    {
                        BitmapImage bitmap = new();
                        using (FileStream stream = File.OpenRead(logoPath))
                        {
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.StreamSource = stream;
                            bitmap.EndInit();
                        }
                        CompanyLogoImage.Source = bitmap;
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(HostWindow, "تحميل صورة الشعار", ex.InnerException ?? ex, "خطأ في الصورة");
                    }
                }
            }
        }

        private void EnableForm(bool enable)
        {
            _isEditingOrAdding = enable;
            // القائمة والبحث والفلتر وأزرار الإجراءات معطلة أثناء
            // الإضافة/التعديل حتى لا تغيّر التحديد فتدمر تعديلًا
            // غير محفوظ؛ الحفظ وحده مفعّل في هذا الوضع
            if (EmployeesListBox != null)
                EmployeesListBox.IsEnabled = !enable;
            if (SearchEmployeesTextBox != null)
                SearchEmployeesTextBox.IsEnabled = !enable;
            if (EmployeeFilterComboBox != null)
                EmployeeFilterComboBox.IsEnabled = !enable;
            AddEmployeeButton.IsEnabled = _canManageEmployees && !enable;
            EditEmployeeButton.IsEnabled = _canManageEmployees && !enable;
            EndServiceButton.IsEnabled = _canManageEmployees && !enable;
            ReactivateButton.IsEnabled = _canManageEmployees && !enable;
            DeleteEmployeeButton.IsEnabled = _canManageEmployees && !enable;
            SaveButton.IsEnabled = _canManageEmployees && enable;
            RefreshButton.IsEnabled = !enable;
            NameTextBox.IsEnabled = enable;
            JobTitleTextBox.IsEnabled = enable;
            BaseSalaryTextBox.IsEnabled = enable;
            HireDateTextBox.IsEnabled = enable;
            NetSalaryTextBox.IsEnabled = enable;
            PhoneNumberTextBox.IsEnabled = enable;
            EmailTextBox.IsEnabled = enable;
            InsuranceNumberTextBox.IsEnabled = enable;
            BankAccountNumberTextBox.IsEnabled = enable;
            IdCardNumberTextBox.IsEnabled = enable;
            AddressTextBox.IsEnabled = enable;
            NotesTextBox.IsEnabled = enable;
            OrganizationalStructureTextBox.IsEnabled = enable;
            PermissionsTextBox.IsEnabled = enable;
        }

        private void ClearForm()
        {
            // مسح برمجي للنموذج لا يُوسّخ الحارس ولا التتبع.
            using var suspension = SuspendDirtyTracking();
            NameTextBox.Text = string.Empty;
            JobTitleTextBox.Text = string.Empty;
            BaseSalaryTextBox.Text = string.Empty;
            HireDateTextBox.Text = string.Empty;
            NetSalaryTextBox.Text = string.Empty;
            PhoneNumberTextBox.Text = string.Empty;
            EmailTextBox.Text = string.Empty;
            InsuranceNumberTextBox.Text = string.Empty;
            BankAccountNumberTextBox.Text = string.Empty;
            IdCardNumberTextBox.Text = string.Empty;
            AddressTextBox.Text = string.Empty;
            NotesTextBox.Text = string.Empty;
            OrganizationalStructureTextBox.Text = string.Empty;
            PermissionsTextBox.Text = string.Empty;
            StatusTextBox.Text = string.Empty;
            EndDateTextBox.Text = string.Empty;
            EndReasonTextBox.Text = string.Empty;
            StatusBadgeText.Text = "نشط";
            StatusBadgeBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x27, 0xAE, 0x60));
            EmployeesListBox.SelectedItem = null;
            _currentEmployee = null;
            _pendingPhoto = null;
            EmployeePhotoImage.Source = null;
            NoPhotoText.Visibility = Visibility.Visible;
            _employeeFiles.Clear();
            LoadEmployeeFiles();
        }

        private void EmployeesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressEmployeeSelectionChanged) return;
            // تبديل التحديد أثناء تعديل غير محفوظ لا يفقده صامتًا:
            // تجاهل/بقاء، والبقاء يعيد التحديد السابق كما كان.
            if (_dirty.IsDirty
                && !SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                    HostWindow,
                    "توجد بيانات موظف معدّلة لم تُحفظ. تجاهلها والانتقال للموظف المحدد؟",
                    "تغييرات غير محفوظة",
                    yesText: "نعم، تجاهل", noText: "لا، البقاء"))
            {
                _suppressEmployeeSelectionChanged = true;
                try
                {
                    EmployeesListBox.SelectedItem =
                        e.RemovedItems.Count > 0 ? e.RemovedItems[0] : null;
                }
                finally
                {
                    _suppressEmployeeSelectionChanged = false;
                }
                return;
            }
            DisarmDirty();
            if (EmployeesListBox.SelectedItem is Employee selectedEmployee)
            {
                _currentEmployee = selectedEmployee;
                _pendingPhoto = null;
                EnableForm(false);
                NameTextBox.Text = selectedEmployee.Name;
                JobTitleTextBox.Text = selectedEmployee.JobTitle;
                // وضع المرفقات (المحاسب): الرواتب والتأمين والبنك
                // ورقم البطاقة لا تظهر — ليست جزءًا من صلاحيته
                BaseSalaryTextBox.Text = _canManageEmployees
                    ? selectedEmployee.BaseSalary.ToString() : "—";
                HireDateTextBox.Text = selectedEmployee.HireDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                NetSalaryTextBox.Text = _canManageEmployees
                    ? selectedEmployee.NetSalary.ToString() : "—";
                PhoneNumberTextBox.Text = selectedEmployee.PhoneNumber;
                EmailTextBox.Text = selectedEmployee.Email;
                InsuranceNumberTextBox.Text = _canManageEmployees
                    ? selectedEmployee.InsuranceNumber : "—";
                BankAccountNumberTextBox.Text = _canManageEmployees
                    ? selectedEmployee.BankAccountNumber : "—";
                IdCardNumberTextBox.Text = _canManageEmployees
                    ? selectedEmployee.IdCardNumber : "—";
                AddressTextBox.Text = selectedEmployee.Address;
                NotesTextBox.Text = selectedEmployee.Notes;
                OrganizationalStructureTextBox.Text = selectedEmployee.OrganizationalStructure;
                PermissionsTextBox.Text = selectedEmployee.Permissions;
                StatusTextBox.Text = selectedEmployee.StatusDisplay;
                EndDateTextBox.Text = selectedEmployee.EndDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                EndReasonTextBox.Text = selectedEmployee.EndReason;
                StatusBadgeText.Text = selectedEmployee.StatusDisplay;
                StatusBadgeBorder.Background = new System.Windows.Media.SolidColorBrush(
                    selectedEmployee.IsCurrentEmployee
                        ? System.Windows.Media.Color.FromRgb(0x27, 0xAE, 0x60)
                        : System.Windows.Media.Color.FromRgb(0x7F, 0x8C, 0x8D));
                LoadEmployeePhoto(selectedEmployee.Id);
                LoadEmployeeFiles(selectedEmployee.Id);
            }
            else
            {
                ClearForm();
                EnableForm(false);
            }
        }

        private void AddEmployee_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            ClearForm();
            EnableForm(true);
            _currentEmployee = new Employee();
            ArmDirty();
            NameTextBox.Focus();
        }

        private void EditEmployee_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            if (EmployeesListBox.SelectedItem is Employee selectedEmployee)
            {
                _currentEmployee = selectedEmployee;
                EnableForm(true);
                ArmDirty();
                NameTextBox.Focus();
            }
            else
            {
                MessageBox.Show("الرجاء تحديد موظف لتعديل بياناته.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e) =>
            SaveEmployee();

        /// <summary>
        /// حفظ بمسار الزر نفسه؛ true فقط إن حُفظ فعلًا. كل التحقق
        /// (الاسم/البريد/الراتبان/تاريخ التعيين) يتم على قيم
        /// محلية قبل إسناد أي حقل للموظف، ففشل تحقق لا يترك
        /// كائن القائمة معدّلًا جزئيًا يظهر ببيانات لم تُحفظ.
        /// </summary>
        private bool SaveEmployee()
        {
            if (!RequireManageEmployees()) return false;
            if (_currentEmployee is null)
            {
                MessageBox.Show("الرجاء الضغط على 'إضافة موظف' أو تحديد موظف لتعديله أولًا.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            string name = NameTextBox.Text.Trim();
            if (name.Length == 0)
            {
                MessageBox.Show("الرجاء إدخال اسم الموظف.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            string email = EmailTextBox.Text.Trim();
            if (email.Length > 0 &&
                !System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            {
                MessageBox.Show("البريد الإلكتروني غير صحيح.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (!decimal.TryParse(BaseSalaryTextBox.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal baseSalary) || baseSalary < 0)
            {
                MessageBox.Show("الرجاء إدخال قيمة صحيحة للراتب الأساسي.", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            if (!decimal.TryParse(NetSalaryTextBox.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal netSalary) || netSalary < 0)
            {
                MessageBox.Show("الرجاء إدخال قيمة صحيحة للراتب الصافي.", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            if (!DateTime.TryParse(HireDateTextBox.Text, out DateTime hireDate) || hireDate.Date > DateTime.Today)
            {
                MessageBox.Show("الرجاء إدخال تاريخ تعيين صحيح لا يتجاوز اليوم (مثال: 2023-10-26).", "خطأ في البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            if (netSalary > baseSalary &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("الراتب الصافي أكبر من الراتب الأساسي. هل تريد المتابعة؟", "تأكيد"))
            {
                return false;
            }

            // التحقق اكتمل: الآن فقط تُسند القيم للموظف
            _currentEmployee.Name = name;
            _currentEmployee.JobTitle = JobTitleTextBox.Text;
            _currentEmployee.PhoneNumber = PhoneNumberTextBox.Text;
            _currentEmployee.Email = email;
            _currentEmployee.InsuranceNumber = InsuranceNumberTextBox.Text;
            _currentEmployee.BankAccountNumber = BankAccountNumberTextBox.Text;
            _currentEmployee.IdCardNumber = IdCardNumberTextBox.Text;
            _currentEmployee.Address = AddressTextBox.Text;
            _currentEmployee.Notes = NotesTextBox.Text;
            _currentEmployee.OrganizationalStructure = OrganizationalStructureTextBox.Text;
            _currentEmployee.Permissions = PermissionsTextBox.Text;
            _currentEmployee.BaseSalary = baseSalary;
            _currentEmployee.NetSalary = netSalary;
            _currentEmployee.HireDate = hireDate;

            try
            {
                bool isNewEmployee = _currentEmployee.Id <= 0;
                using (var context = new AppDbContext())
                {
                    if (_currentEmployee.Id > 0)
                    {
                        var existingEmployee = context.Employees.Find(_currentEmployee.Id);
                        if (existingEmployee == null)
                        {
                            MessageBox.Show("لم يتم العثور على الموظف في قاعدة البيانات.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                            return false;
                        }
                        existingEmployee.Name = _currentEmployee.Name;
                        existingEmployee.JobTitle = _currentEmployee.JobTitle;
                        existingEmployee.PhoneNumber = _currentEmployee.PhoneNumber;
                        existingEmployee.Email = _currentEmployee.Email;
                        existingEmployee.InsuranceNumber = _currentEmployee.InsuranceNumber;
                        existingEmployee.BankAccountNumber = _currentEmployee.BankAccountNumber;
                        existingEmployee.IdCardNumber = _currentEmployee.IdCardNumber;
                        existingEmployee.Address = _currentEmployee.Address;
                        existingEmployee.Notes = _currentEmployee.Notes;
                        existingEmployee.OrganizationalStructure = _currentEmployee.OrganizationalStructure;
                        existingEmployee.Permissions = _currentEmployee.Permissions;
                        existingEmployee.BaseSalary = _currentEmployee.BaseSalary;
                        existingEmployee.NetSalary = _currentEmployee.NetSalary;
                        existingEmployee.HireDate = _currentEmployee.HireDate;
                        context.Employees.Update(existingEmployee);
                    }
                    else
                    {
                        context.Employees.Add(_currentEmployee);
                    }
                    context.SaveChanges();
                }
                int savedEmployeeId = _currentEmployee.Id;

                // صورة مختارة قبل حفظ موظف جديد: تدخل القاعدة الآن.
                // فشلها لا يمسحها: تبقى معلقة ويبقى النموذج في وضع
                // التعديل حتى يعيد الحفظ محاولتها بدل ضياعها صامتًا
                bool photoFailed = false;
                if (_pendingPhoto is { } pending && savedEmployeeId > 0)
                {
                    try
                    {
                        using var photoContext = new AppDbContext();
                        EmployeeAttachmentService.SetPersonalPhoto(
                            photoContext, savedEmployeeId,
                            pending.FileName, pending.Bytes);
                        _pendingPhoto = null;
                    }
                    catch (Exception photoEx)
                    {
                        photoFailed = true;
                        MessageBox.Show(
                            "حُفظت بيانات الموظف لكن تعذر حفظ الصورة داخل القاعدة.\n" +
                            "الصورة ما زالت مختارة؛ اضغط «حفظ البيانات» مرة أخرى لإعادة محاولة حفظها، أو غيّرها من «تغيير الصورة».\n\n" +
                            ArabicError.Format("حفظ الصورة", photoEx),
                            "الصورة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }

                if (!photoFailed)
                    MessageBox.Show(isNewEmployee ? "تم حفظ الموظف الجديد بنجاح." : "تم تعديل بيانات الموظف بنجاح.",
                        "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);

                var pendingPhoto = _pendingPhoto;
                DisarmDirty();
                LoadEmployees();
                // إعادة تحديد الموظف المحفوظ حتى لا تبقى الواجهة
                // بلا تحديد أو على كائن قديم منفصل؛ بحث قائم يخفيه
                // يُمسح حتى يظهر ويُحدَّد
                SelectEmployeeById(savedEmployeeId);
                if (EmployeesListBox.SelectedItem is not Employee selected
                    || selected.Id != savedEmployeeId)
                {
                    if (!string.IsNullOrEmpty(SearchEmployeesTextBox.Text))
                    {
                        SearchEmployeesTextBox.Text = string.Empty;
                        SelectEmployeeById(savedEmployeeId);
                    }
                }
                if (photoFailed)
                {
                    // الصورة المعلقة نجت من إعادة التحميل/التحديد،
                    // والنموذج يعود لوضع التعديل لإعادة المحاولة
                    _pendingPhoto = pendingPhoto;
                    if (_pendingPhoto is { } kept)
                        ShowPhotoBytes(kept.Bytes);
                    EnableForm(true);
                    ArmDirty();
                    MarkDirtyBoth();
                    return false;
                }
                EnableForm(false);
                return true;
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ بيانات الموظف", ex.InnerException ?? ex);
                return false;
            }
        }

        private void DeleteEmployee_Click(object sender, RoutedEventArgs e)
        {
            // مطابقة الزر والمعالج: الزر معطّل بلا إدارة موظفين،
            // فالمعالج يطلبها مع صلاحية الحذف القائمة.
            if (!RequireManageEmployees()) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, HostWindow))
                return;
            if (EmployeesListBox.SelectedItem is Employee selectedEmployee)
            {
                if (SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف الموظف {selectedEmployee.Name}؟", "تأكيد الحذف", yesText: "نعم، احذف"))
                {
                    try
                    {
                        using (var context = new AppDbContext())
                        {
                            int treasuryCount = context.TreasuryTransactions.Count(t => t.EmployeeId == selectedEmployee.Id);
                            int transactionsCount = context.Transactions.Count(t => t.EmployeeId == selectedEmployee.Id);
                            int supplierPaymentsCount = context.SupplierPayments.Count(sp => sp.EmployeeId == selectedEmployee.Id);
                            int filesCount = context.EmployeeFiles.Count(f => f.EmployeeId == selectedEmployee.Id);
                            int usersCount = context.Users.Count(u => u.EmployeeId == selectedEmployee.Id);
                            if (treasuryCount > 0 || transactionsCount > 0 || supplierPaymentsCount > 0 || filesCount > 0 || usersCount > 0)
                            {
                                MessageBox.Show(
                                    $"لا يمكن حذف الموظف نهائيًا لوجود تاريخ مرتبط به: {treasuryCount} حركة خزينة، {transactionsCount} حركة حسابات، {supplierPaymentsCount} دفعة موردين (عهدة)، {filesCount} ملف، {usersCount} حساب مستخدم.\nاستخدم زر «إنهاء الخدمة» بدل الحذف: بياناته وتاريخه يفضلان محفوظين، ولن يظهر في قوائم الموظفين النشطين أو العهد.",
                                    "حذف غير ممكن", MessageBoxButton.OK, MessageBoxImage.Warning);
                                return;
                            }

                            var employee = context.Employees.Find(selectedEmployee.Id);
                            if (employee != null)
                            {
                                context.Employees.Remove(employee);
                                context.SaveChanges();
                            }
                        }
                        LoadEmployees();
                        ClearForm();
                        MessageBox.Show("تم حذف الموظف بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(HostWindow, "حذف الموظف", ex.InnerException ?? ex);
                    }
                }
            }
            else
            {
                MessageBox.Show("الرجاء تحديد موظف لحذفه.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }


        // ===== دورة حياة الموظف: إنهاء الخدمة / إعادة التفعيل =====
        private void EndService_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            if (EmployeesListBox.SelectedItem is not Employee selected)
            {
                MessageBox.Show("الرجاء تحديد موظف أولًا.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!selected.IsCurrentEmployee)
            {
                MessageBox.Show("هذا الموظف سابق بالفعل. استخدم «إعادة تفعيل» إذا رجع للعمل.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new Window
            {
                Title = $"إنهاء خدمة: {selected.Name}",
                Width = 420, Height = 340,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = HostWindow,
                FlowDirection = FlowDirection.RightToLeft,
                ResizeMode = ResizeMode.NoResize,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2C, 0x3E, 0x50))
            };
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock { Text = "نوع إنهاء الخدمة:", Foreground = System.Windows.Media.Brushes.White, FontSize = 14, Margin = new Thickness(0, 0, 0, 6) });
            var typeCombo = new ComboBox { Height = 34, FontSize = 14 };
            typeCombo.Items.Add("مستقيل");
            typeCombo.Items.Add("منتهي خدمته");
            typeCombo.Items.Add("متقاعد");
            typeCombo.Items.Add("إجازة");
            typeCombo.SelectedIndex = 0;
            panel.Children.Add(typeCombo);
            panel.Children.Add(new TextBlock { Text = "تاريخ الانتهاء:", Foreground = System.Windows.Media.Brushes.White, FontSize = 14, Margin = new Thickness(0, 14, 0, 6) });
            var datePicker = new DatePicker { SelectedDate = DateTime.Today, Height = 34, FontSize = 14 };
            panel.Children.Add(datePicker);
            panel.Children.Add(new TextBlock { Text = "السبب (اختياري):", Foreground = System.Windows.Media.Brushes.White, FontSize = 14, Margin = new Thickness(0, 14, 0, 6) });
            var reasonBox = new TextBox { Height = 34, FontSize = 14 };
            panel.Children.Add(reasonBox);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
            var okButton = new Button { Content = "تأكيد", Width = 110, Height = 38, Margin = new Thickness(6), Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8E, 0x44, 0xAD)), Foreground = System.Windows.Media.Brushes.White, FontWeight = FontWeights.Bold };
            var cancelButton = new Button { Content = "إلغاء", Width = 110, Height = 38, Margin = new Thickness(6) };
            buttons.Children.Add(okButton);
            buttons.Children.Add(cancelButton);
            panel.Children.Add(buttons);
            dialog.Content = panel;

            bool confirmed = false;
            okButton.Click += (_, _) => { confirmed = true; dialog.Close(); };
            cancelButton.Click += (_, _) => dialog.Close();
            dialog.ShowDialog();
            if (!confirmed) return;

            var newStatus = typeCombo.SelectedIndex switch
            {
                0 => EmployeeStatus.Resigned,
                1 => EmployeeStatus.Terminated,
                2 => EmployeeStatus.Retired,
                _ => EmployeeStatus.OnLeave
            };
            try
            {
                using var context = new AppDbContext();
                var employee = context.Employees.Find(selected.Id);
                if (employee == null) return;
                employee.Status = newStatus;
                if (newStatus != EmployeeStatus.OnLeave)
                {
                    employee.EndDate = datePicker.SelectedDate ?? DateTime.Today;
                    employee.EndReason = string.IsNullOrWhiteSpace(reasonBox.Text) ? null : reasonBox.Text.Trim();
                }
                context.SaveChanges();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تغيير حالة الموظف", ex.InnerException ?? ex);
                return;
            }
            MessageBox.Show(newStatus == EmployeeStatus.OnLeave
                ? "تم تسجيل الموظف في إجازة."
                : "تم إنهاء خدمة الموظف. بياناته وتاريخه محفوظان، ولن يظهر في النشطين أو قوائم العهد.",
                "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            LoadEmployees();
        }

        private void Reactivate_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            if (EmployeesListBox.SelectedItem is not Employee selected)
            {
                MessageBox.Show("الرجاء تحديد موظف أولًا (من فلتر «السابقون» أو «الكل»).", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (selected.Status == EmployeeStatus.Active)
            {
                MessageBox.Show("هذا الموظف نشط بالفعل.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask($"إعادة تفعيل {selected.Name} كموظف نشط؟\nسيبقى تاريخ انتهاء خدمته السابق وسببه محفوظين في ملفه.", "تأكيد إعادة التفعيل"))
                return;
            try
            {
                using var context = new AppDbContext();
                var employee = context.Employees.Find(selected.Id);
                if (employee == null) return;
                employee.Status = EmployeeStatus.Active; // EndDate/EndReason يبقيان كسجل تاريخي
                context.SaveChanges();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إعادة تفعيل الموظف", ex.InnerException ?? ex);
                return;
            }
            MessageBox.Show("تمت إعادة تفعيل الموظف.", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            LoadEmployees();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            LoadEmployees();
            ClearForm();
            EnableForm(false);
            MessageBox.Show("تم تحديث قائمة الموظفين بنجاح.", "تحديث", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void HomePage_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home, null, () => new HomePage());
        }

        private void PreviousPage_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home, null, () => new HomePage());
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }

        // ===== الصورة الشخصية داخل القاعدة =====
        private void ChangePhoto_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            if (_currentEmployee is null)
            {
                MessageBox.Show("الرجاء إضافة أو تحديد موظف أولًا.", "تحذير",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var openFileDialog = new OpenFileDialog
            {
                Filter = "ملفات الصور|*.jpg;*.jpeg;*.png;*.bmp",
                Title = "اختر صورة الموظف"
            };
            if (openFileDialog.ShowDialog() != true)
                return;

            try
            {
                byte[] bytes = EmployeeAttachmentService.ReadInputFile(openFileDialog.FileName);
                string fileName = Path.GetFileName(openFileDialog.FileName);
                // تحقق وضغط مبكر حتى يظهر أي رفض قبل الحفظ
                EmployeeAttachmentService.Prepare(
                    fileName, bytes, EmployeeAttachmentType.PersonalPhoto);

                if (_currentEmployee.Id > 0)
                {
                    using var context = new AppDbContext();
                    EmployeeAttachmentService.SetPersonalPhoto(
                        context, _currentEmployee.Id, fileName, bytes);
                    _pendingPhoto = null;
                    LoadEmployeePhoto(_currentEmployee.Id);
                    LoadEmployeeFiles(_currentEmployee.Id);
                    MessageBox.Show("حُفظت الصورة الشخصية داخل قاعدة البيانات.",
                        "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    _pendingPhoto = (fileName, bytes);
                    MarkDirtyBoth();
                    ShowPhotoBytes(bytes);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "الصورة الشخصية", ex, "الصورة الشخصية");
            }
        }

        private void RemovePhoto_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireManageEmployees()) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, HostWindow))
                return;
            if (_currentEmployee is null)
                return;
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask("حذف الصورة الشخصية نهائيًا من قاعدة البيانات؟", "تأكيد الحذف", yesText: "نعم، احذف"))
                return;
            try
            {
                _pendingPhoto = null;
                if (_currentEmployee.Id > 0)
                {
                    using var context = new AppDbContext();
                    EmployeeAttachmentService.RemovePersonalPhoto(
                        context, _currentEmployee.Id);
                    LoadEmployeeFiles(_currentEmployee.Id);
                }
                EmployeePhotoImage.Source = null;
                NoPhotoText.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حذف الصورة", ex, "حذف الصورة");
            }
        }

        /// <summary>الصورة من القاعدة أولًا (وإلا المسار القديم إن وُجد ملفه).</summary>
        private void LoadEmployeePhoto(int employeeId)
        {
            byte[]? bytes = null;
            if (employeeId > 0 && _canViewAttachments)
            {
                using var context = new AppDbContext();
                bytes = EmployeeAttachmentService.GetPersonalPhotoBytes(
                    context, employeeId);
            }
            ShowPhotoBytes(bytes);
        }

        private void ShowPhotoBytes(byte[]? bytes)
        {
            if (bytes is { Length: > 0 })
            {
                try
                {
                    var bitmap = new BitmapImage();
                    using (var stream = new MemoryStream(bytes))
                    {
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = stream;
                        bitmap.EndInit();
                    }
                    bitmap.Freeze();
                    EmployeePhotoImage.Source = bitmap;
                    NoPhotoText.Visibility = Visibility.Collapsed;
                    return;
                }
                catch
                {
                    // صورة غير قابلة للعرض: نعرض «لا توجد صورة»
                }
            }
            EmployeePhotoImage.Source = null;
            NoPhotoText.Visibility = Visibility.Visible;
        }

        // ===== مرفقات الموظف داخل القاعدة =====
        private void LoadEmployeeFiles(int employeeId = 0)
        {
            if (!_canViewAttachments)
            {
                _employeeFiles = new List<EmployeeAttachmentInfo>();
                EmployeeFilesListView.ItemsSource = null;
                NoFilesText.Text = "لا صلاحية لعرض مرفقات الموظفين";
                NoFilesText.Visibility = Visibility.Visible;
                return;
            }

            if (employeeId > 0)
            {
                using var context = new AppDbContext();
                _employeeFiles = EmployeeAttachmentService.ListForEmployee(
                    context, employeeId);
            }
            else
            {
                _employeeFiles = new List<EmployeeAttachmentInfo>();
            }

            EmployeeFilesListView.ItemsSource = _employeeFiles;
            NoFilesText.Text = "لا توجد مرفقات لهذا الموظف";
            NoFilesText.Visibility = _employeeFiles.Any()
                ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UploadIdCard_Click(object sender, RoutedEventArgs e) =>
            UploadFile(EmployeeAttachmentType.IdCard);

        private void UploadCertificate_Click(object sender, RoutedEventArgs e) =>
            UploadFile(EmployeeAttachmentType.QualificationCertificate);

        private void UploadContract_Click(object sender, RoutedEventArgs e) =>
            UploadFile(EmployeeAttachmentType.EmploymentContract);

        private void UploadOtherFile_Click(object sender, RoutedEventArgs e) =>
            UploadFile(EmployeeAttachmentType.Other);

        private void UploadFile(EmployeeAttachmentType type)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageEmployeeAttachments, HostWindow))
                return;
            if (_currentEmployee == null || _currentEmployee.Id == 0)
            {
                MessageBox.Show("الرجاء إضافة أو تحديد موظف محفوظ أولًا.", "تحذير",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var openFileDialog = new OpenFileDialog
            {
                // قائمة بيضاء: صور/PDF/مستندات آمنة فقط، والخدمة
                // ترفض خارجها أيضًا لو تغير الفلتر
                Filter = EmployeeAttachmentService.OpenFileDialogFilter,
                Title = $"اختر ملف {EmployeeFile.DisplayName(type)}"
            };
            if (openFileDialog.ShowDialog() != true)
                return;

            try
            {
                byte[] bytes = EmployeeAttachmentService.ReadInputFile(openFileDialog.FileName);
                using var context = new AppDbContext();
                var added = EmployeeAttachmentService.Add(
                    context, _currentEmployee.Id, type,
                    Path.GetFileName(openFileDialog.FileName), bytes);
                LoadEmployeeFiles(_currentEmployee.Id);
                MessageBox.Show(
                    $"حُفظ مرفق «{added.FileName}» ({added.TypeDisplay}، " +
                    $"{added.SizeDisplay}) داخل قاعدة البيانات.",
                    "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إضافة مرفق", ex, "إضافة مرفق");
            }
        }

        private EmployeeAttachmentInfo? AttachmentFromTag(object sender) =>
            sender is Button button && button.Tag is int id
                ? _employeeFiles.FirstOrDefault(f => f.Id == id)
                : null;

        private void ViewFile_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageEmployeeAttachments, HostWindow))
                return;
            var info = AttachmentFromTag(sender);
            if (info is null) return;
            // مرفق قديم خارج القائمة البيضاء (تنفيذي/سكربت/أرشيف):
            // لا يُفتح ولا يُشغَّل بـUseShellExecute أبدًا — تنزيل
            // فقط بعد تحذير صريح إن أراد المستخدم.
            if (!EmployeeAttachmentService.IsSafeToOpen(info.FileName))
            {
                if (SimpleAccountingAppNew.Services.SafeConfirm.Ask($"المرفق «{info.FileName}» ليس صورة أو PDF أو مستندًا آمنًا، " + "لذلك لن يفتحه البرنامج أو يشغّله حمايةً للجهاز.\n\n" + "هل تريد تنزيله فقط إلى ملف تختاره؟ لا تشغّله إلا إن كنت " + "متأكدًا تمامًا من مصدره.", "تحذير: مرفق غير آمن للفتح"))
                    DownloadFile_Click(sender, e);
                return;
            }
            try
            {
                using var context = new AppDbContext();
                var content = EmployeeAttachmentService.GetContent(context, info.Id);
                // نسخة مؤقتة للفتح بالبرنامج الافتراضي — المحتوى
                // الأصلي يبقى داخل القاعدة
                string tempDir = Path.Combine(
                    AppProfile.TempRoot, "TripleA_EmployeeAttachments");
                Directory.CreateDirectory(tempDir);
                string tempPath = Path.Combine(tempDir,
                    $"{info.Id}_{SanitizeFileName(content.FileName)}");
                File.WriteAllBytes(tempPath, content.Bytes);
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = tempPath,
                        UseShellExecute = true
                    });
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح المرفق", ex, "فتح المرفق");
            }
        }

        private void DownloadFile_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageEmployeeAttachments, HostWindow))
                return;
            var info = AttachmentFromTag(sender);
            if (info is null) return;
            // تنزيل مرفق قديم خارج القائمة البيضاء بتحذير صريح فقط
            if (!EmployeeAttachmentService.IsSafeToOpen(info.FileName) &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"المرفق «{info.FileName}» ليس صورة أو PDF أو مستندًا آمنًا، " + "وقد يكون ملفًا تنفيذيًا أو سكربتًا. سيُنزَّل فقط ولن يشغّله " + "البرنامج.\n\nهل أنت متأكد أنك تريد تنزيله؟ لا تشغّله إلا " + "إن كنت متأكدًا تمامًا من مصدره.", "تحذير: تنزيل مرفق غير آمن"))
                return;
            try
            {
                using var context = new AppDbContext();
                var content = EmployeeAttachmentService.GetContent(context, info.Id);
                var saveDialog = new SaveFileDialog
                {
                    FileName = content.FileName,
                    Title = "تنزيل المرفق"
                };
                if (saveDialog.ShowDialog() != true)
                    return;
                File.WriteAllBytes(saveDialog.FileName, content.Bytes);
                MessageBox.Show($"نُزّل المرفق «{content.FileName}» بنجاح.",
                    "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تنزيل المرفق", ex, "تنزيل المرفق");
            }
        }

        private void DeleteFile_Click(object sender, RoutedEventArgs e)
        {
            // حذف المرفقات للمدير فقط
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, HostWindow))
                return;
            var info = AttachmentFromTag(sender);
            if (info is null) return;
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask($"حذف المرفق «{info.FileName}» ({info.TypeDisplay}) " + "نهائيًا من قاعدة البيانات؟", "تأكيد الحذف", yesText: "نعم، احذف"))
                return;
            try
            {
                using var context = new AppDbContext();
                EmployeeAttachmentService.Delete(context, info.Id);
                if (_currentEmployee != null)
                {
                    LoadEmployeeFiles(_currentEmployee.Id);
                    if (info.Type == EmployeeAttachmentType.PersonalPhoto)
                        LoadEmployeePhoto(_currentEmployee.Id);
                }
                MessageBox.Show("حُذف المرفق.", "تم",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حذف المرفق", ex, "حذف المرفق");
            }
        }

        private static string SanitizeFileName(string fileName)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars())
                fileName = fileName.Replace(invalid, '_');
            return fileName;
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home, null, () => new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }
    }
}