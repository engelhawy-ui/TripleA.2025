using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Foundations;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// واجهة الشركات: قائمة الشركات المسجلة وحالتها، إنشاء
    /// شركة جديدة مهيأة القاعدة بمدير أول خاص بها، تبديل
    /// يسري بعد إعادة التشغيل، شعار لكل شركة في مجلدها،
    /// وحذف من السجل وحده دون مس ملفات. المكتب الحالي
    /// يُسجَّل شركةً أولى بمساراته القائمة عند فتح الصفحة إن
    /// لم يكن مسجلًا. كل إجراء بصلاحية إدارة الإعدادات.
    /// </summary>
    public partial class CompaniesPage : Page
    {
        private readonly CompanyWorkspaceService _workspace;
        private bool _busy;

        public CompaniesPage()
            : this(CompanyWorkspaceService.CreateLive())
        {
        }

        internal CompaniesPage(CompanyWorkspaceService workspace)
        {
            _workspace = workspace
                ?? throw new ArgumentNullException(nameof(workspace));
            InitializeComponent();
            Loaded += CompaniesPage_Loaded;
        }

        public sealed class CompanyRow
        {
            public CompanyProfile Profile { get; init; } = new();
            public string Name => Profile.Name;
            public string StateText { get; init; } = string.Empty;
            public string DatabaseFolderPath =>
                Profile.DatabaseFolderPath;
            public string LastUsedText => Profile.LastUsedAtUtc.HasValue
                ? ArabicDate.FormatWithTime(
                    Profile.LastUsedAtUtc.Value.ToLocalTime())
                : "لم تُستخدم بعد";
            public string SyncAccountText =>
                string.IsNullOrWhiteSpace(Profile.BoundSyncAccountId)
                    ? "غير مربوطة بعد"
                    : Profile.BoundSyncAccountId!;
        }

        private CompanyProfile? SelectedCompany =>
            (CompaniesDataGrid.SelectedItem as CompanyRow)?.Profile;

        private void CompaniesPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (!AppProfile.IsTrial)
            {
                CompaniesDataGrid.ItemsSource = Array.Empty<CompanyRow>();
                SwitchCompanyButton.IsEnabled = false;
                SelectLogoButton.IsEnabled = false;
                RemoveCompanyButton.IsEnabled = false;
                BrowseFolderButton.IsEnabled = false;
                CreateCompanyButton.IsEnabled = false;
                SetStatus(
                    "الإنتاج على PostgreSQL في سيرفر مُدار: " +
                    "لكل عميل قاعدته المستقلة، وتجهيز عميل أو " +
                    "شركة جديدة يتم إداريًا على السيرفر لا بإنشاء " +
                    "ملف SQLite محلي من هذا الجهاز.");
                LoadFoundationSettings();
                return;
            }
            try
            {
                CompanyRegistrationResult result =
                    _workspace.EnsureCurrentOfficeRegistered();
                RefreshCompanies(result.Profile.Name);
                SetStatus(result.Created
                    ? "سُجّل المكتب الحالي شركةً أولى («"
                      + result.Profile.Name
                      + "») بمساراته القائمة دون نقل أي ملف."
                    : "الشركة الحالية: «" + result.Profile.Name + "».");
            }
            catch (Exception ex)
            {
                // سجل تالف/منقسم: فشل مغلق ظاهر، لا قائمة فارغة
                // توحي بأن الشركات ضاعت ولا إنشاء فوق السجل
                CompaniesDataGrid.ItemsSource = Array.Empty<CompanyRow>();
                SetStatus(ArabicError.Format("فتح واجهة الشركات", ex));
                AppDialogs.Show(
                    ArabicError.Format("فتح واجهة الشركات", ex),
                    "الشركات", MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void RefreshCompanies(string? selectName = null)
        {
            string? currentName = _workspace.Registry.CurrentCompanyName;
            List<CompanyRow> rows = _workspace.Registry.List()
                .Select(profile => new CompanyRow
                {
                    Profile = profile,
                    StateText = string.Equals(profile.Name, currentName,
                            StringComparison.OrdinalIgnoreCase)
                        ? "الحالية"
                        : "مسجلة",
                })
                .ToList();
            CompaniesDataGrid.ItemsSource = rows;
            CompanyRow? selected = rows.FirstOrDefault(r =>
                    string.Equals(r.Name, selectName,
                        StringComparison.OrdinalIgnoreCase))
                ?? rows.FirstOrDefault(r => string.Equals(
                    r.Name, currentName,
                    StringComparison.OrdinalIgnoreCase))
                ?? rows.FirstOrDefault();
            CompaniesDataGrid.SelectedItem = selected;
            UpdateSelectedDetails();
            LoadFoundationSettings();
        }

        /// <summary>
        /// أسس الشركة الحالية (مهمة 40) من محلّل الأسس
        /// نفسه الذي يغذي الرئيسية/التقارير: ملحوظة مصدر
        /// الهوية كما هي (حالية مسجلة/يتيمة/إعدادات)،
        /// وحقول العرض/المهنية من الإعدادات الحية المحفوظة.
        /// </summary>
        private void LoadFoundationSettings()
        {
            try
            {
                FoundationResolution resolution =
                    CurrentFoundationService.Current();
                FoundationNoteTextBlock.Text = resolution.NoteAr
                    + " الشركة في الأسس: «"
                    + resolution.Context.Company.Name + "» ("
                    + resolution.Context.Company.Id + ")؛ العملة "
                    + resolution.Context.Settings.Currency
                    + "، اللغة "
                    + resolution.Context.Settings.Locale
                    + "، الخانات "
                    + resolution.Context.Settings.DecimalPlaces
                    + (resolution.Context.Professional == null
                        ? "؛ لا هوية مهنية محفوظة بعد."
                        : "؛ المهني: "
                          + resolution.Context.Professional
                              .SignatureLine + ".");
            }
            catch (Exception ex)
            {
                FoundationNoteTextBlock.Text =
                    "تعذرت قراءة أسس الشركة الحالية: "
                    + ex.Message;
            }
            AppSettings settings = SettingsManager.CurrentSettings;
            FoundationCurrencyTextBox.Text =
                settings.FoundationCurrency ?? string.Empty;
            FoundationLocaleTextBox.Text =
                settings.FoundationLocale ?? string.Empty;
            FoundationDecimalPlacesTextBox.Text =
                settings.FoundationDecimalPlaces.ToString(
                    System.Globalization.CultureInfo
                        .InvariantCulture);
            FoundationDateFormatTextBox.Text =
                settings.FoundationDateFormat ?? string.Empty;
            ProfessionalNameTextBox.Text =
                settings.ProfessionalName ?? string.Empty;
            ProfessionalTitleTextBox.Text =
                settings.ProfessionalTitle ?? string.Empty;
            ProfessionalRegistrationRefTextBox.Text =
                settings.ProfessionalRegistrationRef
                ?? string.Empty;
        }

        /// <summary>
        /// حفظ أسس الشركة الحالية فعليًا: تحقق بعقد
        /// SettingsContext نفسه قبل الكتابة، وحفظ عبر
        /// SettingsManager.TrySaveSettings، وتراجع كامل
        /// لقيم الذاكرة عند فشل الحفظ فلا يظهر غير محفوظ
        /// كأنه محفوظ. لقطة الشركة في السجل تلتقطها عند
        /// التبديل لغيرها (CaptureInto).
        /// </summary>
        private void SaveFoundationButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (_busy || !RequireManageSettings())
                return;
            if (!int.TryParse(
                    FoundationDecimalPlacesTextBox.Text.Trim(),
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo
                        .InvariantCulture,
                    out int decimalPlaces))
            {
                AppDialogs.Show(
                    "الخانات العشرية رقم صحيح بين صفر و4.",
                    "أسس الشركة الحالية", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            SettingsContext validated;
            try
            {
                validated = new SettingsContext(
                    FoundationCurrencyTextBox.Text.Trim(),
                    FoundationLocaleTextBox.Text.Trim(),
                    decimalPlaces,
                    FoundationDateFormatTextBox.Text.Trim());
            }
            catch (ArgumentException ex)
            {
                AppDialogs.Show(ex.Message,
                    "أسس الشركة الحالية", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            AppSettings settings = SettingsManager.CurrentSettings;
            string oldCurrency = settings.FoundationCurrency;
            string oldLocale = settings.FoundationLocale;
            int oldPlaces = settings.FoundationDecimalPlaces;
            string oldFormat = settings.FoundationDateFormat;
            string oldName = settings.ProfessionalName;
            string oldTitle = settings.ProfessionalTitle;
            string oldRef = settings.ProfessionalRegistrationRef;
            settings.FoundationCurrency = validated.Currency;
            settings.FoundationLocale = validated.Locale;
            settings.FoundationDecimalPlaces =
                validated.DecimalPlaces;
            settings.FoundationDateFormat = validated.DateFormat;
            settings.ProfessionalName =
                ProfessionalNameTextBox.Text.Trim();
            settings.ProfessionalTitle =
                ProfessionalTitleTextBox.Text.Trim();
            settings.ProfessionalRegistrationRef =
                ProfessionalRegistrationRefTextBox.Text.Trim();
            if (!SettingsManager.TrySaveSettings(
                    out string? error))
            {
                settings.FoundationCurrency = oldCurrency;
                settings.FoundationLocale = oldLocale;
                settings.FoundationDecimalPlaces = oldPlaces;
                settings.FoundationDateFormat = oldFormat;
                settings.ProfessionalName = oldName;
                settings.ProfessionalTitle = oldTitle;
                settings.ProfessionalRegistrationRef = oldRef;
                AppDialogs.Show(
                    "تعذر حفظ أسس الشركة الحالية"
                    + (string.IsNullOrWhiteSpace(error)
                        ? string.Empty : ":\n" + error)
                    + "\nلم تتغير الأسس المعتمدة.",
                    "أسس الشركة الحالية", MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }
            LoadFoundationSettings();
            SetStatus(
                "حُفظت أسس الشركة الحالية فعليًا (عملة "
                + validated.Currency + "، لغة "
                + validated.Locale + ")؛ تُلتقط في لقطة هذه "
                + "الشركة عند التبديل لغيرها وتعود عند الرجوع.");
        }

        private void CompaniesDataGrid_SelectionChanged(
            object sender, SelectionChangedEventArgs e) =>
            UpdateSelectedDetails();

        private void UpdateSelectedDetails()
        {
            CompanyProfile? company = SelectedCompany;
            if (company == null)
            {
                SelectedCompanyDetailsTextBlock.Text =
                    "لا شركة محددة.";
                return;
            }
            SelectedCompanyDetailsTextBlock.Text =
                "اسم المكتب: " + company.EffectiveOfficeName
                + "\nقاعدة البيانات: " + company.DatabasePath
                + "\nمجلد النسخ: " + company.EffectiveBackupFolderPath
                + "\nملفات العملاء: "
                + company.EffectiveClientFilesFolderPath
                + "\nالعقود: " + company.EffectiveContractsFolderPath
                + "\nالشعار: " + (string.IsNullOrWhiteSpace(company.LogoPath)
                    ? "بلا شعار" : company.LogoPath)
                + "\nمجلد المزامنة المحلي: " + company.SyncFolderPath
                + "\nمجلد Drive: " + company.RemoteFolderName
                + "\nحساب المزامنة: "
                + (string.IsNullOrWhiteSpace(company.BoundSyncAccountId)
                    ? "غير مربوط بعد — يُربط عند أول اتصال صريح من صفحة النسخ الاحتياطي"
                    : company.BoundSyncAccountId);
        }

        private bool RequireManageSettings() =>
            PermissionService.RequireManageSettingsOrWarn(
                Window.GetWindow(this));

        private void SetBusy(bool busy, string? status = null)
        {
            _busy = busy;
            SwitchCompanyButton.IsEnabled = !busy;
            SelectLogoButton.IsEnabled = !busy;
            RemoveCompanyButton.IsEnabled = !busy;
            CreateCompanyButton.IsEnabled = !busy;
            SaveFoundationButton.IsEnabled = !busy;
            BrowseFolderButton.IsEnabled = !busy;
            if (status != null)
                SetStatus(status);
        }

        private void SetStatus(string status) =>
            StatusTextBlock.Text = status;

        private void BrowseFolderButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (_busy || !RequireManageSettings())
                return;
            var dialog = new OpenFolderDialog
            {
                Title = "اختر مجلد بيانات الشركة الجديدة",
                InitialDirectory = AppProfile.InitialDirectory,
            };
            if (dialog.ShowDialog() == true)
                NewCompanyFolderTextBox.Text = dialog.FolderName;
        }

        private async void CreateCompanyButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (_busy || !RequireManageSettings())
                return;
            string name = NewCompanyNameTextBox.Text.Trim();
            string folder = NewCompanyFolderTextBox.Text.Trim();
            string adminUsername = AdminUsernameTextBox.Text.Trim();
            string adminPassword = AdminPasswordBox.Password;
            if (name.Length == 0 || folder.Length == 0)
            {
                AppDialogs.Show(
                    "أدخل اسم الشركة ومجلد بياناتها أولًا.",
                    "شركة جديدة", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            SetBusy(true, "جارٍ تهيئة قاعدة الشركة «" + name
                + "» ومجلداتها…");
            try
            {
                CompanyProfile created = await Task.Run(() =>
                    _workspace.CreateCompany(
                        name, folder,
                        adminUsername.Length == 0 ? null : adminUsername,
                        adminPassword.Length == 0 ? null : adminPassword));
                AdminPasswordBox.Clear();
                RefreshCompanies(created.Name);
                SetStatus("أُنشئت الشركة «" + created.Name
                    + "» وهُيّئت قاعدتها في:\n" + created.DatabasePath
                    + "\nبدّل إليها من القائمة ثم أعد تشغيل البرنامج.");
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("إنشاء شركة جديدة", ex),
                    "شركة جديدة", MessageBoxButton.OK,
                    MessageBoxImage.Error);
                SetStatus("لم تُنشأ الشركة ولم تتغير الشركة الحالية.");
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void SwitchCompanyButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (_busy || !RequireManageSettings())
                return;
            CompanyProfile? company = SelectedCompany;
            if (company == null)
            {
                AppDialogs.Show("حدد شركة من القائمة أولًا.",
                    "تبديل الشركة", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            if (string.Equals(company.Name,
                    _workspace.Registry.CurrentCompanyName,
                    StringComparison.OrdinalIgnoreCase))
            {
                AppDialogs.Show(
                    "«" + company.Name + "» هي الشركة الحالية أصلًا.",
                    "تبديل الشركة", MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }
            if (!SafeConfirm.Ask(Window.GetWindow(this),
                    "التبديل إلى الشركة «" + company.Name
                    + "» يسري بعد إعادة تشغيل البرنامج، وتبقى "
                    + "العملية الحالية على قاعدة شركتها المفتوحة "
                    + "حتى الإغلاق. المزامنة ممنوعة بين التبديل "
                    + "وإعادة التشغيل.\n\nهل تريد التبديل الآن؟",
                    "تبديل الشركة",
                    yesText: "نعم، بدّل",
                    noText: "لا، إلغاء"))
                return;

            SetBusy(true, "جارٍ فحص قاعدة الشركة «" + company.Name
                + "» وتبديل الإعدادات إليها…");
            try
            {
                CompanyProfile switched = await Task.Run(() =>
                    _workspace.SwitchTo(company.Name));
                RefreshCompanies(switched.Name);
                SetStatus("بُدّلت الشركة إلى «" + switched.Name
                    + "». أعد تشغيل البرنامج الآن حتى تفتح قاعدتها.");
                if (SafeConfirm.Ask(Window.GetWindow(this),
                        "تم التبديل إلى «" + switched.Name
                        + "».\n\nإعادة تشغيل البرنامج الآن حتى "
                        + "تفتح قاعدة هذه الشركة وإعداداتها؟",
                        "إعادة تشغيل البرنامج",
                        yesText: "نعم، أعد التشغيل",
                        noText: "لاحقًا"))
                {
                    App.RestartApplication(
                        "بعد تبديل الشركة إلى " + switched.Name);
                }
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("تبديل الشركة", ex),
                    "تبديل الشركة", MessageBoxButton.OK,
                    MessageBoxImage.Error);
                SetStatus("لم يتم التبديل؛ الشركة الحالية كما هي.");
                RefreshCompanies(company.Name);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SelectLogoButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (_busy || !RequireManageSettings())
                return;
            CompanyProfile? company = SelectedCompany;
            if (company == null)
            {
                AppDialogs.Show("حدد شركة من القائمة أولًا.",
                    "شعار الشركة", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            var dialog = new OpenFileDialog
            {
                Title = "اختر شعار الشركة «" + company.Name + "»",
                Filter = "Image files (*.png;*.jpeg;*.jpg;*.bmp)"
                    + "|*.png;*.jpeg;*.jpg;*.bmp",
            };
            if (dialog.ShowDialog() != true)
                return;
            try
            {
                CompanyProfile updated = _workspace.SetCompanyLogo(
                    company.Name, dialog.FileName);
                RefreshCompanies(updated.Name);
                SetStatus("حُفظ شعار الشركة «" + updated.Name
                    + "» في مجلدها:\n" + updated.LogoPath);
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("شعار الشركة", ex),
                    "شعار الشركة", MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void RemoveCompanyButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (_busy || !RequireManageSettings())
                return;
            CompanyProfile? company = SelectedCompany;
            if (company == null)
            {
                AppDialogs.Show("حدد شركة من القائمة أولًا.",
                    "حذف من السجل", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            if (!SafeConfirm.Ask(Window.GetWindow(this),
                    "حذف الشركة «" + company.Name
                    + "» من سجل الشركات فقط؟\n\nمجلدها وقاعدتها "
                    + "وملفاتها لن تُحذف ولن تُمس:\n"
                    + company.DatabaseFolderPath,
                    "حذف من السجل فقط",
                    yesText: "نعم، احذف من السجل",
                    noText: "لا، إلغاء"))
                return;
            try
            {
                _workspace.Registry.Remove(company.Name);
                RefreshCompanies();
                SetStatus("حُذفت «" + company.Name
                    + "» من السجل فقط؛ ملفاتها باقية في:\n"
                    + company.DatabaseFolderPath);
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("حذف شركة من السجل", ex),
                    "حذف من السجل", MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
    }
}
