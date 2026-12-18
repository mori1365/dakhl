using System.Windows;
using System.Windows.Input;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class TextPromptWindow : Window
{
    private readonly bool _required;

    public TextPromptWindow(string title, string prompt, string confirmText = "ØªØ§ÛŒÛŒØ¯", bool required = false)
    {
        InitializeComponent();
        _required = required;
        TitleText.Text = Dakhl.Domain.FaText.Digits(title);
        PromptText.Text = Dakhl.Domain.FaText.Digits(prompt);
        ConfirmButton.Content = Dakhl.Domain.FaText.Digits(confirmText);
        Loaded += (_, _) => InputBox.Focus();
    }

    public string? Value { get; private set; }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var value = InputBox.Text.Trim();
        if (_required && value.Length == 0)
        {
            UiMessage.Error("Ø§ÛŒÙ† Ù…Ù‚Ø¯Ø§Ø± Ø§Ù„Ø²Ø§Ù…ÛŒ Ø§Ø³Øª.");
            return;
        }
        Value = value;
        DialogResult = true;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        if (e.Key == Key.Enter && Keyboard.FocusedElement is not System.Windows.Controls.TextBox)
            Confirm_Click(this, new RoutedEventArgs());
    }
}
