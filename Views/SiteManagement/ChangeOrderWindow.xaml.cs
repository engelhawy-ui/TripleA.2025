using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// نافذة أمر تغيير واحدة للتحرير والعرض (بند 7): مسودة
    /// ببنود مسعّرة وأثر مدة وأتعاب مقترحة ظاهرة، إصدار
    /// مقترح مجمّد، اعتماد عميل بتوقيع جهاز (InkCanvas) أو
    /// مسح ورقي بلا اعتماد بلا دليل، وبعد الاعتماد قراءة
    /// فقط مع إجراءات تأكيد أتعاب وتواريخ مرحلة وظهور تقرير.
    /// كل بوابة صلاحية في الخدمة لا إخفاء زر هنا.
    /// </summary>
    public partial class ChangeOrderWindow : Window
    {
        private readonly AppDbContext _context = new();
        private readonly ChangeOrderService _service;
        private readonly int _projectId;
        private readonly int? _sourceSnagNoteId;
        private int? _orderId;
        private string _state = ChangeOrderStates.Draft;
        private readonly ObservableCollection<LineRow> _lines = new();
        private List<(int? Id, string Name)> _stages = new();
        private List<(int? Id, string Name)> _attachments = new();
        private byte[]? _scanBytes;
        private string? _scanFileName;

        private sealed class LineRow
        {
            public string Description { get; set; } = string.Empty;
            public string LineKind { get; set; } =
                ChangeOrderLogic.Addition;
            public string? Unit { get; set; }
            public decimal Quantity { get; set; } = 1m;
            public decimal UnitPrice { get; set; }
            public string? PriceSource { get; set; }
        }

        private static ChangeOrderActor Actor =>
            ChangeOrderActor.FromSession();

        public ChangeOrderWindow(
            int projectId, int? orderId = null,
            int? sourceSnagNoteId = null, int? stageId = null)
        {
            InitializeComponent();
            _service = new ChangeOrderService(_context);
            _projectId = projectId;
            _orderId = orderId;
            _sourceSnagNoteId = sourceSnagNoteId;
            ReasonComboBox.ItemsSource = ChangeOrderReasons.All;
            ReasonComboBox.SelectedItem =
                ChangeOrderReasons.ClientRequest;
            PayerComboBox.ItemsSource = ChangeOrderPayers.All;
            PayerComboBox.SelectedItem =
                ChangeOrderPayers.ClientDirect;
            FeeKindComboBox.ItemsSource = ChangeOrderFeeKinds.All;
            FeeKindComboBox.SelectedItem =
                ChangeOrderFeeKinds.Undecided;
            LinesDataGrid.ItemsSource = _lines;
            if (!_orderId.HasValue && _lines.Count == 0)
                _lines.Add(new LineRow());
            Loaded += async (_, _) => await LoadAsync(stageId);
        }

        private async Task LoadAsync(int? preselectedStageId)
        {
            try
            {
                var project = await _context.SiteProjects
                    .FirstOrDefaultAsync(p => p.Id == _projectId);
                HeaderText.Text = _orderId.HasValue
                    ? $"أمر تغيير — {project?.ProjectName}"
                    : $"أمر تغيير جديد — {project?.ProjectName}";
                var stages = await _context.SiteProjectStages
                    .Where(s => s.ProjectId == _projectId)
                    .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
                    .ToListAsync();
                _stages = new List<(int?, string)>
                    { (null, "المشروع كله (بلا مرحلة)") };
                _stages.AddRange(stages.Select(
                    s => ((int?)s.Id, s.StageName)));
                StageComboBox.ItemsSource =
                    _stages.Select(s => s.Name).ToList();
                StageComboBox.SelectedIndex = preselectedStageId.HasValue
                    ? Math.Max(0, _stages.FindIndex(
                        s => s.Id == preselectedStageId.Value))
                    : 0;
                var attachments = await _context.SiteAttachments
                    .Where(a => a.ProjectId == _projectId)
                    .OrderByDescending(a => a.UploadedAt)
                    .Take(200).ToListAsync();
                _attachments = new List<(int?, string)>
                    { (null, "بلا مرفق رسمة") };
                _attachments.AddRange(attachments.Select(
                    a => ((int?)a.Id, a.FileName)));
                DrawingAttachmentComboBox.ItemsSource =
                    _attachments.Select(a => a.Name).ToList();
                DrawingAttachmentComboBox.SelectedIndex = 0;

                var suggested = await _service
                    .SuggestedFeePercentageAsync(_projectId);
                SuggestedFeeText.Text = suggested.HasValue
                    ? $"نسبة عقد الإشراف المقترحة: {suggested.Value:0.####}% " +
                      "— اقتراح ظاهر فقط، لا تثبت إلا باختيارك نوع " +
                      "الأتعاب هنا ثم تأكيد صريح بعد الاعتماد."
                    : "لا نسبة عقد إشراف مقترحة لهذا المشروع؛ " +
                      "حدّد أثر الأتعاب صراحة لكل أمر.";

                if (_orderId.HasValue)
                    await ReloadOrderAsync();
                else
                {
                    StateText.Text =
                        "مسودة جديدة — لا تنفيذ ولا مال قبل اعتماد العميل.";
                    UpdateTotals();
                    ApplyStateEnablement();
                }
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private async Task ReloadOrderAsync()
        {
            if (!_orderId.HasValue) return;
            var (item, lines, events) = await _service.GetAsync(
                _orderId.Value);
            var order = item.Order;
            _state = item.Derived.State;
            HeaderText.Text =
                $"أمر تغيير {item.NumberText} — {order.Title}";
            StateText.Text =
                $"الحالة: {_state}" +
                (item.IsExpired ? " (انتهت صلاحية المقترح)" : "") +
                (item.Derived.HasConflictingApprovals
                    ? " | ⚠ اعتمادان متزامنان — تعارض يحتاج حسمًا" : "") +
                (order.ApprovalWasExceptional
                    ? " | اعتماد استثنائي" : "") +
                (order.SignerName != null
                    ? $" | وقّع: {order.SignerName} ({order.SignerCapacity})" +
                      $" — {order.ApprovalMethod}"
                    : "");
            TitleTextBox.Text = order.Title;
            DescriptionTextBox.Text = order.Description;
            ReasonComboBox.SelectedItem = order.ReasonCategory;
            ReasonDetailsTextBox.Text = order.ReasonDetails ?? "";
            DrawingReferenceTextBox.Text =
                order.DrawingReference ?? "";
            TermsTextBox.Text = order.TermsText ?? "";
            PayerComboBox.SelectedItem = order.Payer;
            DurationTextBox.Text =
                order.DurationEffectDays?.ToString(
                    CultureInfo.InvariantCulture) ?? "";
            ExpiryDateTextBox.Text = order.ProposalExpiresAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
            StageComboBox.SelectedIndex = Math.Max(0,
                _stages.FindIndex(s => s.Id == order.StageId));
            DrawingAttachmentComboBox.SelectedIndex = Math.Max(0,
                _attachments.FindIndex(
                    a => a.Id == order.DrawingAttachmentId));
            FeeKindComboBox.SelectedItem = order.FeeKind;
            FeePercentageTextBox.Text =
                order.FeePercentage?.ToString(
                    CultureInfo.InvariantCulture) ?? "";
            FeeFixedTextBox.Text =
                order.FeeFixedAmount?.ToString(
                    CultureInfo.InvariantCulture) ?? "";
            FeeStateText.Text = order.FeeConfirmedAtUtc.HasValue
                ? $"أتعاب مؤكدة صراحة من {order.FeeConfirmedByUsername} " +
                  $"في {order.FeeConfirmedAtUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm}."
                : item.FeeAmount.HasValue
                    ? $"أتعاب محسومة بمبلغ {item.FeeAmount.Value:N2} ج.م " +
                      "— لا تستحق إلا بتأكيد صريح بعد الاعتماد."
                    : "أتعاب غير محسومة بعد.";
            ToggleClientReportButton.Content = order.ShowInClientReport
                ? "إخفاء من تقرير العميل"
                : "إظهار في تقرير العميل";
            _lines.Clear();
            foreach (var line in lines)
                _lines.Add(new LineRow
                {
                    Description = line.Description,
                    LineKind = line.LineKind,
                    Unit = line.Unit,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    PriceSource = line.PriceSource
                });
            EventsListBox.ItemsSource = events.Select(e =>
                $"{e.OccurredAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} — " +
                $"{ChangeOrderEventTypes.DisplayName(e.EventType)}" +
                (e.IsExceptionalApproval ? " (استثنائي)" : "") +
                $" — {e.ActorUsername ?? "—"}" +
                (string.IsNullOrWhiteSpace(e.Reason)
                    ? "" : $" — {e.Reason}")).ToList();
            UpdateTotals();
            ApplyStateEnablement();
        }

        private void ApplyStateEnablement()
        {
            bool draft = _state == ChangeOrderStates.Draft;
            foreach (var control in new Control[]
            {
                TitleTextBox, DescriptionTextBox, ReasonComboBox,
                ReasonDetailsTextBox, DrawingReferenceTextBox,
                TermsTextBox, PayerComboBox, DurationTextBox,
                ExpiryDateTextBox, StageComboBox,
                DrawingAttachmentComboBox, FeeKindComboBox,
                FeePercentageTextBox, FeeFixedTextBox,
                LinesDataGrid, AddLineButton, RemoveLineButton,
                SaveButton
            })
                control.IsEnabled = draft;
            IssueButton.IsEnabled = draft && _orderId.HasValue;
            WithdrawButton.IsEnabled =
                _state == ChangeOrderStates.Proposed;
            ApprovalPanel.IsEnabled =
                _state == ChangeOrderStates.Proposed;
            ApproveButton.IsEnabled =
                _state == ChangeOrderStates.Proposed;
            RejectButton.IsEnabled =
                _state == ChangeOrderStates.Proposed;
            CancelButton.IsEnabled =
                _state is ChangeOrderStates.Draft
                    or ChangeOrderStates.Proposed;
            ReissueButton.IsEnabled =
                _state is ChangeOrderStates.Proposed
                    or ChangeOrderStates.Rejected;
            CloseExecutedButton.IsEnabled =
                _state == ChangeOrderStates.Approved;
            ConfirmFeeButton.IsEnabled =
                ChangeOrderStates.CountsInAdjustedEstimate(_state);
            AdjustDatesButton.IsEnabled =
                ChangeOrderStates.CountsInAdjustedEstimate(_state);
            ToggleClientReportButton.IsEnabled =
                ChangeOrderStates.CountsInAdjustedEstimate(_state);
        }

        private ChangeOrderInput ReadInput()
        {
            int? stageId = StageComboBox.SelectedIndex >= 0
                && StageComboBox.SelectedIndex < _stages.Count
                ? _stages[StageComboBox.SelectedIndex].Id : null;
            int? attachmentId =
                DrawingAttachmentComboBox.SelectedIndex >= 0
                && DrawingAttachmentComboBox.SelectedIndex
                    < _attachments.Count
                ? _attachments[
                    DrawingAttachmentComboBox.SelectedIndex].Id
                : null;
            return new ChangeOrderInput
            {
                ProjectId = _projectId,
                StageId = stageId,
                SourceSnagNoteId = _sourceSnagNoteId,
                Title = TitleTextBox.Text,
                Description = DescriptionTextBox.Text,
                ReasonCategory = ReasonComboBox.SelectedItem
                    as string ?? ChangeOrderReasons.ClientRequest,
                ReasonDetails = ReasonDetailsTextBox.Text,
                DrawingReference = DrawingReferenceTextBox.Text,
                DrawingAttachmentId = attachmentId,
                TermsText = TermsTextBox.Text,
                Payer = PayerComboBox.SelectedItem as string
                    ?? ChangeOrderPayers.ClientDirect,
                DurationEffectDays = ParseIntOrNull(
                    DurationTextBox.Text, "أثر المدة"),
                FeeKind = FeeKindComboBox.SelectedItem as string
                    ?? ChangeOrderFeeKinds.Undecided,
                FeePercentage = ParseDecimalOrNull(
                    FeePercentageTextBox.Text, "نسبة الأتعاب"),
                FeeFixedAmount = ParseDecimalOrNull(
                    FeeFixedTextBox.Text, "مبلغ الأتعاب الثابت"),
                ProposalExpiresAt = ParseExpiryDate(),
                Lines = _lines
                    .Where(l => !string.IsNullOrWhiteSpace(
                        l.Description))
                    .Select(l => new ChangeOrderLineInput
                    {
                        Description = l.Description,
                        Unit = l.Unit,
                        Quantity = l.Quantity,
                        UnitPrice = l.UnitPrice,
                        LineKind = l.LineKind.Trim(),
                        PriceSource = l.PriceSource
                    }).ToList()
            };
        }

        private async Task RunAsync(Func<Task> action,
            string? success = null)
        {
            try
            {
                await action();
                if (_orderId.HasValue)
                    await ReloadOrderAsync();
                if (success != null)
                    AppDialogs.Show(this, success, Title,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private void ShowError(Exception ex) =>
            ArabicError.Show(this, "تنفيذ إجراء أمر التغيير",
                ex.InnerException ?? ex, Title);

        private void Save_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Save_ClickAsync(sender, e), nameof(Save_Click));

        private async Task Save_ClickAsync(object sender, RoutedEventArgs e)
        {
            await RunAsync(async () =>
            {
                var input = ReadInput();
                if (_orderId.HasValue)
                    await _service.EditDraftAsync(
                        _orderId.Value, input, Actor);
                else
                {
                    var order = await _service.CreateDraftAsync(
                        input, Actor);
                    _orderId = order.Id;
                }
            }, "حُفظت المسودة.");
        }

        private void Issue_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Issue_ClickAsync(sender, e), nameof(Issue_Click));

        private async Task Issue_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            if (AppDialogs.Show(this,
                    "إصدار المقترح للعميل يجمّد بنوده وأرقامه. " +
                    "لا تنفيذ قبل الاعتماد. متابعة؟",
                    Title, MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            await RunAsync(() => _service.IssueAsync(
                _orderId.Value, Actor, OfficeName()),
                "صدر المقترح بمستند مجمّد بانتظار اعتماد العميل.");
        }

        private void Withdraw_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Withdraw_ClickAsync(sender, e), nameof(Withdraw_Click));

        private async Task Withdraw_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            await RunAsync(() => _service.WithdrawToDraftAsync(
                _orderId.Value, Actor, null),
                "سُحب المقترح لمسودة للتعديل.");
        }

        private void Approve_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Approve_ClickAsync(sender, e), nameof(Approve_Click));

        private async Task Approve_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            bool device = DeviceSignatureRadio.IsChecked == true;
            byte[]? evidence;
            string? evidenceName;
            if (device)
            {
                if (SignatureCanvas.Strokes.Count == 0)
                {
                    ShowError(new ChangeOrderException(
                        "لا اعتماد بلا دليل: ارسم توقيع العميل في " +
                        "اللوحة بحضوره أو اختر مسحًا ورقيًا."));
                    return;
                }
                evidence = RenderSignaturePng();
                evidenceName = "توقيع-العميل-على-الجهاز.png";
            }
            else
            {
                evidence = _scanBytes;
                evidenceName = _scanFileName;
                if (evidence == null)
                {
                    ShowError(new ChangeOrderException(
                        "لا اعتماد بلا دليل: اختر ملف مسح التوقيع الورقي."));
                    return;
                }
            }
            await RunAsync(() => _service.ApproveAsync(
                _orderId.Value,
                SignerNameTextBox.Text, SignerCapacityTextBox.Text,
                device
                    ? ChangeOrderApprovalMethods.DeviceSignature
                    : ChangeOrderApprovalMethods.PaperScan,
                evidence, evidenceName, Actor,
                ExceptionalCheckBox.IsChecked == true,
                ExceptionalReasonTextBox.Text, OfficeName()),
                "سُجّل اعتماد العميل وجُمّد المستند ببصمته.");
        }

        private void Reject_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Reject_ClickAsync(sender, e), nameof(Reject_Click));

        private async Task Reject_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            string? reason = SnagPrompt.Ask(this, "رفض العميل",
                "سبب الرفض إن وُجد (اختياري — يبقى المقترح في السجل):",
                required: false);
            if (reason == null) return;
            await RunAsync(() => _service.RejectAsync(
                _orderId.Value, Actor, reason),
                "سُجّل رفض العميل وبقي المقترح في السجل.");
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Cancel_ClickAsync(sender, e), nameof(Cancel_Click));

        private async Task Cancel_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            string? reason = SnagPrompt.Ask(this, "إلغاء أمر التغيير",
                "سبب الإلغاء (إلزامي):", required: true);
            if (reason == null) return;
            await RunAsync(() => _service.CancelAsync(
                _orderId.Value, Actor, reason), "أُلغي الأمر بسبب موثق.");
        }

        private void Reissue_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Reissue_ClickAsync(sender, e), nameof(Reissue_Click));

        private async Task Reissue_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            await RunAsync(async () =>
            {
                var order = await _service.ReissueAsync(
                    _orderId.Value, Actor);
                _orderId = order.Id;
            }, "أُعيد الإصدار مسودة برقم جديد، والسابق مستبدل في السجل.");
        }

        private void CloseExecuted_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(CloseExecuted_ClickAsync(sender, e), nameof(CloseExecuted_Click));

        private async Task CloseExecuted_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            string? reference = SnagPrompt.Ask(this, "إغلاق منفذ",
                "مرجع مستند التنفيذ (مستخلص/فاتورة/محضر) — إلزامي:",
                required: true);
            if (reference == null) return;
            await RunAsync(() => _service.CloseExecutedAsync(
                _orderId.Value, reference, Actor),
                "أُغلق الأمر منفذًا بمرجع تنفيذه.");
        }

        private void ConfirmFee_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(ConfirmFee_ClickAsync(sender, e), nameof(ConfirmFee_Click));

        private async Task ConfirmFee_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            if (AppDialogs.Show(this,
                    "تأكيد الأتعاب صراحة ينشئ استحقاقها ومرآة حساب " +
                    "العميل مرة واحدة. متابعة؟",
                    Title, MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            await RunAsync(() => _service.ConfirmFeeAsync(
                _orderId.Value, Actor),
                "أُكّدت الأتعاب وأُنشئ استحقاقها.");
        }

        private void AdjustDates_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(AdjustDates_ClickAsync(sender, e), nameof(AdjustDates_Click));

        private async Task AdjustDates_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            if (AppDialogs.Show(this,
                    "تطبيق اقتراح تعديل نهاية المرحلة المخططة " +
                    "بمقدار أثر مدة الأمر المعتمد؟ يطبق مرة واحدة.",
                    Title, MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            await RunAsync(() => _service.AdjustStageDatesAsync(
                _orderId.Value, Actor),
                "عُدّلت نهاية المرحلة باقتراح مؤكد موثق.");
        }

        private void ToggleClientReport_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(ToggleClientReport_ClickAsync(sender, e), nameof(ToggleClientReport_Click));

        private async Task ToggleClientReport_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            var order = await _context.ChangeOrders.AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == _orderId.Value);
            bool next = !(order?.ShowInClientReport ?? false);
            await RunAsync(() =>
                _service.SetClientReportVisibilityAsync(
                    _orderId.Value, next, Actor),
                next
                    ? "سيظهر الأمر المعتمد في تقرير العميل (بلا توقيع أبدًا)."
                    : "لن يظهر الأمر في تقرير العميل.");
        }

        private void ExportPdf_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(ExportPdf_ClickAsync(sender, e), nameof(ExportPdf_Click));

        private async Task ExportPdf_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            var dialog = new SaveFileDialog
            {
                Filter = "PDF|*.pdf",
                FileName = "أمر-تغيير.pdf"
            };
            if (dialog.ShowDialog(this) != true) return;
            await RunAsync(() => _service.ExportPdfAsync(
                _orderId.Value, dialog.FileName, Actor, OfficeName()),
                "صُدّر PDF الأمر (المعتمد من مستنده المجمّد).");
        }

        private void ExportExcel_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(ExportExcel_ClickAsync(sender, e), nameof(ExportExcel_Click));

        private async Task ExportExcel_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            var dialog = new SaveFileDialog
            {
                Filter = "Excel|*.xlsx",
                FileName = "أمر-تغيير.xlsx"
            };
            if (dialog.ShowDialog(this) != true) return;
            await RunAsync(() => _service.ExportExcelAsync(
                _orderId.Value, dialog.FileName, Actor, OfficeName()),
                "صُدّر Excel بنود الأمر.");
        }

        private void Print_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Print_ClickAsync(sender, e), nameof(Print_Click));

        private async Task Print_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_orderId.HasValue) return;
            try
            {
                // المقترح/المعتمد من PDF المجمّد حرفيًا بعد فحص
                // البصمات في الخدمة — لا إعادة توليد من بيانات
                // حية (مراجعة سند البعدية)
                byte[] pdf = await _service.GetPrintablePdfAsync(
                    _orderId.Value, Actor, OfficeName());
                string path = Path.Combine(
                    AppProfile.TempRoot,
                    $"triplea-change-order-{_orderId.Value}-" +
                    $"{Guid.NewGuid():N}.pdf");
                await File.WriteAllBytesAsync(path, pdf);
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(path)
                    {
                        UseShellExecute = true
                    });
                // حذف المؤقت بعد العرض حتى لا تتراكم نسخ موقعة
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromMinutes(2));
                    try { File.Delete(path); } catch { }
                });
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private void AddLine_Click(object sender, RoutedEventArgs e)
        {
            _lines.Add(new LineRow());
            UpdateTotals();
        }

        private void RemoveLine_Click(object sender, RoutedEventArgs e)
        {
            if (LinesDataGrid.SelectedItem is LineRow row)
                _lines.Remove(row);
            UpdateTotals();
        }

        private void LinesDataGrid_CellEditEnding(
            object sender, DataGridCellEditEndingEventArgs e) =>
            Dispatcher.BeginInvoke(new Action(UpdateTotals));

        private void UpdateTotals()
        {
            var totals = ChangeOrderLogic.Totals(_lines
                .Where(l => !string.IsNullOrWhiteSpace(l.Description))
                .Select(l => new ChangeOrderLine
                {
                    Description = l.Description,
                    LineKind = l.LineKind.Trim(),
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice
                }));
            TotalsText.Text =
                $"إضافات {totals.Additions:N2} | خصومات " +
                $"{totals.Deductions:N2} | صافي {totals.Net:N2} ج.م";
        }

        private void ClearSignature_Click(
            object sender, RoutedEventArgs e) =>
            SignatureCanvas.Strokes.Clear();

        private void PickScan_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "مسح توقيع|*.pdf;*.jpg;*.jpeg;*.png",
                Title = "اختيار مسح التوقيع الورقي"
            };
            if (dialog.ShowDialog(this) != true) return;
            _scanBytes = File.ReadAllBytes(dialog.FileName);
            _scanFileName = Path.GetFileName(dialog.FileName);
            ScanFileText.Text = _scanFileName;
            PaperScanRadio.IsChecked = true;
        }

        private byte[] RenderSignaturePng()
        {
            int width = Math.Max(200, (int)SignatureCanvas.ActualWidth);
            int height = Math.Max(100, (int)SignatureCanvas.ActualHeight);
            var bitmap = new RenderTargetBitmap(
                width, height, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null,
                    new Rect(0, 0, width, height));
                foreach (var stroke in SignatureCanvas.Strokes)
                    stroke.Draw(dc);
            }
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }

        private static string? OfficeName() =>
            CompanyInfoService.CompanyName;

        private static int? ParseIntOrNull(string text, string label)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (int.TryParse(text.Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int value)
                || int.TryParse(text.Trim(), out value))
                return value;
            throw new ChangeOrderException($"{label} رقم صحيح أو فارغ.");
        }

        private DateTime? ParseExpiryDate()
        {
            string text = ExpiryDateTextBox.Text.Trim();
            if (text.Length == 0)
                return null;
            if (DateTime.TryParseExact(
                    text, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
                return date;
            throw new ChangeOrderException(
                "تاريخ صلاحية المقترح بصيغة yyyy-MM-dd " +
                "(مثال 2027-01-07) أو اتركه فارغًا.");
        }

        private static decimal? ParseDecimalOrNull(
            string text, string label)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (decimal.TryParse(text.Trim(), NumberStyles.Number,
                    CultureInfo.InvariantCulture, out decimal value)
                || decimal.TryParse(text.Trim(), out value))
                return value;
            throw new ChangeOrderException($"{label} رقم أو فارغ.");
        }

        private void Close_Click(object sender, RoutedEventArgs e) =>
            Close();
    }
}
