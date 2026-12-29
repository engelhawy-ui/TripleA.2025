using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.OwnersGovernance;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;

namespace SimpleAccountingAppNew.Views.Plan4
{
    /// <summary>
    /// خطة 4 — قسم اتحاد الملاك داخل الـShell بتبويبات: صناديق،
    /// خطط صيانة وقائية، إيصالات، أعمار متأخرات، اجتماعات،
    /// صيانة (أوامر شغل). كل رقم وحالة هنا مشتق من منطق Plan4
    /// النقي نفسه: دفتر الصناديق OwnersUnionFundLedger
    /// (مطالبات وإيصالات مرقّمة وتوزيع أقدم مطالبة ودفع مقدم
    /// وعكس ومصروفات وتحويلات وأعمار) ومنطق الحوكمة
    /// OwnersGovernance (نصاب وقرارات وخطط وقائية وأوامر شغل
    /// ولوحة ملخص) — لا حساب موازٍ في الشاشة.
    ///
    /// خطة 4 — 30/100: الافتراضي بيانات الاتحاد الفعلية
    /// من جداول الاتحاد القائمة عبر OwnersOperationalAdapter
    /// وحدود تحويله ظاهرة، وفوقها طبقة Plan4 محفوظة دائمًا:
    /// صناديق تصنيف (تشغيل/احتياطي/وديعة) فوق رصيد الاتحاد
    /// القائم بلا ازدواج، وحوكمة محفوظة (اجتماعات/قرارات/
    /// خطط صيانة/أوامر شغل). مهمة 57: إيصال مرقم محفوظ
    /// في Plan4 موزع أقدم مطالبة أولًا على مرآة مطالبات
    /// القائم، وباقيه دفع مقدم، وعكسه برقم عكس مستقل،
    /// وأعمار ونسبة تحصيل وسياسة إنذار وتصعيد وتقسيط.
    /// مهمة 58: ميزانية وفعلي/موازنة وموردون وعقود
    /// وفواتير واعتمادات ومطابقة بنكية وإقفال شهري وحزمة
    /// مجلس — كلها محفوظة في كيانات Plan4. مهام 54/55/56:
    /// أشخاص وملكية مؤرخة بسند ونقل موثق، وصناديق بحسابات
    /// وافتتاحي بمحضر (يمنع الضبط الصامت لافتتاحي التشغيل)
    /// وتحويل داخلي لا إيراد في ملخص الدخل، وخطط رسوم
    /// بمكونات وإصدارات بسند قرار وتصحيح بإشعار مرقّم.
    /// يبقى وضع
    /// تجريبي موسوم للمعاينة في
    /// الذاكرة لا يُفعَّل افتراضيًا، وحالة فارغة صادقة عند
    /// غياب اتحاد أو تعذر التحميل — بلا رقم مخترع.
    /// </summary>
    public partial class OwnersUnionSectionContent
    {
        private const int DemoAssociationId = 1;
        private const string DemoAssociationName =
            "اتحاد تجريبي (بيانات تجريبية موسومة)";

        private bool _demo;
        private OwnersOperationalSectionSnapshot? _snapshot;
        private string? _operationalNote;
        private bool _loadingOperational;
        private OwnersUnionFundLedger _ledger = null!;
        private IReadOnlyDictionary<string, string> _unitLabels =
            new Dictionary<string, string>();
        private IReadOnlyList<GovernanceMember> _members =
            Array.Empty<GovernanceMember>();
        private IReadOnlyList<OwnersMeeting> _meetings =
            Array.Empty<OwnersMeeting>();
        private IReadOnlyList<OwnersProxyGrant> _proxies =
            Array.Empty<OwnersProxyGrant>();
        private IReadOnlyList<AttendanceEntry> _heldAttendance =
            Array.Empty<AttendanceEntry>();
        private IReadOnlyList<OwnersResolution> _resolutions =
            Array.Empty<OwnersResolution>();
        private IReadOnlyDictionary<int, IReadOnlyList<OwnersBallot>>
            _ballots = new Dictionary<int, IReadOnlyList<OwnersBallot>>();
        private QuorumRule _quorumRule =
            QuorumRule.MajorityThenQuarter();
        private IReadOnlyList<PreventiveMaintenancePlan> _plans =
            Array.Empty<PreventiveMaintenancePlan>();
        private List<OwnersWorkOrder> _workOrders = new();

        // طبقة Plan4 المحفوظة فوق الاتحاد القائم.
        // CompanyId=1: ملف القاعدة الواحد شركة واحدة.
        private const long Plan4CompanyId = 1;
        private int? _existingAssociationId;
        private long? _plan4AssociationId;
        private IReadOnlyList<Plan4OwnersProxyGrant>
            _plan4Proxies = Array.Empty<Plan4OwnersProxyGrant>();
        private IReadOnlyDictionary<int, int>
            _resolutionNumberById =
                new Dictionary<int, int>();
        private IReadOnlyList<OwnersFundBalance>? _plan4FundBalances;
        private List<MovementRow> _plan4Movements = new();
        private string? _plan4Note;
        private bool _quorumFromSaved;
        private readonly Dictionary<long, int>
            _existingUnitIdByPlan4UnitId = new();

        // مهمتا 57/58: حالة محفوظة محملة من كيانات Plan4.
        private IReadOnlyList<OwnersReceiptSnapshot>
            _plan4Receipts = Array.Empty<OwnersReceiptSnapshot>();
        private IReadOnlyDictionary<string, long>
            _receiptIdByNumber = new Dictionary<string, long>();
        private IReadOnlyList<OwnersClaimSnapshot> _mirrorClaims =
            Array.Empty<OwnersClaimSnapshot>();
        private IReadOnlyList<string> _mirrorWarnings =
            Array.Empty<string>();
        private Plan4OwnersCollectionPolicy? _collectionPolicy;
        private IReadOnlyList<Plan4OwnersInstallmentPlan>
            _installmentPlans =
                Array.Empty<Plan4OwnersInstallmentPlan>();
        private IReadOnlyDictionary<long, decimal>
            _installmentPaidByPlanId = new Dictionary<long, decimal>();
        private Plan4OwnersBudget? _budget;
        private OwnersBudgetVariance? _budgetVariance;
        private IReadOnlyList<Plan4OwnersVendor> _vendors =
            Array.Empty<Plan4OwnersVendor>();
        private IReadOnlyList<Plan4OwnersVendorContract>
            _vendorContracts =
                Array.Empty<Plan4OwnersVendorContract>();
        private IReadOnlyList<Plan4OwnersVendorInvoice>
            _vendorInvoices =
                Array.Empty<Plan4OwnersVendorInvoice>();
        private IReadOnlyList<Plan4OwnersBankAccount> _bankAccounts =
            Array.Empty<Plan4OwnersBankAccount>();
        private IReadOnlyList<Plan4OwnersBankStatementLine>
            _bankLines = Array.Empty<Plan4OwnersBankStatementLine>();
        private OwnersBankReconciliation? _bankReconciliation;
        private IReadOnlyList<Plan4OwnersPeriodClose>
            _periodCloses = Array.Empty<Plan4OwnersPeriodClose>();
        private decimal _advanceHeld;
        private decimal _netReceiptCash;

        // مهام 54/55/56: أشخاص وملكية وصناديق وخطط رسوم محفوظة.
        private IReadOnlyList<Plan4OwnersPerson> _people =
            Array.Empty<Plan4OwnersPerson>();
        private IReadOnlyList<Plan4OwnersUnitOwnership>
            _ownerships =
                Array.Empty<Plan4OwnersUnitOwnership>();
        private IReadOnlyList<Plan4OwnersFundOpeningRecord>
            _openingRecords =
                Array.Empty<Plan4OwnersFundOpeningRecord>();
        private IReadOnlyList<Plan4OwnersFundAccountLink>
            _fundAccountLinks =
                Array.Empty<Plan4OwnersFundAccountLink>();
        private IReadOnlyList<OwnersFeePlanSnapshot>
            _feePlanSnapshots =
                Array.Empty<OwnersFeePlanSnapshot>();
        private IReadOnlyList<Plan4OwnersFeeCorrectionNotice>
            _correctionNotices =
                Array.Empty<Plan4OwnersFeeCorrectionNotice>();
        private IReadOnlyList<Plan4OwnersUnit> _plan4Units =
            Array.Empty<Plan4OwnersUnit>();
        private OwnersFundIncomeSummary? _fundIncomeSummary;

        // مهمتا 59/60: أصول مشتركة وجسور أتعاب إدارة محفوظة.
        private IReadOnlyList<Plan4OwnersAsset> _assets =
            Array.Empty<Plan4OwnersAsset>();
        private IReadOnlyList<Plan4OwnersManagementFeeBridge>
            _bridges =
                Array.Empty<Plan4OwnersManagementFeeBridge>();
        private IReadOnlyDictionary<long, int>
            _linkedPlanCountByAssetId =
                new Dictionary<long, int>();

