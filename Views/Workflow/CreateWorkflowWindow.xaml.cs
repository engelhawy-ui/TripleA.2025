using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Models;
using WorkflowEntity = SimpleAccountingAppNew.Models.Workflow.Workflow;

namespace SimpleAccountingAppNew.Views.Workflow
{
    public partial class CreateWorkflowWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly WorkflowService _workflowService;

        public CreateWorkflowWindow()
        {
            InitializeComponent();
            _context = new AppDbContext();
            _workflowService = new WorkflowService(_context);

            Loaded += CreateWorkflowWindow_Loaded;
        }

        private async void CreateWorkflowWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadDataAsync();
        }

        private async System.Threading.Tasks.Task LoadDataAsync()
        {
            try
            {
                // تحميل العملاء
                var clients = await _context.Clients.OrderBy(c => c.OwnerName).ToListAsync();
                ClientComboBox.ItemsSource = clients;

                // تحميل أنواع المعاملات
                var workflowTypes = await _context.WorkflowTypes.Where(wt => wt.IsActive).ToListAsync();
                WorkflowTypeComboBox.ItemsSource = workflowTypes;

                // تحميل المهندسين
                var engineers = await _context.Engineers.OrderBy(en => en.Name).ToListAsync();
                EngineerComboBox.ItemsSource = engineers;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void WorkflowTypeComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (WorkflowTypeComboBox.SelectedItem is WorkflowType selectedType)
            {
                var templates = await _context.WorkflowTemplates
                    .Where(t => t.WorkflowTypeId == selectedType.Id && t.IsActive)
                    .OrderByDescending(t => t.Version)
                    .ToListAsync();

                TemplateComboBox.ItemsSource = templates;
                // أحدث إصدار أولًا — اختياره تلقائيًا يوفر خطوة
                TemplateComboBox.SelectedIndex = templates.Any() ? 0 : -1;
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            SaveButton.IsEnabled = false;
            try
            {
                if (ClientComboBox.SelectedItem == null)
                {
                    MessageBox.Show("يرجى اختيار العميل", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (WorkflowTypeComboBox.SelectedItem == null)
                {
                    MessageBox.Show("يرجى اختيار نوع المعاملة", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (TemplateComboBox.SelectedItem == null)
                {
                    MessageBox.Show("يرجى اختيار القالب", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // توليد العنوان تلقائياً إذا كان فارغاً
                var client = ClientComboBox.SelectedItem as Client;
                var workflowType = WorkflowTypeComboBox.SelectedItem as WorkflowType;
                var title = string.IsNullOrWhiteSpace(TitleTextBox.Text)
                    ? $"{workflowType.Name} - {client.OwnerName} - {client.PieceNumber}"
                    : TitleTextBox.Text.Trim();

                // تحذير من تكرار معاملة نشطة لنفس العميل والنوع
                bool duplicateActive = await _context.Workflows.AnyAsync(w =>
                    w.ClientId == client.ID && w.WorkflowTypeId == workflowType.Id &&
                    w.Status == "نشطة" && !w.IsArchived);
                if (duplicateActive &&
                    MessageBox.Show("يوجد بالفعل معاملة نشطة من نفس النوع لهذا العميل. هل تريد إنشاء معاملة أخرى؟",
                        "معاملة مكررة؟", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    return;
                }

                var workflow = new WorkflowEntity
                {
                    Title = title,
                    ClientId = (int)ClientComboBox.SelectedValue,
                    WorkflowTypeId = (int)WorkflowTypeComboBox.SelectedValue,
                    TemplateId = (int)TemplateComboBox.SelectedValue,
                    AssignedTo = EngineerComboBox.SelectedValue as int?,
                    Status = "نشطة",
                    CreatedAt = DateTime.UtcNow
                };

                await _workflowService.CreateWorkflowAsync(workflow);

                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حفظ المعاملة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SaveButton.IsEnabled = true;
            }
        }

        private async void SearchClientButton_Click(object sender, RoutedEventArgs e)
        {
            var searchText = ClientComboBox.Text;
            if (!string.IsNullOrWhiteSpace(searchText))
            {
                var filteredClients = await _context.Clients
                    .Where(c => c.OwnerName.Contains(searchText) || c.PieceNumber.Contains(searchText))
                    .ToListAsync();
                ClientComboBox.ItemsSource = filteredClients;
            }
            else
            {
                await LoadDataAsync();
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
