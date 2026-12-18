using System.Security.Cryptography;
using System.Text.Json;

namespace Dakhl.Infrastructure;

/// <summary>
/// Persists sync secrets/bookkeeping outside the SQLite database.
/// Windows uses DPAPI (current user). Other platforms use a local file.
/// </summary>
public sealed class FileSyncSecretStore : ISyncSecretStore
{
    private readonly string _path;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public FileSyncSecretStore(string? path = null)
    {
        _path = path ?? StoragePaths.SyncStateFile;
    }

    public SyncLocalState Load()
    {
        try
        {
            if (!File.Exists(_path)) return new SyncLocalState();
            var bytes = File.ReadAllBytes(_path);
            var json = Unprotect(bytes);
            return JsonSerializer.Deserialize<SyncLocalState>(json, JsonOptions) ?? new SyncLocalState();
        }
        catch
        {
            return new SyncLocalState();
        }
    }

    public void Save(SyncLocalState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var json = JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions);
        var bytes = Protect(json);
        var temp = _path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, _path, true);
    }

    private static byte[] Protect(byte[] plain)
    {
        if (OperatingSystem.IsWindows())
            return ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
        return plain; // On mobile the app sandbox protects this file; MAUI app can override store.
    }

    private static byte[] Unprotect(byte[] data)
    {
        if (OperatingSystem.IsWindows())
            return ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
        return data;
    }
}
