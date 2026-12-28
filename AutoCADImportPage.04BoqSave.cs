// AutoCADImportPage.04BoqSave.cs — موجة 2 خطة 4 (43):
// منتقي مشروع/اتفاق مقاول ورسم مضبوط الإصدار وزر حفظ
// BOQ في تبويب المقايسة. الحفظ عبر SiteChainBoqService
// .ApplyCadAsync نفسه (مسودات CadBoqDraftLink بدفتر
// الأسعار والرسم الحالي المعتمد، ثم ContractorBoqService
// بصلاحياته) وبأكواد حتمية فإعادة الحفظ بلا تكرار.
// بند مقايسة بلا مفتاح دفتر أسعار يُعلن ويُتخطى، والكمية
// والسعر كما في المقايسة حرفيًا بلا تعديل رقم.
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Drawings;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.SiteControl;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AutoCADImportPage
    {
        private List<SiteProject> _boqProjects = new();
        private List<ContractorAgreement> _boqAgreements = new();

        /// <summary>
        /// تحميل مشروعات/اتفاقات قائمة ورسومات مضبوطة حالية
        /// معتمدة قراءة فقط؛ فشل القراءة يُعلن في نتيجة
        /// الحفظ ولا يعطّل المقايسة.
        /// </summary>
        private void LoadBoqSelectors()
        {
            WireBoqSectionEvents();
            try
            {
                using var context = new AppDbContext();
                _boqProjects = context.SiteProjects
                    .AsNoTracking()
                    .OrderByDescending(p => p.Id).ToList();
                _boqAgreements = context.ContractorAgreements
                    .AsNoTracking()
                    .OrderByDescending(a => a.Id).ToList();
                BoqSection.ProjectSelector.ItemsSource = _boqProjects
                    .Select(p => new ComboBoxItem
                    {
                        Content = p.ProjectCode + " — "
                                  + p.ProjectName,
                        Tag = p.Id,
                    }).ToList();
                BoqSection.ProjectSelector.SelectedIndex =
                    _boqProjects.Count > 0 ? 0 : -1;
                RefreshBoqAgreementCombo();

                string? payload = Plan4MetaJsonStore.Load(
                    context, "site-drawings");
                var drawings =
                    new List<ControlledRevisionSnapshot>();
                if (payload is not null
                    && Plan4MetaJsonStore.TryDeserialize(
                        payload,
                        out List<ControlledRevisionSnapshot>?
                            snapshots,
                        out _)
                    && snapshots is not null)
                    drawings = snapshots
                        .Where(d => d.IsCurrent
                            && d.Status
                                == ControlledRevisionStatus
                                    .Approved)
                        .ToList();
                BoqSection.DrawingSelector.ItemsSource = drawings
                    .Select(d => new ComboBoxItem
                    {
                        Content = d.DocumentCode + " إصدار "
                                  + d.RevisionLabel + " — "
                                  + d.DocumentTitle,
                        Tag = d,
                    }).ToList();
                BoqSection.DrawingSelector.SelectedIndex =
                    drawings.Count > 0 ? 0 : -1;
                if (drawings.Count == 0)
                    BoqSection.Result =
                        "لا رسم مضبوط حالي معتمد محفوظ بعد؛ "
                        + "سجّله واعتمده من صفحة ضبط الموقع "
                        + "ثم حدّث القوائم. الحفظ بلا رسم "
                        + "يبني بنودًا موسومة غير مكتملة الأثر.";
            }
            catch (Exception ex)
            {
                BoqSection.Result =
                    "تعذر تحميل مشروعات/اتفاقات/رسومات BOQ: "
                    + ex.Message;
            }
        }

        private int? SelectedBoqProjectId() =>
            (BoqSection.ProjectSelector.SelectedItem as ComboBoxItem)?.Tag
                is int id ? id : null;

        private void RefreshBoqAgreementCombo()
        {
            var projectId = SelectedBoqProjectId();
            var agreements = projectId.HasValue
                ? _boqAgreements
                    .Where(a => a.ProjectId == projectId.Value)
                    .ToList()
                : new List<ContractorAgreement>();
            BoqSection.AgreementSelector.ItemsSource = agreements
                .Select(a => new ComboBoxItem
                {
                    Content = "اتفاق #" + a.Id + " — "
                              + a.Title + " (" + a.State + ")",
                    Tag = a.Id,
                }).ToList();
            BoqSection.AgreementSelector.SelectedIndex =
                agreements.Count > 0 ? 0 : -1;
        }

        private bool _boqEventsWired;

        private void WireBoqSectionEvents()
        {
            if (_boqEventsWired) return;
            _boqEventsWired = true;
            BoqSection.ProjectChanged +=
                (sender, e) => RefreshBoqAgreementCombo();
            BoqSection.RefreshRequested +=
                (sender, e) => btnRefreshBoqLists_Click(
                    sender, new RoutedEventArgs());
            BoqSection.SaveRequested +=
                (sender, e) => btnSaveBoq_Click(
                    sender, new RoutedEventArgs());
        }

        private void btnRefreshBoqLists_Click(
            object sender, RoutedEventArgs e)
        {
            LoadBoqSelectors();
            txtStatus.Text =
                "حُدّثت قوائم BOQ: " + _boqProjects.Count
                + " مشروع، " + _boqAgreements.Count + " اتفاق.";
        }

        private async void btnSaveBoq_Click(
            object sender, RoutedEventArgs e)
        {
            if (_basket.Count == 0)
            {
                AppDialogs.Show(
                    "المقايسة فارغة؛ أضف بنود حصر أولًا.",
                    "حفظ BOQ", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            var agreementId =
                (BoqSection.AgreementSelector.SelectedItem as ComboBoxItem)
                    ?.Tag is int id ? id : (int?)null;
            if (!agreementId.HasValue)
            {
                AppDialogs.Show(
                    "اختر مشروعًا له اتفاق مقاول ثم الاتفاق.",
                    "حفظ BOQ", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            var drawing =
                (BoqSection.DrawingSelector.SelectedItem as ComboBoxItem)
                    ?.Tag as ControlledRevisionSnapshot;
            var lines = _basket
                .Select(b => new QuantityCalculatorService
                    .EstimateLine
                {
                    Description = b.Description,
                    Unit = b.Unit,
                    Quantity = b.Quantity,
                    UnitPrice = b.UnitPrice,
                    PriceKey = b.PriceKey,
                }).ToList();
            string summary =
                "حفظ " + lines.Count + " بند مقايسة بنود BOQ "
                + "على اتفاق #" + agreementId.Value
                + (drawing is null
                    ? " بلا رسم مضبوط (أثر غير مكتمل معلن)"
                    : " برسم " + drawing.DocumentCode
                      + " إصدار " + drawing.RevisionLabel)
                + "؟\nالبنود بمصدر «حصر CAD»، وبند بلا مفتاح "
                + "دفتر أسعار يُتخطى معلنًا، والموجود بأكواده "
                + "الحتمية لا يتكرر.";
            if (!SafeConfirm.Ask(summary, "تأكيد حفظ BOQ"))
                return;
            try
            {
                using var context = new AppDbContext();
                var result = await SiteChainBoqService
                    .ApplyCadAsync(
                        context, agreementId.Value, lines,
                        PriceBook.GetAll(),
                        BoqActor.FromSession(), drawing);
                BoqSection.Result =
                    "حفظ BOQ على اتفاق #" + agreementId.Value
                    + ": أُضيف " + result.AddedBoqLineIds.Count
                    + " بند"
                    + (result.AddedBoqLineIds.Count == 0
                        ? string.Empty
                        : " (" + string.Join(
                            "، ", result.AddedBoqLineIds) + ")")
                    + "، تُخطي " + result.SkippedCodes.Count
                    + " موجود/مرفوض"
                    + (result.RelabeledBoqLineIds.Count == 0
                        ? string.Empty
                        : "، وصُححت تسمية "
                          + result.RelabeledBoqLineIds.Count
                          + " بند قديم إلى مصدر حصر CAD "
                          + "بلا تغيير رقم")
                    + "."
                    + (result.Issues.Count == 0
                        ? string.Empty
                        : "\n" + string.Join(
                            "\n", result.Issues));
                txtStatus.Text = BoqSection.Result;
            }
            catch (Exception ex)
            {
                BoqSection.Result =
                    "تعذر حفظ BOQ: " + ex.Message;
                txtStatus.Text = BoqSection.Result;
            }
        }
    }
}
