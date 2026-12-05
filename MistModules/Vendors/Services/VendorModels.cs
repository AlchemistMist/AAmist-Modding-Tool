// Author: AAmistAI
using MistCore.Localisation;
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
        if (currencyId < 0) return new(UiText.Get("Vendors.PriceUnavailable"), currency, UiText.Get("Vendors.UnsupportedShopTypeHint"));
        long cost; string source;
        if (kind == 7 || stockCost > 0) { cost = stockCost; source = UiText.Get("Vendors.StockCostOverridePriceSource"); }
        else if (item.Prices.TryGetValue(currencyId, out cost)) source = UiText.Format("Vendors.ItemPriceCurrencySource", currencyId);
        else return new(UiText.Get("Vendors.NoPrice"), currency, UiText.Get("Vendors.MissingCurrencyPriceHint"));
        if (cost < 0) return new(UiText.Get("Vendors.InvalidPrice"), currency, source);
        var amount = currencyId == 0 ? FormatMoney(cost) : UiText.Format("Vendors.CurrencyAmount", cost);
        return new(amount, currency, source);
    }
    public static string CurrencyName(long kind, long currencyItem, string? currencyName) => kind switch
    {
        0 => UiText.Get("Vendors.GoldCurrency"), 1 => UiText.Get("Vendors.HonorCurrency"), 3 => UiText.Get("Vendors.VocationCurrency"), 6 => UiText.Get("Vendors.ContributionCurrency"),
        7 => currencyName ?? UiText.Format("Vendors.ItemIdFallback", currencyItem), _ => UiText.Format("Vendors.ShopTypeFallback", kind)
    };
    private static string FormatMoney(long copper) => UiText.Format("Vendors.GoldAmount", copper / 10000m);
}
