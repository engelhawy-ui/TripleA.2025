using System.Globalization;
using System.Net;
using System.Text;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// بيانات صفحة بوابة العميل — قائمة بيضاء صريحة: الحقول هنا هي
    /// كل ما يمكن أن يظهر في الصفحة، ولا يوجد فيها أصلًا أي حقل
    /// لهاتف (لا هاتف العميل ولا غيره) ولا ملاحظات داخلية ولا
    /// معرّفات داخلية، فلا يمكن تسرّبها عبر هذا المسار حتى لو
    /// أخطأ المستدعي في التعبئة. يبقى على المستدعي ألا يضع نصًا
    /// داخليًا داخل الحقول النصية الموجهة للعميل (كالبيان).
    /// </summary>
    public sealed class ClientPortalPackageData
    {
        public string? OfficeName { get; init; }
        public string? ClientName { get; init; }

        /// <summary>
        /// الرصيد كما يحسبه المستدعي من مصدره المعتمد. المُنشئ لا
        /// يفسّر إشارة الرصيد (له/عليه) بنفسه؛ التفسير يمرّره
        /// المستدعي في <see cref="BalanceCaption"/> إن أراد.
        /// غيابه (null) يُخفي قسم الرصيد كله.
        /// </summary>
        public decimal? Balance { get; init; }
        public string? BalanceCaption { get; init; }
        public string? CurrencyLabel { get; init; } = "ج.م";

        public DateTime? IssuedAt { get; init; }

        /// <summary>
        /// تاريخ انتهاء الرابط كما سيُعرض للعميل. المستدعي مسؤول
        /// عن مطابقته لصلاحية الرفع الفعلية (مثلًا الآن +
        /// ClientStatementLinkService.DefaultValidity عند استخدام
        /// الآلية القائمة)؛ يُعرض التاريخ فقط دون وقت.
        /// </summary>
        public DateTime? LinkExpiresAt { get; init; }

        public IReadOnlyList<ClientPortalContract> Contracts { get; init; }
            = Array.Empty<ClientPortalContract>();
        public IReadOnlyList<ClientPortalPayment> RecentPayments { get; init; }
            = Array.Empty<ClientPortalPayment>();
    }

    public sealed class ClientPortalContract
    {
        public string? Title { get; init; }
        public string? Reference { get; init; }
        public string? Status { get; init; }
        public decimal? TotalAmount { get; init; }
        public decimal? PaidAmount { get; init; }
        public decimal? RemainingAmount { get; init; }
        public IReadOnlyList<ClientPortalStage> Stages { get; init; }
            = Array.Empty<ClientPortalStage>();
    }

    public sealed class ClientPortalStage
    {
        public string? Name { get; init; }
        public string? Status { get; init; }

        /// <summary>نسبة الإنجاز كما هي لدى المستدعي؛ تُقصّ للعرض بين 0 و100.</summary>
        public decimal? ProgressPercent { get; init; }
    }

    public sealed class ClientPortalPayment
    {
        public DateTime Date { get; init; }

        /// <summary>بيان موجه للعميل فقط — لا ملاحظات داخلية هنا.</summary>
        public string? Description { get; init; }
        public string? Method { get; init; }
        public decimal Amount { get; init; }
    }

    /// <summary>
    /// مُنشئ نقي لصفحة بوابة عميل واحدة (HTML عربي RTL مكتفٍ
    /// ذاتيًا: بلا سكربتات ولا موارد خارجية ولا روابط) من بيانات
    /// تمرَّر إليه فقط — لا قاعدة بيانات ولا ملفات ولا شبكة ولا
    /// رفع. الناتج سلسلة HTML واحدة تصلح للرفع بنفس آلية رابط
    /// الكشف القائمة كما هي:
    /// ClientStatementLinkService.CreateLinkAsync(clientId, html)
    /// فيرث الرابط العشوائي والصلاحية والإلغاء القائمين دون أي
    /// قناة جديدة. كل نص يمرّ بترميز HTML كامل، والأقسام الفارغة
    /// تُحذف من الصفحة بدل عرضها خالية.
    /// </summary>
    public static class ClientPortalPackageBuilder
    {
        public static string BuildHtml(ClientPortalPackageData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            var contracts = (data.Contracts ?? Array.Empty<ClientPortalContract>())
                .Where(c => c != null).ToList();
            // آخر الدفعات أولًا مهما كان ترتيب التمرير.
            var payments = (data.RecentPayments ?? Array.Empty<ClientPortalPayment>())
                .Where(p => p != null)
                .OrderByDescending(p => p.Date).ToList();
            string currency = HasText(data.CurrencyLabel)
                ? data.CurrencyLabel!.Trim() : string.Empty;

            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang=\"ar\" dir=\"rtl\">");
            sb.AppendLine("<head>");
            sb.AppendLine("<meta charset=\"utf-8\">");
            sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
            // رابط «أي شخص لديه الرابط» لا يجب أن يدخل فهارس البحث.
            sb.AppendLine("<meta name=\"robots\" content=\"noindex, nofollow, noarchive\">");
            sb.AppendLine("<meta name=\"referrer\" content=\"no-referrer\">");
            sb.Append("<title>").Append(Esc(PageTitle(data))).AppendLine("</title>");
            sb.AppendLine("<style>");
            sb.AppendLine(Css);
            sb.AppendLine("</style>");
            sb.AppendLine("</head>");
            sb.AppendLine("<body>");
            sb.AppendLine("<main>");

            AppendHeader(sb, data);
            if (data.Balance.HasValue)
                AppendBalance(sb, data, currency);
            if (contracts.Count > 0)
                AppendContracts(sb, contracts, currency);
            if (payments.Count > 0)
                AppendPayments(sb, payments, currency);
            AppendFooter(sb, data);

            sb.AppendLine("</main>");
            sb.AppendLine("</body>");
            sb.AppendLine("</html>");
            return sb.ToString();
        }

        private static string PageTitle(ClientPortalPackageData data)
            => HasText(data.OfficeName)
                ? "بوابة العميل — " + data.OfficeName!.Trim()
                : "بوابة العميل";

        private static void AppendHeader(StringBuilder sb, ClientPortalPackageData data)
        {
            sb.AppendLine("<header>");
            if (HasText(data.OfficeName))
                sb.Append("<p class=\"office\">").Append(Esc(data.OfficeName))
                  .AppendLine("</p>");
            sb.AppendLine("<h1>بوابة العميل</h1>");
            if (HasText(data.ClientName))
                sb.Append("<p class=\"client\">").Append(Esc(data.ClientName))
                  .AppendLine("</p>");
            if (data.IssuedAt.HasValue)
                sb.Append("<p class=\"meta\">آخر تحديث: ")
                  .Append(Esc(FormatDate(data.IssuedAt.Value))).AppendLine("</p>");
            sb.AppendLine("</header>");
        }

        private static void AppendBalance(
            StringBuilder sb, ClientPortalPackageData data, string currency)
        {
            sb.AppendLine("<section class=\"card balance\">");
            sb.AppendLine("<h2>الرصيد الحالي</h2>");
            sb.Append("<p class=\"amount\">")
              .Append(Esc(FormatMoney(data.Balance!.Value, currency)))
              .AppendLine("</p>");
            if (HasText(data.BalanceCaption))
                sb.Append("<p class=\"meta\">").Append(Esc(data.BalanceCaption))
                  .AppendLine("</p>");
            sb.AppendLine("</section>");
        }

        private static void AppendContracts(
            StringBuilder sb, List<ClientPortalContract> contracts, string currency)
        {
            sb.AppendLine("<section class=\"card\">");
            sb.AppendLine("<h2>العقود والمراحل</h2>");
            foreach (var contract in contracts)
            {
                sb.AppendLine("<article class=\"contract\">");
                sb.Append("<h3>")
                  .Append(Esc(HasText(contract.Title) ? contract.Title : "عقد"))
                  .AppendLine("</h3>");
                if (HasText(contract.Reference))
                    sb.Append("<p class=\"meta\">رقم العقد: ")
                      .Append(Esc(contract.Reference)).AppendLine("</p>");
                if (HasText(contract.Status))
                    sb.Append("<p class=\"meta\">الحالة: ")
                      .Append(Esc(contract.Status)).AppendLine("</p>");

                if (contract.TotalAmount.HasValue || contract.PaidAmount.HasValue
                    || contract.RemainingAmount.HasValue)
                {
                    sb.AppendLine("<table class=\"amounts\">");
                    AppendAmountRow(sb, "قيمة العقد", contract.TotalAmount, currency);
                    AppendAmountRow(sb, "المسدد", contract.PaidAmount, currency);
                    AppendAmountRow(sb, "المتبقي", contract.RemainingAmount, currency);
                    sb.AppendLine("</table>");
                }

                var stages = (contract.Stages ?? Array.Empty<ClientPortalStage>())
                    .Where(s => s != null).ToList();
                if (stages.Count > 0)
                {
                    sb.AppendLine("<ul class=\"stages\">");
                    foreach (var stage in stages)
                        AppendStage(sb, stage);
                    sb.AppendLine("</ul>");
                }
                sb.AppendLine("</article>");
            }
            sb.AppendLine("</section>");
        }

        private static void AppendAmountRow(
            StringBuilder sb, string label, decimal? amount, string currency)
        {
            if (!amount.HasValue) return;
            sb.Append("<tr><td>").Append(Esc(label)).Append("</td><td class=\"num\">")
              .Append(Esc(FormatMoney(amount.Value, currency)))
              .AppendLine("</td></tr>");
        }

        private static void AppendStage(StringBuilder sb, ClientPortalStage stage)
        {
            sb.Append("<li><span class=\"stage-name\">")
              .Append(Esc(HasText(stage.Name) ? stage.Name : "مرحلة"))
              .Append("</span>");
            if (HasText(stage.Status))
                sb.Append(" <span class=\"chip\">").Append(Esc(stage.Status))
                  .Append("</span>");
            if (stage.ProgressPercent.HasValue)
            {
                decimal percent = Math.Clamp(stage.ProgressPercent.Value, 0m, 100m);
                string percentText = percent.ToString("0.#", CultureInfo.InvariantCulture);
                sb.Append(" <span class=\"num\">").Append(Esc(percentText + "%"))
                  .Append("</span>");
                // العرض والوصول أرقام مقصوصة مهيأة رقميًا، لا نص مستخدم.
                sb.Append("<div class=\"bar\" role=\"progressbar\" aria-valuemin=\"0\"")
                  .Append(" aria-valuemax=\"100\" aria-valuenow=\"")
                  .Append(percentText).Append("\"><span style=\"width:")
                  .Append(percentText).Append("%\"></span></div>");
            }
            sb.AppendLine("</li>");
        }

        private static void AppendPayments(
            StringBuilder sb, List<ClientPortalPayment> payments, string currency)
        {
            sb.AppendLine("<section class=\"card\">");
            sb.AppendLine("<h2>آخر الدفعات</h2>");
            sb.AppendLine("<table>");
            sb.AppendLine("<thead><tr><th>التاريخ</th><th>البيان</th>"
                + "<th>الطريقة</th><th>المبلغ</th></tr></thead>");
            sb.AppendLine("<tbody>");
            foreach (var payment in payments)
            {
                sb.Append("<tr><td class=\"num\">")
                  .Append(Esc(FormatDate(payment.Date))).Append("</td><td>")
                  .Append(Esc(HasText(payment.Description)
                      ? payment.Description : "دفعة"))
                  .Append("</td><td>")
                  .Append(Esc(HasText(payment.Method) ? payment.Method : "—"))
                  .Append("</td><td class=\"num\">")
                  .Append(Esc(FormatMoney(payment.Amount, currency)))
                  .AppendLine("</td></tr>");
            }
            sb.AppendLine("</tbody>");
            sb.AppendLine("</table>");
            sb.AppendLine("</section>");
        }

        private static void AppendFooter(StringBuilder sb, ClientPortalPackageData data)
        {
            sb.AppendLine("<footer>");
            sb.AppendLine("<p>هذه الصفحة خاصة بك، فلا تشارك رابطها مع غيرك. "
                + "إن وجدت أي ملاحظة على البيانات فتواصل مع المكتب.</p>");
            if (data.LinkExpiresAt.HasValue)
                sb.Append("<p>ينتهي هذا الرابط في ")
                  .Append(Esc(FormatDate(data.LinkExpiresAt.Value)))
                  .AppendLine(".</p>");
            if (HasText(data.OfficeName))
                sb.Append("<p>").Append(Esc(data.OfficeName)).AppendLine("</p>");
            sb.AppendLine("</footer>");
        }

        private static bool HasText(string? text) => !string.IsNullOrWhiteSpace(text);

        private static string Esc(string? text)
            => WebUtility.HtmlEncode((text ?? string.Empty).Trim());

        private static string FormatMoney(decimal amount, string currency)
        {
            string number = amount.ToString("#,##0.00", CultureInfo.InvariantCulture);
            return currency.Length == 0 ? number : number + " " + currency;
        }

        private static string FormatDate(DateTime date)
            => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // هوية الكحلي نفسها في تقارير البرنامج، بلا اعتماد على أي
        // ملف آخر حتى تبقى الصفحة مكتفية ذاتيًا عند الرفع.
        private const string Css = @"
