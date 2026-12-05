// Author: AAmistAI
using MistCore.Localisation;
using MistCore.Db.Game.Editing;

namespace MistCore.Combat;

/// <summary>Implemented by Skills; consumers do not reference that feature module.</summary>
public interface ISkillSimulationSource
{
    IReadOnlyList<SimulationAbility> GetSimulationAbilities();
    EntityPage SearchSimulationSkills(string query, long? abilityId, bool npcOnly, long? afterId = null, bool includeTotal = true);
    IReadOnlyDictionary<long, string?> GetSimulationSkillIcons(IReadOnlyList<long> skillIds);
    SimulationSkill LoadSimulationSkill(long id);
}

public sealed record SimulationAbility(long? Id, string Label);
public sealed record SimulationEffect(string Origin, string Kind, long DefinitionId, EntityRecord? Definition,
    int MinimumLevel, int MaximumLevel, bool Enabled, string Conditions)
{
    public bool IsDirect { get; init; } = true;
}
public sealed record SimulationSkill(long Id, string Name, int AbilityId, int RequiredAbilityLevel,
    int LevelStep, int CastingMilliseconds, int CooldownMilliseconds, bool PlotOnly,
    string? LevelDpsFormula, IReadOnlyList<SimulationEffect> Effects, IReadOnlyList<string> Notes,
    int CastingIncrement = 0, int WeaponGcdId = 0);

/// <summary>Power is entered in ordinary UI units, not the server's thousandths.</summary>
public sealed record SkillSimulationInputs
{
    // Kept for reading older workspace JSON. Progression now uses CharacterLevel.
    public int AbilityLevel { get; init; } = 55;
    public int BonusAbilityLevels { get; init; }
    public int CharacterLevel { get; init; } = 55;
    public float MeleePower { get; init; } = 500;
    public float RangedPower { get; init; } = 500;
    public float MagicPower { get; init; } = 500;
    public float HealPower { get; init; } = 500;
    public float OffhandPower { get; init; }
    public float MeleeExtraPower { get; init; }
    public float RangedExtraPower { get; init; }
    public float MagicExtraPower { get; init; }
    public float HealExtraPower { get; init; }
    public float WeaponVariancePercent { get; init; }
    public int WeaponSpeedMilliseconds { get; init; } = 1000;
    public bool SelfTarget { get; init; }
}

public sealed record SimulationHit(string Origin, string Kind, long EffectId, string PowerType,
    float Power, DamageRange? Range, string Status, string Details)
{
    public string PerHit => Range is { } range
        ? UiText.Format("Simulator.HitRangeFormat", range.ToPacketBounds().Minimum, range.ToPacketBounds().Maximum) : UiText.Get("Simulator.HitRangeUnavailable");
    public string Average => Range is { } range ? UiText.Format("Simulator.HitAverageFormat", range.Mean) : "";
}

public sealed record SkillSimulationResult(byte? Rank, IReadOnlyList<SimulationHit> Hits, IReadOnlyList<string> Notes,
    byte? BaseRank = null, int BonusAbilityLevels = 0, int? FormulaLevel = null);
