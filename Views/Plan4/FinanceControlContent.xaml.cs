using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Finance;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Reconciliation;

namespace SimpleAccountingAppNew.Views.Plan4
{
    /// <summary>
    /// صفحة الرقابة المالية لخطة 4 داخل الـShell: التزامات
    /// قبل الفاتورة، أعمار مدينين ودائنين، احتجاز ضمان،
    /// وتسوية بنك وخزينة وعهد مع بوابة منع الإقفال. كل رقم
    /// محسوب بالمنطق النقي القائم (Plan4CommitmentLedger،
    /// Plan4AgingReport، Plan4RetentionLedger،
    /// DeterministicReconciliationLogic،
    /// ReconciliationCloseGate) من مدخلات مرحّلة تُسلَّم
    /// للصفحة عبر LoadFinanceInputs و
    /// LoadReconciliationRequests أو تُدخل يدويًا للمراجعة.
    /// الصفحة لا تقرأ قاعدة بيانات ولا تحفظ ولا تنشئ قيودًا
    /// ولا تغيّر رصيدًا؛ الربط بالبيانات التشغيلية القائمة
    /// عبر LoadOperationalSnapshot: لقطة قراءة فقط يسلّمها
    /// المستدعي، يحوّلها FinanceOperationalAdapter إلى
    /// المدخلات نفسها مع تنبيهات تحويل وتشخيص استبعاد
    /// يظهران في الصفحة ولا يُبتلعان.
    ///
    /// خطة 4 — 30/100: الصفحة تحمل عند فتحها البيانات
    /// الفعلية بنفسها (اتفاقات/مستخلصات/فواتير شراء/
    /// احتجاز من الجداول القائمة قراءة فقط) وتضيف إليها
    /// المدخلات اليدوية المحفوظة دائمًا في كيانات Plan4
    /// المالية (Plan4FinanceCommitments/OpenItems/
    /// Retentions)؛ الإضافة اليدوية تُحفظ قبل ظهورها،
    /// وحذفها يحذف صفها المحفوظ، أما صفوف التشغيل
    /// المشتقة فحذفها من الصفحة إخفاء مؤقت لا يمس
    /// مصدرها وتعود بإعادة الفتح. مهمتا 27 و30:
    /// نطاقات التسوية وحركاتها وحسمها اليدوي محفوظة
    /// دائمًا في جدول AppMetaEntries القائم عبر
    /// Plan4MetaJsonStore (لا كيان تسوية مخصص بعد)
    /// وتُحمَّل عند فتح الصفحة فتبقى بعد إغلاقها، وفشل
    /// حفظ أي تعديل يتراجع عنه ولا يظهر كمحفوظ. قاعدة
    /// بلا جداول Plan4 بعد (قبل
    /// الترحيل) تظهر سببها صراحة ولا يُدّعى حفظ.
    /// </summary>
    public partial class FinanceControlContent : UserControl
    {
        private static readonly string[] DirectionLabels = {
            "حق لنا — مدينون", "التزام علينا — دائنون"
        };

        private static readonly string[] ScopeKindLabels = {
            "البنك", "الخزينة", "العهدة"
        };

        private readonly List<Plan4CommitmentInput> _commitments = new();
        private readonly List<Plan4OpenItemInput> _openItems = new();
        private readonly List<Plan4RetentionInput> _retentions = new();
        private readonly Dictionary<string, ScopeState> _scopes = new(StringComparer.Ordinal);

        // آخر تحويل تشغيلي حمّل الصفحة: نتيجته كاملة للقراءة
        // (تشخيص وتفصيل مدفوع)، وتنبيهات تحويله وحدها تُدمج
        // في تنبيهات التبويبات الثلاثة حتى لا تضيع بين
        // تنبيهات الدفاتر. أي تعديل يدوي لاحق على المدخلات
        // يمسحهما، فلا تُنسب أرقام معدّلة للمحوّل.
        private FinanceOperationalResult? _operationalResult;
        private IReadOnlyList<string> _operationalWarnings = Array.Empty<string>();

        // مفاتيح (اتجاه|معرّف) المدخلات اليدوية المحفوظة
        // في كيانات Plan4: بها يُفرَّق عند الحذف بين صف
        // يدوي محفوظ يُحذف من القاعدة وصف تشغيلي مشتق
        // يُخفى من الصفحة فقط. CompanyId=1: ملف القاعدة
        // الواحد شركة واحدة في تصميم البرنامج القائم،
        // ولا جدول شركات رقمي يُشتق منه بعد.
        private const long Plan4CompanyId = 1;
        private readonly HashSet<string> _manualCommitmentKeys = new(StringComparer.Ordinal);
        private readonly HashSet<string> _manualOpenItemKeys = new(StringComparer.Ordinal);
        private readonly HashSet<string> _manualRetentionKeys = new(StringComparer.Ordinal);

        public FinanceControlContent()
        {
            InitializeComponent();
            CommitmentDirectionCombo.ItemsSource = DirectionLabels;
            CommitmentDirectionCombo.SelectedIndex = 1;
            OpenItemDirectionCombo.ItemsSource = DirectionLabels;
            OpenItemDirectionCombo.SelectedIndex = 0;
            RetentionDirectionCombo.ItemsSource = DirectionLabels;
            RetentionDirectionCombo.SelectedIndex = 0;
            AgingBasisCombo.ItemsSource = new[]
            {
                "من تاريخ الاستحقاق — أيام التأخر", "من تاريخ الفاتورة — عمر الدين"
            };
            AgingBasisCombo.SelectedIndex = 0;
            ReconScopeKindCombo.ItemsSource = ScopeKindLabels;
            ReconScopeKindCombo.SelectedIndex = 0;
            EntrySideCombo.ItemsSource = new[]
            {
                "الدليل الخارجي", "الدفتر"
            };
            EntrySideCombo.SelectedIndex = 0;

            DateTime today = DateTime.Today;
            AsOfPicker.SelectedDate = today;
            OpenItemInvoiceDatePicker.SelectedDate = today;
            OpenItemDueDatePicker.SelectedDate = today.AddDays(30);
            RetentionReleaseDuePicker.SelectedDate = today.AddMonths(12);
            EntryDatePicker.SelectedDate = today;
            ReconFromPicker.SelectedDate = new DateTime(today.Year, today.Month, 1);
            ReconToPicker.SelectedDate = today;
            RefreshAll();
            LoadFromDatabase();
            LoadPersistedScopes();
        }

        public int CommitmentCount => _commitments.Count;
        public int OpenItemCount => _openItems.Count;
        public int RetentionCount => _retentions.Count;
        public int ReconciliationScopeCount => _scopes.Count;

        /// <summary>آخر نتيجة تحويل تشغيلي، أو null إن كانت
        /// المدخلات الحالية يدوية/مرحّلة بلا محوّل.</summary>
        public FinanceOperationalResult? LastOperationalResult => _operationalResult;

        /// <summary>
        /// تسليم مدخلات مرحّلة من مستندات البرنامج (عقود
        /// وأوامر شراء وفواتير واحتجازات) لتحل محل المدخل
        /// يدويًا، ثم إعادة حساب التبويبات الثلاثة.
        /// </summary>
        public void LoadFinanceInputs(IEnumerable<Plan4CommitmentInput> commitments,
            IEnumerable<Plan4OpenItemInput> openItems, IEnumerable<Plan4RetentionInput> retentions,
            DateOnly? asOf = null)
        {
            ArgumentNullException.ThrowIfNull(commitments);
            ArgumentNullException.ThrowIfNull(openItems);
            ArgumentNullException.ThrowIfNull(retentions);
            ClearOperationalState();
            _manualCommitmentKeys.Clear();
            _manualOpenItemKeys.Clear();
            _manualRetentionKeys.Clear();
            _commitments.Clear();
            _commitments.AddRange(commitments);
            _openItems.Clear();
            _openItems.AddRange(openItems);
            _retentions.Clear();
            _retentions.AddRange(retentions);
            if (asOf.HasValue)
                AsOfPicker.SelectedDate = asOf.Value.ToDateTime(TimeOnly.MinValue);
            RefreshCommitments();
            RefreshAging();
            RefreshRetentions();
            SetStatus($"حُمّلت مدخلات مرحّلة: {_commitments.Count} التزام، " + $"{_openItems.Count} بند مفتوح، " +
                $"{_retentions.Count} احتجاز.");
        }

