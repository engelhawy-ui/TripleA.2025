using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Models;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class CreateSiteProjectWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteProjectService _projectService;
        private readonly SiteTemplateService _templateService;
        private string? _coverImagePath;
        private SiteProject? _existingProject;
        private bool _isLoading;
        // آخر عميل/عقد طُبقت بياناته تلقائيًا؛ استعادة نفس الاختيار
        // بعد بحث كتابة ملغي (بند 12) لا تكتب فوق تعديلات المستخدم
        private int? _autoFilledClientId;
        private int? _autoFilledContractId;
        private bool _isSaving;

        public CreateSiteProjectWindow()
        {
            InitializeComponent();
            _context = AppDbContextFactory.Default.CreateDbContext();
            _projectService = new SiteProjectService(_context);
            _templateService = new SiteTemplateService(_context);

            FromTemplateRadio.Checked += FromTemplateRadio_Checked;
            FromProjectRadio.Checked += FromProjectRadio_Checked;
            ManualRadio.Checked += ManualRadio_Checked;

            Loaded += CreateSiteProjectWindow_Loaded;
        }

        public CreateSiteProjectWindow(SiteProject project) : this()
        {
            _existingProject = project;
            Title = "تعديل المشروع";
        }

        private async void CreateSiteProjectWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _isLoading = true;
            try
            {
                await LoadDropdownsAsync();

                if (_existingProject != null)
                {
                    LoadExistingProjectData();
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل بيانات مشروع الموقع", ex.InnerException ?? ex);
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void LoadExistingProjectData()
        {
            ProjectNameTextBox.Text = _existingProject!.ProjectName;
            SiteAddressTextBox.Text = _existingProject.SiteAddress;
            CityTextBox.Text = _existingProject.City;
            PieceNumberTextBox.Text = _existingProject.PieceNumber;
            DescriptionTextBox.Text = _existingProject.Description;
            GeneralNotesTextBox.Text = _existingProject.GeneralNotes;
            PhoneNumberTextBox.Text = _existingProject.PhoneNumber;
            WorkNatureTextBox.Text = _existingProject.WorkNature;

            ClientComboBox.SelectedValue = _existingProject.ClientId;
            ProjectTypeComboBox.SelectedValue = _existingProject.ProjectTypeId;

            if (_existingProject.ResponsibleEngineerId.HasValue)
                EngineerComboBox.SelectedValue = _existingProject.ResponsibleEngineerId.Value;

            if (_existingProject.SupervisionContractId.HasValue)
                SupervisionContractComboBox.SelectedValue = _existingProject.SupervisionContractId.Value;

            if (_existingProject.ContractorId.HasValue)
                ContractorComboBox.SelectedValue = _existingProject.ContractorId.Value;

            ContractDatePicker.SelectedDate = _existingProject.ContractDate;

            if (_existingProject.PlannedStartDate.HasValue)
                PlannedStartDatePicker.SelectedDate = _existingProject.PlannedStartDate.Value;

            if (_existingProject.PlannedEndDate.HasValue)
                PlannedEndDatePicker.SelectedDate = _existingProject.PlannedEndDate.Value;

            _coverImagePath = _existingProject.CoverImagePath;

            // إخفاء خيارات المراحل عند التعديل
            StageSelectionPanel.Visibility = Visibility.Collapsed;
        }

        private async System.Threading.Tasks.Task LoadDropdownsAsync()
        {
            // تحميل العملاء
            var clients = await _context.Clients.ToListAsync();
            ClientComboBox.ItemsSource = clients;

            // تحميل أنواع المشاريع: النشطة + نوع المشروع الحالي
            // عند التعديل إن عُطّل، حتى لا يختفي من القائمة ويُفقد
            int? existingTypeId = _existingProject?.ProjectTypeId;
            var projectTypes = await _context.SiteProjectTypes
                .Where(t => t.IsActive || t.Id == existingTypeId)
                .ToListAsync();
            ProjectTypeComboBox.ItemsSource = projectTypes;
            ProjectTypeComboBox.DisplayMemberPath = "TypeName";
            ProjectTypeComboBox.SelectedValuePath = "Id";

            // تحميل المهندسين
            var engineers = await _context.Engineers.ToListAsync();
            EngineerComboBox.ItemsSource = engineers;
            EngineerComboBox.DisplayMemberPath = "Name";
            EngineerComboBox.SelectedValuePath = "Id";

            // تحميل عقود الإشراف: المؤرشف مغلق فلا يُعرض لربط
            // جديد، إلا عقد المشروع القائم نفسه عند التعديل حتى
            // لا يختفي ربطه من القائمة ويُفقد عند الحفظ
            int? existingContractId = _existingProject?.SupervisionContractId;
            var supervisionContracts = await _context.ProfessionalSupervisionContracts
                .Include(c => c.Client)
                .Where(c => c.Client != null
                    && (!c.IsArchived || c.ID == existingContractId))
                .ToListAsync();
            SupervisionContractComboBox.ItemsSource = supervisionContracts;
            SupervisionContractComboBox.DisplayMemberPath = "ProjectName";
            SupervisionContractComboBox.SelectedValuePath = "ID";

            // تحميل المقاولين (جميع الموردين)
            var contractors = await _context.SuppliersOrContractors.ToListAsync();
            ContractorComboBox.ItemsSource = contractors;

            // تحميل القوالب
            var templates = await _templateService.GetAllTemplatesAsync();
            TemplateComboBox.ItemsSource = templates;
            TemplateComboBox.DisplayMemberPath = "TemplateName";
            TemplateComboBox.SelectedValuePath = "Id";

            // تحميل المشاريع الحالية للنسخ
            var projects = await _projectService.GetAllProjectsAsync();
            ExistingProjectComboBox.ItemsSource = projects;
            ExistingProjectComboBox.DisplayMemberPath = "ProjectName";
            ExistingProjectComboBox.SelectedValuePath = "Id";

            // تحديث خيارات المراحل
            UpdateStageSourceUI();
        }

        private void UpdateStageSourceUI()
        {
            if (FromTemplateRadio.IsChecked == true)
            {
                TemplateComboBox.Visibility = Visibility.Visible;
                ExistingProjectComboBox.Visibility = Visibility.Collapsed;
            }
            else if (FromProjectRadio.IsChecked == true)
            {
                TemplateComboBox.Visibility = Visibility.Collapsed;
                ExistingProjectComboBox.Visibility = Visibility.Visible;
            }
            else
            {
                TemplateComboBox.Visibility = Visibility.Collapsed;
                ExistingProjectComboBox.Visibility = Visibility.Collapsed;
            }
        }

        private void FromTemplateRadio_Checked(object sender, RoutedEventArgs e)
        {
            UpdateStageSourceUI();
        }

        private void FromProjectRadio_Checked(object sender, RoutedEventArgs e)
        {
            UpdateStageSourceUI();
        }

        private void ManualRadio_Checked(object sender, RoutedEventArgs e)
        {
            UpdateStageSourceUI();
        }

        private void SupervisionContractComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            if (SupervisionContractComboBox.SelectedItem is ProfessionalSupervisionContract contract
                && _autoFilledContractId != contract.ID)
            {
                _autoFilledContractId = contract.ID;
                // استخراج البيانات من العقد تلقائياً
                if (contract.Client != null)
                {
                    ClientComboBox.SelectedValue = contract.Client.ID;
                }

                ContractDatePicker.SelectedDate = contract.ContractDate;

                // يمكن إضافة المزيد من البيانات حسب الحاجة
            }
        }

        private void ClientComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // أثناء التحميل/التعديل لا نكتب فوق بيانات المشروع المحفوظة ببيانات العميل الافتراضية
            if (_isLoading || _existingProject != null) return;
            if (ClientComboBox.SelectedItem is Client selectedClient
                && _autoFilledClientId != selectedClient.ID)
            {
                _autoFilledClientId = selectedClient.ID;
                // تحميل البيانات من العميل تلقائياً
                ProjectNameTextBox.Text = $"مشروع {selectedClient.OwnerName}";
                CityTextBox.Text = selectedClient.PieceCity ?? string.Empty;
                PieceNumberTextBox.Text = selectedClient.PieceNumber ?? string.Empty;
                SiteAddressTextBox.Text = selectedClient.Address ?? string.Empty;
                PhoneNumberTextBox.Text = selectedClient.PhoneNumber ?? string.Empty;

                // إذا كان لدى العميل مهندس مسؤول، اختره
                if (selectedClient.EngineerId.HasValue)
                {
                    EngineerComboBox.SelectedValue = selectedClient.EngineerId.Value;
                }
            }
        }

        private void CoverImage_Click(object sender, MouseButtonEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Filter = "Image Files|*.jpg;*.jpeg;*.png;*.bmp",
                Title = "اختر صورة الغلاف"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                _coverImagePath = openFileDialog.FileName;
                
                // عرض الصورة المختارة
                var border = sender as Border;
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(_coverImagePath);
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();

                var imageControl = new System.Windows.Controls.Image
                {
                    Source = image,
                    Stretch = System.Windows.Media.Stretch.UniformToFill
                };

                border.Child = imageControl;
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isSaving) return;
            _isSaving = true;
            try
            {
                // التحقق من الحقول المطلوبة
                if (string.IsNullOrWhiteSpace(ProjectNameTextBox.Text))
                {
                    AppDialogs.Show("اسم المشروع مطلوب", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (ClientComboBox.SelectedItem == null)
                {
                    AppDialogs.Show("اختر العميل", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (ProjectTypeComboBox.SelectedItem == null)
                {
                    AppDialogs.Show("اختر نوع المشروع", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (string.IsNullOrWhiteSpace(SiteAddressTextBox.Text))
                {
                    AppDialogs.Show("عنوان الموقع مطلوب", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (PlannedStartDatePicker.SelectedDate.HasValue && PlannedEndDatePicker.SelectedDate.HasValue
                    && PlannedEndDatePicker.SelectedDate.Value < PlannedStartDatePicker.SelectedDate.Value)
                {
                    AppDialogs.Show("تاريخ التسليم المخطط قبل تاريخ البدء المخطط", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // عميل عقد الإشراف يجب أن يكون عميل المشروع نفسه
                if (SupervisionContractComboBox.SelectedItem is ProfessionalSupervisionContract chosenContract
                    && ClientComboBox.SelectedValue is int chosenClientId
                    && chosenContract.ClientId != chosenClientId)
                {
                    AppDialogs.Show("عقد الإشراف المختار يخص عميلًا آخر — اختر عقدًا لعميل المشروع نفسه أو غيّر العميل", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // مصدر مراحل مختار بلا اختيار: تنبيه ومنع قبل أي
                // إنشاء، بدل مشروع صامت بلا مراحل
                if (_existingProject == null
                    && FromTemplateRadio.IsChecked == true
                    && TemplateComboBox.SelectedItem == null)
                {
                    AppDialogs.Show("اختر القالب الذي ستُنسخ منه المراحل، أو اختر «إنشاء يدويًا»", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (_existingProject == null
                    && FromProjectRadio.IsChecked == true
                    && ExistingProjectComboBox.SelectedItem == null)
                {
                    AppDialogs.Show("اختر المشروع السابق الذي ستُنسخ منه المراحل، أو اختر «إنشاء يدويًا»", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (_existingProject != null)
                {
                    // تعديل مشروع موجود — يُحمَّل بسياق هذه النافذة (الكيان القادم من نافذة التفاصيل
                    // غير متعقَّب هنا، وحفظه كما هو كان لا يغيّر شيئًا في قاعدة البيانات)
                    var tracked = await _context.SiteProjects.FindAsync(_existingProject.Id);
                    if (tracked == null)
                    {
                        AppDialogs.Show("المشروع غير موجود", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }
                    _existingProject = tracked;
                    _existingProject.ProjectName = ProjectNameTextBox.Text;
                    _existingProject.ClientId = (int)ClientComboBox.SelectedValue;
                    _existingProject.PhoneNumber = PhoneNumberTextBox.Text;
                    _existingProject.SiteAddress = SiteAddressTextBox.Text;
                    _existingProject.City = CityTextBox.Text;
                    _existingProject.PieceNumber = PieceNumberTextBox.Text;
                    _existingProject.ProjectTypeId = (int)ProjectTypeComboBox.SelectedValue;
                    _existingProject.WorkNature = WorkNatureTextBox.Text;
                    _existingProject.ContractDate = ContractDatePicker.SelectedDate;
                    _existingProject.PlannedStartDate = PlannedStartDatePicker.SelectedDate;
                    _existingProject.PlannedEndDate = PlannedEndDatePicker.SelectedDate;
                    _existingProject.ResponsibleEngineerId = EngineerComboBox.SelectedValue as int?;
                    _existingProject.SupervisionContractId = SupervisionContractComboBox.SelectedValue as int?;
                    _existingProject.Description = DescriptionTextBox.Text;
                    _existingProject.GeneralNotes = GeneralNotesTextBox.Text;
                    _existingProject.CoverImagePath = _coverImagePath;
                    _existingProject.UpdatedAt = DateTime.UtcNow;

                    // تعيين المقاول بشكل منفصل (وإلغاؤه ممكن بمسح الاختيار)
                    if (ContractorComboBox.SelectedItem is SupplierOrContractor contractor)
                    {
                        _existingProject.ContractorId = contractor.ID;
                        _existingProject.Contractor = contractor.Name;
                    }
                    else
                    {
                        _existingProject.ContractorId = null;
                        _existingProject.Contractor = null;
                    }

                    await _context.SaveChangesAsync();

                    AppDialogs.Show("تم تعديل المشروع بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    DialogResult = true;
                    Close();
                }
                else
                {
                    // إنشاء مشروع جديد
                    var project = new SiteProject
                    {
                        ProjectName = ProjectNameTextBox.Text,
                        ClientId = (int)ClientComboBox.SelectedValue,
                        PhoneNumber = PhoneNumberTextBox.Text,
                        SiteAddress = SiteAddressTextBox.Text,
                        City = CityTextBox.Text,
                        PieceNumber = PieceNumberTextBox.Text,
                        ProjectTypeId = (int)ProjectTypeComboBox.SelectedValue,
                        WorkNature = WorkNatureTextBox.Text,
                        ContractDate = ContractDatePicker.SelectedDate,
                        PlannedStartDate = PlannedStartDatePicker.SelectedDate,
                        PlannedEndDate = PlannedEndDatePicker.SelectedDate,
                        ResponsibleEngineerId = EngineerComboBox.SelectedValue as int?,
                        SupervisionContractId = SupervisionContractComboBox.SelectedValue as int?,
                        Description = DescriptionTextBox.Text,
                        GeneralNotes = GeneralNotesTextBox.Text,
                        CoverImagePath = _coverImagePath
                    };

                    // تعيين المقاول بشكل منفصل
                    if (ContractorComboBox.SelectedItem is SupplierOrContractor contractor)
                    {
                        project.ContractorId = contractor.ID;
                        project.Contractor = contractor.Name;
                    }

                    // المشروع ومراحله المنسوخة وحدة واحدة: فشل
                    // النسخ كان يترك مشروعًا محفوظًا بلا مراحل
                    // (أو بمراحل جزئية) رغم رسالة الخطأ. الخدمتان
                    // على السياق نفسه وتحترمان المعاملة الخارجية.
                    await using var transaction =
                        await _context.Database.BeginTransactionAsync();
                    try
                    {
                        var createdProject = await _projectService.CreateProjectAsync(project);

                        // إنشاء المراحل
                        if (FromTemplateRadio.IsChecked == true && TemplateComboBox.SelectedItem != null)
                        {
                            var templateId = (int)TemplateComboBox.SelectedValue;
                            await _templateService.CopyTemplateStagesToProjectAsync(templateId, createdProject.Id);
                        }
                        else if (FromProjectRadio.IsChecked == true && ExistingProjectComboBox.SelectedItem != null)
                        {
                            var sourceProjectId = (int)ExistingProjectComboBox.SelectedValue;
                            await _templateService.CopyProjectStagesAsync(sourceProjectId, createdProject.Id);
                        }

                        await transaction.CommitAsync();
                    }
                    catch
                    {
                        await transaction.RollbackAsync();
                        _context.DiscardPendingChanges();
                        throw;
                    }

                    AppDialogs.Show("تم إنشاء المشروع بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    DialogResult = true;
                    Close();
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حفظ مشروع الموقع", ex.InnerException ?? ex);
            }
            finally
            {
                // كل رجوع مبكر (منه «المشروع غير موجود» عند
                // التعديل) يصفّر الحارس فلا يتعطل الحفظ بعده
                _isSaving = false;
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
