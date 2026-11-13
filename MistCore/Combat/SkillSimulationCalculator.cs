// Author: AAmistAI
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
            return new(null, [], [.. notes, "Character level must be between 1 and 255."]);
        if (inputs.BonusAbilityLevels < 0 || inputs.BonusAbilityLevels > 254)
            return new(null, [], [.. notes, "Bonus AB levels must be between 0 and 254."]);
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
        { return new(null, [], [.. notes, $"Skill unavailable: {ex.Message}"]); }
        var growth = MistTestCombatRules.CastGrowth(formulaLevel, skill.RequiredAbilityLevel, skill.CastingIncrement);
        var nominalCastTime = MistTestCombatRules.NominalCastTime(skill.CastingMilliseconds, growth);
        var effectLevel = skill.AbilityId != 0 && skill.LevelStep > 0 ? formulaLevel : inputs.CharacterLevel;
        if (inputs.BonusAbilityLevels > 0 && (skill.AbilityId == 0 || skill.LevelStep == 0))
            notes.Add("General and zero-step skills ignore equipment/passive bonus ranks.");
        foreach (var occurrence in skill.Effects)
        {
            var kind = occurrence.Kind == "HealEffect" ? "Healing" : "Damage";
            string powerType = "";
            float power = 0;
            var details = occurrence.Conditions;
            if (!occurrence.Enabled || occurrence.Origin.StartsWith("Direct") && skill.PlotOnly
                || occurrence.Origin.StartsWith("Direct") && (effectLevel < occurrence.MinimumLevel || effectLevel > occurrence.MaximumLevel))
            {
                var status = !occurrence.Enabled ? "Disabled effect" : occurrence.Origin.StartsWith("Direct") && skill.PlotOnly
                    ? "Inactive: plot-only skill" : $"Requires effect level {occurrence.MinimumLevel} - {occurrence.MaximumLevel} (current {effectLevel})";
                hits.Add(new(occurrence.Origin, kind, occurrence.DefinitionId, "", 0, null, status, details));
                continue;
            }
            try
            {
                var row = occurrence.Definition ?? throw new InvalidOperationException("Effect definition is missing.");
                var heal = occurrence.Kind == "HealEffect";
                var weaponFactor = MistTestCombatRules.WeaponEffectFactor(skill.WeaponGcdId,
                    Integer(row, "weapon_slot_id", -1), inputs.WeaponSpeedMilliseconds);
                var selfFactor = heal && inputs.SelfTarget ? Real(row, "self_target_multiplier", 1) : 1;
                var damageType = heal ? CombatDamageType.Heal : Integer(row, "damage_type_id") switch
                {
                    1 => CombatDamageType.Melee, 2 => CombatDamageType.Magic, 3 => CombatDamageType.Siege,
                    4 => CombatDamageType.Ranged, 5 => CombatDamageType.Heal,
                    _ => throw new InvalidOperationException("Unsupported damage type.")
                };
                powerType = damageType switch
                {
                    CombatDamageType.Melee => "Melee", CombatDamageType.Ranged => "Ranged",
                    CombatDamageType.Magic => "Magic", CombatDamageType.Heal => "Heal", _ => "Siege"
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
                    details = Join(details, "Fixed amount; power and level do not scale this effect");
                }
                else
                {
                    if (Flag(row, heal ? "percent" : "use_percent_damage"))
                        throw new InvalidOperationException("Health/percentage-based effects need target health and are not supported yet.");
                    if (damageType == CombatDamageType.Siege)
                        throw new InvalidOperationException("Siege power is outside this first mode.");
                    var levelDamage = new DamageRange(0, 0);
                    if (Flag(row, heal ? "use_level_heal" : "use_level_damage"))
                    {
                        if (string.IsNullOrWhiteSpace(skill.LevelDpsFormula))
                            throw new InvalidOperationException("Character LevelDps formula is unavailable.");
                        // GetLevelDpsAtLevel binds both level and ab_level to the accepted cast's formula level.
                        var levelDps = CombatFormula.Evaluate(skill.LevelDpsFormula,
                            new Dictionary<string, double> { ["level"] = formulaLevel, ["ab_level"] = formulaLevel, ["heir_level"] = 0 });
                        levelDamage = MistTestCombatRules.LevelDamage(rank, levelDps, Real(row, "level_md"),
                            Integer(row, "level_va_start"), Integer(row, "level_va_end"), (float)growth);
                        details = Join(details, $"Level contribution {levelDamage.Minimum:N1} - {levelDamage.Maximum:N1}");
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
                        details = Join(details, $"DPS contribution {variable:N1}; usable weapon assumed");
                    }
                    if (Flag(row, "use_charged_buff") || Flag(row, "use_target_charged_buff"))
                        details = Join(details, "Charge bonuses excluded (zero charges)");
                    if (Integer(row, "target_buff_tag_id", 0) > 0)
                        details = Join(details, "Target buff bonus excluded (no buffs)");
                    if (Integer(row, "actability_group_id", 0) > 0)
                        details = Join(details, "Proficiency bonus excluded");
                }
                if (range.Minimum < 0) throw new InvalidOperationException("The authored formula produced negative damage/healing bounds.");
                hits.Add(new(occurrence.Origin, kind, occurrence.DefinitionId, powerType, power, range,
                    occurrence.Conditions.Length > 0 ? "Conditional preview" : "Normal hit", details));
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or InvalidOperationException)
            { hits.Add(new(occurrence.Origin, kind, occurrence.DefinitionId, powerType, power, null, ex.Message, details)); }
        }
        if (hits.Count == 0) notes.Add("No direct damage or healing definitions found. Buffs, debuffs and triggered skills may carry the effect.");
        return new(rank, hits, notes.Distinct().ToArray(), baseRank, inputs.BonusAbilityLevels, formulaLevel);
    }

    private static int ServerPower(float power)
    {
        if (!float.IsFinite(power) || power < 0) throw new ArgumentOutOfRangeException(nameof(power), "Power must be finite and non-negative.");
        return checked((int)(power * 1000));
    }
    private static float Real(EntityRecord row, string key, float? fallback = null)
    {
        if (!row.Values.TryGetValue(key, out var value) || value is null)
            return fallback ?? throw new InvalidOperationException($"Missing calculation field: {key}.");
        var result = Convert.ToSingle(value, CultureInfo.InvariantCulture);
        if (!float.IsFinite(result)) throw new InvalidOperationException($"Invalid calculation field: {key}.");
        return result;
    }
    private static int Integer(EntityRecord row, string key, int? fallback = null) =>
        row.Values.GetValueOrDefault(key) is { } value ? checked(Convert.ToInt32(value, CultureInfo.InvariantCulture))
            : fallback ?? throw new InvalidOperationException($"Missing calculation field: {key}.");
    private static bool Flag(EntityRecord row, string key) =>
        EntityValue.Format(row.Values.GetValueOrDefault(key)).ToLowerInvariant() is "t" or "true" or "1";
    private static string Join(string a, string b) => a.Length == 0 ? b : a + "; " + b;
}
