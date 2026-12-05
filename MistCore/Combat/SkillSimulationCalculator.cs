// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;
using MistCore.Db.Game.Editing;

namespace MistCore.Combat;

/// <summary>Normal per-hit previews for resolved effect definitions, against a neutral target.</summary>
public static class SkillSimulationCalculator
{
    public static SkillSimulationResult Calculate(SimulationSkill skill, SkillSimulationInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(inputs);
        var notes = skill.Notes.ToList();
        var hits = new List<SimulationHit>();
        if (inputs.CharacterLevel < 1 || inputs.CharacterLevel > 255)
            return new(null, [], [.. notes, UiText.Get("Simulator.CharacterLevelOutOfRange")]);
        if (inputs.BonusAbilityLevels < 0 || inputs.BonusAbilityLevels > 254)
            return new(null, [], [.. notes, UiText.Get("Simulator.BonusLevelsOutOfRange")]);
        byte rank, baseRank;
        int formulaLevel;
        try
        {
            // Character level approximates tree level for unlock eligibility in this player preview.
            baseRank = MistTestCombatRules.PlayerSkillRank(inputs.CharacterLevel, skill.RequiredAbilityLevel, skill.LevelStep, skill.AbilityId, 0);
            rank = MistTestCombatRules.PlayerSkillRank(inputs.CharacterLevel, skill.RequiredAbilityLevel, skill.LevelStep, skill.AbilityId, inputs.BonusAbilityLevels);
            formulaLevel = MistTestCombatRules.SkillFormulaLevel(rank, skill.RequiredAbilityLevel, skill.LevelStep);
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        { return new(null, [], [.. notes, UiText.Format("Simulator.SkillCalculationUnavailableFormat", ex.Message)]); }
        var growth = MistTestCombatRules.CastGrowth(formulaLevel, skill.RequiredAbilityLevel, skill.CastingIncrement);
        var nominalCastTime = MistTestCombatRules.NominalCastTime(skill.CastingMilliseconds, growth);
        var effectLevel = skill.AbilityId != 0 && skill.LevelStep > 0 ? formulaLevel : inputs.CharacterLevel;
        if (inputs.BonusAbilityLevels > 0 && (skill.AbilityId == 0 || skill.LevelStep == 0))
            notes.Add(UiText.Get("Simulator.GeneralAndZeroStepIgnoreBonus"));
        foreach (var occurrence in skill.Effects)
        {
            var kind = occurrence.Kind == "HealEffect" ? UiText.Get("Simulator.HealingEffectKind") : UiText.Get("Simulator.DamageEffectKind");
            string powerType = "";
            float power = 0;
            var details = occurrence.Conditions;
            if (!occurrence.Enabled || occurrence.IsDirect && skill.PlotOnly
                || occurrence.IsDirect && (effectLevel < occurrence.MinimumLevel || effectLevel > occurrence.MaximumLevel))
            {
                var status = !occurrence.Enabled ? UiText.Get("Simulator.EffectDisabledStatus") : occurrence.IsDirect && skill.PlotOnly
                    ? UiText.Get("Simulator.PlotOnlyEffectInactive") : UiText.Format("Simulator.EffectRequiredLevelFormat", occurrence.MinimumLevel, occurrence.MaximumLevel, effectLevel);
                hits.Add(new(occurrence.Origin, kind, occurrence.DefinitionId, "", 0, null, status, details));
                continue;
            }
            try
            {
                var row = occurrence.Definition ?? throw new InvalidOperationException(UiText.Get("Simulator.EffectDefinitionMissing"));
                var heal = occurrence.Kind == "HealEffect";
                var weaponFactor = MistTestCombatRules.WeaponEffectFactor(skill.WeaponGcdId,
                    Integer(row, "weapon_slot_id", -1), inputs.WeaponSpeedMilliseconds);
                var selfFactor = heal && inputs.SelfTarget ? Real(row, "self_target_multiplier", 1) : 1;
                var damageType = heal ? CombatDamageType.Heal : Integer(row, "damage_type_id") switch
                {
                    1 => CombatDamageType.Melee, 2 => CombatDamageType.Magic, 3 => CombatDamageType.Siege,
                    4 => CombatDamageType.Ranged, 5 => CombatDamageType.Heal,
                    _ => throw new InvalidOperationException(UiText.Get("Simulator.DamageTypeUnsupported"))
                };
                powerType = damageType switch
                {
                    CombatDamageType.Melee => UiText.Get("Simulator.MeleePowerKind"), CombatDamageType.Ranged => UiText.Get("Simulator.RangedPowerKind"),
                    CombatDamageType.Magic => UiText.Get("Simulator.MagicPowerKind"), CombatDamageType.Heal => UiText.Get("Simulator.HealingPowerKind"), _ => UiText.Get("Simulator.SiegePowerKind")
                };
                power = damageType switch
                {
                    CombatDamageType.Melee => inputs.MeleePower, CombatDamageType.Ranged => inputs.RangedPower,
                    CombatDamageType.Magic => inputs.MagicPower, CombatDamageType.Heal => inputs.HealPower, _ => 0
                };
                // Fixed effects bypass scaling. Damage still receives mitigation in a later target mode;
                // fixed healing also bypasses critical and incoming heal multipliers in this server.
                DamageRange range;
                if (Flag(row, heal ? "use_fixed_heal" : "use_fixed_damage"))
                {
                    var min = Integer(row, "fixed_min"); var max = Integer(row, "fixed_max");
                    range = new DamageRange(min, heal && max > min ? max - 1 : max).Scale(weaponFactor * selfFactor);
                    if (heal)
                    {
                        var bounds = range.ToPacketBounds();
                        range = new(bounds.Minimum, bounds.Maximum);
                    }
                    details = Join(details, UiText.Get("Simulator.FixedAmountIgnoresPowerAndLevel"));
                }
                else
                {
                    if (Flag(row, heal ? "percent" : "use_percent_damage"))
                        throw new InvalidOperationException(UiText.Get("Simulator.HealthScaledEffectUnsupported"));
                    if (damageType == CombatDamageType.Siege)
                        throw new InvalidOperationException(UiText.Get("Simulator.SiegeUnsupportedInPreview"));
                    var levelDamage = new DamageRange(0, 0);
                    if (Flag(row, heal ? "use_level_heal" : "use_level_damage"))
                    {
                        if (string.IsNullOrWhiteSpace(skill.LevelDpsFormula))
                            throw new InvalidOperationException(UiText.Get("Simulator.LevelDpsFormulaUnavailable"));
                        // GetLevelDpsAtLevel binds both level and ab_level to the accepted cast's formula level.
                        var levelDps = CombatFormula.Evaluate(skill.LevelDpsFormula,
                            new Dictionary<string, double> { ["level"] = formulaLevel, ["ab_level"] = formulaLevel, ["heir_level"] = 0 });
                        levelDamage = MistTestCombatRules.LevelDamage(rank, levelDps, Real(row, "level_md"),
                            Integer(row, "level_va_start"), Integer(row, "level_va_end"), (float)growth);
                        details = Join(details, UiText.Format("Simulator.EffectLevelContributionFormat", levelDamage.Minimum, levelDamage.Maximum));
                    }
                    if (heal)
                    {
                        var variable = MistTestCombatRules.VariableDamage(0, checked(ServerPower(power) + ServerPower(inputs.HealExtraPower)), 0,
                            Real(row, "dps_multiplier"), nominalCastTime);
                        range = levelDamage.Add(variable).Scale(weaponFactor).Scale(selfFactor);
                        var bounds = range.ToPacketBounds();
                        range = new(bounds.Minimum, bounds.Maximum);
                    }
                    else
                    {
                        var weapon = 0f;
                        if (Flag(row, "use_mainhand_weapon")) weapon = ServerPower(inputs.MeleePower) * 0.001f;
                        if (Flag(row, "use_offhand_weapon")) weapon = ServerPower(inputs.OffhandPower) * 0.001f + weapon;
                        if (Flag(row, "use_ranged_weapon")) weapon = ServerPower(inputs.RangedPower) * 0.001f + weapon;
                        var statPower = damageType switch
                        {
                            CombatDamageType.Melee => ServerPower(inputs.MeleeExtraPower),
                            CombatDamageType.Ranged => ServerPower(inputs.RangedExtraPower),
                            CombatDamageType.Magic => checked(ServerPower(inputs.MagicPower) + ServerPower(inputs.MagicExtraPower)),
                            CombatDamageType.Heal => checked(ServerPower(inputs.HealPower) + ServerPower(inputs.HealExtraPower)), _ => 0
                        };
                        var variable = MistTestCombatRules.VariableDamageFromWeaponPower(weapon, statPower,
                            Real(row, "dps_multiplier"), Real(row, "dps_inc_multiplier"), nominalCastTime);
                        range = MistTestCombatRules.ComposeDamage(levelDamage, variable,
                            Integer(row, "weapon_slot_id") >= 0, true, inputs.WeaponVariancePercent,
                            Real(row, "multiplier"), 1, weaponFactor: weaponFactor);
                        details = Join(details, UiText.Format("Simulator.EffectDpsContributionFormat", variable));
                    }
                    if (Flag(row, "use_charged_buff") || Flag(row, "use_target_charged_buff"))
                        details = Join(details, UiText.Get("Simulator.ChargesExcludedDetail"));
                    if (Integer(row, "target_buff_tag_id", 0) > 0)
                        details = Join(details, UiText.Get("Simulator.TargetBuffExcludedDetail"));
                    if (Integer(row, "actability_group_id", 0) > 0)
                        details = Join(details, UiText.Get("Simulator.ProficiencyExcludedDetail"));
                }
                if (range.Minimum < 0) throw new InvalidOperationException(UiText.Get("Simulator.NegativeDamageOrHealingBounds"));
                hits.Add(new(occurrence.Origin, kind, occurrence.DefinitionId, powerType, power, range,
                    occurrence.Conditions.Length > 0 ? UiText.Get("Simulator.ConditionalHitStatus") : UiText.Get("Simulator.NormalHitStatus"), details));
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or InvalidOperationException)
            { hits.Add(new(occurrence.Origin, kind, occurrence.DefinitionId, powerType, power, null, ex.Message, details)); }
        }
        if (hits.Count == 0) notes.Add(UiText.Get("Simulator.NoDamageOrHealingEffects"));
        return new(rank, hits, notes.Distinct().ToArray(), baseRank, inputs.BonusAbilityLevels, formulaLevel);
    }

    private static int ServerPower(float power)
    {
        if (!float.IsFinite(power) || power < 0) throw new ArgumentOutOfRangeException(nameof(power), UiText.Get("Simulator.FiniteNonNegativePowerRequired"));
        return checked((int)(power * 1000));
    }
    private static float Real(EntityRecord row, string key, float? fallback = null)
    {
        if (!row.Values.TryGetValue(key, out var value) || value is null)
            return fallback ?? throw new InvalidOperationException(UiText.Format("Simulator.MissingCalculationFieldFormat", key));
        var result = Convert.ToSingle(value, CultureInfo.InvariantCulture);
        if (!float.IsFinite(result)) throw new InvalidOperationException(UiText.Format("Simulator.InvalidCalculationFieldFormat", key));
        return result;
    }
    private static int Integer(EntityRecord row, string key, int? fallback = null) =>
        row.Values.GetValueOrDefault(key) is { } value ? checked(Convert.ToInt32(value, CultureInfo.InvariantCulture))
            : fallback ?? throw new InvalidOperationException(UiText.Format("Simulator.MissingCalculationFieldFormat", key));
    private static bool Flag(EntityRecord row, string key) =>
        EntityValue.Format(row.Values.GetValueOrDefault(key)).ToLowerInvariant() is "t" or "true" or "1";
    private static string Join(string a, string b) => a.Length == 0 ? b : a + "; " + b;
}
