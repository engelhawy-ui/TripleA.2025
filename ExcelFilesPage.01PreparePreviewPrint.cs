// تجهيز القالب المعبأ ولقطة التكلفة والمعاينة والطباعة.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using SimpleAccountingAppNew.Views;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Models;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    /// <summary>
    /// منطق قوالب ملفات العميل الموحّد (Excel/Word): بناء الاستبدالات مرة واحدة،
    /// تعبئة القالب، والتحقق أن لا عنصر نائب بقي — قبل المعاينة والطباعة والحفظ.
    /// كل مسارات الإخراج (معاينة/طباعة مباشرة/طباعة وحفظ من المعاينة) تمر من هنا،
    /// فلا يوجد مسار يتجاوز التعبئة أو فحص العناصر النائبة.
    /// </summary>
    public partial class ExcelFilesPageContent
    {

        /// <summary>
        /// المسار الموحّد الوحيد لإعداد مخرج قالب (Excel أو Word) للمعاينة أو
        /// الطباعة المباشرة: التحقق من القالب وصيغته، جلب العميل، بناء
        /// الاستبدالات، نسخ القالب لملف مؤقت باسمه واسم العميل، التعبئة وفحص
        /// العناصر النائبة. عند أي فشل تُعرض الرسالة ويُحذف المؤقت غير المفتوح
        /// ويُمنع الإخراج تمامًا — لا معاينة ولا طباعة لنسخة قالب غير معدّلة.
        /// </summary>
        private bool TryPrepareFilledTemplate(
            string settingName,
            TemplateKind kind,
            string failureConsequence,
            out string tempFilePath,
            out string displayName,
            out List<string> knownPlaceholders,
            out List<string> protectedSavePaths,
            out LicenseCostCalculationSnapshot? costSnapshot)
        {
            tempFilePath = string.Empty;
            displayName = string.Empty;
            knownPlaceholders = new List<string>();
            protectedSavePaths = new List<string>();
            costSnapshot = null;

            string kindArabic = kind == TemplateKind.Excel ? "الإكسل" : "الوورد";
            string appName = kind == TemplateKind.Excel ? "Excel" : "Word";
            string extension = kind == TemplateKind.Excel ? ".xlsx" : ".docx";

            string? filePath = GetTemplatePathFromSettings(settingName);
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                AppDialogs.Show($"لم يتم تحديد أو العثور على ملف {kindArabic}.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            if (!EnsureSupportedTemplate(filePath, extension, kindArabic, appName)) return false;

            using var dbContext = AppDbContextFactory.Default.CreateDbContext();

            var selectedClient = dbContext.Clients
                .Include(c => c.Engineer)
                .Include(c => c.SoilConsultantEngineer)
                .Include(c => c.LicenseCity)
                .Include(c => c.LicenseActivity)
                .FirstOrDefault(c => c.ID == _selectedClientId);

            if (selectedClient == null)
            {
                AppDialogs.Show("لم يتم العثور على العميل المحدد في قاعدة البيانات.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            var modelConfiguration = !string.IsNullOrEmpty(selectedClient.Model)
                ? dbContext.ClientModelConfigurations.FirstOrDefault(m => m.ModelName == selectedClient.Model)
                : null;

            var licenseCostItems = dbContext.LicenseCostItems.ToList();

            // خريطة «عناصر القوالب» من قاعدة البيانات (تُزرع
            // الافتراضية عند أول قراءة إن كان الجدول فارغًا)
            List<TemplatePlaceholderMapping> placeholderMappings;
            Dictionary<string, string> replacements;
            LicenseCostCalculationSnapshot? preparedSnapshot = null;
            try
            {
                placeholderMappings = TemplatePlaceholderCatalog.LoadMappings(dbContext);
                replacements = ClientTemplateFiles.BuildReplacements(
                    selectedClient, modelConfiguration, licenseCostItems,
                    placeholderMappings,
                    SettingsManager.CurrentSettings, DateTime.Today,
                    warning => AppDialogs.Show(warning, "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning),
                    snap => preparedSnapshot = snap);
            }
            catch (InvalidOperationException ex)
            {
                // مطابقة تكلفة غامضة أو خريطة عناصر فاسدة: توقف
                // صريح قبل أي معاينة/طباعة
                AppDialogs.Show(
                    $"توقفت تعبئة قالب {kindArabic}، لذلك {failureConsequence}.\n\n" +
                    ArabicError.Format("تعبئة القالب", ex.InnerException ?? ex),
                    "توقفت تعبئة القالب", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            // كل نصوص الخريطة معروفة للحارس، مفعَّلة ومعطَّلة:
            // عنصر معطَّل عاد للملف المعدَّل يوقف الطباعة/الحفظ أيضًا
            knownPlaceholders = placeholderMappings
                .Select(m => m.PlaceholderText)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            // تحذير قيم فارغة قبل أي إخراج: عنصر في القالب قيمته
            // فارغة سيترك فراغًا في المستند — المستخدم يقرر
            // المتابعة أو إكمال البيانات أولًا
            try
            {
                var scan = ClientTemplateFiles.ScanTemplateFile(
                    filePath, placeholderMappings);
                if (scan.UnsupportedPlaceholders.Count > 0)
                {
                    // منع صريح قبل أي تحذير آخر: عنصر في صيغة/
                    // تعليق/شكل/مخطط لا يُعبَّأ أبدًا
                    ClientTemplateFiles.ThrowIfUnsupportedPlaceholders(
                        File.ReadAllBytes(filePath),
                        isExcel: kind == TemplateKind.Excel);
                }
                var emptyValued = ClientTemplateFiles.FindEmptyValuedPlaceholders(
                    scan.KnownPlaceholders, replacements);
                if (emptyValued.Count > 0)
                {
                    string listed = string.Join("\n",
                        emptyValued.Take(10).Select(p => $"• {p}"));
                    if (emptyValued.Count > 10)
                        listed += $"\n• … و{emptyValued.Count - 10} عناصر أخرى";
                    if (!SafeConfirm.Ask(
                            "قيم العناصر الآتية في هذا القالب فارغة، وستخرج فراغات في المستند:\n" +
                            listed +
                            "\n\nأكمل بيانات العميل/المكتب أولًا إن أردتها ممتلئة. متابعة الإخراج كما هي؟",
                            "قيم فارغة في القالب", yesText: "نعم، أكمل الإخراج"))
                        return false;
                }
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    $"تعذّر مسح قالب {kindArabic} قبل تعبئته، لذلك {failureConsequence}.\n\n" +
                    ArabicError.Format("مسح القالب", ex.InnerException ?? ex),
                    "توقفت تعبئة القالب", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            displayName = ClientTemplateFiles.BuildDisplayName(filePath, selectedClient.OwnerName);
            tempFilePath = Path.Combine(
                AppProfile.TempRoot,
                ClientTemplateFiles.BuildOutputFileName(filePath, selectedClient.OwnerName, extension));
            // حفظ المعاينة لا يكتب فوق أي قالب أصلي مضبوط في
            // الإعدادات ولا فوق الملف المؤقت نفسه
            protectedSavePaths = AllConfiguredTemplatePaths()
                .Append(tempFilePath)
                .ToList();

            try
            {
                File.Copy(filePath, tempFilePath, true);
                if (kind == TemplateKind.Excel)
                    ClientTemplateFiles.FillExcelTemplate(tempFilePath, replacements);
                else
                    ClientTemplateFiles.FillWordTemplate(tempFilePath, replacements);
            }
            catch (Exception ex)
            {
                // فشل التعبئة أو بقاء عنصر نائب يمنع الإخراج تمامًا
                string note = DeleteUnopenedTempFileNote(tempFilePath);
                AppDialogs.Show(
                    $"تعذّرت تعبئة قالب {kindArabic} ببيانات العميل، لذلك {failureConsequence}.\n\n" +
                    ArabicError.Format("تعبئة القالب", ex.InnerException ?? ex) + note,
                    "خطأ في تعبئة القالب", MessageBoxButton.OK, MessageBoxImage.Error);
                tempFilePath = string.Empty;
                return false;
            }

            // اللقطة لا تُحفظ عند تجهيز المعاينة: إلغاء المعاينة
            // بلا طباعة/حفظ ليس إخراجًا. تُسلَّم للمستدعي ليحفظها
            // عند الإخراج الفعلي فقط (طباعة مباشرة أو طباعة/حفظ
            // من المعاينة) وبلا تكرار إن تطابقت مع آخر لقطة.
            costSnapshot = preparedSnapshot != null
                && preparedSnapshot.TotalCost > 0
                    ? preparedSnapshot : null;
            return true;
        }

        /// <summary>
        /// تثبيت لقطة حساب التكلفة بعد إخراج فعلي ناجح فقط، بلا
        /// تكرار إن تطابقت مع آخر لقطة. فشلها لا يلغي إخراجًا تم
        /// فعلًا، لكنه يُعلن ولا يمر صامتًا.
        /// </summary>
        private static void SaveSnapshotAfterActualOutput(
            LicenseCostCalculationSnapshot? snapshot)
        {
            if (snapshot == null) return;
            try
            {
                using var dbContext = AppDbContextFactory.Default.CreateDbContext();
                LicenseSnapshotService.SaveIfChanged(dbContext, snapshot);
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    "تم الإخراج، لكن تعذّر حفظ لقطة حساب تكلفة الترخيص.\n\n" +
                    ArabicError.Format("حفظ لقطة التكلفة", ex.InnerException ?? ex),
                    "لقطة التكلفة", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>معاينة قالب بعد نفس التعبئة والتحقق الموحّدين.</summary>
        private void OpenTemplatePreview(object sender, TemplateKind kind)
        {
            // sender قد يكون الزر أو عنصر القائمة السياقية (MenuItem) — كلاهما يحمل Tag
            if (sender is not FrameworkElement clicked || clicked.Tag is not string settingName) return;

            if (!TryPrepareFilledTemplate(
                    settingName, kind,
                    "لم تُفتح المعاينة ولم يُطبع أي ملف",
                    out string tempFilePath, out string displayName, out var knownPlaceholders,
                    out var protectedSavePaths, out var costSnapshot))
                return;

            try
            {
                var previewWindow = new PreviewWindow(
                    tempFilePath, displayName, knownPlaceholders,
                    SelectedPrinterName, protectedSavePaths,
                    onActualOutput: () =>
                        SaveSnapshotAfterActualOutput(costSnapshot));
                previewWindow.ShowDialog();
            }
            catch (Exception ex)
            {
                // المعاينة تولّت الملف المؤقت (وقد يكون المستخدم عدّله) — لا نحذفه هنا
                AppDialogs.Show(
                    ArabicError.Format("فتح المعاينة", ex.InnerException ?? ex) +
                    $"\n\nلم يُحذف الملف المؤقت؛ مكانه:\n{tempFilePath}",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// طباعة مباشرة بعد نفس التعبئة والتحقق الموحّدين، بعدد نسخ مقروء
        /// ومتحقق منه قبل إنشاء أي ملف مؤقت ويصل كما هو لخدمة الطباعة.
        /// </summary>
        private async void PrintTemplateDirect(object sender, TemplateKind kind)
        {
            if (_printingTemplate) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Print, HostWindow))
                return;
            if (sender is not FrameworkElement clicked || clicked.Tag is not string settingName) return;

            if (!ClientTemplateFiles.TryParseCopies(CopiesTextBox.Text, out int copies))
            {
                AppDialogs.Show(
                    $"الرجاء إدخال عدد نسخ صحيح (بين 1 و{ClientTemplateFiles.MaxCopies}).",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!TryPrepareFilledTemplate(
                    settingName, kind,
                    "لم تتم الطباعة",
                    out string tempFilePath, out _, out _, out _,
                    out var costSnapshot))
                return;

            string appName = kind == TemplateKind.Excel ? "Excel" : "Word";
            string? printerName = SelectedPrinterName;
            string printerLabel = printerName == null
                ? "الطابعة الافتراضية" : $"الطابعة «{printerName}»";
            _printingTemplate = true;
            clicked.IsEnabled = false;
            try
            {
                // طباعة نظام: الطابعة المختارة في الشاشة عبر التطبيق
                // المقترن بالملف (Office نفسه يصيّر القالب فلا يُمس
                // تنسيقه)، دون نافذة إعدادات طباعة، وعدد النسخ كما أُدخل.
                // الإرسال على خيط خلفي حتى لا تتجمّد الواجهة أثناء
                // انتظار Office، والحارس يمنع النقر المزدوج
                await Task.Run(() => ShellPrintService.PrintFile(
                    tempFilePath, copies, printerName: printerName));
                SaveSnapshotAfterActualOutput(costSnapshot);
                TemplatePrinterService.RememberPrinterName(printerName);
                AppDialogs.Show(
                    $"تم إرسال {copies} نسخة/نسخ إلى {printerLabel} عبر التطبيق المقترن بملفات {appName} في النظام، " +
                    "دون فتح نافذة إعدادات الطباعة.\n\n" +
                    "لم يُحذف الملف المؤقت لأن التطبيق المقترن قد يحتاجه لإتمام الطباعة؛ مكانه:\n" +
                    $"{tempFilePath}\n\n" +
                    "يمكنك حذفه بعد التأكد من انتهاء الطباعة.",
                    "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("الطباعة المباشرة", ex.InnerException ?? ex) +
                    $"\n\nلم يُحذف الملف المؤقت؛ مكانه:\n{tempFilePath}\n\n" +
                    "يمكنك حذفه بعد التأكد من انتهاء أي طباعة جارية.",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _printingTemplate = false;
                clicked.IsEnabled = true;
            }
        }

        private void ExcelButton_Click(object sender, RoutedEventArgs e) =>
            OpenTemplatePreview(sender, TemplateKind.Excel);

        private void WordButton_Click(object sender, RoutedEventArgs e) =>
            OpenTemplatePreview(sender, TemplateKind.Word);

        private void ExcelButton_PrintDirect(object sender, RoutedEventArgs e) =>
            PrintTemplateDirect(sender, TemplateKind.Excel);

        private void WordButton_PrintDirect(object sender, RoutedEventArgs e) =>
            PrintTemplateDirect(sender, TemplateKind.Word);

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home);
        }

        private void BackToClientManagementButton_Click(object sender, RoutedEventArgs e)
        {
            // الرجوع للعملاء يحدد العميل نفسه بمعامله.
            NavigateToRoute(ShellRoutes.Clients,
                NavigationParameters.Of(
                    ShellParameterKeys.ClientId, _selectedClientId));
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
                App.ShutdownApplication();
        }
        // إعادة تفعيل داخل Shell: إعادة قراءة أسماء القوالب واسم
        // العميل كما عند الفتح، بلا مساس بأي قالب أو طباعة.
        public override void RefreshOnActivate()
        {
            LoadExcelFileNames();
            LoadClientNameHeader();
            LoadPrinters();
        }
    }
}
