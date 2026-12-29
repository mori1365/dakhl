using Dakhl.Domain;
using Microsoft.Data.Sqlite;

namespace Dakhl.Infrastructure;

/// <summary>
/// Maintains the perpetual inventory ledger. Purchases add stock at their net
/// purchase cost, sales remove stock at the moving-average cost and produce the
/// cost-of-goods-sold amount used in the invoice journal, and returns reverse
/// those movements. Every movement is tagged with its source invoice so an
/// edit or cancellation can roll the stock state back safely.
/// </summary>
internal static class InventoryWriter
{
    public static string SourceType(InvoiceType type) => type switch
    {
        InvoiceType.Purchase => "purchase",
        InvoiceType.SaleReturn => "sale_return",
        InvoiceType.PurchaseReturn => "purchase_return",
        _ => "sale"
    };

    public static async Task<Dictionary<int, Product>> LoadTrackedProductsAsync(
        SqliteConnection c, SqliteTransaction? tx, IEnumerable<InvoiceLine> lines)
    {
        var ids = lines
            .Select(x => x.ProductId)
            .Where(x => x is > 0)
            .Select(x => x!.Value)
            .Distinct()
            .ToList();
        var result = new Dictionary<int, Product>();
        if (ids.Count == 0) return result;

        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            SELECT p.*, sa.name AS sales_account_name, pa.name AS purchase_account_name
            FROM products p
            LEFT JOIN accounts sa ON sa.id = p.sales_account_id
            LEFT JOIN accounts pa ON pa.id = p.purchase_account_id
            WHERE p.id IN ({string.Join(",", ids)});
            """;
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var product = Mappers.Product(r);
            if (product.TracksStock) result[product.Id] = product;
        }
        return result;
    }

    public static async Task ApplyInvoiceAsync(SqliteConnection c, SqliteTransaction tx, Invoice invoice)
    {
        var tracked = await LoadTrackedProductsAsync(c, tx, invoice.Lines);
        if (tracked.Count == 0) return;

        var amounts = InvoiceMath.AllocateNetAmounts(invoice);
        var source = SourceType(invoice.Type);
        var warehouseId = await DefaultWarehouseIdAsync(c, tx);

        for (var i = 0; i < invoice.Lines.Count; i++)
        {
            var line = invoice.Lines[i];
            if (line.ProductId is not int productId || !tracked.TryGetValue(productId, out var product))
                continue;
            if (line.Quantity <= 0) continue;

            var quantity = line.Quantity;
            var netAmount = amounts[i];

            switch (invoice.Type)
            {
                case InvoiceType.Purchase:
                {
                    var unitCost = Money.Round(netAmount / quantity);
                    await InsertMovementAsync(c, tx, invoice.InvoiceDate, productId, InventoryMovementType.In,
                        quantity, unitCost, netAmount, source, invoice.Id, line.Description, warehouseId);
                    await UpdateWarehouseStockAsync(c, tx, warehouseId, productId, quantity);

                    var oldQuantity = product.StockQuantity;
                    var newQuantity = oldQuantity + quantity;
                    product.AverageCost = newQuantity > 0
                        ? oldQuantity > 0
                            ? Money.Round((oldQuantity * product.AverageCost + netAmount) / newQuantity)
                            : unitCost
                        : 0m;
                    product.StockQuantity = newQuantity;
                    break;
                }
                case InvoiceType.Sale:
                {
                    var cost = Money.Round(quantity * product.AverageCost);
                    var unitCost = quantity > 0 ? Money.Round(cost / quantity) : product.AverageCost;
                    await InsertMovementAsync(c, tx, invoice.InvoiceDate, productId, InventoryMovementType.Out,
                        quantity, unitCost, cost, source, invoice.Id, line.Description, warehouseId);
                    await UpdateWarehouseStockAsync(c, tx, warehouseId, productId, -quantity);
                    product.StockQuantity -= quantity;
                    break;
                }
                case InvoiceType.SaleReturn:
                {
                    var cost = Money.Round(quantity * product.AverageCost);
                    var unitCost = quantity > 0 ? Money.Round(cost / quantity) : product.AverageCost;
                    await InsertMovementAsync(c, tx, invoice.InvoiceDate, productId, InventoryMovementType.In,
                        quantity, unitCost, cost, source, invoice.Id, line.Description, warehouseId);
                    await UpdateWarehouseStockAsync(c, tx, warehouseId, productId, quantity);

                    var oldQuantity = product.StockQuantity;
                    var newQuantity = oldQuantity + quantity;
                    if (newQuantity > 0 && oldQuantity > 0)
                        product.AverageCost = Money.Round(
                            (oldQuantity * product.AverageCost + cost) / newQuantity);
                    product.StockQuantity = newQuantity;
                    break;
                }
                case InvoiceType.PurchaseReturn:
                {
                    var cost = Money.Round(quantity * product.AverageCost);
                    var unitCost = quantity > 0 ? Money.Round(cost / quantity) : product.AverageCost;
                    await InsertMovementAsync(c, tx, invoice.InvoiceDate, productId, InventoryMovementType.Out,
                        quantity, unitCost, cost, source, invoice.Id, line.Description, warehouseId);
                    await UpdateWarehouseStockAsync(c, tx, warehouseId, productId, -quantity);
                    product.StockQuantity -= quantity;
                    break;
                }
            }

            await UpdateProductAsync(c, tx, product);
        }
    }

    public static Task ReverseInvoiceAsync(SqliteConnection c, SqliteTransaction tx, Invoice invoice)
        => ReverseAsync(c, tx, SourceType(invoice.Type), invoice.Id);

    public static async Task ReverseAsync(SqliteConnection c, SqliteTransaction tx,
        string sourceType, int sourceId)
    {
        var movements = new List<(int Id, int ProductId, int? WarehouseId, InventoryMovementType Type,
            decimal Quantity, decimal TotalCost)>();
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT id, product_id, warehouse_id, type, quantity, total_cost
            FROM inventory_movements
            WHERE source_type=$source AND source_id=$id
            ORDER BY id DESC;
            """;
        cmd.Parameters.AddWithValue("$source", sourceType);
        cmd.Parameters.AddWithValue("$id", sourceId);
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
                movements.Add((SqliteRead.Int(r, "id"), SqliteRead.Int(r, "product_id"),
                    SqliteRead.IntNull(r, "warehouse_id"),
                    (InventoryMovementType)SqliteRead.Int(r, "type"), SqliteRead.Dec(r, "quantity"),
                    SqliteRead.Money(r, "total_cost")));
        }
        if (movements.Count == 0) return;

