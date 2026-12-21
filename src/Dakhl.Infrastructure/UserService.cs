using Dakhl.Application;
using Dakhl.Domain;
using Microsoft.Data.Sqlite;
using PinHasher = Dakhl.Infrastructure.Security.PinHasher;

namespace Dakhl.Infrastructure;

public sealed class UserService : IUserService
{
    private readonly SqliteDatabase _database;

    public UserService(SqliteDatabase database) => _database = database;

    public async Task<List<AppUser>> GetAllAsync()
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM app_users ORDER BY role, display_name COLLATE NOCASE;";
        var list = new List<AppUser>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Map(r));
        return list;
    }

    public async Task<List<AppUser>> GetActiveAsync()
    {
        var all = await GetAllAsync();
        return all.Where(x => x.IsActive).ToList();
    }

    public async Task<AppUser?> GetByIdAsync(int id)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM app_users WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? Map(r) : null;
    }

    public async Task<AppUser> EnsureDefaultAdminAsync()
    {
        await using var c = await _database.OpenAsync();
        var count = Convert.ToInt32(await ScalarAsync(c, "SELECT COUNT(*) FROM app_users;"));
        if (count == 0)
        {
            // Carry over an existing application PIN onto the first admin so
            // installs that used the legacy lock keep asking for it.
            var legacyPin = await ScalarAsync(c, "SELECT value FROM app_settings WHERE key='security_pin';") as string;
            var insert = c.CreateCommand();
            insert.CommandText = """
                INSERT INTO app_users(username, display_name, role, pin_hash, is_active, created_at)
                VALUES('admin', 'مدیر سیستم', $role, $pin, 1, $created);
                SELECT last_insert_rowid();
                """;
            insert.Parameters.AddWithValue("$role", (int)UserRole.Admin);
            insert.Parameters.AddWithValue("$pin", string.IsNullOrWhiteSpace(legacyPin) ? DBNull.Value : legacyPin.Trim());
            insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            var id = Convert.ToInt32(await insert.ExecuteScalarAsync());
            return (await GetByIdAsync(id))!;
        }

        var activeAdmins = Convert.ToInt32(await ScalarAsync(c,
            "SELECT COUNT(*) FROM app_users WHERE is_active=1 AND role=$role;", ("$role", (int)UserRole.Admin)));
        if (activeAdmins == 0)
        {
            var fix = c.CreateCommand();
            fix.CommandText = """
                UPDATE app_users SET is_active=1, role=$role
                WHERE id = (SELECT id FROM app_users ORDER BY CASE WHEN role=$role THEN 0 ELSE 1 END, id LIMIT 1);
                """;
            fix.Parameters.AddWithValue("$role", (int)UserRole.Admin);
            await fix.ExecuteNonQueryAsync();
        }

        var admin = c.CreateCommand();
        admin.CommandText = "SELECT * FROM app_users WHERE is_active=1 AND role=$role ORDER BY id LIMIT 1;";
        admin.Parameters.AddWithValue("$role", (int)UserRole.Admin);
        await using var reader = await admin.ExecuteReaderAsync();
        return await reader.ReadAsync() ? Map(reader) : throw new InvalidOperationException("هیچ کاربر مدیری یافت نشد.");
    }

    public async Task<ServiceResult<int>> SaveAsync(AppUser user, string? newPin = null)
    {
        if (!AccessSession.Can(Permission.ManageUsers))
            return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (string.IsNullOrWhiteSpace(user.DisplayName)) return ServiceResult<int>.Fail("نام نمایشی کاربر الزامی است.");
        if (string.IsNullOrWhiteSpace(user.Username)) return ServiceResult<int>.Fail("نام کاربری الزامی است.");
        user.DisplayName = user.DisplayName.Trim();
        user.Username = user.Username.Trim();
        if (!Enum.IsDefined(typeof(UserRole), user.Role)) return ServiceResult<int>.Fail("نقش انتخاب‌شده معتبر نیست.");

        if (!string.IsNullOrEmpty(newPin) && newPin.Trim().Length < 4)
            return ServiceResult<int>.Fail("رمز عبور باید حداقل ۴ کاراکتر باشد.");
        var normalizedPin = string.IsNullOrEmpty(newPin) ? null : newPin.Trim();

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var dup = c.CreateCommand();
        dup.Transaction = tx;
        dup.CommandText = "SELECT COUNT(*) FROM app_users WHERE username=$username COLLATE NOCASE AND id<>$id;";
        dup.Parameters.AddWithValue("$username", user.Username);
        dup.Parameters.AddWithValue("$id", user.Id);
        if (Convert.ToInt32(await dup.ExecuteScalarAsync()) > 0)
            return ServiceResult<int>.Fail("این نام کاربری قبلاً استفاده شده است.");

        if (user.Id == 0)
        {
            var insert = c.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO app_users(username, display_name, role, pin_hash, is_active, created_at)
                VALUES($username, $display, $role, $pin, $active, $created);
                SELECT last_insert_rowid();
                """;
            insert.Parameters.AddWithValue("$username", user.Username);
            insert.Parameters.AddWithValue("$display", user.DisplayName);
            insert.Parameters.AddWithValue("$role", (int)user.Role);
            insert.Parameters.AddWithValue("$pin", normalizedPin is null ? DBNull.Value : PinHasher.Hash(normalizedPin));
            insert.Parameters.AddWithValue("$active", user.IsActive ? 1 : 0);
            insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            user.Id = Convert.ToInt32(await insert.ExecuteScalarAsync());
            user.CreatedAt = DateTime.Now;
        }
        else
        {
            var existing = c.CreateCommand();
            existing.Transaction = tx;
            existing.CommandText = "SELECT id, role, is_active, pin_hash FROM app_users WHERE id=$id;";
            existing.Parameters.AddWithValue("$id", user.Id);
            UserRole oldRole = user.Role;
            var oldActive = true;
            string? oldPin = null;
            var found = false;
            await using (var r = await existing.ExecuteReaderAsync())
            {
                if (await r.ReadAsync())
                {
                    found = true;
                    oldRole = (UserRole)SqliteRead.Int(r, "role");
                    oldActive = SqliteRead.Int(r, "is_active") == 1;
                    oldPin = SqliteRead.Str(r, "pin_hash");
                }
            }
            if (!found) return ServiceResult<int>.Fail("کاربر یافت نشد.");

            var wasActiveAdmin = oldRole == UserRole.Admin && oldActive;
            var staysActiveAdmin = user.Role == UserRole.Admin && user.IsActive;
            if (wasActiveAdmin && !staysActiveAdmin)
            {
                var otherAdmins = await CountOtherActiveAdminsAsync(c, tx, user.Id);
                if (otherAdmins == 0)
                    return ServiceResult<int>.Fail("حداقل یک مدیر فعال باید در سامانه باقی بماند.");
            }

            var pinHash = normalizedPin is null ? oldPin : PinHasher.Hash(normalizedPin);
            var update = c.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE app_users SET username=$username, display_name=$display, role=$role,
                    pin_hash=$pin, is_active=$active WHERE id=$id;
                """;
            update.Parameters.AddWithValue("$username", user.Username);
            update.Parameters.AddWithValue("$display", user.DisplayName);
            update.Parameters.AddWithValue("$role", (int)user.Role);
            update.Parameters.AddWithValue("$pin", string.IsNullOrWhiteSpace(pinHash) ? DBNull.Value : pinHash);
            update.Parameters.AddWithValue("$active", user.IsActive ? 1 : 0);
            update.Parameters.AddWithValue("$id", user.Id);
            await update.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(user.Id);
    }

    public async Task<ServiceResult> SetPinAsync(int userId, string? newPin)
    {
        var user = await GetByIdAsync(userId);
        if (user is null) return ServiceResult.Fail("کاربر یافت نشد.");
        var pin = newPin?.Trim() ?? "";
        if (pin.Length > 0 && pin.Length < 4)
            return ServiceResult.Fail("رمز عبور باید حداقل ۴ کاراکتر باشد.");

        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE app_users SET pin_hash=$pin WHERE id=$id;";
        cmd.Parameters.AddWithValue("$pin", pin.Length == 0 ? DBNull.Value : PinHasher.Hash(pin));
        cmd.Parameters.AddWithValue("$id", userId);
        await cmd.ExecuteNonQueryAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageUsers))
            return ServiceResult.Fail(AccessSession.DeniedMessage);

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var check = c.CreateCommand();
        check.Transaction = tx;
        check.CommandText = "SELECT role, is_active FROM app_users WHERE id=$id;";
        check.Parameters.AddWithValue("$id", id);
        UserRole role = UserRole.Viewer;
        var active = false;
        var found = false;
        await using (var r = await check.ExecuteReaderAsync())
        {
            if (await r.ReadAsync())
            {
                found = true;
                role = (UserRole)SqliteRead.Int(r, "role");
                active = SqliteRead.Int(r, "is_active") == 1;
            }
        }
        if (!found) return ServiceResult.Fail("کاربر یافت نشد.");
        if (role == UserRole.Admin && active && await CountOtherActiveAdminsAsync(c, tx, id) == 0)
            return ServiceResult.Fail("حداقل یک مدیر فعال باید در سامانه باقی بماند.");

        var del = c.CreateCommand();
        del.Transaction = tx;
        del.CommandText = "DELETE FROM app_users WHERE id=$id;";
        del.Parameters.AddWithValue("$id", id);
        await del.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> SetActiveAsync(int id, bool active)
    {
        if (!AccessSession.Can(Permission.ManageUsers))
            return ServiceResult.Fail(AccessSession.DeniedMessage);

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var check = c.CreateCommand();
        check.Transaction = tx;
        check.CommandText = "SELECT role FROM app_users WHERE id=$id;";
        check.Parameters.AddWithValue("$id", id);
        var value = await check.ExecuteScalarAsync();
        if (value is null or DBNull) return ServiceResult.Fail("کاربر یافت نشد.");
        var role = (UserRole)Convert.ToInt32(value);
        if (!active && role == UserRole.Admin && await CountOtherActiveAdminsAsync(c, tx, id) == 0)
            return ServiceResult.Fail("حداقل یک مدیر فعال باید در سامانه باقی بماند.");

        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE app_users SET is_active=$active WHERE id=$id;";
        cmd.Parameters.AddWithValue("$active", active ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<AppUser>> AuthenticateAsync(int userId, string? pin)
    {
        var user = await GetByIdAsync(userId);
        if (user is null || !user.IsActive)
            return ServiceResult<AppUser>.Fail("کاربر یافت نشد یا غیرفعال است.");

        if (string.IsNullOrWhiteSpace(user.PinHash))
            return ServiceResult<AppUser>.Ok(user);

        if (string.IsNullOrEmpty(pin))
            return ServiceResult<AppUser>.Fail("رمز عبور را وارد کنید.");
        if (!PinHasher.Verify(pin, user.PinHash))
            return ServiceResult<AppUser>.Fail("رمز عبور نادرست است.");

        if (PinHasher.NeedsUpgrade(user.PinHash))
        {
            var upgraded = PinHasher.Hash(pin);
            await using var c = await _database.OpenAsync();
            var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE app_users SET pin_hash=$pin WHERE id=$id;";
            cmd.Parameters.AddWithValue("$pin", upgraded);
            cmd.Parameters.AddWithValue("$id", user.Id);
            await cmd.ExecuteNonQueryAsync();
            user.PinHash = upgraded;
        }
        return ServiceResult<AppUser>.Ok(user);
    }

    private static async Task<int> CountOtherActiveAdminsAsync(SqliteConnection c, SqliteTransaction tx, int excludeId)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT COUNT(*) FROM app_users
            WHERE is_active=1 AND role=$role AND id<>$id;
            """;
        cmd.Parameters.AddWithValue("$role", (int)UserRole.Admin);
        cmd.Parameters.AddWithValue("$id", excludeId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task<object?> ScalarAsync(SqliteConnection c, string sql, params (string Name, object Value)[] parameters)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        var raw = await cmd.ExecuteScalarAsync();
        return raw is DBNull ? null : raw;
    }

    private static AppUser Map(SqliteDataReader r) => new()
    {
        Id = SqliteRead.Int(r, "id"),
        Username = SqliteRead.Str(r, "username", ""),
        DisplayName = SqliteRead.Str(r, "display_name", ""),
        Role = (UserRole)SqliteRead.Int(r, "role"),
        PinHash = SqliteRead.Str(r, "pin_hash"),
        IsActive = SqliteRead.Int(r, "is_active") == 1,
        CreatedAt = SqliteRead.Date(r, "created_at")
    };
}
