// حارسا قفل الفترات الفعلي والعكس بدل الحذف (نقطتا Claude 1+2).
// partial جديد حتى لا يتصادم مع مسارات النقاط الأخرى في
// AppDbContext.cs؛ الاستدعاء سطران في مساري الحفظ.
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.AccountingPeriod;

namespace SimpleAccountingAppNew
{
    public partial class AppDbContext
    {
        // ---------- قفل فترة فعلي + منع حذف مالي (1+2) ----------
        // آخر خط دفاع مهما كان مسار الواجهة/الخدمة:
        // - أي إنشاء/تعديل/حذف لكيان مالي مصنّف في
        //   PeriodGuardRegistry تاريخه الأصلي (من القاعدة
        //   نفسها لا OriginalValues، درس حارس الأرشفة) أو
        //   الجديد داخل فترة مقفلة نهائيًا يُرفض والحفظ كله
        //   يتراجع. الإقفال المبدئي: قيود تسوية معتمدة فقط
        //   داخل ApprovedPeriodAdjustmentScope المسبب، ولا
        //   حذف فيه أبدًا. النطاق النظامي لا يتخطى القفل.
        // - لا حذف فيزيائي لحركة مالية مسجلة محمية بالعكس:
        //   الاستثناءان الوحيدان مرآة محاسبية مشتقة
        //   (IsAccountingMirror القائم: استحقاق أتعاب/تكلفة
        //   مشتريات ومراياها في الخزينة، تُعاد توليدها من
        //   أصلها) أو FinancialDeleteExceptionScope مسمى
        //   بسبب لاستثناء نظامي معتمد. حذف الأصل مع مرآته
        //   في حفظ واحد يرفض الحفظ كله بسبب الأصل.
        // - الحركة المعكوسة وصف العكس نفسه لا يُعدَّلان ولا
        //   يُحذفان؛ تصحيح عكس خاطئ حركة جديدة صريحة.
        // - وسم الأصل «معكوس» وحده (حقول العكس فقط) مع صف
        //   مقابل مضاف في الحفظ نفسه مستثنى من قفل الفترة:
        //   أصل في شهر مقفل يُعكس بتاريخ اليوم في فترة
        //   مفتوحة فلا يتغير تقرير الشهر المقفل، وأي تغيير
        //   آخر مع الوسم يُرفض كتعديل عادي داخل القفل.
        // - أحداث الفترة إلحاقية: لا تعديل ولا حذف.
        // غياب جدول الفترات (قاعدة قبل الترحيل) يعامل كل
        // الفترات مفتوحة حتى لا ينهار بدء التشغيل قبل
        // الترحيل؛ بعد الترحيل الجدول موجود دائمًا والفرض
        // كامل. أعمدة العكس نفسها تتطلب الترحيل أصلًا لأي
        // استعلام على جداولها، فلا مسار صامت حوله.
        private void GuardPeriodsAndReversals()
        {
            var entries = PeriodGuardEntries();
            if (entries.Count == 0) return;
            var originalDates = new Dictionary<EntityEntry, DateTime?>();
            foreach (var entry in entries)
            {
                if (entry.State is EntityState.Modified
                    or EntityState.Deleted)
                    originalDates[entry] = OriginalGuardedDate(
                        entry, entry.GetDatabaseValues());
            }
            EnforcePeriodsAndReversals(
                entries, LoadPeriodStates(), originalDates);
        }

        private async Task GuardPeriodsAndReversalsAsync(
            CancellationToken cancellationToken)
        {
            var entries = PeriodGuardEntries();
            if (entries.Count == 0) return;
            var originalDates = new Dictionary<EntityEntry, DateTime?>();
            foreach (var entry in entries)
            {
                if (entry.State is EntityState.Modified
                    or EntityState.Deleted)
                    originalDates[entry] = OriginalGuardedDate(
                        entry,
                        await entry.GetDatabaseValuesAsync(
                            cancellationToken).ConfigureAwait(false));
            }
            EnforcePeriodsAndReversals(
                entries,
                await LoadPeriodStatesAsync(cancellationToken)
                    .ConfigureAwait(false),
                originalDates);
        }

