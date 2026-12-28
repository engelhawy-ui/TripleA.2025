using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;

using SimpleAccountingAppNew.Views.Ui;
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
            NavigateToRoute(ShellRoutes.ReportsCenter);
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home);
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
            RegisterShellChrome(BackButton, HomeButton, ExitButton );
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
        public override void OnHostClosing() => Cleanup();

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
                AppDialogs.Show("تاريخ البداية يجب أن يكون قبل تاريخ النهاية", "تنبيه",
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
}
