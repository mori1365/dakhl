using System.Globalization;
using Dakhl.Application;
using Microsoft.Data.Sqlite;

namespace Dakhl.Infrastructure;

public sealed class MaintenanceService : IMaintenanceService
{
    private static readonly string[] BusinessTables =
    {
        "recurring_invoice_lines", "recurring_invoices",
        "installments", "installment_plans", "cash_transactions", "invoice_cash_payments",
        "invoice_lines", "cheques", "invoices", "journal_lines", "journal_entries",
        "products", "parties", "banks", "cashboxes", "accounts",
        "document_sequences", "app_settings", "attachments", "audit_log",
        "fixed_assets", "payroll_entries", "inventory_movements"
    };

    private static readonly HashSet<string> AllowedSettingKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "company_name", "company_phone", "company_economic_code",
        "company_address", "invoice_footer", "company_logo",
        "auto_backup_enabled", "backup_retention", "reminders_dismissed_date",
        "theme", "animations", "menu_layout", "home_background", "security_pin",
        "fiscal_lock_date",
        "print_template",
        "sync_enabled", "sync_owner", "sync_repo", "sync_branch", "sync_path",
        "sync_auto_push", "sync_auto_pull", "sync_ask_before_push"
    };

    private const int DefaultRetention = 30;
    private const int MinRetention = 3;
    private const int MaxRetention = 500;

    private readonly SqliteDatabase _database;
    private readonly DatabaseInitializer _initializer;

    public MaintenanceService(SqliteDatabase database, DatabaseInitializer initializer)
    {
        _database = database;
        _initializer = initializer;
    }

    private static string BackupFolder => StoragePaths.BackupFolder;

    public string BackupFolderPath => BackupFolder;

    public async Task<Dictionary<string, string>> GetSettingsAsync()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var c = await _database.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM app_settings";
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) result[r.GetString(0)] = r.GetString(1);
        return result;
    }

    public async Task SaveSettingsAsync(IReadOnlyDictionary<string, string> settings)
    {
        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        foreach (var (key, value) in settings)
        {
            if (!AllowedSettingKeys.Contains(key)) continue;
            var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO app_settings(key, value) VALUES($key, $value)
                ON CONFLICT(key) DO UPDATE SET value=excluded.value;
                """;
            cmd.Parameters.AddWithValue("$key", key);
            cmd.Parameters.AddWithValue("$value", (value ?? "").Trim());
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public Task<List<BackupFileInfo>> GetBackupsAsync()
    {
        Directory.CreateDirectory(BackupFolder);
        var files = new DirectoryInfo(BackupFolder)
            .GetFiles("*.db", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => f.LastWriteTime)
            .Select(f => new BackupFileInfo
            {
                Path = f.FullName,
                FileName = f.Name,
                CreatedAt = f.LastWriteTime,
                SizeBytes = f.Length
            })
            .ToList();
        return Task.FromResult(files);
    }

    public async Task<string> CreateBackupAsync(string prefix = "manual")
    {
        var safe = string.IsNullOrWhiteSpace(prefix) ? "manual" : prefix.Trim();
        foreach (var ch in Path.GetInvalidFileNameChars()) safe = safe.Replace(ch, '-');
        return await _initializer.BackupAsync(safe);
    }

    /// <summary>
    /// Runs once at application startup: performs an integrity check, creates a
    /// daily automatic backup (at most one per calendar day), and prunes old
    /// backups according to the configured retention policy.
    /// </summary>
    public async Task<BackupMaintenanceResult> RunStartupMaintenanceAsync()
    {
        var result = new BackupMaintenanceResult();
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            settings = await GetSettingsAsync();
        }
        catch
        {
            // A missing or damaged settings table must not block startup.
        }

        var autoEnabled = !settings.TryGetValue("auto_backup_enabled", out var enabledValue)
                          || !string.Equals(enabledValue?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
        var retention = ParseRetention(settings.TryGetValue("backup_retention", out var retentionValue)
            ? retentionValue
            : null);

        try
        {
            var integrity = await CheckIntegrityAsync();
            result.IntegrityOk = integrity.Success;
            result.IntegrityMessage = integrity.Success ? "ok" : integrity.Error ?? "نامشخص";
        }
        catch (Exception ex)
        {
            result.IntegrityOk = false;
            result.IntegrityMessage = ex.Message;
        }

        try
        {
            Directory.CreateDirectory(BackupFolder);
            var files = new DirectoryInfo(BackupFolder).GetFiles("*.db", SearchOption.TopDirectoryOnly);
            if (autoEnabled && files.All(f => !IsAutoBackupForDay(f, DateTime.Today)))
            {
                result.AutoBackupPath = await CreateBackupAsync("auto");
                result.AutoBackupCreated = true;
            }

            result.PrunedCount = PruneBackups(retention);

            var refreshed = new DirectoryInfo(BackupFolder)
                .GetFiles("*.db", SearchOption.TopDirectoryOnly)
                .OrderByDescending(f => f.LastWriteTime)
                .ToList();
            result.TotalBackups = refreshed.Count;
            result.LastBackupAt = refreshed.Count == 0 ? null : refreshed[0].LastWriteTime;
        }
        catch (Exception ex)
        {
            result.Error = ex.Message;
        }

        return result;
    }

    public async Task<ServiceResult> CheckIntegrityAsync()
    {
        try
        {
            await using var c = await _database.OpenAsync();
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check;";
            var value = Convert.ToString(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            return string.Equals(value, "ok", StringComparison.OrdinalIgnoreCase)
                ? ServiceResult.Ok()
                : ServiceResult.Fail(value ?? "پایگاه داده پاسخ نامعتبر داد.");
        }
        catch (Exception ex)
        {
            return ServiceResult.Fail("بررسی سلامت پایگاه داده ناموفق بود: " + ex.Message);
        }
    }

    /// <summary>
    /// Deletes the oldest backups so that at most <paramref name="keep"/>
    /// regular backups remain. Files created automatically right before a
    /// restore or reset are never removed.
    /// </summary>
    public int PruneBackups(int keep)
    {
        keep = Math.Clamp(keep, MinRetention, MaxRetention);
        Directory.CreateDirectory(BackupFolder);
        var candidates = new DirectoryInfo(BackupFolder)
            .GetFiles("*.db", SearchOption.TopDirectoryOnly)
            .Where(f => !f.Name.StartsWith("before-", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.LastWriteTime)
            .Skip(keep)
            .ToList();

        var removed = 0;
        foreach (var file in candidates)
        {
            try
            {
                file.Delete();
                removed++;
            }
            catch
            {
                // A backup that is locked or already gone is skipped; the next
                // startup will retry pruning.
            }
        }
        return removed;
    }

    private static int ParseRetention(string? value)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return Math.Clamp(parsed, MinRetention, MaxRetention);
        return DefaultRetention;
    }

    private static bool IsAutoBackupForDay(FileInfo file, DateTime day) =>
        file.Name.StartsWith("auto-", StringComparison.OrdinalIgnoreCase)
        && file.LastWriteTime.Date == day.Date;

    public async Task<ServiceResult<string>> RestoreAsync(string backupPath)
    {
        if (!AccessSession.Can(Permission.BackupRestore)) return ServiceResult<string>.Fail(AccessSession.DeniedMessage);
        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
            return ServiceResult<string>.Fail("فایل پشتیبان پیدا نشد.");
        if (string.Equals(Path.GetFullPath(backupPath), Path.GetFullPath(_database.DatabasePath),
                StringComparison.OrdinalIgnoreCase))
            return ServiceResult<string>.Fail("فایل انتخاب‌شده، پایگاه داده فعال برنامه است.");

        var validation = await ValidateBackupAsync(backupPath);
        if (!validation.Success) return ServiceResult<string>.Fail(validation.Error ?? "فایل پشتیبان معتبر نیست.");

        string autoBackup;
        try
        {
            autoBackup = await CreateBackupAsync("before-restore");
        }
        catch (Exception ex)
        {
            return ServiceResult<string>.Fail("ساخت نسخه پشتیبان از داده فعلی ناموفق بود: " + ex.Message);
        }

        var temp = _database.DatabasePath + ".restoring";
        try
        {
            SqliteConnection.ClearAllPools();
            File.Copy(backupPath, temp, true);
            ReplaceDatabase(temp);
            await _initializer.InitializeAsync();
            return ServiceResult<string>.Ok(autoBackup);
        }
        catch (Exception ex)
        {
            try
            {
                SqliteConnection.ClearAllPools();
                var rollback = _database.DatabasePath + ".rollback";
                File.Copy(autoBackup, rollback, true);
                ReplaceDatabase(rollback);
                await _initializer.InitializeAsync();
            }
            catch
            {
                // The automatic backup path is still shown to the user for manual recovery.
            }
            return ServiceResult<string>.Fail(
                "بازیابی اطلاعات ناموفق بود. تلاش برای بازگرداندن داده قبلی انجام شد.\n" +
                "نسخه پشتیبان خودکار: " + autoBackup + "\n" + ex.Message);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    public async Task<ServiceResult<string>> ResetAllAsync()
    {
        if (!AccessSession.Can(Permission.BackupRestore)) return ServiceResult<string>.Fail(AccessSession.DeniedMessage);
        string autoBackup;
        try
        {
            autoBackup = await CreateBackupAsync("before-reset");
        }
        catch (Exception ex)
        {
            return ServiceResult<string>.Fail("ساخت نسخه پشتیبان خودکار ناموفق بود و ریست انجام نشد: " + ex.Message);
        }

        try
        {
            await ClearDataAsync();
            await _initializer.InitializeAsync();
            return ServiceResult<string>.Ok(autoBackup);
        }
        catch (Exception ex)
        {
            try { await RestoreFromBackupAsync(autoBackup); }
            catch { /* Keep the automatic backup for manual recovery. */ }
            return ServiceResult<string>.Fail(
                "ریست داده‌ها ناموفق بود و تلاش شد داده قبلی بازگردانده شود.\n" +
                "نسخه پشتیبان خودکار: " + autoBackup + "\n" + ex.Message);
        }
    }

    private async Task ClearDataAsync()
    {
        await using var c = await _database.OpenAsync();
        await using (var pragma = c.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys=OFF;";
            await pragma.ExecuteNonQueryAsync();
        }

        await using (var tx = (SqliteTransaction)await c.BeginTransactionAsync())
        {
            foreach (var table in BusinessTables)
            {
                var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = $"DELETE FROM {table};";
                await cmd.ExecuteNonQueryAsync();
            }
            var seq = c.CreateCommand();
            seq.Transaction = tx;
            seq.CommandText = """
                DELETE FROM sqlite_sequence
                WHERE name IN ('accounts','parties','products','journal_entries','journal_lines',
                    'invoices','invoice_lines','invoice_cash_payments','banks','cashboxes',
                    'cheques','installment_plans','installments','cash_transactions',
                    'fixed_assets','payroll_entries','inventory_movements');
                """;
            await seq.ExecuteNonQueryAsync();
            await tx.CommitAsync();
        }

        await using (var pragma = c.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys=ON;";
            await pragma.ExecuteNonQueryAsync();
        }
    }

    private async Task RestoreFromBackupAsync(string backupPath)
    {
        SqliteConnection.ClearAllPools();
        var rollback = _database.DatabasePath + ".rollback";
        File.Copy(backupPath, rollback, true);
        ReplaceDatabase(rollback);
        await _initializer.InitializeAsync();
    }

    private static async Task<ServiceResult> ValidateBackupAsync(string path)
    {
        try
        {
            await using var c = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            await c.OpenAsync();
            var integrity = c.CreateCommand();
            integrity.CommandText = "PRAGMA integrity_check;";
            var value = Convert.ToString(await integrity.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            if (!string.Equals(value, "ok", StringComparison.OrdinalIgnoreCase))
                return ServiceResult.Fail("فایل انتخاب‌شده یک پایگاه داده سالم نیست.");
            var check = c.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('accounts','invoices','journal_entries')";
            if (Convert.ToInt32(await check.ExecuteScalarAsync()) < 3)
                return ServiceResult.Fail("ساختار این فایل با پایگاه داده دخل سازگار نیست.");
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            return ServiceResult.Fail("خواندن فایل پشتیبان ناموفق بود: " + ex.Message);
        }
    }

    private void ReplaceDatabase(string source)
    {
        var target = _database.DatabasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        try
        {
            File.Replace(source, target, null);
        }
        catch (Exception)
        {
            File.Copy(source, target, true);
        }
        try { if (File.Exists(target + "-wal")) File.Delete(target + "-wal"); } catch { }
        try { if (File.Exists(target + "-shm")) File.Delete(target + "-shm"); } catch { }
    }
}