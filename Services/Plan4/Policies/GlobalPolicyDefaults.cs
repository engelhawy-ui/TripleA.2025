namespace SimpleAccountingAppNew.Services.Plan4.Policies
{
    /// <summary>
    /// حزمة الافتراضات العالمية لخطة ٤ (مهام ٣/٤/٥) بأسلوب
    /// البرامج العالمية: البرنامج يأتي بقرارات محسومة افتراضيًا
    /// من معيار/منتج عالمي موثق، قابلة للتعديل بنسخة مؤرخة،
    /// بدل تجميد التنفيذ انتظارًا لتوقيع كل بند. ما لا يحسمه
    /// أي برنامج عالمي عن المكتب (نسب مصرية، ختم، حدود مبلغ،
    /// قيم غرامة، أرصدة موقعة) يبقى مدخلًا مطلوبًا صريحًا
    /// يمنع التفعيل الرسمي حتى يُدخل — لا رقم مخترع ولا توقيع
    /// محاسب مُدّعى.
    /// </summary>
    public static class GlobalPolicyDefaults
    {
        // روابط المصادر كما وردت من بحث الويب 2026-12-28 (رسمية/موثوقة).
        public const string IfrsPrincipalAgentUrl =
            "https://www.ifrs.org/content/dam/ifrs/supporting-implementation/agenda-decisions/2022/principal-versus-agent-software-reseller-may-2022.pdf";
        public const string OdooDeferredRevenueUrl =
            "https://www.odoo.com/documentation/saas-15.1/applications/finance/accounting/receivables/customer_invoices/deferred_revenues.html";
        public const string OdooAnalyticUrl =
            "https://www.odoo.com/forum/help-1/does-odoo-support-divisions-and-or-levels-or-classes-is-what-quickbooks-calls-them-in-the-chart-of-accounts-200139";
        public const string SapPeriodCloseUrl =
            "https://help.sap.com/doc/download_multimedia_ebooks_businessone90_tb1100_04_03_story_html/9.0/en-US/story_content/external_files/B1_90_TB1100_04_03.pdf";
        public const string QuickBooksTaxRateUrl =
            "https://quickbooks.intuit.com/learn-support/en-global/help-article/memorise-transactions/edit-tax-rate-quickbooks-online/L7ivW6TDz_ROW_en";
        public const string XeroTaxUrl =
            "https://central.xero.com/0/article/How-sales-tax-works-in-Xero-GL";
        public const string HoaFundUrl =
            "https://www.condomanager.com/blog/how-to-account-for-reserve-funds-without-commingling/";
        public const string HoaFundReportingUrl =
            "https://echo-ca.org/fund-accounting-vs-equity-method-reporting-which-one-right-you/";

        /// <summary>النسخة الأولى من الحزمة بسريان يختاره المستدعي.</summary>
        public static GlobalPolicyCatalog CreateCatalog(DateOnly effectiveFrom) =>
            new(new[]
            {
                new GlobalPolicyPackVersion(
                    1,
                    effectiveFrom,
                    null,
                    Decisions(),
                    RequiredInputs(),
                    "حزمة افتراضية عالمية أولى لمهام ٣/٤/٥ من خطة ٤ — قابلة للتعديل بنسخة مؤرخة، ولا تغني عن مدخلات المحاسب/المجلس المطلوبة.")
            });

        private static GlobalPolicyDecision D(
            string key, GlobalPolicyArea area, string title,
            string choice, string[] allowed,
            string source, string url, string why,
            bool configurable = true) =>
            new(key, area, title, choice, allowed, source, url, why, configurable);

        public static IReadOnlyList<GlobalPolicyDecision> Decisions() => new[]
        {
            // ---------- المحاسبة (مهمة ٣) ----------
            D("acc.basis", GlobalPolicyArea.Accounting,
                "أساس الدفتر: استحقاق لا نقدي",
                "accrual", new[] { "accrual", "cash" },
                "Odoo Accounting — Deferred revenues", OdooDeferredRevenueUrl,
                "البرامج العالمية تبني الدفتر على الاستحقاق؛ النقدي تقرير تحصيل منفصل لا أساس اعتراف."),
            D("acc.revenue-recognition", GlobalPolicyArea.Accounting,
                "اعتراف الأتعاب عند تحقق التزام الأداء/التقدم",
                "performance-obligation", new[] { "performance-obligation", "on-collection", "on-invoice" },
                "IFRS 15 (IFRS Foundation)", IfrsPrincipalAgentUrl,
                "الإيراد يتبع انتقال السيطرة/الأداء لا الفوترة ولا التحصيل؛ الفوترة لا تلمس الإيراد."),
            D("acc.advance-payment", GlobalPolicyArea.Accounting,
                "الدفعة المقدمة التزام عقد لا إيراد",
                "contract-liability", new[] { "contract-liability", "revenue" },
                "Odoo Accounting — Deferred revenues", OdooDeferredRevenueUrl,
                "المقدم مال مستحق الأداء: التزام بالميزانية حتى يُكتسب، ثم يُعترف به تدريجيًا/دفعة واحدة."),
            D("acc.contract-asset-vs-receivable", GlobalPolicyArea.Accounting,
                "أصل العقد (مشروط) منفصل عن المدين (غير مشروط)",
                "separate", new[] { "separate", "merged-receivable" },
                "IFRS 15 (IFRS Foundation)", IfrsPrincipalAgentUrl,
                "الحق المشروط بغير مرور الوقت أصل عقد؛ يتحول لمدين فقط عندما يصبح غير مشروط."),
            D("acc.pass-through", GlobalPolicyArea.Accounting,
                "المبالغ التمريرية أمانة التزامية لا إيراد/مصروف",
                "agency-liability", new[] { "agency-liability", "gross-income-expense" },
                "IFRS 15 — Principal vs agent (IFRS Foundation)", IfrsPrincipalAgentUrl,
                "رسوم جهات محصلة لحساب العميل مال عميل؛ إجمالها يضخّم الإيراد والمصروف ويفسد الربح والضريبة."),
            D("acc.principal-agent.per-activity", GlobalPolicyArea.Accounting,
                "أصيل/وكيل نشاطًا نشاطًا باختبار السيطرة",
                "control-test-per-activity", new[] { "control-test-per-activity", "always-principal", "always-agent" },
                "IFRS 15 B34–B38 (IFRS Foundation)", IfrsPrincipalAgentUrl,
                "من يسيطر على الخدمة قبل انتقالها أصيل (إجمالي)، ومن يرتبها وكيل (صافي أتعاب فقط). إشراف/شراء عميل مباشر/اتحاد = وكيل افتراضيًا؛ تنفيذ يسيطر عليه المكتب = أصيل."),
            D("acc.period-close", GlobalPolicyArea.Accounting,
                "إقفال شهري متسلسل: إغلاق مرحلي ثم قفل نهائي",
                "monthly-soft-then-hard-lock", new[] { "monthly-soft-then-hard-lock", "quarterly", "yearly-only" },
                "SAP Business One — Period-End Closing (SAP Help)", SapPeriodCloseUrl,
                "فترات الترحيل تنتقل لمرحلة إغلاق (معتمَدون فقط) ثم قفل؛ الحركة المتأخرة تُسجل في فترة مفتوحة بإشارة للأصلية، لا إعادة فتح صامتة."),
            D("acc.late-entry", GlobalPolicyArea.Accounting,
                "حركة متأخرة لفترة مقفلة: رفض داخلها وتسجيل بتاريخ مفتوح",
                "reject-in-locked-post-in-open", new[] { "reject-in-locked-post-in-open", "reopen-silently" },
                "SAP Business One — Period-End Closing (SAP Help)", SapPeriodCloseUrl,
                "إعادة فتح فترة مقفلة لمستند متأخر مرفوضة عالميًا؛ يُدخل بتاريخ فترة مفتوحة مع مرجع الفترة الأصلية وأثر تدقيق."),
            D("acc.approval", GlobalPolicyArea.Accounting,
                "اعتماد: آلي من مستند معتمد يرحّل، ويدوي باعتماد آخر",
                "maker-checker-manual-only", new[] { "maker-checker-manual-only", "approve-everything", "no-approval" },
                "SAP Business One — Posting periods/authorization (SAP Help)", SapPeriodCloseUrl,
                "صانع ≠ معتمد للقيد اليدوي (واستثناء لا معتمد آخر معلن)، والآلي يرث اعتماد مستنده فلا يخنق التشغيل."),
            D("acc.reversal", GlobalPolicyArea.Accounting,
                "تصحيح المرحّل بعكس مرتبط بسبب، لا تعديل/حذف",
                "linked-reversal-only", new[] { "linked-reversal-only", "edit-posted" },
                "SAP Business One — Period-End Closing (SAP Help)", SapPeriodCloseUrl,
                "المرحّل ثابت؛ التصحيح قيد عكسي مرتبط بسبب وتاريخ فترة مفتوحة، والعكس نفسه لا يُعكس."),
            D("acc.numbering", GlobalPolicyArea.Accounting,
                "ترقيم قيود بلا فجوات عند الترحيل لا عند المسودة",
                "gapless-at-posting", new[] { "gapless-at-posting", "at-draft" },
                "SAP Business One — Posting periods (SAP Help)", SapPeriodCloseUrl,
                "الرقم الرسمي يُحجز لحظة الترحيل في فترة مفتوحة؛ حجز أوفلاين/مسودة يكسر التسلسل."),
            D("acc.chart-dimensions", GlobalPolicyArea.Accounting,
                "شجرة ثابتة + أبعاد تحليلية، لا حساب لكل طرف",
                "dimensions-not-per-party-accounts",
                new[] { "dimensions-not-per-party-accounts", "account-per-party" },
                "Odoo — Analytic Accounting / dimensions", OdooAnalyticUrl,
                "التفصيل (مشروع/عميل/شريك/عهدة/اتحاد×صندوق) أبعاد على سطر القيد وأستاذ مساعد؛ حساب لكل طرف يفجّر الشجرة."),
            D("acc.rounding", GlobalPolicyArea.Accounting,
                "تقريب قرشين AwayFromZero مع تقرير فروق",
                "away-from-zero-2dp", new[] { "away-from-zero-2dp", "bankers-2dp" },
                "Odoo/Xero — decimal money handling", XeroTaxUrl,
                "قاعدة معلنة واحدة عند تحويل REAL/double إلى decimal، والفروق تُعرض قبل/بعد لكل حساب لا تُبتلع صامتًا."),
            D("acc.cutover", GlobalPolicyArea.Accounting,
                "قطع بأرصدة افتتاحية بعد ظلي مزدوج، لا ترحيل تاريخي",
                "opening-balances-after-shadow", new[] { "opening-balances-after-shadow", "full-history-migration" },
                "SAP Business One — Period-End Closing (SAP Help)", SapPeriodCloseUrl,
                "إقفالان/ثلاثة ظلية بفروق صفر أو مفسرة، ثم افتتاحي موثق بتاريخ قطع؛ إعادة بناء التاريخ تجمّد أخطاءه."),
            D("acc.fx-revaluation", GlobalPolicyArea.Accounting,
                "إعادة تقييم عملات شهرية بسعر إقفال معلن المصدر",
                "monthly-closing-rate", new[] { "monthly-closing-rate", "transaction-rate-only" },
                "Odoo Accounting — multi-currency/deferred", OdooDeferredRevenueUrl,
                "الأرصدة بغير الجنيه تُعاد تقييمها شهريًا؛ مصدر السعر نفسه مدخل محاسب مطلوب لا يُخترع."),

            // ---------- الضرائب وETA (مهمة ٤) — بنية فقط، بلا نسب ----------
            D("tax.code-per-line", GlobalPolicyArea.Tax,
                "الكود الضريبي على سطر المستند بحسب النشاط",
                "per-line-code", new[] { "per-line-code", "per-document-code" },
                "Xero — How sales tax works", XeroTaxUrl,
                "المعاملة تحددها نسبة/نوع سطرها؛ خدمة مهنية غير مقاولات أصيل على نفس المستند ممكنة بنيويًا."),
            D("tax.effective-dated-snapshot", GlobalPolicyArea.Tax,
                "أكواد مؤرخة السريان بلقطة على المستند، لا نسبة في الكود",
                "effective-dated-snapshot", new[] { "effective-dated-snapshot", "hardcoded-rate" },
                "QuickBooks Online — Edit tax rates (Intuit)", QuickBooksTaxRateUrl,
                "تغيير النسبة بسريان مؤرخ يمس المستقبل ولا يعيد كتابة الماضي؛ اللقطة تجعل إقرار فترة سابقة قابلًا لإعادة الإنتاج."),
            D("tax.withholding-two-directions", GlobalPolicyArea.Tax,
                "خصم المنبع اتجاهان منفصلان: أصل مقدم / التزام توريد",
                "separate-asset-and-liability", new[] { "separate-asset-and-liability", "netted" },
                "Xero — tax treatment per transaction", XeroTaxUrl,
                "ما يُحتجَز من المكتب أصل ضريبة مقدمة، وما يحتجزه المكتب التزام توريد؛ خلطهما يقلب أصلًا التزامًا. النسب والحدود مدخل محاسب."),
            D("tax.input-recoverability-per-code", GlobalPolicyArea.Tax,
                "قابلية خصم المدخلات خاصية كود ضريبي لا افتراض عام",
                "per-code-flag", new[] { "per-code-flag", "always-recoverable", "never-recoverable" },
                "Xero — How sales tax works", XeroTaxUrl,
                "الكود يقرر دخول الضريبة في التقرير/الخصم؛ إن لم تُخصم صارت تكلفة. الحكم والنسبة للمحاسب كتابة."),
            D("tax.eta-rejection", GlobalPolicyArea.Tax,
                "رفض ETA لا يمحو قيدًا مرحّلًا؛ حالة مستند لا حالة قيد",
                "rejection-creates-treatment-not-deletion",
                new[] { "rejection-creates-treatment-not-deletion", "delete-entry-on-rejection" },
                "QuickBooks Online — tax records/audit (Intuit)", QuickBooksTaxRateUrl,
                "UUID المستند مرتبط بالقيد إلزاميًا، والرفض يولّد معالجة معلنة (تصحيح/إشعار) بلا ازدواج إرسال ولا محو تاريخ."),
            D("tax.payroll-accrual-single-basis", GlobalPolicyArea.Tax,
                "رواتب/تأمينات استحقاق شهري بأساس اعتراف واحد",
                "accrual-single-basis", new[] { "accrual-single-basis", "cash-only", "accrual-plus-cash" },
                "Odoo Accounting — accrual/deferred", OdooDeferredRevenueUrl,
                "استحقاق منهجي واحد؛ تفعيله مع مصروف نقدي قائم معًا يضاعف المصروف."),
            D("tax.penalties-separate", GlobalPolicyArea.Tax,
                "غرامات/فوائد تأخير مصروف منفصل لا داخل الضريبة",
                "separate-expense", new[] { "separate-expense", "inside-tax" },
                "Xero — tax accounts/reporting", XeroTaxUrl,
                "إخفاء الغرامة داخل الضريبة يفسد مطابقة حساب المستحق وتقرير الفترة."),

            // ---------- اتحاد الملاك (مهمة ٥) ----------
            D("hoa.fund-accounting", GlobalPolicyArea.OwnersUnion,
                "محاسبة صناديق: تشغيل/احتياطي/مشروع خاص/وديعة منفصلة",
                "separate-self-balancing-funds",
                new[] { "separate-self-balancing-funds", "single-balance-classification" },
                "FASB ASC 972 / AICPA CIRA — fund accounting (Condo Manager summary)", HoaFundUrl,
                "كل صندوق مجموعة حسابات متوازنة ذاتيًا بأصوله والتزاماته ورصيده؛ مبالغ الاحتياطي تُعرض منفصلة عن التشغيل."),
            D("hoa.interfund-transfer", GlobalPolicyArea.OwnersUnion,
                "التحويل بين الصناديق ليس إيرادًا",
                "interfund-transfer-not-revenue", new[] { "interfund-transfer-not-revenue", "revenue" },
                "FASB ASC 972 / AICPA CIRA — fund accounting (Condo Manager summary)", HoaFundUrl,
                "نقل مال بين صندوقين حركة رصيد صندوق معلنة، لا دخل جديد للاتحاد."),
            D("hoa.assessment-accrual", GlobalPolicyArea.OwnersUnion,
                "اعتراف مطالبات الاتحاد عند الإصدار لا التحصيل",
                "accrual-on-billing", new[] { "accrual-on-billing", "on-collection" },
                "HOA fund reporting — AICPA preferred method (ECHO)", HoaFundReportingUrl,
                "المتأخر يبقى إيرادًا مستحقًا ومدينًا ظاهرًا للمجلس؛ النقدي يخفي المتأخرات."),
            D("hoa.fee-allocation-basis", GlobalPolicyArea.OwnersUnion,
                "أساس توزيع لكل مكوّن رسم في خطة رسوم مؤرخة الإصدارات",
                "per-component-versioned-plan",
                new[] { "per-component-versioned-plan", "equal-per-unit-only", "area-only" },
                "HOA fund reporting — AICPA preferred method (ECHO)", HoaFundReportingUrl,
                "النظام يحفظ الأساس (حصة/مساحة/وحدة/مختلط) بلقطة مجمدة وتقريب لا يضيّع قرشًا؛ الأساس الفعلي بسند قرار كل اتحاد."),
            D("hoa.payment-allocation", GlobalPolicyArea.OwnersUnion,
                "توزيع الإيصال: أقدم مطالبة أولًا مع إعلان الترتيب",
                "oldest-charge-first", new[] { "oldest-charge-first", "penalty-first", "principal-first" },
                "HOA fund reporting — AICPA preferred method (ECHO)", HoaFundReportingUrl,
                "الأقدم أولًا هو الافتراض العالمي الشائع في أنظمة إدارة العقارات، ويُعلن في كشف الوحدة حتى لا تتغير الأعمار صامتًا."),
            D("hoa.late-fee-capped-configured", GlobalPolicyArea.OwnersUnion,
                "غرامة تأخير بسقف مكتوب وقيم مدخلة لكل اتحاد",
                "capped-configured-values", new[] { "capped-configured-values", "uncapped", "no-late-fee" },
                "HOA fund reporting — AICPA preferred method (ECHO)", HoaFundReportingUrl,
                "البنية عالمية (سماح ثم غرامة بسقف وإنذار متدرج)؛ الأيام والنسبة/المبلغ والسقف قرار مجلس/باشمهندس يُدخل ولا يُخترع."),
            D("hoa.deposit-liability", GlobalPolicyArea.OwnersUnion,
                "الوديعة التزام منفصل من البداية لا إيراد/تشغيل",
                "segregated-liability", new[] { "segregated-liability", "operating-balance" },
                "FASB ASC 972 / AICPA CIRA — fund accounting (Condo Manager summary)", HoaFundUrl,
                "مال يُرد أو يُسوّى بقواعد مكتوبة؛ خلطه بالتشغيل يضخّم الصندوق كذبًا."),
            D("hoa.unit-transfer-arrears", GlobalPolicyArea.OwnersUnion,
                "نقل وحدة: متأخرات البائع حتى تاريخ النقل افتراضيًا",
                "seller-until-transfer-date",
                new[] { "seller-until-transfer-date", "buyer-takes-all", "split-by-documented-date" },
                "HOA fund reporting — AICPA preferred method (ECHO)", HoaFundReportingUrl,
                "افتراض معلن عند غياب اتفاق، مع قرار متأخرات صريح ولقطة دافع لكل عملية نقل؛ نقل بلا قرار ممنوع نظاميًا."),
            D("hoa.management-fee-bridge", GlobalPolicyArea.OwnersUnion,
                "أتعاب الإدارة الجسر الوحيد بين مال الاتحاد ودفتر المكتب",
                "management-fee-only-bridge", new[] { "management-fee-only-bridge", "union-money-as-office-revenue" },
                "FASB ASC 972 / AICPA CIRA — fund accounting (Condo Manager summary)", HoaFundUrl,
                "كل اتحاد كيان مستقل بأبعاد اتحاد×صندوق؛ لا يدخل مال الاتحاد إيراد المكتب بغير أتعاب إدارة بعقد/قرار مؤرخ."),
            D("hoa.segregation-of-duties", GlobalPolicyArea.OwnersUnion,
                "فصل واجبات: محصّل لا يعتمد صرفًا، ومجلس عرض فقط باتحاده",
                "collector-cannot-approve-disbursement",
                new[] { "collector-cannot-approve-disbursement", "broad-access" },
                "SAP Business One — authorization/period control (SAP Help)", SapPeriodCloseUrl,
                "الصلاحيات مفروضة في الخدمة لا الواجهة فقط؛ حد مبلغ الاعتماد نفسه مدخل مطلوب برقم مكتوب."),
        };

        /// <summary>
        /// ما يبقى بوابة بشرية بصدق: لا برنامج عالمي يوقّع عن
        /// محاسب المكتب أو مجلس اتحاد أو الباشمهندس في هذه.
        /// </summary>
        public static IReadOnlyList<RequiredPolicyInput> RequiredInputs() => new[]
        {
            new RequiredPolicyInput("tax.egypt-rates-applicability", GlobalPolicyArea.Tax,
                "انطباق ونسب وحدود ضريبة الخدمات المهنية/القيمة المضافة",
                "محاسب المكتب + الباشمهندس", "يمنع تفعيل GL رسميًا واعتماد دليل الحسابات ضريبيًا"),
            new RequiredPolicyInput("tax.withholding-rates-limits", GlobalPolicyArea.Tax,
                "نسب وحدود وسريان خصم المنبع في الاتجاهين ونموذج التوريد",
                "محاسب المكتب + الباشمهندس", "يمنع ترحيل تحصيل/دفع بخصم رسميًا وتقرير الفترة الضريبي"),
            new RequiredPolicyInput("tax.eta-seal-owner", GlobalPolicyArea.Tax,
                "ختم/توقيع ETA ومسؤول الإرسال وبيئة الاختبار ثم الإنتاج",
                "الباشمهندس + محاسب المكتب", "يمنع إرسال ETA فعليًا (المسودات وحدها ممكنة)"),
            new RequiredPolicyInput("tax.payroll-statutory-values", GlobalPolicyArea.Tax,
                "قيم رواتب/تأمينات/كسب عمل/دمغات ومخصص ضريبة الدخل",
                "محاسب المكتب", "يمنع ربط HR بالدفتر رسميًا"),
            new RequiredPolicyInput("acc.approval-amount-threshold", GlobalPolicyArea.Accounting,
                "حد مبلغ اعتماد المسؤول وحده ومن يقفل/يعيد فتح الفترة",
                "الباشمهندس", "يمنع تفعيل بوابة الاعتماد الرسمية بحد مبلغ"),
            new RequiredPolicyInput("acc.fx-closing-rate-source", GlobalPolicyArea.Accounting,
                "مصدر سعر إقفال العملات الشهري",
                "محاسب المكتب", "يمنع إعادة تقييم عملات رسمية بسعر مخترع"),
            new RequiredPolicyInput("acc.opening-balances-signed", GlobalPolicyArea.Accounting,
                "أرصدة افتتاحية موقعة وأول شهر ظلي وحسم الخزينة المتداخلة",
                "الباشمهندس + محاسب المكتب", "يمنع القطع الرسمي وتفعيل GL"),
            new RequiredPolicyInput("hoa.late-fee-values", GlobalPolicyArea.OwnersUnion,
                "أيام سماح وقيمة غرامة وسقفها لكل اتحاد",
                "الباشمهندس/مجلس الاتحاد", "يمنع قيد غرامة فعلي على وحدة"),
            new RequiredPolicyInput("hoa.management-fee-formula", GlobalPolicyArea.OwnersUnion,
                "صيغة أتعاب إدارة كل اتحاد وسريانها بعقد/قرار",
                "الباشمهندس/مجلس الاتحاد", "يمنع جسر أتعاب الإدارة الرسمي لدفتر المكتب"),
            new RequiredPolicyInput("hoa.first-union-opening-signed", GlobalPolicyArea.OwnersUnion,
                "أول اتحاد تجربة وأرصدته الافتتاحية بمحضر موقّع",
                "الباشمهندس + مجلس الاتحاد", "يمنع استعمال قسم الاتحاد ببيانات حقيقية"),
            new RequiredPolicyInput("hoa.disbursement-approval-limit", GlobalPolicyArea.OwnersUnion,
                "حد مبلغ اعتماد مصروف الاتحاد ومن يعتمد فوقه",
                "الباشمهندس/مجلس الاتحاد", "يمنع صرف اتحاد رسمي بلا حد معلن"),
        };
    }
}