        /// <summary>
        /// ربط قراءة فقط بالبيانات التشغيلية القائمة: لقطة
        /// حمّلها المستدعي بلا تتبّع تُحوَّل بـ
        /// FinanceOperationalAdapter (اتفاقات مقاول وفواتير
        /// شراء وأحداث احتجاز) وتحل مدخلاتها محل المدخل
        /// يدويًا، مع إبقاء تنبيهات التحويل وتشخيص الاستبعاد
        /// ظاهرين. لا قاعدة ولا حفظ ولا تعديل كيان هنا،
        /// والأعمار بأساس تاريخ الفاتورة كما في المحوّل إذ
        /// لا تاريخ استحقاق قائم فلا يُخترع أجل. يعيد نتيجة
        /// التحويل كاملة لمن يريد تفصيل المدفوع والتشخيص.
        /// </summary>
        public FinanceOperationalResult LoadOperationalSnapshot(FinanceOperationalSnapshot snapshot,
            DateOnly? asOf = null, FinanceOperationalOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            DateOnly effectiveAsOf = asOf ?? SelectedDate(AsOfPicker, "تاريخ القياس");
            FinanceOperationalResult result = FinanceOperationalAdapter.Build(snapshot, effectiveAsOf, options);
            // أساس المحوّل نفسه قبل التحميل حتى تطابق عناوين
            // الشرائح دلالة الأرقام المعروضة.
            AgingBasisCombo.SelectedIndex = 1;
            LoadFinanceInputs(result.CommitmentInputs, result.OpenItemInputs, result.RetentionInputs, result.AsOf);
            _operationalResult = result;
            _operationalWarnings = result.Warnings;
            RefreshCommitments();
            RefreshAging();
            RefreshRetentions();
            FinanceOperationalDiagnostics d = result.Diagnostics;
            SetStatus($"حُمّلت البيانات التشغيلية قراءة فقط عند {DateText(result.AsOf)} ({result.Currency}): " +
                $"{_commitments.Count} التزام، {_openItems.Count} بند مفتوح، {_retentions.Count} احتجاز. " +
                $"استُبعد يدفعها العميل مباشرة: {d.ClientDirectAgreementsExcluded} اتفاق و" +
                $"{d.ClientDirectPurchaseInvoicesExcluded} فاتورة شراء؛ " +
                $"فواتير غير معتمدة دخلت بتنبيه: {d.UnapprovedPurchaseInvoicesIncluded}؛ " +
                $"تُخطي مكرر {d.DuplicateRecordsSkipped} ويتيم {d.OrphanRecordsSkipped} " +
                $"وغير صالح {d.InvalidRecordsSkipped}؛ احتجاز بلا تاريخ إفراج معروف: " +
                $"{d.RetentionWithoutReleaseDateCount} بمبلغ {Money(d.RetentionWithoutReleaseDateAmount)}؛ " +
                $"تنبيهات التحويل {result.Warnings.Count} ظاهرة في التبويبات.");
            return result;
        }

        private void ClearOperationalState()
        {
            _operationalResult = null;
            _operationalWarnings = Array.Empty<string>();
        }

        /// <summary>
        /// تسليم طلبات تسوية مرحّلة (بنك/خزينة/عهد) لتحل محل
        /// المدخل يدويًا، مع ضبط فترة الصفحة على فترة أول
        /// طلب، ثم حساب التسوية وبوابة الإقفال فورًا.
        /// </summary>
        public void LoadReconciliationRequests(IEnumerable<ScopeReconciliationRequest> requests)
        {
            ArgumentNullException.ThrowIfNull(requests);
            List<ScopeReconciliationRequest> list = requests.ToList();
            _scopes.Clear();
            foreach (ScopeReconciliationRequest request in list)
            {
                var state = new ScopeState(request.Scope)
                {
                    OpeningBalance = request.OpeningBalance, DeclaredClosingBalance = request.DeclaredClosingBalance,
                    ExternalEvidencePresent = request.ExternalEvidencePresent, EmptyPeriodConfirmed =
                        request.EmptyPeriodConfirmed
                };
                state.Ledger.AddRange(request.LedgerEntries);
                state.External.AddRange(request.ExternalEntries);
                if (request.ManualPairs != null)
                    state.Manual.AddRange(request.ManualPairs);
                _scopes[ScopeKey(request.Scope)] = state;
            }
            if (list.Count > 0)
            {
                ReconFromPicker.SelectedDate = list[0].PeriodFrom.ToDateTime(TimeOnly.MinValue);
                ReconToPicker.SelectedDate = list[0].PeriodTo.ToDateTime(TimeOnly.MinValue);
                ShowScopeInForm(list[0].Scope);
            }
            RefreshEntriesGrid();
            ComputeReconciliation(saveCurrentScope: false);
        }

        // ---------- التزامات ----------

        private void AddCommitment_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var input = new Plan4CommitmentInput
                {
                    Id = CommitmentIdBox.Text.Trim(), PartyId = CommitmentPartyIdBox.Text.Trim(),
                    PartyName = CommitmentPartyNameBox.Text.Trim(), Direction = SelectedDirection(
                        CommitmentDirectionCombo), Currency = CommitmentCurrencyBox.Text.Trim(),
                    CommittedAmount = ParseDecimal(CommitmentCommittedBox.Text, "الملتزم به"),
                    InvoicedAmount = ParseDecimal(CommitmentInvoicedBox.Text, "المفوتر"), PaidAmount = ParseDecimal(
                        CommitmentPaidBox.Text, "المدفوع")
                };
                // تحقق المنطق نفسه قبل الإضافة، ورفض المكرر
                // داخل الاتجاه الواحد برسالة عربية صريحة.
                Plan4CommitmentLedger.Calculate(input);
                if (_commitments.Any(c => c.Direction == input.Direction
                        && string.Equals(c.Id.Trim(), input.Id, StringComparison.Ordinal)))
                    throw new InvalidOperationException($"معرّف التزام مكرر داخل الاتجاه الواحد: {input.Id}");
                PersistManualCommitment(input);
                _commitments.Add(input);
                _manualCommitmentKeys.Add(ManualKey(input.Direction, input.Id));
                CommitmentIdBox.Text = string.Empty;
                RefreshCommitments();
                SetStatus($"أُضيف الالتزام اليدوي {input.Id} وحُفظ دائمًا في كيانات Plan4 المالية وأُعيد الحساب.");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void RemoveCommitment_Click(object sender, RoutedEventArgs e)
        {
            if (CommitmentsGrid.SelectedItem is not CommitmentRow row)
            {
                SetStatus("اختر سطر التزام من الجدول لحذفه.");
                return;
            }
            bool manual = _manualCommitmentKeys.Contains(ManualKey(row.Direction, row.Id));
            try
            {
                if (manual)
                    DeleteManualCommitment(row.Direction, row.Id);
            }
            catch (Exception ex) { SetStatus(ex.Message); return; }
            _commitments.RemoveAll(c => c.Direction == row.Direction
                && string.Equals(c.Id.Trim(), row.Id, StringComparison.Ordinal));
            _manualCommitmentKeys.Remove(ManualKey(row.Direction, row.Id));
            RefreshCommitments();
            SetStatus(manual
                ? $"حُذف الالتزام اليدوي {row.Id} من الصفحة ومن حفظ Plan4 الدائم."
                : $"أُخفي الالتزام التشغيلي {row.Id} من الصفحة فقط؛ مصدره في المستندات القائمة لم يُمس ويعود بإعادة فتح الصفحة.");
        }

        private void ClearCommitments_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int deleted = DeleteAllManualCommitments();
                _commitments.Clear();
                _manualCommitmentKeys.Clear();
                RefreshCommitments();
                SetStatus($"مُسحت الالتزامات من الصفحة وحُذف {deleted} التزام يدوي من حفظ Plan4 الدائم؛ الالتزامات التشغيلية المشتقة تعود بإعادة فتح الصفحة من مصدرها.");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void RefreshCommitments()
        {
            try
            {
                Plan4CommitmentResult result = Plan4CommitmentLedger.Summarize(_commitments);
                CommitmentSummariesGrid.ItemsSource = result.Summaries.Select(s => new CommitmentSummaryRow(
                        DirectionText(s.Direction), s.Currency, s.Count,
                        Money(s.TotalCommitted), Money(s.TotalInvoiced), Money(s.TotalPaid),
                        Money(s.TotalUninvoicedRemaining), Money(s.TotalInvoicedOutstanding), Money(s.TotalAdvance),
                        Money(s.TotalOverInvoiced), Money(s.TotalRemainingObligation))).ToList();
                CommitmentsGrid.ItemsSource = result.Summaries.SelectMany(s => s.Lines).Select(l => new CommitmentRow(
                        l.Id, l.Direction, PartyText(l.PartyId, l.PartyName), DirectionText(l.Direction), l.Currency,
                        Money(l.CommittedAmount), Money(l.InvoicedAmount), Money(l.PaidAmount),
                        Money(l.UninvoicedRemaining), Money(l.InvoicedOutstanding), Money(l.AdvanceAmount),
                        Money(l.OverInvoicedAmount), Money(l.RemainingObligation), Percent(l.InvoicedPercent),
                        Percent(l.PaidPercent), CommitmentStatusText(l.Status), CommitmentFlagsText(l.Flags)))
                    .ToList();
                CommitmentSummaryText.Text = result.Summaries.Count == 0
                    ? "لا التزامات مدخلة بعد — أضف التزامًا من الأعلى " + "أو سلّم مدخلات مرحّلة للصفحة."
                    : string.Join("\n", result.Summaries.Select(s =>
                        $"{DirectionText(s.Direction)} ({s.Currency}): " + $"{s.Count} التزام، المتبقي للتسوية " +
                        $"{Money(s.TotalRemainingObligation)}، منه مفوتر " +
                        $"غير مسدد {Money(s.TotalInvoicedOutstanding)} " + $"وغير مفوتر بعد " +
                        $"{Money(s.TotalUninvoicedRemaining)}."));
                CommitmentWarningsText.Text = WarningsText(WithOperationalWarnings(result.Warnings));
            }
            catch (Exception ex)
            {
                CommitmentSummaryText.Text = ex.Message;
                CommitmentWarningsText.Text = string.Empty;
            }
        }

        // ---------- أعمار ----------