        public OwnersUnionSectionContent()
        {
            InitializeComponent();
            // طباعة/تصدير الإيصال المفرد: معطلة من أول عرض
            // لمن لا يملك صلاحيتها، لا زر يظهر ثم يُرفض.
            PrintReceiptButton.IsEnabled =
                PermissionService.CanCurrentUser(AppPermission.Print);
            ExportReceiptButton.IsEnabled =
                PermissionService.CanCurrentUser(AppPermission.Export);
            var funds = new[]
            {
                OwnersFundKind.Operating,
                OwnersFundKind.Reserve,
                OwnersFundKind.Deposit
            }.Select(kind => new FundChoice(kind, kind.ArabicName()))
             .ToList();
            ExpenseFundCombo.ItemsSource = funds;
            TransferFromCombo.ItemsSource = funds;
            TransferToCombo.ItemsSource = funds;
            ReceiptAdvanceFundCombo.ItemsSource = funds;
            ExpenseFundCombo.SelectedIndex = 0;
            TransferFromCombo.SelectedIndex = 0;
            TransferToCombo.SelectedIndex = 1;
            ReceiptAdvanceFundCombo.SelectedIndex = 0;
            BudgetFundCombo.ItemsSource = funds;
            ContractFundCombo.ItemsSource = funds;
            InvoiceFundCombo.ItemsSource = funds;
            BankFundCombo.ItemsSource = funds;
            BudgetFundCombo.SelectedIndex = 0;
            ContractFundCombo.SelectedIndex = 0;
            InvoiceFundCombo.SelectedIndex = 0;
            BankFundCombo.SelectedIndex = 0;
            OpeningFundCombo.ItemsSource = funds;
            LinkFundCombo.ItemsSource = funds;
            FeePlanFundCombo.ItemsSource = funds;
            BridgeFundCombo.ItemsSource = funds;
            BridgeFundCombo.SelectedIndex = 0;
            BridgePeriodBox.Text = DateTime.Today.ToString(
                "yyyy-MM", CultureInfo.InvariantCulture);
            OpeningFundCombo.SelectedIndex = 0;
            LinkFundCombo.SelectedIndex = 0;
            FeePlanFundCombo.SelectedIndex = 0;
            CloseYearBox.Text = DateTime.Today.Year.ToString(
                CultureInfo.InvariantCulture);
            CloseMonthBox.Text = DateTime.Today.Month.ToString(
                CultureInfo.InvariantCulture);
            // زر «الحالة الفارغة» في XAML صار زر إعادة تحميل
            // البيانات الفعلية (التعديل في هذا الملف فقط)؛
            // الحالة الفارغة تظهر تلقائيًا عند غياب اتحاد أو
            // تعذر التحميل، وزر التجريبي يبقى موسومًا للمعاينة.
            EmptyButton.Content = "البيانات الفعلية المحفوظة";
            LoadEmpty();
            Loaded += async (_, _) =>
                await LoadOperationalAsync();
        }

        /// <summary>
        /// الاتحاد القائم المطلوب عرضه من منتقي الشاشة
        /// الموحدة المشترك (نقطة 11)؛ null = الأول نشطًا
        /// بترتيب الخدمة كما كان قبل التوحيد.
        /// </summary>
        public int? RequestedAssociationId { get; set; }

        /// <summary>الاتحاد القائم المعروض حاليًا إن وُجد.</summary>
        public int? CurrentExistingAssociationId =>
            _existingAssociationId;

        /// <summary>اسم الاتحاد المعروض (لتقارير القسم).</summary>
        public string? CurrentAssociationName =>
            _snapshot?.AssociationName;

        /// <summary>
        /// إعادة تحميل طبقة الحوكمة لاتحاد بعينه بطلب منتقي
        /// الشاشة الموحدة؛ المال يبقى قراءة فقط من جداول
        /// الاتحاد القائمة عبر المحوّل كما هو.
        /// </summary>
        public async Task RefreshForAssociationAsync(
            int? existingAssociationId)
        {
            RequestedAssociationId = existingAssociationId;
            await LoadOperationalAsync();
        }

        // ---------- الوضع الفعلي: قراءة فقط عبر المحوّل ----------
        private async Task LoadOperationalAsync()
        {
            if (_loadingOperational) return;
            _loadingOperational = true;
            try
            {
                using var context =
                    AppDbContextFactory.Default.CreateDbContext();
                var service = new OwnersUnionService(context);
                var associations =
                    await service.ListAssociationsAsync();
                if (associations.Count == 0)
                {
                    LoadEmpty();
                    _existingAssociationId = null;
                    _operationalNote =
                        "لا اتحاد ملاك مسجل بعد في البيانات " +
                        "الفعلية — أنشئه من تبويب «التشغيل " +
                        "والمال»، ويظهر هنا بصناديقه وحوكمته " +
                        "المحفوظة فورًا.";
                    Refresh();
                    return;
                }
                // منتقي الشاشة الموحدة المشترك يطلب اتحادًا
                // بعينه (نقطة 11)؛ بلا طلب أو بطلب خارج
                // القائمة المسموحة يقع للأول بترتيب الخدمة
                // (النشط أولًا) كما كان.
                var association = associations.FirstOrDefault(
                        a => a.Id == RequestedAssociationId)
                    ?? associations[0];
                var units = await service.ListUnitsAsync(
                    association.Id);
                var charges = await service.ListChargesAsync(
                    association.Id);
                var feePlans = await service.ListFeePlansAsync(
                    association.Id);
                var expenses = await service.ListExpensesAsync(
                    association.Id);
                _snapshot = OwnersOperationalAdapter
                    .ToSectionSnapshot(association, units, charges,
                        feePlans, expenses, DateTime.Today);
                _demo = false;
                _existingAssociationId = association.Id;
                _operationalNote = associations.Count > 1
                    ? $"يوجد {associations.Count} اتحاد مسجل؛ " +
                      "المعروض «{association.Name}» من منتقي " +
                      "الاتحاد المشترك أعلى الشاشة الموحدة، " +
                      "وتبديله يبدّل التشغيل والحوكمة معًا."
                    : null;
                _ledger = new OwnersUnionFundLedger("operational");
                _unitLabels = _snapshot.UnitLabels;
                _members = _snapshot.Members;
                await LoadPlan4LayerAsync(association.Id,
                    association.Name, units, charges,
                    _snapshot.Summary.FundBalance);
                ReceiptUnitCombo.ItemsSource = _snapshot.Units
                    .Select(u => new UnitChoice(u.UnitKey, u.Label))
                    .ToList();
                ReceiptUnitCombo.SelectedIndex =
                    _snapshot.Units.Count > 0 ? 0 : -1;
                ActionStatusText.Text = "";
                Refresh();
            }
            catch (Exception ex)
            {
                // فشل التحميل/التحويل يظهر بصوت عالٍ في حالة
                // فارغة صادقة، لا بيانات تجريبية تتخفى فعلية.
                LoadEmpty();
                _operationalNote =
                    "تعذر تحميل بيانات الاتحاد الفعلية: " +
                    ex.Message;
                Refresh();
            }
            finally
            {
                _loadingOperational = false;
            }
        }


        // ---------- طبقة Plan4: صناديق تصنيف وحوكمة محفوظة ----------

