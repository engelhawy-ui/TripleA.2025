
namespace SimpleAccountingAppNew.Services.Plan4.Persistence
{
    /// <summary>
    /// خطة 4 — خطة قاعدة البيانات: تعريفات نقية (جداول/أعمدة/
    /// مفاتيح/فهارس/قيود فحص) لكل أساسات Plan4 السبعة: GL،
    /// اتحاد الملاك (صناديق وحوكمة)، CRM، ETA، HR، ضبط الموقع،
    /// والمالية (التزامات/أعمار/احتجاز)، إضافة إلى جدولَي
    /// ترقيم وتدقيق مشتركين.
    ///
    /// هذه الخطة وثيقة تصميم قابلة للترحيل لاحقًا فقط:
    /// - لا Migration هنا، ولا لمس AppDbContext، ولا أي كيان EF،
    ///   ولا تفعيل أو ربط ببيانات حية. إنشاء الجداول فعليًا
    ///   قرار لاحق منفصل بعد مراجعة هذه التعريفات.
    /// - كل جدول جديد مسبوق بـ Plan4 حتى لا يصطدم بأي جدول قائم
    ///   وحتى يكون الترحيل إضافيًا صرفًا (Additive).
    /// - CompanyId على جداول الجذور فقط (الأبناء يرثون النطاق
    ///   من آبائهم فلا تتضارب نسختان)، وهو مفتاح خارجي مؤجل
    ///   لجدول الشركات القائم: يُؤكَّد اسمه وعموده الفعليان قبل
    ///   أي ترحيل، ولا يُخترع هنا. يُملأ من سياق الشركة الحالي
    ///   عند الربط، لا من نماذج الأساسات التي لا تحمله.
    /// - مراجع الأساسات النصية المعتمة (EmployeeRef/ProjectRef/
    ///   ClientRef/PartyRef وأبعاد GL) تبقى أعمدة نصية مفهرسة
    ///   بلا مفتاح خارجي في هذه المرحلة، مطابقة لما تمرّره
    ///   الأساسات؛ تحويل أيٍّ منها لمفتاح خارجي لجدول قائم
    ///   قرار ربط لاحق لكل مرجع على حدة.
    /// - الفلوس decimal(18,2) دائمًا، والنسب المئوية
    ///   decimal(9,4)، وكسور النصاب/الأغلبية decimal(9,6)،
    ///   والكميات (ساعات/أيام/أوزان) decimal(18,3). لا double
    ///   في أي عمود.
    /// - ما لا تستطيع قيود الصف الواحد فرضه (توازن القيد، سقف
    ///   الإشعار الدائن التراكمي، رصيد الصندوق المقيّد، مجموع
    ///   شرائح الاحتجاز 100...) مصرّح في
    ///   <see cref="Plan4PersistencePlan.DeferredInvariants"/>
    ///   ليُفرض في طبقة الخدمة داخل معاملة واحدة عند الربط،
    ///   لا يُدّعى أن المخطط وحده يفرضه.
    /// </summary>

    /// <summary>الخطة الحالية المعتمدة للمراجعة، وثوابتها المؤجلة.</summary>
    public static partial class Plan4PersistencePlan
    {
        /// <summary>
        /// قواعد لا يفرضها المخطط وحده وتُفرض عند الربط في طبقة
        /// الخدمة داخل معاملة واحدة (مع قفل/إعادة محاولة عند
        /// تعارض RowVersion)، وإلا كان الادعاء أكبر من الحقيقة.
        /// </summary>
        public static readonly IReadOnlyList<string> DeferredInvariants =
            new[]
            {
                "GL: توازن كل قيد (مجموع المدين = مجموع الدائن > 0) وسطرين على الأقل، وشجرة بلا دورات، والقابل للترحيل ورقة بلا أبناء، واليدوي لا يمس حسابًا رقابيًا — قيود عبر صفوف لا يعبر عنها CHECK.",
                "GL: ترحيل القيد وعكسه تحديثان ذريان (حالة الأصل + إدخال العكس)؛ المرحّل لا يُعدَّل ولا يُحذف من طبقة الخدمة.",
                "اتحاد: رصيد الصندوق المقيّد (احتياطي/وديعة) لا يسلب أبدًا، وتوزيع الإيصال على أقدم مطالبة، وتطبيق الدفع المقدم داخل وحدته وصندوقه فقط، ورفض عكس إيصال رُدّ دفعه المقدم — كلها فحص رصيد داخل معاملة الإصدار/العكس.",
                "اتحاد: ترقيم الإيصالات والعكوس وأكواد الموقع من Plan4NumberSequences داخل معاملة الإصدار نفسها؛ فشل التحقق قبل الحجز لا يحرق رقمًا، والرقم المحجوز لا يُعاد استخدامه أبدًا.",
                "حوكمة: اكتمال النصاب وصحة الأصوات والتوكيلات تُحسب من لقطات وقت الاجتماع؛ الجداول تحفظ المدخلات والنتيجة لا تفرض النسبة.",
                "ETA: سقف الإشعارات الدائنة التراكمي ضد الفاتورة الأصلية المقبولة (الفعّال = غير المرفوض) فحص مجموع داخل معاملة التسجيل، وانتقالات الحالة بالمصفوفة المسموحة فقط.",
                "HR: عدم تداخل إجازة معتمدة مع أخرى، وساعات اليوم ≤ 24 عبر سجلاته، وكفاية رصيد الإجازة — فحوص عبر صفوف عند الاعتماد/الإدخال.",
                "موقع: الإغلاق بدليل مؤهّل بعد EvidenceBaseline وبيد المحقّق وحده؛ العدادات (رفض/إعادة فتح) تُحدَّث مع سجل التاريخ في معاملة واحدة.",
                "مالية: مجموع نسب شرائح إفراج الاحتجاز = 100 بالضبط، والمجاميع المخزنة على الالتزام/البند المفتوح/الاحتجاز ذاكرة قابلة لإعادة البناء من حركاتها لا مصدر حقيقة ثانٍ.",
                "كل الجذور: CompanyId يُملأ من سياق الشركة ويُفلتر به كل استعلام؛ المفتاح الخارجي لجدول الشركات مؤجل حتى يُؤكَّد اسمه الفعلي قبل الترحيل."
            };

        public static Plan4PersistencePlanDefinition Current { get; } =
            Build();

