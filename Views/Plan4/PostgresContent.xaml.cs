using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SimpleAccountingAppNew.Services.Plan4.Postgres;

namespace SimpleAccountingAppNew.Views.Plan4
{
    /// <summary>
    /// صفحة «جاهزية PostgreSQL والترحيل والمطابقة» (خطة 4):
    /// تعرض نتيجة تدقيق النموذج
    /// (<see cref="PostgresModelAudit"/>) وخطة الترحيل وبواباتها
    /// (<see cref="PostgresMigrationPlanner"/>) ومطابقة لقطات
    /// المصدر والهدف (<see cref="PostgresReconciliation"/>)
    /// على أوصاف ولقطات تُسلَّم لها من الخارج. وتعرض كذلك
    /// جاهزية خطة المزوّد
    /// (<see cref="DatabaseProviderCatalog"/> و
    /// <see cref="PostgresProviderReadiness"/>) وجاهزية عقد
    /// الناسخ وخياراته وتقريره إن سُلّم من الخارج
    /// (<see cref="PgCopyOptions"/> و
    /// <see cref="PgCopyResult"/>).
    /// التشغيل الفعلي (مهمتا 61 و63) في
    /// PostgresContent.Runtime.cs: مزوّد Npgsql خلف تفعيل
    /// صريح وسرّ DPAPI ومؤشر حالة، وترحيل COPY ببوابات
    /// وتأكيد اسم القاعدة — ولا قطع عن SQLite من هنا. عند الفتح
    /// تبني الصفحة وصف الجداول من بيانات نموذج EF الحقيقي
    /// الوصفية (انظر PostgresContent.ModelAudit.cs) فيكون
    /// التدقيق على النموذج الفعلي لا على وصف تجريبي، دون
    /// قراءة صفوف بيانات لهذا التدقيق ودون استدعاء الناسخ.
    /// اللقطات والمطابقة تبقى فارغة معلنة حتى تُسلَّم، بلا
    /// بيانات تجريبية متنكرة في صورة حقيقية.
    /// </summary>
    public partial class PostgresContent : UserControl
    {
        /// <summary>صف ملاحظة تدقيق بعناوين عربية للعرض.</summary>
        public sealed record FindingRow(
            string SeverityLabel, string Code, string Table,
            string ColumnLabel, string Message,
            string Recommendation);

        /// <summary>صف خريطة نوع عمود للعرض.</summary>
        public sealed record MappingRow(
            string Table, string Column,
            string SourceStoreTypeLabel, string PostgresType);

        /// <summary>صف خطوة خطة ترحيل للعرض.</summary>
        public sealed record StepRow(
            int Order, string PhaseLabel, string TableLabel,
            string GateLabel, string Title, string Detail);

        /// <summary>صف مطابقة جدول للعرض.</summary>
        public sealed record ReconciliationRow(
            string Table, string StatusLabel,
            string SourceRowsLabel, string TargetRowsLabel,
            string RowDifferenceLabel, string ChecksumLabel,
            string KeyRangeLabel, string MoneyDifferencesLabel);

        /// <summary>صف مزوّد قاعدة من كتالوج خطة المزوّد.</summary>
        public sealed record ProviderRow(
            string Provider, string StateLabel,
            string EfPackage, string AdoPackage,
            string CapabilitiesLabel, string Notes);

        /// <summary>صف ملاحظة جاهزية مزوّد للعرض.</summary>
        public sealed record ProviderFindingRow(
            string SeverityLabel, string Code,
            string ScopeLabel, string Message);

        /// <summary>صف جاهزية وصف جدول لعقد الناسخ.</summary>
        public sealed record CopierTableRow(
            int Order, string Table, string KeyLabel,
            string MoneyColumnsLabel, string StatusLabel,
            string IssuesLabel);

        /// <summary>صف حصيلة جدول من تقرير نسخ مسلَّم خارجيًا.</summary>
        public sealed record CopyOutcomeRow(
            string Table, string RowsReadLabel,
            string RowsWrittenLabel, string BatchesLabel,
            string SourceRowsLabel, string TargetRowsLabel,
            string ChecksumLabel);

        private IReadOnlyList<PgTableDescriptor>? _tables;
        private IReadOnlyList<PgTableSnapshot>? _sourceSnapshots;
        private IReadOnlyList<PgTableSnapshot>? _targetSnapshots;
        private PgProviderReadinessInput? _providerInput;
        private PgCopyResult? _copyResult;
        private PgCopyProgress? _copyProgress;

        // قسما المزوّد والناسخ يُبنيان هنا لأن نطاق هذه
        // الموجة هو الكود الخلفي فقط؛ الأساليب والرموز نفسها
        // المعرفة في XAML/الثيم، بلا ألوان صلبة جديدة.
        private readonly TextBlock _providerSummaryText = new();
        private readonly DataGrid _providersGrid = new();
        private readonly DataGrid _providerFindingsGrid = new();
        private readonly TextBlock _copierSummaryText = new();
        private readonly TextBlock _copierContractText = new();
        private readonly TextBlock _copyProgressText = new();
        private readonly DataGrid _copierTablesGrid = new();
        private readonly TextBlock _copyResultSummaryText = new();
        private readonly DataGrid _copyOutcomesGrid = new();

        public PostgresContent()
        {
            InitializeComponent();
            BuildProviderAndCopierSections();
            LoadRealModelDescriptors();
            Recalculate();
        }

        public PostgresContent(
            IReadOnlyList<PgTableDescriptor>? tables,
            IReadOnlyList<PgTableSnapshot>? sourceSnapshots = null,
            IReadOnlyList<PgTableSnapshot>? targetSnapshots = null)
            : this()
        {
            ShowData(tables, sourceSnapshots, targetSnapshots);
        }

        /// <summary>آخر نتيجة تدقيق محسوبة، أو null بلا وصف.</summary>
        public PgAuditResult? LastAudit { get; private set; }

        /// <summary>آخر خطة ترحيل محسوبة، أو null بلا وصف.</summary>
        public PgMigrationPlan? LastPlan { get; private set; }

        /// <summary>آخر مطابقة محسوبة، أو null بلا لقطات.</summary>
        public PgReconciliationResult? LastReconciliation
        { get; private set; }

        /// <summary>
        /// آخر جاهزية مزوّد مختار محسوبة من خطة المزوّد،
        /// أو null إن رُفضت المدخلات.
        /// </summary>
        public PgProviderReadinessResult? LastProviderReadiness
        { get; private set; }