        /// <summary>
        /// تحميل طبقة Plan4 فوق الاتحاد القائم: مرآة اتحاد
        /// ووحدات وصناديق ثلاثة في كيانات Plan4، وحوكمة
        /// محفوظة (قاعدة نصاب/اجتماعات/توكيلات/حضور/
        /// قرارات/أصوات/خطط صيانة/أوامر شغل). المال الحقيقي
        /// يبقى في جداول الاتحاد القائمة؛ صناديق Plan4 طبقة
        /// تصنيف فوق رصيده الكلي: الاحتياطي والوديعة من
        /// تحويلات/مصروفات Plan4 المحفوظة، والتشغيل هو
        /// الباقي من الرصيد القائم، فيُضبط افتتاحيه عند كل
        /// تحميل ليطابق ذلك تمامًا بلا ازدواج ولا اختراع.
        /// فشل الطبقة (جداول لم تُرحَّل بعد مثلًا) يظهر
        /// سببه وتبقى البيانات القائمة معروضة وحدها.
        /// </summary>
        private async Task LoadPlan4LayerAsync(
            int existingAssociationId, string associationName,
            IReadOnlyList<SimpleAccountingAppNew.Models.OwnersUnion.OwnersUnit> units,
            IReadOnlyList<SimpleAccountingAppNew.Models.OwnersUnion.OwnersCharge> charges,
            decimal existingFundBalance)
        {
            _plan4AssociationId = null;
            _plan4FundBalances = null;
            _plan4Movements = new List<MovementRow>();
            _plan4Note = null;
            _quorumFromSaved = false;
            try
            {
                using var context =
                    AppDbContextFactory.Default.CreateDbContext();
                var repository = new OwnersRepository(context);
                string key = $"existing-{existingAssociationId}";
                // مهمة 60 (إكمال): عضو المجلس تحميله قراءة
                // فقط — لا إنشاء مرآة ولا تحديث وحدات ولا
                // ضبط افتتاحي ولا مزامنة مطالبات أثناء
                // العرض؛ المرآة ينشئها المكتب أولًا.
                bool boardReadOnly =
                    OwnersBoardAccess.IsBoardMember;
                var association = await repository
                    .FindAssociationAsync(Plan4CompanyId, key);
                if (association is null && boardReadOnly)
                {
                    _plan4Note =
                        "طبقة Plan4 لاتحادك لم ينشئها المكتب " +
                        "بعد؛ المعروض بيانات الاتحاد القائمة " +
                        "وحدها حتى يفتح المكتب القسم مرة.";
                    return;
                }
                if (association is null)
                {
                    association = await repository.AddAssociationAsync(
                        new Plan4OwnersAssociation
                        {
                            CompanyId = Plan4CompanyId,
                            AssociationKey = key,
                            Name = associationName,
                            ReceiptPrefix = "OU",
                            FirstReceiptSequence = 1,
                            IsActive = true
                        });
                    await repository.SaveChangesAsync();
                }
                _plan4AssociationId = association.Id;

                // مرآة الوحدات: إضافة الغائب وتحديث القائم
                // من بيانات الاتحاد الفعلية (كود/مالك/وزن).
                var mirrorUnits = (await repository
                    .ListUnitsAsync(association.Id)).ToList();
                _existingUnitIdByPlan4UnitId.Clear();
                foreach (var unit in units)
                {
                    var mirror = mirrorUnits.FirstOrDefault(
                        m => m.UnitCode == unit.UnitCode);
                    decimal weight = Math.Round(
                        unit.AreaSqm * unit.Coefficient, 3);
                    if (mirror is null && boardReadOnly)
                    {
                        // وحدة بلا مرآة بعد: لا إنشاء بيد
                        // عضو المجلس، وتظهر بياناتها القائمة.
                        continue;
                    }
                    if (mirror is null)
                    {
                        mirror = await repository.AddUnitAsync(
                            new Plan4OwnersUnit
                            {
                                AssociationId = association.Id,
                                UnitCode = unit.UnitCode,
                                UnitLabel = unit.Floor,
                                OwnerName = unit.OwnerName,
                                VotingWeight = weight,
                                IsEligibleToVote = true
                            });
                        mirrorUnits.Add(mirror);
                    }
                    else if (!boardReadOnly)
                    {
                        mirror.UnitLabel = unit.Floor;
                        mirror.OwnerName = unit.OwnerName;
                        mirror.VotingWeight = weight;
                        mirror.RowVersion++;
                        mirror.UpdatedAtUtc = DateTime.UtcNow;
                    }
                }
                foreach (var kind in new[]
                         {
                             OwnersFundKind.Operating,
                             OwnersFundKind.Reserve,
                             OwnersFundKind.Deposit
                         })
                {
                    if (!boardReadOnly
                        && await repository.GetFundAsync(
                            association.Id, kind) is null)
                        await repository.AddFundAsync(
                            new Plan4OwnersFund
                            {
                                AssociationId = association.Id,
                                FundKind = (Plan4OwnersFundKind)kind,
                                OpeningBalance = 0m
                            });
                }
                if (!boardReadOnly)
                    await repository.SaveChangesAsync();
                foreach (var unit in units)
                {
                    var mirror = mirrorUnits.FirstOrDefault(
                        m => m.UnitCode == unit.UnitCode);
                    if (mirror is not null && mirror.Id > 0)
                        _existingUnitIdByPlan4UnitId[mirror.Id] =
                            unit.Id;
                }

                // مهمتا 57/58: مرآة مطالبات وإيصالات وسياسة
                // وتقسيط وميزانية وموردون وبنك وإقفال محفوظة.
                await LoadPlan4CollectionBudgetAsync(
                    context, association.Id, existingAssociationId,
                    units, charges);
                await LoadPeopleFundsFeePlansAsync(
                    context, association.Id);

                // ضبط افتتاحي التشغيل: رصيده = الرصيد القائم
                // الكلي + صافي نقد إيصالات Plan4 (مال جديد لا
                // في القائم) − الاحتياطي − الوديعة المصنّفين،
                // فلا يختفي مال الإيصالات ولا يزدوج.
                var reserve = await repository.ComputeFundBalanceAsync(
                    association.Id, OwnersFundKind.Reserve);
                var deposit = await repository.ComputeFundBalanceAsync(
                    association.Id, OwnersFundKind.Deposit);
                var operating = await repository.ComputeFundBalanceAsync(
                    association.Id, OwnersFundKind.Operating);
                decimal desiredOperating = existingFundBalance
                    + _netReceiptCash
                    - reserve.Balance - deposit.Balance;
                bool operatingOpeningByMinutes =
                    _openingRecords.Any(r =>
                        r.FundKind
                            == Plan4OwnersFundKind.Operating);
                if (!boardReadOnly
                    && operating.Balance != desiredOperating
                    && !operatingOpeningByMinutes)
                {
                    var fund = await repository.GetFundAsync(
                        association.Id, OwnersFundKind.Operating);
                    fund!.OpeningBalance +=
                        desiredOperating - operating.Balance;
                    fund.RowVersion++;
                    fund.UpdatedAtUtc = DateTime.UtcNow;
                    await repository.SaveChangesAsync();
                    operating = await repository
                        .ComputeFundBalanceAsync(
                            association.Id,
                            OwnersFundKind.Operating);
                }
                _plan4FundBalances = new[]
                {
                    operating, reserve, deposit
                };

                var fundExpenses = await context
                    .Plan4OwnersFundExpenses.AsNoTracking()
                    .Where(e => e.AssociationId == association.Id)
                    .ToListAsync();
                var transfers = await context
                    .Plan4OwnersFundTransfers.AsNoTracking()
                    .Where(t => t.AssociationId == association.Id)
                    .ToListAsync();
                _plan4Movements = fundExpenses.Select(e =>
                        new MovementRow
                        {
                            Date = e.ExpenseDate.ToDateTime(TimeOnly.MinValue),
                            KindText = "مصروف مصنّف Plan4",
                            Details = $"{e.Title} — " +
                                $"{((OwnersFundKind)e.FundKind).ArabicName()}",
                            Amount = e.Amount
                        })
                    .Concat(transfers.Select(t => new MovementRow
                    {
                        Date = t.TransferDate.ToDateTime(TimeOnly.MinValue),
                        KindText = "تحويل داخلي Plan4 — ليس إيرادًا",
                        Details = $"من {((OwnersFundKind)t.FromFundKind).ArabicName()} " +
                            $"إلى {((OwnersFundKind)t.ToFundKind).ArabicName()} — {t.Reason}",
                        Amount = t.Amount
                    }))
                    .ToList();

                await LoadPlan4GovernanceAsync(context, repository,
                    association.Id);
                _plan4Note =
                    "طبقة Plan4 محفوظة: صناديق تصنيف فوق رصيد " +
                    "الاتحاد القائم وصافي إيصالات Plan4 (تشغيل = " +
                    "الكلي + صافي الإيصالات − احتياطي − وديعة)، " +
                    $"إيصالات مرقمة {_plan4Receipts.Count}، دفع " +
                    $"مقدم محفوظ {Money(_advanceHeld)} جنيه، " +
                    "وحوكمة محفوظة: " +
                    $"اجتماعات {_meetings.Count}، " +
                    $"قرارات {_resolutions.Count}، خطط صيانة {_plans.Count}، " +
                    $"أوامر شغل {_workOrders.Count}" +
                    (_quorumFromSaved
                        ? "، وقاعدة نصاب محفوظة من اللائحة."
                        : "، وقاعدة النصاب مثال ضبط افتراضي لا لائحة محفوظة بعد.");
            }
            catch (Exception ex)
            {
                _plan4AssociationId = null;
                _plan4FundBalances = null;
                _plan4Movements = new List<MovementRow>();
                _meetings = Array.Empty<OwnersMeeting>();
                _proxies = Array.Empty<OwnersProxyGrant>();
                _heldAttendance = Array.Empty<AttendanceEntry>();
                _resolutions = Array.Empty<OwnersResolution>();
                _ballots = new Dictionary<int,
                    IReadOnlyList<OwnersBallot>>();
                _plans = Array.Empty<PreventiveMaintenancePlan>();
                _workOrders = new List<OwnersWorkOrder>();
                ClearCollectionBudgetState();
                _plan4Note =
                    "تعذّر تحميل طبقة Plan4 (صناديق/حوكمة): " +
                    ex.Message +
                    " — المعروض بيانات الاتحاد القائمة وحدها، " +
                    "وإجراءات التصنيف والحوكمة محجوبة حتى تنجح.";
            }
        }

        // ---------- مهمتا 57/58: تحميل الحالة المحفوظة ----------

        private void ClearCollectionBudgetState()
        {
            _plan4Receipts = Array.Empty<OwnersReceiptSnapshot>();
            _receiptIdByNumber = new Dictionary<string, long>();
            _mirrorClaims = Array.Empty<OwnersClaimSnapshot>();
            _mirrorWarnings = Array.Empty<string>();
            _collectionPolicy = null;
            _installmentPlans =
                Array.Empty<Plan4OwnersInstallmentPlan>();
            _installmentPaidByPlanId =
                new Dictionary<long, decimal>();
            _budget = null;
            _budgetVariance = null;
            _vendors = Array.Empty<Plan4OwnersVendor>();
            _vendorContracts =
                Array.Empty<Plan4OwnersVendorContract>();
            _vendorInvoices =
                Array.Empty<Plan4OwnersVendorInvoice>();
            _bankAccounts = Array.Empty<Plan4OwnersBankAccount>();
            _bankLines =
                Array.Empty<Plan4OwnersBankStatementLine>();
            _bankReconciliation = null;
            _periodCloses = Array.Empty<Plan4OwnersPeriodClose>();
            _advanceHeld = 0m;
            _netReceiptCash = 0m;
            _assets = Array.Empty<Plan4OwnersAsset>();
            _bridges =
                Array.Empty<Plan4OwnersManagementFeeBridge>();
            _linkedPlanCountByAssetId =
                new Dictionary<long, int>();
            _people = Array.Empty<Plan4OwnersPerson>();
            _ownerships =
                Array.Empty<Plan4OwnersUnitOwnership>();
            _openingRecords =
                Array.Empty<Plan4OwnersFundOpeningRecord>();
            _fundAccountLinks =
                Array.Empty<Plan4OwnersFundAccountLink>();
            _feePlanSnapshots =
                Array.Empty<OwnersFeePlanSnapshot>();
            _correctionNotices =
                Array.Empty<Plan4OwnersFeeCorrectionNotice>();
            _plan4Units = Array.Empty<Plan4OwnersUnit>();
            _fundIncomeSummary = null;
        }

