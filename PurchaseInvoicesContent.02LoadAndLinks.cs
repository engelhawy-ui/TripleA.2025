// تحميل الفواتير وبحثها والموردين والعملاء وعقود النسبة وروابط الدفع المباشر.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using System.Windows.Input;
using Microsoft.Win32;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Windows.Data;
using System.Data;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Views.Ui;
using SimpleAccountingAppNew.ViewModels;

namespace SimpleAccountingAppNew
{
    partial class PurchaseInvoicesContent
    {

        private void LoadData()
        {
            LoadPurchaseInvoices();
            LoadSuppliers();
            LoadClients();
        }

        private void LoadPurchaseInvoices()
        {
            _viewModel.AllPurchaseInvoices.Clear();
            _loadedItemInvoiceIds.Clear();

            // «مدفوعة» محسوبة عند كل تحميل من دفعات الموردين المرتبطة،
            // فتتحدث تلقائيًا بعد أي تعديل/حذف دفعات في صفحتها ثم عودة
            // أو إعادة تحميل هنا. التجميع في SQL (بند 20) بدل سحب
            // كل الدفعات وتجميعها في الذاكرة.
            var paidByInvoice = _context.SupplierPayments
                .AsNoTracking()
                .Where(sp => sp.PurchaseInvoiceId.HasValue)
                .GroupBy(sp => sp.PurchaseInvoiceId!.Value)
                .Select(g => new { InvoiceId = g.Key, Total = g.Sum(sp => sp.Amount) })
                .ToDictionary(g => g.InvoiceId, g => g.Total);

            // إسقاط قائمة (بند 20): لا AttachmentData ولا بنود ولا
            // كيانات مورد/عميل كاملة لكل فاتورة — البنود تُحمَّل
            // للفاتورة المحددة فقط والمرفق عند عرضه فقط.
            var invoices = _context.PurchaseInvoices
                .AsNoTracking()
                .Select(pi => new PurchaseInvoice
                {
                    ID = pi.ID,
                    InvoiceNumber = pi.InvoiceNumber,
                    InvoiceDate = pi.InvoiceDate,
                    SupplierOrContractorId = pi.SupplierOrContractorId,
                    SupplierOrContractor = pi.SupplierOrContractor == null
                        ? null
                        : new SupplierOrContractor
                        {
                            ID = pi.SupplierOrContractor.ID,
                            Name = pi.SupplierOrContractor.Name,
                            PhoneNumber = pi.SupplierOrContractor.PhoneNumber
                        },
                    ClientId = pi.ClientId,
                    Client = pi.Client == null
                        ? null
                        : new Client
                        {
                            ID = pi.Client.ID,
                            OwnerName = pi.Client.OwnerName,
                            ClientCode = pi.Client.ClientCode,
                            PieceNumber = pi.Client.PieceNumber,
                            PhoneNumber = pi.Client.PhoneNumber
                        },
                    TotalAmount = pi.TotalAmount,
                    IsPaid = pi.IsPaid,
                    Payer = pi.Payer,
                    IsApproved = pi.IsApproved,
                    ApprovedAt = pi.ApprovedAt,
                    SupervisionContractId = pi.SupervisionContractId,
                    FeeItemId = pi.FeeItemId,
                    SiteProjectId = pi.SiteProjectId,
                    AppliedFeePercentage = pi.AppliedFeePercentage,
                    Notes = pi.Notes,
                    CreatedDate = pi.CreatedDate,
                    LastModifiedDate = pi.LastModifiedDate,
                    AttachmentFilename = pi.AttachmentFilename,
                    AttachmentType = pi.AttachmentType,
                    UpdatedAtUtc = pi.UpdatedAtUtc,
                    SyncId = pi.SyncId,
                    Items = new ObservableCollection<PurchaseInvoiceItem>()
                })
                .ToList();

            foreach (var invoice in invoices)
            {
                invoice.IsPaidComputed = PurchaseInvoicePageLogic.ComputeIsPaid(
                    invoice.Payer, invoice.TotalAmount,
                    paidByInvoice.TryGetValue(invoice.ID, out decimal paid) ? paid : 0m);
                _viewModel.AllPurchaseInvoices.Add(invoice);
            }
            ApplyInvoiceSearch();
        }

