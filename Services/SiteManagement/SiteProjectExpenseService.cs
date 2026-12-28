using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>
    /// خدمة مصروفات مشاريع المواقع وعقود الخدمة (v1.3.00).
    /// نقطة النداء الوحيدة لحفظ/حذف المصروفات حتى يبقى سجل استحقاق الأتعاب
    /// متزامنًا دائمًا عبر SupervisionFeeService (آلية الفروق).
    /// </summary>
    public class SiteProjectExpenseService
    {
        private readonly AppDbContext _context;
        private readonly SupervisionFeeService _feeService;

        public SiteProjectExpenseService(AppDbContext context)
        {
            _context = context;
            _feeService = new SupervisionFeeService(context);
        }

        public async Task<List<SiteProjectExpense>> GetProjectExpensesAsync(int projectId)
        {
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-expense", (projectId).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.View);
            return await _context.SiteProjectExpenses
                .Include(e => e.Stage)
                .Where(e => e.SiteProjectId == projectId)
                .OrderByDescending(e => e.Date)
                .ThenByDescending(e => e.Id)
                .ToListAsync();
        }

        public async Task<List<SiteProjectExpense>> GetLicenseContractExpensesAsync(int licenseContractId)
        {
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-expense", (licenseContractId).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.View);
            return await _context.SiteProjectExpenses
                .Where(e => e.LicenseContractId == licenseContractId)
                .OrderByDescending(e => e.Date)
                .ThenByDescending(e => e.Id)
                .ToListAsync();
        }

        /// <summary>التحقق من قواعد الربط: مشروع+مرحلة نهائية، أو عقد خدمة بلا مرحلة.</summary>
        private async Task ValidateAsync(SiteProjectExpense expense)
        {
            // تطبيع حتمي: مصروف نيابة بلا بند أتعاب لا يستحق أتعابًا
            // أبدًا (IncludeInFeeBase افتراضي true فلا يميّز قصدًا).
            // نيابة مسندة لبند (فرش اشتراه المكتب نيابة عن العميل)
            // تستحق نسبة بندها فوق مبلغها القابل للاسترداد، والعلم
            // يبقى استبعادًا يدويًا صريحًا في الحالتين.
            if (expense.ExpenseKind == SiteExpenseKind.PassThrough
                && !expense.FeeItemId.HasValue)
                expense.IncludeInFeeBase = false;

            // قصد «بدون بند أتعاب» الصريح (إنشاءً وتعديلًا على
            // السواء): لا بند ولا دخول في أي أساس أتعاب.
            if (expense.ExplicitlyNoFeeItem)
            {
                expense.FeeItemId = null;
                expense.IncludeInFeeBase = false;
            }

            if (expense.Date == default)
                throw new Exception("تاريخ المصروف مطلوب");

            bool hasProject = expense.SiteProjectId.HasValue;
            bool hasLicense = expense.LicenseContractId.HasValue;
            if (hasProject == hasLicense)
                throw new Exception("المصروف يجب أن يرتبط بمشروع موقع أو بعقد خدمة — لا الاثنين معًا ولا لا شيء");

            if (hasProject)
            {
                bool projectExists = await _context.SiteProjects.AnyAsync(p => p.Id == expense.SiteProjectId.Value);
                if (!projectExists)
                    throw new Exception("المشروع غير موجود");

                if (!expense.StageId.HasValue)
                    throw new Exception("كل مصروف مشروع يجب أن يرتبط بمرحلة");

                var stage = await _context.SiteProjectStages
                    .FirstOrDefaultAsync(s => s.Id == expense.StageId.Value)
                    ?? throw new Exception("المرحلة غير موجودة");
                if (stage.ProjectId != expense.SiteProjectId.Value)
                    throw new Exception("المرحلة لا تخص هذا المشروع");

                bool hasChildren = await _context.SiteProjectStages
                    .AnyAsync(s => s.ParentStageId == stage.Id);
                if (hasChildren)
                    throw new Exception("الربط يكون على المراحل النهائية فقط — هذه مرحلة أم لها مراحل فرعية");

                if (expense.FeeItemId.HasValue)
                {
                    var project = await _context.SiteProjects
                        .FirstOrDefaultAsync(p => p.Id == expense.SiteProjectId.Value);
                    var item = await _context.SupervisionFeeItems
                        .FirstOrDefaultAsync(i => i.Id == expense.FeeItemId.Value);
                    if (item == null || project?.SupervisionContractId == null
                        || item.SupervisionContractId != project.SupervisionContractId.Value)
                        throw new Exception("بند الأتعاب المختار لا يخص عقد إشراف هذا المشروع");
                }
            }
            else
            {
                bool licenseExists = await _context.ProfessionalLicenseContracts.AnyAsync(c => c.ID == expense.LicenseContractId.Value);
                if (!licenseExists)
                    throw new Exception("عقد الخدمة غير موجود");

                expense.StageId = null; // مصروفات عقود الخدمة بلا مراحل
                expense.FeeItemId = null; // وبنود الأتعاب لعقود النسبة فقط
            }

            if (expense.Amount <= 0)
                throw new Exception("مبلغ المصروف يجب أن يكون أكبر من صفر");
        }

        // نداءات ربط الأتعاب لا تُسقط عمليات المصروفات أبدًا (نفس تصميم SiteStageService):
        // أي فشل يُسجَّل في سجل تدقيق المشروع بدلًا من أن يمر بصمت أو يكسر الحفظ.
        private async Task ApplyFeeHookSafelyAsync(Func<Task> hook, int? projectId, string operation)
        {
            try
            {
                await hook();
            }
            catch (Exception ex)
            {
                if (!projectId.HasValue) return;
                try
                {
                    _context.SiteAuditLogs.Add(new SiteAuditLog
                    {
                        ProjectId = projectId.Value,
                        EventType = "SupervisionFeeError",
                        Description = $"تعذّر تحديث استحقاق أتعاب الإشراف ({operation}) — {ex.Message}",
                        PerformedAt = DateTime.UtcNow
                    });
                    await _context.SaveChangesAsync();
                }
                catch
                {
                    // حتى فشل كتابة سجل التدقيق لا يكسر عملية المصروف نفسها
                }
            }
        }

        public async Task<SiteProjectExpense> CreateExpenseAsync(SiteProjectExpense expense)
        {
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-expense", (expense.Id).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.Create, amount: expense.Amount);

            // افتراضيًا مصروف الموقع الجديد على بند التشطيب (أو بند
            // العقد القائم) ما لم يختر المستخدم بندًا، أو يختار
            // صراحة «بدون بند أتعاب» (ExplicitlyNoFeeItem)، أو
            // يستبعده بإلغاء IncludeInFeeBase. التعديل لا يُسند
            // رجعيًا، و«بدون بند» فيه يصفّر البند والأساس معًا.
            if (!expense.FeeItemId.HasValue && !expense.ExplicitlyNoFeeItem
                && expense.SiteProjectId.HasValue
                && expense.IncludeInFeeBase
                && expense.ExpenseKind == SiteExpenseKind.ProjectCost)
            {
                var project = await _context.SiteProjects
                    .FirstOrDefaultAsync(p => p.Id == expense.SiteProjectId.Value);
                if (project?.SupervisionContractId.HasValue == true)
                {
                    var contract = await _context.ProfessionalSupervisionContracts
                        .FirstOrDefaultAsync(c => c.ID == project.SupervisionContractId.Value);
                    if (contract?.EffectiveKind == SupervisionContractKind.Percentage)
                    {
                        await _feeService.EnsureFeeItemsAsync(contract, isNewContract: false);
                        var item = await _feeService.ResolveDefaultFeeItemAsync(
                            contract.ID, SupervisionFeeItemKind.Finishing);
                        expense.FeeItemId = item?.Id;
                    }
                }
            }
            await ValidateAsync(expense);
            expense.UpdatedAtUtc = DateTime.UtcNow;
            _context.SiteProjectExpenses.Add(expense);
            await _context.SaveChangesAsync();

            await ApplyFeeHookSafelyAsync(() => _feeService.OnExpenseSavedAsync(expense), expense.SiteProjectId, "حفظ مصروف");
            return expense;
        }

        public async Task<SiteProjectExpense> UpdateExpenseAsync(SiteProjectExpense expense)
        {
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-expense", (expense.Id).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.Edit, amount: expense.Amount);
            var existing = await _context.SiteProjectExpenses
                .FirstOrDefaultAsync(e => e.Id == expense.Id)
                ?? throw new Exception("المصروف غير موجود");

            await ValidateAsync(expense);

            // لقطة بالقيم القديمة قبل الكتابة فوقها — لازمة لتصفير الاستحقاق عند نقل
            // المصروف من مشروع إلى عقد خدمة (OnExpenseSaved وحده لا يراه بعد النقل)
            var snapshot = new SiteProjectExpense
            {
                Id = existing.Id,
                SiteProjectId = existing.SiteProjectId,
                StageId = existing.StageId,
                LicenseContractId = existing.LicenseContractId,
                Amount = existing.Amount,
                ExpenseKind = existing.ExpenseKind,
                FeeItemId = existing.FeeItemId,
                IncludeInFeeBase = existing.IncludeInFeeBase
            };
            if (snapshot.SiteProjectId.HasValue && !expense.SiteProjectId.HasValue)
            {
                await ApplyFeeHookSafelyAsync(() => _feeService.OnExpenseDeletedAsync(snapshot), snapshot.SiteProjectId, "نقل مصروف إلى عقد خدمة");
            }

            existing.SiteProjectId = expense.SiteProjectId;
            existing.StageId = expense.StageId;
            existing.LicenseContractId = expense.LicenseContractId;
            existing.Date = expense.Date;
            existing.Description = expense.Description;
            existing.Category = expense.Category;
            existing.ExpenseKind = expense.ExpenseKind;
            existing.FeeItemId = expense.FeeItemId;
            existing.IncludeInFeeBase = expense.IncludeInFeeBase;
            existing.PaidBy = expense.PaidBy;
            existing.Amount = expense.Amount;
            existing.PaymentMethod = expense.PaymentMethod;
            existing.Notes = expense.Notes;
            existing.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            await ApplyFeeHookSafelyAsync(() => _feeService.OnExpenseSavedAsync(existing), existing.SiteProjectId, "تعديل مصروف");
            return existing;
        }

        public async Task DeleteExpenseAsync(int expenseId)
        {
            // فحص صلاحية الحذف قبل أي أثر جانبي: كان عكس استحقاق
            // الأتعاب (صف معاكس محفوظ في الدفتر) يسبق حذف المصروف،
            // فيعكس غيرُ المدير الاستحقاق ثم يرفض حارس الحفظ حذف
            // المصروف نفسه فيختل الدفتر. الرفض هنا أولًا برسالة عربية.
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Delete))
                throw new PermissionDeniedException(
                    AppPermission.Delete,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Delete));
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "site-expense", (expenseId).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.Delete);

            var existing = await _context.SiteProjectExpenses
                .FirstOrDefaultAsync(e => e.Id == expenseId)
                ?? throw new Exception("المصروف غير موجود");

            // تصفير الاستحقاق أولًا (صف معاكس في السجل) ثم حذف المصروف نفسه
            await ApplyFeeHookSafelyAsync(() => _feeService.OnExpenseDeletedAsync(existing), existing.SiteProjectId, "حذف مصروف");

            _context.SiteProjectExpenses.Remove(existing);
            await _context.SaveChangesAsync();
        }
    }
}
