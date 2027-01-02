using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// نافذة بند تسليم واحد: إنشاء بإدخال متتابع سريع بنفس
    /// الجولة، تعديل بيانات، انتقالات حالة بصلاحياتها، مرفقات
    /// قبل/بعد/مستند، وتاريخ أحداثه. كل قاعدة عمل في SnagService؛
    /// النافذة تجمع المدخلات وتعرض رفض الخدمة كما هو.
    /// </summary>
    public partial class SnagWindow : Window
    {
        private readonly AppDbContext _context = new();
        private readonly SnagService _service;
        private readonly int _projectId;
        private int? _noteId;
        private string _currentState = SnagStates.Open;
        private bool _savedAny;

        public SnagWindow(int projectId, int? noteId = null)
        {
            InitializeComponent();
            _service = new SnagService(_context);
            _projectId = projectId;
            _noteId = noteId;
            Loaded += async (_, _) => await LoadAsync();
        }

        private SnagActor Actor => SnagActor.FromSession();

        private async Task LoadAsync()
        {
            try
            {
                KindComboBox.ItemsSource = SnagKinds.All;
                KindComboBox.SelectedItem = SnagKinds.Defect;
                SeverityComboBox.ItemsSource = SnagSeverities.All;
                SeverityComboBox.SelectedItem = SnagSeverities.Major;
                RoundComboBox.ItemsSource = SnagRoundTypes.All;
                RoundComboBox.SelectedItem = SnagRoundTypes.Internal;
                RoundDatePicker.SelectedDate = DateTime.Today;
                TradeComboBox.ItemsSource =
                    await _service.TradeSuggestionsAsync();

                var stages = await _context.SiteProjectStages
                    .Where(s => s.ProjectId == _projectId)
                    .OrderBy(s => s.SortOrder).ToListAsync();
                StageComboBox.ItemsSource = stages;
                StageComboBox.DisplayMemberPath = "StageName";
                StageComboBox.SelectedValuePath = "Id";

                var contractors = await _context.SuppliersOrContractors
                    .OrderBy(s => s.Name).ToListAsync();
                ContractorComboBox.ItemsSource = contractors;
                ContractorComboBox.DisplayMemberPath = "Name";
                ContractorComboBox.SelectedValuePath = "ID";

                if (_noteId.HasValue)
                    await LoadNoteAsync();
                else
                {
                    HeaderText.Text = "بند تسليم جديد";
                    ExistingPanel.Visibility = Visibility.Collapsed;
                    ChangeVisibilityButton.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل بند التسليم", ex.InnerException ?? ex);
            }
        }

        private async Task LoadNoteAsync()
        {
            _context.ChangeTracker.Clear();
            var note = await _context.SiteNotes
                .FirstOrDefaultAsync(n => n.Id == _noteId!.Value);
            if (note == null)
            {
                AppDialogs.Show(this, "البند لم يعد موجودًا.", "بند تسليم",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                Close();
                return;
            }
            HeaderText.Text =
                $"بند تسليم S-{note.SnagNumber:000} — {note.Title}";
            TitleTextBox.Text = note.Title;
            DetailsTextBox.Text = note.Details;
            RequiredRepairTextBox.Text = note.RequiredRepair;
            LocationTextBox.Text = note.SnagLocation;
            TradeComboBox.Text = note.SnagTrade;
            KindComboBox.SelectedItem = note.SnagKind;
            SeverityComboBox.SelectedItem = note.SnagSeverity;
            RoundComboBox.SelectedItem = note.SnagRoundType;
            RoundDatePicker.SelectedDate = note.SnagRoundDate;
            StageComboBox.SelectedValue = note.StageId;
            DueDatePicker.SelectedDate = note.DueDate;
            ContractorComboBox.SelectedValue = note.ResponsibleContractorId;
            AssignedToTextBox.Text = note.AssignedTo;
            ClientVisibleRadio.IsChecked = note.IsClientVisible;
            InternalRadio.IsChecked = !note.IsClientVisible;
            ExistingPanel.Visibility = Visibility.Visible;
            ChangeVisibilityButton.Visibility = Visibility.Visible;
            SaveAndAnotherButton.Visibility = Visibility.Collapsed;

            var items = await _service.ListAsync(_projectId);
            var item = items.FirstOrDefault(i => i.Note.Id == note.Id);
            _currentState = item?.Derived.State ?? note.SnagState
                            ?? SnagStates.Open;
            StateText.Text = $"الحالة الحالية: {_currentState}" +
                (item?.Derived.ClosureWasExceptional == true
                    ? " — اعتماد إغلاق استثنائي" : string.Empty) +
                (item != null && item.Derived.ReopenCount > 0
                    ? $" — أُعيد فتحه {item.Derived.ReopenCount} مرة"
                    : string.Empty) +
                (item?.IsOverdue == true ? " — متأخر عن موعده" : string.Empty);
            AttachmentsListBox.ItemsSource = (item?.Attachments
                    ?? Array.Empty<SiteAttachment>())
                .Select(a => $"[{a.SnagPhotoRole ?? "عام"}] {a.FileName}" +
                             (System.IO.File.Exists(a.FilePath)
                                 ? string.Empty
                                 : " — ⚠ الملف غير موجود على هذا الجهاز"))
                .ToList();
            var events = await _service.EventsAsync(note.Id);
            EventsListBox.ItemsSource = events.Select(e =>
                $"{e.OccurredAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} — " +
                $"{SiteNoteEventTypes.DisplayName(e.EventType)}" +
                (e.FromState != null && e.ToState != null
                    ? $" ({e.FromState} ← {e.ToState})" : string.Empty) +
                $" — {e.ActorUsername ?? "—"}" +
                (e.IsExceptionalApproval ? " — استثنائي" : string.Empty) +
                (string.IsNullOrWhiteSpace(e.Reason)
                    ? string.Empty : $": {e.Reason}"))
                .ToList();
        }

        private SnagInput ReadInput() => new()
        {
            ProjectId = _projectId,
            StageId = StageComboBox.SelectedValue as int?,
            Title = TitleTextBox.Text,
            Details = DetailsTextBox.Text,
            RequiredRepair = RequiredRepairTextBox.Text,
            Location = LocationTextBox.Text,
            Trade = TradeComboBox.Text,
            Kind = KindComboBox.SelectedItem as string ?? SnagKinds.Defect,
            Severity = SeverityComboBox.SelectedItem as string
                       ?? SnagSeverities.Major,
            RoundType = RoundComboBox.SelectedItem as string
                        ?? SnagRoundTypes.Internal,
            RoundDate = RoundDatePicker.SelectedDate,
            ResponsibleContractorId =
                ContractorComboBox.SelectedValue as int?,
            AssignedTo = AssignedToTextBox.Text,
            DueDate = DueDatePicker.SelectedDate,
            IsClientVisible = ClientVisibleRadio.IsChecked == true,
            VisibilityConfirmed = ClientVisibleRadio.IsChecked == true
                                  || InternalRadio.IsChecked == true
        };

        private async Task<bool> SaveAsync()
        {
            try
            {
                if (_noteId.HasValue)
                {
                    await _service.EditFieldsAsync(
                        _noteId.Value, ReadInput(), Actor);
                    AppDialogs.Show(this, "تم حفظ بيانات البند.", "بند تسليم",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    var note = await _service.CreateAsync(ReadInput(), Actor);
                    _noteId = note.Id;
                    AppDialogs.Show(this,
                        $"تم رصد البند S-{note.SnagNumber:000}. " +
                        "أرفق صورة «قبل» الآن من قسم المرفقات أسفل النافذة.",
                        "بند تسليم", MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    await LoadNoteAsync();
                }
                _savedAny = true;
                return true;
            }
            catch (Exception ex)
            {
ArabicError.Show(this, "تنفيذ إجراء بند التسليم",
                    ex.InnerException ?? ex, "بند تسليم");
                return false;
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Save_ClickAsync(sender, e), nameof(Save_Click));

        private async Task Save_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (await SaveAsync())
            {
                DialogResult = true;
                Close();
            }
        }

        private void SaveAndAnother_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(SaveAndAnother_ClickAsync(sender, e), nameof(SaveAndAnother_Click));

        private async Task SaveAndAnother_ClickAsync(object sender, RoutedEventArgs e)
        {
            // إدخال متتابع لجولة: نفس الجولة والموقع والحرفة
            // والظهور والمسؤول، والوصف والصورة فقط يتغيران
            if (!await SaveAsync())
                return;
            _noteId = null;
            TitleTextBox.Clear();
            DetailsTextBox.Clear();
            RequiredRepairTextBox.Clear();
            HeaderText.Text = "بند تسليم جديد — نفس الجولة";
            ExistingPanel.Visibility = Visibility.Collapsed;
            ChangeVisibilityButton.Visibility = Visibility.Collapsed;
            SaveAndAnotherButton.Visibility = Visibility.Visible;
            TitleTextBox.Focus();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = _savedAny;
            Close();
        }

        private void ChangeVisibilityButton_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(ChangeVisibilityButton_ClickAsync(sender, e), nameof(ChangeVisibilityButton_Click));

        private async Task ChangeVisibilityButton_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_noteId.HasValue)
                return;
            bool visible = ClientVisibleRadio.IsChecked == true;
            string? reason = SnagPrompt.Ask(this,
                visible ? "إظهار البند للعميل" : "تحويل البند إلى داخلي",
                visible
                    ? "سبب الإظهار (اختياري):"
                    : "سبب التحويل لداخلي بعد إظهاره (إلزامي وموثق):",
                required: !visible);
            if (reason == null)
                return;
            await RunAsync(() => _service.ChangeVisibilityAsync(
                _noteId.Value, visible, Actor, reason));
        }

        // ---------- انتقالات ----------

        private async Task RunAsync(Func<Task> action)
        {
            try
            {
                await action();
                _savedAny = true;
                await LoadNoteAsync();
            }
            catch (Exception ex)
            {
ArabicError.Show(this, "تنفيذ إجراء بند التسليم",
                    ex.InnerException ?? ex, "بند تسليم");
            }
        }

        private async Task TransitionAsync(
            string toState, string promptTitle, bool reasonRequired,
            string reasonLabel = "السبب/التعليق:")
        {
            if (!_noteId.HasValue)
                return;
            string? reason = SnagPrompt.Ask(
                this, promptTitle, reasonLabel, reasonRequired);
            if (reason == null)
                return;
            await RunAsync(() => _service.TransitionAsync(
                _noteId.Value, toState, Actor, reason));
        }

        private void StartRepair_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(StartRepair_ClickAsync(sender, e), nameof(StartRepair_Click));

        private async Task StartRepair_ClickAsync(object sender, RoutedEventArgs e) =>
            await TransitionAsync(SnagStates.InRepair, "بدء الإصلاح", false);

        private void RequestVerification_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(RequestVerification_ClickAsync(sender, e), nameof(RequestVerification_Click));

        private async Task RequestVerification_ClickAsync(object sender, RoutedEventArgs e) =>
            await TransitionAsync(SnagStates.AwaitingVerification,
                "طلب التحقق",
                reasonRequired: false,
                reasonLabel: "تعليق المنفذ (إلزامي للبند البسيط بلا صورة بعد):");

        private void ApproveClosure_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(ApproveClosure_ClickAsync(sender, e), nameof(ApproveClosure_Click));

        private async Task ApproveClosure_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_noteId.HasValue)
                return;
            string? reason = SnagPrompt.Ask(this, "اعتماد الإغلاق",
                "تعليق الاعتماد (اختياري):", required: false);
            if (reason == null)
                return;
            try
            {
                await _service.TransitionAsync(_noteId.Value,
                    SnagStates.ClosedApproved, Actor, reason);
                _savedAny = true;
                await LoadNoteAsync();
            }
            catch (SnagException ex) when (
                ex.Message.Contains("لا يعتمد إغلاقه بنفسه")
                && !ex.Message.Contains("يوجد مسؤول أو مدير آخر"))
            {
                // مكتب الشخص الواحد (لا معتمد آخر نشط): استثناء
                // بسبب إلزامي يُطبع «استثنائي» في التقرير
                // والتدقيق — لا تجاوز صامت، ولا سؤال عن سبب
                // سيُرفض حتمًا لوجود معتمد آخر
                string? exceptional = SnagPrompt.Ask(this,
                    "اعتماد إغلاق استثنائي",
                    ex.Message + "\n\nسبب الاعتماد الاستثنائي (إلزامي):",
                    required: true);
                if (exceptional == null)
                    return;
                await RunAsync(() => _service.TransitionAsync(
                    _noteId.Value, SnagStates.ClosedApproved, Actor, reason,
                    exceptionalApproval: true,
                    exceptionalReason: exceptional));
            }
            catch (Exception ex)
            {
ArabicError.Show(this, "تنفيذ إجراء بند التسليم",
                    ex.InnerException ?? ex, "بند تسليم");
            }
        }

        private void ReturnToFixer_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(ReturnToFixer_ClickAsync(sender, e), nameof(ReturnToFixer_Click));

        private async Task ReturnToFixer_ClickAsync(object sender, RoutedEventArgs e) =>
            await TransitionAsync(SnagStates.InRepair, "إعادة للمنفذ",
                reasonRequired: true,
                reasonLabel: "سبب عدم قبول الإصلاح (إلزامي):");

        private void Defer_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Defer_ClickAsync(sender, e), nameof(Defer_Click));

        private async Task Defer_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_noteId.HasValue)
                return;
            var (reason, date) = SnagPrompt.AskReasonAndDate(this,
                "تأجيل باتفاق",
                "سبب التأجيل واتفاقه (إلزامي، يظهر في تقرير التسليم):",
                "موعد التأجيل المتفق عليه:");
            if (reason == null || !date.HasValue)
                return;
            await RunAsync(() => _service.TransitionAsync(
                _noteId.Value, SnagStates.Deferred, Actor, reason,
                deferredUntil: date));
        }

        private void NotDefect_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(NotDefect_ClickAsync(sender, e), nameof(NotDefect_Click));

        private async Task NotDefect_ClickAsync(object sender, RoutedEventArgs e)
        {
            if (!_noteId.HasValue)
                return;
            string? reason = SnagPrompt.Ask(this, "ليس عيبًا",
                "لماذا ليس عيبًا؟ (إلزامي — عمل إضافي خارج النطاق يتحول لأمر تغيير)",
                required: true);
            if (reason == null)
                return;
            await RunAsync(() => _service.TransitionAsync(
                _noteId.Value, SnagStates.NotDefect, Actor, reason));
            // عمل إضافي خارج النطاق لا يُنفذ مجانًا صامتًا:
            // أمر تغيير مرتبط بهذا البند بسعر ومدة واعتماد
            // عميل قبل التنفيذ (بند 7 بدل المرجع الحر)
            if (AppDialogs.Show(this,
                    "هل هذا عمل إضافي خارج النطاق؟ افتح أمر تغيير " +
                    "مرتبطًا بهذا البند لاعتماد العميل قبل التنفيذ.",
                    "أمر تغيير", MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                new ChangeOrderWindow(
                    _projectId, sourceSnagNoteId: _noteId.Value)
                    { Owner = this }.ShowDialog();
            }
        }

        private void Reopen_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(Reopen_ClickAsync(sender, e), nameof(Reopen_Click));

        private async Task Reopen_ClickAsync(object sender, RoutedEventArgs e) =>
            await TransitionAsync(SnagStates.Reopened, "إعادة فتح البند",
                reasonRequired: true,
                reasonLabel: "سبب رجوع العيب/إعادة الفتح (إلزامي):");

        // ---------- مرفقات ----------

        private async Task AttachAsync(string role)
        {
            if (!_noteId.HasValue)
            {
                AppDialogs.Show(this, "احفظ البند أولًا ثم أرفق صوره.",
                    "بند تسليم", MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }
            var dialog = new OpenFileDialog
            {
                Title = $"اختيار ملف «{role}»",
                Filter = "صور ومستندات|*.jpg;*.jpeg;*.png;*.bmp;*.pdf|" +
                         "كل الملفات|*.*"
            };
            if (dialog.ShowDialog(this) != true)
                return;
            await RunAsync(() => _service.AttachFileAsync(
                _noteId.Value, dialog.FileName, role, Actor));
        }

        private void AttachBefore_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(AttachBefore_ClickAsync(sender, e), nameof(AttachBefore_Click));

        private async Task AttachBefore_ClickAsync(object sender, RoutedEventArgs e) =>
            await AttachAsync(SnagAttachmentRoles.Before);
        private void AttachAfter_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(AttachAfter_ClickAsync(sender, e), nameof(AttachAfter_Click));

        private async Task AttachAfter_ClickAsync(object sender, RoutedEventArgs e) =>
            await AttachAsync(SnagAttachmentRoles.After);
        private void AttachDocument_Click(object sender, RoutedEventArgs e) => SafeWindowOps.Observe(AttachDocument_ClickAsync(sender, e), nameof(AttachDocument_Click));

        private async Task AttachDocument_ClickAsync(object sender, RoutedEventArgs e) =>
            await AttachAsync(SnagAttachmentRoles.Document);
    }

    /// <summary>حوار إدخال نصي/تاريخي صغير لإجراءات التسليم.</summary>
    internal static class SnagPrompt
    {
        public static string? Ask(
            Window? owner, string title, string label, bool required)
        {
            var box = new TextBox
            {
                Height = 70, Padding = new Thickness(8), FontSize = 14,
                TextWrapping = TextWrapping.Wrap, AcceptsReturn = true
            };
            return Show(owner, title, label, box,
                () => required && string.IsNullOrWhiteSpace(box.Text)
                    ? "هذا الحقل إلزامي."
                    : null,
                () => box.Text.Trim());
        }

        public static (string? Reason, DateTime? Date) AskReasonAndDate(
            Window? owner, string title, string label, string dateLabel)
        {
            var box = new TextBox
            {
                Height = 60, Padding = new Thickness(8), FontSize = 14,
                TextWrapping = TextWrapping.Wrap, AcceptsReturn = true
            };
            var picker = new DatePicker
            {
                Height = 34, FontSize = 14,
                SelectedDate = DateTime.Today.AddDays(7)
            };
            var panel = new StackPanel();
            panel.Children.Add(box);
            panel.Children.Add(new TextBlock
            {
                Text = dateLabel, FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 12, 0, 4)
            });
            panel.Children.Add(picker);
            string? reason = Show(owner, title, label, panel,
                () => string.IsNullOrWhiteSpace(box.Text)
                    ? "السبب إلزامي."
                    : !picker.SelectedDate.HasValue
                        ? "التاريخ إلزامي."
                        : null,
                () => box.Text.Trim());
            return (reason, reason == null ? null : picker.SelectedDate);
        }

        private static string? Show(
            Window? owner, string title, string label, FrameworkElement input,
            Func<string?> validate, Func<string> result)
        {
            var window = new Window
            {
                Title = title, Width = 520, Height = 320,
                WindowStartupLocation = owner != null
                    ? WindowStartupLocation.CenterOwner
                    : WindowStartupLocation.CenterScreen,
                Owner = owner, FlowDirection = FlowDirection.RightToLeft,
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceAltBrush")
            };
            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock
            {
                Text = label, FontSize = 14, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });
            panel.Children.Add(input);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0)
            };
            var ok = new Button
            {
                Content = "تأكيد", Width = 110, Height = 38,
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush"),
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"),
                FontWeight = FontWeights.Bold
            };
            var cancel = new Button
            {
                Content = "إلغاء", Width = 100, Height = 38,
                Margin = new Thickness(8, 0, 0, 0)
            };
            string? value = null;
            ok.Click += (_, _) =>
            {
                string? error = validate();
                if (error != null)
                {
                    AppDialogs.Show(window, error, title,
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                value = result();
                window.DialogResult = true;
                window.Close();
            };
            cancel.Click += (_, _) =>
            {
                window.DialogResult = false;
                window.Close();
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            panel.Children.Add(buttons);
            window.Content = panel;
            return window.ShowDialog() == true ? value : null;
        }
    }
}
