// Author: AAmistAI
using MistCore.Localisation;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;

namespace MistModules.Crafts.Services;

/// <summary>Recipe requirements and crafting interactions both identify usable workbenches.</summary>
public sealed class WorkbenchService(GameDatabase database, EntityProfile doodadsProfile)
    : EntityService(database, doodadsProfile with
    {
        Title = UiText.Get("Crafts.RecipeWorkbenchesHeading"),
        Edges = [.. doodadsProfile.Edges,
            new("doodad_func_craft_packs", "craft_pack_id", "craft_packs", "id"),
            new("craft_packs", "id", "craft_pack_crafts", "craft_pack_id"),
            new("doodad_func_craft_starts", "id", "doodad_func_craft_start_crafts", "doodad_func_craft_start_id")],
        Usage = [.. doodadsProfile.Usage, new("crafts", "req_doodad_id")]
    })
{
    // Only the matching interaction type can resolve an actual_func_id.
    internal const string LinkQuery = """
        SELECT c.req_doodad_id AS doodad_id,c.id AS craft_id FROM crafts c WHERE c.req_doodad_id>0
        UNION
        SELECT g.doodad_almighty_id,pc.craft_id FROM doodad_func_groups g
        JOIN doodad_funcs f ON f.doodad_func_group_id=g.id AND f.actual_func_type='DoodadFuncCraftPack'
        JOIN doodad_func_craft_packs p ON p.id=f.actual_func_id
        JOIN craft_pack_crafts pc ON pc.craft_pack_id=p.craft_pack_id
        UNION
        SELECT g.doodad_almighty_id,sc.craft_id FROM doodad_func_groups g
        JOIN doodad_funcs f ON f.doodad_func_group_id=g.id AND f.actual_func_type='DoodadFuncCraftStart'
        JOIN doodad_func_craft_start_crafts sc ON sc.doodad_func_craft_start_id=f.actual_func_id
        """;
    public long? CraftId { get; set; }
    public long? PackId { get; set; }
    public override EntityPage Search(string query, long? afterId = null, bool includeTotal = true)
    {
        var where = $" AND p.id IN (SELECT doodad_id FROM ({LinkQuery}) links"
            + " UNION SELECT g.doodad_almighty_id FROM doodad_func_groups g JOIN doodad_funcs f ON f.doodad_func_group_id=g.id"
            + " WHERE f.actual_func_type IN ('DoodadFuncCraftPack','DoodadFuncCraftStart','DoodadFuncCraftInfo'))";
        var parameters = new Dictionary<string, object?>();
        if (CraftId is { } craftId)
        {
            where += $" AND p.id IN (SELECT doodad_id FROM ({LinkQuery}) links WHERE links.craft_id=$craft)";
            parameters["$craft"] = craftId;
        }
        if (PackId is { } packId)
        {
            where += " AND p.id IN (SELECT g.doodad_almighty_id FROM doodad_func_groups g"
                + " JOIN doodad_funcs f ON f.doodad_func_group_id=g.id AND f.actual_func_type='DoodadFuncCraftPack'"
                + " JOIN doodad_func_craft_packs cp ON cp.id=f.actual_func_id WHERE cp.craft_pack_id=$pack)";
            parameters["$pack"] = packId;
        }
        return SearchFiltered(query, afterId, includeTotal, where, parameters);
    }
}
