# Generic profession craft skills - explicit shared profile

Author: AAmistAI

## What this file does

[add_generic_craft_skills.sql](add_generic_craft_skills.sql) contains ordinary, explicit `INSERT OR IGNORE ... VALUES (...)` statements for every new record. Every skill INSERT names **all 169 fields**. There is **no `INSERT SELECT` from a native skill**, no runtime template copy, and no profession-specific inherited profile. The Python generator uses a frozen, explicit `PROFILE` dictionary, not a source-row/default merge.

The bank contains **330 skills**: the 22 professions below, each with labor costs **1, 2, 3, 5, 10, 15, 20, 25, 50, 100, 150, 200, 250, 500, 1000**. It does not create or edit any recipe, recipe product/material, skill reagent, skill product, loot effect, or harvesting effect. It adds two owned effects definitions per skill: one CraftEffect with a craft_effects payload, and one conditional BuffEffect with a buff_effects payload. The existing Workman's Haste buffs are reused, not duplicated.

## Run

Execute the **whole SQL file** against the SQLite game-data database. Configure the SQL client to stop on the first error. The file owns its transaction; do not wrap it in another transaction. It does not apply itself to the source database.

Short temporary guards check dependencies and reserved-ID collisions, then the explicit inserts run. These guards use SELECT for verification only. Actual game-data insertion uses literal VALUES throughout.

The file does not assign these skills to recipes. Select them through the crafting editor after import. The dedicated tag **Mist: Generic Craft Skills** lets the tool discover them before they are used by any recipe.

## One shared skill profile

Every profession and labor variant uses exactly the same execution/presentation settings:

| Setting | Explicit value and reason |
| :--- | :--- |
| Base cast time | **5000ms (5 seconds)**, for every skill; player modifiers may change final duration. |
| Cooldown | **0ms**; ordinary global-cooldown flags remain enabled. |
| Classification | `category_id=6` (craft), `ability_id=0`, `auto_learn='f'`, `skill_points=0`. Recipe-only, not a combat-tree/common-learned skill. |
| Target | Native craft target type **8**, selection **2**, relation 0, one target, range **4**, radius 0, area angle 360. |
| Animation | Generic native crafting start **59**, fire **48**. Both references exist. No held visual tools, no FX group, no projectile. Native Exploration skill 35376 supplies evidence this neutral combination exists; its row is **not copied**. |
| Execution effect | Every skill owns a CraftEffect chain and a conditional Workman's Haste BuffEffect chain. Each chain has its own skill_effects and effects rows and its own typed payload. The craft payload WI and the haste source-tag/buff selection differ by profession. The server completes the active recipe; no product or recipe ID is embedded in these effects. |
| Extra effects | One conditional Workman's Haste BuffEffect, gated by the correct Dawnsdrop source-buff tag and applied to the crafter. No gathering/loot effects, extra products, reagents, plots, controllers, toggles, channels, or skill requirements. |
| Expenditures | Requested labor only at skill level. Skill gold, mana, life-point gain, crime, combat resources, and channel costs are zero. Recipe gold/materials remain recipe data. |
| Learning/access | Auto-learn false prevents these ability-zero skills becoming 330 globally castable common skills. No learned item, requirement points, race, milestone-content restriction, or source-validation bypass is added. |
| Ordinary flags | Obstacle checking, normal GCD, mana-regeneration retention, casting-delay handling, target-cast display, buff cancellation, and `sensitive_operation` remain explicit conservative native-craft settings. Auto-fire, auto-reuse, skill camera, controller camera, special attack/mount/water/fishing behaviors are disabled. |
| Authoring/display | `show='t'`, `name_tr='t'`, `sensitive_operation='t'`, released base milestone **5**. Description translation flags are false; raw and English custom descriptions agree. These are deliberate shared values, not profession-specific inheritance. |
| Inert scalars | Camera scalar fields are explicitly 0 because both camera-use flags are false. Null animation/controller/buff references represent no attached behavior. Other standard enum/sentinel values are explicitly listed in `PROFILE`. |

### Exact permitted differences

Machine validation compares every one of the 169 fields across all 330 rows. Only these **six fields** differ:

- `id`: unique, deterministic skill ID.
- `name`: distinct raw name, such as `Crafting: Alchemy [25 labor]`.
- `desc`: profession/labor description.
- `icon_id`: the profession's existing actability icon.
- `consume_lp`: the requested labor value.
- `actability_group_id`: profession/proficiency identity.

