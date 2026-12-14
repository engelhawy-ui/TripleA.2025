using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خدمة الإشعارات - مسؤولة عن توليد وإدارة الإشعارات
    /// </summary>
    public class NotificationService
    {
        private readonly AppDbContext _context;

        // حدّ تنبيه انخفاض رصيد العميل (سلوك قائم)
        private const decimal ClientLowBalanceThreshold = 1000m;

        // حدّ تنبيه عجز الخزينة — لا يوجد مفتاح مناسب في إعدادات التطبيق (AppSettings)،
        // لذا يبقى ثابتًا مسمّى هنا بدل رقم مبعثر داخل الكود.
        private const decimal TreasuryShortageThreshold = 5000m;

        // حدّ الرصيد المستحق للمورد
        private const decimal SupplierOverdueThreshold = 1000m;

        public NotificationService(AppDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// إنشاء إشعار جديد
        /// </summary>
        public Notification CreateNotification(
            string title,
            string message,
            NotificationType type,
            NotificationPriority priority = NotificationPriority.Medium,
            int? relatedEntityId = null,
            string? relatedEntityType = null,
            string? actionUrl = null,
            string? actionButtonText = null,
            string? targetUser = null)
        {
            var notification = new Notification
            {
                Title = title,
                Message = message,
                Type = type,
                Priority = priority,
                CreatedAt = DateTime.Now,
                RelatedEntityId = relatedEntityId,
                RelatedEntityType = relatedEntityType,
                ActionUrl = actionUrl,
                ActionButtonText = actionButtonText,
                TargetUser = targetUser
            };

            _context.Notifications.Add(notification);
            _context.SaveChanges();

            return notification;
        }

        /// <summary>
        /// الحصول على جميع الإشعارات (غير المقروءة أولاً)
        /// </summary>
        public List<Notification> GetAllNotifications()
        {
            return _context.Notifications
                .OrderBy(n => n.IsRead)
                .ThenByDescending(n => n.CreatedAt)
                .ToList();
        }

        /// <summary>
        /// الحصول على الإشعارات غير المقروءة
        /// </summary>
        public List<Notification> GetUnreadNotifications()
        {
            return _context.Notifications
                .Where(n => !n.IsRead)
                .OrderByDescending(n => n.CreatedAt)
                .ToList();
        }

        /// <summary>
        /// الحصول على عدد الإشعارات غير المقروءة
        /// </summary>
        public int GetUnreadCount()
        {
            return _context.Notifications.Count(n => !n.IsRead);
        }

        /// <summary>
        /// تعليم إشعار كمقروء
        /// </summary>
        public void MarkAsRead(int notificationId)
        {
            var notification = _context.Notifications.Find(notificationId);
            if (notification != null)
            {
                notification.IsRead = true;
                notification.ReadAt = DateTime.Now;
                _context.SaveChanges();
            }
        }

        /// <summary>
        /// تعليم جميع الإشعارات كمقروءة
        /// </summary>
        public void MarkAllAsRead()
        {
            var unreadNotifications = _context.Notifications.Where(n => !n.IsRead).ToList();
            foreach (var notification in unreadNotifications)
            {
                notification.IsRead = true;
                notification.ReadAt = DateTime.Now;
            }
            _context.SaveChanges();
        }

        /// <summary>
        /// حذف إشعار
        /// </summary>
        public void DeleteNotification(int notificationId)
        {
            var notification = _context.Notifications.Find(notificationId);
            if (notification != null)
            {
                _context.Notifications.Remove(notification);
                _context.SaveChanges();
            }
        }

        /// <summary>
        /// حذف جميع الإشعارات المقروءة
        /// </summary>
        public void DeleteAllRead()
        {
            var readNotifications = _context.Notifications.Where(n => n.IsRead).ToList();
            _context.Notifications.RemoveRange(readNotifications);
            _context.SaveChanges();
        }

        /// <summary>
        /// منع التكرار الموحّد لكل الفحوص التلقائية:
        /// لا إشعار جديد لنفس (النوع + الكيان) ما دام يوجد إشعار غير مقروء لنفس الزوج،
        /// وبعد قراءته تُحترم النافذة الزمنية الخاصة بالنوع قبل إعادة التنبيه.
        /// </summary>
        private bool ShouldCreateNotification(NotificationType type, int? relatedEntityId, string? relatedEntityType, int renotifyWindowDays)
        {
            var hasUnread = _context.Notifications.Any(n =>
                n.Type == type &&
                n.RelatedEntityId == relatedEntityId &&
                n.RelatedEntityType == relatedEntityType &&
                !n.IsRead);
            if (hasUnread)
                return false;

            var cutoff = DateTime.Now.AddDays(-renotifyWindowDays);
            var hasRecent = _context.Notifications.Any(n =>
                n.Type == type &&
                n.RelatedEntityId == relatedEntityId &&
                n.RelatedEntityType == relatedEntityType &&
                n.CreatedAt > cutoff);
            return !hasRecent;
        }

        /// <summary>
        /// إنشاء إشعار تلقائي بعد فحص منع التكرار.
        /// تخفيف إغراق أول تشغيل (خطة §B.3): إن كان تاريخ الحالة المُطلِقة للإشعار
        /// أقدم من ٣٠ يومًا، يُنشأ الإشعار مقروءًا من البداية حتى لا يدفن المستخدم.
        /// </summary>
        private void CreateAutoNotification(
            string title,
            string message,
            NotificationType type,
            NotificationPriority priority,
            int? relatedEntityId,
            string? relatedEntityType,
            int renotifyWindowDays,
            string? actionUrl = null,
            string? actionButtonText = null,
            DateTime? conditionDate = null)
        {
            if (!ShouldCreateNotification(type, relatedEntityId, relatedEntityType, renotifyWindowDays))
                return;

            var notification = CreateNotification(
                title: title,
                message: message,
                type: type,
                priority: priority,
                relatedEntityId: relatedEntityId,
                relatedEntityType: relatedEntityType,
                actionUrl: actionUrl,
                actionButtonText: actionButtonText);

            if (conditionDate.HasValue && conditionDate.Value < DateTime.Now.AddDays(-30))
            {
                notification.IsRead = true;
                notification.ReadAt = DateTime.Now;
                _context.SaveChanges();
            }
        }

        /// <summary>
        /// تشغيل فحص فرعي واحد معزول: فشله يُسجَّل في سجل البرنامج ولا يقتل بقية الفحوص.
        /// </summary>
        private void RunCheck(Action check, string checkName)
        {
            try
            {
                check();
            }
            catch (Exception ex)
            {
                App.LogException(ex, $"NotificationService.{checkName}");
            }
        }

        /// <summary>
        /// فحص وإنشاء إشعارات تلقائياً
        /// هذه الدالة ستستدعى بشكل دوري من الخدمة الخلفية
        /// كل فحص فرعي مغلف بشكل مستقل: فشل فحص واحد لا يمنع الباقي ولا يمر بصمت.
        /// </summary>
        public void CheckAndGenerateNotifications()
        {
            // توليد تلقائي نظامي: لا يباشره المستخدم، فلا يوقفه
            // حارس الصلاحيات المركزي مهما كان دور الجلسة الحالية.
            using var systemScope = PermissionService.BeginSystemSaveScope();
            RunCheck(CheckClientBalances, nameof(CheckClientBalances));
            RunCheck(CheckDelayedTransactions, nameof(CheckDelayedTransactions));
            RunCheck(CheckTreasuryShortage, nameof(CheckTreasuryShortage));
            RunCheck(CheckUnpaidPurchaseInvoices, nameof(CheckUnpaidPurchaseInvoices));
            RunCheck(CheckExpiringContracts, nameof(CheckExpiringContracts));
            RunCheck(CheckEmployeeContractExpiry, nameof(CheckEmployeeContractExpiry));
            RunCheck(CheckPausedProjects, nameof(CheckPausedProjects));
            RunCheck(CheckDelayedWorkflowSteps, nameof(CheckDelayedWorkflowSteps));
            RunCheck(CheckDelayedSiteStages, nameof(CheckDelayedSiteStages));
        }

        private void CheckClientBalances()
        {
            // حساب الأرصدة بنفس تعريف ClientsSummaryPage: لكل عميل
            // الدخل (Income) − (المصروفات Expense + تكلفة المشتريات CostOfPurchase
            // + أتعاب الإشراف المستحقة SupervisionFeeAccrual عن خامات دفعها
            // العميل مباشرة؛ قيمة الخامات نفسها خارج الرصيد)
            // عبر تجميع Transactions — أبدًا لا استعلام على Client.Balance
            // (خاصية [NotMapped] محسوبة لا يستطيع EF ترجمتها وتجمع بلا تمييز إشارة).
            var incomeByClient = _context.Transactions
                .Where(t => t.ClientId != null && t.Type == TransactionType.Income)
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                .ToList();

            var expenseByClient = _context.Transactions
                .Where(t => t.ClientId != null &&
                            (t.Type == TransactionType.Expense || t.Type == TransactionType.CostOfPurchase
                             || t.Type == TransactionType.SupervisionFeeAccrual))
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, Total = g.Sum(t => t.Amount) })
                .ToList();

            var incomeLookup = incomeByClient.ToDictionary(x => x.ClientId, x => x.Total);
            var expenseLookup = expenseByClient.ToDictionary(x => x.ClientId, x => x.Total);

            // آخر حركة لكل عميل — تُستخدم كتاريخ حالة حتى تصل التنبيهات القديمة مقروءة
            var lastActivityByClient = _context.Transactions
                .Where(t => t.ClientId != null)
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, LastDate = g.Max(t => t.Date) })
                .ToList()
                .ToDictionary(x => x.ClientId, x => x.LastDate);

            var clients = _context.Clients
                .Select(c => new { c.ID, c.OwnerName })
                .ToList();

            foreach (var client in clients)
            {
                var income = incomeLookup.TryGetValue(client.ID, out var inc) ? inc : 0m;
                var expense = expenseLookup.TryGetValue(client.ID, out var exp) ? exp : 0m;
                var balance = income - expense;

                // عميل بلا أي حركة (لا دخل ولا مصروفات) رصيده صفر بطبيعته —
                // تنبيه «انتهاء رصيد» له ضوضاء. ١٥٦ من أصل ١٨٢ إشعارًا كانوا من هذا النوع.
                if (income == 0 && expense == 0)
                    continue;

                if (balance >= ClientLowBalanceThreshold)
                    continue;

                CreateAutoNotification(
                    title: "انتهاء رصيد العميل",
                    message: $"رصيد العميل {client.OwnerName} وصل إلى {balance:N2} ج.م",
                    type: NotificationType.BalanceExhausted,
                    priority: NotificationPriority.High,
                    relatedEntityId: client.ID,
                    relatedEntityType: "Client",
                    renotifyWindowDays: 7,
                    actionUrl: $"ClientDetails?id={client.ID}",
                    actionButtonText: "رؤية العميل",
                    conditionDate: lastActivityByClient.TryGetValue(client.ID, out var lastDate) ? lastDate : null);
            }
        }

        private void CheckDelayedTransactions()
        {
            // فقط المعاملات غير المدفوعة صراحةً (PaymentStatus == "Unpaid") الأقدم من ٧ أيام.
            // كتّاب PaymentStatus في البرنامج يستخدمون "Paid"/"Unpaid" حرفيًا
            // (AccountsForm يسجل "Paid"، وPurchaseInvoicesPage يسجل "Paid"/"Unpaid"،
            // وDashboardPage يستعلم عن "Unpaid") — لذا القيم الفارغة (بيانات قديمة بلا حالة)
            // لا تُحتسب متأخرة حتى لا يُغرق الفحص الجدول بسجل تاريخي كامل.
            var delayedThreshold = DateTime.Now.AddDays(-7);
            var delayedTransactions = _context.Transactions
                .Include(t => t.Client)
                .Include(t => t.Employee)
                .Where(t => t.Date < delayedThreshold && t.PaymentStatus == "Unpaid" &&
                            t.Type == TransactionType.Income)
                .ToList();

            foreach (var transaction in delayedTransactions)
            {
                var daysDelayed = (DateTime.Now - transaction.Date).Days;
                var clientName = transaction.Client?.OwnerName ?? "غير محدد";
                var typeDisplayName = GetEnumDisplayName(transaction.Type);

                CreateAutoNotification(
                    title: "تأخر معاملة",
                    message: $"معاملة: {typeDisplayName} - العميل: {clientName} - المبلغ: {transaction.Amount:N2} ج.م - متأخرة منذ {daysDelayed} يوم",
                    type: NotificationType.TransactionDelayed,
                    priority: NotificationPriority.Medium,
                    relatedEntityId: transaction.ID,
                    relatedEntityType: "Transaction",
                    renotifyWindowDays: 3,
                    actionUrl: $"TransactionDetails?id={transaction.ID}",
                    actionButtonText: "رؤية المعاملة",
                    conditionDate: transaction.Date);
            }
        }

        private string GetEnumDisplayName(Enum value)
        {
            var field = value.GetType().GetField(value.ToString());
            var attribute = field?.GetCustomAttribute<DisplayAttribute>();
            return attribute?.Name ?? value.ToString();
        }

        private void CheckTreasuryShortage()
        {
            // رصيد الخزينة الرسمي وحده (كاش+بنك+محفظة+عهد) عبر
            // TreasuryBalanceService — لا مجاميع الأنواع (إيرادات
            // ناقص مصروفات حسب النوع تحليل فترة في التقارير، وليست
            // الرصيد: حركة بنوع دخل لحساب غير رسمي لا تزيد الخزينة،
            // ومال العهدة ما زال داخلها). مرآة أتعاب الإشراف مستبعدة
            // قبل الحساب كما في FinancialSummaryService.
            // GetTreasuryBasedSummary، حتى لو ظهرت خطأً في حركات
            // الخزينة (وTreasuryBalanceService يستبعدها أيضًا داخليًا).
            var treasuryTransactions = _context.TreasuryTransactions
                .Where(t => !FinancialSummaryService.NonCashMirrorTypes.Contains(t.Type))
                .ToList();

            var treasuryBalance =
                TreasuryBalanceService.GetOfficialBalance(treasuryTransactions);

            if (treasuryBalance < TreasuryShortageThreshold)
            {
                CreateAutoNotification(
                    title: "عجز في الخزينة",
                    message: $"رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) الحالي {treasuryBalance:N2} ج.م أقل من الحد المسموح",
                    type: NotificationType.TreasuryShortage,
                    priority: NotificationPriority.Critical,
                    relatedEntityId: null,
                    relatedEntityType: null,
                    renotifyWindowDays: 1);
            }
        }

        private void CheckUnpaidPurchaseInvoices()
        {
            // فحص الموردين الذين لديهم رصيد مستحق (الباقي > 1000 جنيه)
            // بنفس تعريف كشف حساب المورد تمامًا
            // (SupplierAccountStatementPage: الشاشة والافتتاحي
            // وباني المستند): المدين فواتير المكتب فقط
            // (Payer == SupplierDebtPayer أي Office) — فواتير دفعها
            // العميل مباشرة (Payer != Office) ليست مديونية على
            // المكتب مسددة كانت أو مستحقة على العميل، فلا تصنع
            // تنبيهًا. والدائن دفعات بلا فاتورة مرتبطة أو مرتبطة
            // بفاتورة Office فقط؛ أي دفعة مرتبطة خطأً بفاتورة عميل
            // مباشرة مستبعدة كما يستبعدها الكشف من الدائن
            // (SupplierBalancePaymentFilter هي صيغة الكشف نفسها).
            var supplierBalances = new Dictionary<int, decimal>();

            // حساب إجمالي فواتير المكتب لكل مورد
            var invoiceTotals = _context.PurchaseInvoices
                .Where(pi => pi.Payer == FinancialSummaryService.SupplierDebtPayer)
                .GroupBy(pi => pi.SupplierOrContractorId)
                .Select(g => new { SupplierId = g.Key, Total = g.Sum(pi => pi.TotalAmount), LastInvoiceDate = g.Max(pi => pi.InvoiceDate) })
                .ToList();

            // حساب إجمالي دفعات المكتب العادية لكل مورد
            var paymentTotals = _context.SupplierPayments
                .Where(FinancialSummaryService.SupplierBalancePaymentFilter)
                .GroupBy(sp => sp.SupplierOrContractorId)
                .Select(g => new { SupplierId = g.Key, Total = g.Sum(sp => sp.Amount) })
                .ToList();

            // حساب الباقي لكل مورد
            var supplierIds = invoiceTotals.Select(x => x.SupplierId).Union(paymentTotals.Select(x => x.SupplierId)).ToList();
            foreach (var supplierId in supplierIds)
            {
                var invoicesTotal = invoiceTotals.FirstOrDefault(x => x.SupplierId == supplierId)?.Total ?? 0;
                var paymentsTotal = paymentTotals.FirstOrDefault(x => x.SupplierId == supplierId)?.Total ?? 0;
                var balance = invoicesTotal - paymentsTotal;
                supplierBalances[supplierId] = balance;
            }

            // فحص الموردين الذين لديهم رصيد > الحد
            var suppliersWithBalance = supplierBalances
                .Where(kvp => kvp.Value > SupplierOverdueThreshold)
                .ToList();

            foreach (var kvp in suppliersWithBalance)
            {
                var supplierId = kvp.Key;
                var balance = kvp.Value;

                var supplier = _context.SuppliersOrContractors.Find(supplierId);
                var supplierName = supplier?.Name ?? "مورد غير معروف";

                CreateAutoNotification(
                    title: "رصيد مستحق للمورد",
                    message: $"المورد {supplierName} لديه رصيد مستحق قدره {balance:N2} ج.م - يرجى الدفع",
                    type: NotificationType.SupplierOverdue,
                    priority: balance > 10000 ? NotificationPriority.High : NotificationPriority.Medium,
                    relatedEntityId: supplierId,
                    relatedEntityType: "SupplierBalance",
                    renotifyWindowDays: 7,
                    actionUrl: null,
                    actionButtonText: null,
                    conditionDate: invoiceTotals.FirstOrDefault(x => x.SupplierId == supplierId)?.LastInvoiceDate);
            }
        }

        private void CheckExpiringContracts()
        {
            // ثلاث عائلات عقود، كل واحدة معزولة حتى لا يمنع فشل إحداها الباقي
            RunCheck(CheckExpiringLegacyContracts, nameof(CheckExpiringLegacyContracts));
            RunCheck(CheckExpiringLicenseContracts, nameof(CheckExpiringLicenseContracts));
            RunCheck(CheckExpiringSupervisionContracts, nameof(CheckExpiringSupervisionContracts));
        }

        private void CheckExpiringLegacyContracts()
        {
            // العقود القديمة (NewContracts) — مع Include للعميل حتى يظهر الاسم الحقيقي
            var expiryThreshold = DateTime.Now.AddDays(30);
            var expiringContracts = _context.NewContracts
                .Include(c => c.Client)
                .Where(c => c.EndDate.HasValue && c.EndDate <= expiryThreshold && c.EndDate > DateTime.Now)
                .ToList();

            foreach (var contract in expiringContracts)
            {
                var daysRemaining = (contract.EndDate!.Value - DateTime.Now).Days;
                CreateAutoNotification(
                    title: "انتهاء عقد",
                    message: $"عقد {contract.Client?.OwnerName ?? "العميل"} سينتهي خلال {daysRemaining} يوم",
                    type: NotificationType.ContractExpiring,
                    priority: daysRemaining <= 7 ? NotificationPriority.High : NotificationPriority.Medium,
                    relatedEntityId: contract.ID,
                    relatedEntityType: "Contract",
                    renotifyWindowDays: 7,
                    actionUrl: $"ContractDetails?id={contract.ID}",
                    actionButtonText: "رؤية العقد");
            }
        }

        private void CheckExpiringLicenseContracts()
        {
            // عقود التراخيص المهنية — EndDate حقيقي
            var expiryThreshold = DateTime.Now.AddDays(30);
            var expiringContracts = _context.ProfessionalLicenseContracts
                .Include(c => c.Client)
                .Where(c => c.EndDate.HasValue && c.EndDate <= expiryThreshold && c.EndDate > DateTime.Now)
                .ToList();

            foreach (var contract in expiringContracts)
            {
                var daysRemaining = (contract.EndDate!.Value - DateTime.Now).Days;
                var clientName = contract.Client?.OwnerName ?? "العميل";
                CreateAutoNotification(
                    title: "انتهاء عقد ترخيص",
                    message: $"عقد الترخيص {contract.ContractNumber} للعميل {clientName} سينتهي خلال {daysRemaining} يوم",
                    type: NotificationType.ContractExpiring,
                    priority: daysRemaining <= 7 ? NotificationPriority.High : NotificationPriority.Medium,
                    relatedEntityId: contract.ID,
                    relatedEntityType: "LicenseContract",
                    renotifyWindowDays: 7,
                    actionUrl: $"LicenseContractDetails?id={contract.ID}",
                    actionButtonText: "رؤية العقد");
            }
        }

        private void CheckExpiringSupervisionContracts()
        {
            // عقود الإشراف المهنية — حقل EndDate الحقيقي (v1.3.00) لا النص الحر ContractEndDate
            var expiryThreshold = DateTime.Now.AddDays(30);
            var expiringContracts = _context.ProfessionalSupervisionContracts
                .Include(c => c.Client)
                .Where(c => c.EndDate.HasValue && c.EndDate <= expiryThreshold && c.EndDate > DateTime.Now)
                .ToList();

            foreach (var contract in expiringContracts)
            {
                var daysRemaining = (contract.EndDate!.Value - DateTime.Now).Days;
                var clientName = contract.Client?.OwnerName ?? "العميل";
                CreateAutoNotification(
                    title: "انتهاء عقد إشراف",
                    message: $"عقد الإشراف {contract.ContractNumber} للعميل {clientName} سينتهي خلال {daysRemaining} يوم",
                    type: NotificationType.ContractExpiring,
                    priority: daysRemaining <= 7 ? NotificationPriority.High : NotificationPriority.Medium,
                    relatedEntityId: contract.ID,
                    relatedEntityType: "SupervisionContract",
                    renotifyWindowDays: 7,
                    actionUrl: $"SupervisionContractDetails?id={contract.ID}",
                    actionButtonText: "رؤية العقد");
            }
        }

        private void CheckEmployeeContractExpiry()
        {
            // فحص عقود الموظفين المنتهية خلال 30 يوم
            var expiryThreshold = DateTime.Now.AddDays(30);
            var employees = _context.Employees.Where(e => e.Status == EmployeeStatus.Active || e.Status == EmployeeStatus.OnLeave).ToList(); // لا تنبيهات عقود للسابقين

            foreach (var employee in employees)
            {
                if (employee.ContractEndDate.HasValue &&
                    employee.ContractEndDate <= expiryThreshold &&
                    employee.ContractEndDate > DateTime.Now)
                {
                    var daysRemaining = (employee.ContractEndDate.Value - DateTime.Now).Days;
                    CreateAutoNotification(
                        title: "انتهاء عقد موظف",
                        message: $"عقد الموظف {employee.Name} سينتهي خلال {daysRemaining} يوم",
                        type: NotificationType.EmployeeContractExpiring,
                        priority: daysRemaining <= 7 ? NotificationPriority.High : NotificationPriority.Medium,
                        relatedEntityId: employee.Id,
                        relatedEntityType: "Employee",
                        renotifyWindowDays: 7,
                        actionUrl: $"EmployeeDetails?id={employee.Id}",
                        actionButtonText: "رؤية الموظف");
                }
            }
        }

        private void CheckPausedProjects()
        {
            // فحص المشاريع المتوقفة
            var pausedProjects = _context.SiteProjects
                .Where(p => p.Status == "متوقفة")
                .ToList();

            foreach (var project in pausedProjects)
            {
                CreateAutoNotification(
                    title: "توقف مشروع",
                    message: $"المشروع {project.ProjectName} متوقف حالياً",
                    type: NotificationType.ProjectPaused,
                    priority: NotificationPriority.High,
                    relatedEntityId: project.Id,
                    relatedEntityType: "SiteProject",
                    renotifyWindowDays: 7,
                    actionUrl: $"ProjectDetails?id={project.Id}",
                    actionButtonText: "رؤية المشروع",
                    conditionDate: project.UpdatedAt ?? project.CreatedAt);
            }
        }

        private void CheckDelayedWorkflowSteps()
        {
            // فحص خطوات الـ Workflow المتأخرة (أكثر من أسبوع)
            var delayedThreshold = DateTime.Now.AddDays(-7);
            var delayedSteps = _context.WorkflowSteps
                .Where(ws => ws.StartDate.HasValue &&
                           ws.StartDate < delayedThreshold &&
                           ws.Status == "قيد التنفيذ")
                .ToList();

            foreach (var step in delayedSteps)
            {
                CreateAutoNotification(
                    title: "تأخر بند",
                    message: $"البند {step.Name} متأخر منذ {(DateTime.Now - step.StartDate!.Value).Days} يوم",
                    type: NotificationType.WorkflowStepDelayed,
                    priority: NotificationPriority.Medium,
                    relatedEntityId: step.Id,
                    relatedEntityType: "WorkflowStep",
                    renotifyWindowDays: 3,
                    actionUrl: $"WorkflowStepDetails?id={step.Id}",
                    actionButtonText: "رؤية البند",
                    conditionDate: step.StartDate);
            }
        }

        private void CheckDelayedSiteStages()
        {
            // فحص مراحل مشاريع المواقع المتأخرة: تجاوزت تاريخها المخطط ولم تُكمل،
            // ومشروعها غير مؤرشف
            var today = DateTime.Now.Date;
            var delayedStages = _context.SiteProjectStages
                .Include(s => s.Project)
                .Where(s => s.PlannedEndDate.HasValue &&
                            s.PlannedEndDate.Value < today &&
                            s.Status != "مكتملة" &&
                            !s.Project.IsArchived)
                .ToList();

            foreach (var stage in delayedStages)
            {
                var daysDelayed = (today - stage.PlannedEndDate!.Value.Date).Days;
                CreateAutoNotification(
                    title: "تأخر مرحلة مشروع",
                    message: $"مرحلة «{stage.StageName}» في مشروع «{stage.Project.ProjectName}» تجاوزت تاريخها المخطط منذ {daysDelayed} يوم ولم تُكمل بعد",
                    type: NotificationType.SiteStageDelayed,
                    priority: NotificationPriority.Medium,
                    relatedEntityId: stage.Id,
                    relatedEntityType: "SiteProjectStage",
                    renotifyWindowDays: 3,
                    actionUrl: $"ProjectDetails?id={stage.ProjectId}",
                    actionButtonText: "رؤية المشروع",
                    conditionDate: stage.PlannedEndDate);
            }
        }

        /// <summary>
        /// حذف جميع الإشعارات التلقائية (غير المخصصة)
        /// </summary>
        public void DeleteAllAutoNotifications()
        {
            var autoNotifications = _context.Notifications
                .Where(n => n.Type != NotificationType.General)
                .ToList();

            _context.Notifications.RemoveRange(autoNotifications);
            _context.SaveChanges();
        }

        /// <summary>
        /// فحص التذكيرات المجدولة وإرسالها
        /// (صفوف TodoPage اليدوية — مسار توصيلها الوحيد؛ الدلالات محفوظة كما هي:
        /// ReminderDate حلّ وقته و IsReminderSent = false ← تُعلَّم مرسلة وغير مقروءة وبأولوية عالية)
        /// </summary>
        public List<Notification> CheckScheduledReminders()
        {
            try
            {
                var now = DateTime.Now;

                // Find notifications that have a reminder date in the past or now, and haven't been sent yet
                var pendingReminders = _context.Notifications
                    .Where(n => n.ReminderDate.HasValue &&
                               n.ReminderDate <= now &&
                               !n.IsReminderSent)
                    .ToList();

                var remindersToSend = new List<Notification>();

                foreach (var reminder in pendingReminders)
                {
                    // Mark as sent
                    reminder.IsReminderSent = true;
                    reminder.IsRead = false; // Make it unread so it appears in the notification list
                    reminder.Priority = NotificationPriority.High; // Make it high priority
                    remindersToSend.Add(reminder);
                }

                if (remindersToSend.Count > 0)
                {
                    _context.SaveChanges();
                }

                return remindersToSend;
            }
            catch (Exception ex)
            {
                App.LogException(ex, "NotificationService.CheckScheduledReminders");
                return new List<Notification>();
            }
        }
    }
}
