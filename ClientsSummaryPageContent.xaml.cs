using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    public partial class ClientsSummaryPageContent : UserControl, ICompanyInfoContainer
    {
        private readonly AppDbContext _context;
        private ObservableCollection<ClientSummary> _clientsSummaries = new ObservableCollection<ClientSummary>();
        private ObservableCollection<ClientSummary> _filteredSummaries = new ObservableCollection<ClientSummary>();
        private bool _exportOrPrintInProgress;

        public ClientsSummaryPageContent() : this(null)
        {
        }

        /// <summary>
        /// محتوى مستضاف في Shell (أو wrapper التوافق): عميل محدد
        /// مسبقًا من رابط عميق يُحدَّد صفّه في الجدول؛ القائمة
        /// كاملة كما هي بلا فلتر خفي. بلا معرف أو بمعرف غير
        /// موجود تظهر القائمة بلا تحديد.
        /// </summary>
        public ClientsSummaryPageContent(int? preselectedClientId)
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            ClientsDataGrid.ItemsSource = _filteredSummaries;
            LoadData();
            RefreshCompanyInfo();

            if (preselectedClientId.HasValue)
            {
                var preselected = _filteredSummaries.FirstOrDefault(
                    row => row.ClientId == preselectedClientId.Value);
                if (preselected != null)
                {
                    ClientsDataGrid.SelectedItem = preselected;
                    ClientsDataGrid.ScrollIntoView(preselected);
                }
            }
        }

        /// <summary>
        /// مغادرة المحتوى (إغلاق wrapper التوافق أو تبديل محتوى
        /// Shell): نفس تنظيف إغلاق النافذة القديم — التخلص من
        /// السياق المشترك حتى لا تبقى قيم قديمة للفتحة التالية.
        /// </summary>
        internal void OnHostLeaving()
        {
            DbContextManager.DisposeSharedContext();
        }

        public void RefreshCompanyInfo()
        {
            try
            {
                if (SettingsManager.CurrentSettings != null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.CompanyName))
                {
                    var host = Window.GetWindow(this);
                    if (host != null)
                        host.Title = $"ملخص العملاء - {SettingsManager.CurrentSettings.CompanyName}";
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error refreshing company info: {ex.Message}");
            }
        }

        /// <summary>
        /// استعلام ملخصات كل العملاء من قاعدة البيانات الآن (لقطة طازجة،
        /// بلا تتبع EF حتى لا تعود قيم عميل قديمة من ذاكرة السياق المشترك).
        /// التعريفات: الوارد = Income،
        /// المنصرف = Expense + CostOfPurchase + أتعاب الإشراف المستحقة
        /// (SupervisionFeeAccrual عن خامات دفعها العميل مباشرة — قيمة
        /// الخامات نفسها خارج الرصيد)، الرصيد = الوارد − المنصرف،
        /// وكلها تراكمية لكل الفترات (لا فلتر فترة في هذه الشاشة).
        /// </summary>
        private List<ClientSummary> QueryAllSummaries()
        {
            var clients = _context.Clients.AsNoTracking().OrderBy(c => c.OwnerName).ToList();

            // تجميع واحد بدل استعلامين لكل عميل — نفس التعريف والأرقام
            var incomeByClient = _context.Transactions
                .Where(t => t.ClientId != null && t.Type == TransactionType.Income)
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                .ToList()
                .ToDictionary(x => x.ClientId, x => x.Total);
            var expenseByClient = _context.Transactions
                .Where(t => t.ClientId != null &&
                            (t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase
                             || t.Type == TransactionType.SupervisionFeeAccrual))
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                .ToList()
                .ToDictionary(x => x.ClientId, x => x.Total);

            var summaries = new List<ClientSummary>(clients.Count);
            foreach (var client in clients)
            {
                decimal totalIncome = incomeByClient.TryGetValue(client.ID, out var inc) ? inc : 0m;
                decimal totalExpense = expenseByClient.TryGetValue(client.ID, out var exp) ? exp : 0m;

                summaries.Add(new ClientSummary
                {
                    ClientId = client.ID,
                    OwnerName = client.OwnerName ?? string.Empty,
                    ClientCode = client.ClientCode ?? string.Empty,
                    PieceNumber = client.PieceNumber ?? string.Empty,
                    NeighborhoodNumber = client.NeighborhoodNumber ?? string.Empty,
                    DistrictNumber = client.DistrictNumber ?? string.Empty,
                    TotalIncome = totalIncome,
                    TotalExpense = totalExpense,
                    Balance = totalIncome - totalExpense
                });
            }
            return summaries;
        }

        private void LoadData()
        {
            try
            {
                ReplaceSummaries(QueryAllSummaries());
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ReplaceSummaries(List<ClientSummary> summaries)
        {
            _clientsSummaries.Clear();
            foreach (var summary in summaries)
                _clientsSummaries.Add(summary);
            ApplyFilter(SearchTextBox.Text);
            CalculateTotals();
        }

        private void ApplyFilter(string searchText)
        {
            _filteredSummaries.Clear();
            foreach (var item in _clientsSummaries.Where(c =>
                         ClientsSummaryReportBuilder.MatchesSearch(c, searchText)))
            {
                _filteredSummaries.Add(item);
            }
        }

        private void CalculateTotals()
        {
            decimal totalIncome = _filteredSummaries.Sum(c => c.TotalIncome);
            decimal totalExpense = _filteredSummaries.Sum(c => c.TotalExpense);
            decimal totalBalance = _filteredSummaries.Sum(c => c.Balance);

            DisplayedCountText.Text = $"المعروض: {_filteredSummaries.Count} من {_clientsSummaries.Count} عميل — الإجماليات للمعروض";
            TotalIncomeText.Text = $"{totalIncome:N2}";
            TotalExpenseText.Text = $"{totalExpense:N2}";
            TotalBalanceText.Text = $"{totalBalance:N2}";
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter(SearchTextBox.Text);
            CalculateTotals();
        }

        /// <summary>
        /// لقطة واحدة لحظة الضغط: إعادة استعلام من قاعدة البيانات، ثم تطبيق
        /// فلتر البحث المطبق فعلًا في الشاشة وترتيب الجدول الحالي، وبناء
        /// مستند التقرير الموحد منها. الشاشة نفسها تُحدَّث من اللقطة ذاتها
        /// حتى لا يختلف المُصدَّر/المطبوع عما يراه المستخدم بعد الضغط.
        /// </summary>
        private ReportDocument BuildSnapshotDocument()
        {
            var searchText = SearchTextBox.Text?.Trim() ?? string.Empty;
            var sort = CaptureGridSort();

            var all = QueryAllSummaries();
            ReplaceSummaries(all);

            var filtered = all
                .Where(c => ClientsSummaryReportBuilder.MatchesSearch(c, searchText))
                .ToList();
            var (ordered, sortText) = ClientsSummaryReportBuilder.ApplySort(filtered, sort);

            return ClientsSummaryReportBuilder.Build(
                ordered,
                totalClientsCount: all.Count,
                searchText: searchText,
                sortText: sortText,
                officeName: CompanyInfoService.CompanyName,
                logoPath: CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                issuedAt: DateTime.Now);
        }

        /// <summary>ترتيب الجدول كما طبّقه المستخدم فعلًا (نقر رأس عمود)، إن وُجد.</summary>
        private List<(string Property, bool Descending)> CaptureGridSort()
        {
            var result = new List<(string, bool)>();
            var view = CollectionViewSource.GetDefaultView(ClientsDataGrid.ItemsSource);
            if (view == null)
                return result;
            foreach (SortDescription description in view.SortDescriptions)
            {
                if (!string.IsNullOrWhiteSpace(description.PropertyName))
                    result.Add((description.PropertyName,
                        description.Direction == ListSortDirection.Descending));
            }
            return result;
        }

        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            try
            {
                var document = BuildSnapshotDocument();
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ في التصدير",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        /// <summary>
        /// طباعة الملخص عبر نافذة الطباعة الجديدة: معاينة BuildGeneric
        /// من مستند النواة نفسه (نفس فلاتر وترتيب الشاشة لحظة الضغط)،
        /// وطباعة مباشرة على طابعة مختارة بسياق تدقيق Print، وحفظ من
        /// النافذة بسياق Export — لا PDF مؤقت ولا ShellPrintService.
        /// التصدير من زر «تصدير» يبقى كما هو بصيغه.
        /// </summary>
        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            try
            {
                var document = BuildSnapshotDocument();
                var window = new Views.PrintPreviewWindow(
                    document,
                    ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print),
                    ExportAuditRecorder.FromDocument(document, ExportAuditAction.Export),
                    mode => ReceiptFlowDocumentBuilder.BuildGeneric(document, mode),
                    title: document.Header.Title)
                {
                    Owner = Window.GetWindow(this)
                };
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء الطباعة: {ex.Message}", "خطأ في الطباعة",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        // كلاس مساعد لعرض البيانات في DataGrid وبناء التقرير
        public class ClientSummary
        {
            public int ClientId { get; set; }
            public string OwnerName { get; set; } = string.Empty;
            public string ClientCode { get; set; } = string.Empty;
            public string PieceNumber { get; set; } = string.Empty;
            public string NeighborhoodNumber { get; set; } = string.Empty;
            public string DistrictNumber { get; set; } = string.Empty;
            public decimal TotalIncome { get; set; }
            public decimal TotalExpense { get; set; }
            public decimal Balance { get; set; }
        }
    }

    /// <summary>
    /// بناء مستند «ملخص أرصدة العملاء» الموحد من لقطة صفوف جاهزة — منطق
    /// خالص بلا واجهة ولا قاعدة بيانات حتى يُختبر ببيانات اصطناعية.
    /// نفس المستند يغذي Excel/HTML/PDF/CSV والطباعة عبر نواة التصدير.
    /// </summary>
    public static class ClientsSummaryReportBuilder
    {
        public const string ReportTitle = "ملخص أرصدة العملاء";
        public const string CumulativePeriodText = "أرصدة تراكمية - كل الفترات";

        /// <summary>
        /// فلتر بحث الشاشة الوحيد (لا حالة/أرشفة/فترة في هذه الشاشة):
        /// مطابقة البحث الشامل الموحدة (تطبيع عربي على الطرفين:
        /// «أحمد بركات» يطابق المخزّن «احمد بركات») في
        /// الاسم/الكود/القطعة/الحي/المجاورة، وكل كلمات البحث AND.
        /// </summary>
        public static bool MatchesSearch(ClientsSummaryPageContent.ClientSummary client, string? searchText) =>
            GlobalSearchService.MatchesListQuery(
                new[]
                {
                    client.OwnerName, client.ClientCode, client.PieceNumber,
                    client.NeighborhoodNumber, client.DistrictNumber
                },
                searchText);

        private static readonly Dictionary<string, (string Label, Func<ClientsSummaryPageContent.ClientSummary, object> Key)> SortKeys =
            new()
            {
                ["OwnerName"] = ("اسم العميل", c => c.OwnerName),
                ["ClientCode"] = ("الكود", c => c.ClientCode),
                ["PieceNumber"] = ("رقم القطعة", c => c.PieceNumber),
                // كما في إدارة العملاء: الحي DistrictNumber
                // والمجاورة NeighborhoodNumber — لا يُقلبان هنا
                ["DistrictNumber"] = ("الحي", c => c.DistrictNumber),
                ["NeighborhoodNumber"] = ("المجاورة", c => c.NeighborhoodNumber),
                ["TotalIncome"] = ("الوارد", c => c.TotalIncome),
                ["TotalExpense"] = ("المنصرف", c => c.TotalExpense),
                ["Balance"] = ("الرصيد الحالي", c => c.Balance),
            };

        private sealed class SortKeyComparer : IComparer<object>
        {
            public int Compare(object? x, object? y) => (x, y) switch
            {
                (string a, string b) => string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase),
                (decimal a, decimal b) => a.CompareTo(b),
                _ => string.Compare(x?.ToString(), y?.ToString(), StringComparison.CurrentCultureIgnoreCase)
            };
        }

        /// <summary>
        /// تطبيق ترتيب الجدول المطبق فعلًا على صفوف اللقطة، مع نص وصفي
        /// للترويسة. بلا ترتيب مستخدم يبقى ترتيب الاستعلام (الاسم تصاعديًا).
        /// </summary>
        public static (List<ClientsSummaryPageContent.ClientSummary> Ordered, string SortText) ApplySort(
            IReadOnlyList<ClientsSummaryPageContent.ClientSummary> rows,
            IReadOnlyList<(string Property, bool Descending)> sort)
        {
            var applicable = sort.Where(s => SortKeys.ContainsKey(s.Property)).ToList();
            if (applicable.Count == 0)
                return (rows.ToList(), "اسم العميل (تصاعدي)");

            IOrderedEnumerable<ClientsSummaryPageContent.ClientSummary>? ordered = null;
            foreach (var (property, descending) in applicable)
            {
                var key = SortKeys[property].Key;
                ordered = ordered == null
                    ? (descending
                        ? rows.OrderByDescending(key, new SortKeyComparer())
                        : rows.OrderBy(key, new SortKeyComparer()))
                    : (descending
                        ? ordered.ThenByDescending(key, new SortKeyComparer())
                        : ordered.ThenBy(key, new SortKeyComparer()));
            }

            var sortText = string.Join("، ثم ", applicable.Select(s =>
                $"{SortKeys[s.Property].Label} ({(s.Descending ? "تنازلي" : "تصاعدي")})"));
            return (ordered!.ToList(), sortText);
        }

        public static ReportDocument Build(
            IReadOnlyList<ClientsSummaryPageContent.ClientSummary> rows,
            int totalClientsCount,
            string? searchText,
            string sortText,
            string? officeName,
            string? logoPath,
            DateTime issuedAt)
        {
            var search = searchText?.Trim() ?? string.Empty;
            var hasSearch = search.Length > 0;

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
                    // نوع التقرير يدخل اسم الملف: الفلتر والعدد يظهران فيه
                    ReportType = hasSearch
                        ? $"{ReportTitle} - بحث {search} - {rows.Count} عميل"
                        : $"{ReportTitle} - {rows.Count} عميل",
                    Title = ReportTitle,
                    PeriodText = CumulativePeriodText,
                    AppliedFilters = new List<string>
                    {
                        hasSearch
                            ? $"البحث: «{search}» (الاسم/الكود/القطعة/الحي/المجاورة)"
                            : "البحث: بدون بحث — كل العملاء",
                        $"عدد العملاء في التقرير: {rows.Count} من إجمالي {totalClientsCount} عميل",
                        $"الترتيب: {sortText}"
                    },
                    IssuedAt = issuedAt
                }
            };

            var table = new TableSection
            {
                Title = ReportTitle,
                SheetName = ReportTitle,
                EmptyText = hasSearch
                    ? $"لا يوجد عملاء مطابقون لبحث «{search}»."
                    : "لا يوجد عملاء مسجلون.",
                Columns = new List<ReportColumn>
                {
                    new("ownerName", "اسم العميل", ReportValueKind.Text, 34),
                    new("clientCode", "الكود", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("pieceNumber", "رقم القطعة", ReportValueKind.Text, 13, ReportAlignment.Center),
                    new("districtNumber", "الحي", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("neighborhoodNumber", "المجاورة", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("totalIncome", "الوارد", ReportValueKind.Money, 17, ReportAlignment.Center, isSummable: true),
                    new("totalExpense", "المنصرف", ReportValueKind.Money, 17, ReportAlignment.Center, isSummable: true),
                    new("balance", "الرصيد الحالي", ReportValueKind.Money, 17, ReportAlignment.Center, isSummable: true),
                }
            };

            foreach (var client in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(client.OwnerName),
                    ReportValue.FromText(client.ClientCode),
                    ReportValue.FromText(client.PieceNumber),
                    // الحي DistrictNumber ثم المجاورة NeighborhoodNumber
                    ReportValue.FromText(client.DistrictNumber),
                    ReportValue.FromText(client.NeighborhoodNumber),
                    ReportValue.FromMoney(client.TotalIncome),
                    ReportValue.FromMoney(client.TotalExpense),
                    ReportValue.FromMoney(client.Balance)));
            }

            if (rows.Count > 0)
            {
                // صف إجمالي مباشرة بعد البيانات؛ خلايا المال فارغة عمدًا
                // لتبني نواة Excel صيغ SUM حية، وباقي الصيغ تعرض المجموع
                // المحسوب من صفوف البيانات نفسها.
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText($"الإجمالي ({rows.Count} عميل)"),
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty));
            }

            document.Sections.Add(table);
            document.Sections.Add(new TextSection
            {
                Title = "تعريفات",
                // نفس ورقة الجدول في Excel بدل ورقة ثانية بترويسة مكررة
                SheetName = ReportTitle,
                Paragraphs = new List<string>
                {
                    "الوارد = مجموع معاملات الدخل لكل عميل، والمنصرف = المصروفات + تكلفة المشتريات + أتعاب الإشراف المستحقة عن خامات دفعها العميل مباشرة (قيمة الخامات نفسها خارج الرصيد)، " +
                    "والرصيد الحالي = الوارد − المنصرف. الأرصدة تراكمية لكل الفترات حتى تاريخ الإصدار، " +
                    "والإجماليات محسوبة من العملاء الظاهرين في هذا التقرير فقط."
                }
            });

            return document;
        }
    }
}
