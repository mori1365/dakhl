using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class FixedAssetService : IFixedAssetService
{
    private readonly SqliteDatabase _database;

    public FixedAssetService(SqliteDatabase database) => _database = database;

    public async Task<List<FixedAsset>> GetAllAsync(string? search = null, bool includeInactive = false)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM fixed_assets
            WHERE ($include = 1 OR is_active = 1)
              AND ($search = '' OR code LIKE '%' || $search || '%' OR name LIKE '%' || $search || '%'
                   OR IFNULL(category, '') LIKE '%' || $search || '%')
            ORDER BY code;
            """;
        cmd.Parameters.AddWithValue("$include", includeInactive ? 1 : 0);
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        var list = new List<FixedAsset>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Map(r));
        return list;
    }

    public async Task<FixedAsset?> GetByIdAsync(int id)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM fixed_assets WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? Map(r) : null;
    }

    public async Task<string> GetNextCodeAsync()
    {
        await using var c = await _database.OpenAsync();
        var next = Convert.ToInt32(await ScalarAsync(c, "SELECT COUNT(*) FROM fixed_assets")) + 1;
        while (true)
        {
            var code = "FA-" + next.ToString("0000");
            if (Convert.ToInt32(await ScalarAsync(c, "SELECT COUNT(*) FROM fixed_assets WHERE code=$c",
                    ("$c", code))) == 0)
                return code;
            next++;
        }
    }

    public async Task<ServiceResult<int>> SaveAsync(FixedAsset asset)
    {
        if (!AccessSession.Can(Permission.ManageAssets)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        asset.Code = asset.Code?.Trim() ?? "";
        asset.Name = asset.Name?.Trim() ?? "";
        asset.Category = string.IsNullOrWhiteSpace(asset.Category) ? null : asset.Category.Trim();
        asset.Notes = string.IsNullOrWhiteSpace(asset.Notes) ? null : asset.Notes.Trim();

        if (asset.Name.Length == 0) return ServiceResult<int>.Fail("نام دارایی الزامی است.");
        if (asset.Cost <= 0) return ServiceResult<int>.Fail("بهای تمام‌شده دارایی باید بیشتر از صفر باشد.");
        if (asset.SalvageValue < 0 || asset.SalvageValue > asset.Cost)
            return ServiceResult<int>.Fail("ارزش اسقاط نمی‌تواند منفی یا بیشتر از بهای تمام‌شده باشد.");
        if (asset.UsefulLifeMonths <= 0 || asset.UsefulLifeMonths > 600)
            return ServiceResult<int>.Fail("عمر مفید باید بین ۱ تا ۶۰۰ ماه باشد.");
        if (asset.Code.Length == 0) asset.Code = await GetNextCodeAsync();

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var dup = c.CreateCommand();
        dup.Transaction = tx;
        dup.CommandText = "SELECT COUNT(*) FROM fixed_assets WHERE code=$code AND id<>$id";
        dup.Parameters.AddWithValue("$code", asset.Code);
        dup.Parameters.AddWithValue("$id", asset.Id);
        if (Convert.ToInt32(await dup.ExecuteScalarAsync()) > 0)
            return ServiceResult<int>.Fail("کد دارایی تکراری است.");

        if (asset.Id == 0)
        {
            var insert = c.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO fixed_assets(code, name, category, purchase_date, cost, salvage_value,
                    useful_life_months, depreciation_method, accumulated_depreciation, last_depreciation_date,
                    is_active, notes, created_at)
                VALUES($code, $name, $category, $purchase, $cost, $salvage, $life, $method, 0, NULL, $active, $notes, $created);
                SELECT last_insert_rowid();
                """;
            AddParameters(insert, asset);
            insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            asset.Id = Convert.ToInt32(await insert.ExecuteScalarAsync());
        }
        else
        {
            var update = c.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE fixed_assets SET code=$code, name=$name, category=$category, purchase_date=$purchase,
                    cost=$cost, salvage_value=$salvage, useful_life_months=$life, depreciation_method=$method,
                    is_active=$active, notes=$notes
                WHERE id=$id;
                """;
            AddParameters(update, asset);
            update.Parameters.AddWithValue("$id", asset.Id);
            if (await update.ExecuteNonQueryAsync() == 0)
                return ServiceResult<int>.Fail("دارایی یافت نشد.");
        }

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(asset.Id);
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageAssets)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        var asset = await GetByIdAsync(id);
        if (asset is null) return ServiceResult.Fail("دارایی یافت نشد.");
        if (asset.AccumulatedDepreciation > 0.009m)
            return ServiceResult.Fail("دارایی دارای استهلاک ثبت‌شده است و قابل حذف نیست؛ آن را غیرفعال کنید.");

        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM fixed_assets WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync() == 0
            ? ServiceResult.Fail("دارایی یافت نشد.")
            : ServiceResult.Ok();
    }

    /// <summary>
    /// Posts one depreciation entry for the given period and advances the
    /// accumulated depreciation of every eligible asset. Assets that were
    /// already depreciated in the same Persian month are skipped.
    /// </summary>
    public async Task<ServiceResult<decimal>> RunDepreciationAsync(DateTime periodDate)
    {
        if (!AccessSession.Can(Permission.ManageAssets)) return ServiceResult<decimal>.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT * FROM fixed_assets
            WHERE is_active = 1 AND date(purchase_date) <= date($period)
            ORDER BY code;
            """;
        cmd.Parameters.AddWithValue("$period", SqliteRead.IsoDate(periodDate));

        var updates = new List<(int Id, decimal Amount)>();
        var total = 0m;
        var periodYear = PersianDateUtil.Year(periodDate);
        var periodMonth = PersianDateUtil.Month(periodDate);

        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                var asset = Map(r);
                if (asset.LastDepreciationDate is DateTime last &&
                    PersianDateUtil.Year(last) == periodYear && PersianDateUtil.Month(last) == periodMonth)
                    continue;

                var purchaseYear = PersianDateUtil.Year(asset.PurchaseDate);
                var purchaseMonth = PersianDateUtil.Month(asset.PurchaseDate);
                var elapsedMonths = Math.Max(0, (periodYear - purchaseYear) * 12 + (periodMonth - purchaseMonth));
                var amount = Math.Min(asset.DepreciationForElapsedMonths(elapsedMonths), asset.RemainingDepreciation);
                amount = Math.Round(amount, 2);
                if (amount <= 0.009m) continue;

                updates.Add((asset.Id, amount));
                total += amount;
            }
        }

        if (updates.Count == 0)
            return ServiceResult<decimal>.Fail("برای این دوره استهلاکی قابل ثبت وجود ندارد.");

        var expenseId = await AccountIdAsync(c, tx, "5108");
        var accumulatedId = await AccountIdAsync(c, tx, "1202");
        if (expenseId is null || accumulatedId is null)
            return ServiceResult<decimal>.Fail("حساب‌های استهلاک در کدینگ یافت نشدند.");

        var number = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix("JV", periodDate), 5);
        var label = $"{periodYear:0000}/{periodMonth:00}";
        var entryId = await LedgerWriter.PostAsync(c, tx, periodDate,
            $"استهلاک دارایی‌های ثابت — دوره {label}", JournalSource.Depreciation, null,
            new[]
            {
                new LedgerLineData(expenseId.Value, total, 0m, Description: $"هزینه استهلاک دوره {label}"),
                new LedgerLineData(accumulatedId.Value, 0m, total, Description: $"استهلاک انباشته دوره {label}")
            }, number);

        foreach (var (id, amount) in updates)
        {
            var update = c.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE fixed_assets
                SET accumulated_depreciation = accumulated_depreciation + $amount,
                    last_depreciation_date = $date
                WHERE id = $id;
                """;
            update.Parameters.AddWithValue("$amount", Money.Param(amount));
            update.Parameters.AddWithValue("$date", SqliteRead.IsoDate(periodDate));
            update.Parameters.AddWithValue("$id", id);
            await update.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult<decimal>.Ok(Math.Round(total, 2));
    }

    private static void AddParameters(SqliteCommand cmd, FixedAsset asset)
    {
        cmd.Parameters.AddWithValue("$code", asset.Code);
        cmd.Parameters.AddWithValue("$name", asset.Name);
        cmd.Parameters.AddWithValue("$category", (object?)asset.Category ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$purchase", SqliteRead.IsoDate(asset.PurchaseDate));
        cmd.Parameters.AddWithValue("$cost", Money.Param(asset.Cost));
        cmd.Parameters.AddWithValue("$salvage", Money.Param(asset.SalvageValue));
        cmd.Parameters.AddWithValue("$life", asset.UsefulLifeMonths);
        cmd.Parameters.AddWithValue("$method", (int)asset.DepreciationMethod);
        cmd.Parameters.AddWithValue("$active", asset.IsActive ? 1 : 0);
        cmd.Parameters.AddWithValue("$notes", (object?)asset.Notes ?? DBNull.Value);
    }

    public async Task<ServiceResult> DisposeAsync(int id, DateTime disposalDate, decimal proceeds)
    {
        if (!AccessSession.Can(Permission.ManageAssets)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        if (proceeds < 0) return ServiceResult.Fail("مبلغ واگذاری نمی‌تواند منفی باشد.");

        var asset = await GetByIdAsync(id);
        if (asset is null) return ServiceResult.Fail("دارایی یافت نشد.");
        if (asset.IsDisposed) return ServiceResult.Fail("این دارایی قبلاً واگذار شده است.");
        if (disposalDate.Date < asset.PurchaseDate.Date)
            return ServiceResult.Fail("تاریخ واگذاری نمی‌تواند قبل از تاریخ خرید باشد.");

        var bookValue = asset.BookValue;
        var difference = proceeds - bookValue;

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var assetAccountId = await AccountIdAsync(c, tx, "1201");
        var accumulatedId = await AccountIdAsync(c, tx, "1202");
        if (assetAccountId is null || accumulatedId is null)
            return ServiceResult.Fail("حساب‌های دارایی ثابت در کدینگ یافت نشدند.");

        int? proceedsAccountId = null;
        if (proceeds > 0.009m)
        {
            var cash = c.CreateCommand();
            cash.Transaction = tx;
            cash.CommandText = """
                SELECT gl_account_id FROM cashboxes WHERE is_active=1 AND gl_account_id IS NOT NULL ORDER BY id LIMIT 1;
                """;
            var value = await cash.ExecuteScalarAsync();
            if (value is null or DBNull)
            {
                cash.CommandText = """
                    SELECT gl_account_id FROM banks WHERE is_active=1 AND gl_account_id IS NOT NULL ORDER BY id LIMIT 1;
                    """;
                value = await cash.ExecuteScalarAsync();
            }
            if (value is null or DBNull)
                return ServiceResult.Fail("برای ثبت وجه واگذاری، حداقل یک صندوق یا حساب بانکی فعال لازم است.");
            proceedsAccountId = Convert.ToInt32(value);
        }

        var description = $"واگذاری دارایی ثابت «{asset.Name}»";
        var lines = new List<LedgerLineData>();
        if (asset.AccumulatedDepreciation > 0.009m)
            lines.Add(new LedgerLineData(accumulatedId.Value, asset.AccumulatedDepreciation, 0m, Description: description));
        lines.Add(new LedgerLineData(assetAccountId.Value, 0m, asset.Cost, Description: description));
        if (proceedsAccountId is int cashAccountId && proceeds > 0.009m)
            lines.Add(new LedgerLineData(cashAccountId, proceeds, 0m, Description: description));

        if (difference > 0.009m)
        {
            var gainId = await AccountIdAsync(c, tx, "4104");
            if (gainId is null) return ServiceResult.Fail("حساب سایر درآمدها در کدینگ یافت نشد.");
            lines.Add(new LedgerLineData(gainId.Value, 0m, difference, Description: description));
        }
        else if (difference < -0.009m)
        {
            var lossId = await AccountIdAsync(c, tx, "5110");
            if (lossId is null) return ServiceResult.Fail("حساب سایر هزینه‌ها در کدینگ یافت نشد.");
            lines.Add(new LedgerLineData(lossId.Value, Math.Abs(difference), 0m, Description: description));
        }

        var number = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix("JV", disposalDate), 5);
        var journalId = await LedgerWriter.PostAsync(c, tx, disposalDate, description,
            JournalSource.AssetDisposal, null, lines, number);

        var update = c.CreateCommand();
        update.Transaction = tx;
        update.CommandText = """
            UPDATE fixed_assets
            SET is_active=0, disposal_date=$date, disposal_amount=$amount, disposal_journal_id=$journal
            WHERE id=$id;
            """;
        update.Parameters.AddWithValue("$date", SqliteRead.IsoDate(disposalDate));
        update.Parameters.AddWithValue("$amount", Money.Param(proceeds));
        update.Parameters.AddWithValue("$journal", journalId);
        update.Parameters.AddWithValue("$id", id);
        await update.ExecuteNonQueryAsync();

        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    private static FixedAsset Map(SqliteDataReader r) => new()
    {
        Id = SqliteRead.Int(r, "id"),
        Code = SqliteRead.Str(r, "code", ""),
        Name = SqliteRead.Str(r, "name", ""),
        Category = SqliteRead.Str(r, "category"),
        PurchaseDate = SqliteRead.Date(r, "purchase_date"),
        Cost = SqliteRead.Money(r, "cost"),
        SalvageValue = SqliteRead.Money(r, "salvage_value"),
        UsefulLifeMonths = SqliteRead.Int(r, "useful_life_months"),
        AccumulatedDepreciation = SqliteRead.Money(r, "accumulated_depreciation"),
        LastDepreciationDate = SqliteRead.DateNull(r, "last_depreciation_date"),
        DepreciationMethod = (DepreciationMethod)SqliteRead.Int(r, "depreciation_method"),
        DisposalDate = SqliteRead.DateNull(r, "disposal_date"),
        DisposalAmount = SqliteRead.Money(r, "disposal_amount"),
        DisposalJournalId = SqliteRead.IntNull(r, "disposal_journal_id"),
        IsActive = SqliteRead.Bool(r, "is_active"),
        Notes = SqliteRead.Str(r, "notes")
    };

    private static async Task<long> ScalarAsync(SqliteConnection c, string sql,
        params (string Name, object Value)[] parameters)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var parameter in parameters)
            cmd.Parameters.AddWithValue(parameter.Name, parameter.Value);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    private static async Task<int?> AccountIdAsync(SqliteConnection c, SqliteTransaction tx, string code)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM accounts WHERE code=$c AND is_active=1 AND is_postable=1";
        cmd.Parameters.AddWithValue("$c", code);
        var value = await cmd.ExecuteScalarAsync();
        return value is null or DBNull ? null : Convert.ToInt32(value);
    }
}
