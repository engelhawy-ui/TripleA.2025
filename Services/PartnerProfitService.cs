// PartnerProfitService.cs
// [v02.16.00 — الشركاء] محرك توزيع أرباح الشركاء والحساب الجاري.
//
// تعريف الربح المعلن (يُكتب نصه في DefinitionNote كل توزيع):
// التوزيع على التحصيل الفعلي فقط، والمستحق غير المحصّل يُعرض
// منفصلًا (UndistributedReceivable) ولا يدخل الربح الموزّع.
//
// توزيع مشروع:
//   الإيراد المحصّل = تحصيلات أتعاب الإشراف المخصصة للأتعاب
//   (SupervisionFeeCollections, AllocatedTo=Fees) لعقد إشراف
//   المشروع، بتاريخ حركة العميل المرتبطة. إن لم يكن للمشروع
//   عقد إشراف: وارد/دفع عميل لعميل المشروع (IsClientRevenueType)
//   مع تحذير صريح أنه إيراد على مستوى العميل لا المشروع.
//   التكاليف المباشرة = مصروفات موقع المشروع التي دفعها المكتب
//   وتصنيفها تكلفة مشروع (PaidBy=Office, Kind=ProjectCost)؛
//   المبالغ نيابةً عن العميل (PassThrough) قابلة للاسترداد ليست
//   تكلفة، وما دفعه العميل مباشرة مالُه لا مال المكتب — كلاهما
//   خارج التكلفة ويُذكر مبلغه في التحذيرات إن وُجد.
//   المستحق غير المحصّل = استحقاقات أتعاب العقد حتى نهاية
//   الفترة ناقص المحصّل منها حتى نهايتها (لا يقل عن صفر).
//   مقابل عمل الشريك الشغّال لا يُخصم في توزيع المشروع (يُخصم
//   في توزيع الفترة فقط حتى لا يُخصم مرتين).
//
// توزيع فترة (المكتب كله):
//   الإيراد المحصّل = معاملات الدخل الموحدة في
//   FinancialSummaryService (وارد/إيداع/دفع عميل) — وتشمل
//   أتعاب الإشراف المحصّلة لأنها وارد/دفع عميل أصلًا.
//   التكاليف المباشرة = معاملات (مصروف/دفع مورد/تكلفة مشتريات)
//   + مصروفات مكتب بتصنيف «مكتب» (الشخصي خارج) + مصروفات مواقع
//   دفعها المكتب تكلفةَ مشروع + مقابل عمل الشركاء الشغّالين
//   النشطين متناسبًا مع أيام الفترة داخل كل شهر. خارج التكلفة
//   عمدًا: السحب (توزيع لا مصروف)، صندوق العهدة (مال ما زال
//   للمكتب)، مرآة استحقاق الأتعاب (غير نقدية)، ونوع «مصروف
//   مكتب» في المعاملات (مرآة جدول مصروفات المكتب المحسوب أصلًا
//   — حسابهما معًا ازدواج). يفترض التعريف عدم تسجيل نفس المصروف
//   في مصروفات الموقع والمعاملات معًا.
//   مقابل العمل مصروف قبل الربح: يُخصم من الربح ثم يُقيَّد
//   دائنًا في جاري الشريك الشغّال عند التثبيت، ولا تُخترع له
//   حركة خزينة — صرفه الفعلي يكون مسحوبات لاحقة. إن كان مقابل
//   العمل مسجلًا أصلًا كمصروف مكتب فسيُحسب مرتين؛ التحذير في
//   المعاينة صريح.
//   المستحق غير المحصّل = كل استحقاقات أتعاب الإشراف حتى نهاية
//   الفترة ناقص المحصّل منها (أتعاب الترخيص لا دفتر استحقاق
//   لها في البيانات القائمة فليست داخله).
//
// المصروفات العامة (Overhead) في النطاقين: نسبة مئوية من
// الإيراد المحصّل يحددها المستخدم عند المعاينة (صفر إن كانت
// مصروفات المكتب محسوبة أصلًا في تكاليف الفترة).
//
// التخصيص بين الشركاء بتواريخ الحركات لا بتناسب أعمى: تُقسَّم
// الفترة مقاطعَ عند حدود الدخول/الخروج (مشروع) أو تغيير الأسهم
// (فترة)، وربح كل مقطع من حركاته المؤرخة، فيخص الشريك ربحُ
// زمن عضويته/أسهمه فقط. نسب عضوية المشروع كما هي (مجموع أقل
// من 100% يترك جزءًا غير موزّع يُحذَّر منه)؛ أسهم الفترة تُطبَّع
// داخل كل مقطع إلى 100%. الخسارة (صافي سالب) تُوزَّع دفعة
// واحدة بأساسها المعلن: الأسهم/النسب مرجحة بالزمن، أو رأس
// المال (وإن كان صفرًا للجميع رجع للأسهم مع تحذير).
//
// عقد إشراف مشترك بين أكثر من مشروع: تحصيلاته لا تُنسب كاملة
// لكل مشروع. تُخصَّص بنسبة استحقاقات كل مشروع الموسومة به
// (SupervisionFeeAccrual.SiteProjectId) حتى نهاية الفترة مع
// تحذير صريح بالنسبة؛ وإن وُجدت استحقاقات غير موسومة بمشروع
// أو لا استحقاقات موسومة أصلًا تعذّر التخصيص الآمن فتُمنع
// المعاينة المضللة برسالة صريحة (وزّع فترة عامة أو وسّم
// الاستحقاقات بمشروعاتها أولًا).
//
// فواتير شراء المكتب المرتبطة بالمشروع (PurchaseInvoices:
// SiteProjectId = المشروع، أو عقد إشراف المشروع غير المشترك،
// وPayer=Office) تكلفة مشروع بتاريخ الفاتورة — إلا المسندة
// لبند أتعاب (شراء نيابة عن العميل): إجماليها مسترد منه خارج
// الربح، وأتعاب بندها المحصلة إيراد كغيرها. بلا ازدواج:
// فاتورة يطابقها مصروف موقع (نفس المشروع والتاريخ والمبلغ،
// دفعها المكتب تكلفةَ مشروع) تُحسب مرة واحدة عبر المصروف
// وتُستبعد الفاتورة مع تحذير بالمبلغ المستبعد. فواتير دفع
// العميل مباشرة خارجة (ليست تكلفة مكتب). في توزيع الفترة لا
// تُضاف الفواتير: تكلفتها داخلة أصلًا بمعاملة CostOfPurchase،
// وتُستبعد منها تكلفة فواتير النيابة المسندة لبند أتعاب،
// ويُستبعد من الإيراد استرداد النيابة المخصص
// (PassThroughRecoverable) حتى يبقى الربح أتعابًا محصلة فقط.
//
// مقابل العمل ورأس المال قيمتان حاليتان على صف الشريك بلا
// تاريخ سريان (لا جدول تاريخ لهما؛ إضافته ترحيل قاعدة ومزامنة
// مؤجل بقرار صريح — انظر PartnerModels): تعديلهما يسري على
// أي معاينة لاحقة ولو عن فترة ماضية لم تُقفل، ولا يمس توزيعًا
// مقفلًا. المعاينة تحذّر بذلك صراحة عند استخدام مقابل العمل،
// والواجهة تؤكد قبل تغييرهما.
//
// التثبيت يعيد حساب المعاينة لحظة التثبيت من البيانات الحالية
// ويقارنها بالمعاينة المعروضة: أي اختلاف مادي يرفض التثبيت
// ويطلب معاينة جديدة — لا يُثبَّت رقم تغيّر بعد العرض ولا
// يُستبدل صامتًا برقم لم يره المستخدم.
//
// التثبيت يقفل التوزيع ويقيّد الأنصبة ومقابل العمل في الحساب
// الجاري مرة واحدة، ويمنع توزيعًا مقفلًا متداخلًا لنفس المشروع
// أو لنفس نطاق الفترة. تداخل توزيع مشروع مع توزيع فترة يُحذَّر
// منه في المعاينة ولا يُمنع (قد يكون مقصودًا بترتيب آخر) —
// لكنه يعني توزيع نفس الربح مرتين إن لم يُنتبه.
//
// قواعد إضافية: لا تثبيت لفترة لم تنتهِ بعد (المعاينة وحدها
// مسموحة)، ولا مسحوب/تسوية بتاريخ مستقبلي. التسوية قيد جارٍ
// موقّع بسبب إلزامي وبصلاحية الشركاء، بلا حركة خزينة. مقابل
// العمل للشريك العامل فقط: إدخاله لصامت يُرفض (لا يُحفظ صامتًا
// ثم يُتجاهل). مطابقة فاتورة بمصروف موقع مستهلِكة: المصروف
// الواحد يطابق فاتورة واحدة فقط. تحميل المصروفات العامة لا
// يكون سالبًا أبدًا. صرف المسحوب من حساب رسمي فقط، والعهدة
// باسم صاحبها «عهدة {الاسم}» لا «عهدة» مجردة.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>سطر نصيب شريك في معاينة توزيع (قبل التثبيت).</summary>
    public sealed record PartnerDistributionPreviewLine(
        int PartnerId, string PartnerName, decimal SharePercent, decimal Amount);

    /// <summary>مقابل عمل شريك شغّال داخل فترة التوزيع (يُقيَّد دائنًا عند التثبيت).</summary>
    public sealed record PartnerWorkCompensationLine(
        int PartnerId, string PartnerName, decimal Amount);

    /// <summary>
    /// معاينة توزيع أرباح: عند CommitDistributionAsync تُعاد
    /// حسابها لحظة التثبيت وتُقارن بهذه الأرقام؛ اختلاف مادي
    /// يرفض التثبيت ويطلب معاينة جديدة (لا تثبيت لرقم تغيّر
    /// بعد العرض ولا استبدال صامت). تعريف
    /// الربح المطبق في DefinitionNote، وكل ملاحظة تستحق انتباه
    /// المستخدم في Warnings قبل التثبيت.
    /// </summary>
    public sealed record PartnerDistributionPreview
    {
        public PartnerDistributionScope Scope { get; init; }
        public int? ProjectId { get; init; }
        public DateTime From { get; init; }
        public DateTime To { get; init; }
        public decimal CollectedRevenue { get; init; }
        public decimal DirectCosts { get; init; }
        public decimal OverheadPercent { get; init; }
        public decimal OverheadAmount { get; init; }
        public decimal NetProfit { get; init; }
        public decimal UndistributedReceivable { get; init; }
        public IReadOnlyList<PartnerDistributionPreviewLine> Lines { get; init; }
            = Array.Empty<PartnerDistributionPreviewLine>();
        public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

        /// <summary>تعريف الربح المطبق فعليًا — يُحفظ في التوزيع المثبّت.</summary>
        public string DefinitionNote { get; init; } = string.Empty;

        /// <summary>أساس توزيع الخسارة الذي طُلبت به المعاينة.</summary>
        public PartnerLossBasis LossBasis { get; init; } = PartnerLossBasis.Shares;

        /// <summary>مقابل عمل الشغّالين داخل DirectCosts (توزيع الفترة فقط).</summary>
        public IReadOnlyList<PartnerWorkCompensationLine> WorkCompensationLines { get; init; }
            = Array.Empty<PartnerWorkCompensationLine>();
    }

    public class PartnerProfitService
    {
        private readonly AppDbContext _context;

        public PartnerProfitService(AppDbContext context)
            => _context = context ?? throw new ArgumentNullException(nameof(context));

        // ---------- صلاحيات (نمط طبقة الخدمات القائم) ----------

        private static void Require(AppPermission permission)
        {
            if (PermissionService.IsDeniedForLoggedInUser(permission))
                throw new PermissionDeniedException(permission,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, permission));
        }

        // ---------- الشركاء والأسهم ----------

        /// <summary>فحص مدخلات الشريك المشترك بين الإضافة والتعديل.</summary>
        private static string ValidatePartnerInputs(
            string name, PartnerKind kind, decimal shares,
            decimal workCompensationMonthly, decimal capitalAmount)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("اسم الشريك مطلوب.", nameof(name));
            if (shares < 0)
                throw new ArgumentException("الأسهم لا تكون سالبة.", nameof(shares));
            if (workCompensationMonthly < 0)
                throw new ArgumentException("مقابل العمل لا يكون سالبًا.",
                    nameof(workCompensationMonthly));
            if (capitalAmount < 0)
                throw new ArgumentException("رأس المال لا يكون سالبًا.",
                    nameof(capitalAmount));
            // مقابل العمل للعامل فقط: حفظه لصامت يتركه رقمًا
            // معروضًا لا يُخصم ولا يُقيَّد أبدًا، فيُرفض صراحة
            // بدل تصفيره صامتًا أو تجاهله.
            if (kind == PartnerKind.Silent && workCompensationMonthly > 0)
                throw new ArgumentException(
                    "الشريك الصامت بلا مقابل عمل: صفّر مقابل العمل أو غيّر نوعه إلى شريك عامل.",
                    nameof(workCompensationMonthly));
            return name.Trim();
        }

        /// <summary>
        /// منع تكرار اسم شريك نشط — في الإضافة والتعديل معًا —
        /// بمقارنة مطبّعة عربيًا (همزات/تاء مربوطة/مسافات) حتى
        /// لا يتكرر الشخص نفسه بصياغة قريبة. excludePartnerId
        /// يستثني الشريك نفسه عند تعديله.
        /// </summary>
        private async Task EnsurePartnerNameAvailableAsync(
            string trimmedName, int? excludePartnerId)
        {
            var wanted = ArabicTextNormalizer.Normalize(
                trimmedName, ArabicNormalizeOptions.Search);
            var activeNames = await _context.Partners
                .Where(p => p.IsActive
                            && (!excludePartnerId.HasValue
                                || p.Id != excludePartnerId.Value))
                .Select(p => p.Name)
                .ToListAsync();
            if (activeNames.Any(existing => ArabicTextNormalizer.Normalize(
                    existing, ArabicNormalizeOptions.Search) == wanted))
                throw new InvalidOperationException(
                    $"يوجد شريك نشط بالاسم نفسه «{trimmedName}» — تحقق حتى لا يتكرر الشريك.");
        }

        /// <summary>
        /// إضافة شريك مع فترة أسهمه الأولى سارية من effectiveFrom.
        /// shares قد تكون صفرًا (شريك مشروع فقط مثلًا). الحفظ
        /// واحد ذري: لا شريك بلا فترة أسهمه إن فشل الحفظ.
        /// </summary>
        public async Task<Partner> AddPartnerAsync(
            string name, PartnerKind kind, decimal shares,
            DateTime effectiveFrom, decimal workCompensationMonthly,
            decimal capitalAmount)
        {
            Require(AppPermission.ManagePartners);
            // خطة 4 مهمة 39: سجل الشريك (مديول الإدارة)
            // بسياسة صلاحية السجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Partners, "partner", "0",
                RecordAction.Create, AppPermission.ManagePartners,
                amount: capitalAmount);
            var trimmed = ValidatePartnerInputs(
                name, kind, shares, workCompensationMonthly, capitalAmount);
            await EnsurePartnerNameAvailableAsync(trimmed, null);

            var partner = new Partner
            {
                Name = trimmed,
                Kind = kind,
                WorkCompensationMonthly = workCompensationMonthly,
                CapitalAmount = capitalAmount,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            };
            _context.Partners.Add(partner);
            _context.PartnerSharePeriods.Add(new PartnerSharePeriod
            {
                Partner = partner,
                Shares = shares,
                EffectiveFrom = effectiveFrom.Date,
                EffectiveTo = null
            });
            await _context.SaveChangesAsync();
            return partner;
        }

        /// <summary>
        /// تعديل شريك قائم (اسم/نوع/مقابل عمل/رأس مال) مع أسهمه
        /// بسريانها في حفظ واحد ذري: أي رفض (اسم مكرر، مقابل
        /// عمل لصامت) يترك الشريك وأسهمه كما كانا تمامًا، فلا
        /// تتغير الأسهم ثم يفشل تعديل الاسم أو العكس.
        /// </summary>
        public async Task<Partner> UpdatePartnerAsync(
            int partnerId, string name, PartnerKind kind, decimal shares,
            DateTime effectiveFrom, decimal workCompensationMonthly,
            decimal capitalAmount)
        {
            Require(AppPermission.ManagePartners);
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Partners, "partner",
                partnerId.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit, AppPermission.ManagePartners,
                amount: capitalAmount);
            var trimmed = ValidatePartnerInputs(
                name, kind, shares, workCompensationMonthly, capitalAmount);
            var partner = await _context.Partners.FindAsync(partnerId)
                ?? throw new InvalidOperationException("الشريك غير موجود.");
            await EnsurePartnerNameAvailableAsync(trimmed, partnerId);

            await ApplyShareChangeAsync(partner, shares, effectiveFrom);
            partner.Name = trimmed;
            partner.Kind = kind;
            partner.WorkCompensationMonthly = workCompensationMonthly;
            partner.CapitalAmount = capitalAmount;
            partner.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return partner;
        }

        /// <summary>
        /// تغيير أسهم شريك من تاريخ سريان: تُغلق الفترة السارية
        /// قبله وتُفتح فترة جديدة، مع الحفاظ على أي تغيير مستقبلي
        /// مجدول بعد التاريخ. التوزيعات المقفلة لقطات لا تُمس.
        /// تغيير في نفس يوم بدء فترة قائمة يصحّح أسهمها.
        /// </summary>
        public async Task ChangeSharesAsync(
            int partnerId, decimal newShares, DateTime effectiveFrom)
        {
            Require(AppPermission.ManagePartners);
            if (newShares < 0)
                throw new ArgumentException("الأسهم لا تكون سالبة.", nameof(newShares));
            var partner = await _context.Partners.FindAsync(partnerId)
                ?? throw new InvalidOperationException("الشريك غير موجود.");
            await ApplyShareChangeAsync(partner, newShares, effectiveFrom);
            await _context.SaveChangesAsync();
        }

        /// <summary>
        /// تجهيز تغيير الأسهم على الكيانات المتتبعة بلا حفظ —
        /// الحفظ على المستدعي حتى يدخل تغيير الأسهم وتعديل
        /// الشريك في معاملة ذرية واحدة عند UpdatePartnerAsync.
        /// </summary>
        private async Task ApplyShareChangeAsync(
            Partner partner, decimal newShares, DateTime effectiveFrom)
        {
            var from = effectiveFrom.Date;
            var periods = await _context.PartnerSharePeriods
                .Where(s => s.PartnerId == partner.Id)
                .OrderBy(s => s.EffectiveFrom)
                .ToListAsync();

            var sameDay = periods.FirstOrDefault(s => s.EffectiveFrom == from);
            if (sameDay != null)
            {
                sameDay.Shares = newShares;
                sameDay.UpdatedAtUtc = DateTime.UtcNow;
                return;
            }

            var covering = periods.FirstOrDefault(s =>
                s.EffectiveFrom < from
                && (s.EffectiveTo == null || s.EffectiveTo.Value > from));
            var next = periods.FirstOrDefault(s => s.EffectiveFrom > from);

            DateTime? newTo = covering?.EffectiveTo ?? next?.EffectiveFrom;
            if (covering != null)
            {
                covering.EffectiveTo = from;
                covering.UpdatedAtUtc = DateTime.UtcNow;
            }
            _context.PartnerSharePeriods.Add(new PartnerSharePeriod
            {
                PartnerId = partner.Id,
                Shares = newShares,
                EffectiveFrom = from,
                EffectiveTo = newTo
            });
        }

        /// <summary>
        /// حالة عضوية مشروع في يوم: لم تبدأ بعد إن كان الدخول
        /// مستقبليًا (عضوية مجدولة لا قائمة)، ومنتهية بعد يوم
        /// الخروج الشامل، وقائمة فيما بينهما.
        /// </summary>
        public static string MembershipStatusText(
            DateTime joinedAt, DateTime? leftAt, DateTime today)
        {
            if (joinedAt.Date > today.Date)
                return "عضوية لم تبدأ بعد";
            if (leftAt.HasValue && leftAt.Value.Date < today.Date)
                return "عضوية منتهية";
            return "عضوية قائمة";
        }

        /// <summary>
        /// أسهم الشريك السارية في تاريخ (صفر إن لم تكن له فترة
        /// تغطيه). Async لأنها قراءة قاعدة بيانات كسائر الخدمة.
        /// </summary>
        public async Task<decimal> SharesAtAsync(int partnerId, DateTime date)
        {
            Require(AppPermission.ManagePartners);
            var day = date.Date;
            var period = await _context.PartnerSharePeriods
                .Where(s => s.PartnerId == partnerId
                            && s.EffectiveFrom <= day
                            && (s.EffectiveTo == null || s.EffectiveTo.Value > day))
                .OrderByDescending(s => s.EffectiveFrom)
                .FirstOrDefaultAsync();
            return period?.Shares ?? 0m;
        }

        // ---------- عضويات المشروع ----------

        /// <summary>
        /// إضافة عضوية شريك في مشروع بنسبة مئوية. يتحقق: لا تداخل
        /// لعضويتين لنفس الشريك في نفس المشروع، ومجموع نسب
        /// الأعضاء لا يتجاوز 100% في أي يوم من فترة العضوية
        /// (فحص مقطعي دقيق لا جمع أعمى للمتداخلات).
        /// </summary>
        public async Task<PartnerProjectMembership> AddMembershipAsync(
            int partnerId, int projectId, decimal sharePercent,
            DateTime joinedAt, DateTime? leftAt = null)
        {
            Require(AppPermission.ManagePartners);
            if (sharePercent <= 0 || sharePercent > 100)
                throw new ArgumentException(
                    "نسبة العضوية نقاط مئوية أكبر من صفر وحتى 100.", nameof(sharePercent));
            var joined = joinedAt.Date;
            var left = leftAt?.Date;
            if (left.HasValue && left.Value < joined)
                throw new ArgumentException(
                    "تاريخ الخروج قبل تاريخ الدخول.", nameof(leftAt));

            var partner = await _context.Partners.FindAsync(partnerId)
                ?? throw new InvalidOperationException("الشريك غير موجود.");
            if (!partner.IsActive)
                throw new InvalidOperationException(
                    $"الشريك «{partner.Name}» غير نشط — فعّله قبل إضافة عضوية جديدة.");
            if (!await _context.SiteProjects.AnyAsync(p => p.Id == projectId))
                throw new InvalidOperationException("المشروع غير موجود.");

            var existing = await _context.PartnerProjectMemberships
                .Where(m => m.SiteProjectId == projectId)
                .ToListAsync();

            bool Overlaps(PartnerProjectMembership m) =>
                m.JoinedAt.Date <= (left ?? DateTime.MaxValue.Date)
                && joined <= (m.LeftAt?.Date ?? DateTime.MaxValue.Date);

            if (existing.Any(m => m.PartnerId == partnerId && Overlaps(m)))
                throw new InvalidOperationException(
                    "للشريك عضوية متداخلة في هذا المشروع أصلًا — عدّلها أو أغلقها أولًا.");

            // فحص المجموع مقطعيًا: حدود كل العضويات المتداخلة.
            var boundaries = new SortedSet<DateTime> { joined };
            foreach (var m in existing.Where(Overlaps))
            {
                if (m.JoinedAt.Date > joined
                    && m.JoinedAt.Date <= (left ?? DateTime.MaxValue.Date))
                    boundaries.Add(m.JoinedAt.Date);
                var afterLeft = m.LeftAt?.Date.AddDays(1);
                if (afterLeft.HasValue && afterLeft.Value > joined
                    && afterLeft.Value <= (left ?? DateTime.MaxValue.Date))
                    boundaries.Add(afterLeft.Value);
            }
            foreach (var day in boundaries)
            {
                decimal sum = sharePercent + existing
                    .Where(m => m.JoinedAt.Date <= day
                                && (m.LeftAt == null || m.LeftAt.Value.Date >= day))
                    .Sum(m => m.SharePercent);
                if (sum > 100m)
                    throw new InvalidOperationException(
                        $"مجموع نسب أعضاء المشروع يتجاوز 100% في {day:yyyy-MM-dd} " +
                        $"(يصبح {sum:0.##}%) — خفّض النسبة أو عدّل عضويات قائمة.");
            }

            var membership = new PartnerProjectMembership
            {
                PartnerId = partnerId,
                SiteProjectId = projectId,
                SharePercent = sharePercent,
                JoinedAt = joined,
                LeftAt = left
            };
            _context.PartnerProjectMemberships.Add(membership);
            await _context.SaveChangesAsync();
            return membership;
        }

        // ---------- المعاينة ----------

        private sealed record Movement(DateTime Date, decimal Revenue, decimal Cost);

        private static void ValidatePeriod(DateTime from, DateTime to, decimal overheadPercent)
        {
            if (to.Date < from.Date)
                throw new ArgumentException("نهاية الفترة قبل بدايتها.", nameof(to));
            if (overheadPercent < 0 || overheadPercent > 100)
                throw new ArgumentException(
                    "نسبة المصروفات العامة نقاط مئوية بين صفر و100.",
                    nameof(overheadPercent));
        }

        /// <summary>معاينة توزيع ربح مشروع — التعريف في رأس الملف.</summary>
        public async Task<PartnerDistributionPreview> PreviewProjectAsync(
            int projectId, DateTime from, DateTime to, decimal overheadPercent,
            PartnerLossBasis lossBasis = PartnerLossBasis.Shares)
        {
            Require(AppPermission.ManagePartners);
            ValidatePeriod(from, to, overheadPercent);
            from = from.Date; to = to.Date;
            var endExclusive = to.AddDays(1);
            var warnings = new List<string>();

            var project = await _context.SiteProjects.FindAsync(projectId)
                ?? throw new InvalidOperationException("المشروع غير موجود.");
            if (project.IsArchived)
                warnings.Add(
                    $"المشروع «{(string.IsNullOrWhiteSpace(project.ProjectName) ? $"مشروع #{project.Id}" : project.ProjectName.Trim())}» " +
                    "مؤرشف: التوزيع ممكن لتسوية ربحه النهائي، وسيظهر موسومًا " +
                    "«(مؤرشف)» في التوزيعات والتقارير حتى لا يختلط بمشروع قائم.");

            var movements = new List<Movement>();
            decimal receivable;
            string revenueDefinition;

            bool sharedContract = false;
            if (project.SupervisionContractId.HasValue)
            {
                int contractId = project.SupervisionContractId.Value;
                // عقد مشترك بين مشروعين فأكثر: تحصيلاته للعقد كله
                // لا لهذا المشروع وحده — تخصيص آمن أو منع (رأس الملف).
                var contractProjectIds = await _context.SiteProjects
                    .Where(p => p.SupervisionContractId == contractId)
                    .Select(p => p.Id).ToListAsync();
                sharedContract = contractProjectIds.Count > 1;

                var collections = await _context.SupervisionFeeCollections
                    .Where(c => c.SupervisionContractId == contractId
                                && c.AllocatedTo == SupervisionCollectionAllocation.Fees)
                    .Join(_context.Transactions,
                        c => c.TransactionId, t => t.ID,
                        (c, t) => new { c.Amount, t.Date })
                    .ToListAsync();
                var accrualRows = FinancialSummaryService
                    .DeduplicateChangeOrderAccruals(
                        await _context.SupervisionFeeAccruals
                            .Where(a => a.SupervisionContractId
                                            == contractId
                                        && a.CreatedAt < endExclusive)
                            .ToListAsync())
                    .Select(a => new { a.SiteProjectId, a.Amount })
                    .ToList();
                decimal accrued = accrualRows.Sum(a => a.Amount);

                // حصة هذا المشروع من تحصيلات العقد: 1 إن لم يكن
                // مشتركًا؛ وإن كان مشتركًا فنسبة استحقاقاته
                // الموسومة به من مجموع الموسومة، بشرط ألا توجد
                // استحقاقات غير موسومة تخفي مشروعها.
                decimal allocationShare = 1m;
                decimal projectAccrued = accrued;
                if (sharedContract)
                {
                    decimal untagged = accrualRows
                        .Where(a => !a.SiteProjectId.HasValue)
                        .Sum(a => a.Amount);
                    decimal taggedTotal = accrualRows
                        .Where(a => a.SiteProjectId.HasValue)
                        .Sum(a => a.Amount);
                    projectAccrued = accrualRows
                        .Where(a => a.SiteProjectId == projectId)
                        .Sum(a => a.Amount);
                    if (untagged != 0 || taggedTotal <= 0)
                        throw new InvalidOperationException(
                            "عقد الإشراف مشترك بين أكثر من مشروع، وتحصيلاته لا تُنسب " +
                            "كاملة لهذا المشروع. تعذّر التخصيص الآمن: " +
                            (untagged != 0
                                ? $"استحقاقات بمبلغ {untagged:0.00} غير موسومة بمشروع. "
                                : "لا استحقاقات موسومة بمشروعات العقد حتى نهاية الفترة. ") +
                            "وسّم استحقاقات العقد بمشروعاتها أولًا، أو وزّع فترة عامة " +
                            "للمكتب كله بدل توزيع مشروع مضلّل.");
                    allocationShare = projectAccrued / taggedTotal;
                    warnings.Add(
                        $"⚠️ عقد الإشراف مشترك بين {contractProjectIds.Count} مشروعات: " +
                        $"خُصّص لهذا المشروع {allocationShare * 100m:0.##}% من تحصيلات " +
                        "العقد بنسبة استحقاقاته الموسومة به حتى نهاية الفترة — " +
                        "لا التحصيلات كاملة. راجع النسبة قبل التثبيت.");
                }

                movements.AddRange(collections
                    .Where(c => c.Date >= from && c.Date < endExclusive)
                    .Select(c => new Movement(
                        c.Date.Date, c.Amount * allocationShare, 0m)));

                decimal collectedToDate = collections
                    .Where(c => c.Date < endExclusive)
                    .Sum(c => c.Amount) * allocationShare;
                receivable = projectAccrued - collectedToDate;
                if (receivable < 0)
                {
                    warnings.Add(
                        $"المحصّل من أتعاب عقد الإشراف حتى نهاية الفترة أكبر من المستحق " +
                        $"بمبلغ {-receivable:0.00} — المستحق غير المحصّل معروض صفرًا، راجع الاستحقاقات.");
                    receivable = 0m;
                }
                revenueDefinition = sharedContract
                    ? "الإيراد المحصّل: حصة المشروع المخصصة من تحصيلات أتعاب عقد " +
                      "إشراف مشترك بين أكثر من مشروع، بنسبة استحقاقات المشروع " +
                      "الموسومة به حتى نهاية الفترة (النسبة في التحذيرات). " +
                      "المستحق غير المحصّل: استحقاقات المشروع ناقص حصته من " +
                      "المحصّل، معروض منفصلًا خارج الربح."
                    : "الإيراد المحصّل: تحصيلات أتعاب عقد إشراف المشروع المخصصة للأتعاب " +
                      "بتاريخ حركة العميل. المستحق غير المحصّل: استحقاقات العقد حتى نهاية " +
                      "الفترة ناقص المحصّل منها، معروض منفصلًا خارج الربح.";
            }
            else
            {
                var clientRevenue = await _context.Transactions
                    .Where(t => t.ClientId == project.ClientId
                                && t.Date >= from && t.Date < endExclusive
                                && (t.Type == TransactionType.Income
                                    || t.Type == TransactionType.CustomerPayment))
                    .Select(t => new { t.Date, t.Amount })
                    .ToListAsync();
                movements.AddRange(clientRevenue
                    .Select(t => new Movement(t.Date.Date, t.Amount, 0m)));
                receivable = 0m;
                warnings.Add(
                    "المشروع بلا عقد إشراف مرتبط: الإيراد وارد/دفع عميل على مستوى عميل " +
                    "المشروع كله وقد يشمل أعمالًا أخرى له، والمستحق غير المحصّل غير " +
                    "معروف من البيانات (معروض صفرًا لا يعني أنه صفر فعلًا).");
                revenueDefinition =
                    "الإيراد المحصّل: وارد/دفع عميل لعميل المشروع (لا عقد إشراف مرتبط " +
                    "بالمشروع، فالإيراد على مستوى العميل). المستحق غير المحصّل غير معروف.";
            }

            var expenses = await _context.SiteProjectExpenses
                .Where(e => e.SiteProjectId == projectId
                            && e.Date >= from && e.Date < endExclusive)
                .OrderBy(e => e.Date).ThenBy(e => e.Id)
                .Select(e => new
                {
                    e.Id, e.Date, e.Amount, e.PaidBy, e.ExpenseKind
                })
                .ToListAsync();
            movements.AddRange(expenses
                .Where(e => e.PaidBy == SiteExpensePaidBy.Office
                            && e.ExpenseKind == SiteExpenseKind.ProjectCost)
                .Select(e => new Movement(e.Date.Date, 0m, e.Amount)));
            decimal passThrough = expenses
                .Where(e => e.ExpenseKind == SiteExpenseKind.PassThrough)
                .Sum(e => e.Amount);
            if (passThrough != 0)
                warnings.Add(
                    $"مبالغ نيابةً عن العميل بمبلغ {passThrough:0.00} خارج التكلفة " +
                    "(قابلة للاسترداد منه، ليست تكلفة مكتب).");
            decimal clientDirect = expenses
                .Where(e => e.PaidBy == SiteExpensePaidBy.ClientDirect
                            && e.ExpenseKind == SiteExpenseKind.ProjectCost)
                .Sum(e => e.Amount);
            if (clientDirect != 0)
                warnings.Add(
                    $"تكاليف دفعها العميل مباشرة بمبلغ {clientDirect:0.00} خارج تكلفة المكتب.");

            // فواتير شراء المكتب للمشروع تكلفة مشروع (رأس الملف):
            // مرتبطة بالمشروع نفسه، أو بعقد إشرافه إن لم يكن
            // مشتركًا (المشتركة بلا ربط مشروع لا تُنسب تخمينًا).
            var officeInvoices = await _context.PurchaseInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.Office
                             && pi.InvoiceDate >= from
                             && pi.InvoiceDate < endExclusive
                             && (pi.SiteProjectId == projectId
                                 || (pi.SiteProjectId == null
                                     && project.SupervisionContractId.HasValue
                                     && pi.SupervisionContractId
                                         == project.SupervisionContractId)))
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID)
                .Select(pi => new
                {
                    pi.ID, pi.InvoiceNumber, pi.InvoiceDate,
                    pi.TotalAmount, pi.SiteProjectId, pi.FeeItemId
                })
                .ToListAsync();
            decimal invoiceCostAdded = 0m, invoiceCostDeduped = 0m, onBehalfExcluded = 0m;
            // مطابقة مستهلِكة: مصروف الموقع الواحد يطابق فاتورة
            // واحدة فقط، ففاتورتان بنفس التاريخ والمبلغ ومصروف
            // واحد تعنيان شراءين لا شراءً واحدًا مكررًا مرتين.
            var consumedExpenseIds = new HashSet<int>();
            foreach (var invoice in officeInvoices)
            {
                // شراء نيابة عن العميل مسند لبند أتعاب: إجماليه مسترد
                // منه خارج الربح، لا تكلفة مشروع.
                if (invoice.FeeItemId.HasValue)
                {
                    onBehalfExcluded += invoice.TotalAmount;
                    continue;
                }
                if (invoice.SiteProjectId == null && sharedContract)
                {
                    warnings.Add(
                        $"فاتورة شراء مكتب رقم {invoice.InvoiceNumber} بمبلغ " +
                        $"{invoice.TotalAmount:0.00} مرتبطة بعقد الإشراف المشترك " +
                        "بلا مشروع محدد — لم تدخل تكلفة هذا المشروع حتى لا تُنسب " +
                        "تخمينًا؛ اربطها بمشروعها من صفحة المشتريات.");
                    continue;
                }
                // بلا ازدواج: نفس الشراء مسجل مصروف موقع أيضًا
                // (نفس التاريخ والمبلغ، دفعها المكتب تكلفة مشروع)
                // يُحسب مرة واحدة عبر المصروف — والمصروف يُستهلك
                // بهذه المطابقة فلا يغطي فاتورة ثانية مماثلة.
                var matchedExpense = expenses.FirstOrDefault(e =>
                    !consumedExpenseIds.Contains(e.Id)
                    && e.PaidBy == SiteExpensePaidBy.Office
                    && e.ExpenseKind == SiteExpenseKind.ProjectCost
                    && e.Date.Date == invoice.InvoiceDate.Date
                    && e.Amount == invoice.TotalAmount);
                if (matchedExpense != null)
                {
                    consumedExpenseIds.Add(matchedExpense.Id);
                    invoiceCostDeduped += invoice.TotalAmount;
                    continue;
                }
                movements.Add(new Movement(
                    invoice.InvoiceDate.Date, 0m, invoice.TotalAmount));
                invoiceCostAdded += invoice.TotalAmount;
            }
            if (onBehalfExcluded != 0)
                warnings.Add(
                    $"مشتريات نيابة عن العميل مسندة لبند أتعاب بمبلغ {onBehalfExcluded:0.00} " +
                    "خارج التكلفة والربح (مستردة من العميل)؛ أتعاب بندها المحصلة وحدها إيراد.");
            if (invoiceCostAdded != 0)
                warnings.Add(
                    $"فواتير شراء مكتب مرتبطة بالمشروع بمبلغ {invoiceCostAdded:0.00} " +
                    "داخلة في التكلفة المباشرة بتاريخ الفاتورة.");
            if (invoiceCostDeduped != 0)
                warnings.Add(
                    $"فواتير شراء مكتب بمبلغ {invoiceCostDeduped:0.00} يطابقها مصروف " +
                    "موقع بنفس التاريخ والمبلغ — حُسبت مرة واحدة عبر مصروف الموقع " +
                    "منعًا للازدواج، وكل مصروف يطابق فاتورة واحدة فقط. " +
                    "إن كانت مشتريات مختلفة فعلًا فراجع التسجيل.");

            var memberships = await _context.PartnerProjectMemberships
                .Where(m => m.SiteProjectId == projectId
                            && m.JoinedAt < endExclusive
                            && (m.LeftAt == null || m.LeftAt.Value >= from))
                .ToListAsync();
            var partnerIds = memberships.Select(m => m.PartnerId).Distinct().ToList();
            var partners = await _context.Partners
                .Where(p => partnerIds.Contains(p.Id)).ToListAsync();
            if (memberships.Count == 0)
                warnings.Add("لا أعضاء شركاء في هذا المشروع داخل الفترة — لا أنصبة تُوزّع.");

            var boundaries = new SortedSet<DateTime> { from, endExclusive };
            foreach (var m in memberships)
            {
                if (m.JoinedAt.Date > from && m.JoinedAt.Date < endExclusive)
                    boundaries.Add(m.JoinedAt.Date);
                var afterLeft = m.LeftAt?.Date.AddDays(1);
                if (afterLeft.HasValue && afterLeft.Value > from
                    && afterLeft.Value < endExclusive)
                    boundaries.Add(afterLeft.Value);
            }

            decimal PercentAt(int partnerId, DateTime day) => memberships
                .Where(m => m.PartnerId == partnerId
                            && m.JoinedAt.Date <= day
                            && (m.LeftAt == null || m.LeftAt.Value.Date >= day))
                .Sum(m => m.SharePercent);

            decimal LossWeightShares(int partnerId) => memberships
                .Where(m => m.PartnerId == partnerId)
                .Sum(m => m.SharePercent * OverlapDays(
                    m.JoinedAt.Date, m.LeftAt?.Date, from, to));

            var definition =
                revenueDefinition +
                " التكاليف المباشرة: مصروفات موقع المشروع التي دفعها المكتب تكلفةَ " +
                "مشروع + فواتير شراء المكتب المرتبطة بالمشروع غير المسندة لبند " +
                "أتعاب (بلا ازدواج مع مصروف موقع مطابق)؛ مشتريات النيابة " +
                "المسندة لبند مستردة خارج الربح. المصروفات العامة نسبة من الإيراد المحصّل. " +
                "مقابل عمل الشغّال " +
                "لا يُخصم هنا (يُخصم في توزيع الفترة). التخصيص بتواريخ الحركات: ربح " +
                "زمن العضوية فقط يخص العضو.";

            return await BuildPreviewAsync(
                PartnerDistributionScope.Project, projectId, from, to,
                overheadPercent, lossBasis, movements, receivable,
                partners, boundaries.ToList(), PercentAt, LossWeightShares,
                Array.Empty<PartnerWorkCompensationLine>(),
                definition, warnings);
        }

        /// <summary>معاينة توزيع ربح فترة للمكتب كله — التعريف في رأس الملف.</summary>
        public async Task<PartnerDistributionPreview> PreviewPeriodAsync(
            DateTime from, DateTime to, decimal overheadPercent,
            PartnerLossBasis lossBasis = PartnerLossBasis.Shares)
        {
            Require(AppPermission.ManagePartners);
            ValidatePeriod(from, to, overheadPercent);
            from = from.Date; to = to.Date;
            var endExclusive = to.AddDays(1);
            var warnings = new List<string>();
            var movements = new List<Movement>();

            var incomeTypes = FinancialSummaryService.IncomeTypes;
            var revenue = await _context.Transactions
                .Where(t => incomeTypes.Contains(t.Type)
                            && t.Date >= from && t.Date < endExclusive)
                .Select(t => new { t.Date, t.Amount }).ToListAsync();
            movements.AddRange(revenue.Select(
                t => new Movement(t.Date.Date, t.Amount, 0m)));

            // استرداد مبالغ النيابة ليس إيرادًا: يُخصم من وارد الفترة
            // بتاريخ حركته، فيبقى الإيراد أتعابًا محصلة وغيرها.
            var recoverableCollections = await _context.SupervisionFeeCollections
                .Where(c => c.AllocatedTo
                            == SupervisionCollectionAllocation.PassThroughRecoverable)
                .Join(_context.Transactions,
                    c => c.TransactionId, t => t.ID,
                    (c, t) => new { c.Amount, t.Date })
                .Where(x => x.Date >= from && x.Date < endExclusive)
                .ToListAsync();
            if (recoverableCollections.Count > 0)
            {
                movements.AddRange(recoverableCollections.Select(
                    x => new Movement(x.Date.Date, -x.Amount, 0m)));
                warnings.Add(
                    $"استرداد مبالغ نيابة عن العملاء بمبلغ {recoverableCollections.Sum(x => x.Amount):0.00} " +
                    "مستبعد من إيراد الفترة (ليس ربحًا)؛ تأكد أن كل استرداد مخصص " +
                    "كاسترداد نيابة في عقد إشرافه وإلا بقي داخل الإيراد.");
            }

            var costTypes = new[]
            {
                TransactionType.Expense, TransactionType.PaySupplier,
                TransactionType.CostOfPurchase
            };
            var onBehalfInvoiceIds = await _context.PurchaseInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.Office
                             && pi.FeeItemId.HasValue)
                .Select(pi => pi.ID).ToListAsync();
            var txCosts = await _context.Transactions
                .Where(t => costTypes.Contains(t.Type)
                            && t.Date >= from && t.Date < endExclusive
                            && !(t.Type == TransactionType.CostOfPurchase
                                 && t.PurchaseInvoiceId.HasValue
                                 && onBehalfInvoiceIds.Contains(t.PurchaseInvoiceId.Value)))
                .Select(t => new { t.Date, t.Amount }).ToListAsync();
            movements.AddRange(txCosts.Select(
                t => new Movement(t.Date.Date, 0m, t.Amount)));

            var officeExpenses = await _context.OfficeExpenses
                .Where(e => e.ExpenseType == "مكتب"
                            && e.Date >= from && e.Date < endExclusive)
                .Select(e => new { e.Date, e.Amount }).ToListAsync();
            movements.AddRange(officeExpenses.Select(
                e => new Movement(e.Date.Date, 0m, e.Amount)));

            var siteCosts = await _context.SiteProjectExpenses
                .Where(e => e.PaidBy == SiteExpensePaidBy.Office
                            && e.ExpenseKind == SiteExpenseKind.ProjectCost
                            && e.Date >= from && e.Date < endExclusive)
                .Select(e => new { e.Date, e.Amount }).ToListAsync();
            movements.AddRange(siteCosts.Select(
                e => new Movement(e.Date.Date, 0m, e.Amount)));

            // مقابل عمل الشغّالين النشطين: مصروف قبل الربح، متناسب
            // مع أيام الفترة داخل كل شهر، ويُقيَّد دائنًا عند التثبيت.
            var workingPartners = await _context.Partners
                .Where(p => p.IsActive && p.Kind == PartnerKind.Working
                            && p.WorkCompensationMonthly > 0)
                .ToListAsync();
            var workCompLines = workingPartners
                .Select(p => new PartnerWorkCompensationLine(
                    p.Id, p.Name,
                    Round2(p.WorkCompensationMonthly * MonthFraction(from, to))))
                .Where(l => l.Amount != 0)
                .ToList();
            // بيانات قديمة: مقابل عمل مسجل لشريك صامت لا يدخل
            // الحساب (الصامت بلا مقابل عمل) — يُقال صراحة بدل
            // تجاهله صامتًا، والإدخال الجديد له مرفوض أصلًا.
            var silentWithCompensation = await _context.Partners
                .Where(p => p.IsActive && p.Kind == PartnerKind.Silent
                            && p.WorkCompensationMonthly > 0)
                .Select(p => new { p.Name, p.WorkCompensationMonthly })
                .ToListAsync();
            foreach (var silent in silentWithCompensation)
                warnings.Add(
                    $"الشريك الصامت «{silent.Name}» له مقابل عمل مسجل " +
                    $"{silent.WorkCompensationMonthly:0.00} شهريًا — لم يُخصم ولم يُقيَّد " +
                    "لأنه صامت. صفّره من تبويب الشركاء أو غيّر نوعه إلى عامل إن كان يستحقه فعلًا.");
            if (workCompLines.Count > 0)
                warnings.Add(
                    "مقابل عمل الشركاء الشغّالين محسوب مصروفًا قبل الربح وسيُقيَّد " +
                    "دائنًا في جاريهم عند التثبيت بلا حركة خزينة. إن كان مسجلًا أصلًا " +
                    "كمصروف مكتب (راتب) فهو محسوب مرتين — راجع قبل التثبيت. " +
                    "تنبيه: مقابل العمل قيمة حالية على صف الشريك بلا تاريخ سريان، " +
                    "فتُطبق كما هي على هذه الفترة ولو كانت ماضية — تأكد أنه كان " +
                    "المعدل الساري زمنها، فتعديله اليوم يغيّر معاينة فترة لم تُقفل.");
            if (overheadPercent > 0 && officeExpenses.Count > 0)
                warnings.Add(
                    "نسبة مصروفات عامة فوق مصروفات مكتب محسوبة أصلًا في التكاليف — " +
                    "تأكد أنها ليست ازدواجًا، أو اجعل النسبة صفرًا.");

            decimal accrued = FinancialSummaryService
                .DeduplicateChangeOrderAccruals(
                    await _context.SupervisionFeeAccruals
                        .Where(a => a.CreatedAt < endExclusive)
                        .ToListAsync())
                .Sum(a => a.Amount);
            decimal collectedFees = await _context.SupervisionFeeCollections
                .Where(c => c.AllocatedTo == SupervisionCollectionAllocation.Fees)
                .Join(_context.Transactions,
                    c => c.TransactionId, t => t.ID,
                    (c, t) => new { c.Amount, t.Date })
                .Where(x => x.Date < endExclusive)
                .SumAsync(x => (decimal?)x.Amount) ?? 0m;
            decimal receivable = accrued - collectedFees;
            if (receivable < 0)
            {
                warnings.Add(
                    $"المحصّل من أتعاب الإشراف حتى نهاية الفترة أكبر من المستحق بمبلغ " +
                    $"{-receivable:0.00} — المستحق غير المحصّل معروض صفرًا.");
                receivable = 0m;
            }

            var sharePeriods = await _context.PartnerSharePeriods
                .Where(s => s.EffectiveFrom < endExclusive
                            && (s.EffectiveTo == null || s.EffectiveTo.Value > from))
                .ToListAsync();
            var partnerIds = sharePeriods.Select(s => s.PartnerId)
                .Union(workCompLines.Select(l => l.PartnerId))
                .Distinct().ToList();
            var partners = await _context.Partners
                .Where(p => partnerIds.Contains(p.Id)).ToListAsync();
            if (sharePeriods.All(s => s.Shares <= 0))
                warnings.Add("لا أسهم سارية لأي شريك داخل الفترة — لا أنصبة تُوزّع.");

            var boundaries = new SortedSet<DateTime> { from, endExclusive };
            foreach (var s in sharePeriods)
            {
                if (s.EffectiveFrom.Date > from && s.EffectiveFrom.Date < endExclusive)
                    boundaries.Add(s.EffectiveFrom.Date);
                if (s.EffectiveTo.HasValue && s.EffectiveTo.Value.Date > from
                    && s.EffectiveTo.Value.Date < endExclusive)
                    boundaries.Add(s.EffectiveTo.Value.Date);
            }

            decimal SharesAtDay(int partnerId, DateTime day) => sharePeriods
                .Where(s => s.PartnerId == partnerId
                            && s.EffectiveFrom.Date <= day
                            && (s.EffectiveTo == null || s.EffectiveTo.Value.Date > day))
                .OrderByDescending(s => s.EffectiveFrom)
                .Select(s => s.Shares).FirstOrDefault();

            // نسبة الشريك داخل مقطع = أسهمه ÷ مجموع أسهم المقطع.
            decimal PercentAt(int partnerId, DateTime day)
            {
                decimal total = partners.Sum(p => SharesAtDay(p.Id, day));
                return total <= 0 ? 0m : SharesAtDay(partnerId, day) / total * 100m;
            }

            decimal LossWeightShares(int partnerId) => sharePeriods
                .Where(s => s.PartnerId == partnerId)
                .Sum(s => s.Shares * OverlapDays(
                    s.EffectiveFrom.Date,
                    s.EffectiveTo?.Date.AddDays(-1), from, to));

            var definition =
                "الإيراد المحصّل: معاملات وارد/إيداع/دفع عميل (تشمل أتعاب الإشراف " +
                "المحصّلة) ناقص استرداد مبالغ النيابة المخصص. التكاليف المباشرة: " +
                "معاملات مصروف/دفع مورد/تكلفة مشتريات عدا فواتير النيابة المسندة لبند أتعاب " +
                "+ مصروفات مكتب بتصنيف «مكتب» + مصروفات مواقع دفعها المكتب تكلفةَ " +
                "مشروع + مقابل عمل الشركاء الشغّالين متناسبًا مع الفترة (مصروف قبل " +
                "الربح يُقيَّد دائنًا في جاريهم عند التثبيت). خارج التكلفة: السحب " +
                "وصندوق العهدة ومرآة استحقاق الأتعاب ومصروفات «شخصي». المصروفات " +
                "العامة نسبة من الإيراد المحصّل. المستحق غير المحصّل: استحقاقات " +
                "أتعاب الإشراف حتى نهاية الفترة ناقص المحصّل منها، معروض منفصلًا " +
                "خارج الربح. التخصيص بتواريخ الحركات وأسهم كل مقطع زمني.";

            return await BuildPreviewAsync(
                PartnerDistributionScope.Period, null, from, to,
                overheadPercent, lossBasis, movements, receivable,
                partners, boundaries.ToList(), PercentAt, LossWeightShares,
                workCompLines, definition, warnings,
                workCompTotal: workCompLines.Sum(l => l.Amount),
                workCompForSegment: (segFrom, segToExclusive) =>
                    workingPartners.Sum(p => p.WorkCompensationMonthly
                        * MonthFraction(segFrom, segToExclusive.AddDays(-1))));
        }

        private async Task<PartnerDistributionPreview> BuildPreviewAsync(
            PartnerDistributionScope scope, int? projectId,
            DateTime from, DateTime to, decimal overheadPercent,
            PartnerLossBasis lossBasis, List<Movement> movements,
            decimal receivable, List<Partner> partners,
            List<DateTime> boundaries,
            Func<int, DateTime, decimal> percentAt,
            Func<int, decimal> lossWeightShares,
            IReadOnlyList<PartnerWorkCompensationLine> workCompLines,
            string definition, List<string> warnings,
            decimal workCompTotal = 0m,
            Func<DateTime, DateTime, decimal>? workCompForSegment = null)
        {
            decimal collected = movements.Sum(m => m.Revenue);
            decimal movementCosts = movements.Sum(m => m.Cost);
            decimal directCosts = movementCosts + workCompTotal;
            // التحميل لا يكون سالبًا: محصّل غير موجب (استردادات
            // نيابة/مرتجعات تجاوزت الإيراد) تحميله صفر، فلا
            // يتحول التحميل إضافةً للربح.
            decimal overheadExact = Math.Max(0m, collected)
                * overheadPercent / 100m;
            decimal overhead = Round2(overheadExact);
            decimal netProfit = Round2(collected - directCosts - overhead);
            if (overheadPercent > 0)
            {
                definition += " التحميل لا يكون سالبًا: صفر إن لم يكن " +
                    "الإيراد المحصّل موجبًا، ويُوزَّع على مقاطع الإيراد الموجب فقط.";
                if (collected <= 0)
                    warnings.Add(
                        $"الإيراد المحصّل {collected:0.00} غير موجب — تحميل المصروفات " +
                        "العامة صفر رغم نسبة التحميل المدخلة، حتى لا يكون التحميل " +
                        "سالبًا يضيف إلى الربح.");
            }
            if (to.Date > DateTime.Today)
                warnings.Add(
                    $"الفترة تنتهي في {to:yyyy-MM-dd} ولم تنتهِ بعد — هذه معاينة " +
                    "فقط، والتثبيت سيُرفض حتى ينتهي آخر يوم فيها.");

            var amounts = partners.ToDictionary(p => p.Id, _ => 0m);
            decimal distributable;

            if (netProfit < 0)
            {
                // خسارة: دفعة واحدة بأساسها المعلن.
                var weights = partners.ToDictionary(
                    p => p.Id,
                    p => lossBasis == PartnerLossBasis.Capital
                        ? p.CapitalAmount : lossWeightShares(p.Id));
                if (lossBasis == PartnerLossBasis.Capital
                    && weights.Values.Sum() <= 0)
                {
                    warnings.Add(
                        "أساس الخسارة رأس المال لكن رأس مال الشركاء صفر للجميع — " +
                        "وُزّعت الخسارة بالأسهم/النسب بدلًا من ذلك.");
                    weights = partners.ToDictionary(
                        p => p.Id, p => lossWeightShares(p.Id));
                }
                decimal totalWeight = weights.Values.Sum();
                if (totalWeight > 0)
                    foreach (var p in partners)
                        amounts[p.Id] = netProfit * weights[p.Id] / totalWeight;
                else
                    warnings.Add("لا أوزان لتوزيع الخسارة — الخسارة غير موزّعة.");
                distributable = totalWeight > 0 ? netProfit : 0m;
                definition += lossBasis == PartnerLossBasis.Capital
                    ? " الخسارة موزعة بنسبة رأس المال (قيمة حالية على صف الشريك " +
                      "بلا تاريخ سريان — تُطبق كما هي على الفترة)."
                    : " الخسارة موزعة بالأسهم/النسب مرجحة بزمن السريان/العضوية.";
            }
            else
            {
                // ربح (أو صفر): مقطعًا مقطعًا بتواريخ الحركات.
                // التحميل الكلي يُوزَّع على مقاطع الإيراد الموجب
                // بنسبة إيرادها: مقطع إيراده سالب تحميله صفر لا
                // سالب، ومجموع تحميل المقاطع = التحميل الكلي.
                var segmentRevenues = new List<decimal>();
                for (int i = 0; i + 1 < boundaries.Count; i++)
                    segmentRevenues.Add(movements
                        .Where(m => m.Date >= boundaries[i]
                                    && m.Date < boundaries[i + 1])
                        .Sum(m => m.Revenue));
                decimal positiveSegmentRevenue = segmentRevenues
                    .Where(r => r > 0).Sum();
                if (overheadPercent > 0 && collected > 0
                    && segmentRevenues.Any(r => r < 0))
                    warnings.Add(
                        "في الفترة مقطع إيراده سالب — وُزّع تحميل المصروفات العامة " +
                        "على مقاطع الإيراد الموجب فقط حتى لا يكون تحميل مقطع سالبًا.");
                distributable = 0m;
                for (int i = 0; i + 1 < boundaries.Count; i++)
                {
                    var segFrom = boundaries[i];
                    var segToExclusive = boundaries[i + 1];
                    decimal segRevenue = segmentRevenues[i];
                    decimal segCost = movements
                        .Where(m => m.Date >= segFrom && m.Date < segToExclusive)
                        .Sum(m => m.Cost)
                        + (workCompForSegment?.Invoke(segFrom, segToExclusive) ?? 0m);
                    decimal segOverhead = positiveSegmentRevenue > 0
                        ? overheadExact * Math.Max(0m, segRevenue)
                            / positiveSegmentRevenue
                        : 0m;
                    decimal segProfit = segRevenue - segCost - segOverhead;
                    decimal segPercentSum = partners.Sum(p => percentAt(p.Id, segFrom));
                    foreach (var p in partners)
                        amounts[p.Id] += segProfit * percentAt(p.Id, segFrom) / 100m;
                    distributable += segProfit * segPercentSum / 100m;
                    if (segProfit != 0 && segPercentSum < 100m && partners.Count > 0)
                        warnings.Add(
                            $"في المقطع {segFrom:yyyy-MM-dd} إلى " +
                            $"{segToExclusive.AddDays(-1):yyyy-MM-dd} مجموع النسب " +
                            $"{segPercentSum:0.##}% فقط — جزء من ربح المقطع غير موزّع.");
                }
            }

            // تقريب الأنصبة لقروش مع تسوية الباقي على أكبر نصيب
            // حتى يساوي المجموع القابل للتوزيع تمامًا.
            var rounded = amounts.ToDictionary(
                kv => kv.Key, kv => Round2(kv.Value));
            decimal residual = Round2(distributable) - rounded.Values.Sum();
            if (residual != 0 && rounded.Count > 0
                && Math.Abs(residual) <= 0.01m * rounded.Count)
            {
                int biggest = rounded
                    .OrderByDescending(kv => Math.Abs(kv.Value)).First().Key;
                rounded[biggest] += residual;
            }

            var lines = partners
                .Where(p => rounded[p.Id] != 0
                            || percentAt(p.Id, from) > 0
                            || lossWeightShares(p.Id) > 0)
                .OrderBy(p => p.Id)
                .Select(p => new PartnerDistributionPreviewLine(
                    p.Id, p.Name,
                    netProfit != 0
                        ? Math.Round(rounded[p.Id] / netProfit * 100m, 4, MidpointRounding.AwayFromZero)
                        : 0m,
                    rounded[p.Id]))
                .ToList();

            // تداخلات قائمة: نفس النطاق يمنع التثبيت، والنطاق
            // الآخر تحذير ازدواج محتمل.
            var overlapping = await _context.PartnerDistributions
                .Where(d => d.IsLocked
                            && d.PeriodFrom <= to && d.PeriodTo >= from)
                .ToListAsync();
            foreach (var d in overlapping)
            {
                bool sameScope = d.Scope == scope
                    && (scope == PartnerDistributionScope.Period
                        || d.SiteProjectId == projectId);
                warnings.Add(sameScope
                    ? $"يوجد توزيع مقفل متداخل لنفس {(scope == PartnerDistributionScope.Project ? "المشروع" : "نطاق الفترة")} " +
                      $"({d.PeriodFrom:yyyy-MM-dd} إلى {d.PeriodTo:yyyy-MM-dd}) — التثبيت سيُرفض منعًا للازدواج."
                    : $"يوجد توزيع مقفل متداخل في النطاق الآخر " +
                      $"({(d.Scope == PartnerDistributionScope.Project ? "مشروع" : "فترة")} " +
                      $"{d.PeriodFrom:yyyy-MM-dd} إلى {d.PeriodTo:yyyy-MM-dd}) — " +
                      "تأكد أن الربح نفسه لا يُوزّع مرتين.");
            }

            return new PartnerDistributionPreview
            {
                Scope = scope,
                ProjectId = projectId,
                From = from,
                To = to,
                CollectedRevenue = Round2(collected),
                DirectCosts = Round2(directCosts),
                OverheadPercent = overheadPercent,
                OverheadAmount = overhead,
                NetProfit = netProfit,
                UndistributedReceivable = Round2(receivable),
                Lines = lines,
                Warnings = warnings,
                DefinitionNote = definition,
                LossBasis = lossBasis,
                WorkCompensationLines = workCompLines
            };
        }

        // ---------- التثبيت ----------

        /// <summary>
        /// تثبيت معاينة توزيع: تُعاد حساب المعاينة لحظة التثبيت
        /// من البيانات الحالية وتُقارن بالمعروضة — اختلاف مادي
        /// (إيراد/تكاليف/صافي/أنصبة/مقابل عمل/مستحق) يرفض
        /// التثبيت ويطلب معاينة جديدة، فلا يُثبَّت رقم تغيّر بعد
        /// العرض. عند التطابق يُحفظ التوزيع مقفلًا بخطوطه،
        /// وتُقيَّد الأنصبة ومقابل العمل في الحساب الجاري مرة
        /// واحدة. يُرفض إن وُجد توزيع مقفل متداخل لنفس المشروع
        /// (نطاق مشروع) أو لنطاق الفترة (نطاق فترة).
        /// </summary>
        public async Task<PartnerDistribution> CommitDistributionAsync(
            PartnerDistributionPreview preview, string? createdBy)
        {
            Require(AppPermission.ManagePartners);
            if (preview == null) throw new ArgumentNullException(nameof(preview));
            ValidatePeriod(preview.From, preview.To, preview.OverheadPercent);
            if (preview.Scope == PartnerDistributionScope.Project
                && !preview.ProjectId.HasValue)
                throw new InvalidOperationException(
                    "توزيع مشروع بلا مشروع محدد لا يُثبَّت.");
            // لا تثبيت مستقبلي: فترة لم تنتهِ ربحها لم يكتمل
            // تحصيله/تكلفته بعد — المعاينة مسموحة والتثبيت لا.
            if (preview.To.Date > DateTime.Today)
                throw new InvalidOperationException(
                    $"الفترة تنتهي في {preview.To:yyyy-MM-dd} ولم تنتهِ بعد — " +
                    "التثبيت مرفوض حتى ينتهي آخر يوم فيها، والمعاينة وحدها مسموحة الآن.");

            bool duplicate = await _context.PartnerDistributions.AnyAsync(d =>
                d.IsLocked
                && d.Scope == preview.Scope
                && (preview.Scope == PartnerDistributionScope.Period
                    || d.SiteProjectId == preview.ProjectId)
                && d.PeriodFrom <= preview.To.Date
                && d.PeriodTo >= preview.From.Date);
            if (duplicate)
                throw new InvalidOperationException(
                    "يوجد توزيع مقفل متداخل لنفس " +
                    (preview.Scope == PartnerDistributionScope.Project
                        ? "المشروع" : "نطاق الفترة") +
                    " — التثبيت مرفوض منعًا لتوزيع الربح مرتين.");

            // إعادة حساب لحظة التثبيت ومقارنة مادية بالمعروض.
            var fresh = preview.Scope == PartnerDistributionScope.Project
                ? await PreviewProjectAsync(
                    preview.ProjectId!.Value, preview.From, preview.To,
                    preview.OverheadPercent, preview.LossBasis)
                : await PreviewPeriodAsync(
                    preview.From, preview.To,
                    preview.OverheadPercent, preview.LossBasis);
            var differences = PreviewDifferences(preview, fresh);
            if (differences.Count > 0)
                throw new InvalidOperationException(
                    "تغيّرت البيانات بعد المعاينة المعروضة، فلم يُثبَّت شيء: " +
                    string.Join("؛ ", differences) +
                    ". أعد المعاينة وراجع الأرقام الجديدة ثم ثبّت.");

            var partnerIds = preview.Lines.Select(l => l.PartnerId)
                .Union(preview.WorkCompensationLines.Select(l => l.PartnerId))
                .Distinct().ToList();
            var existingIds = await _context.Partners
                .Where(p => partnerIds.Contains(p.Id))
                .Select(p => p.Id).ToListAsync();
            if (existingIds.Count != partnerIds.Count)
                throw new InvalidOperationException(
                    "أحد شركاء المعاينة لم يعد موجودًا — أعد المعاينة قبل التثبيت.");

            var distribution = new PartnerDistribution
            {
                Scope = preview.Scope,
                SiteProjectId = preview.Scope == PartnerDistributionScope.Project
                    ? preview.ProjectId : null,
                PeriodFrom = preview.From.Date,
                PeriodTo = preview.To.Date,
                DistributionDate = DateTime.Today,
                CollectedRevenue = preview.CollectedRevenue,
                DirectCosts = preview.DirectCosts,
                OverheadPercent = preview.OverheadPercent,
                OverheadAmount = preview.OverheadAmount,
                NetProfit = preview.NetProfit,
                UndistributedReceivable = preview.UndistributedReceivable,
                DefinitionNote = preview.DefinitionNote,
                CreatedBy = createdBy,
                CreatedAtUtc = DateTime.UtcNow,
                IsLocked = true
            };

            // حفظ واحد ذري (داخل معاملة عند قاعدة علائقية):
            // التوزيع وأسطرته وقيود الجاري معًا أو لا شيء.
            await using var transaction = _context.Database.IsRelational()
                ? await _context.Database.BeginTransactionAsync() : null;
            _context.PartnerDistributions.Add(distribution);

            string scopeLabel = preview.Scope == PartnerDistributionScope.Project
                ? "مشروع" : "فترة";
            foreach (var line in preview.Lines)
            {
                _context.PartnerDistributionLines.Add(new PartnerDistributionLine
                {
                    Distribution = distribution,
                    PartnerId = line.PartnerId,
                    SharePercent = line.SharePercent,
                    Amount = line.Amount
                });
                if (line.Amount != 0)
                    _context.PartnerCurrentEntries.Add(new PartnerCurrentEntry
                    {
                        PartnerId = line.PartnerId,
                        Kind = line.Amount > 0
                            ? PartnerCurrentEntryKind.ProfitShare
                            : PartnerCurrentEntryKind.LossShare,
                        Amount = line.Amount,
                        EntryDate = distribution.DistributionDate,
                        Distribution = distribution,
                        Description =
                            $"{(line.Amount > 0 ? "نصيب ربح" : "نصيب خسارة")} توزيع {scopeLabel} " +
                            $"{preview.From:yyyy-MM-dd} إلى {preview.To:yyyy-MM-dd}"
                    });
            }
            foreach (var comp in preview.WorkCompensationLines)
            {
                if (comp.Amount == 0) continue;
                _context.PartnerCurrentEntries.Add(new PartnerCurrentEntry
                {
                    PartnerId = comp.PartnerId,
                    Kind = PartnerCurrentEntryKind.WorkCompensation,
                    Amount = comp.Amount,
                    EntryDate = distribution.DistributionDate,
                    Distribution = distribution,
                    Description =
                        $"مقابل عمل عن فترة {preview.From:yyyy-MM-dd} إلى {preview.To:yyyy-MM-dd}"
                });
            }
            await _context.SaveChangesAsync();
            if (transaction != null) await transaction.CommitAsync();
            return distribution;
        }

        /// <summary>
        /// فروق مادية بين معاينة معروضة وإعادة حسابها لحظة
        /// التثبيت — فارغة يعني تطابقًا يصح تثبيته.
        /// </summary>
        private static List<string> PreviewDifferences(
            PartnerDistributionPreview shown, PartnerDistributionPreview fresh)
        {
            var differences = new List<string>();
            void Compare(string label, decimal shownValue, decimal freshValue)
            {
                if (shownValue != freshValue)
                    differences.Add(
                        $"{label} كان {shownValue:0.00} وأصبح {freshValue:0.00}");
            }
            Compare("الإيراد المحصّل", shown.CollectedRevenue, fresh.CollectedRevenue);
            Compare("التكاليف المباشرة", shown.DirectCosts, fresh.DirectCosts);
            Compare("المصروفات العامة", shown.OverheadAmount, fresh.OverheadAmount);
            Compare("صافي الربح", shown.NetProfit, fresh.NetProfit);
            Compare("المستحق غير المحصّل",
                shown.UndistributedReceivable, fresh.UndistributedReceivable);

            var shownLines = shown.Lines.ToDictionary(l => l.PartnerId);
            var freshLines = fresh.Lines.ToDictionary(l => l.PartnerId);
            foreach (var partnerId in shownLines.Keys.Union(freshLines.Keys))
            {
                decimal shownAmount = shownLines.TryGetValue(partnerId, out var sl)
                    ? sl.Amount : 0m;
                decimal freshAmount = freshLines.TryGetValue(partnerId, out var fl)
                    ? fl.Amount : 0m;
                string name = (fl ?? sl)!.PartnerName;
                Compare($"نصيب «{name}»", shownAmount, freshAmount);
            }
            var shownComp = shown.WorkCompensationLines
                .GroupBy(l => l.PartnerId)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));
            var freshComp = fresh.WorkCompensationLines
                .GroupBy(l => l.PartnerId)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));
            foreach (var partnerId in shownComp.Keys.Union(freshComp.Keys))
                Compare("مقابل عمل شريك",
                    shownComp.GetValueOrDefault(partnerId),
                    freshComp.GetValueOrDefault(partnerId));
            return differences;
        }

        // ---------- الحساب الجاري والمسحوبات ----------

        /// <summary>رصيد جاري الشريك = مجموع قيوده الموقّعة.</summary>
        public async Task<decimal> CurrentBalanceAsync(int partnerId)
        {
            Require(AppPermission.ManagePartners);
            return await _context.PartnerCurrentEntries
                .Where(e => e.PartnerId == partnerId)
                .SumAsync(e => (decimal?)e.Amount) ?? 0m;
        }

        /// <summary>
        /// تسجيل مسحوبات شريك: حركة خزينة حقيقية (سحب من حساب
        /// الخزينة المحدد إلى «شريك: الاسم» فينقص رصيد الخزينة
        /// الرسمي) مرتبطة بقيد جارٍ سالب. تُرفض إن تجاوزت رصيد
        /// جاري الشريك أو حدًا شهريًا محددًا — لا تحذيرًا فقط.
        /// لا مسحوب بتاريخ مستقبلي، والصرف من حساب رسمي فقط
        /// (كاش/حساب بنكي/محفظة/عهدة باسم صاحبها «عهدة {الاسم}»
        /// لا «عهدة» مجردة تفقد هوية صاحبها).
        /// </summary>
        public async Task<PartnerCurrentEntry> RecordWithdrawalAsync(
            int partnerId, decimal amount, DateTime date,
            string treasuryAccount, string? description,
            decimal? monthlyLimit = null)
        {
            Require(AppPermission.ManagePartners);
            if (amount <= 0)
                throw new ArgumentException(
                    "مبلغ المسحوبات يجب أن يكون موجبًا.", nameof(amount));
            if (date.Date > DateTime.Today)
                throw new ArgumentException(
                    $"تاريخ المسحوب {date:yyyy-MM-dd} في المستقبل — " +
                    "المسحوب يُسجَّل يوم صرفه فعلًا لا قبله.", nameof(date));
            if (string.IsNullOrWhiteSpace(treasuryAccount))
                throw new ArgumentException(
                    "حساب الصرف مطلوب (كاش/حساب بنكي/محفظة/عهدة باسم صاحبها).",
                    nameof(treasuryAccount));
            var account = treasuryAccount.Trim();
            if (account == TreasuryBalanceService.CustodyMarker)
                throw new ArgumentException(
                    "العهدة المجردة «عهدة» لا تكفي: اختر عهدة باسم صاحبها " +
                    "«عهدة {الاسم}» من قائمة حساب الصرف حتى تُنسب لصاحبها.",
                    nameof(treasuryAccount));
            if (!TreasuryBalanceService.IsOfficialAccount(account))
                throw new ArgumentException(
                    $"حساب الصرف «{account}» ليس حساب خزينة رسميًا — " +
                    "اختر كاش أو حساب بنكي أو محفظة أو عهدة باسم صاحبها، " +
                    "حتى ينقص رصيد الخزينة الرسمي فعلًا.",
                    nameof(treasuryAccount));
            if (monthlyLimit.HasValue && monthlyLimit.Value < 0)
                throw new ArgumentException(
                    "الحد الشهري لا يكون سالبًا.", nameof(monthlyLimit));

            var partner = await _context.Partners.FindAsync(partnerId)
                ?? throw new InvalidOperationException("الشريك غير موجود.");

            decimal balance = await CurrentBalanceAsync(partnerId);
            if (amount > balance)
                throw new InvalidOperationException(
                    $"المسحوبات {amount:0.00} تتجاوز رصيد جاري الشريك «{partner.Name}» " +
                    $"({balance:0.00}) — مرفوضة حتى لا يصبح مدينًا بلا تسوية.");

            if (monthlyLimit.HasValue)
            {
                var monthStart = new DateTime(date.Year, date.Month, 1);
                var monthEnd = monthStart.AddMonths(1);
                decimal monthWithdrawn = -await _context.PartnerCurrentEntries
                    .Where(e => e.PartnerId == partnerId
                                && e.Kind == PartnerCurrentEntryKind.Withdrawal
                                && e.EntryDate >= monthStart
                                && e.EntryDate < monthEnd)
                    .SumAsync(e => (decimal?)e.Amount) ?? 0m;
                if (monthWithdrawn + amount > monthlyLimit.Value)
                    throw new InvalidOperationException(
                        $"المسحوبات تتجاوز الحد الشهري {monthlyLimit.Value:0.00}: " +
                        $"مسحوب هذا الشهر {monthWithdrawn:0.00} والمطلوب {amount:0.00}.");
            }

            // صاحب العهدة من اسم حسابها «عهدة {الاسم}» يُربط
            // برقم الموظف إن وُجد وحيدًا بهذا الاسم، فتُنسب
            // الحركة لعهدته بهويته لا باسمها فقط؛ وغير العهدة
            // يُنسب لموظف المستخدم الحالي كما كان.
            int? employeeId = CurrentUser.LoggedInUser?.EmployeeId;
            const string custodyPrefix =
                TreasuryBalanceService.CustodyMarker + " ";
            if (account.StartsWith(custodyPrefix, StringComparison.Ordinal))
            {
                var holderName = account[custodyPrefix.Length..].Trim();
                var holderIds = await _context.Employees
                    .Where(e => e.Name == holderName)
                    .Select(e => e.Id)
                    .ToListAsync();
                employeeId = holderIds.Count == 1 ? holderIds[0] : null;
            }

            // حفظ واحد ذري: حركة الخزينة وقيد الجاري معًا أو لا شيء.
            await using var transaction = _context.Database.IsRelational()
                ? await _context.Database.BeginTransactionAsync() : null;

            var treasuryTransaction = new TreasuryTransaction
            {
                Type = TransactionType.Withdrawal,
                Date = date.Date,
                Amount = amount,
                FromAccount = account,
                ToAccount = $"شريك: {partner.Name}",
                Description = string.IsNullOrWhiteSpace(description)
                    ? $"مسحوبات شريك: {partner.Name}"
                    : description.Trim(),
                EmployeeId = employeeId,
                CreatedByUserId = CurrentUser.LoggedInUser?.Id,
                CreatedByUsername = CurrentUser.LoggedInUser?.Username
            };
            _context.TreasuryTransactions.Add(treasuryTransaction);

            var entry = new PartnerCurrentEntry
            {
                PartnerId = partnerId,
                Kind = PartnerCurrentEntryKind.Withdrawal,
                Amount = -amount,
                EntryDate = date.Date,
                TreasuryTransaction = treasuryTransaction,
                Description = treasuryTransaction.Description
            };
            _context.PartnerCurrentEntries.Add(entry);
            await _context.SaveChangesAsync();
            if (transaction != null) await transaction.CommitAsync();
            return entry;
        }

        /// <summary>
        /// قيد تسوية موقّع في جاري الشريك: موجب دائن له وسالب
        /// مدين عليه، بسبب إلزامي يُحفظ في بيان القيد، وبصلاحية
        /// الشركاء نفسها. لا حركة خزينة له — تصحيح رصيد جارٍ
        /// (تصحيح توزيع مقفل مثلًا) لا صرف نقدي؛ الصرف الفعلي
        /// مسحوب. لا تسوية صفرية ولا بتاريخ مستقبلي.
        /// </summary>
        public async Task<PartnerCurrentEntry> RecordAdjustmentAsync(
            int partnerId, decimal signedAmount, DateTime date, string reason)
        {
            Require(AppPermission.ManagePartners);
            if (signedAmount == 0)
                throw new ArgumentException(
                    "مبلغ التسوية يجب أن يكون موقّعًا غير صفري: موجب دائن للشريك وسالب مدين عليه.",
                    nameof(signedAmount));
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException(
                    "سبب التسوية إلزامي — اكتب سببها حتى يبقى القيد مفسَّرًا في الجاري.",
                    nameof(reason));
            var trimmedReason = reason.Trim();
            if (trimmedReason.Length > 490)
                throw new ArgumentException(
                    "سبب التسوية طويل جدًا — اختصره في 490 حرفًا أو أقل.",
                    nameof(reason));
            if (date.Date > DateTime.Today)
                throw new ArgumentException(
                    $"تاريخ التسوية {date:yyyy-MM-dd} في المستقبل — " +
                    "التسوية تُقيَّد بتاريخها الفعلي لا قبله.", nameof(date));

            var partner = await _context.Partners.FindAsync(partnerId)
                ?? throw new InvalidOperationException("الشريك غير موجود.");

            var entry = new PartnerCurrentEntry
            {
                PartnerId = partner.Id,
                Kind = PartnerCurrentEntryKind.Adjustment,
                Amount = signedAmount,
                EntryDate = date.Date,
                Description = $"تسوية: {trimmedReason}"
            };
            _context.PartnerCurrentEntries.Add(entry);
            await _context.SaveChangesAsync();
            return entry;
        }

        // ---------- أدوات حساب ----------

        private static decimal Round2(decimal value)
            => Math.Round(value, 2, MidpointRounding.AwayFromZero);

        /// <summary>أيام تداخل [start, endInclusive] مع [from, to] الشاملين.</summary>
        private static int OverlapDays(
            DateTime start, DateTime? endInclusive, DateTime from, DateTime to)
        {
            var s = start.Date < from ? from : start.Date;
            var e = endInclusive?.Date ?? to;
            if (e > to) e = to;
            return e < s ? 0 : (e - s).Days + 1;
        }

        /// <summary>
        /// كسر الشهور داخل [from, to] الشاملين: كل شهر جزئي
        /// بأيامه ÷ أيام الشهر، فالشهر الكامل = 1 تمامًا.
        /// </summary>
        private static decimal MonthFraction(DateTime from, DateTime to)
        {
            if (to < from) return 0m;
            decimal fraction = 0m;
            var cursor = from.Date;
            while (cursor <= to.Date)
            {
                int daysInMonth = DateTime.DaysInMonth(cursor.Year, cursor.Month);
                var monthEnd = new DateTime(cursor.Year, cursor.Month, daysInMonth);
                var segmentEnd = monthEnd < to.Date ? monthEnd : to.Date;
                fraction += (decimal)((segmentEnd - cursor).Days + 1) / daysInMonth;
                cursor = segmentEnd.AddDays(1);
            }
            return fraction;
        }
    }
}