        /// <summary>
        /// جاهزية PostgreSQL كهدف تحديدًا؛ هي بوابة تجربة
        /// الناسخ حتى لو كان المزوّد المختار المعروض SQLite.
        /// </summary>
        public PgProviderReadinessResult? LastPostgresReadiness
        { get; private set; }

        /// <summary>
        /// خيارات الناسخ المعروضة (مشتقة من خيارات الصفحة)،
        /// لا دليل على أن نسخًا جرى.
        /// </summary>
        public PgCopyOptions? LastCopyOptions { get; private set; }

        /// <summary>تقرير نسخ مسلَّم من الخارج، أو null إن لم يُسلَّم.</summary>
        public PgCopyResult? LastCopyResult => _copyResult;

        /// <summary>آخر تقدّم نسخ مسلَّم من الخارج، أو null.</summary>
        public PgCopyProgress? LastCopyProgress => _copyProgress;

        /// <summary>
        /// تسليم أوصاف الجداول ولقطات المصدر/الهدف وحساب
        /// الجاهزية والخطة والمطابقة وعرضها. أيٌّ منها null أو
        /// فارغ يعني «لم يُسلَّم بعد» ويُعرض كذلك، لا كنتيجة
        /// ناجحة فارغة. مدخلات المزوّد وتقرير الناسخ المسلَّمة
        /// سابقًا تبقى كما هي حتى تُستبدل صراحة.
        /// </summary>
        public void ShowData(
            IReadOnlyList<PgTableDescriptor>? tables,
            IReadOnlyList<PgTableSnapshot>? sourceSnapshots = null,
            IReadOnlyList<PgTableSnapshot>? targetSnapshots = null)
        {
            _tables = tables;
            _tablesSource = tables is { Count: > 0 }
                ? "أوصاف جداول مسلَّمة من المضيف" : null;
            _modelLoadError = null;
            _sourceSnapshots = sourceSnapshots;
            _targetSnapshots = targetSnapshots;
            Recalculate();
        }

        /// <summary>
        /// تسليم كل مدخلات العرض دفعة واحدة: الأوصاف واللقطات
        /// ومدخلات جاهزية المزوّد وتقرير/تقدّم الناسخ إن وُجدا
        /// من تشغيل خارجي سابق. الصفحة تعرض فقط؛ لا اتصال
        /// ولا نسخ ولا قطع يبدأ من هنا.
        /// </summary>
        public void ShowData(
            IReadOnlyList<PgTableDescriptor>? tables,
            IReadOnlyList<PgTableSnapshot>? sourceSnapshots,
            IReadOnlyList<PgTableSnapshot>? targetSnapshots,
            PgProviderReadinessInput? providerInput,
            PgCopyResult? copyResult,
            PgCopyProgress? copyProgress = null)
        {
            _tables = tables;
            _tablesSource = tables is { Count: > 0 }
                ? "أوصاف جداول مسلَّمة من المضيف" : null;
            _modelLoadError = null;
            _sourceSnapshots = sourceSnapshots;
            _targetSnapshots = targetSnapshots;
            _providerInput = providerInput;
            _copyResult = copyResult;
            _copyProgress = copyProgress;
            Recalculate();
        }

        /// <summary>
        /// تسليم مدخلات جاهزية المزوّد وتقرير/تقدّم الناسخ
        /// وحدهما، مع إبقاء الأوصاف واللقطات الحالية. null
        /// يعني «غير مسلَّم» ويُعرض كمانع/غياب صريح، لا كنجاح.
        /// </summary>
        public void ShowReadinessData(
            PgProviderReadinessInput? providerInput,
            PgCopyResult? copyResult,
            PgCopyProgress? copyProgress = null)
        {
            _providerInput = providerInput;
            _copyResult = copyResult;
            _copyProgress = copyProgress;
            Recalculate();
        }

        private void Recalculate_Click(object sender, RoutedEventArgs e) =>
            Recalculate();

        private void Recalculate()
        {
            if (!TryReadOptions(out var options, out var tolerance,
                    out var error))
            {
                StatusText.Text = error;
                return;
            }

            try
            {
                ValidateDeliveredData();
                RenderReadinessAndPlan(options);
                RenderReconciliation(tolerance);
                RenderProviderAndCopier(options, tolerance);
                StatusText.Text =
                    (_tablesSource is null
                        ? "لا وصف جداول معروض الآن. "
                        : _tablesSource + ". ") +
                    "حُسبت نتائج الجاهزية للمراجعة؛ الاتصال " +
                    "والتنفيذ الفعليان من قسم المزوّد أعلاه " +
                    "ببواباته، ولا قطع عن SQLite." +
                    (_modelLoadError is null
                        ? string.Empty
                        : " تعذر بناء وصف النموذج الحقيقي ("
                          + _modelLoadError + ").");
            }
            catch (ArgumentException ex)
            {
                // مدخلات مرفوضة من المنطق (لقطة مكررة/بلا اسم…)
                // تُعرض كما هي ولا تُخفى خلف نتيجة قديمة.
                LastAudit = null;
                LastPlan = null;
                LastReconciliation = null;
                LastProviderReadiness = null;
                LastPostgresReadiness = null;
                LastCopyOptions = null;
                FindingsGrid.ItemsSource = null;
                MappingsGrid.ItemsSource = null;
                StepsGrid.ItemsSource = null;
                ReconciliationGrid.ItemsSource = null;
                _providersGrid.ItemsSource = null;
                _providerFindingsGrid.ItemsSource = null;
                _copierTablesGrid.ItemsSource = null;
                _copyOutcomesGrid.ItemsSource = null;
                _providerSummaryText.Text =
                    "لا جاهزية مزوّد معروضة: المدخلات مرفوضة.";
                _copierSummaryText.Text =
                    "لا جاهزية ناسخ معروضة: المدخلات مرفوضة.";
                _copierContractText.Text = string.Empty;
                _copyProgressText.Text = string.Empty;
                _copyResultSummaryText.Text = string.Empty;
                StatusText.Text = "مدخلات مرفوضة: " + ex.Message;
            }
        }

