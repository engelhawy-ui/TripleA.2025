// AuditTrailWindow.xaml.cs
// شاشة سجل التدقيق الموحدة (بند 6): تغييرات بيانات + دخول +
// نسخ/استعادة/تجربة/مزامنة + طباعة/تصدير + مشروعات موقع،
// بحث وفلترة قسم، وتحقق من كل سلاسل البصمات. للمسؤول
// والمدير فقط بصلاحية سجل التدقيق القائمة نفسها؛ قراءة
// السجل حساسة كالبيانات نفسها. سجل كتابة AI يبقى في ملفه
// المنفصل (SQL خام قد يحمل بيانات حساسة) ويُعلن ذلك هنا.
using System.IO;
using System.Windows;
using Microsoft.Win32;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    public partial class AuditTrailWindowContent : ReportsAdminContentBase
    {
        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home);
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e) =>
            ReportNavigation.ExitApp();

        /// <summary>من يحق له فتح سجل التدقيق: المسؤول والمدير فقط.</summary>
        public static bool CanViewAuditTrail(UserRole? role)
            => PermissionService.Can(role, AppPermission.ViewExportAudit);

        public AuditTrailWindowContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton);
            SetUnsavedChangesTitle("سجل التدقيق");
            GuardPermissionOnLoad(
                () => CanViewAuditTrail(CurrentUser.LoggedInUser?.Role),
                () => "سجل التدقيق متاح للمسؤول والمدير فقط.");
            CategoryCombo.Items.Add(new ComboBoxItem
            {
                Content = "كل الأقسام",
                Tag = null
            });
            foreach (string category in AuditTrailQueryService.Categories)
                CategoryCombo.Items.Add(new ComboBoxItem
                {
                    Content = category,
                    Tag = category
                });
            CategoryCombo.SelectedIndex = 0;

            Loaded += (_, _) =>
            {
                if (CanViewAuditTrail(CurrentUser.LoggedInUser?.Role))
                    Reload();
            };
        }

        public override void RefreshOnActivate()
        {
            if (CanViewAuditTrail(CurrentUser.LoggedInUser?.Role))
                Reload();
        }

        private string? SelectedCategory =>
            (CategoryCombo.SelectedItem as ComboBoxItem)?.Tag as string;

        private void Reload()
        {
            try
            {
                // مراجعة سند الثانية (2): الفترة من أداتي
                // التاريخ تُرسل فعلًا للاستعلام، لا بحث/قسم فقط
                var (from, to) = AuditTrailQueryService.PeriodBounds(
                    FromDatePicker.SelectedDate,
                    ToDatePicker.SelectedDate);
                using var context = DbContextManager.CreateContext();
                var rows = AuditTrailQueryService.Query(
                    context,
                    category: SelectedCategory,
                    search: SearchBox.Text,
                    from: from,
                    to: to,
                    limit: 1000);
                AuditGrid.ItemsSource = rows;
                string periodText =
                    from == null && to == null
                        ? "كل الفترة. "
                        : $"الفترة: {(from?.ToString("yyyy-MM-dd") ?? "البداية")} " +
                          $"إلى {(to?.ToString("yyyy-MM-dd") ?? "الآن")}. ";
                StatusText.Text =
                    $"المعروض {rows.Count} حدثًا (أحدث 1000). " +
                    periodText +
                    "تغييرات البيانات تسافر مع القاعدة والمزامنة، " +
                    "وأحداث الدخول والنسخ والمزامنة سجل هذا الجهاز. " +
                    "سجل كتابة المساعد AI في ملفه المنفصل ولا يُعرض هنا. " +
                    "السلاسل تكشف العبث ولا تمنعه ممن يملك ملفات الجهاز.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ArabicError.Format(
                    "قراءة سجل التدقيق", ex.InnerException ?? ex);
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e) =>
            Reload();

        private void VerifyButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using var context = DbContextManager.CreateContext();
                var (ok, report) =
                    AuditTrailQueryService.VerifyAllChains(context);
                AppDialogs.Show(report, "التحقق من سلامة سلاسل التدقيق",
                    MessageBoxButton.OK,
                    ok ? MessageBoxImage.Information
                       : MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "التحقق من سلامة سلاسل التدقيق",
                    ex.InnerException ?? ex, "خطأ في التحقق");
            }
        }

        private void ExportAuditButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.ExportAudit);
        }

        private void ClearPeriodButton_Click(
            object sender, RoutedEventArgs e)
        {
            FromDatePicker.SelectedDate = null;
            ToDatePicker.SelectedDate = null;
            Reload();
        }


        /// <summary>
        /// مرساة تدقيق خارجية: تصدير رؤوس السلاسل الثلاث
        /// لملف يحفظه المستخدم خارج الجهاز، فيكشف أي رجوع
        /// للخلف لاحقًا ولو عُبث بمرجع الرأس المحلي. حدث
        /// التصدير نفسه يُسجل في سجل الجهاز ببصمة المرساة
        /// (بعد كتابة الملف؛ تقدم السلسلة بعده طبيعي).
        /// </summary>
        private void ExportAnchorButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using var context = DbContextManager.CreateContext();
                var snapshots = AuditExternalAnchor.CollectCurrent(context);
                var anchor = AuditExternalAnchor.Build(snapshots);
                if (anchor.Heads.Count == 0)
                {
                    AppDialogs.Show(
                        "لا رؤوس سلاسل بعد لتصدير مرساة منها.",
                        "مرساة تدقيق خارجية",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var dialog = new SaveFileDialog
                {
                    Filter = "مرساة تدقيق TRIPLE.A (*.anchor.json)|*.anchor.json",
                    DefaultExt = ".anchor.json",
                    FileName = $"triplea-audit-anchor-{DateTime.Now:yyyyMMdd_HHmmss}.anchor.json",
                    Title = "حفظ مرساة التدقيق خارج الجهاز"
                };
                if (dialog.ShowDialog(HostWindow) != true)
                    return;
                File.WriteAllText(
                    dialog.FileName, AuditExternalAnchor.Serialize(anchor));
                bool recorded = DeviceAudit.TryRecord(
                    DeviceAuditCategory.Other, "AuditAnchorExported",
                    "صُدّرت مرساة تدقيق خارجية برؤوس السلاسل الحالية",
                    reference: "بصمة المرساة: " + anchor.Digest);
                AppDialogs.Show(
                    $"حُفظت المرساة ({anchor.Heads.Count} رأس سلسلة) في:\n{dialog.FileName}\n\n" +
                    "احفظ نسخة خارج هذا الجهاز (فلاشة/بريد/سحابة شخصية) وجدّدها دوريًا؛ " +
                    "قيمتها في نسختها الخارجية، وملف على الجهاز نفسه لا يحمي من عبث به." +
                    (recorded ? string.Empty
                        : "\n\n⚠ تعذر تسجيل حدث التصدير في سجل الجهاز: "
                          + (DeviceAudit.LastError ?? "سبب غير معروف")),
                    "مرساة تدقيق خارجية",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Reload();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تصدير مرساة التدقيق",
                    ex.InnerException ?? ex, "خطأ في التصدير");
            }
        }

        private void VerifyAnchorButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dialog = new OpenFileDialog
                {
                    Filter = "مرساة تدقيق TRIPLE.A (*.anchor.json)|*.anchor.json|كل الملفات (*.*)|*.*",
                    Title = "اختيار ملف مرساة التدقيق الخارجية"
                };
                if (dialog.ShowDialog(HostWindow) != true)
                    return;
                if (!AuditExternalAnchor.TryParse(
                        File.ReadAllText(dialog.FileName),
                        out var anchor, out string error)
                    || anchor is null)
                {
                    AppDialogs.Show(error, "التحقق من مرساة خارجية",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                using var context = DbContextManager.CreateContext();
                var result = AuditExternalAnchor.Verify(
                    anchor, AuditExternalAnchor.CollectCurrent(context));
                AppDialogs.Show(
                    $"مرساة من {anchor.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} " +
                    $"على جهاز {anchor.MachineName}:\n\n" +
                    string.Join(Environment.NewLine, result.LinesArabic),
                    "التحقق من مرساة خارجية",
                    MessageBoxButton.OK,
                    result.Ok ? MessageBoxImage.Information
                              : MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "التحقق من مرساة خارجية",
                    ex.InnerException ?? ex, "خطأ في التحقق");
            }
        }

        /// <summary>
        /// اعتراف موثق يدوي (مراجعة سند الثانية 1): بعد
        /// استعادة مشروعة لم تمر بمسار البرنامج، أو ضياع/
        /// تلف ملف حالة الرأس، وبقرار صريح من مسؤول/مدير
        /// يرى هذا التحذير. الحدث المسجل يذكر الرؤوس
        /// السابقة قبل أي ضبط.
        /// </summary>
        private void AcknowledgeBaselineButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (CurrentUser.LoggedInUser?.Role != UserRole.Admin)
            {
                AppDialogs.Show(
                    "اعتراف الاستعادة وضبط خط الأساس للأدمن فقط.",
                    "اعتراف موثق وضبط خط الأساس",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string reason = Microsoft.VisualBasic.Interaction.InputBox(
                "سبب الاعتراف بالاستعادة (إلزامي):",
                "اعتراف موثق وضبط خط الأساس", "");
            if (string.IsNullOrWhiteSpace(reason))
                return;
            var answer = AppDialogs.Show(
                "هذا يعيد ضبط خط أساس رأس سلسلة تدقيق البيانات " +
                "بعد تسجيل حدث اعتراف موثق يذكر الرؤوس السابقة.\n\n" +
                "استعمله فقط بعد استعادة مشروعة أو ضياع/تلف ملف " +
                "حالة الرأس وبعد مراجعة سبب الرجوع؛ ضبطه يخفي " +
                "كشف أي رجوع سابق غير مشروع بهذا المرجع.\n\n" +
                "هل تؤكد الاعتراف وإعادة الضبط؟",
                "اعتراف موثق وضبط خط الأساس",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;
            bool done = DeviceAudit.AcknowledgeHeadBaselineReset(
                "اعتراف موثق يدوي من شاشة سجل التدقيق وإعادة " +
                "ضبط خط أساس رأس السلسلة — السبب: " + reason.Trim());
            AppDialogs.Show(
                done
                    ? "سُجل حدث الاعتراف وأُعيد ضبط خط الأساس. " +
                      "شغّل «التحقق من سلامة السلاسل» لبناء " +
                      "المرجع من القاعدة الحالية."
                    : "تعذر تسجيل حدث الاعتراف، فلم يُضبط خط " +
                      "الأساس: " + (DeviceAudit.LastError ?? "سبب غير معروف"),
                "اعتراف موثق وضبط خط الأساس",
                MessageBoxButton.OK,
                done ? MessageBoxImage.Information
                     : MessageBoxImage.Warning);
            if (done)
                Reload();
        }
    }
}
