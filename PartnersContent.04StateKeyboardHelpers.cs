// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من PartnersContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class PartnersContent
    {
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
            AppDialogs.Show(Window.GetWindow(this)!, message, "راجع الإدخال",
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
