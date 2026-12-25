using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// معاينة حقيقية مطابقة للمطبوع لقوالب Word/Excel عبر Office
    /// المثبت نفسه: يُفتح الملف المعبّأ في نسخة Word/Excel خفية
    /// مستقلة (أتمتة COM متأخرة الربط، بلا مكتبات مدفوعة وبلا
    /// حزم Interop) ويُصدَّر XPS — نفس تصيير Office وتصفيحه
    /// وخطوطه عند الطباعة — ثم تعرضه نافذة المعاينة بـ
    /// DocumentViewer المدمج في WPF.
    ///
    /// أمان وحدود صريحة:
    /// - العمل على نسخة مؤقتة من الملف لا الأصل، وبوضع القراءة
    ///   فقط، ودون حفظ أي تعديل في المستند أو القالب.
    /// - الماكرو معطّل قسرًا (AutomationSecurity) والتنبيهات
    ///   صامتة والروابط الخارجية لا تُحدَّث، فلا حوار يعلّق
    ///   التصدير ولا كود قالب يعمل.
    /// - مهلة قصوى على خيط STA مستقل؛ عند تجاوزها تُترك المحاولة
    ///   ويرجع المستدعي للمعاينة القديمة برسالة تشرح، ولا تُقتل
    ///   عملية Office لأنها قد تكون نسخة المستخدم نفسه.
    /// - غياب Office أو فشل COM لا يمنع الطباعة/الحفظ: خطأ عربي
    ///   واضح والمستدعي يعرض البديل القديم.
    /// - المعاينة من آخر نسخة محفوظة على القرص؛ تعديلات غير
    ///   محفوظة داخل Word/Excel لا تظهر حتى تُحفظ ويُحدَّث العرض.
    /// </summary>
    public static class OfficePreviewService
    {
        /// <summary>WdExportFormat.wdExportFormatXPS.</summary>
        internal const int WordExportFormatXps = 18;

        /// <summary>XlFixedFormatType.xlTypeXPS.</summary>
        internal const int ExcelFixedFormatXps = 1;

        /// <summary>MsoAutomationSecurity.msoAutomationSecurityForceDisable.</summary>
        internal const int AutomationSecurityForceDisable = 3;

        internal static readonly TimeSpan DefaultTimeout =
            TimeSpan.FromSeconds(90);

        /// <summary>ProgID تطبيق Office المناسب لامتداد الملف، أو null.</summary>
        internal static string? ProgIdFor(string? filePath)
        {
            string extension = Path.GetExtension(filePath ?? string.Empty);
            if (extension.Equals(".docx", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".doc", StringComparison.OrdinalIgnoreCase))
                return "Word.Application";
            if (extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".xls", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".xlsm", StringComparison.OrdinalIgnoreCase))
                return "Excel.Application";
            return null;
        }

        /// <summary>
        /// محاولة تصدير XPS للمعاينة. true ومسار XPS جاهز للعرض،
        /// أو false ورسالة عربية بسبب التعذر. لا يرمي استثناءً.
        /// </summary>
        public static bool TryExportToXps(
            string filePath, out string? xpsPath, out string? error,
            TimeSpan? timeout = null)
        {
            xpsPath = null;
            error = null;

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                error = "ملف المعاينة غير موجود.";
                return false;
            }
            string? progId = ProgIdFor(filePath);
            if (progId == null)
            {
                error = "المعاينة عبر Office متاحة لملفات Word وExcel فقط.";
                return false;
            }

            string workDirectory = Path.Combine(
                AppProfile.TempRoot, "TRIPLE.A", "Preview");
            string stamp = Guid.NewGuid().ToString("N");
            string copyPath = Path.Combine(workDirectory,
                stamp + Path.GetExtension(filePath));
            string targetXps = Path.Combine(workDirectory, stamp + ".xps");

            string? threadError = null;
            var thread = new Thread(() =>
            {
                try
                {
                    Directory.CreateDirectory(workDirectory);
                    // نسخة عمل: لا قفل على الأصل ولا مساس به إن كان
                    // مفتوحًا للتعديل في Office
                    File.Copy(filePath, copyPath, overwrite: true);
                    threadError = ExportCore(progId, copyPath, targetXps);
                }
                catch (Exception ex)
                {
                    threadError = ex.Message;
                }
                finally
                {
                    TryDelete(copyPath);
                }
            })
            {
                IsBackground = true,
                Name = "TRIPLE.A Office preview export"
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            if (!thread.Join(timeout ?? DefaultTimeout))
            {
                error =
                    "تجاوز تجهيز المعاينة عبر Office المهلة المسموحة، " +
                    "فأُوقفت المحاولة دون قتل أي عملية Office. " +
                    "يمكنك الطباعة أو فتح الملف في تطبيقه مباشرة.";
                return false;
            }

            if (threadError != null)
            {
                error = threadError;
                TryDelete(targetXps);
                return false;
            }
            if (!File.Exists(targetXps) || new FileInfo(targetXps).Length == 0)
            {
                error = "لم ينتج Office ملف معاينة صالحًا.";
                TryDelete(targetXps);
                return false;
            }

            xpsPath = targetXps;
            return true;
        }

        /// <summary>تصدير فعلي على خيط STA؛ null عند النجاح أو رسالة الخطأ.</summary>
        private static string? ExportCore(
            string progId, string copyPath, string xpsPath)
        {
            Type? appType = Type.GetTypeFromProgID(progId);
            if (appType == null)
                return progId.StartsWith("Word", StringComparison.Ordinal)
                    ? "Microsoft Word غير مثبت على هذا الجهاز، فلا معاينة مطابقة للمطبوع عبره."
                    : "Microsoft Excel غير مثبت على هذا الجهاز، فلا معاينة مطابقة للمطبوع عبره.";

            object? app = null;
            object? document = null;
            try
            {
                app = Activator.CreateInstance(appType)
                    ?? throw new InvalidOperationException(
                        "تعذّر بدء تطبيق Office للمعاينة.");

                TrySet(app, "Visible", false);
                // إسكات التنبيهات: Word wdAlertsNone=0 وExcel يقبل
                // 0 كـfalse. لا نجرّب false أولًا لأن VARIANT_TRUE
                // في COM قيمته -1 وهي wdAlertsAll عند Word.
                if (!TrySet(app, "DisplayAlerts", 0))
                    TrySet(app, "DisplayAlerts", false);
                TrySet(app, "AutomationSecurity",
                    AutomationSecurityForceDisable);
                TrySet(app, "AskToUpdateLinks", false);
                TrySet(app, "EnableEvents", false);

                bool isWord = progId.StartsWith(
                    "Word", StringComparison.Ordinal);
                if (isWord)
                {
                    object documents = Get(app, "Documents");
                    try
                    {
                        // FileName, ConfirmConversions, ReadOnly,
                        // AddToRecentFiles
                        document = Call(documents, "Open",
                            copyPath, false, true, false);
                    }
                    finally
                    {
                        Release(documents);
                    }
                    // OutputFileName, ExportFormat, OpenAfterExport
                    Call(document!, "ExportAsFixedFormat",
                        xpsPath, WordExportFormatXps, false);
                    // wdDoNotSaveChanges=0
                    TryCall(document!, "Close", 0);
                }
                else
                {
                    object workbooks = Get(app, "Workbooks");
                    try
                    {
                        // Filename, UpdateLinks=0 (لا تحديث روابط),
                        // ReadOnly
                        document = Call(workbooks, "Open",
                            copyPath, 0, true);
                    }
                    finally
                    {
                        Release(workbooks);
                    }
                    // Type, Filename, Quality=xlQualityStandard(0),
                    // IncludeDocProperties, IgnorePrintAreas, From,
                    // To, OpenAfterPublish — المناطق المطبوعة كما
                    // ضبطها القالب نفسه حتى تطابق المعاينة المطبوع
                    Call(document!, "ExportAsFixedFormat",
                        ExcelFixedFormatXps, xpsPath, 0,
                        false, false, Type.Missing, Type.Missing, false);
                    TryCall(document!, "Close", false);
                }
                return null;
            }
            catch (Exception ex)
            {
                return "تعذّرت المعاينة عبر Office: " + Unwrap(ex).Message;
            }
            finally
            {
                if (document != null)
                    Release(document);
                if (app != null)
                {
                    // إغلاق نسختنا الخفية فقط؛ نسخة المستخدم المفتوحة
                    // بملفاته لا تُمس لأن الأتمتة بدأت نسخة مستقلة
                    TryCall(app, "Quit");
                    Release(app);
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        private static object Get(object target, string name) =>
            target.GetType().InvokeMember(name,
                BindingFlags.GetProperty, null, target, null)
            ?? throw new InvalidOperationException(
                $"تعذّرت قراءة {name} من Office.");

        private static object? Call(
            object target, string name, params object?[] args) =>
            target.GetType().InvokeMember(name,
                BindingFlags.InvokeMethod, null, target, args);

        private static bool TrySet(object target, string name, object value)
        {
            try
            {
                target.GetType().InvokeMember(name,
                    BindingFlags.SetProperty, null, target,
                    new[] { value });
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void TryCall(
            object target, string name, params object?[] args)
        {
            try { Call(target, name, args); }
            catch { /* إغلاق/خروج: الفشل لا يبطل معاينة جاهزة */ }
        }

        private static void Release(object comObject)
        {
            try
            {
                if (Marshal.IsComObject(comObject))
                    Marshal.FinalReleaseComObject(comObject);
            }
            catch
            {
                // تحرير COM فاشل لا يبطل النتيجة
            }
        }

        private static Exception Unwrap(Exception ex) =>
            ex is TargetInvocationException { InnerException: { } inner }
                ? inner : ex;

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // مؤقت يتيم في مجلد النظام لا يضر
            }
        }
    }
}
