using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class AddDailyLogWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteDailyLogService _dailyLogService;
        private readonly int _projectId;
        private readonly VoiceDailyLogService _voiceService;
        private bool _isSaving;
        private string? _audioPath;
        private TranscriptionResult? _transcription;

        public AddDailyLogWindow(int projectId)
        {
            InitializeComponent();
            _context = AppDbContextFactory.Default.CreateDbContext();
            _dailyLogService = new SiteDailyLogService(_context);
            _voiceService = new VoiceDailyLogService(_context);
            _projectId = projectId;

            Loaded += AddDailyLogWindow_Loaded;
        }

        private async void AddDailyLogWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                // تعيين التاريخ الافتراضي لليوم
                LogDatePicker.SelectedDate = DateTime.Today;

                // تحميل المراحل
                var stages = await _context.SiteProjectStages
                    .Where(s => s.ProjectId == _projectId)
                    .OrderBy(s => s.SortOrder)
                    .ToListAsync();

                StageComboBox.ItemsSource = stages;
                StageComboBox.DisplayMemberPath = "StageName";
                StageComboBox.SelectedValuePath = "Id";

                // حالة بوابة التسجيلات الحقيقية ظاهرة قبل أي محاولة:
                // مقفلة = استيراد ومراجعة يدوية فقط، بلا وعد تفريغ.
                var (gatePassed, gateReason) =
                    await _voiceService.GateStateAsync();
                GateStatusLabel.Text = gateReason;
                TranscribeButton.IsEnabled = gatePassed;
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل مراحل اليومية", ex.InnerException ?? ex);
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isSaving) return;
            _isSaving = true;
            try
            {
                // التحقق من التاريخ
                if (!LogDatePicker.SelectedDate.HasValue)
                {
                    AppDialogs.Show("التاريخ مطلوب", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (LogDatePicker.SelectedDate.Value.Date > DateTime.Today)
                {
                    AppDialogs.Show("تاريخ اليومية في المستقبل", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // مراجعة النص قبل الحفظ (بند 12)
                VoiceDailyLogLogic.RequireReviewedBeforeSave(
                    RawTranscriptTextBox.Text,
                    ReviewedTranscriptTextBox.Text,
                    ReviewConfirmedCheckBox.IsChecked == true);

                if (string.IsNullOrWhiteSpace(WorksCompletedTextBox.Text)
                    && string.IsNullOrWhiteSpace(ReviewedTranscriptTextBox.Text)
                    && string.IsNullOrWhiteSpace(WorksInProgressTextBox.Text)
                    && string.IsNullOrWhiteSpace(ProblemsTextBox.Text)
                    && string.IsNullOrWhiteSpace(TechnicalNotesTextBox.Text))
                {
                    AppDialogs.Show("اكتب على الأقل بندًا واحدًا في اليومية (أعمال منجزة/جارية/مشاكل/ملاحظات)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // إنشاء اليومية
                var log = new SiteDailyLog
                {
                    ProjectId = _projectId,
                    StageId = StageComboBox.SelectedValue as int?,
                    LogDate = LogDatePicker.SelectedDate.Value,
                    WorksCompleted = WorksCompletedTextBox.Text,
                    WorksInProgress = WorksInProgressTextBox.Text,
                    LaborTeams = LaborTextBox.Text,
                    Equipment = EquipmentTextBox.Text,
                    Materials = MaterialsTextBox.Text,
                    Problems = ProblemsTextBox.Text,
                    TechnicalNotes = TechnicalNotesTextBox.Text,
                    RequiredActions = RequiredActionsTextBox.Text,
                    RawTranscript = NullIfBlank(RawTranscriptTextBox.Text),
                    ReviewedTranscript =
                        NullIfBlank(ReviewedTranscriptTextBox.Text),
                    TranscriptEngine = _transcription?.Engine,
                    TranscriptModel = _transcription?.Model,
                    TranscribedAtUtc = _transcription?.TranscribedAtUtc,
                    ReviewedByUser =
                        string.IsNullOrWhiteSpace(ReviewedTranscriptTextBox.Text)
                            ? null
                            : CurrentUser.LoggedInUser?.Username,
                    ReviewedAtUtc =
                        string.IsNullOrWhiteSpace(ReviewedTranscriptTextBox.Text)
                            ? null
                            : DateTime.UtcNow,
                    LogStatus = "مسودة"
                };
                // النص المراجع يدخل الأعمال المنفذة إن تركها فارغة،
                // بلا إعادة صياغة ولا وقائع مخترعة.
                if (string.IsNullOrWhiteSpace(log.WorksCompleted)
                    && !string.IsNullOrWhiteSpace(log.ReviewedTranscript))
                    log.WorksCompleted = log.ReviewedTranscript;

                await _dailyLogService.AddDailyLogAsync(log);

                // التسجيل مرفق صوتي مرتبط باليومية ومرحلتها؛
                // يُحذف بعد 90 يومًا من اعتماد النص لا قبلها.
                if (_audioPath != null && File.Exists(_audioPath))
                {
                    var attachments = new SiteAttachmentService(_context);
                    await attachments.AddAttachmentAsync(new SiteAttachment
                    {
                        ProjectId = _projectId,
                        StageId = log.StageId,
                        DailyLogId = log.Id,
                        FileName = Path.GetFileName(_audioPath),
                        FileType = "audio",
                        Description = "تسجيل اليومية الصوتية",
                        UploadedByUser =
                            CurrentUser.LoggedInUser?.Username,
                        ShowInClientReport = false
                    }, await File.ReadAllBytesAsync(_audioPath));
                }

                AppDialogs.Show("تم إضافة اليومية بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "إضافة اليومية", ex.InnerException ?? ex);
            }
            finally
            {
                _isSaving = false;
            }
        }

        private static string? NullIfBlank(string? text) =>
            string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private void ImportAudioButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "اختر تسجيل اليومية الصوتية",
                Filter = "تسجيلات صوتية|*.wav;*.mp3;*.m4a;*.ogg"
            };
            if (dialog.ShowDialog(this) != true) return;
            if (!VoiceDailyLogLogic.IsAudioFile(dialog.FileName))
            {
                AppDialogs.Show(
                    "الصيغة غير مدعومة — المسموح WAV/MP3/M4A/OGG.",
                    "يومية صوتية", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            _audioPath = dialog.FileName;
            AudioFileLabel.Text = Path.GetFileName(_audioPath);
        }

        private async void TranscribeButton_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (_audioPath == null)
                {
                    AppDialogs.Show("استورد تسجيلًا صوتيًا أولًا.",
                        "يومية صوتية", MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }
                TranscribeButton.IsEnabled = false;
                TranscribeButton.Content = "التفريغ جارٍ محليًا...";
                _transcription = await _voiceService
                    .TranscribeLocalAsync(_audioPath);
                RawTranscriptTextBox.Text = _transcription.RawTranscript;
                ReviewedTranscriptTextBox.Text =
                    _transcription.RawTranscript;
                ReviewConfirmedCheckBox.IsChecked = false;
                var numbers = VoiceDailyLogLogic.NumbersInTranscript(
                    _transcription.RawTranscript);
                TranscriptNumbersLabel.Text = numbers.Count == 0
                    ? ""
                    : "راجع هذه الأرقام مقابل التسجيل: "
                      + string.Join("، ", numbers);
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "التفريغ المحلي",
                    ex.InnerException ?? ex);
            }
            finally
            {
                TranscribeButton.Content = "فرّغ محليًا";
                var (gatePassed, _) = await _voiceService.GateStateAsync();
                TranscribeButton.IsEnabled = gatePassed;
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
