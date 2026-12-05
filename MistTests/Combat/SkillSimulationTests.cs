// Author: AAmistAI
using System.Globalization;
using MistCore.Combat;
using MistCore.Localisation;
using MistCore.Db.Game.Editing;

namespace MistTests.Combat;

public sealed class SkillSimulationTests
{
    private static EntityRecord Effect(string table, params (string Key, object Value)[] changes)
    {
        var values = new Dictionary<string, object?>
        {
            ["damage_type_id"] = 2, ["use_fixed_damage"] = "f", ["use_fixed_heal"] = "f",
            ["fixed_min"] = 40, ["fixed_max"] = 60, ["level_md"] = 2f,
            ["level_va_start"] = 0, ["level_va_end"] = 0, ["use_level_damage"] = "f",
            ["use_level_heal"] = "f", ["dps_multiplier"] = 1.5f,
            ["dps_inc_multiplier"] = 2f, ["multiplier"] = 1f, ["weapon_slot_id"] = -1,
            ["use_mainhand_weapon"] = "f", ["use_ranged_weapon"] = "f", ["use_offhand_weapon"] = "f"
        };
        foreach (var (key, value) in changes) values[key] = value;
        return new(table, 1, [], values);
    }
    private static SimulationEffect Occurrence(EntityRecord effect, string origin = "Direct #1", string conditions = "") =>
        new(origin, effect.Table == "heal_effects" ? "HealEffect" : "DamageEffect", effect.Id, effect, 1, 99, true, conditions)
        { IsDirect = !origin.StartsWith("Plot", StringComparison.Ordinal) };
    private static SimulationSkill Skill(params SimulationEffect[] effects) =>
        new(1, "Test", 7, 1, 1, 1000, 0, false, "(ab_level * 1.6 + 8) * 3", effects, []);

