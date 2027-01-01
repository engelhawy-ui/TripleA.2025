using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — قسم اتحاد الملاك في الواجهة
    /// (Views/Plan4/OwnersUnionSectionContent): عقد الشاشة
    /// نصيًا بلا بناء واجهة — تسعة تبويبات عربية RTL، ربط
    /// بمنطق Plan4 نفسه (دفتر الصناديق والحوكمة) لا حساب
    /// موازٍ، وبالبيانات الفعلية عبر خدمة الاتحاد القائمة
    /// وOwnersOperationalAdapter وفوقها طبقة Plan4 محفوظة
    /// دائمًا عبر OwnersRepository (صناديق وحوكمة)،
    /// وبيانات تجريبية موسومة ذاكرية أو حالة فارغة صادقة،
    /// نص برمز الثيم الأبيض/الأسود وحده، وجداول بلا تظليل.
    /// كل معالج حدث في XAML موجود في الكود، وكل ربط عمود
    /// له خاصية صف مقابلة.
    /// </summary>
    public class Plan4OwnersSectionUiTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Source(params string[] parts) =>
            File.ReadAllText(Path.Combine(RepoRoot(),
                Path.Combine(parts))).Replace("\r\n", "\n");

        private static string Xaml() => Source(
            "Views", "Plan4", "OwnersUnionSectionContent.xaml");

        // الصفحة موزعة partials (Part2/Part3): الفحص على
        // مجموعها، مع تطبيع فواصل الأسطر قبل نقطة النداء
        // المؤهل (Type\n.Member) حتى لا يفشل الربط الموجود
        // بسبب التفاف سطر فقط.
        private static string Code() => Regex.Replace(
            Source("Views", "Plan4",
                "OwnersUnionSectionContent.xaml.cs")
            + Source("Views", "Plan4",
                "OwnersUnionSectionContent.Part2.cs")
            + Source("Views", "Plan4",
                "OwnersUnionSectionContent.Part3.cs"),
            @"(?<=\w)\s*\n\s*(?=\.)", "");

        [Fact]
        public void Section_IsArabicRtl_WithNineTabs()
        {
            string xaml = Xaml();
            Assert.Contains(
                "x:Class=\"SimpleAccountingAppNew.Views.Plan4." +
                "OwnersUnionSectionContent\"", xaml);
            Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
            Assert.Contains("اتحاد الملاك — خطة 4", xaml);
            foreach (string tab in new[]
            {
                "الصناديق", "الخطط", "الإيصالات",
                "أعمار المتأخرات", "الاجتماعات", "الصيانة",
                "الميزانية والموردون", "المطابقة والإقفال",
                "الأشخاص والملكية وخطط الرسوم"
            })
                Assert.Contains($"Header=\"{tab}\"", xaml);
            Assert.Equal(9, Regex.Matches(xaml, "<TabItem ").Count);
        }

        [Fact]
        public void Section_BindsToPlan4Logic_NotParallelMath()
        {
            string code = Code();
            // دفتر الصناديق والإيصالات والأعمار من Plan4
            foreach (string api in new[]
            {
                "OwnersUnionFundLedger", "AddClaim",
                "IssueReceipt", "ReverseReceipt", "RecordExpense",
                "Transfer", "FundBalances", "Receipts()",
                "ArrearsAging", "OwnersUnionReceiptText.Format",
                "ArabicName()"
            })
                Assert.Contains(api, code);
            // الحوكمة: نصاب وقرارات وخطط وأوامر شغل ولوحة
            foreach (string api in new[]
            {
                "OwnersMeetingLogic.ValidateMeeting",
                "OwnersMeetingLogic.EvaluateQuorum",
                "OwnersResolutionLogic.Tally",
                "OwnersResolutionLogic.StatusAfterTally",
                "PreventiveMaintenanceLogic.Evaluate",
                "PreventiveMaintenanceLogic.DueWorklist",
                "OwnersWorkOrderLogic.Summarize",
                "OwnersWorkOrderLogic.IsOverdue",
                "OwnersWorkOrderLogic.DraftFromMaintenance",
                "OwnersGovernanceSummaryLogic.BuildDashboard"
            })
                Assert.Contains(api, code);
            // ربط حقيقي وحفظ دائم: تحميل عند الفتح بخدمة
            // الاتحاد القائمة على AppDbContext وتحويل
            // بالمحوّل، وطبقة Plan4 (صناديق/حوكمة) تُحفظ
            // عبر OwnersRepository وتُسترجع عند الفتح.
            foreach (string wired in new[]
            {
                "LoadOperationalAsync",
                "AppDbContextFactory.Default.CreateDbContext()",
                "new OwnersUnionService(context)",
                "OwnersOperationalAdapter",
                "LoadPlan4LayerAsync",
                "new OwnersRepository(context)",
                "repository.SaveChangesAsync()",
                "طبقة Plan4 محفوظة دائمًا",
                // مهمتا 57/58: خدمات القسم المحفوظة
                "OwnersSectionMoneyService",
                "OwnersSectionBudgetService",
                "SyncMirrorClaimsAsync",
                "IssueReceiptAsync", "ReverseReceiptAsync",
                "ApplyAdvanceAsync", "BudgetVarianceAsync",
                "PayVendorInvoiceAsync",
                "ReconcileBankAccountAsync",
                "ClosePeriodAsync", "OwnersBoardPackLogic.Build"
            })
                Assert.Contains(wired, code);
        }

        [Fact]
        public void Section_DemoIsLabeled_AndEmptyIsHonest()
        {
            string xaml = Xaml();
            string code = Code();
            Assert.Contains("البيانات التجريبية الموسومة", xaml);
            Assert.Contains("البيانات الفعلية المحفوظة", xaml);
            // التجريبي وحده ذاكري لا يُحفظ، والفعلي محفوظ
            // (نصا الوضع في الكود لا في XAML الثابت).
            Assert.Contains(
                "في الذاكرة فقط ولا تُحفظ", code);
            Assert.Contains(
                "البيانات الفعلية المحفوظة", code);
            Assert.Contains("LoadDemo()", code);
            Assert.Contains("LoadEmpty()", code);
            Assert.Contains("حالة فارغة صادقة", code);
            // كل تبويب له نص حالة فارغة صريح
            foreach (string empty in new[]
            {
                "MovementsEmptyText", "PlansEmptyText",
                "ReceiptsEmptyText", "AgingEmptyText",
                "MeetingsEmptyText", "ResolutionsEmptyText",
                "WorkOrdersEmptyText", "InstallmentsEmptyText",
                "BudgetEmptyText", "VendorInvoicesEmptyText",
                "BankLinesEmptyText", "PeriodClosesEmptyText"
            })
            {
                Assert.Contains($"x:Name=\"{empty}\"", xaml);
                Assert.Contains(empty + ".Visibility", code);
            }
            // الإجراءات ممنوعة في الفراغ حتى لا يُخترع رقم
            Assert.Contains("RequireDemo", code);
            Assert.Contains("لا يُنشأ رقم من", code);
        }

        [Fact]
        public void Section_TextIsBlackWhiteThemeTokenOnly()
        {
            string xaml = Xaml();
            // كل Foreground في الشاشة هو رمز النص الأبيض/الأسود
            var foregrounds = Regex.Matches(xaml,
                    "Foreground\"?\\s*(?:Value=|=)\"([^\"]+)\"")
                .Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(foregrounds);
            Assert.All(foregrounds, value => Assert.Equal(
                "{DynamicResource UiTextBrush}", value));
            // لا ألوان صريحة ولا رموز نص ملوّنة/ثانوية
            Assert.DoesNotMatch("#[0-9A-Fa-f]{6}", xaml);
            foreach (string banned in new[]
            {
                "UiTextSecondaryBrush", "UiDanger", "UiSuccess",
                "UiWarning", "UiPrimary", "UiOnColorBrush",
                "UiSurfaceAltBrush", "UiSelected", "UiHoverBrush"
            })
                Assert.DoesNotContain(banned, xaml);
        }

        [Fact]
        public void Section_TablesHaveNoShading()
        {
            string xaml = Xaml();
            // الصف والبديل على السطح نفسه: لا تظليل متناوب
            Assert.Contains(
                "Property=\"RowBackground\" " +
                "Value=\"{DynamicResource UiSurfaceBrush}\"", xaml);
            Assert.Contains(
                "Property=\"AlternatingRowBackground\" " +
                "Value=\"{DynamicResource UiSurfaceBrush}\"", xaml);
            // المرور والتحديد لا يلوّنان الصف أو الخلية
            foreach (string trigger in new[]
            {
                "IsMouseOver", "IsSelected"
            })
            {
                var blocks = Regex.Matches(xaml,
                    "Property=\"" + trigger + "\" Value=\"True\">" +
                    "\\s*<Setter Property=\"Background\" " +
                    "Value=\"([^\"]+)\"");
                Assert.NotEmpty(blocks);
                Assert.All(blocks.Cast<Match>(), block =>
                    Assert.Equal(
                        "{DynamicResource UiSurfaceBrush}",
                        block.Groups[1].Value));
            }
            // كل جدول يستخدم أنماط القسم غير المظللة
            int grids = Regex.Matches(xaml, "<DataGrid ").Count;
            Assert.True(grids >= 7);
            Assert.Equal(grids, Regex.Matches(xaml,
                "Style=\"\\{StaticResource OuGridStyle\\}\"").Count);
            Assert.Equal(grids, Regex.Matches(xaml,
                "RowStyle=\"\\{StaticResource OuGridRowStyle\\}\""
                ).Count);
            Assert.Equal(grids, Regex.Matches(xaml,
                "CellStyle=\"\\{StaticResource OuGridCellStyle\\}\""
                ).Count);
        }

        [Fact]
        public void Section_EveryXamlHandlerExistsInCode()
        {
            string xaml = Xaml();
            string code = Code();
            var handlers = Regex.Matches(xaml,
                    "(?:Click|SelectionChanged)=\"([A-Za-z0-9_]+)\"")
                .Select(m => m.Groups[1].Value)
                .Distinct().ToList();
            Assert.NotEmpty(handlers);
            Assert.All(handlers, handler => Assert.Contains(
                "void " + handler + "(", code));
        }

        [Fact]
        public void Section_EveryColumnBindingHasRowProperty()
        {
            string xaml = Xaml();
            string code = Code();
            var bindings = Regex.Matches(xaml,
                    "Binding=\"\\{Binding ([A-Za-z0-9_]+)")
                .Select(m => m.Groups[1].Value)
                .Distinct().ToList();
            Assert.NotEmpty(bindings);
            Assert.All(bindings, binding =>
            {
                Assert.Contains("public ", code);
                Assert.Contains(" " + binding + " { get;", code);
            });
        }

        [Fact]
        public void Section_EveryNamedControlUsedInCodeExists()
        {
            string xaml = Xaml();
            string code = Code();
            var names = new HashSet<string>(Regex.Matches(xaml,
                    "x:Name=\"([A-Za-z0-9_]+)\"")
                .Select(m => m.Groups[1].Value));
            // عناصر يلمسها الكود مباشرة يجب أن تكون في XAML
            foreach (string used in new[]
            {
                "ModeStatusText", "DashboardSummaryText",
                "ActionStatusText", "FundsGrid", "MovementsGrid",
                "PlansGrid", "ReceiptsGrid", "ReceiptPreviewBox",
                "AgingGrid", "MeetingsGrid", "QuorumText",
                "ResolutionsGrid", "WorkOrdersGrid",
                "ExpenseFundCombo", "TransferFromCombo",
                "TransferToCombo", "ReceiptUnitCombo",
                "ReceiptAdvanceFundCombo", "OwnersTabs"
            })
            {
                Assert.Contains(used, names);
                Assert.Contains(used, code);
            }
        }
    }
}
