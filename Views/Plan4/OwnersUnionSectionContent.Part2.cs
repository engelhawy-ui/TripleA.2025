using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.OwnersGovernance;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;

// جزء من OwnersUnionSectionContent (تقسيم ملف عملاق، خطة 4 مهمة 79) — أعضاء منقولة حرفيًا.
namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class OwnersUnionSectionContent
    {
        private void RefreshBudgetVendors()
        {
            var variance = _budgetVariance;
            var budgetRows = (variance?.Lines
                    ?? Array.Empty<OwnersBudgetVarianceLine>())
                .Select(line => new BudgetRow
                {
                    KindText = line.Kind
                            == OwnersBudgetLineKind.Income
                        ? "إيراد" : "مصروف",
                    Category = line.Category
                        + (line.HasBudgetLine
                            ? string.Empty : " (بلا موازنة)"),
                    FundText = line.FundName,
                    PlannedText = Money(line.PlannedAmount),
                    ActualText = Money(line.ActualAmount),
                    VarianceText = Money(line.Variance),
                    ConsumedText = line.ConsumedPercent is { } pct
                        ? $"{pct:0.00}%"
                        : "غير معرّفة",
                    StatusText = line.IsOverBudget
                        ? "تجاوز الموازنة"
                        : line.Kind == OwnersBudgetLineKind.Income
                            && line.Variance < 0m
                            ? "أقل من المستهدف"
                            : "داخل الموازنة"
                }).ToList();
            BudgetGrid.ItemsSource = budgetRows;
            BudgetEmptyText.Visibility = budgetRows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            BudgetSummaryText.Text = _snapshot == null
                ? "الميزانية والموردون بيانات فعلية محفوظة — " +
                  "حمّل البيانات الفعلية لعرضها."
                : _budget == null
                    ? $"لا ميزانية مسجلة لسنة {DateTime.Today.Year} " +
                      "بعد؛ الفعلي المعروض من مصروفات وتحصيل " +
                      "الاتحاد الفعلي بلا موازنة يقارَن بها. " +
                      "أنشئ الميزانية وسطورها من أسفل التبويب."
                    : $"ميزانية {DateTime.Today.Year}: " +
                      (_budget.Status
                              == Plan4OwnersBudgetStatus.Approved
                          ? $"معتمدة من {_budget.ApprovedBy} في " +
                            $"{_budget.ApprovedOn:yyyy-MM-dd}."
                          : "مسودة غير معتمدة بعد.") +
                      $" إيراد مخطط {Money(variance!.PlannedIncome)}" +
                      $" وفعلي {Money(variance.ActualIncome)}، " +
                      $"مصروف مخطط {Money(variance.PlannedExpense)}" +
                      $" وفعلي {Money(variance.ActualExpense)} جنيه.";

            var vendorNameById = _vendors
                .ToDictionary(v => v.Id, v => v.Name);
            var invoiceRows = _vendorInvoices.Select(invoice =>
                new VendorInvoiceRow
                {
                    Invoice = invoice,
                    Number = invoice.InvoiceNumber,
                    VendorText = vendorNameById.TryGetValue(
                            invoice.VendorId, out var name)
                        ? name : $"مورد {invoice.VendorId}",
                    Category = invoice.Category,
                    FundText = ((OwnersFundKind)invoice.FundKind)
                        .ArabicName(),
                    AmountText = Money(invoice.Amount),
                    DueText = invoice.DueDate.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    StatusText =
                        ((OwnersVendorInvoiceStatus)invoice.Status)
                            .ArabicName()
                        + (invoice.Status
                                == Plan4OwnersVendorInvoiceStatus
                                    .Received
                            && invoice.DueDate
                                < DateOnly.FromDateTime(
                                    DateTime.Today)
                            ? " — فائتة الاستحقاق"
                            : string.Empty),
                    ApprovalText = invoice.ApprovedBy == null
                        ? "—"
                        : $"{invoice.ApprovedBy} " +
                          $"{invoice.ApprovedOn:yyyy-MM-dd}",
                    PaymentText = invoice.PaidOn == null
                        ? "—"
                        : $"{invoice.PaidOn:yyyy-MM-dd} " +
                          invoice.PaymentReference
                }).ToList();
            VendorInvoicesGrid.ItemsSource = invoiceRows;
            VendorInvoicesEmptyText.Visibility =
                invoiceRows.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
            var pending = _vendorInvoices.Where(i => i.Status
                is Plan4OwnersVendorInvoiceStatus.Received
                or Plan4OwnersVendorInvoiceStatus.Approved)
                .ToList();
            VendorsSummaryText.Text =
                $"موردون {_vendors.Count}، عقود " +
                $"{_vendorContracts.Count}، فواتير " +
                $"{_vendorInvoices.Count} منها بانتظار " +
                $"اعتماد/سداد {pending.Count} بإجمالي " +
                $"{Money(pending.Sum(i => i.Amount))} جنيه.";
            VendorCombo.ItemsSource = _vendors
                .Select(v => new VendorChoice(v.Id, v.Name))
                .ToList();
            if (VendorCombo.SelectedIndex < 0
                && _vendors.Count > 0)
                VendorCombo.SelectedIndex = 0;
            ContractVendorCombo.ItemsSource = VendorCombo.ItemsSource;
            if (ContractVendorCombo.SelectedIndex < 0
                && _vendors.Count > 0)
                ContractVendorCombo.SelectedIndex = 0;
            InvoiceContractCombo.ItemsSource = _vendorContracts
                .Select(c => new VendorChoice(c.Id,
                    $"{c.Title} — سقف {Money(c.TotalAmount)}"))
                .ToList();
        }

        private void RefreshBankCloseBoard()
        {
            var account = _bankAccounts
                .FirstOrDefault(a => a.IsActive)
                ?? _bankAccounts.FirstOrDefault();
            var lineRows = _bankLines.Select(line => new BankLineRow
            {
                Line = line,
                DateText = line.LineDate.ToString(
                    "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Description = line.Description,
                AmountText = Money(line.Amount),
                ReferenceText = line.Reference ?? "—",
                StatusText = line.Status switch
                {
                    Plan4OwnersBankLineStatus.Matched =>
                        $"مطابَق: {line.MatchedKind} " +
                        line.MatchedReference,
                    Plan4OwnersBankLineStatus.Ignored =>
                        "متجاهَل بسبب موثق",
                    _ => "غير مطابَق"
                }
            }).ToList();
            BankLinesGrid.ItemsSource = lineRows;
            BankLinesEmptyText.Visibility = lineRows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            BankSummaryText.Text = _snapshot == null
                ? "المطابقة البنكية والإقفال بيانات فعلية " +
                  "محفوظة — حمّل البيانات الفعلية لعرضها."
                : account == null
                    ? "لا حساب بنكي مسجل بعد — أضفه من أسفل " +
                      "التبويب برصيده الافتتاحي الصريح."
                    : $"حساب «{account.Name}»" +
                      (account.BankName == null
                          ? string.Empty
                          : $" — {account.BankName}") +
                      $"، افتتاحي {Money(account.OpeningBalance)} " +
                      $"في {account.OpeningDate:yyyy-MM-dd}. " +
                      (_bankReconciliation == null
                          ? string.Empty
                          : $"رصيد كشف " +
                            $"{Money(_bankReconciliation.StatementBalance)}" +
                            $"، رصيد دفتر " +
                            $"{Money(_bankReconciliation.BookBalance)}" +
                            $"، فرق " +
                            $"{Money(_bankReconciliation.Difference)} " +
                            "جنيه، سطور غير مطابَقة " +
                            $"{_bankReconciliation.UnmatchedStatementLines.Count}" +
                            "، حركات دفترية غير مطابَقة " +
                            $"{_bankReconciliation.UnmatchedBookMovements.Count}.") +
                      (_bankAccounts.Count(a => a.IsActive) > 1
                          ? " تنبيه: أكثر من حساب نشط، والدفتر " +
                            "غير مصنف بحساب بعد فالمطابقة إرشادية."
                          : string.Empty);

            var closeRows = _periodCloses.Select(close =>
                new PeriodCloseRow
                {
                    PeriodText = $"{close.Month}/{close.Year}",
                    StatusText = close.Status
                            == Plan4OwnersPeriodCloseStatus.Closed
                        ? "مقفل"
                        : "معاد فتحه",
                    ClosedText = close.ClosedAtUtc == null
                        ? "—"
                        : $"{close.ClosedBy} " +
                          $"{close.ClosedAtUtc:yyyy-MM-dd HH:mm} UTC",
                    SnapshotText =
                        $"مطالب {Money(close.TotalCharged)}، " +
                        $"محصّل {Money(close.TotalCollected)}، " +
                        $"مصروفات {Money(close.TotalExpenses)}، " +
                        $"رصيد {Money(close.FundBalance)}، " +
                        $"متأخرات {Money(close.TotalArrears)}",
                    HashText = close.SnapshotHash == null
                        ? "—"
                        : close.SnapshotHash[..Math.Min(12,
                            close.SnapshotHash.Length)] + "…",
                    NoteText = close.Status
                            == Plan4OwnersPeriodCloseStatus.Reopened
                        ? $"أعاد فتحه {close.ReopenedBy}: " +
                          close.ReopenReason
                        : close.OverrideReason == null
                            ? "قائمة فحص مستوفاة"
                            : "تجاوز فحص: " + close.OverrideReason
                }).ToList();
            PeriodClosesGrid.ItemsSource = closeRows;
            PeriodClosesEmptyText.Visibility = closeRows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            BoardPackBox.Text = BuildBoardPackText();
        }

        private string BuildBoardPackText()
        {
            if (_snapshot == null)
                return "حزمة المجلس تُبنى من البيانات الفعلية " +
                    "المحفوظة — حمّلها أولًا.";
            var today = DateTime.Today;
            var balances = _plan4FundBalances
                ?? _snapshot.FundBalances;
            var policy = _collectionPolicy == null
                ? null
                : new OwnersCollectionPolicy(
                    _collectionPolicy.GraceDays,
                    _collectionPolicy.FirstReminderDays,
                    _collectionPolicy.SecondReminderDays,
                    _collectionPolicy.EscalationDays,
                    _collectionPolicy.LegalReferralDays,
                    _collectionPolicy.LateFeePercent,
                    _collectionPolicy.LateFeeCapAmount);
            var assessments = policy == null
                ? new Dictionary<string,
                    OwnersCollectionAssessment>()
                : OwnersCollectionPolicyLogic.Assess(
                        policy, _mirrorClaims, today)
                    .ToDictionary(a => a.UnitId);
            var aging = OwnersArrearsAgingBuilder.Build(
                _mirrorClaims, today);
            var topArrears = aging.Rows
                .Where(r => r.Buckets.OverdueTotal > 0m)
                .OrderByDescending(r => r.Buckets.OverdueTotal)
                .Take(5)
                .Select(r => new OwnersBoardPackArrearsLine(
                    r.UnitLabel ?? UnitLabel(r.UnitId),
                    r.Buckets.OverdueTotal, r.MaxDaysOverdue,
                    assessments.TryGetValue(r.UnitId, out var a)
                        ? a.Stage.ArabicName()
                        : "لا سياسة تحصيل محفوظة"))
                .ToList();
            var pending = _vendorInvoices.Where(i => i.Status
                is Plan4OwnersVendorInvoiceStatus.Received
                or Plan4OwnersVendorInvoiceStatus.Approved)
                .ToList();
            var close = _periodCloses.FirstOrDefault(c =>
                c.Year == today.Year && c.Month == today.Month);
            var sum = _snapshot.Summary;
            decimal allocatedPlan4 = _mirrorClaims
                .Sum(c => c.Allocated);
            var rate = OwnersCollectionRateLogic.Build(
                sum.TotalCharged,
                sum.TotalCollected + allocatedPlan4);
            var input = new OwnersBoardPackInput(
                _snapshot.AssociationName, today.Year, today.Month,
                DateOnly.FromDateTime(today),
                balances.Select(b => new OwnersBoardPackFundLine(
                    b.FundName, b.Balance)).ToList(),
                sum.TotalCharged,
                sum.TotalCollected + allocatedPlan4,
                rate.RatePercent,
                aging.TotalOverdue,
                _advanceHeld,
                topArrears,
                (_budgetVariance?.Lines
                        ?? Array.Empty<OwnersBudgetVarianceLine>())
                    .Where(l => l.Kind
                        == OwnersBudgetLineKind.Expense)
                    .Select(l => new OwnersBoardPackBudgetLine(
                        l.Category, l.FundName, l.PlannedAmount,
                        l.ActualAmount, l.IsOverBudget))
                    .ToList(),
                pending.Count, pending.Sum(i => i.Amount),
                pending.Count(i => i.DueDate
                    < DateOnly.FromDateTime(today)),
                _bankAccounts.Count == 0
                    ? null
                    : _bankReconciliation?.Difference,
                _bankReconciliation?
                    .UnmatchedStatementLines.Count ?? 0,
                close == null
                    ? "الشهر الحالي مفتوح — لم يُقفل بعد."
                    : close.Status
                            == Plan4OwnersPeriodCloseStatus.Closed
                        ? $"مقفل من {close.ClosedBy}."
                        : $"معاد فتحه: {close.ReopenReason}",
                _meetings.Count(m => m.Status
                        == OwnersMeetingStatus.Held
                    && m.HeldAt?.Year == today.Year
                    && m.HeldAt?.Month == today.Month),
                _resolutions.Count(r => r.Status
                        == OwnersResolutionStatus.Adopted
                    && r.EffectiveOn?.Year == today.Year
                    && r.EffectiveOn?.Month == today.Month),
                _workOrders.Count(o =>
                    OwnersWorkOrderLogic.IsOpen(o.Status)),
                _workOrders.Count(o =>
                    OwnersWorkOrderLogic.IsOverdue(o, today)));
            return OwnersBoardPackLogic.Build(input);
        }

        private void RefreshMeetings()
        {
            var rows = _meetings.Select(meeting =>
            {
                var issues = OwnersMeetingLogic.ValidateMeeting(
                    meeting, _quorumRule);
                return new MeetingRow
                {
                    MeetingId = meeting.Id,
                    Title = meeting.Title,
                    KindText = meeting.Kind ==
                        OwnersMeetingKind.Ordinary
                        ? "عادي" : "غير عادي",
                    CallNumber = meeting.CallNumber,
                    ScheduledText = meeting.ScheduledAt.ToString(
                        "yyyy-MM-dd HH:mm",
                        CultureInfo.InvariantCulture),
                    NoticeText = meeting.NoticeSentOn?.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture)
                        ?? "لم يُرسل",
                    StatusText = MeetingStatusText(meeting.Status),
                    AgendaText = string.Join("؛ ",
                        meeting.AgendaItems),
                    IssuesText = issues.Count == 0
                        ? "لا ملاحظات فحص"
                        : string.Join("؛ ",
                            issues.Select(i => i.Message))
                };
            }).ToList();
            MeetingsGrid.ItemsSource = rows;
            MeetingsEmptyText.Visibility = rows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            MeetingsSummaryText.Text =
                $"اجتماعات مسجلة {rows.Count}، أعضاء/وحدات في " +
                $"لقطة الحوكمة {_members.Count} " +
                $"(غير مؤهل للتصويت " +
                $"{_members.Count(m => !m.IsEligibleToVote)} " +
                "بسبب صريح من المستدعي)." +
                (_snapshot != null
                    ? " الأعضاء من وحدات الاتحاد الفعلية بوزن " +
                      "مساحة×معامل، والاجتماعات محفوظة في حوكمة Plan4."
                    : _demo ? " كلها بيانات تجريبية موسومة." : "");

            var held = _meetings.FirstOrDefault(m =>
                m.Status == OwnersMeetingStatus.Held);
            QuorumResult? quorum = null;
            if (held == null)
            {
                QuorumText.Text =
                    "النصاب: لا اجتماع منعقد مسجل، فلا نصاب " +
                    "محسوب ولا قرارات مفرزة.";
            }
            else
            {
                quorum = OwnersMeetingLogic.EvaluateQuorum(held,
                    _members, _heldAttendance, _proxies,
                    _quorumRule);
                QuorumText.Text =
                    $"نصاب «{held.Title}» (دعوة {held.CallNumber}، " +
                    $"نسبة مطبقة {quorum.AppliedFraction:P0} من " +
                    (_quorumFromSaved ? "قاعدة نصاب محفوظة): ممثَّل " : "مثال ضبط افتراضي لا لائحة محفوظة): ممثَّل ") +
                    $"{quorum.RepresentedUnits} من " +
                    $"{quorum.TotalUnitsInBase} وحدة، والمطلوب " +
                    $"{quorum.RequiredUnits} — " +
                    (quorum.IsQuorumMet
                        ? "النصاب مكتمل."
                        : $"النصاب غير مكتمل، العجز " +
                          $"{quorum.UnitShortfall} وحدة.") +
                    (quorum.InvalidAttendances.Count == 0
                        ? ""
                        : " حضور مرفوض: " + string.Join("؛ ",
                            quorum.InvalidAttendances
                                .Select(i => i.Message)));
            }

            var resolutionRows = new List<ResolutionRow>();
            {
                foreach (var resolution in _resolutions
                             .OrderBy(r => r.MeetingId)
                             .ThenBy(r => r.Id))
                {
                    if (held == null || quorum == null
                        || resolution.MeetingId != held.Id)
                    {
                        resolutionRows.Add(new ResolutionRow
                        {
                            ResolutionId = resolution.Id,
                            NumberText = ResolutionNumberText(
                                resolution.Id),
                            Title = resolution.Title,
                            Text = resolution.Text,
                            RuleText = RuleText(resolution.Rule),
                            TallyText =
                                "بانتظار انعقاد الاجتماع وتسجيل " +
                                "الأصوات",
                            OutcomeText = "لم يُحسم",
                            StatusText = ResolutionStatusText(
                                resolution.Status)
                        });
                        continue;
                    }
                    var ballots = _ballots.TryGetValue(
                        resolution.Id, out var list)
                        ? list : Array.Empty<OwnersBallot>();
                    var tally = OwnersResolutionLogic.Tally(
                        resolution, quorum, _members, ballots,
                        _proxies, held);
                    var statusAfter = OwnersResolutionLogic
                        .StatusAfterTally(tally);
                    resolutionRows.Add(new ResolutionRow
                    {
                        ResolutionId = resolution.Id,
                        NumberText = ResolutionNumberText(
                            resolution.Id),
                        Title = resolution.Title,
                        Text = resolution.Text,
                        RuleText = RuleText(resolution.Rule),
                        TallyText =
                            $"مع {tally.ForUnits}، ضد " +
                            $"{tally.AgainstUnits}، ممتنع " +
                            $"{tally.AbstainUnits} — نسبة التأييد " +
                            $"{tally.ForShareOfDenominator:P1} من " +
                            $"مقام {tally.DenominatorValue:0.##}" +
                            (tally.InvalidBallots.Count == 0
                                ? ""
                                : "؛ أصوات مرفوضة: " +
                                  string.Join("؛ ",
                                      tally.InvalidBallots
                                          .Select(i => i.Message))),
                        OutcomeText = OutcomeText(tally.Outcome),
                        StatusText = statusAfter.HasValue
                            ? ResolutionStatusText(statusAfter.Value)
                            : ResolutionStatusText(resolution.Status) +
                              " (لا حسم بعد)"
                    });
                }
            }
            ResolutionsGrid.ItemsSource = resolutionRows;
            ResolutionsEmptyText.Visibility =
                resolutionRows.Count == 0
                    ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshWorkOrders(DateTime today)
        {
            var summary = OwnersWorkOrderLogic.Summarize(
                _workOrders, today);
            var rows = _workOrders
                .OrderByDescending(o =>
                    OwnersWorkOrderLogic.IsOverdue(o, today))
                .ThenByDescending(o => o.Priority)
                .ThenBy(o => o.DueAt)
                .Select(o => new WorkOrderRow
                {
                    Id = o.Id,
                    Title = o.Title,
                    SourceText = SourceText(o.Source),
                    PriorityText = PriorityText(o.Priority),
                    StatusText =
                        OwnersWorkOrderLogic.StatusText(o.Status),
                    DueText = o.DueAt?.ToString("yyyy-MM-dd HH:mm",
                        CultureInfo.InvariantCulture)
                        ?? "بلا موعد",
                    AssignedText = o.AssignedTo ?? "غير مسنَد",
                    EstimatedText = o.EstimatedCost.HasValue
                        ? Money(o.EstimatedCost.Value) + " جنيه"
                        : "غير مقدّرة",
                    ActualText = o.ActualCost.HasValue
                        ? Money(o.ActualCost.Value) + " جنيه"
                        : "غير مسجلة",
                    OverdueText =
                        OwnersWorkOrderLogic.IsOverdue(o, today)
                            ? "مفتوح ومتأخر عن موعده"
                            : OwnersWorkOrderLogic.IsOpen(o.Status)
                                ? "مفتوح داخل موعده"
                                : "منتهٍ/مغلق"
                }).ToList();
            WorkOrdersGrid.ItemsSource = rows;
            WorkOrdersEmptyText.Visibility = rows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            MaintenanceSummaryText.Text =
                $"أوامر شغل {summary.TotalCount}: مفتوحة " +
                $"{summary.OpenCount} (متأخرة " +
                $"{summary.OverdueOpenCount}، عاجلة مفتوحة " +
                $"{summary.UrgentOpenCount})، منجزة فأكثر " +
                $"{summary.CompletedOrBeyondCount} بتكلفة " +
                $"تقديرية {Money(summary.EstimatedCostOfCompleted)}" +
                $" وفعلي مسجل {Money(summary.ActualCostOfCompleted)}" +
                $" جنيه، وملغاة {summary.CancelledCount}." +
                (_snapshot != null
                    ? " أوامر محفوظة في حوكمة Plan4."
                    : _demo ? " كلها أوامر تجريبية موسومة." : "");
        }

        // ---------- إجراءات: فعلي محفوظ / تجريبي موسوم ----------
        private bool RequireDemoOrOperational(string action)
        {
            if (_demo || _snapshot != null) return true;
            ActionStatusText.Text =
                $"«{action}» غير متاح في الحالة الفارغة: " +
                "لا يُنشأ رقم من فراغ. حمّل البيانات الفعلية " +
                "أو بدّل إلى التجريبية الموسومة للمعاينة.";
            return false;
        }

        private void RunAction(string action, Action body)
        {
            if (!RequireDemoOrOperational(action)) return;
            try
            {
                body();
                Refresh();
            }
            catch (Exception ex) when (
                ex is OwnersUnionFundException
                    or OwnersGovernanceException
                    or ArgumentException)
            {
                ActionStatusText.Text =
                    $"تعذر «{action}»: {ex.Message}";
            }
        }

        private async Task RunOperationalActionAsync(
            string action, Func<Task<string>> body)
        {
            try
            {
                string message = await body();
                await LoadOperationalAsync();
                ActionStatusText.Text = message;
            }
            catch (Exception ex)
            {
                ActionStatusText.Text =
                    $"تعذر «{action}»: {ex.Message}";
            }
        }

        private void RecordExpenseButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (_snapshot != null && !_demo)
            {
                var fund = SelectedFund(ExpenseFundCombo);
                decimal amount;
                try
                {
                    amount = ParseAmount(ExpenseAmountBox.Text,
                        "مبلغ المصروف");
                }
                catch (Exception ex)
                {
                    ActionStatusText.Text = ex.Message;
                    return;
                }
                string title = ExpenseTitleBox.Text.Trim();
                _ = RunOperationalActionAsync("تسجيل المصروف",
                    async () =>
                {
                    if (fund == OwnersFundKind.Deposit)
                        throw new OwnersUnionFundException(
                            "الوديعة أمانة لا تُصرف مصروفًا — " +
                            "تخرج ردًّا لصاحبها فقط.");
                    if (title.Length == 0)
                        throw new OwnersUnionFundException(
                            "عنوان/سبب المصروف مطلوب.");
                    if (fund == OwnersFundKind.Reserve)
                    {
                        if (_plan4AssociationId is null)
                            throw new OwnersUnionFundException(
                                "طبقة Plan4 غير محملة؛ مصروف " +
                                "الاحتياطي المصنّف محجوب حتى تنجح.");
                        decimal reserveBalance =
                            _plan4FundBalances?.FirstOrDefault(
                                b => b.FundKind
                                    == OwnersFundKind.Reserve)
                                ?.Balance ?? 0m;
                        if (amount > reserveBalance)
                            throw new OwnersUnionFundException(
                                $"رصيد الاحتياطي المصنّف " +
                                $"{Money(reserveBalance)} لا يكفي " +
                                $"لمصروف {Money(amount)}.");
                    }
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    if (_plan4AssociationId != null)
                        await new OwnersSectionMoneyService(context)
                            .RequirePeriodOpenAsync(
                                _plan4AssociationId.Value,
                                DateOnly.FromDateTime(
                                    DateTime.Today));
                    var service = new OwnersUnionService(context);
                    var expense = await service.RecordExpenseAsync(
                        _existingAssociationId!.Value,
                        fund.ArabicName(), title, amount,
                        DateTime.Today, null, null,
                        "من قسم اتحاد الملاك خطة 4 — صندوق "
                        + fund.ArabicName());
                    string classified = string.Empty;
                    if (fund == OwnersFundKind.Reserve)
                    {
                        try
                        {
                            var repository =
                                new OwnersRepository(context);
                            await repository.AddFundExpenseAsync(
                                new Plan4OwnersFundExpense
                                {
                                    AssociationId =
                                        _plan4AssociationId!.Value,
                                    FundKind =
                                        Plan4OwnersFundKind.Reserve,
                                    Amount = amount,
                                    ExpenseDate = DateOnly
                                        .FromDateTime(DateTime.Today),
                                    Title = title,
                                    Reference =
                                        $"existing-expense:{expense.Id}"
                                });
                            await repository.SaveChangesAsync();
                            classified =
                                " وصُنّف على الاحتياطي في Plan4.";
                        }
                        catch (Exception ex)
                        {
                            classified =
                                " تنبيه: سُجل في الاتحاد القائم " +
                                "وتعذّر تصنيفه احتياطيًا في Plan4: "
                                + ex.Message;
                        }
                    }
                    return $"سُجل مصروف فعلي {Money(amount)} جنيه " +
                        $"من {fund.ArabicName()} في جداول الاتحاد " +
                        "القائمة." + classified;
                });
                return;
            }
            RunAction("تسجيل المصروف", () =>
            {
                var fund = SelectedFund(ExpenseFundCombo);
                decimal amount = ParseAmount(ExpenseAmountBox.Text,
                    "مبلغ المصروف");
                var expense = _ledger.RecordExpense(fund, amount,
                    DateTime.Today, ExpenseTitleBox.Text.Trim(),
                    "DEMO-EXP-UI");
                ActionStatusText.Text =
                    $"سُجل مصروف تجريبي {Money(expense.Amount)} جنيه " +
                    $"من {expense.FundName} — في الذاكرة فقط.";
            });
        }

        private void TransferButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (_snapshot != null && !_demo)
            {
                var from = SelectedFund(TransferFromCombo);
                var to = SelectedFund(TransferToCombo);
                decimal amount;
                try
                {
                    amount = ParseAmount(TransferAmountBox.Text,
                        "مبلغ التحويل");
                }
                catch (Exception ex)
                {
                    ActionStatusText.Text = ex.Message;
                    return;
                }
                string reason = TransferReasonBox.Text.Trim();
                _ = RunOperationalActionAsync("تنفيذ التحويل",
                    async () =>
                {
                    if (_plan4AssociationId is null)
                        throw new OwnersUnionFundException(
                            "طبقة Plan4 غير محملة؛ تحويل " +
                            "الصناديق المصنّفة محجوب حتى تنجح.");
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var repository = new OwnersRepository(context);
                    await repository.AddFundTransferAsync(
                        new Plan4OwnersFundTransfer
                        {
                            AssociationId =
                                _plan4AssociationId.Value,
                            FromFundKind =
                                (Plan4OwnersFundKind)from,
                            ToFundKind = (Plan4OwnersFundKind)to,
                            Amount = amount,
                            TransferDate = DateOnly.FromDateTime(
                                DateTime.Today),
                            Reason = reason
                        });
                    await repository.SaveChangesAsync();
                    return $"نُفذ تحويل مصنّف محفوظ في Plan4 " +
                        $"{Money(amount)} جنيه من " +
                        $"{from.ArabicName()} إلى {to.ArabicName()} " +
                        "— تصنيف فوق رصيد الاتحاد القائم، " +
                        "لا مال جديد ولا ازدواج.";
                });
                return;
            }
            RunAction("تنفيذ التحويل", () =>
            {
                var transfer = _ledger.Transfer(
                    SelectedFund(TransferFromCombo),
                    SelectedFund(TransferToCombo),
                    ParseAmount(TransferAmountBox.Text, "مبلغ التحويل"),
                    DateTime.Today, TransferReasonBox.Text.Trim());
                ActionStatusText.Text =
                    $"نُفذ تحويل تجريبي {Money(transfer.Amount)} جنيه " +
                    $"من {transfer.FromFund.ArabicName()} إلى " +
                    $"{transfer.ToFund.ArabicName()} — في الذاكرة فقط.";
            });
        }

        private void IssueReceiptButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (_snapshot != null && !_demo)
            {
                if (_plan4AssociationId is null)
                {
                    ActionStatusText.Text =
                        "طبقة Plan4 غير محملة؛ إصدار الإيصال " +
                        "المرقم محجوب حتى تنجح.";
                    return;
                }
                if (ReceiptUnitCombo.SelectedValue is not string unitKey
                    || !unitKey.StartsWith("U-",
                        StringComparison.Ordinal)
                    || !int.TryParse(unitKey[2..], out int unitId))
                {
                    ActionStatusText.Text =
                        "اختر وحدة لإصدار الإيصال عليها.";
                    return;
                }
                long plan4UnitId = _existingUnitIdByPlan4UnitId
                    .Where(pair => pair.Value == unitId)
                    .Select(pair => pair.Key)
                    .FirstOrDefault();
                if (plan4UnitId == 0)
                {
                    ActionStatusText.Text =
                        "وحدة الإيصال بلا مرآة Plan4 بعد — " +
                        "أعد تحميل البيانات الفعلية.";
                    return;
                }
                decimal amount;
                try
                {
                    amount = ParseAmount(ReceiptAmountBox.Text,
                        "مبلغ الإيصال");
                }
                catch (Exception ex)
                {
                    ActionStatusText.Text = ex.Message;
                    return;
                }
                var advanceFund = SelectedFund(
                    ReceiptAdvanceFundCombo);
                _ = RunOperationalActionAsync("إصدار الإيصال",
                    async () =>
                {
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var service = new OwnersUnionService(context);
                    var charges = await service.ListChargesAsync(
                        _existingAssociationId!.Value);
                    var money = new OwnersSectionMoneyService(
                        context);
                    var plan4UnitIdByExisting =
                        _existingUnitIdByPlan4UnitId
                            .ToDictionary(pair => pair.Value,
                                pair => pair.Key);
                    await money.SyncMirrorClaimsAsync(
                        _plan4AssociationId!.Value, charges,
                        plan4UnitIdByExisting);
                    var result = await money.IssueReceiptAsync(
                        _plan4AssociationId.Value, plan4UnitId,
                        amount,
                        DateOnly.FromDateTime(DateTime.Today),
                        advanceFund, "من قسم خطة 4", null);
                    string allocations = result.Allocations.Count
                            == 0
                        ? "لا مطالبات مفتوحة وقت التحصيل"
                        : string.Join("؛ ", result.Allocations
                            .Select(a =>
                                $"{a.ClaimTitle}: {Money(a.Amount)}"));
                    return $"صدر إيصال مرقم محفوظ " +
                        $"{result.Receipt.Number} بمبلغ " +
                        $"{Money(amount)} جنيه موزعًا أقدم مطالبة " +
                        $"أولًا ({allocations})" +
                        (result.AdvanceAmount > 0m
                            ? $"، وباقيه دفع مقدم " +
                              $"{Money(result.AdvanceAmount)} في " +
                              advanceFund.ArabicName() + "."
                            : ".");
                });
                return;
            }
            RunAction("إصدار الإيصال", () =>
            {
                if (ReceiptUnitCombo.SelectedValue is not string unitId)
                    throw new OwnersUnionFundException(
                        "اختر وحدة لإصدار الإيصال عليها.");
                var receipt = _ledger.IssueReceipt(unitId,
                    ParseAmount(ReceiptAmountBox.Text,
                        "مبلغ الإيصال"),
                    DateTime.Today,
                    SelectedFund(ReceiptAdvanceFundCombo),
                    "تجريبي — في الذاكرة فقط", null);
                ActionStatusText.Text =
                    $"صدر إيصال تجريبي برقم {receipt.Number} بمبلغ " +
                    $"{Money(receipt.Amount)} جنيه ووُزع على أقدم " +
                    "مطالبة أولًا — في الذاكرة فقط.";
            });
        }

        private void ReverseReceiptButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (_snapshot != null && !_demo)
            {
                if (ReceiptsGrid.SelectedItem is not ReceiptRow row)
                {
                    ActionStatusText.Text =
                        "اختر إيصال Plan4 المرقم من الجدول لعكسه.";
                    return;
                }
                string reason = ReverseReasonBox.Text.Trim();
                if (reason.Length == 0)
                {
                    ActionStatusText.Text =
                        "سبب العكس إلزامي مكتوبًا.";
                    return;
                }
                if (!_receiptIdByNumber.TryGetValue(
                        row.Receipt.Number, out long receiptId))
                {
                    // مهمة 57 موجة ثانية: سداد قائم PAY
                    // يُعكس من هنا بسبب مكتوب بلا حذف،
                    // فيُعاد فتح نصيب وحدته ويبقى ظاهرًا
                    // معكوسًا. الخدمة ترفض التكرار والمجلس.
                    if (!row.Receipt.Number.StartsWith(
                            "PAY-", StringComparison.Ordinal)
                        || !int.TryParse(
                            row.Receipt.Number[4..],
                            out int paymentId))
                    {
                        ActionStatusText.Text =
                            "المحدد ليس إيصال Plan4 ولا سدادًا " +
                            "قائمًا PAY-… قابلًا للعكس.";
                        return;
                    }
                    if (row.Receipt.IsReversed)
                    {
                        ActionStatusText.Text =
                            $"السداد {row.Receipt.Number} " +
                            "معكوس أصلًا فلا يُعكس ثانية.";
                        return;
                    }
                    _ = RunOperationalActionAsync(
                        "عكس سداد قائم", async () =>
                    {
                        using var context =
                            AppDbContextFactory.Default
                                .CreateDbContext();
                        var service =
                            new OwnersUnionService(context);
                        var reversed = await service
                            .ReversePaymentAsync(
                                paymentId, reason);
                        return $"عُكس السداد القائم " +
                            $"PAY-{reversed.Id} بمبلغ " +
                            $"{Money(reversed.Amount)} جنيه " +
                            "بسبب موثق بلا حذف، وأُعيد فتح " +
                            "نصيب الوحدة بمقداره.";
                    });
                    return;
                }
                _ = RunOperationalActionAsync("عكس الإيصال",
                    async () =>
                {
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var money = new OwnersSectionMoneyService(
                        context);
                    var reversed = await money.ReverseReceiptAsync(
                        receiptId,
                        DateOnly.FromDateTime(DateTime.Today),
                        reason);
                    return $"عُكس الإيصال {reversed.Number} " +
                        $"برقم عكس {reversed.ReversalNumber} " +
                        "وأُعيد فتح مطالباته — محفوظ في Plan4 " +
                        "ولا يُعاد رقم الإيصال أبدًا.";
                });
                return;
            }
            RunAction("عكس الإيصال", () =>
            {
                if (ReceiptsGrid.SelectedItem is not ReceiptRow row)
                    throw new OwnersUnionFundException(
                        "اختر إيصالًا من الجدول لعكسه.");
                var reversal = _ledger.ReverseReceipt(
                    row.Receipt.Number, DateTime.Today,
                    ReverseReasonBox.Text.Trim());
                ActionStatusText.Text =
                    $"عُكس الإيصال {reversal.OriginalNumber} برقم " +
                    $"عكس {reversal.ReversalNumber} وأُعيد فتح " +
                    "مطالباته — في الذاكرة فقط.";
            });
        }

        private void ApplyAdvanceButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("تطبيق الدفع المقدم"))
                return;
            if (ReceiptsGrid.SelectedItem is not ReceiptRow row
                || !_receiptIdByNumber.TryGetValue(
                    row.Receipt.Number, out long receiptId))
            {
                ActionStatusText.Text =
                    "اختر إيصال Plan4 عليه دفع مقدم متبقٍ.";
                return;
            }
            _ = RunOperationalActionAsync("تطبيق الدفع المقدم",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var service = new OwnersUnionService(context);
                var charges = await service.ListChargesAsync(
                    _existingAssociationId!.Value);
                var money = new OwnersSectionMoneyService(context);
                await money.SyncMirrorClaimsAsync(
                    _plan4AssociationId!.Value, charges,
                    _existingUnitIdByPlan4UnitId
                        .ToDictionary(pair => pair.Value,
                            pair => pair.Key));
                var (applied, claimTitle) =
                    await money.ApplyAdvanceAsync(receiptId,
                        DateOnly.FromDateTime(DateTime.Today));
                return $"طُبق دفع مقدم {Money(applied)} جنيه " +
                    $"من الإيصال {row.Receipt.Number} على " +
                    $"«{claimTitle}» — محفوظ.";
            });
        }

        private void RefundAdvanceButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("رد الدفع المقدم"))
                return;
            if (ReceiptsGrid.SelectedItem is not ReceiptRow row
                || !_receiptIdByNumber.TryGetValue(
                    row.Receipt.Number, out long receiptId))
            {
                ActionStatusText.Text =
                    "اختر إيصال Plan4 عليه دفع مقدم متبقٍ لرده.";
                return;
            }
            decimal amount;
            try
            {
                amount = ParseAmount(ReceiptAmountBox.Text,
                    "مبلغ رد الدفع المقدم");
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
                return;
            }
            string reason = ReverseReasonBox.Text.Trim();
            if (reason.Length == 0)
            {
                ActionStatusText.Text =
                    "سبب رد الدفع المقدم إلزامي (خانة السبب).";
                return;
            }
            _ = RunOperationalActionAsync("رد الدفع المقدم",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var money = new OwnersSectionMoneyService(context);
                await money.RefundAdvanceAsync(receiptId, amount,
                    DateOnly.FromDateTime(DateTime.Today), reason);
                return $"رُد دفع مقدم {Money(amount)} جنيه من " +
                    $"الإيصال {row.Receipt.Number} لصاحبه — محفوظ.";
            });
        }

        private bool RequireOperationalPlan4(string action)
        {
            // عضو المجلس عرض اتحاده المرتبط فقط في
            // الواجهة أيضًا؛ الخدمة تفرضه ولو تجاوزها أحد.
            if (OwnersBoardAccess.IsBoardMember)
            {
                ActionStatusText.Text =
                    "عضو مجلس الاتحاد للعرض فقط داخل اتحاده " +
                    "المرتبط؛ إجراءات الكتابة والاعتماد للمكتب.";
                return false;
            }
            if (_snapshot != null && !_demo
                && _plan4AssociationId != null
                && _existingAssociationId != null)
                return true;
            ActionStatusText.Text =
                $"«{action}» إجراء فعلي محفوظ في Plan4: حمّل " +
                "البيانات الفعلية أولًا حتى تنجح طبقة Plan4.";
            return false;
        }


        // ---------- مهمتا 59/60: أصول وجسر وظلي ----------

        private void RefreshAssets()
        {
            var rows = _assets.Select(a => new AssetRow
            {
                AssetId = a.Id,
                AssetCode = a.Code,
                AssetTitle = a.Name,
                CategoryText = a.Category ?? "—",
                LocationText = a.Location ?? "—",
                AssetStatusText =
                    a.Status == Plan4OwnersAssetStatus.Retired
                        ? $"متقاعد {a.RetiredOn:yyyy-MM-dd}"
                        : "عامل",
                LinkedPlansText =
                    $"{_linkedPlanCountByAssetId.GetValueOrDefault(a.Id)} خطة"
            }).ToList();
            AssetsGrid.ItemsSource = rows;
            AssetsEmptyText.Visibility = rows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            AssetsSummaryText.Text =
                $"أصول مشتركة مسجلة {rows.Count} منها عامل " +
                $"{_assets.Count(a => a.Status == Plan4OwnersAssetStatus.Active)}؛ " +
                "خطة الصيانة ترتبط بأصل مسجل من الاتحاد نفسه، " +
                "والمتقاعد لا يقبل خطة جديدة. اجتماعات " +
                $"{_meetings.Count} وأوامر صيانة {_workOrders.Count} " +
                "في القسم نفسه.";
            var choices = _assets
                .Where(a => a.Status
                    == Plan4OwnersAssetStatus.Active)
                .Select(a => new AssetChoice(
                    a.Id, $"{a.Code} — {a.Name}"))
                .ToList();
            PlanAssetCombo.ItemsSource = choices;
            BridgesSummaryText.Text = _bridges.Count == 0
                ? "لا جسر أتعاب إدارة مسجل بعد — أول عبور " +
                  "باعتماد مسؤول/مدير من هنا حصرًا."
                : "جسور أتعاب إدارة مسجلة: " + string.Join("؛ ",
                    _bridges.Select(b =>
                        $"{b.PeriodKey} " +
                        $"{((OwnersFundKind)b.FundKind).ArabicName()} " +
                        $"{Money(b.Amount)} جنيه ({b.ShadowEntryId})"));
        }

        private void CreateAssetButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("تسجيل أصل مشترك"))
                return;
            string code = AssetCodeBox.Text.Trim();
            string name = AssetNameBox.Text.Trim();
            string? category =
                string.IsNullOrWhiteSpace(AssetCategoryBox.Text)
                    ? null : AssetCategoryBox.Text.Trim();
            string? location =
                string.IsNullOrWhiteSpace(AssetLocationBox.Text)
                    ? null : AssetLocationBox.Text.Trim();
            _ = RunOperationalActionAsync("تسجيل أصل مشترك",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var governance =
                    new OwnersSectionGovernanceShadowService(
                        context);
                var asset = await governance.AddAssetAsync(
                    _plan4AssociationId!.Value, code, name,
                    category, location);
                return $"سُجل أصل مشترك {asset.Code} — " +
                    $"{asset.Name} في قسم الاتحاد، وخطط " +
                    "الصيانة ترتبط به من قائمة الأصل المسجل.";
            });
        }

        private void RetireAssetButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("تقاعد أصل مشترك"))
                return;
            if (AssetsGrid.SelectedItem is not AssetRow row)
            {
                ActionStatusText.Text =
                    "اختر أصلًا مشتركًا من الجدول أولًا.";
                return;
            }
            _ = RunOperationalActionAsync("تقاعد أصل مشترك",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var governance =
                    new OwnersSectionGovernanceShadowService(
                        context);
                var asset = await governance.RetireAssetAsync(
                    row.AssetId,
                    "تقاعد من قسم الاتحاد بقرار تشغيلي مسجل",
                    DateOnly.FromDateTime(DateTime.Today));
                return $"تقاعد الأصل {asset.Code} — " +
                    $"{asset.Name}؛ تاريخه وخططه القديمة باقية " +
                    "ولا خطة جديدة عليه.";
            });
        }

        private void RecordManagementFeeBridgeButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4(
                    "جسر أتعاب الإدارة"))
                return;
            var fund = SelectedFund(BridgeFundCombo);
            decimal amount;
            try
            {
                amount = ParseAmount(BridgeAmountBox.Text,
                    "مبلغ أتعاب الإدارة");
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
                return;
            }
            string period = BridgePeriodBox.Text.Trim();
            _ = RunOperationalActionAsync(
                "جسر أتعاب الإدارة", async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var governance =
                    new OwnersSectionGovernanceShadowService(
                        context);
                var result = await governance
                    .RecordManagementFeeBridgeAsync(
                        _plan4AssociationId!.Value, fund, period,
                        amount,
                        DateOnly.FromDateTime(DateTime.Today));
                return $"عبرت أتعاب إدارة {Money(amount)} جنيه " +
                    $"من {fund.ArabicName()} لفترة {period} إلى " +
                    $"إيراد المكتب بقيد ظلي " +
                    $"{result.ShadowEntry.Id} بأبعاد اتحاد×صندوق؛ " +
                    "جسر وحيد لا يتكرر للفترة نفسها.";
            });
        }

        private void BuildOwnersShadowButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4(
                    "بناء القيود الظلية للصندوق"))
                return;
            var fund = SelectedFund(BridgeFundCombo);
            _ = RunOperationalActionAsync(
                "بناء القيود الظلية للصندوق", async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var governance =
                    new OwnersSectionGovernanceShadowService(
                        context);
                var today = DateOnly.FromDateTime(
                    DateTime.Today);
                var entries = await governance
                    .BuildFundShadowEntriesAsync(
                        _plan4AssociationId!.Value, fund,
                        new DateOnly(today.Year, 1, 1), today);
                decimal debit = entries.Sum(en => en.TotalDebit);
                decimal credit = entries.Sum(
                    en => en.TotalCredit);
                ShadowSummaryText.Text =
                    $"قيود ظلية مسودة {entries.Count} لصندوق " +
                    $"{fund.ArabicName()} من أول السنة: مدين " +
                    $"{Money(debit)} = دائن {Money(credit)}، " +
                    "وكل سطر بأبعاد اتحاد×صندوق. مسودة ظلية " +
                    "لا ترحيل رسمي ولا مساس بخزينة المكتب.";
                return ShadowSummaryText.Text;
            });
        }

        private void CreateWorkOrderButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (PlansGrid.SelectedItem is not PlanRow row)
            {
                ActionStatusText.Text =
                    "اختر خطة صيانة من الجدول أولًا.";
                return;
            }
            if (!row.Plan.IsActive)
            {
                ActionStatusText.Text =
                    "الخطة المحددة غير مفعّلة، فلا يُنشأ منها " +
                    "أمر شغل.";
                return;
            }
            var occurrence = PreventiveMaintenanceLogic.Evaluate(
                row.Plan, DateOnly.FromDateTime(DateTime.Today));
            int newId = _workOrders.Count == 0
                ? 1 : _workOrders.Max(o => o.Id) + 1;
            var order = OwnersWorkOrderLogic.DraftFromMaintenance(
                newId, row.Plan, occurrence, DateTime.Now,
                occurrence.Status == MaintenanceDueStatus.Overdue
                    ? WorkOrderPriority.High
                    : WorkOrderPriority.Normal);
            if (_snapshot != null && !_demo)
            {
                _ = RunOperationalActionAsync(
                    "إنشاء أمر شغل من خطة", async () =>
                {
                    if (_plan4AssociationId is null)
                        throw new OwnersGovernanceException(
                            "طبقة Plan4 غير محملة؛ حفظ أمر " +
                            "الشغل محجوب حتى تنجح.");
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var repository = new OwnersRepository(context);
                    var saved = await repository.AddWorkOrderAsync(
                        new Plan4OwnersWorkOrder
                        {
                            AssociationId =
                                _plan4AssociationId.Value,
                            Title = order.Title,
                            Description = order.Description,
                            Source = (Plan4OwnersWorkOrderSource)
                                order.Source,
                            SourceReferenceId = row.Plan.Id,
                            Priority =
                                (Plan4OwnersWorkOrderPriority)
                                    order.Priority,
                            Status = (Plan4OwnersWorkOrderStatus)
                                order.Status,
                            CreatedAtUtc = order.CreatedAt
                                .ToUniversalTime(),
                            DueAtUtc = order.DueAt?
                                .ToUniversalTime(),
                            AssignedTo = order.AssignedTo,
                            EstimatedCost = order.EstimatedCost
                        });
                    await repository.SaveChangesAsync();
                    OwnersTabs.SelectedIndex = 5;
                    return $"أُنشئ أمر شغل محفوظ في حوكمة Plan4 " +
                        $"برقم {saved.Id}: {saved.Title} — " +
                        "ويظهر في تبويب الصيانة.";
                });
                return;
            }
            RunAction("إنشاء أمر شغل من خطة", () =>
            {
                _workOrders.Add(order);
                ActionStatusText.Text =
                    $"أُنشئ أمر شغل تجريبي رقم {order.Id}: " +
                    $"{order.Title} — في الذاكرة فقط، ويظهر في " +
                    "تبويب الصيانة.";
                OwnersTabs.SelectedIndex = 5;
            });
        }

        private void CreatePlanButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (!RequireDemoOrOperational("إضافة خطة صيانة"))
                return;
            string asset = PlanAssetBox.Text.Trim();
            string task = PlanTaskBox.Text.Trim();
            if (asset.Length == 0 || task.Length == 0
                || !int.TryParse(PlanIntervalBox.Text.Trim(),
                    out int interval) || interval < 1
                || PlanAnchorPicker.SelectedDate is not { } anchor)
            {
                ActionStatusText.Text =
                    "خطة الصيانة تتطلب أصلًا ومهمة وفاصلًا " +
                    "صحيحًا من 1 وتاريخ إرساء.";
                return;
            }
            var unit = (MaintenanceFrequencyUnit)
                Math.Max(0, PlanUnitCombo.SelectedIndex);
            decimal? cost = null;
            if (!string.IsNullOrWhiteSpace(PlanCostBox.Text))
            {
                try
                {
                    cost = ParseAmount(PlanCostBox.Text,
                        "التكلفة التقديرية");
                }
                catch (Exception ex)
                {
                    ActionStatusText.Text = ex.Message;
                    return;
                }
            }
            string? responsible =
                string.IsNullOrWhiteSpace(PlanResponsibleBox.Text)
                    ? null : PlanResponsibleBox.Text.Trim();
            if (_snapshot != null && !_demo)
            {
                _ = RunOperationalActionAsync("إضافة خطة صيانة",
                    async () =>
                {
                    if (_plan4AssociationId is null)
                        throw new OwnersGovernanceException(
                            "طبقة Plan4 غير محملة؛ حفظ الخطة " +
                            "محجوب حتى تنجح.");
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var plan = new Plan4OwnersMaintenancePlan
                            {
                                AssociationId =
                                    _plan4AssociationId.Value,
                                AssetName = asset,
                                TaskTitle = task,
                                FrequencyUnit =
                                    (Plan4OwnersMaintenanceFrequencyUnit)
                                        unit,
                                IntervalCount = interval,
                                AnchorDate = DateOnly.FromDateTime(
                                    anchor),
                                Policy =
                                    Plan4OwnersMaintenanceReschedulePolicy
                                        .FixedSchedule,
                                GraceDays = 0,
                                LeadAlertDays = 7,
                                EstimatedCost = cost,
                                ResponsibleName = responsible,
                                IsActive = true
                            };
                    Plan4OwnersMaintenancePlan saved;
                    if (PlanAssetCombo.SelectedItem
                        is AssetChoice choice)
                    {
                        var governance =
                            new OwnersSectionGovernanceShadowService(
                                context);
                        saved = await governance
                            .AddMaintenancePlanForAssetAsync(
                                choice.Id, plan);
                    }
                    else
                    {
                        var repository =
                            new OwnersRepository(context);
                        saved = await repository
                            .AddMaintenancePlanAsync(plan);
                        await repository.SaveChangesAsync();
                    }
                    return $"حُفظت خطة صيانة وقائية في حوكمة " +
                        $"Plan4 برقم {saved.Id}: {asset} — {task}.";
                });
                return;
            }
            RunAction("إضافة خطة صيانة", () =>
            {
                int newId = _plans.Count == 0
                    ? 1 : _plans.Max(p => p.Id) + 1;
                _plans = _plans.Concat(new[]
                {
                    new PreventiveMaintenancePlan(
                        newId, DemoAssociationId, asset, task,
                        unit, interval,
                        DateOnly.FromDateTime(anchor),
                        MaintenanceReschedulePolicy.FixedSchedule,
                        0, 7, cost, responsible, true)
                }).ToList();
                ActionStatusText.Text =
                    $"أُضيفت خطة صيانة تجريبية: {asset} — {task} " +
                    "— في الذاكرة فقط.";
            });
        }

        private void CreateMeetingButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (!RequireDemoOrOperational("إضافة اجتماع"))
                return;
            string title = MeetingTitleBox.Text.Trim();
            if (title.Length == 0
                || MeetingDatePicker.SelectedDate is not { } date)
            {
                ActionStatusText.Text =
                    "الاجتماع يتطلب عنوانًا وموعدًا.";
                return;
            }
            var agenda = MeetingAgendaBox.Text
                .Split(new[] { '؛', ';', '\n' },
                    StringSplitOptions.RemoveEmptyEntries)
                .Select(item => item.Trim())
                .Where(item => item.Length > 0)
                .ToList();
            var scheduled = date.Date.AddHours(19);
            if (_snapshot != null && !_demo)
            {
                _ = RunOperationalActionAsync("إضافة اجتماع",
                    async () =>
                {
                    if (_plan4AssociationId is null)
                        throw new OwnersGovernanceException(
                            "طبقة Plan4 غير محملة؛ حفظ " +
                            "الاجتماع محجوب حتى تنجح.");
                    using var context = AppDbContextFactory
                        .Default.CreateDbContext();
                    var governance =
                        new OwnersSectionGovernanceShadowService(
                            context);
                    var saved = await governance
                        .CreateMeetingAsync(
                        new Plan4OwnersMeeting
                        {
                            AssociationId =
                                _plan4AssociationId.Value,
                            Title = title,
                            Kind = Plan4OwnersMeetingKind.Ordinary,
                            CallNumber = 1,
                            ScheduledAtUtc =
                                scheduled.ToUniversalTime(),
                            NoticeSentOn = DateOnly.FromDateTime(
                                DateTime.Today),
                            Status =
                                Plan4OwnersMeetingStatus.NoticeSent
                        },
                        agenda.Select((item, index) =>
                            new Plan4OwnersMeetingAgendaItem
                            {
                                SortOrder = index + 1,
                                ItemText = item
                            }).ToList());
                    return $"حُفظ اجتماع في حوكمة Plan4 برقم " +
                        $"{saved.Id}: {title} بتاريخ " +
                        $"{scheduled:yyyy-MM-dd} وأُرسل إخطاره " +
                        "اليوم بحسب التسجيل.";
                });
                return;
            }
            RunAction("إضافة اجتماع", () =>
            {
                int newId = _meetings.Count == 0
                    ? 1 : _meetings.Max(m => m.Id) + 1;
                _meetings = _meetings.Concat(new[]
                {
                    new OwnersMeeting(newId, DemoAssociationId,
                        title, OwnersMeetingKind.Ordinary, 1,
                        scheduled,
                        DateOnly.FromDateTime(DateTime.Today),
                        agenda, OwnersMeetingStatus.NoticeSent)
                }).ToList();
                ActionStatusText.Text =
                    $"أُضيف اجتماع تجريبي: {title} — في الذاكرة فقط.";
            });
        }


        private string ResolutionNumberText(int resolutionId) =>
            _resolutionNumberById.TryGetValue(
                resolutionId, out int number) && number > 0
                ? number.ToString(CultureInfo.InvariantCulture)
                : "قبل الترقيم";

        private long SelectedGovernanceUnitId() =>
            GovernanceUnitCombo.SelectedItem
                is Plan4UnitChoice choice
                ? choice.Plan4UnitId
                : throw new OwnersUnionFundException(
                    "اختر الوحدة من قائمة الحوكمة أولًا.");

        private long SelectedMeetingId() =>
            MeetingsGrid.SelectedItem is MeetingRow row
                ? row.MeetingId
                : throw new OwnersUnionFundException(
                    "اختر الاجتماع من جدوله أولًا.");

        private long? SelectedProxyId() =>
            GovernanceProxyCombo.SelectedItem
                is ProxyChoice choice ? choice.Id : null;

        private void CreateProxyButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("تسجيل توكيل"))
                return;
            string holder = ProxyHolderBox.Text.Trim();
            string document = ProxyDocumentBox.Text.Trim();
            long unitId;
            try { unitId = SelectedGovernanceUnitId(); }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
                return;
            }
            _ = RunOperationalActionAsync("تسجيل توكيل",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var today = DateOnly.FromDateTime(DateTime.Today);
                var saved = await new
                    OwnersSectionGovernanceShadowService(context)
                    .AddProxyAsync(new Plan4OwnersProxyGrant
                    {
                        GrantorUnitId = unitId,
                        HolderKey = holder,
                        HolderName = holder,
                        IssuedOn = today,
                        ValidFrom = today,
                        DocumentReference = document.Length == 0
                            ? null : document
                    });
                return $"سُجل توكيل محفوظ برقم {saved.Id} " +
                    $"لـ{holder} عن الوحدة المختارة.";
            });
        }

        private void RecordAttendanceButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("تسجيل حضور"))
                return;
            long meetingId, unitId;
            try
            {
                meetingId = SelectedMeetingId();
                unitId = SelectedGovernanceUnitId();
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
                return;
            }
            var mode = (Plan4OwnersAttendanceMode)
                Math.Max(0, AttendanceModeCombo.SelectedIndex);
            long? proxyId = mode
                == Plan4OwnersAttendanceMode.ByProxy
                ? SelectedProxyId() : null;
            _ = RunOperationalActionAsync("تسجيل حضور",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                await new OwnersSectionGovernanceShadowService(
                        context)
                    .RecordAttendanceAsync(
                        new Plan4OwnersMeetingAttendance
                        {
                            MeetingId = meetingId,
                            UnitId = unitId,
                            Mode = mode,
                            ProxyId = proxyId
                        });
                return "سُجل حضور الوحدة في الاجتماع المحدد " +
                    "وحُفظ في حوكمة Plan4.";
            });
        }

        private void CreateResolutionButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("إضافة قرار مرقم"))
                return;
            long meetingId;
            decimal fraction;
            try
            {
                meetingId = SelectedMeetingId();
                fraction = ParseAmount(
                    ResolutionFractionBox.Text,
                    "نسبة إقرار القرار") / 100m;
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
                return;
            }
            string title = ResolutionTitleBox.Text.Trim();
            string text = ResolutionTextBox.Text.Trim();
            _ = RunOperationalActionAsync("إضافة قرار مرقم",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var saved = await new
                    OwnersSectionGovernanceShadowService(context)
                    .AddResolutionAsync(new Plan4OwnersResolution
                    {
                        MeetingId = meetingId,
                        Title = title,
                        ResolutionText = text,
                        RequiredFraction = fraction,
                        Denominator =
                            Plan4OwnersResolutionDenominator
                                .Represented,
                        Comparison =
                            Plan4OwnersThresholdComparison
                                .StrictlyGreater,
                        Status =
                            Plan4OwnersResolutionStatus.Proposed
                    });
                return $"أُضيف قرار محفوظ برقم " +
                    $"{saved.ResolutionNumber} داخل الاتحاد: " +
                    $"{saved.Title}.";
            });
        }

        private void RecordBallotButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("تسجيل صوت"))
                return;
            if (ResolutionsGrid.SelectedItem
                is not ResolutionRow row)
            {
                ActionStatusText.Text =
                    "اختر القرار من جدوله أولًا.";
                return;
            }
            long unitId;
            try { unitId = SelectedGovernanceUnitId(); }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
                return;
            }
            var choice = (Plan4OwnersBallotChoice)
                Math.Max(0, BallotChoiceCombo.SelectedIndex);
            long? proxyId = AttendanceModeCombo.SelectedIndex == 1
                ? SelectedProxyId() : null;
            long resolutionId = row.ResolutionId;
            _ = RunOperationalActionAsync("تسجيل صوت",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                await new OwnersSectionGovernanceShadowService(
                        context)
                    .RecordBallotAsync(
                        new Plan4OwnersResolutionBallot
                        {
                            ResolutionId = resolutionId,
                            UnitId = unitId,
                            Choice = choice,
                            ProxyId = proxyId
                        });
                return "سُجل صوت الوحدة على القرار المحدد " +
                    "وحُفظ في حوكمة Plan4.";
            });
        }

        private void RecordMinutesButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("حفظ محضر اجتماع"))
                return;
            long meetingId;
            try { meetingId = SelectedMeetingId(); }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
                return;
            }
            string minutes = MinutesTextBox.Text.Trim();
            string chair = MinutesChairBox.Text.Trim();
            string secretary = MinutesSecretaryBox.Text.Trim();
            _ = RunOperationalActionAsync("حفظ محضر اجتماع",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var saved = await new
                    OwnersSectionGovernanceShadowService(context)
                    .RecordMinutesAsync(meetingId, minutes,
                        chair.Length == 0 ? null : chair,
                        secretary.Length == 0 ? null : secretary,
                        DateTime.UtcNow);
                return $"حُفظ محضر «{saved.Title}» وصار " +
                    "الاجتماع منعقدًا في حوكمة Plan4.";
            });
        }

        private void AdvanceWorkOrderButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (!RequireOperationalPlan4("تقديم أمر شغل"))
                return;
            if (WorkOrdersGrid.SelectedItem
                is not WorkOrderRow row)
            {
                ActionStatusText.Text =
                    "اختر أمر الشغل من جدوله أولًا.";
                return;
            }
            var target = (Plan4OwnersWorkOrderStatus)
                (Math.Max(0,
                    WorkOrderTargetCombo.SelectedIndex) + 1);
            string actor = WorkOrderActorBox.Text.Trim();
            string note = WorkOrderNoteBox.Text.Trim();
            decimal? actualCost = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(
                        WorkOrderActualCostBox.Text))
                    actualCost = ParseAmount(
                        WorkOrderActualCostBox.Text,
                        "التكلفة الفعلية لأمر الشغل");
            }
            catch (Exception ex)
            {
                ActionStatusText.Text = ex.Message;
                return;
            }
            long workOrderId = row.Id;
            _ = RunOperationalActionAsync("تقديم أمر شغل",
                async () =>
            {
                using var context = AppDbContextFactory
                    .Default.CreateDbContext();
                var saved = await new
                    OwnersSectionGovernanceShadowService(context)
                    .AdvanceWorkOrderAsync(workOrderId, target,
                        assignedTo: actor.Length == 0
                            ? null : actor,
                        completedBy: actor.Length == 0
                            ? null : actor,
                        completionNote: note.Length == 0
                            ? null : note,
                        actualCost: actualCost,
                        verifiedBy: actor.Length == 0
                            ? null : actor);
                return $"أمر الشغل {saved.Id} صار «" +
                    OwnersWorkOrderLogic.StatusText(
                        (WorkOrderStatus)saved.Status)
                    + "» وحُفظ في حوكمة Plan4.";
            });
        }

        // ---------- مهمة 57: سياسة وتقسيط ----------

        private static int? ParseOptionalDays(
            string text, string label)
        {
            string cleaned = (text ?? string.Empty).Trim();
            if (cleaned.Length == 0) return null;
            if (!int.TryParse(cleaned, out int days) || days < 0)
                throw new OwnersUnionFundException(
                    $"{label} يجب أن يكون عدد أيام غير سالب " +
                    "أو فارغًا لغير المعرّف.");
            return days;
        }

        private static int ParseDays(string text, string label) =>
            ParseOptionalDays(text, label)
            ?? throw new OwnersUnionFundException(
                label + " مطلوب بعدد أيام.");
    }
}
