using Dakhl.Application;
using Dakhl.Domain;
using Microsoft.Data.Sqlite;

namespace Dakhl.Infrastructure;

public sealed class InventoryService : IInventoryService
{
    private readonly SqliteDatabase _database;

    public InventoryService(SqliteDatabase database) => _database = database;

    public async Task<List<Product>> GetStockAsync(string? search = null, bool includeZero = false,
        bool includeInactive = false)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT p.*, sa.name AS sales_account_name, pa.name AS purchase_account_name
            FROM products p
            LEFT JOIN accounts sa ON sa.id = p.sales_account_id
            LEFT JOIN accounts pa ON pa.id = p.purchase_account_id
            WHERE p.is_service = 0 AND p.track_inventory = 1
              AND ($inactive = 1 OR p.is_active = 1)
              AND ($zero = 1 OR ABS(p.stock_quantity) > 0.0001)
              AND ($search = '' OR p.name LIKE '%' || $search || '%'
                   OR p.code LIKE '%' || $search || '%'
                   OR IFNULL(p.category, '') LIKE '%' || $search || '%'
                   OR IFNULL(p.barcode, '') LIKE '%' || $search || '%')
            ORDER BY p.name;
            """;
        cmd.Parameters.AddWithValue("$inactive", includeInactive ? 1 : 0);
        cmd.Parameters.AddWithValue("$zero", includeZero ? 1 : 0);
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        var list = new List<Product>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Mappers.Product(r));
        return list;
    }

    public async Task<List<InventoryMovement>> GetMovementsAsync(int? productId = null,
        DateTime? fromDate = null, DateTime? toDate = null, string? search = null, int limit = 500)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT m.*, p.name AS product_name, p.code AS product_code
            FROM inventory_movements m
            JOIN products p ON p.id = m.product_id
            WHERE ($product IS NULL OR m.product_id = $product)
              AND ($from IS NULL OR date(m.movement_date) >= date($from))
              AND ($to IS NULL OR date(m.movement_date) <= date($to))
              AND ($search = '' OR p.name LIKE '%' || $search || '%'
                   OR p.code LIKE '%' || $search || '%'
                   OR IFNULL(m.description, '') LIKE '%' || $search || '%')
            ORDER BY m.movement_date DESC, m.id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$product", productId is > 0 ? productId.Value : DBNull.Value);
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
                Type = (InventoryMovementType)SqliteRead.Int(r, "type"),
                Quantity = SqliteRead.Dec(r, "quantity"),
                UnitCost = SqliteRead.Money(r, "unit_cost"),
                TotalCost = SqliteRead.Money(r, "total_cost"),
                SourceType = SqliteRead.Str(r, "source_type", ""),
                SourceId = SqliteRead.IntNull(r, "source_id"),
                Description = SqliteRead.Str(r, "description"),
                CreatedAt = SqliteRead.Date(r, "created_at")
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

    public async Task<ServiceResult> AdjustAsync(int productId, decimal countedQuantity,
        DateTime date, string? reason)
    {
        if (!AccessSession.Can(Permission.ManageInventory)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        if (productId <= 0) return ServiceResult.Fail("کالا را انتخاب کنید.");
        if (countedQuantity < 0) return ServiceResult.Fail("موجودی شمارش‌شده نمی‌تواند منفی باشد.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var product = await InventoryWriter.LoadProductAsync(c, tx, productId);
        if (product is null) return ServiceResult.Fail("کالا یافت نشد.");
        if (!product.TracksStock)
            return ServiceResult.Fail("برای این قلم، کنترل موجودی انبار فعال نیست.");

        var difference = countedQuantity - product.StockQuantity;
        if (Math.Abs(difference) < 0.0001m)
            return ServiceResult.Fail("موجودی شمارش‌شده با موجودی فعلی یکسان است.");

        var direction = difference > 0 ? InventoryMovementType.In : InventoryMovementType.Out;
        var quantity = Math.Abs(difference);
        var unitCost = product.AverageCost > 0 ? product.AverageCost : product.PurchasePrice;
        var totalCost = Money.Round(quantity * unitCost);
        var note = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        await InventoryWriter.InsertAdjustmentAsync(c, tx, date, productId, direction,
            quantity, unitCost, totalCost, note);

        if (difference > 0 && product.AverageCost <= 0 && unitCost > 0)
            product.AverageCost = unitCost;
        product.StockQuantity = countedQuantity;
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
}