The remaining **163 fields are identical across the entire bank**, including `web_desc` and **blank `comments`**. No skill comment is used as a signature or ownership marker. CraftEffect junctions use one shared explicit setting profile. Haste junctions use a second explicit profile, additionally varying the required equipment source-buff tag. Every skill owns both effect definitions and both typed payloads; the seven existing haste buff definitions themselves remain shared.

## Professions and fixed IDs

| Profession | Actability ID | Icon ID | Vocation tag | Skill ID slots |
| :--- | :--- | :--- | :--- | :--- |
| Alchemy | 1 | 16974 | 1523 | 60101..60115 |
| Construction | 2 | 16975 | 1556 | 60201..60215 |
| Cooking | 3 | 16976 | 1524 | 60301..60315 |
| Handicrafts | 4 | 16977 | 1515 | 60401..60415 |
| Husbandry | 5 | 16978 | 1303 | 60501..60515 |
| Farming | 6 | 16979 | 1518 | 60601..60615 |
| Fishing | 7 | 16980 | 1564 | 60701..60715 |
| Logging | 8 | 16981 | 1521 | 60801..60815 |
| Gathering | 9 | 16982 | 2406 | 60901..60915 |
| Machining | 10 | 16983 | 1517 | 61001..61015 |
| Metalwork | 11 | 16984 | 1516 | 61101..61115 |
| Printing | 12 | 16985 | 1525 | 61201..61215 |
| Mining | 13 | 16986 | 1528 | 61301..61315 |
| Masonry | 14 | 16987 | 1522 | 61401..61415 |
| Tailoring | 15 | 16988 | 1527 | 61501..61515 |
| Leatherwork | 16 | 16989 | 1514 | 61601..61615 |
| Weaponry | 17 | 16990 | 1520 | 61701..61715 |
| Carpentry | 18 | 16991 | 1519 | 61801..61815 |
| Larceny | 20 | 16993 | 1565 | 62001..62015 |
| Commerce | 31 | 16994 | 1526 | 63101..63115 |
| Artistry | 33 | 16996 | 1566 | 63301..63315 |
| Exploration | 34 | 16997 | 1698 | 63401..63415 |

Skill ID = **60000 + profession ID * 100 + labor-list ordinal (1..15)**. All generated skill IDs are below 65536. Language groups, Quest, Mirage Isle, Zones, Dungeons, and Other are not professions and are excluded. Fishing, Mining, and Larceny are included even when their visibility flags are disabled in this build.

Other fixed IDs are also identical across every destination:

| Table | Reserved new IDs |
| :--- | :--- |
| `skill_effects` | 90001..90330 (craft), 91001..91330 (haste) |
| `effects` | 120001..120330 (craft), 121001..121330 (haste) |
| `craft_effects` | 2001..2330 |
| `buff_effects` | 60001..60330 |
| `tagged_skills` | 90001..90990 |
| `localized_texts` | 900001..900990 |
| `tags` | 6500, named `Mist: Generic Craft Skills` |

At preparation, maxima were skills 51811, skill_effects 74470, effects 102981, craft_effects 942, buff_effects 43602, tagged_skills 43100, localized_texts 817819, and tags 6081. These are not runtime allocations: every INSERT uses a fixed literal ID. Any unrelated occupant in a planned slot aborts and rolls back.

## Profession WI selection and effect ownership

The source DB has 868 linked CraftEffect payloads, 868 effects definitions and 868 distinct owning skills. Each of those payloads belongs to exactly one skill. The new bank matches that observed native pattern with 330 private chains. This is a finding about CraftEffect skills, not a claim that every combat/utility skill uses craft_effects.

WI is an action identifier, not a profession ID. Recipe `crafts.wi_id` and skill payload `craft_effects.wi_id` are separate fields and can disagree in existing data. The bank sets the skill payload WI; it does not rewrite any recipe WI. All selected WIs already exist and map to Craft (1) or Collect (2); in the inspected server both branches finish the active recipe for ordinary workbenches. No world-interaction IDs or wi_group_wis rows are added. A Collect-group WI in a CraftEffect does not add a harvesting or loot effect.

