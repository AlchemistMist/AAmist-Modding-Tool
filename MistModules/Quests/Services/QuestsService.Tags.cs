// Author: AAmistAI
using MistCore.Localisation;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game.Editing;

namespace MistModules.Quests.Services;

public sealed record QuestTag(string Id, string LabelKey)
{
    public string Label => UiText.Get(LabelKey);
}
public sealed record QuestActivityDefinition(string Type, long Stage, bool Enabled, bool PayloadExists,
    long NpcKills = 0, long PlayerKills = 0, string Interaction = "");
public sealed record QuestEditorSearchRow(long Id, string Name, long Level, string Tags, string DiagnosticText);
public sealed record QuestEditorSearchPage(List<QuestEditorSearchRow> Rows, long Total);

/// <summary>Definition labels only. A turn-in is not a Talk objective; inventory counts do not prove acquisition.</summary>
public static class QuestTagRules
{
    public static IReadOnlyList<QuestTag> Options { get; } = [
        new("kill", "Quests.TagKill"), new("collect", "Quests.TagCollect"), new("talk", "Quests.TagTalkObjective"),
        new("gather", "Quests.TagGatheringInteraction"), new("craft", "Quests.TagCraft"), new("interact", "Quests.TagInteract"),
        new("use", "Quests.TagUseItem"), new("travel", "Quests.TagTravel"), new("complete", "Quests.TagCompleteQuests"),
        new("pvp", "Quests.TagPvp"), new("cinema", "Quests.TagCinematicObjective"), new("cinema-reference", "Quests.TagCinemaReference"),
        new("combat", "Quests.TagCombat"), new("labor", "Quests.TagSpendLabor"), new("aggro", "Quests.TagAggro"),
        new("progression", "Quests.TagProgression"), new("points", "Quests.TagEarnPoints"), new("upgrade", "Quests.TagUpgrade"),
        new("trade", "Quests.TagTrade"), new("other", "Quests.TagOtherObjective"), new("unclassified", "Quests.TagUnclassified"),
        new("timed", "Quests.TagTimed"), new("mixed", "Quests.TagMixedActivities"), new("runtime-review", "Quests.TagRuntimeReview")];
    private static readonly HashSet<string> UnverifiedHandlers = ["QuestActCheckGuard", "QuestActConFail", "QuestActObjCondition", "QuestActObjEffectFire", "QuestActObjItemGroupGather", "QuestActObjSendMail", "QuestActObjZoneNpcTalk", "QuestActObjZoneQuestComplete", "QuestActSupplyAaPoint", "QuestActSupplyInteraction", "QuestActSupplySkill", "QuestActConAcceptLevelRange", "QuestActConAcceptNpcGroup", "QuestActConReportNpcGroup", "QuestActObjConquestWar", "QuestActObjFactionCompetition", "QuestActObjInviteTeamFaction", "QuestActObjMonsterContrGroupHunt", "QuestActObjMonsterContrHunt", "QuestActObjSellBackpackGood", "QuestActSupplyActability", "QuestActSupplyFactionChange", "QuestActSupplyLeadershipPoint", "QuestActSupplyLocalLp", "QuestActSupplyRankedItem", "QuestActSupplyResidentCharge", "QuestActSupplyResidentPoint", "QuestActSupplyResultRankedItem"];
    public static string? SupportWarning(string type) => UnverifiedHandlers.Contains(type) ? UiText.Get("Quests.UnsupportedQuestActHandlerWarning") : null;
    private static readonly HashSet<string> GatheringActions = ["cutdown", "harvest", "dig_mine", "shearing", "butcher", "mow", "skin_off", "crystal_collect", "treeproduct_collect", "dairy_collect", "fiber_collect", "ore_mine", "rock_mine", "medicalingredient_mine", "fruit_pick", "dyeingredient_collect", "crop_harvest", "seed_collect", "cereal_harvest", "soil_collect", "spice_collect", "plant_collect"];
    public static string Label(string id) => Options.FirstOrDefault(t => t.Id == id)?.Label ?? id;
    public static IReadOnlyList<string> Classify(IEnumerable<QuestActivityDefinition> definitions, bool cinemaReference = false)
    {
        definitions = definitions.ToArray();
        var tags = new HashSet<string>();
        foreach (var a in definitions.Where(a => a.Enabled && a.PayloadExists))
        {
            if (a.Type == "QuestActCheckTimer") tags.Add("timed");
            if (a.Stage is not (1 or 4)) continue;
            var tag = a.Type switch
            {
                "QuestActObjMonsterHunt" or "QuestActObjMonsterGroupHunt" or "QuestActObjNpcKill"
                    or "QuestActObjMonsterContrHunt" or "QuestActObjMonsterContrGroupHunt" or "QuestActObjZoneMonsterHunt" => "kill",
                "QuestActObjZoneKill" => a.NpcKills > 0 && a.PlayerKills == 0 ? "kill" : a.PlayerKills > 0 && a.NpcKills == 0 ? "pvp" : "combat",
                "QuestActObjPcKill" => "pvp",
                "QuestActObjItemGather" or "QuestActObjItemGroupGather" => "collect",
                "QuestActObjTalk" or "QuestActObjTalkNpcGroup" => "talk",
                "QuestActObjCraft" => "craft",
                "QuestActObjCinema" => "cinema",
                "QuestActObjInteraction" => GatheringActions.Contains(a.Interaction) ? "gather" : "interact",
                "QuestActObjDoodadPhaseCheck" or "QuestActObjEffectFire" or "QuestActObjExpressFire" => "interact",
                "QuestActObjItemUse" or "QuestActObjItemGroupUse" => "use",
                "QuestActObjSphere" or "QuestActObjDistance" => "travel",
                "QuestActObjCompleteQuest" or "QuestActObjCompleteQuestGroup" => "complete",
                "QuestActObjLaborPower" => "labor",
                "QuestActObjAggro" => "aggro",
                "QuestActObjLevel" or "QuestActObjAbilityLevel" or "QuestActObjMateLevel" => "progression",
                "QuestActObjGainExpPoint" or "QuestActObjGainHonorPoint" or "QuestActObjGainLivingPoint" => "points",
                "QuestActObjEnchantScaleCount" or "QuestActObjConsumeEvolvingMaterial" => "upgrade",
                "QuestActObjSellBackpackGood" => "trade",
                "QuestActObjCondition" or "QuestActObjConquestWar" or "QuestActObjFactionCompetition" or "QuestActObjInviteTeamFaction" => "other",
                _ => null
            };
            if (tag != null) tags.Add(tag);
        }
        var activities = tags.Count(t => t is not ("timed" or "cinema-reference"));
        if (activities > 1) tags.Add("mixed");
        if (activities == 0) tags.Add("unclassified");
        if (cinemaReference) tags.Add("cinema-reference");
        if (definitions.Any(a => a.Enabled && (!a.PayloadExists || SupportWarning(a.Type) != null))) tags.Add("runtime-review");
        return tags.OrderBy(t => t, StringComparer.Ordinal).ToArray();
    }
}

