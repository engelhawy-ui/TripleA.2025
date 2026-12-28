// خطة 4 — مهمة 35: ربط تبويب الطرف الموحّد بالسجلات
// القائمة فعليًا. «تحميل من السجلات القائمة» يقرأ جداول
// الأطراف السبعة قراءة فقط (PartyDirectoryService) فيعرض
// كل سجل طرفًا موحّدًا بمصادره وأدواره، وكشف التكرار
// يعمل على العرض المجمّع، و«دمج برابط محفوظ» يمرّ بحارس
// الدمج ببصمات حقيقية ثم يحفظ رابط عرض فقط في
// AppMetaEntries — لا حذف ولا تعديل ولا نقل تاريخ، وفكّ
// الرابط بمفتاح الممتص يعيد العرض السابق. المعاينة
// التجريبية والإضافة اليدوية تبقيان في الذاكرة كما هما
// ولا تلمسان القاعدة.
using System.Text;
using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Parties;

namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class ModulesContent
    {
        // عرض الدليل الأخير المحمّل من السجلات القائمة؛
        // فارغ قبل أول تحميل أو بعد معاينة تجريبية/يدوية.
        private IReadOnlyList<UnifiedPartyView> _partyViews =
            Array.Empty<UnifiedPartyView>();
        private IReadOnlyList<PartyLink> _partyLinks =
            Array.Empty<PartyLink>();
        private bool _partiesFromRecords;

        private string SourcesTextOf(string partyId) =>
            _partyViews.FirstOrDefault(v => v.RootKey == partyId)
                ?.SourcesText ?? "—";

        private void LoadRealParties_Click(object sender, RoutedEventArgs e) =>
            LoadRealParties();

        /// <summary>
        /// تحميل الدليل الموحّد من قاعدة البرنامج قراءة فقط
        /// وعرضه مع مشاكل الروابط وأزواج التكرار. الفشل
        /// يُعلن في الحالة ولا يُعرض بديل تجريبي مكانه.
        /// </summary>
        private void LoadRealParties()
        {
            try
            {
                PartyDirectoryLoadResult result;
                using (var db = AppDbContextFactory.Default.CreateDbContext())
                    result = PartyDirectoryService.Load(db);
                ApplyDirectory(result);
                var sourceCount = _partyViews.Sum(v => v.Sources.Count);
                SetStatus(
                    $"حُمّل الدليل الموحّد من السجلات القائمة: "
                    + $"{_partyViews.Count} طرفًا من {sourceCount} سجل مصدر "
                    + $"و{_partyLinks.Count} رابط دمج محفوظ، قراءة فقط "
                    + "بلا أي تعديل على الجداول الأصلية.");
            }
            catch (Exception ex)
            {
                SetStatus("تعذر تحميل الدليل الموحّد من السجلات القائمة ("
                    + ex.GetType().Name
                    + ")؛ القائمة المعروضة كما هي ولم يتغير شيء.");
            }
        }

        private void ApplyDirectory(PartyDirectoryLoadResult result)
        {
            _partyViews = result.Directory.Views;
            _partyLinks = result.Links;
            _partiesFromRecords = true;
            _parties.Clear();
            _parties.AddRange(_partyViews.Select(v => v.Party));
            RefreshParties();
            FindDuplicates();

            var sb = new StringBuilder();
            sb.AppendLine(
                $"الدليل الموحّد: {_partyViews.Count} طرفًا بأدوار "
                + "من السجلات السبعة (عميل/مورد/مقاول/مقدم خدمة/"
                + "مهندس/شريك/مالك وحدة)، ومصادر كل طرف ظاهرة في "
                + "الجدول فلا تاريخ يختفي.");
            foreach (var problem in result.Directory.Problems)
                sb.AppendLine("مشكلة: " + problem);
            if (_partyLinks.Count > 0)
            {
                sb.AppendLine("روابط الدمج المحفوظة (فكّها بمفتاح الممتص):");
                foreach (var link in _partyLinks)
                    sb.AppendLine(
                        $"  {link.AbsorbedKey} ← {link.SurvivorKey}"
                        + $" — {link.Reason} (اعتمد {link.ApprovedBy})");
            }
            PartyResultBox.Text = sb.ToString();
        }

        /// <summary>
        /// دمج الناجي والممتص المختارين برابط محفوظ بعد
        /// حارس الدمج وببصمتيهما الحقيقيتين من جداولهما؛
        /// السبب والمعتمِد من خانتيهما وإلزاميان عمليًا
        /// متى كان للطرفين حركات مالية معًا.
        /// </summary>
        private void LinkMerge_Click(object sender, RoutedEventArgs e)
        {
            if (!_partiesFromRecords
                || SurvivorCombo.SelectedItem is not UnifiedParty survivorParty
                || AbsorbedCombo.SelectedItem is not UnifiedParty absorbedParty)
            {
                SetStatus("حمّل «من السجلات القائمة» أولًا واختر الناجي "
                    + "والممتص؛ الدمج بالرابط لا يعمل على معاينة تجريبية.");
                return;
            }
            var survivor = _partyViews.FirstOrDefault(
                v => v.RootKey == survivorParty.Id);
            var absorbed = _partyViews.FirstOrDefault(
                v => v.RootKey == absorbedParty.Id);
            if (survivor is null || absorbed is null)
            {
                SetStatus("الطرف المختار غير موجود في الدليل المحمّل؛ "
                    + "أعد التحميل من السجلات القائمة.");
                return;
            }

            try
            {
                PartyLinkMergeResult result;
                using (var db = AppDbContextFactory.Default.CreateDbContext())
                    result = PartyDirectoryService.TryLinkMerge(
                        db, survivor, absorbed,
                        MergeReasonBox.Text, MergeApproverBox.Text);
                MergeResultBox.Text = DescribeAssessment(
                    survivor.Party, absorbed.Party,
                    survivor.Footprint, absorbed.Footprint,
                    result.Assessment)
                    + Environment.NewLine + result.Message;
                SetStatus(result.Message);
                if (result.Saved)
                    LoadRealParties();
            }
            catch (Exception ex)
            {
                SetStatus("تعذر حفظ رابط الدمج (" + ex.GetType().Name
                    + ")؛ لم يتغير أي سجل مصدر.");
            }
        }

        /// <summary>فكّ رابط دمج بمفتاح الممتص وإعادة تحميل الدليل.</summary>
        private void UnlinkParty_Click(object sender, RoutedEventArgs e)
        {
            var key = UnlinkKeyBox.Text.Trim();
            if (key.Length == 0)
            {
                SetStatus("اكتب مفتاح السجل الممتص (مثل client:12) "
                    + "كما يظهر في قائمة الروابط المحفوظة.");
                return;
            }
            try
            {
                bool removed;
                using (var db = AppDbContextFactory.Default.CreateDbContext())
                    removed = PartyDirectoryService.Unlink(db, key);
                SetStatus(removed
                    ? $"فُكّ رابط «{key}»؛ عاد عرضه طرفًا مستقلًا "
                      + "كما كان قبل الدمج، وتاريخه لم يتغير أصلًا."
                    : $"لا رابط محفوظ للممتص «{key}»؛ لم يتغير شيء.");
                if (removed)
                    LoadRealParties();
            }
            catch (Exception ex)
            {
                SetStatus("تعذر فكّ الرابط (" + ex.GetType().Name
                    + ")؛ لم يتغير أي سجل مصدر.");
            }
        }
    }
}
