using System;
using System.IO;
using System.Threading;

namespace tritriple.Services
{
    public static class LoggingService
    {
        private static readonly string LogDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TRIPLE_A",
            "Logs"
        );
        private static readonly string LogFilePath = Path.Combine(LogDirectory, $"app_{DateTime.Now:yyyyMMdd}.log");
        private static readonly object _lock = new object();

        static LoggingService()
        {
            try
            {
                if (!Directory.Exists(LogDirectory))
                {
                    Directory.CreateDirectory(LogDirectory);
                }
            }
            catch
            {
                // Silent fail - if we can't create log directory, we'll just not log
            }
        }

        public static void LogError(string source, Exception ex, string? additionalInfo = null)
        {
            try
            {
                lock (_lock)
                {
                    var logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [ERROR] [{source}] {ex.Message}";
                    if (additionalInfo != null)
                    {
                        logMessage += $"\nAdditional Info: {additionalInfo}";
                    }
                    logMessage += $"\nStack Trace: {ex.StackTrace}\n";
                    File.AppendAllText(LogFilePath, logMessage);
                }
            }
            catch
            {
                // Silent fail - if logging fails, don't crash the app
            }
        }

        public static void LogWarning(string source, string message)
        {
            try
            {
                lock (_lock)
                {
                    var logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [WARNING] [{source}] {message}\n";
                    File.AppendAllText(LogFilePath, logMessage);
                }
            }
            catch
            {
                // Silent fail
            }
        }

        public static void LogInfo(string source, string message)
        {
            try
            {
                lock (_lock)
                {
                    var logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [INFO] [{source}] {message}\n";
                    File.AppendAllText(LogFilePath, logMessage);
                }
            }
            catch
            {
                // Silent fail
            }
        }

        public static string GetLogFilePath()
        {
            return LogFilePath;
        }
    }
}
