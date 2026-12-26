// ClientsPageContent.Shell.cs — وجه استضافة محتوى العملاء في
// الـShell (W3-wire): عقد دورة الحياة والحارس الرسمي
// (IShellPageLifecycle + IShellDirtySource من
// Services/Navigation/ShellRoute.cs)، تحميل async بدل منشئ
// متزامن، وتنفيذ بارامترات الرابط العميق (clientId و
// intent=add) فعليًا بعد اكتمال التحميل لا قبولًا صامتًا.
//
// الحارس: المحتوى لا يسجّل نفسه على نافذة الاستضافة أبدًا —
// التسجيل على نافذة الـShell كان يستولي على حارس إغلاقها كلها
// ويبقى بعد مغادرة الصفحة (تسريب + سؤال مزدوج/خاطئ). كلاسيكيًا
// الـwrapper (ClientsPage) مسجّل بنفسه، ومستضافًا يسأل محوّل
// W1 عبر IShellDirtySource عند التنقل وإغلاق الـShell — سؤال
// واحد من الحوار المركزي نفسه. تتبع الاتساخ يُربط على المحتوى
// نفسه (أحداث موجّهة تصعد من أحفاده) ويُفك عند Unloaded/Dispose
// فلا اشتراكات معلّقة على نافذة المضيف.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Controls;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew
{
    public partial class ClientsPageContent :
        IShellPageLifecycle, IShellDirtySource
    {
        private bool _shellHosted;
        private bool _shellDisposed;
        private bool _dataLoaded;
        private Task? _loadTask;
        private CancellationTokenSource? _loadCts;
        private int? _pendingClientId;
        private bool _pendingAddIntent;
        private bool _refreshPending;
        private bool _dirtyTrackingAttached;

        // معالجات مسمّاة حتى تُفك بعينها عند الإزالة من الشجرة
        private TextChangedEventHandler? _dirtyTextHandler;
        private SelectionChangedEventHandler? _dirtySelectionHandler;
        private RoutedEventHandler? _dirtyCheckedHandler;
        private RoutedEventHandler? _dirtyUncheckedHandler;
        private EventHandler<SelectionChangedEventArgs>? _dirtyDateHandler;
        private RoutedEventHandler? _dirtyPasswordHandler;

        /// <summary>هل البيانات الأولية محمّلة فعلًا (لا مجرد منشئ)؟</summary>
        public bool IsShellDataLoaded => _dataLoaded;

        /// <summary>العميل المحدد حاليًا في القائمة إن وُجد.</summary>
        public int? SelectedClientId => CurrentClient?.ID;

        // ---------- عقد دورة حياة الـShell ----------

        public void OnShellInitialize(NavigationParameters parameters)
        {
            _shellHosted = true;
            ApplyShellParameters(parameters);
            if (IsLoaded)
                _ = EnsureDataLoadedAsync(forceReload: false);
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            _shellHosted = true;
            ApplyShellParameters(parameters);
            // إضافة/تعديل جارٍ: حارس المغادرة حسم الاتساخ قبل
            // الوصول هنا، لكن إعادة التحميل فوق نموذج مفتوح
            // (حتى نظيف) تدمّره — تُترك الصفحة كما هي.
            if (_isAddingNewClient || _isEditMode)
            {
                _pendingAddIntent = false;
                return;
            }
            if (IsLoaded)
                _ = EnsureDataLoadedAsync(forceReload: true);
            else
                _refreshPending = true;
        }

        public void OnShellDispose()
        {
            if (_shellDisposed)
                return;
            _shellDisposed = true;
            _pendingAddIntent = false;
            _pendingClientId = null;
            CancelLoad();
            DetachDirtyTracking();
            Loaded -= ClientsContent_Loaded;
            Unloaded -= ClientsContent_Unloaded;
        }

        private void ApplyShellParameters(NavigationParameters parameters)
        {
            int? clientId = parameters.GetInt(ShellParameterKeys.ClientId);
            if (clientId.HasValue)
                _pendingClientId = clientId;
            if (string.Equals(
                    parameters.GetString(ShellParameterKeys.Intent),
                    ShellIntents.Add, StringComparison.Ordinal))
                _pendingAddIntent = true;
        }

        // ---------- Loaded/Unloaded (كلاسيكي ومستضاف معًا) ----------

        private void ClientsContent_Loaded(object sender, RoutedEventArgs e)
        {
            if (_shellDisposed)
                return;
            AttachDirtyTracking();
            bool forceReload = _refreshPending;
            _refreshPending = false;
            _ = EnsureDataLoadedAsync(forceReload);
        }

        private void ClientsContent_Unloaded(object sender, RoutedEventArgs e)
        {
            // إزالة من الشجرة: فك تتبع الاتساخ وإلغاء تحميل لم
            // يكتمل حتى لا يلمس واجهة غادرها المستخدم. البيانات
            // المكتملة تبقى لعودة Reuse، والتحديث عند Refresh.
            DetachDirtyTracking();
            if (_loadTask is { IsCompleted: false })
            {
                CancelLoad();
                // تحميل أُلغي بالمغادرة يُعاد عند العودة بدل
                // عرض بيانات نصف محدّثة كأنها طازجة
                _refreshPending = _dataLoaded;
            }
        }

        // ---------- تحميل async ----------

        /// <summary>
        /// تحميل أولي/تحديث واحد في كل مرة: طلبات متزامنة
        /// (Initialize + Loaded + Refresh) تشترك في المهمة نفسها،
        /// وبعد اكتمالها تُنفَّذ البارامترات المعلّقة (تحديد
        /// عميل ثم intent=add) على البيانات الفعلية.
        /// </summary>
        internal Task EnsureDataLoadedAsync(bool forceReload)
        {
            if (_shellDisposed)
                return Task.CompletedTask;
            if (_loadTask is { IsCompleted: false })
                return _loadTask;
            if (_dataLoaded && !forceReload)
            {
                ApplyPendingSelectionAndIntent();
                return Task.CompletedTask;
            }
            _loadTask = LoadDataAsync();
            return _loadTask;
        }

        private async Task LoadDataAsync()
        {
            CancelLoad();
            var cts = new CancellationTokenSource();
            _loadCts = cts;
            CancellationToken token = cts.Token;
            int? previouslySelectedId = CurrentClient?.ID;
            try
            {
                // إصلاحا الأكواد القائمان بنفس ترتيبهما ومنطقهما،
                // خارج خيط الواجهة (سياقاتهما تُنشأ داخلهما).
                await Task.Run(() =>
                {
                    UpdateOldClientCodes();
                    FixDuplicateClientCodes();
                }, token);

                List<Client> clients;
                List<Engineer> engineers;
                List<LicenseCity> cities;
                List<LicenseActivity> activities;
                List<LicenseCostItem> priceRows;
                using (var dbContext = new AppDbContext())
                {
                    clients = await dbContext.Clients
                        .Include(c => c.Engineer)
                        .Include(c => c.SoilConsultantEngineer)
                        .Include(c => c.LicenseCity)
                        .Include(c => c.LicenseActivity)
                        .OrderBy(c => c.OwnerName)
                        .ToListAsync(token);
                    engineers = await dbContext.Engineers
                        .OrderBy(e => e.Name).ToListAsync(token);
                    cities = await dbContext.LicenseCities.AsNoTracking()
                        .OrderBy(c => c.Name).ToListAsync(token);
                    activities = await dbContext.LicenseActivities
                        .AsNoTracking().OrderBy(a => a.Name)
                        .ToListAsync(token);
                    priceRows = await dbContext.LicenseCostItems
                        .AsNoTracking().ToListAsync(token);
                }

                token.ThrowIfCancellationRequested();
                if (_shellDisposed)
                    return;

                // التطبيق على خيط الواجهة بنفس تعبئة المسارات
                // المتزامنة القائمة (LoadAllClients/LoadEngineers/
                // LoadLicensePricing) حرفيًا.
                _allClients.Clear();
                foreach (Client client in clients)
                {
                    client.BackfillLandWidth();
                    _allClients.Add(client);
                }
                ClientsListBox.ItemsSource = _allClients;

                Engineers.Clear();
                Engineers.Add(new Engineer { Id = 0, Name = "— بدون —" });
                foreach (Engineer engineer in engineers)
                    Engineers.Add(engineer);

                _licenseCities = cities;
                _licenseActivities = activities;
                _licensePriceRows = priceRows;
                _loadingLicensePricing = true;
                LicenseCityComboBox.ItemsSource =
                    _licenseCities.Where(c => c.IsActive).ToList();
                _loadingLicensePricing = false;

                _dataLoaded = true;

                // تحديث بلا بارامتر عميل: استعادة التحديد السابق
                // على الكائنات الطازجة إن بقي العميل موجودًا
                if (!_pendingClientId.HasValue
                    && previouslySelectedId.HasValue
                    && !_isAddingNewClient && !_isEditMode)
                {
                    Client? reselected = _allClients.FirstOrDefault(
                        c => c.ID == previouslySelectedId.Value);
                    ClientsListBox.SelectedItem = reselected;
                    if (reselected != null)
                        ClientsListBox.ScrollIntoView(reselected);
                }

                ApplyPendingSelectionAndIntent();
            }
            catch (OperationCanceledException)
            {
                // مغادرة/إلغاء مقصود — لا رسالة ولا لمس واجهة
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested && !_shellDisposed)
                    MessageBox.Show(
                        $"حدث خطأ أثناء تحميل العملاء: {ex.Message}",
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (ReferenceEquals(_loadCts, cts))
                    _loadCts = null;
            }
        }

        private void CancelLoad()
        {
            // إلغاء فقط بلا Dispose: المهمة الجارية ممسكة بالرمز
            _loadCts?.Cancel();
            _loadCts = null;
        }

        /// <summary>
        /// تنفيذ ما طلبه المسار فعلًا على بيانات محمّلة: تحديد
        /// العميل المطلوب في القائمة (فتظهر تفاصيله)، ثم فتح
        /// إضافة عميل عند intent=add بمسار الزر القائم وصلاحية
        /// Create. محاولة واحدة: الممنوع/المشغول لا يعاد لاحقًا
        /// بصمت فوق عمل آخر.
        /// </summary>
        private void ApplyPendingSelectionAndIntent()
        {
            if (!_dataLoaded || _shellDisposed)
                return;
            if (_pendingClientId.HasValue
                && !_isAddingNewClient && !_isEditMode)
            {
                Client? preselected = _allClients.FirstOrDefault(
                    c => c.ID == _pendingClientId.Value);
                // معرف غير موجود: لا تحديد (ولا تحديد قديم
                // معلّق على كائنات ما قبل إعادة التحميل)
                ClientsListBox.SelectedItem = preselected;
                if (preselected != null)
                    ClientsListBox.ScrollIntoView(preselected);
                _pendingClientId = null;
            }
            if (_pendingAddIntent)
            {
                _pendingAddIntent = false;
                TryStartAddIntent();
            }
        }

        // ---------- تتبع الاتساخ على المحتوى نفسه ----------

        // نفس قواعد DirtyTracking.Attach القائمة (استثناء البحث/
        // للقراءة فقط/تحديد القوائم) لكن مربوطة بالمحتوى لا
        // بنافذة المضيف، وبمعالجات مسمّاة تُفك عند الإزالة.
        // يُطلب من W1 تعميم DirtyTracking على FrameworkElement
        // مع Detach لحذف هذا التكرار (انظر تقرير W3-wire).
        private void AttachDirtyTracking()
        {
            if (_dirtyTrackingAttached)
                return;
            _dirtyTrackingAttached = true;

            _dirtyTextHandler = (_, e) =>
            {
                if (e.OriginalSource is TextBox box
                    && !box.IsReadOnly
                    && !DirtyTracking.IsSearchBox(box.Name)
                    && FindAncestorComboBox(box) == null)
                    _dirty.MarkDirty();
            };
            AddHandler(TextBox.TextChangedEvent, _dirtyTextHandler,
                handledEventsToo: true);

            _dirtySelectionHandler = (_, e) =>
            {
                if (e.OriginalSource is ComboBox combo
                    && !DirtyTracking.IsSearchBox(combo.Name)
                    && !SearchableComboBox.ShouldSuppressDirtyTracking(combo)
                    && !(e.AddedItems.Count == 1
                         && e.RemovedItems.Count == 1
                         && Equals(e.AddedItems[0], e.RemovedItems[0])))
                    _dirty.MarkDirty();
            };
            AddHandler(
                System.Windows.Controls.Primitives.Selector
                    .SelectionChangedEvent,
                _dirtySelectionHandler, handledEventsToo: true);

            _dirtyCheckedHandler = (_, e) =>
            {
                if (e.OriginalSource is CheckBox or RadioButton
                    && e.OriginalSource is FrameworkElement element
                    && !DirtyTracking.IsSearchBox(element.Name))
                    _dirty.MarkDirty();
            };
            AddHandler(
                System.Windows.Controls.Primitives.ToggleButton
                    .CheckedEvent,
                _dirtyCheckedHandler, handledEventsToo: true);

            _dirtyUncheckedHandler = (_, e) =>
            {
                if (e.OriginalSource is CheckBox or RadioButton
                    && e.OriginalSource is FrameworkElement element
                    && !DirtyTracking.IsSearchBox(element.Name))
                    _dirty.MarkDirty();
            };
            AddHandler(
                System.Windows.Controls.Primitives.ToggleButton
                    .UncheckedEvent,
                _dirtyUncheckedHandler, handledEventsToo: true);

            _dirtyDateHandler = (_, e) =>
            {
                if (e.OriginalSource is not DatePicker picker
                    || !DirtyTracking.IsSearchBox(picker.Name))
                    _dirty.MarkDirty();
            };
            AddHandler(DatePicker.SelectedDateChangedEvent,
                _dirtyDateHandler, handledEventsToo: true);

            _dirtyPasswordHandler = (_, _) => _dirty.MarkDirty();
            AddHandler(PasswordBox.PasswordChangedEvent,
                _dirtyPasswordHandler, handledEventsToo: true);
        }

        private void DetachDirtyTracking()
        {
            if (!_dirtyTrackingAttached)
                return;
            _dirtyTrackingAttached = false;
            if (_dirtyTextHandler != null)
                RemoveHandler(TextBox.TextChangedEvent, _dirtyTextHandler);
            if (_dirtySelectionHandler != null)
                RemoveHandler(
                    System.Windows.Controls.Primitives.Selector
                        .SelectionChangedEvent,
                    _dirtySelectionHandler);
            if (_dirtyCheckedHandler != null)
                RemoveHandler(
                    System.Windows.Controls.Primitives.ToggleButton
                        .CheckedEvent,
                    _dirtyCheckedHandler);
            if (_dirtyUncheckedHandler != null)
                RemoveHandler(
                    System.Windows.Controls.Primitives.ToggleButton
                        .UncheckedEvent,
                    _dirtyUncheckedHandler);
            if (_dirtyDateHandler != null)
                RemoveHandler(DatePicker.SelectedDateChangedEvent,
                    _dirtyDateHandler);
            if (_dirtyPasswordHandler != null)
                RemoveHandler(PasswordBox.PasswordChangedEvent,
                    _dirtyPasswordHandler);
            _dirtyTextHandler = null;
            _dirtySelectionHandler = null;
            _dirtyCheckedHandler = null;
            _dirtyUncheckedHandler = null;
            _dirtyDateHandler = null;
            _dirtyPasswordHandler = null;
        }

        private static ComboBox? FindAncestorComboBox(DependencyObject node)
        {
            for (DependencyObject? current =
                     System.Windows.Media.VisualTreeHelper.GetParent(node);
                 current != null;
                 current = System.Windows.Media.VisualTreeHelper
                     .GetParent(current))
            {
                if (current is ComboBox combo)
                    return combo;
            }
            return null;
        }

        /// <summary>
        /// تأكيد مغادرة عند Esc داخل الاستضافة: لا تسجيل على
        /// نافذة الـShell، فالحوار المركزي نفسه يُعرض بمالك هو
        /// المضيف ويُحسم بمسارَي الحفظ/التجاهل القائمين — مرة
        /// واحدة، كحارس محوّل W1 عند التنقل تمامًا.
        /// </summary>
        internal async Task<bool> ConfirmHostedLeaveAsync()
        {
            if (!_dirty.IsDirty)
                return true;
            Window? owner = Window.GetWindow(this);
            if (owner == null)
                return false;
            UnsavedChangesChoice choice =
                UnsavedChangesGuard.ShowChoiceDialog(
                    owner, UnsavedChangesTitle);
            switch (choice)
            {
                case UnsavedChangesChoice.Discard:
                    DiscardUnsavedChanges();
                    return UnsavedChangesLogic.AllowLeave(
                        choice, saveSucceeded: false, HasUnsavedChanges);
                case UnsavedChangesChoice.Save:
                    bool saved = await SaveUnsavedChangesAsync();
                    return UnsavedChangesLogic.AllowLeave(
                        choice, saved, HasUnsavedChanges);
                default:
                    return false;
            }
        }
    }
}
