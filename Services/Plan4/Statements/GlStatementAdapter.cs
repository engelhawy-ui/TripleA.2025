using SimpleAccountingAppNew.Services.Plan4.Gl;

namespace SimpleAccountingAppNew.Services.Plan4.Statements
{
    /// <summary>
    /// خطة 4 — مهمة 50: القوائم من دفتر GL نفسه لا من
    /// التشغيل. يحوّل قيود <see cref="GlJournalEntry"/>
    /// المرحّلة (الظلية المحفوظة واليدوية) إلى DTO القوائم
    /// بتصنيف حسابات الشجرة، ثم يبني حزمة الفترة
    /// <see cref="StatementBuilder.BuildPackage"/> بمطابقاتها.
    /// المسودات تُمرَّر بحالتها فتُستبعد وتُعدّ في التحقق،
    /// والمعكوس يدخل مع عكسه فيصفران معًا. حساب سطر غير
    /// موجود في الشجرة خطأ صريح لا تصنيف مخترع. تصنيف
    /// العرض المقترح: مواد وخدمات المواقع والرسوم الحكومية
    /// وتكلفة عمالة المشروعات المعاد تصنيفها من الرواتب
    /// بساعات Timesheet (5104/5105/5108 ببُعد مشروع إلزامي
    /// في الدليل) تكلفة مشروع مباشرة، وباقي المصروفات
    /// تشغيلية — مقترح ظلي
    /// واعتماده قرار منفصل، ولا قيود إقفال في GL بعد
    /// فكل قيد IsClosing=false صراحة.
    /// </summary>
    public static class GlStatementAdapter
    {
        public static StatementAccountCategory CategoryOf(GlAccount account)
        {
            if (account is null)
                throw new ArgumentNullException(nameof(account));
            return account.Type switch
            {
                GlAccountType.Asset => StatementAccountCategory.Asset,
                GlAccountType.Liability =>
                    StatementAccountCategory.Liability,
                GlAccountType.Equity => StatementAccountCategory.Equity,
                GlAccountType.Revenue => StatementAccountCategory.Revenue,
                GlAccountType.Expense when account.Code is "5104" or "5105" or "5108" =>
                    StatementAccountCategory.ProjectCost,
                _ => StatementAccountCategory.OperatingExpense
            };
        }

        public static IReadOnlyList<StatementEntryDto> ToStatementEntries(
            GlChartOfAccounts chart,
            IEnumerable<GlJournalEntry> entries)
        {
            if (chart is null)
                throw new ArgumentNullException(nameof(chart));
            return (entries ?? Enumerable.Empty<GlJournalEntry>())
                .Select(entry => new StatementEntryDto(
                    entry.Id,
                    entry.Date.ToDateTime(TimeOnly.MinValue),
                    entry.Lines.Select(line =>
                    {
                        var account = chart.Find(line.AccountCode)
                            ?? throw new InvalidOperationException(
                                $"سطر القيد {entry.Id} على حساب {line.AccountCode} غير موجود في الشجرة؛ القوائم لا تصنّف حسابًا مجهولًا.");
                        var project =
                            line.EffectiveDimensions.ProjectRef;
                        return new StatementLineDto(
                            line.AccountCode,
                            account.NameAr,
                            CategoryOf(account),
                            line.Debit,
                            line.Credit,
                            string.IsNullOrWhiteSpace(project)
                                ? null
                                : project.Trim());
                    }).ToList(),
                    entry.Status switch
                    {
                        GlEntryStatus.Draft => StatementEntryStatus.Draft,
                        GlEntryStatus.Reversed =>
                            StatementEntryStatus.Reversed,
                        _ => StatementEntryStatus.Posted
                    },
                    IsClosing: false,
                    Reference: entry.Description))
                .ToList();
        }

        /// <summary>حزمة قوائم فترة كاملة من قيود GL مباشرة.</summary>
        public static StatementPackageDto BuildPackageFromGl(
            GlChartOfAccounts chart,
            IEnumerable<GlJournalEntry> entries,
            StatementPeriod period) =>
            StatementBuilder.BuildPackage(
                ToStatementEntries(chart, entries), period);
    }
}
