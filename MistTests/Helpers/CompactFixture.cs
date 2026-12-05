// Author: AAmistAI
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;

namespace MistTests.Helpers;

internal static class CompactFixture
{
    // For fixture setup and tests that simulate edits made outside the app.
    internal static SqliteConnection OpenSeedConnection(GameDatabase database)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = database.FilePath, Mode = SqliteOpenMode.ReadWrite, Pooling = false, ForeignKeys = true
        }.ConnectionString);
        connection.Open();
        return connection;
    }
}
