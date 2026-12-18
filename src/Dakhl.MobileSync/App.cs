namespace Dakhl.MobileSync;

public class App : Microsoft.Maui.Controls.Application
{
    public App(MainPage page)
    {
        MainPage = new NavigationPage(page)
        {
            BarBackgroundColor = Color.FromArgb("#2563EB"),
            BarTextColor = Colors.White
        };
    }
}
