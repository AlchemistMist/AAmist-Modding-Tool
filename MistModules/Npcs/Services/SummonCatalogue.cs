// Author: AAmistAI
using MistCore.Db.Game;

namespace MistModules.Npcs.Services;

[Flags]
public enum SummonKind { Npc = 1, Mount = 2, BattlePet = 4 }

public sealed record SummonItem(long Id, string Name)
{
    public string Label => $"#{Id} {Name}";
}

public sealed record SummonModel(long Id, string ModelName, string Path, SummonKind Kinds,
    IReadOnlyList<string> NpcNames, IReadOnlyList<string> Families, IReadOnlyList<SummonItem> Items)
{
    public string Name => Items.FirstOrDefault()?.Name ?? NpcNames.FirstOrDefault() ?? ModelName;
}

public sealed record SummonArmour(long AssetId, string Icon, long Slot, string SlotName,
    IReadOnlyList<SummonItem> Items, IReadOnlyList<string> Paths);

/// <summary>Reads model and pet equipment relationships without changing the game database.</summary>
public sealed class SummonCatalogue(GameDatabase database)
{
    public IReadOnlyList<SummonModel> ReadModels()
    {
        using var db = database.OpenConnection();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            WITH names AS MATERIALIZED (
                SELECT tbl_name, idx, MIN(NULLIF(TRIM(en_us),'')) AS title
                FROM localized_texts WHERE tbl_column_name='name' AND tbl_name IN ('npcs','items')
                GROUP BY tbl_name, idx
            )
            SELECT m.id, COALESCE(NULLIF(TRIM(m.name),''),'Model ' || m.id),
                COALESCE(a.model_file,v.normal,h.normal,''),
                COALESCE(p.mate_type_id,0),
                COALESCE(nn.title,NULLIF(TRIM(n.name),''),''),
                COALESCE(k.name,''),
                COALESCE(s.item_id,0), COALESCE(ni.title,NULLIF(TRIM(i.name),''),'Item ' || s.item_id,'')
            FROM npcs n JOIN models m ON m.id=n.model_id AND m.id>0
            LEFT JOIN actor_models a ON m.sub_type='ActorModel' AND a.id=m.sub_id
            LEFT JOIN vehicle_models v ON m.sub_type='VehicleModel' AND v.id=m.sub_id
            LEFT JOIN ship_models h ON m.sub_type='ShipModel' AND h.id=m.sub_id
            LEFT JOIN mate_equip_slot_packs p ON p.id=n.mate_equip_slot_pack_id
            LEFT JOIN enum_mate_kinds k ON k.id=n.mate_kind_id
            LEFT JOIN item_summon_mates s ON s.npc_id=n.id
            LEFT JOIN items i ON i.id=s.item_id
            LEFT JOIN names nn ON nn.tbl_name='npcs' AND nn.idx=n.id
            LEFT JOIN names ni ON ni.tbl_name='items' AND ni.idx=i.id
            ORDER BY (s.item_id IS NULL), n.id, s.item_id
            """;
        using var reader = cmd.ExecuteReader();
        var entries = new Dictionary<long, ModelBuilder>();
        while (reader.Read())
        {
            var id = reader.GetInt64(0);
            if (!entries.TryGetValue(id, out var entry))
                entries.Add(id, entry = new(id, reader.GetString(1), NormalizePath(reader.GetString(2))));
            entry.Kinds |= reader.GetInt32(3) switch { 1 => SummonKind.Mount, 2 => SummonKind.BattlePet, _ => SummonKind.Npc };
            var name = reader.GetString(4);
            if (name.Length > 0) entry.Names.Add(name);
            var family = reader.GetString(5);
            if (family.Length > 0) entry.Families.Add(family.Replace('_', ' '));
            var item = reader.GetInt64(6);
            if (item > 0) entry.Items.TryAdd(item, new(item, reader.GetString(7)));
        }
        return entries.Values.Select(e => e.Build()).ToArray();
    }

    public IReadOnlyList<SummonArmour> ReadArmour(long modelId)
    {
        using var db = database.OpenConnection();
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$model", modelId);
        cmd.CommandText = """
            WITH RECURSIVE linked AS MATERIALIZED (
                SELECT DISTINCT x.item_id
                FROM npcs n JOIN mate_equip_pack_groups g ON g.npc_id=n.id
                JOIN mate_equip_pack_items x ON x.mate_equip_pack_id=g.mate_equip_pack_id
                WHERE n.model_id=$model
            ),
            pieces AS MATERIALIZED (
                SELECT DISTINCT a.item_id, a.slot_type_id, a.asset_id
                FROM item_armors a JOIN linked l ON l.item_id=a.item_id
            ),
            roots AS (
                SELECT p.item_id, p.slot_type_id, p.asset_id AS armour_id, x.asset_id AS id, 0 AS source
                FROM pieces p JOIN item_armor_assets x ON x.armor_asset_id=p.asset_id
                UNION ALL
                SELECT p.item_id, p.slot_type_id, p.asset_id, a.default_asset_id, 1
                FROM pieces p JOIN armor_assets a ON a.id=p.asset_id
            ),
            ranked AS (
                SELECT r.*, DENSE_RANK() OVER (PARTITION BY r.item_id,r.slot_type_id,r.armour_id
                    ORDER BY CASE WHEN a.model_id=$model THEN 0 ELSE 1 END, r.source) AS preference
                FROM roots r JOIN item_assets a ON a.id=r.id
                WHERE COALESCE(a.model_id,0) IN (0,$model)
            ),
            chain(item_id, slot_type_id, root_id, id) AS (
                SELECT item_id,slot_type_id,id,id FROM ranked WHERE preference=1
                UNION
                SELECT c.item_id,c.slot_type_id,c.root_id,a.more_asset_id FROM chain c
                JOIN item_assets a ON a.id=c.id WHERE a.more_asset_id>0
            ),
            paths AS (
                SELECT c.item_id,c.slot_type_id,c.root_id,COALESCE(NULLIF(a.path,''),am.model_file,'') AS path
                FROM chain c JOIN item_assets a ON a.id=c.id
                LEFT JOIN models m ON m.id=a.model_id AND m.sub_type='ActorModel'
                LEFT JOIN actor_models am ON am.id=m.sub_id
            ),
            titles AS (
                SELECT t.idx, MIN(NULLIF(TRIM(t.en_us),'')) AS title
                FROM localized_texts t WHERE t.tbl_name='items' AND t.tbl_column_name='name'
                AND t.idx IN (SELECT item_id FROM linked) GROUP BY t.idx
            )
            SELECT DISTINCT l.item_id, COALESCE(t.title,NULLIF(TRIM(i.name),''),'Item ' || l.item_id),
                COALESCE(ic.filename,''),path.slot_type_id,COALESCE(s.name,'other'),
                path.path,path.root_id
            FROM linked l
            JOIN paths path ON path.item_id=l.item_id
            LEFT JOIN enum_equip_slot_types s ON s.id=path.slot_type_id
            LEFT JOIN items i ON i.id=l.item_id
            LEFT JOIN icons ic ON ic.id=i.icon_id
            LEFT JOIN titles t ON t.idx=l.item_id
            ORDER BY 4, 2 COLLATE NOCASE, 1, 6, 7
            """;
        using var reader = cmd.ExecuteReader();
        var pieces = new Dictionary<(long Asset, long Slot), ArmourBuilder>();
        while (reader.Read())
        {
            var key = (Asset: reader.GetInt64(6), Slot: reader.GetInt64(3));
            if (!pieces.TryGetValue(key, out var piece))
                pieces.Add(key, piece = new(key.Asset, key.Slot, reader.GetString(4)));
            var item = reader.GetInt64(0);
            piece.Items.TryAdd(item, new(item, reader.GetString(1)));
            if (piece.Icon.Length == 0) piece.Icon = reader.GetString(2);
            var path = NormalizePath(reader.GetString(5));
            if (path.Length > 0) piece.Paths.Add(path);
        }
        return pieces.Values.Where(e => e.Paths.Count > 0).Select(e => e.Build()).ToArray();
    }

    private static string NormalizePath(string path)
    {
        path = path.Trim().Replace('\\', '/');
        return System.IO.Path.GetExtension(path).ToLowerInvariant() is ".cdf" or ".chr" or ".cgf" ? path : "";
    }

    private sealed class ModelBuilder(long id, string name, string path)
    {
        public SummonKind Kinds;
        public readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Families = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<long, SummonItem> Items = new();

        public SummonModel Build() => new(id, name, path, Kinds, Names.ToArray(),
            Families.Order(StringComparer.OrdinalIgnoreCase).ToArray(), Items.Values
                .OrderBy(i => i.Id).ToArray());
    }

    private sealed class ArmourBuilder(long id, long slot, string slotName)
    {
        public string Icon = "";
        public readonly Dictionary<long, SummonItem> Items = [];
        public readonly HashSet<string> Paths = new(StringComparer.OrdinalIgnoreCase);
        public SummonArmour Build() => new(id, Icon, slot, slotName, Items.Values.ToArray(), Paths.ToArray());
    }
}
