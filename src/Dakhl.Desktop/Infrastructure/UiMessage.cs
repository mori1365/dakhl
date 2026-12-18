using System.Windows;
using Dakhl.Domain;

namespace Dakhl.Desktop.Infrastructure;

public static class UiMessage
{
    private const MessageBoxOptions Rtl = MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign;

    public static void Error(string message, string title = "خطا") =>
        MessageBox.Show(FaText.Digits(message), FaText.Digits(title), MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK, Rtl);

    public static void Info(string message, string title = "دخل") =>
        MessageBox.Show(FaText.Digits(message), FaText.Digits(title), MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, Rtl);

    public static bool Confirm(string message, string title = "تایید عملیات") =>
        MessageBox.Show(FaText.Digits(message), FaText.Digits(title), MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No, Rtl) == MessageBoxResult.Yes;
}
