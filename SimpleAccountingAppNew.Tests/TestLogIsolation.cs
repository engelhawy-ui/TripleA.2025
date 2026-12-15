using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// عزل سجل البرنامج التشخيصي عن الاختبارات: قبل أي اختبار يُوجَّه
    /// TRIPLEA_LOG_PATH إلى مجلد مؤقت خاص بهذا التشغيل، فلا تكتب
    /// الاختبارات في app.log الحقيقي لصاحب البرنامج.
    /// </summary>
    internal static class TestLogIsolation
    {
        [ModuleInitializer]
        internal static void Initialize()
        {
            if (!string.IsNullOrWhiteSpace(
                    Environment.GetEnvironmentVariable("TRIPLEA_LOG_PATH")))
                return;

            string dir = Path.Combine(
                Path.GetTempPath(),
                "TripleA_Tests_" + Guid.NewGuid().ToString("N"),
                "Logs");
            Environment.SetEnvironmentVariable(
                "TRIPLEA_LOG_PATH", Path.Combine(dir, "app.log"));
        }
    }
}
