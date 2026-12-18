using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class LedgerWindow : Window
{
    private readonly int _accountId;
    private List<LedgerRow> _rows = new();
    private string _accountName = "";

    public LedgerWindow(int accountId)
    {
        InitializeComponent();
        _accountId = accountId;
        FromPicker.SelectedDate = new DateTime(PersianDateUtil.Year(DateTime.Today), 1, 1);
        ToPicker.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadAccountsAsync();
    }

    private async Task LoadAccountsAsync()
    {
        try
        {
            var accounts = await AppServices.Accounts.GetAllAsync();
            var options = accounts.Where(a => a.IsPostable).OrderBy(a => a.Code)
                .Select(a => new AccountOption { Id = a.Id, Code = a.Code, Name = a.Name, Display = FaText.Digits($"{a.Code} — {a.Name}") })
                .ToList();
            AccountCombo.ItemsSource = options;
            AccountCombo.SelectedValue = _accountId;
            await LoadAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری دفتر معین با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async Task LoadAsync()
    {
        if (AccountCombo.SelectedValue is not int accountId)
        {
            _rows = new List<LedgerRow>();
            LedgerGrid.ItemsSource = _rows;
            return;
        }
        if (FromPicker.SelectedDate is not DateTime from || ToPicker.SelectedDate is not DateTime to)
        {
            UiMessage.Error("بازه تاریخ را انتخاب کنید.");
            return;
        }
        if (from > to) (from, to) = (to, from);

        try
        {
            var account = await AppServices.Accounts.GetByIdAsync(accountId);
            _accountName = account?.Name ?? "";
            _rows = (await AppServices.Accounts.GetLedgerAsync(accountId, from, to))
                .AsEnumerable().Reverse().ToList();
            LedgerGrid.ItemsSource = _rows;
            var debit = _rows.Sum(r => r.Debit);
            var credit = _rows.Sum(r => r.Credit);
            var balance = _rows.Count > 0 ? _rows[0].Balance : 0;
            DebitText.Text = UiFormat.Money(debit);
            CreditText.Text = UiFormat.Money(credit);
            BalanceText.Text = UiFormat.Money(Math.Abs(balance)) + (balance < 0 ? " (بستانکار)" : "");
            CountText.Text = $"{UiFormat.Number(_rows.Count)} ردیف";
            TitleText.Text = FaText.Digits("دفتر معین — " + _accountName);
            SubtitleText.Text = $"بازه {UiFormat.Date(from)} تا {UiFormat.Date(to)}";
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری دفتر معین با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Load_Click(object sender, RoutedEventArgs e) => await LoadAsync();
    private async void Date_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && AccountCombo.SelectedValue is int) await LoadAsync();
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0)
        {
            UiMessage.Info("ردیفی برای چاپ وجود ندارد.");
            return;
        }
        var debit = _rows.Sum(r => r.Debit);
        var credit = _rows.Sum(r => r.Credit);
        var closing = _rows[0].Balance;
        var doc = ReportDocumentBuilder.Ledger("دفتر معین — " + _accountName,
            $"بازه {UiFormat.Date(FromPicker.SelectedDate ?? DateTime.Today)} تا {UiFormat.Date(ToPicker.SelectedDate ?? DateTime.Today)}",
            _rows, debit, credit, closing);
        new PrintPreviewWindow(doc, "دفتر معین") { Owner = this }.ShowDialog();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
