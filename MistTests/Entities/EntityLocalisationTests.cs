// Author: AAmistAI
using System.Globalization;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Skills.Services;
using MistTests.Helpers;

namespace MistTests.Entities;

public sealed class EntityLocalisationTests
{
    [Theory]
    [InlineData("fr-FR", "Compétences", "Toutes les aptitudes", "Comportement sans correspondance")]
    [InlineData("de-DE", "Fertigkeiten", "Alle Fähigkeiten", "Verhalten ohne Zuordnung")]
    public void LocalizedEditorLabelsAndDiagnosticsDoNotChangeGameNamesOrClassification(
        string cultureName, string title, string allAbilities, string behavior)
    {
        var path = Path.Combine(Path.GetTempPath(), $"MistEntityLocalisation_{Guid.NewGuid():N}.sqlite3");
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            EntityServiceTests.CreateDatabase(path);
            using var database = new GameDatabase(path);
            database.Open();
            using (var connection = CompactFixture.OpenSeedConnection(database))
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE effects SET actual_type='UnknownTestEffect' WHERE id=20";
                command.ExecuteNonQuery();
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            var skills = new SkillsService(database);
            var detail = skills.Load(1);
            Assert.Equal(title, skills.Profile.Title);
            Assert.Equal(allAbilities, skills.GetFilterOptions().Abilities[0].Label);
            Assert.Equal("Fireball", detail.Name);
            Assert.Contains(detail.BehaviorNotes,
                note => note.StartsWith(behavior, StringComparison.Ordinal) && note.Contains("UnknownTestEffect", StringComparison.Ordinal));
            Assert.All(detail.BehaviorNotes, note => Assert.Contains(note, detail.Notes));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
            File.Delete(path);
            File.Delete(path + "-wal");
            File.Delete(path + "-shm");
        }
    }
}
