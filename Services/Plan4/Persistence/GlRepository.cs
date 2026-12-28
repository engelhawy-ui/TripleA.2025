using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.PeriodClose;

namespace SimpleAccountingAppNew.Services.Plan4.Persistence
{
    /// <summary>
    /// خطة 4 — موجة 3: مستودع حفظ/قراءة GL (شجرة/قيود/أسطر/
    /// فترات) عبر DbContext عام يمرّره المستدعي مصنعًا، فلا
    /// اعتماد على AppDbContext ولا لمس له ولا Migration هنا.
    /// شرط العمل الوحيد أن يكون نموذج السياق قد استدعى
    /// ConfigurePlan4GlEntities في OnModelCreating؛ ربط ذلك
    /// بـ AppDbContext وترحيل الجداول خطوة لاحقة منفصلة.
    ///
    /// كل عملية تفتح سياقًا من المصنع وتغلقه، وكل استعلام
    /// مفتاحه CompanyId أولًا فلا تتسرب شركة لأخرى. القواعد
    /// عبر الصفوف التي لا يعبر عنها المخطط تُفرض هنا:
    /// - الشجرة تُحفظ Upsert بالكود داخل الشركة ولا يُحذف حساب
    ///   غاب عن شجرة جديدة (له تاريخ مالي محتمل)؛ تغيير الكود
    ///   حساب جديد لا إعادة تسمية.
    /// - المسودة وحدها قابلة للتعديل والحذف؛ المرحّل نهائي،
    ///   وإعادة حفظه بنفس المحتوى تمامًا عملية بلا أثر (إعادة
    ///   محاولة آمنة)، والانتقال الوحيد المسموح بعده إلى
    ///   «معكوس» بنفس المحتوى وبرابط عكسه القائم.
    /// - غير المسودة لا يُحفظ إلا صالحًا بتحقق النطاق الكامل
    ///   (توازن، أبعاد، رقابي، جانب واحد)؛ المسودة يجوز أن
    ///   تكون ناقصة لكن أسطرها بجانب واحد وحسابات موجودة.
    /// - لا ترحيل جديد في فترة مقفلة (بتاريخ القيد)؛ المسودة
    ///   يجوز حفظها فيها ولا تُرحَّل حتى تُعاد فتحها.
    /// - روابط العكس متسقة قسرًا (موجة 51/52): العكسي
    ///   مرحّل فقط، مرآة أسطر أصله تمامًا، بتاريخ لا يسبقه
    ///   وسبب مصرّح، وأصله غير عكسي وغير معكوس بغيره؛
    ///   و«معكوس» لا يُحفظ بلا عكس مرتبط به من الجهتين،
    ///   وغير العكسي لا يحمل روابط عكس، والمسودة بلا روابط.
    /// - إعادة فتح فترة مقفلة بلا سبب وطالب ≠ معتمد مرفوضة،
    ///   وعدادات الإقفال/إعادة الفتح لا تنقص أبدًا.
    /// - مفتاح عدم التكرار: إعادة الحفظ بنفس المفتاح ترجع
    ///   القيد القائم ولا تنشئ ثانيًا ولو اختلف الرقم.
    /// الكيانات المرجعة لقطات منفصلة للقراءة؛ لا تُعاد ربطها
    /// بسياق آخر.
    /// </summary>
    public sealed class GlRepository
    {
        private readonly Func<DbContext> _contextFactory;
        private readonly Func<DateTime> _utcNow;

