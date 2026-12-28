// PurchaseInvoicesPageLogic.cs
// المنطق النقي/الحسابي لصفحة فواتير الشراء
// (PurchaseInvoicesContent) منقولًا كما هو بلا واجهة وبلا
// قاعدة بيانات: حقول بحث قائمة الفواتير، عرض عقد النسبة
// ومشروع الموقع في قوائم الربط، مفتاح اقتراح دفتر الأسعار،
// مجموع بنود الفاتورة من الكمية×السعر، ورقم الفاتورة
// التالي من أرقام PI- القائمة. الصفحة تحتفظ بالاستعلامات
// والعرض وحدها وتستدعي هنا عبر أسمائها الأصلية نفسها، فلا
// يتغير أي رقم ولا سلوك؛ النقل فصلُ مسؤولية فقط.
// (قرار «مدفوعة» والربط الخلفي وباني مستند الفاتورة أنواع
// شقيقة في PurchaseInvoicesContent.Logic.cs بنفس أسمائها
// وفضاء أسمائها حتى لا تنكسر مراجع الاختبارات القائمة.)
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services
{
    public static class PurchaseInvoicesPageLogic
    {
        /// <summary>
        /// حقول بحث قائمة الفواتير (بند 11) كما كانت في الصفحة:
        /// الرقم والمورد والعميل والتاريخ بثلاث صيغ والإجمالي
        /// وحالة الدافع والملاحظات. البحث عرض فقط — لا يمس
        /// البيانات ولا الإجماليات.
        /// </summary>
        public static IEnumerable<string?> InvoiceSearchFields(
            PurchaseInvoice invoice) =>
            new[]
            {
                invoice.InvoiceNumber,
                invoice.SupplierOrContractor?.Name,
                invoice.Client?.OwnerName,
                invoice.InvoiceDate.ToString("dd/MM/yyyy"),
                invoice.InvoiceDate.ToString("yyyy-MM-dd"),
                invoice.InvoiceDate.ToString("yyyy/MM/dd"),
                invoice.TotalAmount.ToString("N2"),
                invoice.PayerDisplay,
                invoice.Notes
            };

        /// <summary>عرض عقد إشراف بنسبة في قائمة الربط: رقمه
        /// (أو «عقد #رقمه») واسم مشروعه إن وُجد ونسبته.</summary>
        public static string ContractDisplay(
            ProfessionalSupervisionContract contract)
        {
            string number = string.IsNullOrWhiteSpace(contract.ContractNumber)
                ? $"عقد #{contract.ID}"
                : contract.ContractNumber.Trim();
            string projectName = string.IsNullOrWhiteSpace(contract.ProjectName)
                ? string.Empty
                : $" — {contract.ProjectName.Trim()}";
            return $"{number}{projectName} — {contract.FeesPercentage:0.####}%";
        }

        /// <summary>عرض مشروع موقع في قائمة الربط: كوده
        /// (أو «مشروع #رقمه») واسمه كما هو.</summary>
        public static string ProjectDisplay(SiteProject project)
        {
            string code = string.IsNullOrWhiteSpace(project.ProjectCode)
                ? $"مشروع #{project.Id}"
                : project.ProjectCode.Trim();
            return $"{code} — {project.ProjectName}";
        }

        /// <summary>مفتاح اقتراح سعر دفتر الأسعار المرفوض:
        /// هوية البند نفسه ومفتاح بند الدفتر، حتى لا يعاود
        /// الاقتراح نفسه الظهور بعد رفضه.</summary>
        public static string SuggestionKey(
            PurchaseInvoiceItem item,
            PriceBookService.PriceBookItem bookItem) =>
            $"{item.GetHashCode()}:{bookItem.Key}";

        /// <summary>
        /// إجمالي الفاتورة من بنودها كما كان في الصفحة حرفيًا:
        /// مجموع (الكمية أو صفر) × (سعر الوحدة أو صفر) لكل بند
        /// — بلا رجوع لإجمالي البند المحفوظ (LineTotal) عند
        /// غياب الكمية/السعر؛ ذلك رجوعُ عرضِ المستند وحده
        /// (PurchaseInvoiceReportBuilder.EffectiveLineTotal)
        /// ولا يُخلط بينهما حتى لا يتغير أي إجمالي محفوظ.
        /// </summary>
        public static decimal ItemsTotal(
            IEnumerable<PurchaseInvoiceItem> items) =>
            items.Sum(i => (i.Quantity ?? 0m) * (i.UnitPrice ?? 0m));

        /// <summary>
        /// رقم الفاتورة التالي من أرقام PI- القائمة كما كان:
        /// أكبر لاحقة رقمية بين كل الأرقام (لا آخر فاتورة فقط،
        /// حتى لا يتكرر الرقم بعد حذف أو إدخال يدوي) + 1.
        /// الأرقام تأتي من استعلام الصفحة مفلترةً بـ PI- كما
        /// كانت؛ هنا التحليل والأكبر والتنسيق فقط.
        /// </summary>
        public static string NextInvoiceNumber(
            IEnumerable<string> existingPiNumbers)
        {
            int num = 0;
            foreach (var number in existingPiNumbers)
            {
                // حارس إدخال: رقم أقصر من البادئة أو بلا بادئة
                // PI- (بيانات يدوية/قديمة) يُتجاهل بدل أن يرمي
                // Substring ويوقف إنشاء الفاتورة كلها
                if (number == null || number.Length <= 3
                    || !number.StartsWith("PI-",
                        System.StringComparison.Ordinal))
                    continue;
                if (int.TryParse(number.Substring(3), out int parsed) && parsed > num)
                    num = parsed;
            }

            return $"PI-{num + 1}";
        }
    }
}
