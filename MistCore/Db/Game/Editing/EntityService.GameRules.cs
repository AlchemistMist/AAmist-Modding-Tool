using Microsoft.Data.Sqlite;
using MistCore.Localisation;

namespace MistCore.Db.Game.Editing;

public partial class EntityService
{
    private static bool IsGameIdentity(EntityRecord row, EntityColumn column)
        => row.Table == "skill_effects" && column.Name == "effect_id";

    private static void ValidateDoodadPhase(EntityRecord draft, Dictionary<string, object?> changes, EntityDetail current)
    {
        if (draft.Table == "doodad_funcs" && changes.TryGetValue("next_phase", out var phase) && Convert.ToInt64(phase) > 0
            && !current.Records.Any(r => r.Table == "doodad_func_groups" && r.Id == Convert.ToInt64(phase)))
            throw new ArgumentException(UiText.Get("Entities.InvalidDoodadNextPhaseError"));
    }
}
