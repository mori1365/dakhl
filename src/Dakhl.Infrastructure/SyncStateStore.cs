using System.Security.Cryptography;
using System.Text.Json;

namespace Dakhl.Infrastructure;

internal sealed class SyncLocalState
{
    public string Token { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string LastCommitSha { get; set; } = string.Empty;
    public string LastHash { get; set; } = string.Empty;
    public DateTimeOffset? LastSyncAt { get; set; }
    public string LastError { get; set; } = string.Empty;
}

/// <summary>
/// Persists the sync secrets and bookkeeping outside the SQLite database.
/// Windows DPAPI (current user) protects the file, and because it never enters
/// a backup, a database restored on another PC still asks for its own token
/// and passphrase.
/// </summary>
internal static class SyncStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public static SyncLocalState Load()
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return new SyncLocalState();
            var path = StoragePaths.SyncStateFile;
            if (!File.Exists(path)) return new SyncLocalState();
            var protectedBytes = File.ReadAllBytes(path);
            var json = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<SyncLocalState>(json, JsonOptions) ?? new SyncLocalState();
        }
        catch
        {
            // A file from another Windows user or a damaged file is treated as
            // "not configured yet"; credentials have to be entered again.
            return new SyncLocalState();
        }
    }

    public static void Save(SyncLocalState state)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("ذخیره امن تنظیمات همگام‌سازی فقط در ویندوز پشتیبانی می‌شود.");
        var path = StoragePaths.SyncStateFile;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions);
        var protectedBytes = ProtectedData.Protect(json, null, DataProtectionScope.CurrentUser);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, protectedBytes);
        File.Move(temp, path, true);
    }
}
