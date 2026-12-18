using Dakhl.Domain;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;

namespace Dakhl.Desktop.Dialogs;

public partial class PrintPreviewWindow : Window
{
    private readonly FlowDocument _document;
    private readonly string _documentTitle;

    public PrintPreviewWindow(FlowDocument document, string title)
    {
        InitializeComponent();
        _document = document;
        _documentTitle = title;
        Title = Dakhl.Domain.FaText.Digits("Ù¾ÛŒØ´â€ŒÙ†Ù…Ø§ÛŒØ´ â€” " + title);
        TitleText.Text = Dakhl.Domain.FaText.Digits(title);
        Viewer.Document = document;
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new System.Windows.Controls.PrintDialog();
        if (dialog.ShowDialog() != true) return;
        _document.PageWidth = dialog.PrintableAreaWidth;
        _document.PageHeight = dialog.PrintableAreaHeight;
        _document.PagePadding = new Thickness(35);
        _document.ColumnWidth = dialog.PrintableAreaWidth;
        dialog.PrintDocument(((IDocumentPaginatorSource)_document).DocumentPaginator, _documentTitle);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
