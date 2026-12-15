using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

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
            return await _context.SiteProjectExpenses
                .Include(e => e.Stage)
                .Where(e => e.SiteProjectId == projectId)
                .OrderByDescending(e => e.Date)
                .ThenByDescending(e => e.Id)
                .ToListAsync();
        }

        public async Task<List<SiteProjectExpense>> GetLicenseContractExpensesAsync(int licenseContractId)
        {
            return await _context.SiteProjectExpenses
                .Where(e => e.LicenseContractId == licenseContractId)
                .OrderByDescending(e => e.Date)
                .ThenByDescending(e => e.Id)
                .ToListAsync();
        }

        /// <summary>التحقق من قواعد الربط: مشروع+مرحلة نهائية، أو عقد خدمة بلا مرحلة.</summary>
        private async Task ValidateAsync(SiteProjectExpense expense)
        {
            // تطبيع حتمي (قاعدة W2): مصروفات النيابة PassThrough لا تدخل أساس الأتعاب أبدًا.
            // IncludeInFeeBase قيمة bool افتراضية true في الموديل، فلا يمكن تمييز «تجاوز
            // يدوي مقصود» عن «القيمة الافتراضية» — لذلك يُفرض هنا في الخدمة حتى لا يستحق
            // أي مسار إنشاء غير واجهة المستخدم أتعابًا على مصروف نيابة بصمت. يبقى العلم
            // مؤثرًا لمصروفات ProjectCost فقط (استبعاد يدوي لتكلفة مشروع من الأساس).
            if (expense.ExpenseKind == SiteExpenseKind.PassThrough)
                expense.IncludeInFeeBase = false;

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
            }
            else
            {
                bool licenseExists = await _context.ProfessionalLicenseContracts.AnyAsync(c => c.ID == expense.LicenseContractId.Value);
                if (!licenseExists)
                    throw new Exception("عقد الخدمة غير موجود");

                expense.StageId = null; // مصروفات عقود الخدمة بلا مراحل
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
            await ValidateAsync(expense);
            expense.UpdatedAtUtc = DateTime.UtcNow;
            _context.SiteProjectExpenses.Add(expense);
            await _context.SaveChangesAsync();

            await ApplyFeeHookSafelyAsync(() => _feeService.OnExpenseSavedAsync(expense), expense.SiteProjectId, "حفظ مصروف");
            return expense;
        }

        public async Task<SiteProjectExpense> UpdateExpenseAsync(SiteProjectExpense expense)
        {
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
