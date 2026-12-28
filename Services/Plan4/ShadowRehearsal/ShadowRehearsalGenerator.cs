using SimpleAccountingAppNew.Services.Plan4.Gl;

namespace SimpleAccountingAppNew.Services.Plan4.ShadowRehearsal
{
    /// <summary>شهر مولّد واحد: مستنداته ولقطته التشغيلية المستقلة.</summary>
    public sealed record ShadowRehearsalGeneratedMonth(
        int Year,
        int Month,
        IReadOnlyList<ShadowOperationalMovement> Movements,
        IReadOnlyList<ExtendedShadowDocument> ExtendedDocuments,
        IReadOnlyList<GlJournalEntry> PeriodEndDrafts,
        IReadOnlyDictionary<string, decimal> OperationalSnapshot,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, decimal>>
            LegacyPartyBalancesByAccount,
        IReadOnlyDictionary<string, int> DocumentsByKind,
        decimal Turnover)
    {
        public int Documents =>
            Movements.Count + ExtendedDocuments.Count
            + PeriodEndDrafts.Count;
    }

    /// <summary>بيانات التمرين المولّدة كاملة قبل أي ترحيل ظلي.</summary>
    public sealed record ShadowRehearsalGeneratedData(
        IReadOnlyList<OpeningBalanceLine> OpeningBalances,
        DateOnly OpeningDate,
        IReadOnlyList<ShadowRehearsalGeneratedMonth> Months,
        IReadOnlyList<string> KindsExercised,
        IReadOnlyList<string> KindsTotal,
        decimal TotalTurnover,
        decimal MinLegacyTreasuryBalance);

    /// <summary>
    /// مولّد بيانات وهمية حتمي (بذرة ثابتة = نفس الأرقام
    /// كل تشغيل على أي جهاز) بأحجام مكتب هندسي واقعية،
    /// مع «دفاتر تشغيلية» وهمية مستقلة: كل حدث تجاري
    /// يُسجَّل مرة في الدفاتر التشغيلية بدلالته المباشرة
    /// (رصيد عميل/مورد/خزينة/طرف رقابي) ومرة كمستند
    /// يمر بالجسر الظلي. المطابقة بين المسارين عند
    /// الإقفال هي موضوع التمرين؛ لو غيّر أحد قواعد
    /// التوجيه الافتراضية دون الدفاتر ظهر الفرق فورًا.
    ///
    /// قيود واقعية مفروضة أثناء التوليد: التحصيل لا
    /// يتجاوز مستحق العميل، والسداد لا يتجاوز مستحق
    /// المورد، واسترداد الدفعة لا يتجاوز مقدمتها،
    /// وتسوية العهدة لا تتجاوز عهدتها، وصرف التمريري
    /// لا يتجاوز أمانته، ومصروف صندوق الاتحاد لا يتجاوز
    /// نقديته، والخزينة تُغذَّى بتحويلات عند الحاجة
    /// بدل أن تسقط سالبة صامتًا. لا رقم حقيقي واحد هنا:
    /// كل الأطراف والمشروعات مرمّزة وهميًا (RH-…).
    /// </summary>
    public static class ShadowRehearsalGenerator
    {
        /// <summary>كل أنواع المستندات التي يجب أن يمرّنها التمرين.</summary>
        public static IReadOnlyList<string> AllKinds { get; } =
            Enum.GetNames<ShadowMovementKind>()
                .Concat(Enum.GetNames<ExtendedShadowKind>())
                .Concat(new[]
                {
                    "Depreciation", "InventoryIssue",
                    "EmploymentCostAccrual",
                    "SiteCostRechargeToOwner",
                    "ClientAdvanceApplication",
                    "SupplierAdvanceApplication",
                    "PrepaidAmortization"
                })
                .ToList();

        public static ShadowRehearsalGeneratedData Generate(
            ShadowRehearsalOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            var errors = options.Validate();
            if (errors.Count > 0)
                throw new ArgumentException(
                    string.Join("؛ ", errors), nameof(options));
            return new Builder(options).Build();
        }

        /// <summary>مولّد أعداد حتمي SplitMix64 — لا يعتمد على تنفيذ Random.</summary>
        private sealed class Rng
        {
            private ulong _state;
            public Rng(int seed) =>
                _state = unchecked((ulong)(seed * 2654435761L + 1));

            public ulong Next()
            {
                _state += 0x9E3779B97F4A7C15UL;
                ulong z = _state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }

            public int Int(int minInclusive, int maxExclusive) =>
                maxExclusive <= minInclusive
                    ? minInclusive
                    : minInclusive + (int)(Next()
                        % (ulong)(maxExclusive - minInclusive));

            public bool Chance(int percent) => Int(0, 100) < percent;

            public T Pick<T>(IReadOnlyList<T> items) =>
                items[Int(0, items.Count)];

            /// <summary>مبلغ بالجنيه بقرشين كحد أقصى، أغلبه جنيهات صحيحة.</summary>
            public decimal Money(int minEgp, int maxEgp)
            {
                int piasters = Int(minEgp * 100, maxEgp * 100);
                if (Chance(70)) piasters = piasters / 100 * 100;
                else if (Chance(50)) piasters = piasters / 50 * 50;
                return Math.Max(0.01m, piasters / 100m);
            }
        }

        private sealed class Builder
        {
            private readonly ShadowRehearsalOptions _options;
            private readonly Rng _rng;
            private readonly List<string> _clients;
            private readonly List<string> _projects;
            private readonly List<string> _suppliers;
            private readonly List<string> _employees;
            private readonly List<string> _partners;
            private readonly List<string> _associations;
            private static readonly string[] Funds =
                { "FUND-OP", "FUND-RESERVE", "FUND-DEPOSIT" };
            private static readonly string[] CostCenters =
                { "CC-HQ", "CC-SITES", "CC-DESIGN" };

