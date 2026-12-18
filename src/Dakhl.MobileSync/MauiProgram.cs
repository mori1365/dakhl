using Dakhl.Application;
using Dakhl.Infrastructure;

namespace Dakhl.MobileSync;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        SQLitePCL.Batteries.Init();
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        var dbPath = Path.Combine(FileSystem.AppDataDirectory, "dakhl.db");
        var database = new SqliteDatabase(dbPath);
        try
        {
            var initializer = new DatabaseInitializer(database);
            initializer.InitializeAsync().GetAwaiter().GetResult();
        }
        catch
        {
            // App can still open; sync pull can restore a valid DB.
        }

        var maintenance = new MaintenanceService(database, new DatabaseInitializer(database));
        var syncSecrets = new MauiSyncSecretStore();
        var sync = new GitHubSyncService(maintenance, syncSecrets);

        builder.Services.AddSingleton(database);
        builder.Services.AddSingleton<IMaintenanceService>(maintenance);
        builder.Services.AddSingleton<ISyncService>(sync);
        builder.Services.AddSingleton<MainPage>();

        return builder.Build();
    }
}
