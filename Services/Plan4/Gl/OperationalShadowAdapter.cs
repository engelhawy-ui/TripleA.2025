using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.ServiceProviders;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهام 47/48: محول كل مصادر التشغيل إلى الظلي.
    /// يقرأ قراءةً فقط (إسقاطات <c>AsNoTracking</c>، بلا إضافة
    /// ولا تعديل ولا <c>SaveChanges</c> أبدًا) كل مصدر مال
    /// مصنّف في <see cref="ShadowSourceCoverage"/>: حركات
    /// العملاء والخزينة (المباشر يُرحَّل والمرآة تُستبعد بسبب
    /// حتى لا يتضاعف العدّ)، فواتير الشراء ودفعات الموردين
    /// (والدفعة المقدمة لمقاول بتخصيصها)، مصروفات المكتب
    /// والموقع (تكلفة أو مسترد من العميل)، مستخلصات المقاولين
    /// المعتمدة (إجمالي/محتجز/خصومات/استرداد دفعة/صافي)،
    /// ويعدّ المصادر المعلّقة بقرار محاسبي غير موقّع (اتحاد
    /// ملاك، شركاء، مقدم خدمة، حجز خامة، دفعة عقد بلا طرف)
    /// معلنةً بعددها وسببها ولا يخترع معالجتها. كل مستند
    /// مقروء مصنّف: محوّل أو مستبعد بسبب (مرآة/غير مكتبي/لم
    /// يستحق) أو محظور بسبب (قناة مجهولة/قرار معلّق) — غير
    /// المصنّف صفر دائمًا في سطور التغطية. التحويل بقواعد
    /// مؤرخة لكل نوع مستند عبر <see cref="ShadowPostingBridge"/>
    /// ومرجع كل قيد مستنده (SH-…) فإعادة التشغيل بنفس
    /// المدخلات تنتج نفس القيود بلا ازدواج، والمطابقة
    /// <see cref="ReconciliationProof"/> مقابل لقطة مجمّعة
    /// مباشرة من الحركات بمسار مستقل عن سطور القيود.
    /// لا تفعيل رسمي ولا مساس بأي رقم تشغيلي؛ الاعتماد
    /// (إثبات تام واكتمال معًا) قرار منفصل.
    /// </summary>

    /// <summary>
    /// نطاق القراءة: من تاريخ إلى تاريخ شاملين. قناة النقد
    /// الافتراضية اختيارية ومصرّحة من المستدعي؛ غيابها يعني
    /// أن حركة بلا قناة معروفة من نصها تُحظر بسبب، ولا تُخمَّن.
    /// العهدة لا تأخذ الافتراضي أبدًا: حسابها قرار معلّق.
    /// </summary>
    public sealed record OperationalShadowOptions(
        DateOnly From,
        DateOnly To,
        ShadowCashChannel? DefaultChannel = null);

    /// <summary>مستند قُرئ ولم يدخل الظلي، بمرجعه وسببه الصريح.</summary>
    public sealed record OperationalShadowSkip(string SourceRef, string Reason);

    /// <summary>
    /// سطر تغطية مصدر واحد: المقروء = المحوّل + المستبعد
    /// بسبب + المحظور بسبب، و<see cref="Unclassified"/> صفر
    /// دائمًا وإلا فالمحول نفسه معيب.
    /// </summary>
    public sealed record ShadowCoverageLine(
        string EntityName,
        string SourceAr,
        int Read,
        int Converted,
        int Excluded,
        int Blocked)
    {
        public int Unclassified => Read - Converted - Excluded - Blocked;
    }

    /// <summary>
    /// نتيجة التشغيل كاملة: القيود الظلية المسودة، أخطاء
    /// التحويل بمرجع المصدر، المحظور بأسبابه (يمنع الاكتمال)،
    /// المستبعد بأسبابه (مرآة/غير مكتبي، لا يمنع الاكتمال)،
    /// تغطية كل مصدر، اللقطة التشغيلية المجمّعة مباشرة،
    /// وحكم إثبات المطابقة. أخطاء الإعداد القاتلة في
    /// <see cref="FatalErrors"/> ولا قيود معها.
    /// </summary>
    public sealed record OperationalShadowResult(
        DateOnly From,
        DateOnly To,
        int MovementsRead,
        IReadOnlyList<GlJournalEntry> Entries,
        IReadOnlyDictionary<string, IReadOnlyList<string>> ErrorsBySourceRef,
        IReadOnlyList<OperationalShadowSkip> Skipped,
        IReadOnlyList<OperationalBalanceLine> OperationalBalances,
        ReconciliationProofResult Proof,
        IReadOnlyList<string> FatalErrors)
    {
        /// <summary>مستبعد بسبب مصرّح (مرآة/غير مكتبي/لم يستحق)؛ لا يمنع الاكتمال.</summary>
        public IReadOnlyList<OperationalShadowSkip> Excluded { get; init; } =
            Array.Empty<OperationalShadowSkip>();

        /// <summary>تغطية كل مصدر مقروء؛ غير المصنّف صفر في كل سطر.</summary>
        public IReadOnlyList<ShadowCoverageLine> Coverage { get; init; } =
            Array.Empty<ShadowCoverageLine>();

        /// <summary>إجمالي المستندات المقروءة من كل المصادر.</summary>
        public int DocumentsRead => Coverage.Sum(c => c.Read);

        /// <summary>اكتمال = لا قاتل ولا مرفوض ولا محظور؛ المستبعد بسبب لا يمنعه.</summary>
        public bool IsComplete =>
            FatalErrors.Count == 0 &&
            ErrorsBySourceRef.Count == 0 &&
            Skipped.Count == 0;

        /// <summary>
        /// بوابة الاعتماد الوحيدة: مطابقة مثبتة بفروق صفرية
        /// واكتمال بلا أي مستند محظور خارج الظلي.
        /// </summary>
        public bool IsProvenAndComplete => IsComplete && Proof.IsProven;
    }

    /// <summary>المحول نفسه: قراءة فقط وتحويل ومطابقة، بلا أي كتابة.</summary>
    public static class OperationalShadowAdapter
    {
        public static OperationalShadowResult Run(
            AppDbContext db, OperationalShadowOptions options)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4Gl, "shadow-gl",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit, AppPermission.ViewFinancialRecords);
            if (options is null)
                return Fatal(default, default,
                    new[] { "خيارات نطاق القراءة غير موجودة." });
            return Run(db, GlChartOfAccounts.DefaultProposedChart(),
                ShadowPostingBridge.DefaultRules(options.From), options);
        }

        public static OperationalShadowResult Run(
            AppDbContext db,
            GlChartOfAccounts chart,
            IEnumerable<ShadowPostingRule> rules,
            OperationalShadowOptions options)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4Gl, "shadow-gl",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit, AppPermission.ViewFinancialRecords);
            if (db is null)
                return Fatal(options?.From ?? default, options?.To ?? default,
                    new[] { "سياق قاعدة البيانات غير موجود." });
            if (options is null)
                return Fatal(default, default,
                    new[] { "خيارات نطاق القراءة غير موجودة." });
            if (options.From > options.To)
                return Fatal(options.From, options.To,
                    new[] { "نطاق القراءة مقلوب: تاريخ البداية بعد تاريخ النهاية." });

            var ruleList = (rules ?? Enumerable.Empty<ShadowPostingRule>()).ToList();
            if (!ShadowPostingBridge.TryCreate(chart, ruleList,
                    out var bridge, out var bridgeErrors))
                return Fatal(options.From, options.To, bridgeErrors);

            var collector = new Collector();
            ReadMovements(db, options, collector);
            collector.FlushSummaries();

            var conversion = bridge!.ConvertBatch(collector.Movements);
            var errors = new Dictionary<string, IReadOnlyList<string>>(
                conversion.ErrorsBySourceRef, StringComparer.Ordinal);

            // التغطية صادقة (موجة 5): مستند رفضه الجسر لا يبقى
            // «محوّلًا» في العدّ؛ ينتقل محظورًا بسبب خطئه،
            // فيبقى غير المصنّف صفرًا بمعناه الحقيقي.
            var convertedRefs = conversion.Entries
                .Select(e => e.Id.StartsWith("SH-", StringComparison.Ordinal)
                    ? e.Id[3..]
                    : e.Id)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var failedRef in errors.Keys)
                if (!convertedRefs.Contains(failedRef))
                    collector.MarkFailed(failedRef);

            var ledger = new GlLedger(chart);
            foreach (var draft in conversion.Entries)
            {
                if (!ledger.TryPost(draft, out _, out var postErrors))
                {
                    errors[draft.Id] = postErrors;
                    collector.MarkFailed(
                        draft.Id.StartsWith("SH-", StringComparison.Ordinal)
                            ? draft.Id[3..]
                            : draft.Id);
                }
            }

            var operational = AggregateOperational(collector.Movements, ruleList);
            var proof = ReconciliationProof.Prove(ledger, operational, options.To);

            return new OperationalShadowResult(
                options.From, options.To, collector.Movements.Count,
                conversion.Entries, errors, collector.Skipped,
                operational, proof, Array.Empty<string>())
            {
                Excluded = collector.Excluded,
                Coverage = collector.Coverage()
            };
        }

        // ---------- جامع التصنيف والتغطية ----------

        private sealed class Collector
        {
            public List<ShadowOperationalMovement> Movements { get; } = new();
            public List<OperationalShadowSkip> Skipped { get; } = new();
            public List<OperationalShadowSkip> Excluded { get; } = new();

            private sealed class Counts
            {
                public string SourceAr = "";
                public int Read, Converted, ExcludedCount, Blocked;
            }

            private readonly Dictionary<string, Counts> _counts =
                new(StringComparer.Ordinal);
            private readonly Dictionary<(string Entity, string Reason, bool Blocked), int>
                _summaries = new();
            // مرجع حركة ← (كيانها، مرجع مستندها) لتصحيح العدّ
            // عند فشل التحويل؛ المستند المقسّم حركتين يُصحَّح مرة.
            private readonly Dictionary<string, (string Entity, string DocumentRef)>
                _movementOwner = new(StringComparer.Ordinal);
            private readonly HashSet<string> _failedDocuments =
                new(StringComparer.Ordinal);

            private Counts For(string entity, string sourceAr)
            {
                if (!_counts.TryGetValue(entity, out var counts))
                    _counts[entity] = counts = new Counts { SourceAr = sourceAr };
                return counts;
            }

            public void Convert(string entity, string sourceAr,
                ShadowOperationalMovement movement) =>
                ConvertSplit(entity, sourceAr, movement.SourceRef,
                    new[] { movement });

            /// <summary>
            /// مستند واحد خرج أكثر من حركة (دفعة مورد جزء منها
            /// دفعة مقدمة وجزء سداد): يُعدّ مستندًا مقروءًا
            /// محوّلًا واحدًا، وكل جزء بمرجعه ومفتاحه.
            /// </summary>
            public void ConvertSplit(string entity, string sourceAr,
                string documentRef,
                IReadOnlyList<ShadowOperationalMovement> movements)
            {
                var counts = For(entity, sourceAr);
                counts.Read++;
                counts.Converted++;
                foreach (var movement in movements)
                {
                    _movementOwner[movement.SourceRef.Trim()] =
                        (entity, documentRef);
                    Movements.Add(movement);
                }
            }

            /// <summary>
            /// حركة رفضها الجسر/الترحيل الظلي: مستندها ينتقل
            /// من «محوّل» إلى «محظور» في التغطية مرة واحدة.
            /// </summary>
            public void MarkFailed(string sourceRef)
            {
                if (!_movementOwner.TryGetValue(
                        sourceRef.Trim(), out var owner))
                    return;
                if (!_failedDocuments.Add(
                        owner.Entity + "|" + owner.DocumentRef))
                    return;
                var counts = For(owner.Entity, "");
                if (counts.Converted > 0) counts.Converted--;
                counts.Blocked++;
            }

            public void Exclude(string entity, string sourceAr,
                string sourceRef, string reason)
            {
                var counts = For(entity, sourceAr);
                counts.Read++;
                counts.ExcludedCount++;
                Excluded.Add(new OperationalShadowSkip(sourceRef, reason));
            }

            public void Block(string entity, string sourceAr,
                string sourceRef, string reason)
            {
                var counts = For(entity, sourceAr);
                counts.Read++;
                counts.Blocked++;
                Skipped.Add(new OperationalShadowSkip(sourceRef, reason));
            }

            /// <summary>
            /// مستندات مصدر معلّق/مرآة تُعدّ كلها وتُعلن بسطر
            /// واحد بعددها حتى لا تغرق النتيجة بآلاف الأسطر.
            /// </summary>
            public void Summarize(string entity, string sourceAr,
                string reason, bool blocked, int count = 1)
            {
                if (count <= 0) return;
                var counts = For(entity, sourceAr);
                counts.Read += count;
                if (blocked) counts.Blocked += count;
                else counts.ExcludedCount += count;
                var key = (entity, reason, blocked);
                _summaries[key] = _summaries.GetValueOrDefault(key) + count;
            }

            public void FlushSummaries()
            {
                foreach (var pair in _summaries
                             .OrderBy(p => p.Key.Entity, StringComparer.Ordinal)
                             .ThenBy(p => p.Key.Reason, StringComparer.Ordinal))
                {
                    var entry = new OperationalShadowSkip(pair.Key.Entity,
                        $"{pair.Value} مستند: {pair.Key.Reason}");
                    if (pair.Key.Blocked) Skipped.Add(entry);
                    else Excluded.Add(entry);
                }
                _summaries.Clear();
            }

            public IReadOnlyList<ShadowCoverageLine> Coverage() => _counts
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new ShadowCoverageLine(
                    pair.Key, pair.Value.SourceAr, pair.Value.Read,
                    pair.Value.Converted, pair.Value.ExcludedCount,
                    pair.Value.Blocked))
                .ToList();
        }

        // ---------- القراءة (إسقاطات بلا تتبع، بلا كتابة) ----------

        private static void ReadMovements(
            AppDbContext db,
            OperationalShadowOptions options,
            Collector collector)
        {
            var from = options.From.ToDateTime(TimeOnly.MinValue);
            var toExclusive = options.To.AddDays(1).ToDateTime(TimeOnly.MinValue);

            var clients = db.Clients.AsNoTracking()
                .Select(c => new { c.ID, c.ClientCode, c.PieceNumber })
                .ToList()
                .ToDictionary(c => c.ID);
            var siteProjects = db.SiteProjects.AsNoTracking()
                .Select(p => new { p.Id, p.ClientId, p.PieceNumber, p.ProjectCode })
                .ToList()
                .ToDictionary(p => p.Id);
            var licenseContracts = db.ProfessionalLicenseContracts.AsNoTracking()
                .Select(c => new { c.ID, c.ClientId, c.ContractNumber })
                .ToList()
                .ToDictionary(c => c.ID);

            string? ClientRef(int? clientId) =>
                clientId is { } id && clients.TryGetValue(id, out var client)
                    ? string.IsNullOrWhiteSpace(client.ClientCode)
                        ? $"C-{id}"
                        : client.ClientCode.Trim()
                    : clientId is { } missing ? $"C-{missing}" : null;

            string? ProjectRef(int? clientId)
            {
                if (clientId is not { } id ||
                    !clients.TryGetValue(id, out var client))
                    return null;
                if (!string.IsNullOrWhiteSpace(client.PieceNumber))
                    return $"قطعة {client.PieceNumber.Trim()}";
                return string.IsNullOrWhiteSpace(client.ClientCode)
                    ? null
                    : client.ClientCode.Trim();
            }

            string? SiteProjectRef(int? siteProjectId)
            {
                if (siteProjectId is not { } id ||
                    !siteProjects.TryGetValue(id, out var project))
                    return null;
                if (!string.IsNullOrWhiteSpace(project.PieceNumber))
                    return $"قطعة {project.PieceNumber.Trim()}";
                return ProjectRef(project.ClientId) ??
                    (string.IsNullOrWhiteSpace(project.ProjectCode)
                        ? null
                        : project.ProjectCode.Trim());
            }

            int? SiteProjectClient(int? siteProjectId) =>
                siteProjectId is { } id &&
                siteProjects.TryGetValue(id, out var project)
                    ? project.ClientId
                    : null;

            // ----- حركات العملاء -----
            var transactions = db.Transactions.AsNoTracking()
                .Where(t => t.Date >= from && t.Date < toExclusive)
                .OrderBy(t => t.Date).ThenBy(t => t.ID)
                .Select(t => new
                {
                    t.ID, t.Amount, t.Date, t.Type, t.ClientId,
                    t.Item, t.FromAccount, t.ToAccount, t.Operation,
                    t.IsArchived, t.PurchaseInvoiceId,
                    t.SiteProjectExpenseId, t.SupervisionContractId,
                    t.ChangeOrderId
                })
                .ToList();
            foreach (var tx in transactions)
            {
                var sourceRef = $"TX-{tx.ID}";
                if (tx.IsArchived)
                {
                    collector.Exclude("Transaction", "حركات العملاء", sourceRef,
                        "حركة عميل مؤرشفة؛ خارج الأرصدة القائمة فلا تدخل الظلي.");
                    continue;
                }
                var date = DateOnly.FromDateTime(tx.Date);
                switch (tx.Type)
                {
                    case TransactionType.SupervisionFeeAccrual:
                        collector.Convert("Transaction", "حركات العملاء",
                            new ShadowOperationalMovement(
                                sourceRef, date,
                                ShadowMovementKind.ClientFeeAccrual, tx.Amount,
                                ClientRef: ClientRef(tx.ClientId),
                                ProjectRef: ProjectRef(tx.ClientId),
                                CounterAccountCode: "4102",
                                Description: Clean(tx.Item)));
                        break;
                    case TransactionType.Income:
                        var channel = ChannelOf(
                            $"{tx.ToAccount} {tx.Operation} {tx.FromAccount}",
                            options.DefaultChannel);
                        if (channel is null)
                        {
                            collector.Block("Transaction", "حركات العملاء", sourceRef,
                                "وارد عميل بلا قناة نقد معروفة (خزينة/بنك/محفظة) في نص الحركة، أو على عهدة حسابها قرار معلّق؛ لا تخمين للقناة.");
                            break;
                        }
                        collector.Convert("Transaction", "حركات العملاء",
                            new ShadowOperationalMovement(
                                sourceRef, date,
                                ShadowMovementKind.ClientReceipt, tx.Amount,
                                ClientRef: ClientRef(tx.ClientId),
                                ProjectRef: ProjectRef(tx.ClientId),
                                Channel: channel.Value,
                                Description: Clean(tx.Item)));
                        break;
                    default:
                        bool linked = tx.PurchaseInvoiceId is not null ||
                            tx.SiteProjectExpenseId is not null ||
                            tx.SupervisionContractId is not null ||
                            tx.ChangeOrderId is not null;
                        if (linked)
                            collector.Exclude("Transaction", "حركات العملاء", sourceRef,
                                $"حركة عميل من نوع «{tx.Type}» مربوطة بمستندها الأولي؛ مرآة تُقرأ من مصدرها فلا تُعدّ ثانية.");
                        else
                            collector.Block("Transaction", "حركات العملاء", sourceRef,
                                $"حركة عميل من نوع «{tx.Type}» بلا ربط بمستند أولي؛ طبيعتها (مرآة تكلفة أم حركة مستقلة) قرار ربط غير موقّع.");
                        break;
                }
            }

            // ----- الخزينة: المباشر يُرحَّل والمرآة تُستبعد -----
            var treasury = db.TreasuryTransactions.AsNoTracking()
                .Where(t => t.Date >= from && t.Date < toExclusive)
                .OrderBy(t => t.Date).ThenBy(t => t.Id)
                .Select(t => new
                {
                    t.Id, t.Type, t.Date, t.Amount,
                    t.FromAccount, t.ToAccount, t.Description
                })
                .ToList();
            foreach (var row in treasury)
            {
                var sourceRef = $"TR-{row.Id}";
                var date = DateOnly.FromDateTime(row.Date);
                switch (row.Type)
                {
                    case TransactionType.Deposit:
                    {
                        var channel = TreasuryChannel(row.ToAccount);
                        var counter = DepositCounter(row.FromAccount);
                        if (channel is null)
                            collector.Block("TreasuryTransaction", "الخزينة", sourceRef,
                                $"إيداع مباشر لوجهة «{Clean(row.ToAccount) ?? "غير مصرّحة"}» ليست خزينة/بنكًا/محفظة معروفة أو عهدة قرارها معلّق.");
                        else if (counter is null)
                            collector.Block("TreasuryTransaction", "الخزينة", sourceRef,
                                $"إيداع مباشر من مصدر «{Clean(row.FromAccount) ?? "غير مصرّح"}» حسابه المقابل قرار غير موقّع (قرض/تحويل خارجي/أخرى بلا حساب في الدليل المقترح).");
                        else
                            collector.Convert("TreasuryTransaction", "الخزينة",
                                new ShadowOperationalMovement(
                                    sourceRef, date,
                                    ShadowMovementKind.TreasuryReceipt, row.Amount,
                                    Channel: channel.Value,
                                    CounterAccountCode: counter,
                                    Description: Clean(row.Description)));
                        break;
                    }
                    case TransactionType.Withdrawal:
                    {
                        var channel = TreasuryChannel(row.FromAccount);
                        var counter = WithdrawalCounter(row.ToAccount);
                        if (channel is null)
                            collector.Block("TreasuryTransaction", "الخزينة", sourceRef,
                                $"سحب مباشر من «{Clean(row.FromAccount) ?? "غير مصرّح"}» ليست خزينة/بنكًا/محفظة معروفة أو عهدة قرارها معلّق.");
                        else if (counter is null)
                            collector.Block("TreasuryTransaction", "الخزينة", sourceRef,
                                $"سحب مباشر لوجهة «{Clean(row.ToAccount) ?? "غير مصرّحة"}» حسابها المقابل قرار غير موقّع (سداد قرض/تحويل خارجي/أخرى).");
                        else
                            collector.Convert("TreasuryTransaction", "الخزينة",
                                new ShadowOperationalMovement(
                                    sourceRef, date,
                                    ShadowMovementKind.TreasuryPayment, row.Amount,
                                    CostCenterRef: counter == "5107" ? "المكتب" : null,
                                    Channel: channel.Value,
                                    CounterAccountCode: counter,
                                    Description: Clean(row.Description)));
                        break;
                    }
                    case TransactionType.Transfer:
                    case TransactionType.TreasuryTransfer:
                    {
                        var source = TreasuryChannel(row.FromAccount);
                        var destination = TreasuryChannel(row.ToAccount);
                        if (source is null || destination is null)
                            collector.Block("TreasuryTransaction", "الخزينة", sourceRef,
                                $"تحويل خزينة بين «{Clean(row.FromAccount) ?? "؟"}» و«{Clean(row.ToAccount) ?? "؟"}» يمس عهدة أو حسابًا غير معروف؛ حساب العهدة (رقابي موظفين أم قناة نقد ببُعد شخص) قرار غير موقّع.");
                        else if (source == destination)
                            collector.Block("TreasuryTransaction", "الخزينة", sourceRef,
                                "تحويل خزينة من قناة إلى نفسها في النص المسجل؛ يحتاج تصحيح مصدره.");
                        else
                            collector.Convert("TreasuryTransaction", "الخزينة",
                                new ShadowOperationalMovement(
                                    sourceRef, date,
                                    ShadowMovementKind.TreasuryTransfer, row.Amount,
                                    Channel: source.Value,
                                    DestinationChannel: destination.Value,
                                    Description: Clean(row.Description)));
                        break;
                    }
                    case TransactionType.Other:
                        collector.Block("TreasuryTransaction", "الخزينة", sourceRef,
                            "حركة خزينة من نوع «أخرى» طبيعتها غير مصرّحة؛ لا توجيه افتراضي صامت.");
                        break;
                    default:
                        collector.Exclude("TreasuryTransaction", "الخزينة", sourceRef,
                            $"حركة خزينة من نوع «{row.Type}» مرآة لمستند أولي (عميل/مورد/مصروف) يُقرأ من مصدره؛ قراءتها معه تعدّ المال مرتين.");
                        break;
                }
            }

            // ----- فواتير الشراء -----
            var invoices = db.PurchaseInvoices.AsNoTracking()
                .Where(i => i.InvoiceDate >= from && i.InvoiceDate < toExclusive)
                .OrderBy(i => i.InvoiceDate).ThenBy(i => i.ID)
                .Select(i => new
                {
                    i.ID, i.InvoiceNumber, i.InvoiceDate,
                    i.SupplierOrContractorId, i.ClientId,
                    i.TotalAmount, i.Payer, i.IsApproved
                })
                .ToList();
            foreach (var invoice in invoices)
            {
                var sourceRef = $"PI-{invoice.ID}";
                if (invoice.Payer != PurchaseInvoicePayer.Office)
                {
                    collector.Exclude("PurchaseInvoice", "فواتير الشراء", sourceRef,
                        "فاتورة يدفعها العميل للمورد مباشرة؛ لا مديونية مورد على المكتب ولا خزينة له، فلا تدخل ظلي المكتب.");
                    continue;
                }
                if (!invoice.IsApproved)
                {
                    collector.Exclude("PurchaseInvoice", "فواتير الشراء", sourceRef,
                        "فاتورة شراء غير معتمدة؛ لم تستحق على المكتب بعد.");
                    continue;
                }
                collector.Convert("PurchaseInvoice", "فواتير الشراء",
                    new ShadowOperationalMovement(
                        sourceRef, DateOnly.FromDateTime(invoice.InvoiceDate),
                        ShadowMovementKind.SupplierInvoice, invoice.TotalAmount,
                        SupplierRef: $"SUP-{invoice.SupplierOrContractorId}",
                        ProjectRef: ProjectRef(invoice.ClientId),
                        Description: Clean(invoice.InvoiceNumber)));
            }

            // ----- دفعات الموردين (سداد أو دفعة مقدمة بتخصيصها) -----
            var payments = db.SupplierPayments.AsNoTracking()
                .Where(p => p.PaymentDate >= from && p.PaymentDate < toExclusive)
                .OrderBy(p => p.PaymentDate).ThenBy(p => p.ID)
                .Select(p => new
                {
                    p.ID, p.SupplierOrContractorId, p.Amount,
                    p.PaymentDate, p.PaymentMethod, p.PurchaseInvoiceId,
                    p.CustomerId, p.ContractId, p.TransactionNumber
                })
                .ToList();
            var paymentIds = payments.Select(p => p.ID).ToList();
            var allocations = paymentIds.Count == 0
                ? new List<(int SupplierPaymentId, string Kind, string? ReversedKind, int AgreementId, decimal Amount)>()
                : db.CertificatePaymentAllocations.AsNoTracking()
                    .Where(a => paymentIds.Contains(a.SupplierPaymentId))
                    .Select(a => new
                    {
                        a.SupplierPaymentId, a.Kind, a.ReversedKind,
                        a.AgreementId, a.Amount
                    })
                    .ToList()
                    .Select(a => (a.SupplierPaymentId, a.Kind,
                        a.ReversedKind, a.AgreementId, a.Amount))
                    .ToList();
            // صافي المقدم بمبلغ التخصيص لا بوجوده (موجة 5):
            // تخصيص مقدم موجب وعكسه سالب بنوعه الأصلي،
            // مجمّعًا باتفاقه. دفعة جزء منها مقدم وجزء سداد
            // مستخلص تُقسَّم حركتين، لا تُصنَّف كلها مقدمة.
            var advanceByPayment = allocations
                .Where(a =>
                    a.Kind == CertificatePaymentAllocationKinds.AdvancePayment ||
                    (a.Kind == CertificatePaymentAllocationKinds.Reversal &&
                     a.ReversedKind ==
                         CertificatePaymentAllocationKinds.AdvancePayment))
                .GroupBy(a => (a.SupplierPaymentId, a.AgreementId))
                .Select(g => (g.Key.SupplierPaymentId,
                    g.Key.AgreementId, Net: g.Sum(a => a.Amount)))
                .Where(g => g.Net != 0m)
                .GroupBy(g => g.SupplierPaymentId)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(x => (x.AgreementId, x.Net))
                        .OrderBy(x => x.AgreementId)
                        .ToList());
            var agreements = db.ContractorAgreements.AsNoTracking()
                .Select(a => new { a.Id, a.ProjectId, a.SupplierOrContractorId, a.PaidBy })
                .ToList()
                .ToDictionary(a => a.Id);
            var linkedInvoiceIds = payments
                .Where(p => p.PurchaseInvoiceId is not null)
                .Select(p => p.PurchaseInvoiceId!.Value)
                .Distinct()
                .ToList();
            var invoiceClientById = db.PurchaseInvoices.AsNoTracking()
                .Where(i => linkedInvoiceIds.Contains(i.ID))
                .Select(i => new { i.ID, i.ClientId })
                .ToList()
                .ToDictionary(i => i.ID, i => i.ClientId);

            foreach (var payment in payments)
            {
                var sourceRef = $"SP-{payment.ID}";
                var channel = ChannelOf(payment.PaymentMethod,
                    options.DefaultChannel);
                if (channel is null)
                {
                    collector.Block("SupplierPayment", "دفعات الموردين", sourceRef,
                        $"دفعة مورد بطريقة دفع «{Clean(payment.PaymentMethod) ?? "غير مصرّحة"}» ليست خزينة ولا بنكًا ولا محفظة معروفة، أو على عهدة قرارها معلّق؛ لا تخمين للقناة.");
                    continue;
                }
                var advanceParts = advanceByPayment.TryGetValue(
                    payment.ID, out var parts)
                    ? parts
                    : new List<(int AgreementId, decimal Net)>();
                decimal advanceTotal = advanceParts.Sum(p => p.Net);
                if (advanceParts.Any(p => p.Net < 0m) ||
                    advanceTotal > payment.Amount)
                {
                    collector.Block("SupplierPayment", "دفعات الموردين",
                        sourceRef,
                        $"صافي تخصيص الدفعة المقدمة {advanceTotal:0.00} " +
                        $"لا يطابق مبلغ الدفعة {payment.Amount:0.00} " +
                        "(سالب أو أكبر منها)؛ يحتاج تصحيح تخصيصه.");
                    continue;
                }
                var clientId = payment.CustomerId ??
                    (payment.PurchaseInvoiceId is { } invoiceId &&
                     invoiceClientById.TryGetValue(invoiceId, out var linked)
                        ? linked
                        : null);
                string? paymentProjectRef = ProjectRef(clientId);
                var date = DateOnly.FromDateTime(payment.PaymentDate);
                string? contractRef = payment.ContractId is { } contractId
                    ? $"CON-{contractId}"
                    : null;
                ShadowOperationalMovement Movement(
                    string partRef, ShadowMovementKind kind,
                    decimal amount, string? projectRef) => new(
                        partRef, date, kind, amount,
                        SupplierRef: $"SUP-{payment.SupplierOrContractorId}",
                        ProjectRef: projectRef,
                        ContractRef: contractRef,
                        Channel: channel.Value,
                        Description: Clean(payment.TransactionNumber));

                if (advanceParts.Count == 1 &&
                    advanceTotal == payment.Amount)
                {
                    // مقدمة كاملة: المرجع والنوع كما كانا، فإعادة
                    // التشغيل على محفوظ سابق بلا ازدواج/تعارض.
                    var only = advanceParts[0];
                    string? projectRef =
                        agreements.TryGetValue(only.AgreementId,
                            out var agreement)
                            ? SiteProjectRef(agreement.ProjectId)
                            : paymentProjectRef;
                    collector.Convert("SupplierPayment",
                        "دفعات الموردين",
                        Movement(sourceRef,
                            ShadowMovementKind.SupplierAdvance,
                            payment.Amount, projectRef));
                }
                else if (advanceTotal == 0m)
                {
                    collector.Convert("SupplierPayment",
                        "دفعات الموردين",
                        Movement(sourceRef,
                            ShadowMovementKind.SupplierPayment,
                            payment.Amount, paymentProjectRef));
                }
                else
                {
                    // مختلطة: المقدم لكل اتفاق بمرجعه، والباقي
                    // سداد بمرجع الدفعة نفسه. محفوظ سابق صنّفها
                    // كلها مقدمة سيتعارض معلنًا لا يتضاعف صامتًا.
                    var movements = new List<ShadowOperationalMovement>();
                    foreach (var part in advanceParts)
                    {
                        string partRef = advanceParts.Count == 1
                            ? sourceRef + "-ADV"
                            : $"{sourceRef}-ADV-{part.AgreementId}";
                        string? projectRef =
                            agreements.TryGetValue(part.AgreementId,
                                out var agreement)
                                ? SiteProjectRef(agreement.ProjectId)
                                : paymentProjectRef;
                        movements.Add(Movement(partRef,
                            ShadowMovementKind.SupplierAdvance,
                            part.Net, projectRef));
                    }
                    decimal remainder = payment.Amount - advanceTotal;
                    if (remainder > 0m)
                        movements.Add(Movement(sourceRef,
                            ShadowMovementKind.SupplierPayment,
                            remainder, paymentProjectRef));
                    collector.ConvertSplit("SupplierPayment",
                        "دفعات الموردين", sourceRef, movements);
                }
            }

            // ----- مصروفات المكتب -----
            var expenses = db.OfficeExpenses.AsNoTracking()
                .Where(e => e.Date >= from && e.Date < toExclusive)
                .OrderBy(e => e.Date).ThenBy(e => e.ID)
                .Select(e => new
                {
                    e.ID, e.Description, e.Amount, e.Date,
                    e.Category, e.PaymentMethod, e.ExpenseType
                })
                .ToList();
            foreach (var expense in expenses)
            {
                var sourceRef = $"OE-{expense.ID}";
                if (OfficeExpense.ClassifyExpenseType(expense.ExpenseType) != "مكتب")
                {
                    collector.Block("OfficeExpense", "مصروفات المكتب", sourceRef,
                        $"مصروف نوعه «{OfficeExpense.ClassifyExpenseType(expense.ExpenseType)}»؛ معالجته (مسحوبات شركاء أم غيرها) قرار غير موقّع.");
                    continue;
                }
                var channel = ChannelOf(expense.PaymentMethod,
                    options.DefaultChannel);
                if (channel is null)
                {
                    collector.Block("OfficeExpense", "مصروفات المكتب", sourceRef,
                        $"مصروف مكتب بطريقة دفع «{Clean(expense.PaymentMethod) ?? "غير مصرّحة"}» ليست خزينة ولا بنكًا ولا محفظة معروفة، أو على عهدة قرارها معلّق؛ لا تخمين للقناة.");
                    continue;
                }
                collector.Convert("OfficeExpense", "مصروفات المكتب",
                    new ShadowOperationalMovement(
                        sourceRef, DateOnly.FromDateTime(expense.Date),
                        ShadowMovementKind.ExpensePayment, expense.Amount,
                        CostCenterRef: "المكتب",
                        Channel: channel.Value,
                        CounterAccountCode: ExpenseCounter(expense.Category),
                        Description: Clean(expense.Description)));
            }

            // ----- مصروفات الموقع: تكلفة أو مسترد من العميل -----
            var siteExpenses = db.SiteProjectExpenses.AsNoTracking()
                .Where(e => e.Date >= from && e.Date < toExclusive)
                .OrderBy(e => e.Date).ThenBy(e => e.Id)
                .Select(e => new
                {
                    e.Id, e.SiteProjectId, e.LicenseContractId,
                    e.Date, e.Description, e.Category,
                    e.ExpenseKind, e.PaidBy, e.Amount, e.PaymentMethod
                })
                .ToList();
            foreach (var expense in siteExpenses)
            {
                var sourceRef = $"SE-{expense.Id}";
                if (expense.PaidBy == SiteExpensePaidBy.ClientDirect)
                {
                    collector.Exclude("SiteProjectExpense", "مصروفات الموقع", sourceRef,
                        "مصروف موقع دفعه العميل مباشرة؛ لا خزينة مكتب ولا تكلفة عليه، ويدخل أساس الأتعاب فقط.");
                    continue;
                }
                var channel = ChannelOf(expense.PaymentMethod,
                    options.DefaultChannel);
                if (channel is null)
                {
                    collector.Block("SiteProjectExpense", "مصروفات الموقع", sourceRef,
                        $"مصروف موقع بطريقة دفع «{Clean(expense.PaymentMethod) ?? "غير مصرّحة"}» ليست قناة نقد معروفة أو على عهدة قرارها معلّق.");
                    continue;
                }
                int? clientId = SiteProjectClient(expense.SiteProjectId) ??
                    (expense.LicenseContractId is { } licenseId &&
                     licenseContracts.TryGetValue(licenseId, out var license)
                        ? license.ClientId
                        : null);
                string? projectRef = SiteProjectRef(expense.SiteProjectId) ??
                    ProjectRef(clientId);
                var date = DateOnly.FromDateTime(expense.Date);
                if (expense.ExpenseKind == SiteExpenseKind.PassThrough)
                {
                    collector.Convert("SiteProjectExpense", "مصروفات الموقع",
                        new ShadowOperationalMovement(
                            sourceRef, date,
                            ShadowMovementKind.ClientRecoverableExpense,
                            expense.Amount,
                            ClientRef: ClientRef(clientId),
                            ProjectRef: projectRef,
                            Channel: channel.Value,
                            Description: Clean(expense.Description)));
                }
                else
                {
                    collector.Convert("SiteProjectExpense", "مصروفات الموقع",
                        new ShadowOperationalMovement(
                            sourceRef, date,
                            ShadowMovementKind.ExpensePayment, expense.Amount,
                            ProjectRef: projectRef,
                            Channel: channel.Value,
                            CounterAccountCode:
                                (expense.Category ?? string.Empty).Contains("رسوم") ||
                                (expense.Category ?? string.Empty).Contains("حكومية")
                                    ? "5105"
                                    : "5104",
                            Description: Clean(expense.Description)));
                }
            }

            // ----- مستخلصات المقاولين -----
            var certificates = db.ProgressCertificates.AsNoTracking()
                .Where(c => c.MeasurementDate >= from &&
                            c.MeasurementDate < toExclusive)
                .OrderBy(c => c.MeasurementDate).ThenBy(c => c.Id)
                .Select(c => new
                {
                    c.Id, c.AgreementId, c.Number, c.MeasurementDate,
                    c.State, c.GrossPeriodAmount, c.RetentionAmount,
                    c.AdvanceRecoveryAmount, c.DeductionsAmount,
                    c.NetPayableAmount
                })
                .ToList();
            foreach (var certificate in certificates)
            {
                var sourceRef = $"PC-{certificate.Id}";
                if (certificate.State == ProgressCertificateStates.Draft)
                {
                    collector.Exclude("ProgressCertificate", "مستخلصات المقاولين", sourceRef,
                        "مستخلص مسودة؛ الالتزام ينشأ عند الاعتماد فقط.");
                    continue;
                }
                if (certificate.State == ProgressCertificateStates.Reversed)
                {
                    collector.Block("ProgressCertificate", "مستخلصات المقاولين", sourceRef,
                        "مستخلص معكوس بإشعار دائن؛ توليد قيد العكس الظلي وربطه بأصله قرار غير موقّع.");
                    continue;
                }
                if (certificate.State != ProgressCertificateStates.Approved)
                {
                    collector.Block("ProgressCertificate", "مستخلصات المقاولين", sourceRef,
                        $"مستخلص بحالة غير معروفة «{Clean(certificate.State) ?? "غير مصرّحة"}»؛ لا يُعامل معتمدًا بالتخمين.");
                    continue;
                }
                if (!agreements.TryGetValue(certificate.AgreementId, out var agreement))
                {
                    collector.Block("ProgressCertificate", "مستخلصات المقاولين", sourceRef,
                        "مستخلص معتمد بلا اتفاق مقاول مقروء؛ الطرف والمشروع غير معروفين.");
                    continue;
                }
                if (agreement.PaidBy == SiteExpensePaidBy.ClientDirect)
                {
                    collector.Exclude("ProgressCertificate", "مستخلصات المقاولين", sourceRef,
                        "مستخلص يدفعه العميل للمقاول مباشرة؛ لا التزام مقاول على المكتب.");
                    continue;
                }
                collector.Convert("ProgressCertificate", "مستخلصات المقاولين",
                    new ShadowOperationalMovement(
                        sourceRef,
                        DateOnly.FromDateTime(certificate.MeasurementDate),
                        ShadowMovementKind.ContractorExtract,
                        certificate.GrossPeriodAmount,
                        SupplierRef: $"SUP-{agreement.SupplierOrContractorId}",
                        ProjectRef: SiteProjectRef(agreement.ProjectId),
                        ContractRef: $"AGR-{agreement.Id}",
                        Description: $"مستخلص رقم {certificate.Number}",
                        RetentionAmount: certificate.RetentionAmount,
                        DeductionAmount: certificate.DeductionsAmount,
                        NetPayable: certificate.NetPayableAmount,
                        AdvanceRecoveryAmount: certificate.AdvanceRecoveryAmount));
            }

            // ----- مصادر مرآة/مكوّن: تُعدّ وتُستبعد مجمّعة -----
            collector.Summarize("ContractorCertificateInvoice",
                "فواتير المستخلصات",
                "فاتورة مستخلص مستقلة؛ الالتزام مرة واحدة من المستخلص المعتمد.",
                blocked: false,
                count: db.ContractorCertificateInvoices.AsNoTracking()
                    .Count(i => i.IssueDate >= from && i.IssueDate < toExclusive &&
                                i.Kind == CertificateInvoiceKinds.CertificateInvoice));
            collector.Summarize("ContractorCertificateInvoice",
                "فواتير المستخلصات",
                "إشعار دائن مستخلص؛ قيد العكس الظلي قرار غير موقّع.",
                blocked: true,
                count: db.ContractorCertificateInvoices.AsNoTracking()
                    .Count(i => i.IssueDate >= from && i.IssueDate < toExclusive &&
                                i.Kind == CertificateInvoiceKinds.CreditNote));
            collector.Summarize("RetentionEvent", "أحداث الاحتجاز",
                "احتجاز داخل قيد مستخلصه، وإفراجه إعادة تصنيف داخل رقابي الموردين بلا حركة GL.",
                blocked: false,
                count: db.RetentionEvents.AsNoTracking()
                    .Count(e => e.OccurredAtUtc >= from && e.OccurredAtUtc < toExclusive &&
                                e.Kind != RetentionEventKinds.WithholdingReversed));
            collector.Summarize("RetentionEvent", "أحداث الاحتجاز",
                "عكس احتجاز بإشعار دائن؛ قيد العكس الظلي قرار غير موقّع.",
                blocked: true,
                count: db.RetentionEvents.AsNoTracking()
                    .Count(e => e.OccurredAtUtc >= from && e.OccurredAtUtc < toExclusive &&
                                e.Kind == RetentionEventKinds.WithholdingReversed));
            collector.Summarize("CertificatePaymentAllocation",
                "تخصيصات دفعات المستخلصات",
                "تخصيص دفعة قائمة؛ النقد من دفعة المورد نفسها ونوعها من التخصيص.",
                blocked: false,
                count: db.CertificatePaymentAllocations.AsNoTracking()
                    .Count(a => a.OccurredAtUtc >= from && a.OccurredAtUtc < toExclusive));
            collector.Summarize("SupervisionFeeAccrual",
                "سجل استحقاق أتعاب الإشراف",
                "سجل إلحاقي بفروق؛ مصدر الظلي مرآته على حساب العميل حتى لا يتضاعف الاستحقاق.",
                blocked: false,
                count: db.SupervisionFeeAccruals.AsNoTracking()
                    .Count(a => a.CreatedAt >= from && a.CreatedAt < toExclusive));
            collector.Summarize("SupervisionFeeCollection",
                "ربط تحصيلات الإشراف",
                "ربط تحصيل قائم بعقد إشراف؛ النقد من حركة العميل نفسها.",
                blocked: false,
                count: db.SupervisionFeeCollections.AsNoTracking()
                    .Count(c => c.UpdatedAtUtc >= from && c.UpdatedAtUtc < toExclusive));
            collector.Summarize("ChangeOrder", "أوامر التغيير",
                "أمر تغيير بلا التزام بذاته؛ أتعابه بمرآة الاستحقاق وتكلفته بمستند لاحق.",
                blocked: false,
                count: db.ChangeOrders.AsNoTracking()
                    .Count(c => c.CreatedAtUtc >= from && c.CreatedAtUtc < toExclusive));

            // ----- مصادر معلّقة بقرار غير موقّع: تُعدّ وتُعلن -----
            var contractPayments = db.ContractPayments.AsNoTracking()
                .Where(p => p.PaymentDate >= from && p.PaymentDate < toExclusive)
                .Select(p => new { p.ID, p.TransactionId })
                .ToList();
            collector.Summarize("ContractPayment", "دفعات العقود",
                "دفعة عقد مربوطة بحركة عميل؛ مرآة تُقرأ من مصدرها.",
                blocked: false,
                count: contractPayments.Count(p => p.TransactionId is not null));
            collector.Summarize("ContractPayment", "دفعات العقود",
                "دفعة عقد بلا هوية مورد/مقاول مربوطة وبلا مرآة؛ ربط الطرف قرار غير موقّع.",
                blocked: true,
                count: contractPayments.Count(p => p.TransactionId is null));

            var reservationPayments = db.MaterialReservationPayments.AsNoTracking()
                .Where(p => p.Date >= from && p.Date < toExclusive)
                .Select(p => new { p.Id, p.Payer })
                .ToList();
            collector.Summarize("MaterialReservationPayment",
                "دفعات حجز الخامات",
                "حجز دفعه العميل مباشرة؛ لا خزينة مكتب.",
                blocked: false,
                count: reservationPayments.Count(
                    p => p.Payer == MaterialReservationPayer.ClientDirect));
            collector.Summarize("MaterialReservationPayment",
                "دفعات حجز الخامات",
                "دفع حجز خامة نيابة عن العميل: مسترد عميل أم دفعة مقدمة لمورد حتى التنفيذ — قرار غير موقّع.",
                blocked: true,
                count: reservationPayments.Count(
                    p => p.Payer == MaterialReservationPayer.OfficeOnBehalf));

            collector.Summarize("ServiceProviderPayment",
                "مدفوعات مقدمي الخدمة",
                "مدفوع مقدم خدمة ملغي؛ خارج أي حساب.",
                blocked: false,
                count: db.ServiceProviderPayments.AsNoTracking()
                    .Count(p => p.PaidDate >= from && p.PaidDate < toExclusive &&
                                p.Status == ServiceProviderConstants.PaymentCancelled));
            collector.Summarize("ServiceProviderPayment",
                "مدفوعات مقدمي الخدمة",
                "مدفوع مقدم خدمة بلا أثر محاسبي تلقائي بقرار موثّق في النموذج؛ إثباته قيد مستقل بقرار المكتب.",
                blocked: true,
                count: db.ServiceProviderPayments.AsNoTracking()
                    .Count(p => p.PaidDate >= from && p.PaidDate < toExclusive &&
                                p.Status != ServiceProviderConstants.PaymentCancelled));

            collector.Summarize("PartnerCurrentEntry", "الحسابات الجارية للشركاء",
                "حساب جارٍ شريك (ربح/خسارة/مسحوبات/مقابل عمل/رأس مال): قيوده الظلية وقوائمه مبنية (مهمة 74)؛ ربط مصدر التشغيل هنا وتفعيله قرار غير موقّع.",
                blocked: true,
                count: db.PartnerCurrentEntries.AsNoTracking()
                    .Count(e => e.EntryDate >= from && e.EntryDate < toExclusive));
            collector.Summarize("PartnerDistribution", "توزيعات الشركاء",
                "توزيع أرباح شركاء؛ قيد التوزيع الظلي مبني (مهمة 74) وتفعيل مصدر التشغيل قرار غير موقّع.",
                blocked: true,
                count: db.PartnerDistributions.AsNoTracking()
                    .Count(d => d.DistributionDate >= from &&
                                d.DistributionDate < toExclusive));

            collector.Summarize("OwnersCharge", "مطالبات اتحاد الملاك",
                "مطالبة ملغاة؛ خارج صندوق الاتحاد.",
                blocked: false,
                count: db.OwnersCharges.AsNoTracking()
                    .Count(c => c.DueDate >= from && c.DueDate < toExclusive &&
                                c.Status == OwnersUnionConstants.ChargeCancelled));
            collector.Summarize("OwnersCharge", "مطالبات اتحاد الملاك",
                "مطالبة اتحاد ملاك لصندوق الاتحاد لا للمكتب؛ فصل الصندوق في الظلي قرار غير موقّع.",
                blocked: true,
                count: db.OwnersCharges.AsNoTracking()
                    .Count(c => c.DueDate >= from && c.DueDate < toExclusive &&
                                c.Status != OwnersUnionConstants.ChargeCancelled));
            collector.Summarize("OwnersPayment", "تحصيلات اتحاد الملاك",
                "تحصيل اتحاد ملاك لصندوقه لا لخزينة المكتب؛ فصل الصندوق قرار غير موقّع.",
                blocked: true,
                count: db.OwnersPayments.AsNoTracking()
                    .Count(p => p.PaidAt >= from && p.PaidAt < toExclusive));
            collector.Summarize("OwnersExpense", "مصروفات اتحاد الملاك",
                "مصروف اتحاد ملغى؛ خارج صندوق الاتحاد.",
                blocked: false,
                count: db.OwnersExpenses.AsNoTracking()
                    .Count(e => e.ExpenseDate >= from && e.ExpenseDate < toExclusive &&
                                e.Status == OwnersUnionConstants.ExpenseCancelled));
            collector.Summarize("OwnersExpense", "مصروفات اتحاد الملاك",
                "مصروف اتحاد ملاك من صندوقه؛ فصل الصندوق قرار غير موقّع.",
                blocked: true,
                count: db.OwnersExpenses.AsNoTracking()
                    .Count(e => e.ExpenseDate >= from && e.ExpenseDate < toExclusive &&
                                e.Status != OwnersUnionConstants.ExpenseCancelled));

            // ----- مصادر خطة 4 اللاحقة: تُعدّ ولا تسقط صامتًا -----
            // افتتاحي صندوق بمحضر مالٌ حقيقي، لكن موضعه (ظلي
            // مكتب أم دفتر اتحاد منفصل) قرار فصل غير موقّع.
            collector.Summarize("Plan4OwnersFundOpeningRecord",
                "افتتاحيات صناديق الاتحاد",
                "افتتاحي صندوق اتحاد بمحضر؛ فصل صندوق الاتحاد عن ظلي المكتب قرار غير موقّع.",
                blocked: true,
                count: db.Plan4OwnersFundOpeningRecords.AsNoTracking()
                    .Count(e => e.OpeningDate >= options.From &&
                                e.OpeningDate <= options.To));
            // إشعار تصحيح الرسوم سند فرق: أثره في المطالبة
            // التكميلية/المخفّضة عند التطبيق، وقبل التطبيق لا
            // أثر؛ في الحالين لا قيد مستقل حتى لا يتضاعف الفرق.
            collector.Summarize("Plan4OwnersFeeCorrectionNotice",
                "إشعارات تصحيح رسوم الاتحاد",
                "إشعار تصحيح رسوم؛ أثره في المطالبة نفسها عند تطبيقه ولا قيد مستقل له.",
                blocked: false,
                count: db.Plan4OwnersFeeCorrectionNotices.AsNoTracking()
                    .Count(e => e.NoticeDate >= options.From &&
                                e.NoticeDate <= options.To));
            // إشعار دفع البوابة للتحقق فقط؛ النقد يدخل بمستند
            // اعتماد المكتب الداخلي وحده.
            collector.Summarize("Plan4PortalPaymentNotificationEntity",
                "إشعارات دفع البوابة",
                "إشعار دفع عميل بلا أثر قيدي حتى اعتماد المكتب بمستنده الداخلي؛ لا نقد مكرر.",
                blocked: false,
                count: db.Plan4PortalPaymentNotifications.AsNoTracking()
                    .Count(e => e.PaidOn >= options.From &&
                                e.PaidOn <= options.To));

            // مصادر مال مصنّفة لا يقرأها هذا المحول تلقائيًا
            // بعد (موجة 5): تُعدّ محظورة معلنة في نافذتها بدل
            // غيابها الصامت الذي كان يجعل «مكتمل» ادعاءً ناقصًا.
            // قيود الاتحاد تُبنى في بانٍ ظلي منفصل (مهمة 60)،
            // وربطها بدفتر ظلي المكتب وفصل الصندوق قرار غير
            // موقّع؛ وETA/الرواتب لحظة اعترافهما قرار كذلك.
            const string ownersUnread =
                "مستند صندوق اتحاد يُبنى في ظلي الاتحاد المنفصل ولا يقرأه محول ظلي المكتب تلقائيًا؛ فصل الصندوق وربط الدفترين قرار غير موقّع.";
            collector.Summarize("Plan4OwnersClaim", "مطالبات وحدات الاتحاد",
                ownersUnread, blocked: true,
                count: db.Plan4OwnersClaims.AsNoTracking()
                    .Count(e => e.IssuedDate >= options.From &&
                                e.IssuedDate <= options.To &&
                                !e.IsCancelled));
            collector.Summarize("Plan4OwnersReceipt", "إيصالات الاتحاد",
                ownersUnread, blocked: true,
                count: db.Plan4OwnersReceipts.AsNoTracking()
                    .Count(e => e.ReceiptDate >= options.From &&
                                e.ReceiptDate <= options.To));
            collector.Summarize("Plan4OwnersReceiptAllocation",
                "تخصيصات إيصالات الاتحاد",
                ownersUnread, blocked: true,
                count: db.Plan4OwnersReceiptAllocations.AsNoTracking()
                    .Count(e => e.AllocationDate >= options.From &&
                                e.AllocationDate <= options.To &&
                                !e.IsReversed));
            collector.Summarize("Plan4OwnersFundExpense",
                "مصروفات صناديق الاتحاد",
                ownersUnread, blocked: true,
                count: db.Plan4OwnersFundExpenses.AsNoTracking()
                    .Count(e => e.ExpenseDate >= options.From &&
                                e.ExpenseDate <= options.To));
            collector.Summarize("Plan4OwnersFundTransfer",
                "تحويلات صناديق الاتحاد",
                ownersUnread, blocked: true,
                count: db.Plan4OwnersFundTransfers.AsNoTracking()
                    .Count(e => e.TransferDate >= options.From &&
                                e.TransferDate <= options.To));
            collector.Summarize("Plan4OwnersAdvanceRefund",
                "رد دفعات مقدمة اتحاد",
                ownersUnread, blocked: true,
                count: db.Plan4OwnersAdvanceRefunds.AsNoTracking()
                    .Count(e => e.RefundDate >= options.From &&
                                e.RefundDate <= options.To));
            collector.Summarize("Plan4OwnersManagementFeeBridge",
                "جسور أتعاب إدارة الاتحاد",
                "جسر أتعاب إدارة مسجل بقيد ظلي اتحاد؛ إدخاله دفتر ظلي المكتب تلقائيًا بلا ازدواج مع مصروف الصندوق قرار ربط غير موقّع.",
                blocked: true,
                count: db.Plan4OwnersManagementFeeBridges.AsNoTracking()
                    .Count(e => e.BridgeDate >= options.From &&
                                e.BridgeDate <= options.To));
            collector.Summarize("Plan4OwnersVendorInvoice",
                "فواتير موردي الاتحاد",
                ownersUnread, blocked: true,
                count: db.Plan4OwnersVendorInvoices.AsNoTracking()
                    .Count(e => e.InvoiceDate >= options.From &&
                                e.InvoiceDate <= options.To));
            collector.Summarize("Plan4OwnersBankStatementLine",
                "سطور كشف بنك الاتحاد",
                ownersUnread, blocked: true,
                count: db.Plan4OwnersBankStatementLines.AsNoTracking()
                    .Count(e => e.LineDate >= options.From &&
                                e.LineDate <= options.To));
            collector.Summarize("Plan4EtaDocumentEntity",
                "مستندات الفاتورة الإلكترونية",
                "مستند إلكتروني ضريبي؛ لحظة الاعتراف بالإيراد/الضريبة وربطه بمستنده التشغيلي قرار غير موقّع، فلا قيد تلقائي ولا ازدواج مع مصدره.",
                blocked: true,
                count: db.Plan4EtaDocuments.AsNoTracking()
                    .Count(e => e.CreatedAtUtc >= from &&
                                e.CreatedAtUtc < toExclusive));
            collector.Summarize("Plan4HrPayrollRunEntity",
                "مسيرات الرواتب",
                "مسير رواتب ظلي؛ أساس الاعتراف استحقاقًا أم نقديًا قرار غير موقّع حتى لا يتضاعف مصروف الرواتب مع مصروفه النقدي.",
                blocked: true,
                count: db.Plan4HrPayrollRuns.AsNoTracking()
                    .Count(e =>
                        (e.PeriodFrom != null && e.PeriodTo != null &&
                         e.PeriodFrom <= options.To &&
                         e.PeriodTo >= options.From) ||
                        (e.PeriodFrom == null &&
                         e.CreatedAtUtc >= from &&
                         e.CreatedAtUtc < toExclusive)));
        }

        // ---------- اللقطة التشغيلية (تجميع مباشر مستقل) ----------

        private static IReadOnlyList<OperationalBalanceLine> AggregateOperational(
            IReadOnlyList<ShadowOperationalMovement> movements,
            IReadOnlyList<ShadowPostingRule> rules)
        {
            var balances = new Dictionary<string, decimal>(StringComparer.Ordinal);
            void Add(string code, decimal signed) =>
                balances[code] = balances.GetValueOrDefault(code) + signed;
            string CashOf(ShadowPostingRule rule, ShadowCashChannel channel) =>
                channel switch
                {
                    ShadowCashChannel.Bank => rule.BankAccountCode,
                    ShadowCashChannel.Wallet => rule.WalletAccountCode,
                    _ => rule.CashAccountCode
                };

            foreach (var movement in movements)
            {
                var rule = rules.FirstOrDefault(r => r.Kind == movement.Kind &&
                    r.EffectiveFrom <= movement.Date &&
                    (r.EffectiveTo is null || movement.Date < r.EffectiveTo.Value));
                if (rule is null) continue;

                var amount = movement.Amount;
                var cash = CashOf(rule, movement.Channel);
                var counter = string.IsNullOrWhiteSpace(movement.CounterAccountCode)
                    ? null
                    : movement.CounterAccountCode.Trim();

                switch (movement.Kind)
                {
                    case ShadowMovementKind.ClientFeeAccrual:
                        Add(rule.DebitAccountCode, amount);
                        Add(counter ?? rule.CreditAccountCode, -amount);
                        break;
                    case ShadowMovementKind.ClientReceipt:
                    case ShadowMovementKind.ClientAdvance:
                        Add(cash, amount);
                        Add(rule.CreditAccountCode, -amount);
                        break;
                    case ShadowMovementKind.ClientRecoverableExpense:
                    case ShadowMovementKind.SupplierAdvance:
                        Add(rule.DebitAccountCode, amount);
                        Add(cash, -amount);
                        break;
                    case ShadowMovementKind.SupplierInvoice:
                        Add(counter ?? rule.DebitAccountCode, amount);
                        Add(rule.CreditAccountCode, -amount);
                        break;
                    case ShadowMovementKind.SupplierPayment:
                        Add(rule.DebitAccountCode, amount);
                        Add(cash, -amount);
                        break;
                    case ShadowMovementKind.TreasuryReceipt:
                        if (counter is not null)
                        {
                            Add(cash, amount);
                            Add(counter, -amount);
                        }
                        break;
                    case ShadowMovementKind.TreasuryPayment:
                    case ShadowMovementKind.ExpensePayment:
                        Add(counter ?? rule.DebitAccountCode, amount);
                        Add(cash, -amount);
                        break;
                    case ShadowMovementKind.TreasuryTransfer:
                        if (movement.DestinationChannel is { } destination)
                        {
                            Add(CashOf(rule, destination), amount);
                            Add(cash, -amount);
                        }
                        break;
                    case ShadowMovementKind.ContractorExtract:
                        Add(counter ?? rule.DebitAccountCode, amount);
                        Add(rule.CreditAccountCode,
                            -(amount - movement.RetentionAmount -
                              movement.DeductionAmount -
                              movement.AdvanceRecoveryAmount));
                        Add(rule.RetentionAccountCode ?? rule.CreditAccountCode,
                            -movement.RetentionAmount);
                        if (rule.DeductionAccountCode is not null)
                            Add(rule.DeductionAccountCode,
                                -movement.DeductionAmount);
                        if (rule.AdvanceRecoveryAccountCode is not null)
                            Add(rule.AdvanceRecoveryAccountCode,
                                -movement.AdvanceRecoveryAmount);
                        break;
                }
            }

            return balances
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new OperationalBalanceLine(pair.Key, pair.Value))
                .ToList();
        }

        // ---------- أدوات تصنيف صريحة ----------

        /// <summary>
        /// قناة النقد من نص طريقة الدفع/الحساب: بنك وشيك وتحويل
        /// بنكيًا، ومحفظة محفظةً، ونقد وكاش وخزينة خزينةً.
        /// العهدة ترجع لا شيء دائمًا ولو صرّح المستدعي
        /// افتراضيًا: حسابها قرار معلّق لا تخمين قناة. وما عداه
        /// (فيزا، فارغ) يرجع الافتراضي المصرّح أو لا شيء.
        /// </summary>
        private static ShadowCashChannel? ChannelOf(
            string? text, ShadowCashChannel? declaredDefault)
        {
            var value = text ?? string.Empty;
            if (value.Contains("عهدة")) return null;
            if (value.Contains("محفظة")) return ShadowCashChannel.Wallet;
            if (value.Contains("بنك") || value.Contains("شيك") ||
                value.Contains("تحويل"))
                return ShadowCashChannel.Bank;
            if (value.Contains("نقد") || value.Contains("كاش") ||
                value.Contains("خزينة"))
                return ShadowCashChannel.Cash;
            return declaredDefault;
        }

        /// <summary>قناة حساب خزينة مسجل باسمه الرسمي أو نصه.</summary>
        private static ShadowCashChannel? TreasuryChannel(string? account) =>
            ChannelOf(account, declaredDefault: null);

        /// <summary>
        /// الحساب المقابل لمصدر إيداع مباشر معروف من قائمة
        /// الشاشة القائمة؛ قرض/تحويل خارجي/أخرى بلا مقابل
        /// مصرّح فيرجع لا شيء ويُحظر المستند بقراره المعلّق.
        /// </summary>
        private static string? DepositCounter(string? source)
        {
            var value = source ?? string.Empty;
            if (value.Contains("رأس مال")) return "3101";
            if (value.Contains("إيرادات متنوعة")) return "4104";
            return null;
        }

        /// <summary>الحساب المقابل لوجهة سحب مباشر معروفة من قائمة الشاشة.</summary>
        private static string? WithdrawalCounter(string? destination)
        {
            var value = destination ?? string.Empty;
            if (value.Contains("شخصية للمالك")) return "3103";
            if (value.Contains("نثرية")) return "5107";
            return null;
        }

        private static string? ExpenseCounter(string? category)
        {
            var value = category ?? string.Empty;
            if (value.Contains("إيجار") || value.Contains("ايجار"))
                return "5102";
            if (value.Contains("راتب") || value.Contains("رواتب") ||
                value.Contains("أجر") || value.Contains("اجور") ||
                value.Contains("أجور"))
                return "5101";
            if (value.Contains("مرافق") || value.Contains("كهرباء") ||
                value.Contains("مياه") || value.Contains("إنترنت") ||
                value.Contains("انترنت") || value.Contains("اتصالات"))
                return "5103";
            return null;
        }

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static OperationalShadowResult Fatal(
            DateOnly from, DateOnly to, IReadOnlyList<string> errors) =>
            new(from, to, 0,
                Array.Empty<GlJournalEntry>(),
                new Dictionary<string, IReadOnlyList<string>>(),
                Array.Empty<OperationalShadowSkip>(),
                Array.Empty<OperationalBalanceLine>(),
                ReconciliationProof.Prove(
                    (GlLedger?)null, Array.Empty<OperationalBalanceLine>(), to),
                errors);
    }
}
