// Author: AAmistAI
using MistModules.Contracts;

namespace MistModules.Items.Services;

public sealed partial class ItemService
{
    public EquipmentItemLookup? FindEquipmentItem(long itemId)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.level, COALESCE(MAX(i.fixed_grade,0),0), s.name, c.cost, a.type_id,
                COALESCE(a.item_id,w.item_id,ac.item_id)
            FROM items i LEFT JOIN item_armors a ON a.item_id=i.id
                LEFT JOIN item_weapons w ON w.item_id=i.id LEFT JOIN holdables h ON h.id=w.holdable_id
                LEFT JOIN item_accessories ac ON ac.item_id=i.id
                LEFT JOIN enum_equip_slot_types s ON s.id=COALESCE(a.slot_type_id,h.slot_type_id,ac.slot_type_id)
                LEFT JOIN equip_slot_enchanting_costs c ON c.slot_type_id=s.id WHERE i.id=$id
            """;
        command.Parameters.AddWithValue("$id", itemId);
        using var reader = command.ExecuteReader();
        return !reader.Read() ? null : new(reader.GetInt64(0), reader.GetInt32(1), reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? 0 : reader.GetDouble(3), reader.IsDBNull(4) ? null : reader.GetInt64(4), !reader.IsDBNull(5));
    }

    public string? FindArmourSlot(long itemId)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT s.name FROM item_armors a JOIN enum_equip_slot_types s ON s.id=a.slot_type_id WHERE a.item_id=$id";
        command.Parameters.AddWithValue("$id", itemId);
        return command.ExecuteScalar() as string;
    }
}
