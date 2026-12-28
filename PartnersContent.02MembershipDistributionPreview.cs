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
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class PartnersContent
    {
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
    }
}
