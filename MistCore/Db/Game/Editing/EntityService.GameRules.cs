using Microsoft.Data.Sqlite;

namespace MistCore.Db.Game.Editing;

public partial class EntityService
{
    private static bool IsGameIdentity(EntityRecord row, EntityColumn column)
        => row.Table == "skill_effects" && column.Name == "effect_id";

    private static void ValidateDoodadPhase(EntityRecord draft, Dictionary<string, object?> changes, EntityDetail current)
    {
        if (draft.Table == "doodad_funcs" && changes.TryGetValue("next_phase", out var phase) && Convert.ToInt64(phase) > 0
            && !current.Records.Any(r => r.Table == "doodad_func_groups" && r.Id == Convert.ToInt64(phase)))
            throw new ArgumentException("Next phase must belong to this doodad's function groups.");
    }

    private void SyncSkillNames(SqliteConnection c, SqliteTransaction tx, EntityDetail original,
        IReadOnlyList<EntityRecord> edited, EntityDetail current)
    {
        if (Profile.Root == "skills")
        {
            var editedNames = new List<object?>();
            foreach (var draft in edited)
            {
                var before = current.Records.Single(row => row.Key == draft.Key);
                var column = draft.Table == "skills" && draft.Id == original.Id ? "name"
                    : draft.Table == "localized_texts"
                      && EntityValue.Format(before.Values.GetValueOrDefault("tbl_name")) == "skills"
                      && EntityValue.Format(before.Values.GetValueOrDefault("tbl_column_name")) == "name"
                      && EntityValue.Number(before, "idx") == original.Id ? "en_us" : null;
                if (column is not null && draft.Values.TryGetValue(column, out var value)
                    && !Same(value, before.Values.GetValueOrDefault(column))) editedNames.Add(value);
            }
            NameSynchronization.Apply(c, tx, "skills", original.Id, editedNames);
        }
    }
}
