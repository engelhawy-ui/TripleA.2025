using System;
using System.IO;
using DocumentFormat.OpenXml.Packaging;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// برنامج بسيط للتحقق من وجود ماكرو في قالب client_template.xlsm
    /// </summary>
    public static class MacroCheckUtility
    {
        public static string CheckTemplateMacros()
        {
            string templatePath = Path.Combine(AppContext.BaseDirectory, "Templates", "client_template.xlsm");

            if (!File.Exists(templatePath))
            {
                return $"الملف غير موجود: {templatePath}";
            }

            try
            {
                using var spreadsheet = SpreadsheetDocument.Open(templatePath, false);
                var vbaPart = spreadsheet.WorkbookPart?.VbaProjectPart;

                if (vbaPart == null)
                {
                    return "الملف لا يحتوي على ماكرو";
                }

                return "الملف يحتوي على ماكرو (vbaProject موجود)";
            }
            catch (Exception ex)
            {
                return $"فشل فحص الملف: {ex.Message}";
            }
        }
    }
}
