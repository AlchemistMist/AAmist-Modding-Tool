// Author: AAmistAI
using MistModules.Contracts;

namespace MistModules.Quests.Services;

public sealed partial class QuestsService
{
    public override IReadOnlyDictionary<string, FieldDefinition> FieldDefinitions => QuestFields;
    private static readonly IReadOnlyDictionary<string, FieldDefinition> QuestFields = BuildFields();
    private static Dictionary<string, FieldDefinition> BuildFields()
    {
        var fields = new Dictionary<string, FieldDefinition>
        {
            ["quest_contexts.detail_id"] = new("Quest category of play, such as Main, Daily or Tutorial.", "enum_quest_details",
                Enumerable.Range(1, 16).ToDictionary(i => (long)i, i => KindName(i))),
            ["quest_contexts.level"] = new("Quest level. Used to look up the default XP and copper rewards."),
            ["quest_contexts.degree"] = new("Scales default rewards: 0/1 = 0.5, 2 = 0.75, 3 = 1, 4 = 1.25, higher = 1.5."),
            ["quest_contexts.let_it_done"] = new("Allows early completion and overachievement to affect reward ratios."),
            ["quest_contexts.repeatable"] = new("Whether the quest can be accepted again after completion."),
            ["quest_contexts.category_id"] = new("The quest journal category.", ReferenceTable: "quest_categories"),
            ["quest_components.component_kind_id"] = new("Stage in the quest lifecycle. Acts run within their owning stage.", "enum_quest_component_kinds",
                Enumerable.Range(1, 8).ToDictionary(i => (long)i, i => StageName(i))),
            ["quest_components.next_component"] = new("Stored link to another quest component. This is not a quest ID."),
            ["quest_components.or_unit_reqs"] = new("Yes: any enabled requirement may match. No: all enabled requirements must match."),
            ["quest_components.npc_id"] = new("NPC associated with this quest component.", ReferenceTable: "npcs"),
            ["quest_components.skill_id"] = new("Skill associated with this quest component.", ReferenceTable: "skills"),
            ["quest_components.skill_self"] = new("Whether the component skill targets the quest owner."),
            ["quest_acts.enable"] = new("Disabled acts remain visible in the tool but are skipped by the server."),
            ["quest_acts.act_detail_type"] = new("Handler type used to interpret this act's payload."),
            ["quest_acts.act_detail_id"] = new("ID in the payload table selected by the act's handler type."),
            ["unit_reqs.kind_id"] = new("Requirement type. It determines the meanings of Value1, Value2 and Value3.", "enum_unit_req_kinds",
                new Dictionary<long, string> { [1]="Level", [3]="Race", [4]="Gender", [9]="Equip item", [10]="Own item", [31]="Complete quest context", [32]="Progress quest context", [33]="Ready quest context", [36]="Except complete quest context", [37]="Pre complete quest context", [42]="Mother faction", [72]="Except progress quest context", [73]="Except ready quest context" }),
            ["unit_reqs.value1"] = new("First requirement parameter. For quest-state requirements this is a quest ID; for Mother faction it is a system faction ID; for Level it is the minimum level."),
            ["unit_reqs.value2"] = new("Second requirement parameter. Its meaning depends on Kind. For Level it is the maximum level, with zero meaning no upper limit."),
            ["unit_reqs.value3"] = new("Third requirement parameter, where supported by the selected Kind."),
            ["unit_reqs.enable"] = new("Whether the server evaluates this requirement."),
            ["unit_reqs.display_msg"] = new("Whether this requirement requests a failure message for the player."),
            ["quest_supplies.exp"] = new("Base XP for this level before degree scaling. An explicit enabled XP act replaces this default."),
            ["quest_supplies.copper"] = new("Base copper for this level before degree scaling. An explicit enabled copper act replaces this default."),
            ["quest_context_texts.quest_context_text_kind_id"] = new("Purpose of this quest text.", "enum_quest_context_text_kinds")
        };
        // The dispatch catalog is the module's authoritative list of act payload tables.
        var profile = CreateProfile();
        foreach (var table in profile.Dispatches[0].Tables.Values.Distinct())
        {
            fields[table + ".item_id"] = new("Item used, gathered, supplied or removed by this act.", ReferenceTable: "items");
            fields[table + ".npc_id"] = new("NPC involved in this act.", ReferenceTable: "npcs");
            fields[table + ".quest_monster_group_id"] = new("Shared monster-group definition. Count belongs to this act; changing membership affects all users.", ReferenceTable: "quest_monster_groups");
            fields[table + ".npc_group_id"] = new("NPC group referenced by this act. Inspect its handler before changing group semantics.", ReferenceTable: "quest_monster_groups");
            fields[table + ".doodad_id"] = new("Doodad involved in this act.", ReferenceTable: "doodad_almighties");
            fields[table + ".skill_id"] = new("Skill involved in this act.", ReferenceTable: "skills");
            fields[table + ".count"] = new("Required or supplied quantity for this act.");
            fields[table + ".quest_id"] = new("Quest referenced by this objective.", ReferenceTable: "quest_contexts");
            fields[table + ".quest_context_id"] = new("Quest context referenced by this act. Reward-stage AcceptComponent acts can auto-accept this quest after completion.", ReferenceTable: "quest_contexts");
        }
        fields["quest_act_supply_exps.exp"] = new("Explicit XP awarded by this act. Zero still replaces default quest XP.");
        fields["quest_act_supply_coppers.amount"] = new("Explicit copper awarded by this act. Zero still replaces default copper.");
        return fields;
    }
}
