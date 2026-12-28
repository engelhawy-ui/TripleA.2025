using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    /// <summary>سطر بند أتعاب واحد في ملخص العقد/كشف العميل.</summary>
    public class SupervisionFeeItemSummary
    {
        public int? FeeItemId { get; set; }
        public string Name { get; set; } = string.Empty;
        public SupervisionFeeItemKind Kind { get; set; }
        public decimal Percentage { get; set; }
        public bool IsActive { get; set; } = true;
        public decimal AccruedFees { get; set; }
        public decimal CollectedFees { get; set; }
        public decimal RemainingFees => AccruedFees - CollectedFees;
    }

    /// <summary>صف تحرير بند أتعاب من شاشة العقد (Id فارغ = بند جديد).</summary>
    public sealed record SupervisionFeeItemEdit(
        int? Id, string Name, SupervisionFeeItemKind Kind,
        decimal Percentage, bool IsActive);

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
        /// <summary>تفصيل المستحق/المحصّل ببنود الأتعاب (تشطيب/فرش/…) لكشف العميل.</summary>
        public List<SupervisionFeeItemSummary> Items { get; set; } = new();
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

        // ===================== بنود الأتعاب (تشطيب/فرش بنسبتين) =====================

        /// <summary>نص أساس نسبة الفرش الظاهر في الواجهة حتى يحسمه المستخدم.</summary>
        public const string FurnishingBasisNote =
            "أساس نسبة الفرش: إجمالي الفاتورة كما هو مسجل.";

        /// <summary>البندان الافتراضيان لعقد نسبة جديد، كلاهما بنسبة العقد المدخلة أولًا.</summary>
        public static List<SupervisionFeeItem> CreateDefaultItems(int contractId, decimal percentage)
            => new()
            {
                new SupervisionFeeItem
                {
                    SupervisionContractId = contractId,
                    Name = "تشطيب",
                    Kind = SupervisionFeeItemKind.Finishing,
                    Percentage = percentage,
                    IsActive = true,
                    SortOrder = 1
                },
                new SupervisionFeeItem
                {
                    SupervisionContractId = contractId,
                    Name = "فرش ومشتريات",
                    Kind = SupervisionFeeItemKind.Furnishing,
                    Percentage = percentage,
                    IsActive = true,
                    SortOrder = 2,
                    BasisNote = FurnishingBasisNote
                }
            };

        public async Task<List<SupervisionFeeItem>> GetFeeItemsAsync(
            int contractId, bool activeOnly = false)
            => await _context.SupervisionFeeItems
                .Where(i => i.SupervisionContractId == contractId
                            && (!activeOnly || i.IsActive))
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                .ToListAsync();

        /// <summary>
        /// يضمن وجود بنود لعقد نسبة: الجديد يأخذ تشطيب+فرش، والقائم
        /// بلا بنود (فاته الترحيل) يأخذ بندًا واحدًا بنسبته الحالية
        /// حتى لا تتغير أرقامه. لا يمس بنودًا قائمة أبدًا.
        /// </summary>
        public async Task<List<SupervisionFeeItem>> EnsureFeeItemsAsync(
            ProfessionalSupervisionContract contract, bool isNewContract)
        {
            var existing = await GetFeeItemsAsync(contract.ID);
            if (existing.Count > 0 || contract.EffectiveKind != SupervisionContractKind.Percentage)
                return existing;

            var created = isNewContract
                ? CreateDefaultItems(contract.ID, contract.FeesPercentage)
                : new List<SupervisionFeeItem>
                {
                    new SupervisionFeeItem
                    {
                        SupervisionContractId = contract.ID,
                        Name = "أتعاب الإشراف",
                        Kind = SupervisionFeeItemKind.Legacy,
                        Percentage = contract.FeesPercentage,
                        IsActive = true,
                        SortOrder = 1
                    }
                };
            _context.SupervisionFeeItems.AddRange(created);
            await _context.SaveChangesAsync();
            return created;
        }

        /// <summary>
        /// البند الافتراضي لنوع إسناد: النوع المطلوب النشط أولًا، ثم
        /// بند العقد القائم (Legacy)، ثم أي بند نشط. لا ينشئ شيئًا.
        /// </summary>
        public async Task<SupervisionFeeItem?> ResolveDefaultFeeItemAsync(
            int contractId, SupervisionFeeItemKind kind)
        {
            var items = await GetFeeItemsAsync(contractId, activeOnly: true);
            return items.FirstOrDefault(i => i.Kind == kind)
                   ?? items.FirstOrDefault(i => i.Kind == SupervisionFeeItemKind.Legacy)
                   ?? items.FirstOrDefault();
        }

        /// <summary>
        /// حفظ بنود عقد من شاشة العقد: إضافة/تعديل نسبة/تعطيل.
        /// بند قائم غاب عن الصفوف يُعطَّل ولا يُحذف. تغيير نسبة بند
        /// يسري للأمام فقط (التجميد عند أول استحقاق لكل مصروف/فاتورة)
        /// ويُوثَّق في سجل الشروط. نسبة العقد العامة تبقى مرآة بند
        /// التشطيب (أو البند القائم) لعروض ونصوص العقد التاريخية.
        /// </summary>
        /// <summary>
        /// تحقق بنود الأتعاب قبل أي حفظ (يستدعيه نموذج العقد قبل
        /// فتح معاملة الحفظ، ويعيد <see cref="SaveFeeItemsAsync"/>
        /// استدعاءه دفاعًا): بند واحد على الأقل وبند نشط واحد على
        /// الأقل (كلها معطلة = عقد نسبة بلا أتعاب)، اسم لكل بند،
        /// نسبة البند النشط أكبر من صفر ولا تتجاوز 100%، ولا
        /// تكرار لاسم بند ولا لنوع وظيفي واحد (تشطيب/فرش/قائم —
        /// المخصص وحده يتعدد بأسماء مختلفة)، ولا تكرار لمعرف بند
        /// قائم في الصفوف. يعيد رسالة عربية أو null عند السلامة.
        /// </summary>
        public static string? ValidateFeeItemEdits(
            IReadOnlyList<SupervisionFeeItemEdit> rows)
        {
            if (rows == null || rows.Count == 0)
                return "أضف بند أتعاب واحدًا على الأقل لعقد النسبة المئوية.";
            if (!rows.Any(r => r.IsActive))
                return "كل بنود الأتعاب معطلة — فعّل بندًا واحدًا على الأقل " +
                       "حتى يكون لعقد النسبة أتعاب تُحتسب.";

            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenKinds = new HashSet<SupervisionFeeItemKind>();
            var seenIds = new HashSet<int>();
            foreach (var row in rows)
            {
                string name = (row.Name ?? string.Empty).Trim();
                if (name.Length == 0)
                    return "اسم بند الأتعاب مطلوب لكل بند.";
                if (name.Length > 100)
                    return $"اسم بند «{name}» طويل جدًا: الحد الأقصى 100 حرف.";
                if (row.Percentage < 0m || row.Percentage > 100m)
                    return $"نسبة بند «{name}» يجب أن تكون بين صفر و100%.";
                if (row.IsActive && row.Percentage <= 0m)
                    return $"نسبة بند «{name}» النشط يجب أن تكون أكبر من صفر.";
                if (!seenNames.Add(name))
                    return $"بند الأتعاب «{name}» مكرر — لكل بند اسم مختلف " +
                           "حتى لا تختلط نسبه في الحساب والطباعة.";
                if (row.Kind != SupervisionFeeItemKind.Custom
                    && !seenKinds.Add(row.Kind))
                    return $"يوجد أكثر من بند أتعاب من النوع نفسه («{name}») — " +
                           "بند واحد لكل نوع (تشطيب/فرش)، والبنود الإضافية " +
                           "تكون «مخصصة» بأسماء مختلفة.";
                if (row.Id.HasValue && !seenIds.Add(row.Id.Value))
                    return $"بند الأتعاب «{name}» مكرر في الصفوف — " +
                           "احذف الصف المكرر قبل الحفظ.";
            }
            return null;
        }

        public async Task<List<SupervisionFeeItem>> SaveFeeItemsAsync(
            ProfessionalSupervisionContract contract,
            IReadOnlyList<SupervisionFeeItemEdit> rows,
            string? changedByUser = null)
        {
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "supervision-fee-item", (contract.ID).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.Edit);
            if (contract.EffectiveKind != SupervisionContractKind.Percentage)
                throw new Exception("بنود الأتعاب لعقود النسبة المئوية فقط");
            string? validationError = ValidateFeeItemEdits(rows);
            if (validationError != null)
                throw new Exception(validationError);

            var existing = await GetFeeItemsAsync(contract.ID);
            var byId = existing.ToDictionary(i => i.Id);
            var seen = new HashSet<int>();
            int sort = 0;
            foreach (var row in rows)
            {
                sort++;
                SupervisionFeeItem item;
                if (row.Id.HasValue)
                {
                    if (!byId.TryGetValue(row.Id.Value, out var found))
                        throw new Exception("بند الأتعاب المعدَّل لا يخص هذا العقد");
                    item = found;
                    seen.Add(item.Id);
                }
                else
                {
                    item = new SupervisionFeeItem
                    {
                        SupervisionContractId = contract.ID,
                        Kind = row.Kind
                    };
                    _context.SupervisionFeeItems.Add(item);
                }

                bool changed = item.Name != row.Name.Trim()
                               || item.Percentage != row.Percentage
                               || item.IsActive != row.IsActive;
                item.Name = row.Name.Trim();
                item.Percentage = row.Percentage;
                item.IsActive = row.IsActive;
                item.SortOrder = sort;
                if (item.Kind == SupervisionFeeItemKind.Furnishing
                    && string.IsNullOrWhiteSpace(item.BasisNote))
                    item.BasisNote = FurnishingBasisNote;
                item.UpdatedAtUtc = DateTime.UtcNow;

                if (changed && item.Id > 0)
                {
                    _context.SupervisionFeeTermsHistory.Add(new SupervisionFeeTermsHistory
                    {
                        SupervisionContractId = contract.ID,
                        FeeItemId = item.Id,
                        FeesType = contract.FeesType,
                        ContractKind = contract.EffectiveKind,
                        FeesPercentage = item.Percentage,
                        TotalFees = contract.TotalFees,
                        EffectiveFrom = DateTime.Now,
                        ChangedByUser = changedByUser,
                        Note = item.IsActive
                            ? $"تعديل بند أتعاب «{item.Name}» — يسري من اليوم"
                            : $"تعطيل بند أتعاب «{item.Name}» — لا يمس استحقاقات قائمة",
                        CreatedAt = DateTime.Now
                    });
                }
            }
            foreach (var item in existing.Where(i => !seen.Contains(i.Id) && i.IsActive))
            {
                item.IsActive = false;
                item.UpdatedAtUtc = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync();

            var saved = await GetFeeItemsAsync(contract.ID);
            var mirror = saved.FirstOrDefault(i => i.IsActive
                            && i.Kind == SupervisionFeeItemKind.Finishing)
                         ?? saved.FirstOrDefault(i => i.IsActive
                            && i.Kind == SupervisionFeeItemKind.Legacy);
            if (mirror != null && contract.FeesPercentage != mirror.Percentage)
            {
                contract.FeesPercentage = mirror.Percentage;
                await _context.SaveChangesAsync();
            }
            return saved;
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
                    shares[stage.Id] = Math.Round(stage.FixedFeeShareOverride.Value, 2, MidpointRounding.AwayFromZero);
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
                    shares[stage.Id] = Math.Round(raw, 2, MidpointRounding.AwayFromZero);
                }
            }

            // باقي التقريب لآخر مرحلة
            decimal diff = Math.Round(totalFees - shares.Values.Sum(), 2, MidpointRounding.AwayFromZero);
            if (diff != 0m)
            {
                int lastId = inScope[^1].Id;
                shares[lastId] = Math.Round(shares[lastId] + diff, 2, MidpointRounding.AwayFromZero);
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
                decimal target = Math.Round(share * stage.ProgressPercentage / 100m, 2, MidpointRounding.AwayFromZero);
                decimal current = await _context.SupervisionFeeAccruals
                    .Where(a => a.SourceType == SupervisionAccrualSource.StageProgress && a.SourceId == stage.Id)
                    .SumAsync(a => a.Amount);
                decimal delta = Math.Round(target - current, 2, MidpointRounding.AwayFromZero);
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

            decimal target = Math.Round(share * newProgress / 100m, 2, MidpointRounding.AwayFromZero);
            decimal current = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.StageProgress && a.SourceId == stage.Id)
                .SumAsync(a => a.Amount);
            decimal delta = Math.Round(target - current, 2, MidpointRounding.AwayFromZero);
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
            if (!expense.SiteProjectId.HasValue || !expense.StageId.HasValue)
            {
                await ReconcileExpenseMirrorAsync(expense, 0m, null, null, null);
                return;
            }

            var project = await _context.SiteProjects.FirstOrDefaultAsync(p => p.Id == expense.SiteProjectId.Value);
            if (project == null)
            {
                await ReconcileExpenseMirrorAsync(expense, 0m, null, null, null);
                return;
            }
            if (!project.SupervisionContractId.HasValue)
            {
                // فُكّ ارتباط المشروع بالعقد بعد استحقاق سابق — صفّر البقايا حتى لا يبقى استحقاق يتيم
                int? orphanContractId = await ReconcileOrphanedExpenseAccrualAsync(expense);
                await ReconcileExpenseMirrorAsync(expense, 0m, null, null, null);
                if (orphanContractId.HasValue)
                    await ReconcileRoundingAdjustmentsAsync(orphanContractId.Value);
                return;
            }

            var contract = await _context.ProfessionalSupervisionContracts
                .FirstOrDefaultAsync(c => c.ID == project.SupervisionContractId.Value);
            if (contract == null)
            {
                await ReconcileExpenseMirrorAsync(expense, 0m, null, null, null);
                return;
            }
            if (project.ClientId != contract.ClientId)
                throw new Exception("عقد إشراف المشروع لا يخص عميل المشروع — راجع ربط العقد قبل احتساب الأتعاب");
            if (contract.EffectiveKind != SupervisionContractKind.Percentage)
            {
                // تغيّر نوع العقد بعيدًا عن «نسبة» بعد استحقاق سابق لهذا المصروف — صفّر البقايا
                await ReconcileOrphanedExpenseAccrualAsync(expense);
                await ReconcileExpenseMirrorAsync(expense, 0m, null, null, null);
                await ReconcileRoundingAdjustmentsAsync(contract.ID);
                return;
            }

            decimal? appliedPct = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.ExpensePercentage && a.SourceId == expense.Id && a.AppliedPercentage.HasValue)
                .OrderBy(a => a.Id)
                .Select(a => a.AppliedPercentage)
                .FirstOrDefaultAsync();

            // بند الأتعاب المختار للمصروف مرة واحدة يحدد نسبته أيًا
            // كان الدافع ونوع المصروف: نيابة مسندة لبند الفرش تستحق
            // أتعابها فوق مبلغها القابل للاسترداد، وبلا بند لا أتعاب
            // على النيابة كما كان. تكلفة مشروع بلا بند تبقى على نسبة
            // العقد العامة (توافق ما قبل البنود) موسومة ببنده القائم.
            SupervisionFeeItem? item = null;
            if (expense.FeeItemId.HasValue)
            {
                item = await _context.SupervisionFeeItems
                    .FirstOrDefaultAsync(i => i.Id == expense.FeeItemId.Value);
                if (item == null || item.SupervisionContractId != contract.ID)
                    throw new Exception("بند الأتعاب المختار لا يخص عقد إشراف هذا المشروع");
            }
            else if (expense.ExpenseKind == SiteExpenseKind.ProjectCost)
            {
                item = await ResolveDefaultFeeItemAsync(
                    contract.ID, SupervisionFeeItemKind.Legacy);
                // ResolveDefault يرجع لأي بند نشط؛ بلا بند قائم لا
                // نوسم مصروفًا قديمًا ببند تشطيب/فرش لم يختره أحد.
                if (item != null && item.Kind != SupervisionFeeItemKind.Legacy)
                    item = null;
            }

            decimal pct = appliedPct ?? item?.Percentage ?? contract.FeesPercentage;
            bool eligible = expense.IncludeInFeeBase
                            && (expense.FeeItemId.HasValue
                                || expense.ExpenseKind == SiteExpenseKind.ProjectCost);
            decimal target = eligible && pct > 0
                ? Math.Round(expense.Amount * pct / 100m, 2, MidpointRounding.AwayFromZero)
                : 0m;

            await ReconcileExpenseAccrualAsync(expense, contract.ID, target,
                target > 0 || appliedPct.HasValue ? pct : appliedPct,
                item?.Id, "استحقاق نسبة بند أتعاب من مصروف");
            // مرآة حساب العميل بصافي الهدف نفسه (إصلاح قطعة 278:
            // الدفتر وحده لا يخصم من رصيد العميل)، ثم ضبط تقريب
            // إجمالي العقد على النسبة من إجمالي الأساس.
            await ReconcileExpenseMirrorAsync(
                expense, target, pct, item, project.ClientId);
            await ReconcileRoundingAdjustmentsAsync(contract.ID);
        }

        /// <summary>يُستدعى قبل حذف مصروف: يُصفّر استحقاقه بصف معاكس داخل السجل.</summary>
        public async Task OnExpenseDeletedAsync(SiteProjectExpense expense)
        {
            if (!expense.SiteProjectId.HasValue)
            {
                await ReconcileExpenseMirrorAsync(expense, 0m, null, null, null);
                return;
            }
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
                if (firstRow == null)
                {
                    await ReconcileExpenseMirrorAsync(expense, 0m, null, null, null);
                    return;
                }
                contractId = firstRow.SupervisionContractId;
            }

            await ReconcileExpenseAccrualAsync(expense, contractId.Value, 0m, appliedPct, null, "عكس استحقاق مصروف محذوف");
            await ReconcileExpenseMirrorAsync(expense, 0m, null, null, null);
            // المصروف ما زال في القاعدة لحظة الاستدعاء (قبل الحذف
            // الفعلي) فلا يدخل أساس تسوية التقريب
            await ReconcileRoundingAdjustmentsAsync(contractId.Value,
                excludeExpenseId: expense.Id);
        }

        /// <summary>يصفّر استحقاقات مصروف لم يعد مشروعُه مرتبطًا بأي عقد، باستخدام عقد الصفوف القائمة نفسها. يعيد عقد الصفوف إن وُجد.</summary>
        private async Task<int?> ReconcileOrphanedExpenseAccrualAsync(SiteProjectExpense expense)
        {
            var firstRow = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.ExpensePercentage && a.SourceId == expense.Id)
                .OrderBy(a => a.Id)
                .FirstOrDefaultAsync();
            if (firstRow == null) return null;

            await ReconcileExpenseAccrualAsync(expense, firstRow.SupervisionContractId, 0m,
                firstRow.AppliedPercentage, null, "عكس استحقاق مصروف لم يعد مرتبطًا بعقد إشراف");
            return firstRow.SupervisionContractId;
        }

        /// <summary>
        /// يجعل مجموع صفوف هذا المصروف في السجل يساوي الهدف، مع إصلاح الإسناد:
        /// الصفوف المسجّلة تحت عقد أو مرحلة غير الحاليين (نُقل المصروف بين المراحل
        /// أو بين المشاريع/العقود عند التعديل) تُعكَس بصفوف مقابلة تحت عقدها
        /// ومرحلتها ومشروعها الأصلي، ويُكتب الفرق المتبقي تحت العقد والمرحلة
        /// الحاليين — فتبقى مجاميع كل عقد وكل مرحلة صحيحة دون تعديل أي صف قائم
        /// (Append-only)، ولا ازدواج عند إعادة الحفظ لأن الحساب كله فروق.
        /// </summary>
        private async Task ReconcileExpenseAccrualAsync(SiteProjectExpense expense, int contractId, decimal target, decimal? appliedPct, int? feeItemId, string note)
        {
            var rows = await _context.SupervisionFeeAccruals
                .Where(a => a.SourceType == SupervisionAccrualSource.ExpensePercentage && a.SourceId == expense.Id)
                .ToListAsync();
            if (rows.Count == 0 && target == 0m) return;

            bool changed = false;
            decimal matchedNet = 0m;
            foreach (var group in rows.GroupBy(a => new { a.SupervisionContractId, a.StageId, a.FeeItemId }))
            {
                decimal net = group.Sum(a => a.Amount);
                if (group.Key.SupervisionContractId == contractId && group.Key.StageId == expense.StageId
                    && group.Key.FeeItemId == feeItemId)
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
                        FeeItemId = group.Key.FeeItemId,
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

            decimal delta = Math.Round(target - matchedNet, 2, MidpointRounding.AwayFromZero);
            if (delta != 0m)
            {
                _context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
                {
                    SupervisionContractId = contractId,
                    SiteProjectId = expense.SiteProjectId!.Value,
                    StageId = expense.StageId,
                    FeeItemId = feeItemId,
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

        // ===================== مرآة حساب العميل وتسوية التقريب =====================

        /// <summary>
        /// مرآة أتعاب مصروف موقع واحدة على حساب العميل بصافي الهدف
        /// (نفس نمط مرآة الفاتورة): تُحدَّث في مكانها، تُنقّى
        /// التكرارات، وتُحذف عند هدف صفر. بلا مرآة يبقى الاستحقاق
        /// في الدفتر فقط ولا يخصم من رصيد العميل (عيب قطعة 278).
        /// للأمام فقط: لا تعبئة رجعية للمصروفات القائمة حتى لا
        /// تُخصم أتعاب سوّيت يدويًا مرة ثانية.
        /// </summary>
        private async Task ReconcileExpenseMirrorAsync(
            SiteProjectExpense expense, decimal target, decimal? pct,
            SupervisionFeeItem? item, int? clientId)
        {
            var mirrors = await _context.Transactions
                .Where(t => t.Type == TransactionType.SupervisionFeeAccrual
                            && t.SiteProjectExpenseId == expense.Id)
                .OrderBy(t => t.ID)
                .ToListAsync();

            bool changed = false;
            if (target <= 0m || !clientId.HasValue)
            {
                if (mirrors.Count > 0)
                {
                    _context.Transactions.RemoveRange(mirrors);
                    changed = true;
                }
            }
            else
            {
                string? clientName = await _context.Clients
                    .Where(c => c.ID == clientId.Value)
                    .Select(c => c.OwnerName)
                    .FirstOrDefaultAsync();
                string? stageName = expense.StageId.HasValue
                    ? await _context.SiteProjectStages
                        .Where(s => s.Id == expense.StageId.Value)
                        .Select(s => s.StageName)
                        .FirstOrDefaultAsync()
                    : null;
                string pctText = pct.HasValue ? pct.Value.ToString("0.####") : "—";
                string itemLabel = string.IsNullOrWhiteSpace(item?.Name)
                    ? "أتعاب إشراف" : $"أتعاب {item!.Name}";
                string desiredItem =
                    $"{itemLabel} بنسبة {pctText}% من مصروف موقع «{expense.Description}»" +
                    (string.IsNullOrWhiteSpace(stageName) ? string.Empty : $" — مرحلة {stageName}");
                string desiredNotes =
                    $"قاعدة النسبة: مبلغ مصروف الموقع كما هو مسجل {expense.Amount:N2} × {pctText}% = {target:N2}. " +
                    "هذا القيد أتعاب البند فقط؛ مبلغ المصروف نفسه تكلفة/استرداد يُسوّى في تقرير المشروع بلا ازدواج.";
                string desiredFrom = string.IsNullOrWhiteSpace(clientName) ? "العميل" : clientName;
                string desiredCode = $"SE-{expense.Id}";

                var mirror = mirrors.FirstOrDefault();
                if (mirror == null)
                {
                    mirror = new Transaction { Type = TransactionType.SupervisionFeeAccrual };
                    _context.Transactions.Add(mirror);
                    changed = true;
                }
                bool mirrorChanged =
                    mirror.PaymentCode != desiredCode ||
                    mirror.Item != desiredItem ||
                    mirror.Amount != target ||
                    mirror.Date != expense.Date ||
                    mirror.Notes != desiredNotes ||
                    mirror.FromAccount != desiredFrom ||
                    mirror.ToAccount != "أتعاب إشراف" ||
                    mirror.Operation != "استحقاق أتعاب إشراف" ||
                    mirror.ClientId != clientId ||
                    mirror.SiteProjectExpenseId != expense.Id ||
                    mirror.PurchaseInvoiceId != null ||
                    mirror.SupervisionContractId != null ||
                    mirror.PaymentStatus != "Unpaid" ||
                    mirror.IsArchived;
                if (mirrorChanged)
                {
                    mirror.PaymentCode = desiredCode;
                    mirror.Item = desiredItem;
                    mirror.Amount = target;
                    mirror.Date = expense.Date;
                    mirror.Notes = desiredNotes;
                    mirror.FromAccount = desiredFrom;
                    mirror.ToAccount = "أتعاب إشراف";
                    mirror.Operation = "استحقاق أتعاب إشراف";
                    mirror.ClientId = clientId;
                    mirror.SiteProjectExpenseId = expense.Id;
                    mirror.PurchaseInvoiceId = null;
                    mirror.SupervisionContractId = null;
                    mirror.PaymentStatus = "Unpaid";
                    mirror.IsArchived = false;
                    mirror.UpdatedAtUtc = DateTime.UtcNow;
                    changed = true;
                }
                foreach (var duplicate in mirrors.Skip(1))
                {
                    _context.Transactions.Remove(duplicate);
                    changed = true;
                }
            }

            if (changed)
            {
                // كتابة نظامية: محرّر بلا صلاحية إنشاء يعدّل مصروفًا
                // قديمًا بلا مرآة لا يجب أن يفشل إنشاء مرآته.
                using var systemScope = PermissionService.BeginSystemSaveScope("تسوية مرايا أتعاب إشراف أثناء تعديل مشروع");
                await _context.SaveChangesAsync();
            }
        }

        /// <summary>
        /// ضبط إجمالي أتعاب عقد نسبة على النسبة من إجمالي الأساس
        /// مقربًا لقرشين، لكل مجموعة (بند × نسبة مجمّدة) على حدة:
        /// كل مصدر يبقى على تقريب معادلته وحده قابلًا للتدقيق،
        /// والفرق سطر تسوية تقريب صريح في الدفتر ومرآة واحدة
        /// موقّعة على حساب العميل. يعيد مبلغ مرآة التسوية.
        /// العقود القائمة لا تتغير إلا باستدعاء صريح أو أول تعديل
        /// مصدر لاحق — لا مسح ترحيلي صامت.
        /// </summary>
        public async Task<decimal> ReconcileRoundingAdjustmentsAsync(int contractId,
            int? excludeExpenseId = null)
        {
            var contract = await _context.ProfessionalSupervisionContracts
                .FirstOrDefaultAsync(c => c.ID == contractId);
            if (contract == null
                || contract.EffectiveKind != SupervisionContractKind.Percentage)
                return 0m;

            var items = await GetFeeItemsAsync(contractId);
            var accruals = await _context.SupervisionFeeAccruals
                .Where(a => a.SupervisionContractId == contractId)
                .ToListAsync();
            // قاعدة دمج صريحة (بند 7): الأول زمنيًا يحكم
            accruals = FinancialSummaryService
                .DeduplicateChangeOrderAccruals(accruals);
            decimal? FrozenPct(SupervisionAccrualSource type, int sourceId)
                => accruals
                    .Where(a => a.SourceType == type && a.SourceId == sourceId
                                && a.AppliedPercentage.HasValue
                                && a.AppliedPercentage.Value > 0m)
                    .OrderBy(a => a.Id)
                    .Select(a => a.AppliedPercentage)
                    .FirstOrDefault();

            // أساس كل مجموعة من جداول المصادر بشروط الأهلية نفسها
            var groups = new Dictionary<(int? ItemId, decimal Pct),
                (decimal Basis, int Count)>();
            void AddBasis(int? itemId, decimal pct, decimal basis)
            {
                var key = (itemId, pct);
                groups.TryGetValue(key, out var current);
                groups[key] = (current.Basis + basis, current.Count + 1);
            }

            var projectIds = await _context.SiteProjects
                .Where(p => p.SupervisionContractId == contractId)
                .Select(p => p.Id)
                .ToListAsync();
            var expenses = await _context.SiteProjectExpenses
                .Where(e => (excludeExpenseId == null
                             || e.Id != excludeExpenseId.Value)
                            && e.SiteProjectId.HasValue
                            && projectIds.Contains(e.SiteProjectId.Value)
                            && e.IncludeInFeeBase
                            && (e.FeeItemId.HasValue
                                || e.ExpenseKind == SiteExpenseKind.ProjectCost))
                .ToListAsync();
            var legacyItem = items.FirstOrDefault(
                i => i.Kind == SupervisionFeeItemKind.Legacy);
            foreach (var expense in expenses)
            {
                int? itemId = expense.FeeItemId
                    ?? (expense.ExpenseKind == SiteExpenseKind.ProjectCost
                        ? legacyItem?.Id : null);
                decimal pct = FrozenPct(
                        SupervisionAccrualSource.ExpensePercentage, expense.Id)
                    ?? items.FirstOrDefault(i => i.Id == itemId)?.Percentage
                    ?? contract.FeesPercentage;
                if (pct > 0m) AddBasis(itemId, pct, expense.Amount);
            }

            var invoices = await _context.PurchaseInvoices
                .Where(pi => pi.SupervisionContractId == contractId
                             && pi.IsApproved
                             && (pi.Payer != PurchaseInvoicePayer.Office
                                 || pi.FeeItemId.HasValue))
                .ToListAsync();
            foreach (var invoice in invoices)
            {
                decimal pct = FrozenPct(
                        SupervisionAccrualSource.PurchaseInvoicePercentage, invoice.ID)
                    ?? (invoice.AppliedFeePercentage > 0m
                        ? invoice.AppliedFeePercentage.Value
                        : items.FirstOrDefault(i => i.Id == invoice.FeeItemId)?.Percentage
                          ?? contract.FeesPercentage);
                if (pct > 0m) AddBasis(invoice.FeeItemId, pct, invoice.TotalAmount);
            }

            bool changed = false;
            decimal roundingMirrorTarget = 0m;
            // مجموعات الدفتر القائمة أيضًا حتى تُصفَّى تسوية مجموعة
            // زالت مصادرها كلها.
            var keys = new HashSet<(int? ItemId, decimal Pct)>(groups.Keys);
            foreach (var row in accruals.Where(
                         a => a.SourceType == SupervisionAccrualSource.RoundingAdjustment
                              && a.AppliedPercentage.HasValue))
                keys.Add((row.FeeItemId, row.AppliedPercentage!.Value));

            foreach (var key in keys)
            {
                groups.TryGetValue(key, out var group);
                decimal sourceNet = accruals
                    .Where(a => (a.SourceType == SupervisionAccrualSource.ExpensePercentage
                                 || a.SourceType == SupervisionAccrualSource.PurchaseInvoicePercentage)
                                && a.FeeItemId == key.ItemId
                                && a.AppliedPercentage == key.Pct)
                    .Sum(a => a.Amount);
                decimal groupTarget = Math.Round(group.Basis * key.Pct / 100m, 2, MidpointRounding.AwayFromZero);
                decimal roundingTarget = Math.Round(groupTarget - sourceNet, 2, MidpointRounding.AwayFromZero);
                // حارس سلامة: تسوية أكبر من نصف قرش لكل مصدر (+قرش)
                // تعني خلل أهلية/إسناد لا تقريبًا — لا تخفِه.
                if (Math.Abs(roundingTarget) > 0.005m * group.Count + 0.01m)
                    continue;
                roundingMirrorTarget += roundingTarget;

                decimal existingNet = accruals
                    .Where(a => a.SourceType == SupervisionAccrualSource.RoundingAdjustment
                                && a.FeeItemId == key.ItemId
                                && a.AppliedPercentage == key.Pct)
                    .Sum(a => a.Amount);
                decimal delta = Math.Round(roundingTarget - existingNet, 2, MidpointRounding.AwayFromZero);
                if (delta == 0m) continue;
                _context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
                {
                    SupervisionContractId = contractId,
                    SiteProjectId = null,
                    StageId = null,
                    FeeItemId = key.ItemId,
                    SourceType = SupervisionAccrualSource.RoundingAdjustment,
                    SourceId = null,
                    Amount = delta,
                    BasisAmount = group.Basis,
                    AppliedPercentage = key.Pct,
                    CreatedAt = DateTime.Now,
                    Note = $"تسوية تقريب أتعاب: {group.Basis:N2} × {key.Pct:0.####}% = " +
                           $"{groupTarget:N2}، ومجموع تقريب المصادر {sourceNet:N2}، " +
                           $"فالتسوية {roundingTarget:N2}",
                    UpdatedAtUtc = DateTime.UtcNow,
                    SyncId = Guid.NewGuid().ToString()
                });
                changed = true;
            }

            // مرآة التسوية الواحدة الموقّعة على حساب العميل
            var mirrors = await _context.Transactions
                .Where(t => t.Type == TransactionType.SupervisionFeeAccrual
                            && t.SupervisionContractId == contractId
                            && t.SiteProjectExpenseId == null
                            && t.PurchaseInvoiceId == null)
                .OrderBy(t => t.ID)
                .ToListAsync();
            if (roundingMirrorTarget == 0m)
            {
                if (mirrors.Count > 0)
                {
                    _context.Transactions.RemoveRange(mirrors);
                    changed = true;
                }
            }
            else
            {
                string? clientName = await _context.Clients
                    .Where(c => c.ID == contract.ClientId)
                    .Select(c => c.OwnerName)
                    .FirstOrDefaultAsync();
                var mirror = mirrors.FirstOrDefault();
                if (mirror == null)
                {
                    mirror = new Transaction
                    {
                        Type = TransactionType.SupervisionFeeAccrual,
                        Date = DateTime.Today
                    };
                    _context.Transactions.Add(mirror);
                    changed = true;
                }
                string desiredCode = $"FEE-RND-{contractId}";
                string desiredItem = "تسوية تقريب أتعاب إشراف";
                string desiredNotes =
                    "ضبط إجمالي أتعاب العقد على النسبة من إجمالي الأساس " +
                    "مقربًا لقرشين؛ كل مصدر على تقريب معادلته وحده وهذا " +
                    "القيد فرق التقريب فقط.";
                string desiredFrom = string.IsNullOrWhiteSpace(clientName)
                    ? "العميل" : clientName;
                bool mirrorChanged =
                    mirror.PaymentCode != desiredCode ||
                    mirror.Item != desiredItem ||
                    mirror.Amount != roundingMirrorTarget ||
                    mirror.Notes != desiredNotes ||
                    mirror.FromAccount != desiredFrom ||
                    mirror.ToAccount != "أتعاب إشراف" ||
                    mirror.Operation != "استحقاق أتعاب إشراف" ||
                    mirror.ClientId != contract.ClientId ||
                    mirror.SupervisionContractId != contractId ||
                    mirror.PaymentStatus != "Unpaid" ||
                    mirror.IsArchived;
                if (mirrorChanged)
                {
                    mirror.PaymentCode = desiredCode;
                    mirror.Item = desiredItem;
                    mirror.Amount = roundingMirrorTarget;
                    mirror.Notes = desiredNotes;
                    mirror.FromAccount = desiredFrom;
                    mirror.ToAccount = "أتعاب إشراف";
                    mirror.Operation = "استحقاق أتعاب إشراف";
                    mirror.ClientId = contract.ClientId;
                    mirror.SupervisionContractId = contractId;
                    mirror.SiteProjectExpenseId = null;
                    mirror.PurchaseInvoiceId = null;
                    mirror.PaymentStatus = "Unpaid";
                    mirror.IsArchived = false;
                    mirror.UpdatedAtUtc = DateTime.UtcNow;
                    changed = true;
                }
                foreach (var duplicate in mirrors.Skip(1))
                {
                    _context.Transactions.Remove(duplicate);
                    changed = true;
                }
            }

            if (changed)
            {
                using var systemScope = PermissionService.BeginSystemSaveScope("تسوية مرايا أتعاب إشراف أثناء تعديل مشروع");
                await _context.SaveChangesAsync();
            }
            return roundingMirrorTarget;
        }

        // ===================== التحصيل =====================

        /// <summary>
        /// ربط (أو تحديث ربط) دفعة عميل قائمة بعقد إشراف وتخصيصها أتعابًا أو استردادًا.
        /// لا يُنشئ أي Transaction جديدة — يربط الموجود فقط حتى لا تتأثر أرصدة العملاء.
        /// </summary>
        public async Task<SupervisionFeeCollection> RecordCollectionAsync(int contractId, int transactionId, SupervisionCollectionAllocation allocatedTo, decimal amount, int? feeItemId = null)
        {
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "supervision-fee-collection", (contractId).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.Create, amount: amount);
            if (amount <= 0) throw new Exception("مبلغ التخصيص يجب أن يكون أكبر من صفر");

            var contract = await _context.ProfessionalSupervisionContracts.FirstOrDefaultAsync(c => c.ID == contractId)
                ?? throw new Exception("عقد الإشراف غير موجود");
            var transaction = await _context.Transactions.FirstOrDefaultAsync(t => t.ID == transactionId)
                ?? throw new Exception("المعاملة غير موجودة");
            if (transaction.ClientId != contract.ClientId)
                throw new Exception("المعاملة لا تخص عميل هذا العقد");

            if (feeItemId.HasValue)
            {
                var item = await _context.SupervisionFeeItems
                    .FirstOrDefaultAsync(i => i.Id == feeItemId.Value);
                if (item == null || item.SupervisionContractId != contractId)
                    throw new Exception("بند الأتعاب المختار للتحصيل لا يخص هذا العقد");
            }

            var existing = await _context.SupervisionFeeCollections
                .FirstOrDefaultAsync(c => c.TransactionId == transactionId
                                          && c.AllocatedTo == allocatedTo
                                          && c.FeeItemId == feeItemId);

            if (existing != null && existing.SupervisionContractId != contractId)
                throw new Exception("هذه المعاملة مخصصة مسبقًا لعقد إشراف آخر — عدّل التخصيص من ذلك العقد");

            decimal otherAllocations = await _context.SupervisionFeeCollections
                .Where(c => c.TransactionId == transactionId
                            && !(c.AllocatedTo == allocatedTo && c.FeeItemId == feeItemId))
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
                    FeeItemId = feeItemId,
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
            var rows = await _context.SupervisionFeeAccruals
                .Where(a => a.StageId == stageId)
                .ToListAsync();
            return FinancialSummaryService
                .DeduplicateChangeOrderAccruals(rows)
                .Sum(a => a.Amount);
        }

        public async Task<SupervisionFeeSummary> GetContractFeeSummaryAsync(int contractId)
        {
            // خطة 4 مهمة 39: صلاحية سجل مديول المواقع في الخدمة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Sites, "supervision-fee-summary", (contractId).ToString(System.Globalization.CultureInfo.InvariantCulture), RecordAction.View);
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
            // قاعدة دمج صريحة (بند 7): الأول زمنيًا يحكم
            accruals = FinancialSummaryService
                .DeduplicateChangeOrderAccruals(accruals);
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
            // شراء المكتب نيابة عن العميل بفاتورة مسندة لبند أتعاب:
            // إجماليها قابل للاسترداد (CostOfPurchase) فوق أتعاب بندها،
            // بلا ازدواج — الفاتورة القديمة بلا بند لا تدخل هنا.
            summary.RecoverablePaid += await _context.PurchaseInvoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.Office
                             && pi.FeeItemId.HasValue
                             && pi.SupervisionContractId == contractId)
                .SumAsync(pi => (decimal?)pi.TotalAmount) ?? 0m;
            summary.RecoverableRemaining = summary.RecoverablePaid - summary.RecoverableCollected;

            // تفصيل البندين لكشف العميل: مستحق كل بند من الدفتر
            // ومحصّله من التخصيصات الموسومة به؛ تحصيل غير موسوم
            // يظهر سطرًا مستقلًا حتى يطابق مجموع الأسطر الإجمالي.
            var items = await GetFeeItemsAsync(contractId);
            var collections = await _context.SupervisionFeeCollections
                .Where(c => c.SupervisionContractId == contractId
                            && c.AllocatedTo == SupervisionCollectionAllocation.Fees)
                .ToListAsync();
            foreach (var item in items)
            {
                summary.Items.Add(new SupervisionFeeItemSummary
                {
                    FeeItemId = item.Id,
                    Name = item.Name,
                    Kind = item.Kind,
                    Percentage = item.Percentage,
                    IsActive = item.IsActive,
                    AccruedFees = accruals.Where(a => a.FeeItemId == item.Id).Sum(a => a.Amount),
                    CollectedFees = collections.Where(c => c.FeeItemId == item.Id).Sum(c => c.Amount)
                });
            }
            decimal untaggedAccrued = accruals.Where(a => !a.FeeItemId.HasValue).Sum(a => a.Amount);
            decimal untaggedCollected = collections.Where(c => !c.FeeItemId.HasValue).Sum(c => c.Amount);
            if (untaggedAccrued != 0m || untaggedCollected != 0m)
            {
                summary.Items.Add(new SupervisionFeeItemSummary
                {
                    FeeItemId = null,
                    Name = "أتعاب غير موسومة ببند",
                    Kind = SupervisionFeeItemKind.Legacy,
                    Percentage = contract.FeesPercentage,
                    AccruedFees = untaggedAccrued,
                    CollectedFees = untaggedCollected
                });
            }

            return summary;
        }

        // ===================== تحذير ازدواج المشتريات =====================

        /// <summary>
        /// مصروفات موقع قد تكون نفس مشتريات فاتورة (نفس المشروع/العميل
        /// والتاريخ والمبلغ) وكلاهما يستحق أتعاب بند أو دفع عميل مباشر:
        /// تسجيلهما معًا يضاعف التكلفة والأتعاب والاسترداد، فالواجهة
        /// تحذّر وتطلب تأكيدًا صريحًا قبل الحفظ.
        /// </summary>
        public async Task<List<SiteProjectExpense>> FindPotentialDuplicateExpensesAsync(
            int clientId, int? siteProjectId, DateTime date, decimal amount,
            int? excludeExpenseId = null)
        {
            DateTime day = date.Date;
            DateTime nextDay = day.AddDays(1);
            var candidates = await _context.SiteProjectExpenses
                .AsNoTracking()
                .Where(exp => exp.Date >= day && exp.Date < nextDay
                              && (excludeExpenseId == null || exp.Id != excludeExpenseId.Value)
                              && (exp.FeeItemId.HasValue
                                  || (exp.PaidBy == SiteExpensePaidBy.ClientDirect
                                      && exp.ExpenseKind == SiteExpenseKind.ProjectCost
                                      && exp.IncludeInFeeBase))
                              && (siteProjectId.HasValue
                                  ? exp.SiteProjectId == siteProjectId.Value
                                  : exp.SiteProjectId.HasValue
                                    && _context.SiteProjects.Any(p =>
                                        p.Id == exp.SiteProjectId.Value
                                        && p.ClientId == clientId)))
                .ToListAsync();
            // مطابقة المبلغ في الذاكرة: decimal يُخزن نصيًا في SQLite.
            return candidates.Where(exp => exp.Amount == amount).ToList();
        }

        /// <summary>عكس السابق من جهة مصروف موقع: فواتير شراء مطابقة قد تكون نفس المشتريات.</summary>
        public async Task<List<PurchaseInvoice>> FindPotentialDuplicateInvoicesAsync(
            int clientId, int? siteProjectId, DateTime date, decimal amount,
            int? excludeInvoiceId = null)
        {
            DateTime day = date.Date;
            DateTime nextDay = day.AddDays(1);
            var candidates = await _context.PurchaseInvoices
                .AsNoTracking()
                .Where(pi => pi.InvoiceDate >= day && pi.InvoiceDate < nextDay
                             && (excludeInvoiceId == null || pi.ID != excludeInvoiceId.Value)
                             && (pi.FeeItemId.HasValue
                                 || pi.Payer != PurchaseInvoicePayer.Office)
                             && (siteProjectId.HasValue
                                 ? pi.SiteProjectId == siteProjectId.Value
                                     || (pi.SiteProjectId == null && pi.ClientId == clientId)
                                 : pi.ClientId == clientId))
                .ToListAsync();
            return candidates.Where(pi => pi.TotalAmount == amount).ToList();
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