        private void AddOpenItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var input = new Plan4OpenItemInput
                {
                    Id = OpenItemIdBox.Text.Trim(), PartyId = OpenItemPartyIdBox.Text.Trim(),
                    PartyName = OpenItemPartyNameBox.Text.Trim(), Direction = SelectedDirection(
                        OpenItemDirectionCombo), Currency = OpenItemCurrencyBox.Text.Trim(),
                    InvoiceDate = SelectedDate(OpenItemInvoiceDatePicker, "تاريخ الفاتورة"), DueDate = SelectedDate(
                        OpenItemDueDatePicker, "تاريخ الاستحقاق"), OriginalAmount = ParseDecimal(
                        OpenItemOriginalBox.Text, "القيمة الأصلية"), PaidAmount = ParseDecimal(
                        OpenItemPaidBox.Text, "المسدد من البند")
                };
                if (_openItems.Any(i => i.Direction == input.Direction
                        && string.Equals(i.Id.Trim(), input.Id, StringComparison.Ordinal)))
                    throw new InvalidOperationException($"معرّف بند مفتوح مكرر داخل الاتجاه الواحد: {input.Id}");
                PersistManualOpenItem(input);
                _openItems.Add(input);
                _manualOpenItemKeys.Add(ManualKey(input.Direction, input.Id));
                try { RefreshAging(throwOnError: true); }
                catch
                {
                    _openItems.Remove(input);
                    _manualOpenItemKeys.Remove(ManualKey(input.Direction, input.Id));
                    try { DeleteManualOpenItem(input.Direction, input.Id); }
                    catch { /* الحذف التعويضي فشل: يبقى الصف محفوظًا ويظهر عند إعادة الفتح، والخطأ الأصلي هو المعلن */ }
                    RefreshAging();
                    throw;
                }
                OpenItemIdBox.Text = string.Empty;
                SetStatus($"أُضيف البند المفتوح اليدوي {input.Id} وحُفظ دائمًا في كيانات Plan4 المالية وأُعيد حساب الأعمار.");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void RemoveOpenItem_Click(object sender, RoutedEventArgs e)
        {
            if (OpenItemsGrid.SelectedItem is not OpenItemRow row)
            {
                SetStatus("اختر بندًا من جدول البنود المدخلة لحذفه.");
                return;
            }
            bool manual = _manualOpenItemKeys.Contains(ManualKey(row.Direction, row.Id));
            try
            {
                if (manual)
                    DeleteManualOpenItem(row.Direction, row.Id);
            }
            catch (Exception ex) { SetStatus(ex.Message); return; }
            _openItems.RemoveAll(i => i.Direction == row.Direction
                && string.Equals(i.Id.Trim(), row.Id, StringComparison.Ordinal));
            _manualOpenItemKeys.Remove(ManualKey(row.Direction, row.Id));
            RefreshAging();
            SetStatus(manual
                ? $"حُذف البند اليدوي {row.Id} من الصفحة ومن حفظ Plan4 الدائم."
                : $"أُخفي البند التشغيلي {row.Id} من الصفحة فقط؛ فاتورته القائمة لم تُمس ويعود بإعادة فتح الصفحة.");
        }

        private void ClearOpenItems_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int deleted = DeleteAllManualOpenItems();
                _openItems.Clear();
                _manualOpenItemKeys.Clear();
                RefreshAging();
                SetStatus($"مُسحت البنود المفتوحة من الصفحة وحُذف {deleted} بند يدوي من حفظ Plan4 الدائم؛ بنود الفواتير القائمة تعود بإعادة فتح الصفحة من مصدرها.");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void AgingBasisCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshAging();

        private void RefreshAging(bool throwOnError = false)
        {
            try
            {
                DateOnly asOf = SelectedDate(AsOfPicker, "تاريخ القياس");
                Plan4AgingBasis basis = AgingBasisCombo.SelectedIndex == 1 ? Plan4AgingBasis.InvoiceDate
                    : Plan4AgingBasis.DueDate;
                Plan4AgingResult result = Plan4AgingReport.Build(_openItems, asOf, basis);
                AgingSummariesGrid.ItemsSource = result.Summaries.Select(s => new AgingSummaryRow(
                        DirectionText(s.Direction), s.Currency, Money(s.TotalOutstanding), Money(s.NotYetDueAmount),
                        Money(s.OverdueAmount), s.OpenCount, s.SettledCount, Money(s.CreditBalanceAmount),
                        s.WeightedAverageDaysPastDue.ToString("0.00", CultureInfo.InvariantCulture),
                        s.OldestDaysPastDue)).ToList();
                AgingBucketsGrid.ItemsSource = result.Summaries.SelectMany(s => s.Buckets.Select(b =>
                        new AgingBucketRow(DirectionText(s.Direction), s.Currency, b.Label, Money(b.Amount), b.Count,
                            Percent(b.PercentOfOutstanding)))).ToList();
                AgingPartiesGrid.ItemsSource = result.Summaries.SelectMany(s => s.Parties.Select(p =>
                        new AgingPartyRow(DirectionText(s.Direction), s.Currency, PartyText(p.PartyId, p.PartyName),
                            Money(p.TotalOutstanding), Money(p.OverdueAmount), p.OpenCount,
                            string.Join(" | ", s.Buckets.Select((b, index) => $"{b.Label}: " +
                                    Money(p.BucketAmounts[index])))))).ToList();
                OpenItemsGrid.ItemsSource = _openItems.Select(i => new OpenItemRow(i.Id, i.Direction,
                        PartyText(i.PartyId, i.PartyName), DirectionText(i.Direction),
                        i.Currency.Trim().ToUpperInvariant(), DateText(i.InvoiceDate), DateText(i.DueDate),
                        Money(i.OriginalAmount), Money(i.PaidAmount), Money(i.OriginalAmount - i.PaidAmount)))
                    .ToList();
                AgingSummaryText.Text = result.Summaries.Count == 0 ? "لا بنود مفتوحة مدخلة بعد — أضف فاتورة أو " +
                      "مستخلصًا من الأعلى أو سلّم مدخلات مرحّلة." : string.Join("\n", result.Summaries.Select(s =>
                        $"{DirectionText(s.Direction)} ({s.Currency}) " + $"عند {DateText(s.AsOf)}: مفتوح " +
                        $"{Money(s.TotalOutstanding)}، متأخر " + $"{Money(s.OverdueAmount)}، غير مستحق بعد " +
                        $"{Money(s.NotYetDueAmount)}، أقدم تأخر " + $"{s.OldestDaysPastDue} يوم."));
                AgingWarningsText.Text = WarningsText(WithOperationalWarnings(result.Warnings));
            }
            catch (Exception ex)
            {
                if (throwOnError) throw;
                AgingSummaryText.Text = ex.Message;
                AgingWarningsText.Text = string.Empty;
            }
        }

        // ---------- احتجاز ----------

        private void AddRetention_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var input = new Plan4RetentionInput
                {
                    Id = RetentionIdBox.Text.Trim(), PartyId = RetentionPartyIdBox.Text.Trim(),
                    PartyName = RetentionPartyNameBox.Text.Trim(), Direction = SelectedDirection(
                        RetentionDirectionCombo), Currency = RetentionCurrencyBox.Text.Trim(),
                    WithheldAmount = ParseDecimal(RetentionWithheldBox.Text, "المحتجز"),
                    ReleasedAmount = ParseDecimal(RetentionReleasedBox.Text, "المفرج عنه"),
                    ForfeitedAmount = ParseDecimal(RetentionForfeitedBox.Text, "المصادر نهائيًا"),
                    ReleaseDueDate = SelectedDate(RetentionReleaseDuePicker, "تاريخ استحقاق الإفراج")
                };
                Plan4RetentionLedger.Calculate(input, SelectedDate(AsOfPicker, "تاريخ القياس"));
                if (_retentions.Any(r => r.Direction == input.Direction
                        && string.Equals(r.Id.Trim(), input.Id, StringComparison.Ordinal)))
                    throw new InvalidOperationException($"معرّف بند احتجاز مكرر داخل الاتجاه الواحد: {input.Id}");
                PersistManualRetention(input);
                _retentions.Add(input);
                _manualRetentionKeys.Add(ManualKey(input.Direction, input.Id));
                RetentionIdBox.Text = string.Empty;
                RefreshRetentions();
                SetStatus($"أُضيف الاحتجاز اليدوي {input.Id} وحُفظ دائمًا في كيانات Plan4 المالية وأُعيد الحساب.");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void RemoveRetention_Click(object sender, RoutedEventArgs e)
        {
            if (RetentionsGrid.SelectedItem is not RetentionRow row)
            {
                SetStatus("اختر سطر احتجاز من الجدول لحذفه.");
                return;
            }
            bool manual = _manualRetentionKeys.Contains(ManualKey(row.Direction, row.Id));
            try
            {
                if (manual)
                    DeleteManualRetention(row.Direction, row.Id);
            }
            catch (Exception ex) { SetStatus(ex.Message); return; }
            _retentions.RemoveAll(r => r.Direction == row.Direction
                && string.Equals(r.Id.Trim(), row.Id, StringComparison.Ordinal));
            _manualRetentionKeys.Remove(ManualKey(row.Direction, row.Id));
            RefreshRetentions();
            SetStatus(manual
                ? $"حُذف الاحتجاز اليدوي {row.Id} من الصفحة ومن حفظ Plan4 الدائم."
                : $"أُخفي الاحتجاز التشغيلي {row.Id} من الصفحة فقط؛ أحداث احتجازه القائمة لم تُمس ويعود بإعادة فتح الصفحة.");
        }