The selection is based on existing recipe WI counts, representative recipe names, native craft effects, and valid execution groups. It is not simply a most-common-number selection: several dominant fields have clearly mismatched action names. Full counts and example recipe IDs are in [generic_craft_wi_audit.json](generic_craft_wi_audit.json).

| Profession | Chosen WI | Basis |
| :--- | :--- | :--- |
| Alchemy | 51 `alchemy` | Dominant Alchemy recipe WI and native Alchemy skill effects. |
| Construction | 41 `tool_make` | Construction-material and faction-statue packages use tool_make; avoid ground_build, which selects building execution. |
| Cooking | 53 `cooking` | Dominant Cooking recipe WI and native Cooking effects. |
| Handicrafts | 57 `accessory_make` | Largest Handicrafts recipe group is accessory_make, including accessories. |
| Husbandry | 79 `seed_collect` | Husbandry supplies, feed, supplements and larders use seed_collect; matches native Husbandry craft effects rather than harvesting/loot effects. |
| Farming | 79 `seed_collect` | Seed-bundle recipes and native Farming craft effects use seed_collect. |
| Fishing | 41 `tool_make` | Inferred item-crafting choice: native Fishing recipes are rods (WI0 placeholder) or an aquarium (WI37); tool_make is suitable for rod/tool crafting. Not an observed Fishing recipe WI. |
| Logging | 79 `seed_collect` | Native Logging craft effects consistently use seed_collect for binding saplings and woodlots; two Logging recipes also use it. |
| Gathering | 79 `seed_collect` | Gathering seed/spore bundles and native bind-seed craft effects use seed_collect; avoid copying mismatched lumber/metal processing metadata. |
| Machining | 40 `machinery_assemble` | Machinery and ship-component crafting recipes use machinery_assemble; largest matching Machining recipe WI group. |
| Metalwork | 62 `metal_cast` | Metal-casting/ingot recipes use metal_cast; selected over armor costume_make because this is the generic metal-processing profession. |
| Printing | 60 `paper_mill` | Dominant Printing recipe WI and native Printing effects use paper_mill. |
| Mining | 73 `ore_mine` | Inferred mineral-processing choice: no Mining recipes exist. Native Refine Ore skill11095 uses CraftEffect WI73 under Metalwork. Chosen over Mining Equipment skill27661 inherited seed_collect metadata. |
| Masonry | 48 `stone_process` | Dominant Masonry recipe WI is stone_process. |
| Tailoring | 56 `costume_make` | Dominant Tailoring recipe WI is costume_make. |
| Leatherwork | 44 `tanning` | Leather-processing recipes use tanning; selected over generic costume_make and native skin_off action. |
| Weaponry | 43 `weapon_make` | Dominant Weaponry recipe WI is weapon_make. |
| Carpentry | 42 `lumber_process` | Lumber-processing recipes and native Process Lumber effects use lumber_process; broader than wooden weapons or furniture. |
| Larceny | 41 `tool_make` | Inferred generic tool-crafting fallback. Only Larceny recipe6277 is named test, WI0, and its skill uses loot effects. No valid native recipe WI can be established; tool_make does not steal or loot. |
| Commerce | 41 `tool_make` | Dominant Commerce recipe WI is tool_make, including specialty/trade packs. |
| Artistry | 37 `furniture_make` | Dominant Artistry recipe WI is furniture_make, including instruments, frames and art equipment. |
| Exploration | 60 `paper_mill` | Exploration teleport-scroll recipes use paper_mill; key/recovery-pouch tanning metadata is not suitable as the generic choice. |

**Inferred cases:** Fishing, Mining and Larceny have no clean matching production-recipe WI for the selected generic action. These are explicit design choices, not claimed direct recipe matches. Fishing uses tool_make for fishing equipment, Mining uses the real Refine Ore CraftEffect action, and Larceny uses a generic tool-making fallback rather than its test/loot skill. These choices need gameplay review along with the rest of the bank.

## Dawnsdrop / Workman's Haste

Every new skill has a second effect chain. `source_buff_tag_id` is a **tag ID**, not a buff ID. The tag must match an active equipment buff on the caster. Native skill_effects50134 is the checked example: source tag1704 -> effects63843 -> buff_effects23129 -> buff11428 (Wrists).

