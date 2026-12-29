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

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "ورود چک از فایل",
            Filter = "فایل‌های چک (*.csv;*.xlsx)|*.csv;*.xlsx|CSV (*.csv)|*.csv|Excel (*.xlsx)|*.xlsx|همه فایل‌ها (*.*)|*.*"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        try
        {
            var ext = System.IO.Path.GetExtension(dialog.FileName);
            var (headers, rows) = string.Equals(ext, ".xlsx", StringComparison.OrdinalIgnoreCase)
                ? XlsxImport.Read(dialog.FileName)
                : CsvImport.Read(dialog.FileName);
            if (rows.Count == 0) { UiMessage.Error("فایل خالی است."); return; }

            int Col(params string[] names) => CsvImport.IndexOf(headers, names);
            var cNumber = Col("number", "شماره", "شماره چک");
            var cParty = Col("party", "party_name", "طرف حساب", "نام طرف حساب");
            var cDir = Col("direction", "نوع", "جهت");
            var cAmount = Col("amount", "مبلغ");
            var cDue = Col("due_date", "due", "سررسید", "تاریخ سررسید");
            var cIssue = Col("issue_date", "issue", "تاریخ صدور");
            var cBank = Col("bank_name", "bank", "بانک", "نام بانک");
            var cSerial = Col("serial", "سریال");
            var cAccount = Col("account_number", "account", "شماره حساب");
            var cGuarantee = Col("is_guarantee", "guarantee", "ضمانتی");
            var cDesc = Col("description", "desc", "توضیحات");

            if (cNumber < 0 || cAmount < 0 || cBank < 0)
            {
                UiMessage.Error("فایل باید حداقل ستون‌های شماره، مبلغ و نام بانک را داشته باشد.");
                return;
            }

            var parties = await AppServices.Parties.GetAllAsync();
            var ok = 0; var fail = 0; var errors = new List<string>();
            foreach (var row in rows)
            {
                try
                {
                    var number = CsvImport.Text(row, cNumber);
                    var bank = CsvImport.Text(row, cBank);
                    var amount = CsvImport.Amount(row, cAmount);
                    if (string.IsNullOrWhiteSpace(number) || string.IsNullOrWhiteSpace(bank) || amount <= 0) { fail++; continue; }

                    var partyName = CsvImport.Text(row, cParty);
                    var party = parties.FirstOrDefault(p => string.Equals(p.Name, partyName, StringComparison.OrdinalIgnoreCase))
                                ?? parties.FirstOrDefault(p => p.Name.Contains(partyName, StringComparison.OrdinalIgnoreCase));
                    if (party is null) { fail++; errors.Add($"طرف حساب پیدا نشد: {partyName}"); continue; }

                    var dirText = CsvImport.Text(row, cDir);
                    var direction = dirText.Contains("پرداخت") || dirText.Equals("2") || dirText.Equals("issued", StringComparison.OrdinalIgnoreCase)
                        ? ChequeDirection.Issued : ChequeDirection.Received;
                    var due = DateTime.TryParse(CsvImport.Text(row, cDue), out var d1) ? d1 : DateTime.Today;
                    var issue = DateTime.TryParse(CsvImport.Text(row, cIssue), out var d2) ? d2 : due;

                    var cheque = new Cheque
                    {
                        Number = FaText.NormalizeDigits(number),
                        Serial = string.IsNullOrWhiteSpace(CsvImport.Text(row, cSerial)) ? null : FaText.NormalizeDigits(CsvImport.Text(row, cSerial)),
                        Direction = direction,
                        PartyId = party.Id,
                        BankName = FaText.NormalizeDigits(bank),
                        AccountNumber = string.IsNullOrWhiteSpace(CsvImport.Text(row, cAccount)) ? null : FaText.NormalizeDigits(CsvImport.Text(row, cAccount)),
                        Amount = amount,
                        IssueDate = issue,
                        DueDate = due,
                        Description = string.IsNullOrWhiteSpace(CsvImport.Text(row, cDesc)) ? null : CsvImport.Text(row, cDesc),
                        IsGuarantee = CsvImport.Bool(row, cGuarantee, false)
                    };
                    var result = await AppServices.Cheques.SaveManualAsync(cheque);
                    if (result.Success) ok++; else { fail++; errors.Add(result.Error ?? number); }
                }
                catch (Exception ex) { fail++; errors.Add(ex.Message); }
            }

            UiMessage.Info($"ورود چک انجام شد.\nموفق: {ok}\nناموفق: {fail}" + (errors.Count > 0 ? "\n\n" + string.Join("\n", errors.Take(8)) : ""));
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("خواندن فایل ناموفق بود:\n" + ex.Message);
        }
    }
}
