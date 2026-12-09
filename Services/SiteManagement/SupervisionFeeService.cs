using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>ملخص أتعاب عقد إشراف: مستحق / محصّل / متبقٍّ + مبالغ مدفوعة نيابةً عن العميل.</summary>
    public class SupervisionFeeSummary
    {
        public int ContractId { get; set; }
        public SupervisionContractKind Kind { get; set; }
        public decimal? AgreedFees { get; set; }        // TotalFees المتفق عليه (ثابت/خدمة)
        public decimal AccruedFees { get; set; }         // مجموع سجل الاستحقاق (نسبة/ثابت) — وللخدمة = الأتعاب المتفق عليها
        public Dictionary<int, decimal> AccruedPerStage { get; set; } = new();
        public decimal CollectedFees { get; set; }
        public decimal RemainingFees { get; set; }
        public decimal RecoverablePaid { get; set; }     // PassThrough دفعه المكتب نيابةً عن العميل
        public decimal RecoverableCollected { get; set; }
        public decimal RecoverableRemaining { get; set; }
    }

    /// <summary>
    /// خدمة أتمتة أتعاب الإشراف (v1.3.00).
    /// كل الاستحقاقات تُكتب في سجل Append-only (SupervisionFeeAccruals) بآلية
    /// الفروق (Delta): الهدف المحسوب − المسجّل فعليًا = صف جديد. بهذا تبقى
    /// التعديلات والحذف وتغييرات الشروط (للأمام فقط) صحيحة وقابلة للتدقيق.
    /// </summary>
    public class SupervisionFeeService
    {
        private readonly AppDbContext _context;

        public SupervisionFeeService(AppDbContext context)
        {
            _context = context;
        }

        // ===================== الشروط (Terms) =====================

        /// <summary>يكتب صف شروط جديدًا إن اختلفت شروط العقد الحالية عن آخر صف مسجّل (أو لا يوجد صف بعد).</summary>
        public async Task RecordTermsIfChangedAsync(ProfessionalSupervisionContract contract, string? changedByUser = null, string? note = null)
        {
            var last = await _context.SupervisionFeeTermsHistory
                .Where(t => t.SupervisionContractId == contract.ID)
                .OrderByDescending(t => t.EffectiveFrom)
                .ThenByDescending(t => t.Id)
                .FirstOrDefaultAsync();

            if (last != null &&
                last.FeesType == contract.FeesType &&
                last.ContractKind == contract.EffectiveKind &&
                last.FeesPercentage == contract.FeesPercentage &&
                last.TotalFees == contract.TotalFees)
            {
                return; // لا تغيير
            }

            _context.SupervisionFeeTermsHistory.Add(new SupervisionFeeTermsHistory
            {
                SupervisionContractId = contract.ID,
                FeesType = contract.FeesType,
                ContractKind = contract.EffectiveKind,
                FeesPercentage = contract.FeesPercentage,
                TotalFees = contract.TotalFees,
                EffectiveFrom = DateTime.Now,
                ChangedByUser = changedByUser,
                Note = note,
                CreatedAt = DateTime.Now
            });
            await _context.SaveChangesAsync();
        }

        // ===================== توزيع المبلغ الثابت =====================

        /// <summary>المراحل النهائية (Leaf) فقط: مرحلة لا توجد مرحلة أخرى تشير إليها كأب.</summary>
        public static List<SiteProjectStage> GetLeafStages(IEnumerable<SiteProjectStage> stages)
        {
            var list = stages.ToList();
            var parentIds = new HashSet<int>(list.Where(s => s.ParentStageId.HasValue).Select(s => s.ParentStageId!.Value));
            return list.Where(s => !parentIds.Contains(s.Id)).ToList();
        }

        /// <summary>
        /// أنصبة عقد المبلغ الثابت على المراحل النهائية داخل النطاق:
        /// الـ Override اليدوي أولًا، والباقي بالوزن (أو بالتساوي عند غياب الأوزان)،
        /// وباقي التقريب بالكامل لآخر مرحلة بترتيب SortOrder حتى يطابق المجموع TotalFees بالقرش.
        /// </summary>
        public Dictionary<int, decimal> ComputeFixedShares(SiteProject project, decimal totalFees)
        {
            var shares = new Dictionary<int, decimal>();
            var inScope = GetLeafStages(project.Stages).Where(s => s.IsInContractScope).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
            if (inScope.Count == 0) return shares;

            decimal remaining = totalFees;
            var weighted = new List<SiteProjectStage>();
            foreach (var stage in inScope)
            {
                if (stage.FixedFeeShareOverride.HasValue)
                {
                    shares[stage.Id] = Math.Round(stage.FixedFeeShareOverride.Value, 2);
                    remaining -= shares[stage.Id];
                }
                else
                {
                    weighted.Add(stage);
                }
            }

            if (weighted.Count > 0)
            {
                decimal weightSum = weighted.Sum(s => s.Weight);
                foreach (var stage in weighted)
                {
                    decimal raw = weightSum > 0
                        ? remaining * stage.Weight / weightSum
                        : remaining / weighted.Count;
                    shares[stage.Id] = Math.Round(raw, 2);
                }
            }

            // باقي التقريب لآخر مرحلة
            decimal diff = Math.Round(totalFees - shares.Values.Sum(), 2);
            if (diff != 0m)
            {
                int lastId = inScope[^1].Id;
                shares[lastId] = Math.Round(shares[lastId] + diff, 2);
            }

            return shares;
        }

        /// <summary>
        /// النصيب الفعّال لمرحلة: إن سبق لها استحقاق فالنصيب مُثبّت من آخر حدث
        /// (BasisAmount) ولا يتأثر بتغيّر الأوزان لاحقًا؛ وإلا النصيب المحسوب الآن.
        /// </summary>
        private async Task<decimal> GetEffectiveShareAsync(int stageId, Dictionary<int, decimal> computedShares)
        {
            var lastAccrual = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.StageProgress && a.SourceId == stageId && a.BasisAmount.HasValue)
                .OrderByDescending(a => a.Id)
                .FirstOrDefaultAsync();
            if (lastAccrual != null) return lastAccrual.BasisAmount!.Value;
            return computedShares.TryGetValue(stageId, out var share) ? share : 0m;
        }

        // ===================== أحداث الاستحقاق =====================

        /// <summary>
        /// تصفية استحقاق التقدم لمرحلة واحدة إلى صفر (قيود عكسية تحت كل عقد ظهر في دفترها).
        /// يُستخدم عند إخراج المرحلة من نطاق العقد: مرحلة خارج النطاق لا يبقى لها استحقاق قائم.
        /// </summary>
        private async Task ReverseStageProgressAccrualsAsync(int projectId, int stageId, string note)
        {
            var groups = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.StageProgress && a.SourceId == stageId)
                .GroupBy(a => a.SupervisionContractId)
                .Select(g => new { ContractId = g.Key, Total = g.Sum(a => a.Amount) })
                .ToListAsync();

            bool added = false;
            foreach (var group in groups)
            {
                if (group.Total == 0m) continue;
                _context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
                {
                    SupervisionContractId = group.ContractId,
                    SiteProjectId = projectId,
                    StageId = stageId,
                    SourceType = SupervisionAccrualSource.StageProgress,
                    SourceId = stageId,
                    Amount = -group.Total,
                    BasisAmount = null,
                    AppliedPercentage = null,
                    CreatedAt = DateTime.Now,
                    Note = note
                });
                added = true;
            }
            if (added) await _context.SaveChangesAsync();
        }

        /// <summary>
        /// مصالحة شاملة لاستحقاقات «المبلغ الثابت» لمشروع بعد تعديل نطاق المراحل أو
        /// الأنصبة اليدوية من شاشات الإدارة: المراحل خارج النطاق تُصفَّى إلى صفر،
        /// والمراحل داخل النطاق تُصالَح إلى (نصيبها المجمّد × نسبة تقدمها الحالية)
        /// دون إعادة توزيع بأثر رجعي — التجميد يحترم قاعدة «تغيير الشروط يسري للأمام فقط».
        /// </summary>
        public async Task ReconcileProjectFixedAccrualsAsync(int projectId)
        {
            var project = await _context.SiteProjects
                .Include(p => p.Stages)
                .FirstOrDefaultAsync(p => p.Id == projectId);
            if (project == null) return;

            var leaves = GetLeafStages(project.Stages);
            foreach (var leaf in leaves.Where(s => !s.IsInContractScope))
            {
                await ReverseStageProgressAccrualsAsync(project.Id, leaf.Id,
                    "مصالحة بعد تعديل نطاق المراحل — تصفية استحقاق مرحلة خارج النطاق");
            }

            if (!project.SupervisionContractId.HasValue) return;
            var contract = await _context.ProfessionalSupervisionContracts
                .FirstOrDefaultAsync(c => c.ID == project.SupervisionContractId.Value);
            if (contract == null || contract.EffectiveKind != SupervisionContractKind.FixedAmount) return;
            if (!contract.TotalFees.HasValue || contract.TotalFees.Value <= 0) return;

            var shares = ComputeFixedShares(project, contract.TotalFees.Value);
            bool added = false;
            foreach (var stage in leaves.Where(s => s.IsInContractScope))
            {
                decimal share = await GetEffectiveShareAsync(stage.Id, shares);
                decimal target = Math.Round(share * stage.ProgressPercentage / 100m, 2);
                decimal current = await _context.SupervisionFeeAccruals
                    .Where(a => a.SourceType == SupervisionAccrualSource.StageProgress && a.SourceId == stage.Id)
                    .SumAsync(a => a.Amount);
                decimal delta = Math.Round(target - current, 2);
                if (delta == 0m) continue;

                _context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
                {
                    SupervisionContractId = contract.ID,
                    SiteProjectId = project.Id,
                    StageId = stage.Id,
                    SourceType = SupervisionAccrualSource.StageProgress,
                    SourceId = stage.Id,
                    Amount = delta,
                    BasisAmount = share,
                    AppliedPercentage = null,
                    CreatedAt = DateTime.Now,
                    Note = "مصالحة الاستحقاق بعد تعديل نطاق المراحل أو أنصبتها"
                });
                added = true;
            }
            if (added) await _context.SaveChangesAsync();
        }

        /// <summary>
        /// يُستدعى بعد أي تغيير في تقدم مرحلة (تحديث/إكمال/إعادة فتح).
        /// يعمل فقط لعقود «مبلغ ثابت» المرتبطة بالمشروع، وعلى المراحل النهائية داخل النطاق.
        /// </summary>
        public async Task OnStageProgressChangedAsync(SiteProjectStage stage, decimal oldProgress, decimal newProgress)
        {
            // تحميل المشروع بمراحله كاملة من قاعدة البيانات دائمًا: الاعتماد على
            // stage.Project قد يعطي مجموعة مراحل جزئية (المرحلة الحالية فقط بفعل
            // الـ Fixup) فيفسد فحص الـ Leaf وتوزيع الأنصبة بالكامل.
            var project = await _context.SiteProjects
                .Include(p => p.Stages)
                .FirstOrDefaultAsync(p => p.Id == stage.ProjectId);
            if (project == null || !project.SupervisionContractId.HasValue) return;

            // مراحل نهائية فقط — المرحلة الأم تجميع للعرض ولا تستحق بذاتها
            if (project.Stages.Any(s => s.ParentStageId == stage.Id)) return;
            if (!stage.IsInContractScope)
            {
                // مرحلة خارج نطاق العقد لا يجوز أن يبقى لها استحقاق قائم:
                // صفِّ أي استحقاق تقدم سابق تحت العقد/العقود المسجلة في الدفتر.
                await ReverseStageProgressAccrualsAsync(project.Id, stage.Id,
                    "إخراج المرحلة من نطاق العقد — تصفية استحقاق التقدم");
                return;
            }

            var contract = await _context.ProfessionalSupervisionContracts
                .FirstOrDefaultAsync(c => c.ID == project.SupervisionContractId.Value);
            if (contract == null || contract.EffectiveKind != SupervisionContractKind.FixedAmount) return;
            if (!contract.TotalFees.HasValue || contract.TotalFees.Value <= 0) return;

            var shares = ComputeFixedShares(project, contract.TotalFees.Value);
            decimal share = await GetEffectiveShareAsync(stage.Id, shares);
            if (share <= 0) return;

            decimal target = Math.Round(share * newProgress / 100m, 2);
            decimal current = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.StageProgress && a.SourceId == stage.Id)
                .SumAsync(a => a.Amount);
            decimal delta = Math.Round(target - current, 2);
            if (delta == 0m) return;

            _context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
            {
                SupervisionContractId = contract.ID,
                SiteProjectId = project.Id,
                StageId = stage.Id,
                SourceType = SupervisionAccrualSource.StageProgress,
                SourceId = stage.Id,
                Amount = delta,
                BasisAmount = share,
                AppliedPercentage = null,
                CreatedAt = DateTime.Now,
                Note = $"تقدم المرحلة من {oldProgress:F1}% إلى {newProgress:F1}%"
            });
            await _context.SaveChangesAsync();
        }

        /// <summary>
        /// يُستدعى بعد حفظ مصروف (إنشاء/تعديل) لعقود «نسبة مئوية»:
        /// الهدف = مبلغ المصروف × النسبة، ويُكتب الفرق فقط.
        /// النسبة المستخدمة لمصروف قائم هي النسبة المثبتة عند أول استحقاق له
        /// (تغيير الشروط يسري للأمام فقط)؛ والمصروف الجديد يأخذ نسبة العقد الحالية.
        /// </summary>
        public async Task OnExpenseSavedAsync(SiteProjectExpense expense)
        {
            if (!expense.SiteProjectId.HasValue || !expense.StageId.HasValue) return;

            var project = await _context.SiteProjects.FirstOrDefaultAsync(p => p.Id == expense.SiteProjectId.Value);
            if (project == null) return;
            if (!project.SupervisionContractId.HasValue)
            {
                // فُكّ ارتباط المشروع بالعقد بعد استحقاق سابق — صفّر البقايا حتى لا يبقى استحقاق يتيم
                await ReconcileOrphanedExpenseAccrualAsync(expense);
                return;
            }

            var contract = await _context.ProfessionalSupervisionContracts
                .FirstOrDefaultAsync(c => c.ID == project.SupervisionContractId.Value);
            if (contract == null) return;
            if (contract.EffectiveKind != SupervisionContractKind.Percentage)
            {
                // تغيّر نوع العقد بعيدًا عن «نسبة» بعد استحقاق سابق لهذا المصروف — صفّر البقايا
                await ReconcileOrphanedExpenseAccrualAsync(expense);
                return;
            }

            decimal? appliedPct = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.ExpensePercentage && a.SourceId == expense.Id && a.AppliedPercentage.HasValue)
                .OrderBy(a => a.Id)
                .Select(a => a.AppliedPercentage)
                .FirstOrDefaultAsync();
            decimal pct = appliedPct ?? contract.FeesPercentage;
            if (pct <= 0)
            {
                await ReconcileExpenseAccrualAsync(expense, contract.ID, 0m, appliedPct, "تصفير استحقاق — لا نسبة مطبقة");
                return;
            }

            // مصروفات النيابة (PassThrough) لا تدخل أساس الأتعاب أبدًا — طبقة حماية ثانية
            // بعد تطبيع SiteProjectExpenseService، لأي نداء مباشر لهذه الخدمة
            decimal target = expense.IncludeInFeeBase && expense.ExpenseKind == SiteExpenseKind.ProjectCost
                ? Math.Round(expense.Amount * pct / 100m, 2)
                : 0m;

            await ReconcileExpenseAccrualAsync(expense, contract.ID, target, pct, "استحقاق نسبة من مصروف");
        }

        /// <summary>يُستدعى قبل حذف مصروف: يُصفّر استحقاقه بصف معاكس داخل السجل.</summary>
        public async Task OnExpenseDeletedAsync(SiteProjectExpense expense)
        {
            if (!expense.SiteProjectId.HasValue) return;
            var project = await _context.SiteProjects.FirstOrDefaultAsync(p => p.Id == expense.SiteProjectId.Value);

            decimal? appliedPct = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.ExpensePercentage && a.SourceId == expense.Id && a.AppliedPercentage.HasValue)
                .OrderBy(a => a.Id)
                .Select(a => a.AppliedPercentage)
                .FirstOrDefaultAsync();

            int? contractId = project?.SupervisionContractId;
            if (!contractId.HasValue)
            {
                // لا عقد مرتبطًا بالمشروع حاليًا — استخدم عقد صفوف الاستحقاق القائمة إن وُجدت
                var firstRow = await _context.SupervisionFeeAccruals
                    .Where(a => a.SourceType == SupervisionAccrualSource.ExpensePercentage && a.SourceId == expense.Id)
                    .OrderBy(a => a.Id)
                    .FirstOrDefaultAsync();
                if (firstRow == null) return;
                contractId = firstRow.SupervisionContractId;
            }

            await ReconcileExpenseAccrualAsync(expense, contractId.Value, 0m, appliedPct, "عكس استحقاق مصروف محذوف");
        }

        /// <summary>يصفّر استحقاقات مصروف لم يعد مشروعُه مرتبطًا بأي عقد، باستخدام عقد الصفوف القائمة نفسها.</summary>
        private async Task ReconcileOrphanedExpenseAccrualAsync(SiteProjectExpense expense)
        {
            var firstRow = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.ExpensePercentage && a.SourceId == expense.Id)
                .OrderBy(a => a.Id)
                .FirstOrDefaultAsync();
            if (firstRow == null) return;

            await ReconcileExpenseAccrualAsync(expense, firstRow.SupervisionContractId, 0m,
                firstRow.AppliedPercentage, "عكس استحقاق مصروف لم يعد مرتبطًا بعقد إشراف");
        }

        /// <summary>
        /// يجعل مجموع صفوف هذا المصروف في السجل يساوي الهدف، مع إصلاح الإسناد:
        /// الصفوف المسجّلة تحت عقد أو مرحلة غير الحاليين (نُقل المصروف بين المراحل
        /// أو بين المشاريع/العقود عند التعديل) تُعكَس بصفوف مقابلة تحت عقدها
        /// ومرحلتها ومشروعها الأصلي، ويُكتب الفرق المتبقي تحت العقد والمرحلة
        /// الحاليين — فتبقى مجاميع كل عقد وكل مرحلة صحيحة دون تعديل أي صف قائم
        /// (Append-only)، ولا ازدواج عند إعادة الحفظ لأن الحساب كله فروق.
        /// </summary>
        private async Task ReconcileExpenseAccrualAsync(SiteProjectExpense expense, int contractId, decimal target, decimal? appliedPct, string note)
        {
            var rows = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.ExpensePercentage && a.SourceId == expense.Id)
                .ToListAsync();
            if (rows.Count == 0 && target == 0m) return;

            bool changed = false;
            decimal matchedNet = 0m;
            foreach (var group in rows.GroupBy(a => new { a.SupervisionContractId, a.StageId }))
            {
                decimal net = group.Sum(a => a.Amount);
                if (group.Key.SupervisionContractId == contractId && group.Key.StageId == expense.StageId)
                {
                    matchedNet += net;
                }
                else if (net != 0m)
                {
                    _context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
                    {
                        SupervisionContractId = group.Key.SupervisionContractId,
                        SiteProjectId = group.First().SiteProjectId,
                        StageId = group.Key.StageId,
                        SourceType = SupervisionAccrualSource.ExpensePercentage,
                        SourceId = expense.Id,
                        Amount = -net,
                        BasisAmount = expense.Amount,
                        AppliedPercentage = appliedPct,
                        CreatedAt = DateTime.Now,
                        Note = "نقل إسناد استحقاق مصروف إلى مرحلة/عقد آخر"
                    });
                    changed = true;
                }
            }

            decimal delta = Math.Round(target - matchedNet, 2);
            if (delta != 0m)
            {
                _context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
                {
                    SupervisionContractId = contractId,
                    SiteProjectId = expense.SiteProjectId!.Value,
                    StageId = expense.StageId,
                    SourceType = SupervisionAccrualSource.ExpensePercentage,
                    SourceId = expense.Id,
                    Amount = delta,
                    BasisAmount = expense.Amount,
                    AppliedPercentage = appliedPct,
                    CreatedAt = DateTime.Now,
                    Note = note
                });
                changed = true;
            }

            if (changed) await _context.SaveChangesAsync();
        }

        // ===================== التحصيل =====================

        /// <summary>
        /// ربط (أو تحديث ربط) دفعة عميل قائمة بعقد إشراف وتخصيصها أتعابًا أو استردادًا.
        /// لا يُنشئ أي Transaction جديدة — يربط الموجود فقط حتى لا تتأثر أرصدة العملاء.
        /// </summary>
        public async Task<SupervisionFeeCollection> RecordCollectionAsync(int contractId, int transactionId, SupervisionCollectionAllocation allocatedTo, decimal amount)
        {
            if (amount <= 0) throw new Exception("مبلغ التخصيص يجب أن يكون أكبر من صفر");

            var contract = await _context.ProfessionalSupervisionContracts.FirstOrDefaultAsync(c => c.ID == contractId)
                ?? throw new Exception("عقد الإشراف غير موجود");
            var transaction = await _context.Transactions.FirstOrDefaultAsync(t => t.ID == transactionId)
                ?? throw new Exception("المعاملة غير موجودة");
            if (transaction.ClientId != contract.ClientId)
                throw new Exception("المعاملة لا تخص عميل هذا العقد");

            var existing = await _context.SupervisionFeeCollections
                .FirstOrDefaultAsync(c => c.TransactionId == transactionId && c.AllocatedTo == allocatedTo);

            if (existing != null && existing.SupervisionContractId != contractId)
                throw new Exception("هذه المعاملة مخصصة مسبقًا لعقد إشراف آخر — عدّل التخصيص من ذلك العقد");

            decimal otherAllocations = await _context.SupervisionFeeCollections
                .Where(c => c.TransactionId == transactionId && c.AllocatedTo != allocatedTo)
                .SumAsync(c => c.Amount);
            if (otherAllocations + amount > transaction.Amount)
                throw new Exception("مجموع التخصيصات يتجاوز مبلغ المعاملة");

            if (existing != null)
            {
                existing.SupervisionContractId = contractId;
                existing.Amount = amount;
                existing.UpdatedAtUtc = DateTime.UtcNow;
            }
            else
            {
                existing = new SupervisionFeeCollection
                {
                    SupervisionContractId = contractId,
                    TransactionId = transactionId,
                    AllocatedTo = allocatedTo,
                    Amount = amount
                };
                _context.SupervisionFeeCollections.Add(existing);
            }
            await _context.SaveChangesAsync();
            return existing;
        }

        // ===================== الملخصات =====================

        public async Task<decimal> GetStageAccruedAsync(int stageId)
        {
            return await _context.SupervisionFeeAccruals
                .Where(a => a.StageId == stageId)
                .SumAsync(a => a.Amount);
        }

        public async Task<SupervisionFeeSummary> GetContractFeeSummaryAsync(int contractId)
        {
            var contract = await _context.ProfessionalSupervisionContracts
                .FirstOrDefaultAsync(c => c.ID == contractId)
                ?? throw new Exception("عقد الإشراف غير موجود");

            var summary = new SupervisionFeeSummary
            {
                ContractId = contractId,
                Kind = contract.EffectiveKind,
                AgreedFees = contract.TotalFees
            };

            // المستحق من السجل + توزيعه على المراحل
            var accruals = await _context.SupervisionFeeAccruals
                .Where(a => a.SupervisionContractId == contractId)
                .ToListAsync();
            decimal ledgerTotal = accruals.Sum(a => a.Amount);
            foreach (var group in accruals.Where(a => a.StageId.HasValue).GroupBy(a => a.StageId!.Value))
            {
                summary.AccruedPerStage[group.Key] = group.Sum(a => a.Amount);
            }

            summary.AccruedFees = summary.Kind == SupervisionContractKind.Service
                ? (contract.TotalFees ?? 0m)   // أتعاب الخدمة مبلغ متفق عليه لا استحقاق مرحلي
                : ledgerTotal;

            // المحصّل من جدول الربط
            summary.CollectedFees = await _context.SupervisionFeeCollections
                .Where(c => c.SupervisionContractId == contractId && c.AllocatedTo == SupervisionCollectionAllocation.Fees)
                .SumAsync(c => c.Amount);
            summary.RecoverableCollected = await _context.SupervisionFeeCollections
                .Where(c => c.SupervisionContractId == contractId && c.AllocatedTo == SupervisionCollectionAllocation.PassThroughRecoverable)
                .SumAsync(c => c.Amount);
            summary.RemainingFees = summary.AccruedFees - summary.CollectedFees;

            // المدفوع نيابةً عن العميل: مصروفات PassThrough دفعها المكتب في مشاريع هذا العقد
            var projectIds = await _context.SiteProjects
                .Where(p => p.SupervisionContractId == contractId)
                .Select(p => p.Id)
                .ToListAsync();
            if (projectIds.Count > 0)
            {
                summary.RecoverablePaid = await _context.SiteProjectExpenses
                    .Where(e => e.SiteProjectId.HasValue && projectIds.Contains(e.SiteProjectId.Value)
                                && e.ExpenseKind == SiteExpenseKind.PassThrough
                                && e.PaidBy == SiteExpensePaidBy.Office)
                    .SumAsync(e => e.Amount);
            }
            summary.RecoverableRemaining = summary.RecoverablePaid - summary.RecoverableCollected;

            return summary;
        }

        /// <summary>ملخص المبالغ المدفوعة نيابةً عن عميل عقد خدمة/ترخيص (بلا مشروع).</summary>
        public async Task<(decimal PaidOnBehalf, int Count)> GetLicenseContractRecoverableAsync(int licenseContractId)
        {
            var rows = await _context.SiteProjectExpenses
                .Where(e => e.LicenseContractId == licenseContractId
                            && e.ExpenseKind == SiteExpenseKind.PassThrough
                            && e.PaidBy == SiteExpensePaidBy.Office)
                .ToListAsync();
            return (rows.Sum(e => e.Amount), rows.Count);
        }
    }
}
