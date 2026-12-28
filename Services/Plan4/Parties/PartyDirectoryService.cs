// خطة 4 — مهمة 35: خدمة الدليل الموحّد فوق جداول
// الأطراف القائمة قراءةً فقط (AsNoTracking وإسقاطات
// أعمدة الهوية وحدها)، ودمج آمن برابط محفوظ يمرّ بحارس
// الدمج القائم (PartyMergeGuard) قبل أي حفظ.
//
// ما لا تفعله هذه الخدمة أبدًا: حذف سجل مصدر، أو تعديل
// اسمه/هاتفه، أو إعادة توجيه حركة أو عقد أو رصيد، أو
// ترحيل جدول إلى آخر. التاريخ المالي يبقى في جداوله
// الأصلية مرتبطًا بسجلاته الأصلية، والطرف الموحّد عرض
// مجمّع فوقها بأدوارها السبعة، وفكّ الرابط تراجع كامل.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Services.Plan4.Parties
{
    /// <summary>حصيلة تحميل الدليل مع الروابط التي بُني عليها.</summary>
    public sealed record PartyDirectoryLoadResult(
        PartyDirectoryResult Directory,
        IReadOnlyList<PartyLink> Links);

    /// <summary>حصيلة محاولة دمج برابط: حكم الحارس وهل حُفظ الرابط.</summary>
    public sealed record PartyLinkMergeResult(
        bool Saved,
        PartyMergeAssessment Assessment,
        string Message);

    public static class PartyDirectoryService
    {
        /// <summary>
        /// تحميل الدليل الموحّد من الجداول السبعة والروابط
        /// المحفوظة. قراءة فقط: لا SaveChanges هنا إطلاقًا.
        /// </summary>
        public static PartyDirectoryLoadResult Load(AppDbContext db)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل القراءة الحساسة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4Modules, "party-directory",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.View, AppPermission.ManageSettings);
            ArgumentNullException.ThrowIfNull(db);
            var sources = ReadSources(db);
            var footprints = ReadFootprints(db);
            var linkLoad = PartyLinkStore.Load(db);
            var directory = PartyDirectoryBuilder.Build(
                sources, linkLoad.Links, footprints);
            if (linkLoad.Problems.Count > 0)
                directory = directory with
                {
                    Problems = linkLoad.Problems
                        .Concat(directory.Problems).ToList()
                };
            return new PartyDirectoryLoadResult(directory, linkLoad.Links);
        }

        /// <summary>
        /// دمج آمن: تقييم حارس الدمج ببصمتي الطرفين
        /// الحقيقيتين من جداولهما، فإن أجاز حُفظ رابط
        /// الممتص ← الناجي وحده. طرفان لهما حركات مالية
        /// معًا لا يُربطان دون سبب ومعتمِد صريحين (خطة
        /// الحارس)، وتعـارض الرقم القومي/الضريبي مانع حتى
        /// يُحسم في السجلات المصدر نفسها — هذه الطبقة لا
        /// تختار قيمة نيابة عن المستخدم.
        /// </summary>
        public static PartyLinkMergeResult TryLinkMerge(
            AppDbContext db,
            UnifiedPartyView survivor,
            UnifiedPartyView absorbed,
            string? reason,
            string? approvedBy,
            DateTimeOffset? approvedAt = null)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4Modules, "party-directory",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit, AppPermission.ManageSettings);
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(survivor);
            ArgumentNullException.ThrowIfNull(absorbed);

            var hasApproval = !string.IsNullOrWhiteSpace(reason)
                && !string.IsNullOrWhiteSpace(approvedBy);
            var plan = hasApproval
                ? new PartyMergePlan(
                    survivor.Party.Id,
                    absorbed.Party.Id,
                    reason!.Trim(),
                    approvedBy!.Trim(),
                    approvedAt ?? DateTimeOffset.Now,
                    BuildLinkSteps(survivor, absorbed),
                    // إقرار صريح بأن تاريخ الطرفين المالي
                    // سيُقرأ من الآن ضمن طرف موحّد واحد،
                    // وإن بقيت صفوفه في جداولها الأصلية.
                    AcknowledgesFinancialRepointing: true)
                : null;

            var assessment = PartyMergeGuard.Evaluate(
                survivor.Party, absorbed.Party,
                survivor.Footprint, absorbed.Footprint, plan);
            if (!assessment.Allowed)
                return new PartyLinkMergeResult(
                    false, assessment,
                    "لم يُحفظ أي رابط: حارس الدمج رفض، "
                    + "والسجلات المصدر كما هي.");

            PartyLinkStore.AddLink(db, new PartyLink(
                absorbed.RootKey,
                survivor.RootKey,
                hasApproval ? reason!.Trim() : "ربط سجل بلا تاريخ مالي متعارض",
                hasApproval ? approvedBy!.Trim() : "حارس الدمج",
                approvedAt ?? DateTimeOffset.Now));
            return new PartyLinkMergeResult(
                true, assessment,
                "حُفظ رابط الدمج: «" + absorbed.Party.DisplayName
                + "» يُعرض ضمن «" + survivor.Party.DisplayName
                + "» بأدوار متحدة، وسجلاته وتاريخه في جداولها "
                + "الأصلية بلا حذف ولا نقل، وفكّ الرابط يعيد "
                + "العرض السابق.");
        }

        /// <summary>فكّ رابط دمج بمفتاح السجل الممتص؛ تراجع كامل وآمن.</summary>
        public static bool Unlink(AppDbContext db, string absorbedKey)
        {
            // خطة 4 مهمة 39: صلاحية سجل في الخدمة قبل الكتابة.
            RecordAccessGate.RequireForRoute(
                null, ShellRoutes.Plan4Modules, "party-directory",
                (0).ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                RecordAction.Edit, AppPermission.ManageSettings);
            ArgumentNullException.ThrowIfNull(db);
            return PartyLinkStore.RemoveLink(db, absorbedKey);
        }

        /// <summary>خطوات الدمج بالرابط كما تُعرض وتُحفظ في الخطة.</summary>
        public static IReadOnlyList<string> BuildLinkSteps(
            UnifiedPartyView survivor, UnifiedPartyView absorbed) => new[]
        {
            "التحقق أن الطرفين شخص/منشأة واحدة من مصادرهما: "
                + survivor.SourcesText + " و" + absorbed.SourcesText + ".",
            "حفظ رابط «" + absorbed.RootKey + " ← " + survivor.RootKey
                + "» بالسبب والمعتمِد والتاريخ.",
            "لا حذف ولا تعديل ولا إعادة توجيه: الحركات والعقود "
                + "والأرصدة تبقى في جداولها مرتبطة بسجلاتها الأصلية.",
            "مراجعة العرض الموحّد بعد الربط: الأدوار متحدة "
                + "والمصادر ظاهرة، وفكّ الرابط عند أي خطأ."
        };

        // ---------- قراءة المصادر السبعة ----------

        internal static IReadOnlyList<PartySourceRecord> ReadSources(
            AppDbContext db)
        {
            var sources = new List<PartySourceRecord>();

            foreach (var client in db.Clients.AsNoTracking()
                         .Select(c => new
                         {
                             c.ID, c.OwnerName, c.PhoneNumber,
                             c.IDCardNumber, c.ClientCode, c.PieceNumber
                         }).ToList())
                sources.Add(new PartySourceRecord(
                    PartySourceKind.Client, client.ID, client.OwnerName)
                {
                    Phone = client.PhoneNumber,
                    NationalId = client.IDCardNumber,
                    Detail = string.Join("، ", new[]
                    {
                        client.ClientCode,
                        string.IsNullOrWhiteSpace(client.PieceNumber)
                            ? null
                            : "قطعة " + client.PieceNumber
                    }.Where(x => !string.IsNullOrWhiteSpace(x)))
                });

            foreach (var supplier in db.SuppliersOrContractors
                         .AsNoTracking()
                         .Select(s => new
                         {
                             s.ID, s.Name, s.Type, s.PhoneNumber,
                             s.TaxNumber, s.Email
                         }).ToList())
                sources.Add(new PartySourceRecord(
                    PartySourceKind.SupplierOrContractor,
                    supplier.ID, supplier.Name)
                {
                    Roles = SupplierRoles(supplier.Type),
                    Phone = supplier.PhoneNumber,
                    TaxNumber = supplier.TaxNumber,
                    Email = supplier.Email,
                    Detail = supplier.Type
                });

            foreach (var provider in db.ServiceProviders.AsNoTracking()
                         .Select(p => new
                         {
                             p.Id, p.Name, p.Specialty, p.PhoneNumber,
                             p.TaxNumber, p.Email, p.IsActive
                         }).ToList())
                sources.Add(new PartySourceRecord(
                    PartySourceKind.ServiceProvider,
                    provider.Id, provider.Name)
                {
                    Phone = provider.PhoneNumber,
                    TaxNumber = provider.TaxNumber,
                    Email = provider.Email,
                    IsActive = provider.IsActive,
                    Detail = provider.Specialty
                });

            foreach (var engineer in db.Engineers.AsNoTracking()
                         .Select(e => new
                         {
                             e.Id, e.Name, e.PhoneNumber,
                             e.IDCardNumber, e.TaxCardNumber, e.Email,
                             e.SyndicateRegistration
                         }).ToList())
                sources.Add(new PartySourceRecord(
                    PartySourceKind.Engineer, engineer.Id, engineer.Name)
                {
                    Phone = engineer.PhoneNumber,
                    NationalId = engineer.IDCardNumber,
                    TaxNumber = engineer.TaxCardNumber,
                    Email = engineer.Email,
                    Detail = string.IsNullOrWhiteSpace(
                        engineer.SyndicateRegistration)
                        ? null
                        : "قيد نقابة " + engineer.SyndicateRegistration
                });

            foreach (var partner in db.Partners.AsNoTracking()
                         .Select(p => new { p.Id, p.Name, p.IsActive })
                         .ToList())
                sources.Add(new PartySourceRecord(
                    PartySourceKind.Partner, partner.Id, partner.Name)
                {
                    IsActive = partner.IsActive
                });

            foreach (var unit in db.OwnersUnits.AsNoTracking()
                         .Where(u => u.OwnerName != null
                                     && u.OwnerName != "")
                         .Select(u => new
                         {
                             u.Id, u.OwnerName, u.OwnerPhone,
                             u.UnitCode, u.Status
                         }).ToList())
                sources.Add(new PartySourceRecord(
                    PartySourceKind.UnitOwner, unit.Id, unit.OwnerName!)
                {
                    Phone = unit.OwnerPhone,
                    Detail = "وحدة " + unit.UnitCode
                             + " (" + unit.Status + ")"
                });

            foreach (var unit in db.Plan4OwnersUnits.AsNoTracking()
                         .Where(u => u.OwnerName != null
                                     && u.OwnerName != "")
                         .Select(u => new
                         {
                             u.Id, u.OwnerName, u.UnitCode
                         }).ToList())
                sources.Add(new PartySourceRecord(
                    PartySourceKind.Plan4UnitOwner,
                    unit.Id, unit.OwnerName!)
                {
                    Detail = "وحدة " + unit.UnitCode
                });

            return sources;
        }

        /// <summary>
        /// أدوار سجل المورد/المقاول من نص فئته القائم:
        /// «مقاول/صنايعي» مقاول، و«مورد/تاجر» مورد، ومن
        /// جمع الوصفين حمل الدورين، وغير المعروف يبقى
        /// موردًا كما كان يُعرض دائمًا في شاشاته.
        /// </summary>
        internal static PartyRole SupplierRoles(string? type)
        {
            var text = type ?? string.Empty;
            var roles = PartyRole.None;
            if (text.Contains("مقاول") || text.Contains("صنايعي"))
                roles |= PartyRole.Contractor;
            if (text.Contains("مورد") || text.Contains("تاجر"))
                roles |= PartyRole.Supplier;
            return roles == PartyRole.None ? PartyRole.Supplier : roles;
        }

        // ---------- بصمات التاريخ (أعداد فقط) ----------

        internal static IReadOnlyDictionary<string, PartyFinancialFootprint>
            ReadFootprints(AppDbContext db)
        {
            var transactions = new Dictionary<string, int>(
                StringComparer.Ordinal);
            var contracts = new Dictionary<string, int>(
                StringComparer.Ordinal);

            void Add(Dictionary<string, int> target,
                PartySourceKind kind,
                IEnumerable<(long Id, int Count)> rows)
            {
                foreach (var (id, count) in rows)
                {
                    var key = PartySourceKinds.KeyOf(kind, id);
                    target[key] = target.GetValueOrDefault(key) + count;
                }
            }

            // عميل: حركاته وعقوده في جداول العقود الخمسة.
            Add(transactions, PartySourceKind.Client,
                CountBy(db.Transactions.AsNoTracking()
                    .Where(t => t.ClientId != null)
                    .GroupBy(t => t.ClientId)));
            foreach (var rows in new[]
            {
                CountBy(db.NewContracts.AsNoTracking()
                    .GroupBy(c => c.ClientId)),
                CountBy(db.LandLicenseContracts.AsNoTracking()
                    .GroupBy(c => c.ClientId)),
                CountBy(db.SupervisionContracts.AsNoTracking()
                    .GroupBy(c => c.ClientId)),
                CountBy(db.ProfessionalLicenseContracts.AsNoTracking()
                    .GroupBy(c => c.ClientId)),
                CountBy(db.ProfessionalSupervisionContracts.AsNoTracking()
                    .GroupBy(c => c.ClientId))
            })
                Add(contracts, PartySourceKind.Client, rows);

            // مورد/مقاول: فواتير الشراء ودفعاته.
            Add(transactions, PartySourceKind.SupplierOrContractor,
                CountBy(db.PurchaseInvoices.AsNoTracking()
                    .GroupBy(i => i.SupplierOrContractorId)));
            Add(transactions, PartySourceKind.SupplierOrContractor,
                CountBy(db.SupplierPayments.AsNoTracking()
                    .GroupBy(p => p.SupplierOrContractorId)));

            // مقدم خدمة: إسناداته عقودًا ومدفوعاته حركات.
            Add(contracts, PartySourceKind.ServiceProvider,
                CountBy(db.ServiceProviderAssignments.AsNoTracking()
                    .GroupBy(a => a.ServiceProviderId)));
            Add(transactions, PartySourceKind.ServiceProvider,
                CountBy(db.ServiceProviderPayments.AsNoTracking()
                    .Join(db.ServiceProviderAssignments.AsNoTracking(),
                        p => p.AssignmentId, a => a.Id,
                        (p, a) => a.ServiceProviderId)
                    .GroupBy(id => id)));

            // مهندس: عقوده في جداول العقود الخمسة.
            foreach (var rows in new[]
            {
                CountBy(db.NewContracts.AsNoTracking()
                    .GroupBy(c => c.EngineerId)),
                CountBy(db.LandLicenseContracts.AsNoTracking()
                    .GroupBy(c => c.EngineerId)),
                CountBy(db.SupervisionContracts.AsNoTracking()
                    .GroupBy(c => c.EngineerId)),
                CountBy(db.ProfessionalLicenseContracts.AsNoTracking()
                    .GroupBy(c => c.EngineerId)),
                CountBy(db.ProfessionalSupervisionContracts.AsNoTracking()
                    .GroupBy(c => c.EngineerId))
            })
                Add(contracts, PartySourceKind.Engineer, rows);

            // شريك: قيود حسابه الجاري حركات وعضوياته عقودًا.
            Add(transactions, PartySourceKind.Partner,
                CountBy(db.PartnerCurrentEntries.AsNoTracking()
                    .GroupBy(e => e.PartnerId)));
            Add(contracts, PartySourceKind.Partner,
                CountBy(db.PartnerProjectMemberships.AsNoTracking()
                    .GroupBy(m => m.PartnerId)));

            // مالك وحدة: سطور مطالباته ومدفوعاتها.
            Add(contracts, PartySourceKind.UnitOwner,
                CountBy(db.OwnersChargeLines.AsNoTracking()
                    .GroupBy(l => l.UnitId)));
            Add(transactions, PartySourceKind.UnitOwner,
                CountBy(db.OwnersPayments.AsNoTracking()
                    .Join(db.OwnersChargeLines.AsNoTracking(),
                        p => p.ChargeLineId, l => l.Id,
                        (p, l) => l.UnitId)
                    .GroupBy(id => id)));

            // مالك وحدة خطة 4: مطالباته.
            Add(contracts, PartySourceKind.Plan4UnitOwner,
                CountBy(db.Plan4OwnersClaims.AsNoTracking()
                    .GroupBy(c => c.UnitId)));

            var keys = new HashSet<string>(
                transactions.Keys.Concat(contracts.Keys),
                StringComparer.Ordinal);
            return keys.ToDictionary(
                key => key,
                key => new PartyFinancialFootprint(
                    key,
                    transactions.GetValueOrDefault(key),
                    contracts.GetValueOrDefault(key),
                    0m),
                StringComparer.Ordinal);
        }

        private static IReadOnlyList<(long Id, int Count)> CountBy<T>(
            IQueryable<IGrouping<int, T>> groups) =>
            groups.Select(g => new { Id = g.Key, Count = g.Count() })
                .ToList()
                .Select(r => ((long)r.Id, r.Count)).ToList();

        private static IReadOnlyList<(long Id, int Count)> CountBy<T>(
            IQueryable<IGrouping<int?, T>> groups) =>
            groups.Select(g => new { Id = g.Key, Count = g.Count() })
                .ToList()
                .Where(r => r.Id != null)
                .Select(r => ((long)r.Id!.Value, r.Count)).ToList();

        private static IReadOnlyList<(long Id, int Count)> CountBy<T>(
            IQueryable<IGrouping<long, T>> groups) =>
            groups.Select(g => new { Id = g.Key, Count = g.Count() })
                .ToList()
                .Select(r => (r.Id, r.Count)).ToList();
    }
}
