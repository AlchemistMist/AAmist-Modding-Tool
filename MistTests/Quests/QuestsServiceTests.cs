// Author: AAmistAI
using System.Globalization;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Quests.Services;
using MistTests.Helpers;

namespace MistTests.Quests;

[Collection(WpfApplicationTests.Name)]
public sealed class QuestsServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistQuests_" + Guid.NewGuid());
    private readonly GameDatabase _db;
    private readonly QuestsService _service;
    public QuestsServiceTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "quests.sqlite3");
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open(); using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE quest_contexts (id INTEGER PRIMARY KEY,name TEXT,category_id INTEGER,detail_id INTEGER,level INTEGER);
                CREATE TABLE quest_categories (id INTEGER PRIMARY KEY,name TEXT);
                CREATE TABLE localized_texts (id INTEGER PRIMARY KEY,tbl_name TEXT,tbl_column_name TEXT,idx INTEGER,en_us TEXT);
                CREATE TABLE quest_components (id INTEGER PRIMARY KEY,quest_context_id INTEGER,component_kind_id INTEGER);
                CREATE TABLE quest_acts (id INTEGER PRIMARY KEY,quest_component_id INTEGER,act_detail_id INTEGER,act_detail_type TEXT,enable TEXT);
                CREATE TABLE quest_act_obj_item_gathers (id INTEGER PRIMARY KEY,item_id INTEGER,count INTEGER);
                CREATE TABLE quest_context_texts (id INTEGER PRIMARY KEY,quest_context_id INTEGER,text TEXT);
                INSERT INTO quest_contexts VALUES (1,'Raw quest',2,7,10),(2,'100%_quest',3,15,10),(3,'Odd kind',999,99,0);
                INSERT INTO quest_categories VALUES (2,'Raw category'),(3,'Other category');
                INSERT INTO localized_texts VALUES (1,'quest_contexts','name',1,'English quest'),
                    (2,'quest_categories','name',2,'English category'),(3,'quest_context_texts','text',70,'English story');
                INSERT INTO quest_components VALUES (10,1,4),(11,2,8);
                INSERT INTO quest_acts VALUES (20,10,30,'QuestActObjItemGather','f');
                INSERT INTO quest_act_obj_item_gathers VALUES (30,500,5);
                INSERT INTO quest_context_texts VALUES (70,1,'Raw story');
                WITH RECURSIVE n(id) AS (SELECT 1000 UNION ALL SELECT id+1 FROM n WHERE id<2004)
                    INSERT INTO quest_contexts SELECT id,'Quest ' || id,2,7,10 FROM n;
                """;
            cmd.ExecuteNonQuery();
        }
        _db = new(path); _db.Open(); _service = new(_db);
    }
    [Fact]
    public void Diagnostics_DistinguishDisabledActsFromMissingEnabledDefinitions()
    {
        var row = Assert.Single(_service.Search("English quest").Rows);
        Assert.Equal("Disabled", row.DiagnosticState);
        Assert.Contains("Act #20", row.DiagnosticText);
        using var c = new SqliteConnection($"Data Source={Path.Combine(_folder, "quests.sqlite3")};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE quest_acts SET enable='t'; DELETE FROM quest_act_obj_item_gathers;";
        cmd.ExecuteNonQuery();
        row = Assert.Single(_service.Search("English quest").Rows);
        Assert.Equal("Broken", row.DiagnosticState);
        Assert.Contains("missing quest_act_obj_item_gathers definition #30", row.DiagnosticText);
        Assert.Contains(_service.Diagnose(_service.Load(1)), d => d.Severity == "Broken");
    }
    [Fact]
    public void Diagnostics_MissingStagesAreChecks_NotProofOfBreakage()
    {
        var checks = _service.Diagnose(_service.Load(1));
        Assert.Contains(checks, d => d.Severity == "Check" && d.Message.Contains("Start"));
        Assert.DoesNotContain(checks, d => d.Severity == "Broken");
        Assert.Equal("Broken", Assert.Single(_service.Search("Odd kind").Rows).DiagnosticState);
    }
    [Fact]
    public void Search_CombinesFiltersAndLocalizedNames_AndTreatsWildcardsLiterally()
    {
        _service.Filter = new(2,7);
        Assert.Equal(1006,_service.Search("").Total);
        Assert.Equal(1,Assert.Single(_service.Search("English quest").Rows).Id);
        _service.Filter = new(2,15); Assert.Empty(_service.Search("").Rows);
        _service.Filter = new(); Assert.Equal(2,Assert.Single(_service.Search("%_").Rows).Id);
        Assert.Empty(_service.Search("' OR 1=1 --").Rows);
        Assert.Equal(3,Assert.Single(_service.Search("3").Rows, r => r.Id == 3).Id);
    }
    [Fact]
    public void FilteredScrollPages_HaveNoMissingOrDuplicateRows()
    {
        _service.Filter = new(2,7);
        var first = _service.Search(""); var second = _service.Search("",first.Rows[^1].Id,false);
        var third = _service.Search("",second.Rows[^1].Id,false);
        Assert.Equal(500, first.Rows.Count); Assert.Equal(500, second.Rows.Count); Assert.Equal(6,third.Rows.Count);
        Assert.Equal(1006,first.Rows.Concat(second.Rows).Concat(third.Rows).Select(r => r.Id).Distinct().Count());
        Assert.Equal(-1,second.Total);
    }
    [Fact]
    public void OptionsAndDetails_ShowUnknownKindsAndDisabledActPayloads()
    {
        var options = _service.GetFilterOptions();
        Assert.Contains(options.Categories,c => c.Id == 2 && c.Label.Contains("English category"));
        Assert.Contains(options.Categories,c => c.Id == 999);
        Assert.Contains(options.Kinds,k => k.Id == 99 && k.Label.Contains("Unknown kind"));
        Assert.Contains(options.Kinds,k => k.Id == 15 && k.Label.Contains("Weekly"));
        var detail = _service.Load(1);
        Assert.Equal("English quest",detail.Name);
        Assert.Contains(detail.Records,r => r.Table == "quest_act_obj_item_gathers" && r.Id == 30);
        Assert.Contains(detail.Records,r => r.Table == "localized_texts" && r.Id == 3);
        Assert.Equal("f",detail.Records.Single(r => r.Table == "quest_acts").Values["enable"]);
        Assert.DoesNotContain(detail.Records,r => r.Table == "quest_components" && r.Id == 11);
    }
    private void AddInfoFixture()
    {
        using var c = CompactFixture.OpenSeedConnection(_db); using var cmd = c.CreateCommand();
        cmd.CommandText = """
            ALTER TABLE quest_contexts ADD COLUMN degree INTEGER DEFAULT 3;
            ALTER TABLE quest_components ADD COLUMN npc_id INTEGER DEFAULT 0;
            ALTER TABLE quest_components ADD COLUMN skill_id INTEGER DEFAULT 0;
            ALTER TABLE quest_components ADD COLUMN or_unit_reqs boolean DEFAULT 'f';
            CREATE TABLE unit_reqs (id INTEGER PRIMARY KEY,owner_id INTEGER,owner_type TEXT,kind_id INTEGER,value1 INTEGER,value2 INTEGER,enable boolean);
            CREATE TABLE quest_supplies (id INTEGER PRIMARY KEY,level INTEGER,exp INTEGER,copper INTEGER);
            CREATE TABLE items (id INTEGER PRIMARY KEY,name TEXT,icon_id INTEGER);
            CREATE TABLE skills (id INTEGER PRIMARY KEY,name TEXT,icon_id INTEGER);
            CREATE TABLE npcs (id INTEGER PRIMARY KEY,name TEXT);
            CREATE TABLE doodad_almighties (id INTEGER PRIMARY KEY,name TEXT);
            CREATE TABLE icons (id INTEGER PRIMARY KEY,filename TEXT);
            CREATE TABLE quest_act_con_accept_doodads (id INTEGER PRIMARY KEY,doodad_id INTEGER);
            CREATE TABLE quest_act_supply_items (id INTEGER PRIMARY KEY,item_id INTEGER,count INTEGER);
            CREATE TABLE quest_act_supply_selective_items (id INTEGER PRIMARY KEY,item_id INTEGER,count INTEGER);
            CREATE TABLE quest_act_supply_exps (id INTEGER PRIMARY KEY,exp INTEGER);
            CREATE TABLE quest_act_supply_coppers (id INTEGER PRIMARY KEY,amount INTEGER);
            CREATE TABLE quest_component_texts (id INTEGER PRIMARY KEY,quest_component_id INTEGER,quest_component_text_kind_id INTEGER,text TEXT,enable boolean);
            INSERT INTO quest_supplies VALUES (1,10,1000,200);
            INSERT INTO items VALUES (500,'Raw item',5);
            INSERT INTO skills VALUES (600,'Skill name',6);
            INSERT INTO npcs VALUES (700,'NPC name');
            INSERT INTO doodad_almighties VALUES (800,'Doodad name');
            INSERT INTO icons VALUES (5,'item.dds'),(6,'skill.dds');
            INSERT INTO localized_texts VALUES (4,'items','name',500,'English item');
            INSERT INTO localized_texts VALUES (5,'quest_component_texts','text',90,'English objective text');
            INSERT INTO quest_component_texts VALUES (90,10,4,'Raw objective text','t');
            INSERT INTO unit_reqs VALUES (1,10,'QuestComponent',31,2,0,'t'),
                (2,10,'QuestComponent',36,3,0,'f'),(3,10,'OtherOwner',31,3,0,'t');
            UPDATE quest_components SET npc_id=700,skill_id=600 WHERE id=10;
            INSERT INTO quest_components(id,quest_context_id,component_kind_id) VALUES (12,1,2),(13,1,8);
            INSERT INTO quest_acts VALUES (21,12,31,'QuestActConAcceptDoodad','t'),
                (22,13,32,'QuestActSupplyItem','t'),(23,13,33,'QuestActSupplySelectiveItem','t'),
                (24,13,34,'QuestActSupplyExp','t'),(25,13,35,'QuestActSupplyCopper','f'),
                (26,13,999,'UnknownAct','t');
            INSERT INTO quest_act_con_accept_doodads VALUES (31,800);
            INSERT INTO quest_act_supply_items VALUES (32,500,2);
            INSERT INTO quest_act_supply_selective_items VALUES (33,999,1);
            INSERT INTO quest_act_supply_exps VALUES (34,0);
            INSERT INTO quest_act_supply_coppers VALUES (35,999);
            """;
        cmd.ExecuteNonQuery();
    }
    [Fact]
    public void Info_GroupsOrderedActs_ResolvesNamesIconsAndQuestRequirements()
    {
        AddInfoFixture();
        var info = _service.GetInfo(_service.Load(1));
        Assert.Equal(new[] { "Start", "Progress", "Reward" }, info.Steps.Select(s => s.Name));
        Assert.Contains(info.Steps[0].Acts[0].Fields, f => f.Value == "Doodad name (#800)");
        Assert.Contains(info.Steps[1].Fields, f => f.Value == "NPC name (#700)");
        Assert.Contains(info.Steps[1].Fields, f => f.Value == "Skill name (#600)" && f.Icon == "skill.dds");
        Assert.False(info.Steps[1].Acts[0].Enabled);
        Assert.Contains(info.Steps[1].Acts[0].Fields, f => f.Value == "English item (#500)" && f.Icon == "item.dds");
        Assert.Equal(2, info.RequiredQuests.Count);
        Assert.All(info.RequiredQuests, f => Assert.Contains("all requirements", f.Label));
        Assert.Contains(info.RequiredQuests, f => f.Label.Contains("Completed") && f.Value.Contains("100%_quest"));
        Assert.Contains(info.RequiredQuests, f => f.Label.Contains("Not completed") && f.Label.Contains("disabled"));
        Assert.Contains(info.Texts, text => text.Contains("English story"));
        Assert.Contains(info.Steps[1].Texts, text => text == "Summary: English objective text");
        Assert.Equal(new long[] {22,23,24,25,26}, info.Steps[2].Acts.Select(a => a.Id));
        Assert.Contains(info.Steps[2].Acts[1].Fields, f => f.Value == "Missing definition (#999)");
        Assert.Contains(info.Steps[2].Acts[4].Fields, f => f.Value.Contains("Unavailable UnknownAct"));
        Assert.Contains(info.Rewards, f => f.Label.Contains("Selective") && f.Value.Contains("#999"));
    }
    [Theory]
    [InlineData("fr", "Départ", "ID d’objet")]
    [InlineData("de", "Start", "Gegenstands-ID")]
    public void LocalisedQuestInfoKeepsRewardFieldIdentityAndGameText(string culture, string stageLabel, string itemFieldLabel)
    {
        AddInfoFixture();
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var info = _service.GetInfo(_service.Load(1));
            Assert.Equal(stageLabel, info.Steps[0].Name);
            Assert.Equal(itemFieldLabel, QuestsService.InfoLabel("item_id"));
            var reward = Assert.Single(info.Rewards, f => f.FieldKey == "item_id" && f.Entity?.Reference.Id == 500);
            Assert.Equal("English item (#500) × 2", reward.Value);
            Assert.Contains(info.Texts, text => text.Contains("English story"));
        }
        finally { CultureInfo.CurrentUICulture = originalCulture; }
    }

    [Theory]
    [InlineData(0,100)]
    [InlineData(2,150)]
    [InlineData(3,200)]
    [InlineData(4,250)]
    [InlineData(5,300)]
    public void Info_ZeroExplicitXpReplacesDefault_DisabledCopperDoesNot(long degree, int copper)
    {
        AddInfoFixture();
        using (var c = _db.OpenConnection(false))
        {
            using var cmd = c.CreateCommand(); cmd.CommandText = "UPDATE quest_contexts SET degree=$degree WHERE id=1";
            cmd.Parameters.AddWithValue("$degree",degree); cmd.ExecuteNonQuery();
        }
        var info = _service.GetInfo(_service.Load(1));
        Assert.Contains(info.Rewards, f => f.Label == "Default XP" && f.Value.StartsWith("Replaced"));
        Assert.Contains(info.Rewards, f => f.Label == "Default Copper" && f.Value.StartsWith(copper.ToString()));
        Assert.Contains(info.Rewards, f => f.Label.Contains("Supply Exp - XP") && f.Value == "0");
        Assert.Contains(info.Rewards, f => f.Label.Contains("disabled") && f.Value == "999");
    }
    [Fact]
    public void Info_MissingSupplyDefinitionDoesNotInventXp()
    {
        var info = _service.GetInfo(_service.Load(1));
        Assert.Contains(info.Rewards, f => f.Label == "Default XP" && f.Value.Contains("Unavailable"));
        Assert.Empty(info.RequiredQuests);
    }
    [Fact]
    public void Info_MissingExplicitXpPayloadKeepsDefaultReward()
    {
        AddInfoFixture();
        using (var c = _db.OpenConnection(false))
        {
            using var cmd = c.CreateCommand(); cmd.CommandText = "UPDATE quest_acts SET act_detail_id=999 WHERE id=24"; cmd.ExecuteNonQuery();
        }
        var info = _service.GetInfo(_service.Load(1));
        Assert.Contains(info.Rewards, f => f.Label == "Default XP" && f.Value.StartsWith("1,000"));
        Assert.Contains(info.Steps[2].Acts.Single(a => a.Id == 24).Fields, f => f.Value.Contains("Unavailable"));
    }
    [Fact]
    public void SharedInformation_UsesExplicitEnumMappings_ResolvesFactionRequirementAndClickableText()
    {
        AddInfoFixture();
        using (var c = CompactFixture.OpenSeedConnection(_db))
        {
            using var cmd = c.CreateCommand(); cmd.CommandText = """
                CREATE TABLE enum_unit_req_kinds (id INTEGER PRIMARY KEY,name TEXT);
                INSERT INTO enum_unit_req_kinds VALUES (42,'mother_faction');
                CREATE TABLE system_factions (id INTEGER PRIMARY KEY,name TEXT);
                INSERT INTO system_factions VALUES (148,'Nuia Alliance');
                INSERT INTO unit_reqs VALUES (4,10,'QuestComponent',42,148,0,'t');
                UPDATE localized_texts SET en_us='|nn;Talk to @NPC_NAME(700).|r' WHERE id=5;
                """; cmd.ExecuteNonQuery();
        }
        var detail = _service.Load(1); var info = _service.GetInfo(detail);
        var faction = Assert.Single(info.Steps[1].Requirements, f => f.Label == "Mother faction");
        Assert.Equal("Nuia Alliance (#148)", faction.Value);
        Assert.Equal("system_factions", faction.Entity!.Reference.Table);
        Assert.Contains("kind_id: 42", faction.Help);
        Assert.Contains(info.Steps[1].Texts, t => t == "Summary: Talk to NPC name.");
        Assert.Contains(info.Steps[1].FormattedTexts![0].Parts, p => p.Entity?.Reference.Id == 700);
        var fields = _service.GetFieldPresentations(detail);
        Assert.Equal("Mother faction", Assert.Single(fields["unit_reqs.kind_id"].Options).Name);
        Assert.False(fields.ContainsKey("quest_contexts.id"));
        using var reader = new MistCore.Db.Game.Editing.GameInformationReader(_db);
        Assert.Equal("Unknown value 999", reader.EnumName("enum_unit_req_kinds",999));
        Assert.False(reader.Resolve(new("npcs",999)).Exists);
        Assert.Throws<ArgumentException>(() => reader.EnumOptions("items;DROP TABLE items"));
    }
    [Fact]
    public void EnumDraft_SavesTheNumericIdAndKeepsTheLabelOutOfTheDatabase()
    {
        var detail = _service.Load(1);
        var root = detail.Records.Single(r => r.Table == "quest_contexts");
        var presentation = _service.GetFieldPresentations(detail)["quest_contexts.detail_id"];
        var field = new MistApp.Shell.EntityEditorView.FieldEditor(root.Columns.Single(c => c.Name == "detail_id"), root.Values["detail_id"], false, presentation);
        field.SetEditing(true); field.EnumChoice = field.EnumOptions.Single(o => o.Id == 15);
        var edited = detail.Records.Select(r => r == root ? r with { Values = new(r.Values) { ["detail_id"] = field.Capture() } } : r).ToList();
        var saved = _service.Apply(detail, edited);
        Assert.Equal(15L, saved.Records.Single(r => r.Table == "quest_contexts").Values["detail_id"]);
        Assert.Equal("Weekly", _service.GetFieldPresentations(saved)["quest_contexts.detail_id"].Options.Single(o => o.Id == 15).Name);
    }
    [Fact]
    public void Diagnostics_CleanQuestIsSilent_AndMissingNpcIsReported()
    {
        using var c = new SqliteConnection($"Data Source={Path.Combine(_folder, "quests.sqlite3")};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE npcs (id INTEGER PRIMARY KEY);
            CREATE TABLE quest_act_con_accept_npcs (id INTEGER PRIMARY KEY,npc_id INTEGER,use_alias TEXT);
            INSERT INTO quest_components VALUES (12,2,2);
            INSERT INTO quest_acts VALUES (21,12,31,'QuestActConAcceptNpc','t');
            INSERT INTO quest_act_con_accept_npcs VALUES (31,999,'f');
            """;
        cmd.ExecuteNonQuery();
        var row = Assert.Single(_service.Search("100%_quest").Rows);
        Assert.Equal("Broken", row.DiagnosticState);
        Assert.Contains("missing npcs #999", row.DiagnosticText);
        cmd.CommandText = "INSERT INTO npcs VALUES (999)"; cmd.ExecuteNonQuery();
        row = Assert.Single(_service.Search("100%_quest").Rows);
        Assert.Equal("", row.DiagnosticState);
        Assert.Equal("", row.DiagnosticText);
        Assert.Empty(_service.GetInfo(_service.Load(2)).Diagnostics!);
    }

    [Fact]
    public void SearchCells_KeepIssueColoursWhenSelected_AndResetForCleanRows()
    {
        Exception? failure = null;
        WpfTestHost.Run(() =>
        {
            try
            {
                var app = System.Windows.Application.Current;
                var host = new System.Windows.Controls.UserControl();
                var editor = new MistApp.Shell.EntityEditorView(_service);
                host.Content = editor;
                var grid = (System.Windows.Controls.DataGrid)editor.FindName("Results");
                grid.ItemsSource = new[] {
                    new MistApp.Shell.EntityEditorView.SearchResult(1, "Broken", null, "Broken"),
                    new MistApp.Shell.EntityEditorView.SearchResult(2, "Disabled", null, "Disabled"),
                    new MistApp.Shell.EntityEditorView.SearchResult(3, "Clean", null) };
                host.Measure(new System.Windows.Size(1200, 800)); host.Arrange(new System.Windows.Rect(0,0,1200,800)); host.UpdateLayout();
                IEnumerable<System.Windows.DependencyObject> Children(System.Windows.DependencyObject parent)
                {
                    for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
                    {
                        var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                        yield return child;
                        foreach (var descendant in Children(child)) yield return descendant;
                    }
                }
                grid.SelectionUnit = System.Windows.Controls.DataGridSelectionUnit.Cell;
                foreach (var cell in Children(grid).OfType<System.Windows.Controls.DataGridCell>())
                {
                    var row = (MistApp.Shell.EntityEditorView.SearchResult)cell.DataContext;
                    if (row.DiagnosticState == "") continue;
                    var expected = app.FindResource(row.DiagnosticState == "Broken" ? "Theme.Error" : "Theme.QuestDisabled");
                    Assert.Same(expected, cell.Foreground);
                    cell.IsSelected = true;
                    Assert.Same(expected, cell.Foreground);
                    cell.DataContext = new MistApp.Shell.EntityEditorView.SearchResult(3, "Clean", null);
                    Assert.NotSame(expected, cell.Foreground);
                }
                Assert.NotEmpty(Children(grid).OfType<System.Windows.Controls.DataGridCell>());
            }
            catch (Exception ex) { failure = ex; }
        }, 45);
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    public void Dispose() { _db.Dispose(); Directory.Delete(_folder,true); }
}
