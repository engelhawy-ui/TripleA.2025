using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// طباعة عبر نظام التشغيل: يُرسل الملف بواسطة التطبيق المقترن
    /// بامتداده في النظام — Office نفسه يصيّر قوالب Word/Excel
    /// فلا يُمس تنسيقها — إلى الطابعة الافتراضية بفعل "print"،
    /// أو إلى طابعة مختارة بالاسم بفعل "printto" القياسي في
    /// Windows (يمرّر اسم الطابعة للتطبيق المقترن، وWord/Excel
    /// يسجلانه بمعالج FilePrintTo). بلا أتمتة COM للطباعة وبلا
    /// نافذة إعدادات طباعة. إن لم يدعم الاقتران "printto" تُرفض
    /// الطباعة برسالة صريحة ولا تُحوَّل صامتًا للافتراضية، حتى
    /// لا تخرج الورقة من طابعة غير المختارة.
    ///
    /// كل إرسال للطابعة يُسجَّل في سجل تدقيق التصدير والطباعة
    /// والإيصالات (نجاحًا وفشلًا، بعدد النسخ وسياق المستند إن مرّره
    /// المستدعي؛ بلا سياق يُسجَّل اسم الملف وحده). فشل التسجيل لا
    /// يعطّل الطباعة ولا يخفي خطأها الأصلي.
    /// </summary>
    public static class ShellPrintService
    {
        // مهلة انتظار التطبيق المقترن لكل نسخة؛ بعدها لا نعلّق الواجهة أكثر،
        // ولا نقتل العملية لأنها قد تكون نسخة التطبيق التي يستخدمها المستخدم.
        private static readonly TimeSpan PrintTimeout = TimeSpan.FromMinutes(2);

        /// <summary>تجاوز مصرف السجل للاختبارات فقط؛ null = سجل الإنتاج.</summary>
        internal static IExportAuditSink? AuditSinkOverride { get; set; }

        /// <summary>
        /// يطبع الملف بعدد النسخ المطلوب، نسخة لكل إرسال: على
        /// <paramref name="printerName"/> إن حُدّدت، وإلا على
        /// الطابعة الافتراضية. يرمي استثناءً برسالة عربية واضحة
        /// عند غياب الملف أو التطبيق المقترن أو تعذّر الإرسال أو
        /// تجاوز مهلة الانتظار.
        /// </summary>
        public static void PrintFile(string filePath, int copies,
            ExportAuditContext? auditContext = null,
            string? printerName = null)
        {
            var audit = auditContext ?? new ExportAuditContext(
                ExportAuditAction.Print, "ملف",
                string.IsNullOrWhiteSpace(filePath) ? string.Empty : Path.GetFileName(filePath));
            string destination = string.IsNullOrWhiteSpace(printerName)
                ? "الطابعة الافتراضية" : printerName.Trim();
            try
            {
                // فحص صلاحية طباعة مركزي: كل طباعة عبر النظام تمر هنا
                // (معاينة القوالب/الإيصالات/الملفات). مستخدم مسجل بلا
                // صلاحية Print يُرفض ويُسجَّل الرفض في التدقيق أدناه.
                if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Print))
                    throw new PermissionDeniedException(AppPermission.Print,
                        PermissionService.DeniedMessage(
                            PermissionService.CurrentRole, AppPermission.Print));
                PrintFileCore(filePath, copies, printerName);
            }
            catch (Exception ex)
            {
                ExportAuditRecorder.TryRecord(audit, ExportAuditOutcome.Failure,
                    FormatOf(filePath), destination,
                    copies: copies, error: ex.Message, sink: AuditSinkOverride);
                throw;
            }
            ExportAuditRecorder.TryRecord(audit, ExportAuditOutcome.Success,
                FormatOf(filePath), destination,
                copies: copies, sink: AuditSinkOverride);
        }

        /// <summary>
        /// بناء بدء عملية الطباعة: بلا طابعة مختارة فعل "print"
        /// (الافتراضية)، وبطابعة مختارة فعل "printto" واسمها
        /// وسيطًا مقتبسًا كما يتوقعه معالج الاقتران في Windows.
        /// علامات اقتباس داخل الاسم تُزال حتى لا تكسر الوسيط
        /// (أسماء طابعات Windows لا تحويها أصلًا).
        /// </summary>
        internal static ProcessStartInfo BuildPrintStartInfo(
            string filePath, string? printerName)
        {
            if (string.IsNullOrWhiteSpace(printerName))
            {
                return new ProcessStartInfo(filePath)
                {
                    Verb = "print",
                    CreateNoWindow = true,
                    UseShellExecute = true
                };
            }
            string safeName = printerName.Trim().Replace("\"", string.Empty);
            return new ProcessStartInfo(filePath)
            {
                Verb = "printto",
                Arguments = $"\"{safeName}\"",
                CreateNoWindow = true,
                UseShellExecute = true
            };
        }

        private static string FormatOf(string? filePath)
            => string.IsNullOrWhiteSpace(filePath)
                ? string.Empty
                : Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant();

        private static void PrintFileCore(
            string filePath, int copies, string? printerName)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("لم يُحدَّد ملف للطباعة.", nameof(filePath));
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"ملف الطباعة غير موجود: {filePath}", filePath);
            if (copies < 1)
                throw new ArgumentOutOfRangeException(nameof(copies), copies, "عدد النسخ يجب أن يكون 1 أو أكثر.");

            bool toChosenPrinter = !string.IsNullOrWhiteSpace(printerName);
            string printerLabel = toChosenPrinter
                ? $"الطابعة «{printerName!.Trim()}»" : "الطابعة الافتراضية";

            for (int copy = 1; copy <= copies; copy++)
            {
                var startInfo = BuildPrintStartInfo(filePath, printerName);

                if (!startInfo.Verbs.Contains(startInfo.Verb, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException(toChosenPrinter
                        ? $"التطبيق المقترن بملفات {Path.GetExtension(filePath)} في النظام لا يدعم الطباعة " +
                          $"على طابعة مختارة، فلم تُطبع على غيرها. اختر الطابعة الافتراضية للنظام " +
                          $"({printerLabel} ليست هي)، أو افتح الملف في تطبيقه واطبع منه."
                        : $"لا يوجد تطبيق مقترن بملفات {Path.GetExtension(filePath)} يدعم الطباعة في النظام، " +
                          "أو لا توجد طابعة افتراضية مضبوطة. ثبّت التطبيق المناسب واضبط طابعة افتراضية ثم حاول مجددًا.");

                Process? process;
                try
                {
                    process = Process.Start(startInfo);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    throw new InvalidOperationException(
                        $"تعذّر إرسال الملف إلى {printerLabel} عبر التطبيق المقترن به في النظام " +
                        $"(النسخة {copy} من {copies}): {ex.Message}\n" +
                        "تأكد من وجود تطبيق مقترن بهذا النوع من الملفات ومن أن الطابعة تعمل ومتصلة.",
                        ex);
                }

                // null يعني أن النظام تولّى الطلب في عملية قائمة أصلًا
                if (process == null) continue;

                using (process)
                {
                    if (!process.WaitForExit((int)PrintTimeout.TotalMilliseconds))
                        throw new InvalidOperationException(
                            $"أُرسلت النسخة {copy} من {copies} إلى التطبيق المقترن بالملف، لكنه لم يُنهِ " +
                            $"الطباعة خلال {PrintTimeout.TotalMinutes:0} دقائق، فتوقّف الانتظار حتى لا تتعطل الواجهة " +
                            $"ولم تُرسل النسخ المتبقية إن وجدت. تحقق من التطبيق و{printerLabel}؛ " +
                            "قد تخرج النسخة المرسلة رغم ذلك.");
                }
            }
        }
    }
}
