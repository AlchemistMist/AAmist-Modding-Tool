// Author: AAmistAI
using MistCore.Localisation;
using MistModules.Contracts;
namespace MistModules.Crafts.Services;

public sealed record CraftOverviewItem(long Id, string Name, string? IconFilename);
public sealed record CraftWorkbench(long Id, string Name);

public sealed partial class CraftService
{
    public ILootPackLookup? LootPacks { get; init; }

    public LootPackContents? GetOverviewLootPack(long packId) => LootPacks?.FindContents(packId);

    public string GetOverviewProficiency(long id)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        if (ReadColumns(connection, transaction, "actability_groups").Count == 0) return UiText.Format("Crafts.CraftingActabilityNumberLabel", id);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT COALESCE((SELECT MAX(NULLIF(en_us,'')) FROM localized_texts
                WHERE tbl_name='actability_groups' AND tbl_column_name='name' AND idx=a.id),a.name)
            FROM actability_groups a WHERE a.id=$id
            """;
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() as string ?? UiText.Format("Crafts.CraftingActabilityNumberLabel", id);
    }

    public CraftOverviewItem GetOverviewItem(long id)
        => GetOverviewItems([id])[id];

    public Dictionary<long, CraftOverviewItem> GetOverviewItems(IEnumerable<long> itemIds)
    {
        var ids = itemIds.Distinct().ToArray();
        var result = ids.ToDictionary(id => id, id => new CraftOverviewItem(id, UiText.Get("Crafts.RecipeItemMissing"), null));
        foreach (var row in items.FindItems(ids)) result[row.Id] = new(row.Id, row.Name, row.IconFilename);
        return result;
    }

    public List<CraftWorkbench> GetOverviewWorkbenches(long craftId, long? requiredDoodadId)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        bool HasTable(string table) => ReadColumns(connection, transaction, table).Count > 0;
        var links = new List<string>();
        if (HasTable("doodad_func_groups") && HasTable("doodad_funcs"))
        {
            if (HasTable("doodad_func_craft_packs") && HasTable("craft_pack_crafts"))
                links.Add("""
                    SELECT g.doodad_almighty_id FROM doodad_func_groups g
                    JOIN doodad_funcs f ON f.doodad_func_group_id=g.id AND f.actual_func_type='DoodadFuncCraftPack'
                    JOIN doodad_func_craft_packs p ON p.id=f.actual_func_id
                    JOIN craft_pack_crafts pc ON pc.craft_pack_id=p.craft_pack_id WHERE pc.craft_id=$craft
                    """);
            if (HasTable("doodad_func_craft_start_crafts"))
                links.Add("""
                    SELECT g.doodad_almighty_id FROM doodad_func_groups g
                    JOIN doodad_funcs f ON f.doodad_func_group_id=g.id AND f.actual_func_type='DoodadFuncCraftStart'
                    JOIN doodad_func_craft_start_crafts sc ON sc.doodad_func_craft_start_id=f.actual_func_id
                    WHERE sc.craft_id=$craft
                    """);
        }
        links.Add("SELECT $required WHERE $required>0");
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var names = HasTable("doodad_almighties");
        command.CommandText = "WITH links(id) AS (" + string.Join(" UNION ", links) + ") SELECT l.id," +
            (names ? "COALESCE((SELECT MAX(NULLIF(en_us,'')) FROM localized_texts WHERE tbl_name='doodad_almighties' AND tbl_column_name='name' AND idx=l.id),d.name,$missingWorkbench) FROM links l LEFT JOIN doodad_almighties d ON d.id=l.id" : "$missingWorkbench FROM links l")
            + " WHERE l.id>0 ORDER BY l.id";
        command.Parameters.AddWithValue("$craft", craftId);
        command.Parameters.AddWithValue("$required", requiredDoodadId ?? 0);
        command.Parameters.AddWithValue("$missingWorkbench", UiText.Get("Crafts.RecipeWorkbenchMissing"));
        using var reader = command.ExecuteReader();
        var result = new List<CraftWorkbench>();
        while (reader.Read()) result.Add(new(reader.GetInt64(0), reader.GetString(1)));
        return result;
    }
}
