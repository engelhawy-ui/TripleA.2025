using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    /// <summary>
    /// الشركاء وتوزيع الأرباح (v02.16.00) — للمدير وحده
    /// (Admin/Manager): تُخفى مداخلها عن غيره في الرئيسية
    /// والجانبية وتفاصيل المشروع، ويُعاد الفحص عند فتح الصفحة
    /// وداخل كل إجراء، فالوصول بأي مسار آخر يقابل رسالة عربية
    /// بلا أي عنصر قابل للتفاعل.
    ///
    /// الكتابة كلها عبر PartnerProfitService (العقد الخلفي)،
    /// والقراءة من DbSets النماذج مباشرة (لا توجد طرق قائمة في
    /// العقد). الأسهم عدد لا نسبة: النسبة المعروضة مشتقة من
    /// مجموع الأسهم السارية اليوم. التوزيع معاينة أولًا ثم
    /// تثبيت بتأكيد صريح، وأي تغيير في مدخلات المعاينة يلغيها
    /// حتى لا يُثبَّت رقم غير المعروض.
    /// </summary>
    public partial class PartnersContent : UserControl, IUnsavedChangesSource
    {
        // ---------- صلاحية المدير وحده ----------

        /// <summary>هل المستخدم الحالي مدير (Admin/Manager)؟</summary>
        public static bool IsManager =>
            PermissionService.CurrentRole is UserRole.Admin or UserRole.Manager;

        /// <summary>
        /// حارس فتح/إجراء: true للمدير، وإلا رسالة عربية واضحة
        /// وfalse ليوقف المستدعي فورًا. غياب الجلسة مرفوض أيضًا.
        /// </summary>
        public static bool RequireManager(Window? owner)
        {
            if (IsManager)
                return true;
            var role = PermissionService.CurrentRole;
            var message = role.HasValue
                ? "الشركاء وتوزيع الأرباح للمدير فقط، ودورك الحالي " +
                  $"({PermissionService.RoleDisplayName(role)}) لا يملك هذه الصلاحية. " +
                  "إن احتجت شيئًا منها فاطلبه من المدير."
                : "يلزم تسجيل الدخول بحساب المدير أولًا لفتح الشركاء وتوزيع الأرباح.";
            if (owner != null)
                AppDialogs.Show(owner, message, "صلاحية غير كافية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                AppDialogs.Show(message, "صلاحية غير كافية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        // ---------- صفوف العرض ----------

        private sealed class PartnerRow
        {
            public int Id { get; init; }
            public string Name { get; init; } = string.Empty;
            public PartnerKind Kind { get; init; }
            public string KindText => Kind == PartnerKind.Working ? "شريك عامل" : "شريك صامت";
            public decimal Shares { get; init; }
            public decimal SharePercent { get; init; }
            public decimal WorkCompensation { get; init; }
            public decimal Capital { get; init; }
            public string EffectiveFromText { get; init; } = "—";
            public bool IsActive { get; init; }
            public string StatusText => IsActive ? "نشط" : "غير نشط";
            public string Notes { get; init; } = string.Empty;
        }

        private sealed class MembershipRow
        {
            public int Id { get; init; }
            public string ProjectName { get; init; } = string.Empty;
            public string PartnerName { get; init; } = string.Empty;
            public decimal SharePercent { get; init; }
            public string JoinedText { get; init; } = string.Empty;
            public string LeftText { get; init; } = "قائمة";
            public string StatusText { get; init; } = string.Empty;
        }

        private sealed class PreviewRow
        {
            public string PartnerName { get; init; } = string.Empty;
            public decimal SharePercent { get; init; }
            public decimal ProfitShare { get; init; }
            public decimal WorkCompensation { get; init; }
            public decimal Total { get; init; }
        }

        private sealed class DistributionRow
        {
            public int Id { get; init; }
            public string CreatedText { get; init; } = string.Empty;
            public string ScopeText { get; init; } = string.Empty;
            public string SubjectText { get; init; } = string.Empty;
            public decimal OverheadPercent { get; init; }
            public decimal NetProfit { get; init; }
            public string CreatedBy { get; init; } = "—";
        }

        private sealed class CurrentEntryRow
        {
            public string DateText { get; init; } = string.Empty;
            public string TypeText { get; init; } = string.Empty;
            public decimal Amount { get; init; }
            public string Description { get; init; } = string.Empty;
        }

        private sealed class PartnerReportRow
        {
            public string ProjectName { get; init; } = string.Empty;
            public string PartnerName { get; init; } = string.Empty;
            public decimal SharePercent { get; init; }
            public decimal Amount { get; init; }
        }

        private sealed record Option(int? Id, string Name, bool IsArchived = false)
        {
            /// <summary>الاسم المعروض: المؤرشف موسوم حتى لا يختلط بقائم.</summary>
            public string DisplayName => IsArchived ? $"{Name} (مؤرشف)" : Name;
        }

        // ---------- الحالة ----------

        private int? _projectFilterId;

        private bool _shellLoadedOnce;

        private bool _loading;

        private bool _busy;

        private PartnerRow? _selectedPartner;

        private object? _preview;

        private int _previewRowCount;

        private decimal _currentBalance;

        private bool _hasCurrentBalance;

        private List<Partner> _partners = new();

        // مشروعات قائمة فقط (إضافة عضوية جديدة)، وكل المشروعات
        // بالمؤرشفة موسومة (فلتر/توزيع/أسماء عرض التوزيعات).
        private List<Option> _projectOptions = new();

        private List<Option> _allProjectOptions = new();

        // حارس التغييرات: نموذج الشريك وحده قابل للتحرير الطويل؛
        // بقية النماذج إدخال سريع يُحفظ بزرّه فورًا.
        private readonly DirtyTracker _dirty = new();

        public bool HasUnsavedChanges => _dirty.IsDirty;

        public string UnsavedChangesTitle => "بيانات الشريك";

        public async Task<bool> SaveUnsavedChangesAsync()
        {
            // الحفظ بمسار النموذج القائم نفسه: تعديل إن كان شريك
            // محددًا، وإضافة إن كان النموذج لشريك جديد.
            if (_selectedPartner != null)
                return await SaveSharesAsync();
            return await AddPartnerAsync();
        }

        public void DiscardUnsavedChanges() => ClearPartnerForm();

        public PartnersContent() : this(null)
        {
        }

        /// <param name="projectId">
        /// مشروع قادم من زر «شركاء هذا المشروع»: تُفتح الصفحة على
        /// تبويب العضوية مفلترة به، ويُختار مسبقًا في التوزيع.
        /// </param>
        public PartnersContent(int? projectId)
        {
            InitializeComponent();
            _projectFilterId = projectId;

            var today = DateTime.Today;
            var monthStart = new DateTime(today.Year, today.Month, 1);
            PartnerEffectiveDate.SelectedDate = today;
            MembershipJoinedDate.SelectedDate = today;
            DistributionFromDate.SelectedDate = monthStart;
            DistributionToDate.SelectedDate = today;
            OverheadPercentBox.Text = "0";
            UpdateScopeExplanation();
            WithdrawalDate.SelectedDate = today;
            AdjustmentDate.SelectedDate = today;
            ReportFromDate.SelectedDate = monthStart;
            ReportToDate.SelectedDate = today;

            AttachEnterKeys();
            AttachPreviewInvalidation();
            UpdateActionStates();
            ApplyPermissionGates();

            Loaded += async (_, _) =>
            {
                // الإظهار المتكرر مستضافًا لا يعيد الاشتراك في
                // تتبع الاتساخ ولا يصفّر علمه بـArm ولا يعيد
                // التحميل؛ التحديث عند التفعيل RefreshData
                if (_shellLoadedOnce)
                    return;
                _shellLoadedOnce = true;
                if (!IsManager)
                {
                    // وصل رغم إخفاء المداخل: محتوى مرفوض بلا تفاعل
                    // ورسالة عربية مرة واحدة (نمط GuardPageOnLoad).
                    RequireManager(Window.GetWindow(this));
                    Content = new TextBlock
                    {
                        Text = "الشركاء وتوزيع الأرباح للمدير فقط. " +
                               "إن احتجت شيئًا منها فاطلبه من المدير.",
                        FontSize = 16,
                        TextWrapping = TextWrapping.Wrap,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(24),
                        FlowDirection = FlowDirection.RightToLeft
                    };
                    return;
                }

                AttachPartnerFormDirtyTracking();
                if (!IsHostedInShell && Window.GetWindow(this) is Window hostWindow)
                    UnsavedChangesGuard.Register(hostWindow, this);
                await LoadAllAsync();
                _dirty.Arm();
                if (_projectFilterId.HasValue)
                    MainTabs.SelectedItem = MembershipTab;
            };
        }

        /// <summary>
        /// تتبع تغييرات نموذج الشريك وحده: بقية النماذج إدخال
        /// سريع يُحفظ بزرّه، فلا يصح أن يوقف التنقلَ بحثٌ أو فلتر.
        /// </summary>
        private void AttachPartnerFormDirtyTracking()
        {
            foreach (var box in new[]
                     {
                         PartnerNameBox, PartnerShareBox,
                         PartnerWorkCompBox, PartnerCapitalBox
                     })
                box.TextChanged += (_, _) => _dirty.MarkDirty();
            PartnerKindCombo.SelectionChanged += (_, _) => _dirty.MarkDirty();
            PartnerEffectiveDate.SelectedDateChanged +=
                (_, _) => _dirty.MarkDirty();
        }

        private PartnerProfitService CreateService(AppDbContext context) =>
            new PartnerProfitService(context);

        // ---------- التحميل ----------

        private async Task LoadAllAsync()
        {
            if (!RequireManager(Window.GetWindow(this)))
                return;
            _loading = true;
            try
            {
                using var context = new AppDbContext();
                _partners = await context.Partners.AsNoTracking()
                    .OrderBy(p => p.Name).ToListAsync();
                var sharePeriods = await context.PartnerSharePeriods
                    .AsNoTracking().ToListAsync();
                // كل المشروعات بالمؤرشفة: المؤرشف يبقى قابلًا
                // للفلترة والتوزيع النهائي ويظهر باسمه موسومًا
                // «(مؤرشف)» في التوزيعات والتقارير، وإضافة
                // عضوية جديدة للقائمة فقط.
                var projects = await context.SiteProjects.AsNoTracking()
                    .OrderBy(p => p.IsArchived).ThenBy(p => p.ProjectName)
                    .Select(p => new { p.Id, p.ProjectName, p.IsArchived })
                    .ToListAsync();
                _allProjectOptions = projects
                    .Select(p => new Option(
                        p.Id,
                        string.IsNullOrWhiteSpace(p.ProjectName)
                            ? $"مشروع #{p.Id}" : p.ProjectName.Trim(),
                        p.IsArchived))
                    .ToList();
                _projectOptions = _allProjectOptions
                    .Where(o => !o.IsArchived).ToList();

                LoadPartnersGrid(sharePeriods);
                LoadComboOptions();
                await LoadWithdrawalAccountsAsync(context);
                await LoadMembershipsAsync(context);
                await LoadDistributionsAsync(context);
                await LoadCurrentAccountAsync(context);
                UpdateFilterBanner();
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تحميل بيانات الشركاء", ex);
            }
            finally
            {
                _loading = false;
                UpdateActionStates();
            }
        }

        private void LoadPartnersGrid(List<PartnerSharePeriod> sharePeriods)
        {
            var today = DateTime.Today;
            // الفترة السارية اليوم لكل شريك: أحدث سريان بدأ ولم ينتهِ
            var current = sharePeriods
                .Where(s => s.EffectiveFrom.Date <= today
                            && (s.EffectiveTo == null
                                || s.EffectiveTo.Value.Date > today))
                .GroupBy(s => s.PartnerId)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderByDescending(s => s.EffectiveFrom).First());
            var totalShares = current.Values.Sum(s => s.Shares);

            var rows = _partners.Select(p =>
            {
                current.TryGetValue(p.Id, out var period);
                var shares = period?.Shares ?? 0m;
                return new PartnerRow
                {
                    Id = p.Id,
                    Name = p.Name,
                    Kind = p.Kind,
                    Shares = shares,
                    SharePercent = totalShares > 0
                        ? shares * 100m / totalShares : 0m,
                    WorkCompensation = p.WorkCompensationMonthly,
                    Capital = p.CapitalAmount,
                    EffectiveFromText = period == null
                        ? "لا أسهم سارية"
                        : ArabicDate.Format(period.EffectiveFrom),
                    IsActive = p.IsActive,
                    Notes = p.Notes ?? string.Empty
                };
            }).ToList();
            PartnersGrid.ItemsSource = rows;
            // إبقاء تحديد الشريك بعد إعادة التحميل حتى لا يبقى
            // زر حفظ الأسهم مفعّلًا بلا صف محدد ظاهر
            if (_selectedPartner != null)
            {
                _selectedPartner = rows.FirstOrDefault(
                    r => r.Id == _selectedPartner.Id);
                PartnersGrid.SelectedItem = _selectedPartner;
            }

            SharesTotalText.Text = _partners.Count == 0
                ? "لا شركاء بعد — أضف أول شريك من النموذج أعلاه."
                : $"مجموع الأسهم السارية اليوم: {totalShares:0.##} سهمًا " +
                  $"على {_partners.Count} شريكًا — نسبة كل شريك مشتقة من هذا المجموع.";
            SharesTotalText.Foreground = totalShares > 0
                ? SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessTextBrush")
                : SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerTextBrush");
        }

        private void LoadComboOptions()
        {
            var partnerOptions = _partners
                .Select(p => new Option(p.Id, p.Name)).ToList();

            // الفلتر والتوزيع يشملان المؤرشف موسومًا (تسوية
            // نهائية لربحه)، وإضافة عضوية جديدة لقائم فقط —
            // فإن كان الفلتر مؤرشفًا بقي اختيار الإضافة فارغًا
            // حتى لا تُضاف عضوية لمشروع غير المقصود.
            var filterOptions = new List<Option> { new(null, "كل المشروعات") };
            filterOptions.AddRange(_allProjectOptions);
            MembershipFilterCombo.ItemsSource = filterOptions;
            MembershipFilterCombo.SelectedItem =
                filterOptions.FirstOrDefault(o => o.Id == _projectFilterId)
                ?? filterOptions[0];

            MembershipProjectCombo.ItemsSource = _projectOptions;
            MembershipProjectCombo.SelectedItem =
                _projectOptions.FirstOrDefault(o => o.Id == _projectFilterId)
                ?? (_projectFilterId.HasValue
                    ? null : _projectOptions.FirstOrDefault());

            DistributionProjectCombo.ItemsSource = _allProjectOptions;
            DistributionProjectCombo.SelectedItem =
                _allProjectOptions.FirstOrDefault(o => o.Id == _projectFilterId)
                ?? _projectOptions.FirstOrDefault()
                ?? _allProjectOptions.FirstOrDefault();

            MembershipPartnerCombo.ItemsSource = partnerOptions;
            MembershipPartnerCombo.SelectedIndex =
                partnerOptions.Count > 0 ? 0 : -1;

            var previousCurrent = (CurrentPartnerCombo.SelectedItem as Option)?.Id;
            CurrentPartnerCombo.ItemsSource = partnerOptions;
            CurrentPartnerCombo.SelectedItem =
                partnerOptions.FirstOrDefault(o => o.Id == previousCurrent)
                ?? partnerOptions.FirstOrDefault();
        }

        /// <summary>
        /// اسم مشروع للعرض بهويته: اسمه موسومًا «(مؤرشف)» إن
        /// كان مؤرشفًا، واسم احتياطي برقمه إن لم يعد موجودًا.
        /// </summary>
        private string ProjectDisplayName(int projectId) =>
            _allProjectOptions.FirstOrDefault(o => o.Id == projectId)
                ?.DisplayName
            ?? $"مشروع #{projectId}";
    }
}
