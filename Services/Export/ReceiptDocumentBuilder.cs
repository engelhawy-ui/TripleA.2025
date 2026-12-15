using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace SimpleAccountingAppNew.Services.Export
{
    public enum ReceiptKind
    {
        /// <summary>استلام مبلغ من عميل (وارد).</summary>
        ClientReceipt,

        /// <summary>دفع مبلغ لمورد/مقاول (صادر).</summary>
        SupplierPayment,

        /// <summary>صرف مصروف مكتب/شخصي لمستلم (صادر، بند 9).</summary>
        OfficeExpense
    }

    /// <summary>
    /// عناوين الإيصال حسب نوعه، مصدر واحد لبناة المستند والمعاينة
    /// وPDF حتى لا يخرج مصروف المكتب بعنوان «إيصال دفع» و«نسخة
    /// للمورد» لمجرد أنه ليس استلام عميل.
    /// </summary>
    internal sealed record ReceiptLabels(
        string Title, string PartyLabel, string CopyLabel,
        string PartySection, string PartyCodeLabel,
        string SignatureLabel, string ReportType);

    internal static class ReceiptLabelCatalog
    {
        public static ReceiptLabels For(ReceiptKind kind) => kind switch
        {
            ReceiptKind.ClientReceipt => new(
                "إيصال استلام", "استلمنا من السيد/ة", "نسخة للعميل",
                "بيانات العميل", "كود العميل", "توقيع المستلم",
                "إيصال_استلام"),
            ReceiptKind.OfficeExpense => new(
                "إيصال صرف مصروف", "دفعنا إلى السيد/ة", "نسخة للمكتب",
                "بيانات المستلم", "كود المستلم", "توقيع الدافع",
                "إيصال_صرف_مصروف"),
            _ => new(
                "إيصال دفع", "دفعنا إلى السيد/ة", "نسخة للمورد",
                "بيانات المورد", "كود المورد", "توقيع الدافع",
                "إيصال_دفع")
        };
    }

    /// <summary>
    /// بيانات إيصال قبض/صرف لحركة واحدة مسجلة فعلًا. الإيصال قراءة
    /// وطباعة فقط: لا ينشئ حركة ولا يغيّر حسابًا. الحقول الناقصة
    /// تُصرَّح «غير مسجل» ولا تُخترع، والمتبقي بعد الحركة يُمرَّر فقط
    /// إن حُسب بثقة من منطق الكشف نفسه وإلا يُترك null فيُحذف سطره.
    /// </summary>
    public sealed record ReceiptData(
        ReceiptKind Kind,
        string OfficeName,
        string? LogoPath,
        string ReceiptNumber,
        DateTime Date,
        string PartyName,
        string? PartyCode,
        decimal Amount,
        string? PaymentMethod,
        string? AccountName,
        string? Description,
        string? Reference,
        decimal? RemainingAfter,
        string? RemainingLabel,
        DateTime IssuedAt,
        string? OfficeActivity = null,
        string? OfficeAddress = null,
        string? OfficePhone = null,
        string? OfficeWhatsApp = null,
        string? OfficeWebsite = null,
        string? OfficeEmail = null,
        string? PartyPhone = null,
        string? PartyAddress = null,
        string? Notes = null);

    /// <summary>
    /// باني إيصال استلام/دفع على نواة التصدير نفسها: نفس الهوية
    /// والاتجاه RTL والبولد للعناوين والإجمالي فقط. الطباعة PDF
    /// بتصميم A4 كامل الصفحة (ReceiptPdfWriter: برواز وترويسة مكتب
    /// كاملة ومكانا توقيع وختم)، وHTML للحفظ بنفس البيانات.
    /// </summary>
    public static class ReceiptDocumentBuilder
    {
        public static ReportDocument Build(ReceiptData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Amount <= 0)
                throw new ArgumentOutOfRangeException(nameof(data), data.Amount,
                    "مبلغ الإيصال يجب أن يكون أكبر من صفر.");
            if (string.IsNullOrWhiteSpace(data.PartyName))
                throw new ArgumentException("اسم العميل/المورد مفقود.", nameof(data));

            var labels = ReceiptLabelCatalog.For(data.Kind);
            var title = labels.Title;
            var partyLabel = labels.PartyLabel;
            var copyLabel = labels.CopyLabel;
            var amountText = data.Amount.ToString(ReportTheme.MoneyFormat,
                CultureInfo.InvariantCulture);
            var amountWords =
                ProfessionalContractDocumentBuilder.AmountInWords(data.Amount);

            var rows = new List<ReportRow>
            {
                Field("رقم الإيصال", OrMissing(data.ReceiptNumber)),
                Field("التاريخ", data.Date.ToString(ReportTheme.DateFormat,
                    CultureInfo.InvariantCulture)),
                Field(partyLabel, data.PartyName.Trim()),
            };
            if (!string.IsNullOrWhiteSpace(data.PartyCode))
                rows.Add(Field(labels.PartyCodeLabel, data.PartyCode.Trim()));
            rows.Add(Field("المبلغ", $"{amountText} {ReportTheme.CurrencyLabel}"));
            rows.Add(Field("المبلغ بالحروف", amountWords + " فقط لا غير"));
            rows.Add(Field("وسيلة الدفع", OrMissing(data.PaymentMethod)));
            if (!string.IsNullOrWhiteSpace(data.AccountName))
                rows.Add(Field("الحساب", data.AccountName.Trim()));
            rows.Add(Field("وذلك مقابل", OrMissing(data.Description)));
            if (!string.IsNullOrWhiteSpace(data.Reference))
                rows.Add(Field("مرجع مرتبط", data.Reference.Trim()));
            if (!string.IsNullOrWhiteSpace(data.PartyPhone))
                rows.Add(Field("هاتف الطرف", data.PartyPhone.Trim()));
            if (!string.IsNullOrWhiteSpace(data.PartyAddress))
                rows.Add(Field("عنوان الطرف", data.PartyAddress.Trim()));
            if (!string.IsNullOrWhiteSpace(data.Notes))
                rows.Add(Field("ملاحظات", data.Notes.Trim()));
            if (data.RemainingAfter.HasValue)
                rows.Add(new ReportRow(ReportRowKind.Total,
                    ReportValue.FromText(data.RemainingLabel ?? "الرصيد المتبقي بعد هذه الحركة"),
                    ReportValue.FromMoney(data.RemainingAfter.Value)));

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = data.OfficeName ?? string.Empty,
                    LogoPath = data.LogoPath,
                    ReportType = labels.ReportType,
                    Title = title,
                    EntityName = data.PartyName.Trim(),
                    EntityCode = string.IsNullOrWhiteSpace(data.PartyCode)
                        ? null : data.PartyCode.Trim(),
                    AppliedFilters = OfficeContactLines(data).Append(copyLabel).ToList(),
                    IssuedAt = data.IssuedAt
                },
                Sections = new List<ReportSection>
                {
                    new SummarySection
                    {
                        Title = title,
                        SheetName = "إيصال",
                        Metrics = new List<SummaryMetric>
                        {
                            new("المبلغ", ReportValue.FromMoney(data.Amount),
                                SummaryEmphasis.Total),
                            new("بالحروف", ReportValue.FromText(amountWords + " فقط لا غير"))
                        }
                    },
                    new TableSection
                    {
                        Title = "بيانات الإيصال",
                        SheetName = "إيصال",
                        Columns = new List<ReportColumn>
                        {
                            new("field", "البند", ReportValueKind.Text, 20),
                            new("value", "البيان", ReportValueKind.Text, 44, ReportAlignment.Right)
                        },
                        Rows = rows
                    },
                    new TextSection
                    {
                        Title = "التوقيع والختم",
                        SheetName = "إيصال",
                        Paragraphs = new List<string>
                        {
                            labels.SignatureLabel +
                                ": ..............................",
                            "ختم المكتب: ..............................",
                            copyLabel + " — يُحتفظ بهذا الإيصال لإثبات الحركة المذكورة أعلاه."
                        }
                    }
                }
            };
            document.ThrowIfInvalid();
            return document;
        }

        internal static IEnumerable<string> OfficeContactLines(ReceiptData data)
        {
            if (!string.IsNullOrWhiteSpace(data.OfficeActivity))
                yield return data.OfficeActivity.Trim();
            if (!string.IsNullOrWhiteSpace(data.OfficeAddress))
                yield return "العنوان: " + data.OfficeAddress.Trim();
            var phones = new List<string>();
            if (!string.IsNullOrWhiteSpace(data.OfficePhone))
                phones.Add("هاتف: " + data.OfficePhone.Trim());
            if (!string.IsNullOrWhiteSpace(data.OfficeWhatsApp))
                phones.Add("واتساب: " + data.OfficeWhatsApp.Trim());
            if (phones.Count > 0)
                yield return string.Join(" — ", phones);
            if (!string.IsNullOrWhiteSpace(data.OfficeWebsite))
                yield return "الموقع: " + data.OfficeWebsite.Trim();
            if (!string.IsNullOrWhiteSpace(data.OfficeEmail))
                yield return "البريد: " + data.OfficeEmail.Trim();
        }

        private static ReportRow Field(string label, string value)
            => ReportRow.Data(ReportValue.FromText(label), ReportValue.FromText(value));

        private static string OrMissing(string? value)
            => string.IsNullOrWhiteSpace(value) ? "غير مسجل" : value.Trim();
    }

    /// <summary>
    /// طباعة الإيصال أو حفظه من نفس المستند: طباعة PDF على الطابعة
    /// الافتراضية، أو حفظ PDF/HTML بحوار النواة. لا مسار طباعة منفصل.
    /// </summary>
    public static class ReceiptPrintHelper
    {
        /// <summary>
        /// تعبئة واتساب/موقع المكتب من الإعدادات إن لم يمررهما
        /// المستدعي؛ فارغ في الإعدادات يبقى فارغًا فلا يظهر سطر
        /// تواصل إضافي ولا يتغير شكل الإيصال المعتمد.
        /// </summary>
        internal static ReceiptData WithOfficeContact(
            ReceiptData data, string? whatsApp, string? website)
            => data with
            {
                OfficeWhatsApp = string.IsNullOrWhiteSpace(data.OfficeWhatsApp)
                    && !string.IsNullOrWhiteSpace(whatsApp)
                    ? whatsApp.Trim() : data.OfficeWhatsApp,
                OfficeWebsite = string.IsNullOrWhiteSpace(data.OfficeWebsite)
                    && !string.IsNullOrWhiteSpace(website)
                    ? website.Trim() : data.OfficeWebsite
            };

        public static async Task PrintOrSaveAsync(ReceiptData data, Window? owner)
        {
            var settings = SettingsManager.CurrentSettings;
            data = WithOfficeContact(data,
                settings?.OfficeWhatsApp, settings?.OfficeWebsite);
            var document = ReceiptDocumentBuilder.Build(data);
            var choice = MessageBox.Show(
                "نعم: طباعة الإيصال على الطابعة الافتراضية.\n" +
                "لا: حفظ نسخة PDF أو HTML.\n" +
                "إلغاء: لا شيء.",
                document.Header.Title,
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
            if (choice == MessageBoxResult.Cancel)
                return;

            // طباعة الإيصال المباشرة تكتب PDF مؤقتًا خارج ExportService
            // فحارسها هنا قبل أي كتابة (الحفظ يمر بحارس حوار التصدير)
            if (choice == MessageBoxResult.Yes
                && !PermissionService.RequireOrWarn(AppPermission.Print, owner))
                return;

            // سياق تسجيل الإيصال: الطرف ورقم الإيصال مرجعًا وتاريخه
            // فترةً — من بيانات الإيصال نفسها، لا شيء مخترع.
            var auditContext = new ExportAuditContext(
                choice == MessageBoxResult.No
                    ? ExportAuditAction.ReceiptSave
                    : ExportAuditAction.ReceiptPrint,
                document.Header.ReportType,
                document.Header.Title,
                entityName: data.PartyName.Trim(),
                entityCode: string.IsNullOrWhiteSpace(data.PartyCode)
                    ? null : data.PartyCode.Trim(),
                periodText: data.Date.ToString(ReportTheme.DateFormat,
                    CultureInfo.InvariantCulture),
                reference: string.IsNullOrWhiteSpace(data.ReceiptNumber)
                    ? null : data.ReceiptNumber.Trim());

            var service = new ExportService();
            if (choice == MessageBoxResult.No)
            {
                await service.ShowSaveDialogAndExportAsync(document,
                    new[] { ExportFormat.Pdf, ExportFormat.Html }, owner,
                    auditContext: auditContext);
                return;
            }

            string printDir = Path.Combine(Path.GetTempPath(), "TRIPLE.A", "Print");
            Directory.CreateDirectory(printDir);
            string tempPath = Path.Combine(printDir,
                service.BuildFileName(document, ExportFormat.Pdf));
            try
            {
                await Task.Run(() =>
                {
                    using var stream = File.Create(tempPath);
                    ReceiptPdfWriter.Write(data, stream);
                });
            }
            catch (Exception ex)
            {
                // فشل إنشاء ملف الطباعة محاولة طباعة إيصال فاشلة تُسجَّل.
                ExportAuditRecorder.TryRecord(auditContext,
                    ExportAuditOutcome.Failure, "Pdf", "الطابعة الافتراضية",
                    copies: 1, error: ex.Message);
                MessageBox.Show($"تعذر إنشاء ملف طباعة الإيصال: {ex.Message}",
                    "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            await Task.Run(() => ShellPrintService.PrintFile(tempPath, 1, auditContext));
            MessageBox.Show(
                "أُرسل الإيصال إلى الطابعة الافتراضية عبر التطبيق المقترن بملفات PDF في النظام.\n" +
                $"لم يُحذف الملف المؤقت؛ مكانه:\n{tempPath}\nويمكن حذفه بعد انتهاء الطباعة.",
                "طباعة إيصال", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>
        /// فتح نافذة معاينة/طباعة الإيصال حوارية: معاينة بتصميم
        /// الإيصال المعتمد، وطباعة مباشرة على طابعة مختارة، وحفظ
        /// PDF بكاتب الإيصال A4 نفسه (ملونًا أو رماديًا حسب اختيار
        /// النافذة) أو HTML/Excel من مستند النواة. سياقا التدقيق من
        /// بيانات الإيصال نفسها: ReceiptPrint للطباعة وReceiptSave
        /// للحفظ، بالطرف ورقم الإيصال مرجعًا وتاريخه فترةً.
        /// </summary>
        public static void ShowPrintWindow(ReceiptData data, Window? owner)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (!PermissionService.RequireOrWarn(AppPermission.Print, owner))
                return;
            var settings = SettingsManager.CurrentSettings;
            data = WithOfficeContact(data,
                settings?.OfficeWhatsApp, settings?.OfficeWebsite);
            var document = ReceiptDocumentBuilder.Build(data);

            ExportAuditContext AuditContext(ExportAuditAction action) => new(
                action,
                document.Header.ReportType,
                document.Header.Title,
                entityName: data.PartyName.Trim(),
                entityCode: string.IsNullOrWhiteSpace(data.PartyCode)
                    ? null : data.PartyCode.Trim(),
                periodText: data.Date.ToString(ReportTheme.DateFormat,
                    CultureInfo.InvariantCulture),
                reference: string.IsNullOrWhiteSpace(data.ReceiptNumber)
                    ? null : data.ReceiptNumber.Trim());

            var window = new Views.PrintPreviewWindow(
                document,
                AuditContext(ExportAuditAction.ReceiptPrint),
                AuditContext(ExportAuditAction.ReceiptSave),
                mode => ReceiptFlowDocumentBuilder.Build(data, mode),
                customPdfSave: async (mode, path) =>
                {
                    // كتابة ذرية: مؤقت في نفس المجلد ثم نقل فوق الهدف،
                    // فلا يبقى PDF نصف مكتوب عند أي فشل.
                    var directory = Path.GetDirectoryName(
                        Path.GetFullPath(path))!;
                    var tempPath = Path.Combine(directory,
                        $".{Path.GetFileNameWithoutExtension(path)}." +
                        $"{Guid.NewGuid():N}.tmp");
                    try
                    {
                        await Task.Run(() =>
                        {
                            Directory.CreateDirectory(directory);
                            using var stream = File.Create(tempPath);
                            ReceiptPdfWriter.Write(data, stream,
                                grayscale: mode == PrintColorMode.Grayscale);
                        });
                        File.Move(tempPath, path, overwrite: true);
                    }
                    catch
                    {
                        try
                        {
                            if (File.Exists(tempPath)) File.Delete(tempPath);
                        }
                        catch { /* مؤقت يتيم أفضل من إخفاء الخطأ الأصلي */ }
                        throw;
                    }
                },
                title: document.Header.Title);
            if (owner != null)
                window.Owner = owner;
            window.ShowDialog();
        }
    }

    /// <summary>
    /// إيصال A4 كامل الصفحة للطباعة: برواز مزدوج داخل هامش آمن،
    /// ترويسة مكتب كاملة، عنوان بارز، بيانات طرف وحركة، مبلغ رقمًا
    /// وتفقيطًا في صندوق بارز، متبقٍّ وملاحظات، ومكانا توقيع وختم
    /// مخصصان ومسمّيان، وتذييل ببيانات التواصل. توزيع يملأ الصفحة
    /// بمسافات مدروسة لا محتوى مدمجًا أعلى صفحة فارغة.
    /// </summary>
    public static class ReceiptPdfWriter
    {
        /// <param name="grayscale">طباعة بتدرج رمادي: ألوان الإيصال
        /// وإطاره وترويسته وشعاره رمادية بنفس الإضاءة، والتصميم كما هو.</param>
        public static void Write(ReceiptData data, Stream stream, bool grayscale = false)
        {
            // التحقق نفسه كباني المستند (مبلغ موجب واسم طرف).
            _ = ReceiptDocumentBuilder.Build(data);
            var labels = ReceiptLabelCatalog.For(data.Kind);
            var title = labels.Title;
            var amountText = data.Amount.ToString(ReportTheme.MoneyFormat,
                CultureInfo.InvariantCulture);
            var amountWords =
                ProfessionalContractDocumentBuilder.AmountInWords(data.Amount);
            var contact = ReceiptDocumentBuilder.OfficeContactLines(data).ToList();

            var footerContact = string.Join(" — ",
                new[] { data.OfficeName, data.OfficePhone, data.OfficeWhatsApp, data.OfficeWebsite }
                    .Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()));
            using var builder = new ITextPdfBuilder(stream,
                footerText: footerContact,
                topMargin: 60, pageFrame: true, preserveReceiptLayout: true,
                grayscale: grayscale);

            // الشعار عند الرمادي نسخة رمادية مؤقتة إن نجح التحويل،
            // وإلا الأصلي (الطابعة الأبيض والأسود تدرّجه بنفسها).
            var grayscaleLogo = grayscale
                ? TryCreateGrayscaleLogo(data.LogoPath) : null;
            builder.AddLogo(grayscaleLogo ?? data.LogoPath);
            // ترويسة المكتب كاملة، تبدأ من اليمين.
            builder.AddParagraph(data.OfficeName, 17, bold: true,
                colorHex: ReportTheme.NavyHex, spaceAfter: 2);
            foreach (var line in contact)
                builder.AddParagraph(line, 10, colorHex: ReportTheme.MutedTextHex,
                    spaceAfter: 1);
            builder.AddSpacer(2);

            // عنوان بارز ممركز.
            builder.AddParagraph(title, 20, bold: true,
                colorHex: ReportTheme.NavyHex,
                alignment: iTextSharp.text.Element.ALIGN_CENTER, spaceAfter: 2);
            builder.AddParagraph(labels.CopyLabel, 10,
                colorHex: ReportTheme.MutedTextHex,
                alignment: iTextSharp.text.Element.ALIGN_CENTER, spaceAfter: 8);

            builder.AddTable(
                new[] { "رقم الإيصال", "التاريخ", "تاريخ الإصدار" },
                new List<ITextPdfRow>
                {
                    new(data.ReceiptNumber,
                        data.Date.ToString(ReportTheme.DateFormat, CultureInfo.InvariantCulture),
                        data.IssuedAt.ToString(ReportTheme.DateTimeFormat, CultureInfo.InvariantCulture))
                },
                widths: new float[] { 1, 1, 1 },
                alignments: new[]
                {
                    iTextSharp.text.Element.ALIGN_CENTER,
                    iTextSharp.text.Element.ALIGN_CENTER,
                    iTextSharp.text.Element.ALIGN_CENTER
                },
                fontSize: 10.5f);

            builder.AddSectionTitle(labels.PartySection);
            var partyRows = new List<ITextPdfRow>
            {
                new(labels.PartyLabel, data.PartyName.Trim())
            };
            if (!string.IsNullOrWhiteSpace(data.PartyCode))
                partyRows.Add(new(labels.PartyCodeLabel, data.PartyCode.Trim()));
            if (!string.IsNullOrWhiteSpace(data.PartyPhone))
                partyRows.Add(new("الهاتف", data.PartyPhone.Trim()));
            if (!string.IsNullOrWhiteSpace(data.PartyAddress))
                partyRows.Add(new("العنوان", data.PartyAddress.Trim()));
            builder.AddTable(new[] { "البند", "البيان" }, partyRows,
                widths: new float[] { 1, 2.2f }, fontSize: 10.5f);

            builder.AddHighlightBox(
                $"{amountText} {ReportTheme.CurrencyLabel}",
                amountWords + " فقط لا غير");

            builder.AddSectionTitle("تفاصيل الحركة");
            var detailRows = new List<ITextPdfRow>
            {
                new("وسيلة الدفع", Missing(data.PaymentMethod)),
            };
            if (!string.IsNullOrWhiteSpace(data.AccountName))
                detailRows.Add(new("الحساب", data.AccountName.Trim()));
            detailRows.Add(new("وذلك مقابل", Missing(data.Description)));
            if (!string.IsNullOrWhiteSpace(data.Reference))
                detailRows.Add(new("مرجع مرتبط", data.Reference.Trim()));
            if (!string.IsNullOrWhiteSpace(data.Notes))
                detailRows.Add(new("ملاحظات", data.Notes.Trim()));
            if (data.RemainingAfter.HasValue)
                detailRows.Add(new ITextPdfRow(
                    data.RemainingLabel ?? "الرصيد المتبقي بعد هذه الحركة",
                    data.RemainingAfter.Value.ToString(ReportTheme.MoneyFormat,
                        CultureInfo.InvariantCulture) + " " + ReportTheme.CurrencyLabel)
                { Bold = true, FillHex = ReportTheme.TotalFillHex });
            builder.AddTable(new[] { "البند", "البيان" }, detailRows,
                widths: new float[] { 1, 2.2f }, fontSize: 10.5f);

            builder.AddSpacer(2);
            builder.AddSignatureStampBoxes(
                labels.SignatureLabel,
                "ختم المكتب");
            builder.AddParagraph(
                "يُحتفظ بهذا الإيصال لإثبات الحركة المذكورة أعلاه، ولا يُعتد بأي تعديل عليه بعد الإصدار.",
                9.5f, colorHex: ReportTheme.MutedTextHex, spaceAfter: 2);
            builder.Finish();
            if (grayscaleLogo != null)
            {
                try { File.Delete(grayscaleLogo); }
                catch { /* مؤقت في مجلد النظام؛ بقاؤه لا يضر */ }
            }
        }

        /// <summary>
        /// نسخة PNG رمادية مؤقتة من الشعار بنفس الإضاءة المدركة
        /// (System.Drawing عبر Microsoft.Windows.Compatibility،
        /// الشفافية محفوظة). أي فشل (ملف تالف/صيغة غريبة) يرجع
        /// null فيُستخدم الشعار الأصلي ولا تسقط الطباعة.
        /// </summary>
        private static string? TryCreateGrayscaleLogo(string? logoPath)
        {
            if (string.IsNullOrWhiteSpace(logoPath) || !File.Exists(logoPath))
                return null;
            try
            {
                // البرنامج Windows فقط (net8.0-windows)؛ System.Drawing
                // متاح عبر Microsoft.Windows.Compatibility.
#pragma warning disable CA1416
                using var source = System.Drawing.Image.FromFile(logoPath);
                using var gray = new System.Drawing.Bitmap(source.Width, source.Height,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var graphics = System.Drawing.Graphics.FromImage(gray))
                using (var attributes = new System.Drawing.Imaging.ImageAttributes())
                {
                    attributes.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix(new[]
                    {
                        new[] { 0.299f, 0.299f, 0.299f, 0f, 0f },
                        new[] { 0.587f, 0.587f, 0.587f, 0f, 0f },
                        new[] { 0.114f, 0.114f, 0.114f, 0f, 0f },
                        new[] { 0f, 0f, 0f, 1f, 0f },
                        new[] { 0f, 0f, 0f, 0f, 1f }
                    }));
                    graphics.DrawImage(source,
                        new System.Drawing.Rectangle(0, 0, gray.Width, gray.Height),
                        0, 0, source.Width, source.Height,
                        System.Drawing.GraphicsUnit.Pixel, attributes);
                }
                var tempPath = Path.Combine(Path.GetTempPath(),
                    $"triplea-logo-gray-{Guid.NewGuid():N}.png");
                gray.Save(tempPath, System.Drawing.Imaging.ImageFormat.Png);
                return tempPath;
#pragma warning restore CA1416
            }
            catch
            {
                return null;
            }
        }

        private static string Missing(string? value)
            => string.IsNullOrWhiteSpace(value) ? "غير مسجل" : value.Trim();
    }
}
