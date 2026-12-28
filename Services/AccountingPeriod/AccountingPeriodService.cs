using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using PeriodEntity = SimpleAccountingAppNew.Models.AccountingPeriod;

namespace SimpleAccountingAppNew.Services.AccountingPeriod
{
    /// <summary>
    /// خدمة قفل/إعادة فتح الفترات الفعلية (نقطة Claude 1)
    /// فوق PeriodClosingLogic النقي القائم: إقفال مبدئي ثم
    /// نهائي مشروط بمطابقة ما قبل القفل وبالسلسلة، وإعادة
    /// فتح بسبب ومعتمِد غير الطالب وبلا فترة لاحقة مقفلة،
    /// وتعود الفترة إلى إقفال مبدئي لا مفتوحة كاملة
    /// (الأأمن ماليًا). كل انتقال حدث إلحاقي في
    /// AccountingPeriodEvents بنفس معاملة الحفظ، وسطر
    /// التدقيق العام يلتقط تغيير الفترة والحدث معًا.
    /// أول قفل في عمر النظام خط أساس: لا يُشترط قفل كل
    /// الشهور السابقة رجعيًا (غياب صف = مفتوحة ولا بذر
    /// رجعي)، لكن ما إن وُجدت فترة سابقة مسجلة غير مقفلة
    /// فالسلسلة ملزمة. الصلاحية: جلسة موجودة بلا
    /// Close/Reopen تُرفض هنا وفي الحارس المركزي؛ غياب
    /// الجلسة (اختبار/تهيئة) يتطلب أسماء فاعلين صريحة
    /// للتدقيق ولا يمر مجهولًا.
    /// </summary>
    public sealed class AccountingPeriodService
    {
        private readonly AppDbContext _context;

        public AccountingPeriodService(AppDbContext context)
            => _context = context;

        public AccountingPeriodState GetState(PeriodKey period)
            => _context.AccountingPeriods.AsNoTracking()
                .Where(p => p.Year == period.Year
                    && p.Month == period.Month)
                .Select(p => (AccountingPeriodState?)p.Status)
                .FirstOrDefault() ?? AccountingPeriodState.Open;

        public IReadOnlyList<PeriodEntity> List()
            => _context.AccountingPeriods.AsNoTracking()
                .OrderByDescending(p => p.Year)
                .ThenByDescending(p => p.Month)
                .ToList();

        /// <summary>إقفال مبدئي: مفتوحة ← مبدئي، أو مبدئي ← مفتوحة بإعادة فتح مبدئي صريحة.</summary>
        public PeriodEntity SoftClose(
            PeriodKey period, string actor, string? reason = null)
        {
            RequirePermission(AppPermission.CloseAccountingPeriod);
            RequireActor(actor);
            var row = GetOrCreate(period);
            if (row.Status != AccountingPeriodState.Open)
            {
                DetachIfNew(row);
                throw new InvalidOperationException(
                    $"الفترة {period} ليست مفتوحة " +
                    $"({row.Status}) — الإقفال المبدئي من المفتوحة فقط.");
            }
            Transition(row, AccountingPeriodState.SoftClosed,
                actor, approvedBy: null, reason);
            _context.SaveChanges();
            return row;
        }

        /// <summary>
        /// إقفال نهائي من المبدئي فقط، مشروط بنجاح مطابقة ما
        /// قبل القفل (يمرّرها المستدعي من
        /// PreCloseReconciliationLogic) وبالسلسلة.
        /// </summary>
        public PeriodEntity Close(
            PeriodKey period, string actor,
            bool reconciliationCanClose,
            int reconciliationBlockers = 0,
            string? reason = null)
        {
            RequirePermission(AppPermission.CloseAccountingPeriod);
            RequireActor(actor);
            var row = GetOrCreate(period);
            var previous = PreviousState(period);
            var decision = PeriodClosingLogic.EvaluateClose(
                period, row.Status, previous,
                reconciliationCanClose, reconciliationBlockers);
            if (!decision.Allowed)
            {
                DetachIfNew(row);
                throw new InvalidOperationException(
                    string.Join(" ", decision.Reasons));
            }
            row.ClosedAtUtc = DateTime.UtcNow;
            row.ClosedByUsername = actor.Trim();
            Transition(row, AccountingPeriodState.Closed,
                actor, approvedBy: null, reason);
            _context.SaveChanges();
            return row;
        }

