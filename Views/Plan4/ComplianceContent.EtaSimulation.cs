using System.Globalization;
using System.Windows;
using SimpleAccountingAppNew.Services.Plan4.Eta;

namespace SimpleAccountingAppNew.Views.Plan4
{
    /// <summary>
    /// خطة 4 — مهمة 69: محاكاة ETA داخل صفحة الامتثال.
    /// المحاكاة تعمل على نسخة مستند منفصلة وسجل عدم تكرار
    /// منفصل وبوابة/موقّع محاكاة موسومين، فلا تغيّر حالة
    /// المستند الحقيقي المختار ولا تحفظ شيئًا في القاعدة
    /// ولا تتصل بشبكة. الإرسال لما قبل الإنتاج قسم منفصل
    /// مقفل افتراضيًا (ComplianceContent.EtaPreprod.cs)
    /// بصلاحية وتفعيل واعتماد وختم؛ الإنتاج مقفل ولا زر له.
    /// </summary>
    public partial class ComplianceContent
    {
        private readonly EtaSimulationGateway _etaSimulationGateway =
            new EtaSimulationGateway();
        private EtaDocument? _etaSimulationDocument;
        private EtaSubmissionService? _etaSimulationService;

        private async void SimulateEtaSubmit_Click(
            object sender, RoutedEventArgs e)
        {
            var selected = SelectedDocument();
            if (selected == null)
            {
                EtaStatusText.Text =
                    "اختر مستندًا من الجدول أولًا لمحاكاة توقيعه وإرساله.";
                return;
            }
            try
            {
                var payload = SimulationPayloadFor(selected);
                var lifecycle = new EtaDocumentLifecycleService();
                var clone = lifecycle.CreateDraft(
                    selected.InternalId,
                    selected.Kind,
                    selected.TotalAmount,
                    EtaCanonicalSerializer.CanonicalHashHex(payload));
                _etaSimulationDocument = clone;
                _etaSimulationService = new EtaSubmissionService(
                    lifecycle, new EtaSubmissionLedger());
                using var signer = new EtaSimulationSigner();
                var result = await _etaSimulationService
                    .SignAndSubmitAsync(
                        clone, payload, signer,
                        _etaSimulationGateway);
                EtaStatusText.Text =
                    "محاكاة ETA فقط — لم يُمس المستند الحقيقي "
                    + "ولم يُحفظ شيء ولم تتصل الصفحة بشبكة. "
                    + (result.Success
                        ? "وُقّع CAdES-BES بشهادة محاكاة وأُرسل "
                          + "لبوابة محاكاة بمعرّف "
                          + result.EtaUuid + ". "
                        : "لم تكتمل المحاكاة: ")
                    + (result.ErrorMessage ?? string.Empty);
            }
            catch (Exception ex)
            {
                EtaStatusText.Text =
                    "تعذرت محاكاة ETA: " + ex.Message;
            }
        }

        private async void SimulateEtaStatus_Click(
            object sender, RoutedEventArgs e)
        {
            if (_etaSimulationDocument == null
                || _etaSimulationService == null)
            {
                EtaStatusText.Text =
                    "شغّل محاكاة التوقيع والإرسال أولًا ثم استعلم "
                    + "عن حالة نسخة المحاكاة.";
                return;
            }
            var result = await _etaSimulationService
                .RefreshStatusAsync(
                    _etaSimulationDocument,
                    _etaSimulationGateway);
            EtaStatusText.Text =
                "محاكاة ETA فقط — حالة نسخة المحاكاة: "
                + EtaDocumentLifecycleService.ArabicStatus(
                    _etaSimulationDocument.Status)
                + ". " + (result.ErrorMessage ?? string.Empty);
        }

        private string SimulationPayloadFor(EtaDocument selected)
        {
            var adapterDraft = _adapterDrafts.FirstOrDefault(
                d => d.InternalId == selected.InternalId);
            if (adapterDraft != null)
                return adapterDraft.Built.Json;

            // حمولة محاكاة صريحة بأطراف موسومة، من رقم
            // المستند وإجماليه فقط؛ لا بيانات حقيقية تُخترع
            // ولا تُحفظ هذه الحمولة في أي مكان.
            var type = selected.Kind switch
            {
                EtaDocumentKind.CreditNote => "C",
                EtaDocumentKind.DebitNote => "D",
                _ => "I"
            };
            var total = selected.TotalAmount.ToString(
                "0.00", CultureInfo.InvariantCulture);
            var references = selected.Kind
                    == EtaDocumentKind.CreditNote
                ? ",\"references\":[\"SIM-ORIGINAL-UUID\"]"
                : string.Empty;
            return "{"
                + "\"issuer\":{\"type\":\"B\",\"id\":\"000000000\","
                + "\"name\":\"SIMULATION ISSUER\"},"
                + "\"receiver\":{\"type\":\"B\",\"id\":\"000000001\","
                + "\"name\":\"SIMULATION RECEIVER\"},"
                + "\"documentType\":\"" + type + "\","
                + "\"documentTypeVersion\":\"1.0\","
                + "\"dateTimeIssued\":\"2027-01-05T10:00:00Z\","
                + "\"internalID\":\"" + selected.InternalId + "\""
                + references
                + ",\"invoiceLines\":[{\"description\":"
                + "\"SIMULATION\",\"itemCode\":\"SIM\","
                + "\"quantity\":1.0,\"salesTotal\":" + total
                + ",\"total\":" + total + "}],"
                + "\"totalAmount\":" + total + "}";
        }
    }
}
