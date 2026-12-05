// Author: AAmistAI
using MistCore.Localisation;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MistCore.Db.Game;

namespace MistModules.Npcs.Services;

public sealed record NpcSpawnLocation(long NpcId, long SpawnerType, long PlacementId, string Zone, string Position, string Source, string InstanceKey = "")
{
    public string ZoneLabel => NpcSpawnersService.DisplayZone(Zone);
}

/// <summary>Reads placement files once per refresh. Outfit and Spawners modes share this reader.</summary>
public sealed class NpcSpawnersService(GameDatabase database, string gameRoot)
{
    public string GameRoot => gameRoot;
    public List<string> Warnings { get; } = [];
    public List<NpcSpawnLocation> Read()
    {
        Warnings.Clear();
        using var db = database.OpenConnection();
        var members = new Dictionary<long, List<(long Id, string Type)>>();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT npc_spawner_id,member_id,member_type FROM npc_spawner_npcs WHERE member_id IS NOT NULL";
            using var r = cmd.ExecuteReader();
            while (r.Read()) { if (!members.ContainsKey(r.GetInt64(0))) members[r.GetInt64(0)] = []; members[r.GetInt64(0)].Add((r.GetInt64(1), r.IsDBNull(2) ? "" : r.GetString(2))); }
        }
        var groups = new Dictionary<long,List<long>>();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT npc_group_id,npc_id FROM npc_group_members WHERE npc_id>0";
            using var r = cmd.ExecuteReader();
            while(r.Read()){if(!groups.ContainsKey(r.GetInt64(0)))groups[r.GetInt64(0)]=[];groups[r.GetInt64(0)].Add(r.GetInt64(1));}
        }
        IEnumerable<long> Resolve(long type, HashSet<long> seen)
        {
            if (!seen.Add(type) || !members.TryGetValue(type, out var entries)) yield break;
            foreach (var entry in entries)
                if (entry.Type == "Npc") yield return entry.Id;
                else if (entry.Type == "NpcGroup" && groups.TryGetValue(entry.Id, out var group))
                    foreach (var id in group) yield return id;
                else if (entry.Type.Contains("Spawner", StringComparison.OrdinalIgnoreCase))
                    foreach (var id in Resolve(entry.Id, new(seen))) yield return id;
        }
        var zoneNames = new Dictionary<string, string>();
        using (var cmd = db.CreateCommand())
        {
            // Placement folder numbers are zone keys, not zone group IDs.
            cmd.CommandText = "SELECT zone_key,COALESCE(NULLIF(display_text,''),name,'') FROM zones ORDER BY id";
            using var r = cmd.ExecuteReader(); while (r.Read()) zoneNames.TryAdd(r.GetValue(0).ToString()!, r.GetString(1));
        }
        var result = new List<NpcSpawnLocation>();
        var worldsRoot = Path.Combine(gameRoot, "worlds");
        var files = new List<string>();
        if(!Directory.Exists(worldsRoot)){Warnings.Add(UiText.Format("Npcs.SpawnersWorldFolderMissingWarning", worldsRoot));return result;}
        foreach(var world in Directory.EnumerateDirectories(worldsRoot))
        {
            // Direct each scan to the active zone tree. Sibling trees are not sources.
            var zoneRoot=Path.Combine(world,"level_design","zone");
            if(Directory.Exists(zoneRoot))files.AddRange(Directory.EnumerateFiles(zoneRoot,"npc_spawners.g",SearchOption.AllDirectories));
            foreach(var folder in new[]{"cinemas","cinematic","cinamatic"})
            {
                var cinemaRoot=Path.Combine(world,folder);
                if(Directory.Exists(cinemaRoot))files.AddRange(Directory.EnumerateFiles(cinemaRoot,"*.xml",SearchOption.AllDirectories));
            }
        }
        foreach (var file in files.OrderBy(f=>f.Contains("zone_server",StringComparison.OrdinalIgnoreCase)?0:1))
        {
            var relative = Path.GetRelativePath(gameRoot, file).Replace('\\', '/');
            var cinema = Regex.IsMatch(relative, @"/(cinemas|cinematic|cinamatic)/", RegexOptions.IgnoreCase);
            try
            {
                if (cinema && Path.GetExtension(file).Equals(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var entity in XDocument.Load(file).Descendants("Entity"))
                    {
                        var value = entity.Element("Properties")?.Attribute("npctype_NpcType")?.Value;
                        if (long.TryParse(value, out var npc) && npc > 0) result.Add(new(npc, 0, 0, "Cinema", entity.Attribute("Pos")?.Value ?? "", relative, entity.Attribute("EntityGuid")?.Value ?? entity.Attribute("EntityId")?.Value ?? entity.ToString()));
                    }
                }
                else if (Path.GetExtension(file).Equals(".g", StringComparison.OrdinalIgnoreCase))
                {
                    var zone = Regex.Match(relative, @"/zone/([^/]+)/").Groups[1].Value;
                    var label = cinema ? "Cinema" : zoneNames.TryGetValue(zone, out var name) ? $"{name} [{zone}]" : zone.Length > 0 ? $"Zone key {zone}" : "Unmapped zone";
                    foreach (var placement in ParsePlacements(File.ReadAllText(file)))
                        foreach (var npc in Resolve(placement.Type, [] ).Distinct()) result.Add(new(npc, placement.Type, placement.Id, label, placement.Position, relative));
                }
            }
            catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException) { Warnings.Add(relative + ": " + ex.Message); }
        }
        // Editor/server exports often contain the same placement. Count each placed NPC once.
        return result.DistinctBy(PlacementKey).ToList();
    }
    public static string PlacementKey(NpcSpawnLocation row) => row.PlacementId>0
        ? $"{row.NpcId}:{row.Source.Split('/').ElementAtOrDefault(1)}:{row.Zone}:{row.PlacementId}"
        : $"{row.NpcId}:{row.Zone}:{row.Source}:{row.InstanceKey}:{row.Position}";
    public static string ZoneGroupName(string zone)
    {
        var name=Regex.Replace(zone,@"\s*\[\d+\]$","").Trim();
        if(name.StartsWith("Zone key ",StringComparison.OrdinalIgnoreCase))return name;
        return Regex.Replace(name,@"[\s_-]+\d+$","").Trim();
    }
    // The labels below are presentation only: canonical zone text remains in the filter/session keys.
    public static string DisplayZone(string zone) => zone switch
    {
        "Cinema" => UiText.Get("Npcs.SpawnersCinematicZoneLabel"),
        "Unmapped zone" => UiText.Get("Npcs.SpawnersUnmappedZoneLabel"),
        _ when zone.StartsWith("Zone key ", StringComparison.Ordinal) =>
            UiText.Format("Npcs.SpawnersUnresolvedZoneKeyLabel", zone["Zone key ".Length..]),
        _ => zone
    };

    public static List<NpcZoneUsage> Summarize(IEnumerable<OutfitNpc> npcs,IEnumerable<NpcSpawnLocation> locations)
    {
        var byNpc=locations.DistinctBy(PlacementKey).ToLookup(l=>l.NpcId);
        return npcs.DistinctBy(n=>n.Id).Select(n=>
        {
            var zones=byNpc[n.Id].GroupBy(l=>ZoneGroupName(l.Zone)).OrderBy(g=>g.Key).ToArray();
            return new NpcZoneUsage(n.Id,n.Name,n.RaceCode,n.Gender,zones.Length==0?UiText.Get("Npcs.SpawnersNoPlacementFound"):string.Join("\n",zones.Select(g=>DisplayZone(g.Key))),string.Join("\n",zones.Select(g=>g.Count().ToString())));
        }).ToList();
    }
    public static IEnumerable<(long Id, long Type, string Position)> ParsePlacements(string text)
    {
        foreach (var block in Regex.Split(text, @"(?m)^spawner\s*\r?$").Skip(1))
        {
            var id = Regex.Match(block, @"\bspawnerId\s+(\d+)");
            var type = Regex.Match(block, @"\bspawnerType\s+(\d+)");
            if (id.Success && type.Success) yield return (long.Parse(id.Groups[1].Value), long.Parse(type.Groups[1].Value), Regex.Match(block, @"\bpos\s*\(([^)]+)\)").Groups[1].Value);
        }
    }
}

public sealed record NpcZoneUsage(long Npc,string Name,string Race,string Gender,string Zones,string Count);
