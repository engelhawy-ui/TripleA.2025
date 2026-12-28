using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — موجة 2، مهام 47/48: الحفظ الظلي التلقائي.
    /// يربط محول كل مصادر التشغيل
    /// (<see cref="OperationalShadowAdapter"/>، قراءة فقط) بمستودع
    /// GL المحفوظ (<see cref="GlRepository"/>) بمفتاح عدم تكرار
    /// لكل مستند، فيصير التشغيل المتكرر بلا ازدواج: الجديد
    /// يُحفظ مرحّلًا ظليًا، والمطابق المحفوظ يُتخطى، والمتغيّر
    /// عن المحفوظ يرفضه المستودع ويُعلن هنا ولا يُستبدل صامتًا.
    /// المصادر المحظورة بقرار غير موقّع (تمريري/عهدة/شركاء/
    /// اتحاد/مقدم خدمة...) لا تدخل: تُعدّ وتمنع الاكتمال، ولا
    /// تُحفظ إلا عبر <see cref="SaveExtendedAsync"/> بمرجع قرار
    /// موقّع مصرّح لكل نوع. لا تفعيل رسمي هنا أبدًا ولا مساس
    /// بأي رقم تشغيلي؛ هذا دفتر ظلي للمطابقة فقط.
    /// </summary>
    public sealed record ShadowAutoSaveOptions(
        long CompanyId,
        DateOnly From,
        DateOnly To,
        ShadowCashChannel? DefaultChannel = null,
        string? CreatedByRef = null);

    public sealed record ShadowAutoSaveResult(
        int EntriesConverted,
        int SavedNew,
        int AlreadySaved,
        IReadOnlyDictionary<string, string> SaveErrors,
        int BlockedDocuments,
        IReadOnlyList<ShadowCoverageLine> Coverage,
        bool ProofIsProven,
        bool IsComplete,
        string Fingerprint,
        IReadOnlyList<string> FatalErrors);

    public sealed record ExtendedAutoSaveResult(
        int SavedNew,
        int AlreadySaved,
        IReadOnlyList<string> BlockedNoSignedDecision,
        IReadOnlyDictionary<string, string> Errors);

    public static class ShadowAutoSaveService
    {
        /// <summary>
        /// تشغيل واحد: قراءة كل المصادر، حفظ الشجرة، ثم حفظ
        /// القيود المحوّلة مرحّلة ظليًا. خطأ قاتل في القراءة =
        /// لا حفظ إطلاقًا. فشل حفظ قيد واحد لا يوقف الباقي
        /// ويُعلن بمرجعه؛ إعادة التشغيل تكمل الناقص بلا ازدواج.
        /// </summary>
        public static async Task<ShadowAutoSaveResult> RunAsync(
            Func<AppDbContext> dbFactory,
            GlRepository repository,
            ShadowAutoSaveOptions options,
            GlChartOfAccounts? chart = null,
            IEnumerable<ShadowPostingRule>? rules = null,
            CancellationToken cancellationToken = default)
        {
            if (dbFactory is null)
                throw new ArgumentNullException(nameof(dbFactory));
            if (repository is null)
                throw new ArgumentNullException(nameof(repository));
            if (options is null)
                throw new ArgumentNullException(nameof(options));

            var useChart = chart
                ?? GlChartOfAccounts.DefaultProposedChart();
            var useRules = (rules
                ?? ShadowPostingBridge.DefaultRules(options.From))
                .ToList();

            OperationalShadowResult read;
            using (var db = dbFactory())
            {
                read = OperationalShadowAdapter.Run(
                    db, useChart, useRules,
                    new OperationalShadowOptions(
                        options.From, options.To,
                        options.DefaultChannel));
            }

            if (read.FatalErrors.Count > 0)
            {
                return new ShadowAutoSaveResult(
                    0, 0, 0,
                    new Dictionary<string, string>(),
                    read.Skipped.Count, read.Coverage,
                    read.Proof.IsProven, false,
                    Fingerprint(read),
                    read.FatalErrors);
            }

            await repository.SaveChartAsync(
                options.CompanyId, useChart, cancellationToken);
            var (savedNew, already, errors) = await SavePostedAsync(
                repository, options.CompanyId, read.Entries,
                options.CreatedByRef, cancellationToken);

            return new ShadowAutoSaveResult(
                read.Entries.Count, savedNew, already, errors,
                read.Skipped.Count, read.Coverage,
                read.Proof.IsProven,
                read.IsComplete && errors.Count == 0,
                Fingerprint(read),
                Array.Empty<string>());
        }

        /// <summary>
        /// حفظ مستندات القواعد الممتدة (تمريري/عهدة/رواتب/
        /// شركاء/اتحاد) — فقط لأنواع لها مرجع قرار موقّع مصرّح
        /// في <paramref name="signedDecisionRefs"/>. بلا قرار
        /// يُحظر المستند معلنًا ولا يُخمَّن اعتماد.
        /// </summary>
        public static async Task<ExtendedAutoSaveResult>
            SaveExtendedAsync(
                GlRepository repository,
                long companyId,
                ExtendedShadowPostingRules rules,
                IEnumerable<ExtendedShadowDocument> documents,
                IReadOnlyDictionary<ExtendedShadowKind, string>
                    signedDecisionRefs,
                string? createdByRef = null,
                CancellationToken cancellationToken = default)
        {
            if (repository is null)
                throw new ArgumentNullException(nameof(repository));
            if (rules is null)
                throw new ArgumentNullException(nameof(rules));

            var blocked = new List<string>();
            var errors = new Dictionary<string, string>(
                StringComparer.Ordinal);
            var entries = new List<GlJournalEntry>();
            foreach (var document in documents
                         ?? Enumerable.Empty<ExtendedShadowDocument>())
            {
                if (document is null) continue;
                string? decision = null;
                signedDecisionRefs?.TryGetValue(
                    document.Kind, out decision);
                if (string.IsNullOrWhiteSpace(decision))
                {
                    blocked.Add(
                        document.Kind + ":" + document.SourceRef
                        + " — لا قرار موقّع مصرّح لهذا النوع.");
                    continue;
                }
                var converted = rules.Convert(document);
                if (!converted.Success)
                {
                    errors[document.SourceRef] =
                        string.Join("؛ ", converted.Errors);
                    continue;
                }
                entries.Add(converted.Entry!);
            }

            var (savedNew, already, saveErrors) =
                await SavePostedAsync(
                    repository, companyId, entries,
                    createdByRef, cancellationToken);
            foreach (var pair in saveErrors)
                errors[pair.Key] = pair.Value;
            return new ExtendedAutoSaveResult(
                savedNew, already, blocked, errors);
        }

        /// <summary>
        /// حفظ قيود عملة/ضريبة مبنية بـ
        /// <see cref="ForeignCurrencyTaxPosting"/> في الظلي
        /// المحفوظ، ببوابة قرار موقّع مصرّح (مصدر الأسعار/
        /// الأكواد وسياسة إعادة التقييم قرار محاسب، مهمة 4).
        /// بلا قرار تُحظر كلها معلنة، وغير قيود FX-/TAX-
        /// يُرفض، وإعادة التشغيل بلا ازدواج بمفتاح القيد.
        /// تنعكس بعدها في قوائم GL ومطابقتها الضريبية من
        /// الدفتر المحفوظ نفسه؛ لا تفعيل رسمي هنا.
        /// </summary>
        public static async Task<ExtendedAutoSaveResult>
            SaveFxTaxAsync(
                GlRepository repository,
                long companyId,
                IEnumerable<GlJournalEntry> entries,
                string? signedDecisionRef,
                string? createdByRef = null,
                CancellationToken cancellationToken = default)
        {
            if (repository is null)
                throw new ArgumentNullException(nameof(repository));
            var list = (entries
                ?? Enumerable.Empty<GlJournalEntry>())
                .Where(e => e is not null).ToList();
            if (string.IsNullOrWhiteSpace(signedDecisionRef))
            {
                return new ExtendedAutoSaveResult(
                    0, 0,
                    list.Select(e => e.Id
                        + " — لا قرار موقّع مصرّح لعملات/ضرائب.")
                        .ToList(),
                    new Dictionary<string, string>());
            }
            var errors = new Dictionary<string, string>(
                StringComparer.Ordinal);
            var accepted = new List<GlJournalEntry>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in list)
            {
                if (!seen.Add(entry.Id))
                {
                    errors[entry.Id] =
                        "قيد عملة/ضريبة مكرر داخل الدفعة؛ الثاني مرفوض.";
                    continue;
                }
                if (!entry.Id.StartsWith(
                        "FX-", StringComparison.Ordinal)
                    && !entry.Id.StartsWith(
                        "TAX-", StringComparison.Ordinal))
                {
                    errors[entry.Id] =
                        "ليس قيد عملة/ضريبة (FX-/TAX-)؛ لا يدخل هذا المسار.";
                    continue;
                }
                accepted.Add(entry);
            }
            var (savedNew, already, saveErrors) =
                await SavePostedAsync(
                    repository, companyId, accepted,
                    createdByRef, cancellationToken);
            foreach (var pair in saveErrors)
                errors[pair.Key] = pair.Value;
            return new ExtendedAutoSaveResult(
                savedNew, already,
                Array.Empty<string>(), errors);
        }

        private static async Task<(int SavedNew, int AlreadySaved,
            Dictionary<string, string> Errors)> SavePostedAsync(
                GlRepository repository,
                long companyId,
                IEnumerable<GlJournalEntry> drafts,
                string? createdByRef,
                CancellationToken cancellationToken)
        {
            int savedNew = 0, already = 0;
            var errors = new Dictionary<string, string>(
                StringComparer.Ordinal);
            foreach (var draft in drafts)
            {
                try
                {
                    var existing = await repository.LoadEntryAsync(
                        companyId, draft.Id, cancellationToken);
                    await repository.SaveEntryAsync(
                        companyId, draft.AsPosted(),
                        idempotencyKey: "SHADOW-" + draft.Id,
                        createdByRef: createdByRef,
                        cancellationToken: cancellationToken);
                    if (existing is null) savedNew++;
                    else already++;
                }
                catch (Exception ex) when (
                    ex is InvalidOperationException
                    or ArgumentException)
                {
                    // متغيّر عن محفوظ/فترة مقفلة/حساب ناقص:
                    // يُعلن بمرجعه والمحفوظ لا يُمس.
                    errors[draft.Id] = ex.Message;
                }
            }
            return (savedNew, already, errors);
        }

        /// <summary>بصمة محتوى التشغيل: قيود وتغطية وحظر.</summary>
        public static string Fingerprint(
            OperationalShadowResult read)
        {
            var builder = new StringBuilder();
            builder.Append(read.From.ToString(
                    "yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Append('/').Append(read.To.ToString(
                    "yyyy-MM-dd", CultureInfo.InvariantCulture));
            // بصمة محتوى كاملة (موجة 5): تاريخ القيد ووصفه
            // ومصدره وكل سطر بحسابه وجانبيه وأبعاده، فتغيّر
            // توجيه/تاريخ بنفس الإجمالي لا يمر «لا تغيير».
            foreach (var entry in read.Entries
                         .OrderBy(e => e.Id, StringComparer.Ordinal))
            {
                builder.Append('|').Append(entry.Id).Append(':')
                    .Append(entry.Date.ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture))
                    .Append(':').Append(entry.Description)
                    .Append(':').Append(entry.Source)
                    .Append('/').Append(entry.SourceModule)
                    .Append('/').Append(entry.SourceDocumentRef);
                foreach (var line in entry.Lines)
                {
                    var dims = line.EffectiveDimensions;
                    builder.Append(';').Append(line.AccountCode)
                        .Append(':').Append(line.Debit.ToString(
                            "F2", CultureInfo.InvariantCulture))
                        .Append('/').Append(line.Credit.ToString(
                            "F2", CultureInfo.InvariantCulture))
                        .Append(':').Append(dims.ProjectRef)
                        .Append(',').Append(dims.ClientRef)
                        .Append(',').Append(dims.SupplierRef)
                        .Append(',').Append(dims.EmployeeRef)
                        .Append(',').Append(dims.CostCenterRef)
                        .Append(',').Append(dims.ContractRef)
                        .Append(',').Append(dims.PartnerRef)
                        .Append(',').Append(dims.AssociationRef)
                        .Append(',').Append(dims.FundRef)
                        .Append(',').Append(line.Memo);
                }
            }
            foreach (var pair in read.ErrorsBySourceRef
                         .OrderBy(p => p.Key, StringComparer.Ordinal))
                builder.Append("|!").Append(pair.Key).Append(':')
                    .Append(string.Join("؛", pair.Value));
            foreach (var skip in read.Skipped
                         .OrderBy(s => s.SourceRef, StringComparer.Ordinal)
                         .ThenBy(s => s.Reason, StringComparer.Ordinal))
                builder.Append("|#").Append(skip.SourceRef)
                    .Append(':').Append(skip.Reason);
            foreach (var line in read.Coverage)
            {
                builder.Append('|').Append(line.EntityName)
                    .Append(':').Append(line.Read)
                    .Append('/').Append(line.Converted)
                    .Append('/').Append(line.Excluded)
                    .Append('/').Append(line.Blocked);
            }
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(builder.ToString()));
            return Convert.ToHexString(hash)[..16];
        }

        /// <summary>
        /// حكم الجدولة التلقائية: يستحق التشغيل إن تغيّرت بصمة
        /// المصادر عن آخر تشغيل ناجح، أو انقضت المهلة القصوى
        /// بلا تشغيل. الحكم نقي؛ من ينفّذ الجدولة (خدمة/مهمة
        /// مجدولة) ربط تشغيلي لاحق على ويندوز.
        /// </summary>
        public static (bool Due, string Reason) ScheduleDecision(
            string? lastFingerprint,
            string currentFingerprint,
            DateTime? lastRunUtc,
            DateTime nowUtc,
            TimeSpan maxInterval)
        {
            if (string.IsNullOrWhiteSpace(lastFingerprint)
                || lastRunUtc is null)
                return (true, "لا تشغيل ظلي سابق مسجل.");
            if (!string.Equals(lastFingerprint, currentFingerprint,
                    StringComparison.Ordinal))
                return (true, "تغيّرت بصمة مصادر التشغيل.");
            if (nowUtc - lastRunUtc.Value >= maxInterval)
                return (true, "انقضت المهلة القصوى بلا تشغيل.");
            return (false,
                "لا تغيير في المصادر والمهلة لم تنقضِ.");
        }
    }
}