* { box-sizing: border-box; }
body { font-family: 'Segoe UI', Tahoma, Arial, sans-serif; margin: 0; padding: 20px 14px; color: #1c2733; background: #f2f4f7; direction: rtl; text-align: right; line-height: 1.7; }
main { max-width: 860px; margin: 0 auto; }
header { text-align: center; margin-bottom: 18px; }
header .office { font-size: 20px; font-weight: bold; color: #2c3e50; margin: 0; }
header h1 { font-size: 24px; color: #2c3e50; margin: 6px 0; }
header .client { font-size: 17px; margin: 4px 0; }
.meta { color: #566573; font-size: 13px; margin: 2px 0; }
.card { background: #fff; border: 1px solid #b4c2d1; border-radius: 10px; padding: 16px 18px; margin: 0 0 16px; }
.card h2 { font-size: 17px; color: #fff; background: #34495e; border-radius: 6px; padding: 6px 12px; margin: 0 0 12px; }
.balance .amount { font-size: 30px; font-weight: bold; color: #2c3e50; text-align: center; margin: 8px 0; }
.contract { border-top: 1px solid #dbe3ec; padding: 12px 0 4px; }
.contract:first-of-type { border-top: none; padding-top: 0; }
.contract h3 { font-size: 16px; color: #2c3e50; margin: 0 0 4px; }
table { width: 100%; border-collapse: collapse; margin: 8px 0 12px; font-size: 14px; }
th { background: #2c3e50; color: #fff; padding: 7px 8px; border: 1px solid #b4c2d1; text-align: center; }
td { padding: 6px 8px; border: 1px solid #b4c2d1; vertical-align: middle; overflow-wrap: anywhere; }
table.amounts td:first-child { width: 40%; color: #566573; }
.num { direction: ltr; unicode-bidi: embed; text-align: center; white-space: nowrap; }
ul.stages { list-style: none; margin: 8px 0; padding: 0; }
ul.stages li { padding: 8px 0; border-bottom: 1px dashed #dbe3ec; }
ul.stages li:last-child { border-bottom: none; }
.stage-name { font-weight: bold; }
.chip { background: #eef3f8; color: #2c3e50; border-radius: 999px; padding: 1px 10px; font-size: 12px; }
.bar { height: 10px; background: #e3eaf1; border-radius: 999px; overflow: hidden; margin-top: 6px; }
.bar span { display: block; height: 100%; background: #2e7d5b; border-radius: 999px; }
footer { color: #566573; font-size: 13px; text-align: center; margin-top: 22px; }
@media print { body { background: #fff; padding: 0; } .card { break-inside: avoid; } * { -webkit-print-color-adjust: exact; print-color-adjust: exact; } }
";
    }
}
