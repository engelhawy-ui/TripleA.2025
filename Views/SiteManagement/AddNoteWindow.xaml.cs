using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class AddNoteWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly int _projectId;

        public AddNoteWindow(int projectId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _projectId = projectId;

            Loaded += AddNoteWindow_Loaded;
        }

        private async void AddNoteWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // تحميل المراحل
            var stages = await _context.SiteProjectStages
                .Where(s => s.ProjectId == _projectId)
                .OrderBy(s => s.SortOrder)
                .ToListAsync();

            StageComboBox.ItemsSource = stages;
            StageComboBox.DisplayMemberPath = "StageName";
            StageComboBox.SelectedValuePath = "Id";
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // التحقق من العنوان
                if (string.IsNullOrWhiteSpace(TitleTextBox.Text))
                {
                    MessageBox.Show("العنوان مطلوب", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // الحصول على الحالة والأولوية
                var statusItem = StatusComboBox.SelectedItem as ComboBoxItem;
                var priorityItem = PriorityComboBox.SelectedItem as ComboBoxItem;

                var note = new SiteNote
                {
                    ProjectId = _projectId,
                    StageId = StageComboBox.SelectedValue as int?,
                    Title = TitleTextBox.Text,
                    Details = DetailsTextBox.Text,
                    Status = statusItem?.Tag?.ToString() ?? "مفتوحة",
                    Priority = priorityItem?.Tag?.ToString() ?? "عادية",
                    DueDate = DueDatePicker.SelectedDate,
                    IsClientVisible = IsClientVisibleCheckBox.IsChecked ?? false,
                    CreatedAt = DateTime.UtcNow
                };

                _context.SiteNotes.Add(note);
                await _context.SaveChangesAsync();

                MessageBox.Show("تم إضافة الملاحظة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إضافة الملاحظة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
