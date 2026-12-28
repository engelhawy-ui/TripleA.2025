
namespace SimpleAccountingAppNew.Services.Plan4.Parties
{
    /// <summary>طبيعة الطرف القانونية.</summary>
    public enum PartyKind
    {
        /// <summary>شخص طبيعي: له رقم قومي، وقد تكون له بطاقة ضريبية.</summary>
        Individual,
        /// <summary>شركة/منشأة: لها رقم تسجيل ضريبي.</summary>
        Company
    }

    /// <summary>
    /// الطرف الموحّد (خطة 4، مسار 2/20): سجل واحد للشخص أو الشركة
    /// مهما تعددت أدواره (عميل/مورد/مقاول/مقدم خدمة/مهندس/شريك/مالك
    /// وحدة)، بدل سجلات متوازية في جداول العملاء والموردين والمهندسين
    /// والشركاء تنقسم بينها الحركات المالية. نموذج نقي بلا قاعدة ولا
    /// واجهة — الربط بالجداول القائمة خطوة ترحيل لاحقة منفصلة.
    /// الطرف المدموج لا يُحذف: يبقى شاهدًا (tombstone) غير نشط يشير
    /// إلى الناجي في <see cref="MergedIntoId"/> حتى لا تنكسر مرجعية
    /// تاريخية ولا يعود التكرار من باب آخر.
    /// </summary>
    public sealed record UnifiedParty(
        string Id,
        string DisplayName,
        PartyKind Kind,
        PartyRole Roles)
    {
        /// <summary>الاسم القانوني الكامل إن اختلف عن اسم العرض.</summary>
        public string? LegalName { get; init; }

        /// <summary>أرقام الهاتف كما أُدخلت؛ التطبيع عند المقارنة.</summary>
        public IReadOnlyList<string> Phones { get; init; } = Array.Empty<string>();

        /// <summary>الرقم القومي (أفراد) كما أُدخل.</summary>
        public string? NationalId { get; init; }

        /// <summary>رقم التسجيل الضريبي كما أُدخل.</summary>
        public string? TaxNumber { get; init; }

        public string? Email { get; init; }

        /// <summary>غير النشط لا يظهر في الاختيارات الجديدة.</summary>
        public bool IsActive { get; init; } = true;

        /// <summary>معرّف الطرف الناجي إن دُمج هذا الطرف فيه.</summary>
        public string? MergedIntoId { get; init; }

        public bool IsMerged => MergedIntoId != null;

        public bool HasRole(PartyRole role) => Roles.HasFlag(role);
    }

    /// <summary>
    /// البصمة المالية للطرف كما يحسبها المستدعي من جداوله: عدد الحركات
    /// المالية والعقود المرتبطة والرصيد المفتوح. حارس الدمج يقرر بها
    /// دون أن يعرف شيئًا عن قاعدة البيانات.
    /// </summary>
    public sealed record PartyFinancialFootprint(
        string PartyId,
        int TransactionCount,
        int ContractCount,
        decimal OpenBalance)
    {
        /// <summary>له حركات مالية مسجلة فعلًا.</summary>
        public bool HasFinancialMovements => TransactionCount > 0;

        /// <summary>له أي مرجعية (حركات أو عقود) ستحتاج إعادة توجيه عند الدمج.</summary>
        public bool HasAnyReferences =>
            TransactionCount > 0 || ContractCount > 0;

        public static PartyFinancialFootprint Empty(string partyId) =>
            new(partyId, 0, 0, 0m);
    }

    /// <summary>مشكلة تحقق واحدة: كود ثابت للبرمجة ورسالة عربية للعرض.</summary>
    public sealed record PartyValidationIssue(string Code, string Message);

    /// <summary>نتيجة تحقق الطرف: أخطاء مانعة وتنبيهات غير مانعة.</summary>
    public sealed record PartyValidationResult(
        IReadOnlyList<PartyValidationIssue> Errors,
        IReadOnlyList<PartyValidationIssue> Warnings)
    {
        public bool IsValid => Errors.Count == 0;
    }

