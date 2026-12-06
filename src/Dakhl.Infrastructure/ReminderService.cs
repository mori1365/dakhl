using Dakhl.Application;

namespace Dakhl.Infrastructure;

/// <summary>
/// Collects the upcoming and overdue obligations the user should be aware of
/// when the application opens: pending cheques and unpaid installments whose
/// due date has arrived or is approaching.
/// </summary>
public sealed class ReminderService : IReminderService
{
    private readonly SqliteDatabase _database;

    public ReminderService(SqliteDatabase database) => _database = database;

    public async Task<ReminderSummary> GetAsync(int upcomingDays = 7, CancellationToken ct = default)
    {
        var summary = new ReminderSummary();
        upcomingDays = Math.Clamp(upcomingDays, 0, 90);
        var today = DateTime.Today;
        var until = today.AddDays(upcomingDays);

        await using var c = await _database.OpenAsync(ct);

        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                SELECT ch.id, ch.number, ch.due_date, ch.amount, ch.direction,
                       COALESCE(p.name, '') AS party_name, COALESCE(ch.bank_name, '') AS bank_name
                FROM cheques ch
                LEFT JOIN parties p ON p.id = ch.party_id
                WHERE ch.status = 1 AND date(ch.due_date) <= date($until)
                ORDER BY ch.due_date, ch.id
                LIMIT 40;
                """;
            cmd.Parameters.AddWithValue("$until", SqliteRead.IsoDate(until));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var direction = (Domain.ChequeDirection)SqliteRead.Int(r, "direction");
                var party = SqliteRead.Str(r, "party_name", "");
                var bank = SqliteRead.Str(r, "bank_name", "");
                summary.Items.Add(new ReminderItem
                {
                    Kind = "cheque",
                    Id = SqliteRead.Int(r, "id"),
                    Badge = direction == Domain.ChequeDirection.Received ? "چک دریافتی" : "چک پرداختی",
                    Title = $"چک شماره {SqliteRead.Str(r, "number", "")}",
                    Subtitle = string.Join("  ·  ", new[] { party, bank }.Where(x => !string.IsNullOrWhiteSpace(x))),
                    DueDate = SqliteRead.Date(r, "due_date"),
                    Amount = SqliteRead.Money(r, "amount")
                });
            }
        }

        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                SELECT ins.id, ins.due_date, ins.amount, ins.paid_amount,
                       pl.number AS plan_number, COALESCE(p.name, '') AS party_name
                FROM installments ins
                JOIN installment_plans pl ON pl.id = ins.plan_id
                LEFT JOIN parties p ON p.id = pl.party_id
                WHERE ins.status IN (1,2,5) AND date(ins.due_date) <= date($until)
                  AND ins.amount - ins.paid_amount > 0
                ORDER BY ins.due_date, ins.id
                LIMIT 40;
                """;
            cmd.Parameters.AddWithValue("$until", SqliteRead.IsoDate(until));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                summary.Items.Add(new ReminderItem
                {
                    Kind = "installment",
                    Id = SqliteRead.Int(r, "id"),
                    Badge = "قسط",
                    Title = $"قسط طرح {SqliteRead.Str(r, "plan_number", "")}",
                    Subtitle = SqliteRead.Str(r, "party_name", ""),
                    DueDate = SqliteRead.Date(r, "due_date"),
                    Amount = SqliteRead.Money(r, "amount") - SqliteRead.Money(r, "paid_amount")
                });
            }
        }

        summary.Items.Sort((a, b) =>
        {
            var byDate = a.DueDate.CompareTo(b.DueDate);
            return byDate != 0 ? byDate : string.CompareOrdinal(a.Kind, b.Kind);
        });
        return summary;
    }
}
