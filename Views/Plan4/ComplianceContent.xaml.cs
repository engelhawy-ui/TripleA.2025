using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Eta;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Tax;

namespace SimpleAccountingAppNew.Views.Plan4
{
    /// <summary>
    /// صفحة امتثال ETA والضرائب (خطة 4) — عربية RTL مربوطة
    /// مباشرة بمنطق Services/Plan4/Eta وServices/Plan4/Tax:
    /// دورة حياة المستند، سجل عدم تكرار الإرسال، سقف
    /// الإشعارات الدائنة التراكمي، الأكواد الضريبية المؤرخة،
    /// حساب المستند، وتقرير الفترة، وتحويل فواتير الشراء
    /// القائمة إلى مسودات ETA عبر EtaInvoiceAdapter (موجة 5:
    /// مسودات فقط، بلا مشترك حدث جديد).
    ///
    /// تنبيه صريح: لا إرسال فعلي إلى منظومة ETA هنا إطلاقًا،
    /// ولا توقيع إلكتروني، ولا اتصال شبكي. الصفحة تسجّل فقط
    /// مراجع ونتائج حدثت خارج البرنامج، لكن التسجيل نفسه
    /// دائم: مستندات ETA وانتقالاتها وإيصالات عدم تكرارها
    /// في كيانات Plan4 (Plan4EtaDocumentEntity/
    /// Plan4EtaDocumentTransitionEntity/
    /// Plan4EtaSubmissionReceiptEntity) عبر Set&lt;T&gt;،
    /// وتُحمَّل عند فتح الصفحة. أسطر ضريبة الفترة تُشتق من
    /// فواتير الشراء وحركات العملاء القائمة بكود يدخله
    /// المستخدم. مهمتا 27 و30: الأكواد الضريبية بنسبها
    /// المدخلة وأسطر الفترة اليدوية محفوظة دائمًا في
    /// جدول AppMetaEntries القائم عبر Plan4MetaJsonStore
    /// (لا كيان ضريبي مخصص بعد) وتُحمَّل عند فتح الصفحة
    /// فتبقى بعد إغلاقها؛ الأسطر المشتقة وحدها تُعاد
    /// اشتقاقها من مصدرها ولا تُحفظ نسخة منها. لا نسبة
    /// قانونية أو افتراضية في أي مسار. CompanyId=1 نطاق
    /// المكتب الوحيد.
    /// </summary>
    public partial class ComplianceContent : UserControl
    {
        private readonly EtaDocumentLifecycleService _lifecycle =
            new EtaDocumentLifecycleService();
        private readonly EtaSubmissionLedger _ledger =
            new EtaSubmissionLedger();
        private readonly EtaCreditNoteRegistry _creditRegistry =
            new EtaCreditNoteRegistry();
        private readonly List<EtaDocument> _documents =
            new List<EtaDocument>();
        private readonly List<EtaInvoiceDraft> _adapterDrafts =
            new List<EtaInvoiceDraft>();
        private readonly List<DatedTaxCode> _taxCodes =
            new List<DatedTaxCode>();
        private readonly List<TaxPeriodEntry> _entries =
            new List<TaxPeriodEntry>();
        private int _entryCounter;
        private readonly Dictionary<Guid, Guid>
            _entityIdByDocumentId = new();
        private readonly Dictionary<Guid, Guid>
            _documentIdByEntityId = new();
        private readonly HashSet<Guid> _adapterDocumentIds =
            new();
        private bool _loadingReal;

        /// <summary>نطاق المكتب الوحيد الحالي في كيانات Plan4.</summary>
        public const long Plan4CompanyId = 1;

        /// <summary>مصنع سياق قابل للحقن؛ الافتراضي المصنع الموحد.</summary>
        public Func<AppDbContext>? ContextFactory { get; set; }

        private AppDbContext CreateContext() =>
            ContextFactory?.Invoke()
            ?? AppDbContextFactory.Default.CreateDbContext();

        public ComplianceContent()
        {
            InitializeComponent();
            EtaKindCombo.ItemsSource = new[]
            {
                "فاتورة", "إشعار دائن", "إشعار مدين"
            };
            EtaKindCombo.SelectedIndex = 0;
            TaxKindCombo.ItemsSource = new[]
            {
                "ضريبة قيمة مضافة", "خصم من المنبع"
            };
            TaxKindCombo.SelectedIndex = 0;
            EntryDirectionCombo.ItemsSource = new[]
            {
                "قيمة مضافة — مخرجات",
                "قيمة مضافة — مدخلات",
                "خصم من المنبع"
            };
            EntryDirectionCombo.SelectedIndex = 0;
            var today = DateTime.Today;
            TaxFromPicker.SelectedDate =
                new DateTime(today.Year, 1, 1);
            CalcDatePicker.SelectedDate = today;
            EntryDatePicker.SelectedDate = today;
            ReportFromPicker.SelectedDate =
                new DateTime(today.Year, today.Month, 1);
            ReportToPicker.SelectedDate = today;
            RefreshDocuments();
            RefreshTaxCodes();
            RefreshEntries();
            EtaStatusText.Text =
                "جارٍ تحميل مستندات ETA المحفوظة من قاعدة "
                + "البرنامج…";
            Loaded += async (_, _) =>
            {
                await LoadFromDatabaseAsync();
                LoadTaxSection();
                LoadSavedTaxGlSnapshot();
            };
        }

        /// <summary>
        /// مسودات ETA المحوّلة من فواتير شراء قائمة في جلسة
        /// الصفحة الحالية فقط: غير موقعة وغير مرسلة دائمًا،
        /// ولا تدخل قائمة مستندات دورة الحياة فلا تصلها أزرار
        /// تسجيل التوقيع/الإرسال؛ للمراجعة والمطابقة الداخلية
        /// (المورد هو المصدّر وإرسال فاتورته مسؤوليته).
        /// </summary>
        public IReadOnlyList<EtaInvoiceDraft> AdapterDrafts =>
            _adapterDrafts.AsReadOnly();

        // ---------- صفوف العرض ----------

        public sealed record EtaDocumentRow(
            Guid DocumentId,
            string InternalId,
            string KindText,
            decimal TotalAmount,
            string StatusText,
            int Version,
            int SubmissionAttempts,
            string OutcomeText,
            string Label);

        public sealed record TaxCodeRow(
            int Index,
            string Code,
            string Name,
            string KindText,
            decimal RatePercent,
            string EffectiveText,
            string SourceReference);

        public sealed record TaxEntryRow(
            string Id,
            string DateText,
            string DirectionText,
            string TaxCode,
            decimal BaseAmount,
            string RecoverableText,
            string CounterpartyName,
            string Reference);

        public sealed record TaxGroupRow(
            string DirectionText,
            string Code,
            string CodeName,
            decimal RatePercent,
            string EffectiveText,
            int EntryCount,
            decimal BaseTotal,
            decimal TaxTotal);

        // ---------- مستندات ETA ----------

