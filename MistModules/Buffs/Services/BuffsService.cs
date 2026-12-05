// Author: AAmistAI
using System.Text.Json;
using MistCore.Db.Game.Editing;
using MistCore.Db.Game;
using MistCore.Localisation;
namespace MistModules.Buffs.Services;

public sealed class BuffsService : EntityService
{
    private readonly GameDatabase _database;
    public BuffsService(GameDatabase database) : base(database, CreateProfile()) => _database = database;

    private static EntityProfile CreateProfile()
    {
        // Relationships checked against test-code/AAEmu.Game/Core/Managers/SkillManager.cs.
        // Keep disabled rows visible so their enable flags can be edited.
        using var stream = typeof(BuffsService).Assembly.GetManifestResourceStream("MistModules.Buffs.Services.dispatch.json")!;
        var effects = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        List<EntityEdge> edges = [
            new("buffs", "id", "buff_tick_effects", "buff_id"),
            new("buffs", "id", "buff_triggers", "buff_id"),
            new("buffs", "id", "buff_effects", "buff_id"),
            new("buffs", "id", "buff_breakers", "buff_id"),
            new("buffs", "id", "tagged_buffs", "buff_id"),
            new("buffs", "id", "buff_skills", "buff_id"),
            new("buffs", "id", "buff_mount_skills", "buff_id"),
            new("buffs", "id", "buff_swap_skills", "buff_id"),
            new("buffs", "id", "buff_passive_buffs", "buff_id"),
            new("buffs", "id", "passive_buffs", "buff_id"),
            new("buffs", "id", "unit_modifiers", "owner_id", "owner_type", "Buff"),
            new("buffs", "id", "skill_modifiers", "owner_id", "owner_type", "Buff"),
            new("buffs", "id", "buff_modifiers", "owner_id", "owner_type", "Buff"),
            new("buffs", "id", "buff_unit_modifiers", "owner_id", "owner_type", "Buff"),
            new("buff_unit_modifiers", "id", "unit_modifiers", "owner_id", "owner_type", "BuffUnitModifier"),
            new("buff_tick_effects", "effect_id", "effects", "id"),
            new("buff_triggers", "effect_id", "effects", "id"),
            new("buff_tick_effects", "id", "unit_reqs", "owner_id", "owner_type", "BuffTickEffect"),
            new("buff_triggers", "id", "unit_reqs", "owner_id", "owner_type", "BuffTrigger"),
            new("damage_effects", "id", "unit_modifiers", "owner_id", "owner_type", "DamageEffect"),
            new("heal_effects", "id", "unit_modifiers", "owner_id", "owner_type", "HealEffect"),
            new("buffs", "skill_controller_id", "skill_controllers", "id")];
        return new(UiText.Get("Entities.BuffsBrowserTitle"), "buffs", edges,
            [new("effects", "actual_type", "actual_id", effects)],
            [new("buff_effects", "buff_id"), new("passive_buffs", "buff_id"),
             new("buffs", "link_buff_id"),
             new("buffs", "require_buff_id"), new("buffs", "aura_slave_buff_id"),
             new("buffs", "transform_buff_id"), new("buffs", "crowd_buff_id")]);
    }

    public IReadOnlyDictionary<long, string?> GetIcons(IReadOnlyList<long> buffIds)
    {
        ArgumentNullException.ThrowIfNull(buffIds);
        var result = new Dictionary<long, string?>();
        if (buffIds.Count == 0) return result;
        using var c = _database.OpenConnection();
        using var tx = c.BeginTransaction(deferred: true);
        using var cmd = c.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT (SELECT COUNT(*) FROM pragma_table_info('buffs') WHERE name='icon_id')"
            + " + (SELECT COUNT(*) FROM pragma_table_info('icons') WHERE name IN ('id','filename'))";
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 3) return result;
        foreach (var batch in buffIds.Distinct().Chunk(500))
        {
            cmd.Parameters.Clear();
            var parameters = batch.Select((id, index) => "$id" + index).ToArray();
            for (var i = 0; i < batch.Length; i++) cmd.Parameters.AddWithValue(parameters[i], batch[i]);
            cmd.CommandText = "SELECT b.id,i.filename FROM buffs b LEFT JOIN icons i ON i.id=b.icon_id WHERE b.id IN ("
                + string.Join(',', parameters) + ")";
            using var r = cmd.ExecuteReader();
            while (r.Read()) result[r.GetInt64(0)] = r.IsDBNull(1) ? null : r.GetString(1);
        }
        tx.Commit(); return result;
    }
}