Each new haste junction uses application_method_id3 (SourceOnce), so the buff is applied to the crafter, not the workbench. It is enabled, chance100, source-tag gated, and uses the native post-cast effect timing. Each private buff_effects payload has chance100, stack1 and ab_level0, matching all inspected native Workman's Haste payloads. The existing buffs control duration (45000ms), maximum stacks (3), stacking rule and cast-time modifiers; those definitions are not recreated or changed.

| Source tag | Existing haste buff | Professions |
| :--- | :--- | :--- |
| 1699 Head | 11383 Workman's Haste: Head | Handicrafts, Tailoring, Artistry |
| 1700 Chest | 11424 Workman's Haste: Chest | Construction, Weaponry, Logging, Exploration |
| 1701 Legs | 11425 Workman's Haste: Legs | Masonry, Carpentry, Gathering |
| 1702 Hands | 11426 Workman's Haste: Hands | Larceny, Machining, Mining |
| 1703 Feet | 11427 Workman's Haste: Feet | Metalwork, Fishing, Commerce |
| 1704 Wrists | 11428 Workman's Haste: Wrists | Alchemy, Leatherwork, Farming |
| 1705 Waist | 11429 Workman's Haste: Waist | Cooking, Printing, Husbandry |

Mapping is checked against enabled skill_modifiers, not descriptions alone: each selected haste buff has a cast-time modifier for that profession's Vocation tag (skill_attribute_id4, unit_modifier_type_id1, value-8). Chest buff11424 also modifies Construction tag1556 even though its description omits Construction. Existing native construction skills independently confirm source1700 -> buff11424. A small number of native skills have mismatched source tags; those anomalies are not copied.

The inspected server Skill.cs checks SourceBuffTagId against the caster's active tagged buffs before applying an effect. Without matching Dawnsdrop equipment, this extra effect is skipped. This does not gate or block the CraftEffect itself. The ordinary recipe still crafts without the gear, just without the gear's haste proc. In-game stacking and timing remain unverified until a client test.

## Tags

Every skill receives exactly three existing/new memberships:

1. Existing **1157**, `Decrease production time`.
2. Its existing **Vocation** tag listed above.
3. New marker **6500**, `Mist: Generic Craft Skills`.

Production/profession tags allow existing global modifier systems to identify the skills. No special item-grade, Jackson-event, harvesting/interaction, or equipment-specific tags are included. Fixed symbolic `const_skill_types` aliases are not duplicated. Conditional Workman's Haste is included through the owned BuffEffect chains below. Its existing skill_modifiers use the profession Vocation tags, so the correct modifier applies without editing global buff definitions.

## Display wording and client data

**Already imported the bank:** run the separate [update_generic_craft_skill_names.sql](update_generic_craft_skill_names.sql). It changes only the 330 English `localized_texts.en_us` skill-name cells, validates the expected skill IDs/profession/labor and current names, and is safe to rerun. It does not insert or modify skills/effects/buffs. Run the whole name-update file, then repeat the app search. Do not use the full insert bank just to change names; its strict comparisons reject the old localization until the name patch is applied. Client-local cast-bar text changes after the updated localization reaches the client.

**Fresh import:** the full insert bank already contains the suffixed English names.

English display now includes the labor suffix, for example **Crafting: Alchemy [25 labor]** and **Crafting: Farming [100 labor]**. This also changes the cast-bar text. The generator accepts `--name-prefix` and `--name-suffix` for a later separately reviewed wording variant before initial import. Both raw skill names and English localization use `Crafting: Profession [N labor]`. Skill comments are always blank. No app change is required to show the suffix.

Client `bar.lua` receives `spellName` from the native engine and calls `SetCastingText(spellName)`. It does not fetch `crafts.title`. This strongly supports the localized skill name as the cast-bar source, but it does **not** prove all native-client behavior. The client must receive the same skills, effects, craft_effects, buff_effects, effect junctions, gameplay tag memberships, and English localization with these same IDs. Server SQL alone does not update client-local names.

## Collision and rerun behavior

An unchanged import is rerunnable and adds nothing the second time. `INSERT OR IGNORE` does **not** silently ignore unrelated or edited rows: temporary BEFORE INSERT triggers compare every explicit column at the same ID and call `RAISE(ROLLBACK)` on a mismatch, before SQLite can ignore the duplicate primary key. No generated row or later user edit is overwritten.

