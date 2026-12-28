using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Tax;

namespace SimpleAccountingAppNew.Views.Plan4
{
    /// <summary>
    /// خطة 4 — مهمة 70: مطابقة تقرير الفترة الضريبي مع GL
    /// من صفحة الامتثال. القيود تُقرأ من كيانات GL المحفوظة
    /// عبر GlRepository، والربط هو ربط الدليل المعلن
    /// (2109/1112/2110). موجة 2 (69-75): حساب مصروف
    /// المدخلات غير القابلة للخصم يختاره المحاسب صراحة
    /// من حسابات المصروف الورقة النشطة في الشجرة
    /// المحفوظة/المقترحة ويُحفظ اختياره دائمًا، وقيود
    /// التسوية/السداد تُستبعد بمعرّفات صريحة وتظهر
    /// حركتها منفصلة؛ الموانع والفروق تظهر كما هي ولا
    /// تُخفى خلف «مطابق». كل مطابقة تُحفظ لقطتها دائمًا
    /// (TaxGlReconciliationSnapshot ببصمتها) وتُستعاد
    /// عند فتح الصفحة بقيود تسويتها، فلا تختفي النتيجة
    /// بإغلاق الصفحة ولا تُعاد كتابتها من الذاكرة.
    /// </summary>
    public partial class ComplianceContent
    {
        private const string TaxGlMappingSectionName =
            "tax-gl-nonrecoverable-account";

        private sealed record NonRecoverableAccountOption(
            string? Code, string Label)
        {
            public override string ToString() => Label;
        }

        private async void NonRecoverableAccountCombo_Loaded(
            object sender, RoutedEventArgs e)
        {
            if (NonRecoverableAccountCombo.Items.Count == 0)
                await RefreshNonRecoverableAccountsAsync();
        }

        private async void RefreshNonRecoverableAccounts_Click(
            object sender, RoutedEventArgs e) =>
            await RefreshNonRecoverableAccountsAsync();

        private async Task RefreshNonRecoverableAccountsAsync()
        {
            try
            {
                var repository = new GlRepository(
                    () => CreateContext());
                var chart = await repository.LoadChartAsync(
                    Plan4CompanyId)
                    ?? GlChartOfAccounts.DefaultProposedChart();
                string? selected =
                    (NonRecoverableAccountCombo.SelectedItem
                        as NonRecoverableAccountOption)?.Code
                    ?? LoadSavedNonRecoverableAccount();
                var options = new System.Collections.Generic
                    .List<NonRecoverableAccountOption>
                {
                    new(null,
                        "بلا اختيار — الدلو بلا ربط معلن")
                };
                options.AddRange(chart.Accounts
                    .Where(a => a.Type == GlAccountType.Expense
                        && a.IsPostable && a.IsActive)
                    .OrderBy(a => a.Code, StringComparer.Ordinal)
                    .Select(a => new NonRecoverableAccountOption(
                        a.Code, a.Code + " — " + a.NameAr)));
                NonRecoverableAccountCombo.ItemsSource = options;
                NonRecoverableAccountCombo.SelectedItem =
                    options.FirstOrDefault(o =>
                        string.Equals(o.Code, selected,
                            StringComparison.Ordinal))
                    ?? options[0];
                if (selected != null
                    && (NonRecoverableAccountCombo.SelectedItem
                        as NonRecoverableAccountOption)?.Code
                        == null)
                    ReportSummaryText.Text =
                        "حساب مصروف الضريبة غير القابلة للخصم "
                        + "المحفوظ «" + selected
                        + "» لم يعد حساب مصروف ورقة نشطًا في "
                        + "الشجرة؛ اختر حسابًا صراحة قبل "
                        + "المطابقة.";
            }
            catch (Exception ex)
            {
                ReportSummaryText.Text =
                    "تعذر تحميل حسابات مصروف الضريبة غير "
                    + "القابلة للخصم: " + ex.Message;
            }
        }

