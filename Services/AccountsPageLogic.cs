// AccountsPageLogic.cs
// المنطق النقي/الحسابي لصفحة حسابات العملاء (AccountsContent)
// منقولًا كما هو بلا واجهة وبلا قاعدة بيانات: اختيار العميل
// الابتدائي وحسمه من نص البحث، مدينة العرض، حقول بحث سجل
// الحركات، تنظيف إعدادات الترويسة، وحساب أرصدة العميل من
// مجاميعها الثلاثة. الصفحة تحتفظ بالاستعلامات والعرض وحدها
// وتستدعي هنا عبر أسمائها الأصلية نفسها، فلا يتغير أي رقم
// ولا سلوك؛ النقل فصلُ مسؤولية فقط (معمارية: منطق خارج UI).

namespace SimpleAccountingAppNew.Services
{
    public static class AccountsPageLogic
    {
        /// <summary>
        /// اختيار العميل عند فتح الصفحة: الممرَّر صراحة فقط إن
        /// وُجد، وإلا لا اختيار إطلاقًا (لا أول القائمة ولا آخر
        /// مختار) حتى لا تُعرض بيانات عميل لم يقصده المستخدم.
        /// </summary>
        public static Client? InitialClientSelection(
            IReadOnlyList<Client> clients, int? preselectedClientId) =>
            preselectedClientId.HasValue
                ? clients.FirstOrDefault(c => c.ID == preselectedClientId.Value)
                : null;

        /// <summary>
        /// مدينة العميل للعرض: قيمة «0» القديمة (أو فراغ) ليست
        /// مدينة فتظهر «غير محددة» بدل «المدينة: 0» — عرض فقط،
        /// بلا أي تغيير في البيانات المخزّنة.
        /// </summary>
        public static string CityDisplay(string? city)
        {
            var trimmed = city?.Trim();
            return string.IsNullOrEmpty(trimmed)
                   || trimmed == "0" || trimmed == "٠"
                ? "غير محددة"
                : trimmed;
        }

        /// <summary>
        /// حسم عميل البحث قبل أي إجراء (كشف/رابط/إضافة): اختيار
        /// مثبّت يكسب، وإلا التطابق الوحيد لنص الخانة يثبّت نفسه
        /// — عيب حي: كتابة الاسم عرضت الرصيد والحركات لكن زر
        /// رابط الكشف قال «اختر العميل أولًا» لأن الاختيار لم
        /// يثبت. تعدد/انعدام التطابق يعيد null فلا إجراء على
        /// عميل غير مؤكد. منطق نقي قابل للاختبار.
        /// <paramref name="chooseClientPrompt"/> نص خانة العميل
        /// قبل الاختيار كما تعرضه الصفحة، يُمرَّر حتى لا يتفرع
        /// النص بين الواجهة والمنطق.
        /// </summary>
        public static Client? ResolveClientSelection(
            IReadOnlyList<Client> clients, Client? selected, string? text,
            string chooseClientPrompt)
        {
            if (selected != null
                && (string.IsNullOrWhiteSpace(text)
                    || string.Equals(text.Trim(), chooseClientPrompt,
                        StringComparison.Ordinal)))
                return selected;
            return SearchableComboLogic.ResolveSelection(
                clients, selected, text,
                c => new string?[]
                {
                    c.DisplayName, c.OwnerName, c.ClientCode,
                    c.PieceNumber, c.PhoneNumber
                },
                c => c.DisplayName);
        }

        /// <summary>
        /// حقول بحث سجل حركات العميل (بند 11) كما كانت في الصفحة:
        /// البند والملاحظات وكود الدفع ووصف العملة الأجنبية
        /// والمبلغ والتواريخ بثلاث صيغ واسم النوع العربي.
        /// <paramref name="typeLabel"/> اسم النوع كما يعرضه
        /// محوّل الصفحة، يُمرَّر حتى يبقى مصدر التسمية واحدًا.
        /// البحث عرض فقط: الأرصدة والكشف من كل الحركات.
        /// </summary>
        public static IEnumerable<string?> TransactionSearchFields(
            Transaction t, string? typeLabel) =>
            new[]
            {
                t.Item,
                t.Notes,
                t.PaymentCode,
                ForeignCurrencyPaymentLogic.Describe(t),
                t.Amount.ToString("N2"),
                t.Date.ToString("dd/MM/yyyy"),
                t.Date.ToString("yyyy-MM-dd"),
                t.Date.ToString("yyyy/MM/dd"),
                typeLabel
            };

        /// <summary>
        /// قيمة إعداد لترويسة الكشف: الفراغ والقيمة الافتراضية
        /// القديمة «Default Address» تعنيان لا قيمة، وإلا النص
        /// مقصوص الأطراف كما هو.
        /// </summary>
        public static string? CleanSetting(string? value)
        {
            // القص أولًا: « Default Address » بمسافات حولها هي
            // القيمة الافتراضية نفسها، لا عنوان حقيقي يظهر في
            // ترويسة الكشف
            string? trimmed = value?.Trim();
            return string.IsNullOrEmpty(trimmed)
                   || trimmed == "Default Address"
                ? null : trimmed;
        }

        /// <summary>
        /// أرصدة العميل المعروضة: المنصرف = مصروفات/تكاليف
        /// المكتب + أتعاب الإشراف المستحقة عن خامات دفعها العميل
        /// مباشرة (قيمة الخامات نفسها خارج وارد/منصرف الحساب)،
        /// والمتبقي = الوارد − المنصرف. المجاميع الثلاثة تأتي
        /// من استعلامات الصفحة كما هي؛ هنا الجمع والطرح فقط.
        /// </summary>
        public readonly record struct ClientBalanceTotals(
            decimal TotalIncome, decimal OfficeExpense,
            decimal SupervisionFees, decimal TotalExpense,
            decimal RemainingBalance);

        public static ClientBalanceTotals ComputeBalanceTotals(
            decimal totalIncome, decimal officeExpense,
            decimal supervisionFees)
        {
            decimal totalExpense = officeExpense + supervisionFees;
            return new ClientBalanceTotals(
                totalIncome, officeExpense, supervisionFees,
                totalExpense, totalIncome - totalExpense);
        }

        /// <summary>
        /// ملاحظة الأتعاب تحت الأرصدة كما كانت حرفيًا، أو null
        /// إن لا أتعاب مستحقة فتُخفى الملاحظة.
        /// </summary>
        public static string? SupervisionFeesNoteText(
            decimal supervisionFees, decimal officeExpense)
            => supervisionFees != 0m
                ? $"المنصرف يشمل أتعاب إشراف مستحقة {supervisionFees:N2} ج.م عن خامات دفعها العميل مباشرة " +
                  $"(مصروفات/تكاليف مكتب {officeExpense:N2} ج.م) — قيمة الخامات نفسها خارج وارد/منصرف الحساب."
                : null;
    }
}