This is deliberately strict: if a generated row, translated wording, or junction is edited after import, a rerun fails rather than claiming that the database matches this exact insert bank. It requires a separately reviewed migration to change existing imported data. Earlier template-derived rows have different raw names, profile fields, and nonblank comments, so strict comparisons reject them. The previous shared-effect bank is also incompatible: its links point to effect5439 instead of the private effect IDs, so a rerun rejects it rather than silently claiming an upgrade. An already imported shared-effect bank needs a separate migration. The later private-craft-only bank is compatible: the updated file adds only its missing haste chains. There is no ownership/version dependency on comments. The source database contained no imported bank during preparation.

The SQL also rejects unknown/missing table columns, missing profession/icon/tag references, missing shared animation or profession world-interaction references, duplicate marker names, and orphan localization at the planned skill IDs. No permanent helper tables or triggers remain after success.

## Verification

From the repository root:

```powershell
python scripts/generate_generic_craft_skills.py --validate
```

The generator itself requires no source skills to create SQL. Validation opens the configured source DB read-only and uses a disposable database backup. It checks schema sets and every value of every inserted row. No production game data is written.

Validated results:

- **330** skill rows, each with **169 explicitly named fields**.
- **660** skill-effect links and **660** private effects definitions: one craft and one conditional haste chain per skill.
- **330** craft_effects payloads with reviewed WIs and **330** buff_effects payloads selecting the correct existing haste buff.
- **990** tag memberships, **1** marker tag, **990** localization rows (name, description, web description).
- Exactly 22 professions x all 15 labor values; only the six permitted skill fields vary.
- Every generated row, effect link, tag, and localized field exactly matches the explicit plan.
- Zero recipe/material/product/reagent changes. Existing buffs, tagged_buffs and skill_modifiers are unchanged.
- The prior private-craft-only bank upgrades additively: exactly 330 haste links, 330 effects and 330 buff_effects are added; no skill/craft rows are changed.
- Second import adds or changes nothing; SQLite quick check passes.
- Name-only patch tested twice on short-name fixtures and on a copy of the imported bank. Only the 330 English name cells change; all other planned fields remain unchanged.
- Collision tests in **all eight owned tables** reject conflicting rows and roll back.

**Still not verified:** actual native-client animation/rendering, opaque client flags/enum semantics, five-second cast display, effective labor/proficiency under modifiers, cancellation, and completion output in a running client. Review a low/high-labor skill from each profession after server/client data synchronization. The SQL/database checks do not substitute for that client test.

## Recon and why the design is explicit

Native skills were examined as evidence, not used as live INSERT sources. This included 21 distinct craft examples and all 169 skill fields. The recon identified unsafe defaults for a generic bank:

- Larceny's existing recipe example 25051 uses `GainLootPackItemEffect`, unsuitable for generic recipes.
- A common Printing example 22569 has missing icon 1, zero range, target count 20, and channeling residue. Conventional Printing 21858 and other standard crafts provide better evidence for ordinary craft targeting.
- Fishing example 38940 is unclassified category 8, not craft category 6.
- Native profession templates vary cast times (5..10s), cooldowns, visual tools, and conditional haste effects. Those differences are **not** carried into this uniform bank.
- Native auto-learn true plus ability zero becomes common skill access in the inspected server. This bank explicitly disables auto-learn instead.

Selected source evidence:

- Read-only schema/data: `MistBin/Mist_game_data/db/mist_compact.sqlite3`.
- Server `Models/Game/Skills/Effects/CraftEffect.cs`: world-interaction Craft/Collect dispatch and `character.Craft.EndCraft(source.Skill)`.
- Server `Models/Game/Char/CharacterCraft.cs`: assigned skill invoked directly for the active recipe.
- Server `Core/Managers/SkillManager.cs` around 2634..2641 and `CSStartSkillPacket.cs` around 213: auto-learn/ability-zero common skill access.
- Client `E:/_Mist_Client_UI/client-lua-ui/mist-client-lua-scripts/scripts/x2ui/components/bar.lua`: `Refresh`, `SPELLCAST_START`, `SetCastingText(spellName)`.

No claim is made that all 169 native-client field semantics are decoded. The deliverable makes every chosen value visible and auditable, validates exact storage and known server dependencies, and leaves client-only behavior explicitly pending in-game verification.
