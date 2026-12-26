using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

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
                MessageBox.Show(owner, message, "صلاحية غير كافية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                MessageBox.Show(message, "صلاحية غير كافية",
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
                ? new SolidColorBrush(Color.FromRgb(0x1E, 0x84, 0x49))
                : new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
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

        /// <summary>
        /// قائمة حساب صرف المسحوب: الحسابات الرسمية الثلاثة +
        /// عهدة باسم كل موظف حالي «عهدة {الاسم}» + أي حساب
        /// عهدة مسمى قائم في حركات الخزينة (صاحبه لم يعد
        /// حاليًا مثلًا) حتى يبقى قابلًا للصرف منه باسمه.
        /// </summary>
        private async Task LoadWithdrawalAccountsAsync(AppDbContext context)
        {
            var accounts = new List<string>
            {
                TreasuryBalanceService.CashAccount,
                TreasuryBalanceService.BankAccount,
                TreasuryBalanceService.WalletAccount
            };
            var employeeNames = await context.Employees.AsNoTracking()
                .Where(e => e.Status == EmployeeStatus.Active
                            || e.Status == EmployeeStatus.OnLeave)
                .OrderBy(e => e.Name)
                .Select(e => e.Name)
                .ToListAsync();
            foreach (var name in employeeNames)
            {
                var custody = $"عهدة {name.Trim()}";
                if (!accounts.Contains(custody))
                    accounts.Add(custody);
            }
            var existingCustody = await context.TreasuryTransactions
                .AsNoTracking()
                .Where(t => (t.FromAccount != null
                             && t.FromAccount.Contains("عهدة"))
                            || (t.ToAccount != null
                                && t.ToAccount.Contains("عهدة")))
                .Select(t => new { t.FromAccount, t.ToAccount })
                .ToListAsync();
            foreach (var account in existingCustody
                         .SelectMany(t => new[] { t.FromAccount, t.ToAccount })
                         .Where(a => !string.IsNullOrWhiteSpace(a)
                                     && a!.Trim() != "عهدة"
                                     && TreasuryBalanceService
                                         .IsCustodyAccount(a.Trim()))
                         .Select(a => a!.Trim())
                         .Distinct()
                         .OrderBy(a => a))
                if (!accounts.Contains(account))
                    accounts.Add(account);

            var previous = WithdrawalAccountCombo.SelectedItem as string;
            WithdrawalAccountCombo.ItemsSource = accounts;
            WithdrawalAccountCombo.SelectedItem =
                previous != null && accounts.Contains(previous)
                    ? previous : accounts[0];
        }

        private async Task LoadMembershipsAsync(AppDbContext context)
        {
            var filterId = (MembershipFilterCombo.SelectedItem as Option)?.Id
                           ?? _projectFilterId;
            var query = context.PartnerProjectMemberships.AsNoTracking();
            if (filterId.HasValue)
                query = query.Where(m => m.SiteProjectId == filterId.Value);
            var memberships = await query
                .OrderBy(m => m.SiteProjectId).ThenBy(m => m.PartnerId)
                .ToListAsync();

            var partnerNames = _partners.ToDictionary(p => p.Id, p => p.Name);

            MembershipsGrid.ItemsSource = memberships.Select(m =>
                new MembershipRow
                {
                    Id = m.Id,
                    // المؤرشف باسمه موسومًا، والمحذوف باسم احتياطي برقمه
                    ProjectName = ProjectDisplayName(m.SiteProjectId),
                    PartnerName = partnerNames.TryGetValue(
                        m.PartnerId, out var partner)
                        ? partner : $"شريك #{m.PartnerId}",
                    SharePercent = m.SharePercent,
                    JoinedText = ArabicDate.Format(m.JoinedAt),
                    LeftText = m.LeftAt.HasValue
                        ? ArabicDate.Format(m.LeftAt.Value)
                        : m.JoinedAt.Date > DateTime.Today ? "—" : "قائمة",
                    // دخول مستقبلي = عضوية لم تبدأ بعد، لا قائمة
                    StatusText = PartnerProfitService.MembershipStatusText(
                        m.JoinedAt, m.LeftAt, DateTime.Today)
                }).ToList();

            MembershipHintText.Text = memberships.Count == 0
                ? "لا عضويات في هذا العرض بعد — أضف عضوية من النموذج أعلاه."
                : "عضوية المشروع تحدد من يشارك في ربح مشروع بعينه وبأي نسبة، " +
                  "من تاريخ دخوله حتى خروجه (يوم الخروج داخل في الحساب).";
        }

        private async Task LoadDistributionsAsync(AppDbContext context)
        {
            var query = context.PartnerDistributions.AsNoTracking();
            if (_projectFilterId.HasValue)
                query = query.Where(d => d.SiteProjectId == _projectFilterId.Value);
            var distributions = await query
                .OrderByDescending(d => d.DistributionDate)
                .ThenByDescending(d => d.Id)
                .ToListAsync();

            DistributionsGrid.ItemsSource = distributions.Select(d =>
                new DistributionRow
                {
                    Id = d.Id,
                    CreatedText = ArabicDate.Format(d.DistributionDate),
                    ScopeText = d.Scope == PartnerDistributionScope.Project
                        ? "مشروع" : "فترة عامة",
                    // المؤرشف باسمه موسومًا، والمحذوف باسم احتياطي برقمه
                    SubjectText = d.SiteProjectId.HasValue
                        ? ProjectDisplayName(d.SiteProjectId.Value)
                        : $"فترة {ArabicDate.Format(d.PeriodFrom)} إلى " +
                          ArabicDate.Format(d.PeriodTo),
                    OverheadPercent = d.OverheadPercent,
                    NetProfit = d.NetProfit,
                    CreatedBy = string.IsNullOrWhiteSpace(d.CreatedBy)
                        ? "—" : d.CreatedBy
                }).ToList();
        }

        private async Task LoadCurrentAccountAsync(AppDbContext context)
        {
            var partnerId = (CurrentPartnerCombo.SelectedItem as Option)?.Id;
            if (!partnerId.HasValue)
            {
                _hasCurrentBalance = false;
                CurrentBalanceText.Text = "لا شركاء بعد";
                CurrentWarningText.Visibility = Visibility.Collapsed;
                CurrentEntriesGrid.ItemsSource = null;
                return;
            }

            _currentBalance = await CreateService(context)
                .CurrentBalanceAsync(partnerId.Value);
            _hasCurrentBalance = true;
            CurrentBalanceText.Text = $"{_currentBalance:N2} ج.م";
            CurrentBalanceText.Foreground = _currentBalance < 0
                ? new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B))
                : new SolidColorBrush(Color.FromRgb(0x2C, 0x3E, 0x50));
            CurrentWarningText.Text = _currentBalance < 0
                ? "⚠️ رصيد هذا الشريك الجاري سالب: مسحوباته وخسائره " +
                  "تجاوزت أنصبته المستحقة حتى الآن."
                : string.Empty;
            CurrentWarningText.Visibility = _currentBalance < 0
                ? Visibility.Visible : Visibility.Collapsed;

            var entries = await context.PartnerCurrentEntries.AsNoTracking()
                .Where(e => e.PartnerId == partnerId.Value)
                .OrderByDescending(e => e.EntryDate)
                .ThenByDescending(e => e.Id)
                .ToListAsync();
            CurrentEntriesGrid.ItemsSource = entries.Select(e =>
                new CurrentEntryRow
                {
                    DateText = ArabicDate.Format(e.EntryDate),
                    TypeText = EntryKindText(e.Kind),
                    Amount = e.Amount,
                    Description = e.Description ?? string.Empty
                }).ToList();
        }

        private static string EntryKindText(PartnerCurrentEntryKind kind) =>
            kind switch
            {
                PartnerCurrentEntryKind.ProfitShare => "نصيب ربح",
                PartnerCurrentEntryKind.LossShare => "نصيب خسارة",
                PartnerCurrentEntryKind.Withdrawal => "مسحوبات",
                PartnerCurrentEntryKind.WorkCompensation => "مقابل عمل",
                PartnerCurrentEntryKind.CapitalContribution => "مساهمة رأس مال",
                PartnerCurrentEntryKind.Adjustment => "تسوية",
                _ => kind.ToString()
            };

        private void UpdateFilterBanner()
        {
            if (!_projectFilterId.HasValue)
            {
                FilterBanner.Visibility = Visibility.Collapsed;
                return;
            }
            var name = ProjectDisplayName(_projectFilterId.Value);
            FilterBannerText.Text =
                $"العرض مفلتر على مشروع «{name}» — العضويات والتوزيعات الثابتة لهذا المشروع فقط.";
            FilterBanner.Visibility = Visibility.Visible;
        }

        // ---------- الشركاء: إضافة وتعديل أسهم ----------

        private void PartnersGrid_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading)
                return;
            _selectedPartner = PartnersGrid.SelectedItem as PartnerRow;
            if (_selectedPartner != null)
            {
                PartnerNameBox.Text = _selectedPartner.Name;
                PartnerKindCombo.SelectedIndex =
                    _selectedPartner.Kind == PartnerKind.Working ? 0 : 1;
                PartnerShareBox.Text = _selectedPartner.Shares
                    .ToString("0.##", CultureInfo.InvariantCulture);
                PartnerEffectiveDate.SelectedDate = DateTime.Today;
                PartnerWorkCompBox.Text = _selectedPartner.WorkCompensation
                    .ToString("0.##", CultureInfo.InvariantCulture);
                PartnerCapitalBox.Text = _selectedPartner.Capital
                    .ToString("0.##", CultureInfo.InvariantCulture);
                // تعبئة النموذج من الجدول ليست تعديلًا غير محفوظ
                _dirty.MarkClean();
            }
            UpdateActionStates();
        }

        private PartnerKind SelectedKind() =>
            (PartnerKindCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString()
                == "Silent"
                ? PartnerKind.Silent
                : PartnerKind.Working;

        private bool TryReadPartnerForm(
            out string name, out PartnerKind kind, out decimal shares,
            out DateTime effectiveFrom, out decimal workCompensation,
            out decimal capital)
        {
            name = PartnerNameBox.Text.Trim();
            kind = SelectedKind();
            shares = 0;
            effectiveFrom = PartnerEffectiveDate.SelectedDate ?? DateTime.Today;
            workCompensation = 0;
            capital = 0;

            if (string.IsNullOrWhiteSpace(name))
                return Warn("اكتب اسم الشريك أولًا.", PartnerNameBox);
            // الأسهم قد تكون صفرًا (شريك مشروعات فقط) كما في الخدمة
            if (!TryParseOptionalDecimal(PartnerShareBox.Text, out shares)
                || shares < 0)
                return Warn("عدد الأسهم يجب أن يكون رقمًا لا يقل عن صفر " +
                            "(صفر = شريك مشروعات فقط).", PartnerShareBox);
            if (!TryParseOptionalDecimal(
                    PartnerWorkCompBox.Text, out workCompensation)
                || workCompensation < 0)
                return Warn("مقابل العمل الشهري يجب أن يكون رقمًا لا يقل عن صفر.",
                    PartnerWorkCompBox);
            if (!TryParseOptionalDecimal(PartnerCapitalBox.Text, out capital)
                || capital < 0)
                return Warn("رأس المال يجب أن يكون رقمًا لا يقل عن صفر.",
                    PartnerCapitalBox);
            // الصامت بلا مقابل عمل: يُرفض الإدخال بدل حفظ رقم
            // لا يُخصم ولا يُقيَّد أبدًا (الخدمة ترفضه كذلك).
            if (kind == PartnerKind.Silent && workCompensation > 0)
                return Warn(
                    "الشريك الصامت بلا مقابل عمل — صفّر مقابل العمل " +
                    "أو غيّر النوع إلى شريك عامل قبل الحفظ.",
                    PartnerWorkCompBox);
            return true;
        }

        private async void AddPartnerButton_Click(
            object sender, RoutedEventArgs e) => await AddPartnerAsync();

        private async Task<bool> AddPartnerAsync()
        {
            if (!RequireManager(Window.GetWindow(this)) || _busy)
                return false;
            if (!TryReadPartnerForm(out var name, out var kind, out var shares,
                    out var effectiveFrom, out var workCompensation,
                    out var capital))
                return false;

            return await RunBusyAsync("إضافة الشريك", async () =>
            {
                using var context = new AppDbContext();
                await CreateService(context).AddPartnerAsync(
                    name, kind, shares, effectiveFrom,
                    workCompensation, capital);
                _dirty.MarkClean();
                ClearPartnerForm();
                await LoadAllAsync();
                ToastNotificationWindow.ShowSuccess(
                    "تمت إضافة الشريك",
                    $"أُضيف «{name}» بعدد {shares:0.##} سهمًا سارية من " +
                    ArabicDate.Format(effectiveFrom) + ".");
                return true;
            });
        }

        private async void SaveSharesButton_Click(
            object sender, RoutedEventArgs e) => await SaveSharesAsync();

        private async Task<bool> SaveSharesAsync()
        {
            if (!RequireManager(Window.GetWindow(this)) || _busy)
                return false;
            if (_selectedPartner == null)
            {
                Warn("اختر شريكًا من الجدول أولًا لتعديل أسهمه.", null);
                return false;
            }
            if (!TryReadPartnerForm(out var name, out var kind, out var shares,
                    out var effectiveFrom, out var workCompensation,
                    out var capital))
                return false;

            // مقابل العمل/رأس المال بلا تاريخ سريان: تأكيد صريح
            // قبل تغييرهما حتى لا يتغير رقم فترة ماضية لم تُقفل
            // بلا انتباه (الأسهم وحدها مؤرخة).
            if ((workCompensation != _selectedPartner.WorkCompensation
                 || capital != _selectedPartner.Capital)
                && !SafeConfirm.Ask(Window.GetWindow(this),
                    "مقابل العمل ورأس المال قيمتان حاليتان بلا تاريخ سريان: " +
                    "تغييرهما الآن يسري على أي معاينة توزيع لاحقة ولو عن فترة " +
                    "ماضية لم تُقفل بعد، ولا يغيّر توزيعات مقفلة سابقة. " +
                    "تاريخ السريان المدخل يخص الأسهم فقط. هل تريد الحفظ؟",
                    "تغيير مقابل عمل/رأس مال بلا تاريخ سريان",
                    yesText: "نعم، احفظ كما هو", noText: "لا، أراجع الإدخال"))
                return false;

            var partnerId = _selectedPartner.Id;
            return await RunBusyAsync("حفظ تعديل الأسهم", async () =>
            {
                using var context = new AppDbContext();
                // تعديل ذري واحد في الخدمة: الاسم/النوع/مقابل
                // العمل/رأس المال والأسهم معًا، بفحص تكرار الاسم
                // ورفض مقابل عمل الصامت — لا حفظين متتابعين.
                await CreateService(context).UpdatePartnerAsync(
                    partnerId, name, kind, shares, effectiveFrom,
                    workCompensation, capital);
                _dirty.MarkClean();
                await LoadAllAsync();
                ToastNotificationWindow.ShowSuccess(
                    "تم حفظ تعديل الأسهم",
                    $"أسهم «{name}» الآن {shares:0.##} سهمًا سارية من " +
                    ArabicDate.Format(effectiveFrom) +
                    "، دون مساس بالتوزيعات المقفلة السابقة.");
                return true;
            });
        }

        private void ClearPartnerFormButton_Click(
            object sender, RoutedEventArgs e) => ClearPartnerForm();

        private void ClearPartnerForm()
        {
            _selectedPartner = null;
            PartnersGrid.SelectedItem = null;
            PartnerNameBox.Text = string.Empty;
            PartnerKindCombo.SelectedIndex = 0;
            PartnerShareBox.Text = string.Empty;
            PartnerEffectiveDate.SelectedDate = DateTime.Today;
            PartnerWorkCompBox.Text = string.Empty;
            PartnerCapitalBox.Text = string.Empty;
            _dirty.MarkClean();
            UpdateActionStates();
            PartnerNameBox.Focus();
        }

        // ---------- عضوية المشروعات ----------

        private async void MembershipFilterCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading)
                return;
            // اختيار «كل المشروعات» يلغي فلتر زر المشروع أيضًا
            _projectFilterId =
                (MembershipFilterCombo.SelectedItem as Option)?.Id;
            try
            {
                using var context = new AppDbContext();
                await LoadMembershipsAsync(context);
                await LoadDistributionsAsync(context);
                UpdateFilterBanner();
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "فلترة العضويات", ex);
            }
        }

        private async void AddMembershipButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireManager(Window.GetWindow(this)) || _busy)
                return;
            var projectId = (MembershipProjectCombo.SelectedItem as Option)?.Id;
            var partnerId = (MembershipPartnerCombo.SelectedItem as Option)?.Id;
            if (!projectId.HasValue)
            {
                Warn("اختر المشروع أولًا. إن لم توجد مشروعات، أنشئ مشروعًا " +
                     "من متابعة المواقع ثم عُد.", MembershipProjectCombo);
                return;
            }
            if (!partnerId.HasValue)
            {
                Warn("اختر الشريك أولًا، أو أضف شريكًا من تبويب الشركاء.",
                    MembershipPartnerCombo);
                return;
            }
            if (!TryParseDecimal(MembershipShareBox.Text, out var percent)
                || percent <= 0 || percent > 100)
            {
                Warn("نسبة الشريك في المشروع يجب أن تكون أكبر من صفر " +
                     "ولا تتجاوز 100.", MembershipShareBox);
                return;
            }
            var joinedAt = MembershipJoinedDate.SelectedDate ?? DateTime.Today;
            var leftAt = MembershipLeftDate.SelectedDate;
            if (leftAt.HasValue && leftAt.Value.Date < joinedAt.Date)
            {
                Warn("تاريخ الخروج قبل تاريخ الدخول — راجع التاريخين.",
                    MembershipLeftDate);
                return;
            }

            await RunBusyAsync("إضافة العضوية", async () =>
            {
                using var context = new AppDbContext();
                // الخدمة نفسها ترفض تداخل العضوية وتجاوز مجموع
                // النسب 100٪ في أي يوم، ورسالتها العربية تظهر كما هي.
                await CreateService(context).AddMembershipAsync(
                    partnerId.Value, projectId.Value, percent,
                    joinedAt, leftAt);
                MembershipShareBox.Text = string.Empty;
                MembershipLeftDate.SelectedDate = null;
                await LoadMembershipsAsync(context);
                ToastNotificationWindow.ShowSuccess(
                    "تمت إضافة العضوية",
                    "رُبط الشريك بالمشروع بالنسبة وتاريخ الدخول المدخلة.");
                return true;
            });
        }

        // ---------- أحداث التوزيع ----------

        private void ScopeRadio_Checked(object sender, RoutedEventArgs e)
        {
            UpdateScopeExplanation();
            if (!IsLoaded)
                return;
            InvalidatePreview("تغيّر نطاق التوزيع — أعد المعاينة قبل التثبيت.");
            UpdateActionStates();
        }

        /// <summary>
        /// شرح النطاق المختار بلغة بسيطة قبل أي إدخال: النسبة
        /// من إيه في كل نطاق، بمثال عددي صغير. النص مطابق
        /// لمنطق PartnerProfitService الفعلي (عرض فقط).
        /// </summary>
        private void UpdateScopeExplanation()
        {
            // Checked قد يشتغل أثناء تحميل XAML قبل إنشاء عنصر
            // الشرح؛ المنشئ يستدعيها بعد InitializeComponent.
            if (ScopeExplainText == null || ScopeProjectRadio == null)
                return;
            ScopeExplainText.Text = IsProjectScope
                ? "🏗️ توزيع مشروع بعينه: الصافي = إيراد المشروع المحصّل فعلًا " +
                  "(تحصيلات أتعاب إشرافه المخصصة للأتعاب) − تكاليفه المباشرة " +
                  "اللي دفعها المكتب (مصروفات موقع + فواتير شراء مكتب مرتبطة به) " +
                  "− تحميل المصروفات العامة (٪ من الإيراد المحصّل). " +
                  "كل عضو بياخد نسبة عضويته من الصافي ده، على ربح زمن عضويته بس. " +
                  "مقابل عمل الشريك العامل ما بيُخصمش هنا (بيُخصم في توزيع الفترة بس). " +
                  "مثال: محصّل 100,000 − تكاليف 30,000 − تحميل 10٪ (10,000) = " +
                  "صافي 60,000؛ عضو 25٪ ياخد 15,000. " +
                  "المستحق اللي لسه ما اتحصّلش برّه التوزيع."
                : "🏢 توزيع فترة مكتب كاملة: الصافي = كل إيراد المكتب المحصّل فعلًا " +
                  "في الفترة − كل تكاليفه المباشرة (مصروفات ومعاملات ومصروفات مواقع " +
                  "ومقابل عمل الشركاء العاملين) − تحميل المصروفات العامة " +
                  "(٪ من الإيراد المحصّل، وغالبًا صفر هنا لأن مصروفات المكتب محسوبة " +
                  "أصلًا في التكاليف). كل شريك بياخد من الصافي ده بنسبة أسهمه " +
                  "لمجموع الأسهم، ومقابل عمل العامل بيتضاف لحسابه الجاري فوق نصيبه. " +
                  "مثال: محصّل 200,000 − تكاليف 140,000 (منها مقابل عمل) − تحميل " +
                  "5٪ (10,000) = صافي 50,000؛ أسهم 60/40 يعني نصيب 30,000/20,000. " +
                  "المستحق اللي لسه ما اتحصّلش برّه التوزيع.";
        }

        private bool IsProjectScope => ScopeProjectRadio.IsChecked == true;

        private bool TryReadDistributionInputs(
            out int? projectId, out DateTime from, out DateTime to,
            out decimal overheadPercent)
        {
            projectId = (DistributionProjectCombo.SelectedItem as Option)?.Id;
            from = DistributionFromDate.SelectedDate ?? DateTime.Today;
            to = DistributionToDate.SelectedDate ?? DateTime.Today;
            overheadPercent = 0;

            if (IsProjectScope && !projectId.HasValue)
                return Warn("اختر المشروع المراد توزيع ربحه أولًا.",
                    DistributionProjectCombo);
            if (to.Date < from.Date)
                return Warn("تاريخ نهاية الفترة قبل بدايتها — راجع الفترة.",
                    DistributionToDate);
            if (!TryParseOptionalDecimal(
                    OverheadPercentBox.Text, out overheadPercent)
                || overheadPercent < 0 || overheadPercent > 100)
                return Warn("نسبة تحميل المصروفات العامة يجب أن تكون " +
                            "بين صفر و100.", OverheadPercentBox);
            return true;
        }

        private async void PreviewButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireManager(Window.GetWindow(this)) || _busy)
                return;
            if (!TryReadDistributionInputs(
                    out var projectId, out var from, out var to,
                    out var overheadPercent))
                return;

            await RunBusyAsync("معاينة التوزيع", async () =>
            {
                using var context = new AppDbContext();
                var service = CreateService(context);
                var lossBasis = (LossBasisCombo.SelectedItem as ComboBoxItem)
                        ?.Tag?.ToString() == "Capital"
                    ? PartnerLossBasis.Capital
                    : PartnerLossBasis.Shares;
                var preview = IsProjectScope
                    ? await service.PreviewProjectAsync(
                        projectId!.Value, from, to, overheadPercent, lossBasis)
                    : await service.PreviewPeriodAsync(
                        from, to, overheadPercent, lossBasis);
                _preview = preview;
                ShowPreview(preview);
                UpdateActionStates();
                return true;
            });
        }

        private void ShowPreview(PartnerDistributionPreview preview)
        {
            // مقابل العمل أسطر منفصلة في المعاينة (توزيع الفترة):
            // يُدمج هنا بسطر الشريك ليرى إجماليه المستحق كاملًا.
            var workCompByPartner = preview.WorkCompensationLines
                .GroupBy(l => l.PartnerId)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));
            var partnerNames = _partners.ToDictionary(p => p.Id, p => p.Name);
            string NameOf(int id, string? name) =>
                !string.IsNullOrWhiteSpace(name) ? name
                : partnerNames.TryGetValue(id, out var known)
                    ? known : $"شريك #{id}";

            var rows = preview.Lines.Select(line =>
            {
                var workComp = workCompByPartner.TryGetValue(
                    line.PartnerId, out var amount) ? amount : 0m;
                return new PreviewRow
                {
                    PartnerName = NameOf(line.PartnerId, line.PartnerName),
                    SharePercent = line.SharePercent,
                    ProfitShare = line.Amount,
                    WorkCompensation = workComp,
                    Total = line.Amount + workComp
                };
            }).ToList();
            // شريك له مقابل عمل بلا سطر نصيب (أسهم صفر مثلًا)
            foreach (var line in preview.WorkCompensationLines
                         .Where(l => preview.Lines.All(p => p.PartnerId != l.PartnerId)))
            {
                rows.Add(new PreviewRow
                {
                    PartnerName = NameOf(line.PartnerId, line.PartnerName),
                    SharePercent = 0,
                    ProfitShare = 0,
                    WorkCompensation = line.Amount,
                    Total = line.Amount
                });
            }
            PreviewGrid.ItemsSource = rows;
            _previewRowCount = rows.Count;

            var subject = preview.Scope == PartnerDistributionScope.Project
                && preview.ProjectId.HasValue
                ? $"مشروع «{ProjectDisplayName(preview.ProjectId.Value)}»"
                : "فترة عامة";
            PreviewSummaryText.Text =
                $"معاينة {subject} من {ArabicDate.Format(preview.From)} " +
                $"إلى {ArabicDate.Format(preview.To)} — راجع المعادلة " +
                "والأنصبة تحت قبل التثبيت، المعاينة لوحدها ما بتحفظش حاجة.";
            PreviewEquationText.Text = BuildPreviewEquationText(preview);
            PreviewNotesText.Text =
                (string.IsNullOrWhiteSpace(preview.DefinitionNote)
                    ? string.Empty
                    : "تعريف الربح المطبق فعليًا: " + preview.DefinitionNote) +
                (preview.Warnings.Count == 0
                    ? string.Empty
                    : (string.IsNullOrWhiteSpace(preview.DefinitionNote)
                          ? string.Empty : "\n") +
                      "⚠️ " + string.Join("\n⚠️ ", preview.Warnings));
            PreviewNotesText.Visibility =
                string.IsNullOrWhiteSpace(PreviewNotesText.Text)
                    ? Visibility.Collapsed : Visibility.Visible;
            PreviewDetailsBorder.Visibility = Visibility.Visible;
        }

        /// <summary>
        /// معادلة المعاينة خطوة خطوة بالأرقام الفعلية من
        /// PartnerDistributionPreview كما هي (عرض فقط، بلا أي
        /// إعادة حساب للمنطق): محصّل − تكاليف − تحميل = صافي،
        /// ثم مجموع الأنصبة والجزء غير الموزّع إن وُجد.
        /// مقابل العمل داخل DirectCosts في توزيع الفترة فقط،
        /// فيُفصَّل منها للعرض بطرحه منها.
        /// </summary>
        private static string BuildPreviewEquationText(
            PartnerDistributionPreview preview)
        {
            var workCompTotal = preview.WorkCompensationLines
                .Sum(l => l.Amount);
            var otherCosts = preview.DirectCosts - workCompTotal;
            var sharesTotal = preview.Lines.Sum(l => l.Amount);
            var undistributed = preview.NetProfit - sharesTotal;
            bool isProject =
                preview.Scope == PartnerDistributionScope.Project;

            var lines = new List<string>
            {
                $"١) إيراد محصّل فعلًا = {preview.CollectedRevenue:N2} ج.م" +
                (isProject
                    ? " (تحصيلات أتعاب إشراف المشروع المخصصة للأتعاب؛ " +
                      "وإن ما كانش للمشروع عقد إشراف فهو وارد/دفع عميله — " +
                      "التفصيل في تعريف الربح تحت)"
                    : " (وارد/إيداع/دفع عميل للمكتب كله في الفترة)"),
                $"٢) ناقص التكاليف المباشرة = {preview.DirectCosts:N2} ج.م" +
                (workCompTotal != 0
                    ? $" (منها مقابل عمل الشركاء العاملين {workCompTotal:N2}، " +
                      $"وباقي التكاليف {otherCosts:N2})"
                    : isProject
                        ? " (مصروفات موقع دفعها المكتب تكلفةَ مشروع + فواتير " +
                          "شراء مكتب مرتبطة بالمشروع؛ مقابل عمل العامل ما " +
                          "بيُخصمش في توزيع المشروع)"
                        : " (مصروفات المكتب والمواقع والمعاملات في الفترة)"),
                $"٣) ناقص تحميل المصروفات العامة {preview.OverheadPercent:0.##}٪ " +
                $"من الإيراد المحصّل = {preview.OverheadAmount:N2} ج.م",
                $"= الصافي القابل للتوزيع = {preview.NetProfit:N2} ج.م" +
                (preview.NetProfit < 0
                    ? " (ده صافي سالب يعني خسارة، موزعة بأساس " +
                      (preview.LossBasis == PartnerLossBasis.Capital
                          ? "رأس المال" : "الأسهم/النسب") + ")"
                    : " — نسبة كل شريك في الجدول تحت من الرقم ده، مش من الإيراد"),
                $"مجموع أنصبة الشركاء من الصافي = {sharesTotal:N2} ج.م" +
                (Math.Abs(undistributed) > 0.005m
                    ? $"، والجزء غير الموزّع = {undistributed:N2} ج.م " +
                      "(مجموع نسب العضوية أقل من 100٪ أو بلا أعضاء/أوزان — " +
                      "الجزء ده ما بيروحش لباقي الشركاء)"
                    : " (الصافي كله موزّع)"),
            };
            if (workCompTotal != 0)
                lines.Add(
                    "مقابل العمل اتخصم قبل الصافي فوق، وبيتضاف فوق نصيب " +
                    "الشريك العامل في عمود «الإجمالي اللي هيروح لجاريه».");
            lines.Add(
                $"مستحق غير محصّل برّه المعادلة خالص = " +
                $"{preview.UndistributedReceivable:N2} ج.م — ما بيدخلش " +
                "التوزيع إلا بعد ما يتحصّل فعلًا في توزيع لاحق.");
            // أرقام المعاينة مقربة لقرشين؛ أي فرق قرش في جمع
            // الخطوات المعروضة يُقال صراحة بدل ما يبان غلطة.
            var displayedDiff = preview.CollectedRevenue
                - preview.DirectCosts - preview.OverheadAmount
                - preview.NetProfit;
            if (displayedDiff != 0)
                lines.Add(
                    $"ملحوظة: جمع الخطوات المعروضة بيفرق {displayedDiff:N2} " +
                    "ج.م عن الصافي بسبب تقريب كل رقم لقرشين.");
            return string.Join("\n", lines);
        }

        private async void CommitButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireManager(Window.GetWindow(this)) || _busy)
                return;
            if (_preview is not PartnerDistributionPreview preview)
            {
                Warn("اعرض معاينة التوزيع أولًا، ثم ثبّت المعاينة المعروضة.",
                    PreviewButton);
                return;
            }
            if (preview.To.Date > DateTime.Today)
            {
                Warn($"الفترة تنتهي في {ArabicDate.Format(preview.To)} " +
                     "ولم تنتهِ بعد — المعاينة مسموحة والتثبيت بعد " +
                     "انتهاء آخر يوم فيها.", DistributionToDate);
                return;
            }

            var subject = preview.Scope == PartnerDistributionScope.Project
                && preview.ProjectId.HasValue
                ? $"مشروع «{ProjectDisplayName(preview.ProjectId.Value)}»"
                : "الفترة العامة";
            if (!SafeConfirm.Ask(Window.GetWindow(this),
                    $"تثبيت توزيع {subject} من {ArabicDate.Format(preview.From)} " +
                    $"إلى {ArabicDate.Format(preview.To)} نهائي ومقفل:\n" +
                    $"المعادلة: إيراد محصّل {preview.CollectedRevenue:N2} − " +
                    $"تكاليف مباشرة {preview.DirectCosts:N2} − تحميل مصروفات " +
                    $"عامة {preview.OverheadPercent:0.##}٪ من المحصّل " +
                    $"({preview.OverheadAmount:N2}) = صافي قابل للتوزيع " +
                    $"{preview.NetProfit:N2} ج.م، " +
                    $"وسيُرحَّل نصيب كل شريك من {preview.Lines.Count} شريكًا " +
                    "إلى حسابه الجاري. أي تصحيح بعد ذلك يكون بتسوية لا بتعديل التوزيع." +
                    (preview.Warnings.Count == 0
                        ? string.Empty
                        : "\n⚠️ " + string.Join("\n⚠️ ", preview.Warnings)) +
                    "\nهل تريد التثبيت؟",
                    "تأكيد تثبيت التوزيع",
                    yesText: "نعم، تثبيت التوزيع", noText: "لا، مراجعة المعاينة"))
                return;

            await RunBusyAsync("تثبيت التوزيع", async () =>
            {
                using var context = new AppDbContext();
                await CreateService(context).CommitDistributionAsync(
                    preview,
                    CurrentUser.LoggedInUser?.Username ?? "المدير");
                _preview = null;
                _previewRowCount = 0;
                PreviewGrid.ItemsSource = null;
                PreviewSummaryText.Text =
                    "ثُبّت التوزيع ورُحّلت الأنصبة للحسابات الجارية. " +
                    "لمعاينة توزيع آخر اضغط «معاينة التوزيع».";
                PreviewDetailsBorder.Visibility = Visibility.Collapsed;
                await LoadDistributionsAsync(context);
                await LoadCurrentAccountAsync(context);
                UpdateActionStates();
                ToastNotificationWindow.ShowSuccess(
                    "تم تثبيت التوزيع",
                    "التوزيع مقفل الآن وأنصبة الشركاء في حساباتهم الجارية.");
                return true;
            });
        }

        private void InvalidatePreview(string reason)
        {
            if (_preview == null)
                return;
            _preview = null;
            _previewRowCount = 0;
            PreviewGrid.ItemsSource = null;
            PreviewSummaryText.Text = reason;
            PreviewDetailsBorder.Visibility = Visibility.Collapsed;
            UpdateActionStates();
        }

        // ---------- الحساب الجاري والمسحوبات ----------

        private async void CurrentPartnerCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading)
                return;
            try
            {
                using var context = new AppDbContext();
                await LoadCurrentAccountAsync(context);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تحميل الحساب الجاري", ex);
            }
            UpdateActionStates();
        }

        private async void WithdrawButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireManager(Window.GetWindow(this)) || _busy)
                return;
            var partnerId = (CurrentPartnerCombo.SelectedItem as Option)?.Id;
            if (!partnerId.HasValue)
            {
                Warn("اختر الشريك أولًا، أو أضف شريكًا من تبويب الشركاء.",
                    CurrentPartnerCombo);
                return;
            }
            if (!TryParseDecimal(WithdrawalAmountBox.Text, out var amount)
                || amount <= 0)
            {
                Warn("مبلغ المسحوب يجب أن يكون رقمًا أكبر من صفر.",
                    WithdrawalAmountBox);
                return;
            }
            var date = WithdrawalDate.SelectedDate ?? DateTime.Today;
            if (date.Date > DateTime.Today)
            {
                Warn("تاريخ المسحوب في المستقبل — المسحوب يُسجَّل " +
                     "يوم صرفه فعلًا لا قبله.", WithdrawalDate);
                return;
            }
            var account = WithdrawalAccountCombo.SelectedItem as string
                ?? TreasuryBalanceService.CashAccount;
            var notes = string.IsNullOrWhiteSpace(WithdrawalNotesBox.Text)
                ? null : WithdrawalNotesBox.Text.Trim();
            var partnerName =
                (CurrentPartnerCombo.SelectedItem as Option)?.Name ?? "الشريك";
            if (!TryParseOptionalDecimal(
                    WithdrawalMonthlyLimitBox.Text, out var monthlyLimitValue)
                || monthlyLimitValue < 0)
            {
                Warn("حد المسحوبات الشهري يجب أن يكون رقمًا لا يقل عن صفر، " +
                     "أو اتركه فارغًا بلا حد شهري.",
                    WithdrawalMonthlyLimitBox);
                return;
            }
            decimal? monthlyLimit =
                string.IsNullOrWhiteSpace(WithdrawalMonthlyLimitBox.Text)
                    ? null : monthlyLimitValue;

            // تنبيه تجاوز الرصيد: الخدمة ترفض المسحوب المتجاوز
            // أصلًا، فيُمنع هنا برسالة واضحة قبل أي محاولة تسجيل.
            if (_hasCurrentBalance && amount > _currentBalance)
            {
                MessageBox.Show(Window.GetWindow(this)!,
                    $"⚠️ المسحوب {amount:N2} ج.م يتجاوز رصيد «{partnerName}» " +
                    $"الجاري الحالي {_currentBalance:N2} ج.م، ولن يُسجَّل " +
                    "حتى لا يصبح الشريك مدينًا للمكتب بلا تسوية. " +
                    "خفّض المبلغ أو ثبّت توزيعًا مستحقًا أولًا.",
                    "تنبيه: تجاوز الرصيد الجاري",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                WithdrawalAmountBox.Focus();
                return;
            }

            await RunBusyAsync("تسجيل المسحوب", async () =>
            {
                using var context = new AppDbContext();
                await CreateService(context).RecordWithdrawalAsync(
                    partnerId.Value, amount, date, account, notes,
                    monthlyLimit: monthlyLimit);
                WithdrawalAmountBox.Text = string.Empty;
                WithdrawalNotesBox.Text = string.Empty;
                await LoadCurrentAccountAsync(context);
                ToastNotificationWindow.ShowSuccess(
                    "تم تسجيل المسحوب",
                    $"سُجّل مسحوب {amount:N2} ج.م لصالح «{partnerName}» " +
                    $"من خزينة {account}.");
                return true;
            });
        }

        /// <summary>
        /// قيد تسوية موقّع صغير في جاري الشريك المختار: مبلغ
        /// بإشارته (+ دائن له / − مدين عليه) وسبب إلزامي،
        /// بتأكيد صريح باتجاهه قبل الحفظ. بلا حركة خزينة —
        /// الخدمة تفرض الصلاحية والسبب وعدم المستقبل.
        /// </summary>
        private async void AdjustmentButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireManager(Window.GetWindow(this)) || _busy)
                return;
            var partnerId = (CurrentPartnerCombo.SelectedItem as Option)?.Id;
            if (!partnerId.HasValue)
            {
                Warn("اختر الشريك أولًا، أو أضف شريكًا من تبويب الشركاء.",
                    CurrentPartnerCombo);
                return;
            }
            if (!TryParseDecimal(AdjustmentAmountBox.Text, out var amount)
                || amount == 0)
            {
                Warn("مبلغ التسوية يجب أن يكون رقمًا موقّعًا غير صفري: " +
                     "موجب دائن للشريك (له) وسالب مدين عليه.",
                    AdjustmentAmountBox);
                return;
            }
            var reason = AdjustmentReasonBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(reason))
            {
                Warn("سبب التسوية إلزامي — اكتب سببها حتى يبقى " +
                     "القيد مفسَّرًا في الحساب الجاري.",
                    AdjustmentReasonBox);
                return;
            }
            var date = AdjustmentDate.SelectedDate ?? DateTime.Today;
            if (date.Date > DateTime.Today)
            {
                Warn("تاريخ التسوية في المستقبل — التسوية تُقيَّد " +
                     "بتاريخها الفعلي لا قبله.", AdjustmentDate);
                return;
            }
            var partnerName =
                (CurrentPartnerCombo.SelectedItem as Option)?.Name ?? "الشريك";
            if (!SafeConfirm.Ask(Window.GetWindow(this),
                    $"تسوية {(amount > 0 ? "دائنة" : "مدينة")} بمبلغ " +
                    $"{Math.Abs(amount):N2} ج.م {(amount > 0 ? "لصالح" : "على")} " +
                    $"«{partnerName}» بتاريخ {ArabicDate.Format(date)}.\n" +
                    $"السبب: {reason}\n" +
                    "قيد في الحساب الجاري فقط بلا حركة خزينة. هل تريد تسجيلها؟",
                    "تأكيد قيد التسوية",
                    yesText: "نعم، سجّل التسوية", noText: "لا، أراجع الإدخال"))
                return;

            await RunBusyAsync("تسجيل التسوية", async () =>
            {
                using var context = new AppDbContext();
                await CreateService(context).RecordAdjustmentAsync(
                    partnerId.Value, amount, date, reason);
                AdjustmentAmountBox.Text = string.Empty;
                AdjustmentReasonBox.Text = string.Empty;
                await LoadCurrentAccountAsync(context);
                ToastNotificationWindow.ShowSuccess(
                    "تم تسجيل التسوية",
                    $"سُجّلت تسوية {amount:N2} ج.م في جاري «{partnerName}» " +
                    $"بسبب: {reason}");
                return true;
            });
        }

        // ---------- تقارير ----------

        private bool TryReadReportPeriod(out DateTime from, out DateTime to)
        {
            from = ReportFromDate.SelectedDate
                   ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            to = ReportToDate.SelectedDate ?? DateTime.Today;
            if (to.Date < from.Date)
                return Warn("تاريخ نهاية فترة التقرير قبل بدايتها — راجع الفترة.",
                    ReportToDate);
            return true;
        }

        private async void LoadReportButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireManager(Window.GetWindow(this)) || _busy)
                return;
            if (!TryReadReportPeriod(out var from, out var to))
                return;

            await RunBusyAsync("عرض تقرير الشركاء", async () =>
            {
                using var context = new AppDbContext();
                var fromDay = from.Date;
                var toExclusive = to.Date.AddDays(1);
                var distributions = await context.PartnerDistributions
                    .AsNoTracking()
                    .Where(d => d.DistributionDate >= fromDay
                                && d.DistributionDate < toExclusive)
                    .OrderBy(d => d.DistributionDate).ThenBy(d => d.Id)
                    .ToListAsync();
                var ids = distributions.Select(d => d.Id).ToList();
                var lines = ids.Count == 0
                    ? new List<PartnerDistributionLine>()
                    : await context.PartnerDistributionLines.AsNoTracking()
                        .Where(l => ids.Contains(l.DistributionId))
                        .ToListAsync();

                var partnerNames = _partners.ToDictionary(p => p.Id, p => p.Name);

                // نصيب لكل مشروع (والفترة العامة سطرها) لكل شريك.
                // التجميع بهوية الموضوع (النطاق + رقم المشروع) لا
                // باسم عرضه: مشروعان بالاسم نفسه أو مشروع اسمه
                // «فترة عامة» لا يندمجان. النسبة موزونة لا متوسط
                // حسابي: مجموع نصيب الشريك ÷ مجموع صافي ربح
                // توزيعات الموضوع نفسه بالفترة × 100.
                var rows = PartnerReportExportService
                    .AggregateLinesBySubjectIdentity(distributions, lines)
                    .Select(a => new PartnerReportRow
                    {
                        ProjectName = a.SiteProjectId.HasValue
                            ? ProjectDisplayName(a.SiteProjectId.Value)
                            : "فترة عامة",
                        PartnerName = partnerNames.TryGetValue(
                            a.PartnerId, out var partner)
                            ? partner : $"شريك #{a.PartnerId}",
                        SharePercent =
                            PartnerReportExportService.WeightedSharePercent(
                                a.Amount, a.SubjectNetProfit),
                        Amount = a.Amount
                    })
                    .OrderBy(r => r.ProjectName).ThenBy(r => r.PartnerName)
                    .ToList();
                ReportGrid.ItemsSource = rows;

                var totals = lines
                    .GroupBy(l => l.PartnerId)
                    .Select(g => new
                    {
                        Name = partnerNames.TryGetValue(g.Key, out var n)
                            ? n : $"شريك #{g.Key}",
                        Total = g.Sum(l => l.Amount)
                    })
                    .OrderByDescending(t => t.Total)
                    .ToList();
                var netTotal = distributions.Sum(d => d.NetProfit);
                var sharesTotal = lines.Sum(l => l.Amount);
                var overlapWarnings =
                    PartnerReportExportService.OverlapWarnings(distributions);
                ReportSummaryText.Text = distributions.Count == 0
                    ? $"لا توزيعات ثابتة بين {ArabicDate.Format(from)} و" +
                      $"{ArabicDate.Format(to)} — ثبّت توزيعًا من تبويب " +
                      "أحداث التوزيع أو وسّع الفترة."
                    : $"إجمالي الفترة من {ArabicDate.Format(from)} إلى " +
                      $"{ArabicDate.Format(to)}: " +
                      $"{distributions.Count} توزيعًا، صافي ربح موزع " +
                      $"{netTotal:N2} ج.م، مجموع أنصبة الشركاء " +
                      $"{sharesTotal:N2} ج.م" +
                      (netTotal == sharesTotal
                          ? " (متساويان). "
                          : $"، والفرق {netTotal - sharesTotal:N2} ج.م جزء غير " +
                            "موزع (نسب عضوية أقل من 100% أو بلا أعضاء/أوزان). ") +
                      "النسبة في الجدول موزونة بمبالغ التوزيعات لا متوسط حسابي. " +
                      "إجمالي نصيب كل شريك: " +
                      string.Join("، ", totals.Select(
                          t => $"{t.Name} {t.Total:N2} ج.م")) + "." +
                      (overlapWarnings.Count == 0
                          ? string.Empty
                          : "\n" + string.Join("\n", overlapWarnings));
                return true;
            });
        }

        private async void ExportReportButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireManager(Window.GetWindow(this)) || _busy)
                return;
            if (!PermissionService.RequireOrWarn(AppPermission.Export, Window.GetWindow(this)))
                return;
            if (!TryReadReportPeriod(out var from, out var to))
                return;

            await RunBusyAsync("تصدير تقرير الشركاء", async () =>
            {
                using var context = new AppDbContext();
                var document = await new PartnerReportExportService(context)
                    .BuildPartnerReportDocumentAsync(from, to);
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: Window.GetWindow(this));
                return true;
            });
        }

        private async void PrintReportButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireManager(Window.GetWindow(this)) || _busy)
                return;
            if (!PermissionService.RequireOrWarn(AppPermission.Print, Window.GetWindow(this)))
                return;
            if (!TryReadReportPeriod(out var from, out var to))
                return;

            await RunBusyAsync("طباعة تقرير الشركاء", async () =>
            {
                using var context = new AppDbContext();
                var document = await new PartnerReportExportService(context)
                    .BuildPartnerReportDocumentAsync(from, to);
                ReportPrintHelper.ShowPrintWindow(document, Window.GetWindow(this));
                return true;
            });
        }

        // ---------- تنقل وأزرار عامة ----------

        private async void RefreshButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            InvalidatePreview("حُدّثت البيانات — أعد معاينة التوزيع قبل التثبيت.");
            await LoadAllAsync();
            ToastNotificationWindow.ShowSuccess(
                "تم التحديث", "حُدّثت بيانات الشركاء من قاعدة البيانات.");
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            // مستضافًا يطلب مسار الرئيسية من Shell (وحارس
            // مغادرته يسأل عن نموذج الشريك)؛ بلا مشترك
            // التنقل المركزي الكلاسيكي بحارسه كما كان
            if (RequestRoute("home"))
                return;
            WindowStateService.Navigate(Window.GetWindow(this), new HomePage());
        }

        private async void ClearFilterButton_Click(
            object sender, RoutedEventArgs e)
        {
            _projectFilterId = null;
            _loading = true;
            MembershipFilterCombo.SelectedIndex = 0;
            _loading = false;
            try
            {
                using var context = new AppDbContext();
                await LoadMembershipsAsync(context);
                await LoadDistributionsAsync(context);
                UpdateFilterBanner();
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إلغاء فلتر المشروع", ex);
            }
        }

        // ---------- حالة الأزرار وتلميحات المعطّل ----------

        private void UpdateActionStates()
        {
            var manager = IsManager;
            AddPartnerButton.IsEnabled = manager && !_busy;
            SaveSharesButton.IsEnabled =
                manager && !_busy && _selectedPartner != null;
            if (_selectedPartner == null)
                DisabledButtonTooltips.SetReason(SaveSharesButton,
                    "غير متاح: اختر شريكًا من الجدول أولًا لتعديل أسهمه.");
            else
                SaveSharesButton.ToolTip =
                    "حفظ أسهم/نوع/مقابل عمل/رأس مال الشريك المحدد بسريان من التاريخ المدخل";

            AddMembershipButton.IsEnabled = manager && !_busy
                && _projectOptions.Count > 0 && _partners.Count > 0;
            if (_partners.Count == 0)
                DisabledButtonTooltips.SetReason(AddMembershipButton,
                    "غير متاح: لا شركاء بعد — أضف شريكًا من تبويب الشركاء أولًا.");
            else if (_projectOptions.Count == 0)
                DisabledButtonTooltips.SetReason(AddMembershipButton,
                    "غير متاح: لا مشروعات بعد — أنشئ مشروعًا من متابعة المواقع أولًا.");
            else
                AddMembershipButton.ToolTip =
                    "ربط الشريك بالمشروع بالنسبة وتاريخي الدخول والخروج المدخلة";

            DistributionProjectCombo.IsEnabled = IsProjectScope;
            DistributionProjectCombo.ToolTip = IsProjectScope
                ? "المشروع المراد توزيع ربحه"
                : "غير متاح في توزيع الفترة العامة: الربح للمكتب كله لا لمشروع بعينه";

            PreviewButton.IsEnabled = manager && !_busy;
            CommitButton.IsEnabled = manager && !_busy
                && _preview != null && _previewRowCount > 0;
            if (_preview == null)
                DisabledButtonTooltips.SetReason(CommitButton,
                    "غير متاح: اعرض معاينة التوزيع وراجع نصيب كل شريك أولًا، ثم ثبّت.");
            else if (_previewRowCount == 0)
                DisabledButtonTooltips.SetReason(CommitButton,
                    "غير متاح: المعاينة بلا أنصبة — أضف شركاء/أعضاء للمشروع أو راجع الفترة ثم أعد المعاينة.");
            else
                CommitButton.ToolTip =
                    "تثبيت المعاينة المعروضة وترحيل نصيب كل شريك لحسابه الجاري";

            var hasCurrentPartner =
                (CurrentPartnerCombo.SelectedItem as Option)?.Id != null;
            WithdrawButton.IsEnabled = manager && !_busy && hasCurrentPartner;
            if (!hasCurrentPartner)
                DisabledButtonTooltips.SetReason(WithdrawButton,
                    "غير متاح: اختر الشريك أولًا، أو أضف شريكًا من تبويب الشركاء.");
            else
                WithdrawButton.ToolTip =
                    "تسجيل المسحوب على الحساب الجاري للشريك وصرفه من حساب الصرف المختار";

            AdjustmentButton.IsEnabled = manager && !_busy && hasCurrentPartner;
            if (!hasCurrentPartner)
                DisabledButtonTooltips.SetReason(AdjustmentButton,
                    "غير متاح: اختر الشريك أولًا، أو أضف شريكًا من تبويب الشركاء.");
            else
                AdjustmentButton.ToolTip =
                    "قيد تسوية موقّع في جاري الشريك المختار بسبب إلزامي، بلا حركة خزينة";

            LoadReportButton.IsEnabled = manager && !_busy;
            ExportReportButton.IsEnabled = manager && !_busy;
            PrintReportButton.IsEnabled = manager && !_busy;
            RefreshButton.IsEnabled = !_busy;
        }

        // ---------- لوحة المفاتيح ----------

        private void AttachEnterKeys()
        {
            // Enter في نموذج الشريك: إضافة أو حفظ تعديل حسب التحديد
            foreach (var box in new[]
                     {
                         PartnerNameBox, PartnerShareBox,
                         PartnerWorkCompBox, PartnerCapitalBox
                     })
            {
                box.KeyDown += async (_, e) =>
                {
                    if (e.Key != Key.Enter)
                        return;
                    e.Handled = true;
                    if (_selectedPartner != null)
                        await SaveSharesAsync();
                    else
                        await AddPartnerAsync();
                };
            }
            MembershipShareBox.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter)
                    return;
                e.Handled = true;
                AddMembershipButton_Click(this, new RoutedEventArgs());
            };
            OverheadPercentBox.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter)
                    return;
                e.Handled = true;
                PreviewButton_Click(this, new RoutedEventArgs());
            };
            WithdrawalAmountBox.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter)
                    return;
                e.Handled = true;
                WithdrawButton_Click(this, new RoutedEventArgs());
            };
            foreach (var box in new[] { AdjustmentAmountBox, AdjustmentReasonBox })
                box.KeyDown += (_, e) =>
                {
                    if (e.Key != Key.Enter)
                        return;
                    e.Handled = true;
                    AdjustmentButton_Click(this, new RoutedEventArgs());
                };
        }

        private void AttachPreviewInvalidation()
        {
            // أي تغيير في مدخلات المعاينة بعد عرضها يلغيها:
            // لا يُثبَّت رقم غير الرقم المعروض على الشاشة.
            const string reason =
                "تغيّرت مدخلات التوزيع — أعد المعاينة قبل التثبيت.";
            OverheadPercentBox.TextChanged += (_, _) =>
            {
                if (!_loading) InvalidatePreview(reason);
            };
            DistributionFromDate.SelectedDateChanged += (_, _) =>
            {
                if (!_loading) InvalidatePreview(reason);
            };
            DistributionToDate.SelectedDateChanged += (_, _) =>
            {
                if (!_loading) InvalidatePreview(reason);
            };
            DistributionProjectCombo.SelectionChanged += (_, _) =>
            {
                if (!_loading) InvalidatePreview(reason);
            };
            LossBasisCombo.SelectionChanged += (_, _) =>
            {
                if (!_loading) InvalidatePreview(reason);
            };
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape)
                return;
            // Esc: تفريغ نموذج الشريك إن كان فيه إدخال، وإلا إلغاء معاينة
            if (MainTabs.SelectedItem == PartnersTab
                && (!string.IsNullOrWhiteSpace(PartnerNameBox.Text)
                    || _selectedPartner != null))
            {
                ClearPartnerForm();
                e.Handled = true;
            }
            else if (_preview != null)
            {
                InvalidatePreview(
                    "أُلغيت المعاينة — اضغط «معاينة التوزيع» لعرضها من جديد.");
                e.Handled = true;
            }
        }

        // ---------- مساعدات ----------

        private async Task<bool> RunBusyAsync(
            string action, Func<Task<bool>> work)
        {
            _busy = true;
            UpdateActionStates();
            try
            {
                return await work();
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), action, ex);
                return false;
            }
            finally
            {
                _busy = false;
                UpdateActionStates();
            }
        }

        private bool Warn(string message, FrameworkElement? focus)
        {
            MessageBox.Show(Window.GetWindow(this)!, message, "راجع الإدخال",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            focus?.Focus();
            return false;
        }

        /// <summary>رقم عشري بأرقام عربية أو لاتينية وفاصلة عربية أو نقطة.</summary>
        private static bool TryParseDecimal(string? text, out decimal value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            var normalized = new string(text.Trim().Select(c => c switch
            {
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                '٫' or ',' => '.',
                '−' => '-', // علامة سالب عربية/طباعية لمبلغ التسوية الموقّع
                '٬' => '\0',
                _ => c
            }).Where(c => c != '\0').ToArray());
            return decimal.TryParse(normalized,
                NumberStyles.Number, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryParseOptionalDecimal(
            string? text, out decimal value)
        {
            value = 0;
            return string.IsNullOrWhiteSpace(text)
                   || TryParseDecimal(text, out value);
        }
    }
}