        private async Task LoadPlan4CollectionBudgetAsync(
            AppDbContext context, long plan4AssociationId,
            int existingAssociationId,
            IReadOnlyList<SimpleAccountingAppNew.Models.OwnersUnion.OwnersUnit> units,
            IReadOnlyList<SimpleAccountingAppNew.Models.OwnersUnion.OwnersCharge> charges)
        {
            var money = new OwnersSectionMoneyService(context);
            var budgetService =
                new OwnersSectionBudgetService(context);
            var plan4UnitIdByExisting =
                _existingUnitIdByPlan4UnitId
                    .ToDictionary(pair => pair.Value,
                        pair => pair.Key);
            // مهمة 60: مزامنة المرآة كتابة للمكتب؛ عضو
            // المجلس يقرأ آخر مرآة محفوظة كما هي.
            if (OwnersBoardAccess.IsBoardMember)
            {
                _mirrorWarnings = Array.Empty<string>();
            }
            else
            {
                var sync = await money.SyncMirrorClaimsAsync(
                    plan4AssociationId, charges,
                    plan4UnitIdByExisting);
                _mirrorWarnings = sync.Warnings;
            }

            var unitKeyByPlan4 = _existingUnitIdByPlan4UnitId
                .ToDictionary(pair => pair.Key,
                    pair => $"U-{pair.Value}");
            var labelByExisting = units.ToDictionary(
                u => u.Id,
                u => u.OwnerName == null
                    ? u.UnitCode
                    : $"{u.UnitCode} — {u.OwnerName}");
            var unitLabelByPlan4 = _existingUnitIdByPlan4UnitId
                .Where(pair => labelByExisting.ContainsKey(pair.Value))
                .ToDictionary(pair => pair.Key,
                    pair => labelByExisting[pair.Value]);

            _plan4Receipts = await money.ListReceiptSnapshotsAsync(
                plan4AssociationId, unitKeyByPlan4);
            _receiptIdByNumber = await money.ReceiptIdByNumberAsync(
                plan4AssociationId);
            _mirrorClaims = await money
                .ListMirrorClaimSnapshotsAsync(
                    plan4AssociationId, unitKeyByPlan4,
                    unitLabelByPlan4);
            _advanceHeld = await money.AdvanceHeldAsync(
                plan4AssociationId);
            _netReceiptCash = await money.NetReceiptCashAsync(
                plan4AssociationId);
            var todayOnly = DateOnly.FromDateTime(DateTime.Today);
            _collectionPolicy = await money.CurrentPolicyAsync(
                plan4AssociationId, todayOnly);
            _installmentPlans = await money
                .ListInstallmentPlansAsync(plan4AssociationId);
            var paid = new Dictionary<long, decimal>();
            foreach (var plan in _installmentPlans)
                paid[plan.Id] = await money.PaidSinceAsync(
                    plan.UnitId,
                    DateOnly.FromDateTime(plan.CreatedAtUtc));
            _installmentPaidByPlanId = paid;

            _budget = await budgetService.GetBudgetAsync(
                plan4AssociationId, DateTime.Today.Year);
            _budgetVariance = await budgetService
                .BudgetVarianceAsync(plan4AssociationId,
                    existingAssociationId, DateTime.Today.Year);
            _vendors = await budgetService.ListVendorsAsync(
                plan4AssociationId);
            _vendorContracts = await budgetService
                .ListVendorContractsAsync(plan4AssociationId);
            _vendorInvoices = await budgetService
                .ListVendorInvoicesAsync(plan4AssociationId);
            _bankAccounts = await budgetService
                .ListBankAccountsAsync(plan4AssociationId);
            var firstAccount = _bankAccounts
                .FirstOrDefault(a => a.IsActive)
                ?? _bankAccounts.FirstOrDefault();
            if (firstAccount != null)
            {
                _bankLines = await budgetService
                    .ListBankStatementLinesAsync(firstAccount.Id);
                _bankReconciliation = await budgetService
                    .ReconcileBankAccountAsync(firstAccount.Id,
                        existingAssociationId,
                        persistMatches: false);
            }
            else
            {
                _bankLines =
                    Array.Empty<Plan4OwnersBankStatementLine>();
                _bankReconciliation = null;
            }
            _periodCloses = await budgetService
                .ListPeriodClosesAsync(plan4AssociationId);
        }

        private async Task LoadPlan4GovernanceAsync(
            AppDbContext context, OwnersRepository repository,
            long associationId)
        {
            var quorum = await repository.GetCurrentQuorumRuleAsync(
                associationId,
                DateOnly.FromDateTime(DateTime.Today));
            if (quorum is not null)
            {
                _quorumRule = new QuorumRule(
                    quorum.FirstCallFraction,
                    quorum.SecondCallFraction,
                    (QuorumBasis)quorum.Basis,
                    quorum.MinimumNoticeDays,
                    quorum.MaxProxiesPerHolder,
                    quorum.CountIneligibleInQuorumBase);
                _quorumFromSaved = true;
            }

            var meetingEntities = await repository
                .ListMeetingsAsync(associationId);
            var meetingIds = meetingEntities.Select(m => m.Id)
                .ToList();
            var agenda = await context
                .Plan4OwnersMeetingAgendaItems.AsNoTracking()
                .Where(a => meetingIds.Contains(a.MeetingId))
                .OrderBy(a => a.SortOrder).ToListAsync();
            _meetings = meetingEntities.Select(m =>
                new OwnersMeeting(
                    (int)m.Id, _existingAssociationId ?? 0,
                    m.Title, (OwnersMeetingKind)m.Kind,
                    m.CallNumber,
                    DateTime.SpecifyKind(m.ScheduledAtUtc,
                        DateTimeKind.Utc).ToLocalTime(),
                    m.NoticeSentOn,
                    agenda.Where(a => a.MeetingId == m.Id)
                        .Select(a => a.ItemText).ToList(),
                    (OwnersMeetingStatus)m.Status,
                    m.ChairName, m.SecretaryName, m.Location,
                    m.HeldAtUtc.HasValue
                        ? DateTime.SpecifyKind(m.HeldAtUtc.Value,
                            DateTimeKind.Utc).ToLocalTime()
                        : null)).ToList();

            var proxyEntities = await context
                .Plan4OwnersProxyGrants.AsNoTracking()
                .Where(g => meetingIds.Contains(g.MeetingId ?? -1)
                    || g.MeetingId == null)
                .ToListAsync();
            _proxies = proxyEntities
                .Where(g => _existingUnitIdByPlan4UnitId
                    .ContainsKey(g.GrantorUnitId))
                .Select(g => new OwnersProxyGrant(
                    (int)g.Id,
                    _existingUnitIdByPlan4UnitId[g.GrantorUnitId],
                    g.HolderKey, g.HolderName,
                    g.HolderUnitId.HasValue
                        && _existingUnitIdByPlan4UnitId.TryGetValue(
                            g.HolderUnitId.Value, out int holderUnit)
                        ? holderUnit : null,
                    g.IssuedOn, g.ValidFrom, g.ValidTo,
                    g.MeetingId.HasValue
                        ? (int)g.MeetingId.Value : null,
                    g.RevokedOn, g.DocumentReference)).ToList();

            var held = meetingEntities.FirstOrDefault(m =>
                m.Status == Plan4OwnersMeetingStatus.Held);
            if (held is not null)
            {
                var attendance = await context
                    .Plan4OwnersMeetingAttendances.AsNoTracking()
                    .Where(a => a.MeetingId == held.Id)
                    .ToListAsync();
                _heldAttendance = attendance
                    .Where(a => _existingUnitIdByPlan4UnitId
                        .ContainsKey(a.UnitId))
                    .Select(a => new AttendanceEntry(
                        _existingUnitIdByPlan4UnitId[a.UnitId],
                        (AttendanceMode)a.Mode,
                        a.ProxyId.HasValue
                            ? (int)a.ProxyId.Value : null))
                    .ToList();
            }
            else
            {
                _heldAttendance = Array.Empty<AttendanceEntry>();
            }

            var resolutions = new List<OwnersResolution>();
            var resolutionNumbers = new Dictionary<int, int>();
            var ballots = new Dictionary<int,
                IReadOnlyList<OwnersBallot>>();
            foreach (var meeting in meetingEntities)
            {
                foreach (var resolution in await repository
                             .ListResolutionsAsync(meeting.Id))
                {
                    resolutions.Add(new OwnersResolution(
                        (int)resolution.Id, (int)meeting.Id,
                        resolution.Title,
                        resolution.ResolutionText,
                        new ResolutionRule(
                            resolution.RequiredFraction,
                            (ResolutionDenominator)
                                resolution.Denominator,
                            (ThresholdComparison)
                                resolution.Comparison,
                            resolution.ByVotingWeight),
                        (OwnersResolutionStatus)resolution.Status,
                        resolution.EffectiveOn,
                        resolution.Notes));
                    resolutionNumbers[(int)resolution.Id] =
                        resolution.ResolutionNumber;
                    var rows = await repository
                        .ListBallotsAsync(resolution.Id);
                    ballots[(int)resolution.Id] = rows
                        .Where(b => _existingUnitIdByPlan4UnitId
                            .ContainsKey(b.UnitId))
                        .Select(b => new OwnersBallot(
                            _existingUnitIdByPlan4UnitId[b.UnitId],
                            (BallotChoice)b.Choice,
                            b.ProxyId.HasValue
                                ? (int)b.ProxyId.Value : null))
                        .ToList();
                }
            }
            _resolutions = resolutions;
            _ballots = ballots;
            _plan4Proxies = proxyEntities;
            _resolutionNumberById = resolutionNumbers;

            var planEntities = await repository
                .ListMaintenancePlansAsync(associationId);
            var planIds = planEntities.Select(p => p.Id).ToList();
            var checklist = await context
                .Plan4OwnersMaintenanceChecklistItems.AsNoTracking()
                .Where(c => planIds.Contains(c.PlanId))
                .OrderBy(c => c.SortOrder).ToListAsync();
            _plans = planEntities.Select(p =>
                new PreventiveMaintenancePlan(
                    (int)p.Id, _existingAssociationId ?? 0,
                    p.AssetName, p.TaskTitle,
                    (MaintenanceFrequencyUnit)p.FrequencyUnit,
                    p.IntervalCount, p.AnchorDate,
                    (MaintenanceReschedulePolicy)p.Policy,
                    p.GraceDays, p.LeadAlertDays,
                    p.EstimatedCost, p.ResponsibleName,
                    p.IsActive, p.LastCompletedOn,
                    checklist.Where(c => c.PlanId == p.Id)
                        .Select(c => c.ItemText).ToList()))
                .ToList();

            var governance =
                new OwnersSectionGovernanceShadowService(context);
            _assets = await governance.ListAssetsAsync(
                associationId);
            _bridges = await governance
                .ListManagementFeeBridgesAsync(associationId);
            _linkedPlanCountByAssetId = planEntities
                .Where(pl => pl.AssetId.HasValue)
                .GroupBy(pl => pl.AssetId!.Value)
                .ToDictionary(g => g.Key, g => g.Count());

            var orderEntities = await repository
                .ListWorkOrdersAsync(associationId);
            _workOrders = orderEntities.Select(o =>
                new OwnersWorkOrder(
                    (int)o.Id, _existingAssociationId ?? 0,
                    o.Title, o.Description,
                    (WorkOrderSource)o.Source,
                    o.SourceReferenceId.HasValue
                        ? (int)o.SourceReferenceId.Value : null,
                    (WorkOrderPriority)o.Priority,
                    (WorkOrderStatus)o.Status,
                    DateTime.SpecifyKind(o.CreatedAtUtc,
                        DateTimeKind.Utc).ToLocalTime(),
                    o.DueAtUtc.HasValue
                        ? DateTime.SpecifyKind(o.DueAtUtc.Value,
                            DateTimeKind.Utc).ToLocalTime()
                        : null,
                    o.AssignedTo, o.EstimatedCost, o.ActualCost,
                    o.CompletedAtUtc.HasValue
                        ? DateTime.SpecifyKind(
                            o.CompletedAtUtc.Value,
                            DateTimeKind.Utc).ToLocalTime()
                        : null,
                    o.CompletedBy, o.CompletionNote,
                    o.VerifiedBy)).ToList();
        }