        private static Plan4PersistencePlanDefinition Build()
        {
            var tables = new List<Plan4Table>();

            // ================= GL =================
            tables.Add(T(Plan4Module.Gl, "Plan4GlAccounts",
                "شجرة حسابات الأستاذ العام بأب صريح وحسابات رقابية وأبعاد إلزامية",
                "GlAccount / GlChartOfAccounts",
                new[]
                {
                    Id(), Co(), Txt("Code", 32), Txt("NameAr", 200),
                    Int("AccountType"), Big("ParentId", nullable: true),
                    Bool("IsPostable"), Bool("IsContra"), Bool("IsActive"),
                    Bool("IsControl"), Int("ControlModule"),
                    Int("RequiredDimensions"), Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    CompanyFk("Plan4GlAccounts"),
                    Fk("FK_Plan4GlAccounts_Parent", "ParentId",
                        "Plan4GlAccounts")
                },
                new[]
                {
                    Ix("UX_Plan4GlAccounts_Company_Code",
                        new[] { "CompanyId", "Code" }, unique: true),
                    Ix("IX_Plan4GlAccounts_Parent",
                        new[] { "ParentId" }),
                    Ix("IX_Plan4GlAccounts_Company_Type_Active",
                        new[] { "CompanyId", "AccountType", "IsActive" }),
                    Ix("IX_Plan4GlAccounts_ControlModule",
                        new[] { "CompanyId", "ControlModule" },
                        filter: "\"IsControl\"")
                },
                new[]
                {
                    Ck("CK_Plan4GlAccounts_ControlModule",
                        "(NOT \"IsControl\" AND \"ControlModule\" = 0) OR " +
                        "(\"IsControl\" AND \"ControlModule\" <> 0 AND \"IsPostable\")"),
                    Ck("CK_Plan4GlAccounts_DimensionsOnLeaves",
                        "\"IsPostable\" OR \"RequiredDimensions\" = 0"),
                    Ck("CK_Plan4GlAccounts_NotOwnParent",
                        "\"ParentId\" IS NULL OR \"ParentId\" <> \"Id\"")
                },
                "الأب من نفس الشركة والنوع وبلا دورات، والقابل للترحيل ورقة: قواعد عبر صفوف في الخدمة."));

            tables.Add(T(Plan4Module.Gl, "Plan4GlJournalEntries",
                "قيود اليومية: يدوية/من دفتر مساعد/عكسية مرتبطة بأصلها",
                "GlJournalEntry",
                new[]
                {
                    Id(), Co(), Txt("EntryNumber", 64), Dt("EntryDate"),
                    Txt("Description", 500), Int("Source"),
                    Int("SourceModule"),
                    Txt("SourceDocumentRef", 128, nullable: true),
                    Int("Status"),
                    Big("ReversalOfEntryId", nullable: true),
                    Big("ReversedByEntryId", nullable: true),
                    Txt("ReversalReason", 500, nullable: true),
                    Txt("IdempotencyKey", 128, nullable: true),
                    Ts("PostedAtUtc", nullable: true),
                    Txt("CreatedByRef", 128, nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    CompanyFk("Plan4GlJournalEntries"),
                    Fk("FK_Plan4GlJournalEntries_ReversalOf",
                        "ReversalOfEntryId", "Plan4GlJournalEntries"),
                    Fk("FK_Plan4GlJournalEntries_ReversedBy",
                        "ReversedByEntryId", "Plan4GlJournalEntries")
                },
                new[]
                {
                    Ix("UX_Plan4GlJournalEntries_Company_Number",
                        new[] { "CompanyId", "EntryNumber" }, unique: true),
                    Ix("UX_Plan4GlJournalEntries_Idempotency",
                        new[] { "CompanyId", "IdempotencyKey" },
                        unique: true, filter: "\"IdempotencyKey\" IS NOT NULL"),
                    Ix("UX_Plan4GlJournalEntries_ReversedBy",
                        new[] { "ReversedByEntryId" }, unique: true,
                        filter: "\"ReversedByEntryId\" IS NOT NULL"),
                    Ix("IX_Plan4GlJournalEntries_Company_Date_Status",
                        new[] { "CompanyId", "EntryDate", "Status" }),
                    Ix("IX_Plan4GlJournalEntries_SourceDocument",
                        new[] { "CompanyId", "SourceModule",
                            "SourceDocumentRef" })
                },
                new[]
                {
                    Ck("CK_Plan4GlJournalEntries_SubledgerSource",
                        "\"Source\" <> 1 OR (\"SourceModule\" <> 0 AND " +
                        "\"SourceDocumentRef\" IS NOT NULL)"),
                    Ck("CK_Plan4GlJournalEntries_ReversalLink",
                        "(\"Source\" = 2 AND \"ReversalOfEntryId\" IS NOT NULL AND " +
                        "\"ReversalReason\" IS NOT NULL) OR " +
                        "(\"Source\" <> 2 AND \"ReversalOfEntryId\" IS NULL)"),
                    Ck("CK_Plan4GlJournalEntries_ReversedStatus",
                        "(\"Status\" = 2 AND \"ReversedByEntryId\" IS NOT NULL) OR " +
                        "(\"Status\" <> 2 AND \"ReversedByEntryId\" IS NULL)")
                },
                "المسودة وحدها قابلة للحذف؛ المرحّل نهائي وتصحيحه عكس مرتبط."));

            tables.Add(T(Plan4Module.Gl, "Plan4GlJournalLines",
                "أسطر القيد بجانب واحد وأبعاد تحليلية نصية كما في الأساس",
                "GlJournalLine / GlDimensions",
                new[]
                {
                    Id(), Big("EntryId"), Int("LineNumber"),
                    Big("AccountId"), Money("Debit"), Money("Credit"),
                    Txt("ProjectRef", 128, nullable: true),
                    Txt("ClientRef", 128, nullable: true),
                    Txt("SupplierRef", 128, nullable: true),
                    Txt("EmployeeRef", 128, nullable: true),
                    Txt("CostCenterRef", 128, nullable: true),
                    Txt("ContractRef", 128, nullable: true),
                    Txt("PartnerRef", 128, nullable: true),
                    Txt("AssociationRef", 128, nullable: true),
                    Txt("FundRef", 128, nullable: true),
                    Txt("Memo", 500, nullable: true)
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4GlJournalLines_Entry", "EntryId",
                        "Plan4GlJournalEntries",
                        Plan4DeleteBehavior.Cascade),
                    Fk("FK_Plan4GlJournalLines_Account", "AccountId",
                        "Plan4GlAccounts")
                },
                new[]
                {
                    Ix("UX_Plan4GlJournalLines_Entry_Line",
                        new[] { "EntryId", "LineNumber" }, unique: true),
                    Ix("IX_Plan4GlJournalLines_Account_Entry",
                        new[] { "AccountId", "EntryId" }),
                    Ix("IX_Plan4GlJournalLines_Client_Project",
                        new[] { "ClientRef", "ProjectRef" },
                        filter: "\"ClientRef\" IS NOT NULL")
                },
                new[]
                {
                    Ck("CK_Plan4GlJournalLines_OneSide",
                        "(Debit > 0 AND Credit = 0) OR " +
                        "(Credit > 0 AND Debit = 0)")
                },
                "الحذف المتسلسل من القيد للمسودات فقط عمليًا؛ الخدمة تمنع حذف المرحّل."));

            // ================= اتحاد الملاك: صناديق =================
            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersAssociations",
                "اتحاد ملاك واحد ببادئة إيصالاته وأول رقم ترحيل دفتر ورقي",
                "OwnersUnionFundLedger (AssociationKey)",
                new[]
                {
                    Id(), Co(), Txt("AssociationKey", 64),
                    Txt("Name", 200), Txt("ReceiptPrefix", 12),
                    Int("FirstReceiptSequence"), Bool("IsActive"),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4OwnersAssociations") },
                new[]
                {
                    Ix("UX_Plan4OwnersAssociations_Company_Key",
                        new[] { "CompanyId", "AssociationKey" },
                        unique: true)
                },
                new[]
                {
                    Ck("CK_Plan4OwnersAssociations_FirstSequence",
                        "\"FirstReceiptSequence\" >= 1")
                }));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersUnits",
                "وحدات الاتحاد ووزنها التصويتي وأهليتها كما يقررها المستدعي",
                "GovernanceMember + UnitId في صناديق الاتحاد",
                new[]
                {
                    Id(), Big("AssociationId"), Txt("UnitCode", 64),
                    Txt("UnitLabel", 200, nullable: true),
                    Txt("OwnerName", 200, nullable: true),
                    Qty("VotingWeight"), Bool("IsEligibleToVote"),
                    Txt("IneligibilityReason", 500, nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersUnits_Association", "AssociationId",
                        "Plan4OwnersAssociations")
                },
                new[]
                {
                    Ix("UX_Plan4OwnersUnits_Association_Code",
                        new[] { "AssociationId", "UnitCode" },
                        unique: true),
                    Ix("IX_Plan4OwnersUnits_Association_Eligible",
                        new[] { "AssociationId", "IsEligibleToVote" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersUnits_VotingWeight",
                        "\"VotingWeight\" >= 0"),
                    Ck("CK_Plan4OwnersUnits_IneligibilityReason",
                        "\"IsEligibleToVote\" OR " +
                        "\"IneligibilityReason\" IS NOT NULL")
                }));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersFunds",
                "الصناديق الثلاثة المنفصلة برصيدها الافتتاحي الصريح",
                "OwnersFundKind / OwnersFundBalance",
                new[]
                {
                    Id(), Big("AssociationId"), Int("FundKind"),
                    Money("OpeningBalance"), Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersFunds_Association", "AssociationId",
                        "Plan4OwnersAssociations")
                },
                new[]
                {
                    Ix("UX_Plan4OwnersFunds_Association_Kind",
                        new[] { "AssociationId", "FundKind" },
                        unique: true)
                },
                new[]
                {
                    Ck("CK_Plan4OwnersFunds_RestrictedOpening",
                        "\"FundKind\" = 1 OR \"OpeningBalance\" >= 0")
                },
                "الرصيد الجاري مشتق من الإيصالات/المصروفات/التحويلات/الردود، لا عمود مخزن."));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersClaims",
                "مطالبات الوحدات داخل صندوق بعينه بحالة مشتقة من التخصيصات",
                "OwnersClaimSnapshot",
                new[]
                {
                    Id(), Big("AssociationId"), Txt("ClaimId", 64),
                    Big("UnitId"), Int("FundKind"), Txt("Title", 300),
                    Money("Amount"), Dt("DueDate"), Dt("IssuedDate"),
                    Bool("IsCancelled"),
                    Txt("CancelReason", 500, nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersClaims_Association",
                        "AssociationId", "Plan4OwnersAssociations"),
                    Fk("FK_Plan4OwnersClaims_Unit", "UnitId",
                        "Plan4OwnersUnits")
                },
                new[]
                {
                    Ix("UX_Plan4OwnersClaims_Association_ClaimId",
                        new[] { "AssociationId", "ClaimId" },
                        unique: true),
                    Ix("IX_Plan4OwnersClaims_Unit_Fund_Due",
                        new[] { "UnitId", "FundKind", "DueDate" },
                        filter: "NOT \"IsCancelled\""),
                    Ix("IX_Plan4OwnersClaims_Association_Due",
                        new[] { "AssociationId", "DueDate" },
                        filter: "NOT \"IsCancelled\"")
                },
                new[]
                {
                    Ck("CK_Plan4OwnersClaims_Amount", "Amount > 0"),
                    Ck("CK_Plan4OwnersClaims_CancelReason",
                        "NOT \"IsCancelled\" OR \"CancelReason\" IS NOT NULL")
                },
                "المخصص والمتبقي والحالة مشتقة من التخصيصات القائمة، لا تُخزن."));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersReceipts",
                "إيصالات تحصيل مرقّمة سنويًا بدفعها المقدم وعكسها المستقل",
                "OwnersReceiptSnapshot",
                new[]
                {
                    Id(), Big("AssociationId"), Txt("Number", 64),
                    Int("Sequence"), Int("ReceiptYear"), Big("UnitId"),
                    Money("Amount"), Dt("ReceiptDate"),
                    Txt("Method", 64, nullable: true),
                    Txt("Reference", 128, nullable: true),
                    Int("AdvanceFundKind"), Money("AdvanceOriginalAmount"),
                    Money("AdvanceAppliedAmount"),
                    Money("AdvanceRefundedAmount"), Int("Status"),
                    Txt("ReversalNumber", 64, nullable: true),
                    Dt("ReversalDate", nullable: true),
                    Txt("ReversalReason", 500, nullable: true),
                    Txt("IdempotencyKey", 128, nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersReceipts_Association",
                        "AssociationId", "Plan4OwnersAssociations"),
                    Fk("FK_Plan4OwnersReceipts_Unit", "UnitId",
                        "Plan4OwnersUnits")
                },
                new[]
                {
                    Ix("UX_Plan4OwnersReceipts_Number",
                        new[] { "Number" }, unique: true),
                    Ix("UX_Plan4OwnersReceipts_Association_Year_Sequence",
                        new[] { "AssociationId", "ReceiptYear",
                            "Sequence" }, unique: true),
                    Ix("UX_Plan4OwnersReceipts_ReversalNumber",
                        new[] { "ReversalNumber" }, unique: true,
                        filter: "\"ReversalNumber\" IS NOT NULL"),
                    Ix("UX_Plan4OwnersReceipts_Idempotency",
                        new[] { "AssociationId", "IdempotencyKey" },
                        unique: true, filter: "\"IdempotencyKey\" IS NOT NULL"),
                    Ix("IX_Plan4OwnersReceipts_Unit_Date",
                        new[] { "UnitId", "ReceiptDate" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersReceipts_Amount", "Amount > 0"),
                    Ck("CK_Plan4OwnersReceipts_AdvanceAmounts",
                        "\"AdvanceOriginalAmount\" >= 0 AND " +
                        "\"AdvanceAppliedAmount\" >= 0 AND " +
                        "\"AdvanceRefundedAmount\" >= 0 AND " +
                        "AdvanceAppliedAmount + AdvanceRefundedAmount " +
                        "<= \"AdvanceOriginalAmount\" AND " +
                        "\"AdvanceOriginalAmount\" <= \"Amount\""),
                    Ck("CK_Plan4OwnersReceipts_ReversalFields",
                        "(\"Status\" = 1 AND \"ReversalNumber\" IS NOT NULL AND " +
                        "\"ReversalDate\" IS NOT NULL AND " +
                        "\"ReversalReason\" IS NOT NULL AND " +
                        "\"ReversalDate\" >= \"ReceiptDate\") OR " +
                        "(\"Status\" <> 1 AND \"ReversalNumber\" IS NULL)")
                },
                "الرقم لا يُعاد استخدامه بعد العكس؛ الحجز من جدول الترقيم داخل المعاملة."));

            tables.Add(T(Plan4Module.OwnersUnion,
                "Plan4OwnersReceiptAllocations",
                "تخصيص نقد إيصال أو دفعه المقدم على مطالبة بعينها",
                "OwnersReceiptAllocation",
                new[]
                {
                    Id(), Big("ReceiptId"), Big("ClaimId"),
                    Money("Amount"), Int("Source"),
                    Dt("AllocationDate"), Bool("IsReversed")
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersReceiptAllocations_Receipt",
                        "ReceiptId", "Plan4OwnersReceipts"),
                    Fk("FK_Plan4OwnersReceiptAllocations_Claim",
                        "ClaimId", "Plan4OwnersClaims")
                },
                new[]
                {
                    Ix("UX_Plan4OwnersReceiptAllocations_Receipt_Claim_Source",
                        new[] { "ReceiptId", "ClaimId", "Source" },
                        unique: true),
                    Ix("IX_Plan4OwnersReceiptAllocations_Claim_Active",
                        new[] { "ClaimId", "IsReversed" }),
                    Ix("IX_Plan4OwnersReceiptAllocations_Receipt",
                        new[] { "ReceiptId" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersReceiptAllocations_Amount",
                        "Amount > 0")
                }));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersFundExpenses",
                "مصروفات صندوق بعينه؛ الوديعة لا تُصرف مصروفًا أبدًا",
                "OwnersFundExpenseSnapshot",
                new[]
                {
                    Id(), Big("AssociationId"), Int("FundKind"),
                    Money("Amount"), Dt("ExpenseDate"),
                    Txt("Title", 300),
                    Txt("Reference", 128, nullable: true),
                    Created()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersFundExpenses_Association",
                        "AssociationId", "Plan4OwnersAssociations")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersFundExpenses_Association_Fund_Date",
                        new[] { "AssociationId", "FundKind",
                            "ExpenseDate" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersFundExpenses_Amount", "Amount > 0"),
                    Ck("CK_Plan4OwnersFundExpenses_NotDeposit",
                        "\"FundKind\" <> 3")
                }));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersFundTransfers",
                "تحويلات بين صندوقين بسبب مكتوب؛ الوديعة لا تخرج تحويلًا",
                "OwnersFundTransferSnapshot",
                new[]
                {
                    Id(), Big("AssociationId"), Int("FromFundKind"),
                    Int("ToFundKind"), Money("Amount"),
                    Dt("TransferDate"), Txt("Reason", 500), Created()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersFundTransfers_Association",
                        "AssociationId", "Plan4OwnersAssociations")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersFundTransfers_Association_Date",
                        new[] { "AssociationId", "TransferDate" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersFundTransfers_Amount", "Amount > 0"),
                    Ck("CK_Plan4OwnersFundTransfers_DifferentFunds",
                        "\"FromFundKind\" <> \"ToFundKind\""),
                    Ck("CK_Plan4OwnersFundTransfers_NotFromDeposit",
                        "\"FromFundKind\" <> 3")
                }));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersAdvanceRefunds",
                "رد دفع مقدم أو وديعة لصاحبه من صندوقه بسبب مكتوب",
                "OwnersAdvanceRefundSnapshot",
                new[]
                {
                    Id(), Big("AssociationId"), Big("UnitId"),
                    Int("FundKind"), Money("Amount"), Dt("RefundDate"),
                    Txt("Reason", 500), Created()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersAdvanceRefunds_Association",
                        "AssociationId", "Plan4OwnersAssociations"),
                    Fk("FK_Plan4OwnersAdvanceRefunds_Unit", "UnitId",
                        "Plan4OwnersUnits")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersAdvanceRefunds_Unit_Fund",
                        new[] { "UnitId", "FundKind" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersAdvanceRefunds_Amount",
                        "Amount > 0")
                }));

            tables.Add(T(Plan4Module.OwnersUnion,
                "Plan4OwnersAdvanceRefundSources",
                "حصة كل إيصال مصدر في رد دفع مقدم (أقدم إيصال أولًا)",
                "OwnersAdvanceRefundSnapshot.SourceReceiptNumbers",
                new[]
                {
                    Big("RefundId"), Big("ReceiptId"), Money("Amount")
                },
                new[] { "RefundId", "ReceiptId" },
                new[]
                {
                    Fk("FK_Plan4OwnersAdvanceRefundSources_Refund",
                        "RefundId", "Plan4OwnersAdvanceRefunds",
                        Plan4DeleteBehavior.Cascade),
                    Fk("FK_Plan4OwnersAdvanceRefundSources_Receipt",
                        "ReceiptId", "Plan4OwnersReceipts")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersAdvanceRefundSources_Receipt",
                        new[] { "ReceiptId" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersAdvanceRefundSources_Amount",
                        "Amount > 0")
                },
                "الأساس يعرض أرقام المصادر فقط؛ الحفظ يخزّن حصة كل مصدر للتدقيق والعكس."));

            // ================= اتحاد الملاك: حوكمة =================
            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersQuorumRules",
                "قواعد نصاب الاتحاد من لائحته، مؤرخة بسريانها لا نسبة مفترضة",
                "QuorumRule",
                new[]
                {
                    Id(), Big("AssociationId"), Frac("FirstCallFraction"),
                    Frac("SecondCallFraction", nullable: true),
                    Int("Basis"), Int("MinimumNoticeDays"),
                    Int("MaxProxiesPerHolder"),
                    Bool("CountIneligibleInQuorumBase"),
                    Dt("EffectiveFrom"), Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersQuorumRules_Association",
                        "AssociationId", "Plan4OwnersAssociations")
                },
                new[]
                {
                    Ix("UX_Plan4OwnersQuorumRules_Association_From",
                        new[] { "AssociationId", "EffectiveFrom" },
                        unique: true)
                },
                new[]
                {
                    Ck("CK_Plan4OwnersQuorumRules_Fractions",
                        "\"FirstCallFraction\" > 0 AND \"FirstCallFraction\" <= 1 " +
                        "AND (\"SecondCallFraction\" IS NULL OR " +
                        "(\"SecondCallFraction\" > 0 AND " +
                        "\"SecondCallFraction\" <= 1))"),
                    Ck("CK_Plan4OwnersQuorumRules_Limits",
                        "\"MinimumNoticeDays\" >= 0 AND \"MaxProxiesPerHolder\" >= 0")
                }));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersMeetings",
                "اجتماعات الجمعية بدعوتها وحالتها وقاعدة النصاب المطبقة عليها",
                "OwnersMeeting",
                new[]
                {
                    Id(), Big("AssociationId"),
                    Big("QuorumRuleId", nullable: true),
                    Txt("Title", 300), Int("Kind"), Int("CallNumber"),
                    Ts("ScheduledAtUtc"),
                    Dt("NoticeSentOn", nullable: true), Int("Status"),
                    Txt("ChairName", 200, nullable: true),
                    Txt("SecretaryName", 200, nullable: true),
                    Txt("Location", 300, nullable: true),
                    Ts("HeldAtUtc", nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersMeetings_Association",
                        "AssociationId", "Plan4OwnersAssociations"),
                    Fk("FK_Plan4OwnersMeetings_QuorumRule",
                        "QuorumRuleId", "Plan4OwnersQuorumRules")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersMeetings_Association_Scheduled",
                        new[] { "AssociationId", "ScheduledAtUtc",
                            "Status" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersMeetings_CallNumber",
                        "\"CallNumber\" >= 1")
                }));

            tables.Add(T(Plan4Module.OwnersUnion,
                "Plan4OwnersMeetingAgendaItems",
                "بنود جدول أعمال الاجتماع مرتبة كما أُخطر بها الأعضاء",
                "OwnersMeeting.AgendaItems",
                new[]
                {
                    Big("MeetingId"), Int("SortOrder"),
                    Txt("ItemText", 1000)
                },
                new[] { "MeetingId", "SortOrder" },
                new[]
                {
                    Fk("FK_Plan4OwnersMeetingAgendaItems_Meeting",
                        "MeetingId", "Plan4OwnersMeetings",
                        Plan4DeleteBehavior.Cascade)
                },
                null,
                new[]
                {
                    Ck("CK_Plan4OwnersMeetingAgendaItems_Order",
                        "\"SortOrder\" >= 1")
                }));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersProxyGrants",
                "توكيلات الوحدات: عامة بصلاحية أو مقيدة باجتماع، بإلغاء مؤرخ",
                "OwnersProxyGrant",
                new[]
                {
                    Id(), Big("GrantorUnitId"), Txt("HolderKey", 128),
                    Txt("HolderName", 200),
                    Big("HolderUnitId", nullable: true),
                    Dt("IssuedOn"), Dt("ValidFrom"),
                    Dt("ValidTo", nullable: true),
                    Big("MeetingId", nullable: true),
                    Dt("RevokedOn", nullable: true),
                    Txt("DocumentReference", 256, nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersProxyGrants_GrantorUnit",
                        "GrantorUnitId", "Plan4OwnersUnits"),
                    Fk("FK_Plan4OwnersProxyGrants_HolderUnit",
                        "HolderUnitId", "Plan4OwnersUnits"),
                    Fk("FK_Plan4OwnersProxyGrants_Meeting", "MeetingId",
                        "Plan4OwnersMeetings")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersProxyGrants_Grantor_Validity",
                        new[] { "GrantorUnitId", "ValidFrom",
                            "ValidTo" }),
                    Ix("IX_Plan4OwnersProxyGrants_Meeting",
                        new[] { "MeetingId" },
                        filter: "\"MeetingId\" IS NOT NULL"),
                    Ix("IX_Plan4OwnersProxyGrants_Holder",
                        new[] { "HolderKey" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersProxyGrants_Dates",
                        "\"ValidTo\" IS NULL OR \"ValidTo\" >= \"ValidFrom\"")
                }));

            tables.Add(T(Plan4Module.OwnersUnion,
                "Plan4OwnersMeetingAttendances",
                "حضور/تمثيل كل وحدة في اجتماع؛ وحدة واحدة سطر واحد",
                "AttendanceEntry",
                new[]
                {
                    Big("MeetingId"), Big("UnitId"), Int("Mode"),
                    Big("ProxyId", nullable: true)
                },
                new[] { "MeetingId", "UnitId" },
                new[]
                {
                    Fk("FK_Plan4OwnersMeetingAttendances_Meeting",
                        "MeetingId", "Plan4OwnersMeetings",
                        Plan4DeleteBehavior.Cascade),
                    Fk("FK_Plan4OwnersMeetingAttendances_Unit",
                        "UnitId", "Plan4OwnersUnits"),
                    Fk("FK_Plan4OwnersMeetingAttendances_Proxy",
                        "ProxyId", "Plan4OwnersProxyGrants")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersMeetingAttendances_Unit",
                        new[] { "UnitId" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersMeetingAttendances_ProxyMode",
                        "(\"Mode\" = 1 AND \"ProxyId\" IS NOT NULL) OR " +
                        "(\"Mode\" <> 1 AND \"ProxyId\" IS NULL)")
                },
                "Mode=1 هو ByProxy في AttendanceMode."));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersResolutions",
                "قرارات الاجتماع بقاعدة إقرارها مسطحة كما طُرحت",
                "OwnersResolution / ResolutionRule",
                new[]
                {
                    Id(), Big("MeetingId"), Txt("Title", 300),
                    BigTxt("ResolutionText"), Frac("RequiredFraction"),
                    Int("Denominator"), Int("Comparison"),
                    Bool("ByVotingWeight"), Int("Status"),
                    Dt("EffectiveOn", nullable: true),
                    BigTxt("Notes", nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersResolutions_Meeting", "MeetingId",
                        "Plan4OwnersMeetings")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersResolutions_Meeting_Status",
                        new[] { "MeetingId", "Status" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersResolutions_Fraction",
                        "\"RequiredFraction\" > 0 AND \"RequiredFraction\" <= 1")
                }));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersResolutionBallots",
                "صوت كل وحدة على قرار؛ وحدة واحدة صوت واحد",
                "OwnersBallot",
                new[]
                {
                    Big("ResolutionId"), Big("UnitId"), Int("Choice"),
                    Big("ProxyId", nullable: true)
                },
                new[] { "ResolutionId", "UnitId" },
                new[]
                {
                    Fk("FK_Plan4OwnersResolutionBallots_Resolution",
                        "ResolutionId", "Plan4OwnersResolutions",
                        Plan4DeleteBehavior.Cascade),
                    Fk("FK_Plan4OwnersResolutionBallots_Unit", "UnitId",
                        "Plan4OwnersUnits"),
                    Fk("FK_Plan4OwnersResolutionBallots_Proxy",
                        "ProxyId", "Plan4OwnersProxyGrants")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersResolutionBallots_Unit",
                        new[] { "UnitId" })
                }));

            tables.Add(T(Plan4Module.OwnersUnion,
                "Plan4OwnersMaintenancePlans",
                "خطط صيانة وقائية للأصول المشتركة بدوريتها وسياسة إعادة جدولتها",
                "PreventiveMaintenancePlan",
                new[]
                {
                    Id(), Big("AssociationId"), Txt("AssetName", 200),
                    Txt("TaskTitle", 300), Int("FrequencyUnit"),
                    Int("IntervalCount"), Dt("AnchorDate"), Int("Policy"),
                    Int("GraceDays"), Int("LeadAlertDays"),
                    Money("EstimatedCost", nullable: true),
                    Txt("ResponsibleName", 200, nullable: true),
                    Bool("IsActive"),
                    Dt("LastCompletedOn", nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersMaintenancePlans_Association",
                        "AssociationId", "Plan4OwnersAssociations")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersMaintenancePlans_Association_Active",
                        new[] { "AssociationId", "IsActive",
                            "LastCompletedOn" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersMaintenancePlans_Interval",
                        "\"IntervalCount\" >= 1 AND \"GraceDays\" >= 0 AND " +
                        "\"LeadAlertDays\" >= 0"),
                    Ck("CK_Plan4OwnersMaintenancePlans_EstimatedCost",
                        "\"EstimatedCost\" IS NULL OR \"EstimatedCost\" >= 0")
                },
                "الاستحقاق التالي وحالته مشتقان من الخطة وتاريخ الفحص، لا يُخزنان."));

            tables.Add(T(Plan4Module.OwnersUnion,
                "Plan4OwnersMaintenanceChecklistItems",
                "بنود قائمة فحص خطة الصيانة مرتبة",
                "PreventiveMaintenancePlan.ChecklistItems",
                new[]
                {
                    Id(), Big("PlanId"), Int("SortOrder"),
                    Txt("ItemText", 500), Bool("IsRequired")
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersMaintenanceChecklistItems_Plan",
                        "PlanId", "Plan4OwnersMaintenancePlans",
                        Plan4DeleteBehavior.Cascade)
                },
                new[]
                {
                    Ix("UX_Plan4OwnersMaintenanceChecklistItems_Plan_Order",
                        new[] { "PlanId", "SortOrder" }, unique: true)
                }));

            tables.Add(T(Plan4Module.OwnersUnion,
                "Plan4OwnersMaintenanceCompletions",
                "تنفيذات الصيانة المسجلة بتكلفتها الفعلية ومنفذها",
                "MaintenanceCompletion",
                new[]
                {
                    Id(), Big("PlanId"), Dt("CompletedOn"),
                    Money("ActualCost", nullable: true),
                    Txt("PerformedBy", 200, nullable: true),
                    BigTxt("Notes", nullable: true), Created()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersMaintenanceCompletions_Plan",
                        "PlanId", "Plan4OwnersMaintenancePlans")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersMaintenanceCompletions_Plan_Date",
                        new[] { "PlanId", "CompletedOn" })
                },
                new[]
                {
                    Ck("CK_Plan4OwnersMaintenanceCompletions_ActualCost",
                        "\"ActualCost\" IS NULL OR \"ActualCost\" >= 0")
                }));

            tables.Add(T(Plan4Module.OwnersUnion,
                "Plan4OwnersMaintenanceCompletionItems",
                "بنود قائمة الفحص المنجزة في كل تنفيذ",
                "MaintenanceCompletion.CompletedChecklistItems",
                new[]
                {
                    Big("CompletionId"), Big("ChecklistItemId"),
                    Bool("IsCompleted")
                },
                new[] { "CompletionId", "ChecklistItemId" },
                new[]
                {
                    Fk("FK_Plan4OwnersMaintenanceCompletionItems_Completion",
                        "CompletionId",
                        "Plan4OwnersMaintenanceCompletions",
                        Plan4DeleteBehavior.Cascade),
                    Fk("FK_Plan4OwnersMaintenanceCompletionItems_Item",
                        "ChecklistItemId",
                        "Plan4OwnersMaintenanceChecklistItems")
                }));

            tables.Add(T(Plan4Module.OwnersUnion, "Plan4OwnersWorkOrders",
                "أوامر شغل الاتحاد بمنشئها وأولويتها وإتمامها والتحقق منها",
                "OwnersWorkOrder",
                new[]
                {
                    Id(), Big("AssociationId"), Txt("Title", 300),
                    BigTxt("Description", nullable: true), Int("Source"),
                    Big("SourceReferenceId", nullable: true),
                    Int("Priority"), Int("Status"), Ts("CreatedAtUtc"),
                    Ts("DueAtUtc", nullable: true),
                    Txt("AssignedTo", 200, nullable: true),
                    Money("EstimatedCost", nullable: true),
                    Money("ActualCost", nullable: true),
                    Ts("CompletedAtUtc", nullable: true),
                    Txt("CompletedBy", 200, nullable: true),
                    BigTxt("CompletionNote", nullable: true),
                    Txt("VerifiedBy", 200, nullable: true),
                    Rv(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4OwnersWorkOrders_Association",
                        "AssociationId", "Plan4OwnersAssociations")
                },
                new[]
                {
                    Ix("IX_Plan4OwnersWorkOrders_Association_Status_Due",
                        new[] { "AssociationId", "Status", "DueAtUtc" }),
                    Ix("IX_Plan4OwnersWorkOrders_Source",
                        new[] { "Source", "SourceReferenceId" },
                        filter: "\"SourceReferenceId\" IS NOT NULL")
                },
                new[]
                {
                    Ck("CK_Plan4OwnersWorkOrders_Costs",
                        "(\"EstimatedCost\" IS NULL OR \"EstimatedCost\" >= 0) AND " +
                        "(\"ActualCost\" IS NULL OR \"ActualCost\" >= 0)")
                },
                "SourceReferenceId مرجع متعدد الأشكال (خطة/قرار) بلا مفتاح خارجي عمدًا."));

            // ================= CRM =================
            tables.Add(T(Plan4Module.Crm, "Plan4CrmOpportunities",
                "فرص البيع بمرحلتها وقيمتها واحتمالها الاختياريين كما في الأساس",
                "CrmOpportunity",
                new[]
                {
                    Id(), Co(), Txt("OpportunityId", 64),
                    Txt("ClientName", 200),
                    Txt("ClientRef", 128, nullable: true),
                    Txt("Title", 300), Int("Stage"),
                    Money("EstimatedValue", nullable: true),
                    Pct("ProbabilityPercent", nullable: true),
                    Txt("Currency", 8, nullable: true),
                    Dt("ExpectedCloseDate", nullable: true),
                    Dt("NextFollowUpDate", nullable: true),
                    Dt("LastActivityDate", nullable: true),
                    Txt("OwnerName", 200, nullable: true),
                    Txt("Source", 128, nullable: true),
                    BigTxt("Notes", nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4CrmOpportunities") },
                new[]
                {
                    Ix("UX_Plan4CrmOpportunities_Company_OpportunityId",
                        new[] { "CompanyId", "OpportunityId" },
                        unique: true),
                    Ix("IX_Plan4CrmOpportunities_Company_Stage_FollowUp",
                        new[] { "CompanyId", "Stage",
                            "NextFollowUpDate" }),
                    Ix("IX_Plan4CrmOpportunities_Company_ExpectedClose",
                        new[] { "CompanyId", "ExpectedCloseDate" }),
                    Ix("IX_Plan4CrmOpportunities_ClientRef",
                        new[] { "ClientRef" },
                        filter: "\"ClientRef\" IS NOT NULL")
                },
                new[]
                {
                    Ck("CK_Plan4CrmOpportunities_EstimatedValue",
                        "\"EstimatedValue\" IS NULL OR \"EstimatedValue\" >= 0"),
                    Ck("CK_Plan4CrmOpportunities_Probability",
                        "\"ProbabilityPercent\" IS NULL OR " +
                        "(\"ProbabilityPercent\" >= 0 AND " +
                        "\"ProbabilityPercent\" <= 100)")
                },
                "الفراغ قيمة/احتمال مجهول لا صفر؛ القيمة المرجحة مشتقة لا مخزنة."));

            tables.Add(T(Plan4Module.Crm, "Plan4CrmFollowUps",
                "مهام متابعة الفرص بموعدها وإنجازها",
                "CrmFollowUp",
                new[]
                {
                    Id(), Big("OpportunityId"), Txt("FollowUpId", 64),
                    Txt("Title", 300), Dt("DueDate"),
                    Dt("CompletedDate", nullable: true),
                    Txt("OwnerName", 200, nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4CrmFollowUps_Opportunity",
                        "OpportunityId", "Plan4CrmOpportunities",
                        Plan4DeleteBehavior.Cascade)
                },
                new[]
                {
                    Ix("UX_Plan4CrmFollowUps_Opportunity_FollowUpId",
                        new[] { "OpportunityId", "FollowUpId" },
                        unique: true),
                    Ix("IX_Plan4CrmFollowUps_Open_Due",
                        new[] { "DueDate", "OpportunityId" },
                        filter: "\"CompletedDate\" IS NULL")
                }));

            tables.Add(T(Plan4Module.Crm,
                "Plan4CrmOpportunityStageChanges",
                "سجل انتقالات مرحلة الفرصة وإعادة فتحها للتدقيق",
                "CrmPipelineLogic.Transition",
                new[]
                {
                    Id(), Big("OpportunityId"), Int("FromStage"),
                    Int("ToStage"), Bool("IsReopen"),
                    Ts("ChangedAtUtc"),
                    Txt("ChangedByRef", 128, nullable: true),
                    Txt("Reason", 500, nullable: true)
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4CrmOpportunityStageChanges_Opportunity",
                        "OpportunityId", "Plan4CrmOpportunities",
                        Plan4DeleteBehavior.Cascade)
                },
                new[]
                {
                    Ix("IX_Plan4CrmOpportunityStageChanges_Opportunity_At",
                        new[] { "OpportunityId", "ChangedAtUtc" })
                }));

            tables.Add(T(Plan4Module.Crm, "Plan4CrmOffers",
                "عروض الأسعار المرتبطة بفرصة وحالتها وتحويلها لعقد",
                "CrmOffer",
                new[]
                {
                    Id(), Co(), Txt("OfferId", 64),
                    Txt("Number", 64, nullable: true),
                    Big("OpportunityId", nullable: true),
                    Txt("ClientName", 200, nullable: true),
                    Txt("ClientRef", 128, nullable: true), Int("Status"),
                    Txt("Currency", 8, nullable: true),
                    Dt("IssueDate", nullable: true),
                    Dt("ValidUntil", nullable: true),
                    Pct("DiscountPercent", nullable: true),
                    Money("DiscountAmount", nullable: true),
                    Pct("TaxPercent", nullable: true),
                    BigTxt("Terms", nullable: true),
                    Txt("ConvertedContractRef", 128, nullable: true),
                    Ts("ConvertedAtUtc", nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    CompanyFk("Plan4CrmOffers"),
                    Fk("FK_Plan4CrmOffers_Opportunity", "OpportunityId",
                        "Plan4CrmOpportunities",
                        Plan4DeleteBehavior.SetNull)
                },
                new[]
                {
                    Ix("UX_Plan4CrmOffers_Company_OfferId",
                        new[] { "CompanyId", "OfferId" }, unique: true),
                    Ix("UX_Plan4CrmOffers_Company_Number",
                        new[] { "CompanyId", "Number" }, unique: true,
                        filter: "\"Number\" IS NOT NULL"),
                    Ix("IX_Plan4CrmOffers_Company_Status_ValidUntil",
                        new[] { "CompanyId", "Status", "ValidUntil" }),
                    Ix("IX_Plan4CrmOffers_Opportunity",
                        new[] { "OpportunityId" },
                        filter: "\"OpportunityId\" IS NOT NULL")
                },
                new[]
                {
                    Ck("CK_Plan4CrmOffers_PercentRanges",
                        "(\"DiscountPercent\" IS NULL OR " +
                        "(\"DiscountPercent\" >= 0 AND \"DiscountPercent\" <= 100)) " +
                        "AND (\"TaxPercent\" IS NULL OR " +
                        "(\"TaxPercent\" >= 0 AND \"TaxPercent\" <= 100))"),
                    Ck("CK_Plan4CrmOffers_DiscountAmount",
                        "\"DiscountAmount\" IS NULL OR \"DiscountAmount\" >= 0"),
                    Ck("CK_Plan4CrmOffers_ValidityDates",
                        "\"IssueDate\" IS NULL OR \"ValidUntil\" IS NULL OR " +
                        "\"ValidUntil\" >= \"IssueDate\""),
                    Ck("CK_Plan4CrmOffers_Converted",
                        "\"Status\" <> 5 OR \"ConvertedContractRef\" IS NOT NULL")
                },
                "الفراغ خصم/ضريبة غير محدد لا صفر؛ مسودة العقد المحولة لا تُخزن نسخة ثانية."));

            tables.Add(T(Plan4Module.Crm, "Plan4CrmOfferLines",
                "بنود عرض السعر بكمية وسعر اختياريين كما أُدخلا",
                "CrmOfferLine",
                new[]
                {
                    Id(), Big("OfferId"), Int("LineNumber"),
                    Txt("Description", 500),
                    Qty("Quantity", nullable: true),
                    Txt("Unit", 32, nullable: true),
                    Money("UnitPrice", nullable: true)
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4CrmOfferLines_Offer", "OfferId",
                        "Plan4CrmOffers", Plan4DeleteBehavior.Cascade)
                },
                new[]
                {
                    Ix("UX_Plan4CrmOfferLines_Offer_Line",
                        new[] { "OfferId", "LineNumber" }, unique: true)
                },
                new[]
                {
                    Ck("CK_Plan4CrmOfferLines_Values",
                        "(Quantity IS NULL OR Quantity >= 0) AND " +
                        "(\"UnitPrice\" IS NULL OR \"UnitPrice\" >= 0)")
                }));

            // ================= ETA =================
            tables.Add(T(Plan4Module.Eta, "Plan4EtaDocuments",
                "مستندات الفاتورة الإلكترونية بدورة حياتها ومراجع توقيعها وإرسالها",
                "EtaDocument",
                new[]
                {
                    GuidCol("Id"), Co(), Txt("InternalId", 128),
                    Int("Kind"), Money("TotalAmount"),
                    Txt("PayloadHash", 128),
                    BigTxt("PayloadJson", nullable: true),
                    Int("Status"), Int("Version"),
                    Txt("SignatureReference", 256, nullable: true),
                    Txt("SubmissionReference", 256, nullable: true),
                    Txt("SubmissionIdempotencyKey", 128, nullable: true),
                    Txt("EtaUuid", 64, nullable: true),
                    BigTxt("RejectionReason", nullable: true),
                    Int("SubmissionAttempts"),
                    GuidCol("OriginalDocumentId", nullable: true),
                    Txt("SourceInvoiceRef", 128, nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    CompanyFk("Plan4EtaDocuments"),
                    Fk("FK_Plan4EtaDocuments_Original",
                        "OriginalDocumentId", "Plan4EtaDocuments")
                },
                new[]
                {
                    Ix("UX_Plan4EtaDocuments_Company_InternalId",
                        new[] { "CompanyId", "InternalId" },
                        unique: true),
                    Ix("UX_Plan4EtaDocuments_EtaUuid",
                        new[] { "EtaUuid" }, unique: true,
                        filter: "\"EtaUuid\" IS NOT NULL"),
                    Ix("UX_Plan4EtaDocuments_SubmissionKey",
                        new[] { "CompanyId", "SubmissionIdempotencyKey" },
                        unique: true,
                        filter: "\"SubmissionIdempotencyKey\" IS NOT NULL"),
                    Ix("IX_Plan4EtaDocuments_Company_Status_Kind",
                        new[] { "CompanyId", "Status", "Kind" }),
                    Ix("IX_Plan4EtaDocuments_Original_Status",
                        new[] { "OriginalDocumentId", "Status" },
                        filter: "\"OriginalDocumentId\" IS NOT NULL")
                },
                new[]
                {
                    Ck("CK_Plan4EtaDocuments_Total", "TotalAmount > 0"),
                    Ck("CK_Plan4EtaDocuments_VersionAttempts",
                        "\"Version\" >= 1 AND \"SubmissionAttempts\" >= 0"),
                    Ck("CK_Plan4EtaDocuments_AcceptedUuid",
                        "\"Status\" <> 3 OR \"EtaUuid\" IS NOT NULL"),
                    Ck("CK_Plan4EtaDocuments_RejectedReason",
                        "\"Status\" <> 4 OR \"RejectionReason\" IS NOT NULL"),
                    Ck("CK_Plan4EtaDocuments_CreditNoteOriginal",
                        "\"Kind\" <> 1 OR \"OriginalDocumentId\" IS NOT NULL")
                },
                "التوقيع نفسه لا يُخزن؛ مرجعه الخارجي فقط. سقف الإشعار الدائن فحص مجموع بالخدمة."));

            tables.Add(T(Plan4Module.Eta, "Plan4EtaDocumentTransitions",
                "سجل انتقالات حالة مستند ETA للتدقيق الداخلي",
                "EtaTransitionRecord",
                new[]
                {
                    Id(), GuidCol("DocumentId"), Int("Sequence"),
                    Int("FromStatus"), Int("ToStatus"), Ts("AtUtc"),
                    Txt("Note", 500),
                    Txt("ActorRef", 128, nullable: true)
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4EtaDocumentTransitions_Document",
                        "DocumentId", "Plan4EtaDocuments",
                        Plan4DeleteBehavior.Cascade)
                },
                new[]
                {
                    Ix("UX_Plan4EtaDocumentTransitions_Document_Sequence",
                        new[] { "DocumentId", "Sequence" }, unique: true)
                }));

            tables.Add(T(Plan4Module.Eta, "Plan4EtaSubmissionReceipts",
                "إيصالات بدء إرسال ETA لمنع تكرار نفس الإرسال بمفتاح عدم تكرار",
                "EtaSubmissionReceipt",
                new[]
                {
                    GuidCol("LocalReceiptId"), Co(),
                    GuidCol("DocumentId", nullable: true),
                    Txt("IdempotencyKey", 128), Txt("InternalId", 128),
                    Txt("PayloadHash", 128), Ts("RecordedAtUtc"),
                    Int("Status"),
                    Txt("EtaUuid", 64, nullable: true),
                    BigTxt("RejectionReason", nullable: true),
                    Ts("CompletedAtUtc", nullable: true)
                },
                new[] { "LocalReceiptId" },
                new[]
                {
                    CompanyFk("Plan4EtaSubmissionReceipts"),
                    Fk("FK_Plan4EtaSubmissionReceipts_Document",
                        "DocumentId", "Plan4EtaDocuments",
                        Plan4DeleteBehavior.SetNull)
                },
                new[]
                {
                    Ix("UX_Plan4EtaSubmissionReceipts_IdempotencyKey",
                        new[] { "CompanyId", "IdempotencyKey" },
                        unique: true),
                    Ix("IX_Plan4EtaSubmissionReceipts_Internal_Payload",
                        new[] { "CompanyId", "InternalId",
                            "PayloadHash" }),
                    Ix("IX_Plan4EtaSubmissionReceipts_Status_Recorded",
                        new[] { "Status", "RecordedAtUtc" })
                },
                new[]
                {
                    Ck("CK_Plan4EtaSubmissionReceipts_Outcome",
                        "(\"Status\" = 1 AND \"EtaUuid\" IS NOT NULL) OR " +
                        "(\"Status\" = 2 AND \"RejectionReason\" IS NOT NULL) OR " +
                        "Status = 0")
                }));

            // ================= HR =================
            tables.Add(T(Plan4Module.Hr, "Plan4HrPayrollRuns",
                "مسيّرات رواتب الفترات بحالتها واعتمادها",
                "PayrollRunSummary (PeriodLabel)",
                new[]
                {
                    Id(), Co(), Txt("PeriodLabel", 64),
                    Dt("PeriodFrom", nullable: true),
                    Dt("PeriodTo", nullable: true), Int("Status"),
                    Txt("ApprovedByRef", 128, nullable: true),
                    Ts("ApprovedAtUtc", nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4HrPayrollRuns") },
                new[]
                {
                    Ix("UX_Plan4HrPayrollRuns_Company_Period",
                        new[] { "CompanyId", "PeriodLabel" },
                        unique: true)
                },
                new[]
                {
                    Ck("CK_Plan4HrPayrollRuns_PeriodDates",
                        "\"PeriodFrom\" IS NULL OR \"PeriodTo\" IS NULL OR " +
                        "\"PeriodTo\" >= \"PeriodFrom\"")
                },
                "الحالة (مسودة/معتمد/مدفوع) قرار حفظ لاحق؛ الأساس يحسب فقط."));

            tables.Add(T(Plan4Module.Hr, "Plan4HrPayslips",
                "قسائم رواتب الموظفين بإجمالياتها المحسوبة لقطة عند الإصدار",
                "Payslip",
                new[]
                {
                    Id(), Big("PayrollRunId"), Txt("EmployeeRef", 128),
                    Txt("EmployeeName", 200), Money("BaseSalary"),
                    Money("TotalEarnings"), Money("GrossPay"),
                    Money("TotalDeductions"), Money("NetPay"),
                    Money("TotalEmployerCosts"),
                    Money("TotalEmploymentCost"), Rv(), Created(),
                    Updated()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4HrPayslips_Run", "PayrollRunId",
                        "Plan4HrPayrollRuns",
                        Plan4DeleteBehavior.Cascade)
                },
                new[]
                {
                    Ix("UX_Plan4HrPayslips_Run_Employee",
                        new[] { "PayrollRunId", "EmployeeRef" },
                        unique: true),
                    Ix("IX_Plan4HrPayslips_Employee",
                        new[] { "EmployeeRef" })
                },
                new[]
                {
                    Ck("CK_Plan4HrPayslips_Totals",
                        "\"GrossPay\" = \"BaseSalary\" + \"TotalEarnings\" AND " +
                        "\"NetPay\" = \"GrossPay\" - \"TotalDeductions\" AND " +
                        "TotalEmploymentCost = GrossPay + " +
                        "TotalEmployerCosts"),
                    Ck("CK_Plan4HrPayslips_NonNegativeParts",
                        "\"BaseSalary\" >= 0 AND \"TotalEarnings\" >= 0 AND " +
                        "\"TotalDeductions\" >= 0 AND " +
                        "\"TotalEmployerCosts\" >= 0")
                },
                "الصافي السالب ممكن حسابيًا ويظهر كما هو؛ الاعتماد يرفضه بالخدمة."));

            tables.Add(T(Plan4Module.Hr, "Plan4HrPayslipLines",
                "بنود القسيمة المدخلة صراحة: ثابت أو نسبة بأساسها، بقيمتها المحسوبة",
                "PayrollLine",
                new[]
                {
                    Id(), Big("PayslipId"), Int("LineNumber"),
                    Txt("Label", 200), Int("Kind"),
                    Money("FixedAmount", nullable: true),
                    Pct("Percent", nullable: true),
                    Money("PercentBaseAmount", nullable: true),
                    Money("ComputedAmount")
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4HrPayslipLines_Payslip", "PayslipId",
                        "Plan4HrPayslips", Plan4DeleteBehavior.Cascade)
                },
                new[]
                {
                    Ix("UX_Plan4HrPayslipLines_Payslip_Line",
                        new[] { "PayslipId", "LineNumber" },
                        unique: true),
                    Ix("UX_Plan4HrPayslipLines_Payslip_Label_Kind",
                        new[] { "PayslipId", "Label", "Kind" },
                        unique: true)
                },
                new[]
                {
                    Ck("CK_Plan4HrPayslipLines_FixedXorPercent",
                        "(\"FixedAmount\" IS NOT NULL AND \"Percent\" IS NULL AND " +
                        "\"PercentBaseAmount\" IS NULL) OR " +
                        "(\"FixedAmount\" IS NULL AND \"Percent\" IS NOT NULL AND " +
                        "\"PercentBaseAmount\" IS NOT NULL)"),
                    Ck("CK_Plan4HrPayslipLines_Values",
                        "(\"FixedAmount\" IS NULL OR \"FixedAmount\" >= 0) AND " +
                        "(\"Percent\" IS NULL OR (\"Percent\" >= 0 AND " +
                        "\"Percent\" <= 100)) AND " +
                        "(\"PercentBaseAmount\" IS NULL OR " +
                        "\"PercentBaseAmount\" >= 0) AND \"ComputedAmount\" >= 0")
                },
                "لا بند يولّده النظام: لا تأمينات ولا ضرائب بنسبة مفترضة."));

            tables.Add(T(Plan4Module.Hr, "Plan4HrWorkCalendars",
                "تقاويم العمل: أيام العطلة الأسبوعية مدخلة صراحة بقناع أيام",
                "LeaveLogic (weekendDays)",
                new[]
                {
                    Id(), Co(), Txt("Name", 128), Int("WeekendDaysMask"),
                    Dt("EffectiveFrom"), Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4HrWorkCalendars") },
                new[]
                {
                    Ix("UX_Plan4HrWorkCalendars_Company_Name_From",
                        new[] { "CompanyId", "Name", "EffectiveFrom" },
                        unique: true)
                },
                new[]
                {
                    Ck("CK_Plan4HrWorkCalendars_WeekendMask",
                        "\"WeekendDaysMask\" >= 0 AND \"WeekendDaysMask\" <= 127")
                },
                "القناع بت لكل DayOfWeek؛ لا افتراض لعطلة أسبوعية في الكود."));

            tables.Add(T(Plan4Module.Hr, "Plan4HrHolidays",
                "العطلات الرسمية المدخلة لكل تقويم عمل",
                "LeaveLogic (holidays)",
                new[]
                {
                    Id(), Big("WorkCalendarId"), Dt("HolidayDate"),
                    Txt("Name", 200, nullable: true)
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4HrHolidays_Calendar", "WorkCalendarId",
                        "Plan4HrWorkCalendars",
                        Plan4DeleteBehavior.Cascade)
                },
                new[]
                {
                    Ix("UX_Plan4HrHolidays_Calendar_Date",
                        new[] { "WorkCalendarId", "HolidayDate" },
                        unique: true)
                }));

            tables.Add(T(Plan4Module.Hr, "Plan4HrLeavePolicies",
                "سياسات إجازة كل موظف ونوع بأرقامها المدخلة صراحة",
                "LeavePolicy",
                new[]
                {
                    Id(), Co(), Txt("EmployeeRef", 128), Int("LeaveType"),
                    Dt("EffectiveFrom"), Dt("EffectiveTo", nullable: true),
                    Qty("OpeningBalanceDays"), Qty("EntitlementDays"),
                    Qty("CarriedOverDays"),
                    Qty("CarryOverCapDays", nullable: true),
                    Bool("AllowNegativeBalance"),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4HrLeavePolicies") },
                new[]
                {
                    Ix("UX_Plan4HrLeavePolicies_Employee_Type_From",
                        new[] { "CompanyId", "EmployeeRef", "LeaveType",
                            "EffectiveFrom" }, unique: true)
                },
                new[]
                {
                    Ck("CK_Plan4HrLeavePolicies_Days",
                        "\"EntitlementDays\" >= 0 AND \"CarriedOverDays\" >= 0 " +
                        "AND (\"CarryOverCapDays\" IS NULL OR " +
                        "\"CarryOverCapDays\" >= 0)"),
                    Ck("CK_Plan4HrLeavePolicies_Dates",
                        "\"EffectiveTo\" IS NULL OR \"EffectiveTo\" >= \"EffectiveFrom\"")
                },
                "الرصيد المتاح مشتق من السياسة والطلبات المعتمدة، لا عمود مخزن."));

            tables.Add(T(Plan4Module.Hr, "Plan4HrLeaveRequests",
                "طلبات الإجازة شاملة الطرفين بأنصاف أيامها وقرار اعتمادها",
                "LeaveRequest",
                new[]
                {
                    Id(), Co(), Txt("RequestId", 64),
                    Txt("EmployeeRef", 128), Int("LeaveType"),
                    Dt("FromDate"), Dt("ToDate"), Int("Status"),
                    Bool("HalfDayAtStart"), Bool("HalfDayAtEnd"),
                    Qty("RequestedWorkingDays", nullable: true),
                    Txt("DecidedByRef", 128, nullable: true),
                    Ts("DecidedAtUtc", nullable: true),
                    Txt("DecisionReason", 500, nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4HrLeaveRequests") },
                new[]
                {
                    Ix("UX_Plan4HrLeaveRequests_Company_RequestId",
                        new[] { "CompanyId", "RequestId" },
                        unique: true),
                    Ix("IX_Plan4HrLeaveRequests_Employee_Range",
                        new[] { "CompanyId", "EmployeeRef", "FromDate",
                            "ToDate" }),
                    Ix("IX_Plan4HrLeaveRequests_Company_Status_From",
                        new[] { "CompanyId", "Status", "FromDate" })
                },
                new[]
                {
                    Ck("CK_Plan4HrLeaveRequests_Dates",
                        "\"ToDate\" >= \"FromDate\""),
                    Ck("CK_Plan4HrLeaveRequests_WorkingDays",
                        "\"RequestedWorkingDays\" IS NULL OR " +
                        "\"RequestedWorkingDays\" >= 0")
                },
                "التداخل مع معتمدة وكفاية الرصيد فحصا خدمة عند الاعتماد."));

            tables.Add(T(Plan4Module.Hr, "Plan4HrTimesheetEntries",
                "سجلات ساعات المهندسين بتصنيفها ومشروعها وسعر فوترتها المدخل",
                "HrTimesheetEntry",
                new[]
                {
                    Id(), Co(), Txt("EntryId", 64),
                    Txt("EmployeeRef", 128), Dt("EntryDate"),
                    Txt("ProjectRef", 128, nullable: true),
                    Int("Category"), Qty("Hours"),
                    Money("BillingRate", nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4HrTimesheetEntries") },
                new[]
                {
                    Ix("UX_Plan4HrTimesheetEntries_Company_EntryId",
                        new[] { "CompanyId", "EntryId" }, unique: true),
                    Ix("IX_Plan4HrTimesheetEntries_Employee_Date",
                        new[] { "CompanyId", "EmployeeRef",
                            "EntryDate" }),
                    Ix("IX_Plan4HrTimesheetEntries_Project_Date",
                        new[] { "ProjectRef", "EntryDate" },
                        filter: "\"ProjectRef\" IS NOT NULL")
                },
                new[]
                {
                    Ck("CK_Plan4HrTimesheetEntries_Hours",
                        "\"Hours\" > 0 AND \"Hours\" <= 24"),
                    Ck("CK_Plan4HrTimesheetEntries_BillableProject",
                        "\"Category\" <> 0 OR \"ProjectRef\" IS NOT NULL"),
                    Ck("CK_Plan4HrTimesheetEntries_BillingRate",
                        "(\"BillingRate\" IS NULL OR \"BillingRate\" >= 0) AND " +
                        "(\"Category\" = 0 OR \"BillingRate\" IS NULL)")
                },
                "Category=0 هو Billable. مجموع ساعات اليوم ≤ 24 فحص خدمة."));

            tables.Add(T(Plan4Module.Hr, "Plan4HrEngineerCapacities",
                "طاقة كل مهندس وتكلفة توظيفه لفترة، مدخلتين صراحة",
                "EngineerCapacity",
                new[]
                {
                    Id(), Co(), Txt("EmployeeRef", 128),
                    Txt("EmployeeName", 200), Txt("PeriodLabel", 64),
                    Dt("PeriodFrom", nullable: true),
                    Dt("PeriodTo", nullable: true), Qty("CapacityHours"),
                    Money("EmploymentCost"), Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4HrEngineerCapacities") },
                new[]
                {
                    Ix("UX_Plan4HrEngineerCapacities_Employee_Period",
                        new[] { "CompanyId", "EmployeeRef",
                            "PeriodLabel" }, unique: true)
                },
                new[]
                {
                    Ck("CK_Plan4HrEngineerCapacities_Values",
                        "\"CapacityHours\" > 0 AND \"EmploymentCost\" >= 0")
                },
                "الاستغلال وتكلفة الساعة مشتقان؛ لا افتراض لساعات يوم أو فترة."));

            // ================= ضبط الموقع =================
            tables.Add(T(Plan4Module.SiteControl, "Plan4SiteControlItems",
                "بنود RFI وملاحظات الموقع بدورة حياتها ومسؤولها ومحققها",
                "SiteControlItem",
                new[]
                {
                    GuidCol("Id"), Co(), Txt("Code", 32), Int("Kind"),
                    Txt("ProjectRef", 128), Txt("Title", 300),
                    BigTxt("Description", nullable: true),
                    Txt("Location", 300, nullable: true),
                    Txt("RaisedBy", 200), Txt("Responsible", 200),
                    Txt("Verifier", 200),
                    Txt("EscalationTo", 200, nullable: true),
                    Dt("DueDate"), Int("Priority"), Int("Status"),
                    Int("EvidenceBaseline"), Int("RejectionCount"),
                    Int("ReopenCount"),
                    Ts("ClosedAtUtc", nullable: true),
                    Txt("ClosedBy", 200, nullable: true),
                    BigTxt("ClosureNote", nullable: true),
                    Txt("CancelReason", 500, nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4SiteControlItems") },
                new[]
                {
                    Ix("UX_Plan4SiteControlItems_Company_Kind_Code",
                        new[] { "CompanyId", "Kind", "Code" },
                        unique: true),
                    Ix("IX_Plan4SiteControlItems_Project_Status_Due",
                        new[] { "CompanyId", "ProjectRef", "Status",
                            "DueDate" }),
                    Ix("IX_Plan4SiteControlItems_Responsible_Status_Due",
                        new[] { "Responsible", "Status", "DueDate" }),
                    Ix("IX_Plan4SiteControlItems_Verifier_Status",
                        new[] { "Verifier", "Status" })
                },
                new[]
                {
                    Ck("CK_Plan4SiteControlItems_VerifierNotResponsible",
                        "Verifier <> Responsible"),
                    Ck("CK_Plan4SiteControlItems_Counters",
                        "\"EvidenceBaseline\" >= 0 AND \"RejectionCount\" >= 0 " +
                        "AND \"ReopenCount\" >= 0"),
                    Ck("CK_Plan4SiteControlItems_ClosedFields",
                        "\"Status\" <> 4 OR (\"ClosedAtUtc\" IS NOT NULL AND " +
                        "\"ClosedBy\" IS NOT NULL)"),
                    Ck("CK_Plan4SiteControlItems_CancelReason",
                        "\"Status\" <> 5 OR \"CancelReason\" IS NOT NULL")
                },
                "الكود تسلسلي لكل نوع من جدول الترقيم ولا يُعاد استعماله."));

            tables.Add(T(Plan4Module.SiteControl, "Plan4SiteControlEvidence",
                "أدلة البند بمراجعها المعتمة وترتيبها داخل البند",
                "SiteEvidence",
                new[]
                {
                    GuidCol("Id"), GuidCol("ItemId"),
                    Int("EvidenceNumber"), Int("Kind"),
                    Txt("Reference", 512),
                    Txt("Description", 500, nullable: true),
                    Txt("AddedBy", 200), Ts("AddedAtUtc")
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4SiteControlEvidence_Item", "ItemId",
                        "Plan4SiteControlItems")
                },
                new[]
                {
                    Ix("UX_Plan4SiteControlEvidence_Item_Number",
                        new[] { "ItemId", "EvidenceNumber" },
                        unique: true),
                    Ix("IX_Plan4SiteControlEvidence_Item_Added",
                        new[] { "ItemId", "AddedAtUtc" })
                },
                new[]
                {
                    Ck("CK_Plan4SiteControlEvidence_Number",
                        "\"EvidenceNumber\" >= 1")
                },
                "EvidenceNumber يجعل حد EvidenceBaseline قابلًا للفحص بعد الحفظ."));

            tables.Add(T(Plan4Module.SiteControl, "Plan4SiteControlHistory",
                "سجل تدقيق البند: يُضاف إليه ولا يُعدَّل",
                "SiteControlHistoryEntry",
                new[]
                {
                    Id(), GuidCol("ItemId"), Int("Sequence"),
                    Ts("AtUtc"), Txt("Actor", 200), Int("Action"),
                    Int("FromStatus"), Int("ToStatus"),
                    Txt("Note", 1000, nullable: true)
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4SiteControlHistory_Item", "ItemId",
                        "Plan4SiteControlItems")
                },
                new[]
                {
                    Ix("UX_Plan4SiteControlHistory_Item_Sequence",
                        new[] { "ItemId", "Sequence" }, unique: true)
                }));

            tables.Add(T(Plan4Module.SiteControl,
                "Plan4SiteEscalationOutbox",
                "إشعارات تصعيد المتأخرات الجاهزة للإرسال بمفتاح منع تكرار",
                "SiteEscalationNotice",
                new[]
                {
                    Id(), GuidCol("ItemId"), Int("Level"),
                    Int("DaysOverdue"), Dt("DueDate"),
                    Txt("NotifyPerson", 200), BigTxt("Message"),
                    Txt("DedupeKey", 256), Ts("CreatedAtUtc"),
                    Ts("SentAtUtc", nullable: true), Rv()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4SiteEscalationOutbox_Item", "ItemId",
                        "Plan4SiteControlItems")
                },
                new[]
                {
                    Ix("UX_Plan4SiteEscalationOutbox_DedupeKey",
                        new[] { "DedupeKey" }, unique: true),
                    Ix("IX_Plan4SiteEscalationOutbox_Unsent",
                        new[] { "CreatedAtUtc" },
                        filter: "\"SentAtUtc\" IS NULL")
                },
                new[]
                {
                    Ck("CK_Plan4SiteEscalationOutbox_Level",
                        "\"Level\" >= 1 AND \"DaysOverdue\" >= 1")
                },
                "الإرسال نفسه طبقة لاحقة؛ الصندوق يمنع تكرار نفس التصعيد."));

            // ================= المالية =================
            tables.Add(T(Plan4Module.Finance, "Plan4FinanceCommitments",
                "الالتزامات قبل الفاتورة باتجاهها وعملتها ومجاميعها القابلة لإعادة البناء",
                "Plan4CommitmentInput",
                new[]
                {
                    Id(), Co(), Txt("CommitmentId", 64), Int("Direction"),
                    Txt("PartyRef", 128, nullable: true),
                    Txt("PartyName", 200), Txt("Currency", 8),
                    Money("CommittedAmount"), Money("InvoicedAmount"),
                    Money("PaidAmount"),
                    Txt("SourceRef", 128, nullable: true),
                    Ts("LastSyncedAtUtc", nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4FinanceCommitments") },
                new[]
                {
                    Ix("UX_Plan4FinanceCommitments_Company_Direction_Id",
                        new[] { "CompanyId", "Direction",
                            "CommitmentId" }, unique: true),
                    Ix("IX_Plan4FinanceCommitments_Direction_Currency_Party",
                        new[] { "CompanyId", "Direction", "Currency",
                            "PartyRef" })
                },
                new[]
                {
                    Ck("CK_Plan4FinanceCommitments_Amounts",
                        "\"CommittedAmount\" >= 0 AND \"InvoicedAmount\" >= 0 " +
                        "AND \"PaidAmount\" >= 0")
                },
                "الحالة والعلامات والمتبقي مشتقة؛ الفوترة الزائدة والدفعة المقدمة واقع يظهر لا يُرفض."));

            tables.Add(T(Plan4Module.Finance,
                "Plan4FinanceCommitmentMovements",
                "حركات الالتزام (فوترة/سداد/تسوية) مصدر حقيقة مجاميعه",
                "Plan4CommitmentLedger (مدخلات مرحّلة)",
                new[]
                {
                    Id(), Big("CommitmentId"), Int("Kind"),
                    Money("Amount"), Dt("MovementDate"),
                    Txt("SourceDocumentRef", 128, nullable: true),
                    Txt("IdempotencyKey", 128, nullable: true),
                    Created()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4FinanceCommitmentMovements_Commitment",
                        "CommitmentId", "Plan4FinanceCommitments")
                },
                new[]
                {
                    Ix("IX_Plan4FinanceCommitmentMovements_Commitment_Date",
                        new[] { "CommitmentId", "MovementDate" }),
                    Ix("UX_Plan4FinanceCommitmentMovements_Idempotency",
                        new[] { "CommitmentId", "IdempotencyKey" },
                        unique: true, filter: "\"IdempotencyKey\" IS NOT NULL")
                },
                new[]
                {
                    Ck("CK_Plan4FinanceCommitmentMovements_Amount",
                        "\"Amount\" <> 0")
                },
                "المبلغ موقّع للتسويات العكسية؛ المجاميع على الالتزام ذاكرة تُعاد بناؤها منها."));

            tables.Add(T(Plan4Module.Finance, "Plan4FinanceOpenItems",
                "البنود المفتوحة (فواتير/مستخلصات) لأعمار المدينين والدائنين",
                "Plan4OpenItemInput",
                new[]
                {
                    Id(), Co(), Txt("OpenItemId", 64), Int("Direction"),
                    Txt("PartyRef", 128, nullable: true),
                    Txt("PartyName", 200), Txt("Currency", 8),
                    Dt("InvoiceDate"), Dt("DueDate"),
                    Money("OriginalAmount"), Money("PaidAmount"),
                    Big("CommitmentId", nullable: true),
                    Txt("SourceDocumentRef", 128, nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[]
                {
                    CompanyFk("Plan4FinanceOpenItems"),
                    Fk("FK_Plan4FinanceOpenItems_Commitment",
                        "CommitmentId", "Plan4FinanceCommitments",
                        Plan4DeleteBehavior.SetNull)
                },
                new[]
                {
                    Ix("UX_Plan4FinanceOpenItems_Company_Direction_Id",
                        new[] { "CompanyId", "Direction", "OpenItemId" },
                        unique: true),
                    Ix("IX_Plan4FinanceOpenItems_Direction_Currency_Due",
                        new[] { "CompanyId", "Direction", "Currency",
                            "DueDate" }),
                    Ix("IX_Plan4FinanceOpenItems_Party_Due",
                        new[] { "PartyRef", "DueDate" },
                        filter: "\"PartyRef\" IS NOT NULL")
                },
                new[]
                {
                    Ck("CK_Plan4FinanceOpenItems_Amounts",
                        "\"OriginalAmount\" >= 0 AND \"PaidAmount\" >= 0")
                },
                "شرائح الأعمار تقرير مشتق بحدود قابلة للضبط، لا جدول. السداد الزائد رصيد دائن يظهر."));

            tables.Add(T(Plan4Module.Finance,
                "Plan4FinanceOpenItemAllocations",
                "تخصيص سدادات لبند مفتوح بعينه لا لإجمالي الطرف",
                "Plan4OpenItemInput.PaidAmount",
                new[]
                {
                    Id(), Big("OpenItemId"), Money("Amount"),
                    Dt("AllocationDate"),
                    Txt("PaymentRef", 128, nullable: true),
                    Txt("IdempotencyKey", 128, nullable: true),
                    Created()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4FinanceOpenItemAllocations_OpenItem",
                        "OpenItemId", "Plan4FinanceOpenItems")
                },
                new[]
                {
                    Ix("IX_Plan4FinanceOpenItemAllocations_OpenItem_Date",
                        new[] { "OpenItemId", "AllocationDate" }),
                    Ix("UX_Plan4FinanceOpenItemAllocations_Idempotency",
                        new[] { "OpenItemId", "IdempotencyKey" },
                        unique: true, filter: "\"IdempotencyKey\" IS NOT NULL")
                },
                new[]
                {
                    Ck("CK_Plan4FinanceOpenItemAllocations_Amount",
                        "\"Amount\" <> 0")
                }));

            tables.Add(T(Plan4Module.Finance, "Plan4FinanceRetentions",
                "بنود احتجاز ضمان الأعمال باتجاهها وتاريخ إفراجها وسقفها التراكمي",
                "Plan4RetentionInput",
                new[]
                {
                    Id(), Co(), Txt("RetentionId", 64), Int("Direction"),
                    Txt("PartyRef", 128, nullable: true),
                    Txt("PartyName", 200), Txt("Currency", 8),
                    Money("WithheldAmount"), Money("ReleasedAmount"),
                    Money("ForfeitedAmount"), Dt("ReleaseDueDate"),
                    Txt("ContractRef", 128, nullable: true),
                    Pct("RetentionPercent", nullable: true),
                    Money("CumulativeCapAmount", nullable: true),
                    Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4FinanceRetentions") },
                new[]
                {
                    Ix("UX_Plan4FinanceRetentions_Company_Direction_Id",
                        new[] { "CompanyId", "Direction",
                            "RetentionId" }, unique: true),
                    Ix("IX_Plan4FinanceRetentions_Direction_Currency_Due",
                        new[] { "CompanyId", "Direction", "Currency",
                            "ReleaseDueDate" })
                },
                new[]
                {
                    Ck("CK_Plan4FinanceRetentions_Amounts",
                        "\"WithheldAmount\" >= 0 AND \"ReleasedAmount\" >= 0 " +
                        "AND \"ForfeitedAmount\" >= 0"),
                    Ck("CK_Plan4FinanceRetentions_PercentCap",
                        "(\"RetentionPercent\" IS NULL OR " +
                        "(\"RetentionPercent\" >= 0 AND " +
                        "\"RetentionPercent\" <= 100)) AND " +
                        "(\"CumulativeCapAmount\" IS NULL OR " +
                        "\"CumulativeCapAmount\" >= 0)")
                },
                "المتبقي والمستحق للإفراج والحالة مشتقة عند تاريخ القياس."));

            tables.Add(T(Plan4Module.Finance,
                "Plan4FinanceRetentionMovements",
                "حركات الاحتجاز: احتجاز/إفراج/مصادرة نهائية بمستنداتها",
                "Plan4RetentionLedger (مدخلات مرحّلة)",
                new[]
                {
                    Id(), Big("RetentionId"), Int("Kind"),
                    Money("Amount"), Dt("MovementDate"),
                    Txt("SourceDocumentRef", 128, nullable: true),
                    Txt("IdempotencyKey", 128, nullable: true),
                    Created()
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4FinanceRetentionMovements_Retention",
                        "RetentionId", "Plan4FinanceRetentions")
                },
                new[]
                {
                    Ix("IX_Plan4FinanceRetentionMovements_Retention_Date",
                        new[] { "RetentionId", "MovementDate" }),
                    Ix("UX_Plan4FinanceRetentionMovements_Idempotency",
                        new[] { "RetentionId", "IdempotencyKey" },
                        unique: true, filter: "\"IdempotencyKey\" IS NOT NULL")
                },
                new[]
                {
                    Ck("CK_Plan4FinanceRetentionMovements_Amount",
                        "\"Amount\" <> 0")
                }));

            tables.Add(T(Plan4Module.Finance, "Plan4FinanceRetentionTranches",
                "شرائح إفراج الاحتجاز المتفق عليها بنسبها وتواريخها",
                "Plan4RetentionTranche",
                new[]
                {
                    Id(), Big("RetentionId"), Int("SortOrder"),
                    Txt("Label", 200), Pct("Percent"), Dt("DueDate"),
                    Money("PlannedAmount", nullable: true)
                },
                new[] { "Id" },
                new[]
                {
                    Fk("FK_Plan4FinanceRetentionTranches_Retention",
                        "RetentionId", "Plan4FinanceRetentions",
                        Plan4DeleteBehavior.Cascade)
                },
                new[]
                {
                    Ix("UX_Plan4FinanceRetentionTranches_Retention_Order",
                        new[] { "RetentionId", "SortOrder" },
                        unique: true),
                    Ix("IX_Plan4FinanceRetentionTranches_Due",
                        new[] { "DueDate" })
                },
                new[]
                {
                    Ck("CK_Plan4FinanceRetentionTranches_Percent",
                        "\"Percent\" > 0 AND \"Percent\" <= 100"),
                    Ck("CK_Plan4FinanceRetentionTranches_PlannedAmount",
                        "\"PlannedAmount\" IS NULL OR \"PlannedAmount\" >= 0")
                },
                "مجموع النسب = 100 بالضبط وباقي التقريب على الأخيرة زمنيًا: قاعدة خدمة."));

            // ================= مشترك =================
            tables.Add(T(Plan4Module.Common, "Plan4NumberSequences",
                "تسلسلات ترقيم سنوية لكل نطاق (إيصالات/عكوس/أكواد موقع/قيود)",
                "ترقيم OwnersUnionFundLedger وSiteControlRegister",
                new[]
                {
                    Id(), Co(), Txt("Scope", 128), Int("SequenceYear"),
                    Big("NextValue"), Rv(), Created(), Updated()
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4NumberSequences") },
                new[]
                {
                    Ix("UX_Plan4NumberSequences_Company_Scope_Year",
                        new[] { "CompanyId", "Scope", "SequenceYear" },
                        unique: true)
                },
                new[]
                {
                    Ck("CK_Plan4NumberSequences_NextValue",
                        "\"NextValue\" >= 1")
                },
                "الحجز زيادة ذرية داخل معاملة الإصدار؛ النطاق يشمل الاتحاد/النوع عند الحاجة."));

            tables.Add(T(Plan4Module.Common, "Plan4AuditEvents",
                "سجل تدقيق عام لعمليات Plan4 الحساسة بفاعلها وسببها وبصمتها",
                "تدقيق كل الأساسات عند الربط",
                new[]
                {
                    Id(), Co(), Int("Module"), Txt("EntityType", 128),
                    Txt("EntityId", 128), Txt("Action", 128),
                    Txt("ActorRef", 128, nullable: true),
                    Ts("AtUtc"), Txt("Reason", 1000, nullable: true),
                    Txt("PayloadHash", 128, nullable: true)
                },
                new[] { "Id" },
                new[] { CompanyFk("Plan4AuditEvents") },
                new[]
                {
                    Ix("IX_Plan4AuditEvents_Entity_At",
                        new[] { "CompanyId", "EntityType", "EntityId",
                            "AtUtc" }),
                    Ix("IX_Plan4AuditEvents_Module_At",
                        new[] { "CompanyId", "Module", "AtUtc" })
                },
                null,
                "يُضاف إليه ولا يُعدَّل؛ لا أسرار ولا بيانات شخصية زائدة في البصمة/السبب."));

            return new Plan4PersistencePlanDefinition(tables);
        }
    }
}
