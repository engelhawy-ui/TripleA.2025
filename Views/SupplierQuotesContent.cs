using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// صفحة «عروض الموردين» (بند 13) مستضافة في Shell:
    /// طلبات واحتياجات ومقارنة واصلة بأساس معلن واعتماد
    /// اختيار بسبب وقيد. لا قراءة دفتر أسعار في المقارنة
    /// إطلاقًا ولا تحويل وحدات؛ و«غير مذكور» في النقل/
    /// الضريبة/الخصم يمنع اكتمال الإجمالي والترتيب.
    /// الاعتماد لمسؤول ومدير، والذاتي عند غياب معتمد آخر
    /// فقط وبسبب ويظهر «اعتماد ذاتي».
    /// </summary>
    public sealed class SupplierQuotesContent : ReportsAdminContentBase
    {
        private sealed record RequestRow(
            SupplierQuoteRequest Request,
            string Item, string Quantity, string State,
            string Needed, string Decision);
        private sealed record QuoteRow(
            SupplierQuoteComparison Comparison,
            string Supplier, string QuoteDate, string Valid,
            string Lines, string Transport, string Tax,
            string Discount, string Landed, string UnitPrice,
            string Rank, string Difference, string Delivery,
            string Payment, string Issues);

        private readonly DataGrid _requests = Grid();
        private readonly DataGrid _quotes = Grid();
        private readonly TextBlock _status = new()
        {
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };
        private int? _highlightRequestId;

        public SupplierQuotesContent(int? requestId = null)
        {
            _highlightRequestId = requestId;
            FlowDirection = FlowDirection.RightToLeft;
            GuardWindowPermissionOnLoad(
                AppPermission.ViewFinancialRecords);
            BuildUi();
            Loaded += (_, _) => Refresh();
        }

        public override void ApplyShellParameters(
            NavigationParameters parameters)
        {
            _highlightRequestId = parameters.GetInt(
                ShellParameterKeys.QuoteRequestId) ?? _highlightRequestId;
            Refresh();
        }

        public override void RefreshOnActivate() => Refresh();

        private static DataGrid Grid() => new()
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            SelectionMode = DataGridSelectionMode.Single,
            FlowDirection = FlowDirection.RightToLeft
        };

        private void BuildUi()
        {
            AddColumn(_requests, "البند", nameof(RequestRow.Item), 260);
            AddColumn(_requests, "الكمية والوحدة", nameof(RequestRow.Quantity), 150);
            AddColumn(_requests, "الحالة", nameof(RequestRow.State), 120);
            AddColumn(_requests, "تاريخ الاحتياج", nameof(RequestRow.Needed), 130);
            AddColumn(_requests, "القرار", nameof(RequestRow.Decision), 420);
            _requests.SelectionChanged += (_, _) => RefreshQuotes();
            _requests.MaxHeight = 210;

            AddColumn(_quotes, "المورد", nameof(QuoteRow.Supplier), 180);
            AddColumn(_quotes, "تاريخ العرض", nameof(QuoteRow.QuoteDate), 100);
            AddColumn(_quotes, "صالح حتى", nameof(QuoteRow.Valid), 110);
            AddColumn(_quotes, "السطور", nameof(QuoteRow.Lines), 110);
            AddColumn(_quotes, "النقل", nameof(QuoteRow.Transport), 110);
            AddColumn(_quotes, "الضريبة", nameof(QuoteRow.Tax), 170);
            AddColumn(_quotes, "الخصم", nameof(QuoteRow.Discount), 110);
            AddColumn(_quotes, "الإجمالي الواصل", nameof(QuoteRow.Landed), 150);
            AddColumn(_quotes, "سعر الوحدة الواصل", nameof(QuoteRow.UnitPrice), 140);
            AddColumn(_quotes, "الترتيب", nameof(QuoteRow.Rank), 110);
            AddColumn(_quotes, "الفرق عن الأفضل", nameof(QuoteRow.Difference), 150);
            AddColumn(_quotes, "التوريد", nameof(QuoteRow.Delivery), 120);
            AddColumn(_quotes, "شروط الدفع", nameof(QuoteRow.Payment), 170);
            AddColumn(_quotes, "النواقص/الاستبعاد", nameof(QuoteRow.Issues), 360);

            var root = new DockPanel { Margin = new Thickness(16) };
            var header = new StackPanel();
            header.Children.Add(new TextBlock
            {
                Text = "عروض الموردين — مقارنة واعتماد",
                FontSize = 22,
                FontWeight = FontWeights.Bold
            });
            header.Children.Add(new TextBlock
            {
                Text = SupplierQuoteLogic.BasisText +
                       " المقارنة لا تقرأ دفتر الأسعار المحلي غير المتزامن، " +
                       "ولا تحويل وحدات: وحدة مختلفة خارج الترتيب. " +
                       "الفارغ في النقل/الضريبة/الخصم يعني «غير مذكور» " +
                       "لا صفرًا، والصفر الصريح يعني لا مبلغ.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 10)
            });
            var toolbar = new WrapPanel();
            toolbar.Children.Add(Button("طلب جديد", (_, _) => NewRequest()));
            toolbar.Children.Add(Button("إضافة عرض", (_, _) => AddQuote()));
            toolbar.Children.Add(Button("تعديل عرض", (_, _) => EditQuote()));
            toolbar.Children.Add(Button("إصدار جديد من عرض", (_, _) => Supersede()));
            toolbar.Children.Add(Button("اعتماد الاختيار", (_, _) => Approve()));
            toolbar.Children.Add(Button("اقتراح تحديث دفتر الأسعار", (_, _) => SuggestPriceBook()));
            toolbar.Children.Add(Button("إغلاق الطلب", (_, _) => CloseRequest()));
            toolbar.Children.Add(Button("إعادة فتح", (_, _) => Reopen()));
            toolbar.Children.Add(Button("التاريخ", (_, _) => History()));
            toolbar.Children.Add(Button("تحديث", (_, _) => Refresh()));
            header.Children.Add(toolbar);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var body = new DockPanel();
            DockPanel.SetDock(_requests, Dock.Top);
            body.Children.Add(_requests);
            var quotesTitle = new TextBlock
            {
                Text = "مقارنة عروض الطلب المحدد",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 10, 0, 4)
            };
            DockPanel.SetDock(quotesTitle, Dock.Top);
            body.Children.Add(quotesTitle);
            DockPanel.SetDock(_status, Dock.Bottom);
            body.Children.Add(_status);
            body.Children.Add(_quotes);
            root.Children.Add(body);
            Content = root;
        }

        private static void AddColumn(
            DataGrid grid, string header, string path, double width) =>
            grid.Columns.Add(new DataGridTextColumn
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

        private SupplierQuoteRequest? SelectedRequest() =>
            (_requests.SelectedItem as RequestRow)?.Request;
        private SupplierQuoteComparison? SelectedQuote() =>
            (_quotes.SelectedItem as QuoteRow)?.Comparison;

        private void Refresh()
        {
            try
            {
                using var context = new AppDbContext();
                var requests = new SupplierQuoteService(context)
                    .ListRequests(OfficeActor.FromSession());
                var selectedId = SelectedRequest()?.Id
                    ?? _highlightRequestId;
                var rows = requests.Select(r => new RequestRow(
                    r,
                    string.IsNullOrWhiteSpace(r.Specification)
                        ? r.ItemName
                        : $"{r.ItemName} — {r.Specification}",
                    $"{r.Quantity:0.####} {r.Unit}",
                    r.State,
                    r.NeededByDate?.ToString("yyyy-MM-dd") ?? "—",
                    r.State == SupplierQuoteRequestStates.Decided
                        ? $"اعتُمد عرض #{r.SelectedQuoteId} بواسطة " +
                          $"{r.DecidedByUsername}" +
                          (r.DecisionWasSelfApproval
                              ? " (اعتماد ذاتي)" : "") +
                          $": {r.DecisionReason}"
                        : "—")).ToList();
                _requests.ItemsSource = rows;
                var highlight = rows.FirstOrDefault(
                    r => r.Request.Id == selectedId) ?? rows.FirstOrDefault();
                if (highlight != null)
                    _requests.SelectedItem = highlight;
                RefreshQuotes();
            }
            catch (Exception ex)
            {
                _status.Text = ex.Message;
            }
        }

        private void RefreshQuotes()
        {
            var request = SelectedRequest();
            if (request == null)
            {
                _quotes.ItemsSource = Array.Empty<QuoteRow>();
                _status.Text = "أنشئ طلب عروض أولًا.";
                return;
            }
            try
            {
                using var context = new AppDbContext();
                var comparisons = new SupplierQuoteService(context)
                    .Compare(OfficeActor.FromSession(), request.Id,
                        DateTime.Today);
                _quotes.ItemsSource = comparisons.Select(ToRow).ToList();
                int eligible = comparisons.Count(c => c.IsEligible);
                _status.Text =
                    $"عروض الطلب: {comparisons.Count}، المؤهل للترتيب: {eligible}. " +
                    "الاختيار والاعتماد لا ينشئان فاتورة ولا قيدًا ماليًا.";
            }
            catch (Exception ex)
            {
                _status.Text = ex.Message;
            }
        }

        private static QuoteRow ToRow(SupplierQuoteComparison c)
        {
            var q = c.Quote;
            return new QuoteRow(
                c, c.SupplierName,
                q.QuoteDate.ToString("yyyy-MM-dd"),
                q.ValidUntil?.ToString("yyyy-MM-dd") ?? "غير مذكورة",
                Money(c.LinesTotal),
                q.TransportAmount.HasValue
                    ? Money(q.TransportAmount.Value) : "غير مذكور",
                q.TaxBasis == SupplierQuoteTaxBases.Excluded
                    ? q.TaxAmount.HasValue
                        ? $"غير شامل + {Money(q.TaxAmount.Value)}"
                        : "غير شامل — المبلغ غير مذكور"
                    : q.TaxBasis,
                q.DiscountAmount.HasValue
                    ? Money(q.DiscountAmount.Value) : "غير مذكور",
                c.LandedTotalText,
                c.LandedUnitPrice.HasValue
                    ? Money(c.LandedUnitPrice.Value) : "—",
                c.RankText + (c.IsFastestDelivery ? " • الأسرع توريدًا" : ""),
                c.DifferenceFromBest.HasValue
                    ? c.DifferenceFromBest.Value == 0
                        ? "الأفضل"
                        : $"+{Money(c.DifferenceFromBest.Value)} " +
                          $"({c.DifferencePercentFromBest:0.##}%)"
                    : "—",
                q.DeliveryDays.HasValue
                    ? $"{q.DeliveryDays.Value} يوم" : "غير مذكورة",
                q.PaymentTerms ?? "غير مذكورة",
                c.Issues.Count == 0 ? "—" : string.Join("؛ ", c.Issues));
        }

        private static string Money(decimal value) =>
            value.ToString("N2", CultureInfo.InvariantCulture) + " ج.م";

        private void NewRequest()
        {
            try
            {
                using var context = new AppDbContext();
                var projects = context.SiteProjects.AsNoTracking()
                    .OrderBy(p => p.ProjectName)
                    .Select(p => new { p.Id, p.ProjectName }).ToList();
                string[] projectOptions = new[] { "— بلا مشروع —" }
                    .Concat(projects.Select(p => $"{p.Id}: {p.ProjectName}"))
                    .ToArray();
                var dialog = new OfficeInputDialog("طلب عروض جديد",
                    new (string, string, string?, string[]?, bool, bool)[]
                    {
                        ("item", "البند", null, null, false, false),
                        ("spec", "المواصفة كما ستُطلب من كل الموردين", null, null, false, true),
                        ("quantity", "الكمية", "1", null, false, false),
                        ("unit", "الوحدة (واحدة لكل العروض — لا تحويل)", null, null, false, false),
                        ("needed", "تاريخ الاحتياج", null, null, true, false),
                        ("project", "مشروع الموقع (اختياري)", projectOptions[0], projectOptions, false, false),
                        ("notes", "ملاحظات", null, null, false, true)
                    })
                { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() != true)
                    return;
                new SupplierQuoteService(context).CreateRequest(
                    OfficeActor.FromSession(),
                    new SupplierQuoteRequestInput(
                        dialog.Text("item"), dialog.Text("spec"),
                        OfficeInputDialog.RequiredDecimal(
                            dialog.Text("quantity"), "الكمية"),
                        dialog.Text("unit"), dialog.Date("needed"),
                        ParseOptionId(dialog.Choice("project")),
                        null, dialog.Text("notes")));
                Refresh();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private SupplierQuoteInput? QuoteDialog(
            SupplierQuoteRequest request, SupplierQuote? existing,
            IReadOnlyList<SupplierQuoteLine>? existingLines)
        {
            using var context = new AppDbContext();
            var suppliers = context.SuppliersOrContractors.AsNoTracking()
                .OrderBy(s => s.Name)
                .Select(s => new { s.ID, s.Name }).ToList();
            if (suppliers.Count == 0)
                throw new InvalidOperationException(
                    "لا موردين مسجلين؛ أضف المورد من صفحة الموردين أولًا.");
            string[] supplierOptions = suppliers
                .Select(s => $"{s.ID}: {s.Name}").ToArray();
            string linesText = existingLines is { Count: > 0 }
                ? string.Join("\n", existingLines.Select(l =>
                    $"{l.Description} | {l.Unit} | " +
                    $"{l.Quantity.ToString(CultureInfo.InvariantCulture)} | " +
                    $"{l.UnitPrice.ToString(CultureInfo.InvariantCulture)}"))
                : $"{request.ItemName} | {request.Unit} | " +
                  $"{request.Quantity.ToString(CultureInfo.InvariantCulture)} | ";
            var dialog = new OfficeInputDialog(
                existing == null ? "إضافة عرض مورد" : "تعديل/إصدار عرض",
                new (string, string, string?, string[]?, bool, bool)[]
                {
                    ("supplier", "المورد",
                        OptionFor(supplierOptions, existing?.SupplierId),
                        supplierOptions, false, false),
                    ("date", "تاريخ العرض",
                        (existing?.QuoteDate ?? DateTime.Today)
                            .ToString("yyyy-MM-dd"), null, true, false),
                    ("number", "رقم عرض المورد (اختياري)",
                        existing?.SupplierQuoteNumber, null, false, false),
                    ("valid", "صالح حتى (فارغ = غير مذكورة)",
                        existing?.ValidUntil?.ToString("yyyy-MM-dd"),
                        null, true, false),
                    ("transport", "النقل (فارغ = غير مذكور، 0 = شامل)",
                        existing?.TransportAmount?.ToString(
                            CultureInfo.InvariantCulture),
                        null, false, false),
                    ("taxbasis", "أساس الضريبة",
                        existing?.TaxBasis ?? SupplierQuoteTaxBases.NotStated,
                        SupplierQuoteTaxBases.All, false, false),
                    ("tax", "مبلغ الضريبة إن غير شامل (فارغ = غير مذكور)",
                        existing?.TaxAmount?.ToString(
                            CultureInfo.InvariantCulture),
                        null, false, false),
                    ("discount", "الخصم (فارغ = غير مذكور، 0 = لا خصم)",
                        existing?.DiscountAmount?.ToString(
                            CultureInfo.InvariantCulture),
                        null, false, false),
                    ("delivery", "مدة التوريد بالأيام (فارغ = غير مذكورة)",
                        existing?.DeliveryDays?.ToString(),
                        null, false, false),
                    ("payment", "شروط الدفع كما وردت",
                        existing?.PaymentTerms, null, false, false),
                    ("file", "مرجع ملف العرض (اختياري)",
                        existing?.FileReference, null, false, false),
                    ("lines",
                        "السطور — سطر لكل بند: الوصف | الوحدة | الكمية | سعر الوحدة",
                        linesText, null, false, true),
                    ("notes", "ملاحظات", existing?.Notes, null, false, true)
                })
            { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true)
                return null;
            return new SupplierQuoteInput(
                ParseOptionId(dialog.Choice("supplier"))
                    ?? throw new InvalidOperationException("اختر المورد."),
                dialog.Date("date") ?? DateTime.Today,
                dialog.Text("number"), dialog.Date("valid"),
                OfficeInputDialog.OptionalDecimal(dialog.Text("transport")),
                dialog.Choice("taxbasis"),
                OfficeInputDialog.OptionalDecimal(dialog.Text("tax")),
                OfficeInputDialog.OptionalDecimal(dialog.Text("discount")),
                OfficeInputDialog.OptionalInt(dialog.Text("delivery")),
                dialog.Text("payment"), dialog.Text("file"),
                dialog.Text("notes"), ParseLines(dialog.Text("lines")));
        }

        private static List<SupplierQuoteLineInput> ParseLines(string text)
        {
            var lines = new List<SupplierQuoteLineInput>();
            foreach (string raw in text.Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                string[] parts = raw.Split('|');
                if (parts.Length != 4)
                    throw new InvalidOperationException(
                        $"سطر غير مفهوم: «{raw.Trim()}» — الصيغة: الوصف | الوحدة | الكمية | سعر الوحدة.");
                lines.Add(new SupplierQuoteLineInput(
                    parts[0].Trim(), parts[1].Trim(),
                    OfficeInputDialog.RequiredDecimal(parts[2], "كمية السطر"),
                    OfficeInputDialog.RequiredDecimal(parts[3], "سعر الوحدة")));
            }
            return lines;
        }

        private void AddQuote()
        {
            var request = SelectedRequest();
            if (request == null) { NeedRequest(); return; }
            try
            {
                var input = QuoteDialog(request, null, null);
                if (input == null) return;
                using var context = new AppDbContext();
                new SupplierQuoteService(context).AddQuote(
                    OfficeActor.FromSession(), request.Id, input);
                Refresh();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private void EditQuote() => EditOrSupersede(supersede: false);
        private void Supersede() => EditOrSupersede(supersede: true);

        private void EditOrSupersede(bool supersede)
        {
            var request = SelectedRequest();
            var selected = SelectedQuote();
            if (request == null || selected == null)
            {
                NeedRequest();
                return;
            }
            try
            {
                using var context = new AppDbContext();
                var service = new SupplierQuoteService(context);
                var offer = service.LoadOffers(
                        OfficeActor.FromSession(), request.Id)
                    .First(o => o.Quote.Id == selected.Quote.Id);
                var input = QuoteDialog(request, offer.Quote, offer.Lines);
                if (input == null) return;
                if (supersede)
                    service.SupersedeQuote(
                        OfficeActor.FromSession(), selected.Quote.Id, input);
                else
                    service.EditQuote(
                        OfficeActor.FromSession(), selected.Quote.Id, input);
                Refresh();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private void Approve()
        {
            var request = SelectedRequest();
            var selected = SelectedQuote();
            if (request == null || selected == null)
            {
                NeedRequest();
                return;
            }
            try
            {
                using var context = new AppDbContext();
                var service = new SupplierQuoteService(context);
                var actor = OfficeActor.FromSession();
                bool otherApprover = service.HasOtherApprover(actor.UserKey);
                var dialog = new OfficeInputDialog("اعتماد اختيار العرض",
                    new (string, string, string?, string[]?, bool, bool)[]
                    {
                        ("reason", "سبب الاختيار (إلزامي)", null, null, false, true),
                        ("self",
                            otherApprover
                                ? "سبب الاعتماد الذاتي — يوجد معتمد آخر متاح فسيُرفض الاعتماد الذاتي"
                                : "سبب الاعتماد الذاتي (لا معتمد آخر متاح — إلزامي إن كنت منشئ الطلب/العرض)",
                            null, null, false, true)
                    })
                { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() != true)
                    return;
                service.ApproveDecision(actor, request.Id,
                    selected.Quote.Id, dialog.Text("reason"),
                    dialog.Text("self"), DateTime.Today);
                Refresh();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        /// <summary>
        /// اقتراح تحديث دفتر الأسعار بعد الاعتماد فقط وبتأكيد
        /// صريح — الدفتر محلي غير متزامن، والمقارنة لم تقرأه.
        /// </summary>
        private void SuggestPriceBook()
        {
            var request = SelectedRequest();
            if (request == null) { NeedRequest(); return; }
            try
            {
                if (request.State != SupplierQuoteRequestStates.Decided
                    || !request.SelectedQuoteId.HasValue)
                    throw new InvalidOperationException(
                        "اقتراح تحديث الدفتر بعد اعتماد اختيار عرض فقط.");
                using var context = new AppDbContext();
                var comparison = new SupplierQuoteService(context)
                    .Compare(OfficeActor.FromSession(), request.Id,
                        DateTime.Today)
                    .FirstOrDefault(c =>
                        c.Quote.Id == request.SelectedQuoteId.Value)
                    ?? throw new InvalidOperationException(
                        "العرض المعتمد غير موجود في المقارنة.");
                if (!comparison.LandedUnitPrice.HasValue)
                    throw new InvalidOperationException(
                        "لا سعر وحدة واصل مكتمل للعرض المعتمد.");
                decimal price = comparison.LandedUnitPrice.Value;
                string source =
                    $"عرض {comparison.SupplierName} المعتمد " +
                    $"{comparison.Quote.QuoteDate:yyyy-MM-dd} " +
                    $"(طلب عروض #{request.Id})";
                var confirm = MessageBox.Show(Window.GetWindow(this),
                    $"تحديث دفتر الأسعار المحلي (غير المتزامن بين الأجهزة) " +
                    $"ببند «{request.ItemName}» بسعر وحدة واصل {Money(price)} " +
                    $"لكل {request.Unit}؟\nالمصدر: {source}",
                    "اقتراح تحديث دفتر الأسعار",
                    MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes)
                    return;
                var book = new PriceBookService();
                var existing = book.GetAll().FirstOrDefault(i =>
                    string.Equals(i.NameAr.Trim(), request.ItemName.Trim(),
                        StringComparison.OrdinalIgnoreCase)
                    && string.Equals(i.UnitAr.Trim(), request.Unit.Trim(),
                        StringComparison.OrdinalIgnoreCase));
                bool done = existing != null
                    ? book.SetPrice(existing.Key, (double)price,
                        request.ItemName, request.Unit, source)
                    : book.AddCustomItem(request.ItemName, request.Unit,
                        (double)price, source) != null;
                _status.Text = done
                    ? "حُدّث دفتر الأسعار المحلي بسعر العرض المعتمد ومصدره."
                    : "لم يتغير دفتر الأسعار (نفس السعر أو رفض صلاحية التعديل).";
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private void CloseRequest() => ReasonAction(close: true);
        private void Reopen() => ReasonAction(close: false);

        private void ReasonAction(bool close)
        {
            var request = SelectedRequest();
            if (request == null) { NeedRequest(); return; }
            try
            {
                var dialog = new OfficeInputDialog(
                    close ? "إغلاق طلب عروض" : "إعادة فتح طلب عروض",
                    new (string, string, string?, string[]?, bool, bool)[]
                    {
                        ("reason", "السبب (إلزامي)", null, null, false, true)
                    })
                { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() != true)
                    return;
                using var context = new AppDbContext();
                var service = new SupplierQuoteService(context);
                if (close)
                    service.CloseRequest(OfficeActor.FromSession(),
                        request.Id, dialog.Text("reason"));
                else
                    service.ReopenRequest(OfficeActor.FromSession(),
                        request.Id, dialog.Text("reason"));
                Refresh();
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private void History()
        {
            var request = SelectedRequest();
            if (request == null) { NeedRequest(); return; }
            try
            {
                using var context = new AppDbContext();
                var events = new SupplierQuoteService(context)
                    .History(OfficeActor.FromSession(), request.Id);
                string text = events.Count == 0
                    ? "لا أحداث مسجلة."
                    : string.Join("\n", events.Select(e =>
                        $"{e.OccurredAtUtc:yyyy-MM-dd HH:mm} — " +
                        $"{SupplierQuoteEventTypes.DisplayName(e.EventType)} — " +
                        $"{e.ActorUsername ?? "—"}" +
                        (e.IsSelfApproval ? " — اعتماد ذاتي" : "") +
                        (string.IsNullOrWhiteSpace(e.Reason)
                            ? "" : $" — {e.Reason}")));
                MessageBox.Show(Window.GetWindow(this), text,
                    $"تاريخ طلب: {request.ItemName}",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private static string? OptionFor(string[] options, int? id) =>
            id.HasValue
                ? options.FirstOrDefault(
                    o => o.StartsWith($"{id.Value}:", StringComparison.Ordinal))
                    ?? options[0]
                : options[0];

        private static int? ParseOptionId(string choice)
        {
            int colon = choice.IndexOf(':');
            return colon > 0
                && int.TryParse(choice[..colon], out int id)
                ? id : null;
        }

        private void NeedRequest() =>
            MessageBox.Show(Window.GetWindow(this),
                "اختر طلبًا وعرضًا من الجدولين أولًا.", "عروض الموردين",
                MessageBoxButton.OK, MessageBoxImage.Information);

        private void ShowError(Exception ex) =>
            MessageBox.Show(Window.GetWindow(this), ex.Message,
                "عروض الموردين",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>غلاف نافذة كلاسيكي لمحتوى عروض الموردين.</summary>
    public sealed class SupplierQuotesWindow : Window
    {
        public SupplierQuotesContent HostedContent { get; }

        public SupplierQuotesWindow(int? requestId = null)
        {
            Title = "عروض الموردين";
            FlowDirection = FlowDirection.RightToLeft;
            Width = 1400;
            Height = 820;
            HostedContent = new SupplierQuotesContent(requestId);
            Content = HostedContent;
            HostedContent.RegisterStandaloneLeaveGuard(this);
            Closed += (_, _) => HostedContent.Cleanup();
        }
    }
}
