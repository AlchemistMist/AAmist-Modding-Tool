// Author: AAmistAI
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Crafts.Services;
using MistTests.Items;
using MistTests.Helpers;

namespace MistTests.Crafts;

public sealed class CraftServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "MistCrafts_" + Guid.NewGuid());
    private readonly GameDatabase _database;
    private readonly CraftService _service;
    public CraftServiceTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "test.sqlite3");
        CreateDatabase(path);
        _database = new GameDatabase(path);
        _database.Open();
        _service = new(_database, new MistModules.Items.Services.ItemService(_database));
    }

    internal static void CreateDatabase(string path)
    {
        ItemServiceTests.CreateDatabase(path);
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE crafts (id INTEGER PRIMARY KEY, title TEXT NOT NULL, desc TEXT,
                cast_delay INTEGER DEFAULT 1000, skill_id INTEGER DEFAULT 0, enable boolean NOT NULL DEFAULT 't',
                cost INTEGER NOT NULL DEFAULT 0, craft_c_category_id INTEGER, craft_d_category_id INTEGER, actability_limit INTEGER DEFAULT 0);
            CREATE TABLE craft_materials (id INTEGER PRIMARY KEY, craft_id INTEGER NOT NULL REFERENCES crafts(id),
                item_id INTEGER NOT NULL REFERENCES items(id), amount INTEGER DEFAULT 100, main_grade boolean DEFAULT 'f',
                require_grade INTEGER NOT NULL DEFAULT -1, upper_grade boolean NOT NULL DEFAULT 'f');
            CREATE TABLE craft_products (id INTEGER PRIMARY KEY, craft_id INTEGER NOT NULL REFERENCES crafts(id),
                item_id INTEGER NOT NULL REFERENCES items(id), amount INTEGER DEFAULT 100, rate INTEGER DEFAULT 100,
                use_grade boolean DEFAULT 'f', item_grade_id INTEGER DEFAULT 0);
            INSERT INTO crafts (id,title,desc,enable) VALUES (10,'raw forge','raw description','t'),(20,'100%_potion',NULL,'f');
            UPDATE crafts SET actability_limit=10000 WHERE id=20;
            INSERT INTO icons VALUES (101,'potion.dds');
            UPDATE items SET icon_id=101 WHERE id=2;
            INSERT INTO craft_materials (id,craft_id,item_id,amount) VALUES (100,10,2,3),(101,10,2,4);
            INSERT INTO craft_products (id,craft_id,item_id,amount) VALUES (200,10,1,1),(201,20,2,2);
            INSERT INTO localized_texts (id,tbl_name,tbl_column_name,idx,en_us) VALUES (20,'crafts','title',10,'Forge Sword');
            CREATE TABLE craft_a_categories (id INTEGER PRIMARY KEY, name TEXT NOT NULL, ui_order INTEGER);
            CREATE TABLE craft_b_categories (id INTEGER PRIMARY KEY, name TEXT NOT NULL, ui_order INTEGER, craft_a_category_id INTEGER);
            CREATE TABLE craft_c_categories (id INTEGER PRIMARY KEY, name TEXT NOT NULL, ui_order INTEGER, craft_b_category_id INTEGER);
            CREATE TABLE craft_d_categories (id INTEGER PRIMARY KEY, name TEXT NOT NULL, ui_order INTEGER, craft_c_category_id INTEGER);
            INSERT INTO craft_a_categories VALUES (1,'Equipment',1),(2,'Consumables',2);
            INSERT INTO craft_b_categories VALUES (11,'Armour',1,1),(12,'Potions',2,2);
            INSERT INTO craft_c_categories VALUES (21,'Leather',1,11),(22,'Healing',2,12);
            INSERT INTO craft_d_categories VALUES (31,'Leather Chest',1,21),(32,'Small Potion',2,22);
            """;
        command.ExecuteNonQuery();
    }

    private static List<CraftRecord> Edit(CraftDetail original, params (string Key, string Column, object? Value)[] changes)
        => original.Records.Select(r => r with { Values = r.Values.ToDictionary(v => v.Key,
            v => changes.Any(c => c.Key == r.Key && c.Column == v.Key)
                ? changes.Last(c => c.Key == r.Key && c.Column == v.Key).Value : v.Value) }).ToList();

    [Fact]
    public void NonBaseRecipeCreationRoutesTextThroughTheDraftWriter()
    {
        using var translated = new GameDatabase(_database.FilePath, "ko");
        translated.Open();
        var crafts = new CraftService(translated, new MistModules.Items.Services.ItemService(translated));
        var draft = crafts.NewCraft();
        var id = crafts.Apply(draft, Edit(draft, ("localized:title", "ko", "Translated recipe")));
        var saved = crafts.Load(id);
        Assert.Equal("KO: Translated recipe", saved.Records[0].Values["title"]);
        var rows = new MistModules.Localisation.TranslationService(translated).Load("crafts", id, "ko");
        var title = Assert.Single(rows, row => row.Field == "title");
        Assert.Equal("Translated recipe", title.Text);
        Assert.Equal("ko", title.DraftLanguage);
        Assert.Empty(title.BaseText);
    }

    [Fact]
    public void DetailIndexes_UseIndexedLookupsAndSurviveServiceRecreation()
    {
        var original = _service.Load(10);
        var second = new CraftService(_database, new MistModules.Items.Services.ItemService(_database));
        second.GetCategories();
        Assert.True(CraftService.SameSnapshot(original, second.Load(10)));
        using var connection = _database.OpenConnection();
        foreach (var query in new[]
        {
            "SELECT * FROM localized_texts WHERE tbl_name='items' AND tbl_column_name='name' AND idx=1",
            "SELECT * FROM craft_materials WHERE craft_id=10",
            "SELECT * FROM craft_products WHERE craft_id=10"
        })
        {
            using var command = connection.CreateCommand();
            command.CommandText = "EXPLAIN QUERY PLAN " + query;
            using var reader = command.ExecuteReader();
            var plan = new List<string>();
            while (reader.Read()) plan.Add(reader.GetString(3));
            Assert.Contains(plan, step => step.Contains("SEARCH", StringComparison.Ordinal)
                && step.Contains("mist_craft_detail_", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void BatchedOverviewItems_KeepTranslationsFallbacksAndFreshEdits()
    {
        _service.Load(10);
        var items = _service.GetOverviewItems([1, 2, 2, 999]);
        Assert.Equal(3, items.Count);
        Assert.Equal("Iron Sword", items[1].Name);
        Assert.Equal("Healing Potion", items[2].Name);
        Assert.Equal("potion.dds", items[2].IconFilename);
        Assert.Equal("Missing item", items[999].Name);
        Assert.Empty(_service.GetOverviewItems([]));
        using (var connection = CompactFixture.OpenSeedConnection(_database))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE localized_texts SET en_us='Renamed potion' WHERE tbl_name='items' AND tbl_column_name='name' AND idx=2";
            command.ExecuteNonQuery();
        }
        Assert.Equal("Renamed potion", _service.GetOverviewItems([2])[2].Name);
        Assert.Contains(_service.Load(10).Records, r => r.Title == "Material - Renamed potion 3x");
    }

    [Fact]
    public void NewAndClonedCrafts_SaveOnlyOnApplyWithIndependentIds()
    {
        var original = _service.Load(10);
        var draft = _service.NewCraft(10);
        Assert.True(draft.IsNew);
        Assert.Equal(2, _service.Search("").Total);
        var records = draft.Records.ToList();
        records.Add(_service.NewComponent("craft_materials", draft.Id, 1, -100));
        var cloneId = _service.Apply(draft, records);
        var clone = _service.Load(cloneId);
        Assert.NotEqual(10, cloneId);
        Assert.Equal(original.Title, clone.Title);
        Assert.Equal(3, clone.Records.Count(r => r.Table == "craft_materials"));
        Assert.All(clone.Records.Where(r => r.Table is "craft_products" or "craft_materials"),
            r => Assert.Equal(cloneId, r.Values["craft_id"]));
        Assert.True(CraftService.SameSnapshot(original, _service.Load(10)));
        var fresh = _service.NewCraft();
        var newId = _service.Apply(fresh, fresh.Records);
        Assert.NotEqual(cloneId, newId);
        Assert.Equal("New craft", _service.Load(newId).Title);
    }

    [Fact]
    public void NewCraft_InvalidComponentRollsBackTheWholeCraft()
    {
        var draft = _service.NewCraft();
        var records = draft.Records.ToList();
        records.Add(_service.NewComponent("craft_products", draft.Id, 999, -100));
        Assert.Throws<ArgumentException>(() => _service.Apply(draft, records));
        Assert.Equal(2, _service.Search("").Total);
    }

    [Fact]
    public void ComponentTitles_FollowItemAndAmountChanges()
    {
        var component = _service.Load(10).Records.Single(r => r.Key == "craft_materials:100");
        Assert.Equal("Material - Healing Potion 3x", component.Title);
        var editor = new CraftRecordEditor(component, _service.GetItemName);
        var notifications = new List<string?>();
        editor.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);
        editor.Fields.Single(f => f.Name == "item_id").Value = "1";
        editor.Fields.Single(f => f.Name == "amount").Value = "9";
        Assert.Equal("Material - Iron Sword 9x", editor.Title);
        Assert.Contains(nameof(CraftRecordEditor.Title), notifications);
        editor.Fields.Single(f => f.Name == "item_id").Value = "bad";
        Assert.Equal("Material - Missing item 9x", editor.Title);
        var added = new CraftRecordEditor(_service.NewComponent("craft_products", 10, 2, -1), _service.GetItemName);
        Assert.Equal("Product - Healing Potion 100x", added.Title);
    }

    [Fact]
    public void Categories_CountRecipesAtEveryDepthAndPreserveCompatibleSelections()
    {
        using (var connection = CompactFixture.OpenSeedConnection(_database))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                UPDATE crafts SET craft_c_category_id=21 WHERE id=10;
                UPDATE crafts SET craft_c_category_id=21,craft_d_category_id=31 WHERE id=20;
                INSERT INTO crafts(id,title,craft_c_category_id,craft_d_category_id) VALUES
                    (30,'Potion',22,32),(40,'Unlisted',NULL,NULL),
                    (50,'D only',NULL,31),(60,'Mismatched C',22,31);
                INSERT INTO localized_texts(id,tbl_name,tbl_column_name,idx,en_us)
                    VALUES (1000,'craft_a_categories','name',1,'Character Equipment');
                """;
            command.ExecuteNonQuery();
        }
        var catalog = _service.GetCategories();
        Assert.Contains(catalog.GetOptions(0, new()), c => c.Id == 1 && c.Name == "Character Equipment (4)");
        Assert.Contains(catalog.GetOptions(0, new()), c => c.Id == -1 && c.Name == "Unlisted (1)");
        Assert.Contains(catalog.GetOptions(2, new(A: 1)), c => c.Id == 21 && c.Name == "Leather (4)");
        Assert.Contains(catalog.GetOptions(3, new(A: 1, C: 21)), c => c.Id == -1 && c.Name == "Unlisted (1)");
        Assert.Equal(new(A: 1, D: 31), catalog.Reconcile(new(A: 1, D: 31)));
        Assert.Equal(new(A: 2), catalog.Reconcile(new(A: 2, B: 11, C: 21, D: 31)));
        Assert.Equal(4, _service.Search("", categories: new(A: 1)).Total);
        Assert.Equal(4, _service.Search("", categories: new(B: 11)).Total);
        Assert.Equal(4, _service.Search("", categories: new(C: 21)).Total);
        Assert.Equal(3, _service.Search("", categories: new(D: 31)).Total);
        Assert.Equal(10, Assert.Single(_service.Search("", categories: new(C: 21, D: -1)).Rows).Id);
        Assert.Equal(40, Assert.Single(_service.Search("", categories: new(A: -1)).Rows).Id);
        Assert.Empty(_service.Search("", categories: new(A: 2, D: 31)).Rows);
        Assert.Equal(20, Assert.Single(_service.Search("", categories: new(A: 1), itemId: 2,
            relation: CraftItemRelation.Produces, actabilityLimit: 10000).Rows).Id);
        Assert.Equal(4, _service.Search("", page: 2, pageSize: 1, categories: new(A: 1)).Total);
    }

    [Fact]
    public void Search_EnglishRawIdLiteralWildcardsDisabledAndPaging()
    {
        Assert.Equal(10, Assert.Single(_service.Search("Sword").Rows).Id);
        Assert.Equal(10, Assert.Single(_service.Search("raw forge").Rows).Id);
        Assert.Equal(20, Assert.Single(_service.Search("20").Rows).Id);
        Assert.Equal("f", Assert.Single(_service.Search("%_").Rows).Enabled);
        Assert.Empty(_service.Search("' OR 1=1 --").Rows);
        Assert.Equal(20, Assert.Single(_service.Search("", 2, 1).Rows).Id);
        Assert.Equal(2, _service.Search("").Total);
    }

    [Fact]
    public void Search_ItemRelationFindsInputsAndOutputsWithoutDuplicates()
    {
        Assert.Equal(new long[] { 10, 20 }, _service.Search("", itemId: 2).Rows.Select(r => r.Id));
        Assert.Equal(10, Assert.Single(_service.Search("", itemId: 2, relation: CraftItemRelation.Uses).Rows).Id);
        Assert.Equal(20, Assert.Single(_service.Search("", itemId: 2, relation: CraftItemRelation.Produces).Rows).Id);
        Assert.Empty(_service.Search("Sword", itemId: 2, relation: CraftItemRelation.Produces).Rows);
        Assert.Empty(_service.Search("", itemId: 999).Rows);
    }

    [Fact]
    public void Search_RelatedItemTextRespectsRelationAndKeepsCraftMatches()
    {
        Assert.Equal(20, Assert.Single(_service.Search("Healing Potion", relation: CraftItemRelation.Produces, searchRelatedItems: true).Rows).Id);
        Assert.Equal(10, Assert.Single(_service.Search("Healing Potion", relation: CraftItemRelation.Uses, searchRelatedItems: true).Rows).Id);
        Assert.Equal(new long[] { 10, 20 }, _service.Search("Healing Potion", searchRelatedItems: true).Rows.Select(r => r.Id));
        Assert.Equal(10, Assert.Single(_service.Search("2", relation: CraftItemRelation.Uses, searchRelatedItems: true).Rows).Id);
        Assert.Equal(10, Assert.Single(_service.Search("Iron Sword", relation: CraftItemRelation.Produces, searchRelatedItems: true).Rows).Id);
        Assert.Empty(_service.Search("Iron Sword", relation: CraftItemRelation.Uses, searchRelatedItems: true).Rows);
        Assert.Equal(10, Assert.Single(_service.Search("Forge Sword", relation: CraftItemRelation.Uses, searchRelatedItems: true).Rows).Id);
        Assert.Equal(20, Assert.Single(_service.Search("20", relation: CraftItemRelation.Uses, searchRelatedItems: true).Rows).Id);
        Assert.Equal(2, _service.Search("", relation: CraftItemRelation.Uses, searchRelatedItems: true).Total);
        Assert.Empty(_service.Search("' OR 1=1 --", searchRelatedItems: true).Rows);
        Assert.Equal(2, _service.Search("Healing Potion", page: 2, pageSize: 1, searchRelatedItems: true).Total);
        Assert.Equal(20, Assert.Single(_service.Search("Healing Potion", page: 2, pageSize: 1, searchRelatedItems: true).Rows).Id);
        var more = _service.Search("Healing Potion", afterId: 10, includeTotal: false, searchRelatedItems: true);
        Assert.Equal(-1, more.Total);
        Assert.Equal(20, Assert.Single(more.Rows).Id);
        Assert.Empty(_service.Search("Healing Potion", afterId: 20, searchRelatedItems: true).Rows);
        Assert.Equal(2, _service.Search("Healing Potion", afterId: 10, searchRelatedItems: true).Total);
    }

    [Fact]
    public void Search_ActabilityFiltersAndPinLookups()
    {
        Assert.Equal(new long?[] { 0, 10000 }, _service.GetActabilityLevels().Select(l => l.Id));
        Assert.Equal(10, Assert.Single(_service.Search("", actabilityLimit: 0).Rows).Id);
        Assert.Equal(20, Assert.Single(_service.Search("", actabilityLimit: 10000).Rows).Id);
        Assert.Empty(_service.Search("Sword", actabilityLimit: 10000).Rows);
        Assert.Empty(_service.Search("", itemId: 1, actabilityLimit: 10000).Rows);
        var pins = _service.GetCraftsByIds([20, 10, 20, 999]);
        Assert.Equal(new long[] { 20, 10 }, pins.Select(r => r.Id));
        Assert.Equal("potion.dds", pins[0].IconFilename);
        Assert.Equal("icon_item_0384.dds", pins[1].IconFilename);
    }

    [Fact]
    public void Search_IconUsesFirstProductEvenWhenFirstIconIsMissing()
    {
        var detail = _service.Load(10);
        var edits = detail.Records.ToList();
        edits.Add(_service.NewComponent("craft_products", 10, 2, -1));
        _service.Apply(detail, edits);
        Assert.Equal("icon_item_0384.dds", Assert.Single(_service.GetCraftsByIds([10])).IconFilename);
        using (var connection = _database.OpenConnection(readOnly: false))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE items SET icon_id=NULL WHERE id=1";
            command.ExecuteNonQuery();
        }
        Assert.Null(Assert.Single(_service.GetCraftsByIds([10])).IconFilename);
        detail = _service.Load(10);
        _service.Apply(detail, detail.Records.Where(r => r.Key != "craft_products:200").ToList());
        Assert.Equal("potion.dds", Assert.Single(_service.GetCraftsByIds([10])).IconFilename);
        detail = _service.Load(10);
        _service.Apply(detail, detail.Records.Where(r => r.Table != "craft_products").ToList());
        Assert.Null(Assert.Single(_service.GetCraftsByIds([10])).IconFilename);
    }

    [Fact]
    public void Apply_PropertiesComponentsAndMissingLocalizationTogether()
    {
        var detail = _service.Load(10);
        Assert.Contains(detail.Records, r => r.Title.Contains("Healing Potion"));
        _service.Apply(detail, Edit(detail, ("crafts:10", "cost", "35"), ("crafts:10", "enable", "false"),
            ("craft_materials:100", "amount", "8"), ("craft_products:200", "rate", "50"),
            ("localized:title", "en_us", "Mist Sword Recipe"), ("localized:desc", "en_us", "A custom recipe.")));
        var saved = _service.Load(10);
        Assert.Equal("Mist Sword Recipe", saved.Title);
        Assert.Equal(35L, saved.Records[0].Values["cost"]);
        Assert.Equal("f", saved.Records[0].Values["enable"]);
        Assert.Equal(8L, saved.Records.Single(r => r.Key == "craft_materials:100").Values["amount"]);
        Assert.Equal(50L, saved.Records.Single(r => r.Key == "craft_products:200").Values["rate"]);
        Assert.Equal("A custom recipe.", saved.Records.Single(r => r.Key == "localized:desc").Values["en_us"]);
    }

    [Fact]
    public void Apply_AddRemoveDefaultsAndNewIds()
    {
        var detail = _service.Load(10);
        var edits = detail.Records.Where(r => r.Key != "craft_materials:100").ToList();
        var newMaterial = _service.NewComponent("craft_materials", 10, 3, -1);
        Assert.Equal(-1L, newMaterial.Values["require_grade"]);
        Assert.Equal("f", newMaterial.Values["upper_grade"]);
        edits.Add(newMaterial);
        edits.Add(_service.NewComponent("craft_products", 10, 2, -2));
        edits.Add(_service.NewComponent("craft_products", 10, 3, -3));
        _service.Apply(detail, edits);
        var saved = _service.Load(10);
        Assert.DoesNotContain(saved.Records, r => r.Key == "craft_materials:100");
        var material = saved.Records.Single(r => r.Table == "craft_materials" && (long)r.Values["item_id"]! == 3);
        Assert.Equal(102L, material.Values["id"]);
        Assert.Equal(100L, material.Values["amount"]);
        Assert.Equal("f", material.Values["main_grade"]);
        Assert.Equal("f", material.Values["upper_grade"]);
        var product = saved.Records.Single(r => r.Table == "craft_products" && (long)r.Values["item_id"]! == 2);
        Assert.Equal("f", product.Values["use_grade"]);
        Assert.Equal(202L, saved.Records.Single(r => r.Table == "craft_products" && (long)r.Values["item_id"]! == 2).Values["id"]);
        Assert.Equal(203L, saved.Records.Single(r => r.Table == "craft_products" && (long)r.Values["item_id"]! == 3).Values["id"]);
    }

    [Fact]
    public void Apply_NewRowInEmptyTableStartsAtOne()
    {
        using (var connection = _database.OpenConnection(readOnly: false))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM craft_materials";
            command.ExecuteNonQuery();
        }
        var detail = _service.Load(10);
        var edits = detail.Records.ToList();
        edits.Add(_service.NewComponent("craft_materials", 10, 2, -1));
        _service.Apply(detail, edits);
        Assert.Equal(1L, _service.Load(10).Records.Single(r => r.Table == "craft_materials").Values["id"]);
    }

    [Fact]
    public void Apply_InvalidValueRollsBackDeletesAndAllUpdates()
    {
        var detail = _service.Load(10);
        var edits = Edit(detail, ("crafts:10", "cost", "99"), ("craft_products:200", "rate", "bad"));
        edits.RemoveAll(r => r.Key == "craft_materials:100");
        Assert.Throws<ArgumentException>(() => _service.Apply(detail, edits));
        Assert.True(CraftService.SameSnapshot(detail, _service.Load(10)));
        Assert.Throws<ArgumentException>(() => _service.Apply(detail, Edit(detail, ("crafts:10", "cost", null))));
        Assert.Throws<ArgumentException>(() => _service.Apply(detail, Edit(detail, ("craft_products:200", "item_id", "999"))));
        Assert.Throws<ArgumentException>(() => _service.Apply(detail, Edit(detail, ("craft_materials:100", "amount", "0"))));
    }

    [Fact]
    public void Apply_RejectsIdentityChangesAndConcurrentEditsIncludingAddedRows()
    {
        var detail = _service.Load(10);
        Assert.Throws<ArgumentException>(() => _service.Apply(detail, Edit(detail, ("crafts:10", "id", "99"))));
        Assert.Throws<ArgumentException>(() => _service.Apply(detail, Edit(detail, ("craft_materials:100", "craft_id", "20"))));
        var edits = detail.Records.ToList();
        edits.Add(_service.NewComponent("craft_products", 10, 2, -1));
        _service.Apply(detail, edits);
        Assert.Throws<InvalidOperationException>(() => _service.Apply(detail, Edit(detail, ("crafts:10", "cost", "20"))));
    }

    [Fact]
    public void Apply_JsonRoundTripSnapshotNullAndBooleans()
    {
        var detail = _service.Load(10);
        var restored = JsonSerializer.Deserialize<CraftDetail>(JsonSerializer.Serialize(detail))!;
        Assert.True(CraftService.SameSnapshot(detail, restored));
        _service.Apply(restored, Edit(restored, ("crafts:10", "enable", "false"), ("localized:desc", "en_us", "Restored description")));
        Assert.Equal("f", _service.Load(10).Records[0].Values["enable"]);
    }

    [SkippableFact]
    public void RealDatabase_ReadOnlyRecipeAndItemSearch()
    {
        var path = Path.Combine(ProjectTestHelper.RepoRoot, "MistBin", "Mist_game_data", "db", "mist_compact.sqlite3");
        Skip.IfNot(File.Exists(path), "Local game database is unavailable.");
        using var db = new GameDatabase(path);
        db.Open();
        var service = new CraftService(db, new MistModules.Items.Services.ItemService(db));
        var page = service.Search("");
        Assert.True(page.Total > 1000);
        var detail = service.Load(page.Rows[0].Id);
        var component = detail.Records.First(r => r.Table is "craft_materials" or "craft_products");
        var itemId = (long)component.Values["item_id"]!;
        Assert.Contains(service.Search(detail.Id.ToString(), itemId: itemId).Rows, r => r.Id == detail.Id);
    }

    public void Dispose()
    {
        _database.Dispose();
        Directory.Delete(_folder, true);
    }
}
