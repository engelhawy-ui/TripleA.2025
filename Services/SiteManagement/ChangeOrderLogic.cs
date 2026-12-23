using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>إجماليات أمر تغيير: إضافة وخصم وصافٍ، تقريب لقروش عند كل بند.</summary>
    public sealed record ChangeOrderTotals(
        decimal Additions, decimal Deductions, decimal Net);

    /// <summary>حالة أمر مشتقة من أحداثه، مع تعارض اعتماد ظاهر إن وُجد.</summary>
    public sealed record DerivedChangeOrderState(
        string State,
        int EventCount,
        ChangeOrderEvent? ApprovalEvent,
        bool HasConflictingApprovals,
        bool FeeConfirmed,
        DateTime? ApprovedAtUtc);

    /// <summary>ملخص أوامر مشروع: معتمد ومعلّق وأثر مدة تراكمي.</summary>
    public sealed record ChangeOrderSummary(
        int Total, int Pending, decimal ApprovedNet,
        decimal PendingNet, int ApprovedDurationDays,
        int ConflictCount);

    /// <summary>
    /// منطق أمر التغيير النقي (بند 7): انتقالات، إجماليات،
    /// اشتقاق حالة من أحداث إلحاقية مع كشف اعتمادين متزامنين،
    /// بصمة محتوى مجمّد، وأتعاب مقترحة/مؤكدة. بلا قاعدة ولا
    /// واجهة حتى يُختبر مباشرة. لا مال تلقائي هنا أبدًا.
    /// </summary>
    public static class ChangeOrderLogic
    {
        public const string Addition = "إضافة";
        public const string Deduction = "خصم";

        private static readonly Dictionary<string, HashSet<string>> Allowed =
            new()
            {
                [ChangeOrderStates.Draft] = new()
                {
                    ChangeOrderStates.Proposed,
                    ChangeOrderStates.Cancelled
                },
                [ChangeOrderStates.Proposed] = new()
                {
                    ChangeOrderStates.Approved,
                    ChangeOrderStates.Rejected,
                    ChangeOrderStates.Cancelled,
                    ChangeOrderStates.Superseded,
                    ChangeOrderStates.Draft
                },
                [ChangeOrderStates.Approved] = new()
                {
                    ChangeOrderStates.ExecutedClosed
                },
                [ChangeOrderStates.Rejected] = new()
                {
                    ChangeOrderStates.Superseded
                },
                [ChangeOrderStates.Cancelled] = new(),
                [ChangeOrderStates.Superseded] = new(),
                [ChangeOrderStates.ExecutedClosed] = new()
            };

        public static bool IsTransitionAllowed(string? from, string? to) =>
            from != null && to != null
            && Allowed.TryGetValue(from, out var targets)
            && targets.Contains(to);

        /// <summary>قيمة بند موقّعة: خصم سالب، تقريب لقروش.</summary>
        public static decimal LineAmount(ChangeOrderLine line)
        {
            decimal raw = Math.Round(
                line.Quantity * line.UnitPrice, 2,
                MidpointRounding.AwayFromZero);
            return line.LineKind == Deduction ? -raw : raw;
        }

        public static ChangeOrderTotals Totals(
            IEnumerable<ChangeOrderLine> lines)
        {
            decimal additions = 0m, deductions = 0m;
            foreach (var line in lines)
            {
                decimal amount = LineAmount(line);
                if (amount >= 0m) additions += amount;
                else deductions += -amount;
            }
            return new ChangeOrderTotals(
                additions, deductions, additions - deductions);
        }

        /// <summary>
        /// مبلغ أتعاب الأمر بحسب نوعه المحسوم: نسبة من الصافي
        /// (قد تسلب مع أمر خصم) أو مبلغ ثابت أو صفر «لا أتعاب».
        /// فارغ إن لم يُحسم النوع بعد — لا افتراضي مخترع.
        /// </summary>
        public static decimal? FeeAmount(
            string feeKind, decimal? feePercentage,
            decimal? feeFixedAmount, decimal netTotal) => feeKind switch
        {
            ChangeOrderFeeKinds.None => 0m,
            ChangeOrderFeeKinds.Percentage => feePercentage.HasValue
                ? Math.Round(netTotal * feePercentage.Value / 100m, 2,
                    MidpointRounding.AwayFromZero)
                : null,
            ChangeOrderFeeKinds.FixedAmount => feeFixedAmount.HasValue
                ? Math.Round(feeFixedAmount.Value, 2,
                    MidpointRounding.AwayFromZero)
                : null,
            _ => null
        };

        /// <summary>هل انتهت صلاحية مقترح؟ الانتهاء بتاريخه شاملًا يومه.</summary>
        public static bool IsProposalExpired(
            string state, DateTime? expiresAt, DateTime today) =>
            state == ChangeOrderStates.Proposed
            && expiresAt.HasValue
            && expiresAt.Value.Date < today.Date;

        /// <summary>
        /// الحالة الحاكمة من الأحداث مرتبة بوقتها ثم بمعرفها
        /// (حسم تعادل حتمي بين جهازين). اعتمادان مختلفان
        /// (حدثا اعتماد بلا إلغاء بينهما — والإلغاء بعد اعتماد
        /// ممنوع أصلًا) تعارض ظاهر: الأول زمنيًا يحكم العرض
        /// والثاني باقٍ في التاريخ معلَّمًا، لا يُحسم صامتًا.
        /// </summary>
        public static DerivedChangeOrderState Derive(
            IEnumerable<ChangeOrderEvent> events, string? cachedState)
        {
            var ordered = events
                .OrderBy(e => e.OccurredAtUtc)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
            string? state = null;
            ChangeOrderEvent? approval = null;
            int approvals = 0;
            bool feeConfirmed = false;
            foreach (var e in ordered)
            {
                if (e.EventType == ChangeOrderEventTypes.Approved)
                {
                    approvals++;
                    approval ??= e;
                }
                if (e.EventType ==
                    ChangeOrderEventTypes.FeeAccrualConfirmed)
                    feeConfirmed = true;
                // حدث اعتماد ثانٍ متزامن لا يقلب حالة أغلقها
                // تنفيذ لاحق ولا يمحو الأول: يُعلَّم تعارضًا فقط
                if (!string.IsNullOrWhiteSpace(e.ToState)
                    && !(e.EventType == ChangeOrderEventTypes.Approved
                         && approvals > 1))
                    state = e.ToState;
            }
            return new DerivedChangeOrderState(
                state ?? cachedState ?? ChangeOrderStates.Draft,
                ordered.Count,
                approval,
                approvals > 1,
                feeConfirmed,
                approval?.OccurredAtUtc);
        }

        /// <summary>
        /// بصمة محتوى الأمر كما اعتُمد: حقول الرأس والبنود
        /// مرتبة، بأرقام ثابتة الثقافة — تعديل حرف أو رقم بعد
        /// الاعتماد يغيّرها فيُكشف عند التحقق.
        /// </summary>
        public static string ContentHash(
            ChangeOrder order, IEnumerable<ChangeOrderLine> lines)
        {
            var sb = new StringBuilder();
            void Field(string name, string? value) =>
                sb.Append(name).Append('=')
                  .Append(value ?? string.Empty).Append('\n');
            string Num(decimal? v) => v?.ToString(
                "0.0000", CultureInfo.InvariantCulture) ?? string.Empty;
            Field("project", order.ProjectId.ToString(
                CultureInfo.InvariantCulture));
            Field("stage", order.StageId?.ToString(
                CultureInfo.InvariantCulture));
            Field("number", order.Number.ToString(
                CultureInfo.InvariantCulture));
            Field("title", order.Title);
            Field("description", order.Description);
            Field("reason", order.ReasonCategory);
            Field("reasonDetails", order.ReasonDetails);
            Field("drawing", order.DrawingReference);
            Field("terms", order.TermsText);
            Field("payer", order.Payer);
            Field("durationDays", order.DurationEffectDays?.ToString(
                CultureInfo.InvariantCulture));
            Field("feeKind", order.FeeKind);
            Field("feePercentage", Num(order.FeePercentage));
            Field("feeFixedAmount", Num(order.FeeFixedAmount));
            Field("expires", order.ProposalExpiresAt?.ToString(
                "yyyy-MM-dd", CultureInfo.InvariantCulture));
            foreach (var line in lines
                         .OrderBy(l => l.SortOrder).ThenBy(l => l.Id))
            {
                Field("line", string.Join("|",
                    line.Description, line.Unit ?? string.Empty,
                    Num(line.Quantity), Num(line.UnitPrice),
                    line.LineKind, line.PriceSource ?? string.Empty));
            }
            return Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))
                .ToLowerInvariant();
        }

        public static string Sha256Hex(byte[] bytes) =>
            Convert.ToHexString(SHA256.HashData(bytes))
                .ToLowerInvariant();

        /// <summary>
        /// التقديري المعدل لمرحلة: الأصلي + صافي الأوامر
        /// المعتمدة (والمنفذة المغلقة) المرتبطة بها فقط —
        /// مقترح أو مرفوض أو ملغي لا يدخل أبدًا.
        /// </summary>
        public static decimal? AdjustedEstimate(
            decimal? originalEstimate,
            IEnumerable<(string State, decimal Net)> stageOrders)
        {
            decimal approved = stageOrders
                .Where(o => ChangeOrderStates
                    .CountsInAdjustedEstimate(o.State))
                .Sum(o => o.Net);
            if (!originalEstimate.HasValue && approved == 0m)
                return null;
            return (originalEstimate ?? 0m) + approved;
        }

        public static ChangeOrderSummary Summarize(
            IReadOnlyList<(string State, decimal Net,
                int? DurationDays, bool Conflict)> items) =>
            new(
                Total: items.Count,
                Pending: items.Count(i =>
                    i.State == ChangeOrderStates.Proposed),
                ApprovedNet: items
                    .Where(i => ChangeOrderStates
                        .CountsInAdjustedEstimate(i.State))
                    .Sum(i => i.Net),
                PendingNet: items
                    .Where(i => i.State == ChangeOrderStates.Proposed)
                    .Sum(i => i.Net),
                ApprovedDurationDays: items
                    .Where(i => ChangeOrderStates
                        .CountsInAdjustedEstimate(i.State))
                    .Sum(i => i.DurationDays ?? 0),
                ConflictCount: items.Count(i => i.Conflict));
    }
}
