// Author: AAmistAI
using System.Text.Json;
using MistApp.Equipment;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;

namespace MistTests;

public sealed class LiveWearableCatalogueTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "mist-live-wearables-" + Guid.NewGuid().ToString("N"));

    private string Add(string relative)
    {
        var gamePath = "objects/characters/wearables/" + relative;
        var file = Path.Combine(root, gamePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        return gamePath;
    }

    private static JsonElement Family(JsonDocument doc, string id) =>
        doc.RootElement.GetProperty("families").EnumerateArray().Single(f => f.GetProperty("id").GetString() == id);

    private static IEnumerable<string?> Paths(JsonElement cells) => cells.EnumerateObject()
        .SelectMany(c => c.Value.GetProperty("parts").EnumerateArray()).Select(p => p.GetProperty("cdf").GetString());

    [Fact]
    public void FolderSetsTheFamilyAndCdfNamesSetTheRowsAndSlots()
    {
        var chest = Add("sets/common_plate/ar/nu_m_ar_old_plate11.cdf");
        var feet = Add("sets/common_plate/bo/nu_m_bo_old_plate11.CDF");
        var warborn = Add("sets/common_plate/ar/wb_f_ar_old_plate11.cdf");
        var cosplay = Add("cosplay/cosplay_test/nu_m_ar_old_plate11.cdf");
        var waiting = Add("unsorted/ar/fe_f_ar_cloth020.cdf");
        var waitingFeet = Add("unsorted/bo/fe_f_bo_cloth020.cdf");
        Add("sets/empty/chr/nu_m_ar_empty01.chr");
        Add("sets/empty/nu_m_ar_empty01.cdf.bak");
        var live = new LiveWearableCatalogue(root, root);
        using var full = live.Snapshot();
        var groups = full.RootElement.GetProperty("families").EnumerateArray().ToArray();
        Assert.Equal(3, groups.Length);
        var set = Assert.Single(Family(full, "sets/common_plate").GetProperty("entries").EnumerateArray());
        Assert.Equal("old_plate11", set.GetProperty("name").GetString());
        Assert.Equal(new[] { chest, warborn, feet }, Paths(set.GetProperty("cells")).Order(StringComparer.Ordinal).ToArray());
        Assert.True(set.GetProperty("cells").TryGetProperty("wa_f", out _));
        var costume = Assert.Single(Family(full, "cosplay/cosplay_test").GetProperty("entries").EnumerateArray());
        Assert.NotEqual(set.GetProperty("id").GetString(), costume.GetProperty("id").GetString());
        Assert.Equal(cosplay, Assert.Single(Paths(costume.GetProperty("cells"))));
        var unsorted = Family(full, "unsorted");
        Assert.Equal("Unsorted", unsorted.GetProperty("name").GetString());
        var entry = Assert.Single(unsorted.GetProperty("entries").EnumerateArray());
        Assert.Equal("cloth020", entry.GetProperty("name").GetString());
        Assert.Equal(new[] { waiting, waitingFeet }, Paths(entry.GetProperty("cells")).Order(StringComparer.Ordinal).ToArray());
        Assert.Throws<ArgumentException>(() => SetPreviewPlan.Create(full.RootElement, "nu_f", [new("ar", chest)], false));
        SetPreviewPlan.Create(full.RootElement, "nu_m", [new("ar", chest), new("bo", feet)], false);
    }

    [Fact]
    public void RefreshReplacesRemovedPathsAndRaceViewStillShowsOtherRaceAvailability()
    {
        var old = Add("unsorted/ar/fe_m_ar_cloth020.cdf");
        var daru = Add("sets/a/da_m_ar_a01.cdf");
        var live = new LiveWearableCatalogue(root, root);
        using var before = JsonDocument.Parse(live.UiData("nu"));
        var row = Assert.Single(before.RootElement.GetProperty("catalogue").GetProperty("families").EnumerateArray()
            .Single(f => f.GetProperty("id").GetString() == "unsorted").GetProperty("entries").EnumerateArray());
        Assert.True(before.RootElement.GetProperty("liveFiles").GetBoolean());
        Assert.Empty(row.GetProperty("cells").EnumerateObject());
        Assert.Equal(old, Assert.Single(Paths(row.GetProperty("availability"))));
        using var daruData = JsonDocument.Parse(live.UiData("da"));
        var available = daruData.RootElement.GetProperty("catalogue").GetProperty("families").EnumerateArray()
            .SelectMany(f => f.GetProperty("entries").EnumerateArray()).SelectMany(e => Paths(e.GetProperty("availability")));
        Assert.Equal(daru, Assert.Single(available));

        File.Delete(Path.Combine(root, old));
        var replacement = Add("sets/a/ar/fe_m_ar_a02.cdf");
        live.Refresh();
        using var after = live.Snapshot();
        var family = Assert.Single(after.RootElement.GetProperty("families").EnumerateArray());
        Assert.Equal("sets/a", family.GetProperty("id").GetString());
        Assert.Contains(replacement, family.GetProperty("entries").EnumerateArray().SelectMany(e => Paths(e.GetProperty("cells"))));
        using var updated = JsonDocument.Parse(live.UiData("nu"));
        Assert.NotEqual(before.RootElement.GetProperty("revision").GetString(), updated.RootElement.GetProperty("revision").GetString());
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    [Fact]
    public void NamedThumbnailJobsCarryVerifiedCompactLinksAndHoldNameCollisions()
    {
        var linked = Add("sets/a/ar/nu_f_ar_a01.cdf");
        var blank = Add("sets/a/ar/nu_f_ar_a02.cdf");
        var first = Add("sets/a/ar/nu_f_ar_a03.cdf");
        var second = Add("sets/b/ar/nu_f_ar_a03.CDF");
        foreach (var path in new[] { linked, first, second }) File.WriteAllText(Path.Combine(root, path), "<CharacterDefinition />");
        using var db = new GameDatabase(Path.Combine(root, "compact.sqlite3"));
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db.FilePath, Pooling = false }.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE item_assets(id INTEGER PRIMARY KEY, model_id INTEGER, path TEXT);
                INSERT INTO item_assets VALUES (1, 11, $linked), (2, 3193, $alternate),
                    (3, 11, $blank), (4, 11, $first), (5, 19, $first);
                """;
            command.Parameters.AddWithValue("$linked", linked);
            command.Parameters.AddWithValue("$alternate", linked.Replace('/', '\\').ToUpperInvariant());
            command.Parameters.AddWithValue("$blank", blank);
            command.Parameters.AddWithValue("$first", first);
            command.ExecuteNonQuery();
        }
        db.Open();
        var live = new LiveWearableCatalogue(root, root, db);
        using var inventory = live.Snapshot();
        using var request = JsonDocument.Parse(JsonSerializer.Serialize(PiecePreviewCache.Catalogue(inventory.RootElement, publishByCdf: true)));
        var jobs = request.RootElement.GetProperty("families")[0].GetProperty("entries").EnumerateArray()
            .Select(entry => entry.GetProperty("cells").GetProperty("nu_f"))
            .ToDictionary(cell => cell.GetProperty("parts")[0].GetProperty("cdf").GetString()!);
        Assert.Equal("ar/nu_f_ar_a01.png", jobs[linked].GetProperty("publishedImage").GetString());
        Assert.Equal(1, jobs[linked].GetProperty("compact").GetProperty("primaryId").GetInt64());
        Assert.Equal(2, jobs[linked].GetProperty("compact").GetProperty("secondaryIds")[0].GetInt64());
        Assert.DoesNotContain(blank, jobs.Keys);
        Assert.Equal(3, live.CompactLink(blank).PrimaryId);
        Assert.Null(live.CompactLink(first).PrimaryId);
        Assert.Equal("needs review", live.CompactLink(first).Status);
        Assert.Single(jobs[first].GetProperty("selectionErrors").EnumerateArray());
        Assert.Single(jobs[second].GetProperty("selectionErrors").EnumerateArray());
    }
}
