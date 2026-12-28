using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.InventoryAndPartners;
using SimpleAccountingAppNew.Services.OfficeOperations;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Procurement;
using SimpleAccountingAppNew.Services.Plan4.Reconciliation;

namespace SimpleAccountingAppNew.Views.Plan4
{
    /// <summary>
    /// خطة 4 — مهمة 72: سلسلة المشتريات والمخزون وتسوية
    /// البنك المحفوظة من صفحة الرقابة المالية. حالة السلسلة
    /// (طلب/أمر/استلام/فاتورة/دفع/دفتر مخزون/لقطات بنك)
    /// تُحفظ دائمًا في AppMetaEntries عبر Plan4MetaJsonStore
    /// وتُعاد إعادة التحقق منها عند كل تحميل؛ الفاسدة تُرفض
    /// بأسبابها ولا تُستبدل بفارغة. زر اللقطة يلتقط تسوية
    /// نطاق البنك الحالي ببصمتها ويحفظها في السلسلة،
    /// وتكرار نفس النطاق والفترة مرفوض بلا ازدواج.
    /// موجة 2 خطة 4 (40): تبويب «المخزن والمشتريات» سطح
    /// المخزن المحفوظ لهذه السلسلة نفسها: أرصدة مخزن×صنف
    /// وحركات الدفتر من المحفوظ، وصرف بمتوسط التكلفة يُحفظ
    /// فورًا فيها. موجة 2 (69-75): إدخال خطوات
    /// الطلب/الأمر/الاستلام/الفاتورة/الدفع كاملة من
    /// التبويب نفسه بمدخلات صريحة، وكل خطوة ناجحة
    /// تُحفظ فورًا في السلسلة نفسها.
    /// </summary>
    public partial class FinanceControlContent
    {
        private const string ProcurementSectionName =
            "procurement-chain";

        private ProcurementChain LoadProcurementChain(
            out string? error)
        {
            error = null;
            using var db = AppDbContextFactory.Default
                .CreateDbContext();
            var payload = Plan4MetaJsonStore.Load(
                db, ProcurementSectionName);
            if (string.IsNullOrWhiteSpace(payload))
                return new ProcurementChain();
            if (ProcurementChain.TryDeserializeState(
                    payload, out var chain, out var errors)
                && chain != null)
                return chain;
            error = string.Join(" ", errors);
            return new ProcurementChain();
        }

        private void SaveProcurementChain(ProcurementChain chain)
        {
            using var db = AppDbContextFactory.Default
                .CreateDbContext();
            Plan4MetaJsonStore.Save(
                db, ProcurementSectionName,
                chain.SerializeState());
        }

