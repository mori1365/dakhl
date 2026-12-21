using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Microsoft.Win32;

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

        var search = FaText.NormalizeDigits(Search.Text?.Trim() ?? "");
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

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageParties)) return;
        var dialog = new OpenFileDialog
        {
            Filter = "فایل CSV (*.csv)|*.csv",
            Title = "ورود گروهی اشخاص"
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var (headers, rows) = CsvImport.Read(dialog.FileName);
            if (rows.Count == 0)
            {
                UiMessage.Info("فایل انتخاب‌شده ردیف داده‌ای ندارد.");
                return;
            }

            var nameIndex = CsvImport.IndexOf(headers, "name", "نام");
            if (nameIndex < 0)
            {
                UiMessage.Error("ستون «name» (نام شخص) در فایل یافت نشد.");
                return;
            }

            var codeIndex = CsvImport.IndexOf(headers, "code", "کد");
            var typeIndex = CsvImport.IndexOf(headers, "type", "نوع");
            var nationalIndex = CsvImport.IndexOf(headers, "national_id", "national", "کد ملی");
            var economicIndex = CsvImport.IndexOf(headers, "economic_code", "economic", "کد اقتصادی");
            var phoneIndex = CsvImport.IndexOf(headers, "phone", "تلفن");
            var mobileIndex = CsvImport.IndexOf(headers, "mobile", "موبایل");
            var emailIndex = CsvImport.IndexOf(headers, "email", "ایمیل");
            var addressIndex = CsvImport.IndexOf(headers, "address", "آدرس");
            var postalIndex = CsvImport.IndexOf(headers, "postal_code", "postal", "کد پستی");
            var creditIndex = CsvImport.IndexOf(headers, "credit_limit", "credit", "سقف اعتبار");
            var openingIndex = CsvImport.IndexOf(headers, "opening_balance", "opening", "مانده اولیه");
            var activeIndex = CsvImport.IndexOf(headers, "is_active", "active", "فعال");
            var notesIndex = CsvImport.IndexOf(headers, "notes", "توضیحات");

            var saved = 0;
            var failed = 0;
            var firstError = "";
            foreach (var row in rows)
            {
                var name = CsvImport.Text(row, nameIndex);
                if (string.IsNullOrWhiteSpace(name))
                {
                    failed++;
                    continue;
                }

                var typeText = CsvImport.Text(row, typeIndex).ToLowerInvariant();
                var party = new Party
                {
                    Code = CsvImport.Text(row, codeIndex),
                    Name = name,
                    Type = ParsePartyType(typeText),
                    NationalId = CsvImport.Text(row, nationalIndex),
                    EconomicCode = CsvImport.Text(row, economicIndex),
                    Phone = CsvImport.Text(row, phoneIndex),
                    Mobile = CsvImport.Text(row, mobileIndex),
                    Email = CsvImport.Text(row, emailIndex),
                    Address = CsvImport.Text(row, addressIndex),
                    PostalCode = CsvImport.Text(row, postalIndex),
                    CreditLimit = CsvImport.Amount(row, creditIndex),
                    OpeningBalance = CsvImport.Amount(row, openingIndex),
                    IsActive = CsvImport.Bool(row, activeIndex, true),
                    Notes = CsvImport.Text(row, notesIndex)
                };

                var result = await AppServices.Parties.SaveAsync(party);
                if (result.Success) saved++;
                else
                {
                    failed++;
                    if (firstError.Length == 0) firstError = $"{name}: {result.Error}";
                }
            }

            await RefreshAsync();
            var message = $"{UiFormat.Number(saved)} شخص با موفقیت وارد شد.";
            if (failed > 0) message += $"\n{UiFormat.Number(failed)} ردیف وارد نشد." + (firstError.Length > 0 ? "\nنمونه خطا: " + firstError : "");
            UiMessage.Info(message, "ورود CSV");
        }
        catch (Exception ex)
        {
            UiMessage.Error("خواندن فایل CSV ناموفق بود:\n" + ex.Message);
        }
    }

    private static PartyType ParsePartyType(string value) => value switch
    {
        "2" or "supplier" or "تامین‌کننده" or "تامین کننده" => PartyType.Supplier,
        "3" or "both" or "مشتری و تامین‌کننده" => PartyType.Both,
        "4" or "employee" or "پرسنل" or "کارمند" => PartyType.Employee,
        "5" or "shareholder" or "سهامدار" => PartyType.Shareholder,
        "6" or "other" or "سایر" => PartyType.Other,
        _ => PartyType.Customer
    };

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageParties)) return;
        var dialog = new PartyEditorWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageParties)) return;
        if (sender is not Button { Tag: int id }) return;
        var dialog = new PartyEditorWindow(id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageParties)) return;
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

    private Party? SelectedParty => PartiesGrid.SelectedItem as Party;
    private async void ContextEdit_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageParties)) return;
        if (SelectedParty is not { } p) return;
        var dialog = new PartyEditorWindow(p.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }
    private void ContextStatement_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedParty is not { } p) return;
        new PartyStatementWindow(p.Id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
    private async void ContextDelete_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageParties)) return;
        if (SelectedParty is not { } p) return;
        if (!UiMessage.Confirm($"طرف حساب «{p.Name}» حذف شود؟")) return;
        var result = await AppServices.Parties.DeleteAsync(p.Id);
        if (!result.Success) { UiMessage.Error(result.Error ?? "حذف ناموفق بود."); return; }
        UiMessage.Info("طرف حساب حذف شد.");
        await RefreshAsync();
    }
    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
}