        private void ClearRetentions_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int deleted = DeleteAllManualRetentions();
                _retentions.Clear();
                _manualRetentionKeys.Clear();
                RefreshRetentions();
                SetStatus($"مُسحت بنود الاحتجاز من الصفحة وحُذف {deleted} بند يدوي من حفظ Plan4 الدائم؛ احتجاز المستخلصات القائم يعود بإعادة فتح الصفحة من مصدره.");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void RefreshRetentions()
        {
            try
            {
                DateOnly asOf = SelectedDate(AsOfPicker, "تاريخ القياس");
                Plan4RetentionResult result = Plan4RetentionLedger.Summarize(_retentions, asOf);
                RetentionSummariesGrid.ItemsSource = result.Summaries.Select(s => new RetentionSummaryRow(
                        DirectionText(s.Direction), s.Currency, s.Count,
                        Money(s.TotalWithheld), Money(s.TotalReleased), Money(s.TotalForfeited),
                        Money(s.TotalOutstanding), Money(s.TotalReleasableNow), Money(s.TotalNotYetReleasable),
                        Money(s.TotalOverdueForRelease), s.NextReleaseDate.HasValue
                            ? DateText(s.NextReleaseDate.Value) : "—")).ToList();
                RetentionsGrid.ItemsSource = result.Summaries.SelectMany(s => s.Lines).Select(l => new RetentionRow(
                        l.Id, l.Direction, PartyText(l.PartyId, l.PartyName), DirectionText(l.Direction), l.Currency,
                        Money(l.WithheldAmount), Money(l.ReleasedAmount), Money(l.ForfeitedAmount),
                        Money(l.OutstandingAmount), Money(l.ReleasableNowAmount), DateText(l.ReleaseDueDate),
                        l.DaysOverdueForRelease, RetentionStatusText(l.Status))).ToList();
                RetentionSummaryText.Text = result.Summaries.Count == 0 ? "لا بنود احتجاز مدخلة بعد — أضف بندًا من " +
                      "الأعلى أو سلّم مدخلات مرحّلة للصفحة." : string.Join("\n", result.Summaries.Select(s =>
                        $"{DirectionText(s.Direction)} ({s.Currency}): " +
                        $"متبقٍ محتجزًا {Money(s.TotalOutstanding)}، " + $"مستحق إفراجه الآن " +
                        $"{Money(s.TotalReleasableNow)}، متأخر إفراجه " + $"{Money(s.TotalOverdueForRelease)} " +
                        $"({s.OverdueForReleaseCount} بند)."));
                RetentionWarningsText.Text = WarningsText(WithOperationalWarnings(result.Warnings));
            }
            catch (Exception ex)
            {
                RetentionSummaryText.Text = ex.Message;
                RetentionWarningsText.Text = string.Empty;
            }
        }

        // ---------- تسوية بنك / خزينة / عهد ----------

        private void SaveScope_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string before = CaptureScopes();
                ScopeState state = SaveCurrentScope();
                if (!TryPersistScopes(before, out string? error))
                {
                    SetStatus("لم يُحفظ إعداد النطاق دائمًا فتراجع التعديل: " + error);
                    return;
                }
                RefreshEntriesGrid();
                SetStatus($"حُفظ إعداد {state.Scope.LabelArabic} دائمًا في قاعدة البرنامج " +
                    $"({state.External.Count} حركة دليل، " + $"{state.Ledger.Count} حركة دفتر) ويبقى بعد إغلاق الصفحة.");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void RemoveScope_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ReconciliationScope scope = CurrentScopeFromForm();
                string before = CaptureScopes();
                if (_scopes.Remove(ScopeKey(scope)))
                {
                    if (!TryPersistScopes(before, out string? error))
                    {
                        SetStatus("تعذر حذف النطاق من الحفظ الدائم فبقي: " + error);
                        return;
                    }
                    RefreshEntriesGrid();
                    SetStatus($"حُذف {scope.LabelArabic} وحركاته من الحفظ الدائم.");
                }
                else
                {
                    SetStatus($"{scope.LabelArabic} غير محفوظ أصلًا.");
                }
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void AddEntry_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string before = CaptureScopes();
                ScopeState state = SaveCurrentScope();
                bool external = EntrySideCombo.SelectedIndex == 0;
                var entry = new ReconciliationEntry(EntryIdBox.Text.Trim(),
                    SelectedDate(EntryDatePicker, "تاريخ الحركة"), ParseDecimal(EntryAmountBox.Text, "مبلغ الحركة"),
                    NullIfBlank(EntryReferenceBox.Text), NullIfBlank(EntryDescriptionBox.Text));
                List<ReconciliationEntry> side = external ? state.External : state.Ledger;
                if (side.Any(x => string.Equals(x.Id.Trim(), entry.Id, StringComparison.Ordinal)))
                    throw new InvalidOperationException($"معرّف حركة مكرر في هذا الطرف من " +
                        $"{state.Scope.LabelArabic}: {entry.Id}");
                side.Add(entry);
                if (!TryPersistScopes(before, out string? error))
                {
                    SetStatus("لم تُحفظ الحركة دائمًا فتراجعت الإضافة: " + error);
                    return;
                }
                EntryIdBox.Text = string.Empty;
                RefreshEntriesGrid();
                SetStatus($"أُضيفت حركة {(external ? "الدليل" : "الدفتر")} " +
                    $"{entry.Id} إلى {state.Scope.LabelArabic} وحُفظت دائمًا.");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void RemoveEntry_Click(object sender, RoutedEventArgs e)
        {
            if (ReconEntriesGrid.SelectedItem is not EntryRow row)
            {
                SetStatus("اختر حركة من الجدول لحذفها.");
                return;
            }
            string before = CaptureScopes();
            if (_scopes.TryGetValue(row.ScopeKey, out ScopeState? state))
            {
                List<ReconciliationEntry> side = row.IsExternal ? state.External : state.Ledger;
                side.RemoveAll(x => string.Equals(x.Id.Trim(), row.Id, StringComparison.Ordinal));
                // حسم يشير لحركة محذوفة لم يعد صالحًا.
                state.Manual.RemoveAll(p => row.IsExternal ? string.Equals(p.ExternalEntryId.Trim(), row.Id,
                        StringComparison.Ordinal) : string.Equals(p.LedgerEntryId.Trim(), row.Id,
                        StringComparison.Ordinal));
            }
            if (!TryPersistScopes(before, out string? error))
            {
                SetStatus("تعذر حذف الحركة من الحفظ الدائم فبقيت: " + error);
                return;
            }
            RefreshEntriesGrid();
            SetStatus($"حُذفت الحركة {row.Id} من الحفظ الدائم.");
        }

        private void ClearScopeEntries_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string before = CaptureScopes();
                ScopeState state = SaveCurrentScope();
                state.External.Clear();
                state.Ledger.Clear();
                state.Manual.Clear();
                if (!TryPersistScopes(before, out string? error))
                {
                    SetStatus("تعذر مسح الحركات من الحفظ الدائم فبقيت: " + error);
                    return;
                }
                RefreshEntriesGrid();
                SetStatus($"مُسحت حركات وحسم {state.Scope.LabelArabic} من الحفظ الدائم، " + "وبقي إعداد النطاق نفسه محفوظًا.");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void AddManualPair_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string before = CaptureScopes();
                ScopeState state = SaveCurrentScope();
                var pair = new ManualReconciliationPair(ManualExternalIdBox.Text.Trim(),
                    ManualLedgerIdBox.Text.Trim(), ManualResolvedByBox.Text.Trim(), ManualReasonBox.Text.Trim());
                if (pair.ExternalEntryId.Length == 0
                    || pair.LedgerEntryId.Length == 0
                    || pair.ResolvedBy.Length == 0
                    || pair.Reason.Length == 0)
                    throw new InvalidOperationException("الحسم اليدوي يتطلب حركتي الدليل والدفتر " +
                        "وحاسمًا معروفًا وسببًا مكتوبًا.");
                state.Manual.Add(pair);
                if (!TryPersistScopes(before, out string? error))
                {
                    SetStatus("لم يُحفظ الحسم اليدوي دائمًا فتراجع: " + error);
                    return;
                }
                RefreshEntriesGrid();
                SetStatus($"أُضيف حسم يدوي محفوظ دائمًا في {state.Scope.LabelArabic}: " +
                    $"{pair.ExternalEntryId} ↔ {pair.LedgerEntryId}.");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        private void ComputeReconciliation_Click(object sender, RoutedEventArgs e) =>
            ComputeReconciliation(saveCurrentScope: true);

