using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class AddNoteWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly int _projectId;
        private readonly int? _noteId;

        public AddNoteWindow(int projectId) : this(projectId, null)
        {
        }

        /// <summary>تعديل ملاحظة قائمة (تصنيفها وعلامة إظهارها قابلان للإصلاح).</summary>
        public AddNoteWindow(int projectId, int? noteId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _projectId = projectId;
            _noteId = noteId;
            if (noteId.HasValue)
                Title = "تعديل ملاحظة";

            Loaded += AddNoteWindow_Loaded;
        }

        private async void AddNoteWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                // تحميل المراحل
                var stages = await _context.SiteProjectStages
                    .Where(s => s.ProjectId == _projectId)
                    .OrderBy(s => s.SortOrder)
                    .ToListAsync();

                StageComboBox.ItemsSource = stages;
                StageComboBox.DisplayMemberPath = "StageName";
                StageComboBox.SelectedValuePath = "Id";

                if (_noteId.HasValue)
                {
                    var note = await _context.SiteNotes
                        .FirstOrDefaultAsync(n => n.Id == _noteId.Value);
                    if (note != null && note.IsSnag)
                    {
                        // بند التسليم له نافذته وانتقالاته الموثقة؛
                        // تحريره من هنا كان سيغيّر حالته/ظهوره بلا حدث
                        MessageBox.Show(this,
                            "هذه ملاحظة تسليم (Snag) تُحرَّر من قسم «ملاحظات التسليم» في تفاصيل المشروع، لا من نافذة الملاحظة العامة.",
                            "ملاحظة تسليم", MessageBoxButton.OK,
                            MessageBoxImage.Information);
                        Close();
                        return;
                    }
                    if (note != null)
                    {
                        TitleTextBox.Text = note.Title;
                        DetailsTextBox.Text = note.Details;
                        SelectComboByTag(StatusComboBox, note.Status);
                        SelectComboByTag(PriorityComboBox, note.Priority);
                        SelectComboByTag(CategoryComboBox,
                            string.IsNullOrWhiteSpace(note.Category)
                                ? SiteNoteCategories.General : note.Category);
                        StageComboBox.SelectedValue = note.StageId;
                        DueDatePicker.SelectedDate = note.DueDate;
                        IsClientVisibleCheckBox.IsChecked = note.IsClientVisible;
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل بيانات الملاحظة", ex.InnerException ?? ex);
            }
        }

        private static void SelectComboByTag(ComboBox combo, string? tag)
        {
            foreach (var item in combo.Items.OfType<ComboBoxItem>())
            {
                if (item.Tag?.ToString() == tag)
                {
                    combo.SelectedItem = item;
                    return;
                }
            }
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

                var categoryItem = CategoryComboBox.SelectedItem as ComboBoxItem;
                var category = categoryItem?.Tag?.ToString() ?? SiteNoteCategories.General;
                var status = statusItem?.Tag?.ToString() ?? "مفتوحة";

                if (_noteId.HasValue)
                {
                    var existing = await _context.SiteNotes
                        .FirstOrDefaultAsync(n => n.Id == _noteId.Value);
                    if (existing != null && existing.IsSnag)
                    {
                        MessageBox.Show("ملاحظة التسليم تُحرَّر من قسمها المخصص.", "خطأ",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    if (existing == null)
                    {
                        MessageBox.Show("الملاحظة لم تعد موجودة", "خطأ",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }
                    existing.StageId = StageComboBox.SelectedValue as int?;
                    existing.Title = TitleTextBox.Text;
                    existing.Details = DetailsTextBox.Text;
                    existing.Status = status;
                    existing.Priority = priorityItem?.Tag?.ToString() ?? "عادية";
                    existing.Category = category;
                    existing.DueDate = DueDatePicker.SelectedDate;
                    existing.IsClientVisible = IsClientVisibleCheckBox.IsChecked ?? false;
                    if (status == "مغلقة" && existing.ClosedAt == null)
                        existing.ClosedAt = DateTime.UtcNow;
                    if (status != "مغلقة")
                        existing.ClosedAt = null;
                    await _context.SaveChangesAsync();
                    MessageBox.Show("تم حفظ الملاحظة بنجاح", "نجاح",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    var note = new SiteNote
                    {
                        ProjectId = _projectId,
                        StageId = StageComboBox.SelectedValue as int?,
                        Title = TitleTextBox.Text,
                        Details = DetailsTextBox.Text,
                        Status = status,
                        Priority = priorityItem?.Tag?.ToString() ?? "عادية",
                        Category = category,
                        DueDate = DueDatePicker.SelectedDate,
                        IsClientVisible = IsClientVisibleCheckBox.IsChecked ?? false,
                        CreatedAt = DateTime.UtcNow,
                        ClosedAt = status == "مغلقة" ? DateTime.UtcNow : null
                    };
                    _context.SiteNotes.Add(note);
                    await _context.SaveChangesAsync();
                    MessageBox.Show("تم إضافة الملاحظة بنجاح", "نجاح",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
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
