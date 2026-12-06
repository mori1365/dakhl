using System.Globalization;
using Dakhl.Application;
using Microsoft.Data.Sqlite;

namespace Dakhl.Infrastructure;

public sealed class MaintenanceService : IMaintenanceService
{
    private static readonly string[] BusinessTables =
    {
        "installments", "installment_plans", "cash_transactions", "invoice_cash_payments",
        "invoice_lines", "cheques", "invoices", "journal_lines", "journal_entries",
        "products", "parties", "banks", "cashboxes", "accounts",
        "document_sequences", "app_settings"
    };

    private static readonly HashSet<string> AllowedSettingKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "company_name", "company_phone", "company_economic_code",
        "company_address", "invoice_footer"
    };

    private readonly SqliteDatabase _database;
    private readonly DatabaseInitializer _initializer;

    public MaintenanceService(SqliteDatabase database, DatabaseInitializer initializer)
    {
        _database = database;
        _initializer = initializer;
    }

    private static string BackupFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dakhl", "backups");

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

    public async Task<ServiceResult<string>> RestoreAsync(string backupPath)
    {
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
                    'cheques','installment_plans','installments','cash_transactions');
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