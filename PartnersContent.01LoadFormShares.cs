// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من PartnersContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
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
    partial class PartnersContent
    {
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
                ? SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerTextBrush")
                : SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush");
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
    }
}