        /// <summary>
        /// تحميل بنود فاتورة محددة واحدة بإسقاط خفيف عند أول تحديد
        /// لها (بند 20). فاتورة بلا بنود تُعلَّم محمّلة حتى لا يتكرر
        /// الاستعلام عند كل تحديد.
        /// </summary>
        private void LoadSelectedInvoiceItems(PurchaseInvoice? invoice)
        {
            if (invoice == null || invoice.ID <= 0)
                return;
            if (invoice.Items is { Count: > 0 })
            {
                _loadedItemInvoiceIds.Add(invoice.ID);
                return;
            }
            if (!_loadedItemInvoiceIds.Add(invoice.ID))
                return;

            var items = _context.PurchaseInvoiceItems
                .AsNoTracking()
                .Where(item => item.PurchaseInvoiceId == invoice.ID)
                .OrderBy(item => item.ID)
                .Select(item => new PurchaseInvoiceItem
                {
                    ID = item.ID,
                    PurchaseInvoiceId = item.PurchaseInvoiceId,
                    GeneralItem = item.GeneralItem,
                    ItemDescription = item.ItemDescription,
                    Unit = item.Unit,
                    Quantity = item.Quantity,
                    UnitPrice = item.UnitPrice,
                    Notes = item.Notes,
                    CreatedDate = item.CreatedDate,
                    LastModifiedDate = item.LastModifiedDate
                })
                .ToList();
            invoice.Items = new ObservableCollection<PurchaseInvoiceItem>(items);
        }

        // خانة بحث موحدة لقائمة الفواتير (بند 11): فلترة فورية بنفس
        // مطابقة البحث الشامل (تطبيع عربي) وعدّاد «X نتيجة» وزر مسح.
        // البحث عرض فقط — لا يمس البيانات ولا الإجماليات.
        private void ApplyInvoiceSearch()
        {
            string? query = InvoiceSearchBox?.Text;
            int? selectedId = SelectedPurchaseInvoice?.ID > 0
                ? SelectedPurchaseInvoice.ID : null;
            var filtered = _viewModel.ApplyInvoiceSearch(query);
            if (InvoiceSearchCountText != null)
                InvoiceSearchCountText.Text = GlobalSearchService.ResultCountText(
                    filtered.Count, _viewModel.AllPurchaseInvoices.Count);

            var preserved = selectedId.HasValue
                ? filtered.FirstOrDefault(i => i.ID == selectedId.Value) : null;
            if (preserved != null)
            {
                SelectedPurchaseInvoice = preserved;
            }
            else if (selectedId.HasValue && !_isAddingNewInvoice && !_isEditMode)
            {
                // المحددة خرجت من نتائج البحث — لا تبقَ تفاصيلها معروضة
                SelectedPurchaseInvoice = new PurchaseInvoice();
                UpdateControlStates(false);
            }
        }

        private void InvoiceSearchBox_TextChanged(object sender, TextChangedEventArgs e) =>
            ApplyInvoiceSearch();

        private void ClearInvoiceSearchButton_Click(object sender, RoutedEventArgs e)
        {
            InvoiceSearchBox.Clear(); // يطلق TextChanged فيعيد القائمة كاملة
            InvoiceSearchBox.Focus();
        }

        private void LoadSuppliers()
        {
            SuppliersList.Clear();
            // إسقاط بحث/اختيار فقط (بند 20): لا بيانات بنكية/ضريبية
            var suppliers = _context.SuppliersOrContractors
                .AsNoTracking()
                .OrderBy(s => s.Name)
                .Select(s => new SupplierOrContractor
                {
                    ID = s.ID,
                    Name = s.Name,
                    PhoneNumber = s.PhoneNumber
                })
                .ToList();
            foreach (var supplier in suppliers)
                SuppliersList.Add(supplier);
        }

        private void LoadClients()
        {
            ClientsList.Clear();
            // إسقاط بحث/اختيار فقط (بند 20): لا أسرار بوابة ولا بيانات شخصية زائدة
            var clients = _context.Clients
                .AsNoTracking()
                .OrderBy(c => c.OwnerName)
                .Select(c => new Client
                {
                    ID = c.ID,
                    OwnerName = c.OwnerName,
                    ClientCode = c.ClientCode,
                    PieceNumber = c.PieceNumber,
                    PhoneNumber = c.PhoneNumber
                })
                .ToList();
            foreach (var client in clients)
                ClientsList.Add(client);
        }

