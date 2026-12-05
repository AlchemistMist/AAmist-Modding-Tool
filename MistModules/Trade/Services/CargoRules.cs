// Author: AAmistAI
using MistCore.Localisation;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;

namespace MistModules.Trade.Services;

public sealed record CargoMaterial(long Id, long TagId, long Count);
public sealed record CargoRules(long Id, long CategoryId, long Count, long Profit, long Ratio, List<CargoMaterial> Materials);

public sealed class CargoRulesService(GameDatabase database)
{
    public CargoRules Load(long id)
    {
        using var c = database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        var rules = Load(c, tx, id); tx.Commit(); return rules;
    }

    private static CargoRules Load(SqliteConnection c, SqliteTransaction tx, long id)
    {
        using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.Parameters.AddWithValue("$id", id);
        cmd.CommandText = "SELECT tradegood_category_id,count,profit,ratio FROM tradegoods WHERE id=$id";
        long category, count, profit, ratio;
        using (var r = cmd.ExecuteReader())
        {
            if (!r.Read()) throw new InvalidOperationException(UiText.Get("Trade.CargoDefinitionMissing"));
            category = r.GetInt64(0); count = r.GetInt64(1); profit = r.GetInt64(2); ratio = r.GetInt64(3);
        }
        cmd.CommandText = "SELECT id,tag_id,count FROM tradegood_materials WHERE tradegood_id=$id ORDER BY id";
        List<CargoMaterial> materials = [];
        using (var r = cmd.ExecuteReader()) while (r.Read()) materials.Add(new(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2)));
        return new(id, category, count, profit, ratio, materials);
    }

    public CargoRules Save(CargoRules original, CargoRules draft)
    {
        if (draft.Id != original.Id || draft.CategoryId != original.CategoryId) throw new ArgumentException(UiText.Get("Trade.CargoIdentityCannotChange"));
        Positive(draft.Count, UiText.Get("Trade.CargoPerBatchLabel"));
        if (draft.Ratio < 0 || draft.Ratio > uint.MaxValue) throw new ArgumentException("Price ratio must be between 0 and 4294967295.");
        if (draft.Profit < 0 || draft.Profit > uint.MaxValue) throw new ArgumentException("Profit must be between 0 and 4294967295.");
        if (draft.Materials.Count == 0) throw new ArgumentException(UiText.Get("Trade.SupplyRequirementRequired"));
        if (draft.Materials.Select(m => m.Id).Distinct().Count() != draft.Materials.Count
            || draft.Materials.Select(m => m.TagId).Distinct().Count() != draft.Materials.Count)
            throw new ArgumentException("Supply row IDs and tag IDs must be unique.");
        foreach (var m in draft.Materials)
        {
            Positive(m.TagId, UiText.Get("Trade.SupplyTagIdColumn")); Positive(m.Count, UiText.Get("Trade.RequiredPacksColumn"));
            if (m.Id > 0 && !original.Materials.Any(o => o.Id == m.Id)) throw new ArgumentException(UiText.Get("Trade.UnknownSupplyRow"));
        }
        using var c = database.OpenCreationConnection(); using var tx = c.BeginTransaction();
        var current = Load(c, tx, original.Id);
        if (current.Count != original.Count || current.Profit != original.Profit || current.Ratio != original.Ratio
            || current.CategoryId != original.CategoryId || !current.Materials.SequenceEqual(original.Materials))
            throw new InvalidOperationException(UiText.Get("Trade.CargoRulesChanged"));
        using var cmd = c.CreateCommand(); cmd.Transaction = tx;
        foreach (var m in draft.Materials)
        {
            cmd.Parameters.Clear(); cmd.Parameters.AddWithValue("$tag", m.TagId);
            cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM tags WHERE id=$tag)";
            if (Convert.ToInt64(cmd.ExecuteScalar()) == 0) throw new ArgumentException(UiText.Format("Trade.SupplyTagMissingFormat", m.TagId));
            cmd.Parameters.AddWithValue("$id", original.Id); cmd.Parameters.AddWithValue("$category", original.CategoryId);
            cmd.CommandText = """
                SELECT EXISTS(SELECT 1 FROM tradegood_materials m JOIN tradegoods g ON g.id=m.tradegood_id
                WHERE g.tradegood_category_id=$category AND g.id<>$id AND
                (m.tag_id=$tag OR EXISTS(SELECT 1 FROM tagged_items a JOIN tagged_items b ON b.item_id=a.item_id
                  WHERE a.tag_id=$tag AND b.tag_id=m.tag_id)))
                """;
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 0) throw new ArgumentException(UiText.Format("Trade.SupplyTagOverlapsOtherCargoFormat", m.TagId));
            foreach (var other in draft.Materials.Where(o => o.Id != m.Id))
            {
                if (cmd.Parameters.Contains("$other")) cmd.Parameters.RemoveAt("$other");
                cmd.Parameters.AddWithValue("$other", other.TagId);
                cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM tagged_items a JOIN tagged_items b ON b.item_id=a.item_id WHERE a.tag_id=$tag AND b.tag_id=$other)";
                if (Convert.ToInt64(cmd.ExecuteScalar()) != 0) throw new ArgumentException(UiText.Get("Trade.SupplyTagsOverlap"));
            }
        }
        cmd.Parameters.Clear(); cmd.Parameters.AddWithValue("$id", draft.Id);
        cmd.Parameters.AddWithValue("$count", draft.Count); cmd.Parameters.AddWithValue("$profit", draft.Profit); cmd.Parameters.AddWithValue("$ratio", draft.Ratio);
        if (draft.Count != original.Count || draft.Profit != original.Profit || draft.Ratio != original.Ratio)
        {
            cmd.CommandText = "UPDATE tradegoods SET count=$count,profit=$profit,ratio=$ratio WHERE id=$id";
            cmd.ExecuteNonQuery();
        }
        foreach (var removed in original.Materials.Where(m => draft.Materials.All(d => d.Id != m.Id)))
        {
            LocalisedTextWriter.DeleteRecord(c, tx, "tradegood_materials", removed.Id);
        }
        foreach (var m in draft.Materials)
        {
            if (m.Id <= 0)
            {
                database.Text.InsertRecord(c, tx, "tradegood_materials", new Dictionary<string, object?>
                {
                    ["tradegood_id"] = draft.Id, ["tag_id"] = m.TagId, ["count"] = m.Count, ["icon_id"] = 0L, ["text"] = ""
                });
                continue;
            }
            if (original.Materials.Contains(m)) continue;
            cmd.Parameters.Clear(); cmd.Parameters.AddWithValue("$id", m.Id); cmd.Parameters.AddWithValue("$owner", draft.Id);
            cmd.Parameters.AddWithValue("$tag", m.TagId); cmd.Parameters.AddWithValue("$count", m.Count);
            cmd.CommandText = "UPDATE tradegood_materials SET tag_id=$tag,count=$count WHERE id=$id AND tradegood_id=$owner";
            cmd.ExecuteNonQuery();
        }
        var saved = Load(c, tx, draft.Id); tx.Commit(); return saved;
    }

    private static void Positive(long value, string field)
    { if (value <= 0 || value > uint.MaxValue) throw new ArgumentException(UiText.Format("Trade.CargoRangeRequiredFormat", field)); }

    public static long Produced(long currentStock, long stockLimit, long outputCount, IEnumerable<(long Available, long Required)> materials)
    {
        if (currentStock < 0 || stockLimit <= 0 || outputCount <= 0) throw new ArgumentException(UiText.Get("Trade.InvalidStockOrBatchSize"));
        var rows = materials.ToArray();
        if (rows.Length == 0 || rows.Any(m => m.Available < 0 || m.Required <= 0)) throw new ArgumentException(UiText.Get("Trade.InvalidSupplyRequirements"));
        var capacity = Math.Max(0, stockLimit - currentStock);
        var batches = Math.Min(rows.Min(m => m.Available / m.Required), capacity / outputCount);
        return checked(batches * outputCount);
    }
}
