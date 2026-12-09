using System;
using System.IO;
using DocumentFormat.OpenXml.Packaging;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// Helper للتحقق من وجود ماكرو في ملفات Excel (.xlsm)
    /// </summary>
    public static class MacroCheckHelper
    {
        /// <summary>
        /// التحقق من وجود ماكرو في ملف Excel
        /// </summary>
        /// <param name="filePath">مسار ملف Excel</param>
        /// <returns>true إذا كان الملف يحتوي على ماكرو</returns>
        public static bool HasMacros(string filePath)
        {
            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("الملف غير موجود", filePath);
            }

            try
            {
                using var spreadsheet = SpreadsheetDocument.Open(filePath, false);

                // ملفات Excel تحتوي على WorkbookPart بدلاً من MainDocumentPart
                // ملفات .xlsm تحتوي على جزء vbaProject إذا كان بها ماكرو
                var vbaPart = spreadsheet.WorkbookPart?.VbaProjectPart;

                return vbaPart != null;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"فشل فحص الملف: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// الحصول على معلومات حول الماكرو في ملف Excel
        /// </summary>
        /// <param name="filePath">مسار ملف Excel</param>
        /// <returns>معلومات الماكرو</returns>
        public static string GetMacroInfo(string filePath)
        {
            if (!File.Exists(filePath))
            {
                return "الملف غير موجود";
            }

            try
            {
                using var spreadsheet = SpreadsheetDocument.Open(filePath, false);
                var vbaPart = spreadsheet.WorkbookPart?.VbaProjectPart;

                if (vbaPart == null)
                {
                    return "الملف لا يحتوي على ماكرو";
                }

                return $"الملف يحتوي على ماكرو (vbaProject موجود)";
            }
            catch (Exception ex)
            {
                return $"فشل فحص الملف: {ex.Message}";
            }
        }
    }
}
