using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// حارس حذف الأشخاص (عملاء/موردين): يعدّ كل ارتباط فعلي
    /// بالسجل قبل الحذف ويبني رسالة عربية بالأعداد غير الصفرية
    /// فقط، فلا يُحذف عميل/مورد تاركًا عقودًا أو دفعات أو فواتير
    /// يتيمة، ولا يفشل الحذف بخطأ قيد مرجعي خام.
    /// لقطات تكاليف التراخيص لا تمنع الحذف: لا واجهة لعرضها أو
    /// حذفها، وهي سجل تاريخي بأسماء منسوخة تُفصل عن العميل عند
    /// حذفه وتبقى (DetachClientSnapshots) بدل حبس الحذف للأبد
    /// بسبب معاينة أو حساب استرشادي عابر.
    /// العدّ من القاعدة مباشرة لا من قوائم الواجهة المحملة.
    /// </summary>
    internal static class PeopleDeletionGuard
    {
        public sealed record LinkCount(string Label, int Count);

        public sealed record Links(IReadOnlyList<LinkCount> Items)
        {
            public int Total => Items.Sum(i => i.Count);
            public bool Any => Total > 0;

            /// <summary>سطر «معاملات: 2 — عقود إشراف: 1» لغير الصفرية فقط.</summary>
            public string Describe() => string.Join(" — ",
                Items.Where(i => i.Count > 0)
                    .Select(i => $"{i.Label}: {i.Count}"));
        }

        /// <summary>
        /// كل ما يرتبط بعميل: معاملات، عقود الترخيص والإشراف
        /// الحالية (Professional*) والقديمة (New/Land/Supervision)،
        /// دفعات العقود، فواتير الشراء باسمه، دفعات موردين
        /// محسوبة عليه (CustomerId)، إجراءات، مشاريع مواقع،
        /// ومهام مرتبطة به. (اللقطات مستثناة عمدًا — انظر أعلاه.)
        /// </summary>
        public static Links ClientLinks(AppDbContext context, int clientId) =>
            new(new[]
            {
                new LinkCount("معاملات",
                    context.Transactions.Count(t => t.ClientId == clientId)),
                new LinkCount("عقود ترخيص",
                    context.ProfessionalLicenseContracts.Count(c => c.ClientId == clientId)),
                new LinkCount("عقود إشراف",
                    context.ProfessionalSupervisionContracts.Count(c => c.ClientId == clientId)),
                new LinkCount("عقود قديمة (جديدة/أرض/إشراف)",
                    context.NewContracts.Count(c => c.ClientId == clientId)
                    + context.LandLicenseContracts.Count(c => c.ClientId == clientId)
                    + context.SupervisionContracts.Count(c => c.ClientId == clientId)),
                new LinkCount("دفعات عقود",
                    context.ContractPayments.Count(p => p.ClientId == clientId)),
                new LinkCount("فواتير شراء",
                    context.PurchaseInvoices.Count(i => i.ClientId == clientId)),
                new LinkCount("دفعات موردين محسوبة عليه",
                    context.SupplierPayments.Count(p => p.CustomerId == clientId)),
                new LinkCount("إجراءات",
                    context.Workflows.Count(w => w.ClientId == clientId)),
                new LinkCount("مشاريع مواقع",
                    context.SiteProjects.Count(p => p.ClientId == clientId)),
                new LinkCount("مهام مرتبطة",
                    context.TodoItems.Count(t => t.ClientId == clientId)),
            });

        /// <summary>
        /// فصل لقطات العميل عنه قبل حذفه: ClientId يُصفَّر وتبقى
        /// اللقطة بكود العميل واسمه المنسوخين سجلًا تاريخيًا.
        /// يرجع عدد المفصولة؛ الحفظ على المستدعي مع حذف العميل
        /// في حفظ واحد.
        /// </summary>
        public static int DetachClientSnapshots(
            AppDbContext context, int clientId)
        {
            var snapshots = context.LicenseCostCalculationSnapshots
                .Where(s => s.ClientId == clientId).ToList();
            foreach (var snapshot in snapshots)
                snapshot.ClientId = null;
            return snapshots.Count;
        }

        /// <summary>
        /// كل ما يرتبط بمورد/مقاول: فواتيره ودفعاته، ومشاريع
        /// المواقع المسندة إليه كمقاول (ContractorId) — حذف
        /// المقاول كان يمرّ رغم مشاريعه فيتركها بلا مقاول معروف.
        /// </summary>
        public static Links SupplierLinks(AppDbContext context, int supplierId) =>
            new(new[]
            {
                new LinkCount("فواتير مشتريات",
                    context.PurchaseInvoices.Count(i => i.SupplierOrContractorId == supplierId)),
                new LinkCount("دفعات",
                    context.SupplierPayments.Count(p => p.SupplierOrContractorId == supplierId)),
                new LinkCount("مشاريع مقاول",
                    context.SiteProjects.Count(p => p.ContractorId == supplierId)),
            });
    }
}
