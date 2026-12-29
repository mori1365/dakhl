using Dakhl.Application;
using Dakhl.Domain;
using Microsoft.Data.Sqlite;

namespace Dakhl.Infrastructure;

public sealed class PurchaseOrderService : IPurchaseOrderService
{
    private readonly SqliteDatabase _database;
    public PurchaseOrderService(SqliteDatabase database) => _database = database;

    public async Task<List<PurchaseOrder>> GetAllAsync(string? search = null)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT po.*, p.name AS party_name
            FROM purchase_orders po
            LEFT JOIN parties p ON p.id = po.party_id
            WHERE ($s = '' OR po.number LIKE '%'||$s||'%' OR IFNULL(p.name,'') LIKE '%'||$s||'%' OR IFNULL(po.description,'') LIKE '%'||$s||'%')
            ORDER BY po.order_date DESC, po.id DESC;
            """;
        cmd.Parameters.AddWithValue("$s", search?.Trim() ?? "");
        var list = new List<PurchaseOrder>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            list.Add(new PurchaseOrder
            {
                Id = SqliteRead.Int(r, "id"),
                Number = SqliteRead.Str(r, "number", ""),
                OrderDate = SqliteRead.Date(r, "order_date"),
                ExpectedDate = SqliteRead.DateNull(r, "expected_date"),
                PartyId = SqliteRead.IntNull(r, "party_id"),
                PartyName = SqliteRead.Str(r, "party_name", ""),
                Status = (PurchaseOrderStatus)SqliteRead.Int(r, "status"),
                Description = SqliteRead.Str(r, "description"),
                CreatedAt = SqliteRead.Date(r, "created_at")
            });
        }
        foreach (var po in list)
            po.Lines = await LoadLinesAsync(c, po.Id);
        return list;
    }

    public async Task<PurchaseOrder?> GetByIdAsync(int id)
    {
        var all = await GetAllAsync();
        return all.FirstOrDefault(x => x.Id == id);
    }

    public async Task<ServiceResult<int>> SaveAsync(PurchaseOrder order)
    {
        if (!AccessSession.Can(Permission.ManageInventory)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (order.Lines.Count == 0) return ServiceResult<int>.Fail("حداقل یک ردیف کالا لازم است.");
        if (order.Lines.Any(l => l.Quantity <= 0)) return ServiceResult<int>.Fail("تعداد ردیف‌ها باید بزرگتر از صفر باشد.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        if (order.Id == 0)
        {
            if (string.IsNullOrWhiteSpace(order.Number))
                order.Number = await NextNumberAsync(c, tx);
            var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO purchase_orders(number, order_date, expected_date, party_id, status, description, created_at)
                VALUES($n,$d,$e,$p,$s,$desc,$c);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$n", order.Number.Trim());
            cmd.Parameters.AddWithValue("$d", SqliteRead.IsoDate(order.OrderDate));
            cmd.Parameters.AddWithValue("$e", order.ExpectedDate.HasValue ? SqliteRead.IsoDate(order.ExpectedDate.Value) : DBNull.Value);
            cmd.Parameters.AddWithValue("$p", order.PartyId is > 0 ? order.PartyId.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$s", (int)order.Status);
            cmd.Parameters.AddWithValue("$desc", (object?)order.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$c", SqliteRead.Iso(DateTime.Now));
            order.Id = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        else
        {
            var up = c.CreateCommand();
            up.Transaction = tx;
            up.CommandText = """
                UPDATE purchase_orders SET number=$n, order_date=$d, expected_date=$e, party_id=$p, status=$s, description=$desc
                WHERE id=$id;
                """;
            up.Parameters.AddWithValue("$n", order.Number.Trim());
            up.Parameters.AddWithValue("$d", SqliteRead.IsoDate(order.OrderDate));
            up.Parameters.AddWithValue("$e", order.ExpectedDate.HasValue ? SqliteRead.IsoDate(order.ExpectedDate.Value) : DBNull.Value);
            up.Parameters.AddWithValue("$p", order.PartyId is > 0 ? order.PartyId.Value : DBNull.Value);
            up.Parameters.AddWithValue("$s", (int)order.Status);
            up.Parameters.AddWithValue("$desc", (object?)order.Description ?? DBNull.Value);
            up.Parameters.AddWithValue("$id", order.Id);
            await up.ExecuteNonQueryAsync();

            var del = c.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "DELETE FROM purchase_order_lines WHERE purchase_order_id=$id;";
            del.Parameters.AddWithValue("$id", order.Id);
            await del.ExecuteNonQueryAsync();
        }

        foreach (var line in order.Lines)
        {
            var ins = c.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO purchase_order_lines(purchase_order_id, product_id, description, quantity, unit_price)
                VALUES($po,$pid,$desc,$q,$p);
                """;
            ins.Parameters.AddWithValue("$po", order.Id);
            ins.Parameters.AddWithValue("$pid", line.ProductId is > 0 ? line.ProductId.Value : DBNull.Value);
            ins.Parameters.AddWithValue("$desc", line.Description ?? "");
            ins.Parameters.AddWithValue("$q", (double)line.Quantity);
            ins.Parameters.AddWithValue("$p", Money.Param(line.UnitPrice));
            await ins.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(order.Id);
    }

    public async Task<ServiceResult> ReceiveAsync(int orderId, DateTime date, int? warehouseId = null)
    {
        if (!AccessSession.Can(Permission.ManageInventory)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var po = await LoadByIdAsync(c, tx, orderId);
        if (po is null) return ServiceResult.Fail("سفارش خرید پیدا نشد.");
        if (po.Status == PurchaseOrderStatus.Received) return ServiceResult.Fail("این سفارش قبلاً دریافت شده است.");
        if (po.Status == PurchaseOrderStatus.Cancelled) return ServiceResult.Fail("سفارش باطل شده قابل دریافت نیست.");

        var wh = warehouseId is > 0 ? warehouseId.Value : await InventoryWriter.DefaultWarehouseIdAsync(c, tx);
        foreach (var line in po.Lines)
        {
            if (line.ProductId is not > 0) continue;
            var product = await InventoryWriter.LoadProductAsync(c, tx, line.ProductId.Value);
            if (product is null || !product.TracksStock) continue;
            var qty = line.Quantity;
            var unit = line.UnitPrice;
            var total = Money.Round(qty * unit);
            await InventoryWriter.InsertAdjustmentAsync(c, tx, date, product.Id, InventoryMovementType.In,
                qty, unit, total, $"دریافت سفارش خرید {po.Number}", wh);
            product.StockQuantity += qty;
            if (product.AverageCost <= 0 && unit > 0) product.AverageCost = unit;
            else if (unit > 0)
            {
                var oldQty = product.StockQuantity - qty;
                var newQty = product.StockQuantity;
                if (newQty > 0)
                    product.AverageCost = Money.Round((oldQty * product.AverageCost + total) / newQty);
            }
            await InventoryWriter.UpdateProductAsync(c, tx, product);
            var curWh = await InventoryWriter.GetWarehouseStockAsync(c, tx, wh, product.Id);
            await InventoryWriter.SetWarehouseStockAsync(c, tx, wh, product.Id, curWh + qty);
        }

        var up = c.CreateCommand();
        up.Transaction = tx;
        up.CommandText = "UPDATE purchase_orders SET status=$s WHERE id=$id;";
        up.Parameters.AddWithValue("$s", (int)PurchaseOrderStatus.Received);
        up.Parameters.AddWithValue("$id", orderId);
        await up.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> CancelAsync(int orderId)
    {
        if (!AccessSession.Can(Permission.ManageInventory)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE purchase_orders SET status=$s WHERE id=$id AND status<>$r;";
        cmd.Parameters.AddWithValue("$s", (int)PurchaseOrderStatus.Cancelled);
        cmd.Parameters.AddWithValue("$r", (int)PurchaseOrderStatus.Received);
        cmd.Parameters.AddWithValue("$id", orderId);
        var n = await cmd.ExecuteNonQueryAsync();
        return n > 0 ? ServiceResult.Ok() : ServiceResult.Fail("امکان ابطال این سفارش وجود ندارد.");
    }

    private static async Task<List<PurchaseOrderLine>> LoadLinesAsync(SqliteConnection c, int poId)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT l.*, pr.name AS product_name
            FROM purchase_order_lines l
            LEFT JOIN products pr ON pr.id=l.product_id
            WHERE l.purchase_order_id=$id ORDER BY l.id;
            """;
        cmd.Parameters.AddWithValue("$id", poId);
        var list = new List<PurchaseOrderLine>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            list.Add(new PurchaseOrderLine
            {
                Id = SqliteRead.Int(r, "id"),
                PurchaseOrderId = SqliteRead.Int(r, "purchase_order_id"),
                ProductId = SqliteRead.IntNull(r, "product_id"),
                ProductName = SqliteRead.Str(r, "product_name", ""),
                Description = SqliteRead.Str(r, "description", ""),
                Quantity = SqliteRead.Dec(r, "quantity"),
                UnitPrice = SqliteRead.Money(r, "unit_price")
            });
        }
        return list;
    }

    private static async Task<PurchaseOrder?> LoadByIdAsync(SqliteConnection c, SqliteTransaction tx, int id)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT po.*, p.name AS party_name FROM purchase_orders po LEFT JOIN parties p ON p.id=po.party_id WHERE po.id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        PurchaseOrder? po = null;
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            if (await r.ReadAsync())
            {
                po = new PurchaseOrder
                {
                    Id = SqliteRead.Int(r, "id"),
                    Number = SqliteRead.Str(r, "number", ""),
                    OrderDate = SqliteRead.Date(r, "order_date"),
                    ExpectedDate = SqliteRead.DateNull(r, "expected_date"),
                    PartyId = SqliteRead.IntNull(r, "party_id"),
                    PartyName = SqliteRead.Str(r, "party_name", ""),
                    Status = (PurchaseOrderStatus)SqliteRead.Int(r, "status"),
                    Description = SqliteRead.Str(r, "description"),
                    CreatedAt = SqliteRead.Date(r, "created_at")
                };
            }
        }
        if (po is null) return null;
        var lcmd = c.CreateCommand();
        lcmd.Transaction = tx;
        lcmd.CommandText = "SELECT l.*, pr.name AS product_name FROM purchase_order_lines l LEFT JOIN products pr ON pr.id=l.product_id WHERE l.purchase_order_id=$id ORDER BY l.id;";
        lcmd.Parameters.AddWithValue("$id", id);
        await using (var lr = await lcmd.ExecuteReaderAsync())
        {
            while (await lr.ReadAsync())
            {
                po.Lines.Add(new PurchaseOrderLine
                {
                    Id = SqliteRead.Int(lr, "id"),
                    PurchaseOrderId = SqliteRead.Int(lr, "purchase_order_id"),
                    ProductId = SqliteRead.IntNull(lr, "product_id"),
                    ProductName = SqliteRead.Str(lr, "product_name", ""),
                    Description = SqliteRead.Str(lr, "description", ""),
                    Quantity = SqliteRead.Dec(lr, "quantity"),
                    UnitPrice = SqliteRead.Money(lr, "unit_price")
                });
            }
        }
        return po;
    }

    private static async Task<string> NextNumberAsync(SqliteConnection c, SqliteTransaction tx)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COUNT(*) FROM purchase_orders;";
        var n = Convert.ToInt32(await cmd.ExecuteScalarAsync()) + 1;
        return $"PO-{n:0000}";
    }
}