        var defaultWarehouseId = await DefaultWarehouseIdAsync(c, tx);
        var products = new Dictionary<int, Product>();
        foreach (var movement in movements)
        {
            if (!products.TryGetValue(movement.ProductId, out var product))
            {
                product = await LoadProductAsync(c, tx, movement.ProductId);
                if (product is null) continue;
                products[movement.ProductId] = product;
            }

            var warehouseId = movement.WarehouseId ?? defaultWarehouseId;
            if (movement.Type == InventoryMovementType.In)
            {
                await UpdateWarehouseStockAsync(c, tx, warehouseId, movement.ProductId, -movement.Quantity);
                var oldQuantity = product.StockQuantity;
                var newQuantity = oldQuantity - movement.Quantity;
                if (newQuantity > 0)
                {
                    var value = oldQuantity * product.AverageCost - movement.TotalCost;
                    product.AverageCost = Money.Round(Math.Max(0m, value) / newQuantity);
                }
                else
                {
                    newQuantity = Math.Max(0m, newQuantity);
                    product.AverageCost = 0m;
                }
                product.StockQuantity = newQuantity;
            }
            else
            {
                await UpdateWarehouseStockAsync(c, tx, warehouseId, movement.ProductId, movement.Quantity);
                var oldQuantity = product.StockQuantity;
                var newQuantity = oldQuantity + movement.Quantity;
                if (newQuantity > 0)
                {
                    var value = oldQuantity * product.AverageCost + movement.TotalCost;
                    product.AverageCost = Money.Round(value / newQuantity);
                }
                product.StockQuantity = newQuantity;
            }

            await UpdateProductAsync(c, tx, product);
        }

