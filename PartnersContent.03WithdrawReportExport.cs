// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من PartnersContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class PartnersContent
    {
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
                AppDialogs.Show(Window.GetWindow(this)!,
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
            // مسار الرئيسية من Shell (وحارس مغادرته يسأل عن
            // نموذج الشريك).
            RequestRoute("home");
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
    }
}
