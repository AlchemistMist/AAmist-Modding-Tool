// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;

namespace MistModules.Crafts.Services;

public sealed partial class CraftService
{
    public IReadOnlyList<(string Name, int Level, string? IconFilename)> GetSetPreviewItems(IEnumerable<long> itemIds)
    {
        var ids = itemIds.ToArray();
        var found = items.FindItems(ids).ToDictionary(row => row.Id);
        return ids.Select(id => found.TryGetValue(id, out var row) ? (row.Name, (int)row.Level, row.IconFilename)
            : (UiText.Get("Crafts.RecipeItemMissing"), 0, (string?)null)).ToArray();
    }
    public (EquipmentCraftRow Product, CraftDetail Detail) NewEquipmentRecipe(long itemId)
    {
        var product = GetSetItemInfo(itemId);
        var item = GetOverviewItem(itemId);
        var detail = NewCraft();
        foreach (var record in detail.Records)
        {
            if (record.Table == "crafts") record.Values["title"] = item.Name;
            if (record.Key == "localized:title" && record.Values.ContainsKey(EditLanguage)) record.Values[EditLanguage] = item.Name;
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
        var equipment = items.FindEquipmentItem(itemId) ?? throw new ArgumentException(UiText.Format("Crafts.RecipeItemIdDoesNotExist", itemId));
        var item = GetOverviewItem(itemId);
        return new(-1, -1, itemId, item.Name, equipment.Slot ?? "Other", (int)equipment.Level, equipment.EnchantCost,
            equipment.FixedGrade, 1, equipment.ArmourType, item.IconFilename, equipment.IsEquipment);
    }
    public string? GetArmorSlot(long itemId) => items.FindArmourSlot(itemId);
    public List<EquipmentSlotFilter> GetEquipmentSlotFilters()
    {
        using var connection = database.OpenConnection(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,name FROM enum_equip_slot_types ORDER BY id";
        var result = new List<EquipmentSlotFilter> { new(null, UiText.Get("Crafts.AllEquipmentSlots")), new(-1, UiText.Get("Crafts.NonEquippableRecipeOutputsFilter")) };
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
