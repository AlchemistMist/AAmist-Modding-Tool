// Author: AAmistAI
using MistCore.Combat;

namespace MistTests.Combat;

public sealed class MistTestCombatRulesTests
{
    [Theory]
    [InlineData(10, 10, 5, 1)]
    [InlineData(14, 10, 5, 1)]
    [InlineData(15, 10, 5, 2)]
    [InlineData(50, 10, 5, 9)]
    [InlineData(50, 10, 0, 1)]
    public void AbilityLevelMapsToDiscreteRank(int ability, int required, int step, byte expected)
        => Assert.Equal(expected, MistTestCombatRules.SkillRank(ability, required, step));

    [Fact]
    public void PlayerEquipmentRankDoesNotOverflowUnusedNativeRank()
    {
        Assert.Equal((byte)1, MistTestCombatRules.PlayerSkillRank(255, 0, 1, 7, 0));
    }

    [Theory]
    [InlineData(15, 15, 1500, 1.5f)]
    [InlineData(18, 15, 1500, 1.5f)]
    [InlineData(14, 15, 1500, 1f)]
    [InlineData(19, 15, 1500, 1f)]
    [InlineData(15, -1, 1500, 1f)]
    [InlineData(15, 15, 0, 1f)]
    public void WeaponFactorRequiresBothSkillAndEffectWeaponGates(int skillSlot, int effectSlot, int speed, float expected)
        => Assert.Equal(expected, MistTestCombatRules.WeaponEffectFactor(skillSlot, effectSlot, speed));

