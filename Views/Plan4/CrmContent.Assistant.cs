// CrmContent.Assistant.cs
// [خطة 4 — مهمة 44] مساعد سياقي عن عميل ملف 360 المعروض:
// حقائق سياق مالية مربوطة بواصف سجل العميل، تُفلتر في
// ContextualAssistantContext بصلاحيات المستخدم ونطاق
// سجله قبل الإرسال، والسؤال السياقي لا يُخدم من كاش
// المساعد ولا يُحفظ فيه (انظر GeminiAIService.Ask).
using System.Globalization;
using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Assistant;
using SimpleAccountingAppNew.Services.Plan4.Client360;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class CrmContent
    {
        // ---------- مساعد سياقي بصلاحيات المستخدم (مهمة 44) ----------

        /// <summary>
        /// حقائق سياق ملف العميل المعروض للمساعد: كلها مالية
        /// التصنيف ومربوطة بواصف سجل العميل إن عُرف رقمه،
        /// فتُفلتر في خدمة السياق بصلاحية عرض السجلات
        /// المالية ونطاق السجل قبل أي إرسال — الصفحة لا
        /// تبني نص مطالبة بنفسها ولا تتجاوز الفلتر.
        /// </summary>
        public static IReadOnlyList<AssistantContextFact>
            BuildAssistantContextFacts(Client360Profile profile)
        {
            ArgumentNullException.ThrowIfNull(profile);
            RecordDescriptor? record =
                int.TryParse(profile.Client.Id,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var clientId)
                && clientId > 0
                    ? RecordAccessGate.ClientRecord(clientId)
                    : null;
            AssistantContextFact Fact(
                string key, string label, string value) => new(
                    key, label, value,
                    AssistantContextCategory.Financial,
                    Record: record);

            var facts = new List<AssistantContextFact>
            {
                Fact("client", "العميل",
                    $"{profile.Client.Name} "
                    + $"(الكود {OrDash(profile.Client.Code)})"),
                Fact("contracts-count", "عدد العقود",
                    profile.Contracts.TotalCount.ToString(
                        CultureInfo.InvariantCulture)
                    + " عقدًا، مراحل فوترة "
                    + profile.Contracts.BillingPhaseCount
                        .ToString(CultureInfo.InvariantCulture)),
                Fact("licenses-projects", "التراخيص والمشروعات",
                    $"تراخيص {profile.Licenses.TotalCount} "
                    + $"(منتهية {profile.Licenses.ExpiredCount}، "
                    + "قاربت الانتهاء "
                    + $"{profile.Licenses.ExpiringSoonCount})، "
                    + $"مشروعات {profile.Projects.TotalCount} "
                    + $"(متأخرة {profile.Projects.OverdueCount})"),
                Fact("dues", "المستحقات المجدولة",
                    $"مفتوحة {profile.Dues.OpenCount}، "
                    + $"متأخرة {profile.Dues.OverdueCount}، "
                    + $"قريبة {profile.Dues.DueSoonCount}")
            };
            foreach (var line in profile.Contracts.Lines)
            {
                var contract = line.Contract;
                facts.Add(Fact(
                    "contract-" + contract.Id,
                    "عقد " + OrDash(contract.Number),
                    $"{contract.Title} — {contract.Kind} — "
                    + ContractStatusLabel(contract.Status)
                    + $" — الإجمالي {Money(contract.TotalAmount, contract.Currency)}"
                    + $"، المدفوع {Money(contract.PaidAmount, contract.Currency)}"
                    + $"، الباقي {Money(line.OutstandingAmount, contract.Currency)}"));
                foreach (var phase in line.BillingPhases)
                {
                    facts.Add(Fact(
                        "phase-" + phase.Phase.Id,
                        "مرحلة فوترة عقد "
                            + OrDash(contract.Number),
                        $"{phase.Phase.Title} — "
                        + BillingPhaseStatusLabel(phase.Status)
                        + " — المبلغ "
                        + (phase.Phase.Amount is { } amount
                            ? Money(amount, contract.Currency)
                            : "غير مؤكد")
                        + "، المدفوع المؤكد "
                        + (phase.Phase.PaidAmount is { } paid
                            ? Money(paid, contract.Currency)
                            : "غير مؤكد")
                        + "، الباقي "
                        + (phase.RemainingAmount is { } remaining
                            ? Money(remaining, contract.Currency)
                            : "غير مؤكد")));
                }
            }
            foreach (var net in profile.Balances
                         .NetPositionByCurrency)
            {
                facts.Add(Fact(
                    "net-" + net.Currency,
                    "الصافي العام " + CurrencyLabel(net.Currency),
                    Money(net.NetAmount, net.Currency)
                    + " (الموجب مستحق على العميل)"));
            }
            return facts;
        }

        private async void AskAssistant_Click(
            object sender, RoutedEventArgs e)
        {
            if (_assistantBusy)
                return;
            if (_currentProfile is null
                || string.IsNullOrWhiteSpace(
                    _currentProfile.Client.Id))
            {
                AssistantAnswerText.Text =
                    "اعرض ملف عميل أولًا ثم اسأل المساعد عنه.";
                return;
            }
            string question = AssistantQuestionBox.Text.Trim();
            if (question.Length == 0)
            {
                AssistantAnswerText.Text =
                    "اكتب سؤالك عن هذا العميل أولًا.";
                AssistantQuestionBox.Focus();
                return;
            }

            _assistantBusy = true;
            AssistantAskButton.IsEnabled = false;
            AssistantAnswerText.Text =
                "جارٍ سؤال المساعد بسياق هذا العميل "
                + "المسموح بصلاحياتك…";
            try
            {
                var facts = BuildAssistantContextFacts(
                    _currentProfile);
                var (answer, _, _, _) =
                    await new GeminiAIService().AskAsync(
                        question, null, null, null, null,
                        facts, "ملف العميل 360 — CRM");
                AssistantAnswerText.Text =
                    string.IsNullOrWhiteSpace(answer)
                        ? "لم يرجع المساعد بإجابة."
                        : answer.Trim();
            }
            catch (Exception ex)
            {
                AssistantAnswerText.Text =
                    "تعذر سؤال المساعد: " + ex.Message;
            }
            finally
            {
                _assistantBusy = false;
                AssistantAskButton.IsEnabled = true;
            }
        }

    }
}
