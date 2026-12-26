using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// صفحة «المستندات والانتهاءات» (بند 11) مستضافة في
    /// Shell: سجل رخص المكتب والبطاقة الضريبية والسجل
    /// التجاري وقيد النقابة والسجل الهندسي وبطاقات الموظفين
    /// بمدد تنبيه قابلة للضبط وتأجيل بسبب وسقف وتجديد
    /// وإغلاق وتاريخ إلحاقي. مستندات الموظفين لا تظهر إلا
    /// بصلاحية مرفقاتهم. المصادر القائمة (رخص صادرة/عقود)
    /// تُعرض أسفلها قراءة فقط من تنبيهاتها الحية بلا نسخ.
    /// </summary>
    public sealed class DocumentExpiriesContent : ReportsAdminContentBase
    {
        private sealed record Row(
            DocumentExpiry Document,
            string Title, string Kind, string Owner,
            string Expiry, string Remaining, string State,
            string Lead, string Responsible, string Snooze);

        private readonly DataGrid _grid = new()
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            SelectionMode = DataGridSelectionMode.Single,
            FlowDirection = FlowDirection.RightToLeft
        };
        private readonly ComboBox _filter = new()
        {
            Width = 220,
            ItemsSource = new[]
            {
                "الكل", "ينتهي خلال 30 يومًا", "ينتهي خلال 60 يومًا",
                "ينتهي خلال 90 يومًا", "منتهي", "بلا تاريخ",
                "مؤجل", "مجدَّد ومغلق"
            },
            SelectedIndex = 0
        };
        private readonly TextBox _defaultLead = new() { Width = 70 };
        private readonly TextBox _slowLead = new() { Width = 70 };
        private readonly ListBox _existingSources = new()
        {
            MaxHeight = 110,
            FlowDirection = FlowDirection.RightToLeft
        };
        private readonly TextBlock _status = new()
        {
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };
        private List<DocumentExpiry> _documents = new();
        private int? _highlightId;

        public DocumentExpiriesContent(int? documentId = null)
        {
            _highlightId = documentId;
            FlowDirection = FlowDirection.RightToLeft;
            GuardWindowPermissionOnLoad(AppPermission.View);
            BuildUi();
            Loaded += (_, _) => Refresh();
        }

        public override void ApplyShellParameters(
            NavigationParameters parameters)
        {
            _highlightId = parameters.GetInt(
                ShellParameterKeys.DocumentId) ?? _highlightId;
            Refresh();
        }

        public override void RefreshOnActivate() => Refresh();

        private void BuildUi()
        {
            AddColumn("المستند", nameof(Row.Title), 240);
            AddColumn("النوع", nameof(Row.Kind), 130);
            AddColumn("الصاحب", nameof(Row.Owner), 170);
            AddColumn("الانتهاء", nameof(Row.Expiry), 110);
            AddColumn("المتبقي", nameof(Row.Remaining), 120);
            AddColumn("الحالة", nameof(Row.State), 150);
            AddColumn("مدة التنبيه", nameof(Row.Lead), 100);
            AddColumn("المسؤول", nameof(Row.Responsible), 130);
            AddColumn("التأجيل", nameof(Row.Snooze), 220);

            var root = new DockPanel { Margin = new Thickness(16) };
            var header = new StackPanel();
            header.Children.Add(new TextBlock
            {
                Text = "المستندات والانتهاءات",
                FontSize = 22,
                FontWeight = FontWeights.Bold
            });
            header.Children.Add(new TextBlock
            {
                Text = "رخص المكتب والبطاقة الضريبية والسجل التجاري وقيد النقابة " +
                       "والسجل الهندسي وبطاقات الموظفين. التنبيه يظهر في " +
                       "الإشعارات و«يحتاج انتباهك» بمدة كل سجل؛ والمنتهي يبقى " +
                       "حتى يُجدَّد أو يُغلق بسبب. رقم المستند لا يخرج لتنبيه.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 10)
            });

            var toolbar = new WrapPanel();
            toolbar.Children.Add(Button("إضافة مستند", (_, _) => AddOrEdit(null)));
            toolbar.Children.Add(Button("تعديل", (_, _) => AddOrEdit(Selected())));
            toolbar.Children.Add(Button("تجديد", (_, _) => Renew()));
            toolbar.Children.Add(Button("تأجيل التنبيه", (_, _) => Snooze()));
            toolbar.Children.Add(Button("إلغاء التأجيل", (_, _) => ClearSnooze()));
            toolbar.Children.Add(Button("إغلاق بسبب", (_, _) => CloseDocument()));
            toolbar.Children.Add(Button("التاريخ", (_, _) => History()));
            toolbar.Children.Add(Button("تحديث", (_, _) => Refresh()));
            toolbar.Children.Add(new TextBlock
            {
                Text = "  فلتر: ",
                VerticalAlignment = VerticalAlignment.Center
            });
            _filter.SelectionChanged += (_, _) => ApplyFilter();
            toolbar.Children.Add(_filter);
            header.Children.Add(toolbar);

            var settings = new WrapPanel
            {
                Margin = new Thickness(0, 10, 0, 0)
            };
            settings.Children.Add(new TextBlock
            {
                Text = "مدة التنبيه الافتراضية (يوم): ",
                VerticalAlignment = VerticalAlignment.Center
            });
            settings.Children.Add(_defaultLead);
            settings.Children.Add(new TextBlock
            {
                Text = "  بطيئة الإجراءات (رخص/بطاقة/سجل/نقابة): ",
                VerticalAlignment = VerticalAlignment.Center
            });
            settings.Children.Add(_slowLead);
            settings.Children.Add(Button("حفظ المدتين", (_, _) => SaveLeadSettings()));
            settings.Children.Add(new TextBlock
            {
                Text = "  مدة كل سجل تُضبط عند إضافته وتتجاوز الافتراضي.",
                VerticalAlignment = VerticalAlignment.Center
            });
            header.Children.Add(settings);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var bottom = new StackPanel();
            bottom.Children.Add(_status);
            bottom.Children.Add(new TextBlock
            {
                Text = "من مصادرها الأصلية (قراءة فقط): رخص صادرة وعقود قربت تنتهي",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 10, 0, 4)
            });
            bottom.Children.Add(_existingSources);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);
            root.Children.Add(_grid);
            Content = root;
        }

        private void AddColumn(string header, string path, double width) =>
            _grid.Columns.Add(new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path),
                Width = width
            });

        private static Button Button(string text, RoutedEventHandler click)
        {
            var button = new Button
            {
                Content = text,
                Height = 34,
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(0, 0, 8, 6)
            };
            button.Click += click;
            return button;
        }

        private DocumentExpiry? Selected() =>
            (_grid.SelectedItem as Row)?.Document;

        private void Refresh()
        {
            try
            {
                var actor = OfficeActor.FromSession();
                using var context = new AppDbContext();
                _documents = new DocumentExpiryService(context)
                    .ListVisible(actor);
                var settings = SettingsManager.CurrentSettings;
                _defaultLead.Text = settings
                    .DocumentExpiryDefaultLeadDays.ToString();
                _slowLead.Text = settings
                    .DocumentExpirySlowLeadDays.ToString();
                bool canSettings = PermissionService.CanCurrentUser(
                    AppPermission.ManageSettings);
                _defaultLead.IsEnabled = canSettings;
                _slowLead.IsEnabled = canSettings;
                ApplyFilter();
                LoadExistingSources(context);
                _status.Text =
                    $"السجلات الظاهرة لدورك: {_documents.Count}. " +
                    "مستندات الموظفين بصلاحية مرفقات الموظفين فقط.";
            }
            catch (Exception ex)
            {
                _status.Text = ex.Message;
            }
        }

        private void LoadExistingSources(AppDbContext context)
        {
            _existingSources.Items.Clear();
            if (!PermissionService.CanCurrentUser(
                    AppPermission.ViewFinancialRecords))
            {
                _existingSources.Items.Add(
                    "تظهر هنا لمن له صلاحية السجلات المالية.");
                return;
            }
            var alerts = SmartAlertsService.Load(context, DateTime.Today)
                .Where(a => a.Kind is SmartAlertKind.LicenseExpiring
                    or SmartAlertKind.ContractExpiring)
                .ToList();
            if (alerts.Count == 0)
                _existingSources.Items.Add(
                    "لا رخص صادرة ولا عقود قربت تنتهي حاليًا.");
            foreach (var alert in alerts)
                _existingSources.Items.Add(
                    $"{alert.Title} — {alert.DueText}");
        }

        private void ApplyFilter()
        {
            var today = DateTime.Today;
            IEnumerable<DocumentExpiry> shown = _documents;
            shown = _filter.SelectedIndex switch
            {
                1 => shown.Where(d => Within(d, today, 30)),
                2 => shown.Where(d => Within(d, today, 60)),
                3 => shown.Where(d => Within(d, today, 90)),
                4 => shown.Where(d =>
                    DocumentExpiryLogic.Derive(d, today)
                    == DocumentExpiryDerivedState.Expired),
                5 => shown.Where(d =>
                    DocumentExpiryLogic.Derive(d, today)
                    == DocumentExpiryDerivedState.NoDate),
                6 => shown.Where(d =>
                    DocumentExpiryLogic.Derive(d, today)
                    == DocumentExpiryDerivedState.Snoozed),
                7 => shown.Where(d =>
                    d.State != DocumentExpiryStates.Active),
                _ => shown
            };
            var rows = shown.Select(d => ToRow(d, today)).ToList();
            _grid.ItemsSource = rows;
            var highlight = rows.FirstOrDefault(
                r => r.Document.Id == _highlightId);
            if (highlight != null)
            {
                _grid.SelectedItem = highlight;
                _grid.ScrollIntoView(highlight);
            }
        }

        private static bool Within(
            DocumentExpiry d, DateTime today, int days)
        {
            int? remaining = DocumentExpiryLogic.DaysRemaining(
                d.ExpiryDate, today);
            return d.State == DocumentExpiryStates.Active
                && remaining.HasValue
                && remaining.Value >= 0 && remaining.Value <= days;
        }

        private static Row ToRow(DocumentExpiry d, DateTime today)
        {
            int? remaining = DocumentExpiryLogic.DaysRemaining(
                d.ExpiryDate, today);
            return new Row(
                d, d.Title, d.Kind, d.OwnerLabel ?? "—",
                d.ExpiryDate?.ToString("yyyy-MM-dd") ?? "بلا تاريخ",
                remaining == null ? "—"
                    : remaining.Value < 0
                        ? $"منتهي منذ {-remaining.Value} يوم"
                        : remaining.Value == 0 ? "ينتهي اليوم"
                        : $"{remaining.Value} يوم",
                DocumentExpiryLogic.StateLabel(d, today),
                $"{d.AlertLeadDays} يوم",
                d.ResponsibleUsername ?? "—",
                d.SnoozedUntil.HasValue
                    ? $"حتى {d.SnoozedUntil.Value:yyyy-MM-dd}: {d.SnoozeReason} " +
                      $"(المجموع {d.SnoozedTotalDays}/{DocumentExpiryLogic.MaxSnoozeTotalDays})"
                    : "—");
        }

        private void SaveLeadSettings()
        {
            try
            {
                if (!PermissionService.CanCurrentUser(
                        AppPermission.ManageSettings))
                    throw new PermissionDeniedException(
                        AppPermission.ManageSettings,
                        PermissionService.DeniedMessage(
                            PermissionService.CurrentRole,
                            AppPermission.ManageSettings));
                int def = OfficeInputDialog.OptionalInt(_defaultLead.Text)
                    ?? throw new InvalidOperationException(
                        "المدة الافتراضية مطلوبة.");
                int slow = OfficeInputDialog.OptionalInt(_slowLead.Text)
                    ?? throw new InvalidOperationException(
                        "مدة بطيئة الإجراءات مطلوبة.");
                var settings = SettingsManager.CurrentSettings;
                settings.DocumentExpiryDefaultLeadDays =
                    DocumentExpiryLogic.NormalizeLeadDays(
                        def, DocumentExpiryLogic.DefaultLeadDays);
                settings.DocumentExpirySlowLeadDays =
                    DocumentExpiryLogic.NormalizeLeadDays(
                        slow, DocumentExpiryLogic.SlowProcedureLeadDays);
                SettingsManager.SaveSettingsOrThrow();
                _status.Text = "حُفظت مدتا التنبيه الافتراضيتان.";
                Refresh();
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private void AddOrEdit(DocumentExpiry? existing)
        {
            try
            {
                using var context = new AppDbContext();
                var employees = context.Employees.AsNoTracking()
                    .Where(e => e.Status == EmployeeStatus.Active
                        || e.Status == EmployeeStatus.OnLeave)
                    .OrderBy(e => e.Name)
                    .Select(e => new { e.Id, e.Name }).ToList();
                var engineers = context.Engineers.AsNoTracking()
                    .OrderBy(e => e.Name)
                    .Select(e => new { e.Id, e.Name }).ToList();
                string[] employeeOptions = new[] { "— بلا موظف —" }
                    .Concat(employees.Select(e => $"{e.Id}: {e.Name}"))
                    .ToArray();
                string[] engineerOptions = new[] { "— بلا مهندس —" }
                    .Concat(engineers.Select(e => $"{e.Id}: {e.Name}"))
                    .ToArray();
                var settings = SettingsManager.CurrentSettings;
                int defaultLead = existing?.AlertLeadDays
                    ?? DocumentExpiryLogic.DefaultLeadDaysFor(
                        DocumentExpiryKinds.OfficeLicense,
                        settings.DocumentExpiryDefaultLeadDays,
                        settings.DocumentExpirySlowLeadDays);
                var dialog = new OfficeInputDialog(
                    existing == null ? "إضافة مستند" : "تعديل مستند",
                    new (string, string, string?, string[]?, bool, bool)[]
                    {
                        ("title", "عنوان المستند", existing?.Title, null, false, false),
                        ("kind", "النوع", existing?.Kind
                            ?? DocumentExpiryKinds.OfficeLicense,
                            DocumentExpiryKinds.All, false, false),
                        ("owner", "اسم الصاحب (مكتب/مهندس/موظف)",
                            existing?.OwnerLabel, null, false, false),
                        ("employee", "الموظف (لبطاقة موظف)",
                            OptionFor(employeeOptions, existing?.EmployeeId),
                            employeeOptions, false, false),
                        ("engineer", "المهندس (لنقابة/سجل هندسي)",
                            OptionFor(engineerOptions, existing?.EngineerId),
                            engineerOptions, false, false),
                        ("number", "رقم المستند (اختياري، لا يخرج لتنبيه)",
                            existing?.DocumentNumber, null, false, false),
                        ("issue", "تاريخ الإصدار",
                            existing?.IssueDate?.ToString("yyyy-MM-dd"),
                            null, true, false),
                        ("expiry", "تاريخ الانتهاء (فارغ = بلا تاريخ ولا تنبيه)",
                            existing?.ExpiryDate?.ToString("yyyy-MM-dd"),
                            null, true, false),
                        ("lead", "مدة التنبيه قبل الانتهاء (يوم)",
                            defaultLead.ToString(), null, false, false),
                        ("responsible", "مسؤول المتابعة (اسم مستخدم)",
                            existing?.ResponsibleUsername
                            ?? CurrentUser.LoggedInUser?.Username,
                            null, false, false),
                        ("notes", "ملاحظات", existing?.Notes, null, false, true)
                    })
                { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() != true)
                    return;
                var input = new DocumentExpiryInput(
                    dialog.Text("title"), dialog.Choice("kind"),
                    dialog.Text("owner"),
                    ParseOptionId(dialog.Choice("employee")),
                    ParseOptionId(dialog.Choice("engineer")),
                    dialog.Text("number"),
                    dialog.Date("issue"), dialog.Date("expiry"),
                    OfficeInputDialog.OptionalInt(dialog.Text("lead"))
                        ?? defaultLead,
                    dialog.Text("responsible"), dialog.Text("notes"));
                var service = new DocumentExpiryService(context);
                var actor = OfficeActor.FromSession();
                if (existing == null)
                    service.Create(actor, input);
                else
                    service.Edit(actor, existing.Id, input);
                Refresh();
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private void Renew()
        {
            var selected = Selected();
            if (selected == null) { NeedSelection(); return; }
            try
            {
                var dialog = new OfficeInputDialog("تجديد مستند",
                    new (string, string, string?, string[]?, bool, bool)[]
                    {
                        ("expiry", "تاريخ الانتهاء الجديد", null, null, true, false),
                        ("issue", "تاريخ إصدار الجديد", DateTime.Today.ToString("yyyy-MM-dd"), null, true, false),
                        ("number", "رقم المستند الجديد (فارغ = إبقاء القديم)", null, null, false, false),
                        ("reason", "سبب/مرجع التجديد", null, null, false, true)
                    })
                { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() != true)
                    return;
                var expiry = dialog.Date("expiry")
                    ?? throw new InvalidOperationException(
                        "تاريخ الانتهاء الجديد مطلوب للتجديد.");
                using var context = new AppDbContext();
                new DocumentExpiryService(context).Renew(
                    OfficeActor.FromSession(), selected.Id, expiry,
                    dialog.Date("issue"), dialog.Text("number"),
                    dialog.Text("reason"), DateTime.Today);
                Refresh();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private void Snooze()
        {
            var selected = Selected();
            if (selected == null) { NeedSelection(); return; }
            try
            {
                var dialog = new OfficeInputDialog("تأجيل تنبيه مستند",
                    new (string, string, string?, string[]?, bool, bool)[]
                    {
                        ("until",
                            $"مؤجل حتى (سقف المرة {DocumentExpiryLogic.MaxSnoozeDaysPerTime} يومًا، " +
                            $"والمجموع {DocumentExpiryLogic.MaxSnoozeTotalDays})",
                            DateTime.Today.AddDays(7).ToString("yyyy-MM-dd"),
                            null, true, false),
                        ("reason", "سبب التأجيل (إلزامي)", null, null, false, true)
                    })
                { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() != true)
                    return;
                var until = dialog.Date("until")
                    ?? throw new InvalidOperationException(
                        "تاريخ التأجيل مطلوب.");
                using var context = new AppDbContext();
                new DocumentExpiryService(context).Snooze(
                    OfficeActor.FromSession(), selected.Id, until,
                    dialog.Text("reason"), DateTime.Today);
                Refresh();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private void ClearSnooze()
        {
            var selected = Selected();
            if (selected == null) { NeedSelection(); return; }
            try
            {
                using var context = new AppDbContext();
                new DocumentExpiryService(context).ClearSnooze(
                    OfficeActor.FromSession(), selected.Id);
                Refresh();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private void CloseDocument()
        {
            var selected = Selected();
            if (selected == null) { NeedSelection(); return; }
            try
            {
                var dialog = new OfficeInputDialog("إغلاق مستند",
                    new (string, string, string?, string[]?, bool, bool)[]
                    {
                        ("reason", "سبب الإغلاق (إلزامي)", null, null, false, true)
                    })
                { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() != true)
                    return;
                using var context = new AppDbContext();
                new DocumentExpiryService(context).Close(
                    OfficeActor.FromSession(), selected.Id,
                    dialog.Text("reason"));
                Refresh();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private void History()
        {
            var selected = Selected();
            if (selected == null) { NeedSelection(); return; }
            try
            {
                using var context = new AppDbContext();
                var events = new DocumentExpiryService(context)
                    .History(OfficeActor.FromSession(), selected.Id);
                string text = events.Count == 0
                    ? "لا أحداث مسجلة."
                    : string.Join("\n", events.Select(e =>
                        $"{e.OccurredAtUtc:yyyy-MM-dd HH:mm} — " +
                        $"{DocumentExpiryEventTypes.DisplayName(e.EventType)} — " +
                        $"{e.ActorUsername ?? "—"}" +
                        (string.IsNullOrWhiteSpace(e.Reason)
                            ? "" : $" — {e.Reason}") +
                        (string.IsNullOrWhiteSpace(e.Detail)
                            ? "" : $"\n  {e.Detail}")));
                MessageBox.Show(Window.GetWindow(this), text,
                    $"تاريخ: {selected.Title}",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private static string? OptionFor(string[] options, int? id) =>
            id.HasValue
                ? options.FirstOrDefault(
                    o => o.StartsWith($"{id.Value}:", StringComparison.Ordinal))
                : options[0];

        private static int? ParseOptionId(string choice)
        {
            int colon = choice.IndexOf(':');
            return colon > 0
                && int.TryParse(choice[..colon], out int id)
                ? id : null;
        }

        private void NeedSelection() =>
            MessageBox.Show(Window.GetWindow(this),
                "اختر مستندًا من الجدول أولًا.", "المستندات والانتهاءات",
                MessageBoxButton.OK, MessageBoxImage.Information);

        private void ShowError(Exception ex) =>
            MessageBox.Show(Window.GetWindow(this), ex.Message,
                "المستندات والانتهاءات",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>غلاف نافذة كلاسيكي لمحتوى المستندات والانتهاءات.</summary>
    public sealed class DocumentExpiriesWindow : Window
    {
        public DocumentExpiriesContent HostedContent { get; }

        public DocumentExpiriesWindow(int? documentId = null)
        {
            Title = "المستندات والانتهاءات";
            FlowDirection = FlowDirection.RightToLeft;
            Width = 1250;
            Height = 760;
            HostedContent = new DocumentExpiriesContent(documentId);
            Content = HostedContent;
            HostedContent.RegisterStandaloneLeaveGuard(this);
            Closed += (_, _) => HostedContent.Cleanup();
        }
    }
}
