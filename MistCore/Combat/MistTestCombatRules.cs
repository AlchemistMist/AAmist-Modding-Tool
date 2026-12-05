// Author: AAmistAI
using MistCore.Localisation;

namespace MistCore.Combat;

public enum CombatDamageType { Melee, Ranged, Magic, Heal, Siege, Other }

/// <summary>
/// Pure functions matching the inspected test-code DamageEffect.cs and Skill.cs.
/// Inputs are resolved server attributes, not raw item stats. See docs/combat-foundation.md.
/// </summary>
public static class MistTestCombatRules
{
    public const string SourceRevision = "1fc66840b61608c291cfb31308c5605265aadd4d";
    public const float DefenseConstant = 5300f;
    public const float ToughnessConstant = 8000f;

    /// <summary>Unavailable skills are rejected instead of reproducing an unchecked byte wrap.</summary>
    public static byte SkillRank(int abilityLevel, int requiredAbilityLevel, int levelStep)
    {
        NonNegative(abilityLevel, nameof(abilityLevel));
        NonNegative(requiredAbilityLevel, nameof(requiredAbilityLevel));
        NonNegative(levelStep, nameof(levelStep));
        if (abilityLevel < requiredAbilityLevel)
            throw new ArgumentOutOfRangeException(nameof(abilityLevel), UiText.Get("Simulator.SkillNotUnlocked"));
        return levelStep == 0 ? (byte)1 : checked((byte)((abilityLevel - requiredAbilityLevel) / levelStep + 1));
    }

    /// <summary>Player learned stepped abilities start at rank one after unlock; native skills retain progression.</summary>
    public static byte PlayerSkillRank(int progressionLevel, int requiredAbilityLevel, int levelStep,
        int abilityId, int bonusRanks)
    {
        NonNegative(bonusRanks, nameof(bonusRanks));
        if (abilityId != 0 && levelStep > 0)
        {
            // Validate the original unlock without narrowing a native rank that this policy replaces.
            SkillRank(progressionLevel, requiredAbilityLevel, 0);
            return checked((byte)(1 + bonusRanks));
        }
        return SkillRank(progressionLevel, requiredAbilityLevel, levelStep);
    }

    /// <summary>Reconstructs the server formula level from the accepted cast's rank.</summary>
    public static int SkillFormulaLevel(byte skillRank, int requiredAbilityLevel, int levelStep)
    {
        if (skillRank == 0) throw new ArgumentOutOfRangeException(nameof(skillRank));
        NonNegative(requiredAbilityLevel, nameof(requiredAbilityLevel));
        NonNegative(levelStep, nameof(levelStep));
        return checked(requiredAbilityLevel + (skillRank - 1) * levelStep);
    }

    public static double CastGrowth(int formulaLevel, int requiredAbilityLevel, int castingIncrement)
        => Math.Max(0d, (formulaLevel - requiredAbilityLevel) * (double)castingIncrement / 1000d);

    public static double NominalCastTime(int templateCastingMilliseconds, double growth)
        => templateCastingMilliseconds * (1d + growth);

    public static float WeaponEffectFactor(int weaponGcdId, int effectWeaponSlotId, int weaponSpeedMilliseconds)
    {
        NonNegative(weaponSpeedMilliseconds, nameof(weaponSpeedMilliseconds));
        return effectWeaponSlotId < 0 || weaponGcdId is < 15 or > 18 || weaponSpeedMilliseconds == 0
            ? 1f : weaponSpeedMilliseconds / 1000f;
    }

    /// <summary>Player variance interpolates continuously; NPCs retain the legacy integer division.</summary>
    public static DamageRange LevelDamage(byte skillRank, float levelDps, float levelMultiplier,
        int varianceStartPercent, int varianceEndPercent, float growth = 0, bool isNpc = false)
    {
        if (skillRank == 0) throw new ArgumentOutOfRangeException(nameof(skillRank));
        NonNegative(levelDps, nameof(levelDps));
        NonNegative(levelMultiplier, nameof(levelMultiplier));
        NonNegative(growth, nameof(growth));
        var amount = levelDps * levelMultiplier * (1f + growth);
        var progression = isNpc ? (skillRank - 1) / 49 : (skillRank - 1) / 49f;
        var variance = (progression * (varianceEndPercent - varianceStartPercent)
            + varianceStartPercent) * 0.01f;
        return new(amount - variance * amount + 0.5f, (variance + 1) * amount + 0.5f);
    }

    /// <summary>Server DPS attributes use thousandths. Casting time is the template time in milliseconds.</summary>
    public static float VariableDamage(int selectedWeaponDps, int statDps, float weaponMultiplier,
        float statMultiplier, double templateCastingMilliseconds)
        => VariableDamageFromWeaponPower(selectedWeaponDps * 0.001f, statDps, weaponMultiplier,
            statMultiplier, templateCastingMilliseconds);

