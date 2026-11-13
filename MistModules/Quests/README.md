# Quests

## Native Editor mode

Editor is available in both the data window and the map window. Nodify 7.3.0 provides the WPF canvases; the geographic map renderer remains separate. Quest-chain membership is an editor workspace concept, not a new database chain-name field.

The search has ID, level, name and activity-tag columns, with ALL/ANY tag filters applied before counting and paging. It loads 500 matching rows per scroll batch. Browse and Quest Info also expose these filters. Tags are computed from live enabled definitions and available payloads, not from the audit exports. Kill, collect, gather and talk objectives remain distinct. Starting or reporting to an NPC alone does not classify a quest as a talk objective. Cinematic-reference and runtime-review labels are evidence flags, not guarantees of a cinematic quest or working server handler.

Add a quest and its connected set, move boxes, select a quest, and inspect its component/act canvas. Disconnecting a relationship never removes a quest from the workspace. Drag Completed to Requires to create a Completed requirement on a Start component; multiple Start components require an explicit choice. Reconnect cancellation keeps the original relationship. Other existing requirement kinds and Reward auto-accept relationships remain visible. Component/act wires describe ownership, stored links and stages, not arbitrary execution routing. Moving them does not change server stage order. Empty Fail/Drop sections are omitted; actual failure components and timer-triggered failure remain visible.

The inspector edits typed definitions, with reference searches and NPC-group member inspection. Shared act payloads require a local copy before editing. Rewards show compact standard XP/money values, greyed and struck through when enabled explicit values replace them, including explicit zero. Item rewards use existing DDS icons. Dedicated coin/XP image assets remain UI polish work.

New quests and detached clones remain drafts until Apply database changes. Detached clones remap owned records and localization, remove quest-state prerequisites and Reward auto-accepts, retain shared NPC/item/group references, and retain other external quest objectives. Unknown payload ownership blocks cloning rather than silently dropping data. IDs are allocated optimistically; concurrent collisions and stale originals reject the whole save transaction. No partial database save is intended.

Save workspace stores draft records, disconnected boxes and both canvas layouts in a local JSON file. The data-window session also captures editor state. Use an explicit workspace file for a portable map-window draft. Undo/redo includes layout and relationship edits. Closing with unapplied changes uses the draft guard. The editor does not apply changes automatically.

Focused tests cover real-schema reads using a disposable database backup, cloning, localization, tags and paging, transactional rejection, disconnected membership, native Nodify command bindings and map-host integration. Development checks do not write the installed game database.

## Existing reference modes

Search the app game database by quest ID or name, with category and kind filters. Search applies the selected filters; scrolling retains those applied filters and loads another 500 results. Each mode keeps its own search, filters and selected quest across switches and workspace restores.

Browse retains the schema-based definition editor. Its relationship tree includes quest contexts, category, text and English localization, stage components, unit requirements, acts and their typed payloads, and level-based default supplies. Missing tables and unknown behaviors appear in the relationship notes. Disabled acts remain visible for inspection; the server skips them when loading enabled acts.

Quest Info is a read-only reference. It shows quest details, localized quest and component text, required quests with their required state, rewards and XP, and numbered acts grouped under their component stages. NPCs, doodads, items, skills and quest references show their names and IDs. Item and skill references load DDS icons through the existing asset loader. Component and act details can be expanded to inspect additional fields. Selective item rewards remain separate choices and disabled definitions are labelled.

Default XP and copper follow the inspected test-code `Quest.cs` reward rules: level-based supplies scale by degree (0/1: 0.5, 2: 0.75, 3: 1, 4: 1.25, other: 1.5), truncating to integers. Enabled explicit XP/copper acts with available payloads replace only their own default reward type, including explicit zero values. Quest Info displays definition values rather than predicting character-dependent early completion, overachievement or server-rate adjustments. Quest prerequisites follow `UnitReqs.cs` kinds 31-33, 36-37 and 72-73; their stage and OR/AND component setting remain visible.

Quest kinds use `quest_contexts.detail_id`, following the `QuestDetail` enum in `E:/_Mist_Server/Mist-Server-code/test-code/AAEmu.Game/Models/Game/Quests/Static/QuestDetail.cs`. Stage names follow `QuestComponentKind` in the same directory. `Services/dispatch.json` maps act types to tables: 78 mappings come from `QuestManager.cs`; 17 additional catalog mappings were verified against the app database. These additional definitions are shown even when the inspected server does not implement their handlers.

This view shows database definitions, including tutorial and hidden quests, rather than a character's active quest state. The server may exclude tutorial contexts or hold unsupported objectives open. `next_component` is displayed as stored; the stage summary orders by component kind and ID, matching the server load order.

Shared information support lives in Contracts (`FieldDefinition`, `EnumOption`, `IEntityNavigationContent`), MistCore (`GameInformationReader`, `GameTextFormatter`), and MistUi (`EnumPicker`, `FieldHelp`, `EntityLink`). The shell's `EntityInspectorHost` registers module loaders and owns modeless information windows. NPCs and doodads have registered loaders; other referenced tables can use a read-only root-definition fallback. Registered editor destinations route through `OpenEntityEditorRequest` to a normal module workspace at the referenced ID, retaining the shell's draft guards and session handling.

Modules supply descriptions and explicit enum/reference mappings through `EntityService.FieldDefinitions`, keyed by `table.column`. `QuestsService.Fields.cs` contains the quest definitions. Database enum tables take precedence over verified fallbacks. Unknown stored IDs remain visible and unchanged. Names and enum options are cached only within a disposable read snapshot, so a reload reads current data.

`CommonFieldDefinitions` supplies shared unit modifier metadata automatically to every `EntityService`: `unit_attribute_id` uses `enum_unit_attribute` and `unit_modifier_type_id` uses `enum_unit_modifier_type` (Value/Percent). Modules may override individual entries. Modifier values remain raw in both inspectors and editors. Percent values use percentage units (for example -15 means -15%); flat Value units depend on the attribute and its server consumer, so there is no blanket division by 100 or 1000. Tooltips explain the raw value, level bonus and dynamic parameter fields.

The shared definition editor automatically uses this metadata. Custom module layouts can use the same controls:

```xml
<!-- info = clr-namespace:MistUi.Information;assembly=MistUi -->
<info:EnumPicker Options="{Binding EnumOptions}"
                 Value="{Binding Value, Mode=TwoWay}"
                 IsEnabled="{Binding CanEdit}"
                 info:FieldHelp.Text="{Binding FieldDescription}" />
```

`EnumPicker.Value` binds the numeric ID as text, while its menu displays the name and ID. Bind its enabled state to the module's editing, locking and NULL rules. `FieldHelp.Text` works on any WPF dependency object, including disabled fields; code-created controls can call `FieldHelp.Apply(control, description)`. Enum menus do not use editable ComboBox templates.

`EntityLink` takes a resolved, typed `(table, id)` reference and an open callback. It provides a hover preview and uses `Theme.Link`. The text formatter resolves known NPC/item/skill/doodad/quest name tokens, preserving grammatical suffixes, removes supported presentation markers, and retains unknown or missing references verbatim. The original source remains available under Original game text.

When adding an information mode, check representative screens for unexplained IDs, enum meanings, clickable references, decoded game text, requirement logic and reward quantities. Keep the raw definitions accessible in technical details. Tests should cover unknown IDs, missing definitions, draft persistence and read-only behaviour as well as successful lookups.
