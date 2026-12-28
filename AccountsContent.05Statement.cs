// كشف الحساب وطباعته وإيصال الاستلام وتصديره وواتساب ورابط الكشف.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AccountsContent
    {

        // ================= كشف الحساب: لقطة واحدة لكل المخرجات =================
        // الطباعة وExcel وPDF وHTML وCSV وواتساب كلها من نفس اللقطة لحظة
        // الضغط: إعادة استعلام العميل وحركاته (AsNoTracking) مع فواتير
        // المشتريات وبنودها والمورد، لا من نصوص الشاشة ولا من قائمة قديمة.
        // الشاشة بلا فلاتر فترة/نوع/بحث على الحركات (البحث لاختيار العميل،
        // والنوع/التاريخ لحقول الإدخال)، فالكشف يشمل كل حركات العميل ويذكر
        // ذلك صراحة في ترويسة المستند.

        private ClientStatementSnapshot? LoadStatementSnapshot()
        {
            if (EnsureClientSelected() is not Client selected)
            {
                AppDialogs.Show("يرجى اختيار العميل أولاً لإنشاء كشف الحساب.", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }

            var client = _context.Clients.AsNoTracking()
                .FirstOrDefault(c => c.ID == selected.ID);
            if (client == null)
            {
                AppDialogs.Show("العميل المحدد لم يعد موجودًا في قاعدة البيانات. حدّث الشاشة وحاول مجددًا.",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }

            var transactions = _context.Transactions.AsNoTracking()
                .Where(t => t.ClientId == client.ID)
                .Include(t => t.PurchaseInvoice)
                    .ThenInclude(pi => pi!.Items)
                .Include(t => t.PurchaseInvoice)
                    .ThenInclude(pi => pi!.SupplierOrContractor)
                .OrderBy(t => t.Date).ThenBy(t => t.ID)
                .ToList();

            // فواتير الخامات التي دفعها العميل مباشرة (مسددة منه أو
            // مستحقة عليه للمورد) ببنودها وموردها — قسم مستقل في الكشف
            // خارج وارد/منصرف النقدي، وتشمل غير المعتمدة أيضًا حتى لا
            // تختفي فاتورة مسجلة من كشف العميل. عقد الإشراف ومشروع
            // الموقع يُحمَّلان برقميهما إلى قواميس أسماء في اللقطة.
            var clientDirectInvoices = _context.PurchaseInvoices.AsNoTracking()
                .Where(pi => pi.ClientId == client.ID
                             && pi.Payer != PurchaseInvoicePayer.Office)
                .Include(pi => pi.Items)
                .Include(pi => pi.SupplierOrContractor)
                .OrderBy(pi => pi.InvoiceDate).ThenBy(pi => pi.ID)
                .ToList();

            var contractIds = clientDirectInvoices
                .Select(pi => pi.SupervisionContractId)
                .Where(id => id.HasValue).Select(id => id!.Value)
                .Distinct().ToList();
            var contractNumbers = contractIds.Count == 0
                ? new Dictionary<int, string>()
                : _context.ProfessionalSupervisionContracts.AsNoTracking()
                    .Where(c => contractIds.Contains(c.ID))
                    .ToDictionary(c => c.ID, c => c.ContractNumber);

            var siteProjectIds = clientDirectInvoices
                .Select(pi => pi.SiteProjectId)
                .Where(id => id.HasValue).Select(id => id!.Value)
                .Distinct().ToList();
            var siteProjectNames = siteProjectIds.Count == 0
                ? new Dictionary<int, string>()
                : _context.SiteProjects.AsNoTracking()
                    .Where(sp => siteProjectIds.Contains(sp.Id))
                    .ToDictionary(sp => sp.Id,
                        sp => string.IsNullOrWhiteSpace(sp.ProjectCode)
                            ? sp.ProjectName
                            : $"{sp.ProjectCode} — {sp.ProjectName}");

            string? logoPath = CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null;
            return new ClientStatementSnapshot(client, transactions, DateTime.Now,
                CompanyInfoService.CompanyName, logoPath,
                clientDirectInvoices, contractNumbers, siteProjectNames);
        }

        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.IsStatementExportBusy) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;

            _viewModel.IsStatementExportBusy = true;
            try
            {
                // نافذة المعاينة/الطباعة الجديدة من نفس مستند الكشف:
                // معاينة كما ستخرج، طباعة مباشرة على طابعة مختارة،
                // وحفظ PDF/HTML/Excel من النافذة نفسها — بلا PDF مؤقت
                // ولا تطبيق مقترن ولا طباعة بصرية قاصّة للشبكة.
                var document = ClientStatementReportBuilder.Build(snapshot);
                ReportPrintHelper.ShowPrintWindow(document, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "فتح طباعة كشف الحساب", ex.InnerException ?? ex);
            }
            finally
            {
                _viewModel.IsStatementExportBusy = false;
            }
        }

        private void PrintReceiptButton_Click(object sender, RoutedEventArgs e)
        {
            if (TransactionsDataGrid.SelectedItem is not Transaction selected)
            {
                AppDialogs.Show("حدّد حركة واردة من الجدول أولًا لطباعة إيصال استلامها.",
                    "إيصال استلام", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (selected.Type != TransactionType.Income)
            {
                AppDialogs.Show("إيصال الاستلام للوارد من العميل فقط؛ الحركة المحددة ليست واردة.",
                    "إيصال استلام", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            PrintReceiptForTransaction(selected.ID);
        }

        /// <summary>
        /// إيصال استلام لحركة واردة من لقطة الكشف نفسها: المتبقي بعد
        /// الحركة هو الرصيد الجاري في دفتر الكشف حتى هذه الحركة
        /// (وارد − منصرف − تكلفة مشتريات − أتعاب إشراف مستحقة عن خامات
        /// دفعها العميل مباشرة، بترتيب التاريخ ثم الرقم).
        /// قراءة وطباعة فقط، بلا أي تغيير في الحسابات.
        /// </summary>
        private void PrintReceiptForTransaction(int transactionId)
        {
            if (_viewModel.IsStatementExportBusy) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;
            var tx = snapshot.Transactions.FirstOrDefault(t => t.ID == transactionId);
            if (tx == null || tx.Type != TransactionType.Income)
            {
                AppDialogs.Show("الحركة المحددة لم تعد موجودة أو ليست واردة. حدّث الشاشة وحاول مجددًا.",
                    "إيصال استلام", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var keptMirrors = new HashSet<Transaction>(
                FinancialSummaryService.DeduplicateChangeOrderMirrors(
                    snapshot.Transactions));
            decimal remaining = 0;
            foreach (var t in snapshot.Transactions)
            {
                if (!keptMirrors.Contains(t))
                    continue; // مرآة مكررة: الأول يحكم الرصيد الجاري
                // نفس تعريف رصيد الكشف: الوارد يزيد، والمصروف/تكلفة
                // المشتريات/أتعاب الإشراف المستحقة تنقص (الأتعاب فقط،
                // لا قيمة خامات العميل المباشرة)، والأنواع الأخرى لا تؤثر.
                remaining += t.Type == TransactionType.Income ? t.Amount
                    : t.Type is TransactionType.Expense or TransactionType.CostOfPurchase
                        or TransactionType.SupervisionFeeAccrual
                        ? -t.Amount : 0m;
                if (t.ID == tx.ID) break;
            }

            var description = string.IsNullOrWhiteSpace(tx.Notes)
                ? tx.Item
                : $"{tx.Item} — {tx.Notes}";
            // إيصال دفعة أجنبية يذكر الأصلي والسعر الصريح
            // بجانب مبلغ الجنيه المقيد.
            if (ForeignCurrencyPaymentLogic.Describe(tx) is { } foreignText)
                description = $"{description} — {foreignText}";
            // حساب الإيصال هو حساب الخزينة الذي دخلته الدفعة
            // فعلًا: وارد بالعهدة يظهر «عهدة {اسم الموظف}» لا
            // «عهدة» مجردة — من مرآة الخزينة القائمة أولًا كما
            // قُيدت، وإلا من اسم الموظف المرتبط بالحركة.
            var mirror = _context.TreasuryTransactions.AsNoTracking()
                .Where(t => t.RelatedAccountId == tx.ID
                            && t.Type == TransactionType.Income)
                .OrderBy(t => t.Id)
                .FirstOrDefault();
            string? existingCustodyAccount =
                ClientCustodyPaymentLogic.ExistingCustodyAccount(mirror);
            string? custodyEmployeeName = null;
            if (existingCustodyAccount == null
                && ClientCustodyPaymentLogic.RequiresEmployee(tx.PaymentCode)
                && tx.EmployeeId.HasValue)
            {
                custodyEmployeeName = _context.Employees.AsNoTracking()
                    .Where(e => e.Id == tx.EmployeeId.Value)
                    .Select(e => e.Name)
                    .FirstOrDefault();
            }
            string receiptAccountName =
                existingCustodyAccount != null
                && ClientCustodyPaymentLogic.RequiresEmployee(tx.PaymentCode)
                    ? existingCustodyAccount
                    : ClientCustodyPaymentLogic.TreasuryAccountName(
                        tx.PaymentCode,
                        custodyEmployeeName,
                        existingCustodyAccount ?? mirror?.ToAccount);
            var settings = SettingsManager.CurrentSettings;
            var receiptData = new ReceiptData(
                ReceiptKind.ClientReceipt,
                snapshot.OfficeName,
                snapshot.LogoPath,
                $"REC-{tx.ID}",
                tx.Date,
                snapshot.Client.OwnerName,
                snapshot.Client.ClientCode,
                tx.Amount,
                tx.PaymentCode,
                receiptAccountName,
                description,
                tx.PurchaseInvoice == null ? null : $"فاتورة {tx.PurchaseInvoice.InvoiceNumber}",
                remaining,
                "المتبقي للعميل بعد الحركة",
                DateTime.Now,
                OfficeActivity: "مكتب استشارات هندسية",
                OfficeAddress: CleanSetting(settings?.CompanyAddress),
                OfficePhone: CleanSetting(settings?.CompanyPhone),
                OfficeEmail: CleanSetting(settings?.CompanyEmail),
                PartyPhone: snapshot.Client.PhoneNumber,
                Notes: tx.Notes);

            _viewModel.IsStatementExportBusy = true;
            try
            {
                // نافذة معاينة/طباعة الإيصال الجديدة: طباعة مباشرة على
                // طابعة مختارة بتصميم الإيصال المعتمد، أو حفظ PDF/HTML/Excel.
                ReceiptPrintHelper.ShowPrintWindow(receiptData, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إنشاء إيصال الاستلام", ex.InnerException ?? ex, "إيصال استلام");
            }
            finally { _viewModel.IsStatementExportBusy = false; }
        }

        private static string? CleanSetting(string? value)
            => AccountsPageLogic.CleanSetting(value);

        private async void ExportStatement_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.IsStatementExportBusy) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;

            _viewModel.IsStatementExportBusy = true;
            try
            {
                var document = ClientStatementReportBuilder.Build(snapshot);
                var service = new ExportService();
                // اختيار صيغة موحد: Excel / HTML / PDF / CSV بنفس المحتوى
                await service.ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تصدير كشف الحساب", ex.InnerException ?? ex);
            }
            finally
            {
                _viewModel.IsStatementExportBusy = false;
            }
        }

        private void SendWhatsAppButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.AppProfile.IsTrial)
            {
                AppDialogs.Show("واتساب معطل في النسخة التجريبية.",
                    "نسخة تجريبية", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            // إخراج كشف الحساب لواتساب/الحافظة تصدير فعلي للبيانات
            if (!PermissionService.RequireOrWarn(AppPermission.Export, Window.GetWindow(this)))
                return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;

            // الملخص من نفس لقطة الكشف وإجمالياته، لا من نصوص الشاشة.
            // يُنسخ في الحافظة دائمًا احتياطيًا — حتى عند رقم ناقص/
            // غير صالح — حتى يمكن لصقه يدويًا في أي محادثة.
            string message = ClientStatementReportBuilder.BuildWhatsAppMessage(snapshot);
            bool copied = TryCopyToClipboard(message);

            var phone = WhatsAppPhoneNormalizer.Normalize(snapshot.Client.PhoneNumber);
            if (!phone.IsValid)
            {
                AppDialogs.Show(
                    phone.ErrorMessage +
                    (copied
                        ? "\n\nنُسخ نص كشف الحساب في الحافظة احتياطيًا؛ الصقه يدويًا في محادثة العميل إن أردت."
                        : "\n\nوتعذّر أيضًا نسخ نص الكشف في الحافظة؛ جرّب زر التصدير بدلًا من ذلك."),
                    "واتساب — رقم العميل",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // رابط wa.me الرسمي برقم دولي ونص مشفّر: يفتح المحادثة
            // والنص جاهز فيها، ولا يُرسل تلقائيًا — المستخدم يراجع
            // ويضغط إرسال بنفسه داخل واتساب.
            string whatsappUrl = WhatsAppPhoneNormalizer.BuildWaMeUrl(
                phone.InternationalDigits!, message);
            try
            {
                Process.Start(new ProcessStartInfo(whatsappUrl)
                    { UseShellExecute = true });
                AppDialogs.Show(
                    "فُتحت محادثة واتساب العميل ونص كشف الحساب جاهز فيها — لم يُرسل شيء تلقائيًا؛ راجعه واضغط إرسال بنفسك." +
                    (copied
                        ? "\nونُسخ النص أيضًا في الحافظة احتياطيًا إن لم يظهر كاملًا في المحادثة."
                        : "\nتنبيه: تعذّر نسخ النص في الحافظة احتياطيًا."),
                    "واتساب — كشف الحساب",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppDialogs.Show(Window.GetWindow(this),
                    ArabicError.Format("فتح رابط واتساب في المتصفح", ex) +
                    (copied
                        ? "\n\nنُسخ نص كشف الحساب في الحافظة؛ الصقه يدويًا في محادثة العميل."
                        : string.Empty),
                    "واتساب — كشف الحساب",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void StatementLinkButton_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.IsStatementExportBusy) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Export, Window.GetWindow(this))) return;
            var snapshot = LoadStatementSnapshot();
            if (snapshot == null) return;
            bool ok = SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                "سيُرفع كشف حساب العميل إلى Google Drive الخاص بك برابط عشوائي صالح 7 أيام.\n" +
                "من يصله الرابط يستطيع فتح الكشف حتى انتهاء الصلاحية أو إلغائه بزر «إلغاء روابط الكشف».\n" +
                "لن يُرسل شيء تلقائيًا — ستُفتح محادثة واتساب بالرسالة جاهزة وتراجعها بنفسك.\n\nمتابعة؟",
                "رابط كشف حساب آمن", yesText: "نعم، إنشاء الرابط");
            if (!ok) return;
            _viewModel.IsStatementExportBusy = true;
            try
            {
                var document = ClientStatementReportBuilder.Build(snapshot);
                string html = new HtmlReportWriter().BuildHtml(document);
                html = AppendProjectsSection(html, snapshot.Client.ID);
                var service = new ClientStatementLinkService();
                var link = await service.CreateLinkAsync(snapshot.Client.ID, html);
                string message = ClientStatementReportBuilder.BuildWhatsAppMessage(snapshot)
                    + "\n\nكشف الحساب كاملًا (رابط صالح حتى "
                    + link.ExpiresAtUtc.ToLocalTime().ToString("yyyy-MM-dd")
                    + "):\n" + link.Url;
                bool copied = TryCopyToClipboard(message);
                var phone = WhatsAppPhoneNormalizer.Normalize(snapshot.Client.PhoneNumber);
                if (phone.IsValid)
                {
                    Process.Start(new ProcessStartInfo(
                        WhatsAppPhoneNormalizer.BuildWaMeUrl(phone.InternationalDigits!, message))
                        { UseShellExecute = true });
                    AppDialogs.Show(
                        "أُنشئ رابط الكشف وفُتحت محادثة واتساب بالرسالة جاهزة — لم يُرسل شيء تلقائيًا؛ راجع واضغط إرسال بنفسك."
                        + (copied ? "\nونُسخت الرسالة والرابط في الحافظة احتياطيًا." : ""),
                        "رابط كشف حساب آمن", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    AppDialogs.Show(
                        "أُنشئ رابط الكشف ونُسخت الرسالة والرابط في الحافظة؛ رقم العميل غير صالح لفتح واتساب تلقائيًا فالصقهما يدويًا.\n" + link.Url,
                        "رابط كشف حساب آمن", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إنشاء رابط الكشف", ex.InnerException ?? ex, "رابط كشف حساب آمن");
            }
            finally { _viewModel.IsStatementExportBusy = false; }
        }

        private async void RevokeStatementLinksButton_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.IsStatementExportBusy) return;
            if (EnsureClientSelected() is not Client selected)
            {
                AppDialogs.Show("يرجى اختيار العميل أولاً.", "إلغاء روابط الكشف",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _viewModel.IsStatementExportBusy = true;
            try
            {
                int count = await new ClientStatementLinkService()
                    .RevokeClientLinksAsync(selected.ID);
                AppDialogs.Show(count == 0
                    ? "لا توجد روابط كشف فعالة لهذا العميل."
                    : $"أُلغي {count} رابط كشف وحُذفت ملفاتها من Google Drive نهائيًا.",
                    "إلغاء روابط الكشف", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إلغاء روابط الكشف", ex.InnerException ?? ex, "إلغاء روابط الكشف");
            }
            finally { _viewModel.IsStatementExportBusy = false; }
        }

        /// <summary>قسم العقود والمشاريع والمراحل يُلحق بصفحة الكشف إن وجدت.</summary>
        private string AppendProjectsSection(string html, int clientId)
        {
            var projects = _context.SiteProjects.AsNoTracking()
                .Where(sp => sp.ClientId == clientId).ToList();
            if (projects.Count == 0) return html;
            var sb = new System.Text.StringBuilder();
            sb.Append("<section dir='rtl'><h2>المشاريع والمراحل</h2>");
            foreach (var project in projects)
            {
                sb.Append("<h3>").Append(System.Net.WebUtility.HtmlEncode(
                    $"{project.ProjectCode} — {project.ProjectName}")).Append("</h3><ul>");
                var stages = _context.SiteProjectStages.AsNoTracking()
                    .Where(st => st.ProjectId == project.Id)
                    .OrderBy(st => st.SortOrder).ToList();
                foreach (var stage in stages)
                    sb.Append("<li>").Append(System.Net.WebUtility.HtmlEncode(
                        $"{stage.StageName}: {stage.Status} ({stage.ProgressPercentage:0}%)"))
                      .Append("</li>");
                sb.Append("</ul>");
            }
            sb.Append("</section>");
            int bodyEnd = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            return bodyEnd >= 0 ? html.Insert(bodyEnd, sb.ToString()) : html + sb;
        }

        private static bool TryCopyToClipboard(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch
            {
                // الحافظة قد تكون مشغولة ببرنامج آخر لحظيًا؛ النسخ
                // احتياطي فلا يُسقط فتح المحادثة ولا يُخفى فشله.
                return false;
            }
        }

        public void RefreshCompanyInfo()
        {
            // تحديث اسم الشركة في عنوان النافذة فوراً عند تحديث الإعدادات
            UpdateCompanyInfoInTitle();
        }
    }
}
