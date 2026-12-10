using System;
using System.Linq;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.Workflow
{
    public partial class MovementRecordDialog : Window
    {
        private readonly AppDbContext _context;
        private readonly WorkflowMovementService _movementService;
        private readonly int _workflowId;
        private readonly int _stepId;

        public WorkflowMovement? Movement { get; private set; }

        public MovementRecordDialog(AppDbContext context, WorkflowMovementService movementService, int workflowId, int stepId)
        {
            InitializeComponent();
            _context = context;
            _movementService = movementService;
            _workflowId = workflowId;
            _stepId = stepId;

            LoadData();
        }

        private void LoadData()
        {
            try
            {
                // تحميل أنواع الحركات
                var movementTypes = MovementType.GetAllTypes();
                MovementTypeComboBox.ItemsSource = movementTypes;
                MovementTypeComboBox.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // التحقق من المدخلات
                if (MovementTypeComboBox.SelectedItem == null)
                {
                    MessageBox.Show("يرجى اختيار نوع الحركة", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (string.IsNullOrWhiteSpace(AuthorityTextBox.Text))
                {
                    MessageBox.Show("يرجى إدخال اسم الجهة", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                decimal? fee = null;
                if (!string.IsNullOrWhiteSpace(FeeTextBox.Text))
                {
                    if (!decimal.TryParse(FeeTextBox.Text.Trim(), out var parsedFee) || parsedFee < 0)
                    {
                        MessageBox.Show("الرسوم يجب أن تكون رقمًا صحيحًا غير سالب، أو اتركها فارغة.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    fee = parsedFee;
                }

                var selectedType = MovementTypeComboBox.SelectedItem as string;
                var authorityName = AuthorityTextBox.Text.Trim();

                // إنشاء الحركة
                var movement = new WorkflowMovement
                {
                    WorkflowId = _workflowId,
                    StepId = _stepId,
                    AuthorityId = null,
                    AuthorityName = authorityName,
                    MovementType = selectedType ?? "",
                    OccurredAt = DateTime.UtcNow,
                    RecordedAt = DateTime.UtcNow,
                    ReferenceNumber = NullIfEmpty(ReferenceNumberTextBox.Text),
                    ResponsiblePerson = NullIfEmpty(ResponsiblePersonTextBox.Text),
                    Fee = fee,
                    Notes = NullIfEmpty(NotesTextBox.Text)
                };

                // حفظ الحركة
                await _movementService.AddMovementAsync(movement);

                Movement = movement;
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حفظ الحركة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string? NullIfEmpty(string text)
            => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
