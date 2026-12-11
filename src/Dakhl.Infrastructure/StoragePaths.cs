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

    /// <summary>
    /// Local-only file that keeps the GitHub token, the backup passphrase and
    /// the last synced commit. It is protected with Windows DPAPI for the
    /// current user, so a pulled database never carries secrets to another PC.
    /// </summary>
    public static string SyncStateFile
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("DAKHL_SYNC_STATE");
            if (!string.IsNullOrWhiteSpace(custom))
                return Path.GetFullPath(custom);
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Dakhl", "sync-state.dat");
        }
    }

    public static string AttachmentFolder
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("DAKHL_ATTACHMENT_DIR");
            if (!string.IsNullOrWhiteSpace(custom))
                return Path.GetFullPath(custom);
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Dakhl", "attachments");
        }
    }
}
