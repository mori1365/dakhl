using System.Windows;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class InvoiceEditWindow : Window
{
    private readonly int _invoiceId;
    private Invoice? _invoice;

    public InvoiceEditWindow(int invoiceId)
    {
        InitializeComponent();
        _invoiceId = invoiceId;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _invoice = await AppServices.Invoices.GetByIdAsync(_invoiceId);
            if (_invoice is null)
            {
                UiMessage.Error("فاکتور یافت نشد.");
                Close();
                return;
            }
            SubtitleText.Text = FaText.Digits($"{_invoice.Number} · {_invoice.PartyNameOrWalkIn} · {_invoice.TypeName}");
            DueDatePicker.SelectedDate = _invoice.DueDate;
            DescriptionBox.Text = FaText.Digits(_invoice.Description ?? "");
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری فاکتور با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_invoice is null) return;
        SaveButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Invoices.UpdateHeaderAsync(_invoice.Id, DueDatePicker.SelectedDate,
                FaText.NormalizeDigits(DescriptionBox.Text));
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ویرایش فاکتور انجام نشد.");
                return;
            }
            UiMessage.Info("فاکتور با موفقیت ویرایش شد.");
            DialogResult = true;
        }
        finally { SaveButton.IsEnabled = true; }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}