            // الدفاتر التشغيلية الوهمية: رصيد موقّع لكل حساب.
            private readonly Dictionary<string, decimal> _legacy =
                new(StringComparer.Ordinal);
            // أرصدة الأطراف بدلالتها التجارية (موجب = مستحق/عهدة).
            private readonly Dictionary<string, decimal> _clientDue = new();
            private readonly Dictionary<string, decimal> _supplierDue = new();
            private readonly Dictionary<string, decimal> _supplierAdvance = new();
            private readonly Dictionary<string, decimal> _custody = new();
            private readonly Dictionary<string, decimal> _passThrough = new();
            private readonly Dictionary<string, decimal> _clientAdvance = new();
            private readonly Dictionary<string, decimal> _payrollNetDue = new();
            private readonly Dictionary<string, decimal> _payrollDedDue = new();
            private readonly Dictionary<string, decimal> _employmentDue = new();
            private readonly Dictionary<string, decimal> _partnerCapital = new();
            private readonly Dictionary<string, decimal> _partnerCurrent = new();
            private readonly Dictionary<string, decimal> _inventory = new();
            private readonly Dictionary<string, decimal> _accumDepByCc = new();
            private readonly Dictionary<string, decimal> _ownersReceivable = new();
            private readonly Dictionary<string, decimal> _ownersCash = new();
            private readonly Dictionary<string, decimal> _ownersLiability = new();
            private readonly Dictionary<string, decimal> _salaryBase = new();

            private decimal _minTreasury = decimal.MaxValue;
            private int _seq;

            public Builder(ShadowRehearsalOptions options)
            {
                _options = options;
                _rng = new Rng(options.Seed);
                _clients = Enumerable.Range(1, 72)
                    .Select(i => $"RH-CLIENT-{i:00}").ToList();
                _projects = Enumerable.Range(1, 110)
                    .Select(i => $"RH-PLOT-{i:000}").ToList();
                _suppliers = Enumerable.Range(1, 48)
                    .Select(i => $"RH-SUP-{i:00}").ToList();
                _employees = Enumerable.Range(1, 14)
                    .Select(i => $"RH-EMP-{i:00}").ToList();
                _partners = Enumerable.Range(1, 3)
                    .Select(i => $"RH-PARTNER-{i}").ToList();
                _associations = Enumerable.Range(1, 4)
                    .Select(i => $"RH-UNION-{i}").ToList();
                foreach (var employee in _employees)
                    _salaryBase[employee] = _rng.Money(6_000, 18_000);
            }

            // لكل عميل/مورد مشروع أساسي ثابت: بلا هذا تتفتت
            // أرصدة الطرف على عشرات المشروعات العشوائية ولا
            // تشبه حزمة قطع حقيقية.
            private string ClientProject(string client) =>
                _projects[(int.Parse(client[^2..]) - 1)
                    % _projects.Count];
            private string SupplierProject(string supplier) =>
                _projects[(int.Parse(supplier[^2..]) * 7 - 1)
                    % _projects.Count];

            private int Count(int baseCount) => Math.Max(1,
                (int)Math.Round(baseCount * _options.ScalePercent / 100m));

            private string Ref(string label) =>
                $"RH-{label}-{++_seq:00000}";

            private void Add(string account, decimal signedDelta)
            {
                _legacy[account] =
                    _legacy.GetValueOrDefault(account) + signedDelta;
                if (account is "1101" or "1102" or "1108")
                    _minTreasury = Math.Min(_minTreasury,
                        _legacy.GetValueOrDefault(account));
            }

            private static decimal Get(
                Dictionary<string, decimal> map, string key) =>
                map.GetValueOrDefault(key);

            private static void Bump(
                Dictionary<string, decimal> map, string key, decimal delta) =>
                map[key] = map.GetValueOrDefault(key) + delta;

            public ShadowRehearsalGeneratedData Build()
            {
                var openingDate = new DateOnly(
                    _options.StartYear, _options.StartMonth, 1)
                    .AddDays(-1);
                var opening = BuildOpening(openingDate);
                var months = new List<ShadowRehearsalGeneratedMonth>();
                var kinds = new HashSet<string>(StringComparer.Ordinal);
                decimal turnover = 0m;
                var cursor = new DateOnly(
                    _options.StartYear, _options.StartMonth, 1);
                for (int i = 0; i < _options.Months; i++)
                {
                    var month = BuildMonth(
                        cursor.Year, cursor.Month,
                        isFirst: i == 0,
                        isLast: i == _options.Months - 1);
                    months.Add(month);
                    turnover += month.Turnover;
                    foreach (var kind in month.DocumentsByKind.Keys)
                        kinds.Add(kind);
                    cursor = cursor.AddMonths(1);
                }
                return new ShadowRehearsalGeneratedData(
                    opening, openingDate, months,
                    kinds.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                    AllKinds, turnover,
                    _minTreasury == decimal.MaxValue ? 0m : _minTreasury);
            }

            // ---------- الأرصدة الافتتاحية الوهمية ----------

