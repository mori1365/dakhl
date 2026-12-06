namespace Dakhl.Infrastructure;

/// <summary>
/// Resolves the on-disk locations used by the application. The backup folder
/// can be overridden with the <c>DAKHL_BACKUP_DIR</c> environment variable,
/// which keeps automated tests from touching the user's real backups.
/// </summary>
internal static class StoragePaths
{
    public static string BackupFolder
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("DAKHL_BACKUP_DIR");
            if (!string.IsNullOrWhiteSpace(custom))
                return Path.GetFullPath(custom);
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Dakhl", "backups");
        }
    }
}
