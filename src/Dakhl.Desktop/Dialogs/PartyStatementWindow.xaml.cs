using System.Windows;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class PartyStatementWindow : Window
{
    private readonly int _partyId;
    private Party? _party;
    private List<LedgerRow> _rows = new();
    private List<LedgerRow> _sourceRows = new();

    public PartyStatementWindow(int partyId)
    {
        InitializeComponent();
        _partyId = partyId;
        var today = DateTime.Today;
        ToPicker.SelectedDate = today;
        FromPicker.SelectedDate = StartOfPersianYear(today);
        Loaded += async (_, _) => await LoadPartyAsync();
    }

    private async Task LoadPartyAsync()
    {
        _party = await AppServices.Parties.GetByIdAsync(_partyId);
        if (_party is null)
        {
            UiMessage.Error("شخص مورد نظر یافت نشد.");
            Close();
            return;
        }

        HeaderTitle.Text = FaText.Digits("صورت‌حساب " + _party.Name);
        HeaderSubtitle.Text = FaText.Digits($"{_party.TypeName} · کد {_party.Code} · تلفن {_party.Mobile ?? _party.Phone ?? "—"}");
        await LoadStatementAsync();
    }

    private async Task LoadStatementAsync()
    {
        var from = FromPicker.SelectedDate ?? StartOfPersianYear(DateTime.Today);
        var to = ToPicker.SelectedDate ?? DateTime.Today;
        if (from > to) (from, to) = (to, from);

        _sourceRows = await AppServices.Parties.GetStatementAsync(_partyId, from, to);
        _rows = _sourceRows.AsEnumerable().Reverse().ToList();
        LedgerGrid.ItemsSource = _rows;
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var periodRows = _sourceRows.Where(r => r.EntryNumber != "—").ToList();
        var debit = periodRows.Sum(r => r.Debit);
        var credit = periodRows.Sum(r => r.Credit);
        var closing = _sourceRows.LastOrDefault()?.Balance ?? 0m;

        DebitText.Text = UiFormat.MoneyWithUnit(debit);
        CreditText.Text = UiFormat.MoneyWithUnit(credit);
        ClosingText.Text = UiFormat.MoneyWithUnit(Math.Abs(closing));
        if (closing > 0)
        {
            StatusText.Text = "بدهکار";
            StatusText.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
        }
        else if (closing < 0)
        {
            StatusText.Text = "بستانکار";
            StatusText.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
        }
        else
        {
            StatusText.Text = "تسویه";
            StatusText.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
        }
    }

    private async void Apply_Click(object sender, RoutedEventArgs e) => await LoadStatementAsync();

    private async void Today_Click(object sender, RoutedEventArgs e)
    {
        FromPicker.SelectedDate = DateTime.Today;
        ToPicker.SelectedDate = DateTime.Today;
        await LoadStatementAsync();
    }

    private async void ThisYear_Click(object sender, RoutedEventArgs e)
    {
        FromPicker.SelectedDate = StartOfPersianYear(DateTime.Today);
        ToPicker.SelectedDate = DateTime.Today;
        await LoadStatementAsync();
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        var periodRows = _sourceRows.Where(r => r.EntryNumber != "—").ToList();
        var doc = ReportDocumentBuilder.Ledger(
            "صورت‌حساب طرف حساب",
            $"{_party?.Name} — از {UiFormat.Date(FromPicker.SelectedDate ?? DateTime.Today)} تا {UiFormat.Date(ToPicker.SelectedDate ?? DateTime.Today)}",
            _rows, periodRows.Sum(r => r.Debit), periodRows.Sum(r => r.Credit), _sourceRows.LastOrDefault()?.Balance ?? 0);
        new PrintPreviewWindow(doc, FaText.Digits("صورت‌حساب " + (_party?.Name ?? ""))) { Owner = this }.ShowDialog();
    }

    private static DateTime StartOfPersianYear(DateTime date)
    {
        var cal = new System.Globalization.PersianCalendar();
        return cal.ToDateTime(cal.GetYear(date), 1, 1, 0, 0, 0, 0);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
