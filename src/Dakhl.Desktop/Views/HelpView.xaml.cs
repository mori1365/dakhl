using System.Reflection;
using System.Windows.Controls;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Views;

public partial class HelpView : UserControl, IRefreshablePage
{
    public HelpView()
    {
        InitializeComponent();
        DataPathText.Text = "Ø¯Ø§Ø¯Ù‡ Ùˆ Ù¾Ø´ØªÛŒØ¨Ø§Ù†â€ŒÙ‡Ø§ Ø¯Ø± Ù…Ø³ÛŒØ± Ù…Ø­Ù„ÛŒ Ø¨Ø±Ù†Ø§Ù…Ù‡ Ø°Ø®ÛŒØ±Ù‡ Ù…ÛŒâ€ŒØ´ÙˆÙ†Ø¯: " + AppServices.DatabasePath;
        VersionText.Text = "Ù†Ø³Ø®Ù‡ Ø¨Ø±Ù†Ø§Ù…Ù‡: " + Dakhl.Domain.FaText.Digits(Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");
    }

    public Task RefreshAsync() => Task.CompletedTask;
}
