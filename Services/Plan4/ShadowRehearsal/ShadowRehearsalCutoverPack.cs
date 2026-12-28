using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SimpleAccountingAppNew.Services.Plan4.Gl;

namespace SimpleAccountingAppNew.Services.Plan4.ShadowRehearsal
{
    /// <summary>
    /// حزمة القطع الافتتاحي الجاهزة للتوقيع، على ممارسة
    /// الشركات العالمية عند الـcutover:
    /// - SAP Balance Carryforward: أرصدة حسابات الميزانية
    ///   تُرحَّل كما هي لحساباتها، وقوائم الدخل تُصفَّر في
    ///   الأرباح المرحّلة — لا تُفتتح الفترة الجديدة
    ///   بإيراد/مصروف الفترة السابقة.
    /// - Oracle: الأرصدة الافتتاحية تصل قيودًا موثقة،
    ///   وأول فترة لا تُفتح إلا عند الجاهزية للترحيل فيها
    ///   وبعد اعتماد الأرصدة، لا قبلها.
    /// - NetSuite Period Close Checklist: قفل AR/AP/
    ///   Payroll ثم مراجعة وتسويات ثم إقفال — بترتيب
    ///   وبمسؤول ودليل لكل بند.
    /// - Odoo Lock Dates: قفل الفترة الماضية (Lock
    ///   Everything ثم Hard Lock عند النهائية) حتى لا
    ///   تُعاد كتابة التاريخ بعد القطع.
    ///
    /// الحزمة هنا غير موقّعة عمدًا وبصوت عالٍ:
    /// <see cref="ShadowRehearsalCutoverPack.IsSigned"/>
    /// false دائمًا من هذا الباني، والتوقيع الحقيقي يمر
    /// ببوابات <see cref="OpeningCutover"/> القائمة
    /// (حسم خزينة، كسور REAL، توثيق، توقيع، سند) عبر
    /// <see cref="BuildSignedCutover"/> — لا طريق مختصر
    /// من تمرين وهمي إلى قطع رسمي.
    /// </summary>
    public static class ShadowRehearsalCutoverPackBuilder
    {
        /// <summary>
        /// بناء الحزمة من قيود دفتر ظلي حتى اليوم السابق
        /// للقطع: تجميع لكل حساب وبُعد طرفه (فلا يفقد
        /// الرقابي تفاصيل أطرافه عند الافتتاح)، ترحيل
        /// نتيجة قوائم الدخل للأرباح المرحّلة 3102،
        /// واستبعاد الوسيط 3107 مع إعلان رصيده — يجب
        /// أن يكون صفرًا وإلا الحزمة غير متوازنة الحكم.
        /// </summary>
        public static ShadowRehearsalCutoverPack Build(
            GlChartOfAccounts chart,
            IEnumerable<GlJournalEntry> entries,
            DateOnly cutoverDate,
            string sourceRefPrefix = "REHEARSAL-CUTOVER")
        {
            ArgumentNullException.ThrowIfNull(chart);
            var aggregated = new Dictionary<string,
                (string Account, GlDimensions Dims, decimal Signed)>(
                StringComparer.Ordinal);
            foreach (var entry in entries
                         ?? Enumerable.Empty<GlJournalEntry>())
            {
                if (entry is null || entry.Date >= cutoverDate)
                    continue;
                foreach (var line in entry.Lines)
                {
                    // التجميع على أبعاد الحساب الإلزامية فقط:
                    // سطر نقد يحمل عميل/مشروع حركة عارضًا لا
                    // يفتّت رصيد الخزينة الافتتاحي لمئات الأسطر.
                    var dims = ProjectDims(chart, line);
                    string key = line.AccountCode + "|"
                        + DimensionKey(dims);
                    aggregated.TryGetValue(key, out var current);
                    aggregated[key] = (line.AccountCode, dims,
                        current.Signed + line.Debit - line.Credit);
                }
            }

            decimal suspense = aggregated.Values
                .Where(v => v.Account == OpeningCutover.SuspenseAccount)
                .Sum(v => v.Signed);
            decimal periodResult = aggregated.Values
                .Where(v =>
                {
                    var account = chart.Find(v.Account);
                    return account is not null
                        && account.Type is GlAccountType.Revenue
                            or GlAccountType.Expense;
                })
                .Sum(v => v.Signed);

            var balances = new List<OpeningBalanceLine>();
            bool retainedHandled = false;
            foreach (var value in aggregated.Values
                         .OrderBy(v => v.Account, StringComparer.Ordinal)
                         .ThenBy(v => DimensionKey(v.Dims),
                             StringComparer.Ordinal))
            {
                var account = chart.Find(value.Account);
                if (account is null) continue;
                if (value.Account == OpeningCutover.SuspenseAccount)
                    continue;
                if (account.Type is GlAccountType.Revenue
                    or GlAccountType.Expense)
                    continue;
                decimal signed = value.Signed;
                if (value.Account
                        == OpeningCutover.RetainedEarningsAccount
                    && DimensionKey(value.Dims).Trim('|').Length == 0)
                {
                    signed += periodResult;
                    retainedHandled = true;
                }
                if (signed == 0m) continue;
                balances.Add(new OpeningBalanceLine(
                    value.Account, signed,
                    sourceRefPrefix + "-" + value.Account,
                    value.Dims));
            }
            // أرباح مرحّلة لم تكن لها حركة سابقة: تُنشأ
            // بنتيجة الفترة وحدها إن وجدت.
            if (periodResult != 0m && !retainedHandled)
                balances.Add(new OpeningBalanceLine(
                    OpeningCutover.RetainedEarningsAccount,
                    periodResult,
                    sourceRefPrefix + "-"
                        + OpeningCutover.RetainedEarningsAccount));

            decimal totalDebit = balances
                .Where(b => b.SignedAmount > 0m)
                .Sum(b => b.SignedAmount);
            decimal totalCredit = balances
                .Where(b => b.SignedAmount < 0m)
                .Sum(b => -b.SignedAmount);

            return new ShadowRehearsalCutoverPack(
                cutoverDate, balances, totalDebit, totalCredit,
                suspense, periodResult,
                Fingerprint(cutoverDate, balances, suspense),
                Checklist(), RealBlockers(), IsSigned: false);
        }

