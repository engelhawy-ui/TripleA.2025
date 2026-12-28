// Plan4 — مهمتا 42 و43 (تنفيذ فعلي): تطبيق مسودات BOQ
// المولّدة (أمر تغيير معتمد بسلسلة رسم/RFI، أو حصر CAD
// بدفتر أسعار) على اتفاق مقاول قائم عبر ContractorBoqService
// نفسه بتحققاته وصلاحياته، فلا مسار حفظ موازٍ ولا إعادة
// كتابة يدوية للكمية/السعر. إعادة التطبيق آمنة: البنود
// الموجودة بأكوادها الحتمية تُتخطى قبل الحفظ فلا تتكرر،
// وفشل بند واحد يُعلن ويُستكمل الباقي بلا إخفاء. التتبع
// من القاعدة يصل أمر التغيير ببنود BOQ والمستخلصات
// المعتمدة التي قاستها. لا رقم يُعدَّل هنا أبدًا.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Plan4.Drawings;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew.Services.Plan4.SiteControl
{
    /// <summary>
    /// نتيجة تطبيق مسودات BOQ على اتفاق: أُضيف/تُخطي/مشاكل،
    /// وبنود قائمة صُححت تسمية مصدرها إلى «حصر CAD» بلا
    /// تغيير أي رقم (RelabeledBoqLineIds).
    /// </summary>
    public sealed record BoqApplyResult(
        IReadOnlyList<int> AddedBoqLineIds,
        IReadOnlyList<string> SkippedCodes,
        IReadOnlyList<string> Issues)
    {
        public bool HasIssues => Issues.Count > 0;

        public IReadOnlyList<int> RelabeledBoqLineIds { get; init; } =
            Array.Empty<int>();
    }

    public static class SiteChainBoqService
    {
        /// <summary>
        /// مهمة 42: أمر تغيير معتمد (+ رسم حالي معتمد وRFI
        /// مغلق إن مُرّرا) ← بنود BOQ محفوظة على الاتفاق
        /// بمصدر أمر التغيير وأثر الرسم/RFI في مصدر السعر.
        /// الاتفاق يجب أن يكون على مشروع الأمر نفسه.
        /// </summary>
        public static async Task<BoqApplyResult>
            ApplyChangeOrderAsync(
                AppDbContext db,
                int agreementId,
                int changeOrderId,
                BoqActor actor,
                ControlledRevisionSnapshot? drawing = null,
                SiteControlItem? rfi = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            var issues = new List<string>();
            var agreement = await db.ContractorAgreements
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == agreementId);
            if (agreement is null)
                return Empty($"لا يوجد اتفاق مقاول برقم {agreementId}.");
            var order = await db.ChangeOrders.AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == changeOrderId);
            if (order is null)
                return Empty(
                    $"لا يوجد أمر تغيير برقم {changeOrderId}.");
            if (order.ProjectId != agreement.ProjectId)
                return Empty(
                    "الاتفاق على مشروع آخر غير مشروع أمر التغيير؛ "
                    + "لا تُخلط بنود مشروعين في اتفاق واحد.");
            var orderLines = await db.ChangeOrderLines
                .AsNoTracking()
                .Where(l => l.ChangeOrderId == changeOrderId)
                .ToListAsync();
            var existing = await db.BoqLines.AsNoTracking()
                .Where(b => b.AgreementId == agreementId)
                .ToListAsync();
            var built = SiteChainLink.BuildBoqDrafts(
                order, orderLines, existing, drawing, rfi);
            issues.AddRange(built.Issues);
            var applied = await ApplyDraftsAsync(
                db, agreementId, built.Drafts, actor);
            issues.AddRange(applied.Issues);
            return new BoqApplyResult(
                applied.AddedBoqLineIds,
                built.SkippedCodes
                    .Concat(applied.SkippedCodes)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList().AsReadOnly(),
                issues.AsReadOnly());
        }

        /// <summary>
        /// مهمة 43: حصر CAD ← مسودات BOQ بدفتر الأسعار
        /// والرسم المضبوط ← بنود محفوظة على اتفاق المشروع.
        /// سعر تغيّر بعد الحساب يُعلن ويبقى رقم الحصر كما هو.
        /// </summary>
        public static async Task<BoqApplyResult> ApplyCadAsync(
            AppDbContext db,
            int agreementId,
            IEnumerable<QuantityCalculatorService.EstimateLine>
                estimateLines,
            IEnumerable<PriceBookService.PriceBookItem> priceBookItems,
            BoqActor actor,
            ControlledRevisionSnapshot? drawing = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            var existing = await db.BoqLines.AsNoTracking()
                .Where(b => b.AgreementId == agreementId)
                .ToListAsync();
            var built = CadBoqDraftLink.Build(
                estimateLines, priceBookItems, existing, drawing);
            var applied = await ApplyDraftsAsync(
                db, agreementId, built.Drafts, actor);
            var (relabeled, relabelIssues) =
                await RelabelLegacyCadLinesAsync(
                    db, existing, built.SkippedCodes, actor);
            return new BoqApplyResult(
                applied.AddedBoqLineIds,
                built.SkippedCodes
                    .Concat(applied.SkippedCodes)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList().AsReadOnly(),
                built.Issues.Concat(applied.Issues)
                    .Concat(relabelIssues)
                    .ToList().AsReadOnly())
            {
                RelabeledBoqLineIds = relabeled,
            };
        }

        /// <summary>
        /// بنود CAD حُفظت قبل المصدر المخصص بمصدر «عقد/اتفاق
        /// أصلي» وكود CAD- حتمي وأثر «حصر CAD» في مصدر
        /// السعر: عند إعادة الحفظ نفسه تُصحَّح التسمية إلى
        /// «حصر CAD» عبر ContractorBoqService.UpdateBoqLineAsync
        /// بصلاحياته وقاعدة تجميد المستخلص المعتمد، وبنفس
        /// الكمية والسعر والبيان حرفيًا — لا رقم يتغير ولا
        /// بند يتكرر. بند مجمّد بمستخلص معتمد يُعلن ويبقى
        /// كما هو، وبند بلا أثر CAD لا يُمس.
        /// </summary>
        private static async Task<(
            IReadOnlyList<int> Relabeled,
            IReadOnlyList<string> Issues)>
            RelabelLegacyCadLinesAsync(
                AppDbContext db,
                IReadOnlyList<BoqLine> existing,
                IReadOnlyList<string> skippedCodes,
                BoqActor actor)
        {
            var relabeled = new List<int>();
            var issues = new List<string>();
            var skipped = skippedCodes.ToHashSet(
                StringComparer.OrdinalIgnoreCase);
            var service = new ContractorBoqService(db);
            foreach (var line in existing)
            {
                string code = (line.Code ?? string.Empty).Trim();
                if (!skipped.Contains(code)
                    || line.SourceKind != BoqLineSources.Contract
                    || !code.StartsWith(
                        "CAD-", StringComparison.OrdinalIgnoreCase)
                    || line.ChangeOrderId.HasValue
                    || string.IsNullOrWhiteSpace(line.PriceSource)
                    || !line.PriceSource.Contains(
                        "حصر CAD", StringComparison.Ordinal))
                    continue;
                try
                {
                    await service.UpdateBoqLineAsync(
                        line.Id,
                        new BoqLineInput
                        {
                            Code = line.Code,
                            Description = line.Description,
                            Unit = line.Unit,
                            ContractQuantity =
                                line.ContractQuantity,
                            UnitPrice = line.UnitPrice,
                            SourceKind = BoqLineSources.Cad,
                            ChangeOrderId = null,
                            PriceSource = line.PriceSource,
                        },
                        actor);
                    relabeled.Add(line.Id);
                }
                catch (ContractorBoqException ex)
                {
                    issues.Add(
                        $"بند «{line.Description}» بقي بمصدره "
                        + "القديم ولم يُصحَّح إلى حصر CAD: "
                        + ex.Message);
                }
            }
            return (relabeled.AsReadOnly(), issues.AsReadOnly());
        }

        /// <summary>
        /// حفظ مسودات جاهزة على اتفاق عبر خدمة BOQ القائمة
        /// بندًا بندًا؛ كود موجود أصلًا على الاتفاق يُتخطى
        /// (إعادة تطبيق بلا تكرار)، ورفض بند يُعلن بسببه.
        /// </summary>
        public static async Task<BoqApplyResult> ApplyDraftsAsync(
            AppDbContext db,
            int agreementId,
            IEnumerable<BoqLineInput> drafts,
            BoqActor actor)
        {
            ArgumentNullException.ThrowIfNull(db);
            var added = new List<int>();
            var skipped = new List<string>();
            var issues = new List<string>();
            var existingCodes = (await db.BoqLines.AsNoTracking()
                    .Where(b => b.AgreementId == agreementId
                        && b.Code != null)
                    .Select(b => b.Code!)
                    .ToListAsync())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var service = new ContractorBoqService(db);
            foreach (var draft in drafts
                         ?? Enumerable.Empty<BoqLineInput>())
            {
                string code = (draft.Code ?? string.Empty).Trim();
                if (code.Length > 0 && existingCodes.Contains(code))
                {
                    skipped.Add(code);
                    continue;
                }
                try
                {
                    var line = await service.AddBoqLineAsync(
                        agreementId, draft, actor);
                    added.Add(line.Id);
                    if (code.Length > 0)
                        existingCodes.Add(code);
                }
                catch (Exception ex) when (
                    ex is ContractorBoqException
                        or InvalidOperationException)
                {
                    skipped.Add(code);
                    issues.Add(
                        $"بند «{draft.Description}» لم يُحفظ: "
                        + ex.Message);
                }
            }
            return new BoqApplyResult(
                added.AsReadOnly(), skipped.AsReadOnly(),
                issues.AsReadOnly());
        }

        /// <summary>
        /// تتبع سلسلة أمر تغيير من القاعدة حتى المستخلص
        /// المعتمد: بنود BOQ المرتبطة وقياساتها وحالتها.
        /// </summary>
        public static async Task<SiteChainTrace> TraceFromDbAsync(
            AppDbContext db,
            int changeOrderId,
            ControlledRevisionSnapshot? drawing = null,
            SiteControlItem? rfi = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            var order = await db.ChangeOrders.AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == changeOrderId)
                ?? throw new InvalidOperationException(
                    $"لا يوجد أمر تغيير برقم {changeOrderId}.");
            var boq = await db.BoqLines.AsNoTracking()
                .Where(b => b.ChangeOrderId == changeOrderId)
                .ToListAsync();
            var agreementIds = boq.Select(b => b.AgreementId)
                .Distinct().ToList();
            var certificates = await db.ProgressCertificates
                .AsNoTracking()
                .Where(c => agreementIds.Contains(c.AgreementId))
                .ToListAsync();
            var boqIds = boq.Select(b => b.Id).ToList();
            var lines = await db.CertificateLines.AsNoTracking()
                .Where(l => boqIds.Contains(l.BoqLineId))
                .ToListAsync();
            return SiteChainLink.Trace(
                order, boq, certificates, lines, drawing, rfi);
        }

        private static BoqApplyResult Empty(string issue) => new(
            Array.Empty<int>(), Array.Empty<string>(),
            new[] { issue });
    }
}
