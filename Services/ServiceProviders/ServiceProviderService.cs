using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.ServiceProviders;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.ServiceProviders
{
    /// <summary>
    /// خدمة «مقدم خدمة» على جداولها المستقلة فقط — لا قيد في
    /// معاملات العملاء ولا حركة خزينة ولا مرآة في حساب مورد/
    /// مقاول/موظف/شريك: تسجيل مدفوع هنا لا يغيّر أي رقم قائم.
    /// الربط بعميل/عقد للعرض والمتابعة، ويُتحقق أن العقد
    /// المختار يخص العميل المختار حتى لا ينشأ ربط متناقض.
    /// الحماية: لا حذف نهائي (إيقاف/إلغاء بسبب)، لا مدفوع فوق
    /// متبقي الخدمة، لا خفض أجر تحت مدفوعه المسجل، ولا إسناد
    /// جديد لمقدم خدمة موقوف.
    /// </summary>
    public sealed class ServiceProviderService
    {
        private readonly AppDbContext _context;

        public ServiceProviderService(AppDbContext context) =>
            _context = context;

        // ---------- مقدم خدمة ----------
        public async Task<List<ServiceProviderBalance>> ListBalancesAsync()
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            var providers = await _context.ServiceProviders
                .OrderByDescending(p => p.IsActive)
                .ThenBy(p => p.Name)
                .ToListAsync();
            var assignments = await _context
                .ServiceProviderAssignments.ToListAsync();
            var payments = await _context
                .ServiceProviderPayments.ToListAsync();
            return providers.Select(p => ServiceProviderLogic.BalanceOf(
                p,
                assignments.Where(a => a.ServiceProviderId == p.Id)
                    .ToList(),
                payments.Where(pay => assignments.Any(a =>
                        a.Id == pay.AssignmentId
                        && a.ServiceProviderId == p.Id))
                    .ToList()))
                .ToList();
        }

        public Task<ServiceProvider?> FindAsync(int id)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                id.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            return _context.ServiceProviders
                .FirstOrDefaultAsync(p => p.Id == id);
        }

        public async Task<ServiceProvider> SaveProviderAsync(
            ServiceProvider provider)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                (provider.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            if (string.IsNullOrWhiteSpace(provider.Name))
                throw new ServiceProviderException(
                    "اسم مقدم الخدمة مطلوب.");
            provider.Name = provider.Name.Trim();
            provider.Specialty = Clean(provider.Specialty);
            provider.PhoneNumber = Clean(provider.PhoneNumber);
            provider.Email = Clean(provider.Email);
            provider.Address = Clean(provider.Address);
            provider.TaxNumber = Clean(provider.TaxNumber);
            provider.Notes = Clean(provider.Notes);

            bool duplicate = await _context.ServiceProviders.AnyAsync(p =>
                p.Name == provider.Name && p.Id != provider.Id);
            if (duplicate)
                throw new ServiceProviderException(
                    $"يوجد مقدم خدمة بنفس الاسم «{provider.Name}» — " +
                    "اختره من القائمة أو ميّز الاسم حتى لا يتوزع " +
                    "حسابه على سجلين.");

            if (provider.Id == 0)
            {
                provider.SyncId ??= Guid.NewGuid().ToString();
                provider.CreatedAtUtc = DateTime.UtcNow;
                _context.ServiceProviders.Add(provider);
            }
            else
            {
                var existing = await _context.ServiceProviders
                    .FindAsync(provider.Id)
                    ?? throw new ServiceProviderException(
                        "مقدم الخدمة غير موجود.");
                existing.Name = provider.Name;
                existing.Specialty = provider.Specialty;
                existing.PhoneNumber = provider.PhoneNumber;
                existing.Email = provider.Email;
                existing.Address = provider.Address;
                existing.TaxNumber = provider.TaxNumber;
                existing.Notes = provider.Notes;
                existing.IsActive = provider.IsActive;
                existing.UpdatedAtUtc = DateTime.UtcNow;
                provider = existing;
            }
            await _context.SaveChangesAsync();
            return provider;
        }

        // ---------- الخدمات المسندة ----------
        public async Task<List<ServiceProviderAssignmentView>>
            ListAssignmentsAsync(int providerId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                (providerId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            var assignments = await _context
                .ServiceProviderAssignments
                .Where(a => a.ServiceProviderId == providerId)
                .OrderByDescending(a => a.AssignedDate)
                .ThenByDescending(a => a.Id)
                .ToListAsync();
            return await ToViewsAsync(assignments);
        }

        public async Task<ServiceProviderAssignment> SaveAssignmentAsync(
            ServiceProviderAssignment assignment)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                (assignment.Id).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit);
            if (string.IsNullOrWhiteSpace(assignment.Title))
                throw new ServiceProviderException(
                    "عنوان الخدمة المسندة مطلوب.");
            if (assignment.AgreedFee < 0)
                throw new ServiceProviderException(
                    "أجر الخدمة لا يكون سالبًا.");
            if (!ServiceProviderConstants.AssignmentStatuses
                    .Contains(assignment.Status))
                throw new ServiceProviderException(
                    $"حالة خدمة غير معروفة: {assignment.Status}.");
            if (assignment.Status ==
                    ServiceProviderConstants.AssignmentCancelled
                && string.IsNullOrWhiteSpace(
                    assignment.CancellationReason))
                throw new ServiceProviderException(
                    "إلغاء الخدمة يحتاج سببًا مكتوبًا.");
            if (assignment.DueDate.HasValue
                && assignment.DueDate.Value.Date
                    < assignment.AssignedDate.Date)
                throw new ServiceProviderException(
                    "ميعاد استحقاق الخدمة قبل تاريخ إسنادها — " +
                    "راجع التاريخين.");

            var provider = await _context.ServiceProviders
                .FindAsync(assignment.ServiceProviderId)
                ?? throw new ServiceProviderException(
                    "مقدم الخدمة غير موجود.");
            if (assignment.Id == 0 && !provider.IsActive)
                throw new ServiceProviderException(
                    "مقدم الخدمة موقوف — فعّله أولًا قبل إسناد " +
                    "خدمة جديدة إليه.");

            await ValidateLinkAsync(assignment);

            assignment.Title = assignment.Title.Trim();
            assignment.Description = Clean(assignment.Description);
            assignment.Notes = Clean(assignment.Notes);
            assignment.CancellationReason =
                assignment.Status ==
                    ServiceProviderConstants.AssignmentCancelled
                    ? Clean(assignment.CancellationReason)
                    : null;
            assignment.AgreedFee =
                ServiceProviderLogic.RoundMoney(assignment.AgreedFee);
            assignment.AssignedDate = assignment.AssignedDate.Date;
            assignment.DueDate = assignment.DueDate?.Date;

            if (assignment.Id == 0)
            {
                assignment.SyncId ??= Guid.NewGuid().ToString();
                assignment.CreatedAtUtc = DateTime.UtcNow;
                _context.ServiceProviderAssignments.Add(assignment);
            }
            else
            {
                var existing = await _context
                    .ServiceProviderAssignments
                    .FindAsync(assignment.Id)
                    ?? throw new ServiceProviderException(
                        "الخدمة المسندة غير موجودة.");
                if (existing.ServiceProviderId
                        != assignment.ServiceProviderId)
                    throw new ServiceProviderException(
                        "لا تُنقل خدمة مسندة من مقدم خدمة لآخر — " +
                        "ألغها بسبب وأسندها من جديد عند الحاجة.");
                decimal paid = ServiceProviderLogic.PaidOf(
                    await _context.ServiceProviderPayments
                        .Where(p => p.AssignmentId == existing.Id)
                        .ToListAsync());
                if (assignment.Status !=
                        ServiceProviderConstants.AssignmentCancelled
                    && assignment.AgreedFee < paid)
                    throw new ServiceProviderException(
                        $"لا يُخفَّض أجر الخدمة إلى " +
                        $"{assignment.AgreedFee:#,##0.00} وهو أقل من " +
                        $"مدفوعها المسجل {paid:#,##0.00} — ألغِ " +
                        "المدفوع الزائد بسبب أولًا.");
                existing.Title = assignment.Title;
                existing.Description = assignment.Description;
                existing.AgreedFee = assignment.AgreedFee;
                existing.AssignedDate = assignment.AssignedDate;
                existing.DueDate = assignment.DueDate;
                existing.Status = assignment.Status;
                existing.CancellationReason =
                    assignment.CancellationReason;
                existing.ClientId = assignment.ClientId;
                existing.ContractId = assignment.ContractId;
                existing.Notes = assignment.Notes;
                existing.UpdatedAtUtc = DateTime.UtcNow;
                assignment = existing;
            }
            await _context.SaveChangesAsync();
            return assignment;
        }

        /// <summary>
        /// ربط عميل/عقد: العقد وحده يكفي ويُشتق عميله منه،
        /// وإن اختير الاثنان وجب أن يكون العقد لذاك العميل.
        /// </summary>
        private async Task ValidateLinkAsync(
            ServiceProviderAssignment assignment)
        {
            if (assignment.ClientId.HasValue
                && !await _context.Clients.AnyAsync(
                    c => c.ID == assignment.ClientId.Value))
                throw new ServiceProviderException(
                    "العميل المرتبط غير موجود.");
            if (!assignment.ContractId.HasValue) return;

            var contract = await _context.NewContracts
                .FirstOrDefaultAsync(
                    c => c.ID == assignment.ContractId.Value)
                ?? throw new ServiceProviderException(
                    "العقد المرتبط غير موجود.");
            if (assignment.ClientId.HasValue
                && contract.ClientId != assignment.ClientId.Value)
                throw new ServiceProviderException(
                    "العقد المختار لا يخص العميل المختار — " +
                    "صحّح الربط حتى لا تختلط المتابعة.");
            assignment.ClientId = contract.ClientId;
        }

        // ---------- المدفوعات ----------
        public async Task<List<ServiceProviderPaymentView>>
            ListPaymentsAsync(int providerId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                (providerId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            var assignmentIds = await _context
                .ServiceProviderAssignments
                .Where(a => a.ServiceProviderId == providerId)
                .Select(a => a.Id)
                .ToListAsync();
            var titles = await _context.ServiceProviderAssignments
                .Where(a => assignmentIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Title);
            var payments = await _context.ServiceProviderPayments
                .Where(p => assignmentIds.Contains(p.AssignmentId))
                .OrderByDescending(p => p.PaidDate)
                .ThenByDescending(p => p.Id)
                .ToListAsync();
            return payments.Select(p => new ServiceProviderPaymentView(
                p.Id, p.AssignmentId,
                titles.TryGetValue(p.AssignmentId, out string? t)
                    ? t : "",
                p.Amount, p.PaidDate, p.Method, p.Reference,
                p.Status, p.Notes)).ToList();
        }

        public async Task<ServiceProviderPayment> RecordPaymentAsync(
            int assignmentId, decimal amount, DateTime paidDate,
            string? method, string? reference, string? notes)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                (assignmentId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Create, AppPermission.ViewFinancialRecords);
            if (amount <= 0)
                throw new ServiceProviderException(
                    "مبلغ المدفوع يجب أن يكون أكبر من صفر.");
            amount = ServiceProviderLogic.RoundMoney(amount);

            var assignment = await _context
                .ServiceProviderAssignments.FindAsync(assignmentId)
                ?? throw new ServiceProviderException(
                    "الخدمة المسندة غير موجودة.");
            if (assignment.Status ==
                    ServiceProviderConstants.AssignmentCancelled)
                throw new ServiceProviderException(
                    "الخدمة ملغاة — لا يُسجَّل مدفوع عليها.");

            decimal paid = ServiceProviderLogic.PaidOf(
                await _context.ServiceProviderPayments
                    .Where(p => p.AssignmentId == assignmentId)
                    .ToListAsync());
            decimal remaining = assignment.AgreedFee - paid;
            if (amount > remaining)
                throw new ServiceProviderException(
                    $"المدفوع {amount:#,##0.00} أكبر من متبقي " +
                    $"الخدمة {remaining:#,##0.00} — عدّل أجر " +
                    "الخدمة أولًا إن زاد الاتفاق، حتى لا يسلب " +
                    "المتبقي صامتًا.");

            var payment = new ServiceProviderPayment
            {
                AssignmentId = assignmentId,
                Amount = amount,
                PaidDate = paidDate.Date,
                Method = Clean(method),
                Reference = Clean(reference),
                Notes = Clean(notes),
                Status = ServiceProviderConstants.PaymentRecorded,
                SyncId = Guid.NewGuid().ToString(),
                CreatedAtUtc = DateTime.UtcNow
            };
            _context.ServiceProviderPayments.Add(payment);
            await _context.SaveChangesAsync();
            return payment;
        }

        /// <summary>إلغاء مدفوع بسبب مكتوب؛ الصف يبقى ظاهرًا.</summary>
        public async Task CancelPaymentAsync(int paymentId, string reason)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                (paymentId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit, AppPermission.ViewFinancialRecords);
            if (string.IsNullOrWhiteSpace(reason))
                throw new ServiceProviderException(
                    "إلغاء المدفوع يحتاج سببًا مكتوبًا.");
            var payment = await _context.ServiceProviderPayments
                .FindAsync(paymentId)
                ?? throw new ServiceProviderException(
                    "المدفوع غير موجود.");
            if (payment.Status ==
                    ServiceProviderConstants.PaymentCancelled)
                throw new ServiceProviderException(
                    "المدفوع ملغي بالفعل.");
            payment.Status =
                ServiceProviderConstants.PaymentCancelled;
            payment.CancellationReason = reason.Trim();
            payment.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        // ---------- كشف الحساب وقوائم الربط ----------
        public async Task<ServiceProviderStatement> StatementAsync(
            int providerId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                (providerId).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            var provider = await FindAsync(providerId)
                ?? throw new ServiceProviderException(
                    "مقدم الخدمة غير موجود.");
            var assignments = await _context
                .ServiceProviderAssignments
                .Where(a => a.ServiceProviderId == providerId)
                .ToListAsync();
            var ids = assignments.Select(a => a.Id).ToList();
            var payments = await _context.ServiceProviderPayments
                .Where(p => ids.Contains(p.AssignmentId))
                .ToListAsync();
            var views = await ToViewsAsync(assignments);
            var linkById = views.ToDictionary(
                v => v.Id,
                v => v.LinkText == "بلا ربط" ? null : v.LinkText);
            return ServiceProviderLogic.BuildStatement(
                provider, assignments, payments,
                a => linkById.TryGetValue(a.Id, out string? link)
                    ? link : null);
        }

        /// <summary>عملاء للربط الاختياري (قراءة فقط).</summary>
        public async Task<List<Client>> ListClientsAsync()
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                "0", RecordAction.View,
                AppPermission.ViewFinancialRecords);
            return await _context.Clients
                .OrderBy(c => c.OwnerName)
                .ToListAsync();
        }

        /// <summary>عقود عميل بعينه، أو كل العقود بلا عميل محدد.</summary>
        public async Task<List<NewContract>> ListContractsAsync(
            int? clientId)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.ServiceProvider, "service-provider",
                (clientId ?? 0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ViewFinancialRecords);
            var query = _context.NewContracts.AsQueryable();
            if (clientId.HasValue)
                query = query.Where(c => c.ClientId == clientId.Value);
            return await query
                .OrderByDescending(c => c.ContractDate)
                .ThenByDescending(c => c.ID)
                .ToListAsync();
        }

        public static string ContractLabel(NewContract contract) =>
            !string.IsNullOrWhiteSpace(contract.ContractNumber)
                ? $"عقد {contract.ContractNumber}"
                : $"عقد بتاريخ {contract.ContractDate:yyyy-MM-dd}";

        private async Task<List<ServiceProviderAssignmentView>>
            ToViewsAsync(List<ServiceProviderAssignment> assignments)
        {
            var ids = assignments.Select(a => a.Id).ToList();
            var payments = await _context.ServiceProviderPayments
                .Where(p => ids.Contains(p.AssignmentId))
                .ToListAsync();
            var providerIds = assignments
                .Select(a => a.ServiceProviderId).Distinct().ToList();
            var providerNames = await _context.ServiceProviders
                .Where(p => providerIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name);
            var clientIds = assignments
                .Where(a => a.ClientId.HasValue)
                .Select(a => a.ClientId!.Value).Distinct().ToList();
            var clientNames = await _context.Clients
                .Where(c => clientIds.Contains(c.ID))
                .ToDictionaryAsync(c => c.ID, c => c.DisplayName);
            var contractIds = assignments
                .Where(a => a.ContractId.HasValue)
                .Select(a => a.ContractId!.Value).Distinct().ToList();
            var contracts = await _context.NewContracts
                .Where(c => contractIds.Contains(c.ID))
                .ToListAsync();
            var contractLabels = contracts.ToDictionary(
                c => c.ID, ContractLabel);

            return assignments.Select(a =>
            {
                var own = payments
                    .Where(p => p.AssignmentId == a.Id).ToList();
                return new ServiceProviderAssignmentView(
                    a.Id, a.ServiceProviderId,
                    providerNames.TryGetValue(
                        a.ServiceProviderId, out string? pn) ? pn : "",
                    a.Title, a.AgreedFee,
                    ServiceProviderLogic.PaidOf(own),
                    ServiceProviderLogic.RemainingOf(a, own),
                    a.AssignedDate, a.DueDate, a.Status,
                    a.ClientId,
                    a.ClientId.HasValue && clientNames.TryGetValue(
                        a.ClientId.Value, out string? cn) ? cn : null,
                    a.ContractId,
                    a.ContractId.HasValue && contractLabels.TryGetValue(
                        a.ContractId.Value, out string? cl) ? cl : null,
                    a.Notes);
            }).ToList();
        }

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
