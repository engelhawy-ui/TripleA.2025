// تشفير النسخ والتحقق من إعداداته وحفظها.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using System.IO;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    partial class BackupRestoreWindowContent
    {

        private void RefreshBackupEncryptionStatus()
        {
            bool hasPassword = BackupEncryptionPolicy.HasStoredPassword;
            BackupEncryptionStatusTextBlock.Text = hasPassword
                ? "كلمة سر محفوظة على هذا الجهاز (مشفرة بحماية ويندوز DPAPI ولا تظهر هنا) — اترك الحقلين فارغين للإبقاء عليها."
                : "لا توجد كلمة سر محفوظة على هذا الجهاز بعد — عيّنها قبل تفعيل التشفير.";
            DeleteBackupPasswordButton.IsEnabled = hasPassword;
        }

        private void DeleteBackupPasswordButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    HostWindow))
                return;
            bool confirmed = SafeConfirm.Ask(HostWindow,
                "حذف كلمة سر تشفير النسخ المحفوظة على هذا الجهاز؟\n\n" +
                "• النسخ المشفرة ونسخة Google Drive المشفرة لن تُفك من هذا الجهاز " +
                "إلا بإدخال كلمة السر يدويًا عند الاستعادة/التنزيل.\n" +
                "• إن نسيت كلمة السر نفسها فالنسخ المشفرة ضائعة نهائيًا — لا استرداد.\n" +
                "• إن كان التشفير مفعَّلًا ستفشل النسخ والمزامنة صراحة حتى تعيّن " +
                "كلمة سر جديدة أو تعطّل التشفير.",
                "حذف كلمة سر التشفير المحفوظة",
                yesText: "نعم، احذفها", noText: "لا، إبقاء");
            if (!confirmed)
                return;
            try
            {
                BackupEncryptionPolicy.DeleteStoredPassword();
                BackupEncryptionPasswordBox.Clear();
                BackupEncryptionConfirmBox.Clear();
                RefreshBackupEncryptionStatus();
                AppDialogs.Show("حُذفت كلمة السر المحفوظة من هذا الجهاز.",
                    "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("حذف كلمة سر التشفير المحفوظة",
                        ex.InnerException ?? ex),
                    "أمان النسخ والمزامنة",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// تحقق التشفير قبل أي حفظ: كلمة سر جديدة متطابقة وكافية،
        /// وتأكيد صريح عند التفعيل/التغيير/التعطيل لأن نسيانها
        /// فقدان نهائي للنسخ المشفرة. يعيد false بعد رسالة عربية
        /// إن رُفض الحفظ كله.
        /// </summary>
        private bool ValidateEncryptionBeforeSave(out string? newPassword)
        {
            newPassword = null;
            string password = BackupEncryptionPasswordBox.Password;
            string confirm = BackupEncryptionConfirmBox.Password;
            bool encryptionWanted = BackupEncryptionCheckBox.IsChecked == true;
            bool wasEnabled = SettingsManager.CurrentSettings!.BackupEncryptionEnabled;

            if (!string.IsNullOrEmpty(password) || !string.IsNullOrEmpty(confirm))
            {
                if (password.Length < BackupFileEncryption.MinPasswordLength)
                {
                    AppDialogs.Show(
                        $"كلمة سر التشفير يجب أن تكون {BackupFileEncryption.MinPasswordLength} أحرف على الأقل — وكلما طالت كان أفضل، فهي حماية النسخة كلها.",
                        "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    BackupEncryptionPasswordBox.Focus();
                    return false;
                }
                if (password != confirm)
                {
                    AppDialogs.Show("كلمة سر التشفير وتأكيدها غير متطابقين.",
                        "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    BackupEncryptionConfirmBox.Focus();
                    return false;
                }
                newPassword = password;
            }

            if (encryptionWanted && newPassword == null &&
                !BackupEncryptionPolicy.HasStoredPassword)
            {
                AppDialogs.Show(
                    "لا يمكن تفعيل التشفير بلا كلمة سر: عيّن كلمة سر التشفير وأكّدها أولًا. " +
                    "تذكّر: نسيانها يعني فقدان النسخ المشفرة نهائيًا.",
                    "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Warning);
                BackupEncryptionPasswordBox.Focus();
                return false;
            }

            // تأكيد صريح عند قرارات لا رجعة في أثرها على النسخ القائمة
            string? confirmMessage = null;
            if (encryptionWanted && !wasEnabled)
                confirmMessage =
                    "تفعيل تشفير النسخ الاحتياطية وملف Google Drive؟\n\n" +
                    "• النسخ الجديدة ورفع Drive التالي ستكون مشفرة بكلمة سرك.\n" +
                    "• نسيان كلمة السر = فقدان تلك النسخ نهائيًا، بلا أي استرداد.\n" +
                    "• فعّلها بنفس كلمة السر على كل جهاز يزامن نفس حساب Drive.";
            else if (newPassword != null && BackupEncryptionPolicy.HasStoredPassword)
                confirmMessage =
                    "تغيير كلمة سر تشفير النسخ؟\n\n" +
                    "• النسخ الجديدة ورفع Drive التالي بكلمة السر الجديدة.\n" +
                    "• النسخ المشفرة القديمة تبقى بكلمة السر القديمة — إن نسيتها ضاعت.\n" +
                    "• حدّث كلمة السر على كل جهاز يزامن نفس حساب Drive.";
            else if (!encryptionWanted && wasEnabled)
                confirmMessage =
                    "تعطيل تشفير النسخ الاحتياطية وملف Google Drive؟\n\n" +
                    "• النسخ الجديدة صريحة، ونسخة Drive تُعاد صريحة في المزامنة التالية.\n" +
                    "• النسخ المشفرة القديمة تبقى مشفرة وتحتاج كلمة سرها عند الاستعادة.";
            if (confirmMessage != null &&
                !SafeConfirm.Ask(HostWindow, confirmMessage,
                    "أمان النسخ والمزامنة",
                    yesText: "نعم، متابعة", noText: "لا، إلغاء الحفظ"))
                return false;

            return true;
        }

        /// <summary>
        /// تحقق وجهة النسخة الشاملة المجدولة قبل أي تعديل في
        /// الذاكرة: مسار صالح قابل للإنشاء وخارج مجلدات المرفقات.
        /// فراغ الوجهة يبقى حالة تحذير الجدولة القائمة لا خطأ حفظ.
        /// </summary>
        private bool ValidateFullBackupDestinationBeforeSave(
            out string fullBackupDestination)
        {
            fullBackupDestination = FullBackupDestinationTextBox.Text.Trim();
            try
            {
                if (fullBackupDestination.Length > 0)
                {
                    fullBackupDestination =
                        System.IO.Path.GetFullPath(fullBackupDestination);
                    new BackupService(null)
                        .ValidateFullBackupDestination(fullBackupDestination);
                    System.IO.Directory.CreateDirectory(fullBackupDestination);
                }
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    "إعدادات النسخ غير صالحة فلم يُحفظ شيء.\n\n" +
                    ArabicError.Format("التحقق من إعدادات النسخ",
                        ex.InnerException ?? ex),
                    "إعدادات النسخ الاحتياطي",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (FullBackupIntervalComboBox.SelectedIndex < 0
                || FullBackupIntervalComboBox.SelectedIndex > 2)
            {
                AppDialogs.Show(
                    "اختر فترة النسخة الشاملة المجدولة (يوميًا/أسبوعيًا/شهريًا) فلم يُحفظ شيء.",
                    "إعدادات النسخ الاحتياطي",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return true;
        }

        private void SaveBackupSettingsButton_Click(object sender, RoutedEventArgs e) =>
            SaveBackupSettings();

        private bool SaveBackupSettings()
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    HostWindow))
                return false;
            if (SettingsManager.CurrentSettings == null) return false;
            if (!ValidateFullBackupDestinationBeforeSave(
                    out string validatedFullBackupDestination))
                return false;
            if (!ValidateEncryptionBeforeSave(out string? newEncryptionPassword))
                return false;

            // لقطة قبل التعديل: فشل الحفظ يرجع بها في الذاكرة
            // والواجهة، فلا تثبت صامتًا في أول حفظ لاحق ناجح
            var snapshot = (
                FullDestination: SettingsManager.CurrentSettings.FullBackupDestinationPath,
                ScheduleEnabled: SettingsManager.CurrentSettings.FullBackupScheduleEnabled,
                IntervalDays: SettingsManager.CurrentSettings.FullBackupIntervalDays,
                EncryptionEnabled: SettingsManager.CurrentSettings.BackupEncryptionEnabled);

            SettingsManager.CurrentSettings.FullBackupDestinationPath =
                validatedFullBackupDestination;
            SettingsManager.CurrentSettings.FullBackupScheduleEnabled =
                FullBackupScheduleCheckBox.IsChecked ?? true;
            SettingsManager.CurrentSettings.FullBackupIntervalDays =
                FullBackupIntervalComboBox.SelectedIndex switch
                {
                    0 => 1,
                    2 => 30,
                    _ => 7
                };
            SettingsManager.CurrentSettings.BackupEncryptionEnabled =
                BackupEncryptionCheckBox.IsChecked == true;

            try
            {
                if (newEncryptionPassword != null)
                    BackupEncryptionPolicy.SavePassword(newEncryptionPassword);
            }
            catch (Exception ex)
            {
                // رجوع باللقطة في الذاكرة كما في فشل كتابة
                // الإعدادات، فلا تثبت القيم المعدلة صامتًا في
                // أول حفظ لاحق ناجح؛ الواجهة تبقى كما أرادها
                // المستخدم ليصحح ويعيد الحفظ
                SettingsManager.CurrentSettings.FullBackupDestinationPath =
                    snapshot.FullDestination;
                SettingsManager.CurrentSettings.FullBackupScheduleEnabled =
                    snapshot.ScheduleEnabled;
                SettingsManager.CurrentSettings.FullBackupIntervalDays =
                    snapshot.IntervalDays;
                SettingsManager.CurrentSettings.BackupEncryptionEnabled =
                    snapshot.EncryptionEnabled;
                AppDialogs.Show(
                    "تعذر حفظ كلمة سر التشفير، ولم تُحفظ الإعدادات.\n\n" +
                    ArabicError.Format("حفظ كلمة سر التشفير",
                        ex.InnerException ?? ex),
                    "أمان النسخ والمزامنة", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            if (!SettingsManager.TrySaveSettings(out string? saveError))
            {
                SettingsManager.CurrentSettings.FullBackupDestinationPath =
                    snapshot.FullDestination;
                SettingsManager.CurrentSettings.FullBackupScheduleEnabled =
                    snapshot.ScheduleEnabled;
                SettingsManager.CurrentSettings.FullBackupIntervalDays =
                    snapshot.IntervalDays;
                SettingsManager.CurrentSettings.BackupEncryptionEnabled =
                    snapshot.EncryptionEnabled;
                FullBackupDestinationTextBox.Text =
                    snapshot.FullDestination ?? string.Empty;
                FullBackupScheduleCheckBox.IsChecked = snapshot.ScheduleEnabled;
                FullBackupIntervalComboBox.SelectedIndex =
                    snapshot.IntervalDays switch
                    {
                        <= 1 => 0,
                        >= 30 => 2,
                        _ => 1
                    };
                BackupEncryptionCheckBox.IsChecked = snapshot.EncryptionEnabled;
                AppDialogs.Show(
                    "لم تُحفظ إعدادات النسخ: " + saveError,
                    "خطأ في حفظ الإعدادات", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            BackupEncryptionPasswordBox.Clear();
            BackupEncryptionConfirmBox.Clear();
            RefreshBackupEncryptionStatus();
            RefreshFullBackupStatus();
            // بعد مسح حقلي كلمة السر (يُعلَّم اتساخًا) لا قبله
            ResetTrackedDirty();
            AppDialogs.Show(
                "تم حفظ إعدادات النسخ والتشفير بنجاح.",
                "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

    }
}