        // ---------- الوضعان: تجريبي موسوم / فارغ صادق ----------
        private void DemoButton_Click(object sender, RoutedEventArgs e) =>
            LoadDemo();

        private async void EmptyButton_Click(object sender,
            RoutedEventArgs e) => await LoadOperationalAsync();

        private void LoadEmpty()
        {
            _demo = false;
            _snapshot = null;
            _existingAssociationId = null;
            _plan4AssociationId = null;
            _plan4FundBalances = null;
            _plan4Movements = new List<MovementRow>();
            _plan4Note = null;
            _operationalNote = null;
            _ledger = new OwnersUnionFundLedger("empty");
            _unitLabels = new Dictionary<string, string>();
            _members = Array.Empty<GovernanceMember>();
            _meetings = Array.Empty<OwnersMeeting>();
            _proxies = Array.Empty<OwnersProxyGrant>();
            _heldAttendance = Array.Empty<AttendanceEntry>();
            _resolutions = Array.Empty<OwnersResolution>();
            _ballots =
                new Dictionary<int, IReadOnlyList<OwnersBallot>>();
            _plans = Array.Empty<PreventiveMaintenancePlan>();
            _workOrders = new List<OwnersWorkOrder>();
            ClearCollectionBudgetState();
            ReceiptUnitCombo.ItemsSource = Array.Empty<UnitChoice>();
            ActionStatusText.Text = "";
            Refresh();
        }

