// Author: AAmistAI
using MistModules.Simulator.Services;
namespace MistTests.Combat;
public sealed class AttributeWeightsTests
{
    private static readonly AttributeWeightsData Data = new(350, 90, 10, 110, [], [], []);
    [Fact]
    public void WearableMatchesServerRounding()
    {
        var result = AttributeWeightsService.Calculate(Data, new("Chest", false, 11), new("Heroic", 100), new(1, [6, 5, 4, 0, 0]), 50);
        Assert.Equal(new[] { 21, 17, 14, 0, 0 }, result);
    }
    [Theory]
    [InlineData(17, 33, 14)]
    [InlineData(11, 21, 9)]
    public void Level30HeroicChestUsesLoadedCoverage(float coverage, int stamina, int spirit)
    {
        // Weight 116: STA 7 / SPI 3. The working DB has coverage 17; client source has 11.
        var result = AttributeWeightsService.Calculate(Data, new("Chest", false, coverage),
            new("Heroic", 100), new(116, [0, 0, 7, 0, 3]), 30);
        Assert.Equal(new[] { 0, 0, stamina, 0, spirit }, result);
    }
    [Fact]
    public void WeaponRoundsBeforeApplyingWeaponMultiplier()
    {
        var result = AttributeWeightsService.Calculate(Data, new("Sword", true, 80), new("Heroic", 100), new(1, [6, 5, 4, 0, 0]), 50);
        Assert.Equal(new[] { 17, 14, 11, 0, 0 }, result);
    }
    [Fact]
    public void EmptyWeightsAreZeroAndPercentagesAreNormalized()
    {
        Assert.Equal(new int[5], AttributeWeightsService.Calculate(Data, new("Head", false, 9), new("Basic", 72), new(0, [0, 0, 0, 0, 0]), 50));
        Assert.Equal("40%", new AttributeWeight(1, [6, 5, 4, 0, 0]).Str);
    }
    [Theory]
    [InlineData(1, 3f)]
    [InlineData(2, 1.5f)]
    public void FewerAttributesUseServerBudgetAdjustment(int count, float adjustment)
    {
        var weights = count == 1 ? new[] { 1, 0, 0, 0, 0 } : new[] { 1, 1, 0, 0, 0 };
        var expected = (int)(count * (350 * 0.0099999998f * 50 * (float)Math.Pow(adjustment, 1f / (110 * 0.0099999998f)) * 90 * 0.0099999998f * 11 * 0.01f) / count * 100 * 0.0099999998f + 0.5f);
        Assert.Equal(expected, AttributeWeightsService.Calculate(Data, new("Chest", false, 11), new("Heroic", 100), new(1, weights), 50)[0]);
    }
    [Theory]
    [InlineData("str:6,dex:5,sta:4,int:0,spi:0", false)]
    [InlineData(" SPI : 0, INT:0, sta:4, dex:5, STR:6 ", false)]
    [InlineData("str:12,dex:10,sta:8,int:0,spi:0", true)]
    [InlineData("str:6,dex:4,sta:5,int:0,spi:0", true)]
    [InlineData("str:6,dex:5,sta:4,int:0", true)]
    [InlineData("str:6,dex:5,sta:4,int:0,spi:0,str:6", true)]
    [InlineData("str:no,dex:5,sta:4,int:0,spi:0", true)]
    [InlineData("str:6,dex:5,sta:4,int:0,unknown:0", true)]
    [InlineData("", true)]
    public void AliasValidationDetectsStaleOrInvalidAliases(string alias, bool mismatch)
    {
        var row = new AttributeWeight(1, [6, 5, 4, 0, 0], alias);
        Assert.Equal(mismatch, row.AliasMismatch);
        Assert.Contains(alias, row.AliasTooltip);
        Assert.Equal(mismatch, row.AliasTooltip.Contains("does not match"));
    }
    [Theory]
    [InlineData(new[] { 5, 0, 5, 0, 0 }, "1:1")]
    [InlineData(new[] { 0, 10, 0, 10, 0 }, "1:1")]
    [InlineData(new[] { 0, 2, 0, 3, 5 }, "5:3:2")]
    [InlineData(new[] { 10, 6, 4, 0, 0 }, "5:3:2")]
    [InlineData(new[] { 0, 0, 0, 0, 7 }, "1")]
    [InlineData(new[] { 0, 0, 0, 0, 0 }, "")]
    [InlineData(new[] { 7, 3, 0, 0, 0 }, "7:3")]
    public void RatiosIgnoreAttributeOrderZerosAndCommonScale(int[] values, string expected)
        => Assert.Equal(expected, new AttributeWeight(1, values).RatioKey);
    [Fact]
    public void TemporaryFormulaUsesOverridesWithoutChangingBaseline()
    {
        var weights = new AttributeWeight(116, [0, 0, 7, 0, 3]);
        var slot = new AttributeSlot("Chest", false, 17);
        var grade = new AttributeGrade("Heroic", 100);
        var temporary = Data with { Item = 700 };
        Assert.Equal(new[] { 0, 0, 65, 0, 28 }, AttributeWeightsService.Calculate(temporary, slot, grade, weights, 30));
        Assert.Equal(new[] { 0, 0, 33, 0, 14 }, AttributeWeightsService.Calculate(Data, slot, grade, weights, 30));
    }
    [Fact]
    public void EquipmentBudgetOverridesOnlyAffectTheirEquipmentType()
    {
        var weights = new AttributeWeight(1, [6, 5, 4, 0, 0]);
        var grade = new AttributeGrade("Heroic", 100);
        Assert.Equal(new int[5], AttributeWeightsService.Calculate(Data with { Wearable = 0 }, new("Chest", false, 17), grade, weights, 30));
        Assert.Equal(AttributeWeightsService.Calculate(Data, new("Sword", true, 80), grade, weights, 30),
            AttributeWeightsService.Calculate(Data with { Wearable = 0 }, new("Sword", true, 80), grade, weights, 30));
        Assert.Equal(new int[5], AttributeWeightsService.Calculate(Data with { Holdable = 0 }, new("Sword", true, 80), grade, weights, 30));
    }
    [Fact]
    public void ExtremeFormulaOverrideDoesNotOverflowToNegativeStats()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AttributeWeightsService.Calculate(Data with { Exponent = 1 },
            new("Chest", false, 17), new("Heroic", 100), new(1, [1, 0, 0, 0, 0]), 30));
    }
}
