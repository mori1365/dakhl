using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dakhl.Application;

namespace Dakhl.Infrastructure;

/// <summary>
/// Two-way backup sync built on the GitHub Contents API. The app uploads an
/// AES-encrypted SQLite backup when it closes and, on the next start, pulls a
/// newer remote copy (with a local pre-restore backup). No git executable is
/// required on the client machine.
/// </summary>
public sealed class GitHubSyncService : ISyncService
{
    private const string ApiRoot = "https://api.github.com";
    private const string DefaultDataPath = "backups/dakhl-latest.db.dkbak";
    private const long MaxUploadBytes = 45L * 1024 * 1024;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly IMaintenanceService _maintenance;
    private readonly ISyncSecretStore _secrets;

    public GitHubSyncService(IMaintenanceService maintenance, ISyncSecretStore? secrets = null)
    {
        _maintenance = maintenance;
        _secrets = secrets ?? new FileSyncSecretStore();
    }

    public async Task<SyncSettings> GetSettingsAsync()
    {
        var values = await _maintenance.GetSettingsAsync();
        var state = _secrets.Load();

        var settings = new SyncSettings
        {
            Enabled = ReadBool(values, "sync_enabled"),
            Owner = Read(values, "sync_owner"),
            Repository = Read(values, "sync_repo"),
            Branch = Read(values, "sync_branch"),
            DataPath = Read(values, "sync_path"),
            AutoPushOnExit = ReadBool(values, "sync_auto_push", true),
            AutoPullOnStartup = ReadBool(values, "sync_auto_pull", true),
            AskBeforePush = ReadBool(values, "sync_ask_before_push"),
            Token = state.Token,
            Password = state.Password
        };
        Normalize(settings);
        return settings;
    }

    public async Task<ServiceResult> SaveSettingsAsync(SyncSettings settings)
    {
        try
        {
            var stored = await GetSettingsAsync();
            var normalized = settings.Clone();
            normalized.Token = string.IsNullOrWhiteSpace(settings.Token) ? stored.Token : settings.Token.Trim();
            normalized.Password = string.IsNullOrWhiteSpace(settings.Password) ? stored.Password : settings.Password;
            Normalize(normalized);

            if (normalized.Enabled)
            {
                var invalid = ValidateConnection(normalized);
                if (invalid is not null) return ServiceResult.Fail(invalid);
                if (!normalized.HasPassword)
                    return ServiceResult.Fail("برای فعال‌سازی همگام‌سازی، رمز رمزنگاری نسخه پشتیبان را تعیین کنید.");
            }

            await _maintenance.SaveSettingsAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["sync_enabled"] = normalized.Enabled ? "true" : "false",
                ["sync_owner"] = normalized.Owner,
                ["sync_repo"] = normalized.Repository,
                ["sync_branch"] = normalized.Branch,
                ["sync_path"] = normalized.DataPath,
                ["sync_auto_push"] = normalized.AutoPushOnExit ? "true" : "false",
                ["sync_auto_pull"] = normalized.AutoPullOnStartup ? "true" : "false",
                ["sync_ask_before_push"] = normalized.AskBeforePush ? "true" : "false"
            });

