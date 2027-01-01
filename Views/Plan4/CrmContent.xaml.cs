// CrmContent.xaml.cs
// [خطة 4 — موجة 5] صفحة CRM وملف العميل 360: عرض عربي RTL
// مربوط بمنطق Services/Plan4 (CrmPipelineLogic و
// CrmOfferConverter وClient360Aggregator)، وملف العميل الحقيقي
// يُجلب قراءة فقط عبر Client360Adapter بسياق قصير العمر يملكه
// المحوّل ويغلقه — لا السياق المشترك، ولا حفظ ولا إرسال هنا.
// الافتراضي بيانات حقيقية من AppDbContext عبر كيانات Plan4
// (Plan4CrmOpportunityEntity/Plan4CrmFollowUpEntity/
// Plan4CrmOfferEntity/Plan4CrmOfferLineEntity و
// Plan4CrmOpportunityStageChangeEntity) قراءة وحفظًا دائمًا
// بـSet<T> حتى لا يعتمد على اسم خاصية DbSet. غياب الصفوف
// أو تعذر التحميل (جداول غير مرحّلة بعد) حالة فارغة صادقة
// بسبب ظاهر — التجريبي الموسوم يبقى للمعاينة الصريحة فقط
// عبر LoadDemoData ولا يُحمَّل افتراضيًا أبدًا. CompanyId=1
// نطاق المكتب الوحيد الحالي حتى يوجد سياق شركات فعلي.
// القيمة المجهولة تظهر «غير معروفة» ولا تُعامل صفرًا، ومصدر
// احتمال الإغلاق (يدوي/افتراضي مرحلة/مرحلة مغلقة) ظاهر بجانبه.
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Client360;
using SimpleAccountingAppNew.Services.Plan4.Crm;

namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class CrmContent : UserControl
    {
        private bool _isCrmDemoData;
        private bool _isClient360DemoData;
        private string _statusText =
            "جارٍ تحميل فرص CRM الحقيقية من قاعدة البرنامج…";
        private bool _loadingReal;
        private Client360Profile? _currentProfile;
        private bool _assistantBusy;

        /// <summary>نطاق المكتب الوحيد الحالي في كيانات Plan4.</summary>
        public const long Plan4CompanyId = 1;

        /// <summary>
        /// مصنع سياق قابل للحقن (اختبار/قاعدة أخرى)؛ الافتراضي
        /// AppDbContextFactory.Default وكل سياق قصير العمر.
        /// </summary>
        public Func<AppDbContext>? ContextFactory { get; set; }

        private AppDbContext CreateContext() =>
            ContextFactory?.Invoke()
            ?? AppDbContextFactory.Default.CreateDbContext();

        // جيل آخر تحميل: نتيجة طلب سبقه طلب أحدث (أو LoadData)
        // لا تُعرض فوق الأحدث مهما تأخر وصولها.
        private int _loadGeneration;

        /// <summary>
        /// هل في الصفحة الآن قسم تجريبي موسوم؟ (CRM أو ملف
        /// العميل) — يختفي الوسم فقط إن كان القسمان حقيقيين.
        /// </summary>
        public bool IsDemoData =>
            _isCrmDemoData || _isClient360DemoData;

        /// <summary>هل أقسام فرص CRM المعروضة تجريبية؟</summary>
        public bool IsCrmDemoData => _isCrmDemoData;

        /// <summary>هل ملف العميل 360 المعروض تجريبي؟</summary>
        public bool IsClient360DemoData => _isClient360DemoData;

        /// <summary>
        /// معرّف العميل صاحب الملف المعروض إن عُرف برقمه في
        /// القاعدة؛ null للتجريبي ولغياب العميل.
        /// </summary>
        public int? LoadedClient360Id { get; private set; }

        public CrmContent()
        {
            InitializeComponent();
            FillStageCombo(OppStageCombo);
            FillStageCombo(OppNewStageCombo);
            OfferStatusCombo.ItemsSource = Enum
                .GetValues<CrmOfferStatus>()
                .Select(st => new ComboBoxItem
                {
                    Content = CrmOfferConverter.StatusLabel(st),
                    Tag = st
                }).ToList();
            OfferStatusCombo.SelectedIndex = 0;
            var today = DateOnly.FromDateTime(DateTime.Today);
            FollowUpDuePicker.SelectedDate = DateTime.Today;
            // حالة فارغة صادقة فورًا، ثم الحقيقي عند الظهور —
            // لا تجريبي يسبق الحقيقي ولو لحظة.
            LoadData(
                Array.Empty<CrmOpportunity>(),
                Array.Empty<CrmFollowUp>(),
                Array.Empty<CrmOffer>(),
                EmptyClient360(), today, isDemoData: false);
            ClearClient360(
                "لم يُختر عميل بعد؛ أدخل رقم عميل قائم أو اربط "
                + "فرصة برقم عميلها فيظهر ملفه الحقيقي هنا.");
            Loaded += async (_, _) =>
            {
                PrefillContractOfficeFromFoundation();
                await LoadFromDatabaseAsync();
            };
        }

        private static void FillStageCombo(ComboBox combo)
        {
            combo.ItemsSource = Enum.GetValues<CrmStage>()
                .Select(st => new ComboBoxItem
                {
                    Content = CrmPipelineLogic.StageLabel(st),
                    Tag = st
                }).ToList();
            combo.SelectedIndex = 0;
        }

        private static Client360Input EmptyClient360() =>
            new Client360Input
            {
                Client = new Client360ClientDto
                {
                    Id = string.Empty, Name = string.Empty
                }
            };

        /// <summary>
        /// يعرض البيانات التجريبية الموسومة نسبة إلى يوم معطى،
        /// حتى تبقى المتابعات المتأخرة والقريبة كما هي مقصودة
        /// في أي يوم تُفتح فيه الصفحة.
        /// </summary>
        public void LoadDemoData(DateOnly today) =>
            LoadData(
                CreateDemoOpportunities(today),
                CreateDemoFollowUps(today),
                CreateDemoOffers(today),
                CreateDemoClient360(today),
                today,
                isDemoData: true);

        /// <summary>
        /// نقطة الربط الحقيقي: بيانات جاهزة من منطق خطة 4 فقط.
        /// لا جلب ولا حفظ هنا؛ المستدعي مسؤول عن مصدره، والوسم
        /// التجريبي يختفي فقط إن صرّح أن البيانات ليست تجريبية.
        /// </summary>
        public void LoadData(
            IReadOnlyList<CrmOpportunity> opportunities,
            IReadOnlyList<CrmFollowUp> followUps,
            IReadOnlyList<CrmOffer> offers,
            Client360Input client360,
            DateOnly today,
            bool isDemoData = false)
        {
            ArgumentNullException.ThrowIfNull(opportunities);
            ArgumentNullException.ThrowIfNull(followUps);
            ArgumentNullException.ThrowIfNull(offers);
            ArgumentNullException.ThrowIfNull(client360);

            // عرض صريح جديد يبطل أي جلب 360 ما زال في الطريق.
            _loadGeneration++;
            _isCrmDemoData = isDemoData;
            _isClient360DemoData = isDemoData;
            LoadedClient360Id = !isDemoData && int.TryParse(
                client360.Client?.Id,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var loadedClientId) && loadedClientId > 0
                    ? loadedClientId
                    : null;
            UpdateDemoBanner();

            var summary = CrmPipelineLogic.Summarize(opportunities, today);
            OpenCountText.Text = summary.OpenCount.ToString(
                CultureInfo.InvariantCulture);
            ClosedCountText.Text =
                $"مكسب {summary.WonCount} — خسارة {summary.LostCount}";
            OpenKnownValueText.Text = Money(summary.OpenKnownValue, null);
            OpenUnknownValueText.Text = summary.OpenUnknownValueCount == 0
                ? "كل القيم المفتوحة معروفة"
                : $"و{summary.OpenUnknownValueCount} فرصة مجهولة القيمة "
                    + "خارج المجموع";
            WeightedValueText.Text =
                Money(summary.WeightedOpenKnownValue, null);
            WonValueText.Text =
                $"قيمة المكسب المعروفة {Money(summary.WonKnownValue, null)}";
            WinRateText.Text = summary.WinRatePercent is { } winRate
                ? Percent(winRate)
                : "لا إغلاق بعد";
            OverdueCountText.Text =
                $"متابعات فرص متأخرة: {summary.OverdueFollowUps.Count}";

            StageSummaryGrid.ItemsSource = summary.ByStage
                .Select(s => new StageRow(
                    CrmPipelineLogic.StageLabel(s.Stage),
                    s.Count,
                    Money(s.KnownValue, null),
                    s.UnknownValueCount,
                    Money(s.WeightedKnownValue, null)))
                .ToList();

            OpportunitiesGrid.ItemsSource = opportunities
                .Select(o => new OpportunityRow(
                    o.Id,
                    o.ClientName,
                    o.Title,
                    CrmPipelineLogic.StageLabel(o.Stage),
                    o.EstimatedValue is { } value
                        ? Money(value, o.Currency)
                        : "غير معروفة",
                    Percent(CrmPipelineLogic.EffectiveProbability(o))
                        + " (" + ProbabilitySourceLabel(
                            CrmPipelineLogic.ProbabilitySourceOf(o)) + ")",
                    CrmPipelineLogic.WeightedValue(o) is { } weighted
                        ? Money(weighted, o.Currency)
                        : "غير معروفة",
                    Date(o.NextFollowUpDate),
                    FollowUpText(o, today),
                    Date(o.ExpectedCloseDate),
                    OrDash(o.OwnerName),
                    OrDash(o.Source)))
                .ToList();

            var opportunityTitles = opportunities
                .GroupBy(o => o.Id, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => g.First().ClientName + " — " + g.First().Title,
                    StringComparer.Ordinal);
            OverdueTasksGrid.ItemsSource = CrmPipelineLogic
                .OverdueFollowUpTasks(followUps, today)
                .Select(f => new OverdueTaskRow(
                    f.Title,
                    opportunityTitles.TryGetValue(
                        f.OpportunityId, out var title)
                        ? title
                        : f.OpportunityId,
                    Date(f.DueDate),
                    f.OverdueDaysOn(today),
                    OrDash(f.OwnerName)))
                .ToList();

            OffersGrid.ItemsSource = offers
                .Select(offer => OfferRowOf(offer, opportunities))
                .ToList();

            ShowClient360(Client360Aggregator.Build(
                client360,
                new Client360Options
                {
                    AsOf = today.ToDateTime(TimeOnly.MinValue)
                }));
        }

        /// <summary>
        /// يجلب ملف عميل حقيقي 360 قراءة فقط عبر
        /// Client360Adapter ويعرضه في قسمه وحده، دون مساس
        /// بأقسام CRM المعروضة ووسمها. السياق قصير العمر من
        /// المصنع: المحوّل يملكه ويغلقه واستعلاماته
        /// AsNoTracking — لا السياق المشترك أبدًا، فلا يموت
        /// تحت صفحة أخرى ولا تُقتل صفحة بإغلاقه، ولا حفظ هنا.
        /// الافتراضي سياق جديد مباشرة حتى لا يطلق فتحُ
        /// الصفحة أي تحويل/كتابة جانبية؛
        /// والمصنع قابل للحقن للاختبار أو قاعدة شركة أخرى.
        /// يرجع false إن لم يوجد العميل (يُفرَّغ قسم الملف حتى
        /// لا يبقى ملف سابق مضللًا) أو إن سبقه تحميل أحدث فلم
        /// تُعرض نتيجته. الإلغاء والأخطاء تمر للمستدعي كما هي.
        /// يُستدعى من خيط الواجهة كسائر طرق العرض في الصفحة.
        /// </summary>
        public async Task<bool> LoadClient360Async(
            int clientId,
            DateOnly? today = null,
            Func<AppDbContext>? contextFactory = null,
            CancellationToken cancellationToken = default)
        {
            if (clientId <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(clientId), clientId,
                    "معرّف العميل يجب أن يكون موجبًا.");
            cancellationToken.ThrowIfCancellationRequested();

            var generation = ++_loadGeneration;
            var profile = await Client360Adapter.BuildAsync(
                contextFactory
                    ?? (Func<AppDbContext>)CreateContext,
                clientId,
                new Client360Options
                {
                    AsOf = (today
                        ?? DateOnly.FromDateTime(DateTime.Today))
                        .ToDateTime(TimeOnly.MinValue)
                },
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (generation != _loadGeneration)
                return false;

            _isClient360DemoData = false;
            if (profile is null)
            {
                LoadedClient360Id = null;
                ClearClient360(
                    "لم يُعثر على عميل بهذا المعرّف في قاعدة "
                    + "البرنامج؛ لم يُعرض ملف بديل.");
                UpdateDemoBanner();
                return false;
            }

            LoadedClient360Id = clientId;
            ShowClient360(profile);
            UpdateDemoBanner();
            return true;
        }

        /// <summary>
        /// شريط الوسم بحسب القسمين معًا: مخفي فقط إن كانا
        /// حقيقيين، ونصه يسمّي التجريبي منهما صراحة حتى لا
        /// يُقرأ ملف عميل حقيقي تجريبيًا ولا العكس.
        /// </summary>
        private void UpdateDemoBanner()
        {
            DemoBanner.Visibility = Visibility.Visible;
            if (DemoBanner.Child is not TextBlock bannerText)
                return;
            bannerText.Text = (_isCrmDemoData, _isClient360DemoData)
                switch
                {
                    (true, true) =>
                        "بيانات تجريبية موسومة — للعرض والمراجعة "
                        + "فقط، ليست بيانات عملاء حقيقية ولا "
                        + "تُحفظ ولا تدخل أي حسابات.",
                    (true, false) =>
                        "أقسام فرص CRM والمتابعات والعروض بيانات "
                        + "تجريبية موسومة للعرض فقط؛ أما ملف "
                        + "العميل 360 أدناه فبيانات حقيقية من "
                        + "قاعدة البرنامج، قراءة فقط.",
                    (false, true) =>
                        "ملف العميل 360 أدناه بيانات تجريبية "
                        + "موسومة للعرض فقط، وليست بيانات عميل "
                        + "حقيقي؛ أقسام CRM المعروضة حقيقية.",
                    _ => _statusText
                };
        }

        /// <summary>تفريغ قسم ملف العميل وحده مع سبب ظاهر.</summary>
        private void ClearClient360(string reason)
        {
            _currentProfile = null;
            AssistantQuestionBox.Text = string.Empty;
            AssistantAnswerText.Text =
                "لم يُسأل المساعد عن هذا العميل بعد.";
            ClientNameText.Text = "لا ملف عميل معروض";
            ClientMetaText.Text = reason;
            ClientAttentionText.Text = "—";
            ClientSectionsText.Text = "—";
            AlertsGrid.ItemsSource = Array.Empty<AlertRow>();
            ContractsGrid.ItemsSource = Array.Empty<ContractRow>();
            BillingPhasesGrid.ItemsSource =
                Array.Empty<BillingPhaseRow>();
            LicensesGrid.ItemsSource = Array.Empty<LicenseRow>();
            ProjectsGrid.ItemsSource = Array.Empty<ProjectRow>();
            BalancesGrid.ItemsSource = Array.Empty<BalanceRow>();
            DuesGrid.ItemsSource = Array.Empty<DueRow>();
            DocumentsGrid.ItemsSource = Array.Empty<DocumentRow>();
            ActivitiesGrid.ItemsSource = Array.Empty<ActivityRow>();
            DataIssuesGrid.ItemsSource = Array.Empty<DataIssueRow>();
        }

        private static OfferRow OfferRowOf(
            CrmOffer offer, IReadOnlyList<CrmOpportunity> opportunities)
        {
            var opportunity = offer.OpportunityId is { } id
                ? opportunities.FirstOrDefault(o => o.Id == id)
                : null;
            var result = CrmOfferConverter.ConvertToContractData(
                offer, opportunity);
            var conversion = result.Draft is null
                ? "لا يُحوَّل: " + string.Join(" ", result.Reasons)
                : result.IsComplete
                    ? "جاهز كبيانات عقد كاملة"
                    : "مسودة عقد تنقصها: "
                        + string.Join("، ", result.MissingFields);
            return new OfferRow(
                OrDash(offer.Number),
                OrDash(offer.ClientName),
                CrmOfferConverter.StatusLabel(offer.Status),
                offer.Lines?.Count ?? 0,
                Date(offer.ValidUntil),
                result.Draft?.TotalAmount is { } total
                    ? Money(total, offer.Currency)
                    : "—",
                conversion);
        }

        private void ShowClient360(Client360Profile profile)
        {
            _currentProfile = profile;
            AssistantAnswerText.Text =
                "لم يُسأل المساعد عن هذا العميل بعد.";
            var client = profile.Client;
            ClientNameText.Text = string.IsNullOrWhiteSpace(client.Name)
                ? "عميل بلا اسم"
                : client.Name;
            ClientMetaText.Text =
                $"الكود: {OrDash(client.Code)} — "
                + $"الهاتف: {OrDash(client.Phone)} — "
                + $"البريد: {OrDash(client.Email)} — "
                + (client.IsActive ? "نشط" : "غير نشط")
                + $" — حتى {Date(profile.AsOfDate)}";
            ClientAttentionText.Text =
                "مستوى الانتباه: " + AttentionLabel(profile.AttentionLevel)
                + $" — تنبيهات: {profile.Alerts.Count}"
                + $" — عيوب بيانات: {profile.DataIssues.Count}";
            ClientSectionsText.Text =
                $"عقود {profile.Contracts.TotalCount} "
                + $"(مراحل فوترة {profile.Contracts.BillingPhaseCount}) — "
                + $"تراخيص {profile.Licenses.TotalCount} "
                + $"(منتهية {profile.Licenses.ExpiredCount}، "
                + $"قاربت الانتهاء {profile.Licenses.ExpiringSoonCount}) — "
                + $"مشروعات {profile.Projects.TotalCount} "
                + $"(متأخرة {profile.Projects.OverdueCount}، "
                + "متوسط إنجاز "
                + (profile.Projects.AverageProgressPercent is { } avg
                    ? Percent(avg)
                    : "غير معروف")
                + $") — مستحقات مفتوحة {profile.Dues.OpenCount} "
                + $"(متأخرة {profile.Dues.OverdueCount}، "
                + $"قريبة {profile.Dues.DueSoonCount}) — "
                + $"مستندات {profile.Documents.TotalCount} — "
                + $"أنشطة {profile.Activities.TotalCount}";

            AlertsGrid.ItemsSource = profile.Alerts
                .Select(a => new AlertRow(
                    SeverityLabel(a.Severity),
                    a.Title,
                    Date(a.Date),
                    DaysDeltaText(a.DaysDelta),
                    a.Amount is { } amount
                        ? Money(amount, a.Currency)
                        : "—"))
                .ToList();
            ContractsGrid.ItemsSource = profile.Contracts.Lines
                .Select(l => new ContractRow(
                    OrDash(l.Contract.Number),
                    OrDash(l.Contract.Title),
                    OrDash(l.Contract.Kind),
                    ContractStatusLabel(l.Contract.Status),
                    Money(l.Contract.TotalAmount, l.Contract.Currency),
                    Money(l.Contract.PaidAmount, l.Contract.Currency),
                    Money(l.OutstandingAmount, l.Contract.Currency),
                    Date(l.Contract.EndDate)))
                .ToList();
            BillingPhasesGrid.ItemsSource = profile.Contracts.Lines
                .SelectMany(l => l.BillingPhases.Select(p =>
                    new BillingPhaseRow(
                        OrDash(l.Contract.Number) + " — "
                            + OrDash(l.Contract.Title),
                        OrDash(p.Phase.Title),
                        OrDash(p.Phase.Source),
                        p.Phase.DueDate.HasValue
                            ? "استحقاق " + Date(p.Phase.DueDate)
                            : p.Phase.BilledDate.HasValue
                                ? "فوترة/استحقاق "
                                    + Date(p.Phase.BilledDate)
                                : "بلا موعد مؤرخ",
                        p.Phase.Amount is { } phaseAmount
                            ? Money(phaseAmount,
                                l.Contract.Currency)
                            : "غير مؤكد",
                        p.Phase.PaidAmount is { } phasePaid
                            ? Money(phasePaid, l.Contract.Currency)
                            : "غير مؤكد",
                        p.RemainingAmount is { } phaseRemaining
                            ? Money(phaseRemaining,
                                l.Contract.Currency)
                            : "غير مؤكد",
                        BillingPhaseStatusLabel(p.Status),
                        OrDash(p.Phase.Details))))
                .ToList();
            LicensesGrid.ItemsSource = profile.Licenses.Lines
                .Select(l => new LicenseRow(
                    OrDash(l.License.Number),
                    OrDash(l.License.Title),
                    LicenseStatusLabel(l.License.Status),
                    Date(l.License.IssueDate),
                    Date(l.License.ExpiryDate),
                    DaysToExpiryText(l.DaysToExpiry, l.IsExpired)))
                .ToList();
            ProjectsGrid.ItemsSource = profile.Projects.Lines
                .Select(l => new ProjectRow(
                    OrDash(l.Project.Name),
                    ProjectStatusLabel(l.Project.Status),
                    l.EffectiveProgressPercent is { } progress
                        ? Percent(progress)
                        : "غير معروفة",
                    Date(l.Project.ExpectedEndDate),
                    l.IsOverdue
                        ? $"متأخر {l.DaysOverdue ?? 0} يوم"
                        : "غير متأخر"))
                .ToList();
            BalancesGrid.ItemsSource = profile.Balances
                .NetPositionByCurrency
                .Select(n => new BalanceRow(
                    CurrencyLabel(n.Currency),
                    Money(n.ContractOutstandingAmount, n.Currency),
                    Money(n.ContractOverpaidAmount, n.Currency),
                    Money(n.IndependentNetAmount, n.Currency),
                    Money(n.NetAmount, n.Currency)))
                .ToList();
            DuesGrid.ItemsSource = profile.Dues.Lines
                .Select(l => new DueRow(
                    OrDash(l.DueItem.Title),
                    Date(l.DueItem.DueDate),
                    Money(l.DueItem.Amount, l.DueItem.Currency),
                    Money(l.DueItem.PaidAmount, l.DueItem.Currency),
                    Money(l.RemainingAmount, l.DueItem.Currency),
                    DueStateText(l)))
                .ToList();
            DocumentsGrid.ItemsSource = profile.Documents.Lines
                .Select(l => new DocumentRow(
                    OrDash(l.Document.Title),
                    OrDash(l.Document.Kind),
                    Date(l.Document.UploadedAt),
                    Date(l.Document.ExpiryDate),
                    DaysToExpiryText(l.DaysToExpiry, l.IsExpired),
                    l.Document.IsArchived ? "نعم" : "لا"))
                .ToList();
            ActivitiesGrid.ItemsSource = profile.Activities.Recent
                .Select(a => new ActivityRow(
                    a.OccurredAt.ToString(
                        "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    OrDash(a.Kind),
                    OrDash(a.Title),
                    OrDash(a.Details)))
                .ToList();
            DataIssuesGrid.ItemsSource = profile.DataIssues
                .Select(i => new DataIssueRow(
                    i.Section, OrDash(i.RelatedId), i.Message))
                .ToList();
        }


        // ---------- الربط الحقيقي: قراءة وحفظ دائم ----------

        /// <summary>
        /// تحميل الفرص والمتابعات والعروض الحقيقية من
        /// AppDbContext (Set&lt;Plan4CrmOpportunityEntity&gt;
        /// مع متابعاتها وعروضها وبنودها) وعرضها بلا وسم
        /// تجريبي. إن ارتبطت فرصة برقم عميل قائم حُمّل ملف
        /// أحدثها 360 حقيقيًا. الفشل (جداول Plan4 غير
        /// مرحّلة بعد مثلًا) حالة فارغة بسبب ظاهر، لا
        /// تجريبي يتخفى حقيقيًا. يرجع false عند الفشل.
        /// </summary>
        public async Task<bool> LoadFromDatabaseAsync(
            CancellationToken cancellationToken = default)
        {
            if (_loadingReal) return false;
            _loadingReal = true;
            try
            {
                var today = DateOnly.FromDateTime(DateTime.Today);
                List<Plan4CrmOpportunityEntity> entities;
                await using (var db = CreateContext())
                {
                    entities = await db
                        .Set<Plan4CrmOpportunityEntity>()
                        .AsNoTracking()
                        .Where(o => o.CompanyId == Plan4CompanyId)
                        .Include(o => o.FollowUps)
                        .Include(o => o.Offers)
                            .ThenInclude(offer => offer.Lines)
                        .OrderByDescending(o => o.UpdatedAtUtc)
                        .ToListAsync(cancellationToken);
                }
                var opportunities = entities.Select(ToDomain)
                    .ToList();
                var followUps = entities
                    .SelectMany(o => o.FollowUps.Select(f =>
                        new CrmFollowUp(
                            f.FollowUpId, o.OpportunityId, f.Title,
                            f.DueDate, f.CompletedDate,
                            f.OwnerName)))
                    .ToList();
                var offers = entities
                    .SelectMany(o => o.Offers.Select(
                        offer => ToDomain(offer, o.OpportunityId)))
                    .ToList();
                _statusText = opportunities.Count == 0
                    ? "لا فرص CRM مسجلة بعد في قاعدة البرنامج — "
                      + "حالة فارغة صادقة. أضف أول فرصة من "
                      + "النموذج أعلاه وستُحفظ دائمًا."
                    : $"بيانات CRM حقيقية من قاعدة البرنامج: "
                      + $"{opportunities.Count} فرصة، "
                      + $"{followUps.Count} متابعة، "
                      + $"{offers.Count} عرض سعر — محفوظة "
                      + "دائمًا في كيانات Plan4.";
                LoadData(opportunities, followUps, offers,
                    EmptyClient360(), today, isDemoData: false);
                ClearClient360(
                    "لم يُختر عميل بعد؛ أدخل رقم عميل قائم أو "
                    + "اربط فرصة برقم عميلها فيظهر ملفه هنا.");
                UpdateDemoBanner();
                int? linkedClientId = entities
                    .Select(o => int.TryParse(o.ClientRef,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var id)
                        && id > 0 ? id : (int?)null)
                    .FirstOrDefault(id => id.HasValue);
                if (linkedClientId is { } clientId)
                {
                    Client360IdBox.Text = clientId.ToString(
                        CultureInfo.InvariantCulture);
                    await LoadClient360Async(clientId, today,
                        cancellationToken: cancellationToken);
                    UpdateDemoBanner();
                }
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                var today = DateOnly.FromDateTime(DateTime.Today);
                _statusText =
                    "تعذر تحميل فرص CRM الحقيقية — حالة فارغة "
                    + "صادقة بلا أي بيانات بديلة. قد تكون "
                    + "جداول Plan4 غير مرحّلة بعد في هذه "
                    + $"القاعدة. السبب: {ex.Message}";
                LoadData(
                    Array.Empty<CrmOpportunity>(),
                    Array.Empty<CrmFollowUp>(),
                    Array.Empty<CrmOffer>(),
                    EmptyClient360(), today, isDemoData: false);
                ClearClient360(
                    "ملف العميل غير معروض لتعذر تحميل CRM؛ "
                    + "يمكن عرضه برقم العميل مباشرة.");
                UpdateDemoBanner();
                return false;
            }
            finally
            {
                _loadingReal = false;
            }
        }

        private static CrmOpportunity ToDomain(
            Plan4CrmOpportunityEntity e) => new(
                e.OpportunityId, e.ClientName, e.Title,
                Enum.IsDefined(typeof(CrmStage), e.Stage)
                    ? (CrmStage)e.Stage : CrmStage.New,
                e.EstimatedValue, e.ProbabilityPercent,
                e.Currency, e.ExpectedCloseDate,
                e.NextFollowUpDate, e.LastActivityDate,
                e.OwnerName, e.Source, e.Notes);

        private static CrmOffer ToDomain(
            Plan4CrmOfferEntity e, string opportunityId) => new(
                e.OfferId, e.Number, e.ClientName,
                Enum.IsDefined(typeof(CrmOfferStatus), e.Status)
                    ? (CrmOfferStatus)e.Status
                    : CrmOfferStatus.Draft,
                e.Lines.OrderBy(l => l.LineNumber)
                    .Select(l => new CrmOfferLine(
                        l.Description, l.Quantity, l.Unit,
                        l.UnitPrice)).ToList(),
                opportunityId, e.Currency, e.IssueDate,
                e.ValidUntil, e.DiscountPercent,
                e.DiscountAmount, e.TaxPercent, e.Terms);

        private string? SelectedOpportunityId() =>
            OpportunitiesGrid.SelectedItem is OpportunityRow row
                && !_isCrmDemoData ? row.Id : null;

        private void SetStatus(string text)
        {
            _statusText = text;
            UpdateDemoBanner();
        }

        private static string? BlankToNull(string? text) =>
            string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private static bool TryOptionalDecimal(
            TextBox box, string label, out decimal? value,
            out string? error)
        {
            value = null; error = null;
            if (string.IsNullOrWhiteSpace(box.Text)) return true;
            if (decimal.TryParse(box.Text.Trim(),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var parsed)
                || decimal.TryParse(box.Text.Trim(),
                    NumberStyles.Number,
                    CultureInfo.GetCultureInfo("ar-EG"),
                    out parsed))
            {
                value = parsed; return true;
            }
            error = $"«{label}» يجب أن يكون رقمًا أو فارغًا.";
            return false;
        }

        private static T SelectedTag<T>(ComboBox combo)
            where T : struct =>
            combo.SelectedItem is ComboBoxItem item
                && item.Tag is T value ? value : default;

        /// <summary>
        /// بوابة مهمة 30: أثناء عرض التجريبي الموسوم لا
        /// حفظ حقيقي من نفس الشاشة حتى لا يختلط قصد
        /// المعاينة بالتسجيل؛ أعد تحميل الحقيقي أولًا.
        /// </summary>
        private bool RequireRealDataMode()
        {
            if (!_isCrmDemoData) return true;
            SetStatus(
                "المعروض الآن بيانات تجريبية موسومة للمعاينة "
                + "فقط؛ لن يُحفظ شيء حقيقي منها. اضغط إعادة "
                + "التحميل لعرض البيانات الحقيقية ثم سجّل.");
            return false;
        }

        private async void ReloadCrm_Click(
            object sender, RoutedEventArgs e) =>
            await LoadFromDatabaseAsync();

        private async void AddOpportunity_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireRealDataMode()) return;
            string clientName = OppClientNameBox.Text.Trim();
            string title = OppTitleBox.Text.Trim();
            if (clientName.Length == 0 || title.Length == 0)
            {
                SetStatus("اسم العميل وعنوان الفرصة مطلوبان "
                    + "لحفظ فرصة حقيقية.");
                return;
            }
            if (!TryOptionalDecimal(OppValueBox,
                    "القيمة التقديرية", out var value,
                    out var error)
                || !TryOptionalDecimal(OppProbabilityBox,
                    "احتمال الإغلاق", out var probability,
                    out error))
            {
                SetStatus(error!); return;
            }
            if (value is < 0 || probability is < 0 or > 100)
            {
                SetStatus("القيمة لا تسلب والاحتمال بين 0 "
                    + "و100؛ لم يُحفظ شيء.");
                return;
            }
            string? clientRef = BlankToNull(OppClientIdBox.Text);
            if (clientRef != null
                && !(int.TryParse(clientRef,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var cid)
                    && cid > 0))
            {
                SetStatus("رقم العميل يجب أن يكون عددًا "
                    + "صحيحًا موجبًا أو فارغًا؛ لم يُحفظ شيء.");
                return;
            }
            var now = DateTime.UtcNow;
            var entity = new Plan4CrmOpportunityEntity
            {
                CompanyId = Plan4CompanyId,
                OpportunityId = "OPP-" + Guid.NewGuid()
                    .ToString("N")[..12],
                ClientName = clientName,
                ClientRef = clientRef,
                Title = title,
                Stage = (int)SelectedTag<CrmStage>(OppStageCombo),
                EstimatedValue = value,
                ProbabilityPercent = probability,
                Currency = BlankToNull(OppCurrencyBox.Text),
                ExpectedCloseDate = OppExpectedClosePicker
                    .SelectedDate is { } close
                    ? DateOnly.FromDateTime(close) : null,
                NextFollowUpDate = OppFollowUpDatePicker
                    .SelectedDate is { } follow
                    ? DateOnly.FromDateTime(follow) : null,
                LastActivityDate = DateOnly.FromDateTime(
                    DateTime.Today),
                OwnerName = BlankToNull(OppOwnerBox.Text),
                Source = BlankToNull(OppSourceBox.Text),
                RowVersion = 1,
                CreatedAtUtc = now, UpdatedAtUtc = now
            };
            try
            {
                await using var db = CreateContext();
                db.Set<Plan4CrmOpportunityEntity>().Add(entity);
                await db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                SetStatus("لم تُحفظ الفرصة: " + ex.Message);
                return;
            }
            OppTitleBox.Clear();
            await LoadFromDatabaseAsync();
            SetStatus($"حُفظت الفرصة «{title}» للعميل "
                + $"«{clientName}» دائمًا في قاعدة البرنامج.");
        }

        private async void AddFollowUp_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireRealDataMode()) return;
            string? opportunityId = SelectedOpportunityId();
            string title = FollowUpTitleBox.Text.Trim();
            if (opportunityId == null)
            {
                SetStatus("حدّد فرصة حقيقية من جدول الفرص "
                    + "أولًا لحفظ متابعتها.");
                return;
            }
            if (title.Length == 0
                || FollowUpDuePicker.SelectedDate is not { } due)
            {
                SetStatus("عنوان المتابعة واستحقاقها مطلوبان.");
                return;
            }
            try
            {
                await using var db = CreateContext();
                var opportunity = await db
                    .Set<Plan4CrmOpportunityEntity>()
                    .FirstOrDefaultAsync(o =>
                        o.CompanyId == Plan4CompanyId
                        && o.OpportunityId == opportunityId);
                if (opportunity == null)
                {
                    SetStatus("الفرصة المحددة غير موجودة في "
                        + "القاعدة؛ أعد التحميل.");
                    return;
                }
                var now = DateTime.UtcNow;
                var dueDate = DateOnly.FromDateTime(due);
                db.Set<Plan4CrmFollowUpEntity>().Add(
                    new Plan4CrmFollowUpEntity
                    {
                        OpportunityId = opportunity.Id,
                        FollowUpId = "FU-" + Guid.NewGuid()
                            .ToString("N")[..12],
                        Title = title,
                        DueDate = dueDate,
                        OwnerName = opportunity.OwnerName,
                        RowVersion = 1,
                        CreatedAtUtc = now, UpdatedAtUtc = now
                    });
                if (opportunity.NextFollowUpDate == null
                    || dueDate < opportunity.NextFollowUpDate)
                    opportunity.NextFollowUpDate = dueDate;
                opportunity.LastActivityDate =
                    DateOnly.FromDateTime(DateTime.Today);
                opportunity.RowVersion++;
                opportunity.UpdatedAtUtc = now;
                await db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                SetStatus("لم تُحفظ المتابعة: " + ex.Message);
                return;
            }
            FollowUpTitleBox.Clear();
            await LoadFromDatabaseAsync();
            SetStatus($"حُفظت المتابعة «{title}» دائمًا.");
        }

        private async void ChangeStage_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireRealDataMode()) return;
            string? opportunityId = SelectedOpportunityId();
            if (opportunityId == null)
            {
                SetStatus("حدّد فرصة حقيقية من جدول الفرص "
                    + "أولًا لتغيير مرحلتها.");
                return;
            }
            var toStage = SelectedTag<CrmStage>(OppNewStageCombo);
            try
            {
                await using var db = CreateContext();
                var opportunity = await db
                    .Set<Plan4CrmOpportunityEntity>()
                    .FirstOrDefaultAsync(o =>
                        o.CompanyId == Plan4CompanyId
                        && o.OpportunityId == opportunityId);
                if (opportunity == null)
                {
                    SetStatus("الفرصة المحددة غير موجودة في "
                        + "القاعدة؛ أعد التحميل.");
                    return;
                }
                var fromStage = Enum.IsDefined(
                        typeof(CrmStage), opportunity.Stage)
                    ? (CrmStage)opportunity.Stage : CrmStage.New;
                if (fromStage == toStage)
                {
                    SetStatus("الفرصة أصلًا في مرحلة «"
                        + CrmPipelineLogic.StageLabel(toStage)
                        + "»؛ لم يتغير شيء.");
                    return;
                }
                // منطق خطة 4 يمنع خروج المغلقة إلا بإعادة فتح
                // صريحة لمرحلة مفتوحة.
                var moved = CrmPipelineLogic.Transition(
                    ToDomain(opportunity), toStage,
                    reopen: fromStage is CrmStage.Won
                        or CrmStage.Lost
                        && toStage is not (CrmStage.Won
                            or CrmStage.Lost),
                    out var moveError);
                if (moved == null)
                {
                    SetStatus(moveError
                        ?? "تغيير المرحلة مرفوض.");
                    return;
                }
                var now = DateTime.UtcNow;
                db.Set<Plan4CrmOpportunityStageChangeEntity>()
                    .Add(new Plan4CrmOpportunityStageChangeEntity
                    {
                        OpportunityId = opportunity.Id,
                        FromStage = (int)fromStage,
                        ToStage = (int)toStage,
                        IsReopen = fromStage is CrmStage.Won
                            or CrmStage.Lost,
                        ChangedAtUtc = now,
                        Reason = "من شاشة CRM"
                    });
                opportunity.Stage = (int)toStage;
                opportunity.LastActivityDate =
                    DateOnly.FromDateTime(DateTime.Today);
                opportunity.RowVersion++;
                opportunity.UpdatedAtUtc = now;
                await db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                SetStatus("لم يُحفظ تغيير المرحلة: "
                    + ex.Message);
                return;
            }
            await LoadFromDatabaseAsync();
            SetStatus("حُفظ تغيير مرحلة الفرصة إلى «"
                + CrmPipelineLogic.StageLabel(toStage)
                + "» مع سجل انتقال دائم.");
        }

        private async void AddOffer_Click(
            object sender, RoutedEventArgs e)
        {
            if (!RequireRealDataMode()) return;
            string? opportunityId = SelectedOpportunityId();
            string line = OfferLineBox.Text.Trim();
            if (opportunityId == null)
            {
                SetStatus("حدّد فرصة حقيقية من جدول الفرص "
                    + "أولًا لحفظ عرضها.");
                return;
            }
            if (line.Length == 0)
            {
                SetStatus("بند العرض مطلوب لحفظ العرض.");
                return;
            }
            if (!TryOptionalDecimal(OfferQuantityBox, "الكمية",
                    out var quantity, out var error)
                || !TryOptionalDecimal(OfferUnitPriceBox,
                    "سعر الوحدة", out var unitPrice, out error)
                || !TryOptionalDecimal(OfferDiscountBox,
                    "الخصم", out var discount, out error)
                || !TryOptionalDecimal(OfferTaxBox, "الضريبة",
                    out var tax, out error))
            {
                SetStatus(error!); return;
            }
            if (quantity is < 0 || unitPrice is < 0
                || discount is < 0 or > 100
                || tax is < 0 or > 100)
            {
                SetStatus("الكمية والسعر لا يسلبان ونسبتا "
                    + "الخصم والضريبة بين 0 و100؛ لم يُحفظ شيء.");
                return;
            }
            try
            {
                await using var db = CreateContext();
                var opportunity = await db
                    .Set<Plan4CrmOpportunityEntity>()
                    .FirstOrDefaultAsync(o =>
                        o.CompanyId == Plan4CompanyId
                        && o.OpportunityId == opportunityId);
                if (opportunity == null)
                {
                    SetStatus("الفرصة المحددة غير موجودة في "
                        + "القاعدة؛ أعد التحميل.");
                    return;
                }
                var now = DateTime.UtcNow;
                var offer = new Plan4CrmOfferEntity
                {
                    CompanyId = Plan4CompanyId,
                    OfferId = "OFF-" + Guid.NewGuid()
                        .ToString("N")[..12],
                    Number = BlankToNull(OfferNumberBox.Text),
                    OpportunityId = opportunity.Id,
                    ClientName = opportunity.ClientName,
                    ClientRef = opportunity.ClientRef,
                    Status = (int)SelectedTag<CrmOfferStatus>(
                        OfferStatusCombo),
                    Currency = opportunity.Currency,
                    IssueDate = DateOnly.FromDateTime(
                        DateTime.Today),
                    ValidUntil = OfferValidUntilPicker
                        .SelectedDate is { } valid
                        ? DateOnly.FromDateTime(valid) : null,
                    DiscountPercent = discount,
                    TaxPercent = tax,
                    RowVersion = 1,
                    CreatedAtUtc = now, UpdatedAtUtc = now,
                    Lines = new List<Plan4CrmOfferLineEntity>
                    {
                        new Plan4CrmOfferLineEntity
                        {
                            LineNumber = 1,
                            Description = line,
                            Quantity = quantity,
                            Unit = BlankToNull(OfferUnitBox.Text),
                            UnitPrice = unitPrice
                        }
                    }
                };
                db.Set<Plan4CrmOfferEntity>().Add(offer);
                await db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                SetStatus("لم يُحفظ العرض: " + ex.Message);
                return;
            }
            OfferLineBox.Clear();
            await LoadFromDatabaseAsync();
            SetStatus("حُفظ عرض السعر وبنده دائمًا في "
                + "قاعدة البرنامج.");
        }

        private async void LoadClient360_Click(
            object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(Client360IdBox.Text.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var clientId)
                || clientId <= 0)
            {
                SetStatus("أدخل رقم عميل صحيحًا موجبًا لعرض "
                    + "ملفه 360 الحقيقي.");
                return;
            }
            try
            {
                bool found = await LoadClient360Async(clientId);
                if (found)
                    SetStatus($"ملف العميل {clientId} الحقيقي "
                        + "معروض أدناه قراءة فقط، وأقسام CRM "
                        + "من كيانات Plan4 المحفوظة.");
                else
                    UpdateDemoBanner();
            }
            catch (Exception ex)
            {
                SetStatus("تعذر تحميل ملف العميل 360: "
                    + ex.Message);
            }
        }

        // ---------- بيانات تجريبية موسومة (عرض فقط) ----------

        /// <summary>فرص تجريبية تغطي المراحل الست وحالات المتابعة.</summary>
        public static IReadOnlyList<CrmOpportunity>
            CreateDemoOpportunities(DateOnly today) => new[]
            {
                new CrmOpportunity(
                    "DEMO-OPP-1", "عميل تجريبي أ",
                    "ترخيص بناء — بيانات تجريبية", CrmStage.Negotiation,
                    EstimatedValue: 180_000m, ProbabilityPercent: 80m,
                    Currency: "EGP",
                    ExpectedCloseDate: today.AddDays(10),
                    NextFollowUpDate: today.AddDays(-3),
                    LastActivityDate: today.AddDays(-5),
                    OwnerName: "مسؤول تجريبي", Source: "مصدر تجريبي"),
                new CrmOpportunity(
                    "DEMO-OPP-2", "عميل تجريبي ب",
                    "إشراف على تنفيذ — بيانات تجريبية", CrmStage.Proposal,
                    EstimatedValue: 250_000m, Currency: "EGP",
                    ExpectedCloseDate: today.AddDays(21),
                    NextFollowUpDate: today,
                    LastActivityDate: today.AddDays(-2),
                    OwnerName: "مسؤول تجريبي", Source: "مصدر تجريبي"),
                new CrmOpportunity(
                    "DEMO-OPP-3", "عميل تجريبي ج",
                    "دراسة جدوى — قيمة غير معروفة — بيانات تجريبية",
                    CrmStage.Qualified, Currency: "EGP",
                    NextFollowUpDate: today.AddDays(4),
                    LastActivityDate: today.AddDays(-1),
                    OwnerName: "مسؤول تجريبي", Source: "مصدر تجريبي"),
                new CrmOpportunity(
                    "DEMO-OPP-4", "عميل تجريبي د",
                    "استشارة أولى — بيانات تجريبية", CrmStage.New,
                    EstimatedValue: 40_000m, Currency: "EGP",
                    LastActivityDate: today,
                    OwnerName: "مسؤول تجريبي", Source: "مصدر تجريبي"),
                new CrmOpportunity(
                    "DEMO-OPP-5", "عميل تجريبي هـ",
                    "عقد منجز — بيانات تجريبية", CrmStage.Won,
                    EstimatedValue: 300_000m, Currency: "EGP",
                    LastActivityDate: today.AddDays(-15),
                    OwnerName: "مسؤول تجريبي", Source: "مصدر تجريبي"),
                new CrmOpportunity(
                    "DEMO-OPP-6", "عميل تجريبي و",
                    "فرصة مفقودة — بيانات تجريبية", CrmStage.Lost,
                    EstimatedValue: 90_000m, Currency: "EGP",
                    LastActivityDate: today.AddDays(-20),
                    OwnerName: "مسؤول تجريبي", Source: "مصدر تجريبي")
            };

        /// <summary>مهام متابعة تجريبية: متأخرة وقادمة ومنجزة.</summary>
        public static IReadOnlyList<CrmFollowUp>
            CreateDemoFollowUps(DateOnly today) => new[]
            {
                new CrmFollowUp(
                    "DEMO-FU-1", "DEMO-OPP-1",
                    "اتصال تجريبي لحسم التفاوض", today.AddDays(-3),
                    OwnerName: "مسؤول تجريبي"),
                new CrmFollowUp(
                    "DEMO-FU-2", "DEMO-OPP-2",
                    "إرسال عرض سعر تجريبي", today,
                    OwnerName: "مسؤول تجريبي"),
                new CrmFollowUp(
                    "DEMO-FU-3", "DEMO-OPP-3",
                    "زيارة موقع تجريبية منجزة", today.AddDays(-6),
                    CompletedDate: today.AddDays(-6),
                    OwnerName: "مسؤول تجريبي")
            };

        /// <summary>
        /// عروض تجريبية: مقبول بمسودة عقد تنقصها بيانات لا
        /// تُخترع (رقم العقد وتاريخ البدء)، ومُرسل، ومسودة ناقصة.
        /// </summary>
        public static IReadOnlyList<CrmOffer>
            CreateDemoOffers(DateOnly today) => new[]
            {
                new CrmOffer(
                    "DEMO-OFFER-1", "عرض تجريبي 1", "عميل تجريبي أ",
                    CrmOfferStatus.Accepted,
                    new[]
                    {
                        new CrmOfferLine(
                            "أتعاب ترخيص — بند تجريبي",
                            Quantity: 1m, Unit: "مقطوعية",
                            UnitPrice: 180_000m)
                    },
                    OpportunityId: "DEMO-OPP-1", Currency: "EGP",
                    IssueDate: today.AddDays(-7),
                    ValidUntil: today.AddDays(23),
                    DiscountPercent: 0m, TaxPercent: 0m,
                    Terms: "شروط تجريبية للعرض فقط"),
                new CrmOffer(
                    "DEMO-OFFER-2", "عرض تجريبي 2", "عميل تجريبي ب",
                    CrmOfferStatus.Sent,
                    new[]
                    {
                        new CrmOfferLine(
                            "أتعاب إشراف — بند تجريبي",
                            Quantity: 10m, Unit: "شهر",
                            UnitPrice: 25_000m)
                    },
                    OpportunityId: "DEMO-OPP-2", Currency: "EGP",
                    IssueDate: today.AddDays(-2),
                    ValidUntil: today.AddDays(28)),
                new CrmOffer(
                    "DEMO-OFFER-3", null, "عميل تجريبي ج",
                    CrmOfferStatus.Draft,
                    new[]
                    {
                        new CrmOfferLine("دراسة جدوى — بند تجريبي ناقص")
                    },
                    OpportunityId: "DEMO-OPP-3")
            };

        /// <summary>ملف عميل 360 تجريبي بتنبيهات مقصودة للعرض.</summary>
        public static Client360Input CreateDemoClient360(DateOnly today)
        {
            var asOf = today.ToDateTime(TimeOnly.MinValue);
            return new Client360Input
            {
                Client = new Client360ClientDto
                {
                    Id = "DEMO-CLIENT-360",
                    Code = "DEMO-360",
                    Name = "عميل تجريبي — ملف 360",
                    Phone = "رقم تجريبي غير حقيقي",
                    Email = "demo@example.invalid",
                    IsActive = true
                },
                Contracts = new[]
                {
                    new Client360ContractDto
                    {
                        Id = "DEMO-CON-1", Number = "عقد تجريبي 1",
                        Title = "ترخيص وإشراف — تجريبي",
                        Kind = "ترخيص",
                        Status = Client360ContractStatus.Active,
                        StartDate = asOf.AddDays(-60),
                        EndDate = asOf.AddDays(90),
                        TotalAmount = 300_000m, PaidAmount = 180_000m,
                        Currency = "EGP",
                        BillingPhases = new[]
                        {
                            new Client360BillingPhaseDto
                            {
                                Id = "DEMO-PHASE-1",
                                Title = "دفعة أولى — تجريبية",
                                Source = "عقد تجريبي",
                                Sequence = 1,
                                DueDate = asOf.AddDays(-60),
                                Amount = 100_000m,
                                PaidAmount = 100_000m
                            },
                            new Client360BillingPhaseDto
                            {
                                Id = "DEMO-PHASE-2",
                                Title = "مرحلة رسومات — تجريبية",
                                Source = "عقد تجريبي",
                                Sequence = 2,
                                DueDate = asOf.AddDays(5),
                                Amount = 120_000m,
                                PaidAmount = 80_000m
                            },
                            new Client360BillingPhaseDto
                            {
                                Id = "DEMO-PHASE-3",
                                Title = "مرحلة إشراف — تجريبية",
                                Source = "عقد تجريبي",
                                Sequence = 3,
                                DueDate = asOf.AddDays(60),
                                Amount = 80_000m,
                                PaidAmount = 0m
                            }
                        }
                    },
                    new Client360ContractDto
                    {
                        Id = "DEMO-CON-2", Number = "عقد تجريبي 2",
                        Title = "دراسة منتهية — تجريبي",
                        Kind = "دراسة",
                        Status = Client360ContractStatus.Completed,
                        StartDate = asOf.AddDays(-180),
                        EndDate = asOf.AddDays(-30),
                        TotalAmount = 50_000m, PaidAmount = 50_000m,
                        Currency = "EGP",
                        BillingPhases = new[]
                        {
                            new Client360BillingPhaseDto
                            {
                                Id = "DEMO-PHASE-4",
                                Title = "إجمالي الدراسة — تجريبي",
                                Source = "عقد تجريبي",
                                Sequence = 1,
                                DueDate = asOf.AddDays(-30),
                                Amount = 50_000m,
                                PaidAmount = 50_000m
                            }
                        }
                    }
                },
                Licenses = new[]
                {
                    new Client360LicenseDto
                    {
                        Id = "DEMO-LIC-1", Number = "رخصة تجريبية 1",
                        Title = "رخصة بناء — تجريبية", Kind = "بناء",
                        Status = Client360LicenseStatus.Issued,
                        IssueDate = asOf.AddDays(-300),
                        ExpiryDate = asOf.AddDays(20),
                        ContractId = "DEMO-CON-1"
                    }
                },
                Projects = new[]
                {
                    new Client360ProjectDto
                    {
                        Id = "DEMO-PRJ-1",
                        Name = "مشروع تجريبي قيد التنفيذ",
                        Status = Client360ProjectStatus.InProgress,
                        ProgressPercent = 55m,
                        StartDate = asOf.AddDays(-90),
                        ExpectedEndDate = asOf.AddDays(-5),
                        ContractId = "DEMO-CON-1"
                    },
                    new Client360ProjectDto
                    {
                        Id = "DEMO-PRJ-2",
                        Name = "مشروع تجريبي مكتمل",
                        Status = Client360ProjectStatus.Completed,
                        StartDate = asOf.AddDays(-200),
                        ExpectedEndDate = asOf.AddDays(-40),
                        ActualEndDate = asOf.AddDays(-35),
                        ContractId = "DEMO-CON-2"
                    }
                },
                Balances = new[]
                {
                    new Client360BalanceDto
                    {
                        Id = "DEMO-BAL-1",
                        Label = "مبالغ مارّة — تجريبية",
                        SignedAmount = 5_000m, Currency = "EGP",
                        AsOfDate = asOf
                    }
                },
                Activities = new[]
                {
                    new Client360ActivityDto
                    {
                        Id = "DEMO-ACT-1",
                        OccurredAt = asOf.AddDays(-1),
                        Kind = "اتصال",
                        Title = "اتصال تجريبي بالعميل",
                        Details = "تفاصيل تجريبية للعرض فقط"
                    },
                    new Client360ActivityDto
                    {
                        Id = "DEMO-ACT-2",
                        OccurredAt = asOf.AddDays(-8),
                        Kind = "اجتماع",
                        Title = "اجتماع تجريبي",
                        Details = "تفاصيل تجريبية للعرض فقط"
                    }
                },
                Documents = new[]
                {
                    new Client360DocumentDto
                    {
                        Id = "DEMO-DOC-1",
                        Title = "مستند تجريبي قارب الانتهاء",
                        Kind = "تفويض",
                        UploadedAt = asOf.AddDays(-100),
                        ExpiryDate = asOf.AddDays(10)
                    },
                    new Client360DocumentDto
                    {
                        Id = "DEMO-DOC-2",
                        Title = "مستند تجريبي بلا انتهاء",
                        Kind = "عقد موقع",
                        UploadedAt = asOf.AddDays(-60)
                    }
                },
                DueItems = new[]
                {
                    new Client360DueItemDto
                    {
                        Id = "DEMO-DUE-1",
                        Title = "قسط تجريبي متأخر",
                        DueDate = asOf.AddDays(-12),
                        Amount = 60_000m, PaidAmount = 20_000m,
                        Currency = "EGP",
                        RelatedKind = "Contract",
                        RelatedId = "DEMO-CON-1"
                    },
                    new Client360DueItemDto
                    {
                        Id = "DEMO-DUE-2",
                        Title = "قسط تجريبي قريب",
                        DueDate = asOf.AddDays(5),
                        Amount = 60_000m, PaidAmount = 0m,
                        Currency = "EGP",
                        RelatedKind = "Contract",
                        RelatedId = "DEMO-CON-1"
                    }
                }
            };
        }

        // ---------- تنسيق وتسميات عربية ----------

        private static string Money(decimal value, string? currency) =>
            value.ToString("N2", CultureInfo.InvariantCulture)
            + (string.IsNullOrWhiteSpace(currency)
                ? string.Empty
                : " " + currency.Trim());

        private static string Percent(decimal value) =>
            value.ToString("N2", CultureInfo.InvariantCulture) + "%";

        private static string Date(DateOnly? date) =>
            date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ?? "—";

        private static string Date(DateTime? date) =>
            date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ?? "—";

        private static string OrDash(string? text) =>
            string.IsNullOrWhiteSpace(text) ? "—" : text.Trim();

        private static string CurrencyLabel(string? currency) =>
            string.IsNullOrWhiteSpace(currency)
                ? "عملة غير محددة"
                : currency.Trim();

        private static string ProbabilitySourceLabel(
            CrmProbabilitySource source) => source switch
            {
                CrmProbabilitySource.Manual => "يدوي",
                CrmProbabilitySource.StageDefault => "افتراضي المرحلة",
                CrmProbabilitySource.ClosedStage => "مرحلة مغلقة",
                _ => "غير معروف"
            };

        private static string FollowUpText(
            CrmOpportunity opportunity, DateOnly today)
        {
            var label = CrmPipelineLogic.FollowUpLabel(
                CrmPipelineLogic.FollowUpStateOn(opportunity, today));
            var overdueDays =
                CrmPipelineLogic.FollowUpOverdueDays(opportunity, today);
            return overdueDays > 0
                ? $"{label} منذ {overdueDays} يوم"
                : label;
        }

        private static string AttentionLabel(
            Client360AttentionLevel level) => level switch
            {
                Client360AttentionLevel.None => "لا انتباه خاص",
                Client360AttentionLevel.Info => "معلومة",
                Client360AttentionLevel.Warning => "تحذير",
                Client360AttentionLevel.Critical => "حرج",
                _ => "غير معروف"
            };

        private static string SeverityLabel(
            Client360AlertSeverity severity) => severity switch
            {
                Client360AlertSeverity.Info => "معلومة",
                Client360AlertSeverity.Warning => "تحذير",
                Client360AlertSeverity.Critical => "حرج",
                _ => "غير معروف"
            };

        private static string ContractStatusLabel(
            Client360ContractStatus status) => status switch
            {
                Client360ContractStatus.Draft => "مسودة",
                Client360ContractStatus.Active => "نشط",
                Client360ContractStatus.Suspended => "موقوف",
                Client360ContractStatus.Completed => "مكتمل",
                Client360ContractStatus.Cancelled => "ملغي",
                _ => "غير معروف"
            };

        private static string BillingPhaseStatusLabel(
            Client360BillingPhaseStatus status) => status switch
            {
                Client360BillingPhaseStatus.UnknownAmount =>
                    "مبلغ غير مؤكد",
                Client360BillingPhaseStatus.Unscheduled =>
                    "غير مجدولة بموعد",
                Client360BillingPhaseStatus.Accrued =>
                    "مستحقة محاسبيًا",
                Client360BillingPhaseStatus.Scheduled => "مجدولة",
                Client360BillingPhaseStatus.DueSoon =>
                    "قريبة الاستحقاق",
                Client360BillingPhaseStatus.Overdue => "متأخرة",
                Client360BillingPhaseStatus.PartiallyPaid =>
                    "مسددة جزئيًا",
                Client360BillingPhaseStatus.Paid => "مسددة",
                _ => "غير معروف"
            };

        private static string LicenseStatusLabel(
            Client360LicenseStatus status) => status switch
            {
                Client360LicenseStatus.Draft => "مسودة",
                Client360LicenseStatus.InProgress => "قيد الإصدار",
                Client360LicenseStatus.Issued => "صادر",
                Client360LicenseStatus.Expired => "منتهي",
                Client360LicenseStatus.Cancelled => "ملغي",
                _ => "غير معروف"
            };

        private static string ProjectStatusLabel(
            Client360ProjectStatus status) => status switch
            {
                Client360ProjectStatus.Planned => "مخطط",
                Client360ProjectStatus.InProgress => "قيد التنفيذ",
                Client360ProjectStatus.OnHold => "موقوف مؤقتًا",
                Client360ProjectStatus.Completed => "مكتمل",
                Client360ProjectStatus.Cancelled => "ملغي",
                _ => "غير معروف"
            };

        private static string DaysDeltaText(int? days) => days switch
        {
            null => "—",
            < 0 => $"فات منذ {-days.Value} يوم",
            0 => "اليوم",
            _ => $"بعد {days.Value} يوم"
        };

        private static string DaysToExpiryText(int? days, bool isExpired) =>
            days is null
                ? "بلا تاريخ انتهاء"
                : isExpired || days.Value < 0
                    ? $"منتهي منذ {-days.Value} يوم"
                    : days.Value.ToString(CultureInfo.InvariantCulture);

        private static string DueStateText(Client360DueLine line) =>
            !line.IsOpen
                ? "مغلق"
                : line.IsOverdue
                    ? $"متأخر منذ {-line.DaysToDue} يوم"
                    : line.IsDueSoon
                        ? $"قريب — بعد {line.DaysToDue} يوم"
                        : $"قادم — بعد {line.DaysToDue} يوم";

        // ---------- صفوف العرض (نصوص جاهزة للربط) ----------

        public sealed record StageRow(
            string StageLabel, int Count, string KnownValue,
            int UnknownValueCount, string WeightedKnownValue);

        public sealed record OpportunityRow(
            string Id,
            string ClientName, string Title, string StageLabel,
            string EstimatedValue, string Probability,
            string WeightedValue, string NextFollowUp,
            string FollowUpState, string ExpectedClose,
            string OwnerName, string Source);

        public sealed record OverdueTaskRow(
            string Title, string OpportunityTitle, string DueDate,
            int OverdueDays, string OwnerName);

        public sealed record OfferRow(
            string Number, string ClientName, string StatusLabel,
            int LineCount, string ValidUntil, string ContractTotal,
            string Conversion);

        public sealed record AlertRow(
            string SeverityLabel, string Title, string Date,
            string DaysDelta, string Amount);

        public sealed record ContractRow(
            string Number, string Title, string Kind,
            string StatusLabel, string TotalAmount, string PaidAmount,
            string OutstandingAmount, string EndDate);

        public sealed record BillingPhaseRow(
            string ContractLabel, string PhaseTitle, string Source,
            string PhaseDate, string PhaseAmount, string PhasePaid,
            string PhaseRemaining, string PhaseStatus,
            string Details);

        public sealed record LicenseRow(
            string Number, string Title, string StatusLabel,
            string IssueDate, string ExpiryDate, string DaysToExpiry);

        public sealed record ProjectRow(
            string Name, string StatusLabel, string Progress,
            string ExpectedEnd, string Overdue);

        public sealed record BalanceRow(
            string Currency, string ContractOutstanding,
            string ContractOverpaid, string IndependentNet,
            string NetAmount);

        public sealed record DueRow(
            string Title, string DueDate, string Amount,
            string PaidAmount, string RemainingAmount,
            string StateLabel);

        public sealed record DocumentRow(
            string Title, string Kind, string UploadedAt,
            string ExpiryDate, string DaysToExpiry, string Archived);

        public sealed record ActivityRow(
            string OccurredAt, string Kind, string Title,
            string Details);

        public sealed record DataIssueRow(
            string Section, string RelatedId, string Message);
    }
}