        public GlRepository(
            Func<DbContext> contextFactory,
            Func<DateTime>? utcNow = null)
        {
            _contextFactory = contextFactory
                ?? throw new ArgumentNullException(nameof(contextFactory));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        // ---------- شجرة الحسابات ----------

        /// <summary>
        /// حفظ شجرة كاملة Upsert بالكود داخل الشركة، والأب
        /// يُربط في مرحلة ثانية بعد توليد المفاتيح، داخل معاملة
        /// واحدة إن كان المزوّد علائقيًا. يرجع عدد حسابات الشجرة.
        /// </summary>
        public async Task<int> SaveChartAsync(
            long companyId, GlChartOfAccounts chart,
            CancellationToken cancellationToken = default)
        {
            RequireCompany(companyId);
            if (chart is null)
                throw new ArgumentNullException(nameof(chart));

            using var context = NewContext();
            var existing = await context.Set<GlAccountEntity>()
                .Where(a => a.CompanyId == companyId)
                .ToListAsync(cancellationToken);
            var byCode = existing.ToDictionary(
                a => a.Code, StringComparer.Ordinal);
            var chartCodes = new HashSet<string>(
                chart.Accounts.Select(a => a.Code), StringComparer.Ordinal);

            // حساب محفوظ خارج الشجرة الجديدة لا يُحذف، لكن لا
            // يجوز أن يصير أبوه ورقة قابلة للترحيل وهو تحته.
            var byId = existing.ToDictionary(a => a.Id);
            foreach (var orphan in existing.Where(
                         a => !chartCodes.Contains(a.Code) &&
                              a.ParentId is not null))
            {
                if (byId.TryGetValue(orphan.ParentId!.Value, out var parent) &&
                    chart.Find(parent.Code) is { IsPostable: true })
                    throw new InvalidOperationException(
                        $"الحساب المحفوظ {orphan.Code} تحت {parent.Code} " +
                        "الذي صار قابلًا للترحيل في الشجرة الجديدة؛ " +
                        "الترحيل على الورقة فقط.");
            }

            await using var transaction = context.Database.IsRelational()
                ? await context.Database.BeginTransactionAsync(
                    cancellationToken)
                : null;

            var now = _utcNow();
            foreach (var account in chart.Accounts)
            {
                if (!byCode.TryGetValue(account.Code, out var entity))
                {
                    entity = new GlAccountEntity
                    {
                        CompanyId = companyId,
                        Code = account.Code,
                        CreatedAtUtc = now
                    };
                    context.Set<GlAccountEntity>().Add(entity);
                    byCode[account.Code] = entity;
                }
                else
                {
                    entity.RowVersion++;
                }

                entity.NameAr = account.NameAr;
                entity.AccountType =
                    (Plan4GlAccountType)(int)account.Type;
                entity.IsPostable = account.IsPostable;
                entity.IsContra = account.IsContra;
                entity.IsActive = account.IsActive;
                entity.IsControl = account.IsControl;
                entity.ControlModule =
                    (Plan4GlSubledgerModule)(int)account.ControlModule;
                entity.RequiredDimensions =
                    (Plan4GlDimensionRequirement)
                    (int)account.RequiredDimensions;
                entity.UpdatedAtUtc = now;
            }

            await context.SaveChangesAsync(cancellationToken);

            foreach (var account in chart.Accounts)
                byCode[account.Code].ParentId = account.ParentCode is null
                    ? null
                    : byCode[account.ParentCode].Id;

            await context.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
                await transaction.CommitAsync(cancellationToken);
            return chart.Accounts.Count;
        }

        /// <summary>
        /// قراءة شجرة الشركة وإعادة بنائها بنطاق GL؛ null إن لم
        /// يُحفظ أي حساب، وخطأ صريح إن كانت المحفوظة غير صالحة
        /// (لا إصلاح صامت لبيانات مالية).
        /// </summary>
        public async Task<GlChartOfAccounts?> LoadChartAsync(
            long companyId, CancellationToken cancellationToken = default)
        {
            RequireCompany(companyId);
            using var context = NewContext();
            var entities = await LoadAccountsAsync(
                context, companyId, tracking: false, cancellationToken);
            return entities.Count == 0
                ? null
                : BuildChart(entities);
        }

        // ---------- القيود والأسطر ----------

        /// <summary>
        /// حفظ قيد بأسطره: إنشاء، أو تعديل مسودة، أو ترحيلها،
        /// أو إثبات عكس مرحّل، أو إعادة حفظ مطابقة بلا أثر.
        /// الحسابات يجب أن تكون محفوظة قبل القيد (الشجرة أولًا).
        /// </summary>
        public async Task<GlJournalEntryEntity> SaveEntryAsync(
            long companyId, GlJournalEntry entry,
            string? idempotencyKey = null,
            string? createdByRef = null,
            CancellationToken cancellationToken = default)
        {
            RequireCompany(companyId);
            if (entry is null)
                throw new ArgumentNullException(nameof(entry));
            if (string.IsNullOrWhiteSpace(entry.Id))
                throw new ArgumentException(
                    "القيد بلا رقم.", nameof(entry));
            var key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? null
                : idempotencyKey.Trim();
            // حدود أعمدة الحفظ معلنة قبل الكتابة (موجة 5):
            // تجاوزها خطأ صريح لا قصّ يصادم مستندين على مفتاح.
            if (entry.Id.Trim().Length > 64)
                throw new ArgumentException(
                    "رقم القيد أطول من 64 حرفًا.", nameof(entry));
            if (key is { Length: > 128 })
                throw new ArgumentException(
                    "مفتاح عدم التكرار أطول من 128 حرفًا.",
                    nameof(idempotencyKey));
            if (entry.SourceDocumentRef is { Length: > 128 })
                throw new ArgumentException(
                    "مرجع مستند المصدر أطول من 128 حرفًا.",
                    nameof(entry));

            using var context = NewContext();
            var entries = context.Set<GlJournalEntryEntity>();

            if (key is not null)
            {
                var byKey = await EntryQuery(entries)
                    .FirstOrDefaultAsync(
                        e => e.CompanyId == companyId &&
                             e.IdempotencyKey == key,
                        cancellationToken);
                // نفس المفتاح لقيد آخر (موجة 5): إعادة محاولة
                // بمحتوى مطابق ترجع الأصل، أما محتوى مختلف
                // خلف المفتاح نفسه فتعارض معلن لا إخفاء صامت
                // لمستند مختلف.
                if (byKey is not null &&
                    byKey.EntryNumber != entry.Id)
                {
                    if ((int)byKey.Status == (int)entry.Status &&
                        SameContent(byKey, entry,
                            ignoreReversed: false))
                        return Snapshot(byKey);
                    throw new InvalidOperationException(
                        $"مفتاح عدم التكرار مستخدم لقيد آخر " +
                        $"({byKey.EntryNumber}) بمحتوى مختلف؛ " +
                        $"لا يُحفظ {entry.Id} خلفه.");
                }
            }

            var accounts = await LoadAccountsAsync(
                context, companyId, tracking: true, cancellationToken);
            var accountByCode = accounts.ToDictionary(
                a => a.Code, StringComparer.Ordinal);
            var unknown = entry.Lines
                .Select(l => l.AccountCode)
                .Where(c => !accountByCode.ContainsKey(c))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (unknown.Count > 0)
                throw new InvalidOperationException(
                    "حسابات غير محفوظة في شجرة الشركة: " +
                    string.Join("، ", unknown) +
                    ". احفظ الشجرة قبل القيد.");

            if (entry.Status != GlEntryStatus.Draft)
            {
                var errors = entry.Validate(BuildChart(accounts));
                if (errors.Count > 0)
                    throw new InvalidOperationException(
                        "قيد غير مسودة لا يُحفظ إلا صالحًا: " +
                        string.Join("؛ ", errors));
            }
            else
            {
                foreach (var line in entry.Lines)
                {
                    var oneSide =
                        (line.Debit > 0m && line.Credit == 0m) ||
                        (line.Credit > 0m && line.Debit == 0m);
                    if (!oneSide ||
                        decimal.Round(line.Debit, 2) != line.Debit ||
                        decimal.Round(line.Credit, 2) != line.Credit)
                        throw new ArgumentException(
                            $"سطر الحساب {line.AccountCode} في المسودة " +
                            $"{entry.Id} يجب أن يكون بجانب واحد موجب " +
                            "وبمنزلتين عشريتين كحد أقصى.",
                            nameof(entry));
                }
            }

            var existing = await EntryQuery(entries)
                .FirstOrDefaultAsync(
                    e => e.CompanyId == companyId &&
                         e.EntryNumber == entry.Id,
                    cancellationToken);

            var reversalOf = await ResolveEntryAsync(
                entries, companyId, entry.ReversalOfEntryId,
                "الأصلي الذي يعكسه القيد", cancellationToken);
            var reversedBy = await ResolveEntryAsync(
                entries, companyId, entry.ReversedByEntryId,
                "العكسي الذي ألغى القيد", cancellationToken);

            if (reversalOf is not null &&
                reversalOf.Status == Plan4GlEntryStatus.Draft)
                throw new InvalidOperationException(
                    $"القيد الأصلي {reversalOf.EntryNumber} مسودة؛ " +
                    "لا عكس إلا لمرحّل.");
            if (reversedBy is not null && existing is not null &&
                reversedBy.ReversalOfEntryId != existing.Id)
                throw new InvalidOperationException(
                    $"القيد العكسي {reversedBy.EntryNumber} لا يشير " +
                    $"إلى القيد {entry.Id} أصلًا له؛ الرابطان يجب " +
                    "أن يتطابقا من الجهتين.");

            GuardReversalLinks(entry, existing, reversalOf, reversedBy);

            if (existing is not null)
            {
                if (existing.Status == Plan4GlEntryStatus.Posted &&
                    entry.Status == GlEntryStatus.Posted &&
                    SameContent(existing, entry, ignoreReversed: false))
                    return Snapshot(existing);
                if (existing.Status == Plan4GlEntryStatus.Reversed &&
                    entry.Status == GlEntryStatus.Reversed &&
                    SameContent(existing, entry, ignoreReversed: false))
                    return Snapshot(existing);
                var postingToReversed =
                    existing.Status == Plan4GlEntryStatus.Posted &&
                    entry.Status == GlEntryStatus.Reversed &&
                    SameContent(existing, entry, ignoreReversed: true);
                if (existing.Status != Plan4GlEntryStatus.Draft &&
                    !postingToReversed)
                    throw new InvalidOperationException(
                        $"القيد {entry.Id} مرحّل نهائي لا يُعدَّل؛ " +
                        "تصحيحه قيد عكسي مرتبط به.");
            }

            var isNewPosting = existing is null
                ? entry.Status != GlEntryStatus.Draft
                : existing.Status == Plan4GlEntryStatus.Draft &&
                  entry.Status != GlEntryStatus.Draft;
            if (isNewPosting)
            {
                var period = await context.Set<GlPeriodEntity>()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        p => p.CompanyId == companyId &&
                             p.Year == entry.Date.Year &&
                             p.Month == entry.Date.Month,
                        cancellationToken);
                if (period?.Status == Plan4GlPeriodStatus.Closed)
                    throw new InvalidOperationException(
                        $"الفترة {entry.Date.Year:0000}-" +
                        $"{entry.Date.Month:00} مقفلة؛ لا ترحيل فيها " +
                        $"للقيد {entry.Id}.");
            }

            if (existing is not null && key is not null &&
                existing.IdempotencyKey is not null &&
                existing.IdempotencyKey != key)
                throw new InvalidOperationException(
                    $"القيد {entry.Id} محفوظ بمفتاح عدم تكرار آخر.");

            // يُلتقط قبل تعديل الحالة: existing وentity كائن واحد.
            var replaceLines = existing is null ||
                existing.Status == Plan4GlEntryStatus.Draft;

            var now = _utcNow();
            var entity = existing ?? new GlJournalEntryEntity
            {
                CompanyId = companyId,
                EntryNumber = entry.Id,
                CreatedAtUtc = now,
                CreatedByRef = createdByRef
            };
            if (existing is null)
                entries.Add(entity);
            else
                entity.RowVersion++;

            entity.EntryDate = entry.Date;
            entity.Description = entry.Description;
            entity.Source = (Plan4GlEntrySource)(int)entry.Source;
            entity.SourceModule =
                (Plan4GlSubledgerModule)(int)entry.SourceModule;
            entity.SourceDocumentRef = entry.SourceDocumentRef;
            entity.Status = (Plan4GlEntryStatus)(int)entry.Status;
            entity.ReversalOfEntry = reversalOf;
            entity.ReversalOfEntryId = reversalOf?.Id;
            entity.ReversedByEntry = reversedBy;
            entity.ReversedByEntryId = reversedBy?.Id;
            entity.ReversalReason = entry.ReversalReason;
            entity.IdempotencyKey ??= key;
            if (entry.Status != GlEntryStatus.Draft)
                entity.PostedAtUtc ??= now;
            entity.UpdatedAtUtc = now;

            // الأسطر تُستبدل في الإنشاء والمسودة فقط؛ انتقال
            // مرحّل إلى معكوس يمس الحالة والرابط وحدهما.
            if (replaceLines)
            {
                foreach (var old in entity.Lines.ToList())
                    context.Set<GlJournalLineEntity>().Remove(old);
                entity.Lines.Clear();

                var lineNumber = 0;
                foreach (var line in entry.Lines)
                {
                    var dims = line.EffectiveDimensions;
                    entity.Lines.Add(new GlJournalLineEntity
                    {
                        Entry = entity,
                        LineNumber = ++lineNumber,
                        AccountId = accountByCode[line.AccountCode].Id,
                        Account = accountByCode[line.AccountCode],
                        Debit = line.Debit,
                        Credit = line.Credit,
                        ProjectRef = Clean(dims.ProjectRef),
                        ClientRef = Clean(dims.ClientRef),
                        SupplierRef = Clean(dims.SupplierRef),
                        EmployeeRef = Clean(dims.EmployeeRef),
                        CostCenterRef = Clean(dims.CostCenterRef),
                        ContractRef = Clean(dims.ContractRef),
                        PartnerRef = Clean(dims.PartnerRef),
                        AssociationRef = Clean(dims.AssociationRef),
                        FundRef = Clean(dims.FundRef),
                        Memo = line.Memo
                    });
                }
            }

            await context.SaveChangesAsync(cancellationToken);
            return Snapshot(entity);
        }

