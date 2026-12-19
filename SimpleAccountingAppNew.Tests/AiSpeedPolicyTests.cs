using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 7: تسريع المساعد الذكي — نماذج مثبتة بلا اكتشاف، طبقة
    /// إعادة محاولة واحدة داخل مهلة إجمالية للسؤال، صياغة محلية
    /// بدل طلب ثانٍ إلا لتحليل صريح، وتقليص السياق (مخطط/ملاحظات/
    /// أمثلة/سجل) دون كسر فهم المخطط. كلها دوال نقية بلا شبكة
    /// ولا قاعدة حقيقية ولا Drive.
    /// </summary>
    public class AiSpeedPolicyTests
    {
        // ---------- النماذج المثبتة ----------

        [Fact]
        public void Models_ArePinnedFlashForSqlAndLiteForAnswer()
        {
            Assert.Equal("models/gemini-flash-latest", AiSpeedPolicy.SqlModel);
            Assert.Equal("models/gemini-flash-lite-latest", AiSpeedPolicy.AnswerModel);
            Assert.Equal(AiSpeedPolicy.AnswerModel,
                AiSpeedPolicy.AlternateModel(AiSpeedPolicy.SqlModel));
            Assert.Equal(AiSpeedPolicy.SqlModel,
                AiSpeedPolicy.AlternateModel(AiSpeedPolicy.AnswerModel));
        }

        // ---------- المهلة وإعادة المحاولة الواحدة ----------

        [Fact]
        public void Deadline_IsOverallSixtySecondsWithThirtySecondAttempts()
        {
            Assert.Equal(TimeSpan.FromSeconds(60), AiSpeedPolicy.OverallDeadline);
            Assert.Equal(TimeSpan.FromSeconds(30), AiSpeedPolicy.AttemptTimeout);
            Assert.Equal(2, AiSpeedPolicy.MaxAttemptsPerCall);
            Assert.Contains("60", AiSpeedPolicy.TimeoutMessage);
            Assert.Equal(TimeSpan.FromSeconds(30),
                AiSpeedPolicy.AttemptBudget(TimeSpan.FromSeconds(55)));
            Assert.Equal(TimeSpan.FromSeconds(10),
                AiSpeedPolicy.AttemptBudget(TimeSpan.FromSeconds(10)));
        }

        [Theory]
        [InlineData(429, true)]
        [InlineData(500, true)]
        [InlineData(503, true)]
        [InlineData(404, true)] // للنموذج المثبت البديل فقط
        [InlineData(400, false)]
        [InlineData(401, false)]
        [InlineData(403, false)]
        public void ShouldRetry_OnlyTransientOrMissingModel(int status, bool expected)
            => Assert.Equal(expected, AiSpeedPolicy.ShouldRetry(
                0, status, TimeSpan.FromSeconds(50)));

        [Fact]
        public void ShouldRetry_NetworkErrorOnceButNeverTwiceOrPastDeadline()
        {
            Assert.True(AiSpeedPolicy.ShouldRetry(0, null, TimeSpan.FromSeconds(50)));
            Assert.False(AiSpeedPolicy.ShouldRetry(1, null, TimeSpan.FromSeconds(50)));
            Assert.False(AiSpeedPolicy.ShouldRetry(1, 503, TimeSpan.FromSeconds(50)));
            Assert.False(AiSpeedPolicy.ShouldRetry(0, 503, TimeSpan.FromSeconds(2)));
            Assert.False(AiSpeedPolicy.ShouldRetry(0, 503, TimeSpan.Zero));
        }

        [Fact]
        public void RetryDelay_ShortAndRetryAfterCapped()
        {
            Assert.Equal(TimeSpan.FromMilliseconds(800),
                AiSpeedPolicy.RetryDelay(503, null));
            Assert.Equal(TimeSpan.FromSeconds(2),
                AiSpeedPolicy.RetryDelay(429, TimeSpan.FromSeconds(2)));
            Assert.Equal(TimeSpan.FromSeconds(5),
                AiSpeedPolicy.RetryDelay(429, TimeSpan.FromMinutes(1)));
        }

        [Fact]
        public void StageMessages_AreDistinctAndReal()
        {
            var stages = new[]
            {
                AiSpeedPolicy.StagePreparingSchema,
                AiSpeedPolicy.StageBuildingQuery,
                AiSpeedPolicy.StageRunningQuery,
                AiSpeedPolicy.StageFixingQuery,
                AiSpeedPolicy.StagePhrasing,
                AiSpeedPolicy.StageChatting,
                AiSpeedPolicy.StageRetrying
            };
            Assert.All(stages, s => Assert.False(string.IsNullOrWhiteSpace(s)));
            Assert.Equal(stages.Length, stages.Distinct().Count());
        }

        // ---------- الصياغة المحلية بدل طلب ثانٍ ----------

        private static DataTable Table(params (string col, object[] rows)[] columns)
        {
            var table = new DataTable();
            foreach (var (col, _) in columns) table.Columns.Add(col);
            int rowCount = columns.Length == 0 ? 0 : columns[0].rows.Length;
            for (int r = 0; r < rowCount; r++)
            {
                var row = table.NewRow();
                for (int c = 0; c < columns.Length; c++)
                    row[c] = columns[c].rows[r];
                table.Rows.Add(row);
            }
            return table;
        }

        [Fact]
        public void LocalAnswer_SingleValueCountAndEmpty()
        {
            Assert.Equal("لا توجد نتائج مطابقة لسؤالك.",
                AiSpeedPolicy.LocalAnswer(Table(("الرصيد", Array.Empty<object>())), true));
            Assert.Equal("عدد العملاء: 42",
                AiSpeedPolicy.LocalAnswer(
                    Table(("عدد العملاء", new object[] { 42 })), isFinancial: false));
            // قيمة مالية واحدة تحمل العملة، والعدد لا يحملها
            Assert.Contains("ج.م", AiSpeedPolicy.LocalAnswer(
                Table(("رصيد الخزينة", new object[] { "1,250.50" })), isFinancial: true));
        }

        [Fact]
        public void LocalAnswer_MultiRowIsOneSummaryLineForTheTable()
        {
            var table = Table(
                ("العميل", new object[] { "أ", "ب", "ج" }),
                ("الرصيد", new object[] { 1, 2, 3 }));
            Assert.Equal("وجدت 3 نتيجة، والتفاصيل في الجدول التالي.",
                AiSpeedPolicy.LocalAnswer(table, isFinancial: true));
            Assert.Contains("أول 3", AiSpeedPolicy.LocalAnswer(
                table, isFinancial: true, possiblyTruncated: true));
        }

        [Theory]
        [InlineData("من أكبر العملاء رصيدًا؟", false)]
        [InlineData("كم رصيد الخزينة؟", false)]
        [InlineData("حلل أرصدة العملاء", true)]
        [InlineData("اشرح لي سبب ارتفاع المصاريف", true)]
        [InlineData("لماذا زادت المصاريف؟", true)]
        public void NeedsAiPhrasing_OnlyExplicitAnalysis(string question, bool expected)
        {
            var table = Table(("العميل", new object[] { "أ" }));
            Assert.Equal(expected, AiSpeedPolicy.NeedsAiPhrasing(question, table));
        }

        [Fact]
        public void NeedsAiPhrasing_EmptyTableNeverCallsModel()
        {
            var empty = Table(("العميل", Array.Empty<object>()));
            Assert.False(AiSpeedPolicy.NeedsAiPhrasing("حلل النتيجة", empty));
            Assert.False(AiSpeedPolicy.NeedsAiPhrasing("حلل النتيجة", null));
        }

        [Fact]
        public void CapDataForPrompt_CapsLinesAndChars()
        {
            var data = string.Join("\n", Enumerable.Range(1, 100).Select(i => "row" + i));
            var capped = AiSpeedPolicy.CapDataForPrompt(data);
            Assert.True(capped.Split('\n').Length <= 31);
            Assert.Contains("الجدول المعروض", capped);
            var longLine = new string('x', 9000);
            Assert.True(AiSpeedPolicy.CapDataForPrompt(longLine).Length < 4100);
        }

        // ---------- تقليص المخطط ----------

        private const string FullSchema =
            "Clients(ID INTEGER, OwnerName TEXT, Phone TEXT)\n" +
            "Transactions(ID INTEGER, ClientId INTEGER, Amount TEXT, Type INTEGER, Date TEXT)\n" +
            "SuppliersOrContractors(ID INTEGER, Name TEXT)\n" +
            "PurchaseInvoices(ID INTEGER, SupplierOrContractorId INTEGER, TotalAmount TEXT, Payer INTEGER)\n" +
            "SupplierPayments(ID INTEGER, SupplierOrContractorId INTEGER, Amount TEXT)\n" +
            "TreasuryTransactions(ID INTEGER, Amount TEXT, ToAccount TEXT, FromAccount TEXT, Type INTEGER)\n" +
            "TreasuryAccounts(ID INTEGER, Name TEXT)\n" +
            "Employees(ID INTEGER, Name TEXT, Status INTEGER)\n" +
            "SiteProjects(ID INTEGER, Name TEXT, Status TEXT)\n" +
            "Notifications(ID INTEGER, Title TEXT)";

        [Fact]
        public void SelectSchema_ClientQuestionGetsClientAndTransactionsOnly()
        {
            var picked = AiSpeedPolicy.SelectSchema(FullSchema, "من أكبر العملاء رصيدًا؟");
            Assert.Contains("Clients(", picked);
            Assert.Contains("Transactions(", picked);
            Assert.DoesNotContain("Notifications(", picked);
            Assert.DoesNotContain("Employees(", picked);
            Assert.True(picked.Length < FullSchema.Length / 2);
        }

        [Fact]
        public void SelectSchema_SupplierQuestionGetsInvoicesAndPayments()
        {
            var picked = AiSpeedPolicy.SelectSchema(FullSchema, "كم المستحق للموردين؟");
            Assert.Contains("SuppliersOrContractors(", picked);
            Assert.Contains("PurchaseInvoices(", picked);
            Assert.Contains("SupplierPayments(", picked);
            Assert.DoesNotContain("SiteProjects(", picked);
        }

        [Fact]
        public void SelectSchema_UnknownQuestionFallsBackToFullCompactSchema()
        {
            var picked = AiSpeedPolicy.SelectSchema(FullSchema, "سؤال غامض بلا كلمات معروفة تمامًا");
            foreach (var table in new[]
                     {
                         "Clients", "Transactions", "Employees",
                         "SiteProjects", "Notifications"
                     })
                Assert.Contains(table + "(", picked);
            // مضغوط: أنواع الأعمدة العادية محذوفة
            Assert.True(picked.Length < FullSchema.Length);
            Assert.DoesNotContain("OwnerName TEXT", picked);
        }

        [Fact]
        public void CompactSchemaLine_KeepsTypeOnlyWhereItDecidesTheCondition()
        {
            var line = AiSpeedPolicy.CompactSchemaLine(
                "Employees(ID INTEGER, Name TEXT, Status INTEGER, HireDate TEXT)");
            Assert.Equal("Employees(ID, Name, Status INTEGER, HireDate TEXT)", line);
        }

        // ---------- تقليص ملاحظات العمل والأمثلة والسجل ----------

        private const string Notes =
            "نظام محاسبة لمكتب هندسي في مصر: عملاء وموردون وخزينة. العملة جنيه مصري (ج.م)." +
            "\n\nقواعد حسابات الخزينة: " +
            "- قيم Type: 0=وارد، 5=إيداع. " +
            "- الدخل الموحّد في التقارير = Type IN (0,5). " +
            "- رصيد العميل = وارد ناقص مصروف. " +
            "- رصيد المورد المستحق = فواتير المكتب ناقص دفعاته. " +
            "- رصيد الخزينة الرسمي = كاش+بنك+محفظة+عهد. " +
            "\n\nجداول المصدر: " +
            "- TreasuryTransactions هو مصدر الحقيقة لحسابات الخزينة. " +
            "- Transactions هو معاملات العملاء والموردين والعمال فقط. " +
            "\n\nالعلاقات المهمة: " +
            "- Clients.ID ← Transactions.ClientId (معاملات العملاء). " +
            "- Employees.Id ← TreasuryTransactions.EmployeeId. Employees.Status: 0=نشط.";

        [Fact]
        public void SelectBusinessNotes_ClientBalanceDropsTreasuryAndSupplierRules()
        {
            var picked = AiSpeedPolicy.SelectBusinessNotes(Notes, "كم رصيد العميل فلان؟");
            Assert.Contains("رصيد العميل", picked);
            Assert.Contains("مصدر الحقيقة", picked);
            Assert.DoesNotContain("رصيد المورد", picked);
            Assert.DoesNotContain("رصيد الخزينة الرسمي", picked);
            Assert.True(picked.Length < Notes.Length);
        }

        [Fact]
        public void SelectBusinessNotes_TreasuryQuestionKeepsTreasuryRule()
        {
            var picked = AiSpeedPolicy.SelectBusinessNotes(Notes, "كم في الخزينة الآن؟");
            Assert.Contains("رصيد الخزينة الرسمي", picked);
            Assert.DoesNotContain("رصيد العميل", picked);
        }

        [Fact]
        public void SelectBusinessNotes_UnrecognizedNotesReturnedWhole()
        {
            const string odd = "ملاحظة واحدة بلا بنية معروفة إطلاقًا";
            Assert.Equal(odd, AiSpeedPolicy.SelectBusinessNotes(odd, "كم رصيد العميل؟"));
        }

        [Fact]
        public void SelectFewShotExamples_PicksClosestTwo()
        {
            const string examples =
                "Examples:\n" +
                "Question: كم عدد العملاء؟\nAnswer: SELECT COUNT(*) FROM Clients\n\n" +
                "Question: من أكبر الموردين مستحقاً؟\nAnswer: SELECT Name FROM SuppliersOrContractors\n\n" +
                "Question: ما رصيد الخزينة الحالي؟\nAnswer: SELECT SUM(Amount) FROM TreasuryTransactions\n\n" +
                "Question: كم المشاريع النشطة؟\nAnswer: SELECT COUNT(*) FROM SiteProjects";
            var picked = AiSpeedPolicy.SelectFewShotExamples(
                examples, "من أكبر الموردين مستحقاً على المكتب؟");
            Assert.Contains("الموردين", picked);
            Assert.DoesNotContain("SiteProjects", picked);
            Assert.True(picked.Length < examples.Length);
        }

        [Fact]
        public void History_SentOnlyForFollowUpsAndCapped()
        {
            var history = new List<(string, string)>
            {
                ("سؤال أول", new string('أ', 900)),
                ("سؤال ثانٍ", "إجابة"),
                ("سؤال ثالث", "إجابة"),
                ("سؤال رابع", "إجابة")
            };
            Assert.Equal(string.Empty, AiSpeedPolicy.FormatHistory(history,
                "ما إجمالي إيرادات المكتب من عقود التراخيص خلال الربع الأول من العام الحالي بالتفصيل؟"));
            var followUp = AiSpeedPolicy.FormatHistory(history, "طيب والموردين؟");
            Assert.Contains("سؤال رابع", followUp);
            Assert.DoesNotContain("سؤال أول", followUp);
            Assert.True(followUp.Length < 1500);
        }
    }
}
