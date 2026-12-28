using System.IO;
using System.Security.Cryptography;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// مسار قاعدة مخصص مضبوط في الإعدادات لكن ملفه غير موجود
    /// (نُقل/حُذف/قرص غير متصل). رسالته عربية صريحة بالمسار
    /// وما يجب فعله، بدل السقوط الصامت لقاعدة افتراضية فارغة
    /// تبدو كأن البيانات ضاعت (بند 20).
    /// </summary>
    public sealed class MissingCustomDatabaseException : FileNotFoundException
    {
        public string CustomPath { get; }

        public MissingCustomDatabaseException(string customPath)
            : base(DataMigration.BuildMissingCustomDatabaseMessage(customPath), customPath)
            => CustomPath = customPath;
    }

    /// <summary>
    /// تعذّرت قراءة الإعدادات نفسها (صلاحيات/قفل ملف/قرص) فلا
    /// يُعرف هل فيها مسار قاعدة مخصص أصلًا. غياب الإعدادات أو
    /// غياب المسار المخصص حالة مشروعة تصل للافتراضي، أما خطأ
    /// الوصول ففشل مغلق برسالة عربية: افتراض «لا مسار مخصص»
    /// عند تعذر القراءة كان يفتح قاعدة افتراضية صامتة تبدو
    /// كأن البيانات ضاعت. تلف المحتوى له نوعه المستقل
    /// CorruptSettingsException ولا يُغلَّف هنا.
    /// </summary>
    public sealed class SettingsAccessException : InvalidOperationException
    {
        public SettingsAccessException(Exception inner)
            : base(DataMigration.BuildSettingsAccessMessage(inner.Message), inner)
        {
        }
    }

    /// <summary>
    /// مسار قاعدة مخصص مضبوط، لكن التحقق من ملفه فشل بخطأ
    /// وصول (صلاحية/قفل/قرص أو شبكة) لا بغياب مؤكد: File.Exists
    /// كان يبتلع الخطأين معًا فيُبلَّغ «مفقود» عن ملف قد يكون
    /// موجودًا، أو يُتجاوز الفحص للافتراضي. فشل مغلق برسالة
    /// عربية تميّزه عن MissingCustomDatabaseException.
    /// </summary>
    public sealed class InaccessibleCustomDatabaseException : IOException
    {
        public string CustomPath { get; }

        public InaccessibleCustomDatabaseException(string customPath, Exception inner)
            : base(DataMigration.BuildInaccessibleCustomDatabaseMessage(
                       customPath, inner.Message), inner)
            => CustomPath = customPath;
    }

    public static class DataMigration
    {
        private static readonly string OldPath1 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TRIPLE.A", AppProfile.DatabaseFileName);
        private static readonly string OldPath2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimpleAccountingApp", AppProfile.DatabaseFileName);
        private static readonly string NewPath = AppProfile.DefaultDatabasePath;

        public static string GetDatabasePath()
        {
            // المسار الافتراضي من مصدره الواحد AppProfile
            string newPath = NewPath;

            // المسارات القديمة الممكنة
            string oldPath1 = OldPath1;
            string oldPath2 = OldPath2;

            // التحقق من مسار قاعدة مخصص من الإعدادات: يُحترم كما هو
            // حتى لو كان ملفه مفقودًا الآن — لا سقوط للمسار الافتراضي
            // ولا إنشاء قاعدة فارغة صامتة مكانه. بدء التشغيل يفحص
            // GetMissingCustomDatabasePath قبل فتح أي سياق ويعرض
            // الرسالة الصريحة ويتوقف (بعد تطبيق تنزيل سحابي مرحّل
            // إن وُجد، لأنه قد يعيد الملف نفسه).
            string? customPath = GetCustomDatabasePath();
            if (!string.IsNullOrEmpty(customPath))
            {
                // المكان الذي اختاره المستخدم في أول تشغيل أو
                // الإعدادات يُحترم كما هو في كل النسخ، حتى
                // البرتابل/التجريبية: لا ربط بمكان معين، وكل
                // صفحات البرنامج تقرأ من هذا المصدر الواحد.
                // الاستثناء الوحيد عزل التجربة: مسار داخل جذر
                // بيانات المكتب الحقيقي أو مساريه القديمين هو
                // قاعدة المكتب نفسها، وفتحها من التجريبي (ولو
                // بإعدادات منسوخة أو اختيار مجلد بالخطأ) يكسر
                // العزل ويعرّضها لترحيلات وكتابات تجريبية —
                // فشل مغلق صريح، واختيار أي مكان جديد آخر يبقى
                // محترمًا كما هو.
                if (AppProfile.IsTrial
                    && IsRealOfficeDatabasePath(customPath))
                    throw new InvalidOperationException(
                        "النسخة التجريبية معزولة ولا تفتح قاعدة بيانات المكتب الحقيقية:\n"
                        + customPath + "\n"
                        + "توقف البرنامج ولم يفتحها ولم يكتب فيها. اختر للتجربة "
                        + "مكانًا جديدًا خارج مجلد بيانات المكتب، أو شغّل النسخة الحقيقية.");
                return customPath;
            }
            if (AppProfile.IsTrial)
            {
                // جذر التجربة نفسه قد يكون junction/symlink إلى
                // جذر المكتب الحقيقي، فالافتراضي شكله تجريبي
                // وفعله قاعدة المكتب — نفس رفض المسار المخصص.
                if (IsRealOfficeDatabasePath(newPath))
                    throw new InvalidOperationException(
                        "النسخة التجريبية معزولة ولا تفتح قاعدة بيانات المكتب الحقيقية:\n"
                        + newPath + "\n"
                        + "توقف البرنامج ولم يفتحها ولم يكتب فيها. مجلد بيانات "
                        + "التجربة رابط إلى مجلد بيانات المكتب؛ أزله أو شغّل النسخة الحقيقية.");
                return newPath; // لا ترحيل من أي مسار حقيقي/قديم
            }

            // الحالات الأربع: قديم فقط/جديد فقط/الاتنين/لا شيء
            bool newExists = File.Exists(newPath);
            bool old1Exists = File.Exists(oldPath1);
            bool old2Exists = File.Exists(oldPath2);

            // ملف جديد بحجم صفر بلا WAL ممتلئ مجرد عنصر نائب فارغ
            // (إنشاء سابق لم يكتب شيئًا)، لا قاعدة حقيقية تمنع ترحيل
            // القديمة الممتلئة — وإلا بدأ البرنامج فارغًا وبيانات
            // القديمة موجودة بجانبه.
            bool newIsEmptyPlaceholder = newExists
                && new FileInfo(newPath).Length == 0
                && !(File.Exists(newPath + "-wal")
                     && new FileInfo(newPath + "-wal").Length > 0);

            if (newExists && !newIsEmptyPlaceholder && (old1Exists || old2Exists))
            {
                // حالة: الاتنين - تحذير واستخدم الجديد
                LogWarning("Both old and new databases exist. Using new database path. Old data at: " + (old1Exists ? oldPath1 : oldPath2));
            }
            else if (newExists && !newIsEmptyPlaceholder)
            {
                // حالة: جديد فقط - استخدم الجديد ولا تلمس القديمة
                return newPath;
            }
            else if (old1Exists || old2Exists)
            {
                // حالة: قديم فقط (أو جديد فارغ نائب) - ترحيل كامل
                // بالقاعدة وWAL/SHM مع تحقق بصمة. أي فشل يوقف صراحة
                // برسالة عربية: الرجوع للمسار الجديد غير الموجود كان
                // يجعل Migrate ينشئ قاعدة فارغة تبدو كأن البيانات ضاعت.
                string sourcePath = old1Exists ? oldPath1 : oldPath2;
                MigrateLegacyDatabaseFile(sourcePath, newPath);
                // النسخة القديمة تُبقى للسلامة
            }
            // حالة: لا شيء - لا إنشاء قاعدة فاضية هنا؛ أول تشغيل يحسم

            return newPath;
        }


        /// <summary>
        /// تحويل عقود النظام القديم (NewContracts) إلى عقود النظام الحالي
        /// (ProfessionalLicenseContracts / ProfessionalSupervisionContracts)
        /// دون فقد أي بيانات عند الترقية من قاعدة قديمة:
        /// - عقد رقمه موجود أصلًا لكنه غير مطابق (عميل/مهندس/تاريخ/أتعاب
        ///   مختلفة) لا يُحذف ولا يُدمج: يُحوَّل برقم مميز «(قديم #المعرف)»
        ///   فيبقى ظاهرًا للمراجعة. الحذف بلا تحويل لمطابق تام فقط
        ///   (نفس الرقم والعميل والمهندس والتاريخ والأتعاب، وبلا تفاصيل
        ///   فرعية أو دفعات مرتبطة).
        /// - تفاصيل العقد الفرعي القديم (نوع الأتعاب وقيمتها ووصفها ونص
        ///   العقد الكامل وبنود الإشراف، أو نوع الترخيص والأوراق المستلمة
        ///   وبنود الاتفاق) وإجمالياته تُحفظ حرفيًا في ملاحظات العقد
        ///   الجديد مع وسم [legacy-contract:#المعرف] يمنع إعادة التحويل.
        /// - إن ارتبطت بالعقد القديم دفعات (ContractPayments أو
        ///   SupplierPayments) يبقى الصف القديم أرشيفًا لها ولا يُحذف،
        ///   لأن حذف NewContract كان يتسلسل (Cascade) فيمحو الدفعات
        ///   وبنود الإشراف ونص العقد معه.
        /// - نوع عقد غير معروف (ليس ترخيصًا ولا إشرافًا) يُترك كما هو
        ///   دون تحويل أو حذف — لا اختراع لمعناه.
        /// الأتعاب: TotalFees إن وُجدت وإلا GrandTotal. لا تُنشأ أي
        /// حركات خزينة أو دفعات. بعد التحويل يعمل تنظيف المكررات
        /// المطابقة غير المرتبطة من تحويلات سابقة.
        /// </summary>
        public static void ConvertLegacyContracts(AppDbContext context)
        {
            var legacy = context.NewContracts.OrderBy(c => c.ID).ToList();

            var existingLicense = context.ProfessionalLicenseContracts.ToList();
            var existingSupervision =
                context.ProfessionalSupervisionContracts.ToList();
            var supervisionChildren = context.SupervisionContracts.ToList()
                .GroupBy(c => c.ContractId)
                .ToDictionary(g => g.Key, g => g.First());
            var licenseChildren = context.LandLicenseContracts.ToList()
                .GroupBy(c => c.ContractId)
                .ToDictionary(g => g.Key, g => g.First());
            var itemsBySupervision = context.SupervisionItems
                .OrderBy(i => i.Order).ThenBy(i => i.ID).ToList()
                .GroupBy(i => i.SupervisionContractId)
                .ToDictionary(g => g.Key, g => g.ToList());
            // دفعات مرتبطة بالعقد القديم: حذف الصف القديم يمحوها
            // بتسلسل FK، فهي وحدها ما يُبقي الصف أرشيفًا بعد التحويل.
            var paymentContractIds = new System.Collections.Generic.HashSet<int>(
                context.ContractPayments.Select(p => p.ContractId).ToList());
            var supplierPaymentContractIds =
                new System.Collections.Generic.HashSet<int>(
                    context.SupplierPayments
                        .Where(p => p.ContractId != null)
                        .Select(p => p.ContractId!.Value).ToList());

            static string Normalize(string? number) =>
                (number ?? string.Empty).Trim();
            static bool SameNumber(string? a, string? b) =>
                string.Equals(Normalize(a), Normalize(b),
                    StringComparison.OrdinalIgnoreCase);

            bool changed = false;

            foreach (var old in legacy)
            {
                if (old.ContractType != ContractType.LandLicenseContract
                    && old.ContractType != ContractType.SupervisionContract)
                {
                    tritriple.Services.LoggingService.LogInfo(
                        "LegacyContractConversion",
                        $"تُرك العقد القديم #{old.ID} (رقمه {old.ContractNumber}) " +
                        $"دون تحويل أو حذف: نوعه {(int)old.ContractType} غير معروف " +
                        "(ليس ترخيصًا ولا إشرافًا) ويحتاج مراجعة يدوية.");
                    continue;
                }

                var number = string.IsNullOrWhiteSpace(old.ContractNumber)
                    ? $"LEGACY-{old.ID}"
                    : old.ContractNumber.Trim();
                var fees = old.TotalFees > 0 ? old.TotalFees : old.GrandTotal;
                var tag = $"[legacy-contract:#{old.ID}]";
                bool hasFinancialLinks =
                    paymentContractIds.Contains(old.ID)
                    || supplierPaymentContractIds.Contains(old.ID);

                // ملحق حرفي بكل ما لا مكان له في العقد الجديد.
                var appendix = new System.Text.StringBuilder();
                if (old.TotalCost > 0
                    || (old.GrandTotal > 0 && old.GrandTotal != fees))
                    appendix.AppendLine(
                        $"إجماليات العقد القديم: التكلفة {old.TotalCost:N2}، " +
                        $"الأتعاب {old.TotalFees:N2}، الإجمالي {old.GrandTotal:N2}.");
                supervisionChildren.TryGetValue(old.ID, out var supChild);
                licenseChildren.TryGetValue(old.ID, out var licChild);
                if (old.ContractType == ContractType.SupervisionContract
                    && supChild != null)
                {
                    appendix.AppendLine(
                        $"عقد الإشراف القديم #{supChild.ID}: عميل #{supChild.ClientId}، " +
                        $"مهندس #{supChild.EngineerId}، تاريخ {supChild.ContractDate:yyyy-MM-dd}، " +
                        $"نوع الأتعاب «{supChild.FeeType}»، قيمتها {supChild.FeeAmount:N2}.");
                    if (!string.IsNullOrWhiteSpace(supChild.FeeDescription))
                        appendix.AppendLine(
                            "وصف الأتعاب القديم: " + supChild.FeeDescription);
                    if (itemsBySupervision.TryGetValue(
                            supChild.ID, out var items))
                        foreach (var item in items)
                            appendix.AppendLine(
                                $"بند إشراف قديم ({item.Order}): {item.ItemName} — " +
                                $"تكلفة متوقعة {item.ExpectedCost:N2}، نوع {item.FeeType}، " +
                                $"ثابت {item.FixedFeeAmount:N2}، نسبة {item.FeePercentage}، " +
                                $"محسوب {item.CalculatedFee:N2}.");
                    if (!string.IsNullOrWhiteSpace(supChild.FullContractText))
                        appendix.AppendLine(
                            "نص العقد القديم الكامل:\n" + supChild.FullContractText);
                }
                if (old.ContractType == ContractType.LandLicenseContract
                    && licChild != null)
                {
                    appendix.AppendLine(
                        $"عقد الترخيص القديم #{licChild.ID}: عميل #{licChild.ClientId}، " +
                        $"مهندس #{licChild.EngineerId}، تاريخ {licChild.ContractDate:yyyy-MM-dd}، " +
                        $"النوع «{licChild.LicenseType}»، الرسم {licChild.LicenseFee:N2}.");
                    if (!string.IsNullOrWhiteSpace(licChild.LicenseDescription))
                        appendix.AppendLine(
                            "وصف الترخيص القديم: " + licChild.LicenseDescription);
                    if (!string.IsNullOrWhiteSpace(licChild.ReceivedDocuments))
                        appendix.AppendLine(
                            "الأوراق المستلمة (قديم): " + licChild.ReceivedDocuments);
                    if (!string.IsNullOrWhiteSpace(licChild.AgreementTerms))
                        appendix.AppendLine(
                            "بنود الاتفاق الإضافية (قديم): " + licChild.AgreementTerms);
                }
                bool hasAppendix = appendix.Length > 0;
                var note = (string.IsNullOrWhiteSpace(old.Notes)
                        ? Services.ContractDeduplicationService
                            .LegacyConversionNoteMarker
                        : old.Notes + " (" + Services.ContractDeduplicationService
                            .LegacyConversionNoteMarker + ")")
                    + " " + tag
                    + (hasAppendix ? "\n" + appendix.ToString().TrimEnd() : "");

                if (old.ContractType == ContractType.LandLicenseContract)
                {
                    bool alreadyConverted = existingLicense.Any(
                        c => (c.Notes ?? string.Empty).Contains(tag));
                    bool exactEquivalent = !hasAppendix
                        && existingLicense.Any(c =>
                            SameNumber(c.ContractNumber, number)
                            && c.ClientId == old.ClientId
                            && c.EngineerId == old.EngineerId
                            && c.ContractDate == old.ContractDate
                            && c.TotalFees == fees);
                    if (alreadyConverted || exactEquivalent)
                    {
                        if (!hasFinancialLinks)
                        {
                            context.NewContracts.Remove(old);
                            changed = true;
                        }
                        continue;
                    }

                    string candidate = number;
                    if (existingLicense.Any(
                            c => SameNumber(c.ContractNumber, candidate)))
                        candidate = $"{number} (قديم #{old.ID})";
                    while (existingLicense.Any(
                               c => SameNumber(c.ContractNumber, candidate)))
                        candidate += " (قديم)";

                    var created = new ProfessionalLicenseContract
                    {
                        ContractDate = old.ContractDate,
                        ContractNumber = candidate,
                        ClientId = old.ClientId,
                        EngineerId = old.EngineerId,
                        OfficeAddress = old.OfficeAddress ?? string.Empty,
                        OfficeTaxNumber = old.TaxCardNumber ?? string.Empty,
                        ServiceType = licChild?.LicenseType ?? string.Empty,
                        ServiceDescription =
                            licChild?.LicenseDescription ?? string.Empty,
                        OfficeResponsibilities =
                            licChild?.AgreementTerms ?? string.Empty,
                        TotalFees = fees,
                        StartDate = old.ContractDate,
                        EndDate = old.EndDate,
                        Notes = note,
                        CreatedAt = old.CreatedDate
                    };
                    context.ProfessionalLicenseContracts.Add(created);
                    existingLicense.Add(created);
                }
                else
                {
                    string childFeeType = (supChild?.FeeType ?? string.Empty).Trim();
                    bool isPercentage = childFeeType == "نسبة مئوية";
                    bool isMonthly = childFeeType == "راتب شهري";
                    decimal? totalFees = fees > 0 ? fees
                        : !isPercentage && supChild != null
                            && supChild.FeeAmount > 0
                            ? supChild.FeeAmount
                            : null;

                    bool alreadyConverted = existingSupervision.Any(
                        c => (c.Notes ?? string.Empty).Contains(tag));
                    bool exactEquivalent = !hasAppendix
                        && existingSupervision.Any(c =>
                            SameNumber(c.ContractNumber, number)
                            && c.ClientId == old.ClientId
                            && c.EngineerId == old.EngineerId
                            && c.ContractDate == old.ContractDate
                            && c.TotalFees == totalFees);
                    if (alreadyConverted || exactEquivalent)
                    {
                        if (!hasFinancialLinks)
                        {
                            context.NewContracts.Remove(old);
                            changed = true;
                        }
                        continue;
                    }

                    string candidate = number;
                    if (existingSupervision.Any(
                            c => SameNumber(c.ContractNumber, candidate)))
                        candidate = $"{number} (قديم #{old.ID})";
                    while (existingSupervision.Any(
                               c => SameNumber(c.ContractNumber, candidate)))
                        candidate += " (قديم)";

                    var created = new ProfessionalSupervisionContract
                    {
                        ContractDate = old.ContractDate,
                        ContractNumber = candidate,
                        ClientId = old.ClientId,
                        EngineerId = old.EngineerId,
                        OfficeAddress = old.OfficeAddress ?? string.Empty,
                        OfficeTaxNumber = old.TaxCardNumber ?? string.Empty,
                        FeesType = isPercentage ? "نسبة مئوية"
                            : isMonthly ? "راتب شهري"
                            : totalFees.HasValue ? "مبلغ ثابت" : string.Empty,
                        // قيمة النسبة لا تُفترض إلا في مداها المعقول؛
                        // ما عداها محفوظ حرفيًا في الملحق أعلاه.
                        FeesPercentage = isPercentage && supChild != null
                                && supChild.FeeAmount > 0
                                && supChild.FeeAmount <= 100
                            ? supChild.FeeAmount
                            : 0,
                        TotalFees = totalFees,
                        ContractKind = isPercentage
                            ? Models.SiteManagement.SupervisionContractKind.Percentage
                            : totalFees.HasValue
                                ? Models.SiteManagement.SupervisionContractKind.FixedAmount
                                : Models.SiteManagement.SupervisionContractKind.Unspecified,
                        FeeBasisDescription =
                            supChild?.FeeDescription ?? string.Empty,
                        EndDate = old.EndDate,
                        ContractEndDate = old.EndDate?.ToString("yyyy-MM-dd")
                            ?? string.Empty,
                        Notes = note,
                        CreatedAt = old.CreatedDate
                    };
                    context.ProfessionalSupervisionContracts.Add(created);
                    existingSupervision.Add(created);
                }

                if (hasFinancialLinks)
                {
                    tritriple.Services.LoggingService.LogInfo(
                        "LegacyContractConversion",
                        $"حُوّل العقد القديم {number} (#{old.ID}) وبقي صفه القديم " +
                        "أرشيفًا لدفعاته المرتبطة حتى لا تُمحى بتسلسل الحذف.");
                }
                else
                {
                    context.NewContracts.Remove(old);
                }
                changed = true;
            }

            if (changed)
                context.SaveChanges();

            // تنظيف مكررات تحويلات سابقة (مطابقة تمامًا وغير مرتبطة فقط).
            // فشله لا يلغي التحويل ولا يمنع التشغيل — يُسجَّل ويُعاد في
            // التشغيل التالي (التنظيف عند بدء التشغيل في App أيضًا).
            try
            {
                Services.ContractDeduplicationService.Cleanup(context);
            }
            catch (Exception ex)
            {
                tritriple.Services.LoggingService.LogError(
                    "ContractDeduplication", ex, "فشل تنظيف العقود المكررة بعد تحويل العقود القديمة");
            }
        }


        /// <summary>
        /// ترحيل قاعدة قديمة إلى المسار الجديد مع ملفي WAL/SHM.
        /// تُنسخ الملفات الثلاثة لملفات مؤقتة في مجلد الهدف وتُتحقق
        /// بصمة كل منها، ثم تُنقل WAL/SHM أولًا وملف القاعدة أخيرًا
        /// (نقطة الالتزام: انقطاع قبلها يترك الهدف غائبًا فيُعاد
        /// الترحيل في التشغيل التالي، ولا يبدأ البرنامج بقاعدة بلا
        /// WALها). كان الكود السابق ينسخ WAL/SHM باسم المؤقت
        /// (database.db.tmp-wal) فلا يصلان أبدًا لاسم القاعدة النهائي.
        /// المصدر لا يُمس. أي فشل يرمي رسالة عربية تسمي المسارين.
        /// </summary>
        public static void MigrateLegacyDatabaseFile(string sourcePath, string targetPath)
        {
            try
            {
                if (!File.Exists(sourcePath))
                    throw new FileNotFoundException(
                        "ملف قاعدة البيانات القديم غير موجود: " + sourcePath, sourcePath);
                if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 0)
                    throw new IOException(
                        "ملف قاعدة البيانات الجديد موجود أصلًا ولن يُستبدل: " + targetPath);

                StageVerifyAndCommit(sourcePath, targetPath, replaceTargetDatabase: true);
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                throw new InvalidOperationException(
                    "فشل ترحيل قاعدة البيانات من المسار القديم إلى المسار الجديد، " +
                    "وتوقف البرنامج حتى لا يبدأ بقاعدة فارغة.\n" +
                    "المصدر (لم يُمس): " + sourcePath + "\n" +
                    "الهدف: " + targetPath + "\n" +
                    "السبب: " + ex.Message + "\n" +
                    "أغلق أي نسخة أخرى من البرنامج وتأكد من صلاحيات المجلد ثم أعد التشغيل.",
                    ex);
            }
        }

        /// <summary>
        /// نسخ قاعدة مع WAL/SHM فوق هدف (تغيير مسار صريح من
        /// الإعدادات بعد تأكيد المستخدم): نفس تجهيز/تحقق/التزام
        /// الترحيل، وWAL/SHM بائتان بجانب الهدف يُستبدلان أو
        /// يُحذفان إن لم يكن للمصدر مثلهما حتى لا يقترنا بقاعدة
        /// أخرى. لا يُستخدم والقاعدة مفتوحة للكتابة.
        /// </summary>
        public static void CopyDatabaseWithSidecars(string sourcePath, string targetPath)
        {
            if (!File.Exists(sourcePath))
                throw new FileNotFoundException(
                    "ملف قاعدة البيانات الحالي غير موجود: " + sourcePath, sourcePath);
            StageVerifyAndCommit(sourcePath, targetPath, replaceTargetDatabase: true);
        }

        /// <summary>
        /// نسخ متسق لقاعدة قد تكون مفتوحة في الجلسة الحالية (تغيير
        /// مسار من الإعدادات): لقطة SQLite Backup API تشمل معاملات
        /// WAL في ملف واحد متسق، بدل نسخ ملفات حية قد تتغير أثناء
        /// النسخ. تُجهَّز اللقطة مؤقتًا في مجلد الهدف وتُفحص سلامتها،
        /// ثم تُحذف WAL/SHM بائتة بجانب الهدف ويُنقل الملف أخيرًا.
        /// </summary>
        public static void CopyDatabaseConsistent(string sourcePath, string targetPath)
        {
            if (!File.Exists(sourcePath))
                throw new FileNotFoundException(
                    "ملف قاعدة البيانات الحالي غير موجود: " + sourcePath, sourcePath);

            string fullTarget = Path.GetFullPath(targetPath);
            string? targetDir = Path.GetDirectoryName(fullTarget);
            if (!string.IsNullOrEmpty(targetDir))
                Directory.CreateDirectory(targetDir);
            string staged = fullTarget + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var source = new Microsoft.Data.Sqlite.SqliteConnection(
                           SqliteConnectionStrings.ReadWriteNoPooling(sourcePath)))
                using (var backup = new Microsoft.Data.Sqlite.SqliteConnection(
                           SqliteConnectionStrings.ReadWriteNoPooling(staged)))
                {
                    source.Open();
                    backup.Open();
                    source.BackupDatabase(backup);
                }

                using (var check = new Microsoft.Data.Sqlite.SqliteConnection(
                           SqliteConnectionStrings.ReadOnlyNoPooling(staged)))
                {
                    check.Open();
                    using var cmd = check.CreateCommand();
                    cmd.CommandText = "PRAGMA integrity_check;";
                    string? verdict = cmd.ExecuteScalar()?.ToString();
                    if (!string.Equals(verdict, "ok", StringComparison.OrdinalIgnoreCase))
                        throw new IOException(
                            "فحص سلامة النسخة المنسوخة فشل: " + (verdict ?? "بلا نتيجة"));
                }

                foreach (string suffix in new[] { "-wal", "-shm" })
                {
                    if (File.Exists(fullTarget + suffix))
                        File.Delete(fullTarget + suffix);
                }
                File.Move(staged, fullTarget, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(staged)) File.Delete(staged); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"DataMigration staged cleanup: {ex.Message}"); }
                try { if (File.Exists(staged + "-wal")) File.Delete(staged + "-wal"); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"DataMigration staged wal cleanup: {ex.Message}"); }
                try { if (File.Exists(staged + "-shm")) File.Delete(staged + "-shm"); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"DataMigration staged shm cleanup: {ex.Message}"); }
            }
        }

        /// <summary>
        /// مراجعة سند الثانية (5) — حدود موثقة: نسخ خام
        /// للثلاثي (قاعدة+WAL+SHM) ببصمة تحقق لكل ملف،
        /// وشرطه ألا كاتب متزامن على المصدر (ترحيل بدء
        /// تشغيل/تغيير مسار مؤكد)؛ لقاعدة قد تكون مفتوحة
        /// في الجلسة يُستخدم CopyDatabaseConsistent
        /// بواجهة SQLite Backup API بدلًا منه.
        /// </summary>
        private static void StageVerifyAndCommit(
            string sourcePath, string targetPath, bool replaceTargetDatabase)
        {
            string? targetDir = Path.GetDirectoryName(Path.GetFullPath(targetPath));
            if (!string.IsNullOrEmpty(targetDir))
                Directory.CreateDirectory(targetDir);

            string stamp = ".tmp-" + Guid.NewGuid().ToString("N");
            string[] suffixes = { "", "-wal", "-shm" };
            var staged = new System.Collections.Generic.Dictionary<string, string>();
            try
            {
                foreach (string suffix in suffixes)
                {
                    string source = sourcePath + suffix;
                    if (!File.Exists(source))
                        continue;
                    string temp = targetPath + stamp + suffix;
                    File.Copy(source, temp);
                    if (!string.Equals(ComputeFileHash(source), ComputeFileHash(temp),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException(
                            "بصمة الملف المنسوخ لا تطابق المصدر: " + source);
                    }
                    staged[suffix] = temp;
                }

                // WAL/SHM أولًا، والقاعدة أخيرًا (نقطة الالتزام)
                foreach (string suffix in new[] { "-wal", "-shm" })
                {
                    string target = targetPath + suffix;
                    if (staged.TryGetValue(suffix, out string? temp))
                        File.Move(temp, target, overwrite: true);
                    else if (File.Exists(target))
                        File.Delete(target); // بائت من قاعدة سابقة في الهدف
                }
                File.Move(staged[""], targetPath, overwrite: replaceTargetDatabase);
            }
            finally
            {
                foreach (string temp in staged.Values)
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"DataMigration temp cleanup: {ex.Message}"); }
                }
            }
        }

        /// <summary>المسار الافتراضي للقاعدة (LocalAppData\TripleA_UserData\database.db).</summary>
        public static string DefaultDatabasePath => NewPath;

        /// <summary>
        /// هل الإعدادات تضبط مسارًا مخصصًا فعلًا؟ مسار يساوي الافتراضي
        /// ليس مخصصًا ولو كان خيار السماح مفعّلًا — غيابه تثبيت جديد
        /// عادي تتعامل معه شاشة أول تشغيل، لا خطأ مسار مفقود.
        /// </summary>
        public static bool IsCustomDatabasePath(
            bool allowCustom, string? configuredPath, string defaultPath)
        {
            if (!allowCustom || string.IsNullOrWhiteSpace(configuredPath))
                return false;
            try
            {
                return !string.Equals(
                    Path.GetFullPath(configuredPath.Trim()),
                    Path.GetFullPath(defaultPath),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return true; // مسار لا يُحلَّل: مخصص مشكوك فيه، لا افتراضي صامت
            }
        }

        /// <summary>فحص نقي: مسار مخصص مضبوط وملفه غير موجود.</summary>
        public static bool IsMissingCustomDatabasePath(
            bool allowCustom, string? configuredPath, string defaultPath, bool fileExists) =>
            IsCustomDatabasePath(allowCustom, configuredPath, defaultPath) && !fileExists;

        /// <summary>رسالة عربية صريحة لمسار قاعدة مخصص مفقود.</summary>
        public static string BuildMissingCustomDatabaseMessage(string customPath) =>
            "مسار قاعدة البيانات المخصص المضبوط في الإعدادات غير موجود:\n" +
            customPath + "\n\n" +
            "لم يُنشئ البرنامج قاعدة فارغة ولم يستخدم مسارًا آخر، حتى لا تظهر بياناتك كأنها ضاعت.\n" +
            "أعد توصيل القرص أو أعد ملف القاعدة إلى مكانه ثم شغّل البرنامج، " +
            "أو استعد نسخة احتياطية إلى هذا المسار. إن كان النقل مقصودًا فحدّث المسار من الإعدادات بعد استعادة الملف.";

        /// <summary>رسالة عربية صريحة لتعذر قراءة الإعدادات (لا افتراضي صامت).</summary>
        public static string BuildSettingsAccessMessage(string detail) =>
            "تعذر قراءة إعدادات البرنامج، ورُفض تحديد مسار قاعدة البيانات " +
            "حتى لا يُفتح مسار افتراضي صامت:\n" +
            detail + "\n\n" +
            "قد يكون في الإعدادات مسار قاعدة مخصص، فلا يصح افتراض غيابه " +
            "عند تعذر القراءة. لم تُستخدم إعدادات افتراضية ولم يُفتح أي " +
            "مسار آخر ولم تُنشأ قاعدة فارغة.\n" +
            "تحقق من صلاحيات مجلد الإعدادات، وأن ملفها غير مقفل ببرنامج " +
            "آخر، وأن القرص متصل، ثم أعد التشغيل.";

        /// <summary>رسالة عربية صريحة لخطأ وصول لملف القاعدة المخصص، لا غيابه.</summary>
        public static string BuildInaccessibleCustomDatabaseMessage(
            string customPath, string detail) =>
            "تعذر الوصول إلى ملف قاعدة البيانات في المسار المخصص المضبوط " +
            "في الإعدادات:\n" +
            customPath + "\n\n" +
            "هذا خطأ وصول، لا غياب مؤكد للملف: قد يكون موجودًا لكن بلا " +
            "صلاحية قراءة، أو مقفلًا، أو على قرص أو شبكة غير متاحة. " +
            "لم يُستخدم مسار افتراضي ولم تُنشأ قاعدة فارغة.\n" +
            "تحقق من الصلاحيات وتوصيل القرص وإغلاق ما يقفل الملف، ثم أعد التشغيل.\n" +
            "السبب: " + detail;

        /// <summary>
        /// المسار المخصص المضبوط إن كان ملفه مفقودًا فعلًا الآن،
        /// وإلا null. null تعني حصرًا: لا مسار مخصص مضبوط، أو
        /// ملفه موجود ومقروء. تعذر قراءة الإعدادات يرمي
        /// SettingsAccessException (وتلفها CorruptSettingsException
        /// كما هو)، وخطأ الوصول لملف القاعدة يرمي
        /// InaccessibleCustomDatabaseException — لا يُقرأ أيٌّ
        /// منهما «لا مفقود» فيكمل البرنامج للافتراضي صامتًا.
        /// </summary>
        public static string? GetMissingCustomDatabasePath() =>
            ResolveMissingCustomDatabasePath(
                UnifiedSettingsStore.Load, NewPath,
                ProbeCustomDatabaseFileExists);

        /// <summary>نواة قابلة للاختبار بحقن محمّل الإعدادات ومسبار وجود الملف.</summary>
        internal static string? ResolveMissingCustomDatabasePath(
            Func<AppSettings> loadSettings, string defaultPath,
            Func<string, bool> customFileExists)
        {
            AppSettings settings = LoadSettingsFailClosed(loadSettings);
            if (!IsCustomDatabasePath(
                    settings.AllowCustomDatabasePath,
                    settings.DatabasePath, defaultPath))
                return null; // غياب مسار مخصص: حالة مشروعة، لا خطأ
            string customPath = settings.DatabasePath.Trim();
            return customFileExists(customPath) ? null : customPath;
        }

        private static string? GetCustomDatabasePath() =>
            ResolveCustomDatabasePath(UnifiedSettingsStore.Load);

        /// <summary>
        /// المسار المخصص المضبوط أو null إن لم يُضبط. تعذر قراءة
        /// الإعدادات يرمي ولا يرجع null، فلا يسقط GetDatabasePath
        /// للمسار الافتراضي وهو لا يعرف المضبوط أصلًا.
        /// </summary>
        internal static string? ResolveCustomDatabasePath(
            Func<AppSettings> loadSettings)
        {
            // من مصدر الإعدادات الموحد (يُرحّل الملف القديم عند الحاجة)
            AppSettings settings = LoadSettingsFailClosed(loadSettings);
            if (settings.AllowCustomDatabasePath
                && !string.IsNullOrWhiteSpace(settings.DatabasePath))
                // نفس القصّ الذي يطبقه DatabaseLocationService
                // .EffectivePath، حتى لا يفتح البرنامج ملفًا
                // بمسافات زائدة بينما فحص «المفقود» ينظر لغيره
                return settings.DatabasePath.Trim();
            return null;
        }

        /// <summary>
        /// تحميل إعدادات فشل-مغلق: غياب ملف الإعدادات أو غياب
        /// المسار المخصص يعالجه UnifiedSettingsStore نفسه
        /// ويرجع قيمًا، فأي استثناء وصول/إدخال-إخراج منه يعني
        /// إعدادات موجودة تعذّرت قراءتها — يُغلَّف برسالة عربية
        /// ويُرمى، ولا يُبتلع كأنه «لا مسار مخصص». التلف يمر
        /// بنوعه ورسالته كما هو، وباقي الاستثناءات غير المتوقعة
        /// تمر كما هي أيضًا: المهم ألا يتحول أيٌّ منها لافتراضي.
        /// </summary>
        private static AppSettings LoadSettingsFailClosed(
            Func<AppSettings> loadSettings)
        {
            try
            {
                return loadSettings();
            }
            catch (CorruptSettingsException)
            {
                throw; // تلف الإعدادات يوقف صراحة ولا يُقرأ كغياب مسار مخصص
            }
            catch (Exception ex) when (
                ex is IOException
                || ex is UnauthorizedAccessException
                || ex is System.Security.SecurityException
                || ex is NotSupportedException
                || ex is ArgumentException)
            {
                throw new SettingsAccessException(ex);
            }
        }

        /// <summary>
        /// وجود ملف القاعدة المخصص بمسبار فتح قراءة لحظي يميّز
        /// الغياب المؤكد (ملف/مجلد غير موجود: false) عن خطأ
        /// الوصول (صلاحية/قفل/مسار غير صالح: استثناء عربي) —
        /// File.Exists يبتلع الاثنين ويرجع false لهما معًا.
        /// الفتح بمشاركة قراءة/كتابة/حذف فلا يزاحم اتصال SQLite
        /// القائم، ويُغلق فورًا دون قراءة أي بايت.
        /// </summary>
        internal static bool ProbeCustomDatabaseFileExists(string path) =>
            ProbeCustomDatabaseFileExists(path, p => new FileStream(
                p, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete));

        /// <summary>نواة المسبار قابلة للاختبار بحقن فاتح الملف.</summary>
        internal static bool ProbeCustomDatabaseFileExists(
            string path, Func<string, Stream> openRead)
        {
            try
            {
                using Stream stream = openRead(path);
                return true;
            }
            catch (Exception ex) when (
                ex is FileNotFoundException
                || ex is DirectoryNotFoundException)
            {
                return false; // غياب مؤكد: رسالة «المفقود» هي الصحيحة
            }
            catch (Exception ex) when (
                ex is IOException
                || ex is UnauthorizedAccessException
                || ex is System.Security.SecurityException
                || ex is NotSupportedException
                || ex is ArgumentException)
            {
                throw new InaccessibleCustomDatabaseException(path, ex);
            }
        }

        /// <summary>
        /// هل المكان الفعلي للمسار داخل المكان الفعلي للجذر
        /// (لا يساويه)؟ تُحل روابط junction/symlink في كل
        /// مقطع موجود من الطرفين قبل المقارنة، فلا يتسلل
        /// مسار شكله خارج الجذر وفعله داخله. خطأ التحليل
        /// هنا «ليس داخلًا» لأن مستهلكه إبقاء مسارات التجربة
        /// داخل جذرها: غير المثبت داخلًا يُستبدل بالافتراضي،
        /// وهو الفشل المغلق لذاك الاستعمال. حارس الرفض هو
        /// IsPathInsideOrEqual، لا هذا.
        /// </summary>
        internal static bool IsPathInside(string path, string root)
        {
            try
            {
                return IsInsideResolved(
                    ResolveActualPath(path), ResolveActualPath(root));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// حارس رفض: هل المكان الفعلي للمسار داخل الجذر أو
        /// يساويه؟ فشل مغلق: أي خطأ في تحليل المسار أو حل
        /// رابط فيه يُحسب «داخلًا» فيُرفض، لأن العكس كان
        /// يسمح للتجريبي بفتح قاعدة المكتب الحقيقية عبر
        /// junction أو مسار لا يُحلَّل. للرفض فقط، لا
        /// لإبقاء مسار أو اعتماده.
        /// </summary>
        internal static bool IsPathInsideOrEqual(string path, string root)
        {
            try
            {
                string full = ResolveActualPath(path);
                string fullRoot = ResolveActualPath(root);
                return string.Equals(full, fullRoot,
                        StringComparison.OrdinalIgnoreCase)
                    || IsInsideResolved(full, fullRoot);
            }
            catch
            {
                return true; // لا إثبات أنه خارج الجذر: يُرفض
            }
        }

        /// <summary>
        /// هل المساران مكان فعلي واحد بعد حل روابط
        /// junction/symlink في كل مقطع موجود منهما؟ مقارنة
        /// معجمية وحدها كانت تعتبر رابطًا إلى مجلد شركة
        /// مجلدًا آخر مستقلًا. أي خطأ في الحل يعني «ليسا
        /// متطابقين» — مستهلكه حارس يرفض عند عدم التطابق،
        /// فهو الاتجاه المغلق لذاك الاستعمال.
        /// </summary>
        internal static bool PathsEqualActual(string first, string second)
        {
            try
            {
                return string.Equals(
                    ResolveActualPath(first),
                    ResolveActualPath(second),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsInsideResolved(string full, string fullRoot)
        {
            string prefix = fullRoot.EndsWith(
                    Path.DirectorySeparatorChar.ToString(),
                    StringComparison.Ordinal)
                ? fullRoot
                : fullRoot + Path.DirectorySeparatorChar;
            return full.StartsWith(prefix,
                StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// المكان الفعلي لمسار، للمقارنة فقط لا للفتح: يمشي
        /// مقطعًا مقطعًا ويحل كل junction/symlink موجود إلى
        /// هدفه النهائي (ولو كان الهدف معلقًا غير موجود)،
        /// والصعود «..» من المكان الفعلي بعد الحل لا حذف
        /// معجمي قبله — فرابط\..\قاعدة قد تكون داخل الجذر
        /// الحقيقي ولو بدت خارجه شكلًا. الذيل غير الموجود
        /// بعد يُلصق كما هو، إذ لا روابط تحت غير موجود.
        /// على ويندوز يُختم بأقرب سلف موجود عبر
        /// GetFinalPathNameByHandle بصيغة GUID للوحدة،
        /// فينكشف SUBST والاسم القصير 8.3 ونقطة التحميل
        /// التي لا تظهر رابطًا في مقطع. أي تعذر يرمي،
        /// والمستهلك يقرر اتجاه الفشل المغلق.
        /// </summary>
        internal static string ResolveActualPath(string path) =>
            ResolveActualPath(path, depth: 0);

        private static string ResolveActualPath(string path, int depth)
        {
            if (depth > 40)
                throw new IOException(
                    "روابط مسار متداخلة أكثر من اللازم: " + path);
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("مسار فارغ", nameof(path));

            string trimmed = path.Trim();
            // بادئة الطول الممتد لا تغيّر المكان الفعلي
            if (trimmed.StartsWith(@"\\?\UNC\",
                    StringComparison.OrdinalIgnoreCase))
                trimmed = @"\\" + trimmed.Substring(8);
            else if (trimmed.StartsWith(@"\\?\",
                    StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(4);
            else if (trimmed.StartsWith(@"\\.\",
                    StringComparison.OrdinalIgnoreCase))
                throw new IOException(
                    "مسار جهاز لا يُقبل مكانًا لقاعدة: " + path);

            if (!Path.IsPathFullyQualified(trimmed))
                trimmed = Path.GetFullPath(trimmed);

            string root = Path.GetPathRoot(trimmed) ?? string.Empty;
            string rootTrimmed = root.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            string current = root;
            foreach (string rawSegment in trimmed.Substring(root.Length)
                .Split(new[]
                    {
                        Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar
                    },
                    StringSplitOptions.RemoveEmptyEntries))
            {
                if (rawSegment == ".")
                    continue;
                if (rawSegment == "..")
                {
                    // لا صعود فوق جذر نظام الملفات/المشاركة
                    if (string.Equals(
                            current.TrimEnd(
                                Path.DirectorySeparatorChar,
                                Path.AltDirectorySeparatorChar),
                            rootTrimmed,
                            StringComparison.OrdinalIgnoreCase))
                        continue;
                    string? parent = Path.GetDirectoryName(
                        current.TrimEnd(
                            Path.DirectorySeparatorChar,
                            Path.AltDirectorySeparatorChar));
                    if (!string.IsNullOrEmpty(parent))
                        current = parent;
                    continue;
                }

                string segment = rawSegment;
                foreach (char c in segment)
                    if (c < 32)
                        throw new IOException(
                            "مقطع مسار فيه حرف تحكم: " + path);
                if (OperatingSystem.IsWindows())
                {
                    if (segment.IndexOfAny(
                            new[] { '<', '>', '"', ':', '|', '?', '*' }) >= 0)
                        throw new IOException(
                            "مقطع مسار غير صالح على ويندوز: " + path);
                    // ويندوز يتجاهل النقط والمسافات آخر المقطع:
                    // «TripleA_UserData.» هو الجذر نفسه فعليًا
                    segment = segment.TrimEnd('.', ' ');
                    if (segment.Length == 0)
                        throw new IOException(
                            "مقطع مسار غير صالح: " + path);
                }

                string candidate = Path.Combine(current, segment);
                FileSystemInfo? link = GetLinkInfo(candidate);
                if (link != null)
                {
                    FileSystemInfo? target =
                        link.ResolveLinkTarget(returnFinalTarget: true);
                    if (target == null)
                        throw new IOException(
                            "رابط مسار لا يُحل إلى هدف: " + candidate);
                    // هدف الرابط نفسه قد يمر بروابط في أسلافه
                    current = ResolveActualPath(target.FullName, depth + 1);
                }
                else
                {
                    current = candidate;
                }
            }

            string resolved = current.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            if (resolved.Length == 0)
                resolved = root; // جذر نظام الملفات نفسه
            else if (resolved.EndsWith(":", StringComparison.Ordinal))
                resolved += Path.DirectorySeparatorChar; // C: وحدها نسبية

            return OperatingSystem.IsWindows()
                ? CanonicalizeExistingAncestor(resolved)
                : resolved;
        }

        private static FileSystemInfo? GetLinkInfo(string candidate)
        {
            // LinkTarget يُقرأ من الرابط نفسه ولو كان هدفه
            // مفقودًا، بخلاف GetAttributes الذي يتبع الرابط
            // فيرمي عند الهدف المعلق فيبدو المقطع غير موجود
            // ويمر التجاوز. خطأ الوصول يرمي فيفشل الحارس مغلقًا.
            var directory = new DirectoryInfo(candidate);
            if (directory.LinkTarget != null)
                return directory;
            var file = new FileInfo(candidate);
            if (file.LinkTarget != null)
                return file;
            return null;
        }

        /// <summary>
        /// ويندوز: الاسم الفعلي النهائي لأقرب سلف موجود،
        /// والذيل غير الموجود يُلصق بعده كما هو. لا سلف
        /// موجود (قرص منفصل) أو فشل فتح سلف موجود يرمي:
        /// لا إثبات للمكان الفعلي فلا اعتماد.
        /// </summary>
        private static string CanonicalizeExistingAncestor(string resolved)
        {
            string existing = resolved;
            string tail = string.Empty;
            while (!File.Exists(existing) && !Directory.Exists(existing))
            {
                string? parent = Path.GetDirectoryName(existing);
                if (string.IsNullOrEmpty(parent)
                    || string.Equals(parent, existing,
                        StringComparison.OrdinalIgnoreCase))
                    throw new IOException(
                        "لا سلف موجود لمسار: " + resolved);
                tail = Path.Combine(Path.GetFileName(existing), tail);
                existing = parent;
            }
            string final = GetFinalPath(existing);
            return tail.Length == 0
                ? final
                : Path.Combine(final, tail);
        }

        private static string GetFinalPath(string existing)
        {
            // فتح بلا صلاحية وصول وبمشاركة كاملة: معرفة
            // المكان فقط، لا قراءة ولا كتابة ولا قفل.
            // بادئة الطول الممتد حتى لا يفشل فتح مسار مشروع
            // أطول من 260 حرفًا فيُرفض خطأً كأنه غير مثبت
            string openPath = existing.StartsWith(@"\\?\",
                    StringComparison.OrdinalIgnoreCase)
                ? existing
                : existing.StartsWith(@"\\",
                        StringComparison.Ordinal)
                    ? @"\\?\UNC\" + existing.Substring(2)
                    : @"\\?\" + existing;
            using Microsoft.Win32.SafeHandles.SafeFileHandle handle =
                CreateFileW(openPath, 0,
                    0x00000007, // FILE_SHARE_READ|WRITE|DELETE
                    IntPtr.Zero,
                    3, // OPEN_EXISTING
                    0x02000000, // FILE_FLAG_BACKUP_SEMANTICS: للمجلدات
                    IntPtr.Zero);
            if (handle.IsInvalid)
                throw new IOException(
                    "تعذر فتح المسار لمعرفة مكانه الفعلي: " + existing,
                    new System.ComponentModel.Win32Exception(
                        System.Runtime.InteropServices.Marshal
                            .GetLastWin32Error()));
            // صيغة GUID للوحدة أولًا: توحّد حرف القرص وSUBST
            // ونقطة التحميل لذات المكان في صيغة واحدة يقارن
            // بها الطرفان، والرجوع لصيغة DOS لما لا GUID له
            string? final = TryGetFinalPath(handle, 1) // VOLUME_NAME_GUID
                ?? TryGetFinalPath(handle, 0); // VOLUME_NAME_DOS
            if (final == null)
                throw new IOException(
                    "تعذر معرفة المكان الفعلي للمسار: " + existing,
                    new System.ComponentModel.Win32Exception(
                        System.Runtime.InteropServices.Marshal
                            .GetLastWin32Error()));
            if (final.StartsWith(@"\\?\UNC\",
                    StringComparison.OrdinalIgnoreCase))
                final = @"\\" + final.Substring(8);
            else if (final.StartsWith(@"\\?\",
                    StringComparison.OrdinalIgnoreCase)
                && !final.StartsWith(@"\\?\Volume{",
                    StringComparison.OrdinalIgnoreCase))
                final = final.Substring(4);
            final = final.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            if (final.Length == 0)
                throw new IOException(
                    "مكان فعلي فارغ للمسار: " + existing);
            if (final.EndsWith(":", StringComparison.Ordinal))
                final += Path.DirectorySeparatorChar;
            return final;
        }

        private static string? TryGetFinalPath(
            Microsoft.Win32.SafeHandles.SafeFileHandle handle, uint flags)
        {
            var buffer = new System.Text.StringBuilder(1024);
            uint length = GetFinalPathNameByHandleW(
                handle, buffer, (uint)buffer.Capacity, flags);
            if (length > buffer.Capacity)
            {
                buffer.Capacity = (int)length;
                length = GetFinalPathNameByHandleW(
                    handle, buffer, (uint)buffer.Capacity, flags);
            }
            return length == 0 || length > buffer.Capacity
                ? null
                : buffer.ToString();
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll",
            CharSet = System.Runtime.InteropServices.CharSet.Unicode,
            SetLastError = true)]
        private static extern Microsoft.Win32.SafeHandles.SafeFileHandle
            CreateFileW(string fileName, uint desiredAccess,
                uint shareMode, IntPtr securityAttributes,
                uint creationDisposition, uint flagsAndAttributes,
                IntPtr templateFile);

        [System.Runtime.InteropServices.DllImport("kernel32.dll",
            CharSet = System.Runtime.InteropServices.CharSet.Unicode,
            SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(
            Microsoft.Win32.SafeHandles.SafeFileHandle file,
            System.Text.StringBuilder filePath, uint filePathLength,
            uint flags);

        /// <summary>
        /// هل المكان الفعلي للمسار داخل جذر بيانات المكتب
        /// الحقيقي أو أحد مجلدي قاعدته القديمين، ولو عبر
        /// junction/symlink؟ قابل للاختبار بجذور بديلة.
        /// </summary>
        internal static bool IsRealOfficeDatabasePath(
            string path, params string[] realRoots)
        {
            foreach (string root in realRoots)
                if (!string.IsNullOrWhiteSpace(root)
                    && IsPathInsideOrEqual(path, root))
                    return true;
            return false;
        }

        /// <summary>نفس الفحص بجذور المكتب الحقيقية على هذا الجهاز.</summary>
        internal static bool IsRealOfficeDatabasePath(string path) =>
            IsRealOfficeDatabasePath(path,
                AppProfile.RealLocalRoot,
                Path.GetDirectoryName(OldPath1) ?? OldPath1,
                Path.GetDirectoryName(OldPath2) ?? OldPath2);

        private static string ComputeFileHash(string path)
        {
            using var sha256 = SHA256.Create();
            using var stream = File.OpenRead(path);
            byte[] hash = sha256.ComputeHash(stream);
            return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }

        private static void LogWarning(string message)
        {
            System.Diagnostics.Debug.WriteLine("WARNING: " + message);
        }
    }
}