        private string? LoadSavedNonRecoverableAccount()
        {
            using var db = CreateContext();
            var payload = Plan4MetaJsonStore.Load(
                db, TaxGlMappingSectionName);
            return string.IsNullOrWhiteSpace(payload)
                ? null
                : payload.Trim();
        }

        private void SaveNonRecoverableAccount(string? code)
        {
            using var db = CreateContext();
            Plan4MetaJsonStore.Save(
                db, TaxGlMappingSectionName, code);
        }

        /// <summary>
        /// استعادة آخر لقطة مطابقة محفوظة عند فتح الصفحة:
        /// قيود التسوية تعود لصندوقها وفترة اللقطة ونتيجتها
        /// تظهر؛ الفاسدة/المعدَّلة تُرفض بأسبابها صراحة.
        /// </summary>
        private void LoadSavedTaxGlSnapshot()
        {
            try
            {
                using var db = CreateContext();
                var payload = Plan4MetaJsonStore.Load(
                    db,
                    TaxGlReconciliationSnapshotStore.SectionName);
                if (string.IsNullOrWhiteSpace(payload))
                    return;
                if (!TaxGlReconciliationSnapshotStore
                        .TryDeserialize(payload, out var snapshot,
                            out var errors)
                    || snapshot is null)
                {
                    ReportSummaryText.Text =
                        "لقطة مطابقة الضرائب مع GL المحفوظة "
                        + "مرفوضة ولم تُستعد: "
                        + string.Join(" ", errors);
                    return;
                }
                TaxSettlementEntryIdsBox.Text = string.Join(
                    "، ", snapshot.SettlementEntryIds);
                ReportSummaryText.Text =
                    "آخر مطابقة ضرائب مع GL محفوظة دائمًا: فترة "
                    + snapshot.From.ToString("yyyy-MM-dd")
                    + " إلى " + snapshot.To.ToString("yyyy-MM-dd")
                    + "، حفظها «" + snapshot.SavedBy + "» في "
                    + snapshot.SavedAtUtc.ToLocalTime()
                        .ToString("yyyy-MM-dd HH:mm")
                    + "؛ "
                    + (snapshot.IsFullyReconciled
                        ? "مطابقة كاملة بلا موانع. "
                        : snapshot.IsAmountMatched
                            ? "المبالغ متطابقة مع مسودات معلّقة. "
                            : "ليست مطابقة كاملة. ")
                    + "صافي قيمة مضافة تقرير "
                    + Money(snapshot.NetVatReport)
                    + " مقابل GL "
                    + Money(snapshot.NetVatGlMovement)
                    + " فرق " + Money(snapshot.NetVatVariance)
                    + "."
                    + (snapshot.Blockers.Count > 0
                        ? " موانع: "
                          + string.Join(" ", snapshot.Blockers)
                        : string.Empty);
            }
            catch (Exception ex)
            {
                ReportSummaryText.Text =
                    "تعذرت استعادة لقطة مطابقة الضرائب مع GL "
                    + "المحفوظة: " + ex.Message;
            }
        }

