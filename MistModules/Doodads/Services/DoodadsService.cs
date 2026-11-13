// Author: AAmistAI
using System.Text.Json;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;
namespace MistModules.Doodads.Services;

public sealed class DoodadsService(GameDatabase database) : EntityService(database, CreateProfile())
{
    public override IReadOnlyDictionary<string, FieldDefinition> FieldDefinitions { get; } = new Dictionary<string, FieldDefinition>
    {
        ["doodad_almighties.name"] = new("Name of this doodad. English localization takes precedence in information views."),
        ["doodad_almighties.group_id"] = new("Doodad grouping used by interactions and conditions.", ReferenceTable: "doodad_groups"),
        ["doodad_almighties.model_kind_id"] = new("How the client treats this doodad's model.", "enum_doodad_model_kinds"),
        ["doodad_almighties.faction_id"] = new("Faction assigned to this doodad.", ReferenceTable: "system_factions"),
        ["doodad_funcs.next_phase"] = new("Next function group within this doodad. Zero means no next phase."),
        ["doodad_funcs.actual_func_type"] = new("Handler type used to interpret the referenced function payload."),
        ["doodad_funcs.actual_func_id"] = new("ID in the function payload table selected by Actual func type.")
    };
    private static EntityProfile CreateProfile()
    {
        // Interaction and phase mappings stay separate, as documented in the old tool's database audit.
        using var stream = typeof(DoodadsService).Assembly.GetManifestResourceStream("MistModules.Doodads.Services.dispatch.json")!;
        var maps = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream)!;
        return new("Doodads", "doodad_almighties", [
            new("doodad_almighties", "id", "doodad_func_groups", "doodad_almighty_id"),
            new("doodad_func_groups", "id", "doodad_funcs", "doodad_func_group_id"),
            new("doodad_func_groups", "id", "doodad_phase_funcs", "doodad_func_group_id"),
            new("doodad_almighties", "group_id", "doodad_groups", "id"),
            new("doodad_almighties", "id", "doodad_place_skins", "doodad_almighty_id"),
            new("doodad_almighties", "id", "doodad_modifiers", "owner_id", "owner_type", "DoodadAlmighty"),
            new("doodad_almighties", "id", "unit_reqs", "owner_id", "owner_type", "DoodadAlmighty"),
            new("doodad_func_model_changes", "id", "unit_reqs", "owner_id", "owner_type", "DoodadFuncModelChange")],
            [new("doodad_funcs", "actual_func_type", "actual_func_id", maps["doodad_funcs"]),
             new("doodad_phase_funcs", "actual_func_type", "actual_func_id", maps["doodad_phase_funcs"])],
            [new("item_spawn_doodads", "doodad_id"), new("npc_doodad_bindings", "doodad_id"),
             new("slave_doodad_bindings", "doodad_id"), new("doodad_bundle_doodads", "doodad_id"), new("system_doodads", "doodad_id")]);
    }
}