    [Fact]
    public void LockedSkillsAndRankOverflowAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MistTestCombatRules.SkillRank(9, 10, 5));
        Assert.Throws<OverflowException>(() => MistTestCombatRules.SkillRank(1000, 0, 1));
    }

    [Fact]
    public void PlayerVarianceInterpolatesAndNpcVariancePreservesIntegerDivision()
    {
        var low = MistTestCombatRules.LevelDamage(1, 100, 2, 10, 30);
        Assert.Equal(new DamageRange(180.5f, 220.5f), low);
        var middle = MistTestCombatRules.LevelDamage(2, 100, 2, 10, 30);
        Assert.True(middle.Minimum < low.Minimum);
        Assert.True(middle.Maximum > low.Maximum);
        Assert.Equal(low, MistTestCombatRules.LevelDamage(49, 100, 2, 10, 30, isNpc: true));
        Assert.Equal(new DamageRange(140.5f, 260.5f), MistTestCombatRules.LevelDamage(50, 100, 2, 10, 30));
    }

    [Fact]
    public void LevelDpsRetainsFractionalFormulaResults()
        => Assert.Equal(new DamageRange(100.75f, 100.75f),
            MistTestCombatRules.LevelDamage(1, 100.25f, 1, 0, 0));

    [Fact]
    public void StatPercentBonusesCompoundAfterBothFlatGroupsAndBeforeLimits()
    {
        Assert.Equal(187.2, MistTestCombatRules.ApplyStatBonuses(100, [20], [10], [20, 20], []), 5);
        Assert.Equal(168.48, MistTestCombatRules.ApplyStatBonuses(100, [20], [10], [20, 20], [-10]), 5);
        Assert.Equal(150, MistTestCombatRules.ApplyStatBonuses(100, [20], [10], [20, 20], [], maximum: 150));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            MistTestCombatRules.ApplyStatBonuses(100, [], [], [double.NaN], []));
    }

    [Fact]
    public void VariableDamageUsesThousandthsAndTemplateCastTimeFloor()
    {
        Assert.Equal(250, MistTestCombatRules.VariableDamage(100000, 50000, 2, 1, 0), 3);
        Assert.Equal(250, MistTestCombatRules.VariableDamage(100000, 50000, 2, 1, 500), 3);
        Assert.Equal(500, MistTestCombatRules.VariableDamage(100000, 50000, 2, 1, 2000), 3);
    }

    [Fact]
    public void SelectedWeaponsConvertBeforeAdditionToPreserveRoundedMaximum()
    {
        var weaponPower = 3864144 * 0.001f + 5371856 * 0.001f;
        var contribution = MistTestCombatRules.VariableDamageFromWeaponPower(weaponPower, 0, 1, 0, 1000);
        var damage = MistTestCombatRules.ComposeDamage(new(0, 0), contribution, true, true, 0, 1, 1);
        Assert.Equal(new DamageRange(9236, 9237), damage);
    }

    [Fact]
    public void WeaponSpreadAndRoundingPrecedeAntiVictimMultiplier()
    {
        var range = MistTestCombatRules.ComposeDamage(new(0, 0), 10.3f, true, true, 10, 1, 1, 1.5f);
        Assert.Equal(new DamageRange(13.5f, 18), range);
        Assert.Equal(new DamageRange(110, 210),
            MistTestCombatRules.ComposeDamage(new(100, 200), 10, true, false, 10, 1, 1));
        Assert.Equal(new DamageRange(13.5f, 18),
            MistTestCombatRules.ComposeDamage(new(0, 0), 10.3f, false, true, 10, 1, 1, weaponFactor: 1.5f));
    }

    [Theory]
    [InlineData(CombatDamageType.Melee, 500)]
    [InlineData(CombatDamageType.Ranged, 500)]
    [InlineData(CombatDamageType.Magic, 1000)]
    [InlineData(CombatDamageType.Heal, 1000)]
    [InlineData(CombatDamageType.Siege, 1000)]
    [InlineData(CombatDamageType.Other, 1000)]
    public void DamageChannelsSelectTheirOwnDefense(CombatDamageType type, float expected)
    {
        var result = MistTestCombatRules.Analyze(new(1000, 1000), type,
            new() { Armor = 5300 }, new(0, 50), false);
        Assert.Equal(expected, result.NormalDamage.Minimum);
    }

    [Fact]
    public void PvpToughnessIsSeparateFromArmorAndPenetrationCannotMakeDefenseNegative()
    {
        var target = new DamageTarget { Armor = 5300, DefensePenetration = 6000, Toughness = 8000 };
        var pvp = MistTestCombatRules.Analyze(new(1000, 1000), CombatDamageType.Melee, target, new(0, 50), true);
        var pve = MistTestCombatRules.Analyze(new(1000, 1000), CombatDamageType.Melee, target, new(0, 50), false);
        Assert.Equal(0, pvp.EffectiveDefense);
        Assert.Equal(0.5f, pvp.ToughnessReduction);
        Assert.Equal(500, pvp.NormalDamage.Minimum);
        Assert.Equal(1000, pve.NormalDamage.Minimum);
    }

    [Theory]
    [InlineData(999, 0.2f, 1.41f)]
    [InlineData(1000, 0.17f, 1.4f)]
    [InlineData(2000, 0.14f, 1.3f)]
    public void FlexibilityRetainsIntegerThresholds(int flexibility, float chance, float multiplier)
    {
        Assert.Equal(chance, MistTestCombatRules.CriticalProbability(20, flexibility), 5);
        Assert.Equal(multiplier, MistTestCombatRules.CriticalMultiplier(50, flexibility), 5);
    }

    [Fact]
    public void ExpectedDamageIncludesCritAndHitProbabilityWithoutEarlyTruncation()
    {
        var result = MistTestCombatRules.Analyze(new(100, 200), CombatDamageType.Magic,
            new(), new(20, 50), false, hitProbability: 0.8f);
        Assert.Equal(new DamageRange(100, 200), result.NormalDamage);
        Assert.Equal(new DamageRange(150, 300), result.CriticalDamage);
        Assert.Equal(132, result.ExpectedDamageBeforeTruncation, 4);
        Assert.Equal((10, 11), new DamageRange(10.9f, 11.9f).ToPacketBounds());
    }

    [Fact]
    public void GeneralIncomingMultiplierOnlyAppliesToSiegeAndOtherInThisSource()
    {
        var target = new DamageTarget { IncomingTypeMultiplier = 0.5f, IncomingGeneralMultiplier = 0.25f };
        float Normal(CombatDamageType type) => MistTestCombatRules.Analyze(new(100, 100), type,
            target, new(100, 50), false).NormalDamage.Minimum;
        Assert.Equal(50, Normal(CombatDamageType.Melee));
        Assert.Equal(12.5f, Normal(CombatDamageType.Siege));
        Assert.Equal(25, Normal(CombatDamageType.Other));
        Assert.Equal(0, MistTestCombatRules.Analyze(new(100, 100), CombatDamageType.Siege,
            target, new(100, 50), false).CriticalProbability);
    }

    [Fact]
    public void InvalidInputsAreRejectedAndCritProbabilityIsBounded()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DamageRange(float.NaN, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DamageRange(2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MistTestCombatRules.RatingReduction(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => MistTestCombatRules.EffectiveDefense(-1, 0));
        Assert.Equal(0, MistTestCombatRules.CriticalProbability(1, 10000));
        Assert.Equal(1, MistTestCombatRules.CriticalProbability(200, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => MistTestCombatRules.Analyze(new(1, 1),
            CombatDamageType.Melee, new(), new(0, 0), false, hitProbability: float.PositiveInfinity));
    }
}