        private void LoadDemo()
        {
            _demo = true;
            _snapshot = null;
            _existingAssociationId = null;
            _plan4AssociationId = null;
            ClearCollectionBudgetState();
            _plan4FundBalances = null;
            _plan4Movements = new List<MovementRow>();
            _plan4Note = null;
            _operationalNote = null;
            var today = DateTime.Today;
            DateTime Day(int offset) => today.AddDays(offset);
            DateOnly DayOnly(int offset) =>
                DateOnly.FromDateTime(today.AddDays(offset));

            _unitLabels = new Dictionary<string, string>
            {
                ["U-101"] = "وحدة تجريبية 101",
                ["U-102"] = "وحدة تجريبية 102",
                ["U-103"] = "وحدة تجريبية 103",
                ["U-104"] = "وحدة تجريبية 104",
                ["U-105"] = "وحدة تجريبية 105",
                ["U-106"] = "وحدة تجريبية 106"
            };

            // دفتر الصناديق: مطالبات ثم إيصالات توزَّع أقدم
            // مطالبة أولًا، وإيصال معكوس، ومصروف وتحويل —
            // كلها عبر منطق الدفتر نفسه لا أرقام جاهزة.
            _ledger = new OwnersUnionFundLedger(
                DemoAssociationName, "OU", 1,
                new Dictionary<OwnersFundKind, decimal>
                {
                    [OwnersFundKind.Operating] = 5000m,
                    [OwnersFundKind.Reserve] = 20000m
                });
            void Claim(string id, string unit, OwnersFundKind fund,
                string title, decimal amount, int dueOffset) =>
                _ledger.AddClaim(id, unit, fund, title, amount,
                    Day(dueOffset), Day(dueOffset - 30),
                    _unitLabels[unit]);

            Claim("DEMO-C1", "U-101", OwnersFundKind.Operating,
                "رسوم تشغيل تجريبية — فترة سابقة", 1200m, -120);
            Claim("DEMO-C2", "U-101", OwnersFundKind.Operating,
                "رسوم تشغيل تجريبية — فترة لاحقة", 1200m, -45);
            Claim("DEMO-C3", "U-101", OwnersFundKind.Reserve,
                "مساهمة احتياطي تجريبية", 3000m, -10);
            Claim("DEMO-C4", "U-102", OwnersFundKind.Operating,
                "رسوم تشغيل تجريبية", 1200m, -75);
            Claim("DEMO-C5", "U-102", OwnersFundKind.Deposit,
                "وديعة تجريبية قابلة للرد", 5000m, -20);
            Claim("DEMO-C6", "U-103", OwnersFundKind.Operating,
                "رسوم تشغيل تجريبية — فترة قادمة", 1200m, 20);
            Claim("DEMO-C7", "U-103", OwnersFundKind.Operating,
                "رسوم تشغيل تجريبية — فترة حالية", 1200m, -5);
            Claim("DEMO-C8", "U-104", OwnersFundKind.Reserve,
                "مساهمة احتياطي تجريبية", 3000m, -100);

            _ledger.IssueReceipt("U-101", 2000m, Day(-40),
                OwnersFundKind.Operating, "تحويل بنكي تجريبي",
                "DEMO-REF-1");
            _ledger.IssueReceipt("U-102", 6500m, Day(-18),
                OwnersFundKind.Operating, "تحويل بنكي تجريبي",
                "DEMO-REF-2");
            _ledger.IssueReceipt("U-103", 1500m, Day(-3),
                OwnersFundKind.Operating, "نقدي تجريبي", null);
            var reversed = _ledger.IssueReceipt("U-104", 1000m,
                Day(-90), OwnersFundKind.Reserve,
                "تحويل بنكي تجريبي", "DEMO-REF-4");
            _ledger.ReverseReceipt(reversed.Number, Day(-88),
                "عكس تجريبي لعرض إعادة فتح المطالبة");
            _ledger.RecordExpense(OwnersFundKind.Operating, 850m,
                Day(-6), "نظافة وحراسة تجريبية", "DEMO-EXP-1");
            _ledger.Transfer(OwnersFundKind.Operating,
                OwnersFundKind.Reserve, 2000m, Day(-2),
                "تعزيز احتياطي تجريبي بقرار جمعية (تجريبي)");

            // الحوكمة: أعضاء واجتماع منعقد بنصاب وتوكيل وقرارات
            // مفرزة، واجتماع قادم، وخطط وقائية، وأوامر شغل.
            _quorumRule = QuorumRule.MajorityThenQuarter(
                noticeDays: 15, maxProxiesPerHolder: 2);
            _members = new[]
            {
                new GovernanceMember(101, "101",
                    "مالك تجريبي 101", 1m),
                new GovernanceMember(102, "102",
                    "مالك تجريبي 102", 1m),
                new GovernanceMember(103, "103",
                    "مالك تجريبي 103", 1m),
                new GovernanceMember(104, "104",
                    "مالك تجريبي 104", 1m),
                new GovernanceMember(105, "105",
                    "مالك تجريبي 105", 1m),
                new GovernanceMember(106, "106",
                    "مالك تجريبي 106", 1m,
                    IsEligibleToVote: false,
                    IneligibilityReason:
                        "حرمان تجريبي للعرض بحسب لائحة افتراضية")
            };
            var heldAt = Day(-30).AddHours(19);
            _meetings = new[]
            {
                new OwnersMeeting(1, DemoAssociationId,
                    "اجتماع منعقد تجريبي — اعتماد الموازنة",
                    OwnersMeetingKind.Ordinary, 1, heldAt,
                    DayOnly(-50),
                    new[]
                    {
                        "اعتماد موازنة التشغيل التجريبية",
                        "مساهمة الصندوق الاحتياطي التجريبية"
                    },
                    OwnersMeetingStatus.Held,
                    "رئيس اجتماع تجريبي", "أمين سر تجريبي",
                    "قاعة اجتماعات تجريبية", heldAt),
                new OwnersMeeting(2, DemoAssociationId,
                    "اجتماع قادم تجريبي — متابعة الصيانة",
                    OwnersMeetingKind.Ordinary, 1,
                    Day(21).AddHours(19), DayOnly(0),
                    new[]
                    {
                        "متابعة خطة صيانة الأسانسير التجريبية",
                        "أوامر الشغل المتأخرة التجريبية"
                    },
                    OwnersMeetingStatus.NoticeSent,
                    "رئيس اجتماع تجريبي", "أمين سر تجريبي",
                    "قاعة اجتماعات تجريبية", null)
            };
            _proxies = new[]
            {
                new OwnersProxyGrant(1, 104, "owner-101",
                    "مالك تجريبي 101", 101,
                    DayOnly(-40), DayOnly(-40), DayOnly(-20),
                    MeetingId: 1,
                    DocumentReference: "توكيل تجريبي DEMO-P1")
            };
            _heldAttendance = new[]
            {
                new AttendanceEntry(101, AttendanceMode.InPerson),
                new AttendanceEntry(102, AttendanceMode.InPerson),
                new AttendanceEntry(103, AttendanceMode.InPerson),
                new AttendanceEntry(104, AttendanceMode.ByProxy, 1),
                new AttendanceEntry(105, AttendanceMode.Remote)
            };
            _resolutions = new[]
            {
                new OwnersResolution(1, 1,
                    "اعتماد موازنة التشغيل التجريبية",
                    "اعتماد موازنة تشغيل تجريبية للعرض فقط.",
                    ResolutionRule.SimpleMajority(),
                    OwnersResolutionStatus.Proposed),
                new OwnersResolution(2, 1,
                    "رفع مساهمة الاحتياطي التجريبية",
                    "رفع مساهمة احتياطي تجريبية للعرض فقط.",
                    ResolutionRule.TwoThirdsOfRepresented(),
                    OwnersResolutionStatus.Proposed)
            };
            _ballots = new Dictionary<int,
                IReadOnlyList<OwnersBallot>>
            {
                [1] = new[]
                {
                    new OwnersBallot(101, BallotChoice.For),
                    new OwnersBallot(102, BallotChoice.For),
                    new OwnersBallot(103, BallotChoice.For),
                    new OwnersBallot(104, BallotChoice.For, 1),
                    new OwnersBallot(105, BallotChoice.Against)
                },
                [2] = new[]
                {
                    new OwnersBallot(101, BallotChoice.For),
                    new OwnersBallot(102, BallotChoice.For),
                    new OwnersBallot(103, BallotChoice.Against),
                    new OwnersBallot(104, BallotChoice.Abstain, 1),
                    new OwnersBallot(105, BallotChoice.Against)
                }
            };

            _assets = new[]
            {
                new Plan4OwnersAsset
                {
                    Id = 1, AssociationId = DemoAssociationId,
                    Code = "DEMO-LIFT",
                    Name = "الأسانسير التجريبي",
                    Category = "أسانسير",
                    Location = "مدخل تجريبي",
                    Status = Plan4OwnersAssetStatus.Active
                },
                new Plan4OwnersAsset
                {
                    Id = 2, AssociationId = DemoAssociationId,
                    Code = "DEMO-PUMP",
                    Name = "مضخات تجريبية",
                    Category = "مضخات",
                    Location = "غرفة تجريبية",
                    Status = Plan4OwnersAssetStatus.Active
                }
            };
            _linkedPlanCountByAssetId =
                new Dictionary<long, int> { [1] = 1, [2] = 1 };

            _plans = new[]
            {
                new PreventiveMaintenancePlan(1, DemoAssociationId,
                    "الأسانسير التجريبي", "فحص وصيانة دورية",
                    MaintenanceFrequencyUnit.Months, 1, DayOnly(-70),
                    MaintenanceReschedulePolicy.FixedSchedule,
                    GraceDays: 5, LeadAlertDays: 7,
                    EstimatedCost: 2500m,
                    ResponsibleName: "شركة صيانة تجريبية",
                    IsActive: true, LastCompletedOn: DayOnly(-40),
                    ChecklistItems: new[]
                    {
                        "فحص الكابينة", "فحص الأبواب",
                        "اختبار وسائل الأمان"
                    }),
                new PreventiveMaintenancePlan(2, DemoAssociationId,
                    "مضخات المياه التجريبية", "تشغيل وفحص تجريبي",
                    MaintenanceFrequencyUnit.Weeks, 2, DayOnly(-30),
                    MaintenanceReschedulePolicy.FromCompletion,
                    GraceDays: 3, LeadAlertDays: 4,
                    EstimatedCost: 800m,
                    ResponsibleName: "فني صيانة تجريبي",
                    IsActive: true, LastCompletedOn: DayOnly(-11),
                    ChecklistItems: new[]
                    {
                        "تشغيل المضخة الاحتياطية", "فحص التسريب"
                    }),
                new PreventiveMaintenancePlan(3, DemoAssociationId,
                    "المولد التجريبي", "تشغيل تجريبي تحت حمل",
                    MaintenanceFrequencyUnit.Months, 3, DayOnly(10),
                    MaintenanceReschedulePolicy.FixedSchedule,
                    GraceDays: 10, LeadAlertDays: 14,
                    EstimatedCost: 1800m,
                    ResponsibleName: "شركة صيانة تجريبية",
                    IsActive: true, LastCompletedOn: null,
                    ChecklistItems: new[]
                    {
                        "فحص الوقود", "فحص البطاريات"
                    }),
                new PreventiveMaintenancePlan(4, DemoAssociationId,
                    "خزانات المياه التجريبية", "تنظيف وتعقيم",
                    MaintenanceFrequencyUnit.Years, 1, DayOnly(-200),
                    MaintenanceReschedulePolicy.FixedSchedule,
                    GraceDays: 15, LeadAlertDays: 30,
                    EstimatedCost: 4000m,
                    ResponsibleName: "شركة نظافة تجريبية",
                    IsActive: true, LastCompletedOn: DayOnly(-200),
                    ChecklistItems: new[] { "تفريغ وتنظيف وتعقيم" }),
                new PreventiveMaintenancePlan(5, DemoAssociationId,
                    "نظام إطفاء تجريبي", "فحص دوري موقوف للعرض",
                    MaintenanceFrequencyUnit.Months, 6, DayOnly(-100),
                    MaintenanceReschedulePolicy.FixedSchedule,
                    GraceDays: 10, LeadAlertDays: 14,
                    EstimatedCost: 1200m,
                    ResponsibleName: null,
                    IsActive: false, LastCompletedOn: DayOnly(-100),
                    ChecklistItems: null)
            };

            _workOrders = new List<OwnersWorkOrder>
            {
                new(1, DemoAssociationId,
                    "إصلاح تسريب تجريبي بالبدروم",
                    "أمر شغل تجريبي متأخر للعرض.",
                    WorkOrderSource.Manual, null,
                    WorkOrderPriority.High,
                    WorkOrderStatus.InProgress,
                    Day(-10), Day(-2), "فني صيانة تجريبي",
                    1500m, null, null, null, null, null),
                new(2, DemoAssociationId,
                    "فحص وصيانة دورية — الأسانسير التجريبي",
                    "أمر شغل تجريبي من خطة وقائية مستحقة.",
                    WorkOrderSource.PreventiveMaintenance, 1,
                    WorkOrderPriority.Urgent, WorkOrderStatus.New,
                    Day(-1),
                    OwnersWorkOrderLogic.ComputeDueAt(Day(-1),
                        WorkOrderPriority.Urgent,
                        WorkOrderSlaPolicy.Default),
                    "شركة صيانة تجريبية",
                    2500m, null, null, null, null, null),
                new(3, DemoAssociationId,
                    "تنفيذ قرار موازنة تجريبي",
                    "أمر شغل تجريبي منجز للعرض.",
                    WorkOrderSource.Resolution, 1,
                    WorkOrderPriority.Normal,
                    WorkOrderStatus.Completed,
                    Day(-25), Day(-18), "مشرف تجريبي",
                    2000m, 1900m, Day(-19), "مشرف تجريبي",
                    "أُنجز تجريبيًا للعرض.", null),
                new(4, DemoAssociationId,
                    "طلب ساكن تجريبي — إضاءة مدخل",
                    "أمر شغل تجريبي من طلب ساكن.",
                    WorkOrderSource.ResidentRequest, null,
                    WorkOrderPriority.Low, WorkOrderStatus.Assigned,
                    Day(-3), Day(11), "كهربائي تجريبي",
                    600m, null, null, null, null, null),
                new(5, DemoAssociationId,
                    "عطل طارئ تجريبي — مضخة",
                    "أمر شغل طارئ تجريبي تم التحقق منه.",
                    WorkOrderSource.Emergency, null,
                    WorkOrderPriority.Urgent,
                    WorkOrderStatus.Verified,
                    Day(-40), Day(-39), "فني صيانة تجريبي",
                    3000m, 3200m, Day(-39), "فني صيانة تجريبي",
                    "أُصلح تجريبيًا للعرض.", "مشرف تجريبي")
            };

            ReceiptUnitCombo.ItemsSource = _unitLabels
                .Select(pair => new UnitChoice(pair.Key, pair.Value))
                .ToList();
            ReceiptUnitCombo.SelectedIndex = 0;
            ActionStatusText.Text = "";
            Refresh();
        }

