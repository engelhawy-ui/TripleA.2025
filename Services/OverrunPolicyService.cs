using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>أساس قياس تجاوز واحد (نقطة 8 من مراجعة Claude).</summary>
    public enum OverrunBasis
    {
        /// <summary>متبقي فاتورة مورد مرتبطة بالدفعة.</summary>
        PurchaseInvoiceRemaining,
        /// <summary>رصيد مورد مفتوح كلي لدفعة غير مرتبطة بفاتورة.</summary>
        SupplierOpenBalance,
        /// <summary>رصيد حساب خزينة مصدر (سحب/تحويل/دفع مورد).</summary>
        TreasuryAccount
    }

    /// <summary>
    /// فحص تجاوز واحد بأرقامه الأربعة: الرصيد/المتبقي قبل
    /// الحركة (مستبعدًا الحركة نفسها عند التعديل)، مبلغها،
    /// الناتج بعدها، ومقدار التجاوز. الحد الصلب إن وُجد هو
    /// أدنى ناتج مسموح به حتى باعتماد (سالب أو صفر).
    /// </summary>
    public sealed record OverrunCheck(
        OverrunBasis Basis,
        string BasisLabel,
        decimal BalanceBefore,
        decimal Amount,
        decimal? HardFloor)
    {
        /// <summary>الرصيد/المتبقي بعد الحركة.</summary>
        public decimal ResultingBalance => BalanceBefore - Amount;

        /// <summary>
        /// مقدار التجاوز: ما زاد عن المتاح قبل الحركة. إن كان
        /// المتاح سالبًا أصلًا فالتجاوز أكبر من المبلغ نفسه
        /// (لا تجاوز مجاني لأن السقف انكسر قبلًا).
        /// </summary>
        public decimal OverrunAmount =>
            Math.Max(0m, Amount - BalanceBefore);

        public bool IsOverrun => OverrunAmount > 0m;

        /// <summary>الناتج تحت الحد الصلب: رفض حتى على Admin.</summary>
        public bool BreachesHardFloor =>
            HardFloor.HasValue && ResultingBalance < HardFloor.Value;
    }

    public enum OverrunOutcome
    {
        /// <summary>لا تجاوز: الحفظ العادي بلا اعتماد.</summary>
        NoOverrun,
        /// <summary>تجاوز باعتماد صاحب صلاحية وسبب مكتمل داخل الحد الصلب.</summary>
        Approved,
        /// <summary>تجاوز بلا صلاحية ApproveBalanceOverrun.</summary>
        RejectedNoPermission,
        /// <summary>تجاوز بصلاحية لكن بلا تصنيف/سبب كافٍ.</summary>
        RejectedMissingReason,
        /// <summary>الناتج تحت الحد السالب الصلب: مرفوض دائمًا.</summary>
        RejectedHardLimit
    }

    /// <summary>
    /// قرار سياسة التجاوز: النتيجة، رسالة عربية بالأرقام جاهزة
    /// للعرض، ونص سبب التدقيق عند الاعتماد (يدخل
    /// AuditEntry.Reason عبر DataAuditService.BeginReasonScope
    /// في معاملة الحفظ نفسها).
    /// </summary>
    public sealed record OverrunDecision(
        OverrunOutcome Outcome,
        IReadOnlyList<OverrunCheck> Checks,
        string Message,
        string? AuditReason)
    {
        public bool CanProceed =>
            Outcome is OverrunOutcome.NoOverrun
                or OverrunOutcome.Approved;

        public bool HasOverrun => Checks.Any(c => c.IsOverrun);
    }

    /// <summary>
    /// سياسة تجاوز دفع مورد/سحب/تحويل فوق المتاح (نقطة 8):
    /// لم يعد تأكيد «نعم» وحده كافيًا. التجاوز يحتاج صلاحية
    /// <see cref="AppPermission.ApproveBalanceOverrun"/>
    /// (Admin/Manager فقط في المصفوفة) وسببًا مصنّفًا ومكتوبًا،
    /// وفوق الحد السالب الصلب يُرفض حتى على Admin. الإنفاذ
    /// هنا في طبقة خدمة نقية تستدعيها مسارات الحفظ الثلاثة
    /// (دفع مورد مرتبط/غير مرتبط، سحب مباشر، تحويل مباشر)،
    /// والواجهة تعرض القرار وتجمع السبب فقط.
    ///
    /// الحدود الافتراضية من وثيقة السيناريو: كاش/بنك/محفظة
    /// ‎-10,000 ج.م، عهدة صفر، وسقف تجاوز فاتورة أن لا يتجاوز
    /// إجمالي المدفوع عليها ضعف إجماليها. قيم الخزينة قابلة
    /// للضبط من AppSettings (حقلا Overrun*) وتُحصَر عند صفر
    /// كحد أعلى فلا يتحول الحد إلى سماح موجب بالخطأ؛ واجهة
    /// تغييرها شاشة «اعتمادات تجاوز الرصيد وحدودها» بصلاحية
    /// الاعتماد نفسها، وكل اعتماد معتمد يُسجَّل أيضًا في
    /// جدول BalanceOverrunApprovals المستقل الإلحاقي داخل
    /// معاملة الحركة (OverrunApprovalService) فوق نص سبب
    /// التدقيق القائم.
    /// </summary>
    public static class OverrunPolicyService
    {
        public const decimal DefaultTreasuryHardFloor = -10000m;
        public const decimal DefaultCustodyHardFloor = 0m;
        public const int MinimumReasonLength = 10;

        /// <summary>تصنيفات سبب التجاوز المعتمدة (وثيقة نقطة 8).</summary>
        public static readonly IReadOnlyList<string> ReasonCategories =
            new[]
            {
                "دفعة مقدمة متفق عليها",
                "فاتورة لم تُسجَّل بعد",
                "سحب مالك",
                "تغطية مؤقتة حتى تحصيل",
                "تصحيح رصيد افتتاحي",
                "أخرى"
            };

        /// <summary>هل السبب مكتمل: تصنيف من القائمة + نص حر كافٍ؟</summary>
        public static bool IsReasonComplete(
            string? category, string? reasonText) =>
            !string.IsNullOrWhiteSpace(category)
            && ReasonCategories.Contains(category.Trim())
            && (reasonText?.Trim().Length ?? 0) >= MinimumReasonLength;

        /// <summary>
        /// الحد الصلب لحساب خزينة: عهدة صفر، وغيرها القيمة
        /// المضبوطة (افتراضي ‎-10,000). القيم الموجبة في
        /// الإعدادات تُحصَر عند صفر.
        /// </summary>
        public static decimal TreasuryHardFloor(
            string? accountName,
            decimal configuredFloor = DefaultTreasuryHardFloor,
            decimal configuredCustodyFloor = DefaultCustodyHardFloor) =>
            TreasuryBalanceService.IsCustodyAccount(accountName)
                ? Math.Min(0m, configuredCustodyFloor)
                : Math.Min(0m, configuredFloor);

        /// <summary>الحدود المضبوطة حاليًا من إعدادات البرنامج.</summary>
        public static (decimal Floor, decimal CustodyFloor)
            ConfiguredFloors()
        {
            try
            {
                var settings = AppSettings.LoadSettings();
                return (settings.OverrunTreasuryHardFloor,
                    settings.OverrunCustodyHardFloor);
            }
            catch
            {
                // فشل قراءة الإعدادات لا يفتح التجاوز: الافتراضي
                // المعلن في الوثيقة هو الحكم.
                return (DefaultTreasuryHardFloor,
                    DefaultCustodyHardFloor);
            }
        }

        /// <summary>
        /// حد صلب لفحص خزينة بالحساب المسمى، بالحدود المضبوطة.
        /// </summary>
        public static decimal TreasuryHardFloorFor(string? accountName)
        {
            var (floor, custodyFloor) = ConfiguredFloors();
            return TreasuryHardFloor(accountName, floor, custodyFloor);
        }

        /// <summary>
        /// فحص متبقي فاتورة: الحد الصلب أن لا يتجاوز المدفوع
        /// الكلي ضعف إجمالي الفاتورة، أي الناتج (المتبقي بعد)
        /// لا ينزل تحت سالب إجماليها.
        /// </summary>
        public static OverrunCheck InvoiceCheck(
            string invoiceNumber, decimal invoiceTotal,
            decimal remainingBefore, decimal amount) =>
            new(OverrunBasis.PurchaseInvoiceRemaining,
                $"متبقي الفاتورة {invoiceNumber}",
                remainingBefore, amount, -Math.Abs(invoiceTotal));

        /// <summary>
        /// فحص دفعة غير مرتبطة على رصيد المورد المفتوح الكلي
        /// (فواتيره على المكتب ناقص دفعاته الأخرى): ما زاد
        /// دفعة مقدمة تحتاج اعتمادًا. بلا حد صلب خاص بها؛
        /// حد الخزينة المصاحب هو الصلب.
        /// </summary>
        public static OverrunCheck SupplierOpenBalanceCheck(
            string supplierLabel, decimal openBalanceBefore,
            decimal amount) =>
            new(OverrunBasis.SupplierOpenBalance,
                $"رصيد المورد المفتوح ({supplierLabel})",
                openBalanceBefore, amount, null);

        /// <summary>فحص أثر حركة خارجة في حساب خزينة مصدر.</summary>
        public static OverrunCheck TreasuryCheck(
            string accountName, decimal balanceBefore,
            decimal amount, decimal hardFloor) =>
            new(OverrunBasis.TreasuryAccount,
                $"رصيد حساب {accountName}",
                balanceBefore, amount, hardFloor);

        /// <summary>
        /// رصيد حساب خزينة بعينه بالاسم الحرفي (إلى − من)،
        /// لا تجميع كل حسابات العهدة كما يفعل
        /// TreasuryBalanceService.GetAccountBalanceAsync عند
        /// تمرير «عهدة»: حد العهدة الصلب صفر لا يستقيم إلا
        /// برصيد صاحبها وحده («عهدة &lt;اسم&gt;»).
        /// </summary>
        public static async Task<decimal> GetExactAccountBalanceAsync(
            IQueryable<TreasuryTransaction> transactions,
            string accountName)
        {
            decimal totalIn = await transactions
                .Where(t => t.ToAccount == accountName)
                .SumAsync(t => (decimal?)t.Amount) ?? 0m;
            decimal totalOut = await transactions
                .Where(t => t.FromAccount == accountName)
                .SumAsync(t => (decimal?)t.Amount) ?? 0m;
            return totalIn - totalOut;
        }

        /// <summary>
        /// الحكم النقي على مجموعة فحوص لحركة واحدة: يكفي
        /// اعتماد واحد يغطي تجاوزي الفاتورة/المورد والخزينة
        /// معًا ويُسجَّل فيه الرقمان. ترتيب الرفض: الحد الصلب
        /// أولًا (لا اعتماد يرفعه)، ثم الصلاحية، ثم السبب.
        /// اعتماد الذات مسموح ومسجل صراحة في نص التدقيق
        /// (المكتب صغير؛ المنع قد يعطّل العمل — وثيقة نقطة 8).
        /// </summary>
        public static OverrunDecision Evaluate(
            IReadOnlyList<OverrunCheck> checks,
            UserRole? role,
            string? approverName,
            string? reasonCategory,
            string? reasonText,
            string movementLabel)
        {
            var overruns = checks.Where(c => c.IsOverrun).ToList();
            if (overruns.Count == 0)
                return new OverrunDecision(
                    OverrunOutcome.NoOverrun, checks,
                    string.Empty, null);

            string numbers = DescribeChecks(overruns);

            var breached = overruns
                .Where(c => c.BreachesHardFloor).ToList();
            if (breached.Count > 0)
                return new OverrunDecision(
                    OverrunOutcome.RejectedHardLimit, checks,
                    $"لا يمكن حفظ {movementLabel}: الناتج تحت الحد " +
                    "السالب الصلب الذي لا يتجاوزه حتى المسؤول.\n" +
                    numbers +
                    "\nالحل: سجّل إيداعًا/تحويلًا فعليًا أولًا، أو " +
                    "قلّل المبلغ، أو ارفع الحد من الإعدادات. " +
                    "لم يُحفظ أي تغيير.",
                    null);

            if (!PermissionService.Can(
                    role, AppPermission.ApproveBalanceOverrun))
                return new OverrunDecision(
                    OverrunOutcome.RejectedNoPermission, checks,
                    $"لا يمكن حفظ {movementLabel} بتجاوز دون اعتماد " +
                    "مسؤول أو مدير (صلاحية اعتماد تجاوز الرصيد).\n" +
                    numbers +
                    "\nبيانات النموذج كما هي؛ اطلب اعتماد مسؤول أو " +
                    "مدير ثم احفظ. لم يُحفظ أي تغيير.",
                    null);

            if (!IsReasonComplete(reasonCategory, reasonText))
                return new OverrunDecision(
                    OverrunOutcome.RejectedMissingReason, checks,
                    $"اعتماد تجاوز {movementLabel} يحتاج تصنيف سبب " +
                    $"ونصًا مكتوبًا لا يقل عن {MinimumReasonLength} " +
                    "أحرف يشرح الحالة بعينها.\n" + numbers +
                    "\nلم يُحفظ أي تغيير.",
                    null);

            string auditReason = BuildAuditReason(
                movementLabel, overruns, approverName, role,
                reasonCategory!.Trim(), reasonText!.Trim());
            return new OverrunDecision(
                OverrunOutcome.Approved, checks,
                $"تجاوز معتمد: {movementLabel}.\n" + numbers,
                auditReason);
        }

        /// <summary>
        /// هل ما زال اعتماد سابق يغطي فحوصًا أُعيد حسابها داخل
        /// معاملة الحفظ؟ إن زاد تجاوز أي أساس عن المعتمد أو
        /// ظهر تجاوز جديد أو انكسر حد صلب، لا يغطيه الاعتماد
        /// ويلزم قرار جديد — فلا يعبر تغيّر رصيد لحظي بلا اعتماد.
        /// </summary>
        public static bool ApprovalStillCovers(
            IReadOnlyList<OverrunCheck> approvedChecks,
            IReadOnlyList<OverrunCheck> recomputedChecks)
        {
            foreach (var check in recomputedChecks)
            {
                if (check.BreachesHardFloor && check.IsOverrun)
                    return false;
                if (!check.IsOverrun)
                    continue;
                decimal approvedOverrun = approvedChecks
                    .Where(c => c.Basis == check.Basis)
                    .Select(c => c.OverrunAmount)
                    .DefaultIfEmpty(0m)
                    .Max();
                if (check.OverrunAmount > approvedOverrun)
                    return false;
            }
            return true;
        }

        /// <summary>سطور الأرقام الأربعة لكل تجاوز، للعرض والتدقيق.</summary>
        public static string DescribeChecks(
            IEnumerable<OverrunCheck> checks) =>
            string.Join("\n", checks.Select(c =>
                $"• {c.BasisLabel}: قبل {c.BalanceBefore:N2} ج.م، " +
                $"المبلغ {c.Amount:N2} ج.م، التجاوز " +
                $"{c.OverrunAmount:N2} ج.م، الناتج " +
                $"{c.ResultingBalance:N2} ج.م" +
                (c.HardFloor.HasValue
                    ? $" (الحد الصلب {c.HardFloor.Value:N2} ج.م)"
                    : string.Empty)));

        private static string BuildAuditReason(
            string movementLabel,
            IReadOnlyList<OverrunCheck> overruns,
            string? approverName,
            UserRole? role,
            string category,
            string reasonText)
        {
            // AuditEntry.Reason حدّه 500 حرف: النص يُقصّ عند
            // الحاجة بعلامة صريحة لا صامتًا، والأرقام والتصنيف
            // والمعتمد يبقون كاملين في أوله.
            string head =
                $"تجاوز معتمد ({movementLabel}): " +
                string.Join("؛ ", overruns.Select(c =>
                    $"{c.BasisLabel} قبل {c.BalanceBefore:N2}، " +
                    $"مبلغ {c.Amount:N2}، تجاوز " +
                    $"{c.OverrunAmount:N2}، ناتج " +
                    $"{c.ResultingBalance:N2}")) +
                $". التصنيف: {category}. المعتمد: " +
                $"{(string.IsNullOrWhiteSpace(approverName) ? "غير مسمى" : approverName.Trim())} " +
                $"({PermissionService.RoleDisplayName(role)})، " +
                "والمعتمد هو المُدخل نفسه. السبب: ";
            const int maxLength = 480;
            int room = maxLength - head.Length;
            if (room < 0)
                return head[..maxLength];
            return head + (reasonText.Length <= room
                ? reasonText
                : reasonText[..Math.Max(0, room - 1)] + "…");
        }
    }
}
