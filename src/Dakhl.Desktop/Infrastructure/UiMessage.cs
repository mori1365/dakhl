using System.Windows;

namespace Dakhl.Desktop.Infrastructure;

public static class UiMessage
{
    private const MessageBoxOptions Rtl = MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign;

    public static void Error(string message, string title = "خطا") =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK, Rtl);

    public static void Info(string message, string title = "دخل") =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, Rtl);

    public static bool Confirm(string message, string title = "تایید عملیات") =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No, Rtl) == MessageBoxResult.Yes;
}