public sealed partial class QuestsService
{
    public IReadOnlyDictionary<long, IReadOnlyList<string>> GetTagIndex()
    {
        using var c = _database.OpenConnection(); using var tx = c.BeginTransaction(deferred: true);
        HashSet<string> Columns(string table)
        {
            using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = $"PRAGMA table_info(\"{table.Replace("\"", "\"\"")}\")";
            using var r = cmd.ExecuteReader(); var result = new HashSet<string>(); while (r.Read()) result.Add(r.GetString(1)); return result;
        }
        var defs = new Dictionary<long, List<QuestActivityDefinition>>();
        using (var ids = c.CreateCommand())
        {
            ids.Transaction = tx; ids.CommandText = "SELECT id FROM quest_contexts";
            using var reader = ids.ExecuteReader(); while (reader.Read()) defs[reader.GetInt64(0)] = [];
        }
        var interactions = new Dictionary<long, string>();
        if (Columns("enum_world_interactions").IsSupersetOf(["id", "name"]))
        {
            using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = "SELECT id,name FROM enum_world_interactions";
            using var reader = cmd.ExecuteReader(); while (reader.Read()) interactions[reader.GetInt64(0)] = reader.GetString(1);
        }
        var cinema = new HashSet<long>();
        if (!Columns("quest_components").IsSupersetOf(["id", "quest_context_id", "component_kind_id"]) ||
            !Columns("quest_acts").IsSupersetOf(["quest_component_id", "act_detail_type", "act_detail_id"])) return new Dictionary<long, IReadOnlyList<string>>();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT DISTINCT quest_context_id FROM quest_components" + (Columns("quest_components").Contains("cinema_id") ? " WHERE cinema_id>0" : " WHERE 0");
            using var r = cmd.ExecuteReader(); while (r.Read()) cinema.Add(r.GetInt64(0));
        }
        var enabledColumn = Columns("quest_acts").Contains("enable") ? "a.enable" : "'t'";
        foreach (var (type, target) in Profile.Dispatches[0].Tables)
        {
            if (!type.StartsWith("QuestActObj", StringComparison.Ordinal) && type != "QuestActCheckTimer" && QuestTagRules.SupportWarning(type) == null) continue;
            var cols = Columns(target); if (!cols.Contains("id")) continue;
            using var cmd = c.CreateCommand(); cmd.Transaction = tx;
            string Col(string col) => cols.Contains(col) ? "COALESCE(p." + col + ",0)" : "0";
            cmd.CommandText = $"SELECT cp.quest_context_id,cp.component_kind_id,{enabledColumn},p.id,{Col("count_npc")},{Col("count_pk")},{Col("wi_id")} "
                + $"FROM quest_acts a JOIN quest_components cp ON cp.id=a.quest_component_id LEFT JOIN \"{target}\" p ON p.id=a.act_detail_id WHERE a.act_detail_type=$type";
            cmd.Parameters.AddWithValue("$type", type);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0); if (!defs.TryGetValue(id, out var list)) defs[id] = list = [];
                var flag = EntityValue.Format(r.IsDBNull(2) ? null : r.GetValue(2)).ToLowerInvariant() is "t" or "true" or "1";
                var wi = interactions.GetValueOrDefault(r.GetInt64(6)) ?? "";
                list.Add(new(type, r.GetInt64(1), flag, !r.IsDBNull(3), r.GetInt64(4), r.GetInt64(5), wi));
            }
        }
        var result = defs.Keys.Union(cinema).ToDictionary(id => id, id => QuestTagRules.Classify(defs.GetValueOrDefault(id) ?? [], cinema.Contains(id)));
        tx.Commit(); return result;
    }
    public QuestEditorSearchPage SearchEditor(string query, long? after = null, bool includeTotal = true)
    {
        var page = Search(query, after, includeTotal); var tags = GetTagIndex();
        var levels = new Dictionary<long, long>();
        if (page.Rows.Count > 0)
        {
            using var c = _database.OpenConnection(); using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT id,COALESCE(level,0) FROM quest_contexts WHERE id IN (" + string.Join(",", page.Rows.Select(r => r.Id)) + ")";
            using var reader = cmd.ExecuteReader(); while (reader.Read()) levels[reader.GetInt64(0)] = reader.GetInt64(1);
        }
        return new(page.Rows.Select(r => new QuestEditorSearchRow(r.Id, r.Name, levels.GetValueOrDefault(r.Id),
            string.Join(" · ", (tags.GetValueOrDefault(r.Id) ?? []).Select(QuestTagRules.Label)), r.DiagnosticText)).ToList(), page.Total);
    }
}