            private List<OpeningBalanceLine> BuildOpening(DateOnly date)
            {
                var lines = new List<OpeningBalanceLine>();
                void Line(string account, decimal signed,
                    GlDimensions? dims = null)
                {
                    if (signed == 0m) return;
                    lines.Add(new OpeningBalanceLine(
                        account, signed,
                        "REHEARSAL-OPENING-" + account, dims));
                    Add(account, signed);
                }

                Line("1101", 120_000m);
                Line("1102", 900_000m);
                Line("1108", 25_000m);
                Line("1105", 65_000m,
                    new GlDimensions(CostCenterRef: "CC-HQ"));
                Line("1201", 650_000m);
                Line("2104", -96_000m);
                Line("3103", 90_000m);

                foreach (var client in _clients)
                {
                    if (!_rng.Chance(62)) continue;
                    decimal due = _rng.Money(1_500, 22_000);
                    _clientDue[client] = due;
                    Line("1103", due, new GlDimensions(
                        ClientRef: client,
                        ProjectRef: ClientProject(client)));
                }
                foreach (var supplier in _suppliers)
                {
                    if (_rng.Chance(58))
                    {
                        decimal due = _rng.Money(2_000, 30_000);
                        _supplierDue[supplier] = due;
                        Line("2101", -due, new GlDimensions(
                            SupplierRef: supplier,
                            ProjectRef: SupplierProject(supplier)));
                    }
                    if (_rng.Chance(22))
                    {
                        decimal advance = _rng.Money(3_000, 35_000);
                        _supplierAdvance[supplier] = advance;
                        Line("1107", advance, new GlDimensions(
                            SupplierRef: supplier,
                            ProjectRef: SupplierProject(supplier)));
                    }
                }
                foreach (var employee in _employees)
                {
                    if (_rng.Chance(45))
                    {
                        decimal custody = _rng.Money(1_000, 9_000);
                        _custody[employee] = custody;
                        Line("1104", custody,
                            new GlDimensions(EmployeeRef: employee));
                    }
                    decimal net = Math.Round(
                        _salaryBase[employee] * 0.85m, 2);
                    decimal ded = _salaryBase[employee] - net;
                    _payrollNetDue[employee] = net;
                    _payrollDedDue[employee] = ded;
                    Line("2103", -net,
                        new GlDimensions(EmployeeRef: employee));
                    Line("2107", -ded,
                        new GlDimensions(EmployeeRef: employee));
                    decimal employment = Math.Round(
                        _salaryBase[employee] * 0.18m, 2);
                    _employmentDue[employee] = employment;
                    Line("2108", -employment,
                        new GlDimensions(EmployeeRef: employee));
                }
                foreach (var project in _projects)
                {
                    if (!_rng.Chance(38)) continue;
                    decimal stock = _rng.Money(1_500, 14_000);
                    _inventory[project] = stock;
                    Line("1106", stock,
                        new GlDimensions(ProjectRef: project));
                }
                foreach (var cc in CostCenters)
                {
                    decimal accum = cc == "CC-HQ" ? 180_000m
                        : cc == "CC-SITES" ? 95_000m : 45_000m;
                    _accumDepByCc[cc] = accum;
                    Line("1202", -accum,
                        new GlDimensions(CostCenterRef: cc));
                }
                foreach (var partner in _partners)
                {
                    decimal capital = partner.EndsWith("1")
                        ? 300_000m : 150_000m;
                    _partnerCapital[partner] = capital;
                    Line("3104", -capital,
                        new GlDimensions(PartnerRef: partner));
                    decimal current = _rng.Money(40_000, 120_000);
                    _partnerCurrent[partner] = current;
                    Line("3105", -current,
                        new GlDimensions(PartnerRef: partner));
                }
                foreach (var assoc in _associations)
                foreach (var fund in Funds)
                {
                    string key = assoc + "|" + fund;
                    decimal receivable = fund == "FUND-OP"
                        ? _rng.Money(8_000, 30_000)
                        : _rng.Money(1_000, 9_000);
                    decimal cash = fund == "FUND-OP"
                        ? _rng.Money(15_000, 45_000)
                        : _rng.Money(10_000, 60_000);
                    _ownersReceivable[key] = receivable;
                    _ownersCash[key] = cash;
                    _ownersLiability[key] = receivable + cash;
                    var dims = new GlDimensions(
                        AssociationRef: assoc, FundRef: fund);
                    Line("1110", receivable, dims);
                    Line("1111", cash, dims);
                    Line("2105", -(receivable + cash), dims);
                }
                foreach (var client in _clients)
                {
                    if (!_rng.Chance(30)) continue;
                    decimal advance = _rng.Money(3_000, 30_000);
                    _clientAdvance[client] = advance;
                    Line("2102", -advance, new GlDimensions(
                        ClientRef: client,
                        ProjectRef: ClientProject(client)));
                    if (_rng.Chance(40))
                    {
                        decimal pass = _rng.Money(2_000, 25_000);
                        _passThrough[client] = pass;
                        Line("2106", -pass, new GlDimensions(
                            ClientRef: client,
                            ProjectRef: ClientProject(client)));
                    }
                }

                // الأرباح المرحّلة هي موازِن الافتتاح الوحيد
                // المصرّح؛ مجموع كل ما سبق يُعكَس فيها فيصفر
                // الميزان الافتتاحي تمامًا.
                decimal retained = -lines.Sum(l => l.SignedAmount);
                lines.Add(new OpeningBalanceLine(
                    "3102", retained, "REHEARSAL-OPENING-3102"));
                Add("3102", retained);
                _ = date;
                return lines;
            }

            // ---------- شهر واحد ----------

            private sealed class MonthBag
            {
                public List<ShadowOperationalMovement> Movements = new();
                public List<ExtendedShadowDocument> Extended = new();
                public List<GlJournalEntry> PeriodEnd = new();
                public Dictionary<string, int> ByKind = new();
                public decimal Turnover;
                public void Count(string kind, decimal amount)
                {
                    ByKind[kind] = ByKind.GetValueOrDefault(kind) + 1;
                    Turnover += amount;
                }
            }