        private List<EntityEntry> PeriodGuardEntries()
            => ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added
                        or EntityState.Modified or EntityState.Deleted)
                .Where(e => PeriodGuardRegistry.IsGuarded(e.Entity)
                    || e.Entity is AccountingPeriod
                    || e.Entity is AccountingPeriodEvent
                    || e.Entity is BalanceOverrunApproval)
                .ToList();

        private static DateTime? OriginalGuardedDate(
            EntityEntry entry, PropertyValues? databaseValues)
        {
            if (databaseValues == null) return null;
            var guarded = PeriodGuardRegistry.For(entry.Entity);
            if (guarded == null) return null;
            return databaseValues.GetValue<DateTime>(
                guarded.DatePropertyName);
        }

        private Dictionary<PeriodKey, AccountingPeriodState>
            LoadPeriodStates()
        {
            var states = new Dictionary<PeriodKey, AccountingPeriodState>();
            try
            {
                foreach (var p in AccountingPeriods
                             .AsNoTracking()
                             .Select(p => new
                                 { p.Year, p.Month, p.Status })
                             .ToList())
                    states[new PeriodKey(p.Year, p.Month)] = p.Status;
            }
            catch (Exception ex) when (IsMissingPeriodTable(ex))
            {
                // قاعدة قبل ترحيل نقطتي 1+2: لا فترات بعد.
            }
            MergePendingPeriodStates(states);
            return states;
        }