        /// <summary>قراءة قيد برقمه داخل الشركة كنطاق GL، أو null.</summary>
        public async Task<GlJournalEntry?> LoadEntryAsync(
            long companyId, string entryNumber,
            CancellationToken cancellationToken = default)
        {
            RequireCompany(companyId);
            if (string.IsNullOrWhiteSpace(entryNumber))
                throw new ArgumentException(
                    "رقم القيد فارغ.", nameof(entryNumber));

            using var context = NewContext();
            var entity = await EntryQuery(
                    context.Set<GlJournalEntryEntity>().AsNoTracking())
                .FirstOrDefaultAsync(
                    e => e.CompanyId == companyId &&
                         e.EntryNumber == entryNumber,
                    cancellationToken);
            return entity is null ? null : ToDomain(entity);
        }

        /// <summary>
        /// قيود الشركة مرتبة بالتاريخ ثم الرقم، بفلترة اختيارية
        /// بمدى التاريخ والحالة.
        /// </summary>
        public async Task<IReadOnlyList<GlJournalEntry>> ListEntriesAsync(
            long companyId,
            DateOnly? from = null, DateOnly? to = null,
            GlEntryStatus? status = null,
            CancellationToken cancellationToken = default)
        {
            RequireCompany(companyId);
            using var context = NewContext();
            var query = EntryQuery(
                    context.Set<GlJournalEntryEntity>().AsNoTracking())
                .Where(e => e.CompanyId == companyId);
            if (from is not null)
                query = query.Where(e => e.EntryDate >= from.Value);
            if (to is not null)
                query = query.Where(e => e.EntryDate <= to.Value);
            if (status is not null)
            {
                var stored = (Plan4GlEntryStatus)(int)status.Value;
                query = query.Where(e => e.Status == stored);
            }

            var entities = await query
                .OrderBy(e => e.EntryDate)
                .ThenBy(e => e.EntryNumber)
                .ToListAsync(cancellationToken);
            return entities.Select(ToDomain).ToList();
        }

