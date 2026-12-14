using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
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
    public partial class ClientsSummaryPage : Window, ICompanyInfoContainer
    {
        private void BackToReportsCenter_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoReportsCenter(this);

        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoHome(this);

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        private readonly AppDbContext _context;
        private ObservableCollection<ClientSummary> _clientsSummaries = new ObservableCollection<ClientSummary>();
        private ObservableCollection<ClientSummary> _filteredSummaries = new ObservableCollection<ClientSummary>();
        private bool _exportOrPrintInProgress;

        public ClientsSummaryPage()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            ClientsDataGrid.ItemsSource = _filteredSummaries;
            LoadData();
            RefreshCompanyInfo();

            this.Closing += ClientsSummaryPage_Closing;
        }

        private void ClientsSummaryPage_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            DbContextManager.DisposeSharedContext();
        }

        public void RefreshCompanyInfo()
        {
            try
            {
                if (SettingsManager.CurrentSettings != null && !string.IsNullOrEmpty(SettingsManager.CurrentSettings.CompanyName))
                {
                    this.Title = $"ملخص العملاء - {SettingsManager.CurrentSettings.CompanyName}";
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
        /// الطباعة من نفس مستند التقرير: يُولَّد PDF (رأس جدول مكرر وترويسة
        /// في كل صفحة من نواة التصدير) ويُرسل للطابعة الافتراضية عبر
        /// التطبيق المقترن بملفات PDF في النظام — لا FlowDocument منفصل.
        /// </summary>
        private async void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            string? tempPath = null;
            try
            {
                var document = BuildSnapshotDocument();
                tempPath = Path.Combine(Path.GetTempPath(),
                    $"TRIPLEA_ClientsSummary_{Guid.NewGuid():N}.pdf");

                var result = await new ExportService()
                    .GenerateAsync(document, ExportFormat.Pdf, tempPath,
                        auditContext: ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print));
                if (!result.Success || result.FilePath == null)
                {
                    MessageBox.Show(result.ErrorMessage ?? "تعذّر إنشاء ملف الطباعة.",
                        "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                tempPath = result.FilePath;
                // الإرسال قد ينتظر التطبيق المقترن — لا نعلّق واجهة المستخدم
                await Task.Run(() => ShellPrintService.PrintFile(tempPath, copies: 1,
                        auditContext: ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print)));

                var cleanupNote = TryDeleteTempFile(tempPath)
                    ? string.Empty
                    : $"\nلم يُحذف الملف المؤقت لأن التطبيق المقترن قد يكون ما زال يستخدمه؛ مكانه:\n{tempPath}\nويمكن حذفه بعد انتهاء الطباعة.";
                MessageBox.Show(
                    "تم إرسال ملخص أرصدة العملاء إلى الطابعة الافتراضية عبر التطبيق المقترن بملفات PDF في النظام." + cleanupNote,
                    "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                var note = tempPath != null && File.Exists(tempPath)
                    ? $"\nالملف المؤقت موجود في:\n{tempPath}"
                    : string.Empty;
                MessageBox.Show($"حدث خطأ أثناء الطباعة: {ex.Message}{note}",
                    "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private static bool TryDeleteTempFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return true;
            }
            catch
            {
                return false;
            }
        }

        // كلاس مساعد لعرض البيانات في DataGrid وبناء التقرير
        public class ClientSummary
        {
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
        /// احتواء نصي في الاسم/الكود/القطعة/الحي/المجاورة.
        /// </summary>
        public static bool MatchesSearch(ClientsSummaryPage.ClientSummary client, string? searchText)
        {
            if (string.IsNullOrWhiteSpace(searchText))
                return true;
            var needle = searchText.Trim();
            return client.OwnerName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || client.ClientCode.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || client.PieceNumber.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || client.NeighborhoodNumber.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || client.DistrictNumber.Contains(needle, StringComparison.OrdinalIgnoreCase);
        }

        private static readonly Dictionary<string, (string Label, Func<ClientsSummaryPage.ClientSummary, object> Key)> SortKeys =
            new()
            {
                ["OwnerName"] = ("اسم العميل", c => c.OwnerName),
                ["ClientCode"] = ("الكود", c => c.ClientCode),
                ["PieceNumber"] = ("رقم القطعة", c => c.PieceNumber),
                ["NeighborhoodNumber"] = ("الحي", c => c.NeighborhoodNumber),
                ["DistrictNumber"] = ("المجاورة", c => c.DistrictNumber),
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
        public static (List<ClientsSummaryPage.ClientSummary> Ordered, string SortText) ApplySort(
            IReadOnlyList<ClientsSummaryPage.ClientSummary> rows,
            IReadOnlyList<(string Property, bool Descending)> sort)
        {
            var applicable = sort.Where(s => SortKeys.ContainsKey(s.Property)).ToList();
            if (applicable.Count == 0)
                return (rows.ToList(), "اسم العميل (تصاعدي)");

            IOrderedEnumerable<ClientsSummaryPage.ClientSummary>? ordered = null;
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
            IReadOnlyList<ClientsSummaryPage.ClientSummary> rows,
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
                    new("neighborhoodNumber", "الحي", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("districtNumber", "المجاورة", ReportValueKind.Text, 11, ReportAlignment.Center),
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
                    ReportValue.FromText(client.NeighborhoodNumber),
                    ReportValue.FromText(client.DistrictNumber),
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
