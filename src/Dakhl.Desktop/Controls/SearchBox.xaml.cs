using System.Windows;
using System.Windows.Controls;

namespace Dakhl.Desktop.Controls;

public partial class SearchBox : UserControl
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(SearchBox),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnTextChanged));
    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.Register(nameof(Placeholder), typeof(string), typeof(SearchBox),
            new PropertyMetadata("جستجو..."));

    public SearchBox()
    {
        InitializeComponent();
        Input.TextChanged += (_, _) =>
        {
            if (Text != Input.Text) Text = Input.Text;
        };
    }

    public event TextChangedEventHandler? TextChanged;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SearchBox box) return;
        box.Input.Text = e.NewValue as string ?? "";
        box.UpdatePlaceholder();
    }

    private void Input_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdatePlaceholder();
        TextChanged?.Invoke(this, e);
    }

    private void UpdatePlaceholder()
    {
        PlaceholderText.Visibility = string.IsNullOrWhiteSpace(Input.Text)
            ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = string.IsNullOrWhiteSpace(Input.Text)
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Input.Clear();
        Input.Focus();
    }
}
