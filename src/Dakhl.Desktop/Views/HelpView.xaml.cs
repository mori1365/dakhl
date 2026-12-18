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
        DataPathText.Text = "داده و پشتیبان‌ها در مسیر محلی برنامه ذخیره می‌شوند: " + AppServices.DatabasePath;
        VersionText.Text = "نسخه برنامه: " + Dakhl.Domain.FaText.Digits(Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");
    }

    public Task RefreshAsync() => Task.CompletedTask;
}
