// Author: AAmistAI
using System.Collections.Concurrent;
using System.Globalization;
using MistCore.Localisation;
using MistModules.Contracts;

namespace MistModules.Quests.Services;

public sealed partial class QuestsService
{
    public override IReadOnlyDictionary<string, FieldDefinition> FieldDefinitions =>
        FieldsByCulture.GetOrAdd(CultureInfo.CurrentUICulture.Name, static _ => BuildFields());
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, FieldDefinition>> FieldsByCulture = new(StringComparer.Ordinal);
    private static Dictionary<string, FieldDefinition> BuildFields()
    {
        var fields = new Dictionary<string, FieldDefinition>
        {
            ["quest_contexts.detail_id"] = new(UiText.Get("Quests.FieldHintQuestPlayKind"), "enum_quest_details",
                Enumerable.Range(1, 16).ToDictionary(i => (long)i, i => KindName(i))),
            ["quest_contexts.level"] = new(UiText.Get("Quests.FieldHintQuestLevelRewards")),
            ["quest_contexts.degree"] = new(UiText.Get("Quests.FieldHintQuestRewardDegree")),
            ["quest_contexts.let_it_done"] = new(UiText.Get("Quests.FieldHintEarlyCompletion")),
            ["quest_contexts.repeatable"] = new(UiText.Get("Quests.FieldHintQuestRepeatable")),
            ["quest_contexts.category_id"] = new(UiText.Get("Quests.FieldHintQuestJournalCategory"), ReferenceTable: "quest_categories"),
            ["quest_components.component_kind_id"] = new(UiText.Get("Quests.FieldHintQuestStageLifecycle"), "enum_quest_component_kinds",
                Enumerable.Range(1, 8).ToDictionary(i => (long)i, i => StageName(i))),
            ["quest_components.next_component"] = new(UiText.Get("Quests.FieldHintQuestNextComponent")),
            ["quest_components.or_unit_reqs"] = new(UiText.Get("Quests.FieldHintQuestMatchAnyRequirement")),
            ["quest_components.npc_id"] = new(UiText.Get("Quests.FieldHintQuestComponentNpc"), ReferenceTable: "npcs"),
            ["quest_components.skill_id"] = new(UiText.Get("Quests.FieldHintQuestComponentSkill"), ReferenceTable: "skills"),
            ["quest_components.skill_self"] = new(UiText.Get("Quests.FieldHintQuestComponentSelfTarget")),
            ["quest_acts.enable"] = new(UiText.Get("Quests.FieldHintQuestActEnabled")),
            ["quest_acts.act_detail_type"] = new(UiText.Get("Quests.FieldHintQuestActHandlerType")),
            ["quest_acts.act_detail_id"] = new(UiText.Get("Quests.FieldHintQuestActPayloadId")),
            ["unit_reqs.kind_id"] = new(UiText.Get("Quests.FieldHintQuestRequirementKind"), "enum_unit_req_kinds",
                new Dictionary<long, string> { [1]=UiText.Get("Common.Level"), [3]=UiText.Get("Quests.RequirementKindRace"), [4]=UiText.Get("Quests.RequirementKindGender"), [9]=UiText.Get("Quests.RequirementKindEquipItem"), [10]=UiText.Get("Quests.RequirementKindOwnItem"), [31]=UiText.Get("Quests.RequirementKindCompleteQuestContext"), [32]=UiText.Get("Quests.RequirementKindProgressQuestContext"), [33]=UiText.Get("Quests.RequirementKindReadyQuestContext"), [36]=UiText.Get("Quests.RequirementKindExceptCompleteQuestContext"), [37]=UiText.Get("Quests.RequirementKindPreCompleteQuestContext"), [42]=UiText.Get("Quests.RequirementKindMotherFaction"), [72]=UiText.Get("Quests.RequirementKindExceptProgressQuestContext"), [73]=UiText.Get("Quests.RequirementKindExceptReadyQuestContext") }),
            ["unit_reqs.value1"] = new(UiText.Get("Quests.FieldHintQuestRequirementFirst")),
            ["unit_reqs.value2"] = new(UiText.Get("Quests.FieldHintQuestRequirementSecond")),
            ["unit_reqs.value3"] = new(UiText.Get("Quests.FieldHintQuestRequirementThird")),
            ["unit_reqs.enable"] = new(UiText.Get("Quests.FieldHintQuestRequirementEnabled")),
            ["unit_reqs.display_msg"] = new(UiText.Get("Quests.FieldHintQuestRequirementFailureMessage")),
            ["quest_supplies.exp"] = new(UiText.Get("Quests.FieldHintQuestSupplyDefaultXp")),
            ["quest_supplies.copper"] = new(UiText.Get("Quests.FieldHintQuestSupplyDefaultCopper")),
            ["quest_context_texts.quest_context_text_kind_id"] = new(UiText.Get("Quests.FieldHintQuestTextPurpose"), "enum_quest_context_text_kinds")
        };
        // The dispatch catalog is the module's authoritative list of act payload tables.
        var profile = CreateProfile();
        foreach (var table in profile.Dispatches[0].Tables.Values.Distinct())
        {
            fields[table + ".item_id"] = new(UiText.Get("Quests.FieldHintQuestActItem"), ReferenceTable: "items");
            fields[table + ".npc_id"] = new(UiText.Get("Quests.FieldHintQuestActNpc"), ReferenceTable: "npcs");
            fields[table + ".quest_monster_group_id"] = new(UiText.Get("Quests.FieldHintQuestActMonsterGroup"), ReferenceTable: "quest_monster_groups");
            fields[table + ".npc_group_id"] = new(UiText.Get("Quests.FieldHintQuestActNpcGroup"), ReferenceTable: "quest_monster_groups");
            fields[table + ".doodad_id"] = new(UiText.Get("Quests.FieldHintQuestActDoodad"), ReferenceTable: "doodad_almighties");
            fields[table + ".skill_id"] = new(UiText.Get("Quests.FieldHintQuestActSkill"), ReferenceTable: "skills");
            fields[table + ".count"] = new(UiText.Get("Quests.FieldHintQuestActCount"));
            fields[table + ".quest_id"] = new(UiText.Get("Quests.FieldHintQuestActReferencedQuest"), ReferenceTable: "quest_contexts");
            fields[table + ".quest_context_id"] = new(UiText.Get("Quests.FieldHintQuestActContextReference"), ReferenceTable: "quest_contexts");
        }
        fields["quest_act_supply_exps.exp"] = new(UiText.Get("Quests.FieldHintQuestExplicitXp"));
        fields["quest_act_supply_coppers.amount"] = new(UiText.Get("Quests.FieldHintQuestExplicitCopper"));
        return fields;
    }
}
