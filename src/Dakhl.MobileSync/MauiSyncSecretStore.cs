using System.Text.Json;
using Dakhl.Infrastructure;

namespace Dakhl.MobileSync;

/// <summary>
/// Stores sync secrets in MAUI SecureStorage (Android Keystore-backed).
/// </summary>
public sealed class MauiSyncSecretStore : ISyncSecretStore
{
    private const string Key = "dakhl_sync_state_v1";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public SyncLocalState Load()
    {
        try
        {
            var json = SecureStorage.Default.GetAsync(Key).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(json)) return new SyncLocalState();
            return JsonSerializer.Deserialize<SyncLocalState>(json, JsonOptions) ?? new SyncLocalState();
        }
        catch
        {
            return new SyncLocalState();
        }
    }

    public void Save(SyncLocalState state)
    {
        var json = JsonSerializer.Serialize(state, JsonOptions);
        SecureStorage.Default.SetAsync(Key, json).GetAwaiter().GetResult();
    }
}
