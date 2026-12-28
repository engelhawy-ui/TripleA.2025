using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Services;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

using SimpleAccountingAppNew.Views.Ui;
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
            RegisterShellChrome(HomeButton, ExitButton, HomeBottomButton, BottomExitButton );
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
                    AppDialogs.Show("لا يوجد موظفون حاليون (نشط أو في إجازة) لبناء مسودة رواتب.",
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
                AppDialogs.Show(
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
    }
}
