using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// التقارير المتقدمة — مرحلة 3 تصدير:
    /// لقطة واحدة لحظة الضغط (فترة واحدة تُقرأ مرة، إعادة استعلام من
    /// قاعدة البيانات، حساب كل الأقسام منها) تغذي الشاشة نفسها و
    /// ReportDocument واحدًا عبر ExportService (Excel/HTML/PDF وCSV
    /// إضافي) والطباعة (نافذة معاينة/طباعة من المستند نفسه). لا نسخ أرقام من نصوص
    /// الشاشة، لا ملف بفترتين، لا مسارات Excel/PDF/طباعة منفصلة.
    ///
    /// مصادر الأرقام (تعريف موحّد في FinancialSummaryService — بند 6،
    /// بلا توحيد صامت لاختلاف مصدر الجدول):
    /// - بطاقات النظرة العامة: حركات الخزينة TreasuryTransactions
    ///   بدخل موحّد ومصروفات الأساس التشغيلي Operating.
    /// - التحليل الشهري/الفئات/أهم العملاء والرسوم: المعاملات
    ///   Transactions بنفس التعريف — إجمالياتها قد تختلف عن البطاقات
    ///   لاختلاف مصدر الجدول، ويُصرَّح بذلك في الشاشة والمخرجات.
    /// - أهم الموردين وتفاصيل الفواتير: فواتير المشتريات
    ///   PurchaseInvoices؛ إجمالي فواتير المكتب للعلم ولا يُضاف
    ///   للمصروفات (مرتبطة بمعاملات CostOfPurchase — إضافتها
    ///   ازدواج). فواتير دفعها العميل مباشرة (Payer != Office)
    ///   ليست تكلفة مكتب ولا مديونية مورد: خارج إجمالي الفواتير
    ///   وأهم الموردين، وتظهر توثيقيًا بحالتها في التفاصيل وملخصها.
    /// - مرآة أتعاب الإشراف (SupervisionFeeAccrual) في المعاملات
    ///   ليست دخلًا ولا مصروفًا — الدخل هو الأتعاب المحصّلة فقط.
    /// </summary>
    public partial class AdvancedReportsWindowContent : ReportsAdminContentBase, INotifyPropertyChanged
    {
        private void BackToReportsCenter_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.ReportsCenter, null,
                () => new ReportsCenterWindow());
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home, null, () => new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e) =>
            ReportNavigation.ExitApp();

        // السياق المشترك يُقرأ عند كل استعمال لا يُلتقط مرة واحدة:
        // تصريف شاشة سابقة له عند إزالتها النهائية لا يكسر هذه
        // الشاشة، وGetSharedContext يعيد إنشاءه إن صُرّف.
        private AppDbContext _context => DbContextManager.GetSharedContext();
        private bool _exportOrPrintInProgress;
        private ObservableCollection<MonthlyData> _monthlyData = new();
        private ObservableCollection<CategoryData> _categoryData = new();
        private ObservableCollection<TopClientData> _topClientsData = new();
        private ObservableCollection<TopSupplierData> _topSuppliersData = new();
        private ObservableCollection<MonthlyAnalysisData> _monthlyAnalysisData = new();

        public ObservableCollection<MonthlyData> MonthlyData
        {
            get => _monthlyData;
            set { _monthlyData = value; OnPropertyChanged(); }
        }

        public ObservableCollection<CategoryData> CategoryData
        {
            get => _categoryData;
            set { _categoryData = value; OnPropertyChanged(); }
        }

        public ObservableCollection<TopClientData> TopClientsData
        {
            get => _topClientsData;
            set { _topClientsData = value; OnPropertyChanged(); }
        }

        public ObservableCollection<TopSupplierData> TopSuppliersData
        {
            get => _topSuppliersData;
            set { _topSuppliersData = value; OnPropertyChanged(); }
        }

        public ObservableCollection<MonthlyAnalysisData> MonthlyAnalysisData
        {
            get => _monthlyAnalysisData;
            set { _monthlyAnalysisData = value; OnPropertyChanged(); }
        }

        public AdvancedReportsWindowContent()
        {
            InitializeComponent();
            RegisterShellChrome(BackButton, HomeButton, ExitButton, ShellSidebar);
            SetUnsavedChangesTitle("التقارير المتقدمة");
            // بوابة فتح داخلية مطابقة لصلاحية المسار (ViewReports):
            // الاعتماد على بوابة مركز التقارير وحدها كان يترك الفتح
            // المباشر بلا حارس.
            GuardWindowPermissionOnLoad(AppPermission.ViewReports);

            FromDateDatePicker.SelectedDate = DateTime.Today.AddMonths(-12);
            ToDateDatePicker.SelectedDate = DateTime.Today;

            LoadReportData();
        }

        // كان في Closing للنافذة المستقلة؛ الآن يستدعيه الـwrapper عند
        // Closed، وداخل Shell لا يُستدعى إلا عند التخلص الصريح حتى لا
        // يفقد محتوى مُعاد استخدامه سياقه المشترك بمجرد التنقل.
        // لا تصريف للسياق المشترك عند الإزالة: صفحة تالية قد
        // تكون بُنيت أصلًا وتعمل عليه، ويُقرأ عند كل استعمال.
        public override void OnHostClosing()
        {
        }

        public override void RefreshOnActivate() => LoadReportData();

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            LoadReportData();
        }

        private void LoadReportData()
        {
            try
            {
                var snapshot = CaptureSnapshot();
                ApplySnapshot(AdvancedReportsReportBuilder.Compute(snapshot));
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تحميل بيانات التقرير", ex);
            }
        }

        /// <summary>
        /// لقطة واحدة: الفترة تُقرأ من الشاشة مرة واحدة، ثم إعادة استعلام
        /// الجداول الثلاثة بها (AsNoTracking وإسقاط DTO — قيم قاعدة
        /// البيانات الحالية لا كيانات متعقبة قديمة). كل قسم بعدها يُحسب
        /// من هذه اللقطة وحدها.
        /// </summary>
        private AdvancedReportsSnapshot CaptureSnapshot()
        {
            var (fromDate, toDateEnd) = GetValidDateRange();

            // تصنيف الصادر غير التشغيلي (شخصي/مسحوبات شركاء)
            // حتى لا يظهر مصروف تشغيل في بطاقات الخزينة هنا.
            var personalExpenseIds = _context.OfficeExpenses
                .AsNoTracking()
                .Where(e => e.ExpenseType == "شخصي")
                .Select(e => e.ID).ToHashSet();
            var partnerTreasuryIds = _context.PartnerCurrentEntries
                .AsNoTracking()
                .Where(e => e.Kind == PartnerCurrentEntryKind.Withdrawal
                            && e.TreasuryTransactionId.HasValue)
                .Select(e => e.TreasuryTransactionId!.Value).ToHashSet();
            var treasury = _context.TreasuryTransactions
                .AsNoTracking()
                .Where(t => t.Date >= fromDate && t.Date <= toDateEnd)
                .OrderBy(t => t.Date)
                .ToList()
                .Select(t => new AdvancedTreasuryRow
                {
                    Date = t.Date,
                    Type = t.Type,
                    Amount = t.Amount,
                    Description = t.Description,
                    IsNonOperatingOutflow =
                        FinancialSummaryService.IsNonOperatingTreasuryOutflow(
                            t, personalExpenseIds, partnerTreasuryIds)
                })
                .ToList();

            var transactions = _context.Transactions
                .AsNoTracking()
                .Where(t => t.Date >= fromDate && t.Date <= toDateEnd)
                .OrderBy(t => t.Date)
                .Select(t => new AdvancedTransactionRow
                {
                    Date = t.Date,
                    Type = t.Type,
                    Amount = t.Amount,
                    ClientId = t.ClientId,
                    ClientName = t.Client != null ? t.Client.OwnerName : null
                })
                .ToList();

            var invoices = _context.PurchaseInvoices
                .AsNoTracking()
                .Where(pi => pi.InvoiceDate >= fromDate && pi.InvoiceDate <= toDateEnd)
                .OrderBy(pi => pi.InvoiceDate)
                .Select(pi => new AdvancedInvoiceRow
                {
                    Date = pi.InvoiceDate,
                    InvoiceNumber = pi.InvoiceNumber,
                    SupplierId = pi.SupplierOrContractorId,
                    SupplierName = pi.SupplierOrContractor != null
                        ? pi.SupplierOrContractor.Name : null,
                    IsPaid = pi.IsPaid,
                    Payer = pi.Payer,
                    Notes = pi.Notes,
                    TotalAmount = pi.TotalAmount
                })
                .ToList();

            return new AdvancedReportsSnapshot
            {
                FromDate = fromDate.Date,
                ToDate = toDateEnd.Date,
                TreasuryRows = treasury,
                TransactionRows = transactions,
                InvoiceRows = invoices
            };
        }

        // الفترة كما طبّقها المستخدم فعلًا؛ نهاية اليوم الأخير كاملة لأن
        // الحركات تحمل مكوّن وقت. تاريخ بداية بعد النهاية يُبدَّل مع تنبيه
        // (سلوك الشاشة القائم — لم يُغيَّر صامتًا).
        private (DateTime fromDate, DateTime toDateEnd) GetValidDateRange()
        {
            var fromDate = FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12);
            var toDate = ToDateDatePicker.SelectedDate ?? DateTime.Today;

            if (fromDate > toDate)
            {
                MessageBox.Show("تاريخ البداية يجب أن يكون قبل تاريخ النهاية", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                (fromDate, toDate) = (toDate, fromDate);
            }

            return (fromDate.Date, toDate.Date.AddDays(1).AddTicks(-1));
        }

        /// <summary>الشاشة تُحدَّث من اللقطة نفسها التي يُبنى منها المُصدَّر.</summary>
        private void ApplySnapshot(AdvancedReportsAnalytics analytics)
        {
            // قرشين كالمخرجات — كانت البطاقات N0 فتختلف ظاهريًا عن الملف.
            TotalIncomeText.Text = $"{analytics.SummaryIncome:N2} ج.م";
            TotalExpenseText.Text = $"{analytics.SummaryExpense:N2} ج.م";
            NetProfitText.Text = $"{analytics.SummaryNet:N2} ج.م";
            NonOperatingOutflowText.Text =
                $"صادر غير تشغيلي (شخصي + مسحوبات شركاء): " +
                $"{analytics.SummaryNonOperatingOutflow:N2} ج.م — نقدي خارج " +
                "المصروفات التشغيلية والصافي التشغيلي أعلاه، وداخل رصيد الخزينة الرسمي";
            TotalTransactionsText.Text = analytics.SummaryTransactionCount.ToString();

            MonthlyData.Clear();
            foreach (var month in analytics.Monthly)
            {
                MonthlyData.Add(new MonthlyData
                {
                    Month = month.Month,
                    Income = month.Income,
                    Expense = month.Expense,
                    NetProfit = month.NetProfit
                });
            }

            // OxyPlot يمنع PlotModel واحدًا لعنصري PlotView — نموذج جديد
            // لكل عنصر من بيانات اللقطة نفسها.
            MonthlyChart.Model = AdvancedReportsReportBuilder.CreateMonthlyPlotModel(analytics.Monthly);
            MonthlyChart.Model.InvalidatePlot(true);
            MonthlyChart2.Model = AdvancedReportsReportBuilder.CreateMonthlyPlotModel(analytics.Monthly);
            MonthlyChart2.Model.InvalidatePlot(true);

            CategoryData.Clear();
            foreach (var category in analytics.Categories)
                CategoryData.Add(category);
            CategorySummaryDataGrid.ItemsSource = CategoryData;

            CategoryChart2.Model = AdvancedReportsReportBuilder.CreateCategoryPlotModel(analytics.Categories);
            CategoryChart2.Model.InvalidatePlot(true);

            TopClientsData.Clear();
            foreach (var client in analytics.TopClients)
                TopClientsData.Add(client);
            TopClientsDataGrid.ItemsSource = TopClientsData;

            TopSuppliersData.Clear();
            foreach (var supplier in analytics.TopSuppliers)
                TopSuppliersData.Add(supplier);
            TopSuppliersDataGrid.ItemsSource = TopSuppliersData;

            MonthlyAnalysisData.Clear();
            foreach (var month in analytics.Monthly)
                MonthlyAnalysisData.Add(month);
            MonthlyAnalysisDataGrid.ItemsSource = MonthlyAnalysisData;
        }

        /// <summary>
        /// مستند التقرير من لقطة لحظة الضغط: إعادة استعلام، تحديث الشاشة
        /// منها، رسم الرسوم صورًا من بياناتها، ثم بناء المستند الموحد.
        /// </summary>
        private ReportDocument BuildSnapshotDocument()
        {
            var snapshot = CaptureSnapshot();
            var analytics = AdvancedReportsReportBuilder.Compute(snapshot);
            ApplySnapshot(analytics);

            var monthlyPng = RenderChartPng(
                AdvancedReportsReportBuilder.CreateMonthlyPlotModel(analytics.Monthly),
                width: 1100, height: 520);
            // لا فئات/مجموع صفري = لا صورة؛ القسم يظهر بنص الفراغ في كل صيغة.
            var categoryPng = analytics.CategoryTotal > 0
                ? RenderChartPng(
                    AdvancedReportsReportBuilder.CreateCategoryPlotModel(analytics.Categories),
                    width: 900, height: 560)
                : null;

            return AdvancedReportsReportBuilder.Build(
                snapshot, analytics,
                officeName: CompanyInfoService.CompanyName,
                logoPath: CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                issuedAt: DateTime.Now,
                monthlyChartPng: monthlyPng,
                categoryChartPng: categoryPng);
        }

        private static byte[]? RenderChartPng(PlotModel model, int width, int height)
        {
            try
            {
                var exporter = new OxyPlot.Wpf.PngExporter
                {
                    Width = width,
                    Height = height
                };
                using var stream = new MemoryStream();
                exporter.Export(model, stream);
                var bytes = stream.ToArray();
                return bytes.Length > 0 ? bytes : null;
            }
            catch
            {
                // فشل رسم صورة لا يُسقط التقرير: القسم يظهر بنص الفراغ
                // وجدول بيانات الرسم موجود في كل صيغة.
                return null;
            }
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
                    document, ExportService.TabularFormats, owner: HostWindow);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تصدير التقرير", ex, "خطأ في التصدير");
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        /// <summary>
        /// الطباعة من نفس مستند التقرير: نافذة معاينة/طباعة موحدة
        /// (معاينة BuildGeneric، طباعة مباشرة على طابعة مختارة،
        /// وحفظ PDF/HTML/Excel من النافذة) — لا PDF مؤقت ولا
        /// إرسال للطابعة الافتراضية عبر تطبيق مقترن.
        /// </summary>
        private void PrintReportButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            try
            {
                var document = BuildSnapshotDocument();
                ReportPrintHelper.ShowPrintWindow(document, HostWindow);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "طباعة التقرير", ex, "خطأ في الطباعة");
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected virtual void OnPropertyChanged(string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    // ---------- لقطة التقرير (DTO خالصة — تُختبر ببيانات اصطناعية) ----------

    /// <summary>حركة خزينة واحدة من اللقطة (مصدر بطاقات النظرة العامة).</summary>
    public sealed class AdvancedTreasuryRow
    {
        public DateTime Date { get; set; }
        public TransactionType Type { get; set; }
        public decimal Amount { get; set; }
        public string? Description { get; set; }

        /// <summary>شخصي/مسحوبات شركاء: صادر نقدي لا مصروف تشغيل.</summary>
        public bool IsNonOperatingOutflow { get; set; }
    }

    /// <summary>معاملة واحدة من اللقطة (مصدر التحليلات والرسوم والعملاء).</summary>
    public sealed class AdvancedTransactionRow
    {
        public DateTime Date { get; set; }
        public TransactionType Type { get; set; }
        public decimal Amount { get; set; }
        public int? ClientId { get; set; }
        public string? ClientName { get; set; }
    }

    /// <summary>فاتورة مشتريات واحدة من اللقطة (مصدر الموردين وتفاصيل الفواتير).</summary>
    public sealed class AdvancedInvoiceRow
    {
        public DateTime Date { get; set; }
        public string? InvoiceNumber { get; set; }
        public int SupplierId { get; set; }
        public string? SupplierName { get; set; }
        public bool IsPaid { get; set; }

        /// <summary>دافع الفاتورة: Office افتراضيًا (بيانات/اختبارات
        /// سابقة)، وClientDirect* توثيقي خارج مديونية المكتب.</summary>
        public PurchaseInvoicePayer Payer { get; set; } = PurchaseInvoicePayer.Office;
        public string? Notes { get; set; }
        public decimal TotalAmount { get; set; }
    }

    /// <summary>
    /// لقطة فترة واحدة: التواريخ للعرض (شاملة الطرفين) والصفوف كما
    /// أعيد استعلامها لحظة الضغط. Compute يرشّح بالفترة مجددًا حتى لا
    /// يتسلل صف خارجها إلى أي قسم.
    /// </summary>
    public sealed class AdvancedReportsSnapshot
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public List<AdvancedTreasuryRow> TreasuryRows { get; set; } = new();
        public List<AdvancedTransactionRow> TransactionRows { get; set; } = new();
        public List<AdvancedInvoiceRow> InvoiceRows { get; set; } = new();

        public DateTime FromInclusive => FromDate.Date;
        public DateTime ToInclusiveEnd => ToDate.Date.AddDays(1).AddTicks(-1);
    }

    /// <summary>كل أقسام الشاشة محسوبة من لقطة واحدة.</summary>
    public sealed class AdvancedReportsAnalytics
    {
        // بطاقات النظرة العامة — حركات الخزينة
        public decimal SummaryIncome { get; set; }
        public decimal SummaryExpense { get; set; }
        public decimal SummaryNet => SummaryIncome - SummaryExpense;

        /// <summary>صادر خزينة غير تشغيلي بالفترة (شخصي + مسحوبات شركاء) — خارج SummaryExpense.</summary>
        public decimal SummaryNonOperatingOutflow { get; set; }
        public int SummaryTransactionCount { get; set; }

        // للعلم فقط — لا يُضاف للمصروفات. فواتير المكتب وحدها؛
        // فواتير العميل المباشرة في الإجمالي التوثيقي التالي.
        public decimal PurchaseInvoicesTotal { get; set; }
        public decimal ClientDirectInvoicesTotal { get; set; }
        public int ClientDirectInvoiceCount { get; set; }
        public int InvoiceCount { get; set; }

        /// <summary>مرآة أتعاب إشراف مستحقة في معاملات الفترة —
        /// توثيقية خارج الدخل والمصروفات.</summary>
        public decimal SupervisionFeeMirrorTotal { get; set; }
        public int TransactionCount { get; set; }

        public List<MonthlyAnalysisData> Monthly { get; set; } = new();
        public List<CategoryData> Categories { get; set; } = new();
        public decimal CategoryTotal { get; set; }
        public List<TopClientData> TopClients { get; set; } = new();
        public int TopClientsTotalCount { get; set; }
        public List<TopSupplierData> TopSuppliers { get; set; } = new();
        public int TopSuppliersTotalCount { get; set; }

        public List<AdvancedTreasuryRow> TreasuryDetail { get; set; } = new();
        public List<AdvancedInvoiceRow> InvoiceDetail { get; set; } = new();
    }

    /// <summary>
    /// حساب أقسام التقارير المتقدمة وبناء مستندها الموحد — منطق خالص
    /// بلا واجهة ولا قاعدة بيانات حتى يُختبر ببيانات اصطناعية.
    /// التعريفات كما هي على الشاشة (لا توحيد صامت): البطاقات من
    /// حركات الخزينة، والتحليلات من المعاملات، والموردون من الفواتير.
    /// </summary>
    public static class AdvancedReportsReportBuilder
    {
        public const string ReportTitle = "التقارير والإحصائيات المتقدمة";
        public const int TopLimit = 10;

        /// <summary>
        /// تعريف «أعلى العملاء» المعلن في الواجهة والمستند:
        /// الترتيب بإيراد العميل المحصّل في الفترة (وارد + دفع
        /// عميل فقط — الإيداع ليس إيراد عميل ومرآة أتعاب
        /// الإشراف مستحقة لا محصّلة فخارجة)، وأعلى 10 من
        /// العملاء ذوي إيراد موجب. عمود المصروفات مصروفات
        /// تشغيلية مرتبطة بالعميل (مصروف/دفع مورد/مصروف
        /// مكتب/تكلفة مشتريات/صندوق عهدة — السحب خارج)،
        /// والصافي إيراد العميل ناقصها. عدد المعاملات كل
        /// معاملات العميل بالفترة.
        /// </summary>
        public const string TopClientsDefinition =
            "أعلى العملاء مرتبون بإيراد العميل المحصّل بالفترة " +
            "(وارد + دفع عميل فقط؛ الإيداع ومرآة أتعاب الإشراف خارجان)، " +
            "أعلى 10 من ذوي إيراد موجب. المصروفات تشغيلية مرتبطة " +
            "بالعميل بلا سحب، والصافي الإيراد ناقصها.";

        private static readonly string[] MonthNames =
        {
            "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
            "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
        };

        // التعريف الموحّد من FinancialSummaryService (بند 6): دخل
        // واحد لكل التقارير، ومصروفات الأساس التشغيلي Operating —
        // البطاقات من حركات الخزينة والتحليلات من المعاملات،
        // واختلاف مصدر الجدول مصرّح به في المخرجات.
        public static bool IsIncomeType(TransactionType type) =>
            FinancialSummaryService.IsIncomeType(type);

        public static bool IsExpenseType(TransactionType type) =>
            FinancialSummaryService.IsExpenseType(type, FinancialBasis.Operating);

        /// <summary>اسم فئة المصروف في الرسم الدائري وملخص الفئات.</summary>
        public static string CategoryName(TransactionType type) => type switch
        {
            TransactionType.PaySupplier => "مدفوعات الموردين",
            TransactionType.OfficeExpense => "مصروفات المكتب",
            TransactionType.CostOfPurchase => "تكلفة المشتريات",
            TransactionType.PettyCash => "الصندوق الصغير",
            TransactionType.Withdrawal => "سحوبات",
            // كان يظهر «غير مصنف» رغم أنه نوع مصروف صريح — تسمية فقط،
            // بلا تغيير في ما يُحسب.
            TransactionType.Expense => "مصروفات عامة",
            _ => "غير مصنف"
        };

        public static string ArabicTypeName(TransactionType type)
        {
            if (FinancialSummaryService.IsSupervisionFeeMirrorType(type))
                return "أتعاب إشراف مستحقة (مرآة — خارج الدخل والمصروفات)";
            var field = typeof(TransactionType).GetField(type.ToString());
            var display = field?
                .GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.DisplayAttribute), false)
                .FirstOrDefault() as System.ComponentModel.DataAnnotations.DisplayAttribute;
            return display?.Name ?? type.ToString();
        }

        public static AdvancedReportsAnalytics Compute(AdvancedReportsSnapshot snapshot)
        {
            var from = snapshot.FromInclusive;
            var toEnd = snapshot.ToInclusiveEnd;

            var treasury = snapshot.TreasuryRows
                .Where(t => t.Date >= from && t.Date <= toEnd)
                .OrderBy(t => t.Date)
                .ToList();
            var transactions = snapshot.TransactionRows
                .Where(t => t.Date >= from && t.Date <= toEnd)
                .OrderBy(t => t.Date)
                .ToList();
            var invoices = snapshot.InvoiceRows
                .Where(pi => pi.Date >= from && pi.Date <= toEnd)
                .OrderBy(pi => pi.Date)
                .ToList();

            var summary = FinancialSummaryService.Summarize(
                treasury.Where(t => !t.IsNonOperatingOutflow),
                FinancialBasis.Operating, t => t.Type, t => t.Amount);
            var analytics = new AdvancedReportsAnalytics
            {
                SummaryIncome = summary.Income,
                SummaryExpense = summary.Expense,
                SummaryNonOperatingOutflow = treasury
                    .Where(t => t.IsNonOperatingOutflow)
                    .Sum(t => t.Amount),
                SummaryTransactionCount = treasury.Count,
                PurchaseInvoicesTotal = invoices
                    .Where(pi => pi.Payer == PurchaseInvoicePayer.Office)
                    .Sum(pi => pi.TotalAmount),
                ClientDirectInvoicesTotal = invoices
                    .Where(pi => pi.Payer != PurchaseInvoicePayer.Office)
                    .Sum(pi => pi.TotalAmount),
                ClientDirectInvoiceCount = invoices
                    .Count(pi => pi.Payer != PurchaseInvoicePayer.Office),
                SupervisionFeeMirrorTotal = transactions
                    .Where(t => FinancialSummaryService.IsSupervisionFeeMirrorType(t.Type))
                    .Sum(t => t.Amount),
                InvoiceCount = invoices.Count,
                TransactionCount = transactions.Count,
                TreasuryDetail = treasury,
                InvoiceDetail = invoices
            };

            analytics.Monthly = ComputeMonthly(transactions, from, snapshot.ToDate.Date);
            (analytics.Categories, analytics.CategoryTotal) = ComputeCategories(transactions);
            (analytics.TopClients, analytics.TopClientsTotalCount) = ComputeTopClients(transactions);
            (analytics.TopSuppliers, analytics.TopSuppliersTotalCount) = ComputeTopSuppliers(invoices);
            return analytics;
        }

        /// <summary>
        /// سلسلة أشهر كاملة من شهر البداية لشهر النهاية: الشهر الغائب
        /// يظهر بأصفار بدل أن يقفز الرسم والجدول فوقه.
        /// </summary>
        private static List<MonthlyAnalysisData> ComputeMonthly(
            List<AdvancedTransactionRow> transactions, DateTime from, DateTime to)
        {
            var byMonth = transactions
                .GroupBy(t => new { t.Date.Year, t.Date.Month })
                .ToDictionary(g => (g.Key.Year, g.Key.Month), g => g.ToList());

            var result = new List<MonthlyAnalysisData>();
            var cursor = new DateTime(from.Year, from.Month, 1);
            var last = new DateTime(to.Year, to.Month, 1);
            while (cursor <= last)
            {
                byMonth.TryGetValue((cursor.Year, cursor.Month), out var rows);
                rows ??= new List<AdvancedTransactionRow>();
                var totals = FinancialSummaryService.Summarize(
                    rows, FinancialBasis.Operating, t => t.Type, t => t.Amount);
                var income = totals.Income;
                var expense = totals.Expense;
                result.Add(new MonthlyAnalysisData
                {
                    Month = $"{MonthNames[cursor.Month - 1]} {cursor.Year}",
                    Year = cursor.Year,
                    MonthNumber = cursor.Month,
                    Income = income,
                    Expense = expense,
                    NetProfit = income - expense,
                    // نقاط مئوية كما على الشاشة؛ 0 عند غياب الإيرادات
                    // (تعريف قائم مُصرَّح به في قسم التعريفات).
                    ProfitPercentage = income > 0
                        ? (double)((income - expense) / income) * 100 : 0,
                    TransactionCount = rows.Count
                });
                cursor = cursor.AddMonths(1);
            }
            return result;
        }

        private static (List<CategoryData> Categories, decimal Total) ComputeCategories(
            List<AdvancedTransactionRow> transactions)
        {
            var grouped = transactions
                .Where(t => IsExpenseType(t.Type))
                .GroupBy(t => CategoryName(t.Type))
                .Select(g => new { Category = g.Key, Amount = g.Sum(t => t.Amount) })
                .OrderByDescending(x => x.Amount)
                .ThenBy(x => x.Category, StringComparer.CurrentCulture)
                .ToList();

            // النسبة من إجمالي كل مصروفات المعاملات قبل أي قصّ لأعلى 10.
            var total = grouped.Sum(x => x.Amount);
            var categories = grouped.Take(TopLimit)
                .Select(x => new CategoryData
                {
                    Category = x.Category,
                    Amount = x.Amount,
                    Percentage = total > 0 ? (double)x.Amount / (double)total : 0
                })
                .ToList();
            return (categories, total);
        }

        /// <summary>أعلى العملاء بتعريف <see cref="TopClientsDefinition"/>.</summary>
        private static (List<TopClientData> Top, int TotalCount) ComputeTopClients(
            List<AdvancedTransactionRow> transactions)
        {
            var grouped = transactions
                .Where(t => t.ClientId.HasValue)
                .GroupBy(t => t.ClientId!.Value)
                .Select(g =>
                {
                    // إيراد عميل محصّل: وارد + دفع عميل فقط
                    // (IsClientRevenueType) — لا إيداع ولا مرآة.
                    var income = g
                        .Where(t => FinancialSummaryService
                            .IsClientRevenueType(t.Type))
                        .Sum(t => t.Amount);
                    // مصروفات تشغيلية مرتبطة بالعميل بلا سحب
                    // (السحب توزيع/شخصي لا تكلفة عميل).
                    var expense = g
                        .Where(t => FinancialSummaryService.IsExpenseType(
                                        t.Type, FinancialBasis.Operating)
                                    && t.Type != TransactionType.Withdrawal)
                        .Sum(t => t.Amount);
                    return new TopClientData
                    {
                        ClientName = g.Select(t => t.ClientName)
                            .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "غير معروف",
                        TransactionCount = g.Count(),
                        TotalIncome = income,
                        TotalExpense = expense,
                        TotalAmount = income - expense
                    };
                })
                .Where(c => c.TotalIncome > 0)
                .OrderByDescending(c => c.TotalIncome)
                .ThenByDescending(c => c.TotalAmount)
                .ThenBy(c => c.ClientName, StringComparer.CurrentCulture)
                .ToList();
            // لا بديل «كل العملاء بأصفار» عند الفراغ: القسم فارغ صراحة.
            return (grouped.Take(TopLimit).ToList(), grouped.Count);
        }

        private static (List<TopSupplierData> Top, int TotalCount) ComputeTopSuppliers(
            List<AdvancedInvoiceRow> invoices)
        {
            // أهم الموردين بفواتير المكتب فقط: فاتورة دفعها العميل
            // مباشرة لا تصنع مديونية مكتب ولا ترفع موردًا في الترتيب.
            var grouped = invoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.Office)
                .GroupBy(pi => pi.SupplierId)
                .Select(g => new TopSupplierData
                {
                    SupplierName = g.Select(pi => pi.SupplierName)
                        .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "غير معروف",
                    PaymentCount = g.Count(),
                    TotalAmount = g.Sum(pi => pi.TotalAmount)
                })
                .OrderByDescending(s => s.TotalAmount)
                .ThenBy(s => s.SupplierName, StringComparer.CurrentCulture)
                .ToList();
            return (grouped.Take(TopLimit).ToList(), grouped.Count);
        }

        // ---------- نماذج الرسوم (من بيانات اللقطة نفسها) ----------

        public static PlotModel CreateMonthlyPlotModel(IReadOnlyList<MonthlyAnalysisData> monthly)
        {
            var model = new PlotModel { Title = "التحليل المالي الشهري (المعاملات)", Background = OxyColors.White };
            var xAxis = new CategoryAxis { Position = AxisPosition.Bottom, Title = "الشهر" };
            var yAxis = new LinearAxis { Position = AxisPosition.Left, Title = "المبلغ (ج.م)" };
            var incomeSeries = new LineSeries
            {
                Title = "الإيرادات",
                Color = OxyColors.Green,
                StrokeThickness = 2,
                MarkerType = MarkerType.Circle,
                MarkerSize = 4
            };
            var expenseSeries = new LineSeries
            {
                Title = "المصروفات التشغيلية",
                Color = OxyColors.Red,
                StrokeThickness = 2,
                MarkerType = MarkerType.Circle,
                MarkerSize = 4
            };
            for (var i = 0; i < monthly.Count; i++)
            {
                xAxis.Labels.Add(monthly[i].Month);
                incomeSeries.Points.Add(new DataPoint(i, (double)monthly[i].Income));
                expenseSeries.Points.Add(new DataPoint(i, (double)monthly[i].Expense));
            }
            model.Axes.Add(xAxis);
            model.Axes.Add(yAxis);
            model.Series.Add(incomeSeries);
            model.Series.Add(expenseSeries);
            return model;
        }

        public static PlotModel CreateCategoryPlotModel(IReadOnlyList<CategoryData> categories)
        {
            var model = new PlotModel { Title = "توزيع المصروفات التشغيلية حسب الفئة (المعاملات)", Background = OxyColors.White };
            var pieSeries = new PieSeries
            {
                // وسائط OxyPlot: {0} القيمة، {1} التسمية، {2} النسبة.
                // كان الخارجي «{1} - {0:P1}» فيعرض مبلغ الفئة كنسبة
                // مئوية خاطئة؛ الصحيح نسبة الشريحة {2}.
                InsideLabelFormat = null,
                OutsideLabelFormat = "{1} - {2:P1}"
            };
            var colors = new[]
            {
                OxyColors.Blue, OxyColors.Orange, OxyColors.Green, OxyColors.Purple,
                OxyColors.Cyan, OxyColors.Magenta, OxyColors.Yellow, OxyColors.Gray
            };
            for (var i = 0; i < categories.Count; i++)
            {
                pieSeries.Slices.Add(new PieSlice(categories[i].Category, (double)categories[i].Amount)
                {
                    Fill = colors[i % colors.Length]
                });
            }
            model.Series.Add(pieSeries);
            return model;
        }

        // ---------- بناء المستند الموحد ----------

        public static ReportDocument Build(
            AdvancedReportsSnapshot snapshot,
            AdvancedReportsAnalytics analytics,
            string? officeName,
            string? logoPath,
            DateTime issuedAt,
            byte[]? monthlyChartPng,
            byte[]? categoryChartPng)
        {
            var periodText =
                $"{snapshot.FromDate.Date:yyyy-MM-dd} إلى {snapshot.ToDate.Date:yyyy-MM-dd}";
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
                    // عدد الصفوف في اسم الملف مع الفترة (عبر PeriodText)
                    ReportType =
                        $"تقرير متقدم - {analytics.SummaryTransactionCount} حركة خزينة " +
                        $"و{analytics.TransactionCount} معاملة و{analytics.InvoiceCount} فاتورة",
                    Title = ReportTitle,
                    PeriodText = periodText,
                    AppliedFilters = new List<string>
                    {
                        $"الفترة مطبقة على كل الأقسام من لقطة واحدة أعيد استعلامها لحظة الإخراج: {periodText}",
                        $"عدد الصفوف: {analytics.SummaryTransactionCount} حركة خزينة، " +
                        $"{analytics.TransactionCount} معاملة، {analytics.InvoiceCount} فاتورة مشتريات، " +
                        $"{analytics.Monthly.Count} شهر، {analytics.Categories.Count} فئة مصروف",
                        $"أهم العملاء: أعلى {analytics.TopClients.Count} من {analytics.TopClientsTotalCount} عميل " +
                        $"ذوي إيراد موجب — {TopClientsDefinition} أهم الموردين: أعلى {analytics.TopSuppliers.Count} " +
                        $"من {analytics.TopSuppliersTotalCount} مورد حسب إجمالي فواتير المكتب فقط " +
                        $"(فواتير العميل المباشرة التوثيقية: {analytics.ClientDirectInvoiceCount} " +
                        $"بإجمالي {analytics.ClientDirectInvoicesTotal:N2} ج.م خارج المديونية)",
                        "المصادر: النظرة العامة من حركات الخزينة؛ التحليل الشهري والفئات " +
                        "والعملاء والرسوم من المعاملات؛ الموردون والفواتير من فواتير المشتريات"
                    },
                    IssuedAt = issuedAt
                }
            };

            document.Sections.Add(BuildSummarySection(analytics));
            document.Sections.Add(BuildDefinitionsSection());
            document.Sections.Add(new ImageSection
            {
                Title = "رسم التحليل المالي الشهري (المعاملات)",
                SheetName = "التحليل الشهري",
                PngBytes = monthlyChartPng,
                Caption = "المصدر: المعاملات — الإيرادات والمصروفات شهريًا؛ " +
                          "الأشهر الغائبة بأصفار. جدول البيانات في قسم «التحليل الشهري المفصل».",
                EmptyText = "لا توجد بيانات لرسم التحليل الشهري في الفترة المختارة — " +
                            "جدول الأشهر بأصفار في قسم «التحليل الشهري المفصل».",
                DataTableNote = "رسم التحليل المالي الشهري — يظهر صورةً في PDF وHTML؛ " +
                                "جدول بياناته هو جدول «التحليل الشهري المفصل» التالي في هذه الورقة."
            });
            document.Sections.Add(BuildMonthlyTable(analytics));
            document.Sections.Add(new ImageSection
            {
                Title = "رسم توزيع المصروفات التشغيلية حسب الفئة (المعاملات)",
                SheetName = "ملخص الفئات",
                PngBytes = categoryChartPng,
                Caption = "المصدر: مصروفات تشغيلية في المعاملات مصنفة بالنوع؛ النسبة من إجمالي " +
                          "المصروفات التشغيلية. جدول البيانات في قسم «ملخص الفئات».",
                EmptyText = "لا توجد مصروفات تشغيلية في المعاملات في الفترة المختارة لرسم توزيع الفئات.",
                DataTableNote = "رسم توزيع المصروفات التشغيلية حسب الفئة — يظهر صورةً في PDF وHTML؛ " +
                                "جدول بياناته هو جدول «ملخص الفئات» التالي في هذه الورقة."
            });
            document.Sections.Add(BuildCategoryTable(analytics));
            document.Sections.Add(BuildTopClientsTable(analytics));
            document.Sections.Add(BuildTopSuppliersTable(analytics));
            document.Sections.Add(BuildTreasuryDetailTable(analytics));
            document.Sections.Add(BuildInvoiceDetailTable(analytics));
            if (analytics.ClientDirectInvoiceCount > 0)
                document.Sections.Add(BuildClientDirectInvoiceDetailTable(analytics));
            return document;
        }

        private static SummarySection BuildSummarySection(AdvancedReportsAnalytics analytics) => new()
        {
            Title = "نظرة عامة — ملخص حركات الخزينة",
            SheetName = "نظرة عامة",
            Metrics = new List<SummaryMetric>
            {
                new("إجمالي الإيرادات — حركات الخزينة",
                    ReportValue.FromMoney(analytics.SummaryIncome), SummaryEmphasis.Income),
                new("إجمالي المصروفات التشغيلية — حركات الخزينة (بلا شخصي/مسحوبات شركاء)",
                    ReportValue.FromMoney(analytics.SummaryExpense), SummaryEmphasis.Expense),
                new("صادر غير تشغيلي — حركات الخزينة (شخصي + مسحوبات شركاء، نقدي لا مصروف تشغيل)",
                    ReportValue.FromMoney(analytics.SummaryNonOperatingOutflow)),
                new("صافي الربح التشغيلي — حركات الخزينة (الإيرادات − المصروفات التشغيلية؛ غير التشغيلي خارج)",
                    ReportValue.FromMoney(analytics.SummaryNet), SummaryEmphasis.Total),
                new("عدد حركات الخزينة في الفترة",
                    ReportValue.FromNumber(analytics.SummaryTransactionCount)),
                new("عدد المعاملات في الفترة (مصدر التحليلات والرسوم)",
                    ReportValue.FromNumber(analytics.TransactionCount)),
                new("عدد فواتير المشتريات في الفترة",
                    ReportValue.FromNumber(analytics.InvoiceCount)),
                new("إجمالي فواتير مشتريات المكتب — للعلم فقط، غير مضاف للمصروفات حتى لا يُحتسب مرتين",
                    ReportValue.FromMoney(analytics.PurchaseInvoicesTotal)),
                new($"فواتير دفعها العميل مباشرة ({analytics.ClientDirectInvoiceCount} فاتورة) — توثيقية خارج تكلفة المكتب ومديونية المورد",
                    ReportValue.FromMoney(analytics.ClientDirectInvoicesTotal)),
                new("أتعاب إشراف مستحقة — مرآة توثيقية خارج الدخل والمصروفات (الدخل هو المحصّل فقط)",
                    ReportValue.FromMoney(analytics.SupervisionFeeMirrorTotal))
            }
        };

        private static TextSection BuildDefinitionsSection() => new()
        {
            Title = "مصادر الأرقام وتعريفاتها",
            SheetName = "نظرة عامة",
            Paragraphs = new List<string>
            {
                "بطاقات النظرة العامة من حركات الخزينة في الفترة: " +
                "الإيرادات أنواع وارد/إيداع/دفع عميل، والمصروفات التشغيلية أنواع مصروف/سحب/دفع مورد/" +
                "مصروف مكتب/تكلفة مشتريات/صندوق عهدة بعد استبعاد الشخصي ومسحوبات الشركاء " +
                "(صادر غير تشغيلي بسطر مستقل)، والصافي التشغيلي الفرق بين الإيرادات والمصروفات التشغيلية.",
                "التحليل الشهري وملخص الفئات والرسوم من المعاملات " +
                "بنفس مجموعتي الأنواع؛ لذلك قد تختلف إجمالياتها عن " +
                "بطاقات حركات الخزينة — اختلاف مصدر مُصرَّح به، لا خطأ جمع. " +
                TopClientsDefinition,
                "بطاقات الخزينة مصروفاتها تشغيلية: الشخصي ومسحوبات الشركاء " +
                "خارجها ويظهران سطر صادر غير تشغيلي، ويبقيان صادرًا نقديًا " +
                "في دفتر الحركات ورصيد الخزينة الرسمي.",
                "أهم الموردين وتفاصيل الفواتير من فواتير المشتريات " +
                "بتاريخ الفاتورة؛ إجمالي فواتير المكتب للعلم ولا يُضاف لأي مصروفات لأن " +
                "فواتير المكتب مرتبطة بمعاملات تكلفة مشتريات ومدفوعات موردين محسوبة أصلًا. " +
                "فواتير دفعها العميل مباشرة ليست تكلفة مكتب ولا مديونية مورد: خارج " +
                "الإجمالي وأهم الموردين، وتظهر في التفاصيل بحالتها (مسددة من العميل " +
                "أو مستحقة على العميل للمورد) وبإجمالي توثيقي مستقل. مرآة أتعاب " +
                "الإشراف المستحقة في المعاملات ليست دخلًا ولا مصروفًا — الدخل هو " +
                "الأتعاب المحصّلة فقط.",
                "السلسلة الشهرية كاملة من شهر البداية لشهر النهاية والأشهر بلا " +
                "معاملات بأصفار. نسبة الربح الشهرية = الصافي ÷ الإيرادات، وتظهر " +
                "صفرًا عند غياب إيرادات الشهر. نسبة الفئة = مبلغها ÷ إجمالي " +
                "مصروفات المعاملات في الفترة.",
                $"أهم العملاء أعلى {TopLimit} حسب إيراد العميل المحصّل " +
                "(وارد + دفع عميل فقط، من ذوي إيراد موجب)، " +
                $"وأهم الموردين أعلى {TopLimit} حسب إجمالي فواتير المكتب لهم؛ العدد الكلي " +
                "قبل القصّ مذكور في ترويسة التقرير."
            }
        };

        private static TableSection BuildMonthlyTable(AdvancedReportsAnalytics analytics)
        {
            var table = new TableSection
            {
                Title = "التحليل الشهري المفصل (المعاملات) — بيانات رسم التحليل المالي الشهري",
                SheetName = "التحليل الشهري",
                EmptyText = "لا توجد أشهر في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("month", "الشهر", ReportValueKind.Text, 20),
                    new("income", "الإيرادات", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("expense", "مصروفات تشغيلية", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("net", "الصافي التشغيلي", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("profitPct", "نسبة الربح", ReportValueKind.Percent, 14, ReportAlignment.Center),
                    new("count", "عدد المعاملات", ReportValueKind.Number, 16, ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var month in analytics.Monthly)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(month.Month),
                    ReportValue.FromMoney(month.Income),
                    ReportValue.FromMoney(month.Expense),
                    ReportValue.FromMoney(month.NetProfit),
                    ReportValue.FromPercent((decimal)month.ProfitPercentage / 100m),
                    ReportValue.FromNumber(month.TransactionCount)));
            }
            if (analytics.Monthly.Count > 0)
            {
                var totalIncome = analytics.Monthly.Sum(m => m.Income);
                var totalNet = analytics.Monthly.Sum(m => m.NetProfit);
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText($"الإجمالي ({analytics.Monthly.Count} شهر)"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromPercent(totalIncome > 0 ? totalNet / totalIncome : 0m),
                    ReportValue.Empty));
            }
            return table;
        }

        private static TableSection BuildCategoryTable(AdvancedReportsAnalytics analytics)
        {
            var table = new TableSection
            {
                Title = "ملخص الفئات — مصروفات تشغيلية (المعاملات) — بيانات رسم توزيع المصروفات التشغيلية",
                SheetName = "ملخص الفئات",
                EmptyText = "لا توجد مصروفات تشغيلية في المعاملات في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("category", "الفئة", ReportValueKind.Text, 30),
                    new("amount", "المبلغ", ReportValueKind.Money, 20, ReportAlignment.Center, isSummable: true),
                    new("pct", "النسبة من المصروفات التشغيلية (المعاملات)", ReportValueKind.Percent, 24, ReportAlignment.Center)
                }
            };
            foreach (var category in analytics.Categories)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(category.Category),
                    ReportValue.FromMoney(category.Amount),
                    ReportValue.FromPercent((decimal)category.Percentage)));
            }
            if (analytics.Categories.Count > 0)
            {
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty,
                    ReportValue.FromPercent(analytics.CategoryTotal > 0 ? 1m : 0m)));
            }
            return table;
        }

        private static TableSection BuildTopClientsTable(AdvancedReportsAnalytics analytics)
        {
            var table = new TableSection
            {
                Title = $"أهم العملاء حسب إيراد العميل المحصّل — وارد + دفع عميل (أعلى {TopLimit})",
                SheetName = "أهم العملاء",
                // قد توجد معاملات عملاء (إيداع مثلًا) بلا إيراد محصّل:
                // نص الفراغ يسمي التعريف لا ينفي وجود المعاملات.
                EmptyText = "لا يوجد عملاء بإيراد محصّل (وارد/دفع عميل) في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("client", "اسم العميل", ReportValueKind.Text, 34),
                    new("count", "عدد المعاملات", ReportValueKind.Number, 16, ReportAlignment.Center, isSummable: true),
                    new("income", "إيراد العميل المحصّل", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("expense", "مصروفات تشغيلية مرتبطة", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("net", "الصافي", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var client in analytics.TopClients)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(client.ClientName),
                    ReportValue.FromNumber(client.TransactionCount),
                    ReportValue.FromMoney(client.TotalIncome),
                    ReportValue.FromMoney(client.TotalExpense),
                    ReportValue.FromMoney(client.TotalAmount)));
            }
            if (analytics.TopClients.Count > 0)
            {
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText(
                        $"إجمالي المعروضين ({analytics.TopClients.Count} من {analytics.TopClientsTotalCount} عميل)"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));
            }
            return table;
        }

        private static TableSection BuildTopSuppliersTable(AdvancedReportsAnalytics analytics)
        {
            var table = new TableSection
            {
                Title = $"أهم الموردين حسب فواتير المكتب (أعلى {TopLimit})",
                SheetName = "أهم الموردين",
                EmptyText = "لا توجد فواتير مكتب في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("supplier", "اسم المورد", ReportValueKind.Text, 34),
                    new("count", "عدد الفواتير", ReportValueKind.Number, 16, ReportAlignment.Center, isSummable: true),
                    new("total", "إجمالي الفواتير", ReportValueKind.Money, 20, ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var supplier in analytics.TopSuppliers)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(supplier.SupplierName),
                    ReportValue.FromNumber(supplier.PaymentCount),
                    ReportValue.FromMoney(supplier.TotalAmount)));
            }
            if (analytics.TopSuppliers.Count > 0)
            {
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText(
                        $"إجمالي المعروضين ({analytics.TopSuppliers.Count} من {analytics.TopSuppliersTotalCount} مورد)"),
                    ReportValue.Empty, ReportValue.Empty));
            }
            return table;
        }

        private static TableSection BuildTreasuryDetailTable(AdvancedReportsAnalytics analytics)
        {
            var table = new TableSection
            {
                Title = "تفاصيل حركات الخزينة في الفترة (مصدر بطاقات النظرة العامة)",
                SheetName = "حركات الخزينة",
                EmptyText = "لا توجد حركات خزينة في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("type", "النوع", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("direction", "الاتجاه", ReportValueKind.Text, 14, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 18, ReportAlignment.Center),
                    new("desc", "الوصف", ReportValueKind.Text, 44)
                }
            };
            foreach (var row in analytics.TreasuryDetail)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(row.Date),
                    ReportValue.FromText(ArabicTypeName(row.Type)),
                    ReportValue.FromText(
                        FinancialSummaryService.IsSupervisionFeeMirrorType(row.Type)
                            ? "مرآة أتعاب — خارج الدخل والمصروفات والخزينة"
                            : row.IsNonOperatingOutflow
                                ? "صادر غير تشغيلي (شخصي/مسحوبات شركاء — خارج المصروفات التشغيلية والصافي)"
                            : IsIncomeType(row.Type) ? "وارد"
                            : IsExpenseType(row.Type) ? "منصرف تشغيلي"
                            : "أخرى — خارج مجموعتي الإيرادات والمصروفات التشغيلية"),
                    ReportValue.FromMoney(row.Amount),
                    ReportValue.FromText(row.Description)));
            }
            if (analytics.TreasuryDetail.Count > 0)
            {
                table.Rows.Add(ReportRow.Note(
                    $"عدد حركات الخزينة: {analytics.SummaryTransactionCount} — " +
                    "المبالغ بلا إشارة والاتجاه في عموده؛ إجماليات الوارد والمنصرف " +
                    "في قسم «نظرة عامة»."));
            }
            return table;
        }

        private static TableSection BuildInvoiceDetailTable(AdvancedReportsAnalytics analytics)
            => BuildInvoiceDetailTable(
                analytics,
                analytics.InvoiceDetail
                    .Where(pi => pi.Payer == PurchaseInvoicePayer.Office).ToList(),
                "تفاصيل فواتير المشتريات في الفترة (فواتير المكتب — مصدر أهم الموردين)",
                "لا توجد فواتير مكتب في الفترة المختارة.");

        private static TableSection BuildClientDirectInvoiceDetailTable(
            AdvancedReportsAnalytics analytics)
            => BuildInvoiceDetailTable(
                analytics,
                analytics.InvoiceDetail
                    .Where(pi => pi.Payer != PurchaseInvoicePayer.Office).ToList(),
                "فواتير دفعها العميل مباشرة في الفترة (توثيقية — خارج تكلفة المكتب ومديونية المورد)",
                "لا توجد فواتير عميل مباشرة في الفترة المختارة.");

        private static TableSection BuildInvoiceDetailTable(
            AdvancedReportsAnalytics analytics,
            List<AdvancedInvoiceRow> rows,
            string title,
            string emptyText)
        {
            var table = new TableSection
            {
                Title = title,
                SheetName = "فواتير المشتريات",
                EmptyText = emptyText,
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("number", "رقم الفاتورة", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("supplier", "المورد", ReportValueKind.Text, 30),
                    new("paid", "حالة السداد", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("notes", "ملاحظات", ReportValueKind.Text, 34),
                    new("total", "الإجمالي", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var invoice in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(invoice.Date),
                    ReportValue.FromText(invoice.InvoiceNumber),
                    ReportValue.FromText(invoice.SupplierName),
                    ReportValue.FromText(InvoiceStatusText(invoice)),
                    ReportValue.FromText(invoice.Notes),
                    ReportValue.FromMoney(invoice.TotalAmount)));
            }
            if (rows.Count > 0)
            {
                bool clientDirect = rows[0].Payer != PurchaseInvoicePayer.Office;
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText(clientDirect
                        ? $"الإجمالي التوثيقي ({rows.Count} فاتورة عميل مباشرة) — خارج تكلفة المكتب ومديونية المورد"
                        : $"الإجمالي ({rows.Count} فاتورة مكتب) — للعلم، غير مضاف للمصروفات"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));
            }
            return table;
        }

        /// <summary>
        /// حالة سداد الفاتورة بلا إيهام بمديونية مكتب: غير المسددة من
        /// فواتير المكتب وحدها دين مكتب، والمستحقة من فواتير العميل
        /// المباشرة على العميل للمورد.
        /// </summary>
        public static string InvoiceStatusText(AdvancedInvoiceRow invoice) =>
            invoice.Payer switch
            {
                PurchaseInvoicePayer.ClientDirectPaid =>
                    "مسددة من العميل مباشرة",
                PurchaseInvoicePayer.ClientDirectPayable =>
                    "مستحقة على العميل للمورد",
                _ => invoice.IsPaid ? "مسددة" : "غير مسددة (على المكتب)"
            };
    }

    // Data classes for binding
    public class MonthlyData
    {
        public string Month { get; set; } = string.Empty;
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal NetProfit { get; set; }
    }

    public class CategoryData
    {
        public string Category { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public double Percentage { get; set; }
    }

    public class TopClientData
    {
        public string ClientName { get; set; } = string.Empty;
        public int TransactionCount { get; set; }
        public decimal TotalIncome { get; set; }
        public decimal TotalExpense { get; set; }
        public decimal TotalAmount { get; set; } // income - expense
    }

    public class TopSupplierData
    {
        public string SupplierName { get; set; } = string.Empty;
        public int PaymentCount { get; set; }
        public decimal TotalAmount { get; set; }
    }

    public class MonthlyAnalysisData
    {
        public string Month { get; set; } = string.Empty;
        public int Year { get; set; }
        public int MonthNumber { get; set; }
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal NetProfit { get; set; }
        public double ProfitPercentage { get; set; }
        public int TransactionCount { get; set; }
    }
}