        /// <summary>
        /// حذف مسودة بأسطرها؛ false إن لم توجد، وخطأ إن كانت
        /// مرحّلة (المرحّل لا يُحذف أبدًا).
        /// </summary>
        public async Task<bool> DeleteDraftEntryAsync(
            long companyId, string entryNumber,
            CancellationToken cancellationToken = default)
        {
            RequireCompany(companyId);
            using var context = NewContext();
            var entity = await context.Set<GlJournalEntryEntity>()
                .Include(e => e.Lines)
                .FirstOrDefaultAsync(
                    e => e.CompanyId == companyId &&
                         e.EntryNumber == entryNumber,
                    cancellationToken);
            if (entity is null) return false;
            if (entity.Status != Plan4GlEntryStatus.Draft)
                throw new InvalidOperationException(
                    $"القيد {entryNumber} مرحّل نهائي لا يُحذف؛ " +
                    "تصحيحه قيد عكسي مرتبط به.");
            bool referenced = await context
                .Set<GlJournalEntryEntity>()
                .AnyAsync(
                    e => e.CompanyId == companyId &&
                         (e.ReversalOfEntryId == entity.Id ||
                          e.ReversedByEntryId == entity.Id),
                    cancellationToken);
            if (referenced)
                throw new InvalidOperationException(
                    $"المسودة {entryNumber} مرتبطة بقيد آخر " +
                    "رابط عكس؛ لا تُحذف والرابط قائم.");

            context.Set<GlJournalEntryEntity>().Remove(entity);
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }

        // ---------- الفترات ----------

