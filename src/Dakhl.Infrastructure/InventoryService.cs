using Dakhl.Application;
using Dakhl.Domain;
using Microsoft.Data.Sqlite;

namespace Dakhl.Infrastructure;

public sealed class InventoryService : IInventoryService
{
    private readonly SqliteDatabase _database;

    public InventoryService(SqliteDatabase database) => _database = database;

    public async Task<List<Product>> GetStockAsync(string? search = null, bool includeZero = false,
        bool includeInactive = false, int? warehouseId = null)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT p.id, p.code, p.name, p.unit, p.category, p.barcode, p.sale_price, p.purchase_price,
                   p.tax_rate, p.is_service, p.is_active, p.track_inventory,
                   CASE WHEN $wh IS NULL THEN p.stock_quantity ELSE IFNULL(ws.quantity, 0) END AS stock_quantity,
                   p.average_cost, p.reorder_level, p.sales_account_id, p.purchase_account_id, p.notes, p.created_at,
                   sa.name AS sales_account_name, pa.name AS purchase_account_name
            FROM products p
            LEFT JOIN accounts sa ON sa.id = p.sales_account_id
            LEFT JOIN accounts pa ON pa.id = p.purchase_account_id
            LEFT JOIN warehouse_stock ws ON ws.product_id = p.id AND ws.warehouse_id = $wh
            WHERE p.is_service = 0 AND p.track_inventory = 1
              AND ($inactive = 1 OR p.is_active = 1)
              AND ($zero = 1 OR ABS(CASE WHEN $wh IS NULL THEN p.stock_quantity ELSE IFNULL(ws.quantity, 0) END) > 0.0001)
              AND ($search = '' OR p.name LIKE '%' || $search || '%'
                   OR p.code LIKE '%' || $search || '%'
                   OR IFNULL(p.category, '') LIKE '%' || $search || '%'
                   OR IFNULL(p.barcode, '') LIKE '%' || $search || '%')
            ORDER BY p.name;
            """;
        cmd.Parameters.AddWithValue("$wh", warehouseId is > 0 ? warehouseId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$inactive", includeInactive ? 1 : 0);
        cmd.Parameters.AddWithValue("$zero", includeZero ? 1 : 0);
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        var list = new List<Product>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Mappers.Product(r));
        return list;
    }

    public async Task<List<InventoryMovement>> GetMovementsAsync(int? productId = null,
        DateTime? fromDate = null, DateTime? toDate = null, string? search = null, int limit = 500,
        int? warehouseId = null)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT m.*, p.name AS product_name, p.code AS product_code, w.name AS warehouse_name
            FROM inventory_movements m
            JOIN products p ON p.id = m.product_id
            LEFT JOIN warehouses w ON w.id = m.warehouse_id
            WHERE ($product IS NULL OR m.product_id = $product)
              AND ($warehouse IS NULL OR m.warehouse_id = $warehouse)
              AND ($from IS NULL OR date(m.movement_date) >= date($from))
              AND ($to IS NULL OR date(m.movement_date) <= date($to))
              AND ($search = '' OR p.name LIKE '%' || $search || '%'
                   OR p.code LIKE '%' || $search || '%'
                   OR IFNULL(m.description, '') LIKE '%' || $search || '%')
            ORDER BY m.movement_date DESC, m.id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$product", productId is > 0 ? productId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$warehouse", warehouseId is > 0 ? warehouseId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$from", fromDate is null ? DBNull.Value : SqliteRead.IsoDate(fromDate.Value));
        cmd.Parameters.AddWithValue("$to", toDate is null ? DBNull.Value : SqliteRead.IsoDate(toDate.Value));
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 2000));

        var list = new List<InventoryMovement>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            list.Add(new InventoryMovement
            {
                Id = SqliteRead.Int(r, "id"),
                MovementDate = SqliteRead.Date(r, "movement_date"),
                ProductId = SqliteRead.Int(r, "product_id"),
                ProductName = SqliteRead.Str(r, "product_name", ""),
                ProductCode = SqliteRead.Str(r, "product_code", ""),
                WarehouseId = SqliteRead.IntNull(r, "warehouse_id"),
                WarehouseName = SqliteRead.Str(r, "warehouse_name", ""),
                Type = (InventoryMovementType)SqliteRead.Int(r, "type"),
                Quantity = SqliteRead.Dec(r, "quantity"),
                UnitCost = SqliteRead.Money(r, "unit_cost"),
                TotalCost = SqliteRead.Money(r, "total_cost"),
                SourceType = SqliteRead.Str(r, "source_type", ""),
                SourceId = SqliteRead.IntNull(r, "source_id"),
                Description = SqliteRead.Str(r, "description"),
                CreatedAt = SqliteRead.Date(r, "created_at"),
                SerialNumber = Mappers.HasColumn(r, "serial_number") ? SqliteRead.Str(r, "serial_number") : null,
                ExpiryDate = Mappers.HasColumn(r, "expiry_date") ? SqliteRead.DateNull(r, "expiry_date") : null,
                RemainingQuantity = Mappers.HasColumn(r, "remaining_quantity") ? SqliteRead.Dec(r, "remaining_quantity") : 0m
            });
        }
        return list;
    }

    public async Task<decimal> GetStockQuantityAsync(int productId)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT IFNULL(stock_quantity, 0) FROM products WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", productId);
        var value = await cmd.ExecuteScalarAsync();
        return value switch
        {
            null or DBNull => 0m,
            double d => (decimal)d,
            float f => (decimal)f,
            long l => l,
            int i => i,
            decimal m => m,
            _ => Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture)
        };
    }

    public async Task<decimal> GetWarehouseStockQuantityAsync(int productId, int? warehouseId = null)
    {
        await using var c = await _database.OpenAsync();
        var command = c.CreateCommand();
        int wh;
        if (warehouseId is > 0)
        {
            wh = warehouseId.Value;
        }
        else
        {
            await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
            wh = await InventoryWriter.DefaultWarehouseIdAsync(c, tx);
            await tx.CommitAsync();
        }
        return await InventoryWriter.GetWarehouseStockAsync(c, null, wh, productId);
    }

    public async Task<List<Warehouse>> GetWarehousesAsync(bool includeInactive = false)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM warehouses
            WHERE ($include = 1 OR is_active = 1)
            ORDER BY is_default DESC, name;
            """;
        cmd.Parameters.AddWithValue("$include", includeInactive ? 1 : 0);
        var list = new List<Warehouse>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            list.Add(new Warehouse
            {
                Id = SqliteRead.Int(r, "id"),
                Name = SqliteRead.Str(r, "name", ""),
                IsDefault = SqliteRead.Bool(r, "is_default"),
                IsActive = SqliteRead.Bool(r, "is_active"),
                CreatedAt = SqliteRead.Date(r, "created_at")
            });
        }
        return list;
    }

    public async Task<ServiceResult<int>> SaveWarehouseAsync(Warehouse warehouse)
    {
        if (!AccessSession.Can(Permission.ManageInventory)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        warehouse.Name = FaText.NormalizeDigits(warehouse.Name ?? "").Trim();
        if (warehouse.Name.Length == 0) return ServiceResult<int>.Fail("نام انبار را وارد کنید.");
        if (warehouse.Name.Length > 100) return ServiceResult<int>.Fail("نام انبار بیش از حد طولانی است.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var dup = c.CreateCommand();
        dup.Transaction = tx;
        dup.CommandText = "SELECT COUNT(*) FROM warehouses WHERE name=$name AND id<>$id;";
        dup.Parameters.AddWithValue("$name", warehouse.Name);
        dup.Parameters.AddWithValue("$id", warehouse.Id);
        if (Convert.ToInt32(await dup.ExecuteScalarAsync()) > 0)
            return ServiceResult<int>.Fail("انباری با این نام قبلاً ثبت شده است.");

        if (warehouse.Id == 0)
        {
            var count = Convert.ToInt32(await ScalarAsync(c, tx, "SELECT COUNT(*) FROM warehouses"));
            if (count == 0) warehouse.IsDefault = true;
            if (warehouse.IsDefault)
                await ExecuteAsync(c, tx, "UPDATE warehouses SET is_default=0;");

            var insert = c.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO warehouses(name, is_default, is_active, created_at)
                VALUES($name, $default, $active, $created);
                SELECT last_insert_rowid();
                """;
            insert.Parameters.AddWithValue("$name", warehouse.Name);
            insert.Parameters.AddWithValue("$default", warehouse.IsDefault ? 1 : 0);
            insert.Parameters.AddWithValue("$active", warehouse.IsActive ? 1 : 0);
            insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            warehouse.Id = Convert.ToInt32(await insert.ExecuteScalarAsync());
        }
        else
        {
            var existingCmd = c.CreateCommand();
            existingCmd.Transaction = tx;
            existingCmd.CommandText = "SELECT is_default FROM warehouses WHERE id=$id;";
            existingCmd.Parameters.AddWithValue("$id", warehouse.Id);
            var value = await existingCmd.ExecuteScalarAsync();
            if (value is null or DBNull) return ServiceResult<int>.Fail("انبار یافت نشد.");
            var wasDefault = Convert.ToInt32(value) == 1;
            if (wasDefault && !warehouse.IsDefault)
                return ServiceResult<int>.Fail("برای تغییر انبار پیش‌فرض، ابتدا انبار دیگری را پیش‌فرض کنید.");
            if (warehouse.IsDefault)
                await ExecuteAsync(c, tx, "UPDATE warehouses SET is_default=0;");

            var update = c.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE warehouses SET name=$name, is_default=$default, is_active=$active WHERE id=$id;
                """;
            update.Parameters.AddWithValue("$name", warehouse.Name);
            update.Parameters.AddWithValue("$default", warehouse.IsDefault ? 1 : 0);
            update.Parameters.AddWithValue("$active", warehouse.IsActive ? 1 : 0);
            update.Parameters.AddWithValue("$id", warehouse.Id);
            await update.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(warehouse.Id);
    }

    public async Task<ServiceResult> DeleteWarehouseAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageInventory)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var check = c.CreateCommand();
        check.CommandText = "SELECT is_default FROM warehouses WHERE id=$id;";
        check.Parameters.AddWithValue("$id", id);
        var value = await check.ExecuteScalarAsync();
        if (value is null or DBNull) return ServiceResult.Fail("انبار یافت نشد.");
        if (Convert.ToInt32(value) == 1) return ServiceResult.Fail("انبار پیش‌فرض قابل حذف نیست.");

        var movements = c.CreateCommand();
        movements.CommandText = "SELECT COUNT(*) FROM inventory_movements WHERE warehouse_id=$id;";
        movements.Parameters.AddWithValue("$id", id);
        if (Convert.ToInt32(await movements.ExecuteScalarAsync()) > 0)
            return ServiceResult.Fail("این انبار گردش ثبت‌شده دارد و قابل حذف نیست؛ آن را غیرفعال کنید.");

        var stock = c.CreateCommand();
        stock.CommandText = "SELECT COUNT(*) FROM warehouse_stock WHERE warehouse_id=$id AND ABS(quantity) > 0.0001;";
        stock.Parameters.AddWithValue("$id", id);
        if (Convert.ToInt32(await stock.ExecuteScalarAsync()) > 0)
            return ServiceResult.Fail("این انبار موجودی دارد و قابل حذف نیست.");

        var delStock = c.CreateCommand();
        delStock.CommandText = "DELETE FROM warehouse_stock WHERE warehouse_id=$id;";
        delStock.Parameters.AddWithValue("$id", id);
        await delStock.ExecuteNonQueryAsync();

        var del = c.CreateCommand();
        del.CommandText = "DELETE FROM warehouses WHERE id=$id;";
        del.Parameters.AddWithValue("$id", id);
        await del.ExecuteNonQueryAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> TransferAsync(int productId, int fromWarehouseId, int toWarehouseId,
        decimal quantity, DateTime date, string? description = null)
    {
        if (!AccessSession.Can(Permission.ManageInventory)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        if (productId <= 0) return ServiceResult.Fail("کالا را انتخاب کنید.");
        if (fromWarehouseId <= 0 || toWarehouseId <= 0) return ServiceResult.Fail("انبار مبدا و مقصد را انتخاب کنید.");
        if (fromWarehouseId == toWarehouseId) return ServiceResult.Fail("انبار مبدا و مقصد نباید یکی باشند.");
        if (quantity <= 0) return ServiceResult.Fail("تعداد انتقال باید بیشتر از صفر باشد.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var product = await InventoryWriter.LoadProductAsync(c, tx, productId);
        if (product is null) return ServiceResult.Fail("کالا یافت نشد.");
        if (!product.TracksStock) return ServiceResult.Fail("برای این قلم، کنترل موجودی انبار فعال نیست.");

        var available = await InventoryWriter.GetWarehouseStockAsync(c, tx, fromWarehouseId, productId);
        if (available + 0.0001m < quantity)
            return ServiceResult.Fail($"موجودی انبار مبدا کافی نیست. موجودی فعلی: {available:0.##}");

        var unitCost = product.AverageCost;
        var totalCost = Money.Round(quantity * unitCost);
        var note = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        var movementDescription = $"انتقال {product.Name}" + (note is null ? "" : " — " + note);

        await InventoryWriter.InsertTransferAsync(c, tx, date, productId, InventoryMovementType.Out,
            quantity, unitCost, totalCost, "transfer", null, movementDescription, fromWarehouseId);
        await InventoryWriter.InsertTransferAsync(c, tx, date, productId, InventoryMovementType.In,
            quantity, unitCost, totalCost, "transfer", null, movementDescription, toWarehouseId);
        await InventoryWriter.UpdateWarehouseStockAsync(c, tx, fromWarehouseId, productId, -quantity);
        await InventoryWriter.UpdateWarehouseStockAsync(c, tx, toWarehouseId, productId, quantity);

        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> AdjustAsync(int productId, decimal countedQuantity,
        DateTime date, string? reason, int? warehouseId = null, string? serialNumber = null, DateTime? expiryDate = null)
    {
        if (!AccessSession.Can(Permission.ManageInventory)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        if (productId <= 0) return ServiceResult.Fail("کالا را انتخاب کنید.");
        if (countedQuantity < 0) return ServiceResult.Fail("موجودی شمارش‌شده نمی‌تواند منفی باشد.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var warehouse = warehouseId is > 0
            ? warehouseId.Value
            : await InventoryWriter.DefaultWarehouseIdAsync(c, tx);

        var product = await InventoryWriter.LoadProductAsync(c, tx, productId);
        if (product is null) return ServiceResult.Fail("کالا یافت نشد.");
        if (!product.TracksStock)
            return ServiceResult.Fail("برای این قلم، کنترل موجودی انبار فعال نیست.");

        var currentWarehouseStock = await InventoryWriter.GetWarehouseStockAsync(c, tx, warehouse, productId);
        var difference = countedQuantity - currentWarehouseStock;
        if (Math.Abs(difference) < 0.0001m)
            return ServiceResult.Fail("موجودی شمارش‌شده با موجودی فعلی انبار یکسان است.");

        var direction = difference > 0 ? InventoryMovementType.In : InventoryMovementType.Out;
        var quantity = Math.Abs(difference);
        var unitCost = product.AverageCost > 0 ? product.AverageCost : product.PurchasePrice;
        var totalCost = Money.Round(quantity * unitCost);
        var note = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        await InventoryWriter.InsertAdjustmentAsync(c, tx, date, productId, direction,
            quantity, unitCost, totalCost, note, warehouse, serialNumber, expiryDate);

        if (difference > 0 && product.AverageCost <= 0 && unitCost > 0)
            product.AverageCost = unitCost;
        product.StockQuantity += difference;
        await InventoryWriter.SetWarehouseStockAsync(c, tx, warehouse, productId, countedQuantity);
        await InventoryWriter.UpdateProductAsync(c, tx, product);

        if (totalCost > 0.009m)
        {
            var inventoryId = await TreasuryWriter.AccountIdAsync(c, tx, "1104");
            var cogsId = await TreasuryWriter.AccountIdAsync(c, tx, "5101");
            var description = $"اصلاح موجودی {product.Name}" +
                              (note is null ? "" : " — " + note);
            List<LedgerLineData> lines = difference > 0
                ?
                [
                    new LedgerLineData(inventoryId, totalCost, 0m, Description: description),
                    new LedgerLineData(cogsId, 0m, totalCost, Description: description)
                ]
                :
                [
                    new LedgerLineData(cogsId, totalCost, 0m, Description: description),
                    new LedgerLineData(inventoryId, 0m, totalCost, Description: description)
                ];

            await LedgerWriter.PostAsync(c, tx, date, description, JournalSource.Inventory, null, lines);
        }

        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    private static async Task<long> ScalarAsync(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    private static async Task ExecuteAsync(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }
}
