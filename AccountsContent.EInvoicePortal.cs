using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.EInvoice;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// ربط الفاتورة الإلكترونية وبوابة العميل بصفحة الحسابات حتى
    /// حد المسودة/الرابط فقط:
    /// - «مسودة فاتورة إلكترونية»: من دفعة واردة محددة أو عقد
    ///   العميل، حوار يؤكد فيه المستخدم ما لا يملكه البرنامج
    ///   (كود الصنف، نسبة الضريبة، أجزاء العنوان) ثم توليد JSON
    ///   مسودة وعرضه وحفظه ملفًا — غير موقعة وغير مرسلة، وتنبيه
    ///   ETA صريح في الحوار نفسه. لا إرسال لأي جهة من هنا.
    /// - «بوابة العميل»: صفحة HTML (رصيد/عقود/مراحل/آخر دفعات)
    ///   تُرفع بآلية رابط الكشف القائمة نفسها
    ///   (ClientStatementLinkService) فترث الرابط العشوائي
    ///   والصلاحية والإلغاء بزر «إلغاء روابط الكشف».
    /// التجميع والحساب في خدمات نقية قابلة لبوابة الويب
    /// (EInvoiceDraftAssembler / ClientPortalDataAssembler)؛ هنا
    /// جمع البيانات من القاعدة والعرض فقط.
    /// </summary>
    public partial class AccountsContent
    {
        // ---------- بوابة العميل ----------

        private async void ClientPortalButton_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.IsStatementExportBusy) return;
            if (SimpleAccountingAppNew.Services.AppProfile.IsTrial)
            {
                AppDialogs.Show("بوابة العميل معطلة في النسخة التجريبية لأنها ترفع صفحة العميل إلى Google Drive.",
                    "نسخة تجريبية", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!PermissionService.RequireOrWarn(AppPermission.Export, Window.GetWindow(this))) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;
            bool ok = SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                "ستُرفع صفحة بوابة عميل (الرصيد والعقود والمراحل وآخر الدفعات، بلا هاتف ولا ملاحظات داخلية) " +
                "إلى Google Drive الخاص بك برابط عشوائي صالح 7 أيام.\n" +
                "من يصله الرابط يستطيع فتح الصفحة حتى انتهاء الصلاحية أو إلغائها بزر «إلغاء روابط الكشف».\n" +
                "لن يُرسل شيء تلقائيًا — ستُفتح محادثة واتساب بالرسالة جاهزة وتراجعها بنفسك.\n\nمتابعة؟",
                "بوابة العميل", yesText: "نعم، إنشاء رابط البوابة");
            if (!ok) return;
            _viewModel.IsStatementExportBusy = true;
            try
            {
                var now = DateTime.Now;
                var data = ClientPortalDataAssembler.Assemble(
                    snapshot.OfficeName,
                    snapshot.Client.OwnerName,
                    ClientStatementReportBuilder.Totals(snapshot).Remaining,
                    LoadPortalContracts(snapshot),
                    snapshot.Transactions
                        .Where(t => t.Type == TransactionType.Income)
                        .Select(t => new ClientPortalPaymentSource
                        {
                            Date = t.Date,
                            // بند الحركة فقط: الملاحظات داخلية لا تخرج،
                            // وكود الدفع رمز داخلي لا يُعرض للعميل.
                            Description = t.Item,
                            Method = null,
                            Amount = t.Amount
                        }),
                    now,
                    now + ClientStatementLinkService.DefaultValidity);
                string html = ClientPortalPackageBuilder.BuildHtml(data);
                var link = await new ClientStatementLinkService()
                    .CreateLinkAsync(snapshot.Client.ID, html);
                string message = ClientPortalDataAssembler.BuildShareMessage(
                    snapshot.OfficeName, link.Url, link.ExpiresAtUtc.ToLocalTime());
                bool copied = TryCopyToClipboard(message);
                var phone = WhatsAppPhoneNormalizer.Normalize(snapshot.Client.PhoneNumber);
                if (phone.IsValid)
                {
                    Process.Start(new ProcessStartInfo(
                        WhatsAppPhoneNormalizer.BuildWaMeUrl(phone.InternationalDigits!, message))
                        { UseShellExecute = true });
                    AppDialogs.Show(
                        "أُنشئ رابط بوابة العميل وفُتحت محادثة واتساب بالرسالة جاهزة — لم يُرسل شيء تلقائيًا؛ راجع واضغط إرسال بنفسك."
                        + (copied ? "\nونُسخت الرسالة والرابط في الحافظة احتياطيًا." : ""),
                        "بوابة العميل", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    AppDialogs.Show(
                        "أُنشئ رابط بوابة العميل ونُسخت الرسالة والرابط في الحافظة؛ رقم العميل غير صالح لفتح واتساب تلقائيًا فالصقهما يدويًا.\n" + link.Url,
                        "بوابة العميل", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إنشاء رابط بوابة العميل", ex.InnerException ?? ex, "بوابة العميل");
            }
            finally { _viewModel.IsStatementExportBusy = false; }
        }

        /// <summary>
        /// عقود العميل ومشاريعه لمصادر البوابة: المسدد لعقد الترخيص
        /// من وارد مرتبط به صراحة فقط (ProfessionalLicenseContractId)
        /// فلا يُستنتج من مبلغ أو بند، وعقد الإشراف بلا مسدد معروف
        /// فيُخفى بدل اختراعه. المؤرشف يخرج في المجمّع النقي.
        /// </summary>
        private List<ClientPortalContractSource> LoadPortalContracts(
            ClientStatementSnapshot snapshot)
        {
            int clientId = snapshot.Client.ID;
            var contracts = new List<ClientPortalContractSource>();

            foreach (var contract in _context.ProfessionalLicenseContracts
                         .AsNoTracking()
                         .Where(c => c.ClientId == clientId)
                         .OrderBy(c => c.ContractDate).ThenBy(c => c.ID)
                         .ToList())
            {
                decimal paid = snapshot.Transactions
                    .Where(t => t.Type == TransactionType.Income
                                && t.ProfessionalLicenseContractId == contract.ID)
                    .Sum(t => t.Amount);
                contracts.Add(new ClientPortalContractSource
                {
                    Title = string.IsNullOrWhiteSpace(contract.ServiceType)
                        ? "عقد ترخيص" : contract.ServiceType,
                    Reference = contract.ContractNumber,
                    TotalAmount = contract.TotalFees,
                    PaidAmount = paid,
                    IsArchived = contract.IsArchived
                });
            }

            foreach (var contract in _context.ProfessionalSupervisionContracts
                         .AsNoTracking()
                         .Where(c => c.ClientId == clientId)
                         .OrderBy(c => c.ContractDate).ThenBy(c => c.ID)
                         .ToList())
            {
                contracts.Add(new ClientPortalContractSource
                {
                    Title = string.IsNullOrWhiteSpace(contract.ProjectName)
                        ? "عقد إشراف" : "إشراف — " + contract.ProjectName,
                    Reference = contract.ContractNumber,
                    TotalAmount = contract.TotalFees,
                    PaidAmount = null,
                    IsArchived = contract.IsArchived
                });
            }

            foreach (var project in _context.SiteProjects.AsNoTracking()
                         .Where(sp => sp.ClientId == clientId)
                         .OrderBy(sp => sp.Id).ToList())
            {
                var stages = _context.SiteProjectStages.AsNoTracking()
                    .Where(st => st.ProjectId == project.Id)
                    .OrderBy(st => st.SortOrder).ToList();
                contracts.Add(new ClientPortalContractSource
                {
                    Title = project.ProjectName,
                    Reference = project.ProjectCode,
                    IsArchived = project.IsArchived,
                    Stages = stages.Select(st => new ClientPortalStage
                    {
                        Name = st.StageName,
                        Status = st.Status,
                        ProgressPercent = st.ProgressPercentage
                    }).ToList()
                });
            }

            return contracts;
        }

        // ---------- مسودة الفاتورة الإلكترونية ----------

        private void EInvoiceDraftButton_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.IsStatementExportBusy) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Export, Window.GetWindow(this))) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;

            var source = BuildEInvoiceDraftSource(snapshot);
            if (source == null) return;
            ShowEInvoiceDraftDialog(source);
        }

        /// <summary>
        /// مصدر المسودة من الدفعة الواردة المحددة إن وُجدت وإلا من
        /// أحدث عقد غير مؤرشف للعميل؛ بيانات المصدّر من العقد نفسه
        /// (الاسم/الرقم الضريبي/العنوان كما سُجلت فيه) وإلا من
        /// إعدادات المكتب، والمستقبِل من بيانات العميل. أجزاء
        /// العنوان (محافظة/مدينة/شارع) لا تُفكك آليًا من نص واحد —
        /// يملأ الحوار النص القائم في خانة الشارع/المدينة ويؤكد
        /// المستخدم التقسيم قبل التوليد.
        /// </summary>
        private EInvoiceDraftSource? BuildEInvoiceDraftSource(
            ClientStatementSnapshot snapshot)
        {
            int clientId = snapshot.Client.ID;
            var selectedTx = TransactionsDataGrid.SelectedItem as Transaction;
            if (selectedTx != null && selectedTx.Type != TransactionType.Income)
                selectedTx = null;
            if (selectedTx != null)
                selectedTx = snapshot.Transactions
                    .FirstOrDefault(t => t.ID == selectedTx.ID
                                         && t.Type == TransactionType.Income);

            var licenseContract = _context.ProfessionalLicenseContracts
                .AsNoTracking()
                .Where(c => c.ClientId == clientId && !c.IsArchived)
                .OrderByDescending(c => c.ContractDate)
                .ThenByDescending(c => c.ID)
                .FirstOrDefault();
            var supervisionContract = _context.ProfessionalSupervisionContracts
                .AsNoTracking()
                .Where(c => c.ClientId == clientId && !c.IsArchived)
                .OrderByDescending(c => c.ContractDate)
                .ThenByDescending(c => c.ID)
                .FirstOrDefault();
            // عقد الدفعة المرتبط صراحة يكسب، وإلا الأحدث تاريخًا.
            if (selectedTx?.ProfessionalLicenseContractId is int linkedId)
            {
                var linked = _context.ProfessionalLicenseContracts.AsNoTracking()
                    .FirstOrDefault(c => c.ID == linkedId && c.ClientId == clientId);
                if (linked != null) licenseContract = linked;
            }

            string? contractNumber = licenseContract?.ContractNumber
                ?? supervisionContract?.ContractNumber;
            string issuerName = FirstNonBlank(
                    licenseContract?.OfficeName, supervisionContract?.OfficeName)
                ?? snapshot.OfficeName;
            string? issuerTaxId = FirstNonBlank(
                licenseContract?.OfficeTaxNumber,
                supervisionContract?.OfficeTaxNumber);
            string? issuerStreet = FirstNonBlank(
                    licenseContract?.OfficeAddress,
                    supervisionContract?.OfficeAddress)
                ?? CleanSetting(SettingsManager.CurrentSettings?.CompanyAddress);

            decimal amount;
            string? description;
            if (selectedTx != null)
            {
                amount = selectedTx.Amount;
                description = selectedTx.Item;
            }
            else if (licenseContract != null)
            {
                amount = licenseContract.TotalFees;
                description = FirstNonBlank(
                    licenseContract.ServiceDescription,
                    licenseContract.ServiceType) ?? "أتعاب عقد ترخيص";
            }
            else if (supervisionContract?.TotalFees is decimal supervisionFees)
            {
                amount = supervisionFees;
                description = string.IsNullOrWhiteSpace(supervisionContract.ProjectName)
                    ? "أتعاب إشراف"
                    : "أتعاب إشراف — " + supervisionContract.ProjectName;
            }
            else
            {
                AppDialogs.Show(
                    "حدّد دفعة واردة من جدول الحركات أولًا، أو أنشئ عقدًا لهذا العميل، حتى تُبنى مسودة الفاتورة من دفعة أو عقد قائم.",
                    "مسودة فاتورة إلكترونية", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return null;
            }

            var client = snapshot.Client;
            return new EInvoiceDraftSource
            {
                IssuerName = issuerName,
                IssuerTaxId = issuerTaxId,
                IssuerStreet = issuerStreet,
                ReceiverType = EInvoiceDraftAssembler.InferReceiverType(
                    client.IDCardNumber),
                ReceiverId = client.IDCardNumber,
                ReceiverName = client.OwnerName,
                ReceiverCity = client.CityAndGovernorate,
                ReceiverStreet = client.Address,
                Description = description,
                Amount = amount,
                // لا نسبة مفترضة: صفر حتى يؤكد المستخدم في الحوار
                // أن المبلغ قبل الضريبة ونسبتها.
                VatRatePercent = 0m,
                InternalId = EInvoiceDraftAssembler.SuggestInternalId(
                    contractNumber, selectedTx?.PaymentCode, selectedTx?.ID),
                IssuedAt = DateTimeOffset.Now
            };
        }
    }
}
