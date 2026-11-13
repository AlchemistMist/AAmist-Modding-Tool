// Author: AAmistAI
namespace MistModules.Trade.Services;

public sealed record CargoPriceIndex(long Stock, long PriceIndex, long Charge, string Label);
public sealed record PackPayout(long Base, long BeforeInterest, long Total, long Seller, long Crafter);

/// <summary>Rules from test-code SpecialtyManager, not a distance-based estimate.</summary>
public static class TradePricing
{
    public static long BasePrice(long refund, long profit, long ratio)
    {
        if (refund < 0 || profit < 0 || ratio < 0) throw new ArgumentException("Pack price values cannot be negative.");
        return checked((int)(Math.Floor(profit * (ratio / 1000d)) + refund));
    }

    public static PackPayout Pack(long refund, long profit, long ratio, int demandPercent,
        uint freshnessRate, float eventMultiplier, double interestPercent, int sellerShare, bool split)
    {
        if (demandPercent < 0 || freshnessRate == 0 || !float.IsFinite(eventMultiplier) || eventMultiplier <= 0
            || !double.IsFinite(interestPercent) || interestPercent < 0 || sellerShare is < 1 or > 10)
            throw new ArgumentException("Invalid demand, freshness, event, interest or seller share.");
        var basis = BasePrice(refund, profit, ratio);
        var before = basis * (demandPercent / 100m) * (freshnessRate / 1000m) * (decimal)eventMultiplier;
        var total = Round(before * (100m + (decimal)interestPercent) / 100m);
        var seller = split ? Round(total * (sellerShare / 10m)) : total;
        return new(basis, Round(before), total, seller, total - seller);
    }

    public static CargoPriceIndex SelectIndex(IReadOnlyList<CargoPriceIndex> indices, uint stock)
    {
        var fallback = indices.Where(i => i.Stock < 0).ToArray();
        if (fallback.Length != 1) throw new InvalidOperationException("Cargo needs exactly one negative-stock fallback price row.");
        return indices.Where(i => i.Stock >= 0).OrderBy(i => i.Stock).FirstOrDefault(i => stock <= i.Stock) ?? fallback[0];
    }

    public static ulong Cargo(long refund, long profit, long ratio, CargoPriceIndex index, float eventMultiplier)
    {
        if (refund < 0 || profit < 0 || ratio < 0 || index.PriceIndex <= 0 || index.Charge <= 0
            || !float.IsFinite(eventMultiplier) || eventMultiplier <= 0) throw new ArgumentException("Invalid cargo price values.");
        // Preserve the server's single-precision operations and half-up rounding.
        var raw = refund + (ratio / 1000f * profit);
        var price = raw * (index.PriceIndex / 1000f) * (index.Charge / 1000f) * eventMultiplier;
        var rounded = MathF.Floor(price + 0.5f);
        if (!float.IsFinite(rounded) || rounded < 0 || rounded >= ulong.MaxValue) throw new OverflowException("Cargo price is outside the supported range.");
        return (ulong)rounded;
    }

    public static int Coins(long money, int unitsPerCoin)
    {
        if (money < 0 || unitsPerCoin <= 0) throw new ArgumentException("Invalid coin conversion.");
        var rounded = MathF.Floor((float)money / unitsPerCoin + 0.5f);
        if (!float.IsFinite(rounded) || rounded >= int.MaxValue) throw new OverflowException("Coin payout is outside the supported range.");
        return (int)rounded;
    }

    public static long Round(decimal value) => checked((long)decimal.Round(value, 0, MidpointRounding.AwayFromZero));
    public static string Money(long value) => $"{value / 10000}g {value % 10000 / 100}s {value % 100}c";
}
