// Author: AAmistAI
using System.Globalization;

namespace MistModules.Crafts.Services;

public sealed record EquipmentCraftRow(long CraftId, long ProductRowId, long ItemId, string Name, string Slot, int Level, double SlotCost, int Grade, long OutputAmount, long? ArmorType, string? IconFilename, bool IsEquipment = true)
{
    public string SearchSummary => $"{Slot} / Lv {Level} / Grade {Grade}\nItem #{ItemId} / Recipe #{CraftId}";
}
public sealed record EquipmentSlotFilter(long? Id, string Name);
public enum CraftPriceBasis { Floor, Midpoint, Ceiling }

public static class EquipmentCraftBudget
{
    public static double Calculate(int level, double slotCost, int grade)
    {
        if (level < 0 || slotCost <= 0 || !double.IsFinite(slotCost) || grade is < 0 or > 12) throw new ArgumentOutOfRangeException(nameof(level), "A valid equipment level, slot cost and grade are required.");
        // alchemist notes that this doesn't cover complex budgets, like discounts or equipment that uses a different budget formula
        var basic = ((10 * Math.Pow(2.11, (level + 25) / 5.0) * 5 * (slotCost / 10)) + 1) * 2;
        return basic * Math.Pow(2.11, grade);
    }
    public static long Scale(long amount, double sourceBudget, double targetBudget)
    {
        if (amount <= 0 || sourceBudget <= 0 || targetBudget <= 0 || !double.IsFinite(sourceBudget) || !double.IsFinite(targetBudget)) throw new ArgumentOutOfRangeException(nameof(amount));
        return checked((long)Math.Ceiling(amount * targetBudget / sourceBudget));
    }
    public static decimal Select(MistModules.Contracts.AhBotPrice price, CraftPriceBasis basis) => basis switch
    { CraftPriceBasis.Floor => price.FloorGold, CraftPriceBasis.Ceiling => price.CeilingGold, _ => (price.FloorGold + price.CeilingGold) / 2 };
}

