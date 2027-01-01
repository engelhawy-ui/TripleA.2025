using System;
using System.IO;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using SimpleAccountingAppNew.Views.Plan4;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 PostgreSQL — واجهة الجاهزية والترحيل والمطابقة:
    /// صفحة عربية RTL مربوطة بمنطق التدقيق والخطة والمطابقة،
    /// تدقيقها عند الفتح على نموذج EF الحقيقي الوصفي عبر
    /// AppDbContext (بلا قراءة صفوف بيانات)، بتنبيه صريح
    /// أن لا تشغيل فعلي بعد وزر تنفيذ معطَّل،
    /// ورموز ثيم فقط وبلا تظليل. فحص نصي للمصدر (لا بناء
    /// واجهة في الاختبار) مع فحص عناوين عربية نقية.
    /// </summary>
    public class Plan4PostgresUiTests
    {
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Read(params string[] parts)
        {
            string path = FindRepoRoot();
            foreach (string part in parts)
                path = Path.Combine(path, part);
            return File.ReadAllText(path);
        }

        private static string Xaml() =>
            Read("Views", "Plan4", "PostgresContent.xaml");

        private static string Code() =>
            Read("Views", "Plan4", "PostgresContent.xaml.cs");

        [Fact]
        public void Page_IsArabicRtl_WithReadinessPlanAndReconciliation()
        {
            string xaml = Xaml();
            Assert.Contains(
                "x:Class=\"SimpleAccountingAppNew.Views.Plan4." +
                "PostgresContent\"", xaml);
            Assert.Contains("FlowDirection=\"RightToLeft\"", xaml);
            Assert.Contains("جاهزية PostgreSQL والترحيل والمطابقة",
                xaml);
            Assert.Contains("١) جاهزية النموذج", xaml);
            Assert.Contains("٢) خطة الترحيل وبواباتها", xaml);
            Assert.Contains("٣) مطابقة المصدر والهدف", xaml);
            foreach (string grid in new[]
                     {
                         "FindingsGrid", "MappingsGrid",
                         "StepsGrid", "ReconciliationGrid"
                     })
                Assert.Contains($"x:Name=\"{grid}\"", xaml);
        }

        [Fact]
        public void Page_WarnsNoActualRunYet_AndExecuteIsDisabled()
        {
            // الصفحة تطورت (مهمتا 61 و63): مزوّد فعلي خلف
            // تفعيل صريح، وتنفيذ الترحيل لاستيراد SQLite
            // قديم فقط ومحجوب بالبوابات ومعطَّل ابتداءً،
            // بلا قطع عن SQLite وبلا سقوط صامت إليه.
            string xaml = Xaml();
            Assert.Contains(
                "تنبيه: مزوّد فعلي خلف تفعيل صريح — ولا قطع عن SQLite",
                xaml);
            Assert.Contains("ولا سقوط إلى SQLite", xaml);
            Assert.Contains(
                "تنفيذ الترحيل أدناه لاستيراد ملف SQLite قديم فقط",
                xaml);
            Assert.Contains("ExecuteMigrationButton", xaml);
            Assert.Contains("IsEnabled=\"False\"", xaml);

            string code = Code();
            Assert.Contains("لا تشغيل من الصفحة", code);
            // الربط الحقيقي الوحيد: وصف جداول مبني عند الفتح
            // من بيانات نموذج EF الوصفية في الملف الجزئي،
            // بلا قراءة صفوف بيانات لهذا التدقيق.
            Assert.Contains("LoadRealModelDescriptors()", code);
            string modelAudit = Read("Views", "Plan4",
                "PostgresContent.ModelAudit.cs");
            Assert.Contains(
                "AppDbContextFactory.Default.CreateDbContext()",
                modelAudit);
            Assert.Contains("BuildDescriptorsFromModel(db.GetService<IDesignTimeModel>().Model)",
                modelAudit);
            Assert.Contains("لم تُقرأ صفوف بيانات", modelAudit);
            // لا منفّذ خفي خلف الصفحة: المزوّد الفعلي
            // (Npgsql) خلف التفعيل الصريح وحده، وبلا سلسلة
            // اتصال مكشوفة ولا تنفيذ أوامر ولا نسخ خفي.
            foreach (string forbidden in new[]
                     {
                         "ConnectionString",
                         "ExecuteNonQuery", "Process.Start",
                         "SqliteConnection", "SaveChanges"
                     })
            {
                Assert.DoesNotContain(forbidden, code);
                Assert.DoesNotContain(forbidden, modelAudit);
            }
        }

        [Fact]
        public void Page_IsBoundToPlan4PostgresLogic()
        {
            string code = Code();
            Assert.Contains("PostgresModelAudit.Audit(", code);
            Assert.Contains("PostgresMigrationPlanner.Build(", code);
            Assert.Contains("PostgresReconciliation.Compare(", code);
            Assert.Contains("public void ShowData(", code);
            Assert.Contains("PgTableDescriptor", code);
            Assert.Contains("PgTableSnapshot", code);
            Assert.Contains("PgMigrationPlanOptions", code);
            // الحالة الفارغة معلنة، لا جاهزية مدّعاة بلا وصف.
            Assert.Contains("لم يُسلَّم وصف جداول بعد", code);
            Assert.Contains("لا لقطات مصدر/هدف بعد", code);

            string xaml = Xaml();
            foreach (string binding in new[]
                     {
                         "{Binding SeverityLabel}", "{Binding Code}",
                         "{Binding PostgresType}",
                         "{Binding PhaseLabel}", "{Binding GateLabel}",
                         "{Binding StatusLabel}",
                         "{Binding MoneyDifferencesLabel}"
                     })
                Assert.Contains(binding, xaml);
        }

        [Fact]
        public void Page_UsesThemeTokensOnly_WithoutShadow()
        {
            string xaml = Xaml();
            Assert.DoesNotContain("DropShadow", xaml);
            Assert.DoesNotContain("Effect=", xaml);
            Assert.DoesNotContain("UiShadowBrush", xaml);
            // لا لون صلب: كل لون من رموز الثيم الديناميكية.
            Assert.False(Regex.IsMatch(xaml,
                "(Background|Foreground|BorderBrush)=\"" +
                "(#[0-9A-Fa-f]{3,8}|White|Black|Gray|Red|Green)\""),
                "لون صلب في صفحة PostgreSQL");
            foreach (string token in new[]
                     {
                         "UiContentBackgroundBrush", "UiSurfaceBrush",
                         "UiTextBrush", "UiTextSecondaryBrush",
                         "UiBorderBrush", "UiWarningSoftBrush",
                         "UiWarningBrush", "UiWarningTextBrush",
                         "UiDangerTextBrush"
                     })
                Assert.Contains(
                    "{DynamicResource " + token + "}", xaml);
            Assert.Contains("ShellCardStyle", xaml);
            Assert.Contains("ShellPrimaryButtonStyle", xaml);
        }

        [Fact]
        public void Labels_AreArabicForEveryEnumValue()
        {
            Assert.Equal("مانع", PostgresContent.SeverityLabel(
                PgFindingSeverity.Blocker));
            Assert.Equal("تحذير", PostgresContent.SeverityLabel(
                PgFindingSeverity.Warning));
            Assert.Equal("معلومة", PostgresContent.SeverityLabel(
                PgFindingSeverity.Info));

            foreach (PgMigrationPhase phase in
                     Enum.GetValues<PgMigrationPhase>())
            {
                string label = PostgresContent.PhaseLabel(phase);
                Assert.False(string.IsNullOrWhiteSpace(label));
                Assert.NotEqual(phase.ToString(), label);
            }
            Assert.Equal("ما قبل الطيران",
                PostgresContent.PhaseLabel(
                    PgMigrationPhase.Preflight));
            Assert.Equal("القطع والرجوع",
                PostgresContent.PhaseLabel(
                    PgMigrationPhase.Cutover));

            foreach (PgReconciliationStatus status in
                     Enum.GetValues<PgReconciliationStatus>())
            {
                string label = PostgresContent.StatusLabel(status);
                Assert.False(string.IsNullOrWhiteSpace(label));
                Assert.NotEqual(status.ToString(), label);
            }
            Assert.Equal("متطابق", PostgresContent.StatusLabel(
                PgReconciliationStatus.Match));
            Assert.Equal("ناقص في الهدف",
                PostgresContent.StatusLabel(
                    PgReconciliationStatus.MissingInTarget));
        }
    }
}
