using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>أنواع التنبيهات الذكية الحية (بند 9) — ليست NotificationType المخزّنة.</summary>
    public enum SmartAlertKind
    {
        /// <summary>مستحق على عميل: رصيد سالب أو أتعاب إشراف مستحقة غير محصّلة.</summary>
        Receivable = 1,
        /// <summary>عقد انتهى حديثًا أو ينتهي قريبًا (تاريخ نهاية حقيقي).</summary>
        ContractExpiring = 2,
        /// <summary>طلب ترخيص (Workflow) واقف عند مرحلة/خطوة بلا حركة.</summary>
        LicenseStalled = 3,
        /// <summary>رخصة صادرة قربت تنتهي (60/30 يومًا) أو انتهت (بند 18).</summary>
        LicenseExpiring = 4,
        /// <summary>باقي أتعاب عقد ترخيص مستحق غير محصّل (بند 18).</summary>
        LicenseFeesDue = 5,
        /// <summary>أقدم عهدة مفتوحة تجاوزت المدة المسموحة (بند 19).</summary>
        CustodyOverdue = 6,
        /// <summary>مديونية موردين تجاوز عمرها 60 يومًا (بند 19).</summary>
        SupplierDebtAged = 7,
        /// <summary>بند تسليم مانع مفتوح أو متأخر (بند 10) — لوحة صباح فقط، بلا مهمة تلقائية.</summary>
        Snag = 8,
        /// <summary>مقترح أمر تغيير بانتظار اعتماد العميل أو قربت صلاحيته تنتهي (بند 7).</summary>
        ChangeOrderPending = 9,
        /// <summary>مستند مكتب/مهندس/موظف قرب ينتهي أو انتهى (بند 11).</summary>
        DocumentExpiring = 10,
        /// <summary>
        /// أقساط اتحاد ملاك يديره المكتب متأخرة أو قريبة
        /// الاستحقاق (إدارة مستمرة) — تنبيه واحد لكل اتحاد.
        /// </summary>
        OwnersUnionDue = 11
    }

    /// <summary>
    /// تنبيه ذكي حي واحد. يُحسب لحظة فتح/تحديث صفحة الإشعارات ولا يُخزَّن
    /// في جدول Notifications إطلاقًا — بذلك لا تكرار عند كل فتح بلا حاجة
    /// لمفتاح منع تكرار، ويختفي التنبيه وحده فور زوال سببه (تحصيل/تجديد/
    /// حركة على الطلب). الإشعارات المخزّنة القائمة تبقى كما هي بجانبه.
    /// </summary>
    public sealed record SmartAlert(
        SmartAlertKind Kind,
        NotificationPriority Priority,
        string Title,
        string Detail,
        decimal? Amount,
        DateTime? DueDate,
        string DueLabel)
    {
        /// <summary>وجهة فتح العنصر المرتبط (بند 17) — null إن لا وجهة صادقة.</summary>
        public NotificationTarget? Target { get; init; }

        /// <summary>
        /// هل مبلغ هذا التنبيه داخل «إجمالي المستحقات» في ملخص
        /// واتساب؟ التعريف الواحد هو تعريف لوحة الصباح: أرصدة
        /// العملاء السالبة فقط (رصيد العميل يشمل مرآة أتعاب خامات
        /// دفعها العميل مباشرة)، فتنبيه باقي عقد الإشراف تفصيل
        /// عقدي لا يُضاف فوقه وإلا تضاعفت الأتعاب نفسها.
        /// </summary>
        public bool CountsTowardReceivablesTotal { get; init; }

        public bool HasTarget => Target != null;
        public string OpenLabel => Target?.OpenLabel ?? "فتح المرتبط";

        public string KindLabel => Kind switch
        {
            SmartAlertKind.Receivable => "مستحق",
            SmartAlertKind.ContractExpiring => "عقد ينتهي",
            SmartAlertKind.LicenseStalled => "ترخيص واقف",
            SmartAlertKind.LicenseExpiring => "رخصة تنتهي",
            SmartAlertKind.LicenseFeesDue => "أتعاب ترخيص",
            SmartAlertKind.CustodyOverdue => "عهدة قديمة",
            SmartAlertKind.SupplierDebtAged => "مديونية قديمة",
            SmartAlertKind.Snag => "ملاحظة تسليم",
            SmartAlertKind.ChangeOrderPending => "أمر تغيير معلّق",
            SmartAlertKind.DocumentExpiring => "مستند ينتهي",
            SmartAlertKind.OwnersUnionDue => "استحقاق اتحاد ملاك",
            _ => "تنبيه"
        };

        public string PriorityLabel => Priority switch
        {
            NotificationPriority.Critical => "عاجل جدًا",
            NotificationPriority.High => "عاجل",
            NotificationPriority.Medium => "متوسط",
            _ => "عادي"
        };

        /// <summary>سطر التاريخ كما يظهر في اللوحة؛ «—» عند غياب تاريخ حقيقي (لا يُخترع).</summary>
        public string DueText => DueDate.HasValue
            ? $"{DueLabel}: {DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
            : $"{DueLabel}: —";
    }

    // ===== مدخلات نقية للبناء (تُجمع من القاعدة في SmartAlertsService.Load) =====

    /// <param name="Balance">رصيد العميل بتعريف ملخص الأرصدة: وارد − (مصروفات + تكلفة مشتريات + أتعاب إشراف مستحقة عن خامات دفعها العميل مباشرة).</param>
    public sealed record ClientBalanceInput(int ClientId, string ClientName, decimal Balance, DateTime? LastActivity);

    /// <param name="RemainingFees">أتعاب مستحقة − محصّلة (سجل الاستحقاق/الربط).</param>
    /// <param name="RecoverableRemaining">مدفوع نيابةً عن العميل − مسترد منه.</param>
    public sealed record SupervisionReceivableInput(
        int ContractId, string ContractNumber, string ClientName,
        decimal RemainingFees, decimal RecoverableRemaining);

    public sealed record ContractExpiryInput(
        string FamilyLabel, int ContractId, string ContractNumber, string ClientName, DateTime EndDate,
        NotificationTargetKind TargetKind = NotificationTargetKind.LegacyContract);

    public sealed record LicenseWorkflowInput(
        int WorkflowId, string Title, string ClientName, string Status,
        decimal ProgressPercentage, string? StageName, string? CurrentStepName,
        string? CurrentStepStatus, DateTime? StepDueDate, DateTime LastActivity);

    /// <summary>رخصة صادرة بانتهائها المشتق/المكتوب (بند 18).</summary>
    public sealed record IssuedLicenseInput(
        int WorkflowId, string Title, string ClientName,
        string? LicenseNumber, DateTime? IssueDate, DateTime ExpiryDate);

    /// <summary>باقي أتعاب عقد ترخيص (بند 18) — الباقي محسوب بـ LicenseFeesLogic.</summary>
    public sealed record LicenseFeesDueInput(
        int ContractId, string ContractNumber, string ClientName,
        decimal TotalFees, decimal Collected, decimal Remaining);

    /// <summary>بند تسليم مفتوح بحالته المشتقة من أحداثه (بند 10).</summary>
    public sealed record SnagAlertInput(
        int ProjectId, string ProjectName, int? SnagNumber, string Title,
        string? Location, string? Severity, string State,
        DateTime? DueDate, string? Responsible);

    /// <summary>مقترح أمر تغيير بانتظار الاعتماد بحالته المشتقة (بند 7).</summary>
    public sealed record ChangeOrderAlertInput(
        int ProjectId, string ProjectName, int Number, string Title,
        string State, decimal Net, DateTime? IssuedAtUtc,
        DateTime? ProposalExpiresAt, bool HasConflictingApprovals);

    /// <summary>
    /// سجل مستند بانتهائه (بند 11) — بلا رقم مستند أصلًا في
    /// المدخل فلا يتسرب لتنبيه أو ملخص؛ ومستند الموظف
    /// بوجهة صلاحيتها مرفقات الموظفين.
    /// </summary>
    public sealed record DocumentExpiryAlertInput(
        DocumentExpiry Document);

    /// <summary>
    /// موقف استحقاقات اتحاد ملاك واحد مجمّعًا من تنبيهاته
    /// الحية (OwnersUnionLogic.BuildDueAlerts): متأخر وقريب
    /// بمبلغيهما وعدد أقساطهما وأقرب استحقاق — بلا أسماء
    /// ملاك ولا هواتف في التنبيه المجمّع.
    /// </summary>
    public sealed record OwnersUnionDueInput(
        int AssociationId, string AssociationName,
        decimal OverdueAmount, int OverdueCount,
        decimal UpcomingAmount, int UpcomingCount,
        DateTime? EarliestDueDate);

    /// <summary>عهدة مفتوحة تجاوزت المدة (بند 19) — الاسم للعرض، والربط بالمعرف.</summary>
    public sealed record CustodyOverdueInput(
        int? EmployeeId, string HolderName, decimal Balance,
        DateTime OldestOpenDate, int AgeDays, int MaxAgeDays);

    /// <summary>
    /// بناء التنبيهات الذكية وملخص واتساب — منطق خالص بلا واجهة ولا قاعدة
    /// بيانات حتى يُختبر ببيانات اصطناعية. لا أرقام هواتف تدخل هنا أصلًا:
    /// المدخلات لا تحمل هاتفًا، فالنص المولّد خالٍ منه بالبناء.
    /// </summary>
    public static class SmartAlertsBuilder
    {
        // حدود مسمّاة (لا مفاتيح مناسبة في الإعدادات):
        /// <summary>نافذة «قرب ينتهي» للعقود، ومثلها للمنتهي حديثًا.</summary>
        public const int ContractExpiryWindowDays = 30;
        /// <summary>داخل هذه الأيام قبل الانتهاء الأولوية عاجلة؛
        /// المنتهي فعلًا ليس «عاجل جدًا» (انظر بناء العقود).</summary>
        public const int ContractUrgentDays = 7;
        /// <summary>بلا أي حركة على طلب الترخيص هذه المدة = واقف.</summary>
        public const int LicenseStalledDays = 14;
        /// <summary>وقوف بهذه المدة أو أكثر = عاجل.</summary>
        public const int LicenseStalledUrgentDays = 30;
        /// <summary>مستحق بهذا المبلغ أو أكثر = عاجل.</summary>
        public const decimal ReceivableUrgentAmount = 10000m;

        public static List<SmartAlert> Build(
            IEnumerable<ClientBalanceInput> clientBalances,
            IEnumerable<SupervisionReceivableInput> supervisionReceivables,
            IEnumerable<ContractExpiryInput> contracts,
            IEnumerable<LicenseWorkflowInput> licenseWorkflows,
            DateTime today,
            IEnumerable<IssuedLicenseInput>? issuedLicenses = null,
            IEnumerable<LicenseFeesDueInput>? licenseFees = null,
            IEnumerable<CustodyOverdueInput>? overdueCustodies = null,
            DebtAgingResult? debtAging = null,
            IEnumerable<SnagAlertInput>? snags = null,
            IEnumerable<ChangeOrderAlertInput>? changeOrders = null,
            IEnumerable<DocumentExpiryAlertInput>? documents = null,
            IEnumerable<OwnersUnionDueInput>? ownersUnions = null)
        {
            var alerts = new List<SmartAlert>();
            var day = today.Date;

            // 1) مستحق على عميل: رصيد سالب يعني المكتب صرف أكثر مما قبض منه.
            foreach (var c in clientBalances)
            {
                if (c.Balance >= 0)
                    continue;
                var due = -c.Balance;
                alerts.Add(new SmartAlert(
                    SmartAlertKind.Receivable,
                    due >= ReceivableUrgentAmount ? NotificationPriority.High : NotificationPriority.Medium,
                    $"مستحق على العميل {c.ClientName}",
                    $"رصيد العميل سالب بمقدار {Money(due)} (صُرف عليه أكثر مما قُبض منه).",
                    due,
                    c.LastActivity,
                    "آخر حركة")
                {
                    // رصيد العميل السالب هو وحده داخل إجمالي
                    // المستحقات بتعريف لوحة الصباح (المرآة داخله).
                    CountsTowardReceivablesTotal = true,
                    Target = new NotificationTarget(
                        NotificationTargetKind.Client, c.ClientId, "فتح العميل")
                });
            }

            // 2) أتعاب إشراف مستحقة غير محصّلة (+ مدفوع نيابةً غير مسترد).
            foreach (var s in supervisionReceivables)
            {
                var total = s.RemainingFees + s.RecoverableRemaining;
                if (total <= 0)
                    continue;
                var parts = new List<string>();
                if (s.RemainingFees > 0)
                    parts.Add($"أتعاب مستحقة غير محصّلة {Money(s.RemainingFees)}");
                if (s.RecoverableRemaining > 0)
                    parts.Add($"مدفوع نيابةً عنه غير مسترد {Money(s.RecoverableRemaining)}");
                var number = string.IsNullOrWhiteSpace(s.ContractNumber) ? $"#{s.ContractId}" : s.ContractNumber;
                alerts.Add(new SmartAlert(
                    SmartAlertKind.Receivable,
                    total >= ReceivableUrgentAmount ? NotificationPriority.High : NotificationPriority.Medium,
                    $"مستحق عقد إشراف {number} — {s.ClientName}",
                    string.Join(" + ", parts) +
                    ". (تفصيل عقدي لا يُضاف فوق إجمالي المستحقات: أتعاب " +
                    "خامات دفعها العميل مباشرة داخلة أصلًا في رصيد العميل " +
                    "بمرآتها، وإضافتها هنا تكررها.)",
                    total,
                    null, // لا تاريخ استحقاق مسجل للأتعاب — لا يُخترع
                    "تاريخ الاستحقاق")
                {
                    Target = new NotificationTarget(
                        NotificationTargetKind.SupervisionContract, s.ContractId, "فتح عقد الإشراف")
                });
            }

            // 3) عقود انتهت حديثًا أو تنتهي قريبًا (EndDate حقيقي فقط).
            foreach (var c in contracts)
            {
                var days = (c.EndDate.Date - day).Days;
                if (days < -ContractExpiryWindowDays || days > ContractExpiryWindowDays)
                    continue;
                var number = string.IsNullOrWhiteSpace(c.ContractNumber) ? $"#{c.ContractId}" : c.ContractNumber;
                // المنتهي فعلًا تذكير متوسط بتجديده/إغلاقه، لا
                // «عاجل جدًا» يبقى في صدارة الإشعارات ولوحة
                // الصباح بعد زوال موعد التصرف؛ العاجل جدًا ليوم
                // الانتهاء نفسه فقط. عقد الإشراف/الترخيص المؤرشف
                // لا يصل هنا أصلًا (يُستبعد عند الجمع): أرشفته
                // قرار إغلاق متعمد فلا تنبيه انتهاء له.
                var (title, detail, priority) = days < 0
                    ? ($"{c.FamilyLabel} {number} انتهى — {c.ClientName}",
                       $"انتهى العقد منذ {-days} يوم ولم يُجدَّد/يُغلق بعد.",
                       NotificationPriority.Medium)
                    : days == 0
                        ? ($"{c.FamilyLabel} {number} ينتهي اليوم — {c.ClientName}",
                           "تاريخ نهاية العقد هو اليوم.",
                           NotificationPriority.Critical)
                        : ($"{c.FamilyLabel} {number} قرب ينتهي — {c.ClientName}",
                           $"يتبقى {days} يوم على نهاية العقد.",
                           days <= ContractUrgentDays ? NotificationPriority.High : NotificationPriority.Medium);
                alerts.Add(new SmartAlert(
                    SmartAlertKind.ContractExpiring, priority, title, detail,
                    null, c.EndDate.Date, "تاريخ الانتهاء")
                {
                    Target = new NotificationTarget(c.TargetKind, c.ContractId, "فتح العقد")
                });
            }

            // 4) تراخيص واقفة: طلب نشط لم يكتمل، وبلا حركة منذ الحد،
            //    أو خطوته الحالية تجاوزت تاريخها المستحق، أو «مطلوب استيفاء».
            foreach (var w in licenseWorkflows)
            {
                if (w.Status != "نشطة" || w.ProgressPercentage >= 100m)
                    continue;
                var stalledDays = (day - w.LastActivity.Date).Days;
                var stepOverdue = w.StepDueDate.HasValue && w.StepDueDate.Value.Date < day;
                var needsCorrection = w.CurrentStepStatus == "مطلوب استيفاء";
                if (stalledDays < LicenseStalledDays && !stepOverdue && !needsCorrection)
                    continue;

                var priority = stalledDays >= LicenseStalledUrgentDays || stepOverdue || needsCorrection
                    ? NotificationPriority.High
                    : NotificationPriority.Medium;
                var where = new List<string>();
                if (!string.IsNullOrWhiteSpace(w.StageName))
                    where.Add($"المرحلة: {w.StageName}");
                if (!string.IsNullOrWhiteSpace(w.CurrentStepName))
                    where.Add($"الخطوة الحالية: {w.CurrentStepName}" +
                              (string.IsNullOrWhiteSpace(w.CurrentStepStatus) ? "" : $" ({w.CurrentStepStatus})"));
                where.Add($"نسبة الإنجاز {w.ProgressPercentage.ToString("0.#", CultureInfo.InvariantCulture)}%");
                where.Add(stalledDays > 0
                    ? $"آخر حركة منذ {stalledDays} يوم"
                    : "آخر حركة اليوم");
                if (stepOverdue)
                    where.Add($"تجاوزت الخطوة تاريخها المستحق منذ {(day - w.StepDueDate!.Value.Date).Days} يوم");

                alerts.Add(new SmartAlert(
                    SmartAlertKind.LicenseStalled, priority,
                    $"ترخيص واقف: {w.Title} — {w.ClientName}",
                    string.Join(" • ", where) + ".",
                    null,
                    w.StepDueDate?.Date ?? w.LastActivity.Date,
                    w.StepDueDate.HasValue ? "استحقاق الخطوة" : "آخر حركة")
                {
                    Target = new NotificationTarget(
                        NotificationTargetKind.LicenseWorkflow, w.WorkflowId, "فتح طلب الترخيص")
                });
            }

            // 5) رخص صادرة قربت تنتهي أو انتهت (بند 18): تنبيه عند
            //    60 يومًا ويشتد عند 30، والمنتهية تبقى حتى تُجدَّد.
            foreach (var license in issuedLicenses ?? Enumerable.Empty<IssuedLicenseInput>())
            {
                var priority = LicenseExpiryLogic.AlertPriority(license.ExpiryDate, day);
                if (priority == null)
                    continue;
                int days = LicenseExpiryLogic.DaysRemaining(license.ExpiryDate, day);
                string number = string.IsNullOrWhiteSpace(license.LicenseNumber)
                    ? "بلا رقم مسجل" : $"رقم {license.LicenseNumber}";
                var (title, detail) = days < 0
                    ? ($"رخصة منتهية ({number}) — {license.ClientName}",
                       $"انتهت الرخصة منذ {-days} يوم؛ جدّدها أو حدّث بياناتها في طلب الترخيص.")
                    : days == 0
                        ? ($"رخصة تنتهي اليوم ({number}) — {license.ClientName}",
                           "تاريخ انتهاء الرخصة هو اليوم.")
                        : ($"رخصة قربت تنتهي ({number}) — {license.ClientName}",
                           $"يتبقى {days} يوم على انتهاء الرخصة" +
                           (license.IssueDate.HasValue
                               ? $" (صدرت {license.IssueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})."
                               : "."));
                alerts.Add(new SmartAlert(
                    SmartAlertKind.LicenseExpiring, priority.Value, title, detail,
                    null, license.ExpiryDate.Date, "انتهاء الرخصة")
                {
                    Target = new NotificationTarget(
                        NotificationTargetKind.LicenseWorkflow, license.WorkflowId,
                        "فتح طلب الترخيص")
                });
            }

            // 6) باقي أتعاب عقود الترخيص مستحقًا ظاهرًا (بند 18).
            foreach (var fees in licenseFees ?? Enumerable.Empty<LicenseFeesDueInput>())
            {
                if (fees.Remaining <= 0)
                    continue;
                var number = string.IsNullOrWhiteSpace(fees.ContractNumber)
                    ? $"#{fees.ContractId}" : fees.ContractNumber;
                alerts.Add(new SmartAlert(
                    SmartAlertKind.LicenseFeesDue,
                    fees.Remaining >= ReceivableUrgentAmount
                        ? NotificationPriority.High : NotificationPriority.Medium,
                    $"باقي أتعاب عقد ترخيص {number} — {fees.ClientName}",
                    $"إجمالي الأتعاب {Money(fees.TotalFees)}، المحصّل {Money(fees.Collected)}، " +
                    $"والباقي المستحق {Money(fees.Remaining)}.",
                    fees.Remaining,
                    null, // لا تاريخ استحقاق مسجل لباقي الأتعاب — لا يُخترع
                    "تاريخ الاستحقاق")
                {
                    Target = new NotificationTarget(
                        NotificationTargetKind.LicenseContract, fees.ContractId,
                        "فتح عقد الترخيص")
                });
            }

            // 7) عهد مفتوحة تجاوزت المدة المسموحة (بند 19).
            foreach (var custody in overdueCustodies ?? Enumerable.Empty<CustodyOverdueInput>())
            {
                alerts.Add(new SmartAlert(
                    SmartAlertKind.CustodyOverdue,
                    custody.AgeDays >= custody.MaxAgeDays * 2
                        ? NotificationPriority.High : NotificationPriority.Medium,
                    $"عهدة مفتوحة منذ {custody.AgeDays} يوم — {custody.HolderName}",
                    $"رصيد العهدة {Money(custody.Balance)}، وأقدم مبلغ لم يُصفَّ بعد من " +
                    $"{custody.OldestOpenDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} " +
                    $"تجاوز المدة المسموحة ({custody.MaxAgeDays} يومًا) — صفِّها أو جدّدها.",
                    custody.Balance,
                    custody.OldestOpenDate.Date, "أقدم عهدة مفتوحة")
                {
                    Target = custody.EmployeeId.HasValue
                        ? new NotificationTarget(
                            NotificationTargetKind.Employee, custody.EmployeeId.Value,
                            "فتح الموظف")
                        : new NotificationTarget(
                            NotificationTargetKind.Treasury, null, "فتح الخزينة")
                });
            }

            // 8) مديونية موردين تجاوز عمرها 60 يومًا (بند 19) —
            //    تنبيه ملخص واحد، والتفصيل بشرائحه في لوحة الصباح.
            if (debtAging != null && debtAging.Over60.Amount > 0)
            {
                alerts.Add(new SmartAlert(
                    SmartAlertKind.SupplierDebtAged,
                    NotificationPriority.High,
                    $"مديونية موردين أقدم من 60 يومًا: {Money(debtAging.Over60.Amount)}",
                    $"{debtAging.Over60.InvoiceCount} فاتورة متبقٍّ منها هذا المبلغ، " +
                    $"وأقدم فاتورة غير مسددة من " +
                    $"{debtAging.OldestUnpaidInvoiceDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—"} " +
                    $"({debtAging.OldestUnpaidAgeDays} يوم). شرائح الأعمار في لوحة صباح المكتب.",
                    debtAging.Over60.Amount,
                    debtAging.OldestUnpaidInvoiceDate, "أقدم فاتورة غير مسددة")
                {
                    Target = new NotificationTarget(
                        NotificationTargetKind.Supplier, null, "فتح الموردين")
                });
            }

            // 9) بنود تسليم مانعة مفتوحة أو متأخرة (بند 10):
            //    تنبيه لوحة صباح فقط كما حسم سند، بلا مهمة تلقائية.
            //    المانع المفتوح يظهر ولو لم يتأخر بعد لأنه يمنع
            //    التسليم؛ وغير المانع يظهر عند تأخره عن موعده اليدوي.
            foreach (var snag in snags ?? Enumerable.Empty<SnagAlertInput>())
            {
                bool blocker = snag.Severity == SnagSeverities.Blocker;
                bool overdue = SnagLogic.IsOverdue(snag.State, snag.DueDate, day);
                if (!SnagStates.IsStillOpen(snag.State) || (!blocker && !overdue))
                    continue;
                string number = snag.SnagNumber.HasValue
                    ? $"S-{snag.SnagNumber.Value:000}" : "بند تسليم";
                alerts.Add(new SmartAlert(
                    SmartAlertKind.Snag,
                    blocker ? NotificationPriority.Critical
                        : NotificationPriority.High,
                    blocker
                        ? $"بند تسليم مانع مفتوح {number} — {snag.ProjectName}"
                        : $"بند تسليم متأخر {number} — {snag.ProjectName}",
                    $"{snag.Title} | {snag.Location} | الحالة: {snag.State}" +
                    (string.IsNullOrWhiteSpace(snag.Responsible)
                        ? string.Empty : $" | المسؤول: {snag.Responsible}") +
                    (overdue ? " | متأخر عن موعده" : string.Empty),
                    null, snag.DueDate, "موعد الإصلاح")
                {
                    Target = new NotificationTarget(
                        NotificationTargetKind.SiteProject, snag.ProjectId,
                        "فتح المشروع")
                });
            }

            // 10) مقترحات أوامر تغيير بانتظار اعتماد العميل
            //     (بند 7): المعلّق يظهر بعمره، وقرب انتهاء
            //     صلاحيته أو انتهاؤها عاجل، واعتمادان متزامنان
            //     تعارض عاجل جدًا لا يُخفى. لا تنفيذ ولا مال
            //     من مقترح — التنبيه للمتابعة فقط.
            foreach (var order in changeOrders
                         ?? Enumerable.Empty<ChangeOrderAlertInput>())
            {
                if (order.HasConflictingApprovals)
                {
                    alerts.Add(new SmartAlert(
                        SmartAlertKind.ChangeOrderPending,
                        NotificationPriority.Critical,
                        $"⚠ اعتمادان متزامنان لأمر تغيير CO-{order.Number:000} — {order.ProjectName}",
                        $"{order.Title} | سُجّل اعتمادان من جهازين؛ " +
                        "راجع تاريخ الأمر واحسم مع العميل قبل التنفيذ.",
                        order.Net, order.ProposalExpiresAt,
                        "صلاحية المقترح")
                    {
                        Target = new NotificationTarget(
                            NotificationTargetKind.SiteProject,
                            order.ProjectId, "فتح المشروع")
                    });
                    continue;
                }
                if (order.State != ChangeOrderStates.Proposed)
                    continue;
                bool expired = ChangeOrderLogic.IsProposalExpired(
                    order.State, order.ProposalExpiresAt, day);
                bool expiringSoon = !expired
                    && order.ProposalExpiresAt.HasValue
                    && (order.ProposalExpiresAt.Value.Date - day).Days <= 7;
                int ageDays = order.IssuedAtUtc.HasValue
                    ? Math.Max(0, (day - order.IssuedAtUtc.Value.Date).Days)
                    : 0;
                alerts.Add(new SmartAlert(
                    SmartAlertKind.ChangeOrderPending,
                    expired || expiringSoon
                        ? NotificationPriority.High
                        : NotificationPriority.Medium,
                    expired
                        ? $"انتهت صلاحية مقترح أمر تغيير CO-{order.Number:000} — {order.ProjectName}"
                        : $"مقترح أمر تغيير بانتظار الاعتماد CO-{order.Number:000} — {order.ProjectName}",
                    $"{order.Title} | صافي {Money(order.Net)} | " +
                    $"معلّق منذ {ageDays} يوم" +
                    (expired
                        ? " | انتهت صلاحيته: أعد إصداره برقم جديد قبل أي اعتماد"
                        : expiringSoon
                            ? " | صلاحيته قربت تنتهي"
                            : string.Empty),
                    order.Net, order.ProposalExpiresAt,
                    "صلاحية المقترح")
                {
                    Target = new NotificationTarget(
                        NotificationTargetKind.SiteProject,
                        order.ProjectId, "فتح المشروع")
                });
            }

            // 11) مستندات قربت تنتهي أو انتهت (بند 11): بمدة
            //     تنبيه كل سجل، والمؤجل ساري التأجيل صامت حتى
            //     تاريخه ثم يعود وحده، والمنتهي يبقى حتى
            //     يُجدَّد أو يُغلق صراحة. بلا رقم مستند هنا.
            foreach (var input in documents
                         ?? Enumerable.Empty<DocumentExpiryAlertInput>())
            {
                var document = input.Document;
                var priority = DocumentExpiryLogic.AlertPriority(
                    document, day);
                if (priority == null)
                    continue;
                int days = DocumentExpiryLogic.DaysRemaining(
                    document.ExpiryDate, day)!.Value;
                string owner = string.IsNullOrWhiteSpace(document.OwnerLabel)
                    ? document.Title
                    : $"{document.Title} — {document.OwnerLabel}";
                var (title, detail) = days < 0
                    ? ($"مستند منتهي: {owner}",
                       $"انتهى {document.Kind} منذ {-days} يوم؛ جدّده أو أغلقه بسبب صريح من سجل المستندات.")
                    : days == 0
                        ? ($"مستند ينتهي اليوم: {owner}",
                           $"تاريخ انتهاء {document.Kind} هو اليوم.")
                        : ($"مستند قرب ينتهي: {owner}",
                           $"يتبقى {days} يوم على انتهاء {document.Kind}.");
                if (!string.IsNullOrWhiteSpace(document.ResponsibleUsername))
                    detail += $" المسؤول: {document.ResponsibleUsername}.";
                bool employeeDocument =
                    DocumentExpiryKinds.IsEmployeeDocument(document.Kind)
                    || document.EmployeeId.HasValue;
                alerts.Add(new SmartAlert(
                    SmartAlertKind.DocumentExpiring, priority.Value,
                    title, detail,
                    null, document.ExpiryDate!.Value.Date, "انتهاء المستند")
                {
                    Target = new NotificationTarget(
                        employeeDocument
                            ? NotificationTargetKind.EmployeeDocumentExpiry
                            : NotificationTargetKind.DocumentExpiry,
                        document.Id, "فتح سجل المستندات")
                });
            }

            // 12) استحقاقات اتحاد ملاك يديره المكتب كخدمة
            //     مستمرة: تنبيه مجمّع واحد لكل اتحاد (لا تنبيه
            //     لكل وحدة يغرق اللوحة)، متأخره عاجل وقريبه
            //     متوسط، ويختفي وحده عند سداد الوحدات. لا يدخل
            //     «إجمالي المستحقات» — مال الاتحاد لا رصيد عميل.
            foreach (var input in ownersUnions
                         ?? Enumerable.Empty<OwnersUnionDueInput>())
            {
                if (input.OverdueCount == 0 && input.UpcomingCount == 0)
                    continue;
                bool overdue = input.OverdueCount > 0;
                string detail = overdue
                    ? $"متأخر {input.OverdueCount} قسط وحدة بمبلغ " +
                      $"{Money(input.OverdueAmount)}"
                    : $"قرب يستحق {input.UpcomingCount} قسط وحدة " +
                      $"بمبلغ {Money(input.UpcomingAmount)}";
                if (overdue && input.UpcomingCount > 0)
                    detail += $"، وقرب يستحق {input.UpcomingCount} " +
                              $"قسط آخر بمبلغ {Money(input.UpcomingAmount)}";
                detail += " — راجع مواقف الوحدات وسجّل السداد من شاشة الاتحاد.";
                alerts.Add(new SmartAlert(
                    SmartAlertKind.OwnersUnionDue,
                    overdue ? NotificationPriority.High
                            : NotificationPriority.Medium,
                    overdue
                        ? $"أقساط متأخرة في اتحاد {input.AssociationName}"
                        : $"أقساط قرب تستحق في اتحاد {input.AssociationName}",
                    detail,
                    overdue ? input.OverdueAmount
                            : input.UpcomingAmount,
                    input.EarliestDueDate, "أقرب استحقاق")
                {
                    Target = new NotificationTarget(
                        NotificationTargetKind.OwnersAssociation,
                        input.AssociationId, "فتح اتحاد الملاك")
                });
            }

            // ترتيب العرض: الأولوية أولًا، ثم الأقرب تاريخًا (بلا تاريخ أخيرًا)، ثم الأكبر مبلغًا.
            return alerts
                .OrderByDescending(a => a.Priority)
                .ThenBy(a => a.DueDate ?? DateTime.MaxValue)
                .ThenByDescending(a => a.Amount ?? 0m)
                .ToList();
        }

        private static string Money(decimal amount)
            => amount.ToString("N2", CultureInfo.InvariantCulture) + " ج.م";

        /// <summary>
        /// نص عربي جاهز للنسخ واللصق في واتساب — توليد فقط، بلا إرسال
        /// تلقائي. ملخص مجمّع لا تفصيل كامل: عدد وإجمالي وتاريخ
        /// مرجعي لكل مجموعة (أقرب انتهاء قادم للعقود/الرخص،
        /// وأقدم تاريخ مرجعي لما تاريخه في الماضي)، بلا أسماء عملاء/موردين ولا أكواد
        /// عقود ولا مبالغ فردية، لأن النص قد يصل لطرف ثالث؛
        /// التفصيل الكامل يبقى في صفحة الإشعارات داخل البرنامج.
        /// </summary>
        public static string BuildWhatsAppSummary(IReadOnlyList<SmartAlert> alerts, DateTime today)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"ملخص تنبيهات المكتب — {today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
            if (alerts.Count == 0)
            {
                sb.AppendLine("لا توجد تنبيهات حاليًا: لا مستحقات، ولا عقود أو رخص قربت تنتهي، ولا تراخيص واقفة، ولا عهد أو مديونية قديمة.");
                return sb.ToString().TrimEnd();
            }

            // بلا إجمالي مجموعة هنا: إجمالي المستحقات بتعريفه
            // الخاص يلي مباشرة، وإجمالي المجموعة الخام كان سيجمع
            // باقي عقود الإشراف فوق أرصدة العملاء ازدواجًا.
            AppendGroup(sb, alerts, SmartAlertKind.Receivable,
                "مستحقات على العملاء", today, includeTotal: false);
            // تعريف واحد بلا ازدواج كما لوحة الصباح: الإجمالي أرصدة
            // العملاء السالبة فقط؛ باقي عقود الإشراف لا يُجمع فوقه
            // (أتعاب خامات العميل في رصيده).
            var receivableAlerts = alerts
                .Where(a => a.Kind == SmartAlertKind.Receivable).ToList();
            if (receivableAlerts.Count > 0)
            {
                var receivableTotal = receivableAlerts
                    .Where(a => a.CountsTowardReceivablesTotal)
                    .Sum(a => a.Amount ?? 0m);
                sb.AppendLine(
                    $"إجمالي المستحقات (أرصدة العملاء السالبة بتعريف لوحة " +
                    $"الصباح، بلا إضافة باقي عقود الإشراف فوقها): " +
                    $"{Money(receivableTotal)}");
            }

            AppendGroup(sb, alerts, SmartAlertKind.LicenseFeesDue, "باقي أتعاب عقود الترخيص", today);
            AppendGroup(sb, alerts, SmartAlertKind.ContractExpiring, "عقود قربت تخلص", today);
            AppendGroup(sb, alerts, SmartAlertKind.LicenseExpiring, "رخص صادرة قربت تنتهي", today);
            AppendGroup(sb, alerts, SmartAlertKind.LicenseStalled, "تراخيص واقفة", today);
            AppendGroup(sb, alerts, SmartAlertKind.CustodyOverdue, "عهد مفتوحة قديمة", today);
            AppendGroup(sb, alerts, SmartAlertKind.SupplierDebtAged, "مديونية موردين قديمة", today);
            AppendGroup(sb, alerts, SmartAlertKind.Snag, "ملاحظات تسليم مانعة/متأخرة", today);
            AppendGroup(sb, alerts, SmartAlertKind.ChangeOrderPending, "مقترحات أوامر تغيير بانتظار الاعتماد", today);
            AppendGroup(sb, alerts, SmartAlertKind.DocumentExpiring, "مستندات قربت تنتهي أو انتهت", today);
            // استحقاقات اتحادات الملاك مجموعة مستقلة بلا جمع
            // فوق مستحقات العملاء (مال صندوق اتحاد لا رصيد عميل)
            AppendGroup(sb, alerts, SmartAlertKind.OwnersUnionDue, "استحقاقات اتحادات ملاك يديرها المكتب", today);
            return sb.ToString().TrimEnd();
        }

        private static void AppendGroup(
            StringBuilder sb, IReadOnlyList<SmartAlert> alerts,
            SmartAlertKind kind, string heading, DateTime today,
            bool includeTotal = true)
        {
            var group = alerts.Where(a => a.Kind == kind).ToList();
            if (group.Count == 0)
                return;
            sb.AppendLine();
            sb.AppendLine($"{heading} ({group.Count}):");
            var parts = new List<string> { $"العدد: {group.Count}" };
            if (includeTotal && group.Any(a => a.Amount.HasValue))
                parts.Add($"الإجمالي: {Money(group.Sum(a => a.Amount ?? 0m))}");
            // التاريخ المرجعي حسب النوع لا «أقرب» دائمًا:
            // انتهاء عقد/رخصة تاريخه قادم فالأقرب القادم هو
            // المرجع (وإن انتهت كلها فأحدث منتهٍ)، أما آخر
            // حركة/استحقاق فائت/أقدم عهدة أو فاتورة فتاريخها
            // في الماضي وأقدمها هو المرجع الصادق.
            var dated = group.Where(a => a.DueDate.HasValue).ToList();
            SmartAlert? reference = null;
            string referenceLabel = "";
            if (dated.Count > 0)
            {
                if (kind is SmartAlertKind.ContractExpiring
                        or SmartAlertKind.LicenseExpiring
                        or SmartAlertKind.DocumentExpiring)
                {
                    reference = dated
                        .Where(a => a.DueDate!.Value.Date >= today.Date)
                        .OrderBy(a => a.DueDate)
                        .FirstOrDefault();
                    if (reference != null)
                        referenceLabel = "أقرب تاريخ";
                    else
                    {
                        reference = dated.OrderByDescending(a => a.DueDate).First();
                        referenceLabel = "أحدث تاريخ مرجعي";
                    }
                }
                else
                {
                    reference = dated.OrderBy(a => a.DueDate).First();
                    referenceLabel = "أقدم تاريخ مرجعي";
                }
            }
            if (reference != null)
                parts.Add(
                    $"{referenceLabel} ({reference.DueLabel}): " +
                    reference.DueDate!.Value.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture));
            int urgent = group.Count(a =>
                a.Priority is NotificationPriority.High
                    or NotificationPriority.Critical);
            if (urgent > 0)
                parts.Add($"منها عاجل: {urgent}");
            sb.AppendLine("• " + string.Join(" — ", parts));
            sb.AppendLine("• التفصيل بالأسماء في صفحة الإشعارات بالبرنامج.");
        }
    }

    /// <summary>
    /// جمع مدخلات التنبيهات الذكية من مصادر البيانات الفعلية ثم بناؤها.
    /// قراءة فقط: لا يكتب شيئًا في القاعدة.
    /// </summary>
    public static class SmartAlertsService
    {
        public static List<SmartAlert> Load(
            AppDbContext context, DateTime today,
            int? licenseValidityMonths = null, int? custodyMaxAgeDays = null)
        {
            // إعدادا بندي 18 و19 من إعدادات المكتب ما لم يُمرَّرا صراحة
            // (الاختبارات تمررهما حتى لا تقرأ إعدادات جهاز حقيقي).
            var settings = licenseValidityMonths.HasValue && custodyMaxAgeDays.HasValue
                ? null : SettingsManager.CurrentSettings;
            int validityMonths = LicenseExpiryLogic.NormalizeSettingMonths(
                licenseValidityMonths ?? settings?.LicenseValidityMonths);
            int maxCustodyDays = CustodyAgingLogic.NormalizeMaxAgeDays(
                custodyMaxAgeDays ?? settings?.CustodyMaxAgeDays);

            return SmartAlertsBuilder.Build(
                LoadClientBalances(context),
                LoadSupervisionReceivables(context),
                LoadContractExpiries(context, today),
                LoadLicenseWorkflows(context),
                today,
                LoadIssuedLicenses(context, validityMonths),
                LoadLicenseFeesDue(context),
                LoadOverdueCustodies(context, today, maxCustodyDays),
                LoadDebtAging(context, today),
                LoadSnags(context),
                LoadChangeOrders(context),
                LoadDocuments(context),
                LoadOwnersUnions(context, today));
        }

        // استحقاقات اتحادات الملاك (إدارة مستمرة): مطالبات
        // صادرة متأخرة أو تستحق خلال نافذة التنبيه، مجمّعة
        // لكل اتحاد بنفس منطق شاشة الاتحاد — تعريف واحد
        // للمتأخر فلا ينحرف التنبيه عن الشاشة والبيان.
        private static List<OwnersUnionDueInput> LoadOwnersUnions(
            AppDbContext context, DateTime today)
        {
            var horizon = today.Date.AddDays(
                OwnersUnionLogic.DefaultUpcomingDays);
            var charges = context.OwnersCharges.AsNoTracking()
                .Include(c => c.Lines).ThenInclude(l => l.Unit)
                .Include(c => c.Lines).ThenInclude(l => l.Payments)
                .Where(c => c.Status
                                == OwnersUnionConstants.ChargeIssued
                            && c.DueDate <= horizon)
                .ToList();
            if (charges.Count == 0)
                return new List<OwnersUnionDueInput>();
            var associationIds = charges
                .Select(c => c.AssociationId).Distinct().ToList();
            var associations = context.OwnersAssociations
                .AsNoTracking()
                .Where(a => associationIds.Contains(a.Id))
                .ToList();
            var result = new List<OwnersUnionDueInput>();
            foreach (var association in associations)
            {
                var alerts = OwnersUnionLogic.BuildDueAlerts(
                    association,
                    charges.Where(c =>
                        c.AssociationId == association.Id).ToList(),
                    today);
                if (alerts.Count == 0) continue;
                var overdue = alerts.Where(a => a.IsOverdue).ToList();
                var upcoming = alerts.Where(a => !a.IsOverdue).ToList();
                result.Add(new OwnersUnionDueInput(
                    association.Id, association.Name,
                    overdue.Sum(a => a.Remaining), overdue.Count,
                    upcoming.Sum(a => a.Remaining), upcoming.Count,
                    alerts.Min(a => a.DueDate)));
            }
            return result;
        }

        // مستندات الانتهاء السارية (بند 11): الباني يحسم
        // التنبيه بمدة كل سجل وتأجيله؛ رقم المستند لا يُجمع
        // هنا أصلًا حتى لا يصل لتنبيه أو ملخص.
        private static List<DocumentExpiryAlertInput> LoadDocuments(
            AppDbContext context)
        {
            return context.DocumentExpiries.AsNoTracking()
                .Where(d => d.State == DocumentExpiryStates.Active
                            && d.ExpiryDate.HasValue)
                .Select(d => new DocumentExpiry
                {
                    Id = d.Id,
                    Title = d.Title,
                    Kind = d.Kind,
                    OwnerLabel = d.OwnerLabel,
                    EmployeeId = d.EmployeeId,
                    ExpiryDate = d.ExpiryDate,
                    AlertLeadDays = d.AlertLeadDays,
                    ResponsibleUsername = d.ResponsibleUsername,
                    State = d.State,
                    SnoozedUntil = d.SnoozedUntil
                })
                .ToList()
                .Select(d => new DocumentExpiryAlertInput(d))
                .ToList();
        }

        // رخص صادرة (بند 18): كل LicenseDetail له انتهاء مكتوب أو
        // إصدار يُشتق منه الانتهاء بمدة الرخصة/الإعداد. طلب مؤرشف
        // خارج — أرشفته قرار إغلاق متعمد.
        private static List<IssuedLicenseInput> LoadIssuedLicenses(
            AppDbContext context, int validityMonths)
        {
            return context.LicenseDetails
                .Include(d => d.Workflow)
                .ThenInclude(w => w.Client)
                .Where(d => !d.Workflow.IsArchived &&
                            (d.ExpiryDate.HasValue || d.IssueDate.HasValue))
                .ToList()
                .Select(d => new
                {
                    Detail = d,
                    Expiry = LicenseExpiryLogic.DeriveExpiry(
                        d.IssueDate, d.Duration, validityMonths, d.ExpiryDate)
                })
                .Where(x => x.Expiry.HasValue)
                .Select(x => new IssuedLicenseInput(
                    x.Detail.WorkflowId, x.Detail.Workflow.Title,
                    x.Detail.Workflow.Client?.OwnerName ?? "العميل",
                    x.Detail.LicenseNumber, x.Detail.IssueDate, x.Expiry!.Value))
                .ToList();
        }

        // باقي أتعاب عقود الترخيص (بند 18) بتعريف LicenseFeesLogic:
        // المحصّل وارد مرتبط صراحة بالعقد + قيد الدفعة الأولى
        // المرتبط بالعقد ولو لم يحمل رابط العقد بعد (قيود قديمة).
        // العقد المؤرشف خارج: أرشفته إغلاق متعمد فلا باقي معروضًا
        // له، وقيوده القائمة كما هي لا تُمس.
        private static List<LicenseFeesDueInput> LoadLicenseFeesDue(AppDbContext context)
        {
            var contracts = context.ProfessionalLicenseContracts
                .Include(c => c.Client)
                .Where(c => !c.IsArchived)
                .ToList();
            if (contracts.Count == 0)
                return new List<LicenseFeesDueInput>();

            var downPaymentTxIds = contracts
                .Where(c => c.DownPaymentTransactionId.HasValue)
                .Select(c => c.DownPaymentTransactionId!.Value).ToHashSet();
            var income = context.Transactions
                .Where(t => t.Type == TransactionType.Income &&
                            (t.ProfessionalLicenseContractId.HasValue ||
                             downPaymentTxIds.Contains(t.ID)))
                .Select(t => new { t.ID, t.ProfessionalLicenseContractId, t.Amount })
                .ToList();

            return contracts.Select(c =>
            {
                decimal linked = income
                    .Where(t => t.ProfessionalLicenseContractId == c.ID ||
                                (c.DownPaymentTransactionId.HasValue &&
                                 t.ID == c.DownPaymentTransactionId.Value))
                    .Sum(t => t.Amount);
                decimal collected = LicenseFeesLogic.Collected(
                    c.DownPaymentAmount, c.DownPaymentTransactionId, linked);
                return new LicenseFeesDueInput(
                    c.ID, c.ContractNumber, c.Client?.OwnerName ?? "العميل",
                    c.TotalFees, collected, c.TotalFees - collected);
            }).Where(f => f.Remaining > 0).ToList();
        }

        // عهد تجاوزت المدة (بند 19): FIFO من حركات الخزينة،
        // واسم صاحبها من الموظف بمعرفه لا من اسم الحساب.
        private static List<CustodyOverdueInput> LoadOverdueCustodies(
            AppDbContext context, DateTime today, int maxAgeDays)
        {
            var transactions = context.TreasuryTransactions.AsNoTracking().ToList();
            var overdue = CustodyAgingLogic.Compute(transactions, today)
                .Where(c => c.IsOverdue(maxAgeDays))
                .ToList();
            if (overdue.Count == 0)
                return new List<CustodyOverdueInput>();

            var employeeNames = context.Employees.AsNoTracking()
                .Select(e => new { e.Id, e.Name }).ToList()
                .ToDictionary(e => e.Id, e => e.Name);
            return overdue.Select(c => new CustodyOverdueInput(
                c.EmployeeId,
                c.EmployeeId.HasValue &&
                employeeNames.TryGetValue(c.EmployeeId.Value, out var name)
                    ? name
                    : c.AccountName,
                c.Balance, c.OldestOpenDate!.Value, c.OldestAgeDays, maxAgeDays))
                .ToList();
        }

        // مقترحات أوامر تغيير معلقة (بند 7): الحالة مشتقة من
        // الأحداث لا ذاكرة العمود، كتنبيه التسليم.
        private static List<ChangeOrderAlertInput> LoadChangeOrders(
            AppDbContext context)
        {
            var orders = context.ChangeOrders.AsNoTracking().ToList();
            if (orders.Count == 0)
                return new List<ChangeOrderAlertInput>();
            var orderIds = orders.Select(o => o.Id).ToList();
            var events = context.ChangeOrderEvents.AsNoTracking()
                .Where(e => orderIds.Contains(e.ChangeOrderId)).ToList();
            var lines = context.ChangeOrderLines.AsNoTracking()
                .Where(l => orderIds.Contains(l.ChangeOrderId)).ToList();
            var projectNames = context.SiteProjects.AsNoTracking()
                .Select(p => new { p.Id, p.ProjectName }).ToList()
                .ToDictionary(p => p.Id, p => p.ProjectName);
            return orders.Select(o =>
            {
                var derived = ChangeOrderLogic.Derive(
                    events.Where(e => e.ChangeOrderId == o.Id), o.State);
                return new ChangeOrderAlertInput(
                    o.ProjectId,
                    projectNames.TryGetValue(o.ProjectId, out var name)
                        ? name : "مشروع",
                    o.Number, o.Title, derived.State,
                    ChangeOrderLogic.Totals(
                        lines.Where(l => l.ChangeOrderId == o.Id)).Net,
                    o.IssuedAtUtc, o.ProposalExpiresAt,
                    derived.HasConflictingApprovals);
            }).ToList();
        }

        // بنود تسليم مفتوحة (بند 10): الحالة مشتقة من الأحداث
        // لا من ذاكرة العمود، حتى يظهر تنبيه ما بعد دمج جهازين
        // صحيحًا قبل أي مصالحة كتابية.
        private static List<SnagAlertInput> LoadSnags(AppDbContext context)
        {
            var notes = context.SiteNotes.AsNoTracking()
                .Where(n => n.IsSnag)
                .ToList();
            if (notes.Count == 0)
                return new List<SnagAlertInput>();
            var noteIds = notes.Select(n => n.Id).ToList();
            var events = context.SiteNoteEvents.AsNoTracking()
                .Where(e => noteIds.Contains(e.NoteId)).ToList();
            var projectNames = context.SiteProjects.AsNoTracking()
                .Select(p => new { p.Id, p.ProjectName }).ToList()
                .ToDictionary(p => p.Id, p => p.ProjectName);
            return notes.Select(n => new SnagAlertInput(
                n.ProjectId,
                projectNames.TryGetValue(n.ProjectId, out var name)
                    ? name : "مشروع",
                n.SnagNumber, n.Title, n.SnagLocation, n.SnagSeverity,
                SnagLogic.Derive(
                    events.Where(e => e.NoteId == n.Id), n.SnagState).State,
                n.DueDate, n.AssignedTo)).ToList();
        }

        // أعمار مديونية الموردين (بند 19) بنفس تعريف مستحق
        // الموردين في لوحة الصباح: فواتير المكتب ودفعات رصيد المورد.
        public static DebtAgingResult LoadDebtAging(AppDbContext context, DateTime today)
        {
            var invoices = context.PurchaseInvoices.AsNoTracking()
                .Where(i => i.Payer == FinancialSummaryService.SupplierDebtPayer)
                .Select(i => new InvoiceAgingInput(
                    i.SupplierOrContractorId, i.ID, i.InvoiceDate, i.TotalAmount))
                .ToList();
            var payments = context.SupplierPayments.AsNoTracking()
                .Where(FinancialSummaryService.SupplierBalancePaymentFilter)
                .Select(p => new SupplierPaymentAgingInput(
                    p.SupplierOrContractorId, p.PurchaseInvoiceId, p.Amount))
                .ToList();
            return DebtAgingLogic.Compute(invoices, payments, today);
        }

        // أرصدة العملاء بتعريف رصيد العميل المركزي نفسه الذي
        // تستخدمه لوحة الصباح وملخص الأرصدة
        // (FinancialSummaryService.ClientBalanceCreditTypes/
        // DebitTypes: وارد − (مصروف + تكلفة مشتريات + مرآة أتعاب
        // إشراف)؛ قيمة خامات العميل المباشرة نفسها خارج الرصيد).
        private static List<ClientBalanceInput> LoadClientBalances(AppDbContext context)
        {
            var creditTypes = FinancialSummaryService.ClientBalanceCreditTypes;
            var debitTypes = FinancialSummaryService.ClientBalanceDebitTypes;
            var income = context.Transactions
                .Where(t => t.ClientId != null && creditTypes.Contains(t.Type))
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                .ToList().ToDictionary(x => x.ClientId, x => x.Total);
            var expense = FinancialSummaryService
                .DeduplicateChangeOrderMirrors(context.Transactions
                    .Where(t => t.ClientId != null
                                && debitTypes.Contains(t.Type))
                    .ToList())
                .GroupBy(t => t.ClientId)
                .ToDictionary(g => g.Key,
                    g => g.Sum(t => t.Amount));
            var lastActivity = context.Transactions
                .Where(t => t.ClientId != null)
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, Last = g.Max(t => t.Date) })
                .ToList().ToDictionary(x => x.ClientId, x => x.Last);

            return context.Clients
                .Select(c => new { c.ID, c.OwnerName })
                .ToList()
                .Select(c => new ClientBalanceInput(
                    c.ID,
                    c.OwnerName,
                    (income.TryGetValue(c.ID, out var inc) ? inc : 0m)
                        - (expense.TryGetValue(c.ID, out var exp) ? exp : 0m),
                    lastActivity.TryGetValue(c.ID, out var last) ? last : null))
                .ToList();
        }

        // متبقي أتعاب عقود الإشراف بنفس تعريف SupervisionFeeService.
        // GetContractFeeSummaryAsync: المستحق (سجل الاستحقاق، أو TotalFees
        // لعقد الخدمة) − المحصّل أتعابًا، والمدفوع نيابةً − المسترد.
        // العقد المؤرشف خارج: أرشفته إغلاق متعمد فلا مستحق معروضًا
        // له، وسجل استحقاقه وتحصيلاته كما هي لا تُمس.
        private static List<SupervisionReceivableInput> LoadSupervisionReceivables(AppDbContext context)
        {
            var contracts = context.ProfessionalSupervisionContracts
                .Include(c => c.Client)
                .Where(c => !c.IsArchived)
                .ToList();
            if (contracts.Count == 0)
                return new List<SupervisionReceivableInput>();

            var accrued = FinancialSummaryService
                .DeduplicateChangeOrderAccruals(
                    context.SupervisionFeeAccruals.ToList())
                .GroupBy(a => a.SupervisionContractId)
                .ToDictionary(g => g.Key,
                    g => g.Sum(a => a.Amount));
            var collectedFees = context.SupervisionFeeCollections
                .Where(c => c.AllocatedTo == SupervisionCollectionAllocation.Fees)
                .GroupBy(c => c.SupervisionContractId)
                .Select(g => new { ContractId = g.Key, Total = g.Sum(c => c.Amount) })
                .ToList().ToDictionary(x => x.ContractId, x => x.Total);
            var recoverableCollected = context.SupervisionFeeCollections
                .Where(c => c.AllocatedTo == SupervisionCollectionAllocation.PassThroughRecoverable)
                .GroupBy(c => c.SupervisionContractId)
                .Select(g => new { ContractId = g.Key, Total = g.Sum(c => c.Amount) })
                .ToList().ToDictionary(x => x.ContractId, x => x.Total);

            // مدفوع نيابةً: مصروفات PassThrough دفعها المكتب في مشاريع العقد
            var projectContract = context.SiteProjects
                .Where(p => p.SupervisionContractId != null)
                .Select(p => new { p.Id, ContractId = p.SupervisionContractId!.Value })
                .ToList().ToDictionary(x => x.Id, x => x.ContractId);
            var recoverablePaid = new Dictionary<int, decimal>();
            if (projectContract.Count > 0)
            {
                var projectIds = projectContract.Keys.ToList();
                foreach (var row in context.SiteProjectExpenses
                             .Where(e => e.SiteProjectId.HasValue && projectIds.Contains(e.SiteProjectId.Value)
                                         && e.ExpenseKind == SiteExpenseKind.PassThrough
                                         && e.PaidBy == SiteExpensePaidBy.Office)
                             .Select(e => new { ProjectId = e.SiteProjectId!.Value, e.Amount })
                             .ToList())
                {
                    var contractId = projectContract[row.ProjectId];
                    recoverablePaid[contractId] =
                        (recoverablePaid.TryGetValue(contractId, out var sum) ? sum : 0m) + row.Amount;
                }
            }

            return contracts.Select(c =>
            {
                var accruedFees = c.EffectiveKind == SupervisionContractKind.Service
                    ? (c.TotalFees ?? 0m)
                    : (accrued.TryGetValue(c.ID, out var acc) ? acc : 0m);
                var remainingFees = accruedFees
                    - (collectedFees.TryGetValue(c.ID, out var col) ? col : 0m);
                var recoverableRemaining =
                    (recoverablePaid.TryGetValue(c.ID, out var paid) ? paid : 0m)
                    - (recoverableCollected.TryGetValue(c.ID, out var rec) ? rec : 0m);
                return new SupervisionReceivableInput(
                    c.ID, c.ContractNumber, c.Client?.OwnerName ?? "العميل",
                    remainingFees, recoverableRemaining);
            }).ToList();
        }

        // ثلاث عائلات العقود ذات EndDate الحقيقي — انتهاؤها تنبيه
        // حي هنا فقط (بند 17): NotificationService لم يعد يولّد
        // إشعارات مخزّنة مكررة لها. النافذة تُطبق في الباني.
        // المؤرشف من عائلتي الإشراف/الترخيص مستبعد (إغلاق متعمد)؛
        // عقود NewContracts القديمة بلا أرشفة ولا صفحة عرض.
        private static List<ContractExpiryInput> LoadContractExpiries(AppDbContext context, DateTime today)
        {
            var from = today.Date.AddDays(-SmartAlertsBuilder.ContractExpiryWindowDays);
            var to = today.Date.AddDays(SmartAlertsBuilder.ContractExpiryWindowDays);
            var result = new List<ContractExpiryInput>();

            result.AddRange(context.NewContracts
                .Include(c => c.Client)
                .Where(c => c.EndDate.HasValue && c.EndDate >= from && c.EndDate <= to)
                .ToList()
                .Select(c => new ContractExpiryInput(
                    "عقد", c.ID, c.ContractNumber ?? "", c.Client?.OwnerName ?? "العميل", c.EndDate!.Value,
                    NotificationTargetKind.LegacyContract)));
            result.AddRange(context.ProfessionalLicenseContracts
                .Include(c => c.Client)
                .Where(c => !c.IsArchived && c.EndDate.HasValue && c.EndDate >= from && c.EndDate <= to)
                .ToList()
                .Select(c => new ContractExpiryInput(
                    "عقد ترخيص", c.ID, c.ContractNumber, c.Client?.OwnerName ?? "العميل", c.EndDate!.Value,
                    NotificationTargetKind.LicenseContract)));
            result.AddRange(context.ProfessionalSupervisionContracts
                .Include(c => c.Client)
                .Where(c => !c.IsArchived && c.EndDate.HasValue && c.EndDate >= from && c.EndDate <= to)
                .ToList()
                .Select(c => new ContractExpiryInput(
                    "عقد إشراف", c.ID, c.ContractNumber, c.Client?.OwnerName ?? "العميل", c.EndDate!.Value,
                    NotificationTargetKind.SupervisionContract)));
            return result;
        }

        // طلبات الترخيص: Workflow نوعه «ترخيص» أو له LicenseDetail، غير
        // مؤرشف. آخر حركة = أحدث (سجل التاريخ، الحركات، بدء الخطوة
        // الحالية، إنشاء الطلب) — لا حقل UpdatedAt على Workflow نفسه.
        // الخطوة الحالية بالاشتقاق المشترك من المراحل/الخطوات، لا
        // CurrentStepId المخزّن الفارغ عمليًا: به يذكر التنبيه
        // المرحلة/الخطوة فعلًا ويطلق عند تجاوز استحقاقها أو
        // «مطلوب استيفاء» ولو كانت الحركة حديثة.
        private static List<LicenseWorkflowInput> LoadLicenseWorkflows(AppDbContext context)
        {
            var workflows = context.Workflows
                .Include(w => w.Client)
                .Include(w => w.WorkflowType)
                .Include(w => w.LicenseDetail)
                .Include(w => w.Stages)
                .ThenInclude(s => s.Steps)
                .Where(w => !w.IsArchived && w.Status == "نشطة" && w.ProgressPercentage < 100m)
                .ToList()
                .Where(w => w.WorkflowType?.Name == "ترخيص" || w.LicenseDetail != null)
                .ToList();
            if (workflows.Count == 0)
                return new List<LicenseWorkflowInput>();

            var ids = workflows.Select(w => w.Id).ToList();
            var lastHistory = context.WorkflowHistory
                .Where(h => ids.Contains(h.WorkflowId))
                .GroupBy(h => h.WorkflowId)
                .Select(g => new { WorkflowId = g.Key, Last = g.Max(h => h.CreatedAt) })
                .ToList().ToDictionary(x => x.WorkflowId, x => x.Last);
            var lastMovement = context.WorkflowMovements
                .Where(m => ids.Contains(m.WorkflowId))
                .GroupBy(m => m.WorkflowId)
                .Select(g => new { WorkflowId = g.Key, Last = g.Max(m => m.OccurredAt) })
                .ToList().ToDictionary(x => x.WorkflowId, x => x.Last);

            return workflows.Select(w =>
            {
                var currentStep =
                    WorkflowCurrentStepLogic.DeriveCurrentStep(w);
                var last = w.CreatedAt;
                if (lastHistory.TryGetValue(w.Id, out var h) && h > last) last = h;
                if (lastMovement.TryGetValue(w.Id, out var m) && m > last) last = m;
                if (currentStep?.StartDate is { } started && started > last) last = started;
                return new LicenseWorkflowInput(
                    w.Id, w.Title, w.Client?.OwnerName ?? "العميل", w.Status,
                    w.ProgressPercentage,
                    currentStep?.Stage?.Name,
                    currentStep?.Name,
                    currentStep?.Status,
                    currentStep?.DueDate,
                    last);
            }).ToList();
        }
    }
}