        var delete = c.CreateCommand();
        delete.Transaction = tx;
        delete.CommandText = "DELETE FROM inventory_movements WHERE source_type=$source AND source_id=$id";
        delete.Parameters.AddWithValue("$source", sourceType);
        delete.Parameters.AddWithValue("$id", sourceId);
        await delete.ExecuteNonQueryAsync();
    }

    public static async Task<decimal> MovementCostAsync(SqliteConnection c, SqliteTransaction tx,
        string sourceType, int sourceId, InventoryMovementType type)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT IFNULL(SUM(total_cost), 0)
            FROM inventory_movements
            WHERE source_type=$source AND source_id=$id AND type=$type;
            """;
        cmd.Parameters.AddWithValue("$source", sourceType);
        cmd.Parameters.AddWithValue("$id", sourceId);
        cmd.Parameters.AddWithValue("$type", (int)type);
        return Money.FromScalar(await cmd.ExecuteScalarAsync());
    }

    public static async Task InsertAdjustmentAsync(SqliteConnection c, SqliteTransaction tx,
        DateTime date, int productId, InventoryMovementType type, decimal quantity,
        decimal unitCost, decimal totalCost, string? description, int? warehouseId = null,
        string? serialNumber = null, DateTime? expiryDate = null)
        => await InsertMovementAsync(c, tx, date, productId, type, quantity, unitCost,
            totalCost, "adjustment", null, description, warehouseId, serialNumber, expiryDate);

    public static async Task InsertTransferAsync(SqliteConnection c, SqliteTransaction tx,
        DateTime date, int productId, InventoryMovementType type, decimal quantity,
        decimal unitCost, decimal totalCost, string sourceType, int? sourceId,
        string? description, int warehouseId)
        => await InsertMovementAsync(c, tx, date, productId, type, quantity, unitCost,
            totalCost, sourceType, sourceId, description, warehouseId);

    public static async Task<int> DefaultWarehouseIdAsync(SqliteConnection c, SqliteTransaction? tx)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM warehouses WHERE is_default=1 ORDER BY id LIMIT 1;";
        var value = await cmd.ExecuteScalarAsync();
        if (value is not null and not DBNull) return Convert.ToInt32(value);

        var fallback = c.CreateCommand();
        fallback.Transaction = tx;
        fallback.CommandText = "SELECT id FROM warehouses ORDER BY id LIMIT 1;";
        value = await fallback.ExecuteScalarAsync();
        if (value is not null and not DBNull) return Convert.ToInt32(value);

        var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO warehouses(name, is_default, is_active, created_at)
            VALUES('انبار اصلی', 1, 1, $created);
            SELECT last_insert_rowid();
            """;
        insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        return Convert.ToInt32(await insert.ExecuteScalarAsync());
    }

    public static async Task<decimal> GetWarehouseStockAsync(SqliteConnection c, SqliteTransaction? tx,
        int warehouseId, int productId)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT IFNULL(quantity, 0) FROM warehouse_stock
            WHERE warehouse_id=$w AND product_id=$p;
            """;
        cmd.Parameters.AddWithValue("$w", warehouseId);
        cmd.Parameters.AddWithValue("$p", productId);
        var value = await cmd.ExecuteScalarAsync();
        return value switch
        {
            null or DBNull => 0m,
            double d => (decimal)d,
            long l => l,
            int i => i,
            decimal m => m,
            _ => Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture)
        };
    }

    public static async Task UpdateWarehouseStockAsync(SqliteConnection c, SqliteTransaction tx,
        int warehouseId, int productId, decimal delta)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO warehouse_stock(warehouse_id, product_id, quantity)
            VALUES($w, $p, 0);
            UPDATE warehouse_stock SET quantity = quantity + $delta
            WHERE warehouse_id=$w AND product_id=$p;
            """;
        cmd.Parameters.AddWithValue("$w", warehouseId);
        cmd.Parameters.AddWithValue("$p", productId);
        cmd.Parameters.AddWithValue("$delta", (double)delta);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task SetWarehouseStockAsync(SqliteConnection c, SqliteTransaction tx,
        int warehouseId, int productId, decimal quantity)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO warehouse_stock(warehouse_id, product_id, quantity)
            VALUES($w, $p, $qty)
            ON CONFLICT(warehouse_id, product_id) DO UPDATE SET quantity = excluded.quantity;
            """;
        cmd.Parameters.AddWithValue("$w", warehouseId);
        cmd.Parameters.AddWithValue("$p", productId);
        cmd.Parameters.AddWithValue("$qty", (double)quantity);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task UpdateProductAsync(SqliteConnection c, SqliteTransaction tx, Product product)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE products SET stock_quantity=$quantity, average_cost=$cost WHERE id=$id;
            """;
        cmd.Parameters.AddWithValue("$quantity", (double)product.StockQuantity);
        cmd.Parameters.AddWithValue("$cost", Money.Param(product.AverageCost));
        cmd.Parameters.AddWithValue("$id", product.Id);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<Product?> LoadProductAsync(SqliteConnection c, SqliteTransaction? tx, int productId)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT p.*, sa.name AS sales_account_name, pa.name AS purchase_account_name
            FROM products p
            LEFT JOIN accounts sa ON sa.id = p.sales_account_id
            LEFT JOIN accounts pa ON pa.id = p.purchase_account_id
            WHERE p.id=$id;
            """;
        cmd.Parameters.AddWithValue("$id", productId);
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? Mappers.Product(r) : null;
    }

    private static async Task InsertMovementAsync(SqliteConnection c, SqliteTransaction tx,
        DateTime date, int productId, InventoryMovementType type, decimal quantity,
        decimal unitCost, decimal totalCost, string sourceType, int? sourceId, string? description,
        int? warehouseId = null, string? serialNumber = null, DateTime? expiryDate = null)
    {
        var resolvedWarehouse = warehouseId ?? await DefaultWarehouseIdAsync(c, tx);

        var finalUnitCost = unitCost;
        var finalTotalCost = totalCost;
        var remaining = type == InventoryMovementType.In ? quantity : 0m;

        if (type == InventoryMovementType.Out && quantity > 0)
        {
            // FIFO: consume oldest IN layers with remaining quantity.
            var layers = c.CreateCommand();
            layers.Transaction = tx;
            layers.CommandText = """
                SELECT id, remaining_quantity, unit_cost
                FROM inventory_movements
                WHERE product_id=$p AND warehouse_id=$w AND type=1 AND remaining_quantity > 0.0001
                ORDER BY movement_date ASC, id ASC;
                """;
            layers.Parameters.AddWithValue("$p", productId);
            layers.Parameters.AddWithValue("$w", resolvedWarehouse);
            var fifoCost = 0m;
            var need = quantity;
            var toUpdate = new List<(long id, decimal take)>();
            await using (var lr = await layers.ExecuteReaderAsync())
            {
                while (await lr.ReadAsync() && need > 0.0001m)
                {
                    var id = Convert.ToInt64(lr["id"]);
                    var rem = SqliteRead.Dec(lr, "remaining_quantity");
                    var layerUnit = SqliteRead.Money(lr, "unit_cost");
                    var take = Math.Min(rem, need);
                    if (take <= 0) continue;
                    fifoCost += take * layerUnit;
                    toUpdate.Add((id, take));
                    need -= take;
                }
            }
            // If layers didn't fully cover, fall back to provided unit cost for remainder.
            if (need > 0.0001m) fifoCost += need * unitCost;
            if (toUpdate.Count > 0 || need > 0.0001m)
            {
                finalTotalCost = Money.Round(fifoCost);
                finalUnitCost = quantity == 0 ? 0m : Money.Round(finalTotalCost / quantity);
            }
            foreach (var (id, take) in toUpdate)
            {
                var up = c.CreateCommand();
                up.Transaction = tx;
                up.CommandText = "UPDATE inventory_movements SET remaining_quantity = MAX(0, remaining_quantity - $take) WHERE id=$id;";
                up.Parameters.AddWithValue("$take", (double)take);
                up.Parameters.AddWithValue("$id", id);
                await up.ExecuteNonQueryAsync();
            }
        }

        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO inventory_movements(movement_date, product_id, warehouse_id, type, quantity, unit_cost,
                total_cost, source_type, source_id, description, created_at, serial_number, expiry_date, remaining_quantity)
            VALUES($date, $product, $warehouse, $type, $quantity, $unit, $total, $source, $sourceId, $desc, $created, $serial, $expiry, $remaining);
            """;
        cmd.Parameters.AddWithValue("$date", SqliteRead.IsoDate(date));
        cmd.Parameters.AddWithValue("$product", productId);
        cmd.Parameters.AddWithValue("$warehouse", resolvedWarehouse);
        cmd.Parameters.AddWithValue("$type", (int)type);
        cmd.Parameters.AddWithValue("$quantity", (double)quantity);
        cmd.Parameters.AddWithValue("$unit", Money.Param(finalUnitCost));
        cmd.Parameters.AddWithValue("$total", Money.Param(finalTotalCost));
        cmd.Parameters.AddWithValue("$source", sourceType);
        cmd.Parameters.AddWithValue("$sourceId", (object?)sourceId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$desc", (object?)description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        cmd.Parameters.AddWithValue("$serial", (object?)serialNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$expiry", expiryDate.HasValue ? SqliteRead.IsoDate(expiryDate.Value) : DBNull.Value);
        cmd.Parameters.AddWithValue("$remaining", (double)remaining);
        await cmd.ExecuteNonQueryAsync();
    }
}
