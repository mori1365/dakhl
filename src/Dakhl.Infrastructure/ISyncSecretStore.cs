namespace Dakhl.Infrastructure;

public sealed class SyncLocalState
{
    public string Token { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string LastCommitSha { get; set; } = string.Empty;
    public string LastHash { get; set; } = string.Empty;
    public DateTimeOffset? LastSyncAt { get; set; }
    public string LastError { get; set; } = string.Empty;
}

public interface ISyncSecretStore
{
    SyncLocalState Load();
    void Save(SyncLocalState state);
}
