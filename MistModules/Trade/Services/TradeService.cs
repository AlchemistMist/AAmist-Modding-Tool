// Author: AAmistAI
using MistCore.Localisation;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;

namespace MistModules.Trade.Services;

public enum TradeMode { Packs, TurnIns, Cargo, Prices }
public sealed record TradeRow(long Id, long ItemId, string Name, string? IconFilename, string Context, string Info, long CraftId = 0);
public sealed record TradePage(List<TradeRow> Rows, long Total);
public sealed record TradeBuyer(long Id, long NpcId, string Name, long ZoneId, string Zone, long BundleId,
    long Profit, long Ratio, long Refund, long CurrencyId, string Currency, bool Enabled, bool CargoVendor)
{
    public string Label => UiText.Format("Trade.BuyerChoiceFormat", Name, Zone, Currency, NpcId, BundleId);
}
public sealed record FreshnessRow(long Id, long Seconds, uint Rate, int? SellerShare)
{
    public string Label => UiText.Format("Trade.FreshnessBracketFormat", Seconds, Rate / 10d);
}
public sealed record TradeSettings(int Demand, double Interest, int SellerShare, int CoinUnits, long StockLimit);
public sealed record TradeDetail(string Summary, List<TradeRow> Recipes, List<TradeBuyer> Buyers,
    List<TradeRow> Supply, List<CargoPriceIndex> Indices, List<FreshnessRow> Freshness, TradeSettings Settings,
    long Refund, long Profit, long Ratio);

public sealed class TradeService(GameDatabase database)
{
    public const int BatchSize = 500;
    private const string Names = """
        WITH names AS MATERIALIZED (
          SELECT tbl_name,idx,MAX(NULLIF(en_us,'')) AS name FROM localized_texts
          WHERE tbl_column_name IN ('name','title','display_text')
            AND tbl_name IN ('items','npcs','crafts','zone_groups','tradegood_categories') GROUP BY tbl_name,idx)
        """;

