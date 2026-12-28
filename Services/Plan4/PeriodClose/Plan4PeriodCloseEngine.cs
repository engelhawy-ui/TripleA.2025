
namespace SimpleAccountingAppNew.Services.Plan4.PeriodClose
{
    /// <summary>
    /// محرك إقفال الفترات (خطة 4، مسار 11): حالة في الذاكرة نقية
    /// بلا قاعدة ولا واجهة، تفرض أربع قواعد معًا:
    /// 1) قائمة فحص مكتملة قبل أي إقفال.
    /// 2) إقفال متسلسل: الفترات تُسجل شهورًا متجاورة، ولا تُقفل
    ///    فترة وسابقتها غير مقفلة.
    /// 3) كل إقفال ينتج حزمة مجمدة ببصمة مربوطة ببصمة الحزمة
    ///    السابقة في السلسلة، وتبقى محفوظة حتى بعد إعادة الفتح.
    /// 4) إعادة الفتح بترتيب عكسي فقط (أحدث فترة مقفلة أولًا)،
    ///    وبسبب مكتوب، وبمعتمِد غير الطالب — لا اعتماد ذاتي.
    /// الحفظ في قاعدة وفرض الحارس على مسارات الترحيل خطوتا ربط
    /// لاحقتان؛ هنا القرار والحالة وسجل التدقيق فقط.
    /// </summary>
    public sealed class Plan4PeriodCloseEngine
    {
        /// <summary>أقل طول مقبول لسبب إعادة الفتح بعد قص المسافات.</summary>
        public const int MinimumReopenReasonLength = 5;

        private readonly object _gate = new();
        private readonly List<Plan4PeriodId> _order = new();
        private readonly Dictionary<Plan4PeriodId, PeriodRecord> _periods = new();
        private readonly List<Plan4PeriodAuditEvent> _audit = new();

        /// <summary>كل الحزم بترتيب أحداث إقفالها الفعلي — هذا ترتيب سلسلة البصمات.</summary>
        private readonly List<Plan4FrozenPeriodPackage> _packageChain = new();
        private long _auditSequence;

        private sealed class PeriodRecord
        {
            public Plan4PeriodStatus Status = Plan4PeriodStatus.Open;
            public List<Plan4FrozenPeriodPackage> Packages = new();
            public Plan4FrozenPeriodPackage? CurrentPackage;
            public int ReopenCount;
            public string? LastReopenReason;
            public string? LastReopenRequestedBy;
            public string? LastReopenApprovedBy;
            public DateTimeOffset LastEventAt;
        }

        /// <summary>
        /// تسجيل فترة جديدة. أول فترة أي شهر صالح، وكل فترة بعدها
        /// يجب أن تكون الشهر التالي مباشرة لآخر مسجلة — لا فجوات
        /// ولا رجوع للخلف، حتى يبقى التسلسل قابلًا للفرض.
        /// </summary>
        public Plan4PeriodOperationResult RegisterPeriod(
            Plan4PeriodId period, string actor, DateTimeOffset at)
        {
            lock (_gate)
            {
                var errors = new List<string>();
                if (!period.IsValid)
                    errors.Add($"الفترة {period} غير صالحة.");
                if (string.IsNullOrWhiteSpace(actor))
                    errors.Add("تسجيل الفترة يتطلب فاعلًا معروفًا.");
                if (_periods.ContainsKey(period))
                    errors.Add($"الفترة {period} مسجلة بالفعل.");
                else if (_order.Count > 0 && period != _order[^1].Next)
                    errors.Add(
                        $"الفترات تُسجل بالتسلسل الشهري المتجاور: بعد {_order[^1]} تأتي {_order[^1].Next} لا {period}.");
                if (errors.Count > 0)
                    return Plan4PeriodOperationResult.Fail(errors);

                _order.Add(period);
                _periods[period] = new PeriodRecord { LastEventAt = at };
                AddAudit("PERIOD-REGISTERED", period, actor.Trim(), at,
                    $"سُجلت الفترة {period} مفتوحة.");
                return Plan4PeriodOperationResult.Ok();
            }
        }

        /// <summary>هل تقبل الفترة ترحيلًا؟ المقفلة لا، وغير المسجلة لا.</summary>
        public bool CanPost(Plan4PeriodId period)
        {
            lock (_gate)
            {
                return _periods.TryGetValue(period, out PeriodRecord? record)
                    && record.Status != Plan4PeriodStatus.Closed;
            }
        }

