// Author: AAmistAI
using System.Globalization;
using Microsoft.Data.Sqlite;
using MistCore.Db.App;
using MistCore.Db.Game;
using MistModules.Localisation;

namespace MistTests;

public sealed class LocalisedWriteGuardTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"mist-localised-guard-{Guid.NewGuid():N}.sqlite3");
    private readonly GameDatabase _db;
    private readonly AppDatabase _app;

    public LocalisedWriteGuardTests()
    {
        using (var connection = new SqliteConnection($"Data Source={_file};Pooling=False"))
        {
            connection.Open();
            using var seed = connection.CreateCommand();
            seed.CommandText = """
                CREATE TABLE cinema_subtitles(id INTEGER PRIMARY KEY,subtitle TEXT,comment TEXT,priority INTEGER);
                INSERT INTO cinema_subtitles VALUES (1,'Old line','Note',1);
                CREATE TABLE hotkeys(action_id INTEGER PRIMARY KEY,activation TEXT);
                INSERT INTO hotkeys VALUES(7,'Old key');
                CREATE TABLE localized_texts(id INTEGER PRIMARY KEY,tbl_name TEXT,tbl_column_name TEXT,idx INTEGER,
                    en_us TEXT CHECK(en_us IS NULL OR en_us!='invalid'),de TEXT,fr TEXT);
                INSERT INTO localized_texts VALUES (1,'cinema_subtitles','subtitle',1,'Old line','Alte Zeile','');
                INSERT INTO localized_texts VALUES (2,'hotkeys','activation',7,'Old key','Alte Taste','');
                INSERT INTO localized_texts VALUES (3,'cinema_subtitles','subtitle',999,'Orphan text','','');
                """;
            seed.ExecuteNonQuery();
        }

        _app = new AppDatabase(_file + ".app.sqlite3");
        _app.Open();
        _db = new GameDatabase(_file, appDatabase: _app);
        _db.Open();
    }

    [Theory]
    [InlineData("UPDATE cinema_subtitles SET subtitle='bypass',priority=99 WHERE id=1")]
    [InlineData("UPDATE cinema_subtitles SET id=42 WHERE id=1")]
    [InlineData("DELETE FROM cinema_subtitles WHERE id=1")]
    [InlineData("INSERT OR REPLACE INTO cinema_subtitles VALUES(1,'bypass','note',99)")]
    [InlineData("UPDATE localized_texts SET de='bypass' WHERE id=1")]
    [InlineData("UPDATE localized_texts SET en_us='bypass' WHERE id=1")]
    [InlineData("DELETE FROM localized_texts WHERE id=1")]
    [InlineData("DELETE FROM mist_app.mist_name_translation_review")]
    [InlineData("UPDATE mist_app.app_meta SET value='bypass'")]
    [InlineData("INSERT INTO localized_texts VALUES(3,'cinema_subtitles','subtitle',1,'bypass','','')")]
    public void RawSqlCannotBypassTheSharedWriter(string sql)
    {
        using var connection = _db.OpenConnection(false);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        Assert.Equal(23, Assert.Throws<SqliteException>(() => command.ExecuteNonQuery()).SqliteErrorCode);

        command.CommandText = "UPDATE cinema_subtitles SET priority=2 WHERE id=1";
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    [Theory]
    [InlineData("fr", "Cette modification est verrouill\u00e9e.", "Compact n\u2019a pas pu trouver")]
    [InlineData("de", "Diese \u00c4nderung ist gesperrt.", "Compact konnte")]
    public void Validation_UsesAppLanguageAndRetainsRecordIdentity(string language, string lockPrefix, string missingRowPrefix)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            // The game display language stays French in both cases; errors use the separate app language.
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            using var translated = new GameDatabase(_file, "fr", appDatabase: _app);
            translated.Open();
            var locked = Assert.Throws<InvalidOperationException>(() => translated.OpenConnection(readOnly: false));
            Assert.StartsWith(lockPrefix, locked.Message);

            var missing = Assert.Throws<InvalidOperationException>(() =>
                _db.Text.SaveTranslation("cinema_subtitles", 999, "subtitle", "en_us", "Rejected"));
            Assert.StartsWith(missingRowPrefix, missing.Message);
            Assert.Contains("cinema_subtitles.subtitle", missing.Message);
            Assert.Contains("999", missing.Message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void NewSourceRecordsSeedEveryMappedFieldAndLeaveOtherLanguagesBlank()
    {
        using var connection = _db.OpenConnection(false);
        using var transaction = connection.BeginTransaction();
        _db.Text.InsertRecord(connection, transaction, "cinema_subtitles", new Dictionary<string, object?>
        {
            ["id"] = 2L, ["subtitle"] = "New source line", ["priority"] = 2L
        });
        transaction.Commit();

        var translations = new TranslationService(_db);
        Assert.Equal("New source line", Assert.Single(translations.Load("cinema_subtitles", 2, "en_us")).Text);
        var french = Assert.Single(translations.Load("cinema_subtitles", 2, "fr"));
        Assert.Equal("", french.Text);
        Assert.False(french.NeedsReview);
    }

    [Fact]
    public void NewSourceCannotAdoptAnUnrelatedOrphanTranslation()
    {
        using var connection = _db.OpenConnection(false);
        using var transaction = connection.BeginTransaction();
        Assert.Throws<InvalidOperationException>(() => _db.Text.InsertRecord(connection, transaction, "cinema_subtitles",
            new Dictionary<string, object?> { ["id"] = 999L, ["subtitle"] = "Different source", ["priority"] = 2L }));
        transaction.Commit();

        Assert.Equal(0L, Read("SELECT COUNT(*) FROM cinema_subtitles WHERE id=999"));
        Assert.Equal("Orphan text", Assert.Single(new TranslationService(_db).Load("cinema_subtitles", 999, "en_us")).Text);
    }

    [Fact]
    public void SourceAndGeneratedTranslationRollBackTogetherDuringCreation()
    {
        using var connection = _db.OpenConnection(false);
        using var transaction = connection.BeginTransaction();
        Assert.Throws<SqliteException>(() => _db.Text.InsertRecord(connection, transaction, "cinema_subtitles",
            new Dictionary<string, object?> { ["id"] = 2L, ["subtitle"] = "invalid", ["priority"] = 2L }));
        transaction.Commit();

        Assert.Equal(0L, Read("SELECT COUNT(*) FROM cinema_subtitles WHERE id=2"));
        Assert.Empty(new TranslationService(_db).Load("cinema_subtitles", 2, "en_us"));
    }

    [Fact]
    public void DraftLanguageEditsTheMarkedSourceButOtherLanguagesDoNot()
    {
        using var french = new GameDatabase(_file, "fr", appDatabase: _app);
        french.Open();
        var id = french.Text.CreateDraftRecord("cinema_subtitles",
            new Dictionary<string, object?> { ["subtitle"] = "Premiere ligne", ["priority"] = 4L });
        var translations = new TranslationService(french);
        Assert.Equal("FR: Premiere ligne", Read($"SELECT subtitle FROM cinema_subtitles WHERE id={id}"));
        Assert.Equal("Premiere ligne", Assert.Single(translations.Load("cinema_subtitles", id, "fr")).Text);
        Assert.Equal("", Assert.Single(translations.Load("cinema_subtitles", id, "en_us")).Text);

        french.Text.SaveTranslation("cinema_subtitles", id, "subtitle", "de", "Deutsche Zeile");
        Assert.Equal("FR: Premiere ligne", Read($"SELECT subtitle FROM cinema_subtitles WHERE id={id}"));
        french.Text.SaveTranslation("cinema_subtitles", id, "subtitle", "fr", "Ligne revisee");
        Assert.Equal("FR: Ligne revisee", Read($"SELECT subtitle FROM cinema_subtitles WHERE id={id}"));

        _db.Text.SaveTranslation("cinema_subtitles", 1, "subtitle", "en_us", "FR: Literal source");
        french.Text.SaveTranslation("cinema_subtitles", 1, "subtitle", "fr", "Should not mirror");
        Assert.Equal("FR: Literal source", Read("SELECT subtitle FROM cinema_subtitles WHERE id=1"));
    }

    [Fact]
    public void CreationConnectionStillRejectsRawSourceWritesInTranslationMode()
    {
        using var french = new GameDatabase(_file, "fr", appDatabase: _app);
        french.Open();
        using var connection = french.OpenCreationConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO cinema_subtitles(id,subtitle) VALUES(20,'raw source')";
        Assert.Equal(23, Assert.Throws<SqliteException>(() => command.ExecuteNonQuery()).SqliteErrorCode);
        command.CommandText = "UPDATE cinema_subtitles SET priority=98 WHERE id=1";
        Assert.Equal(23, Assert.Throws<SqliteException>(() => command.ExecuteNonQuery()).SqliteErrorCode);
    }

    [Fact]
    public void ModulesCanSaveOneLanguageWithoutOpeningAWriteConnectionThemselves()
    {
        using var french = new GameDatabase(_file, "fr", appDatabase: _app);
        french.Open();

        french.Text.SaveTranslation("cinema_subtitles", 1, "subtitle", "fr", "Nouvelle ligne");

        var translations = new TranslationService(french);
        Assert.Equal("Nouvelle ligne", Assert.Single(translations.Load("cinema_subtitles", 1, "fr")).Text);
        Assert.Equal("Old line", Read("SELECT subtitle FROM cinema_subtitles WHERE id=1"));
        Assert.Throws<InvalidOperationException>(() =>
            french.Text.SaveTranslation("cinema_subtitles", 1, "subtitle", "en_us", "Blocked"));
    }

    [Fact]
    public void BaseDialogueEditKeepsBothCopiesTogetherAndFlagsOtherLanguages()
    {
        var translations = new TranslationService(_db);
        var english = Assert.Single(translations.Load("cinema_subtitles", 1, "en_us"));
        Assert.Throws<SqliteException>(() => translations.Save(english, "invalid"));
        Assert.Equal("Old line", Read("SELECT subtitle FROM cinema_subtitles WHERE id=1"));
        Assert.Equal(english, Assert.Single(translations.Load("cinema_subtitles", 1, "en_us")));

        Assert.True(translations.Save(english, "New line"));
        Assert.Equal("New line", Read("SELECT subtitle FROM cinema_subtitles WHERE id=1"));
        Assert.Equal("New line", Assert.Single(translations.Load("cinema_subtitles", 1, "en_us")).Text);
        var german = Assert.Single(translations.Load("cinema_subtitles", 1, "de"));
        Assert.True(german.NeedsReview);
        Assert.Equal("Alte Zeile", german.Text);
        Assert.True(translations.Save(german, "Neue Zeile"));
        Assert.False(Assert.Single(translations.Load("cinema_subtitles", 1, "de")).NeedsReview);
        Assert.True(Assert.Single(translations.Load("cinema_subtitles", 1, "fr")).NeedsReview);
        Assert.Equal("New line", Read("SELECT subtitle FROM cinema_subtitles WHERE id=1"));
    }

    [Fact]
    public void LegacyReviewFlagsMoveToAppAndCanBeClearedInNonBaseMode()
    {
        _db.Close();
        using (var legacy = new SqliteConnection($"Data Source={_file};Pooling=False"))
        {
            legacy.Open();
            using var command = legacy.CreateCommand();
            command.CommandText = """
                CREATE TABLE mist_name_translation_review(localized_id INTEGER, language TEXT);
                INSERT INTO mist_name_translation_review VALUES(1,'fr'),(1,'de');
                """;
            command.ExecuteNonQuery();
        }

        using (var french = new GameDatabase(_file, "fr", appDatabase: _app))
        {
            french.Open();
            var translations = new TranslationService(french);
            var row = Assert.Single(translations.Load("cinema_subtitles", 1, "fr"));
            Assert.True(row.NeedsReview);
            Assert.True(translations.Save(row, row.Text));
        }

        _db.Open();
        var reopened = new TranslationService(_db);
        Assert.False(Assert.Single(reopened.Load("cinema_subtitles", 1, "fr")).NeedsReview);
        Assert.True(Assert.Single(reopened.Load("cinema_subtitles", 1, "de")).NeedsReview);
        Assert.Equal(0L, Read("SELECT COUNT(*) FROM main.sqlite_schema WHERE name='mist_name_translation_review'"));
    }

    [Fact]
    public void ReviewFlagsFollowTheCompactEditTransaction()
    {
        var translations = new TranslationService(_db);
        using (var connection = _db.OpenConnection(false))
        using (var transaction = connection.BeginTransaction())
        {
            _db.Text.Apply(connection, transaction, "cinema_subtitles", 1, "subtitle", "Discard this", [], sourceEdited: true);
            transaction.Rollback();
        }
        Assert.False(Assert.Single(translations.Load("cinema_subtitles", 1, "fr")).NeedsReview);

        _db.Text.SaveTranslation("cinema_subtitles", 1, "subtitle", "en_us", "Keep this");
        Assert.True(Assert.Single(translations.Load("cinema_subtitles", 1, "fr")).NeedsReview);
        using (var connection = _db.OpenConnection(false))
        using (var transaction = connection.BeginTransaction())
        {
            Assert.Equal(1, MistCore.Db.Game.Editing.LocalisedTextWriter.DeleteRecord(connection, transaction, "cinema_subtitles", 1));
            transaction.Commit();
        }
        using var app = new SqliteConnection($"Data Source={_app.FilePath};Mode=ReadOnly;Pooling=False");
        app.Open();
        using var command = app.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM mist_name_translation_review";
        Assert.Equal(0L, command.ExecuteScalar());
    }

    [Fact]
    public void FailedFieldEditRollsBackEvenIfCallerKeepsItsOuterTransaction()
    {
        using var connection = _db.OpenConnection(false);
        using var transaction = connection.BeginTransaction();
        Assert.Throws<SqliteException>(() => _db.Text.Apply(connection, transaction,
            "cinema_subtitles", 1, "subtitle", "invalid", [], sourceEdited: true));
        transaction.Commit();
        Assert.Equal("Old line", Read("SELECT subtitle FROM cinema_subtitles WHERE id=1"));
    }

    [Fact]
    public void BaseEditRejectsAnOrphanButOtherTranslationsCanStillBeEdited()
    {
        var translations = new TranslationService(_db);
        var orphan = Assert.Single(translations.Load("cinema_subtitles", 999, "en_us"));
        Assert.Throws<InvalidOperationException>(() => translations.Save(orphan, "Cannot sync"));
        Assert.Equal(orphan, Assert.Single(translations.Load("cinema_subtitles", 999, "en_us")));
        Assert.True(translations.Save(Assert.Single(translations.Load("cinema_subtitles", 999, "de")), "Nur Uebersetzung"));
    }

    [Fact]
    public void LegacyKeysAndNewMappingsAreProtectedWithoutRestarting()
    {
        var translations = new TranslationService(_db);
        Assert.True(translations.Save(Assert.Single(translations.Load("hotkeys", 7, "en_us")), "New key"));
        Assert.Equal("New key", Read("SELECT activation FROM hotkeys WHERE action_id=7"));

        using var connection = _db.OpenConnection(false);
        translations.AddField("cinema_subtitles", 1, "comment", "en_us");
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE cinema_subtitles SET comment='raw' WHERE id=1";
        Assert.Equal(23, Assert.Throws<SqliteException>(() => command.ExecuteNonQuery()).SqliteErrorCode);
    }

    private object? Read(string sql)
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    public void Dispose()
    {
        _db.Dispose();
        _app.Dispose();
        File.Delete(_file);
        File.Delete(_app.FilePath);
    }
}
