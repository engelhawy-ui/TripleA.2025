using System;
using System.Collections.Generic;
using System.IO;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// قواعد مسارات قوالب الإكسل/الوورد في الإعدادات (v02.16.08):
    /// خانات الإكسل 1-12 تقبل .xlsx فقط وخانات الوورد 1-3 تقبل
    /// .docx فقط، ومسح خانة يفرّغ مسارها في الإعدادات فقط ولا
    /// يمس الملف نفسه. منطق نقي بلا واجهة ليُختبر مباشرة.
    /// </summary>
    public static class TemplatePathRules
    {
        public static readonly IReadOnlyList<string> ExcelPropertyNames = new[]
        {
            "ExcelFile1Path", "ExcelFile2Path", "ExcelFile3Path", "ExcelFile4Path",
            "ExcelFile5Path", "ExcelFile6Path", "ExcelFile7Path", "ExcelFile8Path",
            "ExcelFile9Path", "ExcelFile10Path", "ExcelFile11Path", "ExcelFile12Path"
        };

        public static readonly IReadOnlyList<string> WordPropertyNames = new[]
        {
            "WordFile1Path", "WordFile2Path", "WordFile3Path"
        };

        public static bool IsExcelTemplateProperty(string? propertyName) =>
            propertyName != null && Contains(ExcelPropertyNames, propertyName);

        public static bool IsWordTemplateProperty(string? propertyName) =>
            propertyName != null && Contains(WordPropertyNames, propertyName);

        public static bool IsTemplateProperty(string? propertyName) =>
            IsExcelTemplateProperty(propertyName) || IsWordTemplateProperty(propertyName);

        private static bool Contains(IReadOnlyList<string> names, string value)
        {
            for (int i = 0; i < names.Count; i++)
                if (string.Equals(names[i], value, StringComparison.Ordinal))
                    return true;
            return false;
        }

        public static bool IsSupportedExtension(string? filePath, string requiredExtension) =>
            string.Equals(
                Path.GetExtension(filePath?.Trim() ?? string.Empty),
                requiredExtension,
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// يفرّغ مسار خانة قالب واحدة في الإعدادات (المسار فقط،
        /// الملف على القرص لا يُمس). يعيد false لأي اسم خاصية خارج
        /// خانات القوالب الخمس عشرة حتى لا يمسح زرٌّ إعدادًا آخر.
        /// الحفظ على القرص مسؤولية المستدعي (SaveSettings).
        /// </summary>
        public static bool TryClearTemplatePath(AppSettings? settings, string? propertyName)
        {
            if (settings == null || !IsTemplateProperty(propertyName))
                return false;
            var propertyInfo = typeof(AppSettings).GetProperty(propertyName!);
            if (propertyInfo == null || !propertyInfo.CanWrite)
                return false;
            propertyInfo.SetValue(settings, string.Empty);
            return true;
        }

        /// <summary>
        /// إرشاد عربي عند اختيار ملف بصيغة لا تناسب الخانة، أو null
        /// إن كانت الصيغة مدعومة. يوجّه ملف الوورد المختار في خانة
        /// إكسل إلى خانات الوورد أسفل إكسل 12 والعكس، ويبقي إرشاد
        /// الصيغ القديمة .xls/.doc كما هو.
        /// </summary>
        public static string? WrongPickGuidance(string? selectedFilePath, bool excelSlot)
        {
            string extension = Path.GetExtension(selectedFilePath?.Trim() ?? string.Empty)
                .ToLowerInvariant();
            if (excelSlot)
            {
                if (extension == ".xlsx") return null;
                if (extension == ".docx")
                    return "هذا ملف وورد (.docx)، وخانات الإكسل لا تقبله.\n" +
                           "قوالب الوورد مكانها خانات «مسار ملف وورد 1» إلى «مسار ملف وورد 3» " +
                           "أسفل «مسار ملف إكسل 12» في نفس القسم — اختره هناك.\n" +
                           "وهنا اختر ملف إكسل بصيغة .xlsx فقط.";
                if (extension == ".doc")
                    return "هذا ملف وورد قديم (.doc)، وخانات الإكسل لا تقبله.\n" +
                           "افتحه في Word واحفظه بصيغة .docx (حفظ باسم ← Word Document)، " +
                           "ثم اختر النسخة الجديدة في خانات «مسار ملف وورد 1-3» أسفل «مسار ملف إكسل 12».\n" +
                           "وهنا اختر ملف إكسل بصيغة .xlsx فقط.";
                if (extension == ".xls")
                    return "قوالب الإكسل يجب أن تكون بصيغة .xlsx فقط؛ صيغة .xls القديمة " +
                           "لا يدعمها البرنامج ولن تُعبَّأ ببيانات العميل.\n" +
                           "افتح الملف في Excel ثم احفظه بصيغة .xlsx (حفظ باسم ← Excel Workbook) واختر النسخة الجديدة.";
                return "قوالب الإكسل يجب أن تكون بصيغة .xlsx فقط.";
            }

            if (extension == ".docx") return null;
            if (extension == ".xlsx")
                return "هذا ملف إكسل (.xlsx)، وخانات الوورد لا تقبله.\n" +
                       "قوالب الإكسل مكانها خانات «مسار ملف إكسل 1» إلى «مسار ملف إكسل 12» " +
                       "أعلى خانات الوورد في نفس القسم — اختره هناك.\n" +
                       "وهنا اختر ملف وورد بصيغة .docx فقط.";
            if (extension == ".xls")
                return "هذا ملف إكسل قديم (.xls)، وخانات الوورد لا تقبله.\n" +
                       "افتحه في Excel واحفظه بصيغة .xlsx (حفظ باسم ← Excel Workbook)، " +
                       "ثم اختر النسخة الجديدة في خانات «مسار ملف إكسل 1-12» أعلى خانات الوورد.\n" +
                       "وهنا اختر ملف وورد بصيغة .docx فقط.";
            if (extension == ".doc")
                return "قوالب الوورد يجب أن تكون بصيغة .docx فقط؛ صيغة .doc القديمة " +
                       "لا يدعمها البرنامج ولن تُعبَّأ ببيانات العميل.\n" +
                       "افتح الملف في Word ثم احفظه بصيغة .docx (حفظ باسم ← Word Document) واختر النسخة الجديدة.";
            return "قوالب الوورد يجب أن تكون بصيغة .docx فقط.";
        }
    }
}