        // ───────────────────────────────────────────────
        //  الربط الخلفي لعقد النسبة ومشروع الموقع
        //  (لا خانات لهما في الشاشة: الإدخال على قد الضرورة)
        // ───────────────────────────────────────────────

        // مرشحو الربط الجديد فقط: المؤرشف مغلق فلا يُقترح ولا
        // يُختار لفاتورة جديدة، وربط قائم به يبقى محفوظًا بمسار
        // existingContract في EnsureClientDirectLinks
        private List<ProfessionalSupervisionContract> ClientPercentageContracts(int clientId)
            => _context.ProfessionalSupervisionContracts
                .AsNoTracking()
                .Where(c => c.ClientId == clientId && !c.IsArchived)
                .OrderByDescending(c => c.ContractDate)
                .ThenByDescending(c => c.ID)
                .ToList()
                .Where(c => c.EffectiveKind == SupervisionContractKind.Percentage)
                .ToList();

        private List<SiteProject> ClientSiteProjects(int clientId)
            => _context.SiteProjects
                .AsNoTracking()
                .Where(pr => pr.ClientId == clientId)
                .OrderBy(pr => pr.ProjectName)
                .ThenBy(pr => pr.Id)
                .ToList();

        private static string ContractDisplay(ProfessionalSupervisionContract contract) =>
            PurchaseInvoicesPageLogic.ContractDisplay(contract);

        private static string ProjectDisplay(SiteProject project) =>
            PurchaseInvoicesPageLogic.ProjectDisplay(project);

        /// <summary>
        /// يربط فاتورة الدفع المباشر في الخلفية بمشروع موقع العميل وعقد
        /// إشرافه بنسبة: الرابط القائم الصحيح (يخص العميل الحالي) يبقى
        /// كما هو ولا يُفكّ صامتًا أبدًا، والوحيد يُربط تلقائيًا،
        /// والمتعدد يُسأل عنه بحوار اختيار صغير عند الحفظ فقط
        /// (allowDialog)، وإن لم يوجد عقد نسبة وفاتورة معتمدة تُعاد
        /// رسالة عربية واضحة. مشروع مرتبط بعقد يفرض عقده على الفاتورة
        /// (توافقًا مع تحقق خدمة التسوية)، وعقد قائم صحيح يحصر مشاريع
        /// الاختيار في المتوافقة معه. تغيير العميل نفسه هو الحالة
        /// الوحيدة التي يُستبدل فيها رابط لا يخص العميل الجديد، ويُذكر
        /// ذلك في notes ليظهر للمستخدم في رسالة الحفظ.
        /// يعيد null عند المتابعة، أو رسالة خطأ عربية، أو
        /// <see cref="LinkChoiceCancelled"/> إن ألغى المستخدم الحوار.
        /// </summary>
        private const string LinkChoiceCancelled = "\0cancelled";

