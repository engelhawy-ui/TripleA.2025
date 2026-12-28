namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// عقد خدمة التصدير الموحدة لما لا يحتاج واجهة: الصيغ
    /// المدعومة واسم الملف والتوليد نفسه. حوار الحفظ
    /// (ShowSaveDialogAndExportAsync في التنفيذ) فعل مضيف
    /// WPF مقصودًا خارج العقد، حتى يستهلك العقدَ اختبارٌ أو
    /// بوابة ويب لاحقة دون أن يعرف حوارات سطح المكتب.
    /// التنفيذ الوحيد اليوم ExportService، ويسجّله جذر
    /// التركيب عابرًا (Transient) بمصرف تدقيق ومسجّل محقونين؛
    /// المستدعون القائمون بـnew لا يُلمسون في هذه الموجة.
    /// </summary>
    public interface IExportService
    {
        bool Supports(ExportFormat format);

        IReadOnlyCollection<ExportFormat> SupportedFormats { get; }

        /// <summary>اسم ملف موحّد: النوع_الجهة_الفترة_التاريخ.ext</summary>
        string BuildFileName(ReportDocument document, ExportFormat format);

        /// <summary>
        /// توليد الملف بكتابة ذرية وفرض امتداد الصيغة، مع
        /// فحص الصلاحية المركزي وتسجيل التدقيق كما في التنفيذ.
        /// </summary>
        Task<ExportResult> GenerateAsync(
            ReportDocument document,
            ExportFormat format,
            string targetPath,
            bool openAfterSave = false,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default,
            ExportAuditContext? auditContext = null);
    }
}
