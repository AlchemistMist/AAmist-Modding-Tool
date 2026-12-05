// Author: AAmistAI
namespace MistModules.Items.Services;

public sealed record ItemModelLink(string Path, long AssetId, long? ItemId, string? Name,
    string? Holdable, string? Slot);

public sealed partial class ItemService
{
    public ItemModelLink[] ReadItemModelLinks()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.path, a.id, i.id, i.name, h.code, s.name
            FROM item_assets a
            LEFT JOIN item_weapons w ON w.asset_id = a.id
            LEFT JOIN items i ON i.id = w.item_id
            LEFT JOIN holdables h ON h.id = w.holdable_id
            LEFT JOIN enum_equip_slot_types s ON s.id = h.slot_type_id
            WHERE lower(replace(a.path, char(92), '/')) LIKE 'objects/item/%'
               OR lower(replace(a.path, char(92), '/')) LIKE 'objects/holdables/%'
            ORDER BY a.id, i.id
            """;
        using var reader = command.ExecuteReader();
        var links = new List<ItemModelLink>();
        while (reader.Read())
            links.Add(new(reader.GetString(0), reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt64(2),
                Value(3), Value(4), Value(5)));
        return links.ToArray();
        string? Value(int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
    }
}
