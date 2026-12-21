using System.Windows;
using System.Windows.Controls;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Views;

public partial class ChequesView : UserControl, IRefreshablePage
{
    private List<Cheque> _all = new();

    public ChequesView()
    {
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        _all = await AppServices.Cheques.GetAllAsync();
        var summary = await AppServices.Cheques.GetSummaryAsync();
        ReceivedCountText.Text = UiFormat.Number(summary.ReceivedPendingCount);
        ReceivedAmountText.Text = UiFormat.Money(summary.ReceivedPendingAmount);
        IssuedCountText.Text = UiFormat.Number(summary.IssuedPendingCount);
        IssuedAmountText.Text = UiFormat.Money(summary.IssuedPendingAmount);
        OverdueCountText.Text = UiFormat.Number(summary.OverdueCount);
        OverdueAmountText.Text = UiFormat.Money(_all.Where(c => c.IsOverdue).Sum(c => c.Amount));
        ClearedText.Text = UiFormat.Money(summary.ClearedAmount);
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (ChequesGrid is null || EmptyPanel is null) return;

        var search = FaText.NormalizeDigits(Search.Text?.Trim() ?? "");
        var direction = DirectionFilter.SelectedItem is ComboBoxItem { Tag: string dt } && int.TryParse(dt, out var d) ? d : 0;
        var status = StatusFilter.SelectedItem is ComboBoxItem { Tag: string st } && int.TryParse(st, out var s) ? s : 0;

        var filtered = _all
            .Where(c => direction == 0 || (int)c.Direction == direction)
            .Where(c => status == 0 || (int)c.Status == status)
            .Where(c => search.Length == 0
                || c.Number.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (c.Serial?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || c.BankName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || c.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (c.InvoiceNumber?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();

        ChequesGrid.ItemsSource = filtered;
        EmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private Cheque? SelectedCheque => ChequesGrid.SelectedItem as Cheque;
    private async void ContextSettle_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageCheques)) return;
        if (SelectedCheque is not { } cheque) return;
        var dialog = new ChequeSettlementWindow(cheque) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }
    private async void ContextBounce_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageCheques)) return;
        if (SelectedCheque is not { } cheque) return;
        var prompt = new TextPromptWindow("علت برگشت چک", "علت برگشت را برای پیگیری وارد کنید.", "علت برگشت") { Owner = Window.GetWindow(this) };
        if (prompt.ShowDialog() != true) return;
        if (!UiMessage.Confirm($"چک {cheque.Number} به مبلغ {UiFormat.Money(cheque.Amount)} برگشت بخورد؟")) return;
        var result = await AppServices.Cheques.BounceAsync(cheque.Id, prompt.Value);
        if (!result.Success) { UiMessage.Error(result.Error ?? "ثبت برگشت ناموفق بود."); return; }
        UiMessage.Info("وضعیت چک به برگشتی تغییر کرد.");
        await RefreshAsync();
    }
    private async void ContextDelete_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageCheques)) return;
        if (SelectedCheque is not { } cheque) return;
        if (!UiMessage.Confirm($"چک {cheque.Number} حذف شود؟")) return;
        var result = await AppServices.Cheques.DeleteAsync(cheque.Id);
        if (!result.Success) { UiMessage.Error(result.Error ?? "حذف چک ناموفق بود."); return; }
        UiMessage.Info("چک حذف شد.");
        await RefreshAsync();
    }
    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private void ContextPrint_Click(object sender, RoutedEventArgs e) => PrintSelected();
    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var cheque = _all.FirstOrDefault(c => c.Id == id);
        if (cheque is not null) PrintCheque(cheque);
    }
    private void PrintSelected()
    {
        if (SelectedCheque is not { } cheque) return;
        PrintCheque(cheque);
    }
    private async void PrintCheque(Cheque cheque)
    {
        try
        {
            var settings = await AppServices.Maintenance.GetSettingsAsync();
            var doc = ReportDocumentBuilder.ChequeDocument(cheque,
                companyName: settings.GetValueOrDefault("company_name"),
                phone: settings.GetValueOrDefault("company_phone"),
                address: settings.GetValueOrDefault("company_address"),
                logo: BrandingStore.Load(settings.GetValueOrDefault("company_logo")));
            new PrintPreviewWindow(doc, FaText.Digits("برگه چک " + cheque.Number)) { Owner = Window.GetWindow(this) }.ShowDialog();
        }
        catch (Exception ex)
        {
            UiMessage.Error("ساخت برگه چاپ چک ناموفق بود:\n" + ex.Message);
        }
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void NewManual_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageCheques)) return;
        var dialog = new ChequeEditorWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageCheques)) return;
        if (sender is not Button { Tag: int id }) return;
        var cheque = _all.FirstOrDefault(c => c.Id == id);
        if (cheque is null) return;
        var dialog = new ChequeSettlementWindow(cheque) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Bounce_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageCheques)) return;
        if (sender is not Button { Tag: int id }) return;
        var cheque = _all.FirstOrDefault(c => c.Id == id);
        if (cheque is null) return;
        var prompt = new TextPromptWindow("علت برگشت چک", "در صورت نیاز علت برگشت را وارد کنید.", "ثبت برگشت")
        {
            Owner = Window.GetWindow(this)
        };
        if (prompt.ShowDialog() != true) return;
        if (!UiMessage.Confirm($"چک {cheque.Number} به مبلغ {UiFormat.Money(cheque.Amount)} برگشت بخورد؟")) return;
        var result = await AppServices.Cheques.BounceAsync(cheque.Id, prompt.Value);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "ثبت برگشت چک انجام نشد.");
            return;
        }
        UiMessage.Info("برگشت چک ثبت شد.");
        await RefreshAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageCheques)) return;
        if (sender is not Button { Tag: int id }) return;
        var dialog = new ChequeEditorWindow(id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private void Related_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        new RelatedRecordsWindow("cheque", id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageCheques)) return;
        if (sender is not Button { Tag: int id }) return;
        var cheque = _all.FirstOrDefault(c => c.Id == id);
        if (cheque is null || !UiMessage.Confirm($"چک {cheque.Number} حذف شود؟")) return;
        var result = await AppServices.Cheques.DeleteAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف چک انجام نشد.");
            return;
        }
        UiMessage.Info("چک حذف شد.");
        await RefreshAsync();
    }

    private async void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageCheques)) return;
        if (sender is not Button { Tag: int id }) return;
        var cheque = _all.FirstOrDefault(c => c.Id == id);
        if (cheque is null) return;
        if (!UiMessage.Confirm($"چک {cheque.Number} ابطال شود؟")) return;
        var result = await AppServices.Cheques.CancelAsync(cheque.Id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "ابطال چک انجام نشد.");
            return;
        }
        UiMessage.Info("چک ابطال شد.");
        await RefreshAsync();
    }
}
