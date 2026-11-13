// Author: AAmistAI
using MistModules.Trade.Services;
namespace MistTests.Trade;

public sealed class TradePricingTests
{
    [Fact]
    public void Pack_FloorsBaseAndRoundsPayoutAndSellerShare()
    {
        var p = TradePricing.Pack(100,1001,500,130,1150,1.2f,2,8,true);
        Assert.Equal(600,p.Base); Assert.Equal(1076,p.BeforeInterest); Assert.Equal(1098,p.Total);
        Assert.Equal(878,p.Seller); Assert.Equal(220,p.Crafter);
        Assert.Equal(1,TradePricing.Round(0.5m));
    }
    [Theory]
    [InlineData(0,1300)] [InlineData(30,1300)] [InlineData(31,1100)] [InlineData(80,1100)] [InlineData(81,700)]
    public void Cargo_SelectsInclusiveStockThreshold(uint stock,long expected)
    {
        CargoPriceIndex[] indices = [new(-1,700,1000,"Fallback"),new(80,1100,1000,"Normal"),new(30,1300,1000,"Limited")];
        var selected = TradePricing.SelectIndex(indices,stock); Assert.Equal(expected,selected.PriceIndex);
        Assert.Equal((ulong)(11000*expected/1000),TradePricing.Cargo(10000,1000,1000,selected,1));
    }
    [Fact]
    public void Cargo_UsesChargeAndEventAndRequiresOneFallback()
    {
        Assert.Equal(17160ul,TradePricing.Cargo(10000,1000,1000,new(30,1300,1200,""),1));
        Assert.Throws<InvalidOperationException>(() => TradePricing.SelectIndex([],1));
        Assert.Throws<InvalidOperationException>(() => TradePricing.SelectIndex([new(-1,1,1,""),new(-2,1,1,"")],1));
    }
    [Fact]
    public void Coins_UsesServerHalfUpRounding()
    {
        Assert.Equal(1,TradePricing.Coins(12500,25000)); Assert.Equal(0,TradePricing.Coins(12499,25000));
    }
    [Theory]
    [InlineData(0,20)] [InlineData(189,10)] [InlineData(198,0)] [InlineData(200,0)]
    public void Production_RequiresEverySupplyAndCompleteBatchCapacity(long stock,long expected)
    {
        Assert.Equal(expected,CargoRulesService.Produced(stock,200,5,[(10,2),(13,3)]));
    }
    [Fact]
    public void Prices_RejectInvalidInputs()
    {
        Assert.Throws<ArgumentException>(() => TradePricing.Pack(1,0,1000,130,0,1,2,8,false));
        Assert.Throws<ArgumentException>(() => TradePricing.Cargo(1,0,1000,new(1,1000,1000,""),float.NaN));
        Assert.Throws<ArgumentException>(() => CargoRulesService.Produced(0,200,5,[(1,0)]));
    }
}