        private void CreateDraft_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string internalId = EtaInternalIdBox.Text.Trim();
                if (_documents.Any(d =>
                        d.InternalId == internalId))
                    throw new InvalidOperationException(
                        $"مستند برقم داخلي «{internalId}» مسجل "
                        + "أصلًا في قاعدة البرنامج؛ لن تُنشأ "
                        + "مسودة ثانية له.");
                var document = _lifecycle.CreateDraft(
                    internalId,
                    SelectedKind(),
                    ParseDecimal(EtaTotalBox.Text, "إجمالي المستند"),
                    EtaPayloadHashBox.Text);
                _documents.Add(document);
                if (!PersistDocument(document,
                        EtaDocumentStatus.Draft,
                        "إنشاء مسودة", out var persistError))
                {
                    _documents.Remove(document);
                    RefreshDocuments();
                    EtaStatusText.Text =
                        "لم تُحفظ المسودة دائمًا فلم تُسجَّل: "
                        + persistError;
                    return;
                }
                RefreshDocuments(document.Id);
                EtaStatusText.Text =
                    $"أُنشئت وحُفظت مسودة «{document.InternalId}» " +
                    $"({KindText(document.Kind)}) بإجمالي " +
                    $"{Money(document.TotalAmount)} جنيه. " +
                    "لم تُوقَّع ولم تُرسَل — التسجيل التالي بمرجع خارجي فقط.";
            }
            catch (Exception ex)
            {
                EtaStatusText.Text = ex.Message;
            }
        }

        // ---------- محول فواتير الشراء إلى مسودات ETA ----------
        // مسودات فقط: لا توقيع ولا إرسال ولا سجل عدم تكرار
        // ولا قاعدة بيانات، وبلا مشترك حدث جديد في هذه
        // الموجة؛ الاستدعاء برمجيًا بخيارات مؤكدة كاملة
        // (أكواد أصناف ونسب وعناوين مقسّمة) فلا يُخترع شيء.

        /// <summary>
        /// تحويل فاتورة شراء قائمة واحدة إلى مسودة ETA وتسجيلها
        /// في جلسة الصفحة للمراجعة. عند أخطاء التحويل تُعرض كلها
        /// في نص الحالة ويُرجع null بلا أي مسودة جزئية، وتكرار
        /// نفس الفاتورة أو الرقم الداخلي في الجلسة يُرفض صراحة.
        /// </summary>
        public EtaInvoiceDraft? ConvertPurchaseInvoiceToEtaDraft(
            PurchaseInvoice invoice,
            EtaInvoiceAdapterOptions options)
        {
            if (invoice == null)
                throw new ArgumentNullException(nameof(invoice));
            if (options == null)
                throw new ArgumentNullException(nameof(options));

            string internalId = NullIfBlank(options.InternalId)
                ?? "PI-" + invoice.ID.ToString(
                    CultureInfo.InvariantCulture);
            if ((invoice.ID > 0 && _adapterDrafts.Any(
                    d => d.SourceInvoiceId == invoice.ID))
                || _adapterDrafts.Any(
                    d => d.InternalId == internalId)
                || _documents.Any(d => d.InternalId == internalId))
            {
                string message =
                    $"مسودة برقم داخلي «{internalId}» أو لفاتورة " +
                    "الشراء نفسها مسجلة أصلًا في جلسة الصفحة؛ " +
                    "لن تُنشأ مسودة ثانية لها.";
                EtaStatusText.Text = message;
                throw new InvalidOperationException(message);
            }

            var result = EtaInvoiceAdapter.Convert(invoice, options);
            if (!result.Success)
            {
                EtaStatusText.Text =
                    "لم تُنشأ أي مسودة؛ أخطاء التحويل: "
                    + string.Join(" ",
                        result.Errors.Select(e => e.Message));
                return null;
            }

            var draft = result.Draft!;
            RegisterAdapterDraft(draft);
            EtaStatusText.Text = AdapterDraftText(draft);
            return draft;
        }

        /// <summary>
        /// تحويل دفعة فواتير شراء قائمة إلى مسودات ETA بترتيبها:
        /// فشل فاتورة لا يوقف الباقي، ومسودة مكررة ضد ما سُجّل
        /// أصلًا في الجلسة تُتخطى تسجيلًا وتُحسب في نص الحالة،
        /// وتُرجع نتائج المحول كما هي لكل فاتورة.
        /// </summary>
        public IReadOnlyList<EtaInvoiceAdapterResult>
            ConvertPurchaseInvoicesToEtaDrafts(
                IEnumerable<(PurchaseInvoice Invoice,
                    EtaInvoiceAdapterOptions Options)> batch)
        {
            if (batch == null)
                throw new ArgumentNullException(nameof(batch));

            var results = EtaInvoiceAdapter.ConvertMany(batch);
            int registered = 0;
            int skippedDuplicates = 0;
            var errors = new List<string>();
            foreach (var result in results)
            {
                if (!result.Success)
                {
                    errors.AddRange(
                        result.Errors.Select(e => e.Message));
                    continue;
                }
                var draft = result.Draft!;
                if (_adapterDrafts.Any(d =>
                        d.SourceInvoiceId == draft.SourceInvoiceId
                        || d.InternalId == draft.InternalId)
                    || _documents.Any(
                        d => d.InternalId == draft.InternalId))
                {
                    skippedDuplicates++;
                    continue;
                }
                RegisterAdapterDraft(draft);
                registered++;
            }

            EtaStatusText.Text =
                "تحويل دفعة فواتير شراء إلى مسودات ETA: سُجّلت " +
                $"{registered} مسودة غير موقعة وغير مرسلة" +
                (skippedDuplicates > 0
                    ? $"، وتُخطّيت {skippedDuplicates} مكررة " +
                      "مسجلة أصلًا في الجلسة"
                    : "") +
                (errors.Count > 0
                    ? ". أخطاء لم تُنشئ مسودات: "
                      + string.Join(" ", errors)
                    : ".");
            return results;
        }

        private void RegisterAdapterDraft(EtaInvoiceDraft draft)
        {
            // حارس المسودات فقط: لا يُسجَّل إلا مستند بحالة
            // مسودة غير موقع وغير مرسل، ولا يُلمس سجل عدم
            // تكرار الإرسال إطلاقًا في هذا المسار.
            if (draft.IsSigned || draft.IsSubmitted
                || draft.Document.Status != EtaDocumentStatus.Draft)
                throw new InvalidOperationException(
                    "المحول أعاد مستندًا ليس مسودة غير موقعة " +
                    "وغير مرسلة؛ رُفض تسجيله في الصفحة.");
            _adapterDrafts.Add(draft);
            _documents.Add(draft.Document);
            _adapterDocumentIds.Add(draft.Document.Id);
            if (!PersistDocument(draft.Document,
                    EtaDocumentStatus.Draft,
                    "مسودة محوّلة من فاتورة شراء قائمة",
                    out var persistError,
                    sourceInvoiceRef:
                        "PurchaseInvoice:"
                        + draft.SourceInvoiceId.ToString(
                            CultureInfo.InvariantCulture)))
            {
                _adapterDrafts.Remove(draft);
                _documents.Remove(draft.Document);
                _adapterDocumentIds.Remove(draft.Document.Id);
                RefreshDocuments();
                string message =
                    "لم تُحفظ مسودة ETA المحوّلة دائمًا فلم "
                    + "تُسجَّل: " + persistError;
                EtaStatusText.Text = message;
                throw new InvalidOperationException(message);
            }
            RefreshDocuments(draft.Document.Id);
        }

        private string AdapterDraftText(EtaInvoiceDraft draft) =>
            $"أُنشئت مسودة ETA «{draft.InternalId}» من فاتورة " +
            $"الشراء «{draft.SourceInvoiceNumber}» بإجمالي " +
            $"{Money(draft.Document.TotalAmount)} جنيه وبصمة " +
            $"حمولة {draft.Document.PayloadHash}. {draft.Warning} " +
            "المورد هو المصدّر والمكتب مستقبِل؛ المسودة " +
            "للمراجعة والمطابقة الداخلية فقط، وحُفظت مسودة " +
            "دائمة، ولم تُوقَّع ولم تُرسَل ولا تدخل أزرار " +
            "دورة الحياة.";

        private void MarkSigned_Click(object sender, RoutedEventArgs e) =>
            ApplyLifecycle(
                doc => _lifecycle.MarkSigned(doc, EtaReferenceBox.Text),
                "سُجّل مرجع التوقيع الخارجي؛ لم يحدث توقيع داخل البرنامج.");

        private void MarkSubmitted_Click(object sender, RoutedEventArgs e)
        {
            var document = SelectedDocument();
            if (document == null)
            {
                EtaStatusText.Text = "اختر مستندًا من الجدول أولًا.";
                return;
            }
            // انتقال غير مشروع يُرفض من دورة الحياة قبل لمس
            // سجل عدم التكرار، حتى لا يُحجز مفتاح بلا إرسال.
            if (document.Status != EtaDocumentStatus.Signed
                && document.Status != EtaDocumentStatus.Submitted)
            {
                var refused = _lifecycle.MarkSubmitted(
                    document, EtaReferenceBox.Text, "غير مستخدم");
                EtaStatusText.Text = refused.ErrorMessage ?? "";
                RefreshDocuments(document.Id);
                return;
            }

            string key = EtaSubmissionLedger.DeriveKey(
                document.InternalId, document.PayloadHash);
            var begin = _ledger.TryBegin(
                key, document.InternalId, document.PayloadHash);
            if (begin.IsConflict)
            {
                EtaStatusText.Text = begin.ErrorMessage ?? "";
                return;
            }

            var result = _lifecycle.MarkSubmitted(
                document, EtaReferenceBox.Text, key);
            if (!result.Success)
            {
                EtaStatusText.Text = result.ErrorMessage ?? "";
                RefreshDocuments(document.Id);
                return;
            }
            if (!PersistDocument(document,
                    EtaDocumentStatus.Signed,
                    "تسجيل إرسال خارجي", out var persistError)
                || !PersistReceipt(key, document,
                    EtaSubmissionReceiptStatus.Recorded,
                    null, null, out persistError))
            {
                EtaStatusText.Text =
                    "سُجّل الإرسال في الجلسة لكن تعذر حفظه "
                    + "دائمًا؛ أعد تحميل الصفحة قبل أي خطوة "
                    + "أخرى حتى لا يتكرر: " + persistError;
                RefreshDocuments(document.Id);
                return;
            }
            RefreshDocuments(document.Id);
            EtaStatusText.Text = begin.IsReplay
                ? "إعادة لنفس الإرسال المسجل بنفس مفتاح عدم التكرار: " +
                  "لا إرسال ثانٍ ولا محاولة إضافية. " +
                  "تذكير: لم يحدث أي إرسال فعلي من هذه الصفحة."
                : "سُجّل مرجع الإرسال الخارجي بانتظار رد المنظومة، " +
                  "وحُجز مفتاح عدم التكرار حتى لا يُسجَّل إرسال ثانٍ " +
                  "لنفس الحمولة. لم يحدث أي إرسال فعلي من هذه الصفحة.";
        }

        private void MarkAccepted_Click(object sender, RoutedEventArgs e) =>
            ApplyOutcome(
                doc => _lifecycle.MarkAccepted(doc, EtaReferenceBox.Text),
                accepted: true,
                "سُجّل قبول المنظومة بمعرّفها كما أُدخل؛ " +
                "الصفحة لم تتصل بالمنظومة.");

        private void MarkRejected_Click(object sender, RoutedEventArgs e) =>
            ApplyOutcome(
                doc => _lifecycle.MarkRejected(doc, EtaReferenceBox.Text),
                accepted: false,
                "سُجّل رفض المنظومة وسببه؛ يمكن إعادة فتح المستند " +
                "للتصحيح ثم تسجيل توقيع وإرسال جديدين.");

        private void Reopen_Click(object sender, RoutedEventArgs e) =>
            ApplyLifecycle(
                doc => _lifecycle.ReopenForCorrection(doc),
                "أُعيد فتح المستند مسودةً للتصحيح وزاد إصداره؛ " +
                "حدّث بصمة الحمولة والإجمالي قبل تسجيل توقيع جديد.");

        private void UpdateDraft_Click(object sender, RoutedEventArgs e)
        {
            var document = SelectedDocument();
            if (document == null)
            {
                EtaStatusText.Text = "اختر مسودة من الجدول أولًا.";
                return;
            }
            try
            {
                var result = _lifecycle.UpdateDraftPayload(
                    document,
                    EtaPayloadHashBox.Text,
                    ParseDecimal(EtaTotalBox.Text, "إجمالي المستند"));
                if (result.Success
                    && !PersistDocument(document,
                        EtaDocumentStatus.Draft,
                        "تحديث حمولة مسودة",
                        out var persistError))
                {
                    EtaStatusText.Text =
                        "حُدّثت المسودة في الجلسة لكن تعذر "
                        + "حفظها دائمًا؛ أعد التحميل: "
                        + persistError;
                    RefreshDocuments(document.Id);
                    return;
                }
                EtaStatusText.Text = result.Success
                    ? "حُدّثت وحُفظت حمولة المسودة وإجماليها؛ بصمة جديدة " +
                      "تعني مفتاح عدم تكرار جديدًا عند تسجيل الإرسال."
                    : result.ErrorMessage ?? "";
                RefreshDocuments(document.Id);
            }
            catch (Exception ex)
            {
                EtaStatusText.Text = ex.Message;
            }
        }

        private void ApplyLifecycle(
            Func<EtaDocument, EtaLifecycleResult> action,
            string successText)
        {
            var document = SelectedDocument();
            if (document == null)
            {
                EtaStatusText.Text = "اختر مستندًا من الجدول أولًا.";
                return;
            }
            var from = document.Status;
            var result = action(document);
            if (result.Success
                && !PersistDocument(document, from,
                    successText, out var persistError))
                successText =
                    "نُفّذ الانتقال في الجلسة لكن تعذر حفظه "
                    + "دائمًا؛ أعد تحميل الصفحة قبل أي خطوة "
                    + "أخرى: " + persistError;
            else if (result.Success)
                successText += " وحُفظ دائمًا في قاعدة البرنامج.";
            EtaStatusText.Text = result.Success
                ? successText
                : result.ErrorMessage ?? "";
            RefreshDocuments(document.Id);
        }

        private void ApplyOutcome(
            Func<EtaDocument, EtaLifecycleResult> action,
            bool accepted,
            string successText)
        {
            var document = SelectedDocument();
            if (document == null)
            {
                EtaStatusText.Text = "اختر مستندًا من الجدول أولًا.";
                return;
            }
            string? key = document.SubmissionIdempotencyKey;
            var from = document.Status;
            var result = action(document);
            if (result.Success)
            {
                bool persisted = PersistDocument(
                    document, from, successText,
                    out var persistError);
                if (persisted && key != null)
                    persisted = PersistReceipt(key, document,
                        accepted
                            ? EtaSubmissionReceiptStatus.Accepted
                            : EtaSubmissionReceiptStatus.Rejected,
                        accepted ? EtaReferenceBox.Text.Trim()
                            : null,
                        accepted ? null
                            : EtaReferenceBox.Text.Trim(),
                        out persistError);
                if (!persisted)
                    successText =
                        "سُجّلت النتيجة في الجلسة لكن تعذر "
                        + "حفظها دائمًا؛ أعد تحميل الصفحة: "
                        + persistError;
                else
                    successText +=
                        " وحُفظت دائمًا في قاعدة البرنامج.";
            }
            if (result.Success && key != null)
            {
                // إغلاق إيصال سجل عدم التكرار بنفس النتيجة؛
                // تعارضه يُعرض ولا يُبتلع صامتًا.
                var completed = _ledger.Complete(
                    key, accepted, EtaReferenceBox.Text);
                if (!completed.Success)
                    successText += " تنبيه سجل عدم التكرار: "
                        + completed.ErrorMessage;
            }
            EtaStatusText.Text = result.Success
                ? successText
                : result.ErrorMessage ?? "";
            RefreshDocuments(document.Id);
        }

        private EtaDocument? SelectedDocument()
        {
            if (EtaDocumentsGrid.SelectedItem is not EtaDocumentRow row)
                return null;
            if (_adapterDocumentIds.Contains(row.DocumentId))
            {
                EtaStatusText.Text =
                    "المحدد مسودة محوّلة من فاتورة شراء "
                    + "للمراجعة فقط؛ لا تدخلها أزرار دورة "
                    + "الحياة لأن المورد هو المصدّر.";
                return null;
            }
            return _documents.FirstOrDefault(d => d.Id == row.DocumentId);
        }

        private void RefreshDocuments(Guid? selectId = null)
        {
            // مسودات المحول تظهر في الجدول للمراجعة فقط؛
            // بحثا SelectedDocument/DocumentById في _documents
            // وحدهما، فلا تصلها أزرار دورة الحياة ولا الإشعارات.
            var rows = _documents
                .Select(d => new EtaDocumentRow(
                d.Id,
                d.InternalId,
                KindText(d.Kind),
                d.TotalAmount,
                EtaDocumentLifecycleService.ArabicStatus(d.Status),
                d.Version,
                d.SubmissionAttempts,
                d.EtaUuid ?? d.RejectionReason ?? "—",
                $"{d.InternalId} — {KindText(d.Kind)} — " +
                $"{EtaDocumentLifecycleService.ArabicStatus(d.Status)} — " +
                $"{Money(d.TotalAmount)} جنيه")).ToList();
            EtaDocumentsGrid.ItemsSource = rows;
            if (selectId.HasValue)
                EtaDocumentsGrid.SelectedItem =
                    rows.FirstOrDefault(r => r.DocumentId == selectId.Value);
            // حفظ اختيار قائمتي الإشعارات عبر التحديث حتى لا
            // يضيع اختيار المستخدم بعد كل تسجيل.
            Guid? keepOriginal =
                CreditOriginalCombo.SelectedValue as Guid?;
            Guid? keepCreditNote =
                CreditNoteCombo.SelectedValue as Guid?;
            CreditOriginalCombo.ItemsSource = rows;
            CreditNoteCombo.ItemsSource = rows;
            CreditOriginalCombo.SelectedValue = keepOriginal;
            CreditNoteCombo.SelectedValue = keepCreditNote;
        }

        // ---------- الإشعارات الدائنة ----------

        private void RegisterCredit_Click(object sender, RoutedEventArgs e)
        {
            var original = DocumentById(
                CreditOriginalCombo.SelectedValue as Guid?);
            var creditNote = DocumentById(
                CreditNoteCombo.SelectedValue as Guid?);
            if (original == null || creditNote == null)
            {
                CreditStatusText.Text =
                    "اختر الفاتورة الأصلية والإشعار الدائن من القائمتين.";
                return;
            }
            var result = _creditRegistry.Register(original, creditNote);
            if (result.Success
                && !PersistCreditLink(original, creditNote,
                    out var persistError))
            {
                CreditStatusText.Text =
                    "رُبط الإشعار في الجلسة لكن تعذر حفظ "
                    + "الربط دائمًا؛ أعد تحميل الصفحة: "
                    + persistError;
                RefreshDocuments(creditNote.Id);
                return;
            }
            CreditStatusText.Text = result.Success
                ? $"سُجّل الإشعار الدائن «{creditNote.InternalId}» ضد " +
                  $"الفاتورة «{original.InternalId}». مجموع الإشعارات " +
                  $"الفعّالة {Money(_creditRegistry.ActiveCreditTotal(original))} " +
                  $"جنيه، والمتبقي من السقف " +
                  $"{Money(_creditRegistry.RemainingCredit(original))} جنيه " +
                  $"من إجمالي {Money(original.TotalAmount)} جنيه."
                : result.ErrorMessage ?? "";
            RefreshDocuments(creditNote.Id);
        }

        private EtaDocument? DocumentById(Guid? id) =>
            id.HasValue
                && !_adapterDocumentIds.Contains(id.Value)
                ? _documents.FirstOrDefault(d => d.Id == id.Value)
                : null;


        // ---------- الربط الحقيقي: تحميل وحفظ دائم ----------

        private async void ReloadCompliance_Click(
            object sender, RoutedEventArgs e) =>
            await LoadFromDatabaseAsync();

        /// <summary>
        /// تحميل مستندات ETA المحفوظة وانتقالاتها وإيصالات
        /// عدم تكرارها من AppDbContext وإعادة بناء دورة
        /// الحياة والسجل وسقف الإشعارات منها. الفشل حالة
        /// فارغة صادقة بسبب ظاهر. يرجع false عند الفشل.
        /// </summary>
        public async Task<bool> LoadFromDatabaseAsync(
            CancellationToken cancellationToken = default)
        {
            if (_loadingReal) return false;
            _loadingReal = true;
            try
            {
                List<Plan4EtaDocumentEntity> entities;
                List<Plan4EtaSubmissionReceiptEntity> receipts;
                int purchaseInvoiceCount;
                int clientMovementCount;
                await using (var db = CreateContext())
                {
                    entities = await db
                        .Set<Plan4EtaDocumentEntity>()
                        .AsNoTracking()
                        .Where(d => d.CompanyId == Plan4CompanyId)
                        .Include(d => d.Transitions)
                        .OrderBy(d => d.CreatedAtUtc)
                        .ToListAsync(cancellationToken);
                    receipts = await db
                        .Set<Plan4EtaSubmissionReceiptEntity>()
                        .AsNoTracking()
                        .Where(r => r.CompanyId == Plan4CompanyId)
                        .OrderBy(r => r.RecordedAtUtc)
                        .ToListAsync(cancellationToken);
                    purchaseInvoiceCount = await db
                        .PurchaseInvoices.AsNoTracking()
                        .CountAsync(cancellationToken);
                    clientMovementCount = await db.Transactions
                        .AsNoTracking()
                        .CountAsync(t => t.ClientId != null
                            && t.Amount > 0
                            && (t.Type
                                    == TransactionType.CustomerPayment
                                || t.Type
                                    == TransactionType.Income),
                            cancellationToken);
                }

                _documents.Clear();
                _adapterDrafts.Clear();
                _adapterDocumentIds.Clear();
                _entityIdByDocumentId.Clear();
                _documentIdByEntityId.Clear();
                var notes = new List<string>();
                foreach (var entity in entities)
                {
                    var kind = Enum.IsDefined(
                            typeof(EtaDocumentKind), entity.Kind)
                        ? (EtaDocumentKind)entity.Kind
                        : EtaDocumentKind.Invoice;
                    EtaDocument document;
                    try
                    {
                        document = _lifecycle.CreateDraft(
                            entity.InternalId, kind,
                            entity.TotalAmount,
                            entity.PayloadHash);
                    }
                    catch (Exception ex)
                    {
                        notes.Add($"مستند «{entity.InternalId}» "
                            + "لم يُعرض لفساد مدخلاته المحفوظة: "
                            + ex.Message);
                        continue;
                    }
                    document.Status = Enum.IsDefined(
                            typeof(EtaDocumentStatus),
                            entity.Status)
                        ? (EtaDocumentStatus)entity.Status
                        : EtaDocumentStatus.Draft;
                    document.Version = Math.Max(1, entity.Version);
                    document.SignatureReference =
                        entity.SignatureReference;
                    document.SubmissionReference =
                        entity.SubmissionReference;
                    document.SubmissionIdempotencyKey =
                        entity.SubmissionIdempotencyKey;
                    document.EtaUuid = entity.EtaUuid;
                    document.RejectionReason =
                        entity.RejectionReason;
                    document.SubmissionAttempts =
                        entity.SubmissionAttempts;
                    foreach (var transition in entity.Transitions
                                 .OrderBy(t => t.Sequence))
                        document.AddHistory(
                            new EtaTransitionRecord(
                                (EtaDocumentStatus)
                                    transition.FromStatus,
                                (EtaDocumentStatus)
                                    transition.ToStatus,
                                new DateTimeOffset(
                                    DateTime.SpecifyKind(
                                        transition.AtUtc,
                                        DateTimeKind.Utc)),
                                transition.Note));
                    _documents.Add(document);
                    _entityIdByDocumentId[document.Id] = entity.Id;
                    _documentIdByEntityId[entity.Id] = document.Id;
                    if (entity.SourceInvoiceRef?.StartsWith(
                            "PurchaseInvoice:",
                            StringComparison.Ordinal) == true)
                        _adapterDocumentIds.Add(document.Id);
                }
                // إعادة بناء سقف الإشعارات من الربط المحفوظ.
                foreach (var entity in entities.Where(e =>
                             e.OriginalDocumentId.HasValue))
                {
                    if (!_documentIdByEntityId.TryGetValue(
                            entity.Id, out var creditId)
                        || !_documentIdByEntityId.TryGetValue(
                            entity.OriginalDocumentId!.Value,
                            out var originalId))
                        continue;
                    var credit = _documents.FirstOrDefault(
                        d => d.Id == creditId);
                    var original = _documents.FirstOrDefault(
                        d => d.Id == originalId);
                    if (credit == null || original == null)
                        continue;
                    var linked = _creditRegistry.Register(
                        original, credit);
                    if (!linked.Success)
                        notes.Add("ربط إشعار دائن محفوظ لم "
                            + "يُستعد في فحص السقف: "
                            + linked.ErrorMessage);
                }
                // إعادة بناء سجل عدم التكرار من إيصالاته.
                foreach (var receipt in receipts)
                {
                    var begin = _ledger.TryBegin(
                        receipt.IdempotencyKey,
                        receipt.InternalId, receipt.PayloadHash);
                    if (begin.IsConflict)
                    {
                        notes.Add("إيصال عدم تكرار محفوظ "
                            + "متعارض لم يُستعد: "
                            + begin.ErrorMessage);
                        continue;
                    }
                    if (receipt.Status
                        == (int)EtaSubmissionReceiptStatus.Accepted
                        && !string.IsNullOrWhiteSpace(
                            receipt.EtaUuid))
                        _ledger.Complete(receipt.IdempotencyKey,
                            true, receipt.EtaUuid);
                    else if (receipt.Status
                        == (int)EtaSubmissionReceiptStatus.Rejected
                        && !string.IsNullOrWhiteSpace(
                            receipt.RejectionReason))
                        _ledger.Complete(receipt.IdempotencyKey,
                            false, receipt.RejectionReason);
                }

                RefreshDocuments();
                EtaStatusText.Text = _documents.Count == 0
                    ? "لا مستندات ETA محفوظة بعد في قاعدة "
                      + "البرنامج — حالة فارغة صادقة. أنشئ "
                      + "مسودة وستُحفظ دائمًا."
                    : $"حُمّلت {_documents.Count} مستندات ETA "
                      + "محفوظة دائمًا من قاعدة البرنامج "
                      + $"({receipts.Count} إيصال عدم تكرار).";
                StatusText.Text =
                    "بيانات قائمة قابلة للاشتقاق الضريبي: "
                    + $"{purchaseInvoiceCount} فاتورة شراء و"
                    + $"{clientMovementCount} حركة عميل واردة. "
                    + "أدخل كودي المدخلات/المخرجات صراحة ثم "
                    + "اجلب أسطر الفترة؛ لا نسبة تُخترع."
                    + (notes.Count > 0
                        ? " ملاحظات: " + string.Join(" ", notes)
                        : string.Empty);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _documents.Clear();
                _adapterDrafts.Clear();
                _adapterDocumentIds.Clear();
                RefreshDocuments();
                EtaStatusText.Text =
                    "تعذر تحميل مستندات ETA المحفوظة — حالة "
                    + "فارغة صادقة بلا بديل. قد تكون جداول "
                    + "Plan4 غير مرحّلة بعد. السبب: "
                    + ex.Message;
                StatusText.Text = EtaStatusText.Text;
                return false;
            }
            finally
            {
                _loadingReal = false;
            }
        }

        /// <summary>
        /// حفظ مستند وانتقاله دائمًا في كيان Plan4. الحفظ
        /// متزامن صغير على SQLite محلي حتى لا تسبق حالة
        /// الجلسة القاعدة؛ الفشل يرجع بسبب ظاهر للمستدعي.
        /// </summary>
        private bool PersistDocument(
            EtaDocument document, EtaDocumentStatus from,
            string note, out string? error,
            string? sourceInvoiceRef = null)
        {
            error = null;
            try
            {
                using var db = CreateContext();
                Plan4EtaDocumentEntity? entity = null;
                if (_entityIdByDocumentId.TryGetValue(
                        document.Id, out var entityId))
                    entity = db.Set<Plan4EtaDocumentEntity>()
                        .FirstOrDefault(d => d.Id == entityId);
                entity ??= db.Set<Plan4EtaDocumentEntity>()
                    .FirstOrDefault(d =>
                        d.CompanyId == Plan4CompanyId
                        && d.InternalId == document.InternalId);
                var now = DateTime.UtcNow;
                if (entity == null)
                {
                    entity = new Plan4EtaDocumentEntity
                    {
                        Id = Guid.NewGuid(),
                        CompanyId = Plan4CompanyId,
                        InternalId = document.InternalId,
                        CreatedAtUtc = now,
                        RowVersion = 1
                    };
                    db.Set<Plan4EtaDocumentEntity>().Add(entity);
                }
                entity.Kind = (int)document.Kind;
                entity.TotalAmount = document.TotalAmount;
                entity.PayloadHash = document.PayloadHash;
                entity.Status = (int)document.Status;
                entity.Version = document.Version;
                entity.SignatureReference =
                    document.SignatureReference;
                entity.SubmissionReference =
                    document.SubmissionReference;
                entity.SubmissionIdempotencyKey =
                    document.SubmissionIdempotencyKey;
                entity.EtaUuid = document.EtaUuid;
                entity.RejectionReason = document.RejectionReason;
                entity.SubmissionAttempts =
                    document.SubmissionAttempts;
                if (sourceInvoiceRef != null)
                    entity.SourceInvoiceRef = sourceInvoiceRef;
                entity.RowVersion++;
                entity.UpdatedAtUtc = now;
                int sequence = db
                    .Set<Plan4EtaDocumentTransitionEntity>()
                    .Count(t => t.DocumentId == entity.Id) + 1;
                db.Set<Plan4EtaDocumentTransitionEntity>().Add(
                    new Plan4EtaDocumentTransitionEntity
                    {
                        DocumentId = entity.Id,
                        Sequence = sequence,
                        FromStatus = (int)from,
                        ToStatus = (int)document.Status,
                        AtUtc = now,
                        Note = note.Length > 500
                            ? note[..500] : note
                    });
                db.SaveChanges();
                _entityIdByDocumentId[document.Id] = entity.Id;
                _documentIdByEntityId[entity.Id] = document.Id;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private bool PersistReceipt(
            string key, EtaDocument document,
            EtaSubmissionReceiptStatus status,
            string? etaUuid, string? rejectionReason,
            out string? error)
        {
            error = null;
            try
            {
                using var db = CreateContext();
                var receipt = db
                    .Set<Plan4EtaSubmissionReceiptEntity>()
                    .FirstOrDefault(r =>
                        r.CompanyId == Plan4CompanyId
                        && r.IdempotencyKey == key);
                var now = DateTime.UtcNow;
                if (receipt == null)
                {
                    receipt =
                        new Plan4EtaSubmissionReceiptEntity
                        {
                            LocalReceiptId = Guid.NewGuid(),
                            CompanyId = Plan4CompanyId,
                            IdempotencyKey = key,
                            RecordedAtUtc = now
                        };
                    db.Set<Plan4EtaSubmissionReceiptEntity>()
                        .Add(receipt);
                }
                if (_entityIdByDocumentId.TryGetValue(
                        document.Id, out var entityId))
                    receipt.DocumentId = entityId;
                receipt.InternalId = document.InternalId;
                receipt.PayloadHash = document.PayloadHash;
                receipt.Status = (int)status;
                if (etaUuid != null) receipt.EtaUuid = etaUuid;
                if (rejectionReason != null)
                    receipt.RejectionReason = rejectionReason;
                if (status
                    != EtaSubmissionReceiptStatus.Recorded)
                    receipt.CompletedAtUtc = now;
                db.SaveChanges();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private bool PersistCreditLink(
            EtaDocument original, EtaDocument creditNote,
            out string? error)
        {
            error = null;
            try
            {
                if (!_entityIdByDocumentId.TryGetValue(
                        original.Id, out var originalEntityId)
                    || !_entityIdByDocumentId.TryGetValue(
                        creditNote.Id, out var creditEntityId))
                {
                    error = "المستند أو إشعاره غير محفوظ بعد.";
                    return false;
                }
                using var db = CreateContext();
                var credit = db.Set<Plan4EtaDocumentEntity>()
                    .FirstOrDefault(d => d.Id == creditEntityId);
                if (credit == null)
                {
                    error = "الإشعار الدائن غير موجود في القاعدة.";
                    return false;
                }
                credit.OriginalDocumentId = originalEntityId;
                credit.RowVersion++;
                credit.UpdatedAtUtc = DateTime.UtcNow;
                db.SaveChanges();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// اشتقاق أسطر ضريبة الفترة من فواتير الشراء
        /// (مدخلات) وحركات العملاء الواردة (مخرجات)
        /// القائمة داخل فترة التقرير، بكودين يدخلهما
        /// المستخدم صراحة في خانتي الكود. الأساس هو المبلغ
        /// المسجل كما هو بلا فصل ضريبة مخترع؛ إن كان
        /// شاملًا الضريبة وجب تصحيح السطر يدويًا قبل
        /// اعتماد التقرير. الأسطر المشتقة لا تُحفظ نسخة
        /// منها؛ تُعاد اشتقاقها من مصدرها كل مرة.
        /// </summary>
        private async void LoadTaxCandidates_Click(
            object sender, RoutedEventArgs e)
        {
            if (ReportFromPicker.SelectedDate is not DateTime from
                || ReportToPicker.SelectedDate is not DateTime to)
            {
                ReportSummaryText.Text =
                    "حدّد فترة التقرير من/إلى أولًا لجلب "
                    + "الأسطر القائمة داخلها.";
                return;
            }
            string inputCode = EntryCodeBox.Text.Trim();
            string outputCode = OutputTaxCodeBox.Text.Trim();
            if (inputCode.Length == 0 && outputCode.Length == 0)
            {
                ReportSummaryText.Text =
                    "أدخل كود مدخلات القيمة المضافة و/أو كود "
                    + "مخرجاتها صراحة أولًا؛ لا كود ولا نسبة "
                    + "يُخترعان.";
                return;
            }
            try
            {
                var fromDate = from.Date;
                var toExclusive = to.Date.AddDays(1);
                var derived = new List<TaxPeriodEntry>();
                await using (var db = CreateContext())
                {
                    if (inputCode.Length > 0)
                    {
                        var invoices = await db.PurchaseInvoices
                            .AsNoTracking()
                            .Include(i => i.SupplierOrContractor)
                            .Where(i => i.InvoiceDate >= fromDate
                                && i.InvoiceDate < toExclusive
                                && i.TotalAmount > 0)
                            .OrderBy(i => i.InvoiceDate)
                            .ToListAsync();
                        derived.AddRange(invoices.Select(i =>
                            new TaxPeriodEntry(
                                "PI-" + i.ID.ToString(
                                    CultureInfo.InvariantCulture),
                                DateOnly.FromDateTime(
                                    i.InvoiceDate),
                                TaxEntryDirection.VatInput,
                                inputCode, i.TotalAmount,
                                EntryRecoverableCheck.IsChecked
                                    == true,
                                i.SupplierOrContractor?.Name,
                                i.InvoiceNumber)));
                    }
                    if (outputCode.Length > 0)
                    {
                        var movements = await db.Transactions
                            .AsNoTracking()
                            .Include(t => t.Client)
                            .Where(t => t.ClientId != null
                                && t.Amount > 0
                                && t.Date >= fromDate
                                && t.Date < toExclusive
                                && (t.Type
                                        == TransactionType
                                            .CustomerPayment
                                    || t.Type
                                        == TransactionType.Income))
                            .OrderBy(t => t.Date)
                            .ToListAsync();
                        derived.AddRange(movements.Select(t =>
                            new TaxPeriodEntry(
                                "TX-" + t.ID.ToString(
                                    CultureInfo.InvariantCulture),
                                DateOnly.FromDateTime(t.Date),
                                TaxEntryDirection.VatOutput,
                                outputCode, t.Amount, false,
                                t.Client?.OwnerName,
                                string.IsNullOrWhiteSpace(
                                        t.PaymentCode)
                                    ? t.Item : t.PaymentCode)));
                    }
                }
                _entries.RemoveAll(x =>
                    x.Id.StartsWith("PI-", StringComparison.Ordinal)
                    || x.Id.StartsWith("TX-",
                        StringComparison.Ordinal));
                _entries.AddRange(derived);
                RefreshEntries();
                ReportSummaryText.Text =
                    $"اشتُقّت {derived.Count} أسطر من بيانات "
                    + "قائمة داخل الفترة "
                    + $"({derived.Count(x => x.Direction == TaxEntryDirection.VatInput)} مدخلات فواتير شراء، "
                    + $"{derived.Count(x => x.Direction == TaxEntryDirection.VatOutput)} مخرجات حركات عملاء) "
                    + "بالكودين المدخلين. الأساس هو المبلغ "
                    + "المسجل كما هو بلا فصل ضريبة؛ راجع أي "
                    + "مبلغ شامل للضريبة وصحّح سطره قبل "
                    + "اعتماد التقرير. الأسطر المشتقة تُعاد "
                    + "اشتقاقها من مصدرها القائم؛ المحفوظ دائمًا هو الأكواد والأسطر اليدوية فقط.";
            }
            catch (Exception ex)
            {
                ReportSummaryText.Text =
                    "تعذر جلب أسطر الفترة من البيانات "
                    + "القائمة: " + ex.Message;
            }
        }

        // ---------- حفظ الأكواد والأسطر اليدوية (27/30) ----------

        /// <summary>شكل قسم الضرائب المحفوظ دائمًا.</summary>
        public sealed record TaxSectionSnapshot(
            IReadOnlyList<DatedTaxCode> Codes,
            IReadOnlyList<TaxPeriodEntry> ManualEntries,
            int EntryCounter);

        private const string TaxSectionName = "compliance-tax";

        /// <summary>
        /// تحميل الأكواد والأسطر اليدوية المحفوظة عند فتح
        /// الصفحة. لا حفظ بعد = كتالوج فارغ صادق؛ فشل
        /// القراءة يظهر سببه ولا يُستبدل ببيانات بديلة.
        /// </summary>
        private void LoadTaxSection()
        {
            try
            {
                string? payload;
                using (var db = CreateContext())
                    payload = Plan4MetaJsonStore.Load(
                        db, TaxSectionName);
                if (payload is null) return;
                if (!Plan4MetaJsonStore.TryDeserialize(
                        payload,
                        out TaxSectionSnapshot? snapshot,
                        out string? error)
                    || snapshot is null)
                {
                    TaxCatalogStatusText.Text =
                        "تعذر استرجاع الأكواد الضريبية "
                        + "المحفوظة: " + error;
                    return;
                }
                _taxCodes.Clear();
                _taxCodes.AddRange(snapshot.Codes
                    ?? Array.Empty<DatedTaxCode>());
                _entries.RemoveAll(x => x.Id.StartsWith(
                    "E-", StringComparison.Ordinal));
                _entries.AddRange(snapshot.ManualEntries
                    ?? Array.Empty<TaxPeriodEntry>());
                _entryCounter = Math.Max(
                    snapshot.EntryCounter, _entryCounter);
                RefreshTaxCodes();
                RefreshEntries();
            }
            catch (Exception ex)
            {
                TaxCatalogStatusText.Text =
                    "تعذر تحميل الأكواد الضريبية المحفوظة: "
                    + ex.Message;
            }
        }

        /// <summary>
        /// حفظ الأكواد والأسطر اليدوية دائمًا؛ الأسطر
        /// المشتقة (PI-/TX-) لا تُحفظ لأن مصدرها قائم
        /// وتُعاد اشتقاقها. الفشل يرجع سببه ليتراجع
        /// المتصل عن تعديله فلا يظهر غير محفوظ كمحفوظ.
        /// </summary>
        private bool PersistTaxSection(out string? error)
        {
            error = null;
            try
            {
                var snapshot = new TaxSectionSnapshot(
                    _taxCodes.ToList(),
                    _entries.Where(x => x.Id.StartsWith(
                        "E-", StringComparison.Ordinal))
                        .ToList(),
                    _entryCounter);
                using var db = CreateContext();
                Plan4MetaJsonStore.Save(db, TaxSectionName,
                    Plan4MetaJsonStore.Serialize(snapshot));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        // ---------- الأكواد الضريبية ----------

        private TaxCodeCatalog Catalog() => new TaxCodeCatalog(_taxCodes);

        private void AddTaxCode_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (TaxFromPicker.SelectedDate is not DateTime from)
                    throw new InvalidOperationException(
                        "تاريخ بدء سريان الكود مطلوب.");
                var addedCode = new DatedTaxCode(
                    TaxCodeBox.Text,
                    TaxNameBox.Text,
                    TaxKindCombo.SelectedIndex == 1
                        ? Plan4TaxKind.Withholding
                        : Plan4TaxKind.Vat,
                    ParseDecimal(TaxRateBox.Text, "النسبة المدخلة"),
                    DateOnly.FromDateTime(from),
                    TaxToPicker.SelectedDate is DateTime to
                        ? DateOnly.FromDateTime(to)
                        : (DateOnly?)null,
                    string.IsNullOrWhiteSpace(TaxSourceBox.Text)
                        ? null
                        : TaxSourceBox.Text);
                _taxCodes.Add(addedCode);
                if (!PersistTaxSection(out string? persistError))
                {
                    _taxCodes.Remove(addedCode);
                    RefreshTaxCodes();
                    TaxCatalogStatusText.Text =
                        "لم يُحفظ الكود دائمًا فلم يُسجَّل: "
                        + persistError;
                    return;
                }
                RefreshTaxCodes();
            }
            catch (Exception ex)
            {
                TaxCatalogStatusText.Text = ex.Message;
            }
        }

        private void RemoveTaxCode_Click(object sender, RoutedEventArgs e)
        {
            if (TaxCodesGrid.SelectedItem is not TaxCodeRow row
                || row.Index < 0 || row.Index >= _taxCodes.Count)
            {
                TaxCatalogStatusText.Text =
                    "اختر نسخة كود من الجدول لحذفها.";
                return;
            }
            var removedCode = _taxCodes[row.Index];
            _taxCodes.RemoveAt(row.Index);
            if (!PersistTaxSection(out string? persistError))
            {
                _taxCodes.Insert(row.Index, removedCode);
                RefreshTaxCodes();
                TaxCatalogStatusText.Text =
                    "تعذر حذف الكود من الحفظ الدائم فبقي: "
                    + persistError;
                return;
            }
            RefreshTaxCodes();
        }

        private void RefreshTaxCodes()
        {
            TaxCodesGrid.ItemsSource = _taxCodes
                .Select((c, i) => new TaxCodeRow(
                    i,
                    c.Code,
                    c.Name,
                    KindText(c.Kind),
                    c.RatePercent,
                    EffectiveText(c.EffectiveFrom, c.EffectiveTo),
                    c.SourceReference ?? "—"))
                .ToList();
            var catalog = Catalog();
            TaxCatalogStatusText.Text = _taxCodes.Count == 0
                ? "الكتالوج فارغ — أدخل أكوادك المؤرخة بنسبها الصريحة قبل أي حساب. الأكواد محفوظة دائمًا في قاعدة البرنامج وتعود عند إعادة فتح الصفحة."
                : catalog.IsValid
                    ? $"الكتالوج صالح: {_taxCodes.Count} نسخة كود مؤرخة، " +
                      "بلا تداخل سريان وبلا نسبة افتراضية."
                    : "الكتالوج غير صالح والحساب موقوف حتى يتصحح: "
                      + string.Join(" ", catalog.Errors);
        }

        // ---------- حساب مستند ----------

        private void CalculateDocument_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (CalcDatePicker.SelectedDate is not DateTime date)
                    throw new InvalidOperationException(
                        "تاريخ الحركة مطلوب.");
                var result = Plan4TaxCalculator.CalculateDocument(
                    Catalog(),
                    DateOnly.FromDateTime(date),
                    NullIfBlank(CalcVatCodeBox.Text),
                    OptionalDecimal(CalcVatBaseBox.Text,
                        "أساس القيمة المضافة"),
                    NullIfBlank(CalcWithholdingCodeBox.Text),
                    OptionalDecimal(CalcWithholdingBaseBox.Text,
                        "أساس خصم المنبع"));
                if (!result.Success)
                {
                    CalcResultText.Text = result.ErrorMessage ?? "";
                    return;
                }
                var doc = result.Value!;
                var parts = new List<string>();
                if (doc.Vat != null)
                    parts.Add(
                        $"قيمة مضافة «{doc.Vat.Code}» بنسبة مدخلة " +
                        $"{Rate(doc.Vat.RatePercent)}% على أساس " +
                        $"{Money(doc.Vat.BaseAmount)} = ضريبة " +
                        $"{Money(doc.Vat.TaxAmount)}، والشامل " +
                        $"{Money(doc.Vat.GrossAmount)} جنيه.");
                if (doc.Withholding != null)
                    parts.Add(
                        $"خصم منبع «{doc.Withholding.Code}» بنسبة مدخلة " +
                        $"{Rate(doc.Withholding.RatePercent)}% على أساس " +
                        $"صريح {Money(doc.Withholding.BaseAmount)} = مخصوم " +
                        $"{Money(doc.Withholding.WithheldAmount)} جنيه.");
                parts.Add(
                    $"قبل الخصم {Money(doc.AmountBeforeWithholding)}، " +
                    $"والصافي المستحق {Money(doc.NetPayable)} جنيه.");
                CalcResultText.Text = string.Join(" ", parts);
            }
            catch (Exception ex)
            {
                CalcResultText.Text = ex.Message;
            }
        }

        // ---------- أسطر الفترة والتقرير ----------

        private void AddEntry_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (EntryDatePicker.SelectedDate is not DateTime date)
                    throw new InvalidOperationException(
                        "تاريخ السطر مطلوب.");
                _entryCounter++;
                var addedEntry = new TaxPeriodEntry(
                    "E-" + _entryCounter.ToString(
                        CultureInfo.InvariantCulture),
                    DateOnly.FromDateTime(date),
                    SelectedDirection(),
                    EntryCodeBox.Text.Trim(),
                    ParseDecimal(EntryBaseBox.Text, "أساس السطر"),
                    EntryRecoverableCheck.IsChecked == true,
                    NullIfBlank(EntryCounterpartyBox.Text),
                    NullIfBlank(EntryReferenceBox.Text));
                _entries.Add(addedEntry);
                if (!PersistTaxSection(out string? persistError))
                {
                    _entries.Remove(addedEntry);
                    RefreshEntries();
                    ReportSummaryText.Text =
                        "لم يُحفظ السطر اليدوي دائمًا فلم "
                        + "يُسجَّل: " + persistError;
                    return;
                }
                RefreshEntries();
            }
            catch (Exception ex)
            {
                ReportSummaryText.Text = ex.Message;
            }
        }

        private void RemoveEntry_Click(object sender, RoutedEventArgs e)
        {
            if (EntriesGrid.SelectedItem is not TaxEntryRow row)
            {
                ReportSummaryText.Text = "اختر سطرًا من الجدول لحذفه.";
                return;
            }
            var removedEntries = _entries
                .Where(x => x.Id == row.Id).ToList();
            _entries.RemoveAll(x => x.Id == row.Id);
            if (row.Id.StartsWith("E-", StringComparison.Ordinal)
                && !PersistTaxSection(out string? persistError))
            {
                _entries.AddRange(removedEntries);
                RefreshEntries();
                ReportSummaryText.Text =
                    "تعذر حذف السطر من الحفظ الدائم فبقي: "
                    + persistError;
                return;
            }
            RefreshEntries();
        }

        private void RefreshEntries()
        {
            EntriesGrid.ItemsSource = _entries
                .Select(x => new TaxEntryRow(
                    x.Id,
                    x.Date.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    DirectionText(x.Direction),
                    x.TaxCode,
                    x.BaseAmount,
                    x.Direction == TaxEntryDirection.VatInput
                        ? (x.InputVatRecoverable ? "نعم" : "لا")
                        : "—",
                    x.CounterpartyName ?? "—",
                    x.Reference ?? "—"))
                .ToList();
        }

        private void BuildReport_Click(object sender, RoutedEventArgs e)
        {
            if (ReportFromPicker.SelectedDate is not DateTime from
                || ReportToPicker.SelectedDate is not DateTime to)
            {
                ReportSummaryText.Text = "حدّد فترة التقرير من/إلى.";
                return;
            }
            var report = Plan4TaxPeriodReportBuilder.Build(
                Catalog(), _entries,
                DateOnly.FromDateTime(from),
                DateOnly.FromDateTime(to));
            if (!report.IsValid)
            {
                ReportGroupsGrid.ItemsSource = null;
                ReportSummaryText.Text =
                    "التقرير موقوف كله حتى تتصحح الأخطاء، " +
                    "ولا يُقدَّم رقم ناقص نهائيًا: "
                    + string.Join(" ", report.Errors);
                return;
            }
            ReportGroupsGrid.ItemsSource = report.Groups
                .Select(g => new TaxGroupRow(
                    DirectionText(g.Direction)
                    + (g.Direction == TaxEntryDirection.VatInput
                        ? (g.InputVatRecoverable
                            ? " (قابلة للخصم)"
                            : " (غير قابلة للخصم)")
                        : ""),
                    g.Code,
                    g.CodeName,
                    g.RatePercent,
                    EffectiveText(g.EffectiveFrom, g.EffectiveTo),
                    g.EntryCount,
                    g.BaseTotal,
                    g.TaxTotal))
                .ToList();
            string netText = report.VatPayable > 0m
                ? $"قيمة مضافة مستحقة {Money(report.VatPayable)} جنيه"
                : report.VatCreditCarriedForward > 0m
                    ? "رصيد قيمة مضافة مرحّل "
                      + $"{Money(report.VatCreditCarriedForward)} جنيه"
                    : "صافي القيمة المضافة صفر";
            ReportSummaryText.Text =
                $"الفترة {report.From:yyyy-MM-dd} إلى {report.To:yyyy-MM-dd}: " +
                $"أسطر مشمولة {report.IncludedCount} ومستبعدة خارج الفترة " +
                $"{report.ExcludedOutsidePeriodCount}. " +
                $"مخرجات: أساس {Money(report.VatOutputBase)} وضريبة " +
                $"{Money(report.VatOutputTax)}. " +
                $"مدخلات: أساس {Money(report.VatInputBase)}، قابلة للخصم " +
                $"{Money(report.VatInputTaxRecoverable)} وغير قابلة " +
                $"{Money(report.VatInputTaxNonRecoverable)}. " +
                $"الصافي {Money(report.NetVat)} — {netText}. " +
                $"خصم المنبع منفصلًا: أساس {Money(report.WithholdingBase)} " +
                $"ومخصوم {Money(report.WithholdingTotal)} جنيه.";
        }

        // ---------- مساعدات ----------

        private EtaDocumentKind SelectedKind() =>
            EtaKindCombo.SelectedIndex switch
            {
                1 => EtaDocumentKind.CreditNote,
                2 => EtaDocumentKind.DebitNote,
                _ => EtaDocumentKind.Invoice
            };

        private TaxEntryDirection SelectedDirection() =>
            EntryDirectionCombo.SelectedIndex switch
            {
                1 => TaxEntryDirection.VatInput,
                2 => TaxEntryDirection.Withholding,
                _ => TaxEntryDirection.VatOutput
            };

        private static string KindText(EtaDocumentKind kind) => kind switch
        {
            EtaDocumentKind.CreditNote => "إشعار دائن",
            EtaDocumentKind.DebitNote => "إشعار مدين",
            _ => "فاتورة"
        };

        private static string KindText(Plan4TaxKind kind) =>
            kind == Plan4TaxKind.Vat
                ? "ضريبة قيمة مضافة"
                : "خصم من المنبع";

        private static string DirectionText(TaxEntryDirection direction) =>
            direction switch
            {
                TaxEntryDirection.VatInput => "قيمة مضافة — مدخلات",
                TaxEntryDirection.Withholding => "خصم من المنبع",
                _ => "قيمة مضافة — مخرجات"
            };

        private static string EffectiveText(
            DateOnly from, DateOnly? to) =>
            from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            + " ← "
            + (to.HasValue
                ? to.Value.ToString(
                    "yyyy-MM-dd", CultureInfo.InvariantCulture)
                : "مفتوحة");

        private static string Money(decimal value) =>
            value.ToString("#,##0.00", CultureInfo.InvariantCulture);

        private static string Rate(decimal value) =>
            value.ToString("0.####", CultureInfo.InvariantCulture);

        private static string? NullIfBlank(string? text) =>
            string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private static decimal? OptionalDecimal(
            string? text, string label) =>
            string.IsNullOrWhiteSpace(text)
                ? (decimal?)null
                : ParseDecimal(text, label);

        private static decimal ParseDecimal(string? text, string label)
        {
            string cleaned = (text ?? "").Trim();
            if (decimal.TryParse(cleaned, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out decimal value)
                || decimal.TryParse(cleaned, NumberStyles.Number,
                    CultureInfo.GetCultureInfo("ar-EG"), out value))
                return value;
            throw new InvalidOperationException(
                $"{label} يجب أن يكون رقمًا صحيحًا.");
        }
    }
}