        // ---------- العرض: كل تبويب من منطق Plan4 مباشرة ----------
        private void Refresh()
        {
            var today = DateTime.Today;
            var todayOnly = DateOnly.FromDateTime(today);

            ModeStatusText.Text = _snapshot != null
                ? $"الوضع الحالي: بيانات فعلية محفوظة — " +
                  $"«{_snapshot.AssociationName}»" +
                  (_snapshot.IsActive ? "" : " (غير نشط)") +
                  $" بتاريخ {_snapshot.AsOf:yyyy-MM-dd}، " +
                  $"وحدات {_snapshot.Units.Count} " +
                  $"(مشاركة {_snapshot.Summary.ParticipatingUnitsCount}). " +
                  string.Join(" ", _snapshot.Notes) +
                  (_plan4Note == null ? "" : " " + _plan4Note) +
                  (_operationalNote == null
                      ? "" : " " + _operationalNote)
                : _demo
                ? "الوضع الحالي: بيانات تجريبية موسومة — كل " +
                  "الأسماء والمبالغ للعرض، محسوبة بمنطق Plan4 " +
                  "في الذاكرة فقط ولا تُحفظ."
                : "الوضع الحالي: حالة فارغة صادقة — لا اتحاد " +
                  "ولا وحدات ولا حركات، والأصفار الظاهرة هي " +
                  "غياب البيانات نفسه لا أرقام مخترعة." +
                  (_operationalNote == null
                      ? "" : " " + _operationalNote);
            SetActionInputsEnabled((_demo || _snapshot != null)
                && !OwnersBoardAccess.IsBoardMember);

            if (_snapshot != null)
            {
                var sum = _snapshot.Summary;
                DashboardSummaryText.Text =
                    $"ملخص الاتحاد الفعلي بتاريخ " +
                    $"{_snapshot.AsOf:yyyy-MM-dd}: مطالب " +
                    $"{Money(sum.TotalCharged)} جنيه، محصّل " +
                    $"{Money(sum.TotalCollected)}، متبقٍ " +
                    $"{Money(sum.TotalRemaining)} منه متأخر " +
                    $"{Money(sum.TotalOverdue)} في " +
                    $"{sum.OverdueLinesCount} سطر، مصروفات " +
                    $"{Money(sum.TotalExpenses)}، رصيد الصندوق " +
                    $"{Money(sum.FundBalance)} جنيه" +
                    (_plan4AssociationId != null
                        ? $" + صافي إيصالات Plan4 " +
                          $"{Money(_netReceiptCash)}، دفع مقدم " +
                          $"محفوظ {Money(_advanceHeld)}، نسبة " +
                          "تحصيل مدمجة " +
                          CollectionRateText() + "."
                        : ".") +
                    " خطط رسوم " +
                    $"نشطة {_snapshot.FeePlans.Count(f => f.IsActive)}" +
                    $" من {_snapshot.FeePlans.Count}، فترات " +
                    $"مستحقة لم تُولَّد بعد " +
                    $"{_snapshot.FeePlans.Sum(f => f.DueOccurrenceCount)}" +
                    " (توليدها من شاشة الاتحاد القائمة). حوكمة " +
                    $"Plan4 المحفوظة: اجتماعات {_meetings.Count}، " +
                    $"خطط صيانة {_plans.Count}، أوامر شغل " +
                    $"{_workOrders.Count}.";
            }
            else
            {
            var dashboard = OwnersGovernanceSummaryLogic
                .BuildDashboard(DemoAssociationId, _meetings,
                    _resolutions, _plans, _workOrders, todayOnly);
            DashboardSummaryText.Text =
                $"لوحة الحوكمة بتاريخ {today:yyyy-MM-dd}: " +
                $"اجتماعات قادمة {dashboard.UpcomingMeetingsCount}" +
                (dashboard.NextMeeting == null
                    ? " (لا اجتماع قادم)"
                    : $" (الأقرب: {dashboard.NextMeeting.Title} " +
                      $"بتاريخ {dashboard.NextMeeting.ScheduledAt:yyyy-MM-dd})") +
                $"، قرارات معلقة {dashboard.PendingResolutionsCount}" +
                $" ومعتمدة {dashboard.AdoptedResolutionsCount}" +
                $"، صيانة مستحقة/قريبة " +
                $"{dashboard.DueOrOverdueMaintenance.Count}" +
                $"، أوامر شغل مفتوحة {dashboard.WorkOrders.OpenCount}" +
                $" منها متأخرة {dashboard.WorkOrders.OverdueOpenCount}.";
            }

            RefreshFunds();
            RefreshAssets();
            RefreshPlans(todayOnly);
            RefreshReceipts();
            RefreshAging(today);
            RefreshMeetings();
            RefreshWorkOrders(today);
            RefreshBudgetVendors();
            RefreshBankCloseBoard();
            RefreshPeopleFundsFeePlans();
        }

