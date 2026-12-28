// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من AutoCADImportPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// بناء مستند الكميات المستوردة من AutoCAD: تفاصيل كل عنصر بإحداثيات
    /// X/Y/Z كما على الشاشة (بوحدات الرسم المستوردة)، ثم تجميع حسب
    /// الطبقة/البلوك/الوصف بإجمالي عدد بصيغة SUM حية في Excel.
    /// </summary>
    internal static class AutoCadQuantitiesReportBuilder
    {
        public static ReportDocument Build(
            IReadOnlyList<AutoCADImportService.QuantityItem> items,
            string? projectName, DateTime issuedAt,
            string officeName, string? logoPath = null, string? userName = null)
        {
            long totalCount = items.Sum(i => (long)i.Count);
            var detail = new TableSection
            {
                Title = "تفاصيل الكميات المستوردة (الإحداثيات بوحدات الرسم)",
                SheetName = "الكميات المستوردة",
                EmptyText = "لا توجد كميات مستوردة.",
                Columns = new List<ReportColumn>
                {
                    new("index", "م", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("layer", "الطبقة (Layer)", ReportValueKind.Text, 24),
                    new("block", "البلوك (Block)", ReportValueKind.Text, 24),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("count", "العدد", ReportValueKind.Number, 12, isSummable: true),
                    new("x", "X", ReportValueKind.Number, 16),
                    new("y", "Y", ReportValueKind.Number, 16),
                    new("z", "Z", ReportValueKind.Number, 16),
                    new("handle", "المعرّف (Handle)", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("attributes", "خصائص إضافية", ReportValueKind.Text, 36),
                }
            };
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                detail.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromText(item.Layer),
                    ReportValue.FromText(item.BlockName),
                    ReportValue.FromText(item.Description),
                    ReportValue.FromNumber(item.Count),
                    ReportValue.FromNumber((decimal)item.X),
                    ReportValue.FromNumber((decimal)item.Y),
                    ReportValue.FromNumber((decimal)item.Z),
                    ReportValue.FromText(item.Handle),
                    ReportValue.FromText(item.Attributes != null && item.Attributes.Count > 0
                        ? string.Join(" | ", item.Attributes.Select(a => $"{a.Key}: {a.Value}"))
                        : null)));
            }
            if (items.Count > 0)
                detail.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("إجمالي العدد"),
                    ReportValue.Empty, // SUM حية في Excel
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));

            var groups = items
                .GroupBy(i => new { Layer = i.Layer ?? "", Block = i.BlockName ?? "", Desc = i.Description ?? "" })
                .OrderBy(g => g.Key.Layer).ThenBy(g => g.Key.Block).ThenBy(g => g.Key.Desc)
                .ToList();
            var grouped = new TableSection
            {
                Title = "تجميع الكميات حسب الطبقة والبلوك والوصف",
                SheetName = "تجميع الكميات",
                EmptyText = "لا توجد كميات مستوردة للتجميع.",
                Columns = new List<ReportColumn>
                {
                    new("layer", "الطبقة (Layer)", ReportValueKind.Text, 24),
                    new("block", "البلوك (Block)", ReportValueKind.Text, 24),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("rows", "عدد الصفوف", ReportValueKind.Number, 14, isSummable: true),
                    new("count", "إجمالي العدد", ReportValueKind.Number, 16, isSummable: true),
                }
            };
            foreach (var g in groups)
                grouped.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(g.Key.Layer),
                    ReportValue.FromText(g.Key.Block),
                    ReportValue.FromText(g.Key.Desc),
                    ReportValue.FromNumber(g.Count()),
                    ReportValue.FromNumber(g.Sum(i => i.Count))));
            if (groups.Count > 0)
                grouped.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty)); // SUM حية في Excel

            var filters = new List<string>
            {
                $"عدد الصفوف المستوردة: {items.Count}",
                $"إجمالي العدد: {totalCount}",
                $"عدد مجموعات التجميع: {groups.Count}",
            };
            if (!string.IsNullOrWhiteSpace(projectName))
                filters.Insert(0, "المشروع: " + projectName);

            return new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName,
                    LogoPath = logoPath,
                    ReportType = "كميات_مستوردة",
                    Title = "الكميات المستوردة من AutoCAD",
                    EntityName = projectName,
                    AppliedFilters = filters,
                    IssuedAt = issuedAt,
                    UserName = userName
                },
                Sections = new List<ReportSection>
                {
                    new SummarySection
                    {
                        Title = "ملخص الكميات المستوردة",
                        SheetName = "تجميع الكميات",
                        Metrics = new List<SummaryMetric>
                        {
                            new("عدد الصفوف المستوردة", ReportValue.FromNumber(items.Count)),
                            new("إجمالي العدد", ReportValue.FromNumber(totalCount), SummaryEmphasis.Total),
                            new("عدد مجموعات التجميع", ReportValue.FromNumber(groups.Count)),
                        }
                    },
                    grouped,
                    detail
                }
            };
        }
    }
}
