// Plan4 — مهمة 41 (تنفيذ فعلي): حفظ روابط رسوم التراخيص
// بالحركات المالية القائمة ومطابقتها، فوق منطق
// LicenseFinancialLink النقي. الروابط تُحفظ دائمًا في
// AppMetaEntries عبر Plan4MetaJsonStore (قسم واحد، بلا
// Migration) فتبقى بعد إغلاق الصفحة والبرنامج، وتسافر مع
// ملف القاعدة في النسخ والمزامنة. لا حركة تُنشأ ولا مبلغ
// يُعدَّل هنا: الربط بحركة قائمة برقمها، أو اكتشاف تلقائي
// لحركة كُتب مفتاح المصدر LICFEE:... في ملاحظاتها عند
// تسجيلها بمسار الحسابات القائم. حركة واحدة لرسم واحد
// فقط، وإعادة الربط نفسه نجاح بلا نسخة ثانية (idempotent).
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Services.Plan4.Licenses
{
    public static class LicenseFinancialLinkService
    {
        /// <summary>قسم حفظ الروابط في Plan4MetaJsonStore.</summary>
        public const string SectionName = "license-fee-links";

        /// <summary>كل الروابط المحفوظة؛ فاسدها خطأ صريح لا قائمة فارغة.</summary>
        public static IReadOnlyList<LicenseFeeFinancialLink> LoadLinks(
            AppDbContext db)
        {
            ArgumentNullException.ThrowIfNull(db);
            string? payload = Plan4MetaJsonStore.Load(db, SectionName);
            if (payload is null)
                return Array.Empty<LicenseFeeFinancialLink>();
            if (!Plan4MetaJsonStore.TryDeserialize(
                    payload,
                    out List<LicenseFeeFinancialLink>? links,
                    out string? error)
                || links is null)
                throw new InvalidOperationException(
                    "روابط رسوم التراخيص المحفوظة غير قابلة للقراءة: "
                    + error);
            return links;
        }

        private static void SaveLinks(
            AppDbContext db,
            IReadOnlyList<LicenseFeeFinancialLink> links) =>
            Plan4MetaJsonStore.Save(db, SectionName,
                links.Count == 0
                    ? null
                    : Plan4MetaJsonStore.Serialize(links));

        /// <summary>
        /// ربط حركة قائمة برقمها برسم معاملة وحفظ الربط دائمًا.
        /// الرفض من المنطق النقي كما هو (ازدواج/تجاوز مبلغ
        /// الرسم/عميل أو عقد مختلف) ولا يُحفظ شيء عند الرفض.
        /// </summary>
        public static LicenseFeeLinkResult LinkTransaction(
            AppDbContext db,
            LicenseCaseInstance instance,
            string feeCode,
            int transactionId,
            int? expectedClientId = null,
            int? expectedContractId = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            var transaction = db.Transactions.AsNoTracking()
                .FirstOrDefault(t => t.ID == transactionId);
            if (transaction is null)
                return new LicenseFeeLinkResult(
                    false, false, null,
                    $"لا توجد حركة مالية برقم {transactionId}؛ "
                    + "سجّل السداد بمسار الحسابات أولًا ثم اربطه.");
            var existing = LoadLinks(db);
            // موجة 2 (41): عميل/عقد المعاملة المحفوظان هما
            // المتوقعان افتراضيًا، فلا تُربط حركة عميل أو
            // عقد آخر ولو لم تمررهما الواجهة صراحة.
            var result = LicenseFinancialLink.TryLink(
                instance, feeCode, transaction, existing,
                expectedClientId ?? instance.ClientId,
                expectedContractId
                    ?? instance.ProfessionalLicenseContractId);
            if (result.Success && !result.AlreadyLinked
                && result.Link is not null)
                SaveLinks(db,
                    existing.Concat(new[] { result.Link }).ToList());
            return result;
        }

        /// <summary>
        /// اكتشاف وربط الحركات التي تحمل مفتاح مصدر رسم من
        /// رسوم المعاملة في ملاحظاتها (كُتب عند التسجيل بمسار
        /// الحسابات). كل حركة تُربط مرة واحدة؛ ما ارتبط أصلًا
        /// يُتخطى، وما رُفض لازدواج/تجاوز يُعلن ولا يُحفظ.
        /// يعيد عدد الروابط الجديدة ورسائل الرفض.
        /// </summary>
        public static (int Linked, IReadOnlyList<string> Issues)
            AutoLinkBySourceKey(
                AppDbContext db, LicenseCaseInstance instance)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(instance);
            var issues = new List<string>();
            int linked = 0;
            foreach (var fee in instance.Fees)
            {
                string sourceKey = LicenseFinancialLink.SourceKeyFor(
                    instance.CaseReference, fee.Code);
                var candidates = db.Transactions.AsNoTracking()
                    .Where(t => t.Notes != null
                        && t.Notes.Contains(sourceKey))
                    .OrderBy(t => t.ID)
                    .Select(t => t.ID)
                    .ToList();
                foreach (int transactionId in candidates)
                {
                    var result = LinkTransaction(
                        db, instance, fee.Code, transactionId);
                    if (result.Success && !result.AlreadyLinked)
                        linked++;
                    else if (!result.Success)
                        issues.Add(
                            $"حركة {transactionId} [{sourceKey}]: "
                            + result.MessageAr);
                }
            }
            return (linked, issues.AsReadOnly());
        }

        /// <summary>مطابقة معاملة بروابطها المحفوظة وخطة ما لم يُربط.</summary>
        public static LicenseFinancialReconciliation ReconcileCase(
            AppDbContext db, LicenseCaseInstance instance) =>
            LicenseFinancialLink.Reconcile(instance, LoadLinks(db));
    }
}
