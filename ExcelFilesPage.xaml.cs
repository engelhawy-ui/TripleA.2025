using SimpleAccountingAppNew.Views;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    public partial class ExcelFilesPageContent : ReportsAdminContentBase
    {
        // معامل العميل قابل للتغيير على نسخة معاد استخدامها:
        // رابط عميق لعميل آخر يحدّث الشاشة بدل عرض ملفات العميل
        // السابق بعنوان جديد.
        private int _selectedClientId;
        private string? _pendingWindowTitle;

        /// <summary>العميل الحالي الذي تُعبَّأ ملفاته.</summary>
        public int SelectedClientId => _selectedClientId;

        private enum TemplateKind { Excel, Word }

        public ExcelFilesPageContent(int clientId)
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton, BackToClientManagementButton );
            SetUnsavedChangesTitle("ملفات Excel للعميل");
            // بوابة فتح داخلية مطابقة لصلاحية المسار
            // (ViewFinancialRecords): ملفات عميل بعينه لا تظهر
            // لمن لا صلاحية سجلات مالية له ولو فُتحت مباشرة.
            GuardWindowPermissionOnLoad(
                AppPermission.ViewFinancialRecords);
            _selectedClientId = clientId;
            // عنوان النافذة المستقلة يُكتب عند التحميل مرة واحدة
            // بآخر اسم عميل معروف — لا معالج Loaded جديد مع كل تحديث.
            Loaded += (_, _) =>
            {
                if (!IsShellHosted && HostWindow != null
                    && _pendingWindowTitle != null)
                    HostWindow.Title = _pendingWindowTitle;
            };
            LoadExcelFileNames();
            LoadClientNameHeader();
            LoadPrinters();
        }

        // معامل clientId عند التهيئة وكل تحديث: عميل مختلف يعني
        // إعادة قراءة الاسم والقوالب والطابعات لهذا العميل.
        public override void ApplyShellParameters(
            NavigationParameters parameters)
        {
            int? clientId =
                parameters.GetInt(ShellParameterKeys.ClientId);
            if (clientId.HasValue && clientId.Value != _selectedClientId)
            {
                _selectedClientId = clientId.Value;
                RefreshOnActivate();
            }
        }

        // طابعات النظام لطباعة القوالب: البداية آخر اختيار محفوظ
        // ثم افتراضية النظام، وكل تغيير يُتذكَّر بين الجلسات.
        // غياب الطابعات لا يعطّل الشاشة: الطباعة عندها للافتراضية
        // إن وُجدت، ورسالة الخدمة تشرح إن لم توجد.
        private bool _loadingPrinters;

        // حارس انشغال الطباعة المباشرة: لا إرسال ثانٍ أثناء إرسال
        // جارٍ عبر Office مهما تعددت عناصر القائمة المنقورة
        private bool _printingTemplate;

        private string? SelectedPrinterName =>
            (PrinterComboBox.SelectedItem as TemplatePrinter)?.FullName;

        private void LoadPrinters()
        {
            var (printers, systemDefault) = TemplatePrinterService.ListPrinters();
            _loadingPrinters = true;
            try
            {
                PrinterComboBox.ItemsSource = printers;
                string? chosen = TemplatePrinterService.ChooseInitialPrinter(
                    printers.Select(p => p.FullName).ToList(),
                    TemplatePrinterService.RememberedPrinterName(),
                    systemDefault);
                PrinterComboBox.SelectedItem = chosen == null
                    ? null
                    : printers.FirstOrDefault(p => p.FullName == chosen);
            }
            finally
            {
                _loadingPrinters = false;
            }
            PrinterComboBox.IsEnabled = printers.Count > 0;
            NoPrinterTextBlock.Visibility = printers.Count > 0
                ? Visibility.Collapsed : Visibility.Visible;
        }

        private void PrinterComboBox_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loadingPrinters) return;
            TemplatePrinterService.RememberPrinterName(SelectedPrinterName);
        }

        private static string GetFileNameFromPath(string? filePath, string defaultText) =>
            !string.IsNullOrEmpty(filePath) && File.Exists(filePath) ? Path.GetFileName(filePath) : defaultText;

        /// <summary>
        /// ربط كل زر بإعداده: 12 قالب Excel (ExcelFile1Path..ExcelFile12Path)
        /// و3 قوالب Word (WordFile1Path..WordFile3Path) — كل ما يُضبط في
        /// الإعدادات له زر يقرأه هنا، لا إعدادات صامتة بلا استخدام.
        /// </summary>
        private void LoadExcelFileNames()
        {
            // غياب الإعدادات = كل القوالب غير مضبوطة (أزرار معطلة
            // بتلميح يشرح الضبط)، لا أزرار مفعّلة بلا معنى.

            var buttons = new (Button Button, string SettingName, string DefaultLabel)[]
            {
                (ExcelButton1, "ExcelFile1Path", "ملف إكسل 1"),
                (ExcelButton2, "ExcelFile2Path", "ملف إكسل 2"),
                (ExcelButton3, "ExcelFile3Path", "ملف إكسل 3"),
                (ExcelButton4, "ExcelFile4Path", "ملف إكسل 4"),
                (ExcelButton5, "ExcelFile5Path", "ملف إكسل 5"),
                (ExcelButton6, "ExcelFile6Path", "ملف إكسل 6"),
                (ExcelButton7, "ExcelFile7Path", "ملف إكسل 7"),
                (ExcelButton8, "ExcelFile8Path", "ملف إكسل 8"),
                (ExcelButton9, "ExcelFile9Path", "ملف إكسل 9"),
                (ExcelButton13, "ExcelFile10Path", "ملف إكسل 10"),
                (ExcelButton14, "ExcelFile11Path", "ملف إكسل 11"),
                (ExcelButton15, "ExcelFile12Path", "ملف إكسل 12"),
                (ExcelButton10, "WordFile1Path", "ملف وورد 1"),
                (ExcelButton11, "WordFile2Path", "ملف وورد 2"),
                (ExcelButton12, "WordFile3Path", "ملف وورد 3"),
            };

            foreach (var (button, settingName, defaultLabel) in buttons)
            {
                string? path = GetTemplatePathFromSettings(settingName);
                bool configured = !string.IsNullOrEmpty(path) && File.Exists(path);
                button.Content = GetFileNameFromPath(path, defaultLabel);
                // قالب غير مضبوط: زر معطّل يشرح تلميحه الضبط، بدل
                // زر مفعّل بلا معنى يفشل عند الضغط. الضبط من
                // الإعدادات (مسارات ملفات إكسل/وورد) باختيار ملف
                // .xlsx للقوالب الإكسل و.docx لقوالب الوورد.
                button.IsEnabled = configured;
                if (!configured)
                {
                    button.Content = defaultLabel + " (غير مضبوط)";
                    SimpleAccountingAppNew.Services.DisabledButtonTooltips.SetReason(
                        button,
                        $"«{defaultLabel}» غير مضبوط بعد: افتح الإعدادات واختر ملف القالب " +
                        $"في حقل «مسار {defaultLabel}» ثم احفظ، وسيُفعَّل هذا الزر باسم الملف.");
                }
                else
                {
                    button.ToolTip = path;
                }
            }
        }

        /// <summary>اسم العميل ظاهر في عنوان النافذة وترويستها حتى لا تختلط ملفات العملاء.</summary>
        private void LoadClientNameHeader()
        {
            try
            {
                using var dbContext = AppDbContextFactory.Default.CreateDbContext();
                string? ownerName = dbContext.Clients
                    .Where(c => c.ID == _selectedClientId)
                    .Select(c => c.OwnerName)
                    .FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(ownerName))
                {
                    // العنوان على نافذة الـwrapper المستقلة فقط؛
                    // المحتوى يُنشأ قبل الاستضافة فلا HostWindow بعد،
                    // وداخل Shell لا يُمس عنوان الـShell.
                    _pendingWindowTitle = $"إدارة الملفات — {ownerName}";
                    if (IsLoaded && !IsShellHosted && HostWindow != null)
                        HostWindow.Title = _pendingWindowTitle;
                    PageTitleTextBlock.Text = $"اختيار ملف للعمل — {ownerName}";
                }
            }
            catch (Exception)
            {
                // تعذّر قراءة الاسم لا يمنع العمل؛ يبقى العنوان الافتراضي،
                // ومسار الإخراج نفسه يتحقق من العميل قبل أي تعبئة
            }
        }

        private static string? GetTemplatePathFromSettings(string settingName)
        {
            if (SettingsManager.CurrentSettings == null) return null;
            var property = typeof(AppSettings).GetProperty(settingName);
            return property?.GetValue(SettingsManager.CurrentSettings) as string;
        }

        /// <summary>
        /// التعبئة تدعم .xlsx/.docx فقط؛ قالب بصيغة قديمة (.xls/.doc) محفوظ في الإعدادات
        /// يُرفض هنا صراحة بدل نسخه بامتداد جديد وفشل تعبئته بصمت.
        /// </summary>
        private static bool EnsureSupportedTemplate(
            string filePath, string requiredExtension, string kindArabic, string appNameArabic)
        {
            if (string.Equals(Path.GetExtension(filePath), requiredExtension, StringComparison.OrdinalIgnoreCase))
                return true;

            AppDialogs.Show(
                $"صيغة قالب {kindArabic} غير مدعومة: «{Path.GetFileName(filePath)}»\n\n" +
                $"البرنامج يعبّئ قوالب {requiredExtension} فقط ببيانات العميل؛ الصيغ القديمة مثل .xls/.doc لا تُعبَّأ.\n" +
                $"افتح الملف في {appNameArabic} واحفظه بصيغة {requiredExtension} ثم اختر النسخة الجديدة من الإعدادات.\n\n" +
                "لم تُفتح المعاينة ولم تتم الطباعة.",
                "صيغة غير مدعومة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        /// <summary>
        /// يحذف ملفًا مؤقتًا لم يُفتح للمستخدم بعد (فشل التعبئة قبل المعاينة/الطباعة).
        /// يعيد ملحوظة تُلحق برسالة الخطأ إذا تعذّر الحذف، حتى لا يضيع مكان الملف بصمت.
        /// </summary>
        private static string DeleteUnopenedTempFileNote(string tempFilePath)
        {
            try
            {
                if (File.Exists(tempFilePath)) File.Delete(tempFilePath);
                return string.Empty;
            }
            catch (Exception)
            {
                return $"\n\nتعذّر حذف الملف المؤقت؛ مكانه:\n{tempFilePath}";
            }
        }

        /// <summary>كل مسارات القوالب المضبوطة في الإعدادات (Excel وWord) لحمايتها من الكتابة فوقها.</summary>
        private static List<string> AllConfiguredTemplatePaths()
        {
            var paths = new List<string>();
            for (int i = 1; i <= 12; i++)
            {
                string? path = GetTemplatePathFromSettings($"ExcelFile{i}Path");
                if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
            }
            for (int i = 1; i <= 3; i++)
            {
                string? path = GetTemplatePathFromSettings($"WordFile{i}Path");
                if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
            }
            return paths;
        }
    }
}
