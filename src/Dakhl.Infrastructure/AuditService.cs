using Dakhl.Application;

namespace Dakhl.Infrastructure;

/// <summary>
/// Records important user actions for the activity log. Writing is best-effort:
/// a failure to audit must never fail the business operation itself.
/// </summary>
public sealed class AuditService : IAuditService
{
    private readonly SqliteDatabase _database;

    public AuditService(SqliteDatabase database) => _database = database;

    public async Task LogAsync(string action, string entityType, int? entityId, string description)
    {
        try
        {
            await using var c = await _database.OpenAsync();
            var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO audit_log(occurred_at, action, entity_type, entity_id, description)
                VALUES($at, $action, $type, $entity, $description);
                """;
            cmd.Parameters.AddWithValue("$at", SqliteRead.Iso(DateTime.Now));
            cmd.Parameters.AddWithValue("$action", action.Trim());
            cmd.Parameters.AddWithValue("$type", entityType.Trim().ToLowerInvariant());
            cmd.Parameters.AddWithValue("$entity", (object?)entityId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$description", (object?)description?.Trim() ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync();
        }
        catch
        {
            // Auditing is non-critical; ignore storage failures.
        }
    }

    public async Task<List<AuditEntry>> GetAsync(DateTime? fromDate = null, DateTime? toDate = null,
        string? search = null, int limit = 500)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT id, occurred_at, action, entity_type, entity_id, description
            FROM audit_log
            WHERE ($from IS NULL OR date(occurred_at) >= date($from))
              AND ($to IS NULL OR date(occurred_at) <= date($to))
              AND ($search = '' OR description LIKE '%' || $search || '%'
                   OR action LIKE '%' || $search || '%'
                   OR entity_type LIKE '%' || $search || '%')
            ORDER BY occurred_at DESC, id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$from", fromDate is null ? DBNull.Value : SqliteRead.IsoDate(fromDate.Value));
        cmd.Parameters.AddWithValue("$to", toDate is null ? DBNull.Value : SqliteRead.IsoDate(toDate.Value));
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 5000));

        var list = new List<AuditEntry>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            list.Add(new AuditEntry
            {
                Id = SqliteRead.Int(r, "id"),
                OccurredAt = SqliteRead.Date(r, "occurred_at"),
                Action = SqliteRead.Str(r, "action", ""),
                EntityType = SqliteRead.Str(r, "entity_type", ""),
                EntityId = SqliteRead.IntNull(r, "entity_id"),
                Description = SqliteRead.Str(r, "description")
            });
        }
        return list;
    }
}
