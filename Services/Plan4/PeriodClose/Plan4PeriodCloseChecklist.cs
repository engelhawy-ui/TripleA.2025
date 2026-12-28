using System.Globalization;

namespace SimpleAccountingAppNew.Services.Plan4.PeriodClose
{
    /// <summary>
    /// قائمة فحص إقفال الفترة: تقييم بنود يدوية أو مولدة من وقائع
    /// الفترة. البند الإلزامي يجب أن ينجح، أو يُعلن غير منطبق
    /// بملحوظة مكتوبة؛ الفاشل أو المعلق يمنع الإقفال. بنود التحذير
    /// لا تمنع وحدها لكنها تُسجل في الحزمة المجمدة كما هي.
    /// منطق نقي بلا قاعدة ولا واجهة — تجميع الوقائع خطوة ربط لاحقة.
    /// </summary>
    public static class Plan4PeriodCloseChecklist
    {
        /// <summary>سماحية قرش واحد لفروق التقريب في الفحوص النقدية.</summary>
        public const decimal MoneyTolerance = 0.01m;

        public static Plan4ChecklistEvaluation Evaluate(
            IReadOnlyList<Plan4ChecklistItem>? items)
        {
            var blockers = new List<string>();
            var warnings = new List<string>();
            int requiredCount = 0;
            int requiredSatisfied = 0;
            int warningCount = 0;

            if (items is null || items.Count == 0)
            {
                blockers.Add("قائمة فحص الإقفال فارغة — لا إقفال بلا قائمة فحص مكتملة.");
                return new Plan4ChecklistEvaluation(
                    false, blockers, warnings, 0, 0, 0);
            }

            var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Plan4ChecklistItem item in items)
            {
                if (item is null)
                {
                    blockers.Add("قائمة الفحص بها بند فارغ.");
                    continue;
                }

                string code = (item.Code ?? string.Empty).Trim();
                string title = (item.Title ?? string.Empty).Trim();
                string label = title.Length > 0 ? title : code;
                if (code.Length == 0 || title.Length == 0)
                {
                    blockers.Add("بند في قائمة الفحص بلا كود أو عنوان.");
                    continue;
                }
                if (!seenCodes.Add(code))
                {
                    blockers.Add($"كود بند الفحص «{code}» مكرر في القائمة.");
                    continue;
                }

                bool hasJustification =
                    !string.IsNullOrWhiteSpace(item.Note)
                    || !string.IsNullOrWhiteSpace(item.Evidence);

                if (item.Severity == Plan4ChecklistSeverity.Required)
                {
                    requiredCount++;
                    switch (item.Status)
                    {
                        case Plan4ChecklistItemStatus.Passed:
                            requiredSatisfied++;
                            if (!hasJustification)
                                warnings.Add(
                                    $"بند «{label}» ناجح بلا دليل أو ملحوظة موثقة.");
                            break;
                        case Plan4ChecklistItemStatus.NotApplicable:
                            if (hasJustification)
                            {
                                requiredSatisfied++;
                            }
                            else
                            {
                                blockers.Add(
                                    $"بند «{label}» إلزامي وأُعلن غير منطبق بلا ملحوظة تبرير مكتوبة.");
                            }
                            break;
                        case Plan4ChecklistItemStatus.Failed:
                            blockers.Add($"بند «{label}» الإلزامي فاشل — عالجه قبل الإقفال.");
                            break;
                        default:
                            blockers.Add($"بند «{label}» الإلزامي لم يُفحص بعد.");
                            break;
                    }
                }
                else
                {
                    warningCount++;
                    switch (item.Status)
                    {
                        case Plan4ChecklistItemStatus.Failed:
                            warnings.Add($"بند تحذيري «{label}» فاشل — يُوثق ولا يمنع الإقفال وحده.");
                            break;
                        case Plan4ChecklistItemStatus.Pending:
                            warnings.Add($"بند تحذيري «{label}» لم يُفحص.");
                            break;
                        case Plan4ChecklistItemStatus.NotApplicable when !hasJustification:
                            warnings.Add($"بند تحذيري «{label}» غير منطبق بلا ملحوظة.");
                            break;
                    }
                }
            }

            if (requiredCount == 0)
                blockers.Add("قائمة الفحص بلا أي بند إلزامي — قائمة شكلية لا تكفي للإقفال.");

            return new Plan4ChecklistEvaluation(
                blockers.Count == 0, blockers, warnings,
                requiredCount, requiredSatisfied, warningCount);
        }