        /// <summary>
        /// الطريق الوحيد من حزمة إلى قيد قطع: بوابات
        /// <see cref="OpeningCutover.Build"/> كاملة كما هي.
        /// حزمة تمرين ببوابات غير موقّعة تُرفض هنا بأسبابها،
        /// وهذا مقصود ومختبَر.
        /// </summary>
        public static OpeningCutoverResult BuildSignedCutover(
            GlChartOfAccounts chart,
            ShadowRehearsalCutoverPack pack,
            OpeningCutoverGates gates,
            decimal? approvedRetainedPlug = null)
        {
            ArgumentNullException.ThrowIfNull(pack);
            return OpeningCutover.Build(
                chart, pack.CutoverDate, pack.OpeningBalances,
                gates, approvedRetainedPlug);
        }

        private static IReadOnlyList<ShadowRehearsalChecklistItem>
            Checklist() => new[]
        {
            Item("FREEZE-CUTOFF", "تجميد الإدخال عند لحظة قطع واحدة في النظامين",
                "الباشمهندس/المحاسب", "تمرين: منفّذ محاكاة",
                "إقفالات متتالية بلا ترحيل رجعي؛ الترحيل المتأخر مرفوض ومختبَر"),
            Item("LOCK-SUBLEDGERS", "قفل العملاء/الموردين/الرواتب قبل مراجعة الإقفال (NetSuite)",
                "المحاسب", "بانتظار الحقيقي",
                "قائمة إقفال الفترة بمسؤول ودليل لكل بند"),
            Item("RECONCILE-CONTROLS", "مطابقة كل رقابي وخزينة وبنك ومحفظة بفروق صفر أو مفسرة موقّعة",
                "المحاسب", "تمرين: فروق صفرية وهميًا",
                "تقرير فروق لكل حساب + مطابقة أطراف الدفاتر المساعدة"),
            Item("SUSPENSE-ZERO", "وسيط القطع 3107 صفر وغير المصنّف صفر",
                "المحاسب", "تمرين: صفر وهميًا",
                "شرطا إقفال ShadowLedgerRunner"),
            Item("OPENING-BALANCES", "أرصدة افتتاحية موثقة بمستند لكل رصيد وطرف",
                "المحاسب يعدّ / الباشمهندس يعتمد", "جاهزة للتوقيع — غير موقّعة",
                "حزمة القطع ببصمتها؛ فصل معدّ عن معتمد"),
            Item("BALANCE-CARRYFORWARD", "ترحيل نتيجة الفترة لأرباح مرحّلة وتصفير قوائم الدخل (SAP)",
                "المحاسب", "تمرين: منفّذ في الحزمة",
                "PeriodResultCarriedToRetained في الحزمة"),
            Item("LOCK-PRIOR-PERIOD", "قفل الفترة السابقة Lock Everything ثم Hard Lock عند النهائية (Odoo)",
                "المحاسب/مدير النظام", "بانتظار الحقيقي",
                "لا إعادة كتابة تاريخ بعد القطع؛ الاستثناء موثق ومؤقت"),
            Item("OPEN-FIRST-PERIOD", "فتح أول فترة رسمية بعد اعتماد الأرصدة فقط (Oracle)",
                "الباشمهندس", "ممنوع قبل التوقيع",
                "بوابات OfficialActivationGate كلها مكتملة"),
            Item("LEGACY-READONLY", "النظام التشغيلي القديم قراءة فقط بعد القطع مع أرشيفه",
                "مدير النظام", "بانتظار الحقيقي",
                "إزالة صلاحيات الكتابة والإبقاء على التتبع"),
            Item("ROLLBACK-HYPERCARE", "خطة رجوع ومتابعة مكثفة أول ثلاثة إقفالات بعد القطع",
                "الباشمهندس/المحاسب", "بانتظار الحقيقي",
                "نسخة مجربة الاستعادة قبل القطع؛ إقفالات ما بعد القطع بنفس معايير الخروج")
        };

