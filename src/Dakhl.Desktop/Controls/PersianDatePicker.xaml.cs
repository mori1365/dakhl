using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Controls;

/// <summary>
/// A fully local Jalali (Persian) date picker. The public surface intentionally
/// mirrors the parts of WPF's DatePicker used by the application.
/// </summary>
public partial class PersianDatePicker : UserControl
{
    private static readonly PersianCalendar Calendar = new();

    private static readonly string[] MonthNames =
    {
        "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور",
        "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند"
    };

    private static readonly (string Short, string Full)[] WeekDays =
    {
        ("ش", "شنبه"), ("ی", "یک‌شنبه"), ("د", "دوشنبه"), ("س", "سه‌شنبه"),
        ("چ", "چهارشنبه"), ("پ", "پنج‌شنبه"), ("ج", "جمعه")
    };

    private int _displayYear;
    private int _displayMonth;
    private bool _syncing;

    public PersianDatePicker()
    {
        InitializeComponent();
        BuildWeekHeader();
        ShowMonth(DateTime.Today);
        SyncText();
    }

    public static readonly DependencyProperty SelectedDateProperty = DependencyProperty.Register(
        nameof(SelectedDate),
        typeof(DateTime?),
        typeof(PersianDatePicker),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnSelectedDateChanged));

    public DateTime? SelectedDate
    {
        get => (DateTime?)GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value?.Date);
    }

    public event SelectionChangedEventHandler? SelectedDateChanged;

    public bool IsDropDownOpen
    {
        get => CalendarPopup.IsOpen;
        set => CalendarPopup.IsOpen = value;
    }

    private static void OnSelectedDateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (PersianDatePicker)d;
        picker.SyncText();
        picker.SelectedDateChanged?.Invoke(picker,
            new SelectionChangedEventArgs(Selector.SelectionChangedEvent, Array.Empty<object>(), new object[] { picker }));
    }

    private void BuildWeekHeader()
    {
        WeekHeaderGrid.Children.Clear();
        foreach (var day in WeekDays)
        {
            WeekHeaderGrid.Children.Add(new TextBlock
            {
                Text = day.Short,
                ToolTip = day.Full,
                FontFamily = (FontFamily)FindResource("AppFont"),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("MutedBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 3)
            });
        }
    }

    private void ShowMonth(DateTime date)
    {
        _displayYear = Calendar.GetYear(date);
        _displayMonth = Calendar.GetMonth(date);
        RenderMonth();
    }

    private void RenderMonth()
    {
        if (DaysGrid is null) return;

        MonthTitleText.Text = MonthNames[_displayMonth - 1] + " " + _displayYear.ToString(CultureInfo.InvariantCulture);
        DaysGrid.Children.Clear();

        var first = Calendar.ToDateTime(_displayYear, _displayMonth, 1, 0, 0, 0, 0);
        var offset = ((int)first.DayOfWeek + 1) % 7; // Saturday is the first column in RTL.
        var daysInMonth = Calendar.GetDaysInMonth(_displayYear, _displayMonth);
        var today = DateTime.Today;

        for (var i = 0; i < 42; i++)
        {
            var date = first.AddDays(i - offset).Date;
            var inMonth = Calendar.GetMonth(date) == _displayMonth && Calendar.GetYear(date) == _displayYear;
            var selected = SelectedDate?.Date == date;
            var isToday = date == today;

            var button = new Button
            {
                Content = Calendar.GetDayOfMonth(date).ToString(CultureInfo.InvariantCulture),
                Tag = date,
                Style = (Style)FindResource("DayButtonStyle"),
                Background = selected ? (Brush)FindResource("PrimaryBrush") : Brushes.Transparent,
                Foreground = selected
                    ? Brushes.White
                    : inMonth ? (Brush)FindResource("TextBrush") : (Brush)FindResource("MutedBrush"),
                BorderBrush = isToday && !selected ? (Brush)FindResource("PrimaryBrush") : Brushes.Transparent,
                FontWeight = selected || isToday ? FontWeights.Bold : FontWeights.Normal,
                ToolTip = UiFormat.DateLong(date)
            };
            button.Click += DayButton_Click;
            DaysGrid.Children.Add(button);
        }
    }

    private void DayButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DateTime date }) return;
        SelectedDate = date.Date;
        CalendarPopup.IsOpen = false;
    }

    private void SyncText()
    {
        if (DateText is null) return;

        _syncing = true;
        try
        {
            DateText.Text = SelectedDate is DateTime date ? UiFormat.Date(date) : string.Empty;
        }
        finally
        {
            _syncing = false;
        }

        if (SelectedDate is DateTime selected)
            ShowMonth(selected);
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        TryCommitText();
        if (!CalendarPopup.IsOpen)
            ShowMonth(SelectedDate ?? DateTime.Today);
        CalendarPopup.IsOpen = !CalendarPopup.IsOpen;
    }

    private void PrevMonth_Click(object sender, RoutedEventArgs e)
    {
        var current = Calendar.ToDateTime(_displayYear, _displayMonth, 1, 0, 0, 0, 0);
        ShowMonth(Calendar.AddMonths(current, -1));
    }

    private void NextMonth_Click(object sender, RoutedEventArgs e)
    {
        var current = Calendar.ToDateTime(_displayYear, _displayMonth, 1, 0, 0, 0, 0);
        ShowMonth(Calendar.AddMonths(current, 1));
    }

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        SelectedDate = DateTime.Today;
        CalendarPopup.IsOpen = false;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        SelectedDate = null;
        CalendarPopup.IsOpen = false;
    }

    private void DateText_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        InputBorder.BorderBrush = (Brush)FindResource("PrimaryBrush");
        DateText.ToolTip = "تاریخ را به شکل ۱۴۰۵/۰۹/۱۳ وارد کنید یا از تقویم انتخاب کنید.";
    }

    private void DateText_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!CalendarPopup.IsOpen) TryCommitText();
        InputBorder.BorderBrush = (Brush)FindResource("BorderBrush");
    }

    private void DateText_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TryCommitText();
            CalendarPopup.IsOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SyncText();
            CalendarPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void TryCommitText()
    {
        if (_syncing) return;

        var text = DateText.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            if (SelectedDate is not null)
                SelectedDate = null;
            else
                SyncText();
            return;
        }

        if (TryParse(text, out var date))
        {
            SelectedDate = date.Date;
            SyncText();
        }
        else
        {
            SyncText();
        }
    }

    private static bool TryParse(string text, out DateTime date)
    {
        date = default;

        var chars = text.Select(ch => ch switch
        {
            '۰' => '0', '۱' => '1', '۲' => '2', '۳' => '3', '۴' => '4',
            '۵' => '5', '۶' => '6', '۷' => '7', '۸' => '8', '۹' => '9',
            '٠' => '0', '١' => '1', '٢' => '2', '٣' => '3', '٤' => '4',
            '٥' => '5', '٦' => '6', '٧' => '7', '٨' => '8', '٩' => '9',
            '\u200e' => ' ', '\u200f' => ' ', '\u202a' => ' ', '\u202b' => ' ', '\u202c' => ' ',
            _ => ch
        }).ToArray();

        var normalized = new string(chars)
            .Replace('-', '/')
            .Replace('.', '/')
            .Replace('\\', '/')
            .Replace(',', '/')
            .Trim();

        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1 && parts[0].Length == 8)
        {
            parts = new[] { parts[0][..4], parts[0].Substring(4, 2), parts[0].Substring(6, 2) };
        }

        if (parts.Length != 3) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var year)) return false;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var month)) return false;
        if (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var day)) return false;

        if (year < 1 || year > 9377 || month is < 1 or > 12) return false;
        if (day < 1 || day > Calendar.GetDaysInMonth(year, month)) return false;

        date = Calendar.ToDateTime(year, month, day, 0, 0, 0, 0);
        return true;
    }
}
