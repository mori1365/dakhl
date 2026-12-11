using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class AttachmentService : IAttachmentService
{
    private static readonly Dictionary<string, string> OwnerTables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["invoice"] = "invoices",
        ["party"] = "parties",
        ["cheque"] = "cheques",
        ["transaction"] = "cash_transactions"
    };

    private readonly SqliteDatabase _database;

    public AttachmentService(SqliteDatabase database) => _database = database;

    public async Task<List<Attachment>> GetAsync(string ownerType, int ownerId)
    {
        var list = new List<Attachment>();
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT id, owner_type, owner_id, file_name, stored_path, size_bytes, created_at
            FROM attachments WHERE owner_type=$type AND owner_id=$id
            ORDER BY created_at DESC, id DESC;
            """;
        cmd.Parameters.AddWithValue("$type", ownerType.Trim().ToLowerInvariant());
        cmd.Parameters.AddWithValue("$id", ownerId);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            list.Add(new Attachment
            {
                Id = SqliteRead.Int(r, "id"),
                OwnerType = SqliteRead.Str(r, "owner_type", ""),
                OwnerId = SqliteRead.Int(r, "owner_id"),
                FileName = SqliteRead.Str(r, "file_name", ""),
                StoredPath = SqliteRead.Str(r, "stored_path", ""),
                SizeBytes = SqliteRead.Long(r, "size_bytes"),
                CreatedAt = SqliteRead.Date(r, "created_at")
            });
        }
        return list;
    }

    public async Task<ServiceResult<int>> AddAsync(string ownerType, int ownerId, string sourcePath)
    {
        var type = ownerType.Trim().ToLowerInvariant();
        if (!OwnerTables.TryGetValue(type, out var table))
            return ServiceResult<int>.Fail("نوع سند برای پیوست معتبر نیست.");
        if (!File.Exists(sourcePath)) return ServiceResult<int>.Fail("فایل انتخاب‌شده یافت نشد.");

        await using var c = await _database.OpenAsync();
        var exists = c.CreateCommand();
        exists.CommandText = $"SELECT COUNT(*) FROM {table} WHERE id=$id";
        exists.Parameters.AddWithValue("$id", ownerId);
        if (Convert.ToInt32(await exists.ExecuteScalarAsync()) == 0)
            return ServiceResult<int>.Fail("سند مرجع برای پیوست یافت نشد.");

        var folder = Path.Combine(StoragePaths.AttachmentFolder, type);
        Directory.CreateDirectory(folder);
        var extension = Path.GetExtension(sourcePath);
        var stored = Path.Combine(folder, $"{ownerId}-{Guid.NewGuid():N}{extension}");

        try
        {
            File.Copy(sourcePath, stored, overwrite: false);
        }
        catch (Exception ex)
        {
            return ServiceResult<int>.Fail("کپی فایل پیوست ناموفق بود: " + ex.Message);
        }

        try
        {
            var info = new FileInfo(stored);
            var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO attachments(owner_type, owner_id, file_name, stored_path, size_bytes, created_at)
                VALUES($type, $owner, $name, $path, $size, $created);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$type", type);
            cmd.Parameters.AddWithValue("$owner", ownerId);
            cmd.Parameters.AddWithValue("$name", Path.GetFileName(sourcePath));
            cmd.Parameters.AddWithValue("$path", stored);
            cmd.Parameters.AddWithValue("$size", info.Length);
            cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            var id = Convert.ToInt32(await cmd.ExecuteScalarAsync());
            return ServiceResult<int>.Ok(id);
        }
        catch (Exception ex)
        {
            try { File.Delete(stored); } catch { }
            return ServiceResult<int>.Fail("ثبت پیوست ناموفق بود: " + ex.Message);
        }
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        await using var c = await _database.OpenAsync();
        var pathCmd = c.CreateCommand();
        pathCmd.CommandText = "SELECT stored_path FROM attachments WHERE id=$id";
        pathCmd.Parameters.AddWithValue("$id", id);
        var path = await pathCmd.ExecuteScalarAsync() as string;

        var del = c.CreateCommand();
        del.CommandText = "DELETE FROM attachments WHERE id=$id";
        del.Parameters.AddWithValue("$id", id);
        if (await del.ExecuteNonQueryAsync() == 0) return ServiceResult.Fail("پیوست یافت نشد.");

        if (!string.IsNullOrWhiteSpace(path))
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
        return ServiceResult.Ok();
    }
}
