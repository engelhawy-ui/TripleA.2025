// لقطة مرشحات مصروفات المكتب وإجمالياتها.
// نُقلت حرفيًا من ملف الشاشة — منطق تقرير لا واجهة.
using OxyPlot;
using OxyPlot.Series;
using Microsoft.EntityFrameworkCore;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// لقطة فلاتر شاشة مصروفات المكتب لحظة الضغط على تصدير/طباعة.
    /// الشهر 0 = السنة كلها، و«الكل» في النوع/الفئة تعني بلا تصفية —
    /// لكنها تُوسم صراحة في الترويسة واسم الملف حتى لا تُقرأ كمكتب فقط.
    /// </summary>
    public sealed class OfficeExpensesFilterSnapshot
    {
        public int Year { get; set; } = DateTime.Now.Year;
        public int MonthIndex { get; set; }
        public string MonthName { get; set; } = "الكل";
        public string ExpenseTypeFilter { get; set; } = OfficeAccountsContent.DefaultExpenseTypeFilter;
        public string CategoryFilter { get; set; } = "الكل";
        public string Search { get; set; } = string.Empty;
        /// <summary>
        /// استبعاد صفوف الرواتب من الشاشة والتصدير معًا (دور
        /// الموظف/العارض) — تُفرض في لقطة الفلاتر لا في الواجهة.
        /// </summary>
        public bool ExcludeSalaryRows { get; set; }
        public DateTime IssuedAt { get; set; } = DateTime.Now;
        public string? OfficeName { get; set; }
        public string? UserName { get; set; }

        public DateTime PeriodStart => MonthIndex == 0
            ? new DateTime(Year, 1, 1)
            : new DateTime(Year, MonthIndex, 1);

        // نهاية حصرية حتى لا يضيع آخر يوم إذا كان به وقت
        public DateTime PeriodEnd => MonthIndex == 0
            ? PeriodStart.AddYears(1)
            : PeriodStart.AddMonths(1);

        public string PeriodText => MonthIndex == 0 ? $"سنة {Year}" : $"{MonthName} {Year}";
    }

    /// <summary>
    /// نتيجة حساب «إجمالي المصروفات حسب الفلتر» لصفوف معروضة بعينها.
    /// التقسيم مكتب/شخصي/غير محدد تقسيم شامل متنافٍ (كل صف في بند
    /// واحد بالضبط)، فمجموع البنود يساوي الإجمالي دائمًا بلا ازدواج؛
    /// وعند غياب غير المحدد يكون مكتب + شخصي = الإجمالي.
    /// </summary>
    internal sealed class OfficeExpensesFilterTotal
    {
        public decimal Total { get; init; }
        public int Count { get; init; }
        public decimal OfficeTotal { get; init; }
        public int OfficeCount { get; init; }
        public decimal PersonalTotal { get; init; }
        public int PersonalCount { get; init; }
        public decimal UnknownTotal { get; init; }
        public int UnknownCount { get; init; }
        public string PeriodText { get; init; } = string.Empty;
        /// <summary>فلتر النوع «الكل» — عندها فقط يُعرض تفصيل مكتب/شخصي.</summary>
        public bool IsAllTypes { get; init; }
    }
}
