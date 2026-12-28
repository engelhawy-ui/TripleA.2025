using System.Globalization;
using System.Text;
using SimpleAccountingAppNew.Models.ServiceProviders;

namespace SimpleAccountingAppNew.Services.ServiceProviders
{
    /// <summary>خطأ «مقدم خدمة» برسالة عربية جاهزة للعرض.</summary>
    public sealed class ServiceProviderException : InvalidOperationException
    {
        public ServiceProviderException(string message) : base(message) { }
    }

    /// <summary>
    /// موقف مقدم خدمة الكلي: أجر خدماته غير الملغاة، ومدفوعها
    /// المسجل، والمتبقي. كل رقم من سجل صريح داخل الوحدة.
    /// </summary>
    public sealed record ServiceProviderBalance(
        int ProviderId, string Name, string? Specialty,
        string? PhoneNumber, bool IsActive,
        int AssignmentsCount, int OpenAssignmentsCount,
        decimal TotalFee, decimal TotalPaid, decimal Remaining);

    /// <summary>خدمة مسندة معروضة بأجرها ومدفوعها ومتبقيها وربطها.</summary>
    public sealed record ServiceProviderAssignmentView(
        int Id, int ProviderId, string ProviderName, string Title,
        decimal AgreedFee, decimal Paid, decimal Remaining,
        DateTime AssignedDate, DateTime? DueDate, string Status,
        int? ClientId, string? ClientName,
        int? ContractId, string? ContractLabel, string? Notes)
    {
        public string DueText => DueDate?.ToString(
            "yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—";
        public string LinkText =>
            ContractLabel != null && ClientName != null
                ? $"{ClientName} — {ContractLabel}"
                : ClientName ?? ContractLabel ?? "بلا ربط";
    }

    /// <summary>مدفوع معروض بخدمته وحالته.</summary>
    public sealed record ServiceProviderPaymentView(
        int Id, int AssignmentId, string AssignmentTitle,
        decimal Amount, DateTime PaidDate, string? Method,
        string? Reference, string Status, string? Notes);

    /// <summary>سطر كشف حساب: أجر خدمة (+) أو مدفوع (−) ورصيد متبقٍ جارٍ.</summary>
    public sealed record ServiceProviderStatementLine(
        DateTime Date, string Description, string? LinkText,
        decimal Fee, decimal Paid, decimal RunningRemaining);

    /// <summary>كشف حساب مقدم خدمة جاهز للعرض والطباعة.</summary>
    public sealed record ServiceProviderStatement(
        string ProviderName, string? Specialty,
        IReadOnlyList<ServiceProviderStatementLine> Lines,
        decimal TotalFee, decimal TotalPaid, decimal Remaining);

    /// <summary>
    /// منطق «مقدم خدمة» النقي: حساب الأجر والمدفوع والمتبقي
    /// وبناء كشف الحساب. بلا قاعدة بيانات ولا واجهة — قابل
    /// للاختبار وحده، والخدمة تطبّقه وتحفظ.
    ///
    /// قواعد الحساب:
    /// - الخدمة الملغاة خارج الأجر والمتبقي كله، ومدفوعها
    ///   المسجل يبقى ظاهرًا في كشف الحساب بسطر توضيحي بلا
    ///   أثر في الرصيد حتى لا يختفي مال مسجل صامتًا.
    /// - المدفوع الملغي خارج الحساب كله.
    /// - المتبقي = أجر غير الملغاة − مدفوعها المسجل، ولا
    ///   يُخفى إن سلب (مدفوع فوق الأجر يظهر كما هو).
    /// </summary>
    public static class ServiceProviderLogic
    {
        public static decimal RoundMoney(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static bool IsLive(ServiceProviderAssignment a) =>
            a.Status != ServiceProviderConstants.AssignmentCancelled;

        private static bool IsCounted(ServiceProviderPayment p) =>
            p.Status == ServiceProviderConstants.PaymentRecorded;

        /// <summary>مدفوع خدمة واحدة المسجل (الملغي لا يدخل).</summary>
        public static decimal PaidOf(
            IEnumerable<ServiceProviderPayment> payments) =>
            payments.Where(IsCounted).Sum(p => p.Amount);

        /// <summary>متبقي خدمة واحدة؛ الملغاة متبقيها صفر.</summary>
        public static decimal RemainingOf(
            ServiceProviderAssignment assignment,
            IEnumerable<ServiceProviderPayment> payments) =>
            IsLive(assignment)
                ? assignment.AgreedFee - PaidOf(payments)
                : 0m;

        /// <summary>موقف مقدم خدمة من خدماته ومدفوعاتها.</summary>
        public static ServiceProviderBalance BalanceOf(
            ServiceProvider provider,
            IReadOnlyList<ServiceProviderAssignment> assignments,
            IReadOnlyList<ServiceProviderPayment> payments)
        {
            var live = assignments.Where(IsLive).ToList();
            var liveIds = live.Select(a => a.Id).ToHashSet();
            decimal fee = live.Sum(a => a.AgreedFee);
            decimal paid = payments
                .Where(p => IsCounted(p) && liveIds.Contains(p.AssignmentId))
                .Sum(p => p.Amount);
            return new ServiceProviderBalance(
                provider.Id, provider.Name, provider.Specialty,
                provider.PhoneNumber, provider.IsActive,
                assignments.Count,
                live.Count(a =>
                    a.Status != ServiceProviderConstants.AssignmentDone),
                fee, paid, fee - paid);
        }

        /// <summary>
        /// كشف حساب زمني: سطر أجر عند إسناد كل خدمة غير ملغاة،
        /// وسطر مدفوع عند كل سداد مسجل، والرصيد الجاري هو
        /// المتبقي لمقدم الخدمة بعد كل سطر.
        /// </summary>
        public static ServiceProviderStatement BuildStatement(
            ServiceProvider provider,
            IReadOnlyList<ServiceProviderAssignment> assignments,
            IReadOnlyList<ServiceProviderPayment> payments,
            Func<ServiceProviderAssignment, string?>? linkTextOf = null)
        {
            var byId = assignments.ToDictionary(a => a.Id);
            var events = new List<(DateTime Date, int Order,
                string Description, string? Link, decimal Fee,
                decimal Paid)>();

            foreach (var a in assignments.Where(IsLive))
            {
                events.Add((a.AssignedDate.Date, 0,
                    $"أجر خدمة مسندة: {a.Title}",
                    linkTextOf?.Invoke(a), a.AgreedFee, 0m));
            }
            foreach (var p in payments.Where(IsCounted))
            {
                if (!byId.TryGetValue(p.AssignmentId, out var a)) continue;
                bool cancelledAssignment = !IsLive(a);
                events.Add((p.PaidDate.Date, 1,
                    cancelledAssignment
                        ? $"مدفوع مسجل عن خدمة ملغاة (لا يدخل الرصيد): {a.Title}"
                        : $"مدفوع عن خدمة: {a.Title}",
                    linkTextOf?.Invoke(a), 0m,
                    cancelledAssignment ? 0m : p.Amount));
            }

            var lines = new List<ServiceProviderStatementLine>();
            decimal running = 0m, totalFee = 0m, totalPaid = 0m;
            foreach (var e in events
                .OrderBy(e => e.Date).ThenBy(e => e.Order))
            {
                running += e.Fee - e.Paid;
                totalFee += e.Fee;
                totalPaid += e.Paid;
                lines.Add(new ServiceProviderStatementLine(
                    e.Date, e.Description, e.Link,
                    e.Fee, e.Paid, running));
            }

            return new ServiceProviderStatement(
                provider.Name, provider.Specialty, lines,
                totalFee, totalPaid, totalFee - totalPaid);
        }

        /// <summary>نص كشف الحساب للعرض والطباعة.</summary>
        public static string RenderStatement(
            ServiceProviderStatement statement)
        {
            var sb = new StringBuilder();
            sb.AppendLine("كشف حساب — مقدم خدمة");
            sb.AppendLine($"الاسم: {statement.ProviderName}");
            if (!string.IsNullOrWhiteSpace(statement.Specialty))
                sb.AppendLine($"المجال: {statement.Specialty}");
            sb.AppendLine(
                $"تاريخ الكشف: {DateTime.Today:yyyy-MM-dd}");
            sb.AppendLine(new string('-', 64));
            if (statement.Lines.Count == 0)
                sb.AppendLine("لا خدمات مسندة ولا مدفوعات مسجلة بعد.");
            foreach (var line in statement.Lines)
            {
                sb.AppendLine(
                    $"{line.Date:yyyy-MM-dd} | {line.Description}");
                if (!string.IsNullOrWhiteSpace(line.LinkText))
                    sb.AppendLine($"    الربط: {line.LinkText}");
                if (line.Fee != 0m)
                    sb.AppendLine(
                        $"    أجر: {line.Fee:#,##0.00} جنيه");
                if (line.Paid != 0m)
                    sb.AppendLine(
                        $"    مدفوع: {line.Paid:#,##0.00} جنيه");
                sb.AppendLine(
                    $"    المتبقي بعد السطر: " +
                    $"{line.RunningRemaining:#,##0.00} جنيه");
            }
            sb.AppendLine(new string('-', 64));
            sb.AppendLine(
                $"إجمالي الأجر: {statement.TotalFee:#,##0.00} جنيه");
            sb.AppendLine(
                $"إجمالي المدفوع: {statement.TotalPaid:#,##0.00} جنيه");
            sb.AppendLine(
                $"المتبقي: {statement.Remaining:#,##0.00} جنيه");
            sb.AppendLine(
                "ملحوظة: كشف متابعة داخل قسم مقدم خدمة فقط — " +
                "لا يغيّر حساب عميل ولا حركة خزينة.");
            return sb.ToString();
        }
    }
}
