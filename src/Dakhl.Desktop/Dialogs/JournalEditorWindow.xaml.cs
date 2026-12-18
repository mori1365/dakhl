using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class JournalEditorWindow : Window
{
    public ObservableCollection<JournalLineDraft> Lines { get; } = new();
    public ObservableCollection<AccountOption> AccountOptions { get; } = new();

    public JournalEditorWindow()
    {
        InitializeComponent();
        DataContext = this;
        LinesList.ItemsSource = Lines;
        DatePicker.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var accounts = await AppServices.Accounts.GetAllAsync();
            foreach (var account in accounts.Where(a => a.IsPostable && a.IsActive).OrderBy(a => a.Code))
                AccountOptions.Add(new AccountOption
                {
                    Id = account.Id,
                    Code = account.Code,
                    Name = account.Name,
                    Display = FaText.Digits($"{account.Code} — {account.Name}")
                });
            AddLine();
            AddLine();
            Recalc();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری حساب‌ها با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private void AddLine() => Lines.Add(new JournalLineDraft
    {
        AccountId = AccountOptions.FirstOrDefault()?.Id ?? 0
    });

    private void AddLine_Click(object sender, RoutedEventArgs e) => AddLine();

    private void RemoveLine_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: JournalLineDraft draft }) Lines.Remove(draft);
        Dispatcher.BeginInvoke(new Action(Recalc));
    }

    private void Amount_Changed(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) Dispatcher.BeginInvoke(new Action(Recalc));
    }

    private void Recalc()
    {
        var debit = Lines.Sum(l => l.Debit);
        var credit = Lines.Sum(l => l.Credit);
        DebitTotalText.Text = UiFormat.MoneyWithUnit(debit);
        CreditTotalText.Text = UiFormat.MoneyWithUnit(credit);
        DifferenceText.Text = UiFormat.MoneyWithUnit(debit - credit);
        DifferenceText.Foreground = (System.Windows.Media.Brush)FindResource(Math.Abs(debit - credit) < 0.01m ? "SuccessBrush" : "DangerBrush");
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (DatePicker.SelectedDate is not DateTime date)
        {
            UiMessage.Error("تاریخ سند را انتخاب کنید.");
            return;
        }
        if (string.IsNullOrWhiteSpace(DescriptionBox.Text))
        {
            UiMessage.Error("شرح سند را وارد کنید.");
            return;
        }
        if (Lines.Count < 2)
        {
            UiMessage.Error("سند باید حداقل دو ردیف داشته باشد.");
            return;
        }
        foreach (var line in Lines)
        {
            if (line.AccountId <= 0)
            {
                UiMessage.Error("حساب همه ردیف‌ها را انتخاب کنید.");
                return;
            }
            if (line.Debit > 0 && line.Credit > 0)
            {
                UiMessage.Error("هر ردیف فقط می‌تواند بدهکار یا بستانکار باشد.");
                return;
            }
        }
        var debit = Lines.Sum(l => l.Debit);
        var credit = Lines.Sum(l => l.Credit);
        if (debit <= 0 || Math.Abs(debit - credit) > 0.009m)
        {
            UiMessage.Error("جمع بدهکار و بستانکار باید برابر و بزرگ‌تر از صفر باشد.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var entry = new JournalEntry
            {
                EntryDate = date,
                Description = FaText.NormalizeDigits(DescriptionBox.Text).Trim(),
                Source = JournalSource.Manual,
                Status = JournalStatus.Posted
            };
            foreach (var line in Lines)
            {
                entry.Lines.Add(new JournalLine
                {
                    AccountId = line.AccountId,
                    Description = string.IsNullOrWhiteSpace(line.Description) ? null : FaText.NormalizeDigits(line.Description).Trim(),
                    Debit = line.Debit,
                    Credit = line.Credit
                });
            }
            var result = await AppServices.Journals.CreateAsync(entry);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ثبت سند انجام نشد.");
                return;
            }
            UiMessage.Info("سند با موفقیت ثبت شد.", "ثبت سند");
            await AppServices.Audit.LogAsync("ایجاد", "journal", result.Value,
                $"سند حسابداری «{entry.Description}» ثبت شد.");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت سند با خطا مواجه شد:\n" + ex.Message);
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

public sealed class JournalLineDraft : INotifyPropertyChanged
{
    private int _accountId;
    private string _description = "";
    private string _debitText = "۰";
    private string _creditText = "۰";

    public int AccountId { get => _accountId; set { _accountId = value; OnPropertyChanged(); } }
    public string Description { get => _description; set { _description = value; OnPropertyChanged(); } }
    public string DebitText { get => _debitText; set { _debitText = value; OnPropertyChanged(); } }
    public string CreditText { get => _creditText; set { _creditText = value; OnPropertyChanged(); } }
    public decimal Debit => UiFormat.ParseAmount(DebitText);
    public decimal Credit => UiFormat.ParseAmount(CreditText);

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
