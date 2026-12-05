// Author: AAmistAI
using MistCore.Localisation;
using MistCore.Combat;
using MistCore.Db.Game.Editing;

namespace MistModules.Skills.Services;

public sealed partial class SkillsService : ISkillSimulationSource
{
    public IReadOnlyDictionary<long, string?> GetSimulationSkillIcons(IReadOnlyList<long> skillIds)
    {
        ArgumentNullException.ThrowIfNull(skillIds);
        var result = new Dictionary<long, string?>();
        if (skillIds.Count == 0) return result;
        using var c = _database.OpenConnection();
        using var tx = c.BeginTransaction(deferred: true);
        using var cmd = c.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT (SELECT COUNT(*) FROM pragma_table_info('skills') WHERE name='icon_id')"
            + " + (SELECT COUNT(*) FROM pragma_table_info('icons') WHERE name IN ('id','filename'))";
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 3) return result;
        foreach (var batch in skillIds.Distinct().Chunk(100))
        {
            cmd.Parameters.Clear();
            var parameters = batch.Select((id, index) => "$id" + index).ToArray();
            for (var i = 0; i < batch.Length; i++) cmd.Parameters.AddWithValue(parameters[i], batch[i]);
            cmd.CommandText = "SELECT s.id,i.filename FROM skills s LEFT JOIN icons i ON i.id=s.icon_id WHERE s.id IN ("
                + string.Join(',', parameters) + ")";
            using var r = cmd.ExecuteReader();
            while (r.Read()) result[r.GetInt64(0)] = r.IsDBNull(1) ? null : r.GetString(1);
        }
        tx.Commit();
        return result;
    }

    public IReadOnlyList<SimulationAbility> GetSimulationAbilities() =>
        GetFilterOptions().Abilities.Select(a => new SimulationAbility(a.Id, a.Label)).ToArray();

    public EntityPage SearchSimulationSkills(string query, long? abilityId, bool npcOnly,
        long? afterId = null, bool includeTotal = true)
    {
        // Keep requests immutable so separate simulator windows cannot overwrite each other's filters.
        var where = abilityId is null ? "" : " AND p.ability_id=$ability";
        var parameters = new Dictionary<string, object?>();
        if (abilityId is { } ability) parameters["$ability"] = ability;
        if (npcOnly)
        {
            using var c = _database.OpenConnection();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('np_skills') WHERE name='skill_id'";
            if (Convert.ToInt64(cmd.ExecuteScalar()) == 0)
                throw new InvalidOperationException(UiText.Get("Simulator.NpcAssignmentsUnavailable"));
            where += " AND EXISTS (SELECT 1 FROM np_skills ns WHERE ns.skill_id=p.id)";
        }
        return SearchFiltered(query, afterId, includeTotal, where, parameters);
    }

    public SimulationSkill LoadSimulationSkill(long id)
    {
        var detail = Load(id);
        var records = detail.Records.ToDictionary(r => r.Key);
        var root = records[$"skills:{id}"];
        var hits = new List<SimulationEffect>();
        var notes = new List<string>();
        void Add(string type, long actualId, string origin, int min, int max, bool enabled, string conditions, bool isDirect)
        {
            var table = type switch { "DamageEffect" => "damage_effects", "HealEffect" => "heal_effects", _ => null };
            if (table is null)
            {
                if (type == "BuffEffect") notes.Add(UiText.Format("Simulator.BuffNotSimulatedFormat", origin, actualId));
                return;
            }
            hits.Add(new(origin, type, actualId, records.GetValueOrDefault($"{table}:{actualId}"), min, max, enabled, conditions) { IsDirect = isDirect });
        }
        foreach (var link in detail.Records.Where(r => r.Table == "skill_effects"))
        {
            var effectId = EntityValue.Number(link, "effect_id");
            if (!records.TryGetValue($"effects:{effectId}", out var effect))
            { notes.Add(UiText.Format("Simulator.MissingSimulationEffectFormat", effectId, link.Id)); continue; }
            var conditions = new List<string>();
            foreach (var column in new[] { "target_buff_tag_id", "target_nobuff_tag_id", "source_buff_tag_id", "source_nobuff_tag_id", "target_npc_tag_id", "item_set_id" })
                if (EntityValue.Number(link, column) > 0) conditions.Add($"{column} #{EntityValue.Number(link, column)}");
            var chance = Number(link, "chance", 100);
            if (chance != 100) conditions.Add(UiText.Format("Simulator.EffectChanceConditionFormat", chance));
            if (Flag(link, "friendly", true) != Flag(link, "non_friendly", true)) conditions.Add(Flag(link, "friendly", true) ? UiText.Get("Simulator.FriendlyTargetCondition") : UiText.Get("Simulator.HostileTargetCondition"));
            if (Flag(link, "front", true) != Flag(link, "back", true)) conditions.Add(Flag(link, "front", true) ? UiText.Get("Simulator.FrontOnlyCondition") : UiText.Get("Simulator.BackOnlyCondition"));
            if (link.Values.Keys.Any(column => (column.Contains("stack_count") || column.Contains("combat_resource"))
                    && EntityValue.Number(link, column) > 0)) conditions.Add(UiText.Get("Simulator.StackOrResourceCondition"));
            Add(EntityValue.Format(effect.Values.GetValueOrDefault("actual_type")), EntityValue.Number(effect, "actual_id"),
                UiText.Format("Simulator.DirectEffectOriginFormat", link.Id), Number(link, "start_level", 1), Number(link, "end_level", 255),
                Flag(link, "enable", true), string.Join("; ", conditions), isDirect: true);
        }
        foreach (var link in detail.Records.Where(r => r.Table == "plot_effects").OrderBy(r => EntityValue.Number(r, "event_id")).ThenBy(r => EntityValue.Number(r, "position")))
            Add(EntityValue.Format(link.Values.GetValueOrDefault("actual_type")), EntityValue.Number(link, "actual_id"),
                UiText.Format("Simulator.PlotEffectOriginFormat", EntityValue.Number(link, "event_id"), link.Id), 1, 255, true,
                UiText.Get("Simulator.PlotBranchNotSimulatedNote"), isDirect: false);
        var ignored = detail.Records.Count(r => (r.Table is "plot_effects" or "effects")
            && EntityValue.Format(r.Values.GetValueOrDefault("actual_type")) is not ("DamageEffect" or "HealEffect" or "BuffEffect"));
        if (ignored > 0) notes.Add(UiText.Format("Simulator.UnsimulatedEffectsCountFormat", ignored));
        if (detail.Records.Any(r => r.Table is "skill_modifiers" or "unit_modifiers"))
            notes.Add(UiText.Get("Simulator.BaseEffectIgnoresModifiersNote"));
        notes.AddRange(detail.BehaviorNotes);
        string? formula = null;
        using (var c = _database.OpenConnection())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('unit_formulas') WHERE name='formula'";
            if (Convert.ToInt64(cmd.ExecuteScalar()) > 0)
            {
                cmd.CommandText = "SELECT formula FROM unit_formulas WHERE kind_id=12 AND owner_type_id=0 ORDER BY id LIMIT 1";
                formula = cmd.ExecuteScalar() as string;
            }
        }
        return new(id, detail.Name, Number(root, "ability_id", 0), Number(root, "ability_level", 1),
            Number(root, "level_step", 0), Number(root, "casting_time", 0), Number(root, "cooldown_time", 0),
            Flag(root, "plot_only", false), formula, hits, notes.Distinct().ToArray(),
            Number(root, "casting_inc", 0), Number(root, "weapon_gcd_id", 0));
    }

    private static int Number(EntityRecord row, string column, int fallback) => row.Values.GetValueOrDefault(column) is { } value
        ? checked((int)Convert.ToInt64(value)) : fallback;
    private static bool Flag(EntityRecord row, string column, bool fallback) => row.Values.GetValueOrDefault(column) is { } value
        ? EntityValue.Format(value).ToLowerInvariant() is "t" or "true" or "1" : fallback;
}
