// Author: AAmistAI
using MistCore.Localisation;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;
namespace MistModules.Npcs.Services;

public sealed class NpcsService(GameDatabase database) : EntityService(database, new(UiText.Get("Npcs.BrowseEditorHeading"), "npcs",
    [new("npcs", "npc_ai_param_id", "npc_ai_params", "id"),
     new("npcs", "npc_ai_client_param_id", "npc_ai_client_params", "id"),
     new("npcs", "equip_cloths_id", "equip_pack_cloths", "id"),
     new("npcs", "equip_weapons_id", "equip_pack_weapons", "id"),
     new("npcs", "npc_posture_set_id", "npc_posture_sets", "id"),
     new("npc_posture_sets", "id", "npc_postures", "npc_posture_set_id"),
     new("npcs", "npc_interaction_set_id", "npc_interaction_sets", "id"),
     new("npc_interaction_sets", "id", "npc_interactions", "npc_interaction_set_id"),
     new("npcs", "npc_nickname_id", "npc_nicknames", "id"),
     new("npc_nicknames", "id", "npc_nick_buffs", "npc_nickname_id"),
     new("npcs", "npc_strafe_param_id", "npc_strafe_params", "id"),
     new("npcs", "id", "npc_initial_buffs", "npc_id"),
     new("npcs", "id", "npc_binding_unit_buffs", "npc_id"),
     new("npcs", "id", "npc_mount_skills", "npc_id"),
     new("npcs", "id", "npc_doodad_bindings", "owner_id", "owner_type", "Npc"),
     new("npcs", "id", "unit_modifiers", "owner_id", "owner_type", "Npc"),
     new("npcs", "id", "unit_reqs", "owner_id", "owner_type", "Npc")], [],
    [new("merchants", "npc_id"), new("merchant_packs", "owner_npc_id"), new("tagged_npcs", "npc_id"),
     new("quest_act_con_accept_npcs", "npc_id"), new("quest_act_con_report_npcs", "npc_id")]))
{
    public override IReadOnlyDictionary<string, FieldDefinition> FieldDefinitions { get; } = new Dictionary<string, FieldDefinition>
    {
        ["npcs.name"] = new(UiText.Get("Npcs.BrowseNpcTemplateNameHelp")),
        ["npcs.level"] = new(UiText.Get("Npcs.BrowseNpcTemplateLevelHelp")),
        ["npcs.char_race_id"] = new(UiText.Get("Npcs.BrowseNpcTemplateRaceHelp"), "enum_char_race"),
        ["npcs.npc_grade_id"] = new(UiText.Get("Npcs.BrowseNpcTemplateDifficultyHelp"), "enum_npc_grade"),
        ["npcs.npc_kind_id"] = new(UiText.Get("Npcs.BrowseNpcTemplateTypeHelp"), "enum_npc_kind"),
        ["npcs.faction_id"] = new(UiText.Get("Npcs.BrowseNpcTemplateFactionHelp"), ReferenceTable: "system_factions"),
        ["npcs.npc_ai_param_id"] = new(UiText.Get("Npcs.BrowseNpcTemplateServerAiHelp"), ReferenceTable: "npc_ai_params"),
        ["npcs.npc_interaction_set_id"] = new(UiText.Get("Npcs.BrowseNpcTemplatePlayerInteractionsHelp"), ReferenceTable: "npc_interaction_sets"),
        ["npc_doodad_bindings.doodad_id"] = new(UiText.Get("Npcs.BrowseNpcTemplateLinkedDoodadHelp"), ReferenceTable: "doodad_almighties")
    };
}
