// GlContent.xaml.cs
// [خطة 4 — موجة 5] صفحة المحاسبة العامة GL: ربط واجهة عربية
// RTL بمنطق Services/Plan4 كما هو — GlChartOfAccounts وGlLedger
// وGlJournalEntry للشجرة والقيد المزدوج والعكس، وStatementBuilder
// لميزان المراجعة والقوائم، وPlan4PeriodCloseEngine مع
// Plan4PeriodCloseChecklist لإقفال الفترة وحزمتها المجمدة.
// خطة 4 — 30/100: الدفتر الظلي محفوظ دائمًا لا رسمي:
// الشجرة والقيود الظلية الحقيقية (من OperationalShadowAdapter
// قراءة فقط من التشغيل) والقيود اليدوية والفترات تُحفظ في
// كيانات Plan4 GL عبر GlRepository وتُسترجع عند فتح الصفحة،
// ولا تفعيل رسمي ولا مساس بأي رقم قائم. قيد ظلي تغيّر مصدره
// بعد حفظه لا يُستبدل صامتًا: يبقى المحفوظ معروضًا ويظهر
// تنبيه بالتغيّر. المثال الجاهز وحده يبقى ذاكريًا موسومًا
// «تجريبي» ولا يُحفظ أبدًا، والوقائع غير المربوطة (جرد
// خزينة، أستاذ مساعد تفصيلي، نسخة احتياطية) لا تُفترض
// ناجحة بل تبقى معلقة/فاشلة حتى إقرار تجريبي موسوم.
// مهمتا 27 و30: حزم الإقفال المجمدة ببصماتها وقوائمها
// وأرصدتها محفوظة دائمًا في AppMetaEntries عبر
// Plan4MetaJsonStore وتُسترجع وتُتحقق بصمتها عند فتح
// الصفحة، فلا حزمة تختفي بإغلاقها؛ المثال التجريبي
// والإقرارات التجريبية وحدها ذاكرية صريحة موسومة
// مطفأة افتراضيًا.
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.PeriodClose;
using SimpleAccountingAppNew.Services.Plan4.Statements;

namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class GlContent : UserControl
    {
        private readonly GlChartOfAccounts _chart =
            GlChartOfAccounts.DefaultProposedChart();
        private readonly GlLedger _ledger;
        private readonly Plan4PeriodCloseEngine _closeEngine =
            new Plan4PeriodCloseEngine();
        private readonly List<GlJournalLine> _draftLines = new();
        private IReadOnlyList<Plan4ChecklistItem> _checklist =
            Array.Empty<Plan4ChecklistItem>();
        private int _nextEntryNumber = 1;

        // نتيجة التشغيل الظلي الحقيقي عند فتح الصفحة (قراءة
        // فقط، مرة واحدة) ومعرّفات قيوده المرحّلة في دفتر
        // الصفحة، حتى تُوسم حقيقيةً في كل عرض ولا تُعكس يدويًا.
        // غياب النتيجة يعني فشل القراءة، وسببه في _shadowStatus.
        private OperationalShadowResult? _shadow;
        private readonly HashSet<string> _shadowEntryIds =
            new(StringComparer.Ordinal);
        private readonly HashSet<string> _demoEntryIds =
            new(StringComparer.Ordinal);
        private string _shadowStatus =
            "لم تُقرأ البيانات الحقيقية بعد.";

        // الحفظ الظلي الدائم في كيانات Plan4 GL عبر
        // GlRepository على AppDbContext نفسه (جداول Plan4*
        // من ترحيلها الإضافي). CompanyId=1: ملف القاعدة
        // الواحد شركة واحدة في تصميم البرنامج القائم.
        private const long Plan4CompanyId = 1;
        private readonly GlRepository _glRepository = new(
            () => AppDbContextFactory.Default.CreateDbContext());
        private readonly HashSet<string> _savedEntryIds =
            new(StringComparer.Ordinal);
        private readonly Dictionary<Plan4PeriodId, GlPeriodEntity>
            _savedPeriods = new();
        // حزم الإقفال المجمدة المحفوظة دائمًا ببصماتها
        // (مهمتا 27 و30)، مفتاحها الفترة.
        private readonly Dictionary<Plan4PeriodId,
            FrozenPackageSnapshot> _savedPackages = new();
        private string _persistenceNote =
            "حفظ Plan4 الظلي: لم يُفحص بعد.";

        public GlContent()
        {
            _ledger = new GlLedger(_chart);
            InitializeComponent();
            // شريط الوسم ظاهر دائمًا: الدليل مقترح غير مفعّل
            // رسميًا، والظلي محفوظ دائمًا في Plan4 لا رسمي،
            // والمثال الجاهز وحده ذاكري موسوم «تجريبي».
            DemoBanner.Visibility = Visibility.Visible;
            if (DemoBanner.Child is TextBlock bannerText)
                bannerText.Text =
                    "الدليل مقترح غير مفعّل رسميًا. القيود الظلية " +
                    "الحقيقية من بيانات التشغيل والقيود اليدوية " +
                    "والفترات محفوظة دائمًا في كيانات Plan4 GL " +
                    "(دفتر ظلي محفوظ، لا رسمي) ولا تمس أي رقم " +
                    "قائم؛ تصحيح الظلي من مصدره، وإن تغيّر المصدر " +
                    "بعد الحفظ ظهر تنبيه وبقي المحفوظ معروضًا. " +
                    "المثال الجاهز وحده موسوم «تجريبي» ويعيش في " +
                    "ذاكرة الصفحة فقط ولا يُحفظ أبدًا.";
            AsOfPicker.SelectedDate = DateTime.Today;
            EntryDatePicker.SelectedDate = DateTime.Today;
            LoadOperationalShadow();
            AsOfPicker.SelectedDateChanged += (_, _) => RefreshView();
            BuildChartTree();
            BuildAccountCombo();
            RefreshView();
            // RefreshView يكتب StatusText عند فشل العرض وحده؛
            // بلا فشل يظهر ملخص القراءة الحقيقية كاملًا.
            if (!StatusText.Text.StartsWith(
                    "تعذر تحديث العرض", StringComparison.Ordinal))
                StatusText.Text = _shadowStatus;
        }

        // ---------- الظلي الحقيقي المحفوظ (لا رسمي) ----------

        /// <summary>
        /// تشغيل مستودع Plan4 GL المتزامن من واجهة WPF بلا
        /// تجميد: العمل كله على خيط خلفي بلا سياق تزامن،
        /// فلا انتظار على خيط الواجهة لاستمرارية تعود إليه.
        /// </summary>
        private static T Sync<T>(Func<Task<T>> work) =>
            Task.Run(work).GetAwaiter().GetResult();

        /// <summary>
        /// عند فتح الصفحة: حفظ الشجرة المقترحة في Plan4،
        /// استرجاع القيود والفترات المحفوظة إلى دفتر
        /// الصفحة ومحرك الإقفال، ثم تشغيل
        /// OperationalShadowAdapter على بيانات التشغيل
        /// الحقيقية قراءة فقط وحفظ قيوده الظلية الجديدة
        /// دائمًا (ظلي محفوظ لا رسمي). قيد ظلي محفوظ سابقًا
        /// لا يُرحَّل ثانية؛ إن تغيّر مصدره عن المحفوظ ظهر
        /// تنبيه وبقي المحفوظ هو المعروض. فشل الحفظ أو
        /// القراءة لا يُسقط الصفحة ويظهر سببه صراحة،
        /// والمثال التجريبي الموسوم يبقى ذاكريًا وحده.
        /// </summary>
        private void LoadOperationalShadow()
        {
            var persistenceIssues = new List<string>();
            int restoredEntries = 0;
            try
            {
                Sync(() => _glRepository.SaveChartAsync(
                    Plan4CompanyId, _chart));
                var savedEntries = Sync(() =>
                    _glRepository.ListEntriesAsync(Plan4CompanyId));
                restoredEntries = RestoreSavedEntries(
                    savedEntries, persistenceIssues);
                RestoreSavedPeriods(persistenceIssues);
                LoadSavedPackages(persistenceIssues);
                _persistenceNote =
                    $"حفظ Plan4 الظلي: الشجرة محفوظة، استُرجع " +
                    $"{restoredEntries} قيد محفوظ و{_savedPeriods.Count} " +
                    $"فترة محفوظة و{_savedPackages.Count} حزمة " +
                    "إقفال مجمدة ببصمتها — دفتر ظلي محفوظ لا رسمي.";
            }
            catch (Exception ex)
            {
                _persistenceNote =
                    "تعذّر الحفظ/الاسترجاع الظلي في Plan4: " +
                    ex.Message +
                    " — الصفحة تعمل بالذاكرة الآن ولا يُدّعى حفظ؛ " +
                    "إن كانت جداول Plan4 لم تُرحَّل بعد فهذا سببها " +
                    "حتى الترحيل.";
                persistenceIssues.Add(_persistenceNote);
            }

            try
            {
                OperationalShadowResult result;
                using (var db =
                       AppDbContextFactory.Default.CreateDbContext())
                {
                    result = OperationalShadowAdapter.Run(
                        db, _chart,
                        ShadowPostingBridge.DefaultRules(
                            DateOnly.MinValue),
                        new OperationalShadowOptions(
                            DateOnly.MinValue,
                            DateOnly.FromDateTime(DateTime.Today)));
                }
                _shadow = result;

                var postFailures = new List<string>();
                int newlySaved = 0;
                // إعادة تشغيل بلا ازدواج (مهمة 47): الطازج
                // يقارن بالمحفوظ الظلي برقم مستنده؛ المطابق
                // لا يُمس، والمتغيّر مصدره يبقى محفوظه
                // بتنبيه، والمحفوظ اليتيم يبقى بتنبيه.
                var rerun = ShadowRerunPlanner.Plan(
                    _ledger.Entries.Where(e =>
                        _shadowEntryIds.Contains(e.Id)),
                    result.Entries);
                foreach (var unchanged in rerun.UnchangedEntries)
                    _shadowEntryIds.Add(unchanged.Id);
                foreach (var conflict in rerun.ChangedSource)
                {
                    _shadowEntryIds.Add(conflict.Saved.Id);
                    postFailures.Add(conflict.ReasonAr);
                }
                foreach (var orphaned in rerun.OrphanedSaved)
                    postFailures.Add(
                        $"{orphaned.Id}: قيد ظلي محفوظ اختفى " +
                        "مصدره من التشغيل الحالي؛ بقي معروضًا " +
                        "ولم يُحذف صامتًا — راجعه من مصدره.");
                foreach (var draft in rerun.NewEntries)
                {
                    if (!_ledger.TryPost(draft, out var posted, out var errors))
                    {
                        postFailures.Add(
                            $"{draft.Id}: {string.Join("؛ ", errors)}");
                        continue;
                    }
                    _shadowEntryIds.Add(posted!.Id);
                    try
                    {
                        Sync(() => _glRepository.SaveEntryAsync(
                            Plan4CompanyId, posted,
                            idempotencyKey: "shadow:" + posted.Id,
                            createdByRef: "plan4-gl-shadow"));
                        _savedEntryIds.Add(posted.Id);
                        newlySaved++;
                    }
                    catch (Exception ex)
                    {
                        postFailures.Add(
                            $"{posted.Id}: رُحّل في الصفحة وتعذّر " +
                            $"حفظه الظلي الدائم: {ex.Message}");
                    }
                }
                AdvanceEntryNumberPastSaved();
                _shadowStatus = BuildShadowStatus(
                    result, postFailures, newlySaved);
            }
            catch (Exception ex)
            {
                _shadow = null;
                AdvanceEntryNumberPastSaved();
                _shadowStatus =
                    "تعذرت قراءة البيانات الحقيقية الظلية من " +
                    $"التشغيل: {ex.Message} — لم يتغير أي رقم " +
                    "قائم، والمعروض هو المحفوظ الظلي المسترجع " +
                    $"({_savedEntryIds.Count} قيدًا) إن وُجد؛ " +
                    "اليدوي المحفوظ والمثال التجريبي الموسوم " +
                    "متاحان، وإعادة فتح الصفحة تعيد المحاولة." +
                    Environment.NewLine + _persistenceNote;
            }
        }

        /// <summary>
        /// استرجاع القيود المحفوظة إلى دفتر الصفحة: الأصول
        /// المرحّلة أولًا كمسودات مكافئة تُرحَّل بالمحرك،
        /// ثم العكوس بعكس أصولها بنفس الرقم والتاريخ
        /// والسبب. مسودة محفوظة لا تدخل الدفتر (لا مسودات
        /// يحفظها هذا المسار) وتُعلن في الملاحظات.
        /// </summary>
        private int RestoreSavedEntries(
            IReadOnlyList<GlJournalEntry> saved,
            List<string> issues)
        {
            int restored = 0;
            foreach (var entry in saved.Where(
                         e => e.Status != GlEntryStatus.Draft
                              && !e.IsReversal))
            {
                var draft = entry.Source == GlEntrySource.Subledger
                    ? GlJournalEntry.CreateFromSubledger(
                        entry.Id, entry.Date, entry.Description,
                        entry.SourceModule,
                        entry.SourceDocumentRef ?? entry.Id,
                        entry.Lines)
                    : GlJournalEntry.CreateManual(
                        entry.Id, entry.Date, entry.Description,
                        entry.Lines);
                if (_ledger.TryPost(draft, out _, out var errors))
                {
                    _savedEntryIds.Add(entry.Id);
                    if (entry.Source == GlEntrySource.Subledger)
                        _shadowEntryIds.Add(entry.Id);
                    restored++;
                }
                else
                {
                    issues.Add(
                        $"{entry.Id}: تعذّر استرجاعه: " +
                        string.Join("؛ ", errors));
                }
            }
            foreach (var reversal in saved.Where(e => e.IsReversal))
            {
                IReadOnlyList<string> errors = new List<string> { "قيد العكس بلا أصل" };
                if (reversal.ReversalOfEntryId is null
                    || !_ledger.TryReverse(
                        reversal.ReversalOfEntryId, reversal.Id,
                        reversal.Date,
                        reversal.ReversalReason ?? "عكس محفوظ",
                        out _, out errors))
                {
                    issues.Add(
                        $"{reversal.Id}: تعذّر استرجاع العكس: " +
                        string.Join("؛ ", errors));
                    continue;
                }
                _savedEntryIds.Add(reversal.Id);
                if (reversal.SourceModule
                    != GlSubledgerModule.None)
                    _shadowEntryIds.Add(reversal.Id);
                restored++;
            }
            int drafts = saved.Count(
                e => e.Status == GlEntryStatus.Draft);
            if (drafts > 0)
                issues.Add(
                    $"{drafts} مسودة محفوظة في Plan4 لا تدخل " +
                    "الدفتر المرحّل ولا تُعرض هنا.");
            return restored;
        }

        /// <summary>
        /// <summary>شكل حزمة إقفال مجمدة في الحفظ الدائم.</summary>
        public sealed record FrozenPackageSnapshot(
            int Year,
            int Month,
            int CloseSequence,
            string ClosedBy,
            DateTimeOffset ClosedAt,
            string? PreviousFingerprint,
            string Fingerprint,
            IReadOnlyList<Plan4ChecklistItem> Checklist,
            IReadOnlyList<Plan4PeriodBalanceLine> Balances);

        private const string PackagesSectionName =
            "gl-frozen-packages";

        /// <summary>
        /// استرجاع حزم الإقفال المحفوظة والتحقق من بصمة
        /// كل حزمة بإعادة بنائها (Restore + Verify)؛
        /// حزمة لا تتحقق بصمتها تظهر بتنبيه ولا تُعرض
        /// كبصمة سليمة.
        /// </summary>
        private void LoadSavedPackages(List<string> issues)
        {
            try
            {
                string? payload;
                using (var db = AppDbContextFactory.Default
                           .CreateDbContext())
                    payload = Plan4MetaJsonStore.Load(
                        db, PackagesSectionName);
                if (payload is null) return;
                if (!Plan4MetaJsonStore.TryDeserialize(
                        payload,
                        out List<FrozenPackageSnapshot>? snapshots,
                        out string? error)
                    || snapshots is null)
                {
                    issues.Add(
                        "تعذر استرجاع حزم الإقفال المحفوظة: "
                        + error);
                    return;
                }
                foreach (var snapshot in snapshots)
                {
                    var period = new Plan4PeriodId(
                        snapshot.Year, snapshot.Month);
                    if (!period.IsValid)
                    {
                        issues.Add(
                            "حزمة إقفال محفوظة لفترة غير "
                            + $"صالحة {snapshot.Year}-"
                            + $"{snapshot.Month}؛ تُركت بتنبيه.");
                        continue;
                    }
                    var restored = Plan4FrozenPeriodPackage
                        .Restore(
                            period, snapshot.CloseSequence,
                            snapshot.ClosedBy,
                            snapshot.ClosedAt,
                            snapshot.PreviousFingerprint,
                            snapshot.Checklist
                                ?? Array.Empty<
                                    Plan4ChecklistItem>(),
                            snapshot.Balances
                                ?? Array.Empty<
                                    Plan4PeriodBalanceLine>(),
                            snapshot.Fingerprint);
                    if (!restored.Verify())
                    {
                        issues.Add(
                            $"حزمة إقفال الفترة {period} "
                            + "المحفوظة لا تتحقق بصمتها؛ "
                            + "لا تُعتمد حتى تُراجع.");
                        continue;
                    }
                    _savedPackages[period] = snapshot;
                }
            }
            catch (Exception ex)
            {
                issues.Add(
                    "تعذر تحميل حزم الإقفال المحفوظة: "
                    + ex.Message);
            }
        }

        /// <summary>
        /// حفظ حزمة إقفال مجمدة دائمًا مع بقية الحزم؛
        /// الفشل يرجع سببه فلا يُدّعى بقاء البصمة.
        /// </summary>
        private string? PersistFrozenPackage(
            Plan4FrozenPeriodPackage package)
        {
            var snapshot = new FrozenPackageSnapshot(
                package.Period.Year, package.Period.Month,
                package.CloseSequence, package.ClosedBy,
                package.ClosedAt, package.PreviousFingerprint,
                package.Fingerprint,
                package.Checklist.ToList(),
                package.Balances.ToList());
            var previous = _savedPackages.TryGetValue(
                package.Period, out var old) ? old : null;
            _savedPackages[package.Period] = snapshot;
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                Plan4MetaJsonStore.Save(db, PackagesSectionName,
                    Plan4MetaJsonStore.Serialize(
                        _savedPackages.Values
                            .OrderBy(x => x.Year)
                            .ThenBy(x => x.Month).ToList()));
                return null;
            }
            catch (Exception ex)
            {
                if (previous is null)
                    _savedPackages.Remove(package.Period);
                else
                    _savedPackages[package.Period] = previous;
                return ex.Message;
            }
        }

        /// استرجاع الفترات المحفوظة: تُسجَّل في محرك
        /// الإقفال بتسلسلها الزمني، وحالتها المحفوظة
        /// (مقفلة/أُعيد فتحها) هي الحاكمة للترحيل والعرض
        /// لأن حزمة الإقفال المجمدة بلا كيان حفظ بعد.
        /// </summary>
        private void RestoreSavedPeriods(List<string> issues)
        {
            var periods = Sync(() =>
                _glRepository.ListPeriodsAsync(Plan4CompanyId));
            foreach (var period in periods)
            {
                var id = new Plan4PeriodId(period.Year, period.Month);
                _savedPeriods[id] = period;
                var registered = _closeEngine.RegisterPeriod(
                    id,
                    period.ClosedByRef ?? "استرجاع محفوظ Plan4",
                    DateTimeOffset.Now);
                if (!registered.Success
                    && _closeEngine.GetSnapshot(id) is null)
                    issues.Add(
                        $"الفترة {id} محفوظة بحالة " +
                        $"{period.Status} وتعذّر تسجيلها في محرك " +
                        "الإقفال: " +
                        string.Join("؛ ", registered.Errors));
            }
        }

        private void AdvanceEntryNumberPastSaved()
        {
            foreach (var entry in _ledger.Entries)
            {
                if (entry.Id.StartsWith("GL-", StringComparison.Ordinal)
                    && int.TryParse(entry.Id[3..], out int number)
                    && number >= _nextEntryNumber)
                    _nextEntryNumber = number + 1;
            }
        }

        /// <summary>
        /// حفظ قيد مرحّل في Plan4 مع إعلان النتيجة نصًا:
        /// نجاحه يوسمه محفوظًا، وفشله يبقيه في الصفحة
        /// موسومًا غير محفوظ بسببه — لا ادعاء حفظ كاذب.
        /// </summary>
        private string PersistEntryNote(
            GlJournalEntry entry, string? idempotencyKey = null)
        {
            try
            {
                Sync(() => _glRepository.SaveEntryAsync(
                    Plan4CompanyId, entry,
                    idempotencyKey: idempotencyKey,
                    createdByRef: "plan4-gl-page"));
                _savedEntryIds.Add(entry.Id);
                return "حُفظ دائمًا في دفتر Plan4 الظلي (لا رسمي).";
            }
            catch (Exception ex)
            {
                return "تنبيه: القيد في الصفحة فقط وتعذّر حفظه " +
                       $"الدائم في Plan4: {ex.Message}";
            }
        }

        private bool IsSavedPeriodClosed(Plan4PeriodId period) =>
            _savedPeriods.TryGetValue(period, out var saved)
            && saved.Status == Plan4GlPeriodStatus.Closed;

        /// <summary>
        /// حفظ حالة فترة بعد عملية محرك ناجحة (تسجيل/
        /// إقفال/إعادة فتح) بعداداتها وبيانات إقفالها
        /// وإعادة فتحها، وحزمة إقفالها المجمدة ببصمتها
        /// إن وجدت (مهمتا 27 و30).
        /// </summary>
        private string PersistPeriodNote(
            Plan4PeriodId period, string? closedBy = null)
        {
            try
            {
                var snapshot = _closeEngine.GetSnapshot(period);
                _savedPeriods.TryGetValue(period, out var previous);
                var entity = new GlPeriodEntity
                {
                    CompanyId = Plan4CompanyId,
                    Year = period.Year,
                    Month = period.Month,
                    Status = snapshot is null
                        ? previous?.Status
                            ?? Plan4GlPeriodStatus.Open
                        : (Plan4GlPeriodStatus)(int)snapshot.Status,
                    CloseCount = snapshot?.CloseCount
                        ?? previous?.CloseCount ?? 0,
                    ReopenCount = snapshot?.ReopenCount
                        ?? previous?.ReopenCount ?? 0,
                    ClosedAtUtc = snapshot?.Status
                            == Plan4PeriodStatus.Closed
                        ? DateTime.UtcNow
                        : previous?.ClosedAtUtc,
                    ClosedByRef = closedBy
                        ?? previous?.ClosedByRef,
                    LastReopenReason = snapshot?.LastReopenReason
                        ?? previous?.LastReopenReason,
                    LastReopenRequestedBy =
                        snapshot?.LastReopenRequestedBy
                        ?? previous?.LastReopenRequestedBy,
                    LastReopenApprovedBy =
                        snapshot?.LastReopenApprovedBy
                        ?? previous?.LastReopenApprovedBy
                };
                var saved = Sync(() =>
                    _glRepository.SavePeriodAsync(entity));
                _savedPeriods[period] = saved;
                var package = snapshot?.CurrentPackage
                    ?? snapshot?.LastPackage;
                if (package is null)
                    return "حُفظت حالة الفترة دائمًا في Plan4.";
                string? packageError =
                    PersistFrozenPackage(package);
                return packageError is null
                    ? "حُفظت حالة الفترة وحزمة إقفالها "
                      + "المجمدة ببصمتها دائمًا، وتبقى بعد "
                      + "إغلاق الصفحة."
                    : "حُفظت حالة الفترة دائمًا، لكن تعذر "
                      + "حفظ حزمة الإقفال ببصمتها: "
                      + packageError;
            }
            catch (Exception ex)
            {
                return "تنبيه: تعذّر حفظ حالة الفترة في Plan4: " +
                       ex.Message;
            }
        }

        private string BuildShadowStatus(
            OperationalShadowResult result,
            IReadOnlyList<string> postFailures,
            int newlySaved)
        {
            var lines = new List<string>
            {
                $"بيانات حقيقية ظلية محفوظة لا رسمية من أول حركة " +
                $"مسجلة حتى {result.To:yyyy-MM-dd} — الحركات " +
                "المستقبلية بعد اليوم خارج هذه اللقطة: دخل " +
                $"التحويل {result.MovementsRead} حركة، رُحّل " +
                $"منها {_shadowEntryIds.Count} قيدًا ظليًا في الدفتر " +
                $"({newlySaved} حُفظ جديدًا الآن والباقي مسترجع من حفظ سابق)، وتُخطي " +
                $"{result.Skipped.Count} بسبب مصرّح، ورُفض " +
                $"{result.ErrorsBySourceRef.Count} بخطأ بمرجعه.",
                result.FatalErrors.Count > 0
                    ? "أخطاء إعداد قاتلة منعت الظلي: " +
                      string.Join("؛ ", result.FatalErrors)
                    : result.IsProvenAndComplete
                        ? "حكم الإثبات: مطابقة مثبتة واكتمال تام " +
                          "(IsProvenAndComplete) — كل مقروء تحوّل " +
                          "وكل الفروق صفرية؛ ومع ذلك لا تفعيل " +
                          "رسمي هنا، الاعتماد قرار منفصل."
                        : "حكم الإثبات: " +
                          (result.Proof.IsProven
                              ? "الفروق صفرية على ما تحوّل، لكن " +
                                "الاكتمال غير تام"
                              : "لم تثبت المطابقة") +
                          " — لا يُعتمد الظلي بديلًا عن التشغيل " +
                          "بهذه اللقطة حتى تُحسم المتخطاة/المرفوضة/" +
                          "الفروق من مصدرها.",
                $"إثبات المطابقة: حسابات {result.Proof.Lines.Count}، " +
                $"مطابقة {result.Proof.MatchedCount}، بها فرق " +
                $"{result.Proof.DifferenceCount}، بصمة المحتوى " +
                $"{result.Proof.Fingerprint}.",
                $"تغطية المصادر: قُرئ {result.DocumentsRead} مستندًا " +
                $"من {result.Coverage.Count} مصدرًا (خزينة وكل " +
                $"الحركات)، حُوّل {result.Coverage.Sum(c => c.Converted)}، " +
                $"واستُبعد بسبب {result.Coverage.Sum(c => c.Excluded)} " +
                $"(مرايا/غير مكتبي)، وحُظر بسبب " +
                $"{result.Coverage.Sum(c => c.Blocked)} (قناة مجهولة/" +
                $"قرار محاسبي غير موقّع يُذكر ولا يُخترع)، وغير " +
                $"المصنّف {result.Coverage.Sum(c => c.Unclassified)}."
            };

            // المتخطى والمرفوض وفشل الترحيل الذاكري بأسبابها:
            // أول خمسة ظاهرة والباقي بعدده، فلا سقوط صامت.
            var issues = result.Skipped
                .Select(s => $"متخطاة {s.SourceRef}: {s.Reason}")
                .Concat(result.ErrorsBySourceRef.Select(pair =>
                    $"مرفوضة {pair.Key}: {string.Join("؛ ", pair.Value)}"))
                .Concat(postFailures.Select(f =>
                    $"فشل ترحيلها أو حفظها {f}"))
                .ToList();
            lines.AddRange(issues.Take(5).Select(i => "• " + i));
            if (issues.Count > 5)
                lines.Add(
                    $"• و{issues.Count - 5} ملاحظة أخرى بنفس " +
                    "الأسباب المصرّحة أعلاه عددًا؛ تُحسم من " +
                    "مصدرها في التشغيل لا من هذه الصفحة.");
            lines.Add(_persistenceNote);
            lines.Add(
                "القيد اليدوي يُحفظ دائمًا في الدفتر الظلي، " +
                "والمثال الجاهز وحده موسوم «تجريبي» ذاكري لا " +
                "يُحفظ؛ إن رُحّل ظهر موسومًا في القيود ونبّهت " +
                "القوائم إلى دخوله أرقامها.");
            return string.Join(Environment.NewLine, lines);
        }

        // ---------- صفوف العرض ----------

        private sealed class ChartNode
        {
            public required GlAccount Account { get; init; }
            public required string Display { get; init; }
            public List<ChartNode> Children { get; } = new();
        }

        private sealed record DraftRow(
            string Code, string Name, string DebitText, string CreditText,
            string DimensionsText, string Memo);

        private sealed record PostedRow(
            string Id, string DateText, string Description,
            string DebitText, string CreditText, string StatusText,
            string SourceText, string ReversalText);

        private sealed record TrialRow(
            string Code, string Name, string CategoryText,
            string DebitMovementText, string CreditMovementText,
            string DebitBalanceText, string CreditBalanceText);

        private sealed record StatementRow(
            string Section, string Code, string Name, string AmountText);

        private sealed record ProjectRow(
            string Project, string RevenueText, string CostText,
            string GrossText, string MarginText);

        private sealed record ReconciliationRow(
            string Name, string LeftText, string RightText,
            string DifferenceText, string ResultText);

        private sealed record ChecklistRow(
            string Title, string SeverityText, string StatusText,
            string Evidence);

        private sealed record SnapshotRow(
            string Period, string StatusText, int CloseCount,
            int ReopenCount, string CanPostText, string Fingerprint);

        private sealed record AuditRow(
            long Sequence, string EventType, string Period,
            string Actor, string Detail);

        // ---------- أدوات تنسيق وتسمية عربية ----------

        private static string Money(decimal value) =>
            value.ToString("N2", CultureInfo.InvariantCulture);

        private static string MoneyOrDash(decimal value) =>
            value == 0m ? "—" : Money(value);

        private static string TypeText(GlAccountType type) => type switch
        {
            GlAccountType.Asset => "أصول",
            GlAccountType.Liability => "التزامات",
            GlAccountType.Equity => "حقوق ملكية",
            GlAccountType.Revenue => "إيرادات",
            GlAccountType.Expense => "مصروفات",
            _ => type.ToString()
        };

        private static string SideText(GlBalanceSide side) =>
            side == GlBalanceSide.Debit ? "مدين" : "دائن";

        private static string ModuleText(GlSubledgerModule module) =>
            module switch
            {
                GlSubledgerModule.Customers => "دفتر العملاء",
                GlSubledgerModule.Suppliers => "دفتر الموردين والمقاولين",
                GlSubledgerModule.EmployeeCustody => "عهد الموظفين",
                GlSubledgerModule.Inventory => "المخزون",
                GlSubledgerModule.FixedAssets => "الأصول الثابتة",
                GlSubledgerModule.Payroll => "الرواتب والأجور المستحقة",
                GlSubledgerModule.Partners => "رأس مال الشركاء وحساباتهم الجارية",
                _ => "بلا دفتر مساعد"
            };

        private static string DimensionsText(GlDimensions dims)
        {
            var parts = new List<string>();
            void Add(string label, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    parts.Add($"{label}: {value.Trim()}");
            }
            Add("مشروع", dims.ProjectRef);
            Add("عميل", dims.ClientRef);
            Add("مورد", dims.SupplierRef);
            Add("موظف", dims.EmployeeRef);
            Add("مركز تكلفة", dims.CostCenterRef);
            Add("عقد", dims.ContractRef);
            Add("شريك", dims.PartnerRef);
            return parts.Count == 0 ? "—" : string.Join("؛ ", parts);
        }

        private static string RequiredDimensionsText(GlAccount account)
        {
            if (account.RequiredDimensions == GlDimensionRequirement.None)
                return "لا أبعاد إلزامية";
            var names = new[]
                {
                    GlDimensionRequirement.Project,
                    GlDimensionRequirement.Client,
                    GlDimensionRequirement.Supplier,
                    GlDimensionRequirement.Employee,
                    GlDimensionRequirement.CostCenter,
                    GlDimensionRequirement.Contract,
                    GlDimensionRequirement.Partner
                }
                .Where(d => account.RequiredDimensions.HasFlag(d))
                .Select(GlDimensions.ArabicName);
            return "أبعاد إلزامية: " + string.Join("، ", names);
        }

        private static string AccountKindText(GlAccount account) =>
            !account.IsPostable ? "تجميعي"
            : account.IsControl
                ? $"رقابي ({ModuleText(account.ControlModule)})"
                : "قابل للترحيل";

        // ---------- الشجرة وقائمة الحسابات ----------

        private void BuildChartTree()
        {
            ChartNode Node(GlAccount account)
            {
                var node = new ChartNode
                {
                    Account = account,
                    Display =
                        $"{account.Code} — {account.NameAr} " +
                        $"({AccountKindText(account)})"
                };
                foreach (var child in _chart.ChildrenOf(account.Code))
                    node.Children.Add(Node(child));
                return node;
            }

            ChartTree.ItemsSource = _chart.Accounts
                .Where(a => a.ParentCode is null)
                .Select(Node)
                .ToList();
        }

        private void BuildAccountCombo()
        {
            EntryAccountCombo.ItemsSource = _chart.Accounts
                .Select(a => new ComboBoxItem
                {
                    Content =
                        $"{a.Code} — {a.NameAr} ({AccountKindText(a)})",
                    Tag = a.Code
                })
                .ToList();
            EntryAccountCombo.SelectedItem = EntryAccountCombo.Items
                .Cast<ComboBoxItem>()
                .FirstOrDefault(i => (i.Tag as string) == "1101")
                ?? EntryAccountCombo.Items.Cast<ComboBoxItem>()
                    .FirstOrDefault();
            UpdateRequiredDimsHint();
        }

        private GlAccount? SelectedEntryAccount()
        {
            var code = (EntryAccountCombo.SelectedItem as ComboBoxItem)
                ?.Tag as string;
            return _chart.Find(code);
        }

        private void UpdateRequiredDimsHint()
        {
            var account = SelectedEntryAccount();
            RequiredDimsText.Text = account is null
                ? string.Empty
                : $"الحساب {account.Code} ({account.NameAr}): " +
                  $"{AccountKindText(account)}، طبيعته " +
                  $"{SideText(account.NormalSide)}، " +
                  RequiredDimensionsText(account) + "." +
                  (account.IsControl
                      ? " القيد اليدوي ممنوع عليه؛ جرّب ترحيله لترى رفض التحقق."
                      : !account.IsPostable
                          ? " التجميعي لا يقبل الترحيل؛ جرّبه لترى رفض التحقق."
                          : string.Empty);
        }

        private void EntryAccountCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e) =>
            UpdateRequiredDimsHint();

        private void ChartTree_SelectedItemChanged(
            object sender, RoutedPropertyChangedEventArgs<object> e) =>
            RenderAccountDetails(
                (e.NewValue as ChartNode)?.Account);

        private void RenderAccountDetails(GlAccount? account)
        {
            if (account is null)
                return;
            var balance = _ledger.SignedBalance(account.Code);
            AccountDetailsText.Text = string.Join(
                Environment.NewLine,
                new[]
                {
                    $"{account.Code} — {account.NameAr}",
                    $"النوع: {TypeText(account.Type)}",
                    $"الطبيعة: {SideText(account.NormalSide)}" +
                        (account.IsContra ? " (حساب مقابل)" : string.Empty),
                    $"الترحيل: {AccountKindText(account)}",
                    account.ParentCode is null
                        ? "الأب: جذر في الشجرة"
                        : $"الأب: {account.ParentCode}",
                    RequiredDimensionsText(account),
                    account.IsActive ? "الحالة: مفعّل" : "الحالة: موقوف",
                    $"أحفاد في الشجرة: {_chart.DescendantsOf(account.Code).Count}",
                    balance == 0m
                        ? "الرصيد في الدفتر الظلي المحفوظ: صفر (لا حركة مرحّلة عليه أو حركته مصفّرة)"
                        : $"الرصيد في الدفتر الظلي المحفوظ: {Money(Math.Abs(balance))} " +
                          (balance > 0m ? "مدين" : "دائن") +
                          " (حقيقي ظلي محفوظ، ويدوي محفوظ وتجريبي ذاكري " +
                          "موسوم إن رُحّل في هذه الصفحة)"
                });
        }

        // ---------- القيد المزدوج ----------

        private string NextEntryId() =>
            $"GL-{_nextEntryNumber:0000}";

        private GlJournalEntry BuildDraft() =>
            GlJournalEntry.CreateManual(
                NextEntryId(),
                DateOnly.FromDateTime(
                    EntryDatePicker.SelectedDate ?? DateTime.Today),
                EntryDescriptionBox.Text?.Trim() ?? string.Empty,
                _draftLines);

        private static bool TryParseAmount(string? text, out decimal amount)
        {
            amount = 0m;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            var normalized = new string(text.Trim()
                .Select(c => c is >= '٠' and <= '٩'
                    ? (char)('0' + (c - '٠'))
                    : c)
                .ToArray())
                .Replace("٫", ".")
                .Replace("٬", string.Empty)
                .Replace(" ", string.Empty);
            if (normalized.Contains('.') && normalized.Contains(','))
                normalized = normalized.Replace(",", string.Empty);
            else if (normalized.Contains(','))
                normalized = normalized.Replace(',', '.');
            return decimal.TryParse(
                normalized, NumberStyles.Number,
                CultureInfo.InvariantCulture, out amount);
        }

        private string? CleanDimension(TextBox box) =>
            string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim();

        private void AddLineButton_Click(object sender, RoutedEventArgs e)
        {
            var account = SelectedEntryAccount();
            if (account is null)
            {
                EntryErrorsText.Text = "اختر حسابًا أولًا.";
                return;
            }
            if (!TryParseAmount(EntryAmountBox.Text, out var amount)
                || amount <= 0m)
            {
                EntryErrorsText.Text =
                    "المبلغ غير صالح: أدخل مبلغًا موجبًا بمنزلتين " +
                    "عشريتين كحد أقصى، والإشارة بالجانب لا بالمبلغ.";
                return;
            }
            var dims = new GlDimensions(
                ProjectRef: CleanDimension(DimProjectBox),
                ClientRef: CleanDimension(DimClientBox),
                SupplierRef: CleanDimension(DimSupplierBox),
                EmployeeRef: CleanDimension(DimEmployeeBox),
                CostCenterRef: CleanDimension(DimCostCenterBox),
                ContractRef: CleanDimension(DimContractBox));
            var memo = string.IsNullOrWhiteSpace(EntryMemoBox.Text)
                ? null
                : EntryMemoBox.Text.Trim();
            _draftLines.Add(EntrySideCombo.SelectedIndex == 1
                ? GlJournalLine.CreditLine(account.Code, amount, dims, memo)
                : GlJournalLine.DebitLine(account.Code, amount, dims, memo));
            EntryAmountBox.Clear();
            EntryMemoBox.Clear();
            EntryErrorsText.Text = string.Empty;
            RefreshDraft();
            RefreshPeriodClose();
        }

        private void RemoveLineButton_Click(object sender, RoutedEventArgs e)
        {
            var index = DraftGrid.SelectedIndex;
            if (index < 0 || index >= _draftLines.Count)
            {
                EntryErrorsText.Text = "حدد سطرًا من المسودة لحذفه.";
                return;
            }
            _draftLines.RemoveAt(index);
            EntryErrorsText.Text = string.Empty;
            RefreshDraft();
            RefreshPeriodClose();
        }

        private void ClearDraftButton_Click(object sender, RoutedEventArgs e)
        {
            _draftLines.Clear();
            EntryErrorsText.Text = string.Empty;
            RefreshDraft();
            RefreshPeriodClose();
        }

        private void LoadDemoButton_Click(object sender, RoutedEventArgs e)
        {
            _draftLines.Clear();
            EntryDatePicker.SelectedDate = DateTime.Today;
            EntryDescriptionBox.Text =
                "[تجريبي] مثال قيد مزدوج موسوم — لا يمثل عملية حقيقية";
            _draftLines.Add(GlJournalLine.DebitLine(
                "1101", 1000m, memo: "[تجريبي]"));
            _draftLines.Add(GlJournalLine.DebitLine(
                "5102", 400m,
                new GlDimensions(CostCenterRef: "المكتب (تجريبي)"),
                "[تجريبي]"));
            _draftLines.Add(GlJournalLine.CreditLine(
                "4104", 1400m, memo: "[تجريبي]"));
            EntryErrorsText.Text =
                "حُمّل مثال تجريبي موسوم في المسودة (مدين 1,400.00 = " +
                "دائن 1,400.00). اضغط «فحص القيد» ثم «ترحيل في " +
                "الذاكرة»؛ لا شيء يُحفظ خارج الصفحة.";
            RefreshDraft();
            RefreshPeriodClose();
        }

        private void ValidateEntryButton_Click(
            object sender, RoutedEventArgs e)
        {
            var draft = BuildDraft();
            var errors = draft.Validate(_chart);
            EntryErrorsText.Text = errors.Count == 0
                ? $"القيد {draft.Id} سليم ومتوازن: مدين " +
                  $"{Money(draft.TotalDebit)} = دائن " +
                  $"{Money(draft.TotalCredit)}. جاهز للترحيل والحفظ الظلي."
                : "فحص القيد رفض المسودة:" + Environment.NewLine +
                  string.Join(Environment.NewLine,
                      errors.Select(x => "• " + x));
        }

        private void PostEntryButton_Click(object sender, RoutedEventArgs e)
        {
            var draft = BuildDraft();
            var period = Plan4PeriodId.FromDate(draft.Date);
            if (IsSavedPeriodClosed(period)
                || (_closeEngine.GetSnapshot(period) is not null
                    && !_closeEngine.CanPost(period)))
            {
                EntryErrorsText.Text =
                    $"الفترة {period} مقفلة (محفوظة/محرك الإقفال)، فلا " +
                    "ترحيل فيها حتى تُعاد فتحها بترتيب عكسي وسبب ومعتمِد.";
                return;
            }
            if (!_ledger.TryPost(draft, out var posted, out var errors))
            {
                EntryErrorsText.Text =
                    "لم يُرحَّل القيد:" + Environment.NewLine +
                    string.Join(Environment.NewLine,
                        errors.Select(x => "• " + x));
                return;
            }
            _nextEntryNumber++;
            var isDemo = posted!.Description.Contains(
                "[تجريبي]", StringComparison.Ordinal);
            if (isDemo)
                _demoEntryIds.Add(posted.Id);
            string saveNote = isDemo
                ? "قيد تجريبي موسوم في الذاكرة فقط لا يُحفظ أبدًا، وتنبيهه ظاهر في الميزان والقوائم."
                : PersistEntryNote(posted);
            _draftLines.Clear();
            EntryDescriptionBox.Clear();
            EntryErrorsText.Text =
                $"رُحّل القيد {posted.Id} بتاريخ " +
                $"{posted.Date:yyyy-MM-dd} بمبلغ {Money(posted.TotalDebit)} " +
                "مدينًا ودائنًا. المرحّل نهائي؛ تصحيحه بالعكس المرتبط. " +
                saveNote;
            RefreshView();
        }

        private void ReverseEntryButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (PostedGrid.SelectedItem is not PostedRow row)
            {
                EntryErrorsText.Text = "حدد قيدًا مرحّلًا لعكسه.";
                return;
            }
            if (_shadowEntryIds.Contains(row.Id))
            {
                EntryErrorsText.Text =
                    $"القيد {row.Id} حقيقي ظلي محفوظ لا رسمي، " +
                    "فلا يُعكس من هذه الصفحة ولا يُعدَّل؛ تصحيحه " +
                    "من مصدره في التشغيل أو بقيد يدوي مقابل محفوظ.";
                return;
            }
            if (!_ledger.TryReverse(
                    row.Id, NextEntryId(),
                    DateOnly.FromDateTime(DateTime.Today),
                    ReverseReasonBox.Text?.Trim() ?? string.Empty,
                    out var reversal, out var errors))
            {
                EntryErrorsText.Text =
                    "لم يُعكس القيد:" + Environment.NewLine +
                    string.Join(Environment.NewLine,
                        errors.Select(x => "• " + x));
                return;
            }
            _nextEntryNumber++;
            ReverseReasonBox.Clear();
            string saveNote;
            if (_demoEntryIds.Contains(row.Id))
            {
                _demoEntryIds.Add(reversal!.Id);
                saveNote = "عكس تجريبي ذاكري لا يُحفظ.";
            }
            else
            {
                saveNote = PersistEntryNote(reversal!);
                var reversedOriginal = _ledger.Find(row.Id);
                if (reversedOriginal is not null
                    && _savedEntryIds.Contains(reversal.Id))
                    saveNote += " " + PersistEntryNote(reversedOriginal);
            }
            EntryErrorsText.Text =
                $"عُكس القيد {row.Id} بالقيد العكسي {reversal!.Id} " +
                "المرتبط به من الجهتين؛ يصفران معًا في الأرصدة " +
                "ويبقى أثر التدقيق كاملًا. " + saveNote;
            RefreshView();
        }

        private void RefreshDraft()
        {
            DraftGrid.ItemsSource = _draftLines
                .Select(l => new DraftRow(
                    l.AccountCode,
                    _chart.Find(l.AccountCode)?.NameAr ?? "غير معروف",
                    MoneyOrDash(l.Debit),
                    MoneyOrDash(l.Credit),
                    DimensionsText(l.EffectiveDimensions),
                    l.Memo ?? "—"))
                .ToList();
            var debit = _draftLines.Sum(l => l.Debit);
            var credit = _draftLines.Sum(l => l.Credit);
            DraftTotalsText.Text = _draftLines.Count == 0
                ? "المسودة فارغة — لا أسطر بعد."
                : $"أسطر المسودة {_draftLines.Count}: مدين {Money(debit)}، " +
                  $"دائن {Money(credit)}، فرق {Money(debit - credit)} — " +
                  (debit == credit && debit > 0m
                      ? "متوازن ✓"
                      : "غير متوازن بعد");
        }

        private void RefreshPosted()
        {
            PostedGrid.ItemsSource = _ledger.Entries
                .Select(entry => new PostedRow(
                    entry.Id,
                    entry.Date.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    // الوسم في الوصف نفسه: الحقيقي الظلي لا
                    // يختلط باليدوي/التجريبي الموسوم أصلًا.
                    _shadowEntryIds.Contains(entry.Id)
                        ? "[حقيقي — ظلي محفوظ لا رسمي] " + entry.Description
                        : entry.Description,
                    Money(entry.TotalDebit),
                    Money(entry.TotalCredit),
                    entry.Status switch
                    {
                        GlEntryStatus.Posted => "مرحّل",
                        GlEntryStatus.Reversed => "معكوس",
                        _ => "مسودة"
                    },
                    _shadowEntryIds.Contains(entry.Id)
                        ? _savedEntryIds.Contains(entry.Id)
                            ? "حقيقي ظلي محفوظ (لا رسمي)"
                            : "حقيقي ظلي (لم يُحفظ)"
                        : _demoEntryIds.Contains(entry.Id)
                            ? "تجريبي موسوم (ذاكري)"
                            : entry.Source switch
                            {
                                GlEntrySource.Manual =>
                                    _savedEntryIds.Contains(entry.Id)
                                        ? "يدوي محفوظ ظلي"
                                        : "يدوي (لم يُحفظ)",
                                GlEntrySource.Subledger =>
                                    $"دفتر مساعد ({ModuleText(entry.SourceModule)})",
                                GlEntrySource.Reversal => "عكسي مرتبط",
                                _ => entry.Source.ToString()
                            },
                    entry.ReversalOfEntryId is not null
                        ? $"يعكس {entry.ReversalOfEntryId}"
                        : entry.ReversedByEntryId is not null
                            ? $"عُكس بـ {entry.ReversedByEntryId}"
                            : "—"))
                .ToList();
        }

        // ---------- القوائم من دفتر GL (مهمة 50) ----------

        /// <summary>
        /// القوائم تُبنى من قيود الدفتر الظلي المحفوظ نفسه
        /// عبر GlStatementAdapter، لا من بيانات التشغيل.
        /// </summary>
        private IReadOnlyList<StatementEntryDto> StatementEntries() =>
            GlStatementAdapter.ToStatementEntries(_chart, _ledger.Entries);

        private static string CategoryText(
            StatementAccountCategory category) => category switch
            {
                StatementAccountCategory.Asset => "أصول",
                StatementAccountCategory.Liability => "التزامات",
                StatementAccountCategory.Equity => "حقوق ملكية",
                StatementAccountCategory.Revenue => "إيرادات",
                StatementAccountCategory.ProjectCost => "تكلفة مشروع مباشرة",
                StatementAccountCategory.OperatingExpense =>
                    "مصروفات تشغيلية",
                _ => category.ToString()
            };

        // ---------- الميزان والقوائم ----------

        private DateTime AsOf =>
            (AsOfPicker.SelectedDate ?? DateTime.Today).Date;

        private void RefreshTrialAndStatements()
        {
            var entries = StatementEntries();
            var period = new StatementPeriod(
                new DateTime(AsOf.Year, AsOf.Month, 1), AsOf);
            var package = StatementBuilder.BuildPackage(entries, period);
            var trial = package.TrialBalance;

            TrialGrid.ItemsSource = trial.Rows
                .Select(r => new TrialRow(
                    r.AccountCode, r.AccountName,
                    CategoryText(r.Category),
                    Money(r.DebitMovement), Money(r.CreditMovement),
                    Money(r.DebitBalance), Money(r.CreditBalance)))
                .ToList();
            TrialTotalsText.Text = trial.Rows.Count == 0
                ? $"ميزان المراجعة حتى {AsOf:yyyy-MM-dd} فارغ صادقًا: " +
                  "لا قيود مرحّلة في الدفتر الظلي المحفوظ حتى هذا " +
                  "التاريخ (الحقيقي الظلي المحفوظ واليدوي المحفوظ و" +
                  "التجريبي الموسوم معًا)، فلا أرصدة تُعرض."
                : $"ميزان المراجعة حتى {AsOf:yyyy-MM-dd}: حركة مدين " +
                  $"{Money(trial.TotalDebitMovement)} = حركة دائن " +
                  $"{Money(trial.TotalCreditMovement)}؛ أرصدة مدين " +
                  $"{Money(trial.TotalDebitBalances)}، أرصدة دائن " +
                  $"{Money(trial.TotalCreditBalances)}، فرق " +
                  $"{Money(trial.Difference)} — " +
                  (trial.IsBalanced ? "متوازن ✓" : "غير متوازن ⚠");

            var ledgerSum =
                _ledger.TrialBalance(DateOnly.FromDateTime(AsOf))
                    .Values.Sum();
            var verification = trial.Verification;
            TrialVerificationText.Text =
                $"تحقق التوازن: قيود مفحوصة {verification.CheckedEntryCount}، " +
                $"مسودات مستبعدة {verification.ExcludedDraftCount}، " +
                $"قيود غير متوازنة {verification.UnbalancedEntries.Count}، " +
                $"ملاحظات {verification.Issues.Count} — " +
                (verification.IsValid
                    ? "صالحة للاعتماد من جهة التوازن ✓"
                    : "غير صالحة للاعتماد ⚠") +
                $". مطابقة متقاطعة مع GlLedger.TrialBalance: مجموع " +
                $"الأرصدة الموقّعة {Money(ledgerSum)} (يجب أن يكون صفرًا)." +
                (verification.Issues.Count == 0
                    ? string.Empty
                    : Environment.NewLine + string.Join(
                        Environment.NewLine,
                        verification.Issues.Select(i => "• " + i.MessageAr)));

            var income = package.IncomeStatement;
            IncomeGrid.ItemsSource =
                income.RevenueLines.Select(l => new StatementRow(
                        "إيرادات", l.AccountCode, l.AccountName,
                        Money(l.Amount)))
                    .Concat(income.ProjectCostLines.Select(l =>
                        new StatementRow(
                            "تكاليف مشروعات مباشرة", l.AccountCode,
                            l.AccountName, Money(l.Amount))))
                    .Concat(income.OperatingExpenseLines.Select(l =>
                        new StatementRow(
                            "مصروفات تشغيلية", l.AccountCode,
                            l.AccountName, Money(l.Amount))))
                    .ToList();
            IncomeTotalsText.Text =
                $"قائمة الدخل {period.From:yyyy-MM-dd} إلى " +
                $"{period.To:yyyy-MM-dd}: إيرادات {Money(income.TotalRevenue)} " +
                $"− تكاليف مشروعات {Money(income.TotalProjectCost)} = مجمل " +
                $"{Money(income.GrossProfit)}" +
                (income.GrossMarginRatio is { } margin
                    ? $" (هامش {margin.ToString("P1", CultureInfo.InvariantCulture)})"
                    : string.Empty) +
                $"؛ − مصروفات تشغيلية {Money(income.TotalOperatingExpense)} = " +
                (income.IsProfit
                    ? $"صافي ربح {Money(income.NetProfit)}"
                    : $"صافي خسارة {Money(-income.NetProfit)}") + ".";

            var position = package.FinancialPosition;
            PositionGrid.ItemsSource =
                position.AssetLines.Select(l => new StatementRow(
                        "أصول", l.AccountCode, l.AccountName,
                        Money(l.Amount)))
                    .Concat(position.LiabilityLines.Select(l =>
                        new StatementRow(
                            "التزامات", l.AccountCode, l.AccountName,
                            Money(l.Amount))))
                    .Concat(position.EquityLines.Select(l =>
                        new StatementRow(
                            "حقوق ملكية", l.AccountCode, l.AccountName,
                            Money(l.Amount))))
                    .Append(new StatementRow(
                        "نتيجة غير مقفلة", "—",
                        "نتيجة الفترة غير المقفلة بعد",
                        Money(position.UnclosedPeriodResult)))
                    .ToList();
            PositionTotalsText.Text =
                $"المركز المالي حتى {AsOf:yyyy-MM-dd}: أصول " +
                $"{Money(position.TotalAssets)} مقابل التزامات " +
                $"{Money(position.TotalLiabilities)} + حقوق ملكية " +
                $"{Money(position.TotalEquity)} + نتيجة غير مقفلة " +
                $"{Money(position.UnclosedPeriodResult)} = " +
                $"{Money(position.TotalLiabilitiesEquityAndResult)}؛ فرق " +
                $"{Money(position.Difference)} — " +
                (position.IsBalanced ? "متوازن ✓" : "غير متوازن ⚠");

            var gross = package.ProjectGross;
            var projectRows = gross.Projects
                .Select(p => new ProjectRow(
                    p.ProjectName is null
                        ? p.ProjectId
                        : $"{p.ProjectId} — {p.ProjectName}",
                    Money(p.Revenue), Money(p.ProjectCost),
                    Money(p.GrossProfit),
                    p.GrossMarginRatio is { } ratio
                        ? ratio.ToString(
                            "P1", CultureInfo.InvariantCulture)
                        : "—"))
                .ToList();
            if (gross.UnallocatedRevenue != 0m
                || gross.UnallocatedProjectCost != 0m)
                projectRows.Add(new ProjectRow(
                    "غير مخصص لمشروع (يظهر صراحة ولا يُوزَّع)",
                    Money(gross.UnallocatedRevenue),
                    Money(gross.UnallocatedProjectCost),
                    Money(gross.UnallocatedGrossProfit), "—"));
            ProjectGrid.ItemsSource = projectRows;

            ReconciliationGrid.ItemsSource = package.Reconciliation
                .Select(c => new ReconciliationRow(
                    c.NameAr, Money(c.Left), Money(c.Right),
                    Money(c.Difference),
                    c.IsPassed ? "ناجح ✓" : "فاشل ⚠"))
                .ToList();
            StatementsNotesText.Text =
                "تصنيف العرض مقترح ومصرّح: 5104/5105/5108 تكلفة مشروع " +
                "مباشرة وباقي المصروفات تشغيلية، وبُعد المشروع من " +
                "سطر القيد نفسه. لا قيود إقفال في GL بعد (كل قيد " +
                "IsClosing=false)، فالنتيجة تظهر غير مقفلة في المركز " +
                "المالي. حزمة القوائم " +
                (package.IsReconciled
                    ? "مطابقة بفحوصها ✓."
                    : "غير مطابقة بالكامل ⚠ — الفرق ظاهر في الفحوص ولا يُسوّى صامتًا.") +
                (_shadow is null
                    ? " لا قيود حقيقية ظلية في هذه الأرقام: تعذرت " +
                      "القراءة عند فتح الصفحة وسببها أسفل الصفحة."
                    : $" القيود الحقيقية الظلية المرحّلة ذاكريًا " +
                      $"{_shadowEntryIds.Count} (قراءة فقط حتى " +
                      $"{_shadow.To:yyyy-MM-dd})، وحكم إثباتها " +
                      (_shadow.IsProvenAndComplete
                          ? "مثبت مكتمل"
                          : "غير مكتمل الاعتماد") +
                      $"، بصمة {_shadow.Proof.Fingerprint}.") +
                (_demoEntryIds.Count == 0
                    ? " لا قيد تجريبي مرحّل في هذه الأرقام."
                    : $" تنبيه: {_demoEntryIds.Count} قيد تجريبي " +
                      "موسوم مرحّل في الذاكرة داخل هذه الأرقام؛ " +
                      "عكسه من تبويب القيد يصفّره، ولا يمس " +
                      "البيانات الحقيقية.");
        }

        // ---------- إقفال الفترة ----------

        private Plan4PeriodId CurrentPeriod =>
            Plan4PeriodId.FromDate(DateOnly.FromDateTime(AsOf));

        private IReadOnlyList<Plan4ChecklistItem> BuildChecklist(
            Plan4PeriodId period)
        {
            var trial = StatementBuilder.BuildTrialBalance(
                StatementEntries(),
                period.LastDay.ToDateTime(TimeOnly.MinValue));
            var facts = new Plan4PeriodCloseFacts(
                TrialBalanceDebit: trial.TotalDebitBalances,
                TrialBalanceCredit: trial.TotalCreditBalances,
                TreasuryDifference:
                    AttestTreasuryCheck.IsChecked == true ? 0m : null,
                BankDifference: null,
                ClientSubledgerDifference: 0m,
                SupplierSubledgerDifference: 0m,
                UnpostedDraftCount: _draftLines.Count > 0 ? 1 : 0,
                DuplicateDocumentNumberCount: 0,
                FutureDatedEntryCount: _ledger.Entries
                    .Count(e => e.Date > period.LastDay),
                BackupTaken: AttestBackupCheck.IsChecked == true,
                MissingAttachmentCount: 0,
                NegativeCustodyCount: 0);
            var actor = string.IsNullOrWhiteSpace(ActorBox.Text)
                ? "غير مصرّح"
                : ActorBox.Text.Trim();
            var items = Plan4PeriodCloseChecklist
                .BuildStandard(facts, actor, DateTimeOffset.Now)
                .ToList();

            const string attested =
                " — بإقرار تجريبي موسوم من الصفحة، لا فحص حقيقي";
            Plan4ChecklistItem Replace(
                string code, Func<Plan4ChecklistItem, Plan4ChecklistItem> map)
            {
                var index = items.FindIndex(i => i.Code == code);
                return items[index] = map(items[index]);
            }

            if (AttestTreasuryCheck.IsChecked == true)
                Replace("TREASURY-COUNT", i => i with
                {
                    Evidence = i.Evidence + attested
                });
            // الأستاذ المساعد التفصيلي غير مربوط: الظلي الحقيقي
            // مقروء ومثبت مقابل لقطة تشغيلية مجمّعة، لكن مطابقة
            // تفاصيل العملاء/الموردين بالحساب الرقابي فحص آخر
            // لم يُربط، فبلا إقرار يبقى معلقًا مانعًا ولا يُدّعى
            // تطابق لم يُفحص.
            foreach (var code in new[]
                     { "CLIENT-SUBLEDGER", "SUPPLIER-SUBLEDGER" })
                Replace(code, i => AttestSubledgersCheck.IsChecked == true
                    ? i with { Evidence = i.Evidence + attested }
                    : i with
                    {
                        Status = Plan4ChecklistItemStatus.Pending,
                        Evidence =
                            "الدفتر المساعد غير مربوط بهذه الصفحة بعد — " +
                            "لا مطابقة مُدّعاة" +
                            (_shadow is null
                                ? string.Empty
                                : $"؛ الظلي الحقيقي مقروء قراءة فقط " +
                                  $"({_shadowEntryIds.Count} قيدًا) " +
                                  "وإثباته مقابل لقطة مجمّعة لا " +
                                  "يغني عن مطابقة التفاصيل بالرقابي")
                    });
            if (AttestBackupCheck.IsChecked == true)
                Replace("BACKUP-TAKEN", i => i with
                {
                    Evidence = i.Evidence + attested
                });
            Replace("MISSING-ATTACHMENTS", i =>
                AttestAttachmentsCheck.IsChecked == true
                    ? i with { Evidence = i.Evidence + attested }
                    : i with
                    {
                        Status = Plan4ChecklistItemStatus.Pending,
                        Evidence = "المرفقات غير مربوطة بهذه الصفحة بعد"
                    });
            Replace("NEGATIVE-CUSTODY", i =>
                AttestCustodyCheck.IsChecked == true
                    ? i with { Evidence = i.Evidence + attested }
                    : i with
                    {
                        Status = Plan4ChecklistItemStatus.Pending,
                        Evidence = "عهد الموظفين غير مربوطة بهذه الصفحة بعد"
                    });
            return items;
        }

        private void RefreshPeriodClose()
        {
            var period = CurrentPeriod;
            var snapshot = _closeEngine.GetSnapshot(period);
            _savedPeriods.TryGetValue(period, out var savedPeriod);
            PeriodInfoText.Text =
                $"فترة الإقفال هي شهر «حتى تاريخ»: {period} " +
                $"({period.FirstDay:yyyy-MM-dd} إلى {period.LastDay:yyyy-MM-dd}) — " +
                (savedPeriod is not null
                    ? $"محفوظة في Plan4 وحالتها {savedPeriod.Status} " +
                      $"(إقفال {savedPeriod.CloseCount}، إعادة فتح " +
                      $"{savedPeriod.ReopenCount})، " +
                      (IsSavedPeriodClosed(period)
                          ? "لا تقبل الترحيل."
                          : "تقبل الترحيل.")
                    : snapshot is null
                        ? "غير مسجلة بعد."
                        : $"مسجلة وحالتها {PeriodStatusText(snapshot.Status)}، " +
                          (_closeEngine.CanPost(period)
                              ? "تقبل الترحيل."
                              : "لا تقبل الترحيل."));

            _checklist = BuildChecklist(period);
            ChecklistGrid.ItemsSource = _checklist
                .Select(i => new ChecklistRow(
                    i.Title,
                    i.Severity == Plan4ChecklistSeverity.Required
                        ? "إلزامي"
                        : "تحذيري",
                    i.Status switch
                    {
                        Plan4ChecklistItemStatus.Passed => "ناجح ✓",
                        Plan4ChecklistItemStatus.Failed => "فاشل ⚠",
                        Plan4ChecklistItemStatus.NotApplicable =>
                            "غير منطبق",
                        _ => "معلق"
                    },
                    string.IsNullOrWhiteSpace(i.Note)
                        ? i.Evidence ?? "—"
                        : $"{i.Evidence} — {i.Note}"))
                .ToList();
            var evaluation =
                Plan4PeriodCloseChecklist.Evaluate(_checklist);
            ChecklistEvalText.Text =
                $"تقييم القائمة: إلزامي مستوفى " +
                $"{evaluation.RequiredSatisfiedCount}/" +
                $"{evaluation.RequiredCount}، بنود تحذيرية " +
                $"{evaluation.WarningCount} — " +
                (evaluation.IsComplete
                    ? "مكتملة، الإقفال مسموح من جهة القائمة ✓"
                    : "غير مكتملة، الإقفال ممنوع ⚠") +
                (evaluation.Blockers.Count == 0
                    ? string.Empty
                    : Environment.NewLine + "الموانع:" +
                      Environment.NewLine + string.Join(
                          Environment.NewLine,
                          evaluation.Blockers.Select(b => "• " + b))) +
                (evaluation.Warnings.Count == 0
                    ? string.Empty
                    : Environment.NewLine + "التحذيرات الموثقة:" +
                      Environment.NewLine + string.Join(
                          Environment.NewLine,
                          evaluation.Warnings.Select(w => "• " + w)));

            var engineSnapshots = _closeEngine.Snapshots();
            var snapshotRows = engineSnapshots
                .Select(s =>
                {
                    _savedPeriods.TryGetValue(s.Period, out var saved);
                    bool savedClosed = saved?.Status
                        == Plan4GlPeriodStatus.Closed;
                    return new SnapshotRow(
                        s.Period.ToString(),
                        saved is null
                            ? PeriodStatusText(s.Status)
                            : saved.Status + " (محفوظة)",
                        saved?.CloseCount ?? s.CloseCount,
                        saved?.ReopenCount ?? s.ReopenCount,
                        savedClosed
                            ? "لا"
                            : _closeEngine.CanPost(s.Period)
                                ? "نعم" : "لا",
                        s.CurrentPackage?.Fingerprint
                            ?? (s.LastPackage is not null
                                ? $"أُعيد فتحها؛ آخر حزمة {s.LastPackage.Fingerprint}"
                                : _savedPackages.TryGetValue(
                                      s.Period, out var savedPackage)
                                    ? $"محفوظة دائمًا: {savedPackage.Fingerprint}"
                                    : "— لا حزمة بعد"));
                })
                .ToList();
            foreach (var saved in _savedPeriods
                         .Where(pair => engineSnapshots.All(
                             s => s.Period != pair.Key))
                         .OrderBy(pair => pair.Key))
            {
                snapshotRows.Add(new SnapshotRow(
                    saved.Key.ToString(),
                    saved.Value.Status + " (محفوظة)",
                    saved.Value.CloseCount,
                    saved.Value.ReopenCount,
                    saved.Value.Status
                        == Plan4GlPeriodStatus.Closed ? "لا" : "نعم",
                    _savedPackages.TryGetValue(
                        saved.Key, out var savedPackage)
                        ? $"محفوظة دائمًا: {savedPackage.Fingerprint}"
                        : "— لا حزمة محفوظة بعد"));
            }
            SnapshotsGrid.ItemsSource = snapshotRows
                .OrderBy(r => r.Period, StringComparer.Ordinal)
                .ToList();
            AuditGrid.ItemsSource = _closeEngine.AuditTrail()
                .Select(a => new AuditRow(
                    a.Sequence, a.EventType, a.Period.ToString(),
                    a.Approver is null
                        ? a.Actor
                        : $"{a.Actor} (اعتماد {a.Approver})",
                    a.Detail))
                .ToList();
        }

        private static string PeriodStatusText(Plan4PeriodStatus status) =>
            status switch
            {
                Plan4PeriodStatus.Open => "مفتوحة",
                Plan4PeriodStatus.Closed => "مقفلة",
                Plan4PeriodStatus.Reopened => "أُعيد فتحها",
                _ => status.ToString()
            };

        private void Attestation_Changed(object sender, RoutedEventArgs e) =>
            RefreshPeriodClose();

        private void RegisterPeriodButton_Click(
            object sender, RoutedEventArgs e)
        {
            var result = _closeEngine.RegisterPeriod(
                CurrentPeriod, ActorBox.Text?.Trim() ?? string.Empty,
                DateTimeOffset.Now);
            PeriodResultText.Text = result.Success
                ? $"سُجلت الفترة {CurrentPeriod} مفتوحة. التسجيل " +
                  "بالتسلسل الشهري المتجاور فقط؛ الفجوة أو التكرار " +
                  "يُرفضان. " + PersistPeriodNote(CurrentPeriod)
                : _savedPeriods.ContainsKey(CurrentPeriod)
                    ? $"الفترة {CurrentPeriod} مسجلة محفوظة أصلًا بحالة " +
                      $"{_savedPeriods[CurrentPeriod].Status}؛ لا تسجيل ثانيًا."
                    : "لم تُسجل الفترة:" + Environment.NewLine +
                      string.Join(Environment.NewLine,
                          result.Errors.Select(x => "• " + x));
            RefreshPeriodClose();
        }

        private void ClosePeriodButton_Click(
            object sender, RoutedEventArgs e)
        {
            var period = CurrentPeriod;
            if (IsSavedPeriodClosed(period)
                && _closeEngine.GetSnapshot(period)?.Status
                    != Plan4PeriodStatus.Closed)
            {
                PeriodResultText.Text =
                    $"الفترة {period} مقفلة محفوظة أصلًا؛ إعادة " +
                    "إقفالها تتطلب إعادة فتحها أولًا بسبب ومعتمِد.";
                RefreshPeriodClose();
                return;
            }
            RefreshPeriodClose();
            var trial = StatementBuilder.BuildTrialBalance(
                StatementEntries(),
                period.LastDay.ToDateTime(TimeOnly.MinValue));
            var balances = trial.Rows
                .Where(r => r.DebitBalance > 0m || r.CreditBalance > 0m)
                .Select(r => new Plan4PeriodBalanceLine(
                    r.AccountCode, r.AccountName,
                    r.DebitBalance, r.CreditBalance))
                .ToList();
            var result = _closeEngine.ClosePeriod(
                period, _checklist, balances,
                ActorBox.Text?.Trim() ?? string.Empty,
                DateTimeOffset.Now);
            PeriodResultText.Text = result.Success
                ? $"أُقفلت الفترة {period} (إقفال رقم " +
                  $"{result.Package!.CloseSequence}) بحزمة مجمدة: " +
                  $"مدين {Money(result.Package.TotalDebit)} = دائن " +
                  $"{Money(result.Package.TotalCredit)}، بصمة " +
                  $"{result.Package.Fingerprint}" +
                  (result.Package.PreviousFingerprint is null
                      ? " (أول حزمة في السلسلة)."
                      : $"، مربوطة ببصمة سابقتها {result.Package.PreviousFingerprint}.") +
                  " " + PersistPeriodNote(period,
                      ActorBox.Text?.Trim())
                : "لم تُقفل الفترة، ولم تتغير أي حالة:" +
                  Environment.NewLine + string.Join(
                      Environment.NewLine,
                      result.Errors.Select(x => "• " + x));
            RefreshPeriodClose();
        }

        private void ReopenPeriodButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (IsSavedPeriodClosed(CurrentPeriod)
                && _closeEngine.GetSnapshot(CurrentPeriod)?.Status
                    != Plan4PeriodStatus.Closed)
            {
                string reason = ReopenReasonBox.Text?.Trim()
                    ?? string.Empty;
                string requester = ReopenRequesterBox.Text?.Trim()
                    ?? string.Empty;
                string approver = ReopenApproverBox.Text?.Trim()
                    ?? string.Empty;
                if (reason.Length
                        < Plan4PeriodCloseEngine
                            .MinimumReopenReasonLength
                    || requester.Length == 0
                    || approver.Length == 0
                    || string.Equals(requester, approver,
                        StringComparison.OrdinalIgnoreCase))
                {
                    PeriodResultText.Text =
                        "إعادة فتح الفترة المقفلة المحفوظة تتطلب " +
                        "سببًا موثقًا وطالبًا ومعتمِدًا مختلفًا عنه.";
                    RefreshPeriodClose();
                    return;
                }
                var previous = _savedPeriods[CurrentPeriod];
                try
                {
                    var saved = Sync(() =>
                        _glRepository.SavePeriodAsync(
                            new GlPeriodEntity
                            {
                                CompanyId = Plan4CompanyId,
                                Year = CurrentPeriod.Year,
                                Month = CurrentPeriod.Month,
                                Status = Plan4GlPeriodStatus.Reopened,
                                CloseCount = previous.CloseCount,
                                ReopenCount = previous.ReopenCount + 1,
                                ClosedAtUtc = previous.ClosedAtUtc,
                                ClosedByRef = previous.ClosedByRef,
                                LastReopenReason = reason,
                                LastReopenRequestedBy = requester,
                                LastReopenApprovedBy = approver
                            }));
                    _savedPeriods[CurrentPeriod] = saved;
                    PeriodResultText.Text =
                        $"أُعيد فتح الفترة {CurrentPeriod} المحفوظة " +
                        "بسبب موثق واعتماد شخص آخر، وحُفظت حالتها " +
                        "الجديدة دائمًا في Plan4؛ حزمة إقفالها " +
                        "السابقة محفوظة ببصمتها وتظهر في جدول " +
                        "الفترات.";
                }
                catch (Exception ex)
                {
                    PeriodResultText.Text =
                        "تعذّرت إعادة فتح الفترة المحفوظة: "
                        + ex.Message;
                }
                RefreshPeriodClose();
                return;
            }
            var result = _closeEngine.ReopenPeriod(
                CurrentPeriod,
                ReopenReasonBox.Text,
                ReopenRequesterBox.Text,
                ReopenApproverBox.Text,
                DateTimeOffset.Now);
            PeriodResultText.Text = result.Success
                ? $"أُعيد فتح الفترة {CurrentPeriod} بسبب موثق " +
                  "واعتماد شخص آخر غير الطالب؛ إعادة الإقفال " +
                  "تنتج حزمة جديدة. " + PersistPeriodNote(CurrentPeriod)
                : "لم تُعد فتح الفترة:" + Environment.NewLine +
                  string.Join(Environment.NewLine,
                      result.Errors.Select(x => "• " + x));
            RefreshPeriodClose();
        }

        private void VerifyPackagesButton_Click(
            object sender, RoutedEventArgs e)
        {
            var result = _closeEngine.VerifyAllPackages();
            PeriodResultText.Text = result.Success
                ? "كل الحزم المجمدة سليمة البصمة وسلسلتها متصلة " +
                  "بترتيب أحداث الإقفال الفعلي ✓" +
                  (_savedPackages.Count == 0
                      && _closeEngine.Snapshots()
                          .All(s => s.CloseCount == 0)
                      ? " (لا حزم بعد أصلًا — التحقق فارغ صادقًا.)"
                      : $" والحزم المحفوظة دائمًا المسترجعة "
                        + $"{_savedPackages.Count} تحققت "
                        + "بصماتها عند فتح الصفحة.")
                : "عيب في الحزم المجمدة:" + Environment.NewLine +
                  string.Join(Environment.NewLine,
                      result.Errors.Select(x => "• " + x));
        }

        // ---------- التحديث العام ----------

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            RefreshView();
            // تحديث العرض لا يعيد قراءة قاعدة البيانات حتى لا
            // تتضاعف القيود الظلية؛ لقطة حقيقية جديدة بإعادة
            // فتح الصفحة.
            if (!StatusText.Text.StartsWith(
                    "تعذر تحديث العرض", StringComparison.Ordinal))
                StatusText.Text = _shadowStatus + Environment.NewLine +
                    "حُدّث العرض من اللقطة المقروءة عند فتح " +
                    "الصفحة؛ لقراءة حقيقية جديدة أعد فتح الصفحة.";
        }

        /// <summary>
        /// يعيد حساب كل التبويبات من الدفتر الظلي الذاكري
        /// الحالي (حقيقي مقروء قراءة فقط + يدوي/تجريبي موسوم).
        /// </summary>
        public void RefreshView()
        {
            try
            {
                RefreshDraft();
                RefreshPosted();
                RefreshTrialAndStatements();
                RefreshPeriodClose();
                RenderAccountDetails(
                    (ChartTree.SelectedItem as ChartNode)?.Account);
                var entries = _ledger.Entries;
                SummaryText.Text =
                    $"قيود مرحّلة في الدفتر الظلي: {entries.Count} " +
                    $"(محفوظة دائمًا {_savedEntryIds.Count}، حقيقي ظلي {_shadowEntryIds.Count}، " +
                    $"تجريبي موسوم {_demoEntryIds.Count}، " +
                    $"معكوسة {entries.Count(e => e.Status == GlEntryStatus.Reversed)}، " +
                    $"عكسية {entries.Count(e => e.IsReversal)}) — " +
                    $"حسابات الدليل المقترح {_chart.Accounts.Count}" +
                    (_shadow is null
                        ? " — تعذرت قراءة الحقيقي، السبب أسفل الصفحة."
                        : $" — إثبات الظلي " +
                          (_shadow.IsProvenAndComplete
                              ? "مثبت مكتمل ✓"
                              : "غير مكتمل الاعتماد ⚠") +
                          $"، متخطاة {_shadow.Skipped.Count}، " +
                          $"مرفوضة {_shadow.ErrorsBySourceRef.Count}.");
            }
            catch (Exception ex)
            {
                StatusText.Text = "تعذر تحديث العرض: " + ex.Message;
            }
        }
    }
}