    public TradePage Search(TradeMode mode, string query, long? afterId = null, bool includeTotal = true)
    {
        using var c = database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        using var cmd = c.CreateCommand(); cmd.Transaction = tx;
        BindLabels(cmd);
        var (select, from, key, extra) = mode switch
        {
            TradeMode.TurnIns => (
                "s.id,0,COALESCE(nn.name,n.name,s.name,$textMissingNpcPrefix||s.npc_id),NULL,COALESCE(zn.name,z.display_text,z.name,$textAnyZoneSpawnRequired), $textBuyerNpcPrefix||s.npc_id||' | '||$textBundleIdPrefix||s.specialty_bundle_id||' | '||CASE WHEN n.specialty IN ('t','1',1) THEN $textActiveBuyerLabel ELSE $textInactiveBuyerLabel END||CASE WHEN n.tradegood_buy IN ('t','1',1) THEN ' / '||$textCargoSellerLabel ELSE '' END",
                """
                FROM specialty_npcs s LEFT JOIN npcs n ON n.id=s.npc_id
                LEFT JOIN names nn ON nn.tbl_name='npcs' AND nn.idx=n.id
                LEFT JOIN zone_groups z ON z.id=s.zone_group_id LEFT JOIN names zn ON zn.tbl_name='zone_groups' AND zn.idx=z.id
                """, "s.id",
                """
                ($query='' OR s.id=$id OR s.npc_id=$id OR s.name LIKE $pattern ESCAPE '!' OR n.name LIKE $pattern ESCAPE '!'
                 OR nn.name LIKE $pattern ESCAPE '!' OR zn.name LIKE $pattern ESCAPE '!' OR z.display_text LIKE $pattern ESCAPE '!'
                 OR EXISTS (SELECT 1 FROM specialty_bundle_items b JOIN items i ON i.id=b.item_id
                    LEFT JOIN names ni ON ni.tbl_name='items' AND ni.idx=i.id WHERE b.specialty_bundle_id=s.specialty_bundle_id
                    AND (i.id=$id OR i.name LIKE $pattern ESCAPE '!' OR ni.name LIKE $pattern ESCAPE '!')))
                """),
            TradeMode.Cargo => (
                "g.id,i.id,COALESCE(ni.name,i.name,$textMissingItemPrefix||g.item_id),ic.filename,COALESCE(cn.name,cat.name,$textCategoryIdPrefix||g.tradegood_category_id),$textCargoBatchPrefix||g.count||' | '||$textCargoProfitPrefix||g.profit||' | '||$textRatioPrefix||g.ratio",
                """
                FROM tradegoods g LEFT JOIN items i ON i.id=g.item_id LEFT JOIN icons ic ON ic.id=i.icon_id
                LEFT JOIN names ni ON ni.tbl_name='items' AND ni.idx=i.id
                LEFT JOIN tradegood_categories cat ON cat.id=g.tradegood_category_id
                LEFT JOIN names cn ON cn.tbl_name='tradegood_categories' AND cn.idx=cat.id
                """, "g.id", "($query='' OR g.id=$id OR g.item_id=$id OR i.name LIKE $pattern ESCAPE '!' OR ni.name LIKE $pattern ESCAPE '!' OR cat.name LIKE $pattern ESCAPE '!' OR cn.name LIKE $pattern ESCAPE '!')"),
            _ => ("i.id,i.id,COALESCE(ni.name,i.name,''),ic.filename,COALESCE(zn.name,z.display_text,z.name,$textNoOriginZoneLabel),$textItemIdPrefix||i.id||' | '||$textOriginIdPrefix||COALESCE(i.specialty_zone_id,0)",
                """
                FROM items i LEFT JOIN icons ic ON ic.id=i.icon_id LEFT JOIN names ni ON ni.tbl_name='items' AND ni.idx=i.id
                LEFT JOIN zone_groups z ON z.id=i.specialty_zone_id LEFT JOIN names zn ON zn.tbl_name='zone_groups' AND zn.idx=z.id
                """, "i.id",
                """
                (COALESCE(i.specialty_zone_id,0)>0 OR EXISTS(SELECT 1 FROM specialty_bundle_items b WHERE b.item_id=i.id)
                  OR EXISTS(SELECT 1 FROM tradegoods g WHERE g.item_id=i.id))
                AND ($query='' OR i.id=$id OR i.name LIKE $pattern ESCAPE '!' OR ni.name LIKE $pattern ESCAPE '!'
                  OR zn.name LIKE $pattern ESCAPE '!' OR z.display_text LIKE $pattern ESCAPE '!'
                  OR EXISTS(SELECT 1 FROM craft_products cp JOIN crafts cr ON cr.id=cp.craft_id
                    LEFT JOIN names nc ON nc.tbl_name='crafts' AND nc.idx=cr.id WHERE cp.item_id=i.id
                    AND (cr.id=$id OR cr.title LIKE $pattern ESCAPE '!' OR nc.name LIKE $pattern ESCAPE '!')))
                """)
        };
        query = query.Trim();
        cmd.Parameters.AddWithValue("$query", query);
        cmd.Parameters.AddWithValue("$id", long.TryParse(query, out var id) ? id : -1);
        cmd.Parameters.AddWithValue("$pattern", "%" + query.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%");
        cmd.CommandText = Names + " SELECT COUNT(*) " + from + " WHERE " + extra;
        var total = includeTotal ? Convert.ToInt64(cmd.ExecuteScalar()) : -1;
        cmd.Parameters.AddWithValue("$after", (object?)afterId ?? DBNull.Value);
        cmd.CommandText = Names + " SELECT " + select + " " + from + " WHERE " + extra + $" AND ($after IS NULL OR {key}>$after) ORDER BY {key} LIMIT 500";
        var rows = ReadRows(cmd); tx.Commit(); return new(rows, total);
    }

    public TradeDetail Load(TradeMode mode, TradeRow row)
    {
        using var c = database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        using var cmd = c.CreateCommand(); cmd.Transaction = tx;
        BindLabels(cmd);
        cmd.Parameters.AddWithValue("$item", row.ItemId); cmd.Parameters.AddWithValue("$id", row.Id);
        List<TradeRow> recipes = [], supply = [];
        var buyers = Buyers(cmd, row.ItemId);
        long refund = 0, profit = 0, ratio = 1000;
        List<FreshnessRow> freshness = [];
        if (mode == TradeMode.TurnIns)
        {
            cmd.CommandText = Names + """
                SELECT b.id,i.id,COALESCE(ni.name,i.name,$textMissingItemPrefix||b.item_id),ic.filename,
                    $textItemIdPrefix||b.item_id||' | '||$textBundleIdPrefix||b.specialty_bundle_id,$textBundleProfitPrefix||b.profit||' | '||$textRatioPrefix||b.ratio
                FROM specialty_bundle_items b JOIN specialty_npcs s ON s.specialty_bundle_id=b.specialty_bundle_id
                LEFT JOIN items i ON i.id=b.item_id LEFT JOIN icons ic ON ic.id=i.icon_id
                LEFT JOIN names ni ON ni.tbl_name='items' AND ni.idx=i.id WHERE s.id=$id ORDER BY b.id
                """;
            supply = ReadRows(cmd);
            // Here the detail's buyer is the selected NPC, rather than all buyers of item zero.
            buyers = Buyers(cmd, null, row.Id);
        }
        else
        {
            cmd.CommandText = "SELECT refund FROM item_prices WHERE item_id=$item AND currency_id=0";
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read()) throw new InvalidOperationException(UiText.Format("Trade.MissingRefundRowFormat", row.ItemId));
                refund = r.GetInt64(0);
                if (r.Read()) throw new InvalidOperationException(UiText.Format("Trade.DuplicateRefundRowsFormat", row.ItemId));
            }
            cmd.CommandText = Names + """
                SELECT cp.id,i.id,COALESCE(ni.name,i.name,$textMissingItemPrefix||m.item_id),ic.filename,
                    $textCraftIdPrefix||cr.id||': '||COALESCE(nc.name,cr.title)||CASE WHEN cr.enable IN ('t','1',1) THEN '' ELSE $textDisabledCraftSuffix END,
                    COALESCE($textIngredientCountPrefix||m.amount,$textNoIngredientRowsLabel)||' | '||$textCraftProductCountPrefix||cp.amount||' ('||cp.rate||'%) | fee: '||cr.cost||$textCopperCurrencySuffix,cr.id
                FROM craft_products cp JOIN crafts cr ON cr.id=cp.craft_id LEFT JOIN craft_materials m ON m.craft_id=cr.id
                LEFT JOIN items i ON i.id=m.item_id LEFT JOIN icons ic ON ic.id=i.icon_id
                LEFT JOIN names ni ON ni.tbl_name='items' AND ni.idx=i.id LEFT JOIN names nc ON nc.tbl_name='crafts' AND nc.idx=cr.id
                WHERE cp.item_id=$item ORDER BY cr.id,m.id
                """;
            recipes = ReadRows(cmd);
            cmd.CommandText = """
                SELECT f.id,f.time,f.reward_rate,f.seller_share_ratio FROM item_backpacks b
                JOIN freshness_group_items f ON f.freshness_group_id=b.freshness_group_id
                WHERE b.item_id=$item ORDER BY f.time,f.id
                """;
            using (var r = cmd.ExecuteReader()) while (r.Read()) freshness.Add(new(r.GetInt64(0), r.GetInt64(1),
                checked((uint)r.GetInt64(2)), r.IsDBNull(3) ? null : r.GetInt32(3)));
            if (mode == TradeMode.Cargo)
            {
                cmd.CommandText = "SELECT profit,ratio FROM tradegoods WHERE id=$id";
                using (var r = cmd.ExecuteReader()) if (r.Read()) { profit = r.GetInt64(0); ratio = r.GetInt64(1); }
                cmd.CommandText = Names + """
                    SELECT m.id,COALESCE(i.id,0),COALESCE(ni.name,i.name,m.text,$textSupplyTagIdPrefix||m.tag_id),ic.filename,
                      $textMaterialTagIdPrefix||m.tag_id,$textRequiredSupplyPrefix||m.count||' | '||$textProductionBatchSizePrefix||g.count
                    FROM tradegood_materials m JOIN tradegoods g ON g.id=m.tradegood_id
                    LEFT JOIN tagged_items ti ON ti.tag_id=m.tag_id LEFT JOIN items i ON i.id=ti.item_id
                    LEFT JOIN icons ic ON ic.id=i.icon_id LEFT JOIN names ni ON ni.tbl_name='items' AND ni.idx=i.id
                    WHERE m.tradegood_id=$id ORDER BY m.id,i.id
                    """;
                supply = ReadRows(cmd);
            }
        }
        cmd.CommandText = "SELECT stock,price_index,charge,stock_label FROM tradegood_priceindices ORDER BY CASE WHEN stock<0 THEN 1 ELSE 0 END,stock";
        List<CargoPriceIndex> indices = [];
        using (var r = cmd.ExecuteReader()) while (r.Read()) indices.Add(new(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3)));
        var settings = Settings(cmd, mode == TradeMode.Cargo || IsCargo(cmd, row.ItemId));
        var summary = mode == TradeMode.TurnIns
            ? UiText.Format("Trade.TurnInBundleOverviewFormat", row.Name)
            : UiText.Format("Trade.PackOverviewFormat", row.Name, row.ItemId, row.Context, TradePricing.Money(refund), recipes.Select(r => r.Context).Distinct().Count(), buyers.Count);
        tx.Commit(); return new(summary, recipes, buyers, supply, indices, freshness, settings, refund, profit, ratio);
    }

    private static bool IsCargo(SqliteCommand cmd, long itemId)
    {
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM tradegoods WHERE item_id=$item)";
        return Convert.ToInt64(cmd.ExecuteScalar()) != 0;
    }

    private static TradeSettings Settings(SqliteCommand cmd, bool cargo)
    {
        cmd.CommandText = "SELECT e.name,c.value FROM content_configs c JOIN enum_content_configs e ON e.id=c.id";
        var values = new Dictionary<string, int>();
        using (var r = cmd.ExecuteReader()) while (r.Read())
        {
            if (!values.TryAdd(r.GetString(0), r.GetInt32(1))) throw new InvalidOperationException(UiText.Format("Trade.DuplicateContentConfigurationFormat", r.GetString(0)));
        }
        int Get(string key) => values.TryGetValue(key, out var value) ? value : throw new InvalidOperationException(UiText.Format("Trade.MissingContentConfigurationFormat", key));
        return new(Get("max_specialty_price_ratio"), Get(cargo ? "tradegoods_mail_interest" : "specialty_mail_interest") / 10d,
            Get("seller_share_ratio"), Get("tradegoods_coin_per_gold_ratio"), Get("tradegoods_stock_limit"));
    }

    private static List<TradeBuyer> Buyers(SqliteCommand cmd, long? item, long? outlet = null)
    {
        cmd.Parameters.AddWithValue("$outlet", (object?)outlet ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$buyerItem", (object?)item ?? DBNull.Value);
        cmd.CommandText = Names + """
            SELECT s.id,s.npc_id,COALESCE(nn.name,n.name,s.name,$textMissingNpcPrefix||s.npc_id),s.zone_group_id,
                COALESCE(zn.name,z.display_text,z.name,$textAnyZoneSpawnRequired),s.specialty_bundle_id,
                COALESCE(b.profit,0),COALESCE(b.ratio,0),COALESCE(p.refund,0),COALESCE(n.specialty_coin_id,0),
                COALESCE(coin.name,ci.name,$textItemIdPrefix||n.specialty_coin_id),n.specialty,n.tradegood_buy
            FROM specialty_npcs s LEFT JOIN npcs n ON n.id=s.npc_id
            LEFT JOIN specialty_bundle_items b ON b.specialty_bundle_id=s.specialty_bundle_id AND b.item_id=$buyerItem
            LEFT JOIN item_prices p ON p.item_id=b.item_id AND p.currency_id=0
            LEFT JOIN names nn ON nn.tbl_name='npcs' AND nn.idx=n.id
            LEFT JOIN zone_groups z ON z.id=s.zone_group_id LEFT JOIN names zn ON zn.tbl_name='zone_groups' AND zn.idx=z.id
            LEFT JOIN items ci ON ci.id=n.specialty_coin_id LEFT JOIN names coin ON coin.tbl_name='items' AND coin.idx=ci.id
            WHERE ($outlet IS NOT NULL AND s.id=$outlet) OR ($outlet IS NULL AND b.id IS NOT NULL) ORDER BY s.id,b.id
            """;
        List<TradeBuyer> buyers = [];
        using (var r = cmd.ExecuteReader()) while (r.Read())
        {
            var currency = r.GetInt64(9);
            buyers.Add(new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetInt64(5),
                r.GetInt64(6), r.GetInt64(7), r.GetInt64(8), currency, currency == 0 ? UiText.Get("Trade.GoldCurrencyLabel") : r.GetString(10), Flag(r, 11), Flag(r, 12)));
        }
        cmd.Parameters.RemoveAt("$outlet"); cmd.Parameters.RemoveAt("$buyerItem"); return buyers;
    }

    // Bind UI labels, not SQL names or game data. All lookups use the app UI culture.
    private static void BindLabels(SqliteCommand command)
    {
        foreach (var key in new[]
        {
            "MissingNpcPrefix",
            "AnyZoneSpawnRequired",
            "BuyerNpcPrefix",
            "BundleIdPrefix",
            "ActiveBuyerLabel",
            "InactiveBuyerLabel",
            "CargoSellerLabel",
            "MissingItemPrefix",
            "CategoryIdPrefix",
            "CargoBatchPrefix",
            "CargoProfitPrefix",
            "RatioPrefix",
            "NoOriginZoneLabel",
            "ItemIdPrefix",
            "OriginIdPrefix",
            "BundleProfitPrefix",
            "CraftIdPrefix",
            "DisabledCraftSuffix",
            "IngredientCountPrefix",
            "NoIngredientRowsLabel",
            "CraftProductCountPrefix",
            "CraftFeePrefix",
            "CopperCurrencySuffix",
            "SupplyTagIdPrefix",
            "MaterialTagIdPrefix",
            "RequiredSupplyPrefix",
            "ProductionBatchSizePrefix",
        })
            command.Parameters.AddWithValue("$text" + key, UiText.Get("Trade." + key));
    }

    private static bool Flag(SqliteDataReader r, int i) => !r.IsDBNull(i) && Convert.ToString(r.GetValue(i)) is "t" or "1" or "True";
    private static List<TradeRow> ReadRows(SqliteCommand cmd)
    {
        List<TradeRow> rows = [];
        using var r = cmd.ExecuteReader();
        while (r.Read()) rows.Add(new(r.GetInt64(0), r.IsDBNull(1) ? 0 : r.GetInt64(1), r.IsDBNull(2) ? "" : r.GetString(2),
            r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? "" : r.GetString(4), r.IsDBNull(5) ? "" : r.GetString(5),
            r.FieldCount > 6 ? r.GetInt64(6) : 0));
        return rows;
    }
}
