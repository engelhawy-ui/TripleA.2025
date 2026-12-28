// SiteControlContent.ChainAndLicenses.cs — موجة 2 خطة 4:
// (42) منتقيات/أزرار سلسلة اتفاق مقاول ← أمر تغيير ←
// BOQ ← مستخلص في واجهة الموقع على SiteChainBoqService
// المحفوظ نفسه، و(41) منتقيات عميل/عقد/مدينة×نشاط
// وحقن التسعير عند فتح معاملة ترخيص. القراءات AsNoTracking
// بسياق قصير العمر؛ الحفظ الوحيد تطبيق BOQ عبر خدمته
// القائمة وبفاعل الجلسة، ولا رقم يُعدَّل هنا.
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Drawings;
using SimpleAccountingAppNew.Services.Plan4.Licenses;
using SimpleAccountingAppNew.Services.Plan4.SiteControl;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class SiteControlContent
    {
        // ---------- منتقيات التراخيص (41) ----------

        private List<Client> _licenseClients = new();
        private List<ProfessionalLicenseContract>
            _licenseContracts = new();

        /// <summary>
        /// تحميل عملاء/عقود/مدن/أنشطة التراخيص قراءة فقط؛
        /// فشل القراءة يُعلن ولا يعطّل باقي الصفحة، والمعاملة
        /// بلا عميل تبقى ممكنة برسوم صفر معلنة.
        /// </summary>
        private void LoadLicenseSelectors()
        {
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                _licenseClients = db.Clients.AsNoTracking()
                    .OrderBy(c => c.OwnerName).ToList();
                _licenseContracts = db
                    .ProfessionalLicenseContracts.AsNoTracking()
                    .Where(c => !c.IsArchived)
                    .OrderByDescending(c => c.ContractDate)
                    .ToList();
                var cities = db.LicenseCities.AsNoTracking()
                    .Where(c => c.IsActive)
                    .OrderBy(c => c.Name).ToList();
                var activities = db.LicenseActivities
                    .AsNoTracking()
                    .Where(a => a.IsActive)
                    .OrderBy(a => a.Name).ToList();

                _loading = true;
                LicenseClientCombo.ItemsSource = _licenseClients
                    .Select(c => new ComboBoxItem
                    {
                        Content = c.DisplayName,
                        Tag = c.ID,
                    }).ToList();
                LicenseCityCombo.ItemsSource = cities
                    .Select(c => new ComboBoxItem
                    {
                        Content = c.Name,
                        Tag = c.Id,
                    }).ToList();
                LicenseActivityCombo.ItemsSource = activities
                    .Select(a => new ComboBoxItem
                    {
                        Content = a.Name,
                        Tag = a.Id,
                    }).ToList();
                _loading = false;
                RefreshLicenseContractCombo(null);
            }
            catch (Exception ex)
            {
                _loading = false;
                SetStatus(
                    "تعذر تحميل منتقيات التراخيص (عميل/عقد/"
                    + "مدينة×نشاط): " + ex.Message);
            }
        }

        private int? SelectedLicenseClientId() =>
            SelectedTag<int?>(LicenseClientCombo);

        private int? SelectedLicenseContractId() =>
            SelectedTag<int?>(LicenseContractCombo);

        private void RefreshLicenseContractCombo(int? clientId)
        {
            var contracts = clientId.HasValue
                ? _licenseContracts
                    .Where(c => c.ClientId == clientId.Value)
                    .ToList()
                : new List<ProfessionalLicenseContract>();
            LicenseContractCombo.ItemsSource = contracts
                .Select(c => new ComboBoxItem
                {
                    Content = (string.IsNullOrWhiteSpace(
                                   c.ContractNumber)
                               ? "عقد #" + c.ID
                               : c.ContractNumber)
                              + " — أتعاب "
                              + Money(c.TotalFees)
                              + (c.DownPaymentAmount > 0m
                                  ? "، دفعة أولى "
                                    + Money(c.DownPaymentAmount)
                                  : string.Empty),
                    Tag = c.ID,
                }).ToList();
            LicenseContractCombo.SelectedIndex =
                contracts.Count > 0 ? 0 : -1;
        }

        private void LicenseClientCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            var clientId = SelectedLicenseClientId();
            RefreshLicenseContractCombo(clientId);
            var client = _licenseClients.FirstOrDefault(
                c => c.ID == clientId);
            if (client is null) return;
            // مدينة/نشاط العميل المحفوظان افتراض المنتقيين؛
            // تغييرهما هنا لمعاملة واحدة ولا يحفظ على العميل.
            SelectComboByTag(
                LicenseCityCombo, client.LicenseCityId);
            SelectComboByTag(
                LicenseActivityCombo, client.LicenseActivityId);
        }

        private static void SelectComboByTag(
            ComboBox combo, int? tag)
        {
            combo.SelectedItem = combo.Items
                .Cast<ComboBoxItem>()
                .FirstOrDefault(i => i.Tag is int value
                                     && tag.HasValue
                                     && value == tag.Value);
        }

        /// <summary>
        /// حقن تسعير مدينة×نشاط وأتعاب العقد لمعاملة تُفتح:
        /// يقرأ العميل ونموذجه وصفوف الأسعار قراءة فقط
        /// ويعيد المبالغ بكود الرسم وملاحظاتها. بلا عميل
        /// مختار لا حقن ولا ادعاء.
        /// </summary>
        private LicensePricingInjectionResult
            BuildLicensePricingInjection()
        {
            var clientId = SelectedLicenseClientId();
            var contractId = SelectedLicenseContractId();
            var contract = _licenseContracts.FirstOrDefault(
                c => c.ID == contractId);
            if (!clientId.HasValue)
                return LicensePricingInjection.Build(
                    null, contract, null,
                    Array.Empty<LicenseCostItem>(),
                    IndicativeLicenseCostsService
                        .IndicativeSettings.Defaults,
                    DateTime.Today,
                    AdoptIndicativeFeeCheck.IsChecked == true);

            using var db = AppDbContextFactory.Default
                .CreateDbContext();
            var client = db.Clients.AsNoTracking()
                .Include(c => c.LicenseCity)
                .Include(c => c.LicenseActivity)
                .FirstOrDefault(c => c.ID == clientId.Value);
            if (client is null)
                return LicensePricingInjection.Build(
                    null, contract, null,
                    Array.Empty<LicenseCostItem>(),
                    IndicativeLicenseCostsService
                        .IndicativeSettings.Defaults,
                    DateTime.Today,
                    AdoptIndicativeFeeCheck.IsChecked == true);
            // مدينة/نشاط المنتقيين لهذه المعاملة فقط؛
            // نسخة قراءة فقط لا تُحفظ على العميل.
            client.LicenseCityId =
                SelectedTag<int?>(LicenseCityCombo)
                ?? client.LicenseCityId;
            client.LicenseActivityId =
                SelectedTag<int?>(LicenseActivityCombo)
                ?? client.LicenseActivityId;
            var model = !string.IsNullOrWhiteSpace(client.Model)
                ? db.ClientModelConfigurations.AsNoTracking()
                    .FirstOrDefault(
                        m => m.ModelName == client.Model)
                : null;
            var priceRows = db.LicenseCostItems.AsNoTracking()
                .ToList();
            return LicensePricingInjection.Build(
                client, contract, model, priceRows,
                IndicativeLicenseCostsService.IndicativeSettings
                    .FromAppSettings(
                        SettingsManager.CurrentSettings),
                DateTime.Today,
                AdoptIndicativeFeeCheck.IsChecked == true);
        }

        // ---------- سلسلة الاتفاق/الأمر/المستخلص (42) ----------

        private List<ContractorAgreement> _chainAgreements =
            new();
        private List<ChangeOrder> _chainChangeOrders = new();
        private List<ProgressCertificate> _chainCertificates =
            new();

        /// <summary>
        /// تحميل اتفاقات/أوامر/مستخلصات قائمة قراءة فقط
        /// وترشيح الأمر بمشروع الاتفاق والمستخلص بالاتفاق،
        /// مع رسم حالي معتمد وRFI مغلق من سجلات الصفحة.
        /// </summary>
        private void LoadChainSelectors()
        {
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                _chainAgreements = db.ContractorAgreements
                    .AsNoTracking()
                    .OrderByDescending(a => a.Id).ToList();
                _chainChangeOrders = db.ChangeOrders
                    .AsNoTracking()
                    .OrderByDescending(o => o.Id).ToList();
                _chainCertificates = db.ProgressCertificates
                    .AsNoTracking()
                    .OrderByDescending(c => c.Id).ToList();

                _loading = true;
                ChainAgreementCombo.ItemsSource =
                    _chainAgreements.Select(a =>
                        new ComboBoxItem
                        {
                            Content = "اتفاق #" + a.Id
                                      + " — " + a.Title
                                      + " (مشروع "
                                      + a.ProjectId + "، "
                                      + a.State + ")",
                            Tag = a.Id,
                        }).ToList();
                ChainAgreementCombo.SelectedIndex =
                    _chainAgreements.Count > 0 ? 0 : -1;
                ChainDrawingCombo.ItemsSource = _drawings
                    .ListCurrent()
                    .Where(d => d.Status
                        == ControlledRevisionStatus.Approved)
                    .Select(d => new ComboBoxItem
                    {
                        Content = d.DocumentCode + " إصدار "
                                  + d.RevisionLabel + " — "
                                  + d.DocumentTitle,
                        Tag = d,
                    }).ToList();
                ChainRfiCombo.ItemsSource = _site
                    .List(SiteItemKind.Rfi, SiteItemStatus.Closed)
                    .Select(i => new ComboBoxItem
                    {
                        Content = i.Code + " — " + i.Title
                                  + " (" + i.ProjectRef + ")",
                        Tag = i,
                    }).ToList();
                _loading = false;
                RefreshChainDependentCombos();
            }
            catch (Exception ex)
            {
                _loading = false;
                ChainResultText.Text =
                    "تعذر تحميل قوائم السلسلة: " + ex.Message;
                SetStatus(ChainResultText.Text);
            }
        }

        private ContractorAgreement? SelectedChainAgreement()
        {
            var id = SelectedTag<int?>(ChainAgreementCombo);
            return _chainAgreements.FirstOrDefault(
                a => a.Id == id);
        }

        private void RefreshChainDependentCombos()
        {
            var agreement = SelectedChainAgreement();
            var orders = agreement is null
                ? new List<ChangeOrder>()
                : _chainChangeOrders
                    .Where(o => o.ProjectId
                                == agreement.ProjectId)
                    .ToList();
            ChainChangeOrderCombo.ItemsSource = orders
                .Select(o => new ComboBoxItem
                {
                    Content = "أمر تغيير " + o.Number
                              + " — " + o.Title
                              + " (" + o.State + ")",
                    Tag = o.Id,
                }).ToList();
            ChainChangeOrderCombo.SelectedIndex =
                orders.Count > 0 ? 0 : -1;

            var certificates = agreement is null
                ? new List<ProgressCertificate>()
                : _chainCertificates
                    .Where(c => c.AgreementId == agreement.Id)
                    .ToList();
            ChainCertificateCombo.ItemsSource = certificates
                .Select(c => new ComboBoxItem
                {
                    Content = "مستخلص " + c.Number
                              + " (" + c.State + ") — صافي "
                              + Money(c.NetPayableAmount),
                    Tag = c.Id,
                }).ToList();
            ChainCertificateCombo.SelectedIndex =
                certificates.Count > 0 ? 0 : -1;
        }

        private void ChainAgreementCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (!_loading)
                RefreshChainDependentCombos();
        }

        private void RefreshChainLists_Click(
            object sender, RoutedEventArgs e)
        {
            LoadChainSelectors();
            ChainResultText.Text =
                "حُدّثت القوائم من المحفوظ: "
                + _chainAgreements.Count + " اتفاق، "
                + _chainChangeOrders.Count + " أمر تغيير، "
                + _chainCertificates.Count + " مستخلص.";
            SetStatus(ChainResultText.Text);
        }

        private async void ApplyChangeOrder_Click(
            object sender, RoutedEventArgs e)
        {
            var agreement = SelectedChainAgreement();
            var orderId =
                SelectedTag<int?>(ChainChangeOrderCombo);
            if (agreement is null || !orderId.HasValue)
            {
                SetStatus(
                    "اختر اتفاق مقاول وأمر تغيير على مشروعه "
                    + "أولًا.");
                return;
            }
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                var result = await SiteChainBoqService
                    .ApplyChangeOrderAsync(
                        db, agreement.Id, orderId.Value,
                        BoqActor.FromSession(),
                        SelectedTag<ControlledRevisionSnapshot>(
                            ChainDrawingCombo),
                        SelectedTag<SiteControlItem>(
                            ChainRfiCombo));
                ChainResultText.Text =
                    "تطبيق أمر التغيير على BOQ الاتفاق #"
                    + agreement.Id + ": أُضيف "
                    + result.AddedBoqLineIds.Count + " بند"
                    + (result.AddedBoqLineIds.Count == 0
                        ? string.Empty
                        : " (" + string.Join(
                            "، ", result.AddedBoqLineIds) + ")")
                    + "، تُخطي " + result.SkippedCodes.Count
                    + " موجود/مرفوض"
                    + (result.SkippedCodes.Count == 0
                        ? string.Empty
                        : " (" + string.Join(
                            "، ", result.SkippedCodes) + ")")
                    + "."
                    + (result.Issues.Count == 0
                        ? string.Empty
                        : Environment.NewLine
                          + string.Join(
                              Environment.NewLine,
                              result.Issues));
                SetStatus(ChainResultText.Text);
                LoadChainSelectors();
            }
            catch (Exception ex)
            {
                ChainResultText.Text =
                    "تعذر تطبيق أمر التغيير: " + ex.Message;
                SetStatus(ChainResultText.Text);
            }
        }

        private async void TraceChain_Click(
            object sender, RoutedEventArgs e)
        {
            var orderId =
                SelectedTag<int?>(ChainChangeOrderCombo);
            if (!orderId.HasValue)
            {
                SetStatus("اختر أمر تغيير أولًا للتتبع.");
                return;
            }
            try
            {
                using var db = AppDbContextFactory.Default
                    .CreateDbContext();
                var trace = await SiteChainBoqService
                    .TraceFromDbAsync(
                        db, orderId.Value,
                        SelectedTag<ControlledRevisionSnapshot>(
                            ChainDrawingCombo),
                        SelectedTag<SiteControlItem>(
                            ChainRfiCombo));
                var certificateId =
                    SelectedTag<int?>(ChainCertificateCombo);
                ChainResultText.Text =
                    "سلسلة أمر تغيير " + trace.ChangeOrderNumber
                    + " (" + trace.ChangeOrderState
                    + ") على مشروع " + trace.ProjectId
                    + ": بنود BOQ مرتبطة "
                    + trace.BoqLineIds.Count
                    + (trace.BoqLineIds.Count == 0
                        ? string.Empty
                        : " (" + string.Join(
                            "، ", trace.BoqLineIds) + ")")
                    + "، مستخلصات معتمدة قاستها "
                    + trace.ApprovedCertificateIds.Count
                    + (trace.ApprovedCertificateIds.Count == 0
                        ? string.Empty
                        : " (" + string.Join(
                            "، ",
                            trace.ApprovedCertificateIds) + ")")
                    + (certificateId.HasValue
                        ? "، المستخلص المختار #"
                          + certificateId.Value
                          + (trace.ApprovedCertificateIds
                                 .Contains(certificateId.Value)
                              ? " قاس بنود الأمر واعتمد."
                              : " لم يقس بنود الأمر اعتمادًا بعد.")
                        : string.Empty)
                    + (trace.DrawingCode is null
                        ? string.Empty
                        : "، رسم " + trace.DrawingCode
                          + " إصدار "
                          + trace.DrawingRevisionLabel)
                    + (trace.RfiCode is null
                        ? string.Empty
                        : "، RFI " + trace.RfiCode)
                    + (trace.IsComplete
                        ? ". السلسلة مكتملة حتى مستخلص معتمد."
                        : ". السلسلة غير مكتملة بعد.")
                    + (trace.Issues.Count == 0
                        ? string.Empty
                        : Environment.NewLine
                          + string.Join(
                              Environment.NewLine, trace.Issues));
                SetStatus(ChainResultText.Text);
            }
            catch (Exception ex)
            {
                ChainResultText.Text =
                    "تعذر تتبع السلسلة: " + ex.Message;
                SetStatus(ChainResultText.Text);
            }
        }
    }
}
