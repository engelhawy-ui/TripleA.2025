// بوابات ما قبل بدء التشغيل من أول OnStartup.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
// App.xaml.cs
using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Composition;
using SimpleAccountingAppNew.Services.Contracts;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    public partial class App
    {
        /// <summary>
        /// بوابات ما قبل بدء التشغيل (تسجيل منفذ الإشعار، عمليات
        /// المثبّت/الفحص/التحديث الجزئي، قفل النسخة الواحدة،
        /// الإعدادات وعزل التجريبي) منقولة حرفيًا من أول OnStartup؛
        /// false تعني أن OnStartup يعود فورًا كما كان return فيها.
        /// </summary>
        private bool RunPreStartupGates()
        {
            // جذر التركيب الواحد (مديولات/DI): المضيف يمرّر
            // تنفيذات WPF (إشعار/حوارات) فلا تعرف الخدمات
            // الواجهة، والنواة تُسجَّل عقودًا بأعمارها في
            // Services/Composition. نفس النسختين تُنشران في
            // المنفذين الساكنين القائمين قبل أي مجدول خلفي،
            // فلا يتغير سلوك مستدعٍ قائم. الخريطة:
            // docs/MODULES-DI-MAP.md.
            var rootServices = AppCompositionRoot.Initialize(services =>
            {
                services.AddSingleton<IUserNotifier>(
                    new Views.Ui.WpfUserNotifier());
                services.AddSingleton<IDialogService>(
                    new Views.Ui.WpfDialogService());
            });
            AppDialogs.Current =
                rootServices.GetRequiredService<IDialogService>();
            Services.Contracts.UserNotifier.Register(
                rootServices.GetRequiredService<IUserNotifier>());
            // عملية إطلاق مثبّت تحديث متحقق منه: قبل قفل النسخة
            // الواحدة والإعدادات والقاعدة كلها — النسخة الحالية ما
            // زالت تُغلق وتمسك القفل، وهذه العملية لا تفتح أي بيانات،
            // فقط تنتظر ثم تعيد التحقق من بصمة المثبّت لحظة تشغيله
            // وتمسك ملفه حتى ينتهي (UpdateService).
            string[] startupArgs = Environment.GetCommandLineArgs();
            try
            {
                _ = AppProfile.Current; // فشل مغلق عند بروفايل غير معروف
                if (TrialModeService.IsResetRequested(startupArgs))
                {
                    TrialModeService.WaitForPidIfRequested(startupArgs);
                    TrialModeService.ResetTrialRoot();
                }
                TrialModeService.EnsureTrialRoot();
                if (AppProfile.IsTrial) Directory.CreateDirectory(AppProfile.TempRoot);
            }
            catch (Exception ex)
            {
                AppDialogs.Show(ex.Message, "TRIPLE.A", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return false;
            }
            // فحص دخان معزول (بوابة جودة): قبل قفل النسخة الواحدة
            // والإعدادات والقاعدة الحقيقية والمزامنة — قاعدة جديدة
            // في مجلد معطى فقط، وكود خروج واضح لسكربت الفحص.
            if (SmokeTest.IsSmokeTest(startupArgs))
            {
                int smokeExit = SmokeTest.Run(startupArgs);
                Shutdown(smokeExit);
                return false;
            }
            // عملية تطبيق تحديث جزئي (v02.18.00): كعملية المثبّت
            // أدناه، قبل قفل النسخة الواحدة والقاعدة — تنتظر إغلاق
            // النسخة الحالية، تستبدل الملفات المعدّلة المتحقق منها
            // مع نسخة أمان ورجوع عند الفشل، ثم تعيد تشغيل البرنامج.
            if (AppProfile.IsTrial && startupArgs.Length > 1
                && (startupArgs[1] == DeltaUpdate.ApplyArgument
                    || startupArgs[1] == UpdateService.VerifiedInstallerArgument))
            {
                AppDialogs.Show("التحديث معطل صراحة في النسخة التجريبية.", "TRIPLE.A", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return false;
            }
            if (startupArgs.Length > 1
                && startupArgs[1] == DeltaUpdate.ApplyArgument)
            {
                InitializeLogging();
                _ = Task.Run(() =>
                {
                    DeltaUpdate.RunDeltaApplier(startupArgs);
                    Dispatcher.Invoke(() => Shutdown());
                });
                return false;
            }
            if (startupArgs.Length > 1
                && startupArgs[1] == UpdateService.VerifiedInstallerArgument)
            {
                InitializeLogging();
                _ = Task.Run(() =>
                {
                    UpdateService.RunVerifiedInstallerLauncher(startupArgs);
                    Dispatcher.Invoke(() => Shutdown());
                });
                return false;
            }

            // إعادة تشغيل مقصودة (RestartApplication): النسخة السابقة ما
            // زالت تُغلق وتمسك قفل النسخة الواحدة وربما تنهي نسخة الإغلاق
            // الاحتياطية — ننتظر خروجها فعلياً قبل فحص القفل حتى لا نصطدم
            // بها ولا نتسابق معها على القاعدة وحالة المزامنة.
            WaitForPreviousInstanceIfRestarting();

            // منع تشغيل نسختين معاً: نسخة ثانية خفية بقيت تعمل في الخلفية (2026-11-30)
            // كانت تمسك ملف القاعدة وتكتب فوق حالة المزامنة فتفسد تطبيق التنزيلات السحابية
            try
            {
                _singleInstanceMutex = new Mutex(true, AppProfile.MutexName, out bool createdNewInstance);
                if (!createdNewInstance)
                {
                    AppDialogs.Show("البرنامج يعمل بالفعل. أغلق النسخة المفتوحة أولاً قبل تشغيل نسخة جديدة.",
                        "TRIPLE.A", MessageBoxButton.OK, MessageBoxImage.Information);
                    Shutdown();
                    return false;
                }
                _isPrimaryInstance = true;
            }
            catch (AbandonedMutexException)
            {
                // نسخة سابقة أُغلقت قسراً وتركت القفل — نعتبر أنفسنا النسخة الأولى ونكمل
                _isPrimaryInstance = true;
            }
            catch
            {
                // أي فشل في القفل لا يجب أن يمنع تشغيل البرنامج
            }

            // Initialize logging and exception handlers first
            InitializeLogging();
            this.SetupExceptionHandlers();
            ShowStartupStatus("قراءة الإعدادات…");

            // بوابة الإعدادات: تلف الملف يوقف بدء التشغيل صراحة
            // برسالة تسمي مساره، ولا تُستخدم قيم افتراضية تفتح
            // قاعدة افتراضية فارغة تبدو كأن البيانات ضاعت.
            AppSettings startupSettings;
            _settingsExistedAtStartup = File.Exists(UnifiedSettingsStore.CanonicalPath)
                || File.Exists(UnifiedSettingsStore.LegacyPath);
            try
            {
                startupSettings = AppSettings.LoadSettings();
            }
            catch (Exception ex)
            {
                LogException(ex, "InitializeSettings");
                CloseStartupStatus();
                // رسالة عربية مصممة: التلف يسمي ملفه وطريق
                // إصلاحه، وغيره لا يعرض نص استثناء خامًا
                AppDialogs.Show(
                    UnifiedSettingsStore.BuildLoadErrorMessage(ex),
                    "إعدادات البرنامج", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return false;
            }
            // المسار الحي الفعلي (مخصص مفعَّل أو الافتراضي)، لا
            // المخزن وحده: مخزن مخصص غير مفعَّل لا يوقف التشغيل
            // ولا يُعرض كأنه مكان القاعدة.
            string startupLiveDatabasePath =
                DatabaseLocationService.EffectivePath(startupSettings);
            // غياب القاعدة يوقف البرنامج فقط إن اكتمل إعداد أول
            // تشغيل من قبل (قاعدة مكتب قائمة اختفت). إن لم يكتمل
            // (إلغاء الشاشة/فشل تنزيل السحابة/انقطاع قبل الإنشاء)
            // نكمل لشاشة أول تشغيل بالمكان المختار معبّأً بدل
            // إقفال بلا مخرج — ملف الإعدادات نفسه يُنشأ عند أول
            // قراءة، فلا يصلح وحده دليل تثبيت مكتمل.
            if (DatabaseLocationService.ShouldBlockForMissingDatabase(
                    _settingsExistedAtStartup,
                    File.Exists(startupLiveDatabasePath),
                    startupSettings.FirstRunSetupCompleted,
                    GoogleDriveSyncService.HasPendingDownload))
            {
                CloseStartupStatus();
                AppDialogs.Show(
                    "قاعدة بيانات المكتب غير موجودة في مسارها المتوقع:\n" + startupLiveDatabasePath
                    + "\n\nتوقف البرنامج ولم ينشئ قاعدة فارغة. أعد الملف أو استعد نسخة احتياطية ثم شغّل البرنامج.",
                    "قاعدة البيانات غير موجودة", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return false;
            }
            // عزل التجريبي قبل إنشاء أي مجلد من الإعدادات:
            // إعدادات منسوخة تشير لقاعدة المكتب الحقيقية أو
            // مجلداتها (ولو عبر رابط) تُرفض هنا، لا تُنشأ
            // مجلدات داخل بيانات المكتب ثم يرفضها حارس
            // GetDatabasePath بعد الكتابة
            if (AppProfile.IsTrial
                && (DataMigration.IsRealOfficeDatabasePath(
                        startupLiveDatabasePath)
                    || DataMigration.IsRealOfficeDatabasePath(
                        startupSettings.ContractsPath)
                    || DataMigration.IsRealOfficeDatabasePath(
                        startupSettings.BackupPath)))
            {
                CloseStartupStatus();
                AppDialogs.Show(
                    "النسخة التجريبية معزولة ولا تستخدم قاعدة بيانات المكتب الحقيقية أو مجلداتها:\n"
                    + startupLiveDatabasePath
                    + "\nتوقف البرنامج ولم ينشئ أي مجلد ولم يفتحها. اختر للتجربة مكانًا جديدًا خارج مجلد بيانات المكتب، أو شغّل النسخة الحقيقية.",
                    "عزل النسخة التجريبية", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return false;
            }
            try
            {
                string? startupDatabaseDirectory =
                    Path.GetDirectoryName(startupLiveDatabasePath);
                if (!string.IsNullOrEmpty(startupDatabaseDirectory))
                    Directory.CreateDirectory(startupDatabaseDirectory);
                Directory.CreateDirectory(startupSettings.ContractsPath);
                Directory.CreateDirectory(startupSettings.BackupPath);
            }
            catch (Exception ex)
            {
                LogException(ex, "InitializeSettingsDirectories");
                System.Diagnostics.Debug.WriteLine($"Error initializing settings directories: {ex.Message}");
            }

            return true;
        }
    }
}