            var state = _secrets.Load();
            state.Token = normalized.Token;
            state.Password = normalized.Password;
            _secrets.Save(state);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            return ServiceResult.Fail("ذخیره تنظیمات همگام‌سازی ناموفق بود: " + ex.Message);
        }
    }

    public Task<SyncStatus> GetStatusAsync()
    {
        var state = _secrets.Load();
        return Task.FromResult(new SyncStatus
        {
            LastSyncAt = state.LastSyncAt,
            LastCommit = state.LastCommitSha,
            LastError = state.LastError
        });
    }

    public async Task<ServiceResult> TestConnectionAsync(SyncSettings settings)
    {
        try
        {
            var merged = await MergeSecretsAsync(settings);
            var invalid = ValidateConnection(merged);
            if (invalid is not null) return ServiceResult.Fail(invalid);

            var repo = await GetRepoAsync(merged, default);
            if (repo is null)
                return ServiceResult.Fail("مخزن روی گیت‌هاب پیدا نشد یا توکن به آن دسترسی ندارد.");
            if (!await BranchExistsAsync(merged, default))
                return ServiceResult.Fail($"شاخه «{merged.Branch}» در مخزن پیدا نشد.");

            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            return ServiceResult.Fail(DescribeException(ex));
        }
    }

    public async Task<ServiceResult<string>> PushAsync(string prefix = "sync", bool force = false)
    {
        try
        {
            var settings = await GetSettingsAsync();
            var invalid = ValidateEnabled(settings);
            if (invalid is not null) return ServiceResult<string>.Fail(invalid);

            var backupPath = await _maintenance.CreateBackupAsync(
                string.IsNullOrWhiteSpace(prefix) ? "sync" : prefix);
            return await PushBackupAsync(settings, backupPath, force);
        }
        catch (Exception ex)
        {
            RememberError(ex);
            return ServiceResult<string>.Fail(DescribeException(ex));
        }
    }

    public async Task<ServiceResult<string>> PullAsync(bool force = false)
    {
        var tempEncrypted = Path.Combine(Path.GetTempPath(), $"dakhl-pull-{Guid.NewGuid():N}.dkbak");
        var tempDatabase = Path.Combine(Path.GetTempPath(), $"dakhl-pull-{Guid.NewGuid():N}.db");
        try
        {
            var settings = await GetSettingsAsync();
            var invalid = ValidateEnabled(settings);
            if (invalid is not null) return ServiceResult<string>.Fail(invalid);

            var state = _secrets.Load();
            var commit = await GetLatestCommitAsync(settings, default);
            if (commit is null)
                return ServiceResult<string>.Fail("هنوز نسخه‌ای روی گیت‌هاب وجود ندارد.");

            if (!force && string.Equals(commit.Sha, state.LastCommitSha, StringComparison.OrdinalIgnoreCase))
                return ServiceResult<string>.Ok("داده محلی با نسخه گیت‌هاب هم‌گام است.");

            var meta = await GetContentsAsync(settings, default);
            if (meta is null)
                return ServiceResult<string>.Fail("فایل همگام‌سازی روی گیت‌هاب پیدا نشد.");

            var encrypted = await DownloadAsync(settings, meta, default);
            await File.WriteAllBytesAsync(tempEncrypted, encrypted);

            try
            {
                BackupCipher.Decrypt(tempEncrypted, tempDatabase, settings.Password);
            }
            catch (CryptographicException)
            {
                return ServiceResult<string>.Fail(
                    "رمز رمزنگاری با نسخه موجود روی گیت‌هاب هم‌خوانی ندارد. رمز درست را وارد کنید.");
            }
            catch (InvalidDataException ex)
            {
                return ServiceResult<string>.Fail(ex.Message);
            }

            var restore = await _maintenance.RestoreAsync(tempDatabase);
            if (!restore.Success)
                return ServiceResult<string>.Fail(restore.Error ?? "بازیابی نسخه دریافتی ناموفق بود.");

            state.LastCommitSha = commit.Sha;
            state.LastHash = HashFile(tempDatabase);
            state.LastSyncAt = DateTimeOffset.Now;
            state.LastError = string.Empty;
            _secrets.Save(state);

            return ServiceResult<string>.Ok("داده‌های جدید از گیت‌هاب دریافت و با موفقیت بازیابی شد.");
        }
        catch (Exception ex)
        {
            RememberError(ex);
            return ServiceResult<string>.Fail(DescribeException(ex));
        }
        finally
        {
            TryDelete(tempEncrypted);
            TryDelete(tempDatabase);
        }
    }

    public async Task<ServiceResult> SyncOnStartupAsync()
    {
        try
        {
            var settings = await GetSettingsAsync();
            if (!settings.Enabled || !settings.AutoPullOnStartup) return ServiceResult.Ok();
            if (!settings.IsConfigured) return ServiceResult.Ok();

            var state = _secrets.Load();
            var commit = await GetLatestCommitAsync(settings, default);
            if (commit is null) return ServiceResult.Ok();
            if (string.Equals(commit.Sha, state.LastCommitSha, StringComparison.OrdinalIgnoreCase))
                return ServiceResult.Ok();

            var pulled = await PullAsync(force: true);
            return pulled.Success ? ServiceResult.Ok() : ServiceResult.Fail(pulled.Error ?? "همگام‌سازی ناموفق بود.");
        }
        catch (Exception ex)
        {
            RememberError(ex);
            return ServiceResult.Fail(DescribeException(ex));
        }
    }

    public async Task<ServiceResult<ExitBackupInfo>> CreateExitBackupAsync()
    {
        try
        {
            var path = await _maintenance.CreateBackupAsync("exit");
            var state = _secrets.Load();
            var bytes = await File.ReadAllBytesAsync(path);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var changed = string.IsNullOrEmpty(state.LastCommitSha) ||
                          !string.Equals(hash, state.LastHash, StringComparison.OrdinalIgnoreCase);
            return ServiceResult<ExitBackupInfo>.Ok(new ExitBackupInfo
            {
                BackupPath = path,
                Changed = changed
            });
        }
        catch (Exception ex)
        {
            return ServiceResult<ExitBackupInfo>.Fail(
                "ساخت نسخه پشتیبان هنگام خروج ناموفق بود: " + ex.Message);
        }
    }

    public async Task<ServiceResult> OnExitAsync(string? preparedBackupPath = null, bool upload = true)
    {
        string backupPath;
        try
        {
            // A local backup is always taken on close, even when the sync is off.
            backupPath = !string.IsNullOrWhiteSpace(preparedBackupPath) && File.Exists(preparedBackupPath)
                ? preparedBackupPath
                : await _maintenance.CreateBackupAsync("exit");
        }
        catch (Exception ex)
        {
            return ServiceResult.Fail("ساخت نسخه پشتیبان هنگام خروج ناموفق بود: " + ex.Message);
        }

        try
        {
            if (!upload) return ServiceResult.Ok();

            var settings = await GetSettingsAsync();
            if (!settings.Enabled || !settings.AutoPushOnExit || !settings.IsConfigured)
                return ServiceResult.Ok();

            var pushed = await PushBackupAsync(settings, backupPath, force: false);
            return pushed.Success ? ServiceResult.Ok() : ServiceResult.Fail(pushed.Error ?? "ارسال به گیت‌هاب ناموفق بود.");
        }
        catch (Exception ex)
        {
            RememberError(ex);
            return ServiceResult.Fail(DescribeException(ex));
        }
    }

    private async Task<ServiceResult<string>> PushBackupAsync(SyncSettings settings, string backupPath, bool force)
    {
        var state = _secrets.Load();

        // Safety rail for a machine that has never pulled: if a backup already
        // exists remotely, uploading the fresh/empty local database would wipe
        // the other machine's data. Force the user to pull (or verify) first.
        if (string.IsNullOrEmpty(state.LastCommitSha))
        {
            var existingRemote = await GetLatestCommitAsync(settings, default);
            if (existingRemote is not null)
            {
                const string message =
                    "نسخه‌ای روی گیت‌هاب وجود دارد اما این سیستم هنوز آن را دریافت نکرده است. " +
                    "ابتدا «دریافت و بازیابی از گیت‌هاب» را اجرا کنید تا داده این سیستم با نسخه اصلی جایگزین شود.";
                state.LastError = message;
                _secrets.Save(state);
                return ServiceResult<string>.Fail(message);
            }
        }

        var plainBytes = await File.ReadAllBytesAsync(backupPath);
        var hash = Convert.ToHexString(SHA256.HashData(plainBytes));

        if (!force && !string.IsNullOrEmpty(state.LastCommitSha) &&
            string.Equals(hash, state.LastHash, StringComparison.OrdinalIgnoreCase))
        {
            state.LastSyncAt = DateTimeOffset.Now;
            state.LastError = string.Empty;
            _secrets.Save(state);
            return ServiceResult<string>.Ok("داده از آخرین همگام‌سازی تغییری نکرده بود.");
        }

        var tempEncrypted = Path.Combine(Path.GetTempPath(), $"dakhl-push-{Guid.NewGuid():N}.dkbak");
        try
        {
            BackupCipher.Encrypt(backupPath, tempEncrypted, settings.Password);
            var encrypted = await File.ReadAllBytesAsync(tempEncrypted);
            if (encrypted.Length > MaxUploadBytes)
                return ServiceResult<string>.Fail(
                    "حجم نسخه پشتیبان رمزنگاری‌شده بیش از ۴۵ مگابایت است و از طریق API گیت‌هاب قابل ارسال نیست.");

            var content = Convert.ToBase64String(encrypted);
            var message = $"sync: {Environment.MachineName} {DateTime.Now:yyyy-MM-dd HH:mm}";
            string? commitSha = null;

            for (var attempt = 0; attempt < 2; attempt++)
            {
                var existing = await GetContentsAsync(settings, default);
                var payload = new Dictionary<string, object?>
                {
                    ["message"] = message,
                    ["content"] = content,
                    ["branch"] = settings.Branch
                };
                if (existing is not null) payload["sha"] = existing.BlobSha;

                var (status, body) = await SendAsync(HttpMethod.Put,
                    ContentsUrl(settings, includeRef: false), settings.Token, payload, ct: default);

                if (status == HttpStatusCode.Conflict && attempt == 0) continue;
                if (!IsSuccess(status))
                    return ServiceResult<string>.Fail(Describe(status, body));

                commitSha = ReadCommitSha(body);
                break;
            }

            state.LastCommitSha = commitSha ?? state.LastCommitSha;
            state.LastHash = hash;
            state.LastSyncAt = DateTimeOffset.Now;
            state.LastError = string.Empty;
            _secrets.Save(state);

            return ServiceResult<string>.Ok("نسخه پشتیبان رمزنگاری‌شده با موفقیت به گیت‌هاب ارسال شد.");
        }
        catch (Exception ex)
        {
            RememberError(ex);
            return ServiceResult<string>.Fail(DescribeException(ex));
        }
        finally
        {
            TryDelete(tempEncrypted);
        }
    }

    private async Task<SyncSettings> MergeSecretsAsync(SyncSettings settings)
    {
        var stored = await GetSettingsAsync();
        var merged = settings.Clone();
        if (string.IsNullOrWhiteSpace(merged.Token)) merged.Token = stored.Token;
        if (string.IsNullOrWhiteSpace(merged.Password)) merged.Password = stored.Password;
        Normalize(merged);
        return merged;
    }

    private static string? ValidateConnection(SyncSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Owner))
            return "نام کاربری یا سازمان گیت‌هاب را وارد کنید.";
        if (string.IsNullOrWhiteSpace(settings.Repository))
            return "نام مخزن گیت‌هاب را وارد کنید.";
        if (string.IsNullOrWhiteSpace(settings.Token))
            return "توکن دسترسی گیت‌هاب (Personal Access Token) را وارد کنید.";
        if (string.IsNullOrWhiteSpace(settings.Branch))
            return "نام شاخه را وارد کنید.";
        if (string.IsNullOrWhiteSpace(settings.DataPath))
            return "مسیر فایل همگام‌سازی را وارد کنید.";
        return null;
    }

    private static string? ValidateEnabled(SyncSettings settings)
    {
        if (!settings.Enabled)
            return "همگام‌سازی با گیت‌هاب غیرفعال است.";
        var invalid = ValidateConnection(settings);
        if (invalid is not null) return invalid;
        if (!settings.HasPassword)
            return "رمز رمزنگاری نسخه پشتیبان تنظیم نشده است.";
        return null;
    }

    private static void Normalize(SyncSettings settings)
    {
        settings.Owner = (settings.Owner ?? string.Empty).Trim().TrimEnd('/');
        settings.Repository = (settings.Repository ?? string.Empty).Trim().TrimEnd('/');
        settings.Branch = string.IsNullOrWhiteSpace(settings.Branch) ? "main" : settings.Branch.Trim();
        settings.DataPath = (settings.DataPath ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
        if (string.IsNullOrWhiteSpace(settings.DataPath) || settings.DataPath.Contains("..", StringComparison.Ordinal))
            settings.DataPath = DefaultDataPath;

        // Allow pasting a repository URL or "owner/repo" into the owner field.
        if (settings.Owner.Contains("github.com/", StringComparison.OrdinalIgnoreCase))
        {
            var tail = settings.Owner[(settings.Owner.IndexOf("github.com/", StringComparison.OrdinalIgnoreCase) + "github.com/".Length)..];
            var parts = tail.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                settings.Owner = parts[0];
                if (string.IsNullOrWhiteSpace(settings.Repository)) settings.Repository = parts[1];
            }
        }
        else if (settings.Owner.Contains('/') && string.IsNullOrWhiteSpace(settings.Repository))
        {
            var parts = settings.Owner.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                settings.Owner = parts[0];
                settings.Repository = parts[1];
            }
        }

        if (settings.Repository.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            settings.Repository = settings.Repository[..^4];
    }

    private static async Task<JsonElement?> GetRepoAsync(SyncSettings settings, CancellationToken ct)
    {
        var (status, body) = await SendAsync(HttpMethod.Get,
            $"{ApiRoot}/repos/{Uri.EscapeDataString(settings.Owner)}/{Uri.EscapeDataString(settings.Repository)}",
            settings.Token, ct: ct);
        if (status == HttpStatusCode.NotFound) return null;
        if (!IsSuccess(status)) throw new SyncHttpException(Describe(status, body));
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    private static async Task<bool> BranchExistsAsync(SyncSettings settings, CancellationToken ct)
    {
        var (status, body) = await SendAsync(HttpMethod.Get,
            $"{ApiRoot}/repos/{Uri.EscapeDataString(settings.Owner)}/{Uri.EscapeDataString(settings.Repository)}/branches/{Uri.EscapeDataString(settings.Branch)}",
            settings.Token, ct: ct);
        if (status == HttpStatusCode.NotFound) return false;
        if (!IsSuccess(status)) throw new SyncHttpException(Describe(status, body));
        return true;
    }

    private static async Task<RemoteCommit?> GetLatestCommitAsync(SyncSettings settings, CancellationToken ct)
    {
        var url = $"{ApiRoot}/repos/{Uri.EscapeDataString(settings.Owner)}/{Uri.EscapeDataString(settings.Repository)}" +
                  $"/commits?path={Uri.EscapeDataString(settings.DataPath)}&sha={Uri.EscapeDataString(settings.Branch)}&per_page=1";
        var (status, body) = await SendAsync(HttpMethod.Get, url, settings.Token, ct: ct);
        if (status is HttpStatusCode.NotFound or HttpStatusCode.Conflict) return null;
        if (!IsSuccess(status)) throw new SyncHttpException(Describe(status, body));

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return null;

        var item = doc.RootElement[0];
        var sha = item.TryGetProperty("sha", out var shaElement) ? shaElement.GetString() ?? string.Empty : string.Empty;
        var date = DateTimeOffset.MinValue;
        if (item.TryGetProperty("commit", out var commit) &&
            commit.TryGetProperty("committer", out var committer) &&
            committer.TryGetProperty("date", out var dateElement) &&
            dateElement.ValueKind == JsonValueKind.String)
        {
            DateTimeOffset.TryParse(dateElement.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out date);
        }

        return string.IsNullOrWhiteSpace(sha) ? null : new RemoteCommit(sha, date);
    }

    private static async Task<RemoteFile?> GetContentsAsync(SyncSettings settings, CancellationToken ct)
    {
        var (status, body) = await SendAsync(HttpMethod.Get, ContentsUrl(settings, includeRef: true),
            settings.Token, ct: ct);
        if (status == HttpStatusCode.NotFound) return null;
        if (!IsSuccess(status)) throw new SyncHttpException(Describe(status, body));

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        return new RemoteFile(
            root.TryGetProperty("sha", out var sha) ? sha.GetString() ?? string.Empty : string.Empty,
            root.TryGetProperty("content", out var content) ? content.GetString() ?? string.Empty : string.Empty,
            root.TryGetProperty("encoding", out var encoding) ? encoding.GetString() ?? string.Empty : string.Empty);
    }

    private static async Task<byte[]> DownloadAsync(SyncSettings settings, RemoteFile file, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(file.Content) &&
            string.Equals(file.Encoding, "base64", StringComparison.OrdinalIgnoreCase))
        {
            return Convert.FromBase64String(file.Content.Replace("\n", string.Empty).Replace("\r", string.Empty));
        }

        var (status, body) = await SendAsync(HttpMethod.Get,
            $"{ApiRoot}/repos/{Uri.EscapeDataString(settings.Owner)}/{Uri.EscapeDataString(settings.Repository)}/git/blobs/{file.BlobSha}",
            settings.Token, ct: ct);
        if (!IsSuccess(status)) throw new SyncHttpException(Describe(status, body));

        using var doc = JsonDocument.Parse(body);
        var base64 = doc.RootElement.GetProperty("content").GetString() ?? string.Empty;
        return Convert.FromBase64String(base64.Replace("\n", string.Empty).Replace("\r", string.Empty));
    }

    private static string ContentsUrl(SyncSettings settings, bool includeRef)
    {
        var url = $"{ApiRoot}/repos/{Uri.EscapeDataString(settings.Owner)}/{Uri.EscapeDataString(settings.Repository)}" +
                  $"/contents/{EscapePath(settings.DataPath)}";
        return includeRef ? url + $"?ref={Uri.EscapeDataString(settings.Branch)}" : url;
    }

    private static string EscapePath(string path) =>
        string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString));

    private static async Task<(HttpStatusCode Status, string Body)> SendAsync(
        HttpMethod method, string url, string token, object? body = null,
        CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.UserAgent.ParseAdd("Dakhl-Sync/1.0");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return (response.StatusCode, text);
    }

    private static string? ReadCommitSha(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("commit", out var commit) &&
                commit.TryGetProperty("sha", out var sha))
                return sha.GetString();
        }
        catch
        {
            // A missing commit id is not fatal; the next sync will re-check.
        }
        return null;
    }

    private static bool IsSuccess(HttpStatusCode status) => (int)status is >= 200 and < 300;

    private static string Describe(HttpStatusCode status, string body)
    {
        var detail = ExtractMessage(body);
        return status switch
        {
            HttpStatusCode.Unauthorized => "توکن گیت‌هاب نامعتبر یا منقضی است." + detail,
            HttpStatusCode.Forbidden => "گیت‌هاب دسترسی را رد کرد. مطمئن شوید توکن مجوز repo دارد." + detail,
            HttpStatusCode.NotFound => "مخزن یا مسیر روی گیت‌هاب پیدا نشد." + detail,
            HttpStatusCode.Conflict => "نسخه روی گیت‌هاب هم‌زمان تغییر کرده است؛ دوباره تلاش کنید.",
            HttpStatusCode.UnprocessableEntity => "درخواست توسط گیت‌هاب پذیرفته نشد (شاخه یا مسیر را بررسی کنید)." + detail,
            _ => $"خطای گیت‌هاب ({(int)status})." + detail
        };
    }

    private static string ExtractMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var message) &&
                message.ValueKind == JsonValueKind.String)
            {
                var text = message.GetString();
                return string.IsNullOrWhiteSpace(text) ? string.Empty : " " + text;
            }
        }
        catch
        {
            // Non-JSON error bodies are summarized by the status code only.
        }
        return string.Empty;
    }

    private static string DescribeException(Exception ex) => ex switch
    {
        SyncHttpException => ex.Message,
        HttpRequestException => "ارتباط با گیت‌هاب برقرار نشد. اتصال اینترنت را بررسی کنید.",
        TaskCanceledException => "ارتباط با گیت‌هاب بیش از حد طول کشید. دوباره تلاش کنید.",
        CryptographicException => "رمزنگاری نسخه پشتیبان ناموفق بود: " + ex.Message,
        _ => ex.Message
    };

    private void RememberError(Exception ex)
    {
        try
        {
            var state = _secrets.Load();
            state.LastError = DescribeException(ex);
            _secrets.Save(state);
        }
        catch
        {
            // Remembering the error must never mask the original failure.
        }
    }

    private static string HashFile(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static string Read(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value?.Trim() ?? string.Empty : string.Empty;

    private static bool ReadBool(Dictionary<string, string> values, string key, bool fallback = false) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase)
            : fallback;

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // A leftover temp file is cleaned by the OS temp cleanup later.
        }
    }

    private sealed record RemoteCommit(string Sha, DateTimeOffset Date);

    private sealed record RemoteFile(string BlobSha, string Content, string Encoding);

    private sealed class SyncHttpException : Exception
    {
        public SyncHttpException(string message) : base(message)
        {
        }
    }
}