        private void ComputeReconciliation(bool saveCurrentScope)
        {
            try
            {
                if (saveCurrentScope
                    && !string.IsNullOrWhiteSpace(ReconScopeIdBox.Text))
                {
                    string before = CaptureScopes();
                    SaveCurrentScope();
                    if (!TryPersistScopes(before, out string? persistError))
                        throw new InvalidOperationException(
                            "لم يُحفظ إعداد النطاق دائمًا فتراجع: "
                            + persistError);
                }
                if (_scopes.Count == 0)
                    throw new InvalidOperationException("لا نطاق تسوية محفوظ بعد — حدّد بنكًا أو " +
                        "خزينة أو عهدة بمعرّفه واحفظ إعداده أولًا، " + "فالصمت ليس تسوية.");
                DateOnly from = SelectedDate(ReconFromPicker, "بداية فترة التسوية");
                DateOnly to = SelectedDate(ReconToPicker, "نهاية فترة التسوية");
                var options = new ReconciliationOptions(ParseTolerance(BankToleranceBox.Text, "سماح تاريخ البنك"),
                    ParseTolerance(TreasuryToleranceBox.Text, "سماح تاريخ الخزينة"),
                    ParseTolerance(CustodyToleranceBox.Text, "سماح تاريخ العهدة"));
                List<ScopeReconciliationRequest> requests = _scopes.Values.Select(s => new ScopeReconciliationRequest(
                        s.Scope, from, to, s.Ledger.ToList(), s.External.ToList(),
                        s.ExternalEvidencePresent, s.OpeningBalance, s.DeclaredClosingBalance,
                        s.EmptyPeriodConfirmed, s.Manual.ToList())).ToList();
                IReadOnlyList<ScopeReconciliationResult> results = DeterministicReconciliationLogic.ReconcileAll(
                        requests, options);
                ReconciliationCloseDecision decision = ReconciliationCloseGate.Evaluate(from, to,
                        requests.Select(r => r.Scope).ToList(), results);

                ReconScopesGrid.ItemsSource = results.Select(r => new ReconScopeRow(r.Scope.LabelArabic,
                        r.ExternalEvidencePresent ? "حاضر" : "غائب", r.Matches.Count, r.AmbiguousCount,
                        r.UnmatchedExternal.Count, r.UnmatchedLedger.Count,
                        Money(r.ExternalTotal), Money(r.LedgerTotal), Money(r.Difference), Money(r.OpeningBalance),
                        Money(r.DeclaredClosingBalance), Money(r.ExpectedClosingBalance), Money(r.ClosingVariance),
                        r.IsReconciled ? "مُسوَّى" : "غير مُسوَّى")).ToList();
                ReconMatchesGrid.ItemsSource = results.SelectMany(r => r.Matches.Select(m => new ReconMatchRow(
                            r.Scope.LabelArabic, EntryText(m.External), EntryText(m.Ledger),
                            Money(m.External.SignedAmount), m.DateDifferenceDays,
                            (m.IsManual ? "يدوي — " : string.Empty) + m.ReasonArabic, m.IsAmbiguous
                                ? "غامضة — بدائل دليل: " + JoinOrDash(m.AlternativeExternalIds) + "، بدائل دفتر: " +
                                  JoinOrDash(m.AlternativeLedgerIds) : "لا غموض"))).ToList();
                ReconUnmatchedGrid.ItemsSource = results.SelectMany(r => r.UnmatchedExternal.Select(u =>
                            UnmatchedRow(r, "الدليل الخارجي", u)).Concat(r.UnmatchedLedger.Select(u =>
                            UnmatchedRow(r, "الدفتر", u)))).ToList();
                ReconSummaryText.Text = $"الفترة {DateText(from)} إلى {DateText(to)}: " + $"{results.Count} نطاق، " +
                    $"{results.Count(r => r.IsReconciled)} مُسوَّى، " +
                    $"{results.Sum(r => r.Matches.Count)} مطابقة، " +
                    $"{results.Sum(r => r.AmbiguousCount)} غامضة، " +
                    $"{results.Sum(r => r.UnmatchedExternal.Count + r.UnmatchedLedger.Count)} " + "حركة غير مطابقة.";
                ReconBlockersText.Text = decision.Allowed ? "بوابة الإقفال: مسموح بالإقفال من جهة تسوية " +
                      "البنك والخزينة والعهد — كل نطاق مطلوب " + "مُسوَّى بدليل حاضر ورصيد إقفال متحقق منه."
                    : "بوابة الإقفال: ممنوع — موانع التسوية:\n" + string.Join("\n", decision.Blockers.Select(b =>
                          $"• [{b.Code}] {b.MessageArabic}"));
                SetStatus(decision.Allowed ? "حُسبت التسوية وبوابة الإقفال تسمح من جهتها."
                    : "حُسبت التسوية وبوابة الإقفال تمنع — راجع الموانع.");
            }
            catch (Exception ex)
            {
                ReconSummaryText.Text = ex.Message;
                ReconBlockersText.Text = string.Empty;
                SetStatus(ex.Message);
            }
        }

        private static ReconUnmatchedRow UnmatchedRow(ScopeReconciliationResult result, string side,
            UnmatchedReconciliationEntry unmatched) => new(result.Scope.LabelArabic, side,
                unmatched.Entry.Id, DateText(unmatched.Entry.Date), Money(unmatched.Entry.SignedAmount),
                unmatched.Entry.Reference ?? "—", unmatched.ReasonArabic);

        private ScopeState SaveCurrentScope()
        {
            ReconciliationScope scope = CurrentScopeFromForm();
            string key = ScopeKey(scope);
            if (!_scopes.TryGetValue(key, out ScopeState? state))
            {
                state = new ScopeState(scope);
                _scopes[key] = state;
            }
            state.OpeningBalance = ParseOptionalDecimal(ReconOpeningBox.Text, "رصيد الافتتاح");
            state.DeclaredClosingBalance = ParseOptionalDecimal(ReconDeclaredBox.Text, "رصيد الإقفال المعلن");
            state.ExternalEvidencePresent = ReconEvidenceCheck.IsChecked == true;
            state.EmptyPeriodConfirmed = ReconEmptyCheck.IsChecked == true;
            return state;
        }

        private ReconciliationScope CurrentScopeFromForm()
        {
            ReconciliationScopeKind kind = ReconScopeKindCombo.SelectedIndex switch
                {
                    1 => ReconciliationScopeKind.Treasury, 2 => ReconciliationScopeKind.Custody,
                    _ => ReconciliationScopeKind.Bank
                };
            string scopeId = ReconScopeIdBox.Text.Trim();
            if (scopeId.Length == 0)
                throw new InvalidOperationException("معرّف نطاق التسوية فارغ — حدّد الحساب " +
                    "البنكي أو الخزينة أو صاحب العهدة.");
            return new ReconciliationScope(kind, scopeId);
        }

        private void ShowScopeInForm(ReconciliationScope scope)
        {
            ReconScopeKindCombo.SelectedIndex = scope.Kind switch
            {
                ReconciliationScopeKind.Treasury => 1, ReconciliationScopeKind.Custody => 2, _ => 0
            };
            ReconScopeIdBox.Text = scope.ScopeId;
            if (_scopes.TryGetValue(ScopeKey(scope), out ScopeState? state))
            {
                ReconOpeningBox.Text = state.OpeningBalance?.ToString(
                    "0.00", CultureInfo.InvariantCulture) ?? string.Empty;
                ReconDeclaredBox.Text = state.DeclaredClosingBalance?.ToString("0.00", CultureInfo.InvariantCulture)
                    ?? string.Empty;
                ReconEvidenceCheck.IsChecked = state.ExternalEvidencePresent;
                ReconEmptyCheck.IsChecked = state.EmptyPeriodConfirmed;
            }
        }

        private void RefreshEntriesGrid()
        {
            ReconEntriesGrid.ItemsSource = _scopes.Values.OrderBy(s => (int)s.Scope.Kind)
                .ThenBy(s => s.Scope.ScopeId, StringComparer.Ordinal).SelectMany(s =>
                    s.External.Select(entry => EntryRowOf(s, true, "الدليل الخارجي", entry))
                        .Concat(s.Ledger.Select(entry => EntryRowOf(s, false, "الدفتر", entry)))).ToList();
            List<string> manualLines = _scopes.Values.OrderBy(s => (int)s.Scope.Kind)
                .ThenBy(s => s.Scope.ScopeId, StringComparer.Ordinal).SelectMany(s => s.Manual.Select(p =>
                    $"{s.Scope.LabelArabic}: {p.ExternalEntryId} ↔ " +
                    $"{p.LedgerEntryId} — حسم {p.ResolvedBy}: {p.Reason}")).ToList();
            ReconManualText.Text = manualLines.Count == 0 ? "لا حسم يدوي مسجل في الصفحة." : "الحسم اليدوي المسجل:\n" +
                  string.Join("\n", manualLines);
        }

        private static EntryRow EntryRowOf(ScopeState state, bool isExternal, string sideText,
            ReconciliationEntry entry) => new(ScopeKey(state.Scope), isExternal,
                state.Scope.LabelArabic, sideText, entry.Id, DateText(entry.Date), Money(entry.SignedAmount),
                entry.Reference ?? "—", entry.Description ?? "—");

        private static string ScopeKey(ReconciliationScope scope) => $"{(int)scope.Kind}|{scope.ScopeId.Trim()}";


        // ---------- حفظ التسوية الدائم (مهمتا 27 و30) ----------

        /// <summary>شكل نطاق تسوية واحد في الحفظ الدائم.</summary>
        public sealed record ScopeSnapshot(
            int Kind,
            string ScopeId,
            decimal? OpeningBalance,
            decimal? DeclaredClosingBalance,
            bool ExternalEvidencePresent,
            bool EmptyPeriodConfirmed,
            IReadOnlyList<ReconciliationEntry> Ledger,
            IReadOnlyList<ReconciliationEntry> External,
            IReadOnlyList<ManualReconciliationPair> Manual);

        private const string ScopesSectionName =
            "finance-reconciliation";

        private string CaptureScopes() =>
            Plan4MetaJsonStore.Serialize(_scopes.Values
                .OrderBy(s => (int)s.Scope.Kind)
                .ThenBy(s => s.Scope.ScopeId,
                    StringComparer.Ordinal)
                .Select(s => new ScopeSnapshot(
                    (int)s.Scope.Kind, s.Scope.ScopeId,
                    s.OpeningBalance, s.DeclaredClosingBalance,
                    s.ExternalEvidencePresent,
                    s.EmptyPeriodConfirmed,
                    s.Ledger.ToList(), s.External.ToList(),
                    s.Manual.ToList()))
                .ToList());