        private void RenderReadinessAndPlan(
            PgMigrationPlanOptions options)
        {
            if (_tables is null || _tables.Count == 0)
            {
                LastAudit = null;
                LastPlan = null;
                ReadinessSummaryText.Text =
                    "لم يُسلَّم وصف جداول بعد، ولم يُبنَ وصف من " +
                    "نموذج EF الحقيقي" +
                    (_modelLoadError is null
                        ? "."
                        : " لتعذر بنائه (" + _modelLoadError + ").") +
                    " لا جاهزية تُدَّعى بلا وصف.";
                FindingsGrid.ItemsSource = null;
                MappingsGrid.ItemsSource = null;
                PlanSummaryText.Text = "لا خطة بلا وصف جداول.";
                TableOrderText.Text = string.Empty;
                PlanErrorsText.Text = string.Empty;
                StepsGrid.ItemsSource = null;
                return;
            }

            var audit = PostgresModelAudit.Audit(_tables);
            var plan = PostgresMigrationPlanner.Build(
                _tables, audit, options);
            LastAudit = audit;
            LastPlan = plan;

            ReadinessSummaryText.Text = (_tablesSource is null
                    ? string.Empty
                    : _tablesSource + ". ") + (audit.IsReady
                ? $"جاهز من جهة التدقيق: {_tables.Count} جدولًا، " +
                  $"لا موانع، {audit.Warnings} تحذيرًا موثقًا، " +
                  $"{audit.Mappings.Count} عمودًا مخططًا. " +
                  "الجاهزية لا تعني بدء الترحيل — التنفيذ من " +
                  "قسم المزوّد ببواباته وتأكيده."
                : $"غير جاهز: {_tables.Count} جدولًا، " +
                  $"{audit.Blockers} مانعًا يجب رفعه أولًا، " +
                  $"{audit.Warnings} تحذيرًا، " +
                  $"{audit.Mappings.Count} عمودًا مخططًا.");

            FindingsGrid.ItemsSource = audit.Findings
                .OrderBy(f => SeverityRank(f.Severity))
                .ThenBy(f => f.Table, StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => f.Code, StringComparer.Ordinal)
                .Select(f => new FindingRow(
                    SeverityLabel(f.Severity), f.Code, f.Table,
                    f.Column ?? "—", f.Message, f.Recommendation))
                .ToList();

            MappingsGrid.ItemsSource = audit.Mappings
                .Select(m => new MappingRow(
                    m.Table, m.Column,
                    m.SourceStoreType ?? "غير معلن", m.PostgresType))
                .ToList();

            PlanSummaryText.Text = plan.Errors.Count > 0
                ? "الخطة متوقفة بأخطاء بنيوية في الوصف؛ " +
                  "لا خطوات تنفيذية حتى تُصلح."
                : plan.IsExecutable
                    ? $"الخطة مكتملة بلا موانع: {plan.Steps.Count} " +
                      $"خطوة منها {plan.Steps.Count(s => s.IsGate)} " +
                      "بوابة يوقف فشلها كل شيء. مع ذلك لا تنفيذ " +
                      "فعلي بعد — زر التنفيذ معطَّل حتى يُعتمد " +
                      "منفّذ الترحيل بقرار مستقل."
                    : $"الخطة مولَّدة للمراجعة فقط: " +
                      $"{plan.Steps.Count} خطوة، لكن موانع " +
                      "التدقيق تمنع أي تنفيذ حتى تُرفع كلها.";

            TableOrderText.Text = plan.TableOrder.Count > 0
                ? "ترتيب الجداول حسب التبعيات: " +
                  string.Join(" ← ", plan.TableOrder)
                : string.Empty;
            PlanErrorsText.Text = plan.Errors.Count > 0
                ? string.Join("\n", plan.Errors)
                : string.Empty;

            StepsGrid.ItemsSource = plan.Steps
                .Select(s => new StepRow(
                    s.Order, PhaseLabel(s.Phase), s.Table ?? "عام",
                    s.IsGate ? "بوابة" : "—", s.Title, s.Detail))
                .ToList();
        }

        private void RenderReconciliation(decimal tolerance)
        {
            var source = _sourceSnapshots;
            var target = _targetSnapshots;
            if ((source is null || source.Count == 0) &&
                (target is null || target.Count == 0))
            {
                LastReconciliation = null;
                ReconciliationSummaryText.Text =
                    "لا لقطات مصدر/هدف بعد؛ المطابقة تُحسب من " +
                    "لقطات تُسلَّم للصفحة، ولا تُقرأ من قاعدة " +
                    "بيانات هنا.";
                ReconciliationGrid.ItemsSource = null;
                return;
            }

            var result = PostgresReconciliation.Compare(
                source ?? Array.Empty<PgTableSnapshot>(),
                target ?? Array.Empty<PgTableSnapshot>(),
                tolerance);
            LastReconciliation = result;

            ReconciliationSummaryText.Text = result.IsReconciled
                ? $"مطابقة كاملة: {result.Tables.Count} جدولًا " +
                  "كلها متطابقة (صفوفًا ومجاميع فلوس وبصمة " +
                  "ومدى مفاتيح حيث توفرت). المطابقة شرط قطع " +
                  "لا أمر قطع عن SQLite."
                : $"غير متطابقة: {result.Mismatched} من " +
                  $"{result.Tables.Count} جدولًا فيها فرق أو " +
                  "نقص؛ أي فرق غير مفسَّر يوقف القطع.";

            ReconciliationGrid.ItemsSource = result.Tables
                .Select(t => new ReconciliationRow(
                    t.Table, StatusLabel(t.Status),
                    NumberLabel(t.SourceRows),
                    NumberLabel(t.TargetRows),
                    NumberLabel(t.RowDifference),
                    MatchLabel(t.ChecksumMatches),
                    MatchLabel(t.KeyRangeMatches),
                    MoneyDifferencesLabel(t.MoneyDifferences)))
                .ToList();
        }

