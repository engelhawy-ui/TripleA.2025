// خطة 4 — مهمة 35: الطرف الموحّد يبتلع سجلات الأطراف
// السبعة بأدوار بلا فقد تاريخ.
//
// الطبقة هنا قراءة/ربط فقط فوق السجلات القائمة: لا حذف،
// ولا ترحيل مدمر، ولا إعادة توجيه مرجعية واحدة. كل سجل
// مصدر (عميل/مورد أو مقاول/مقدم خدمة/مهندس/شريك/مالك
// وحدة) يبقى في جدوله بتاريخه المالي كما هو، والطرف
// الموحّد عرض مجمّع فوقه: أدوار متحدة، وهواتف ومعرّفات
// مدموجة للعرض وكشف التكرار، وقائمة مصادره ظاهرة دائمًا
// فلا يختفي أصل أي رقم. «الدمج» في هذه الطبقة رابط
// محفوظ (PartyLink) من سجل ممتص إلى سجل ناجٍ، قابل للفك
// في أي وقت فيعود العرض كما كان حرفيًا — لأن شيئًا في
// الجداول الأصلية لم يتغير أصلًا.

namespace SimpleAccountingAppNew.Services.Plan4.Parties
{
    /// <summary>
    /// جدول المصدر الذي جاء منه سجل طرف. المورد والمقاول
    /// جدول واحد (SuppliersOrContractors) يفرّق بينهما نص
    /// الفئة، ومالك الوحدة له جدولان (اتحاد الملاك القائم
    /// واتحاد خطة 4) — فالمصادر سبعة جداول لأدوار سبعة.
    /// مفتاح السجل مشتق من الجدول لا من الدور، فلا ينكسر
    /// رابط محفوظ لو تغيّر نص فئة مورد إلى مقاول.
    /// </summary>
    public enum PartySourceKind
    {
        Client,
        SupplierOrContractor,
        ServiceProvider,
        Engineer,
        Partner,
        UnitOwner,
        Plan4UnitOwner
    }

    /// <summary>مساعدات نقية لمصادر الأطراف: دور وتسمية وبادئة مفتاح.</summary>
    public static class PartySourceKinds
    {
        public static readonly IReadOnlyList<PartySourceKind> All = new[]
        {
            PartySourceKind.Client,
            PartySourceKind.SupplierOrContractor,
            PartySourceKind.ServiceProvider,
            PartySourceKind.Engineer,
            PartySourceKind.Partner,
            PartySourceKind.UnitOwner,
            PartySourceKind.Plan4UnitOwner
        };