        private async Task<Dictionary<PeriodKey, AccountingPeriodState>>
            LoadPeriodStatesAsync(CancellationToken cancellationToken)
        {
            var states = new Dictionary<PeriodKey, AccountingPeriodState>();
            try
            {
                var rows = await AccountingPeriods
                    .AsNoTracking()
                    .Select(p => new { p.Year, p.Month, p.Status })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var p in rows)
                    states[new PeriodKey(p.Year, p.Month)] = p.Status;
            }
            catch (Exception ex) when (IsMissingPeriodTable(ex))
            {
            }
            MergePendingPeriodStates(states);
            return states;
        }

        private static bool IsMissingPeriodTable(Exception ex)
        {
            string message = ex.ToString();
            return message.Contains("AccountingPeriods",
                       StringComparison.Ordinal)
                   && (message.Contains("no such table",
                           StringComparison.OrdinalIgnoreCase)
                       || message.Contains("does not exist",
                           StringComparison.OrdinalIgnoreCase));
        }

        // انتقال فترة معلّق في الحفظ نفسه يسري على الحفظ
        // نفسه: قفل وتعديل داخله معًا يُرفض، وإعادة فتح
        // وتعديل معًا تمر بقواعد الحالة الجديدة.
        private void MergePendingPeriodStates(
            Dictionary<PeriodKey, AccountingPeriodState> states)
        {
            foreach (var entry in ChangeTracker.Entries<AccountingPeriod>())
            {
                if (entry.State is EntityState.Added
                    or EntityState.Modified)
                    states[new PeriodKey(
                        entry.Entity.Year, entry.Entity.Month)]
                        = entry.Entity.Status;
                else if (entry.State == EntityState.Deleted)
                    states.Remove(new PeriodKey(
                        entry.Entity.Year, entry.Entity.Month));
            }
        }

        private void EnforcePeriodsAndReversals(
            List<EntityEntry> entries,
            Dictionary<PeriodKey, AccountingPeriodState> states,
            Dictionary<EntityEntry, DateTime?> originalDates)
        {
            var role = PermissionService.CurrentRole;

            foreach (var entry in entries)
            {
                if (entry.Entity is AccountingPeriodEvent)
                {
                    if (entry.State is EntityState.Modified
                        or EntityState.Deleted)
                        throw new InvalidOperationException(
                            "حدث فترة محاسبية سجل إلحاقي لا يُعدَّل " +
                            "ولا يُحذف؛ سجّل انتقالًا جديدًا بدل " +
                            "تعديل التاريخ. لم يُحفظ أي تغيير.");
                    continue;
                }

                // اعتماد تجاوز الرصيد (نقطة 8) إلحاقي كحدث
                // الفترة: لا تعديل ولا حذف، وإدراجه بجلسة
                // موجودة بصلاحية الاعتماد وحدها.
                if (entry.Entity is BalanceOverrunApproval)
                {
                    if (entry.State is EntityState.Modified
                        or EntityState.Deleted)
                        throw new InvalidOperationException(
                            "اعتماد تجاوز رصيد سجل إلحاقي لا يُعدَّل " +
                            "ولا يُحذف؛ التصحيح حركة واعتماد جديدان. " +
                            "لم يُحفظ أي تغيير.");
                    if (role.HasValue
                        && entry.State == EntityState.Added
                        && !PermissionService.Can(
                            role,
                            AppPermission.ApproveBalanceOverrun))
                        throw new PermissionDeniedException(
                            AppPermission.ApproveBalanceOverrun,
                            PermissionService.DeniedMessage(
                                role,
                                AppPermission.ApproveBalanceOverrun));
                    continue;
                }

                if (entry.Entity is AccountingPeriod)
                {
                    if (role.HasValue
                        && entry.State is EntityState.Added
                            or EntityState.Modified
                        && !PermissionService.Can(
                            role, AppPermission.CloseAccountingPeriod)
                        && !PermissionService.Can(
                            role, AppPermission.ReopenAccountingPeriod))
                        throw new PermissionDeniedException(
                            AppPermission.CloseAccountingPeriod,
                            PermissionService.DeniedMessage(
                                role,
                                AppPermission.CloseAccountingPeriod));
                    continue;
                }

                var guarded = PeriodGuardRegistry.For(entry.Entity)!;
                var reversible = entry.Entity
                    as IReversibleFinancialEntry;

                // صف عكس جديد: سبب إلزامي وصلاحية العكس إن
                // وُجدت جلسة (غيابها مسار داخلي/اختبار كما في
                // حارس الصلاحيات القائم؛ الخدمة تفرض الصلاحية
                // على منفّذها صراحة).
                if (entry.State == EntityState.Added
                    && reversible?.ReversalOfId != null)
                {
                    if (string.IsNullOrWhiteSpace(
                            reversible.ReversalReason))
                        throw new InvalidOperationException(
                            $"عكس {guarded.ArabicName} يتطلب سببًا " +
                            "مكتوبًا يظهر في الكشف. لم يُحفظ أي تغيير.");
                    if (role.HasValue
                        && !PermissionService.Can(
                            role, AppPermission.ReverseFinancialEntry))
                        throw new PermissionDeniedException(
                            AppPermission.ReverseFinancialEntry,
                            PermissionService.DeniedMessage(
                                role,
                                AppPermission.ReverseFinancialEntry));
                }

                // معكوسة/عكس في القاعدة: تجميد كامل. المقارنة
                // بقيم القاعدة حتى لا يفلت كيان منفصل مسح
                // حقول العكس قبل Update().
                if (entry.State is EntityState.Modified
                        or EntityState.Deleted
                    && reversible != null)
                {
                    var db = entry.GetDatabaseValues();
                    if (db != null)
                    {
                        bool wasReversed = db.GetValue<int?>(
                            nameof(IReversibleFinancialEntry
                                .ReversedById)) != null;
                        bool wasReversal = db.GetValue<int?>(
                            nameof(IReversibleFinancialEntry
                                .ReversalOfId)) != null;
                        bool markingReversed = !wasReversed
                            && !wasReversal
                            && entry.State == EntityState.Modified
                            && reversible.ReversedById != null
                            && OnlyReversalFieldsChanged(entry, db)
                            && HasMatchingAddedReversal(entries, entry);
                        if ((wasReversed || wasReversal)
                            && !markingReversed)
                            throw new InvalidOperationException(
                                $"{guarded.ArabicName} " +
                                (wasReversal
                                    ? "هي صف عكس"
                                    : "معكوسة بالفعل")
                                + " — لا تُعدَّل ولا تُحذف؛ " +
                                "التصحيح حركة جديدة صريحة. " +
                                "لم يُحفظ أي تغيير.");
                        if (markingReversed)
                            continue; // وسم فقط: مستثنى من القفل
                    }
                }

                // منع الحذف الفيزيائي (نقطة 2).
                if (entry.State == EntityState.Deleted
                    && guarded.ReversalProtected
                    && !IsAccountingMirror(entry.Entity)
                    && !FinancialDeleteExceptionScope.IsActive)
                    throw new InvalidOperationException(
                        $"لا حذف نهائي لـ{guarded.ArabicName} مسجلة — " +
                        "اعكسها بصف مقابل مرتبط بسبب مكتوب " +
                        "(صلاحية عكس حركة مالية) فيبقى الأصل " +
                        "والعكس ظاهرين في الكشف. لم يُحفظ أي تغيير.");

                // قفل الفترة (نقطة 1): التاريخان معًا.
                var dates = new List<DateTime>();
                if (entry.State is EntityState.Added
                    or EntityState.Modified)
                    dates.Add(guarded.DateOf(entry.Entity));
                if (originalDates.TryGetValue(entry, out var original)
                    && original.HasValue)
                    dates.Add(original.Value);

                foreach (var date in dates)
                {
                    var key = PeriodKey.FromDate(date);
                    if (!states.TryGetValue(key, out var state)
                        || state == AccountingPeriodState.Open)
                        continue;
                    if (state == AccountingPeriodState.SoftClosed
                        && entry.State != EntityState.Deleted
                        && ApprovedPeriodAdjustmentScope.IsActive)
                        continue;
                    throw new InvalidOperationException(
                        $"{guarded.ArabicName} بتاريخ " +
                        $"{date:yyyy-MM-dd} داخل الفترة {key} " +
                        (state == AccountingPeriodState.Closed
                            ? "المقفلة نهائيًا"
                            : "في إقفال مبدئي (قيود تسوية معتمدة فقط)")
                        + " — سجّل في فترة مفتوحة، أو اعكس بتاريخ " +
                        "اليوم، أو اطلب إعادة فتح معتمدة. " +
                        "لم يُحفظ أي تغيير.");
                }
            }
        }

        private static bool OnlyReversalFieldsChanged(
            EntityEntry entry, PropertyValues databaseValues)
        {
            var allowed = new HashSet<string>
            {
                nameof(IReversibleFinancialEntry.ReversedById),
                nameof(IReversibleFinancialEntry.ReversalReason),
                nameof(IReversibleFinancialEntry.ReversedAtUtc),
                nameof(IReversibleFinancialEntry.ReversedByUsername),
                "UpdatedAtUtc",
                "RowVersion"
            };
            foreach (var property in entry.Properties)
            {
                if (allowed.Contains(property.Metadata.Name))
                    continue;
                object? current = property.CurrentValue;
                object? stored = databaseValues[property.Metadata.Name];
                if (!Equals(current, stored))
                    return false;
            }
            return true;
        }

        private bool HasMatchingAddedReversal(
            List<EntityEntry> entries, EntityEntry original)
        {
            var key = original.Metadata.FindPrimaryKey()
                ?.Properties.FirstOrDefault();
            if (key == null) return false;
            object? id = original.CurrentValues[key.Name];
            int originalId = Convert.ToInt32(id);
            if (entries.Any(e =>
                    e.State == EntityState.Added
                    && e.Entity.GetType() == original.Entity.GetType()
                    && e.Entity is IReversibleFinancialEntry r
                    && r.ReversalOfId == originalId))
                return true;
            // صف مقابل حُفظ قبل وسم الأصل داخل معاملة العكس
            // نفسها (خدمة العكس: إدراج المقابل لتوليد مفتاحه
            // ثم وسم الأصل به) — وجوده في القاعدة بنفس
            // الرابط يكفي، والفهرس الفريد يمنع ثانيًا.
            return original.Entity switch
            {
                Transaction => Transactions.AsNoTracking()
                    .Any(t => t.ReversalOfId == originalId),
                TreasuryTransaction => TreasuryTransactions
                    .AsNoTracking()
                    .Any(t => t.ReversalOfId == originalId),
                SupplierPayment => SupplierPayments.AsNoTracking()
                    .Any(t => t.ReversalOfId == originalId),
                OfficeExpense => OfficeExpenses.AsNoTracking()
                    .Any(t => t.ReversalOfId == originalId),
                _ => false
            };
        }
    }
}