        /// <summary>
        /// حفظ فترة Upsert بـ (الشركة، السنة، الشهر)؛ Id الوارد
        /// يُتجاهل فالهوية هي الثلاثية، ويرجع لقطة المحفوظة.
        /// </summary>
        public async Task<GlPeriodEntity> SavePeriodAsync(
            GlPeriodEntity period,
            CancellationToken cancellationToken = default)
        {
            if (period is null)
                throw new ArgumentNullException(nameof(period));
            RequireCompany(period.CompanyId);
            if (!new Plan4PeriodId(period.Year, period.Month).IsValid)
                throw new ArgumentException(
                    $"فترة غير صالحة: {period.Year}-{period.Month}.",
                    nameof(period));
            if (!Enum.IsDefined(typeof(Plan4GlPeriodStatus), period.Status))
                throw new ArgumentException(
                    "حالة فترة غير معروفة.", nameof(period));
            if (period.CloseCount < 0 || period.ReopenCount < 0)
                throw new ArgumentException(
                    "عدادات الإقفال وإعادة الفتح لا تسلب.",
                    nameof(period));

            using var context = NewContext();
            var periods = context.Set<GlPeriodEntity>();
            var existing = await periods.FirstOrDefaultAsync(
                p => p.CompanyId == period.CompanyId &&
                     p.Year == period.Year && p.Month == period.Month,
                cancellationToken);

            if (existing is not null)
            {
                if (period.CloseCount < existing.CloseCount ||
                    period.ReopenCount < existing.ReopenCount)
                    throw new InvalidOperationException(
                        "عدادات إقفال الفترة وإعادة فتحها لا " +
                        "تنقص؛ تاريخ الفترة لا يُعاد كتابته.");
                if (existing.Status == Plan4GlPeriodStatus.Closed &&
                    period.Status != Plan4GlPeriodStatus.Closed)
                {
                    // إعادة الفتح كتابة رسمية الأثر: سبب وطالب
                    // ومعتمد مختلف عنه وعداد يتقدم، وإلا بقيت
                    // الفترة مقفلة كما هي.
                    if (string.IsNullOrWhiteSpace(
                            period.LastReopenReason) ||
                        string.IsNullOrWhiteSpace(
                            period.LastReopenRequestedBy) ||
                        string.IsNullOrWhiteSpace(
                            period.LastReopenApprovedBy) ||
                        string.Equals(
                            period.LastReopenRequestedBy.Trim(),
                            period.LastReopenApprovedBy.Trim(),
                            StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(
                            "إعادة فتح فترة مقفلة تتطلب سببًا " +
                            "وطالبًا ومعتمدًا مختلفًا عنه.");
                    if (period.ReopenCount <= existing.ReopenCount)
                        throw new InvalidOperationException(
                            "إعادة فتح فترة مقفلة يجب أن تقدّم " +
                            "عداد إعادة الفتح.");
                }
            }

            var now = _utcNow();
            var entity = existing ?? new GlPeriodEntity
            {
                CompanyId = period.CompanyId,
                Year = period.Year,
                Month = period.Month,
                CreatedAtUtc = now
            };
            if (existing is null)
                periods.Add(entity);
            else
                entity.RowVersion++;

            entity.Status = period.Status;
            entity.CloseCount = period.CloseCount;
            entity.ReopenCount = period.ReopenCount;
            entity.ClosedAtUtc = period.ClosedAtUtc;
            entity.ClosedByRef = period.ClosedByRef;
            entity.LastReopenReason = period.LastReopenReason;
            entity.LastReopenRequestedBy = period.LastReopenRequestedBy;
            entity.LastReopenApprovedBy = period.LastReopenApprovedBy;
            entity.UpdatedAtUtc = now;

            await context.SaveChangesAsync(cancellationToken);
            return Snapshot(entity);
        }

        /// <summary>قراءة فترة الشركة، أو null إن لم تُسجل بعد.</summary>
        public async Task<GlPeriodEntity?> LoadPeriodAsync(
            long companyId, Plan4PeriodId period,
            CancellationToken cancellationToken = default)
        {
            RequireCompany(companyId);
            if (!period.IsValid)
                throw new ArgumentException(
                    $"فترة غير صالحة: {period}.", nameof(period));

            using var context = NewContext();
            var entity = await context.Set<GlPeriodEntity>()
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    p => p.CompanyId == companyId &&
                         p.Year == period.Year && p.Month == period.Month,
                    cancellationToken);
            return entity is null ? null : Snapshot(entity);
        }

        /// <summary>فترات الشركة مرتبة زمنيًا.</summary>
        public async Task<IReadOnlyList<GlPeriodEntity>> ListPeriodsAsync(
            long companyId, CancellationToken cancellationToken = default)
        {
            RequireCompany(companyId);
            using var context = NewContext();
            var entities = await context.Set<GlPeriodEntity>()
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId)
                .OrderBy(p => p.Year).ThenBy(p => p.Month)
                .ToListAsync(cancellationToken);
            return entities.Select(Snapshot).ToList();
        }

        // ---------- مساعدات ----------

        private DbContext NewContext() =>
            _contextFactory()
            ?? throw new InvalidOperationException(
                "مصنع السياق أرجع null.");

        private static void RequireCompany(long companyId)
        {
            if (companyId <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(companyId), companyId,
                    "معرّف الشركة يجب أن يكون موجبًا.");
        }

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static IQueryable<GlJournalEntryEntity> EntryQuery(
            IQueryable<GlJournalEntryEntity> query) =>
            query
                .Include(e => e.Lines).ThenInclude(l => l.Account)
                .Include(e => e.ReversalOfEntry)
                .Include(e => e.ReversedByEntry);

        private static async Task<List<GlAccountEntity>> LoadAccountsAsync(
            DbContext context, long companyId, bool tracking,
            CancellationToken cancellationToken)
        {
            var query = context.Set<GlAccountEntity>()
                .Where(a => a.CompanyId == companyId);
            if (!tracking) query = query.AsNoTracking();
            return await query
                .OrderBy(a => a.Code)
                .ToListAsync(cancellationToken);
        }

