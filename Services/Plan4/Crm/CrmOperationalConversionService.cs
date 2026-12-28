using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Services.Plan4.Crm
{
    /// <summary>نوع العقد التشغيلي المنشأ من عرض CRM.</summary>
    public enum CrmOperationalContractKind
    {
        License = 1,
        Supervision = 2
    }

    /// <summary>
    /// مدخلات إنشاء العقد التشغيلي الصريحة كلها: النوع
    /// والعميل برقمه والمهندس برقمه ورقم العقد وتاريخه
    /// والفاعل وبيانات المكتب والقطعة والخدمة/النطاق
    /// وطريقة السداد. لا نوع ولا مهندس ولا تاريخ ولا
    /// عملة تُخترع؛ تأكيدا اختلاف اسم العميل وعملة
    /// العقد قراران صريحان منفصلان.
    /// </summary>
    public sealed record CrmOperationalContractInput(
        CrmOperationalContractKind Kind,
        int ClientId,
        int EngineerId,
        string ContractNumber,
        DateOnly ContractDate,
        DateOnly? EndDate,
        string Actor,
        string OfficeName,
        string OfficeAddress,
        string OfficePhone,
        string? OfficeTaxNumber,
        string? OfficeLicenseNumber,
        string? PlotNumber,
        string? PlotArea,
        string? PlotLocation,
        string? PlotDistrict,
        string? PlotNeighborhood,
        string ServiceOrScopeDescription,
        string PaymentMethod,
        string? PaymentSchedule,
        string? Notes,
        bool ConfirmClientNameMismatch,
        bool ConfirmContractCurrency);

    public sealed record CrmOperationalConversionResult(
        bool Success,
        bool AlreadyConverted,
        CrmOperationalContractKind? ContractKind,
        int? ContractId,
        string ContractNumber,
        int ActivitiesSaved,
        int OpenFollowUpsToReview,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> MissingFields);

    /// <summary>
    /// خطة 4 — مهمة 71 (موجة 2): تحويل عرض CRM المقبول
    /// إلى عقد تشغيلي فعلي (ترخيص أو إشراف) في معاملة
    /// حفظ واحدة مع إغلاق الفرصة مكسبًا ووسم العرض
    /// محوّلًا وسجل تغيير المرحلة. الأنشطة أسطر
    /// AuditEntries داخل قاعدة البيانات نفسها (كيانات
    /// CRM والعقد مدققة مركزيًا) بمعاملة الحفظ نفسها،
    /// لا ملف جانبي. عرض محوّل من موجة سابقة بلا عقد
    /// تشغيلي يُستكمل عقده بلا عقد ثانٍ، ووجود عقد
    /// برقم العقد نفسه يوقف أي إنشاء مكرر.
    /// </summary>
    public static class CrmOperationalConversionService
    {
        public static async Task<CrmOperationalConversionResult>
            ConvertAsync(
                AppDbContext db, long companyId,
                string opportunityId,
                CrmOperationalContractInput input,
                DateTime occurredAtUtc,
                CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(input);
            string number = Clean(input.ContractNumber) ?? string.Empty;
            string actor = Clean(input.Actor) ?? string.Empty;

            CrmOperationalConversionResult Fail(
                IEnumerable<string> errors,
                IEnumerable<string>? missing = null,
                int openFollowUps = 0) => new(
                    false, false, null, null, number, 0,
                    openFollowUps, errors.ToList(),
                    (missing ?? Array.Empty<string>()).ToList());

            if (number.Length == 0)
                return Fail(new[]
                    { "رقم العقد مطلوب صراحة؛ لا يُخترع ترقيم." });
            if (actor.Length == 0)
                return Fail(new[]
                    { "فاعل التحويل مطلوب صراحة؛ لا نشاط مجهول." });
            if (string.IsNullOrWhiteSpace(opportunityId))
                return Fail(new[] { "معرّف الفرصة مطلوب." });

            var opportunityEntity = await db
                .Set<Plan4CrmOpportunityEntity>()
                .Include(o => o.FollowUps)
                .Include(o => o.Offers)
                    .ThenInclude(offer => offer.Lines)
                .FirstOrDefaultAsync(o =>
                    o.CompanyId == companyId
                    && o.OpportunityId == opportunityId,
                    cancellationToken);
            if (opportunityEntity == null)
                return Fail(new[]
                    { "الفرصة المحددة غير موجودة في القاعدة." });
            var offerEntity = opportunityEntity.Offers
                .Where(o =>
                    o.Status == (int)CrmOfferStatus.Accepted
                    || o.Status == (int)CrmOfferStatus.Converted)
                .OrderByDescending(o => o.UpdatedAtUtc)
                .FirstOrDefault();
            if (offerEntity == null)
                return Fail(new[]
                {
                    "لا عرض مقبول لهذه الفرصة؛ اقبل عرضًا أولًا "
                    + "ثم حوّله إلى عقد."
                });
            int openFollowUps = opportunityEntity.FollowUps
                .Count(f => f.CompletedDate == null);

            var existingLicense = await db
                .ProfessionalLicenseContracts.AsNoTracking()
                .FirstOrDefaultAsync(c =>
                    c.ContractNumber == number, cancellationToken);
            var existingSupervision = existingLicense == null
                ? await db.ProfessionalSupervisionContracts
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c =>
                        c.ContractNumber == number,
                        cancellationToken)
                : null;
            var existingLegacy = existingLicense == null
                    && existingSupervision == null
                ? await db.NewContracts.AsNoTracking()
                    .FirstOrDefaultAsync(c =>
                        c.ContractNumber == number,
                        cancellationToken)
                : null;
            bool offerConverted = offerEntity.Status
                == (int)CrmOfferStatus.Converted;
            string? convertedRef =
                Clean(offerEntity.ConvertedContractRef);
            if (existingLicense != null
                || existingSupervision != null
                || existingLegacy != null)
            {
                if (offerConverted
                    && string.Equals(convertedRef, number,
                        StringComparison.Ordinal)
                    && existingLegacy == null)
                    return new CrmOperationalConversionResult(
                        true, true,
                        existingLicense != null
                            ? CrmOperationalContractKind.License
                            : CrmOperationalContractKind.Supervision,
                        existingLicense?.ID
                            ?? existingSupervision?.ID,
                        number, 0, openFollowUps,
                        Array.Empty<string>(),
                        Array.Empty<string>());
                return Fail(new[]
                {
                    "يوجد عقد تشغيلي برقم «" + number
                    + "» أصلًا؛ لن يُنشأ عقد ثانٍ بنفس الرقم."
                }, openFollowUps: openFollowUps);
            }
            if (offerConverted
                && !string.Equals(convertedRef, number,
                    StringComparison.Ordinal))
                return Fail(new[]
                {
                    convertedRef == null
                        ? "العرض موسوم محوّلًا بلا مرجع عقد؛ "
                          + "لا يُنشأ عقد تخمينًا."
                        : "العرض محوّل سابقًا إلى العقد «"
                          + convertedRef + "» لا إلى «"
                          + number + "»."
                }, openFollowUps: openFollowUps);

            var inputErrors = ValidateInput(input);
            if (inputErrors.Count > 0)
                return Fail(inputErrors,
                    openFollowUps: openFollowUps);

            var client = await db.Clients.AsNoTracking()
                .FirstOrDefaultAsync(c => c.ID == input.ClientId,
                    cancellationToken);
            if (client == null)
                return Fail(new[]
                {
                    "العميل رقم " + input.ClientId
                    + " غير موجود في البرنامج."
                }, openFollowUps: openFollowUps);
            var engineer = await db.Engineers.AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == input.EngineerId,
                    cancellationToken);
            if (engineer == null)
                return Fail(new[]
                {
                    "المهندس رقم " + input.EngineerId
                    + " غير موجود في البرنامج."
                }, openFollowUps: openFollowUps);

            foreach (string? clientRef in new[]
                     {
                         opportunityEntity.ClientRef,
                         offerEntity.ClientRef
                     })
            {
                if (Clean(clientRef) is { } reference
                    && (!int.TryParse(reference,
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out int referencedId)
                        || referencedId != input.ClientId))
                    return Fail(new[]
                    {
                        "الفرصة/العرض مربوط بعميل «" + reference
                        + "» لا بالعميل المدخل "
                        + input.ClientId
                        + "؛ لا يُنشأ عقد لعميل آخر صامتًا."
                    }, openFollowUps: openFollowUps);
            }

            var opportunity = ToDomain(opportunityEntity);
            var offer = ToDomain(
                offerEntity, opportunityEntity.OpportunityId);
            CrmContractDraft draft;
            IReadOnlyList<string> activitySummaries;
            if (!offerConverted)
            {
                var flow = CrmContractConversionFlow
                    .ConvertToContract(
                        opportunity, offer, number,
                        input.ContractDate, actor, occurredAtUtc,
                        followUps: opportunityEntity.FollowUps
                            .Select(f => new CrmFollowUp(
                                f.FollowUpId,
                                opportunityEntity.OpportunityId,
                                f.Title, f.DueDate,
                                f.CompletedDate, f.OwnerName))
                            .ToList());
                if (!flow.IsComplete || flow.Draft == null)
                    return Fail(flow.Reasons, flow.MissingFields,
                        flow.OpenFollowUpsToReview.Count);
                draft = flow.Draft;
                activitySummaries = flow.Activities
                    .Select(a => a.Summary).ToList();
                openFollowUps = flow.OpenFollowUpsToReview.Count;
            }
            else
            {
                // استكمال موجة سابقة: العرض محوّل بمرجعه
                // ولا عقد تشغيلي بعد؛ تُبنى بيانات العقد من
                // العرض نفسه بلا وسم ثانٍ ولا عقد مكرر.
                var completedOffer = offer with
                {
                    Status = CrmOfferStatus.Accepted,
                    OpportunityId = Clean(offer.OpportunityId)
                        ?? opportunity.Id,
                    ClientName = Clean(offer.ClientName)
                        ?? opportunity.ClientName,
                    Currency = Clean(offer.Currency)
                        ?? Clean(opportunity.Currency)
                };
                var conversion = CrmOfferConverter
                    .ConvertToContractData(
                        completedOffer, opportunity, number,
                        input.ContractDate);
                if (!conversion.IsComplete
                    || conversion.Draft == null)
                    return Fail(conversion.Reasons,
                        conversion.MissingFields, openFollowUps);
                draft = conversion.Draft;
                activitySummaries = new[]
                {
                    "استُكمل العقد التشغيلي «" + number
                    + "» لعرض CRM محوّل سابقًا بلا عقد."
                };
            }

            if (!input.ConfirmContractCurrency)
                return Fail(new[]
                {
                    "أكّد صراحة أن إجمالي العرض بعملته «"
                    + draft.Currency
                    + "» هو إجمالي العقد بلا تحويل عملة."
                }, openFollowUps: openFollowUps);
            bool nameMatches =
                SameName(draft.ClientName, client.OwnerName)
                || SameName(draft.ClientName, client.AgentName);
            if (!nameMatches && !input.ConfirmClientNameMismatch)
                return Fail(new[]
                {
                    "اسم عميل العرض «" + draft.ClientName
                    + "» يختلف عن اسم العميل رقم "
                    + client.ID + " «" + client.OwnerName
                    + "»؛ أكّد صراحة أنه العميل المقصود أو "
                    + "صحّح الرقم."
                }, openFollowUps: openFollowUps);

            string sourceNotes = BuildSourceNotes(
                draft, opportunityEntity, offerEntity, input);
            int? contractId = null;
            ProfessionalLicenseContract? license = null;
            ProfessionalSupervisionContract? supervision = null;
            if (input.Kind == CrmOperationalContractKind.License)
            {
                license = BuildLicenseContract(
                    input, draft, engineer, sourceNotes);
                db.ProfessionalLicenseContracts.Add(license);
            }
            else
            {
                supervision = BuildSupervisionContract(
                    input, draft, engineer, sourceNotes);
                db.ProfessionalSupervisionContracts.Add(supervision);
            }

            var now = occurredAtUtc.Kind == DateTimeKind.Utc
                ? occurredAtUtc
                : DateTime.SpecifyKind(
                    occurredAtUtc, DateTimeKind.Utc);
            int fromStage = opportunityEntity.Stage;
            opportunityEntity.Stage = (int)CrmStage.Won;
            opportunityEntity.NextFollowUpDate = null;
            opportunityEntity.LastActivityDate =
                DateOnly.FromDateTime(now);
            opportunityEntity.ClientRef =
                input.ClientId.ToString(
                    CultureInfo.InvariantCulture);
            opportunityEntity.RowVersion++;
            opportunityEntity.UpdatedAtUtc = now;
            offerEntity.Status = (int)CrmOfferStatus.Converted;
            offerEntity.ConvertedContractRef = number;
            offerEntity.ConvertedAtUtc ??= now;
            offerEntity.ClientRef =
                input.ClientId.ToString(
                    CultureInfo.InvariantCulture);
            offerEntity.RowVersion++;
            offerEntity.UpdatedAtUtc = now;
            if (fromStage != (int)CrmStage.Won)
                db.Set<Plan4CrmOpportunityStageChangeEntity>()
                    .Add(new Plan4CrmOpportunityStageChangeEntity
                    {
                        OpportunityId = opportunityEntity.Id,
                        FromStage = fromStage,
                        ToStage = (int)CrmStage.Won,
                        IsReopen = false,
                        ChangedAtUtc = now,
                        ChangedByRef = actor,
                        Reason = "تحويل العرض المقبول إلى العقد "
                            + "التشغيلي «" + number + "»."
                    });

            int activitiesBefore = await db.AuditEntries
                .CountAsync(cancellationToken);
            string reason = "فاعل تحويل CRM المدخل: " + actor
                + "؛ " + string.Join(" ", activitySummaries);
            using (DataAuditService.BeginReasonScope(
                       reason.Length > 500
                           ? reason[..500]
                           : reason))
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            int activitiesSaved = await db.AuditEntries
                .CountAsync(cancellationToken) - activitiesBefore;
            contractId = license?.ID ?? supervision?.ID;
            return new CrmOperationalConversionResult(
                true, false, input.Kind, contractId, number,
                activitiesSaved, openFollowUps,
                Array.Empty<string>(), Array.Empty<string>());
        }

        private static List<string> ValidateInput(
            CrmOperationalContractInput input)
        {
            var errors = new List<string>();
            if (!Enum.IsDefined(input.Kind))
                errors.Add("نوع العقد التشغيلي مطلوب اختيارًا صريحًا.");
            if (input.ClientId <= 0)
                errors.Add("رقم العميل في البرنامج مطلوب صراحة.");
            if (input.EngineerId <= 0)
                errors.Add("رقم المهندس في البرنامج مطلوب صراحة.");
            if (input.EndDate is { } end
                && end < input.ContractDate)
                errors.Add("تاريخ نهاية العقد قبل تاريخه.");
            Require(errors, input.OfficeName, "اسم المكتب");
            Require(errors, input.OfficeAddress, "عنوان المكتب");
            Require(errors, input.OfficePhone, "هاتف المكتب");
            Require(errors, input.ServiceOrScopeDescription,
                "وصف الخدمة/نطاق العقد");
            Require(errors, input.PaymentMethod, "طريقة السداد");
            return errors;
        }

        private static void Require(
            List<string> errors, string? value, string label)
        {
            if (string.IsNullOrWhiteSpace(value))
                errors.Add(label + " مطلوب صراحة.");
        }

        private static ProfessionalLicenseContract
            BuildLicenseContract(
                CrmOperationalContractInput input,
                CrmContractDraft draft, Engineer engineer,
                string sourceNotes) => new()
            {
                ContractNumber = input.ContractNumber.Trim(),
                ContractDate = input.ContractDate
                    .ToDateTime(TimeOnly.MinValue),
                ClientId = input.ClientId,
                OfficeName = input.OfficeName.Trim(),
                OfficeAddress = input.OfficeAddress.Trim(),
                OfficePhone = input.OfficePhone.Trim(),
                OfficeTaxNumber = Clean(input.OfficeTaxNumber)
                    ?? string.Empty,
                OfficeLicenseNumber =
                    Clean(input.OfficeLicenseNumber)
                    ?? string.Empty,
                EngineerId = input.EngineerId,
                EngineerPhone = engineer.PhoneNumber
                    ?? string.Empty,
                EngineerTaxId = engineer.TaxCardNumber
                    ?? string.Empty,
                EngineerLicenseNumber =
                    engineer.SyndicateRegistration,
                EngineerDetails = "الاسم: " + engineer.Name
                    + (string.IsNullOrWhiteSpace(
                           engineer.OfficeAddress)
                        ? string.Empty
                        : "\nعنوان المكتب: "
                          + engineer.OfficeAddress),
                PlotNumber = Clean(input.PlotNumber)
                    ?? string.Empty,
                PlotArea = Clean(input.PlotArea) ?? string.Empty,
                PlotLocation = Clean(input.PlotLocation)
                    ?? string.Empty,
                PlotDistrict = Clean(input.PlotDistrict)
                    ?? string.Empty,
                PlotNeighborhood =
                    Clean(input.PlotNeighborhood) ?? string.Empty,
                ServiceType =
                    input.ServiceOrScopeDescription.Trim(),
                ServiceDescription =
                    input.ServiceOrScopeDescription.Trim(),
                TotalFees = draft.TotalAmount!.Value,
                PaymentMethod = input.PaymentMethod.Trim(),
                PaymentSchedule = Clean(input.PaymentSchedule)
                    ?? string.Empty,
                EstimatedDurationDays = input.EndDate is { } end
                    ? end.DayNumber - input.ContractDate.DayNumber
                    : 0,
                StartDate = input.ContractDate
                    .ToDateTime(TimeOnly.MinValue),
                EndDate = input.EndDate?.ToDateTime(
                    TimeOnly.MinValue),
                Notes = sourceNotes,
                CreatedAt = DateTime.Now
            };

        private static ProfessionalSupervisionContract
            BuildSupervisionContract(
                CrmOperationalContractInput input,
                CrmContractDraft draft, Engineer engineer,
                string sourceNotes) => new()
            {
                ContractNumber = input.ContractNumber.Trim(),
                ContractDate = input.ContractDate
                    .ToDateTime(TimeOnly.MinValue),
                ClientId = input.ClientId,
                OfficeName = input.OfficeName.Trim(),
                OfficeAddress = input.OfficeAddress.Trim(),
                OfficePhone = input.OfficePhone.Trim(),
                OfficeTaxNumber = Clean(input.OfficeTaxNumber)
                    ?? string.Empty,
                OfficeLicenseNumber =
                    Clean(input.OfficeLicenseNumber)
                    ?? string.Empty,
                EngineerId = input.EngineerId,
                EngineerPhone = engineer.PhoneNumber
                    ?? string.Empty,
                EngineerTaxId = engineer.TaxCardNumber
                    ?? string.Empty,
                EngineerLicenseNumber =
                    engineer.SyndicateRegistration,
                PlotNumber = Clean(input.PlotNumber)
                    ?? string.Empty,
                PlotArea = Clean(input.PlotArea) ?? string.Empty,
                PlotLocation = Clean(input.PlotLocation)
                    ?? string.Empty,
                PlotDistrict = Clean(input.PlotDistrict)
                    ?? string.Empty,
                PlotNeighborhood =
                    Clean(input.PlotNeighborhood) ?? string.Empty,
                ScopeOtherWork =
                    input.ServiceOrScopeDescription.Trim(),
                ContractDuration = input.EndDate is { } end
                    ? (end.DayNumber
                       - input.ContractDate.DayNumber) + " يوم"
                    : string.Empty,
                ContractEndDate = input.EndDate?.ToString(
                    "yyyy-MM-dd", CultureInfo.InvariantCulture)
                    ?? string.Empty,
                EndDate = input.EndDate?.ToDateTime(
                    TimeOnly.MinValue),
                FeesType = "مبلغ ثابت",
                FeesPercentage = 0m,
                TotalFees = draft.TotalAmount!.Value,
                ContractKind = SupervisionContractKind.FixedAmount,
                FeeBasisDescription = sourceNotes,
                PaymentMethod = input.PaymentMethod.Trim(),
                PaymentSchedule = Clean(input.PaymentSchedule)
                    ?? string.Empty,
                Notes = sourceNotes,
                CreatedAt = DateTime.Now
            };

        private static string BuildSourceNotes(
            CrmContractDraft draft,
            Plan4CrmOpportunityEntity opportunity,
            Plan4CrmOfferEntity offer,
            CrmOperationalContractInput input)
        {
            var lines = draft.Lines.Select((line, index) =>
                (index + 1) + ") " + line.Description
                + " — كمية " + Money(line.Quantity)
                + " " + line.Unit
                + " × سعر " + Money(line.UnitPrice)
                + " = " + Money(line.LineTotal));
            string notes =
                "أُنشئ من CRM: فرصة «" + opportunity.Title
                + "» (" + opportunity.OpportunityId
                + ") وعرض «" + (draft.SourceOfferNumber
                    ?? draft.SourceOfferId)
                + "» بلا إعادة إدخال بنوده.\n"
                + string.Join("\n", lines)
                + "\nالمجموع قبل الخصم: " + Money(draft.Subtotal)
                + "؛ الخصم: " + Money(draft.DiscountTotal)
                + "؛ الصافي: " + Money(draft.NetAmount)
                + "؛ الضريبة: " + Money(draft.TaxAmount)
                + "؛ الإجمالي: " + Money(draft.TotalAmount)
                + " " + draft.Currency + "."
                + (string.IsNullOrWhiteSpace(draft.Terms)
                    ? string.Empty
                    : "\nشروط العرض: " + draft.Terms.Trim())
                + (string.IsNullOrWhiteSpace(input.Notes)
                    ? string.Empty
                    : "\nملاحظات التحويل: "
                      + input.Notes.Trim());
            return notes;
        }

        private static string Money(decimal? value) =>
            value?.ToString("0.00",
                CultureInfo.InvariantCulture) ?? "غير معروف";

        private static bool SameName(string? left, string? right) =>
            !string.IsNullOrWhiteSpace(left)
            && !string.IsNullOrWhiteSpace(right)
            && string.Equals(left.Trim(), right.Trim(),
                StringComparison.Ordinal);

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static CrmOpportunity ToDomain(
            Plan4CrmOpportunityEntity e) => new(
                e.OpportunityId, e.ClientName, e.Title,
                Enum.IsDefined(typeof(CrmStage), e.Stage)
                    ? (CrmStage)e.Stage : CrmStage.New,
                e.EstimatedValue, e.ProbabilityPercent,
                e.Currency, e.ExpectedCloseDate,
                e.NextFollowUpDate, e.LastActivityDate,
                e.OwnerName, e.Source, e.Notes);

        private static CrmOffer ToDomain(
            Plan4CrmOfferEntity e, string opportunityId) => new(
                e.OfferId, e.Number, e.ClientName,
                Enum.IsDefined(typeof(CrmOfferStatus), e.Status)
                    ? (CrmOfferStatus)e.Status
                    : CrmOfferStatus.Draft,
                e.Lines.OrderBy(l => l.LineNumber)
                    .Select(l => new CrmOfferLine(
                        l.Description, l.Quantity, l.Unit,
                        l.UnitPrice)).ToList(),
                opportunityId, e.Currency, e.IssueDate,
                e.ValidUntil, e.DiscountPercent,
                e.DiscountAmount, e.TaxPercent, e.Terms);
    }
}
