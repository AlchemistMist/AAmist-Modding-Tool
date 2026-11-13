// Author: AAmistAI
namespace MistModules.Crafts.Services;

public sealed record CraftOverviewItem(long Id, string Name, string? IconFilename);
public sealed record CraftWorkbench(long Id, string Name);

public sealed partial class CraftService
{
    public string GetOverviewProficiency(long id)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        if (ReadColumns(connection, transaction, "actability_groups").Count == 0) return $"Actability #{id}";
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT COALESCE((SELECT MAX(NULLIF(en_us,'')) FROM localized_texts
                WHERE tbl_name='actability_groups' AND tbl_column_name='name' AND idx=a.id),a.name)
            FROM actability_groups a WHERE a.id=$id
            """;
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() as string ?? $"Actability #{id}";
    }

    public CraftOverviewItem GetOverviewItem(long id)
        => GetOverviewItems([id])[id];

    public Dictionary<long, CraftOverviewItem> GetOverviewItems(IEnumerable<long> itemIds)
    {
        var ids = itemIds.Distinct().ToArray();
        var result = ids.ToDictionary(id => id, id => new CraftOverviewItem(id, "Missing item", null));
        if (ids.Length == 0) return result;
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        foreach (var batch in ids.Chunk(200))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                SELECT i.id,COALESCE((SELECT MAX(NULLIF(en_us,'')) FROM localized_texts
                    WHERE tbl_name='items' AND tbl_column_name='name' AND idx=i.id),i.name),ic.filename
                FROM items i LEFT JOIN icons ic ON ic.id=i.icon_id WHERE i.id IN (
                """ + string.Join(',', batch.Select((_, i) => "$id" + i)) + ")";
            for (var i = 0; i < batch.Length; i++) command.Parameters.AddWithValue("$id" + i, batch[i]);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                result[id] = new(id, reader.IsDBNull(1) ? "Unnamed item" : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2));
            }
        }
        transaction.Commit();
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
            (names ? "COALESCE((SELECT MAX(NULLIF(en_us,'')) FROM localized_texts WHERE tbl_name='doodad_almighties' AND tbl_column_name='name' AND idx=l.id),d.name,'Missing workbench') FROM links l LEFT JOIN doodad_almighties d ON d.id=l.id" : "'Missing workbench' FROM links l")
            + " WHERE l.id>0 ORDER BY l.id";
        command.Parameters.AddWithValue("$craft", craftId);
        command.Parameters.AddWithValue("$required", requiredDoodadId ?? 0);
        using var reader = command.ExecuteReader();
        var result = new List<CraftWorkbench>();
        while (reader.Read()) result.Add(new(reader.GetInt64(0), reader.GetString(1)));
        return result;
    }
}