        private static GlChartOfAccounts BuildChart(
            IReadOnlyList<GlAccountEntity> entities)
        {
            var codeById = entities.ToDictionary(a => a.Id, a => a.Code);
            var accounts = new List<GlAccount>();
            foreach (var entity in entities)
            {
                string? parentCode = null;
                if (entity.ParentId is not null &&
                    !codeById.TryGetValue(entity.ParentId.Value, out parentCode))
                    throw new InvalidOperationException(
                        $"الحساب المحفوظ {entity.Code} أبوه خارج " +
                        "شجرة شركته؛ البيانات غير سليمة.");
                accounts.Add(new GlAccount(
                    entity.Code, entity.NameAr,
                    (GlAccountType)(int)entity.AccountType,
                    parentCode,
                    entity.IsPostable, entity.IsContra, entity.IsActive,
                    entity.IsControl,
                    (GlSubledgerModule)(int)entity.ControlModule,
                    (GlDimensionRequirement)(int)entity.RequiredDimensions));
            }

            if (!GlChartOfAccounts.TryCreate(
                    accounts, out var chart, out var errors))
                throw new InvalidOperationException(
                    "شجرة الحسابات المحفوظة غير صالحة: " +
                    string.Join("؛ ", errors));
            return chart!;
        }

        private static async Task<GlJournalEntryEntity?> ResolveEntryAsync(
            DbSet<GlJournalEntryEntity> entries, long companyId,
            string? entryNumber, string role,
            CancellationToken cancellationToken)
        {
            if (entryNumber is null) return null;
            return await EntryQuery(entries).FirstOrDefaultAsync(
                       e => e.CompanyId == companyId &&
                            e.EntryNumber == entryNumber,
                       cancellationToken)
                   ?? throw new InvalidOperationException(
                       $"القيد {role} ({entryNumber}) غير محفوظ " +
                       "في الشركة؛ احفظه قبل ربطه.");
        }

        /// <summary>
        /// اتساق روابط العكس والحالة قسرًا عند كل حفظ، لا
        /// ثقة بالمستدعي: عكس غير مرآة أو عكس عكس أو
        /// «معكوس» بلا عكس كلها كتابات مرفوضة قبل أي تعديل.
        /// </summary>
        private static void GuardReversalLinks(
            GlJournalEntry entry,
            GlJournalEntryEntity? existing,
            GlJournalEntryEntity? reversalOf,
            GlJournalEntryEntity? reversedBy)
        {
            if (entry.Status == GlEntryStatus.Draft &&
                (entry.ReversalOfEntryId is not null ||
                 entry.ReversedByEntryId is not null ||
                 !string.IsNullOrWhiteSpace(entry.ReversalReason)))
                throw new InvalidOperationException(
                    $"المسودة {entry.Id} تحمل روابط/سبب عكس؛ " +
                    "العكس مرحّل مرتبط لا مسودة.");
            if (entry.Status == GlEntryStatus.Posted &&
                entry.ReversedByEntryId is not null)
                throw new InvalidOperationException(
                    $"القيد {entry.Id} مرحّل ومرتبط بعكس؛ " +
                    "حالته عندها «معكوس» لا «مرحّل».");
            if (entry.Status == GlEntryStatus.Reversed)
            {
                if (existing is null || reversedBy is null ||
                    reversedBy.ReversalOfEntryId != existing.Id ||
                    reversedBy.Source != Plan4GlEntrySource.Reversal ||
                    reversedBy.Status != Plan4GlEntryStatus.Posted)
                    throw new InvalidOperationException(
                        $"القيد {entry.Id} «معكوس» بلا قيد عكسي " +
                        "مرحّل مرتبط به من الجهتين؛ احفظ الأصل " +
                        "مرحّلًا ثم عكسه ثم انتقاله لمعكوس.");
            }
            if (!entry.IsReversal)
            {
                if (entry.ReversalOfEntryId is not null ||
                    !string.IsNullOrWhiteSpace(entry.ReversalReason))
                    throw new InvalidOperationException(
                        $"القيد {entry.Id} غير عكسي ويحمل رابط/" +
                        "سبب عكس.");
                return;
            }

            // قيد عكسي: كل شروط العكس المرتبط معًا.
            if (entry.Status != GlEntryStatus.Posted)
                throw new InvalidOperationException(
                    $"القيد العكسي {entry.Id} يجب أن يكون " +
                    "مرحّلًا؛ لا عكس مسودة ولا عكس معكوس.");
            if (reversalOf is null)
                throw new InvalidOperationException(
                    $"القيد العكسي {entry.Id} بلا أصل مرتبط.");
            if (reversalOf.Source == Plan4GlEntrySource.Reversal)
                throw new InvalidOperationException(
                    $"القيد الأصلي {reversalOf.EntryNumber} عكسي " +
                    "أصلًا؛ لا يُعكس العكس ويُصحَّح بقيد جديد.");
            if (string.IsNullOrWhiteSpace(entry.ReversalReason))
                throw new InvalidOperationException(
                    $"القيد العكسي {entry.Id} بلا سبب مصرّح.");
            if (entry.Date < reversalOf.EntryDate)
                throw new InvalidOperationException(
                    $"تاريخ العكس {entry.Id} قبل تاريخ أصله " +
                    reversalOf.EntryNumber + ".");
            if ((int)entry.SourceModule !=
                    (int)reversalOf.SourceModule ||
                entry.SourceDocumentRef !=
                    reversalOf.SourceDocumentRef)
                throw new InvalidOperationException(
                    $"القيد العكسي {entry.Id} لا يرث دفتر/مستند " +
                    "أصله؛ العكس مرتبط بأصله لا قيد حر.");
            if (reversalOf.Status == Plan4GlEntryStatus.Reversed &&
                reversalOf.ReversedByEntryId != existing?.Id)
                throw new InvalidOperationException(
                    $"القيد الأصلي {reversalOf.EntryNumber} معكوس " +
                    "سلفًا بعكس آخر؛ لا عكس ثانٍ له.");
            var originalLines = reversalOf.Lines
                .OrderBy(l => l.LineNumber).ToList();
            bool mirror = originalLines.Count == entry.Lines.Count;
            for (int i = 0; mirror && i < originalLines.Count; i++)
            {
                var stored = originalLines[i];
                var line = entry.Lines[i];
                var dims = line.EffectiveDimensions;
                mirror =
                    stored.Account.Code == line.AccountCode &&
                    stored.Debit == line.Credit &&
                    stored.Credit == line.Debit &&
                    stored.ProjectRef == Clean(dims.ProjectRef) &&
                    stored.ClientRef == Clean(dims.ClientRef) &&
                    stored.SupplierRef == Clean(dims.SupplierRef) &&
                    stored.EmployeeRef == Clean(dims.EmployeeRef) &&
                    stored.CostCenterRef ==
                        Clean(dims.CostCenterRef) &&
                    stored.ContractRef == Clean(dims.ContractRef) &&
                    stored.PartnerRef == Clean(dims.PartnerRef) &&
                    stored.AssociationRef ==
                        Clean(dims.AssociationRef) &&
                    stored.FundRef == Clean(dims.FundRef) &&
                    stored.Memo == line.Memo;
            }
            if (!mirror)
                throw new InvalidOperationException(
                    $"القيد العكسي {entry.Id} ليس مرآة أسطر أصله " +
                    reversalOf.EntryNumber +
                    " تمامًا (حساب/جانب/أبعاد)؛ العكس يلغي " +
                    "حركة بعينها لا حركة مقاربة.");
        }

