using System;
using SimpleAccountingAppNew.Services;

namespace tritriple.Services
{
    /// <summary>
    /// واجهة توافق قديمة فقط: كل الكتابة تذهب الآن إلى سجل البرنامج
    /// التشخيصي الواحد المدوّر (RotatingLogService/app.log) بدل ملف
    /// يومي مستقل في مجلد آخر (بند 20).
    /// </summary>
    public static class LoggingService
    {
        public static void LogError(string source, Exception ex, string? additionalInfo = null) =>
            RotatingLogService.WriteError(source, additionalInfo ?? ex.Message, ex);

        public static void LogWarning(string source, string message) =>
            RotatingLogService.WriteWarning(source, message);

        public static void LogInfo(string source, string message) =>
            RotatingLogService.WriteInfo(source, message);

        public static string GetLogFilePath() => RotatingLogService.DefaultFilePath;
    }
}
