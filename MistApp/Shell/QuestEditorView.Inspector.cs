// Author: AAmistAI
using MistCore.Localisation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MistCore.Db.Game.Editing;
using MistModules.Quests.Services;
using MistUi.Information;

namespace MistApp.Shell;

public partial class QuestEditorView
{
    private EntityRecord? Payload(QuestDraft draft, EntityRecord act)
    {
        var type = EntityValue.Format(act.Values.GetValueOrDefault("act_detail_type"));
        return _service.Profile.Dispatches[0].Tables.TryGetValue(type, out var table) ? draft.Records.FirstOrDefault(r => r.Table == table && r.Id == EntityValue.Number(act, "act_detail_id")) : null;
    }
    private string PayloadSummary(EntityRecord row)
    {
        using var info = _service.OpenInformation();
        foreach (var (col, table) in new[] { ("quest_monster_group_id", "quest_monster_groups"), ("npc_id", "npcs"), ("item_id", "items") })
            if (EntityValue.Number(row, col) is var id && id > 0) return info.Resolve(new(table, id)).Name + (row.Values.ContainsKey("count") ? $" × {EntityValue.Number(row, "count")}" : "");
        if (row.Values.ContainsKey("exp")) return UiText.Format("Quests.XpValue", EntityValue.Number(row, "exp"));
        if (row.Values.ContainsKey("amount")) return Money(EntityValue.Number(row, "amount"));
        if (row.Values.ContainsKey("limit_time")) return UiText.Format("Quests.TimerExpirySummary", EntityValue.Number(row, "limit_time") / 1000d);
        return row.Label;
    }
    private void ShowRecord(EntityRecord row)
    {
        _record = row; _commitFields.Clear(); Inspector.Children.Clear();
        var draft = Current!;
        AddText(Inspector, row.Table == "quest_contexts" ? UiText.Get("Quests.QuestSettingsHeading") : row.Label, true);
        if (row.Table == "quest_components")
        {
            foreach (var requirement in draft.Records.Where(r => r.Table == "unit_reqs" && EntityValue.Number(r, "owner_id") == row.Id).ToArray())
            {
                var show = new Button { Content = QuestsService.DisplayLinkKind(QuestsService.RequirementState(EntityValue.Number(requirement, "kind_id"))) + $" #{EntityValue.Number(requirement, "value1")}", Margin = new Thickness(0, 3, 0, 3) };
                show.Click += (_, _) => { if (CommitFields()) ShowRecord(requirement); }; Inspector.Children.Add(show);
            }
            foreach (var text in draft.Records.Where(r => r.Table == "quest_component_texts" && EntityValue.Number(r, "quest_component_id") == row.Id))
            {
                var button = new Button { Content = UiText.Format("Quests.EditQuestStageTextButton", text.Id), Margin = new Thickness(0, 3, 0, 3) };
                button.Click += (_, _) => { if (CommitFields()) ShowRecord(text); }; Inspector.Children.Add(button);
            }
        }
        var editRows = new List<EntityRecord> { row };
        if (row.Table == "quest_acts")
        {
            if (QuestTagRules.SupportWarning(EntityValue.Format(row.Values.GetValueOrDefault("act_detail_type"))) is { } warning) AddText(Inspector, warning);
            if (Payload(draft, row) is { } payload) editRows.Add(payload); else AddText(Inspector, UiText.Get("Quests.MissingPayloadInspectBrowseHint"));
            var local = new Button { Content = UiText.Get("Quests.MakeLocalActCopyButton"), ToolTip = UiText.Get("Quests.MakeLocalActCopyHint"), Margin = new Thickness(0, 5, 0, 5) };
            local.Click += (_, _) => Mutate(() => _service.MakeActLocal(_workspace, draft, row)); Inspector.Children.Add(local);
            var remove = new Button { Content = UiText.Get("Quests.RemoveQuestActButton"), Margin = new Thickness(0, 3, 0, 5) }; remove.Click += (_, _) => Mutate(() => _service.RemoveAct(draft, row)); Inspector.Children.Add(remove);
        }
        if (row.Table == "quest_contexts")
            foreach (var text in draft.Records.Where(r => r.Table == "quest_context_texts" || r.Table == "localized_texts" && EntityValue.Format(r.Values.GetValueOrDefault("tbl_name")) == "quest_contexts"))
            {
                var button = new Button { Content = UiText.Format("Quests.EditQuestTextOrTranslationButton", text.Id), Margin = new Thickness(0, 3, 0, 3) };
                button.Click += (_, _) => { if (CommitFields()) ShowRecord(text); }; Inspector.Children.Add(button);
            }
        var presentations = _service.GetFieldPresentations(new(draft.Id, "", editRows, []));
        foreach (var record in editRows)
        {
            var shared = _service.Profile.Dispatches[0].Tables.Values.Contains(record.Table) && _service.IsSharedPayload(record);
            if (shared) AddText(Inspector, UiText.Get("Quests.SharedPayloadEditHint"));
            foreach (var col in record.Columns.Where(col => !_service.IsDraftFieldReadOnly(draft, record, col)))
            {
                AddText(Inspector, col.Name switch { "detail_id" => UiText.Get("Quests.QuestKindFilterLabel"), "degree" => UiText.Get("Quests.RewardDegreeField"), "selective" => UiText.Get("Quests.AnyProgressComponentField"), "let_it_done" => UiText.Get("Quests.EarlyCompletionOverachievementField"), "or_unit_reqs" => UiText.Get("Quests.MatchAnyConditionField"), "quest_monster_group_id" => UiText.Get("Quests.MonsterGroupField"), "limit_time" => UiText.Get("Quests.TimeLimitMillisecondsField"), _ => QuestsService.InfoLabel(col.Name) });
                var value = record.Values.GetValueOrDefault(col.Name);
                var nullable = new CheckBox { Content = "NULL", IsChecked = value is null, IsEnabled = !col.NotNull && !shared, Margin = new Thickness(0, 0, 0, 4) };
                FrameworkElement input; Func<string> text;
                var presentation = presentations.GetValueOrDefault(record.Table + "." + col.Name);
                if (presentation?.Definition.EnumTable != null)
                {
                    var picker = new EnumPicker { Options = presentation.Options, Value = EntityValue.Format(value), IsEnabled = !shared };
                    input = picker; text = () => picker.Value;
                }
                else if (col.Type.Contains("bool", StringComparison.OrdinalIgnoreCase) || col.Name == "enable" || col.Name == "or_unit_reqs")
                {
                    var check = new CheckBox { Content = UiText.Get("Quests.EnabledField"), IsChecked = QuestsService.Flag(value), IsEnabled = !shared }; input = check;
                    text = () => col.Type.Contains("int", StringComparison.OrdinalIgnoreCase) ? check.IsChecked == true ? "1" : "0" : check.IsChecked == true ? "t" : "f";
                }
                else
                {
                    var box = new TextBox { Text = EntityValue.Format(value), AcceptsReturn = col.Name is "text" or "en_us", TextWrapping = TextWrapping.Wrap, MinHeight = col.Name is "text" or "en_us" ? 60 : 0, IsReadOnly = shared };
                    input = box; text = () => box.Text;
                }
                input.Margin = new Thickness(0, 0, 0, 3); input.ToolTip = presentation?.Definition.Description;
                Inspector.Children.Add(input); if (!col.NotNull) Inspector.Children.Add(nullable);
                if (input is TextBox edit) edit.TextChanged += (_, _) => nullable.IsChecked = false;
                else if (input is EnumPicker enumPicker) enumPicker.SelectionChanged += (_, _) => nullable.IsChecked = false;
                else if (input is CheckBox boolean) boolean.Click += (_, _) => nullable.IsChecked = false;
                bool Commit()
                {
                    if (shared) return true;
                    var next = text(); var isNull = nullable.IsChecked == true;
                    var previous = record.Values.GetValueOrDefault(col.Name);
                    if ((previous is null) == isNull && (isNull || EntityValue.Format(previous) == next)) return true;
                    var before = _workspace.Serialize();
                    try { _service.SetField(draft, record, col, next, isNull); _service.SynchronizeDraftLinks(_workspace, draft); UpdateDraftLabels(); RefreshConnections();
                        if (col.Name is "component_kind_id" or "selective" or "or_unit_reqs") RefreshDetail(true);
                        _undo.Push(before); _redo.Clear(); ApplyButton.IsEnabled = _workspace.Dirty; UpdateRewardNumbers(); return true; }
                    catch (Exception ex) { Say(ex.Message); return false; }
                }
                _commitFields.Add(Commit);
                input.LostKeyboardFocus += (_, _) => Commit();
                var referenceTable = presentation?.Definition.ReferenceTable;
                if (record.Table == "unit_reqs" && col.Name == "value1" && EntityValue.Number(record, "kind_id") is 31 or 32 or 33 or 36 or 37 or 72 or 73) referenceTable = "quest_contexts";
                if (referenceTable is { } table)
                {
                    var reference = new Button { Content = UiText.Format("Quests.ChooseReferenceWindowTitle", QuestsService.ReferenceTableLabel(table)), Margin = new Thickness(0, 0, 0, 6), IsEnabled = !shared };
                    if (long.TryParse(EntityValue.Format(value), out var refId) && refId > 0)
                    {
                        using var reader = _service.OpenInformation(); var info = reader.Resolve(new(table, refId)); reference.Content = UiText.Format("Quests.ChangeExistingReferenceButton", info.Name);
                    }
                    reference.Click += (_, _) =>
                    {
                        if (!CommitFields()) return;
                        var dialog = new QuestReferenceWindow(_service, table) { Owner = Window.GetWindow(this) };
                        if (dialog.ShowDialog() == true && dialog.SelectedId is { } chosen)
                            Mutate(() => _service.SetField(draft, record, col, chosen.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    };
                    Inspector.Children.Add(reference);
                    if (table == "quest_monster_groups" && long.TryParse(EntityValue.Format(value), out var group))
                    {
                        using var reader = _service.OpenInformation();
                        foreach (var npc in _service.MonsterGroupMembers(group)) AddText(Inspector, "  " + reader.Resolve(new("npcs", npc)).Name + $"  #{npc}");
                    }
                }
            }
        }
    }
    private void RenderRewards()
    {
        Rewards.Children.Clear(); _rewardDefaults.Clear(); _rewardButtons.Clear(); if (Current is not { } draft) return;
        var root = draft.Records.First(r => r.Table == "quest_contexts" && r.Id == draft.Id);
        var defaults = _service.StandardReward(EntityValue.Number(root, "level"), EntityValue.Number(root, "degree"));
        var bar = new WrapPanel(); AddText(Rewards, UiText.Get("Quests.RewardsHeading"), true);
        foreach (var (type, amount, label) in new[] { ("QuestActSupplyExp", defaults.Xp, UiText.Get("Quests.XpLabel")), ("QuestActSupplyCopper", defaults.Copper, UiText.Get("Quests.MoneyLabel")) })
        {
            var explicitActs = draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type")) == type && Payload(draft, r) != null).ToArray();
            var standard = new TextBlock { Text = UiText.Format("Quests.StandardRewardValue", label, amount is null ? UiText.Get("Quests.UnavailableRewardValue") : type == "QuestActSupplyExp" ? UiText.Format("Quests.RewardNumber", amount) : Money(amount.Value)), Margin = new Thickness(0, 3, 18, 3) };
            standard.SetResourceReference(TextBlock.ForegroundProperty, explicitActs.Length > 0 ? "Theme.TextDim" : "Theme.Text");
            if (explicitActs.Length > 0) standard.TextDecorations = TextDecorations.Strikethrough;
            bar.Children.Add(standard);
            _rewardDefaults[type] = standard;
            foreach (var a in explicitActs)
            {
                var button = new Button { Content = UiText.Format("Quests.ExplicitRewardValue", label, PayloadSummary(Payload(draft, a)!), ""), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 8, 3) };
                button.Click += (_, _) => { if (CommitFields()) ShowRecord(a); }; bar.Children.Add(button);
                _rewardButtons[a.Id] = button;
            }
            var add = new Button { Content = "+ " + label, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 12, 3) };
            add.Click += (_, _) => { EntityRecord? created = null; Mutate(() => { var owner = draft.Records.FirstOrDefault(r => r.Table == "quest_components" && EntityValue.Number(r, "component_kind_id") == 8) ?? _service.AddComponent(_workspace, draft, 8); created = _service.AddAct(_workspace, draft, owner.Id, type); }); ShowCreated(created); }; bar.Children.Add(add);
        }
        Rewards.Children.Add(bar);
        using var information = _service.OpenInformation();
        foreach (var a in draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type")) is "QuestActSupplyItem" or "QuestActSupplySelectiveItem"))
        {
            if (Payload(draft, a) is not { } payload) continue;
            var item = information.Resolve(new("items", EntityValue.Number(payload, "item_id")));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (_icons?.Load(item.Icon) is { } bitmap) row.Children.Add(new Image { Source = MistModules.Items.Layout.DdsBitmap.Create(bitmap), Width = 22, Height = 22, Margin = new Thickness(0, 0, 6, 0) });
            var component = draft.Records.First(r => r.Table == "quest_components" && r.Id == EntityValue.Number(a, "quest_component_id"));
            row.Children.Add(new TextBlock
            {
                Text = UiText.Format("Quests.QuestItemRewardSummary", item.Name, EntityValue.Number(payload, "count"),
                    QuestsService.StageName(EntityValue.Number(component, "component_kind_id")),
                    EntityValue.Format(a.Values["act_detail_type"]) == "QuestActSupplySelectiveItem" ? UiText.Get("Quests.SelectiveRewardSuffix") : "",
                    QuestsService.Flag(a.Values.GetValueOrDefault("enable")) ? "" : UiText.Get("Quests.DisabledSuffix")),
                VerticalAlignment = VerticalAlignment.Center
            });
            var button = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(0, 3, 0, 0) };
            button.Click += (_, _) => { if (CommitFields()) ShowRecord(a); }; Rewards.Children.Add(button);
        }
        UpdateRewardNumbers();
    }
    private void UpdateRewardNumbers()
    {
        if (Current is not { } draft) return;
        var root = draft.Records.First(r => r.Table == "quest_contexts" && r.Id == draft.Id);
        var defaults = _service.StandardReward(EntityValue.Number(root, "level"), EntityValue.Number(root, "degree"));
        foreach (var (type, standard) in _rewardDefaults)
        {
            var acts = draft.Records.Where(r => r.Table == "quest_acts" && EntityValue.Format(r.Values.GetValueOrDefault("act_detail_type")) == type && Payload(draft, r) != null).ToArray();
            var replaced = acts.Any(a => QuestsService.Flag(a.Values.GetValueOrDefault("enable")));
            var amount = type == "QuestActSupplyExp" ? defaults.Xp : defaults.Copper;
            standard.Text = UiText.Format("Quests.StandardRewardValue", type == "QuestActSupplyExp" ? UiText.Get("Quests.XpLabel") : UiText.Get("Quests.MoneySentenceLabel"), amount is null ? UiText.Get("Quests.UnavailableRewardValue") : type == "QuestActSupplyExp" ? UiText.Format("Quests.RewardNumber", amount) : Money(amount.Value));
            standard.SetResourceReference(TextBlock.ForegroundProperty, replaced ? "Theme.TextDim" : "Theme.Text");
            standard.TextDecorations = replaced ? TextDecorations.Strikethrough : null;
            foreach (var a in acts) if (_rewardButtons.TryGetValue(a.Id, out var button)) button.Content = UiText.Format("Quests.ExplicitRewardValue", UiText.Get(type == "QuestActSupplyExp" ? "Quests.XpLabel" : "Quests.MoneySentenceLabel"),
                PayloadSummary(Payload(draft, a)!), QuestsService.Flag(a.Values.GetValueOrDefault("enable")) ? "" : UiText.Get("Quests.DisabledSuffix"));
        }
    }
    private static void AddText(Panel parent, string value, bool heading = false) => parent.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, heading ? 5 : 3, 0, 5) });
    private static string Money(long copper) => UiText.Format("Quests.MoneyDenominationValue", copper / 10000, copper % 10000 / 100, copper % 100);
    private static string ActTitle(string type) => QuestsService.ActDisplayName(type);
}