        /// <summary>الدور الافتراضي لمصدر؛ المورد/المقاول قد يحمل الدورين معًا.</summary>
        public static PartyRole RoleOf(PartySourceKind kind) => kind switch
        {
            PartySourceKind.Client => PartyRole.Client,
            PartySourceKind.SupplierOrContractor => PartyRole.Supplier,
            PartySourceKind.ServiceProvider => PartyRole.ServiceProvider,
            PartySourceKind.Engineer => PartyRole.Engineer,
            PartySourceKind.Partner => PartyRole.Partner,
            PartySourceKind.UnitOwner => PartyRole.UnitOwner,
            PartySourceKind.Plan4UnitOwner => PartyRole.UnitOwner,
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind), kind, "مصدر طرف غير معروف.")
        };

        public static string Label(PartySourceKind kind) => kind switch
        {
            PartySourceKind.Client => "عميل",
            PartySourceKind.SupplierOrContractor => "مورد/مقاول",
            PartySourceKind.ServiceProvider => "مقدم خدمة",
            PartySourceKind.Engineer => "مهندس",
            PartySourceKind.Partner => "شريك",
            PartySourceKind.UnitOwner => "مالك وحدة (اتحاد الملاك)",
            PartySourceKind.Plan4UnitOwner => "مالك وحدة (اتحاد خطة 4)",
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind), kind, "مصدر طرف غير معروف.")
        };

        /// <summary>بادئة مفتاح السجل الثابتة؛ لا تُغيَّر بعد حفظ روابط بها.</summary>
        public static string KeyPrefix(PartySourceKind kind) => kind switch
        {
            PartySourceKind.Client => "client",
            PartySourceKind.SupplierOrContractor => "supplier",
            PartySourceKind.ServiceProvider => "provider",
            PartySourceKind.Engineer => "engineer",
            PartySourceKind.Partner => "partner",
            PartySourceKind.UnitOwner => "unit",
            PartySourceKind.Plan4UnitOwner => "plan4unit",
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind), kind, "مصدر طرف غير معروف.")
        };

        public static string KeyOf(PartySourceKind kind, long sourceId) =>
            KeyPrefix(kind) + ":" + sourceId;

        /// <summary>فكّ مفتاح سجل إلى مصدره ومعرّفه؛ false لصيغة غير معروفة.</summary>
        public static bool TryParseKey(
            string? key, out PartySourceKind kind, out long sourceId)
        {
            kind = default;
            sourceId = 0;
            if (string.IsNullOrWhiteSpace(key)) return false;
            var parts = key.Trim().Split(':');
            if (parts.Length != 2
                || !long.TryParse(parts[1], out sourceId))
                return false;
            foreach (var candidate in All)
            {
                if (string.Equals(KeyPrefix(candidate), parts[0],
                        StringComparison.Ordinal))
                {
                    kind = candidate;
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// سجل طرف واحد كما قُرئ من جدوله الأصلي، بلا أي تعديل
    /// عليه. <see cref="Detail"/> سياق العرض (كود عميل،
    /// فئة مورد، كود وحدة…) حتى يميّز المستخدم سجلات الشخص
    /// الواحد المتعددة قبل أن يربطها.
    /// </summary>
    public sealed record PartySourceRecord(
        PartySourceKind Kind,
        long SourceId,
        string DisplayName)
    {
        /// <summary>أدوار هذا السجل؛ None يعني دور مصدره الافتراضي.</summary>
        public PartyRole Roles { get; init; } = PartyRole.None;

        public string? Phone { get; init; }
        public string? NationalId { get; init; }
        public string? TaxNumber { get; init; }
        public string? Email { get; init; }
        public bool IsActive { get; init; } = true;
        public string? Detail { get; init; }

        /// <summary>مفتاح ثابت «جدول:معرّف» تُحفظ به الروابط.</summary>
        public string Key => PartySourceKinds.KeyOf(Kind, SourceId);

        public PartyRole EffectiveRoles =>
            Roles == PartyRole.None
                ? PartySourceKinds.RoleOf(Kind)
                : Roles;
    }

    /// <summary>
    /// رابط دمج محفوظ: السجل الممتص يُعرض ضمن الطرف
    /// الموحّد للسجل الناجي. لا يمس أيًّا من السجلين ولا
    /// تاريخهما؛ فكّه يعيد العرض السابق تمامًا. السبب
    /// والمعتمِد والتاريخ جزء من الرابط نفسه للمراجعة.
    /// </summary>
    public sealed record PartyLink(
        string AbsorbedKey,
        string SurvivorKey,
        string Reason,
        string ApprovedBy,
        DateTimeOffset ApprovedAt);

    /// <summary>
    /// طرف موحّد معروض: بياناته المجمّعة ومصادره الأصلية
    /// وبصمته المالية المجموعة من مصادره (عدد حركات وعقود
    /// تاريخية؛ الرصيد المفتوح لا يُخترع هنا فيبقى صفرًا
    /// بمعنى «غير محسوب في طبقة القراءة» لأن الدمج رابط
    /// عرض لا ينقل رصيدًا).
    /// </summary>
    public sealed record UnifiedPartyView(
        UnifiedParty Party,
        IReadOnlyList<PartySourceRecord> Sources,
        PartyFinancialFootprint Footprint)
    {
        /// <summary>مفتاح السجل الناجي الذي يمثّل هذا الطرف.</summary>
        public string RootKey => Party.Id;

        /// <summary>وصف المصادر للعرض: «عميل #12 (C-9)، مقاول #4».</summary>
        public string SourcesText => string.Join("، ", Sources.Select(s =>
            PartySourceKinds.Label(s.Kind) + " #" + s.SourceId
            + (string.IsNullOrWhiteSpace(s.Detail)
                ? string.Empty
                : " (" + s.Detail + ")")));
    }

    /// <summary>حصيلة بناء الدليل: أطراف موحّدة ومشاكل روابط وأزواج تكرار.</summary>
    public sealed record PartyDirectoryResult(
        IReadOnlyList<UnifiedPartyView> Views,
        IReadOnlyList<string> Problems,
        IReadOnlyList<PartyDuplicateMatch> Duplicates);

    /// <summary>
    /// بناء الدليل الموحّد من سجلات المصادر والروابط
    /// المحفوظة، منطقًا نقيًا بلا قاعدة بيانات: كل مجموعة
    /// مرتبطة طرف واحد بأدوار متحدة، وكل سجل غير مرتبط
    /// طرف وحده، فلا سجل يختفي ولا يتكرر في طرفين.
    /// الروابط المعلّقة (مصدر محذوف من جدوله) أو الدائرية
    /// أو الذاتية تُعلن مشاكل ولا تُطبق بصمت.
    /// </summary>
    public static class PartyDirectoryBuilder
    {
        public static PartyDirectoryResult Build(
            IReadOnlyList<PartySourceRecord> sources,
            IReadOnlyList<PartyLink> links,
            IReadOnlyDictionary<string, PartyFinancialFootprint>?
                footprintsBySourceKey = null)
        {
            ArgumentNullException.ThrowIfNull(sources);
            ArgumentNullException.ThrowIfNull(links);

            var problems = new List<string>();
            var byKey = new Dictionary<string, PartySourceRecord>(
                StringComparer.Ordinal);
            var ordered = new List<PartySourceRecord>();
            foreach (var source in sources)
            {
                if (string.IsNullOrWhiteSpace(source.DisplayName))
                {
                    problems.Add("سجل بلا اسم في "
                        + PartySourceKinds.Label(source.Kind)
                        + " #" + source.SourceId + " — لم يُعرض طرفًا.");
                    continue;
                }
                if (!byKey.TryAdd(source.Key, source))
                {
                    problems.Add("سجل مصدر مكرر بالمفتاح نفسه «"
                        + source.Key + "» — عُرض مرة واحدة.");
                    continue;
                }
                ordered.Add(source);
            }

            // خريطة الممتص ← الناجي بعد التحقق؛ أول رابط
            // للسجل الواحد يفوز وما عداه مشكلة معلنة.
            var absorbedToSurvivor = new Dictionary<string, string>(
                StringComparer.Ordinal);
            foreach (var link in links)
            {
                if (string.Equals(link.AbsorbedKey, link.SurvivorKey,
                        StringComparison.Ordinal))
                {
                    problems.Add("رابط دمج ذاتي للسجل «"
                        + link.AbsorbedKey + "» — لم يُطبق.");
                    continue;
                }
                if (!byKey.ContainsKey(link.AbsorbedKey)
                    || !byKey.ContainsKey(link.SurvivorKey))
                {
                    problems.Add("رابط دمج معلّق «" + link.AbsorbedKey
                        + " ← " + link.SurvivorKey
                        + "»: أحد السجلين غير موجود الآن — لم يُطبق "
                        + "ويبقى محفوظًا حتى يعود أو يُفك صراحة.");
                    continue;
                }
                if (!absorbedToSurvivor.TryAdd(
                        link.AbsorbedKey, link.SurvivorKey))
                    problems.Add("للسجل «" + link.AbsorbedKey
                        + "» أكثر من رابط دمج — طُبق الأول فقط.");
            }

            string RootOf(string key)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var current = key;
                while (absorbedToSurvivor.TryGetValue(
                           current, out var next))
                {
                    if (!seen.Add(current))
                    {
                        problems.Add("دورة روابط دمج عند «" + key
                            + "» — عُرض السجل طرفًا مستقلًا.");
                        return key;
                    }
                    current = next;
                }
                return current;
            }

            var groups = new Dictionary<string, List<PartySourceRecord>>(
                StringComparer.Ordinal);
            var groupOrder = new List<string>();
            foreach (var source in ordered)
            {
                var root = RootOf(source.Key);
                if (!groups.TryGetValue(root, out var group))
                {
                    group = new List<PartySourceRecord>();
                    groups[root] = group;
                    groupOrder.Add(root);
                }
                group.Add(source);
            }

            var views = new List<UnifiedPartyView>();
            foreach (var root in groupOrder)
                views.Add(BuildView(
                    root, groups[root], footprintsBySourceKey, problems));

            var duplicates = PartyDuplicateDetection.FindDuplicates(
                views.Select(v => v.Party).ToList());
            return new PartyDirectoryResult(views, problems, duplicates);
        }

        private static UnifiedPartyView BuildView(
            string rootKey,
            List<PartySourceRecord> group,
            IReadOnlyDictionary<string, PartyFinancialFootprint>?
                footprintsBySourceKey,
            List<string> problems)
        {
            // الناجي أولًا في الاسم والمعرّفات، وباقي
            // المصادر بترتيب قراءتها — لا فقد ولا ترتيب عشوائي.
            var orderedGroup = group
                .OrderByDescending(s => s.Key == rootKey)
                .ToList();
            var head = orderedGroup[0];

            var roles = PartyRole.None;
            foreach (var source in group)
                roles |= source.EffectiveRoles;

            var phones = new List<string>();
            var seenPhones = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in orderedGroup)
            {
                if (string.IsNullOrWhiteSpace(source.Phone)) continue;
                var normalized =
                    PartyIdentifiers.NormalizePhone(source.Phone)
                    ?? source.Phone.Trim();
                if (seenPhones.Add(normalized))
                    phones.Add(source.Phone.Trim());
            }

            var nationalId = PickIdentifier(
                orderedGroup, s => s.NationalId,
                PartyIdentifiers.NormalizeNationalId,
                "الرقم القومي", head.DisplayName, problems);
            var taxNumber = PickIdentifier(
                orderedGroup, s => s.TaxNumber,
                PartyIdentifiers.NormalizeTaxNumber,
                "الرقم الضريبي", head.DisplayName, problems);
            var email = orderedGroup
                .Select(s => s.Email)
                .FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));

            var party = new UnifiedParty(
                rootKey,
                head.DisplayName.Trim(),
                taxNumber != null && nationalId == null
                    ? PartyKind.Company
                    : PartyKind.Individual,
                roles)
            {
                Phones = phones,
                NationalId = nationalId,
                TaxNumber = taxNumber,
                Email = email?.Trim(),
                IsActive = group.Any(s => s.IsActive)
            };

            var transactions = 0;
            var contracts = 0;
            if (footprintsBySourceKey != null)
            {
                foreach (var source in group)
                {
                    if (footprintsBySourceKey.TryGetValue(
                            source.Key, out var footprint))
                    {
                        transactions += footprint.TransactionCount;
                        contracts += footprint.ContractCount;
                    }
                }
            }

            return new UnifiedPartyView(
                party,
                group,
                new PartyFinancialFootprint(
                    rootKey, transactions, contracts, 0m));
        }

        private static string? PickIdentifier(
            List<PartySourceRecord> orderedGroup,
            Func<PartySourceRecord, string?> pick,
            Func<string?, string?> normalize,
            string label,
            string partyName,
            List<string> problems)
        {
            string? chosen = null;
            string? chosenNormalized = null;
            foreach (var source in orderedGroup)
            {
                var raw = pick(source);
                var normalized = normalize(raw);
                if (normalized == null) continue;
                if (chosenNormalized == null)
                {
                    chosen = raw?.Trim();
                    chosenNormalized = normalized;
                }
                else if (!string.Equals(chosenNormalized, normalized,
                             StringComparison.Ordinal))
                {
                    // تعارض معرّفات داخل طرف مرتبط: يُعلن
                    // مقنّعًا ويبقى معرّف الناجي للعرض، ولا
                    // يُحسم بصمت لصالح أي قيمة.
                    problems.Add("تعارض " + label + " داخل الطرف «"
                        + partyName + "»: "
                        + PartyIdentifiers.Mask(chosenNormalized)
                        + " و" + PartyIdentifiers.Mask(normalized)
                        + " — راجع السجلات المصدر قبل الاعتماد عليه.");
                }
            }
            return chosen;
        }
    }
}
