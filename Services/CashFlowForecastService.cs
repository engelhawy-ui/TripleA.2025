using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خدمة توقع التدفق النقدي 30/60/90 (بند 9) بشروط سند 2070:
    /// - الصلاحية في الخدمة لا النافذة: العرض بصلاحيتي
    ///   ViewFinancialRecords + ViewReports معًا (المشاهد عنده
    ///   الثانية فقط فلا يرى سيولة المكتب أصلًا)، والضبط بصلاحية
    ///   Edit المالية فوقهما. الشاشة تُخفى عمن لا يملكهما.
    /// - الشاشة شبه فارغة أولًا: مرشحات من مستحقات قائمة بلا
    ///   تواريخ استحقاق في مصادرها، فتظهر غير مؤرخة حتى يضبطها
    ///   المستخدم؛ أي تاريخ مقترح يُعلَّم مقترحًا غير مثبت.
    /// - الافتتاحي من خزينة البرنامج بتعريفها القائم (كاش+بنك+
    ///   محفظة)، والعهد منفصلة لا نقد حر، وتنبيه جودة بيانات
    ///   عند افتتاحي سالب/متداخل في منطق البناء.
    /// - مبلغ المرشح يُقرأ حيًا من مصدره عند كل توليد؛ طبقة
    ///   التخطيط تحفظ التاريخ واليقين والاستبعاد فقط. مصدر
    ///   سُدد/حُذف يختفي مرشحه ولا يبقى مبلغ شبح.
    /// قراءة وتخطيط فقط: لا قيود ولا دفعات ولا تعديل أرصدة.
    /// </summary>
    public static class CashFlowForecastService
    {
        public const string SourceClientReceivable = "ClientReceivable";
        public const string SourceSupplierDue = "SupplierDue";
        public const string SourceManual = "Manual";

        /// <summary>
        /// مفتاح حتمي لبند غير يدوي من نوع المصدر ومفتاحه
        /// (سند 2110): الجهازان اللذان يضبطان نفس المستحق قبل
        /// أي مزامنة يصنعان الصف نفسه، فيصير الخلاف تعارض
        /// تاريخ/يقين يحسمه المستخدم، لا صفين يصطدمان بالفهرس
        /// الفريد فيوقفان المزامنة. اليدوي يبقى GUID عشوائيًا.
        /// </summary>
        public static string DeterministicId(
            string sourceKind, string sourceKey)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(
                "CashFlowPlanItem|" + sourceKind + "|" + sourceKey));
            byte[] bytes = hash.Take(16).ToArray();
            bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes).ToString();
        }

        /// <summary>هل للدور رؤية التوقع؟ صلاحيتان معًا.</summary>
        public static bool CanView(UserRole? role) =>
            PermissionService.Can(role, AppPermission.ViewFinancialRecords)
            && PermissionService.Can(role, AppPermission.ViewReports);

        /// <summary>هل للدور ضبط بنود التوقع؟ رؤية + تعديل.</summary>
        public static bool CanEdit(UserRole? role) =>
            CanView(role)
            && PermissionService.Can(role, AppPermission.Edit);

        public static void RequireView(UserRole? role)
        {
            if (!CanView(role))
                throw new PermissionDeniedException(
                    AppPermission.ViewFinancialRecords,
                    "التدفق النقدي المتوقع صورة سيولة حساسة، " +
                    "ولا يظهر إلا لمن له صلاحية السجلات المالية " +
                    "والتقارير معًا.");
        }

        public static void RequireEdit(UserRole? role)
        {
            RequireView(role);
            if (!PermissionService.Can(role, AppPermission.Edit))
                throw new PermissionDeniedException(
                    AppPermission.Edit,
                    "ضبط بنود التدفق النقدي يحتاج صلاحية التعديل.");
        }

        /// <summary>
        /// بنود التوقع الحالية: مرشحات حية مدمجة بطبقة التخطيط
        /// + بنود يدوية. مرشح بلا بند تخطيط يظهر غير مؤرخ
        /// بيقين «متوقع» افتراضيًا.
        /// </summary>
        public static List<CashFlowPlanItem> LoadItems(AppDbContext context)
        {
            RequireView(PermissionService.CurrentRole);
            // خطة 4 مهمة 39: سجلات التدفق (مديول التقارير)
            // بسياسة صلاحية السجل في الخدمة فوق صلاحيتي
            // الرؤية — تعطيل المديول للمكتب يرفض القراءة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.CashFlowForecast, "cashflow-plan",
                "all", RecordAction.View, AppPermission.ViewReports);
            var plan = context.CashFlowPlanItems
                .AsNoTracking()
                .ToList();
            var bySource = plan
                .Where(p => p.SourceKind != SourceManual
                            && p.SourceKey != null)
                .GroupBy(p => (p.SourceKind, p.SourceKey!))
                .ToDictionary(g => g.Key, g => g.First());

            var items = new List<CashFlowPlanItem>();
            foreach (var candidate in LoadCandidates(context))
            {
                if (bySource.TryGetValue(
                        (candidate.SourceKind, candidate.SourceKey!),
                        out var overlay))
                {
                    // المبلغ والعنوان حيان من المصدر، والتاريخ
                    // واليقين والاستبعاد من طبقة التخطيط
                    overlay.Amount = candidate.Amount;
                    overlay.Title = candidate.Title;
                    overlay.Direction = candidate.Direction;
                    items.Add(overlay);
                }
                else
                {
                    items.Add(candidate);
                }
            }
            items.AddRange(plan.Where(p => p.SourceKind == SourceManual));
            return items;
        }

        /// <summary>مرشحات من مصادر قائمة بتعريفاتها، غير مؤرخة.</summary>
        public static List<CashFlowPlanItem> LoadCandidates(
            AppDbContext context)
        {
            var items = new List<CashFlowPlanItem>();

            var clientTypes = FinancialSummaryService.ClientBalanceCreditTypes
                .Concat(FinancialSummaryService.ClientBalanceDebitTypes)
                .ToArray();
            var clientTransactions = context.Transactions
                .AsNoTracking()
                .Where(t => t.ClientId != null
                            && clientTypes.Contains(t.Type))
                .ToList();
            var clientNames = context.Clients
                .AsNoTracking()
                .ToDictionary(c => c.ID, c => c.DisplayName);
            foreach (var group in FinancialSummaryService
                         .DeduplicateChangeOrderMirrors(clientTransactions)
                         .GroupBy(t => t.ClientId!.Value))
            {
                decimal balance = 0;
                foreach (var t in group)
                {
                    if (FinancialSummaryService
                            .IsClientBalanceCreditType(t.Type))
                        balance += t.Amount;
                    else if (FinancialSummaryService
                                 .IsClientBalanceDebitType(t.Type))
                        balance -= t.Amount;
                }
                if (balance >= 0)
                    continue;
                string name = clientNames.TryGetValue(group.Key, out var n)
                    ? n : $"عميل {group.Key}";
                var (suggested, basis) = SuggestDate(
                    group.Max(t => t.Date),
                    "آخر حركة عميل + 30 يومًا");
                items.Add(new CashFlowPlanItem
                {
                    Id = DeterministicId(
                        SourceClientReceivable, group.Key.ToString()),
                    SourceKind = SourceClientReceivable,
                    SourceKey = group.Key.ToString(),
                    Title = $"مستحق عميل: {name}",
                    Direction = CashFlowDirection.Inflow,
                    Amount = -balance,
                    ExpectedDate = suggested,
                    IsSuggestedDate = true,
                    SuggestionBasis = basis,
                    Certainty = CashFlowCertainty.Expected
                });
            }

            var invoiceTotals = context.PurchaseInvoices
                .AsNoTracking()
                .Where(i => i.Payer
                            == FinancialSummaryService.SupplierDebtPayer)
                .GroupBy(i => i.SupplierOrContractorId)
                .Select(g => new
                {
                    SupplierId = g.Key,
                    Total = g.Sum(i => i.TotalAmount)
                })
                .ToList()
                .ToDictionary(x => x.SupplierId, x => x.Total);
            var paymentTotals = context.SupplierPayments
                .AsNoTracking()
                .Where(FinancialSummaryService.SupplierBalancePaymentFilter)
                .GroupBy(p => p.SupplierOrContractorId)
                .Select(g => new
                {
                    SupplierId = g.Key,
                    Total = g.Sum(p => p.Amount)
                })
                .ToList()
                .ToDictionary(x => x.SupplierId, x => x.Total);
            var oldestInvoice = context.PurchaseInvoices
                .AsNoTracking()
                .Where(i => i.Payer
                            == FinancialSummaryService.SupplierDebtPayer)
                .GroupBy(i => i.SupplierOrContractorId)
                .Select(g => new
                {
                    SupplierId = g.Key,
                    Oldest = g.Min(i => i.InvoiceDate)
                })
                .ToList()
                .ToDictionary(x => x.SupplierId, x => x.Oldest);
            var supplierNames = context.SuppliersOrContractors
                .AsNoTracking()
                .ToDictionary(s => s.ID, s => s.Name);
            // مستخلصات BOQ في التدفق بتعريف كشف المقاول نفسه:
            // صافي الالتزام (إجمالي قبل الاحتجاز ناقص الخصومات)
            // ناقص دفعات رصيد المورد — إفراج الاحتجاز لا يصنع
            // مدينًا جديدًا هنا أيضًا.
            var certificateLiability = FinancialSummaryService
                .CertificateNetLiabilityBySupplier(
                    context.ContractorCertificateInvoices
                        .AsNoTracking().ToList(),
                    context.ProgressCertificates
                        .AsNoTracking().ToList(),
                    DateTime.Today);
            foreach (int id in invoiceTotals.Keys
                         .Union(paymentTotals.Keys)
                         .Union(certificateLiability.Keys))
            {
                decimal due =
                    (invoiceTotals.TryGetValue(id, out var inv) ? inv : 0m)
                    + (certificateLiability.TryGetValue(id, out var cert)
                        ? cert : 0m)
                    - (paymentTotals.TryGetValue(id, out var pay) ? pay : 0m);
                if (due <= 0)
                    continue;
                string name = supplierNames.TryGetValue(id, out var n)
                    ? n : $"مورد {id}";
                var (suggested, basis) = SuggestDate(
                    oldestInvoice.TryGetValue(id, out var oldest)
                        ? oldest : DateTime.Today,
                    "أقدم فاتورة مكتب + 30 يومًا");
                items.Add(new CashFlowPlanItem
                {
                    Id = DeterministicId(
                        SourceSupplierDue, id.ToString()),
                    SourceKind = SourceSupplierDue,
                    SourceKey = id.ToString(),
                    Title = $"مستحق مورد: {name}",
                    Direction = CashFlowDirection.Outflow,
                    Amount = due,
                    ExpectedDate = suggested,
                    IsSuggestedDate = true,
                    SuggestionBasis = basis,
                    Certainty = CashFlowCertainty.Expected
                });
            }
            return items;
        }

        /// <summary>
        /// مولد تاريخ مقترح مصرح بأساسه: مرجع + 30 يومًا، وإن
        /// فات فأسبوع من اليوم. المقترح لا يدخل فترة حتى يؤكده
        /// المستخدم (منطق البناء يعامله كغير مؤرخ).
        /// </summary>
        public static (DateTime Date, string Basis) SuggestDate(
            DateTime reference, string basis)
        {
            var suggested = reference.Date.AddDays(30);
            if (suggested <= DateTime.Today)
                return (DateTime.Today.AddDays(7),
                    basis + " — فات موعده فاقترحنا أسبوعًا من اليوم");
            return (suggested, basis);
        }

        /// <summary>
        /// الافتتاحي الرسمي (كاش+بنك+محفظة) والعهد منفصلة،
        /// بتعريف TreasuryBalanceService القائم.
        /// </summary>
        public static (decimal Opening, decimal Custody, decimal Official)
            LoadOpening(AppDbContext context)
        {
            RequireView(PermissionService.CurrentRole);
            var breakdown = TreasuryBalanceService.GetBreakdown(
                context.TreasuryTransactions.AsNoTracking().ToList());
            // الرسمي يشمل العهد بتعريف الخزينة القائم؛ الافتتاحي
            // النقدي الحر كاش+بنك+محفظة، والعهد سطر منفصل
            return (breakdown.Cash + breakdown.Bank + breakdown.Wallet,
                    breakdown.Custody,
                    breakdown.Total);
        }

        /// <summary>حفظ ضبط بند (تاريخ/يقين/استبعاد/يدوي) ببوابة خدمة.</summary>
        public static CashFlowPlanItem SaveItem(
            AppDbContext context, CashFlowPlanItem item)
        {
            RequireEdit(PermissionService.CurrentRole);
            if (item.Amount < 0)
                throw new ArgumentException(
                    "مبلغ بند التوقع موجب، والاتجاه وارد/صادر.");
            if (item.IsExcluded
                && string.IsNullOrWhiteSpace(item.ExcludeReason))
                throw new ArgumentException(
                    "استبعاد بند من التوقع يحتاج سببًا ظاهرًا.");
            item.UpdatedAtUtc = DateTime.UtcNow;
            if (item.SourceKind != SourceManual
                && item.SourceKey != null)
                item.Id = DeterministicId(
                    item.SourceKind, item.SourceKey);
            var existing = context.CashFlowPlanItems
                .FirstOrDefault(p => p.Id == item.Id);
            if (existing == null
                && item.SourceKind != SourceManual
                && item.SourceKey != null)
            {
                existing = context.CashFlowPlanItems.FirstOrDefault(p =>
                    p.SourceKind == item.SourceKind
                    && p.SourceKey == item.SourceKey);
            }
            if (existing == null)
            {
                if (item.ConfirmSuggestedDate)
                {
                    item.IsSuggestedDate = false;
                    item.SuggestionBasis = null;
                }
                item.CreatedByUsername ??=
                    CurrentUser.LoggedInUser?.Username;
                context.CashFlowPlanItems.Add(item);
                context.SaveChanges();
                return item;
            }
            if (existing.Id != item.Id)
            {
                // صف قديم بمفتاح عشوائي لنفس المصدر: تطبيع
                // هويته للحتمي حتى لا يصطدم بجهاز آخر
                string oldId = existing.Id;
                context.Entry(existing).State = EntityState.Detached;
                RawSqlGateway.Run(context,
                    "UPDATE \"CashFlowPlanItems\" SET \"Id\" = {0} " +
                    "WHERE \"Id\" = {1}", item.Id, oldId);
                existing = context.CashFlowPlanItems
                    .First(p => p.Id == item.Id);
            }
            // علامة «مقترح» لا تسقط بحفظ لم يغيّر التاريخ:
            // تغيير اليقين وحده لا يؤكد تاريخًا لم يبص عليه
            // المستخدم؛ تسقط بتغيير التاريخ فعلًا أو بتأكيد
            // صريح (سند 2111)
            // القيم الأصلية من القاعدة لا الكائن المتعقَّب:
            // الواجهة قد تعدّل الكائن نفسه قبل الحفظ
            var original = context.Entry(existing).OriginalValues;
            bool wasSuggested = original
                .GetValue<bool>(nameof(CashFlowPlanItem.IsSuggestedDate));
            DateTime? originalDate = original
                .GetValue<DateTime?>(nameof(CashFlowPlanItem.ExpectedDate));
            string? originalBasis = original
                .GetValue<string?>(nameof(CashFlowPlanItem.SuggestionBasis));
            bool sameDate = originalDate?.Date
                == item.ExpectedDate?.Date;
            if (wasSuggested && sameDate
                && !item.ConfirmSuggestedDate)
            {
                item.IsSuggestedDate = true;
                item.SuggestionBasis = originalBasis;
            }
            else if (wasSuggested)
            {
                item.IsSuggestedDate = false;
                item.SuggestionBasis = null;
            }
            existing.Title = item.Title;
            existing.Direction = item.Direction;
            existing.Amount = item.Amount;
            existing.ExpectedDate = item.ExpectedDate;
            existing.IsSuggestedDate = item.IsSuggestedDate;
            existing.SuggestionBasis = item.SuggestionBasis;
            existing.Certainty = item.Certainty;
            existing.IsExcluded = item.IsExcluded;
            existing.ExcludeReason = item.ExcludeReason;
            existing.RecurrenceMonths = item.RecurrenceMonths;
            existing.UpdatedAtUtc = item.UpdatedAtUtc;
            context.SaveChanges();
            return existing;
        }
    }
}
