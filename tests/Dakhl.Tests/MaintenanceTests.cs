using Dakhl.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dakhl.Tests;

public sealed class MaintenanceTests
{
    [Fact]
    public async Task StartupMaintenance_CreatesSingleDailyAutoBackup_AndReportsIntegrity()
    {
        using var temp = new TempWorkspace();
        var database = new SqliteDatabase(temp.DatabasePath);
        var initializer = new DatabaseInitializer(database, seedDemoData: false);
        await initializer.InitializeAsync();
        var service = new MaintenanceService(database, initializer);

        var first = await service.RunStartupMaintenanceAsync();

        Assert.True(first.IntegrityOk);
        Assert.True(first.AutoBackupCreated);
        Assert.NotNull(first.AutoBackupPath);
        Assert.True(File.Exists(first.AutoBackupPath));
        Assert.True(first.TotalBackups >= 1);

        // A second startup on the same day must not create another auto backup.
        var second = await service.RunStartupMaintenanceAsync();
        Assert.False(second.AutoBackupCreated);
        Assert.Equal(1, second.TotalBackups);

        var integrity = await service.CheckIntegrityAsync();
        Assert.True(integrity.Success);
    }

    [Fact]
    public async Task PruneBackups_KeepsNewestAndPreservesSafetyBackups()
    {
        using var temp = new TempWorkspace();
        var database = new SqliteDatabase(temp.DatabasePath);
        var initializer = new DatabaseInitializer(database, seedDemoData: false);
        await initializer.InitializeAsync();
        var service = new MaintenanceService(database, initializer);

        for (var i = 0; i < 6; i++)
            await service.CreateBackupAsync("manual");
        var safety = await service.CreateBackupAsync("before-reset");

        var removed = service.PruneBackups(3);

        Assert.True(removed >= 3);
        var files = Directory.GetFiles(temp.BackupPath, "*.db");
        Assert.True(files.Count(f => !Path.GetFileName(f).StartsWith("before-")) <= 3);
        Assert.Contains(files, f => string.Equals(f, safety, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task BackupSettings_RespectDisabledAutoBackupAndRetention()
    {
        using var temp = new TempWorkspace();
        var database = new SqliteDatabase(temp.DatabasePath);
        var initializer = new DatabaseInitializer(database, seedDemoData: false);
        await initializer.InitializeAsync();
        var service = new MaintenanceService(database, initializer);

        await service.SaveSettingsAsync(new Dictionary<string, string>
        {
            ["auto_backup_enabled"] = "false",
            ["backup_retention"] = "5"
        });

        var result = await service.RunStartupMaintenanceAsync();
        Assert.False(result.AutoBackupCreated);
        Assert.Equal(0, result.TotalBackups);
    }

    [Fact]
    public async Task AppearanceSettings_ArePersistedAndUnknownKeysIgnored()
    {
        using var temp = new TempWorkspace();
        var database = new SqliteDatabase(temp.DatabasePath);
        var initializer = new DatabaseInitializer(database, seedDemoData: false);
        await initializer.InitializeAsync();
        var service = new MaintenanceService(database, initializer);

        await service.SaveSettingsAsync(new Dictionary<string, string>
        {
            ["theme"] = "dark",
            ["animations"] = "false",
            ["not_allowed"] = "ignored"
        });

        var settings = await service.GetSettingsAsync();
        Assert.Equal("dark", settings["theme"]);
        Assert.Equal("false", settings["animations"]);
        Assert.False(settings.ContainsKey("not_allowed"));
    }

    private sealed class TempWorkspace : IDisposable
    {
        private readonly string _folder;
        private readonly string? _previousBackupDir;

        public string DatabasePath { get; }
        public string BackupPath { get; }

        public TempWorkspace()
        {
            _folder = Path.Combine(Path.GetTempPath(), "dakhl-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            DatabasePath = Path.Combine(_folder, "data", "dakhl.db");
            BackupPath = Path.Combine(_folder, "backups");
            Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
            Directory.CreateDirectory(BackupPath);

            _previousBackupDir = Environment.GetEnvironmentVariable("DAKHL_BACKUP_DIR");
            Environment.SetEnvironmentVariable("DAKHL_BACKUP_DIR", BackupPath);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("DAKHL_BACKUP_DIR", _previousBackupDir);
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_folder, true); } catch { }
        }
    }
}