        /// <summary>
        /// بناء قسمي ٤/٥ في نهاية الصفحة الحالية. لا زر تنفيذ
        /// جديد هنا: العرض وحده، والزر المعطَّل في XAML يبقى
        /// هو موقف الصفحة من أي تشغيل.
        /// </summary>
        private void BuildProviderAndCopierSections()
        {
            var providerCard = MakeCard(
                "٤) جاهزية المزوّد وخطة الاعتماد",
                out var providerPanel);
            ConfigureText(_providerSummaryText, "PgBodyStyle");
            providerPanel.Children.Add(_providerSummaryText);
            providerPanel.Children.Add(MakeLabel(
                "كتالوج المزوّدين (الحالي مقابل المخطط)"));
            ConfigureGrid(_providersGrid, 175,
                Column("المزوّد", nameof(ProviderRow.Provider), 110),
                Column("الحالة", nameof(ProviderRow.StateLabel), 125),
                Column("حزمة EF Core", nameof(ProviderRow.EfPackage), 230),
                Column("حزمة ADO.NET", nameof(ProviderRow.AdoPackage), 190),
                StarColumn("القدرات الفارقة",
                    nameof(ProviderRow.CapabilitiesLabel)),
                StarColumn("ملاحظات الخطة", nameof(ProviderRow.Notes)));
            providerPanel.Children.Add(_providersGrid);
            providerPanel.Children.Add(MakeLabel(
                "ملاحظات فحص الجاهزية (تجربة معزولة ثم قطع)"));
            ConfigureGrid(_providerFindingsGrid, 245,
                Column("الخطورة",
                    nameof(ProviderFindingRow.SeverityLabel), 90),
                Column("الكود", nameof(ProviderFindingRow.Code), 270),
                Column("النطاق",
                    nameof(ProviderFindingRow.ScopeLabel), 150),
                StarColumn("الرسالة",
                    nameof(ProviderFindingRow.Message)));
            providerPanel.Children.Add(_providerFindingsGrid);

            var copierCard = MakeCard(
                "٥) جاهزية الناسخ وتقريره",
                out var copierPanel);
            ConfigureText(_copierSummaryText, "PgBodyStyle");
            copierPanel.Children.Add(_copierSummaryText);
            ConfigureText(_copierContractText, "PgMutedStyle");
            _copierContractText.Margin = new Thickness(0, 6, 0, 0);
            copierPanel.Children.Add(_copierContractText);
            ConfigureText(_copyProgressText, "PgMutedStyle");
            _copyProgressText.Margin = new Thickness(0, 6, 0, 0);
            copierPanel.Children.Add(_copyProgressText);
            copierPanel.Children.Add(MakeLabel(
                "جاهزية وصف كل جدول لعقد الناسخ"));
            ConfigureGrid(_copierTablesGrid, 245,
                Column("#", nameof(CopierTableRow.Order), 45),
                Column("الجدول", nameof(CopierTableRow.Table), 160),
                Column("المفتاح", nameof(CopierTableRow.KeyLabel), 150),
                Column("أعمدة الفلوس",
                    nameof(CopierTableRow.MoneyColumnsLabel), 180),
                Column("الحالة",
                    nameof(CopierTableRow.StatusLabel), 115),
                StarColumn("ملاحظات الجاهزية",
                    nameof(CopierTableRow.IssuesLabel)));
            copierPanel.Children.Add(_copierTablesGrid);
            copierPanel.Children.Add(MakeLabel(
                "تقرير نسخ مسلَّم من الخارج (إن وُجد)"));
            ConfigureText(_copyResultSummaryText, "PgBodyStyle");
            copierPanel.Children.Add(_copyResultSummaryText);
            ConfigureGrid(_copyOutcomesGrid, 205,
                Column("الجدول", nameof(CopyOutcomeRow.Table), 160),
                Column("قُرئ", nameof(CopyOutcomeRow.RowsReadLabel), 95),
                Column("كُتب",
                    nameof(CopyOutcomeRow.RowsWrittenLabel), 95),
                Column("دفعات", nameof(CopyOutcomeRow.BatchesLabel), 80),
                Column("لقطة المصدر",
                    nameof(CopyOutcomeRow.SourceRowsLabel), 115),
                Column("لقطة الهدف",
                    nameof(CopyOutcomeRow.TargetRowsLabel), 115),
                StarColumn("بصمة المحتوى",
                    nameof(CopyOutcomeRow.ChecksumLabel)));
            _copyOutcomesGrid.Margin = new Thickness(0, 10, 0, 0);
            copierPanel.Children.Add(_copyOutcomesGrid);

            if (Content is ScrollViewer scrollViewer &&
                scrollViewer.Content is StackPanel root)
            {
                root.Children.Add(providerCard);
                root.Children.Add(copierCard);
            }
        }

        private Border MakeCard(string title, out StackPanel panel)
        {
            panel = new StackPanel();
            var titleText = new TextBlock { Text = title };
            ConfigureText(titleText, "PgSectionTitleStyle");
            panel.Children.Add(titleText);
            var card = new Border { Child = panel };
            if (TryFindResource("PgCardStyle") is Style cardStyle)
                card.Style = cardStyle;
            return card;
        }