        public Plan4PeriodSnapshot? GetSnapshot(Plan4PeriodId period)
        {
            lock (_gate)
            {
                return _periods.TryGetValue(period, out PeriodRecord? record)
                    ? Snapshot(period, record)
                    : null;
            }
        }

        public IReadOnlyList<Plan4PeriodSnapshot> Snapshots()
        {
            lock (_gate)
            {
                var result = new List<Plan4PeriodSnapshot>(_order.Count);
                foreach (Plan4PeriodId period in _order)
                    result.Add(Snapshot(period, _periods[period]));
                return result;
            }
        }

        /// <summary>كل حزم الفترة المجمدة بترتيب إقفالها، بما فيها ما سبق إعادة فتح.</summary>
        public IReadOnlyList<Plan4FrozenPeriodPackage> PackagesOf(Plan4PeriodId period)
        {
            lock (_gate)
            {
                return _periods.TryGetValue(period, out PeriodRecord? record)
                    ? new List<Plan4FrozenPeriodPackage>(record.Packages)
                    : Array.Empty<Plan4FrozenPeriodPackage>();
            }
        }

        public IReadOnlyList<Plan4PeriodAuditEvent> AuditTrail()
        {
            lock (_gate)
            {
                return new List<Plan4PeriodAuditEvent>(_audit);
            }
        }

        /// <summary>
        /// إقفال فترة: قائمة فحص مكتملة، سابقتها مقفلة (تسلسل)،
        /// أرصدة متوازنة تمامًا بالقرش، ووقت لا يسبق آخر حدث لها
        /// ولا إقفال سابقتها. عند النجاح تُجمد الحزمة ببصمتها
        /// المربوطة بسابقتها في السلسلة وتصبح الفترة غير قابلة
        /// للترحيل. الفشل لا يغير أي حالة.
        /// </summary>
        public Plan4PeriodCloseResult ClosePeriod(
            Plan4PeriodId period,
            IReadOnlyList<Plan4ChecklistItem> checklist,
            IReadOnlyList<Plan4PeriodBalanceLine> balances,
            string closedBy,
            DateTimeOffset closedAt)
        {
            ArgumentNullException.ThrowIfNull(checklist);
            ArgumentNullException.ThrowIfNull(balances);
            lock (_gate)
            {
                var errors = new List<string>();
                string actor = (closedBy ?? string.Empty).Trim();
                if (actor.Length == 0)
                    errors.Add("الإقفال يتطلب فاعلًا معروفًا.");

                if (!_periods.TryGetValue(period, out PeriodRecord? record))
                {
                    errors.Add($"الفترة {period} غير مسجلة أصلًا.");
                    return new Plan4PeriodCloseResult(
                        false, errors, Array.Empty<string>(), null);
                }

                if (record.Status == Plan4PeriodStatus.Closed)
                    errors.Add($"الفترة {period} مقفلة بالفعل.");

                // إقفال متسلسل: أقدم فترة سابقة غير مقفلة تمنع.
                foreach (Plan4PeriodId earlier in _order)
                {
                    if (earlier >= period) break;
                    if (_periods[earlier].Status != Plan4PeriodStatus.Closed)
                    {
                        errors.Add(
                            $"الإقفال بالتسلسل: الفترة السابقة {earlier} غير مقفلة، فلا تُقفل {period} قبلها.");
                        break;
                    }
                }

                Plan4ChecklistEvaluation evaluation =
                    Plan4PeriodCloseChecklist.Evaluate(checklist);
                errors.AddRange(evaluation.Blockers);

                errors.AddRange(ValidateBalances(balances));

                if (closedAt < record.LastEventAt)
                    errors.Add("وقت الإقفال يسبق آخر حدث موثق لهذه الفترة.");
                Plan4FrozenPeriodPackage? previousPeriodPackage =
                    PreviousPeriodCurrentPackage(period);
                if (previousPeriodPackage is not null
                    && closedAt < previousPeriodPackage.ClosedAt)
                    errors.Add("وقت الإقفال يسبق وقت إقفال الفترة السابقة.");

                if (errors.Count > 0)
                    return new Plan4PeriodCloseResult(
                        false, errors, evaluation.Warnings, null);

                // سلسلة البصمات بترتيب أحداث الإقفال الفعلي: كل
                // حزمة ترتبط بآخر حزمة أُنشئت قبلها أيًا كانت فترتها،
                // فيبقى التحقق صحيحًا بعد إعادة فتح وإقفال متعدد.
                string? previousFingerprint =
                    _packageChain.Count > 0 ? _packageChain[^1].Fingerprint : null;

                Plan4FrozenPeriodPackage package = Plan4FrozenPeriodPackage.Create(
                    period, record.Packages.Count + 1, actor, closedAt,
                    previousFingerprint, checklist, balances);

                record.Packages.Add(package);
                _packageChain.Add(package);
                record.CurrentPackage = package;
                record.Status = Plan4PeriodStatus.Closed;
                record.LastEventAt = closedAt;
                AddAudit("PERIOD-CLOSED", period, actor, closedAt,
                    $"أُقفلت الفترة {period} (إقفال رقم {package.CloseSequence}) ببصمة {package.Fingerprint}.");
                return new Plan4PeriodCloseResult(
                    true, Array.Empty<string>(), evaluation.Warnings, package);
            }
        }

