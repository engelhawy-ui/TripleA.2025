// بناء تقرير مصروفات المكتب للتصدير والطباعة.
// نُقل حرفيًا من ملف الشاشة إلى خدمة — بلا تغيير سلوك.
using OxyPlot;
using OxyPlot.Series;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// بناء مستند كشف المصروفات (مكتب/شخصي) لنواة التصدير الموحدة:
    /// منطق نقي بلا قاعدة بيانات ولا واجهة — يعيد تطبيق كل فلاتر اللقطة
    /// بما فيها نص البحث، ويفصل الشخصي عن المكتب في كل صف وملخص،
    /// فيخرج نفس المحتوى في Excel/HTML/PDF/CSV والطباعة.
    /// </summary>
    internal static partial class OfficeExpensesReportBuilder
    {
        public const string OfficeType = "مكتب";
        public const string PersonalType = "شخصي";
        public const string UnknownType = "غير محدد";
        public const string AllFilter = "الكل";

        /// <summary>كل فلاتر الشاشة: فترة/نوع/فئة/بحث (وصف، فئة، مستلم).</summary>
        public static List<OfficeExpense> ApplyFilters(
            IEnumerable<OfficeExpense> source, OfficeExpensesFilterSnapshot snapshot)
        {
            var query = source.Where(o => o.Date >= snapshot.PeriodStart && o.Date < snapshot.PeriodEnd);
            if (snapshot.ExcludeSalaryRows)
                query = query.Where(o => !MonthlyDraftService.IsSalaryCategory(o.Category));
            if (snapshot.ExpenseTypeFilter != AllFilter)
                query = query.Where(o => o.ExpenseType == snapshot.ExpenseTypeFilter);
            if (snapshot.CategoryFilter != AllFilter)
                query = query.Where(o => o.Category == snapshot.CategoryFilter);
            if (!string.IsNullOrEmpty(snapshot.Search))
            {
                // مطابقة البحث الشامل الموحدة (تطبيع عربي على الطرفين)
                string search = snapshot.Search;
                query = query.Where(o => GlobalSearchService.MatchesListQuery(
                    new[] { o.Description, o.Category, o.Receiver }, search));
            }
            return query.OrderByDescending(o => o.Date).ThenByDescending(o => o.ID).ToList();
        }

        /// <summary>
        /// حساب إجمالي الفلتر من الصفوف المعروضة نفسها — لا يعيد تطبيق
        /// أي فلتر ولا يقرأ قاعدة بيانات، فلا سبيل لانحرافه عن الجدول.
        /// الشاشة تمرر صفوف شبكتها، وBuildDocument يمرر صفوف مستنده
        /// (الناتجة من ApplyFilters واللقطة نفسيهما)، فيتطابق إجمالي
        /// الخانة مع ملخص التصدير لنفس الفلتر بحكم وحدة الدالة.
        /// </summary>
        public static OfficeExpensesFilterTotal ComputeFilterTotal(
            IEnumerable<OfficeExpense> displayedRows, OfficeExpensesFilterSnapshot snapshot)
        {
            decimal total = 0, office = 0, personal = 0, unknown = 0;
            int count = 0, officeCount = 0, personalCount = 0, unknownCount = 0;
            foreach (var row in displayedRows)
            {
                total += row.Amount;
                count++;
                switch (NormalizeType(row.ExpenseType))
                {
                    case OfficeType:
                        office += row.Amount;
                        officeCount++;
                        break;
                    case PersonalType:
                        personal += row.Amount;
                        personalCount++;
                        break;
                    default:
                        unknown += row.Amount;
                        unknownCount++;
                        break;
                }
            }
            return new OfficeExpensesFilterTotal
            {
                Total = total,
                Count = count,
                OfficeTotal = office,
                OfficeCount = officeCount,
                PersonalTotal = personal,
                PersonalCount = personalCount,
                UnknownTotal = unknown,
                UnknownCount = unknownCount,
                PeriodText = snapshot.PeriodText,
                IsAllTypes = snapshot.ExpenseTypeFilter == AllFilter
            };
        }

        /// <summary>نوع مطبَّع للتجميع: أي قيمة خارج مكتب/شخصي لا تُبتلع في أحدهما.</summary>
        public static string NormalizeType(string? expenseType)
        {
            var type = expenseType?.Trim();
            return type == OfficeType || type == PersonalType ? type : UnknownType;
        }

        private static string DisplayType(OfficeExpense expense)
        {
            var normalized = NormalizeType(expense.ExpenseType);
            var raw = expense.ExpenseType?.Trim();
            return normalized == UnknownType && !string.IsNullOrEmpty(raw)
                ? $"{UnknownType} ({raw})"
                : normalized;
        }

        /// <summary>صاحب العهدة من حساب مرآة الخزينة «عهدة {الاسم}»؛ غيره = لا عهدة.</summary>
        public static string? CustodyOwnerFromAccount(string? fromAccount)
        {
            const string prefix = "عهدة ";
            var account = fromAccount?.Trim();
            if (account == null || !account.StartsWith(prefix, StringComparison.Ordinal))
                return null;
            var owner = account[prefix.Length..].Trim();
            return owner.Length > 0 ? owner : null;
        }

        public static ReportDocument BuildDocument(
            IEnumerable<OfficeExpense> expenses,
            IReadOnlyDictionary<int, string> custodyOwnerByExpenseId,
            OfficeExpensesFilterSnapshot snapshot)
        {
            var rows = ApplyFilters(expenses, snapshot);
            // نفس دالة حساب خانة الشاشة على نفس الصفوف: ملخص التصدير
            // وإجمالي الفلتر المعروض رقم واحد بحكم وحدة المصدر.
            var totals = ComputeFilterTotal(rows, snapshot);

            string typeLabel = snapshot.ExpenseTypeFilter switch
            {
                OfficeType => "مكتب فقط",
                PersonalType => "شخصي فقط",
                _ => "الكل (مكتب + شخصي)"
            };
            string title = snapshot.ExpenseTypeFilter switch
            {
                OfficeType => "كشف مصروفات المكتب",
                PersonalType => "كشف المصروفات الشخصية",
                _ => "كشف المصروفات (مكتب + شخصي)"
            };
            string searchLabel = string.IsNullOrEmpty(snapshot.Search)
                ? "بدون بحث" : $"بحث {Truncate(snapshot.Search, 30)}";

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = snapshot.OfficeName ?? string.Empty,
                    ReportType = title,
                    Title = title,
                    // الفلاتر والبحث وعدد الصفوف في اسم الملف أيضًا (النواة تعقّمه)
                    EntityName = $"النوع {typeLabel} الفئة {snapshot.CategoryFilter} {searchLabel} الصفوف {rows.Count}",
                    PeriodText = snapshot.PeriodText,
                    AppliedFilters = new List<string>
                    {
                        $"نوع المصروف: {typeLabel}",
                        $"الفئة: {snapshot.CategoryFilter}",
                        $"السنة: {snapshot.Year}",
                        $"الشهر: {(snapshot.MonthIndex == 0 ? "الكل (السنة كاملة)" : snapshot.MonthName)}",
                        string.IsNullOrEmpty(snapshot.Search)
                            ? "نص البحث: لا يوجد"
                            : $"نص البحث: «{snapshot.Search}» (يُبحث في الوصف والفئة والمستلم)",
                        $"عدد الصفوف: {rows.Count}"
                    },
                    IssuedAt = snapshot.IssuedAt,
                    UserName = snapshot.UserName
                }
            };

            // ملخص مفصول صراحة حتى عند «الكل» أو عند تصفية نوع واحد (يظهر صفرًا)
            var summary = new SummarySection { Title = "ملخص المصروفات" };
            summary.Metrics.Add(new SummaryMetric("عدد الصفوف",
                ReportValue.FromNumber(totals.Count)));
            summary.Metrics.Add(new SummaryMetric($"إجمالي مصروفات المكتب ({totals.OfficeCount} صف)",
                ReportValue.FromMoney(totals.OfficeTotal), SummaryEmphasis.Expense));
            summary.Metrics.Add(new SummaryMetric($"إجمالي المصروفات الشخصية ({totals.PersonalCount} صف)",
                ReportValue.FromMoney(totals.PersonalTotal), SummaryEmphasis.Expense));
            if (totals.UnknownCount > 0)
                summary.Metrics.Add(new SummaryMetric($"إجمالي غير محدد النوع ({totals.UnknownCount} صف)",
                    ReportValue.FromMoney(totals.UnknownTotal), SummaryEmphasis.Expense));
            summary.Metrics.Add(new SummaryMetric("الإجمالي الكلي",
                ReportValue.FromMoney(totals.Total), SummaryEmphasis.Total));
            document.Sections.Add(summary);

            document.Sections.Add(BuildDetailsSection(rows, custodyOwnerByExpenseId));
            document.Sections.Add(BuildCategorySection(rows));

            int custodyWithoutOwner = rows.Count(o =>
                o.PaymentMethod?.Trim() == "من العهدة" && !custodyOwnerByExpenseId.ContainsKey(o.ID));
            var notes = new List<string>
            {
                "الشخصي والمكتب مفصولان في عمود النوع وفي الملخص وملخص الفئات؛ " +
                "الإجمالي الكلي مجموعهما (وأي غير محدد النوع إن وُجد).",
                "صاحب العهدة مأخوذ من حركة الخزينة المرآة للمصروف (حساب «عهدة {الاسم}»)؛ " +
                "فراغه يعني أن الدفع لم يكن من عهدة."
            };
            if (custodyWithoutOwner > 0)
                notes.Add($"تنبيه: {custodyWithoutOwner} صف مدفوع «من العهدة» بلا حركة مرآة " +
                          "معروفة، فصاحب عهدته غير ظاهر في هذا الكشف.");
            document.Sections.Add(new TextSection { Title = "ملاحظات", Paragraphs = notes });

            return document;
        }

        private static TableSection BuildDetailsSection(
            List<OfficeExpense> rows, IReadOnlyDictionary<int, string> custodyOwners)
        {
            var table = new TableSection
            {
                Title = "تفاصيل المصروفات",
                SheetName = "تفاصيل المصروفات",
                EmptyText = "لا توجد مصروفات مطابقة للفلاتر والبحث في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("index", "م", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("type", "النوع", ReportValueKind.Text, 13, ReportAlignment.Center),
                    new("category", "الفئة", ReportValueKind.Text, 22),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("receiver", "المستلم", ReportValueKind.Text, 20),
                    new("amount", "المبلغ", ReportValueKind.Money, 16, ReportAlignment.Center, isSummable: true),
                    new("payment", "طريقة الدفع", ReportValueKind.Text, 15, ReportAlignment.Center),
                    new("custody", "صاحب العهدة", ReportValueKind.Text, 20),
                    new("notes", "ملاحظات", ReportValueKind.Text, 28)
                }
            };

            for (int i = 0; i < rows.Count; i++)
            {
                var expense = rows[i];
                custodyOwners.TryGetValue(expense.ID, out var custodyOwner);
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromDate(expense.Date),
                    ReportValue.FromText(DisplayType(expense)),
                    ReportValue.FromText(string.IsNullOrWhiteSpace(expense.Category) ? UnknownType : expense.Category),
                    ReportValue.FromText(expense.Description),
                    ReportValue.FromText(expense.Receiver),
                    ReportValue.FromMoney(expense.Amount),
                    ReportValue.FromText(expense.PaymentMethod),
                    ReportValue.FromText(custodyOwner),
                    ReportValue.FromText(expense.Notes)));
            }

            if (rows.Count > 0)
            {
                // خلية المبلغ فارغة: Excel يبني SUM حية وباقي الصيغ تعرض المجموع
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("الإجمالي الكلي"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));
            }
            return table;
        }

        private static TableSection BuildCategorySection(List<OfficeExpense> rows)
        {
            var table = new TableSection
            {
                Title = "ملخص المصروفات حسب النوع والفئة",
                SheetName = "ملخص الفئات",
                EmptyText = "لا توجد مصروفات مطابقة للفلاتر والبحث في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("type", "النوع", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("category", "الفئة", ReportValueKind.Text, 34),
                    new("count", "عدد السجلات", ReportValueKind.Number, 15, ReportAlignment.Center),
                    new("total", "الإجمالي", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true)
                }
            };

            // التجميع بالنوع والفئة معًا: فئة «أخرى» المكتب لا تختلط بشخصي
            var groups = rows
                .GroupBy(o => new
                {
                    Type = NormalizeType(o.ExpenseType),
                    Category = string.IsNullOrWhiteSpace(o.Category) ? UnknownType : o.Category.Trim()
                })
                .Select(g => new
                {
                    g.Key.Type,
                    g.Key.Category,
                    Count = g.Count(),
                    Total = g.Sum(o => o.Amount)
                })
                .OrderBy(g => TypeRank(g.Type))
                .ThenByDescending(g => g.Total)
                .ToList();

            foreach (var typeGroup in groups.GroupBy(g => g.Type))
            {
                foreach (var group in typeGroup)
                {
                    table.Rows.Add(ReportRow.Data(
                        ReportValue.FromText(group.Type),
                        ReportValue.FromText(group.Category),
                        ReportValue.FromNumber(group.Count),
                        ReportValue.FromMoney(group.Total)));
                }
                // قيمة صريحة: مجموع هذا النوع فقط، لا كل صفوف الجدول
                table.Rows.Add(ReportRow.Subtotal(
                    ReportValue.FromText(typeGroup.Key),
                    ReportValue.FromText($"إجمالي {typeGroup.Key}"),
                    ReportValue.FromNumber(typeGroup.Sum(g => g.Count)),
                    ReportValue.FromMoney(typeGroup.Sum(g => g.Total))));
            }

            if (rows.Count > 0)
            {
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty,
                    ReportValue.FromText("الإجمالي الكلي"),
                    ReportValue.FromNumber(rows.Count),
                    ReportValue.Empty));
            }
            return table;
        }

        private static int TypeRank(string type) => type switch
        {
            OfficeType => 0,
            PersonalType => 1,
            _ => 2
        };

        private static string Truncate(string text, int maxLength)
            => text.Length <= maxLength ? text : text[..maxLength];
    }
}
