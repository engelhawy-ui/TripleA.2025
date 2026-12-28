using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Eta;

namespace SimpleAccountingAppNew.Views.Plan4
{
    /// <summary>
    /// نقطة 10: زر إرسال ETA لبيئة ما قبل الإنتاج (preprod)
    /// منفصل عن المحاكاة وعن أزرار «تسجيل» دورة الحياة.
    /// مقفل افتراضيًا: لا يحدث أي اتصال إلا بصلاحية
    /// SubmitEtaPreProduction (مسؤول/مدير) وتفعيل صريح على
    /// الجهاز واعتماد ERP وختم مضبوطين خارج البرنامج
    /// وتأكيد آمن افتراضه «لا». الإنتاج مقفل ولا زر له.
    /// الحمولة JSON غير موقّع يلصقه المسؤول كما بُني
    /// (عينة/مسودة فاتورة المكتب)؛ لا بيانات تُخترع هنا
    /// ومسودات فواتير الشراء لا تُرسل (المورد مصدّرها).
    /// </summary>
    public partial class ComplianceContent
    {
        private EtaPreprodSubmissionService? _etaPreprodService;
        // سجل عدم تكرار واحد لجلسة الصفحة، يبقى حتى عند
        // إعادة قراءة إعداد الجهاز فلا يُنسى إرسال سابق
        private readonly EtaInMemorySubmissionStore
            _etaPreprodStore = new EtaInMemorySubmissionStore();

        private EtaPreprodSubmissionService EtaPreprodService =>
            _etaPreprodService ??= new EtaPreprodSubmissionService(
                EtaPreprodConfig.FromEnvironment(),
                store: _etaPreprodStore);

        private void RefreshEtaPreprodStatus_Click(
            object sender, RoutedEventArgs e)
        {
            // إعادة قراءة إعداد الجهاز عند الطلب، بلا أسرار
            _etaPreprodService = new EtaPreprodSubmissionService(
                EtaPreprodConfig.FromEnvironment(),
                store: _etaPreprodStore);
            EtaPreprodStatusText.Text =
                EtaPreprodService.Config.StatusText;
        }

        private async void SubmitEtaPreprod_Click(
            object sender, RoutedEventArgs e)
        {
            if (!PermissionService.CanCurrentUser(
                    AppPermission.SubmitEtaPreProduction))
            {
                EtaPreprodStatusText.Text =
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole,
                        AppPermission.SubmitEtaPreProduction);
                return;
            }
            string payload = EtaPreprodPayloadBox.Text?.Trim()
                ?? string.Empty;
            if (payload.Length == 0)
            {
                EtaPreprodStatusText.Text =
                    "الصق حمولة مستند ETA (JSON غير موقّع برقمه الداخلي) أولًا؛ لا بيانات تُخترع هنا.";
                return;
            }
            bool confirmed = SafeConfirm.Ask(
                Window.GetWindow(this),
                "سيُوقَّع هذا المستند بالختم المضبوط ويُرسَل إلى بيئة "
                + "ما قبل الإنتاج (preprod) فقط في منظومة ETA.\n\n"
                + "لن يصل إلى الإنتاج، والقبول هناك دخول تحقق تجريبي "
                + "لا اعتماد نهائي.\n\nهل تؤكد الإرسال التجريبي؟",
                "تأكيد إرسال ETA لما قبل الإنتاج",
                yesText: "نعم، أرسل لما قبل الإنتاج",
                noText: "لا، إلغاء");
            if (!confirmed)
            {
                EtaPreprodStatusText.Text =
                    "أُلغي الإرسال التجريبي؛ لم يُرسَل شيء ولم يحدث اتصال.";
                return;
            }
            SubmitEtaPreprodButton.IsEnabled = false;
            try
            {
                EtaPreprodStatusText.Text =
                    "جارٍ التوقيع والإرسال لبيئة ما قبل الإنتاج فقط…";
                EtaPreprodSubmitOutcome outcome =
                    await EtaPreprodService.SubmitAsync(
                        PermissionService.CurrentRole,
                        payload,
                        confirmedPreprod: true);
                EtaPreprodStatusText.Text = outcome.ArabicSummary;
                if (!string.IsNullOrWhiteSpace(outcome.EtaUuid))
                    EtaPreprodUuidBox.Text = outcome.EtaUuid;
            }
            catch (Exception ex)
            {
                // رسائل الخدمة والعميل عربية وبلا أسرار
                EtaPreprodStatusText.Text =
                    "لم يكتمل إرسال ما قبل الإنتاج: " + ex.Message;
            }
            finally
            {
                SubmitEtaPreprodButton.IsEnabled = true;
            }
        }

        private async void QueryEtaPreprodStatus_Click(
            object sender, RoutedEventArgs e)
        {
            if (!PermissionService.CanCurrentUser(
                    AppPermission.SubmitEtaPreProduction))
            {
                EtaPreprodStatusText.Text =
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole,
                        AppPermission.SubmitEtaPreProduction);
                return;
            }
            QueryEtaPreprodStatusButton.IsEnabled = false;
            try
            {
                EtaActualDocumentStatus status =
                    await EtaPreprodService.GetDocumentStatusAsync(
                        PermissionService.CurrentRole,
                        EtaPreprodUuidBox.Text?.Trim()
                            ?? string.Empty);
                EtaPreprodStatusText.Text =
                    "حالة المستند في ما قبل الإنتاج فقط: "
                    + status.RawStatus
                    + (string.IsNullOrWhiteSpace(status.InternalId)
                        ? string.Empty
                        : " — الرقم الداخلي: " + status.InternalId)
                    + ". الحالة النهائية valid/invalid هي الحكم، "
                    + "لا قبول الإرسال وحده.";
            }
            catch (Exception ex)
            {
                EtaPreprodStatusText.Text =
                    "تعذر الاستعلام في ما قبل الإنتاج: " + ex.Message;
            }
            finally
            {
                QueryEtaPreprodStatusButton.IsEnabled = true;
            }
        }
    }
}