        private static bool SameContent(
            GlJournalEntryEntity existing, GlJournalEntry entry,
            bool ignoreReversed)
        {
            if (existing.EntryDate != entry.Date ||
                existing.Description != entry.Description ||
                (int)existing.Source != (int)entry.Source ||
                (int)existing.SourceModule != (int)entry.SourceModule ||
                existing.SourceDocumentRef != entry.SourceDocumentRef ||
                existing.ReversalOfEntry?.EntryNumber !=
                    entry.ReversalOfEntryId ||
                existing.ReversalReason != entry.ReversalReason)
                return false;
            if (!ignoreReversed &&
                existing.ReversedByEntry?.EntryNumber !=
                    entry.ReversedByEntryId)
                return false;

            var stored = existing.Lines
                .OrderBy(l => l.LineNumber).ToList();
            if (stored.Count != entry.Lines.Count) return false;
            for (var i = 0; i < stored.Count; i++)
            {
                var line = entry.Lines[i];
                var dims = line.EffectiveDimensions;
                var row = stored[i];
                if (row.Account.Code != line.AccountCode ||
                    row.Debit != line.Debit ||
                    row.Credit != line.Credit ||
                    row.ProjectRef != Clean(dims.ProjectRef) ||
                    row.ClientRef != Clean(dims.ClientRef) ||
                    row.SupplierRef != Clean(dims.SupplierRef) ||
                    row.EmployeeRef != Clean(dims.EmployeeRef) ||
                    row.CostCenterRef != Clean(dims.CostCenterRef) ||
                    row.ContractRef != Clean(dims.ContractRef) ||
                    row.PartnerRef != Clean(dims.PartnerRef) ||
                    row.AssociationRef != Clean(dims.AssociationRef) ||
                    row.FundRef != Clean(dims.FundRef) ||
                    row.Memo != line.Memo)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// إعادة بناء قيد النطاق من المحفوظ. العكسي يُبنى بمصنع
        /// النطاق نفسه من أصل مُركّب بأسطر معكوسة، فيخرج وصفه
        /// بالصيغة المولّدة ذاتها؛ وصف عكسي محفوظ بصيغة أخرى
        /// (إدخال خارجي) لا يُسترد حرفيًا، وبقية الحقول كلها
        /// كما حُفظت.
        /// </summary>
        private static GlJournalEntry ToDomain(GlJournalEntryEntity entity)
        {
            var lines = entity.Lines
                .OrderBy(l => l.LineNumber)
                .Select(l => new GlJournalLine(
                    l.Account.Code, l.Debit, l.Credit,
                    DimensionsOf(l), l.Memo))
                .ToList();
            var module = (GlSubledgerModule)(int)entity.SourceModule;

            GlJournalEntry entry;
            switch (entity.Source)
            {
                case Plan4GlEntrySource.Manual:
                    entry = GlJournalEntry.CreateManual(
                        entity.EntryNumber, entity.EntryDate,
                        entity.Description, lines);
                    break;
                case Plan4GlEntrySource.Subledger:
                    entry = GlJournalEntry.CreateFromSubledger(
                        entity.EntryNumber, entity.EntryDate,
                        entity.Description, module,
                        entity.SourceDocumentRef ?? string.Empty, lines);
                    break;
                case Plan4GlEntrySource.Reversal:
                    var mirrored = lines
                        .Select(l => new GlJournalLine(
                            l.AccountCode, l.Credit, l.Debit,
                            l.Dimensions, l.Memo))
                        .ToList();
                    var originalId =
                        entity.ReversalOfEntry?.EntryNumber
                        ?? throw new InvalidOperationException(
                            $"القيد العكسي المحفوظ {entity.EntryNumber} " +
                            "بلا أصل مرتبط؛ البيانات غير سليمة.");
                    var original = module == GlSubledgerModule.None
                        ? GlJournalEntry.CreateManual(
                            originalId, entity.EntryDate,
                            entity.Description, mirrored)
                        : GlJournalEntry.CreateFromSubledger(
                            originalId, entity.EntryDate,
                            entity.Description, module,
                            entity.SourceDocumentRef ?? string.Empty,
                            mirrored);
                    entry = GlJournalEntry.CreateReversal(
                        original, entity.EntryNumber, entity.EntryDate,
                        entity.ReversalReason ?? string.Empty);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"مصدر قيد محفوظ غير معروف: {(int)entity.Source}.");
            }

            return entity.Status switch
            {
                Plan4GlEntryStatus.Draft => entry,
                Plan4GlEntryStatus.Posted => entry.AsPosted(),
                Plan4GlEntryStatus.Reversed => entry.AsPosted()
                    .AsReversedBy(
                        entity.ReversedByEntry?.EntryNumber
                        ?? throw new InvalidOperationException(
                            $"القيد المعكوس المحفوظ {entity.EntryNumber} " +
                            "بلا رابط عكسه؛ البيانات غير سليمة.")),
                _ => throw new InvalidOperationException(
                    $"حالة قيد محفوظة غير معروفة: {(int)entity.Status}.")
            };
        }

        private static GlDimensions? DimensionsOf(GlJournalLineEntity line)
        {
            if (line.ProjectRef is null && line.ClientRef is null &&
                line.SupplierRef is null && line.EmployeeRef is null &&
                line.CostCenterRef is null && line.ContractRef is null &&
                line.PartnerRef is null &&
                line.AssociationRef is null && line.FundRef is null)
                return null;
            return new GlDimensions(
                line.ProjectRef, line.ClientRef, line.SupplierRef,
                line.EmployeeRef, line.CostCenterRef, line.ContractRef,
                line.PartnerRef, line.AssociationRef, line.FundRef);
        }

        private static GlJournalEntryEntity Snapshot(
            GlJournalEntryEntity entity)
        {
            var copy = new GlJournalEntryEntity
            {
                Id = entity.Id,
                CompanyId = entity.CompanyId,
                EntryNumber = entity.EntryNumber,
                EntryDate = entity.EntryDate,
                Description = entity.Description,
                Source = entity.Source,
                SourceModule = entity.SourceModule,
                SourceDocumentRef = entity.SourceDocumentRef,
                Status = entity.Status,
                ReversalOfEntryId = entity.ReversalOfEntryId,
                ReversedByEntryId = entity.ReversedByEntryId,
                ReversalReason = entity.ReversalReason,
                IdempotencyKey = entity.IdempotencyKey,
                PostedAtUtc = entity.PostedAtUtc,
                CreatedByRef = entity.CreatedByRef,
                RowVersion = entity.RowVersion,
                CreatedAtUtc = entity.CreatedAtUtc,
                UpdatedAtUtc = entity.UpdatedAtUtc,
                ReversalOfEntry = Stub(entity.ReversalOfEntry),
                ReversedByEntry = Stub(entity.ReversedByEntry)
            };
            foreach (var line in entity.Lines.OrderBy(l => l.LineNumber))
            {
                copy.Lines.Add(new GlJournalLineEntity
                {
                    Id = line.Id,
                    EntryId = copy.Id,
                    Entry = copy,
                    LineNumber = line.LineNumber,
                    AccountId = line.AccountId,
                    Account = new GlAccountEntity
                    {
                        Id = line.Account.Id,
                        CompanyId = line.Account.CompanyId,
                        Code = line.Account.Code,
                        NameAr = line.Account.NameAr,
                        AccountType = line.Account.AccountType
                    },
                    Debit = line.Debit,
                    Credit = line.Credit,
                    ProjectRef = line.ProjectRef,
                    ClientRef = line.ClientRef,
                    SupplierRef = line.SupplierRef,
                    EmployeeRef = line.EmployeeRef,
                    CostCenterRef = line.CostCenterRef,
                    ContractRef = line.ContractRef,
                    PartnerRef = line.PartnerRef,
                    AssociationRef = line.AssociationRef,
                    FundRef = line.FundRef,
                    Memo = line.Memo
                });
            }
            return copy;
        }

        private static GlJournalEntryEntity? Stub(
            GlJournalEntryEntity? entity) =>
            entity is null
                ? null
                : new GlJournalEntryEntity
                {
                    Id = entity.Id,
                    CompanyId = entity.CompanyId,
                    EntryNumber = entity.EntryNumber
                };

        private static GlPeriodEntity Snapshot(GlPeriodEntity entity) =>
            new()
            {
                Id = entity.Id,
                CompanyId = entity.CompanyId,
                Year = entity.Year,
                Month = entity.Month,
                Status = entity.Status,
                CloseCount = entity.CloseCount,
                ReopenCount = entity.ReopenCount,
                ClosedAtUtc = entity.ClosedAtUtc,
                ClosedByRef = entity.ClosedByRef,
                LastReopenReason = entity.LastReopenReason,
                LastReopenRequestedBy = entity.LastReopenRequestedBy,
                LastReopenApprovedBy = entity.LastReopenApprovedBy,
                RowVersion = entity.RowVersion,
                CreatedAtUtc = entity.CreatedAtUtc,
                UpdatedAtUtc = entity.UpdatedAtUtc
            };
    }
}
