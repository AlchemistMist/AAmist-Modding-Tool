// Author: AAmistAI
using System.Text.Json;
using MistCore.Localisation;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
namespace MistModules.Quests.Services;

/// <summary>Quest context, component and typed act relationships used by the Mist test server.</summary>
public sealed partial class QuestsService : EntityService
{
    private readonly GameDatabase _database;
    public QuestsService(GameDatabase database) : base(database, CreateProfile()) => _database = database;
    private static EntityProfile CreateProfile()
    {
        using var stream = typeof(QuestsService).Assembly.GetManifestResourceStream("MistModules.Quests.Services.dispatch.json")!;
        var acts = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        return new(UiText.GetOrDefault("Shell.QuestsModuleTitle", "Quests"), "quest_contexts",
        [
            new("quest_contexts", "id", "quest_components", "quest_context_id"),
            new("quest_components", "id", "quest_acts", "quest_component_id"),
            new("quest_contexts", "category_id", "quest_categories", "id"),
            new("quest_contexts", "id", "quest_context_texts", "quest_context_id"),
            new("quest_context_texts", "id", "localized_texts", "idx", "tbl_name", "quest_context_texts"),
            new("quest_categories", "id", "localized_texts", "idx", "tbl_name", "quest_categories"),
            new("quest_components", "id", "unit_reqs", "owner_id", "owner_type", "QuestComponent"),
            new("quest_components", "id", "quest_component_texts", "quest_component_id"),
            new("quest_component_texts", "id", "localized_texts", "idx", "tbl_name", "quest_component_texts"),
            new("quest_contexts", "level", "quest_supplies", "level")
        ], [new("quest_acts", "act_detail_type", "act_detail_id", acts)], []);
    }
}