        private async void ReconcileTaxWithGl_Click(
            object sender, RoutedEventArgs e)
        {
            if (ReportFromPicker.SelectedDate is not DateTime from
                || ReportToPicker.SelectedDate is not DateTime to)
            {
                ReportSummaryText.Text =
                    "حدّد فترة التقرير من/إلى قبل مطابقة GL.";
                return;
            }
            try
            {
                if (NonRecoverableAccountCombo.Items.Count == 0)
                    await RefreshNonRecoverableAccountsAsync();
                var selectedAccount =
                    (NonRecoverableAccountCombo.SelectedItem
                        as NonRecoverableAccountOption)?.Code;
                // الاختيار الصريح يُحفظ؛ إلغاء الاختيار يمسح
                // المحفوظ فلا يعود ربط قديم صامتًا.
                SaveNonRecoverableAccount(selectedAccount);

                var fromDate = DateOnly.FromDateTime(from);
                var toDate = DateOnly.FromDateTime(to);
                var report = Plan4TaxPeriodReportBuilder.Build(
                    Catalog(), _entries, fromDate, toDate);
                var repository = new GlRepository(
                    () => CreateContext());
                var entries = await repository.ListEntriesAsync(
                    Plan4CompanyId, fromDate, toDate);
                var chart = await repository.LoadChartAsync(
                    Plan4CompanyId)
                    ?? GlChartOfAccounts.DefaultProposedChart();
                var mapping = TaxGlReconciliation
                    .DefaultChartMapping with
                    {
                        VatInputNonRecoverableAccountCode =
                            selectedAccount
                    };
                var settlementIds = TaxGlReconciliation
                    .ParseSettlementEntryIds(
                        TaxSettlementEntryIdsBox.Text);
                var result = TaxGlReconciliation.Reconcile(
                    report, entries, mapping,
                    settlementEntryIds: settlementIds,
                    chart: chart);
                // حفظ فعلي دائم للقطة المطابقة ببصمتها قبل
                // عرضها، فما يراه المحاسب هو المحفوظ نفسه
                // ويُستعاد عند فتح الصفحة.
                var snapshot = TaxGlReconciliationSnapshotStore
                    .Capture(result, mapping, settlementIds,
                        CurrentUser.LoggedInUser?.Username
                            ?? "مستخدم البرنامج",
                        DateTime.UtcNow);
                using (var snapshotDb = CreateContext())
                {
                    Plan4MetaJsonStore.Save(
                        snapshotDb,
                        TaxGlReconciliationSnapshotStore
                            .SectionName,
                        TaxGlReconciliationSnapshotStore
                            .Serialize(snapshot));
                }
                var buckets = string.Join(
                    "؛ ",
                    result.Buckets.Select(b =>
                        b.BucketNameArabic
                        + " [" + (b.AccountCode ?? "بلا ربط") + "]"
                        + " تقرير " + Money(b.ReportAmount)
                        + " مقابل GL " + Money(b.GlMovement)
                        + " فرق " + Money(b.Variance)
                        + (b.SettlementEntryIds.Count == 0
                            ? string.Empty
                            : "؛ تسويات مستبعدة "
                              + string.Join(
                                  "، ", b.SettlementEntryIds)
                              + " بحركة "
                              + Money(b.SettlementMovement))));
                ReportSummaryText.Text =
                    "مطابقة ضرائب الفترة مع GL ("
                    + entries.Count + " قيدًا محفوظًا في الفترة؛ "
                    + "حساب مصروف غير القابلة للخصم "
                    + (selectedAccount ?? "غير مختار")
                    + "؛ قيود تسوية مستبعدة صراحة: "
                    + (settlementIds.Count == 0
                        ? "لا شيء"
                        : string.Join("، ", settlementIds))
                    + "): "
                    + (result.IsFullyReconciled
                        ? "مطابقة كاملة بلا موانع. "
                        : result.IsAmountMatched
                            ? "المبالغ متطابقة مع مسودات معلّقة "
                              + "تمس حسابات مربوطة. "
                            : "ليست مطابقة كاملة. ")
                    + buckets
                    + ". صافي قيمة مضافة تقرير "
                    + Money(result.NetVatReport)
                    + " مقابل GL " + Money(result.NetVatGlMovement)
                    + " فرق " + Money(result.NetVatVariance) + "."
                    + (result.Blockers.Count > 0
                        ? " موانع: "
                          + string.Join(" ", result.Blockers)
                        : string.Empty)
                    + (result.PendingDraftEntryIds.Count > 0
                        ? " مسودات GL معلّقة: "
                          + string.Join(
                              "، ", result.PendingDraftEntryIds)
                        : string.Empty)
                    + " حُفظت لقطة المطابقة دائمًا ببصمتها "
                    + "وتُستعاد عند فتح الصفحة.";
            }
            catch (Exception ex)
            {
                ReportSummaryText.Text =
                    "تعذرت مطابقة الضرائب مع GL: " + ex.Message;
            }
        }
    }
}
