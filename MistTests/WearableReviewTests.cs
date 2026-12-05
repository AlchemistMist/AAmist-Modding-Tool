// Author: AAmistAI
using System.Text;
using Microsoft.Data.Sqlite;
using MistApp.Equipment;
using MistCore.Db.Game;

namespace MistTests;

public sealed class WearableReviewTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "mist-wearable-review-" + Guid.NewGuid().ToString("N"));
    private const string Wearable = "objects/characters/wearables/";

    private string FileAt(string relative)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }
    private void Write(string relative, string content) => File.WriteAllText(FileAt(relative), content);

    [Fact]
    public async Task DraftExportKeepsTheReviewedMovesAndIssuesWithoutSavingAnApplyPlan()
    {
        var source = Wearable + "sets/plate/ar/nu_m_ar_plate05.cdf";
        var target = source.Replace("05.cdf", "06.cdf");
        var plan = new EquipmentApplyReviewPlan(Guid.NewGuid().ToString("N"), "rev", root, "mist_compact.sqlite3", "not a backup", true,
            [new("Compact path", "item_assets #7", source, target, "Keep ID")], ["A blocker"]);
        var result = new PreparedEquipmentApply("temporary plan", "seal", plan, ["A warning"]);
        var saved = await FamilyDraftReviewExport.SaveAsync(FileAt("data/app.sqlite3"), result,
            [new(source, target, "linked", 7L, [8L])]);
        Assert.Equal(Path.Combine(root, "data", "equipment", "family-draft-reviews"), Path.GetDirectoryName(saved));
        using var document = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(saved));
        var export = document.RootElement;
        Assert.True(export.GetProperty("readOnly").GetBoolean());
        Assert.Equal(target, export.GetProperty("changes")[0].GetProperty("after").GetString());
        Assert.Equal("A blocker", export.GetProperty("blockers")[0].GetString());
        Assert.Equal("A warning", export.GetProperty("warnings")[0].GetString());
        Assert.Equal(8L, export.GetProperty("stagedMoves")[0].GetProperty("secondaryAssetIds")[0].GetInt64());
        Assert.False(export.TryGetProperty("seal", out _));
    }

    [Fact]
    public void DraftUsesOriginalPiecesForSetSwapsAndFolderOnlyMoves()
    {
        var first = new LiveDraftPiece(Wearable + "sets/plate/ar/nu_m_ar_plate05.cdf", "sets/plate", "plate05");
        var otherGender = new LiveDraftPiece(Wearable + "sets/plate/ar/nu_f_ar_plate05.cdf", "sets/plate", "plate05");
        var second = new LiveDraftPiece(Wearable + "sets/plate/ar/nu_m_ar_plate06.cdf", "sets/plate", "plate06");
        LiveDraftPiece[] choices = [first, otherGender, second];
        var draft = new LiveFamilyDraft();
        draft.Stage(choices, first, LiveDraftScope.Set, first.Folder, "plate06");
        draft.Stage(choices, second, LiveDraftScope.Set, second.Folder, "plate05");
        Assert.Equal(second.Path, draft.Moves.Single(move => move.Source == first.Path).Target);
        Assert.Equal(first.Path, draft.Moves.Single(move => move.Source == second.Path).Target);
        Assert.Equal(3, draft.Moves.Length);
        draft.Reset();
        draft.Stage(choices, first, LiveDraftScope.Piece, "cosplay/other", "");
        Assert.Equal(Wearable + "cosplay/other/nu_m_ar_plate05.cdf", Assert.Single(draft.Moves).Target);
    }

    [Fact]
    public void GridSlotSwapMovesRaceVariantsTogetherButLeavesTheOtherGenderAlone()
    {
        var a = new LiveDraftPiece(Wearable + "sets/plate/ar/nu_m_ar_plate01.cdf", "sets/plate", "plate01");
        var b = new LiveDraftPiece(Wearable + "sets/plate/ar/nu_m_ar_plate02.cdf", "sets/plate", "plate02");
        var other = new LiveDraftPiece(Wearable + "sets/plate/ar/nu_f_ar_plate02.cdf", "sets/plate", "plate02");
        var otherRace = new LiveDraftPiece(Wearable + "sets/plate/ar/ha_m_ar_plate01.cdf", "sets/plate", "plate01");
        var draft = new LiveFamilyDraft();
        draft.StageSlot([a, b, other, otherRace], a, other);
        Assert.Contains(new LiveDraftMove(a.Path, b.Path), draft.Moves);
        Assert.Contains(new LiveDraftMove(b.Path, a.Path), draft.Moves);
        Assert.Contains(new LiveDraftMove(otherRace.Path, otherRace.Path.Replace("01.cdf", "02.cdf")), draft.Moves);
        Assert.Equal(3, draft.Moves.Length);
        Assert.Throws<InvalidOperationException>(() => draft.StageSlot([a, b, other, otherRace], a, b));
    }

    [Fact]
    public void ReorderRotatesExistingIndicesAndIncludesBothGenders()
    {
        var a = new LiveDraftPiece(Wearable + "sets/plate/ar/nu_m_ar_plate02.cdf", "sets/plate", "plate02");
        var b = new LiveDraftPiece(Wearable + "sets/plate/ar/nu_m_ar_plate08.cdf", "sets/plate", "plate08");
        var c = new LiveDraftPiece(Wearable + "sets/plate/ar/nu_m_ar_plate10.cdf", "sets/plate", "plate10");
        var other = new LiveDraftPiece(Wearable + "sets/plate/ar/nu_f_ar_plate02.cdf", "sets/plate", "plate02");
        var draft = new LiveFamilyDraft();
        draft.StageReorder([a, b, c, other], a, c);
        var paths = draft.Moves.ToDictionary(move => move.Source, move => move.Target);
        Assert.Equal(c.Path, paths[a.Path]);
        Assert.Equal(a.Path, paths[b.Path]);
        Assert.Equal(b.Path, paths[c.Path]);
        Assert.EndsWith("nu_f_ar_plate10.cdf", paths[other.Path]);
    }

    [Fact]
    public void DiskInventoryPersistsEveryCdfAndOnlyExplicitlyAssignsNicheCompactLinks()
    {
        var cdf = Wearable + "sets/plate/ar/nu_m_ar_plate01.cdf";
        var blank = Wearable + "sets/plate/ar/nu_f_ar_plate01.cdf";
        var irregular = Wearable + "unsorted/unknown.cdf";
        var moved = Wearable + "sets/moved/ar/nu_m_ar_plate01.cdf";
        Write(cdf, "<CharacterDefinition />");
        Write(irregular, "<CharacterDefinition />");
        Write(blank, "");
        var appPath = FileAt("app.sqlite3");
        using var compact = new GameDatabase(FileAt("compact.sqlite3"));
        using (var fixture = Open(compact.FilePath))
        {
            using var setup = fixture.CreateCommand();
            setup.CommandText = """
                CREATE TABLE item_assets(id INTEGER PRIMARY KEY,model_id INTEGER,path TEXT);
                INSERT INTO item_assets VALUES (1,10,$cdf),(2,18,$cdf),(3,11,$blank);
                """;
            setup.Parameters.AddWithValue("$cdf", cdf);
            setup.Parameters.AddWithValue("$blank", blank);
            setup.ExecuteNonQuery();
        }
        compact.Open();
        var live = new LiveWearableCatalogue(root, root, compact, appPath);
        var first = live.CompactReview(true);
        Assert.Contains(first.Findings, row => row.Path == irregular);
        Assert.Equal("needs review", live.CompactLink(cdf).Status);
        Assert.Equal(3L, live.CompactLink(blank).PrimaryId);
        using var store = Open(appPath);
        Assert.Equal(3L, Scalar(store, "SELECT count(*) FROM equipment_wearable_cdfs WHERE on_disk=1"));
        Assert.Equal(2L, Scalar(store, "SELECT count(*) FROM equipment_wearable_cdfs WHERE thumbnail_name IS NULL"));
        Assert.Equal("ar/nu_m_ar_plate01.png", Scalar(store, "SELECT thumbnail_name FROM equipment_wearable_cdfs WHERE thumbnail_name IS NOT NULL"));

        live.SetCompactRole(cdf, 2, primary: false);
        Assert.Equal(1L, live.CompactLink(cdf).PrimaryId);
        Assert.Equal(2L, Assert.Single(live.CompactLink(cdf).SecondaryIds));
        Assert.Equal(2L, Scalar(store, "SELECT secondary_asset_id FROM equipment_wearable_cdf_secondaries"));

        File.Move(FileAt(cdf), FileAt(moved));
        live.Refresh();
        var issues = live.CompactReview(false).Findings;
        Assert.Contains(issues, row => row.Path == cdf && row.Status == "Missing on disk");
        Assert.Contains(issues, row => row.Path == moved && row.Status == "Possible move");
        Assert.Null(live.CompactLink(moved).PrimaryId);
        Assert.Equal(3L, Scalar(store, "SELECT count(*) FROM equipment_wearable_cdfs WHERE on_disk=1"));

        Write(cdf, "<CharacterDefinition />");
        live.Refresh();
        live.Refresh();
        Assert.Equal("path reused", live.CompactLink(cdf).Status);
        Assert.Null(live.CompactLink(cdf).PrimaryId);
        Assert.Empty(live.CompactLink(cdf).SecondaryIds);
        using var compactRead = compact.OpenConnection();
        Assert.Equal(cdf, Scalar(compactRead, "SELECT path FROM item_assets WHERE id=2"));
    }

    [Fact]
    public void ReverseSearchRespectsOverridesAndOrphanWarningsKeepIncomingEdges()
    {
        const string dir = Wearable + "sets/plate/";
        var embedded = dir + "nu_m_ar_plate01.cdf";
        var overridden = dir + "ha_m_ar_plate01.cdf";
        var orphanMap = dir + "orphan.dds";
        var unused = dir + "lonely.dds";
        var external = dir + "external.dds";
        var unknown = dir + "bad.chr";
        var model = dir + "nu_m_ar_plate01.chr";
        Write(embedded, """<CharacterDefinition><Model File="nu_m_ar_plate01.chr"/></CharacterDefinition>""");
        Write(overridden, """<CharacterDefinition><Model File="nu_m_ar_plate01.chr" Material="override"/></CharacterDefinition>""");
        WriteModel(model, dir + "base", @"D:\parts\ar\obj\nu_m_1ar905_1arm018.max");
        Write(dir + "base.mtl", """<Material Name="cloth"><Textures><Texture Map="Diffuse" File="cloth.tif"/></Textures></Material>""");
        Write(dir + "override.mtl", """<Material><Textures><Texture Map="Diffuse" File="override.dds"/></Textures></Material>""");
        Write(dir + "orphan.mtl", """<Material><Textures><Texture Map="Diffuse" File="orphan.dds"/></Textures></Material>""");
        Write("scripts/references.lua", "local asset = '" + external + "'");
        foreach (var texture in new[] { orphanMap, unused, external, dir + "cloth.dds", dir + "override.dds" }) Write(texture, "");
        Write(unknown, "not a model");

        var graph = WearableDependencyIndex.Build(root, null, CancellationToken.None);
        var fallback = graph.Search("cloth.dds", CancellationToken.None);
        Assert.Contains(fallback, finding => finding.Path == embedded);
        Assert.DoesNotContain(fallback, finding => finding.Path == overridden);
        Assert.Contains(graph.Search("override.dds", CancellationToken.None), finding => finding.Path == overridden);
        Assert.Contains(graph.Search("1ar905", CancellationToken.None), finding => finding.Path == embedded);
        Assert.Contains("cloth / Diffuse", graph.Inspect(embedded));
        Assert.Contains("nu_m_1ar905_1arm018.max", graph.Inspect(embedded));
        Assert.Equal(dir + "cloth.dds", Assert.Single(WearableDependencyIndex.TextureMaps(root, embedded)).Path);
        Assert.Equal(dir + "override.dds", Assert.Single(WearableDependencyIndex.TextureMaps(root, overridden)).Path);
        var warnings = graph.Warnings();
        Assert.Contains(warnings, finding => finding.Path == orphanMap && finding.Status.StartsWith("Only referenced"));
        Assert.Contains(warnings, finding => finding.Path == unused && finding.Status == "No known incoming reference");
        Assert.Contains(warnings, finding => finding.Path == unknown && finding.Status == "Usage unresolved");
        Assert.DoesNotContain(warnings, finding => finding.Path == external);
    }

    private void WriteModel(string path, string material, string obj)
    {
        const uint export = 0xCCCC0013, mtl = 0xCCCC0014, table = 20, exportAt = 64, mtlAt = 576;
        using var target = new BinaryWriter(File.Create(FileAt(path)));
        target.Write("CryTek\0\0"u8);
        target.Write(0u); target.Write(0x745u); target.Write(table);
        target.Write(2u);
        Chunk(export, 0, exportAt, 1); target.Write(512u);
        Chunk(mtl, 0x800, mtlAt, 2); target.Write(424u);
        target.BaseStream.SetLength(mtlAt + 424);
        target.BaseStream.Position = exportAt; target.Write(Encoding.ASCII.GetBytes(obj));
        target.BaseStream.Position = mtlAt;
        Chunk(mtl, 0x800, mtlAt, 2);
        target.BaseStream.Position = mtlAt + 24; target.Write(Encoding.ASCII.GetBytes(material));
        void Chunk(uint type, uint revision, uint offset, uint id)
        { target.Write(type); target.Write(revision); target.Write(offset); target.Write(id); }
    }

    private static SqliteConnection Open(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
        db.Open();
        return db;
    }
    private static object? Scalar(SqliteConnection db, string sql)
    { using var cmd = db.CreateCommand(); cmd.CommandText = sql; return cmd.ExecuteScalar(); }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