        private void RefreshFunds()
        {
            var balances = _plan4FundBalances
                ?? _snapshot?.FundBalances
                ?? _ledger.FundBalances();
            FundsGrid.ItemsSource = balances.Select(b => new FundRow
            {
                FundName = b.FundName,
                RestrictionText = b.IsRestricted
                    ? "مقيّد — لا يسلب أبدًا"
                    : "تشغيل — قد يظهر سالبًا كما هو",
                OpeningBalance = b.OpeningBalance,
                ReceiptsIn = b.ReceiptsIn,
                ReversalsOut = b.ReversalsOut,
                TransfersIn = b.TransfersIn,
                TransfersOut = b.TransfersOut,
                ExpensesOut = b.ExpensesOut,
                AdvanceRefundsOut = b.AdvanceRefundsOut,
                Balance = b.Balance
            }).ToList();
            FundsSummaryText.Text =
                "إجمالي أرصدة الصناديق الثلاثة (عرض فقط — لا " +
                "صافي عبر الصناديق في الحساب): " +
                $"{Money(balances.Sum(b => b.Balance))} جنيه. " +
                (_plan4FundBalances != null
                    ? "تصنيف Plan4 محفوظ فوق رصيد الاتحاد القائم: " +
                      "التشغيل باقي الكلي بعد الاحتياطي والوديعة."
                    : _snapshot != null
                    ? "الفعلي كله في التشغيل لعدم تصنيف قائم؛ " +
                      "صفر الاحتياطي/الوديعة «غير مصنّف»."
                    : _demo
                    ? "أرصدة افتتاحية تجريبية موسومة."
                    : "لا أرصدة افتتاحية ولا حركات.");

            var movements = new List<MovementRow>();
            if (_snapshot != null)
            {
                movements.AddRange(_snapshot.Expenses.Select(e =>
                    new MovementRow
                    {
                        Date = e.Date, KindText = "مصروف فعلي",
                        Details = $"{e.Title} — {e.FundName}" +
                            (e.Reference == null
                                ? "" : $" (مرجع {e.Reference})"),
                        Amount = e.Amount
                    }));
                movements.AddRange(
                    _snapshot.CancelledExpenses.Select(e =>
                    new MovementRow
                    {
                        Date = e.Date, KindText = "مصروف ملغي",
                        Details = $"{e.Category} — {e.Title}" +
                            (e.CancelReason == null
                                ? "" : $" (سبب الإلغاء: {e.CancelReason})") +
                            " — خارج رصيد الصندوق",
                        Amount = e.Amount
                    }));
            }
            movements.AddRange(_plan4Movements);
            movements.AddRange(_ledger.Expenses().Select(e =>
                new MovementRow
                {
                    Date = e.Date, KindText = "مصروف",
                    Details = $"{e.Title} — {e.FundName}" +
                        (e.Reference == null
                            ? "" : $" (مرجع {e.Reference})"),
                    Amount = e.Amount
                }));
            movements.AddRange(_ledger.Transfers().Select(t =>
                new MovementRow
                {
                    Date = t.Date, KindText = "تحويل داخلي — ليس إيرادًا",
                    Details = $"من {t.FromFund.ArabicName()} إلى " +
                        $"{t.ToFund.ArabicName()} — {t.Reason}",
                    Amount = t.Amount
                }));
            movements.AddRange(_ledger.AdvanceRefunds().Select(r =>
                new MovementRow
                {
                    Date = r.Date, KindText = "رد دفع مقدم",
                    Details = $"{UnitLabel(r.UnitId)} — " +
                        $"{r.FundKind.ArabicName()} — {r.Reason}",
                    Amount = r.Amount
                }));
            movements = movements.OrderBy(m => m.Date).ToList();
            MovementsGrid.ItemsSource = movements;
            MovementsEmptyText.Visibility = movements.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshPlans(DateOnly todayOnly)
        {
            var rows = _plans.Select(plan =>
            {
                var occurrence = PreventiveMaintenanceLogic
                    .Evaluate(plan, todayOnly);
                return new PlanRow
                {
                    Plan = plan,
                    AssetName = plan.AssetName,
                    TaskTitle = plan.TaskTitle,
                    FrequencyText =
                        $"كل {plan.IntervalCount} " +
                        FrequencyUnitText(plan.FrequencyUnit),
                    PolicyText = plan.Policy ==
                        MaintenanceReschedulePolicy.FixedSchedule
                        ? "جدول ثابت من الإرساء"
                        : "من تاريخ التنفيذ",
                    LastCompletedText = plan.LastCompletedOn?
                        .ToString("yyyy-MM-dd",
                            CultureInfo.InvariantCulture)
                        ?? "لا تنفيذ مسجل",
                    NextDueText = occurrence.DueOn.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    StatusText = DueStatusText(occurrence.Status),
                    DaysText = occurrence.DaysOverdue > 0
                        ? $"متأخرة {occurrence.DaysOverdue} يومًا"
                        : occurrence.DaysUntilDue == 0
                            ? "مستحقة اليوم"
                            : $"بعد {occurrence.DaysUntilDue} يومًا",
                    EstimatedCostText = plan.EstimatedCost.HasValue
                        ? Money(plan.EstimatedCost.Value) + " جنيه"
                        : "غير مقدّرة",
                    ResponsibleText = plan.ResponsibleName
                        ?? "غير مسندة",
                    ChecklistText = plan.ChecklistItems is
                        { Count: > 0 }
                        ? string.Join("؛ ", plan.ChecklistItems)
                        : "بلا قائمة فحص",
                    IsActiveText = plan.IsActive ? "نعم" : "لا"
                };
            }).ToList();
            PlansGrid.ItemsSource = rows;
            PlansEmptyText.Visibility = rows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            var due = PreventiveMaintenanceLogic.DueWorklist(
                _plans, todayOnly);
            PlansSummaryText.Text =
                $"خطط مسجلة {rows.Count}، منها مستحقة أو قريبة " +
                $"الاستحقاق الآن {due.Count} (مرتبة بالأشد " +
                "تأخرًا في قائمة عمل الصيانة)." +
                (_snapshot != null
                    ? " خطط محفوظة في حوكمة Plan4 إن وُجدت؛" +
                      " خطط الرسوم ليست صيانة ولا تظهر هنا."
                    : _demo ? " كلها خطط تجريبية موسومة." : "");
        }

        private void RefreshReceipts()
        {
            // مدمج بلا ازدواج: سدادات القائمة (PAY-…) مالها
            // في جداول الاتحاد، وإيصالات Plan4 المرقمة مالها
            // في Plan4 — قائمتان مختلفتان في جدول واحد مرتب
            // بالتاريخ، وكل صف موسوم بمصدره وحالته.
            var legacy = _snapshot?.Receipts
                ?? (IReadOnlyList<OwnersReceiptSnapshot>)
                    Array.Empty<OwnersReceiptSnapshot>();
            var demo = _snapshot == null && _demo
                ? _ledger.Receipts()
                : (IReadOnlyList<OwnersReceiptSnapshot>)
                    Array.Empty<OwnersReceiptSnapshot>();
            var receipts = legacy.Concat(_plan4Receipts)
                .Concat(demo)
                .OrderBy(r => r.Date)
                .ThenBy(r => r.Number, StringComparer.Ordinal)
                .ToList();
            var rows = receipts.Select(r => new ReceiptRow
            {
                Receipt = r,
                Number = r.Number,
                Date = r.Date,
                UnitText = UnitLabel(r.UnitId),
                Amount = r.Amount,
                AllocationsText = r.Allocations.Count == 0
                    ? "لا مطالبات مفتوحة وقت التحصيل"
                    : string.Join("؛ ", r.Allocations.Select(a =>
                        $"{a.ClaimTitle} ({a.FundName}): " +
                        $"{Money(a.Amount)}" +
                        (a.IsReversed ? " [معكوس]" : ""))),
                AdvanceText = r.AdvanceOriginalAmount > 0m
                    ? $"{Money(r.AdvanceOriginalAmount)} جنيه في " +
                      $"{r.AdvanceFundName} (المتبقي " +
                      $"{Money(r.AdvanceRemaining)})"
                    : "لا دفع مقدم",
                MethodText = r.Method ?? "غير مسجلة",
                StatusText = r.IsReversed
                    ? $"معكوس برقم {r.ReversalNumber}"
                    : _receiptIdByNumber.ContainsKey(r.Number)
                        ? "إيصال Plan4 مرقم قائم"
                        : _snapshot != null
                            ? "سداد فعلي قائم (PAY)"
                            : "قائم"
            }).ToList();
            ReceiptsGrid.ItemsSource = rows;
            ReceiptsEmptyText.Visibility = rows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            ReceiptsSummaryText.Text = _snapshot != null
                ? $"سدادات قائمة {legacy.Count} بإجمالي " +
                  $"{Money(legacy.Where(r => !r.IsReversed).Sum(r => r.Amount))} جنيه " +
                  "(أرقام PAY-… معرّفات مصدرية)، وإيصالات " +
                  $"Plan4 مرقمة {_plan4Receipts.Count} بإجمالي " +
                  $"{Money(_plan4Receipts.Sum(r => r.Amount))} " +
                  "جنيه منها معكوسة " +
                  $"{_plan4Receipts.Count(r => r.IsReversed)} " +
                  "تبقى ظاهرة برقم عكسها ولا يُعاد رقمها. " +
                  $"دفع مقدم محفوظ {Money(_advanceHeld)} جنيه."
                : $"إيصالات مسجلة {rows.Count} بإجمالي " +
                  $"{Money(receipts.Sum(r => r.Amount))} جنيه " +
                  $"(منها معكوسة {receipts.Count(r => r.IsReversed)}" +
                  " تبقى ظاهرة برقم عكسها ولا يُعاد رقمها أبدًا)." +
                  (_demo ? " كلها إيصالات تجريبية موسومة." : "");
            if (rows.Count > 0)
            {
                ReceiptsGrid.SelectedIndex = rows.Count - 1;
                ShowReceiptPreview(rows[rows.Count - 1].Receipt);
            }
            else
            {
                ReceiptPreviewBox.Text =
                    "لا إيصال محدد — لا إيصالات مسجلة لعرض نصها.";
            }
        }

        private string CollectionRateText()
        {
            if (_snapshot == null) return "غير معرّفة";
            var sum = _snapshot.Summary;
            decimal allocatedPlan4 = _mirrorClaims
                .Sum(c => c.Allocated);
            var rate = OwnersCollectionRateLogic.Build(
                sum.TotalCharged,
                sum.TotalCollected + allocatedPlan4);
            return rate.RatePercent is { } percent
                ? $"{percent:0.00}%"
                : "غير معرّفة (لا مطالبات)";
        }

        private void RefreshAging(DateTime today)
        {
            // عند تحميل طبقة Plan4 الأعمار من مرآة المطالبات
            // بمتبقيها الحقيقي بعد إيصالات Plan4؛ وإلا من
            // لقطة القائم كما كانت.
            bool merged = _snapshot != null
                && _plan4AssociationId != null;
            var aging = merged
                ? OwnersArrearsAgingBuilder.Build(
                    _mirrorClaims, today)
                : _snapshot?.Arrears
                    ?? _ledger.ArrearsAging(today);
            OwnersCollectionPolicy? policy = _collectionPolicy
                == null
                ? null
                : new OwnersCollectionPolicy(
                    _collectionPolicy.GraceDays,
                    _collectionPolicy.FirstReminderDays,
                    _collectionPolicy.SecondReminderDays,
                    _collectionPolicy.EscalationDays,
                    _collectionPolicy.LegalReferralDays,
                    _collectionPolicy.LateFeePercent,
                    _collectionPolicy.LateFeeCapAmount);
            var assessments = policy == null
                ? new Dictionary<string,
                    OwnersCollectionAssessment>()
                : OwnersCollectionPolicyLogic.Assess(
                        policy,
                        merged ? _mirrorClaims
                            : _snapshot?.Claims
                                ?? _ledger.Claims(),
                        today)
                    .ToDictionary(a => a.UnitId);
            var rows = aging.Rows.Select(row => new AgingRow
            {
                UnitText = row.UnitLabel ?? UnitLabel(row.UnitId),
                NotYetDue = row.Buckets.NotYetDue,
                Days1To30 = row.Buckets.Days1To30,
                Days31To60 = row.Buckets.Days31To60,
                Days61To90 = row.Buckets.Days61To90,
                Over90Days = row.Buckets.Over90Days,
                Total = row.Buckets.Total,
                OverdueTotal = row.Buckets.OverdueTotal,
                OpenClaimCount = row.OpenClaimCount,
                OverdueClaimCount = row.OverdueClaimCount,
                OldestDueText = row.OldestDueDate?
                    .ToString("yyyy-MM-dd",
                        CultureInfo.InvariantCulture) ?? "—",
                MaxDaysOverdue = row.MaxDaysOverdue,
                StageText = assessments.TryGetValue(
                        row.UnitId, out var assessment)
                    ? assessment.Stage.ArabicName()
                        + (assessment.IndicativeLateFee is { } fee
                            ? $" (غرامة عرض {Money(fee)})"
                            : string.Empty)
                    : policy == null
                        ? "لا سياسة تحصيل محفوظة"
                        : "—"
            }).ToList();
            AgingGrid.ItemsSource = rows;
            AgingEmptyText.Visibility = rows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            AgingSummaryText.Text =
                $"بتاريخ {aging.AsOf:yyyy-MM-dd}: إجمالي المتبقي " +
                $"{Money(aging.TotalRemaining)} جنيه، منه متأخر " +
                $"{Money(aging.TotalOverdue)} جنيه في " +
                $"{aging.OverdueClaimCount} مطالبة متأخرة" +
                (aging.OldestDueDate.HasValue
                    ? $", أقدم استحقاق متأخر " +
                      $"{aging.OldestDueDate.Value:yyyy-MM-dd}."
                    : "، ولا استحقاق متأخر.") +
                (_snapshot != null
                    ? $" نسبة التحصيل المدمجة {CollectionRateText()}."
                    : string.Empty) +
                (policy == null
                    ? " لا سياسة إنذار وتصعيد محفوظة بعد — " +
                      "احفظها من أسفل التبويب بقيم لائحة الاتحاد."
                    : $" سياسة تحصيل محفوظة من " +
                      $"{_collectionPolicy!.EffectiveFrom:yyyy-MM-dd}" +
                      $" (سماح {policy.GraceDays} يومًا).") +
                (_mirrorWarnings.Count == 0
                    ? string.Empty
                    : " تحذيرات مرآة: " +
                      string.Join("؛ ", _mirrorWarnings)) +
                " الوحدات بلا متبقٍ لا تظهر في التقرير أصلًا.";
            RefreshInstallments();
        }

        private void RefreshInstallments()
        {
            var todayOnly = DateOnly.FromDateTime(DateTime.Today);
            var rows = _installmentPlans.Select(plan =>
            {
                decimal paid = _installmentPaidByPlanId
                    .GetValueOrDefault(plan.Id);
                var assessment = OwnersInstallmentLogic.Assess(
                    plan.TotalAmount, plan.InstallmentCount,
                    plan.FirstDueDate, plan.IntervalMonths,
                    plan.GraceDays, paid, todayOnly);
                string unitText = _existingUnitIdByPlan4UnitId
                    .TryGetValue(plan.UnitId, out int existingId)
                    ? UnitLabel($"U-{existingId}")
                    : $"وحدة Plan4 {plan.UnitId}";
                return new InstallmentRow
                {
                    Title = plan.Title,
                    UnitText = unitText,
                    TotalText = Money(plan.TotalAmount),
                    ScheduleText =
                        $"{plan.InstallmentCount} قسطًا من " +
                        $"{plan.FirstDueDate:yyyy-MM-dd} كل " +
                        $"{plan.IntervalMonths} شهر",
                    DueToDateText = Money(assessment.DueToDate),
                    PaidText = Money(paid),
                    BehindText = Money(assessment.BehindSchedule),
                    NextDueText = assessment.NextDue == null
                        ? "—"
                        : $"قسط {assessment.NextDue.Number}: " +
                          $"{Money(assessment.NextDue.Amount)} في " +
                          $"{assessment.NextDue.DueDate:yyyy-MM-dd}",
                    StatusText = plan.Status
                            == Plan4OwnersInstallmentPlanStatus
                                .Cancelled
                        ? "ملغي — " + (plan.CancelReason ?? "")
                        : assessment.IsCompleted
                            ? "مكتمل"
                            : assessment.IsInDefault
                                ? "متعثر عن الجدول بعد السماح"
                                : "قائم داخل الجدول"
                };
            }).ToList();
            InstallmentsGrid.ItemsSource = rows;
            InstallmentsEmptyText.Visibility = rows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
        }

    }
}
