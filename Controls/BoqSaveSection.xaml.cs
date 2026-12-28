// BoqSaveSection — سطح حفظ BOQ فقط (منتقيات وزرا
// تحديث/حفظ ونتيجة)؛ التحميل والحفظ في صفحة الحصر
// التي تملك المقايسة، عبر أحداث هذا العنصر.
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Controls
{
    public partial class BoqSaveSection : UserControl
    {
        public BoqSaveSection()
        {
            InitializeComponent();
            ProjectCombo.SelectionChanged +=
                (sender, e) => ProjectChanged?.Invoke(
                    this, EventArgs.Empty);
        }

        public event EventHandler? RefreshRequested;
        public event EventHandler? SaveRequested;
        public event EventHandler? ProjectChanged;

        public ComboBox ProjectSelector => ProjectCombo;
        public ComboBox AgreementSelector => AgreementCombo;
        public ComboBox DrawingSelector => DrawingCombo;

        public string Result
        {
            get => ResultText.Text;
            set => ResultText.Text = value;
        }

        private void RefreshButton_Click(
            object sender, RoutedEventArgs e) =>
            RefreshRequested?.Invoke(this, EventArgs.Empty);

        private void SaveButton_Click(
            object sender, RoutedEventArgs e) =>
            SaveRequested?.Invoke(this, EventArgs.Empty);
    }
}
