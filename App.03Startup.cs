// OnStartup: واجهة المستخدم والإعدادات وفحوص القاعدة وأول تشغيل ثم النسخ والدخول.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
// App.xaml.cs
using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    public partial class App
    {
        protected override async void OnStartup(StartupEventArgs e)
        {
            if (!RunPreStartupGates())
                return;

            base.OnStartup(e);

            // الثيم من أول لحظة: كان يُحمَّل في ShellWindow
            // فقط، فشاشتا الحالة والدخول فاتحتان دائمًا مهما
            // كان اختيار المستخدم. فشله لا يمنع الإقلاع.
            try { ThemeService.LoadAndApply(); }
            catch (Exception ex)
            {
                LogException(ex, "ThemeLoadAndApply");
            }

            // شبكة أمان لـ OnExplicitShutdown: مراقبة إغلاق جميع النوافذ
            // يستخدم class handler لمراقبة كل النوافذ، ليس فقط MainWindow
            // تلميحات الأزرار المعطلة مركزيًا (بند 15): كل زر في
            // البرنامج يظهر تلميحه وهو معطّل، وسبب عام عند غياب
            // تلميح خاص — دون لمس شاشات المسارات الأخرى.
            EventManager.RegisterClassHandler(
                typeof(System.Windows.Controls.Button),
                FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) =>
                {
                    // معالج مركزي لكل زر: أي فشل فيه لا يجب أن
                    // يصل إلى DispatcherUnhandledException فيكسر
                    // فتح الشاشة كلها من أجل تلميح.
                    try
                    {
                        if (sender is System.Windows.Controls.Button button)
                        {
                            DisabledButtonTooltips.Attach(button);
                            ArabicInput.AttachAccessibility(button);
                        }
                    }
                    catch (Exception ex)
                    {
                        LogException(ex, "DisabledButtonTooltipsAttach");
                    }
                }));

            // إدخال عربي معمّم + إمكانية وصول: كل خانة نص
            // تُصنَّف (مبلغ/هاتف/بريد/بحث) وتُطبَّع أرقامها
            // العربية، وكل عنصر تفاعلي يأخذ اسمًا لقارئ
            // الشاشة من عنوانه/تلميحه إن لم يكن له اسم.
            EventManager.RegisterClassHandler(
                typeof(System.Windows.Controls.TextBox),
                FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) =>
                {
                    try
                    {
                        if (sender is System.Windows.Controls.TextBox box)
                            ArabicInput.Attach(box);
                    }
                    catch (Exception ex)
                    {
                        LogException(ex, "ArabicInputAttach");
                    }
                }));
            foreach (var controlType in new[]
            {
                typeof(System.Windows.Controls.ComboBox),
                typeof(System.Windows.Controls.DatePicker),
                typeof(System.Windows.Controls.CheckBox),
                typeof(System.Windows.Controls.RadioButton),
                typeof(System.Windows.Controls.MenuItem),
                typeof(System.Windows.Controls.TabItem),
                typeof(System.Windows.Controls.Slider)
            })
            {
                EventManager.RegisterClassHandler(
                    controlType, FrameworkElement.LoadedEvent,
                    new RoutedEventHandler((sender, _) =>
                    {
                        try
                        {
                            if (sender is FrameworkElement element)
                                ArabicInput.AttachAccessibility(element);
                        }
                        catch (Exception ex)
                        {
                            LogException(ex, "AccessibilityAttach");
                        }
                    }));
            }
            // محتوى جديد دمج قاموس أنماط محليًا بعد تبديل
            // الثيم: فرشاته وُلدت فاتحة، فإعادة تطبيق مجمّعة.
            EventManager.RegisterClassHandler(
                typeof(FrameworkElement), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) =>
                {
                    if (sender is FrameworkElement element
                        && element.Resources.MergedDictionaries.Count > 0)
                        ThemeService.ScheduleReapplyForNewContent();
                }));

            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) =>
                {
                    if (sender is Window w)
                    {
                        // توريث حالة النافذة الرئيسية (تكبير/حجم/موضع) عبر
                        // التنقل: المسارات المركزية تطبّق قبل Show عبر
                        // WindowStateService.Navigate، وهذه شبكة أمان لأي
                        // صفحة رئيسية فُتحت دون المساعد. الحوارات المملوكة
                        // وثابتة الحجم لا يمسّها شيء (انظر الخدمة).
                        // شبكة أمان تحسينية (توريث حالة/اختصارات/
                        // سقف حجم): فشلها يُسجَّل ولا يكسر فتح
                        // النافذة عبر DispatcherUnhandledException.
                        try { WindowStateService.OnWindowLoaded(w); }
                        catch (Exception ex)
                        {
                            LogException(ex, "WindowStateOnLoaded");
                        }

                        w.Closed += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
                        {
                            // لا تغلق البرنامج أثناء الانتقال بين النوافذ
                            // بلا شرط اكتمال البدء: إغلاق آخر نافذة
                            // أثناء البدء (شاشة حالة/أول تشغيل) يجب
                            // أن ينهي العملية لا أن يتركها حية بلا
                            // واجهة. أثناء البدء الطبيعي توجد دائمًا
                            // نافذة أخرى (حالة مخفية/حوار) فلا يبلغ
                            // العدد صفرًا إلا بقصد الإغلاق فعلًا.
                            // نافذة دخول مخفية تبقى في Windows بعد فتح الرئيسية،
                            // فإغلاق الرئيسية كان يترك العملية حية بلا واجهة
                            // (مثبت على Windows نظيف Actions Run #11: لا OnExit
                            // بعد 90 ثانية) — العبرة بآخر نافذة ظاهرة لا بالعدد.
                            if (!_shuttingDown && !_transitioningWindows
                                && !Current.Windows.Cast<Window>().Any(win => win.IsVisible))
                            {
                                ShutdownApplication();
                            }
                        }), System.Windows.Threading.DispatcherPriority.Background);
                    }
                }));

            // Initialize settings
            await SetStartupStatusAsync("تهيئة الإعدادات والنوافذ…");
            try
            {
                SettingsManager.LoadSettings();
            }
            catch (Exception ex)
            {
                LogException(ex, "LoadSettingsManager");
                CloseStartupStatus();
                AppDialogs.Show(
                    UnifiedSettingsStore.BuildLoadErrorMessage(ex),
                    "إعدادات البرنامج",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            // آخر حالة نافذة رئيسية محفوظة، لتطبَّق على أول صفحة بعد الدخول
            WindowStateService.RestorePersisted();

            // --import-backup معطَّل صراحة: كان استيرادًا جزئيًا
            // يخلط البيانات فوق الحية ويتجاهل جداول بصمت. لا فك
            // تشفير ولا استيراد ولا تعليم مصالحة مزامنة — رسالة
            // عربية توجه للاستعادة الرسمية ثم إغلاق.
            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && args[1] == "--import-backup")
            {
                CloseStartupStatus();
                AppDialogs.Show(
                    DatabaseImporter.DisabledMessage,
                    "استيراد نسخة احتياطية", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown();
                return;
            }

            // مسار قاعدة مخصص مفقود: رسالة صريحة وتوقف، لا قاعدة
            // فارغة صامتة (بند 20). الاستثناءان: تنزيل سحابي
            // مرحّل بانتظار التطبيق — قد يعيد الملف نفسه، فيُطبَّق
            // أولًا ثم يُعاد الفحص بعده — وإعداد أول تشغيل لم يكتمل
            // بعد (اختار المستخدم مكانًا ثم فشل التنزيل/أُلغي)،
            // فتعود شاشة الإعداد بالمكان المختار بدل الإقفال.
            string? missingCustomDb = AppProfile.IsTrial
                ? DataMigration.GetMissingCustomDatabasePath() : null;
            if (DatabaseLocationService.ShouldBlockForMissingCustomDatabase(
                    missingCustomDb,
                    SettingsManager.CurrentSettings.FirstRunSetupCompleted,
                    GoogleDriveSyncService.HasPendingDownload))
            {
                CloseStartupStatus();
                AppDialogs.Show(
                    DataMigration.BuildMissingCustomDatabaseMessage(missingCustomDb),
                    "قاعدة البيانات غير موجودة",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            await SetStartupStatusAsync("فحص المزامنة المرحّلة…");
            // تطبيق أي تنزيل سحابي مُرحَّل (pending-download) قبل فتح قاعدة البيانات
            // أو إنشاء أي DbContext — الاستبدال أثناء التشغيل غير آمن مع اتصالات مفتوحة
            try
            {
                if (AppProfile.IsTrial && GoogleDriveSyncService.ApplyPendingDownloadAtStartup())
                {
                    LogException(new Exception("Applied staged cloud download (pending-download) to the local database."), "CloudSyncPendingDownload");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "CloudSyncPendingDownload");
            }

            // كشف استعادة لم تُعلن (نسخ ملف يدوياً/إصدار أقدم): تُعلَّم
            // للمصالحة وتتوقف المزامنة التلقائية حتى يقرر المستخدم من
            // الإعدادات، بدل اصطدامها بحارس الرفع برسالة محيّرة.
            try
            {
                if (AppProfile.IsTrial && GoogleDriveSyncService.DetectAndMarkRestoredDatabase())
                {
                    LogException(new Exception(
                        "Restore reconciliation pending at startup; auto sync paused until user decides."),
                        "RestoreReconciliation");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "RestoreReconciliation");
            }

            // إعادة فحص المسار المخصص بعد تطبيق التنزيل المرحّل:
            // إن بقي مفقودًا وإعداد أول تشغيل مكتمل من قبل فلا فتح
            // لسياق ينشئ قاعدة فارغة مكانه؛ وإن لم يكتمل الإعداد
            // بعد فشاشة أول تشغيل التالية هي المخرج الصريح.
            missingCustomDb = AppProfile.IsTrial
                ? DataMigration.GetMissingCustomDatabasePath() : null;
            if (DatabaseLocationService.ShouldBlockForMissingCustomDatabase(
                    missingCustomDb,
                    SettingsManager.CurrentSettings.FirstRunSetupCompleted,
                    hasPendingDownload: false))
            {
                CloseStartupStatus();
                AppDialogs.Show(
                    DataMigration.BuildMissingCustomDatabaseMessage(missingCustomDb),
                    "قاعدة البيانات غير موجودة",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            await SetStartupStatusAsync("فحص قاعدة البيانات…");
            // كشف التثبيت الجديد: ملف القاعدة الحية غير موجود قبل Migrate.
            // ترحيل مسار قديم فاشل أو إعدادات تالفة يرمي هنا برسالة
            // عربية: توقف صريح، لا متابعة لقاعدة فارغة.
            bool isNewInstall;
            try
            {
                isNewInstall = AppProfile.IsTrial
                    && !File.Exists(GoogleDriveSyncService.GetLiveDatabasePath());
            }
            catch (Exception ex)
            {
                LogException(ex, "ResolveDatabasePath");
                CloseStartupStatus();
                AppDialogs.Show(ex.Message, "قاعدة البيانات",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            // قاعدة حية قائمة تعني إعدادًا مكتملًا فعلًا: تعليم
            // العلم لتثبيت سابق على وجوده، فيعمل حارس القاعدة
            // المفقودة بكامل صرامته من التشغيل التالي.
            if (!isNewInstall)
                DatabaseLocationService.MarkSetupCompleted();

            // شاشة أول تشغيل للتثبيت الجديد في كل النسخ حتى
            // البرتابل: تسأل أين توضع قاعدة البيانات فيختار
            // المستخدم مكانها، وكل صفحات البرنامج تقرأ منه.
            if (isNewInstall)
            {
                HideStartupStatus();
                var firstRunWindow = new FirstRunSetupWindow();
                bool? result = firstRunWindow.ShowDialog();

                if (result != true)
                {
                    // المستخدم ألغى - إنهاء البرنامج
                    CloseStartupStatus();
                    ShutdownApplication();
                    return;
                }
                ShowStartupStatus("تهيئة قاعدة البيانات…");

                // إذا اختار "الاتصال بالسحابة"، قاعدة البيانات موجودة الآن
                // إذا اختار "قاعدة جديدة"، سنقوم بإنشائها في الخطوات التالية
            }

            if (!await InitializeDatabaseOnStartupAsync(isNewInstall))
                return;

            await SetStartupStatusAsync("تهيئة النسخ الاحتياطي…");
            // النسخ الاحتياطي اليومي التلقائي: مرة عند بدء التشغيل إذا لم تُنشأ نسخة اليوم،
            // ثم مؤقّت كل 24 ساعة طالما البرنامج يعمل
            try
            {
                if (AppProfile.IsTrial)
                {
                LogException(new Exception("Starting daily backup timer"), "DailyBackupTimer");
                _ = RunDailyBackupAsync();
                _dailyBackupTimer = new System.Threading.Timer(
                    async _ => await RunDailyBackupAsync(),
                    null,
                    TimeSpan.FromHours(24),
                    TimeSpan.FromHours(24));
                LogException(new Exception("Daily backup timer started"), "DailyBackupTimer");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "DailyBackupTimer");
            }

            // النسخة الشاملة المجدولة بالمرفقات + تنظيف نسخ مرفقات
            // الموظفين المؤقتة + تنبيه القدم (سطر واحد، التفاصيل في الخدمة)
            if (AppProfile.IsTrial) BackupSchedulerService.StartShared();

            // Open login window (this prevents the app from exiting immediately)
            CloseStartupStatus();
            try
            {
                LoginPage loginWindow = new LoginPage();
                loginWindow.Show();
                StartIdleSessionLockWatch();

                // علم اكتمال بدء التشغيل بعد ظهور شاشة الدخول فقط
                _startupComplete = true;
            }
            catch (Exception ex)
            {
                LogException(ex, "OpenLoginPage");
                AppDialogs.Show($"خطأ في فتح نافذة تسجيل الدخول: {ex.Message}\n\nتم تسجيل الخطأ في سجل الأحداث.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }

            // فحص التحديثات بعد اكتمال بدء التشغيل فقط: لا إشعار
            // تحديث يسبق بوابات الإعدادات/القاعدة أو يصارع إغلاقًا
            // بسبب فشل تهيئة. غير حاجب ولا يعطّل العمل دون اتصال.
            try
            {
                if (!AppProfile.IsTrial) _ = CheckForUpdatesAsync();
            }
            catch
            {
                // Silently ignore update check errors - app should work offline
            }

            // مزامنة سحابية تلقائية في الخلفية بعد اكتمال بدء التشغيل (لا تعطّل الواجهة أبداً)
            if (AppProfile.IsTrial) _ = RunStartupCloudSyncAsync();
        }
    }
}