    /// <summary>Weapon power is the sum after converting each selected weapon attribute from thousandths.</summary>
    public static float VariableDamageFromWeaponPower(float selectedWeaponPower, int statDps, float weaponMultiplier,
        float statMultiplier, double templateCastingMilliseconds)
    {
        NonNegative(selectedWeaponPower, nameof(selectedWeaponPower));
        NonNegative(statDps, nameof(statDps));
        NonNegative(weaponMultiplier, nameof(weaponMultiplier));
        NonNegative(statMultiplier, nameof(statMultiplier));
        if (!double.IsFinite(templateCastingMilliseconds) || templateCastingMilliseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(templateCastingMilliseconds));
        var contribution = weaponMultiplier * selectedWeaponPower
            + statDps * 0.001f * statMultiplier;
        return contribution * (float)(Math.Max(1000d, templateCastingMilliseconds) / 1000d);
    }

    /// <summary>Composes player damage, with weapon speed applied after rounding and anti-victim scaling.</summary>
    public static DamageRange ComposeDamage(DamageRange levelDamage, float variableDamage,
        bool requiresWeapon, bool hasUsableWeapon, float weaponVariancePercent,
        float effectMultiplier, float outgoingMultiplier, float antiVictimMultiplier = 1, float weaponFactor = 1)
    {
        NonNegative(variableDamage, nameof(variableDamage));
        NonNegative(weaponVariancePercent, nameof(weaponVariancePercent));
        NonNegative(effectMultiplier, nameof(effectMultiplier));
        NonNegative(outgoingMultiplier, nameof(outgoingMultiplier));
        NonNegative(antiVictimMultiplier, nameof(antiVictimMultiplier));
        NonNegative(weaponFactor, nameof(weaponFactor));
        var spread = hasUsableWeapon ? weaponVariancePercent * variableDamage * 0.01f : 0;
        var range = new DamageRange(levelDamage.Minimum + variableDamage - spread,
                levelDamage.Maximum + variableDamage + spread);
        return range.Scale(effectMultiplier).Scale(outgoingMultiplier).RoundOutwards().Scale(antiVictimMultiplier).Scale(weaponFactor);
    }

    public static float EffectiveDefense(int defense, int penetration)
    {
        NonNegative(defense, nameof(defense));
        NonNegative(penetration, nameof(penetration));
        return Math.Max(0f, (float)defense - penetration);
    }

    /// <summary>Returns the fraction removed, not the fraction of damage remaining.</summary>
    public static float RatingReduction(float rating, float constant)
    {
        NonNegative(rating, nameof(rating));
        if (!float.IsFinite(constant) || constant <= 0) throw new ArgumentOutOfRangeException(nameof(constant));
        return rating / (rating + constant);
    }

    /// <summary>CriticalChancePercent is in percentage points; the return value is a probability from 0 to 1.</summary>
    public static float CriticalProbability(float criticalChancePercent, int flexibility)
    {
        NonNegative(criticalChancePercent, nameof(criticalChancePercent));
        NonNegative(flexibility, nameof(flexibility));
        return Math.Clamp((criticalChancePercent - flexibility / 1000 * 3) / 100f, 0, 1);
    }

    /// <summary>Bonus is extra percent, e.g. 50 means 1.5 times damage before flexibility.</summary>
    public static float CriticalMultiplier(float criticalBonusPercent, int flexibility)
    {
        NonNegative(criticalBonusPercent, nameof(criticalBonusPercent));
        NonNegative(flexibility, nameof(flexibility));
        // Do not clamp: even surprising results should expose the source server's arithmetic.
        return 1 + (criticalBonusPercent - flexibility / 100) / 100;
    }

