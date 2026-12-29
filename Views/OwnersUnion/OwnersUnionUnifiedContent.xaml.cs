using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Views.Plan4;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.OwnersUnion
{
    /// <summary>
    /// شاشة اتحاد الملاك الموحدة (نقطة 11): مدخل مرئي واحد
    /// بمنتقي اتحادات مشترك أعلى الشاشة يغذّي الطبقتين معًا
    /// — تبويب «التشغيل والمال» (المحتوى القائم على جداول
    /// الاتحاد القائمة، المال مصدره الوحيد) وتبويب
    /// «الصناديق والحوكمة» (محتوى Plan4: صناديق تصنيف فوق
    /// الرصيد القائم وحوكمة محفوظة، قراءة للمال عبر المحوّل
    /// لا دفتر ثانٍ). بلا دمج جداول ولا نقل مال. المسار
    /// الثاني القديم (plan4-owners-union) رابط عميق مخفي
    /// يفتح هذه الشاشة على تبويب الحوكمة. آخر اتحاد مختار
    /// يُحفظ لكل مستخدم، وعضو المجلس مقفل على اتحاده
    /// المرتبط بلا منتقي فعّال، وتبويب الحوكمة يختفي إن
    /// عُطّل مديول خطة 4 لمكتب الـShell الحالي. فشل تحميل
    /// طبقة يظهر سببه فيها وتبقى الأخرى معروضة (سلوك
    /// الشاشتين القائم نفسه).
    /// </summary>
    public partial class OwnersUnionUnifiedContent : UserControl
    {
        private readonly OwnersUnionContent _operations;
        private readonly OwnersUnionSectionContent _governance;
        private readonly int? _requestedAssociationId;
        private bool _syncingCombo;
        private bool _refreshing;
        private int? _pendingAssociationId;
        private bool _hasPending;

        public OwnersUnionUnifiedContent(
            bool openGovernanceTab = false,
            int? associationId = null,
            OwnersUnionContent? existingOperations = null,
            OwnersUnionSectionContent? existingGovernance = null)
        {
            InitializeComponent();
            _requestedAssociationId = associationId;
            _operations = existingOperations
                ?? new OwnersUnionContent();
            _governance = existingGovernance
                ?? new OwnersUnionSectionContent();
            _operations.PreselectAssociationId = associationId;
            _governance.RequestedAssociationId = associationId;
            _operations.SetSharedSelectorMode(true);
            _operations.AssociationsChanged +=
                async (_, _) => await RefreshAsync(
                    _operations.SelectedAssociationId);
            OperationsHost.Content = SectionReportToolbar.Wrap(
                _operations, SectionReportCatalog.OwnersOperationsKey,
                () => SelectedAssociationName);
            GovernanceHost.Content = SectionReportToolbar.Wrap(
                _governance, SectionReportCatalog.OwnersGovernanceKey,
                () => SelectedAssociationName);

            bool governanceEnabled = ModuleShellGate
                .IsRouteEnabledForCurrentOffice(
                    SectionReportCatalog.OwnersGovernanceKey);
            GovernanceTab.Visibility = governanceEnabled
                ? Visibility.Visible
                : Visibility.Collapsed;
            UnifiedTabs.SelectedItem =
                openGovernanceTab && governanceEnabled
                    ? GovernanceTab
                    : OperationsTab;

            if (OwnersBoardAccess.IsBoardMember)
            {
                SharedAssociationCombo.IsEnabled = false;
                CreateEditAssociationButton.IsEnabled = false;
                UnifiedStatusText.Text =
                    "أنت تعرض اتحادك المرتبط فقط — المنتقي " +
                    "مقفل على اتحادك، والعرض قراءة فقط. " +
                    UnifiedStatusText.Text;
            }

            Loaded += async (_, _) =>
                await RefreshAsync(_requestedAssociationId);
        }

        /// <summary>الاتحاد المختار في المنتقي المشترك.</summary>
        public int? SelectedAssociationId =>
            SharedAssociationCombo.SelectedValue as int?;

        public string? SelectedAssociationName =>
            (SharedAssociationCombo.SelectedItem
                as OwnersAssociation)?.Name
            ?? _operations.SelectedAssociationName
            ?? _governance.CurrentAssociationName;

        /// <summary>فتح تبويب الحوكمة (رابط عميق قديم).</summary>
        public void ShowGovernanceTab()
        {
            if (GovernanceTab.Visibility == Visibility.Visible)
                UnifiedTabs.SelectedItem = GovernanceTab;
        }

        public void ShowOperationsTab() =>
            UnifiedTabs.SelectedItem = OperationsTab;

        public void DisposeContent() => _operations.DisposeContent();

        /// <summary>
        /// إعادة تحميل المنتقي والطبقتين معًا لاتحاد مطلوب
        /// (أو آخر اختيار محفوظ/الأول نشطًا بلا طلب).
        /// </summary>
        public async Task RefreshAsync(
            int? requestedAssociationId = null)
        {
            if (_refreshing)
            {
                _pendingAssociationId = requestedAssociationId;
                _hasPending = true;
                return;
            }
            _refreshing = true;
            try
            {
                int? chosen = await LoadSelectorAsync(
                    requestedAssociationId);
                await RefreshLayersAsync(chosen);
            }
            finally
            {
                _refreshing = false;
                if (_hasPending)
                {
                    _hasPending = false;
                    await RefreshAsync(_pendingAssociationId);
                }
            }
        }

        private async Task<int?> LoadSelectorAsync(
            int? requestedAssociationId)
        {
            try
            {
                using var context =
                    AppDbContextFactory.Default.CreateDbContext();
                var service = new OwnersUnionService(context);
                var associations =
                    await service.ListAssociationsAsync();
                int? chosen = OwnersUnionSelectionLogic.Resolve(
                    associations.Select(a => a.Id).ToList(),
                    requestedAssociationId
                        ?? _requestedAssociationId,
                    OwnersUnionLastSelectionStore.Load(
                        CurrentUser.LoggedInUser?.Username),
                    OwnersBoardAccess.LinkedExistingAssociationId);
                _syncingCombo = true;
                try
                {
                    SharedAssociationCombo.ItemsSource = associations;
                    SharedAssociationCombo.SelectedValue = chosen;
                }
                finally
                {
                    _syncingCombo = false;
                }
                if (associations.Count == 0)
                {
                    UnifiedStatusText.Text =
                        "لا اتحاد ملاك مسجل بعد — أنشئ أول اتحاد " +
                        "من تبويب «التشغيل والمال» بزر «حفظ " +
                        "الاتحاد»، فيظهر فورًا في المنتقي " +
                        "والتبويبين معًا بمرآة حوكمة.";
                    UnifiedTabs.SelectedItem = OperationsTab;
                }
                return chosen;
            }
            catch (Exception ex)
            {
                // فشل قائمة المنتقي لا يخفي الطبقتين: كلٌّ
                // تحمّل بنفسها وتظهر سبب فشلها إن فشلت.
                UnifiedStatusText.Text =
                    "تعذر تحميل قائمة الاتحادات: " + ex.Message;
                return requestedAssociationId
                    ?? _requestedAssociationId;
            }
        }

        private async Task RefreshLayersAsync(int? associationId)
        {
            // الطبقتان معًا لنفس الاتحاد؛ كلٌّ تعالج فشلها
            // وتعرض سببه داخلها فلا تسقط الأخرى معها.
            await _operations.RefreshAsync(associationId);
            await _governance.RefreshForAssociationAsync(
                associationId);
        }

        private void SharedAssociationCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_syncingCombo) return;
            if (SelectedAssociationId is not int id) return;
            OwnersUnionLastSelectionStore.Save(
                CurrentUser.LoggedInUser?.Username, id);
            SafeWindowOps.Observe(
                RefreshLayersAsync(id),
                nameof(SharedAssociationCombo_SelectionChanged));
        }

        private void CreateEditAssociation_Click(
            object sender, RoutedEventArgs e)
        {
            ShowOperationsTab();
            // تبديل التبويب وحده لا يري أول مستخدم أين
            // يُنشأ الاتحاد؛ التركيز على حقل الاسم نفسه.
            Dispatcher.BeginInvoke(
                new Action(_operations.FocusAssociationForm));
        }
    }
}