    [Theory]
    [InlineData("fr", "Inactif : compétence de scénario uniquement")]
    [InlineData("de", "Inaktiv: Nur Skriptfertigkeit")]
    public void LocalisedOriginLabelsDoNotChangePlotOnlyFiltering(string culture, string inactiveStatus)
    {
        var prior = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var direct = Occurrence(Effect("damage_effects"), UiText.Format("Simulator.DirectEffectOriginFormat", 1));
            var plot = Occurrence(Effect("damage_effects"), UiText.Format("Simulator.PlotEffectOriginFormat", 2, 3)) with { IsDirect = false };
            var result = SkillSimulationCalculator.Calculate(Skill(direct, plot) with { PlotOnly = true }, new());
            Assert.Null(result.Hits[0].Range);
            Assert.Equal(inactiveStatus, result.Hits[0].Status);
            Assert.NotNull(result.Hits[1].Range);
        }
        finally { CultureInfo.CurrentUICulture = prior; }
    }

    [Fact]
    public void MagicPowerChangesOneHitWithoutSummingBranchAlternatives()
    {
        var occurrence = Occurrence(Effect("damage_effects"));
        var skill = Skill(occurrence, occurrence with { Origin = "Plot event #2", Conditions = "Plot branch", IsDirect = false });
        var result = SkillSimulationCalculator.Calculate(skill, new() { MagicPower = 250 });
        Assert.Equal(2, result.Hits.Count);
        // Server float thousandths conversion puts the upper endpoint just over 500 before Ceiling.
        Assert.All(result.Hits, h => Assert.Equal(new DamageRange(500, 501), h.Range));
        var changed = SkillSimulationCalculator.Calculate(skill, new() { MagicPower = 500 });
        Assert.All(changed.Hits, h => Assert.Equal(new DamageRange(1000, 1001), h.Range));
        Assert.Equal("Conditional preview", result.Hits[1].Status);
    }

    [Fact]
    public void HealingUsesHealPowerAndReconstructedFormulaLevelWithoutArmorOrDamageRounding()
    {
        var skill = Skill(Occurrence(Effect("heal_effects", ("use_level_heal", "t")))) with { CastingMilliseconds = 2000 };
        var result = SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 10, AbilityLevel = 5, HealPower = 500, MagicPower = 999 });
        var hit = Assert.Single(result.Hits);
        Assert.Equal("Healing", hit.Kind);
        Assert.Equal(new DamageRange(1558, 1558), hit.Range);
        Assert.Equal("Heal", hit.PowerType);
    }

    [Fact]
    public void HealTypedDamageUsesHealPowerAndRemainsDamage()
    {
        var result = SkillSimulationCalculator.Calculate(Skill(Occurrence(Effect("damage_effects", ("damage_type_id", 5)))),
            new() { HealPower = 25, MagicPower = 999 });
        var hit = Assert.Single(result.Hits);
        Assert.Equal("Damage", hit.Kind);
        Assert.Equal(new DamageRange(50, 51), hit.Range);
    }

    [Fact]
    public void PhysicalPowerOnlySuppliesSelectedWeaponSlotsAndExtraAttribute()
    {
        var skill = Skill(Occurrence(Effect("damage_effects", ("damage_type_id", 1), ("use_mainhand_weapon", "t"), ("weapon_slot_id", 15))));
        var result = SkillSimulationCalculator.Calculate(skill, new() { MeleePower = 100, MeleeExtraPower = 10, MagicPower = 999 });
        Assert.Equal(new DamageRange(170, 171), Assert.Single(result.Hits).Range);
    }

    [Fact]
    public void FixedHealingHasExclusiveIntegerMaximumAndDoesNotScaleWithPower()
    {
        var result = SkillSimulationCalculator.Calculate(Skill(Occurrence(Effect("heal_effects", ("use_fixed_heal", "t")))),
            new() { HealPower = 9999 });
        Assert.Equal(new DamageRange(40, 59), Assert.Single(result.Hits).Range);
    }

    [Fact]
    public void FixedDamageOverridesUnavailableLevelFormula()
    {
        var skill = Skill(Occurrence(Effect("damage_effects", ("use_fixed_damage", "t"), ("use_level_damage", "t")))) with { LevelDpsFormula = null };
        Assert.Equal(new DamageRange(40, 60), Assert.Single(SkillSimulationCalculator.Calculate(skill, new()).Hits).Range);
    }

    [Fact]
    public void PlotOnlySkillsDoNotPresentUnusedDirectEffectsAsActiveHits()
    {
        var row = Effect("damage_effects");
        var result = SkillSimulationCalculator.Calculate(Skill(Occurrence(row), Occurrence(row, "Plot event #2")) with { PlotOnly = true }, new());
        Assert.Null(result.Hits[0].Range);
        Assert.Contains("plot-only", result.Hits[0].Status);
        Assert.NotNull(result.Hits[1].Range);
    }

    [Fact]
    public void LockedAndOutOfLevelEffectsAreClearlyUnavailable()
    {
        var skill = Skill(Occurrence(Effect("damage_effects")) with { MinimumLevel = 20 }) with { RequiredAbilityLevel = 10 };
        Assert.Null(SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 9 }).Rank);
        var hit = Assert.Single(SkillSimulationCalculator.Calculate(skill, new() { AbilityLevel = 10, CharacterLevel = 19 }).Hits);
        Assert.Null(hit.Range);
        Assert.Contains("effect level", hit.Status);
    }

    [Fact]
    public void LearnedAbilityStartsAtRankOneAndEquipmentAddsRanks()
    {
        var skill = Skill(Occurrence(Effect("damage_effects"))) with { RequiredAbilityLevel = 3, LevelStep = 3 };
        var result = SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 6, BonusAbilityLevels = 4 });
        Assert.Equal((byte)1, result.BaseRank);
        Assert.Equal((byte)5, result.Rank);
    }

    [Fact]
    public void ZeroStepKeepsRankOneAndIgnoresBonusRanks()
    {
        var skill = Skill(Occurrence(Effect("damage_effects"))) with { LevelStep = 0 };
        var result = SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 55, BonusAbilityLevels = 7 });
        Assert.Equal((byte)1, result.BaseRank);
        Assert.Equal((byte)1, result.Rank);
        var later = SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 80, BonusAbilityLevels = 7 });
        Assert.Equal(result.Rank, later.Rank);
    }

    [Fact]
    public void BonusRankScalesLevelCurveAndVariance()
    {
        var skill = Skill(Occurrence(Effect("damage_effects", ("use_level_damage", "t"),
            ("level_va_start", 0), ("level_va_end", 50), ("dps_inc_multiplier", 0f)))) with { LevelStep = 1 };
        var ordinary = SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 1 });
        var bonus = SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 1, BonusAbilityLevels = 49 });
        Assert.Equal(new DamageRange(58, 59), Assert.Single(ordinary.Hits).Range);
        Assert.Equal(new DamageRange(264, 793), Assert.Single(bonus.Hits).Range);
    }

    [Theory]
    [InlineData("damage_effects", "use_level_damage")]
    [InlineData("heal_effects", "use_level_heal")]
    public void ZeroStepDamageAndHealingKeepFormulaLevelAtUnlockLevel(string table, string flag)
    {
        var skill = Skill(Occurrence(Effect(table, (flag, "t"), ("dps_inc_multiplier", 0f)))) with { LevelStep = 0 };
        var inputs = new SkillSimulationInputs { CharacterLevel = 20, HealPower = 0, MagicPower = 0 };
        var low = SkillSimulationCalculator.Calculate(skill, inputs);
        var high = SkillSimulationCalculator.Calculate(skill, inputs with { CharacterLevel = 68 });
        var bonus = SkillSimulationCalculator.Calculate(skill, inputs with { BonusAbilityLevels = 1 });
        Assert.Equal(Assert.Single(low.Hits).Range, Assert.Single(high.Hits).Range);
        Assert.Equal(Assert.Single(low.Hits).Range, Assert.Single(bonus.Hits).Range);
        Assert.Equal(1, bonus.FormulaLevel);
        Assert.Equal((byte)1, bonus.Rank);
    }

    [Theory]
    [InlineData(1, 1, 23, 0, 23, 23)]
    [InlineData(10, 5, 23, 0, 3, 20)]
    [InlineData(10, 0, 23, 0, 1, 10)]
    [InlineData(10, 5, 23, 2, 3, 20)]
    [InlineData(10, 0, 23, 2, 1, 10)]
    public void GeneralAbilityUsesCasterStartingLevelAndReconstructsFormulaLevel(
        int unlock, int step, int casterLevel, int bonus, int rank, int formulaLevel)
    {
        var skill = Skill(Occurrence(Effect("damage_effects"))) with
            { AbilityId = 0, RequiredAbilityLevel = unlock, LevelStep = step };
        var result = SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = casterLevel, BonusAbilityLevels = bonus });
        Assert.Equal((byte)rank, result.Rank);
        Assert.Equal(formulaLevel, result.FormulaLevel);
    }

    [Theory]
    [InlineData("damage_effects", "use_level_damage")]
    [InlineData("heal_effects", "use_level_heal")]
    public void LearnedDamageAndHealingScaleWithEquipmentRanksAfterUnlock(string table, string flag)
    {
        var skill = Skill(Occurrence(Effect(table, (flag, "t"), ("dps_inc_multiplier", 0f)))) with
            { RequiredAbilityLevel = 3, LevelStep = 3 };
        var inputs = new SkillSimulationInputs { CharacterLevel = 3, HealPower = 0, MagicPower = 0 };
        var first = SkillSimulationCalculator.Calculate(skill, inputs);
        var sameRank = SkillSimulationCalculator.Calculate(skill, inputs with { CharacterLevel = 5 });
        var second = SkillSimulationCalculator.Calculate(skill, inputs with { CharacterLevel = 6 });
        var bonus = SkillSimulationCalculator.Calculate(skill, inputs with { BonusAbilityLevels = 1 });
        Assert.Equal(3, first.FormulaLevel);
        Assert.Equal(3, second.FormulaLevel);
        Assert.Equal(6, bonus.FormulaLevel);
        Assert.Equal(Assert.Single(first.Hits).Range, Assert.Single(sameRank.Hits).Range);
        Assert.Equal(Assert.Single(first.Hits).Range, Assert.Single(second.Hits).Range);
        Assert.True(Assert.Single(bonus.Hits).Range!.Value.Mean > Assert.Single(first.Hits).Range!.Value.Mean);
        Assert.InRange(Assert.Single(first.Hits).Range!.Value.Mean, 76, 78);
    }

    [Fact]
    public void BonusRanksCannotUnlockSkillsAndRankOverflowIsRejected()
    {
        var skill = Skill(Occurrence(Effect("damage_effects"))) with { RequiredAbilityLevel = 10 };
        Assert.Null(SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 9, BonusAbilityLevels = 50 }).Rank);
        Assert.Equal((byte)255, SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 55, BonusAbilityLevels = 254 }).Rank);
        Assert.Null(SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 55, BonusAbilityLevels = 255 }).Rank);
        Assert.Null(SkillSimulationCalculator.Calculate(skill, new() { BonusAbilityLevels = -1 }).Rank);
    }

    [Fact]
    public void CastGrowthScalesLevelAndNominalPowerAndBindsBothFormulaVariables()
    {
        var skill = Skill(Occurrence(Effect("damage_effects", ("use_level_damage", "t"),
            ("level_md", 1f), ("dps_inc_multiplier", 1f)))) with
        { RequiredAbilityLevel = 10, LevelStep = 5, CastingIncrement = 100, LevelDpsFormula = "level + ab_level" };
        // Rank 2 -> formula 15, growth .5, level amount 45+.5, nominal cast 1500, power 150.
        var result = SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 55, BonusAbilityLevels = 1, MagicPower = 100 });
        Assert.Equal(new DamageRange(195, 196), Assert.Single(result.Hits).Range);
        Assert.Equal(15, result.FormulaLevel);
    }

    [Fact]
    public void EquipmentRankSelectsLearnedDirectEffectTier()
    {
        var skill = Skill(Occurrence(Effect("damage_effects")) with { MinimumLevel = 15, MaximumLevel = 19 }) with
        { RequiredAbilityLevel = 10, LevelStep = 5 };
        Assert.Null(Assert.Single(SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 55 }).Hits).Range);
        Assert.NotNull(Assert.Single(SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 55, BonusAbilityLevels = 1 }).Hits).Range);
        Assert.Null(Assert.Single(SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 55, BonusAbilityLevels = 2 }).Hits).Range);
    }

    [Fact]
    public void PlotEffectsDoNotInheritDirectEffectTierLimits()
    {
        var skill = Skill(Occurrence(Effect("damage_effects"), "Plot event #2", "Plot branch")) with
        { RequiredAbilityLevel = 10, LevelStep = 5 };
        var result = SkillSimulationCalculator.Calculate(skill, new() { CharacterLevel = 55, BonusAbilityLevels = 100 });
        Assert.Equal(510, result.FormulaLevel);
        Assert.NotNull(Assert.Single(result.Hits).Range);
    }

    [Fact]
    public void HealingUsesExtraPowerWeaponSpeedAndSelfTargetFactor()
    {
        var skill = Skill(Occurrence(Effect("heal_effects", ("weapon_slot_id", 15),
            ("dps_multiplier", 1f), ("self_target_multiplier", 0.5f)))) with { WeaponGcdId = 15 };
        var inputs = new SkillSimulationInputs { HealPower = 100, HealExtraPower = 100, WeaponSpeedMilliseconds = 1500, SelfTarget = true };
        Assert.Equal(new DamageRange(150, 150), Assert.Single(SkillSimulationCalculator.Calculate(skill, inputs).Hits).Range);
        Assert.Equal(new DamageRange(300, 300), Assert.Single(SkillSimulationCalculator.Calculate(skill, inputs with { SelfTarget = false }).Hits).Range);
    }

    [Theory]
    [InlineData("damage_effects", "use_fixed_damage", 60, 90)]
    [InlineData("heal_effects", "use_fixed_heal", 30, 44)]
    public void FixedEffectsApplyWeaponAndHealingSelfFactors(string table, string flag, int min, int max)
    {
        var skill = Skill(Occurrence(Effect(table, (flag, "t"), ("weapon_slot_id", 15),
            ("self_target_multiplier", 0.5f)))) with { WeaponGcdId = 15 };
        var hit = Assert.Single(SkillSimulationCalculator.Calculate(skill,
            new() { WeaponSpeedMilliseconds = 1500, SelfTarget = true }).Hits);
        Assert.Equal(new DamageRange(min, max), hit.Range);
    }

    [Fact]
    public void MissingAndUnsupportedFormulasFailPerEffectWithoutInventingZero()
    {
        var skill = Skill(Occurrence(Effect("damage_effects", ("use_level_damage", "t"))),
            Occurrence(Effect("heal_effects", ("use_fixed_heal", "t")))) with { LevelDpsFormula = "str * 2" };
        var result = SkillSimulationCalculator.Calculate(skill, new());
        Assert.Null(result.Hits[0].Range);
        Assert.Contains("Unsupported formula variable: str", result.Hits[0].Status);
        Assert.NotNull(result.Hits[1].Range);
    }

    [Theory]
    [InlineData("(ab_level * 1.6 + 8) * 3", 288)]
    [InlineData("2^3^2", 512)]
    [InlineData("-2^2", -4)]
    [InlineData("floor(55/3) + max(2,3)", 21)]
    [InlineData("1e2 + sqrt(9)", 103)]
    public void RestrictedFormulaEvaluatorHandlesArithmetic(string expression, float expected) =>
        Assert.Equal(expected, CombatFormula.Evaluate(expression, new Dictionary<string, double> { ["ab_level"] = 55 }), 3);

    [Theory]
    [InlineData("1/0")]
    [InlineData("sqrt(-1)")]
    [InlineData("unknown + 1")]
    [InlineData("1 +")]
    [InlineData("1; DELETE FROM skills")]
    public void RestrictedFormulaEvaluatorRejectsInvalidOrUnknownContent(string expression) =>
        Assert.Throws<FormatException>(() => CombatFormula.Evaluate(expression, new Dictionary<string, double>()));
}
