// خطة 4: صفحة المديولات والطرف الموحّد وصحة الكود.
// ربط مباشر بمنطق Services/Plan4 النقي:
//   Modules     -> ModuleCatalogSeed (كتالوج مشتق من مسارات الـShell
//                  الحالية: تعريفات/خريطة وجهات/حدود) داخل
//                  ModuleRegistry (تسجيل/تفعيل لكل مكتب/سلامة)
//   Parties     -> PartyValidation + PartyDuplicateDetection
//                  + PartyMergeGuard (تقييم/خطوات/دمج في الذاكرة)
//   CodeHealth  -> CodeHealthReportBuilder + CodeHealthRatchet
// تفعيل المديولات لكل مكتب محفوظ دائمًا في جدول الإعدادات
// القائم AppMetaEntries بلا Migration جديدة (انظر
// ModulesContent.Persistence.cs) ويُحمَّل عند الفتح وتغيّر
// المكتب، ويُفرض فعليًا على تنقّل الـShell وصلاحياته عبر
// ModuleShellGate داخل ShellRouteRegistry.CanAccess
// (مهمة 34). المضيف يستبدل
// السجلّ عند الحاجة عبر LoadModules (ويعود للبذر
// بـLoadCatalogSeed) ويربط بياناته عبر LoadParties/LoadSources.
// الطرف الموحّد (مهمة 35) يقرأ السجلات السبعة القائمة
// قراءة فقط عبر PartyDirectoryService ويدمج برابط محفوظ
// قابل للفك (ModulesContent.Parties.cs) بلا حذف أو نقل
// تاريخ؛ المعاينات التجريبية الموسومة وصحة الكود في
// الذاكرة فقط ولا تُحفظ في أي مكان.
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAccountingAppNew.Services.Plan4.CodeHealth;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.Parties;

namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class ModulesContent : UserControl
    {
        // الافتتاح على كتالوج البذر المشتق من مسارات الـShell
        // الحالية؛ نسخة جديدة لكل صفحة فلا حالة مشتركة مع أحد.
        private ModuleRegistry _registry = ModuleCatalogSeed.CreateRegistry();
        private bool _isSeedCatalog = true;
        private bool _isSampleModules;
        private Button? _sampleModulesButton;
        private readonly List<UnifiedParty> _parties = new();
        private readonly List<SourceFileDto> _sources = new();

        public ModulesContent()
        {
            InitializeComponent();
            // الحقل يبدأ بمكتب الـShell الحالي لا بالافتراضي
            // الثابت، فلا تعرض الصفحة مكتبًا وبوابة التنقل على آخر
            OfficeIdBox.Text = ModuleShellGate.CurrentOfficeId;
            var persistedNote = LoadPersistedModuleState();
            RefreshModules();
            RefreshParties();
            RefreshSources();
            SetStatus(SeedCatalogStatus() + " " + persistedNote);
        }

        private string SeedCatalogStatus() =>
            $"كتالوج المديولات الحقيقي محمّل من بذر مسارات الـShell: " +
            $"{_registry.Modules.Count} مديول و{ModuleCatalogSeed.RouteMap().Count} وجهة. " +
            "التفعيل/التعطيل لكل مكتب محفوظ دائمًا في جدول الإعدادات القائم، " +
            "ويسري فعليًا على تنقّل الـShell وصلاحياته لهذا المكتب.";

        /// <summary>يعيد الصفحة إلى كتالوج البذر الحقيقي بنسخة جديدة.</summary>
        public void LoadCatalogSeed()
        {
            _registry = ModuleCatalogSeed.CreateRegistry();
            _isSeedCatalog = true;
            _isSampleModules = false;
            if (_sampleModulesButton is not null)
                _sampleModulesButton.Content = "معاينة تجريبية";
            var persistedNote = LoadPersistedModuleState();
            RefreshModules();
            SetStatus(SeedCatalogStatus() + " " + persistedNote);
        }

        // ---------- ربط المضيف (بلا ملفات مشتركة) ----------

        /// <summary>يربط سجلّ مديولات حقيقيًا بناه المضيف.</summary>
        public void LoadModules(ModuleRegistry registry, string? officeId = null)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _isSeedCatalog = false;
            _isSampleModules = false;
            if (_sampleModulesButton is not null)
                _sampleModulesButton.Content = "معاينة تجريبية";
            if (!string.IsNullOrWhiteSpace(officeId))
                OfficeIdBox.Text = officeId.Trim();
            var persistedNote = LoadPersistedModuleState();
            RefreshModules();
            SetStatus("حُمّل سجلّ المديولات من المضيف. " + persistedNote);
        }

        /// <summary>يربط أطرافًا حقيقية حوّلها المضيف من جداوله.</summary>
        public void LoadParties(IReadOnlyList<UnifiedParty> parties)
        {
            _parties.Clear();
            _parties.AddRange(parties ?? throw new ArgumentNullException(nameof(parties)));
            RefreshParties();
            SetStatus($"حُمّل {_parties.Count} طرفًا من المضيف.");
        }

        /// <summary>يربط نصوص ملفات مصدرية جلبها المضيف بنفسه.</summary>
        public void LoadSources(IReadOnlyList<SourceFileDto> sources)
        {
            _sources.Clear();
            _sources.AddRange(sources ?? throw new ArgumentNullException(nameof(sources)));
            RefreshSources();
            SetStatus($"حُمّل {_sources.Count} ملفًا مصدريًا من المضيف.");
        }

        private void SetStatus(string text) => StatusText.Text = text;

        private string OfficeId =>
            string.IsNullOrWhiteSpace(OfficeIdBox.Text)
                ? ModuleShellGate.DefaultOfficeId
                : OfficeIdBox.Text.Trim();

        // ---------- المديولات ----------

        public sealed record ModuleRow(
            string Key, string DisplayName, string Version, string KindText,
            string EnabledText, string DependenciesText,
            int RouteCount, int PermissionCount, int SearchCount);

        private void RefreshModules_Click(object sender, RoutedEventArgs e)
        {
            // تغيّر معرّف المكتب يعني حالة محفوظة أخرى تُحمَّل أولًا.
            if (!_isSampleModules
                && !string.Equals(_persistedOfficeLoadedFor, OfficeId,
                    StringComparison.Ordinal))
                SetStatus(LoadPersistedModuleState());
            RefreshModules();
        }

        private void RefreshModules()
        {
            var office = OfficeId;
            var modules = _registry.Modules;
            ModulesGrid.ItemsSource = modules.Select(m => new ModuleRow(
                m.Key,
                m.DisplayName,
                m.Version,
                m.IsCore ? "أساسي" : "اختياري",
                _registry.IsEnabled(office, m.Key) ? "مفعّل" : "معطّل",
                m.Dependencies.Count == 0
                    ? "—"
                    : string.Join("، ", m.Dependencies),
                m.Routes.Count,
                m.Permissions.Count,
                m.SearchProviders.Count)).ToList();

            var enabled = _registry.GetEnabledModules(office);
            ModulesSummaryText.Text = modules.Count == 0
                ? "لا مديولات في السجلّ الحالي. أعد تحميل كتالوج البذر أو حمّل معاينة تجريبية."
                : (_isSeedCatalog
                      ? "المصدر: كتالوج بذر مشتق من مسارات الـShell الحالية، وحالة المكتب محفوظة دائمًا. "
                      : _isSampleModules
                          ? "المصدر: معاينة تجريبية بالذاكرة فقط لا تُحفظ. "
                          : "المصدر: سجلّ من المضيف، وحالة المكتب محفوظة دائمًا. ") +
                  $"المكتب «{office}»: {enabled.Count} مفعّل من {modules.Count} مديول " +
                  $"({modules.Count(m => m.IsCore)} أساسي لا يُعطَّل). " +
                  $"المعلن للمفعّل فقط: {_registry.GetRoutes(office).Count} مسار، " +
                  $"{_registry.GetPermissions(office).Count} صلاحية، " +
                  $"{_registry.GetSearchProviders(office).Count} مصدر بحث.";
            ShowRegistryIssues();
        }

        private void ShowRegistryIssues()
        {
            var issues = _registry.Validate();
            RegistryIssuesList.ItemsSource = issues.Count == 0
                ? new[] { "السجلّ متماسك: لا تبعية غائبة ولا دورة ولا صلاحية مشروطة غير معرّفة." }
                : issues;
        }

        private void ValidateRegistry_Click(object sender, RoutedEventArgs e)
        {
            ShowRegistryIssues();
            var issues = _registry.Validate();
            SetStatus(issues.Count == 0
                ? "فحص سلامة السجلّ: متماسك."
                : $"فحص سلامة السجلّ: {issues.Count} مشكلة معروضة في القائمة.");
        }

        private void ModulesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ModulesGrid.SelectedItem is not ModuleRow row
                || !_registry.TryGetModule(row.Key, out var module)
                || module is null)
                return;
            var sb = new StringBuilder();
            sb.AppendLine($"{module.DisplayName} ({module.Key}) — إصدار {module.Version}" +
                          (module.IsCore ? " — أساسي مفعّل دائمًا" : "") +
                          $" — الحالة لهذا المكتب: {(_registry.IsEnabled(OfficeId, module.Key) ? "مفعّل" : "معطّل")}");
            sb.AppendLine("يعتمد على: " + (module.Dependencies.Count == 0
                ? "لا شيء"
                : string.Join("، ", module.Dependencies)));
            sb.AppendLine("المسارات:");
            foreach (var route in module.Routes.OrderBy(r => r.Order))
                sb.AppendLine($"  {route.Title} — {route.Key} ← {route.Path}" +
                              (route.RequiredPermissionKey is null
                                  ? ""
                                  : $" (يشترط {route.RequiredPermissionKey})"));
            if (module.Routes.Count == 0) sb.AppendLine("  لا مسارات.");
            sb.AppendLine("الصلاحيات:");
            foreach (var permission in module.Permissions)
                sb.AppendLine($"  {permission.Title} — {permission.Key}");
            if (module.Permissions.Count == 0) sb.AppendLine("  لا صلاحيات.");
            sb.AppendLine("مصادر البحث الشامل:");
            foreach (var provider in module.SearchProviders.OrderBy(s => s.Order))
                sb.AppendLine($"  {provider.Title} — {provider.Key} يفتح {provider.RouteKey}");
            if (module.SearchProviders.Count == 0) sb.AppendLine("  لا مصادر بحث.");
            if (_isSeedCatalog)
                AppendSeedDetails(sb, module.Key);
            ModuleDetailsBox.Text = sb.ToString();
        }

        /// <summary>
        /// ما يحمله البذر ولا يحمله تعريف المديول: حدّ الـnamespace
        /// وخريطة وجهات الـShell (النوع/المجموعة الأصلية/الصلاحية
        /// الإضافية/الظهور في الشريط) لهذا المديول وحده.
        /// </summary>
        private static void AppendSeedDetails(StringBuilder sb, string moduleKey)
        {
            var boundary = ModuleCatalogSeed.Boundaries()
                .FirstOrDefault(b => b.ModuleKey == moduleKey);
            if (boundary is not null)
            {
                sb.AppendLine("حدّ البذر (بادئات namespace المملوكة): " +
                              string.Join("، ", boundary.NamespacePrefixes));
                sb.AppendLine("عقود الواجهات المصدَّرة: " +
                              (boundary.ContractTypeNames.Count == 0
                                  ? "لا عقود مُصدَّرة بعد"
                                  : string.Join("، ", boundary.ContractTypeNames)));
            }
            var seedRoutes = ModuleCatalogSeed.RouteMap()
                .Where(r => r.ModuleKey == moduleKey).ToList();
            sb.AppendLine($"وجهات الـShell في خريطة البذر ({seedRoutes.Count}):");
            foreach (var route in seedRoutes)
                sb.AppendLine(
                    $"  {route.ShellRouteKey} ← {route.ModuleRouteKey} " +
                    $"[{route.Kind}، مجموعة {route.GroupKey}، " +
                    $"صلاحية {route.Permission}" +
                    (route.AdditionalPermission is { } extra
                        ? $" + إضافية {extra}"
                        : "") +
                    (route.ShowInSidebar ? "، في الشريط الجانبي" : "، خارج الشريط") +
                    "]");
            if (seedRoutes.Count == 0) sb.AppendLine("  لا وجهات.");
        }

        private void EnableModule_Click(object sender, RoutedEventArgs e) =>
            SetSelectedModuleEnabled(true);

        private void DisableModule_Click(object sender, RoutedEventArgs e) =>
            SetSelectedModuleEnabled(false);

        private void SetSelectedModuleEnabled(bool enabled)
        {
            if (ModulesGrid.SelectedItem is not ModuleRow row)
            {
                SetStatus("اختر مديولًا من الجدول أولًا.");
                return;
            }
            var result = _registry.SetEnabled(OfficeId, row.Key, enabled);
            if (result.Success)
            {
                SetStatus((enabled
                    ? $"فُعّل «{row.DisplayName}» للمكتب «{OfficeId}» وحده."
                    : $"عُطّل «{row.DisplayName}» للمكتب «{OfficeId}» وحده؛ وجهاته مرفوضة في تنقّل الـShell وبحثه وصلاحياته.") +
                    " " + PersistModuleState());
                RefreshShellSidebar();
            }
            else
            {
                // الرفض لا يغيّر الحالة؛ نعرض السبب كما قرره السجلّ.
                SetStatus("رُفض التغيير وبقيت الحالة كما هي: " +
                          string.Join("؛ ", result.Problems.Select(DescribeEnablementProblem)));
            }
            var selectedKey = row.Key;
            RefreshModules();
            ModulesGrid.SelectedItem = ModulesGrid.Items
                .OfType<ModuleRow>().FirstOrDefault(r => r.Key == selectedKey);
        }

        internal static string DescribeEnablementProblem(
            (ModuleEnablementError Error, string RelatedModuleKey) problem) =>
            ModuleStateStore.DescribeEnablementProblem(problem);

        /// <summary>
        /// إعادة بناء الشريط الجانبي بعد تبديل تفعيل حتى تختفي
        /// وجهات المديول المعطّل (أو تعود) فورًا لا عند إعادة
        /// فتح البرنامج. الشريط يبني مجموعاته في SetCollapsed
        /// من ShellRouteRegistry.CanAccess نفسه، فنعيد تطبيق
        /// حالته الحالية كما هي. غياب الشريط (صفحة مستضافة
        /// خارج Shell) لا يمنع التبديل: الإنفاذ في CanAccess
        /// قائم على أي حال.
        /// </summary>
        private void RefreshShellSidebar()
        {
            if (_isSampleModules) return;
            var window = Window.GetWindow(this);
            if (window is null) return;
            var sidebar = FindDescendant<Shell.ShellSidebar>(window);
            sidebar?.SetCollapsed(sidebar.IsCollapsed);
        }

        private static T? FindDescendant<T>(DependencyObject root)
            where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) return match;
                if (FindDescendant<T>(child) is { } nested) return nested;
            }
            return null;
        }

        // الزر مبدّل: من الكتالوج الحقيقي إلى المعاينة التجريبية
        // وبالعكس، فلا يعلق المستخدم في التجريبي بلا طريق عودة.
        private void LoadSampleModules_Click(object sender, RoutedEventArgs e)
        {
            _sampleModulesButton = sender as Button;
            if (_isSampleModules)
            {
                LoadCatalogSeed();
                return;
            }
            _registry = BuildSampleRegistry();
            _isSeedCatalog = false;
            _isSampleModules = true;
            if (_sampleModulesButton is not null)
                _sampleModulesButton.Content = "كتالوج البذر الحقيقي";
            RefreshModules();
            SetStatus("معاينة تجريبية في الذاكرة فقط: جرّب تعطيل «العملاء» وسيُرفض لوجود معتمِد مفعّل، " +
                      "أو تعطيل «الشل» الأساسي، أو تفعيل «التقارير» لهذا المكتب ثم غيّر معرّف المكتب ولاحظ العزل. " +
                      "زر «كتالوج البذر الحقيقي» يعيد الكتالوج الحقيقي.");
        }

        /// <summary>سجلّ تجريبي موسوم للمعاينة؛ لا يمثل أقسامًا حقيقية.</summary>
        internal static ModuleRegistry BuildSampleRegistry()
        {
            var registry = new ModuleRegistry();
            registry.Register(new ModuleDefinition(
                "shell", "الشل (تجريبي)", isCore: true,
                routes: new[] { new ModuleRoute("shell.home", "home", "الرئيسية") },
                permissions: new[] { new ModulePermission("shell.admin", "إدارة الشل") }));
            registry.Register(new ModuleDefinition(
                "clients", "العملاء (تجريبي)",
                dependencies: new[] { "shell" },
                routes: new[]
                {
                    new ModuleRoute("clients.list", "clients/list", "قائمة العملاء",
                        requiredPermissionKey: "clients.view", order: 10),
                },
                permissions: new[] { new ModulePermission("clients.view", "عرض العملاء") },
                searchProviders: new[]
                {
                    new ModuleSearchProvider("clients.global", "بحث العملاء", "clients.list"),
                }));
            registry.Register(new ModuleDefinition(
                "reports", "التقارير (تجريبي)", enabledByDefault: false,
                dependencies: new[] { "clients" },
                routes: new[] { new ModuleRoute("reports.home", "reports", "التقارير") }));
            return registry;
        }

        // ---------- الطرف الموحّد ----------

        public sealed record PartyRow(
            string Id, string DisplayName, string KindText, string RolesText,
            string PhonesText, string StateText, string SourcesText = "—");

        private PartyRole SelectedRoles()
        {
            var roles = PartyRole.None;
            if (RoleClientCheck.IsChecked == true) roles |= PartyRole.Client;
            if (RoleSupplierCheck.IsChecked == true) roles |= PartyRole.Supplier;
            if (RoleContractorCheck.IsChecked == true) roles |= PartyRole.Contractor;
            if (RoleServiceProviderCheck.IsChecked == true) roles |= PartyRole.ServiceProvider;
            if (RoleEngineerCheck.IsChecked == true) roles |= PartyRole.Engineer;
            if (RolePartnerCheck.IsChecked == true) roles |= PartyRole.Partner;
            if (RoleUnitOwnerCheck.IsChecked == true) roles |= PartyRole.UnitOwner;
            return roles;
        }

        private UnifiedParty PartyFromForm() => new(
            PartyIdBox.Text.Trim(),
            PartyNameBox.Text.Trim(),
            PartyKindCombo.SelectedIndex == 1 ? PartyKind.Company : PartyKind.Individual,
            SelectedRoles())
        {
            Phones = PartyPhonesBox.Text
                .Split(new[] { ',', '،', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim()).Where(p => p.Length > 0).ToArray(),
            NationalId = NullIfBlank(PartyNationalIdBox.Text),
            TaxNumber = NullIfBlank(PartyTaxBox.Text),
            Email = NullIfBlank(PartyEmailBox.Text),
        };

        private static string? NullIfBlank(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private void ValidateParty_Click(object sender, RoutedEventArgs e)
        {
            var party = PartyFromForm();
            var result = PartyValidation.Validate(party);
            PartyResultBox.Text = DescribeValidation(party, result);
            SetStatus(result.IsValid
                ? "الطرف سليم الصيغة."
                : $"الطرف به {result.Errors.Count} خطأ مانع — التفاصيل في صندوق النتيجة.");
        }

        internal static string DescribeValidation(
            UnifiedParty party, PartyValidationResult result)
        {
            var sb = new StringBuilder();
            sb.AppendLine(result.IsValid
                ? $"«{party.DisplayName}» سليم: لا أخطاء مانعة."
                : $"«{party.DisplayName}» غير صالح للحفظ:");
            foreach (var error in result.Errors)
                sb.AppendLine($"  خطأ [{error.Code}]: {error.Message}");
            foreach (var warning in result.Warnings)
                sb.AppendLine($"  تنبيه [{warning.Code}]: {warning.Message}");
            if (result.Warnings.Count == 0)
                sb.AppendLine("  لا تنبيهات.");
            sb.AppendLine("الأدوار: " + (party.Roles == PartyRole.None
                ? "لا دور محدد"
                : string.Join("، ", PartyRoles.Labels(party.Roles))));
            return sb.ToString();
        }

        private void CheckPartyDuplicate_Click(object sender, RoutedEventArgs e)
        {
            var candidate = PartyFromForm();
            var matches = PartyDuplicateDetection.CheckCandidate(candidate, _parties);
            PartyResultBox.Text = matches.Count == 0
                ? "لا تطابق معرّفات مع الأطراف المحمّلة (هاتف/قومي/ضريبي بعد التطبيع، والحشوي لا يُحتسب)."
                : string.Join(Environment.NewLine, matches.Select(DescribeDuplicate));
            SetStatus(matches.Count == 0
                ? "فحص التكرار قبل الإضافة: لا تطابق."
                : $"فحص التكرار: {matches.Count} تطابق — راجع قبل الإضافة.");
        }

        internal static string DescribeDuplicate(PartyDuplicateMatch match)
        {
            var kind = match.Kind switch
            {
                PartyDuplicateKind.Phone => "هاتف",
                PartyDuplicateKind.NationalId => "رقم قومي",
                PartyDuplicateKind.TaxNumber => "رقم ضريبي",
                _ => match.Kind.ToString(),
            };
            var strength = match.Strength == PartyDuplicateStrength.Strong
                ? "قوي (غالبًا سجلان لشخص واحد)"
                : "محتمل (قد يتشاركه أهل أو مكتب)";
            return $"تطابق {kind} {strength}: «{match.FirstPartyId}» و«{match.SecondPartyId}» " +
                   $"على القيمة المقنّعة {match.MaskedValue}.";
        }

        private void AddParty_Click(object sender, RoutedEventArgs e)
        {
            var party = PartyFromForm();
            var result = PartyValidation.Validate(party);
            if (!result.IsValid)
            {
                PartyResultBox.Text = DescribeValidation(party, result);
                SetStatus("لم يُضف الطرف: أصلح الأخطاء المانعة أولًا.");
                return;
            }
            if (_parties.Any(p => string.Equals(p.Id, party.Id, StringComparison.Ordinal)))
            {
                SetStatus($"المعرّف «{party.Id}» موجود أصلًا في القائمة — لم يُضف مكررًا.");
                return;
            }
            var duplicates = PartyDuplicateDetection.CheckCandidate(party, _parties);
            _parties.Add(party);
            RefreshParties();
            PartyResultBox.Text = DescribeValidation(party, result) +
                (duplicates.Count == 0
                    ? "أُضيف للقائمة في الذاكرة بلا تطابق معرّفات."
                    : "أُضيف للقائمة في الذاكرة مع تنبيه تكرار:\n" +
                      string.Join("\n", duplicates.Select(DescribeDuplicate)));
            SetStatus($"أُضيف «{party.DisplayName}» للقائمة في الذاكرة.");
        }

        private void LoadSampleParties_Click(object sender, RoutedEventArgs e)
        {
            // المعاينة التجريبية لا تلمس القاعدة ولا روابطها.
            _partiesFromRecords = false;
            _partyViews = Array.Empty<UnifiedPartyView>();
            _partyLinks = Array.Empty<PartyLink>();
            _parties.Clear();
            _parties.AddRange(BuildSampleParties());
            RefreshParties();
            FindDuplicates();
            SetStatus("معاينة تجريبية في الذاكرة فقط: طرفان يتشاركان هاتفًا بصيغتين مختلفتين، " +
                      "فكشف التكرار يلتقطهما مقنّعًا، وجرّب حارس الدمج عليهما.");
        }

        /// <summary>أطراف تجريبية موسومة؛ أرقامها اصطناعية بالكامل.</summary>
        internal static IReadOnlyList<UnifiedParty> BuildSampleParties() => new[]
        {
            new UnifiedParty("P-1", "مقاول تجريبي", PartyKind.Individual,
                PartyRole.Contractor | PartyRole.UnitOwner)
            {
                Phones = new[] { "01012345678" },
            },
            new UnifiedParty("P-2", "المقاول التجريبي (مكرر)", PartyKind.Individual,
                PartyRole.Client)
            {
                Phones = new[] { "+20 101 234 5678" },
            },
            new UnifiedParty("P-3", "شركة توريد تجريبية", PartyKind.Company,
                PartyRole.Supplier | PartyRole.ServiceProvider)
            {
                Phones = new[] { "01112345678" },
                TaxNumber = "123456789",
            },
        };

        private void FindDuplicates_Click(object sender, RoutedEventArgs e) =>
            FindDuplicates();

        private void FindDuplicates()
        {
            var matches = PartyDuplicateDetection.FindDuplicates(_parties);
            DuplicatesList.ItemsSource = matches.Count == 0
                ? new[] { "لا أزواج تكرار في القائمة (المدموجة الشواهد مستبعدة أصلًا)." }
                : matches.Select(DescribeDuplicate).ToList();
            SetStatus(matches.Count == 0
                ? "كشف التكرار: القائمة نظيفة."
                : $"كشف التكرار: {matches.Count} زوجًا يحتاج مراجعة.");
        }

        private void RefreshParties()
        {
            PartiesGrid.ItemsSource = _parties.Select(p => new PartyRow(
                p.Id,
                p.DisplayName,
                p.Kind == PartyKind.Company ? "شركة/منشأة" : "شخص طبيعي",
                p.Roles == PartyRole.None
                    ? "—"
                    : string.Join("، ", PartyRoles.Labels(p.Roles)),
                p.Phones.Count == 0
                    ? "—"
                    : string.Join("، ", p.Phones.Select(
                        phone => PartyIdentifiers.Mask(
                            PartyIdentifiers.NormalizePhone(phone)))),
                p.IsMerged
                    ? $"شاهد مدموج في {p.MergedIntoId}"
                    : p.IsActive ? "نشط" : "غير نشط",
                SourcesTextOf(p.Id))).ToList();
            var selectable = _parties.ToList();
            SurvivorCombo.ItemsSource = selectable;
            AbsorbedCombo.ItemsSource = selectable;
            if (selectable.Count > 0 && SurvivorCombo.SelectedIndex < 0)
                SurvivorCombo.SelectedIndex = 0;
            if (selectable.Count > 1 && AbsorbedCombo.SelectedIndex < 0)
                AbsorbedCombo.SelectedIndex = 1;
        }

        // ---------- حارس الدمج ----------

        private bool TryReadMergeInputs(
            out UnifiedParty survivor, out UnifiedParty absorbed,
            out PartyFinancialFootprint survivorFootprint,
            out PartyFinancialFootprint absorbedFootprint)
        {
            survivor = null!;
            absorbed = null!;
            survivorFootprint = null!;
            absorbedFootprint = null!;
            if (SurvivorCombo.SelectedItem is not UnifiedParty s
                || AbsorbedCombo.SelectedItem is not UnifiedParty a)
            {
                SetStatus("اختر الناجي والممتص من القائمة أولًا (حمّل أطرافًا أو معاينة تجريبية).");
                return false;
            }
            if (!TryParseCount(SurvivorTxBox.Text, out var sTx)
                || !TryParseCount(SurvivorContractsBox.Text, out var sContracts)
                || !TryParseCount(AbsorbedTxBox.Text, out var aTx)
                || !TryParseCount(AbsorbedContractsBox.Text, out var aContracts)
                || !TryParseMoney(SurvivorBalanceBox.Text, out var sBalance)
                || !TryParseMoney(AbsorbedBalanceBox.Text, out var aBalance))
            {
                SetStatus("بصمات الدمج أرقام صحيحة غير سالبة للحركات والعقود، ومبلغ للرصيد المفتوح.");
                return false;
            }
            survivor = s;
            absorbed = a;
            survivorFootprint = new PartyFinancialFootprint(s.Id, sTx, sContracts, sBalance);
            absorbedFootprint = new PartyFinancialFootprint(a.Id, aTx, aContracts, aBalance);
            return true;
        }

        private static bool TryParseCount(string? text, out int value) =>
            int.TryParse(text?.Trim(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out value) && value >= 0;

        private static bool TryParseMoney(string? text, out decimal value) =>
            decimal.TryParse(text?.Trim(), NumberStyles.Number,
                CultureInfo.InvariantCulture, out value);

        internal static string DescribeBlocker(PartyMergeBlocker blocker) => blocker switch
        {
            PartyMergeBlocker.SameParty => "الطرفان سجل واحد أصلًا",
            PartyMergeBlocker.SurvivorAlreadyMerged => "الناجي نفسه مدموج في طرف آخر",
            PartyMergeBlocker.AbsorbedAlreadyMerged => "الممتص مدموج من قبل — لا يُدمج مرتين",
            PartyMergeBlocker.SurvivorInactive => "الناجي غير نشط؛ الدمج يكون في طرف حي",
            PartyMergeBlocker.BothHaveFinancialMovements =>
                "للطرفين حركات مالية: لا دمج دون خطة معتمدة تقرّ بإعادة توجيه الحركات",
            PartyMergeBlocker.ConflictingNationalId =>
                "رقمان قوميان مختلفان يجب حسم الباقي منهما في خطة",
            PartyMergeBlocker.ConflictingTaxNumber =>
                "رقمان ضريبيان مختلفان يجب حسم الباقي منهما في خطة",
            PartyMergeBlocker.InvalidPlan => "الخطة المقدمة ناقصة أو لا تخص هذين الطرفين",
            _ => blocker.ToString(),
        };

        private string DescribeAssessment(
            UnifiedParty survivor, UnifiedParty absorbed,
            PartyFinancialFootprint survivorFootprint,
            PartyFinancialFootprint absorbedFootprint,
            PartyMergeAssessment assessment)
        {
            var sb = new StringBuilder();
            sb.AppendLine(assessment.Allowed
                ? $"الدمج مسموح: «{absorbed.DisplayName}» يُمتص في «{survivor.DisplayName}»."
                : $"الدمج ممنوع حاليًا: «{absorbed.DisplayName}» في «{survivor.DisplayName}».");
            if (assessment.RequiresPlan)
                sb.AppendLine("يتطلب خطة دمج معتمدة (سبب ومعتمِد وخطوات وإقرار بإعادة التوجيه).");
            foreach (var blocker in assessment.Blockers)
                sb.AppendLine($"  مانع: {DescribeBlocker(blocker)}.");
            foreach (var warning in assessment.Warnings)
                sb.AppendLine($"  تنبيه: {warning}");
            sb.AppendLine("الخطوات الإلزامية:");
            var steps = PartyMergeGuard.BuildRequiredSteps(
                survivor, absorbed, survivorFootprint, absorbedFootprint);
            for (var i = 0; i < steps.Count; i++)
                sb.AppendLine($"  {i + 1}. {steps[i]}");
            return sb.ToString();
        }

        private void EvaluateMerge_Click(object sender, RoutedEventArgs e)
        {
            if (!TryReadMergeInputs(out var survivor, out var absorbed,
                    out var survivorFootprint, out var absorbedFootprint))
                return;
            var assessment = PartyMergeGuard.Evaluate(
                survivor, absorbed, survivorFootprint, absorbedFootprint);
            MergeResultBox.Text = DescribeAssessment(
                survivor, absorbed, survivorFootprint, absorbedFootprint, assessment);
            SetStatus(assessment.Allowed
                ? "حارس الدمج: مسموح بالشروط المعروضة."
                : "حارس الدمج: ممنوع — الموانع معروضة، ولم يتغير شيء.");
        }

        private void ApplyMerge_Click(object sender, RoutedEventArgs e)
        {
            if (!TryReadMergeInputs(out var survivor, out var absorbed,
                    out var survivorFootprint, out var absorbedFootprint))
                return;
            var result = PartyMergeGuard.ApplyMerge(
                survivor, absorbed, survivorFootprint, absorbedFootprint);
            MergeResultBox.Text = DescribeAssessment(
                survivor, absorbed, survivorFootprint, absorbedFootprint, result.Assessment);
            if (!result.Success || result.Survivor is null || result.Tombstone is null)
            {
                SetStatus("لم يُنفَّذ الدمج: الحارس رفض، والقائمة كما هي.");
                return;
            }
            // تنفيذ في الذاكرة فقط: الناجي المحدّث وشاهد الممتص، بلا حذف.
            ReplaceParty(result.Survivor);
            ReplaceParty(result.Tombstone);
            RefreshParties();
            MergeResultBox.Text +=
                $"\nنُفّذ في الذاكرة: «{result.Survivor.DisplayName}» بأدوار " +
                $"{string.Join("، ", PartyRoles.Labels(result.Survivor.Roles))}، " +
                $"و«{result.Tombstone.DisplayName}» شاهد غير نشط يشير إلى {result.Tombstone.MergedIntoId}.";
            SetStatus("نُفّذ الدمج في الذاكرة فقط؛ الحفظ وإعادة توجيه المراجع مسؤولية المضيف وفق الخطوات.");
        }

        private void ReplaceParty(UnifiedParty updated)
        {
            var index = _parties.FindIndex(
                p => string.Equals(p.Id, updated.Id, StringComparison.Ordinal));
            if (index >= 0) _parties[index] = updated;
            else _parties.Add(updated);
        }

        // ---------- صحة الكود ----------

        private void AddSource_Click(object sender, RoutedEventArgs e)
        {
            var path = SourcePathBox.Text.Trim();
            if (path.Length == 0 || SourceTextBox.Text.Length == 0)
            {
                SetStatus("اكتب المسار النسبي ونص الملف المصدري أولًا.");
                return;
            }
            _sources.RemoveAll(s => string.Equals(
                LogicalUnitMeasurer.NormalizePath(s.RelativePath),
                LogicalUnitMeasurer.NormalizePath(path),
                StringComparison.OrdinalIgnoreCase));
            _sources.Add(new SourceFileDto(path, SourceTextBox.Text));
            RefreshSources();
            SetStatus($"أُضيف «{path}» لقائمة التحليل في الذاكرة.");
        }

        private void ClearSources_Click(object sender, RoutedEventArgs e)
        {
            _sources.Clear();
            RefreshSources();
            SetStatus("مُسحت ملفات التحليل من الذاكرة.");
        }

        private void LoadSampleSources_Click(object sender, RoutedEventArgs e)
        {
            _sources.Clear();
            _sources.AddRange(BuildSampleSources());
            RefreshSources();
            SetStatus("معاينة تجريبية في الذاكرة فقط: ملفان منطقيان واعتماد دائري مقصود بين مديولين، " +
                      "اضغط «تحليل صحة الكود» لرؤية التقرير ومخالفة الراتشت.");
        }

        /// <summary>نصوص مصدرية تجريبية موسومة بدورة اعتماد مقصودة.</summary>
        internal static IReadOnlyList<SourceFileDto> BuildSampleSources() => new[]
        {
            new SourceFileDto("Alpha/AlphaService.cs",
                "namespace Sample.Alpha\n{\n" +
                "    // خدمة تجريبية تعتمد على بيتا\n" +
                "    public sealed class AlphaService\n    {\n" +
                "        public BetaService Create() => new BetaService();\n" +
                "    }\n}\n"),
            new SourceFileDto("Alpha/AlphaService.01Extra.cs",
                "namespace Sample.Alpha\n{\n" +
                "    public sealed partial class AlphaService\n    {\n" +
                "        public int Extra() => 1;\n" +
                "    }\n}\n"),
            new SourceFileDto("Beta/BetaService.cs",
                "namespace Sample.Beta\n{\n" +
                "    public sealed class BetaService\n    {\n" +
                "        public AlphaService Back() => new AlphaService();\n" +
                "    }\n}\n"),
        };

        private void RefreshSources()
        {
            SourcesList.ItemsSource = _sources.Count == 0
                ? new[] { "لا ملفات بعد." }
                : _sources.Select(s =>
                    $"{s.RelativePath} — {LogicalUnitMeasurer.CountLines(s.Text).NetCode} سطر صافي")
                    .ToList();
        }

        private void AnalyzeCodeHealth_Click(object sender, RoutedEventArgs e)
        {
            if (_sources.Count == 0)
            {
                SetStatus("أضف ملفًا مصدريًا أو حمّل المعاينة التجريبية أولًا.");
                return;
            }
            if (!TryParseCeiling(CeilingTotalBox.Text, out var total)
                || !TryParseCeiling(CeilingFileBox.Text, out var file)
                || !TryParseCeiling(CeilingClassBox.Text, out var klass))
            {
                SetStatus("سقوف الراتشت أرقام صحيحة موجبة أو فارغة لبلا سقف.");
                return;
            }
            var baseline = new RatchetBaselineDto
            {
                TotalNetCodeLines = total,
                MaxLogicalFileNetCodeLines = file,
                MaxLogicalClassNetCodeLines = klass,
            };
            var report = CodeHealthReportBuilder.Build(_sources);
            var ratchet = CodeHealthRatchet.Evaluate(report, baseline);
            var suggested = CodeHealthRatchet.SuggestTightenedBaseline(report, baseline);

            CodeHealthSummaryText.Text =
                $"{report.FileCount} ملف في {report.LogicalFiles.Count} ملف منطقي و" +
                $"{report.LogicalClasses.Count} كلاس منطقي — صافي أسطر الكود {report.Lines.NetCode} " +
                $"من إجمالي {report.Lines.Gross}. دورات الاعتماد: {report.Cycles.Count}. " +
                (ratchet.Passed
                    ? "الراتشت: ناجح بلا مخالفات."
                    : $"الراتشت: {ratchet.Violations.Count} مخالفة.");
            CodeHealthReportBox.Text =
                CodeHealthReportBuilder.RenderText(report, baseline);
            var lines = new List<string>();
            lines.AddRange(ratchet.Violations.Select(v => $"مخالفة: {v.Message}"));
            lines.AddRange(ratchet.TighteningOpportunities.Select(o => $"فرصة تضييق: {o}"));
            lines.Add(
                "خط أساس مقترح لا يرتفع أبدًا: " +
                $"إجمالي {FormatCeiling(suggested.TotalNetCodeLines)}، " +
                $"أكبر ملف {FormatCeiling(suggested.MaxLogicalFileNetCodeLines)}، " +
                $"أكبر كلاس {FormatCeiling(suggested.MaxLogicalClassNetCodeLines)}.");
            RatchetList.ItemsSource = lines;
            SetStatus(ratchet.Passed
                ? "تحليل صحة الكود اكتمل والراتشت ناجح."
                : "تحليل صحة الكود اكتمل مع مخالفات راتشت معروضة.");
        }

        private static bool TryParseCeiling(string? text, out int ceiling)
        {
            ceiling = int.MaxValue;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (!int.TryParse(text.Trim(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var value) || value <= 0)
                return false;
            ceiling = value;
            return true;
        }

        private static string FormatCeiling(int ceiling) =>
            ceiling == int.MaxValue ? "بلا سقف" : ceiling.ToString(CultureInfo.InvariantCulture);
    }
}
