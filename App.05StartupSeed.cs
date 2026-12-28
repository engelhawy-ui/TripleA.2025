// ما بعد الترحيل: الحسابات والبذر والتنبيهات والإشعارات.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
// App.xaml.cs
using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Microsoft.Data.Sqlite;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    public partial class App
    {
        /// <summary>
        /// ما بعد الترحيل: WAL وتنظيف المكررات وحساب المدير الأول
        /// وتدقيق الحسابات الافتراضية والبذر وتنبيه الإبطال
        /// والمرفقات وسير العمل والإشعارات، منقولة حرفيًا من
        /// كتلة تهيئة القاعدة في OnStartup؛ false توقف البدء.
        /// </summary>
        private async System.Threading.Tasks.Task<bool>
            SeedAndAuditOnStartupAsync(
                AppDbContext dbContext, bool isNewInstall)
        {
            // Enable WAL Mode for better concurrency
            await SetStartupStatusAsync("تهيئة الحسابات والبيانات…");
            AppDbContext.EnableWalMode();

            // تنظيف العقود المكررة من تحويل النظام القديم (مطابقة
            // تمامًا وغير مرتبطة بأي شيء فقط، نسخة واحدة من كل
            // مجموعة، داخل Transaction مع تسجيل). فشله لا يمنع
            // التشغيل ويُعاد في التشغيل التالي.
            try
            {
                ContractDeduplicationService.Cleanup(dbContext);
            }
            catch (Exception dedupEx)
            {
                LogException(dedupEx, "ContractDeduplication");
            }

            // حساب المدير الأول من أول تشغيل (إن وجد ملفه المؤقت):
            // يُنشأ بالاسم المكتوب فعلاً وفقط على قاعدة بلا مستخدمين.
            string tempSettingsPath = AppProfile.LocalPath("firstrun_temp.json");

            if (File.Exists(tempSettingsPath))
            {
                try
                {
                    var settingsJson = File.ReadAllText(tempSettingsPath);
                    // Deserialize<dynamic> يعيد JsonElement ومقارنته
                    // بـ null ترمي RuntimeBinderException فلا يُنشأ
                    // المدير أبدًا وتتكرر شاشة أول تشغيل (مثبت على
                    // Windows نظيف في Actions Run #4) — تحليل صريح.
                    using var firstrunDoc = System.Text.Json.JsonDocument.Parse(settingsJson);
                    var firstrunSettings = firstrunDoc.RootElement;

                    if (firstrunSettings.GetProperty("Mode").GetString() == "NewDatabase")
                    {
                        string username = firstrunSettings.GetProperty("Username").GetString() ?? string.Empty;
                        string passwordHash = firstrunSettings.GetProperty("Password").GetString() ?? string.Empty;
                        var applied = FirstRunAdminService.ApplyFirstRunAdmin(
                            dbContext, username, passwordHash);
                        if (applied != FirstRunAdminResult.Created)
                        {
                            LogException(new Exception(
                                $"First-run admin not applied: {applied}"), "ApplyFirstRunSettings");
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogException(ex, "ApplyFirstRunSettings");
                }
                finally
                {
                    // حذف ملف الإعدادات المؤقت دائماً (يحمل هاش كلمة المرور)
                    if (File.Exists(tempSettingsPath))
                    {
                        try
                        {
                            File.Delete(tempSettingsPath);
                        }
                        catch (Exception ex)
                        {
                            LogException(ex, "DeleteFirstRunTempFile");
                        }
                    }
                }
            }

            // تدقيق الحسابات الافتراضية قبل فحص أول تشغيل: قاعدة
            // طازجة حساباتها كلها مزروعة من ترحيلات قديمة تُحذف
            // حساباتها هنا فتظهر شاشة أول تشغيل بدل الدخول بكلمة
            // معروفة. التنبيه نفسه يظهر لاحقًا بعد الإعداد.
            var accountAudit = DatabaseSeeder.SeedDefaultUsers(dbContext);

            // زرع خريطة «عناصر القوالب» الافتراضية (52 عنصرًا)
            // عند أول تشغيل بعد ترحيل v02.17.00؛ فشله لا يمنع
            // التشغيل لأن قراءة الخريطة نفسها تعيد الزرع عند
            // أول تعبئة قالب أو فتح للصفحة.
            // أول تشغيل على قاعدة جديدة: نماذج العملاء
            // وتكاليف التراخيص جاهزة تلقائيًا؛ القائمة لا تُمس.
            try
            {
                DefaultDataSeeder.EnsureFirstRunDefaults(
                    dbContext, isNewInstall);
            }
            catch (Exception ex)
            {
                LogException(ex, "SeedFirstRunDefaults");
            }

            try
            {
                // البرتابل المعزول أول تشغيل حقيقي: قاعدة فارغة
                // وشاشة أول حساب، بلا حساب أو عينة مزروعة.
                if (!AppProfile.IsPortableTrial)
                    TrialModeService.SeedTrialAccountAndSample(dbContext);
                TemplatePlaceholderCatalog.EnsureSeeded(dbContext);
            }
            catch (Exception ex)
            {
                LogException(ex, "SeedTemplatePlaceholders");
            }

            // قاعدة بلا أي مستخدمين (جديدة أو مسترجعة فارغة): شاشة أول
            // تشغيل بدل قفل صاحب البرنامج خارجاً بلا أي حساب دخول.
            if (!dbContext.Users.Any())
            {
                // تحرير مقابض الملف تحسباً لاختيار استرجاع قاعدة سحابية
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                HideStartupStatus();
                var setupWindow = new FirstRunSetupWindow();
                if (setupWindow.ShowDialog() != true)
                {
                    CloseStartupStatus();
                    ShutdownApplication();
                    return false;
                }
                ShowStartupStatus("تهيئة الحسابات والبيانات…");

                if (File.Exists(tempSettingsPath))
                {
                    try
                    {
                        var settingsJson = File.ReadAllText(tempSettingsPath);
                        using var firstrunDoc = System.Text.Json.JsonDocument.Parse(settingsJson);
                        var firstrunSettings = firstrunDoc.RootElement;
                        if (firstrunSettings.GetProperty("Mode").GetString() == "NewDatabase")
                        {
                            FirstRunAdminService.ApplyFirstRunAdmin(
                                dbContext,
                                firstrunSettings.GetProperty("Username").GetString(),
                                firstrunSettings.GetProperty("Password").GetString());
                        }
                    }
                    catch (Exception ex)
                    {
                        LogException(ex, "ApplyFirstRunSettings");
                    }
                    finally
                    {
                        try { File.Delete(tempSettingsPath); } catch { }
                    }
                }

                if (!dbContext.Users.Any())
                {
                    CloseStartupStatus();
                    AppDialogs.Show(
                        "لا يوجد أي حساب مستخدم للدخول. أعد تشغيل البرنامج وأكمل إعداد أول تشغيل.",
                        "إعداد أول تشغيل", MessageBoxButton.OK, MessageBoxImage.Warning);
                    ShutdownApplication();
                    return false;
                }
            }

            // تنبيه إبطال الحسابات الافتراضية (التدقيق نفسه جرى
            // قبل فحص أول تشغيل أعلاه).
            // التنبيه المنبثق مرة واحدة فقط عند أول اكتشاف؛
            // بعدها يظهر فقط داخل صفحة إدارة المستخدمين حتى
            // تُغيَّر كلمات المرور أو تُحذف الحسابات، فلا يتكرر
            // كل تشغيل أو دخول. زوال الحسابات الافتراضية
            // يُصفّر العلم حتى يظهر تنبيه اكتشاف جديد لاحقًا.
            // استثناءان لا يحجبهما العلم ولا فشل قراءته:
            // ترقية مدير إلى مسؤول حدث جديد في هذا
            // التشغيل وحده (التدقيق التالي يراها صفرًا،
            // فحجبها بعلم تنبيه قديم يمحوها نهائيًا)،
            // وتعذر قراءة الإعدادات نفسها — التنبيه
            // يظهر والفشل يُسجَّل، لا العكس.
            AppSettings? noticeSettings = null;
            bool noticeAlreadyShown = false;
            try
            {
                noticeSettings = UnifiedSettingsStore.Load();
                noticeAlreadyShown =
                    noticeSettings.DefaultAccountNoticeShown;
                if (accountAudit.DefaultAccountsFound == 0
                    && accountAudit.LegacySeededForcedChange == 0
                    && accountAudit.ManagersPromotedToAdmin == 0
                    && noticeAlreadyShown)
                {
                    noticeSettings.DefaultAccountNoticeShown = false;
                    UnifiedSettingsStore.Save(noticeSettings);
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "DefaultAccountNoticeOnce");
            }
            if (accountAudit.NeedsAdminNotice
                && (!noticeAlreadyShown
                    || accountAudit.ManagersPromotedToAdmin > 0))
            {
                AppDialogs.Show(
                    DefaultAccountGuard.BuildAdminNotice(accountAudit),
                    "تنبيه أمان الحسابات", MessageBoxButton.OK, MessageBoxImage.Warning);
                if (noticeSettings != null)
                {
                    try
                    {
                        noticeSettings.DefaultAccountNoticeShown = true;
                        UnifiedSettingsStore.Save(noticeSettings);
                    }
                    catch (Exception ex)
                    {
                        // ظهر التنبيه فعلًا؛ فشل حفظ علمه
                        // قد يعيده تشغيلًا آخر ولا يمنع هذا
                        LogException(ex, "DefaultAccountNoticeOnce");
                    }
                }
            }

            // تشفير كلمات مرور بوابة العملاء القديمة الصريحة مرة واحدة
            try
            {
                ClientSecretProtector.MigrateLegacyValues(dbContext);
            }
            catch (Exception ex)
            {
                // فشل التشفير لا يمنع التشغيل؛ القيم تبقى كما هي
                // ويُعاد المحاولة في التشغيل التالي.
                LogException(ex, "MigrateClientSecrets");
            }

            await SetStartupStatusAsync("فحص مرفقات الموظفين…");
            // استيراد مرفقات الموظفين القديمة (PhotoPath وملفات
            // EmployeeFiles على القرص) داخل القاعدة أول تشغيل
            // إن وُجدت ملفاتها، مع بقاء المسارات احتياطًا.
            // idempotent وفشله لا يمنع التشغيل ويُعاد التالي.
            try
            {
                if (!AppProfile.IsTrial)
                {
                var legacyAttachments =
                    EmployeeAttachmentService.MigrateLegacyAttachments(dbContext);
                if (legacyAttachments.TotalImported > 0 ||
                    legacyAttachments.Failed > 0)
                    LogException(new Exception(
                        $"Employee attachments legacy import: " +
                        $"photos={legacyAttachments.PhotosImported}, " +
                        $"files={legacyAttachments.FilesImported}, " +
                        $"missing={legacyAttachments.MissingFiles}, " +
                        $"failed={legacyAttachments.Failed}"),
                        "MigrateEmployeeAttachments");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "MigrateEmployeeAttachments");
            }

            await SetStartupStatusAsync("حساب تقدم سير العمل…");
            // Recalculate all workflows progress with weighted calculation (only once)
            var progressService = new WorkflowProgressService(dbContext);
            try
            {
                await progressService.RecalculateAllWorkflowsProgressAsyncOnceAsync();
            }
            catch (Exception ex)
            {
                LogException(ex, "RecalculateProgress");
                System.Diagnostics.Debug.WriteLine($"Error recalculating progress: {ex.Message}");
            }

            await SetStartupStatusAsync("تشغيل الإشعارات…");
            // Start notification scheduler
            try
            {
                LogException(new Exception("Starting notification scheduler"), "StartNotificationScheduler");
                _notificationScheduler = new NotificationSchedulerService();
                _notificationScheduler.Start();
                System.Diagnostics.Debug.WriteLine("Notification scheduler started successfully");
                LogException(new Exception("Notification scheduler started successfully"), "StartNotificationScheduler");
            }
            catch (Exception ex)
            {
                LogException(ex, "StartNotificationScheduler");
                System.Diagnostics.Debug.WriteLine($"Error starting notification scheduler: {ex.Message}");
            }

            // Check for unread notifications on startup
            try
            {
                // نفس عدّ الشارة: ما تعرضه الصفحة فقط
                var unreadCount = new Services.NotificationService(dbContext)
                    .GetUnreadCount();
                if (unreadCount > 0)
                {
                    // Store count for later use in login page
                    App.UnreadNotificationCount = unreadCount;
                    System.Diagnostics.Debug.WriteLine($"Found {unreadCount} unread notifications on startup");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "CheckUnreadNotifications");
                System.Diagnostics.Debug.WriteLine($"Error checking unread notifications: {ex.Message}");
            }
            return true;
        }
    }
}