        /// <summary>
        /// إعادة فتح فترة مقفلة: أحدث مقفلة فقط (ترتيب عكسي)،
        /// بسبب مكتوب، وبطلب من شخص واعتماد شخص آخر، ووقت لا
        /// يسبق الإقفال. الحزمة المجمدة لا تُحذف ولا تُعدل؛
        /// تُحفظ في التاريخ وإعادة الإقفال تنتج حزمة جديدة
        /// مربوطة بها. الفشل لا يغير أي حالة.
        /// </summary>
        public Plan4PeriodReopenResult ReopenPeriod(
            Plan4PeriodId period,
            string? reason,
            string? requestedBy,
            string? approvedBy,
            DateTimeOffset reopenedAt)
        {
            lock (_gate)
            {
                var errors = new List<string>();
                if (!_periods.TryGetValue(period, out PeriodRecord? record))
                {
                    errors.Add($"الفترة {period} غير مسجلة أصلًا.");
                    return new Plan4PeriodReopenResult(
                        false, errors, Array.Empty<string>(), null);
                }

                if (record.Status != Plan4PeriodStatus.Closed)
                    errors.Add($"الفترة {period} ليست مقفلة، فلا إعادة فتح لها.");

                // ترتيب عكسي: أي فترة لاحقة مقفلة تمنع فتح هذه.
                foreach (Plan4PeriodId later in _order)
                {
                    if (later <= period) continue;
                    if (_periods[later].Status == Plan4PeriodStatus.Closed)
                    {
                        errors.Add(
                            $"إعادة الفتح بترتيب عكسي: الفترة اللاحقة {later} ما زالت مقفلة، أعد فتحها أولًا.");
                        break;
                    }
                }

                string cleanReason = (reason ?? string.Empty).Trim();
                if (cleanReason.Length < MinimumReopenReasonLength)
                    errors.Add("إعادة الفتح تتطلب سببًا مكتوبًا واضحًا يُحفظ في سجل التدقيق.");

                string requester = (requestedBy ?? string.Empty).Trim();
                string approver = (approvedBy ?? string.Empty).Trim();
                if (requester.Length == 0 || approver.Length == 0)
                    errors.Add("إعادة الفتح تتطلب طالبًا ومعتمِدًا معروفين.");
                else if (string.Equals(requester, approver, StringComparison.OrdinalIgnoreCase))
                    errors.Add("لا اعتماد ذاتي: معتمِد إعادة الفتح يجب أن يكون شخصًا آخر غير الطالب.");

                if (record.CurrentPackage is not null
                    && reopenedAt < record.CurrentPackage.ClosedAt)
                    errors.Add("وقت إعادة الفتح يسبق وقت الإقفال.");
                if (reopenedAt < record.LastEventAt)
                    errors.Add("وقت إعادة الفتح يسبق آخر حدث موثق لهذه الفترة.");

                if (errors.Count > 0)
                    return new Plan4PeriodReopenResult(
                        false, errors, Array.Empty<string>(), null);

                record.Status = Plan4PeriodStatus.Reopened;
                record.CurrentPackage = null;
                record.ReopenCount++;
                record.LastReopenReason = cleanReason;
                record.LastReopenRequestedBy = requester;
                record.LastReopenApprovedBy = approver;
                record.LastEventAt = reopenedAt;
                AddAudit("PERIOD-REOPENED", period, requester, reopenedAt,
                    $"أُعيد فتح الفترة {period}. السبب: {cleanReason}",
                    approver);
                return new Plan4PeriodReopenResult(
                    true, Array.Empty<string>(), Array.Empty<string>(),
                    Snapshot(period, record));
            }
        }

