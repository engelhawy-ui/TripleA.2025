// Plan4 — مهمة 42: سلسلة الموقع الفعلية في حلقة واحدة:
// رسم مضبوط الإصدار + RFI مغلق بردّه ← أمر تغيير معتمد ←
// بنود BOQ بمصدر أمر التغيير ← مستخلص معتمد يقيسها.
// قبل هذا الربط كانت بنود أمر التغيير تُعاد كتابتها يدويًا
// في BOQ (خطر اختلاف كمية/سعر وتكرار البند)، ولم يكن هناك
// أثر واحد يصل المستخلص بالرسم والـRFI اللذين بدآ التغيير.
// حدود صريحة: منطق نقي بلا قاعدة بيانات ولا حفظ ولا تعديل
// أرقام — يبني مسودات BoqLineInput بنفس كمية/سعر بنود الأمر
// المعتمد حرفيًا ليحفظها ContractorBoqService القائم
// بتحققاته، ويتتبع السلسلة قراءة فقط. بند الخصم لا يتحول
// لبند BOQ موجب (ذلك قلب إشارة)؛ يُعلَن ويبقى بمساره.
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Plan4.Drawings;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew.Services.Plan4.SiteControl
{
    /// <summary>نتيجة بناء مسودات BOQ من أمر تغيير معتمد.</summary>
    public sealed record SiteChainBoqDrafts(
        IReadOnlyList<BoqLineInput> Drafts,
        IReadOnlyList<string> SkippedCodes,
        IReadOnlyList<string> Issues)
    {
        public bool HasIssues => Issues.Count > 0;
    }

    /// <summary>
    /// أثر سلسلة أمر تغيير واحد: من أين جاء (رسم/RFI)، وأين
    /// وصل (بنود BOQ ومستخلصات معتمدة قاستها)، وما ينقص.
    /// </summary>
    public sealed record SiteChainTrace(
        int ProjectId,
        int ChangeOrderId,
        int ChangeOrderNumber,
        string ChangeOrderState,
        string? RfiCode,
        string? DrawingCode,
        string? DrawingRevisionLabel,
        IReadOnlyList<int> BoqLineIds,
        IReadOnlyList<int> ApprovedCertificateIds,
        IReadOnlyList<string> Issues)
    {
        /// <summary>سلسلة مكتملة: معتمد، له بنود BOQ، وقاسه مستخلص معتمد، بلا مشاكل.</summary>
        public bool IsComplete =>
            Issues.Count == 0
            && BoqLineIds.Count > 0
            && ApprovedCertificateIds.Count > 0;
    }

    public static class SiteChainLink
    {
        /// <summary>كود حتمي لبند BOQ مولّد من بند أمر تغيير؛ إعادة البناء لا تكرره.</summary>
        public static string BoqCodeFor(int changeOrderId, int changeOrderLineId) =>
            $"CO{changeOrderId}-L{changeOrderLineId}";

        /// <summary>
        /// مسودات BOQ من بنود إضافة أمر تغيير معتمد/منفذ فقط،
        /// بنفس الكمية والسعر والوحدة. رسم مُمرَّر يجب أن يكون
        /// الحالي المعتمد وأن يطابق مرجع رسم الأمر إن وُجد،
        /// وRFI مُمرَّر يجب أن يكون مغلقًا وعلى مشروع الأمر
        /// نفسه؛ وإلا لا مسودات ومشكلة معلنة. بند موجود أصلًا
        /// بكوده الحتمي أو بمطابقة يدوية (نفس الأمر والبيان
        /// والوحدة والكمية والسعر) يُتخطى ولا يُكرَّر.
        /// </summary>
        public static SiteChainBoqDrafts BuildBoqDrafts(
            ChangeOrder order,
            IEnumerable<ChangeOrderLine>? orderLines,
            IEnumerable<BoqLine>? existingBoqLines,
            ControlledRevisionSnapshot? drawing = null,
            SiteControlItem? rfi = null)
        {
            var issues = new List<string>();
            var skipped = new List<string>();
            var drafts = new List<BoqLineInput>();

            if (order is null)
            {
                issues.Add("حدّد أمر التغيير أولًا.");
                return Result(drafts, skipped, issues);
            }
            if (!ChangeOrderStates.CountsInAdjustedEstimate(order.State))
            {
                issues.Add(
                    $"أمر التغيير {order.Number} حالته «{order.State}»؛ "
                    + "لا يدخل BOQ إلا المعتمد/المنفذ المغلق.");
                return Result(drafts, skipped, issues);
            }
            if (drawing is not null)
            {
                if (drawing.Status != ControlledRevisionStatus.Approved
                    || !drawing.IsCurrent)
                    issues.Add(
                        $"الرسم {drawing.DocumentCode} إصدار "
                        + $"{drawing.RevisionLabel} ليس الحالي المعتمد؛ "
                        + "لا يُبنى BOQ على رسم مستبدَل/غير معتمد.");
                else if (!string.IsNullOrWhiteSpace(order.DrawingReference)
                    && !string.Equals(
                        order.DrawingReference.Trim(),
                        drawing.DocumentCode,
                        StringComparison.OrdinalIgnoreCase))
                    issues.Add(
                        $"مرجع رسم أمر التغيير «{order.DrawingReference}» "
                        + $"لا يطابق الرسم المضبوط «{drawing.DocumentCode}».");
            }
            if (rfi is not null)
            {
                if (rfi.Kind != SiteItemKind.Rfi)
                    issues.Add($"البند {rfi.Code} ليس RFI.");
                else if (!string.Equals(
                        rfi.ProjectRef,
                        SiteOperationalAdapter.ProjectRefFor(order.ProjectId),
                        StringComparison.OrdinalIgnoreCase))
                    issues.Add(
                        $"الـRFI {rfi.Code} على مشروع آخر غير مشروع "
                        + "أمر التغيير.");
                else if (rfi.Status != SiteItemStatus.Closed)
                    issues.Add(
                        $"الـRFI {rfi.Code} غير مغلق برد مقبول؛ "
                        + "لا يُسعَّر تغيير على توضيح لم يُحسم.");
            }
            if (issues.Count > 0)
                return Result(drafts, skipped, issues);

            var existing = (existingBoqLines
                ?? Enumerable.Empty<BoqLine>()).ToList();
            var trace = TraceText(order, drawing, rfi);
            foreach (var line in (orderLines
                         ?? Enumerable.Empty<ChangeOrderLine>())
                     .OrderBy(l => l.SortOrder).ThenBy(l => l.Id))
            {
                if (line.ChangeOrderId != order.Id)
                {
                    issues.Add(
                        $"بند «{line.Description}» لا ينتمي لأمر "
                        + $"التغيير {order.Number}؛ تُخطي.");
                    continue;
                }
                var code = BoqCodeFor(order.Id, line.Id);
                if (line.LineKind == ChangeOrderLogic.Deduction)
                {
                    skipped.Add(code);
                    issues.Add(
                        $"بند خصم «{line.Description}» لا يتحول لبند "
                        + "BOQ موجب؛ يبقى خصمًا بمساره ولا تُقلب إشارته.");
                    continue;
                }
                if (line.Quantity <= 0m || line.UnitPrice < 0m)
                {
                    skipped.Add(code);
                    issues.Add(
                        $"بند «{line.Description}» كميته/سعره غير "
                        + "صالحين لـBOQ؛ تُخطي بلا تعديل رقم.");
                    continue;
                }
                var duplicate = existing.Any(b =>
                    string.Equals(b.Code, code,
                        StringComparison.OrdinalIgnoreCase)
                    || (b.ChangeOrderId == order.Id
                        && string.Equals(
                            (b.Description ?? string.Empty).Trim(),
                            (line.Description ?? string.Empty).Trim(),
                            StringComparison.OrdinalIgnoreCase)
                        && string.Equals(
                            (b.Unit ?? string.Empty).Trim(),
                            (line.Unit ?? string.Empty).Trim(),
                            StringComparison.OrdinalIgnoreCase)
                        && b.ContractQuantity == line.Quantity
                        && b.UnitPrice == line.UnitPrice));
                if (duplicate)
                {
                    skipped.Add(code);
                    continue;
                }
                drafts.Add(new BoqLineInput
                {
                    Code = code,
                    Description = line.Description,
                    Unit = line.Unit,
                    ContractQuantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    SourceKind = BoqLineSources.ChangeOrder,
                    ChangeOrderId = order.Id,
                    PriceSource = string.IsNullOrWhiteSpace(line.PriceSource)
                        ? trace
                        : line.PriceSource.Trim() + " — " + trace,
                });
            }
            return Result(drafts, skipped, issues);
        }

        /// <summary>
        /// تتبع سلسلة أمر تغيير حتى المستخلص: بنود BOQ المرتبطة
        /// به، والمستخلصات المعتمدة التي قاستها، وفرط قياس أي
        /// بند عن كميته التعاقدية، ومستخلص مسودة يقيسها (لا
        /// يُحتسب وصولًا). قراءة فقط؛ لا رقم يُعدَّل.
        /// </summary>
        public static SiteChainTrace Trace(
            ChangeOrder order,
            IEnumerable<BoqLine>? boqLines,
            IEnumerable<ProgressCertificate>? certificates,
            IEnumerable<CertificateLine>? certificateLines,
            ControlledRevisionSnapshot? drawing = null,
            SiteControlItem? rfi = null)
        {
            if (order is null)
                throw new ArgumentNullException(nameof(order));
            var issues = new List<string>();
            if (!ChangeOrderStates.CountsInAdjustedEstimate(order.State))
                issues.Add(
                    $"أمر التغيير {order.Number} غير معتمد "
                    + $"({order.State})؛ سلسلته لا تصل لمستخلص.");
            if (drawing is not null
                && (drawing.Status != ControlledRevisionStatus.Approved
                    || !drawing.IsCurrent))
                issues.Add(
                    $"الرسم {drawing.DocumentCode} إصدار "
                    + $"{drawing.RevisionLabel} ليس الحالي المعتمد.");
            if (rfi is not null && rfi.Status != SiteItemStatus.Closed)
                issues.Add($"الـRFI {rfi.Code} غير مغلق بعد.");

            var linked = (boqLines ?? Enumerable.Empty<BoqLine>())
                .Where(b => b.ChangeOrderId == order.Id)
                .ToList();
            if (linked.Count == 0)
                issues.Add(
                    "لا بنود BOQ مرتبطة بأمر التغيير؛ لم يصل للقياس بعد.");
            var linkedIds = linked.Select(b => b.Id).ToHashSet();

            var certs = (certificates
                ?? Enumerable.Empty<ProgressCertificate>()).ToList();
            var certById = certs.ToDictionary(c => c.Id);
            var measured = (certificateLines
                    ?? Enumerable.Empty<CertificateLine>())
                .Where(l => linkedIds.Contains(l.BoqLineId))
                .ToList();

            var approvedIds = new List<int>();
            foreach (var group in measured.GroupBy(l => l.CertificateId))
            {
                if (!certById.TryGetValue(group.Key, out var cert))
                {
                    issues.Add(
                        $"سطر قياس على مستخلص غير معروف {group.Key}.");
                    continue;
                }
                if (cert.State == ProgressCertificateStates.Approved)
                    approvedIds.Add(cert.Id);
                else if (cert.State == ProgressCertificateStates.Draft)
                    issues.Add(
                        $"مستخلص {cert.Number} مسودة يقيس بنود الأمر؛ "
                        + "لا يُحتسب حتى يُعتمد.");
            }
            if (linked.Count > 0 && approvedIds.Count == 0
                && !issues.Any(i => i.Contains("مسودة")))
                issues.Add(
                    "بنود BOQ موجودة ولم يقسها مستخلص معتمد بعد.");

            foreach (var line in linked)
            {
                var cumulative = measured
                    .Where(l => l.BoqLineId == line.Id
                        && certById.TryGetValue(
                            l.CertificateId, out var c)
                        && c.State
                            == ProgressCertificateStates.Approved)
                    .Select(l => l.CumulativeQuantity)
                    .DefaultIfEmpty(0m)
                    .Max();
                if (cumulative > line.ContractQuantity)
                    issues.Add(
                        $"بند BOQ «{line.Description}» قيس تراكميًا "
                        + $"{cumulative} فوق كميته التعاقدية "
                        + $"{line.ContractQuantity}؛ راجع القياس أو "
                        + "اعتمد تغييرًا إضافيًا، ولا يُخفَض رقم هنا.");
            }

            return new SiteChainTrace(
                order.ProjectId, order.Id, order.Number, order.State,
                rfi?.Code, drawing?.DocumentCode,
                drawing?.RevisionLabel,
                linked.Select(b => b.Id).ToList().AsReadOnly(),
                approvedIds.Distinct().OrderBy(id => id)
                    .ToList().AsReadOnly(),
                issues.AsReadOnly());
        }

        private static string TraceText(
            ChangeOrder order,
            ControlledRevisionSnapshot? drawing,
            SiteControlItem? rfi)
        {
            var parts = new List<string>
            {
                $"أمر تغيير معتمد {order.Number}",
            };
            if (drawing is not null)
                parts.Add(
                    $"رسم {drawing.DocumentCode} إصدار "
                    + $"{drawing.RevisionLabel}");
            else if (!string.IsNullOrWhiteSpace(order.DrawingReference))
                parts.Add($"رسم {order.DrawingReference.Trim()}");
            if (rfi is not null)
                parts.Add($"RFI {rfi.Code}");
            return string.Join(" — ", parts);
        }

        private static SiteChainBoqDrafts Result(
            List<BoqLineInput> drafts,
            List<string> skipped,
            List<string> issues) => new(
                drafts.AsReadOnly(), skipped.AsReadOnly(),
                issues.AsReadOnly());
    }
}
