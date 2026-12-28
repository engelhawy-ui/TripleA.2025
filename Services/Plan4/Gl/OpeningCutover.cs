using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهمة 51: القطع الافتتاحي بأرصدة موثقة موقّعة.
    ///
    /// لا قطع قبل حسمين صريحين: الخزينة السالبة المتداخلة
    /// (حسابات متداخلة أثناء المراجعة لا عجز حقيقي — تُحسم
    /// وتُوثق ولا تُرحَّل كما هي)، وكسور REAL (تقرير فروق
    /// مهمة 45 بلا رفض). كل رصيد افتتاحي بمستند مصدره،
    /// والقيد متوازن عبر وسيط 3107 الذي يجب أن يصفر: فرق
    /// التوازن لا يُبتلع في أرباح مرحّلة إلا بمبلغ معتمد
    /// مصرّح وموقّع، وإلا رفض القطع كله. الرقم مشتق من
    /// تاريخ القطع (OPENING-yyyyMMdd) فإعادة التنفيذ بنفس
    /// المدخلات Idempotent ولا قيد افتتاح ثانٍ.
    /// هذا بناء القيد والحكم فقط؛ ترحيله رسميًا بعد بوابة
    /// التفعيل (مهمة 52) واعتماد الباشمهندس وسند.
    /// </summary>
    /// <summary>رصيد افتتاحي موقّع الإشارة: موجب مدين، سالب دائن.</summary>
    public sealed record OpeningBalanceLine(
        string AccountCode,
        decimal SignedAmount,
        string SourceDocumentRef,
        GlDimensions? Dimensions = null);

    public sealed record OpeningCutoverGates(
        bool TreasuryOverlapResolved,
        bool RealFractionsReportClean,
        bool BalancesDocumented,
        string? SignedBy,
        bool SanadReviewed,
        string? PreparedBy = null)
    {
        public IReadOnlyList<string> Missing
        {
            get
            {
                var missing = new List<string>();
                if (!TreasuryOverlapResolved)
                    missing.Add(
                        "حسم الخزينة السالبة المتداخلة وتوثيقها");
                if (!RealFractionsReportClean)
                    missing.Add(
                        "تقرير فروق كسور REAL بلا رفض (مهمة 45)");
                if (!BalancesDocumented)
                    missing.Add("توثيق كل رصيد افتتاحي بمستنده");
                if (string.IsNullOrWhiteSpace(SignedBy))
                    missing.Add("توقيع صاحب الاعتماد على الأرصدة");
                // فصل واجبات القطع: معدّ الأرصدة لا يوقّع
                // اعتمادها بنفسه متى صُرّح به؛ وترحيل القطع
                // رسميًا يفرض صانعًا ≠ معتمدًا على أي حال
                // (OfficialGlPostingService).
                if (!string.IsNullOrWhiteSpace(PreparedBy)
                    && !string.IsNullOrWhiteSpace(SignedBy)
                    && string.Equals(
                        PreparedBy.Trim(), SignedBy.Trim(),
                        StringComparison.OrdinalIgnoreCase))
                    missing.Add(
                        "فصل واجبات القطع: معدّ الأرصدة هو " +
                        "موقّع اعتمادها");
                if (!SanadReviewed)
                    missing.Add("مراجعة سند للقطع");
                return missing;
            }
        }

        public bool CanCut => Missing.Count == 0;
    }

    public sealed record OpeningCutoverResult(
        IReadOnlyList<GlJournalEntry> Entries,
        string EntryId,
        decimal TotalDebit,
        decimal TotalCredit,
        decimal SuspenseAfter,
        string Fingerprint,
        IReadOnlyList<string> Errors)
    {
        public bool Success =>
            Entries.Count > 0 && Errors.Count == 0;
    }

    public static class OpeningCutover
    {
        public const string SuspenseAccount = "3107";
        public const string RetainedEarningsAccount = "3102";

        public static string EntryIdOf(DateOnly cutoverDate) =>
            "OPENING-" + cutoverDate.ToString(
                "yyyyMMdd", CultureInfo.InvariantCulture);

        /// <summary>
        /// بناء قيد الافتتاح. <paramref name="approvedRetainedPlug"/>
        /// فرق توازن معتمد صراحة يذهب لأرباح مرحّلة 3102؛
        /// غيابه مع فرق غير صفري رفض، ووجوده بمبلغ لا يساوي
        /// الفرق رفض أيضًا (لا تقريب ولا ابتلاع).
        /// </summary>
        public static OpeningCutoverResult Build(
            GlChartOfAccounts chart,
            DateOnly cutoverDate,
            IEnumerable<OpeningBalanceLine> balances,
            OpeningCutoverGates gates,
            decimal? approvedRetainedPlug = null)
        {
            string entryId = EntryIdOf(cutoverDate);
            var errors = new List<string>();
            if (chart is null)
                errors.Add("شجرة الحسابات غير موجودة.");
            if (gates is null)
                errors.Add("بوابات القطع غير مصرّحة.");
            else
                errors.AddRange(gates.Missing.Select(
                    m => "بوابة ناقصة: " + m + "."));

            var list = (balances
                ?? Enumerable.Empty<OpeningBalanceLine>()).ToList();
            if (list.Count == 0)
                errors.Add("لا أرصدة افتتاحية؛ قطع فارغ مرفوض.");

            var lines = new List<GlJournalLine>();
            decimal totalDebit = 0m, totalCredit = 0m;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var balance in list)
            {
                if (balance is null)
                {
                    errors.Add("سطر رصيد افتتاحي فارغ.");
                    continue;
                }
                string code = (balance.AccountCode
                    ?? string.Empty).Trim();
                if (code == SuspenseAccount)
                {
                    errors.Add(
                        "الوسيط 3107 لا يحمل رصيدًا افتتاحيًا؛ " +
                        "هو أداة القطع ويجب أن يصفر بعده.");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(
                        balance.SourceDocumentRef))
                    errors.Add(
                        $"رصيد {code} بلا مستند مصدر موثق.");
                if (balance.SignedAmount == 0m)
                    errors.Add($"رصيد {code} صفري؛ لا سطر افتتاح له.");
                if (balance.SignedAmount
                    != Math.Round(balance.SignedAmount, 2))
                    errors.Add(
                        $"رصيد {code} بأكثر من منزلتين؛ كسور REAL " +
                        "تُحسم في تقرير الفروق لا هنا صامتًا.");
                // مفتاح الطرف بفواصل وكل الأبعاد: بلا فواصل
                // يتصادم (عميل AB) مع (عميل A + مورد B)،
                // وبلا مشروع/عقد/مركز تكلفة يندمج رصيدان
                // مختلفان في رفض تكرار كاذب أو جمع صامت.
                string partyKey = code + "|"
                    + DimensionKey(balance.Dimensions);
                if (!seen.Add(partyKey))
                    errors.Add(
                        $"رصيد افتتاحي مكرر للحساب {code} بنفس " +
                        "الطرف؛ اجمعه بمستند واحد موثق.");
                if (chart is not null)
                {
                    var account = chart.Find(code);
                    if (account is null || !account.IsPostable)
                    {
                        errors.Add(
                            $"حساب الافتتاح {code} غير موجود أو " +
                            "تجميعي.");
                        continue;
                    }
                }
                if (balance.SignedAmount > 0m)
                {
                    lines.Add(GlJournalLine.DebitLine(
                        code, balance.SignedAmount,
                        balance.Dimensions,
                        "افتتاحي: " + balance.SourceDocumentRef));
                    totalDebit += balance.SignedAmount;
                }
                else if (balance.SignedAmount < 0m)
                {
                    lines.Add(GlJournalLine.CreditLine(
                        code, -balance.SignedAmount,
                        balance.Dimensions,
                        "افتتاحي: " + balance.SourceDocumentRef));
                    totalCredit += -balance.SignedAmount;
                }
            }

            decimal difference = totalDebit - totalCredit;
            decimal suspenseAfter = 0m;
            if (difference != 0m)
            {
                if (!approvedRetainedPlug.HasValue)
                    errors.Add(
                        $"أرصدة الافتتاح غير متوازنة بفرق " +
                        $"{difference}؛ لا ابتلاع في أرباح مرحّلة " +
                        "بلا مبلغ معتمد مصرّح وموقّع.");
                else if (approvedRetainedPlug.Value != -difference)
                    errors.Add(
                        "مبلغ التوازن المعتمد "
                        + approvedRetainedPlug.Value
                        + " لا يساوي فرق الأرصدة " + (-difference)
                        + " تمامًا.");
                else if (difference > 0m)
                {
                    lines.Add(GlJournalLine.CreditLine(
                        RetainedEarningsAccount, difference,
                        null, "فرق قطع افتتاحي معتمد موقّع"));
                    totalCredit += difference;
                }
                else
                {
                    lines.Add(GlJournalLine.DebitLine(
                        RetainedEarningsAccount, -difference,
                        null, "فرق قطع افتتاحي معتمد موقّع"));
                    totalDebit += -difference;
                }
            }
            else if (approvedRetainedPlug.HasValue
                && approvedRetainedPlug.Value != 0m)
                errors.Add(
                    "أرصدة متوازنة أصلًا ومبلغ توازن معتمد غير " +
                    "صفري؛ تناقض يُراجع ولا يُرحَّل.");

            // قيد واحد لا يمس رقابيات دفاتر مختلفة (يحرسه
            // Validate): قيود افتتاح لكل دفتر مساعد + قيد
            // يدوي لغير الرقابي، كلٌّ متوازن عبر الوسيط
            // 3107، والوسيط يصفر إجمالًا عبر المجموعة كلها.
            var entries = new List<GlJournalEntry>();
            if (errors.Count == 0 && chart is not null)
            {
                var groups = new Dictionary<GlSubledgerModule,
                    List<GlJournalLine>>();
                foreach (var line in lines)
                {
                    var account = chart.Find(line.AccountCode)!;
                    var module = account.IsControl
                        ? account.ControlModule
                        : GlSubledgerModule.None;
                    if (!groups.TryGetValue(module, out var group))
                        groups[module] = group =
                            new List<GlJournalLine>();
                    group.Add(line);
                }
                foreach (var (module, group) in groups
                    .OrderBy(g => (int)g.Key))
                {
                    decimal groupDiff = group.Sum(l => l.Debit)
                        - group.Sum(l => l.Credit);
                    var groupLines = group.ToList();
                    if (groupDiff > 0m)
                        groupLines.Add(GlJournalLine.CreditLine(
                            SuspenseAccount, groupDiff, null,
                            "وسيط قطع افتتاحي"));
                    else if (groupDiff < 0m)
                        groupLines.Add(GlJournalLine.DebitLine(
                            SuspenseAccount, -groupDiff, null,
                            "وسيط قطع افتتاحي"));
                    suspenseAfter += groupDiff > 0m
                        ? -groupDiff
                        : groupDiff < 0m ? -groupDiff : 0m;
                    string groupId = entryId + "-"
                        + (module == GlSubledgerModule.None
                            ? "GENERAL" : module.ToString()
                                .ToUpperInvariant());
                    var entry = module == GlSubledgerModule.None
                        ? GlJournalEntry.CreateManual(
                            groupId, cutoverDate,
                            "قيد القطع الافتتاحي الموثق الموقّع",
                            groupLines)
                        : GlJournalEntry.CreateFromSubledger(
                            groupId, cutoverDate,
                            "قيد القطع الافتتاحي الموثق الموقّع",
                            module, entryId, groupLines);
                    var validation = entry.Validate(chart);
                    if (validation.Count > 0)
                        errors.AddRange(validation);
                    else
                        entries.Add(entry);
                }
                if (errors.Count > 0)
                    entries.Clear();
                // الوسيط عبر المجموعة: مجموع أسطره مدينًا
                // ناقص دائنًا يجب أن يكون صفرًا لأن الأرصدة
                // + التوازن المعتمد متوازنة أصلًا.
                suspenseAfter = entries
                    .SelectMany(e => e.Lines)
                    .Where(l => l.AccountCode == SuspenseAccount)
                    .Sum(l => l.Debit - l.Credit);
                if (entries.Count > 0 && suspenseAfter != 0m)
                {
                    errors.Add(
                        "رصيد الوسيط بعد القطع " + suspenseAfter
                        + " لا صفر؛ القطع غير مكتمل.");
                    entries.Clear();
                }
            }

            return new OpeningCutoverResult(
                entries, entryId, totalDebit, totalCredit,
                suspenseAfter,
                Fingerprint(cutoverDate, list, gates,
                    approvedRetainedPlug),
                errors);
        }

        private static string DimensionKey(
            GlDimensions? dimensions)
        {
            var d = dimensions ?? GlDimensions.Empty;
            return string.Join("|", new[]
            {
                d.ProjectRef, d.ClientRef, d.SupplierRef,
                d.EmployeeRef, d.CostCenterRef, d.ContractRef,
                d.PartnerRef, d.AssociationRef, d.FundRef
            }.Select(v => (v ?? string.Empty).Trim()));
        }

        private static string Fingerprint(
            DateOnly date, IReadOnlyList<OpeningBalanceLine> lines,
            OpeningCutoverGates? gates, decimal? approvedPlug)
        {
            var builder = new StringBuilder();
            builder.Append(date.ToString(
                "yyyy-MM-dd", CultureInfo.InvariantCulture));
            foreach (var line in lines
                .Where(l => l is not null)
                .OrderBy(l => (l.AccountCode ?? string.Empty).Trim(),
                    StringComparer.Ordinal)
                .ThenBy(l => DimensionKey(l.Dimensions),
                    StringComparer.Ordinal)
                .ThenBy(l => l.SignedAmount))
                builder.Append('|')
                    .Append((line.AccountCode ?? string.Empty).Trim())
                    .Append(':').Append(line.SignedAmount.ToString(
                        "F2", CultureInfo.InvariantCulture))
                    .Append(':').Append(line.SourceDocumentRef)
                    .Append(':').Append(DimensionKey(line.Dimensions));
            // البصمة تلزم البوابات ومبلغ التوازن أيضًا: قطع
            // بنفس الأرصدة وبوابة مختلفة أو توازن مختلف
            // ليس القطع الموقّع نفسه.
            builder.Append("|gates:")
                .Append(gates?.TreasuryOverlapResolved == true ? 1 : 0)
                .Append(gates?.RealFractionsReportClean == true ? 1 : 0)
                .Append(gates?.BalancesDocumented == true ? 1 : 0)
                .Append(gates?.SanadReviewed == true ? 1 : 0)
                .Append("|prepared:")
                .Append(gates?.PreparedBy ?? string.Empty)
                .Append("|signed:")
                .Append(gates?.SignedBy ?? string.Empty)
                .Append("|plug:")
                .Append(approvedPlug?.ToString(
                    "F2", CultureInfo.InvariantCulture) ?? "none");
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(builder.ToString()));
            return Convert.ToHexString(hash)[..16];
        }
    }
}
