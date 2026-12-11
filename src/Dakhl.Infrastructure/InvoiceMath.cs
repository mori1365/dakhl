using Dakhl.Domain;

namespace Dakhl.Infrastructure;

/// <summary>
/// Shared invoice calculations. The journal builder and the inventory writer
/// must distribute an invoice-level discount over the lines in exactly the
/// same way, otherwise the stock value and the ledger can drift apart.
/// </summary>
internal static class InvoiceMath
{
    public static List<decimal> AllocateNetAmounts(Invoice invoice)
    {
        var lineNetTotal = invoice.Subtotal - invoice.DiscountTotal;
        var allocated = 0m;
        var result = new List<decimal>(invoice.Lines.Count);

        for (var i = 0; i < invoice.Lines.Count; i++)
        {
            var line = invoice.Lines[i];
            var amount = i == invoice.Lines.Count - 1
                ? lineNetTotal - allocated
                : invoice.Subtotal > 0
                    ? Math.Round(line.NetAmount * lineNetTotal / invoice.Subtotal, 2)
                    : 0m;
            allocated += amount;
            result.Add(amount);
        }

        return result;
    }
}
