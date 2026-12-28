using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>حقل واحد اختلفت قيمته المحاولة عن القاعدة.</summary>
    public sealed record ConcurrencyFieldConflict(
        string FieldArabic,
        string AttemptedValue,
        string DatabaseValue);

    /// <summary>
    /// تعارض تزامن على سجل واحد: من حاول ماذا، وهل حُذف
    /// السجل من القاعدة أصلًا، والحقول المختلفة قيمتك
    /// مقابل الحالية. Entity مرجع الكائن نفسه حتى تستطيع
    /// الواجهة إعادة تحميله بقيم القاعدة عند اختيار
    /// «إعادة تحميل ومراجعة».
    /// </summary>
    public sealed record ConcurrencyConflictDetail(
        string EntityArabic,
        string TableName,
        string KeyDisplay,
        bool AttemptedDelete,
        bool DeletedInDatabase,
        IReadOnlyList<ConcurrencyFieldConflict> Fields,
        object Entity);

    /// <summary>
    /// رفض حفظ متزامن برسالة عربية واضحة بدل
    /// DbUpdateConcurrencyException الخام: آخر حفظ لا
    /// يمسح حفظًا سابقًا صامتًا، ولا يوجد تجاوز قسري —
    /// الخياران إعادة التحميل والمراجعة أو الإلغاء.
    /// </summary>
    public sealed class FinancialConcurrencyConflictException
        : Exception
    {
        public FinancialConcurrencyConflictException(
            IReadOnlyList<ConcurrencyConflictDetail> conflicts,
            Exception inner)
            : base(
                ConcurrencyConflictPresenter
                    .BuildArabicMessage(conflicts),
                inner)
        {
            Conflicts = conflicts;
        }

        public IReadOnlyList<ConcurrencyConflictDetail> Conflicts
        { get; }
    }

    /// <summary>
    /// نقطة Claude 4: معالج تعارض موحد لمسارات الحفظ
    /// المالية. يُستدعى بدل SaveChanges مباشرة:
    /// ConcurrencyConflictPresenter.SaveChangesOrThrowArabic(ctx)
    ///
    /// لماذا الالتقاط قبل الحفظ: AppDbContext ينظّف
    /// المتعقّب بعد فشل الكتابة (DiscardPendingChanges)
    /// فيستعيد الكائن قيمه الأصلية وتضيع القيم المحاولة؛
    /// بلا لقطة قبلية لا يمكن عرض «قيمتك مقابل الحالية».
    /// قيم القاعدة تُقرأ بعد الرفض بـGetDatabaseValues،
    /// وغيابها يعني أن السجل حُذف من جهاز آخر.
    /// </summary>
    public static class ConcurrencyConflictPresenter
    {
        private sealed class AttemptSnapshot
        {
            public bool AttemptedDelete;
            public Dictionary<string, object?> Values = new();
        }

        public static int SaveChangesOrThrowArabic(
            AppDbContext context)
        {
            var attempts = CaptureAttempts(context);
            try
            {
                return context.SaveChanges();
            }
            catch (DbUpdateConcurrencyException ex)
            {
                var conflicts = ex.Entries
                    .Select(entry => Describe(
                        entry, attempts,
                        entry.GetDatabaseValues()))
                    .ToList();
                throw new FinancialConcurrencyConflictException(
                    conflicts, ex);
            }
        }

        public static async Task<int>
            SaveChangesOrThrowArabicAsync(
                AppDbContext context,
                CancellationToken cancellationToken = default)
        {
            var attempts = CaptureAttempts(context);
            try
            {
                return await context
                    .SaveChangesAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                var conflicts =
                    new List<ConcurrencyConflictDetail>();
                foreach (var entry in ex.Entries)
                {
                    var databaseValues = await entry
                        .GetDatabaseValuesAsync(cancellationToken)
                        .ConfigureAwait(false);
                    conflicts.Add(Describe(
                        entry, attempts, databaseValues));
                }
                throw new FinancialConcurrencyConflictException(
                    conflicts, ex);
            }
        }

        /// <summary>
        /// خيار «إعادة تحميل ومراجعة»: الكائن يأخذ قيم
        /// القاعدة الحالية وتوكنها الجديد فيمكن التعديل
        /// فوقها. إن كان السجل محذوفًا من القاعدة يفصل
        /// EF الكائن (Detached) ولا يُبعث من جديد.
        /// </summary>
        public static async Task ReloadAsync(
            AppDbContext context,
            ConcurrencyConflictDetail conflict,
            CancellationToken cancellationToken = default)
        {
            await context.Entry(conflict.Entity)
                .ReloadAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        public static string BuildArabicMessage(
            IReadOnlyList<ConcurrencyConflictDetail> conflicts)
        {
            var lines = new List<string>
            {
                "لم يُحفظ تعديلك: السجل تغيّر على جهاز آخر " +
                "بعد ما فتحته، وحفظك فوقه كان هيمسح تعديله. " +
                "لم يتغير شيء في القاعدة من محاولتك."
            };
            foreach (var conflict in conflicts)
            {
                string head =
                    $"• {conflict.EntityArabic} " +
                    $"رقم {conflict.KeyDisplay}";
                if (conflict.DeletedInDatabase)
                {
                    lines.Add(head +
                        ": حُذف من القاعدة على جهاز آخر، " +
                        "فلا يمكن تعديله أو حذفه من نسختك.");
                    continue;
                }
                if (conflict.AttemptedDelete)
                    lines.Add(head +
                        ": حاولت حذفه لكنه تغيّر بعد فتحه، " +
                        "فلم يُحذف.");
                else
                    lines.Add(head + ":");
                foreach (var field in conflict.Fields)
                    lines.Add(
                        $"    {field.FieldArabic}: قيمتك " +
                        $"{field.AttemptedValue} مقابل " +
                        $"الحالية في القاعدة " +
                        $"{field.DatabaseValue}");
            }
            lines.Add(
                "أعد تحميل السجل وراجع القيم الحالية ثم " +
                "عدّل من جديد، أو ألغِ التعديل. " +
                "لا يوجد حفظ قسري فوق تعديل غيرك.");
            return string.Join(Environment.NewLine, lines);
        }

        private static Dictionary<object, AttemptSnapshot>
            CaptureAttempts(AppDbContext context)
        {
            context.ChangeTracker.DetectChanges();
            var attempts = new Dictionary<object, AttemptSnapshot>(
                ReferenceEqualityComparer.Instance);
            foreach (var entry in context.ChangeTracker.Entries())
            {
                if (entry.State is not (EntityState.Modified
                        or EntityState.Deleted))
                    continue;
                if (!entry.Properties.Any(p =>
                        p.Metadata.IsConcurrencyToken
                        && p.Metadata.Name == "RowVersion"))
                    continue;
                var snapshot = new AttemptSnapshot
                {
                    AttemptedDelete =
                        entry.State == EntityState.Deleted
                };
                foreach (var property in entry.Properties)
                {
                    if (IsTechnical(property.Metadata.Name)
                        || property.CurrentValue is byte[])
                        continue;
                    snapshot.Values[property.Metadata.Name] =
                        property.CurrentValue;
                }
                attempts[entry.Entity] = snapshot;
            }
            return attempts;
        }

        private static ConcurrencyConflictDetail Describe(
            EntityEntry entry,
            Dictionary<object, AttemptSnapshot> attempts,
            PropertyValues? databaseValues)
        {
            attempts.TryGetValue(entry.Entity, out var attempt);
            var fields = new List<ConcurrencyFieldConflict>();
            if (databaseValues != null && attempt != null)
            {
                foreach (var pair in attempt.Values)
                {
                    object? databaseValue =
                        databaseValues[pair.Key];
                    if (Equals(pair.Value, databaseValue))
                        continue;
                    fields.Add(new ConcurrencyFieldConflict(
                        FieldArabic(pair.Key),
                        Format(pair.Value),
                        Format(databaseValue)));
                }
            }
            string key = string.Join("، ", entry.Properties
                .Where(p => p.Metadata.IsPrimaryKey())
                .Select(p => Format(p.CurrentValue)));
            return new ConcurrencyConflictDetail(
                EntityArabic(entry.Entity),
                entry.Metadata.GetTableName()
                    ?? entry.Entity.GetType().Name,
                key,
                attempt?.AttemptedDelete ?? false,
                databaseValues == null,
                fields,
                entry.Entity);
        }

        private static bool IsTechnical(string propertyName) =>
            propertyName is "RowVersion" or "SyncId"
                or "UpdatedAtUtc";

        private static string EntityArabic(object entity) =>
            entity switch
            {
                Transaction => "حركة عميل",
                TreasuryTransaction => "حركة خزينة",
                SupplierPayment => "دفعة مورد",
                OfficeExpense => "مصروف مكتب",
                PurchaseInvoice => "فاتورة مشتريات",
                _ => entity.GetType().Name
            };

        private static string FieldArabic(string propertyName) =>
            propertyName switch
            {
                "Amount" => "المبلغ",
                "TotalAmount" => "إجمالي الفاتورة",
                "Date" => "التاريخ",
                "PaymentDate" => "تاريخ الدفع",
                "InvoiceDate" => "تاريخ الفاتورة",
                "FromAccount" => "من حساب",
                "ToAccount" => "إلى حساب",
                "Item" => "البند",
                "Type" => "النوع",
                "Description" => "الوصف",
                "Category" => "الفئة",
                "PaymentMethod" => "طريقة الدفع",
                "InvoiceNumber" => "رقم الفاتورة",
                "TransactionNumber" => "رقم العملية",
                "PaymentCode" => "كود الحركة",
                "OfficeFeeAmount" => "أتعاب المكتب",
                "OfficeFeePercentage" => "نسبة أتعاب المكتب",
                "IsPaid" => "مدفوعة",
                "IsArchived" => "مؤرشفة",
                "Receiver" => "المستلم",
                "ExpenseType" => "نوع المصروف",
                "Notes" => "ملاحظات",
                "ClientId" or "CustomerId" => "العميل (رقم)",
                "SupplierOrContractorId" => "المورد (رقم)",
                "EmployeeId" => "الموظف (رقم)",
                _ => propertyName
            };

        private static string Format(object? value) => value switch
        {
            null => "—",
            bool flag => flag ? "نعم" : "لا",
            decimal amount => amount.ToString(
                "0.00", CultureInfo.InvariantCulture),
            DateTime date => date.ToString(
                "yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => Convert.ToString(
                    value, CultureInfo.InvariantCulture)
                ?? "—"
        };
    }
}
