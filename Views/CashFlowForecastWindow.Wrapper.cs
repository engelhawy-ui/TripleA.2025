// CashFlowForecastWindow.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is CashFlowForecastWindowContent (hostable inside the Shell); this wrapper
// keeps every existing entry point working unchanged.
using System.Windows;

namespace SimpleAccountingAppNew.Views
{
    public partial class CashFlowForecastWindow : Window
    {
        public CashFlowForecastWindowContent HostedContent { get; }

        public CashFlowForecastWindow()
        {
            InitializeComponent();
            HostedContent = new CashFlowForecastWindowContent();
            Content = HostedContent;
            Closed += (_, _) => HostedContent.Cleanup();
        }

    }
}