public sealed partial class CraftService
{
    public (string Name, int Level, string? IconFilename) GetSetPreviewItem(long itemId)
    {
        var item = GetOverviewItem(itemId);
        using var connection = database.OpenConnection(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT level FROM items WHERE id=$id"; command.Parameters.AddWithValue("$id", itemId);
        return (item.Name, Convert.ToInt32(command.ExecuteScalar() ?? 0), item.IconFilename);
    }
    public (EquipmentCraftRow Product, CraftDetail Detail) NewEquipmentRecipe(long itemId)
    {
        var product = GetSetItemInfo(itemId);
        var item = GetOverviewItem(itemId);
        var detail = NewCraft();
        foreach (var record in detail.Records)
        {
            if (record.Table == "crafts") record.Values["title"] = item.Name;
            if (record.Key == "localized:title") record.Values["en_us"] = item.Name;
        }
        var output = NewComponent("craft_products", -1, itemId, -2); output.Values["amount"] = 1L; output.Values["rate"] = 100L;
        detail = detail with { Title = item.Name, Records = detail.Records.Append(output).ToList() };
        return (product, detail);
    }
    public List<EquipmentCraftRow> GetItemRecipes(long itemId)
    {
        var result = new List<EquipmentCraftRow>(); long after = 0;
        while (true) { var page = SearchEquipment(itemId.ToString(), after, anyItem: true); result.AddRange(page.Where(p => p.ItemId == itemId)); if (page.Count < 500) break; after = page[^1].ProductRowId; }
        return result.GroupBy(p => p.CraftId).Select(g => g.First()).ToList();
    }
    public EquipmentCraftRow GetSetItemInfo(long itemId)
    {
        var item = GetOverviewItem(itemId); using var connection = database.OpenConnection(); using var q = connection.CreateCommand();
        q.CommandText = "SELECT i.level,MAX(i.fixed_grade,0),s.name,c.cost,a.type_id,COALESCE(a.item_id,w.item_id,ac.item_id) FROM items i LEFT JOIN item_armors a ON a.item_id=i.id LEFT JOIN item_weapons w ON w.item_id=i.id LEFT JOIN holdables h ON h.id=w.holdable_id LEFT JOIN item_accessories ac ON ac.item_id=i.id LEFT JOIN enum_equip_slot_types s ON s.id=COALESCE(a.slot_type_id,h.slot_type_id,ac.slot_type_id) LEFT JOIN equip_slot_enchanting_costs c ON c.slot_type_id=s.id WHERE i.id=$id";
        q.Parameters.AddWithValue("$id",itemId); using var r=q.ExecuteReader(); if(!r.Read()) throw new ArgumentException($"Item {itemId} does not exist.");
        return new(-1,-1,itemId,item.Name,r.IsDBNull(2)?"Other":r.GetString(2),r.GetInt32(0),r.IsDBNull(3)?0:r.GetDouble(3),r.GetInt32(1),1,r.IsDBNull(4)?null:r.GetInt64(4),item.IconFilename,!r.IsDBNull(5));
    }
    public string? GetArmorSlot(long itemId)
    {
        using var connection = database.OpenConnection(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT s.name FROM item_armors a JOIN enum_equip_slot_types s ON s.id=a.slot_type_id WHERE a.item_id=$id";
        command.Parameters.AddWithValue("$id", itemId); return command.ExecuteScalar() as string;
    }
    public List<EquipmentSlotFilter> GetEquipmentSlotFilters()
    {
        using var connection = database.OpenConnection(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,name FROM enum_equip_slot_types ORDER BY id";
        var result = new List<EquipmentSlotFilter> { new(null, "All equipment slots"), new(-1, "Non-equipment outputs") };
        using var reader = command.ExecuteReader();
        while (reader.Read()) result.Add(new(reader.GetInt64(0), CultureInfo.InvariantCulture.TextInfo.ToTitleCase(reader.GetString(1))));
        return result;
    }
    public List<EquipmentCraftRow> SearchEquipment(string text, long afterProductRow = 0, CraftCategoryFilter? categories = null, long? slotId = null, bool anyItem = false)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            WITH equipment AS (
                SELECT item_id,slot_type_id,type_id AS armor_type FROM item_armors
                UNION ALL SELECT w.item_id,h.slot_type_id,NULL FROM item_weapons w JOIN holdables h ON h.id=w.holdable_id
                UNION ALL SELECT item_id,slot_type_id,NULL FROM item_accessories)
            SELECT p.craft_id,p.id,i.id,COALESCE(n.en,i.name),s.name,i.level,cost.cost,
                CASE WHEN p.use_grade IN ('t','true',1) THEN COALESCE(p.item_grade_id,0) ELSE MAX(i.fixed_grade,0) END,
                p.amount,e.armor_type,ic.filename,e.item_id IS NOT NULL
            FROM craft_products p JOIN crafts c ON c.id=p.craft_id JOIN items i ON i.id=p.item_id LEFT JOIN equipment e ON e.item_id=i.id
            LEFT JOIN enum_equip_slot_types s ON s.id=e.slot_type_id
            LEFT JOIN equip_slot_enchanting_costs cost ON cost.slot_type_id=e.slot_type_id
            LEFT JOIN icons ic ON ic.id=i.icon_id
            LEFT JOIN (SELECT idx,MAX(NULLIF(en_us,'')) en FROM localized_texts WHERE tbl_name='items' AND tbl_column_name='name' GROUP BY idx) n ON n.idx=i.id
            """ + " " + CategoryJoins + " " + """
            WHERE (cat_a.id=1 OR e.item_id IS NOT NULL) AND p.id>$after AND ($text='' OR i.id=$id OR p.craft_id=$id OR i.name LIKE $pattern ESCAPE '\' OR n.en LIKE $pattern ESCAPE '\')
            ORDER BY p.id LIMIT 500
            """;
        if (anyItem) command.CommandText = command.CommandText.Replace("(cat_a.id=1 OR e.item_id IS NOT NULL)", "1=1");
        if (categories is not null)
        {
            var filters = "";
            for (var level = 0; level < 4; level++)
            {
                if (categories.At(level) is not { } category) continue;
                var column = $"cat_{"abcd"[level]}.id";
                if (category == -1) filters += $" AND {column} IS NULL";
                else { filters += $" AND {column}=$category{level}"; command.Parameters.AddWithValue($"$category{level}", category); }
            }
            command.CommandText = command.CommandText.Replace("ORDER BY p.id LIMIT 500", filters + " ORDER BY p.id LIMIT 500");
        }
        if (slotId is { } selectedSlot)
        {
            var slotFilter = selectedSlot == -1 ? " AND e.item_id IS NULL " : " AND e.slot_type_id=$slot ";
            command.CommandText = command.CommandText.Replace("ORDER BY p.id LIMIT 500", slotFilter + " ORDER BY p.id LIMIT 500");
            if (selectedSlot != -1) command.Parameters.AddWithValue("$slot", selectedSlot);
        }
        command.Parameters.AddWithValue("$text", text.Trim()); command.Parameters.AddWithValue("$id", long.TryParse(text, out var id) ? id : -1);
        command.Parameters.AddWithValue("$pattern", "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%");
        command.Parameters.AddWithValue("$after", afterProductRow);
        var rows = new List<EquipmentCraftRow>(); using var reader = command.ExecuteReader();
        while (reader.Read()) rows.Add(new(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetString(3), reader.IsDBNull(4) ? "Non-equipment" : reader.GetString(4),
            reader.GetInt32(5), reader.IsDBNull(6) ? 0 : reader.GetDouble(6), reader.GetInt32(7), reader.IsDBNull(8) ? 0 : reader.GetInt64(8), reader.IsDBNull(9) ? null : reader.GetInt64(9), reader.IsDBNull(10) ? null : reader.GetString(10), reader.GetBoolean(11)));
        return rows;
    }
}
