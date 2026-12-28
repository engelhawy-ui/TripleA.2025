// ClientProjectReportBuilder.Financial.cs
// جزء من ClientProjectReportBuilder: قسم الحسابات ورصيد العميل وتفصيلها — نُقل حرفيًا من ClientProjectReportBuilder.cs بلا تغيير سلوك.
using System.Globalization;
using System.IO;
using System.IO.Compression;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class ClientProjectReportBuilder
    {
        // القسم المالي عرضٌ فقط بلا أي تغيير محاسبي: الصفر الذي
        // يعني «لا شيء مسجل بعد» يُشرح بجملة أو يُحذف سطره، ولا
        // تُعرض أصفار متتالية تبدو متناقضة مع إنجاز قائم.
        /// <summary>
        /// هل سيعرض قسم «رصيد العميل» صافيًا محسوبًا فعلًا؟
        /// أسطر منع الازدواج في قسمي الأتعاب والنيابة تستند
        /// إليه فلا تدّعي صافيًا غير معروض.
        /// </summary>
        internal static bool NetIsComputed(SiteReportData data)
            => data.Client != null
               && data.ProjectCosts is { FeesLoadFailed: false } costs
               && (costs.ProjectCosts != 0m || costs.AccruedFees != 0m
                   || costs.PassThroughPaidByOffice != 0m
                   || costs.ClientDirectCosts != 0m
                   || costs.ClientDirectPayableCosts != 0m
                   || costs.CostsOnClientAccount != 0m);

        /// <summary>
        /// وسم مكونات «إجمالي تحمل العميل» بنطاقه الفعلي: تكاليف
        /// هذا المشروع + نيابة هذا المشروع وحده + الأتعاب
        /// المستحقة، بالمكونات الحاضرة فقط حتى يطابق الوسم الرقم.
        /// </summary>
        internal static string TotalClientBorneLabel(
            SiteReportProjectCosts costs)
        {
            var parts = new List<string>();
            if (costs.ProjectCosts != 0m)
                parts.Add("تكاليف المشروع");
            if (costs.PassThroughPaidByOffice != 0m)
                parts.Add("ما دفعه المكتب نيابةً عنه في هذا المشروع");
            if (costs.AccruedFees != 0m)
                parts.Add("الأتعاب المستحقة");
            if (parts.Count == 0)
                parts.Add("تكاليف المشروع المسجلة");
            return "إجمالي تحمل العميل (" + string.Join(" + ", parts) + ")";
        }

        /// <summary>
        /// سطر منع الازدواج تحت «المتبقي» في قسم الأتعاب: المتبقي
        /// داخل تسوية الصافي أصلًا فلا يُضاف إليه. بلا صافي
        /// محسوب (تقرير مشروع داخلي) يُعرَّف المتبقي فقط ولا
        /// يُدّعى صافي غير معروض.
        /// </summary>
        internal static SummaryMetric RemainingFeesNote(bool netComputed)
            => Text(
                netComputed ? "المتبقي والصافي" : "تعريف المتبقي",
                netComputed
                    ? "المتبقي أعلاه داخل تسوية «الصافي» في قسم " +
                      "«رصيد العميل» أصلًا: الأتعاب المستحقة مخصومة " +
                      "في الصافي والمحصّل ضمن مقبوضات حساب العميل، " +
                      "فلا يُضاف المتبقي إلى الصافي ولا يُخصم منه " +
                      "مرة أخرى."
                    : "المتبقي = إجمالي الأتعاب المستحقة − المحصّل " +
                      "المخصَّص مقابل أتعاب هذا العقد.");

        /// <summary>
        /// وسم نطاق قسم النيابة ومنع ازدواج متبقيه مع الصافي:
        /// القسم إجمالي عقد الإشراف كله، والصافي يحتسب نيابة
        /// هذا المشروع وحده (والمسترد وفواتير شراء المكتب
        /// المسندة لبند في حساب العميل أصلًا).
        /// </summary>
        internal static SummaryMetric RecoverableScopeNote(bool netComputed)
            => Text(
                netComputed ? "نطاق هذا القسم والصافي" : "نطاق هذا القسم",
                "أرقام هذا القسم إجمالي عقد الإشراف كله (كل " +
                "مشاريعه وفواتير شراء المكتب المسندة لبند أتعاب)، " +
                "لا هذا المشروع وحده" +
                (netComputed
                    ? "؛ «الصافي» أعلاه يحتسب نيابة هذا المشروع فقط، " +
                      "والمسترد وارد في حساب العميل أصلًا وفواتير " +
                      "شراء المكتب المسندة لبند داخل تكاليف المشروع " +
                      "ومقابلة بقيودها على حسابه، فلا يُضاف " +
                      "«المتبقي» هنا إلى الصافي مرة أخرى."
                    : "؛ نيابة هذا المشروع وحدها هي ما يدخل تسوية " +
                      "رصيد العميل."));

        /// <summary>
        /// تسوية رصيد العميل بتعريف واحد يطابق أرقام التقرير نفسه:
        /// مقبوضات حسابه ومصروفاته ومرايا أتعابه المسجلة عليه
        /// تعطي رصيد حسابه، ثم تُخصم تكاليف هذا المشروع (بعد
        /// إضافة ما دفعه العميل مباشرة للموردين لمقبوضاته،
        /// ومقابلة ما سيدفعه مباشرة غير المسدد بعد الداخل في
        /// التكاليف حتى لا يظهر مستحقًا للمكتب، ومقابلة ما سُجل
        /// من التكاليف والنيابة أصلًا على حسابه بقيود
        /// CostOfPurchase/Expense حتى لا تُخصم مرتين) وأتعاب
        /// إشرافه غير المسجلة على حسابه بعد، فيخرج صافي واحد
        /// لا واردٌ وحده يوهم بفائض قبل خصم التكاليف والأتعاب.
        /// عرض فقط: لا قيد يُنشأ ولا يُعدَّل.
        /// </summary>
        internal static SummarySection ClientBalanceSection(
            SiteReportData data, DateTime? issuedAt = null)
        {
            var client = data.Client!;
            var costs = data.ProjectCosts;
            var metrics = new List<SummaryMetric>();

            // تقرير العميل مختصر: المقبوضات والتكاليف والأتعاب
            // والرصيد مرة واحدة فقط، بلا إعادة في أقسام لاحقة.
            if (client.IncomeTotal != 0m)
                metrics.Add(new SummaryMetric("مقبوضات العميل",
                    ReportValue.FromMoney(client.IncomeTotal),
                    SummaryEmphasis.Income));

            if (costs != null)
            {
                var projectCosts = costs.ProjectCosts + costs.PassThroughPaidByOffice;
                if (projectCosts != 0m)
                    metrics.Add(new SummaryMetric("تكاليف المشروع",
                        ReportValue.FromMoney(-projectCosts),
                        SummaryEmphasis.Expense));
                if (costs.ClientDirectCosts != 0m)
                    metrics.Add(new SummaryMetric("منها دفعها العميل مباشرة",
                        ReportValue.FromMoney(costs.ClientDirectCosts)));
                if (costs.ClientDirectPayableCosts != 0m)
                    metrics.Add(new SummaryMetric(
                        "منها سيدفعها العميل مباشرة للمورد — غير مسددة بعد",
                        ReportValue.FromMoney(costs.ClientDirectPayableCosts)));
                if (costs.FeesLoadFailed)
                {
                    metrics.Add(Text("أتعاب الإشراف",
                        "تعذّر تحميلها — راجع عقد الإشراف"));
                }
                else if (costs.AccruedFees != 0m)
                {
                    string feeLabel = FeeLabel(data);
                    metrics.Add(new SummaryMetric(feeLabel,
                        ReportValue.FromMoney(-costs.AccruedFees),
                        SummaryEmphasis.Expense));
                }
            }

            // إجمالي الالتزامات وتوزيع المقبوضات: عرض توزيع بسيط
            // بالنسب حتى يرى العميل أين ذهبت مقبوضاته دون رسم
            // يخفي رقمًا؛ التفاصيل بالفئة والمرحلة في الملحق.
            if (costs != null && !costs.FeesLoadFailed)
            {
                var obligations = costs.ProjectCosts
                    + costs.PassThroughPaidByOffice + costs.AccruedFees;
                if (obligations != 0m)
                {
                    metrics.Add(new SummaryMetric(
                        "إجمالي التكاليف والأتعاب",
                        ReportValue.FromMoney(-obligations),
                        SummaryEmphasis.Total));
                    if (client.IncomeTotal > 0m)
                    {
                        var projectCosts = costs.ProjectCosts
                            + costs.PassThroughPaidByOffice;
                        metrics.Add(Text("توزيع المقبوضات",
                            $"تكاليف تنفيذ {projectCosts / client.IncomeTotal:P1}، " +
                            $"أتعاب إشراف وتنفيذ {costs.AccruedFees / client.IncomeTotal:P1} " +
                            "من إجمالي المقبوضات"));
                    }
                }
            }

            if (costs == null || costs.FeesLoadFailed)
            {
                metrics.Add(new SummaryMetric("رصيد حساب العميل",
                    ReportValue.FromMoney(client.Balance),
                    SummaryEmphasis.Total));
            }
            else
            {
                var unrecordedFees = costs.AccruedFees - costs.FeesOnClientAccount;
                var net = client.Balance + costs.ClientDirectCosts
                          + costs.ClientDirectPayableCosts
                          + costs.CostsOnClientAccount
                          - costs.ProjectCosts
                          - costs.PassThroughPaidByOffice
                          - unrecordedFees;
                metrics.Add(new SummaryMetric(
                    net > 0.005m
                        ? "الرصيد لصالح العميل"
                        : net < -0.005m
                            ? "الرصيد مستحق على العميل"
                            : "الرصيد",
                    ReportValue.FromMoney(net),
                    SummaryEmphasis.Total));
                if (Math.Abs(net) <= 0.005m && metrics.Count > 1)
                    metrics.Add(Text("حالة الحساب", "الحساب مسدد عمليًا"));
            }

            // صفر كلي مشروح بجملة لا أصفار متتالية متناقضة مع
            // إنجاز قائم، وبلا سطر رصيد 0.00.
            if (client.IncomeTotal == 0m && client.Balance == 0m
                && (costs == null || (costs.ProjectCosts == 0m
                    && costs.PassThroughPaidByOffice == 0m
                    && costs.AccruedFees == 0m && !costs.FeesLoadFailed)))
            {
                metrics.RemoveAll(m => m.Label.StartsWith("الرصيد"));
                metrics.Add(Text("حالة الحساب",
                    "لا رصيد قائم — لا توجد تكاليف مشروع أو أتعاب " +
                    "إشراف مستحقة مسجلة، ولا أتعاب إشراف مستحقة أو " +
                    "محصّلة مسجلة حتى تاريخ إقفال هذا التقرير."));
            }
            if (issuedAt.HasValue)
            {
                metrics.Add(new SummaryMetric("تاريخ إقفال الحسابات",
                    ReportValue.FromDate(issuedAt.Value.Date)));
            }

            return new SummarySection
            {
                Title = "حسابات المشروع",
                SheetName = "الحسابات",
                Metrics = metrics
            };
        }

        /// <summary>
        /// وسم الأتعاب بأساسها الصحيح: نسبة من إجمالي التكلفة
        /// لا من المقبوضات. النسبة من بنود الأتعاب ذات الحركة
        /// أو نص نوعها، وبلا نسبة معروفة يبقى الوسم عامًا.
        /// </summary>
        internal static string FeeLabel(SiteReportData data)
        {
            var percentages = data.Fees?.ItemRows
                .Where(i => i.Accrued != 0m || i.Collected != 0m)
                .Select(i => i.Percentage).Where(x => x > 0m).Distinct().ToList()
                ?? new List<decimal>();
            if (percentages.Count == 1)
                return $"أتعاب الإشراف والتنفيذ ({percentages[0]:0.####}% من إجمالي التكلفة)";
            if (percentages.Count > 1)
                return "أتعاب الإشراف والتنفيذ (بنسب من تكلفة كل بند)";
            var kind = data.Fees?.KindText?.Trim();
            if (!string.IsNullOrWhiteSpace(kind))
            {
                var match = System.Text.RegularExpressions.Regex.Match(
                    kind, @"(\d+(?:\.\d+)?)\s*%");
                if (match.Success)
                    return $"أتعاب الإشراف والتنفيذ ({match.Groups[1].Value}% من إجمالي التكلفة)";
                return $"أتعاب الإشراف ({kind})";
            }
            return "أتعاب الإشراف";
        }

        /// <summary>
        /// شريط توزيع المقبوضات PNG: تكاليف تنفيذ وأتعاب بنسب
        /// المقبوضات نفسها في الجدول، بلا رقم مخفي في الرسم.
        /// </summary>
        internal static ImageSection? ReceiptsDistributionBar(SiteReportData data)
        {
            if (data.Client == null || data.ProjectCosts == null
                || data.ProjectCosts.FeesLoadFailed
                || data.Client.IncomeTotal <= 0m)
                return null;
            var costs = data.ProjectCosts.ProjectCosts
                        + data.ProjectCosts.PassThroughPaidByOffice;
            var fees = data.ProjectCosts.AccruedFees;
            if (costs <= 0m && fees <= 0m)
                return null;
            var total = Math.Max(data.Client.IncomeTotal, costs + fees);
            const int width = 1000;
            const int height = 72;
            var pixels = new byte[width * height * 3];
            void Fill(int x1, int x2, byte r, byte g, byte b)
            {
                x1 = Math.Max(0, x1); x2 = Math.Min(width, x2);
                for (var y = 8; y < height - 8; y++)
                for (var x = x1; x < x2; x++)
                {
                    var offset = (y * width + x) * 3;
                    pixels[offset] = r; pixels[offset + 1] = g; pixels[offset + 2] = b;
                }
            }
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = 255;
            Fill(0, width, 230, 235, 240);
            var costWidth = (int)Math.Round(width * (double)(costs / total));
            var feeWidth = (int)Math.Round(width * (double)(fees / total));
            Fill(0, costWidth, 44, 62, 80);
            Fill(costWidth, costWidth + feeWidth, 31, 122, 140);
            return new ImageSection
            {
                Title = "شريط توزيع المقبوضات",
                IncludeInExcel = false,
                PngBytes = TimelinePng.EncodePng(width, height, pixels),
                Caption = $"تكاليف تنفيذ {costs / data.Client.IncomeTotal:P1} " +
                          $"(كحلي)، أتعاب إشراف وتنفيذ {fees / data.Client.IncomeTotal:P1} " +
                          "(أزرق هندسي) من إجمالي المقبوضات.",
                EmptyText = "لا توجد مقبوضات لتوزيعها.",
                DataTableNote = "شريط توزيع — أرقامه في جدول حسابات المشروع.",
                MaxHeightPt = 54
            };
        }

        private static void AddAccounts(
            ReportDocument document, SiteReportData data, DateTime? issuedAt = null,
            bool pageBreakBefore = false)
        {
            if (data.Client != null)
            {
                var accounts = ClientBalanceSection(data, issuedAt);
                accounts.PageBreakBefore = pageBreakBefore;
                document.Sections.Add(accounts);
                var bar = ReceiptsDistributionBar(data);
                if (bar != null)
                    document.Sections.Add(bar);
                var categories = data.ProjectCosts?.ByCategory
                    .Where(r => r.Amount != 0m).ToList();
                if (categories is { Count: > 0 and <= 6 })
                {
                    document.Sections.Add(NoExcel(new SummarySection
                    {
                        Title = "توزيع تكاليف المشروع بالفئة",
                        Metrics = categories.Select(r => new SummaryMetric(
                            r.Label, ReportValue.FromMoney(r.Amount))).ToList()
                    }));
                }
            }
            if (data.ProjectCosts?.Warnings.Count > 0)
            {
                document.Sections.Add(new TextSection
                {
                    Title = "تنبيهات الحسابات",
                    SheetName = "الحسابات",
                    Paragraphs = data.ProjectCosts.Warnings
                        .Select(ClientSafeWarning).Distinct().ToList()
                });
            }
        }

        /// <summary>صياغة تنبيهات التكاليف بلغة عميل بلا تعليمات داخلية.</summary>
        private static string ClientSafeWarning(string warning)
        {
            if (warning.Contains("سيدفعها العميل مباشرة"))
                return "توجد فاتورة خامات سيدفعها العميل مباشرة وهي غير مسددة بعد ولم تُعتمد بعد، ولم تُحسب في تكاليف المشروع حتى اعتمادها.";
            if (warning.Contains("غير معتمدة") || warning.Contains("تُعتمد"))
                return "توجد فاتورة خامات لم تُعتمد بعد، ولم تُحسب في تكاليف المشروع حتى اعتمادها.";
            if (warning.Contains("عميل آخر") || warning.Contains("عميل مختلف")
                || warning.Contains("عميلها مختلف"))
                return "توجد فاتورة مرتبطة بالعقد لعميل آخر، ولم تُحسب في هذا المشروع.";
            if (warning.Contains("مشترك"))
                return "توجد فاتورة مرتبطة بعقد مشترك دون تحديد مشروعها، ولم تُحسب هنا حتى تحديدها.";
            if (warning.Contains("مطابقة غامضة"))
                return "توجد مصروفات موقع متطابقة التاريخ والمبلغ قيد مراجعة المكتب لمطابقتها بقيود حساب العميل.";
            if (warning.Contains("مصروف موقع") || warning.Contains("ازدواج"))
                return "رُصد احتمال ازدواج بين فاتورة ومصروف موقع بالمبلغ والتاريخ نفسهما، فحُسب مرة واحدة فقط.";
            return "توجد ملحوظة على تكاليف المشروع قيد المراجعة لدى المكتب.";
        }

        private static TableSection BreakdownTable(
            string title, List<(string Label, decimal Amount)> rows)
        {
            var table = new TableSection
            {
                Title = title,
                SheetName = "الحسابات",
                EmptyText = "لا توجد تكاليف مسجلة.",
                Columns = new List<ReportColumn>
                {
                    new("label", "البند", ReportValueKind.Text, 40),
                    new("amount", "المبلغ", ReportValueKind.Money, 22,
                        ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var row in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(row.Label),
                    ReportValue.FromMoney(row.Amount)));
            }
            table.Rows.Add(ReportRow.Total(
                ReportValue.FromText("الإجمالي"), ReportValue.Empty));
            return table;
        }
    }
}
