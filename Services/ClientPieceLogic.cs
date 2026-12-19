using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>نوع تكرار الاسم عند حفظ عميل.</summary>
    public enum ClientDuplicateKind
    {
        /// <summary>لا يوجد عميل آخر بنفس الاسم.</summary>
        None,

        /// <summary>
        /// نفس الاسم ونفس القطعة (رقم القطعة والحي والمجاورة):
        /// غالبًا تسجيل مكرر لنفس القطعة.
        /// </summary>
        SamePiece,

        /// <summary>
        /// نفس الاسم لكن قطعة مختلفة: قطعة ثانية مشروعة لنفس
        /// الشخص (أو شخص آخر بنفس الاسم) — تُحفظ بعد التنبيه.
        /// </summary>
        AdditionalPiece
    }

    /// <summary>
    /// عميل بأكثر من قطعة — الحل الخفيف بلا كيان قطعة مستقل وبلا
    /// ترحيل: كل قطعة سجل عميل مستقل يحمل بيانات الشخص وبيانات
    /// قطعته، وزر «إضافة قطعة لنفس العميل» ينسخ البيانات الشخصية
    /// فقط إلى سجل جديد فارغ القطعة، والقوائم تعرض الاسم مع
    /// القطعة والحي والمجاورة والكود حتى لا تختلط سجلات الشخص
    /// الواحد، وحفظ اسم مكرر يُنبَّه مع التفرقة بين تكرار نفس
    /// القطعة وقطعة ثانية مشروعة دون منع الثانية.
    ///
    /// تسمية الحي/المجاورة هنا بنفس تسميات شاشة إدخال العميل
    /// (ClientsPage): خانة «رقم الحي» هي DistrictNumber وخانة
    /// «رقم المجاور» هي NeighborhoodNumber. لم يُقلب أي حقل ولم
    /// تُعد تسمية معنى أي حقل عن شاشة الإدخال.
    /// </summary>
    public static class ClientPieceLogic
    {
        /// <summary>
        /// ملخص القطعة وحده: «قطعة X، حي Y، مجاورة Z (الكود)»
        /// مع حذف أي جزء فارغ؛ فارغ كليًا إن لم توجد بيانات قطعة
        /// ولا كود.
        /// </summary>
        public static string PieceSummary(
            string? pieceNumber, string? districtNumber,
            string? neighborhoodNumber, string? clientCode)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(pieceNumber))
                parts.Add($"قطعة {pieceNumber.Trim()}");
            if (!string.IsNullOrWhiteSpace(districtNumber))
                parts.Add($"حي {districtNumber.Trim()}");
            if (!string.IsNullOrWhiteSpace(neighborhoodNumber))
                parts.Add($"مجاورة {neighborhoodNumber.Trim()}");

            string summary = string.Join("، ", parts);
            if (!string.IsNullOrWhiteSpace(clientCode))
                summary = summary.Length == 0
                    ? $"({clientCode.Trim()})"
                    : $"{summary} ({clientCode.Trim()})";
            return summary;
        }

        /// <summary>
        /// اسم العرض في القوائم المنسدلة:
        /// «الاسم — قطعة X، حي Y، مجاورة Z (الكود)»، ويُحذف ما
        /// بعد الشرطة إن لم توجد بيانات قطعة ولا كود (مثل عنصر
        /// «كل العملاء» الافتراضي في قوائم الفلترة).
        /// </summary>
        public static string DisplayName(
            string? ownerName, string? pieceNumber,
            string? districtNumber, string? neighborhoodNumber,
            string? clientCode)
        {
            string name = (ownerName ?? string.Empty).Trim();
            string summary = PieceSummary(
                pieceNumber, districtNumber, neighborhoodNumber, clientCode);
            if (summary.Length == 0)
                return name;
            return name.Length == 0 ? summary : $"{name} — {summary}";
        }

        /// <summary>اسم عرض سجل عميل كما في القوائم.</summary>
        public static string DisplayName(Client client)
        {
            ArgumentNullException.ThrowIfNull(client);
            return DisplayName(
                client.OwnerName, client.PieceNumber,
                client.DistrictNumber, client.NeighborhoodNumber,
                client.ClientCode);
        }

        /// <summary>ملخص قطعة سجل عميل وحده.</summary>
        public static string PieceSummary(Client client)
        {
            ArgumentNullException.ThrowIfNull(client);
            return PieceSummary(
                client.PieceNumber, client.DistrictNumber,
                client.NeighborhoodNumber, client.ClientCode);
        }

        /// <summary>
        /// سجل جديد لقطعة ثانية لنفس الشخص: البيانات الشخصية فقط
        /// (المالك والوكيل والهاتف والبطاقة والعنوان والمدينة
        /// والمحافظة والمهنة وبيانات حساب بوابة العميل عدا كلمة
        /// المرور)، وكل بيانات القطعة والمبنى والحدود ومحضر
        /// الاستلام وكود الأرض والمهندس واستشاري التربة ومدينة/
        /// نشاط تسعير الترخيص فارغة جاهزة للإدخال. الكود والمعرف
        /// والمزامنة جديدة لا منسوخة. كلمة مرور البوابة لا تُنسخ
        /// عمدًا حتى لا تتكرر نسخ السر بين السجلات؛ تُدخل من جديد
        /// عند الحاجة.
        /// </summary>
        public static Client CopyPersonalDataForNewPiece(Client source)
        {
            ArgumentNullException.ThrowIfNull(source);
            return new Client
            {
                OwnerName = source.OwnerName,
                AgentName = source.AgentName,
                PhoneNumber = source.PhoneNumber,
                IDCardNumber = source.IDCardNumber,
                Address = source.Address,
                CityAndGovernorate = source.CityAndGovernorate,
                Profession = source.Profession,
                UrbanUsername = source.UrbanUsername,
                UrbanMotherName = source.UrbanMotherName,
                UrbanEmail = source.UrbanEmail
                // UrbanPassword وUrbanLandCode لا يُنسخان: الأولى سر
                // لا يتكرر، والثاني خاص بالقطعة الأولى.
            };
        }

        /// <summary>
        /// تصنيف تكرار الاسم: مقارنة الاسم والقطعة بعد التطبيع
        /// العربي للبحث (همزات/تاء/أرقام عربية/مسافات) حتى لا
        /// يفلت تكرار باختلاف كتابة. «نفس القطعة» تعني تطابق
        /// رقم القطعة والحي والمجاورة معًا (الفارغ يطابق الفارغ:
        /// سجلان بنفس الاسم وبلا بيانات قطعة لا يمكن تمييزهما
        /// فيُعاملان كتكرار محتمل لا كقطعة ثانية مؤكدة).
        /// </summary>
        public static ClientDuplicateKind ClassifyDuplicate(
            Client candidate, IEnumerable<Client> others)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            ArgumentNullException.ThrowIfNull(others);

            string candidateName = Normalize(candidate.OwnerName);
            if (candidateName.Length == 0)
                return ClientDuplicateKind.None;

            bool sameNameFound = false;
            foreach (var other in others)
            {
                if (other == null || other.ID == candidate.ID)
                    continue;
                if (Normalize(other.OwnerName) != candidateName)
                    continue;
                sameNameFound = true;
                if (SamePiece(candidate, other))
                    return ClientDuplicateKind.SamePiece;
            }
            return sameNameFound
                ? ClientDuplicateKind.AdditionalPiece
                : ClientDuplicateKind.None;
        }

        /// <summary>
        /// هل يستحق الحفظ تنبيه تكرار؟ عند إضافة سجل جديد نعم إن
        /// وُجد اسم مكرر، وعند تعديل سجل قائم فقط إن تغيّر الاسم
        /// أو بيانات القطعة عن المحفوظ — حتى لا يُنبَّه المستخدم
        /// في كل تعديل لاحق لقطعة ثانية سبق أن أكّدها.
        /// </summary>
        public static ClientDuplicateKind ClassifyForSave(
            Client candidate, Client? storedOriginal,
            IEnumerable<Client> others)
        {
            if (storedOriginal != null
                && Normalize(candidate.OwnerName)
                    == Normalize(storedOriginal.OwnerName)
                && SamePiece(candidate, storedOriginal))
                return ClientDuplicateKind.None;
            return ClassifyDuplicate(candidate, others);
        }

        /// <summary>أسماء عرض السجلات المكررة الاسم لرسالة التنبيه.</summary>
        public static IReadOnlyList<string> SameNameDisplayNames(
            Client candidate, IEnumerable<Client> others)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            ArgumentNullException.ThrowIfNull(others);
            string candidateName = Normalize(candidate.OwnerName);
            return others
                .Where(o => o != null && o.ID != candidate.ID
                    && Normalize(o.OwnerName) == candidateName)
                .Select(DisplayName)
                .ToList();
        }

        private static bool SamePiece(Client a, Client b) =>
            Normalize(a.PieceNumber) == Normalize(b.PieceNumber)
            && Normalize(a.DistrictNumber) == Normalize(b.DistrictNumber)
            && Normalize(a.NeighborhoodNumber)
                == Normalize(b.NeighborhoodNumber);

        private static string Normalize(string? text) =>
            ArabicTextNormalizer.NormalizeForSearch(text);
    }
}
