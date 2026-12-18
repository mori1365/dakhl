using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Views;

public partial class AccountingView : UserControl, IRefreshablePage
{
    private List<Account> _accounts = new();
    private List<JournalEntry> _journals = new();

    public AccountingView()
    {
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        try
        {
            var accountsTask = AppServices.Accounts.GetAllAsync();
            var journalsTask = AppServices.Journals.GetAllAsync();
            var sheetTask = AppServices.Accounts.GetBalanceSheetAsync(DateTime.Today);
            await Task.WhenAll(accountsTask, journalsTask, sheetTask);
            _accounts = await accountsTask;
            _journals = await journalsTask;
            var sheet = await sheetTask;

            AssetsText.Text = UiFormat.Money(sheet.Assets);
            LiabilitiesText.Text = UiFormat.Money(sheet.Liabilities);
            EquityText.Text = UiFormat.Money(sheet.Equity + sheet.Profit);
            CountText.Text = $"{UiFormat.Number(_accounts.Count)} / {UiFormat.Number(_journals.Count)}";
            ApplyAccountFilter();
            ApplyJournalFilter();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات حسابداری با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private void ApplyAccountFilter()
    {
        if (AccountsGrid is null || AccountCountText is null) return;

        var search = FaText.NormalizeDigits(AccountSearch.Text?.Trim() ?? "");
        var type = AccountTypeFilter.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var value) ? value : 0;
        var filtered = _accounts
            .Where(a => type == 0 || (int)a.Type == type)
            .Where(a => search.Length == 0
                || a.Code.Contains(search, StringComparison.OrdinalIgnoreCase)
                || a.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();
        AccountsGrid.ItemsSource = filtered;
        AccountCountText.Text = $"نمایش {UiFormat.Number(filtered.Count)} از {UiFormat.Number(_accounts.Count)} حساب";
        if (AccountsEmptyPanel is not null)
            AccountsEmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyJournalFilter()
    {
        if (JournalsGrid is null || JournalCountText is null) return;

        var search = FaText.NormalizeDigits(JournalSearch.Text?.Trim() ?? "");
        var source = JournalSourceFilter.SelectedItem is ComboBoxItem { Tag: string st } && int.TryParse(st, out var s) ? s : 0;
        var status = JournalStatusFilter.SelectedItem is ComboBoxItem { Tag: string xt } && int.TryParse(xt, out var x) ? x : 0;
        var from = JournalFromPicker.SelectedDate?.Date;
        var to = JournalToPicker.SelectedDate?.Date;

        var filtered = _journals
            .Where(j => source == 0 || (int)j.Source == source)
            .Where(j => status == 0 || (int)j.Status == status)
            .Where(j => from is null || j.EntryDate.Date >= from)
            .Where(j => to is null || j.EntryDate.Date <= to)
            .Where(j => search.Length == 0
                || j.Number.Contains(search, StringComparison.OrdinalIgnoreCase)
                || j.Description.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();
        JournalsGrid.ItemsSource = filtered;
        JournalCountText.Text = $"نمایش {UiFormat.Number(filtered.Count)} از {UiFormat.Number(_journals.Count)} سند";
        if (JournalsEmptyPanel is not null)
            JournalsEmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Account? SelectedAccount => AccountsGrid.SelectedItem as Account;
    private JournalEntry? SelectedJournal => JournalsGrid.SelectedItem as JournalEntry;

    private async void ContextEditAccount_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedAccount is not { } a) return;
        var dialog = new AccountEditorWindow(a.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }
    private void ContextLedger_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedAccount is not { } a) return;
        new LedgerWindow(a.Id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
    private async void ContextViewJournal_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedJournal is not { } j) return;
        new JournalViewWindow(j.Id) { Owner = Window.GetWindow(this) }.ShowDialog();
        await RefreshAsync();
    }
    private async void ContextDeleteJournal_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedJournal is not { } j) return;
        if (!UiMessage.Confirm($"سند {j.Number} حذف شود؟")) return;
        var result = await AppServices.Journals.DeleteAsync(j.Id);
        if (!result.Success) { UiMessage.Error(result.Error ?? "حذف سند ناموفق بود."); return; }
        UiMessage.Info("سند حذف شد.");
        await RefreshAsync();
    }
    private async void ContextReverseJournal_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedJournal is not { } j) return;
        if (!UiMessage.Confirm("یک سند برگشتی برای این سند ثبت شود؟")) return;
        var result = await AppServices.Journals.ReverseAsync(j.Id, DateTime.Today);
        if (!result.Success) { UiMessage.Error(result.Error ?? "برگشت سند ناموفق بود."); return; }
        UiMessage.Info("سند برگشتی ثبت شد.");
        await RefreshAsync();
    }
    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private void AccountSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyAccountFilter();
    private void AccountFilter_Changed(object sender, SelectionChangedEventArgs e) => ApplyAccountFilter();
    private void JournalSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyJournalFilter();
    private void JournalFilter_Changed(object sender, SelectionChangedEventArgs e) => ApplyJournalFilter();
    private void JournalDate_Changed(object sender, SelectionChangedEventArgs e) => ApplyJournalFilter();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task ShowDialogAsync(Window dialog)
    {
        dialog.Owner = Window.GetWindow(this);
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void NewAccount_Click(object sender, RoutedEventArgs e) =>
        await ShowDialogAsync(new AccountEditorWindow());

    private async void EditAccount_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        await ShowDialogAsync(new AccountEditorWindow(id));
    }

    private async void DeleteAccount_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var account = _accounts.FirstOrDefault(a => a.Id == id);
        if (account is null || !UiMessage.Confirm($"حساب «{account.Code} — {account.Name}» حذف شود؟")) return;
        var result = await AppServices.Accounts.DeleteAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف حساب انجام نشد.");
            return;
        }
        UiMessage.Info("حساب حذف شد.");
        await RefreshAsync();
    }

    private void Ledger_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var window = new LedgerWindow(id) { Owner = Window.GetWindow(this) };
        window.ShowDialog();
    }

    private void AccountsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AccountsGrid.SelectedItem is Account account)
        {
            var window = new AccountEditorWindow(account.Id) { Owner = Window.GetWindow(this) };
            window.ShowDialog();
        }
    }

    private async void NewJournal_Click(object sender, RoutedEventArgs e) =>
        await ShowDialogAsync(new JournalEditorWindow());

    private async void ViewJournal_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        await ShowDialogAsync(new JournalViewWindow(id));
    }

    private void JournalsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (JournalsGrid.SelectedItem is JournalEntry entry)
        {
            var window = new JournalViewWindow(entry.Id) { Owner = Window.GetWindow(this) };
            window.ShowDialog();
        }
    }

    private async void DeleteJournal_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var entry = _journals.FirstOrDefault(j => j.Id == id);
        if (entry is null || !UiMessage.Confirm($"سند {entry.Number} حذف شود؟")) return;
        var result = await AppServices.Journals.DeleteAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف سند انجام نشد.");
            return;
        }
        UiMessage.Info("سند حذف شد.");
        await RefreshAsync();
    }

    private async void ReverseJournal_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        if (!UiMessage.Confirm("سند برگشت خورده و سند معکوس ایجاد شود؟")) return;
        try
        {
            var result = await AppServices.Journals.ReverseAsync(id, DateTime.Today);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "برگشت سند انجام نشد.");
                return;
            }
            UiMessage.Info("سند با موفقیت برگشت خورد.");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("برگشت سند با خطا مواجه شد:\n" + ex.Message);
        }
    }
}
