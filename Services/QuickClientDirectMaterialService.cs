using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Services
{
    // =====================================================================
    // إصلاحات حسابات العملاء: واتساب، تنقّل الرجوع، وإضافة سريعة لخامات
    // دفعها العميل مباشرة. الدوال النقية (تطبيع الرقم/الرابط، قرار الرجوع،
    // حل العقد/المشروع، تحقق الإدخال، قراءة المبلغ) بلا واجهة ولا قاعدة
    // حتى تُختبر مباشرة، والإنشاء نفسه على AppDbContext يمرّره المستدعي
    // (الحوار يمرّر سياقًا جديدًا معزولًا عن سياق شاشة الحسابات المشترك).
    // =====================================================================

    /// <summary>نتيجة تطبيع رقم هاتف لواتساب: أرقام دولية بلا + أو سبب عربي.</summary>
    public sealed record WhatsAppPhoneResult(
        bool IsValid, string? InternationalDigits, string? ErrorMessage)
    {
        public static WhatsAppPhoneResult Ok(string digits) => new(true, digits, null);
        public static WhatsAppPhoneResult Invalid(string error) => new(false, null, error);
    }

    /// <summary>
    /// تطبيع رقم هاتف لرابط wa.me الرسمي. يقبل المصري بصوره الشائعة
    /// (01xxxxxxxxx، ‎+20‎، ‎0020‎، ‎20‎ بلا +، وبلا صفر البداية) والدولي
    /// بكود دولة صريح (+ أو 00) أو أرقام دولية كاملة، مع أرقام عربية
    /// (٠-٩) وفواصل. لا يخترع كود دولة لرقم محلي ناقص: رقم قصير بلا
    /// صفر بداية ولا كود دولة يُرفض برسالة عربية بدل فتح محادثة خاطئة.
    /// </summary>
    public static class WhatsAppPhoneNormalizer
    {
        public static WhatsAppPhoneResult Normalize(string? rawPhone)
        {
            if (string.IsNullOrWhiteSpace(rawPhone))
                return WhatsAppPhoneResult.Invalid(
                    "لا يوجد رقم هاتف مسجل لهذا العميل.");

            string text = NormalizeDigits(rawPhone.Trim());
            bool hasPlus = text.StartsWith('+');
            if (text.Any(char.IsLetter))
                return WhatsAppPhoneResult.Invalid(
                    "رقم هاتف العميل يحتوي على حروف؛ صحّح الرقم في بيانات العميل ثم حاول مجددًا.");

            string digits = new(text.Where(char.IsDigit).ToArray());
            if (digits.Length == 0)
                return WhatsAppPhoneResult.Invalid(
                    "رقم هاتف العميل فارغ أو بلا أرقام؛ سجّل رقمًا صحيحًا في بيانات العميل.");

            // صيغة دولية صريحة: + أو 00 في البداية.
            if (hasPlus || digits.StartsWith("00"))
            {
                string international = hasPlus ? digits : digits.Substring(2);
                return ValidateInternational(international);
            }

            // مصري بصفر البداية: 01xxxxxxxxx (محمول) أو خط أرضي 02/03/...
            if (digits.StartsWith('0'))
            {
                if (digits.StartsWith("01"))
                {
                    if (!IsEgyptianMobileNational(digits))
                        return WhatsAppPhoneResult.Invalid(
                            "رقم المحمول المصري غير مكتمل أو غير صحيح (المفروض 11 رقمًا يبدأ بـ 010 أو 011 أو 012 أو 015)؛ صحّحه في بيانات العميل.");
                    return WhatsAppPhoneResult.Ok("20" + digits.Substring(1));
                }
                // خط أرضي مصري: صفر + كود محافظة + رقم (9–11 رقمًا إجمالًا).
                if (digits.Length is >= 9 and <= 11)
                    return WhatsAppPhoneResult.Ok("20" + digits.Substring(1));
                return WhatsAppPhoneResult.Invalid(
                    "رقم الهاتف ناقص أو غير صحيح؛ سجّله بصيغة كاملة مثل 010xxxxxxxx أو ‎+20‎ ثم الرقم.");
            }

            // مصري بكود الدولة بلا +: 20 ثم الرقم الوطني.
            if (digits.StartsWith("20") && digits.Length is 11 or 12)
            {
                string national = "0" + digits.Substring(2);
                if (national.StartsWith("01") && !IsEgyptianMobileNational(national))
                    return WhatsAppPhoneResult.Invalid(
                        "رقم المحمول المصري غير صحيح بعد كود الدولة ‎+20‎؛ صحّحه في بيانات العميل.");
                return WhatsAppPhoneResult.Ok(digits);
            }

            // محمول مصري بلا صفر البداية: 1xxxxxxxxx (10 أرقام).
            if (digits.Length == 10 && digits[0] == '1' && "0125".Contains(digits[1]))
                return WhatsAppPhoneResult.Ok("20" + digits);

            // أرقام دولية كاملة بكود دولة (10–15 رقمًا، لا تبدأ بصفر):
            // تُقبل كما هي لأن كود الدولة مضمّن فيها فعلًا.
            if (digits.Length is >= 10 and <= 15)
                return ValidateInternational(digits);

            return WhatsAppPhoneResult.Invalid(
                "رقم الهاتف ناقص؛ سجّله بصيغة كاملة: محمول مصري 01xxxxxxxxx أو رقم دولي بكود الدولة مثل ‎+966‎ ثم الرقم.");
        }

        private static WhatsAppPhoneResult ValidateInternational(string digits)
        {
            if (digits.Length is < 8 or > 15 || digits.StartsWith('0'))
                return WhatsAppPhoneResult.Invalid(
                    "الرقم الدولي غير صحيح الطول؛ تأكد من كود الدولة والرقم كاملًا في بيانات العميل.");
            // مصري دولي: تحقق أشد لأن صورته معروفة (محمول 12 رقمًا).
            if (digits.StartsWith("201"))
            {
                string national = "0" + digits.Substring(2);
                if (!IsEgyptianMobileNational(national))
                    return WhatsAppPhoneResult.Invalid(
                        "رقم المحمول المصري غير صحيح بعد كود الدولة ‎+20‎؛ صحّحه في بيانات العميل.");
            }
            return WhatsAppPhoneResult.Ok(digits);
        }

        /// <summary>محمول مصري وطني: 11 رقمًا يبدأ 010/011/012/015.</summary>
        private static bool IsEgyptianMobileNational(string digits)
            => digits.Length == 11 && digits.StartsWith("01")
               && "0125".Contains(digits[2]);

        /// <summary>رابط wa.me الرسمي بنص مشفّر؛ يفتح المحادثة ولا يرسل.</summary>
        public static string BuildWaMeUrl(string internationalDigits, string message)
        {
            if (string.IsNullOrWhiteSpace(internationalDigits)
                || internationalDigits.Any(c => !char.IsDigit(c)))
                throw new ArgumentException(
                    "أرقام دولية صحيحة مطلوبة لبناء رابط واتساب.",
                    nameof(internationalDigits));
            string text = message ?? string.Empty;
            return text.Length == 0
                ? $"https://wa.me/{internationalDigits}"
                : $"https://wa.me/{internationalDigits}?text={Uri.EscapeDataString(text)}";
        }

        /// <summary>أرقام عربية مشرقية/فارسية إلى غربية (٠-٩، ۰-۹).</summary>
        public static string NormalizeDigits(string text) =>
            ArabicTextNormalizer.NormalizeDigits(text);
    }

    /// <summary>
    /// قراءة مبلغ مكتوب يدويًا: أرقام عربية/غربية، فاصلة آلاف، ونقطة أو
    /// فاصلة عشرية واحدة. فارغ يعيد null بلا خطأ (حقل اختياري)، ونص غير
    /// رقمي يعيد null أيضًا ويُترك للتحقق أن يصيغ الرسالة العربية.
    /// </summary>
    public static class MoneyTextParser
    {
        public static decimal? TryParse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            string normalized = WhatsAppPhoneNormalizer.NormalizeDigits(text.Trim())
                .Replace("٬", string.Empty)   // فاصلة آلاف عربية
                .Replace("٫", ".")            // علامة عشرية عربية
                .Replace(" ", string.Empty)
                .Replace("\u00A0", string.Empty);
            // فاصلة واحدة بلا نقطة: عشرية إن تبعها 1–2 رقم، وإلا آلاف.
            if (!normalized.Contains('.') && normalized.Count(c => c == ',') == 1)
            {
                int comma = normalized.IndexOf(',');
                int tail = normalized.Length - comma - 1;
                normalized = tail is 1 or 2
                    ? normalized.Replace(',', '.')
                    : normalized.Replace(",", string.Empty);
            }
            else
            {
                normalized = normalized.Replace(",", string.Empty);
            }
            return decimal.TryParse(normalized,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal value)
                ? value : null;
        }
    }

    /// <summary>
    /// قرار الرجوع لحسابات العميل بعد إغلاق صفحة المشتريات المفتوحة من
    /// زر «فاتورة خامات دفعها العميل»: نرجع فقط إن لم تكن هناك نافذة
    /// رئيسية أخرى مفتوحة أصلًا (المستخدم تنقّل بنفسه من القائمة
    /// الجانبية/الرئيسية فلا نفتح نافذة ثانية فوق وجهته)، ومرة واحدة.
    /// </summary>
    public static class ClientAccountsNavigationLogic
    {
        public static bool ShouldReturnToAccounts(
            bool alreadyReturned, int otherMainWindowsOpen)
            => !alreadyReturned && otherMainWindowsOpen <= 0;
    }

    /// <summary>طريقة تحديد مورد الإضافة السريعة.</summary>
    public enum QuickSupplierMode
    {
        /// <summary>مورد مسجل مختار من القائمة.</summary>
        Registered,

        /// <summary>اسم نصي حر غير مسجل كمورد.</summary>
        FreeTextName,

        /// <summary>المورد غير معروف.</summary>
        Unknown
    }

    /// <summary>مدخلات الإضافة السريعة كما كتبها المستخدم (قبل أي حفظ).</summary>
    public sealed record QuickClientDirectMaterialInput(
        int ClientId,
        string? Description,
        decimal? Amount,
        decimal? Quantity,
        decimal? UnitPrice,
        string? Unit,
        DateTime? Date,
        QuickSupplierMode SupplierMode,
        int? RegisteredSupplierId,
        string? FreeTextSupplierName,
        int? SupervisionContractId,
        int? SiteProjectId,
        string? Notes);

    /// <summary>عقد نسبة مرشح للربط التلقائي.</summary>
    public sealed record QuickContractOption(
        int Id, string Display, decimal FeesPercentage);

    /// <summary>مشروع موقع مرشح للربط التلقائي.</summary>
    public sealed record QuickProjectOption(
        int Id, string Display, int? SupervisionContractId);

    /// <summary>مورد مسجل مرشح للاختيار.</summary>
    public sealed record QuickSupplierOption(int Id, string Name);

    /// <summary>
    /// نتيجة حل العقد/المشروع: ما رُبط تلقائيًا وما يحتاج سؤال المستخدم
    /// (عند التعدد فقط)، أو خطأ عربي إن لم يوجد عقد نسبة أصلًا.
    /// </summary>
    public sealed record QuickLinkResolution(
        int? ContractId,
        bool ContractNeedsChoice,
        int? ProjectId,
        bool ProjectNeedsChoice,
        bool ProjectDroppedForConflict,
        string? ErrorMessage);

    /// <summary>خيارات الحوار لعميل: عقود نسبة ومشاريع وموردون وحل الربط.</summary>
    public sealed record QuickClientDirectOptions(
        IReadOnlyList<QuickContractOption> Contracts,
        IReadOnlyList<QuickProjectOption> Projects,
        IReadOnlyList<QuickSupplierOption> Suppliers,
        QuickLinkResolution Resolution);

    /// <summary>نتيجة إنشاء إضافة سريعة: الفاتورة وأتعابها المستحقة.</summary>
    public sealed record QuickClientDirectResult(
        PurchaseInvoice Invoice, decimal AccruedFee);

    /// <summary>
    /// إضافة سريعة لخامات دفعها العميل مباشرة من حسابه: تنشئ نفس فاتورة
    /// الدفع المباشر المعتمدة (ClientDirectPaid) التي تنشئها صفحة
    /// المشتريات، والأتعاب بالمعادلة نفسها عبر
    /// <see cref="ClientDirectPurchaseService"/> — لا خزينة ولا مديونية
    /// مورد ولا CostOfPurchase، والمستحق على العميل هو الأتعاب فقط.
    ///
    /// المورد النصي الحر/غير المعروف: حقل المورد في الفاتورة إلزامي
    /// (FK غير قابل للفراغ)، فبدل اختراع مورد وهمي لكل اسم يُستخدم
    /// مورد نظامي واحد «غير معروف» يُنشأ مرة واحدة عند أول حاجة، ويُحفظ
    /// الاسم النصي الحر في ملاحظات الفاتورة («المورد (اسم غير مسجل): …»)
    /// فيظهر في كشف العميل وصفحة المشتريات. أثره على كشف المورد: يظهر
    /// صف واحد «غير معروف» في قوائم الموردين (لا يمكن إخفاؤه دون لمس
    /// صفحات أخرى)، وكشفه يعرض هذه الفواتير في قسم «فواتير دفعها العميل
    /// مباشرة» التوثيقي خارج الرصيد — لا مديونية على المكتب أبدًا لأن
    /// دافعها ClientDirectPaid. الإلغاء قبل الحفظ بلا أي أثر، والحفظ
    /// نفسه داخل Transaction واحدة: فشل التسوية يلغي الفاتورة والمورد
    /// النظامي إن أُنشئ للتو.
    /// </summary>
    public sealed class QuickClientDirectMaterialService
    {
        /// <summary>اسم المورد النظامي الوحيد للاسم الحر/غير المعروف.</summary>
        public const string UnknownSupplierName = "غير معروف";

        // علامة تمييز المورد النظامي في ملاحظاته حتى لا نعيد استخدام
        // مورد حقيقي صادف أن اسمه «غير معروف» ولا نكرر إنشاءه.
        internal const string UnknownSupplierMarker =
            "مورد نظامي للإضافة السريعة (خامات دفعها العميل مباشرة)";

        private readonly AppDbContext _context;

        public QuickClientDirectMaterialService(AppDbContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        // ---------------- حل العقد/المشروع (نقي) ----------------

        /// <summary>
        /// مبدأ صفحة المشتريات المبسطة نفسه: عقد النسبة ومشروع الموقع
        /// يُربطان تلقائيًا، ويُسأل المستخدم عند التعدد فقط. مشروع وحيد
        /// مرتبط بعقد من العقود يحدّد العقد أيضًا فلا سؤال. مشروع وحيد
        /// مرتبط بعقد آخر غير عقد العميل الوحيد لا يُربط (تعارض صريح
        /// يُبلَّغ في الحوار) بدل إسقاط الحفظ بخطأ من خدمة التسوية.
        /// </summary>
        public static QuickLinkResolution ResolveLinks(
            IReadOnlyList<QuickContractOption> contracts,
            IReadOnlyList<QuickProjectOption> projects)
        {
            if (contracts.Count == 0)
                return new QuickLinkResolution(null, false, null, false, false,
                    "لا يوجد عقد إشراف بنسبة لهذا العميل، واعتماد فاتورة خامات دفعها العميل يحتاج عقد نسبة لحساب الأتعاب المستحقة. أنشئ عقد نسبة للعميل أولًا، أو سجّل الفاتورة من صفحة المشتريات غير معتمدة حتى يتوفر العقد.");

            int? contractId = null;
            bool contractNeedsChoice = false;
            if (contracts.Count == 1)
            {
                contractId = contracts[0].Id;
            }
            else
            {
                // مشروع/مشاريع مرتبطة كلها بعقد واحد من المرشحين تحدّده.
                var linkedContractIds = projects
                    .Where(p => p.SupervisionContractId.HasValue
                                && contracts.Any(c => c.Id == p.SupervisionContractId.Value))
                    .Select(p => p.SupervisionContractId!.Value)
                    .Distinct().ToList();
                bool everyProjectLinked = projects.Count > 0
                    && projects.All(p => p.SupervisionContractId.HasValue
                        && contracts.Any(c => c.Id == p.SupervisionContractId.Value));
                if (everyProjectLinked && linkedContractIds.Count == 1)
                    contractId = linkedContractIds[0];
                else
                    contractNeedsChoice = true;
            }

            int? projectId = null;
            bool projectNeedsChoice = false;
            bool droppedForConflict = false;
            if (projects.Count == 1)
            {
                var project = projects[0];
                if (contractId.HasValue
                    && project.SupervisionContractId.HasValue
                    && project.SupervisionContractId.Value != contractId.Value)
                {
                    droppedForConflict = true;
                }
                else
                {
                    projectId = project.Id;
                }
            }
            else if (projects.Count > 1)
            {
                projectNeedsChoice = true;
            }

            return new QuickLinkResolution(contractId, contractNeedsChoice,
                projectId, projectNeedsChoice, droppedForConflict, null);
        }

        // ---------------- تحقق الإدخال (نقي) ----------------

        /// <summary>
        /// إجمالي البند من المبلغ أو الكمية×السعر. الاثنان معًا يجب أن
        /// يتفقا (بفارق قرش) وإلا خطأ يطلب توضيحًا بدل اعتماد أحدهما صامتًا.
        /// </summary>
        public static decimal? ResolveTotal(QuickClientDirectMaterialInput input,
            out string? error)
        {
            error = null;
            decimal? fromQuantity = null;
            if (input.Quantity.HasValue || input.UnitPrice.HasValue)
            {
                if (!input.Quantity.HasValue || !input.UnitPrice.HasValue)
                {
                    error = "أدخل الكمية وسعر الوحدة معًا، أو اتركهما وأدخل المبلغ الإجمالي فقط.";
                    return null;
                }
                if (input.Quantity.Value <= 0m || input.UnitPrice.Value <= 0m)
                {
                    error = "الكمية وسعر الوحدة يجب أن يكونا أكبر من صفر.";
                    return null;
                }
                fromQuantity = Math.Round(
                    input.Quantity.Value * input.UnitPrice.Value, 2,
                    MidpointRounding.AwayFromZero);
            }

            if (input.Amount.HasValue && input.Amount.Value <= 0m)
            {
                error = "المبلغ يجب أن يكون أكبر من صفر.";
                return null;
            }
            if (input.Amount.HasValue && fromQuantity.HasValue
                && Math.Abs(input.Amount.Value - fromQuantity.Value) > 0.01m)
            {
                error = $"المبلغ المدخل ({input.Amount.Value:N2}) لا يساوي الكمية × السعر ({fromQuantity.Value:N2})؛ صحّح أحدهما أو اترك المبلغ فارغًا ليُحسب من الكمية والسعر.";
                return null;
            }

            decimal? total = fromQuantity ?? input.Amount;
            if (!total.HasValue || total.Value <= 0m)
                error = "أدخل مبلغ الخامات، أو الكمية وسعر الوحدة.";
            return total;
        }

        /// <summary>كل أخطاء الإدخال دفعة واحدة برسائل عربية واضحة.</summary>
        public static IReadOnlyList<string> Validate(
            QuickClientDirectMaterialInput input, DateTime? today = null)
        {
            var errors = new List<string>();
            if (input.ClientId <= 0)
                errors.Add("اختر العميل أولًا.");
            string description = input.Description?.Trim() ?? string.Empty;
            if (description.Length == 0)
                errors.Add("اكتب بند/وصف الخامات (مثل: حديد تسليح 16 مم).");
            else if (description.Length > 255)
                errors.Add("وصف البند طويل جدًا (الحد 255 حرفًا)؛ اختصره وضع التفاصيل في الملاحظات.");
            if (!string.IsNullOrWhiteSpace(input.Unit) && input.Unit.Trim().Length > 50)
                errors.Add("الوحدة طويلة جدًا (الحد 50 حرفًا).");

            _ = ResolveTotal(input, out string? totalError);
            if (totalError != null)
                errors.Add(totalError);

            if (!input.Date.HasValue)
                errors.Add("اختر تاريخ شراء/دفع الخامات.");
            else if (input.Date.Value.Date > (today ?? DateTime.Today).Date)
                errors.Add("التاريخ في المستقبل؛ خامات دفعها العميل فعلًا لا يكون تاريخها بعد اليوم — صحّح التاريخ.");

            switch (input.SupplierMode)
            {
                case QuickSupplierMode.Registered:
                    if (!input.RegisteredSupplierId.HasValue
                        || input.RegisteredSupplierId.Value <= 0)
                        errors.Add("اختر المورد المسجل، أو غيّر طريقة المورد إلى اسم نصي/غير معروف.");
                    break;
                case QuickSupplierMode.FreeTextName:
                    string name = input.FreeTextSupplierName?.Trim() ?? string.Empty;
                    if (name.Length < 2)
                        errors.Add("اكتب اسم المورد كما تعرفه، أو اختر «غير معروف».");
                    else if (name.Length > 200)
                        errors.Add("اسم المورد طويل جدًا (الحد 200 حرف).");
                    break;
                case QuickSupplierMode.Unknown:
                    break;
                default:
                    errors.Add("طريقة تحديد المورد غير معروفة؛ اختر موردًا مسجلًا أو اسمًا نصيًا أو «غير معروف».");
                    break;
            }

            if (!input.SupervisionContractId.HasValue)
                errors.Add("اختر عقد الإشراف بنسبة الذي تُحتسب عليه الأتعاب.");
            return errors;
        }

        // ---------------- خيارات الحوار ----------------

        /// <summary>
        /// عقود نسبة العميل (بنسبة موجبة فقط — عقد بنسبة صفر لا يصلح
        /// للاعتماد وسترفضه التسوية)، ومشاريع موقعه، والموردون المسجلون
        /// (بلا المورد النظامي «غير معروف»)، وحل الربط التلقائي.
        /// </summary>
        public async Task<QuickClientDirectOptions> LoadOptionsAsync(int clientId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ClientAccounts, "client-direct-material",
                (clientId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            // المؤرشف مغلق تشغيليًا: لا يُعرض خيارًا لاحتساب أتعاب جديدة
            var percentageContracts = (await _context.ProfessionalSupervisionContracts
                    .AsNoTracking()
                    .Where(c => c.ClientId == clientId && !c.IsArchived)
                    .OrderByDescending(c => c.ContractDate)
                    .ThenByDescending(c => c.ID)
                    .ToListAsync())
                .Where(c => c.EffectiveKind == SupervisionContractKind.Percentage)
                .ToList();
            // النسبة المعروضة والمحسوبة هي نسبة بند الفرش (الافتراضي
            // لفواتير الشراء) لا نسبة العقد العامة إن اختلفتا.
            var feeService = new SupervisionFeeService(_context);
            var contracts = new List<QuickContractOption>();
            foreach (var c in percentageContracts)
            {
                var item = await feeService.ResolveDefaultFeeItemAsync(
                    c.ID, SupervisionFeeItemKind.Furnishing);
                decimal pct = item?.Percentage ?? c.FeesPercentage;
                if (pct <= 0m) continue;
                contracts.Add(new QuickContractOption(c.ID,
                    $"{(string.IsNullOrWhiteSpace(c.ContractNumber) ? $"عقد #{c.ID}" : c.ContractNumber.Trim())}" +
                    (string.IsNullOrWhiteSpace(c.ProjectName)
                        ? string.Empty : $" — {c.ProjectName.Trim()}") +
                    $" — فرش {pct:0.####}%",
                    pct));
            }

            var projects = (await _context.SiteProjects
                    .AsNoTracking()
                    .Where(p => p.ClientId == clientId)
                    .OrderBy(p => p.ProjectName)
                    .ThenBy(p => p.Id)
                    .ToListAsync())
                .Select(p => new QuickProjectOption(p.Id,
                    $"{(string.IsNullOrWhiteSpace(p.ProjectCode) ? $"مشروع #{p.Id}" : p.ProjectCode.Trim())} — {p.ProjectName}",
                    p.SupervisionContractId))
                .ToList();

            var suppliers = (await _context.SuppliersOrContractors
                    .AsNoTracking()
                    .OrderBy(s => s.Name)
                    .ToListAsync())
                .Where(s => !IsUnknownSystemSupplier(s))
                .Select(s => new QuickSupplierOption(s.ID, s.Name))
                .ToList();

            return new QuickClientDirectOptions(contracts, projects, suppliers,
                ResolveLinks(contracts, projects));
        }

        internal static bool IsUnknownSystemSupplier(SupplierOrContractor supplier)
            => supplier.Name == UnknownSupplierName
               && supplier.Notes != null
               && supplier.Notes.Contains(UnknownSupplierMarker);

        /// <summary>
        /// احتمال ازدواج مع مصروف مشروع ClientDirect بنفس التاريخ
        /// والمبلغ (نفس تحذير صفحة المشتريات): تسجيل الشراء نفسه مرتين
        /// يضاعف تكلفة المشروع وأتعاب النسبة، فالحوار يسأل قبل الحفظ.
        /// </summary>
        public async Task<bool> HasPossibleDuplicateSiteExpenseAsync(
            int clientId, int? siteProjectId, DateTime date, decimal total)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ClientAccounts, "client-direct-material",
                (clientId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            var duplicates = await new SupervisionFeeService(_context)
                .FindPotentialDuplicateExpensesAsync(
                    clientId, siteProjectId, date, total);
            return duplicates.Count > 0;
        }

        // ---------------- الإنشاء ----------------

        /// <summary>
        /// إنشاء الفاتورة المعتمدة وتسوية أتعابها في Transaction واحدة.
        /// أي خطأ (تحقق/عقد/مشروع/مورد) يلغي كل شيء فلا تبقى فاتورة
        /// نصف مسجلة ولا مورد نظامي يتيم من محاولة فاشلة.
        /// </summary>
        public async Task<QuickClientDirectResult> CreateAsync(
            QuickClientDirectMaterialInput input, string? user = null)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ClientAccounts, "client-direct-material",
                (input.ClientId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create, AppPermission.ViewFinancialRecords);
            var errors = Validate(input);
            if (errors.Count > 0)
                throw new InvalidOperationException(string.Join("\n", errors));
            decimal total = ResolveTotal(input, out _)!.Value;
            string description = input.Description!.Trim();
            DateTime date = input.Date!.Value.Date;

            // تحقق وجود المراجع قبل أي حفظ: بدونه يصل للمستخدم خطأ
            // قيد مفتاح أجنبي تقني بدل رسالة عربية واضحة.
            if (!await _context.Clients.AnyAsync(c => c.ID == input.ClientId))
                throw new InvalidOperationException(
                    "العميل المختار لم يعد موجودًا؛ حدّث القائمة واختر عميلًا آخر.");
            if (input.SupervisionContractId.HasValue)
            {
                // الوجود وحده لا يكفي: قائمة الخيارات تستبعد
                // المؤرشف، لكن إرسالًا برمجيًا بمعرّفه مباشرة كان
                // يربط فاتورة وأتعابًا جديدة بعقد مغلق تشغيليًا
                var contractState = await _context.ProfessionalSupervisionContracts
                    .AsNoTracking()
                    .Where(c => c.ID == input.SupervisionContractId.Value)
                    .Select(c => new { c.ContractNumber, c.IsArchived })
                    .FirstOrDefaultAsync();
                if (contractState == null)
                    throw new InvalidOperationException(
                        "عقد الإشراف المختار لم يعد موجودًا؛ حدّث القائمة واختر عقدًا آخر.");
                if (contractState.IsArchived)
                    throw new InvalidOperationException(
                        $"عقد الإشراف {contractState.ContractNumber} مؤرشف — " +
                        "ألغِ أرشفته أولًا من صفحة العقود أو اختر عقدًا آخر؛ " +
                        "لم تُسجَّل أي فاتورة أو أتعاب عليه.");
            }
            if (input.SiteProjectId.HasValue
                && !await _context.SiteProjects
                    .AnyAsync(p => p.Id == input.SiteProjectId.Value))
                throw new InvalidOperationException(
                    "مشروع الموقع المختار لم يعد موجودًا؛ حدّث القائمة واختر مشروعًا آخر أو اتركه فارغًا.");

            await using var transaction =
                await _context.Database.BeginTransactionAsync();
            try
            {
                int supplierId = await ResolveSupplierIdAsync(input);

                var invoice = new PurchaseInvoice
                {
                    InvoiceNumber = await NextInvoiceNumberAsync(),
                    InvoiceDate = date,
                    SupplierOrContractorId = supplierId,
                    ClientId = input.ClientId,
                    TotalAmount = total,
                    Payer = PurchaseInvoicePayer.ClientDirectPaid,
                    IsApproved = true,
                    // كما في صفحة المشتريات: الاعتماد بلا ApprovedAt
                    // صريح، فتاريخ مرآة الأتعاب هو تاريخ الفاتورة.
                    ApprovedAt = null,
                    IsPaid = true,
                    SupervisionContractId = input.SupervisionContractId,
                    SiteProjectId = input.SiteProjectId,
                    Notes = BuildInvoiceNotes(input),
                    CreatedDate = DateTime.Now,
                    LastModifiedDate = DateTime.Now,
                    Items = new List<PurchaseInvoiceItem>
                    {
                        new()
                        {
                            GeneralItem = description,
                            ItemDescription = description,
                            Unit = string.IsNullOrWhiteSpace(input.Unit)
                                ? null : input.Unit.Trim(),
                            // مبلغ فقط: 1 × المبلغ حتى يساوي مجموع
                            // البنود إجمالي الفاتورة بلا سطر تسوية.
                            Quantity = input.Quantity ?? 1m,
                            UnitPrice = input.UnitPrice ?? total
                        }
                    }
                };
                _context.PurchaseInvoices.Add(invoice);
                await _context.SaveChangesAsync();

                decimal fee = await new ClientDirectPurchaseService(_context)
                    .ReconcileInvoiceAsync(invoice, user);

                await transaction.CommitAsync();
                return new QuickClientDirectResult(invoice, fee);
            }
            catch
            {
                await transaction.RollbackAsync();
                // لا تترك كيانات فاشلة متعقبة تُحفظ مع عملية لاحقة على
                // السياق نفسه (الحوار يعيد المحاولة بعد تصحيح الإدخال).
                _context.ChangeTracker.Clear();
                throw;
            }
        }

        private async Task<int> ResolveSupplierIdAsync(
            QuickClientDirectMaterialInput input)
        {
            if (input.SupplierMode == QuickSupplierMode.Registered)
            {
                int id = input.RegisteredSupplierId!.Value;
                bool exists = await _context.SuppliersOrContractors
                    .AnyAsync(s => s.ID == id);
                if (!exists)
                    throw new InvalidOperationException(
                        "المورد المسجل المختار لم يعد موجودًا؛ حدّث القائمة واختر موردًا آخر أو «غير معروف».");
                return id;
            }

            // اسم حر/غير معروف: المورد النظامي الواحد، يُنشأ مرة واحدة.
            var existing = await _context.SuppliersOrContractors
                .Where(s => s.Name == UnknownSupplierName)
                .ToListAsync();
            var system = existing.FirstOrDefault(IsUnknownSystemSupplier);
            if (system != null)
                return system.ID;

            system = new SupplierOrContractor
            {
                Name = UnknownSupplierName,
                Type = SupplierType.Supplier.ToString(),
                Notes = UnknownSupplierMarker +
                        " — فواتيره دفعها العملاء مباشرة؛ لا مديونية على المكتب، " +
                        "والاسم النصي الحر محفوظ في ملاحظات كل فاتورة."
            };
            _context.SuppliersOrContractors.Add(system);
            await _context.SaveChangesAsync();
            return system.ID;
        }

        private static string BuildInvoiceNotes(QuickClientDirectMaterialInput input)
        {
            var parts = new List<string>
            {
                "إضافة سريعة من حساب العميل — خامات دفعها العميل مباشرة."
            };
            if (input.SupplierMode == QuickSupplierMode.FreeTextName)
                parts.Add($"المورد (اسم غير مسجل): {input.FreeTextSupplierName!.Trim()}");
            else if (input.SupplierMode == QuickSupplierMode.Unknown)
                parts.Add("المورد غير معروف.");
            if (!string.IsNullOrWhiteSpace(input.Notes))
                parts.Add(input.Notes.Trim());
            return string.Join(" ", parts);
        }

        /// <summary>نفس توليد صفحة المشتريات: أكبر لاحقة PI- رقمية + 1.</summary>
        private async Task<string> NextInvoiceNumberAsync()
        {
            int num = 0;
            foreach (string number in await _context.PurchaseInvoices
                         .Where(p => p.InvoiceNumber.StartsWith("PI-"))
                         .Select(p => p.InvoiceNumber)
                         .ToListAsync())
            {
                if (int.TryParse(number.Substring(3), out int parsed) && parsed > num)
                    num = parsed;
            }
            long reserved = await NumberSequenceAllocator
                .ReserveAsync(_context, 0,
                    "legacy:purchase-invoice-pi", 0, num + 1L);
            return $"PI-{reserved}";
        }
    }
}