        private void RestoreScopes(string captured)
        {
            _scopes.Clear();
            if (!Plan4MetaJsonStore.TryDeserialize(captured,
                    out List<ScopeSnapshot>? snapshots,
                    out _)
                || snapshots is null)
                return;
            foreach (var snapshot in snapshots)
            {
                if (!Enum.IsDefined(
                        typeof(ReconciliationScopeKind),
                        snapshot.Kind)
                    || string.IsNullOrWhiteSpace(
                        snapshot.ScopeId))
                    continue;
                var scope = new ReconciliationScope(
                    (ReconciliationScopeKind)snapshot.Kind,
                    snapshot.ScopeId);
                var state = new ScopeState(scope)
                {
                    OpeningBalance = snapshot.OpeningBalance,
                    DeclaredClosingBalance =
                        snapshot.DeclaredClosingBalance,
                    ExternalEvidencePresent =
                        snapshot.ExternalEvidencePresent,
                    EmptyPeriodConfirmed =
                        snapshot.EmptyPeriodConfirmed
                };
                state.Ledger.AddRange(snapshot.Ledger
                    ?? Array.Empty<ReconciliationEntry>());
                state.External.AddRange(snapshot.External
                    ?? Array.Empty<ReconciliationEntry>());
                state.Manual.AddRange(snapshot.Manual
                    ?? Array.Empty<ManualReconciliationPair>());
                _scopes[ScopeKey(scope)] = state;
            }
        }

