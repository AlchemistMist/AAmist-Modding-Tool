// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Quests.Services;

using MistTests.Helpers;

namespace MistTests.Quests;

public sealed class QuestWorkspaceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistQuestGraph_" + Guid.NewGuid());
    private readonly GameDatabase _db;
    private readonly QuestsService _service;
    internal QuestsService Service => _service;
    public QuestWorkspaceTests()
    {
        Directory.CreateDirectory(_folder);
        _db = new(Path.Combine(_folder, "quest.sqlite3"));
        using (var c = new SqliteConnection($"Data Source={_db.FilePath};Pooling=False"))
        {
            c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = """
                CREATE TABLE quest_contexts(id INTEGER PRIMARY KEY,name TEXT,level INTEGER,degree INTEGER,detail_id INTEGER,category_id INTEGER,selective BOOLEAN DEFAULT 'f',score INTEGER DEFAULT 0,let_it_done BOOLEAN DEFAULT 'f');
                CREATE TABLE quest_components(id INTEGER PRIMARY KEY,quest_context_id INTEGER,component_kind_id INTEGER,or_unit_reqs BOOLEAN DEFAULT 'f',next_component INTEGER DEFAULT 0,cinema_id INTEGER DEFAULT 0);
                CREATE TABLE quest_acts(id INTEGER PRIMARY KEY,quest_component_id INTEGER,act_detail_type TEXT,act_detail_id INTEGER,enable BOOLEAN DEFAULT 't');
                CREATE TABLE unit_reqs(id INTEGER PRIMARY KEY,owner_id INTEGER,owner_type TEXT,kind_id INTEGER,value1 INTEGER,value2 INTEGER,value3 INTEGER,enable BOOLEAN DEFAULT 't',display_msg BOOLEAN DEFAULT 't');
                CREATE TABLE quest_act_obj_monster_hunts(id INTEGER PRIMARY KEY,npc_id INTEGER,count INTEGER);
                CREATE TABLE quest_act_obj_talks(id INTEGER PRIMARY KEY,npc_id INTEGER);
                CREATE TABLE quest_act_con_report_npcs(id INTEGER PRIMARY KEY,npc_id INTEGER);
                CREATE TABLE quest_act_con_accept_components(id INTEGER PRIMARY KEY,quest_context_id INTEGER);
                CREATE TABLE quest_act_supply_exps(id INTEGER PRIMARY KEY,exp INTEGER);
                CREATE TABLE quest_act_supply_coppers(id INTEGER PRIMARY KEY,amount INTEGER);
                CREATE TABLE quest_act_check_timers(id INTEGER PRIMARY KEY,limit_time INTEGER);
                CREATE TABLE quest_context_texts(id INTEGER PRIMARY KEY,quest_context_id INTEGER,text TEXT);
                CREATE TABLE quest_component_texts(id INTEGER PRIMARY KEY,quest_component_id INTEGER,text TEXT,enable BOOLEAN);
                CREATE TABLE localized_texts(id INTEGER PRIMARY KEY,tbl_name TEXT,tbl_column_name TEXT,idx INTEGER,en_us TEXT);
                CREATE TABLE quest_supplies(id INTEGER PRIMARY KEY,level INTEGER,exp INTEGER,copper INTEGER);
                CREATE TABLE npcs(id INTEGER PRIMARY KEY,name TEXT);
                INSERT INTO npcs VALUES(5,'Wolf'),(6,'Reporter');
                INSERT INTO quest_contexts(id,name,level,degree,detail_id,category_id) VALUES(1,'Hunt',5,3,1,0),(2,'Report only',5,3,1,0),(3,'Disabled or missing talk',5,3,1,0);
                INSERT INTO quest_components(id,quest_context_id,component_kind_id) VALUES(10,1,2),(11,1,4),(12,1,6),(13,1,8),(20,2,2),(21,2,8),(30,3,2),(31,3,4);
                INSERT INTO quest_acts VALUES(100,11,'QuestActObjMonsterHunt',1000,'t'),(101,12,'QuestActConReportNpc',1001,'t'),(102,13,'QuestActSupplyExp',1002,'t'),
                  (103,31,'QuestActObjTalk',1003,'f'),(104,31,'QuestActObjTalk',9999,'t'),(105,10,'QuestActCheckTimer',1004,'t');
                INSERT INTO quest_act_obj_monster_hunts VALUES(1000,5,2);
                INSERT INTO quest_act_con_report_npcs VALUES(1001,6);
                INSERT INTO quest_act_supply_exps VALUES(1002,0);
                INSERT INTO quest_act_obj_talks VALUES(1003,5);
                INSERT INTO quest_act_check_timers VALUES(1004,300000);
                INSERT INTO quest_component_texts VALUES(50,11,'Raw objective text','t');
                INSERT INTO localized_texts VALUES(60,'quest_component_texts','text',50,'English objective');
                INSERT INTO quest_supplies VALUES(1,5,100,200);
                WITH RECURSIVE n(id) AS(SELECT 100 UNION ALL SELECT id+1 FROM n WHERE id<699)
                  INSERT INTO quest_contexts(id,name,level,degree,detail_id,category_id) SELECT id,'Standalone '||id,5,3,1,0 FROM n;
                """; cmd.ExecuteNonQuery();
        }
        _db.Open(); _service = new(_db);
    }
    private void Sql(string sql) { using var c = CompactFixture.OpenSeedConnection(_db); using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
    private object Scalar(string sql) { using var c = _db.OpenConnection(); using var cmd = c.CreateCommand(); cmd.CommandText = sql; return cmd.ExecuteScalar()!; }
    private QuestWorkspace Open(params long[] ids) { var w = new QuestWorkspace(); foreach (var id in ids) _service.IncludeChain(w, id); return w; }
    private void Set(QuestDraft d, string table, string col, string value)
    { var row = d.Records.First(r => r.Table == table); _service.SetField(d, row, row.Columns.Single(c => c.Name == col), value); }
    [Fact]
    public void NonBaseQuestCreationUsesDraftTextAndLeavesExistingQuestsLocked()
    {
        Sql("ALTER TABLE localized_texts ADD COLUMN fr TEXT DEFAULT ''");
        _db.Text.SaveTranslation("quest_contexts", 1, "name", "en_us", "Hunt");
        using var french = new GameDatabase(_db.FilePath, "fr");
        french.Open();
        var service = new QuestsService(french);
        var workspace = new QuestWorkspace();
        var draft = service.NewQuest(workspace);
        var root = draft.Records.Single(row => row.Table == "quest_contexts");
        service.SetField(draft, root, root.Columns.Single(column => column.Name == "name"), "Nouvelle quete");
        service.ApplyWorkspace(workspace);

        var detail = service.Load(draft.Id);
        Assert.Equal("FR: Nouvelle quete", detail.Records.Single(row => row.Table == "quest_contexts").Values["name"]);
        var translation = Assert.Single(new MistModules.Localisation.TranslationService(french)
            .Load("quest_contexts", draft.Id, "fr"), row => row.Field == "name");
        Assert.Equal("Nouvelle quete", translation.Text);
        Assert.Empty(translation.BaseText);
        Assert.Equal("fr", translation.DraftLanguage);

        var oldDraft = service.Draft(workspace, 1);
        var oldRoot = oldDraft.Records.Single(row => row.Table == "quest_contexts");
        Assert.True(service.IsDraftFieldReadOnly(oldDraft, oldRoot, oldRoot.Columns.Single(column => column.Name == "name")));
    }

    [Fact]
    public void Tags_IgnoreDisabledMissingAndReportActs_AndFilterBefore500RowPaging()
    {
        var tags = _service.GetTagIndex(); Assert.Equal(["kill", "timed"], tags[1]); Assert.Contains("unclassified", tags[2]); Assert.DoesNotContain("talk", tags[3]);
        _service.Filter = new(Tags: ["kill", "timed"]); Assert.Equal(1, Assert.Single(_service.Search("").Rows).Id);
        _service.Filter = new(Tags: ["unclassified"]);
        var first = _service.Search(""); Assert.Equal(602, first.Total); Assert.Equal(500, first.Rows.Count);
        var next = _service.Search("", first.Rows[^1].Id, false); Assert.Equal(102, next.Rows.Count); Assert.Empty(first.Rows.Select(r => r.Id).Intersect(next.Rows.Select(r => r.Id)));
    }
    [Fact]
    public void DisconnectSerializeReloadReconnect_KeepsMembershipAndPositions()
    {
        var w = Open(1, 2); w.Quests[0] = w.Quests[0] with { X = -91, Y = 240 };
        _service.Connect(w, 1, 2); _service.Disconnect(w, Assert.Single(w.Links));
        w = QuestWorkspace.Deserialize(w.Serialize()); _service.IncludeChain(w, 2);
        Assert.Equal(2, w.Quests.Count); Assert.Equal(-91, w.Quests[0].X); Assert.Empty(w.Links);
        _service.Connect(w, 1, 2); _service.ApplyWorkspace(w);
        Assert.Equal(1L, Scalar("SELECT value1 FROM unit_reqs")); Assert.Equal(2, w.Quests.Count);
    }
    [Fact]
    public void ExistingDisconnectedDatabaseLink_IsNotReimportedByIncludingItsChain()
    {
        Sql("INSERT INTO unit_reqs VALUES(1,20,'QuestComponent',31,1,0,0,'t','t')");
        var w = Open(1); Assert.Equal(2, w.Quests.Count); _service.Disconnect(w, Assert.Single(w.Links));
        _service.IncludeChain(w, 2); Assert.Empty(w.Links); Assert.Equal(2, w.Quests.Count);
        _service.ApplyWorkspace(w); Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM unit_reqs"));
    }
    [Fact]
    public void StaleWorkspace_RejectsAllChangesAndKeepsDrafts()
    {
        var w = Open(1, 2); Set(_service.Draft(w, 1), "quest_contexts", "name", "Edited"); Set(_service.Draft(w, 2), "quest_contexts", "level", "6");
        Sql("UPDATE quest_contexts SET level=10 WHERE id=2");
        Assert.Throws<InvalidOperationException>(() => _service.ApplyWorkspace(w)); Assert.Equal("Hunt", Scalar("SELECT name FROM quest_contexts WHERE id=1")); Assert.True(w.Dirty);
    }
    [Fact]
    public void DraftRoundTrip_RetainsNullAndIntegerTypes_AndCanApply()
    {
        var w = Open(1); Set(_service.Draft(w, 1), "quest_contexts", "name", "Restored edit"); w = QuestWorkspace.Deserialize(w.Serialize());
        Assert.IsType<long>(w.Drafts[0].Records[0].Values["id"]); _service.ApplyWorkspace(w);
        Assert.Equal("Restored edit", Scalar("SELECT name FROM quest_contexts WHERE id=1")); Assert.False(w.Dirty);
    }
    [Fact]
    public void DetachedClone_RemapsOwnedRecordsAndLocalization_LeavesOriginalAndSharedTargets()
    {
        Sql("INSERT INTO unit_reqs VALUES(1,10,'QuestComponent',31,2,0,0,'t','t'); INSERT INTO quest_act_con_accept_components VALUES(1005,2); INSERT INTO quest_acts VALUES(106,13,'QuestActConAcceptComponent',1005,'t')");
        var w = Open(1); var d = _service.CloneQuest(w, 1);
        Assert.DoesNotContain(d.Records, r => r.Table == "unit_reqs");
        Assert.DoesNotContain(d.Records, r => r.Table == "quest_acts" && EntityValue.Format(r.Values["act_detail_type"]) == "QuestActConAcceptComponent");
        var text = Assert.Single(d.Records, r => r.Table == "quest_component_texts");
        var loc = Assert.Single(d.Records, r => r.Table == "localized_texts"); Assert.Equal(text.Id, EntityValue.Number(loc, "idx"));
        _service.ApplyWorkspace(w);
        Assert.Equal(2L, Scalar("SELECT COUNT(*) FROM quest_component_texts")); Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM unit_reqs"));
        Assert.Equal(5L, Scalar("SELECT npc_id FROM quest_act_obj_monster_hunts ORDER BY id DESC LIMIT 1"));
        Assert.Equal("Hunt", Scalar("SELECT name FROM quest_contexts WHERE id=1"));
    }
    [Fact]
    public void SharedPayload_RequiresLocalCopy_AndCannotChangeOtherQuest()
    {
        Sql("INSERT INTO quest_components(id,quest_context_id,component_kind_id) VALUES(22,2,4); INSERT INTO quest_acts VALUES(106,22,'QuestActObjMonsterHunt',1000,'t')");
        var w = Open(1); var d = _service.Draft(w, 1);
        Assert.Throws<ArgumentException>(() => Set(d, "quest_act_obj_monster_hunts", "count", "3"));
        _service.MakeActLocal(w, d, d.Records.Single(r => r.Table == "quest_acts" && r.Id == 100));
        var local = d.Records.Single(r => r.Table == "quest_act_obj_monster_hunts" && d.Added.Contains(r.Key));
        _service.SetField(d, local, local.Columns.Single(c => c.Name == "count"), "3"); _service.ApplyWorkspace(w);
        Assert.Equal(2L, Scalar("SELECT count FROM quest_act_obj_monster_hunts WHERE id=1000"));
        Assert.Equal(3L, Scalar("SELECT count FROM quest_act_obj_monster_hunts ORDER BY id DESC LIMIT 1"));
    }
    [Fact]
    public void AllocationCollision_RollsBackEarlierEditsAndRetainsDraft()
    {
        var w = Open(1); Set(_service.Draft(w, 1), "quest_contexts", "name", "Must rollback"); var added = _service.NewQuest(w);
        Sql($"INSERT INTO quest_contexts(id,name) VALUES({added.Id},'Concurrent new quest')");
        Assert.Throws<SqliteException>(() => _service.ApplyWorkspace(w)); Assert.Equal("Hunt", Scalar("SELECT name FROM quest_contexts WHERE id=1")); Assert.True(w.Dirty);
    }
    [Fact]
    public void CycleSelfAndMissingReferences_AreRejectedWithoutPartialDatabaseWrites()
    {
        var w = Open(1, 2); _service.Connect(w, 1, 2);
        Assert.Throws<ArgumentException>(() => _service.Connect(w, 2, 1)); Assert.Throws<ArgumentException>(() => _service.Connect(w, 1, 1));
        var d = _service.Draft(w, 2); Set(d, "unit_reqs", "value1", "999999");
        Assert.Throws<ArgumentException>(() => _service.ApplyWorkspace(w)); Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM unit_reqs"));
    }
    [Fact]
    public void RemovingNewAct_DoesNotInsertOrphanPayload_AndNewQuestPersists()
    {
        var w = Open(1); var d = _service.NewQuest(w); var component = d.Records.First(r => r.Table == "quest_components");
        var act = _service.AddAct(w, d, component.Id, "QuestActSupplyCopper"); _service.RemoveAct(d, act); _service.ApplyWorkspace(w);
        Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM quest_act_supply_coppers")); Assert.Equal(4L, Scalar($"SELECT COUNT(*) FROM quest_components WHERE quest_context_id={d.Id}"));
    }
    [Fact]
    public void CleanLoadedSourceDeletedElsewhere_CannotBecomeADanglingPrerequisite()
    {
        var w = Open(1, 2); _service.Draft(w, 1); _service.Connect(w, 1, 2);
        Sql("DELETE FROM quest_contexts WHERE id=1");
        Assert.Throws<ArgumentException>(() => _service.ApplyWorkspace(w)); Assert.Equal(0L, Scalar("SELECT COUNT(*) FROM unit_reqs"));
    }
    [Fact]
    public void RenamingQuest_UpdatesItsExistingEnglishName_AndGraphUsesLocalization()
    {
        Sql("INSERT INTO localized_texts VALUES(61,'quest_contexts','name',1,'English name')");
        Assert.Equal("English name", _service.ReadGraph().Quests.Single(q => q.Id == 1).Name);
        var w = Open(1); Set(_service.Draft(w, 1), "quest_contexts", "name", "Renamed quest"); _service.ApplyWorkspace(w);
        Assert.Equal("Renamed quest", Scalar("SELECT en_us FROM localized_texts WHERE id=61")); Assert.Single(_service.Search("Renamed quest").Rows);
    }
    [Fact]
    public void ConnectingToExplicitStartComponent_PreservesChosenConditionOwner()
    {
        Sql("INSERT INTO quest_components(id,quest_context_id,component_kind_id,or_unit_reqs) VALUES(23,2,2,'t')");
        var w = Open(1, 2); _service.Connect(w, 1, 2, 23); _service.ApplyWorkspace(w);
        Assert.Equal(23L, Scalar("SELECT owner_id FROM unit_reqs")); Assert.Equal("t", Scalar("SELECT or_unit_reqs FROM quest_components WHERE id=23"));
    }
    [Fact]
    public void Classifier_KeepsCameraReferencesSeparateAndDoesNotCallInventoryGathering()
    {
        var tags = QuestTagRules.Classify([new("QuestActObjItemGather", 4, true, true), new("QuestActConReportNpc", 6, true, true)], true);
        Assert.Equal(["cinema-reference", "collect"], tags); Assert.DoesNotContain("mixed", tags); Assert.DoesNotContain("gather", tags); Assert.DoesNotContain("talk", tags);
    }
    public void Dispose() { _db.Dispose(); SqliteConnection.ClearAllPools(); if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }
}
