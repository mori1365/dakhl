using System.Windows;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class RecurringInvoiceEditWindow : Window
{
    private readonly RecurringInvoice _template;

    public RecurringInvoiceEditWindow(RecurringInvoice template)
    {
        InitializeComponent();
        _template = template;
        SubtitleText.Text = FaText.Digits(template.Summary);
        TitleBox.Text = FaText.Digits(template.Title);
        IntervalBox.Text = FaText.Number(template.IntervalMonths);
        NextDatePicker.SelectedDate = template.NextDate;
        ActiveCheck.IsChecked = template.IsActive;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TitleBox.Text))
        {
            UiMessage.Error("عنوان الگو را وارد کنید.");
            return;
        }
        if (!UiFormat.TryParseInt(IntervalBox.Text, out var interval) || interval < 1 || interval > 120)
        {
            UiMessage.Error("فاصله تکرار باید عددی بین ۱ تا ۱۲۰ ماه باشد.");
            return;
        }
        if (NextDatePicker.SelectedDate is not DateTime next)
        {
            UiMessage.Error("تاریخ اجرای بعدی را انتخاب کنید.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            _template.Title = FaText.NormalizeDigits(TitleBox.Text).Trim();
            _template.IntervalMonths = interval;
            _template.NextDate = next.Date;
            _template.IsActive = ActiveCheck.IsChecked == true;
            var result = await AppServices.Recurring.SaveAsync(_template);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ذخیره تغییرات ناموفق بود.");
                return;
            }
            UiMessage.Info("تغییرات الگوی تکرار ذخیره شد.");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ذخیره تغییرات با خطا مواجه شد:\n" + ex.Message);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