        /// <summary>
        /// حفظ النطاقات دائمًا بعد تعديل؛ الفشل يتراجع
        /// بالحالة إلى ما قبل التعديل (capturedBefore)
        /// فلا يبقى تعديل ذاكري متنكرًا في صورة محفوظ.
        /// </summary>
        private bool TryPersistScopes(
            string capturedBefore, out string? error)
        {
            error = null;
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                Plan4MetaJsonStore.Save(db, ScopesSectionName,
                    _scopes.Count == 0
                        ? null : CaptureScopes());
                return true;
            }
            catch (Exception ex)
            {
                RestoreScopes(capturedBefore);
                RefreshEntriesGrid();
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// تحميل نطاقات التسوية المحفوظة عند فتح الصفحة؛
        /// لا حفظ بعد = لا نطاقات، وفشل القراءة يظهر
        /// سببه ولا يُستبدل ببيانات بديلة.
        /// </summary>
        private void LoadPersistedScopes()
        {
            try
            {
                string? payload;
                using (var db = AppDbContextFactory.Default
                           .CreateDbContext())
                    payload = Plan4MetaJsonStore.Load(
                        db, ScopesSectionName);
                if (payload is null) return;
                RestoreScopes(payload);
                RefreshEntriesGrid();
                var first = _scopes.Values
                    .OrderBy(s => (int)s.Scope.Kind)
                    .ThenBy(s => s.Scope.ScopeId,
                        StringComparer.Ordinal)
                    .FirstOrDefault();
                if (first is not null)
                    ShowScopeInForm(first.Scope);
                SetStatus(StatusText.Text
                    + $" نطاقات التسوية المحفوظة دائمًا: "
                    + $"{_scopes.Count} نطاق عاد كما كان "
                    + "قبل إغلاق الصفحة.");
            }
            catch (Exception ex)
            {
                SetStatus(StatusText.Text
                    + " تعذر تحميل نطاقات التسوية المحفوظة: "
                    + ex.Message);
            }
        }

        // ---------- الربط الحقيقي: قراءة تشغيلية + حفظ يدوي دائم ----------

        private static string ManualKey(Plan4FinanceDirection direction, string id) =>
            $"{(int)direction}|{id.Trim()}";

        /// <summary>
        /// تحميل الصفحة من القاعدة عند فتحها: لقطة تشغيلية
        /// قراءة فقط من اتفاقات المقاول وبنود BOQ
        /// والمستخلصات وفواتيرها وتخصيصات سدادها وأحداث
        /// الاحتجاز وفواتير الشراء ودفعات الموردين (بلا
        /// تتبع، سياق قصير العمر)، ثم المدخلات اليدوية
        /// المحفوظة في كيانات Plan4 المالية تُضاف فوقها.
        /// صف يدوي يصطدم بمعرّف تشغيلي قائم لا يُدمج صامتًا:
        /// يُتخطى بتنبيه ظاهر ويبقى محفوظًا في القاعدة.
        /// فشل أي جزء يظهر سببه ولا يُستبدل ببيانات تجريبية.
        /// </summary>
        private void LoadFromDatabase()
        {
            try
            {
                FinanceOperationalSnapshot snapshot;
                List<Plan4FinanceCommitmentEntity> manualCommitments;
                List<Plan4FinanceOpenItemEntity> manualOpenItems;
                List<Plan4FinanceRetentionEntity> manualRetentions;
                using (var db = AppDbContextFactory.Default.CreateDbContext())
                {
                    snapshot = new FinanceOperationalSnapshot
                    {
                        Agreements = db.ContractorAgreements.AsNoTracking().ToList(),
                        BoqLines = db.BoqLines.AsNoTracking().ToList(),
                        Certificates = db.ProgressCertificates.AsNoTracking().ToList(),
                        CertificateInvoices = db.ContractorCertificateInvoices.AsNoTracking().ToList(),
                        PaymentAllocations = db.CertificatePaymentAllocations.AsNoTracking().ToList(),
                        RetentionEvents = db.RetentionEvents.AsNoTracking().ToList(),
                        PurchaseInvoices = db.PurchaseInvoices.AsNoTracking().ToList(),
                        SupplierPayments = db.SupplierPayments.AsNoTracking().ToList(),
                        Suppliers = db.SuppliersOrContractors.AsNoTracking().ToList()
                    };
                    manualCommitments = db.Plan4FinanceCommitments.AsNoTracking()
                        .Where(e => e.CompanyId == Plan4CompanyId).ToList();
                    manualOpenItems = db.Plan4FinanceOpenItems.AsNoTracking()
                        .Where(e => e.CompanyId == Plan4CompanyId).ToList();
                    manualRetentions = db.Plan4FinanceRetentions.AsNoTracking()
                        .Where(e => e.CompanyId == Plan4CompanyId).ToList();
                }

                LoadOperationalSnapshot(snapshot);

                var collisions = new List<string>();
                foreach (var entity in manualCommitments)
                {
                    var input = new Plan4CommitmentInput
                    {
                        Id = entity.CommitmentId,
                        PartyId = entity.PartyRef ?? string.Empty,
                        PartyName = entity.PartyName,
                        Direction = (Plan4FinanceDirection)entity.Direction,
                        Currency = entity.Currency,
                        CommittedAmount = entity.CommittedAmount,
                        InvoicedAmount = entity.InvoicedAmount,
                        PaidAmount = entity.PaidAmount
                    };
                    if (_commitments.Any(c => c.Direction == input.Direction
                            && string.Equals(c.Id.Trim(), input.Id, StringComparison.Ordinal)))
                    {
                        collisions.Add($"التزام يدوي {input.Id}");
                        continue;
                    }
                    _commitments.Add(input);
                    _manualCommitmentKeys.Add(ManualKey(input.Direction, input.Id));
                }
                foreach (var entity in manualOpenItems)
                {
                    var input = new Plan4OpenItemInput
                    {
                        Id = entity.OpenItemId,
                        PartyId = entity.PartyRef ?? string.Empty,
                        PartyName = entity.PartyName,
                        Direction = (Plan4FinanceDirection)entity.Direction,
                        Currency = entity.Currency,
                        InvoiceDate = entity.InvoiceDate,
                        DueDate = entity.DueDate,
                        OriginalAmount = entity.OriginalAmount,
                        PaidAmount = entity.PaidAmount
                    };
                    if (_openItems.Any(i => i.Direction == input.Direction
                            && string.Equals(i.Id.Trim(), input.Id, StringComparison.Ordinal)))
                    {
                        collisions.Add($"بند يدوي {input.Id}");
                        continue;
                    }
                    _openItems.Add(input);
                    _manualOpenItemKeys.Add(ManualKey(input.Direction, input.Id));
                }
                foreach (var entity in manualRetentions)
                {
                    var input = new Plan4RetentionInput
                    {
                        Id = entity.RetentionId,
                        PartyId = entity.PartyRef ?? string.Empty,
                        PartyName = entity.PartyName,
                        Direction = (Plan4FinanceDirection)entity.Direction,
                        Currency = entity.Currency,
                        WithheldAmount = entity.WithheldAmount,
                        ReleasedAmount = entity.ReleasedAmount,
                        ForfeitedAmount = entity.ForfeitedAmount,
                        ReleaseDueDate = entity.ReleaseDueDate
                    };
                    if (_retentions.Any(r => r.Direction == input.Direction
                            && string.Equals(r.Id.Trim(), input.Id, StringComparison.Ordinal)))
                    {
                        collisions.Add($"احتجاز يدوي {input.Id}");
                        continue;
                    }
                    _retentions.Add(input);
                    _manualRetentionKeys.Add(ManualKey(input.Direction, input.Id));
                }

                RefreshCommitments();
                RefreshAging();
                RefreshRetentions();
                SetStatus(StatusText.Text +
                    $" المدخلات اليدوية المحفوظة دائمًا في Plan4: {_manualCommitmentKeys.Count} التزام، " +
                    $"{_manualOpenItemKeys.Count} بند مفتوح، {_manualRetentionKeys.Count} احتجاز." +
                    (collisions.Count == 0
                        ? string.Empty
                        : $" تنبيه: تُخطي {collisions.Count} صف يدوي محفوظ لاصطدام معرّفه بصف تشغيلي قائم " +
                          $"({string.Join("، ", collisions)}) — يبقى محفوظًا ولا يُدمج صامتًا؛ غيّر معرّفه بعد حذف التشغيلي من مصدره أو احذفه من قاعدة Plan4."));
            }
            catch (Exception ex)
            {
                // حالة فارغة صادقة بسبب ظاهر: لا تجريبي افتراضي.
                SetStatus(
                    "تعذر تحميل الرقابة المالية من قاعدة البيانات: " + ex.Message +
                    " — الصفحة فارغة الآن بلا أرقام مخترعة، وإعادة فتحها تعيد المحاولة؛ " +
                    "إن كانت جداول Plan4 لم تُرحَّل بعد فالحفظ اليدوي متعذر حتى الترحيل.");
            }
        }

        private static string? NullIfBlankText(string? text) =>
            string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private void PersistManualCommitment(Plan4CommitmentInput input)
        {
            using var db = AppDbContextFactory.Default.CreateDbContext();
            bool exists = db.Plan4FinanceCommitments.Any(e =>
                e.CompanyId == Plan4CompanyId
                && e.Direction == (int)input.Direction
                && e.CommitmentId == input.Id);
            if (exists)
                throw new InvalidOperationException(
                    $"الالتزام اليدوي {input.Id} محفوظ أصلًا في Plan4 بنفس الاتجاه؛ احذفه أولًا أو غيّر معرّفه.");
            var now = DateTime.UtcNow;
            db.Plan4FinanceCommitments.Add(new Plan4FinanceCommitmentEntity
            {
                CompanyId = Plan4CompanyId,
                CommitmentId = input.Id,
                Direction = (int)input.Direction,
                PartyRef = NullIfBlankText(input.PartyId),
                PartyName = input.PartyName.Trim(),
                Currency = input.Currency.Trim().ToUpperInvariant(),
                CommittedAmount = input.CommittedAmount,
                InvoicedAmount = input.InvoicedAmount,
                PaidAmount = input.PaidAmount,
                SourceRef = "manual:finance-control",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
            db.SaveChanges();
        }

        private void PersistManualOpenItem(Plan4OpenItemInput input)
        {
            using var db = AppDbContextFactory.Default.CreateDbContext();
            bool exists = db.Plan4FinanceOpenItems.Any(e =>
                e.CompanyId == Plan4CompanyId
                && e.Direction == (int)input.Direction
                && e.OpenItemId == input.Id);
            if (exists)
                throw new InvalidOperationException(
                    $"البند اليدوي {input.Id} محفوظ أصلًا في Plan4 بنفس الاتجاه؛ احذفه أولًا أو غيّر معرّفه.");
            var now = DateTime.UtcNow;
            db.Plan4FinanceOpenItems.Add(new Plan4FinanceOpenItemEntity
            {
                CompanyId = Plan4CompanyId,
                OpenItemId = input.Id,
                Direction = (int)input.Direction,
                PartyRef = NullIfBlankText(input.PartyId),
                PartyName = input.PartyName.Trim(),
                Currency = input.Currency.Trim().ToUpperInvariant(),
                InvoiceDate = input.InvoiceDate,
                DueDate = input.DueDate,
                OriginalAmount = input.OriginalAmount,
                PaidAmount = input.PaidAmount,
                SourceDocumentRef = "manual:finance-control",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
            db.SaveChanges();
        }

        private void PersistManualRetention(Plan4RetentionInput input)
        {
            using var db = AppDbContextFactory.Default.CreateDbContext();
            bool exists = db.Plan4FinanceRetentions.Any(e =>
                e.CompanyId == Plan4CompanyId
                && e.Direction == (int)input.Direction
                && e.RetentionId == input.Id);
            if (exists)
                throw new InvalidOperationException(
                    $"الاحتجاز اليدوي {input.Id} محفوظ أصلًا في Plan4 بنفس الاتجاه؛ احذفه أولًا أو غيّر معرّفه.");
            var now = DateTime.UtcNow;
            db.Plan4FinanceRetentions.Add(new Plan4FinanceRetentionEntity
            {
                CompanyId = Plan4CompanyId,
                RetentionId = input.Id,
                Direction = (int)input.Direction,
                PartyRef = NullIfBlankText(input.PartyId),
                PartyName = input.PartyName.Trim(),
                Currency = input.Currency.Trim().ToUpperInvariant(),
                WithheldAmount = input.WithheldAmount,
                ReleasedAmount = input.ReleasedAmount,
                ForfeitedAmount = input.ForfeitedAmount,
                ReleaseDueDate = input.ReleaseDueDate,
                ContractRef = "manual:finance-control",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
            db.SaveChanges();
        }

        private void DeleteManualCommitment(Plan4FinanceDirection direction, string id)
        {
            using var db = AppDbContextFactory.Default.CreateDbContext();
            var rows = db.Plan4FinanceCommitments.Where(e =>
                e.CompanyId == Plan4CompanyId
                && e.Direction == (int)direction
                && e.CommitmentId == id.Trim()).ToList();
            db.Plan4FinanceCommitments.RemoveRange(rows);
            db.SaveChanges();
        }

        private void DeleteManualOpenItem(Plan4FinanceDirection direction, string id)
        {
            using var db = AppDbContextFactory.Default.CreateDbContext();
            var rows = db.Plan4FinanceOpenItems.Where(e =>
                e.CompanyId == Plan4CompanyId
                && e.Direction == (int)direction
                && e.OpenItemId == id.Trim()).ToList();
            db.Plan4FinanceOpenItems.RemoveRange(rows);
            db.SaveChanges();
        }

        private void DeleteManualRetention(Plan4FinanceDirection direction, string id)
        {
            using var db = AppDbContextFactory.Default.CreateDbContext();
            var rows = db.Plan4FinanceRetentions.Where(e =>
                e.CompanyId == Plan4CompanyId
                && e.Direction == (int)direction
                && e.RetentionId == id.Trim()).ToList();
            db.Plan4FinanceRetentions.RemoveRange(rows);
            db.SaveChanges();
        }

        private int DeleteAllManualCommitments()
        {
            if (_manualCommitmentKeys.Count == 0) return 0;
            using var db = AppDbContextFactory.Default.CreateDbContext();
            var rows = db.Plan4FinanceCommitments
                .Where(e => e.CompanyId == Plan4CompanyId).ToList()
                .Where(e => _manualCommitmentKeys.Contains(
                    ManualKey((Plan4FinanceDirection)e.Direction, e.CommitmentId)))
                .ToList();
            db.Plan4FinanceCommitments.RemoveRange(rows);
            db.SaveChanges();
            return rows.Count;
        }

        private int DeleteAllManualOpenItems()
        {
            if (_manualOpenItemKeys.Count == 0) return 0;
            using var db = AppDbContextFactory.Default.CreateDbContext();
            var rows = db.Plan4FinanceOpenItems
                .Where(e => e.CompanyId == Plan4CompanyId).ToList()
                .Where(e => _manualOpenItemKeys.Contains(
                    ManualKey((Plan4FinanceDirection)e.Direction, e.OpenItemId)))
                .ToList();
            db.Plan4FinanceOpenItems.RemoveRange(rows);
            db.SaveChanges();
            return rows.Count;
        }

        private int DeleteAllManualRetentions()
        {
            if (_manualRetentionKeys.Count == 0) return 0;
            using var db = AppDbContextFactory.Default.CreateDbContext();
            var rows = db.Plan4FinanceRetentions
                .Where(e => e.CompanyId == Plan4CompanyId).ToList()
                .Where(e => _manualRetentionKeys.Contains(
                    ManualKey((Plan4FinanceDirection)e.Direction, e.RetentionId)))
                .ToList();
            db.Plan4FinanceRetentions.RemoveRange(rows);
            db.SaveChanges();
            return rows.Count;
        }

        // ---------- مشترك ----------

        private void RefreshAll_Click(object sender, RoutedEventArgs e)
        {
            RefreshAll();
            SetStatus("أُعيد حساب الالتزامات والأعمار والاحتجاز والتسوية.");
        }

        private void RefreshAll()
        {
            RefreshCommitments();
            RefreshAging();
            RefreshRetentions();
            RefreshEntriesGrid();
            if (_scopes.Count > 0)
                ComputeReconciliation(saveCurrentScope: false);
            else
            {
                ReconSummaryText.Text = "لا نطاق تسوية محفوظ بعد — حدّد بنكًا أو خزينة " +
                    "أو عهدة بمعرّفه، وسجّل دليله وحركاته، ثم احسب.";
                ReconBlockersText.Text = string.Empty;
            }
        }

        private void SetStatus(string message) => StatusText.Text = message;

        private static Plan4FinanceDirection SelectedDirection(ComboBox combo) => combo.SelectedIndex == 0
                ? Plan4FinanceDirection.Receivable : Plan4FinanceDirection.Payable;

        private static string DirectionText(Plan4FinanceDirection direction) =>
            direction == Plan4FinanceDirection.Receivable ? DirectionLabels[0] : DirectionLabels[1];

        private static string PartyText(string partyId, string partyName)
        {
            string id = (partyId ?? string.Empty).Trim();
            string name = (partyName ?? string.Empty).Trim();
            if (id.Length > 0 && name.Length > 0)
                return $"{name} ({id})";
            return name.Length > 0 ? name : id.Length > 0 ? id : "—";
        }

        private static string CommitmentStatusText(Plan4CommitmentStatus status) => status switch
            {
                Plan4CommitmentStatus.Empty => "فارغ — كل المبالغ صفر",
                Plan4CommitmentStatus.Open => "مفتوح — لم يُفوتر بعد", Plan4CommitmentStatus.PartiallyInvoiced =>
                    "مفوتر جزئيًا", Plan4CommitmentStatus.FullyInvoicedUnpaid => "مفوتر بالكامل وغير مسدد",
                Plan4CommitmentStatus.PartiallyPaid => "مسدد جزئيًا", Plan4CommitmentStatus.AdvancePaid =>
                    "دفعة مقدمة قبل الفاتورة", Plan4CommitmentStatus.OverInvoiced => "فوترة زائدة عن الالتزام",
                Plan4CommitmentStatus.Settled => "مُسوَّى بالكامل", _ => "حالة غير معروفة"
            };

        private static string CommitmentFlagsText(Plan4CommitmentFlags flags)
        {
            var parts = new List<string>();
            if (flags.HasFlag(Plan4CommitmentFlags.FullyInvoiced))
                parts.Add("مفوتر بالكامل");
            if (flags.HasFlag(Plan4CommitmentFlags.OverInvoiced))
                parts.Add("فوترة زائدة");
            if (flags.HasFlag(Plan4CommitmentFlags.PaidAheadOfInvoice))
                parts.Add("مدفوع قبل الفاتورة");
            if (flags.HasFlag(Plan4CommitmentFlags.Settled))
                parts.Add("مُسوَّى");
            return parts.Count == 0 ? "—" : string.Join("، ", parts);
        }

        private static string RetentionStatusText(Plan4RetentionStatus status) => status switch
            {
                Plan4RetentionStatus.Empty => "فارغ — كل المبالغ صفر",
                Plan4RetentionStatus.Held => "محتجز — لم يحلّ إفراجه", Plan4RetentionStatus.PartiallyReleased =>
                    "مفرج عنه جزئيًا", Plan4RetentionStatus.OverdueForRelease => "فات تاريخ إفراجه وما زال محتجزًا",
                Plan4RetentionStatus.Closed => "مغلق — لا متبقٍ", Plan4RetentionStatus.OverReleased =>
                    "مفرج عنه فوق المحتجز", _ => "حالة غير معروفة"
            };

        private IReadOnlyList<string> WithOperationalWarnings(IReadOnlyList<string> ledgerWarnings) =>
            _operationalWarnings.Count == 0 ? ledgerWarnings
                : ledgerWarnings.Concat(_operationalWarnings.Select(w => "تحويل البيانات التشغيلية: " + w)).ToList();

        private static string WarningsText(IReadOnlyList<string> warnings) => warnings.Count == 0
                ? "لا تنبيهات على جودة المدخلات." : "تنبيهات:\n" + string.Join("\n", warnings.Select(w => "• " + w));

        private static string EntryText(ReconciliationEntry entry) => $"{entry.Id} — {DateText(entry.Date)}" +
            (string.IsNullOrWhiteSpace(entry.Reference) ? string.Empty : $" — مرجع {entry.Reference}");

        private static string JoinOrDash(IReadOnlyList<string> ids) => ids.Count == 0 ? "—" : string.Join("، ", ids);

        private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private static DateOnly SelectedDate(DatePicker picker, string label) => picker.SelectedDate.HasValue
                ? DateOnly.FromDateTime(picker.SelectedDate.Value) : throw new InvalidOperationException(
                    $"{label} مطلوب — اختر تاريخًا.");

        private static string DateText(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string Money(decimal value) => value.ToString("#,##0.00", CultureInfo.InvariantCulture);

        private static string Money(decimal? value) => value.HasValue ? Money(value.Value) : "—";

        private static string Percent(decimal? value) => value.HasValue ? value.Value.ToString(
                    "0.00", CultureInfo.InvariantCulture) + "٪" : "—";

        private static decimal? ParseOptionalDecimal(string? text, string label) => string.IsNullOrWhiteSpace(text)
                ? null : ParseDecimal(text, label);

        private static int ParseTolerance(string? text, string label)
        {
            string normalized = NormalizeNumberText(text);
            if (int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                return value;
            throw new InvalidOperationException($"{label} يجب أن يكون عدد أيام صحيحًا بين 0 و31.");
        }

        /// <summary>
        /// قراءة مبلغ كما يكتبه المستخدم: أرقام عربية أو
        /// لاتينية، فاصلة عشرية عربية أو نقطة، وعلامة سالب
        /// لحركات التسوية. لا تقريب صامت — القيمة كما كُتبت.
        /// </summary>
        private static decimal ParseDecimal(string? text, string label)
        {
            string normalized = NormalizeNumberText(text);
            if (normalized.Length > 0
                && (decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value)
                    || decimal.TryParse(normalized, NumberStyles.Number,
                        CultureInfo.GetCultureInfo("ar-EG"), out value)))
                return value;
            throw new InvalidOperationException($"{label} يجب أن يكون رقمًا صحيحًا.");
        }

        private static string NormalizeNumberText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            var builder = new StringBuilder(text.Length);
            foreach (char raw in text.Trim())
            {
                char c = raw switch
                {
                    >= '٠' and <= '٩' => (char)('0' + (raw - '٠')), >= '۰' and <= '۹' => (char)('0' + (raw - '۰')),
                    '٫' => '.', '−' => '-', _ => raw
                };
                if (c == '٬' || c == ' ' || c == '\u00A0')
                    continue;
                builder.Append(c);
            }
            return builder.ToString();
        }

        private sealed class ScopeState
        {
            public ScopeState(ReconciliationScope scope) => Scope = scope;

            public ReconciliationScope Scope { get; }
            public decimal? OpeningBalance { get; set; }
            public decimal? DeclaredClosingBalance { get; set; }
            public bool ExternalEvidencePresent { get; set; }
            public bool EmptyPeriodConfirmed { get; set; }
            public List<ReconciliationEntry> Ledger { get; } = new();
            public List<ReconciliationEntry> External { get; } = new();
            public List<ManualReconciliationPair> Manual { get; } = new();
        }

        private sealed record CommitmentSummaryRow(string DirectionText, string Currency, int Count,
            string TotalCommitted, string TotalInvoiced, string TotalPaid, string TotalUninvoicedRemaining,
            string TotalInvoicedOutstanding, string TotalAdvance,
            string TotalOverInvoiced, string TotalRemainingObligation);

        private sealed record CommitmentRow(string Id, Plan4FinanceDirection Direction,
            string PartyText, string DirectionText, string Currency, string CommittedAmount, string InvoicedAmount,
            string PaidAmount, string UninvoicedRemaining, string InvoicedOutstanding, string AdvanceAmount,
            string OverInvoicedAmount, string RemainingObligation, string InvoicedPercent, string PaidPercent,
            string StatusText, string FlagsText);

        private sealed record AgingSummaryRow(string DirectionText, string Currency,
            string TotalOutstanding, string NotYetDueAmount, string OverdueAmount, int OpenCount, int SettledCount,
            string CreditBalanceAmount, string WeightedAverageDaysPastDue, int OldestDaysPastDue);

        private sealed record AgingBucketRow(string DirectionText, string Currency, string Label,
            string Amount, int Count, string PercentOfOutstanding);

        private sealed record AgingPartyRow(string DirectionText, string Currency, string PartyText,
            string TotalOutstanding, string OverdueAmount, int OpenCount, string BucketDistribution);

        private sealed record OpenItemRow(string Id, Plan4FinanceDirection Direction,
            string PartyText, string DirectionText, string Currency,
            string InvoiceDate, string DueDate, string OriginalAmount, string PaidAmount, string OutstandingAmount);

        private sealed record RetentionSummaryRow(string DirectionText, string Currency, int Count,
            string TotalWithheld, string TotalReleased, string TotalForfeited, string TotalOutstanding,
            string TotalReleasableNow, string TotalNotYetReleasable,
            string TotalOverdueForRelease, string NextReleaseDate);

        private sealed record RetentionRow(string Id, Plan4FinanceDirection Direction,
            string PartyText, string DirectionText, string Currency, string WithheldAmount, string ReleasedAmount,
            string ForfeitedAmount, string OutstandingAmount, string ReleasableNowAmount, string ReleaseDueDate,
            int DaysOverdueForRelease, string StatusText);

        private sealed record EntryRow(string ScopeKey, bool IsExternal, string ScopeText,
            string SideText, string Id, string DateText, string SignedAmount, string Reference, string Description);

        private sealed record ReconScopeRow(string ScopeText, string EvidenceText, int MatchesCount,
            int AmbiguousCount, int UnmatchedExternalCount, int UnmatchedLedgerCount, string ExternalTotal,
            string LedgerTotal, string Difference, string OpeningBalance, string DeclaredClosingBalance,
            string ExpectedClosingBalance, string ClosingVariance, string StatusText);

        private sealed record ReconMatchRow(string ScopeText, string ExternalText, string LedgerText,
            string SignedAmount, int DateDifferenceDays, string ReasonText, string AmbiguityText);

        private sealed record ReconUnmatchedRow(string ScopeText, string SideText, string Id,
            string DateText, string SignedAmount, string Reference, string ReasonText);
    }
}