        private static ShadowRehearsalChecklistItem Item(
            string code, string label, string owner,
            string status, string evidence) =>
            new(code, label, owner, status, evidence);

        private static IReadOnlyList<string> RealBlockers() => new[]
        {
            "إقفالات ظلية حقيقية متتالية على بيانات المكتب الحية (شهران حدًا أدنى عالميًا، وثلاثة بمعيار هذا التمرين) بفروق صفر أو مفسرة موقّعة",
            "حسم الخزينة السالبة المتداخلة وتوثيقها — لا تُرحَّل افتتاحًا كما هي",
            "تقرير فروق كسور REAL بلا رفض (مهمة 45) قبل تثبيت أي رصيد افتتاحي",
            "توثيق كل رصيد افتتاحي حقيقي بمستنده وتوقيع الباشمهندس عليه (معدّ ≠ معتمد)",
            "اعتماد دليل الحسابات النهائي وتوقيع قرارات المحاسبة (مهمة 3)",
            "مراجعة سند للقطع والتفعيل (مؤجلة بأمر الباشمهندس في خطة 4)",
            "نسخة احتياطية مجربة الاستعادة وتجربة ويندوز حقيقية قبل أي تفعيل",
            "قرارات معالجة معلّقة تمنع اكتمال المحول الحقيقي: تمريري/عهدة/شركاء/اتحاد ملاك"
        };

        private static GlDimensions ProjectDims(
            GlChartOfAccounts chart, GlJournalLine line)
        {
            var account = chart.Find(line.AccountCode);
            var dims = line.EffectiveDimensions;
            if (account is null) return dims;
            var required = account.RequiredDimensions;
            string? Keep(GlDimensionRequirement flag, string? value) =>
                required.HasFlag(flag) ? value : null;
            return new GlDimensions(
                ProjectRef: Keep(GlDimensionRequirement.Project,
                    dims.ProjectRef),
                ClientRef: Keep(GlDimensionRequirement.Client,
                    dims.ClientRef),
                SupplierRef: Keep(GlDimensionRequirement.Supplier,
                    dims.SupplierRef),
                EmployeeRef: Keep(GlDimensionRequirement.Employee,
                    dims.EmployeeRef),
                CostCenterRef: Keep(
                    GlDimensionRequirement.CostCenter,
                    dims.CostCenterRef),
                ContractRef: Keep(GlDimensionRequirement.Contract,
                    dims.ContractRef),
                PartnerRef: Keep(GlDimensionRequirement.Partner,
                    dims.PartnerRef),
                AssociationRef: Keep(
                    GlDimensionRequirement.Association,
                    dims.AssociationRef),
                FundRef: Keep(GlDimensionRequirement.Fund,
                    dims.FundRef));
        }

        private static string DimensionKey(GlDimensions dims) =>
            string.Join("|", new[]
            {
                dims.ProjectRef, dims.ClientRef, dims.SupplierRef,
                dims.EmployeeRef, dims.CostCenterRef,
                dims.ContractRef, dims.PartnerRef,
                dims.AssociationRef, dims.FundRef
            }.Select(v => (v ?? string.Empty).Trim()));

        private static string Fingerprint(
            DateOnly date, IReadOnlyList<OpeningBalanceLine> lines,
            decimal suspense)
        {
            var builder = new StringBuilder();
            builder.Append(date.ToString(
                "yyyy-MM-dd", CultureInfo.InvariantCulture));
            foreach (var line in lines)
                builder.Append('|').Append(line.AccountCode)
                    .Append(':').Append(line.SignedAmount.ToString(
                        "F2", CultureInfo.InvariantCulture))
                    .Append(':').Append(DimensionKey(
                        line.Dimensions ?? GlDimensions.Empty));
            builder.Append("|3107:").Append(suspense.ToString(
                "F2", CultureInfo.InvariantCulture));
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(builder.ToString()));
            return Convert.ToHexString(hash)[..16];
        }
    }
}