        /// <summary>
        /// التحقق من كل الحزم المجمدة وسلسلة بصماتها بترتيب أحداث
        /// الإقفال الفعلي: كل حزمة سليمة البصمة، وكل حزمة بعد
        /// الأولى مربوطة ببصمة الحزمة التي أُنشئت قبلها مباشرة.
        /// </summary>
        public Plan4PeriodOperationResult VerifyAllPackages()
        {
            lock (_gate)
            {
                var errors = new List<string>();
                string? expectedPrevious = null;
                foreach (Plan4FrozenPeriodPackage package in _packageChain)
                {
                    if (!package.Verify())
                        errors.Add(
                            $"بصمة حزمة الفترة {package.Period} (إقفال {package.CloseSequence}) لا تطابق محتواها.");
                    if (!string.Equals(package.PreviousFingerprint, expectedPrevious,
                            StringComparison.Ordinal))
                        errors.Add(
                            $"سلسلة بصمات حزمة الفترة {package.Period} (إقفال {package.CloseSequence}) منقطعة عن سابقتها.");
                    expectedPrevious = package.Fingerprint;
                }
                return errors.Count == 0
                    ? Plan4PeriodOperationResult.Ok()
                    : Plan4PeriodOperationResult.Fail(errors);
            }
        }

        private Plan4FrozenPeriodPackage? PreviousPeriodCurrentPackage(Plan4PeriodId period)
        {
            Plan4FrozenPeriodPackage? found = null;
            foreach (Plan4PeriodId earlier in _order)
            {
                if (earlier >= period) break;
                found = _periods[earlier].CurrentPackage ?? found;
            }
            return found;
        }

        private static List<string> ValidateBalances(
            IReadOnlyList<Plan4PeriodBalanceLine> balances)
        {
            var errors = new List<string>();
            if (balances.Count == 0)
            {
                errors.Add("لا أرصدة في حزمة الإقفال — ميزان مراجعة الفترة مطلوب ولو بلا حركة موثقة.");
                return errors;
            }

            var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            decimal totalDebit = 0m, totalCredit = 0m;
            foreach (Plan4PeriodBalanceLine line in balances)
            {
                if (line is null)
                {
                    errors.Add("سطر رصيد فارغ في حزمة الإقفال.");
                    continue;
                }
                string code = (line.AccountCode ?? string.Empty).Trim();
                if (code.Length == 0 || string.IsNullOrWhiteSpace(line.AccountName))
                {
                    errors.Add("سطر رصيد بلا كود حساب أو اسم.");
                    continue;
                }
                if (!seenCodes.Add(code))
                    errors.Add($"كود الحساب «{code}» مكرر في أرصدة الإقفال.");
                decimal debit = Plan4PeriodCloseChecklist.Round(line.Debit);
                decimal credit = Plan4PeriodCloseChecklist.Round(line.Credit);
                if (debit < 0m || credit < 0m)
                    errors.Add($"رصيد الحساب «{code}» سالب — يُعرض في جانبه الصحيح.");
                else if (debit > 0m && credit > 0m)
                    errors.Add($"الحساب «{code}» مدين ودائن معًا في سطر واحد.");
                else if (debit == 0m && credit == 0m)
                    errors.Add($"الحساب «{code}» بلا رصيد — لا يدخل الحزمة المجمدة.");
                totalDebit += debit;
                totalCredit += credit;
            }

            if (errors.Count == 0 && totalDebit != totalCredit)
                errors.Add(
                    $"أرصدة الإقفال غير متوازنة: مدين {totalDebit:0.00} مقابل دائن {totalCredit:0.00}.");
            return errors;
        }

        private static Plan4PeriodSnapshot Snapshot(
            Plan4PeriodId period, PeriodRecord record) =>
            new(period, record.Status, record.Packages.Count, record.ReopenCount,
                record.CurrentPackage,
                record.Packages.Count > 0 ? record.Packages[^1] : null,
                record.LastReopenReason, record.LastReopenRequestedBy,
                record.LastReopenApprovedBy);

        private void AddAudit(
            string eventType, Plan4PeriodId period, string actor,
            DateTimeOffset at, string detail, string? approver = null)
        {
            _audit.Add(new Plan4PeriodAuditEvent(
                ++_auditSequence, eventType, period, actor, at, detail, approver));
        }
    }
}