        private string? EnsureClientDirectLinks(bool allowDialog, List<string> notes,
            int? clientIdOverride = null)
        {
            var invoice = SelectedPurchaseInvoice;
            if (invoice == null || invoice.Payer == PurchaseInvoicePayer.Office)
                return null;
            int? clientId = clientIdOverride ?? invoice.ClientId;
            if (!clientId.HasValue)
                return null; // رسالة «عميل مطلوب» عند الحفظ تتولى هذه الحالة

            var contracts = ClientPercentageContracts(clientId.Value);
            var projects = ClientSiteProjects(clientId.Value);

            // صحة الروابط القائمة: تخص العميل الحالي فعلًا؟
            ProfessionalSupervisionContract? existingContract = invoice.SupervisionContractId.HasValue
                ? _context.ProfessionalSupervisionContracts.AsNoTracking()
                    .FirstOrDefault(c => c.ID == invoice.SupervisionContractId.Value)
                : null;
            bool contractKept = existingContract != null &&
                                existingContract.ClientId == clientId.Value;
            SiteProject? existingProject = invoice.SiteProjectId.HasValue
                ? _context.SiteProjects.AsNoTracking()
                    .FirstOrDefault(pr => pr.Id == invoice.SiteProjectId.Value)
                : null;
            bool projectKept = existingProject != null &&
                               existingProject.ClientId == clientId.Value;

            // رابطان قائمان صحيحان لكن متناقضان (المشروع مرتبط بعقد
            // آخر): لا إصلاح صامت؛ رسالة واضحة عند الحفظ فقط.
            if (contractKept && projectKept &&
                existingProject!.SupervisionContractId.HasValue &&
                existingProject.SupervisionContractId.Value != existingContract!.ID)
            {
                return allowDialog
                    ? "مشروع الموقع المرتبط بهذه الفاتورة مرتبط بعقد إشراف مختلف عن عقد النسبة المرتبط بها. " +
                      "وحّد ربط المشروع بالعقد من إدارة الموقع/العقود ثم احفظ من جديد؛ لم يُغيَّر أي رابط تلقائيًا."
                    : null;
            }

            // 1) مشروع الموقع: مرشحوه محصورون في المتوافقة مع عقد قائم صحيح.
            var projectCandidates = contractKept
                ? projects.Where(pr => !pr.SupervisionContractId.HasValue ||
                                       pr.SupervisionContractId.Value == existingContract!.ID).ToList()
                : projects;
            var projectDecision = PurchaseInvoicePageLogic.ResolveAutoLink(
                invoice.SiteProjectId, projectKept,
                projectCandidates.Select(pr => pr.Id).ToList());
            SiteProject? resolvedProject = projectKept ? existingProject : null;
            switch (projectDecision.Decision)
            {
                case AutoLinkDecision.KeepExisting:
                    break;
                case AutoLinkDecision.Assign:
                    resolvedProject = projectCandidates.First(pr => pr.Id == projectDecision.Id);
                    invoice.SiteProjectId = resolvedProject.Id;
                    notes.Add($"رُبطت الفاتورة تلقائيًا بمشروع الموقع الوحيد للعميل: {ProjectDisplay(resolvedProject)}.");
                    break;
                case AutoLinkDecision.NeedChoice:
                    if (!allowDialog) break; // يُسأل عند الحفظ
                    var projectChoice = ShowLinkChoiceDialog(
                        "اختيار مشروع الموقع",
                        "لهذا العميل أكثر من مشروع موقع. اختر المشروع الذي تخصه هذه الفاتورة:",
                        projectCandidates
                            .Select(pr => new LinkChoiceOption(pr.Id, ProjectDisplay(pr)))
                            .Prepend(new LinkChoiceOption(null, "— بدون مشروع موقع —"))
                            .ToList());
                    if (projectChoice == null) return LinkChoiceCancelled;
                    if (!projectChoice.Id.HasValue && invoice.SiteProjectId.HasValue && !projectKept)
                        notes.Add("أُلغي ربط مشروع موقع لا يخص العميل الحالي باختيارك «بدون مشروع موقع».");
                    invoice.SiteProjectId = projectChoice.Id;
                    resolvedProject = projectChoice.Id.HasValue
                        ? projectCandidates.First(pr => pr.Id == projectChoice.Id.Value)
                        : null;
                    if (resolvedProject != null)
                        notes.Add($"رُبطت الفاتورة بمشروع الموقع المختار: {ProjectDisplay(resolvedProject)}.");
                    break;
                case AutoLinkDecision.None:
                    if (invoice.SiteProjectId.HasValue && !projectKept)
                    {
                        invoice.SiteProjectId = null;
                        notes.Add("أُلغي ربط مشروع موقع لا يخص العميل الحالي (لا مشروع موقع لهذا العميل).");
                    }
                    resolvedProject = null;
                    break;
            }

            // 2) عقد النسبة: مشروع محلول مرتبط بعقد يفرض ذلك العقد.
            if (!contractKept && resolvedProject?.SupervisionContractId is int projectContractId)
            {
                var projectContract = contracts.FirstOrDefault(c => c.ID == projectContractId);
                if (projectContract != null)
                {
                    invoice.SupervisionContractId = projectContract.ID;
                    notes.Add($"رُبطت الفاتورة تلقائيًا بعقد النسبة المرتبط بمشروع الموقع: {ContractDisplay(projectContract)}.");
                    contractKept = true;
                    existingContract = projectContract;
                }
                else if (invoice.IsApproved && allowDialog)
                {
                    return "مشروع الموقع المرتبط بهذه الفاتورة مرتبط بعقد إشراف ليس عقد نسبة مئوية نشطًا (أو عقد مؤرشف)، " +
                           "فلا يمكن احتساب أتعاب نسبة منها. اجعل عقد المشروع عقد نسبة نشطًا أو فكّ ربط المشروع بالعقد من إدارة الموقع ثم احفظ من جديد.";
                }
                else if (invoice.SupervisionContractId.HasValue && allowDialog)
                {
                    // غير معتمدة: عقد قائم لا يخص العميل الحالي يُلغى
                    // بملاحظة بدل حفظ رابط متناقض ترفضه التسوية.
                    invoice.SupervisionContractId = null;
                    notes.Add("أُلغي ربط عقد نسبة لا يخص العميل الحالي.");
                }
            }

            if (!contractKept)
            {
                var contractDecision = PurchaseInvoicePageLogic.ResolveAutoLink(
                    invoice.SupervisionContractId, existingBelongsToClient: false,
                    contracts.Select(c => c.ID).ToList());
                switch (contractDecision.Decision)
                {
                    case AutoLinkDecision.Assign:
                        var only = contracts.First(c => c.ID == contractDecision.Id);
                        invoice.SupervisionContractId = only.ID;
                        notes.Add($"رُبطت الفاتورة تلقائيًا بعقد النسبة الوحيد للعميل: {ContractDisplay(only)}.");
                        contractKept = true;
                        break;
                    case AutoLinkDecision.NeedChoice:
                        if (!allowDialog) break;
                        var options = contracts
                            .Select(c => new LinkChoiceOption(c.ID, ContractDisplay(c)))
                            .ToList();
                        if (!invoice.IsApproved)
                            options.Insert(0, new LinkChoiceOption(null, "— بدون عقد نسبة الآن —"));
                        var contractChoice = ShowLinkChoiceDialog(
                            "اختيار عقد الإشراف بنسبة",
                            "لهذا العميل أكثر من عقد إشراف بنسبة. اختر العقد الذي تُحتسب أتعابه من هذه الفاتورة:",
                            options);
                        if (contractChoice == null) return LinkChoiceCancelled;
                        invoice.SupervisionContractId = contractChoice.Id;
                        if (contractChoice.Id.HasValue)
                        {
                            notes.Add("رُبطت الفاتورة بعقد النسبة المختار: " +
                                      ContractDisplay(contracts.First(c => c.ID == contractChoice.Id.Value)) + ".");
                            contractKept = true;
                        }
                        else if (invoice.SupervisionContractId.HasValue)
                        {
                            invoice.SupervisionContractId = null;
                            notes.Add("أُلغي ربط عقد نسبة لا يخص العميل الحالي.");
                        }
                        break;
                    case AutoLinkDecision.None:
                        if (invoice.SupervisionContractId.HasValue && allowDialog && !invoice.IsApproved)
                        {
                            invoice.SupervisionContractId = null;
                            notes.Add("أُلغي ربط عقد نسبة لا يخص العميل الحالي (لا عقد نسبة لهذا العميل).");
                        }
                        break;
                }
            }

            if (allowDialog && invoice.IsApproved && !contractKept)
            {
                return contracts.Count == 0
                    ? "اعتماد فاتورة دفع مباشر يحتاج عقد إشراف بنسبة يخص العميل حتى تُحتسب الأتعاب المستحقة، " +
                      "ولا يوجد لهذا العميل أي عقد نسبة. أنشئ عقد إشراف بنسبة للعميل أولًا، أو ألغِ اعتماد الفاتورة واحفظها غير معتمدة."
                    : "اعتماد فاتورة دفع مباشر يحتاج اختيار عقد إشراف بنسبة يخص العميل حتى تُحتسب الأتعاب المستحقة.";
            }
            return null;
        }
    }
}
