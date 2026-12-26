using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>نتيجة عملية تصدير واحدة.</summary>
    public sealed class ExportResult
    {
        public bool Success { get; init; }
        public bool Cancelled { get; init; }
        public string? FilePath { get; init; }
        public ExportFormat Format { get; init; }

        /// <summary>رسالة عربية جاهزة للعرض عند الفشل.</summary>
        public string? ErrorMessage { get; init; }

        public static ExportResult Ok(string path, ExportFormat format)
            => new() { Success = true, FilePath = path, Format = format };

        public static ExportResult Cancel()
            => new() { Cancelled = true };

        public static ExportResult Fail(ExportFormat format, string message)
            => new() { Success = false, Format = format, ErrorMessage = message };
    }

    /// <summary>
    /// خدمة التصدير الموحدة: اختيار صيغة، اسم ملف معقّم، فرض امتداد = محتوى،
    /// كتابة ذرية، أخطاء عربية موحدة مع تسجيل. منطق التوليد (GenerateAsync)
    /// منفصل عن حوار الحفظ (WPF) حتى يُختبر دون واجهة.
    /// Word تُضاف لاحقًا بتسجيل كاتبتها عبر RegisterWriter دون تغيير المستدعين.
    ///
    /// كل توليد يُسجَّل في سجل تدقيق التصدير والطباعة والإيصالات
    /// (ExportAuditLog): وقت ومستخدم الجلسة ونوع المستند والطرف/الفترة
    /// من الترويسة والصيغة والوجهة ونجاح/فشل/إلغاء. فشل التسجيل نفسه
    /// لا يعطّل التصدير أبدًا (ابتلاع موثق في سجل أخطاء البرنامج).
    /// التوليد لغرض الطباعة (سياق Print/ReceiptPrint) لا يُسجَّل عند
    /// نجاحه هنا حتى لا يُحسب مرتين؛ يُسجَّل عند نتيجة الإرسال للطابعة
    /// في ShellPrintService، ويُسجَّل هنا فقط إن فشل التوليد نفسه.
    ///
    /// واتساب وموقع المكتب يُعبَّآن في الترويسة من الإعدادات الموحدة
    /// مركزيًا هنا (إن لم يعبّئهما الباني)، فيظهران سطر تواصل واحدًا
    /// في كل مخرجات النواة عند وجود قيمة فقط.
    /// </summary>
    public sealed class ExportService
    {
        private readonly Dictionary<ExportFormat, IReportWriter> _writers = new();
        private readonly Action<string, Exception>? _logger;
        private readonly IExportAuditSink _auditSink;
        private readonly Func<(string? WhatsApp, string? Website)> _officeContactProvider;

        /// <param name="grayscale">إخراج HTML/PDF بتدرج رمادي (طباعة
        /// أبيض وأسود)؛ يُدمج مع PdfReportOptions.Grayscale بأيٍّ منهما
        /// مفعَّلًا، دون تعديل كائن خيارات المستدعي.</param>
        public ExportService(PdfReportOptions? pdfOptions = null, Action<string, Exception>? logger = null,
            IExportAuditSink? auditSink = null,
            Func<(string? WhatsApp, string? Website)>? officeContactProvider = null,
            bool grayscale = false)
        {
            _logger = logger;
            _auditSink = auditSink ?? ExportAuditLog.DefaultSink;
            // افتراضيًا ما دفعته الإعدادات الموحدة لخدمة معلومات
            // الشركة عند التحميل/الحفظ (فارغ قبل أي تحميل، فلا يلمس
            // التوليد ملف إعدادات الجهاز)؛ قابل للحقن للاختبارات.
            _officeContactProvider = officeContactProvider ?? (() =>
                (CompanyInfoService.OfficeWhatsApp, CompanyInfoService.OfficeWebsite));
            RegisterWriter(new ExcelReportWriter(grayscale));
            RegisterWriter(new HtmlReportWriter(grayscale));
            RegisterWriter(new PdfReportWriter(new PdfReportOptions
            {
                FontFamily = pdfOptions?.FontFamily ?? ReportTheme.PdfFontFamily,
                FontFilePath = pdfOptions?.FontFilePath,
                Grayscale = grayscale || (pdfOptions?.Grayscale ?? false)
            }));
            RegisterWriter(new CsvReportWriter());
        }

        public void RegisterWriter(IReportWriter writer)
            => _writers[writer.Format] = writer;

        public bool Supports(ExportFormat format) => _writers.ContainsKey(format);

        public IReadOnlyCollection<ExportFormat> SupportedFormats => _writers.Keys.ToList();

        /// <summary>الصيغ الافتراضية للتقارير الجدولية: Excel/HTML/PDF وCSV إضافي.</summary>
        public static readonly ExportFormat[] TabularFormats =
            { ExportFormat.Excel, ExportFormat.Html, ExportFormat.Pdf, ExportFormat.Csv };

        // ---------- أسماء الملفات ----------

        /// <summary>تعقيم جزء من اسم ملف: رموز ممنوعة ومسافات زائدة تُستبدل بشرطة سفلية.</summary>
        public static string SanitizeFileNamePart(string? part)
        {
            if (string.IsNullOrWhiteSpace(part))
                return string.Empty;
            // مجموعة Windows الصريحة: GetInvalidFileNameChars تختلف حسب نظام التشغيل.
            const string invalid = "<>:\"/\\|?*";
            var cleaned = new string(part.Trim()
                .Select(c => invalid.Contains(c) || char.IsControl(c) || char.IsWhiteSpace(c) ? '_' : c)
                .ToArray());
            cleaned = Regex.Replace(cleaned, "_+", "_").Trim('_', '.');
            return cleaned;
        }

        /// <summary>اسم ملف موحّد: النوع_الجهة_الفترة_التاريخ.ext</summary>
        public string BuildFileName(ReportDocument document, ExportFormat format)
        {
            var writer = GetWriter(format);
            var h = document.Header;
            var parts = new[]
            {
                SanitizeFileNamePart(string.IsNullOrWhiteSpace(h.ReportType) ? h.Title : h.ReportType),
                SanitizeFileNamePart(h.EntityName),
                SanitizeFileNamePart(h.PeriodText),
                h.IssuedAt.ToString("yyyy-MM-dd")
            }.Where(p => p.Length > 0);

            var baseName = string.Join("_", parts);
            if (baseName.Length == 0)
                baseName = "تقرير";
            if (baseName.Length > 120)
                baseName = baseName[..120].TrimEnd('_');
            return $"{baseName}.{writer.Extension}";
        }

        // ---------- التوليد (قابل للاختبار دون واجهة) ----------

        /// <summary>
        /// توليد الملف بكتابة ذرية: يُكتب مؤقت في نفس المجلد ثم يُنقل فوق
        /// الهدف، فلا يبقى ملف نصف مكتوب عند أي فشل. الامتداد يُفرض من
        /// الصيغة دائمًا حتى لو اختلف ما كتبه المستخدم.
        /// </summary>
        public async Task<ExportResult> GenerateAsync(
            ReportDocument document,
            ExportFormat format,
            string targetPath,
            bool openAfterSave = false,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default,
            ExportAuditContext? auditContext = null)
        {
            // سياق التسجيل الافتراضي من ترويسة المستند كتصدير؛ نقاط
            // الطباعة/الإيصال تمرر سياقها حتى يُسجَّل الفعل باسمه.
            var audit = auditContext
                ?? ExportAuditRecorder.FromDocument(document, ExportAuditAction.Export);

            // فحص صلاحية مركزي قبل أي توليد: التصدير بصلاحية Export
            // والتوليد لغرض الطباعة/الإيصال بصلاحية Print. يرفض
            // مستخدمًا مسجلًا بلا صلاحية (Viewer/Employee) ويُسجَّل
            // الرفض في سجل التدقيق؛ غياب الجلسة (اختبارات/داخلي)
            // لا يُرفض هنا وحراس الواجهة يرفضونه — انظر PermissionService.
            var requiredPermission = audit.IsPrint
                ? AppPermission.Print : AppPermission.Export;
            if (PermissionService.IsDeniedForLoggedInUser(requiredPermission))
            {
                var denied = PermissionService.DeniedMessage(
                    PermissionService.CurrentRole, requiredPermission);
                RecordAudit(audit, ExportAuditOutcome.Failure, format,
                    targetPath, denied, document.Header.UserName);
                return ExportResult.Fail(format, denied);
            }

            ApplyTrialWatermark(document);
            ApplyOfficeContact(document);

            IReportWriter writer;
            try
            {
                writer = GetWriter(format);
            }
            catch (Exception ex)
            {
                Log("ExportService.Format", ex);
                RecordAudit(audit, ExportAuditOutcome.Failure, format, targetPath,
                    ex.Message, document.Header.UserName);
                return ExportResult.Fail(format, ex.Message);
            }

            var finalPath = Path.ChangeExtension(targetPath, writer.Extension);
            var directory = Path.GetDirectoryName(Path.GetFullPath(finalPath))!;
            var tempPath = Path.Combine(directory,
                $".{Path.GetFileNameWithoutExtension(finalPath)}.{Guid.NewGuid():N}.tmp");

            try
            {
                progress?.Report($"جاري إنشاء ملف {writer.DisplayName}...");
                Directory.CreateDirectory(directory);

                await Task.Run(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var stream = new FileStream(tempPath, FileMode.CreateNew,
                        FileAccess.Write, FileShare.None);
                    writer.Write(document, stream);
                    stream.Flush();
                }, cancellationToken).ConfigureAwait(false);

                File.Move(tempPath, finalPath, overwrite: true);
                progress?.Report("تم التصدير بنجاح.");

                if (openAfterSave)
                    TryOpenFile(finalPath);

                // نجاح التوليد للطباعة يُسجَّل عند نتيجة الطباعة لا
                // هنا، حتى لا تُحسب العملية الواحدة مرتين.
                if (!audit.IsPrint)
                    RecordAudit(audit, ExportAuditOutcome.Success, format, finalPath,
                        null, document.Header.UserName);
                return ExportResult.Ok(finalPath, format);
            }
            catch (OperationCanceledException)
            {
                TryDelete(tempPath);
                RecordAudit(audit, ExportAuditOutcome.Cancelled, format, finalPath,
                    "أُلغي التوليد قبل اكتماله.", document.Header.UserName);
                return ExportResult.Cancel();
            }
            catch (Exception ex)
            {
                TryDelete(tempPath);
                Log($"ExportService.Generate.{format}", ex);
                RecordAudit(audit, ExportAuditOutcome.Failure, format, finalPath,
                    ex.Message, document.Header.UserName);
                return ExportResult.Fail(format,
                    $"تعذر تصدير التقرير بصيغة {writer.DisplayName}. {FriendlyReason(ex)}");
            }
        }

        /// <summary>
        /// تعبئة واتساب/موقع المكتب في الترويسة من الإعدادات إن لم
        /// يعبّئهما الباني ولم يضعهما صراحة في أسطر الترويسة (كالإيصال،
        /// حتى لا يتكرر سطر التواصل). فارغ في الإعدادات = لا سطر أصلًا،
        /// وفشل القراءة لا يعطّل أي إخراج.
        /// </summary>
        internal static void ApplyTrialWatermark(ReportDocument document)
            => ApplyTrialWatermark(document, AppProfile.IsTrial);

        internal static void ApplyTrialWatermark(
            ReportDocument document, bool isTrial)
        {
            if (!isTrial) return;
            if (!document.Header.Title.Contains(TrialModeService.CurrentWatermark))
                document.Header.Title = TrialModeService.CurrentWatermark + " — " + document.Header.Title;
            if (!document.FooterText.Contains(TrialModeService.CurrentWatermark))
                document.FooterText = TrialModeService.CurrentWatermark + " — " + document.FooterText;
            if (!document.Header.AppliedFilters.Contains(TrialModeService.CurrentWatermark))
                document.Header.AppliedFilters.Add(TrialModeService.CurrentWatermark);
        }

        private void ApplyOfficeContact(ReportDocument document)
        {
            var h = document.Header;
            bool needWhatsApp = string.IsNullOrWhiteSpace(h.OfficeWhatsApp)
                && !h.AppliedFilters.Any(f => f != null && f.Contains("واتساب:"));
            bool needWebsite = string.IsNullOrWhiteSpace(h.OfficeWebsite)
                && !h.AppliedFilters.Any(f => f != null && f.Contains("الموقع:"));
            if (!needWhatsApp && !needWebsite)
                return;

            try
            {
                var (whatsApp, website) = _officeContactProvider();
                if (needWhatsApp && !string.IsNullOrWhiteSpace(whatsApp))
                    h.OfficeWhatsApp = whatsApp.Trim();
                if (needWebsite && !string.IsNullOrWhiteSpace(website))
                    h.OfficeWebsite = website.Trim();
            }
            catch (Exception ex)
            {
                Log("ExportService.OfficeContact", ex);
            }
        }

        /// <summary>
        /// تسجيل تدقيقي لا يعطّل التصدير: أي فشل في السجل يُكتب في
        /// سجل أخطاء البرنامج ويُبتلع موثقًا هنا.
        /// </summary>
        private void RecordAudit(ExportAuditContext audit, ExportAuditOutcome outcome,
            ExportFormat format, string destination, string? error, string? headerUserName)
        {
            try
            {
                _auditSink.Record(ExportAuditRecorder.BuildEntry(
                    audit, outcome, format.ToString(), destination,
                    error: error, headerUserName: headerUserName));
            }
            catch (Exception ex)
            {
                Log("ExportAudit.Record", ex);
            }
        }

        private static string FriendlyReason(Exception ex) => ex switch
        {
            // رسالة تحقق المستند العربية الجاهزة للعرض
            // («لا يمكن تصدير التقرير: ...» من ThrowIfInvalid)
            // تصل المستخدم كما هي بدل خطأ عام يخفي سبب الرفض.
            InvalidOperationException
                when ex.Message.Contains("لا يمكن تصدير التقرير")
                => ex.Message,
            IOException => "قد يكون الملف مفتوحًا في برنامج آخر أو المجلد غير قابل للكتابة — أغلق الملف وحاول مجددًا.",
            UnauthorizedAccessException => "لا توجد صلاحية كتابة في المجلد المختار — اختر مجلدًا آخر.",
            // InvalidOperationException وغيرها: عربي عام، لا نص
            // الاستثناء الخام (قد يكون إنجليزيًا من مكتبة) للمستخدم؛
            // النص الكامل مسجّل في سجل البرنامج وسجل التدقيق
            _ => "حدث خطأ غير متوقع، وسُجّل في سجل البرنامج."
        };

        private IReportWriter GetWriter(ExportFormat format)
            => _writers.TryGetValue(format, out var writer)
                ? writer
                : throw new InvalidOperationException(
                    $"صيغة التصدير {format} غير متاحة بعد في خدمة التصدير الموحدة.");

        private void Log(string source, Exception ex)
        {
            try
            {
                if (_logger != null)
                {
                    _logger(source, ex);
                }
                else
                {
                    // سجل البرنامج الواحد المدوّر (بند 20)
                    RotatingLogService.WriteError(source, ex.Message, ex);
                }
            }
            catch
            {
                // التسجيل لا يعطّل التصدير أبدًا.
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { /* مؤقت يتيم أفضل من إخفاء الخطأ الأصلي */ }
        }

        private static void TryOpenFile(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch
            {
                // الفتح بعد الحفظ اختياري؛ فشله لا يعني فشل التصدير.
            }
        }

        // ---------- حوار الحفظ (WPF) ----------

        /// <summary>
        /// حوار حفظ موحّد: فلاتر الصيغ المسموحة فقط (لا All Files)،
        /// DefaultExt من أول صيغة، والصيغة تُستنتج من الامتداد المختار
        /// ثم تُفرض على المحتوى. يعرض رسالة عربية عند النجاح/الفشل إن طُلب.
        /// </summary>
        public async Task<ExportResult> ShowSaveDialogAndExportAsync(
            ReportDocument document,
            IReadOnlyList<ExportFormat>? allowedFormats = null,
            Window? owner = null,
            bool openAfterSave = false,
            bool showMessage = true,
            ExportAuditContext? auditContext = null)
        {
            // حارس واجهة قبل فتح حوار الحفظ أصلًا (يرفض غياب الجلسة
            // أيضًا) حتى لا يختار المحظور ملفًا ثم يُرفض بعدها.
            if (!PermissionService.CanCurrentUser(AppPermission.Export))
            {
                var denied = ExportResult.Fail(ExportFormat.Excel,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Export));
                if (showMessage)
                    MessageBox.Show(denied.ErrorMessage, "صلاحية غير كافية",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                return denied;
            }

            var formats = (allowedFormats ?? TabularFormats)
                .Where(Supports).Distinct().ToList();
            if (formats.Count == 0)
            {
                var fail = ExportResult.Fail(ExportFormat.Excel, "لا توجد صيغة تصدير متاحة لهذا التقرير.");
                if (showMessage)
                    MessageBox.Show(fail.ErrorMessage, "تصدير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return fail;
            }

            var dialog = new SaveFileDialog
            {
                Title = "تصدير التقرير",
                Filter = string.Join("|", formats.Select(f => _writers[f].DialogFilter)),
                FilterIndex = 1,
                DefaultExt = _writers[formats[0]].Extension,
                AddExtension = true,
                OverwritePrompt = true,
                FileName = BuildFileName(document, formats[0]),
                InitialDirectory = AppProfile.InitialDirectory
            };

            var confirmed = owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
            if (confirmed != true)
                return ExportResult.Cancel();

            var chosen = FormatFromExtension(dialog.FileName) ?? formats[Math.Max(0, dialog.FilterIndex - 1)];
            if (!formats.Contains(chosen))
                chosen = formats[0];

            // إلغاء حوار الحفظ قبل اختيار ملف لا يُسجَّل: لا عملية
            // إخراج بدأت أصلًا، وتسجيله ضجيج يخفي العمليات الفعلية.
            var result = await GenerateAsync(document, chosen, dialog.FileName, openAfterSave,
                    auditContext: auditContext)
                .ConfigureAwait(true);

            if (showMessage)
            {
                if (result.Success)
                    MessageBox.Show($"تم تصدير التقرير بنجاح إلى:\n{result.FilePath}",
                        "تصدير ناجح", MessageBoxButton.OK, MessageBoxImage.Information);
                else if (!result.Cancelled)
                    MessageBox.Show(result.ErrorMessage, "خطأ في التصدير",
                        MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return result;
        }

        private ExportFormat? FormatFromExtension(string path)
        {
            var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            foreach (var writer in _writers.Values)
                if (string.Equals(writer.Extension, ext, StringComparison.OrdinalIgnoreCase))
                    return writer.Format;
            return null;
        }
    }
}
