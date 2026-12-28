// بناء مستند العقد المهني (Word/PDF).
// نُقل حرفيًا من ملف الشاشة إلى خدمة — بلا تغيير سلوك.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// المصدر النصي الواحد للعقود الاحترافية (إشراف/تراخيص): يبني قائمة
    /// فقرات واحدة من نموذج العقد، وتستهلكها المُخرِجات الثلاثة بنفس النص
    /// حرفيًا — المعاينة/الطباعة (FlowDocument RTL A4)، وWord
    /// (OpenXmlWordService، DocumentFormat.OpenXml MIT)، وPDF
    /// (ITextPdfBuilder، iTextSharp LGPL) — فلا نسخ نصوص متوازية.
    ///
    /// قرار الاكتمال (مرحلة 4): الحقول الجوهرية (الطرفان، موضوع العقد،
    /// نطاق/خدمات، الأتعاب، رقم/تاريخ العقد) إلزامية — نقصها يمنع أي
    /// إخراج برسالة تسميها، ولا يصل «بدون اسم» ولا ديباجة بتاريخ فارغ
    /// لأي مخرَج؛ الديباجة تحمل يوم وتاريخ العقد الفعليين. الحقول
    /// الاختيارية الفارغة تُحذف سطورها/مقاطعها من المستند بدل طباعتها
    /// فراغات صامتة أو «غير محدد». خطوط التوقيع/تاريخ التوقيع تبقى
    /// منقطة عمدًا لأنها تُملأ يدويًا عند التوقيع.
    ///
    /// الأرقام/التواريخ/الأكواد اللاتينية داخل النص العربي تُحاط بعلامة
    /// LRM (U+200E) في المصدر نفسه — كما يفعل ITextPdfBuilder.FixBidi
    /// داخل PDF — فتثبت باتجاه LTR في Word والطباعة أيضًا، ويبقى النص
    /// واحدًا في كل الصيغ (إحاطة PDF الإضافية حولها غير مؤذية بصريًا).
    /// </summary>
    internal static partial class ProfessionalContractDocumentBuilder
    {
        private const string DividerText =
            "════════════════════════════════════════════════════════════════";
        private const string SignatureLine = "........................";

        // ===================== حارس الحقول الإلزامية =====================

        public static IReadOnlyList<string> MissingSupervisionFields(ProfessionalSupervisionContract contract)
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(contract.ContractNumber)) missing.Add("رقم العقد");
            if (contract.ContractDate == default) missing.Add("تاريخ العقد");
            if (string.IsNullOrWhiteSpace(contract.Client?.OwnerName)) missing.Add("اسم المالك");
            if (string.IsNullOrWhiteSpace(contract.Engineer?.Name)) missing.Add("اسم المهندس");
            if (string.IsNullOrWhiteSpace(contract.PlotLocation)) missing.Add("موقع العقار");
            if (!HasSupervisionScope(contract)) missing.Add("نطاق الإشراف (بند واحد على الأقل)");
            if (contract.FeesType == "نسبة مئوية")
            {
                if (contract.FeesPercentage <= 0) missing.Add("نسبة الأتعاب");
                if (string.IsNullOrWhiteSpace(contract.FeeBasisDescription))
                    missing.Add("أساس احتساب نسبة الأتعاب");
            }
            else if (contract.TotalFees is null or <= 0)
            {
                missing.Add("إجمالي الأتعاب");
            }
            return missing;
        }

        public static IReadOnlyList<string> MissingLicenseFields(ProfessionalLicenseContract contract)
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(contract.ContractNumber)) missing.Add("رقم العقد");
            if (contract.ContractDate == default) missing.Add("تاريخ العقد");
            if (string.IsNullOrWhiteSpace(contract.Client?.OwnerName)) missing.Add("اسم العميل");
            if (string.IsNullOrWhiteSpace(contract.OfficeName)) missing.Add("اسم المكتب الهندسي");
            if (string.IsNullOrWhiteSpace(contract.Engineer?.Name)) missing.Add("اسم المهندس المسؤول");
            if (string.IsNullOrWhiteSpace(contract.PlotLocation)) missing.Add("موقع العقار");
            if (!HasLicenseServices(contract)) missing.Add("الخدمات المطلوبة (خدمة واحدة على الأقل)");
            if (contract.TotalFees <= 0) missing.Add("إجمالي الأتعاب");
            return missing;
        }

        private static bool HasSupervisionScope(ProfessionalSupervisionContract c) =>
            c.ScopeConcreteWorks || c.ScopeMasonryWorks || c.ScopePlasterWorks ||
            c.ScopeInsulationWorks || c.ScopeFlooringWorks || c.ScopePaintingWorks ||
            c.ScopeFinishingWorks || c.ScopePlumbingWorks || c.ScopeElectricalWorks ||
            !string.IsNullOrWhiteSpace(c.ScopeOtherWork);

        private static bool HasLicenseServices(ProfessionalLicenseContract c) =>
            c.ServiceBuildingLicense || c.ServiceDrawings || c.ServiceModifyDrawings ||
            c.ServiceArchitecturalDesign || c.ServiceStructuralDesign || c.ServiceEMDesign ||
            c.ServiceReconciliation || c.ServiceElectricityMeter || c.ServiceWaterMeter ||
            c.ServiceSupervisionCertificate || c.ServiceOperationLicense ||
            c.ServiceInsuranceCoverage || c.ServiceCivilProtection ||
            !string.IsNullOrWhiteSpace(c.OtherService);

        // ===================== بناء عقد الإشراف =====================

        public static IReadOnlyList<ContractParagraph> BuildSupervision(
            ProfessionalSupervisionContract contract,
            IReadOnlyList<SupervisionFeeItem>? feeItems = null)
        {
            var p = new List<ContractParagraph>();
            void Add(string text, ContractParagraphKind kind = ContractParagraphKind.Body)
                => p.Add(new ContractParagraph(text, kind));

            Add("عقد إشراف هندسي على تنفيذ أعمال محددة", ContractParagraphKind.Title);
            Add(ContractInfoLine(contract.ContractNumber, contract.ContractDate),
                ContractParagraphKind.Centered);
            Add(Preamble(contract.ContractDate));
            Add(PartyLine("أولاً: السيد/", contract.Client?.OwnerName,
                ("رقم قومي", Ltr(contract.Client?.IDCardNumber)),
                ("العنوان", contract.Client?.Address),
                "ويشار إليه بالمالك."));
            Add(PartyLine("ثانياً: المهندس/", contract.Engineer?.Name,
                ("رقم القيد", Ltr(contract.EngineerLicenseNumber)),
                ("العنوان", contract.Engineer?.Address),
                "ويشار إليه بالمهندس."));
            AddIfPresent(p, OfficeLine(contract.OfficeName, contract.OfficeAddress,
                contract.OfficePhone, contract.OfficeTaxNumber, contract.OfficeLicenseNumber));
            Add(DividerText, ContractParagraphKind.Divider);

            Add("البند الأول – موضوع العقد", ContractParagraphKind.Heading);
            Add("اتفق الطرفان على قيام الطرف الثاني بأعمال الإشراف الهندسي على تنفيذ الأعمال الخاصة بالعقار الكائن في:");
            Add(PlotLine(contract.PlotLocation, contract.PlotDistrict, contract.PlotNeighborhood,
                contract.PlotNumber, contract.PlotArea, contract.ProjectName));
            AddIfPresent(p, LabeledLine("ترخيص البناء رقم", Ltr(contract.BuildingLicenseNumber)));
            AddIfPresent(p, LabeledLine("نموذج الترخيص", contract.BuildingModel));
            Add("وذلك طبقًا للرسومات والمواصفات المعتمدة، وفي حدود نطاق الأعمال المحدد بهذا العقد.");

            Add("البند الثاني – نطاق الإشراف", ContractParagraphKind.Heading);
            Add("يكون إشراف الطرف الثاني على البنود التي يتم اختيارها فقط من الآتي:");
            foreach (var item in SupervisionScopeItems(contract))
                Add(item, ContractParagraphKind.ListItem);
            Add("ويقر الطرفان بأن مسؤولية الطرف الثاني تقتصر على البنود المؤشر عليها فقط، ولا تمتد إلى أي أعمال أخرى غير محددة بهذا العقد.");

            Add("البند الثالث – التزامات المهندس", ContractParagraphKind.Heading);
            Add(string.IsNullOrWhiteSpace(contract.EngineerObligations)
                ? "يلتزم المهندس بمتابعة الأعمال محل الإشراف ومراجعة تنفيذها طبقًا للرسومات والمواصفات المتفق عليها، وإبداء الملاحظات الفنية اللازمة أثناء مراحل التنفيذ، ومتابعة جودة التنفيذ في حدود الأعمال المشمولة بالعقد، وتنبيه المالك إلى أي مخالفات أو أخطاء تنفيذية جوهرية يتم ملاحظتها أثناء الزيارات، ومتابعة الأعمال أثناء الزيارات المتفق عليها، دون أن يُعد ذلك إشرافًا مستمرًا أو تواجدًا دائمًا بموقع العمل."
                : contract.EngineerObligations.Trim());

            Add("البند الرابع – التزامات المالك", ContractParagraphKind.Heading);
            Add(string.IsNullOrWhiteSpace(contract.OwnerObligations)
                ? "يلتزم المالك بتوفير الرسومات والمستندات اللازمة للتنفيذ، والالتزام بتوفير العمالة والمقاولين والخامات اللازمة لتنفيذ الأعمال، وإخطار المهندس بمواعيد الأعمال التي تحتاج إلى مراجعة أو معاينة، وعدم تنفيذ أي أعمال مخالفة للرسومات أو التعليمات الفنية التي تم إبلاغه بها، وسداد أتعاب المهندس في المواعيد المتفق عليها."
                : contract.OwnerObligations.Trim());

            Add("البند الخامس – الزيارات", ContractParagraphKind.Heading);
            Add("تتم زيارات المهندس للموقع حسب مراحل التنفيذ وطبيعة الأعمال، وبما يتناسب مع نطاق الإشراف المتفق عليه.");
            AddIfPresent(p, LabeledSentence("جدول الزيارات المتفق عليه", contract.VisitSchedule));
            Add("ولا يُعتبر المهندس مسؤولًا عن الأعمال التي يتم تنفيذها في غير أوقات الزيارة أو دون إخطار المهندس بها، متى تعذر عليه معاينتها أو مراجعتها.");

            Add("البند السادس – مدة العقد", ContractParagraphKind.Heading);
            Add($"تبدأ مدة هذا العقد من تاريخ {Ltr(FormatDate(contract.ContractDate))}.");
            AddIfPresent(p, LabeledSentence("مدة العقد", contract.ContractDuration));
            var endDate = !string.IsNullOrWhiteSpace(contract.ContractEndDate)
                ? contract.ContractEndDate.Trim()
                : contract.EndDate.HasValue ? FormatDate(contract.EndDate.Value) : null;
            AddIfPresent(p, LabeledSentence("تاريخ الانتهاء", Ltr(endDate)));
            Add("أو حتى الانتهاء من الأعمال محل الإشراف، أيهما أقرب، ما لم يتفق الطرفان كتابةً على خلاف ذلك.");

            Add("البند السابع – الأتعاب", ContractParagraphKind.Heading);
            var activeFeeItems = (feeItems ?? Array.Empty<SupervisionFeeItem>())
                .Where(i => i.IsActive)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                .ToList();
            if (contract.FeesType == "نسبة مئوية" && activeFeeItems.Count > 0)
            {
                // بنود النسبة النشطة بنسبها وأسسها كما اتُّفق عليها:
                // أساس البند الخاص (الفرش: إجمالي الفاتورة) يعلو،
                // وغيره على أساس العقد العام المكتوب
                Add("اتفق الطرفان على أن أتعاب الطرف الثاني عن أعمال الإشراف محل هذا العقد بنسب بنود الأتعاب الآتية:");
                foreach (var item in activeFeeItems)
                {
                    string basis = !string.IsNullOrWhiteSpace(item.BasisNote)
                        ? item.BasisNote.Trim().TrimEnd('.')
                        : $"من {contract.FeeBasisDescription.Trim().TrimEnd('.')}";
                    Add($"- بند «{item.Name.Trim()}»: {Ltr(item.Percentage.ToString("N2", Invariant))}% {basis}.",
                        ContractParagraphKind.ListItem);
                }
            }
            else
            {
                Add(contract.FeesType == "نسبة مئوية"
                    ? $"اتفق الطرفان على أن إجمالي أتعاب الطرف الثاني عن أعمال الإشراف محل هذا العقد بنسبة {Ltr(contract.FeesPercentage.ToString("N2", Invariant))}% من {contract.FeeBasisDescription.Trim()}."
                    : $"اتفق الطرفان على أن إجمالي أتعاب الطرف الثاني عن أعمال الإشراف محل هذا العقد مبلغ وقدره {Ltr((contract.TotalFees ?? 0m).ToString("N2", Invariant))} جنيه مصري ({AmountInWords(contract.TotalFees ?? 0m)}) فقط لا غير.");
            }
            AddIfPresent(p, LabeledSentence("طريقة الدفع", contract.PaymentMethod));
            AddIfPresent(p, LabeledSentence("جدول السداد", contract.PaymentSchedule));
            Add("وأي أعمال إضافية خارج نطاق هذا العقد يتم الاتفاق على أتعابها بشكل مستقل.");

            Add("البند الثامن – الأعمال الإضافية", ContractParagraphKind.Heading);
            Add("أي أعمال أو خدمات إضافية يطلبها المالك وغير واردة ضمن نطاق هذا العقد، بما في ذلك زيادة نطاق الإشراف أو الأعمال الهندسية الإضافية، يتم الاتفاق عليها وأتعابها بشكل مستقل بين الطرفين.");

            Add("البند التاسع – حدود مسؤولية المهندس", ContractParagraphKind.Heading);
            Add("تقتصر مسؤولية الطرف الثاني على الأعمال المحددة في هذا العقد، وفي حدود ما يمكن ملاحظته ومعاينته أثناء زيارات الموقع.");
            Add("ولا يتحمل الطرف الثاني مسؤولية:");
            foreach (var item in new[]
            {
                "- الأعمال التي تم تنفيذها قبل بدء الإشراف.",
                "- الأعمال التي تم تنفيذها دون علمه أو دون إتاحة الفرصة لمعاينتها.",
                "- جودة أو مصدر الخامات التي يقوم المالك أو المقاول بتوفيرها إذا لم تكن تحت سيطرة المهندس.",
                "- أخطاء المقاولين أو العمال الناتجة عن مخالفة التعليمات أو الرسومات بعد إبلاغ المالك بها.",
                "- أي أعمال غير مشمولة صراحةً في نطاق هذا العقد."
            })
                Add(item, ContractParagraphKind.ListItem);

            Add("البند العاشر – إنهاء العقد", ContractParagraphKind.Heading);
            Add("يجوز لأي من الطرفين إنهاء العقد بعد إخطار الطرف الآخر، على أن تتم تسوية المستحقات المالية عن الأعمال التي تم تنفيذها حتى تاريخ الإنهاء.");
            Add("ويحق للمهندس إنهاء الإشراف عند الإصرار على مخالفة الأصول الفنية أو عدم سداد مستحقاته وفق الاتفاق.");

            AddNotes(p, contract.Notes);

            Add("البند الحادي عشر – نسخ العقد", ContractParagraphKind.Heading);
            Add("حرر هذا العقد من نسختين أصليتين، بيد كل طرف نسخة للعمل بموجبها.");
            Add(DividerText, ContractParagraphKind.Divider);

            Add("الطرف الأول – المالك");
            Add($"الاسم: {contract.Client?.OwnerName?.Trim()}");
            Add($"التوقيع: {SignatureLine}");
            Add($"التاريخ: {SignatureLine}");
            Add("الطرف الثاني – المهندس");
            Add($"الاسم: {contract.Engineer?.Name?.Trim()}");
            AddIfPresent(p, LabeledLine("رقم القيد", Ltr(contract.EngineerLicenseNumber)));
            Add($"التوقيع: {SignatureLine}");
            Add($"التاريخ: {SignatureLine}");

            return p;
        }

        private static IEnumerable<string> SupervisionScopeItems(ProfessionalSupervisionContract c)
        {
            if (c.ScopeConcreteWorks) yield return "☑ أعمال الخرسانات";
            if (c.ScopeMasonryWorks) yield return "☑ أعمال المباني";
            if (c.ScopePlasterWorks) yield return "☑ أعمال المحارة";
            if (c.ScopeInsulationWorks) yield return "☑ أعمال العزل";
            if (c.ScopeFlooringWorks) yield return "☑ أعمال الأرضيات";
            if (c.ScopePaintingWorks) yield return "☑ أعمال الدهانات";
            if (c.ScopeFinishingWorks) yield return "☑ أعمال التشطيبات";
            if (c.ScopePlumbingWorks) yield return "☑ أعمال السباكة";
            if (c.ScopeElectricalWorks) yield return "☑ أعمال الكهرباء";
            if (!string.IsNullOrWhiteSpace(c.ScopeOtherWork))
                yield return $"☑ أعمال أخرى: {c.ScopeOtherWork.Trim()}";
        }

        // ===================== بناء عقد التراخيص =====================

        public static IReadOnlyList<ContractParagraph> BuildLicense(ProfessionalLicenseContract contract)
        {
            var p = new List<ContractParagraph>();
            void Add(string text, ContractParagraphKind kind = ContractParagraphKind.Body)
                => p.Add(new ContractParagraph(text, kind));

            Add("عقد تراخيص ورسومات", ContractParagraphKind.Title);
            Add(ContractInfoLine(contract.ContractNumber, contract.ContractDate),
                ContractParagraphKind.Centered);
            Add(Preamble(contract.ContractDate));
            Add(PartyLine("أولاً: السيد/", contract.Client?.OwnerName,
                ("رقم قومي", Ltr(contract.Client?.IDCardNumber)),
                ("العنوان", contract.Client?.Address),
                "ويشار إليه بالعميل."));
            Add(PartyLine("ثانياً: المكتب الهندسي:", contract.OfficeName,
                ("العنوان", contract.OfficeAddress),
                ("هاتف المكتب", Ltr(contract.OfficePhone)),
                "ويشار إليه بالمكتب."));
            AddIfPresent(p, SegmentsLine("المهندس المسؤول", contract.Engineer?.Name,
                ("العنوان", contract.Engineer?.Address),
                ("رقم الهاتف", Ltr(contract.EngineerPhone))));
            AddIfPresent(p, SegmentsLine(null, null,
                ("رقم البطاقة الضريبية", Ltr(contract.EngineerTaxId)),
                ("رقم القيد الهندسي", Ltr(contract.EngineerLicenseNumber)),
                ("رقم البطاقة الضريبية للمكتب", Ltr(contract.OfficeTaxNumber)),
                ("رقم قيد المكتب", Ltr(contract.OfficeLicenseNumber))));
            if (string.IsNullOrWhiteSpace(contract.OfficeAddress) &&
                !string.IsNullOrWhiteSpace(contract.Engineer?.OfficeAddress))
                Add($"عنوان المكتب: {contract.Engineer!.OfficeAddress!.Trim()}.");
            AddIfPresent(p, LabeledSentence("تفاصيل المهندس", contract.EngineerDetails));
            Add(DividerText, ContractParagraphKind.Divider);

            Add("البند الأول – موضوع العقد", ContractParagraphKind.Heading);
            Add("اتفق الطرفان على قيام المكتب الهندسي بأعمال الخدمات التالية للعقار الكائن في:");
            Add(PlotLine(contract.PlotLocation, contract.PlotDistrict, contract.PlotNeighborhood,
                contract.PlotNumber, contract.PlotArea, null));
            AddIfPresent(p, LabeledSentence("نوع الخدمة", contract.ServiceType));

            Add("البند الثاني – الخدمات المطلوبة", ContractParagraphKind.Heading);
            foreach (var item in LicenseServiceItems(contract))
                Add(item, ContractParagraphKind.ListItem);
            AddIfPresent(p, LabeledSentence("وصف الخدمة", contract.ServiceDescription));

            Add("البند الثالث – التزامات المكتب الهندسي", ContractParagraphKind.Heading);
            Add(string.IsNullOrWhiteSpace(contract.OfficeResponsibilities)
                ? "يلتزم المكتب الهندسي بإعداد وتقديم المستندات المطلوبة للحصول على التراخيص، وإعداد الرسومات الهندسية طبقًا للمعايير والاشتراطات، ومراجعة وتعديل الرسومات وفق متطلبات الجهات المختصة، ومتابعة إجراءات استخراج التراخيص، وتقديم الاستشارات الفنية اللازمة للعميل."
                : contract.OfficeResponsibilities.Trim());

            Add("البند الرابع – التزامات العميل", ContractParagraphKind.Heading);
            Add(string.IsNullOrWhiteSpace(contract.ClientResponsibilities)
                ? "يلتزم العميل بتوفير المستندات والمعلومات المطلوبة لإتمام الخدمة، وسداد الأتعاب وفق الجدول المتفق عليه، ومراجعة الرسومات والموافقة عليها في الوقت المناسب، وتقديم المعلومات اللازمة للجهات المختصة، والالتزام بالتعليمات الفنية للمكتب الهندسي."
                : contract.ClientResponsibilities.Trim());

            Add("البند الخامس – مدة العقد", ContractParagraphKind.Heading);
            Add($"تبدأ مدة هذا العقد من تاريخ {Ltr(FormatDate(contract.ContractDate))}.");
            if (contract.EstimatedDurationDays > 0)
                Add($"المدة المتوقعة: {Ltr(contract.EstimatedDurationDays.ToString(Invariant))} يوم.");
            if (contract.StartDate.HasValue)
                Add($"تاريخ البدء: {Ltr(FormatDate(contract.StartDate.Value))}.");
            if (contract.EndDate.HasValue)
                Add($"تاريخ الانتهاء المتوقع: {Ltr(FormatDate(contract.EndDate.Value))}.");
            Add("أو حتى الانتهاء من الخدمات محل هذا العقد، أيهما أقرب، ما لم يتفق الطرفان كتابةً على خلاف ذلك.");

            Add("البند السادس – الأتعاب", ContractParagraphKind.Heading);
            Add($"اتفق الطرفان على أن إجمالي أتعاب المكتب الهندسي عن الخدمات محل هذا العقد مبلغ وقدره {Ltr(contract.TotalFees.ToString("N2", Invariant))} جنيه مصري ({AmountInWords(contract.TotalFees)}) فقط لا غير.");
            AddIfPresent(p, LabeledSentence("طريقة الدفع", contract.PaymentMethod));
            if (contract.HasDownPayment && contract.DownPaymentAmount > 0)
            {
                Add($"الدفعة المقدمة: {Ltr(contract.DownPaymentAmount.ToString("N2", Invariant))} جنيه مصري ({AmountInWords(contract.DownPaymentAmount)}).");
                if (contract.DownPaymentDate.HasValue)
                    Add($"تاريخ الدفعة المقدمة: {Ltr(FormatDate(contract.DownPaymentDate.Value))}.");
            }
            AddIfPresent(p, LabeledSentence("جدول السداد", contract.PaymentSchedule));
            Add("وأي خدمات إضافية خارج نطاق هذا العقد يتم الاتفاق على أتعابها بشكل مستقل.");

            Add("البند السابع – إنهاء العقد", ContractParagraphKind.Heading);
            Add("يجوز لأي من الطرفين إنهاء العقد بعد إخطار الطرف الآخر، على أن تتم تسوية المستحقات المالية عن الخدمات التي تم تنفيذها حتى تاريخ الإنهاء.");
            Add("ويحق للمكتب الهندسي إنهاء الخدمة عند الإصرار على مخالفة الأصول الفنية أو عدم سداد مستحقاته وفق الاتفاق.");

            AddNotes(p, contract.Notes);

            Add("البند الثامن – نسخ العقد", ContractParagraphKind.Heading);
            Add("حرر هذا العقد من نسختين أصليتين، بيد كل طرف نسخة للعمل بموجبها.");
            Add(DividerText, ContractParagraphKind.Divider);

            Add("الطرف الأول – العميل");
            Add($"الاسم: {contract.Client?.OwnerName?.Trim()}");
            Add($"التوقيع: {SignatureLine}");
            Add($"التاريخ: {SignatureLine}");
            Add("الطرف الثاني – المكتب الهندسي");
            Add($"المكتب: {contract.OfficeName.Trim()}");
            Add($"المهندس: {contract.Engineer?.Name?.Trim()}");
            Add($"التوقيع: {SignatureLine}");
            Add($"التاريخ: {SignatureLine}");

            return p;
        }

        private static IEnumerable<string> LicenseServiceItems(ProfessionalLicenseContract c)
        {
            if (c.ServiceBuildingLicense) yield return "☑ استخراج ترخيص بناء";
            if (c.ServiceDrawings) yield return "☑ رسومات هندسية";
            if (c.ServiceModifyDrawings) yield return "☑ تعديل رسومات";
            if (c.ServiceArchitecturalDesign) yield return "☑ تصميم معماري";
            if (c.ServiceStructuralDesign) yield return "☑ تصميم إنشائي";
            if (c.ServiceEMDesign) yield return "☑ تصميم كهرباء وميكانيكا";
            if (c.ServiceReconciliation) yield return "☑ إنهاء إجراءات التصالح";
            if (c.ServiceElectricityMeter) yield return "☑ توصيل عداد كهرباء";
            if (c.ServiceWaterMeter) yield return "☑ توصيل عداد مياه";
            if (c.ServiceSupervisionCertificate) yield return "☑ شهادة إشراف";
            if (c.ServiceOperationLicense) yield return "☑ رخصة تشغيل";
            if (c.ServiceInsuranceCoverage) yield return "☑ رفع التغطية التأمينية";
            if (c.ServiceCivilProtection) yield return "☑ إجراءات الحماية المدنية";
            if (!string.IsNullOrWhiteSpace(c.OtherService))
                yield return $"☑ أخرى: {c.OtherService.Trim()}";
        }

        // ===================== مقاطع نصية مشتركة =====================

        private static readonly System.Globalization.CultureInfo Invariant =
            System.Globalization.CultureInfo.InvariantCulture;

        public static string FormatDate(DateTime date) => date.ToString("yyyy-MM-dd", Invariant);

        public static string WeekdayArabic(DayOfWeek day) => day switch
        {
            DayOfWeek.Sunday => "الأحد",
            DayOfWeek.Monday => "الاثنين",
            DayOfWeek.Tuesday => "الثلاثاء",
            DayOfWeek.Wednesday => "الأربعاء",
            DayOfWeek.Thursday => "الخميس",
            DayOfWeek.Friday => "الجمعة",
            _ => "السبت"
        };

        /// <summary>
        /// يحيط قيمة لاتينية/رقمية (تاريخ/مبلغ/كود/رقم قومي) بعلامتي LRM
        /// فتثبت LTR داخل النص العربي. القيم العربية أو الفارغة تمر كما هي
        /// (الفارغة تعود null فيُحذف مقطعها بدل طباعته فارغًا).
        /// </summary>
        public static string? Ltr(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var text = value.Trim();
            if (text.Any(ch => ch is >= '\u0600' and <= '\u06FF')) return text;
            return "\u200E" + text + "\u200E";
        }

        private static string ContractInfoLine(string contractNumber, DateTime contractDate) =>
            $"رقم العقد: {Ltr(contractNumber)}    التاريخ: {Ltr(FormatDate(contractDate))}";

        private static string Preamble(DateTime contractDate) =>
            $"إنه في يوم {WeekdayArabic(contractDate.DayOfWeek)} الموافق {Ltr(FormatDate(contractDate))} تم الاتفاق بين:";

        private static string PartyLine(string prefix, string? name,
            (string Label, string? Value) first, (string Label, string? Value) second,
            string closing) =>
            PartyLineCore(prefix, name, closing, first, second);

        private static string PartyLine(string prefix, string? name,
            (string Label, string? Value) first, (string Label, string? Value) second,
            (string Label, string? Value) third, string closing) =>
            PartyLineCore(prefix, name, closing, first, second, third);

        private static string PartyLineCore(string prefix, string? name, string closing,
            params (string Label, string? Value)[] segments)
        {
            var parts = new List<string> { $"{prefix} {name?.Trim()}" };
            parts.AddRange(segments
                .Where(s => !string.IsNullOrWhiteSpace(s.Value))
                .Select(s => $"{s.Label}: {s.Value!.Trim()}"));
            parts.Add(closing);
            return string.Join("، ", parts);
        }

        private static string? SegmentsLine(string? label, string? name,
            params (string Label, string? Value)[] segments)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(label) && !string.IsNullOrWhiteSpace(name))
                parts.Add($"{label}: {name.Trim()}");
            parts.AddRange(segments
                .Where(s => !string.IsNullOrWhiteSpace(s.Value))
                .Select(s => $"{s.Label}: {s.Value!.Trim()}"));
            return parts.Count == 0 ? null : string.Join("، ", parts) + ".";
        }

        private static string? OfficeLine(string? officeName, string? officeAddress,
            string? officePhone, string? officeTaxNumber, string? officeLicenseNumber) =>
            SegmentsLine("المكتب الهندسي", officeName,
                ("العنوان", officeAddress),
                ("هاتف المكتب", Ltr(officePhone)),
                ("رقم البطاقة الضريبية للمكتب", Ltr(officeTaxNumber)),
                ("رقم قيد المكتب", Ltr(officeLicenseNumber)));

        private static string PlotLine(string? location, string? district, string? neighborhood,
            string? plotNumber, string? plotArea, string? projectName)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(location)) parts.Add(location.Trim());
            if (!string.IsNullOrWhiteSpace(district)) parts.Add($"الحي: {district.Trim()}");
            if (!string.IsNullOrWhiteSpace(neighborhood)) parts.Add($"المجاورة: {Ltr(neighborhood)}");
            if (!string.IsNullOrWhiteSpace(plotNumber)) parts.Add($"القطعة: {Ltr(plotNumber)}");
            if (!string.IsNullOrWhiteSpace(plotArea)) parts.Add($"المساحة: {Ltr(plotArea)} متر مربع");
            if (!string.IsNullOrWhiteSpace(projectName)) parts.Add($"المشروع: {projectName.Trim()}");
            return string.Join(" – ", parts);
        }

        private static string? LabeledLine(string label, string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : $"{label}: {value.Trim()}.";

        private static string? LabeledSentence(string label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var text = value.Trim();
            return $"{label}: {text}{(text.EndsWith(".") || text.EndsWith("۔") ? "" : ".")}";
        }

        private static void AddIfPresent(List<ContractParagraph> paragraphs, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                paragraphs.Add(new ContractParagraph(text));
        }

        private static void AddNotes(List<ContractParagraph> paragraphs, string? notes)
        {
            if (string.IsNullOrWhiteSpace(notes)) return;
            paragraphs.Add(new ContractParagraph("ملاحظات إضافية", ContractParagraphKind.Heading));
            paragraphs.Add(new ContractParagraph(notes.Trim()));
        }
    }
}