        /// <summary>
        /// بناء قائمة الفحص القياسية من وقائع الفترة: ميزان مراجعة،
        /// جرد خزينة، مطابقة بنك، أستاذ مساعد عملاء/موردين، مسودات،
        /// أرقام مكررة، قيود مستقبلية، نسخة احتياطية (إلزامية)،
        /// ومرفقات ناقصة وعهد سالبة (تحذير).
        /// </summary>
        public static IReadOnlyList<Plan4ChecklistItem> BuildStandard(
            Plan4PeriodCloseFacts facts, string checkedBy, DateTimeOffset checkedAt)
        {
            ArgumentNullException.ThrowIfNull(facts);
            string by = (checkedBy ?? string.Empty).Trim();

            Plan4ChecklistItem Item(
                string code, string title, Plan4ChecklistSeverity severity,
                Plan4ChecklistItemStatus status, string evidence, string? note = null) =>
                new(code, title, severity, status, evidence, note, by, checkedAt);

            Plan4ChecklistItem Money(
                string code, string title, decimal difference) =>
                Item(code, title, Plan4ChecklistSeverity.Required,
                    Math.Abs(Round(difference)) <= MoneyTolerance
                        ? Plan4ChecklistItemStatus.Passed
                        : Plan4ChecklistItemStatus.Failed,
                    $"الفرق {Format(Round(difference))}");

            Plan4ChecklistItem Count(
                string code, string title, Plan4ChecklistSeverity severity, int count) =>
                Item(code, title, severity,
                    count == 0
                        ? Plan4ChecklistItemStatus.Passed
                        : Plan4ChecklistItemStatus.Failed,
                    count < 0
                        ? $"عدد سالب ({count}) — بيانات التجميع مشكوك فيها"
                        : $"العدد {count}");

            var items = new List<Plan4ChecklistItem>
            {
                Money("TRIAL-BALANCE", "ميزان المراجعة متوازن (مدين = دائن)",
                    facts.TrialBalanceDebit - facts.TrialBalanceCredit),
            };

            // الخزينة: غياب الجرد بند معلق مانع، لا «غير منطبق».
            items.Add(facts.TreasuryDifference.HasValue
                ? Money("TREASURY-COUNT", "جرد الخزينة مطابق للدفتري",
                    facts.TreasuryDifference.Value)
                : Item("TREASURY-COUNT", "جرد الخزينة مطابق للدفتري",
                    Plan4ChecklistSeverity.Required,
                    Plan4ChecklistItemStatus.Pending,
                    "لم يُسجل جرد فعلي للخزينة بعد"));

            // البنك: غياب الحساب البنكي غير منطبق مبرر صراحة.
            items.Add(facts.BankDifference.HasValue
                ? Money("BANK-RECONCILIATION", "مطابقة البنك مع كشف الحساب",
                    facts.BankDifference.Value)
                : Item("BANK-RECONCILIATION", "مطابقة البنك مع كشف الحساب",
                    Plan4ChecklistSeverity.Required,
                    Plan4ChecklistItemStatus.NotApplicable,
                    "لا بيانات كشف حساب لهذه الفترة",
                    "لا حساب بنكي مستخدم في هذه الفترة"));

            items.Add(Money("CLIENT-SUBLEDGER",
                "أستاذ العملاء المساعد مطابق للحساب الرقابي",
                facts.ClientSubledgerDifference));
            items.Add(Money("SUPPLIER-SUBLEDGER",
                "أستاذ الموردين المساعد مطابق للحساب الرقابي",
                facts.SupplierSubledgerDifference));
            items.Add(Count("UNPOSTED-DRAFTS", "لا مسودات غير مرحّلة داخل الفترة",
                Plan4ChecklistSeverity.Required, facts.UnpostedDraftCount));
            items.Add(Count("DUPLICATE-DOCUMENTS", "لا أرقام مستندات مكررة",
                Plan4ChecklistSeverity.Required, facts.DuplicateDocumentNumberCount));
            items.Add(Count("FUTURE-DATED-ENTRIES", "لا قيود بتاريخ بعد نهاية الفترة",
                Plan4ChecklistSeverity.Required, facts.FutureDatedEntryCount));
            items.Add(Item("BACKUP-TAKEN", "نسخة احتياطية قبل الإقفال",
                Plan4ChecklistSeverity.Required,
                facts.BackupTaken
                    ? Plan4ChecklistItemStatus.Passed
                    : Plan4ChecklistItemStatus.Failed,
                facts.BackupTaken ? "أُخذت نسخة احتياطية" : "لم تُؤخذ نسخة احتياطية"));
            items.Add(Count("MISSING-ATTACHMENTS", "مستندات بلا مرفق",
                Plan4ChecklistSeverity.Warning, facts.MissingAttachmentCount));
            items.Add(Count("NEGATIVE-CUSTODY", "عهد سالبة تحتاج تفسيرًا",
                Plan4ChecklistSeverity.Warning, facts.NegativeCustodyCount));

            return items;
        }

        internal static decimal Round(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static string Format(decimal value) =>
            value.ToString("0.00", CultureInfo.InvariantCulture);
    }
}
