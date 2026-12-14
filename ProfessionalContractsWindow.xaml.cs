using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class ProfessionalContractsWindow : Window
    {
        private readonly int? _preselectedContractId;
        private readonly GlobalSearchContractSource? _preselectedContractSource;

        /// <param name="preselectedContractId">
        /// عقد يُحدَّد عند الفتح (من البحث الشامل — بند 11)، مع مصدره
        /// لأن معرفات عقود الترخيص والإشراف تتكرر بين الجدولين.
        /// </param>
        public ProfessionalContractsWindow(int? preselectedContractId = null,
            GlobalSearchContractSource? preselectedContractSource = null)
        {
            InitializeComponent();
            _preselectedContractId = preselectedContractId;
            _preselectedContractSource = preselectedContractSource;
            Loaded += Window_Loaded;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            ContentHost.Content = new ProfessionalContractsPage(
                null, _preselectedContractId, _preselectedContractSource);
        }
    }
}
