// Author: AAmistAI
using System.Text.Json;
using MistCore.Db.App;
using MistCore.Db.Game;

namespace MistApp.Localisation;

internal sealed record LanguagePreferences(string Interface, string Game, string Base = GameLocalisation.English)
{
    private const string Key = "language_preferences";
    public static readonly LanguagePreferences Default = new("en", GameLocalisation.English);
    public static readonly IReadOnlyList<string> InterfaceLanguages = ["en", "de", "fr"];

    public static LanguagePreferences Read(AppDatabase database)
    {
        var stored = database.ReadMeta(Key);
        if (stored is null) return Default;
        try
        {
            var value = JsonSerializer.Deserialize<LanguagePreferences>(stored);
            return value is null ? Default : new(
                InterfaceLanguages.Contains(value.Interface) ? value.Interface : Default.Interface,
                GameLocalisation.Normalize(value.Game), GameLocalisation.Normalize(value.Base));
        }
        catch (JsonException) { return Default; }
    }

    public void Save(AppDatabase database) => database.WriteMeta(Key, JsonSerializer.Serialize(this));
}
