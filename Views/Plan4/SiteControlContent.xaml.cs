// SiteControlContent.xaml.cs — صفحة ضبط الموقع (خطة 4):
// طلبات معلومات RFI وملاحظات موقع Punch، رسومات ومستندات
// مضبوطة الإصدارات، ومعاملات تراخيص من قوالب. عربية RTL
// مربوطة مباشرة بمنطق Services/Plan4/SiteControl وDrawings
// وLicenses: كل زر ينادي عملية المنطق نفسها ويعرض رسالتها
// العربية كما هي، فلا قاعدة عمل مكررة في الواجهة.
//
// خطة 4 — 30/100: بنود ضبط الموقع (RFI/Punch) محفوظة
// دائمًا في كيانات Plan4 (Plan4SiteControlItems وأدلتها
// وسجلها): عند فتح الصفحة تُقرأ وتُعاد تشغيل سجلاتها عبر
// محرك الانتقالات نفسه فتعود بحالتها وأدلتها، وكل إنشاء
// أو إجراء ناجح يُحفظ فورًا قبل إعلان نجاحه. بند تعذّرت
// إعادة تشغيل سجله يظهر مع سبب التعذر وتُحجب إجراءاته
// حتى لا يكتب حالة جزئية فوق المحفوظ. مهمتا 27 و30:
// الرسومات المضبوطة الإصدارات ومعاملات التراخيص
// محفوظة دائمًا في جدول AppMetaEntries القائم عبر
// Plan4MetaJsonStore (لقطات السجل والمعاملات، بلا
// كيان مخصص بعد) وتُسترجع عند فتح الصفحة فتبقى بعد
// إغلاقها، وفشل حفظ أي إجراء يتراجع عنه. ولا فتح
// أو رفع لملفات الأدلة، ولا
// إرسال لإشعارات التصعيد (معاينة فقط)، ومبالغ رسوم
// التراخيص صفر حتى تُحقن من التسعير القائم.
//
// موجة 5: المشروعات والمراحل القائمة تُقرأ فقط عبر
// SiteOperationalAdapter بسياق قصير العمر خاص بهذه القراءة
// (AsNoTracking، بلا سياق مشترك وبلا أي حفظ): لقطتها تُلخَّص
// فوق السجل، ومرجع مشروع قائم بصيغة SITE-{id} عند الإنشاء
// يمر بـBuildCreateRequest فيُرفض المؤرشف ويُستكمل الموقع
// من المشروع إن تُرك فارغًا؛ والمرجع الحر غير المعروف يبقى
// كما كان في السجل الذاكري.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Drawings;
using SimpleAccountingAppNew.Services.Plan4.Licenses;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.SiteControl;

namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class SiteControlContent : UserControl
    {
        private readonly SiteControlRegister _site = new SiteControlRegister();
        private ControlledRevisionRegistry _drawings = new ControlledRevisionRegistry();
        private readonly List<LicenseCaseInstance> _cases = new();
        // لقطة المشروعات القائمة قراءة فقط؛ null إن تعذّرت القراءة
        // فتعمل الصفحة بالسجل الذاكري وحده كما كانت.
        private SiteOperationalSnapshot? _operational;
        private string? _operationalError;
        private bool _loading = true;

        // حفظ بنود الضبط الدائم في كيانات Plan4: السجل
        // الذاكري يولّد معرّفاته عند إعادة التشغيل، فخريطة
        // تربط معرّف السجل بمعرّف الصف المحفوظ وكوده.
        // CompanyId=1: ملف القاعدة الواحد شركة واحدة.
        private const long Plan4CompanyId = 1;
        private readonly Dictionary<Guid, Guid> _persistedIdByRegisterId = new();
        private readonly HashSet<Guid> _replayBlockedRegisterIds = new();
        private string? _sitePersistenceNote;

        public sealed record SiteRow(
            Guid Id, string Code, string KindText, string Title,
            string ProjectRef, string LocationText, string StatusText,
            string PriorityText, string DueText, string OverdueText,
            string EscalationText, string BallInCourtText,
            string Responsible, string Verifier, int EvidenceCount,
            string RejectionReopenText);

        public sealed record DrawingRow(
            Guid Id, string DocumentCode, string DocumentTitle,
            string KindText, string RevisionLabel, int RevisionNumber,
            string StatusText, string CurrentText, string FingerprintText,
            long ContentLength, string CreatedBy, string ApprovedByText);

        public sealed record StepRow(
            string Code, int Order, string TitleAr, string MandatoryText,
            string StatusText, string ResponsibleText, int SlaDays,
            string DueText, string OverdueText, string DependsText,
            string ReasonText);

        public sealed record FeeRow(
            string Code, string TitleAr, string KindText,
            string StepTitleText, string AmountText, string PaidText,
            string OutstandingText, string StatusText,
            string BlocksClosureText, string WaivableText);

        public SiteControlContent()
        {
            InitializeComponent();
            FillCombo(NewKindCombo,
                ("طلب معلومات (RFI)", SiteItemKind.Rfi),
                ("ملاحظة موقع (Punch)", SiteItemKind.Punch));
            FillCombo(NewPriorityCombo,
                ("منخفضة", SiteItemPriority.Low),
                ("عادية", SiteItemPriority.Normal),
                ("عالية", SiteItemPriority.High),
                ("حرجة", SiteItemPriority.Critical));
            NewPriorityCombo.SelectedIndex = 1;
            FillCombo(EvidenceKindCombo,
                ("رد مكتوب", SiteEvidenceKind.WrittenAnswer),
                ("صورة", SiteEvidenceKind.Photo),
                ("مستند", SiteEvidenceKind.Document),
                ("رسم", SiteEvidenceKind.Drawing),
                ("تقرير معاينة", SiteEvidenceKind.InspectionReport));
            FillCombo(SiteKindFilterCombo,
                ("كل الأنواع", null),
                ("طلبات المعلومات فقط", SiteItemKind.Rfi),
                ("ملاحظات الموقع فقط", SiteItemKind.Punch));
            FillCombo(SiteStatusFilterCombo,
                ("كل الحالات", null),
                ("مسودة", SiteItemStatus.Draft),
                ("مفتوح", SiteItemStatus.Open),
                ("قيد التنفيذ", SiteItemStatus.InProgress),
                ("بانتظار التحقق", SiteItemStatus.AwaitingVerification),
                ("مغلق", SiteItemStatus.Closed),
                ("ملغي", SiteItemStatus.Cancelled));
            FillCombo(DocKindCombo,
                ("رسم", ControlledDocumentKind.Drawing),
                ("مستند", ControlledDocumentKind.Document));
            TemplateCombo.ItemsSource = LicenseCaseTemplates.All()
                .Select(t => new ComboBoxItem
                {
                    Content = $"{t.TitleAr} (قالب إصدار {t.Version}، " +
                              $"مسار حرج {t.CriticalPathSlaDays} يوم)",
                    Tag = t
                })
                .ToList();
            TemplateCombo.SelectedIndex = 0;
            NewDuePicker.SelectedDate = DateTime.Today.AddDays(7);
            ActionDuePicker.SelectedDate = DateTime.Today.AddDays(7);
            _loading = false;
            LoadOperationalSnapshot();
            LoadPersistedSiteItems();
            LoadPersistedDrawingsAndCases();
            // موجة 2 (41/42): منتقيات عميل/عقد/مدينة×نشاط
            // وسلسلة اتفاق/أمر/مستخلص من المحفوظ قراءة فقط.
            LoadLicenseSelectors();
            LoadChainSelectors();
            RefreshSite(null);
            RefreshDrawings(null);
            RefreshLicense();
        }

        // ---------- أدوات عامة ----------

        private static DateTimeOffset Now() => DateTimeOffset.Now;

        private static DateOnly Today() =>
            DateOnly.FromDateTime(DateTime.Today);

        private void SetStatus(string message) => StatusText.Text = message;

        // ---------- حفظ الرسومات والتراخيص (27/30) ----------

        private const string DrawingsSectionName =
            "site-drawings";
        private const string CasesSectionName =
            "site-license-cases";

        /// <summary>
        /// استرجاع الرسومات ومعاملات التراخيص المحفوظة
        /// عند فتح الصفحة. لقطة فاسدة تظهر سببها وتبقى
        /// القائمة فارغة صادقة، ولا تُستبدل ببيانات بديلة
        /// ولا يُكتب فوق المحفوظ الفاسد قبل إصلاحه.
        /// </summary>
        private void LoadPersistedDrawingsAndCases()
        {
            try
            {
                string? drawingsPayload;
                string? casesPayload;
                using (var db = AppDbContextFactory.Default
                           .CreateDbContext())
                {
                    drawingsPayload = Plan4MetaJsonStore.Load(
                        db, DrawingsSectionName);
                    casesPayload = Plan4MetaJsonStore.Load(
                        db, CasesSectionName);
                }
                if (drawingsPayload is not null)
                {
                    string? drawingsError = null;
                    if (!Plan4MetaJsonStore.TryDeserialize(
                            drawingsPayload,
                            out List<ControlledRevisionSnapshot>?
                                snapshots,
                            out string? error)
                        || snapshots is null)
                        drawingsError = error;
                    else if (!ControlledRevisionRegistry
                                 .TryRestore(
                                     snapshots,
                                     out ControlledRevisionRegistry?
                                         restored,
                                     out var restoreErrors)
                             || restored is null)
                        drawingsError = string.Join(
                            "؛ ", restoreErrors);
                    else
                        _drawings = restored;
                    if (drawingsError is not null)
                        SetStatus(
                            "تعذر استرجاع الرسومات المحفوظة: "
                            + drawingsError);
                }
                if (casesPayload is not null)
                {
                    if (!Plan4MetaJsonStore.TryDeserialize(
                            casesPayload,
                            out List<LicenseCaseInstance
                                .CaseSnapshot>? caseSnapshots,
                            out string? error)
                        || caseSnapshots is null)
                    {
                        SetStatus(
                            "تعذر استرجاع معاملات التراخيص "
                            + "المحفوظة: " + error);
                        return;
                    }
                    foreach (var snapshot in caseSnapshots)
                    {
                        if (LicenseCaseInstance.TryRestore(
                                snapshot,
                                out LicenseCaseInstance? restored,
                                out string? restoreError)
                            && restored is not null)
                            _cases.Add(restored);
                        else
                            SetStatus(
                                "تعذر استرجاع معاملة ترخيص "
                                + "محفوظة: " + restoreError);
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatus(
                    "تعذر تحميل الرسومات ومعاملات التراخيص "
                    + "المحفوظة: " + ex.Message);
            }
        }

        /// <summary>
        /// حفظ لقطات الرسومات دائمًا؛ الفشل يسترجع
        /// السجل إلى لقطات ما قبل الإجراء فيتراجع عنه.
        /// </summary>
        private bool TryPersistDrawings(
            IReadOnlyList<ControlledRevisionSnapshot> before,
            out string? error)
        {
            error = null;
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                Plan4MetaJsonStore.Save(db, DrawingsSectionName,
                    _drawings.SnapshotAll().Count == 0
                        ? null
                        : Plan4MetaJsonStore.Serialize(
                            _drawings.SnapshotAll()));
                return true;
            }
            catch (Exception ex)
            {
                if (ControlledRevisionRegistry.TryRestore(
                        before,
                        out ControlledRevisionRegistry? restored,
                        out _)
                    && restored is not null)
                    _drawings = restored;
                error = ex.Message;
                return false;
            }
        }

        private List<LicenseCaseInstance.CaseSnapshot>
            CaptureCases() =>
            _cases.Select(c => c.CaptureSnapshot()).ToList();

        /// <summary>
        /// حفظ معاملات التراخيص دائمًا؛ الفشل يسترجع
        /// القائمة إلى لقطات ما قبل الإجراء فيتراجع عنه.
        /// </summary>
        private bool TryPersistCases(
            List<LicenseCaseInstance.CaseSnapshot> before,
            out string? error)
        {
            error = null;
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                Plan4MetaJsonStore.Save(db, CasesSectionName,
                    _cases.Count == 0
                        ? null
                        : Plan4MetaJsonStore.Serialize(
                            CaptureCases()));
                return true;
            }
            catch (Exception ex)
            {
                _cases.Clear();
                foreach (var snapshot in before)
                    if (LicenseCaseInstance.TryRestore(
                            snapshot,
                            out LicenseCaseInstance? restored,
                            out _)
                        && restored is not null)
                        _cases.Add(restored);
                error = ex.Message;
                return false;
            }
        }

        private static void FillCombo(
            ComboBox combo, params (string Label, object? Tag)[] items)
        {
            combo.ItemsSource = items
                .Select(i => new ComboBoxItem { Content = i.Label, Tag = i.Tag })
                .ToList();
            combo.SelectedIndex = 0;
        }

        private static T? SelectedTag<T>(ComboBox combo) =>
            (combo.SelectedItem as ComboBoxItem)?.Tag is T value
                ? value
                : default;

        private static string Text(TextBox box) => box.Text.Trim();

        private static string? OptionalText(TextBox box)
        {
            var text = box.Text.Trim();
            return text.Length == 0 ? null : text;
        }

        private static bool TryDecimal(string text, out decimal value) =>
            decimal.TryParse(text, NumberStyles.Number,
                CultureInfo.InvariantCulture, out value)
            || decimal.TryParse(text, NumberStyles.Number,
                CultureInfo.CurrentCulture, out value);

        private static string Money(decimal value) =>
            value.ToString("N2", CultureInfo.InvariantCulture);

        // ---------- المشروعات القائمة (قراءة فقط) ----------

        /// <summary>
        /// قراءة المشروعات والمراحل القائمة بلقطة المحوّل:
        /// سياق قصير العمر من المصنع يُغلق فورًا (لا سياق
        /// مشترك يُحتفظ به)، واستعلامان AsNoTracking بلا
        /// علاقات تنقّل وبلا أي حفظ أو تعديل على المصدر.
        /// فشل القراءة لا يعطّل الصفحة: يُعلَن في الملخص
        /// ويبقى السجل الذاكري عاملًا كما كان.
        /// </summary>
        private void LoadOperationalSnapshot()
        {
            try
            {
                using var context =
                    AppDbContextFactory.Default.CreateDbContext();
                var projects = context.SiteProjects
                    .AsNoTracking().ToList();
                var stages = context.SiteProjectStages
                    .AsNoTracking().ToList();
                _operational = SiteOperationalAdapter.FromProjects(
                    projects, stages);
                _operationalError = null;
            }
            catch (Exception ex)
            {
                _operational = null;
                _operationalError = ex.Message;
            }
        }

        private string OperationalSummaryText(DateOnly today)
        {
            if (_operational is null)
                return "المشروعات القائمة: تعذّرت قراءتها (" +
                       (_operationalError ?? "سبب غير معروف") +
                       ")؛ السجل أعلاه ذاكري كما هو.";
            var snapshot = _operational;
            var issues = snapshot.Projects
                .Sum(p => p.DataQualityIssues.Count);
            var firstActive = snapshot.Projects
                .FirstOrDefault(p => p.CanRaiseSiteItem);
            return "المشروعات القائمة (قراءة فقط): " +
                   $"إجمالي {snapshot.Total}، قابلة لرفع بنود " +
                   $"{snapshot.ActiveCount}، جارية " +
                   $"{snapshot.InProgressCount}، متوقفة " +
                   $"{snapshot.StoppedCount}، مكتملة " +
                   $"{snapshot.CompletedCount}، مؤرشفة " +
                   $"{snapshot.ArchivedCount} — مراحل نهائية " +
                   $"{snapshot.TotalLeafStages} منها متأخرة " +
                   $"{snapshot.OverdueLeafCount(today)}" +
                   (issues == 0
                       ? "، بلا مشاكل جودة بيانات."
                       : $"، ومشاكل جودة بيانات مُعلنة {issues}.") +
                   (firstActive is null
                       ? ""
                       : $" لربط بند بمشروع قائم اكتب مرجعه " +
                         $"{firstActive.ProjectRef} " +
                         $"(«{firstActive.Name}») في مرجع المشروع.");
        }

        private static string OperationalStatusArabic(
            SiteOperationalStatus status) =>
            status switch
            {
                SiteOperationalStatus.NotStarted => "لم تبدأ",
                SiteOperationalStatus.InProgress => "قيد التنفيذ",
                SiteOperationalStatus.Stopped => "متوقفة",
                SiteOperationalStatus.Completed => "مكتملة",
                SiteOperationalStatus.Archived => "مؤرشفة",
                _ => "غير معروفة"
            };

        // ---------- RFI / Punch ----------

        private void CreateSiteItem_Click(object sender, RoutedEventArgs e)
        {
            if (NewDuePicker.SelectedDate is not { } due)
            {
                SetStatus("رُفض: تاريخ الاستحقاق مطلوب.");
                return;
            }
            var kind = SelectedTag<SiteItemKind>(NewKindCombo);
            var priority =
                SelectedTag<SiteItemPriority>(NewPriorityCombo);
            // مرجع مشروع قائم (SITE-{id}) يمر بالمحوّل: يُرفض
            // المؤرشف، ويُستكمل الموقع من المشروع إن تُرك
            // فارغًا، ووصف المستخدم يغلب بذرة المحوّل.
            // المرجع الحر غير المعروف يبقى كما كان ذاكريًا.
            var project = _operational?.FindProjectByRef(
                Text(NewProjectBox));
            SiteControlCreateRequest request;
            if (project is not null)
            {
                var built = SiteOperationalAdapter.BuildCreateRequest(
                    project, stageId: null, kind,
                    Text(NewTitleBox), Text(NewRaisedByBox),
                    Text(NewResponsibleBox), Text(NewVerifierBox),
                    OptionalText(NewEscalationBox),
                    DateOnly.FromDateTime(due), priority);
                if (!built.Success)
                {
                    SetStatus("رُفض الإنشاء: " + built.Message);
                    return;
                }
                request = built.Value! with
                {
                    Description = OptionalText(NewDescriptionBox)
                        ?? built.Value.Description,
                    Location = OptionalText(NewLocationBox)
                        ?? built.Value.Location
                };
            }
            else
            {
                request = new SiteControlCreateRequest(
                    Kind: kind,
                    ProjectRef: Text(NewProjectBox),
                    Title: Text(NewTitleBox),
                    Description: OptionalText(NewDescriptionBox),
                    Location: OptionalText(NewLocationBox),
                    RaisedBy: Text(NewRaisedByBox),
                    Responsible: Text(NewResponsibleBox),
                    Verifier: Text(NewVerifierBox),
                    EscalationTo: OptionalText(NewEscalationBox),
                    DueDate: DateOnly.FromDateTime(due),
                    Priority: priority);
            }
            var result = _site.Create(request, Now());
            if (!result.Success)
            {
                SetStatus("رُفض الإنشاء: " + result.Message);
                return;
            }
            string saveNote = PersistSiteItemNote(result.Value!);
            RefreshSite(result.Value!.Id);
            SetStatus($"أُنشئت مسودة {result.Value.Code} " +
                      $"({SiteControlLabels.KindArabic(result.Value.Kind)})" +
                      (project is null
                          ? ""
                          : $" على المشروع القائم «{project.Name}» " +
                            $"({project.ProjectRef})") +
                      "؛ الإرسال بعدها بيد الرافع وحده. " + saveNote);
        }

        private void RefreshSite_Click(object sender, RoutedEventArgs e)
        {
            // التحديث يعيد قراءة المشروعات القائمة أيضًا،
            // بنفس القراءة فقط وبلا سياق مشترك.
            LoadOperationalSnapshot();
            RefreshSite(SelectedSite()?.Id);
        }

        private void SiteFilter_Changed(object sender, RoutedEventArgs e)
        {
            if (!_loading)
                RefreshSite(SelectedSite()?.Id);
        }

        private SiteControlItem? SelectedSite() =>
            (SiteGrid.SelectedItem as SiteRow) is { } row
                ? _site.Get(row.Id)
                : null;

        private void RefreshSite(Guid? keepId)
        {
            var today = Today();
            var summary = _site.Summary(today);
            SiteSummaryText.Text =
                $"الإجمالي {summary.Total}: مسودة {summary.Draft}، " +
                $"مفتوح {summary.Open}، قيد التنفيذ {summary.InProgress}، " +
                $"بانتظار التحقق {summary.AwaitingVerification}، " +
                $"مغلق {summary.Closed}، ملغي {summary.Cancelled} — " +
                $"متأخر {summary.Overdue}، عمل مفتوح: طلبات معلومات " +
                $"{summary.RfiOpenWork} وملاحظات موقع {summary.PunchOpenWork}." +
                Environment.NewLine + OperationalSummaryText(today) +
                (_sitePersistenceNote is null
                    ? string.Empty
                    : Environment.NewLine + _sitePersistenceNote);
            var items = _site.List(
                kind: SelectedTag<SiteItemKind?>(SiteKindFilterCombo),
                status: SelectedTag<SiteItemStatus?>(SiteStatusFilterCombo),
                overdueOn: SiteOverdueOnlyCheck.IsChecked == true
                    ? today
                    : null);
            SiteGrid.ItemsSource = items.Select(i => new SiteRow(
                i.Id, i.Code, SiteControlLabels.KindArabic(i.Kind), i.Title,
                i.ProjectRef, i.Location ?? "—",
                SiteControlLabels.StatusArabic(i.Status),
                SiteControlLabels.PriorityArabic(i.Priority),
                i.DueDate.ToString("yyyy-MM-dd"),
                i.IsOverdue(today) ? $"متأخر {i.DaysOverdue(today)} يوم" : "—",
                SiteControlLabels.EscalationArabic(
                    SiteEscalationPolicy.LevelFor(i, today)),
                i.BallInCourt ?? "—", i.Responsible, i.Verifier,
                i.Evidence.Count, $"{i.RejectionCount}/{i.ReopenCount}"))
                .ToList();
            SiteGrid.SelectedItem = SiteGrid.Items.Cast<SiteRow>()
                .FirstOrDefault(r => r.Id == keepId);
            if (SiteGrid.SelectedItem is null)
            {
                SiteDetailText.Text = items.Count == 0
                    ? "لا بنود مطابقة؛ أنشئ مسودة من الأعلى."
                    : "اختر بندًا لعرض أدلته وسجلّه.";
            }
            var notices = _site.PeekEscalations(today);
            EscalationText.Text = notices.Count == 0
                ? "لا تصعيد مستحق الآن."
                : string.Join(Environment.NewLine, notices.Select(n =>
                    "• " + n.Message + $" (يُشعَر: {n.NotifyPerson})"));
        }

        private void SiteGrid_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            var item = SelectedSite();
            if (item is null)
                return;
            ActorBox.Text = item.BallInCourt ?? item.Verifier;
            var lines = new List<string>
            {
                $"{item.Code} — {SiteControlLabels.KindArabic(item.Kind)}: " +
                $"«{item.Title}»، مشروع {item.ProjectRef}" +
                (item.Location is null ? "" : $"، الموقع {item.Location}") +
                $"، الحالة {SiteControlLabels.StatusArabic(item.Status)}، " +
                $"الرافع {item.RaisedBy}، المسؤول {item.Responsible}، " +
                $"المحقّق {item.Verifier}" +
                (item.EscalationTo is null
                    ? ""
                    : $"، التصعيد الإداري إلى {item.EscalationTo}") +
                $"، دليل مؤهّل للإغلاق: " +
                (item.HasQualifyingEvidence ? "موجود" : "غير موجود بعد") + ".",
            };
            if (!string.IsNullOrWhiteSpace(item.Description))
                lines.Add("الوصف: " + item.Description);
            // ربط قراءة فقط بالمشروع القائم إن طابق المرجع:
            // حالته ومراحله الجارية والتالية ومتأخراته كما
            // في لقطة المحوّل، بلا أي تعديل على المصدر.
            var project = _operational?.FindProjectByRef(item.ProjectRef);
            if (project is not null)
            {
                var today = Today();
                var current = project.CurrentStages;
                lines.Add(
                    $"المشروع القائم «{project.Name}» " +
                    $"({project.ProjectRef}): الحالة " +
                    $"{OperationalStatusArabic(project.DisplayStatus)}، " +
                    $"الإنجاز " +
                    $"{project.ProgressPercentage.ToString("0.#", CultureInfo.InvariantCulture)}%، " +
                    $"مراحل نهائية مكتملة {project.CompletedLeafCount}" +
                    $"/{project.LeafStageCount}، متأخرة " +
                    $"{project.OverdueLeafStages(today).Count}" +
                    (current.Count == 0
                        ? "، لا مرحلة جارية الآن"
                        : "، الجارية الآن: " + string.Join("، ",
                            current.Select(s => s.Path))) +
                    (project.NextStage is null
                        ? "."
                        : $"، التالية: {project.NextStage.Path}.") +
                    (project.DataQualityIssues.Count == 0
                        ? ""
                        : " مشاكل جودة بيانات: " + string.Join("؛ ",
                            project.DataQualityIssues)));
            }
            // مهمة 42: جاهزية السلسلة — RFI مغلق بردّه هو ما
            // يُبنى عليه أمر تغيير ثم BOQ ثم مستخلص؛ غير
            // المغلق لا يُسعَّر عليه تغيير (SiteChainLink).
            if (item.Kind == SiteItemKind.Rfi)
                lines.Add(item.Status == SiteItemStatus.Closed
                    ? "سلسلة الموقع: RFI مغلق برد مقبول — يصلح أساسًا "
                      + "لأمر تغيير معتمد، وبنوده تدخل BOQ بمصدر "
                      + "أمر التغيير ثم يقيسها مستخلص معتمد."
                    : "سلسلة الموقع: RFI غير مغلق بعد — لا يُبنى "
                      + "عليه أمر تغيير مُسعَّر حتى يُغلق برد مقبول.");
            if (item.ClosureNote is not null)
                lines.Add($"أغلقه {item.ClosedBy}: {item.ClosureNote}");
            if (item.CancelReason is not null)
                lines.Add("سبب الإلغاء: " + item.CancelReason);
            lines.Add(item.Evidence.Count == 0
                ? "الأدلة: لا شيء بعد."
                : "الأدلة: " + string.Join("؛ ", item.Evidence.Select(ev =>
                    $"{EvidenceKindArabic(ev.Kind)} «{ev.Reference}» " +
                    $"بيد {ev.AddedBy}")));
            lines.Add("السجل: " + string.Join(" ← ", item.History.Select(h =>
                $"{ActionArabic(h.Action)} بيد {h.Actor}" +
                (string.IsNullOrWhiteSpace(h.Note) ? "" : $" ({h.Note})"))));
            SiteDetailText.Text = string.Join(Environment.NewLine, lines);
        }

        private void RunSiteAction(
            Func<SiteControlItem, SiteControlResult<SiteControlItem>> action,
            string successPrefix)
        {
            var item = SelectedSite();
            if (item is null)
            {
                SetStatus("اختر بندًا من السجل أولًا.");
                return;
            }
            if (_replayBlockedRegisterIds.Contains(item.Id))
            {
                SetStatus(
                    $"إجراءات {item.Code} محجوبة: تعذّرت إعادة تشغيل " +
                    "سجله المحفوظ كاملًا عند فتح الصفحة، فلا تُكتب " +
                    "حالة جزئية فوق المحفوظ. راجع تنبيه الحفظ أعلى السجل.");
                return;
            }
            var result = action(item);
            if (!result.Success)
            {
                SetStatus($"رُفض إجراء {item.Code}: " + result.Message);
                return;
            }
            string saveNote = PersistSiteItemNote(result.Value!);
            RefreshSite(result.Value!.Id);
            SetStatus($"{successPrefix} {result.Value.Code} — الحالة الآن " +
                      SiteControlLabels.StatusArabic(result.Value.Status) + ". " + saveNote);
        }

        private void SubmitSite_Click(object sender, RoutedEventArgs e) =>
            RunSiteAction(
                i => _site.Submit(i.Id, Text(ActorBox), Now()), "أُرسل");

        private void StartSite_Click(object sender, RoutedEventArgs e) =>
            RunSiteAction(
                i => _site.Start(i.Id, Text(ActorBox), Now()), "بدأ تنفيذ");

        private void AddEvidence_Click(object sender, RoutedEventArgs e) =>
            RunSiteAction(
                i => _site.AddEvidence(
                    i.Id, Text(ActorBox),
                    SelectedTag<SiteEvidenceKind>(EvidenceKindCombo),
                    Text(EvidenceRefBox), null, Now()),
                "أُضيف دليل إلى");

        private void SubmitVerification_Click(
            object sender, RoutedEventArgs e) =>
            RunSiteAction(
                i => _site.SubmitForVerification(
                    i.Id, Text(ActorBox), Text(ActionNoteBox), Now()),
                "قُدّم للتحقق");

        private void CloseSite_Click(object sender, RoutedEventArgs e) =>
            RunSiteAction(
                i => _site.Close(
                    i.Id, Text(ActorBox), Text(ActionNoteBox), Now()),
                "أُغلق");

        private void RejectVerification_Click(
            object sender, RoutedEventArgs e) =>
            RunSiteAction(
                i => _site.RejectVerification(
                    i.Id, Text(ActorBox), Text(ActionNoteBox), Now()),
                "رُفض تحقق");

        private void Reassign_Click(object sender, RoutedEventArgs e) =>
            RunSiteAction(
                i => _site.Reassign(
                    i.Id, Text(ActorBox), Text(ReassignBox),
                    Text(ActionNoteBox), Now()),
                "أُعيد إسناد");

        private void ExtendDue_Click(object sender, RoutedEventArgs e)
        {
            if (ActionDuePicker.SelectedDate is not { } due)
            {
                SetStatus("رُفض: الاستحقاق الجديد مطلوب.");
                return;
            }
            RunSiteAction(
                i => _site.ExtendDueDate(
                    i.Id, Text(ActorBox), DateOnly.FromDateTime(due),
                    Text(ActionNoteBox), Now()),
                "مُدّد استحقاق");
        }

        private void CancelSite_Click(object sender, RoutedEventArgs e) =>
            RunSiteAction(
                i => _site.Cancel(
                    i.Id, Text(ActorBox), Text(ActionNoteBox), Now()),
                "أُلغي");

        private void ReopenSite_Click(object sender, RoutedEventArgs e)
        {
            if (ActionDuePicker.SelectedDate is not { } due)
            {
                SetStatus("رُفض: استحقاق إعادة الفتح مطلوب.");
                return;
            }
            RunSiteAction(
                i => _site.Reopen(
                    i.Id, Text(ActorBox), Text(ActionNoteBox),
                    DateOnly.FromDateTime(due), Now()),
                "أُعيد فتح");
        }

        private static string EvidenceKindArabic(SiteEvidenceKind kind) =>
            kind switch
            {
                SiteEvidenceKind.Photo => "صورة",
                SiteEvidenceKind.Document => "مستند",
                SiteEvidenceKind.Drawing => "رسم",
                SiteEvidenceKind.WrittenAnswer => "رد مكتوب",
                SiteEvidenceKind.InspectionReport => "تقرير معاينة",
                _ => kind.ToString()
            };

        private static string ActionArabic(SiteControlAction action) =>
            action switch
            {
                SiteControlAction.Created => "إنشاء",
                SiteControlAction.Submitted => "إرسال",
                SiteControlAction.Started => "بدء تنفيذ",
                SiteControlAction.Reassigned => "إعادة إسناد",
                SiteControlAction.DueDateExtended => "تمديد استحقاق",
                SiteControlAction.EvidenceAdded => "إضافة دليل",
                SiteControlAction.SubmittedForVerification => "تقديم للتحقق",
                SiteControlAction.VerificationRejected => "رفض تحقق",
                SiteControlAction.Closed => "إغلاق",
                SiteControlAction.Cancelled => "إلغاء",
                SiteControlAction.Reopened => "إعادة فتح",
                _ => action.ToString()
            };

        // ---------- حفظ بنود الضبط الدائم (كيانات Plan4) ----------

        private string PersistSiteItemNote(SiteControlItem item)
        {
            try
            {
                PersistSiteItem(item);
                return "حُفظ البند دائمًا في كيانات Plan4 لضبط الموقع.";
            }
            catch (Exception ex)
            {
                return "تنبيه: لم يُحفظ البند في قاعدة Plan4 (" + ex.Message +
                       ") — يبقى في ذاكرة الصفحة فقط ويُعاد حفظه كاملًا مع أول إجراء ناجح تالٍ.";
            }
        }

        /// <summary>
        /// حفظ بند بحالته الحالية كاملة (صف البند + أدلته
        /// برقمها + سجله بتسلسله) في معاملة حفظ واحدة.
        /// كود الصف المحفوظ لا يُستبدل أبدًا بكود السجل إن
        /// اختلفا، وهوية الدليل برقمه داخل البند فلا تتغير
        /// معرّفات الأدلة القائمة عند كل حفظ.
        /// </summary>
        private void PersistSiteItem(SiteControlItem item)
        {
            Guid persistedId = _persistedIdByRegisterId.TryGetValue(
                item.Id, out var mapped) ? mapped : item.Id;
            using var context =
                AppDbContextFactory.Default.CreateDbContext();
            var entity = context.Plan4SiteControlItems
                .Include(e => e.Evidence)
                .Include(e => e.History)
                .FirstOrDefault(e => e.Id == persistedId);
            var nowUtc = DateTime.UtcNow;
            if (entity is null)
            {
                entity = new Plan4SiteControlItemEntity
                {
                    Id = persistedId,
                    CompanyId = Plan4CompanyId,
                    Code = item.Code,
                    CreatedAtUtc = item.CreatedAt.UtcDateTime
                };
                context.Plan4SiteControlItems.Add(entity);
            }
            entity.Kind = (int)item.Kind;
            entity.ProjectRef = item.ProjectRef;
            entity.Title = item.Title;
            entity.Description = item.Description;
            entity.Location = item.Location;
            entity.RaisedBy = item.RaisedBy;
            entity.Responsible = item.Responsible;
            entity.Verifier = item.Verifier;
            entity.EscalationTo = item.EscalationTo;
            entity.DueDate = item.DueDate;
            entity.Priority = (int)item.Priority;
            entity.Status = (int)item.Status;
            entity.EvidenceBaseline = item.EvidenceBaseline;
            entity.RejectionCount = item.RejectionCount;
            entity.ReopenCount = item.ReopenCount;
            entity.ClosedAtUtc = item.ClosedAt?.UtcDateTime;
            entity.ClosedBy = item.ClosedBy;
            entity.ClosureNote = item.ClosureNote;
            entity.CancelReason = item.CancelReason;
            entity.RowVersion++;
            entity.UpdatedAtUtc = nowUtc;

            for (int i = 0; i < item.Evidence.Count; i++)
            {
                var evidence = item.Evidence[i];
                int number = i + 1;
                var row = entity.Evidence.FirstOrDefault(
                    e => e.EvidenceNumber == number);
                if (row is null)
                {
                    row = new Plan4SiteControlEvidenceEntity
                    {
                        Id = evidence.Id,
                        ItemId = entity.Id,
                        EvidenceNumber = number
                    };
                    entity.Evidence.Add(row);
                }
                row.Kind = (int)evidence.Kind;
                row.Reference = evidence.Reference;
                row.Description = evidence.Description;
                row.AddedBy = evidence.AddedBy;
                row.AddedAtUtc = evidence.AddedAt.UtcDateTime;
            }

            for (int i = 0; i < item.History.Count; i++)
            {
                var entry = item.History[i];
                int sequence = i + 1;
                var row = entity.History.FirstOrDefault(
                    h => h.Sequence == sequence);
                if (row is null)
                {
                    row = new Plan4SiteControlHistoryEntity
                    {
                        ItemId = entity.Id,
                        Sequence = sequence
                    };
                    entity.History.Add(row);
                }
                row.AtUtc = entry.At.UtcDateTime;
                row.Actor = entry.Actor;
                row.Action = (int)entry.Action;
                row.FromStatus = (int)entry.FromStatus;
                row.ToStatus = (int)entry.ToStatus;
                row.Note = entry.Note;
            }

            context.SaveChanges();
            _persistedIdByRegisterId[item.Id] = persistedId;
        }

        /// <summary>
        /// قراءة البنود المحفوظة وإعادة تشغيل سجل كل بند
        /// عبر محرك الانتقالات نفسه بترتيب كوده داخل نوعه،
        /// فتعود الحالة والأدلة وحدّ الأدلة والعدادات من
        /// المنطق لا من نسخ يدوي. المسؤول/الاستحقاق
        /// الابتدائيان يُستخرجان من أول إعادة إسناد/تمديد
        /// في السجل (صيغ ملاحظات المحرك ثابتة)، وإن كان
        /// أول تغيير استحقاق إعادةَ فتح فالابتدائي يوم
        /// الإنشاء إذ لا مقارنة عليه قبلها. أي خطوة ترفض
        /// توقف إعادة تشغيل بندها وحده: يظهر جزئيًا موسومًا
        /// في التنبيه وتُحجب إجراءاته.
        /// </summary>
        private void LoadPersistedSiteItems()
        {
            try
            {
                List<Plan4SiteControlItemEntity> entities;
                using (var context =
                       AppDbContextFactory.Default.CreateDbContext())
                {
                    entities = context.Plan4SiteControlItems
                        .AsNoTracking()
                        .Include(e => e.Evidence)
                        .Include(e => e.History)
                        .Where(e => e.CompanyId == Plan4CompanyId)
                        .ToList();
                }
                if (entities.Count == 0)
                {
                    _sitePersistenceNote =
                        "حفظ Plan4 لبنود الضبط: لا بنود محفوظة بعد — " +
                        "حالة فارغة صادقة، وأول بند يُنشأ يُحفظ دائمًا.";
                    return;
                }

                var failures = new List<string>();
                int restored = 0;
                foreach (var entity in entities
                             .OrderBy(e => e.Kind)
                             .ThenBy(e => CodeSequence(e.Code))
                             .ThenBy(e => e.Code, StringComparer.Ordinal))
                {
                    string? failure = ReplayPersistedItem(entity);
                    if (failure is null)
                        restored++;
                    else
                        failures.Add($"{entity.Code}: {failure}");
                }
                _sitePersistenceNote =
                    $"حفظ Plan4 لبنود الضبط: استُرجع {restored} بند محفوظ " +
                    "بإعادة تشغيل سجله عبر محرك الانتقالات." +
                    (failures.Count == 0
                        ? string.Empty
                        : $" تعذّر استرجاع {failures.Count} كاملًا وإجراءاتها محجوبة: " +
                          string.Join("؛ ", failures.Take(5)) +
                          (failures.Count > 5
                              ? $"؛ و{failures.Count - 5} أخرى."
                              : "."));
            }
            catch (Exception ex)
            {
                _sitePersistenceNote =
                    "تعذّرت قراءة بنود الضبط المحفوظة في Plan4: " +
                    ex.Message +
                    " — السجل يبدأ فارغًا بلا بنود مخترعة، وأي بند " +
                    "جديد سيحاول الحفظ ويعلن نتيجته.";
            }
        }

        private static int CodeSequence(string code)
        {
            int dash = code.LastIndexOf('-');
            return dash >= 0
                   && int.TryParse(code[(dash + 1)..], out int sequence)
                ? sequence
                : int.MaxValue;
        }

        private static DateTimeOffset UtcOffset(DateTime utc) =>
            new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

        private string? ReplayPersistedItem(
            Plan4SiteControlItemEntity entity)
        {
            var history = entity.History
                .OrderBy(h => h.Sequence).ToList();
            var evidence = entity.Evidence
                .OrderBy(e => e.EvidenceNumber).ToList();
            var createdAt = UtcOffset(entity.CreatedAtUtc);

            string initialResponsible = entity.Responsible;
            var firstReassign = history.FirstOrDefault(h =>
                h.Action == (int)SiteControlAction.Reassigned);
            if (firstReassign?.Note is { } reassignNote
                && TryParseReassignNote(reassignNote,
                    out _, out string oldResponsible, out _))
                initialResponsible = oldResponsible;

            DateOnly initialDue = entity.DueDate;
            var firstDueChange = history.FirstOrDefault(h =>
                h.Action == (int)SiteControlAction.DueDateExtended
                || h.Action == (int)SiteControlAction.Reopened);
            if (firstDueChange is not null
                && firstDueChange.Action
                    == (int)SiteControlAction.DueDateExtended
                && firstDueChange.Note is { } extendNote
                && TryParseExtendNote(extendNote,
                    out _, out DateOnly oldDue, out _))
                initialDue = oldDue;
            else if (firstDueChange is not null)
                initialDue = DateOnly.FromDateTime(
                    entity.CreatedAtUtc);

            var created = _site.Create(new SiteControlCreateRequest(
                Kind: (SiteItemKind)entity.Kind,
                ProjectRef: entity.ProjectRef,
                Title: entity.Title,
                Description: entity.Description,
                Location: entity.Location,
                RaisedBy: entity.RaisedBy,
                Responsible: initialResponsible,
                Verifier: entity.Verifier,
                EscalationTo: entity.EscalationTo,
                DueDate: initialDue,
                Priority: (SiteItemPriority)entity.Priority),
                createdAt);
            if (!created.Success)
                return "رفض المحرك إعادة إنشائه: " + created.Message;

            Guid registerId = created.Value!.Id;
            _persistedIdByRegisterId[registerId] = entity.Id;
            int evidenceIndex = 0;
            foreach (var entry in history.Skip(1))
            {
                var at = UtcOffset(entry.AtUtc);
                var action = (SiteControlAction)entry.Action;
                SiteControlResult<SiteControlItem> result;
                switch (action)
                {
                    case SiteControlAction.Submitted:
                        result = _site.Submit(
                            registerId, entry.Actor, at);
                        break;
                    case SiteControlAction.Started:
                        result = _site.Start(
                            registerId, entry.Actor, at);
                        break;
                    case SiteControlAction.Reassigned:
                        if (!TryParseReassignNote(
                                entry.Note ?? string.Empty,
                                out string reassignReason,
                                out _, out string newResponsible))
                            return BlockReplay(registerId,
                                "ملاحظة إعادة إسناد غير قابلة للقراءة: "
                                + entry.Note);
                        result = _site.Reassign(registerId,
                            entry.Actor, newResponsible,
                            reassignReason, at);
                        break;
                    case SiteControlAction.DueDateExtended:
                        if (!TryParseExtendNote(
                                entry.Note ?? string.Empty,
                                out string extendReason,
                                out _, out DateOnly newDue))
                            return BlockReplay(registerId,
                                "ملاحظة تمديد غير قابلة للقراءة: "
                                + entry.Note);
                        result = _site.ExtendDueDate(registerId,
                            entry.Actor, newDue, extendReason, at);
                        break;
                    case SiteControlAction.EvidenceAdded:
                        if (evidenceIndex >= evidence.Count)
                            return BlockReplay(registerId,
                                "سجل دليل بلا صف دليل مقابل.");
                        var ev = evidence[evidenceIndex++];
                        result = _site.AddEvidence(registerId,
                            entry.Actor,
                            (SiteEvidenceKind)ev.Kind,
                            ev.Reference, ev.Description, at);
                        break;
                    case SiteControlAction.SubmittedForVerification:
                        result = _site.SubmitForVerification(
                            registerId, entry.Actor,
                            entry.Note ?? string.Empty, at);
                        break;
                    case SiteControlAction.VerificationRejected:
                        result = _site.RejectVerification(
                            registerId, entry.Actor,
                            entry.Note ?? string.Empty, at);
                        break;
                    case SiteControlAction.Closed:
                        result = _site.Close(registerId,
                            entry.Actor,
                            entry.Note ?? string.Empty, at);
                        break;
                    case SiteControlAction.Cancelled:
                        result = _site.Cancel(registerId,
                            entry.Actor,
                            entry.Note ?? string.Empty, at);
                        break;
                    case SiteControlAction.Reopened:
                        if (!TryParseReopenNote(
                                entry.Note ?? string.Empty,
                                out string reopenReason,
                                out DateOnly reopenDue))
                            return BlockReplay(registerId,
                                "ملاحظة إعادة فتح غير قابلة للقراءة: "
                                + entry.Note);
                        result = _site.Reopen(registerId,
                            entry.Actor, reopenReason,
                            reopenDue, at);
                        break;
                    default:
                        return BlockReplay(registerId,
                            $"إجراء سجل غير معروف ({entry.Action}).");
                }
                if (!result.Success)
                    return BlockReplay(registerId,
                        $"رفض المحرك خطوة {action}: {result.Message}");
            }

            var restoredItem = _site.Get(registerId);
            if (restoredItem is null
                || (int)restoredItem.Status != entity.Status)
                return BlockReplay(registerId,
                    "الحالة المسترجعة لا تطابق المحفوظة.");
            return null;
        }

        private string BlockReplay(Guid registerId, string reason)
        {
            _replayBlockedRegisterIds.Add(registerId);
            return reason;
        }

        private static bool TryParseReassignNote(
            string note, out string reason,
            out string oldResponsible, out string newResponsible)
        {
            var match = Regex.Match(note,
                @"^(.*) \(من (.+) إلى (.+)\)$");
            reason = match.Success ? match.Groups[1].Value : string.Empty;
            oldResponsible = match.Success
                ? match.Groups[2].Value : string.Empty;
            newResponsible = match.Success
                ? match.Groups[3].Value : string.Empty;
            return match.Success;
        }

        private static bool TryParseExtendNote(
            string note, out string reason,
            out DateOnly oldDue, out DateOnly newDue)
        {
            var match = Regex.Match(note,
                @"^(.*) \(من (\d{4}-\d{2}-\d{2}) إلى (\d{4}-\d{2}-\d{2})\)$");
            reason = match.Success ? match.Groups[1].Value : string.Empty;
            oldDue = default;
            newDue = default;
            return match.Success
                   && DateOnly.TryParseExact(match.Groups[2].Value,
                       "yyyy-MM-dd", CultureInfo.InvariantCulture,
                       DateTimeStyles.None, out oldDue)
                   && DateOnly.TryParseExact(match.Groups[3].Value,
                       "yyyy-MM-dd", CultureInfo.InvariantCulture,
                       DateTimeStyles.None, out newDue);
        }

        private static bool TryParseReopenNote(
            string note, out string reason, out DateOnly newDue)
        {
            var match = Regex.Match(note,
                @"^(.*) \(استحقاق جديد (\d{4}-\d{2}-\d{2})\)$");
            reason = match.Success ? match.Groups[1].Value : string.Empty;
            newDue = default;
            return match.Success
                   && DateOnly.TryParseExact(match.Groups[2].Value,
                       "yyyy-MM-dd", CultureInfo.InvariantCulture,
                       DateTimeStyles.None, out newDue);
        }

        // ---------- الرسومات المضبوطة الإصدارات ----------

        private ControlledRevisionSnapshot? SelectedDrawing() =>
            (DrawingGrid.SelectedItem as DrawingRow) is { } row
                ? _drawings.GetById(row.Id)
                : null;

        private byte[] ContentBytes() =>
            Encoding.UTF8.GetBytes(DrawingContentBox.Text);

        private bool TryFingerprintMode(out string sha, out long length)
        {
            sha = Text(FingerprintBox);
            length = 0;
            if (sha.Length == 0)
                return false;
            if (!long.TryParse(Text(ContentLengthBox),
                    NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out length))
            {
                SetStatus("رُفض: حجم المحتوى بالبايت مطلوب مع البصمة الجاهزة.");
                sha = string.Empty;
            }
            return true;
        }

        private void RegisterDrawing_Click(object sender, RoutedEventArgs e)
        {
            var before = _drawings.SnapshotAll();
            ControlledRevisionResult<ControlledRevisionSnapshot> result;
            if (TryFingerprintMode(out var sha, out var length))
            {
                if (sha.Length == 0)
                    return;
                result = _drawings.RegisterRevisionWithFingerprint(
                    Text(DocCodeBox), Text(DocTitleBox),
                    SelectedTag<ControlledDocumentKind>(DocKindCombo),
                    Text(RevisionLabelBox), sha, length,
                    Text(CreatedByBox), Now());
            }
            else
            {
                result = _drawings.RegisterRevision(
                    Text(DocCodeBox), Text(DocTitleBox),
                    SelectedTag<ControlledDocumentKind>(DocKindCombo),
                    Text(RevisionLabelBox), ContentBytes(),
                    Text(CreatedByBox), Now());
            }
            ShowDrawingResult(result, before);
        }

        private void ReplaceDrawing_Click(object sender, RoutedEventArgs e)
        {
            var before = _drawings.SnapshotAll();
            ControlledRevisionResult<ControlledRevisionSnapshot> result;
            if (TryFingerprintMode(out var sha, out var length))
            {
                if (sha.Length == 0)
                    return;
                result = _drawings.ReplaceCurrentWithFingerprint(
                    Text(DocCodeBox), Text(RevisionLabelBox), sha, length,
                    Text(CreatedByBox), Text(ApproverBox), Now());
            }
            else
            {
                result = _drawings.ReplaceCurrent(
                    Text(DocCodeBox), Text(RevisionLabelBox), ContentBytes(),
                    Text(CreatedByBox), Text(ApproverBox), Now());
            }
            ShowDrawingResult(result, before);
        }

        private void ShowDrawingResult(
            ControlledRevisionResult<ControlledRevisionSnapshot> result,
            IReadOnlyList<ControlledRevisionSnapshot> before)
        {
            if (!result.Success)
            {
                SetStatus("رُفض: " + result.Message);
                return;
            }
            if (!TryPersistDrawings(before, out string? error))
            {
                RefreshDrawings(null);
                SetStatus(
                    "لم يُحفظ إجراء الرسم دائمًا فتراجع: "
                    + error);
                return;
            }
            RefreshDrawings(result.Value!.Id);
            SetStatus(result.Message +
                      $" ({result.Value.DocumentCode} / " +
                      $"{result.Value.RevisionLabel})"
                      + " — محفوظ دائمًا ويبقى بعد إغلاق الصفحة.");
        }

        private void RunDrawingAction(
            Func<ControlledRevisionSnapshot,
                ControlledRevisionResult<ControlledRevisionSnapshot>> action)
        {
            var revision = SelectedDrawing();
            if (revision is null)
            {
                SetStatus("اختر إصدارًا من السجل أولًا.");
                return;
            }
            var before = _drawings.SnapshotAll();
            ShowDrawingResult(action(revision), before);
        }

        private void SubmitDrawing_Click(object sender, RoutedEventArgs e) =>
            RunDrawingAction(r => _drawings.SubmitForReview(
                r.Id, Text(ApproverBox), Now()));

        private void ApproveDrawing_Click(object sender, RoutedEventArgs e) =>
            RunDrawingAction(r => _drawings.Approve(
                r.Id, Text(ApproverBox), Now()));

        private void RejectDrawing_Click(object sender, RoutedEventArgs e) =>
            RunDrawingAction(r => _drawings.Reject(
                r.Id, Text(ApproverBox), Text(DrawingReasonBox), Now()));

        private void CancelDrawing_Click(object sender, RoutedEventArgs e) =>
            RunDrawingAction(r => _drawings.Cancel(
                r.Id, Text(ApproverBox), Text(DrawingReasonBox), Now()));

        private void CheckExecutable_Click(object sender, RoutedEventArgs e)
        {
            var revision = SelectedDrawing();
            if (revision is null)
            {
                SetStatus("اختر إصدارًا من السجل أولًا.");
                return;
            }
            byte[]? presented = PresentedContentBox.Text.Length == 0
                ? null
                : Encoding.UTF8.GetBytes(PresentedContentBox.Text);
            var decision = _drawings.CheckExecutable(revision.Id, presented);
            DrawingDetailText.Text =
                $"قرار تنفيذ {revision.DocumentCode} / " +
                $"{revision.RevisionLabel}: " +
                (decision.Allowed ? "مسموح — " : "ممنوع — ") +
                decision.Message;
            SetStatus(DrawingDetailText.Text);
        }

        private void RefreshDrawings_Click(object sender, RoutedEventArgs e) =>
            RefreshDrawings(SelectedDrawing()?.Id);

        private void RefreshDrawings(Guid? keepId)
        {
            var all = _drawings.SnapshotAll();
            var current = _drawings.ListCurrent();
            var violations = _drawings.ValidateInvariants();
            DrawingSummaryText.Text =
                $"إصدارات مسجلة {all.Count}، مستندات لها إصدار حالي معتمد " +
                $"{current.Count}" +
                (current.Count == 0
                    ? "."
                    : ": " + string.Join("، ", current.Select(c =>
                        $"{c.DocumentCode} / {c.RevisionLabel}")) + ".") +
                (violations.Count == 0
                    ? " ثوابت السجل سليمة."
                    : " مخالفات ثوابت: " + string.Join("؛ ", violations));
            DrawingGrid.ItemsSource = all.Select(r => new DrawingRow(
                r.Id, r.DocumentCode, r.DocumentTitle,
                r.Kind == ControlledDocumentKind.Drawing ? "رسم" : "مستند",
                r.RevisionLabel, r.RevisionNumber,
                ControlledRevisionRegistry.StatusAr(r.Status),
                r.IsCurrent ? "حالي" : "—",
                r.Sha256.Length > 12 ? r.Sha256[..12] + "…" : r.Sha256,
                r.ContentLength, r.CreatedBy, r.ApprovedBy ?? "—"))
                .ToList();
            DrawingGrid.SelectedItem = DrawingGrid.Items.Cast<DrawingRow>()
                .FirstOrDefault(r => r.Id == keepId);
            if (DrawingGrid.SelectedItem is null)
            {
                DrawingDetailText.Text = all.Count == 0
                    ? "لا إصدارات مسجلة بعد؛ سجّل إصدارًا مسودة من الأعلى."
                    : "اختر إصدارًا لعرض تفاصيله وقرار تنفيذه.";
            }
        }

        private void DrawingGrid_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            var revision = SelectedDrawing();
            if (revision is null)
                return;
            if (DocCodeBox.Text.Trim().Length == 0)
                DocCodeBox.Text = revision.DocumentCode;
            if (DocTitleBox.Text.Trim().Length == 0)
                DocTitleBox.Text = revision.DocumentTitle;
            var history = _drawings.History(revision.DocumentCode);
            var current = _drawings.GetCurrent(revision.DocumentCode);
            var decision = _drawings.CheckExecutable(revision.Id);
            DrawingDetailText.Text =
                $"{revision.DocumentCode} — «{revision.DocumentTitle}»، " +
                $"إصدار {revision.RevisionLabel} " +
                $"(رقم {revision.RevisionNumber} من {history.Count})، " +
                $"الحالة {ControlledRevisionRegistry.StatusAr(revision.Status)}" +
                (revision.IsCurrent ? " وهو الحالي الوحيد" : "") +
                $"، أنشأه {revision.CreatedBy}" +
                (revision.ApprovedBy is null
                    ? ""
                    : $" واعتمده {revision.ApprovedBy}") +
                (revision.RejectionReason is null
                    ? ""
                    : $"، سبب الرفض: {revision.RejectionReason}") +
                (revision.CancellationReason is null
                    ? ""
                    : $"، سبب الإلغاء: {revision.CancellationReason}") +
                (current is null
                    ? "، لا إصدار حاليًا لهذا المستند."
                    : $"، الحالي المعتمد: {current.RevisionLabel}.") +
                Environment.NewLine +
                "قرار التنفيذ الآن: " +
                (decision.Allowed ? "مسموح — " : "ممنوع — ") +
                decision.Message +
                Environment.NewLine +
                "البصمة الكاملة: " + revision.Sha256;
        }

        // ---------- معاملات التراخيص ----------

        private LicenseCaseInstance? SelectedCase() =>
            SelectedTag<LicenseCaseInstance>(CaseCombo);

        private void CreateCase_Click(object sender, RoutedEventArgs e)
        {
            var template = SelectedTag<LicenseCaseTemplate>(TemplateCombo);
            if (template is null)
            {
                SetStatus("اختر قالب معاملة أولًا.");
                return;
            }
            try
            {
                // موجة 2 (41): حقن تسعير مدينة×نشاط وأتعاب
                // العقد قبل الفتح، وحفظ عميل/عقد/مدينة/نشاط
                // مع المعاملة فلا يضيع الربط عند الاسترجاع.
                var injection = BuildLicensePricingInjection();
                var pricedTemplate =
                    LicenseCaseTemplates.GetByCode(
                        template.Code, injection.FeeAmounts)
                    ?? template;
                var before = CaptureCases();
                var instance = new LicenseCaseInstance(
                    pricedTemplate, Text(CaseRefBox), Now(),
                    SelectedLicenseClientId(),
                    SelectedLicenseContractId(),
                    SelectedTag<int?>(LicenseCityCombo),
                    SelectedTag<int?>(LicenseActivityCombo));
                _cases.Add(instance);
                if (!TryPersistCases(before, out string? error))
                {
                    RefreshLicense();
                    SetStatus(
                        "لم تُحفظ المعاملة دائمًا فلم تُفتح: "
                        + error);
                    return;
                }
                RefreshLicense(instance);
                SetStatus($"فُتحت معاملة «{instance.CaseReference}» من قالب " +
                          $"«{template.TitleAr}»؛ الخطوات الجاهزة للبدء: " +
                          string.Join("، ", instance.NextAvailableSteps()
                              .Select(s => s.Template.TitleAr)) + ". " +
                          string.Join(" ", injection.Notes));
            }
            catch (ArgumentException ex)
            {
                SetStatus("رُفض فتح المعاملة: " + ex.Message);
            }
        }

        private void CaseCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (!_loading)
                RefreshLicense(SelectedCase());
        }

        private void RefreshLicense(LicenseCaseInstance? keep = null)
        {
            keep ??= SelectedCase();
            _loading = true;
            CaseCombo.ItemsSource = _cases.Select(c => new ComboBoxItem
            {
                Content = $"{c.CaseReference} — {c.Template.TitleAr} — " +
                          CaseStatusArabic(c.Status),
                Tag = c
            }).ToList();
            CaseCombo.SelectedItem = CaseCombo.Items.Cast<ComboBoxItem>()
                .FirstOrDefault(i => ReferenceEquals(i.Tag, keep))
                ?? CaseCombo.Items.Cast<ComboBoxItem>().LastOrDefault();
            _loading = false;

            var instance = SelectedCase();
            if (instance is null)
            {
                LicenseSummaryText.Text =
                    "افتح معاملة من قالب لعرض خطواتها ورسومها.";
                StepsGrid.ItemsSource = Array.Empty<StepRow>();
                FeesGrid.ItemsSource = Array.Empty<FeeRow>();
                return;
            }
            var now = Now();
            var fees = instance.FeeSummary();
            var readiness = instance.AssessClose(now);
            string Titles(IEnumerable<string> codes) =>
                string.Join("، ", codes.Select(code =>
                    instance.FindStep(code)?.Template.TitleAr ?? code));
            LicenseSummaryText.Text =
                $"معاملة «{instance.CaseReference}» — {instance.Template.TitleAr}" +
                (instance.ClientId.HasValue
                    ? $"، عميل #{instance.ClientId.Value}"
                      + (instance.ProfessionalLicenseContractId.HasValue
                          ? $"، عقد ترخيص #{instance.ProfessionalLicenseContractId.Value}"
                          : string.Empty)
                    : "، بلا عميل مصرّح") + "، " +
                $"الحالة {CaseStatusArabic(instance.Status)}، إنجاز الخطوات " +
                $"الإلزامية {instance.MandatoryProgressPercent}%، الرسوم: " +
                $"إجمالي {Money(fees.Total)}، مسدد {Money(fees.Paid)}، " +
                $"مستحق {Money(fees.Outstanding)} (منه مستحق الآن " +
                $"{Money(fees.DueOutstanding)})." +
                Environment.NewLine +
                "جاهزة للبدء الآن: " +
                (instance.NextAvailableSteps().Count == 0
                    ? "لا شيء"
                    : string.Join("، ", instance.NextAvailableSteps()
                        .Select(s => s.Template.TitleAr))) +
                " — متأخرة عن مهلتها الداخلية: " +
                (readiness.OverdueStepCodes.Count == 0
                    ? "لا شيء"
                    : Titles(readiness.OverdueStepCodes)) + "." +
                Environment.NewLine +
                (readiness.CanClose
                    ? "المعاملة جاهزة للإغلاق."
                    : "الإغلاق ممنوع الآن" +
                      (readiness.BlockingMandatoryStepCodes.Count == 0
                          ? ""
                          : "؛ خطوات إلزامية مفتوحة: " +
                            Titles(readiness.BlockingMandatoryStepCodes)) +
                      (readiness.OutstandingBlockingFeeCodes.Count == 0
                          ? ""
                          : "؛ رسوم مانعة مستحقة: " +
                            string.Join("، ",
                                readiness.OutstandingBlockingFeeCodes)) +
                      ".") +
                (readiness.OpenOptionalStepCodes.Count == 0
                    ? ""
                    : " خطوات اختيارية مفتوحة لا تمنع الإغلاق: " +
                      Titles(readiness.OpenOptionalStepCodes) + ".") +
                // مهمة 41: مفتاح الربط المالي لكل رسم وتصنيفه؛
                // السداد يُسجَّل ماليًا مرة واحدة بهذا المفتاح
                // في ملاحظات الحركة، فلا يُحتسب مرتين، والرسم
                // الرسمي/الطرف الثالث أمانة لا أتعاب مكتب.
                (instance.Fees.Count == 0
                    ? string.Empty
                    : Environment.NewLine +
                      "الربط المالي (سجّل السداد مرة واحدة بالمفتاح): " +
                      string.Join("؛ ", instance.Fees.Select(f =>
                          f.Template.TitleAr + " [" +
                          LicenseFinancialLink.SourceKeyFor(
                              instance.CaseReference, f.Code) + "] " +
                          (LicenseFinancialLink.Classify(f.Template.Kind)
                              == LicenseFeeMoneyClass.OfficeIncome
                              ? "أتعاب مكتب"
                              : "أمانة عابرة ليست أتعابًا"))));

            var keepStep = (StepsGrid.SelectedItem as StepRow)?.Code;
            StepsGrid.ItemsSource = instance.Steps.Select(s => new StepRow(
                s.Code, s.Template.Order, s.Template.TitleAr,
                s.Template.IsMandatory ? "إلزامية" : "اختيارية",
                StepStatusArabic(s.Status),
                s.Template.ResponsibleRoleAr ?? "—", s.Template.SlaDays,
                s.DueAt?.ToString("yyyy-MM-dd") ?? "لم تُفعَّل",
                s.IsOverdue(now) ? "متأخرة" : "—",
                s.Template.DependsOnCodes.Count == 0
                    ? "—"
                    : Titles(s.Template.DependsOnCodes),
                s.BlockReasonAr ?? s.SkipReasonAr ?? "—"))
                .ToList();
            StepsGrid.SelectedItem = StepsGrid.Items.Cast<StepRow>()
                .FirstOrDefault(r => r.Code == keepStep);

            var keepFee = (FeesGrid.SelectedItem as FeeRow)?.Code;
            FeesGrid.ItemsSource = instance.Fees.Select(f => new FeeRow(
                f.Code, f.Template.TitleAr, FeeKindArabic(f.Template.Kind),
                instance.FindStep(f.StepCode)?.Template.TitleAr ?? f.StepCode,
                Money(f.Template.Amount), Money(f.PaidAmount),
                Money(f.Outstanding), FeeStatusArabic(f.Status),
                f.Template.BlocksClosure ? "نعم" : "لا",
                f.Template.IsWaivable ? "نعم" : "لا"))
                .ToList();
            FeesGrid.SelectedItem = FeesGrid.Items.Cast<FeeRow>()
                .FirstOrDefault(r => r.Code == keepFee);
        }

        /// <summary>
        /// تنفيذ إجراء معاملة وحفظه دائمًا عند نجاحه؛
        /// فشل الحفظ يسترجع المعاملات إلى ما قبل
        /// الإجراء فلا يبقى تعديل ذاكري كأنه محفوظ.
        /// </summary>
        private void RunLicenseAction(
            LicenseCaseInstance instance,
            Func<LicenseWorkflowResult> action)
        {
            var before = CaptureCases();
            var result = action();
            if (result.Success
                && !TryPersistCases(before, out string? error))
            {
                RefreshLicense();
                SetStatus(
                    "لم يُحفظ إجراء المعاملة دائمًا فتراجع: "
                    + error);
                return;
            }
            RefreshLicense(instance);
            SetStatus((result.Success ? "" : "رُفض: ")
                + result.MessageAr
                + (result.Success
                    ? " — محفوظ دائمًا ويبقى بعد إغلاق الصفحة."
                    : string.Empty));
        }

        private void RunStepAction(
            Func<LicenseCaseInstance, string, LicenseWorkflowResult> action)
        {
            var instance = SelectedCase();
            var step = StepsGrid.SelectedItem as StepRow;
            if (instance is null || step is null)
            {
                SetStatus("اختر معاملة وخطوة من جدول الخطوات أولًا.");
                return;
            }
            RunLicenseAction(instance,
                () => action(instance, step.Code));
        }

        private void StartStep_Click(object sender, RoutedEventArgs e) =>
            RunStepAction((c, code) => c.StartStep(code, Now()));

        private void CompleteStep_Click(object sender, RoutedEventArgs e) =>
            RunStepAction((c, code) => c.CompleteStep(code, Now()));

        private void SkipStep_Click(object sender, RoutedEventArgs e) =>
            RunStepAction((c, code) =>
                c.SkipStep(code, Text(StepReasonBox), Now()));

        private void BlockStep_Click(object sender, RoutedEventArgs e) =>
            RunStepAction((c, code) =>
                c.BlockStep(code, Text(StepReasonBox)));

        private void UnblockStep_Click(object sender, RoutedEventArgs e) =>
            RunStepAction((c, code) => c.UnblockStep(code, Now()));

        private void PayFee_Click(object sender, RoutedEventArgs e)
        {
            var instance = SelectedCase();
            var fee = FeesGrid.SelectedItem as FeeRow;
            if (instance is null || fee is null)
            {
                SetStatus("اختر معاملة ورسمًا من جدول الرسوم أولًا.");
                return;
            }
            if (!TryDecimal(Text(FeeAmountBox), out var amount))
            {
                SetStatus("رُفض: مبلغ السداد يجب أن يكون رقمًا.");
                return;
            }
            RunLicenseAction(instance, () =>
                instance.RecordFeePayment(fee.Code, amount, Now()));
        }

        private void WaiveFee_Click(object sender, RoutedEventArgs e)
        {
            var instance = SelectedCase();
            var fee = FeesGrid.SelectedItem as FeeRow;
            if (instance is null || fee is null)
            {
                SetStatus("اختر معاملة ورسمًا من جدول الرسوم أولًا.");
                return;
            }
            RunLicenseAction(instance, () =>
                instance.WaiveFee(fee.Code, Now()));
        }

        private void CloseCase_Click(object sender, RoutedEventArgs e)
        {
            var instance = SelectedCase();
            if (instance is null)
            {
                SetStatus("اختر معاملة أولًا.");
                return;
            }
            RunLicenseAction(instance, () =>
                instance.TryClose(Now()));
        }

        private void CancelCase_Click(object sender, RoutedEventArgs e)
        {
            var instance = SelectedCase();
            if (instance is null)
            {
                SetStatus("اختر معاملة أولًا.");
                return;
            }
            RunLicenseAction(instance, () =>
                instance.Cancel(Text(StepReasonBox), Now()));
        }

        // مهمة 41: ربط/مطابقة مالية فعلية محفوظة عبر
        // LicenseFinancialLinkService؛ لا حركة تُنشأ هنا.
        private void LinkFeeTransaction_Click(
            object sender, RoutedEventArgs e)
        {
            var instance = SelectedCase();
            var fee = FeesGrid.SelectedItem as FeeRow;
            if (instance is null || fee is null)
            {
                SetStatus("اختر معاملة ورسمًا من جدول الرسوم أولًا.");
                return;
            }
            if (!int.TryParse(Text(FeeTransactionIdBox),
                    out int transactionId) || transactionId <= 0)
            {
                SetStatus("رُفض: رقم الحركة المالية يجب أن يكون رقمًا موجبًا.");
                return;
            }
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                var result = LicenseFinancialLinkService
                    .LinkTransaction(
                        db, instance, fee.Code, transactionId,
                        instance.ClientId,
                        instance.ProfessionalLicenseContractId);
                LicenseFinanceText.Text = result.MessageAr
                    + (result.Success
                        ? " الربط محفوظ دائمًا."
                        : string.Empty);
                SetStatus(result.MessageAr);
            }
            catch (Exception ex)
            {
                SetStatus("تعذر الربط المالي: " + ex.Message);
            }
        }

        private void AutoLinkFees_Click(
            object sender, RoutedEventArgs e)
        {
            var instance = SelectedCase();
            if (instance is null)
            {
                SetStatus("اختر معاملة أولًا.");
                return;
            }
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                var (linked, issues) = LicenseFinancialLinkService
                    .AutoLinkBySourceKey(db, instance);
                LicenseFinanceText.Text =
                    $"رُبطت {linked} حركة جديدة بمفاتيح المصدر."
                    + (issues.Count == 0
                        ? string.Empty
                        : Environment.NewLine
                          + string.Join(Environment.NewLine, issues));
                SetStatus(LicenseFinanceText.Text);
            }
            catch (Exception ex)
            {
                SetStatus("تعذر الربط التلقائي: " + ex.Message);
            }
        }

        private void ReconcileFees_Click(
            object sender, RoutedEventArgs e)
        {
            var instance = SelectedCase();
            if (instance is null)
            {
                SetStatus("اختر معاملة أولًا.");
                return;
            }
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                var result = LicenseFinancialLinkService
                    .ReconcileCase(db, instance);
                var lines = result.Fees.Select(f =>
                    $"{f.FeeCode} [{f.SourceKey}] "
                    + (f.MoneyClass
                        == LicenseFeeMoneyClass.OfficeIncome
                        ? "أتعاب مكتب"
                        : "أمانة عابرة")
                    + $": مبلغ {Money(f.FeeAmount)}، مسدد معاملة "
                    + $"{Money(f.WorkflowPaid)}، مرتبط ماليًا "
                    + $"{Money(f.LinkedTotal)}، مستحق "
                    + $"{Money(f.Outstanding)}"
                    + (f.IsBalanced ? " ✓ متوازن" : " — غير متوازن"))
                    .ToList();
                lines.AddRange(result.PostingPlan.Select(plan =>
                    $"خطة تسجيل مرة واحدة: {plan.DescriptionAr} "
                    + $"بمبلغ {Money(plan.Amount)}"));
                lines.AddRange(result.Issues.Select(
                    issue => "⚠ " + issue));
                lines.Add(result.IsBalanced
                    ? "المطابقة المالية متوازنة بلا ازدواج."
                    : "المطابقة غير متوازنة بعد؛ الفروق معلنة أعلاه بلا تسوية صامتة.");
                LicenseFinanceText.Text = string.Join(
                    Environment.NewLine, lines);
                SetStatus("عُرضت المطابقة المالية للمعاملة.");
            }
            catch (Exception ex)
            {
                SetStatus("تعذرت المطابقة المالية: " + ex.Message);
            }
        }

        private static string StepStatusArabic(LicenseStepStatus status) =>
            status switch
            {
                LicenseStepStatus.NotStarted => "لم تبدأ",
                LicenseStepStatus.InProgress => "قيد التنفيذ",
                LicenseStepStatus.Blocked => "معلّقة",
                LicenseStepStatus.Completed => "مكتملة",
                LicenseStepStatus.Skipped => "متخطاة",
                LicenseStepStatus.Cancelled => "ملغاة",
                _ => status.ToString()
            };

        private static string CaseStatusArabic(LicenseCaseStatus status) =>
            status switch
            {
                LicenseCaseStatus.Open => "مفتوحة",
                LicenseCaseStatus.Closed => "مغلقة",
                LicenseCaseStatus.Cancelled => "ملغاة",
                _ => status.ToString()
            };

        private static string FeeStatusArabic(LicenseFeeStatus status) =>
            status switch
            {
                LicenseFeeStatus.Pending => "لم تستحق",
                LicenseFeeStatus.Due => "مستحقة",
                LicenseFeeStatus.PartiallyPaid => "مسددة جزئيًا",
                LicenseFeeStatus.Paid => "مسددة",
                LicenseFeeStatus.Waived => "معفاة",
                _ => status.ToString()
            };

        private static string FeeKindArabic(LicenseFeeKind kind) =>
            kind switch
            {
                LicenseFeeKind.Official => "رسم رسمي",
                LicenseFeeKind.Office => "أتعاب مكتب",
                LicenseFeeKind.ThirdParty => "طرف ثالث",
                _ => kind.ToString()
            };
    }
}
