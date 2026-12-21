using Dakhl.Application;
using Dakhl.Domain;

namespace Dakhl.Infrastructure;

public sealed class ProductService : IProductService
{
    private readonly SqliteDatabase _database;

    public ProductService(SqliteDatabase database) => _database = database;

    public async Task<List<Product>> GetAllAsync(string? search = null, bool includeInactive = false)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT p.*, sa.name AS sales_account_name, pa.name AS purchase_account_name
            FROM products p
            LEFT JOIN accounts sa ON sa.id = p.sales_account_id
            LEFT JOIN accounts pa ON pa.id = p.purchase_account_id
            WHERE ($inactive = 1 OR p.is_active = 1)
              AND ($search = '' OR p.code LIKE '%' || $search || '%'
                   OR p.name LIKE '%' || $search || '%'
                   OR IFNULL(p.category, '') LIKE '%' || $search || '%'
                   OR IFNULL(p.barcode, '') LIKE '%' || $search || '%')
            ORDER BY p.is_active DESC, p.code;
            """;
        cmd.Parameters.AddWithValue("$inactive", includeInactive ? 1 : 0);
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        var list = new List<Product>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Mappers.Product(r));
        return list;
    }

    public async Task<Product?> GetByIdAsync(int id)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT p.*, sa.name AS sales_account_name, pa.name AS purchase_account_name
            FROM products p
            LEFT JOIN accounts sa ON sa.id = p.sales_account_id
            LEFT JOIN accounts pa ON pa.id = p.purchase_account_id
            WHERE p.id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? Mappers.Product(r) : null;
    }

    public async Task<string> GetNextCodeAsync()
    {
        await using var c = await _database.OpenAsync();
        for (var number = 1001; number < 2000; number++)
        {
            var code = "P-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM products WHERE code=$code";
            cmd.Parameters.AddWithValue("$code", code);
            if (Convert.ToInt32(await cmd.ExecuteScalarAsync()) == 0) return code;
        }
        return "P-" + DateTime.Now.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<ServiceResult<int>> SaveAsync(Product product)
    {
        if (!AccessSession.Can(Permission.ManageProducts)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        product.Code = product.Code?.Trim() ?? "";
        product.Name = product.Name?.Trim() ?? "";
        product.Unit = string.IsNullOrWhiteSpace(product.Unit) ? null : product.Unit.Trim();
        product.Category = string.IsNullOrWhiteSpace(product.Category) ? null : product.Category.Trim();
        product.Barcode = string.IsNullOrWhiteSpace(product.Barcode) ? null : product.Barcode.Trim();
        product.Notes = string.IsNullOrWhiteSpace(product.Notes) ? null : product.Notes.Trim();

        if (product.Code.Length == 0) return ServiceResult<int>.Fail("کد کالا یا خدمت را وارد کنید.");
        if (product.Name.Length == 0) return ServiceResult<int>.Fail("نام کالا یا خدمت را وارد کنید.");
        if (product.SalePrice < 0 || product.PurchasePrice < 0)
            return ServiceResult<int>.Fail("قیمت‌ها نمی‌توانند منفی باشند.");
        if (product.TaxRate < 0 || product.TaxRate > 100)
            return ServiceResult<int>.Fail("درصد مالیات باید بین صفر تا ۱۰۰ باشد.");

        await using var c = await _database.OpenAsync();

        var duplicate = c.CreateCommand();
        duplicate.CommandText = "SELECT COUNT(*) FROM products WHERE code=$code AND id<>$id";
        duplicate.Parameters.AddWithValue("$code", product.Code);
        duplicate.Parameters.AddWithValue("$id", product.Id);
        if (Convert.ToInt32(await duplicate.ExecuteScalarAsync()) > 0)
            return ServiceResult<int>.Fail("کد کالا تکراری است. کد دیگری انتخاب کنید.");

        var cmd = c.CreateCommand();
        if (product.Id == 0)
        {
            cmd.CommandText = """
                INSERT INTO products(code, name, unit, category, barcode, sale_price, purchase_price, tax_rate,
                    is_service, is_active, track_inventory, reorder_level, sales_account_id, purchase_account_id,
                    notes, created_at)
                VALUES($code, $name, $unit, $category, $barcode, $sale, $purchase, $tax, $service, $active,
                    $track, $reorder, $sales, $purchaseAccount, $notes, $created);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        }
        else
        {
            cmd.CommandText = """
                UPDATE products SET code=$code, name=$name, unit=$unit, category=$category, barcode=$barcode,
                    sale_price=$sale, purchase_price=$purchase, tax_rate=$tax, is_service=$service,
                    is_active=$active, track_inventory=$track, reorder_level=$reorder,
                    sales_account_id=$sales, purchase_account_id=$purchaseAccount, notes=$notes
                WHERE id=$id;
                SELECT $id;
                """;
            cmd.Parameters.AddWithValue("$id", product.Id);
        }

        cmd.Parameters.AddWithValue("$code", product.Code);
        cmd.Parameters.AddWithValue("$name", product.Name);
        cmd.Parameters.AddWithValue("$unit", (object?)product.Unit ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$category", (object?)product.Category ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$barcode", (object?)product.Barcode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sale", Money.Param(product.SalePrice));
        cmd.Parameters.AddWithValue("$purchase", Money.Param(product.PurchasePrice));
        cmd.Parameters.AddWithValue("$tax", (double)product.TaxRate);
        cmd.Parameters.AddWithValue("$service", product.IsService ? 1 : 0);
        cmd.Parameters.AddWithValue("$active", product.IsActive ? 1 : 0);
        cmd.Parameters.AddWithValue("$track", product.IsService ? 0 : (product.TrackInventory ? 1 : 0));
        cmd.Parameters.AddWithValue("$reorder", (double)Math.Max(0, product.ReorderLevel));
        cmd.Parameters.AddWithValue("$sales", (object?)product.SalesAccountId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$purchaseAccount", (object?)product.PurchaseAccountId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$notes", (object?)product.Notes ?? DBNull.Value);

        var id = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        product.Id = id;
        return ServiceResult<int>.Ok(id);
    }

    public async Task<List<ProductStatementRow>> GetStatementAsync(int productId, DateTime fromDate, DateTime toDate)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT i.invoice_date, i.number, i.invoice_type, i.status, p.name AS party_name,
                   il.description, il.quantity, il.unit_price, il.discount, il.tax_rate
            FROM invoice_lines il
            JOIN invoices i ON i.id = il.invoice_id
            LEFT JOIN parties p ON p.id = i.party_id
            WHERE il.product_id = $id AND i.status IN (0,1)
              AND date(i.invoice_date) BETWEEN date($from) AND date($to)
            ORDER BY i.invoice_date, i.id, il.id;
            """;
        cmd.Parameters.AddWithValue("$id", productId);
        cmd.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        cmd.Parameters.AddWithValue("$to", SqliteRead.IsoDate(toDate));

        var rows = new List<ProductStatementRow>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var quantity = SqliteRead.Dec(r, "quantity");
            var unitPrice = SqliteRead.Money(r, "unit_price");
            var discount = SqliteRead.Money(r, "discount");
            var taxRate = SqliteRead.Dec(r, "tax_rate");
            var net = Math.Round(quantity * unitPrice - discount, 2);
            var tax = Math.Round(net * taxRate / 100m, 2);
            var type = (InvoiceType)SqliteRead.Int(r, "invoice_type");
            var status = (InvoiceStatus)SqliteRead.Int(r, "status");
            rows.Add(new ProductStatementRow
            {
                Date = SqliteRead.Date(r, "invoice_date"),
                InvoiceNumber = SqliteRead.Str(r, "number", ""),
                InvoiceTypeName = type switch
                {
                    InvoiceType.Sale => "فروش",
                    InvoiceType.Purchase => "خرید",
                    InvoiceType.SaleReturn => "برگشت از فروش",
                    InvoiceType.PurchaseReturn => "برگشت از خرید",
                    _ => "—"
                },
                StatusName = status == InvoiceStatus.Draft ? "پیش‌نویس" : "ثبت شده",
                PartyName = SqliteRead.Str(r, "party_name"),
                Description = SqliteRead.Str(r, "description", ""),
                Quantity = quantity,
                UnitPrice = unitPrice,
                Discount = discount,
                TaxAmount = tax,
                Total = net + tax
            });
        }
        return rows;
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageProducts)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var used = c.CreateCommand();
        used.CommandText = "SELECT COUNT(*) FROM invoice_lines WHERE product_id=$id";
        used.Parameters.AddWithValue("$id", id);
        if (Convert.ToInt32(await used.ExecuteScalarAsync()) > 0)
            return ServiceResult.Fail("این کالا در فاکتورها استفاده شده و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");

        var moved = c.CreateCommand();
        moved.CommandText = "SELECT COUNT(*) FROM inventory_movements WHERE product_id=$id";
        moved.Parameters.AddWithValue("$id", id);
        if (Convert.ToInt32(await moved.ExecuteScalarAsync()) > 0)
            return ServiceResult.Fail("این کالا گردش انبار دارد و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");

        var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM products WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync() == 0
            ? ServiceResult.Fail("کالا یا خدمت مورد نظر یافت نشد.")
            : ServiceResult.Ok();
    }

    public async Task<ServiceResult> SetActiveAsync(int id, bool active)
    {
        if (!AccessSession.Can(Permission.ManageProducts)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE products SET is_active=$active WHERE id=$id";
        cmd.Parameters.AddWithValue("$active", active ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id);
        var affected = await cmd.ExecuteNonQueryAsync();
        return affected == 0 ? ServiceResult.Fail("کالا یا خدمت مورد نظر یافت نشد.") : ServiceResult.Ok();
    }
}