        private TextBlock MakeLabel(string text)
        {
            var label = new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 12, 0, 6)
            };
            ConfigureText(label, "PgBodyStyle");
            return label;
        }

        private void ConfigureText(TextBlock text, string styleKey)
        {
            if (TryFindResource(styleKey) is Style style)
                text.Style = style;
            text.TextWrapping = TextWrapping.Wrap;
        }

        private void ConfigureGrid(
            DataGrid grid, double height,
            params DataGridTextColumn[] columns)
        {
            if (TryFindResource("PgGridStyle") is Style gridStyle)
                grid.Style = gridStyle;
            grid.Height = height;
            grid.Margin = new Thickness(0, 10, 0, 0);
            grid.AutoGenerateColumns = false;
            grid.IsReadOnly = true;
            foreach (var column in columns)
                grid.Columns.Add(column);
        }

        private DataGridTextColumn Column(
            string header, string path, double width) =>
            MakeColumn(header, path, new DataGridLength(width));

        private DataGridTextColumn StarColumn(
            string header, string path) =>
            MakeColumn(header, path,
                new DataGridLength(1, DataGridLengthUnitType.Star));

        private DataGridTextColumn MakeColumn(
            string header, string path, DataGridLength width)
        {
            var column = new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path),
                Width = width
            };
            if (TryFindResource("PgWrapCellStyle") is Style cellStyle)
                column.ElementStyle = cellStyle;
            return column;
        }

        /// <summary>
        /// رفض المدخلات الفاسدة بنيويًا قبل أي عرض، حتى لا
        /// تتحول قيمة null خفية إلى انهيار أو نتيجة مضللة.
        /// </summary>
        private void ValidateDeliveredData()
        {
            if (_tables is not null && _tables.Any(t => t is null))
                throw new ArgumentException(
                    "وصف الجداول يحمل عنصرًا فارغًا.");
            if (_sourceSnapshots is not null &&
                _sourceSnapshots.Any(s => s is null))
                throw new ArgumentException(
                    "لقطات المصدر تحمل عنصرًا فارغًا.");
            if (_targetSnapshots is not null &&
                _targetSnapshots.Any(s => s is null))
                throw new ArgumentException(
                    "لقطات الهدف تحمل عنصرًا فارغًا.");

            if (_providerInput is not null &&
                _providerInput.SelectedProvider is not
                    (DatabaseProviderKind.Sqlite or
                     DatabaseProviderKind.PostgreSql))
                throw new ArgumentException(
                    "المزوّد المختار في مدخلات الجاهزية غير معروف.");
            if (_providerInput?.Sqlite is { } sqlite &&
                (sqlite.Mode is not
                     (SqliteOpenModePlan.ReadWriteCreate or
                      SqliteOpenModePlan.ReadWrite or
                      SqliteOpenModePlan.ReadOnly) ||
                 sqlite.Cache is not
                     (SqliteCacheModePlan.Default or
                      SqliteCacheModePlan.Private or
                      SqliteCacheModePlan.Shared)))
                throw new ArgumentException(
                    "خطة SQLite المسلَّمة تحمل وضعًا غير معروف.");
            if (_providerInput?.Postgres is { } postgres &&
                (postgres.SslMode is not
                     (PgSslModePlan.Disable or PgSslModePlan.Prefer or
                      PgSslModePlan.Require or PgSslModePlan.VerifyCA or
                      PgSslModePlan.VerifyFull) ||
                 postgres.SecretSource is not
                     (PgSecretSource.None or
                      PgSecretSource.EnvironmentVariable or
                      PgSecretSource.ProtectedStore or
                      PgSecretSource.ExternalSecretManager)))
                throw new ArgumentException(
                    "خطة PostgreSQL المسلَّمة تحمل وضع SSL أو " +
                    "مصدر سرّ غير معروف.");

            if (_copyProgress is not null &&
                (string.IsNullOrWhiteSpace(_copyProgress.Table) ||
                 _copyProgress.RowsCopiedInTable < 0 ||
                 _copyProgress.RowsCopiedTotal <
                     _copyProgress.RowsCopiedInTable ||
                 _copyProgress.TablesCompleted < 0 ||
                 _copyProgress.TablesTotal <= 0 ||
                 _copyProgress.TablesCompleted >
                     _copyProgress.TablesTotal))
                throw new ArgumentException(
                    "تقدّم النسخ المسلَّم متناقض أو بلا جدول.");

            if (_copyResult is null)
                return;
            if (_copyResult.Tables is null ||
                _copyResult.Reconciliation is null ||
                _copyResult.Reconciliation.Tables is null)
                throw new ArgumentException(
                    "تقرير النسخ المسلَّم ناقص البنية.");
            foreach (var outcome in _copyResult.Tables)
            {
                if (outcome is null ||
                    string.IsNullOrWhiteSpace(outcome.Table) ||
                    outcome.RowsRead < 0 ||
                    outcome.RowsWritten < 0 ||
                    outcome.Batches < 0 ||
                    outcome.SourceSnapshot is null ||
                    string.IsNullOrWhiteSpace(
                        outcome.SourceSnapshot.Table) ||
                    outcome.SourceSnapshot.RowCount < 0 ||
                    (outcome.TargetSnapshot is not null &&
                     (string.IsNullOrWhiteSpace(
                          outcome.TargetSnapshot.Table) ||
                      outcome.TargetSnapshot.RowCount < 0)))
                    throw new ArgumentException(
                        "تقرير النسخ يحمل حصيلة جدول ناقصة " +
                        "أو أعدادًا سالبة.");
            }
        }

        /// <summary>
        /// حساب عرض المزوّد والناسخ من المدخلات المسلَّمة
        /// ونتائج الأقسام السابقة. لا منفّذ مصدر/هدف يُبنى
        /// هنا ولا أي عملية نسخ تُبدأ.
        /// </summary>
        private void RenderProviderAndCopier(
            PgMigrationPlanOptions options, decimal tolerance)
        {
            var copyOptions = new PgCopyOptions(
                options.BatchSize, tolerance,
                RequireEmptyTarget: true);
            LastCopyOptions = copyOptions;

            var providerInput = EffectiveProviderInput();
            var providerReadiness =
                PostgresProviderReadiness.Check(providerInput);
            LastProviderReadiness = providerReadiness;

            var postgresReadiness =
                providerInput.SelectedProvider ==
                    DatabaseProviderKind.PostgreSql
                    ? providerReadiness
                    : PostgresProviderReadiness.Check(
                        providerInput with
                        {
                            SelectedProvider =
                                DatabaseProviderKind.PostgreSql
                        });
            LastPostgresReadiness = postgresReadiness;

            RenderProvider(
                providerInput, providerReadiness, postgresReadiness);
            RenderCopier(copyOptions, postgresReadiness);
        }

        /// <summary>
        /// مدخلات المزوّد الفعلية للعرض: ما سُلّم من الخارج،
        /// على أن نتيجة هذه الصفحة نفسها (تدقيق/خطة/مطابقة)
        /// تحسم علمها متى حُسبت حتى لا يعرض القسم جاهزية
        /// تناقض الأقسام السابقة. بقية الأعلام
        /// (حزمة/ترحيلات/نسخ/استعادة/تجربة) لا تُخترع:
        /// غيابها يبقى مانعًا ظاهرًا.
        /// </summary>
        private PgProviderReadinessInput EffectiveProviderInput()
        {
            var input = _providerInput ??
                new PgProviderReadinessInput(
                    DatabaseProviderKind.PostgreSql);
            return input with
            {
                // حزمة Npgsql مضافة فعليًا (مهمة 61) وفحص
                // الاتصال الناجح في هذه الصفحة تجربة فعلية.
                NpgsqlPackageReferenced = true,
                DisposableTrialConnectionPassed =
                    _pgStatus is { IsReady: true }
                    || input.DisposableTrialConnectionPassed,
                ModelAuditReady = LastAudit is not null
                    ? LastAudit.IsReady
                    : input.ModelAuditReady,
                MigrationPlanExecutable = LastPlan is not null
                    ? LastPlan.IsExecutable
                    : input.MigrationPlanExecutable,
                ReconciliationReady = LastReconciliation is not null
                    ? LastReconciliation.IsReconciled
                    : input.ReconciliationReady ||
                      _copyResult is
                      {
                          IsReconciled: true,
                          Tables: { Count: > 0 }
                      }
            };
        }

        private void RenderProvider(
            PgProviderReadinessInput input,
            PgProviderReadinessResult readiness,
            PgProviderReadinessResult postgresReadiness)
        {
            _providersGrid.ItemsSource =
                DatabaseProviderCatalog.All
                    .Select(d => new ProviderRow(
                        d.DisplayName,
                        d.IsCurrentRuntimeDefault
                            ? "الحالي الافتراضي"
                            : d.Kind ==
                              DatabaseProviderKind.PostgreSql
                                ? "فعلي خلف تفعيل صريح"
                                : "متاح",
                        d.EfCoreProviderPackageId,
                        d.AdoNetProviderPackageId,
                        CapabilitiesLabel(d.Capabilities),
                        d.Notes))
                    .ToList();

            _providerFindingsGrid.ItemsSource = readiness.Findings
                .OrderBy(f => ProviderSeverityRank(f.Severity))
                .ThenBy(f => f.Code, StringComparer.Ordinal)
                .Select(f => new ProviderFindingRow(
                    ProviderSeverityLabel(f.Severity), f.Code,
                    f.BlocksCutoverOnly
                        ? "يمنع القطع فقط"
                        : f.Severity ==
                            PgProviderFindingSeverity.Blocker
                            ? "يمنع التجربة والقطع"
                            : "لا يمنع",
                    f.Message))
                .ToList();

            var planLabel =
                input.SelectedProvider ==
                    DatabaseProviderKind.Sqlite
                    ? input.Sqlite is null
                        ? "لا خطة SQLite مسلَّمة للصفحة"
                        : "خطة SQLite مسلَّمة: " +
                          input.Sqlite.RedactedSummary()
                    : input.Postgres is null
                        ? "لا خطة اتصال PostgreSQL مسلَّمة؛ " +
                          "لا مضيف ولا قاعدة ولا مستخدم " +
                          "يُخترع هنا"
                        : "خطة PostgreSQL مسلَّمة: " +
                          input.Postgres.RedactedSummary() +
                          "؛ السر مرجع خارجي فقط ولا يُعرض";

            var selectedReadinessLabel =
                input.SelectedProvider ==
                    DatabaseProviderKind.Sqlite
                    ? "البقاء على SQLite الحالي: " +
                      ReadyLabel(readiness.IsReadyForTrial) +
                      "؛ وهذا لا يعني جاهزية قطع PostgreSQL. " +
                      "هدف PostgreSQL — التجربة المعزولة: " +
                      ReadyLabel(postgresReadiness.IsReadyForTrial) +
                      "؛ القطع الإنتاجي: " +
                      ReadyLabel(postgresReadiness.IsReadyForCutover) +
                      $" ({postgresReadiness.Blockers} مانعًا، " +
                      $"{postgresReadiness.Warnings} تحذيرًا)"
                    : "التجربة المعزولة: " +
                      ReadyLabel(readiness.IsReadyForTrial) +
                      "؛ القطع الإنتاجي: " +
                      ReadyLabel(readiness.IsReadyForCutover) +
                      $" ({readiness.Blockers} مانعًا، " +
                      $"{readiness.Warnings} تحذيرًا)";

            _providerSummaryText.Text =
                $"المزوّد الافتراضي الحالي: " +
                $"{ProviderLabel(DatabaseProviderCatalog.DefaultKind)}؛ " +
                $"المختار في فحص الجاهزية: " +
                $"{ProviderLabel(input.SelectedProvider)}. " +
                $"{selectedReadinessLabel}. {planLabel}. " +
                "هذا عرض جاهزية فقط: لا اتصال ولا تبديل " +
                "مزوّد ولا تفعيل تلقائي.";
        }

        private void RenderCopier(
            PgCopyOptions copyOptions,
            PgProviderReadinessResult postgresReadiness)
        {
            var rows = CopierRows();
            _copierTablesGrid.ItemsSource = rows;

            var gates = new List<string>();
            if (_tables is null || _tables.Count == 0)
                gates.Add("لا وصف جداول مسلَّم بعد");
            if (LastAudit is null)
                gates.Add("لا نتيجة تدقيق نموذج بعد");
            else if (!LastAudit.IsReady)
                gates.Add(
                    $"تدقيق النموذج فيه {LastAudit.Blockers} مانعًا");
            if (LastPlan is null)
                gates.Add("لا خطة ترحيل محسوبة بعد");
            else if (!LastPlan.IsExecutable)
                gates.Add("خطة الترحيل غير قابلة للتنفيذ بعد");
            if (!postgresReadiness.IsReadyForTrial)
            {
                var trialBlockers = postgresReadiness.Findings.Count(
                    f => f.Severity ==
                             PgProviderFindingSeverity.Blocker &&
                         !f.BlocksCutoverOnly);
                gates.Add(
                    $"جاهزية PostgreSQL للتجربة ناقصة " +
                    $"({trialBlockers} مانع تجربة)");
            }
            // حتى لو اكتمل كل ما سبق، الصفحة لا تحمل منفّذين
            // حقيقيين؛ هذا مانع تشغيل مقصود في هذه الموجة.
            gates.Add(
                "منفّذا قراءة المصدر وكتابة الهدف غير مسلَّمين " +
                "لهذه الصفحة، والتشغيل يحتاج قرارًا مستقلًا");

            var descriptivelyReady =
                rows.Count(r => r.StatusLabel == "جاهز وصفيًا");
            _copierSummaryText.Text =
                $"جاهزية وصف الجداول لعقد الناسخ: " +
                $"{descriptivelyReady} من {rows.Count} جدولًا " +
                "جاهز وصفيًا. تشغيل النسخ من هذه الصفحة: " +
                "غير مفعَّل. بوابات التشغيل المفتوحة: " +
                string.Join("؛ ", gates) + ".";

            _copierContractText.Text =
                "عقد SqliteToPostgresCopier المعروض: " +
                $"حجم الدفعة {copyOptions.BatchSize} صفًا، " +
                $"التفاوت المالي {Money(copyOptions.MoneyTolerance)}، " +
                "هدف فارغ إلزامي، قراءة بترقيم مفتاحي، " +
                "معاملة هدف واحدة، ولا التزام إلا بعد مطابقة " +
                "كاملة؛ أي فرق أو خطأ يعني تراجعًا كاملًا.";

            _copyProgressText.Text = _copyProgress is null
                ? "لا تقدّم نسخ مسلَّم من الخارج."
                : $"آخر تقدّم مسلَّم: الجدول {_copyProgress.Table}، " +
                  $"{NumberLabel(_copyProgress.RowsCopiedInTable)} " +
                  "صفًا في الجدول، " +
                  $"{NumberLabel(_copyProgress.RowsCopiedTotal)} " +
                  "صفًا إجمالًا، واكتمل " +
                  $"{_copyProgress.TablesCompleted} من " +
                  $"{_copyProgress.TablesTotal} جدولًا. " +
                  "التقدّم عرض لما سُلّم، لا تشغيل من الصفحة.";

            RenderCopyResult();
        }

        private void RenderCopyResult()
        {
            if (_copyResult is null)
            {
                _copyResultSummaryText.Text =
                    "لم يُسلَّم تقرير نسخ خارجي؛ غيابه لا يعني " +
                    "نجاحًا ولا فشلًا، والناسخ لم يُشغَّل من " +
                    "هذه الصفحة.";
                _copyOutcomesGrid.ItemsSource = null;
                return;
            }

            var consistency =
                _copyResult.Tables.Count == 0
                    ? " تنبيه: تقرير بلا جداول ليس دليل نسخ " +
                      "ولا مطابقة ولا قطع."
                    : _copyResult.Committed &&
                      !_copyResult.IsReconciled
                        ? " تنبيه: التقرير متناقض (التزام بلا " +
                          "مطابقة كاملة) فلا يُعتمد حتى يُفسَّر."
                        : !_copyResult.Committed &&
                          _copyResult.IsReconciled
                            ? " تنبيه: مطابقة كاملة بلا التزام؛ " +
                              "يُفسَّر سبب عدم الالتزام قبل أي قطع."
                            : string.Empty;
            _copyResultSummaryText.Text =
                $"تقرير خارجي: {_copyResult.Tables.Count} جدولًا، " +
                $"{NumberLabel(_copyResult.TotalRows)} صفًا مكتوبًا، " +
                $"المطابقة: " +
                $"{(_copyResult.IsReconciled &&
                    _copyResult.Tables.Count > 0
                    ? "كاملة"
                    : "غير مثبتة")}، " +
                $"الالتزام: " +
                $"{(_copyResult.Committed ? "تم" : "لم يتم")}." +
                consistency +
                " الصفحة تعرض التقرير فقط ولا تعيد تشغيله.";

            _copyOutcomesGrid.ItemsSource = _copyResult.Tables
                .Select(o => new CopyOutcomeRow(
                    o.Table,
                    NumberLabel(o.RowsRead),
                    NumberLabel(o.RowsWritten),
                    NumberLabel(o.Batches),
                    NumberLabel(o.SourceSnapshot.RowCount),
                    o.TargetSnapshot is null
                        ? "لا لقطة هدف"
                        : NumberLabel(o.TargetSnapshot.RowCount),
                    CopyChecksumLabel(o)))
                .ToList();
        }

        private static string CopyChecksumLabel(
            PgTableCopyOutcome outcome)
        {
            var source = outcome.SourceSnapshot.Checksum;
            var target = outcome.TargetSnapshot?.Checksum;
            if (string.IsNullOrWhiteSpace(source) ||
                string.IsNullOrWhiteSpace(target))
                return "غير محسوبة في الجهتين";
            return string.Equals(
                    source, target, StringComparison.OrdinalIgnoreCase)
                ? "متطابقة"
                : "مختلفة";
        }

        /// <summary>
        /// فحص وصف كل جدول مقابل شروط عقد الناسخ وحدها
        /// (مفتاح عددي واحد، أنواع معلنة، لا فلوس عائمة،
        /// تبعيات سابقة) دون قراءة أي صف.
        /// </summary>
        private List<CopierTableRow> CopierRows()
        {
            if (_tables is null || _tables.Count == 0)
                return new List<CopierTableRow>();

            var ordered = OrderedTables();
            var firstPosition = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < ordered.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(ordered[i].Name) &&
                    !firstPosition.ContainsKey(ordered[i].Name))
                    firstPosition[ordered[i].Name] = i;
            }

            var rows = new List<CopierTableRow>();
            for (var i = 0; i < ordered.Count; i++)
            {
                var table = ordered[i];
                var issues = new List<string>();
                var columns = table.Columns?
                    .Where(c => c is not null).ToList() ??
                    new List<PgColumnDescriptor>();

                if (string.IsNullOrWhiteSpace(table.Name))
                    issues.Add("جدول بلا اسم");
                if (table.Columns is null || table.Columns.Count == 0)
                    issues.Add("لا أعمدة في الوصف");
                else if (columns.Count != table.Columns.Count)
                    issues.Add("الوصف يحمل عمودًا فارغًا");

                var duplicateColumns = columns
                    .Where(c => !string.IsNullOrWhiteSpace(c.Name))
                    .GroupBy(c => c.Name,
                        StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key)
                    .ToList();
                if (columns.Any(c =>
                        string.IsNullOrWhiteSpace(c.Name)))
                    issues.Add("عمود بلا اسم");
                if (duplicateColumns.Count > 0)
                    issues.Add("أعمدة مكررة: " +
                               string.Join("، ", duplicateColumns));
                if (columns.Any(c =>
                        c.ClrKind == PgClrKind.Unknown))
                    issues.Add("أعمدة بنوع غير معلن");
                if (columns.Any(c => c.IsMoney &&
                        c.ClrKind is PgClrKind.Double
                            or PgClrKind.Single))
                    issues.Add("عمود فلوس عائم يحتاج إصلاح نوع");

                var keys = columns.Where(c => c.IsPrimaryKey).ToList();
                if (keys.Count != 1)
                    issues.Add(
                        $"المفتاح الأساسي {keys.Count} لا واحد");
                else if (keys[0].ClrKind is not
                         (PgClrKind.Int32 or PgClrKind.Int64))
                    issues.Add("المفتاح الأساسي غير عددي");

                foreach (var dependency in table.Dependencies)
                {
                    if (!firstPosition.TryGetValue(
                            dependency, out var position))
                        issues.Add(
                            $"تبعية خارج الوصف: {dependency}");
                    else if (position >= i)
                        issues.Add(
                            $"التبعية {dependency} لا تسبق الجدول");
                }

                var auditBlockers = LastAudit?.Findings.Count(f =>
                    f.Severity == PgFindingSeverity.Blocker &&
                    string.Equals(f.Table, table.Name,
                        StringComparison.OrdinalIgnoreCase)) ?? 0;
                if (auditBlockers > 0)
                    issues.Add(
                        $"{auditBlockers} مانع تدقيق في الجدول");

                var moneyColumns = columns
                    .Where(c => c.IsMoney)
                    .Select(c => c.Name)
                    .ToList();
                rows.Add(new CopierTableRow(
                    i + 1,
                    string.IsNullOrWhiteSpace(table.Name)
                        ? "—"
                        : table.Name,
                    keys.Count == 0
                        ? "لا مفتاح معلن"
                        : string.Join("، ", keys.Select(
                            k => $"{k.Name} ({k.ClrKind})")),
                    moneyColumns.Count == 0
                        ? "لا أعمدة فلوس معلنة"
                        : string.Join("، ", moneyColumns),
                    issues.Count == 0 ? "جاهز وصفيًا" : "غير جاهز",
                    issues.Count == 0
                        ? "لا ملاحظات على الوصف"
                        : string.Join("؛ ", issues)));
            }
            return rows;
        }

        private List<PgTableDescriptor> OrderedTables()
        {
            var tables = _tables!;
            if (LastPlan is null || LastPlan.TableOrder.Count == 0)
                return tables.ToList();

            var used = new bool[tables.Count];
            var ordered = new List<PgTableDescriptor>();
            foreach (var name in LastPlan.TableOrder)
            {
                for (var i = 0; i < tables.Count; i++)
                {
                    if (!used[i] && string.Equals(
                            tables[i].Name, name,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        used[i] = true;
                        ordered.Add(tables[i]);
                        break;
                    }
                }
            }
            for (var i = 0; i < tables.Count; i++)
            {
                if (!used[i])
                    ordered.Add(tables[i]);
            }
            return ordered;
        }

        private static string ReadyLabel(bool ready) =>
            ready ? "جاهزة" : "غير جاهزة";

        private static string CapabilitiesLabel(
            DatabaseProviderCapabilities capabilities)
        {
            var labels = new List<string>();
            if (capabilities.ConcurrentWriters)
                labels.Add("كتّاب متزامنون");
            if (capabilities.Schemas)
                labels.Add("مخططات");
            if (capabilities.Sequences)
                labels.Add("تسلسلات");
            if (capabilities.RowLevelSecurity)
                labels.Add("أمان على مستوى الصف");
            if (capabilities.ReturningClause)
                labels.Add("RETURNING");
            if (capabilities.ServerSideBackup)
                labels.Add("نسخ احتياطي خادمي");
            return labels.Count == 0
                ? "لا قدرات فارقة معلنة"
                : string.Join("، ", labels);
        }

        private static int ProviderSeverityRank(
            PgProviderFindingSeverity severity) =>
            severity switch
            {
                PgProviderFindingSeverity.Blocker => 0,
                PgProviderFindingSeverity.Warning => 1,
                _ => 2
            };

        /// <summary>عنوان عرض لمزوّد قاعدة معروف للخطة.</summary>
        public static string ProviderLabel(
            DatabaseProviderKind kind) =>
            kind switch
            {
                DatabaseProviderKind.Sqlite => "SQLite",
                DatabaseProviderKind.PostgreSql => "PostgreSQL",
                _ => kind.ToString()
            };

        /// <summary>عنوان عربي لخطورة ملاحظة جاهزية المزوّد.</summary>
        public static string ProviderSeverityLabel(
            PgProviderFindingSeverity severity) =>
            severity switch
            {
                PgProviderFindingSeverity.Blocker => "مانع",
                PgProviderFindingSeverity.Warning => "تحذير",
                PgProviderFindingSeverity.Info => "معلومة",
                _ => severity.ToString()
            };

        private bool TryReadOptions(
            out PgMigrationPlanOptions options,
            out decimal tolerance, out string error)
        {
            options = new PgMigrationPlanOptions();
            tolerance = 0m;
            error = string.Empty;

            if (!int.TryParse(BatchSizeBox.Text.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var batch) ||
                batch <= 0)
            {
                error = "حجم دفعة النسخ يجب أن يكون عددًا " +
                        "صحيحًا موجبًا.";
                return false;
            }

            if (!int.TryParse(KeepSourceDaysBox.Text.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var days) ||
                days < 0)
            {
                error = "مدة إبقاء المصدر للقراءة لا تكون سالبة.";
                return false;
            }

            if (!decimal.TryParse(MoneyToleranceBox.Text.Trim(),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture, out tolerance) ||
                tolerance < 0m)
            {
                error = "التفاوت المالي المقبول لا يكون سالبًا، " +
                        "ويُكتب بنقطة عشرية.";
                return false;
            }

            options = new PgMigrationPlanOptions(batch, days);
            return true;
        }

        private static int SeverityRank(PgFindingSeverity severity) =>
            severity switch
            {
                PgFindingSeverity.Blocker => 0,
                PgFindingSeverity.Warning => 1,
                _ => 2
            };

        /// <summary>عنوان عربي لخطورة ملاحظة التدقيق.</summary>
        public static string SeverityLabel(PgFindingSeverity severity) =>
            severity switch
            {
                PgFindingSeverity.Blocker => "مانع",
                PgFindingSeverity.Warning => "تحذير",
                PgFindingSeverity.Info => "معلومة",
                _ => severity.ToString()
            };

        /// <summary>عنوان عربي لمرحلة خطة الترحيل.</summary>
        public static string PhaseLabel(PgMigrationPhase phase) =>
            phase switch
            {
                PgMigrationPhase.Preflight => "ما قبل الطيران",
                PgMigrationPhase.Schema => "المخطط",
                PgMigrationPhase.DataCopy => "نسخ البيانات",
                PgMigrationPhase.SequenceReset => "ضبط التسلسلات",
                PgMigrationPhase.Constraints => "القيود والفهارس",
                PgMigrationPhase.Validation => "المطابقة",
                PgMigrationPhase.Cutover => "القطع والرجوع",
                _ => phase.ToString()
            };

        /// <summary>عنوان عربي لحالة مطابقة جدول.</summary>
        public static string StatusLabel(
            PgReconciliationStatus status) =>
            status switch
            {
                PgReconciliationStatus.Match => "متطابق",
                PgReconciliationStatus.Mismatch => "فيه فرق",
                PgReconciliationStatus.MissingInTarget =>
                    "ناقص في الهدف",
                PgReconciliationStatus.ExtraInTarget =>
                    "زائد في الهدف",
                _ => status.ToString()
            };

        private static string NumberLabel(long? value) =>
            value?.ToString("N0", CultureInfo.InvariantCulture)
            ?? "—";

        private static string MatchLabel(bool? matches) =>
            matches switch
            {
                true => "متطابقة",
                false => "مختلفة",
                null => "غير محسوبة"
            };

        private static string MoneyDifferencesLabel(
            IReadOnlyList<PgMoneyDifference> differences)
        {
            if (differences.Count == 0)
                return "لا فروق";
            return string.Join("؛ ", differences.Select(d =>
                d.Difference.HasValue
                    ? $"{d.Column}: مصدر {Money(d.Source)}، " +
                      $"هدف {Money(d.Target)}، " +
                      $"فرق {Money(d.Difference)}"
                    : $"{d.Column}: " +
                      (d.Source.HasValue
                          ? "غائب من الهدف"
                          : "غائب من المصدر") +
                      $" (مصدر {Money(d.Source)}، " +
                      $"هدف {Money(d.Target)})"));
        }

        private static string Money(decimal? value) =>
            value?.ToString("N2", CultureInfo.InvariantCulture)
            ?? "—";
    }
}
