using System.IO;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>صيغ الإخراج. Word محجوزة للعقود لاحقًا — تُسجَّل كاتبتها في ExportService عند تنفيذها.</summary>
    public enum ExportFormat
    {
        Excel,
        Html,
        Pdf,
        Csv,
        Word
    }

    /// <summary>
    /// كاتب صيغة واحدة: يحوّل ReportDocument إلى بايتات الصيغة في Stream.
    /// منطق التوليد منفصل تمامًا عن حوارات WPF حتى يُختبر دون واجهة.
    /// </summary>
    public interface IReportWriter
    {
        ExportFormat Format { get; }

        /// <summary>الامتداد بلا نقطة، مثل xlsx.</summary>
        string Extension { get; }

        /// <summary>وصف فلتر حوار الحفظ، مثل «ملف Excel (*.xlsx)|*.xlsx».</summary>
        string DialogFilter { get; }

        string DisplayName { get; }

        void Write(ReportDocument document, Stream stream);
    }
}