        /// <summary>
        /// إعادة فتح مقفلة (مبدئيًا أو نهائيًا) إلى إقفال
        /// مبدئي: سبب مكتوب، معتمِد غير الطالب، ولا فترة
        /// لاحقة مقفلة نهائيًا.
        /// </summary>
        public PeriodEntity Reopen(
            PeriodKey period, string requestedBy,
            string approvedBy, string reason)
        {
            RequirePermission(AppPermission.ReopenAccountingPeriod);
            var row = _context.AccountingPeriods
                .FirstOrDefault(p => p.Year == period.Year
                    && p.Month == period.Month)
                ?? throw new InvalidOperationException(
                    $"الفترة {period} مفتوحة بالفعل (لا صف قفل لها).");
            bool laterClosed = _context.AccountingPeriods
                .AsNoTracking()
                .Any(p => p.Status == AccountingPeriodState.Closed
                    && (p.Year > period.Year
                        || (p.Year == period.Year
                            && p.Month > period.Month)));
            var decision = PeriodClosingLogic.EvaluateReopen(
                period, row.Status, laterClosed,
                reason, requestedBy, approvedBy);
            if (!decision.Allowed)
                throw new InvalidOperationException(
                    string.Join(" ", decision.Reasons));
            row.ReopenCount++;
            row.LastReopenReason = reason.Trim();
            row.ClosedAtUtc = null;
            row.ClosedByUsername = null;
            Transition(row, AccountingPeriodState.SoftClosed,
                requestedBy, approvedBy, reason);
            _context.SaveChanges();
            return row;
        }

        private PeriodEntity GetOrCreate(PeriodKey period)
        {
            if (!period.IsValid)
                throw new InvalidOperationException(
                    $"الفترة {period} غير صالحة.");
            var row = _context.AccountingPeriods
                .FirstOrDefault(p => p.Year == period.Year
                    && p.Month == period.Month);
            if (row == null)
            {
                row = new PeriodEntity
                {
                    Year = period.Year,
                    Month = period.Month,
                    Status = AccountingPeriodState.Open
                };
                _context.AccountingPeriods.Add(row);
            }
            return row;
        }

        // حالة الشهر السابق: مقفلة/غيرها إن له صف، وnull
        // (أول فترة) إن لم توجد أي فترة مسجلة أقدم منه —
        // خط الأساس الأول لا يجمّد التاريخ كله رجعيًا.
        private AccountingPeriodState? PreviousState(PeriodKey period)
        {
            var previous = period.Previous;
            var state = _context.AccountingPeriods.AsNoTracking()
                .Where(p => p.Year == previous.Year
                    && p.Month == previous.Month)
                .Select(p => (AccountingPeriodState?)p.Status)
                .FirstOrDefault();
            if (state.HasValue) return state;
            bool anyEarlier = _context.AccountingPeriods
                .AsNoTracking()
                .Any(p => p.Year < period.Year
                    || (p.Year == period.Year
                        && p.Month < period.Month));
            return anyEarlier
                ? AccountingPeriodState.Open
                : null;
        }

        private void Transition(
            PeriodEntity row, AccountingPeriodState to,
            string requestedBy, string? approvedBy, string? reason)
        {
            var from = row.Status;
            row.Status = to;
            row.RowVersion++;
            row.UpdatedAtUtc = DateTime.UtcNow;
            // حدث إلحاقي بنفس الحفظ؛ PeriodId يُملأ بعد
            // توليد مفتاح فترة جديدة عبر علاقة التنقل الضمنية
            // غير المتاحة (رابط رقمي) — لذا فترة جديدة تُحفظ
            // أولًا داخل معاملة واحدة صريحة.
            if (row.Id == 0)
            {
                using var tx = _context.Database.IsRelational()
                    && _context.Database.CurrentTransaction == null
                    ? _context.Database.BeginTransaction()
                    : null;
                _context.SaveChanges();
                AddEvent(row, from, to, requestedBy, approvedBy, reason);
                _context.SaveChanges();
                tx?.Commit();
                return;
            }
            AddEvent(row, from, to, requestedBy, approvedBy, reason);
        }

        private void AddEvent(
            PeriodEntity row, AccountingPeriodState from,
            AccountingPeriodState to, string requestedBy,
            string? approvedBy, string? reason)
            => _context.AccountingPeriodEvents.Add(
                new AccountingPeriodEvent
                {
                    PeriodId = row.Id,
                    FromStatus = from,
                    ToStatus = to,
                    Reason = string.IsNullOrWhiteSpace(reason)
                        ? null : reason.Trim(),
                    RequestedBy = requestedBy.Trim(),
                    ApprovedBy = string.IsNullOrWhiteSpace(approvedBy)
                        ? null : approvedBy.Trim(),
                    OccurredAtUtc = DateTime.UtcNow,
                    CorrelationId = Guid.NewGuid().ToString()
                });

        private void DetachIfNew(PeriodEntity row)
        {
            if (_context.Entry(row).State == EntityState.Added)
                _context.Entry(row).State = EntityState.Detached;
        }

        private static void RequireActor(string actor)
        {
            if (string.IsNullOrWhiteSpace(actor))
                throw new InvalidOperationException(
                    "انتقال فترة محاسبية يتطلب فاعلًا معروفًا للتدقيق.");
        }

        private static void RequirePermission(AppPermission permission)
        {
            if (PermissionService.CurrentRole.HasValue)
                PermissionService.RequireCurrentUser(permission);
        }
    }
}
