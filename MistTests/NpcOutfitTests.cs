// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Npcs.Services;
namespace MistTests;
public sealed class NpcOutfitTests
{
    [Fact]
    public void NpcCardsAreAnAvailableNpcModuleMode()
    {
        var module = new MistModules.Npcs.NpcsModule();
        Assert.Contains(module.DataWindow.Modes, mode => mode.Name == "NPC Cards");
    }
    [Fact]
    public void PlacementsUseSpawnerTypeNotPlacementId()
    {
        var rows=NpcSpawnersService.ParsePlacements("spawner\n    spawnerId 484\n    spawnerType 541\n    points\n        point\n            pos ( x 1, y 2, z 3 )\nspawner\n    spawnerId 485\n    spawnerType 542\n").ToList();
        Assert.Equal(2,rows.Count);Assert.Equal(484,rows[0].Id);Assert.Equal(541,rows[0].Type);Assert.Contains("x 1",rows[0].Position);
    }
    [Fact]
    public void ResolvesNestedSpawnersZoneKeysAndCinemaWithoutFalseNpcIds()
    {
        var root=Path.Combine(Path.GetTempPath(),"mist-npc-"+Guid.NewGuid());Directory.CreateDirectory(root);
        try
        {
            var path=Path.Combine(root,"game.sqlite3");
            using(var c=new SqliteConnection("Data Source="+path)){c.Open();using var cmd=c.CreateCommand();cmd.CommandText="CREATE TABLE npc_spawner_npcs(npc_spawner_id INTEGER,member_id INTEGER,member_type TEXT); INSERT INTO npc_spawner_npcs VALUES(541,99,'Npc'),(542,541,'NpcSpawner'),(541,542,'NpcSpawner'); CREATE TABLE npc_group_members(npc_group_id INTEGER,npc_id INTEGER); INSERT INTO npc_group_members VALUES(20,102); INSERT INTO npc_spawner_npcs VALUES(542,20,'NpcGroup'); CREATE TABLE zones(id INTEGER,zone_key INTEGER,name TEXT,display_text TEXT); INSERT INTO zones VALUES(999,129,'internal','Forest'); CREATE TABLE equip_pack_cloths(id INTEGER PRIMARY KEY,name TEXT NOT NULL,shirt_id INTEGER NOT NULL DEFAULT 0);";cmd.ExecuteNonQuery();}
            var zone=Path.Combine(root,"worlds/main_world/level_design/zone/129/zone_server");Directory.CreateDirectory(zone);File.WriteAllText(Path.Combine(zone,"npc_spawners.g"),"spawner\n spawnerId 484\n spawnerType 542\n");
            var cinema=Path.Combine(root,"worlds/main_world/cinemas");Directory.CreateDirectory(cinema);File.WriteAllText(Path.Combine(cinema,"scene.xml"),"<Objects><Entity Pos='1,2,3'><Properties npctype_NpcType='101'/></Entity><Entity EntityId='999'/></Objects>");
            var duplicate=Path.Combine(root,"worlds/main_world/level_design/zone/129/editor");Directory.CreateDirectory(duplicate);File.Copy(Path.Combine(zone,"npc_spawners.g"),Path.Combine(duplicate,"npc_spawners.g"));
            foreach(var folder in new[]{"worlds/main_world/level_design/break_zone/129/editor","worlds/main_world/loose"}){var ignored=Path.Combine(root,folder);Directory.CreateDirectory(ignored);File.WriteAllText(Path.Combine(ignored,"npc_spawners.g"),"spawner\n spawnerId 999\n spawnerType 541\n");}
            var otherWorld=Path.Combine(root,"worlds/second_world/level_design/zone/129/zone_server");Directory.CreateDirectory(otherWorld);File.Copy(Path.Combine(zone,"npc_spawners.g"),Path.Combine(otherWorld,"npc_spawners.g"));
            using var db=new GameDatabase(path);db.Open();var service=new NpcSpawnersService(db,root);var rows=service.Read();
            Assert.Equal(5,rows.Count);Assert.DoesNotContain(rows,r=>r.Source.Contains("break_zone")||r.Source.Contains("loose"));Assert.Contains(rows,r=>r.Source.Contains("second_world"));Assert.Contains(rows,r=>r.NpcId==102&&r.Zone=="Forest [129]");Assert.Contains(rows,r=>r.NpcId==99&&r.Zone=="Forest [129]"&&r.PlacementId==484);Assert.Contains(rows,r=>r.NpcId==101&&r.Zone=="Cinema");Assert.Empty(service.Warnings);
            var usage=NpcSpawnersService.Summarize([new(99,"NPC",1,10,"nuian_male","nu_m.cdf",0),new(99,"NPC",1,10,"nuian_male","nu_m.cdf",0)],rows);
            Assert.Equal("2",Assert.Single(usage).Count);
            var outfits=new NpcOutfitService(db);Assert.Equal(1,outfits.CreatePack());Assert.Equal(2,outfits.CreatePack());
            using var check=db.OpenConnection();using var command=check.CreateCommand();command.CommandText="SELECT shirt_id FROM equip_pack_cloths WHERE id=1";Assert.Equal(0L,command.ExecuteScalar());
        }
        finally{SqliteConnection.ClearAllPools();Directory.Delete(root,true);}
    }
}