    /// <summary>
    /// Unit.CalculateWithBonuses order: static flat, dynamic flat, static percent, dynamic percent.
    /// Dynamic values must already be evaluated. Supply limits only when the server applies that row.
    /// This is not the alternate table-order aggregation used by some NPC and vehicle getters.
    /// </summary>
    public static double ApplyStatBonuses(double baseValue, IEnumerable<double> staticFlat,
        IEnumerable<double> dynamicFlat, IEnumerable<double> staticPercent, IEnumerable<double> dynamicPercent,
        double? minimum = null, double? maximum = null)
    {
        ArgumentNullException.ThrowIfNull(staticFlat);
        ArgumentNullException.ThrowIfNull(dynamicFlat);
        ArgumentNullException.ThrowIfNull(staticPercent);
        ArgumentNullException.ThrowIfNull(dynamicPercent);
        var lower = minimum ?? double.NegativeInfinity;
        var upper = maximum ?? double.PositiveInfinity;
        if (!double.IsFinite(baseValue) || minimum is { } min && !double.IsFinite(min)
            || maximum is { } max && !double.IsFinite(max) || lower > upper)
            throw new ArgumentOutOfRangeException(nameof(baseValue));
        var result = baseValue;
        foreach (var value in staticFlat) Add(value, false);
        foreach (var value in dynamicFlat) Add(value, false);
        foreach (var value in staticPercent) Add(value, true);
        foreach (var value in dynamicPercent) Add(value, true);
        return Math.Clamp(result, lower, upper);

        void Add(double value, bool percent)
        {
            if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
            result += percent ? result * value / 100f : value;
            if (!double.IsFinite(result)) throw new OverflowException(UiText.Get("Simulator.StatBonusesOverflow"));
        }
    }

    /// <summary>
    /// Analyses one damage effect after fixed damage, skill modifiers, DoT and charge adjustments.
    /// Expected damage is continuous and assumes a uniform roll and caller-supplied hit probability.
    /// </summary>
    public static DamageAnalysis Analyze(DamageRange preparedDamage, CombatDamageType damageType,
        DamageTarget target, CriticalStats critical, bool isPlayerVersusPlayer,
        float targetBuffMultiplier = 1, float hitProbability = 1)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(critical);
        if (!Enum.IsDefined(damageType)) throw new ArgumentOutOfRangeException(nameof(damageType));
        NonNegative(targetBuffMultiplier, nameof(targetBuffMultiplier));
        if (!float.IsFinite(hitProbability) || hitProbability < 0 || hitProbability > 1)
            throw new ArgumentOutOfRangeException(nameof(hitProbability));
        NonNegative(target.Toughness, nameof(target.Toughness));
        NonNegative(target.IncomingTypeMultiplier, nameof(target.IncomingTypeMultiplier));
        NonNegative(target.IncomingGeneralMultiplier, nameof(target.IncomingGeneralMultiplier));
        var defense = damageType switch
        {
            CombatDamageType.Melee or CombatDamageType.Ranged => EffectiveDefense(target.Armor, target.DefensePenetration),
            CombatDamageType.Magic or CombatDamageType.Heal => EffectiveDefense(target.MagicResistance, target.MagicPenetration),
            _ => 0f
        };
        var mitigation = RatingReduction(defense, DefenseConstant);
        var toughness = isPlayerVersusPlayer ? RatingReduction(target.Toughness, ToughnessConstant) : 0;
        var chance = CriticalProbability(critical.ChancePercent, target.Flexibility);
        if (damageType is CombatDamageType.Siege or CombatDamageType.Other) chance = 0;
        var critMultiplier = CriticalMultiplier(critical.BonusPercent, target.Flexibility);
        var incoming = damageType switch
        {
            CombatDamageType.Siege => target.IncomingTypeMultiplier * target.IncomingGeneralMultiplier,
            CombatDamageType.Other => target.IncomingGeneralMultiplier,
            _ => target.IncomingTypeMultiplier
        };
        var tagged = preparedDamage.Scale(targetBuffMultiplier);
        var toughened = tagged.Scale(1 - toughness);
        var normal = toughened.Scale(incoming).Scale(1 - mitigation);
        var criticalDamage = toughened.Scale(critMultiplier).Scale(incoming).Scale(1 - mitigation);
        return new(preparedDamage, tagged, toughened, defense, mitigation, toughness,
            chance, normal, criticalDamage,
            hitProbability * (normal.Mean * (1 - chance) + criticalDamage.Mean * chance));
    }

    private static void NonNegative(float value, string name)
    {
        if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(name);
    }
}

/// <summary>Defences belong to the target; penetration values belong to the attacker.</summary>
public sealed record DamageTarget
{
    public int Armor { get; init; }
    public int MagicResistance { get; init; }
    public int DefensePenetration { get; init; }
    public int MagicPenetration { get; init; }
    public int Toughness { get; init; }
    public int Flexibility { get; init; }
    public float IncomingTypeMultiplier { get; init; } = 1;
    public float IncomingGeneralMultiplier { get; init; } = 1;
}

public sealed record CriticalStats(float ChancePercent, float BonusPercent);

public sealed record DamageAnalysis(DamageRange PreparedDamage, DamageRange AfterTargetBuff,
    DamageRange AfterToughness, float EffectiveDefense, float DefenseReduction, float ToughnessReduction,
    float CriticalProbability, DamageRange NormalDamage, DamageRange CriticalDamage,
    double ExpectedDamageBeforeTruncation);
