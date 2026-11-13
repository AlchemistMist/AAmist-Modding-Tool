// Author: AAmistAI
using System.Globalization;
namespace MistModules.Vendors.Services;

public sealed record VendorSearchRow(long Id, string Name, string Currency, long Items);
public sealed record VendorPage(List<VendorSearchRow> Rows, long Total);
public sealed record VendorItem(string Name, string? IconFilename, Dictionary<long, long> Prices);
public sealed record VendorPrice(string Amount, string Currency, string Source)
{
    public static VendorPrice Resolve(long kind, long currencyItem, long stockCost, VendorItem item, string? currencyName)
    {
        var currencyId = kind switch { 0 => 0L, 1 => 1L, 3 => 2L, 6 or 7 => 5L, _ => -1L };
        var currency = CurrencyName(kind, currencyItem, currencyName);
        if (currencyId < 0) return new("Unavailable", currency, "This shop type is not supported by the server.");
        long cost; string source;
        if (kind == 7 || stockCost > 0) { cost = stockCost; source = "Stock cost override"; }
        else if (item.Prices.TryGetValue(currencyId, out cost)) source = $"Item price (currency {currencyId})";
        else return new("No price", currency, "No item_prices row exists for this shop's currency.");
        if (cost < 0) return new("Invalid price", currency, source);
        var amount = currencyId == 0 ? FormatMoney(cost) : cost.ToString("N0", CultureInfo.InvariantCulture);
        return new(amount, currency, source);
    }
    public static string CurrencyName(long kind, long currencyItem, string? currencyName) => kind switch
    {
        0 => "Gold", 1 => "Honor", 3 => "Vocation badges", 6 => "Contribution points",
        7 => currencyName ?? $"Item #{currencyItem}", _ => $"Shop type {kind}"
    };
    private static string FormatMoney(long copper) => (copper / 10000m).ToString("0.####", CultureInfo.InvariantCulture);
}