        private void ProcurementSummary_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var chain = LoadProcurementChain(out var error);
                if (error != null)
                {
                    SetStatus(
                        "حالة سلسلة المشتريات المحفوظة مرفوضة: "
                        + error);
                    return;
                }
                var outstanding = chain.Invoices
                    .Sum(invoice => chain.Outstanding(invoice.Id));
                SetStatus(
                    "سلسلة المشتريات المحفوظة دائمًا: "
                    + chain.Requisitions.Count + " طلب، "
                    + chain.Orders.Count + " أمر، "
                    + chain.Receipts.Count + " استلام، "
                    + chain.Invoices.Count + " فاتورة مورد، "
                    + chain.Payments.Count + " دفعة، "
                    + chain.InventoryLedger.Count
                    + " حركة دفتر مخزون، "
                    + chain.BankReconciliations.Count
                    + " لقطة تسوية بنك. المتبقي على فواتير "
                    + "الموردين " + Money(outstanding) + " جنيه.");
            }
            catch (Exception ex)
            {
                SetStatus(
                    "تعذر عرض سلسلة المشتريات: " + ex.Message);
            }
        }

        private void SaveBankSnapshot_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var bankScope = _scopes.Values.FirstOrDefault(
                    s => s.Scope.Kind
                        == ReconciliationScopeKind.Bank);
                if (bankScope == null)
                {
                    SetStatus(
                        "لا نطاق بنك محفوظ بعد؛ احفظ إعداد نطاق "
                        + "البنك وحركاته أولًا ثم التقط لقطته.");
                    return;
                }
                var from = SelectedDate(
                    ReconFromPicker, "بداية فترة التسوية");
                var to = SelectedDate(
                    ReconToPicker, "نهاية فترة التسوية");
                var options = new ReconciliationOptions(
                    ParseTolerance(
                        BankToleranceBox.Text,
                        "سماح تاريخ البنك"),
                    ParseTolerance(
                        TreasuryToleranceBox.Text,
                        "سماح تاريخ الخزينة"),
                    ParseTolerance(
                        CustodyToleranceBox.Text,
                        "سماح تاريخ العهدة"));
                var request = new ScopeReconciliationRequest(
                    bankScope.Scope, from, to,
                    bankScope.Ledger.ToList(),
                    bankScope.External.ToList(),
                    bankScope.ExternalEvidencePresent,
                    bankScope.OpeningBalance,
                    bankScope.DeclaredClosingBalance,
                    bankScope.EmptyPeriodConfirmed,
                    bankScope.Manual.ToList());
                var snapshotId = "BANK-"
                    + bankScope.Scope.ScopeId.Trim()
                    + "-" + from.ToString("yyyyMMdd")
                    + "-" + to.ToString("yyyyMMdd");
                var snapshot = ProcurementChain
                    .CaptureBankReconciliation(
                        snapshotId,
                        CurrentUser.LoggedInUser?.Username
                            ?? "مستخدم البرنامج",
                        DateTime.UtcNow, request, options);
                var chain = LoadProcurementChain(out var error);
                if (error != null)
                {
                    SetStatus(
                        "لم تُحفظ اللقطة؛ حالة السلسلة المحفوظة "
                        + "مرفوضة: " + error);
                    return;
                }
                var validation =
                    chain.SaveBankReconciliation(snapshot);
                if (!validation.IsValid)
                {
                    SetStatus(
                        "لم تُحفظ لقطة تسوية البنك: "
                        + string.Join(" ", validation.Errors));
                    return;
                }
                SaveProcurementChain(chain);
                ShowProcurementDocuments(chain);
                SetStatus(
                    "حُفظت لقطة تسوية بنك «" + snapshotId
                    + "» دائمًا في سلسلة المشتريات ببصمة "
                    + "مدخلاتها؛ "
                    + (snapshot.IsReconciled
                        ? "النطاق مُسوَّى."
                        : "النطاق غير مُسوَّى بعد وفرقه "
                          + Money(snapshot.Difference) + "."));
            }
            catch (Exception ex)
            {
                SetStatus(
                    "تعذر حفظ لقطة تسوية البنك: " + ex.Message);
            }
        }

        // ---------- سطح المخزن المحفوظ (40 ← مهمة 72) ----------

        private sealed record WarehousePositionRow(
            string WarehouseCode, string ItemCode,
            string QuantityText, string AverageCostText,
            string ValueText);

        private sealed record WarehouseLedgerRow(
            string Id, string DateText, string WarehouseCode,
            string ItemCode, string KindText,
            string QuantityText, string UnitCostText,
            string MovementValueText,
            string BalanceQuantityText, string BalanceValueText,
            string SourceDocumentRef);

        private static string StockKindArabic(
            StockMovementKind kind) => kind switch
            {
                StockMovementKind.Opening => "رصيد افتتاحي",
                StockMovementKind.Receipt => "وارد",
                StockMovementKind.Issue => "صرف",
                StockMovementKind.TransferOut => "تحويل صادر",
                StockMovementKind.TransferIn => "تحويل وارد",
                StockMovementKind.AdjustmentIncrease =>
                    "تسوية زيادة",
                StockMovementKind.AdjustmentDecrease =>
                    "تسوية نقص",
                _ => kind.ToString(),
            };

        /// <summary>
        /// عرض أرصدة وحركات المخزن من سلسلة مهمة 72
        /// المحفوظة؛ الفاسدة تُرفض بأسبابها ولا تُعرض
        /// فارغة كأنها سليمة.
        /// </summary>
        private void RefreshWarehouse_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                WarehouseIssueDatePicker.SelectedDate ??=
                    DateTime.Today;
                var chain = LoadProcurementChain(out var error);
                if (error != null)
                {
                    WarehouseSummaryText.Text =
                        "حالة سلسلة المشتريات والمخزون "
                        + "المحفوظة مرفوضة: " + error;
                    SetStatus(WarehouseSummaryText.Text);
                    return;
                }
                var positions = chain.Positions();
                WarehousePositionsGrid.ItemsSource = positions
                    .Select(p => new WarehousePositionRow(
                        p.WarehouseCode, p.ItemCode,
                        p.Position.Quantity.ToString("N2"),
                        Money(p.Position.AverageCost),
                        Money(p.Position.Value)))
                    .ToList();
                WarehouseLedgerGrid.ItemsSource = chain
                    .InventoryLedger
                    .Select(entry => new WarehouseLedgerRow(
                        entry.Id,
                        entry.Date.ToString("yyyy-MM-dd"),
                        entry.WarehouseCode, entry.ItemCode,
                        StockKindArabic(entry.Kind),
                        entry.Quantity.ToString("N2"),
                        Money(entry.UnitCostApplied),
                        Money(entry.MovementValue),
                        entry.BalanceQuantity.ToString("N2"),
                        Money(entry.BalanceValue),
                        entry.SourceDocumentRef))
                    .ToList();
                WarehouseSummaryText.Text =
                    "المخزن المحفوظ (مهمة 72): "
                    + positions.Count + " رصيد مخزن×صنف، "
                    + chain.InventoryLedger.Count
                    + " حركة دفتر مخزون، قيمة الأرصدة "
                    + Money(positions.Sum(p => p.Position.Value))
                    + " جنيه. السلسلة: "
                    + chain.Requisitions.Count + " طلب، "
                    + chain.Orders.Count + " أمر، "
                    + chain.Receipts.Count + " استلام، "
                    + chain.Invoices.Count + " فاتورة مورد.";
                ShowProcurementDocuments(chain);
                SetStatus(WarehouseSummaryText.Text);
            }
            catch (Exception ex)
            {
                SetStatus(
                    "تعذر عرض المخزن المحفوظ: " + ex.Message);
            }
        }

        /// <summary>
        /// صرف مخزون بمتوسط التكلفة وحفظه فورًا في سلسلة
        /// مهمة 72؛ الرفض (رصيد/معرّف مكرر/مصدر ناقص)
        /// يُعرض ولا يُحفظ شيء.
        /// </summary>
        private void IssueWarehouseStock_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var chain = LoadProcurementChain(out var error);
                if (error != null)
                {
                    SetStatus(
                        "لم يُصرف؛ حالة السلسلة المحفوظة "
                        + "مرفوضة: " + error);
                    return;
                }
                if (WarehouseIssueDatePicker.SelectedDate
                    is not DateTime issueDate)
                {
                    SetStatus(
                        "لم يُصرف؛ تاريخ الصرف مطلوب صراحة "
                        + "ولا يُؤخذ من اليوم صامتًا.");
                    return;
                }
                var date = DateOnly.FromDateTime(issueDate);
                var (validation, entry) = chain.IssueStock(
                    WarehouseIssueIdBox.Text.Trim(), date,
                    WarehouseIssueWarehouseBox.Text.Trim(),
                    WarehouseIssueItemBox.Text.Trim(),
                    ParseDecimal(
                        WarehouseIssueQuantityBox.Text,
                        "كمية الصرف"),
                    WarehouseIssueSourceBox.Text.Trim());
                if (!validation.IsValid || entry is null)
                {
                    SetStatus(
                        "رُفض صرف المخزون: "
                        + string.Join(" ", validation.Errors));
                    return;
                }
                SaveProcurementChain(chain);
                RefreshWarehouse_Click(sender, e);
                SetStatus(
                    "صُرف وحُفظ دائمًا في دفتر المخزون: "
                    + entry.Quantity.ToString("N2") + " من «"
                    + entry.ItemCode + "» بمخزن «"
                    + entry.WarehouseCode + "» بمتوسط تكلفة "
                    + Money(entry.UnitCostApplied)
                    + "؛ الرصيد بعدها "
                    + entry.BalanceQuantity.ToString("N2")
                    + " بقيمة " + Money(entry.BalanceValue)
                    + " جنيه.");
            }
            catch (Exception ex)
            {
                SetStatus(
                    "تعذر صرف المخزون: " + ex.Message);
            }
        }

        // ---------- إدخال سلسلة المشتريات كاملة (69-75) ----------

        private sealed record ProcurementDocumentRow(
            string KindText, string Id, string DateText,
            string StatusText, string AmountText,
            string DetailsText);

        private ProcurementChain? LoadChainForEntry(string action)
        {
            var chain = LoadProcurementChain(out var error);
            if (error == null) return chain;
            ProcurementEntryStatusText.Text =
                "لم يتم " + action
                + "؛ حالة السلسلة المحفوظة مرفوضة: " + error;
            SetStatus(ProcurementEntryStatusText.Text);
            return null;
        }

        private void SaveChainAndShow(
            ProcurementChain chain, string message)
        {
            SaveProcurementChain(chain);
            ShowProcurementDocuments(chain);
            ProcurementEntryStatusText.Text = message;
            SetStatus(message);
        }

        private void RejectProcurementEntry(
            string action, OfficeValidation validation)
        {
            ProcurementEntryStatusText.Text =
                "رُفض " + action + " ولم يُحفظ شيء: "
                + string.Join(" ", validation.Errors);
            SetStatus(ProcurementEntryStatusText.Text);
        }

        private void ShowProcurementDocuments(
            ProcurementChain chain)
        {
            var rows = new System.Collections.Generic
                .List<ProcurementDocumentRow>();
            rows.AddRange(chain.Requisitions.Select(r =>
                new ProcurementDocumentRow(
                    "طلب شراء", r.Id,
                    r.Date.ToString("yyyy-MM-dd"),
                    RequisitionStatusArabic(r.Status),
                    Money(r.EstimatedTotal),
                    "الطالب: " + r.Requester + "؛ "
                    + r.Lines.Count + " سطر")));
            rows.AddRange(chain.Orders.Select(o =>
                new ProcurementDocumentRow(
                    "أمر شراء", o.Id,
                    o.Date.ToString("yyyy-MM-dd"),
                    OrderStatusArabic(o.Status), Money(o.Total),
                    "المورد: " + o.SupplierCode
                    + (o.RequisitionId == null
                        ? string.Empty
                        : "؛ من الطلب " + o.RequisitionId))));
            rows.AddRange(chain.Receipts.Select(r =>
                new ProcurementDocumentRow(
                    "استلام", r.Id,
                    r.Date.ToString("yyyy-MM-dd"), "محفوظ",
                    r.Lines.Sum(l => l.AcceptedQuantity)
                        .ToString("N2") + " مقبول",
                    "على الأمر " + r.PurchaseOrderId)));
            rows.AddRange(chain.Invoices.Select(i =>
                new ProcurementDocumentRow(
                    "فاتورة مورد", i.Id,
                    i.Date.ToString("yyyy-MM-dd"),
                    InvoiceStatusArabic(i.Status),
                    "قابل للدفع " + Money(i.PayableAmount)
                    + "؛ متبقي " + Money(chain.Outstanding(i.Id)),
                    "المورد: " + i.SupplierCode
                    + (i.MatchIssues.Count == 0
                        ? string.Empty
                        : "؛ " + string.Join(" ", i.MatchIssues)))));
            rows.AddRange(chain.Payments.Select(p =>
                new ProcurementDocumentRow(
                    "دفعة مورد", p.Id,
                    p.Date.ToString("yyyy-MM-dd"), "محفوظة",
                    Money(p.Amount),
                    "على الفاتورة " + p.InvoiceId + "؛ "
                    + p.Method
                    + (p.Reference == null
                        ? string.Empty
                        : "؛ مرجع " + p.Reference))));
            rows.AddRange(chain.BankReconciliations.Select(b =>
                new ProcurementDocumentRow(
                    "لقطة تسوية بنك", b.Id,
                    b.PeriodFrom.ToString("yyyy-MM-dd")
                        + " ← "
                        + b.PeriodTo.ToString("yyyy-MM-dd"),
                    b.IsReconciled ? "مُسوَّاة" : "غير مُسوَّاة",
                    "فرق " + Money(b.Difference),
                    "نطاق " + b.Scope.ScopeId
                    + "؛ حفظها «" + b.SavedBy + "» في "
                    + b.SavedAtUtc.ToLocalTime()
                        .ToString("yyyy-MM-dd HH:mm")
                    + "؛ غير مطابق خارجي "
                    + b.UnmatchedExternalIds.Count
                    + " ودفتري " + b.UnmatchedLedgerIds.Count)));
            ProcurementDocumentsGrid.ItemsSource = rows;
        }

        private static string RequisitionStatusArabic(
            PurchaseRequisitionStatus status) => status switch
            {
                PurchaseRequisitionStatus.Draft => "مسودة",
                PurchaseRequisitionStatus.Approved => "معتمد",
                PurchaseRequisitionStatus.Rejected => "مرفوض",
                PurchaseRequisitionStatus.Cancelled => "ملغي",
                PurchaseRequisitionStatus.ConvertedToOrder =>
                    "حُوّل إلى أمر",
                _ => status.ToString()
            };

        private static string OrderStatusArabic(
            PurchaseOrderStatus status) => status switch
            {
                PurchaseOrderStatus.Draft => "مسودة",
                PurchaseOrderStatus.Approved => "معتمد/مُرسل",
                PurchaseOrderStatus.PartiallyReceived =>
                    "استلام جزئي",
                PurchaseOrderStatus.FullyReceived =>
                    "استلام كامل",
                PurchaseOrderStatus.Closed => "مغلق",
                PurchaseOrderStatus.Cancelled => "ملغي",
                _ => status.ToString()
            };

        private static string InvoiceStatusArabic(
            SupplierInvoiceStatus status) => status switch
            {
                SupplierInvoiceStatus.Blocked =>
                    "موقوفة لعدم المطابقة",
                SupplierInvoiceStatus.MatchedUnpaid =>
                    "مطابقة غير مدفوعة",
                SupplierInvoiceStatus.PartiallyPaid =>
                    "مدفوعة جزئيًا",
                SupplierInvoiceStatus.Paid => "مدفوعة",
                _ => status.ToString()
            };

        private static string RequiredProcText(
            TextBox box, string label) =>
            string.IsNullOrWhiteSpace(box.Text)
                ? throw new InvalidOperationException(
                    label + " مطلوب صراحة.")
                : box.Text.Trim();

        private static T SelectedProcTag<T>(
            ComboBox combo, string label) where T : struct =>
            combo.SelectedItem is ComboBoxItem item
                && item.Tag is string tag
                && Enum.TryParse<T>(tag, out var value)
                ? value
                : throw new InvalidOperationException(
                    label + " مطلوب اختيارًا صريحًا.");

        private void AddProcurementRequisition_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var chain = LoadChainForEntry("حفظ الطلب");
                if (chain == null) return;
                var requisition = new PurchaseRequisition(
                    RequiredProcText(ProcReqIdBox, "رقم الطلب"),
                    RequiredProcText(
                        ProcReqRequesterBox, "الطالب"),
                    SelectedDate(ProcReqDatePicker, "تاريخ الطلب"),
                    ProcurementInputParser.ParseProcurementLines(
                        ProcReqLinesBox.Text));
                var validation = chain.AddRequisition(requisition);
                if (!validation.IsValid)
                {
                    RejectProcurementEntry("حفظ الطلب", validation);
                    return;
                }
                SaveChainAndShow(chain,
                    "حُفظ طلب الشراء «" + requisition.Id
                    + "» مسودة دائمًا بإجمالي تقديري "
                    + Money(requisition.EstimatedTotal)
                    + "؛ اعتمده قبل تحويله إلى أمر.");
            }
            catch (Exception ex)
            {
                ProcurementEntryStatusText.Text =
                    "لم يُحفظ طلب الشراء: " + ex.Message;
                SetStatus(ProcurementEntryStatusText.Text);
            }
        }

        private void TransitionProcurementRequisition_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var chain = LoadChainForEntry("حفظ حالة الطلب");
                if (chain == null) return;
                var id = RequiredProcText(ProcReqIdBox, "رقم الطلب");
                var target = SelectedProcTag<
                    PurchaseRequisitionStatus>(
                    ProcReqStatusCombo, "حالة الطلب");
                var (validation, updated) =
                    chain.TransitionRequisition(id, target);
                if (!validation.IsValid || updated == null)
                {
                    RejectProcurementEntry(
                        "حفظ حالة الطلب", validation);
                    return;
                }
                SaveChainAndShow(chain,
                    "حُفظت حالة طلب الشراء «" + id + "»: "
                    + updated.Status + ".");
            }
            catch (Exception ex)
            {
                ProcurementEntryStatusText.Text =
                    "لم تُحفظ حالة طلب الشراء: " + ex.Message;
                SetStatus(ProcurementEntryStatusText.Text);
            }
        }

        private void ConvertProcurementOrder_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var chain = LoadChainForEntry("تحويل الطلب");
                if (chain == null) return;
                var (validation, order) =
                    chain.ConvertRequisitionToOrder(
                        RequiredProcText(ProcReqIdBox, "رقم الطلب"),
                        RequiredProcText(ProcOrderIdBox, "رقم الأمر"),
                        RequiredProcText(
                            ProcOrderSupplierBox, "كود المورد"),
                        SelectedDate(
                            ProcOrderDatePicker, "تاريخ الأمر"));
                if (!validation.IsValid || order == null)
                {
                    RejectProcurementEntry(
                        "تحويل الطلب إلى أمر", validation);
                    return;
                }
                SaveChainAndShow(chain,
                    "حُوّل الطلب إلى أمر الشراء «" + order.Id
                    + "» بنسخ أسطره وحُفظ دائمًا مسودة بإجمالي "
                    + Money(order.Total)
                    + "؛ اعتمد الأمر قبل الاستلام.");
            }
            catch (Exception ex)
            {
                ProcurementEntryStatusText.Text =
                    "لم يُحوَّل الطلب إلى أمر: " + ex.Message;
                SetStatus(ProcurementEntryStatusText.Text);
            }
        }

        private void TransitionProcurementOrder_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var chain = LoadChainForEntry("حفظ حالة الأمر");
                if (chain == null) return;
                var id = RequiredProcText(ProcOrderIdBox, "رقم الأمر");
                var target = SelectedProcTag<PurchaseOrderStatus>(
                    ProcOrderStatusCombo, "حالة الأمر");
                var (validation, updated) =
                    chain.TransitionOrder(id, target);
                if (!validation.IsValid || updated == null)
                {
                    RejectProcurementEntry(
                        "حفظ حالة الأمر", validation);
                    return;
                }
                SaveChainAndShow(chain,
                    "حُفظت حالة أمر الشراء «" + id + "»: "
                    + updated.Status + ".");
            }
            catch (Exception ex)
            {
                ProcurementEntryStatusText.Text =
                    "لم تُحفظ حالة أمر الشراء: " + ex.Message;
                SetStatus(ProcurementEntryStatusText.Text);
            }
        }

        private void ReceiveProcurement_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var chain = LoadChainForEntry("حفظ الاستلام");
                if (chain == null) return;
                var receipt = new GoodsReceipt(
                    RequiredProcText(
                        ProcReceiptIdBox, "رقم الاستلام"),
                    RequiredProcText(ProcOrderIdBox, "رقم الأمر"),
                    SelectedDate(
                        ProcReceiptDatePicker, "تاريخ الاستلام"),
                    ProcurementInputParser.ParseReceiptLines(
                        ProcReceiptLinesBox.Text));
                var (validation, movements) = chain.Receive(
                    receipt,
                    RequiredProcText(
                        ProcReceiptWarehouseBox, "المخزن"),
                    SelectedProcTag<InventoryCostBasis>(
                        ProcCostBasisCombo, "أساس تقييم المخزون"),
                    ParseDecimal(
                        ProcOverReceiptBox.Text,
                        "سماح تجاوز الاستلام %"));
                if (!validation.IsValid)
                {
                    RejectProcurementEntry(
                        "حفظ الاستلام", validation);
                    return;
                }
                SaveChainAndShow(chain,
                    "حُفظ الاستلام «" + receipt.Id
                    + "» دائمًا ودخل المقبول المخزن في "
                    + movements.Count + " حركة دفتر مخزون.");
            }
            catch (Exception ex)
            {
                ProcurementEntryStatusText.Text =
                    "لم يُحفظ الاستلام: " + ex.Message;
                SetStatus(ProcurementEntryStatusText.Text);
            }
        }

        private void RegisterProcurementInvoice_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var chain = LoadChainForEntry("تسجيل الفاتورة");
                if (chain == null) return;
                var (validation, invoice) = chain.RegisterInvoice(
                    RequiredProcText(
                        ProcInvoiceIdBox, "رقم فاتورة المورد"),
                    RequiredProcText(ProcOrderIdBox, "رقم الأمر"),
                    SelectedDate(
                        ProcInvoiceDatePicker, "تاريخ الفاتورة"),
                    ProcurementInputParser.ParseInvoiceLines(
                        ProcInvoiceLinesBox.Text),
                    new ThreeWayMatchTolerances(
                        ParseDecimal(
                            ProcQtyToleranceBox.Text,
                            "سماح الكمية %"),
                        ParseDecimal(
                            ProcPriceToleranceBox.Text,
                            "سماح السعر %")));
                if (!validation.IsValid || invoice == null)
                {
                    RejectProcurementEntry(
                        "تسجيل فاتورة المورد", validation);
                    return;
                }
                SaveChainAndShow(chain,
                    "سُجلت فاتورة المورد «" + invoice.Id
                    + "» وحُفظت دائمًا بحالة " + invoice.Status
                    + "؛ إجماليها " + Money(invoice.InvoiceTotal)
                    + " وقابل دفعها " + Money(invoice.PayableAmount)
                    + (invoice.MatchIssues.Count == 0
                        ? "."
                        : ". أسباب الحجب: "
                          + string.Join(
                              " ", invoice.MatchIssues)));
            }
            catch (Exception ex)
            {
                ProcurementEntryStatusText.Text =
                    "لم تُسجل فاتورة المورد: " + ex.Message;
                SetStatus(ProcurementEntryStatusText.Text);
            }
        }

        private void PayProcurementInvoice_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var chain = LoadChainForEntry("حفظ الدفعة");
                if (chain == null) return;
                var (validation, payment, _) = chain.PayInvoice(
                    RequiredProcText(
                        ProcPaymentIdBox, "رقم الدفعة"),
                    RequiredProcText(
                        ProcInvoiceIdBox, "رقم فاتورة المورد"),
                    SelectedDate(
                        ProcPaymentDatePicker, "تاريخ الدفعة"),
                    ParseDecimal(
                        ProcPaymentAmountBox.Text, "مبلغ الدفعة"),
                    RequiredProcText(
                        ProcPaymentMethodBox, "طريقة الدفع"),
                    NullIfBlank(ProcPaymentReferenceBox.Text),
                    NullIfBlank(ProcPaymentBankScopeBox.Text));
                if (!validation.IsValid || payment == null)
                {
                    RejectProcurementEntry(
                        "حفظ الدفعة", validation);
                    return;
                }
                SaveChainAndShow(chain,
                    "حُفظت الدفعة «" + payment.Id
                    + "» دائمًا بمبلغ " + Money(payment.Amount)
                    + "؛ متبقي الفاتورة "
                    + Money(chain.Outstanding(payment.InvoiceId))
                    + ".");
            }
            catch (Exception ex)
            {
                ProcurementEntryStatusText.Text =
                    "لم تُحفظ الدفعة: " + ex.Message;
                SetStatus(ProcurementEntryStatusText.Text);
            }
        }
    }
}
