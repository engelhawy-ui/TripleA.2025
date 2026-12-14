using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    public partial class PrintPreviewWindow : Window
    {
        private readonly FlowDocument _document;

        public PrintPreviewWindow(FlowDocument document)
        {
            InitializeComponent();
            _document = document;
            DocumentViewer.Document = _document;
        }

        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            var printDialog = new System.Windows.Controls.PrintDialog();
            if (printDialog.ShowDialog() == true)
            {
                try
                {
                    printDialog.PrintTicket.PageMediaSize = new System.Printing.PageMediaSize(System.Printing.PageMediaSizeName.ISOA4);
                }
                catch
                {
                    // Keep the A4 document dimensions if the selected printer does not expose a media-size option.
                }

                try
                {
                    printDialog.PrintDocument(
                        ((IDocumentPaginatorSource)_document).DocumentPaginator,
                        "عقد");
                    ExportAuditRecorder.TryRecord(
                        new ExportAuditContext(ExportAuditAction.Print, "عقد", Title),
                        ExportAuditOutcome.Success, "طباعة مباشرة", "الطابعة المختارة");
                }
                catch (Exception ex)
                {
                    ExportAuditRecorder.TryRecord(
                        new ExportAuditContext(ExportAuditAction.Print, "عقد", Title),
                        ExportAuditOutcome.Failure, "طباعة مباشرة", "الطابعة المختارة",
                        error: ex.Message);
                    throw;
                }
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }
    }
}