    /// <summary>تحقق نقي من سلامة بيانات الطرف قبل الحفظ.</summary>
    public static class PartyValidation
    {
        public static PartyValidationResult Validate(UnifiedParty party)
        {
            if (party == null)
                throw new ArgumentNullException(nameof(party));

            var errors = new List<PartyValidationIssue>();
            var warnings = new List<PartyValidationIssue>();

            if (string.IsNullOrWhiteSpace(party.Id))
                errors.Add(new("MissingId", "معرّف الطرف مطلوب."));

            if (string.IsNullOrWhiteSpace(party.DisplayName)
                || party.DisplayName.Trim().Length < 2)
                errors.Add(new("MissingName", "اسم الطرف مطلوب (حرفان على الأقل)."));

            if (party.Roles == PartyRole.None)
                errors.Add(new("NoRoles",
                    "للطرف دور واحد على الأقل: عميل/مورد/مقاول/مقدم خدمة/مهندس/شريك/مالك وحدة."));
            else if (PartyRoles.HasUnknownBits(party.Roles))
                errors.Add(new("UnknownRole", "في أدوار الطرف قيم غير معروفة."));

            var seenPhones = new HashSet<string>(StringComparer.Ordinal);
            foreach (var phone in party.Phones)
            {
                var normalized = PartyIdentifiers.NormalizePhone(phone);
                if (normalized == null)
                {
                    errors.Add(new("InvalidPhone",
                        "رقم هاتف فارغ أو بلا أرقام."));
                    continue;
                }
                if (!PartyIdentifiers.IsValidEgyptianMobile(normalized))
                    warnings.Add(new("UnusualPhone",
                        "رقم هاتف لا يطابق صيغة المحمول المصري: "
                        + PartyIdentifiers.Mask(normalized)));
                if (!seenPhones.Add(normalized))
                    warnings.Add(new("DuplicatePhoneInParty",
                        "رقم الهاتف مكرر داخل الطرف نفسه: "
                        + PartyIdentifiers.Mask(normalized)));
            }

            var nationalId = PartyIdentifiers.NormalizeNationalId(party.NationalId);
            if (party.NationalId != null && nationalId == null)
                errors.Add(new("InvalidNationalId", "الرقم القومي بلا أرقام."));
            else if (nationalId != null
                     && !PartyIdentifiers.IsValidNationalId(nationalId))
                errors.Add(new("InvalidNationalId",
                    "الرقم القومي يجب أن يكون 14 رقمًا يبدأ بـ2 أو 3."));
            if (party.Kind == PartyKind.Company && nationalId != null)
                warnings.Add(new("CompanyWithNationalId",
                    "شركة مسجل لها رقم قومي — الرقم القومي للأفراد، تأكد من طبيعة الطرف."));

            var taxNumber = PartyIdentifiers.NormalizeTaxNumber(party.TaxNumber);
            if (party.TaxNumber != null && taxNumber == null)
                errors.Add(new("InvalidTaxNumber", "الرقم الضريبي بلا أرقام."));
            else if (taxNumber != null
                     && !PartyIdentifiers.IsValidTaxNumber(taxNumber))
                errors.Add(new("InvalidTaxNumber",
                    "رقم التسجيل الضريبي يجب أن يكون 9 أرقام."));
            if (party.Kind == PartyKind.Company && taxNumber == null)
                warnings.Add(new("CompanyWithoutTaxNumber",
                    "شركة بلا رقم تسجيل ضريبي — سيُطلب عند أول فاتورة."));

            if (party.IsMerged && party.IsActive)
                errors.Add(new("MergedButActive",
                    "الطرف المدموج في غيره يجب أن يكون غير نشط."));
            if (party.IsMerged
                && string.Equals(party.MergedIntoId, party.Id,
                    StringComparison.Ordinal))
                errors.Add(new("MergedIntoSelf",
                    "لا يُدمج الطرف في نفسه."));

            return new PartyValidationResult(errors, warnings);
        }
    }
}
