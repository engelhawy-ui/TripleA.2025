using System;
using System.IO;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// جسر التسجيل بين نقاط الإخراج وسجل التدقيق: يبني سياق المستند
    /// من ترويسته، ويحلّ مستخدم الجلسة، ويبتلع فشل التسجيل موثقًا
    /// حتى لا يعطّل أي تصدير/طباعة/إيصال أبدًا.
    /// </summary>
    public static class ExportAuditRecorder
    {
        /// <summary>سياق تسجيل من ترويسة مستند النواة نفسه.</summary>
        public static ExportAuditContext FromDocument(ReportDocument document, ExportAuditAction action)
        {
            var h = document.Header;
            return new ExportAuditContext(
                action,
                documentType: string.IsNullOrWhiteSpace(h.ReportType) ? h.Title : h.ReportType,
                title: h.Title,
                entityName: h.EntityName,
                entityCode: h.EntityCode,
                periodText: h.PeriodText);
        }

        /// <summary>
        /// مستخدم الجلسة الحالي إن وُجد: الجلسة الفعلية أولًا، ثم اسم
        /// الترويسة (لقطة المستند)، ثم اسم التطبيق العام. لا جلسة =
        /// فارغ صراحة، لا اسم مخترع.
        /// </summary>
        public static (string? Username, string? Role) ResolveUser(string? headerUserName = null)
        {
            var user = CurrentUser.LoggedInUser;
            if (user != null && !string.IsNullOrWhiteSpace(user.Username))
                return (user.Username, user.Role.ToString());
            if (!string.IsNullOrWhiteSpace(headerUserName))
                return (headerUserName, null);
            if (!string.IsNullOrWhiteSpace(App.CurrentUsername))
                return (App.CurrentUsername, null);
            return (null, null);
        }

        /// <summary>بناء سطر سجل من سياق ونتيجة، بمستخدم الجلسة الحالي.</summary>
        public static ExportAuditEntry BuildEntry(
            ExportAuditContext context,
            ExportAuditOutcome outcome,
            string format,
            string destination,
            int? copies = null,
            string? error = null,
            string? headerUserName = null)
        {
            var (username, role) = ResolveUser(headerUserName);
            return new ExportAuditEntry
            {
                Timestamp = DateTimeOffset.Now,
                Username = username,
                UserRole = role,
                Action = context.Action,
                Outcome = outcome,
                DocumentType = context.DocumentType,
                Title = context.Title,
                EntityName = context.EntityName,
                EntityCode = context.EntityCode,
                PeriodText = context.PeriodText,
                Reference = context.Reference,
                Format = format ?? string.Empty,
                FileName = string.IsNullOrWhiteSpace(destination)
                    ? null
                    : Path.GetFileName(destination),
                Destination = destination ?? string.Empty,
                Copies = copies,
                Error = error
            };
        }

        /// <summary>
        /// تسجيل لا يرمي أبدًا: فشل السجل يُكتب في سجل أخطاء البرنامج
        /// (Logs) ويُبتلع — الإخراج الذي نجح لا يفشل بسبب تدقيقه،
        /// والإخراج الذي فشل لا يُخفى خطؤه الأصلي.
        /// </summary>
        public static bool TryRecord(
            ExportAuditContext context,
            ExportAuditOutcome outcome,
            string format,
            string destination,
            int? copies = null,
            string? error = null,
            string? headerUserName = null,
            IExportAuditSink? sink = null)
        {
            try
            {
                (sink ?? ExportAuditLog.DefaultSink).Record(
                    BuildEntry(context, outcome, format, destination, copies, error, headerUserName));
                return true;
            }
            catch (Exception ex)
            {
                LogAuditFailure(ex);
                return false;
            }
        }

        private static void LogAuditFailure(Exception ex)
        {
            try
            {
                var logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "TripleA_UserData", "Logs");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(
                    Path.Combine(logDir, $"export-audit_{DateTime.Now:yyyyMMdd}.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [ERROR] [ExportAudit.Record] {ex}\n");
            }
            catch
            {
                // حتى سجل الخطأ فشل: ابتلاع أخير موثق هنا، فالتدقيق
                // لا يعطّل العمل مهما حدث.
            }
        }
    }
}
