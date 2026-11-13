// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistModules.Quests.Services;

namespace MistTests.Quests;

public sealed class QuestLiveReadTests
{
    [SkippableFact]
    public void RealSchema_BackupOnly_LabelsAndWorkspaceCanBeRead()
    {
        var sourcePath = Environment.GetEnvironmentVariable("MIST_QUEST_REAL_DB");
        Skip.If(string.IsNullOrEmpty(sourcePath), "Set MIST_QUEST_REAL_DB to run the read-only real-schema probe.");
        var folder = Path.Combine(Path.GetTempPath(), "MistQuestRealRead_" + Guid.NewGuid()); Directory.CreateDirectory(folder);
        try
        {
            var copyPath = Path.Combine(folder, "snapshot.sqlite3");
            using (var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ConnectionString))
            using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copyPath, Pooling = false }.ConnectionString))
            { source.Open(); copy.Open(); source.BackupDatabase(copy); }
            using var db = new GameDatabase(copyPath); db.Open(); var service = new QuestsService(db);
            var tags = service.GetTagIndex(); var graph = service.ReadGraph(); Assert.Equal(graph.Quests.Count, tags.Count);
            Assert.Contains("kill", tags[112]); Assert.Contains("collect", tags[112]); Assert.Contains("cinema", tags[6040]);
            Assert.DoesNotContain("craft", tags[8650]); Assert.Contains("gather", tags[6848]);
            service.Filter = new(Tags: ["talk"]); var page = service.Search(""); Assert.Equal(296, page.Total);
            Assert.All(page.Rows, r => Assert.Contains("talk", tags[r.Id]));
            var workspace = new QuestWorkspace(); service.IncludeChain(workspace, 112); Assert.Equal(5, workspace.Quests.Count);
            service.Draft(workspace, 112); var clone = service.CloneQuest(workspace, 112); Assert.True(workspace.Dirty);
            // Exercise real schema constraints on a disposable SQLite backup, never on source data.
            service.ApplyWorkspace(workspace); Assert.NotEmpty(service.Load(clone.Id).Records);
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, true); }
    }
}
