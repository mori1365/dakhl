using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Views;

public partial class PartiesView : UserControl, IRefreshablePage
{
    private List<Party> _all = new();

    public PartiesView()
    {
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        _all = await AppServices.Parties.GetAllAsync(null, true);
        TotalCountText.Text = UiFormat.Number(_all.Count(x => x.IsActive));
        CustomerCountText.Text = UiFormat.Number(_all.Count(x => x.IsActive && x.Type is PartyType.Customer or PartyType.Both));
        ReceivableText.Text = UiFormat.Money(_all.Sum(x => x.Receivable));
        PayableText.Text = UiFormat.Money(_all.Sum(x => x.Payable));
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (PartiesGrid is null || EmptyPanel is null) return;

        var search = Search.Text?.Trim() ?? "";
        var type = TypeFilter.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var parsed)
            ? parsed : 0;

        var filtered = _all.Where(p => p.IsActive)
            .Where(p => type == 0 || (int)p.Type == type)
            .Where(p => search.Length == 0
                || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || p.Code.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (p.Mobile?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (p.Phone?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();

        PartiesGrid.ItemsSource = filtered;
        EmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PartyEditorWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var dialog = new PartyEditorWindow(id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var party = _all.FirstOrDefault(x => x.Id == id);
        if (party is null || !UiMessage.Confirm($"شخص «{party.Name}» حذف شود؟")) return;
        var result = await AppServices.Parties.DeleteAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف شخص انجام نشد.");
            return;
        }
        UiMessage.Info("شخص حذف شد.");
        await RefreshAsync();
    }

    private void Statement_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var dialog = new PartyStatementWindow(id) { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();
    }

    private async void PartiesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PartiesGrid.SelectedItem is not Party party) return;
        var dialog = new PartyEditorWindow(party.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
}
