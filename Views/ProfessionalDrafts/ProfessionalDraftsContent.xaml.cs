// ProfessionalDraftsContent.xaml.cs — مركز الأسس المهنية
// وفجواته بواجهة قراءة/مسودة آمنة فقط: قيد مزدوج/دفتر
// (رابط للظلّي)، ETA (محاكاة حالة)، مطابقة بنك، ضرائب،
// CRM، مخزن، HR، RFI.
//
// لا زر حفظ في الشاشة أصلًا: القراءة AsNoTracking، وكل
// مسودة في الذاكرة تُفقد بالإغلاق. لا ترحيلات إنتاجية،
// لا تغيير أرقام، لا إرسال خارجي. بصلاحيتي التقارير
// والسجلات المالية معًا كالدفتر الظلّي، ومخفية عن الشريط
// الجانبي (بحث/رابط عميق) حتى لا تتغير الصورة المعتمدة.
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.CommercialOperations;
using SimpleAccountingAppNew.Services.FinanceCompliance;
using SimpleAccountingAppNew.Services.InventoryAndPartners;
using SimpleAccountingAppNew.Services.ProfessionalDrafts;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.OfficeOperations;
using SimpleAccountingAppNew.Services.SiteOperations;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.ProfessionalDrafts
{
    public partial class ProfessionalDraftsContent : ReportsAdminContentBase
    {
        private readonly List<CrmOpportunity> _crmDraft = new();
        private readonly List<RfiItem> _rfiDraft = new();
        private EtaDocumentState? _etaDraft;
        private int _crmSequence;
        private List<TreasuryTransaction> _treasuryMovements = new();

        public sealed record CrmRow(
            string ClientName, string Title, string StageText,
            string ValueText, string WeightedText, string FollowUpText);

        public sealed record RfiRow(
            string Number, string Subject, string StateText,
            string Responsible, string DueText, string OverdueText);

        private void HomeButton_Click(object sender, RoutedEventArgs e) =>
            NavigateToRoute(ShellRoutes.Home);

        private void ExitButton_Click(object sender, RoutedEventArgs e) =>
            ReportNavigation.ExitApp();

        /// <summary>من يحق له فتح المركز: تقارير + سجلات مالية معًا.</summary>
        public static bool CanViewProfessionalDrafts(UserRole? role) =>
            PermissionService.Can(role, AppPermission.ViewReports)
            && PermissionService.Can(
                role, AppPermission.ViewFinancialRecords);

        public ProfessionalDraftsContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton);
            SetUnsavedChangesTitle("الأسس المهنية — قراءة ومسودات");
            GuardPermissionOnLoad(
                () => CanViewProfessionalDrafts(CurrentUser.LoggedInUser?.Role),
                () => "مركز الأسس المهنية متاح لمن له صلاحيتا التقارير والسجلات المالية معًا.");
            MonthPicker.SelectedDate = DateTime.Today;
            RfiDuePicker.SelectedDate = DateTime.Today.AddDays(7);
            foreach (var stage in Enum.GetValues<OpportunityStage>())
                CrmStageCombo.Items.Add(new ComboBoxItem
                {
                    Content = CrmOpportunityLogic.StageLabel(stage),
                    Tag = stage
                });
            CrmStageCombo.SelectedIndex = 0;
            foreach (var (kind, label) in new[]
                     {
                         (StockMovementKind.Receipt, "وارد بسعر"),
                         (StockMovementKind.Issue, "منصرف"),
                         (StockMovementKind.AdjustmentIncrease, "تسوية زيادة"),
                         (StockMovementKind.AdjustmentDecrease, "تسوية نقص/هالك"),
                     })
                StockKindCombo.Items.Add(new ComboBoxItem
                {
                    Content = label,
                    Tag = kind
                });
            StockKindCombo.SelectedIndex = 1;
            CatalogGrid.ItemsSource = ProfessionalDraftScreenLogic.Catalog;
            RenderCrm();
            RenderRfi();
            Loaded += (_, _) =>
            {
                if (CanViewProfessionalDrafts(CurrentUser.LoggedInUser?.Role))
                    Reload();
            };
        }

        public override void RefreshOnActivate()
        {
            if (CanViewProfessionalDrafts(CurrentUser.LoggedInUser?.Role))
                Reload();
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e) =>
            Reload();

        private (int Year, int Month) WorkMonth()
        {
            DateTime date = MonthPicker.SelectedDate ?? DateTime.Today;
            return (date.Year, date.Month);
        }

        /// <summary>قراءة فقط: خزينة ومخزن وموظفون بلا أي كتابة.</summary>
        private void Reload()
        {
            try
            {
                var (year, month) = WorkMonth();
                using var context = DbContextManager.CreateContext();
                _treasuryMovements = context.TreasuryTransactions
                    .AsNoTracking()
                    .Where(m => m.Date.Year == year && m.Date.Month == month)
                    .OrderBy(m => m.Date).ThenBy(m => m.Id)
                    .ToList();
                var reservations = context.MaterialReservations
                    .AsNoTracking()
                    .Include(r => r.Movements)
                    .ToList()
                    .Select(r => new ReservationStockInput(
                        r.MaterialName, r.Unit,
                        r.Movements.Select(m => new ReservationMovementInput(
                            m.Type, m.Date, m.Id, m.Quantity, m.UnitPrice))
                            .ToList()))
                    .ToList();
                WarehouseGrid.ItemsSource =
                    ProfessionalDraftScreenLogic.WarehousePositions(reservations);
                EmployeesGrid.ItemsSource = ProfessionalDraftScreenLogic.EmployeeRows(
                    context.Employees.AsNoTracking().ToList());
                int bankEntries = ProfessionalDraftScreenLogic
                    .BankLedgerFromTreasury(_treasuryMovements, year, month)
                    .Count;
                SummaryText.Text =
                    $"شهر {month:00}/{year}: {bankEntries} حركة بنكية دفترية " +
                    $"للمطابقة، {reservations.Count} حجز خامة للاشتقاق — " +
                    "قراءة ومسودات فقط، لا حفظ.";
                StatusText.Text = string.Empty;
            }
            catch (Exception ex)
            {
                StatusText.Text = ArabicError.Format(
                    "قراءة بيانات مركز الأسس المهنية", ex.InnerException ?? ex);
            }
        }

        // مهمة 40: كل قسم من الثمانية له بيت مديول محفوظ
        // بمساره (ModuleDecompositionCatalog)؛ هذه الصفحة
        // تبقى مسودات قراءة فقط ولا تدّعي حفظ المديول.
        private void OpenModuleHome_Click(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button
                && button.Tag is string routeKey
                && routeKey.Length > 0)
                NavigateToRoute(routeKey);
        }

        private void OpenShadowLedgerButton_Click(
            object sender, RoutedEventArgs e) =>
            NavigateToRoute(ShellRoutes.ShadowLedger);

        // ---------- مطابقة بنك (مسودة) ----------

        private void BankReconcileButton_Click(
            object sender, RoutedEventArgs e)
        {
            var (year, month) = WorkMonth();
            var parsed = BankStatementCsvParser.Parse(BankCsvBox.Text ?? "");
            var ledger = ProfessionalDraftScreenLogic.BankLedgerFromTreasury(
                _treasuryMovements, year, month);
            var lines = new List<string>();
            lines.AddRange(parsed.Errors.Select(error => "⚠ " + error));
            lines.AddRange(parsed.Warnings.Select(w => "تنبيه: " + w));
            if (parsed.Lines.Count == 0)
            {
                lines.Add("لا أسطر كشف صالحة بعد — الصق كشف CSV بعناوينه.");
                BankResultText.Text = string.Join(Environment.NewLine, lines);
                return;
            }
            var result = BankReconciliationLogic.Reconcile(
                parsed.Lines, ledger);
            lines.Add(
                $"أسطر كشف {parsed.Lines.Count} × قيود دفتر بنكية " +
                $"{ledger.Count}: مطابق {result.Matches.Count} " +
                $"(غامض {result.AmbiguousCount})، كشف غير مطابق " +
                $"{result.UnmatchedStatement.Count}، دفتر غير مطابق " +
                $"{result.UnmatchedLedger.Count}.");
            lines.Add(
                $"مجموع الكشف {ProfessionalDraftScreenLogic.Money(result.StatementTotal)}، " +
                $"مجموع الدفتر {ProfessionalDraftScreenLogic.Money(result.LedgerTotal)}، " +
                $"الفرق {ProfessionalDraftScreenLogic.Money(result.Difference)}.");
            lines.Add(result.IsFullyMatched
                ? "✓ مطابقة تامة في هذه المسودة."
                : "غير مكتملة المطابقة — الفروق ظاهرة أدناه بلا تسوية صامتة.");
            lines.AddRange(result.Matches.Select(m =>
                $"✓ كشف سطر {m.Statement.LineNumber} " +
                $"{m.Statement.Date:yyyy-MM-dd} " +
                $"{ProfessionalDraftScreenLogic.Money(m.Statement.SignedAmount)} " +
                $"↔ دفتر {m.Ledger.Id} — {m.ReasonArabic}" +
                (m.IsAmbiguous ? " (غامضة تحتاج حسمًا يدويًا)" : "")));
            lines.AddRange(result.UnmatchedStatement.Select(l =>
                $"✗ كشف غير مطابق: سطر {l.LineNumber} {l.Date:yyyy-MM-dd} " +
                $"{ProfessionalDraftScreenLogic.Money(l.SignedAmount)} {l.Description}"));
            lines.AddRange(result.UnmatchedLedger.Select(l =>
                $"✗ دفتر غير مطابق: {l.Id} {l.Date:yyyy-MM-dd} " +
                $"{ProfessionalDraftScreenLogic.Money(l.SignedAmount)} {l.Description}"));
            var close = BankReconciliationLogic.EvaluateMonthClose(
                year, month, result, statementImported: true);
            lines.Add(close.Allowed
                ? "قرار الأساس الإرشادي: لا مانع بنكي من قفل الشهر " +
                  "(لا قفل فعلي من هنا)."
                : "قرار الأساس الإرشادي: موانع قفل الشهر:");
            lines.AddRange(close.ReasonsArabic.Select(r => "• " + r));
            BankResultText.Text = string.Join(Environment.NewLine, lines);
        }

        // ---------- ETA (محاكاة حالة) ----------

        private void EtaCreateButton_Click(object sender, RoutedEventArgs e)
        {
            if (!ProfessionalDraftScreenLogic.TryDecimal(
                    EtaTotalBox.Text, out decimal total))
            {
                EtaResultText.Text = "⚠ إجمالي المستند رقم مطلوب.";
                return;
            }
            var created = EtaInvoiceStateMachine.CreateDraft(
                EtaIdBox.Text ?? "", EtaDocumentKind.Invoice, total);
            _etaDraft = created.State;
            RenderEta(created.ErrorArabic);
        }

        private void EtaTransition(EtaAction action, bool referenceIsReason)
        {
            if (_etaDraft is null)
            {
                EtaResultText.Text = "⚠ أنشئ مسودة المحاكاة أولًا.";
                return;
            }
            string text = (EtaReferenceBox.Text ?? "").Trim();
            var result = EtaInvoiceStateMachine.Transition(
                _etaDraft, action, DateTimeOffset.Now,
                actor: CurrentUser.LoggedInUser?.Username,
                reference: referenceIsReason ? null : text,
                reason: referenceIsReason ? text : null,
                rejectionKind: action == EtaAction.Reject
                    ? EtaRejectionKind.DataError
                    : EtaRejectionKind.Unknown);
            if (result.Success)
                _etaDraft = result.State;
            RenderEta(result.ErrorArabic);
        }

        private void EtaSignButton_Click(object sender, RoutedEventArgs e) =>
            EtaTransition(EtaAction.Sign, referenceIsReason: false);

        private void EtaSubmitButton_Click(object sender, RoutedEventArgs e) =>
            EtaTransition(EtaAction.Submit, referenceIsReason: false);

        private void EtaAcceptButton_Click(object sender, RoutedEventArgs e) =>
            EtaTransition(EtaAction.Accept, referenceIsReason: false);

        private void EtaRejectButton_Click(object sender, RoutedEventArgs e) =>
            EtaTransition(EtaAction.Reject, referenceIsReason: true);

        private void EtaReturnButton_Click(object sender, RoutedEventArgs e) =>
            EtaTransition(EtaAction.ReturnToDraft, referenceIsReason: true);

        private void RenderEta(string? error)
        {
            var lines = new List<string>();
            if (!string.IsNullOrWhiteSpace(error))
                lines.Add("⚠ " + error);
            if (_etaDraft is { } draft)
            {
                lines.Add(
                    $"المستند {draft.DocumentId} — " +
                    $"{EtaArabicNames.KindName(draft.Kind)} — الحالة: " +
                    $"{EtaArabicNames.StatusName(draft.Status)} — الإجمالي " +
                    $"{ProfessionalDraftScreenLogic.Money(draft.TotalAmount)} — " +
                    $"مراجعة {draft.Revision} — محاولات إرسال محاكاة " +
                    $"{draft.AttemptCount}.");
                lines.Add(draft.CanEdit
                    ? "المسودة قابلة للتعديل (محاكاة)."
                    : "المحتوى مقفل في هذه الحالة (محاكاة).");
                lines.AddRange(draft.History.Select(h =>
                    $"• {EtaArabicNames.ActionName(h.Action)}: " +
                    $"{EtaArabicNames.StatusName(h.From)} ← " +
                    $"{EtaArabicNames.StatusName(h.To)}" +
                    (h.Reference is null ? "" : $" — مرجع {h.Reference}") +
                    (h.Reason is null ? "" : $" — سبب {h.Reason}")));
            }
            lines.Add("محاكاة ذاكرية فقط: لا توقيع ولا إرسال ولا حفظ.");
            EtaResultText.Text = string.Join(Environment.NewLine, lines);
        }

        // ---------- ضرائب (مسودة) ----------

        private void TaxCalculateButton_Click(
            object sender, RoutedEventArgs e)
        {
            var (year, month) = WorkMonth();
            var period = TaxPeriodRange.ForMonth(year, month);
            var (vatEntries, vatErrors) =
                ProfessionalDraftScreenLogic.ParseVatDraftLines(
                    VatLinesBox.Text, period);
            var (withholdingEntries, withholdingErrors) =
                ProfessionalDraftScreenLogic.ParseWithholdingDraftLines(
                    WithholdingLinesBox.Text, period);
            var lines = new List<string> { $"فترة المسودة: {period.Label}" };
            lines.AddRange(vatErrors.Select(error => "⚠ قيمة مضافة: " + error));
            lines.AddRange(withholdingErrors.Select(
                error => "⚠ خصم وإضافة: " + error));

            var vat = TaxReportLogic.BuildVatReport(vatEntries, period);
            if (!vat.IsValid)
                lines.AddRange(vat.Validation.Errors.Select(
                    error => "⚠ تقرير القيمة المضافة: " + error));
            else
                lines.Add(
                    $"قيمة مضافة ({vat.IncludedCount} سطرًا): مخرجات أساس " +
                    $"{ProfessionalDraftScreenLogic.Money(vat.OutputBase)} ضريبتها " +
                    $"{ProfessionalDraftScreenLogic.Money(vat.OutputVat)}؛ مدخلات أساس " +
                    $"{ProfessionalDraftScreenLogic.Money(vat.InputBase)} قابلة للخصم " +
                    $"{ProfessionalDraftScreenLogic.Money(vat.InputVatRecoverable)}؛ " +
                    $"الصافي {ProfessionalDraftScreenLogic.Money(vat.NetVat)}" +
                    (vat.VatPayable > 0m
                        ? $" — مستحق دفع مسودة {ProfessionalDraftScreenLogic.Money(vat.VatPayable)}."
                        : vat.CreditCarriedForward > 0m
                            ? $" — رصيد مرحّل مسودة {ProfessionalDraftScreenLogic.Money(vat.CreditCarriedForward)}."
                            : "."));

            var form41 = TaxReportLogic.BuildForm41Report(
                withholdingEntries, period);
            if (!form41.IsValid)
                lines.AddRange(form41.Validation.Errors.Select(
                    error => "⚠ نموذج 41: " + error));
            else
            {
                lines.Add(
                    $"نموذج 41 ({form41.IncludedCount} سطرًا): إجمالي أساس " +
                    $"{ProfessionalDraftScreenLogic.Money(form41.GrandBase)}، " +
                    $"إجمالي مخصوم {ProfessionalDraftScreenLogic.Money(form41.GrandWithheld)}.");
                lines.AddRange(form41.Groups.Select(g =>
                    $"• {g.SupplierName} بنسبة {g.RatePercent:0.##}%: أساس " +
                    $"{ProfessionalDraftScreenLogic.Money(g.BaseTotal)} مخصوم " +
                    $"{ProfessionalDraftScreenLogic.Money(g.WithheldTotal)}"));
                lines.AddRange(form41.Warnings.Select(w => "تنبيه: " + w));
            }
            lines.Add("مسودة حساب فقط: لا تقديم ولا ملف رسمي ولا حفظ.");
            TaxResultText.Text = string.Join(Environment.NewLine, lines);
        }

        // ---------- CRM (مسودة) ----------

        private void CrmAddButton_Click(object sender, RoutedEventArgs e)
        {
            if (!ProfessionalDraftScreenLogic.TryDecimal(
                    CrmValueBox.Text, out decimal value))
            {
                CrmSummaryText.Text = "⚠ القيمة التقديرية رقم مطلوب.";
                return;
            }
            var stage = (CrmStageCombo.SelectedItem as ComboBoxItem)?.Tag
                is OpportunityStage selected
                ? selected
                : OpportunityStage.New;
            var opportunity = new CrmOpportunity(
                $"CRM-{++_crmSequence}",
                (CrmClientBox.Text ?? "").Trim(),
                (CrmTitleBox.Text ?? "").Trim(),
                stage, value,
                NextFollowUpDate: CrmFollowUpPicker.SelectedDate is { } due
                    ? DateOnly.FromDateTime(due)
                    : null);
            var errors = CrmOpportunityLogic.Validate(opportunity);
            if (errors.Count > 0)
            {
                CrmSummaryText.Text = "⚠ " + string.Join("؛ ", errors);
                return;
            }
            _crmDraft.Add(opportunity);
            RenderCrm();
        }

        private void CrmClearButton_Click(object sender, RoutedEventArgs e)
        {
            _crmDraft.Clear();
            RenderCrm();
        }

        private void RenderCrm()
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            CrmGrid.ItemsSource = _crmDraft.Select(o => new CrmRow(
                o.ClientName, o.Title,
                CrmOpportunityLogic.StageLabel(o.Stage),
                ProfessionalDraftScreenLogic.Money(o.EstimatedValue),
                ProfessionalDraftScreenLogic.Money(
                    CrmOpportunityLogic.WeightedValue(o)),
                CrmOpportunityLogic.FollowUpLabel(
                    CrmOpportunityLogic.FollowUpStateOn(o, today))
                + (o.NextFollowUpDate is { } due
                    ? $" ({due:yyyy-MM-dd})" : ""))).ToList();
            var summary = CrmOpportunityLogic.Summarize(_crmDraft, today);
            CrmSummaryText.Text = _crmDraft.Count == 0
                ? "لا فرص في المسودة بعد."
                : $"مفتوحة {summary.OpenCount} بقيمة " +
                  $"{ProfessionalDraftScreenLogic.Money(summary.OpenValue)} " +
                  $"(مرجحة {ProfessionalDraftScreenLogic.Money(summary.WeightedOpenValue)})، " +
                  $"مكسب {summary.WonCount}، خسارة {summary.LostCount}، " +
                  $"متابعات متأخرة {summary.OverdueFollowUps.Count}. " +
                  "مسودة ذاكرية لا تُحفظ.";
        }

        // ---------- مخزن (محاكاة) ----------

        private void StockSimulateButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (WarehouseGrid.SelectedItem is not WarehousePositionRow row)
            {
                WarehouseResultText.Text =
                    "⚠ اختر صف خامة من الأرصدة المشتقة أولًا.";
                return;
            }
            if (!ProfessionalDraftScreenLogic.TryDecimal(
                    StockQuantityBox.Text, out decimal quantity))
            {
                WarehouseResultText.Text = "⚠ كمية الحركة رقم مطلوب.";
                return;
            }
            var kind = (StockKindCombo.SelectedItem as ComboBoxItem)?.Tag
                is StockMovementKind selected
                ? selected
                : StockMovementKind.Issue;
            decimal? unitCost = ProfessionalDraftScreenLogic.TryDecimal(
                StockUnitCostBox.Text, out decimal parsedCost)
                ? parsedCost
                : null;
            var position = new StockPosition(row.Quantity, row.Value);
            var result = WarehouseLogic.Apply(
                position, new StockMovementInput(kind, quantity, unitCost));
            if (!result.IsValid)
            {
                WarehouseResultText.Text =
                    "⚠ " + string.Join("؛ ", result.Validation.Errors);
                return;
            }
            string reorder = ProfessionalDraftScreenLogic.TryDecimal(
                    StockReorderBox.Text, out decimal reorderPoint)
                ? WarehouseLogic.ReorderStatus(
                        result.Position.Quantity, reorderPoint) switch
                    {
                        ReorderState.Out => "نافد",
                        ReorderState.Low => "عند حد الطلب أو دونه",
                        _ => "سليم فوق حد الطلب"
                    }
                : "بلا حد طلب مُدخل";
            WarehouseResultText.Text =
                $"محاكاة على «{row.Material}»: الرصيد يصبح كمية " +
                $"{result.Position.Quantity:0.####} {row.Unit} بقيمة " +
                $"{ProfessionalDraftScreenLogic.Money(result.Position.Value)} " +
                $"(متوسط {ProfessionalDraftScreenLogic.Money(result.Position.AverageCost)})، " +
                $"قيمة الحركة {ProfessionalDraftScreenLogic.Money(result.MovementValue)}، " +
                $"حالة حد الطلب: {reorder}. محاكاة ذاكرية لا تُحفظ.";
        }

        // ---------- HR (مسودة) ----------

        private decimal? OptionalDecimal(TextBox box) =>
            ProfessionalDraftScreenLogic.TryDecimal(box.Text, out decimal value)
                ? value
                : null;

        private void PayrollButton_Click(object sender, RoutedEventArgs e)
        {
            var (brackets, bracketErrors) =
                ProfessionalDraftScreenLogic.ParsePayrollBrackets(
                    PayrollBracketsBox.Text);
            var config = new EgyptianPayrollConfig(
                OptionalDecimal(PayrollEmployeeRateBox),
                OptionalDecimal(PayrollEmployerRateBox),
                OptionalDecimal(PayrollExemptionBox),
                brackets);
            var input = new PayrollInput(
                OptionalDecimal(PayrollBasicBox) ?? -1m,
                Array.Empty<PayrollAmountLine>(),
                OptionalDecimal(PayrollInsurableBox) ?? -1m,
                Array.Empty<PayrollAmountLine>());
            var result = EgyptianHrLogic.CalculatePayroll(config, input);
            var lines = new List<string>();
            lines.AddRange(bracketErrors.Select(error => "⚠ " + error));
            if (!result.IsValid)
                lines.AddRange(result.Validation.Errors.Select(
                    error => "⚠ " + error));
            else
                lines.Add(
                    $"مسودة راتب: إجمالي {ProfessionalDraftScreenLogic.Money(result.Gross)}، " +
                    $"تأمينات موظف {ProfessionalDraftScreenLogic.Money(result.EmployeeInsurance)}، " +
                    $"ضريبة شهرية {ProfessionalDraftScreenLogic.Money(result.IncomeTaxMonthly)}، " +
                    $"صافي {ProfessionalDraftScreenLogic.Money(result.NetPay)}، " +
                    $"تكلفة صاحب العمل {ProfessionalDraftScreenLogic.Money(result.EmployerTotalCost)}.");
            lines.Add("مسودة بإعداد صريح منك فقط: لا حفظ ولا صرف.");
            HrResultText.Text = string.Join(Environment.NewLine, lines);
        }

        private void LeaveButton_Click(object sender, RoutedEventArgs e)
        {
            var config = new LeaveTypeConfig(
                "DRAFT", "إجازة مسودة",
                OptionalDecimal(LeaveEntitlementBox) ?? -1m,
                OptionalDecimal(LeaveCarryMaxBox) ?? -1m,
                LeaveAccrualMethod.MonthlyAccrual);
            var result = EgyptianHrLogic.LeaveBalance(
                config,
                entitlement: config.AnnualEntitlementDays,
                carriedFromPreviousYear:
                    OptionalDecimal(LeaveCarriedBox) ?? -1m,
                takenDays: OptionalDecimal(LeaveTakenBox) ?? -1m);
            HrResultText.Text = result.IsValid
                ? $"رصيد إجازة مسودة: استحقاق " +
                  $"{result.Entitlement:0.##} + مرحّل مقبول " +
                  $"{result.CarriedOver:0.##} − مأخوذ {result.Taken:0.##} " +
                  $"= {result.Balance:0.##} يوم. مسودة لا تُحفظ."
                : "⚠ " + string.Join("؛ ", result.Validation.Errors);
        }

        // ---------- RFI (مسودة) ----------

        private void RfiAddButton_Click(object sender, RoutedEventArgs e)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var item = new RfiItem(
                (RfiNumberBox.Text ?? "").Trim(),
                (RfiSubjectBox.Text ?? "").Trim(),
                (RfiQuestionBox.Text ?? "").Trim(),
                (RfiRaisedByBox.Text ?? "").Trim(),
                (RfiResponsibleBox.Text ?? "").Trim(),
                today,
                RfiDuePicker.SelectedDate is { } due
                    ? DateOnly.FromDateTime(due)
                    : today,
                RfiState.Draft);
            var decision = RfiLogic.ValidateCreate(item);
            if (!decision.Allowed)
            {
                RfiSummaryText.Text =
                    "⚠ " + string.Join("؛ ", decision.Reasons);
                return;
            }
            if (_rfiDraft.Any(r => string.Equals(
                    r.Number, item.Number,
                    StringComparison.OrdinalIgnoreCase)))
            {
                RfiSummaryText.Text =
                    $"⚠ رقم الطلب «{item.Number}» موجود في المسودة.";
                return;
            }
            _rfiDraft.Add(item);
            RenderRfi();
        }

        private void RfiAdvanceButton_Click(object sender, RoutedEventArgs e)
        {
            if (RfiGrid.SelectedItem is not RfiRow row)
            {
                RfiSummaryText.Text = "⚠ اختر طلبًا من المسودة أولًا.";
                return;
            }
            int index = _rfiDraft.FindIndex(r => r.Number == row.Number);
            if (index < 0)
                return;
            var item = _rfiDraft[index];
            RfiState next = item.State switch
            {
                RfiState.Draft => RfiState.Submitted,
                RfiState.Submitted => RfiState.UnderReview,
                RfiState.UnderReview => RfiState.Answered,
                RfiState.Answered => RfiState.Closed,
                _ => item.State
            };
            if (next == item.State
                || !RfiLogic.IsTransitionAllowed(item.State, next))
            {
                RfiSummaryText.Text =
                    $"⚠ لا انتقال تالٍ من حالة «{RfiLogic.StateAr(item.State)}».";
                return;
            }
            if (next == RfiState.Answered)
            {
                var canAnswer = RfiLogic.CanAnswer(
                    item, "رد مسودة محاكاة", item.Responsible);
                if (!canAnswer.Allowed)
                {
                    RfiSummaryText.Text =
                        "⚠ " + string.Join("؛ ", canAnswer.Reasons);
                    return;
                }
                item = item with
                {
                    Answer = "رد مسودة محاكاة",
                    AnsweredBy = item.Responsible,
                    AnsweredOn = DateOnly.FromDateTime(DateTime.Today)
                };
            }
            if (next == RfiState.Closed)
            {
                var canClose = RfiLogic.CanClose(item);
                if (!canClose.Allowed)
                {
                    RfiSummaryText.Text =
                        "⚠ " + string.Join("؛ ", canClose.Reasons);
                    return;
                }
            }
            _rfiDraft[index] = item with { State = next };
            RenderRfi();
        }

        private void RfiClearButton_Click(object sender, RoutedEventArgs e)
        {
            _rfiDraft.Clear();
            RenderRfi();
        }

        private void RenderRfi()
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            RfiGrid.ItemsSource = RfiLogic.SortByUrgency(_rfiDraft, today)
                .Select(r => new RfiRow(
                    r.Number, r.Subject, RfiLogic.StateAr(r.State),
                    r.Responsible, $"{r.DueOn:yyyy-MM-dd}",
                    RfiLogic.IsOverdue(r, today)
                        ? $"متأخر {RfiLogic.DaysOverdue(r, today)} يوم"
                        : RfiLogic.IsDueSoon(r, today)
                            ? "يستحق قريبًا"
                            : "—")).ToList();
            var summary = RfiLogic.Summarize(_rfiDraft, today);
            RfiSummaryText.Text = _rfiDraft.Count == 0
                ? "لا طلبات في المسودة بعد."
                : $"إجمالي {summary.Total}: بانتظار رد " +
                  $"{summary.AwaitingAnswer}، متأخر {summary.Overdue}، " +
                  $"يستحق قريبًا {summary.DueSoon}، تم الرد " +
                  $"{summary.Answered}، مغلق {summary.Closed}. " +
                  "مسودة ذاكرية لا تُحفظ ولا تُرسل.";
        }
    }
}
