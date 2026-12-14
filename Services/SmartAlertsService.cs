using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;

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
        LicenseStalled = 3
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

        public bool HasTarget => Target != null;
        public string OpenLabel => Target?.OpenLabel ?? "فتح المرتبط";

        public string KindLabel => Kind switch
        {
            SmartAlertKind.Receivable => "مستحق",
            SmartAlertKind.ContractExpiring => "عقد ينتهي",
            SmartAlertKind.LicenseStalled => "ترخيص واقف",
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
        /// <summary>داخل هذه الأيام (أو بعد الانتهاء) الأولوية عاجلة.</summary>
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
            DateTime today)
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
                    string.Join(" + ", parts) + ".",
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
                var (title, detail, priority) = days < 0
                    ? ($"{c.FamilyLabel} {number} انتهى — {c.ClientName}",
                       $"انتهى العقد منذ {-days} يوم ولم يُجدَّد/يُغلق بعد.",
                       NotificationPriority.Critical)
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

            // ترتيب العرض: الأولوية أولًا، ثم الأقرب تاريخًا (بلا تاريخ أخيرًا)، ثم الأكبر مبلغًا.
            return alerts
                .OrderByDescending(a => a.Priority)
                .ThenBy(a => a.DueDate ?? DateTime.MaxValue)
                .ThenByDescending(a => a.Amount ?? 0m)
                .ToList();
        }

        private static string Money(decimal amount)
            => amount.ToString("N2", CultureInfo.InvariantCulture) + " ج.م";

        /// <summary>أقصى أسطر لكل مجموعة في ملخص واتساب حتى لا يطول النص.</summary>
        public const int WhatsAppMaxLinesPerGroup = 15;

        /// <summary>
        /// نص عربي جاهز للنسخ واللصق في واتساب — توليد فقط، بلا إرسال
        /// تلقائي وبلا أرقام هواتف (المدخلات لا تحملها أصلًا).
        /// </summary>
        public static string BuildWhatsAppSummary(IReadOnlyList<SmartAlert> alerts, DateTime today)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"ملخص تنبيهات المكتب — {today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
            if (alerts.Count == 0)
            {
                sb.AppendLine("لا توجد تنبيهات حاليًا: لا مستحقات، ولا عقود قربت تنتهي، ولا تراخيص واقفة.");
                return sb.ToString().TrimEnd();
            }

            AppendGroup(sb, alerts, SmartAlertKind.Receivable, "مستحقات على العملاء");
            var receivableTotal = alerts
                .Where(a => a.Kind == SmartAlertKind.Receivable)
                .Sum(a => a.Amount ?? 0m);
            if (receivableTotal > 0)
                sb.AppendLine($"إجمالي المستحقات: {Money(receivableTotal)}");

            AppendGroup(sb, alerts, SmartAlertKind.ContractExpiring, "عقود قربت تخلص");
            AppendGroup(sb, alerts, SmartAlertKind.LicenseStalled, "تراخيص واقفة");
            return sb.ToString().TrimEnd();
        }

        private static void AppendGroup(
            StringBuilder sb, IReadOnlyList<SmartAlert> alerts, SmartAlertKind kind, string heading)
        {
            var group = alerts.Where(a => a.Kind == kind).ToList();
            if (group.Count == 0)
                return;
            sb.AppendLine();
            sb.AppendLine($"{heading} ({group.Count}):");
            foreach (var alert in group.Take(WhatsAppMaxLinesPerGroup))
            {
                var amount = alert.Amount.HasValue ? $" — {Money(alert.Amount.Value)}" : "";
                var due = alert.DueDate.HasValue
                    ? $" — {alert.DueLabel}: {alert.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
                    : "";
                sb.AppendLine($"• [{alert.PriorityLabel}] {alert.Title}{amount}{due}");
            }
            if (group.Count > WhatsAppMaxLinesPerGroup)
                sb.AppendLine($"• … و{group.Count - WhatsAppMaxLinesPerGroup} تنبيه آخر في صفحة الإشعارات.");
        }
    }

    /// <summary>
    /// جمع مدخلات التنبيهات الذكية من مصادر البيانات الفعلية ثم بناؤها.
    /// قراءة فقط: لا يكتب شيئًا في القاعدة.
    /// </summary>
    public static class SmartAlertsService
    {
        public static List<SmartAlert> Load(AppDbContext context, DateTime today)
        {
            return SmartAlertsBuilder.Build(
                LoadClientBalances(context),
                LoadSupervisionReceivables(context),
                LoadContractExpiries(context, today),
                LoadLicenseWorkflows(context),
                today);
        }

        // أرصدة العملاء بنفس تعريف CheckClientBalances/ملخص الأرصدة:
        // وارد (Income) − (مصروفات Expense + تكلفة مشتريات CostOfPurchase
        // + أتعاب إشراف مستحقة SupervisionFeeAccrual؛ قيمة خامات العميل
        // المباشرة نفسها خارج الرصيد).
        private static List<ClientBalanceInput> LoadClientBalances(AppDbContext context)
        {
            var income = context.Transactions
                .Where(t => t.ClientId != null && t.Type == TransactionType.Income)
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                .ToList().ToDictionary(x => x.ClientId, x => x.Total);
            var expense = context.Transactions
                .Where(t => t.ClientId != null &&
                            (t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase
                             || t.Type == TransactionType.SupervisionFeeAccrual))
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                .ToList().ToDictionary(x => x.ClientId, x => x.Total);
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
        private static List<SupervisionReceivableInput> LoadSupervisionReceivables(AppDbContext context)
        {
            var contracts = context.ProfessionalSupervisionContracts
                .Include(c => c.Client)
                .ToList();
            if (contracts.Count == 0)
                return new List<SupervisionReceivableInput>();

            var accrued = context.SupervisionFeeAccruals
                .GroupBy(a => a.SupervisionContractId)
                .Select(g => new { ContractId = g.Key, Total = g.Sum(a => a.Amount) })
                .ToList().ToDictionary(x => x.ContractId, x => x.Total);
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
                .Where(c => c.EndDate.HasValue && c.EndDate >= from && c.EndDate <= to)
                .ToList()
                .Select(c => new ContractExpiryInput(
                    "عقد ترخيص", c.ID, c.ContractNumber, c.Client?.OwnerName ?? "العميل", c.EndDate!.Value,
                    NotificationTargetKind.LicenseContract)));
            result.AddRange(context.ProfessionalSupervisionContracts
                .Include(c => c.Client)
                .Where(c => c.EndDate.HasValue && c.EndDate >= from && c.EndDate <= to)
                .ToList()
                .Select(c => new ContractExpiryInput(
                    "عقد إشراف", c.ID, c.ContractNumber, c.Client?.OwnerName ?? "العميل", c.EndDate!.Value,
                    NotificationTargetKind.SupervisionContract)));
            return result;
        }

        // طلبات الترخيص: Workflow نوعه «ترخيص» أو له LicenseDetail، غير
        // مؤرشف. آخر حركة = أحدث (سجل التاريخ، الحركات، بدء الخطوة
        // الحالية، إنشاء الطلب) — لا حقل UpdatedAt على Workflow نفسه.
        private static List<LicenseWorkflowInput> LoadLicenseWorkflows(AppDbContext context)
        {
            var workflows = context.Workflows
                .Include(w => w.Client)
                .Include(w => w.WorkflowType)
                .Include(w => w.LicenseDetail)
                .Include(w => w.CurrentStep)
                .ThenInclude(s => s!.Stage)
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
                var last = w.CreatedAt;
                if (lastHistory.TryGetValue(w.Id, out var h) && h > last) last = h;
                if (lastMovement.TryGetValue(w.Id, out var m) && m > last) last = m;
                if (w.CurrentStep?.StartDate is { } started && started > last) last = started;
                return new LicenseWorkflowInput(
                    w.Id, w.Title, w.Client?.OwnerName ?? "العميل", w.Status,
                    w.ProgressPercentage,
                    w.CurrentStep?.Stage?.Name,
                    w.CurrentStep?.Name,
                    w.CurrentStep?.Status,
                    w.CurrentStep?.DueDate,
                    last);
            }).ToList();
        }
    }
}
