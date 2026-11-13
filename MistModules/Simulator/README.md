# Simulator skills mode

Open **Simulator** from the module bar, then use its **Skills** mode. Filter by ability/class ID, search by skill ID or English name, and select a result. Results append as the list scrolls. **NPC skills only** filters skills referenced by `np_skills`, without duplicating skills assigned to several NPCs.

The player calculation follows local `test-code` revision `1fc66840b61608c291cfb31308c5605265aadd4d`, reviewed on 2026-10-12. Character level approximates ability-tree level for unlock eligibility. Ordinary learned player skills with nonzero ability ID and positive `level_step` start at rank 1 after unlock. **Equipment / passive bonus ranks** adds ranks to that base. General ability ID 0 retains `1 + floor((character level - ability_level) / level_step)` for positive steps. Zero-step skills remain rank 1. General and zero-step skills ignore bonus ranks. Bonuses cannot unlock a locked skill. Older saved class ability inputs do not become bonus ranks.

The server reconstructs **formula AB level** as `skills.ability_level + (total rank - 1) * skills.level_step`. Both `level` and `ab_level` receive this value in LevelDps. Example: learned ability unlock 10, step 5, character level 23 gives rank 1 and formula level 10; two bonus ranks give rank 3 and formula level 20. Ordinary learned direct effects use formula level for start/end tier eligibility. General and zero-step direct effects use character level.

With `skills.level_step = 0`, rank stays 1 and formula level stays at `skills.ability_level`. The controls show total rank and formula AB level and explain zero-step progression. Character level controls unlock eligibility and General progression. Inputs update previews immediately and are saved with the workspace.

The inspected character LevelDps formula is `(ab_level * 1.6 + 8) * 3`. Level contribution multiplies it by `level_md * (1 + growth)`, where `growth = max(0, (formula level - ability_level) * casting_inc / 1000)`. Player variance interpolates with floating division `(rank - 1) / 49f`. DPS contribution scales by `max(1000, casting_time * (1 + growth)) / 1000`. Actual cast reductions do not weaken the hit. Timing labels show template cast/cooldown, not final scheduled timing. Charge bonuses are excluded. Skill-level modifiers now affect server player ranks; this preview takes their resolved added ranks manually.

Search icons resolve `skills.icon_id` to `icons.id` and load `icons.filename` through the shared icon loader. They display at 32 by 32 with proportional scaling, regardless of texture resolution. Icon metadata is fetched in batches; missing metadata or assets do not prevent searching.

Each result card shows normal damage or healing per hit, its endpoint range and midpoint, the effect definition ID and its origin. Cast time and cooldown appear under the skill title. Plot branches and conditions are labelled; the preview does not add alternative branches into a cast total. Unused direct effects on plot-only skills remain visible as inactive definitions below the calculated cards.

## Power inputs

| Input | Server attribute represented |
| --- | --- |
| Melee power | Mainhand Dps, when the damage effect selects the mainhand weapon |
| Ranged power | RangedDps, when the effect selects the ranged weapon |
| Magic power | MDps |
| Heal power | HDps, for healing and heal-typed damage |
| Offhand power | OffhandDps |
| Extra melee/ranged/magic/heal power | DpsInc, RangedDpsInc, MDpsInc and HDpsInc respectively |

Power uses ordinary stat units and is converted to server thousandths. Extra power defaults to zero. Healing now uses `HDps + HDpsInc` with `dps_multiplier`; heal-typed damage uses that sum with `dps_inc_multiplier`. Weapon power excludes the removed Str/Dex/Int/Spi contributions from server weapon getters; supply resolved extra attributes separately. Weapon spread defaults to zero and assumes a usable holdable, independently of the effect's weapon slot gate. Equipment is not loaded.

**Weapon speed** supplies selected holdable speed in milliseconds. Its factor is speed / 1000 when the effect has `weapon_slot_id >= 0` and the skill's `weapon_gcd_id` is 15-18, otherwise 1; zero speed also gives 1. The default 1000 is neutral. Enter the selected holdable speed or applicable fist fallback manually. Damage applies this factor after outward rounding; fixed damage receives it too. **Healing self** applies `self_target_multiplier` to both ordinary and fixed heals. Healing factors precede integer truncation. Both inputs are saved; older states default to neutral speed and non-self targeting.

## Calculation scope

This previews player learned skill base effects against a neutral target. Defence, criticals, buffs, proficiency and damage/heal modifiers are excluded. Equipment/passive added ranks and weapon speed are manual resolved inputs. Fixed healing uses an exclusive integer maximum; fixed damage uses a floating-point range. Midpoint is a range midpoint, not expected damage after integer rounding. Damage maxima are endpoint bounds.

NPC assignments filter the list; calculations use **player rules** and the character LevelDps formula. NPC rank, template, kind, grade and legacy variance rules require a separate mode. Item/proc source policies, DoTs, HoTs, buff/debuff damage, triggers, target-health scaling and plot timing remain future work. Missing formulas or definitions produce an unavailable result with a reason. Configured secondary stats such as toughness, flexibility and incoming damage operate upstream of this preview's resolved inputs.

The restricted evaluator accepts arithmetic, parentheses, powers, `floor`, `ceil`, `abs`, `sqrt`, `min` and `max`. Both `level` and `ab_level` are reconstructed formula level; `heir_level=0`. Other variables/functions produce an unsupported result.

## Ownership and extension

Skills owns SQL loading in `Services/SkillsService.Simulation.cs`, including `np_skills`. It implements `MistCore.Combat.ISkillSimulationSource`. The application shell injects that interface into the Simulator view, so Simulator does not reference Skills. Calculation records, the formula evaluator and the calculator live in MistCore. Simulator owns its WPF view and session state. New simulator modes can reuse the source interface and calculation types.

Focused calculation, loader, filter and architecture/theme tests pass. `temp-docs/simulator-qa` exercises a temporary copy of the real database and renders the view at normal and compact widths. It checks power updates, restored workspaces, rapid ability changes, invalid input recovery, missing databases and search scrolling.

Author: AAmistAI

## Attribute Weights

Read-only mode for `equip_item_attr_modifiers`. Select an equipment slot or weapon type, item level (1-100), grade, and weight ID. Percentages are each attribute weight divided by the sum of the five weights. Multiple attribute filters require all selected attributes to have positive weight. Results extend in batches of 500 with no paging buttons.

Stat calculation follows the Mist server `test-code/AAEmu.Game/Models/Game/Items/Armor.cs`, `Accessory.cs`, and `Weapon.cs` stat getters. Constants, coverage, weapon multipliers, and grade multipliers come from the currently loaded database. One/two-attribute budgets use the server exponent adjustment; weapons round both before and after the holdable multiplier. Grade defaults to Basic. Zero-coverage slots correctly yield zero stats. No item-specific buffs or character modifiers are included.

Ratio pie buttons group positive weights by their reduced ratio, independent of attribute names and order. Two balanced rows sit beside the attribute buttons, with simpler ratios first. Two-stat ratios can share the second row with three-stat ratios. Several selected ratios are combined with OR; attribute filters still require all selected attributes. No selected ratios means all ratios, and Clear ratios resets only the ratio filters. Hover for exact percentage labels. Slice colours indicate size order, not attribute identity.

Formula settings provide temporary integer overrides for the four item-config stat constants. They do not write to the DB. Hover over a field for its effect. Reset to DB values reads the current database constants again without changing the slot, grade, level, or filters. Invalid input or an out-of-range calculation hides the preview and shows an explanation. The preview column scrolls when the expanded settings do not fit.
