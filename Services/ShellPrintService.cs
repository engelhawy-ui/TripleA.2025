using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// طباعة عبر نظام التشغيل: يُرسل الملف إلى الطابعة الافتراضية بواسطة
    /// التطبيق المقترن بامتداده في النظام (فعل "print")، دون أي أتمتة COM
    /// ودون نافذة إعدادات طباعة — اختيار الطابعة وإعداداتها من النظام نفسه.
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
        /// يطبع الملف بعدد النسخ المطلوب على الطابعة الافتراضية، نسخة لكل
        /// إرسال. يرمي استثناءً برسالة عربية واضحة عند غياب الملف أو التطبيق
        /// المقترن أو تعذّر الإرسال أو تجاوز مهلة الانتظار.
        /// </summary>
        public static void PrintFile(string filePath, int copies,
            ExportAuditContext? auditContext = null)
        {
            var audit = auditContext ?? new ExportAuditContext(
                ExportAuditAction.Print, "ملف",
                string.IsNullOrWhiteSpace(filePath) ? string.Empty : Path.GetFileName(filePath));
            try
            {
                // فحص صلاحية طباعة مركزي: كل طباعة عبر النظام تمر هنا
                // (معاينة القوالب/الإيصالات/الملفات). مستخدم مسجل بلا
                // صلاحية Print يُرفض ويُسجَّل الرفض في التدقيق أدناه.
                if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Print))
                    throw new PermissionDeniedException(AppPermission.Print,
                        PermissionService.DeniedMessage(
                            PermissionService.CurrentRole, AppPermission.Print));
                PrintFileCore(filePath, copies);
            }
            catch (Exception ex)
            {
                ExportAuditRecorder.TryRecord(audit, ExportAuditOutcome.Failure,
                    FormatOf(filePath), "الطابعة الافتراضية",
                    copies: copies, error: ex.Message, sink: AuditSinkOverride);
                throw;
            }
            ExportAuditRecorder.TryRecord(audit, ExportAuditOutcome.Success,
                FormatOf(filePath), "الطابعة الافتراضية",
                copies: copies, sink: AuditSinkOverride);
        }

        private static string FormatOf(string? filePath)
            => string.IsNullOrWhiteSpace(filePath)
                ? string.Empty
                : Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant();

        private static void PrintFileCore(string filePath, int copies)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("لم يُحدَّد ملف للطباعة.", nameof(filePath));
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"ملف الطباعة غير موجود: {filePath}", filePath);
            if (copies < 1)
                throw new ArgumentOutOfRangeException(nameof(copies), copies, "عدد النسخ يجب أن يكون 1 أو أكثر.");

            for (int copy = 1; copy <= copies; copy++)
            {
                var startInfo = new ProcessStartInfo(filePath)
                {
                    Verb = "print",
                    CreateNoWindow = true,
                    UseShellExecute = true
                };

                if (!startInfo.Verbs.Contains("print", StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"لا يوجد تطبيق مقترن بملفات {Path.GetExtension(filePath)} يدعم الطباعة في النظام، " +
                        "أو لا توجد طابعة افتراضية مضبوطة. ثبّت التطبيق المناسب واضبط طابعة افتراضية ثم حاول مجددًا.");

                Process? process;
                try
                {
                    process = Process.Start(startInfo);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    throw new InvalidOperationException(
                        "تعذّر إرسال الملف إلى الطابعة الافتراضية عبر التطبيق المقترن به في النظام " +
                        $"(النسخة {copy} من {copies}): {ex.Message}\n" +
                        "تأكد من وجود تطبيق مقترن بهذا النوع من الملفات ومن ضبط طابعة افتراضية تعمل.",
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
                            "ولم تُرسل النسخ المتبقية إن وجدت. تحقق من التطبيق والطابعة الافتراضية؛ " +
                            "قد تخرج النسخة المرسلة رغم ذلك.");
                }
            }
        }
    }
}