            private ShadowRehearsalGeneratedMonth BuildMonth(
                int year, int month, bool isFirst, bool isLast)
            {
                var bag = new MonthBag();
                decimal monthSiteCost = 0m;
                int days = DateTime.DaysInMonth(year, month);
                DateOnly Day(int preferred = 0) => new DateOnly(
                    year, month,
                    preferred > 0
                        ? Math.Min(preferred, days)
                        : _rng.Int(1, days + 1));

                string CashAccount(ShadowCashChannel channel) =>
                    channel switch
                    {
                        ShadowCashChannel.Bank => "1102",
                        ShadowCashChannel.Wallet => "1108",
                        _ => "1101"
                    };

                ShadowCashChannel PickChannel(bool smallOnly = false)
                {
                    int roll = _rng.Int(0, 100);
                    if (smallOnly && roll < 18)
                        return ShadowCashChannel.Wallet;
                    return roll < 48 ? ShadowCashChannel.Bank
                        : roll < 92 ? ShadowCashChannel.Cash
                        : ShadowCashChannel.Wallet;
                }

                // تغذية القناة بتحويل حقيقي قبل الصرف منها:
                // الخزينة لا تسقط سالبة في الدفاتر الوهمية.
                ShadowCashChannel EnsureCash(
                    ShadowCashChannel channel, decimal amount,
                    DateOnly date)
                {
                    if (Get(_legacy, CashAccount(channel)) >= amount)
                        return channel;
                    foreach (var other in new[]
                             {
                                 ShadowCashChannel.Bank,
                                 ShadowCashChannel.Cash,
                                 ShadowCashChannel.Wallet
                             })
                    {
                        if (other == channel) continue;
                        decimal available =
                            Get(_legacy, CashAccount(other));
                        if (available < amount) continue;
                        decimal transfer = Math.Min(available,
                            Math.Ceiling((amount
                                - Get(_legacy, CashAccount(channel))
                                + 5_000m) / 5_000m) * 5_000m);
                        Add(CashAccount(channel), transfer);
                        Add(CashAccount(other), -transfer);
                        EmitMovement(bag, new ShadowOperationalMovement(
                            Ref("TRF"), date,
                            ShadowMovementKind.TreasuryTransfer,
                            transfer, Channel: other,
                            DestinationChannel: channel));
                        return channel;
                    }
                    // لا قناة تكفي: اصرف من الأغنى وسيظهر
                    // الرصيد السالب في التقرير لا مخفيًا.
                    return new[]
                        {
                            ShadowCashChannel.Bank,
                            ShadowCashChannel.Cash,
                            ShadowCashChannel.Wallet
                        }
                        .OrderByDescending(c =>
                            Get(_legacy, CashAccount(c))).First();
                }

                void CashIn(string counterAccount, decimal amount,
                    ShadowCashChannel channel,
                    GlDimensions? dims = null)
                {
                    Add(CashAccount(channel), amount);
                    Add(counterAccount, -amount);
                    _ = dims;
                }

                void CashOut(string debitAccount, decimal amount,
                    ShadowCashChannel channel)
                {
                    Add(debitAccount, amount);
                    Add(CashAccount(channel), -amount);
                }

                // --- أتعاب عملاء وتحصيل ومقدمات ومسترد ---
                for (int i = 0; i < Count(65); i++)
                {
                    string client = _rng.Pick(_clients);
                    decimal amount = _rng.Money(3_000, 18_000);
                    string counter = _rng.Pick(
                        new[] { "4101", "4102", "4103" });
                    Bump(_clientDue, client, amount);
                    Add("1103", amount);
                    Add(counter, -amount);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("FEE"), Day(),
                        ShadowMovementKind.ClientFeeAccrual, amount,
                        ClientRef: client,
                        ProjectRef: ClientProject(client),
                        CounterAccountCode: counter));
                }
                for (int i = 0; i < Count(70); i++)
                {
                    string? client = PickWithBalance(_clientDue, 1_000m);
                    if (client is null) continue;
                    decimal amount = Math.Min(
                        _rng.Money(3_000, 45_000), Get(_clientDue, client));
                    var channel = PickChannel();
                    Bump(_clientDue, client, -amount);
                    Add(CashAccount(channel), amount);
                    Add("1103", -amount);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("RCPT"), Day(),
                        ShadowMovementKind.ClientReceipt, amount,
                        ClientRef: client,
                        ProjectRef: ClientProject(client),
                        Channel: channel));
                }
                for (int i = 0; i < Count(16); i++)
                {
                    string client = _rng.Pick(_clients);
                    decimal amount = _rng.Money(8_000, 60_000);
                    var channel = PickChannel();
                    Bump(_clientAdvance, client, amount);
                    CashIn("2102", amount, channel);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("CADV"), Day(),
                        ShadowMovementKind.ClientAdvance, amount,
                        ClientRef: client,
                        ProjectRef: ClientProject(client),
                        Channel: channel));
                }
                for (int i = 0; i < Count(20); i++)
                {
                    string client = _rng.Pick(_clients);
                    decimal amount = _rng.Money(300, 10_000);
                    var channel = EnsureCash(
                        PickChannel(smallOnly: true), amount, Day());
                    Bump(_clientDue, client, amount);
                    Add("1103", amount);
                    Add(CashAccount(channel), -amount);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("RECOV"), Day(),
                        ShadowMovementKind.ClientRecoverableExpense,
                        amount, ClientRef: client,
                        ProjectRef: ClientProject(client),
                        Channel: channel));
                }

                // --- موردون ومقاولون ومستخلصات ---
                for (int i = 0; i < Count(60); i++)
                {
                    string supplier = _rng.Pick(_suppliers);
                    decimal amount = _rng.Money(800, 25_000);
                    string counter = _rng.Chance(85) ? "5104" : "5105";
                    Bump(_supplierDue, supplier, amount);
                    if (counter == "5104") monthSiteCost += amount;
                    Add(counter, amount);
                    Add("2101", -amount);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("SINV"), Day(),
                        ShadowMovementKind.SupplierInvoice, amount,
                        SupplierRef: supplier,
                        ProjectRef: SupplierProject(supplier),
                        CounterAccountCode: counter));
                }
                for (int i = 0; i < Count(60); i++)
                {
                    string? supplier =
                        PickWithBalance(_supplierDue, 1_000m);
                    if (supplier is null) continue;
                    decimal amount = Math.Min(
                        _rng.Money(1_500, 45_000),
                        Get(_supplierDue, supplier));
                    var channel = EnsureCash(PickChannel(), amount, Day());
                    Bump(_supplierDue, supplier, -amount);
                    Add("2101", amount);
                    Add(CashAccount(channel), -amount);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("SPAY"), Day(),
                        ShadowMovementKind.SupplierPayment, amount,
                        SupplierRef: supplier,
                        ProjectRef: SupplierProject(supplier),
                        Channel: channel));
                }
                for (int i = 0; i < Count(8); i++)
                {
                    string supplier = _rng.Pick(_suppliers);
                    decimal amount = _rng.Money(3_000, 30_000);
                    var channel = EnsureCash(PickChannel(), amount, Day());
                    Bump(_supplierAdvance, supplier, amount);
                    CashOut("1107", amount, channel);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("SADV"), Day(),
                        ShadowMovementKind.SupplierAdvance, amount,
                        SupplierRef: supplier,
                        ProjectRef: SupplierProject(supplier),
                        Channel: channel));
                }
                for (int i = 0; i < Count(8); i++)
                {
                    string supplier = _suppliers[_rng.Int(0, 18)];
                    decimal gross = _rng.Money(20_000, 140_000);
                    decimal retention = Math.Round(
                        gross * (_rng.Chance(50) ? 0.05m : 0.10m), 2);
                    decimal deductions = Math.Round(
                        gross * _rng.Int(100, 301) / 10_000m, 2);
                    decimal recovery = _rng.Chance(45)
                        ? Math.Min(Get(_supplierAdvance, supplier),
                            Math.Round(gross * 0.10m, 2))
                        : 0m;
                    decimal net = gross - retention - deductions
                        - recovery;
                    monthSiteCost += gross;
                    Bump(_supplierDue, supplier, net + retention);
                    Bump(_supplierAdvance, supplier, -recovery);
                    Add("5104", gross);
                    Add("2101", -(net + retention));
                    Add("2104", -deductions);
                    Add("1107", -recovery);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("EXT"), Day(),
                        ShadowMovementKind.ContractorExtract, gross,
                        SupplierRef: supplier,
                        ProjectRef: SupplierProject(supplier),
                        RetentionAmount: retention,
                        DeductionAmount: deductions,
                        NetPayable: net,
                        AdvanceRecoveryAmount: recovery));
                }

                // --- مصروفات وخزينة ---
                // إيجار شهري ثابت من البنك.
                {
                    var channel = EnsureCash(
                        ShadowCashChannel.Bank, 18_000m, Day(3));
                    CashOut("5102", 18_000m, channel);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("RENT"), Day(3),
                        ShadowMovementKind.ExpensePayment, 18_000m,
                        CostCenterRef: "CC-HQ", Channel: channel,
                        CounterAccountCode: "5102"));
                }
                for (int i = 0; i < Count(75); i++)
                {
                    string counter = _rng.Pick(new[]
                        { "5103", "5107", "5107", "5105", "5111" });
                    decimal amount = counter == "5111"
                        ? _rng.Money(100, 3_000)
                        : _rng.Money(150, 7_000);
                    var channel = EnsureCash(
                        PickChannel(smallOnly: amount < 5_000m),
                        amount, Day());
                    CashOut(counter, amount, channel);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("EXP"), Day(),
                        ShadowMovementKind.ExpensePayment, amount,
                        ProjectRef: counter == "5105"
                            ? _rng.Pick(_projects) : null,
                        CostCenterRef: counter == "5105"
                            ? null : _rng.Pick(CostCenters),
                        Channel: channel,
                        CounterAccountCode: counter));
                }
                for (int i = 0; i < Count(10); i++)
                {
                    decimal amount = _rng.Money(500, 20_000);
                    var channel = PickChannel();
                    CashIn("4104", amount, channel);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("TRCPT"), Day(),
                        ShadowMovementKind.TreasuryReceipt, amount,
                        Channel: channel,
                        CounterAccountCode: "4104"));
                }
                for (int i = 0; i < Count(14); i++)
                {
                    // سداد ضرائب مستحقة أو مصروف مقدم أو أخرى.
                    string counter = _rng.Pick(
                        new[] { "2104", "1105", "5107" });
                    decimal cap = counter == "2104"
                        ? Math.Max(0m, -Get(_legacy, "2104"))
                        : decimal.MaxValue;
                    if (cap < 500m) counter = "5107";
                    decimal amount = Math.Min(
                        _rng.Money(500, 18_000),
                        counter == "2104" ? cap : decimal.MaxValue);
                    var channel = EnsureCash(PickChannel(), amount, Day());
                    CashOut(counter, amount, channel);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("TPAY"), Day(),
                        ShadowMovementKind.TreasuryPayment, amount,
                        CostCenterRef: counter == "2104"
                            ? null : _rng.Pick(CostCenters),
                        Channel: channel,
                        CounterAccountCode: counter));
                }
                for (int i = 0; i < Count(14); i++)
                {
                    var from = PickChannel();
                    var to = from == ShadowCashChannel.Bank
                        ? ShadowCashChannel.Cash
                        : ShadowCashChannel.Bank;
                    decimal amount = _rng.Money(5_000, 60_000);
                    if (Get(_legacy, CashAccount(from)) < amount)
                        continue;
                    Add(CashAccount(to), amount);
                    Add(CashAccount(from), -amount);
                    EmitMovement(bag, new ShadowOperationalMovement(
                        Ref("TRF"), Day(),
                        ShadowMovementKind.TreasuryTransfer, amount,
                        Channel: from, DestinationChannel: to));
                }

                // --- تمريري وعهد ---
                for (int i = 0; i < Count(14); i++)
                {
                    string client = _rng.Pick(_clients);
                    decimal amount = _rng.Money(2_000, 40_000);
                    var channel = PickChannel();
                    Bump(_passThrough, client, amount);
                    CashIn("2106", amount, channel);
                    EmitExtended(bag, new ExtendedShadowDocument(
                        ExtendedShadowKind.PassThroughReceipt,
                        Ref("PASS-IN"), Day(), amount, channel,
                        new GlDimensions(ClientRef: client,
                            ProjectRef: ClientProject(client))));
                }
                for (int i = 0; i < Count(12); i++)
                {
                    string? client =
                        PickWithBalance(_passThrough, 500m);
                    if (client is null) continue;
                    decimal amount = Math.Min(
                        _rng.Money(1_000, 35_000),
                        Get(_passThrough, client));
                    var channel = EnsureCash(PickChannel(), amount, Day());
                    Bump(_passThrough, client, -amount);
                    Add("2106", amount);
                    Add(CashAccount(channel), -amount);
                    EmitExtended(bag, new ExtendedShadowDocument(
                        ExtendedShadowKind.PassThroughPayment,
                        Ref("PASS-OUT"), Day(), amount, channel,
                        new GlDimensions(ClientRef: client,
                            ProjectRef: ClientProject(client))));
                }
                for (int i = 0; i < Count(18); i++)
                {
                    string employee = _rng.Pick(_employees);
                    decimal amount = _rng.Money(1_000, 15_000);
                    var channel = EnsureCash(
                        PickChannel(smallOnly: true), amount, Day());
                    Bump(_custody, employee, amount);
                    Add("1104", amount);
                    Add(CashAccount(channel), -amount);
                    EmitExtended(bag, new ExtendedShadowDocument(
                        ExtendedShadowKind.CustodyIssue,
                        Ref("CUST-ISSUE"), Day(), amount, channel,
                        new GlDimensions(EmployeeRef: employee)));
                }
                for (int i = 0; i < Count(15); i++)
                {
                    string? employee =
                        PickWithBalance(_custody, 300m);
                    if (employee is null) continue;
                    decimal amount = Math.Min(
                        _rng.Money(300, 12_000), Get(_custody, employee));
                    Bump(_custody, employee, -amount);
                    Add("5107", amount);
                    Add("1104", -amount);
                    EmitExtended(bag, new ExtendedShadowDocument(
                        ExtendedShadowKind.CustodySettlement,
                        Ref("CUST-SETTLE"), Day(), amount,
                        Dimensions: new GlDimensions(
                            EmployeeRef: employee,
                            CostCenterRef: _rng.Pick(CostCenters)),
                        CounterAccountCode: "5107"));
                }
                for (int i = 0; i < Count(6); i++)
                {
                    string? employee =
                        PickWithBalance(_custody, 300m);
                    if (employee is null) continue;
                    decimal amount = Math.Min(
                        _rng.Money(300, 8_000), Get(_custody, employee));
                    var channel = PickChannel(smallOnly: true);
                    Bump(_custody, employee, -amount);
                    Add(CashAccount(channel), amount);
                    Add("1104", -amount);
                    EmitExtended(bag, new ExtendedShadowDocument(
                        ExtendedShadowKind.CustodyReturn,
                        Ref("CUST-RETURN"), Day(), amount, channel,
                        new GlDimensions(EmployeeRef: employee)));
                }

                // --- رواتب: سداد المستحق السابق ثم استحقاق الشهر ---
                foreach (var employee in _employees)
                {
                    decimal net = Get(_payrollNetDue, employee);
                    if (net > 0m)
                    {
                        var channel = EnsureCash(
                            ShadowCashChannel.Bank, net, Day(5));
                        _payrollNetDue[employee] = 0m;
                        Add("2103", net);
                        Add(CashAccount(channel), -net);
                        EmitExtended(bag, new ExtendedShadowDocument(
                            ExtendedShadowKind.PayrollPayment,
                            Ref("PAY-NET"), Day(5), net, channel,
                            new GlDimensions(EmployeeRef: employee)));
                    }
                    decimal ded = Get(_payrollDedDue, employee);
                    if (ded > 0m)
                    {
                        var channel = EnsureCash(
                            ShadowCashChannel.Bank, ded, Day(15));
                        _payrollDedDue[employee] = 0m;
                        Add("2107", ded);
                        Add(CashAccount(channel), -ded);
                        EmitExtended(bag, new ExtendedShadowDocument(
                            ExtendedShadowKind.PayrollPayment,
                            Ref("PAY-DED"), Day(15), ded, channel,
                            new GlDimensions(EmployeeRef: employee),
                            CounterAccountCode: "2107"));
                    }
                    decimal employment =
                        Get(_employmentDue, employee);
                    if (employment > 0m)
                    {
                        var channel = EnsureCash(
                            ShadowCashChannel.Bank, employment, Day(15));
                        _employmentDue[employee] = 0m;
                        Add("2108", employment);
                        Add(CashAccount(channel), -employment);
                        EmitExtended(bag, new ExtendedShadowDocument(
                            ExtendedShadowKind.PayrollPayment,
                            Ref("PAY-EMPLOYER"), Day(15), employment,
                            channel,
                            new GlDimensions(EmployeeRef: employee),
                            CounterAccountCode: "2108"));
                    }
                }
                decimal employmentAccrualTotal = 0m;
                var employmentLines = new List<GlJournalLine>();
                foreach (var employee in _employees)
                {
                    decimal gross = Math.Round(
                        _salaryBase[employee]
                        * (100 + _rng.Int(-3, 4)) / 100m, 2);
                    decimal ded = Math.Round(
                        gross * _rng.Int(12, 19) / 100m, 2);
                    decimal net = gross - ded;
                    _payrollNetDue[employee] = net;
                    _payrollDedDue[employee] = ded;
                    Add("5101", gross);
                    Add("2103", -net);
                    Add("2107", -ded);
                    EmitExtended(bag, new ExtendedShadowDocument(
                        ExtendedShadowKind.PayrollAccrual,
                        Ref("PAY-ACCRUAL"), Day(28), gross,
                        Dimensions: new GlDimensions(
                            EmployeeRef: employee,
                            CostCenterRef: _rng.Pick(CostCenters)),
                        PayrollNet: net, PayrollDeductions: ded));
                    decimal employment = Math.Round(gross * 0.18m, 2);
                    _employmentDue[employee] = employment;
                    employmentAccrualTotal += employment;
                    employmentLines.Add(GlJournalLine.CreditLine(
                        "2108", employment,
                        new GlDimensions(EmployeeRef: employee)));
                    Add("2108", -employment);
                }
                Add("5101", employmentAccrualTotal);
                employmentLines.Insert(0, GlJournalLine.DebitLine(
                    "5101", employmentAccrualTotal,
                    new GlDimensions(CostCenterRef: "CC-HQ")));
                bag.PeriodEnd.Add(GlJournalEntry.CreateFromSubledger(
                    Ref("EMPLOYER-COST"), Day(28),
                    "تمرين: استحقاق تكاليف توظيف وهمية",
                    GlSubledgerModule.Payroll,
                    "REHEARSAL-PAYROLL", employmentLines));
                bag.Count("EmploymentCostAccrual",
                    employmentAccrualTotal);

                // --- شركاء ---
                if (isFirst)
                {
                    string partner = _partners[0];
                    decimal amount = 100_000m;
                    Bump(_partnerCapital, partner, amount);
                    CashIn("3104", amount, ShadowCashChannel.Bank);
                    EmitExtended(bag, new ExtendedShadowDocument(
                        ExtendedShadowKind.PartnerContribution,
                        Ref("PARTNER-IN"), Day(10), amount,
                        ShadowCashChannel.Bank,
                        new GlDimensions(PartnerRef: partner)));
                }
                foreach (var partner in _partners)
                for (int i = 0; i < 2; i++)
                {
                    decimal amount = _rng.Money(3_000, 15_000);
                    var channel = EnsureCash(
                        PickChannel(smallOnly: true), amount, Day());
                    Bump(_partnerCurrent, partner, -amount);
                    Add("3105", amount);
                    Add(CashAccount(channel), -amount);
                    EmitExtended(bag, new ExtendedShadowDocument(
                        ExtendedShadowKind.PartnerDrawings,
                        Ref("PARTNER-DRAW"), Day(), amount, channel,
                        new GlDimensions(PartnerRef: partner)));
                }
                if (isLast)
                foreach (var partner in _partners)
                {
                    decimal share = partner.EndsWith("1")
                        ? 60_000m : 30_000m;
                    Bump(_partnerCurrent, partner, share);
                    Add("3106", share);
                    Add("3105", -share);
                    EmitExtended(bag, new ExtendedShadowDocument(
                        ExtendedShadowKind.PartnerProfitShare,
                        Ref("PARTNER-SHARE"), Day(27), share,
                        Dimensions: new GlDimensions(
                            PartnerRef: partner)));
                }

                // --- اتحاد ملاك ---
                foreach (var assoc in _associations)
                {
                    for (int i = 0; i < Count(14); i++)
                    {
                        string fund = _rng.Chance(78)
                            ? "FUND-OP" : _rng.Pick(Funds);
                        string key = assoc + "|" + fund;
                        decimal amount = _rng.Money(350, 2_400);
                        Bump(_ownersReceivable, key, amount);
                        Bump(_ownersLiability, key, amount);
                        Add("1110", amount);
                        Add("2105", -amount);
                        EmitExtended(bag, new ExtendedShadowDocument(
                            ExtendedShadowKind.OwnersUnionCharge,
                            Ref("UNION-CHARGE"), Day(), amount,
                            Dimensions: new GlDimensions(
                                AssociationRef: assoc, FundRef: fund)));
                    }
                    for (int i = 0; i < Count(11); i++)
                    {
                        string fund = _rng.Chance(78)
                            ? "FUND-OP" : _rng.Pick(Funds);
                        string key = assoc + "|" + fund;
                        decimal due = Get(_ownersReceivable, key);
                        if (due < 200m) continue;
                        decimal amount = Math.Min(
                            _rng.Money(350, 3_000), due);
                        Bump(_ownersReceivable, key, -amount);
                        Bump(_ownersCash, key, amount);
                        Add("1111", amount);
                        Add("1110", -amount);
                        EmitExtended(bag, new ExtendedShadowDocument(
                            ExtendedShadowKind.OwnersUnionReceipt,
                            Ref("UNION-RCPT"), Day(), amount,
                            Dimensions: new GlDimensions(
                                AssociationRef: assoc, FundRef: fund)));
                    }
                    for (int i = 0; i < Count(5); i++)
                    {
                        string key = assoc + "|FUND-OP";
                        decimal cash = Get(_ownersCash, key);
                        if (cash < 1_000m) continue;
                        decimal amount = Math.Min(
                            _rng.Money(800, 9_000), cash);
                        Bump(_ownersCash, key, -amount);
                        Bump(_ownersLiability, key, -amount);
                        Add("2105", amount);
                        Add("1111", -amount);
                        EmitExtended(bag, new ExtendedShadowDocument(
                            ExtendedShadowKind.OwnersUnionExpense,
                            Ref("UNION-EXP"), Day(), amount,
                            Dimensions: new GlDimensions(
                                AssociationRef: assoc,
                                FundRef: "FUND-OP")));
                    }
                    {
                        string key = assoc + "|FUND-OP";
                        decimal fee = _rng.Money(6_000, 12_000);
                        fee = Math.Min(fee,
                            Get(_ownersLiability, key));
                        if (fee > 0m)
                        {
                            Bump(_ownersLiability, key, -fee);
                            Add("2105", fee);
                            Add("4105", -fee);
                            EmitExtended(bag,
                                new ExtendedShadowDocument(
                                    ExtendedShadowKind
                                        .OwnersManagementFee,
                                    Ref("UNION-FEE"), Day(26), fee,
                                    Dimensions: new GlDimensions(
                                        AssociationRef: assoc,
                                        FundRef: "FUND-OP")));
                        }
                    }
                }

                // --- إقفاليات: إهلاك وصرف مخزون ---
                foreach (var cc in CostCenters)
                {
                    decimal depreciation = cc == "CC-HQ" ? 6_500m
                        : cc == "CC-SITES" ? 4_000m : 2_000m;
                    Bump(_accumDepByCc, cc, depreciation);
                    Add("5106", depreciation);
                    Add("1202", -depreciation);
                    bag.PeriodEnd.Add(GlJournalEntry.CreateFromSubledger(
                        Ref("DEPRECIATION"), Day(28),
                        "تمرين: إهلاك شهري وهمي",
                        GlSubledgerModule.FixedAssets,
                        "REHEARSAL-DEPRECIATION",
                        new[]
                        {
                            GlJournalLine.DebitLine("5106",
                                depreciation, new GlDimensions(
                                    CostCenterRef: cc)),
                            GlJournalLine.CreditLine("1202",
                                depreciation, new GlDimensions(
                                    CostCenterRef: cc))
                        }));
                    bag.Count("Depreciation", depreciation);
                }
                for (int i = 0; i < Count(24); i++)
                {
                    string? project =
                        PickWithBalance(_inventory, 500m);
                    if (project is null) break;
                    decimal amount = Math.Min(
                        _rng.Money(800, 9_000), Get(_inventory, project));
                    Bump(_inventory, project, -amount);
                    monthSiteCost += amount;
                    Add("5104", amount);
                    Add("1106", -amount);
                    bag.PeriodEnd.Add(GlJournalEntry.CreateFromSubledger(
                        Ref("INVENTORY-ISSUE"), Day(),
                        "تمرين: صرف مواد موقع وهمية",
                        GlSubledgerModule.Inventory,
                        "REHEARSAL-INVENTORY",
                        new[]
                        {
                            GlJournalLine.DebitLine("5104", amount,
                                new GlDimensions(
                                    ProjectRef: project)),
                            GlJournalLine.CreditLine("1106", amount,
                                new GlDimensions(
                                    ProjectRef: project))
                        }));
                    bag.Count("InventoryIssue", amount);
                }

                // --- إعادة تحميل تكلفة المواقع على الملاك ---
                // تكلفة مشروع المالك مالُه لا مصروف مكتب:
                // بلا هذا الحدث (غير الموجود في أنواع الجسر
                // أصلًا) تظهر قائمة الدخل بخسارة هيكلية لأن
                // 5104 يقابل أتعابًا فقط. افتراض تمرين مصرّح:
                // 90% من تكلفة الشهر تُحمَّل على الملاك
                // مستحقًا، و10% تكلفة مكتب. القرار الحقيقي
                // (أصيل/وكيل، إجمالي/صافي) مهمة 3 موقّعة.
                {
                    decimal rechargeTotal = Math.Round(
                        monthSiteCost * 0.90m, 2);
                    int chunks = Count(20);
                    decimal allocated = 0m;
                    for (int i = 0; i < chunks
                         && rechargeTotal > allocated; i++)
                    {
                        string client = _rng.Pick(_clients);
                        decimal amount = i == chunks - 1
                            ? rechargeTotal - allocated
                            : Math.Min(rechargeTotal - allocated,
                                Math.Round(rechargeTotal
                                    * _rng.Int(2, 9) / 100m, 2));
                        if (amount <= 0m) continue;
                        allocated += amount;
                        Bump(_clientDue, client, amount);
                        Add("1103", amount);
                        Add("5104", -amount);
                        var dims = new GlDimensions(
                            ClientRef: client,
                            ProjectRef: ClientProject(client));
                        bag.PeriodEnd.Add(
                            GlJournalEntry.CreateFromSubledger(
                                Ref("SITE-RECHARGE"), Day(27),
                                "تمرين: إعادة تحميل تكلفة موقع على المالك وهمية",
                                GlSubledgerModule.Customers,
                                "REHEARSAL-SITE-COST",
                                new[]
                                {
                                    GlJournalLine.DebitLine(
                                        "1103", amount, dims),
                                    GlJournalLine.CreditLine(
                                        "5104", amount, dims)
                                }));
                        bag.Count("SiteCostRechargeToOwner", amount);
                    }
                }

                // --- تطبيق مقدمات وإطفاء مقدم مصروفات ---
                // بلا هذه الأحداث تتضخم المقدمات بلا تطبيق
                // على المستحقات، وهو ما لا يحدث في مكتب حقيقي.
                for (int i = 0; i < Count(8); i++)
                {
                    string? client =
                        PickWithBalance(_clientAdvance, 1_000m);
                    if (client is null) break;
                    decimal amount = Math.Min(
                        Math.Min(_rng.Money(1_000, 30_000),
                            Get(_clientAdvance, client)),
                        Get(_clientDue, client));
                    if (amount < 100m) continue;
                    string project = ClientProject(client);
                    Bump(_clientAdvance, client, -amount);
                    Bump(_clientDue, client, -amount);
                    Add("2102", amount);
                    Add("1103", -amount);
                    var dims = new GlDimensions(
                        ClientRef: client, ProjectRef: project);
                    bag.PeriodEnd.Add(GlJournalEntry.CreateFromSubledger(
                        Ref("CLIENT-ADV-APPLY"), Day(),
                        "تمرين: تطبيق دفعة مقدمة عميل وهمية",
                        GlSubledgerModule.Customers,
                        "REHEARSAL-ADVANCE",
                        new[]
                        {
                            GlJournalLine.DebitLine("2102", amount, dims),
                            GlJournalLine.CreditLine("1103", amount, dims)
                        }));
                    bag.Count("ClientAdvanceApplication", amount);
                }
                for (int i = 0; i < Count(6); i++)
                {
                    string? supplier =
                        PickWithBalance(_supplierAdvance, 1_000m);
                    if (supplier is null) break;
                    decimal amount = Math.Min(
                        Math.Min(_rng.Money(1_000, 40_000),
                            Get(_supplierAdvance, supplier)),
                        Get(_supplierDue, supplier));
                    if (amount < 100m) continue;
                    string project = SupplierProject(supplier);
                    Bump(_supplierAdvance, supplier, -amount);
                    Bump(_supplierDue, supplier, -amount);
                    Add("2101", amount);
                    Add("1107", -amount);
                    var dims = new GlDimensions(
                        SupplierRef: supplier, ProjectRef: project);
                    bag.PeriodEnd.Add(GlJournalEntry.CreateFromSubledger(
                        Ref("SUPPLIER-ADV-APPLY"), Day(),
                        "تمرين: تطبيق دفعة مقدمة مورد وهمية",
                        GlSubledgerModule.Suppliers,
                        "REHEARSAL-ADVANCE",
                        new[]
                        {
                            GlJournalLine.DebitLine("2101", amount, dims),
                            GlJournalLine.CreditLine("1107", amount, dims)
                        }));
                    bag.Count("SupplierAdvanceApplication", amount);
                }
                {
                    decimal prepaid = Math.Min(5_000m,
                        Math.Max(0m, Get(_legacy, "1105")));
                    if (prepaid > 0m)
                    {
                        Add("5107", prepaid);
                        Add("1105", -prepaid);
                        var dims = new GlDimensions(
                            CostCenterRef: "CC-HQ");
                        bag.PeriodEnd.Add(GlJournalEntry.CreateManual(
                            Ref("PREPAID-AMORT"), Day(28),
                            "تمرين: إطفاء مصروفات مدفوعة مقدمًا وهمية",
                            new[]
                            {
                                GlJournalLine.DebitLine(
                                    "5107", prepaid, dims),
                                GlJournalLine.CreditLine(
                                    "1105", prepaid, dims)
                            }));
                        bag.Count("PrepaidAmortization", prepaid);
                    }
                }

                var snapshot = _legacy
                    .Where(kv => kv.Value != 0m)
                    .ToDictionary(kv => kv.Key, kv => kv.Value,
                        StringComparer.Ordinal);
                return new ShadowRehearsalGeneratedMonth(
                    year, month, bag.Movements, bag.Extended,
                    bag.PeriodEnd, snapshot, PartySnapshot(),
                    bag.ByKind, bag.Turnover);
            }

            private string? PickWithBalance(
                Dictionary<string, decimal> map, decimal minimum)
            {
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    var keys = map.Keys.ToList();
                    if (keys.Count == 0) return null;
                    string key = _rng.Pick(keys);
                    if (Get(map, key) >= minimum) return key;
                }
                return map.Where(kv => kv.Value >= minimum)
                    .Select(kv => kv.Key).FirstOrDefault();
            }

            private void EmitMovement(
                MonthBag bag, ShadowOperationalMovement movement)
            {
                bag.Movements.Add(movement);
                bag.Count(movement.Kind.ToString(), movement.Amount);
            }

            private void EmitExtended(
                MonthBag bag, ExtendedShadowDocument document)
            {
                bag.Extended.Add(document);
                bag.Count(document.Kind.ToString(), document.Amount);
            }

            /// <summary>
            /// أرصدة أطراف كل رقابي بإشارة الميزان (مدين موجب)
            /// كما في الدفاتر التشغيلية الوهمية.
            /// </summary>
            private IReadOnlyDictionary<string,
                IReadOnlyDictionary<string, decimal>> PartySnapshot()
            {
                static Dictionary<string, decimal> Signed(
                    Dictionary<string, decimal> source, decimal sign) =>
                    source.Where(kv => kv.Value != 0m)
                        .ToDictionary(kv => kv.Key,
                            kv => sign * kv.Value,
                            StringComparer.Ordinal);
                return new Dictionary<string,
                    IReadOnlyDictionary<string, decimal>>(
                    StringComparer.Ordinal)
                {
                    ["1103"] = Signed(_clientDue, 1m),
                    ["1104"] = Signed(_custody, 1m),
                    ["1106"] = Signed(_inventory, 1m),
                    ["1110"] = Signed(_ownersReceivable, 1m),
                    ["1111"] = Signed(_ownersCash, 1m),
                    ["1202"] = Signed(_accumDepByCc, -1m),
                    ["2101"] = Signed(_supplierDue, -1m),
                    ["2103"] = Signed(_payrollNetDue, -1m),
                    ["2105"] = Signed(_ownersLiability, -1m),
                    ["2107"] = Signed(_payrollDedDue, -1m),
                    ["2108"] = Signed(_employmentDue, -1m),
                    ["3104"] = Signed(_partnerCapital, -1m),
                    ["3105"] = Signed(_partnerCurrent, -1m)
                };
            }
        }
    }
}
