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
    /// بناء مستند مقايسة/سلة الكميات لنواة التصدير الموحدة: قيم مكتوبة
    /// النوع، إجمالي Excel بصيغة SUM حية (خلية الإجمالي فارغة عمدًا)،
    /// ومصدر وشرح حساب لكل بند كما أُضيف من الحاسبة/التعرف.
    /// ملحوظة نواة: لا توجد صيغة ضرب لكل بند (كمية×سعر) في ReportDocument؛
    /// إجمالي البند قيمة محسوبة، والإجمالي العام وحده صيغة حية.
    /// </summary>
    internal static class AutoCadBasketReportBuilder
    {
        /// <summary>تحقق قبل التصدير؛ null = صالح. يرفض السالب وغير المحدود والاسم الحر.</summary>
        public static string? Validate(
            IReadOnlyList<AutoCADImportPage.BasketLine> lines,
            string? clientText, bool clientMatched,
            string? supplierText, bool supplierMatched)
        {
            if (lines.Count == 0)
                return "المقايسة فارغة — أضف بندًا واحدًا على الأقل قبل التصدير.";
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (!double.IsFinite(line.Quantity) || !double.IsFinite(line.UnitPrice))
                    return $"البند رقم {i + 1} «{line.Description}» كميته أو سعره ليس رقمًا صالحًا — صحّحه قبل التصدير.";
                if (line.Quantity < 0 || line.UnitPrice < 0)
                    return $"البند رقم {i + 1} «{line.Description}» كميته أو سعر وحدته بالسالب — لا يمكن تصدير مقايسة بقيم سالبة.";
            }
            if (!string.IsNullOrWhiteSpace(clientText) && !clientMatched)
                return $"اسم العميل «{clientText.Trim()}» مكتوب يدويًا ولا يطابق عميلًا مسجلًا — اختر العميل من القائمة أو امسح الاسم قبل التصدير.";
            if (!string.IsNullOrWhiteSpace(supplierText) && !supplierMatched)
                return $"اسم المورد «{supplierText.Trim()}» مكتوب يدويًا ولا يطابق موردًا مسجلًا — اختر المورد من القائمة أو امسح الاسم قبل التصدير.";
            return null;
        }

        public static ReportDocument Build(
            IReadOnlyList<AutoCADImportPage.BasketLine> lines,
            string? clientName, string? clientCode, string? supplierName,
            string? projectName, DateTime issuedAt,
            string officeName, string? logoPath = null, string? userName = null)
        {
            decimal grandTotal = lines.Sum(l => (decimal)l.Total);
            var filters = new List<string> { $"عدد البنود: {lines.Count}" };
            if (!string.IsNullOrWhiteSpace(clientName))
                filters.Add("العميل: " + clientName +
                    (string.IsNullOrWhiteSpace(clientCode) ? "" : $" ({clientCode})"));
            if (!string.IsNullOrWhiteSpace(supplierName))
                filters.Add("المورد: " + supplierName);
            if (!string.IsNullOrWhiteSpace(projectName))
                filters.Add("المشروع: " + projectName);

            var table = new TableSection
            {
                Title = "بنود المقايسة",
                SheetName = "المقايسة",
                EmptyText = "لا توجد بنود في المقايسة.",
                Columns = new List<ReportColumn>
                {
                    new("index", "م", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 42),
                    new("unit", "الوحدة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("quantity", "الكمية", ReportValueKind.Quantity, 14),
                    new("unitPrice", "سعر الوحدة", ReportValueKind.Money, 16),
                    new("total", "الإجمالي", ReportValueKind.Money, 18, isSummable: true),
                    new("source", "المصدر", ReportValueKind.Text, 20),
                    new("explanation", "شرح الحساب", ReportValueKind.Text, 42),
                }
            };
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromText(l.Description),
                    ReportValue.FromText(l.Unit),
                    ReportValue.FromQuantity((decimal)l.Quantity),
                    ReportValue.FromMoney((decimal)l.UnitPrice),
                    ReportValue.FromMoney((decimal)l.Total),
                    ReportValue.FromText(string.IsNullOrWhiteSpace(l.Source) ? "إدخال/تعديل يدوي في المقايسة" : l.Source),
                    ReportValue.FromText(l.Explanation)));
            }
            if (lines.Count > 0)
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty,
                    ReportValue.FromText("الإجمالي العام"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, // SUM حية في Excel، ومجموع البيانات في باقي الصيغ
                    ReportValue.Empty, ReportValue.Empty));

            return new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName,
                    LogoPath = logoPath,
                    ReportType = "مقايسة_كميات",
                    Title = "مقايسة كميات",
                    EntityName = !string.IsNullOrWhiteSpace(projectName) ? projectName : clientName,
                    EntityCode = string.IsNullOrWhiteSpace(projectName) ? clientCode : null,
                    AppliedFilters = filters,
                    IssuedAt = issuedAt,
                    UserName = userName
                },
                Sections = new List<ReportSection>
                {
                    new SummarySection
                    {
                        Title = "ملخص المقايسة",
                        SheetName = "المقايسة",
                        Metrics = new List<SummaryMetric>
                        {
                            new("عدد البنود", ReportValue.FromNumber(lines.Count)),
                            new("العميل", ReportValue.FromText(clientName)),
                            new("المورد", ReportValue.FromText(supplierName)),
                            new("المشروع", ReportValue.FromText(projectName)),
                            new("الإجمالي العام", ReportValue.FromMoney(grandTotal), SummaryEmphasis.Total),
                        }
                    },
                    table
                }
            };
        }
    }
}
