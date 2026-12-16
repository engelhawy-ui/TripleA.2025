using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.16.08: مسار قالب بصيغة خاطئة في خانة للقراءة فقط كان
    /// يحبس حفظ الإعدادات بلا مخرج (لا زر مسح). المسح يفرّغ خانة
    /// واحدة فقط، والإرشاد يوجّه ملف الوورد/الإكسل لخاناته.
    /// </summary>
    public class TemplatePathClear21608Tests
    {
        [Fact]
        public void Clear_ExcelSlotWithWordPath_EmptiesOnlyThatSlot()
        {
            var settings = new AppSettings
            {
                ExcelFile5Path = @"C:\Users\PC\OneDrive\Desktop\New Microsoft Word Document.docx",
                ExcelFile4Path = @"C:\Templates\a.xlsx",
                WordFile1Path = @"C:\Templates\b.docx"
            };

            Assert.True(TemplatePathRules.TryClearTemplatePath(settings, "ExcelFile5Path"));

            Assert.Equal(string.Empty, settings.ExcelFile5Path);
            Assert.Equal(@"C:\Templates\a.xlsx", settings.ExcelFile4Path);
            Assert.Equal(@"C:\Templates\b.docx", settings.WordFile1Path);
        }

        [Theory]
        [InlineData("ExcelFile1Path")]
        [InlineData("ExcelFile12Path")]
        [InlineData("WordFile1Path")]
        [InlineData("WordFile3Path")]
        public void Clear_EveryTemplateSlot_IsAccepted(string propertyName)
        {
            var settings = new AppSettings();
            typeof(AppSettings).GetProperty(propertyName)!
                .SetValue(settings, @"C:\Templates\old.bin");

            Assert.True(TemplatePathRules.TryClearTemplatePath(settings, propertyName));
            Assert.Equal(string.Empty,
                typeof(AppSettings).GetProperty(propertyName)!.GetValue(settings));
        }

        [Theory]
        [InlineData("DatabasePath")]
        [InlineData("CompanyName")]
        [InlineData("ExcelFile13Path")]
        [InlineData("WordFile4Path")]
        [InlineData("")]
        [InlineData(null)]
        public void Clear_NonTemplateProperty_IsRefused(string? propertyName)
        {
            var settings = new AppSettings { CompanyName = "تريبل إيه" };

            Assert.False(TemplatePathRules.TryClearTemplatePath(settings, propertyName));
            Assert.Equal("تريبل إيه", settings.CompanyName);
        }

        [Fact]
        public void Guidance_WordFileInExcelSlot_PointsToWordSlotsBelowExcel12()
        {
            string? guidance = TemplatePathRules.WrongPickGuidance(
                @"C:\Templates\contract.docx", excelSlot: true);

            Assert.NotNull(guidance);
            Assert.Contains("مسار ملف وورد 1", guidance);
            Assert.Contains("إكسل 12", guidance);
        }

        [Fact]
        public void Guidance_ExcelFileInWordSlot_PointsToExcelSlots()
        {
            string? guidance = TemplatePathRules.WrongPickGuidance(
                @"C:\Templates\sheet.xlsx", excelSlot: false);

            Assert.NotNull(guidance);
            Assert.Contains("مسار ملف إكسل 1", guidance);
            Assert.Contains("إكسل 12", guidance);
        }

        [Theory]
        [InlineData(@"C:\Templates\old.xls", true, ".xlsx")]
        [InlineData(@"C:\Templates\old.doc", false, ".docx")]
        public void Guidance_LegacyFormats_KeepConversionAdvice(
            string path, bool excelSlot, string expected)
        {
            string? guidance = TemplatePathRules.WrongPickGuidance(path, excelSlot);

            Assert.NotNull(guidance);
            Assert.Contains(expected, guidance);
        }

        [Theory]
        [InlineData(@"C:\Templates\a.XLSX", true)]
        [InlineData(@"C:\Templates\b.Docx", false)]
        public void Guidance_SupportedExtension_ReturnsNull(string path, bool excelSlot) =>
            Assert.Null(TemplatePathRules.WrongPickGuidance(path, excelSlot));
    }
}
