
namespace SimpleAccountingAppNew.Services.Plan4.Parties
{
    /// <summary>المعرّف الذي تطابق بين طرفين.</summary>
    public enum PartyDuplicateKind
    {
        Phone,
        NationalId,
        TaxNumber
    }

    /// <summary>قوة دليل التكرار.</summary>
    public enum PartyDuplicateStrength
    {
        /// <summary>
        /// محتمل: الهاتف قد يتشاركه أفراد أسرة أو مكتب واحد،
        /// فهو تنبيه للمراجعة لا حكم بأن الطرفين شخص واحد.
        /// </summary>
        Possible,
        /// <summary>
        /// قوي: الرقم القومي والضريبي لا يتشاركهما شخصان،
        /// فالتطابق يعني غالبًا سجلين لشخص واحد.
        /// </summary>
        Strong
    }

    /// <summary>
    /// تطابق معرّف بين طرفين مختلفين. القيمة مقنّعة دائمًا فلا يتسرب
    /// رقم قومي أو ضريبي كامل في تقرير أو شاشة مراجعة.
    /// </summary>
    public sealed record PartyDuplicateMatch(
        string FirstPartyId,
        string SecondPartyId,
        PartyDuplicateKind Kind,
        PartyDuplicateStrength Strength,
        string MaskedValue);

    /// <summary>
    /// كشف تكرار الأطراف بالهاتف والرقم القومي والرقم الضريبي بعد
    /// التطبيع. لا يُطابَق إلا على صيغة صالحة غير حشوية: رقم ناقص أو
    /// مؤقت (01000000000) لا يصنع دليلًا. الأطراف المدموجة (الشواهد)
    /// مستبعدة — تكرارها محسوم أصلًا ولا يُعاد فتحه.
    /// </summary>
    public static class PartyDuplicateDetection
    {
        /// <summary>كل أزواج التكرار في مجموعة أطراف، بترتيب ثابت.</summary>
        public static IReadOnlyList<PartyDuplicateMatch> FindDuplicates(
            IReadOnlyList<UnifiedParty> parties)
        {
            if (parties == null)
                throw new ArgumentNullException(nameof(parties));

            var matches = new List<PartyDuplicateMatch>();
            Collect(matches, parties, PartyDuplicateKind.NationalId,
                PartyDuplicateStrength.Strong, NationalIdsOf);
            Collect(matches, parties, PartyDuplicateKind.TaxNumber,
                PartyDuplicateStrength.Strong, TaxNumbersOf);
            Collect(matches, parties, PartyDuplicateKind.Phone,
                PartyDuplicateStrength.Possible, PhonesOf);
            return matches;
        }

        /// <summary>
        /// فحص طرف مرشح (جديد أو معدَّل) ضد القائمين قبل الحفظ،
        /// فيُحذَّر المستخدم وهو يُدخل لا بعد تراكم الحركات.
        /// </summary>
        public static IReadOnlyList<PartyDuplicateMatch> CheckCandidate(
            UnifiedParty candidate,
            IReadOnlyList<UnifiedParty> existing)
        {
            if (candidate == null)
                throw new ArgumentNullException(nameof(candidate));
            if (existing == null)
                throw new ArgumentNullException(nameof(existing));

            var all = new List<UnifiedParty>(existing.Count + 1) { candidate };
            all.AddRange(existing);
            var result = new List<PartyDuplicateMatch>();
            foreach (var match in FindDuplicates(all))
            {
                if (match.FirstPartyId == candidate.Id
                    || match.SecondPartyId == candidate.Id)
                    result.Add(match);
            }
            return result;
        }

        private static void Collect(
            List<PartyDuplicateMatch> matches,
            IReadOnlyList<UnifiedParty> parties,
            PartyDuplicateKind kind,
            PartyDuplicateStrength strength,
            Func<UnifiedParty, IEnumerable<string>> identifiersOf)
        {
            var ownersByValue =
                new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var party in parties)
            {
                if (party.IsMerged)
                    continue;
                var seenForParty =
                    new HashSet<string>(StringComparer.Ordinal);
                foreach (var value in identifiersOf(party))
                {
                    if (!seenForParty.Add(value))
                        continue;
                    if (!ownersByValue.TryGetValue(value, out var owners))
                    {
                        owners = new List<string>();
                        ownersByValue[value] = owners;
                    }
                    if (!owners.Contains(party.Id))
                        owners.Add(party.Id);
                }
            }

            var values = new List<string>(ownersByValue.Keys);
            values.Sort(StringComparer.Ordinal);
            foreach (var value in values)
            {
                var owners = ownersByValue[value];
                if (owners.Count < 2)
                    continue;
                owners.Sort(StringComparer.Ordinal);
                for (var i = 0; i < owners.Count; i++)
                {
                    for (var j = i + 1; j < owners.Count; j++)
                    {
                        matches.Add(new PartyDuplicateMatch(
                            owners[i], owners[j], kind, strength,
                            PartyIdentifiers.Mask(value)));
                    }
                }
            }
        }

        private static IEnumerable<string> PhonesOf(UnifiedParty party)
        {
            foreach (var phone in party.Phones)
            {
                var normalized = PartyIdentifiers.NormalizePhone(phone);
                if (normalized != null
                    && PartyIdentifiers.IsValidEgyptianMobile(normalized)
                    && !PartyIdentifiers.IsPlaceholder(normalized))
                    yield return normalized;
            }
        }

        private static IEnumerable<string> NationalIdsOf(UnifiedParty party)
        {
            var normalized =
                PartyIdentifiers.NormalizeNationalId(party.NationalId);
            if (normalized != null
                && PartyIdentifiers.IsValidNationalId(normalized)
                && !PartyIdentifiers.IsPlaceholder(normalized))
                yield return normalized;
        }

        private static IEnumerable<string> TaxNumbersOf(UnifiedParty party)
        {
            var normalized =
                PartyIdentifiers.NormalizeTaxNumber(party.TaxNumber);
            if (normalized != null
                && PartyIdentifiers.IsValidTaxNumber(normalized)
                && !PartyIdentifiers.IsPlaceholder(normalized))
                yield return normalized;
        }
    }
}
