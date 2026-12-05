// Author: AAmistAI
using System.Text.Json;
using MistCore.Db.Game.Editing;
using MistCore.Db.Game;
using MistCore.Localisation;
namespace MistModules.Skills.Services;

public sealed partial class SkillsService : EntityService
{
    private readonly GameDatabase _database;
    public SkillsService(GameDatabase database) : base(database, CreateProfile()) => _database = database;

    private static EntityProfile CreateProfile()
    {
        // Typed mappings verified by the old tool's game-db-audit/cache/dispatch_maps.json.
        using var stream = typeof(SkillsService).Assembly.GetManifestResourceStream("MistModules.Skills.Services.dispatch.json")!;
        var maps = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream)!;
        List<EntityEdge> edges = [
            new("skills", "id", "skill_effects", "skill_id"),
            new("skill_effects", "effect_id", "effects", "id"),
            new("skills", "id", "skill_reagents", "skill_id"),
            new("skills", "id", "skill_products", "skill_id"),
            new("skills", "id", "skill_synergy_icons", "skill_id"),
            new("skills", "id", "tagged_skills", "skill_id"),
            new("skills", "id", "buff_skills", "skill_id"),
            new("skills", "id", "skill_modifiers", "owner_id", "owner_type", "Skill"),
            new("skills", "id", "skill_visual_groups", "owner_id", "owner_type", "Skill"),
            new("skills", "id", "unit_reqs", "owner_id", "owner_type", "Skill"),
            new("skills", "id", "unit_modifiers", "owner_id", "owner_type", "Skill"),
            new("skills", "skill_controller_id", "skill_controllers", "id"),
            new("skills", "plot_id", "plots", "id"),
            new("plots", "id", "plot_events", "plot_id"),
            new("plot_events", "id", "plot_next_events", "event_id"),
            new("plot_events", "id", "plot_event_conditions", "event_id"),
            new("plot_events", "id", "plot_aoe_conditions", "event_id"),
            new("plot_events", "id", "plot_effects", "event_id"),
            new("plot_event_conditions", "condition_id", "plot_conditions", "id"),
            new("plot_aoe_conditions", "condition_id", "plot_conditions", "id"),
            new("plot_conditions", "id", "unit_reqs", "owner_id", "owner_type", "PlotCondition")];
        return new(UiText.Get("Entities.SkillsBrowserTitle"), "skills", edges,
            [new("effects", "actual_type", "actual_id", maps["effects"]),
             new("plot_effects", "actual_type", "actual_id", maps["plot_effects"])],
            [new("items", "use_skill_id"), new("buff_skills", "skill_id"), new("doodad_funcs", "func_skill_id"), new("np_skills", "skill_id")]);
    }
}
