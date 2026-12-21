using System.Windows;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class RecurringInvoicesWindow : Window
{
    private List<RecurringInvoice> _all = new();

    public RecurringInvoicesWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _all = await AppServices.Recurring.GetAllAsync();
            TemplatesGrid.ItemsSource = _all;
            EmptyPanel.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var active = _all.Count(x => x.IsActive);
            var due = _all.Count(x => x.IsActive && x.NextDate.Date <= DateTime.Today);
            SummaryText.Text = $"{UiFormat.Number(_all.Count)} الگو | فعال: {UiFormat.Number(active)} | سررسید امروز یا قبل: {UiFormat.Number(due)}";
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری الگوهای تکرارشونده ناموفق بود:\n" + ex.Message);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void RunDue_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await AppServices.Recurring.RunDueAsync();
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "اجرای تکرارها ناموفق بود.");
                return;
            }
            UiMessage.Info(result.Value > 0
                ? $"{UiFormat.Number(result.Value)} فاکتور تکرارشونده ثبت شد."
                : "هیچ الگوی سررسیدشده‌ای برای اجرا وجود ندارد.");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("اجرای تکرارها با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: RecurringInvoice template }) return;
        var result = await AppServices.Recurring.SetActiveAsync(template.Id, !template.IsActive);
        if (!result.Success) { UiMessage.Error(result.Error ?? "تغییر وضعیت ناموفق بود."); return; }
        await LoadAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: int id }) return;
        var template = _all.FirstOrDefault(x => x.Id == id);
        if (template is null) return;
        if (!UiMessage.Confirm($"الگوی «{template.Title}» حذف شود؟")) return;
        var result = await AppServices.Recurring.DeleteAsync(id);
        if (!result.Success) { UiMessage.Error(result.Error ?? "حذف الگو ناموفق بود."); return; }
        await LoadAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        RecurringInvoice? template;
        if (sender is FrameworkElement { Tag: int id })
            template = _all.FirstOrDefault(x => x.Id == id);
        else
            template = TemplatesGrid.SelectedItem as RecurringInvoice;
        if (template is null) return;

        var dialog = new RecurringInvoiceEditWindow(template) { Owner = this };
        if (dialog.ShowDialog() == true) await LoadAsync();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
